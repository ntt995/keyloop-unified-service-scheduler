using System.Reflection;
using Keyloop.Scheduler.Api.Endpoints;
using Keyloop.Scheduler.Api.Logging;
using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.Api.Startup;
using Keyloop.Scheduler.Application;

var builder = WebApplication.CreateBuilder(args);

var http = builder.Configuration.GetSection("Http").Get<HttpOptions>() ?? new HttpOptions();

// The build runs this entry point to write docs/api/openapi.json, with no configuration and no
// database (ADR 0008 rule 3). Endpoints and their metadata are mapped either way, so the document
// is complete.
if (Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider")
{
    // Without the database the ports are missing. Nothing is resolved while the document is
    // written, so the container isn't checked, which Development would otherwise do.
    builder.Host.UseDefaultServiceProvider(provider => provider.ValidateOnBuild = false);
}
else
{
    builder.AddDatabase(http);
}

builder.Services.AddOpenApi("v1", options => options.AddDocumentTransformer((document, _, _) =>
{
    // The framework would name the host of the request that fetched the document, so the served
    // copy would differ from the committed one. With no server, paths are relative to where the
    // document came from, which matches the contract's base path "/" (§1).
    document.Servers?.Clear();
    return Task.CompletedTask;
}));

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
// In every environment: it describes only the public contract, and there's no authentication (ADR 0008 rule 2).
app.MapOpenApi();

app.Run();

// Exposed so WebApplicationFactory<Program> can start the app in tests (ADR 0009).
public partial class Program;
