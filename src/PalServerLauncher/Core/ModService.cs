using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Runtime.InteropServices;
using System.IO.Compression;
using PalServerLauncher.Config;
using PalServerLauncher.Logging;
using System.Text.Json;

namespace PalServerLauncher.Core;

/// <summary>
/// Manages Palworld's built-in Steam Workshop server mods. The server reads mods from its own
/// <c>Mods\Workshop</c> folder (the default, no <c>-workshopdir</c>) and enables them via
/// <c>Mods\PalModSettings.ini</c>. Two sources land in the same folder: mods the launcher downloads by
/// Workshop id (copied out of SteamCMD's workshop cache) and mods the user drops in themselves. Either
/// way the launcher reads each mod's <c>Info.json</c> for its PackageName, writes PalModSettings.ini, and
/// the server deploys them on its next (re)start. Constructed like <see cref="GameSettingsService"/>.
/// </summary>
public sealed class ModService
{
    private readonly string _serverRoot;
    private readonly Logger _logger;
    private string _customModsDirectory;
    private string ModBundlesPath => Path.Combine(_serverRoot, "mod-bundles.json");
    private sealed record ModBundle(string Id, IReadOnlyList<string> Identifiers);

    public ModService(string serverRoot, Logger logger, string? customModsDirectory = null)
    {
        _serverRoot = serverRoot;
        _logger = logger;
        _customModsDirectory = customModsDirectory?.Trim() ?? "";
    }

    public void SetCustomModsDirectory(string? directory)
    {
        _customModsDirectory = directory?.Trim() ?? "";
    }

    /// <summary>Optional custom source folder used in addition to the normal Mods\Workshop directory.</summary>
    public string CustomModsDirectory => _customModsDirectory;

    /// <summary>The server's Mods folder: <c>&lt;ServerRoot&gt;\PalServer\Mods</c> (or the legacy folder name).</summary>
    public string ModsDir => Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Mods");

    /// <summary>Where the server looks for Workshop mods by default (no -workshopdir): <c>Mods\Workshop</c>.</summary>
    public string WorkshopDir => Path.Combine(ModsDir, "Workshop");

    /// <summary>Where the server writes each deployed mod's <c>InstallManifest.json</c> after a restart:
    /// <c>Mods\ManagedMods\&lt;PackageName&gt;</c>. Deleting a mod's folder here makes the server redeploy it from
    /// the current source on its next start.</summary>
    public string ManagedModsDir => Path.Combine(ModsDir, "ManagedMods");

    /// <summary>The mod enable/order file the server generates after its first run.</summary>
    public string PalModSettingsPath => Path.Combine(ModsDir, "PalModSettings.ini");

    /// <summary>One mod folder found under <c>Mods\Workshop</c>. <see cref="PackageName"/> is empty and
    /// <see cref="HasInfo"/> false when the folder has no readable Info.json yet.</summary>
    public sealed record InstalledMod(
        string FolderId,
        string PackageName,
        bool IsServer,
        bool HasInfo,
        IReadOnlyList<string>? Dependencies = null);

    /// <summary>
    /// Mirror a freshly-downloaded Workshop item out of SteamCMD's cache (<paramref name="sourceDir"/>, from
    /// <see cref="SteamCmd.WorkshopContentDir"/>) into the server's <c>Mods\Workshop\&lt;id&gt;</c>, so the server
    /// finds it in its default mods folder. Wipes the destination first so it exactly matches the cache: an update
    /// that removed files leaves no stale ones behind, and any prior Force injection is cleanly replaced by the
    /// author's Info.json. Returns false if the source isn't there (the download didn't land).
    /// </summary>
    public bool CopyDownloadedMod(ModEntry mod, string sourceDir)
    {
        var workshopId = mod.WorkshopId;
        if (!Directory.Exists(sourceDir))
        {
            _logger.Info($"Downloaded mod {workshopId} wasn't found at {sourceDir}.");
            return false;
        }
        var destDir = Path.Combine(WorkshopDir, workshopId);
        if (Directory.Exists(destDir))
            Directory.Delete(destDir, recursive: true);
        CopyDirectory(sourceDir, destDir);
        mod.TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _logger.Info($"Installed mod {workshopId} into Mods\\Workshop.");
        return true;
    }

    /// <summary>Enumerate the mod folders under <c>Mods\Workshop</c>, reading each one's Info.json. Powers both
    /// resolving a downloaded mod's PackageName and discovering dropped-in mods the user placed themselves.</summary>
    public IReadOnlyList<InstalledMod> ScanInstalledMods()
    {
        var mods = new List<InstalledMod>();
        var dirs = new List<string>();
        if (Directory.Exists(WorkshopDir))
            dirs.AddRange(Directory.EnumerateDirectories(WorkshopDir));
        if (!string.IsNullOrWhiteSpace(_customModsDirectory) && Directory.Exists(_customModsDirectory))
            dirs.AddRange(Directory.EnumerateDirectories(_customModsDirectory));
        foreach (var dir in dirs
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
        {
            var folderId = Path.GetFileName(dir);
            var info = ReadModInfo(dir);
            mods.Add(info is null
                ? new InstalledMod(folderId, "", IsServer: false, HasInfo: false)
                : new InstalledMod(folderId, info.PackageName, info.IsServer, HasInfo: true, info.Dependencies));
        }
        return mods;
    }

    /// <summary>Whether this entry is installed outside Palworld's Info.json-based Workshop layout.</summary>
    public bool IsNonWorkshopMod(ModEntry mod)
    {
        if (!string.IsNullOrWhiteSpace(mod.WorkshopId))
            return false;
        if (mod.EffectiveLayout.Equals("LoosePak", StringComparison.OrdinalIgnoreCase)
            || mod.EffectiveLayout.Equals("UE4SS", StringComparison.OrdinalIgnoreCase)
            || mod.EffectiveLayout.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
            return true;

        var names = new[] { mod.FolderName, mod.PackageName, mod.ModName }
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (ScanLoosePaks().Any(pak => names.Contains(pak.BaseName)))
            return true;
        return names.Any(name =>
            Directory.Exists(Path.Combine(Ue4ssModsDir, name))
            || Directory.Exists(Path.Combine(CustomUe4ssModsDir, name))
            || Directory.Exists(Path.Combine(PalSchemaContentDir, name)));
    }

    private IReadOnlyList<ModBundle> LoadModBundles()
    {
        try
        {
            if (!File.Exists(ModBundlesPath))
                return Array.Empty<ModBundle>();
            var bundles = JsonSerializer.Deserialize<List<ModBundle>>(File.ReadAllText(ModBundlesPath));
            return bundles ?? new List<ModBundle>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Array.Empty<ModBundle>();
        }
    }

    internal IReadOnlyList<string> GetBundleIdentifiers(ModEntry mod) =>
        string.IsNullOrWhiteSpace(mod.BundleId)
            ? Array.Empty<string>()
            : LoadModBundles().FirstOrDefault(bundle =>
                bundle.Id.Equals(mod.BundleId, StringComparison.OrdinalIgnoreCase))?.Identifiers
                ?? Array.Empty<string>();

    private string RecordModBundle(params string[] identifiers)
    {
        var uniqueIdentifiers = identifiers
            .Where(identifier => !string.IsNullOrWhiteSpace(identifier))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (uniqueIdentifiers.Length == 0)
            return "";

        var bundles = LoadModBundles().ToList();
        var bundleId = Guid.NewGuid().ToString("N");
        var bundle = new ModBundle(bundleId, uniqueIdentifiers);
        bundles.Add(bundle);
        try
        {
            File.WriteAllText(ModBundlesPath, JsonSerializer.Serialize(bundles));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Info($"Couldn't persist cross-layout mod bundle metadata: {ex.Message}");
        }
        return bundleId;
    }

    /// <summary>
    /// Discover mods currently present in every supported server directory. This does not mutate tracked profiles;
    /// callers can merge the returned entries into an existing in-memory mod list.
    /// </summary>
    public IReadOnlyList<ModEntry> ScanDetectedModEntries()
    {
        var discovered = new List<ModEntry>();

        foreach (var mod in ScanInstalledMods())
        {
            if (!mod.HasInfo || mod.PackageName.Length == 0)
                continue;
            var isWorkshopId = long.TryParse(mod.FolderId, out _);
            discovered.Add(new ModEntry
            {
                WorkshopId = isWorkshopId ? mod.FolderId : "",
                FolderName = mod.FolderId,
                ModName = mod.FolderId,
                PackageName = mod.PackageName,
                Dependencies = mod.Dependencies?.ToList() ?? new List<string>(),
                Source = isWorkshopId ? "Steam" : "Local",
                Enabled = true,
                LoadOrder = discovered.Count,
            });
        }

        foreach (var mod in ScanLoosePaks())
        {
            if (discovered.Any(entry =>
                    entry.Source.Equals("LoosePak", StringComparison.OrdinalIgnoreCase)
                    && entry.PackageName.Equals(mod.BaseName, StringComparison.OrdinalIgnoreCase)))
                continue;
            discovered.Add(new ModEntry
            {
                ModName = mod.BaseName,
                PackageName = mod.BaseName,
                FolderName = mod.BaseName,
                Source = "LoosePak",
                Enabled = mod.Enabled,
                LoadOrder = discovered.Count,
            });
        }

        foreach (var scriptRoot in new[] { Ue4ssModsDir, CustomUe4ssModsDir }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(scriptRoot))
                continue;
            foreach (var modDir in Directory.EnumerateDirectories(scriptRoot)
                         .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
            {
                var modName = Path.GetFileName(modDir);
                if (modName.Length == 0
                    || modName.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsDefaultUe4ssModName(modName))
                    continue;
                if (discovered.Any(entry =>
                        entry.Source.Equals("UE4SS", StringComparison.OrdinalIgnoreCase)
                        && entry.PackageName.Equals(modName, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var looseMatch = discovered.FirstOrDefault(entry =>
                    entry.Source.Equals("LoosePak", StringComparison.OrdinalIgnoreCase)
                    && ModNamesMatch(entry.PackageName, modName));
                if (looseMatch is not null)
                {
                    looseMatch.ModName = modName;
                    looseMatch.Enabled = looseMatch.Enabled && !File.Exists(Path.Combine(modDir, "disabled.txt"));
                    continue;
                }
                discovered.Add(new ModEntry
                {
                    ModName = modName,
                    PackageName = modName,
                    FolderName = modName,
                    Source = "UE4SS",
                    Enabled = !File.Exists(Path.Combine(modDir, "disabled.txt")),
                    LoadOrder = discovered.Count,
                });
            }
        }

        if (Directory.Exists(PalSchemaContentDir))
        {
            foreach (var packageDir in Directory.EnumerateDirectories(PalSchemaContentDir)
                         .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
            {
                var packageName = Path.GetFileName(packageDir);
                if (packageName.Length == 0
                    || discovered.Any(entry =>
                        entry.Source.Equals("PalSchema", StringComparison.OrdinalIgnoreCase)
                        && entry.PackageName.Equals(packageName, StringComparison.OrdinalIgnoreCase)))
                    continue;
                discovered.Add(new ModEntry
                {
                    ModName = packageName,
                    PackageName = packageName,
                    FolderName = packageName,
                    Source = "PalSchema",
                    Enabled = true,
                    LoadOrder = discovered.Count,
                });
            }
        }

        foreach (var bundle in LoadModBundles())
        {
            var matching = discovered.Where(entry =>
                bundle.Identifiers.Any(identifier =>
                    ModNamesMatch(entry.ModName, identifier)
                    || ModNamesMatch(entry.PackageName, identifier)
                    || ModNamesMatch(entry.FolderName, identifier)))
                .ToList();
            foreach (var entry in matching)
                entry.BundleId = bundle.Id;
        }

        for (var i = discovered.Count - 1; i >= 0; i--)
        {
            var candidate = discovered[i];
            if (candidate.BundleId.Length == 0)
                continue;
            var match = discovered.FirstOrDefault(entry =>
                !ReferenceEquals(entry, candidate)
                && entry.BundleId.Equals(candidate.BundleId, StringComparison.OrdinalIgnoreCase));
            if (match is null)
                continue;
            match.ModName = candidate.ModName.Length > 0 ? candidate.ModName : match.ModName;
            match.Enabled = match.Enabled && candidate.Enabled;
            if (candidate.NexusFileId > 0)
            {
                match.Source = candidate.Source;
                match.ExternalId = candidate.ExternalId;
                match.NexusFileId = candidate.NexusFileId;
                match.NexusVersion = candidate.NexusVersion;
                match.NexusUploadTimestamp = candidate.NexusUploadTimestamp;
            }
            discovered.RemoveAt(i);
        }

        // A mod package may ship more than one content layout. Directory refresh must expose it once:
        // merge PalSchema packages into a matching loose-Pak or UE4SS entry instead of creating duplicates.
        for (var i = discovered.Count - 1; i >= 0; i--)
        {
            var candidate = discovered[i];
            if (!candidate.Source.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
                continue;
            var match = discovered.FirstOrDefault(entry =>
                !ReferenceEquals(entry, candidate)
                && (entry.Source.Equals("LoosePak", StringComparison.OrdinalIgnoreCase)
                    || entry.Source.Equals("UE4SS", StringComparison.OrdinalIgnoreCase))
                && (ModNamesMatch(entry.PackageName, candidate.PackageName)
                    || ModNamesMatch(entry.ModName, candidate.ModName)
                    || ModNamesMatch(entry.FolderName, candidate.FolderName)));
            if (match is null)
                continue;
            match.ModName = candidate.ModName.Length > 0 ? candidate.ModName : match.ModName;
            match.Enabled = match.Enabled && candidate.Enabled;
            discovered.RemoveAt(i);
        }

        return discovered;
    }

    /// <summary>
    /// Compare PAK and UE4SS names belonging to the same bundled mod. Unreal PAK names commonly add a
    /// "_P" suffix (for example, "AntiWaste_P" versus "AntiWaste").
    /// </summary>
    public static bool ModNamesMatch(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        var leftName = NormalizeModName(left);
        var rightName = NormalizeModName(right);
        if (leftName.Equals(rightName, StringComparison.OrdinalIgnoreCase))
            return true;

        return NormalizeModName(StripPakPatchSuffix(left.Trim())).Equals(
            NormalizeModName(StripPakPatchSuffix(right.Trim())),
            StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeModName(string name) =>
        name.Trim().Replace(" ", "").Replace("-", "").Replace("_", "");

    private static string StripPakPatchSuffix(string name)
    {
        if (name.Length > 2
            && (name.EndsWith("_P", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-P", StringComparison.OrdinalIgnoreCase)))
            return name[..^2];
        return name;
    }

    /// <summary>
    /// Framework folders shipped by UE4SS are loaders or shared infrastructure, not third-party script mods.
    /// </summary>
    public static bool IsDefaultUe4ssModName(string? modName)
        => ModEntry.IsDefaultUe4ssModName(modName);

    /// <summary>Read the parsed Info.json for a mod folder under <c>Mods\Workshop</c> (its WorkshopId or scanned
    /// folder name), or null if it's absent/unreadable. Gives the caller PackageName + IsServer in one read, so
    /// the sync can decide ActiveModList membership from whether the mod declares server support.</summary>
    public ModInfo? GetModInfo(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return null;
        var canonical = ReadModInfo(Path.Combine(WorkshopDir, folder));
        if (canonical is not null)
            return canonical;
        if (!string.IsNullOrWhiteSpace(_customModsDirectory))
            return ReadModInfo(Path.Combine(_customModsDirectory, folder));
        return null;
    }

    /// <summary>
    /// Force a mod to deploy server-side by injecting <c>IsServer: true</c> into its source
    /// <c>Mods\Workshop\&lt;folder&gt;\Info.json</c> (see <see cref="ModInfoEditor"/> for the exact policy). Writes
    /// the file only when something actually changed. Returns the outcome so the caller can log it. A missing or
    /// unreadable/unwritable Info.json surfaces as <see cref="ForceOutcome.NotApplicable"/> so a bad file never
    /// blocks the launch.
    /// </summary>
    public ForceOutcome ForceServerFlag(string folder)
    {
        var infoPath = Path.Combine(WorkshopDir, folder, "Info.json");
        string json;
        try { json = File.ReadAllText(infoPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Info($"Couldn't read Info.json for mod '{folder}' to force it: {ex.Message}");
            return ForceOutcome.NotApplicable;
        }

        var result = ModInfoEditor.InjectServerFlag(json);
        if (result.Outcome == ForceOutcome.Forced)
        {
            try { File.WriteAllText(infoPath, result.Json!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Info($"Couldn't write the forced Info.json for mod '{folder}': {ex.Message}");
                return ForceOutcome.NotApplicable;
            }
        }
        return result.Outcome;
    }

    /// <summary>Delete a mod's deployed manifest folder (<c>Mods\ManagedMods\&lt;PackageName&gt;</c>) so the server
    /// redeploys it from the current source on its next restart. No-op if the name is blank or the folder is gone.
    /// Exceptions propagate so the caller can log a failed clear.</summary>
    public void ClearDeployedMod(string packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName))
            return;
        var dir = Path.Combine(ManagedModsDir, packageName);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
            _logger.Info($"Cleared deployed manifest Mods\\ManagedMods\\{packageName} so the server redeploys it.");
        }
    }


    /// <summary>True when PalModSettings.ini exists and currently has mods globally enabled. Lets the launcher
    /// avoid rewriting the file (or creating one on a never-modded install) just to leave it unchanged.</summary>
    public bool AreModsEnabledInIni()
    {
        if (!File.Exists(PalModSettingsPath))
            return false;
        try { return PalModSettingsFile.Load(File.ReadAllText(PalModSettingsPath)).GlobalEnable; }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// Write <c>Mods\PalModSettings.ini</c>: set <c>bGlobalEnableMod</c> and the <c>ActiveModList</c> block to
    /// the given package names, preserving every other key (WorkshopRootDir / ConfigVersion / future keys). Loads
    /// the existing file, or starts an empty one the server will merge on next run. Safe whether stopped or
    /// running, the server only reads this on its next start.
    /// </summary>
    public void ApplyPalModSettings(bool globalEnable, IEnumerable<string> activePackageNames)
    {
        Directory.CreateDirectory(ModsDir);
        var existing = File.Exists(PalModSettingsPath) ? File.ReadAllText(PalModSettingsPath) : "";
        var file = PalModSettingsFile.Load(existing);
        file.SetGlobalEnable(globalEnable);
        file.SetActiveMods(activePackageNames);
        File.WriteAllText(PalModSettingsPath, file.Render());
        _logger.Info($"Wrote PalModSettings.ini (mods {(globalEnable ? "on" : "off")}, {file.ActiveMods.Count} active).");
    }

    /// <summary>Loose-paks folder: <c>Pal\Content\Paks\~mods</c>. Raw .pak mods (no Info.json) dropped here are
    /// mounted by the engine directly, outside the managed Workshop system.</summary>
    public string LoosePaksDir => Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Pal", "Content", "Paks", "~mods");

    public string PalSchemaDir => Path.Combine(ModsDir, "PalSchema");
    public string PalSchemaContentDir => Path.Combine(PalSchemaDir, "Content");

    public bool PalSchemaInstalled
    {
        get
        {
            if (Directory.Exists(PalSchemaDir))
                return true;
            var win64 = Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Pal", "Binaries", "Win64");
            if (Directory.Exists(win64)
                && Directory.EnumerateFiles(win64, "PalSchema*.dll", SearchOption.AllDirectories).Any())
                return true;
            return Directory.Exists(Path.Combine(win64, "ue4ss", "Mods", "PalSchema"));
        }
    }

    public void OpenPalSchemaFolder() => OpenFolder(PalSchemaContentDir);

    /// <summary>Install a mod archive from a local ZIP. Supports packed .pak/.utoc/.ucas files and server mods
    /// with an <c>Info.json</c>. Local ZIP imports are tracked separately from Workshop/Nexus downloads.</summary>
    public ModEntry? InstallLocalModZip(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return null;
        if (!Path.GetExtension(zipPath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            return null;

        var staging = Path.Combine(_serverRoot, "local-mod-install");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var infoPath = Directory.EnumerateFiles(staging, "Info.json", SearchOption.AllDirectories)
                .FirstOrDefault();
            var pakFiles = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                .Where(file => LoosePakMods.IsPakFamily(file))
                .ToList();
            var bundledMod = infoPath is null ? TryInstallBundledPakAndUe4ssMod(staging, pakFiles, "", now) : null;
            if (bundledMod is not null)
            {
                _logger.Info($"Installed bundled UE4SS/Pak mod '{bundledMod.ModName}'.");
                return bundledMod;
            }
            var bundledPalSchemaMod = infoPath is null
                ? TryInstallBundledPakAndPalSchemaMod(staging, pakFiles, "", now) : null;
            if (bundledPalSchemaMod is not null)
            {
                _logger.Info($"Installed bundled PalSchema/Pak mod '{bundledPalSchemaMod.ModName}'.");
                return bundledPalSchemaMod;
            }
            if (infoPath is null && pakFiles.Count > 0)
            {
                Directory.CreateDirectory(LoosePaksDir);
                foreach (var file in pakFiles)
                {
                    var target = Path.Combine(LoosePaksDir, Path.GetFileName(file));
                    File.Copy(file, target, overwrite: true);
                }
                var baseName = LoosePakMods.Scan(pakFiles.Select(file => Path.GetFileName(file)!)).FirstOrDefault()?.BaseName
                    ?? Path.GetFileNameWithoutExtension(zipPath);
                _logger.Info($"Installed loose Pak-family mod ZIP '{Path.GetFileName(zipPath)}'.");
                return new ModEntry
                {
                    ModName = baseName,
                    FolderName = baseName,
                    Source = "ZIP",
                    Enabled = true,
                    TimeInstalled = now,
                };
            }

            if (infoPath is null)
            {
                var ue4ssEntry = TryInstallUe4ssModDirectory(staging, "", now);
                if (ue4ssEntry is not null)
                {
                    _logger.Info($"Installed UE4SS script mod ZIP '{zipPath}'.");
                    return ue4ssEntry;
                }
                var palSchemaEntry = TryInstallPalSchemaModDirectory(staging, "", now);
                if (palSchemaEntry is not null)
                {
                    _logger.Info($"Installed PalSchema mod ZIP '{Path.GetFileName(zipPath)}'.");
                    return palSchemaEntry;
                }
            }
            if (infoPath is null)
                return null;
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var folderName = $"local-{stamp}-{Guid.NewGuid():N}";
            folderName = folderName[..Math.Min(folderName.Length, 48)];
            var destination = Path.Combine(WorkshopDir, folderName);
            Directory.CreateDirectory(destination);
            CopyDirectory(Path.GetDirectoryName(infoPath)!, destination);

            var info = infoPath is null ? null : ReadModInfo(Path.GetDirectoryName(infoPath)!);
            _logger.Info($"Installed local mod ZIP '{Path.GetFileName(zipPath)}'.");
            return new ModEntry
            {
                ModName = info?.PackageName is { Length: > 0 } package ? package : Path.GetFileNameWithoutExtension(zipPath),
                PackageName = info?.PackageName ?? "",
                Dependencies = info?.Dependencies.ToList() ?? new List<string>(),
                FolderName = folderName,
                Source = "ZIP",
                Enabled = true,
                TimeInstalled = now,
            };
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    public bool ImportPalSchemaJson(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return false;
        Directory.CreateDirectory(PalSchemaContentDir);
        var target = Path.Combine(PalSchemaContentDir, Path.GetFileName(sourcePath));
        File.Copy(sourcePath, target, overwrite: true);
        _logger.Info($"Imported PalSchema JSON content: {Path.GetFileName(sourcePath)}.");
        return true;
    }

    /// <summary>
    /// Detect a standalone UE4SS script-mod package with an enabled.txt/Scripts layout and install it into
    /// whichever UE4SS Mods location is active on the server.
    /// </summary>
    private ModEntry? TryInstallUe4ssModDirectory(
        string staging,
        string externalId,
        long installedTimestamp)
    {
        var modDirectories = Directory.EnumerateDirectories(staging, "*", SearchOption.AllDirectories)
            .Where(dir =>
                Directory.Exists(Path.Combine(dir, "Scripts"))
                && (File.Exists(Path.Combine(dir, "enabled.txt"))
                    || File.Exists(Path.Combine(dir, "disabled.txt"))))
            .ToList();

        if (modDirectories.Count == 0)
            modDirectories = Directory.EnumerateDirectories(staging, "*", SearchOption.AllDirectories)
                .Where(dir => Directory.Exists(Path.Combine(dir, "Scripts")))
                .ToList();
        if (modDirectories.Count == 0)
            return null;

        var modDir = modDirectories
            .OrderBy(dir => Path.GetRelativePath(staging, dir).Split(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar).Length)
            .First();
        var modName = Path.GetFileName(modDir);
        if (modName.Length == 0)
            return null;

        var serverModDir = Ue4ssDeployed
            ? Path.Combine(Ue4ssModsDir, modName)
            : Path.Combine(CustomUe4ssModsDir, modName);
        Directory.CreateDirectory(serverModDir);
        CopyDirectory(modDir, serverModDir);

        _logger.Info($"Installed UE4SS script mod '{modName}' to {serverModDir}.");
        return new ModEntry
        {
            ModName = modName,
            PackageName = modName,
            FolderName = modName,
            Source = externalId.Length > 0 ? "Nexus" : "UE4SS",
            InstallLayout = externalId.Length > 0 ? "UE4SS" : "",
            ExternalId = externalId,
            Enabled = true,
            TimeInstalled = installedTimestamp,
        };
    }

    /// <summary>
    /// Install an archive that bundles UE4SS Lua scripts with a loose Pak. The package keeps the .Pak in
    /// <c>~mods</c> and copies the script mod into whichever UE4SS Mods location is active on the server.
    /// </summary>
    private ModEntry? TryInstallBundledPakAndUe4ssMod(
        string staging,
        IReadOnlyList<string> pakFiles,
        string externalId,
        long installedTimestamp)
    {
        if (pakFiles.Count == 0)
            return null;

        var ue4ssModsRoot = Directory.EnumerateDirectories(
                staging,
                "Mods",
                SearchOption.AllDirectories)
            .FirstOrDefault(dir =>
                dir.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(segment => segment.Equals("ue4ss", StringComparison.OrdinalIgnoreCase)))
            ?.TrimEnd(Path.DirectorySeparatorChar);
        if (ue4ssModsRoot is null)
            return null;

        var modDirectories = Directory.EnumerateDirectories(ue4ssModsRoot)
            .ToList();
        if (modDirectories.Count == 0)
            return null;

        var modDir = modDirectories.First();
        var modName = Path.GetFileName(modDir);
        if (modName.Length == 0)
            return null;

        Directory.CreateDirectory(LoosePaksDir);
        foreach (var file in pakFiles)
        {
            var target = Path.Combine(LoosePaksDir, Path.GetFileName(file));
            File.Copy(file, target, overwrite: true);
        }

        var serverModDir = Ue4ssDeployed
            ? Path.Combine(Ue4ssModsDir, modName)
            : Path.Combine(CustomUe4ssModsDir, modName);
        Directory.CreateDirectory(serverModDir);
        CopyDirectory(modDir, serverModDir);

        _logger.Info($"Deployed bundled UE4SS script mod '{modName}' to {serverModDir}.");
        TryInstallPalSchemaModDirectory(
            staging,
            externalId,
            installedTimestamp);
        var pakBaseName = LoosePakMods.Scan(pakFiles.Select(file => Path.GetFileName(file)!))
            .FirstOrDefault()?.BaseName ?? modName;
        var bundleId = RecordModBundle(modName, pakBaseName);
        return new ModEntry
        {
            ModName = modName,
            PackageName = pakBaseName,
            FolderName = pakBaseName,
            Source = externalId.Length > 0 ? "Nexus" : "ZIP",
            InstallLayout = "UE4SS",
            ExternalId = externalId,
            Enabled = true,
            TimeInstalled = installedTimestamp,
            BundleId = bundleId,
        };
    }

    /// <summary>
    /// Detect a PalSchema content package and install it under Mods\PalSchema\Content.
    /// PalSchema packages in the supplied format contain one or more <c>.jsonc</c> files below a
    /// <c>blueprints</c> directory. The top-level package directory is preserved.
    /// </summary>
    private ModEntry? TryInstallPalSchemaModDirectory(string staging, string externalId, long installedTimestamp)
    {
        var jsoncFiles = Directory.EnumerateFiles(staging, "*.jsonc", SearchOption.AllDirectories).ToList();
        var blueprints = jsoncFiles.Where(file =>
            file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment.Equals("blueprints", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (jsoncFiles.Count == 0 || blueprints.Count == 0)
            return null;

        string? topLevel = null;
        foreach (var jsonc in blueprints)
        {
            var relative = Path.GetRelativePath(staging, jsonc);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Length > 1)
            {
                var candidate = Path.Combine(staging, segments[0]);
                if (Directory.Exists(candidate))
                {
                    topLevel = candidate;
                    break;
                }
            }
        }

        var packageName = topLevel is not null
            ? Path.GetFileName(topLevel)
            : "PalSchemaMod";
        var target = Path.Combine(PalSchemaContentDir, packageName);
        Directory.CreateDirectory(target);
        CopyDirectory(topLevel ?? staging, target);

        return new ModEntry
        {
            ModName = packageName,
            PackageName = packageName,
            FolderName = packageName,
            Source = externalId.Length > 0 ? "Nexus" : "PalSchema",
            InstallLayout = externalId.Length > 0 ? "PalSchema" : "",
            ExternalId = externalId,
            Enabled = true,
            TimeInstalled = installedTimestamp,
        };
    }

    /// <summary>
    /// Install a package that contains both loose Paks and PalSchema JSONC content as one tracked mod.
    /// This prevents directory refresh or the Nexus installer from producing separate Pak and PalSchema rows.
    /// </summary>
    private ModEntry? TryInstallBundledPakAndPalSchemaMod(
        string staging,
        IReadOnlyList<string> pakFiles,
        string externalId,
        long installedTimestamp)
    {
        if (pakFiles.Count == 0)
            return null;

        var palSchemaEntry = TryInstallPalSchemaModDirectory(staging, externalId, installedTimestamp);
        if (palSchemaEntry is null)
            return null;

        Directory.CreateDirectory(LoosePaksDir);
        foreach (var file in pakFiles)
        {
            var target = Path.Combine(LoosePaksDir, Path.GetFileName(file));
            File.Copy(file, target, overwrite: true);
        }

        var pakBaseName = LoosePakMods.Scan(pakFiles.Select(file => Path.GetFileName(file)!))
            .FirstOrDefault()?.BaseName;
        var bundleId = RecordModBundle(palSchemaEntry.PackageName, pakBaseName ?? "");
        palSchemaEntry.ModName = palSchemaEntry.PackageName;
        palSchemaEntry.FolderName = pakBaseName ?? palSchemaEntry.PackageName;
        palSchemaEntry.Source = externalId.Length > 0 ? "Nexus" : "ZIP";
        palSchemaEntry.InstallLayout = "PalSchema";
        palSchemaEntry.ExternalId = externalId;
        palSchemaEntry.Enabled = true;
        palSchemaEntry.TimeInstalled = installedTimestamp;
        palSchemaEntry.BundleId = bundleId;
        return palSchemaEntry;
    }

    public bool InstallUe4ssFrameworkZip(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return false;

        var win64 = Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Pal", "Binaries", "Win64");
        Directory.CreateDirectory(win64);
        var staging = Path.Combine(_serverRoot, "ue4ss-install");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true);
            var packagedWin64 = Directory.EnumerateDirectories(staging, "Win64", SearchOption.AllDirectories)
                .FirstOrDefault(dir => Path.GetFileName(Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)))
                    ?.Equals("Binaries", StringComparison.OrdinalIgnoreCase) == true);
            if (packagedWin64 is not null)
            {
                CopyDirectory(packagedWin64, win64);
                _logger.Info($"Installed UE4SS framework from {Path.GetFileName(zipPath)}.");
                return true;
            }

            var dwmapi = Directory.EnumerateFiles(staging, "dwmapi.dll", SearchOption.AllDirectories).FirstOrDefault();
            var ue4ssDll = Directory.EnumerateFiles(staging, "UE4SS.dll", SearchOption.AllDirectories).FirstOrDefault();
            if (dwmapi is null || ue4ssDll is null)
                return false;

            File.Copy(dwmapi, Path.Combine(win64, "dwmapi.dll"), overwrite: true);
            var customDir = Path.Combine(win64, "ue4ss");
            Directory.CreateDirectory(customDir);
            File.Copy(ue4ssDll, Path.Combine(customDir, "UE4SS.dll"), overwrite: true);
            foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
            {
                if (file.Equals(dwmapi, StringComparison.OrdinalIgnoreCase)
                    || file.Equals(ue4ssDll, StringComparison.OrdinalIgnoreCase))
                    continue;
                var relative = Path.GetRelativePath(staging, file);
                var target = relative.StartsWith("ue4ss" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine(win64, relative)
                    : Path.Combine(customDir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
            _logger.Info($"Installed UE4SS framework from {Path.GetFileName(zipPath)}.");
            return true;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    public bool InstallPalSchemaFrameworkZip(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return false;
        var win64 = Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Pal", "Binaries", "Win64");
        Directory.CreateDirectory(win64);
        var staging = Path.Combine(_serverRoot, "pal-schema-install");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true);

            var packageDirs = Directory.EnumerateDirectories(staging, "*", SearchOption.AllDirectories)
                .Where(dir => Path.GetFileName(dir).Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var packageDir in packageDirs)
            {
                var target = Path.Combine(win64, "ue4ss", "Mods", "PalSchema");
                Directory.CreateDirectory(target);
                CopyDirectory(packageDir, target);
                _logger.Info($"Installed PalSchema UE4SS package into {target}.");
            }

            var dlls = Directory.EnumerateFiles(staging, "PalSchema*.dll", SearchOption.AllDirectories).ToList();
            foreach (var dll in dlls)
                File.Copy(dll, Path.Combine(win64, Path.GetFileName(dll)), overwrite: true);
            foreach (var json in Directory.EnumerateFiles(staging, "*.json", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(PalSchemaContentDir);
                File.Copy(json, Path.Combine(PalSchemaContentDir, Path.GetFileName(json)), overwrite: true);
            }
            _logger.Info($"Installed PalSchema framework from {Path.GetFileName(zipPath)}.");
            return true;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    public void UpdateExistingModArchive(ModEntry entry, byte[] archive, string fileName)
    {
        var staging = Path.Combine(Path.GetTempPath(), $"pal-mod-update-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            if (LooksLikeZipArchive(archive))
            {
                using var stream = new MemoryStream(archive, writable: false);
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                zip.ExtractToDirectory(staging);
            }
            else if (LoosePakMods.IsPakFamily(Path.GetFileName(fileName)))
                File.WriteAllBytes(Path.Combine(staging, Path.GetFileName(fileName)), archive);
            else
                throw new InvalidDataException($"The update '{fileName}' must be a ZIP archive or Pak-family file.");
            UpdateExistingModDirectory(entry, staging);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    public void UpdateExistingModDirectory(ModEntry entry, string downloadedDirectory)
    {
        ReplaceExistingModDirectory(entry, downloadedDirectory);
        entry.TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    private void ReplaceExistingModDirectory(ModEntry entry, string downloadedDirectory)
    {
        if (!string.IsNullOrWhiteSpace(entry.BundleId))
            throw new InvalidDataException("Bundled mods cannot be updated automatically.");
        var folder = !string.IsNullOrWhiteSpace(entry.WorkshopId) ? entry.WorkshopId : entry.FolderName;
        if (string.IsNullOrWhiteSpace(folder) || Path.GetFileName(folder) != folder || folder is "." or "..")
            throw new InvalidDataException("The existing mod folder cannot be identified safely.");
        EnsureNoReparsePoints(downloadedDirectory);
        var infos = Directory.EnumerateFiles(downloadedDirectory, "Info.json", SearchOption.AllDirectories).ToArray();
        if (infos.Length > 0)
        {
            if (infos.Length != 1)
                throw new InvalidDataException("The update must contain exactly one mod with Info.json.");
            var destination = ResolveModSource(entry);
            if (!Directory.Exists(destination))
                throw new InvalidDataException("The existing mod folder could not be found.");
            var newInfo = ModInfo.Parse(File.ReadAllText(infos[0]));
            var oldInfo = ReadModInfo(destination);
            if (newInfo is null || oldInfo is null
                || !newInfo.PackageName.Equals(oldInfo.PackageName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(entry.PackageName)
                    && !entry.PackageName.Equals(oldInfo.PackageName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("The downloaded mod does not match the existing package.");
            ReplaceModDirectory(Path.GetDirectoryName(infos[0])!, destination);
            return;
        }

        var pakFiles = Directory.EnumerateFiles(downloadedDirectory, "*", SearchOption.AllDirectories)
            .Where(LoosePakMods.IsPakFamily).ToArray();
        var scripts = Directory.EnumerateDirectories(downloadedDirectory, "Scripts", SearchOption.AllDirectories).ToArray();
        var schemaFiles = Directory.EnumerateFiles(downloadedDirectory, "*.jsonc", SearchOption.AllDirectories)
            .Where(file => file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => part.Equals("blueprints", StringComparison.OrdinalIgnoreCase))).ToArray();
        if (pakFiles.Length > 0 && (scripts.Length > 0 || schemaFiles.Length > 0))
            throw new InvalidDataException("A bundle with multiple mod layouts cannot be updated automatically.");
        if (pakFiles.Length > 0 && scripts.Length == 0)
        {
            UpdateLoosePak(entry, pakFiles);
            return;
        }
        if (scripts.Length == 1 && pakFiles.Length == 0)
        {
            var source = Path.GetDirectoryName(scripts[0])!;
            var candidates = new[] { Ue4ssModsDir, CustomUe4ssModsDir }
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(root => Path.Combine(root, folder))
                .Where(Directory.Exists).ToArray();
            if (candidates.Length != 1
                || !Path.GetFileName(source).Equals(folder, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded script mod does not match one existing folder.");
            ReplaceModDirectory(source, candidates[0]);
            return;
        }
        if (pakFiles.Length == 0 && scripts.Length == 0
            && entry.EffectiveLayout.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
        {
            var destination = Path.Combine(PalSchemaContentDir, folder);
            var matches = Directory.EnumerateDirectories(downloadedDirectory, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetFileName(path).Equals(folder, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (Directory.Exists(destination) && matches.Length == 1)
            {
                EnsureNoReparsePoints(destination);
                foreach (var file in Directory.EnumerateFiles(matches[0], "*", SearchOption.AllDirectories)
                    .Where(ModConfigService.IsConfigCandidate))
                {
                    var existing = Path.Combine(destination, Path.GetRelativePath(matches[0], file));
                    if (File.Exists(existing) && !FilesEqual(existing, file))
                        throw new InvalidDataException("The update changes PalSchema configuration files; update it manually to preserve your settings.");
                }
                ReplaceModDirectory(matches[0], destination);
                return;
            }
        }
        throw new InvalidDataException("The downloaded archive could not be matched safely to this mod.");
    }

    private void ReplaceModDirectory(string source, string destination)
    {
        EnsureNoReparsePoints(source);
        EnsureNoReparsePoints(destination);
        var parent = Path.GetDirectoryName(destination)!;
        var next = Path.Combine(parent, $".mod-update-{Guid.NewGuid():N}");
        var backup = Path.Combine(parent, $".mod-backup-{Guid.NewGuid():N}");
        try
        {
            CopyDirectory(source, next);
            foreach (var config in Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories)
                .Where(ModConfigService.IsConfigCandidate))
            {
                var relative = Path.GetRelativePath(destination, config);
                var target = Path.Combine(next, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(config, target, overwrite: true);
            }
            if (Directory.Exists(Path.Combine(destination, "Scripts")))
            {
                foreach (var marker in new[] { "enabled.txt", "disabled.txt" })
                {
                    var target = Path.Combine(next, marker);
                    if (File.Exists(target))
                        File.Delete(target);
                    var previous = Path.Combine(destination, marker);
                    if (File.Exists(previous))
                        File.Copy(previous, target);
                }
            }
            Directory.Move(destination, backup);
            try
            {
                Directory.Move(next, destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Directory.Move(backup, destination);
                throw;
            }
            try { Directory.Delete(backup, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Info($"The update succeeded, but its backup could not be removed at '{backup}': {ex.Message}");
            }
        }
        finally
        {
            if (Directory.Exists(next))
                Directory.Delete(next, recursive: true);
        }
    }

    private void UpdateLoosePak(ModEntry entry, IReadOnlyList<string> files)
    {
        var incoming = LoosePakMods.Scan(files.Select(Path.GetFileName)!);
        var installed = ScanLoosePaks().Where(mod =>
            mod.BaseName.Equals(entry.FolderName, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(entry.PackageName)
                && mod.BaseName.Equals(entry.PackageName, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (incoming.Count != 1 || installed.Length != 1
            || !incoming[0].BaseName.Equals(installed[0].BaseName, StringComparison.OrdinalIgnoreCase)
            || files.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
            throw new InvalidDataException("The downloaded Pak files do not match one existing mod.");

        var updates = files.Select(file =>
        {
            var name = Path.GetFileName(file);
            if (LoosePakMods.IsDisabled(name))
                name = name[..^LoosePakMods.DisabledSuffix.Length];
            if (!installed[0].Enabled)
                name += LoosePakMods.DisabledSuffix;
            return (Source: file, Name: name);
        }).ToArray();
        if (updates.Select(update => update.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != updates.Length)
            throw new InvalidDataException("The update contains duplicate Pak files.");
        var backup = Path.Combine(LoosePaksDir, $".mod-backup-{Guid.NewGuid():N}");
        var next = Path.Combine(LoosePaksDir, $".mod-update-{Guid.NewGuid():N}");
        var movedOld = new List<string>();
        var movedNew = new List<string>();
        try
        {
            Directory.CreateDirectory(backup);
            Directory.CreateDirectory(next);
            foreach (var update in updates)
                File.Copy(update.Source, Path.Combine(next, update.Name), overwrite: false);
            foreach (var oldName in installed[0].Files)
            {
                var oldPath = Path.Combine(LoosePaksDir, oldName);
                if ((File.GetAttributes(oldPath) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked Pak files cannot be updated.");
                File.Move(oldPath, Path.Combine(backup, oldName));
                movedOld.Add(oldName);
            }
            foreach (var update in updates)
            {
                File.Move(Path.Combine(next, update.Name), Path.Combine(LoosePaksDir, update.Name));
                movedNew.Add(update.Name);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            foreach (var name in movedNew)
                File.Delete(Path.Combine(LoosePaksDir, name));
            foreach (var name in movedOld)
                File.Move(Path.Combine(backup, name), Path.Combine(LoosePaksDir, name));
            throw;
        }
        finally
        {
            if (Directory.Exists(next))
            {
                try { Directory.Delete(next, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.Info($"Could not remove temporary mod update files at '{next}': {ex.Message}");
                }
            }
            if (Directory.Exists(backup) && !Directory.EnumerateFileSystemEntries(backup).Any())
                Directory.Delete(backup);
        }
        try { Directory.Delete(backup, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Info($"The update succeeded, but its backup could not be removed at '{backup}': {ex.Message}");
        }
    }

    private static void EnsureNoReparsePoints(string path)
    {
        var pending = new Stack<string>();
        pending.Push(path);
        while (pending.TryPop(out var current))
        {
            var attributes = File.GetAttributes(current);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked files or directories are not supported in mod updates.");
            if ((attributes & FileAttributes.Directory) != 0)
                foreach (var child in Directory.EnumerateFileSystemEntries(current))
                    pending.Push(child);
        }
    }

    public ModEntry? InstallNexusArchive(byte[] archive, string fileName, long modId)
    {
        var staging = Path.Combine(_serverRoot, "nexus-mod-install");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            var safeFileName = Path.GetFileName(fileName);
            var zipPath = Path.Combine(staging, $"nexus-download-{Guid.NewGuid():N}.zip");
            var isZip = LooksLikeZipArchive(archive)
                || Path.GetExtension(safeFileName).Equals(".zip", StringComparison.OrdinalIgnoreCase);
            if (isZip)
            {
                File.WriteAllBytes(zipPath, archive);
                try
                {
                    ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true);
                }
                catch (InvalidDataException)
                {
                    _logger.Info($"Nexus file '{fileName}' was detected as a ZIP but could not be opened.");
                    return null;
                }
            }
            else
            {
                var extension = Path.GetExtension(safeFileName);
                if (extension.Equals(".pak", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".utoc", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".ucas", StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(LoosePaksDir);
                    File.WriteAllBytes(Path.Combine(LoosePaksDir, safeFileName), archive);
                    return new ModEntry
                    {
                        ModName = Path.GetFileNameWithoutExtension(fileName),
                        FolderName = Path.GetFileNameWithoutExtension(fileName),
                        Source = "Nexus",
                        ExternalId = modId.ToString(),
                        Enabled = true,
                        TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    };
                }
                return null;
            }

            var infoPath = Directory.EnumerateFiles(staging, "Info.json", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (infoPath is null)
            {
                var bundledEntry = TryInstallBundledPakAndUe4ssMod(
                    staging,
                    Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                        .Where(file => LoosePakMods.IsPakFamily(file))
                        .ToList(),
                    modId.ToString(),
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                if (bundledEntry is not null)
                {
                    _logger.Info($"Installed bundled UE4SS/Pak Nexus mod {modId}.");
                    return bundledEntry;
                }

                var bundledPalSchemaEntry = TryInstallBundledPakAndPalSchemaMod(
                    staging,
                    Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                        .Where(file => LoosePakMods.IsPakFamily(file))
                        .ToList(),
                    modId.ToString(),
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                if (bundledPalSchemaEntry is not null)
                {
                    _logger.Info($"Installed bundled PalSchema/Pak Nexus mod {modId}.");
                    return bundledPalSchemaEntry;
                }

                var ue4ssEntry = TryInstallUe4ssModDirectory(
                    staging,
                    modId.ToString(),
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                if (ue4ssEntry is not null)
                {
                    _logger.Info($"Installed UE4SS script mod Nexus mod {modId}.");
                    return ue4ssEntry;
                }

                var palSchemaEntry = TryInstallPalSchemaModDirectory(
                    staging,
                    modId.ToString(),
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                if (palSchemaEntry is not null)
                {
                    _logger.Info($"Installed PalSchema Nexus mod {modId}.");
                    return palSchemaEntry;
                }

                var pakFiles = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                    .Where(file => LoosePakMods.IsPakFamily(file))
                    .ToList();
                if (pakFiles.Count > 0)
                {
                    Directory.CreateDirectory(LoosePaksDir);
                    foreach (var file in pakFiles)
                        File.Copy(file, Path.Combine(LoosePaksDir, Path.GetFileName(file)), overwrite: true);
                    var baseName = LoosePakMods.Scan(pakFiles.Select(file => Path.GetFileName(file)!))
                        .FirstOrDefault()?.BaseName
                        ?? $"Nexus mod {modId}";
                    _logger.Info($"Installed loose Pak-family Nexus mod {modId}.");
                    return new ModEntry
                    {
                        ModName = baseName,
                        FolderName = baseName,
                        PackageName = baseName,
                        Source = "Nexus",
                        ExternalId = modId.ToString(),
                        Enabled = true,
                        TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    };
                }
                return null;
            }
            var folderName = $"nexus-{modId}";
            var destination = Path.Combine(WorkshopDir, folderName);
            Directory.CreateDirectory(destination);
            if (File.Exists(zipPath))
                File.Delete(zipPath);
            CopyDirectory(Path.GetDirectoryName(infoPath)!, destination);

            var info = infoPath is null ? null : ReadModInfo(Path.GetDirectoryName(infoPath)!);
            return new ModEntry
            {
                ModName = info?.PackageName is { Length: > 0 } package ? package : $"Nexus mod {modId}",
                PackageName = info?.PackageName ?? "",
                Dependencies = info?.Dependencies.ToList() ?? new List<string>(),
                FolderName = folderName,
                ExternalId = modId.ToString(),
                Source = "Nexus",
                Enabled = true,
                TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>Resolve a configured local Palworld install root or direct <c>~mods</c> folder.</summary>
    public static string ResolveLocalClientPaksDirectory(string configuredDirectory)
    {
        var value = configuredDirectory?.Trim() ?? "";
        if (value.Length == 0)
            return "";
        var leaf = Path.GetFileName(value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return leaf.Equals("~mods", StringComparison.OrdinalIgnoreCase)
            ? value
            : Path.Combine(value, "Pal", "Content", "Paks", "~mods");
    }

    public static string ResolveLocalClientRoot(string configuredDirectory)
    {
        var value = configuredDirectory?.Trim() ?? "";
        if (value.Length == 0)
            return "";
        var leaf = Path.GetFileName(value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!leaf.Equals("~mods", StringComparison.OrdinalIgnoreCase))
            return value;
        var paks = Directory.GetParent(value);
        var content = paks?.Parent;
        var pal = content?.Parent;
        return pal?.Parent?.FullName ?? "";
    }

    /// <summary>Copy enabled Workshop/local mod Pak-family files into a local client's <c>~mods</c> folder.
    /// Previously copied files are removed when disabled or removed, but unrelated user files are never touched.</summary>
    public bool SyncToLocalClientPaks(IReadOnlyList<ModEntry> enabledMods, string configuredDirectory)
    {
        var target = ResolveLocalClientPaksDirectory(configuredDirectory);
        if (target.Length == 0)
        {
            _logger.Info("Local client mod sync skipped: no local client directory is configured.");
            return false;
        }

        Directory.CreateDirectory(target);
        var manifestPath = Path.Combine(target, ".palworld-launcher-mods.json");
        var manifest = LoadLocalModManifest(manifestPath);

        foreach (var oldFile in manifest.CopiedFiles)
        {
            var oldPath = Path.Combine(target, oldFile);
            if (File.Exists(oldPath))
            {
                try { File.Delete(oldPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.Info($"Couldn't remove stale local mod file '{oldFile}': {ex.Message}");
                }
            }
        }

        var copied = new List<string>();
        foreach (var mod in enabledMods
                     .OrderBy(mod => mod.LoadOrder)
                     .ThenBy(mod => mod.ModName, StringComparer.OrdinalIgnoreCase))
        {
            var source = ResolveModSource(mod);
            if (Directory.Exists(source))
            {
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    var extension = Path.GetExtension(file);
                    if (!extension.Equals(".pak", StringComparison.OrdinalIgnoreCase)
                        && !extension.Equals(".utoc", StringComparison.OrdinalIgnoreCase)
                        && !extension.Equals(".ucas", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var fileName = Path.GetFileName(file);
                    var destination = Path.Combine(target, fileName);
                    try
                    {
                        if (!File.Exists(destination) || !FilesEqual(file, destination))
                            File.Copy(file, destination, overwrite: true);
                        copied.Add(fileName);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _logger.Info($"Couldn't sync local mod file '{fileName}' to {target}: {ex.Message}");
                    }
                }
            }

            var looseBaseName = !string.IsNullOrWhiteSpace(mod.BundleId)
                ? mod.FolderName
                : !string.IsNullOrWhiteSpace(mod.PackageName)
                ? mod.PackageName
                : mod.FolderName;
            if (Directory.Exists(LoosePaksDir))
            {
                foreach (var file in Directory.EnumerateFiles(LoosePaksDir, "*", SearchOption.TopDirectoryOnly))
                {
                    if (!LoosePakMods.IsPakFamily(file))
                        continue;
                    var fileBaseName = LoosePakMods.Scan(new[] { Path.GetFileName(file)! })
                        .FirstOrDefault()?.BaseName;
                    if (!string.Equals(fileBaseName, looseBaseName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var fileName = Path.GetFileName(file);
                    var destination = Path.Combine(target, fileName);
                    try
                    {
                        if (!File.Exists(destination) || !FilesEqual(file, destination))
                            File.Copy(file, destination, overwrite: true);
                        copied.Add(fileName);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _logger.Info($"Couldn't sync loose local mod file '{fileName}' to {target}: {ex.Message}");
                    }
                }
            }

            SyncFrameworkFilesToLocalClient(mod, source, configuredDirectory, copied);
        }

        var next = new LocalModManifest
        {
            CopiedFiles = copied.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name).ToList(),
        };
        try
        {
            File.WriteAllText(manifestPath,
                System.Text.Json.JsonSerializer.Serialize(next, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Info($"Couldn't write local mod sync manifest '{manifestPath}': {ex.Message}");
        }
        _logger.Info($"Synced {next.CopiedFiles.Count} Pak-family file(s) to local client mods folder: {target}");
        return true;
    }

    private string ResolveModSource(ModEntry mod)
    {
        var bundlePackage = GetBundleIdentifiers(mod).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(bundlePackage))
        {
            var bundleContent = Path.Combine(PalSchemaContentDir, bundlePackage);
            if (Directory.Exists(bundleContent))
                return bundleContent;
        }
        if (mod.EffectiveLayout.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
        {
            var packageName = !string.IsNullOrWhiteSpace(mod.PackageName) ? mod.PackageName : mod.FolderName;
            if (packageName.Length > 0)
                return Path.Combine(PalSchemaContentDir, packageName);
        }

        var folder = !string.IsNullOrWhiteSpace(mod.WorkshopId) ? mod.WorkshopId : mod.FolderName;
        if (folder.Length == 0)
            return "";
        var source = Path.Combine(WorkshopDir, folder);
        if (!Directory.Exists(source)
            && !string.IsNullOrWhiteSpace(_customModsDirectory))
            source = Path.Combine(_customModsDirectory, folder);
        return source;
    }

    private void SyncFrameworkFilesToLocalClient(
        ModEntry mod,
        string source,
        string configuredDirectory,
        List<string> copied)
    {
        var root = ResolveLocalClientRoot(configuredDirectory);
        if (root.Length == 0)
            return;
        var win64 = Path.Combine(root, "Pal", "Binaries", "Win64");
        Directory.CreateDirectory(win64);

        var scriptName = "";
        var scriptSource = ResolveUe4ssScriptSource(mod, out scriptName);
        if (scriptSource.Length > 0)
        {
            var scriptTarget = Path.Combine(win64, "ue4ss", "Mods", scriptName);
            Directory.CreateDirectory(scriptTarget);
            CopyDirectory(scriptSource, scriptTarget);
            _logger.Info($"Synced UE4SS script mod '{scriptName}' to local client.");
        }

        if (Directory.Exists(source))
        {

        var ue4ssMarker = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Any(file => Path.GetFileName(file).Equals("UE4SS.dll", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(file).Equals("dwmapi.dll", StringComparison.OrdinalIgnoreCase));
        if (ue4ssMarker)
        {
            var ue4ssRoot = Path.Combine(win64, "ue4ss");
            Directory.CreateDirectory(ue4ssRoot);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("dwmapi.dll", StringComparison.OrdinalIgnoreCase))
                {
                    CopyFrameworkFile(file, Path.Combine(win64, name));
                    continue;
                }
                if (name.Equals("UE4SS.dll", StringComparison.OrdinalIgnoreCase))
                {
                    CopyFrameworkFile(file, Path.Combine(ue4ssRoot, name));
                    continue;
                }
                var relative = Path.GetRelativePath(source, file);
                if (relative.StartsWith("Mods" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || relative.StartsWith("ue4ss" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    CopyFrameworkFile(file, Path.Combine(ue4ssRoot, relative.Replace("ue4ss" + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase)));
                }
            }
            _logger.Info($"Synced UE4SS framework/files for '{mod.ModName}' to local client.");
        }

        var palSchemaDlls = Directory.EnumerateFiles(source, "PalSchema*.dll", SearchOption.AllDirectories).ToList();
        if (palSchemaDlls.Count > 0)
        {
            var palSchemaRoot = Path.Combine(win64, "ue4ss", "Mods", "PalSchema");
            Directory.CreateDirectory(palSchemaRoot);
            foreach (var dll in palSchemaDlls)
                CopyFrameworkFile(dll, Path.Combine(palSchemaRoot, Path.GetFileName(dll)));
            foreach (var json in Directory.EnumerateFiles(source, "*.json", SearchOption.AllDirectories))
            {
                var target = Path.Combine(palSchemaRoot, "Content", Path.GetFileName(json));
                CopyFrameworkFile(json, target);
            }
            _logger.Info($"Synced PalSchema framework/files for '{mod.ModName}' to local client.");
        }

        var palSchemaJsonc = Directory.EnumerateFiles(source, "*.jsonc", SearchOption.AllDirectories).ToList();
        if (palSchemaJsonc.Count > 0)
        {
            var palSchemaRoot = Path.Combine(win64, "ue4ss", "Mods", "PalSchema");
            var contentRoot = Path.Combine(palSchemaRoot, "Content");
            Directory.CreateDirectory(contentRoot);
            foreach (var jsonc in palSchemaJsonc)
            {
                var relative = Path.GetRelativePath(source, jsonc);
                var packageName = !string.IsNullOrWhiteSpace(mod.PackageName) ? mod.PackageName : mod.FolderName;
                var target = packageName.Length > 0
                    ? Path.Combine(contentRoot, packageName, relative)
                    : Path.Combine(contentRoot, relative);
                CopyFrameworkFile(jsonc, target);
            }
            _logger.Info($"Synced PalSchema content for '{mod.ModName}' to local client.");
        }
    }
    }

    private string ResolveUe4ssScriptSource(ModEntry mod, out string scriptName)
    {
        scriptName = "";
        foreach (var candidate in GetBundleIdentifiers(mod).Concat(new[] { mod.PackageName, mod.FolderName, mod.ModName })
                     .Where(name => !string.IsNullOrWhiteSpace(name))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var scriptRoot in new[] { Ue4ssModsDir, CustomUe4ssModsDir }
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var source = Path.Combine(scriptRoot, candidate);
                if (!Directory.Exists(source))
                    continue;
                scriptName = Path.GetFileName(source);
                return source;
            }
        }
        return "";
    }

    private void CopyFrameworkFile(string source, string destination)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (!File.Exists(destination) || !FilesEqual(source, destination))
                File.Copy(source, destination, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Info($"Couldn't sync framework file '{Path.GetFileName(source)}': {ex.Message}");
        }
    }

    private sealed class LocalModManifest
    {
        public List<string> CopiedFiles { get; set; } = new();
    }

    private static LocalModManifest LoadLocalModManifest(string path)
    {
        try
        {
            if (File.Exists(path))
                return System.Text.Json.JsonSerializer.Deserialize<LocalModManifest>(File.ReadAllText(path))
                    ?? new LocalModManifest();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
        }
        return new LocalModManifest();
    }

    private static bool LooksLikeZipArchive(byte[] archive)
    {
        if (archive is null || archive.Length < 4)
            return false;
        return archive[0] == 0x50 && archive[1] == 0x4B
            && (archive[2] == 0x03 || archive[2] == 0x05 || archive[2] == 0x07)
            && (archive[3] == 0x04 || archive[3] == 0x06 || archive[3] == 0x08);
    }

    private static bool FilesEqual(string left, string right)
    {
        var leftInfo = new FileInfo(left);
        var rightInfo = new FileInfo(right);
        if (leftInfo.Length != rightInfo.Length)
            return false;
        using var leftStream = File.OpenRead(left);
        using var rightStream = File.OpenRead(right);
        Span<byte> leftBuffer = stackalloc byte[81920];
        Span<byte> rightBuffer = stackalloc byte[81920];
        while (true)
        {
            var leftRead = leftStream.Read(leftBuffer);
            var rightRead = rightStream.Read(rightBuffer);
            if (leftRead != rightRead)
                return false;
            if (leftRead == 0)
                return true;
            if (!leftBuffer[..leftRead].SequenceEqual(rightBuffer[..rightRead]))
                return false;
        }
    }

    /// <summary>UE4SS script-mods folder: <c>Mods\NativeMods\UE4SS\Mods</c>, where UE4SS (installed via a Workshop
    /// mod) keeps its Lua mods. Only exists once a UE4SS mod has been deployed.</summary>
    public string Ue4ssModsDir => Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Mods", "NativeMods", "UE4SS", "Mods");

    /// <summary>Root of a hand-installed UE4SS: <c>Pal\Binaries\Win64\ue4ss</c>. This is where the UE4SS zips
    /// extract to, alongside the dwmapi.dll proxy that loads them, entirely outside Palworld's own mod system.</summary>
    public string CustomUe4ssDir => Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Pal", "Binaries", "Win64", "ue4ss");

    /// <summary>Script-mods folder of a hand-installed UE4SS: <c>Pal\Binaries\Win64\ue4ss\Mods</c>.</summary>
    public string CustomUe4ssModsDir => Path.Combine(CustomUe4ssDir, "Mods");

    /// <summary>The proxy DLL that loads a hand-installed UE4SS: <c>Pal\Binaries\Win64\dwmapi.dll</c>. Nothing
    /// loads UE4SS without it, and renaming it is the documented way to turn a hand install off, so its presence
    /// (not the folder's) is what decides whether a second copy is actually going to load.</summary>
    public string CustomUe4ssLoaderPath => Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Pal", "Binaries", "Win64", "dwmapi.dll");

    /// <summary>True once the server has deployed a Workshop UE4SS (its mods folder exists).</summary>
    public bool Ue4ssDeployed => Directory.Exists(Ue4ssModsDir);

    /// <summary>True when the Workshop side will supply UE4SS: either the server already deployed it, or a mod
    /// source folder holds its DLL and the next start will. The staged half is what makes a conflict detectable
    /// before it bites, since adding UE4SS from the Workshop creates the conflict but the server only deploys it
    /// (and crashes) on the next start.</summary>
    public bool WorkshopUe4ssPresent => Ue4ssDeployed || StagedWorkshopUe4ss();

    /// <summary>Look for UE4SS.dll in the Workshop mod sources. Keyed on the DLL rather than a package name, which
    /// varies by who published the UE4SS item.</summary>
    private bool StagedWorkshopUe4ss() =>
        Directory.Exists(WorkshopDir)
        && Directory.EnumerateDirectories(WorkshopDir).Any(dir => File.Exists(Path.Combine(dir, "UE4SS.dll")));

    /// <summary>True when a hand-installed UE4SS is present. Keyed on the <c>ue4ss</c> folder rather than its Mods
    /// subfolder, so a fresh install with no mods in it yet still counts.</summary>
    public bool CustomUe4ssInstalled => Directory.Exists(CustomUe4ssDir);

    /// <summary>True when a hand-installed UE4SS will actually load, meaning its proxy DLL is still in place.</summary>
    public bool CustomUe4ssLoads => File.Exists(CustomUe4ssLoaderPath);

    /// <summary>Which UE4SS installs are on disk right now.</summary>
    public Ue4ssInstall DetectUe4ss() => Classify(WorkshopUe4ssPresent, CustomUe4ssInstalled, CustomUe4ssLoads);

    /// <summary>
    /// Pure classifier over the two install locations, split out so the four-way outcome (including the crashing
    /// <see cref="Ue4ssInstall.Both"/>) is unit-testable without a server folder. A hand install whose proxy DLL
    /// has been renamed away does NOT count as a conflict: that rename is the documented way to disable it, so
    /// treating the leftover folder as a conflict would make the warning impossible to clear by following its own
    /// advice. The folder still counts for <see cref="Ue4ssInstall.Custom"/>, since a disabled install is the one
    /// whose mods folder the user most likely wants to open.
    /// </summary>
    public static Ue4ssInstall Classify(bool workshopPresent, bool customPresent, bool customLoads) => (workshopPresent, customPresent) switch
    {
        (true, true) => customLoads ? Ue4ssInstall.Both : Ue4ssInstall.Workshop,
        (true, false) => Ue4ssInstall.Workshop,
        (false, true) => Ue4ssInstall.Custom,
        _ => Ue4ssInstall.None,
    };

    /// <summary>Open the server's <c>Mods\Workshop</c> folder in Explorer (creating it first), for the
    /// "drop your own mods here" workflow.</summary>
    public void OpenModsFolder() => OpenFolder(WorkshopDir);

    /// <summary>Open the loose-paks folder (creating it first), for raw .pak mods that aren't Workshop-packaged.</summary>
    public void OpenLoosePaksFolder() => OpenFolder(LoosePaksDir);

    /// <summary>Open the mods folder of whichever UE4SS is on disk, preferring the deployed Workshop one since
    /// that's the side the launcher manages. Returns false when there's nothing to open, which covers both no
    /// UE4SS at all and a Workshop UE4SS that's staged but not deployed yet, so the caller can say which.</summary>
    public bool OpenUe4ssModsFolder()
    {
        if (Ue4ssDeployed)
            OpenFolder(Ue4ssModsDir, create: false);
        else if (CustomUe4ssInstalled)
            // UE4SS is genuinely there, so creating its Mods folder isn't faking an install. The zips ship one,
            // this only covers a trimmed install that dropped it.
            OpenFolder(CustomUe4ssModsDir);
        else
            return false;
        return true;
    }

    /// <summary>Delete a mod's source folder under <c>Mods\Workshop</c>. No-op if the name is blank or the folder
    /// is already gone. The server clears its own deployed copy on the next restart (the mod leaves ActiveModList).
    /// Exceptions propagate so the caller can report a failed delete.</summary>
    public void DeleteModFolder(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
            return;
        var dir = Path.Combine(WorkshopDir, folderName);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
            _logger.Info($"Deleted mod files: Mods\\Workshop\\{folderName}.");
        }
    }

    /// <summary>Move a mod folder to the Windows Recycle Bin instead of permanently deleting it. Falls back to
    /// permanent deletion only if a caller explicitly chooses the existing DeleteModFolder API.</summary>
    public bool MoveModFolderToRecycleBin(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
            return false;
        var dir = Path.Combine(WorkshopDir, folderName);
        if (!Directory.Exists(dir))
            return false;

        var result = MoveToRecycleBin(dir);
        if (result)
            _logger.Info($"Moved mod files to Recycle Bin: Mods\\Workshop\\{folderName}.");
        else
            _logger.Info($"Couldn't move mod files to Recycle Bin: Mods\\Workshop\\{folderName}.");
        return result;
    }

    /// <summary>Remove or recycle the actual source for a tracked mod entry across the supported layouts.</summary>
    public bool MoveModEntrySourceToRecycleBin(ModEntry entry)
    {
        var bundleComponent = GetBundleIdentifiers(entry).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(bundleComponent))
        {
            var removed = false;
            var roots = new List<string>();
            if (!entry.EffectiveLayout.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
                roots.AddRange([Ue4ssModsDir, CustomUe4ssModsDir]);
            if (!entry.EffectiveLayout.Equals("UE4SS", StringComparison.OrdinalIgnoreCase))
                roots.Add(PalSchemaContentDir);
            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var path = Path.Combine(root, bundleComponent);
                if (!Directory.Exists(path))
                    continue;
                if (!MoveToRecycleBin(path))
                    return false;
                removed = true;
            }

            if (Directory.Exists(LoosePaksDir))
            {
                foreach (var file in Directory.EnumerateFiles(LoosePaksDir)
                             .Where(file => LoosePakMods.Scan([Path.GetFileName(file)!])
                                 .Any(mod => mod.BaseName.Equals(entry.FolderName, StringComparison.OrdinalIgnoreCase))))
                {
                    try { File.Delete(file); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _logger.Info($"Couldn't remove loose Pak file '{Path.GetFileName(file)}': {ex.Message}");
                        return false;
                    }
                    removed = true;
                }
            }
            return removed;
        }

        if (entry.EffectiveLayout.Equals("UE4SS", StringComparison.OrdinalIgnoreCase))
        {
            var modName = entry.PackageName.Length > 0 ? entry.PackageName : entry.FolderName;
            var removed = false;
            foreach (var scriptRoot in new[] { Ue4ssModsDir, CustomUe4ssModsDir })
            {
                var scriptDir = Path.Combine(scriptRoot, modName);
                if (Directory.Exists(scriptDir))
                    removed |= MoveToRecycleBin(scriptDir);
            }
            return removed;
        }
        if (entry.Source.Equals("Nexus", StringComparison.OrdinalIgnoreCase))
        {
            var modName = entry.PackageName.Length > 0 ? entry.PackageName : entry.FolderName;
            foreach (var scriptRoot in new[] { Ue4ssModsDir, CustomUe4ssModsDir })
            {
                var scriptDir = Path.Combine(scriptRoot, modName);
                if (Directory.Exists(scriptDir) && MoveToRecycleBin(scriptDir))
                    return true;
            }
        }

        if (entry.EffectiveLayout.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
        {
            var packageName = !string.IsNullOrWhiteSpace(entry.PackageName) ? entry.PackageName : entry.FolderName;
            if (packageName.Length == 0)
                return false;
            var packageDir = Path.Combine(PalSchemaContentDir, packageName);
            return Directory.Exists(packageDir) && MoveToRecycleBin(packageDir);
        }

        var folder = entry.WorkshopId.Length > 0 ? entry.WorkshopId : entry.FolderName;
        if (folder.Length == 0)
            return false;

        var looseFiles = Directory.Exists(LoosePaksDir)
            ? Directory.EnumerateFiles(LoosePaksDir)
                .Where(file => LoosePakMods.Scan(new[] { Path.GetFileName(file)! })
                    .Any(mod => mod.BaseName.Equals(folder, StringComparison.OrdinalIgnoreCase)))
                .ToList()
            : new List<string>();
        foreach (var file in looseFiles)
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Info($"Couldn't remove loose Pak file '{Path.GetFileName(file)}': {ex.Message}");
                return false;
            }
        }
        if (looseFiles.Count > 0)
        {
            foreach (var scriptRoot in new[] { Ue4ssModsDir, CustomUe4ssModsDir })
            {
                var scriptDir = Path.Combine(scriptRoot, entry.ModName);
                if (Directory.Exists(scriptDir))
                    MoveToRecycleBin(scriptDir);
            }
            _logger.Info($"Removed loose Pak-family mod '{folder}'.");
            return true;
        }

        var dir = Path.Combine(WorkshopDir, folder);
        if (!Directory.Exists(dir) && !string.IsNullOrWhiteSpace(_customModsDirectory))
            dir = Path.Combine(_customModsDirectory, folder);
        return Directory.Exists(dir) && MoveToRecycleBin(dir);
    }

    public bool RemoveUe4ssFramework()
    {
        var removed = false;
        foreach (var path in new[]
        {
            Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Pal", "Binaries", "Win64", "dwmapi.dll"),
            CustomUe4ssDir,
            Ue4ssModsDir,
        })
        {
            try
            {
                if (File.Exists(path)) { File.Delete(path); removed = true; }
                if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); removed = true; }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Info($"Couldn't remove UE4SS path '{path}': {ex.Message}");
                return false;
            }
        }
        return removed;
    }

    public bool RemovePalSchemaFramework()
    {
        var removed = false;
        var win64 = Path.Combine(LauncherConfig.ServerDir(_serverRoot), "Pal", "Binaries", "Win64");
        try
        {
            if (Directory.Exists(PalSchemaDir)) { Directory.Delete(PalSchemaDir, recursive: true); removed = true; }
            if (Directory.Exists(win64))
            {
                foreach (var dll in Directory.EnumerateFiles(win64, "PalSchema*.dll", SearchOption.AllDirectories))
                {
                    File.Delete(dll);
                    removed = true;
                }
                var package = Path.Combine(win64, "ue4ss", "Mods", "PalSchema");
                if (Directory.Exists(package)) { Directory.Delete(package, recursive: true); removed = true; }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Info($"Couldn't remove PalSchema framework: {ex.Message}");
            return false;
        }
        return removed;
    }

    private static bool MoveToRecycleBin(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        var operation = new ShFileOperationData
        {
            wFunc = FoDelete,
            pFrom = path + "\0\0",
            fFlags = FofAllowUndo | FofNoConfirmation | FofSilent,
        };
        return ShFileOperation(ref operation) == 0 && !Directory.Exists(path);
    }

    public string? CreateModRollback(string folderName)
    {
        var source = Path.Combine(WorkshopDir, folderName);
        if (!Directory.Exists(source))
            return null;
        var rollbackDir = Path.Combine(_serverRoot, "mod-rollbacks");
        Directory.CreateDirectory(rollbackDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var archive = Path.Combine(rollbackDir, $"{SanitizeFileName(folderName)}-{stamp}.zip");
        ZipFile.CreateFromDirectory(source, archive, CompressionLevel.Optimal, includeBaseDirectory: false);
        _logger.Info($"Created mod rollback: {Path.GetFileName(archive)}.");
        return archive;
    }

    public IReadOnlyList<string> ListModRollbacks(string folderName)
    {
        var rollbackDir = Path.Combine(_serverRoot, "mod-rollbacks");
        if (!Directory.Exists(rollbackDir))
            return Array.Empty<string>();
        var prefix = SanitizeFileName(folderName) + "-";
        return Directory.EnumerateFiles(rollbackDir, "*.zip")
            .Where(path => Path.GetFileName(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool RestoreLatestModRollback(string folderName)
    {
        var latest = ListModRollbacks(folderName).FirstOrDefault();
        if (latest is null)
            return false;
        var destination = Path.Combine(WorkshopDir, folderName);
        if (Directory.Exists(destination))
            Directory.Delete(destination, recursive: true);
        Directory.CreateDirectory(destination);
        ZipFile.ExtractToDirectory(latest, destination, overwriteFiles: true);
        _logger.Info($"Restored mod rollback: {Path.GetFileName(latest)}.");
        return true;
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        return new string(chars);
    }

    private const ushort FoDelete = 3;
    private const ushort FofAllowUndo = 0x40;
    private const ushort FofNoConfirmation = 0x10;
    private const ushort FofSilent = 0x4;

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int ShFileOperation(ref ShFileOperationData fileOperation);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOperationData
    {
        public IntPtr hwnd;
        public ushort wFunc;
        public string pFrom;
        public string pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    /// <summary>Scan the loose-paks folder (<c>~mods</c>) and group the files into mods. Empty when the folder
    /// doesn't exist yet.</summary>
    public IReadOnlyList<LoosePakMods.LoosePakMod> ScanLoosePaks()
    {
        if (!Directory.Exists(LoosePaksDir))
            return Array.Empty<LoosePakMods.LoosePakMod>();
        var names = Directory.EnumerateFiles(LoosePaksDir).Select(f => Path.GetFileName(f)!);
        return LoosePakMods.Scan(names);
    }

    /// <summary>Enable or disable a loose pak mod by renaming its files (never deleting them). Takes effect on the
    /// next server start. Exceptions propagate so the caller can report a failed rename.</summary>
    public void SetLoosePakEnabled(LoosePakMods.LoosePakMod mod, bool enable)
    {
        var plan = LoosePakMods.TogglePlan(mod, enable);
        foreach (var (from, to) in plan)
        {
            var fromPath = Path.Combine(LoosePaksDir, from);
            var toPath = Path.Combine(LoosePaksDir, to);
            if (!File.Exists(fromPath))
                throw new FileNotFoundException("A loose Pak file disappeared before it could be changed.", fromPath);
            if (File.Exists(toPath) || Directory.Exists(toPath))
                throw new IOException($"Cannot rename '{from}' because '{to}' already exists.");
        }
        foreach (var (from, to) in plan)
        {
            File.Move(Path.Combine(LoosePaksDir, from), Path.Combine(LoosePaksDir, to));
        }
        _logger.Info($"{(enable ? "Enabled" : "Disabled")} loose pak mod '{mod.BaseName}', takes effect on the next server start.");
    }

    private void OpenFolder(string dir, bool create = true)
    {
        if (create)
            Directory.CreateDirectory(dir);
        else if (!Directory.Exists(dir))
            return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            _logger.Info($"Couldn't open the folder: {ex.Message}");
        }
    }

    private static ModInfo? ReadModInfo(string modDir)
    {
        var infoPath = Path.Combine(modDir, "Info.json");
        if (!File.Exists(infoPath))
            return null;
        try { return ModInfo.Parse(File.ReadAllText(infoPath)); }
        catch (IOException) { return null; }
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destDir, Path.GetRelativePath(sourceDir, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
