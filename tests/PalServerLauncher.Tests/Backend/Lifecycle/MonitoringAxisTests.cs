using PalServerLauncher.Core;

namespace PalServerLauncher.Tests.Backend.Lifecycle;

public class MonitoringAxisTests
{
    [Theory]
    [InlineData(MonitoringAxisKind.Fps, 60)]
    [InlineData(MonitoringAxisKind.Cpu, 100)]
    public void Fps_and_cpu_axes_use_their_fixed_maxima(MonitoringAxisKind kind, double expected)
    {
        Assert.Equal(expected, MonitoringAxis.GetMaximum(kind, new[] { 12d, 64d }));
    }

    [Theory]
    [InlineData(0, 256)]
    [InlineData(300, 512)]
    [InlineData(512, 512)]
    [InlineData(900, 1024)]
    public void Memory_axis_rounds_up_to_the_next_256_mib(double value, double expected)
    {
        Assert.Equal(expected, MonitoringAxis.GetMaximum(MonitoringAxisKind.Memory, new[] { value }));
    }

    [Theory]
    [InlineData(100, "100", "75", "50", "25", "0")]
    [InlineData(60, "60", "45", "30", "15", "0")]
    [InlineData(512, "512", "384", "256", "128", "0")]
    public void Axis_labels_cover_top_to_bottom(
        double maximum,
        string top,
        string upper,
        string middle,
        string lower,
        string bottom)
    {
        Assert.Equal(new[] { top, upper, middle, lower, bottom }, MonitoringAxis.GetLabels(maximum));
    }
}
