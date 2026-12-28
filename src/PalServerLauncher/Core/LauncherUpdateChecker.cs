using System.Net.Http;
using System.Text.Json;

namespace PalServerLauncher.Core;

/// <summary>A newer launcher release published on GitHub.</summary>
public sealed record LauncherRelease(string Version, Uri Page, Uri? Download);

/// <summary>Checks the launcher's GitHub repo for a newer published (non-draft, non-prerelease) release.</summary>
public sealed class LauncherUpdateChecker
{
    public const string Repository = "Jvella94/PalworldServerLauncher";
    private readonly HttpClient _http;

    public LauncherUpdateChecker(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("PalworldServerLauncher");
    }

    /// <summary>Returns the latest release if it is newer than <paramref name="currentVersion"/>, else null.</summary>
    public async Task<LauncherRelease?> CheckAsync(string currentVersion, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null; // 404 = no published release yet
        return Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), currentVersion);
    }

    internal static LauncherRelease? Parse(string json, string currentVersion)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("html_url", out var url) || url.ValueKind != JsonValueKind.String
            || !Uri.TryCreate(url.GetString(), UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps)
            return null;
        var latest = tag.GetString()!;
        return IsNewer(latest, currentVersion) ? new LauncherRelease(Normalize(latest), page, FindZip(root)) : null;
    }

    /// <summary>True when <paramref name="latest"/> (e.g. "v1.6.0") is a higher semantic version than current.</summary>
    internal static bool IsNewer(string latest, string current) =>
        TryParse(latest, out var l) && TryParse(current, out var c) && l > c;

    // The release workflow uploads PalworldServerLauncher-vX.Y.Z.zip containing the single-file exe.
    private static Uri? FindZip(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (a.ValueKind == JsonValueKind.Object
                && a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                && n.GetString() is { } name
                && name.StartsWith("PalworldServerLauncher", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && a.TryGetProperty("browser_download_url", out var u) && u.ValueKind == JsonValueKind.String
                && Uri.TryCreate(u.GetString(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                return uri;
        }
        return null;
    }

    private static string Normalize(string v) => v.Trim().TrimStart('v', 'V');

    private static bool TryParse(string v, out Version version)
    {
        var s = Normalize(v);
        var cut = s.IndexOfAny(['-', '+']);
        if (cut >= 0) s = s[..cut];
        if (!s.Contains('.')) s += ".0";
        return Version.TryParse(s, out version!);
    }
}
