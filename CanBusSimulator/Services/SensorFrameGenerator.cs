using System.Globalization;
using CanBusSimulator.Models;

namespace CanBusSimulator.Services;

/// <summary>
/// Generador de tramas para modo SENSORES.
/// - Cicla SOLO por los sensores habilitados en SimulatorState.Sensors.
/// - Respeta el valor que el usuario setea en cada sensor.
/// - Emite heartbeat J1939 TD (PGN 0xFEE6) cada N ms.
/// </summary>
public class SensorFrameGenerator
{
    private readonly SimulatorState _state;
    private int _idx = 0;
    private DateTime _start = DateTime.UtcNow;
    private DateTime _lastHeartbeat = DateTime.MinValue;

    public SensorFrameGenerator(SimulatorState state) => _state = state;

    public void Reset()
    {
        _idx = 0;
        _start = DateTime.UtcNow;
        _lastHeartbeat = DateTime.MinValue;
    }

    public CanFrame? Next(long frameNumber)
    {
        var t = (DateTime.UtcNow - _start).TotalSeconds;

        // ¿Toca heartbeat TD?
        if (_state.HeartbeatEnabled)
        {
            var since = (DateTime.UtcNow - _lastHeartbeat).TotalMilliseconds;
            if (since >= _state.HeartbeatIntervalMs)
            {
                _lastHeartbeat = DateTime.UtcNow;
                return BuildTimeDateFrame(t);
            }
        }

        // Siguiente sensor habilitado
        List<SensorEntry> active;
        lock (_state) { active = _state.Sensors.Where(s => s.Enabled).ToList(); }

        if (active.Count == 0) return null;

        var sensor = active[_idx % active.Count];
        _idx++;

        return BuildFrameFor(sensor, t);
    }

    // J1939 Time/Date - PGN 0xFEE6 - CAN ID 0x18FEE600
    // Formato SAE J1939-71:
    //   byte 0: Seconds (0.25 s/bit)
    //   byte 1: Minutes
    //   byte 2: Hours
    //   byte 3: Month
    //   byte 4: Day (0.25 day/bit → día * 4)
    //   byte 5: Year (offset 1985)
    //   byte 6: Local minute offset (offset -125)
    //   byte 7: Local hour offset (offset -125)
    private CanFrame BuildTimeDateFrame(double t)
    {
        var now = DateTime.Now;
        var d = new byte[8];
        d[0] = (byte)Math.Clamp(now.Second / 0.25, 0, 255);
        d[1] = (byte)now.Minute;
        d[2] = (byte)now.Hour;
        d[3] = (byte)now.Month;
        d[4] = (byte)(now.Day * 4);
        d[5] = (byte)Math.Clamp(now.Year - 1985, 0, 250);
        d[6] = 125; // minute offset = 0 → raw 125
        d[7] = 125; // hour offset   = 0 → raw 125

        return new CanFrame
        {
            CanId = 0x18FEE600,
            Dlc = 8,
            Data = d,
            Timestamp = t,
            Direction = "Tx"
        };
    }

    private CanFrame BuildFrameFor(SensorEntry s, double t)
    {
        if (!uint.TryParse(s.CanId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id))
            id = 0x18FFFF00;

        var data = new byte[8];
        Array.Fill(data, (byte)0xFF);

        if (!s.IsBuiltin)
        {
            if (!string.IsNullOrWhiteSpace(s.CustomDataHex))
            {
                var hex = s.CustomDataHex.Replace(" ", "").Replace("-", "");
                for (int i = 0; i < Math.Min(8, hex.Length / 2); i++)
                {
                    if (byte.TryParse(hex.Substring(i * 2, 2),
                        NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
                        data[i] = b;
                }
            }
            else
            {
                // sin custom hex: poner valor en bytes 0-1 LE
                ushort raw = (ushort)Math.Clamp(s.Value, 0, 65535);
                data[0] = (byte)(raw & 0xFF);
                data[1] = (byte)((raw >> 8) & 0xFF);
            }
            return new CanFrame { CanId = id, Dlc = 8, Data = data, Timestamp = t, Direction = "Tx" };
        }

        double v = s.Value;
        switch (id)
        {
            case 0x18F00400: // EEC1 - RPM (bytes 3-4, 0.125 rpm/bit)
                {
                    ushort raw = (ushort)Math.Clamp(v / 0.125, 0, 65535);
                    data[3] = (byte)(raw & 0xFF);
                    data[4] = (byte)((raw >> 8) & 0xFF);
                    data[1] = 0x7D; data[2] = 0x7D;
                    break;
                }
            case 0x18FEF100: // CCVS - Speed (bytes 1-2, 1/256 km/h)
                {
                    ushort raw = (ushort)Math.Clamp(v * 256, 0, 65535);
                    data[1] = (byte)(raw & 0xFF);
                    data[2] = (byte)((raw >> 8) & 0xFF);
                    data[0] = 0xF0;
                    break;
                }
            case 0x18FEE500: // Hours (bytes 0-3, 0.05 h/bit)
                {
                    uint raw = (uint)Math.Clamp(v / 0.05, 0, uint.MaxValue);
                    data[0] = (byte)(raw & 0xFF);
                    data[1] = (byte)((raw >> 8) & 0xFF);
                    data[2] = (byte)((raw >> 16) & 0xFF);
                    data[3] = (byte)((raw >> 24) & 0xFF);
                    break;
                }
            case 0x18FEEE00: // ET1 - coolant (byte 0, offset -40)
                data[0] = (byte)Math.Clamp(v + 40, 0, 255);
                break;
            case 0x18FEF700: // VEP1 - battery (bytes 4-5, 0.05 V/bit)
                {
                    ushort raw = (ushort)Math.Clamp(v / 0.05, 0, 65535);
                    data[4] = (byte)(raw & 0xFF);
                    data[5] = (byte)((raw >> 8) & 0xFF);
                    data[1] = 0x88; data[2] = 0x4B;
                    break;
                }
            case 0x18FEEF00: // LFE1 - oil pressure (byte 3, 4 kPa/bit)
                data[3] = (byte)Math.Clamp(v / 4, 0, 255);
                data[0] = 0x7D;
                break;
            case 0x18FEF200: // LFC - fuel consumption (bytes 0-1, 0.05 L/h)
                {
                    ushort raw = (ushort)Math.Clamp(v / 0.05, 0, 65535);
                    data[0] = (byte)(raw & 0xFF);
                    data[1] = (byte)((raw >> 8) & 0xFF);
                    break;
                }
            case 0x18FED500: // AMB - ambient (byte 1, offset -40)
                data[1] = (byte)Math.Clamp(v + 40, 0, 255);
                break;
            case 0x18EBFF00: // TP.DT
                data[0] = (byte)Math.Clamp(v, 0, 255);
                data[1] = 0x10;
                break;
            default:
                {
                    ushort raw = (ushort)Math.Clamp(v, 0, 65535);
                    data[0] = (byte)(raw & 0xFF);
                    data[1] = (byte)((raw >> 8) & 0xFF);
                    break;
                }
        }

        return new CanFrame { CanId = id, Dlc = 8, Data = data, Timestamp = t, Direction = "Tx" };
    }
}
