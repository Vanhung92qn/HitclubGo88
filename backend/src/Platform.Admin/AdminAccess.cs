namespace Platform.Admin;

/// <summary>Who may call an admin endpoint, and whether it writes (B9, docs/THIET-KE-VONG-DOI-DU-LIEU.md §22).</summary>
public enum AdminLevel
{
    /// <summary>No session asked: the login alone (it opens the session, so no CSRF token exists yet).</summary>
    Open,

    /// <summary>Any admin signed in; a read, so no CSRF token.</summary>
    Read,

    /// <summary>Any admin signed in, with the session's CSRF token.</summary>
    Write,

    /// <summary>A superadmin signed in; a read, so no CSRF token.</summary>
    SuperadminRead,

    /// <summary>A superadmin signed in, with the session's CSRF token.</summary>
    SuperadminWrite,
}

/// <summary>When an admin endpoint asks a fresh TOTP code before it writes (B6, docs/THIET-KE-VONG-DOI-DU-LIEU.md §19).</summary>
public enum AdminStepUp
{
    /// <summary>Never.</summary>
    Never,

    /// <summary>On every request: 403 <c>step_up_required</c> to a session without a step-up, before the body is read.</summary>
    Always,

    /// <summary>
    /// On some requests, by what they ask (a large amount, some actions): the endpoint's own condition, proved by its own tests
    /// (StepUpEndpointTests, BackgroundTaskEndpointTests).
    /// </summary>
    Sometimes,
}

/// <summary>
/// What an admin endpoint declares it asks of its caller (B9): its <see cref="AdminLevel"/> and its <see cref="AdminStepUp"/>. A
/// declaration guards nothing — the handler checks the session, the role, the CSRF token and the step-up itself, as before —, but every
/// endpoint under /api/admin must carry exactly one, and AdminAccessTests sends each endpoint the requests its declaration says it
/// refuses: an endpoint that declares nothing, or that answers otherwise than it declares, fails the build.
/// </summary>
public sealed record AdminAccess(AdminLevel Level, AdminStepUp StepUp);

/// <summary>The declaration of an admin endpoint's access, where it is mapped.</summary>
public static class AdminAccessExtensions
{
    /// <summary>The endpoint declares <paramref name="level"/>, and when it asks a fresh TOTP code (never, unless said).</summary>
    public static RouteHandlerBuilder Access(this RouteHandlerBuilder builder, AdminLevel level, AdminStepUp stepUp = AdminStepUp.Never)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new AdminAccess(level, stepUp));
    }
}
