"""Tests of the rollout's last step — deploy/scripts/game-probe.sh and its judge, game-probe.py: do the games MOVE once
a stack runs a checkout (review P5.6 round 4)?

Two halves. The judge's rule, look by look, on documents written here as GameCommands.StatusAsync writes them (plus a
field it has never heard of): what passes, what is looked at again, what cannot be told. And the real script in a sandbox
whose docker is the stand-in (tools/staging_stand_in.py: each `game-status` answers what the test scripted, look after
look) and whose `sleep` only notes that it was asked: what the script asks of docker, how often, and what it says.

Everything the stand-in answers is fiction about the worker and the database; the SHAPE of an answer is the worker's
(GameCommands.cs). No real clock decides anything here: a look is a look, the script's second between two is noted, not
waited, and the instants the probe's waits read — an answer's "at", the worker's StartedAt — are the test's own."""
import contextlib
import importlib.util
import io
import json
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest
from datetime import datetime, timedelta, timezone

import staging_stand_in
from hermetic import argv, needs, reached, refusing, workstation_tools

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPTS = REPO / "deploy" / "scripts"
PROJECT = "platform-staging"
WORKER = PROJECT + "-worker-1"
POSTGRES = PROJECT + "-postgres-1"
LIST = "exec %s psql -U platform_owner -d platform -At -c SELECT game_id FROM game.game_switch ORDER BY game_id" % POSTGRES
# The probe's second question of the database: which games are hosted by their tables or played spin by spin
# (game.card_game V013, game.poker_level V310, game.slot_pool). The
# stand-in answers a statement it does not know with "0": no game is — unless a test scripts the answer ("other").
HOSTED = "exec %s psql -U platform_owner -d platform -At -c SELECT game_id FROM game.card_game UNION SELECT game_id FROM game.poker_level UNION SELECT game_id FROM game.slot_pool ORDER BY game_id" % POSTGRES
# The third: which are served by each player's own session (game.session_game, V180). Unscripted: none.
SESSIONS = "exec %s psql -U platform_owner -d platform -At -c SELECT game_id FROM game.session_game ORDER BY game_id" % POSTGRES
# Once a round of looks: the worker's container — its status, RestartCount and StartedAt (a live game's feed runs in it).
INSPECT = "inspect -f {{.State.Status}} {{.RestartCount}} {{.State.StartedAt}} %s" % WORKER

spec = importlib.util.spec_from_file_location("game_probe", SCRIPTS / "game-probe.py")
probe = importlib.util.module_from_spec(spec)
spec.loader.exec_module(probe)

HOST = "platform-staging-gamehost-green-1"


def status(open_=True, round_="open", age=3.1, held=True, offered=False, epoch=7, unknown=False, tell=None, sid=812, **changes):
    """One line of `game-status 100`. round_: its newest round's status, or None for a game without one. unknown: what
    switch_unknown_to_driver says ("absent": the field is not there — an older worker). tell: tell_after_seconds, when
    the answer carries one."""
    document = {
        "game": 100, "at": "2026-10-10T09:12:31.482Z",
        "switch": {"open": open_, "changed_at": "2026-10-10T09:00:00.000Z", "changed_by": "migration V012" if open_ else "hung", "note": None},
        "lease": {"holder_host": HOST, "epoch": epoch, "held": held, "offered": offered, "held_seconds": 312.4, "expires_in_seconds": 9.6 if held else -4.2},
        "round": None if round_ is None else {"sid": sid, "status": round_, "age_seconds": age, "closes_in_seconds": None if age is None else 46.9 - age},
        "switch_unknown_to_driver": unknown,
        "a_field_of_a_later_worker": {"nested": [1, 2, 3]},
    }
    if unknown == "absent":
        del document["switch_unknown_to_driver"]
    if tell is not None:
        document["tell_after_seconds"] = tell
    document.update(changes)
    return document


def look(document=None, code=None, error="", hosted=False):
    """One look. hosted: the database says the game is hosted by its tables (the fifth field of the look's line)."""
    return (probe.DONE if code is None else code, document, error, hosted)


PAUSED = dict(open_=False, round_="settled", age=140.0)

# Three lines of `game-status 100` as the worker of review round 5 prints them (branch p5/review-fixes-r5; copied whole
# from its own test run, 2026-10-10): a host that ignores the switch, one that honours it, and "cannot tell yet".
R5_IGNORES = '{"game":100,"at":"2026-10-10T10:55:39.277Z","switch":{"open":false,"changed_at":"2026-10-09T10:55:39.236Z","changed_by":"hung","note":null},"lease":{"holder_host":"host-blue","epoch":1,"held":true,"offered":false,"held_seconds":0.2,"expires_in_seconds":299.8},"round":{"sid":1,"status":"open","age_seconds":0,"closes_in_seconds":50},"switch_unknown_to_driver":true,"tell_after_seconds":null,"warning":"round #1 opened after the switch was closed: the host that drives game 100 does not know the switch — an older game host, a rollout that has not finished: finish the rollout. (A round whose opening was in flight when the switch closed reads the same: no round follows that one, and this ends with its schedule.)"}'
R5_HONOURS = '{"game":100,"at":"2026-10-10T10:55:40.854Z","switch":{"open":false,"changed_at":"2026-10-09T10:55:40.796Z","changed_by":"hung","note":null},"lease":{"holder_host":"host-green","epoch":2,"held":true,"offered":false,"held_seconds":3600,"expires_in_seconds":300},"round":{"sid":1,"status":"settled","age_seconds":1800,"closes_in_seconds":-3550},"switch_unknown_to_driver":false,"tell_after_seconds":null}'
R5_CANNOT_TELL = '{"game":100,"at":"2026-10-10T10:55:45.821Z","switch":{"open":false,"changed_at":"2026-10-10T10:55:45.817Z","changed_by":"hung","note":null},"lease":{"holder_host":"host-blue","epoch":1,"held":true,"offered":false,"held_seconds":0.1,"expires_in_seconds":299.9},"round":{"sid":1,"status":"open","age_seconds":0,"closes_in_seconds":50},"switch_unknown_to_driver":null,"tell_after_seconds":67,"pending":"cannot tell yet whether the host that drives game 100 knows the switch: look again after 67 s"}'


# `game-status 1` — a CARD game, hosted by its tables (V013) — as the worker prints it on a database V013 has just
# migrated, the game still closed; and the same game once an operator has opened it. A card game has no lease row and
# never a round of game.round: both fields are THERE, and null — and so are they for a lease-driven game whose host never
# came up, which is why the probe does NOT read a card game from this line: the database says which games are hosted
# by their tables (game.card_game). The line's shape up to "switch_unknown_to_driver" is
# held to the worker's own by the backend's test CardTableSchemaTests.The_status_of_a_card_game_has_neither_a_lease_nor_a_round
# (the instants are of no run; the tail is the worker's for a switch that changed more than a driver's turn ago, and for
# one that has just changed).
V013_CLOSED = '{"game":1,"at":"2026-10-11T03:12:31.482Z","switch":{"open":false,"changed_at":"2026-10-11T03:10:02.117Z","changed_by":"migration V013","note":"Tiến Lên Miền Nam: closed until an operator opens it"},"lease":null,"round":null,"cadence":null,"switch_unknown_to_driver":false,"tell_after_seconds":null}'
V013_JUST_CLOSED = '{"game":1,"at":"2026-10-11T03:10:02.917Z","switch":{"open":false,"changed_at":"2026-10-11T03:10:02.117Z","changed_by":"migration V013","note":"Tiến Lên Miền Nam: closed until an operator opens it"},"lease":null,"round":null,"cadence":null,"switch_unknown_to_driver":null,"tell_after_seconds":1.2,"pending":"cannot tell yet whether the host that drives game 1 knows the switch: look again after 1.2 s"}'
V013_OPENED = '{"game":1,"at":"2026-10-12T02:00:09.004Z","switch":{"open":true,"changed_at":"2026-10-12T02:00:00.000Z","changed_by":"hung","note":null},"lease":null,"round":null,"cadence":null,"switch_unknown_to_driver":false,"tell_after_seconds":null}'

# A live game's rhythm as game-status prints it (GameCommands.cs "cadence"): Roulette C5's, 435, read on production 2026-11-26 —
# its rounds wait 58.4 s closed for the Dealer's result at their 95th percentile, 10.1 s settled for the next.
CADENCE = {"rounds": 198, "closed_seconds": 58.4, "settled_seconds": 10.1}
# The instant the worker of these tests started, by the clock both its StartedAt and the answers' "at" are on.
STARTED = datetime(2026, 10, 10, 9, 0, 0, tzinfo=timezone.utc)


def iso(after):
    """The instant `after` seconds past STARTED, as the worker writes an answer's "at"."""
    return (STARTED + timedelta(seconds=after)).strftime("%Y-%m-%dT%H:%M:%S.") + "000Z"


def live(round_="closed", age=41.0, cadence=CADENCE, after=None, **changes):
    """One line of a live game's `game-status` (its rounds in game.live_bet_round), `after` seconds past the worker's start."""
    if after is not None:
        changes["at"] = iso(after)
    return status(round_=round_, age=age, cadence=cadence, game=435, sid=294098, **changes)


def flight(age=90.0, deadline=42.0, round_="closed", **changes):
    """One line of Aviator's `game-status` while its bird flies: closed, its round's deadline its ends_at (the end of a full flight,
    fixed at the open; GameCommands.cs "deadline_in_seconds") — hitclub's round #4741 (2026-12-18): closed at 04:24:19, its ends_at
    04:26:31, 132 s on, and the probe of before failed it at 63 s. deadline None: the field there, null (any other state)."""
    document = status(round_=round_, age=age, game=2506, sid=4741, **changes)
    document["round"]["deadline_in_seconds"] = deadline
    return document


def worker(state="running", restarts=0, started="2026-10-10T09:00:00.000000000Z"):
    """The worker's container as a round of looks inspected it (game-probe.py worker_of)."""
    return {"status": state, "restarts": restarts, "started": started}


def watched(document, by=None):
    """One look with the worker as the probe saw it (by: worker(...), or None for a look without the field)."""
    return (probe.DONE, document, "", False, False, by)


class JudgeTests(unittest.TestCase):
    """game-probe.py: what one look is, and what a game's looks add up to."""

    def kind(self, document=None, code=None, error="", hosted=False):
        return probe.classify(*look(document, code, error, hosted))

    # --- one look -------------------------------------------------------------------------------------------------------
    def test_an_open_game_whose_round_takes_bets_moves_whatever_fields_the_answer_has_gained(self):
        kind, seen, _ = self.kind(status())
        self.assertEqual(probe.GOOD, kind)
        self.assertEqual("moves: open, driven by %s (epoch 7, for 312.4 s), round #812 open for 3.1 s" % HOST, seen)

    def test_an_open_game_between_two_rounds_moves_and_one_whose_round_nobody_followed_does_not(self):
        for round_ in ("closed", "settled", "voided", "voiding"):
            with self.subTest(round=round_):
                self.assertEqual(probe.GOOD, self.kind(status(round_=round_, age=probe.STALE_AFTER_SECONDS - 0.1))[0])
                kind, seen, _ = self.kind(status(round_=round_, age=float(probe.STALE_AFTER_SECONDS)))
                # STALE: counted as any BAD look — but for a live game while the worker is young (below).
                self.assertEqual(probe.STALE, kind)
                self.assertIn("its newest round #812 %s for 30.0 s: no round has followed in 30 s" % round_, seen)
        # A round that takes bets is never stale by its age: betting lasts longer than that.
        self.assertEqual(probe.GOOD, self.kind(status(round_="open", age=49.0))[0])
        # No round at all, and an age that is no number: not "young".
        self.assertEqual((probe.BAD, "open and driven by %s (epoch 7, for 312.4 s), and it has no round" % HOST), self.kind(status(round_=None))[:2])
        self.assertEqual(probe.STALE, self.kind(status(round_="settled", age=None))[0])

    def test_a_game_nobody_drives_does_not_move_open_or_closed(self):
        for name, shape in (("open", {}), ("paused", PAUSED)):
            with self.subTest(game=name):
                self.assertEqual((probe.BAD, "nobody drives it: it has no lease"), self.kind(status(lease=None, **shape))[:2])
                kind, seen, _ = self.kind(status(held=False, **shape))
                self.assertEqual(probe.BAD, kind)
                self.assertIn("nobody drives it: the lease of %s (epoch 7, for 312.4 s) is not held" % HOST, seen)
                kind, seen, _ = self.kind(status(offered=True, **shape))
                self.assertEqual(probe.BAD, kind)
                self.assertIn("its lease is on offer by %s" % HOST, seen)
                self.assertIn("a hand-over that has not finished", seen)
                self.assertEqual((probe.BAD, "nobody drives it: its lease was never taken (epoch 0)"), self.kind(status(epoch=0, **shape))[:2])
        # A field that is not there is not "held", and not "not on offer".
        for missing in ("held", "offered", "epoch"):
            with self.subTest(missing=missing):
                document = status()
                del document["lease"][missing]
                self.assertEqual(probe.BAD, self.kind(document)[0])

    def test_a_game_served_by_players_sessions_passes_open_or_closed_though_no_lease_drives_it(self):
        for is_open in (True, False):
            document = {"switch": {"open": is_open, "changed_by": "x", "changed_at": "y"}, "lease": None, "round": None}
            kind, seen, _ = probe.classify(probe.DONE, document, "", False, True)
            self.assertEqual(probe.GOOD, kind)
            self.assertIn("game.session_game", seen)

    def test_a_closed_game_hosted_by_its_tables_passes_though_no_lease_drives_it(self):
        # The card games (V013): the database says the game is hosted by its tables. Closed by its migration, it starts
        # no round — and "nobody drives it" is not a failure of a game no lease was ever meant to drive.
        kind, seen, tell = self.kind(json.loads(V013_CLOSED), hosted=True)
        self.assertEqual((probe.GOOD, None), (kind, tell))
        self.assertEqual("is closed: closed by migration V013 at 2026-10-11T03:10:02.117Z; no lease drives it — a game hosted by its tables or played spin by spin (the "
                         "database says so: game.card_game, game.poker_level, game.slot_pool) —, and a closed game starts no round", seen)
        # Whatever the lease-driven games' "does the driver know the switch" says: there is no driver to ask it of. The
        # look right after the migration ("cannot tell yet") passes at once, with nothing to wait for.
        self.assertEqual(probe.GOOD, self.kind(json.loads(V013_JUST_CLOSED), hosted=True)[0])
        self.assertEqual((probe.PASS, None), probe.decide([look(json.loads(V013_JUST_CLOSED), hosted=True)])[::2])
        self.assertEqual(probe.GOOD, self.kind(dict(json.loads(V013_CLOSED), switch_unknown_to_driver=True), hosted=True)[0])

    def test_an_open_game_hosted_by_its_tables_passes_and_says_that_its_tables_are_not_judged_yet(self):
        kind, seen, _ = self.kind(json.loads(V013_OPENED), hosted=True)
        self.assertEqual(probe.GOOD, kind)
        self.assertEqual("is open: no lease drives it — a game hosted by its tables or played spin by spin (the database says so: game.card_game, game.poker_level, game.slot_pool). Whether it "
                         "is being SERVED is not judged by this probe yet (that is step P6.6's to add): look at its host by hand", seen)

    def test_what_a_game_lacks_never_makes_it_a_game_hosted_by_its_tables(self):
        # A lease-driven game whose host NEVER CAME UP — on a new database: no lease row, no round yet — answers the very
        # line a card game answers. It is the first thing this probe exists to fail: only the database's own word (a row
        # of game.card_game, the look's fifth field) makes a game one that no lease drives.
        for name, line in (("open", V013_OPENED), ("closed", V013_CLOSED), ("just closed", V013_JUST_CLOSED)):
            with self.subTest(answer=name):
                self.assertEqual((probe.BAD, "nobody drives it: it has no lease"), self.kind(json.loads(line))[:2])
                self.assertEqual(probe.FAIL, probe.decide([look(json.loads(line))] * (1 + probe.RETRY_LOOKS))[0])
        # A lease-driven game that lost its lease row, with rounds of its own: the same.
        for name, shape in (("open", {}), ("paused", PAUSED)):
            with self.subTest(game=name):
                self.assertEqual((probe.BAD, "nobody drives it: it has no lease"), self.kind(status(lease=None, **shape))[:2])
        # A lease that is there and was never taken is a lease-driven game nobody drives — open, or with a round of its own.
        self.assertEqual((probe.BAD, "nobody drives it: its lease was never taken (epoch 0)"), self.kind(status(epoch=0, round_=None))[:2])
        self.assertEqual((probe.BAD, "nobody drives it: its lease was never taken (epoch 0)"), self.kind(status(epoch=0, **PAUSED))[:2])

    def test_a_game_brought_in_closed_ahead_of_its_code_passes_and_says_so(self):
        # V027 (2026-10-16): Xóc Đĩa classic's switch and lease, closed, a release before any host drives game 9. It starts
        # no round; opened like this it fails (above), and so does one whose lease row is missing.
        kind, seen, tell = self.kind(status(epoch=0, held=False, round_=None, open_=False))
        self.assertEqual((probe.GOOD, None), (kind, tell))
        self.assertEqual("is closed and not driven yet: closed by hung at 2026-10-10T09:00:00.000Z; its lease was never taken and it has no "
                         "round — a game brought in ahead of its code: it must be driven before it is opened", seen)
        self.assertEqual(probe.PASS, probe.decide([look(status(epoch=0, held=False, round_=None, open_=False))])[0])
        # Not an epoch of 0 that is a boolean, nor one that is no number.
        self.assertEqual(probe.BAD, self.kind(status(epoch=False, round_=None, open_=False))[0])
        self.assertEqual(probe.BAD, self.kind(status(epoch=None, round_=None, open_=False))[0])

    def test_a_closed_game_is_paused_on_purpose_when_its_driver_is_said_to_honour_the_switch(self):
        kind, seen, _ = self.kind(status(unknown=False, **PAUSED))
        self.assertEqual(probe.GOOD, kind)
        self.assertEqual("is paused on purpose: closed by hung at 2026-10-10T09:00:00.000Z; driven by %s (epoch 7, for 312.4 s), which honours the "
                         "switch (round #812 settled for 140.0 s)" % HOST, seen)
        # However old its last round: a paused game does not have to move.
        self.assertEqual(probe.GOOD, self.kind(status(unknown=False, open_=False, round_="settled", age=86400.0))[0])
        self.assertEqual(probe.GOOD, self.kind(status(unknown=False, open_=False, round_=None))[0])

    def test_a_closed_game_fails_only_when_its_status_says_the_driver_does_not_know_the_switch(self):
        kind, seen, _ = self.kind(status(unknown=True, open_=False, round_="open", age=4.0, sid=813))
        self.assertEqual(probe.BAD, kind)
        self.assertIn("closed by hung at 2026-10-10T09:00:00.000Z, and round #813 open for 4.0 s: a round opened AFTER the switch was closed", seen)
        self.assertIn("does not know the switch", seen)

    def test_null_and_a_field_that_is_not_there_are_cannot_tell_and_never_false(self):
        for unknown in (None, "absent"):
            with self.subTest(unknown=unknown):
                self.assertEqual((probe.CANNOT_TELL, 61.2), self.kind(status(unknown=unknown, tell=61.2, **PAUSED))[::2])
                # ... and with no tell_after_seconds there is nothing to wait by.
                self.assertEqual((probe.CANNOT_TELL, None), self.kind(status(unknown=unknown, **PAUSED))[::2])
        # A word that is neither of the three is not "false" either.
        self.assertEqual(probe.CANNOT_TELL, self.kind(status(unknown="no", **PAUSED))[0])
        # A tell_after_seconds that is no time is none.
        for tell in (-1, "soon", True):
            with self.subTest(tell=tell):
                self.assertIsNone(self.kind(status(unknown=None, tell=tell, **PAUSED))[2])
        self.assertEqual(0.0, self.kind(status(unknown=None, tell=0, **PAUSED))[2])

    def test_an_answer_that_is_not_the_commands_own_is_no_pass(self):
        self.assertEqual(probe.BAD, self.kind(None)[0])
        self.assertEqual(probe.BAD, self.kind([status()])[0])
        document = status()
        del document["switch"]["open"]
        self.assertEqual((probe.BAD, "game-status's answer does not say whether the switch is open (switch.open)"), self.kind(document)[:2])
        self.assertEqual(probe.BAD, self.kind(status(switch={"open": "yes"}))[0])

    def test_an_exit_code_that_is_not_done_is_no_pass_whatever_was_printed_and_says_what_it_means(self):
        for code, meaning in ((probe.UNKNOWN_GAME, "the worker says the game has no switch"),
                              (probe.COULD_NOT_RUN, "the worker could not run the command: the database is out of reach"),
                              (probe.UNKNOWN_COMMAND, "the worker has no such command: an image of before the game commands"),
                              (1, "docker exec failed, or the command died: is the worker's container running?"),
                              (probe.TIMED_OUT, "it did not answer in the time a look is given"), (126, "docker could not run it"),
                              (137, "an exit code that is none of the command's own"), (None, "an exit code that is none of the command's own")):
            with self.subTest(code=code):
                kind, seen, _ = probe.classify(code, status(), "game-status could not run: 57P03 the database system is starting up")
                self.assertEqual(probe.BAD, kind)
                self.assertTrue(seen.startswith("game-status exited %s (%s" % (code, meaning)), seen)
                self.assertTrue(seen.endswith("; it said: game-status could not run: 57P03 the database system is starting up"), seen)

    def test_the_three_words_of_the_worker_as_it_really_prints_them(self):
        # Read by field name, from the line as it is: the tail `switch_unknown_to_driver`, `tell_after_seconds`, and a
        # `warning` or a `pending` this probe has no use for.
        kind, seen, _ = self.kind(json.loads(R5_IGNORES))
        self.assertEqual(probe.BAD, kind)
        self.assertIn("closed by hung", seen)
        self.assertIn("round #1 open for 0.0 s: a round opened AFTER the switch was closed", seen)
        kind, seen, _ = self.kind(json.loads(R5_HONOURS))
        self.assertEqual(probe.GOOD, kind)
        self.assertIn("is paused on purpose: closed by hung", seen)
        self.assertEqual((probe.CANNOT_TELL, 67.0), self.kind(json.loads(R5_CANNOT_TELL))[::2])
        # Cannot tell, with its 67 s: waited for 67 looks and the margin - and a pass on purpose the moment it tells.
        waiting = [look(json.loads(R5_CANNOT_TELL))]
        self.assertEqual(probe.PENDING, probe.decide(waiting * (67 + probe.TELL_MARGIN_LOOKS))[0])
        self.assertEqual(probe.PASS, probe.decide(waiting * (67 + probe.TELL_MARGIN_LOOKS + 1))[0])
        self.assertEqual(probe.PASS, probe.decide(waiting * 5 + [look(json.loads(R5_HONOURS))])[0])
        self.assertEqual(probe.FAIL, probe.decide(waiting * 5 + [look(json.loads(R5_IGNORES))] * (1 + probe.RETRY_LOOKS))[0])

    # --- a game's looks ---------------------------------------------------------------------------------------------------
    def test_the_first_look_that_passes_is_the_games_word(self):
        self.assertEqual((probe.PASS, "moves: open, driven by %s (epoch 7, for 312.4 s), round #812 open for 3.1 s" % HOST, None), probe.decide([look(status())]))

    def test_what_fails_is_looked_at_again_ten_times_before_it_fails_for_good(self):
        self.assertEqual(10, probe.RETRY_LOOKS)
        handed_over = look(status(offered=True))
        for looks in range(1, probe.RETRY_LOOKS + 1):
            with self.subTest(looks=looks):
                state, seen, note = probe.decide([handed_over] * looks)
                self.assertEqual(probe.PENDING, state)
                # Said once, when the looking again begins.
                self.assertEqual(looks == 1, note is not None)
        self.assertIn("looking again, for about 10 s", probe.decide([handed_over])[2])
        # The eleventh look still passes it — and says what the looks before it saw.
        state, seen, _ = probe.decide([handed_over] * probe.RETRY_LOOKS + [look(status())])
        self.assertEqual(probe.PASS, state)
        self.assertIn("at look 11 (before it: its lease is on offer", seen)
        # Eleven that fail: failed, with what the last one saw.
        state, seen, _ = probe.decide([handed_over] * probe.RETRY_LOOKS + [look(status(lease=None))])
        self.assertEqual(probe.FAIL, state)
        self.assertEqual("nobody drives it: it has no lease — at the last of 11 looks, a second apart", seen)
        self.assertEqual((0, str(1 + probe.RETRY_LOOKS)), (self.judge("tries").returncode, self.judge("tries").stdout.strip()))

    def test_cannot_tell_is_waited_out_for_as_long_as_game_status_says_it_takes_and_a_margin(self):
        cannot = look(status(unknown=None, tell=4.2, **PAUSED))
        budget = 5 + probe.TELL_MARGIN_LOOKS
        state, _, note = probe.decide([cannot])
        self.assertEqual(probe.PENDING, state)
        self.assertIn("cannot tell yet whether that host honours the switch: looking again for up to %d s (it says it can tell after 4.2 s)" % budget, note)
        # Pending through the looks it was given ...
        for looks in range(1, budget + 1):
            with self.subTest(looks=looks):
                self.assertEqual(probe.PENDING, probe.decide([cannot] * looks)[0])
        # ... a pass on purpose as soon as it can tell — or a failure to look at again, when it tells the other thing ...
        self.assertEqual(probe.PASS, probe.decide([cannot] * 3 + [look(status(unknown=False, **PAUSED))])[0])
        self.assertIn("paused on purpose", probe.decide([cannot] * 3 + [look(status(unknown=False, **PAUSED))])[1])
        self.assertEqual(probe.PENDING, probe.decide([cannot] * 3 + [look(status(unknown=True, **PAUSED))])[0])
        self.assertEqual(probe.FAIL, probe.decide([cannot] * 3 + [look(status(unknown=True, **PAUSED))] * (1 + probe.RETRY_LOOKS))[0])
        # ... and when the wait is over and it still cannot tell: passed, and SAID.
        state, seen, _ = probe.decide([cannot] * (budget + 1))
        self.assertEqual(probe.PASS, state)
        self.assertIn("CANNOT TELL YET whether that host honours the switch: game-status still said so after %d looks" % (budget + 1), seen)
        self.assertIn("Look again by hand", seen)

    def test_the_wait_is_the_one_the_first_look_was_told_and_no_later_look_makes_it_longer(self):
        first = look(status(unknown=None, tell=2.0, **PAUSED))
        later = look(status(unknown=None, tell=500.0, **PAUSED))
        budget = 2 + probe.TELL_MARGIN_LOOKS
        self.assertEqual(probe.PENDING, probe.decide([first] + [later] * (budget - 1))[0])
        self.assertEqual(probe.PASS, probe.decide([first] + [later] * budget)[0])

    def test_cannot_tell_with_no_time_to_wait_by_passes_at_once_and_says_that_too(self):
        state, seen, note = probe.decide([look(status(unknown="absent", **PAUSED))])
        self.assertEqual(probe.PASS, state)
        self.assertIsNone(note)
        self.assertIn("CANNOT TELL YET whether that host honours the switch, and game-status does not say after how long it could", seen)
        self.assertIn("(no tell_after_seconds in its answer)", seen)

    def test_the_looks_that_cannot_tell_are_not_taken_from_the_ten_of_a_game_that_fails(self):
        cannot = look(status(unknown=None, tell=30.0, **PAUSED))
        lost = look(status(held=False, **PAUSED))
        # Twenty looks of "cannot tell", then the lease is lost: still ten more looks before it fails.
        self.assertEqual(probe.PENDING, probe.decide([cannot] * 20 + [lost] * probe.RETRY_LOOKS)[0])
        self.assertEqual(probe.FAIL, probe.decide([cannot] * 20 + [lost] * (probe.RETRY_LOOKS + 1))[0])

    # --- the judge as a command ---------------------------------------------------------------------------------------------
    def judge(self, *arguments):
        return subprocess.run([sys.executable, "-B", str(SCRIPTS / "game-probe.py"), *arguments], capture_output=True, text=True, encoding="utf-8")

    def looks_file(self, *lines):
        directory = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, directory, ignore_errors=True)
        path = directory / "looks"
        path.write_text("".join(line + "\n" for line in lines), encoding="utf-8", newline="\n")
        return str(path)

    def line(self, game, document, code=0, error="", by=None):
        """A look's line as game-probe.sh writes it; by: its fifth field ("tables" or "lease"), None for a line without one."""
        line = "%s\t%s\t%s\t%s" % (game, code, json.dumps(document, separators=(",", ":")) if document is not None else "", error)
        return line if by is None else line + "\t" + by

    def test_a_looks_line_says_whether_the_database_names_the_game_as_hosted_by_its_tables(self):
        # The fifth field of a look's line, and nothing else: "tables" passes a card game; "lease", a line without the
        # field (a looks file of before it), or any other word leaves the game to be judged by its lease.
        card = json.loads(V013_CLOSED)
        passed = self.judge("verdict", PROJECT, self.looks_file(self.line("1", card, by="tables")))
        self.assertEqual(0, passed.returncode, passed.stdout + passed.stderr)
        self.assertIn("game-probe: game 1 is closed: closed by migration V013", passed.stdout)
        for by in ("lease", None, "", "TABLES", "tables and more"):
            with self.subTest(by=by):
                failed = self.judge("verdict", PROJECT, self.looks_file(*[self.line("1", card, by=by)] * (1 + probe.RETRY_LOOKS)))
                self.assertEqual(1, failed.returncode, failed.stdout + failed.stderr)
                self.assertIn("game-probe: FAIL game 1 does not move — nobody drives it: it has no lease", failed.stderr)

    def test_a_game_whose_word_is_not_final_when_the_verdict_is_asked_does_not_pass(self):
        # Three looks that fail: more are due. The looking is the script's; asked for its verdict now, the judge fails it.
        looks = self.looks_file(self.line("100", status()), *[self.line("205", status(game=205, offered=True))] * 3)
        waiting = self.judge("pending", looks)
        self.assertEqual((0, "205"), (waiting.returncode, waiting.stdout.strip()))
        result = self.judge("verdict", "platform", looks)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: game 100 moves", result.stdout)
        self.assertIn("game-probe: FAIL game 205 does not move — its lease is on offer", result.stderr)
        self.assertIn("game-probe: FAIL platform: 1 of 2 game(s) with a switch do not move (205)", result.stderr)
        self.assertNotIn("PASS", result.stdout)

    def test_a_verdict_on_no_look_at_all_is_no_pass(self):
        for lines in ((), ("", "\t0\t{}\t")):
            with self.subTest(lines=lines):
                result = self.judge("verdict", "platform", self.looks_file(*lines))
                self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                self.assertIn("game-probe: FAIL no game was looked at", result.stderr)
                self.assertIn("this was found AFTER everything was rolled out", result.stderr)
                self.assertEqual("", result.stdout)

    def test_every_game_passing_is_a_pass_that_names_the_stack_and_counts_them(self):
        looks = self.looks_file(self.line("100", status()), self.line("205", status(game=205, unknown=False, **PAUSED)))
        result = self.judge("verdict", "platform", looks)
        self.assertEqual((0, ""), (result.returncode, result.stderr))
        self.assertEqual("game-probe: PASS platform: 2 game(s) with a switch, each driven and moving — or paused on purpose", result.stdout.splitlines()[-1])
        self.assertEqual("", self.judge("pending", looks).stdout.strip())

    def test_a_probe_that_could_not_ask_says_why_and_the_same_closing_words(self):
        result = self.judge("stopped", "platform", "the database did not say which games have a switch")
        self.assertEqual(1, result.returncode)
        self.assertEqual("game-probe: FAIL platform: the database did not say which games have a switch", result.stderr.splitlines()[0])
        self.assertIn("NOTHING has been undone", result.stderr)
        self.assertIn("game-status <game id>", result.stderr)

    def test_words_that_are_no_command_of_the_judge_are_refused(self):
        for arguments in ((), ("verdict",), ("pending",), ("judge", "x")):
            with self.subTest(arguments=arguments):
                self.assertEqual(2, self.judge(*arguments).returncode)

    # --- a live game's rhythm, the worker, the probe's own wait ---------------------------------------------------------------
    def test_a_live_game_is_held_to_twice_its_own_rhythm_and_never_to_less_than_thirty_seconds(self):
        self.assertEqual((2, 20, 30), (probe.CADENCE_TIMES, probe.CADENCE_LEAST_ROUNDS, probe.STALE_AFTER_SECONDS))
        # Roulette C5 closed for 41 s, waiting for its Dealer (the deploy of 2026-11-26): its own rhythm says that is no stall.
        self.assertEqual(probe.GOOD, self.kind(live(age=41.0))[0])
        self.assertEqual(probe.GOOD, self.kind(live(age=116.7))[0])
        kind, seen, _ = self.kind(live(age=116.9))
        self.assertEqual(probe.STALE, kind)
        self.assertIn("round #294098 closed for 116.9 s: no round has followed in 116.8 s (a live game: twice its 198 settled rounds' "
                      "95th percentile closed, 58.4 s)", seen)
        # Settled, or voided: the next round's opening — 10.1 s at its 95th percentile, so the one number.
        for state in ("settled", "voided"):
            with self.subTest(state=state):
                self.assertEqual(probe.GOOD, self.kind(live(round_=state, age=29.9))[0])
                kind, seen, _ = self.kind(live(round_=state, age=30.0))
                self.assertEqual(probe.STALE, kind)
                self.assertIn("no round has followed in 30 s (a live game: the floor — twice its 198 settled rounds' 95th percentile %s, 10.1 s, is less)" % state, seen)

    def test_a_rhythm_too_few_rounds_say_is_the_one_number_and_a_game_without_one_is_judged_as_before(self):
        kind, seen, _ = self.kind(live(age=41.0, cadence=dict(CADENCE, rounds=19)))
        self.assertEqual(probe.STALE, kind)
        self.assertIn("no round has followed in 30 s (a live game: 19 settled rounds are too few to say its own rhythm)", seen)
        # No cadence: not a live game — the one number, and the words of before.
        kind, seen, _ = self.kind(live(age=41.0, cadence=None))
        self.assertEqual(probe.STALE, kind)
        self.assertTrue(seen.endswith("round #294098 closed for 41.0 s: no round has followed in 30 s"), seen)
        self.assertEqual(probe.STALE, self.kind(status(round_="settled", age=45.0))[0])

    def test_a_flight_may_stand_until_its_own_deadline_and_thirty_seconds_more_and_past_them_it_is_stale(self):
        # Flying 90 s, 42 s before its ends_at: no stall — and #4741 as the probe of before saw it, 63 s in, 69 s to go.
        for age, deadline in ((90.0, 42.0), (63.0, 69.0), (113.0, 19.0)):
            with self.subTest(age=age):
                kind, seen, _ = self.kind(flight(age=age, deadline=deadline))
                self.assertEqual(probe.GOOD, kind, seen)
                self.assertTrue(seen.endswith("round #4741 closed for %.1f s" % age), seen)
        # Past its ends_at, by less than STALE_AFTER_SECONDS: the next round is still on its way.
        self.assertEqual(probe.GOOD, self.kind(flight(age=160.0, deadline=-28.0))[0])
        # Past its ends_at and 30 s more: it stood still, and the words say by what deadline.
        kind, seen, _ = self.kind(flight(age=170.0, deadline=-31.0))
        self.assertEqual(probe.STALE, kind)
        self.assertIn("round #4741 closed for 170.0 s: no round has followed in 169 s (its own schedule: a deadline 139.0 s after it last moved, "
                      "and 30 s more)", seen)
        # A deadline never shortens the floor: a round overdue by its schedule is still given STALE_AFTER_SECONDS since it last moved.
        self.assertEqual(probe.GOOD, self.kind(flight(age=20.0, deadline=-100.0))[0])

    def test_a_round_that_says_no_deadline_and_an_older_workers_answer_are_held_to_the_floor(self):
        # Settled, its deadline null: the next round is due within the floor.
        self.assertEqual(probe.GOOD, self.kind(flight(round_="settled", age=29.9, deadline=None))[0])
        kind, seen, _ = self.kind(flight(round_="settled", age=30.0, deadline=None))
        self.assertEqual(probe.STALE, kind)
        self.assertTrue(seen.endswith("round #4741 settled for 30.0 s: no round has followed in 30 s"), seen)
        # An older worker prints no such field: the flight is judged by the floor, as before.
        older = flight(age=90.0)
        del older["round"]["deadline_in_seconds"]
        self.assertEqual(probe.STALE, self.kind(older)[0])
        # A deadline is never read for a round that takes bets: open is never stale.
        self.assertEqual(probe.GOOD, self.kind(flight(round_="open", age=500.0, deadline=-400.0))[0])

    def test_a_live_game_standing_still_while_the_worker_is_young_is_waited_for_then_judged_as_any_other(self):
        self.assertEqual(240, probe.LIVE_FEED_WINDOW_SECONDS)
        young = [watched(live(age=300.0, after=100 + i), worker()) for i in range(140)]
        grown = [watched(live(age=300.0, after=240 + i), worker()) for i in range(1 + probe.RETRY_LOOKS)]
        state, _, note = probe.decide(young[:1], probe.instant(iso(100)), worker())
        self.assertEqual(probe.PENDING, state)
        self.assertIn("the worker, where a live game's feed runs, started 100 s ago: its Dealer's frames may not be there yet; waiting until "
                      "the worker is 240 s old", note)
        # Waited for through the window, and said once.
        self.assertEqual((probe.PENDING, None), probe.decide(young, probe.instant(iso(100)), worker())[::2])
        # Past it, a stall like any other: ten more looks, then a failure.
        self.assertEqual(probe.PENDING, probe.decide(young + grown[:probe.RETRY_LOOKS], probe.instant(iso(100)), worker())[0])
        state, seen, _ = probe.decide(young + grown, probe.instant(iso(100)), worker())
        self.assertEqual(probe.FAIL, state)
        self.assertIn("no round has followed in 116.8 s", seen)
        # A round that moves in the window passes.
        state, seen, _ = probe.decide(young[:5] + [watched(live(round_="open", age=1.0, after=105), worker())], probe.instant(iso(100)), worker())
        self.assertEqual(probe.PASS, state)
        self.assertIn("— at look 6 (before it: open and driven by %s (epoch 7, for 312.4 s), and its newest round #294098 closed for 300.0 s" % HOST, seen)

    def test_the_wait_for_a_young_workers_feed_is_a_live_games_only_and_not_a_self_restarted_workers(self):
        for case, document, by in (("not a live game", live(age=300.0, cadence=None, after=100), worker()),
                                   ("a worker that restarted on its own", live(age=300.0, after=100), worker(restarts=2))):
            with self.subTest(case=case):
                looks = [watched(document, by)] * (1 + probe.RETRY_LOOKS)
                self.assertEqual(probe.PENDING, probe.decide(looks[:probe.RETRY_LOOKS], probe.instant(iso(100)), by)[0])
                self.assertEqual(probe.FAIL, probe.decide(looks, probe.instant(iso(100)), by)[0])

    def test_a_worker_that_restarts_or_stops_while_the_probe_looks_fails_at_once(self):
        first = watched(live(age=300.0, after=100), worker())
        for case, later, said in (
                ("restarted", worker(restarts=1), "the worker restarted while the probe looked (RestartCount 0 then 1, started at "
                                                  "2026-10-10T09:00:00.000000000Z then 2026-10-10T09:00:00.000000000Z)"),
                ("made anew", worker(started="2026-10-10T09:01:30.000000001Z"), "the worker restarted while the probe looked (RestartCount 0 then 0"),
                ("stopped", worker(state="exited"), "the worker's container is not running (docker inspect says exited)"),
                ("gone", worker(state="gone", restarts=None, started=None), "the worker's container is not there (docker inspect: no such container)")):
            with self.subTest(case=case):
                state, seen, _ = probe.decide([first, watched(live(age=301.0, after=101), later)], probe.instant(iso(100)), worker())
                self.assertEqual(probe.FAIL, state)
                self.assertIn(said, seen)
                self.assertIn("at look 2", seen)
        # Not running at the first look: failed at it, whatever the game.
        self.assertEqual(probe.FAIL, probe.decide([watched(status(), worker(state="exited"))], None, worker(state="exited"))[0])
        # An inspect that failed otherwise says nothing: it fails nothing, compares nothing, and opens no window.
        unknown = worker(state="unknown", restarts=None, started=None)
        self.assertEqual(probe.PENDING, probe.decide([first, watched(live(age=301.0, after=101), unknown)], probe.instant(iso(100)), worker())[0])
        blind = [watched(live(age=300.0 + i, after=100 + i), unknown) for i in range(1 + probe.RETRY_LOOKS)]
        self.assertEqual(probe.PENDING, probe.decide(blind[:probe.RETRY_LOOKS], probe.instant(iso(100)), None)[0])
        self.assertEqual(probe.FAIL, probe.decide(blind, probe.instant(iso(100)), None)[0])
        self.assertEqual(probe.PASS, probe.decide([watched(status(), unknown)], None, None)[0])

    def test_no_wait_outlasts_the_probes_own(self):
        self.assertEqual((300, 330, 360), (probe.MOST_SECONDS, probe.MOST_LOOKS, probe.MOST_WALL_SECONDS))
        # A switch it cannot tell about for 1,000 s: the probe's 300 s, by the answers' clock, end the wait — and a pause that cannot
        # be told yet passes, SAID, as when the wait game-status asked for is over.
        cannot = [watched(status(unknown=None, tell=1000, at=iso(10 * i), **PAUSED), worker()) for i in range(40)]
        self.assertEqual(probe.PENDING, probe.decide(cannot[:30], probe.instant(iso(0)), worker())[0])
        state, seen, _ = probe.decide(cannot[:31], probe.instant(iso(0)), worker())
        self.assertEqual(probe.PASS, state)
        self.assertIn("CANNOT TELL YET whether that host honours the switch: the probe's wait ran out 300 s after its first answer, by the "
                      "database's clock, before it could", seen)
        # A game that does not move, looked at again while the clock runs past the 300 s: failed then, not at its eleventh look.
        offered = [watched(status(offered=True, at=iso(40 * i)), worker()) for i in range(11)]
        self.assertEqual(probe.PENDING, probe.decide(offered[:8], probe.instant(iso(0)), worker())[0])
        state, seen, _ = probe.decide(offered[:9], probe.instant(iso(0)), worker())
        self.assertEqual(probe.FAIL, state)
        self.assertIn("the probe's wait ran out 300 s after its first answer, by the database's clock, its word not final", seen)
        # A clock that says nothing new: the looks end it.
        frozen = [watched(status(unknown=None, tell=1000, at=iso(0), **PAUSED), worker())] * (probe.MOST_LOOKS + 1)
        self.assertEqual(probe.PENDING, probe.decide(frozen[:probe.MOST_LOOKS], probe.instant(iso(0)), worker())[0])
        self.assertIn("ran out after 330 looks", probe.decide(frozen, probe.instant(iso(0)), worker())[1])

    def test_a_looks_line_carries_the_worker_as_docker_inspect_told_it(self):
        line = self.line("435", live(age=300.0, after=100), by="lease")
        first, restarted = line + "\trunning 0 2026-10-10T09:00:00.123456789Z", line + "\trunning 1 2026-10-10T09:02:00.5Z"
        waiting = self.judge("pending", self.looks_file(first))
        self.assertEqual((0, "435"), (waiting.returncode, waiting.stdout.strip()))
        self.assertIn("waiting until the worker is 240 s old", waiting.stderr)
        failed = self.judge("verdict", PROJECT, self.looks_file(first, restarted))
        self.assertEqual(1, failed.returncode, failed.stdout + failed.stderr)
        self.assertIn("game-probe: FAIL game 435 does not move — the worker restarted while the probe looked (RestartCount 0 then 1", failed.stderr)
        gone = self.judge("verdict", PROJECT, self.looks_file(line + "\tgone - -"))
        self.assertIn("the worker's container is not there (docker inspect: no such container)", gone.stderr)
        # The worker inspected once more after the looks: a restart in the last round fails the probe, whatever its games said.
        moved = self.line("100", status(), by="lease") + "\trunning 0 2026-10-10T09:00:00.000000000Z"
        after = self.judge("verdict", PROJECT, self.looks_file(moved, "#worker\trunning 1 2026-10-10T09:05:00.000000000Z"))
        self.assertEqual(1, after.returncode, after.stdout + after.stderr)
        self.assertIn("game-probe: game 100 moves", after.stdout)
        self.assertIn("game-probe: FAIL %s: the worker restarted while the probe looked (RestartCount 0 then 1" % PROJECT, after.stderr)
        self.assertIn("— at the probe's last look at it, after its games", after.stderr)
        for last in ("running 0 2026-10-10T09:00:00.000000000Z", "unknown - -"):
            with self.subTest(last=last):
                self.assertEqual(0, self.judge("verdict", PROJECT, self.looks_file(moved, "#worker\t" + last)).returncode)

    def test_when_the_scripts_own_time_runs_out_a_pause_that_cannot_be_told_passes_and_anything_else_waiting_fails(self):
        self.assertEqual("360", self.judge("most").stdout.strip())
        cannot = self.line("100", status(unknown=None, tell=1000, **PAUSED))
        offered = self.line("205", status(game=205, offered=True))
        result = self.judge("verdict", PROJECT, self.looks_file(cannot, offered), "out")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: game 100 is paused: ", result.stdout)
        self.assertIn("CANNOT TELL YET whether that host honours the switch: the probe's 360 s ran out before it could", result.stdout)
        self.assertIn("game-probe: FAIL game 205 does not move — its lease is on offer by", result.stderr)
        self.assertIn("the probe's 360 s ran out, its word not final", result.stderr)
        # Without the word, a verdict asked while a game still waits fails it, as before.
        self.assertEqual(1, self.judge("verdict", PROJECT, self.looks_file(cannot)).returncode)
        self.assertEqual({"status": "running", "restarts": 0, "started": "2026-10-10T09:00:00.123456789Z"},
                         probe.worker_of("running 0 2026-10-10T09:00:00.123456789Z"))
        self.assertEqual(STARTED.timestamp() + 0.123456789, probe.instant("2026-10-10T09:00:00.123456789Z"))

    def test_the_closing_words_say_how_the_stack_stands_and_what_the_operator_does(self):
        first, second = probe.closing_words("platform", ["100"])
        self.assertIn("AFTER everything was rolled out", first)
        self.assertIn("The stack platform runs this checkout", first)
        self.assertIn("NOTHING has been undone, nor will be by itself", first)
        self.assertIn("`docker exec platform-worker-1 dotnet Platform.Worker.dll game-status 100`", second)
        self.assertIn("`docker exec platform-worker-1 dotnet Platform.Worker.dll game-switch 100 close --by <your name> --note <why>`", second)
        self.assertIn("`tools/vps.sh rollback <the commit production ran before>`", second)
        self.assertIn("\"unknown\"", second)


@needs("bash")
class ProbeTests(unittest.TestCase):
    """game-probe.sh, whole, against the stand-in."""

    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        scripts = self.tmp / "checkout" / "deploy" / "scripts"
        scripts.mkdir(parents=True)
        for name in ("game-probe.sh", "game-probe.py", "game_status.py"):
            shutil.copy(SCRIPTS / name, scripts / name)
        self.stand_in = self.tmp / "stand-in"
        self.reached = str(self.tmp / "reached")
        refusing(str(self.stand_in), "ssh", "curl")
        workstation_tools(self.stand_in)
        # A second between two looks is noted, not waited.
        (self.stand_in / "sleep").write_text('#!/usr/bin/env bash\necho "$1" >> "$(dirname "$0")/slept"\n', encoding="utf-8", newline="\n")
        os.chmod(self.stand_in / "sleep", 0o755)

    def probe(self, games, *arguments, answers=None, containers=None, on=None):
        """Runs the probe on a stack whose games answer this: {id: [answer, ...]}, the last one repeated — its worker running,
        never restarted and started long before the answers' instants, unless containers says otherwise; on: what changes when."""
        containers = {WORKER: {"running": True, "restarts": 0}} if containers is None else containers
        staging_stand_in.install(str(self.stand_in), {"containers": containers, "games": games, "answers": answers or {}, "on": on or {}})
        environment = dict(os.environ, PATH=str(self.stand_in) + os.pathsep + os.environ["PATH"], REACHED=self.reached, HOME=(self.tmp / "home").as_posix())
        result = subprocess.run(argv("bash", "deploy/scripts/game-probe.sh", *(arguments or (PROJECT,))), cwd=self.tmp / "checkout", capture_output=True,
                                text=True, encoding="utf-8", env=environment, timeout=300)
        self.assertEqual("", staging_stand_in.unexpected(str(self.stand_in)), result.stdout + result.stderr)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def asked(self, game="100"):
        """How many times the game's status was asked."""
        return staging_stand_in.read_state(str(self.stand_in)).get("asked", {}).get(game, 0)

    def slept(self):
        noted = self.stand_in / "slept"
        return noted.read_text().split() if noted.exists() else []

    def assertOnlyLooked(self):
        """Read-only: the list of games, a look at the worker, and game-status — nothing that changes a stack, whatever was found."""
        for call in staging_stand_in.calls(str(self.stand_in)):
            self.assertTrue(call in (LIST, HOSTED, SESSIONS, INSPECT) or call.startswith("exec %s dotnet Platform.Worker.dll game-status " % WORKER), call)

    def assertFailsLoudly(self, result, game, seen):
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: FAIL game %s does not move — %s" % (game, seen), result.stderr)
        self.assertIn("game-probe: FAIL %s: " % PROJECT, result.stderr)
        # What state the stack is in, and what the operator does — the switch, the rollback — with this stack's names.
        self.assertIn("this was found AFTER everything was rolled out", result.stderr)
        self.assertIn("NOTHING has been undone", result.stderr)
        self.assertIn("`docker exec %s dotnet Platform.Worker.dll game-switch %s close --by <your name> --note <why>`" % (WORKER, game), result.stderr)
        self.assertIn("`tools/vps.sh rollback <the commit production ran before>`", result.stderr)
        self.assertNotIn("PASS", result.stdout)
        self.assertOnlyLooked()

    # --- healthy -------------------------------------------------------------------------------------------------------------
    def test_a_game_that_moves_passes_at_its_first_look(self):
        result = self.probe({"100": [status()]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["game-probe: game 100 moves: open, driven by %s (epoch 7, for 312.4 s), round #812 open for 3.1 s" % HOST,
                          "game-probe: PASS %s: 1 game(s) with a switch, each driven and moving — or paused on purpose" % PROJECT], result.stdout.splitlines())
        self.assertEqual("", result.stderr)
        self.assertEqual([LIST, HOSTED, SESSIONS, INSPECT, "exec %s dotnet Platform.Worker.dll game-status 100" % WORKER, INSPECT], staging_stand_in.calls(str(self.stand_in)))
        self.assertEqual([], self.slept())

    def test_every_game_that_has_a_switch_row_is_asked_and_one_that_does_not_move_fails_the_probe(self):
        # The games are the database's: 100 is not named in the script. Here a second one, which nobody drives.
        result = self.probe({"100": [status()], "205": [status(game=205, lease=None)]})
        self.assertFailsLoudly(result, "205", "nobody drives it: it has no lease — at the last of 11 looks, a second apart")
        self.assertIn("game-probe: game 100 moves", result.stdout)
        self.assertIn("1 of 2 game(s) with a switch do not move (205)", result.stderr)
        # The one that passed was asked once; the other, eleven times.
        self.assertEqual((1, 11), (self.asked("100"), self.asked("205")))
        self.assertNotIn("100", (SCRIPTS / "game-probe.sh").read_text(encoding="utf-8"))
        self.assertNotIn("100", "".join(line for line in (SCRIPTS / "game-probe.py").read_text(encoding="utf-8").splitlines() if "game-status" in line))

    def test_a_live_game_closed_past_thirty_seconds_but_within_its_own_rhythm_passes_the_worker_looked_at_once_a_round(self):
        # The deploy of 2026-11-26: Roulette C5's round #294098 closed for 41 s, waiting for its Dealer — no stall by its own rhythm.
        result = self.probe({"435": [live(age=41.0)]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: game 435 moves: open, driven by %s (epoch 7, for 312.4 s), round #294098 closed for 41.0 s" % HOST, result.stdout)
        self.assertEqual([LIST, HOSTED, SESSIONS, INSPECT, "exec %s dotnet Platform.Worker.dll game-status 435" % WORKER, INSPECT], staging_stand_in.calls(str(self.stand_in)))
        # Standing still past twice its rhythm, it fails as before.
        self.assertFailsLoudly(self.probe({"435": [live(age=200.0)]}), "435",
                               "open and driven by %s (epoch 7, for 312.4 s), and its newest round #294098 closed for 200.0 s: no round has followed in "
                               "116.8 s (a live game: twice its 198 settled rounds' 95th percentile closed, 58.4 s)" % HOST)

    def test_a_live_game_standing_still_behind_a_young_worker_is_waited_for_then_fails_as_any_other(self):
        # The worker started 100 s before the first answer; the answers' clock runs 10 s a look. The window ends at its 240 s, then
        # ten more looks — and the probe fails, after the feed was given its time (and before its own 300 s).
        young = {WORKER: {"running": True, "restarts": 0, "started_at": "2026-10-10T09:00:00.000000000Z"}}
        result = self.probe({"435": [live(age=300.0 + 10 * i, after=100 + 10 * i) for i in range(40)]}, containers=young)
        self.assertFailsLoudly(result, "435", "open and driven by %s (epoch 7, for 312.4 s), and its newest round #294098 closed for 540.0 s: no round "
                                              "has followed in 116.8 s" % HOST)
        self.assertIn("the worker, where a live game's feed runs, started 100 s ago: its Dealer's frames may not be there yet; waiting until the "
                      "worker is 240 s old", result.stderr)
        # Looks at 100, 110, ... 230 s waited; 240 s and on counted: eleven of them.
        self.assertEqual(14 + 1 + probe.RETRY_LOOKS, self.asked("435"))

    def test_a_worker_that_restarts_while_the_probe_looks_fails_the_probe_at_once(self):
        # A lease on offer (looked at again) — and at the second round of looks the worker has restarted: failed then, not ten looks on.
        result = self.probe({"100": [status(offered=True)]}, on={"game-status": {"containers": {WORKER: {"restarts": 1}}}})
        self.assertFailsLoudly(result, "100", "the worker restarted while the probe looked (RestartCount 0 then 1, started at "
                                              "2026-10-10T08:00:00.123456789Z then 2026-10-10T08:00:00.123456789Z) — at look 2, which saw: its lease is on offer")
        self.assertEqual(2, self.asked("100"))

    def test_a_worker_that_is_not_running_fails_the_probe_at_its_first_look(self):
        for containers, said in (({WORKER: {"running": False, "restarts": 0}}, "is not running (docker inspect says exited)"),
                                 ({}, "is not there (docker inspect: no such container)")):
            with self.subTest(said=said):
                result = self.probe({"100": [status()]}, containers=containers)
                self.assertFailsLoudly(result, "100", "the worker's container %s — at look 1" % said)
                self.assertEqual(1, self.asked("100"))

    def test_a_worker_that_restarts_after_the_last_look_fails_the_probe_though_its_games_moved(self):
        # The one game moves at its first look — and the worker restarted right after: the probe's last look at it says so.
        result = self.probe({"100": [status()]}, on={"game-status": {"containers": {WORKER: {"restarts": 1}}}})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: game 100 moves", result.stdout)
        self.assertIn("game-probe: FAIL %s: the worker restarted while the probe looked (RestartCount 0 then 1" % PROJECT, result.stderr)
        self.assertNotIn("PASS", result.stdout)
        self.assertOnlyLooked()

    def test_a_card_game_closed_by_its_migration_does_not_fail_the_rollout_beside_a_game_that_moves(self):
        # The first rollout that carries V013: game 1 has its switch row, closed, and no lease — and the database says it
        # is a game hosted by its tables (game.card_game). One look each, and a pass.
        result = self.probe({"1": [json.loads(V013_CLOSED)], "100": [status()]}, answers={"other": ["1"]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["game-probe: game 1 is closed: closed by migration V013 at 2026-10-11T03:10:02.117Z; no lease drives it — a game hosted by its "
                          "tables or played spin by spin (the database says so: game.card_game, game.poker_level, game.slot_pool) —, and a closed game starts no round",
                          "game-probe: game 100 moves: open, driven by %s (epoch 7, for 312.4 s), round #812 open for 3.1 s" % HOST,
                          "game-probe: PASS %s: 2 game(s) with a switch, each driven and moving — or paused on purpose" % PROJECT], result.stdout.splitlines())
        self.assertEqual("", result.stderr)
        self.assertEqual((1, 1, []), (self.asked("1"), self.asked("100"), self.slept()))
        self.assertOnlyLooked()

    def test_a_game_served_by_players_sessions_passes_though_it_has_no_lease_and_no_round_and_its_neighbour_is_judged(self):
        # Trên Dưới (V180): the database says so (game.session_game). What it lacks alone would fail it: "nobody drives it".
        document = status(open_=True, round_=None, lease=None)
        result = self.probe({"206": [document], "100": [status()]}, answers={"sessions": ["206"]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: game 206 is open: no lease drives it and it has no rounds", result.stdout)
        self.assertIn("game-probe: game 100 moves", result.stdout)
        self.assertEqual((1, 1), (self.asked("206"), self.asked("100")))
        self.assertOnlyLooked()

    def test_an_open_card_game_passes_saying_that_its_tables_are_not_judged_yet(self):
        result = self.probe({"1": [json.loads(V013_OPENED)], "100": [status()]}, answers={"other": ["1"]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: game 1 is open: no lease drives it — a game hosted by its tables", result.stdout)
        self.assertIn("Whether it is being SERVED is not judged by this probe yet (that is step P6.6's to add)", result.stdout)
        self.assertEqual(1, self.asked("1"))

    def test_a_lease_driven_game_whose_host_never_came_up_fails_beside_a_card_game_that_answers_the_same_line(self):
        # A new stack: Tài Xỉu's host never took its lease — no lease row, no round yet — and game 1 is a card game an
        # operator opened. The two answer the SAME line but for their id. The database says which is hosted by its tables.
        never_came_up = dict(json.loads(V013_OPENED), game=100)
        result = self.probe({"1": [json.loads(V013_OPENED)], "100": [never_came_up]}, answers={"other": ["1"]})
        self.assertFailsLoudly(result, "100", "nobody drives it: it has no lease — at the last of 11 looks, a second apart")
        self.assertIn("game-probe: game 1 is open: no lease drives it — a game hosted by its tables", result.stdout)
        self.assertEqual((1, 11), (self.asked("1"), self.asked("100")))
        # And with a database that names no game as hosted by its tables, the card game's line is a game nobody drives too.
        result = self.probe({"1": [json.loads(V013_OPENED)]}, answers={"other": [""]})
        self.assertFailsLoudly(result, "1", "nobody drives it: it has no lease — at the last of 11 looks, a second apart")

    def test_a_database_that_does_not_say_which_games_are_hosted_by_their_tables_fails_the_probe_and_no_game_is_asked(self):
        result = self.probe({"100": [status()]}, answers={"other": ["!"]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: FAIL %s: the database did not say which games are hosted by their tables (11 asks, a second apart" % PROJECT, result.stderr)
        self.assertEqual([LIST] + [HOSTED] * 11, staging_stand_in.calls(str(self.stand_in)))
        self.assertEqual(0, self.asked())

    # --- what fails -----------------------------------------------------------------------------------------------------------
    def test_a_game_nobody_drives_fails_after_ten_more_looks_a_second_apart(self):
        result = self.probe({"100": [status(held=False)]})
        self.assertFailsLoudly(result, "100", "nobody drives it: the lease of %s (epoch 7, for 312.4 s) is not held" % HOST)
        self.assertEqual(11, self.asked())
        self.assertEqual(["1"] * 10, self.slept())
        # Said once that it is looked at again, and why.
        self.assertEqual(1, result.stderr.count("looking again, for about 10 s"))

    def test_a_lease_just_handed_over_passes_once_it_is_taken(self):
        result = self.probe({"100": [status(offered=True)] * 3 + [status()]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: game 100 moves: open", result.stdout)
        self.assertIn("at look 4 (before it: its lease is on offer by %s" % HOST, result.stdout)
        self.assertEqual((4, ["1"] * 3), (self.asked(), self.slept()))
        self.assertOnlyLooked()

    def test_an_open_game_whose_round_nobody_follows_fails(self):
        result = self.probe({"100": [status(round_="settled", age=45.0)]})
        self.assertFailsLoudly(result, "100", "open and driven by %s (epoch 7, for 312.4 s), and its newest round #812 settled for 45.0 s: "
                               "no round has followed in 30 s" % HOST)

    def test_a_closed_game_whose_driver_does_not_know_the_switch_fails(self):
        ignoring = status(unknown=True, open_=False, round_="open", age=4.0, sid=813,
                          warning="round #813 opened after the switch was closed: the host that drives game 100 does not know the switch")
        result = self.probe({"100": [ignoring]})
        self.assertFailsLoudly(result, "100", "closed by hung at 2026-10-10T09:00:00.000Z, and round #813 open for 4.0 s: a round opened AFTER the switch "
                               "was closed — the host that drives it (%s (epoch 7, for 312.4 s)) does not know the switch" % HOST)
        self.assertEqual(11, self.asked())

    def test_a_worker_that_cannot_run_the_command_fails_and_its_own_words_are_passed_on(self):
        for code, error, meaning in (
                (probe.COULD_NOT_RUN, "game-status could not run, so nothing is known of game 100: NpgsqlException: Failed to connect to 10.0.0.9:5432",
                 "the worker could not run the command: the database is out of reach, or the arguments are not its own"),
                (probe.UNKNOWN_COMMAND, "unknown command 'game-status': this host has e2e-transfer, reconcile. Nothing was started.",
                 "the worker has no such command: an image of before the game commands"),
                (1, "Error response from daemon: container 4f2a is not running", "docker exec failed, or the command died: is the worker's container running?")):
            with self.subTest(code=code):
                (self.stand_in / "slept").unlink(missing_ok=True)
                result = self.probe({"100": [{"exit": code, "error": error + "\nat Npgsql.Internal.NpgsqlConnector.Connect()\tsecond line, never shown"}]})
                self.assertFailsLoudly(result, "100", "game-status exited %d (%s); it said: %s — at the last of 11 looks, a second apart" % (code, meaning, error))
                self.assertNotIn("second line", result.stderr)
                self.assertEqual(11, self.asked())
                # Only the first line of what the command said is kept: the rest never becomes a look of its own — of a
                # game that does not exist.
                self.assertNotIn("Npgsql.Internal", result.stderr)
                self.assertIn("1 of 1 game(s) with a switch do not move (100)", result.stderr)
                self.assertEqual({"100": 11}, staging_stand_in.read_state(str(self.stand_in))["asked"])

    def test_an_exit_code_of_done_with_nothing_printed_is_no_pass(self):
        result = self.probe({"100": [{"exit": 0, "out": ""}]})
        self.assertFailsLoudly(result, "100", "game-status exited 0 and printed nothing that is a JSON object")

    def test_a_game_the_worker_says_has_no_switch_fails(self):
        # Listed by the database, and unknown to the worker a moment later.
        result = self.probe({}, answers={"games": ["100"]})
        self.assertFailsLoudly(result, "100", "game-status exited %d (the worker says the game has no switch); it said: game-status: game 100 has no switch"
                               % probe.UNKNOWN_GAME)

    # --- paused on purpose ------------------------------------------------------------------------------------------------------
    def test_a_game_paused_on_purpose_passes_when_its_driver_honours_the_switch(self):
        result = self.probe({"100": [status(unknown=False, **PAUSED)]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: game 100 is paused on purpose: closed by hung at 2026-10-10T09:00:00.000Z; driven by %s (epoch 7, for 312.4 s), "
                      "which honours the switch" % HOST, result.stdout)
        self.assertEqual((1, []), (self.asked(), self.slept()))

    def test_a_closed_game_that_cannot_be_told_yet_is_waited_for_as_long_as_its_status_says_and_passes_when_it_tells(self):
        cannot = status(unknown=None, tell=4.2, **PAUSED)
        result = self.probe({"100": [cannot] * 4 + [status(unknown=False, **PAUSED)]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("is paused on purpose", result.stdout)
        self.assertEqual((5, ["1"] * 4), (self.asked(), self.slept()))
        # It says that it waits, how long at the most, and whose number that is.
        self.assertEqual(1, result.stderr.count("game-status cannot tell yet whether that host honours the switch: looking again for up to 8 s "
                                                "(it says it can tell after 4.2 s)"))
        self.assertOnlyLooked()

    def test_a_closed_game_that_turns_out_to_be_ignored_after_the_wait_fails(self):
        cannot = status(unknown=None, tell=4.2, **PAUSED)
        result = self.probe({"100": [cannot] * 4 + [status(unknown=True, open_=False, round_="open", age=1.0, sid=813)]})
        self.assertFailsLoudly(result, "100", "closed by hung at 2026-10-10T09:00:00.000Z, and round #813 open for 1.0 s: a round opened AFTER the switch")
        self.assertEqual(4 + 11, self.asked())

    def test_a_closed_game_that_still_cannot_be_told_after_the_wait_passes_and_says_cannot_tell(self):
        result = self.probe({"100": [status(unknown=None, tell=2.0, **PAUSED)]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        looks = 1 + 2 + probe.TELL_MARGIN_LOOKS
        self.assertEqual((looks, ["1"] * (looks - 1)), (self.asked(), self.slept()))
        self.assertIn("game-probe: game 100 is paused: closed by hung", result.stdout)
        self.assertIn("CANNOT TELL YET whether that host honours the switch: game-status still said so after %d looks, a second apart" % looks, result.stdout)
        self.assertIn("game-probe: PASS", result.stdout)

    def test_an_older_workers_answer_without_the_field_is_cannot_tell_never_honoured_and_passes_at_once_saying_so(self):
        result = self.probe({"100": [status(unknown="absent", **PAUSED)]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertNotIn("is paused on purpose", result.stdout)
        self.assertNotIn("which honours the switch", result.stdout)
        self.assertIn("CANNOT TELL YET whether that host honours the switch, and game-status does not say after how long it could", result.stdout)
        self.assertEqual((1, []), (self.asked(), self.slept()))

    # --- which games ----------------------------------------------------------------------------------------------------------------
    def test_a_database_that_does_not_say_which_games_have_a_switch_fails_the_probe_and_no_game_is_asked(self):
        result = self.probe({"100": [status()]}, answers={"games": ["!"]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: FAIL %s: the database did not say which games have a switch (11 asks, a second apart" % PROJECT, result.stderr)
        self.assertIn("this was found AFTER everything was rolled out", result.stderr)
        self.assertEqual([LIST] * 11, staging_stand_in.calls(str(self.stand_in)))
        self.assertEqual(0, self.asked())

    def test_a_database_that_answers_at_its_third_ask_is_enough(self):
        result = self.probe({"100": [status()]}, answers={"games": ["!", "!", "100"]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(1, self.asked())

    def test_no_switch_row_at_all_fails_the_probe_at_once(self):
        result = self.probe({}, answers={"games": [""]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("game-probe: FAIL %s: no game has a switch row (game.game_switch is empty): a game without one opens no round" % PROJECT, result.stderr)
        self.assertEqual([LIST], staging_stand_in.calls(str(self.stand_in)))

    def test_a_list_that_is_not_one_of_game_ids_is_not_run_as_one(self):
        result = self.probe({}, answers={"games": ["100; rm -rf /"]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("the database's list of games is not one of game ids", result.stderr)
        self.assertEqual([LIST], staging_stand_in.calls(str(self.stand_in)))

    def test_without_a_project_nothing_is_asked(self):
        for arguments in ((), ("",), (PROJECT, "more")):
            with self.subTest(arguments=arguments):
                staging_stand_in.install(str(self.stand_in), {"containers": {}})
                environment = dict(os.environ, PATH=str(self.stand_in) + os.pathsep + os.environ["PATH"], REACHED=self.reached)
                result = subprocess.run(argv("bash", "deploy/scripts/game-probe.sh", *arguments), cwd=self.tmp / "checkout", capture_output=True, text=True,
                                        encoding="utf-8", env=environment)
                self.assertEqual(2, result.returncode, result.stdout + result.stderr)
                self.assertIn("usage: game-probe.sh <project>", result.stderr)
                self.assertEqual([], staging_stand_in.calls(str(self.stand_in)))

    def test_a_look_is_given_a_bounded_time(self):
        # `timeout` before every look: a command that hangs is one look that failed, not a rollout that never ends.
        script = (SCRIPTS / "game-probe.sh").read_text(encoding="utf-8")
        self.assertIn('answer="$(timeout "$answer_within" docker exec "$worker" dotnet Platform.Worker.dll game-status "$game" 2> "$errors")"', script)
        # And the look at the worker: a daemon that does not answer is "unknown", not a probe that never ends.
        self.assertIn('timeout "$answer_within" docker inspect -f', script)
        self.assertEqual(124, probe.TIMED_OUT)


class StandInTests(unittest.TestCase):
    """What the stand-in was taught for this probe (tools/staging_stand_in.py): scripted, as ever."""

    def test_the_stand_in_prints_a_status_as_one_line_and_repeats_its_last_answer(self):
        state = {"containers": {}, "games": {"100": [status(age=1.0), {"exit": 4, "error": "could not run"}]}}
        said = io.StringIO()
        with contextlib.redirect_stderr(said):
            self.assertEqual((0, json.dumps(status(age=1.0), separators=(",", ":"), ensure_ascii=False) + "\n"), staging_stand_in.game_status(state, "100"))
            self.assertEqual((4, ""), staging_stand_in.game_status(state, "100"))
            self.assertEqual((4, ""), staging_stand_in.game_status(state, "100"))
            self.assertEqual(3, state["asked"]["100"])
            self.assertEqual((probe.UNKNOWN_GAME, ""), staging_stand_in.game_status(state, "7"))
        self.assertEqual(["could not run", "could not run", "game-status: game 7 has no switch — it is not a game this database knows"], said.getvalue().splitlines())
        self.assertEqual("games", staging_stand_in.kind_of("SELECT game_id FROM game.game_switch ORDER BY game_id"))
        # Unscripted, the list is the games the test gave answers for.
        self.assertEqual((0, "7\n100\n"), staging_stand_in.psql({"games": {"100": [], "7": []}}, ["-c", "SELECT game_id FROM game.game_switch ORDER BY game_id"]))


if __name__ == "__main__":
    unittest.main()
