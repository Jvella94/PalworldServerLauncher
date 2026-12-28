using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace PalServerLauncher.Rest;

public sealed record GitHubModFile(string Name, Uri Url);
public sealed record GitHubModRelease(string Version, IReadOnlyList<GitHubModFile> Files);

public sealed class GitHubModClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public GitHubModClient(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _ownsHttp = http is null;
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("PalworldServerLauncher");
    }

    public async Task<GitHubModRelease> GetLatestReleaseAsync(Uri repository, CancellationToken ct = default)
        => await GetLatestReleaseAsync(repository, null, null, ct).ConfigureAwait(false);

    /// <summary>
    /// Returns the newest release for a repository. When <paramref name="tagPrefix"/> is set, the newest published
    /// (non-draft, non-prerelease) release whose tag starts with the prefix is used, so one repository can host
    /// several mods. When <paramref name="assetFilter"/> is set, only assets matching the wildcard pattern
    /// (<c>*</c> and <c>?</c>, case-insensitive; separate several patterns with <c>;</c>) are returned.
    /// </summary>
    public async Task<GitHubModRelease> GetLatestReleaseAsync(Uri repository, string? tagPrefix, string? assetFilter,
        CancellationToken ct = default)
    {
        var segments = repository.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (!repository.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || segments.Length < 2)
            throw new ArgumentException("Expected a GitHub repository URL.", nameof(repository));

        tagPrefix = tagPrefix?.Trim();
        var filtered = !string.IsNullOrEmpty(tagPrefix);
        var endpoint = $"https://api.github.com/repos/{segments[0]}/{segments[1]}/releases"
            + (filtered ? "?per_page=100" : "/latest");
        using var response = await _http.GetAsync(endpoint, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var root = doc.RootElement;
        if (filtered)
        {
            if (root.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("GitHub returned an invalid release list.");
            root = FindNewestWithPrefix(root, tagPrefix!)
                ?? throw new InvalidDataException($"No published GitHub release has a tag starting with '{tagPrefix}'.");
        }
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("GitHub returned an invalid release response.");
        var version = tag.GetString();
        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidDataException("GitHub returned a release without a tag.");
        var patterns = ParseAssetFilter(assetFilter);
        var files = new List<GitHubModFile>();
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object
                || !asset.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String
                || !asset.TryGetProperty("browser_download_url", out var urlElement) || urlElement.ValueKind != JsonValueKind.String)
                continue;
            var name = nameElement.GetString();
            var url = urlElement.GetString();
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name
                || !IsSupportedFile(name)
                || (patterns.Count > 0 && !patterns.Any(pattern => MatchesWildcard(name, pattern)))
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
                continue;
            files.Add(new GitHubModFile(name, uri));
        }
        return new GitHubModRelease(version, files);
    }

    private static JsonElement? FindNewestWithPrefix(JsonElement releases, string prefix)
    {
        JsonElement? best = null;
        var bestDate = DateTimeOffset.MinValue;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object
                || IsTrue(release, "draft") || IsTrue(release, "prerelease")
                || !release.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String
                || tag.GetString()?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) != true)
                continue;
            var date = DateTimeOffset.MinValue;
            if (release.TryGetProperty("published_at", out var published) && published.ValueKind == JsonValueKind.String)
                DateTimeOffset.TryParse(published.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out date);
            // GitHub lists newest first; keep the first match unless a later entry is clearly newer.
            if (best is null || date > bestDate)
            {
                best = release;
                bestDate = date;
            }
        }
        return best;
    }

    private static bool IsTrue(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    internal static IReadOnlyList<string> ParseAssetFilter(string? filter)
        => string.IsNullOrWhiteSpace(filter)
            ? []
            : filter.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static bool MatchesWildcard(string name, string pattern)
    {
        var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(name, regex,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    internal static bool IsSupportedFile(string name)
    {
        var extension = Path.GetExtension(name);
        return extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".rar", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".pak", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".utoc", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".ucas", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }
}
