using Microsoft.EntityFrameworkCore;

namespace Platform.Infrastructure.Persistence;

/// <summary>
/// The platform's single PostgreSQL database. Modules are separated by schema, never by database:
/// PostgreSQL cannot commit one transaction across databases, and the money path depends on that.
/// </summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options);
