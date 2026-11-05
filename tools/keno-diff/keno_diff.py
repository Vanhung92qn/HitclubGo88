#!/usr/bin/env python3
"""Holds the server's Keno tables against the client's (docs/THIET-KE-KENO.md §6, step B):
- every gate of MAP_BET_BOX and TYPE_RESULT (Config3995.ts) must be in backend/src/Games.Keno/Gate.cs under the same number and name,
  and the other way round; key 21 is the tickets' ("numbers"), not a gate;
- the ticket table: the eighteen labels of the rules popup (PopupHelp3995.prefab, ListNumberRate, "8win7" ... "2win2") must be
  backend/src/Games.Keno/Paytable.cs's lines, in reverse (the popup fills them from its last label upward, PopupHelp3995.ts:154-161);
- the rules popup's rate rows (ListGateRate) name one gate each for a pair the board shows on one row: every such pair must pay alike.

The client is not in this repository (Client/ is its own), so this runs where a checkout of it is:
    python -B tools/keno-diff/keno_diff.py C:/SourceCode/Client
Exit code: 0 = identical, 1 = a difference, 2 = misconfiguration. A check that saw nothing proves nothing: it counts what it compared
and demands 21 keys with "numbers", 18 ticket labels with "8win7" and 12 rate rows.
"""
import json
import re
import sys
from pathlib import Path

# The rows of the rules popup's rate table that show two gates (the rules image's "TÀI / XỈU" …): the row's node, the other gate's box.
SHARED_ROWS = {
    "big": "small", "even": "odd", "big_even": "small_even", "big_odd": "small_odd", "dragon": "tiger",
    "most_up": "most_down", "metal": "earth", "fire": "wood",
}


def read_client(client: Path):
    root = client / "assets/cc30-keno-3995"
    config = (root / "_restored_scripts/r000/Config3995.ts").read_text(encoding="utf8")

    def table(name):
        body = re.search(name + r": \{(.*?)\}", config, re.S)
        if not body:
            raise SystemExit(f"client: {name} not found")
        return {int(k): v for k, v in re.findall(r'(\d+): "([a-z_]+)"', body.group(1))}

    boxes = table("MAP_BET_BOX")
    results = table("TYPE_RESULT")
    prefab = json.loads((root / "prefabs/popups/PopupHelp3995.prefab").read_text(encoding="utf8"))
    component = next(x for x in prefab if isinstance(x, dict) and "listRateLayer" in x)

    def children(prop):
        node = prefab[component[prop]["__id__"]]
        return [prefab[child["__id__"]]["_name"] for child in node.get("_children", [])]

    return boxes, results, children("listRateLayer"), children("listGateRateLayer")


def read_server(repo: Path):
    gate = (repo / "backend/src/Games.Keno/Gate.cs").read_text(encoding="utf8")
    numbers = {name: int(value) for name, value in re.findall(r"^\s+(\w+) = (\d+),$", gate.split("public static class Gates")[0], re.M)}
    result_body = gate.split("public static string ResultName")[1].split("};")[0]
    results = {numbers[name]: text for name, text in re.findall(r'GateKind\.(\w+) => "([a-z_]+)"', result_body)}
    box_body = gate.split("public static string BoxName")[1].split("};")[0]
    boxes = dict(results)
    boxes.update({numbers[name]: text for name, text in re.findall(r'GateKind\.(\w+) => "([a-z_]+)"', box_body)})
    paytable = (repo / "backend/src/Games.Keno/Paytable.cs").read_text(encoding="utf8")
    lines = [(int(n), int(h)) for n, h, _ in re.findall(r"new\((\d), (\d), ([\d_]+)\)", paytable)]
    rates = {}
    for names, value in re.findall(r"((?:GateKind\.\w+(?: or )?)+) => ([\d_]+),", paytable.split("public static int ReturnHundredths(GateKind")[1].split("};")[0]):
        for name in re.findall(r"GateKind\.(\w+)", names):
            rates[numbers[name]] = int(value.replace("_", ""))
    return boxes, results, lines, rates


def differences(client, server):
    client_boxes, client_results, labels, rows = client
    server_boxes, server_results, lines, rates = server
    found = []
    gates = {k: v for k, v in client_boxes.items() if k != 21}
    if client_boxes.get(21) != "numbers":
        found.append(f"client key 21 is {client_boxes.get(21)!r}, not the tickets' 'numbers'")
    for number in sorted(set(gates) | set(server_boxes)):
        if gates.get(number) != server_boxes.get(number):
            found.append(f"gate {number} box: client {gates.get(number)} server {server_boxes.get(number)}")
    result_gates = {k: v for k, v in client_results.items() if k != 21}
    for number in sorted(set(result_gates) | set(server_results)):
        if result_gates.get(number) != server_results.get(number):
            found.append(f"gate {number} result name: client {result_gates.get(number)} server {server_results.get(number)}")
    expected = [f"{n}win{h}" for n, h in reversed(lines)]
    if labels != expected:
        found.append(f"ticket labels: client {labels} server (reversed er order) {expected}")
    by_name = {name: number for number, name in gates.items()}
    for row in rows:
        other = SHARED_ROWS.get(row)
        if row not in by_name or (other and other not in by_name):
            found.append(f"rate row {row}: no such box")
            continue
        if other and rates.get(by_name[row]) != rates.get(by_name[other]):
            found.append(f"rate row {row}: {row} pays {rates.get(by_name[row])}, {other} pays {rates.get(by_name[other])}")
    for number in gates:
        if number not in rates:
            found.append(f"gate {number}: no rate on the server")
    return found


def main(argv):
    if len(argv) != 2 or not Path(argv[1]).is_dir():
        print(__doc__)
        return 2
    client = read_client(Path(argv[1]))
    server = read_server(Path(__file__).resolve().parents[2])
    boxes, _, labels, rows = client
    if len(boxes) != 21 or boxes.get(21) != "numbers" or len(labels) != 18 or "8win7" not in labels or len(rows) != 12:
        print(f"saw {len(boxes)} keys, {len(labels)} ticket labels and {len(rows)} rate rows in the client: not the tables this checks")
        return 2
    found = differences(client, server)
    for line in found:
        print(line)
    print(f"compared {len(boxes)} keys, {len(labels)} ticket labels, {len(rows)} rate rows: {len(found)} differences")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
