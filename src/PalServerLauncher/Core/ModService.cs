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
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using SharpCompress.Readers.Rar;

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

    /// <summary>Launcher-managed source for native UE4SS mods that are synchronized only to local Palworld clients.</summary>
    public string ClientOnlyUe4ssModsDir => Path.Combine(_serverRoot, "client-only-ue4ss-mods");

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
            || mod.EffectiveLayout.Equals("UE4SSClientOnly", StringComparison.OrdinalIgnoreCase)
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
            || PalSchemaPackageRoots.Any(root => Directory.Exists(Path.Combine(root, name))));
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

    internal static string DisabledComponentRoot(string root) =>
        Path.Combine(Path.GetDirectoryName(root)!, ".launcher-disabled-" + Path.GetFileName(root));

    internal void ReconcileManagedModComponents(IReadOnlyList<ModEntry> mods)
    {
        List<ModBundle>? bundles = null;
        if (mods.Any(mod => !string.IsNullOrWhiteSpace(mod.BundleId)))
        {
            try
            {
                bundles = JsonSerializer.Deserialize<List<ModBundle>>(File.ReadAllText(ModBundlesPath))
                    ?? throw new InvalidDataException("Mod bundle metadata is empty.");
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Mod bundle metadata could not be read.", ex);
            }
        }

        var scriptRoots = new[] { Ue4ssModsDir, CustomUe4ssModsDir };
        var schemaRoots = PalSchemaPackageRoots.ToArray();
        var moves = new Dictionary<string, (string Destination, bool Enabled)>(StringComparer.OrdinalIgnoreCase);
        var pakStates = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods.Where(mod => string.IsNullOrWhiteSpace(mod.WorkshopId)
                     && !mod.EffectiveLayout.Equals("UE4SSClientOnly", StringComparison.OrdinalIgnoreCase)))
        {
            var serverEnabled = mod.Enabled && !mod.ClientOnly;
            var identifiers = string.IsNullOrWhiteSpace(mod.BundleId)
                ? new[] { mod.FolderName, mod.PackageName }
                : bundles!.FirstOrDefault(bundle => bundle.Id.Equals(mod.BundleId, StringComparison.OrdinalIgnoreCase))
                    ?.Identifiers ?? throw new InvalidDataException($"Bundle metadata is missing for mod '{mod.ModName}'.");
            foreach (var name in identifiers.Where(name => !string.IsNullOrWhiteSpace(name))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (name is "." or ".." || Path.IsPathRooted(name)
                    || name.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, ':']) >= 0)
                    throw new InvalidDataException($"Invalid mod component name '{name}'.");

                if (pakStates.TryGetValue(name, out var pakEnabled) && pakEnabled != serverEnabled)
                    throw new InvalidDataException($"Conflicting enable states for mod component '{name}'.");
                pakStates[name] = serverEnabled;
                foreach (var root in scriptRoots.Concat(schemaRoots).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (scriptRoots.Contains(root, StringComparer.OrdinalIgnoreCase)
                        && (name.Equals("PalSchema", StringComparison.OrdinalIgnoreCase) || IsDefaultUe4ssModName(name)))
                        continue;
                    var active = Path.Combine(root, name);
                    var inactive = Path.Combine(DisabledComponentRoot(root), name);
                    var source = serverEnabled ? inactive : active;
                    var destination = serverEnabled ? active : inactive;
                    if (moves.TryGetValue(active, out var previous) && previous.Enabled != serverEnabled)
                        throw new InvalidDataException($"Conflicting enable states for mod component '{name}'.");
                    moves[active] = (destination, serverEnabled);
                    if (Directory.Exists(source) && (Directory.Exists(destination) || File.Exists(destination)))
                        throw new IOException($"Cannot change mod component '{name}': destination already exists: {destination}");
                }
            }
        }

        new ManagedLoosePakStore(_serverRoot, LoosePaksDir).Reconcile(pakStates);

        foreach (var (active, move) in moves)
        {
            var source = move.Enabled ? Path.Combine(DisabledComponentRoot(Path.GetDirectoryName(active)!), Path.GetFileName(active)) : active;
            if (!Directory.Exists(source))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(move.Destination)!);
            Directory.Move(source, move.Destination);
            _logger.Info($"{(move.Enabled ? "Enabled" : "Disabled")} mod component '{Path.GetFileName(active)}' for the next server start.");
        }
    }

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

    private string ExtendModBundle(string bundleId, params string[] identifiers)
    {
        var newIdentifiers = identifiers
            .Where(identifier => !string.IsNullOrWhiteSpace(identifier))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (newIdentifiers.Length == 0)
            return bundleId;

        var bundles = LoadModBundles().ToList();
        var existingIndex = bundles.FindIndex(bundle =>
            bundle.Id.Equals(bundleId, StringComparison.OrdinalIgnoreCase));
        var existingIdentifiers = existingIndex >= 0
            ? bundles[existingIndex].Identifiers
            : Array.Empty<string>();
        var allIdentifiers = existingIdentifiers.Concat(newIdentifiers)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var extendedId = existingIndex >= 0
            ? bundles[existingIndex].Id
            : string.IsNullOrWhiteSpace(bundleId) ? Guid.NewGuid().ToString("N") : bundleId;
        var extendedBundle = new ModBundle(extendedId, allIdentifiers);
        if (existingIndex >= 0)
            bundles[existingIndex] = extendedBundle;
        else
            bundles.Add(extendedBundle);

        try
        {
            File.WriteAllText(ModBundlesPath, JsonSerializer.Serialize(bundles));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Info($"Couldn't persist cross-layout mod bundle metadata: {ex.Message}");
        }
        return extendedId;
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

        var scriptRoots = new[] { Ue4ssModsDir, CustomUe4ssModsDir }.Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var (scriptRoot, disabled) in scriptRoots.SelectMany(root =>
                     new[] { (root, false), (DisabledComponentRoot(root), true) }))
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
                    looseMatch.Enabled = looseMatch.Enabled && !disabled && !File.Exists(Path.Combine(modDir, "disabled.txt"));
                    continue;
                }
                discovered.Add(new ModEntry
                {
                    ModName = modName,
                    PackageName = modName,
                    FolderName = modName,
                    Source = "UE4SS",
                    Enabled = !disabled && !File.Exists(Path.Combine(modDir, "disabled.txt")),
                    LoadOrder = discovered.Count,
                });
            }
        }

        foreach (var (schemaRoot, disabled) in PalSchemaPackageRoots.SelectMany(root =>
                     new[] { (root, false), (DisabledComponentRoot(root), true) }))
        {
            if (!Directory.Exists(schemaRoot))
                continue;
            foreach (var packageDir in Directory.EnumerateDirectories(schemaRoot)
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
                    Enabled = !disabled,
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

    internal string StagedLoosePaksDir => new ManagedLoosePakStore(_serverRoot, LoosePaksDir).SourceDirectory;

    private string NewStagedPakPath(string fileName)
    {
        var name = Path.GetFileName(fileName);
        if (LoosePakMods.IsDisabled(name))
            name = name[..^LoosePakMods.DisabledSuffix.Length];
        if (!LoosePakMods.IsPakFamily(name))
            throw new InvalidDataException($"Invalid Pak filename: {fileName}");
        var destination = Path.Combine(StagedLoosePaksDir, name);
        if (File.Exists(destination) || Directory.Exists(destination)
            || File.Exists(Path.Combine(LoosePaksDir, name))
            || File.Exists(Path.Combine(LoosePaksDir, name + LoosePakMods.DisabledSuffix)))
            throw new IOException($"A Pak with this name already exists: {name}");
        return destination;
    }

    private void ImportLoosePakFiles(IReadOnlyList<string> files)
    {
        var destinations = files.Select(file => NewStagedPakPath(file)).ToArray();
        if (destinations.Distinct(StringComparer.OrdinalIgnoreCase).Count() != destinations.Length)
            throw new InvalidDataException("The archive contains duplicate Pak filenames.");
        Directory.CreateDirectory(StagedLoosePaksDir);
        var created = new List<string>();
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                File.Copy(files[i], destinations[i], overwrite: false);
                created.Add(destinations[i]);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var file in created)
                File.Delete(file);
            throw;
        }
    }

    public string PalSchemaDir => Path.Combine(ModsDir, "PalSchema");
    public string PalSchemaContentDir => Path.Combine(PalSchemaDir, "Content");

    private string PalSchemaRuntimeModsDir =>
        Path.Combine(Directory.Exists(Path.Combine(Ue4ssModsDir, "PalSchema")) ? Ue4ssModsDir
            : Directory.Exists(Path.Combine(CustomUe4ssModsDir, "PalSchema")) ? CustomUe4ssModsDir
            : Ue4ssDeployed ? Ue4ssModsDir : CustomUe4ssModsDir, "PalSchema", "mods");

    internal IEnumerable<string> PalSchemaPackageRoots =>
        new[] { PalSchemaRuntimeModsDir, Path.Combine(Ue4ssModsDir, "PalSchema", "mods"),
            Path.Combine(CustomUe4ssModsDir, "PalSchema", "mods"), PalSchemaContentDir }
        .Distinct(StringComparer.OrdinalIgnoreCase);

    private string ResolvePalSchemaPackage(string packageName) =>
        PalSchemaPackageRoots.SelectMany(root => new[] { Path.Combine(root, packageName), Path.Combine(DisabledComponentRoot(root), packageName) })
            .FirstOrDefault(Directory.Exists) ?? Path.Combine(PalSchemaRuntimeModsDir, packageName);

    private static bool IsPalSchemaBlueprint(string file) =>
        IsPalSchemaJsonFile(file)
        && file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment.Equals("blueprints", StringComparison.OrdinalIgnoreCase));

    private static bool IsPalSchemaRawContent(string file) =>
        IsPalSchemaJsonFile(file)
        && file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment.Equals("raw", StringComparison.OrdinalIgnoreCase));

    private static bool IsPalSchemaItemsContent(string file) =>
        IsPalSchemaJsonFile(file)
        && file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment.Equals("items", StringComparison.OrdinalIgnoreCase));

    private static bool IsPalSchemaTranslationsContent(string file) =>
        IsPalSchemaJsonFile(file)
        && file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment.Equals("translations", StringComparison.OrdinalIgnoreCase));

    private static bool IsPalSchemaJsonFile(string file) =>
        (Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(file).Equals(".jsonc", StringComparison.OrdinalIgnoreCase));

    private static bool IsPalSchemaRuntimeModsDirectory(string path) =>
        string.Equals(Path.GetFileName(path), "mods", StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "PalSchema", StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))), "Mods",
            StringComparison.OrdinalIgnoreCase);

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
            return new[] { Ue4ssModsDir, CustomUe4ssModsDir }
                .Select(root => Path.Combine(root, "PalSchema"))
                .Any(path => Directory.Exists(path)
                    && Directory.EnumerateFileSystemEntries(path)
                        .Any(item => !Path.GetFileName(item).Equals("mods", StringComparison.OrdinalIgnoreCase)));
        }
    }

    public void OpenPalSchemaFolder() => OpenFolder(PalSchemaContentDir);

    /// <summary>Install a mod archive from a local ZIP, RAR, or 7z. Supports packed .pak/.utoc/.ucas files and server
    /// mods with an <c>Info.json</c>. Imports are tracked separately from Workshop/Nexus downloads.</summary>
    public ModEntry? InstallLocalModZip(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return null;
        var extension = Path.GetExtension(zipPath);
        var isRar = extension.Equals(".rar", StringComparison.OrdinalIgnoreCase);
        var isSevenZip = extension.Equals(".7z", StringComparison.OrdinalIgnoreCase);
        if (!isRar && !isSevenZip && !extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            return null;
        var archiveSource = isRar ? "RAR" : isSevenZip ? "7Z" : "ZIP";

        var staging = Path.Combine(_serverRoot, "local-mod-install");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            if (isRar)
            {
                using var input = File.OpenRead(zipPath);
                ExtractRar(input, staging, overwrite: true);
            }
            else if (isSevenZip)
            {
                using var input = File.OpenRead(zipPath);
                ExtractSevenZip(input, staging, overwrite: true);
            }
            else
                ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var nativeUe4ssEntry = TryInstallNativeUe4ssClientMod(staging, archiveSource, now);
            if (nativeUe4ssEntry is not null)
                return nativeUe4ssEntry;
            var infoPath = Directory.EnumerateFiles(staging, "Info.json", SearchOption.AllDirectories)
                .FirstOrDefault();
            var pakFiles = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                .Where(file => LoosePakMods.IsPakFamily(file))
                .ToList();
            var bundledMod = infoPath is null ? TryInstallBundledPakAndUe4ssMod(staging, pakFiles, "", now) : null;
            if (bundledMod is not null)
            {
                bundledMod.Source = archiveSource;
                _logger.Info($"Installed bundled UE4SS/Pak mod '{bundledMod.ModName}'.");
                return bundledMod;
            }
            var bundledPalSchemaMod = infoPath is null
                ? TryInstallBundledPakAndPalSchemaMod(staging, pakFiles, "", now) : null;
            if (bundledPalSchemaMod is not null)
            {
                bundledPalSchemaMod.Source = archiveSource;
                _logger.Info($"Installed bundled PalSchema/Pak mod '{bundledPalSchemaMod.ModName}'.");
                return bundledPalSchemaMod;
            }
            if (infoPath is null && pakFiles.Count > 0)
            {
                ImportLoosePakFiles(pakFiles);
                var baseName = LoosePakMods.Scan(pakFiles.Select(file => Path.GetFileName(file)!)).FirstOrDefault()?.BaseName
                    ?? Path.GetFileNameWithoutExtension(zipPath);
                _logger.Info($"Installed loose Pak-family mod archive '{Path.GetFileName(zipPath)}'.");
                return new ModEntry
                {
                    ModName = baseName,
                    FolderName = baseName,
                    Source = archiveSource,
                    Enabled = true,
                    TimeInstalled = now,
                };
            }

            if (infoPath is null)
            {
                var ue4ssEntry = TryInstallUe4ssModDirectory(staging, "", now);
                if (ue4ssEntry is not null)
                {
                    _logger.Info($"Installed UE4SS script mod archive '{zipPath}'.");
                    return ue4ssEntry;
                }
                var palSchemaEntry = TryInstallPalSchemaModDirectory(staging, "", now);
                if (palSchemaEntry is not null)
                {
                    _logger.Info($"Installed PalSchema mod archive '{Path.GetFileName(zipPath)}'.");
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
            _logger.Info($"Installed local mod archive '{Path.GetFileName(zipPath)}'.");
            return new ModEntry
            {
                ModName = info?.PackageName is { Length: > 0 } package ? package : Path.GetFileNameWithoutExtension(zipPath),
                PackageName = info?.PackageName ?? "",
                Dependencies = info?.Dependencies.ToList() ?? new List<string>(),
                FolderName = folderName,
                Source = archiveSource,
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

    private ModEntry? TryInstallNativeUe4ssClientMod(string staging, string archiveSource, long installedTimestamp)
    {
        var modDirectories = Directory.EnumerateDirectories(staging, "*", SearchOption.AllDirectories)
            .Where(dir =>
                IsNativeUe4ssModPath(staging, dir)
                && File.Exists(Path.Combine(dir, "enabled.txt"))
                && File.Exists(Path.Combine(dir, "dlls", "main.dll")))
            .Take(2)
            .ToList();
        if (modDirectories.Count != 1)
            return null;

        var modDirectory = modDirectories[0];
        var modName = Path.GetFileName(modDirectory);
        if (string.IsNullOrWhiteSpace(modName))
            return null;

        var destination = Path.Combine(ClientOnlyUe4ssModsDir, modName);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException($"The client-only UE4SS mod '{modName}' already exists. Remove it before importing it again.");
        CopyDirectory(modDirectory, destination);
        _logger.Info($"Installed client-only UE4SS mod '{modName}' to managed source.");
        return new ModEntry
        {
            ModName = modName,
            PackageName = modName,
            FolderName = modName,
            Source = archiveSource,
            InstallLayout = "UE4SSClientOnly",
            // Enabled means enabled on the server; a client-only mod never is.
            Enabled = false,
            ClientOnly = true,
            TimeInstalled = installedTimestamp,
        };
    }

    private static bool IsNativeUe4ssModPath(string staging, string modDirectory)
    {
        var segments = Path.GetRelativePath(staging, modDirectory)
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index + 5 < segments.Length; index++)
        {
            if (segments[index].Equals("Pal", StringComparison.OrdinalIgnoreCase)
                && segments[index + 1].Equals("Binaries", StringComparison.OrdinalIgnoreCase)
                && segments[index + 2].Equals("Win64", StringComparison.OrdinalIgnoreCase)
                && segments[index + 3].Equals("ue4ss", StringComparison.OrdinalIgnoreCase)
                && segments[index + 4].Equals("Mods", StringComparison.OrdinalIgnoreCase)
                && index + 5 == segments.Length - 1)
                return true;
        }
        return false;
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

        ImportLoosePakFiles(pakFiles);

        var serverModDir = Ue4ssDeployed
            ? Path.Combine(Ue4ssModsDir, modName)
            : Path.Combine(CustomUe4ssModsDir, modName);
        Directory.CreateDirectory(serverModDir);
        CopyDirectory(modDir, serverModDir);

        _logger.Info($"Deployed bundled UE4SS script mod '{modName}' to {serverModDir}.");
        var palSchemaEntry = TryInstallPalSchemaModDirectory(
            staging,
            externalId,
            installedTimestamp);
        var pakBaseName = LoosePakMods.Scan(pakFiles.Select(file => Path.GetFileName(file)!))
            .FirstOrDefault()?.BaseName ?? modName;
        var bundleId = ExtendModBundle(
            palSchemaEntry?.BundleId ?? "",
            modName,
            pakBaseName,
            palSchemaEntry?.PackageName ?? "");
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
    /// Detect a PalSchema content package and install it in the active UE4SS PalSchema mods folder.
    /// PalSchema packages contain one or more <c>.json</c> or <c>.jsonc</c> files below a
    /// <c>blueprints</c>, <c>raw</c>, <c>items</c>, or <c>translations</c> directory.
    /// The top-level package directory is preserved where present.
    /// </summary>
    private ModEntry? TryInstallPalSchemaModDirectory(string staging, string externalId, long installedTimestamp)
    {
        var packagedEntry = TryInstallPrepackagedPalSchemaMods(staging, externalId, installedTimestamp);
        if (packagedEntry is not null)
            return packagedEntry;

        var blueprints = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
            .Where(IsPalSchemaBlueprint).ToList();
        var hasBlueprints = blueprints.Count > 0;
        var raw = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
            .Where(IsPalSchemaRawContent).ToList();
        var items = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
            .Where(IsPalSchemaItemsContent).ToList();
        var translations = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
            .Where(IsPalSchemaTranslationsContent).ToList();
        var contentFiles = hasBlueprints
            ? blueprints
            : raw.Count > 0
                ? raw
                : items.Count > 0
                    ? items
                    : translations;
        if (contentFiles.Count == 0)
            return null;

        string? topLevel = null;
        foreach (var file in contentFiles)
        {
            var relative = Path.GetRelativePath(staging, file);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var packageRoot = hasBlueprints
                ? segments.Length > 1 && !segments[0].Equals("blueprints", StringComparison.OrdinalIgnoreCase)
                    ? segments[0]
                    : null
                : segments.Length > 1
                    && !segments[0].Equals("raw", StringComparison.OrdinalIgnoreCase)
                    && !segments[0].Equals("items", StringComparison.OrdinalIgnoreCase)
                    && !segments[0].Equals("translations", StringComparison.OrdinalIgnoreCase)
                        ? segments[0]
                        : null;
            if (packageRoot is not null)
            {
                var candidate = Path.Combine(staging, packageRoot);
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
        var target = Path.Combine(PalSchemaRuntimeModsDir, packageName);
        // Copy the whole package verbatim: PalSchema reads raw/, blueprints/, items/ and translations/
        // side by side, so remapping or filtering folders drops content the mod depends on.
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

    private ModEntry? TryInstallPrepackagedPalSchemaMods(
        string staging,
        string externalId,
        long installedTimestamp)
    {
        var packageDirectories = Directory.EnumerateDirectories(staging, "mods", SearchOption.AllDirectories)
            .Where(IsPalSchemaRuntimeModsDirectory)
            .SelectMany(Directory.EnumerateDirectories)
            .Where(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Any(IsPalSchemaJsonFile))
            .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var packages = packageDirectories
            .Select(directory => (Directory: directory, Name: Path.GetFileName(directory) ?? ""))
            .Where(package => package.Name.Length > 0)
            .ToList();
        if (packages.Count == 0)
            return null;

        var packageNames = packages.Select(package => package.Name).ToArray();
        foreach (var package in packages)
            CopyDirectory(package.Directory, Path.Combine(PalSchemaRuntimeModsDir, package.Name));

        var primaryPackage = packageNames[0];
        var bundleId = packageNames.Length > 1 ? RecordModBundle(packageNames) : "";
        return new ModEntry
        {
            ModName = primaryPackage,
            PackageName = primaryPackage,
            FolderName = primaryPackage,
            Source = externalId.Length > 0 ? "Nexus" : "PalSchema",
            InstallLayout = externalId.Length > 0 ? "PalSchema" : "",
            ExternalId = externalId,
            Enabled = true,
            TimeInstalled = installedTimestamp,
            BundleId = bundleId,
        };
    }

    /// <summary>
    /// Install a package that contains both loose Paks and PalSchema content as one tracked mod.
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

        ImportLoosePakFiles(pakFiles);

        var pakBaseName = LoosePakMods.Scan(pakFiles.Select(file => Path.GetFileName(file)!))
            .FirstOrDefault()?.BaseName;
        var bundleId = ExtendModBundle(
            palSchemaEntry.BundleId,
            palSchemaEntry.PackageName,
            pakBaseName ?? "");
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

    public void UpdateExistingModArchive(ModEntry entry, byte[] archive, string fileName, bool replacePalSchemaConfig = false)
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
            else if (LooksLikeRarArchive(archive)
                     || Path.GetExtension(fileName).Equals(".rar", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = new MemoryStream(archive, writable: false);
                ExtractRar(stream, staging, overwrite: false);
            }
            else if (LooksLikeSevenZipArchive(archive)
                     || Path.GetExtension(fileName).Equals(".7z", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = new MemoryStream(archive, writable: false);
                ExtractSevenZip(stream, staging, overwrite: false);
            }
            else if (LoosePakMods.IsPakFamily(Path.GetFileName(fileName)))
                File.WriteAllBytes(Path.Combine(staging, Path.GetFileName(fileName)), archive);
            else
                throw new InvalidDataException($"The update '{fileName}' must be a ZIP, RAR, or 7z archive or Pak-family file.");
            UpdateExistingModDirectory(entry, staging, replacePalSchemaConfig);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    public void UpdateExistingModDirectory(ModEntry entry, string downloadedDirectory, bool replacePalSchemaConfig = false)
    {
        ReplaceExistingModDirectory(entry, downloadedDirectory, replacePalSchemaConfig);
        entry.TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    private void ReplaceExistingModDirectory(ModEntry entry, string downloadedDirectory, bool replacePalSchemaConfig)
    {
        if (!string.IsNullOrWhiteSpace(entry.BundleId))
        {
            UpdateBundledMod(entry, downloadedDirectory);
            return;
        }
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
        var schemaFiles = Directory.EnumerateFiles(downloadedDirectory, "*", SearchOption.AllDirectories)
            .Where(IsPalSchemaBlueprint).ToArray();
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
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(root => new[] { Path.Combine(root, folder), Path.Combine(DisabledComponentRoot(root), folder) })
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
            var destination = ResolvePalSchemaPackage(folder);
            var matches = Directory.EnumerateDirectories(downloadedDirectory, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetFileName(path).Equals(folder, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (Directory.Exists(destination) && matches.Length == 1)
            {
                EnsureNoReparsePoints(destination);
                var changed = Directory.EnumerateFiles(matches[0], "*", SearchOption.AllDirectories)
                    .Where(ModConfigService.IsConfigCandidate)
                    .Select(file => Path.GetRelativePath(matches[0], file))
                    .Where(relative => File.Exists(Path.Combine(destination, relative))
                        && !FilesEqual(Path.Combine(destination, relative), Path.Combine(matches[0], relative)))
                    .ToArray();
                if (changed.Length > 0 && !replacePalSchemaConfig)
                    throw new PalSchemaConfigChangedException(changed);
                // When replacing is allowed, files shipped in the download win; installed-only configs are still kept.
                ReplaceModDirectory(matches[0], destination, keepInstalledConfigs: !replacePalSchemaConfig);
                return;
            }
        }
        throw new InvalidDataException("The downloaded archive could not be matched safely to this mod.");
    }

    /// <summary>
    /// Update every component of a cross-layout bundle (loose Paks, UE4SS scripts, PalSchema packages) as one
    /// unit. The download must contain exactly the components already installed for the bundle; all parts are
    /// validated before anything changes, and any failure while applying restores the previous files.
    /// </summary>
    private void UpdateBundledMod(ModEntry entry, string downloadedDirectory)
    {
        var identifiers = GetBundleIdentifiers(entry)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (identifiers.Length == 0)
            throw new InvalidDataException("The bundle metadata for this mod could not be found.");
        if (identifiers.Any(name => Path.GetFileName(name) != name || name is "." or ".."))
            throw new InvalidDataException("The existing bundle components cannot be identified safely.");
        EnsureNoReparsePoints(downloadedDirectory);
        if (Directory.EnumerateFiles(downloadedDirectory, "Info.json", SearchOption.AllDirectories).Any())
            throw new InvalidDataException("The downloaded archive does not match this bundled mod.");
        var known = new HashSet<string>(identifiers, StringComparer.OrdinalIgnoreCase);

        // Incoming components.
        var incomingPakFiles = Directory.EnumerateFiles(downloadedDirectory, "*", SearchOption.AllDirectories)
            .Where(LoosePakMods.IsPakFamily).ToArray();
        var incomingPaks = LoosePakMods.Scan(incomingPakFiles.Select(file => Path.GetFileName(file)!))
            .ToDictionary(pak => pak.BaseName, StringComparer.OrdinalIgnoreCase);
        var incomingScripts = Directory.EnumerateDirectories(downloadedDirectory, "Scripts", SearchOption.AllDirectories)
            .Select(dir => Path.GetDirectoryName(dir)!)
            .ToArray();
        var scriptGroups = incomingScripts.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToArray();
        if (scriptGroups.Any(group => group.Count() > 1))
            throw new InvalidDataException("The update contains duplicate UE4SS script folders.");
        var unknown = incomingPaks.Keys.Concat(scriptGroups.Select(group => group.Key!))
            .Where(name => !known.Contains(name)).ToArray();
        if (unknown.Length > 0)
            throw new InvalidDataException($"The update contains components that are not part of this bundle: {string.Join(", ", unknown)}.");

        // Installed components and their incoming counterparts.
        var installedPaks = ScanLoosePaks().Where(pak => known.Contains(pak.BaseName)).ToArray();
        var scriptRoots = new[] { Ue4ssModsDir, CustomUe4ssModsDir }.Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(root => new[] { root, DisabledComponentRoot(root) }).ToArray();
        var directoryPlan = new List<(string Source, string Destination, bool Schema)>();
        foreach (var name in identifiers)
        {
            var scriptDestinations = scriptRoots.Select(root => Path.Combine(root, name))
                .Where(Directory.Exists).ToArray();
            if (scriptDestinations.Length > 1)
                throw new InvalidDataException($"The bundle component '{name}' exists in more than one UE4SS folder.");
            if (scriptDestinations.Length == 1)
            {
                var source = scriptGroups.FirstOrDefault(group => group.Key!.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?.Single() ?? throw new InvalidDataException($"The update is missing the UE4SS script folder '{name}'.");
                directoryPlan.Add((source, scriptDestinations[0], false));
                continue;
            }

            var schemaDestination = PalSchemaPackageRoots
                .SelectMany(root => new[] { Path.Combine(root, name), Path.Combine(DisabledComponentRoot(root), name) })
                .FirstOrDefault(Directory.Exists);
            if (schemaDestination is null)
                continue;
            var schemaSources = Directory.EnumerateDirectories(downloadedDirectory, name, SearchOption.AllDirectories)
                .Where(dir => !incomingScripts.Contains(dir, StringComparer.OrdinalIgnoreCase)
                    && Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(IsPalSchemaJsonFile))
                .ToArray();
            // A package folder nested inside another match (e.g. Name/Name) resolves to the outermost.
            schemaSources = schemaSources.Where(dir => !schemaSources.Any(other =>
                !other.Equals(dir, StringComparison.OrdinalIgnoreCase)
                && dir.StartsWith(other + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (schemaSources.Length != 1)
                throw new InvalidDataException($"The update is missing the PalSchema package '{name}'.");
            EnsureNoReparsePoints(schemaDestination);
            foreach (var file in Directory.EnumerateFiles(schemaSources[0], "*", SearchOption.AllDirectories)
                         .Where(ModConfigService.IsConfigCandidate))
            {
                var existing = Path.Combine(schemaDestination, Path.GetRelativePath(schemaSources[0], file));
                if (File.Exists(existing) && !FilesEqual(existing, file))
                    throw new InvalidDataException("The update changes PalSchema configuration files; update it manually to preserve your settings.");
            }
            directoryPlan.Add((schemaSources[0], schemaDestination, true));
        }
        foreach (var pak in installedPaks)
            if (!incomingPaks.ContainsKey(pak.BaseName))
                throw new InvalidDataException($"The update is missing the Pak files for '{pak.BaseName}'.");
        foreach (var name in incomingPaks.Keys)
            if (!installedPaks.Any(pak => pak.BaseName.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"The update adds Pak files for '{name}' that are not installed.");
        var newScripts = scriptGroups.Select(group => group.Key!)
            .Where(name => !directoryPlan.Any(plan => !plan.Schema
                && Path.GetFileName(plan.Destination).Equals(name, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (newScripts.Length > 0)
            throw new InvalidDataException($"The update adds UE4SS scripts that are not installed: {string.Join(", ", newScripts)}.");
        if (directoryPlan.Count == 0 && installedPaks.Length == 0)
            throw new InvalidDataException("No installed components were found for this bundled mod.");

        // Back up everything that will change so a failure part-way through can be undone.
        var backupRoot = Path.Combine(Path.GetTempPath(), $"pal-bundle-backup-{Guid.NewGuid():N}");
        var pakBackups = new List<(string Directory, IReadOnlyList<string> Files, string BaseName)>();
        var dirBackups = new List<(string Destination, string Backup)>();
        try
        {
            foreach (var pak in installedPaks)
            {
                var staged = Directory.Exists(StagedLoosePaksDir)
                    && pak.Files.Any(name => File.Exists(Path.Combine(StagedLoosePaksDir, name)));
                var pakDirectory = staged ? StagedLoosePaksDir : LoosePaksDir;
                var backup = Path.Combine(backupRoot, "paks", pak.BaseName);
                Directory.CreateDirectory(backup);
                foreach (var file in pak.Files)
                    File.Copy(Path.Combine(pakDirectory, file), Path.Combine(backup, file));
                pakBackups.Add((pakDirectory, pak.Files, pak.BaseName));
            }
            foreach (var (_, destination, _) in directoryPlan)
            {
                var backup = Path.Combine(backupRoot, "dirs", dirBackups.Count.ToString());
                CopyDirectory(destination, backup);
                dirBackups.Add((destination, backup));
            }

            var appliedPaks = 0;
            var applied = 0;
            try
            {
                foreach (var pak in pakBackups)
                {
                    var files = incomingPakFiles.Where(file => incomingPaks[pak.BaseName].Files
                        .Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase)).ToArray();
                    UpdateLoosePak(new ModEntry { FolderName = pak.BaseName }, files);
                    appliedPaks++;
                }
                foreach (var (source, destination, _) in directoryPlan)
                {
                    ReplaceModDirectory(source, destination);
                    applied++;
                }
            }
            catch
            {
                // Each step is atomic on its own, so only the steps that completed need undoing.
                RestoreBundleBackup(pakBackups.Take(appliedPaks).ToArray(), backupRoot, dirBackups.Take(applied).ToArray());
                throw;
            }
            _logger.Info($"Updated bundled mod '{entry.ModName}' ({installedPaks.Length} Pak, {applied} folder component(s)).");
        }
        finally
        {
            if (Directory.Exists(backupRoot))
            {
                try { Directory.Delete(backupRoot, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.Info($"Could not remove bundle update backup at '{backupRoot}': {ex.Message}");
                }
            }
        }
    }

    private void RestoreBundleBackup(
        IReadOnlyList<(string Directory, IReadOnlyList<string> Files, string BaseName)> pakBackups,
        string backupRoot,
        IReadOnlyList<(string Destination, string Backup)> dirBackups)
    {
        foreach (var (pakDirectory, files, baseName) in pakBackups)
        {
            foreach (var current in LoosePakMods.Scan(Directory.EnumerateFiles(pakDirectory)
                         .Select(file => Path.GetFileName(file)!))
                         .Where(pak => pak.BaseName.Equals(baseName, StringComparison.OrdinalIgnoreCase))
                         .SelectMany(pak => pak.Files))
                File.Delete(Path.Combine(pakDirectory, current));
            foreach (var file in files)
                File.Copy(Path.Combine(backupRoot, "paks", baseName, file), Path.Combine(pakDirectory, file), overwrite: true);
        }
        foreach (var (destination, backup) in dirBackups)
        {
            if (Directory.Exists(destination))
                Directory.Delete(destination, recursive: true);
            CopyDirectory(backup, destination);
        }
        _logger.Info("Bundled mod update failed; restored the previous files.");
    }

    private void ReplaceModDirectory(string source, string destination, bool keepInstalledConfigs = true)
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
                .Where(ModConfigService.IsConfigCandidate)
                .Where(config => keepInstalledConfigs || !File.Exists(Path.Combine(next, Path.GetRelativePath(destination, config)))))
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

        var staged = Directory.Exists(StagedLoosePaksDir) && installed[0].Files
            .Any(name => File.Exists(Path.Combine(StagedLoosePaksDir, name)));
        var pakDirectory = staged ? StagedLoosePaksDir : LoosePaksDir;
        var updates = files.Select(file =>
        {
            var name = Path.GetFileName(file);
            if (LoosePakMods.IsDisabled(name))
                name = name[..^LoosePakMods.DisabledSuffix.Length];
            if (!staged && !installed[0].Enabled)
                name += LoosePakMods.DisabledSuffix;
            return (Source: file, Name: name);
        }).ToArray();
        if (updates.Select(update => update.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != updates.Length)
            throw new InvalidDataException("The update contains duplicate Pak files.");
        var backup = Path.Combine(pakDirectory, $".mod-backup-{Guid.NewGuid():N}");
        var next = Path.Combine(pakDirectory, $".mod-update-{Guid.NewGuid():N}");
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
                var oldPath = Path.Combine(pakDirectory, oldName);
                if ((File.GetAttributes(oldPath) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked Pak files cannot be updated.");
                File.Move(oldPath, Path.Combine(backup, oldName));
                movedOld.Add(oldName);
            }
            foreach (var update in updates)
            {
                File.Move(Path.Combine(next, update.Name), Path.Combine(pakDirectory, update.Name));
                movedNew.Add(update.Name);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            foreach (var name in movedNew)
                File.Delete(Path.Combine(pakDirectory, name));
            foreach (var name in movedOld)
                File.Move(Path.Combine(backup, name), Path.Combine(pakDirectory, name));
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

    public void ValidateAdditionalNexusArchive(
        byte[] archive, string fileName, long modId, long fileId, IReadOnlyList<ModEntry> trackedMods)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var preview = new ModService(root, _logger);
            if (Ue4ssDeployed)
                Directory.CreateDirectory(preview.Ue4ssModsDir);
            if (Directory.Exists(Path.Combine(Ue4ssModsDir, "PalSchema")))
                Directory.CreateDirectory(Path.Combine(preview.Ue4ssModsDir, "PalSchema"));
            if (Directory.Exists(Path.Combine(CustomUe4ssModsDir, "PalSchema")))
                Directory.CreateDirectory(Path.Combine(preview.CustomUe4ssModsDir, "PalSchema"));

            var entry = preview.InstallNexusArchive(archive, fileName, modId, fileId);
            if (entry is null)
                return;
            if (trackedMods.Any(mod =>
                (!string.IsNullOrWhiteSpace(entry.FolderName)
                    && entry.FolderName.Equals(mod.FolderName, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(entry.PackageName)
                    && entry.PackageName.Equals(mod.PackageName, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("This file targets a mod already in the library. Update that mod instead.");

            var previewServer = LauncherConfig.ServerDir(root);
            if (!Directory.Exists(previewServer))
                return;
            var server = LauncherConfig.ServerDir(_serverRoot);
            foreach (var file in Directory.EnumerateFiles(previewServer, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(server, Path.GetRelativePath(previewServer, file));
                if (File.Exists(target) || Directory.Exists(target))
                    throw new InvalidDataException($"This file would overwrite an existing mod file: {target}");
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    public ModEntry? InstallNexusArchive(byte[] archive, string fileName, long modId, long fileId = 0)
    {
        var staging = Path.Combine(_serverRoot, "nexus-mod-install");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            var safeFileName = Path.GetFileName(fileName);
            var zipPath = Path.Combine(staging, $"nexus-download-{Guid.NewGuid():N}.zip");
            var zipSignature = LooksLikeZipArchive(archive);
            var rarSignature = LooksLikeRarArchive(archive);
            var sevenZipSignature = LooksLikeSevenZipArchive(archive);
            var isRar = rarSignature || (!zipSignature
                && !sevenZipSignature
                && Path.GetExtension(safeFileName).Equals(".rar", StringComparison.OrdinalIgnoreCase));
            var isZip = zipSignature || (!rarSignature
                && !sevenZipSignature
                && Path.GetExtension(safeFileName).Equals(".zip", StringComparison.OrdinalIgnoreCase));
            var isSevenZip = sevenZipSignature || (!rarSignature && !zipSignature
                && Path.GetExtension(safeFileName).Equals(".7z", StringComparison.OrdinalIgnoreCase));
            if (isRar)
            {
                using var input = new MemoryStream(archive, writable: false);
                ExtractRar(input, staging, overwrite: true);
            }
            else if (isZip)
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
                // Remove the downloaded archive so it can't be copied along with a root-level package.
                File.Delete(zipPath);
            }
            else if (isSevenZip)
            {
                using var input = new MemoryStream(archive, writable: false);
                ExtractSevenZip(input, staging, overwrite: true);
            }
            else
            {
                var extension = Path.GetExtension(safeFileName);
                if (extension.Equals(".pak", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".utoc", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".ucas", StringComparison.OrdinalIgnoreCase))
                {
                    var target = NewStagedPakPath(safeFileName);
                    Directory.CreateDirectory(StagedLoosePaksDir);
                    using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        output.Write(archive);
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
                    ImportLoosePakFiles(pakFiles);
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
            var folderName = fileId > 0 ? $"nexus-{modId}-{fileId}" : $"nexus-{modId}";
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

    private readonly object _clientSyncGate = new();
    private long _clientSyncGeneration;
    internal long ClientSyncGeneration { get { lock (_clientSyncGate) return _clientSyncGeneration; } }
    internal event Action<IReadOnlyList<ClientSyncNotice>>? LocalClientSyncNotice;
    private string ClientSyncRegistryPath => Path.Combine(_serverRoot, ".palworld-client-sync.json");

    internal static List<ModEntry> SelectLocalClientMods(IEnumerable<ModEntry> mods) =>
        mods.Where(mod => mod.ClientOnly || (mod.Enabled && mod.SyncToLocalClient)).ToList();

    private List<string> LoadClientSyncDirectories() =>
        File.Exists(ClientSyncRegistryPath)
            ? JsonSerializer.Deserialize<List<string>>(LocalClientSyncSession.FileOperation($"read '{ClientSyncRegistryPath}'",
                    () => File.ReadAllText(ClientSyncRegistryPath)))
                ?? throw new InvalidDataException("The client sync location registry is empty.")
            : [];

    private void SaveClientSyncDirectories(List<string> directories)
    {
        if (directories.Count == 0 && !File.Exists(ClientSyncRegistryPath))
            return;
        LocalClientSyncSession.FileOperation($"create directory '{_serverRoot}'", () => Directory.CreateDirectory(_serverRoot));
        var temporary = ClientSyncRegistryPath + ".tmp";
        LocalClientSyncSession.FileOperation($"write '{temporary}'", () => File.WriteAllText(temporary, JsonSerializer.Serialize(directories)));
        LocalClientSyncSession.FileOperation($"move '{temporary}' to '{ClientSyncRegistryPath}'",
            () => File.Move(temporary, ClientSyncRegistryPath, overwrite: true));
    }

    public void CleanupSyncedLocalClients(string configuredDirectory, long? expectedGeneration = null)
    {
        lock (_clientSyncGate)
        {
            if (expectedGeneration is not null && expectedGeneration != _clientSyncGeneration)
                return;
            try
            {
                var directories = LoadClientSyncDirectories();
                if (!string.IsNullOrWhiteSpace(configuredDirectory)
                    && !directories.Contains(configuredDirectory, StringComparer.OrdinalIgnoreCase))
                    directories.Add(configuredDirectory);
                foreach (var directory in directories)
                    SyncToLocalClientPaks([], directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                _logger.Error($"Couldn't read local client sync locations: {ex.Message}", ex);
                LocalClientSyncNotice?.Invoke([new ClientSyncNotice(ex.Message, ClientSyncNoticeReason.Error)]);
            }
        }
    }

    /// <summary>Copy enabled mods without overwriting existing client files.</summary>
    public bool SyncToLocalClientPaks(IReadOnlyList<ModEntry> enabledMods, string configuredDirectory)
    {
        var target = ResolveLocalClientPaksDirectory(configuredDirectory);
        var clientRoot = ResolveLocalClientRoot(configuredDirectory);
        if (target.Length == 0 || clientRoot.Length == 0)
        {
            _logger.Info("Local client mod sync skipped: no local client directory is configured.");
            return false;
        }

        lock (_clientSyncGate)
        {
            if (enabledMods.Count > 0)
                _clientSyncGeneration++;
            try
            {
                target = Path.GetFullPath(target);
                clientRoot = Path.GetFullPath(clientRoot);
                using var clientLock = LocalClientSyncSession.AcquireLock(target);
                var directories = LoadClientSyncDirectories();
                var matchingDirectories = directories.Where(path => string.Equals(
                    Path.GetFullPath(ResolveLocalClientPaksDirectory(path)), target, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matchingDirectories.Length > 0
                    && !File.Exists(Path.Combine(target, ".palworld-launcher-mods.json")))
                    throw new InvalidDataException($"The client sync manifest is missing; no files were removed from {target}.");
                ReportClientSyncNotice(clientRoot, LocalClientSyncSession.Cleanup(clientRoot, target, _serverRoot));
                directories.RemoveAll(path => matchingDirectories.Contains(path, StringComparer.OrdinalIgnoreCase));
                if (enabledMods.Count > 0)
                    directories.Add(target);
                SaveClientSyncDirectories(directories);
                if (enabledMods.Count == 0)
                    return true;

                var session = LocalClientSyncSession.Start(clientRoot, target, _serverRoot);
                CopyClientModFiles(enabledMods, clientRoot, target, session);

                ReportClientSyncNotice(clientRoot, session.Conflicts);
                _logger.Info($"Synced temporary local client mods to {target}.");
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                var operation = enabledMods.Count == 0 ? "cleanup" : "sync";
                _logger.Error($"Local client mod sync or cleanup failed during {operation} for '{target}': {ex.Message}", ex);
                LocalClientSyncNotice?.Invoke([new ClientSyncNotice(ex.Message, ClientSyncNoticeReason.Error)]);
                return false;
            }
        }
    }

    private void CopyClientModFiles(IReadOnlyList<ModEntry> enabledMods, string clientRoot, string target, LocalClientSyncSession session)
    {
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
                    session.Copy(file, Path.Combine(target, Path.GetFileName(file)));
                }
            }

            var looseBaseName = !string.IsNullOrWhiteSpace(mod.BundleId)
                ? mod.FolderName
                : !string.IsNullOrWhiteSpace(mod.PackageName)
                ? mod.PackageName
                : mod.FolderName;
            var stagedPaks = Directory.Exists(StagedLoosePaksDir)
                ? Directory.EnumerateFiles(StagedLoosePaksDir, "*", SearchOption.TopDirectoryOnly)
                    .Where(LoosePakMods.IsPakFamily)
                    .Where(file => LoosePakMods.Scan([Path.GetFileName(file)!])
                        .Any(pak => pak.BaseName.Equals(looseBaseName, StringComparison.OrdinalIgnoreCase)))
                    .ToArray()
                : [];
            var looseDirectory = stagedPaks.Length > 0 ? StagedLoosePaksDir : LoosePaksDir;
            if (Directory.Exists(looseDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(looseDirectory, "*", SearchOption.TopDirectoryOnly))
                {
                    if (!LoosePakMods.IsPakFamily(file))
                        continue;
                    var fileBaseName = LoosePakMods.Scan(new[] { Path.GetFileName(file)! })
                        .FirstOrDefault()?.BaseName;
                    if (!string.Equals(fileBaseName, looseBaseName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var name = Path.GetFileName(file);
                    if (LoosePakMods.IsDisabled(name))
                        name = name[..^LoosePakMods.DisabledSuffix.Length];
                    session.Copy(file, Path.Combine(target, name));
                }
            }

            SyncFrameworkFilesToLocalClient(mod, source, clientRoot, session);
        }


    }

    /// <summary>
    /// Package the given client mods into a zip laid out relative to the Palworld install root
    /// (<c>Pal\Content\Paks\~mods</c>, <c>Pal\Binaries\Win64\ue4ss</c>, ...) so it can be extracted over another install.
    /// </summary>
    public int ExportClientModsZip(IReadOnlyList<ModEntry> mods, string zipPath)
    {
        var staging = Path.Combine(Path.GetTempPath(), "PalworldClientModsExport-" + Guid.NewGuid().ToString("N"));
        try
        {
            var target = ResolveLocalClientPaksDirectory(staging);
            var session = LocalClientSyncSession.Start(staging, target, _serverRoot);
            CopyClientModFiles(mods, staging, target, session);
            File.Delete(Path.Combine(target, ".palworld-launcher-mods.json"));
            foreach (var leftover in Directory.EnumerateFiles(staging, "*.tmp", SearchOption.AllDirectories))
                File.Delete(leftover);
            var count = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Count();
            if (File.Exists(zipPath))
                File.Delete(zipPath);
            System.IO.Compression.ZipFile.CreateFromDirectory(staging, zipPath);
            _logger.Info($"Exported {mods.Count} client mod(s) ({count} file(s)) to '{zipPath}'.");
            return count;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private void ReportClientSyncNotice(string clientRoot, IReadOnlyList<ClientSyncNotice> paths)
    {
        var absolutePaths = paths.Select(notice => notice with { Path = Path.GetFullPath(Path.Combine(clientRoot, notice.Path)) })
            .Where(notice => !Path.GetFileName(notice.Path).Equals("config.lua", StringComparison.OrdinalIgnoreCase)
                || Directory.Exists(notice.Path))
            .ToArray();
        if (absolutePaths.Length == 0)
            return;
        _logger.Info($"Local client files preserved or added: {string.Join(", ", absolutePaths.Select(item => $"{item.Path} ({item.Reason})"))}");
        LocalClientSyncNotice?.Invoke(absolutePaths);
    }

    private string ResolveModSource(ModEntry mod)
    {
        var bundlePackage = GetBundleIdentifiers(mod).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(bundlePackage))
        {
            var bundleContent = ResolvePalSchemaPackage(bundlePackage);
            if (Directory.Exists(bundleContent))
                return bundleContent;
        }
        if (mod.EffectiveLayout.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
        {
            var packageName = !string.IsNullOrWhiteSpace(mod.PackageName) ? mod.PackageName : mod.FolderName;
            if (packageName.Length > 0)
                return ResolvePalSchemaPackage(packageName);
        }

        if (mod.EffectiveLayout.Equals("UE4SSClientOnly", StringComparison.OrdinalIgnoreCase))
        {
            var clientOnlyFolder = !string.IsNullOrWhiteSpace(mod.FolderName) ? mod.FolderName : mod.PackageName;
            return clientOnlyFolder.Length > 0
                ? Path.Combine(ClientOnlyUe4ssModsDir, clientOnlyFolder)
                : "";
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
        LocalClientSyncSession session)
    {
        var root = ResolveLocalClientRoot(configuredDirectory);
        if (root.Length == 0)
            return;
        var win64 = Path.Combine(root, "Pal", "Binaries", "Win64");
        if (mod.EffectiveLayout.Equals("UE4SSClientOnly", StringComparison.OrdinalIgnoreCase))
        {
            if (Directory.Exists(source))
            {
                var modName = Path.GetFileName(source);
                var modTarget = Path.Combine(win64, "ue4ss", "Mods", modName);
                session.WatchDirectory(modTarget);
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                    session.Copy(file, Path.Combine(modTarget, Path.GetRelativePath(source, file)));
                _logger.Info($"Synced client-only UE4SS mod '{modName}' to local client.");
            }
            return;
        }

        var scriptName = "";
        var scriptSource = ResolveUe4ssScriptSource(mod, out scriptName);
        if (scriptSource.Length > 0)
        {
            var scriptTarget = Path.Combine(win64, "ue4ss", "Mods", scriptName);
            session.WatchDirectory(scriptTarget);
            foreach (var file in Directory.EnumerateFiles(scriptSource, "*", SearchOption.AllDirectories))
                session.Copy(file, Path.Combine(scriptTarget, Path.GetRelativePath(scriptSource, file)));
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
            session.WatchDirectory(ue4ssRoot);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("dwmapi.dll", StringComparison.OrdinalIgnoreCase))
                {
                    session.Copy(file, Path.Combine(win64, name));
                    continue;
                }
                if (name.Equals("UE4SS.dll", StringComparison.OrdinalIgnoreCase))
                {
                    session.Copy(file, Path.Combine(ue4ssRoot, name));
                    continue;
                }
                var relative = Path.GetRelativePath(source, file);
                if (relative.StartsWith("Mods" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || relative.StartsWith("ue4ss" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    session.Copy(file, Path.Combine(ue4ssRoot, relative.Replace("ue4ss" + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase)));
                }
            }
            _logger.Info($"Synced UE4SS framework/files for '{mod.ModName}' to local client.");
        }

        var palSchemaDlls = Directory.EnumerateFiles(source, "PalSchema*.dll", SearchOption.AllDirectories).ToList();
        if (palSchemaDlls.Count > 0)
        {
            var palSchemaRoot = Path.Combine(win64, "ue4ss", "Mods", "PalSchema");
            session.WatchDirectory(palSchemaRoot);
            foreach (var dll in palSchemaDlls)
                session.Copy(dll, Path.Combine(palSchemaRoot, Path.GetFileName(dll)));
            var contentRoot = Path.Combine(palSchemaRoot, "Content");
            var jsonFiles = Directory.EnumerateFiles(source, "*.json", SearchOption.AllDirectories).ToList();
            // Older launcher versions flattened nested JSON into Content\<name>.json. Remove those leftovers
            // (only when byte-identical to a nested source file of the same name) before syncing the tree.
            var staleRemoved = 0;
            foreach (var group in jsonFiles
                         .Where(json => Path.GetDirectoryName(Path.GetRelativePath(source, json))!.Length > 0)
                         .GroupBy(json => Path.GetFileName(json), StringComparer.OrdinalIgnoreCase))
            {
                if (jsonFiles.Any(json => Path.GetRelativePath(source, json)
                        .Equals(group.Key, StringComparison.OrdinalIgnoreCase)))
                    continue; // a real top-level file maps to the flat path; leave it to the normal copy
                if (session.RemoveStaleCopy(Path.Combine(contentRoot, group.Key), group))
                    staleRemoved++;
            }
            if (staleRemoved > 0)
                _logger.Info($"Removed {staleRemoved} stale flattened PalSchema JSON file(s) from the local client.");
            foreach (var json in jsonFiles)
            {
                // Preserve the folder layout (raw/, blueprints/, translations/...) relative to the mod source.
                var target = Path.Combine(palSchemaRoot, "Content", Path.GetRelativePath(source, json));
                session.Copy(json, target);
            }
            _logger.Info($"Synced PalSchema framework/files for '{mod.ModName}' to local client.");
        }

        var bundleComponents = GetBundleIdentifiers(mod);
        var schemaPackageNames = bundleComponents.Count > 0
            ? bundleComponents
            : mod.EffectiveLayout.Equals("PalSchema", StringComparison.OrdinalIgnoreCase)
                ? new[] { !string.IsNullOrWhiteSpace(mod.PackageName) ? mod.PackageName : mod.FolderName }
                : Array.Empty<string>();
        foreach (var schemaPackageName in schemaPackageNames
                     .Where(name => !string.IsNullOrWhiteSpace(name))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var schemaSource = ResolvePalSchemaPackage(schemaPackageName);
            if (!Directory.Exists(schemaSource))
                continue;
            var target = Path.Combine(win64, "ue4ss", "Mods", "PalSchema", "mods", schemaPackageName);
            session.WatchDirectory(target);
            foreach (var file in Directory.EnumerateFiles(schemaSource, "*", SearchOption.AllDirectories))
                session.Copy(file, Path.Combine(target, Path.GetRelativePath(schemaSource, file)));
            _logger.Info($"Synced PalSchema content for '{schemaPackageName}' to local client.");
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
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .SelectMany(root => new[] { root, DisabledComponentRoot(root) }))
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

    private static bool LooksLikeZipArchive(byte[] archive)
    {
        if (archive is null || archive.Length < 4)
            return false;
        return archive[0] == 0x50 && archive[1] == 0x4B
            && (archive[2] == 0x03 || archive[2] == 0x05 || archive[2] == 0x07)
            && (archive[3] == 0x04 || archive[3] == 0x06 || archive[3] == 0x08);
    }

    private static bool LooksLikeRarArchive(byte[] archive) =>
        archive.AsSpan().StartsWith("Rar!\u001a\u0007\u0000"u8)
        || archive.AsSpan().StartsWith("Rar!\u001a\u0007\u0001\u0000"u8);

    private static bool LooksLikeSevenZipArchive(byte[] archive) =>
        archive is { Length: >= 6 }
        && archive[0] == 0x37
        && archive[1] == 0x7A
        && archive[2] == 0xBC
        && archive[3] == 0xAF
        && archive[4] == 0x27
        && archive[5] == 0x1C;

    private static void ExtractRar(Stream input, string staging, bool overwrite)
    {
        try
        {
            using var reader = RarReader.OpenReader(input);
            ExtractReaderEntries(reader, staging, overwrite, "RAR");
        }
        catch (Exception ex) when (ex is SharpCompressException or NotSupportedException or ArgumentException)
        {
            throw new InvalidDataException("The RAR archive could not be extracted.", ex);
        }
    }

    private static void ExtractSevenZip(Stream input, string staging, bool overwrite)
    {
        try
        {
            using var archive = ArchiveFactory.OpenArchive(input, new ReaderOptions());
            var stagingRoot = Path.GetFullPath(staging).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var entry in archive.Entries)
            {
                ExtractArchiveEntry(entry, stagingRoot, overwrite, "7z", output =>
                {
                    using var entryStream = entry.OpenEntryStream();
                    entryStream.CopyTo(output);
                });
            }
        }
        catch (Exception ex) when (ex is SharpCompressException or NotSupportedException or ArgumentException)
        {
            if (ex.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Encrypted or password-protected 7z archives are not supported.", ex);
            throw new InvalidDataException("The 7z archive could not be extracted.", ex);
        }
    }

    private static void ExtractReaderEntries(IReader reader, string staging, bool overwrite, string archiveName)
    {
        var stagingRoot = Path.GetFullPath(staging).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        while (reader.MoveToNextEntry())
            ExtractArchiveEntry(reader.Entry, stagingRoot, overwrite, archiveName, reader.WriteEntryTo);
    }

    private static void ExtractArchiveEntry(
        IEntry entry,
        string stagingRoot,
        bool overwrite,
        string archiveName,
        Action<Stream> writeEntry)
    {
        if (entry.IsEncrypted)
            throw new InvalidDataException(archiveName == "RAR"
                ? "Password-protected RAR archives are not supported."
                : "Encrypted or password-protected 7z archives are not supported.");
        if (entry.IsSplitAfter)
            throw new InvalidDataException(archiveName == "RAR"
                ? "Multi-part RAR archives are not supported."
                : "Multi-part 7z archives are not supported.");
        if (!string.IsNullOrEmpty(entry.LinkTarget))
            throw new InvalidDataException(archiveName == "RAR"
                ? "Links in RAR archives are not supported."
                : "Links in 7z archives are not supported.");
        var name = entry.Key?.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || name.Contains(':'))
            throw new InvalidDataException($"The {archiveName} archive contains an unsafe path.");
        var destination = Path.GetFullPath(Path.Combine(stagingRoot, name));
        if (!destination.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The {archiveName} archive contains an unsafe path.");
        if (entry.IsDirectory)
        {
            Directory.CreateDirectory(destination);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var output = new FileStream(destination, overwrite ? FileMode.Create : FileMode.CreateNew);
        writeEntry(output);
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

    internal sealed record ModDirectory(string Label, string Path);

    /// <summary>Existing on-disk directories holding this mod's files. Bundles return one entry per component.</summary>
    internal IReadOnlyList<ModDirectory> GetModDirectories(ModEntry mod)
    {
        var result = new List<ModDirectory>();
        void Add(string label, string? dir)
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)
                && !result.Any(item => item.Path.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                result.Add(new ModDirectory(label, dir));
        }
        string? PakDirectory(string baseName) =>
            new[] { StagedLoosePaksDir, LoosePaksDir }.Where(Directory.Exists).FirstOrDefault(dir =>
                LoosePakMods.Scan(Directory.EnumerateFiles(dir).Select(System.IO.Path.GetFileName)!)
                    .Any(pak => pak.BaseName.Equals(baseName, StringComparison.OrdinalIgnoreCase)));
        IEnumerable<string> ScriptDirectories(string name) =>
            new[] { Ue4ssModsDir, CustomUe4ssModsDir, ClientOnlyUe4ssModsDir }
                .Where(root => !string.IsNullOrWhiteSpace(root))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(root => new[] { root, DisabledComponentRoot(root) })
                .Select(root => System.IO.Path.Combine(root, name));

        var identifiers = GetBundleIdentifiers(mod)
            .Where(name => !string.IsNullOrWhiteSpace(name) && System.IO.Path.GetFileName(name) == name)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (identifiers.Length > 0)
        {
            foreach (var id in identifiers)
            {
                Add($"Pak: {id}", PakDirectory(id));
                foreach (var dir in ScriptDirectories(id))
                    Add($"UE4SS: {id}", dir);
                Add($"PalSchema: {id}", ResolvePalSchemaPackage(id));
            }
            return result;
        }

        Add(mod.EffectiveLayout, ResolveModSource(mod));
        foreach (var name in new[] { mod.PackageName, mod.FolderName }
                     .Where(name => !string.IsNullOrWhiteSpace(name) && System.IO.Path.GetFileName(name) == name)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (mod.EffectiveLayout.Equals("LoosePak", StringComparison.OrdinalIgnoreCase)
                || mod.WorkshopId.Length == 0)
                Add("Pak", PakDirectory(name));
            if (mod.EffectiveLayout.StartsWith("UE4SS", StringComparison.OrdinalIgnoreCase)
                || mod.Source.Equals("Nexus", StringComparison.OrdinalIgnoreCase))
                foreach (var dir in ScriptDirectories(name))
                    Add("UE4SS", dir);
        }
        return result;
    }

    internal void OpenModDirectory(string dir) => OpenFolder(dir, create: false);

    /// <summary>Open the loose-paks folder (creating it first), for raw .pak mods that aren't Workshop-packaged.</summary>
    public void OpenLoosePaksFolder() => OpenFolder(StagedLoosePaksDir);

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
        List<ModBundle>? bundles = null;
        if (!string.IsNullOrWhiteSpace(entry.BundleId) && File.Exists(ModBundlesPath))
        {
            try
            {
                bundles = JsonSerializer.Deserialize<List<ModBundle>>(File.ReadAllText(ModBundlesPath))
                    ?? throw new InvalidDataException("Mod bundle metadata is empty.");
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Mod bundle metadata could not be read.", ex);
            }
        }

        var bundle = bundles?.FirstOrDefault(item =>
            item.Id.Equals(entry.BundleId, StringComparison.OrdinalIgnoreCase));
        if (!RemoveModEntrySource(entry, bundle?.Identifiers))
            return false;

        if (bundle is not null)
        {
            bundles!.Remove(bundle);
            File.WriteAllText(ModBundlesPath, JsonSerializer.Serialize(bundles));
        }
        return true;
    }

    private bool RemoveModEntrySource(ModEntry entry, IReadOnlyList<string>? bundleComponents)
    {
        var pakNames = (bundleComponents ?? new[] { entry.FolderName, entry.PackageName })
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var removedStagedPaks = string.IsNullOrWhiteSpace(entry.WorkshopId)
            && !entry.EffectiveLayout.Equals("UE4SSClientOnly", StringComparison.OrdinalIgnoreCase)
            && new ManagedLoosePakStore(_serverRoot, LoosePaksDir).RemoveSources(pakNames);
        if (bundleComponents is { Count: > 0 })
        {
            var roots = new List<string> { Ue4ssModsDir, CustomUe4ssModsDir };
            roots.AddRange(PalSchemaPackageRoots);
            roots.AddRange(roots.Select(DisabledComponentRoot).ToArray());
            foreach (var bundleComponent in bundleComponents
                         .Where(component => !string.IsNullOrWhiteSpace(component))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var path = Path.Combine(root, bundleComponent);
                    if (!Directory.Exists(path))
                        continue;
                    if (!MoveToRecycleBin(path))
                        return false;
                }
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
                }
            }
            return true;
        }

        if (entry.EffectiveLayout.Equals("UE4SSClientOnly", StringComparison.OrdinalIgnoreCase))
        {
            var modName = !string.IsNullOrWhiteSpace(entry.FolderName) ? entry.FolderName : entry.PackageName;
            if (string.IsNullOrWhiteSpace(modName))
                return false;
            var source = Path.Combine(ClientOnlyUe4ssModsDir, modName);
            return !Directory.Exists(source) || MoveToRecycleBin(source);
        }

        if (entry.EffectiveLayout.Equals("UE4SS", StringComparison.OrdinalIgnoreCase))
        {
            var modName = entry.PackageName.Length > 0 ? entry.PackageName : entry.FolderName;
            if (string.IsNullOrWhiteSpace(modName))
                return false;
            foreach (var scriptRoot in new[] { Ue4ssModsDir, CustomUe4ssModsDir }
                         .SelectMany(root => new[] { root, DisabledComponentRoot(root) }))
            {
                var scriptDir = Path.Combine(scriptRoot, modName);
                if (Directory.Exists(scriptDir) && !MoveToRecycleBin(scriptDir))
                    return false;
            }
            return true;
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
            foreach (var root in PalSchemaPackageRoots.SelectMany(root => new[] { root, DisabledComponentRoot(root) }))
            {
                var packageDir = Path.Combine(root, packageName);
                if (Directory.Exists(packageDir) && !MoveToRecycleBin(packageDir))
                    return false;
            }
            return true;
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

        if (removedStagedPaks)
            return true;

        var dir = Path.Combine(WorkshopDir, folder);
        if (!Directory.Exists(dir) && !string.IsNullOrWhiteSpace(_customModsDirectory))
            dir = Path.Combine(_customModsDirectory, folder);
        return !Directory.Exists(dir) || MoveToRecycleBin(dir);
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

    /// <summary>Group staged loose Paks and any legacy files in the server's <c>~mods</c> folder.</summary>
    public IReadOnlyList<LoosePakMods.LoosePakMod> ScanLoosePaks()
    {
        var server = Directory.Exists(LoosePaksDir)
            ? LoosePakMods.Scan(Directory.EnumerateFiles(LoosePaksDir).Select(Path.GetFileName)!)
            : Array.Empty<LoosePakMods.LoosePakMod>();
        if (!Directory.Exists(StagedLoosePaksDir))
            return server;
        var staged = LoosePakMods.Scan(Directory.EnumerateFiles(StagedLoosePaksDir).Select(Path.GetFileName)!);
        return staged.Select(pak => pak with
            {
                Enabled = server.Any(item => item.BaseName.Equals(pak.BaseName, StringComparison.OrdinalIgnoreCase)
                    && item.Enabled),
            })
            .Concat(server.Where(pak => !staged.Any(item =>
                item.BaseName.Equals(pak.BaseName, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(pak => pak.BaseName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Rename a legacy loose Pak family in the server folder. Managed mods use reconciliation instead.</summary>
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

/// <summary>
/// A PalSchema update would overwrite installed JSON files that differ from the download. The caller can ask the
/// user and retry with <c>replacePalSchemaConfig: true</c>.
/// </summary>
public sealed class PalSchemaConfigChangedException(IReadOnlyList<string> changedFiles)
    : IOException("The update changes PalSchema configuration files; update it manually to preserve your settings.")
{
    public IReadOnlyList<string> ChangedFiles { get; } = changedFiles;
}