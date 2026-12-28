using PalServerLauncher.Core;

namespace PalServerLauncher.Tests.Backend.Lifecycle;

public class ServerMetricsHistoryTests
{
    [Fact]
    public void ParseNumber_handles_metric_text()
    {
        Assert.Equal(60, ServerMetricsHistory.ParseNumber("60"));
        Assert.Equal(42.5, ServerMetricsHistory.ParseNumber("42.5 FPS"));
        Assert.Equal(0, ServerMetricsHistory.ParseNumber("-"));
    }

    [Fact]
    public void Add_save_load_and_clear_round_trip_samples()
    {
        var path = Path.Combine(Path.GetTempPath(), $"metrics_{Guid.NewGuid():N}.json");
        try
        {
            var history = new ServerMetricsHistory(path);
            history.Add(new ServerMetricsHistory.Sample(DateTime.UtcNow, 60, 25, 1024, 3), 24);
            Assert.Single(history.Samples);

            var reloaded = new ServerMetricsHistory(path);
            reloaded.Load(24);
            Assert.Single(reloaded.Samples);
            Assert.Equal(60, reloaded.Samples[0].Fps);

            reloaded.Clear();
            Assert.Empty(reloaded.Samples);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
