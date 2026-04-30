using CanBusSimulator.Models;
using CanBusSimulator.Services;

var builder = WebApplication.CreateBuilder(args);

// Singletons — estado compartido del simulador
builder.Services.AddSingleton<SimulatorState>();
builder.Services.AddSingleton<CanEmitter>();
builder.Services.AddSingleton<SensorFrameGenerator>();
builder.Services.AddSingleton<FilePlayer>();
builder.Services.AddSingleton<FrameRecorder>();
builder.Services.AddSingleton<FrameBroadcaster>();

builder.Services.AddSingleton<SimulatorEngine>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SimulatorEngine>());

builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy =
            System.Text.Json.JsonNamingPolicy.CamelCase;
        o.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
    });

var app = builder.Build();

// Aplicar variables de entorno al estado inicial
var state = app.Services.GetRequiredService<SimulatorState>();
var cfg = app.Configuration;
state.DeviceIp = cfg["DEVICE_IP"] ?? state.DeviceIp;
state.RemoteIp = cfg["REMOTE_IP"] ?? state.RemoteIp;
if (int.TryParse(cfg["DEVICE_PORT"], out var dp)) state.DevicePort = dp;
if (int.TryParse(cfg["REMOTE_PORT"], out var rp)) state.RemotePort = rp;
if (int.TryParse(cfg["INTERVAL_MS"], out var ims)) state.IntervalMs = ims;
var pgnStr = cfg["PGN"];
if (!string.IsNullOrEmpty(pgnStr))
{
    var hex = pgnStr.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? pgnStr[2..] : pgnStr;
    if (uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
        System.Globalization.CultureInfo.InvariantCulture, out var pgn))
        state.DefaultPgn = pgn;
}
if (Enum.TryParse<OperationMode>(cfg["MODE"], true, out var m)) state.Mode = m;

app.UseWebSockets();

// Endpoint WebSocket para live updates
app.Map("/ws", async (HttpContext ctx, FrameBroadcaster broadcaster) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = 400;
        return;
    }
    var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    await broadcaster.HandleClient(ws, ctx.RequestAborted);
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapControllers();

app.Run();