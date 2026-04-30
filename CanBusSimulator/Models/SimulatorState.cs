namespace CanBusSimulator.Models;

public enum OperationMode
{
    Sensores,
    Archivo,
    Ambos
}

/// <summary>
/// Un sensor registrado por el usuario desde la ventana "GESTIONAR SENSORES".
/// Puede ser uno de los conocidos (RPM, VEL, TEMP, ...) o uno custom.
/// </summary>
public class SensorEntry
{
    public string CanId { get; set; } = "";
    public string Label { get; set; } = "";
    public string Unit { get; set; } = "";
    public double Value { get; set; }
    public bool Enabled { get; set; } = true;
    public bool IsBuiltin { get; set; } = true;
    public string? CustomDataHex { get; set; }
}

public class SimulatorState
{
    public string DeviceIp { get; set; } = "0.0.0.0";
    public int DevicePort { get; set; } = 4001;
    public string RemoteIp { get; set; } = "192.168.11.120";
    public int RemotePort { get; set; } = 3002;

    public int IntervalMs { get; set; } = 100;
    public uint DefaultPgn { get; set; } = 0xF004;
    public OperationMode Mode { get; set; } = OperationMode.Archivo;

    public bool Running { get; set; } = false;
    public bool Recording { get; set; } = false;
    public string? RecordingFile { get; set; }
    public string? PlaybackFile { get; set; }

    public long FrameCount { get; set; } = 0;
    public long HeartbeatCount { get; set; } = 0;
    public long ErrorCount { get; set; } = 0;

    // Sensores activos (default: los 3 de v3.0.0)
    public List<SensorEntry> Sensors { get; set; } = new()
    {
        new() { CanId = "18F00400", Label = "RPM MOTOR",     Unit = "rpm",  Value = 1500, Enabled = true },
        new() { CanId = "18FEF100", Label = "VELOCIDAD",     Unit = "km/h", Value = 60,   Enabled = true },
        new() { CanId = "18FEEE00", Label = "TEMP. REFRIG.", Unit = "°C",   Value = 90,   Enabled = true },
    };

    // Heartbeat J1939 TD (PGN 0xFEE6)
    public bool HeartbeatEnabled { get; set; } = true;
    public int HeartbeatIntervalMs { get; set; } = 1000;

    public DateTime StateChangedAt { get; set; } = DateTime.UtcNow;
}

public class ControlRequest
{
    public string? Action { get; set; }
    public string? DeviceIp { get; set; }
    public int? DevicePort { get; set; }
    public string? RemoteIp { get; set; }
    public int? RemotePort { get; set; }
    public int? IntervalMs { get; set; }
    public string? Pgn { get; set; }
    public string? Mode { get; set; }
    public string? PlaybackFile { get; set; }
}

public class StatusResponse
{
    public bool Running { get; set; }
    public bool Recording { get; set; }
    public string Mode { get; set; } = "";
    public string DeviceIp { get; set; } = "";
    public int DevicePort { get; set; }
    public string RemoteIp { get; set; } = "";
    public int RemotePort { get; set; }
    public int IntervalMs { get; set; }
    public string Pgn { get; set; } = "";
    public long Frames { get; set; }
    public long Heartbeats { get; set; }
    public long Errors { get; set; }
    public string? RecordingFile { get; set; }
    public string? PlaybackFile { get; set; }
    public DateTime StateChangedAt { get; set; }

    public List<SensorEntry> Sensors { get; set; } = new();
    public bool HeartbeatEnabled { get; set; }
    public int HeartbeatIntervalMs { get; set; }
}

public class SensorListRequest
{
    public List<SensorEntry> Sensors { get; set; } = new();
}
