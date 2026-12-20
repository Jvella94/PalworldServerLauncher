using System.Globalization;
using System.IO;
using System.Text.Json;

namespace PalServerLauncher.Core;

public sealed class ServerMetricsHistory
{
    public sealed record Sample(DateTime TimestampUtc, double Fps, double CpuPercent, double MemoryBytes, int Players);

    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<Sample> _samples = new();

    public ServerMetricsHistory(string path) => _path = path;

    public IReadOnlyList<Sample> Samples
    {
        get { lock (_gate) return _samples.ToArray(); }
    }

    public void Load(int maxHours)
    {
        try
        {
            if (!File.Exists(_path))
                return;
            var loaded = JsonSerializer.Deserialize<List<Sample>>(File.ReadAllText(_path)) ?? new();
            var cutoff = DateTime.UtcNow.AddHours(-Math.Max(1, maxHours));
            lock (_gate)
            {
                _samples.Clear();
                _samples.AddRange(loaded.Where(s => s.TimestampUtc >= cutoff));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            lock (_gate) _samples.Clear();
        }
    }

    public void Add(Sample sample, int maxHours)
    {
        lock (_gate)
        {
            _samples.Add(sample);
            var cutoff = DateTime.UtcNow.AddHours(-Math.Max(1, maxHours));
            _samples.RemoveAll(s => s.TimestampUtc < cutoff);
            while (_samples.Count > 2880)
                _samples.RemoveAt(0);
        }
        Save();
    }

    public void Clear()
    {
        lock (_gate) _samples.Clear();
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var options = new JsonSerializerOptions { WriteIndented = true };
            lock (_gate)
                File.WriteAllText(_path, JsonSerializer.Serialize(_samples, options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static double ParseNumber(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "-" || text.Contains("REST", StringComparison.OrdinalIgnoreCase))
            return 0;
        var digits = new string(text.TakeWhile(c => char.IsDigit(c) || c == '.' || c == ',' || c == '-').ToArray());
        return double.TryParse(digits.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value : 0;
    }
}
