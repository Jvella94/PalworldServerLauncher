using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using PalServerLauncher.Config;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Core;

/// <summary>Portable game and launcher configuration profiles, config-only backups, and full config archives.</summary>
public sealed class ConfigurationProfileService
{
    private readonly LauncherConfig _config;
    private readonly GameSettingsService _gameSettings;
    private readonly Logger? _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public sealed record ConfigProfile(
        int FormatVersion,
        string Name,
        IReadOnlyDictionary<string, string?> GameSettings,
        IReadOnlyDictionary<string, string?> LauncherSettings);

    public sealed record ConfigDiff(string Key, string Before, string After);

    public ConfigurationProfileService(LauncherConfig config, GameSettingsService gameSettings, Logger? logger)
    {
        _config = config;
        _gameSettings = gameSettings;
        _logger = logger;
    }

    public static IReadOnlyList<ConfigDiff> Diff(
        IReadOnlyDictionary<string, string?> before,
        IReadOnlyDictionary<string, string?> after)
    {
        var keys = before.Keys.Concat(after.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase);
        var differences = new List<ConfigDiff>();
        foreach (var key in keys)
        {
            before.TryGetValue(key, out var oldValue);
            after.TryGetValue(key, out var newValue);
            if (!string.Equals(oldValue ?? "", newValue ?? "", StringComparison.Ordinal))
                differences.Add(new ConfigDiff(key, oldValue ?? "", newValue ?? ""));
        }
        return differences;
    }

    public string ExportProfile(string name, IReadOnlyDictionary<string, string?> gameValues)
    {
        var profile = new ConfigProfile(
            FormatVersion: 1,
            Name: name,
            GameSettings: gameValues,
            LauncherSettings: LaunchSettingsSnapshot());
        return JsonSerializer.Serialize(profile, JsonOptions);
    }

    public bool TryImportProfile(string json, out ConfigProfile? profile, out string error)
    {
        profile = null;
        error = "";
        try
        {
            profile = JsonSerializer.Deserialize<ConfigProfile>(json, JsonOptions);
            if (profile is null)
            {
                error = "The profile is empty.";
                return false;
            }
            if (profile.FormatVersion != 1)
            {
                error = $"Unsupported profile format: {profile.FormatVersion}.";
                return false;
            }
            if (profile.GameSettings is null)
            {
                error = "The profile has no game settings.";
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    public string PresetDirectory =>
        Path.Combine(LauncherConfig.DataRoot, "config-presets");

    public IReadOnlyList<string> ListPresets()
    {
        if (!Directory.Exists(PresetDirectory))
            return Array.Empty<string>();
        return Directory.EnumerateFiles(PresetDirectory, "*.json")
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string SavePreset(string name, IReadOnlyDictionary<string, string?> gameValues)
    {
        Directory.CreateDirectory(PresetDirectory);
        var safeName = string.Join("_", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (safeName.Length == 0)
            safeName = "preset";
        var path = Path.Combine(PresetDirectory, safeName + ".json");
        File.WriteAllText(path, ExportProfile(name, gameValues));
        _logger?.Info($"Saved configuration preset: {safeName}.json");
        return path;
    }

    public string CreateConfigArchive(string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var archive = Path.Combine(destinationDirectory, $"config-{stamp}.zip");
        using var zip = ZipFile.Open(archive, ZipArchiveMode.Create);

        AddIfPresent(zip, LauncherConfig.DefaultPath, "launcher.json");
        var serverConfig = Path.Combine(
            LauncherConfig.ServerDir(_config.ServerRoot),
            "Pal", "Saved", "Config", "WindowsServer");
        if (Directory.Exists(serverConfig))
        {
            foreach (var file in Directory.EnumerateFiles(serverConfig, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(serverConfig, file);
                zip.CreateEntryFromFile(file, $"Config/WindowsServer/{relative.Replace('\\', '/')}", CompressionLevel.Optimal);
            }
        }
        _logger?.Info($"Created configuration archive: {Path.GetFileName(archive)}.");
        return archive;
    }

    public string CreateConfigBackup()
    {
        var backupDirectory = Path.Combine(_config.ServerRoot, "config-backups");
        return CreateConfigArchive(backupDirectory);
    }

    public bool TryRestoreConfigArchive(string archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
            return false;
        var staging = Path.Combine(_config.ServerRoot, $".config-restore-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(staging);
            using (var zip = ZipFile.OpenRead(archivePath))
            {
                foreach (var entry in zip.Entries)
                {
                    var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                    var target = Path.GetFullPath(Path.Combine(staging, relative));
                    if (!target.StartsWith(Path.GetFullPath(staging + Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                        return false;
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                }
            }

            var stagedLauncher = Path.Combine(staging, "launcher.json");
            if (File.Exists(stagedLauncher))
                File.Copy(stagedLauncher, LauncherConfig.DefaultPath, overwrite: true);

            var stagedConfig = Path.Combine(staging, "Config", "WindowsServer");
            if (Directory.Exists(stagedConfig))
            {
                var liveConfig = Path.Combine(
                    LauncherConfig.ServerDir(_config.ServerRoot),
                    "Pal", "Saved", "Config", "WindowsServer");
                Directory.CreateDirectory(liveConfig);
                foreach (var file in Directory.EnumerateFiles(stagedConfig, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(stagedConfig, file);
                    var target = Path.Combine(liveConfig, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target, overwrite: true);
                }
            }
            _logger?.Info($"Restored configuration archive: {Path.GetFileName(archivePath)}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger?.Error($"Couldn't restore configuration archive {Path.GetFileName(archivePath)}", ex);
            return false;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private IReadOnlyDictionary<string, string?> LaunchSettingsSnapshot() => new Dictionary<string, string?>
    {
        ["ServerPort"] = _config.ServerPort.ToString(CultureInfo.InvariantCulture),
        ["QueryPort"] = _config.QueryPort.ToString(CultureInfo.InvariantCulture),
        ["MaxPlayers"] = _config.MaxPlayers.ToString(CultureInfo.InvariantCulture),
        ["Community"] = _config.CommunityServer.ToString(CultureInfo.InvariantCulture),
        ["ExtraServerArgs"] = _config.ExtraServerArgs,
        ["WorkerThreads"] = _config.WorkerThreads.ToString(CultureInfo.InvariantCulture),
        ["PerformanceThreads"] = _config.PerformanceThreads.ToString(CultureInfo.InvariantCulture),
        ["LogFormat"] = _config.LogFormat,
        ["ServerPriority"] = _config.ServerPriority,
        ["ServerAffinityMask"] = _config.ServerAffinityMask.ToString(CultureInfo.InvariantCulture),
    };

    private static void AddIfPresent(ZipArchive zip, string source, string entryName)
    {
        if (File.Exists(source))
            zip.CreateEntryFromFile(source, entryName, CompressionLevel.Optimal);
    }
}
