using System.Net;
using System.Net.Sockets;
using System.Text;
using Npgsql;

namespace Keyloop.Scheduler.Persistence.Tests;

/// <summary>
/// A TCP relay in front of PostgreSQL that breaks or slows the network at a chosen message. A
/// rollback or a lookup then fails for real, with no test hook in product code. It reads what the
/// client sends, so a connection through it is not encrypted.
/// </summary>
internal sealed class FaultyNetwork : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _relays = [];
    private readonly NpgsqlConnectionStringBuilder _server;
    private readonly Task _accepting;

    private volatile Cut? _cut;
    private volatile Delay? _delay;
    private volatile string? _spoil;
    private volatile bool _refusing;
    private int _cuts;
    private int _spoiled;
    private int _refused;

    public FaultyNetwork(string connectionString)
    {
        _server = new NpgsqlConnectionStringBuilder(connectionString);
        _listener.Start();
        _accepting = AcceptAsync();
    }

    /// <summary>The given connection string, routed through this relay.</summary>
    public string ConnectionString => new NpgsqlConnectionStringBuilder(_server.ConnectionString)
    {
        Host = IPAddress.Loopback.ToString(),
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port,
        SslMode = SslMode.Disable,
        GssEncryptionMode = GssEncryptionMode.Disable,
    }.ConnectionString;

    /// <summary>How many connections were cut.</summary>
    public int Cuts => Volatile.Read(ref _cuts);

    /// <summary>How many messages were spoiled.</summary>
    public int Spoiled => Volatile.Read(ref _spoiled);

    /// <summary>How many new connections were turned away after a cut.</summary>
    public int RefusedConnections => Volatile.Read(ref _refused);

    /// <summary>
    /// Cuts the first connection that sends <paramref name="message"/>, without passing it on. With
    /// <paramref name="onceSent"/>, only a connection that has already sent that qualifies.
    /// </summary>
    public void CutAt(string message, string? onceSent = null, bool thenRefuseConnections = false) =>
        _cut = new Cut(message, onceSent, thenRefuseConnections);

    /// <summary>
    /// Overwrites the last character of the next <paramref name="message"/>, so PostgreSQL rejects
    /// it as a syntax error. The connection stays open, with its transaction failed.
    /// </summary>
    public void SpoilOnce(string message) => _spoil = message;

    /// <summary>Holds back every <paramref name="message"/> for <paramref name="time"/>.</summary>
    public void DelayAt(string message, TimeSpan time) => _delay = new Delay(message, time);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
        await Task.WhenAll(_relays);
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                if (_refusing)
                {
                    Interlocked.Increment(ref _refused);
                    client.Dispose();
                    continue;
                }

                _relays.Add(RelayAsync(client));
            }
        }
        catch (Exception e) when (_stop.IsCancellationRequested
            && e is OperationCanceledException or InvalidOperationException)
        {
            // Disposed. If the loop was between accepts when the listener stopped, the next accept
            // fails with "Not listening" rather than the cancellation.
        }
    }

    private async Task RelayAsync(TcpClient client)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        using var fromClient = client;
        using var toServer = new TcpClient();
        try
        {
            await toServer.ConnectAsync(_server.Host!, _server.Port, ended.Token);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // Disposed while still connecting.
            return;
        }

        var replies = toServer.GetStream().CopyToAsync(fromClient.GetStream(), ended.Token);
        var requests = ForwardRequestsAsync(fromClient.GetStream(), toServer.GetStream(), ended.Token);

        // Whichever side ends first, both are closed.
        await Task.WhenAny(replies, requests);
        await ended.CancelAsync();
        try
        {
            await Task.WhenAll(replies, requests);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException)
        {
            // The ordinary ways for a relayed connection to end.
        }
    }

    private async Task ForwardRequestsAsync(NetworkStream from, NetworkStream to, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        var sentEarlierMessage = false;
        int read;
        while ((read = await from.ReadAsync(buffer, ct)) > 0)
        {
            // The messages looked for are short ASCII on a loopback link, so each arrives in one read.
            var sent = Encoding.Latin1.GetString(buffer, 0, read);

            var cut = _cut;
            if (cut is not null
                && (cut.OnceSent is null || sentEarlierMessage)
                && sent.Contains(cut.Message, StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref _cut, null, cut) == cut)
            {
                _refusing = cut.ThenRefuseConnections;
                Interlocked.Increment(ref _cuts);
                return;
            }

            sentEarlierMessage |= cut?.OnceSent is { } earlier && sent.Contains(earlier, StringComparison.Ordinal);

            var spoil = _spoil;
            if (spoil is not null
                && sent.IndexOf(spoil, StringComparison.Ordinal) is var at and >= 0
                && Interlocked.CompareExchange(ref _spoil, null, spoil) == spoil)
            {
                buffer[at + spoil.Length - 1] = (byte)'_';
                Interlocked.Increment(ref _spoiled);
            }

            if (_delay is { } delay && sent.Contains(delay.Message, StringComparison.Ordinal))
            {
                await Task.Delay(delay.Time, ct);
            }

            await to.WriteAsync(buffer.AsMemory(0, read), ct);
        }
    }

    private sealed record Cut(string Message, string? OnceSent, bool ThenRefuseConnections);

    private sealed record Delay(string Message, TimeSpan Time);
}
