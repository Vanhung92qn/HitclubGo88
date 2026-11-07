namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Configuration section <c>Live</c> (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.2, Pha A). The seed values here are secrets: on the
/// VPS they come from the .env alone, never the repo (CLAUDE.md §1). The broker is OFF unless <see cref="Enabled"/> — a host
/// with no seed does nothing.
/// </summary>
public sealed class LiveOptions
{
    public const string SectionName = "Live";

    /// <summary>The worker's token broker runs only when this is set. Off by default: no seed, nothing to keep.</summary>
    public bool Enabled { get; set; }

    public SunwinOptions Sunwin { get; set; } = new();

    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        Sunwin.Validate();
    }

    /// <summary>The Sunwin account session the broker keeps (Tài Xỉu Live 305, Xóc Đĩa Live 306).</summary>
    public sealed class SunwinOptions
    {
        /// <summary>The auth API's base, verified from the old tool and the ACS config: <c>https://api100.azhkthg1.net</c>.</summary>
        public string AuthApiBaseUrl { get; set; } = "https://api100.azhkthg1.net";

        /// <summary>The <c>Origin</c>/<c>Referer</c> the upstream expects — it changes with the TLD (sunwin.airforce today).</summary>
        public string WebOrigin { get; set; } = "https://web.sunwin.airforce";

        /// <summary>SECRET (seed from .env): the long-lived refresh token captured at a browser login.</summary>
        public string RefreshToken { get; set; } = "";

        /// <summary>SECRET (seed from .env): the device id that login was bound to.</summary>
        public string DeviceId { get; set; } = "";

        /// <summary>The platform id the client sends on auth and auth-stream (4, verified from the client source).</summary>
        public int PlatformId { get; set; } = 4;

        /// <summary>How often the access token is refreshed. Well inside its ~30-minute upstream lifetime.</summary>
        public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromMinutes(25);

        /// <summary>The games whose Nanocosmos video ticket the broker keeps (305 Tài Xỉu, 306 Xóc Đĩa).</summary>
        public int[] VideoGameIds { get; set; } = [305, 306];

        /// <summary>How long before a video ticket's assumed expiry the broker renews it (overlap, no gap on the wire).</summary>
        public TimeSpan VideoTokenLifetime { get; set; } = TimeSpan.FromMinutes(25);

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(RefreshToken))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:RefreshToken is required when {SectionName}:Enabled is true.");
            }

            if (string.IsNullOrWhiteSpace(DeviceId))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:DeviceId is required when {SectionName}:Enabled is true.");
            }

            if (!Uri.TryCreate(AuthApiBaseUrl, UriKind.Absolute, out _))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:AuthApiBaseUrl must be an absolute URL (was '{AuthApiBaseUrl}').");
            }

            if (RefreshInterval < TimeSpan.FromMinutes(1) || RefreshInterval > TimeSpan.FromMinutes(29))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:RefreshInterval must be between 1 and 29 minutes (was {RefreshInterval}).");
            }

            if (VideoTokenLifetime < TimeSpan.FromMinutes(1) || VideoTokenLifetime > TimeSpan.FromMinutes(29))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:VideoTokenLifetime must be between 1 and 29 minutes (was {VideoTokenLifetime}).");
            }
        }
    }
}
