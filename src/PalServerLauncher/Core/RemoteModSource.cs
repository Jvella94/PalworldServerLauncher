using PalServerLauncher.Config;
using PalServerLauncher.Rest;

namespace PalServerLauncher.Core;

public enum RemoteModSourceKind
{
    Nexus,
    Steam,
    GitHub,
    Direct,
}

public sealed record RemoteModSource(RemoteModSourceKind Kind, Uri Url)
{
    public static string GetUrl(ModEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.RemoteSourceUrl))
            return entry.RemoteSourceUrl;
        if (entry.Source.Equals("Nexus", StringComparison.OrdinalIgnoreCase)
            && NexusModsClient.TryParseModId(entry.ExternalId, out var modId))
            return $"https://www.nexusmods.com/palworld/mods/{modId}";
        if (string.IsNullOrWhiteSpace(entry.WorkshopId)
            && entry.FolderName.StartsWith("nexus-", StringComparison.OrdinalIgnoreCase)
            && NexusModsClient.TryParseModId(entry.FolderName["nexus-".Length..], out modId))
            return $"https://www.nexusmods.com/palworld/mods/{modId}";
        return string.IsNullOrWhiteSpace(entry.WorkshopId)
            ? ""
            : $"https://steamcommunity.com/sharedfiles/filedetails/?id={entry.WorkshopId}";
    }

    public static bool UsesWorkshopSync(ModEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.WorkshopId))
            return false;
        if (string.IsNullOrWhiteSpace(entry.RemoteSourceUrl))
            return true;
        return TryParse(entry.RemoteSourceUrl, out var source)
            && source.Kind == RemoteModSourceKind.Steam
            && GetWorkshopId(source.Url) == entry.WorkshopId;
    }

    public static string? GetWorkshopId(Uri uri)
    {
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && pair[0].Equals("id", StringComparison.OrdinalIgnoreCase)
                && ulong.TryParse(pair[1], out var id) && id > 0)
                return id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return null;
    }

    public static bool TryParse(string? value, out RemoteModSource source)
    {
        source = null!;
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
            return false;

        var host = uri.IdnHost;
        if (host.Equals("nexusmods.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".nexusmods.com", StringComparison.OrdinalIgnoreCase))
        {
            if (!uri.AbsolutePath.StartsWith("/palworld/mods/", StringComparison.OrdinalIgnoreCase)
                || !NexusModsClient.TryParseModId(uri.AbsoluteUri, out _))
                return false;
            source = new(RemoteModSourceKind.Nexus, uri);
            return true;
        }

        if (host.Equals("steamcommunity.com", StringComparison.OrdinalIgnoreCase))
        {
            if (!uri.AbsolutePath.TrimEnd('/').Equals("/sharedfiles/filedetails", StringComparison.OrdinalIgnoreCase)
                || GetWorkshopId(uri) is null)
                return false;
            source = new(RemoteModSourceKind.Steam, uri);
            return true;
        }

        if (host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                return false;
            source = new(RemoteModSourceKind.GitHub, uri);
            return true;
        }

        source = new(RemoteModSourceKind.Direct, uri);
        return true;
    }
}
