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

    /// <summary>
    /// The tag prefix to use for a GitHub source: the saved prefix, or one inferred from a
    /// <c>/releases/tag/&lt;tag&gt;</c> URL when none is saved.
    /// </summary>
    public static string GetGitHubTagPrefix(ModEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.RemoteTagPrefix))
            return entry.RemoteTagPrefix.Trim();
        return TryParse(GetUrl(entry), out var source) && source.Kind == RemoteModSourceKind.GitHub
            ? InferGitHubTagPrefix(source.Url)
            : "";
    }

    /// <summary>
    /// Infers a multi-mod tag prefix from a GitHub release-tag URL, for example
    /// <c>.../releases/tag/FasterMountsPS-v1.0.0</c> gives <c>FasterMountsPS-</c>. Returns an empty string when
    /// the URL has no tag or the tag is only a version such as <c>v2.0</c>.
    /// </summary>
    public static string InferGitHubTagPrefix(Uri url)
    {
        var parts = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5 || !parts[2].Equals("releases", StringComparison.OrdinalIgnoreCase)
            || !parts[3].Equals("tag", StringComparison.OrdinalIgnoreCase))
            return "";
        var tag = Uri.UnescapeDataString(string.Join('/', parts.Skip(4)));
        var match = System.Text.RegularExpressions.Regex.Match(tag, @"^(?<prefix>.+?[-_. ])[vV]?\d+(\.\d+)*\S*$");
        if (!match.Success)
            return "";
        var prefix = match.Groups["prefix"].Value;
        return prefix.Any(char.IsLetter) && !System.Text.RegularExpressions.Regex.IsMatch(prefix, @"^[vV]?\d") ? prefix : "";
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
