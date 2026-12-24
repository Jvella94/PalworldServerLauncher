using System.Net.Http.Headers;
using System.Net.Http;
using System.IO;
using System.Text.Json;

namespace PalServerLauncher.Rest;

public sealed record NexusModDetails(long ModId, string Name, string Summary, string PictureUrl);
public sealed record NexusModUpdate(long ModId, long LatestFileUpdate);
public sealed record NexusModFile(long FileId, string Name, string Version, bool IsPrimary, long UploadedTimestamp, IReadOnlyList<string> CategoryNames, string FileName = "");
public sealed record NexusModDownload(NexusModFile File, string FileName, byte[] Archive);

public sealed class NexusModsClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly HttpClient _downloadHttp;
    private readonly bool _ownsDownloadHttp;
    private readonly string _apiKey;
    public string LastError { get; private set; } = "";

    /// <summary>
    /// Extract a Palworld Nexus mod id from a bare numeric id or a Nexus Mods mod-page URL.
    /// </summary>
    public static bool TryParseModId(string? input, out long modId)
    {
        modId = 0;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var text = input.Trim();
        if (long.TryParse(text, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out modId)
            && modId > 0)
            return true;

        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            return false;
        var host = uri.IdnHost;
        if (!host.Equals("nexusmods.com", StringComparison.OrdinalIgnoreCase)
            && !host.EndsWith(".nexusmods.com", StringComparison.OrdinalIgnoreCase))
            return false;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < segments.Length; i++)
        {
            if (!segments[i].Equals("mods", StringComparison.OrdinalIgnoreCase))
                continue;
            if (long.TryParse(Uri.UnescapeDataString(segments[i + 1]),
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out modId)
                && modId > 0)
                return true;
        }
        modId = 0;
        return false;
    }

    public static NexusModFile? SelectInstallFile(IReadOnlyList<NexusModFile> files)
    {
        if (files.Count == 0)
            return null;
        var zipFiles = files.Where(file =>
            Path.GetExtension(file.Name).Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || file.Name.Contains(".zip", StringComparison.OrdinalIgnoreCase)
            || file.Name.Contains(".7z", StringComparison.OrdinalIgnoreCase));
        return zipFiles.FirstOrDefault(file => file.IsPrimary)
            ?? zipFiles.FirstOrDefault()
            ?? files.FirstOrDefault(file => file.IsPrimary)
            ?? files.FirstOrDefault();
    }

    public static bool IsUpdateAvailable(long installedFileId, long latestFileId) =>
        installedFileId > 0 && latestFileId > 0 && installedFileId != latestFileId;

    public static bool ShouldFetchModFiles(
        long modId, long checkedModId, long checkedAt, long? latestFileUpdate, DateTimeOffset now)
    {
        if (modId <= 0 || checkedModId != modId || checkedAt <= 0 || checkedAt > now.ToUnixTimeSeconds())
            return true;

        if (checkedAt <= now.AddDays(-28).ToUnixTimeSeconds())
            return true;

        return latestFileUpdate > checkedAt;
    }

    public static IReadOnlyList<NexusModFile> SelectActiveFiles(IReadOnlyList<NexusModFile> files) =>
        files.Where(file => !file.CategoryNames.Any(category =>
            category.Equals("OLD_VERSION", StringComparison.OrdinalIgnoreCase)
            || category.Equals("ARCHIVED", StringComparison.OrdinalIgnoreCase)
            || category.Equals("DELETED", StringComparison.OrdinalIgnoreCase))).ToArray();

    public static IReadOnlyList<NexusModFile> SelectUntrackedFiles(
        IReadOnlyList<NexusModFile> files, IEnumerable<long> installedFileIds)
    {
        var installed = installedFileIds.ToHashSet();
        return SelectActiveFiles(files).Where(file => !installed.Contains(file.FileId)).ToArray();
    }

    public static IReadOnlyList<NexusModFile> SelectReleaseFiles(IReadOnlyList<NexusModFile> files)
    {
        var active = SelectActiveFiles(files);
        var primary = active.FirstOrDefault(file => file.IsPrimary) ?? SelectInstallFile(active);
        if (primary is null)
            return Array.Empty<NexusModFile>();
        if (string.IsNullOrWhiteSpace(primary.Version))
            return [primary];
        return active.Where(file => file.Version.Equals(primary.Version, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(file => file.FileId == primary.FileId).ThenByDescending(file => file.UploadedTimestamp)
            .ToArray();
    }

    public static bool IsReleaseUpdateAvailable(long installedFileId, string installedVersion, IReadOnlyList<NexusModFile> files)
    {
        if (installedFileId <= 0)
            return false;
        var activeMainFiles = SelectActiveFiles(files).Where(file =>
            file.CategoryNames.Any(category => category.Equals("MAIN", StringComparison.OrdinalIgnoreCase))).ToArray();
        if (activeMainFiles.Length > 1 && activeMainFiles.Any(file => file.FileId == installedFileId))
            return false;
        var release = SelectReleaseFiles(files);
        if (release.Count == 0 || release.Any(file => file.FileId == installedFileId))
            return false;
        return string.IsNullOrWhiteSpace(installedVersion)
            || string.IsNullOrWhiteSpace(release[0].Version)
            || !installedVersion.Equals(release[0].Version, StringComparison.OrdinalIgnoreCase);
    }

    public NexusModsClient(string apiKey, HttpClient? http = null, HttpClient? downloadHttp = null)
    {
        _apiKey = apiKey?.Trim() ?? "";
        _http = http ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(5) };
        _ownsHttp = http is null;
        _downloadHttp = downloadHttp ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _ownsDownloadHttp = downloadHttp is null;
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("PalworldServerLauncher");
        _http.DefaultRequestHeaders.Accept.Clear();
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private async Task<HttpResponseMessage> GetApiAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(_apiKey))
            request.Headers.Add("apikey", _apiKey);
        return await _http.SendAsync(request, ct).ConfigureAwait(false);
    }

    public async Task<bool> ValidateApiKeyAsync(CancellationToken ct = default)
    {
        LastError = "";
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            LastError = "No Nexus API key was provided.";
            return false;
        }
        if (_apiKey.Any(char.IsControl))
        {
            LastError = "The Nexus API key contains invalid control characters.";
            return false;
        }

        using var response = await GetApiAsync("https://api.nexusmods.com/v1/users/validate.json", ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return true;
        LastError = $"Nexus validation returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";
        return false;
    }

    public async Task<NexusModDetails?> GetModAsync(long modId, CancellationToken ct = default)
    {
        using var response = await GetApiAsync(
            $"https://api.nexusmods.com/v1/games/palworld/mods/{modId}.json", ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var root = doc.RootElement;
        return new NexusModDetails(
            modId,
            root.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
            root.TryGetProperty("summary", out var summary) ? summary.GetString() ?? "" : "",
            root.TryGetProperty("picture_url", out var picture) ? picture.GetString() ?? "" : "");
    }

    public async Task<IReadOnlyList<NexusModUpdate>> GetRecentlyUpdatedModsAsync(CancellationToken ct = default)
    {
        using var response = await GetApiAsync(
            "https://api.nexusmods.com/v1/games/palworld/mods/updated.json?period=1m", ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("Nexus updated mods response must be a JSON array.");

        var result = new List<NexusModUpdate>();
        foreach (var mod in doc.RootElement.EnumerateArray())
        {
            if (mod.ValueKind != JsonValueKind.Object
                || !mod.TryGetProperty("mod_id", out var id)
                || id.ValueKind != JsonValueKind.Number
                || !id.TryGetInt64(out var modId)
                || modId <= 0
                || !mod.TryGetProperty("latest_file_update", out var update)
                || update.ValueKind != JsonValueKind.Number
                || !update.TryGetInt64(out var latestFileUpdate)
                || latestFileUpdate < 0)
                throw new JsonException("Nexus updated mods response contains an invalid mod entry.");

            result.Add(new NexusModUpdate(modId, latestFileUpdate));
        }
        return result;
    }

    public async Task<IReadOnlyList<NexusModFile>> GetFilesAsync(long modId, CancellationToken ct = default)
    {
        using var response = await GetApiAsync(
            $"https://api.nexusmods.com/v1/games/palworld/mods/{modId}/files.json", ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            LastError = $"Nexus files API returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";
            return Array.Empty<NexusModFile>();
        }
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (!doc.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            return Array.Empty<NexusModFile>();

        var result = new List<NexusModFile>();
        foreach (var file in files.EnumerateArray())
        {
            var id = file.TryGetProperty("file_id", out var fileId) && fileId.TryGetInt64(out var fid) ? fid : 0;
            if (id == 0)
                continue;
            var name = file.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var fileName = file.TryGetProperty("file_name", out var fn) ? fn.GetString() ?? "" : "";
            var version = file.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            var uploadedTimestamp = file.TryGetProperty("uploaded_timestamp", out var uploaded)
                && uploaded.TryGetInt64(out var timestamp) ? timestamp : 0;
            var primary = file.TryGetProperty("is_primary", out var p) && p.ValueKind == JsonValueKind.True;
            var categories = new List<string>();
            if (file.TryGetProperty("category_name", out var category) && category.ValueKind == JsonValueKind.String)
                categories.Add(category.GetString() ?? "");
            result.Add(new NexusModFile(id, name, version, primary, uploadedTimestamp, categories, fileName));
        }
        return result.OrderByDescending(file => file.IsPrimary).ThenByDescending(file => file.FileId).ToList();
    }

    public async Task<string?> DownloadFileAsync(long modId, long fileId, CancellationToken ct = default)
    {
        using var response = await GetApiAsync(
            $"https://api.nexusmods.com/v1/games/palworld/mods/{modId}/files/{fileId}/download_link.json",
            ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            LastError = $"Nexus download-link API returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";
            return null;
        }
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var links = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray()
            : default;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var link in links)
            {
                if (link.TryGetProperty("URI", out var uri)
                    && uri.ValueKind == JsonValueKind.String
                    && uri.GetString() is { } value)
                    return value;
                if (link.TryGetProperty("uri", out uri)
                    && uri.ValueKind == JsonValueKind.String
                    && uri.GetString() is { } lowerValue)
                    return lowerValue;
            }
        }
        LastError = "Nexus returned no download URI for the selected file.";
        return null;
    }

    public async Task<byte[]?> DownloadUrlAsync(string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
        {
            LastError = "Nexus returned an invalid or insecure download URL.";
            return null;
        }
        try
        {
            using var response = await _downloadHttp.GetAsync(uri, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LastError = $"Nexus file download returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";
                return null;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                LastError = "Nexus returned an empty file download.";
                return null;
            }
            return bytes;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            LastError = $"Nexus file download failed: {ex.Message}";
            return null;
        }
    }

    public async Task<IReadOnlyList<NexusModDownload>> DownloadFilesAsync(
        long modId, IReadOnlyList<NexusModFile> files, CancellationToken ct = default)
    {
        var downloads = new List<NexusModDownload>();
        foreach (var file in files)
        {
            var link = await DownloadFileAsync(modId, file.FileId, ct).ConfigureAwait(false);
            if (link is null)
                throw new IOException($"{file.Name}: {LastError}");
            var archive = await DownloadUrlAsync(link, ct).ConfigureAwait(false);
            if (archive is null)
                throw new IOException($"{file.Name}: {LastError}");
            var fileName = string.IsNullOrWhiteSpace(file.FileName) ? file.Name : file.FileName;
            downloads.Add(new NexusModDownload(file, fileName, archive));
        }
        return downloads;
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
        if (_ownsDownloadHttp)
            _downloadHttp.Dispose();
    }
}
