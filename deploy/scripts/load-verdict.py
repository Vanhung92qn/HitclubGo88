#!/usr/bin/env python3
"""Verdict of a load run (deploy/scripts/load.sh), from the generator's report and the run's record: with one disruption
(disruption.json) the checks V8 to V13 of docs/THIET-KE-P4.md §7 and, for a run that bets on Tài Xỉu, V5, V6 and V7 of
docs/THIET-KE-P5.md §7; with none, for a run that bets (taixiu.json), V16.

  V9  switch        the gamehost switches colours under load: every socket ends with 1012 — its drain's, never a
                    cut-off — and comes back, p95 from its end to its new [1,true] <= 3 s; not one opening refused
  V10 deploy-api    an api-only rollout, then back: the gamehost's container stays the same throughout, the api's is new
                    each time; not one socket ends
  V11 caddy-reload  Caddy reloads its configuration: not one socket ends (they keep the old one for 5 min)
  V13 kill          the serving gamehost's process is killed: Docker restarts that container, every socket comes back,
                    each lobby to the gold it showed first (a Tài Xỉu bettor's excepted: its bets move it), and the
                    database keeps no connection of the dead process
  bus bus-loss      the serving gamehost's bus listener is cut three times: not one socket ends, and after each loss
                    the listener is back, LISTENing, within 15 s (seen from the database), the gamehost counts a
                    connection per cut and a lobby re-read per connection (its metrics lines: cluster.bus.connections
                    and realtime.lobby.resync.duration — not realtime.bus.resyncs, which also counts the resyncs of a
                    payload unread or dropped)
  V8  db-restart    the database restarts while every socket must open and log in again (the gamehost killed 5 s into
                    the outage): the gamehost's database connections never exceed its gate's permits and what is
                    reserved beside them, the attempts at the door are spread, every socket logs in again — each lobby
                    to its gold — and none is closed with 1008
  V7  stop          (THIET-KE-P5) the serving gamehost is stopped whole, nobody to take its rounds over, then started
                    again: it stopped by itself within its grace, and the round it met was ended BEFORE its container
                    exited — an open one refunded, a closed one settled, and that no earlier than SETTLE_AFTER_CLOSE_MS
                    after its close, as any settlement — so that no round was live then; a new round
                    opened after the restart; every socket comes back, each lobby that does not bet to its gold
A run that bets on Tài Xỉu (load.sh --taixiu-bets-per-second) records what the database held of the game — the round live
when the disruption met it ("taiXiu"), the game once the run had ended ("taiXiuAfter"), the ledger reconciled once more
("reconciliationClean") — and is judged on them as well (the owner's E7, docs/THIET-KE-P5.md §4.8):
  V5  kill          the round the kill met ends as E7 decides: a closed one is settled; an open one goes on and is
                    settled when the driver was back before its close, and is voided and refunded when no driver was
                    there at its close — told from the looks at the lease, never from what the round became.
                    --taixiu-phase betting wants the first case seen, closing the second, paying a closed round
  V6  switch        not one round is voided during the run, the round live when the old colour was told to stop is
                    settled, and the lease's epoch moved: the new colour drives the rounds
  V6, V7 closing    a switch or a stop aimed at a round's LAST SECONDS of betting (--taixiu-phase closing), where a driver
                    told to stop no longer hands its open round over but closes it itself, at its time. First, the aim: the
                    old host was told to stop GUARD_SENT_AT_MOST_MS to GUARD_SENT_AT_LEAST_MS before the round's close —
                    outside that, the run "missed its moment" and is no run of the drill, as a kill that did not make the
                    driver miss the close. Then, from the database: the round was closed — never frozen to be refunded — at
                    or after its close time, and settled no earlier than SETTLE_AFTER_CLOSE_MS after that close; a switch:
                    the new colour took the lease only AFTER that close (the old colour closed the round, the new one only
                    settled it), and not one round was voided; a stop: the round was settled before the container had exited
  all kinds         no round is stuck past its schedule, and the reconciliation is clean
For all: the disruption ran and succeeded inside the run's last hold, with enough of the hold left after it to settle;
and, the gamehosts' metrics lines given, every container's lines carry its bus's numbers (printed at 0 too) and those
buses read every payload they received and kept up with them (cluster.bus.unreadable and cluster.bus.overflowed: 0) — a
resync covers both, so nothing else would show them.

  V16 v16           (THIET-KE-P5 §7) Tài Xỉu under load, nothing disrupted: the record is {"kind": "v16"} with
                    "taiXiuAfter" and the reconciliation. Latency is judged on the LAST HOLD alone — the generator begins a
                    hold only once every player of its step is in, and the verdict checks that no login fell in it; the
                    ramp is printed apart, judged by nothing. The checks:
                      - the generator ended with no problem of its own (its exit code);
                      - the hold saw the game's rounds: at least (hold ÷ a round's length) − 1 of them opened in it, the
                        length read from the database ("roundMs"), not written here;
                      - the bettors bet in every round the hold saw: the bets sent are the rate × the window × those rounds,
                        give or take a round (the ones the hold cuts) and SENT_TOLERANCE;
                      - the host took them: taken in the hold at least what the whole rounds it lasted owe;
                      - "betting closed" refused no more than CLOSED_PER_ROUND bets a round;
                      - the hold's bets were answered within CONFIRM_P99_MS at p99, over at least half the answers its
                        rounds owe (a p99 over a few says nothing of the rest);
                      - the hold's balance refreshes (cmd 310) were all answered, and within REFRESH_P99_MS at p99, over
                        at least half the answers its rounds owe — three a player a round — and those of the lobbies that
                        do not bet showed that lobby's own gold, at least half of what the rounds owe them and never
                        fewer than CONFIRM_SAMPLES_MIN ("kept": one that shows another gold is the generator's problem,
                        refresh.balance.changed). What "right" does NOT see, and the check says so itself: only a lobby
                        whose balance never changes is compared, so a balance read BEFORE its ask is the same number
                        and passes; a bettor's is compared with nothing;
                      - the host answered every balance asked of it in the hold (its own realtime.balance.asks, over the
                        metrics lines that cover the hold — the one that closes after its end too): none failed, none
                        given up for the database budget, and as many answered as the refreshes' floor — "none failed"
                        is also what lines without the count say;
                      - the database holds the bets the run calls taken: the rows and the sum of game.bet for the
                        generator's players since the run began ("bets") are the report's taken and staked — and no more
                        rows than the bets lost with a socket or unanswered at the end, which the host may have taken;
                      - not one round was voided, none is stuck, the reconciliation is clean;
                      - the narrator told every close and every new round within NARRATOR_LAG_MS of its commit (the
                        gamehost's own taixiu.narrator.lag, the worst p99 of the hold's metrics lines);
                      - no more than LATE_ZONES_SHARE of the minigame sockets, for each round the hold touches, were sent
                        a snapshot because a close or a new round came too late for them (the gamehosts' own
                        taixiu.watch.behind|late in the hold's lines).
                    Everything else it prints is a "note": the ramp's numbers, each phase's balance refreshes, the
                    snapshots, the chat, the gamehost's own bet timings, and the generator's collections phase by phase —
                    with a CAVEAT when they paused it for more than GENERATOR_GC_SHARE of the hold: its latencies then
                    carry its own pauses.

The card tables (docs/THIET-KE-P6.md §5.18, step P6.8), on a stack staged with them: the record then carries "tables"
(load.sh, deploy/scripts/load-tables.sh) and the verdict adds, to V16 or to a switch:
  M5    always    each game host colour's database connections, sampled every 4 s from pg_stat_activity, never above
                  GAMEHOST_CONNECTIONS (its pool of 40 and 2 beside it)
  GW-M2 switch    the herd of lobby LogIns at the switch paid a standing read each: the new colour counted at least one
                  read (realtime.standing.reads|read) a lobby over the switch, and not one read went unread over the run —
                  a lobby LogIn answered without it, a tile's (313), or a table LogIn's that asked again (the host counts
                  them together); the herd's lobby LogIns were timed in the hold, and their p99 is at most GW_M2_FACTOR
                  times the same run's on a stack without the tables (--baseline)
  M4    v16       with seated players: some of them bet too (the same accounts), and the hold's bets were confirmed at a
                  p99 at most M4_FACTOR times the same run's without the tables (--baseline)
And with seated players (--tienlen-players; their name added to the run's: V16+V25, V9+V21):
  V25             the hold's tables played whole rounds — at least one a table every TABLE_ROUND_SECONDS — and its moves
                  were answered with their 251 within TABLE_MOVE_P99_MS at p99; no table problem of the generator's in any
                  phase, the wind-down's too (a move refused, a table socket lost, a tile unanswered, a table ping late);
                  every round being played at the end played out in the wind-down; V16: no seat missed in the hold — the
                  ramp's misses are printed, judged by nothing, as its latencies — and none stood up. From the database: every round the seated players were dealt in was
                  settled — none voided, playing or quarantined —, as many as the run saw end, the machine played no turn
                  for a seat, and at the end no table, no seat row open and every table stack empty; the reconciliation
                  clean (the tables' own when the run did not bet)
  V21   switch    the rounds in progress at the tables' switch played out on the old slot and were settled (one at least);
                  from AFTER_SWITCH_SECONDS after it every new seat and round was the new slot's (one of each at least)
A baseline that is not the same run without the tables — another kind, other steps or rate, a stack with the tables — is
said in the check's line, and the check fails.

Every verdict ends its notes with what the BOX was during the run, when it is given box.json (deploy/scripts/load-box.py):
the host's CPU over the hold and what the hypervisor stole of it, Caddy's and the generator's CPU per thousand frames —
a reference that does not depend on our code —, and for a pinned run (load.sh --pin) its cpusets and its slow statements
by kind. Notes: no check stands on them, and none is added — a run on a box that was stolen from is still a run, and a
pinned run is judged by the checks of an unpinned one (and never laid beside one: the note says so). But V16's two
latency checks — the bets answered, the balance refreshes answered — say in their OWN line, when they fail, that the box
was stolen from during the hold: the reader of a FAIL sees it without opening the notes.

Prints one line per check (ok / FAIL), then PASS or FAIL with the check's name. Exit 0 on PASS, 1 on FAIL.

  --failed-exactly verdict.txt <check>...   for load-self-test.sh: exit 0 only if the verdict's FAIL lines are exactly
                    these checks (each the start of one FAIL line's text), none missing and no other failing — a mutation
                    has to fail its own check and only what it sets off by construction, so a run that broke otherwise
                    (nothing came back, the database never answered) proves nothing (review P4.6 round 2: any FAIL of the
                    target check passed)

Standard library only. Usage: load-verdict.py [--baseline <run directory>] report.json disruption.json|taixiu.json
[metrics.log [box.json]]"""
import json
import os
import re
import sys
from datetime import datetime, timedelta

NAMES = {"switch": "V9", "deploy-api": "V10", "caddy-reload": "V11", "kill": "V13", "db-restart": "V8", "bus-loss": "bus", "stop": "V7"}
# What a kill or a switch is also called when its run bets on Tài Xỉu (docs/THIET-KE-P5.md §7); a stop is V7 either way.
TAIXIU_NAMES = {"kill": "V5", "switch": "V6"}
# Hold left after the disruption has ended, for what it set off to settle inside the measured phase.
SETTLE_SECONDS = {"switch": 30, "deploy-api": 20, "caddy-reload": 60, "kill": 60, "db-restart": 30, "bus-loss": 30, "stop": 60}
# A kill or a switch that met a live round of Tài Xỉu: the hold lasts that round's whole length more, and this margin, so
# the round has ended — settled or voided, at the latest when the next one is due — before "taiXiuAfter" is read; read
# earlier, a round still on its way reads as one that never ended.
ROUND_MARGIN_SECONDS = 10
RECONNECT_P95_MS = 3000
# What a crash may cost while its gamehost is down (V13, V8): openings refused or cut — Caddy's 502 while no gamehost
# answers, the gamehost's 503 while its database does not, a network error, an attempt the client's ping loop gave up — and
# logins cut off with no close frame (the process died) or given up. Nothing else: a close the SERVER sent during a login
# (1008, 1011, …) is a defect, whatever came of the retry (review P4.6 round 2: any login.closed:<code> passed before).
# Nothing of Tài Xỉu's either (V5), and each for a reason:
#   taixiu.bet.unanswered      a bet whose socket died is counted lost when the socket is replaced, never overdue; a bet
#                              the restarted host read, it answers
#   taixiu.bet.refused:busy    said to a zone not logged in (the generator bets only on a socket that logged in), by a full
#                              queue (10,000 bets), or for a batch that failed: a crash explains none of them — a bet that
#                              reaches the host before it has read the round is refused "closed", which is no problem
#   taixiu.bet.refused:session-ended, other-side, funds, too-fast, below-minimum
#                              the login, the side and the gold of a bettor are what they were before the crash
#   taixiu.bet.failed:<type>   a send that failed some other way than its socket breaking
CRASH_PROBLEM = re.compile(
    r"^(connect\.failed:(http-502|http-503|socket-[A-Za-z]+|WebSocketException|abandoned)"
    r"|login\.closed:(none|abandoned))$")
# What a full stop may cost (V7): what a crash may — while its only gamehost drains its sockets, then is down, an opening
# finds nobody listening — and a login closed with 1012: a socket the draining host still admitted is closed at once
# (SocketDrain.Join). Nothing of Tài Xỉu's: the stopping host answers every bet it reads until its sockets are closed.
STOP_PROBLEM = re.compile(
    r"^(connect\.failed:(http-502|http-503|socket-[A-Za-z]+|WebSocketException|abandoned)"
    r"|login\.closed:(none|abandoned|1012))$")
# game.round.status (V006_taixiu_rounds.sql).
OPEN, CLOSED, SETTLED, VOIDED, VOIDING = 1, 2, 3, 4, 5
STATUS = {OPEN: "open", CLOSED: "closed", SETTLED: "settled", VOIDED: "voided", VOIDING: "frozen to be refunded"}
# The status of the live round each --taixiu-phase of load.sh waits for.
PHASE_STATUS = {"betting": OPEN, "closing": OPEN, "paying": CLOSED}
# A switch or a stop aimed at a round's last seconds of betting (load.sh --taixiu-phase closing). With less than 5 s of
# betting left (RoundDriver.HandOverGuard) a driver told to stop no longer offers its open round to another host: it closes
# the round itself, at its time, and whoever takes the lease after that only settles it. The drill is that path, so the old
# host must be TOLD TO STOP inside it. load.sh notes the instant it called `docker stop`, on the host's clock — the
# database's container shares it — and that instant is judged against the round's close time:
#   at most 4 s before the close    a second inside the driver's guard. The driver reads the round after the signal has
#                                   reached it: with less time left than when the stop was sent, never more.
#   at least 1.5 s before the close SIGTERM has to reach the process, and its drain to stop the step loop and read the
#                                   round WHILE IT IS STILL OPEN. Sent later, the step loop may have closed the round
#                                   first, and the drain meets a closed round — the drill of --taixiu-phase paying. Nothing
#                                   the database keeps tells the two apart afterwards: the instant is all there is to judge.
# load-taixiu.sh waits until the round is 4 to 2 s from its close (its `guard`): the half second between the two lower
# bounds is for the look's way back and the call itself. tools/test_load_verdict.py holds the three windows to one another.
GUARD_SENT_AT_MOST_MS = 4000
GUARD_SENT_AT_LEAST_MS = 1500
# From a round's close to its settlement, at the earliest: the client's shake and the margin after it, so that no balance
# moves before the dice are shown (RoundDriver.SettleDelay = RoundParameters.ClientRevealDelay + RevealMargin: 6 s + 3 s;
# tools/test_load_verdict.py holds this number to theirs). A host that stops is held to it as any other: a drain never
# settles early (review P5 round 2, decision B).
SETTLE_AFTER_CLOSE_MS = 9000
# V8: what one gamehost may hold of the database (docs/THIET-KE-P4.md §4.3, §4.8): DatabaseGate's 24 interactive and 2
# background permits, then the bus's listener (its own connection, outside the pool) and sender and the health check —
# below its pool of 40 (+ the listener: 41), which a gamehost
# without its gate fills.
CONNECTION_BUDGET = 24 + 2 + 3
# V8: patch 5.1 spreads a socket's first attempt over 2 s, so no second holds much more than half the sockets; all at
# once, one second holds them all.
SPREAD_SHARE = 0.6
# V16 (docs/THIET-KE-P5.md §7): the record's kind of a run that bets with nothing disrupted.
V16 = "v16"
# The share of what the rounds owe that may go unsent or untaken: the scheduler's last tick of a window (20 ms of
# sending), the picks skipped because their bettor waited on its limit of bets — a problem of the generator's own past
# 1 % of the picks — and the few "closed" below.
SENT_TOLERANCE = 0.02
# "Betting closed" (E8-a) is the one refusal a run expects, and it expects few: a round's last bet is sent when the window
# ends — 5 s before the close with the defaults (45 s of 50) — so a bet refused "closed" spent those seconds on its way, or
# met a host whose view of the round was wrong. Three a round is room for the first (of 4,500 bets a round at V16's rates:
# 0.07 %); a host that refuses every bet so (load-self-test.sh v16-closed) is far past it.
CLOSED_PER_ROUND = 3
# docs/THIET-KE-P5.md §7, V16: a bet is confirmed within 50 ms at p99.
CONFIRM_P99_MS = 50
# A p99 says something of the hold's bets only when most of them are in it: at least this share of what the hold's whole
# rounds owe, and never fewer than a p99 needs to leave one answer out.
CONFIRM_SAMPLES_SHARE = 0.5
CONFIRM_SAMPLES_MIN = 100
# A balance refresh (cmd 310) is answered within this at p99 — ONE number, the lead's to set; the reasoning it stands on:
#  - what the client does with the answer (LobbyViewController.ts:2110-2119, :321-323): it writes the gold on the lobby's
#    label, at once, and keeps it as the gold it bets from — ALL-IN sends that very number as the stake. After a bet taken
#    (TaiXiuMessageHandler.ts:94) the client's gold is stale until the answer comes, and a player's next bet takes two
#    clicks at least — an amount, then ĐẶT CƯỢC: each bet zeroes the amount (TaiXiuGameView.ts:327-347). A quarter second
#    is below what two clicks take: the gold a player bets from is the ledger's by the time a hand can use it. At a 1004
#    the refund's line takes half a second to rise (TaiXiuGameView.ts:561), at a 1002 and at the reveal nothing waits on it;
#  - what was measured (BalanceReadBenchmarkTests, docs/THIET-KE-P4.md §4.3; a workstation busy with other work): read
#    together (BalanceReader), a refresh of a herd of 10,000 waits 7 to 13 ms at p99 INSIDE the reader when the pool is
#    busy with the herd's own frames (11 to 34 ms when the herd finds the pool asleep), and has its answer in hand 29 to
#    64 ms after it asked, at p99 (one read an ask: the herd took 0.6 to 0.7 s there, and a refresh 0.7 s at p50, 2.3 s
#    at p99 on staging, V16 run 2). Neither number is "the host's share" of the bound: that is the host's own
#    realtime.refresh.duration — a cmd 310 from its frame read off its socket to its answer queued for sending — which
#    also holds the frame's wait for its socket's turn, at the very moment the host tells 10,000 zones a 1002 or a
#    1004. The rest of the bound is the way there and back: the send queue, the proxy, and the generator itself.
REFRESH_P99_MS = 250
# What a round owes of them: every lobby asks at its 1002, at its 1004 and when it reveals the dice (TaiXiuLoadOptions
# .RefreshMoney), whether it bets or not; a bettor's once more after each bet taken.
REFRESHES_PER_ROUND = 3
# From a transition's COMMIT to the narrator telling it: a host learns of it by its next read of the round (every
# 250 ms, TaiXiuRoundView.PollInterval) and that read's own time — the half second docs/THIET-KE-P5.md §4.3 counts on for
# the settlement and §4.9 holds the narrator to.
NARRATOR_LAG_MS = 500
# A zone whose turn comes more than a second after a close or an opening is sent a snapshot in place of the frames (the
# gamehost counts it: taixiu.watch.behind, reason "late"): no shake, no toast for that player. The narrator itself retells
# from 0.7 s of lateness, so a frame it tells has 0.3 s and more to reach its zone's turn: on a host that keeps up, none
# is late. This share of the minigame sockets, for each round the hold touches, is room for a socket whose own work was
# slow — a room whose fan-out does not keep up is far past it (every zone, twice a round).
LATE_ZONES_SHARE = 0.01
# The generator times every answer in its own process: while its collector pauses it, an answer waits unread. Paused for
# more than this share of a phase — half of the 1 % a p99 leaves out — its p99 may be its own pause: said, never failed.
GENERATOR_GC_SHARE = 0.005
# --- The card tables (docs/THIET-KE-P6.md §5.18) ---------------------------------------------------------------------------
# A table plays a round in about half a minute at the generator's own think (300 ms to 1.5 s): some 26 moves at a table
# of two, the result's 6.5 s, a start. The hold owes each table one round in this many seconds at least: four times that.
TABLE_ROUND_SECONDS = 120
# V25: a move answered with its 251, at the generator, within this at p99 (§5.18, "Mục tiêu").
TABLE_MOVE_P99_MS = 50
# M4: a bet's confirmation p99 with seated bettors, at most this times the same run's without the tables (§5.18).
M4_FACTOR = 1.2
# M5: a game host's database connections — its pool of 40 and 2 beside it (§5.18).
GAMEHOST_CONNECTIONS = 40 + 2
# GW-M2 (docs/soat/p5/findings.md): a lobby LogIn on a host with the tables reads its player's standing too — one more
# statement and one more pass at the database's door, about 2 passes a login against 1.15 without. The herd's p99 may
# grow by that and no more: twice the same herd's without the tables. The lead's number to set.
GW_M2_FACTOR = 2.0
# What the generator counts as a table problem (TienLenLoad): table.move.refused, table.lost:<code>,
# table.tile.unanswered, table.ping.timeout.
TABLE_PROBLEM = re.compile(r"^table\.")
# The last of a seat's misses that is never a cost of a switch: its round not played out within the wind-down.
LATE_WIND_DOWN = "wind-down:late"


def when(text):
    """ISO 8601: .NET writes 7 fractional digits, Python reads at most 6."""
    return datetime.fromisoformat(re.sub(r"(\.\d{6})\d+", r"\1", text.strip().replace("Z", "+00:00")))


class Verdict:
    def __init__(self):
        self.lines = []
        self.failed = False

    def check(self, passed, text):
        self.lines.append(("ok   " if passed else "FAIL ") + text)
        self.failed = self.failed or not passed

    def note(self, text):
        """What the reader must know that is no check: nothing was there to judge."""
        self.lines.append("note " + text)


def total(phases, field):
    """A per-phase dictionary of counts, summed over the phases."""
    summed = {}
    for phase in phases:
        for key, value in phase[field].items():
            summed[key] = summed.get(key, 0) + value
    return summed


def last_hold(report):
    measured = [p for p in report["phases"] if p["name"] != "shutdown"]
    hold = measured[-1] if measured else None
    return hold if hold and hold["name"] == "hold-%d" % report["settings"]["steps"][-1] else None


def server_counts(lines, container, start, end):
    """The game host's own metrics lines of one container between two instants: counter sums, timing counts."""
    counts, timings = {}, {}
    for line in lines:
        if line.get("Container") != container or not (start <= when(line["Timestamp"]) <= end):
            continue
        message = line["Message"]
        snapshot = json.loads(message[message.find("{"):])
        for key, value in snapshot["counts"].items():
            counts[key] = counts.get(key, 0) + value
        for key, timing in snapshot["timings"].items():
            timings[key] = timings.get(key, 0) + timing["count"]
    return counts, timings


def line_snapshot(line):
    """What one metrics line carries: its counters, timings and the rest."""
    message = line["Message"]
    return json.loads(message[message.find("{"):])


def line_counts(line):
    """The counters of one metrics line."""
    return line_snapshot(line)["counts"]


def worst_timing(lines, name, start, end):
    """One timing over the gamehosts' lines whose instant falls between two: its samples, and the worst p99 and max any
    one line carries (None: no sample)."""
    count, p99, largest = 0, None, None
    for line in lines:
        if not (start <= when(line["Timestamp"]) <= end):
            continue
        timing = line_snapshot(line).get("timings", {}).get(name)
        if not timing or not timing.get("count"):
            continue
        count += timing["count"]
        # A line that counted samples and gives no percentile for them leaves the worst as it is: none at all, and the
        # check that asks for one fails.
        p99 = max((value for value in (p99, timing.get("p99")) if value is not None), default=None)
        largest = max((value for value in (largest, timing.get("max")) if value is not None), default=None)
    return count, p99, largest


def counts_covering(lines, start, end):
    """Counter sums over the gamehosts' lines that cover a stretch of time to its END. A line is stamped when it is
    written and counts the seconds before its stamp ("seconds"): the stretch's last seconds are in the first line
    stamped after its end, which is taken — the seconds after the end that it also counts are the shutdown's, when
    the run asks for nothing. At the other side nothing is added: the first line stamped inside the stretch also
    counts the seconds before it, and no line can be cut in two."""
    counts = {}
    for line in lines:
        stamped = when(line["Timestamp"])
        covered = line_snapshot(line).get("seconds") or 0
        if start <= stamped and stamped - timedelta(seconds=covered) < end:
            for key, value in line_counts(line).items():
                counts[key] = counts.get(key, 0) + value
    return counts


def run_counts(lines):
    """Counter sums over every metrics line given: every container, the whole run."""
    counts = {}
    for line in lines:
        for key, value in line_counts(line).items():
            counts[key] = counts.get(key, 0) + value
    return counts


def number(value):
    """A whole number of the record, or None (a boolean is no number)."""
    return value if isinstance(value, int) and not isinstance(value, bool) else None


def status_name(status):
    return STATUS.get(status, "in no known status (%s)" % status)


def settle_seconds(kind, live):
    """The hold a disruption needs after it: its own, and for a kill or a switch that met a live round of Tài Xỉu, that
    round's whole length (ROUND_MARGIN_SECONDS)."""
    if kind in TAIXIU_NAMES and live:
        length_ms = (number(live.get("betMs")) or 0) + (number(live.get("payMs")) or 0)
        return max(SETTLE_SECONDS[kind], length_ms // 1000 + ROUND_MARGIN_SECONDS)
    return SETTLE_SECONDS[kind]


def driver_at_close(live, taixiu):
    """Whether a driver was there when the open round a kill met had to close, told from the looks at the lease while
    its epoch had not moved (load-taixiu.sh lease) — never from what the round became, which is what is being judged.
    (True, why): the round was seen closed under the old epoch — the process that died had closed it; or the epoch had
    moved by the close time — the restarted process held the lease. (False, why): after the kill had returned and past
    the close time, the round was still open and the epoch had not moved — nobody was there. (None, why): no look fell
    where it could tell."""
    lease = taixiu.get("lease") or {}
    closes, dead = number(live.get("closesAtMs")), number(taixiu.get("killedMs"))
    changed, still_open, seen_closed = (number(lease.get(key)) for key in ("firstChangedMs", "lastUnchangedOpenMs", "lastUnchangedClosedMs"))
    if closes is None:
        return None, "the record does not say when it closes"
    if seen_closed is not None:
        return True, "the process that held lease epoch %s had closed it before it died" % lease.get("before")
    if changed is not None and changed <= closes:
        return True, "the lease was held again (epoch %s -> %s) %d ms before its close" % (lease.get("before"), lease.get("after"), closes - changed)
    if still_open is not None and dead is not None and still_open >= max(closes, dead):
        return False, "%d ms past its close it was still open and the lease not taken back" % (still_open - closes)
    return None, "no look at the lease fell where it could tell whether a driver was there at its close"


def e7_end(live, taixiu):
    """How the owner's E7 ends the round a kill met (docs/THIET-KE-P5.md §4.8), and why: SETTLED, VOIDED, or None when
    the looks at the lease cannot tell."""
    if live.get("status") == CLOSED:
        return SETTLED, "its result was told: a closed round is always settled"
    if live.get("status") == VOIDING:
        return VOIDED, "it was frozen to be refunded"
    there, why = driver_at_close(live, taixiu)
    if there is None:
        return None, why
    return (SETTLED, why + ": it goes on") if there else (VOIDED, why + ": it is voided and refunded")


def sent_in_guard(verdict, told, live, taixiu):
    """A switch or a stop aimed at a round's last seconds: the old host was told to stop inside the window in which its
    driver closes the round itself (GUARD_SENT_AT_MOST_MS). Outside it, the run missed its moment."""
    sent, closes = number(taixiu.get("stopSentMs")), number((live or {}).get("closesAtMs"))
    before = None if sent is None or closes is None else closes - sent
    inside = before is not None and GUARD_SENT_AT_LEAST_MS <= before <= GUARD_SENT_AT_MOST_MS
    if inside:
        how = "%d ms before round #%s's close" % (before, live.get("sid"))
    elif before is None:
        how = "it missed its moment: the record does not say %s" % ("when the stop was sent" if sent is None else "when a live round closes")
    else:
        how = "it missed its moment: sent %d ms %s round #%s's close, which is no run of this drill: run it again" % (
            abs(before), "before" if before >= 0 else "AFTER", live.get("sid"))
    verdict.check(inside, "%s inside the driver's guard, %d to %d ms before the close, where it closes the round itself: %s"
                  % (told, GUARD_SENT_AT_MOST_MS, GUARD_SENT_AT_LEAST_MS, how))


def closed_at(tally):
    """When the round a disruption met was CLOSED — its bets frozen with dice, never to be refunded — or None: closed_at is
    also when a round was frozen to be voided (V006), so the round's end tells which."""
    ended = tally.get("round") or {}
    return number(ended.get("closedAtMs")) if ended.get("status") in (CLOSED, SETTLED) and ended.get("voidedAtMs") is None else None


def closed_at_its_time(verdict, live, tally):
    """The round met in its last seconds was closed, at or after its close time."""
    closes, closed = number(live.get("closesAtMs")), closed_at(tally)
    ended = (tally.get("round") or {}).get("status")
    verdict.check(closes is not None and closed is not None and closed >= closes,
                  "the round it met was closed at its time, never frozen to be refunded: %s; it ended %s"
                  % ("it was not closed" if closed is None else "the record does not say when it closes" if closes is None
                     else "closed %d ms %s its close time" % (abs(closed - closes), "after" if closed >= closes else "BEFORE"), status_name(ended)))


def settled_after_the_reveal(verdict, tally):
    """The round met in its last seconds was settled no earlier than SETTLE_AFTER_CLOSE_MS after it closed."""
    closed, settled = closed_at(tally), number((tally.get("round") or {}).get("settledAtMs"))
    waited = None if closed is None or settled is None else settled - closed
    verdict.check(waited is not None and waited >= SETTLE_AFTER_CLOSE_MS,
                  "the round it met was settled no earlier than %d ms after it closed, once every client had shown the dice: %s"
                  % (SETTLE_AFTER_CLOSE_MS, "it was not closed and settled" if waited is None else "settled %d ms after" % waited))


def taken_once_closed(verdict, then, tally):
    """A switch in a round's last seconds: the lease was taken after the round was closed — so the old colour closed it."""
    epoch_then, epoch_after = number(then.get("leaseEpoch")), number(tally.get("leaseEpoch"))
    closed, acquired = closed_at(tally), number(tally.get("leaseAcquiredAtMs"))
    if epoch_then is None or epoch_after is None or epoch_after <= epoch_then:
        passed, how = False, "the lease's epoch went %s -> %s: nobody took it, and the stamp it carries is no new holder's" % (epoch_then, epoch_after)
    elif closed is None or acquired is None:
        passed, how = False, "the record does not say when the %s" % ("round was closed" if closed is None else "lease was taken")
    else:
        # The stamp (game.lease.acquired_at) is the instant since which the lease's holder has held it WITHOUT A GAP: an
        # acquisition asked again by its own holder — its first answer lost — moves the epoch and keeps the stamp (review
        # P5.6 round 4, D4-1), so a healthy hand-over may show the epoch up by two. The epoch's arithmetic is not judged:
        # the stamp against the round's close is. (What the stamp cannot tell apart from that: a holder that had the lease
        # before the close, let it run out for a whole lifetime, and took it again after — a lapse the run's other checks
        # would have to pass too.)
        passed = acquired > closed
        how = "its holder has held it since %d ms %s the close (epoch %s -> %s)" % (
            abs(acquired - closed), "after" if passed else "BEFORE", epoch_then, epoch_after)
    verdict.check(passed, "the old colour had closed the round when the new one took the lease, and the new one only settled it: %s" % how)


def box_notes(verdict, box):
    """What the box was during the run — the host's CPU and what the hypervisor stole of it, a reference that does not
    depend on our code, pinned or not (deploy/scripts/load-box.py wrote the sentences into box.json): SAID, judged by
    nothing. A run on a box that was stolen from is still a run; its latencies are not another run's."""
    if not isinstance(box, dict):
        verdict.note("the box: nothing was recorded of it for this run (no box.json): nothing says whether it was stolen from, or pinned")
        return
    for note in box.get("notes") or ["the box: its record says nothing (box.json has no notes)"]:
        verdict.note(note)


def stolen_from(box):
    """What a latency check that FAILS says in its own line when the box was stolen from during the hold: its reader must
    see it without opening the notes. Empty for a box that was not, or that nobody recorded."""
    hold = box.get("hold") if isinstance(box, dict) else None
    if not isinstance(hold, dict) or hold.get("stolen") is not True:
        return ""
    steal = hold.get("steal") or {}
    return ("; THE BOX WAS STOLEN FROM during the hold (steal avg %s %%, worst window %s %%): this number is not comparable with another run's"
            % (steal.get("avg"), steal.get("max")))


def judge(report, facts, metrics=None, box=None, baseline=None):
    kind = facts.get("kind")
    if kind == V16:
        return judge_v16(report, facts, metrics, box, baseline)
    if kind not in NAMES:
        raise ValueError("unknown disruption %r" % kind)
    verdict = Verdict()
    settings = report["settings"]
    expected_sockets = settings["steps"][-1] * (2 if settings["miniGame"] else 1)
    # A bettor's gold moves with its bets (Tài Xỉu, V16): only the others' lobbies must come back to their first gold. A
    # report from before P5.5 has no bettors.
    # Nor is a seated player's (the tables, P6.8): its stacks move it; its bettors are counted among Tài Xỉu's already.
    tables = settings.get("tables") or {}
    keeping = settings["steps"][-1] - (settings.get("taiXiu") or {}).get("bettors", 0) - (tables.get("players", 0) - tables.get("bettors", 0))
    problems = report["problems"]
    # Tài Xỉu, in the record of a kill, a switch or a stop whose run bet (load.sh): the game when the disruption met it —
    # its live round, if any — and the game once the run had ended, with how that round ended.
    taixiu = facts.get("taiXiu") if isinstance(facts.get("taiXiu"), dict) else None
    then = (taixiu or {}).get("then") or {}
    live = then.get("round") if isinstance(then.get("round"), dict) else None
    phase = (taixiu or {}).get("phase")
    tally = facts.get("taiXiuAfter") if isinstance(facts.get("taiXiuAfter"), dict) else {}
    ended = (tally.get("round") or {}).get("status")
    was = "no round was live" if live is None else "round #%s was %s" % (live.get("sid"), status_name(live.get("status")))

    # Common: it ran, it worked, under the full load, with time left.
    verdict.check(facts.get("ok") is True, "the %s ran and succeeded (disruption.log)" % kind)
    hold = last_hold(report)
    verdict.check(hold is not None, "the run's last measured phase is the hold of its last step")
    if hold is not None and facts.get("at") and facts.get("done"):
        start, end = when(hold["startedAt"]), when(hold["endedAt"])
        settle = settle_seconds(kind, live)
        verdict.check(start <= when(facts["at"]) <= end, "the %s began inside the last hold (%s .. %s)" % (kind, hold["startedAt"], hold["endedAt"]))
        verdict.check(when(facts["done"]) + timedelta(seconds=settle) <= end, "the hold lasted %d s more after the %s ended" % (settle, kind))
    if metrics is not None:
        bus_checks(verdict, metrics)

    # The gamehost a disruption started anew — the colour switched to, the process killed and restarted, the one restarted
    # beside the database, the one stopped and started again — listens on the bus again: a colour whose bus never connected
    # kicks nobody and pushes no balance, and nothing else here would see it (review P4.6 round 3).
    started = {"switch": (facts.get("after") or {}).get("container"), "kill": facts.get("container"), "db-restart": facts.get("container"),
               "stop": facts.get("container")}
    if kind in started and metrics is not None and facts.get("at") and facts.get("done"):
        counts, _ = server_counts(metrics, started[kind], when(facts["at"]), when(facts["done"]) + timedelta(seconds=SETTLE_SECONDS[kind]))
        connections = counts.get("cluster.bus.connections", 0)
        verdict.check(connections >= 1, "the gamehost started anew connected to the bus: %d connection(s) in %s's lines" % (connections, started[kind]))

    if kind == "switch":
        verdict.check(settings["reconnect"] is True, "the generator reconnected as patch 5.1 does")
        verdict.check(not problems, "no opening refused, no login failed, no pong late, none left down: %s" % (problems or "none"))
        recovered = total(report["phases"], "recovered")
        verdict.check(set(recovered) == {"1012"}, "every socket ended with 1012, the drain's: %s" % (recovered or "none"))
        # Came back, however it ended: the drain's 1012 is the check above. Counting only 1012 here, a run in which no socket
        # came back failed exactly where one whose sockets all came back undrained did (review P4.6 round 2).
        verdict.check(sum(recovered.values()) >= expected_sockets,
                      "all %d sockets came back (%d)" % (expected_sockets, sum(recovered.values())))
        if hold is not None:
            verdict.check(sum(hold["recovered"].values()) == sum(recovered.values()), "every reconnect fell in the last hold")
            p95 = hold["reconnect"]["p95"]
            verdict.check(p95 is not None and p95 <= RECONNECT_P95_MS, "reconnect p95 %s ms <= %d ms" % (p95, RECONNECT_P95_MS))
        before, after = facts.get("before", {}), facts.get("after", {})
        verdict.check(before.get("container") != after.get("container"), "the serving colour changed: %s -> %s" % (before.get("container"), after.get("container")))
        verdict.check(before.get("runningAfter") is False, "the old colour is stopped")
        if taixiu is not None:
            # V6: a switch never voids a round — the old colour hands the round over to the new one, which goes on with it.
            if phase is not None:
                verdict.check(live is not None and live.get("status") == PHASE_STATUS.get(phase),
                              "the old colour was told to stop in the round's %s phase: %s" % (phase, was))
            if phase == "closing":
                sent_in_guard(verdict, "the old colour was told to stop", live, taixiu)
            voided, settled = number(tally.get("voided")), number(tally.get("settled"))
            # Seen to have looked: "none voided" is also what a count over no round at all says.
            verdict.check(voided == 0 and settled is not None and settled >= 1,
                          "not one round was voided during the run: %s voided, %s settled since it started" % (voided, settled))
            if live is None:
                verdict.note("no round was live when the old colour was told to stop: none to hand over")
            else:
                verdict.check(ended == SETTLED, "the round live at the switch was settled: %s, and ended %s" % (was, status_name(ended)))
            # The epoch moved: another process drives the rounds. That it was handed over, not taken once it had lapsed with
            # the round refunded meanwhile, is what the two checks above say.
            epoch_then, epoch_after = number(then.get("leaseEpoch")), number(tally.get("leaseEpoch"))
            verdict.check(epoch_then is not None and epoch_after is not None and epoch_after > epoch_then,
                          "the new colour took the lease: its epoch went %s -> %s" % (epoch_then, epoch_after))
            if phase == "closing" and live is not None:
                # In the round's last seconds the old colour does not hand an OPEN round over: it closes it, and the new one
                # settles it — once every client has shown the dice, as any settlement.
                closed_at_its_time(verdict, live, tally)
                taken_once_closed(verdict, then, tally)
                settled_after_the_reveal(verdict, tally)

    elif kind == "deploy-api":
        verdict.check(settings["reconnect"] is False, "the generator counted every end as a problem")
        verdict.check(not problems, "not one socket ended or failed: %s" % (problems or "none"))
        gamehost, api = facts.get("gamehost", {}), facts.get("api", {})
        ids = [gamehost.get(k) for k in ("before", "probe", "after")]
        verdict.check(len(set(ids)) == 1 and ids[0] not in (None, "none"), "the gamehost's container stayed the same throughout")
        ids = [api.get(k) for k in ("before", "probe", "after")]
        verdict.check(len(set(ids)) == 3 and "none" not in ids and None not in ids, "the api's container was new after each rollout")

    elif kind == "caddy-reload":
        verdict.check(settings["reconnect"] is False, "the generator counted every end as a problem")
        verdict.check(not problems, "not one socket ended or failed: %s" % (problems or "none"))

    elif kind == "bus-loss":
        verdict.check(settings["reconnect"] is False, "the generator counted every end as a problem")
        verdict.check(not problems, "not one socket ended or failed: %s" % (problems or "none"))
        ended = facts.get("listenersEnded")
        verdict.check(isinstance(ended, list) and len(ended) == facts.get("losses") and all(n == 1 for n in ended),
                      "each cut ended the gamehost's one listener: %s per cut" % (ended,))
        # Per cut too, the last one included: counts summed over the window passed a last cut the listener never came back
        # from, an extra reconnection after another making up the number (review P4.6 round 3).
        back = facts.get("listenersBack")
        verdict.check(isinstance(back, list) and len(back) == facts.get("losses") and all(b is True for b in back),
                      "the listener was back, listening, within 15 s of each cut: %s" % (back,))
        if metrics is None:
            verdict.check(False, "the gamehost's metrics lines were given")
        elif facts.get("at") and facts.get("done"):
            counts, timings = server_counts(metrics, facts.get("container"), when(facts["at"]),
                                            when(facts["done"]) + timedelta(seconds=SETTLE_SECONDS[kind]))
            losses = facts.get("losses") or 0
            # Its listener's connections: realtime.bus.resyncs also counts the resyncs of a payload unread or dropped, and
            # one of those in the window passed a cut the listener never came back from (review P4.6 round 2).
            connections = counts.get("cluster.bus.connections", 0)
            verdict.check(connections >= losses, "the bus came back after each cut: %d connections for %d cuts" % (connections, losses))
            lobbies = timings.get("realtime.lobby.resync.duration", 0)
            # Every connection resyncs the lobbies: counted against the connections, an extra one after a cut made up for a
            # re-read missing after another (review P4.6 round 3).
            verdict.check(lobbies >= max(connections, losses),
                          "the lobbies resynced after each connection: %d re-reads for %d connections (%d cuts)" % (lobbies, connections, losses))

    elif kind == "db-restart":
        verdict.check(settings["reconnect"] is True, "the generator reconnected as patch 5.1 does")
        others = {k: v for k, v in problems.items() if not CRASH_PROBLEM.match(k)}
        verdict.check(not others, "no problem but openings refused and logins cut off while it was down: %s" % (others or "none"))
        recovered = total(report["phases"], "recovered")
        verdict.check(sum(recovered.values()) >= expected_sockets,
                      "every socket logged in again: all %d came back (%d)" % (expected_sockets, sum(recovered.values())))
        # Ended with 1008 and came back, or closed with 1008 during its login (and retried).
        closed1008 = recovered.get("1008", 0) + problems.get("login.closed:1008", 0)
        verdict.check(closed1008 == 0, "no socket closed with 1008 (%d)" % closed1008)
        kept = sum(p.get("balancesKept", 0) for p in report["phases"])
        verdict.check(kept >= keeping, "every lobby that does not bet came back to the gold it showed first (%d of %d)" % (kept, keeping))
        verdict.check(facts.get("databaseAnswered") is True and facts.get("healthyAgain") is True,
                      "the database answered after its start and %s is healthy again" % facts.get("container"))
        peak = facts.get("connectionsPeak")
        verdict.check(isinstance(peak, int) and 0 < peak <= CONNECTION_BUDGET,
                      "the gamehost's database connections stayed within its gate: peak %s <= %d" % (peak, CONNECTION_BUDGET))
        if facts.get("killedAt") and facts.get("done"):
            first, last = int(when(facts["killedAt"]).timestamp()), int(when(facts["done"]).timestamp())
            inside = {int(second): n for second, n in report.get("reconnectAttempts", {}).items() if first <= int(second) <= last}
            attempts, busiest = sum(inside.values()), max(inside.values(), default=0)
            verdict.check(attempts >= expected_sockets and busiest <= SPREAD_SHARE * expected_sockets,
                          "the attempts at the door were spread: %d in all, at most %d in one second (<= %.0f%% of %d sockets)"
                          % (attempts, busiest, SPREAD_SHARE * 100, expected_sockets))

    elif kind == "stop":
        verdict.check(settings["reconnect"] is True, "the generator reconnected as patch 5.1 does")
        others = {k: v for k, v in problems.items() if not STOP_PROBLEM.match(k)}
        verdict.check(not others, "no problem but openings refused and logins cut off or closed with 1012 while it was stopped: %s" % (others or "none"))
        recovered = sum(total(report["phases"], "recovered").values())
        verdict.check(recovered >= expected_sockets, "all %d sockets came back (%d)" % (expected_sockets, recovered))
        kept = sum(p.get("balancesKept", 0) for p in report["phases"])
        verdict.check(kept >= keeping, "every lobby that does not bet came back to the gold it showed first (%d of %d)" % (kept, keeping))
        # Exit code 0: the process ended its drain and left; killed by Docker at the end of its grace, it is 137.
        verdict.check(facts.get("exited") is True and facts.get("exitCode") == 0 and facts.get("healthyAgain") is True,
                      "%s stopped by itself within its grace (exit code %s) and was started again, healthy" % (facts.get("container"), facts.get("exitCode")))
        if taixiu is None:
            verdict.check(False, "the stop's record carries the game's facts (taiXiu: load.sh --taixiu-bets-per-second)")
        else:
            # V7: with nobody to take the lease it offers, the driver ends its round before the process exits (E7).
            at_exit = taixiu.get("atExit") if isinstance(taixiu.get("atExit"), dict) else None
            if phase is not None:
                verdict.check(live is not None and live.get("status") == PHASE_STATUS.get(phase), "the stop met the round in its %s phase: %s" % (phase, was))
            if phase == "closing":
                sent_in_guard(verdict, "the stop was sent", live, taixiu)
            if live is None:
                verdict.note("no round was live when the stop began: none to end")
            else:
                # An open round is refunded — or, met in its last 8 s (RoundDriver.HandOverGuard, 5 s, which the round comes
                # within while the drain waits HandOverWait, 3 s, for a successor), closed at its time and then settled:
                # --taixiu-phase betting, 15 s from the close at least, wants the first; closing, inside the last 5 s, the
                # second; unaimed, either. A closed one is settled — when it is due, 9 s after its close: the drain waits
                # for that before the container exits.
                wanted = {CLOSED: {SETTLED}, VOIDING: {VOIDED}}.get(live.get("status"),
                                                                    {"betting": {VOIDED}, "closing": {SETTLED}}.get(phase, {SETTLED, VOIDED}))
                at_the_exit = (at_exit or {}).get("watched")
                verdict.check(at_the_exit in wanted, "the round the stop met was ended before the container had exited: %s, and %s at the exit (E7: %s)"
                              % (was, status_name(at_the_exit), " or ".join(STATUS[s] for s in sorted(wanted))))
                if phase == "closing":
                    # Closed by the stopping driver at its time; and, with nobody to take the lease, settled by it before
                    # it exits — no earlier than any other settlement: the clients it still serves have not shown the dice.
                    closed_at_its_time(verdict, live, tally)
                    settled_after_the_reveal(verdict, tally)
                elif live.get("status") == CLOSED or (phase is None and at_the_exit == SETTLED):
                    # A round met closed — aimed at (paying) or not — is the stopping driver's to settle as well, and so
                    # is the open one an unaimed stop met in its last seconds and closed: no earlier either, the drain
                    # waits for the settlement to be due. (An open round refunded has no settlement to ask about.)
                    settled_after_the_reveal(verdict, tally)
            still_live = (at_exit or {}).get("round")
            verdict.check(at_exit is not None and still_live is None, "no round was live once the container had exited: %s" % (
                "the game was not read then" if at_exit is None else "none" if still_live is None
                else "round #%s was %s" % (still_live.get("sid"), status_name(still_live.get("status")))))
            opened = number(tally.get("openedAfter"))
            verdict.check(opened is not None and opened >= 1, "a new round opened after the restart: %s" % opened)

    else:  # kill
        verdict.check(settings["reconnect"] is True, "the generator reconnected as patch 5.1 does")
        others = {k: v for k, v in problems.items() if not CRASH_PROBLEM.match(k)}
        verdict.check(not others, "no problem but openings refused and logins cut off while it was down: %s" % (others or "none"))
        recovered = sum(total(report["phases"], "recovered").values())
        verdict.check(recovered >= expected_sockets, "all %d sockets came back (%d)" % (expected_sockets, recovered))
        kept = sum(p.get("balancesKept", 0) for p in report["phases"])
        verdict.check(kept >= keeping, "every lobby that does not bet came back to the gold it showed first (%d of %d)" % (kept, keeping))
        verdict.check(facts.get("restartsAfter") == (facts.get("restartsBefore") or 0) + 1 and facts.get("healthyAgain") is True,
                      "Docker restarted %s once, healthy again" % facts.get("container"))
        verdict.check(facts.get("leftoverConnections") == 0, "no database connection of the dead process left (%s)" % facts.get("leftoverConnections"))
        if taixiu is not None:
            # V5: the round the kill met ends the way E7 decides (that it ends one way only is the database's: its trigger
            # lets a round go 1 -> 2 -> 3 or 1 -> 5 -> 4, never both).
            if phase is not None:
                met = live is not None and live.get("status") == PHASE_STATUS.get(phase)
                there, why = driver_at_close(live, taixiu) if met and phase != "paying" else (None, "")
                if phase == "betting":
                    verdict.check(met and there is True, "the kill fell in betting and the driver was back before the round's close: %s; %s" % (was, why))
                elif phase == "closing":
                    verdict.check(met and there is False, "the kill made the driver miss the round's close: %s; %s" % (was, why))
                else:
                    verdict.check(met, "the kill fell between the round's close and its settlement: %s" % was)
            if live is None:
                verdict.note("no round was live when the kill fell: none for E7 to end")
            else:
                wanted, why = e7_end(live, taixiu)
                verdict.check(wanted is not None and ended == wanted, "the round the kill met ended as the owner's E7 decides: %s; %s; it ended %s%s"
                              % (was, why, status_name(ended), "" if wanted is None else " (E7: %s)" % STATUS[wanted]))

    if taixiu is not None or "reconciliationClean" in facts:
        game_checks(verdict, tally, facts)
    tables_checks(verdict, report, facts, metrics, box, kind, baseline)

    box_notes(verdict, box)
    return summed(verdict, NAMES[kind] + ("+" + TAIXIU_NAMES[kind] if taixiu is not None and kind in TAIXIU_NAMES else "")
                  + ("+V21" if kind == "switch" and seated(report) else ""), kind)


def bus_checks(verdict, metrics):
    """The gamehosts' metrics lines, whatever the run did: their buses read everything."""
    # The bus's numbers are printed at 0 too: a container whose lines carry none would read as "every payload read"
    # below — no lines at all, or a bus the line no longer reaches (review P4.6 round 3).
    containers = sorted({line.get("Container") for line in metrics})
    bare = [c for c in containers if not any(line.get("Container") == c and "cluster.bus.unreadable" in line_counts(line) for line in metrics)]
    verdict.check(bool(containers) and not bare,
                  "the gamehosts' lines carry their bus's numbers: %d container(s), without them: %s" % (len(containers), bare or "none"))
    # Each is followed by a resync, whose kicks and pushes pass every other check in time: every payload unreadable — a
    # codec changed under a gamehost still serving — showed nowhere (review P4.6 round 2).
    counts = run_counts(metrics)
    lost = {key: counts.get(key, 0) for key in ("cluster.bus.unreadable", "cluster.bus.overflowed")}
    verdict.check(not any(lost.values()), "the bus read every payload it received and kept up with them: %s" % lost)


def game_checks(verdict, tally, facts):
    """A run that bet on Tài Xỉu, whatever was done to it: the game keeps its schedule, and every coin is where the ledger
    and the rounds say (the worker's `reconcile`, run by load.sh once the run has ended)."""
    stuck = number(tally.get("stuck"))
    verdict.check(stuck == 0, "no round is stuck past its schedule: %s" % ("the game was not read after the run" if stuck is None else stuck or "none"))
    verdict.check(facts.get("reconciliationClean") is True,
                  "the ledger and the rounds reconciled clean after the run: %s" % (facts.get("reconciliation") or "no answer"))


def seated(report):
    """The players the run seated at the card tables (0: none, or a report from before P6.8)."""
    return number((report["settings"].get("tables") or {}).get("players")) or 0


def tables_of(phase):
    """A phase's numbers of the tables, or those of a phase that had none."""
    return phase.get("tables") or {"rounds": 0, "missed": {}, "stoodUp": 0, "move": {"count": 0, "p50": None, "p99": None, "max": None}}


def baseline_check(verdict, report, baseline, kind, name, what, p99_of, factor, box):
    """A latency of this run, with the tables, against the same run's without them (load.sh --baseline): at most
    factor times it. Without a baseline nothing is judged, and the check fails: a ratio needs both sides."""
    ours = p99_of(report)
    if baseline is None:
        verdict.check(False, "%s: %s p99 %s ms with the tables; no baseline was given (load.sh --baseline STAMP: the same run on a stack "
                             "without the tables): not judged" % (name, what, ours))
        return
    stamp, base_report, base_facts = baseline
    differs = []
    if not isinstance(base_report, dict) or not isinstance(base_facts, dict):
        differs.append("its report or its record could not be read")
        theirs = None
    else:
        theirs = p99_of(base_report)
        if base_facts.get("kind") != kind:
            differs.append("it is a %s run, not a %s" % (base_facts.get("kind"), kind))
        if "tables" in base_facts:
            differs.append("its stack had the tables")
        if base_report["settings"].get("steps") != report["settings"].get("steps"):
            differs.append("its steps were %s" % base_report["settings"].get("steps"))
        rate = (report["settings"].get("taiXiu") or {}).get("betsPerSecond")
        if (base_report["settings"].get("taiXiu") or {}).get("betsPerSecond") != rate:
            differs.append("its bets were not %s a second" % rate)
    passed = not differs and ours is not None and theirs is not None and ours <= factor * theirs
    verdict.check(passed, "%s: %s p99 %s ms with the tables, at most %g x %s ms without them (run %s)%s%s"
                  % (name, what, ours, factor, theirs, stamp, "; the baseline is no such run: " + ", ".join(differs) if differs else "",
                     "" if passed else stolen_from(box)))


def hold_p99(report, *path):
    """A p99 of the report's last hold, by its path in the phase (None: none)."""
    value = last_hold(report)
    for key in path:
        value = value.get(key) if isinstance(value, dict) else None
    return value.get("p99") if isinstance(value, dict) else None


def tables_checks(verdict, report, facts, metrics, box, kind, baseline):
    """The card tables' checks of a run on a stack staged with them (this file's first lines). Nothing when the stack
    had none and the run seated nobody."""
    tables = facts.get("tables") if isinstance(facts.get("tables"), dict) else None
    players = seated(report)
    if tables is None:
        if players:
            verdict.check(False, "the record carries the tables' facts (load.sh on a stack staged with --tables)")
        return
    after = tables.get("after") if isinstance(tables.get("after"), dict) else {}
    hold = last_hold(report)

    # M5: each colour's peak, from every sample that counted it.
    peaks = {}
    for sample in tables.get("connections") or []:
        for container, count in (sample or {}).items():
            if number(count) is not None:
                peaks[container] = max(peaks.get(container, 0), count)
    verdict.check(bool(peaks) and all(0 < peak <= GAMEHOST_CONNECTIONS for peak in peaks.values()),
                  "M5: each game host's database connections stayed within its pool and 2 beside it: peaks %s (at most %d; sampled every 4 s)"
                  % (peaks or "none", GAMEHOST_CONNECTIONS))

    if kind == "switch":
        # GW-M2: the herd of lobby LogIns at the switch, each with its standing read.
        lobbies = report["settings"]["steps"][-1]
        if metrics is None or not facts.get("at") or not facts.get("done"):
            verdict.check(False, "GW-M2: the gamehost's metrics lines and the switch's instants were given")
        else:
            new = (facts.get("after") or {}).get("container")
            counts, _ = server_counts(metrics, new, when(facts["at"]), when(facts["done"]) + timedelta(seconds=SETTLE_SECONDS[kind]))
            read, unread = counts.get("realtime.standing.reads|read", 0), run_counts(metrics).get("realtime.standing.reads|unread", 0)
            verdict.check(read >= lobbies and unread == 0,
                          "GW-M2: every lobby LogIn of the herd read its standing and no standing read went unread: %d read by %s over the "
                          "switch (at least %d lobbies), %d unread over the run (a lobby LogIn answered without it, a tile's, a table "
                          "LogIn's asked again)" % (read, new, lobbies, unread))
        timed = (hold or {}).get("lobbyLogIn") or {}
        verdict.check((number(timed.get("count")) or 0) >= lobbies,
                      "GW-M2: the herd's lobby LogIns were timed in the hold: %s of %d lobbies (%s of them came back to a room)"
                      % (timed.get("count"), lobbies, (hold or {}).get("lobbyWithRoom")))
        baseline_check(verdict, report, baseline, kind, "GW-M2", "the herd's lobby LogIn", lambda r: hold_p99(r, "lobbyLogIn"), GW_M2_FACTOR, box)
    elif kind == V16 and players:
        # M4: the same accounts at a table and on the dice.
        settings = report["settings"].get("tables") or {}
        both = number(settings.get("bettors")) or 0
        verdict.check(both > 0, "M4: seated players bet on Tai Xiu too, the same accounts: %d of %d seated" % (both, players))
        baseline_check(verdict, report, baseline, kind, "M4", "the hold's bet confirmation", lambda r: hold_p99(r, "taiXiu", "confirm"), M4_FACTOR, box)

    if not players:
        return
    phases = report["phases"]
    # V25: the seats played, in time, and nothing of theirs went wrong — in any phase, the wind-down's too.
    if hold is not None:
        held, lasted = tables_of(hold), seconds_of(hold)
        at_four = number((report["settings"].get("tables") or {}).get("atFour")) or 0
        count = max((players - at_four) // 2 + at_four // 4, 1)
        owed = int(count * lasted // TABLE_ROUND_SECONDS)
        verdict.check(owed >= 1 and held["rounds"] >= owed,
                      "V25: the seats played whole rounds in the hold: %d ended in its %.0f s at about %d tables (at least %d: one a table "
                      "every %d s)" % (held["rounds"], lasted, count, owed, TABLE_ROUND_SECONDS))
        move = held["move"]
        in_time = move["p99"] is not None and move["count"] >= CONFIRM_SAMPLES_MIN and move["p99"] <= TABLE_MOVE_P99_MS
        verdict.check(in_time, "V25: the hold's moves were answered with their 251 within %d ms at p99: p99 %s ms (p50 %s, max %s) over %d "
                               "(at least %d)%s" % (TABLE_MOVE_P99_MS, move["p99"], move["p50"], move["max"], move["count"],
                                                    CONFIRM_SAMPLES_MIN, "" if in_time else stolen_from(box)))
    troubles = {}
    for phase in phases:
        for key, value in phase["events"].items():
            if TABLE_PROBLEM.match(key):
                troubles[key] = troubles.get(key, 0) + value
    verdict.check(not troubles, "V25: no move refused, no table socket lost, no tile unanswered, no table ping late, the wind-down's "
                                "included: %s" % (troubles or "none"))
    missed = total([tables_of(p) for p in phases], "missed")
    stood = sum(tables_of(p)["stoodUp"] for p in phases)
    verdict.check(LATE_WIND_DOWN not in missed, "V25: every round being played at the end was played out in the wind-down: %s"
                  % ("%d were not" % missed[LATE_WIND_DOWN] if LATE_WIND_DOWN in missed else "all"))
    if kind == V16:
        # The hold's, as every number V16 judges: a seat the ramp's herd of joins left "busy" taps again, as a player does,
        # and is printed below. Stood up: never, whatever the phase — nothing switched.
        held = tables_of(hold)["missed"] if hold is not None else {"no hold": 1}
        verdict.check(not held and stood == 0, "V25: every tile in the hold gave its seat and no seat was stood up: missed %s, %d stood up "
                                               "(the ramp's, judged by nothing: %s)"
                      % (held or "none", stood, total([tables_of(p) for p in phases if p is not hold], "missed") or "none"))
    else:
        # A switch stands the old slot's seats up, and a tile answered before the lobby knew sends one to it.
        verdict.note("the switch stood %d seats up; seats not taken: %s" % (stood, missed or "none"))

    # The database once every seat had left.
    rounds = after.get("rounds") if isinstance(after.get("rounds"), dict) else {}
    playing, settled, voided, quarantined = (number(rounds.get(key)) for key in ("playing", "settled", "voided", "quarantined"))
    verdict.check(settled is not None and settled >= 1 and (playing, voided, quarantined) == (0, 0, 0),
                  "V25: every round the seated players were dealt in was settled, none voided, playing or quarantined: %s (voided by reason: %s)"
                  % (rounds or "the tables were not read after the run", after.get("voidReasons") or "none"))
    seen = sum(tables_of(p)["rounds"] for p in phases)
    verdict.check(settled == seen, "V25: the database settled the rounds the run saw end, round for round: %s settled, %d seen" % (settled, seen))
    turns = number(after.get("machineTurns"))
    verdict.check(turns == 0, "V25: the machine played no turn for a seat: %s" % turns)
    left = [number(after.get(key)) for key in ("openTables", "openSeats", "stacks")]
    verdict.check(left == [0, 0, 0], "V25: at the end nothing was left: %s tables open, %s seat rows open, %s table stacks not empty" % tuple(left))
    if "reconciliationClean" not in facts:
        verdict.check(tables.get("reconciliationClean") is True,
                      "V25: the ledger and the rounds, the tables' among them, reconciled clean after the run: %s" % (tables.get("reconciliation") or "no answer"))

    if kind == "switch":
        # V21: the tables' switch, as the database recorded it.
        switch = after.get("switch") if isinstance(after.get("switch"), dict) else None
        if switch is None:
            verdict.check(False, "V21: the database holds the tables' colour switch of the run")
        else:
            progress = switch.get("inProgress") or {}
            verdict.check((number(progress.get("settled")) or 0) >= 1 and [progress.get(k) for k in ("playing", "voided", "quarantined")] == [0, 0, 0],
                          "V21: the rounds in progress at the switch played out on slot %s and were settled: %s" % (switch.get("from"), progress or "none"))
            seats, held = switch.get("seatsAfter") or {}, switch.get("roundsAfter") or {}
            verdict.check(seats.get("from") == 0 and held.get("from") == 0 and (number(seats.get("to")) or 0) >= 1 and (number(held.get("to")) or 0) >= 1,
                          "V21: from a few seconds after the switch every new seat and round was slot %s's: %s seats and %s rounds on it, %s and %s on slot %s"
                          % (switch.get("to"), seats.get("to"), held.get("to"), seats.get("from"), held.get("from"), switch.get("from")))


def summed(verdict, name, kind):
    """The verdict's last line."""
    checks = sum(1 for line in verdict.lines if line.startswith(("ok   ", "FAIL ")))
    verdict.lines.append("%s %s (%s): %d checks" % ("FAIL" if verdict.failed else "PASS", name, kind, checks))
    return verdict


def seconds_of(phase):
    return (when(phase["endedAt"]) - when(phase["startedAt"])).total_seconds()


def judge_v16(report, facts, metrics=None, box=None, baseline=None):
    """V16 (docs/THIET-KE-P5.md §7): Tài Xỉu under load with nothing disrupted. The checks are in this file's first lines."""
    verdict = Verdict()
    settings = report["settings"]
    game = settings.get("taiXiu") or {}
    problems = report["problems"]
    phases = report["phases"]
    tally = facts.get("taiXiuAfter") if isinstance(facts.get("taiXiuAfter"), dict) else {}
    # What a round is owed: the rate, over the window in which a round's bets are sent.
    per_round = (game.get("betsPerSecond") or 0) * (game.get("windowSeconds") or 0)
    length_ms = number(tally.get("roundMs"))

    def of(field, among=phases):
        return sum(p["taiXiu"][field] for p in among)

    verdict.check(not problems, "the generator ended with no problem of its own: %s" % (problems or "none"))
    hold = last_hold(report)
    verdict.check(hold is not None, "the run's last measured phase is the hold of its last step")
    whole = None
    if hold is not None:
        held, lasted = hold["taiXiu"], seconds_of(hold)
        # The rule of every latency below: the hold alone. The generator begins a hold once every player of its step is in
        # (LoadRun), so a login in it is a socket that came back — or a generator that no longer waits.
        verdict.check(hold["logIn"]["count"] == 0 and hold["connect"]["count"] == 0,
                      "no login fell in the hold, whose numbers are the held load's alone: %d logins and %d openings in it"
                      % (hold["logIn"]["count"], hold["connect"]["count"]))
        # The rounds that fit in the hold whole; the first and the last it sees may be cut.
        whole = int(lasted * 1000 // length_ms) if length_ms else None
        verdict.check(whole is not None and whole >= 2 and held["rounds"] >= whole - 1,
                      "the hold saw the game's rounds: %d opened in its %.0f s, a round lasting %s s (at least %s)"
                      % (held["rounds"], lasted, "?" if not length_ms else "%g" % (length_ms / 1000), "?" if whole is None else whole - 1))
        low, high = per_round * (held["rounds"] - 1) * (1 - SENT_TOLERANCE), per_round * (held["rounds"] + 1)
        verdict.check(per_round > 0 and low <= held["sent"] <= high,
                      "the bettors bet in every round the hold saw: %d bets sent for %d rounds at %g a second over %g s (%d a round: %d to %d)"
                      % (held["sent"], held["rounds"], game.get("betsPerSecond") or 0, game.get("windowSeconds") or 0, per_round, max(low, 0), high))
        owed = (1 - SENT_TOLERANCE) * per_round * (whole - 1) if whole else 0
        verdict.check(owed > 0 and held["taken"] >= owed,
                      "the host took the bets of the rounds the hold lasted: %d taken, %d staked (at least %d: %d whole rounds of %d, less %d %%)"
                      % (held["taken"], held["staked"], owed, max((whole or 1) - 1, 0), per_round, SENT_TOLERANCE * 100))

    rounds = of("rounds")
    closed = sum(p["taiXiu"]["refused"].get("closed", 0) for p in phases)
    verdict.check(closed <= CLOSED_PER_ROUND * max(rounds, 1),
                  "betting closed refused no more than %d bets a round: %d refused \"closed\" in %d rounds (at most %d)"
                  % (CLOSED_PER_ROUND, closed, rounds, CLOSED_PER_ROUND * max(rounds, 1)))

    if hold is not None:
        confirm = held["confirm"]
        floor = max(CONFIRM_SAMPLES_MIN, int(CONFIRM_SAMPLES_SHARE * per_round * max((whole or 1) - 1, 0)))
        answered_in_time = confirm["p99"] is not None and confirm["count"] >= floor and confirm["p99"] <= CONFIRM_P99_MS
        verdict.check(answered_in_time,
                      "the hold's bets were answered within %d ms at p99: p99 %s ms (p50 %s, max %s) over %d answers (at least %d)%s"
                      % (CONFIRM_P99_MS, confirm["p99"], confirm["p50"], confirm["max"], confirm["count"], floor,
                         "" if answered_in_time else stolen_from(box)))
        # The lobbies' balance refreshes, held as the bets are: all of them answered — one given up is the generator's
        # problem above as well (lobby.refresh.unanswered), over the whole run — and a p99 that most of them are in. And
        # right, as far as a run can tell: a lobby that does not bet keeps its gold, so each cmd 310 it gets must show the
        # gold of its first login — counted ("kept"), so that "none showed another" is not what a run that compared none
        # says (review B-3: a refresh answered in time with a number that was not the player's passed). The floor of that
        # count has the shape of the answers' own, and its least: a run where every player bets compares nothing, and
        # that is not "right" (review B2-2).
        # What the comparison cannot see is said in the check's own line (B2-2): a balance that never changes is the same
        # number read before its ask or after — the one thing a reader of balances must never show — and a bettor's,
        # which does change, is compared with nothing. Lab players all hold the one sign-up grant; until they differ,
        # freshness is held by the host's own tests (BalanceReaderTests), not by this run.
        refresh, answers = held["refresh"], held["refresh"]["latency"]
        floor = max(CONFIRM_SAMPLES_MIN, int(CONFIRM_SAMPLES_SHARE * REFRESHES_PER_ROUND * settings["steps"][-1] * max((whole or 1) - 1, 0)))
        # Nor a seated player's lobby (the tables, P6.8): its stacks move its gold.
        tables = settings.get("tables") or {}
        idle = max(settings["steps"][-1] - (number(game.get("bettors")) or 0) - ((number(tables.get("players")) or 0) - (number(tables.get("bettors")) or 0)), 0)
        kept = number(refresh.get("kept"))
        kept_floor = max(CONFIRM_SAMPLES_MIN, int(CONFIRM_SAMPLES_SHARE * REFRESHES_PER_ROUND * idle * max((whole or 1) - 1, 0)))
        refreshed_in_time = (refresh["unanswered"] == 0 and answers["p99"] is not None and answers["count"] >= floor
                             and answers["p99"] <= REFRESH_P99_MS and kept is not None and kept >= kept_floor)
        verdict.check(refreshed_in_time,
                      "the hold's balance refreshes (cmd 310) were all answered, within %d ms at p99: %d of %d unanswered, p99 %s ms "
                      "(p50 %s, max %s) over %d answers (at least %d); %s were compared and right (at least %d) - compared is "
                      "a lobby that does not bet, with the gold of its first login: a balance read before its ask is that same "
                      "number and passes, and a bettor's is compared with nothing%s"
                      % (REFRESH_P99_MS, refresh["unanswered"], refresh["sent"], answers["p99"], answers["p50"], answers["max"],
                         answers["count"], floor, kept, kept_floor, "" if refreshed_in_time else stolen_from(box)))

    # The database against the report, over the whole run: a bet is a row once its batch committed. More rows than bets
    # taken can only be bets whose answer never reached the run — lost with a socket, or unanswered when it ended.
    held_bets = tally.get("bets") if isinstance(tally.get("bets"), dict) else {}
    rows, staked_rows = number(held_bets.get("count")), number(held_bets.get("staked"))
    taken, staked, maybe = of("taken"), of("staked"), of("lost") + of("pendingAtEnd")
    least, most = number(game.get("minStake")), number(game.get("maxStake"))
    extra = None if rows is None else rows - taken
    agree = extra is not None and staked_rows is not None and 0 <= extra <= maybe and (
        staked_rows == staked if extra == 0 else least is not None and most is not None and extra * least <= staked_rows - staked <= extra * most)
    verdict.check(agree, "the database holds the bets the run calls taken: %s bets of %s in all placed by its players since it began; "
                         "the run: %d taken of %d in all, and %d lost or unanswered at its end that the host may have taken"
                  % (rows, staked_rows, taken, staked, maybe))

    voided, settled = number(tally.get("voided")), number(tally.get("settled"))
    # Seen to have looked: "none voided" is also what a count over no round at all says.
    verdict.check(voided == 0 and settled is not None and settled >= 1,
                  "not one round was voided during the run: %s voided, %s settled since it started" % (voided, settled))
    game_checks(verdict, tally, facts)

    if metrics is None:
        verdict.check(False, "the gamehost's metrics lines were given")
    else:
        if hold is not None:
            start, end = when(hold["startedAt"]), when(hold["endedAt"])
            for kind, told in (("close", "close"), ("open", "new round")):
                count, p99, _ = worst_timing(metrics, "taixiu.narrator.lag|" + kind, start, end)
                wanted = max((whole or 1) - 1, 1)
                verdict.check(p99 is not None and count >= wanted and p99 <= NARRATOR_LAG_MS,
                              "the narrator told every %s within %d ms of its commit: worst p99 %s ms over %d told in the hold's lines (at least %d)"
                              % (told, NARRATOR_LAG_MS, p99, count, wanted))
            behind = sum(value for line in metrics if start <= when(line["Timestamp"]) <= end
                         for key, value in line_counts(line).items() if key == "taixiu.watch.behind|late")
            zones = hold["socketsAtEnd"] // 2 if settings["miniGame"] else 0
            allowed = int(LATE_ZONES_SHARE * zones * ((whole or 0) + 1))
            verdict.check(behind <= allowed,
                          "the zones a close or a new round came too late for were no more than %g %% a round: %d were sent a snapshot "
                          "instead in the hold's lines (at most %d: %d minigame sockets, %d rounds)"
                          % (LATE_ZONES_SHARE * 100, behind, allowed, zones, (whole or 0) + 1))
            # The host's own count of the balances asked of it while the hold lasted (cmd 310, and a login's): each one
            # answered. The generator's "all answered" stands on its patience (5 s) against the 6 s between a 1004 and
            # the reveal, and takes a push for an answer; the host's count stands on neither (review B-3). To the hold's
            # END: a balance failed in its last seconds is in the line stamped after it (review B2-2).
            asked = counts_covering(metrics, start, end)
            answered, failed, late = (asked.get("realtime.balance.asks|" + outcome, 0) for outcome in ("answered", "failed", "late"))
            verdict.check(failed == 0 and late == 0 and answered >= floor,
                          "the host answered every balance asked of it in the hold: %d answered, %d failed, %d given up for the database "
                          "budget, by the lines that cover the hold to its end (at least %d answered)" % (answered, failed, late, floor))
        bus_checks(verdict, metrics)
    tables_checks(verdict, report, facts, metrics, box, V16, baseline)

    # --- everything else the run measured: said, judged by nothing ---------------------------------------------------
    for phase in phases:
        if phase["name"] == "shutdown":
            continue
        tx, confirm, refresh, chat = phase["taiXiu"], phase["taiXiu"]["confirm"], phase["taiXiu"]["refresh"], phase["taiXiu"]["chat"]
        lasted = seconds_of(phase)
        verdict.note("%s (%.0f s%s): rounds %d, bets sent %d taken %d staked %d, refused %s, skipped %d (%d for pending bets), lost %d, "
                     "confirm p50 %s p99 %s max %s ms (%d); logins %d p99 %s ms"
                     % (phase["name"], lasted, "" if phase is hold else ", kept apart: judged by nothing", tx["rounds"], tx["sent"], tx["taken"],
                        tx["staked"], " ".join("%s=%d" % kv for kv in sorted(tx["refused"].items())) or "none", tx["skipped"],
                        tx["skippedPending"], tx["lost"], confirm["p50"], confirm["p99"], confirm["max"], confirm["count"],
                        phase["logIn"]["count"], phase["logIn"]["p99"]))
        verdict.note("%s: 1002 spread p99 %s max %s ms (%d), 1003 spread p99 %s max %s ms (%d); snapshots %d, of them %d sent again to a "
                     "socket that fell behind"
                     % (phase["name"], tx["newRoundSpread"]["p99"], tx["newRoundSpread"]["max"], tx["newRoundSpread"]["count"],
                        tx["resultSpread"]["p99"], tx["resultSpread"]["max"], tx["resultSpread"]["count"], tx["snapshots"], tx["resnapshots"]))
        verdict.note("%s: balance refreshes (cmd 310) sent %d answered %d unanswered %d, p50 %s p99 %s max %s ms (%d answers); "
                     "%s were compared and right"
                     % (phase["name"], refresh["sent"], refresh["answered"], refresh["unanswered"], refresh["latency"]["p50"],
                        refresh["latency"]["p99"], refresh["latency"]["max"], refresh["latency"]["count"], refresh.get("kept")))
        sockets = phase["socketsAtEnd"] // 2 if settings["miniGame"] else 0
        verdict.note("%s: chat lines sent %d (skipped %d, refused %d), 1011 received %d: %.3f a socket a second over %d minigame sockets"
                     % (phase["name"], chat["sent"], chat["skipped"], chat["refused"], chat["received"],
                        chat["received"] / sockets / lasted if sockets and lasted else 0, sockets))
        own = phase["generatorGc"]
        share = own["pauseMs"] / 1000 / lasted if lasted else 0
        verdict.note("%s: the generator's own collections paused it %.0f ms (%.2f %% of the phase), gen0 %d gen1 %d gen2 %d, %.0f MB allocated"
                     % (phase["name"], own["pauseMs"], share * 100, own["gen0"], own["gen1"], own["gen2"], own["allocatedMb"]))
        if share > GENERATOR_GC_SHARE:
            verdict.note("CAVEAT %s: the generator was paused by its own collector for more than %.1f %% of the phase: the latencies "
                         "it timed there carry its pauses, and its p99 may be its own" % (phase["name"], GENERATOR_GC_SHARE * 100))
        if seated(report):
            table = tables_of(phase)
            verdict.note("%s: tables joined %s, rounds %s, moves %s, alone %s, starts refused %s; move p50 %s p99 %s max %s ms (%d), deal p99 %s ms"
                         % (phase["name"], table.get("joined"), table["rounds"], table.get("moves"), table.get("alone"), table.get("startsRefused"),
                            table["move"]["p50"], table["move"]["p99"], table["move"]["max"], table["move"]["count"], (table.get("deal") or {}).get("p99")))
    verdict.note("bets still unanswered when the run's sockets closed: %d; refund notices: %d" % (of("pendingAtEnd"), of("notices")))
    if metrics is not None and hold is not None:
        count, p99, largest = worst_timing(metrics, "taixiu.bet.confirm", when(hold["startedAt"]), when(hold["endedAt"]))
        behind = sum(value for line in metrics for key, value in line_counts(line).items() if key.startswith("taixiu.watch.behind"))
        verdict.note("the gamehost's own, over the hold: taixiu.bet.confirm worst p99 %s max %s ms (%d bets); zones that fell behind and "
                     "were sent a snapshot, the whole run: %d" % (p99, largest, count, behind))
    verdict.note("the database after the run: %s" % json.dumps(tally, sort_keys=True))
    box_notes(verdict, box)
    return summed(verdict, "V16+V25" if seated(report) else "V16", V16)


# The verdict's last line: "PASS|FAIL <name> (<kind>): <n> checks"; the name of a kill or a switch that bet has both its
# names, "V13+V5".
SUMMARY = re.compile(r"^(PASS|FAIL) [A-Za-z0-9+]+ \([a-z0-9-]+\): [0-9]+ checks$")


def failed_exactly(lines, expected):
    """None when the FAIL lines (the summary aside) are exactly the expected checks, each the start of one line's text;
    otherwise what differs."""
    failed = [line[len("FAIL "):] for line in lines if line.startswith("FAIL ") and not SUMMARY.match(line)]
    missing = [check for check in expected if sum(1 for text in failed if text.startswith(check)) != 1]
    others = [text for text in failed if not any(text.startswith(check) for check in expected)]
    if missing or others:
        return "expected to FAIL exactly at %s; did not (once) at %s; also failed at %s" % (expected, missing or "-", others or "-")
    return None


def read_baseline(directory):
    """(its stamp, its report, its record) — each None when it could not be read: the check that compares says so."""
    def read(name):
        try:
            return json.load(open(os.path.join(directory, name), encoding="utf-8"))
        except (OSError, ValueError):
            return None
    record = read("disruption.json")
    return os.path.basename(os.path.normpath(directory)), read("report.json"), record if record is not None else read("taixiu.json")


def main(report_path, facts_path, metrics_path=None, box_path=None, baseline_dir=None):
    report = json.load(open(report_path, encoding="utf-8"))
    metrics = [json.loads(line) for line in open(metrics_path, encoding="utf-8") if line.strip()] if metrics_path else None
    # What the box was during the run (load-box.py): notes, and nothing a check stands on — a record that is not there, or
    # cannot be read, is said in the notes and fails nothing.
    box = None
    if box_path:
        try:
            box = json.load(open(box_path, encoding="utf-8"))
        except (OSError, ValueError):
            box = None
    try:
        facts = json.load(open(facts_path, encoding="utf-8"))
    except (OSError, ValueError) as error:
        print("FAIL the run left no record to judge (%s): see disruption.log, taixiu.log" % error)
        return 1
    verdict = judge(report, facts, metrics, box, read_baseline(baseline_dir) if baseline_dir else None)
    print("\n".join(verdict.lines))
    return 1 if verdict.failed else 0


if __name__ == "__main__":
    if len(sys.argv) >= 4 and sys.argv[1] == "--failed-exactly":
        difference = failed_exactly(open(sys.argv[2], encoding="utf-8").read().splitlines(), sys.argv[3:])
        if difference:
            print(difference)
        sys.exit(1 if difference else 0)
    given = sys.argv[1:]
    baseline_given = None
    if given[:1] == ["--baseline"] and len(given) >= 2:
        baseline_given, given = given[1], given[2:]
    if len(given) not in (2, 3, 4):
        raise SystemExit(__doc__)
    sys.exit(main(*(given + [None] * (4 - len(given))), baseline_dir=baseline_given))
