using Keyloop.Scheduler.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Keyloop.Scheduler.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers one data source, shared by every request, and the persistence ports. The caller
    /// reads <paramref name="options"/> from configuration: Persistence takes no configuration
    /// package. They are checked here, so a bad setting stops start-up (ADR 0007 rule 2a).
    /// </summary>
    /// <exception cref="InvalidOperationException">The options are not valid.</exception>
    public static IServiceCollection AddPersistence(this IServiceCollection services, PersistenceOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        var errors = options.FindErrors();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                string.Join(' ', errors.Prepend("The Persistence settings are not valid.")));
        }

        var connectionString = new NpgsqlConnectionStringBuilder(options.ConnectionString)
        {
            MaxPoolSize = options.MaxPoolSize,
            CommandTimeout = options.CommandTimeoutSeconds,
            Timeout = options.ConnectTimeoutSeconds,
        }.ConnectionString;

        services.AddSingleton(options);
        // A factory, not an instance, so that the container disposes the data source.
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<IAppointmentReader, AppointmentReader>();
        services.AddSingleton<IReferenceDataReader, ReferenceDataReader>();
        services.AddSingleton<IBookingTransaction, BookingTransaction>();

        return services;
    }
}
