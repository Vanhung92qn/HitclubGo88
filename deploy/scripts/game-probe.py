#!/usr/bin/env python3
"""The rollout's last step, judged (deploy/scripts/game-probe.sh, called by rollout.sh once verify-revision.sh has said
that what runs is this checkout): does every game MOVE? "The stack runs this checkout" is not "the game runs": a host
that never took its lease, a round nobody follows, a closed game whose rounds go on are all healthy containers at the
right revision.

    game-probe.py tries                         how many looks a game gets before it fails (one a second)
    game-probe.py pending <looks file>          the games whose word is not final yet, on one line; on stderr, a line
                                                for a game that has just begun to be looked at again
    game-probe.py verdict <project> <looks>     one line a game, what it saw; exit 0 when every game passes, else 1 —
                                                with what state the stack is in and what the operator does
    game-probe.py stopped <project> <why>       the same closing words for a probe that could not ask at all; exit 1

The looks file, written by game-probe.sh: game <TAB> exit code of `game-status <game>` <TAB> the line it printed <TAB>
the first line of its error stream <TAB> what the database says hosts the game ("tables", or "lease"; a line without
this field is a lease-driven game's) — one line a look, in the order they were taken.

THE RULE, for each game that has a switch row (game.game_switch — the games are asked of the database, never named here):
  - `game-status` answers (exit code DONE);
  - a game HOSTED BY ITS TABLES is not driven by a lease, and is not judged by one: the card games (V013). What says so
    is the database — the game has a row in game.card_game, which game-probe.sh asks beside the list of games — and
    NOTHING the answer of game-status lacks: a lease-driven game whose host never came up has no lease and no round
    either, and that one fails ("nobody drives it"). A card game's rounds are its tables' (game.card_round), which
    game-status does not read. CLOSED, it passes: it starts no round, by the rule of its own hold. OPEN, it passes too,
    SAYING that whether its tables are served is not judged here yet: what "an open card game is healthy" means is
    step P6.6's to add.
  - a game BROUGHT IN AHEAD OF ITS CODE passes, saying so: CLOSED, its lease row there but never taken (epoch 0), and
    no round at all — what a migration that adds a game's switch and lease leaves until the release with its driver
    (2026-10-16: Xóc Đĩa classic, gid 9, V027). Open, or with a round, or with no lease row, it is judged as below.
  - somebody drives: a lease that is held, not on offer, and was taken at least once (epoch >= 1);
  - an OPEN game moves: its newest round takes bets, or last moved less than STALE_AFTER_SECONDS ago;
  - a CLOSED game is paused on purpose, and passes — unless game-status says the host that drives it does not know the
    switch (switch_unknown_to_driver true: a round opened after the switch was closed). `false` passes. `null`, or no
    such field at all (an older worker), is "cannot tell yet", NEVER "false": the probe looks again for as long as
    game-status itself says it takes (tell_after_seconds, read from the answer — not a number of this script) and a
    margin, then passes saying that it cannot tell. With no tell_after_seconds in the answer there is nothing to wait
    by: it passes at once, and says so.
What fails is looked at again, a second apart, RETRY_LOOKS times before it fails for good: a lease just handed over, a
round between two.

The worker's exit codes and the way a field is read — by its name, one not there read as None — are game_status.py's.
Nothing here undoes anything: the probe says, and stops the rollout's command with a failure.

Standard library only."""
import math
import pathlib
import sys

# Beside this script, whoever loaded it; imported without leaving a __pycache__ in a checkout.
sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from game_status import COULD_NOT_RUN, DONE, UNKNOWN_COMMAND, UNKNOWN_GAME, at, read_json  # noqa: E402

# How many more looks, a second apart, a game that fails gets before it fails for good: about ten seconds — a lease
# handed over between two colours, a round between two.
RETRY_LOOKS = 10
# An open game's newest round that takes no bets must have moved (closed, settled, refunded) less than this ago: Tài Xỉu
# settles 9 s after a close and opens the next 15 s after it, so twice the longest gap between two moves.
STALE_AFTER_SECONDS = 30
# The looks added to tell_after_seconds: the answer changes at an instant of the database's clock, the look after it is
# the first that can read it, and the command takes its own time to start.
TELL_MARGIN_LOOKS = 3
# What `timeout` answers for a command it ended (game-probe.sh gives each look a bounded time).
TIMED_OUT = 124

GOOD, CANNOT_TELL, BAD = "good", "cannot tell", "bad"
PASS, FAIL, PENDING = "pass", "fail", "pending"


def seconds(value):
    return "%.1f s" % value if isinstance(value, (int, float)) and not isinstance(value, bool) else "an unknown time"


def exit_meaning(code, error):
    """What an exit code of `docker exec <worker> dotnet Platform.Worker.dll game-status <game>` means."""
    known = {
        UNKNOWN_GAME: "the worker says the game has no switch",
        COULD_NOT_RUN: "the worker could not run the command: the database is out of reach, or the arguments are not its own",
        UNKNOWN_COMMAND: "the worker has no such command: an image of before the game commands",
        1: "docker exec failed, or the command died: is the worker's container running?",
        TIMED_OUT: "it did not answer in the time a look is given",
        125: "docker could not run it", 126: "docker could not run it", 127: "docker could not run it",
    }
    said = known.get(code, "an exit code that is none of the command's own")
    return "game-status exited %s (%s)%s" % (code, said, "; it said: " + error if error else "")


def classify(code, document, error, hosted_by_tables=False, served_by_sessions=False):
    """(GOOD | CANNOT_TELL | BAD, what was seen, tell_after_seconds or None) of one look. hosted_by_tables: the database
    says the game is one hosted by its tables (game.card_game) — never inferred from what the answer lacks."""
    if code != DONE:
        return BAD, exit_meaning(code, error), None
    if not isinstance(document, dict):
        return BAD, "game-status exited %d and printed nothing that is a JSON object" % DONE, None
    is_open = at(document, "switch.open")
    if not isinstance(is_open, bool):
        return BAD, "game-status's answer does not say whether the switch is open (switch.open)", None

    lease = at(document, "lease")
    if served_by_sessions:
        # game.session_game, V180: each player's session is its own row, moved by whichever host; nothing here to look at.
        return GOOD, "is %s: no lease drives it and it has no rounds — each player's session is its own (the database says so: game.session_game)" % (
            "open" if is_open else "closed"), None
    if hosted_by_tables:
        hosted = "no lease drives it — a game hosted by its tables or played spin by spin (the database says so: game.card_game, game.poker_level, game.chan_group, game.slot_pool)"
        if is_open:
            return GOOD, ("is open: %s. Whether it is being SERVED is not judged by this probe yet (that is step P6.6's to add): "
                          "look at its host by hand" % hosted), None
        return GOOD, "is closed: closed by %s at %s; %s —, and a closed game starts no round" % (
            at(document, "switch.changed_by"), at(document, "switch.changed_at"), hosted), None
    if not isinstance(lease, dict):
        return BAD, "nobody drives it: it has no lease", None
    holder = "%s (epoch %s, for %s)" % (lease.get("holder_host") or "a host that gave no name", lease.get("epoch"), seconds(lease.get("held_seconds")))
    epoch = lease.get("epoch")
    if epoch == 0 and not isinstance(epoch, bool) and is_open is False and at(document, "round") is None:
        # Its migration brought it in closed, and no build has driven it yet: it starts no round. Opened like this, it fails.
        return GOOD, ("is closed and not driven yet: closed by %s at %s; its lease was never taken and it has no round — a game "
                      "brought in ahead of its code: it must be driven before it is opened" % (
                          at(document, "switch.changed_by"), at(document, "switch.changed_at"))), None
    if not isinstance(epoch, int) or isinstance(epoch, bool) or epoch < 1:
        return BAD, "nobody drives it: its lease was never taken (epoch %s)" % epoch, None
    if lease.get("held") is not True:
        return BAD, "nobody drives it: the lease of %s is not held (it ran out, expires_in_seconds %s)" % (holder, lease.get("expires_in_seconds")), None
    if lease.get("offered") is not False:
        return BAD, "its lease is on offer by %s and nobody has taken it: a hand-over that has not finished" % holder, None

    round_ = at(document, "round")
    told = "round #%s %s for %s" % (round_.get("sid"), round_.get("status"), seconds(round_.get("age_seconds"))) if isinstance(round_, dict) else "no round yet"
    if is_open:
        if not isinstance(round_, dict):
            return BAD, "open and driven by %s, and it has no round" % holder, None
        age = round_.get("age_seconds")
        young = isinstance(age, (int, float)) and not isinstance(age, bool) and age < STALE_AFTER_SECONDS
        if round_.get("status") != "open" and not young:
            return BAD, "open and driven by %s, and its newest %s: no round has followed in %d s" % (holder, told, STALE_AFTER_SECONDS), None
        return GOOD, "moves: open, driven by %s, %s" % (holder, told), None

    closed = "closed by %s at %s" % (at(document, "switch.changed_by"), at(document, "switch.changed_at"))
    unknown = document.get("switch_unknown_to_driver")
    if unknown is True:
        return BAD, "%s, and %s: a round opened AFTER the switch was closed — the host that drives it (%s) does not know the switch" % (
            closed, told, holder), None
    if unknown is False:
        return GOOD, "is paused on purpose: %s; driven by %s, which honours the switch (%s)" % (closed, holder, told), None
    # null, or not there at all: cannot tell — never "false".
    tell = document.get("tell_after_seconds")
    tell = float(tell) if isinstance(tell, (int, float)) and not isinstance(tell, bool) and tell >= 0 else None
    return CANNOT_TELL, "is paused: %s; driven by %s (%s)" % (closed, holder, told), tell


def read_looks(path):
    """{game: [(exit code, document, first line of stderr, hosted by its tables)]} in the order the games were first
    looked at. The fourth is true only when the look's line says "tables": a line without the field says "lease"."""
    games = {}
    for line in pathlib.Path(path).read_text(encoding="utf-8").splitlines():
        fields = line.split("\t")
        if len(fields) < 2 or not fields[0]:
            continue
        code = int(fields[1]) if fields[1].strip().lstrip("-").isdigit() else None
        games.setdefault(fields[0], []).append((code, read_json(fields[2]) if len(fields) > 2 else None, fields[3].strip() if len(fields) > 3 else "",
                                                len(fields) > 4 and fields[4].strip() == "tables",
                                                len(fields) > 4 and fields[4].strip() == "sessions"))
    return games


def decide(looks):
    """(PASS | FAIL | PENDING, what to say, note) of a game after these looks. note: a line for the look that has just
    begun a wait, or None."""
    bad = 0
    first_bad = None
    waiting_from = budget = None
    state, text, note = PENDING, "", None
    for index, look in enumerate(looks):
        # A look is (exit code, document, error) and, from game-probe.sh, whether the database says tables host the game.
        kind, seen, tell = classify(*look)
        number = index + 1
        note = None
        if kind == GOOD:
            return PASS, seen + ("" if number == 1 else " — at look %d (before it: %s)" % (number, first_bad or "it could not be told")), None
        if kind == BAD:
            bad += 1
            first_bad = first_bad or seen
            if bad > RETRY_LOOKS:
                return FAIL, "%s — at the last of %d looks, a second apart" % (seen, number), None
            if bad == 1:
                note = "%s: looking again, for about %d s" % (seen, RETRY_LOOKS)
            state, text = PENDING, seen
            continue
        if waiting_from is None:
            waiting_from = index
            budget = None if tell is None else int(math.ceil(tell)) + TELL_MARGIN_LOOKS
            if budget is not None:
                note = ("%s — game-status cannot tell yet whether that host honours the switch: looking again for up to %d s (it says it can tell after "
                        "%.1f s)" % (seen, budget, tell))
        if budget is None:
            return PASS, ("%s — CANNOT TELL YET whether that host honours the switch, and game-status does not say after how long it could "
                          "(no tell_after_seconds in its answer): look again by hand before trusting the pause" % seen), None
        if index - waiting_from >= budget:
            return PASS, ("%s — CANNOT TELL YET whether that host honours the switch: game-status still said so after %d looks, a second apart "
                          "— longer than it said it would take. Look again by hand before trusting the pause" % (seen, index - waiting_from + 1)), None
        state, text = PENDING, seen
    return state, text, note


def closing_words(project, games):
    """What state the stack is in when the probe fails, and what the operator does: the probe undoes nothing."""
    worker = "docker exec %s-worker-1 dotnet Platform.Worker.dll" % project
    one = games[0] if games else "<game id>"
    return [
        "game-probe: this was found AFTER everything was rolled out. The stack %s runs this checkout — its migrations applied; the api, the worker, "
        "Caddy and the game host at this revision (verify-revision.sh passed just before) — and NOTHING has been undone, nor will be by itself."
        % project,
        "game-probe: what to do: (1) look again — `%s game-status %s` — and read the game host's log; (2) a game that must stand still meanwhile: "
        "`%s game-switch %s close --by <your name> --note <why>` (and `... open --by <your name>` for one found closed that should run); "
        "(3) to go back: `tools/vps.sh rollback <the commit production ran before>` — its images were not pruned. Deployed through tools/vps.sh, "
        "production's commit stays on record as \"unknown\" until a deploy or a rollback goes through: once the games move, the same "
        "`tools/vps.sh deploy` again recreates nothing, asks this again and records it." % (worker, one, worker, one),
    ]


def pending(path):
    waiting = []
    for game, looks in read_looks(path).items():
        state, _, note = decide(looks)
        if state == PENDING:
            waiting.append(game)
            if note:
                sys.stderr.write("game-probe: game %s %s\n" % (game, note) if note.startswith(("is ", "moves")) else "game-probe: game %s: %s\n" % (game, note))
    print(" ".join(waiting))
    return 0


def verdict(project, path):
    games = read_looks(path)
    failed = []
    for game, looks in games.items():
        state, text, _ = decide(looks)
        if state == PASS:
            print("game-probe: game %s %s" % (game, text))
        else:
            failed.append(game)
            sys.stderr.write("game-probe: FAIL game %s does not move — %s\n" % (game, text or "it was never looked at"))
    if not games:
        sys.stderr.write("game-probe: FAIL no game was looked at\n")
    if failed or not games:
        sys.stderr.write("game-probe: FAIL %s: %d of %d game(s) with a switch do not move (%s)\n" % (project, len(failed), len(games), ", ".join(failed) or "none probed"))
        sys.stderr.write("\n".join(closing_words(project, failed)) + "\n")
        return 1
    print("game-probe: PASS %s: %d game(s) with a switch, each driven and moving — or paused on purpose" % (project, len(games)))
    return 0


def stopped(project, why):
    sys.stderr.write("game-probe: FAIL %s: %s\n" % (project, why))
    sys.stderr.write("\n".join(closing_words(project, [])) + "\n")
    return 1


def main(arguments):
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", newline="\n")
    if arguments == ["tries"]:
        print(1 + RETRY_LOOKS)
        return 0
    if len(arguments) == 2 and arguments[0] == "pending":
        return pending(arguments[1])
    if len(arguments) == 3 and arguments[0] == "verdict":
        return verdict(arguments[1], arguments[2])
    if len(arguments) == 3 and arguments[0] == "stopped":
        return stopped(arguments[1], arguments[2])
    sys.stderr.write("usage: game-probe.py tries | pending <looks file> | verdict <project> <looks file> | stopped <project> <why>\n")
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
