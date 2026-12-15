using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Platform.Tests.Composition;

/// <summary>
/// What a host is composed of, read off the REAL host its Program.cs builds (step B1 of docs/KE-HOACH-TAI-CAU-TRUC.md: the hosts made of
/// blocks, their behaviour unchanged): its services, its hosted services, its endpoints — written as lines that depend on nothing but the
/// code, and held to a golden file recorded from the code before the blocks (<see cref="AssertGolden"/>).
/// </summary>
/// <remarks>
/// <para>Services: grouped by service type and key, the groups in ordinal order; IN a group, the order of registration — what the
/// container gives back in order (an <c>IEnumerable</c>'s order, the last registration winning, a <c>TryAdd</c> refused). The order of two
/// different service types is not the container's business, and is not written. An implementation is its type, an instance's type (and
/// its <c>GameId</c> when it has one), or a factory's declaring type and return type — never a compiler-made lambda name, which changes
/// with any edit of the method around it. Only what this repository registers is written (a service, an implementation or a factory of
/// a <c>Platform.*</c> or <c>Games.*</c> assembly, an option configured by one): the framework's own services change with its patches.</para>
/// <para>Hosted services: every one, in the order of registration — the order they start.</para>
/// <para>Endpoints: sorted; a handler is its declaring type and its method, "lambda" for a lambda.</para>
/// </remarks>
internal static class HostComposition
{
    /// <summary>Set to a directory: every golden file is written there from what the host is now, and the comparison passes.</summary>
    public const string RecordVariable = "HOST_COMPOSITION_RECORD";

    /// <summary>The web host itself: kept, so that the host builds its pipeline and maps its endpoints.</summary>
    public const string GenericWebHostServiceName = "Microsoft.AspNetCore.Hosting.GenericWebHostService";

    /// <summary>The services written: what this repository registers; its hosted services apart (<see cref="HostedServices"/>).</summary>
    public static IReadOnlyList<string> Services(IReadOnlyList<ServiceDescriptor> registered)
    {
        var lines = new List<string>();
        foreach (var group in registered
                     .Where(descriptor => Ours(descriptor) && descriptor.ServiceType != typeof(IHostedService))
                     .GroupBy(descriptor => Name(descriptor.ServiceType) + KeyOf(descriptor), StringComparer.Ordinal)
                     .OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var at = 0;
            foreach (var descriptor in group)
            {
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{group.Key} #{at++}: {descriptor.Lifetime} {Implementation(descriptor)}"));
            }
        }

        return lines;
    }

    /// <summary>Every hosted service, in the order of registration: the order the host starts them.</summary>
    public static IReadOnlyList<string> HostedServices(IReadOnlyList<ServiceDescriptor> registered) =>
        [.. registered.Where(descriptor => descriptor.ServiceType == typeof(IHostedService)).Select((descriptor, at) => string.Create(CultureInfo.InvariantCulture, $"#{at}: {Implementation(descriptor)}"))];

    /// <summary>Every endpoint of the host, sorted.</summary>
    public static IReadOnlyList<string> Endpoints(IServiceProvider services) =>
        [.. services.GetRequiredService<EndpointDataSource>().Endpoints.Select(Describe).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Two endpoints the router could pick between for one request — one route shape (its parameters' names apart) under one method, or
    /// under no method beside another — would make the order the endpoints were mapped in matter. None does: so the order of the blocks'
    /// maps cannot change what a request reaches.
    /// </summary>
    public static IReadOnlyList<string> EndpointsAlike(IServiceProvider services)
    {
        var alike = new List<string>();
        foreach (var shape in services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                     .GroupBy(endpoint => Shape(endpoint.RoutePattern.RawText ?? string.Empty), StringComparer.OrdinalIgnoreCase))
        {
            var methods = shape.Select(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? []).ToList();
            var anyMethod = methods.Count(list => list.Count == 0);
            var named = methods.SelectMany(list => list).GroupBy(method => method, StringComparer.OrdinalIgnoreCase).Where(method => method.Count() > 1).Select(method => method.Key);
            if ((anyMethod > 0 && methods.Count > 1) || named.Any())
            {
                alike.Add($"{shape.Key}: {string.Join(" | ", shape.Select(Describe).Order(StringComparer.Ordinal))}");
            }
        }

        return alike;
    }

    /// <summary>The services as registered, the hosted services among them, the endpoints and what else the host gives: one file's lines.</summary>
    public static List<string> Sections(IReadOnlyList<ServiceDescriptor> registered, IServiceProvider services)
    {
        List<string> lines = ["## services: by service type and key; in a service, the order of registration", .. Services(registered)];
        lines.Add("## hosted services: the order of registration, the order they start");
        lines.AddRange(HostedServices(registered));
        lines.Add("## endpoints: sorted");
        lines.AddRange(Endpoints(services));
        return lines;
    }

    /// <summary>
    /// <paramref name="lines"/> against the golden file <paramref name="file"/> (Composition/, copied beside the tests): line for line, line
    /// ends apart. With <see cref="RecordVariable"/> set, the file is written there instead.
    /// </summary>
    public static void AssertGolden(string file, IReadOnlyList<string> lines)
    {
        if (Environment.GetEnvironmentVariable(RecordVariable) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, file), string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "Composition", file);
        Assert.True(File.Exists(path), $"No golden file {file}: record it with {RecordVariable}=<directory> and copy it to the tests' Composition folder.");
        var golden = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
        if (golden.SequenceEqual(lines, StringComparer.Ordinal))
        {
            return;
        }

        var missing = Without(golden, lines);
        var added = Without(lines, golden);
        var first = Enumerable.Range(0, Math.Min(golden.Length, lines.Count)).FirstOrDefault(at => !string.Equals(golden[at], lines[at], StringComparison.Ordinal), Math.Min(golden.Length, lines.Count));
        Assert.Fail(
            $"{file}: the host is not composed as its golden file says ({golden.Length} lines golden, {lines.Count} now; first difference at line {first + 1}).\n"
            + $"Only in the golden file ({missing.Count}):\n  {string.Join("\n  ", missing.Take(40))}\n"
            + $"Only now ({added.Count}):\n  {string.Join("\n  ", added.Take(40))}\n"
            + (missing.Count == 0 && added.Count == 0 ? $"The same lines in another order: golden \"{golden[first]}\", now \"{lines[first]}\".\n" : string.Empty)
            + $"A change on purpose is recorded with {RecordVariable}=<directory>, in a commit of its own that says why each line changed.");
    }

    /// <summary>The lines of <paramref name="from"/> not in <paramref name="other"/>, counted: a line twice in one and once in the other is one.</summary>
    private static List<string> Without(IReadOnlyList<string> from, IReadOnlyList<string> other)
    {
        var left = other.GroupBy(line => line, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var line in from)
        {
            if (left.TryGetValue(line, out var count) && count > 0)
            {
                left[line] = count - 1;
            }
            else
            {
                result.Add(line);
            }
        }

        return result;
    }

    /// <summary>Whether this repository registered it: its service, its implementation, its factory or the option it configures.</summary>
    private static bool Ours(ServiceDescriptor descriptor) =>
        IsOurs(descriptor.ServiceType)
        || ImplementationTypeOf(descriptor) is { } type && IsOurs(type)
        || InstanceOf(descriptor) is { } instance && (IsOurs(instance.GetType()) || ConfiguredBy(instance) is { } configurer && IsOurs(configurer))
        || FactoryOf(descriptor) is { } factory && IsOurs(Outer(factory.Method.DeclaringType!));

    private static bool IsOurs(Type type) =>
        type.Assembly.GetName().Name is { } assembly && (assembly.StartsWith("Platform.", StringComparison.Ordinal) || assembly.StartsWith("Games.", StringComparison.Ordinal))
        || type.IsGenericType && type.GetGenericArguments().Any(IsOurs);

    private static string KeyOf(ServiceDescriptor descriptor) =>
        descriptor.IsKeyedService ? string.Create(CultureInfo.InvariantCulture, $" [key {descriptor.ServiceKey}]") : string.Empty;

    private static Type? ImplementationTypeOf(ServiceDescriptor descriptor) =>
        descriptor.IsKeyedService ? descriptor.KeyedImplementationType : descriptor.ImplementationType;

    private static object? InstanceOf(ServiceDescriptor descriptor) =>
        descriptor.IsKeyedService ? descriptor.KeyedImplementationInstance : descriptor.ImplementationInstance;

    private static Delegate? FactoryOf(ServiceDescriptor descriptor) =>
        descriptor.IsKeyedService ? descriptor.KeyedImplementationFactory : descriptor.ImplementationFactory;

    /// <summary>A service's implementation as it reads: its type, an instance's type, a factory's declaring type and return type.</summary>
    private static string Implementation(ServiceDescriptor descriptor)
    {
        if (ImplementationTypeOf(descriptor) is { } type)
        {
            return $"type {Name(type)}";
        }

        if (InstanceOf(descriptor) is { } instance)
        {
            var configured = ConfiguredBy(instance) is { } configurer ? $" configured by {Name(configurer)}" : string.Empty;
            return $"instance {Name(instance.GetType())}{GameOf(instance)}{configured}";
        }

        var factory = FactoryOf(descriptor) ?? throw new InvalidOperationException($"A descriptor of {Name(descriptor.ServiceType)} with no implementation.");
        return $"factory {Name(Outer(factory.Method.DeclaringType!))} -> {Name(factory.Method.ReturnType)}";
    }

    /// <summary>" game N" of an object that says its game (a public <c>GameId</c>), or nothing.</summary>
    public static string GameOf(object instance) =>
        instance.GetType().GetProperty("GameId", BindingFlags.Public | BindingFlags.Instance) is { } gameId && gameId.GetIndexParameters().Length == 0
            ? string.Create(CultureInfo.InvariantCulture, $" game {gameId.GetValue(instance)}")
            : string.Empty;

    /// <summary>The type whose code an option's configuration (<c>services.Configure&lt;T&gt;(…)</c>) runs: its action's declaring type.</summary>
    private static Type? ConfiguredBy(object instance) =>
        instance.GetType() is { IsGenericType: true } type
        && (type.GetGenericTypeDefinition() == typeof(ConfigureNamedOptions<>) || type.GetGenericTypeDefinition() == typeof(PostConfigureOptions<>))
        && type.GetProperty("Action")?.GetValue(instance) is Delegate action
            ? Outer(action.Method.DeclaringType!)
            : null;

    private static string Describe(Endpoint endpoint)
    {
        var route = endpoint is RouteEndpoint routed
            ? string.Create(CultureInfo.InvariantCulture, $"{routed.RoutePattern.RawText} order {routed.Order}")
            : $"({endpoint.GetType().Name}) {endpoint.DisplayName}";
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } named ? string.Join(",", named) : "*";
        var rate = endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? "-";
        // A route handler's method; else the request delegate's, a map's own (a RequestDelegate given whole) or the framework's.
        var handler = (endpoint.Metadata.GetMetadata<MethodInfo>() ?? endpoint.RequestDelegate?.Method) is { DeclaringType: { } declaring } method
            ? $"{Name(Outer(declaring))}.{(method.Name.StartsWith('<') ? "lambda" : method.Name)}"
            : "-";
        return $"{methods} {route} rate {rate} handler {handler}";
    }

    private static string Shape(string pattern)
    {
        var shape = new StringBuilder(pattern.Length);
        var inside = false;
        foreach (var c in pattern)
        {
            if (c == '{')
            {
                inside = true;
                shape.Append("{}");
            }
            else if (c == '}')
            {
                inside = false;
            }
            else if (!inside)
            {
                shape.Append(c);
            }
        }

        return shape.ToString().TrimEnd('/');
    }

    /// <summary>The type a compiler-made type (a lambda's closure, a top-level program's) was made for.</summary>
    private static Type Outer(Type type)
    {
        while (type.IsNested && (type.Name.StartsWith('<') || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)))
        {
            type = type.DeclaringType!;
        }

        return type;
    }

    /// <summary>A type's name as C# writes it, its namespace and generic arguments included, no assembly.</summary>
    public static string Name(Type type)
    {
        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (type.IsArray)
        {
            return Name(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        }

        var name = type.Name;
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        if (tick >= 0)
        {
            name = name[..tick];
        }

        var prefix = type.IsNested ? Name(type.DeclaringType!) + "." : type.Namespace is { } space ? space + "." : string.Empty;
        if (type.IsGenericType)
        {
            var arguments = type.GetGenericArguments();
            var inherited = type.IsNested && type.DeclaringType!.IsGenericType ? type.DeclaringType.GetGenericArguments().Length : 0;
            if (arguments.Length > inherited)
            {
                name += "<" + string.Join(", ", arguments.Skip(inherited).Select(Name)) + ">";
            }
        }

        return prefix + name;
    }
}

/// <summary>
/// A host as its Program.cs builds it, given <paramref name="settings"/>: its registrations read as they stand when the host is built — every
/// one, before anything is taken out — then every hosted service but the web host's taken out, so that the host starts, maps its endpoints
/// and runs nothing: no driver, no reader, no database.
/// </summary>
internal sealed class ComposedHost<TEntryPoint>(IReadOnlyDictionary<string, string> settings) : WebApplicationFactory<TEntryPoint>
    where TEntryPoint : class
{
    private IReadOnlyList<ServiceDescriptor>? _registered;

    /// <summary>Every registration of the host, in order, as it stood when the host was built.</summary>
    public IReadOnlyList<ServiceDescriptor> Registered => _registered ?? throw new InvalidOperationException("The host is not built: ask for its Services first.");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            _registered = [.. services];
            for (var at = services.Count - 1; at >= 0; at--)
            {
                if (services[at].ServiceType == typeof(IHostedService) && services[at].ImplementationType?.FullName != HostComposition.GenericWebHostServiceName)
                {
                    services.RemoveAt(at);
                }
            }
        });
    }
}
