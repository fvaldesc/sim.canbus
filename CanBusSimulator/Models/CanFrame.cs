namespace CanBusSimulator.Models;

/// <summary>
/// Una trama CAN. Formato de transporte UDP: 13 bytes (4 CAN ID big-endian + 1 DLC + 8 data).
/// </summary>
public record CanFrame
{
    public uint CanId { get; init; }
    public byte Dlc { get; init; }
    public byte[] Data { get; init; } = new byte[8];
    public double Timestamp { get; init; }
    public string Direction { get; init; } = "Tx";

    /// <summary>PGN extraído del CAN ID (bits 8-15)</summary>
    public uint Pgn => (CanId >> 8) & 0xFFFF;

    /// <summary>CAN ID formateado en hex 8 chars</summary>
    public string CanIdHex => CanId.ToString("X8");

    /// <summary>Data formateada en hex con espacios (ej: "FF 7D 7D 82 FF FF FF FF")</summary>
    public string DataHex => string.Join(" ", Data.Take(Dlc).Select(b => b.ToString("X2")));

    /// <summary>Serializa al formato UDP de 13 bytes</summary>
    public byte[] ToUdpBytes()
    {
        var buf = new byte[13];
        buf[0] = (byte)((CanId >> 24) & 0xFF);
        buf[1] = (byte)((CanId >> 16) & 0xFF);
        buf[2] = (byte)((CanId >>  8) & 0xFF);
        buf[3] = (byte)( CanId        & 0xFF);
        buf[4] = Dlc;
        Array.Copy(Data, 0, buf, 5, Math.Min(8, Data.Length));
        return buf;
    }

    /// <summary>Línea para archivos .hex: "timestamp  canid  dlc  data"</summary>
    public string ToHexLine() =>
        $"{Timestamp:F6}  {CanIdHex}  {Dlc}  {DataHex}";
}
