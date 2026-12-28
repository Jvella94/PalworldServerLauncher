namespace PalServerLauncher.Config;

/// <summary>
/// One managed mod. Either a Steam Workshop item (<see cref="WorkshopId"/> set, downloaded by the launcher)
/// or a local/dropped-in mod (<see cref="WorkshopId"/> empty, the user placed it in Mods/Workshop themselves).
/// Persisted in launcher.json so the list, notes, and resolved package names survive across sessions.
/// </summary>
public sealed class ModEntry
{
    private static readonly string[] DefaultUe4ssModNames =
    {
        "shared",
        "ActorDumperMod",
        "CheatManagerEnablerMod",
        "ConsoleCommandsMod",
        "ConsoleEnablerMod",
        "SplitScreenMod",
        "LineTraceMod",
        "BPML_GenericFunctions",
        "BPModLoaderMod",
        "jsbLuaProfilerMod",
        "Keybinds",
    };

    /// <summary>True for framework-owned folders shipped with UE4SS, not third-party script mods.</summary>
    public static bool IsDefaultUe4ssModName(string? modName)
    {
        if (string.IsNullOrWhiteSpace(modName))
            return true;
        return DefaultUe4ssModNames.Any(name =>
            name.Equals(modName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The Steam Workshop id (digits), or empty for a local/dropped-in mod.</summary>
    public string WorkshopId { get; set; } = "";

    /// <summary>Whether this mod is enabled (written to PalModSettings.ini's ActiveModList on the next start).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Display name supplied by the source or discovered from disk.</summary>
    public string ModName { get; set; } = "";

    /// <summary>Optional free-text note (what the mod is, why). Not required.</summary>
    public string Note { get; set; } = "";

    /// <summary>The mod's PackageName from its Info.json, resolved after download/scan. This is the value
    /// PalModSettings.ini's ActiveModList needs (NOT the folder name or the Workshop id).</summary>
    public string PackageName { get; set; } = "";

    /// <summary>The mod's folder name under Mods\Workshop. For a downloaded mod this is the WorkshopId; for a
    /// dropped-in (local) mod it's the folder the Scan found. Lets Remove delete the right folder.</summary>
    public string FolderName { get; set; } = "";

    /// <summary>Steam's last-updated timestamp for the Workshop item, for an "update available" hint.</summary>
    public long TimeUpdated { get; set; }

    /// <summary>UTC Unix timestamp recorded when this mod was last installed, updated, or imported.</summary>
    public long TimeInstalled { get; set; }

    /// <summary>Nexus primary file ID last installed for an Nexus-sourced mod.</summary>
    public long NexusFileId { get; set; }
    public string NexusVersion { get; set; } = "";
    public long NexusUploadTimestamp { get; set; }
    public long NexusUpdateCheckedModId { get; set; }
    public long NexusUpdateCheckedAt { get; set; }
    public long NexusUpdateCheckedFileId { get; set; }
    public string NexusUpdateCheckedVersion { get; set; } = "";

    /// <summary>Optional identifier linking one logical mod across loose-Pak, UE4SS, or PalSchema layouts.</summary>
    public string BundleId { get; set; } = "";

    /// <summary>Zero-based load/activation order. Lower values load first.</summary>
    public int LoadOrder { get; set; }

    /// <summary>Package names this mod requires to be enabled.</summary>
    public List<string> Dependencies { get; set; } = new();

    /// <summary>Legacy marker: restore the original Workshop Info.json before activating this mod.</summary>
    public bool ForceServerInstall { get; set; }

    /// <summary>Where this mod came from: Steam, Nexus, PalSchema, or local.</summary>
    public string Source { get; set; } = "Steam";

    /// <summary>On-disk layout when the download source is different from the layout.</summary>
    public string InstallLayout { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public string EffectiveLayout => string.IsNullOrWhiteSpace(InstallLayout) ? Source : InstallLayout;

    internal void NormalizeLegacyNexusSource()
    {
        if (long.TryParse(ExternalId, out var id) && id > 0
            && (string.Equals(Source, "UE4SS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Source, "PalSchema", StringComparison.OrdinalIgnoreCase)))
        {
            InstallLayout = Source;
            Source = "Nexus";
        }
    }

    /// <summary>Source-specific external identifier, such mod id or Nexus file id.</summary>
    public string ExternalId { get; set; } = "";

    /// <summary>Optional remote source linked to this installed mod.</summary>
    public string RemoteSourceUrl { get; set; } = "";
    /// <summary>GitHub only: pick the newest release whose tag starts with this prefix (multi-mod repositories).</summary>
    public string RemoteTagPrefix { get; set; } = "";
    /// <summary>GitHub only: optional wildcard filter for release asset names, separated by semicolons.</summary>
    public string RemoteAssetFilter { get; set; } = "";
    public string RemoteVersion { get; set; } = "";
    public string RemoteFileName { get; set; } = "";
    public long RemoteUpdated { get; set; }

    /// <summary>Include this mod when synchronizing selected mods to a local Palworld client.</summary>
    public bool SyncToLocalClient { get; set; } = false;

    /// <summary>Synchronize this mod to a local client without activating it on the dedicated server.</summary>
    public bool ClientOnly { get; set; } = false;

    /// <summary>A field-for-field copy, so the Mods dialog can edit a working copy and discard it on Cancel.</summary>
    public ModEntry Clone() => new()
    {
        WorkshopId = WorkshopId,
        Enabled = Enabled,
        ModName = ModName,
        Note = Note,
        PackageName = PackageName,
        FolderName = FolderName,
        TimeUpdated = TimeUpdated,
        TimeInstalled = TimeInstalled,
        NexusFileId = NexusFileId,
        NexusVersion = NexusVersion,
        NexusUploadTimestamp = NexusUploadTimestamp,
        NexusUpdateCheckedModId = NexusUpdateCheckedModId,
        NexusUpdateCheckedAt = NexusUpdateCheckedAt,
        NexusUpdateCheckedFileId = NexusUpdateCheckedFileId,
        NexusUpdateCheckedVersion = NexusUpdateCheckedVersion,
        BundleId = BundleId,
        LoadOrder = LoadOrder,
        Dependencies = new List<string>(Dependencies),
        ForceServerInstall = ForceServerInstall,
        Source = Source,
        InstallLayout = InstallLayout,
        ExternalId = ExternalId,
        RemoteSourceUrl = RemoteSourceUrl,
        RemoteTagPrefix = RemoteTagPrefix,
        RemoteAssetFilter = RemoteAssetFilter,
        RemoteVersion = RemoteVersion,
        RemoteFileName = RemoteFileName,
        RemoteUpdated = RemoteUpdated,
        SyncToLocalClient = SyncToLocalClient,
        ClientOnly = ClientOnly,
    };
}
