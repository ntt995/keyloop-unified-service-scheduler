using System.Net;
using System.Net.Sockets;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// The relay is test infrastructure, but a fault in its disposal fails whichever test used it. The
// "server" is a bare listener, so no database is needed.
[Trait("Category", "Unit")]
public sealed class FaultyNetworkTests
{
    [Fact]
    // A connection arriving as the relay is disposed used to make the next accept throw "Not
    // listening", failing the test that owned the relay.
    public async Task Dispose__WhileConnectionsKeepArriving__DoesNotThrow()
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var serving = AcceptAndDropAsync(server);
        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder
            {
                Host = IPAddress.Loopback.ToString(),
                Port = ((IPEndPoint)server.LocalEndpoint).Port,
            }.ConnectionString;

            // The race needs the accept loop to be between accepts at the moment of disposal, so
            // a single attempt rarely hits it.
            for (var attempt = 0; attempt < 500; attempt++)
            {
                var network = new FaultyNetwork(connectionString);
                var port = new NpgsqlConnectionStringBuilder(network.ConnectionString).Port;
                using var stopConnecting = new CancellationTokenSource();
                var connecting = ConnectRepeatedlyAsync(port, stopConnecting.Token);
                try
                {
                    await Task.Delay(1, TestContext.Current.CancellationToken);

                    await network.DisposeAsync();
                }
                finally
                {
                    // Also when disposal fails, so no connect loop outlives this test and reaches a
                    // later test's relay on a reused port.
                    await stopConnecting.CancelAsync();
                    await connecting;
                }
            }
        }
        finally
        {
            server.Stop();
            await serving;
        }
    }

    // Keeps the backlog empty, so the relay's connects to the "server" never stall.
    private static async Task AcceptAndDropAsync(TcpListener server)
    {
        try
        {
            while (true)
            {
                (await server.AcceptTcpClientAsync()).Dispose();
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Stopped.
        }
    }

    private static async Task ConnectRepeatedlyAsync(int port, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, stop);

                // Paced, so 500 attempts don't run the machine out of ephemeral ports.
                await Task.Delay(1, stop);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException)
            {
                // The relay has stopped listening, or the test is done.
            }
        }
    }
}
