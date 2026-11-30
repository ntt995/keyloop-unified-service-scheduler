using Keyloop.Scheduler.Api.Endpoints;
using Keyloop.Scheduler.Api.Logging;
using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.Api.Startup;
using Keyloop.Scheduler.Application;

var builder = WebApplication.CreateBuilder(args);

var http = builder.Configuration.GetSection("Http").Get<HttpOptions>() ?? new HttpOptions();
builder.AddDatabase(http);

// JSON with scopes: the booking event keeps its named properties, and every line of a request
// carries its trace ID (contract §7). The default console prints neither.
builder.Logging.AddJsonConsole(console => console.IncludeScopes = true);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IBookingOutcomeSink, LoggingBookingOutcomeSink>();
// Application references no DI package, so its services are registered here (code-layout §3.4).
builder.Services.AddSingleton<BookingService>();
builder.Services.AddSingleton<AppointmentQueries>();

builder.Services.AddKeyloopProblems();
builder.Services.AddKeyloopRequestTimeouts(http);

var app = builder.Build();

app.UseKeyloopProblems();
// Before the timeouts, which replace the request's token. UseRequestTimeouts goes after UseRouting.
app.UseClientAbortedToken();
app.UseRouting();
app.UseRequestTimeouts();
app.MapAppointments();

app.Run();

// Exposed so WebApplicationFactory<Program> can start the app in tests (ADR 0009).
public partial class Program;
