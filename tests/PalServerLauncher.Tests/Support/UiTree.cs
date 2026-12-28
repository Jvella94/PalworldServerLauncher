using System.Windows;

namespace PalServerLauncher.Tests.Support;

/// <summary>Tree walking shared by the WPF tests. Import with <c>using static</c> to call it unqualified.</summary>
internal static class UiTree
{
    /// <summary>Every logical descendant of <paramref name="parent"/>, depth first. Logical, not visual, so it works
    /// on pages that were never laid out or shown.</summary>
    public static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
