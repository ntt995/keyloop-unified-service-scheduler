var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.Run();

// Exposed so WebApplicationFactory<Program> can start the app in tests (ADR 0009).
public partial class Program;
