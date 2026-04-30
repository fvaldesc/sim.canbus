using System.Globalization;
using CanBusSimulator.Models;
using CanBusSimulator.Services;
using Microsoft.AspNetCore.Mvc;

namespace CanBusSimulator.Controllers;

[ApiController]
[Route("")]
public class ControlController : ControllerBase
{
    private readonly SimulatorEngine _engine;
    private readonly FrameBroadcaster _broadcaster;
    private readonly ILogger<ControlController> _log;
    private readonly IConfiguration _cfg;

    public ControlController(SimulatorEngine engine, FrameBroadcaster broadcaster,
                             ILogger<ControlController> log, IConfiguration cfg)
    {
        _engine = engine;
        _broadcaster = broadcaster;
        _log = log;
        _cfg = cfg;
    }

    [HttpGet("status")]
    public ActionResult<StatusResponse> GetStatus() => _engine.GetStatus();

    [HttpPost("control")]
    public async Task<IActionResult> Control([FromBody] ControlRequest req)
    {
        if (req.DeviceIp is not null || req.DevicePort is not null
            || req.RemoteIp is not null || req.RemotePort is not null)
        {
            _engine.Reconfigure(req.DeviceIp, req.DevicePort, req.RemoteIp, req.RemotePort);
        }

        if (req.IntervalMs is int ms) _engine.SetInterval(ms);

        if (!string.IsNullOrEmpty(req.Pgn))
        {
            var hex = req.Pgn.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? req.Pgn[2..] : req.Pgn;
            if (uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var p))
                _engine.SetPgn(p);
            else return BadRequest(new { error = "PGN inválido (hex esperado)" });
        }

        if (!string.IsNullOrEmpty(req.Mode))
        {
            if (!Enum.TryParse<OperationMode>(req.Mode, ignoreCase: true, out var m))
                return BadRequest(new { error = "Mode debe ser sensores | archivo | ambos" });
            _engine.SetMode(m);
        }

        if (!string.IsNullOrEmpty(req.PlaybackFile))
        {
            // Si es solo un nombre (sin separadores de path), construir ruta completa
            var pf = req.PlaybackFile;
            if (!pf.Contains('/') && !pf.Contains('\\'))
                pf = Path.Combine(GetDataDir(), pf);
            _engine.LoadPlaybackFile(pf);
        }

        switch (req.Action?.ToLowerInvariant())
        {
            case "start":
                {
                    var (ok, err) = _engine.Start();
                    if (!ok) return BadRequest(new { error = err ?? "No se pudo iniciar" });
                    break;
                }
            case "stop":           _engine.Stop(); break;
            case "record_start":   _engine.StartRecording(); break;
            case "record_stop":    _engine.StopRecording(); break;
            case "reset_counters": _engine.ResetCounters(); break;
            case null: case "": break;
            default: return BadRequest(new { error = $"Acción desconocida: {req.Action}" });
        }

        var status = _engine.GetStatus();
        await _broadcaster.BroadcastStatusAsync(status);
        return Ok(status);
    }

    // ---------- SENSORES ----------

    [HttpGet("sensors")]
    public IActionResult GetSensors()
    {
        var st = _engine.GetStatus();
        return Ok(new
        {
            sensors = _engine.GetSensors(),
            heartbeat = new
            {
                enabled = st.HeartbeatEnabled,
                intervalMs = st.HeartbeatIntervalMs,
                canId = "18FEE600",
                pgn = "0xFEE6",
                description = "J1939 TD (Time/Date)"
            }
        });
    }

    [HttpPost("sensors")]
    public IActionResult SetSensors([FromBody] SensorListRequest req)
    {
        _engine.SetSensors(req.Sensors ?? new List<SensorEntry>());
        return Ok(new { sensors = _engine.GetSensors() });
    }

    public class SensorUpdate
    {
        public string CanId { get; set; } = "";
        public double? Value { get; set; }
        public bool? Enabled { get; set; }
    }

    [HttpPatch("sensors")]
    public IActionResult PatchSensor([FromBody] SensorUpdate u)
    {
        if (string.IsNullOrWhiteSpace(u.CanId))
            return BadRequest(new { error = "canId requerido" });

        var ok = _engine.UpdateSensor(u.CanId, u.Value, u.Enabled);
        if (!ok) return NotFound(new { error = $"Sensor {u.CanId} no existe" });
        _log.LogInformation("Sensor {CanId} actualizado: value={Value} enabled={Enabled}",
            u.CanId, u.Value, u.Enabled);
        return Ok(new { sensors = _engine.GetSensors() });
    }

    public class HeartbeatRequest
    {
        public bool? Enabled { get; set; }
        public int? IntervalMs { get; set; }
    }

    [HttpPost("heartbeat")]
    public IActionResult SetHeartbeat([FromBody] HeartbeatRequest req)
    {
        _engine.SetHeartbeat(req.Enabled, req.IntervalMs);
        var st = _engine.GetStatus();
        return Ok(new { enabled = st.HeartbeatEnabled, intervalMs = st.HeartbeatIntervalMs });
    }

    // ---------- ARCHIVOS (cualquier extensión) ----------

    [HttpPost("upload")]
    [RequestSizeLimit(50_000_000)]
    public async Task<IActionResult> Upload([FromQuery] string? name, [FromQuery] bool load = true)
    {
        var dataDir = GetDataDir();
        Directory.CreateDirectory(dataDir);
        var filename = string.IsNullOrWhiteSpace(name)
            ? $"upload_{DateTime.Now:yyyyMMdd_HHmmss}.bin"
            : Path.GetFileName(name);
        var path = Path.Combine(dataDir, filename);

        using (var fs = System.IO.File.Create(path))
            await Request.Body.CopyToAsync(fs);

        if (load) _engine.LoadPlaybackFile(path);
        _log.LogInformation("Archivo subido: {Path} (load={Load})", path, load);
        return Ok(new { path, loaded = load });
    }

    [HttpGet("files")]
    public IActionResult ListFiles()
    {
        var dataDir = GetDataDir();
        if (!Directory.Exists(dataDir)) return Ok(Array.Empty<object>());
        var files = Directory.GetFiles(dataDir, "*.*", SearchOption.TopDirectoryOnly)
            .Select(p => new FileInfo(p))
            .Where(f => !f.Name.StartsWith(".") && (f.Attributes & FileAttributes.Hidden) == 0)
            .OrderByDescending(f => f.LastWriteTime)
            .Select(f => new
            {
                name = f.Name,
                path = f.FullName,
                ext = f.Extension.ToLowerInvariant().TrimStart('.'),
                sizeKb = Math.Round(f.Length / 1024.0, 1),
                modified = f.LastWriteTimeUtc
            });
        return Ok(files);
    }

    [HttpGet("files/download")]
    public IActionResult Download([FromQuery] string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return BadRequest(new { error = "Falta el parámetro 'name'" });
        var safeName = Path.GetFileName(name);
        var dataDir = GetDataDir();
        var path = Path.Combine(dataDir, safeName);
        if (!System.IO.File.Exists(path))
            return NotFound(new { error = $"Archivo no encontrado: {safeName}" });
        var bytes = System.IO.File.ReadAllBytes(path);
        return File(bytes, "application/octet-stream", safeName);
    }

    [HttpDelete("files")]
    public IActionResult DeleteFile([FromQuery] string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return BadRequest(new { error = "Falta el parámetro 'name'" });
        var safeName = Path.GetFileName(name);
        var dataDir = GetDataDir();
        var path = Path.Combine(dataDir, safeName);
        if (!System.IO.File.Exists(path))
            return NotFound(new { error = $"No existe: {safeName}" });
        try
        {
            System.IO.File.Delete(path);
            _log.LogInformation("Archivo borrado: {Path}", path);
            return Ok(new { deleted = safeName });
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Error borrando {Path}", path);
            return StatusCode(500, new { error = ex.Message });
        }
    }

    private string GetDataDir()
    {
        var d = _cfg["DATA_DIR"] ?? "data";
        if (!Path.IsPathRooted(d))
            d = Path.Combine(AppContext.BaseDirectory, d);
        return d;
    }
}
