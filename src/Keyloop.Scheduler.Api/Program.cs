using Keyloop.Scheduler.Api.Logging;
using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.Application;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IBookingOutcomeSink, LoggingBookingOutcomeSink>();
builder.Services.AddKeyloopProblems();

// Application references no DI package, so its services are registered here (code-layout §3.4).
// They are factories because ASP.NET Core doesn't check factories at build time: the ports they
// need aren't registered yet, and the app must still start in Development. T6 makes these plain
// registrations once every dependency is registered, so that start-up checks them.
builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<BookingService>(services));
builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<AppointmentQueries>(services));

var app = builder.Build();

app.UseKeyloopProblems();

app.Run();

// Exposed so WebApplicationFactory<Program> can start the app in tests (ADR 0009).
public partial class Program;
