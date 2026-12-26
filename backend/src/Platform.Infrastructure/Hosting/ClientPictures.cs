using Microsoft.Extensions.Configuration;

namespace Platform.Infrastructure.Hosting;

/// <summary>
/// Where an admin page keeps the pictures taken of this deployment's own client: one folder a portal, named after it. Code outside the portal
/// layer asks for its folder, never which portal it serves (Platform.Architecture.Tests, PortalNeutralityTests).
/// </summary>
public static class ClientPictures
{
    public static string FolderOf(IConfiguration configuration) => Portal.From(configuration).Name;
}
