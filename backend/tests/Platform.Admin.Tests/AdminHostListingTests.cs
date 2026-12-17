using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// What the admin host maps and registers, built as production builds it (Program.cs, through <see cref="AdminOverDatabase"/>), said
/// line for line by two listings frozen under Listings/ (docs/KE-HOACH-TAI-CAU-TRUC.md §4, step B3: the games' admin endpoints and
/// services move into the games' admin blocks, and the host must map and register what it did before):
/// <list type="bullet">
/// <item>the endpoints, in the order the host maps them: methods and route, the declared access, the rate-limit policies, the handler
///   and the route order;</item>
/// <item>the services of the platform's and the games' own types (and every registration of a service type one of them is registered
///   as): sorted by service type, but the registrations of one service type in the order they were made, since a resolver of all of them
///   or of the last one sees that order.</item>
/// </list>
/// A listing changes with the code that changes it, in the same commit and on purpose. When one differs, the host's own listing is
/// written beside the test's binaries (<c>*.actual.txt</c>) for the diff.
/// </summary>
public sealed class AdminHostListingTests(PostgresFixture fixture)
{
    private const string ListingFolder = "backend/tests/Platform.Admin.Tests/Listings";

    /// <summary>The host as the VPS runs it: its environment Production (Program.cs maps the OpenAPI document in Development alone).</summary>
    private static readonly Dictionary<string, string?> Production = new() { ["environment"] = "Production" };

    [Fact]
    public async Task The_admin_host_maps_the_endpoints_its_listing_says_in_its_order()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow), Production);
        var endpoints = admin.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var adminEndpoints = endpoints.Where(e => e.RoutePattern.RawText?.StartsWith("/api/admin", StringComparison.Ordinal) == true).ToList();

        // The check saw the endpoints: all of them, and one it knows.
        Assert.True(adminEndpoints.Count >= 201, $"{adminEndpoints.Count} admin endpoints seen");
        var lines = endpoints.Select(EndpointLine).ToList();
        Assert.Contains(
            "POST /api/admin/games/{id:int}/switch | SuperadminWrite/Always | rate admin-address | Platform.Admin.AdminGameEndpoints.SetSwitchAsync | order 0",
            lines);

        // The order a route is matched by, not the order it was mapped in: every admin endpoint has the same, so which one answers a request
        // never hangs on where it was mapped.
        Assert.All(adminEndpoints, e => Assert.Equal(0, e.Order));

        // No two endpoints share a method and a route: a move that mapped one twice, or two as one, would show here, not as a 500 later.
        var shared = adminEndpoints
            .SelectMany(e => MethodsOf(e).Select(method => $"{method} {e.RoutePattern.RawText}"))
            .GroupBy(key => key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();
        Assert.True(shared.Count == 0, $"mapped more than once: {string.Join(", ", shared)}");

        AssertListing("AdminEndpoints", lines);
    }

    [Fact]
    public async Task The_admin_host_registers_the_services_its_listing_says()
    {
        IReadOnlyList<ServiceDescriptor>? registered = null;
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(
            db, new FakeTimeProvider(DateTimeOffset.UtcNow), Production, services: collection => registered = [.. collection]);
        _ = admin.Services;
        Assert.NotNull(registered);

        var ours = registered.Where(IsOurs).Select(d => (d.ServiceType, d.ServiceKey)).ToHashSet();
        var lines = registered
            .Select((descriptor, at) => (descriptor, at))
            .Where(x => ours.Contains((x.descriptor.ServiceType, x.descriptor.ServiceKey)))
            .GroupBy(x => $"{TypeName(x.descriptor.ServiceType)}{(x.descriptor.ServiceKey is { } key ? $" [{key}]" : "")}", StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .SelectMany(group => group.OrderBy(x => x.at).Select(x => $"{group.Key} -> {ImplementationOf(x.descriptor)} | {x.descriptor.Lifetime}"))
            .ToList();

        // The check saw the services: the shell's and a game's.
        Assert.True(lines.Count >= 70, $"{lines.Count} services seen");
        Assert.Contains("Platform.Infrastructure.Backoffice.BackofficeAuth -> Platform.Infrastructure.Backoffice.BackofficeAuth | Singleton", lines);
        Assert.Contains("Platform.Infrastructure.Backoffice.BauCuaResultAdmin -> Platform.Infrastructure.Backoffice.BauCuaResultAdmin | Singleton", lines);

        AssertListing("AdminServices", lines);
    }

    private static string EndpointLine(RouteEndpoint endpoint)
    {
        var metadata = endpoint.Metadata;
        var access = metadata.GetOrderedMetadata<AdminAccess>();
        var rate = metadata.GetOrderedMetadata<EnableRateLimitingAttribute>();
        var handler = metadata.GetMetadata<MethodInfo>();
        return string.Join(
            " | ",
            $"{string.Join(',', MethodsOf(endpoint))} {endpoint.RoutePattern.RawText}",
            access.Count == 0 ? "-" : string.Join(", ", access.Select(a => $"{a.Level}/{a.StepUp}")),
            rate.Count == 0 ? "rate -" : $"rate {string.Join(", ", rate.Select(r => r.PolicyName))}",
            handler is null ? "-" : $"{TypeName(OuterType(handler.DeclaringType))}.{handler.Name}",
            $"order {endpoint.Order}");
    }

    private static IEnumerable<string> MethodsOf(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"];

    /// <summary>A descriptor of one of our types: the platform's or a game's, as the service, its implementation or its factory.</summary>
    private static bool IsOurs(ServiceDescriptor descriptor)
    {
        var types = new[]
        {
            descriptor.ServiceType,
            descriptor.IsKeyedService ? descriptor.KeyedImplementationType : descriptor.ImplementationType,
            (descriptor.IsKeyedService ? descriptor.KeyedImplementationInstance : descriptor.ImplementationInstance)?.GetType(),
            (descriptor.IsKeyedService ? (Delegate?)descriptor.KeyedImplementationFactory : descriptor.ImplementationFactory)?.Method.DeclaringType,
        };
        return types.Any(type => type?.Assembly.GetName().Name is { } name
            && (name.StartsWith("Platform.", StringComparison.Ordinal) || name.StartsWith("Games.", StringComparison.Ordinal))
            && !name.EndsWith(".Tests", StringComparison.Ordinal));
    }

    private static string ImplementationOf(ServiceDescriptor descriptor)
    {
        if ((descriptor.IsKeyedService ? descriptor.KeyedImplementationType : descriptor.ImplementationType) is { } type)
        {
            return TypeName(type);
        }

        if ((descriptor.IsKeyedService ? descriptor.KeyedImplementationInstance : descriptor.ImplementationInstance) is { } instance)
        {
            return $"instance {TypeName(instance.GetType())}";
        }

        var factory = descriptor.IsKeyedService ? (Delegate?)descriptor.KeyedImplementationFactory : descriptor.ImplementationFactory;
        return $"factory {(factory is null ? "?" : TypeName(OuterType(factory.Method.DeclaringType)))}";
    }

    /// <summary>The type a lambda was written in, not the compiler's closure class (whose name moves with the lambdas around it).</summary>
    private static Type? OuterType(Type? type)
    {
        while (type is not null && type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) && type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    private static string TypeName(Type? type)
    {
        if (type is null)
        {
            return "?";
        }

        var name = (type.FullName ?? type.Name).Split('`')[0].Replace('+', '.');
        return type.IsGenericType
            ? $"{name}<{string.Join(", ", type.GetGenericArguments().Select(argument => argument.IsGenericParameter ? argument.Name : TypeName(argument)))}>"
            : name;
    }

    private static void AssertListing(string name, List<string> lines)
    {
        var frozenPath = Path.Combine(RepositoryRoot(), ListingFolder, $"{name}.frozen.txt");
        var actual = string.Join('\n', lines) + "\n";
        var frozen = File.Exists(frozenPath) ? File.ReadAllText(frozenPath).ReplaceLineEndings("\n") : "";
        if (actual == frozen)
        {
            return;
        }

        var actualPath = Path.Combine(AppContext.BaseDirectory, $"{name}.actual.txt");
        File.WriteAllText(actualPath, actual, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var frozenLines = frozen.Split('\n');
        var at = Enumerable.Range(0, Math.Min(lines.Count, frozenLines.Length)).FirstOrDefault(i => lines[i] != frozenLines[i], Math.Min(lines.Count, frozenLines.Length));
        Assert.Fail(
            $"The admin host's {name} no longer say what {ListingFolder}/{name}.frozen.txt froze ({lines.Count} lines now, {frozenLines.Length - 1} frozen); "
            + $"the host's own listing is {actualPath}.\n"
            + $"first difference, line {at + 1}:\nfrozen: {(at < frozenLines.Length ? frozenLines[at] : "(end)")}\nhost:   {(at < lines.Count ? lines[at] : "(end)")}");
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")) && Directory.Exists(Path.Combine(dir.FullName, "backend")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"Repository root (CLAUDE.md + backend/) not found above {AppContext.BaseDirectory}.");
    }
}
