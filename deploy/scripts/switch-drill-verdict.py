#!/usr/bin/env python3
"""The verdict of the operator's switch drill (deploy/scripts/switch-drill.sh; docs/VAN-HANH.md "Tạm dừng một game",
docs/THIET-KE-P5.md §4.14): what the drill wrote down of a game closed and opened again, judged — one line a check
(ok / FAIL), then PASS or FAIL. Every instant it compares is the DATABASE's: the worker's answers carry it ("at",
"changed_at"), and the rounds are read with the clock of the statement that read them. How long a docker exec took on
the day decides nothing here.

    switch-drill-verdict.py judge <report directory>   the verdict; exit 0 on PASS, 1 on FAIL
    switch-drill-verdict.py field <path>               one JSON document on stdin: the field at that dotted path
                                                       (round.sid, rounds.-1.betMs), nothing when it is not there
    switch-drill-verdict.py watched <sid>              a rounds document on stdin: exit 0 once round <sid> has ended
                                                       and been looked past for a round and a half, else 1
    switch-drill-verdict.py told <report directory>    the self-test's: exit 0 when game-status said, at every look
                                                       that found a round opened after the close, that the driver
                                                       does not know the switch

The worker's answers are read by the NAME of each field, and a field this script has never heard of is passed over: the
commands gain fields (review P5.6 rounds 4 and 5 gave them switch_unknown_to_driver — true, false, or null for "cannot
tell yet" —, tell_after_seconds and a warning).

What a drill leaves in its directory:
  looks.tsv     phase <TAB> exit code <TAB> the line `game-status` printed — phases before, wait, closed, opened, after
  rounds.tsv    label <TAB> {"nowMs", "rounds": [{sid, status, betMs, payMs, opensAtMs, closesAtMs, closedAtMs, settledAtMs,
                voidedAtMs}]} — labels before (the newest round), met (as the switch was closed), closed (each look while
                closed), at-open (just before the switch is opened), opened (once a round later than those has opened)
  NAME.out / .err / .exit for the commands close, close-again, open, unknown-game, unknown-command
  met.sid, unknown-game.rows, top-before.txt, top-after.txt
"""
import collections
import json
import pathlib
import sys

# The worker's exit codes, named, and how a field of its answers is read: game_status.py, beside this script — the one
# place for both, whoever loaded this (a command line, a test). Imported without leaving a __pycache__ in the checkout.
sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from game_status import COULD_NOT_RUN, DONE, UNKNOWN_COMMAND, UNKNOWN_GAME, at, milliseconds, read_json  # noqa: E402,F401

# RoundDriver.PausedPoll: how often the driver of a closed game asks to open a round again (the same test holds it to the
# driver's source). Opened, a game has its round at the driver's next ask: one poll, and the turn that carries it. Two
# polls is a driver that missed one.
PAUSED_POLL_MS = 1000
OPEN_WITHIN_POLLS = 2
# How long a closed game is looked at once the round it was closed under is paid: a round and a half of its own length.
LENGTHS_WATCHED = 1.5
# game-status tells a lease's held_seconds to a tenth of a second: the instant it counts from, worked back from two
# looks, differs by no more than that rounding twice over.
STAMP_ROUNDING_MS = 200
# The names the drill gives: who closed, and who tried again.
BY = "switch-drill"
OPEN, CLOSED, SETTLED, VOIDED, VOIDING = 1, 2, 3, 4, 5
LIVE = ("open", "closed", "voiding")
NOT_REACHED = "the drill did not get that far"

Verdict = collections.namedtuple("Verdict", "lines failed")


class Report:
    """A drill's directory, read once: what is not there is None, never a guess."""

    def __init__(self, directory):
        self.directory = pathlib.Path(directory)
        self.looks = []
        for line in self.text("looks.tsv").splitlines():
            phase, _, rest = line.partition("\t")
            code, _, answer = rest.partition("\t")
            self.looks.append((phase, int(code) if code.strip().lstrip("-").isdigit() else None, read_json(answer)))
        self.rounds = []
        for line in self.text("rounds.tsv").splitlines():
            label, _, document = line.partition("\t")
            self.rounds.append((label, read_json(document)))

    def text(self, name):
        try:
            return (self.directory / name).read_text(encoding="utf-8")
        except OSError:
            return ""

    def command(self, name):
        """(exit code, the document it printed, its stdout as text) of a command; (None, None, "") when it never ran."""
        code = self.text(name + ".exit").strip()
        out = self.text(name + ".out")
        return (int(code) if code.lstrip("-").isdigit() else None), read_json(out), out

    def last_rounds(self, label):
        documents = [document for name, document in self.rounds if name == label and isinstance(document, dict)]
        return documents[-1] if documents else None

    def answered(self, *phases):
        return [document for phase, code, document in self.looks if phase in phases and code == DONE and isinstance(document, dict)]


def row_of(document, sid):
    return next((row for row in (at(document, "rounds") or []) if row.get("sid") == sid), None)


def seconds(ms):
    return "%.1f s" % (ms / 1000)


def judge(directory):
    report = Report(directory)
    lines = []

    def check(passed, name, detail):
        lines.append("%s %s: %s" % ("ok  " if passed else "FAIL", name, detail))

    # --- before -----------------------------------------------------------------------------------------------------
    first = next(((code, document) for phase, code, document in report.looks if phase == "before"), None)
    before = first[1] if first and first[0] == DONE and isinstance(first[1], dict) else None
    newest = at(report.last_rounds("before"), "rounds.-1")
    if before is None:
        check(False, "before the drill the game ran", "game-status gave no answer (exit %s)" % (first[0] if first else "none: " + NOT_REACHED))
    else:
        status, age = at(before, "round.status"), at(before, "round.age_seconds")
        length = (newest["betMs"] + newest["payMs"]) / 1000 if newest else None
        moving = status in LIVE or (status is not None and age is not None and length is not None and age < length)
        check(at(before, "switch.open") is True and at(before, "lease.held") is True and moving, "before the drill the game ran",
              "its switch %s, its lease %s, its newest round #%s %s for %s s (a round ended for less than its own length, %s s, is young)" % (
                  "open" if at(before, "switch.open") is True else "CLOSED by %s" % at(before, "switch.changed_by"),
                  "held by %s" % at(before, "lease.holder_host") if at(before, "lease.held") is True else "NOT held",
                  at(before, "round.sid"), status, age, "?" if length is None else "%g" % length))

    # --- the close --------------------------------------------------------------------------------------------------
    met_sid = report.text("met.sid").strip()
    met_sid = int(met_sid) if met_sid.isdigit() else None
    met = row_of(report.last_rounds("met"), met_sid)
    code, close, _ = report.command("close")
    closed_at = milliseconds(at(close, "after.changed_at"))
    if code is None:
        check(False, "the switch was closed while a round took bets", NOT_REACHED)
    else:
        in_betting = met is not None and closed_at is not None and met["opensAtMs"] <= closed_at < met["closesAtMs"]
        check(code == DONE and at(close, "changed") is True and at(close, "before.open") is True and at(close, "after.open") is False
              and at(close, "after.changed_by") == BY and in_betting, "the switch was closed while a round took bets",
              "game-switch close exit %s, changed %s, open %s -> %s by %s; round #%s %s" % (
                  code, json.dumps(at(close, "changed")), json.dumps(at(close, "before.open")), json.dumps(at(close, "after.open")),
                  at(close, "after.changed_by"), met_sid,
                  "is not on record" if met is None or closed_at is None
                  else "had %s of betting left" % seconds(met["closesAtMs"] - closed_at) if in_betting
                  else "took no bets then (%s after its close time)" % seconds(closed_at - met["closesAtMs"])))

    # --- the round it met ------------------------------------------------------------------------------------------------
    at_open = report.last_rounds("at-open")
    ended = row_of(at_open, met_sid) or row_of(report.last_rounds("closed"), met_sid)
    seen = [at(document, "round.status") for document in report.answered("closed", "opened") if at(document, "round.sid") == met_sid]
    if ended is None:
        check(False, "the round it met was played to its end", NOT_REACHED)
    else:
        whole = (ended["status"] == SETTLED and ended.get("closedAtMs") is not None and ended["closedAtMs"] >= ended["closesAtMs"]
                 and ended.get("settledAtMs") is not None and ended.get("voidedAtMs") is None)
        # As the looks saw it: open, closed, settled, each once and in that order — never frozen, never voided, never back.
        order = [status for index, status in enumerate(seen) if index == 0 or status != seen[index - 1]]
        in_order = order == [status for status in ("open", "closed", "settled") if status in order]
        check(whole and in_order, "the round it met was played to its end",
              "under the closed switch round #%s was %s: closed %s, settled %s, voided %s; seen %s" % (
                  met_sid, {OPEN: "still open", CLOSED: "closed and not settled", SETTLED: "closed, then settled", VOIDED: "VOIDED",
                            VOIDING: "frozen to be voided"}.get(ended["status"], ended["status"]),
                  "never" if ended.get("closedAtMs") is None else "%s its close time" % (
                      "at" if ended["closedAtMs"] >= ended["closesAtMs"] else "%d ms BEFORE" % (ended["closesAtMs"] - ended["closedAtMs"])),
                  "never" if ended.get("settledAtMs") is None else seconds(ended["settledAtMs"] - ended["closedAtMs"]) + " later",
                  "never" if ended.get("voidedAtMs") is None else "yes", " -> ".join(order) or "at no look"))

    # --- no round while closed ---------------------------------------------------------------------------------------------
    mine = row_of(at_open, met_sid)
    if at_open is None or mine is None:
        check(False, "no round opens while closed", NOT_REACHED)
    else:
        later = [row for row in at_open["rounds"] if row["sid"] > met_sid]
        length = mine["betMs"] + mine["payMs"]
        needed = LENGTHS_WATCHED * length
        looked = None if mine.get("closedAtMs") is None else at_open["nowMs"] - (mine["closedAtMs"] + mine["payMs"])
        if later:
            detail = "round #%s opened %s after the switch was closed (%d round(s) opened under it)" % (
                later[0]["sid"], "?" if closed_at is None else seconds(later[0]["opensAtMs"] - closed_at), len(later))
        elif looked is None:
            detail = "round #%s had not ended when the drill stopped looking" % met_sid
        else:
            detail = "round #%s stayed the newest for %s past the end of its paying time (a round and a half of its own %s: %s)" % (
                met_sid, seconds(looked), seconds(length), seconds(needed))
        check(not later and looked is not None and looked >= needed, "no round opens while closed", detail)

    # --- what the worker itself says of the host that drives ------------------------------------------------------------------
    # switch_unknown_to_driver has THREE values, and a closed game on a stack whose host knows the switch goes through two
    # of them: null — cannot tell yet, no round could have been due since the close — then false, once a round was due
    # and none came: whoever drives honours the switch. true is a host that does not: a round opened after the close, and
    # is live or could still be followed by another. A field that is not there (a worker of before it) is "cannot tell".
    said = [(milliseconds(at(document, "at")), at(document, "switch_unknown_to_driver"), document) for document in report.answered("closed")]
    told_by_close, promised = at(close, "switch_unknown_to_driver"), at(close, "tell_after_seconds")
    promised = promised if isinstance(promised, (int, float)) and not isinstance(promised, bool) else None
    # No round could have been due before this: the round it met, paid. And from this on game-status can tell: what
    # `game-switch close` itself promised (tell_after_seconds — that schedule, and a driver's turn).
    may_open = None if mine is None or mine.get("closedAtMs") is None else mine["closedAtMs"] + mine["payMs"]
    can_tell = None if promised is None or closed_at is None else closed_at + promised * 1000
    if not said:
        for name in ("game-status never said the driver ignores the switch", "game-status said it could not tell until a round was due",
                     "game-status came to say the driver honours the switch"):
            check(False, name, NOT_REACHED)
    else:
        ignoring = [(instant, document) for instant, value, document in said if value is True]
        check(not ignoring and told_by_close is not True, "game-status never said the driver ignores the switch",
              "switch_unknown_to_driver was true at %d of the %d looks while closed%s%s" % (
                  len(ignoring), len(said),
                  "" if not ignoring else ", first %s after the close (round #%s)" % (
                      "?" if ignoring[0][0] is None or closed_at is None else seconds(ignoring[0][0] - closed_at), at(ignoring[0][1], "round.sid")),
                  "; game-switch close itself said so" if told_by_close is True else ""))
        early = [value for instant, value, _ in said if may_open is not None and instant is not None and instant < may_open]
        check(bool(early) and all(value is None for value in early), "game-status said it could not tell until a round was due",
              NOT_REACHED + ": the round it met never ended" if may_open is None
              else "at the %d looks before round #%s was paid (no round could have been due) switch_unknown_to_driver was %s" % (
                  len(early), met_sid, ", ".join(sorted({json.dumps(value) for value in early})) or "never asked"))
        late = [value for instant, value, _ in said if can_tell is not None and instant is not None and instant >= can_tell]
        check(bool(late) and all(value is False for value in late), "game-status came to say the driver honours the switch",
              "game-switch close did not say after how long game-status can tell (tell_after_seconds)" if can_tell is None
              else "at the %d looks %s s or more after the close (what the close said it takes) switch_unknown_to_driver was %s" % (
                  len(late), "%g" % promised, ", ".join(sorted({json.dumps(value) for value in late})) or "never asked"))

    # --- the lease ---------------------------------------------------------------------------------------------------------
    # Kept: one holder, holding it since the same instant (its stamp: what game-status' held_seconds counts from), held at
    # every look. Not "one epoch": a holder that asks again for the lease it has — its first answer lost — moves the epoch
    # and keeps the stamp (TaiXiuRoundStore.TryAcquireLeaseAsync). Where no stamp is told, the epoch stands in for it.
    during = [(phase, code, document) for phase, code, document in report.looks if phase in ("before", "wait", "closed", "opened")]
    leases = [(at(document, "lease"), milliseconds(at(document, "at"))) if code == DONE and isinstance(document, dict) else (None, None)
              for _, code, document in during]
    if not any(phase == "closed" for phase, _, _ in during) or not any(phase == "opened" for phase, _, _ in during):
        check(False, "the lease was kept all along", NOT_REACHED if before is None or at(before, "lease.held") is True
              else "nobody held it before the drill; " + NOT_REACHED)
    else:
        held = [(lease, instant) for lease, instant in leases if isinstance(lease, dict)]
        holders = sorted({str(lease.get("holder_host")) for lease, _ in held})
        epochs = sorted({lease.get("epoch") for lease, _ in held}, key=str)
        stamps = [instant - lease["held_seconds"] * 1000 for lease, instant in held
                  if isinstance(lease.get("held_seconds"), (int, float)) and instant is not None]
        # held_seconds is told to a tenth of a second: two looks at one stamp differ by that rounding, a lease taken anew
        # by the time since it was last taken.
        one_stamp = len(stamps) == len(held) and max(stamps) - min(stamps) <= STAMP_ROUNDING_MS if stamps else len(epochs) == 1
        lost = sum(1 for lease, _ in leases if not isinstance(lease, dict) or lease.get("held") is not True
                   or not isinstance(lease.get("expires_in_seconds"), (int, float)) or lease["expires_in_seconds"] <= 0)
        check(len(holders) == 1 and one_stamp and lost == 0, "the lease was kept all along",
              "%d looks from before the close to the round after the open: held by %s, %s, epoch %s; at %d of them it was not held, had run out, or the look went unanswered" % (
                  len(leases), " / ".join(holders) or "nobody",
                  "since one instant" if one_stamp else "TAKEN ANEW meanwhile (its stamp moved by %s)" % (seconds(max(stamps) - min(stamps)) if stamps else "?"),
                  " -> ".join(str(epoch) for epoch in epochs), lost))

    # --- the second close --------------------------------------------------------------------------------------------------
    code, again, _ = report.command("close-again")
    if code is None:
        check(False, "a second close, by another name, changed nothing", NOT_REACHED)
    else:
        row = at(close, "after")
        check(code == DONE and at(again, "changed") is False and isinstance(row, dict) and at(again, "before") == row and at(again, "after") == row,
              "a second close, by another name, changed nothing",
              "exit %s, changed %s; the row after it: closed by %s at %s; after the first close: by %s at %s" % (
                  code, json.dumps(at(again, "changed")), at(again, "after.changed_by"), at(again, "after.changed_at"),
                  at(row, "changed_by"), at(row, "changed_at")))

    # --- the open ----------------------------------------------------------------------------------------------------------
    code, opened, _ = report.command("open")
    opened_at = milliseconds(at(opened, "after.changed_at"))
    if code is None:
        check(False, "the switch was opened", NOT_REACHED)
    else:
        check(code == DONE and at(opened, "changed") is True and at(opened, "before.open") is False and at(opened, "after.open") is True,
              "the switch was opened", "game-switch open exit %s, changed %s, open %s -> %s" % (
                  code, json.dumps(at(opened, "changed")), json.dumps(at(opened, "before.open")), json.dumps(at(opened, "after.open"))))

    after_open = report.last_rounds("opened")
    if after_open is None or at_open is None or not at_open.get("rounds"):
        check(False, "once open, the next round opened as soon as it could", NOT_REACHED)
    else:
        last = max(at_open["rounds"], key=lambda row: row["sid"])
        # As the database has it NOW: a round still open when the switch was opened has ended since.
        last = row_of(after_open, last["sid"]) or last
        new = sorted((row for row in after_open["rounds"] if row["sid"] > last["sid"]), key=lambda row: row["sid"])
        within = OPEN_WITHIN_POLLS * PAUSED_POLL_MS
        if not new:
            passed, detail = False, "no round later than #%s had opened when the drill stopped waiting" % last["sid"]
        elif opened_at is None or last.get("closedAtMs") is None:
            passed, detail = False, "round #%s opened, and when it could have cannot be told: %s" % (
                new[0]["sid"], "the switch's opening is not on record" if opened_at is None else "round #%s never ended" % last["sid"])
        else:
            # A round may open once the switch is open AND the round before it is paid: the later of the two.
            free = max(opened_at, last["closedAtMs"] + last["payMs"])
            late = new[0]["opensAtMs"] - free
            passed = new[0]["sid"] == last["sid"] + 1 and late <= within
            detail = "round #%s (after #%s) opened %d ms after %s; the driver of a closed game asks once every %d ms: within %d ms" % (
                new[0]["sid"], last["sid"], late, "the switch was opened" if free == opened_at else "round #%s was paid" % last["sid"],
                PAUSED_POLL_MS, within)
        check(passed, "once open, the next round opened as soon as it could", detail)

    # --- what the worker refuses ---------------------------------------------------------------------------------------------
    code, _, out = report.command("unknown-game")
    rows = report.text("unknown-game.rows").strip()
    if code is None:
        check(False, "a game that does not exist", NOT_REACHED)
    else:
        check(code == UNKNOWN_GAME and not out.strip() and rows == "0", "a game that does not exist",
              "game-status exit %s (unknown game: %d), %s on stdout, %s row(s) of it in game.game_switch afterwards" % (
                  code, UNKNOWN_GAME, "nothing" if not out.strip() else "an answer", rows or "?"))
    code, _, out = report.command("unknown-command")
    top = [len([line for line in report.text(name).splitlines() if line.strip()]) for name in ("top-before.txt", "top-after.txt")]
    if code is None:
        check(False, "a word that is no command", NOT_REACHED)
    else:
        check(code == UNKNOWN_COMMAND and not out.strip() and top[0] > 0 and top[0] == top[1], "a word that is no command",
              "exit %s (unknown command: %d), %s on stdout; processes in the worker's container %d before, %d after" % (
                  code, UNKNOWN_COMMAND, "nothing" if not out.strip() else "an answer", top[0] - 1, top[1] - 1))

    # --- afterwards ----------------------------------------------------------------------------------------------------------
    last_look = next(((code, document) for phase, code, document in reversed(report.looks) if phase == "after"), None)
    if last_look is None or last_look[0] != DONE or not isinstance(last_look[1], dict):
        check(False, "afterwards the switch is open", "game-status gave no answer once the drill was over (exit %s): LOOK AT IT BY HAND"
              % (last_look[0] if last_look else "none"))
    else:
        row = at(last_look[1], "switch") or {}
        check(row.get("open") is True, "afterwards the switch is open",
              "open, by %s at %s" % (row.get("changed_by"), row.get("changed_at")) if row.get("open") is True
              else "it is closed by %s at %s (%s): staging's game opens no round until it is opened" % (
                  row.get("changed_by"), row.get("changed_at"), row.get("note")))

    failed = sum(1 for line in lines if line.startswith("FAIL "))
    # As load-verdict.py --failed-exactly knows a verdict's last line: "PASS|FAIL <name> (<kind>): <n> checks". C2: the owner's
    # decision this switch is (docs/THIET-KE-P5.md §4.14).
    lines.append("%s C2 (switch-drill): %d checks" % ("FAIL" if failed else "PASS", len(lines)))
    return Verdict(lines, failed)


def watched(document, sid):
    """Whether the look at a closed game may end: round `sid` has ended, and LENGTHS_WATCHED of its own length have passed
    since its paying time did."""
    row = row_of(document, sid)
    if row is None or row["status"] not in (SETTLED, VOIDED) or row.get("closedAtMs") is None:
        return False
    return document["nowMs"] >= row["closedAtMs"] + row["payMs"] + LENGTHS_WATCHED * (row["betMs"] + row["payMs"])


def told(directory):
    """(whether, what was found): for the drill's self-test — a host that does NOT know the switch. From the first look
    that finds a round opened after the close on, game-status must say switch_unknown_to_driver at EVERY look while
    closed — an old host that keeps driving shows true at each — and there must be such a look."""
    report = Report(directory)
    met = report.text("met.sid").strip()
    if not met.isdigit():
        return False, "the drill met no round: nothing to hold game-status to"
    after = [at(document, "switch_unknown_to_driver") for document in report.answered("closed")
             if isinstance(at(document, "round.sid"), int) and at(document, "round.sid") > int(met)]
    if not after:
        return False, "no look while closed found a round later than #%s: nothing to hold game-status to" % met
    if any(value is not True for value in after):
        return False, "%d of the %d looks that found a round later than #%s did not say switch_unknown_to_driver (they said %s)" % (
            sum(1 for value in after if value is not True), len(after), met, ", ".join(sorted({json.dumps(value) for value in after if value is not True})))
    return True, "each of the %d looks that found a round later than #%s said switch_unknown_to_driver" % (len(after), met)


def main(arguments):
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", newline="\n")
    if len(arguments) == 2 and arguments[0] == "judge":
        verdict = judge(arguments[1])
        print("\n".join(verdict.lines))
        return 1 if verdict.failed else 0
    if len(arguments) == 2 and arguments[0] == "told":
        passed, found = told(arguments[1])
        print(found)
        return 0 if passed else 1
    if len(arguments) == 2 and arguments[0] in ("field", "watched"):
        try:
            document = json.loads(sys.stdin.read())
        except ValueError:
            print("switch-drill-verdict: what it was given is no JSON document", file=sys.stderr)
            return 2
        if arguments[0] == "watched":
            return 0 if arguments[1].isdigit() and watched(document, int(arguments[1])) else 1
        value = at(document, arguments[1])
        print("" if value is None else json.dumps(value) if isinstance(value, (bool, dict, list)) else value)
        return 0
    print(__doc__.split("\n\n")[1], file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
