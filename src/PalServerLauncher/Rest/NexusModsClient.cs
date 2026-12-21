using System.Net.Http.Headers;
using System.Net.Http;
using System.IO;
using System.Text.Json;

namespace PalServerLauncher.Rest;

public sealed record NexusModDetails(long ModId, string Name, string Summary, string PictureUrl);
public sealed record NexusModFile(long FileId, string Name, string Version, bool IsPrimary, long UploadedTimestamp, IReadOnlyList<string> CategoryNames);

public sealed class NexusModsClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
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

    public NexusModsClient(string apiKey, HttpClient? http = null)
    {
        _apiKey = apiKey?.Trim() ?? "";
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _ownsHttp = http is null;
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("PalworldServerLauncher");
        _http.DefaultRequestHeaders.Accept.Clear();
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(_apiKey))
            _http.DefaultRequestHeaders.Add("apikey", _apiKey);
    }

    public async Task<NexusModDetails?> GetModAsync(long modId, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(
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

    public async Task<IReadOnlyList<NexusModFile>> GetFilesAsync(long modId, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(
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
            var version = file.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            var uploadedTimestamp = file.TryGetProperty("uploaded_timestamp", out var uploaded)
                && uploaded.TryGetInt64(out var timestamp) ? timestamp : 0;
            var primary = file.TryGetProperty("is_primary", out var p) && p.ValueKind == JsonValueKind.True;
            var categories = new List<string>();
            if (file.TryGetProperty("category_name", out var category) && category.ValueKind == JsonValueKind.String)
                categories.Add(category.GetString() ?? "");
            result.Add(new NexusModFile(id, name, version, primary, uploadedTimestamp, categories));
        }
        return result.OrderByDescending(file => file.IsPrimary).ThenByDescending(file => file.FileId).ToList();
    }

    public async Task<string?> DownloadFileAsync(long modId, long fileId, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(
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
        try
        {
            using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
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

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }
}
