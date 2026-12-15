using Platform.Infrastructure.Persistence;

// One-shot container that applies pending EF Core migrations and exits (PlatformMigrator): the base stream alone — no line's stream yet
// (docs/KE-HOACH-TAI-CAU-TRUC.md §2.5; a line's migrator host, step D, gives PlatformMigrator its line's stream).
return await PlatformMigrator.RunAsync(args, []);
