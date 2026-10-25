"""Tests of deploy/scripts/switch-drill-verdict.py: the verdict of the operator's switch drill (deploy/scripts/switch-drill.sh,
docs/VAN-HANH.md "Tạm dừng một game"), judged from the files a drill leaves — every check must fail when what it says is
not so, and fail ALONE: the drill's own self-test (--self-test) holds a mutated game host to exactly three of them.

The files are written here as a clean drill writes them (the shapes copied from the worker's own answers:
GameCommands.cs), each test changing the one thing it is about."""
import datetime
import importlib.util
import json
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPT = REPO / "deploy" / "scripts" / "switch-drill-verdict.py"

spec = importlib.util.spec_from_file_location("switch_drill_verdict", SCRIPT)
verdict = importlib.util.module_from_spec(spec)
spec.loader.exec_module(verdict)

BEFORE = "before the drill the game ran"
CLOSED = "the switch was closed while a round took bets"
PLAYED = "the round it met was played to its end"
NONE_OPENED = "no round opens while closed"
NEVER_TRUE = "game-status never said the driver ignores the switch"
CANNOT_TELL = "game-status said it could not tell until a round was due"
HONOURS = "game-status came to say the driver honours the switch"
LEASE = "the lease was kept all along"
AGAIN = "a second close, by another name, changed nothing"
OPENED = "the switch was opened"
NEXT = "once open, the next round opened as soon as it could"
NO_GAME = "a game that does not exist"
NO_COMMAND = "a word that is no command"
AFTER = "afterwards the switch is open"
ALL = [BEFORE, CLOSED, PLAYED, NONE_OPENED, NEVER_TRUE, CANNOT_TELL, HONOURS, LEASE, AGAIN, OPENED, NEXT, NO_GAME, NO_COMMAND, AFTER]
SUMMARY = "C2 (switch-drill): %d checks" % len(ALL)

# A drill on a game of 50 s of betting and 15 s of paying: round #41 opened at T0 and was met 12 s in.
T0 = 1_791_000_000_000
BET, PAY = 50_000, 15_000
LENGTH = BET + PAY
SID = 41
CLOSE_AT = T0 + 12_300
CLOSED_AT = T0 + BET + 40
SETTLED_AT = CLOSED_AT + 9_020
PAID_AT = CLOSED_AT + PAY
# Looked at for a round and a half past the end of round #41's paying time, and a little more.
AT_OPEN = PAID_AT + LENGTH * 3 // 2 + 2_000
OPEN_AT = AT_OPEN + 600
NEXT_OPENED = OPEN_AT + 700
HOST = "platform-staging-gamehost-blue-1"
# Since when the game's host has held the lease: what game-status counts held_seconds from.
LEASE_SINCE = T0 - 312_400
# What `game-switch close` says of when game-status can tell whether the driver knows the switch: when the next round may
# open by the schedule — round #41's close time and its paying time, while it takes bets — and a driver's turn (2 s).
TELL_AFTER = round((T0 + BET + PAY - CLOSE_AT) / 1000 + 2, 1)
CAN_TELL_AT = CLOSE_AT + int(TELL_AFTER * 1000)


def instant(ms):
    return "%s.%03dZ" % (datetime.datetime.fromtimestamp(ms // 1000, datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S"), ms % 1000)


def switch_row(open_, at, by, note=None):
    return {"open": open_, "changed_at": instant(at), "changed_by": by, "note": note}


def status(at, switch, sid, round_status, age, closes_in=None, epoch=7, held=True, expires=8.7, host=HOST, unknown=False, **more):
    """One answer of game-status, as GameCommands.StatusAsync writes it — and a field this drill has never heard of.
    unknown: switch_unknown_to_driver — True, False, or None for "cannot tell yet"."""
    answer = {"game": 100, "at": instant(at), "switch": switch,
              "lease": {"holder_host": host, "epoch": epoch, "held": held, "offered": False, "held_seconds": round((at - LEASE_SINCE) / 1000, 1),
                        "expires_in_seconds": expires},
              "round": {"sid": sid, "status": round_status, "age_seconds": age, "closes_in_seconds": closes_in},
              "switch_unknown_to_driver": unknown, "a_field_of_a_later_version": {"anything": [1, 2]}}
    if unknown:
        answer["warning"] = "round #%d opened after the switch was closed: the host that drives game 100 does not know the switch" % sid
    return dict(answer, **more)


def round_row(sid, opens, state=1, closed=None, settled=None, voided=None):
    return {"sid": sid, "status": state, "betMs": BET, "payMs": PAY, "opensAtMs": opens, "closesAtMs": opens + BET,
            "closedAtMs": closed, "settledAtMs": settled, "voidedAtMs": voided}


def rounds(now, *rows):
    return {"nowMs": now, "rounds": list(rows)}


OPEN_BEFORE = switch_row(True, T0 - 3_600_000, "migration V012", "Tài Xỉu was live when the switch was added")
SHUT = switch_row(False, CLOSE_AT, "switch-drill", "switch-drill 20261010T091200Z")
OPEN_AGAIN = switch_row(True, OPEN_AT, "switch-drill", "switch-drill 20261010T091200Z: opened again")
MET = round_row(SID, T0)
ENDED = round_row(SID, T0, 3, CLOSED_AT, SETTLED_AT)


class Drill:
    """The files of one drill, in a directory: a clean one, until a test changes a part of it."""

    def __init__(self, directory):
        self.directory = pathlib.Path(directory)
        self.looks = [
            ("before", 0, status(T0 + 10_000, OPEN_BEFORE, SID, "open", 10.0, 40.0)),
            ("wait", 0, status(T0 + 12_000, OPEN_BEFORE, SID, "open", 12.0, 38.0)),
            # Closed: it cannot tell (null) until round #41 is paid and a driver's turn has passed with no round — then false.
            ("closed", 0, status(T0 + 14_000, SHUT, SID, "open", 14.0, 36.0, unknown=None)),
            ("closed", 0, status(CLOSED_AT + 2_000, SHUT, SID, "closed", 2.0, unknown=None)),
            ("closed", 0, status(SETTLED_AT + 3_000, SHUT, SID, "settled", 3.0, unknown=None)),
            ("closed", 0, status(AT_OPEN - 500, SHUT, SID, "settled", (AT_OPEN - 500 - SETTLED_AT) / 1000, unknown=False)),
            ("opened", 0, status(NEXT_OPENED + 300, OPEN_AGAIN, SID + 1, "open", 0.3, 49.7)),
            ("after", 0, status(NEXT_OPENED + 2_000, OPEN_AGAIN, SID + 1, "open", 2.0, 48.0)),
        ]
        self.rounds = [
            ("before", rounds(T0 + 10_000, MET)),
            ("met", rounds(T0 + 12_900, MET)),
            ("closed", rounds(SETTLED_AT + 3_100, ENDED)),
            ("at-open", rounds(AT_OPEN, ENDED)),
            ("opened", rounds(NEXT_OPENED + 200, ENDED, round_row(SID + 1, NEXT_OPENED))),
        ]
        self.commands = {
            "close": (verdict.DONE, {"game": 100, "changed": True, "before": OPEN_BEFORE, "after": SHUT, "switch_unknown_to_driver": None,
                                     "tell_after_seconds": TELL_AFTER}, ""),
            "close-again": (verdict.DONE, {"game": 100, "changed": False, "before": SHUT, "after": SHUT, "switch_unknown_to_driver": False,
                                           "tell_after_seconds": 2.0}, ""),
            "open": (verdict.DONE, {"game": 100, "changed": True, "before": SHUT, "after": OPEN_AGAIN, "switch_unknown_to_driver": False,
                                    "tell_after_seconds": None}, ""),
            "unknown-game": (verdict.UNKNOWN_GAME, None, "game-status: game 32767 has no switch — it is not a game this database knows\n"),
            "unknown-command": (verdict.UNKNOWN_COMMAND, None, "unknown command 'no-such-command': this host has e2e-mark-test-account, "
                                                               "e2e-transfer, game-status, game-switch, reconcile. Nothing was started.\n"),
        }
        # Each document its own: a test changes one, and no other with it.
        # (Through JSON: a deep copy would keep the same row shared by the answers that carry it.)
        self.looks, self.rounds, self.commands = (json.loads(json.dumps(part)) for part in (self.looks, self.rounds, self.commands))
        self.files = {"met.sid": "%d\n" % SID, "unknown-game.rows": "0\n", "top-before.txt": "UID PID CMD\napp 1 dotnet Platform.Worker.dll\n",
                      "top-after.txt": "UID PID CMD\napp 1 dotnet Platform.Worker.dll\n"}

    def write(self):
        shutil.rmtree(self.directory, ignore_errors=True)
        self.directory.mkdir(parents=True)
        (self.directory / "looks.tsv").write_text(
            "".join("%s\t%d\t%s\n" % (phase, code, "" if doc is None else json.dumps(doc, ensure_ascii=False)) for phase, code, doc in self.looks),
            encoding="utf-8", newline="\n")
        (self.directory / "rounds.tsv").write_text("".join("%s\t%s\n" % (label, json.dumps(doc)) for label, doc in self.rounds), encoding="utf-8", newline="\n")
        for name, (code, doc, errors) in self.commands.items():
            (self.directory / (name + ".exit")).write_text("%d\n" % code, newline="\n")
            (self.directory / (name + ".out")).write_text("" if doc is None else json.dumps(doc, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
            (self.directory / (name + ".err")).write_text(errors, encoding="utf-8", newline="\n")
        for name, text in self.files.items():
            (self.directory / name).write_text(text, encoding="utf-8", newline="\n")
        return self.directory

    def look(self, phase, index=0):
        return [doc for name, _, doc in self.looks if name == phase][index]

    def rounds_of(self, label):
        return dict(self.rounds)[label]


def ignored(drill):
    """A drill's files as a game host that opens rounds whatever the switch says leaves them — the self-test's mutation, its
    opening statement without the switch's condition: round #42 opens when round #41's paying time ends, #43 after it — and
    when the switch is opened, #44 as soon as #43 is paid. game-status says so itself from the first look that finds
    round #42 on: the newest round opened after the switch was closed, and is live."""
    second = round_row(SID + 1, PAID_AT + 100, 3, PAID_AT + 100 + BET + 40, PAID_AT + 100 + BET + 9_060)
    third = round_row(SID + 2, second["closedAtMs"] + PAY + 100)
    drill.rounds_of("at-open")["rounds"] += [second, third]
    closed = third["opensAtMs"] + BET + 40
    drill.rounds = [(label, doc) for label, doc in drill.rounds if label != "opened"] + [
        ("opened", rounds(closed + PAY + 400, ENDED, second, dict(third, status=3, closedAtMs=closed, settledAtMs=closed + 9_020),
                          round_row(SID + 3, closed + PAY + 100)))]
    drill.looks[5] = ("closed", 0, status(AT_OPEN - 500, SHUT, SID + 2, "open", 3.0, 47.0, unknown=True))
    drill.looks.insert(5, ("closed", 0, status(PAID_AT + 3_000, SHUT, SID + 1, "open", 2.9, 47.1, unknown=True)))
    drill.looks[7] = ("opened", 0, status(closed + PAY + 300, OPEN_AGAIN, SID + 3, "open", 0.2, 49.8))
    drill.looks[8] = ("after", 0, status(closed + PAY + 2_000, OPEN_AGAIN, SID + 3, "open", 1.9, 48.1))


def moved(look, ms, **fields):
    """A look taken at another instant: its lease held since the same one, and whatever else is said."""
    look.update(at=instant(ms), **fields)
    look["lease"].update(held_seconds=round((ms - LEASE_SINCE) / 1000, 1))


class VerdictCase(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.directory = pathlib.Path(self.tmp, "report")

    def drill(self, change=None):
        """A clean drill's files — written anew each time — with that one change made to them: the directory."""
        drill = Drill(self.directory)
        if change is not None:
            change(drill)
        return drill.write()

    def judge(self, change=None):
        return verdict.judge(self.drill(change))

    def failures(self, change=None):
        # Its checks: the last line is the verdict's summary.
        return [line[5:] for line in self.judge(change).lines[:-1] if line.startswith("FAIL ")]

    def assertFailsExactlyAt(self, change, *checks):
        failed = self.failures(change)
        self.assertEqual(sorted(checks), sorted(check for check in ALL if any(line.startswith(check) for line in failed)), failed)
        self.assertEqual(len(checks), len(failed), failed)


class SwitchDrillVerdictTests(VerdictCase):
    def test_a_clean_drill_passes_every_check_once_and_says_so(self):
        judged = self.judge()
        self.assertFalse(judged.failed, judged.lines)
        checks = [line[5:] for line in judged.lines if line.startswith("ok   ")]
        self.assertEqual(ALL, [next(name for name in ALL if check.startswith(name)) for check in checks])
        self.assertEqual("PASS " + SUMMARY, judged.lines[-1])
        # No check of the verdict begins as another does: --failed-exactly finds each by how it begins.
        for name in ALL:
            self.assertEqual(1, sum(1 for other in ALL if other.startswith(name)), name)
        # Plain ASCII, every line: a verdict is read on a console of any code page.
        self.assertTrue(all(line.isascii() for line in judged.lines), judged.lines)

    def test_a_check_that_fails_fails_the_verdict_and_its_exit_code(self):
        directory = self.drill(lambda drill: drill.commands["close"][1].update(changed=False))
        result = subprocess.run([sys.executable, "-B", str(SCRIPT), "judge", str(directory)], capture_output=True, text=True, encoding="utf-8")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual("FAIL " + SUMMARY, result.stdout.splitlines()[-1])
        clean = subprocess.run([sys.executable, "-B", str(SCRIPT), "judge", str(self.drill())], capture_output=True, text=True, encoding="utf-8")
        self.assertEqual((0, "PASS " + SUMMARY), (clean.returncode, clean.stdout.splitlines()[-1]))
        # The last line is one load-verdict.py --failed-exactly knows for a summary, and passes over.
        lv_spec = importlib.util.spec_from_file_location("load_verdict", REPO / "deploy" / "scripts" / "load-verdict.py")
        load_verdict = importlib.util.module_from_spec(lv_spec)
        lv_spec.loader.exec_module(load_verdict)
        self.assertIsNone(load_verdict.failed_exactly(result.stdout.splitlines(), [CLOSED]))

    # --- before ---------------------------------------------------------------------------------------------------------
    def test_a_game_that_did_not_run_before_the_drill_fails_at_that(self):
        def closed_already(drill):
            drill.look("before")["switch"] = switch_row(False, T0 - 60_000, "somebody")
        self.assertFailsExactlyAt(closed_already, BEFORE)
        self.assertFailsExactlyAt(lambda drill: drill.look("before")["lease"].update(held=False), BEFORE, LEASE)
        self.assertFailsExactlyAt(lambda drill: drill.look("before").update(lease=None), BEFORE, LEASE)
        self.assertFailsExactlyAt(lambda drill: drill.look("before").update(round=None), BEFORE)
        # A round that ended a whole round's length ago is no game that runs; one that ended within it is young.
        old = lambda drill: drill.look("before")["round"].update(status="settled", age_seconds=LENGTH / 1000, closes_in_seconds=None)
        young = lambda drill: drill.look("before")["round"].update(status="settled", age_seconds=LENGTH / 1000 - 0.1, closes_in_seconds=None)
        self.assertFailsExactlyAt(old, BEFORE)
        self.assertEqual([], self.failures(young))
        for live in ("closed", "voiding"):
            self.assertEqual([], self.failures(lambda drill, live=live: drill.look("before")["round"].update(status=live, age_seconds=500.0)))

    def test_a_status_the_worker_could_not_give_is_no_look(self):
        def unanswered(drill):
            drill.looks[0] = ("before", verdict.COULD_NOT_RUN, None)
        self.assertFailsExactlyAt(unanswered, BEFORE, LEASE)

    # --- the close --------------------------------------------------------------------------------------------------------
    def test_a_close_that_changed_nothing_or_did_not_close_fails(self):
        self.assertFailsExactlyAt(lambda drill: drill.commands["close"][1].update(changed=False), CLOSED)
        self.assertFailsExactlyAt(lambda drill: drill.commands["close"][1]["after"].update(open=True), CLOSED, AGAIN)
        self.assertFailsExactlyAt(lambda drill: drill.commands["close"][1]["before"].update(open=False), CLOSED)
        self.assertFailsExactlyAt(lambda drill: drill.commands["close"][1]["after"].update(changed_by="somebody"), CLOSED, AGAIN)

        def refused(drill):
            drill.commands["close"] = (verdict.COULD_NOT_RUN, None, "game-switch could not run")
        # Nothing to hold the second close to, nor game-status' word to the time the close promised.
        self.assertFailsExactlyAt(refused, CLOSED, AGAIN, HONOURS)

    def test_a_close_that_came_once_betting_had_closed_is_no_close_of_a_round_that_took_bets(self):
        def at_(ms):
            return lambda drill: [row.update(changed_at=instant(ms)) for row in (
                drill.commands["close"][1]["after"], drill.commands["close-again"][1]["before"], drill.commands["close-again"][1]["after"])]
        self.assertFailsExactlyAt(at_(T0 + BET), CLOSED)
        self.assertEqual([], self.failures(at_(T0 + BET - 1)))

    # --- the round it met ---------------------------------------------------------------------------------------------------
    def test_a_round_voided_under_the_closed_switch_fails_at_how_it_was_played(self):
        def row(**fields):
            def change(drill):
                for label in ("closed", "at-open", "opened"):
                    drill.rounds_of(label)["rounds"][0].update(fields)
            return change
        self.assertFailsExactlyAt(row(status=4, settledAtMs=None, voidedAtMs=CLOSED_AT + 80), PLAYED)
        # Each of the three alone is not "played to its end": its status, a settlement there is no time of, a refund there is.
        self.assertFailsExactlyAt(row(status=4), PLAYED)
        self.assertFailsExactlyAt(row(status=2, settledAtMs=None), PLAYED)
        self.assertFailsExactlyAt(row(settledAtMs=None), PLAYED)
        self.assertFailsExactlyAt(row(voidedAtMs=CLOSED_AT + 80), PLAYED)
        # Seen frozen at a look, though settled in the end: a round the switch touched.
        self.assertFailsExactlyAt(lambda drill: drill.look("closed", 1)["round"].update(status="voiding"), PLAYED)
        self.assertFailsExactlyAt(lambda drill: drill.look("closed", 2)["round"].update(status="voided"), PLAYED)
        # Or seen going back: settled, then closed.
        self.assertFailsExactlyAt(lambda drill: drill.look("closed", 3)["round"].update(status="closed"), PLAYED)

    def test_a_round_still_live_when_the_drill_stopped_looking_fails_at_how_it_was_played_and_at_the_look(self):
        def never_closed(drill):
            for label in ("closed", "at-open", "opened"):
                drill.rounds_of(label)["rounds"][0].update(status=1, closedAtMs=None, settledAtMs=None)
        # ... and with no end of its paying time, "until a round was due" has no instant either.
        self.assertFailsExactlyAt(never_closed, PLAYED, NONE_OPENED, CANNOT_TELL, NEXT)

    def test_a_round_closed_before_its_time_fails(self):
        def early(drill):
            for label in ("closed", "at-open", "opened"):
                drill.rounds_of(label)["rounds"][0].update(closedAtMs=T0 + BET - 1)
        self.assertFailsExactlyAt(early, PLAYED)

    # --- no round while closed ------------------------------------------------------------------------------------------------
    def test_a_host_that_opens_rounds_whatever_the_switch_says_fails_at_three_checks_as_the_self_test_expects(self):
        failed = self.failures(ignored)
        self.assertEqual([NONE_OPENED, NEVER_TRUE, HONOURS], [next(name for name in ALL if line.startswith(name)) for line in failed], failed)
        self.assertIn("round #42 opened", failed[0])
        self.assertIn("true at 2 of the 5 looks while closed", failed[1])
        self.assertIn("(round #42)", failed[1])
        self.assertIn("switch_unknown_to_driver was true", failed[2])
        # What the self-test asks besides: said at every look that found a round opened after the close.
        self.assertEqual((True, "each of the 2 looks that found a round later than #41 said switch_unknown_to_driver"), verdict.told(self.drill(ignored)))

    def test_the_self_test_holds_game_status_to_every_look_that_found_a_round_opened_after_the_close(self):
        def mutated(change=None):
            def both(drill):
                ignored(drill)
                if change is not None:
                    change(drill)
            return verdict.told(self.drill(both))
        self.assertTrue(mutated()[0])
        # One such look that does not say it — false, "cannot tell", or nothing at all: an operator reading it then would
        # have taken an old host for one that honours the switch.
        self.assertEqual((False, "1 of the 2 looks that found a round later than #41 did not say switch_unknown_to_driver (they said false)"),
                         mutated(lambda drill: drill.looks[5][2].update(switch_unknown_to_driver=False)))
        self.assertEqual((False, "1 of the 2 looks that found a round later than #41 did not say switch_unknown_to_driver (they said null)"),
                         mutated(lambda drill: drill.looks[6][2].update(switch_unknown_to_driver=None)))
        self.assertFalse(mutated(lambda drill: drill.looks[6][2].pop("switch_unknown_to_driver"))[0])
        # The looks at round #41 itself are not asked: nothing had opened after the close yet.
        self.assertTrue(mutated(lambda drill: drill.looks[4][2].update(switch_unknown_to_driver=False))[0])
        # A healthy host — no round after the one it met — or a drill that met none: nothing was shown.
        self.assertEqual((False, "no look while closed found a round later than #41: nothing to hold game-status to"), verdict.told(self.drill()))
        self.assertFalse(verdict.told(self.drill(lambda drill: drill.files.pop("met.sid")))[0])
        told = subprocess.run([sys.executable, "-B", str(SCRIPT), "told", str(self.drill())], capture_output=True, text=True)
        self.assertEqual(1, told.returncode)
        told = subprocess.run([sys.executable, "-B", str(SCRIPT), "told", str(self.drill(ignored))], capture_output=True, text=True)
        self.assertEqual((0, "each of the 2 looks that found a round later than #41 said switch_unknown_to_driver\n"), (told.returncode, told.stdout))

    def test_a_drill_that_did_not_look_for_a_round_and_a_half_proves_nothing_of_it(self):
        enough = PAID_AT + LENGTH * 3 // 2
        self.assertEqual([], self.failures(lambda drill: drill.rounds_of("at-open").update(nowMs=enough)))
        self.assertFailsExactlyAt(lambda drill: drill.rounds_of("at-open").update(nowMs=enough - 1), NONE_OPENED)
        # The length is the round's own: a game of longer rounds is looked at for longer.
        def longer(drill):
            for label in ("met", "closed", "at-open", "opened"):
                drill.rounds_of(label)["rounds"][0].update(payMs=PAY + 10_000)
        self.assertFailsExactlyAt(longer, NONE_OPENED)

    # --- what game-status says of its driver: null, then false, never true ----------------------------------------------------------
    def test_a_status_that_says_its_driver_ignores_the_switch_fails_whenever_it_says_so(self):
        said = lambda index, value: lambda drill: drill.looks[index][2].update(switch_unknown_to_driver=value)
        # Before a round was due it should have said "cannot tell"; once one was, "honours": true is neither.
        self.assertFailsExactlyAt(said(3, True), NEVER_TRUE, CANNOT_TELL)
        self.assertFailsExactlyAt(said(5, True), NEVER_TRUE, HONOURS)
        # Said by the close itself, at the moment it answered.
        self.assertFailsExactlyAt(lambda drill: drill.commands["close"][1].update(switch_unknown_to_driver=True), NEVER_TRUE)
        # Before the close and once open again it is not asked: the looks while closed are.
        self.assertEqual([], self.failures(said(1, True)))
        self.assertEqual([], self.failures(said(6, True)))

    def test_a_status_that_says_honours_before_a_round_could_have_been_due_says_a_wrong_word(self):
        # "false" is a round that ended with none after it within its schedule. Right after the close no round was due: the
        # host may be one that knows nothing of the switch, and an operator told "false" stops looking.
        said = lambda index, value: lambda drill: drill.looks[index][2].update(switch_unknown_to_driver=value)
        for index in (2, 3, 4):
            with self.subTest(look=index):
                self.assertFailsExactlyAt(said(index, False), CANNOT_TELL)
        # A field that is not there — a worker of before it — is "cannot tell", never "false".
        self.assertEqual([], self.failures(lambda drill: drill.looks[3][2].pop("switch_unknown_to_driver")))
        # The instant is the round's own: paid a millisecond before the look, it could have been due.
        at_the_edge = lambda ms, value: lambda drill: moved(drill.looks[4][2], ms, switch_unknown_to_driver=value)
        self.assertFailsExactlyAt(at_the_edge(PAID_AT - 1, False), CANNOT_TELL)
        self.assertEqual([], self.failures(at_the_edge(PAID_AT, False)))
        self.assertEqual([], self.failures(at_the_edge(PAID_AT, None)))
        # No look that early at all: nothing showed that it says "cannot tell".
        def none_early(drill):
            drill.looks = [look for look in drill.looks if look[0] != "closed" or verdict.milliseconds(look[2]["at"]) >= PAID_AT]
        self.assertFailsExactlyAt(none_early, CANNOT_TELL)

    def test_a_status_that_never_comes_to_say_honours_fails_once_the_close_said_it_could_tell(self):
        said = lambda value: lambda drill: drill.looks[5][2].update(switch_unknown_to_driver=value)
        self.assertFailsExactlyAt(said(None), HONOURS)
        self.assertFailsExactlyAt(lambda drill: drill.looks[5][2].pop("switch_unknown_to_driver"), HONOURS)
        # From the instant the close promised: a look a millisecond before it may still say "cannot tell".
        at_the_edge = lambda ms, value: lambda drill: moved(drill.looks[4][2], ms, switch_unknown_to_driver=value)
        self.assertFailsExactlyAt(at_the_edge(CAN_TELL_AT, None), HONOURS)
        self.assertEqual([], self.failures(at_the_edge(CAN_TELL_AT - 1, None)))
        self.assertEqual([], self.failures(at_the_edge(CAN_TELL_AT, False)))
        # A close that did not say after how long, or no look that late: nothing to hold game-status to.
        self.assertFailsExactlyAt(lambda drill: drill.commands["close"][1].update(tell_after_seconds=None), HONOURS)
        self.assertFailsExactlyAt(lambda drill: drill.commands["close"][1].pop("tell_after_seconds"), HONOURS)
        self.assertFailsExactlyAt(lambda drill: moved(drill.looks[5][2], CAN_TELL_AT - 1), HONOURS)

    # --- the lease ---------------------------------------------------------------------------------------------------------------
    def test_a_lease_that_changed_hands_was_lost_or_ran_out_at_any_look_fails(self):
        for index, phase in ((2, "closed"), (5, "closed"), (6, "opened")):
            with self.subTest(look=index):
                # Taken anew: what held_seconds counts from has moved (a lease that ran out and was taken again, another
                # process of the same host).
                self.assertFailsExactlyAt(lambda drill, index=index: drill.looks[index][2]["lease"].update(held_seconds=1.2, epoch=8), LEASE)
                self.assertFailsExactlyAt(lambda drill, index=index: drill.looks[index][2]["lease"].update(held_seconds=1.2), LEASE)
                # Its epoch moved and its stamp did not: its holder asked again for the lease it has — an answer lost —
                # and held it all along (TaiXiuRoundStore.TryAcquireLeaseAsync). No failure.
                self.assertEqual([], self.failures(lambda drill, index=index: drill.looks[index][2]["lease"].update(epoch=8)))
                self.assertFailsExactlyAt(lambda drill, index=index: drill.looks[index][2]["lease"].update(holder_host="platform-staging-gamehost-green-1"), LEASE)
                self.assertFailsExactlyAt(lambda drill, index=index: drill.looks[index][2]["lease"].update(held=False), LEASE)
                self.assertFailsExactlyAt(lambda drill, index=index: drill.looks[index][2]["lease"].update(expires_in_seconds=0.0), LEASE)
                self.assertFailsExactlyAt(lambda drill, index=index: drill.looks[index][2].update(lease=None), LEASE)

        def unanswered(drill):
            drill.looks[3] = ("closed", verdict.COULD_NOT_RUN, None)
        self.assertFailsExactlyAt(unanswered, LEASE)

    def test_a_lease_whose_stamp_is_not_told_is_held_to_its_epoch(self):
        def untold(drill):
            for _, _, document in drill.looks:
                document["lease"]["held_seconds"] = None
        self.assertEqual([], self.failures(untold))

        def another_epoch(drill):
            untold(drill)
            drill.looks[4][2]["lease"].update(epoch=8)
        self.assertFailsExactlyAt(another_epoch, LEASE)
        # held_seconds is told to a tenth of a second: two looks at one stamp may differ by that, and are one stamp.
        rounded = lambda drill: drill.looks[4][2]["lease"].update(held_seconds=drill.looks[4][2]["lease"]["held_seconds"] + 0.1)
        self.assertEqual([], self.failures(rounded))

    # --- the second close ------------------------------------------------------------------------------------------------------------
    def test_a_second_close_that_wrote_anything_fails(self):
        again = lambda drill: drill.commands["close-again"][1]
        self.assertFailsExactlyAt(lambda drill: again(drill).update(changed=True), AGAIN)
        self.assertFailsExactlyAt(lambda drill: again(drill)["after"].update(changed_by="switch-drill-again"), AGAIN)
        self.assertFailsExactlyAt(lambda drill: again(drill)["after"].update(changed_at=instant(CLOSE_AT + 90_000)), AGAIN)
        self.assertFailsExactlyAt(lambda drill: again(drill)["after"].update(note="another note"), AGAIN)
        self.assertFailsExactlyAt(lambda drill: again(drill)["before"].update(changed_by="switch-drill-again"), AGAIN)

        def refused(drill):
            drill.commands["close-again"] = (verdict.UNKNOWN_GAME, None, "")
        self.assertFailsExactlyAt(refused, AGAIN)

    # --- the open ------------------------------------------------------------------------------------------------------------------------
    def test_an_open_that_changed_nothing_or_did_not_open_fails(self):
        self.assertFailsExactlyAt(lambda drill: drill.commands["open"][1].update(changed=False), OPENED)
        self.assertFailsExactlyAt(lambda drill: drill.commands["open"][1]["after"].update(open=False), OPENED)
        self.assertFailsExactlyAt(lambda drill: drill.commands["open"][1]["before"].update(open=True), OPENED)

        def refused(drill):
            drill.commands["open"] = (verdict.COULD_NOT_RUN, None, "game-switch could not run")
        self.assertFailsExactlyAt(refused, OPENED, NEXT)

    def test_the_next_round_must_open_within_two_of_the_drivers_polls_of_the_switch(self):
        late = lambda ms: lambda drill: drill.rounds_of("opened")["rounds"][1].update(opensAtMs=OPEN_AT + ms, closesAtMs=OPEN_AT + ms + BET)
        self.assertEqual([], self.failures(late(2 * verdict.PAUSED_POLL_MS)))
        failed = self.failures(late(2 * verdict.PAUSED_POLL_MS + 1))
        self.assertEqual(1, len(failed), failed)
        self.assertTrue(failed[0].startswith(NEXT) and "2001 ms" in failed[0], failed)
        # No round at all in the time the drill waited; a round that is not the next one.
        self.assertFailsExactlyAt(lambda drill: drill.rounds_of("opened").update(rounds=[ENDED]), NEXT)
        self.assertFailsExactlyAt(lambda drill: drill.rounds_of("opened")["rounds"][1].update(sid=SID + 2), NEXT)

    def test_the_drivers_poll_the_bound_is_made_of_is_the_drivers_own(self):
        driver = (REPO / "backend" / "src" / "Platform.GameHost" / "Games" / "TaiXiu" / "RoundDriver.cs").read_text(encoding="utf-8")
        seconds = re.search(r"internal static readonly TimeSpan PausedPoll = TimeSpan\.FromSeconds\((\d+)\);", driver)
        self.assertEqual(1000 * int(seconds.group(1)), verdict.PAUSED_POLL_MS)

    # --- what the worker refuses ------------------------------------------------------------------------------------------------------------
    def test_a_game_that_does_not_exist_must_be_refused_by_its_exit_code_and_leave_nothing(self):
        def answered(drill):
            drill.commands["unknown-game"] = (verdict.DONE, status(T0, OPEN_BEFORE, 1, "open", 1.0, 49.0), "")
        self.assertFailsExactlyAt(answered, NO_GAME)

        def answered_and_refused(drill):
            drill.commands["unknown-game"] = (verdict.UNKNOWN_GAME, status(T0, OPEN_BEFORE, 1, "open", 1.0, 49.0), "")
        self.assertFailsExactlyAt(answered_and_refused, NO_GAME)

        def could_not_run(drill):
            drill.commands["unknown-game"] = (verdict.COULD_NOT_RUN, None, "game-status could not run")
        self.assertFailsExactlyAt(could_not_run, NO_GAME)
        self.assertFailsExactlyAt(lambda drill: drill.files.update({"unknown-game.rows": "1\n"}), NO_GAME)

    def test_a_word_that_is_no_command_must_be_refused_and_start_nothing(self):
        def started(drill):
            drill.commands["unknown-command"] = (verdict.DONE, None, "")
        self.assertFailsExactlyAt(started, NO_COMMAND)
        one_more = "UID PID CMD\napp 1 dotnet Platform.Worker.dll\napp 77 dotnet Platform.Worker.dll no-such-command\n"
        self.assertFailsExactlyAt(lambda drill: drill.files.update({"top-after.txt": one_more}), NO_COMMAND)

    def test_the_exit_codes_are_the_workers_own_named_in_one_place(self):
        commands = (REPO / "backend" / "src" / "Platform.Infrastructure" / "Games" / "GameCommands.cs").read_text(encoding="utf-8")
        arguments = (REPO / "backend" / "src" / "Platform.Infrastructure" / "Hosting" / "HostArguments.cs").read_text(encoding="utf-8")
        named = lambda source, name: int(re.search(r"public const int %s = (\d+);" % name, source).group(1))
        self.assertEqual((named(commands, "Done"), named(commands, "UnknownGame"), named(commands, "CouldNotRun"), named(arguments, "UnknownCommand")),
                         (verdict.DONE, verdict.UNKNOWN_GAME, verdict.COULD_NOT_RUN, verdict.UNKNOWN_COMMAND))
        # One place, deploy/scripts/game_status.py: the verdict has them from there, and names no number of its own ...
        shared = (REPO / "deploy" / "scripts" / "game_status.py").read_text(encoding="utf-8")
        for name in ("DONE", "UNKNOWN_GAME", "COULD_NOT_RUN", "UNKNOWN_COMMAND"):
            self.assertEqual(1, len(re.findall(r"(?m)^%s = \d+$" % name, shared)), name)
            self.assertEqual([], re.findall(r"(?m)^%s = " % name, SCRIPT.read_text(encoding="utf-8")), name)
        # ... and the drill's shell script carries none of them (it asks only whether a command it needs succeeded).
        script = (REPO / "deploy" / "scripts" / "switch-drill.sh").read_text(encoding="utf-8")
        self.assertFalse(re.findall(r"(?m)^[^#\n]*-(?:eq|ne) [1-9]\b", script))
        self.assertFalse(re.findall(r"(?m)^[^#\n]*\"?\$(?:code|\?)\"? (?:=|==|!=) \"?[1-9]", script))

    # --- afterwards -----------------------------------------------------------------------------------------------------------------------------
    def test_a_switch_left_closed_fails_whatever_else_passed(self):
        self.assertFailsExactlyAt(lambda drill: drill.look("after").update(switch=SHUT), AFTER)

        def unanswered(drill):
            drill.looks[-1] = ("after", verdict.COULD_NOT_RUN, None)
        self.assertFailsExactlyAt(unanswered, AFTER)

        def none(drill):
            drill.looks.pop()
        self.assertFailsExactlyAt(none, AFTER)

    # --- a drill that stopped -----------------------------------------------------------------------------------------------------------------------
    def test_a_drill_that_stopped_at_its_first_look_says_what_it_did_not_reach_and_still_how_the_switch_was_left(self):
        def stopped(drill):
            drill.looks = [("before", 0, status(T0, switch_row(False, T0 - 60_000, "somebody"), SID, "settled", 500.0)),
                           ("after", 0, status(T0 + 1_000, switch_row(False, T0 - 60_000, "somebody"), SID, "settled", 501.0))]
            drill.rounds = [("before", rounds(T0, ENDED))]
            drill.commands = {}
            drill.files = {}
        failed = self.failures(stopped)
        self.assertEqual(len(ALL), len(failed), failed)
        self.assertTrue(failed[0].startswith(BEFORE))
        self.assertIn("closed by somebody", failed[-1])
        self.assertTrue(all("the drill did not get that far" in line for line in failed[1:-1]), failed)

    # --- reading a document by its field names ----------------------------------------------------------------------------------------------------------
    def field(self, document, path):
        return subprocess.run([sys.executable, "-B", str(SCRIPT), "field", path], input=json.dumps(document), capture_output=True, text=True, encoding="utf-8")

    def test_a_field_is_read_by_its_name_and_what_is_not_there_is_empty(self):
        document = status(T0, OPEN_BEFORE, SID, "open", 10.0, 40.5)
        for path, expected in (("round.sid", "41"), ("round.status", "open"), ("round.closes_in_seconds", "40.5"), ("switch.open", "true"),
                               ("lease.held", "true"), ("switch.note", OPEN_BEFORE["note"]), ("round.no_such_field", ""), ("nothing.at.all", ""),
                               ("a_field_of_a_later_version.anything.1", "2"), ("switch_unknown_to_driver", "false")):
            answer = self.field(document, path)
            self.assertEqual((0, expected + "\n"), (answer.returncode, answer.stdout), path)
        self.assertEqual("", self.field(dict(document, round=None), "round.sid").stdout.strip())
        self.assertEqual("50000\n", self.field(rounds(T0, MET, round_row(SID + 1, T0 + LENGTH)), "rounds.-1.betMs").stdout)
        # What is no JSON is no document: said, never read as "empty".
        broken = subprocess.run([sys.executable, "-B", str(SCRIPT), "field", "round.sid"], input="not json", capture_output=True, text=True)
        self.assertEqual(2, broken.returncode)

    def test_the_watch_is_over_once_the_round_has_ended_and_a_round_and_a_half_has_passed(self):
        def watched(document):
            return subprocess.run([sys.executable, "-B", str(SCRIPT), "watched", str(SID)], input=json.dumps(document), capture_output=True, text=True).returncode
        enough = PAID_AT + LENGTH * 3 // 2
        self.assertEqual(0, watched(rounds(enough, ENDED)))
        self.assertEqual(1, watched(rounds(enough - 1, ENDED)))
        self.assertEqual(1, watched(rounds(enough + 60_000, MET)))
        self.assertEqual(1, watched(rounds(enough + 60_000, round_row(SID, T0, 2, CLOSED_AT))))
        # Voided, it has ended too: the verdict says what that means, the watch only stops.
        self.assertEqual(0, watched(rounds(enough, round_row(SID, T0, 4, CLOSED_AT, None, CLOSED_AT + 80))))
        self.assertEqual(1, watched(rounds(enough, round_row(SID + 5, T0))))


if __name__ == "__main__":
    unittest.main()
