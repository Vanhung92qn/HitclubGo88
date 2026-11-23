using System.Net;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.Tests.ClientConfig;

/// <summary>
/// Platform:PublicOrigin is the only source of the absolute URLs handed to the client. A wrong form would be pasted
/// into every one of them, so the host refuses to start instead of serving a config that fails in the browser.
/// </summary>
public sealed class PublicOriginTests
{
    [Theory]
    [InlineData("https://varder4.online", "varder4.online")]
    [InlineData("https://lab.example:8443", "lab.example:8443")]
    public void Accepts_exactly_scheme_and_authority(string configured, string authority)
    {
        var origin = PublicOrigin.Parse(configured);

        Assert.Equal(configured, origin.Value);
        Assert.Equal(authority, origin.Authority);
        Assert.Equal(configured + "/id", origin.Https("/id"));
        Assert.Equal("wss://" + authority + "/ws/minigame", origin.Wss("/ws/minigame"));
    }

    [Theory]
    [InlineData(null, "not set")]
    [InlineData("", "not set")]
    [InlineData("varder4.online", "not an absolute URL")]
    [InlineData("http://varder4.online", "scheme must be https")]
    [InlineData("wss://varder4.online", "scheme must be https")]
    [InlineData("https://user@varder4.online", "user information")]
    [InlineData("https://varder4.online/", "exactly scheme://host[:port]")]
    [InlineData("https://varder4.online/gw", "exactly scheme://host[:port]")]
    [InlineData("https://varder4.online?x=1", "exactly scheme://host[:port]")]
    [InlineData("https://varder4.online#top", "exactly scheme://host[:port]")]
    [InlineData("https://Varder4.Online", "exactly scheme://host[:port]")]
    [InlineData("https://varder4.online:443", "exactly scheme://host[:port]")]
    [InlineData(" https://varder4.online", "exactly scheme://host[:port]")]
    public void Refuses_anything_else(string? configured, string reason)
    {
        var error = Assert.Throws<InvalidOperationException>(() => PublicOrigin.Parse(configured));

        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        Assert.Contains("Refusing to start", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Paths_must_be_absolute()
    {
        var origin = PublicOrigin.Parse("https://lab.example");

        Assert.Throws<ArgumentException>(() => origin.Wss("ws/minigame"));
        Assert.Throws<ArgumentException>(() => origin.Https("id"));
    }

    /// <summary>Fail fast: the real host does not come up at all with a bad or missing origin.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("https://lab.example/")]
    [InlineData("http://lab.example")]
    public async Task The_api_host_refuses_to_start_without_a_valid_origin(string? configured)
    {
        await using var factory = ApiHost.Create(publicOrigin: configured);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(PublicOrigin.ConfigurationKey, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_api_host_starts_with_a_valid_origin()
    {
        await using var factory = ApiHost.Create();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
