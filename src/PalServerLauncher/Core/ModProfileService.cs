using System.Text.Json;
using PalServerLauncher.Config;

namespace PalServerLauncher.Core;

/// <summary>Export/import for a launcher-owned mod setup. Profiles contain settings and mod metadata, never
/// Steam credentials or downloaded mod files.</summary>
public static class ModProfileService
{
    public const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public sealed record ModProfile(int FormatVersion, bool ModsEnabled, IReadOnlyList<ModEntry> Mods);

    public static string Export(bool modsEnabled, IEnumerable<ModEntry> mods)
    {
        var ordered = mods
            .Select(mod => mod.Clone())
            .OrderBy(mod => mod.LoadOrder)
            .ThenBy(mod => mod.ModName, StringComparer.OrdinalIgnoreCase)
            .Select((mod, index) => CloneWithLoadOrder(mod, index))
            .ToList();
        return JsonSerializer.Serialize(new ModProfile(CurrentFormatVersion, modsEnabled, ordered), JsonOptions);
    }

    public static bool TryImport(string json, out ModProfile profile, out string error)
    {
        profile = new ModProfile(CurrentFormatVersion, false, Array.Empty<ModEntry>());
        error = "";
        try
        {
            var parsed = JsonSerializer.Deserialize<ModProfile>(json, JsonOptions);
            if (parsed is null)
            {
                error = "The profile is empty.";
                return false;
            }
            if (parsed.FormatVersion != CurrentFormatVersion)
            {
                error = $"This profile format ({parsed.FormatVersion}) is not supported.";
                return false;
            }
            if (parsed.Mods is null)
            {
                error = "The profile does not contain a mod list.";
                return false;
            }

            var mods = parsed.Mods
                .Where(mod => mod is not null)
                .Select((mod, index) => NormalizeImportedMod(mod, index))
                .ToList();
            profile = new ModProfile(CurrentFormatVersion, parsed.ModsEnabled, mods);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    public static IReadOnlyList<string> ValidateDependencies(
        IEnumerable<ModEntry> mods,
        IEnumerable<ModEntry>? extraEnabled = null)
    {
        var all = mods.Concat(extraEnabled ?? Array.Empty<ModEntry>())
            .Where(mod => mod.Enabled)
            .ToList();
        var available = new HashSet<string>(
            all.Select(mod => mod.PackageName).Where(name => !string.IsNullOrWhiteSpace(name)),
            StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();

        foreach (var mod in all)
        {
            foreach (var dependency in mod.Dependencies.Where(name => !string.IsNullOrWhiteSpace(name)))
            {
                if (!available.Contains(dependency))
                    errors.Add($"{DisplayName(mod)} requires {dependency}, but that mod is not enabled.");
            }
        }
        return errors.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static IReadOnlyList<string> ValidateModGraph(IEnumerable<ModEntry> mods)
    {
        var enabled = mods.Where(mod => mod.Enabled).ToList();
        var errors = ValidateDependencies(enabled).ToList();
        var byPackage = enabled
            .Where(mod => !string.IsNullOrWhiteSpace(mod.PackageName))
            .GroupBy(mod => mod.PackageName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in enabled)
        {
            if (!string.IsNullOrWhiteSpace(mod.PackageName))
                Visit(mod.PackageName);
        }

        void Visit(string package)
        {
            if (!visiting.Add(package))
            {
                errors.Add($"Dependency cycle detected at {package}.");
                return;
            }
            if (visited.Contains(package))
            {
                visiting.Remove(package);
                return;
            }
            if (byPackage.TryGetValue(package, out var mod))
            {
                foreach (var dependency in mod.Dependencies)
                    if (byPackage.ContainsKey(dependency))
                        Visit(dependency);
            }
            visiting.Remove(package);
            visited.Add(package);
        }
        return errors.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static ModEntry CloneWithLoadOrder(ModEntry mod, int index)
    {
        mod.LoadOrder = index;
        return mod;
    }

    private static ModEntry NormalizeImportedMod(ModEntry mod, int index)
    {
        mod.NormalizeLegacyNexusSource();
        mod.WorkshopId = mod.WorkshopId?.Trim() ?? "";
        mod.ModName = mod.ModName?.Trim() ?? "";
        mod.Note = mod.Note?.Trim() ?? "";
        mod.PackageName = mod.PackageName?.Trim() ?? "";
        mod.FolderName = mod.FolderName?.Trim() ?? "";
        mod.Dependencies = mod.Dependencies?
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? new List<string>();
        mod.LoadOrder = index;
        return mod;
    }

    private static string DisplayName(ModEntry mod) =>
        !string.IsNullOrWhiteSpace(mod.ModName)
            ? mod.ModName
            : !string.IsNullOrWhiteSpace(mod.WorkshopId)
                ? mod.WorkshopId
                : mod.FolderName;
}
