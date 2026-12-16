#!/usr/bin/env python3
"""Check a generation-B lobby against the art of a released client build: every tile, every jackpot-panel item and every banner of a
`configLobby` (and `bannerInfo`) names art the build really has, and every scene it opens is in the build (docs/cong/THIET-KE-SANH-DOI-B.md).

  python3 -B tools/lobby_art_check.py --client REPO --commit REV --build WEB_MOBILE --lobby FILE [--label NAME]

  REPO        the client's source repository (git), read at REV only: which assets the lobby prefab references
              (assets/_frompack/NewLobby.prefab: LobbyViewController's spritesLobby, spinesLobby and prefabsLobby, BannerController's
              alatsBanner, JackpotItem's spritesIcon), their names, atlas frames and spine animations.
  WEB_MOBILE  the released build of that commit (…/web-mobile): each of those assets is looked up there by its uuid (the bundle's
              config.json, its import pack and the asset's own section) and each name is found inside the asset's built data. The
              built lobby prefab must depend on every one of them.
  FILE        JSON holding `configLobby` (lobbyInfo, sortLobby, configJackpotsNode) and optionally `bannerInfo` — a whole profile, a
              capture whose JSON starts at its first "{", or the configLobby object itself.

What the client draws with each field, both clients (T589/LobbyViewController.ts initGameIcons, setupJackpotForIcon, addBadgeTag;
T588/JackpotItem.ts setIcon; T588/BannerController.ts initBannerItem):
  - nodeType: a prefab of prefabsLobby, by name; NodeSpine/NodeSpineMini: icon is a spine of spinesLobby, by name, anim one of its
    animations; NodeSpriteLarge/NodeSpriteMini: icon is a frame of spritesLobby. Without that art Hitclub leaves the tile empty; a
    build whose lobby has addIconDefault and whose atlas has the frame "iconDefault" (Go88) draws its default tile with the tile's name
    instead: DEFAULT, not counted when nothing else is missing. A sprite tile with a remote icon (urlIconRemote, on the page's own
    origin) is drawn from it whatever the atlas has (applyRemoteTileIcons puts it in the tile's sprite, restoreTileIcon gives it the
    cell's size): without the frame, REMOTE, not counted.
  - a sprite tile's frame must be art for its cell: the frame's size (sourceSize in the atlas's plist) is held to the size of the node
    that draws it in the nodeType's prefab (its cc.Sprite's node; the sprite's sizeMode is left at TRIMMED, the frame's size). More than
    FIT_TOLERANCE off in its width or its height is MISFIT, a failure: a large card in a mini cell spills over its neighbours (the real
    kts_9710 on our 3.26 releases). The tolerance: the frames the lobbies draw today are at most 7.9% off their cell (Go88's
    icon_tp_rongho_big, 314 wide in a 291 cell), a frame of the other kind at least 22.8% off in width (a mini, 213, in Hitclub's large
    cell, 276) and about 50% in height; 15% is twice the first and well short of the second. A tile with a remote icon is not held to it
    (the cell's size).
  - sceneName: a scene of the build (the bundle's config.json "scenes"); outside main and resources, in SCENE_BUNDLE of the built
    main script (_bundle/GameBundleConfig.ts).
  - badges (new, hot, cayHu, live, comingSoon) and jackPotType: prefabs of prefabsLobby.
  - urlIconRemote, a banner's urlBannerRemote, a jackpot item's "/…" gameIcon: loaded from the page's own origin when the path has no
    scheme (no profile of ours sets homeUrl) — a path on another origin is MISSING (the page's CSP allows img-src 'self' alone); the
    image itself is the api's tests' (they serve each).
  - a tile drawn nowhere — in no tab once the profile's gameremove is taken out (initTabConfigs) — is HIDDEN: listed with what it would
    miss, not counted.
  - jackpot items: gameIcon a frame of JackpotItem's spritesIcon. With a sceneName, a touch in the lobby opens the tile of its gameId
    (JackpotItem.onClickItem -> LobbyGameLaunchHandler.onClickIConGame): no such tile is MISSING; its own sceneName is opened only from
    a game's scene, so one the build lacks is a NOTE. A line of a game in gameremove is SKIPPED (JackpotContent.loadData).
  - banners: namebanner the frame "banner_<namebanner>" of alatsBanner (shown until urlBannerRemote loads; none: empty until then);
    shown on the web when action.web.enable is true; a touch runs action.web.gameid, a case of the client's BannerActionHandler
    or else a tile of the lobby (openGame) — neither is MISSING; "url" opens another site, a NOTE.

Prints one line per item: OK, MISSING and what is missing, MISFIT and what does not fit, or DEFAULT / REMOTE / HIDDEN / SKIPPED / NOTE.
Exit status 0 = no item MISSING or MISFIT, 1 = some item MISSING or MISFIT, 2 = usage or a build that does not hold the lobby's own
assets. Python 3 standard library and git only.
"""
import argparse
import glob
import json
import os
import plistlib
import re
import subprocess
import sys

BASE64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
LOBBY_PREFAB = "assets/_frompack/NewLobby.prefab"
SPRITE_NODES = ("NodeSpriteLarge", "NodeSpriteMini")
FIT_TOLERANCE = 0.15
SPINE_NODES = ("NodeSpine", "NodeSpineMini")
JACKPOT_PREFABS = {"Mini": "NewMiniGameJackPot", "SingleLarge": "JackPotSingleLarge", "SingleMini": "JackPotSingleMini"}
BADGES = {"new": "NewGame", "hot": "Hot", "cayHu": "CayHu", "live": "Live"}
TABS = ("allGame", "gameHot", "gameBai", "slots", "live", "khac")
BANNER_ACTIONS = "BannerActionHandler.ts"


class Broken(Exception):
    """The build or the source does not hold what the lobby itself needs: no verdict on any item."""


def compress_uuid(uuid):
    """Cocos Creator 2.4's short uuid, as a build's config.json lists it: 2 hex digits, then base64 of the other 30."""
    hexes = uuid.replace("-", "")
    out = hexes[:2]
    for i in range(2, 32, 3):
        a, b, c = (int(hexes[i + k], 16) for k in range(3))
        out += BASE64[(a << 2) | (b >> 2)] + BASE64[((b & 3) << 4) | c]
    return out


def expand_uuid(short):
    if len(short) != 22:
        return short
    hexes = short[:2]
    for i in range(2, 22, 2):
        x, y = BASE64.index(short[i]), BASE64.index(short[i + 1])
        hexes += "%x%x%x" % (x >> 2, ((x & 3) << 2) | (y >> 4), y & 15)
    return "-".join((hexes[:8], hexes[8:12], hexes[12:16], hexes[16:20], hexes[20:]))


class Source:
    """The client's sources at one commit, read with git only."""

    def __init__(self, repo, commit):
        self.repo, self.commit = repo, commit
        self.paths = {}
        listing = self.git("grep", "-n", '"uuid"', commit, "--", "*.meta")
        for line in listing.splitlines():
            match = re.match(r'^[^:]+:(.+?)\.meta:3:\s*"uuid": "([0-9a-f-]{36})"', line)
            if match:
                self.paths[match.group(2)] = match.group(1)

    def git(self, *args):
        return subprocess.run(["git", "-C", self.repo, *args], check=True, capture_output=True).stdout.decode("utf-8")

    def show(self, path):
        return subprocess.run(["git", "-C", self.repo, "show", f"{self.commit}:{path}"], check=True, capture_output=True).stdout

    def path(self, uuid):
        if uuid not in self.paths:
            raise Broken(f"no asset of {self.commit} has the uuid {uuid}")
        return self.paths[uuid]

    def name(self, uuid):
        return os.path.splitext(os.path.basename(self.path(uuid)))[0]

    def frames(self, uuid):
        return set(plistlib.loads(self.show(self.path(uuid)))["frames"].keys())

    def frame_sizes(self, uuid):
        """Each frame's untrimmed size, (width, height): sourceSize (plist format 2) or spriteSourceSize (format 3)."""
        sizes = {}
        for name, entry in plistlib.loads(self.show(self.path(uuid)))["frames"].items():
            numbers = re.findall(r"-?\d+", str(entry.get("sourceSize") or entry.get("spriteSourceSize") or ""))
            if len(numbers) != 2:
                raise Broken(f"the frame {name} of {self.path(uuid)} has no source size")
            sizes[name] = (int(numbers[0]), int(numbers[1]))
        return sizes

    def animations(self, uuid):
        return set(json.loads(self.show(self.path(uuid)).decode("utf-8"))["animations"].keys())


class Build:
    """A released web-mobile build: each bundle's config.json, its import packs and the built main script."""

    def __init__(self, root):
        self.root = root
        self.bundles = {}
        for config_path in glob.glob(os.path.join(root, "assets", "*", "config.*.json")):
            with open(config_path, encoding="utf-8") as file:
                config = json.load(file)
            versions = config["versions"]["import"]
            self.bundles[os.path.basename(os.path.dirname(config_path))] = {
                "config": config,
                "index": {short: i for i, short in enumerate(config["uuids"])},
                "versions": dict(zip(versions[0::2], versions[1::2])),
            }
        if "main" not in self.bundles:
            raise Broken(f"{root} has no main bundle")
        self.scenes = {}
        for bundle, entry in self.bundles.items():
            for scene in entry["config"].get("scenes", {}):
                self.scenes.setdefault(os.path.splitext(os.path.basename(scene))[0], []).append(bundle)
        scripts = glob.glob(os.path.join(root, "assets", "main", "index.*.js"))
        if len(scripts) != 1:
            raise Broken(f"{root} has {len(scripts)} main scripts")
        with open(scripts[0], encoding="utf-8") as file:
            self.main_script = file.read()
        self.packs = {}

    def section(self, uuid):
        """The asset's own built data, wherever it is: (bundle, file, data, shared uuids)."""
        short = compress_uuid(uuid)
        for bundle, entry in sorted(self.bundles.items(), key=lambda item: item[0] != "main"):
            index = entry["index"].get(short)
            if index is None:
                continue
            for pack, members in entry["config"].get("packs", {}).items():
                if index in members:
                    data = self.pack(bundle, pack)
                    return bundle, self.relative(bundle, pack), data[5][members.index(index)], data[1]
            if index in entry["versions"]:
                path = os.path.join(self.root, "assets", bundle, "import", uuid[:2], f"{uuid}.{entry['versions'][index]}.json")
                with open(path, encoding="utf-8") as file:
                    data = json.load(file)
                return bundle, os.path.relpath(path, self.root).replace(os.sep, "/"), data, data[1]
        return None

    def pack(self, bundle, pack):
        key = (bundle, pack)
        if key not in self.packs:
            with open(os.path.join(self.root, self.relative(bundle, pack)), encoding="utf-8") as file:
                self.packs[key] = json.load(file)
        return self.packs[key]

    def relative(self, bundle, pack):
        return f"assets/{bundle}/import/{pack[:2]}/{pack}.{self.bundles[bundle]['versions'][pack]}.json"

    def scene_bundle(self, scene):
        """Where the client finds the scene: (bundle, how), or None."""
        bundles = self.scenes.get(scene, [])
        if not bundles:
            return None
        if any(bundle in ("main", "resources") for bundle in bundles):
            return bundles[0], "director"
        mapped = re.search(r'["\s,{]"?' + re.escape(scene) + r'"?:"([a-z0-9_]+)"', self.main_script)
        if mapped and mapped.group(1) in bundles:
            return mapped.group(1), "SCENE_BUNDLE"
        return None


def strings_of(node, out):
    if isinstance(node, str):
        out.add(node)
    elif isinstance(node, list):
        for item in node:
            strings_of(item, out)
    elif isinstance(node, dict):
        for key, value in node.items():
            out.add(key)
            strings_of(value, out)
    return out


def animations_of(node):
    """The animation names of a built spine's skeleton JSON, wherever the section holds it."""
    if isinstance(node, dict):
        if isinstance(node.get("animations"), dict) and "bones" in node:
            return set(node["animations"].keys())
        children = node.values()
    elif isinstance(node, list):
        children = node
    else:
        return None
    for child in children:
        found = animations_of(child)
        if found is not None:
            return found
    return None


def frames_of(node):
    """The frame names of a built sprite atlas: its _spriteFrames, a list [{simple keys}, name, type, ref, name, type, ref, …]."""
    best = set()
    if isinstance(node, list):
        if node and isinstance(node[0], dict) and (len(node) - 1) % 3 == 0 and all(isinstance(node[i], str) for i in range(1, len(node), 3)):
            best = set(node[0].keys()) | {node[i] for i in range(1, len(node), 3)}
        for item in node:
            found = frames_of(item)
            if len(found) > len(best):
                best = found
    elif isinstance(node, dict):
        for item in node.values():
            found = frames_of(item)
            if len(found) > len(best):
                best = found
    return best


class Lobby:
    """What the built lobby prefab references, each asset found in the build."""

    def __init__(self, source, build):
        prefab = json.loads(source.show(LOBBY_PREFAB).decode("utf-8"))
        lobby = one(prefab, "spinesLobby")
        self.prefabs = self.load(source, build, [ref["__uuid__"] for ref in lobby["prefabsLobby"]], "prefab")
        self.spines = self.load(source, build, [ref["__uuid__"] for ref in lobby["spinesLobby"]], "spine")
        self.sprites = self.load(source, build, [lobby["spritesLobby"]["__uuid__"]], "atlas")
        for atlas in self.sprites.values():
            atlas["sizes"] = source.frame_sizes(atlas["uuid"])
        self.cells = {}
        for name, asset in self.prefabs.items():
            if prefab_name(name) in SPRITE_NODES:
                tile_prefab = json.loads(source.show(asset["path"]).decode("utf-8"))
                self.cells[prefab_name(name)] = (sprite_cell(tile_prefab, asset["path"]), asset["path"])
        self.banners = self.load(source, build, [one(prefab, "alatsBanner")["alatsBanner"]["__uuid__"]], "atlas")
        self.jackpots = self.load(source, build, [one(prefab, "spritesIcon")["spritesIcon"]["__uuid__"]], "atlas")
        lobby_uuid = next((u for u, p in source.paths.items() if p == LOBBY_PREFAB), None)
        if lobby_uuid is None:
            raise Broken(f"{LOBBY_PREFAB} has no .meta at {source.commit}")
        found = build.section(lobby_uuid)
        if found is None:
            raise Broken(f"the build has no lobby prefab {lobby_uuid}")
        bundle, where, section, shared = found
        depends = {expand_uuid(shared[i]) for i in section[-1] if isinstance(i, int) and 0 <= i < len(shared)}
        every = [*self.prefabs.values(), *self.spines.values(), *self.sprites.values(), *self.banners.values(), *self.jackpots.values()]
        unlinked = [asset["path"] for asset in every if asset["uuid"] not in depends]
        if unlinked:
            raise Broken(f"the built lobby prefab ({where}) does not depend on {unlinked}")
        self.where = f"{bundle}:{where} ({len(depends)} dependencies)"

    @staticmethod
    def load(source, build, uuids, kind):
        assets = {}
        for uuid in uuids:
            name = source.name(uuid)
            found = build.section(uuid)
            if found is None:
                raise Broken(f"the build has no {kind} {name} ({uuid})")
            bundle, where, section, _ = found
            asset = {"uuid": uuid, "path": source.path(uuid), "where": f"{bundle}:{where}"}
            if kind == "spine":
                built = animations_of(section)
                if built is None or name not in strings_of(section, set()):
                    raise Broken(f"the built spine {name} ({where}) holds no skeleton of that name")
                asset["animations"] = built & source.animations(uuid)
            elif kind == "atlas":
                asset["frames"] = frames_of(section) & source.frames(uuid)
                if not asset["frames"]:
                    raise Broken(f"the built atlas {name} ({where}) holds none of its frames")
            elif name not in strings_of(section, set()):
                raise Broken(f"the built prefab {name} ({where}) is not that prefab")
            assets[name] = asset
        return assets


def one(prefab, key):
    found = [item for item in prefab if isinstance(item, dict) and key in item]
    if len(found) != 1:
        raise Broken(f"{LOBBY_PREFAB} has {len(found)} components with {key}")
    return found[0]


def sprite_cell(prefab, path):
    """The size a sprite tile's prefab draws its icon at: the content size of the node of its one cc.Sprite, times that node's scale."""
    sprites = [item for item in prefab if isinstance(item, dict) and item.get("__type__") == "cc.Sprite"]
    if len(sprites) != 1:
        raise Broken(f"{path} has {len(sprites)} cc.Sprite components, not one")
    node = prefab[sprites[0]["node"]["__id__"]]
    size = node.get("_contentSize") or {}
    trs = (node.get("_trs") or {}).get("array") or [0] * 7 + [1, 1, 1]
    if not size.get("width") or not size.get("height"):
        raise Broken(f"{path}: the node of its cc.Sprite has no content size")
    return round(size["width"] * trs[7]), round(size["height"] * trs[8])


def fits(size, cell):
    """Whether a frame of that size is art for that cell: neither its width nor its height more than FIT_TOLERANCE off the cell's."""
    return all(abs(have - want) <= FIT_TOLERANCE * want for have, want in zip(size, cell))


def prefab_name(name):
    """The lobby's map key of a prefab: its name, a decompile's "_<uuid8>" suffix stripped (LobbyViewController.initMaps)."""
    return re.sub(r"_[0-9a-f]{8}$", "", name)


def check_tile(tile, lobby, build):
    """(missing, found, art, misfit, remote): art is what of missing the client's default tile would stand for, or its remote icon when
    remote (a path on the page's own origin) — a sprite tile's sprite is the remote icon's then."""
    missing, found, art, misfit = [], [], [], []
    remote = tile.get("urlIconRemote")
    prefabs = {prefab_name(name): asset for name, asset in lobby.prefabs.items()}
    node_type = tile.get("nodeType")
    if node_type not in prefabs:
        missing.append(f"prefab {node_type}")
    icon, anim = tile.get("icon", ""), tile.get("anim", "")
    if node_type in SPINE_NODES:
        spine = lobby.spines.get(icon)
        if spine is None:
            art.append(f"spine '{icon}'")
        elif anim not in spine["animations"]:
            art.append(f"animation '{anim}' of spine '{icon}'")
        else:
            found.append(f"spine '{icon}'/'{anim}' {spine['where']}")
    elif node_type in SPRITE_NODES:
        atlas = next(iter(lobby.sprites.values()))
        if icon not in atlas["frames"]:
            art.append(f"frame '{icon}' of {os.path.basename(atlas['path'])}")
        else:
            size = atlas["sizes"][icon]
            found.append(f"frame '{icon}' {size[0]}x{size[1]} {atlas['where']}")
            cell = lobby.cells.get(node_type)
            if cell and not (remote and same_origin(remote)) and not fits(size, cell[0]):
                misfit.append(f"frame '{icon}' {size[0]}x{size[1]} in a {node_type} cell ({cell[0][0]}x{cell[0][1]})")
    missing.extend(art)
    scene = tile.get("sceneName", "")
    if scene:
        where = build.scene_bundle(scene)
        if where is None:
            missing.append(f"scene {scene}")
        else:
            found.append(f"scene {scene} {where[0]} ({where[1]})")
    for field, prefab in BADGES.items():
        if tile.get(field) in (True, 1) and prefab not in prefabs:
            missing.append(f"badge prefab {prefab}")
    if tile.get("comingSoon") and "ComingSoonLarge" not in prefabs:
        missing.append("prefab ComingSoonLarge")
    jackpot = tile.get("jackPotType", "")
    if jackpot and JACKPOT_PREFABS.get(jackpot) not in prefabs:
        missing.append(f"jackpot prefab for '{jackpot}'")
    if remote and same_origin(remote):
        found.append(f"remote icon {remote} (served by the api)")
    elif remote:
        missing.append(f"remote icon {remote} on another origin")
    return missing, found, art, misfit, bool(remote and same_origin(remote) and node_type in SPRITE_NODES)


def same_origin(url):
    """Whether the client loads it from the page's own origin: a path, no scheme, no host (homeUrl is empty on our profiles)."""
    return isinstance(url, str) and url.startswith("/") and not url.startswith("//")


def check_jackpot_item(item, lobby, build, tiles):
    missing, found, notes = [], [], []
    icon = item.get("gameIcon", "")
    atlas = next(iter(lobby.jackpots.values()))
    if isinstance(icon, str) and same_origin(icon):
        found.append(f"remote icon {icon} (served by the api)")
    elif isinstance(icon, str) and re.match(r"^https?://", icon):
        missing.append(f"remote icon {icon} on another origin")
    elif icon not in atlas["frames"]:
        missing.append(f"frame '{icon}' of {os.path.basename(atlas['path'])}")
    else:
        found.append(f"frame '{icon}' {atlas['where']}")
    scene = item.get("sceneName", "")
    if scene:
        if item.get("gameId") not in tiles:
            missing.append(f"tile {item.get('gameId')} (the lobby opens a line by its tile)")
        else:
            found.append(f"tile {item.get('gameId')}")
        where = build.scene_bundle(scene)
        if where is None:
            notes.append(f"scene {scene} not in the build (opened only from a game's scene)")
        else:
            found.append(f"scene {scene} {where[0]} ({where[1]})")
    return missing, found, notes


def banner_actions(source):
    """The cases of the client's BannerActionHandler.handleBannerAction: what a banner's gameid may name besides a tile."""
    paths = [path for path in source.git("ls-tree", "-r", "--name-only", source.commit).splitlines() if path.endswith("/" + BANNER_ACTIONS)]
    if len(paths) != 1:
        raise Broken(f"{source.commit} has {len(paths)} {BANNER_ACTIONS}")
    cases = set(re.findall(r'case "([^"]+)":', source.show(paths[0]).decode("utf-8")))
    if "none" not in cases:
        raise Broken(f"{paths[0]} has no case \"none\": not the handler this reads")
    return cases


def read_lobby(path):
    with open(path, encoding="utf-8") as file:
        text = file.read()
    data = json.loads(text[text.index("{"):])
    lobby = data.get("configLobby", data)
    removed = [game for game in str(data.get("gameremove", "")).split(",") if game]
    return lobby, data.get("bannerInfo"), removed


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--client", required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--build", required=True)
    parser.add_argument("--lobby", required=True)
    parser.add_argument("--label", default="")
    args = parser.parse_args(argv)
    sys.stdout.reconfigure(encoding="utf-8")
    try:
        source, build = Source(args.client, args.commit), Build(args.build)
        lobby = Lobby(source, build)
        actions = banner_actions(source)
    except (Broken, subprocess.CalledProcessError, OSError, KeyError, ValueError) as error:
        print(f"BROKEN {error}")
        return 2
    config, banners, removed = read_lobby(args.lobby)
    if not config.get("lobbyInfo") or not config.get("sortLobby"):
        print(f"BROKEN {args.lobby} has no lobbyInfo or no sortLobby: nothing to check")
        return 2
    print(f"# {args.label} client {args.commit}, build {args.build}")
    print(f"# lobby prefab {lobby.where}")
    for kind, assets in (("prefabs", lobby.prefabs), ("spines", lobby.spines), ("atlas", lobby.sprites),
                         ("banner atlas", lobby.banners), ("jackpot atlas", lobby.jackpots)):
        for name, asset in assets.items():
            extra = (f", {len(asset['animations'])} animations" if "animations" in asset
                     else f", {len(asset['frames'])} frames" if "frames" in asset else "")
            print(f"#   {kind}: {name} = {asset['path']} -> {asset['where']}{extra}")
    failures, counts = 0, {"OK": 0, "DEFAULT": 0, "REMOTE": 0, "HIDDEN": 0, "SKIPPED": 0, "NOTE": 0, "MISFIT": 0}
    atlas = next(iter(lobby.sprites.values()))
    default_tile = "addIconDefault" in build.main_script and "iconDefault" in atlas["frames"]
    print(f"# default tile with the name: {'yes (addIconDefault in the main script, frame iconDefault)' if default_tile else 'no'}")
    for node_type, (cell, path) in sorted(lobby.cells.items()):
        print(f"# cell {node_type}: {cell[0]}x{cell[1]} ({path}); a frame more than {FIT_TOLERANCE:.0%} off it is MISFIT")
    print(f"# gameremove: {','.join(removed) or '-'}")
    sorted_ids = {tab: [i for i in config.get("sortLobby", {}).get(tab, []) if i not in removed] for tab in TABS}
    tiles = {tile["id"] for tile in config.get("lobbyInfo", [])}
    print(f"## lobbyInfo: {len(config.get('lobbyInfo', []))} tiles")
    for tile in config.get("lobbyInfo", []):
        missing, found, art, misfit, remote = check_tile(tile, lobby, build)
        tabs = ",".join(tab for tab in TABS if tile["id"] in sorted_ids[tab])
        if not tabs:
            verdict = "HIDDEN" + (" (would miss " + "; ".join(missing + misfit) + ")" if missing or misfit else "")
            counts["HIDDEN"] += 1
        elif missing and remote and len(missing) == len(art):
            verdict = "REMOTE (no " + "; ".join(art) + ": drawn from its remote icon)"
            counts["REMOTE"] += 1
        elif missing and default_tile and len(missing) == len(art):
            verdict = f"DEFAULT '{tile.get('name', '')}' (no " + "; ".join(art) + ")"
            counts["DEFAULT"] += 1
        elif missing:
            verdict = "MISSING " + "; ".join(missing) + ("; MISFIT " + "; ".join(misfit) if misfit else "")
            failures += 1
        elif misfit:
            verdict = "MISFIT " + "; ".join(misfit)
            counts["MISFIT"] += 1
            failures += 1
        else:
            verdict = "OK"
            counts["OK"] += 1
        print(f"{tile['id']}\t{tile.get('nodeType')}\t{tile.get('icon', '')}|{tile.get('anim', '')}\ttabs={tabs or '-'}\t{verdict}\t{'; '.join(found)}")
    for tab in TABS:
        unknown = [i for i in sorted_ids[tab] if i != "line" and i not in tiles]
        if unknown:
            print(f"NOTE\ttab {tab} names {unknown}, no tile: the client drops them (cleanInvalidEntries)")
            counts["NOTE"] += 1
    jackpots = config.get("configJackpotsNode")
    if jackpots:
        print(f"## configJackpotsNode: levels {jackpots.get('mucCuoc')}")
        for level, items in zip(jackpots.get("mucCuoc", []), jackpots.get("mucCuocJackpots", [])):
            for index, item in enumerate(items):
                missing, found, notes = check_jackpot_item(item, lobby, build, tiles)
                if index > 0 and item.get("gameId") in removed:
                    verdict = "SKIPPED (gameremove)"
                    counts["SKIPPED"] += 1
                elif missing:
                    verdict = "MISSING " + "; ".join(missing)
                    failures += 1
                else:
                    verdict = "OK"
                    counts["OK"] += 1
                if notes and not verdict.startswith("SKIPPED"):
                    verdict += "; NOTE " + "; ".join(notes)
                    counts["NOTE"] += 1
                print(f"{level}\t{item.get('gameId')}\t{item.get('gameIcon')}\t{verdict}\t{'; '.join(found)}")
    if banners:
        banner_atlas = next(iter(lobby.banners.values()))
        print(f"## bannerInfo: {len(banners.get('configBanner', []))} banners")
        for banner in banners.get("configBanner", []):
            frame = "banner_" + banner.get("namebanner", "")
            local = (f"frame '{frame}' {banner_atlas['where']}" if frame in banner_atlas["frames"]
                     else f"no frame '{frame}': empty until the remote image loads")
            web = (banner.get("action") or {}).get("web") or {}
            gameid = web.get("gameid") or banner.get("gameid", "")
            remote = banner.get("urlBannerRemote", "")
            missing, notes = [], []
            if remote and not same_origin(remote):
                missing.append(f"remote {remote} on another origin")
            if web.get("enable") is not True:
                shown = "not shown on the web"
            elif gameid == "url":
                shown = "shown"
                notes.append(f"opens another site {web.get('url', banner.get('url', ''))}")
            elif gameid in actions:
                shown = f"shown, touch: case \"{gameid}\""
            elif gameid in tiles:
                shown = f"shown, touch: opens tile {gameid}"
            else:
                shown = "shown"
                missing.append(f"touch opens {gameid}: no case of {BANNER_ACTIONS}, no tile")
            if missing:
                verdict = "MISSING " + "; ".join(missing)
                failures += 1
            else:
                verdict = "OK"
                counts["OK"] += 1
            if notes:
                verdict += "; NOTE " + "; ".join(notes)
                counts["NOTE"] += 1
            print(f"{banner.get('namebanner')}\t{shown}\t{verdict}\t{local}\tremote {remote}")
    print(f"# {failures - counts['MISFIT']} items MISSING, {counts['MISFIT']} MISFIT; {counts['OK']} OK, {counts['DEFAULT']} DEFAULT, "
          f"{counts['REMOTE']} REMOTE, {counts['HIDDEN']} HIDDEN, {counts['SKIPPED']} SKIPPED, {counts['NOTE']} NOTE")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
