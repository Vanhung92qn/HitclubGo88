"""The one-shot commands of Platform.Worker — reconcile, reconcile-catch-up, e2e-transfer, e2e-mark-test-account, game-switch, game-status,
tables-switch, tables-list, tables-void, live-fake-round, live-void, live-relay-key, tables-collect-rake, create-account,
create-bots, rename-bots, create-crowd, create-crowd-pools, crowd-settings, bot-report, outbox-prune, ledger-compact, data-retention, host-report,
lobby-mail, lobby-news, jackpot-pop, jackpot-status, promo-budget-fund —
are named in four places that no compiler holds to each other (review P5.6, C-10):

  the worker's own table        backend/src/Platform.Worker/Program.cs and its blocks' (*WorkerModule.cs), and the Name of each
                                command's class
  what its image says it has    backend/Dockerfile, the worker stage: LABEL platform.worker.commands="..."
  what the harness asks it      e2e/run.sh: only a command the image lists (worker_has), run by `docker exec`
  what the scripts ask          deploy/scripts/*.sh: `docker exec <worker> dotnet Platform.Worker.dll <command>` (the load
                                tooling, the rollout's probe, the nightly maintenance's host-report)
  what an operator is told      docs/VAN-HANH.md: the same line, for the commands a PERSON runs (game-switch, game-status,
                                tables-switch, tables-list, tables-void, live-fake-round, live-void, live-relay-key,
                                tables-collect-rake, reconcile-catch-up, create-account, create-bots, rename-bots, create-crowd, create-crowd-pools,
                                crowd-settings, bot-report, outbox-prune, ledger-compact, data-retention, lobby-mail, lobby-news,
                                jackpot-pop, jackpot-status, promo-budget-fund)

A worker of before C-10 took any first word it did not know for "start the worker" — a second worker in production's
container. The label is how a caller knows what it may ask; a label that names a command the worker has not, or misses
one it has, is found here, in the tests of the commit that wrote it, and not by a harness run on production."""
import pathlib
import re
import unittest

REPO = pathlib.Path(__file__).resolve().parent.parent
WORKER = REPO / "backend" / "src" / "Platform.Worker"
LABEL = "platform.worker.commands"
ASKED = re.compile(r"dotnet Platform\.Worker\.dll\s+(\S+)")
# The operator's commands (review P5.6, C-2): a person runs them, from the runbook's own lines — and, since the rollout's
# probe (game-probe.sh) and the switch drill (switch-drill.sh), two scripts do.
OPERATOR = {"game-switch", "game-status", "tables-switch", "tables-list", "tables-void", "tables-collect-rake", "create-account", "create-bots", "bot-report",
            "rename-bots", "create-crowd", "create-crowd-pools", "crowd-settings", "outbox-prune", "ledger-compact", "lobby-mail", "lobby-news", "jackpot-pop",
            "jackpot-status", "live-fake-round", "live-void", "live-relay-key", "data-retention", "reconcile-catch-up", "promo-budget-fund"}
# The ONE word a script asks a worker for on purpose that no worker has: the switch drill's proof — on staging, of the
# worker of the checkout it runs on — that a word that is no command is refused and starts nothing (C-10). Named here
# with the script that may ask it; any other word that is no command, or this one anywhere else, fails below.
REFUSED_ON_PURPOSE = {"no-such-command": ["switch-drill.sh"]}


def image_commands():
    """The words of the worker image's label, as the Dockerfile's worker stage sets it."""
    text = (REPO / "backend" / "Dockerfile").read_text(encoding="utf-8")
    stages = re.split(r"(?m)^(?=FROM )", text)
    labelled = [stage for stage in stages if LABEL in stage]
    assert len(labelled) == 1 and labelled[0].startswith("FROM runtime AS worker\n"), "the label is the worker stage's, and no other's"
    lines = re.findall(r'(?m)^LABEL %s="([^"]*)"$' % re.escape(LABEL), labelled[0])
    assert len(lines) == 1, "one LABEL line, its value between double quotes"
    return lines[0].split(" ")


def worker_table():
    """{command name: class} of the table Program.cs dispatches from — its own entries and its blocks' commands (step B4 of
    docs/KE-HOACH-TAI-CAU-TRUC.md) — each name read from its class."""
    program = (WORKER / "Program.cs").read_text(encoding="utf-8")
    entries = re.findall(r"(?m)^\s*\[(\w+)\.Name\] = (\w+)\.RunAsync,$", program)
    # A block's command: new WorkerCommand(X.Name, X.RunAsync), in a block the program lists.
    blocks = sorted(WORKER.glob("*WorkerModule.cs"))
    assert blocks, "the worker's blocks are read: a check that reads none proves nothing"
    for block in blocks:
        assert "new %s()" % block.stem in program, "%s is listed in Program.cs" % block.stem
        entries += re.findall(r"new WorkerCommand\((\w+)\.Name, (\w+)\.RunAsync\)", block.read_text(encoding="utf-8"))
    table = {}
    for key, run in entries:
        assert key == run, "an entry runs the class it is named after: %s.Name, %s.RunAsync" % (key, run)
        name = command_name(key)
        assert name not in table, "%s is named twice in the worker's table" % name
        table[name] = key
    return table


def command_name(command_class):
    source = (WORKER / (command_class + ".cs")).read_text(encoding="utf-8")
    names = re.findall(r'(?m)^\s*public const string Name = "([^"]+)";$', source)
    assert len(names) == 1, "%s.cs says its command's name once" % command_class
    return names[0]


class WorkerCommandsTests(unittest.TestCase):
    def test_the_image_lists_exactly_the_commands_the_worker_has(self):
        listed, table = image_commands(), worker_table()
        self.assertEqual(sorted(table), sorted(listed))
        self.assertEqual(len(set(listed)), len(listed), listed)
        # What a caller compares against (e2e/run.sh: " $commands " == *" $1 "*): plain words, one blank between them.
        for name in listed:
            self.assertRegex(name, r"^[a-z0-9]+(-[a-z0-9]+)*$")
        self.assertEqual(["bot-report", "create-account", "create-bots", "create-crowd", "create-crowd-pools", "crowd-settings",
                          "data-retention", "e2e-mark-test-account", "e2e-transfer", "game-status", "game-switch", "host-report", "jackpot-pop",
                          "jackpot-status",
                          "ledger-compact", "live-fake-round", "live-relay-key", "live-void", "lobby-mail", "lobby-news", "outbox-prune", "promo-budget-fund",
                          "reconcile", "reconcile-catch-up", "rename-bots",
                          "tables-collect-rake", "tables-list", "tables-switch", "tables-void"],
                         sorted(listed))

    def test_every_command_class_of_the_worker_is_in_its_table(self):
        # A command written and never entered would be refused as unknown by the worker that carries it.
        classes = sorted(path.stem for path in WORKER.glob("*Command.cs"))
        self.assertEqual(classes, sorted(worker_table().values()))
        self.assertEqual(29, len(classes))

    def test_a_command_named_again_by_the_code_it_runs_is_named_alike(self):
        # Two classes say these commands' names: the worker's (its table reads it) and the one that words the command's messages and
        # its answer line. One word written twice is held alike here (the adversarial review of data lifecycle step 14).
        for worker_class, other in (("DataRetentionCommand", "Platform.Infrastructure/Retention/RetentionCommand.cs"),
                                    ("HostReportCommand", "Platform.Infrastructure/Maintenance/HostReporting.cs"),
                                    ("ReconcileCatchUpCommand", "Platform.Infrastructure/Reconciliation/CatchUpReconciliation.cs"),
                                    ("PromoBudgetFundCommand", "Platform.Infrastructure/Lobby/PromoBudgetStore.cs")):
            source = (REPO / "backend" / "src" / other).read_text(encoding="utf-8")
            names = re.findall(r'(?m)^\s*public const string Name = "([^"]+)";$', source)
            self.assertEqual([command_name(worker_class)], names, other)

    def test_a_word_the_worker_does_not_know_is_refused_before_the_host_is_built(self):
        # Program.cs: the refusal returns before WebApplication.CreateBuilder — the host — is reached.
        program = (WORKER / "Program.cs").read_text(encoding="utf-8")
        refused = program.index("case HostAskKind.UnknownCommand:")
        self.assertLess(refused, program.index("return HostArguments.UnknownCommand;"))
        self.assertLess(program.index("return HostArguments.UnknownCommand;"), program.index("WebApplication.CreateBuilder(args)"))
        self.assertEqual(1, program.count("WebApplication.CreateBuilder(args)"))

    def test_what_the_scripts_ask_a_worker_for_is_a_command_its_image_lists(self):
        listed = set(image_commands())
        asked = {}
        for script in [REPO / "e2e" / "run.sh", *sorted((REPO / "deploy" / "scripts").glob("*.sh")), REPO / "deploy" / "compose.yml",
                       REPO / "deploy" / "compose.staging.yml"]:
            for word in ASKED.findall(script.read_text(encoding="utf-8")):
                asked.setdefault(word.strip('"\','), []).append(script.name)
        # The drill's word that must be refused: asked by that script alone, and a command of no worker.
        for word, scripts in REFUSED_ON_PURPOSE.items():
            self.assertNotIn(word, listed)
            self.assertEqual(scripts, asked.pop(word, None))
        # Nothing is asked for that the image does not list; and every command is asked for somewhere — by a script,
        # or, the operator's two, by the runbook, in the line a person copies.
        self.assertLessEqual(set(asked), listed, asked)
        runbook = set(ASKED.findall((REPO / "docs" / "VAN-HANH.md").read_text(encoding="utf-8")))
        self.assertEqual(sorted(listed), sorted(set(asked) | (OPERATOR & runbook)), (asked, runbook))

    def test_the_harness_asks_the_image_before_it_asks_the_worker_to_mark(self):
        # The mark is the one command a production worker may not have yet (an image of before C-10): asked for only
        # once the image lists it, and by the very word the label carries.
        harness = (REPO / "e2e" / "run.sh").read_text(encoding="utf-8")
        asks = harness.index("if ! worker_has e2e-mark-test-account; then")
        runs = harness.index('dotnet Platform.Worker.dll e2e-mark-test-account "$1"')
        self.assertLess(asks, runs)
        self.assertIn("e2e-mark-test-account", image_commands())
        self.assertIn('{{index .Config.Labels "%s"}}' % LABEL, harness)


if __name__ == "__main__":
    unittest.main()
