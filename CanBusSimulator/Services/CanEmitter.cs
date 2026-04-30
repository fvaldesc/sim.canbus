using System.Net;
using System.Net.Sockets;
using CanBusSimulator.Models;

namespace CanBusSimulator.Services;

/// <summary>
/// Envía tramas CAN por UDP al destino remoto en formato 13 bytes.
/// </summary>
public class CanEmitter : IDisposable
{
    private readonly ILogger<CanEmitter> _log;
    private UdpClient? _udp;
    private IPEndPoint? _remote;

    public CanEmitter(ILogger<CanEmitter> log) => _log = log;

    public void Configure(string remoteIp, int remotePort, string deviceIp, int devicePort)
    {
        try
        {
            _udp?.Dispose();
            IPAddress bindAddr = deviceIp == "0.0.0.0" ? IPAddress.Any : IPAddress.Parse(deviceIp);
            _udp = new UdpClient(new IPEndPoint(bindAddr, devicePort));
            _remote = new IPEndPoint(IPAddress.Parse(remoteIp), remotePort);
            _log.LogInformation("Emitter configurado: bind={Bind}:{BP} → {RIP}:{RP}",
                bindAddr, devicePort, remoteIp, remotePort);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "No se pudo abrir socket UDP (bind={IP}:{Port})", deviceIp, devicePort);
            _udp = null;
        }
    }

    public async Task<bool> SendAsync(CanFrame frame, CancellationToken ct)
    {
        if (_udp is null || _remote is null) return false;
        try
        {
            var bytes = frame.ToUdpBytes();
            await _udp.SendAsync(bytes, bytes.Length, _remote).WaitAsync(ct);
            return true;
        }
        catch (Exception ex)
        {
            _log.LogWarning("UDP send falló: {Msg}", ex.Message);
            return false;
        }
    }

    public void Dispose() => _udp?.Dispose();
}
