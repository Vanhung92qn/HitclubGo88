using Platform.Infrastructure.Games.HouseFund;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Maintenance;
using Platform.Infrastructure.MoneyAdjustments;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Retention;
using Platform.Infrastructure.Tables;
using Platform.Worker;

// The one-shot commands: each run once in this container (docker exec), beside the worker that serves. Their names are what
// the image says it has (backend/Dockerfile, label platform.worker.commands — the end-to-end harness asks a worker only
// for a command it lists); tools/test_worker_commands.py holds the label to this table and the blocks' commands (*WorkerModule.cs).
Dictionary<string, Func<string[], Task<int>>> commands = new(StringComparer.Ordinal)
{
    // The end-to-end harness's ledger transfer (docs/THIET-KE-P4.md §7, V15), by e2e/run.sh.
    [E2eTransferCommand.Name] = E2eTransferCommand.RunAsync,
    // One reconciliation on demand, by deploy/scripts/load.sh after a load run (docs/THIET-KE-P5.md §7, V5–V7 and V16).
    [ReconcileCommand.Name] = ReconcileCommand.RunAsync,
    // The operator's catch-up: one run allowed 100 minutes, kept, when the round checks' windows reach back further than a run every 5
    // minutes reads (step M5c) — by a person, from docs/VAN-HANH.md.
    [ReconcileCatchUpCommand.Name] = ReconcileCatchUpCommand.RunAsync,
    // The harness's players on production, marked as test accounts (review P5.6, C-10), by e2e/run.sh.
    [E2eMarkTestAccountCommand.Name] = E2eMarkTestAccountCommand.RunAsync,
    // An operator provisions an account (the sign-up path, chosen grant) while public sign-up is closed on the private
    // sandbox — by a person, from docs/VAN-HANH.md.
    [CreateAccountCommand.Name] = CreateAccountCommand.RunAsync,
    // An operator provisions bot players (kind = 2) up to a target count — by a person, from docs/VAN-HANH.md.
    [CreateBotsCommand.Name] = CreateBotsCommand.RunAsync,
    // An operator gives every bot (kind = 2) new names that read like real players' — once, before the opening (owner,
    // 2026-10-13) — by a person, from docs/VAN-HANH.md.
    [RenameBotsCommand.Name] = RenameBotsCommand.RunAsync,
    // An operator provisions the crowd's identities (P7c, kind = 3: a name and nothing else) up to a target count, a game's two
    // crowd pools (kind = 3, funded like bots), and changes a game's crowd settings — by a person, from docs/VAN-HANH.md.
    [CreateCrowdCommand.Name] = CreateCrowdCommand.RunAsync,
    [CreateCrowdPoolsCommand.Name] = CreateCrowdPoolsCommand.RunAsync,
    [CrowdSettingsCommand.Name] = CrowdSettingsCommand.RunAsync,
    // A read-only P&L picture of the bots (kind = 2) for reconciliation and a glance — by a person, from docs/VAN-HANH.md.
    [BotReportCommand.Name] = BotReportCommand.RunAsync,
    // The operator's switch of a game — no new round while it is closed (C-2) — by a person, from docs/VAN-HANH.md.
    [GameSwitchCommand.Name] = GameSwitchCommand.RunAsync,
    // How a game stands: its switch, its lease, its newest round — by a person, or a probe after a deploy.
    [GameStatusCommand.Name] = GameStatusCommand.RunAsync,
    // The switch of the serving table-server slot — the deploy's step 2 — by the deploy script, or a person.
    [TablesSwitchCommand.Name] = TablesSwitchCommand.RunAsync,
    // Every table-server slot as the database has it — by the deploy script, or a person.
    [TablesListCommand.Name] = TablesListCommand.RunAsync,
    // An operator's void of a round nobody else will end — quarantined, in doubt, or of a slot taken since — by a person.
    [TablesVoidCommand.Name] = TablesVoidCommand.RunAsync,
    // One fake Dealer round of a live game, where no feed runs and Live:Fake:Allowed says so (docs/THIET-KE-LIVE.md §6.5) — by a person.
    [LiveFakeRoundCommand.Name] = LiveFakeRoundCommand.RunAsync,
    // An operator's void of a live round nothing else will end (its settlement or refund fails every time) — by a person.
    [LiveVoidCommand.Name] = LiveVoidCommand.RunAsync,
    [LiveRelayKeyCommand.Name] = LiveRelayKeyCommand.RunAsync,
    // The pending card rake collected into house_rake — by a person, or a schedule.
    [TablesCollectRakeCommand.Name] = TablesCollectRakeCommand.RunAsync,
    // The delivered outbox messages past the retention deleted now, as the worker's timer does every hour — by a person,
    // from docs/VAN-HANH.md.
    [OutboxPruneCommand.Name] = OutboxPruneCommand.RunAsync,
    // The ledger's compaction: days rolled up, what is over 30 days compacted (docs/THIET-KE-P7B.md) — by a person, or the
    // drill on a restored copy; the daily run is the hosted service below.
    [LedgerCompactCommand.Name] = LedgerCompactCommand.RunAsync,
    // The rows that hold no money past their hold — the Tài Xỉu chat, the Dealers' rounds, the result-page reads — deleted, or a dry
    // run counted (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1) — by a person, first by hand; the daily pass is the hosted service below.
    [DataRetentionCommand.Name] = DataRetentionCommand.RunAsync,
    // What the VPS's nightly maintenance saw — its disk, Docker's images, volumes and build cache — written to report.host_check
    // (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7) — by deploy/scripts/maintenance.sh, its one JSON object on stdin.
    [HostReportCommand.Name] = HostReportCommand.RunAsync,
    // A mail to one player, and the lobby's news published, retracted or listed (docs/HOP-DONG-TAI-KHOAN-SANH.md §3) — by a
    // person, from docs/VAN-HANH.md; later the admin panel, through the same services.
    [LobbyMailCommand.Name] = LobbyMailCommand.RunAsync,
    [LobbyNewsCommand.Name] = LobbyNewsCommand.RunAsync,
    // An operator asks a game's round to pop its jackpot, and reads a jackpot's pool and asks (docs/THIET-KE-HU.md model A —
    // LAB ONLY) — by a person, from docs/VAN-HANH.md.
    [JackpotPopCommand.Name] = JackpotPopCommand.RunAsync,
    [JackpotStatusCommand.Name] = JackpotStatusCommand.RunAsync,
};

// The worker's blocks (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3): a game's commands and services. Made with new, before the host: a command runs
// in a container without it. Their services are added last, in this order; their commands join the table above.
IWorkerModule[] modules = [new ChanWorkerModule(), new SlotsWorkerModule()];
foreach (var command in modules.SelectMany(module => module.Commands))
{
    // Add, never the indexer: a word claimed twice — by two blocks, or by a block and the table above — stops the worker here.
    commands.Add(command.Name, command.RunAsync);
}

var ask = HostArguments.Of(args, commands.Keys);
switch (ask.Kind)
{
    case HostAskKind.HealthCheck:
        return await HealthProbe.RunAsync();
    case HostAskKind.Command:
        // A command makes its own pool, outside the host and its guard: the database must be this portal's first (PortalStamp).
        if (await PortalStamp.RefusalForCommandAsync(new ConfigurationBuilder().AddEnvironmentVariables().Build(), CancellationToken.None) is { } refusal)
        {
            await Console.Error.WriteLineAsync($"Refusing the database, so {ask.Word} did not run: {refusal}");
            return PortalStamp.RefusedExitCode;
        }

        return await commands[ask.Word!](args);
    case HostAskKind.UnknownCommand:
        // Never the host: that is a second worker in this container, beside the one that serves (HostArguments).
        await Console.Error.WriteLineAsync(HostArguments.Refusal(ask.Word!, commands.Keys));
        return HostArguments.UnknownCommand;
    default:
        break;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformDefaults();

builder.Services.AddOutboxRelay(builder.Configuration);
// Delivered messages older than the retention (OutboxPrune:Retention, 24 h) deleted every hour: nothing reads them.
builder.Services.AddOutboxPruning(builder.Configuration);

// ledger.transaction.applied: the balances of the players a transaction touched, published on the cluster bus for the
// game hosts to push (cmd 310, docs/THIET-KE-P4.md §4.6).
builder.Services.AddOutboxHandler<LedgerBalancePublisher>();

builder.Services.AddLedgerReconciliation(builder.Configuration);

// The daily ledger compaction at 04:30 business time (docs/THIET-KE-P7B.md §8): OFF unless Compaction:ScheduleEnabled.
builder.Services.AddLedgerCompaction(builder.Configuration);

// The daily data retention at 05:15 business time (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1, V504): OFF unless Retention:ScheduleEnabled.
builder.Services.AddDataRetention(builder.Configuration);
// The admin's page "Tác vụ nền" (docs/THIET-KE-VONG-DOI-DU-LIEU.md §20, V560): a dry run or a run now of the compaction or the retention,
// ordered on the page, claimed here (FOR UPDATE SKIP LOCKED) and run through the task's own door, written as the admin who ordered it.
builder.Services.AddBackgroundTasks();

// The machine's samples (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15, V515): the files deploy/scripts/host-sample.py leaves every minute in the
// directory deploy/compose.yml mounts read-only, written to report.host_sample for the admin's page "Máy chủ". No directory: idle.
builder.Services.AddHostSampling(builder.Configuration);

// Rounds of the card tables left playing under a closed table, ended every 15 s whatever became of their host
// (docs/THIET-KE-P6.md §5.16) — beside each host's own pass: both are safe at once (DoubtResolverService).
builder.Services.AddCardTableDoubtResolver();
// The admin's orders to void a stuck card round (docs/THIET-KE-ADMIN-GAME-BAI.md §7): the same operator void as tables-void.
builder.Services.AddCardVoidOrders();
// The admin's money adjustments (docs/THIET-KE-NAP-RUT.md §2, V475): the admin host writes the order, the worker moves the coins.
builder.Services.AddMoneyAdjustments();
// The house fund moves (V581, Tài Xỉu MD5 2100): a move written waiting (the admin's page, M4), the worker moves the coins. On every
// database: none waits where no game has a fund.
builder.Services.AddHouseFundMoves();
// The admin's news/mail posting orders and news schedules (docs/HOP-DONG-TAI-KHOAN-SANH.md §3, V480): the admin host writes the
// order, the worker carries it out through the LobbyNews/LobbyMailbox services (News & Mail lane).
builder.Services.AddLobbyPosting();
// The automatic lobby news (V481): retract expired automatic news, publish jackpot news (News & Mail lane, Phase 2b/2d).
builder.Services.AddLobbyAutoNews();
// The mail of a player's finished deposit or withdrawal request (V484): read from the Nạp/Rút lane's table, one mail per request
// (News & Mail lane, Phase 3).
builder.Services.AddLobbyMoneyMail();
// The automatic mails (V487): a welcome to a new account, a paid jackpot share, a big win — each on its own switch, off by default
// (News & Mail lane, Phase 3).
builder.Services.AddLobbyAutoMail(builder.Configuration);
builder.Services.AddIdentityHousekeeping();
// The admin's locks past their time lifted (V541, docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.1).
builder.Services.AddPlayerLockExpiry();
// The maintenance schedule (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23): a game closed and reopened at its window's times through the one
// switch path; while the whole site is in maintenance, the logins of people (kind 1) not on the pass list revoked — never a bot's.
builder.Services.AddMaintenanceWindows();
// The players' Telegram bot (docs/THIET-KE-XAC-MINH-SDT.md §4): long polling, one poller per database (advisory lock). Its token is set on
// the admin's "Bot Telegram" page and sealed with TELEGRAM_BOT_KEY; without the key, or with the bot off, nothing polls (closed).
builder.Services.AddPhoneVerification(builder.Configuration);
builder.Services.AddTelegramPlayerBot();
// The operations alerts (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17, V556): what the admin's pages "Bảo trì" and "Máy chủ" warn of, told on
// Telegram by a bot of its own (never the players'), and healthchecks.io pinged after every round — a worker that stops judging is told by
// healthchecks.io itself. Set on the admin's page "Cảnh báo vận hành"; without TELEGRAM_BOT_KEY nothing is sent (closed).
builder.Services.AddOpsAlerts(builder.Configuration);

// Every bot's login kept alive every half hour — the whole reserve, whichever games are on (docs/THIET-KE-BOT-CHUNG.md §2.1):
// a bot never signs in again, and a login nobody keeps ends within 30 days (V018). The worker is the one process for it.
builder.Services.AddBotLoginKeeping();

// The Live lane's video-ticket broker (docs/THIET-KE-LIVE.md §6.3): one process keeps each live game's video ticket fresh in
// the vault, with the relogin seed's access token. OFF unless Live:Enabled and Live:Video:Enabled. (Live lane.)
builder.Services.AddLiveTokenBroker(builder.Configuration);
// The Live lane's feeds (docs/THIET-KE-LIVE.md §4.2): one process keeps the round mirror (game.live_round) current for the nine
// live games — Sunwin 305/306 and the seven C5 tables — off the relogin's seed.json, each feed isolated from the others; the
// game host settles against it. OFF unless Live:Enabled. (Live lane.)
builder.Services.AddLiveIngestion(builder.Configuration);
// A relay's receiving server (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11): the round mirror, the video tickets and the Volta rows from a relay's
// source instead of the operators. OFF unless Live:Mode is Relay, which refuses the feeds, the broker and a seed. (Live lane.)
builder.Services.AddLiveRelayClient(builder.Configuration);
// Every Sunwin jackpot pop of 305 and 306 the mirror holds, recorded once for the clients' jackpot history (live-core-7). OFF unless
// Live:Enabled. (Live lane.)
builder.Services.AddLiveSunwinPopRecorder(builder.Configuration);
// The C5 live pages' expired agent tickets deleted hourly (docs/THIET-KE-LIVE.md §6.2), whatever Live:Enabled is: the Api issues
// them either way. (Live lane.)
builder.Services.AddLiveAgentTicketSweep();
builder.Services.AddLivestreamChatSweep();
// The blocks' services, last, in their order: the slot games' daily summary (SlotsWorkerModule).
builder.AddModules(modules);

var app = builder.Build();
app.MapPlatformHealth();
app.MapModules(modules);

await app.RunAsync();
return 0;
