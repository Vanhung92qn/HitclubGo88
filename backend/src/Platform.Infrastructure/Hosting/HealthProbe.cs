namespace Platform.Infrastructure.Hosting;

/// <summary>
/// Docker HEALTHCHECK for chiseled images, which have no shell and no curl: the host binary is started
/// again with <c>--healthcheck</c>, calls its own readiness endpoint and turns the answer into an exit code.
/// </summary>
public static class HealthProbe
{
    public const string Argument = "--healthcheck";

    // ASP.NET Core container images listen on 8080 (ASPNETCORE_HTTP_PORTS).
    private static readonly Uri ReadinessUrl = new("http://127.0.0.1:8080/health/ready");

    public static bool IsRequested(string[] args) => args.Contains(Argument, StringComparer.Ordinal);

    public static async Task<int> RunAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        try
        {
            using var response = await http.GetAsync(ReadinessUrl).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (TaskCanceledException)
        {
            return 1;
        }
    }
}
