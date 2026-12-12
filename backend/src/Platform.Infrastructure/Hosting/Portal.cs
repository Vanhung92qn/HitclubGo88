using Microsoft.Extensions.Configuration;

namespace Platform.Infrastructure.Hosting;

/// <summary>
/// The portal a process serves: one brand's deployment — its own client build, domain, PostgreSQL, accounts and ledger
/// (docs/cong/README.md §1). Configured as <c>Platform:Portal</c>; unset, it is <see cref="Original"/>, the portal every stack
/// and database from before portals belongs to. The database says which portal it belongs to (<see cref="Persistence.PortalStamp"/>):
/// a process of another portal refuses to run on it.
/// </summary>
/// <remarks>
/// The name is what the stamp's CHECK accepts (V570): a lower-case letter, then lower-case letters or digits, 2 to 32 characters —
/// <c>sunwin</c>, <c>hitclub</c>, <c>go88</c>. Anything else stops the process at startup, before it opens a connection.
/// </remarks>
public sealed class Portal
{
    public const string ConfigurationKey = "Platform:Portal";

    /// <summary>The first portal: every stack and every database from before portals is its.</summary>
    public const string Original = "sunwin";

    public const int LeastLength = 2;
    public const int MostLength = 32;

    private Portal(string name) => Name = name;

    /// <summary>Lower-case letters and digits, starting with a letter.</summary>
    public string Name { get; }

    /// <summary>Whether a database from before portals may be this portal's: only the original portal's.</summary>
    public bool OwnsThePortallessDatabase => Name == Original;

    /// <exception cref="InvalidOperationException">The value is not a portal's name.</exception>
    public static Portal Parse(string? configured)
    {
        if (configured is null || configured.Length == 0)
        {
            return new Portal(Original);
        }

        if (!IsName(configured))
        {
            throw new InvalidOperationException(
                $"{ConfigurationKey} '{configured}' is invalid: a portal's name is a lower-case letter, then lower-case letters or digits, "
                + $"{LeastLength} to {MostLength} characters. Refusing to start.");
        }

        return new Portal(configured);
    }

    /// <inheritdoc cref="Parse"/>
    public static Portal From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return Parse(configuration[ConfigurationKey]);
    }

    /// <summary>A portal's name, as the stamp's CHECK reads it (V570).</summary>
    public static bool IsName(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length is < LeastLength or > MostLength || value[0] is < 'a' or > 'z')
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9')))
            {
                return false;
            }
        }

        return true;
    }

    public override string ToString() => Name;
}
