using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;
using CanBusSimulator.Models;

namespace CanBusSimulator.Services;

public class FrameBroadcaster
{
    private readonly ILogger<FrameBroadcaster> _log;
    private readonly ConcurrentDictionary<Guid, WebSocket> _clients = new();
    private readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public FrameBroadcaster(ILogger<FrameBroadcaster> log) => _log = log;

    public async Task HandleClient(WebSocket ws, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        _clients[id] = ws;
        _log.LogInformation("WS client conectado ({Count} activos)", _clients.Count);

        var buffer = new byte[1024];
        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch (Exception ex) { _log.LogDebug("WS client loop error: {Msg}", ex.Message); }
        finally
        {
            _clients.TryRemove(id, out _);
            _log.LogInformation("WS client desconectado ({Count} activos)", _clients.Count);
            try { if (ws.State == WebSocketState.Open) await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
        }
    }

    public async Task BroadcastFrameAsync(CanFrame f)
    {
        var obj = new
        {
            type = "frame",
            time = f.Timestamp,
            canId = f.CanIdHex,
            dir = f.Direction,
            dlc = f.Dlc,
            data = f.DataHex
        };
        await BroadcastAsync(obj);
    }

    public async Task BroadcastStatusAsync(object status)
        => await BroadcastAsync(new { type = "status", status });

    public async Task BroadcastCountersAsync(long frames, long heartbeats, long errors)
        => await BroadcastAsync(new { type = "counters", frames, heartbeats, errors });

    private async Task BroadcastAsync(object payload)
    {
        if (_clients.IsEmpty) return;
        var json = JsonSerializer.Serialize(payload, _json);
        var bytes = Encoding.UTF8.GetBytes(json);
        var dead = new List<Guid>();

        foreach (var kv in _clients)
        {
            var ws = kv.Value;
            if (ws.State != WebSocketState.Open) { dead.Add(kv.Key); continue; }
            try
            {
                await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch { dead.Add(kv.Key); }
        }
        foreach (var id in dead) _clients.TryRemove(id, out _);
    }
}
