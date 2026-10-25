"""A stand-in for `docker` that plays ONE GAME by a clock — its switch, its lease, its rounds — for the tests of
deploy/scripts/switch-drill.sh (in CI on the VPS the real docker is production's).

Unlike tools/staging_stand_in.py, which answers what a test scripted call by call, this one MODELS: the drill looks at
the game as often as its own waits let it, and what it must find depends on WHEN it looks. So the game here runs by
itself — a round opens, takes bets for betMs, is closed, settled settleMs later, and the next opens payMs after the
close — and the test says only what kind of game it is: its lengths, and its FAULTS (below). Everything it answers is
fiction about what the real worker, driver and database do; what is copied from them is the SHAPE of each answer
(GameCommands.cs) and the rule being drilled (a closed game opens no round; opened, its driver has a round at its next
ask).

Its clock is its OWN, and no wall's: it moves only when the script under test does something — by what each call costs
(a command of the worker: its start, 400 ms; a statement: 60 ms) and by the script's sleeps, which `shims` turns into
a note this stand-in reads at its next call: `sleep 1` is `speed` seconds of the game, slept at once. A drill of four
minutes runs in the seconds its processes take to start, and finds the same game on a loaded machine as on an idle one.

A test calls `install(directory, state)`; the directory gets a `docker` to put first on PATH. state:
  project   the stack's name (containers <project>-worker-1, <project>-postgres-1)
  speed     seconds of the game a `sleep 1` of the script under test lasts (40: a look where the drill, on staging,
            takes forty)
  game      {"id", "betMs", "payMs", "settleMs", "pollMs", "host", "epoch", "open", "by", "openedAgoMs", "faults": {...}}
              pollMs: how long after the switch is opened the driver asks again, and opens a round
              openedAgoMs: how long before the first call round #41 opened (a fifth of its betting time: it takes bets);
              longer than betMs, the game is found with that round closed, settled or paid
  top       the processes `docker top` lists in the worker's container (1)
Faults ({} for a game that does what the design says):
  ignoresSwitch         a round opens whatever the switch says (a host whose opening statement lost the condition)
  voidsRoundMet         the round that took bets when the switch was closed is frozen and voided at its close time
  leaseChangesOnClose   closing the switch costs the driver its lease: another epoch from then on
  leaseLapsesClosed     while the switch is closed the lease is not held
  secondCloseRewrites   a close of a closed game writes the row again (who, when)
  opensAfterMs          the driver's next ask after an open comes this late (in place of pollMs)
  skipsSid              the round that opens after the switch does is numbered two later
  refusesOpen           how many `game-switch ... open` are refused first (exit 2: "could not run"); -1: every one
  neverTells            switch_unknown_to_driver stays null ("cannot tell") whatever opens, and `game-switch close` does
                        not say after how long it could tell (tell_after_seconds null)
  tellsLateMs           a round opened after the close is said (true) only once it has been open that long; null until then
  saysFalseEarly        the word of before review round 5: false from the close on, for as long as no round opened after it
                        (never null: "the driver honours the switch", said before a round could have been due)
  neverSaysFalse        a closed game whose driver honours the switch is never told so: null for good
  unknownGameAnswers    game-status of a game with no switch answers a status, exit 0
  unknownGameLeavesRow  ... and a row of it is found in game.game_switch afterwards
  startsOnUnknownWord   a word that is no command is taken for "start the worker": exit 0, one process more
`docker stand-in rolled-out <true|false>` is the tests' own: a rollout's stub tells the model that another game host
drives now (another epoch, the other colour) and whether it ignores the switch.
Calls are noted in <directory>/calls.log, one a line; a call the model does not know is refused (exit 97) and noted in
<directory>/unexpected.log.

Standard library only."""
import datetime
import importlib.util
import json
import os
import pathlib
import re
import sys
import time

DEFAULT_GAME = {"id": 100, "betMs": 50_000, "payMs": 15_000, "settleMs": 9_020, "pollMs": 400, "host": "platform-staging-gamehost-blue-1",
                "epoch": 7, "open": True, "by": "migration V012", "faults": {}}
CLOSE_LAG_MS = 40
RECHECK_MS = 100
# What the worker allows a driver's turn, on top of the schedule, before it tells (GameStatus.DriverTurnSeconds).
DRIVER_TURN_MS = 2_000
OPEN, CLOSED, SETTLED, VOIDED, VOIDING = 1, 2, 3, 4, 5
STATUS = {OPEN: "open", CLOSED: "closed", SETTLED: "settled", VOIDED: "voided", VOIDING: "voiding"}


def worker_codes():
    """The worker's exit codes, from the one place the scripts name them (deploy/scripts/game_status.py): this stand-in
    answers with whatever stands there."""
    script = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "game_status.py"
    spec = importlib.util.spec_from_file_location("game_status", script)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return {"unknownGame": module.UNKNOWN_GAME, "couldNotRun": module.COULD_NOT_RUN, "unknownCommand": module.UNKNOWN_COMMAND}


def install(directory, state):
    """Writes the model's `docker` and its state into directory (made if missing); returns the directory. The game starts
    at the instant of the call: round #41 has taken bets for a fifth of its betting time (or opened openedAgoMs ago)."""
    path = pathlib.Path(directory)
    path.mkdir(parents=True, exist_ok=True)
    for noted in ("calls.log", "unexpected.log"):
        (path / noted).unlink(missing_ok=True)
    now = int(time.time() * 1000)
    game = dict(DEFAULT_GAME, **state.get("game", {}))
    model = {"project": state.get("project", "platform-staging"), "speed": state.get("speed", 40), "now": now, "model0": now,
             "top": state.get("top", 1), "game": game, "host": game["host"], "epoch": game["epoch"],
             "switch": [[now - 3_600_000, game["open"], game["by"], None]],
             "rounds": [{"sid": 41, "opensAtMs": now - game.get("openedAgoMs", game["betMs"] // 5), "closedAtMs": None, "endedAtMs": None,
                         "end": None, "met": False}],
             "faults": dict(game.get("faults", {})), "opens": 0, "codes": worker_codes()}
    (path / "state.json").write_text(json.dumps(model), encoding="utf-8", newline="\n")
    script = '#!/usr/bin/env bash\nMSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL="*" GAME_STAND_IN="%s" exec "%s" -B "%s" "$@"\n' % (
        path.as_posix(), pathlib.Path(sys.executable).as_posix(), pathlib.Path(__file__).resolve().as_posix())
    (path / "docker").write_text(script, encoding="utf-8", newline="\n")
    os.chmod(path / "docker", 0o755)
    return str(path)


def calls(directory):
    noted = pathlib.Path(directory) / "calls.log"
    return noted.read_text(encoding="utf-8").splitlines() if noted.exists() else []


def unexpected(directory):
    noted = pathlib.Path(directory) / "unexpected.log"
    return noted.read_text(encoding="utf-8") if noted.exists() else ""


def read_state(directory):
    return json.loads((pathlib.Path(directory) / "state.json").read_text(encoding="utf-8"))


class Lock:
    """One call at a time on the state."""

    def __init__(self, directory):
        self.path = directory / "lock"

    def __enter__(self):
        for _ in range(4000):
            try:
                os.mkdir(self.path)
                return self
            except FileExistsError:
                try:
                    if time.time() - os.path.getmtime(self.path) > 2:
                        os.rmdir(self.path)
                except OSError:
                    pass
                time.sleep(0.005)
        raise SystemExit("game stand-in: the state stayed locked")

    def __exit__(self, *_):
        try:
            os.rmdir(self.path)
        except OSError:
            pass


def iso(ms):
    return "%s.%03dZ" % (datetime.datetime.fromtimestamp(ms // 1000, datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S"), ms % 1000)


def shims(directory):
    """What the script under test calls besides docker: python3 and flock where the machine has none (a workstation), and
    a `sleep` that sleeps on the MODEL's clock — it notes the seconds beside the stand-in, which reads them at its next
    call, and nothing waits."""
    from hermetic import workstation_tools
    path = pathlib.Path(directory)
    workstation_tools(path)
    (path / "sleep").write_text('#!/usr/bin/env bash\necho "$1" >> "$(dirname "$0")/slept"\n', encoding="utf-8", newline="\n")
    os.chmod(path / "sleep", 0o755)


def cost(arguments):
    """What a call takes on the model's clock, in milliseconds: the worker's command is a process started cold."""
    if arguments[:1] == ["exec"] and "dotnet" in arguments:
        return 400
    if arguments[:1] == ["exec"]:
        return 60
    return 20 if arguments[:1] != ["stand-in"] else 0


def is_open(model, instant):
    """The switch as it stood at an instant."""
    standing = model["switch"][0][1]
    for at, open_, _, _ in model["switch"]:
        if at <= instant:
            standing = open_
    return standing


def advance(model, now):
    """The game played up to now: each round closed at its time, ended, and followed by the next when one may open."""
    game, faults = model["game"], model["faults"]
    while True:
        last = model["rounds"][-1]
        if last["closedAtMs"] is None:
            closes = last["opensAtMs"] + game["betMs"] + CLOSE_LAG_MS
            if now < closes:
                return
            last["closedAtMs"] = closes
        if last["endedAtMs"] is None:
            voided = bool(faults.get("voidsRoundMet")) and last["met"]
            ends = last["closedAtMs"] + (80 if voided else game["settleMs"])
            if now < ends:
                return
            last["endedAtMs"], last["end"] = ends, "voided" if voided else "settled"
        paid = last["closedAtMs"] + game["payMs"]
        if faults.get("ignoresSwitch") or is_open(model, paid):
            start, waited = paid + RECHECK_MS, False
        else:
            # Closed when the round was paid: the driver has its round at its first ask after the switch is opened.
            opened = next((at for at, open_, _, _ in model["switch"] if at > paid and open_), None)
            if opened is None:
                return
            start, waited = opened + faults.get("opensAfterMs", game["pollMs"]), True
        if now < start:
            return
        model["rounds"].append({"sid": last["sid"] + (2 if waited and faults.get("skipsSid") else 1), "opensAtMs": start, "closedAtMs": None,
                                "endedAtMs": None, "end": None, "met": False})


def status_of(model, round_, now):
    faults = model["faults"]
    if round_["closedAtMs"] is None or now < round_["closedAtMs"]:
        return OPEN, round_["opensAtMs"]
    if round_["endedAtMs"] is None or now < round_["endedAtMs"]:
        return (VOIDING if faults.get("voidsRoundMet") and round_["met"] else CLOSED), round_["closedAtMs"]
    return (VOIDED if round_["end"] == "voided" else SETTLED), round_["endedAtMs"]


def switch_row(entry):
    at, open_, by, note = entry
    return {"open": open_, "changed_at": iso(at), "changed_by": by, "note": note}


def unknown_to_driver(model, now):
    """switch_unknown_to_driver of a closed game, a field of three values (review P5.6 round 5):
    True   the newest round opened after the switch was closed, and is live or could still be followed by another: a host
           that does not know the switch drives;
    False  a round ended and none followed within its schedule and a driver's turn: whoever drives honours the switch;
    None   cannot tell yet: no round could have been due since the close.
    False for an open game."""
    at, open_, _, _ = model["switch"][-1]
    game, faults, newest = model["game"], model["faults"], model["rounds"][-1]
    if open_:
        return False
    if faults.get("neverTells"):
        return None
    after_the_close = newest["opensAtMs"] > at
    if faults.get("saysFalseEarly"):
        return after_the_close
    status, _ = status_of(model, newest, now)
    may_open = (newest["closedAtMs"] if status != OPEN else newest["opensAtMs"] + game["betMs"]) + game["payMs"]
    if after_the_close:
        if now < newest["opensAtMs"] + faults.get("tellsLateMs", 0):
            return None
        return status in (OPEN, CLOSED, VOIDING) or now < may_open + DRIVER_TURN_MS
    if now < may_open + DRIVER_TURN_MS or faults.get("neverSaysFalse"):
        return None
    return False


def game_status(model, arguments, now):
    game, faults = model["game"], model["faults"]
    if arguments != [str(game["id"])]:
        if faults.get("unknownGameAnswers"):
            return 0, json.dumps({"game": int(arguments[0]), "switch": {"open": True}}) + "\n", ""
        return model["codes"]["unknownGame"], "", "game-status: game %s has no switch — it is not a game this database knows\n" % " ".join(arguments)
    round_ = model["rounds"][-1]
    status, since = status_of(model, round_, now)
    closed = not model["switch"][-1][1]
    held = not (closed and faults.get("leaseLapsesClosed"))
    answer = {"game": game["id"], "at": iso(now), "switch": switch_row(model["switch"][-1]),
              "lease": {"holder_host": model["host"], "epoch": model["epoch"], "held": held, "offered": False,
                        "held_seconds": round((now - model["model0"]) / 1000 + 312.4, 1), "expires_in_seconds": 8.7 if held else -3.2},
              "round": {"sid": round_["sid"], "status": STATUS[status], "age_seconds": round((now - since) / 1000, 1),
                        "closes_in_seconds": round((round_["opensAtMs"] + game["betMs"] - now) / 1000, 1) if status == OPEN else None},
              "switch_unknown_to_driver": unknown_to_driver(model, now),
              # A field of a later version of the command: the drill reads by name, and passes this over.
              "a_field_of_a_later_version": {"anything": [1, 2]}}
    if answer["switch_unknown_to_driver"]:
        answer["warning"] = "round #%d opened after the switch was closed: the host that drives game %d does not know the switch" % (
            round_["sid"], game["id"])
    return 0, json.dumps(answer, ensure_ascii=False) + "\n", ""


def game_switch(model, arguments, now):
    game, faults = model["game"], model["faults"]
    if len(arguments) < 4 or arguments[1] not in ("open", "close") or arguments[2] != "--by":
        return model["codes"]["couldNotRun"], "", "usage: game-switch <game id> open|close --by <name> [--note <text>]\n"
    if arguments[0] != str(game["id"]):
        return model["codes"]["unknownGame"], "", "game-switch: game %s has no switch\n" % arguments[0]
    asked, by = arguments[1] == "open", arguments[3]
    note = arguments[5] if len(arguments) >= 6 and arguments[4] == "--note" else None
    if asked:
        model["opens"] += 1
        refused = faults.get("refusesOpen", 0)
        if refused < 0 or model["opens"] <= refused:
            return model["codes"]["couldNotRun"], "", "game-switch could not run, so the switch of game %s is NOT known to be open: the database did not answer\n" % game["id"]
    before = switch_row(model["switch"][-1])
    if model["switch"][-1][1] != asked or (not asked and faults.get("secondCloseRewrites")):
        model["switch"].append([now, asked, by, note])
        if not asked:
            # The round that takes bets now is the one the close met.
            if status_of(model, model["rounds"][-1], now)[0] == OPEN:
                model["rounds"][-1]["met"] = True
            if faults.get("leaseChangesOnClose"):
                model["epoch"] += 1
    after = switch_row(model["switch"][-1])
    # Left closed: after how long game-status can tell a host that does not know the switch — when the next round may open
    # by the schedule (this one's paying time after its close; its close time, while it takes bets), and a driver's turn.
    last = model["rounds"][-1]
    may_open = (last["closedAtMs"] if status_of(model, last, now)[0] != OPEN else last["opensAtMs"] + game["betMs"]) + game["payMs"]
    tell = None if after["open"] or faults.get("neverTells") else round((max(0, may_open - now) + DRIVER_TURN_MS) / 1000, 1)
    answer = {"game": game["id"], "changed": before != after, "before": before, "after": after,
              "switch_unknown_to_driver": unknown_to_driver(model, now), "tell_after_seconds": tell}
    return 0, json.dumps(answer, ensure_ascii=False) + "\n", ""


def psql(model, arguments, now):
    sql = arguments[arguments.index("-c") + 1]
    game = model["game"]
    rounds = re.search(r"'rounds'.*r\.sid >= (\d+)", sql, re.S)
    if rounds:
        rows = []
        for round_ in model["rounds"]:
            if round_["sid"] < int(rounds.group(1)):
                continue
            status, _ = status_of(model, round_, now)
            closed = round_["closedAtMs"] if status != OPEN else None
            rows.append({"sid": round_["sid"], "status": status, "betMs": game["betMs"], "payMs": game["payMs"], "opensAtMs": round_["opensAtMs"],
                         "closesAtMs": round_["opensAtMs"] + game["betMs"], "closedAtMs": closed,
                         "settledAtMs": round_["endedAtMs"] if status == SETTLED else None,
                         "voidedAtMs": round_["endedAtMs"] if status == VOIDED else None})
        return 0, json.dumps({"nowMs": now, "rounds": rows}) + "\n", ""
    counted = re.search(r"count\(\*\) FROM game\.game_switch WHERE game_id = (\d+)", sql)
    if counted:
        there = counted.group(1) == str(game["id"]) or model["faults"].get("unknownGameLeavesRow")
        return 0, "1\n" if there else "0\n", ""
    return None


def handle(model, arguments, now):
    """(exit code, stdout, stderr), or None for a call the model does not know."""
    command, rest = arguments[0], arguments[1:]
    worker, postgres = "%s-worker-1" % model["project"], "%s-postgres-1" % model["project"]
    if command == "exec" and rest[:1] == [postgres] and rest[1:2] == ["psql"]:
        return psql(model, rest[1:], now)
    if command == "exec" and rest[:3] == [worker, "dotnet", "Platform.Worker.dll"]:
        word, more = (rest[3] if len(rest) > 3 else ""), rest[4:]
        if word == "game-status":
            return game_status(model, more, now)
        if word == "game-switch":
            return game_switch(model, more, now)
        if not word.startswith("--"):
            if model["faults"].get("startsOnUnknownWord"):
                model["top"] += 1
                return 0, "", ""
            return model["codes"]["unknownCommand"], "", ("unknown command '%s': this host has e2e-mark-test-account, e2e-transfer, game-status, "
                                                          "game-switch, reconcile. Nothing was started.\n" % word)
        return None
    if command == "top" and rest == [worker]:
        return 0, "UID PID PPID CMD\n" + "".join("app %d 1 dotnet Platform.Worker.dll\n" % (n + 1) for n in range(model["top"])), ""
    if command == "image" and rest[:1] == ["rm"]:
        return 0, "", ""
    if command == "stand-in" and len(rest) == 2 and rest[0] == "rolled-out":
        # Another game host drives now: the other colour, another epoch — and it knows the switch, or does not.
        model["faults"]["ignoresSwitch"] = rest[1] == "true"
        model["host"] = model["host"].replace("blue", "GREEN").replace("green", "blue").replace("GREEN", "green")
        model["epoch"] += 1
        return 0, "", ""
    return None


def main(arguments):
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", newline="\n")
    directory = pathlib.Path(os.environ["GAME_STAND_IN"])
    with Lock(directory):
        model = json.loads((directory / "state.json").read_text(encoding="utf-8"))
        # What the script under test slept since the last call, on this clock.
        slept = directory / "slept"
        if slept.exists():
            model["now"] += int(sum(float(seconds) for seconds in slept.read_text().split()) * 1000 * model["speed"])
            slept.unlink()
        now = model["now"] = model["now"] + cost(arguments)
        advance(model, now)
        answer = handle(model, arguments, now)
        # What the call changed may let the game go on at once (a switch opened long after the last round was paid).
        advance(model, now)
        with open(directory / ("calls.log" if answer is not None else "unexpected.log"), "a", encoding="utf-8", newline="\n") as noted:
            noted.write(" ".join(a.replace("\n", " ") for a in arguments) + "\n")
        (directory / "state.json").write_text(json.dumps(model), encoding="utf-8", newline="\n")
    if answer is None:
        sys.stderr.write("docker stand-in (the game): a call no test expected: %s\n" % " ".join(arguments))
        return 97
    code, output, errors = answer
    sys.stdout.write(output)
    sys.stderr.write(errors)
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
