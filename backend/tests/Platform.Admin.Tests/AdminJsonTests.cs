using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace Platform.Admin.Tests;

/// <summary>
/// The JSON options every admin endpoint shares (AdminHttp.Json) are whole and sealed before the first request: a JSON result gives a
/// resolver to options that have none, and throws when another request's body read seals them between its look and its write — that refusal
/// then went out as a 500 (ticket 47, 2026-12-27).
/// </summary>
public sealed class AdminJsonTests
{
    [Fact]
    public void The_options_every_endpoint_shares_are_sealed_with_their_resolver_before_any_request()
    {
        // This test's own copy of the admin assembly: the other tests' hosts have used, and so sealed, the options of the shared one.
        var copy = new AssemblyLoadContext(nameof(AdminJsonTests), isCollectible: true);
        try
        {
            var options = (JsonSerializerOptions)copy.LoadFromAssemblyPath(typeof(Program).Assembly.Location)
                .GetType("Platform.Admin.AdminHttp", throwOnError: true)!
                .GetField("Json", BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!;

            Assert.True(options.IsReadOnly);
            Assert.NotNull(options.TypeInfoResolver);
        }
        finally
        {
            copy.Unload();
        }
    }
}
