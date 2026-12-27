namespace Platform.Protocol.Cc30;

/// <summary>
/// One seat of a cc30 table (and the player's own row): <c>externalId:displayName:avatar:money:…</c> — the shape every cc30
/// client reads a seat in (Sicbo's PlayerWriter3979.ts:22-31, Baccarat's PlayerWriter3971.ts).
/// </summary>
/// <param name="Money">Whole coins: written in hundredths, as the clients multiply by 100.</param>
public readonly record struct Cc30TableSeat(long PlayerId, string DisplayName, string Avatar, long Money);
