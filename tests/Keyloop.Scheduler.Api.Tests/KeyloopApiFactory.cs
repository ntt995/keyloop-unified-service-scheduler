using Keyloop.Scheduler.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Keyloop.Scheduler.Api.Tests;

/// <summary>
/// The real app in process, on the fixture's PostgreSQL, with a clock the test sets and logs the
/// test can read. Change it with the <c>With…</c> methods before its first use.
/// </summary>
internal sealed class KeyloopApiFactory : WebApplicationFactory<Program>
{
    /// <summary>06:00 on a Monday in GMT, so London local time is UTC (docs/plan/README.md).</summary>
    public static readonly DateTimeOffset Baseline = new(2027, 1, 11, 6, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<string, string?> _settings;
    private readonly List<Action<IServiceCollection>> _services = [];

    public KeyloopApiFactory(string appConnectionString) => _settings = new Dictionary<string, string?>
    {
        ["Persistence:ConnectionString"] = appConnectionString,
        ["Persistence:LockTimeoutMs"] = "3000",
    };

    public CapturingLoggerProvider Logs { get; } = new();

    public FakeClock Clock { get; } = new(Baseline);

    /// <summary>Overrides settings. A <c>null</c> value leaves the setting out.</summary>
    public KeyloopApiFactory WithSettings(params (string Key, string? Value)[] settings)
    {
        foreach (var (key, value) in settings)
        {
            _settings[key] = value;
        }

        return this;
    }

    /// <summary>Replaces services after the app has registered its own.</summary>
    public KeyloopApiFactory WithServices(Action<IServiceCollection> configure)
    {
        _services.Add(configure);
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // UseSetting, because Program reads its settings before the host is built.
        foreach (var (key, value) in _settings)
        {
            if (value is not null)
            {
                builder.UseSetting(key, value);
            }
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            foreach (var configure in _services)
            {
                configure(services);
            }
        });
    }
}
