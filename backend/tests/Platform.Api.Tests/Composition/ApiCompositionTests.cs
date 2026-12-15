using Platform.Tests.Composition;

namespace Platform.Api.Tests.Composition;

/// <summary>
/// The API as its Program.cs composes it — under Sunwin's REST and under generation B's (hitclub) — held line for line to the golden files
/// recorded from the host before its blocks (step B1 of docs/KE-HOACH-TAI-CAU-TRUC.md): its services, its hosted services, its endpoints.
/// A block left out, or two blocks whose order matters swapped, is a line missing or moved.
/// </summary>
/// <remarks>
/// <para>No database: the connection string only has to exist (the pool is made lazily), and no hosted service runs
/// (<see cref="ComposedHost{TEntryPoint}"/>). Only <c>Platform:Portal</c> is set beyond what the host needs to build: every other key of
/// deploy/compose.yml sets an option's value, never what is registered.</para>
/// <para>A change on purpose: record with <c>HOST_COMPOSITION_RECORD=&lt;directory&gt;</c>, copy the files here, in a commit of its own that says
/// why each line changed.</para>
/// </remarks>
public sealed class ApiCompositionTests
{
    public static TheoryData<string> Configurations => new() { "sunwin", "hitclub" };

    [Theory]
    [MemberData(nameof(Configurations))]
    public async Task The_api_is_composed_as_its_golden_file_says(string configuration)
    {
        await using var host = new ComposedHost<Program>(Settings(configuration));
        var services = host.Services;
        var lines = HostComposition.Sections(host.Registered, services);

        // The order the blocks map their endpoints in cannot change what a request reaches: no two endpoints alike.
        Assert.Empty(HostComposition.EndpointsAlike(services));

        // The lines were read off the host, not off nothing.
        var endpoints = HostComposition.Endpoints(services);
        Assert.True(endpoints.Count > 10, $"The API maps {endpoints.Count} endpoints.");
        Assert.Contains(endpoints, line => line.StartsWith("* /health/live ", StringComparison.Ordinal));

        HostComposition.AssertGolden($"api.{configuration}.txt", lines);
    }

    private static Dictionary<string, string> Settings(string configuration)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=unused;Username=unused",
            ["Identity:SignupGrant"] = "10000000",
            ["Platform:PublicOrigin"] = ApiHost.Origin,
        };
        if (configuration == "hitclub")
        {
            settings["Platform:Portal"] = "hitclub";
        }

        return settings;
    }
}
