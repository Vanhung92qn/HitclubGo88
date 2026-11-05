#!/usr/bin/env python3
"""Holds the server's Xeng tables against the client's (docs/THIET-KE-XENG.md §6): the ring of 24 cells, the symbol and gate
numbering, the order of the betting boxes and the per-gate limits.

- The ring: R3985L.scene, the RollerSymbols3985 component's `layerSymbols` children symbol1..symbol24. A cell's kind is the index
  (+1) of its own sprite in the component's `resultMap`, or, for the two cells the scene draws with their "spin" picture (cells 10
  and 12), in its `highlightMap`, which holds exactly those pictures (RollerSymbols3985.ts:196-210 maps a kind to both). Their
  `effect` children are copies of their neighbours' and are ignored.
- The numbering: MAP_RESULT_BOX, SCORE_TYPE and MAP_BET_BOX of Config3985.ts against SymbolKind, ScoreSide and Gate of
  backend/src/Games.Xeng/Symbol.cs, by name; the boxes' order in the scene (CompoBet3985 `listBetBoxes`) against MAP_BET_BOX.
- The limits: Config3985.MAX_BET against GateLimits.Approved (backend/src/Games.Xeng/BetAdmission.cs).

The client is not in this repository (Client/ is its own), so this runs where a checkout of it is:
    python -B tools/xeng-diff/xeng_diff.py C:/SourceCode/Client
Exit code: 0 = identical, 1 = a difference, 2 = misconfiguration. A check that saw nothing proves nothing: it counts what it
compared and demands 24 cells, 19 kinds, 10 gates, LUCKY on cell 11 and JACKPOT on cell 23.
"""
import json
import re
import sys
from pathlib import Path

ROLLER = "d7207yBtg5KnqVkWpysfa+F"  # RollerSymbols3985's class id (X/r008/RollerSymbols3985.ts header)
COMPO = "8e698GpekxCV43YTtyUMjUK"  # CompoBet3985's class id


def norm(name: str) -> str:
    return name.replace("_", "").lower()


def object_map(source: str, name: str) -> dict:
    body = re.search(name + r": \{(.*?)\}", source, re.S)
    if not body:
        raise SystemExit(f"client: {name} not found")
    return {key: value for key, value in re.findall(r'(\w+): "?([\w.]+)"?', body.group(1))}


def read_client(client: Path):
    bundle = client / "assets/cc30-xeng-3985"
    scene = json.loads((bundle / "R3985L.scene").read_text(encoding="utf8"))
    roller = next(o for o in scene if o.get("__type__") == ROLLER)
    result_map = [r["__uuid__"] for r in roller["resultMap"]]
    highlight_map = [r["__uuid__"] for r in roller["highlightMap"]]
    cells = []
    for child in scene[roller["layerSymbols"]["__id__"]]["_children"]:
        node = scene[child["__id__"]]
        sprite = next(scene[c["__id__"]] for c in node["_components"] if scene[c["__id__"]].get("__type__") == "cc.Sprite")
        uuid = sprite["_spriteFrame"]["__uuid__"]
        if uuid in result_map:
            cells.append(result_map.index(uuid) + 1)
        elif uuid in highlight_map:
            cells.append(highlight_map.index(uuid) + 1)
        else:
            raise SystemExit(f"client: {node['_name']} shows a picture of no kind")
    compo = next(o for o in scene if o.get("__type__") == COMPO)
    boxes = [scene[b["__id__"]]["_name"] for b in compo["listBetBoxes"]]

    config = (bundle / "_restored_scripts/r000/Config3985.ts").read_text(encoding="utf8")
    kinds = {norm(k): int(v) for k, v in object_map(config, "MAP_RESULT_BOX").items()}
    gates = {int(k): v for k, v in object_map(config, "MAP_BET_BOX").items()}
    sides = {norm(k): int(v) for k, v in object_map(config, "SCORE_TYPE").items()}
    limits = re.search(r'static MAX_BET = "([\d:,]+)"', config)
    if not limits:
        raise SystemExit("client: MAX_BET not found")
    max_bet = {int(k): int(v) for k, v in (pair.split(":") for pair in limits.group(1).split(","))}
    return cells, boxes, kinds, gates, sides, max_bet


def enum_of(source: str, name: str) -> dict:
    body = re.search(r"public enum " + name + r"\s*\{(.*?)\n\}", source, re.S)
    if not body:
        raise SystemExit(f"server: enum {name} not found")
    return {norm(k): int(v) for k, v in re.findall(r"(\w+) = (\d+),", body.group(1))}


def read_server(repo: Path):
    root = repo / "backend/src/Games.Xeng"
    symbol = (root / "Symbol.cs").read_text(encoding="utf8")
    kinds, sides, gates = enum_of(symbol, "SymbolKind"), enum_of(symbol, "ScoreSide"), enum_of(symbol, "Gate")
    ring = (root / "Ring.cs").read_text(encoding="utf8")
    layout = re.search(r"Layout =\s*\[(.*?)\];", ring, re.S)
    if not layout:
        raise SystemExit("server: Ring.Layout not found")
    cells = [kinds[norm(name)] for name in re.findall(r"SymbolKind\.(\w+)", layout.group(1))]
    admission = (root / "BetAdmission.cs").read_text(encoding="utf8")
    approved = re.search(r"GateLimits Approved \{ get; \} = new\(\s*\[(.*?)\]", admission, re.S)
    if not approved:
        raise SystemExit("server: GateLimits.Approved not found")
    limits = [int(x.replace("_", "")) for x in re.findall(r"[\d_]+", approved.group(1))]
    return cells, kinds, gates, sides, limits


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__)
        return 2
    client = Path(sys.argv[1])
    repo = Path(__file__).resolve().parents[2]
    c_cells, boxes, c_kinds, c_gates, c_sides, max_bet = read_client(client)
    s_cells, s_kinds, s_gates, s_sides, s_limits = read_server(repo)
    problems = []
    if c_cells != s_cells:
        problems += [f"cell {i + 1}: client {c} server {s}" for i, (c, s) in enumerate(zip(c_cells, s_cells)) if c != s]
        if len(c_cells) != len(s_cells):
            problems.append(f"cells: client {len(c_cells)} server {len(s_cells)}")
    for name, value in c_kinds.items():
        table = s_sides if name in ("small", "tie", "big") else s_kinds
        if table.get(name) != value:
            problems.append(f"kind {name}: client {value} server {table.get(name)}")
    for gate_id, name in c_gates.items():
        if s_gates.get(norm(name)) != gate_id:
            problems.append(f"gate {name}: client {gate_id} server {s_gates.get(norm(name))}")
    if [norm(b) for b in boxes] != [norm(c_gates[i]) for i in sorted(c_gates)]:
        problems.append(f"boxes in the scene {boxes} are not MAP_BET_BOX's order")
    if [max_bet[i] for i in sorted(max_bet)] != s_limits:
        problems.append(f"limits: client MAX_BET {max_bet} server {s_limits}")
    for name, value in c_sides.items():
        if s_sides.get(name) != value:
            problems.append(f"side {name}: client {value} server {s_sides.get(name)}")

    seen = (len(c_cells), len(c_kinds) - len(c_sides), len(c_gates))
    if seen != (24, 19, 10) or c_cells[10] != 19 or c_cells[22] != 18:
        print(f"misconfigured: compared {seen} cells/kinds/gates, LUCKY at {c_cells.index(19) + 1 if 19 in c_cells else None}")
        return 2
    for problem in problems:
        print(problem)
    print(f"compared {seen[0]} cells, {seen[1]} kinds, {len(c_sides)} sides, {seen[2]} gates, {len(boxes)} boxes, {len(s_limits)} limits: "
          + ("identical" if not problems else f"{len(problems)} differences"))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
