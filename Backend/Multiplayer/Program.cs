using System.Collections.Concurrent;
using ChessMaster.Data;
using ChessMaster.GameServer;
using ChessMaster.Multiplayer;
using ChessMaster.Protocol;

Hosting.ReportFatalErrors();
if (await Hosting.IsHealthCheck(args)) return;
var builder = WebApplication.CreateBuilder(args);
builder.AddChessDatabase();
builder.AddChessRedis();
builder.AddForwardedHeaders();
builder.Services.AddSingleton<Tokens>();
builder.Services.AddSingleton<Backend>();
builder.Services.AddSingleton(new HubOptions
{
    ServerName = "ChessMaster Online", AllowOpenRooms = false,
    MaxConnections = builder.Configuration.GetValue("Hub:MaxConnections", 5000),
    Session = new ChessMaster.GameServer.SessionOptions
    {
        ReconnectGraceSeconds = builder.Configuration.GetValue("Hub:ReconnectGraceSeconds", 60),
        FirstMoveTimeoutSeconds = builder.Configuration.GetValue("Hub:FirstMoveTimeoutSeconds", 60)
    }
});
builder.Services.AddSingleton(s => new GameHub(s.GetRequiredService<HubOptions>(), s.GetRequiredService<Backend>(), s.GetRequiredService<Backend>().Now));
builder.Services.AddHostedService<Worker>();

var app = builder.Build();
app.UseForwardedHeaders();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.MapChessHealth();

int perAddress = builder.Configuration.GetValue("Hub:ConnectionsPerAddress", 40);
var open = new ConcurrentDictionary<string, int>();
var hub = app.Services.GetRequiredService<GameHub>();
app.Map(ProtocolInfo.WebSocketPath, async context =>
{
    if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = StatusCodes.Status400BadRequest; return; }
    string address = context.Connection.RemoteIpAddress?.ToString() ?? "?";
    try
    {
        if (open.AddOrUpdate(address, 1, (_, n) => n + 1) > perAddress) { context.Response.StatusCode = StatusCodes.Status429TooManyRequests; return; }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        await new SocketChannel(socket).Run(hub, app.Lifetime.ApplicationStopping);
    }
    finally { if (open.AddOrUpdate(address, 0, (_, n) => n - 1) <= 0) open.TryRemove(new KeyValuePair<string, int>(address, 0)); }
});
app.Run();
