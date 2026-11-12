namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Supplies the current Sunwin access token (the <c>user_token</c>), which several providers reuse to mint their own
/// gateway tokens — e.g. the C5 provider exchanges it at <c>get-token</c> for a StreamingTP agent token. The monitor's seed
/// store implements this (it re-reads the token as the relogin refreshes it), so a provider always sees a fresh token.
/// </summary>
public interface IAccessTokenSource
{
    string? AccessToken { get; }
}
