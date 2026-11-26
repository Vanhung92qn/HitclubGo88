"""A stand-in for `docker` that plays the staging stack, for the tests of deploy/scripts/load.sh, load-taixiu.sh and
gamehost.sh (review P4.6 round 12: in CI on the VPS, the real docker is production's). Scripted, never clever: a test
writes what each kind of call answers and what changes when the script under test kills, stops or starts a container; the
stand-in answers, notes every call, and refuses (exit 97, noted) a call it does not know — a script that drifted to a
command no test expected fails its test rather than pass on silence.

A test calls `install(directory, state)`: the directory gets a `docker` to put first on PATH and the state, a JSON file
the calls read and change:
  containers  {name: {"running", "restarts", "exit", "revision"}}
  answers     {kind: [answer, ...]} — what psql prints for each kind of statement, one answer a call, the last one
              repeated; "" prints nothing (no row), "!" fails as a database that is down; @now (and @now+500, @now-20000)
              in an answer is the clock in milliseconds when it is given, and @t0 (@t0+3900) the clock when an answer
              first named it, the same in every answer from then on: what a run reads at its end, told from the instant
              it saw the game. Kinds: length, now, betting, paying, closing (the moment, by the phase it waits for: a
              round's last moments are `closing` whichever of them is waited for), lease, after; tables (load-tables.sh's
              `after`), connections (a game host colour's connections, by its address), unsettled and tables-unsettled
              (what an earlier run has still to settle, load-taixiu.sh / load-tables.sh `settled`); history (the newest row
              of "__EFMigrationsHistory"), recorded (how many rows it holds of one migration), restored (a row put
              into it), locked (the locks a session holds); games (the ids in game.game_switch — unscripted: those of
              "games" below, one a line); other (anything else: "0")
  games       {id: [answer, ...]} — what the worker's `game-status <id>` answers, one answer a call, the last one
              repeated: a JSON object is printed as the command's one line, exit 0; {"exit": N, "error": line, "out":
              text} exits N with that line on its error stream (and that text printed, if any). A game not named is the
              worker's "no such game" (its exit code from deploy/scripts/game_status.py). Each call is counted in
              "asked" {id: n}, and is the event "game-status" (below)
  containers[name]["started_at"]  what the game probe's `docker inspect -f '{{.State.Status}} {{.RestartCount}}
              {{.State.StartedAt}}'` says the container started at (long before the scripted answers, unless said); a
              container that is not there is docker's "No such object" on that call's error stream
  on          {event: {"answers": ..., "containers": ..., "reconcile": ..., "migrator": ..., "on": ..., "seconds": ...}} — applied once,
              when the event comes: "kill" (kill -9 from the host's PID namespace), "stop NAME", "start NAME", "up
              SERVICE" (a colour started), "look KIND" (a statement of that kind was answered: what it changes holds
              from the next call on), "game-status" (the worker's command was asked: a container changed between two of
              the game probe's looks). Its own "on" is what later events change: {"kill": {"on": {"look lease": ...}}} is
              the first look at the lease AFTER the kill — for what must come of the script under test looking then, and
              not later. "seconds": the call that set the event off lasts that long (a container's drain)
  reconcile   {"exit", "line", "errors"} — the worker's one-shot reconciliation
  slots       {service: n} — a game host colour's table-server slot: `compose config SERVICE` (without --hash) prints it
              as its environment's Tables__Slot (none: no card tables)
  tables      {"list": [answer, ...], "switch": [exit code, ...]} — what the worker's `tables-list` prints (a JSON object
              a call, the last one repeated) and what its `tables-switch` exits with (0 done, 3 refused, 4 cannot tell;
              one a call, the last repeated). The event "switch" comes when a switch exits 0
  generator   {"seconds", "exit", "report"} — the load generator: it writes its report (the strings @ramp, @hold, @end
              and @shutdown in it become instants around now: the hold runs from now for an hour) and stays that long
  metrics     {"timings", "counts"} — what a gamehost's metrics line carries beside its bus's numbers (none: nothing)
  migrator    {"exit", "log", "missing"} — the one-shot migrator: an `up` that names it leaves its container exited with
              that code (0 unless said), `docker logs` of it prints those lines and `docker wait` that code; "missing":
              the `up` leaves no container at all. The event "up migrator" comes when it is started. An `up` that names
              it WITH other services fails when it did not complete, as Compose does for the services that depend on it
              ("service_completed_successfully"); what that `up` had done to those services by then is the test's to
              script on the event — Compose's own order is not played here
  home        the HOME of the script under test: the generator's /data is <home>/staging/loadgen
A pinned load run (load.sh --pin) changes three things in place, and the stand-in keeps each as it is left, for a test to
read back (read_state) — the one part of it that remembers rather than answers:
  made        the config hashes of the game host colours and the Caddys made since the stack was installed, in order —
              each with the runtime settings it was made with (see `configured`)
  containers[name]["cpuset"]   what `docker update --cpuset-cpus SET name` gave it ("" until then: every CPU), told by
                               `docker inspect -f '{{.HostConfig.CpusetCpus}}'`; the generator's, while it runs, is
                               "generator_cpuset"
  role        {setting: value} — what `ALTER ROLE ... SET` gave the runtime role and `RESET` took back. A session of that
              role (psql -U platform_app) is told a setting from it, else from "server" ({"log_min_duration_statement":
              "500", "log_parameter_max_length": "0"} unless said)
  pin         faults: {"sessions": "refused"} no session of the runtime role can be opened; {"alter": "ignored"} an ALTER
              ROLE ... SET changes nothing; {"reset": "ignored"} nor does a RESET; {"update": "refused"} docker update fails
  postgres_log  the lines `docker logs` prints of the database's container
  generator["until"]  a file: the generator runs until it is there (a test that must act WHILE it runs, then let it end)
Calls are noted in <directory>/calls.log, one a line; unknown ones in <directory>/unexpected.log.

Standard library only."""
import json
import os
import pathlib
import re
import sys
import time
from datetime import datetime, timedelta, timezone

METRICS_CATEGORY = "Platform.GameHost.Realtime.RealtimeMetricsLog"
# What a gamehost's metrics line carries (RealtimeMetricsLog), its bus connected once.
SNAPSHOT = {"seconds": 5, "counts": {"cluster.bus.connections": 1, "cluster.bus.unreadable": 0, "cluster.bus.overflowed": 0},
            "timings": {}, "sizes": {}, "gateInUse": 1, "gc": {"pauseMs": 0, "gen2": 0, "heapAfterGcMb": 10},
            "cpuPercent": 1, "threads": 10, "threadPoolQueue": 0}


def install(directory, state):
    """Writes the stand-in's `docker` and its state into directory (made if missing); returns the directory."""
    path = pathlib.Path(directory)
    path.mkdir(parents=True, exist_ok=True)
    for noted in ("calls.log", "unexpected.log"):
        (path / noted).unlink(missing_ok=True)
    (path / "state.json").write_text(json.dumps(state), encoding="utf-8", newline="\n")
    # Its arguments as the script under test wrote them: started from Git Bash, a Windows program is given every argument
    # that looks like a POSIX path rewritten (/etc/caddy/Caddyfile becomes C:/Program Files/Git/etc/caddy/Caddyfile) unless
    # MSYS is told not to. Nothing reads the two variables on Linux.
    script = '#!/usr/bin/env bash\nMSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL="*" STAND_IN="%s" exec "%s" -B "%s" "$@"\n' % (
        path.as_posix(), pathlib.Path(sys.executable).as_posix(), pathlib.Path(__file__).resolve().as_posix())
    (path / "docker").write_text(script, encoding="utf-8", newline="\n")
    os.chmod(path / "docker", 0o755)
    return str(path)


def shims(directory, short_sleeps=False):
    """What the scripts under test call besides docker, where the machine running the tests lacks it — a workstation
    with Git Bash has no `python3` (its Python is `python`) and no `flock`; CI on the VPS has both, and gets no shim
    (hermetic.workstation_tools: nothing the tests run in one sandbox competes for a lock).
    short_sleeps: a `sleep` that turns every wait of a second or more into 0.2 s (the 30 s a kill waits for the
    connections of the dead process), and leaves the shorter ones — the polls — as they are."""
    # Imported here: the stand-in itself, run once a `docker` call, has no use for it.
    from hermetic import workstation_tools
    path = pathlib.Path(directory)
    workstation_tools(path)
    if short_sleeps:
        script = '#!/usr/bin/env bash\ncase "$1" in 0.*) exec /usr/bin/sleep "$1" ;; *) exec /usr/bin/sleep 0.2 ;; esac\n'
        (path / "sleep").write_text(script, encoding="utf-8", newline="\n")
        os.chmod(path / "sleep", 0o755)


def calls(directory):
    """Every call the stand-in answered, in order."""
    noted = pathlib.Path(directory) / "calls.log"
    return noted.read_text(encoding="utf-8").splitlines() if noted.exists() else []


def unexpected(directory):
    """The calls the stand-in refused; empty when the script under test stayed within what its test expected."""
    noted = pathlib.Path(directory) / "unexpected.log"
    return noted.read_text(encoding="utf-8") if noted.exists() else ""


def read_state(directory):
    return json.loads((pathlib.Path(directory) / "state.json").read_text(encoding="utf-8"))


class Lock:
    """One call at a time on the state: the script under test calls from several background loops at once."""

    def __init__(self, directory):
        self.path = directory / "lock"

    def __enter__(self):
        for _ in range(4000):
            try:
                os.mkdir(self.path)
                return self
            except FileExistsError:
                # Left by a call killed while it held it (a script's trap kills its loops): taken over after 2 s.
                try:
                    if time.time() - os.path.getmtime(self.path) > 2:
                        os.rmdir(self.path)
                except OSError:
                    pass
                time.sleep(0.005)
        raise SystemExit("stand-in: the state stayed locked")

    def __exit__(self, *_):
        try:
            os.rmdir(self.path)
        except OSError:
            pass


def iso(instant):
    return instant.strftime("%Y-%m-%dT%H:%M:%S.") + "%03dZ" % (instant.microsecond // 1000)


def event(state, name):
    """What the test scripted for this event, once."""
    change = state.get("on", {}).pop(name, None)
    if not change:
        return
    state.setdefault("answers", {}).update(change.get("answers", {}))
    state.setdefault("on", {}).update(change.get("on", {}))
    for container, fields in change.get("containers", {}).items():
        state["containers"].setdefault(container, {}).update(fields)
    if "reconcile" in change:
        state["reconcile"] = change["reconcile"]
    if "migrator" in change:
        state["migrator"] = change["migrator"]
    if "tables" in change:
        state.setdefault("tables", {}).update(change["tables"])
    if "seconds" in change:
        state["sleep"] = change["seconds"]


def kind_of(sql):
    if '"__EFMigrationsHistory" ORDER BY' in sql:
        return "history"
    if 'count(*) FROM "__EFMigrationsHistory"' in sql:
        return "recorded"
    if 'INSERT INTO "__EFMigrationsHistory"' in sql:
        return "restored"
    if "pg_locks" in sql:
        return "locked"
    if "FROM game.game_switch ORDER BY game_id" in sql:
        return "games"
    if sql.startswith("ALTER ROLE ") or "FROM pg_roles WHERE rolname" in sql or sql.startswith("SELECT setting FROM pg_settings WHERE name = "):
        return "role"
    if "'stuck'" in sql:
        return "after"
    if "'machineTurns'" in sql:
        return "tables"
    if "FROM game.bet AS b" in sql and "r.status IN (1, 2, 5)" in sql:
        return "unsettled"
    if "FROM game.card_round WHERE status = 1" in sql:
        return "tables-unsettled"
    if "usename = 'platform_app' AND client_addr" in sql:
        return "connections"
    if "r.bet_ms + r.pay_ms" in sql:
        return "length"
    if sql.lstrip().startswith("SELECT l.epoch, coalesce("):
        return "lease"
    if "'watched'" in sql:
        if "AND (true)" in sql:
            return "now"
        if "AND (r.status = 2)" in sql:
            return "paying"
        if "milliseconds'" in sql:
            return "closing"
        if "r.opens_at + interval" in sql:
            return "betting"
    if "game.session_game" in sql:
        return "sessions"
    return "other"


SERVER_SETTINGS = {"log_min_duration_statement": "500", "log_parameter_max_length": "0"}


def role_statement(state, user, sql):
    """The statements of a pinned run about the runtime role's log settings: kept, so that a test reads back what the
    run left."""
    role, faults = state.setdefault("role", {}), state.get("pin") or {}
    server = dict(SERVER_SETTINGS, **(state.get("server") or {}))
    setting = re.fullmatch(r"ALTER ROLE (\w+) SET (\w+) = (\w+)", sql)
    if setting:
        if faults.get("alter") != "ignored":
            role[setting.group(2)] = setting.group(3)
        return 0, "ALTER ROLE\n"
    reset = re.fullmatch(r"ALTER ROLE (\w+) RESET (\w+)", sql)
    if reset:
        if faults.get("reset") != "ignored":
            role.pop(reset.group(2), None)
        return 0, "ALTER ROLE\n"
    if sql.startswith("SELECT coalesce(array_to_string(rolconfig, ','), '') FROM pg_roles WHERE rolname = "):
        return 0, ",".join("%s=%s" % pair for pair in sorted(role.items())) + "\n"
    in_catalog = re.search(r"WHERE setting LIKE '(\w+)=%'\), 'server default'\) FROM pg_roles WHERE rolname = ", sql)
    if in_catalog:
        return 0, role.get(in_catalog.group(1), "server default") + "\n"
    asked = re.fullmatch(r"SELECT setting FROM pg_settings WHERE name = '(\w+)'", sql)
    if asked:
        own = role if user != "platform_owner" else {}
        return 0, own.get(asked.group(1), server.get(asked.group(1), "")) + "\n"
    return None


def psql(state, arguments):
    sql = arguments[arguments.index("-c") + 1]
    user = arguments[arguments.index("-U") + 1] if "-U" in arguments else ""
    if user not in ("", "platform_owner") and (state.get("pin") or {}).get("sessions") == "refused":
        sys.stderr.write('psql: error: connection to server on socket failed: FATAL:  Peer authentication failed for user "%s"\n' % user)
        return 2, ""
    if kind_of(sql) == "role" and "role" not in state.get("answers", {}):
        return role_statement(state, user, sql)
    if user not in ("", "platform_owner") and sql == "SELECT 1":
        return 0, "1\n"
    queue = state.setdefault("answers", {}).get(kind_of(sql))
    # This call's answer is taken first: what the look changes holds from the next call on.
    answer = None if queue is None else queue[0]
    if queue is not None and len(queue) > 1:
        queue.pop(0)
    event(state, "look " + kind_of(sql))
    if answer is None and kind_of(sql) == "games":
        return 0, "".join("%s\n" % game for game in sorted(state.get("games", {}), key=int))
    if answer is None:
        # Unscripted, a count is 0: "other", and what an earlier run has still to settle — nothing, unless a test says so.
        return 0, "0\n" if kind_of(sql) in ("other", "unsettled", "tables-unsettled", "sessions") else ""
    if answer == "!":
        return 2, ""
    # The database's clock, in milliseconds: @now, @now+500, @now-20000 — and @t0, the clock when it was first named.
    now_ms = int(time.time() * 1000)

    def instant(match):
        start = now_ms if match.group(1) == "now" else state.setdefault("t0", now_ms)
        return str(start + int(match.group(2) or 0))
    answer = re.sub(r"@(now|t0)([+-]\d+)?", instant, answer)
    return 0, answer + "\n" if answer else ""


def game_status(state, game):
    """The worker's `game-status <game>`: the next answer the test scripted for it. Each call is the event "game-status"
    (what the test scripted on it holds from the next call on: a worker restarted between two looks)."""
    state.setdefault("asked", {})[game] = state.setdefault("asked", {}).get(game, 0) + 1
    event(state, "game-status")
    queue = state.get("games", {}).get(game)
    if not queue:
        sys.stderr.write("game-status: game %s has no switch — it is not a game this database knows\n" % game)
        return worker_codes()["unknownGame"], ""
    answer = queue[0]
    if len(queue) > 1:
        queue.pop(0)
    if "exit" in answer:
        if answer.get("error"):
            sys.stderr.write(answer["error"] + "\n")
        return answer["exit"], answer.get("out", "")
    return 0, json.dumps(answer, separators=(",", ":"), ensure_ascii=False) + "\n"


def worker_codes():
    """The worker's exit codes, from the one place the scripts name them (deploy/scripts/game_status.py)."""
    import importlib.util
    script = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "game_status.py"
    spec = importlib.util.spec_from_file_location("game_status", script)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return {"unknownGame": module.UNKNOWN_GAME, "couldNotRun": module.COULD_NOT_RUN, "unknownCommand": module.UNKNOWN_COMMAND}


def inspect(state, arguments):
    if arguments and arguments[0] == "-f":
        template, name = arguments[1], arguments[2]
    else:
        template, name = None, arguments[0]
    container = state["containers"].get(name)
    if container is None:
        if template is not None and "State.StartedAt" in template:
            # What docker answers the game probe's look at a container that is not there.
            sys.stderr.write("Error: No such object: %s\n" % name)
        return 1, ""
    if template is None:
        return 0, "[]\n"
    health = "healthy" if container["running"] else "unhealthy"
    if "RestartCount" in template and "Health" in template:
        return 0, "%d %s\n" % (container.get("restarts", 0), health)
    if "State.StartedAt" in template:
        # The game probe's look at the worker: its status, its RestartCount and when it started (long ago, unless said).
        status = "running" if container["running"] else container.get("status", "exited")
        return 0, "%s %d %s\n" % (status, container.get("restarts", 0), container.get("started_at", "2026-10-10T08:00:00.123456789Z"))
    for marker, value in (
            ("HostConfig.CpusetCpus", container.get("cpuset", "")),
            ("State.Running", "true" if container["running"] else "false"),
            # running, or what the test says of one that does not run (created: never started), exited unless said.
            ("State.Status", "running" if container["running"] else container.get("status", "exited")),
            ("RestartCount", str(container.get("restarts", 0))),
            ("State.Health", health),
            ("State.ExitCode", str(container.get("exit", 0))),
            ("State.Pid", "4242"),
            ("NetworkSettings", "10.0.0.5"),
            ("Config.Env", "DOTNET_gcServer=1\nPATH=/usr/bin"),
            ("image.revision", container.get("revision", "")),
            ("config-hash", container.get("hash", "hash-of-" + name)),
            (".Id", "id-of-%s-%d" % (name, container.get("restarts", 0)))):
        if marker in template:
            return 0, value + "\n"
    return None


def configured(state, project, service):
    """What Compose would make a service as now (its config hash): its name — and, for a game host colour or Caddy of a
    stack whose home is known, the runtime settings a load run wrote for it (<home>/staging/runtime-<service>.env): to
    Compose a change of that file is a change of the service, and the container is made anew. Without such settings the
    hash is the one a container that never met any carries."""
    kind = "gamehost" if service.startswith("gamehost-") else service
    settings = ""
    if state.get("home") and kind in ("gamehost", "caddy"):
        path = pathlib.Path(state["home"]) / "staging" / ("runtime-%s.env" % kind)
        if path.exists():
            settings = ",".join(path.read_text(encoding="utf-8").split())
    return "hash-of-%s-%s-1" % (project, service) + ("+" + settings if settings else "")


def compose(state, arguments):
    project = arguments[arguments.index("-p") + 1]
    verbs = [a for a in arguments if a in ("up", "run", "build", "config", "rm")]
    if not verbs:
        return None
    verb = verbs[0]
    rest = arguments[arguments.index(verb) + 1:]
    if verb == "config":
        service = rest[-1]
        if "--hash" not in rest:
            # `config SERVICE`: the service as Compose renders it — of which a test scripts the table-server slot alone.
            slot = (state.get("slots") or {}).get(service)
            return 0, "services:\n  %s:\n    environment:\n%s" % (service, '      Tables__Slot: "%s"\n' % slot if slot else "")
        # `config --hash SERVICE`: what the service would be made as now — the hash its running container carries.
        return 0, "%s %s\n" % (service, configured(state, project, service))
    if verb in ("build", "rm"):
        return 0, ""
    if verb == "up":
        service = rest[-1]
        if "migrator" in rest:
            # One shot: started, it has run to its end by the time anyone asks.
            run = state.get("migrator") or {}
            if not run.get("missing"):
                state["containers"]["%s-migrator-1" % project] = {"running": False, "restarts": 0, "exit": run.get("exit", 0),
                                                                   "revision": state.get("tag", "")}
            event(state, "up migrator")
            if run.get("exit", 0) != 0 and len([a for a in rest if not a.startswith("-")]) > 1:
                sys.stderr.write('service "migrator" didn\'t complete successfully: exit %d\n' % run["exit"])
                return 1, ""
        if service.startswith("gamehost-"):
            state["containers"]["%s-%s-1" % (project, service)] = {"running": True, "restarts": 0, "exit": 0, "revision": state.get("tag", ""),
                                                                   "hash": configured(state, project, service)}
            state.setdefault("made", []).append(configured(state, project, service))
            event(state, "up " + service)
        caddy = "%s-caddy-1" % project
        if "caddy" in rest and caddy in state["containers"]:
            # Recreated only when its configuration changed: a new container, with nothing of what was done to the old one.
            now = configured(state, project, "caddy")
            if state["containers"][caddy].get("hash", "hash-of-" + caddy) != now:
                state["containers"][caddy] = {"running": True, "restarts": 0, "exit": 0, "revision": state.get("tag", ""), "hash": now}
                state.setdefault("made", []).append(now)
        return 0, ""
    # run: the load generator's `seed` or `run`.
    if "seed" in rest:
        return 0, ""
    generator = state["generator"]
    report_name = pathlib.PurePosixPath(rest[rest.index("--report") + 1]).name
    now = datetime.now(timezone.utc)
    instants = {"@ramp": iso(now - timedelta(seconds=10)), "@hold": iso(now), "@end": iso(now + timedelta(hours=1)),
                "@shutdown": iso(now + timedelta(hours=1, seconds=1))}
    text = json.dumps(generator["report"])
    for name, instant in instants.items():
        text = text.replace(name, instant)
    target = pathlib.Path(state["home"]) / "staging" / "loadgen" / report_name
    target.write_text(text, encoding="utf-8", newline="\n")
    state["sleep"] = generator.get("seconds", 1)
    # While it runs, Docker lists its container (a pinned run pins it then); `main` takes it off the list when it ends.
    state["generator_container"] = "id-of-the-generator"
    return generator.get("exit", 0), "generator: %s\n" % " ".join(rest)


def metrics_lines(name, more):
    carried = dict(SNAPSHOT, timings=more.get("timings", {}), counts=dict(SNAPSHOT["counts"], **more.get("counts", {})))
    snapshot = json.dumps(carried, separators=(",", ":"))
    line = {"Timestamp": iso(datetime.now(timezone.utc)) + " ", "EventId": 0, "LogLevel": "Information", "Category": METRICS_CATEGORY,
            "Message": "Realtime metrics " + snapshot, "State": {"Message": "Realtime metrics " + snapshot, "Snapshot": snapshot}}
    return json.dumps(line, separators=(",", ":")) + "\n" + '{"Category":"Other","Message":"a line of %s that is no metrics line"}\n' % name


def handle(state, arguments):
    """(exit code, stdout), or None for a call the stand-in does not know."""
    command, rest = arguments[0], arguments[1:]
    containers = state["containers"]
    if command == "compose":
        return compose(state, rest)
    if command == "inspect":
        return inspect(state, rest)
    if command == "image":
        return 0, ""
    if command == "ps":
        if any("service=loadgen" in a for a in rest):
            return 0, state["generator_container"] + "\n" if state.get("generator_container") else ""
        return 0, "".join(name + "\n" for name, container in sorted(containers.items()) if container["running"])
    if command == "stats":
        names = [a for a in rest if a in containers]
        return 0, "".join(json.dumps({"Name": name, "MemUsage": "100MiB / 4GiB", "CPUPerc": "1.00%"}) + "\n" for name in names)
    if command == "update":
        # `docker update --cpuset-cpus SET name...`: in place, and kept.
        if rest[:1] != ["--cpuset-cpus"] or len(rest) < 3:
            return None
        if (state.get("pin") or {}).get("update") == "refused":
            sys.stderr.write("Error response from daemon: Cannot update container: cpuset.cpus: invalid argument\n")
            return 1, ""
        for name in rest[2:]:
            if name == state.get("generator_container"):
                state["generator_cpuset"] = rest[1]
            elif name in containers:
                containers[name]["cpuset"] = rest[1]
            else:
                sys.stderr.write("Error response from daemon: No such container: %s\n" % name)
                return 1, ""
        return 0, "".join(name + "\n" for name in rest[2:])
    if command == "logs":
        name = rest[-1]
        if name.endswith("-migrator-1") and name in containers:
            return 0, "".join(line + "\n" for line in (state.get("migrator") or {}).get("log", []))
        if name.endswith("-postgres-1") and name in containers:
            return 0, "".join(line + "\n" for line in state.get("postgres_log") or [])
        return (0, metrics_lines(name, state.get("metrics") or {})) if name in containers else (1, "")
    if command == "wait":
        # A container's exit code, as `docker wait` prints it once the container has stopped.
        name = rest[-1]
        return (0, "%d\n" % containers[name].get("exit", 0)) if name in containers else (1, "")
    if command == "exec":
        name, inner = rest[0], rest[1:]
        if inner[0] == "psql":
            return psql(state, inner)
        if inner[:3] == ["dotnet", "Platform.Worker.dll", "game-status"] and len(inner) == 4:
            return game_status(state, inner[3])
        if inner[:3] == ["dotnet", "Platform.Worker.dll", "tables-list"]:
            queue = (state.get("tables") or {}).get("list") or [{"slots": []}]
            answer = queue[0]
            if len(queue) > 1:
                queue.pop(0)
            return 0, json.dumps(answer, separators=(",", ":")) + "\n"
        if inner[:3] == ["dotnet", "Platform.Worker.dll", "tables-switch"]:
            queue = (state.get("tables") or {}).get("switch") or [0]
            code = queue[0]
            if len(queue) > 1:
                queue.pop(0)
            if code == 0:
                event(state, "switch")
            return code, ""
        if inner[:3] == ["dotnet", "Platform.Worker.dll", "reconcile"]:
            reconcile = state.get("reconcile", {"exit": 2, "line": ""})
            for line in reconcile.get("errors", []):
                sys.stderr.write(line + "\n")
            return reconcile["exit"], reconcile["line"] + "\n" if reconcile["line"] else ""
        if inner[0] == "caddy":
            return 0, ""
        if inner[0] == "wget":
            # Asked from Caddy's container, by its name on the stack's network: the api answers when its container runs.
            api = containers.get(name[:-len("caddy-1")] + "api-1") if name.endswith("-caddy-1") else None
            return (0, "") if api and api["running"] else (1, "")
        if inner[0] == "bash" and re.fullmatch(r"kill -9 \d+", inner[-1]) and name in containers:
            event(state, "kill")
            return 0, ""
        return None
    if command == "run":
        if rest and re.fullmatch(r"kill -9 \d+", rest[-1]):
            event(state, "kill")
            return 0, ""
        if "-d" in rest and "--name" in rest:
            containers[rest[rest.index("--name") + 1]] = {"running": True, "restarts": 0, "exit": 0}
            return 0, "id-of-a-helper\n"
        return None
    if command == "stop":
        name = rest[-1]
        if name not in containers:
            return 1, ""
        containers[name]["running"] = False
        event(state, "stop " + name)
        return 0, name + "\n"
    if command == "start":
        name = rest[-1]
        if name not in containers:
            return 1, ""
        containers[name]["running"] = True
        event(state, "start " + name)
        return 0, name + "\n"
    if command == "rm":
        containers.pop(rest[-1], None)
        return 0, ""
    if command == "kill":
        return 0, ""
    return None


def main(arguments):
    # As docker writes: UTF-8, each line ended by LF. On Windows Python's text layer ends them with CR LF, and the script
    # under test carries the CR at the end of every word it reads (the ids of `docker ps -q`, given to `docker stats`).
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", newline="\n")
    directory = pathlib.Path(os.environ["STAND_IN"])
    with Lock(directory):
        state = json.loads((directory / "state.json").read_text(encoding="utf-8"))
        state.pop("sleep", None)
        answer = handle(state, arguments)
        with open(directory / ("calls.log" if answer is not None else "unexpected.log"), "a", encoding="utf-8", newline="\n") as noted:
            noted.write(" ".join(a.replace("\n", " ") for a in arguments) + "\n")
        pause = state.pop("sleep", 0)
        (directory / "state.json").write_text(json.dumps(state), encoding="utf-8", newline="\n")
    if answer is None:
        sys.stderr.write("docker stand-in: a call no test expected: %s\n" % " ".join(arguments))
        return 97
    code, output = answer
    sys.stdout.write(output)
    sys.stdout.flush()
    if pause:
        time.sleep(pause)
    if state.get("generator_container") and "--report" in arguments:
        # The generator: until the test lets it end, when it said so — and off Docker's list once it has.
        until = (state.get("generator") or {}).get("until")
        for _ in range(1200):
            if not until or os.path.exists(until):
                break
            time.sleep(0.05)
        with Lock(directory):
            ended = json.loads((directory / "state.json").read_text(encoding="utf-8"))
            ended.pop("generator_container", None)
            (directory / "state.json").write_text(json.dumps(ended), encoding="utf-8", newline="\n")
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
