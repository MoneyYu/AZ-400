using Northwind.OrderOps.Web.Hosting;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

var settings = builder.AddOrderOpsConfiguration();
builder.Services.AddOrderOps(settings);
builder.AddOrderOpsTelemetry(settings);

var app = builder.Build();
app.UseOrderOps(settings);
app.Run();

// Lets the integration tests start the app with WebApplicationFactory<Program>.
public partial class Program;
