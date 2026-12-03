using RealtimeServer.Options;
using RealtimeServer.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<RealtimeOptions>()
    .BindConfiguration(RealtimeOptions.Section)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton<ConnectionGate>();
builder.Services.AddControllers();

var app = builder.Build();

// Ping frames every 15 s keep idle proxies from closing quiet sockets (the default is two minutes).
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
app.MapControllers();

app.Run();
