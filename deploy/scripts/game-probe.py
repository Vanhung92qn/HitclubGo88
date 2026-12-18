#!/usr/bin/env python3
"""The rollout's last step, judged (deploy/scripts/game-probe.sh, called by rollout.sh once verify-revision.sh has said
that what runs is this checkout): does every game MOVE? "The stack runs this checkout" is not "the game runs": a host
that never took its lease, a round nobody follows, a closed game whose rounds go on are all healthy containers at the
right revision.

    game-probe.py tries                         how many looks a game gets before it fails (one a second)
    game-probe.py most                          the seconds game-probe.sh looks at the most (MOST_WALL_SECONDS)
    game-probe.py pending <looks file>          the games whose word is not final yet, on one line; on stderr, a line
                                                for a game that has just begun to be looked at again
    game-probe.py verdict <project> <looks>     one line a game, what it saw; exit 0 when every game passes, else 1 —
                                                with what state the stack is in and what the operator does; "out" after
                                                it: game-probe.sh's time ran out, and what still waits is judged now
    game-probe.py stopped <project> <why>       the same closing words for a probe that could not ask at all; exit 1

The looks file, written by game-probe.sh: game <TAB> exit code of `game-status <game>` <TAB> the line it printed <TAB>
the first line of its error stream <TAB> what the database says hosts the game ("tables", or "lease"; a line without
this field is a lease-driven game's) <TAB> the worker's container as `docker inspect` told it once in that round of looks:
"<status> <RestartCount> <StartedAt>", "gone - -" (no such container), "unknown - -" (any other failure, a timeout among
them); a line without the worker's field says nothing of it — one line a look, in the order they were taken; and last,
"#worker <TAB> <state>": the worker inspected once more after the last look.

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
  - an OPEN game moves: its newest round takes bets, or last moved less than STALE_AFTER_SECONDS ago — a LIVE game (its
    rounds in game.live_bet_round: game-status gives it a "cadence", and no other game one) less than twice the 95th
    percentile of its own rounds' wait in that state (closed: the Dealer's result; settled or voided: the next round),
    never less than STALE_AFTER_SECONDS, and STALE_AFTER_SECONDS when fewer than CADENCE_LEAST_ROUNDS settled rounds say
    the rhythm. A round whose own schedule lets it stand longer says so — game-status's round.deadline_in_seconds, Aviator's
    flight alone: closed for as long as the bird flies, until its ends_at (a full flight, fixed at the open) — and may stand until
    that deadline and STALE_AFTER_SECONDS more; past it, it stood still. A live game whose round stood still longer than that while the worker — where its feed runs — is younger
    than LIVE_FEED_WINDOW_SECONDS (by the answer's clock) is waited for, not failed: the feed may not have its Dealer's
    frames yet. A worker that had restarted on its own (RestartCount above 0) gets no such wait;
  - a CLOSED game is paused on purpose, and passes — unless game-status says the host that drives it does not know the
    switch (switch_unknown_to_driver true: a round opened after the switch was closed). `false` passes. `null`, or no
    such field at all (an older worker), is "cannot tell yet", NEVER "false": the probe looks again for as long as
    game-status itself says it takes (tell_after_seconds, read from the answer — not a number of this script) and a
    margin, then passes saying that it cannot tell. With no tell_after_seconds in the answer there is nothing to wait
    by: it passes at once, and says so.
What fails is looked at again, a second apart, RETRY_LOOKS times before it fails for good: a lease just handed over, a
round between two. Two things fail at once, whatever the game: the worker's container not running (or not there), and a
worker that restarted while the probe looked (its RestartCount or StartedAt no longer the first known look's, or the last
inspect's after the looks) — no wait hides a worker that restarts again and again. An inspect that failed otherwise says
nothing of the worker: it fails nothing, and opens no window. And no wait is longer than the probe's: MOST_SECONDS after the
first answer (by the answers' clock), or after MOST_LOOKS looks, or MOST_WALL_SECONDS of game-probe.sh's own time, a game
whose word is not final fails — but one that cannot tell yet whether its driver honours its switch passes SAYING so, as
when the wait game-status asked for is over.

The worker's exit codes and the way a field is read — by its name, one not there read as None — are game_status.py's.
Nothing here undoes anything: the probe says, and stops the rollout's command with a failure.

Standard library only."""
import math
import pathlib
import re
import sys
from datetime import datetime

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
# A live game is held to its own Dealer's rhythm: twice the 95th percentile of the wait its newest round is in — the same
# "twice the longest gap" as STALE_AFTER_SECONDS — read from at least this many settled rounds (2026-11-26: Roulette C5, 435,
# waits 58 s closed at its 95th percentile, Live Tài Xỉu 29 s; the one number of 30 s failed a deploy on 435's).
CADENCE_TIMES = 2
CADENCE_LEAST_ROUNDS = 20
# A live game's rounds come through the worker's relay client; one started anew may be without its Dealer's frames for a
# while — its lock, its first full read — so a live game that stood still while the worker is younger than this is waited
# for. Past it, the game is judged as any other.
LIVE_FEED_WINDOW_SECONDS = 240
# The whole probe's wait: no game is looked at past MOST_SECONDS after the first answer (the answers' clock, the database's),
# nor past MOST_LOOKS looks — for answers whose clock says nothing; a look takes a second at the least.
MOST_SECONDS = 300
MOST_LOOKS = 330
# And in real time, the whole step's (game-probe.sh's own clock, from its start: the asks of the database, every look, and
# looks that time out with no answer to read a clock from): past it the script looks no more, and the verdict judges what
# still waits as the probe's wait ran out.
MOST_WALL_SECONDS = 360
# The looks added to tell_after_seconds: the answer changes at an instant of the database's clock, the look after it is
# the first that can read it, and the command takes its own time to start.
TELL_MARGIN_LOOKS = 3
# What `timeout` answers for a command it ended (game-probe.sh gives each look a bounded time).
TIMED_OUT = 124

# STALE: an open game whose newest round stood still past its threshold — BAD, but for a live game while the worker is young.
GOOD, CANNOT_TELL, BAD, STALE = "good", "cannot tell", "bad", "stale"
PASS, FAIL, PENDING = "pass", "fail", "pending"


def seconds(value):
    return "%.1f s" % value if isinstance(value, (int, float)) and not isinstance(value, bool) else "an unknown time"


def is_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool)


INSTANT = re.compile(r"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(\.\d+)?(Z|[+-]\d\d:\d\d)$")


def instant(text):
    """Seconds since the epoch of an RFC 3339 instant — an answer's "at", docker's StartedAt to the nanosecond — or None."""
    match = INSTANT.match(text) if isinstance(text, str) else None
    if match is None:
        return None
    whole = datetime.fromisoformat(match.group(1) + ("+00:00" if match.group(3) == "Z" else match.group(3))).timestamp()
    return whole + (float("0" + match.group(2)) if match.group(2) else 0.0)


def stale_limit(document, state):
    """(seconds, words) a newest round in this state may stand still: its game's rhythm (rhythm_limit) — or longer, when the round
    says its own schedule lets it stand longer (game-status's round.deadline_in_seconds: Aviator's flight, until its ends_at, the end
    of a full flight): until that deadline and STALE_AFTER_SECONDS more. Past it, it stood still as any other. An answer without the
    field (an older worker) is judged by the rhythm alone."""
    limit, words = rhythm_limit(document, state)
    round_ = at(document, "round")
    deadline = round_.get("deadline_in_seconds") if isinstance(round_, dict) else None
    age = round_.get("age_seconds") if isinstance(round_, dict) else None
    if state == "open" or not is_number(deadline) or not is_number(age):
        return limit, words
    own = age + deadline + STALE_AFTER_SECONDS
    if own <= limit:
        return limit, words
    return own, " (its own schedule: a deadline %s after it last moved, and %d s more)" % (seconds(age + deadline), STALE_AFTER_SECONDS)


def rhythm_limit(document, state):
    """(seconds, words) of the game's rhythm for a newest round in this state. A live game's: twice its own settled rounds' 95th
    percentile of that wait, never under STALE_AFTER_SECONDS. Every other game's, a state with no rhythm and a live game whose
    rhythm too few rounds say: STALE_AFTER_SECONDS."""
    cadence = at(document, "cadence")
    if not isinstance(cadence, dict):
        return STALE_AFTER_SECONDS, ""
    rounds = cadence.get("rounds")
    usual = cadence.get({"closed": "closed_seconds", "settled": "settled_seconds", "voided": "settled_seconds"}.get(state, ""))
    if not is_number(usual):
        return STALE_AFTER_SECONDS, ""
    if not is_number(rounds) or rounds < CADENCE_LEAST_ROUNDS:
        return STALE_AFTER_SECONDS, " (a live game: %s settled rounds are too few to say its own rhythm)" % rounds
    twice = CADENCE_TIMES * usual
    if twice < STALE_AFTER_SECONDS:
        return STALE_AFTER_SECONDS, " (a live game: the floor — twice its %d settled rounds' 95th percentile %s, %.1f s, is less)" % (
            rounds, state, usual)
    return twice, " (a live game: twice its %d settled rounds' 95th percentile %s, %.1f s)" % (rounds, state, usual)


def threshold(limit):
    """A threshold as it is compared: whole seconds as such (30), else to a tenth (116.8)."""
    return "%d" % limit if float(limit).is_integer() else "%.1f" % limit


# The words of the worker's line that are no state of a container: game-probe.sh could not inspect it — "gone", docker says
# there is no such container (it is not running: that fails); "unknown", anything else (a daemon that did not answer in time):
# nothing is known of the worker at that look, which fails nothing, compares nothing, and opens no window.
GONE, UNKNOWN = "gone", "unknown"


def worker_of(field):
    """The worker's container as a look's line tells it — {"status", "restarts", "started"} — or None for a line without it."""
    parts = field.split() if isinstance(field, str) else []
    if not parts:
        return None
    restarts = parts[1] if len(parts) > 1 else ""
    return {"status": parts[0], "restarts": int(restarts) if restarts.isdigit() else None, "started": parts[2] if len(parts) > 2 else None}


def worker_trouble(worker, baseline):
    """What fails a look at once, whatever the game: the worker's container not running (or not there), or one that restarted
    while the probe looked — its RestartCount or StartedAt not the first known look's. None when there is nothing to say."""
    if worker is None or worker["status"] == UNKNOWN:
        return None
    if worker["status"] == GONE:
        return "the worker's container is not there (docker inspect: no such container)"
    if worker["status"] != "running":
        return "the worker's container is not running (docker inspect says %s)" % worker["status"]
    if baseline is not None and (worker["restarts"], worker["started"]) != (baseline["restarts"], baseline["started"]):
        return "the worker restarted while the probe looked (RestartCount %s then %s, started at %s then %s)" % (
            baseline["restarts"], worker["restarts"], baseline["started"], worker["started"])
    return None


def feed_age(document, worker):
    """The worker's age at this look when a live game standing still may be its feed still coming up — the game has a cadence (its
    rounds are the live ones), the worker runs and never restarted on its own, and it started less than LIVE_FEED_WINDOW_SECONDS
    before the answer's instant — else None."""
    if worker is None or worker["status"] != "running" or not isinstance(at(document, "cadence"), dict) or worker["restarts"] != 0:
        return None
    started, now = instant(worker["started"]), instant(at(document, "at"))
    if started is None or now is None:
        return None
    age = now - started
    return age if 0 <= age < LIVE_FEED_WINDOW_SECONDS else None


def ran_out(document, start, number):
    """Why the probe has no more time for a game at its number-th look, or None: past MOST_SECONDS after the probe's first answer
    by the answers' clock, or past MOST_LOOKS looks."""
    if number > MOST_LOOKS:
        return "after %d looks" % MOST_LOOKS
    now = instant(at(document, "at")) if isinstance(document, dict) else None
    if start is not None and now is not None and now - start >= MOST_SECONDS:
        return "%d s after its first answer, by the database's clock" % MOST_SECONDS
    return None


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
    """(GOOD | CANNOT_TELL | BAD | STALE, what was seen, tell_after_seconds or None) of one look — STALE: an open game whose
    newest round stood still past its threshold (stale_limit), a BAD look but for a live game while the worker is young.
    hosted_by_tables: the database says the game is one hosted by its tables (game.card_game) — never inferred from what
    the answer lacks."""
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
        hosted = "no lease drives it — a game hosted by its tables or played spin by spin (the database says so: game.card_game, game.poker_level, game.slot_pool)"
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
        limit, rhythm = stale_limit(document, round_.get("status"))
        young = is_number(age) and age < limit
        if round_.get("status") != "open" and not young:
            return STALE, "open and driven by %s, and its newest %s: no round has followed in %s s%s" % (holder, told, threshold(limit), rhythm), None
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
    """{game: [(exit code, document, first line of stderr, hosted by its tables, served by sessions, worker)]} in the order the
    games were first looked at. The fourth is true only when the look's line says "tables" (the fifth, "sessions"): a line
    without the field says "lease". The sixth is the worker as that round of looks inspected it (worker_of); None for a
    line without it."""
    games = {}
    for line in pathlib.Path(path).read_text(encoding="utf-8").splitlines():
        fields = line.split("\t")
        if len(fields) < 2 or not fields[0] or fields[0].startswith("#"):
            continue
        code = int(fields[1]) if fields[1].strip().lstrip("-").isdigit() else None
        games.setdefault(fields[0], []).append((code, read_json(fields[2]) if len(fields) > 2 else None, fields[3].strip() if len(fields) > 3 else "",
                                                len(fields) > 4 and fields[4].strip() == "tables",
                                                len(fields) > 4 and fields[4].strip() == "sessions",
                                                worker_of(fields[5]) if len(fields) > 5 else None))
    return games


def read_frame(path):
    """(start, baseline) of a looks file: the instant of its first answer that tells one — what MOST_SECONDS counts from —
    and the worker of its first look that knows it (not UNKNOWN) — what a restart is told against."""
    start = baseline = None
    for line in pathlib.Path(path).read_text(encoding="utf-8").splitlines():
        fields = line.split("\t")
        if len(fields) < 2 or not fields[0] or fields[0].startswith("#"):
            continue
        if start is None and len(fields) > 2:
            start = instant(at(read_json(fields[2]), "at"))
        known = worker_of(fields[5]) if len(fields) > 5 else None
        if baseline is None and known is not None and known["status"] != UNKNOWN:
            baseline = known
    return start, baseline


def read_last_worker(path):
    """The worker as game-probe.sh inspected it once more after its last look (the line "#worker<TAB><state>"), or None."""
    last = None
    for line in pathlib.Path(path).read_text(encoding="utf-8").splitlines():
        fields = line.split("\t")
        if fields[0] == "#worker" and len(fields) > 1:
            last = worker_of(fields[1])
    return last


def decide(looks, start=None, baseline=None):
    """(PASS | FAIL | PENDING, what to say, note) of a game after these looks. note: a line for the look that has just
    begun a wait, or None. start: the probe's first instant (read_frame), what its wait is counted from; baseline: the worker
    as the probe first inspected it, what a restart is told against."""
    bad = 0
    first_bad = None
    waiting_from = budget = None
    feed_said = False
    state, text, note = PENDING, "", None
    for index, look in enumerate(looks):
        # A look is (exit code, document, error) and, from game-probe.sh, whether the database says tables host the game, or
        # players' sessions serve it, and the worker as that round of looks inspected it.
        kind, seen, tell = classify(*look[:5])
        document, worker = look[1], (look[5] if len(look) > 5 else None)
        number = index + 1
        note = None
        trouble = worker_trouble(worker, baseline)
        if trouble is not None:
            return FAIL, "%s — at look %d, which saw: %s" % (trouble, number, seen), None
        if kind == GOOD:
            return PASS, seen + ("" if number == 1 else " — at look %d (before it: %s)" % (number, first_bad or "it could not be told")), None
        out = ran_out(document, start, number)
        if out is not None:
            if kind == CANNOT_TELL:
                # As when the wait game-status asked for is over: a pause that cannot be told yet passes, SAID.
                return PASS, ("%s — CANNOT TELL YET whether that host honours the switch: the probe's wait ran out %s, before it could. Look again "
                              "by hand before trusting the pause" % (seen, out)), None
            return FAIL, "%s — the probe's wait ran out %s, its word not final" % (seen, out), None
        if kind == STALE:
            age = feed_age(document, worker)
            if age is not None:
                first_bad = first_bad or seen
                if not feed_said:
                    note = ("%s — the worker, where a live game's feed runs, started %.0f s ago: its Dealer's frames may not be there yet; "
                            "waiting until the worker is %d s old" % (seen, age, LIVE_FEED_WINDOW_SECONDS))
                    feed_said = True
                state, text = PENDING, seen
                continue
            kind = BAD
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
    start, baseline = read_frame(path)
    for game, looks in read_looks(path).items():
        state, _, note = decide(looks, start, baseline)
        if state == PENDING:
            waiting.append(game)
            if note:
                sys.stderr.write("game-probe: game %s %s\n" % (game, note) if note.startswith(("is ", "moves")) else "game-probe: game %s: %s\n" % (game, note))
    print(" ".join(waiting))
    return 0


def at_the_end(looks, start, baseline):
    """decide() for a game whose looks are all there will be — game-probe.sh's own time (MOST_WALL_SECONDS) ran out: one whose
    last look cannot tell passes SAYING so, as when its wait is over; any other whose word is not final fails."""
    state, text, _ = decide(looks, start, baseline)
    if state != PENDING or not looks:
        return state, text
    kind, seen, _ = classify(*looks[-1][:5])
    if kind == CANNOT_TELL:
        return PASS, ("%s — CANNOT TELL YET whether that host honours the switch: the probe's %d s ran out before it could. Look again by hand "
                      "before trusting the pause" % (seen, MOST_WALL_SECONDS))
    return FAIL, "%s — the probe's %d s ran out, its word not final" % (text or seen, MOST_WALL_SECONDS)


def verdict(project, path, ran_out_of_time=False):
    """The probe's word on every game, and exit 1 when one does not move — or when the worker, inspected once more after the
    last look (the "#worker" line), restarted or stopped since the first. ran_out_of_time: game-probe.sh stopped looking at
    MOST_WALL_SECONDS, and what still waits is judged now (at_the_end)."""
    games = read_looks(path)
    start, baseline = read_frame(path)
    failed = []
    for game, looks in games.items():
        state, text = at_the_end(looks, start, baseline) if ran_out_of_time else decide(looks, start, baseline)[:2]
        if state == PASS:
            print("game-probe: game %s %s" % (game, text))
        else:
            failed.append(game)
            sys.stderr.write("game-probe: FAIL game %s does not move — %s\n" % (game, text or "it was never looked at"))
    if not games:
        sys.stderr.write("game-probe: FAIL no game was looked at\n")
    trouble = worker_trouble(read_last_worker(path), baseline)
    if trouble is not None:
        sys.stderr.write("game-probe: FAIL %s: %s — at the probe's last look at it, after its games\n" % (project, trouble))
    if failed or not games or trouble is not None:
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
    if arguments == ["most"]:
        print(MOST_WALL_SECONDS)
        return 0
    if len(arguments) == 2 and arguments[0] == "pending":
        return pending(arguments[1])
    if len(arguments) == 3 and arguments[0] == "verdict":
        return verdict(arguments[1], arguments[2])
    if len(arguments) == 4 and arguments[0] == "verdict" and arguments[3] == "out":
        return verdict(arguments[1], arguments[2], ran_out_of_time=True)
    if len(arguments) == 3 and arguments[0] == "stopped":
        return stopped(arguments[1], arguments[2])
    sys.stderr.write("usage: game-probe.py tries | most | pending <looks file> | verdict <project> <looks file> [out] | stopped <project> <why>\n")
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
