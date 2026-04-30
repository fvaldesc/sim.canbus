using CanBusSimulator.Models;

namespace CanBusSimulator.Services;

public class SimulatorEngine : BackgroundService
{
    private readonly SimulatorState _state;
    private readonly CanEmitter _emitter;
    private readonly SensorFrameGenerator _sensor;
    private readonly FilePlayer _player;
    private readonly FrameRecorder _recorder;
    private readonly FrameBroadcaster _broadcaster;
    private readonly ILogger<SimulatorEngine> _log;
    private readonly object _stateLock = new();
    private DateTime _startTime = DateTime.UtcNow;

    public SimulatorEngine(
        SimulatorState state,
        CanEmitter emitter,
        SensorFrameGenerator sensor,
        FilePlayer player,
        FrameRecorder recorder,
        FrameBroadcaster broadcaster,
        ILogger<SimulatorEngine> log)
    {
        _state = state;
        _emitter = emitter;
        _sensor = sensor;
        _player = player;
        _recorder = recorder;
        _broadcaster = broadcaster;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _emitter.Configure(_state.RemoteIp, _state.RemotePort, _state.DeviceIp, _state.DevicePort);
        _log.LogInformation("SimulatorEngine iniciado. Esperando comando start.");

        while (!stoppingToken.IsCancellationRequested)
        {
            int interval;
            bool running;
            OperationMode mode;

            lock (_stateLock)
            {
                running = _state.Running;
                mode = _state.Mode;
                interval = Math.Max(10, _state.IntervalMs);
            }

            if (!running)
            {
                await Task.Delay(100, stoppingToken);
                continue;
            }

            try
            {
                var frame = NextFrame(mode);
                if (frame is not null)
                {
                    var ok = await _emitter.SendAsync(frame, stoppingToken);
                    if (ok)
                    {
                        lock (_stateLock)
                        {
                            _state.FrameCount++;
                            if (IsHeartbeat(frame)) _state.HeartbeatCount++;
                        }
                        _recorder.Record(frame);
                        await _broadcaster.BroadcastFrameAsync(frame);
                    }
                    else
                    {
                        lock (_stateLock) { _state.ErrorCount++; }
                    }

                    long f, h, e;
                    lock (_stateLock) { f = _state.FrameCount; h = _state.HeartbeatCount; e = _state.ErrorCount; }
                    await _broadcaster.BroadcastCountersAsync(f, h, e);
                }
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Error en loop del simulador");
                lock (_stateLock) { _state.ErrorCount++; }
            }

            await Task.Delay(interval, stoppingToken);
        }
    }

    private CanFrame? NextFrame(OperationMode mode)
    {
        long frameNum;
        lock (_stateLock) { frameNum = _state.FrameCount; }
        var t = (DateTime.UtcNow - _startTime).TotalSeconds;

        CanFrame? frame = mode switch
        {
            OperationMode.Sensores => _sensor.Next(frameNum),
            OperationMode.Archivo  => _player.Next(),
            OperationMode.Ambos    => (frameNum % 2 == 0) ? _sensor.Next(frameNum) : _player.Next(),
            _ => null
        };

        if (frame is null) return null;
        return frame with { Timestamp = t };
    }

    private static bool IsHeartbeat(CanFrame f)
        => f.Pgn == 0xFEE6 || f.Pgn == 0xF004;

    public (bool ok, string? error) Start()
    {
        lock (_stateLock)
        {
            var mode = _state.Mode;

            if (mode is OperationMode.Archivo or OperationMode.Ambos)
            {
                if (!_player.HasFile)
                {
                    var samplePath = _state.PlaybackFile
                        ?? Path.Combine(AppContext.BaseDirectory, "data", "sample.hex");

                    if (File.Exists(samplePath))
                    {
                        _player.Load(samplePath);
                        _state.PlaybackFile = samplePath;
                    }
                }

                if (!_player.HasFile)
                {
                    var msg = mode == OperationMode.Archivo
                        ? "No hay archivo .hex cargado. Subí o cargá uno desde la pestaña ARCHIVOS."
                        : "Modo AMBOS requiere un archivo .hex. Subí o cargá uno.";
                    _log.LogWarning("START rechazado: {Msg}", msg);
                    return (false, msg);
                }
            }

            if (mode == OperationMode.Sensores)
            {
                if (!_state.Sensors.Any(s => s.Enabled) && !_state.HeartbeatEnabled)
                    return (false, "No hay sensores habilitados ni heartbeat.");
            }

            _state.Running = true;
            _state.StateChangedAt = DateTime.UtcNow;
            _startTime = DateTime.UtcNow;
        }
        _sensor.Reset();
        _log.LogInformation("Simulator START · modo={Mode}", _state.Mode);
        return (true, null);
    }

    public void Stop()
    {
        lock (_stateLock) { _state.Running = false; _state.StateChangedAt = DateTime.UtcNow; }
        _log.LogInformation("Simulator STOP");
    }

    public void Reconfigure(string? deviceIp, int? devicePort, string? remoteIp, int? remotePort)
    {
        lock (_stateLock)
        {
            if (deviceIp   is not null) _state.DeviceIp = deviceIp;
            if (devicePort is not null) _state.DevicePort = devicePort.Value;
            if (remoteIp   is not null) _state.RemoteIp = remoteIp;
            if (remotePort is not null) _state.RemotePort = remotePort.Value;
        }
        _emitter.Configure(_state.RemoteIp, _state.RemotePort, _state.DeviceIp, _state.DevicePort);
    }

    public string StartRecording()
    {
        var path = _recorder.Start();
        lock (_stateLock) { _state.Recording = true; _state.RecordingFile = path; }
        return path;
    }

    public void StopRecording()
    {
        _recorder.Stop();
        lock (_stateLock) { _state.Recording = false; _state.RecordingFile = null; }
    }

    public void ResetCounters()
    {
        lock (_stateLock)
        {
            _state.FrameCount = 0;
            _state.HeartbeatCount = 0;
            _state.ErrorCount = 0;
        }
    }

    public void SetMode(OperationMode mode) { lock (_stateLock) { _state.Mode = mode; } }
    public void SetInterval(int ms) { lock (_stateLock) { _state.IntervalMs = Math.Max(10, ms); } }
    public void SetPgn(uint pgn) { lock (_stateLock) { _state.DefaultPgn = pgn; } }

    public void LoadPlaybackFile(string path)
    {
        _player.Load(path);
        lock (_stateLock) { _state.PlaybackFile = _player.HasFile ? path : null; }
    }

    public StatusResponse GetStatus()
    {
        lock (_stateLock)
        {
            return new StatusResponse
            {
                Running = _state.Running,
                Recording = _state.Recording,
                Mode = _state.Mode.ToString().ToLowerInvariant(),
                DeviceIp = _state.DeviceIp,
                DevicePort = _state.DevicePort,
                RemoteIp = _state.RemoteIp,
                RemotePort = _state.RemotePort,
                IntervalMs = _state.IntervalMs,
                Pgn = "0x" + _state.DefaultPgn.ToString("X4"),
                Frames = _state.FrameCount,
                Heartbeats = _state.HeartbeatCount,
                Errors = _state.ErrorCount,
                RecordingFile = _state.RecordingFile,
                PlaybackFile = _state.PlaybackFile,
                StateChangedAt = _state.StateChangedAt,
                Sensors = _state.Sensors.Select(s => new SensorEntry
                {
                    CanId = s.CanId, Label = s.Label, Unit = s.Unit,
                    Value = s.Value, Enabled = s.Enabled,
                    IsBuiltin = s.IsBuiltin, CustomDataHex = s.CustomDataHex
                }).ToList(),
                HeartbeatEnabled = _state.HeartbeatEnabled,
                HeartbeatIntervalMs = _state.HeartbeatIntervalMs,
            };
        }
    }

    public List<SensorEntry> GetSensors()
    {
        lock (_stateLock) { return _state.Sensors.ToList(); }
    }

    public void SetSensors(List<SensorEntry> sensors)
    {
        lock (_stateLock)
        {
            _state.Sensors = sensors.Select(s => new SensorEntry
            {
                CanId = s.CanId?.ToUpperInvariant() ?? "",
                Label = s.Label ?? "",
                Unit = s.Unit ?? "",
                Value = s.Value,
                Enabled = s.Enabled,
                IsBuiltin = s.IsBuiltin,
                CustomDataHex = s.CustomDataHex
            }).ToList();
        }
        _log.LogInformation("Sensores: {N} total, {A} activos",
            _state.Sensors.Count, _state.Sensors.Count(s => s.Enabled));
    }

    public bool UpdateSensor(string canId, double? value, bool? enabled)
    {
        lock (_stateLock)
        {
            var s = _state.Sensors.FirstOrDefault(x =>
                x.CanId.Equals(canId, StringComparison.OrdinalIgnoreCase));
            if (s is null) return false;
            if (value.HasValue)   s.Value = value.Value;
            if (enabled.HasValue) s.Enabled = enabled.Value;
            return true;
        }
    }

    public void SetHeartbeat(bool? enabled, int? intervalMs)
    {
        lock (_stateLock)
        {
            if (enabled.HasValue)    _state.HeartbeatEnabled = enabled.Value;
            if (intervalMs.HasValue) _state.HeartbeatIntervalMs = Math.Max(100, intervalMs.Value);
        }
    }
}
