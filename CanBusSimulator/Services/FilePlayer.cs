using System.Globalization;
using CanBusSimulator.Models;

namespace CanBusSimulator.Services;

/// <summary>
/// Reproduce un archivo .hex grabado. Si no hay archivo, devuelve null.
/// </summary>
public class FilePlayer
{
    private readonly ILogger<FilePlayer> _log;
    private List<CanFrame> _frames = new();
    private int _pos = 0;
    public string? LoadedFile { get; private set; }
    public int TotalFrames => _frames.Count;
    public bool HasFile => _frames.Count > 0;

    public FilePlayer(ILogger<FilePlayer> log) => _log = log;

    public void Load(string path)
    {
        if (!File.Exists(path))
        {
            _log.LogWarning("Archivo {Path} no encontrado. Playback vacío.", path);
            _frames = new List<CanFrame>();
            LoadedFile = null;
            _pos = 0;
            return;
        }

        var list = new List<CanFrame>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;

            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;

            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var ts))
                continue;
            if (!uint.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id))
                continue;
            if (!byte.TryParse(parts[2], out var dlc)) continue;

            var hex = string.Concat(parts.Skip(3)).Replace(" ", "");
            var data = new byte[8];
            Array.Fill(data, (byte)0xFF);
            for (int i = 0; i < Math.Min(8, hex.Length / 2); i++)
            {
                if (byte.TryParse(hex.Substring(i * 2, 2),
                    NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
                    data[i] = b;
            }

            list.Add(new CanFrame
            {
                CanId = id, Dlc = dlc, Data = data,
                Timestamp = ts, Direction = "Tx"
            });
        }

        _frames = list;
        LoadedFile = list.Count > 0 ? path : null;
        _pos = 0;
        _log.LogInformation("Playback cargado: {File} · {N} frames", path, _frames.Count);
    }

    public void Unload()
    {
        _frames = new List<CanFrame>();
        LoadedFile = null;
        _pos = 0;
    }

    public CanFrame? Next()
    {
        if (_frames.Count == 0) return null;
        var f = _frames[_pos];
        _pos = (_pos + 1) % _frames.Count;
        return f;
    }

    public void Rewind() => _pos = 0;
}
