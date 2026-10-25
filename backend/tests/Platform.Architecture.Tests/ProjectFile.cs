using System.Xml.Linq;

namespace Platform.Architecture.Tests;

/// <summary>The references a .csproj DECLARES.</summary>
/// <remarks>
/// Declared references are checked on purpose: <c>Assembly.GetReferencedAssemblies()</c> only lists
/// assemblies whose types are actually used, so a forbidden reference that is not used YET would pass.
/// </remarks>
internal sealed record ProjectFile(
    string Name,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> PackageReferences,
    IReadOnlyList<string> FrameworkReferences)
{
    public static ProjectFile Load(string pathRelativeToBackend)
    {
        var path = Path.Combine(RepositoryLayout.BackendRoot, pathRelativeToBackend);
        var xml = XDocument.Load(path);

        List<string> Includes(string element) =>
            [.. xml.Descendants(element).Select(e => (string?)e.Attribute("Include")).OfType<string>()];

        // Include paths are written with '\'; on Linux that is not a separator, so normalise first.
        var projects = Includes("ProjectReference")
            .Select(p => Path.GetFileNameWithoutExtension(p.Replace('\\', '/')))
            .ToList();

        return new ProjectFile(
            Path.GetFileNameWithoutExtension(path),
            projects,
            Includes("PackageReference"),
            Includes("FrameworkReference"));
    }
}
