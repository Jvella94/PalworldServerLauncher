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

    private sealed class Handler(string response, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("https://api.github.com/repos/example/mod/releases/latest", request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(response) });
        }
    }
}
