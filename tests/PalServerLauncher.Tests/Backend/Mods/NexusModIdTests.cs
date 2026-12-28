using PalServerLauncher.Rest;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace PalServerLauncher.Tests.Backend.Mods;

public class NexusModIdTests
{
    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false)]
    public async Task Validates_key_using_nexus_account_endpoint(HttpStatusCode status, bool expected)
    {
        var handler = new ValidationHandler(status);
        using var http = new HttpClient(handler);
        using var client = new NexusModsClient("test-key", http);

        Assert.Equal(expected, await client.ValidateApiKeyAsync());
        Assert.Equal("https://api.nexusmods.com/v1/users/validate.json", handler.Url);
        Assert.Equal("test-key", handler.Key);
        if (!expected)
            Assert.NotEmpty(client.LastError);
    }

    [Fact]
    public async Task Reads_recently_updated_mods_and_sends_api_key()
    {
        var handler = new RecentlyUpdatedHandler(HttpStatusCode.OK,
            """[{"mod_id":123,"latest_file_update":1700000000,"latest_mod_activity":1700000001},{"mod_id":456,"latest_file_update":1800000000,"latest_mod_activity":1800000001}]""");
        using var http = new HttpClient(handler);
        using var client = new NexusModsClient("test-key", http);

        var mods = await client.GetRecentlyUpdatedModsAsync();

        Assert.Equal("https://api.nexusmods.com/v1/games/palworld/mods/updated.json?period=1m", handler.Url);
        Assert.Equal("test-key", handler.Key);
        Assert.Equal(new[]
        {
            new NexusModUpdate(123, 1700000000),
            new NexusModUpdate(456, 1800000000),
        }, mods);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Rejects_failed_recently_updated_mods_response(HttpStatusCode status)
    {
        using var http = new HttpClient(new RecentlyUpdatedHandler(status, "[]"));
        using var client = new NexusModsClient("test-key", http);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetRecentlyUpdatedModsAsync());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("[{\"mod_id\":\"123\",\"latest_file_update\":100}]")]
    [InlineData("[{\"mod_id\":123,\"latest_file_update\":null}]")]
    public async Task Rejects_malformed_recently_updated_mods_response(string json)
    {
        using var http = new HttpClient(new RecentlyUpdatedHandler(HttpStatusCode.OK, json));
        using var client = new NexusModsClient("test-key", http);

        await Assert.ThrowsAnyAsync<JsonException>(() => client.GetRecentlyUpdatedModsAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad\r\nkey")]
    public async Task Rejects_missing_or_malformed_key_without_sending_request(string key)
    {
        var handler = new ValidationHandler(HttpStatusCode.OK);
        using var http = new HttpClient(handler);
        using var client = new NexusModsClient(key, http);
        Assert.False(await client.ValidateApiKeyAsync());
        Assert.Null(handler.Url);
        Assert.NotEmpty(client.LastError);
    }

    private sealed class ValidationHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public string? Url;
        public string? Key;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri?.AbsoluteUri;
            Key = request.Headers.TryGetValues("apikey", out var values) ? values.Single() : null;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{}") });
        }
    }

    private sealed class RecentlyUpdatedHandler(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public string? Url;
        public string? Key;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri?.AbsoluteUri;
            Key = request.Headers.TryGetValues("apikey", out var values) ? values.Single() : null;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json) });
        }
    }

    [Theory]
    [InlineData("3786", 3786)]
    [InlineData(" 3786 ", 3786)]
    [InlineData("https://www.nexusmods.com/palworld/mods/3786", 3786)]
    [InlineData("https://nexusmods.com/palworld/mods/3786?tab=files", 3786)]
    [InlineData("nexusmods.com/palworld/mods/3786/", 3786)]
    [InlineData("http://www.nexusmods.com/palworld/mods/3786", 3786)]
    public void Parses_valid_ids(string input, long expected)
    {
        Assert.True(NexusModsClient.TryParseModId(input, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("notanid")]
    [InlineData("abc3786")]
    [InlineData("https://example.com/palworld/mods/3786")]
    [InlineData("https://www.nexusmods.com/palworld/mods/notanid")]
    [InlineData("https://www.nexusmods.com/palworld/mods/0")]
    [InlineData(null)]
    public void Rejects_invalid_input(string? input)
    {
        Assert.False(NexusModsClient.TryParseModId(input, out var modId));
        Assert.Equal(0, modId);
    }

    [Fact]
    public void Prefers_primary_zip_over_manual_or_other_files()
    {
        var files = new[]
        {
            new NexusModFile(3, "Manual", "1.0", false, 0, Array.Empty<string>()),
            new NexusModFile(2, "OtherFile.rar", "1.0", false, 0, Array.Empty<string>()),
            new NexusModFile(1, "Main.zip", "1.0", true, 0, Array.Empty<string>()),
        };

        var selected = NexusModsClient.SelectInstallFile(files);

        Assert.NotNull(selected);
        Assert.Equal(1, selected!.FileId);
    }

    [Theory]
    [InlineData(10, 11, true)]
    [InlineData(11, 11, false)]
    [InlineData(0, 11, false)]
    [InlineData(10, 0, false)]
    public void Compares_installed_and_latest_nexus_file_ids(long installed, long latest, bool expected)
    {
        Assert.Equal(expected, NexusModsClient.IsUpdateAvailable(installed, latest));
    }

    [Fact]
    public void Requires_files_for_missing_or_mismatched_update_checkpoint()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        var checkedAt = now.AddDays(-1).ToUnixTimeSeconds();

        Assert.True(NexusModsClient.ShouldFetchModFiles(123, 0, checkedAt, null, now));
        Assert.True(NexusModsClient.ShouldFetchModFiles(123, 456, checkedAt, null, now));
        Assert.True(NexusModsClient.ShouldFetchModFiles(123, 123, 0, null, now));
    }

    [Fact]
    public void Requires_files_when_update_checkpoint_is_at_least_one_month_old()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        var monthAgo = now.AddDays(-28).ToUnixTimeSeconds();

        Assert.True(NexusModsClient.ShouldFetchModFiles(123, 123, monthAgo, null, now));
        Assert.False(NexusModsClient.ShouldFetchModFiles(123, 123, monthAgo + 1, null, now));
    }

    [Fact]
    public void Requires_files_before_the_shortest_possible_month_window_expires()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        Assert.True(NexusModsClient.ShouldFetchModFiles(123, 123, now.AddDays(-28).ToUnixTimeSeconds(), null, now));
    }

    [Fact]
    public void Fetches_files_only_when_feed_has_a_newer_file_update_or_checkpoint_is_uncached()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        var checkedAt = now.AddDays(-1).ToUnixTimeSeconds();

        Assert.True(NexusModsClient.ShouldFetchModFiles(123, 123, checkedAt, checkedAt + 1, now));
        Assert.False(NexusModsClient.ShouldFetchModFiles(123, 123, checkedAt, checkedAt, now));
        Assert.False(NexusModsClient.ShouldFetchModFiles(123, 123, checkedAt, null, now));
    }

    [Fact]
    public void Latest_release_includes_all_variants_but_not_older_or_archived_files()
    {
        NexusModFile[] files =
        [
            new(50, "Main.zip", "2.0", true, 10, ["MAIN"]),
            new(49, "Alternative.zip", "2.0", false, 9, ["OPTIONAL"]),
            new(48, "Old.zip", "1.0", false, 8, ["OLD_VERSION"]),
            new(47, "Archived.zip", "2.0", false, 7, ["ARCHIVED"]),
        ];

        Assert.Equal(new long[] { 50, 49 }, NexusModsClient.SelectReleaseFiles(files).Select(file => file.FileId));
        Assert.False(NexusModsClient.IsReleaseUpdateAvailable(49, "2.0", files));
        Assert.True(NexusModsClient.IsReleaseUpdateAvailable(48, "1.0", files));
    }

    [Fact]
    public void Active_files_include_independent_main_files_with_different_versions()
    {
        NexusModFile[] files =
        [
            new(50, "Fishing Instant Catch", "6", true, 10, ["MAIN"]),
            new(49, "Fishing Instant Respawn", "5", true, 9, ["MAIN"]),
            new(48, "Old", "4", false, 8, ["OLD_VERSION"]),
            new(47, "Archived", "6", false, 7, ["ARCHIVED"]),
            new(46, "Deleted", "6", false, 6, ["DELETED"]),
        ];

        Assert.Equal(new long[] { 50, 49 }, NexusModsClient.SelectActiveFiles(files).Select(file => file.FileId));
        Assert.Equal(49, Assert.Single(NexusModsClient.SelectUntrackedFiles(files, [50])).FileId);
        Assert.Empty(NexusModsClient.SelectUntrackedFiles(files, [50, 49]));
        Assert.False(NexusModsClient.IsReleaseUpdateAvailable(49, "5", files));
    }

    [Fact]
    public void Unknown_version_does_not_group_unrelated_files()
    {
        NexusModFile[] files =
        [
            new(5, "Main.zip", "", true, 10, ["MAIN"]),
            new(4, "Other.zip", "", false, 9, ["OPTIONAL"]),
        ];
        Assert.Equal(5, Assert.Single(NexusModsClient.SelectReleaseFiles(files)).FileId);
    }

    [Fact]
    public void Latest_release_uses_primary_version_even_when_its_display_name_has_no_extension()
    {
        NexusModFile[] files =
        [
            new(10, "Main file", "2.0", true, 10, ["MAIN"], "Main.zip"),
            new(9, "Old.zip", "1.0", false, 9, ["OPTIONAL"], "Old.zip"),
            new(8, "Optional", "2.0", false, 8, ["OPTIONAL"], "Optional.zip"),
        ];
        Assert.Equal(new long[] { 10, 8 }, NexusModsClient.SelectReleaseFiles(files).Select(file => file.FileId));
    }

    [Fact]
    public async Task Reads_download_filename_separately_from_display_name()
    {
        using var http = new HttpClient(new FileHandler());
        using var client = new NexusModsClient("test", http);
        var files = await client.GetFilesAsync(123);
        var file = Assert.Single(files);
        Assert.Equal("Alternative", file.Name);
        Assert.Equal("Example.pak", file.FileName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Downloads_every_selected_file_before_returning(bool failSecond)
    {
        var handler = new BatchDownloadHandler(failSecond);
        using var http = new HttpClient(handler);
        using var client = new NexusModsClient("test", http, http);
        NexusModFile[] files =
        [
            new(10, "Fishing Instant Catch", "6", true, 0, ["MAIN"], "catch.zip"),
            new(11, "Fishing Instant Respawn", "5", true, 0, ["MAIN"], "respawn.zip"),
        ];

        if (failSecond)
        {
            var error = await Assert.ThrowsAsync<IOException>(() => client.DownloadFilesAsync(2574, files));
            Assert.Contains("Fishing Instant Respawn", error.Message);
        }
        else
        {
            var downloads = await client.DownloadFilesAsync(2574, files);
            Assert.Equal(new long[] { 10, 11 }, downloads.Select(download => download.File.FileId));
            Assert.Equal(new[] { "catch.zip", "respawn.zip" }, downloads.Select(download => download.FileName));
            Assert.Equal(new byte[] { 10 }, downloads[0].Archive);
            Assert.Equal(new byte[] { 11 }, downloads[1].Archive);
        }
        Assert.Contains("/v1/games/palworld/mods/2574/files/10/download_link.json", handler.Paths);
        Assert.Contains("/v1/games/palworld/mods/2574/files/11/download_link.json", handler.Paths);
    }

    private sealed class BatchDownloadHandler(bool failSecond) : HttpMessageHandler
    {
        public readonly List<string> Paths = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (request.RequestUri.Host == "api.nexusmods.com")
            {
                var id = path.Split('/')[^2];
                if (failSecond && id == "11")
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent($$"""[{"URI":"https://download.example.test/{{id}}"}]""") });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent([byte.Parse(path.TrimStart('/'))]) });
        }
    }

    [Fact]
    public async Task Nexus_api_key_is_not_sent_to_download_host()
    {
        var handler = new KeyHandler();
        using var http = new HttpClient(handler);
        using var client = new NexusModsClient("secret", http, http);
        await client.GetFilesAsync(123);
        Assert.NotNull(await client.DownloadUrlAsync("https://downloads.example.com/mod.zip"));
        Assert.Equal("secret", handler.ApiKey);
        Assert.Null(handler.DownloadKey);
    }

    [Theory]
    [InlineData("http://downloads.example.com/mod.zip")]
    [InlineData("https://user:password@downloads.example.com/mod.zip")]
    public async Task Rejects_insecure_nexus_download_links(string url)
    {
        using var http = new HttpClient(new KeyHandler());
        using var client = new NexusModsClient("secret", http, http);
        Assert.Null(await client.DownloadUrlAsync(url));
        Assert.NotEmpty(client.LastError);
    }

    private sealed class KeyHandler : HttpMessageHandler
    {
        public string? ApiKey;
        public string? DownloadKey;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var value = request.Headers.TryGetValues("apikey", out var values) ? values.Single() : null;
            if (request.RequestUri!.Host == "api.nexusmods.com")
            {
                ApiKey = value;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent("""{"files":[]}""") });
            }
            DownloadKey = value;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent([1, 2, 3]) });
        }
    }

    private sealed class FileHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"files":[{"file_id":12,"name":"Alternative","file_name":"Example.pak","version":"2",
                    "category_name":"OPTIONAL","is_primary":false,"uploaded_timestamp":123}]}
                    """),
            });
    }
}
