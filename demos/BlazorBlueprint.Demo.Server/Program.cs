using BlazorBlueprint.Demo.Extensions;
using BlazorBlueprint.Demo.Server;
using BlazorBlueprint.Demo.Server.Interop;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Add all demo services via shared extension method
builder.Services.AddBlazorBlueprintDemo();

// Dev-only: simulate Blazor Interactive Server interop latency and log a per-circuit call
// count, to measure floating-component open latency (see PLAN.md P0). Off by default.
var simulatedInteropLatencyMs = builder.Configuration.GetValue<int>("SimulatedInteropLatencyMs");
if (simulatedInteropLatencyMs > 0)
{
    builder.Services.AddSimulatedInteropLatency(simulatedInteropLatencyMs);
}

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(BlazorBlueprint.Demo.Routes).Assembly);

app.Run();
