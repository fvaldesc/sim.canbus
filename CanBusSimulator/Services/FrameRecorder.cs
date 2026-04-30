using CanBusSimulator.Models;

namespace CanBusSimulator.Services;

public class FrameRecorder : IDisposable
{
    private readonly ILogger<FrameRecorder> _log;
    private readonly IConfiguration _cfg;
    private StreamWriter? _writer;
    private string? _path;
    public bool IsRecording => _writer is not null;

    public FrameRecorder(ILogger<FrameRecorder> log, IConfiguration cfg)
    {
        _log = log;
        _cfg = cfg;
    }

    public string Start()
    {
        Stop();
        var dataDir = _cfg["DATA_DIR"] ?? "data";
        if (!Path.IsPathRooted(dataDir))
            dataDir = Path.Combine(AppContext.BaseDirectory, dataDir);
        Directory.CreateDirectory(dataDir);

        var filename = $"rec_{DateTime.Now:yyyyMMdd_HHmmss}.hex";
        _path = Path.Combine(dataDir, filename);
        _writer = new StreamWriter(_path) { AutoFlush = true };
        _writer.WriteLine($"# CAN BUS recording - {DateTime.Now:O}");
        _writer.WriteLine("# format: timestamp  can_id_hex  dlc  data_hex");
        _log.LogInformation("Record start: {Path}", _path);
        return _path;
    }

    public void Stop()
    {
        if (_writer is not null)
        {
            _log.LogInformation("Record stop: {Path}", _path);
            _writer.Dispose();
            _writer = null;
            _path = null;
        }
    }

    public void Record(CanFrame frame)
    {
        if (_writer is null) return;
        try { _writer.WriteLine(frame.ToHexLine()); }
        catch (Exception ex) { _log.LogWarning("Error escribiendo frame: {Msg}", ex.Message); }
    }

    public void Dispose() => Stop();
}
