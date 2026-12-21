namespace PalServerLauncher.Core;

public enum MonitoringAxisKind
{
    Fps,
    Cpu,
    Memory,
}

public static class MonitoringAxis
{
    public static double GetMaximum(MonitoringAxisKind kind, IReadOnlyList<double> values)
    {
        if (kind == MonitoringAxisKind.Fps)
            return 60d;
        if (kind == MonitoringAxisKind.Cpu)
            return 100d;

        var maximum = values.Count == 0 ? 0d : values.Max();
        if (maximum <= 0d)
            return 256d;
        return Math.Ceiling(maximum / 256d) * 256d;
    }

    public static IReadOnlyList<string> GetLabels(double maximum) =>
        new[]
        {
            Format(maximum),
            Format(maximum * 0.75d),
            Format(maximum * 0.50d),
            Format(maximum * 0.25d),
            "0",
        };

    private static string Format(double value) =>
        value.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
}
