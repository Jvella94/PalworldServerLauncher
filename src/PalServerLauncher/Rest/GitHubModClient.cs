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
    {
        var segments = repository.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (!repository.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || segments.Length < 2)
            throw new ArgumentException("Expected a GitHub repository URL.", nameof(repository));

        using var response = await _http.GetAsync(
            $"https://api.github.com/repos/{segments[0]}/{segments[1]}/releases/latest", ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("GitHub returned an invalid release response.");
        var version = tag.GetString();
        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidDataException("GitHub returned a release without a tag.");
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
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
                continue;
            files.Add(new GitHubModFile(name, uri));
        }
        return new GitHubModRelease(version, files);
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
