"""What the worker's two game commands answer — `game-status` and `game-switch` (backend: GameCommands.cs) — for the
scripts here that ask them: the switch drill's verdict (switch-drill-verdict.py) and the rollout's probe (game-probe.py).
A module, not a command: found beside the script that imports it.

Two things live here, and nowhere else in deploy/scripts:
  - the commands' EXIT CODES, named. They may get numbers of their own (review P5.6 round 4 gave them 0, 3 and 4): that
    is a change of these four lines. tools/test_switch_drill_verdict.py holds each to its constant in the backend's source
    (GameCommands.Done, .UnknownGame, .CouldNotRun; HostArguments.UnknownCommand);
  - how a field of their one line of JSON is read: by its NAME, a field this never heard of passed over, and one that is
    not there read as None — never as false. The commands gain fields (rounds 4 and 5: switch_unknown_to_driver — true,
    false, or null for "cannot tell yet" —, tell_after_seconds, warning), and an older worker has fewer.

Standard library only."""
import datetime
import json

# Done: the switch is as asked, or the status was read.
DONE = 0
# Refused: the game has no switch — it is not a game this database knows.
UNKNOWN_GAME = 3
# Could not run: the arguments are not a command, or the database is out of reach.
COULD_NOT_RUN = 4
# The worker's refusal of a word that is no command of its own (an image of before the game commands refuses these two).
UNKNOWN_COMMAND = 2


def milliseconds(instant):
    """An instant as the worker writes it (2026-10-10T09:12:31.482Z), in milliseconds; None for what is none."""
    try:
        moment = datetime.datetime.strptime(instant, "%Y-%m-%dT%H:%M:%S.%fZ").replace(tzinfo=datetime.timezone.utc)
    except (TypeError, ValueError):
        return None
    return int(moment.timestamp()) * 1000 + moment.microsecond // 1000


def at(document, path):
    """The field at a dotted path of a JSON document — a list by its index — or None when the way there ends."""
    for name in path.split("."):
        if isinstance(document, dict):
            document = document.get(name)
        elif isinstance(document, list):
            try:
                document = document[int(name)]
            except (ValueError, IndexError):
                return None
        else:
            return None
    return document


def read_json(text):
    """The document a command printed; None for nothing, and for what is no JSON."""
    try:
        return json.loads(text) if text.strip() else None
    except ValueError:
        return None
