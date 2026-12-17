#!/usr/bin/env python3
"""Holds the server's table of Roulette gates against the client's (docs/lich-su/THIET-KE-ROULETTE.md §6): every gate of
MapGateInfo (GameDefine3959.ts) must be in backend/src/Games.Roulette/Gate.cs with the same group and the same numbers, and
the other way round; the wheel's order and the colours too.

The client is not in this repository (Client/ is its own), so this runs where a checkout of it is:
    python -B tools/roulette-diff/roulette_diff.py C:/SourceCode/Client
Exit code: 0 = identical, 1 = a difference, 2 = misconfiguration. A check that saw nothing proves nothing: it counts what it
compared and demands 157 gates and the gate 160.
"""
import re
import sys
from pathlib import Path

GROUPS = ["Straight", "Split", "Street", "Corner", "Line", "Column", "Dozen", "RedBlack", "OddEven", "LowHigh"]


def read_client(client: Path):
    source = (client / "assets/cc30-roulette-3D-3959/_restored_scripts/r000/GameDefine3959.ts").read_text(encoding="utf8")
    body = re.search(r"o\.MapGateInfo = \{(.*?)\n\}, o\.NUMBER_SELECT_BET", source, re.S)
    if not body:
        raise SystemExit("client: MapGateInfo not found")
    gates = {}
    colors = {}
    pattern = r'(\d+): \{\s*code: "[^"]+",\s*gr: (\d+),\s*gate: \[([\d, ]+)\],\s*w: \d+(?:,\s*color: (\d))?\s*\}'
    for gate_id, group, numbers, color in re.findall(pattern, body.group(1)):
        ids = [int(x) for x in numbers.split(",")]
        # Ids above 37 in a gate's list are its own, to light it: not numbers.
        gates[int(gate_id)] = (GROUPS[int(group) - 1], sorted(i - 1 for i in ids if i <= 37))
        if color:
            colors[int(gate_id) - 1] = int(color)
    wheel = re.search(r"static WHEEL_NUMBER = \[([\d, ]+)\]", source)
    if not wheel:
        raise SystemExit("client: WHEEL_NUMBER not found")
    return gates, colors, [int(x) for x in wheel.group(1).split(",")]


def read_server(repo: Path):
    source = (repo / "backend/src/Games.Roulette/Gate.cs").read_text(encoding="utf8")
    gates = {}
    for gate_id, group, numbers in re.findall(r"new\((\d+), GateGroup\.(\w+), \[([\d, ]+)\]\)", source):
        gates[int(gate_id)] = (group, [int(x) for x in numbers.split(",")])
    wheel_source = (repo / "backend/src/Games.Roulette/Wheel.cs").read_text(encoding="utf8")
    order = re.search(r"Order \{ get; \} =\s*\[([\d, ]+)\]", wheel_source)
    reds = re.search(r"Reds = \[([\d, ]+)\]", wheel_source)
    if not order or not reds:
        raise SystemExit("server: the wheel's order or its reds not found")
    red = {int(x) for x in reds.group(1).split(",")}
    colors = {n: 0 if n == 0 else (1 if n in red else 2) for n in range(37)}
    return gates, colors, [int(x) for x in order.group(1).split(",")]


def differences(client, server):
    client_gates, client_colors, client_wheel = client
    server_gates, server_colors, server_wheel = server
    found = []
    for gate_id in sorted(set(client_gates) | set(server_gates)):
        if client_gates.get(gate_id) != server_gates.get(gate_id):
            found.append(f"gate {gate_id}: client {client_gates.get(gate_id)} server {server_gates.get(gate_id)}")
    for number in sorted(set(client_colors) | set(server_colors)):
        if client_colors.get(number) != server_colors.get(number):
            found.append(f"number {number}: client colour {client_colors.get(number)} server {server_colors.get(number)}")
    if client_wheel != server_wheel:
        found.append(f"wheel: client {client_wheel} server {server_wheel}")
    return found


def main(argv):
    if len(argv) != 2 or not Path(argv[1]).is_dir():
        print(__doc__)
        return 2
    client = read_client(Path(argv[1]))
    server = read_server(Path(__file__).resolve().parents[2])
    if len(client[0]) != 157 or 160 not in client[0] or len(client[2]) != 37:
        print(f"saw {len(client[0])} gates and {len(client[2])} pockets in the client: not the table this checks")
        return 2
    found = differences(client, server)
    for line in found:
        print(line)
    print(f"compared {len(client[0])} gates, {len(client[1])} colours, {len(client[2])} pockets: {len(found)} differences")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
