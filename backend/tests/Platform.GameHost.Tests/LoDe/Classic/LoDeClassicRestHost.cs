using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// What the tests of Lô Đề 302's REST are answered by: the calls on a host of their own, and the socket access tokens they are asked
/// with. Shared by the wire tests and Nuôi số's, so that both ask the one pipeline Program.cs composes.
/// </summary>
internal static class LoDeClassicRestHost
{
    /// <summary>The calls on a host of their own: what Program.cs gives them, the host's clock <paramref name="clock"/>, no driver.</summary>
    public static async Task<WebApplication> StartAsync(TestDatabase db, IIdentityService identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services
            .AddMetrics()
            .AddSingleton(db.App)
            .AddSingleton(db.Ledger)
            .AddSingleton<ILedgerAccounts>(db.Ledger)
            .AddSingleton(identity)
            .AddSingleton(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId))
            .AddSingleton(clock)
            .AddSingleton<RealtimeMetrics>()
            .AddSingleton<DatabaseGate>()
            .AddSingleton<DatabaseWork>()
            .AddSingleton<LoDeDrawStore>()
            .AddSingleton<LoDeHistoryStore>()
            .AddSingleton<LoDeClassicStore>()
            .AddSingleton<IGameSwitches>(new GameSwitchStore(db.App))
            .AddSingleton(LoDeClassicOptions.Production);

        var app = builder.Build();
        app.MapLoDeClassicRest();
        await app.StartAsync(cancellationToken);
        return app;
    }
}

/// <summary>Socket access tokens "tk_&lt;player&gt;", each a session of the player as TaiXiuWorld names it.</summary>
internal sealed class TokenIdentity : IIdentityService
{
    private readonly ConcurrentDictionary<string, Session> _sessions = new();

    public string TokenOf(TestPlayer player)
    {
        var token = $"tk_{player.Id.ToString(CultureInfo.InvariantCulture)}";
        _sessions[token] = new Session(player.Id, player.LoginId, $"user{player.Id}", $"name{player.Id}");
        return token;
    }

    public Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken) =>
        Task.FromResult(_sessions.TryGetValue(signature, out var session) ? session : null);

    public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken) => throw new NotSupportedException();
}
