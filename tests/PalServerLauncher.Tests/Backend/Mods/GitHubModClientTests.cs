using System.Net;
using System.Net.Http;
using PalServerLauncher.Rest;

namespace PalServerLauncher.Tests.Backend.Mods;

public class GitHubModClientTests
{
    [Fact]
    public async Task Reads_latest_release_assets_and_ignores_unsupported_files()
    {
        using var http = new HttpClient(new Handler("""
            {"tag_name":"v2.0","assets":[
              {"name":"mod.zip","browser_download_url":"https://github.com/example/mod/releases/download/v2.0/mod.zip"},
              {"name":"mod.RAR","browser_download_url":"https://github.com/example/mod/releases/download/v2.0/mod.RAR"},
              {"name":"readme.txt","browser_download_url":"https://github.com/example/mod/releases/download/v2.0/readme.txt"}
            ]}
            """));
        using var client = new GitHubModClient(http);
        var release = await client.GetLatestReleaseAsync(new Uri("https://github.com/example/mod/releases"));
        Assert.Equal("v2.0", release.Version);
        Assert.Equal(new[] { "mod.zip", "mod.RAR" }, release.Files.Select(file => file.Name));
    }

    [Fact]
    public async Task Reports_github_api_errors()
    {
        using var http = new HttpClient(new Handler("{}", HttpStatusCode.NotFound));
        using var client = new GitHubModClient(http);
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetLatestReleaseAsync(new Uri("https://github.com/example/mod")));
    }

    [Fact]
    public async Task Rejects_release_responses_without_an_asset_list()
    {
        using var http = new HttpClient(new Handler("""{"tag_name":"v2.0"}"""));
        using var client = new GitHubModClient(http);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.GetLatestReleaseAsync(new Uri("https://github.com/example/mod")));
    }

    private const string MultiModReleases = """
        [
          {"tag_name":"FastTravel-v0.5","draft":true,"prerelease":false,"published_at":null,"assets":[]},
          {"tag_name":"BetterCapture-v1.3-beta","draft":false,"prerelease":true,"published_at":"2026-12-20T00:00:00Z","assets":[]},
          {"tag_name":"FastTravel-v0.4","draft":false,"prerelease":false,"published_at":"2026-12-10T00:00:00Z","assets":[
            {"name":"FastTravel.zip","browser_download_url":"https://github.com/example/mod/releases/download/FastTravel-v0.4/FastTravel.zip"}]},
          {"tag_name":"BetterCapture-v1.2","draft":false,"prerelease":false,"published_at":"2026-12-05T00:00:00Z","assets":[
            {"name":"BetterCapture.zip","browser_download_url":"https://github.com/example/mod/releases/download/BetterCapture-v1.2/BetterCapture.zip"},
            {"name":"BetterCapture-Lite.pak","browser_download_url":"https://github.com/example/mod/releases/download/BetterCapture-v1.2/BetterCapture-Lite.pak"},
            {"name":"Other.zip","browser_download_url":"https://github.com/example/mod/releases/download/BetterCapture-v1.2/Other.zip"}]},
          {"tag_name":"BetterCapture-v1.1","draft":false,"prerelease":false,"published_at":"2026-11-01T00:00:00Z","assets":[]}
        ]
        """;

    [Fact]
    public async Task Tag_prefix_selects_newest_published_release_for_that_mod()
    {
        using var http = new HttpClient(new Handler(MultiModReleases, expectedPath: "releases?per_page=100"));
        using var client = new GitHubModClient(http);
        var release = await client.GetLatestReleaseAsync(new Uri("https://github.com/example/mod"), "bettercapture-", null);
        Assert.Equal("BetterCapture-v1.2", release.Version);
        Assert.Equal(3, release.Files.Count);
    }

    [Fact]
    public async Task Asset_filter_keeps_only_matching_files()
    {
        using var http = new HttpClient(new Handler(MultiModReleases, expectedPath: "releases?per_page=100"));
        using var client = new GitHubModClient(http);
        var release = await client.GetLatestReleaseAsync(new Uri("https://github.com/example/mod"),
            "BetterCapture-", "BetterCapture*.zip; *-lite.pak");
        Assert.Equal(new[] { "BetterCapture.zip", "BetterCapture-Lite.pak" }, release.Files.Select(file => file.Name));
    }

    [Fact]
    public async Task Asset_filter_applies_to_latest_release_without_a_prefix()
    {
        using var http = new HttpClient(new Handler("""
            {"tag_name":"v2.0","assets":[
              {"name":"a.zip","browser_download_url":"https://github.com/example/mod/releases/download/v2.0/a.zip"},
              {"name":"b.zip","browser_download_url":"https://github.com/example/mod/releases/download/v2.0/b.zip"}]}
            """));
        using var client = new GitHubModClient(http);
        var release = await client.GetLatestReleaseAsync(new Uri("https://github.com/example/mod"), "", "b.*");
        Assert.Equal(new[] { "b.zip" }, release.Files.Select(file => file.Name));
    }

    [Fact]
    public async Task Tag_prefix_without_a_match_is_reported()
    {
        using var http = new HttpClient(new Handler(MultiModReleases, expectedPath: "releases?per_page=100"));
        using var client = new GitHubModClient(http);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.GetLatestReleaseAsync(new Uri("https://github.com/example/mod"), "Missing-", null));
    }

    private sealed class Handler(string response, HttpStatusCode status = HttpStatusCode.OK, string expectedPath = "releases/latest") : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal($"https://api.github.com/repos/example/mod/{expectedPath}", request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(response) });
        }
    }
}
