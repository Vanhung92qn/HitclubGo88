#!/usr/bin/env python3
"""Client release tool: turn a Cocos web-mobile build into a release of the single-origin site and publish it to the
content-addressed store on the VPS. Python 3 standard library only.

Workstation (Git Bash; normally through tools/vps.sh client / client-stage / client-rollback):
  python tools/client_release.py publish  [--build DIR] [--build-info FILE] [--dry-run] [--host H] [--store DIR]
  python tools/client_release.py stage    [--build DIR] [--build-info FILE] [--host H] [--store DIR]
  python tools/client_release.py rollback [--host H] [--store DIR]
  python tools/client_release.py status   [--host H] [--store DIR]

A release is every file of the build plus three files the SERVER layout owns (generated here, never in the client):
  cau-hinh/swebv363.json                    web config: deploy/client/swebv363.template.json + available-games.json
  rs/bundles/bundle_config.json             bundle versions, from the build's src/settings.<hash>.json
  rs/static/sun_default_banner/banner0.png  placeholder of the default lobby banner (the build has none)
  rs/static/avatar/avatar_01..20.png        the base bundle's 20 avatars at a stable path (cmd 100 `a` names one)
The manifest lists every file as [path, sha256, size] and carries build-info.json verbatim; the release id is the
first 16 hex digits of the sha256 of the manifest.

Store on the VPS (created once by deploy/scripts/client-store-init.sh, owned by deploy, mounted read-only in Caddy):
  objects/<sha256>          one read-only file per distinct content
  releases/<id>/            the site tree: hard links into objects/   (Caddy serves current/)
  manifests/<id>.json       manifest of every kept release
  current -> releases/<id>  relative symlink, switched atomically (rename over the old link)
  history.log               "publish <id>" / "rollback <id>" / "stage <id>" events; replaying the first two gives the
                            activation stack
  incoming/<token>/         uploads in progress
publish = list the objects the store has; send only the missing ones (one tar stream over ssh); then, under a lock:
verify every uploaded object against its name, build the release from hard links, verify it, switch `current`, keep
the release dirs of the 5 latest publications and of the 5 newest rollback targets, delete objects no release links
to. rollback = pop the activation stack (back to what was live before the current activation). stage = publish without
the switch: the release is built and kept (the 5 newest staged), `current` untouched, so the staging stack can serve it
(deploy/scripts/stage.sh --client <id>) before anyone else sees it; publishing it later sends nothing new.
publish and rollback switch `current` only to a release that passed staging WITH the commit production runs (as
tools/vps.sh records it after each deploy or rollback that went through; the record deploy/scripts/stage.sh writes per pair,
or production's own copy of it in ~/deploy-state/records/), under production's lock — the one deploys take:
production changes one half at a time, each to a pair staged together (deploy/scripts/stage-gate.sh, the same check in
bash; review P4.6 round 1).
The server half runs ON the VPS: this very file is piped to `python3 -` over ssh.

A portal's client (docs/cong/KE-HOACH-HITCLUB-GO88.md §4; normally through tools/vps.sh portal <portal> client …):
  python tools/client_release.py publish  --portal P --build DIR --build-info FILE --sha256-table FILE [--dry-run] [--host H]
  python tools/client_release.py rollback --portal P [--host H]
  python tools/client_release.py status   --portal P [--host H]
The portal's own store, /home/deploy/portals/<portal>/client (deploy/scripts/portal.sh init makes it; its door serves current/),
with the same layout and the same publish / rollback as above, and a release that is the build file for file: a Cocos Creator 2.x
web-mobile build with md5Cache, exactly as the sha256 table the client lane made of it lists it, and nothing generated. build-info.json
and the table lie beside the build, not in it: build-info names the portal, the client commit (dirty false) and the table's sha256.
No staging gate and no production lock: a portal has no staging stack and is the owner's sandbox, tested on its site (owner, 12/12),
as deploy/scripts/portal.sh deploys its stack. The server half binds the two: a portal's release goes to its own store only, and a
store under ~/portals takes no release without --portal — so Sunwin's gate is never skipped by naming its store as a portal's.
Every release, Sunwin's or a portal's, is refused when a script of the build carries the marker of the code a tampered editor
injected on the build machine (RB_INIT; docs/cong/KE-HOACH-HITCLUB-GO88.md §4, "Khối mã lạ").
"""
import argparse
import hashlib
import io
import json
import os
import pathlib
import re
import secrets
import shlex
import shutil
import stat
import struct
import subprocess
import sys
import tarfile
import time
import zlib

DEFAULT_BUILD = "C:/Sunwin/Client/build/web-mobile"
DEFAULT_HOST = "varder4-deploy"
DEFAULT_STORE = "/srv/client"
DEFAULT_KEEP = 5
# Production's side of the gate (ProductionGate): the deploy checkout, the staging records, the lock deploys take, and the
# commit the last deploy or rollback that went through recorded.
DEFAULT_PRODUCTION_CHECKOUT = "/opt/platform"
DEFAULT_STAGE_RESULTS = "~/stage-results"
DEFAULT_PRODUCTION_LOCK = "~/deploy-state/production.lock"
DEFAULT_PRODUCTION_RECORD = "~/deploy-state/production.commit"

# Paths the server layout owns. endpoints.json (client build) must point web_config_1 at WEB_CONFIG_PATH.
WEB_CONFIG_PATH = "cau-hinh/swebv363.json"
BUNDLE_CONFIG_PATH = "rs/bundles/bundle_config.json"
DEFAULT_BANNER_PATH = "rs/static/sun_default_banner/banner0.png"
AVATAR_PATH = "rs/static/avatar/avatar_%02d.png"
AVATAR_COUNT = 20
AVATAR_SOURCE_RE = re.compile(r"^data/sprites/avatar/avatar_(\d\d)$")
UUID_BASE64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
SERVER_OWNED_PREFIXES = ("rs/", "cau-hinh/")

# Bundles the engine loads from assets/ itself (settings preloadBundles / builtin), never through rs_domain
# (Client/_TAI_LIEU/mock/doc_lap.py:52 BO_QUA).
NOT_VIA_RS_DOMAIN = ("internal", "main")

# Must equal, character for character, the regexes of deploy/caddy/Caddyfile (test_client_release.py checks it):
# the bundle rewrite, and the paths Caddy caches as immutable.
CADDY_BUNDLE_FILE_RE = r"^/rs/bundles/([A-Za-z0-9_-]+)-[0-9a-f]{32}/(.+)$"
CADDY_HASHED_RE = (r"^/(assets|cocos-js|src)/|^/index\.[0-9a-f]{5}\.js$"
                   r"|^/rs/bundles/[A-Za-z0-9_-]+-[0-9a-f]{32}/")
BUNDLE_NAME_RE = re.compile(r"^[A-Za-z0-9_-]+$")
HASHED_FILE_NAME_RE = re.compile(r"[.-][0-9a-f]{5,8}\.[A-Za-z0-9]+$")   # config.7921c.json, bullet.cocos-5b42d6f1.js
HASHED_DIR_NAME_RE = re.compile(r"\.[0-9a-f]{5}$")                      # <uuid>.f2379/fontNotification.ttf
# Engine rule for a bundle URL (cc.assetManager downloadBundle): "scheme://" or "./" "../" relative.
ENGINE_URL_RE = re.compile(r"^(?:\w+:\/\/|\.+\/)")

SHA256_RE = re.compile(r"^[0-9a-f]{64}$")
RELEASE_ID_RE = re.compile(r"^[0-9a-f]{16}$")
COMMIT_RE = re.compile(r"^[0-9a-f]{40}$")
TOKEN_RE = re.compile(r"^[0-9a-f]{16}-[0-9a-f]{8}$")
STORE_RE = re.compile(r"^/[A-Za-z0-9._/-]+$")
MANIFEST_FORMAT = 1

# A portal (deploy/scripts/portal.sh, which refuses the same names): its name, its store, the page its init leaves as `current`.
PORTAL_RE = re.compile(r"[a-z][a-z0-9]{1,31}")                         # fullmatch: a portal's directory, Compose project, door alias
NOT_PORTALS = ("sunwin", "platform")
PORTAL_STORE = "/home/deploy/portals/%s/client"
PORTAL_PLACEHOLDER = "releases/placeholder"
# Each of a Cocos Creator 2.x web-mobile build's shell files, once, under its md5Cache name (Go88's b24d: main.78299.js…).
PORTAL_SHELL_FILES = (
    ("index.html", re.compile(r"index\.html")),
    ("main.<md5>.js", re.compile(r"main\.[0-9a-f]{5}\.js")),
    ("src/settings.<md5>.js", re.compile(r"src/settings\.[0-9a-f]{5}\.js")),
    ("cocos2d-js-min.<md5>.js", re.compile(r"cocos2d-js-min\.[0-9a-f]{5}\.js")),
    ("assets/main/config.<md5>.json", re.compile(r"assets/main/config\.[0-9a-f]{5}\.json")),
    ("assets/internal/config.<md5>.json", re.compile(r"assets/internal/config\.[0-9a-f]{5}\.json")),
)
# A part of an asset ("<uuid>@6c48a") as Cocos 2.4's md5Cache misnames it: the engine asks for another file, gets 404, and the scene that
# needs it does not open. tools/client_subasset_names.py gives it the right name before the sha256 table is made.
MISNAMED_PART_RE = re.compile(r"(?P<uuid>[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})\.[0-9a-f]{5}(?P<part>@[0-9a-z]+)\.json")
# `sha256sum -b` run from the build directory over `find . -type f`: "<sha256> *./<path>".
SHA256_TABLE_LINE_RE = re.compile(r"([0-9a-f]{64}) [ *]\./(.+)")
# The code a tampered Cocos editor added to every build on the build machine from 2026-12-12 (`/* RB_INIT_1 */` and an obfuscated
# line; its runtime-bridge extension): the markers the build checks count, in every script a page can run.
FOREIGN_MARKERS = (b"RB_INIT", b"rbInitialization", b"RB1003")
SCRIPT_SUFFIXES = (".js", ".mjs", ".html", ".htm")


class ReleaseError(Exception):
    """A refusal with a message for the operator; never a partial publish."""


# ------------------------------------------------------------------------------------------------ generators (pure)

def read_json(data, what):
    try:
        return json.loads(data)
    except ValueError as error:
        raise ReleaseError("%s is not valid JSON: %s" % (what, error)) from None


def dump_json(value):
    """Compact UTF-8 JSON, keys in the order given (the client stores the text whole)."""
    return json.dumps(value, ensure_ascii=False, separators=(",", ":")).encode("utf-8")


def load_settings(build_dir):
    """The build's src/settings.<hash>.json — exactly one, or the bundle versions are ambiguous."""
    src = os.path.join(build_dir, "src")
    if not os.path.isdir(src):
        raise ReleaseError("not a Cocos web build: %s has no src/" % build_dir)
    names = sorted(n for n in os.listdir(src) if re.match(r"^settings(\.[0-9a-f]+)?\.json$", n))
    if len(names) != 1:
        raise ReleaseError("expected exactly one src/settings*.json in %s, found %r" % (build_dir, names))
    with open(os.path.join(src, names[0]), "rb") as handle:
        return read_json(handle.read(), "src/" + names[0])


def generate_bundle_config(build_dir):
    """rs/bundles/bundle_config.json. Shape read by the client: <name>.md5 (BundleManager.ts:1531, only the directory
    name in the URL, WebDownloadingView.ts:325-326), <name>.version (WebDownloadingView.ts:533-536 — an empty string
    never calls back; BundleManager.ts:33), optional versionNumber (BundleManager.ts:1441, absent = "1.0.0", omitted).
    deps is copied from the bundle's own config like the reference generator (doc_lap.py:67-82); the client never
    reads it. md5 = md5(name): stable, so a file keeps its URL — and its year-long cache — across releases unless its
    own content-hashed name changes."""
    versions = load_settings(build_dir).get("assets", {}).get("bundleVers")
    if not isinstance(versions, dict) or not versions:
        raise ReleaseError("settings assets.bundleVers is missing or empty")
    config = {}
    for name in sorted(versions):
        if name in NOT_VIA_RS_DOMAIN:
            continue
        if not BUNDLE_NAME_RE.match(name):
            raise ReleaseError("bundle name %r is outside [A-Za-z0-9_-]: the Caddy rewrite would not route it" % name)
        version = versions[name]
        if not isinstance(version, str) or not version:
            raise ReleaseError("bundle %s has no version (the loader never calls back on an empty one)" % name)
        bundle_config_path = os.path.join(build_dir, "assets", name, "config.%s.json" % version)
        if not os.path.isfile(bundle_config_path):
            raise ReleaseError("bundle %s: assets/%s/config.%s.json is missing from the build" % (name, name, version))
        entry = {"md5": hashlib.md5(name.encode("utf-8")).hexdigest(), "version": version}
        with open(bundle_config_path, "rb") as handle:
            deps = read_json(handle.read(), bundle_config_path).get("deps")
        if isinstance(deps, list):
            entry["deps"] = deps
        config[name] = entry
    if "base" not in config:
        raise ReleaseError("no 'base' bundle: WebDownloadingView.ts:325 loads it first, unconditionally")
    return dump_json(config)


def validate_available_games(games):
    """availableGames of the web config. BundleManager.ts:1145-1147 keeps the isEnable entries; GameListView.ts:123-125
    then needs one with position >= 3 (else :162 dereferences undefined) and :167 needs at least one node."""
    if not isinstance(games, list) or not games:
        raise ReleaseError("availableGames must be a non-empty array")
    fields = {"gameID": int, "prefabName": str, "position": int, "type": int, "isEnable": bool}
    for index, game in enumerate(games):
        if not isinstance(game, dict):
            raise ReleaseError("availableGames[%d] is not an object" % index)
        for field, kind in fields.items():
            value = game.get(field)
            if not isinstance(value, kind) or (kind is int and isinstance(value, bool)):
                raise ReleaseError("availableGames[%d].%s must be %s" % (index, field, kind.__name__))
    if not any(game["isEnable"] and game["position"] >= 3 for game in games):
        raise ReleaseError("availableGames needs an enabled entry with position >= 3 (GameListView.ts:123-125,162)")
    if "://" in json.dumps(games):
        raise ReleaseError("availableGames must not carry URLs (layout data only)")


def generate_web_config(template_bytes, available_games_bytes):
    """cau-hinh/swebv363.json (endpoints.json web_config_1; read by WebDownloadingView.ts:399-441, stored whole in
    localStorage S_GAME_CONFIG; brand/appName are overwritten by the client, :409-410; the template's "status": 0 is
    what sendGET checks, :369-370 — 500 would drop the config). Every URL is RELATIVE so one release serves any
    domain; only get-bid (the API) emits absolute URLs."""
    template = read_json(template_bytes, "the web config template")
    if not isinstance(template, dict):
        raise ReleaseError("the web config template must be a JSON object")
    if template.get("availableGames") != []:
        raise ReleaseError("the template's availableGames must be [] (filled from available-games.json)")
    if "://" in json.dumps(template):
        raise ReleaseError("the web config template must hold relative URLs only")
    rs_domain = template.get("rs_domain")
    # BundleManager.ts:1529-1532 appends "bundles/…" (needs the trailing '/'); the engine accepts the result as a URL
    # only if it starts with "scheme://" or "./" (ENGINE_URL_RE).
    if not isinstance(rs_domain, str) or not rs_domain.endswith("/") or not ENGINE_URL_RE.match(rs_domain):
        raise ReleaseError("rs_domain must end with '/' and start with './' (got %r)" % (rs_domain,))
    host_domain = template.get("host_domain")
    # GameConfigManager.ts:244-252 appends "distributor?…" / "acs?…" without a separator.
    if not isinstance(host_domain, str) or not host_domain.endswith("/"):
        raise ReleaseError("host_domain must end with '/' (got %r)" % (host_domain,))
    # GameConfigManager.ts:312-318 returns it; LoginPopup.ts:184-187 and LobbyViewController.ts:730-748 call string
    # methods on it.
    if not isinstance(template.get("lp_domain"), str):
        raise ReleaseError("lp_domain must be a string")
    # TrackingManager.ts:155: "" falls back to endpoints.json theo_doi, which must be "" as well (tracking off).
    if template.get("tracking_url") != "":
        raise ReleaseError("tracking_url must be \"\" (tracking is off)")
    login_config = template.get("loginConfig")
    # GameConfigManager.ts:855-858 reads loginConfig[brand], and the brand is forced to "sun.win"
    # (WebDownloadingView.ts:212,409). The values belong to P3.
    if not isinstance(login_config, dict) or not isinstance(login_config.get("sun.win"), dict):
        raise ReleaseError("loginConfig must keep the key \"sun.win\"")
    games_document = read_json(available_games_bytes, "available-games.json")
    games = games_document.get("availableGames") if isinstance(games_document, dict) else None
    validate_available_games(games)
    template["availableGames"] = games
    return dump_json(template)


def placeholder_png(width=64, height=32, rgb=(40, 40, 48)):
    """A plain-colour PNG for the default lobby banner (BannerView.ts:218-252: rs_domain + "static/sun_default_banner/"
    + banner0.png, index 0 of game.prefab:3543-3551 because the brand is forced to "sun.win"). Same picture as the
    reference mock (mock_p7.py _png_gia); deterministic bytes."""
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    row = b"\x00" + bytes(rgb) * width
    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(row * height, 9))
            + chunk(b"IEND", b""))


def decompress_uuid(value):
    """A uuid as a Cocos Creator 3.x bundle config stores it. Compressed form: 22 characters, the first 2 hex digits kept,
    then each pair of base64 characters is 12 bits (3 hex digits). The full 36-character form passes through."""
    if len(value) == 36:
        return value
    if len(value) != 22 or any(c not in "0123456789abcdef" for c in value[:2]):
        raise ReleaseError("not a Cocos uuid: %r" % value)
    digits = [value[:2]]
    for i in range(2, 22, 2):
        if value[i] not in UUID_BASE64 or value[i + 1] not in UUID_BASE64:
            raise ReleaseError("not a Cocos uuid: %r" % value)
        digits.append("%03x" % (UUID_BASE64.index(value[i]) * 64 + UUID_BASE64.index(value[i + 1])))
    h = "".join(digits)
    return "%s-%s-%s-%s-%s" % (h[:8], h[8:12], h[12:16], h[16:20], h[20:])


def generate_avatars(build_dir):
    """rs/static/avatar/avatar_NN.png: the 20 avatars of the base bundle (data/sprites/avatar/avatar_NN, cc.ImageAsset)
    at a stable path. cmd 100's `a` names one (backend Platform.GameHost Realtime/Avatars.cs); the engine loads it with
    loadRemote (LobbyViewController.ts:2160), which needs a same-origin URL ending in an image extension; the name keeps
    "avatar_NN" (ChangeAvatarPopup.ts:148-151 rewrites it). Found through the build's own base config: path -> uuid ->
    native/<first 2>/<uuid>.<md5>.png, md5 from versions.native."""
    base = os.path.join(build_dir, "assets", "base")
    configs = [f for f in os.listdir(base) if re.match(r"^config\.[0-9a-f]{5}\.json$", f)] if os.path.isdir(base) else []
    if len(configs) != 1:
        raise ReleaseError("expected exactly one assets/base/config.<hash>.json, found %d" % len(configs))
    with open(os.path.join(base, configs[0]), "rb") as handle:
        config = read_json(handle.read(), configs[0])
    try:
        image_type = config["types"].index("cc.ImageAsset")
        natives = config["versions"]["native"]
        md5_of = dict((natives[i], natives[i + 1]) for i in range(0, len(natives), 2))
        entries = list(config["paths"].items())
        uuids = config["uuids"]
    except (KeyError, TypeError, ValueError, AttributeError):
        raise ReleaseError("assets/base/%s lacks types/versions/paths/uuids" % configs[0])
    found = {}
    for index, entry in entries:
        match = AVATAR_SOURCE_RE.match(entry[0])
        if not match or entry[1] != image_type:
            continue
        uuid = decompress_uuid(uuids[int(index)])
        md5 = md5_of.get(int(index))
        if md5 is None:
            raise ReleaseError("avatar %s has no native version in the base config" % entry[0])
        path = os.path.join(base, "native", uuid[:2], "%s.%s.png" % (uuid, md5))
        if not os.path.isfile(path):
            raise ReleaseError("avatar %s: %s is missing from the build" % (entry[0], path))
        with open(path, "rb") as handle:
            data = handle.read()
        if not data.startswith(b"\x89PNG\r\n\x1a\n"):
            raise ReleaseError("avatar %s: %s is not a PNG" % (entry[0], path))
        found[AVATAR_PATH % int(match.group(1))] = data
    expected = set(AVATAR_PATH % n for n in range(1, AVATAR_COUNT + 1))
    if set(found) != expected:
        raise ReleaseError("the base bundle must hold avatars 01..%02d; missing %s, unexpected %s"
                           % (AVATAR_COUNT, sorted(expected - set(found)), sorted(set(found) - expected)))
    return found


def check_endpoints(endpoints_bytes):
    """endpoints.json of the build (client repo build-templates) must match the server layout."""
    endpoints = read_json(endpoints_bytes, "endpoints.json")
    if not isinstance(endpoints, dict):
        raise ReleaseError("endpoints.json must be a JSON object")
    problems = []
    # WebDownloadingView.ts:214,402,424: the web config URL; the release serves it at WEB_CONFIG_PATH.
    if endpoints.get("web_config_1") != WEB_CONFIG_PATH:
        problems.append("web_config_1 must be %r (got %r)" % (WEB_CONFIG_PATH, endpoints.get("web_config_1")))
    # GameConfigManager.ts:619-621: jackpotURL = api100 + "/gameapi/public/jackpot/all"; "" makes the client derive
    # https://api100.<domain> — another origin (CSP connect-src) that does not exist.
    if endpoints.get("api100") != "/api100":
        problems.append("api100 must be '/api100' (got %r)" % (endpoints.get("api100"),))
    # TrackingManager.ts:20,155: tracking is off only if both tracking_url and theo_doi are "".
    if endpoints.get("theo_doi") != "":
        problems.append("theo_doi must be \"\" (got %r)" % (endpoints.get("theo_doi"),))
    if problems:
        raise ReleaseError("endpoints.json does not match the server layout: " + "; ".join(problems))


def validate_release_path(path):
    parts = path.split("/")
    if (not path or path.startswith("/") or "\\" in path
            or any(ord(c) < 32 or ord(c) == 127 for c in path)
            or any(part in ("", ".", "..") for part in parts)):
        raise ReleaseError("unsafe path in the release: %r" % (path,))
    return path


def is_content_hashed(path):
    parts = path.split("/")
    return bool(HASHED_FILE_NAME_RE.search(parts[-1])) or any(HASHED_DIR_NAME_RE.search(p) for p in parts[:-1])


def check_hashed_layout(paths):
    """Caddy serves CADDY_HASHED_RE paths as immutable for a year: every such file must carry a content hash in its
    name (Cocos md5Cache), or a changed file would keep a stale copy in browsers. A build without md5Cache fails."""
    hashed = re.compile(CADDY_HASHED_RE)
    offenders = [p for p in paths if hashed.search("/" + p) and not is_content_hashed(p)]
    if offenders:
        raise ReleaseError("%d file(s) on immutable paths without a content hash (is md5Cache off?): %s"
                           % (len(offenders), ", ".join(offenders[:10])))


def immutable_paths(entries, pattern=CADDY_HASHED_RE):
    """The {path: sha256} of a release's files that its site serves as immutable: Sunwin's Caddy, CADDY_HASHED_RE. A portal's door
    serves every file "no-cache" (deploy/portal/Caddyfile): pattern None, none."""
    if pattern is None:
        return {}
    hashed = re.compile(pattern)
    return {path: sha for path, sha, _ in entries if hashed.search("/" + path)}


def check_immutable_history(history, entries, pattern=CADDY_HASHED_RE):
    """Browsers keep a file served as immutable for a year, by URL: a path on an immutable route must keep ONE content
    for ever, across every release ever published — pruned ones included. A hash-looking name is not proof (measured on
    the P2 build: bundle config/index names carry the bundle version, not their own md5, and vo-trang-goc rewrites the
    application shell after Cocos named it), so the guard compares content, not names."""
    conflicts = sorted(path for path, sha in immutable_paths(entries, pattern).items() if history.get(path, sha) != sha)
    if conflicts:
        raise ReleaseError("%d immutable path(s) would change content since an earlier release (stale copies stay in "
                           "browsers for a year; the build must give changed content a new name): %s"
                           % (len(conflicts), ", ".join(conflicts[:5])))


def scan_build(build_dir):
    """Relative POSIX paths of every file of the build, sorted. Symlinks are refused (the store holds content)."""
    if not os.path.isdir(build_dir):
        raise ReleaseError("build directory not found: %s" % build_dir)
    paths = []
    for root, dirs, files in os.walk(build_dir):
        dirs.sort()
        for name in dirs + files:
            if os.path.islink(os.path.join(root, name)):
                raise ReleaseError("symlink in the build: %s" % os.path.join(root, name))
        for name in files:
            relative = os.path.relpath(os.path.join(root, name), build_dir).replace(os.sep, "/")
            paths.append(validate_release_path(relative))
    return sorted(paths)


def check_foreign_markers(build_dir, paths):
    """No script of the build carries a marker of the code a tampered editor injected (FOREIGN_MARKERS): a build made on such an
    editor runs code nobody wrote, so it is never published — Sunwin's or a portal's. Counts every script it read (a check that
    read nothing would pass anything)."""
    scripts, found = 0, []
    for path in paths:
        if path.lower().endswith(SCRIPT_SUFFIXES):
            scripts += 1
            with open(os.path.join(build_dir, *path.split("/")), "rb") as handle:
                data = handle.read()
            if any(marker in data for marker in FOREIGN_MARKERS):
                found.append(path)
    if not scripts:
        raise ReleaseError("the build has no script to check (.js, .html): not a web build")
    if found:
        raise ReleaseError("%d script(s) carry the marker of the code a tampered editor injects (%s): %s — rebuild on a clean editor"
                           % (len(found), ", ".join(m.decode("ascii") for m in FOREIGN_MARKERS), ", ".join(found[:5])))
    return scripts


def sha256_file(path):
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def manifest_bytes(build_info, entries):
    """Canonical manifest text: the release id is derived from these exact bytes."""
    document = {"format": MANIFEST_FORMAT, "buildInfo": build_info, "files": [list(e) for e in entries]}
    return (json.dumps(document, sort_keys=True, ensure_ascii=True, separators=(",", ":")) + "\n").encode("ascii")


def release_id_of(manifest):
    return hashlib.sha256(manifest).hexdigest()[:16]


class Release(object):
    def __init__(self, build_info, entries, sources):
        self.entries = entries          # sorted [(path, sha256, size)]
        self.sources = sources          # sha256 -> local file path (str) or bytes
        self.manifest = manifest_bytes(build_info, entries)
        self.id = release_id_of(self.manifest)

    @property
    def total_bytes(self):
        return sum(size for _, _, size in self.entries)


def repository_root():
    return pathlib.Path(__file__).resolve().parent.parent


def build_release(build_dir, build_info_path=None, deploy_client_dir=None):
    """Everything publish needs, computed locally: no network."""
    deploy_client_dir = deploy_client_dir or os.path.join(str(repository_root()), "deploy", "client")
    build_info_path = build_info_path or os.path.join(build_dir, "build-info.json")
    if not os.path.isfile(build_info_path):
        raise ReleaseError("build-info.json not found: %s (written by the client build tool)" % build_info_path)
    with open(build_info_path, "rb") as handle:
        build_info = read_json(handle.read(), build_info_path)
    if not isinstance(build_info, dict):
        raise ReleaseError("build-info.json must be a JSON object")

    paths = scan_build(build_dir)
    owned = [p for p in paths if p.startswith(SERVER_OWNED_PREFIXES)]
    if owned:
        raise ReleaseError("the build contains paths the server layout owns (%s): %s"
                           % (", ".join(SERVER_OWNED_PREFIXES), ", ".join(owned[:10])))
    if "endpoints.json" not in paths:
        raise ReleaseError("the build has no endpoints.json")
    with open(os.path.join(build_dir, "endpoints.json"), "rb") as handle:
        check_endpoints(handle.read())
    check_foreign_markers(build_dir, paths)

    with open(os.path.join(deploy_client_dir, "swebv363.template.json"), "rb") as handle:
        template = handle.read()
    with open(os.path.join(deploy_client_dir, "available-games.json"), "rb") as handle:
        games = handle.read()
    generated = {
        WEB_CONFIG_PATH: generate_web_config(template, games),
        BUNDLE_CONFIG_PATH: generate_bundle_config(build_dir),
        DEFAULT_BANNER_PATH: placeholder_png(),
    }
    generated.update(generate_avatars(build_dir))

    entries, sources = [], {}
    for path in paths:
        local = os.path.join(build_dir, *path.split("/"))
        sha = sha256_file(local)
        entries.append((path, sha, os.path.getsize(local)))
        sources.setdefault(sha, local)
    for path, data in generated.items():
        sha = hashlib.sha256(data).hexdigest()
        entries.append((validate_release_path(path), sha, len(data)))
        sources.setdefault(sha, data)
    entries.sort()
    check_hashed_layout([path for path, _, _ in entries])
    return Release(build_info, entries, sources)


def checked_portal(portal):
    """A portal's name as deploy/scripts/portal.sh takes it; never sunwin (production's portal) nor platform (its Compose project)."""
    if not isinstance(portal, str) or not PORTAL_RE.fullmatch(portal) or portal in NOT_PORTALS:
        raise ReleaseError("%r is not a portal's name (lowercase letters and digits, 2 to 32; never sunwin, never platform)" % (portal,))
    return portal


def read_sha256_table(data):
    """{path: sha256} of the build's sha256 table — the record the client lane made of the build it tested, one
    "<sha256> *./<path>" a line (`sha256sum -b` from the build directory), UTF-8, LF."""
    try:
        text = data.decode("utf-8")
    except UnicodeDecodeError:
        raise ReleaseError("the sha256 table is not UTF-8") from None
    if "\r" in text:
        raise ReleaseError("the sha256 table has CR line ends")
    table = {}
    for number, line in enumerate(text.split("\n"), 1):
        if not line:
            continue
        match = SHA256_TABLE_LINE_RE.fullmatch(line)
        if not match:
            raise ReleaseError("sha256 table line %d is not '<sha256> *./<path>': %r" % (number, line[:120]))
        path = validate_release_path(match.group(2))
        if path in table:
            raise ReleaseError("sha256 table line %d lists %s a second time" % (number, path))
        table[path] = match.group(1)
    if not table:
        raise ReleaseError("the sha256 table lists no file")
    return table


def check_portal_layout(paths):
    """A Cocos Creator 2.x web-mobile build with md5Cache: each shell file once, under its hashed name. A build without md5Cache
    (main.js), a debug build (cocos2d-js.js), Sunwin's 3.x build or the project's own directory fails here."""
    problems = []
    for name, pattern in PORTAL_SHELL_FILES:
        count = sum(1 for path in paths if pattern.fullmatch(path))
        if count != 1:
            problems.append("%s %d time(s)" % (name, count))
    if problems:
        raise ReleaseError("not a Cocos 2.x web-mobile build with md5Cache (each file must be there once): " + ", ".join(problems))
    misnamed = [path for path in paths if MISNAMED_PART_RE.fullmatch(path.rsplit("/", 1)[-1])]
    if misnamed:
        raise ReleaseError("%d file(s) under a name the engine never asks for (run tools/client_subasset_names.py on the build, then make "
                           "its table): %s" % (len(misnamed), ", ".join(misnamed[:5])))


def check_portal_build_info(info, portal, table_sha256):
    """build-info.json describes THIS build of THIS portal's client: the portal, the client commit built, from a clean tree, and the
    sha256 of the table that lists the build's files."""
    if not isinstance(info, dict):
        raise ReleaseError("build-info.json must be a JSON object")
    problems = []
    if info.get("portal") != portal:
        problems.append("portal must be %r (got %r)" % (portal, info.get("portal")))
    if not isinstance(info.get("commit"), str) or not COMMIT_RE.fullmatch(info["commit"]):
        problems.append("commit must be the client commit built, 40 hex digits (got %r)" % (info.get("commit"),))
    if info.get("dirty") is not False:
        problems.append("dirty must be false: a release is the build of a commit (got %r)" % (info.get("dirty"),))
    if info.get("sha256Table") != table_sha256:
        problems.append("sha256Table must be the sha256 of the table given, %s (got %r)" % (table_sha256, info.get("sha256Table")))
    if problems:
        raise ReleaseError("build-info.json does not describe this build: " + "; ".join(problems))


def lies_outside(directory, path):
    directory, path = os.path.realpath(directory), os.path.realpath(path)
    try:
        return os.path.commonpath([directory, path]) != directory
    except ValueError:  # another drive (Windows)
        return True


def build_portal_release(build_dir, build_info_path, table_path, portal):
    """A portal's release: the build as the client lane made and tested it, file for file, as its sha256 table lists it. Nothing is
    generated or added: the portal's configuration comes from its server (the profile, REST 2.1) and the build's own shell."""
    checked_portal(portal)
    for what, path in (("build-info.json (--build-info)", build_info_path), ("the sha256 table (--sha256-table)", table_path)):
        if not path or not os.path.isfile(path):
            raise ReleaseError("a portal's release needs %s: not found: %s" % (what, path))
        if not lies_outside(build_dir, path):
            raise ReleaseError("%s lies in the build (%s): it describes the build, so it is none of its files" % (what, path))
    with open(table_path, "rb") as handle:
        table_bytes = handle.read()
    table = read_sha256_table(table_bytes)
    with open(build_info_path, "rb") as handle:
        info = read_json(handle.read(), build_info_path)
    check_portal_build_info(info, portal, hashlib.sha256(table_bytes).hexdigest())

    paths = scan_build(build_dir)
    check_portal_layout(paths)
    unlisted, missing = sorted(set(paths) - set(table)), sorted(set(table) - set(paths))
    if unlisted or missing:
        raise ReleaseError("the build and its sha256 table differ: %d file(s) the table does not list (%s); %d it lists that are "
                           "missing (%s)" % (len(unlisted), ", ".join(unlisted[:5]), len(missing), ", ".join(missing[:5])))
    check_foreign_markers(build_dir, paths)

    entries, sources, changed = [], {}, []
    for path in paths:
        local = os.path.join(build_dir, *path.split("/"))
        sha = sha256_file(local)
        if sha != table[path]:
            changed.append(path)
        entries.append((path, sha, os.path.getsize(local)))
        sources.setdefault(sha, local)
    if changed:
        raise ReleaseError("%d file(s) differ from the sha256 table (changed since the build was made and tested): %s"
                           % (len(changed), ", ".join(changed[:5])))
    return Release(info, entries, sources)


# ------------------------------------------------------------------------------------------------ workstation side

def checked_store(store):
    if not STORE_RE.match(store) or "/../" in store + "/":
        hint = (" (Git Bash rewrites /paths passed to Windows programs: run with MSYS_NO_PATHCONV=1)"
                if re.match(r"^[A-Za-z]:[/\\]", store) else "")
        raise ReleaseError("invalid store path %r%s" % (store, hint))
    return store


def ssh_command(host, remote):
    return ["ssh", "-o", "BatchMode=yes", host, remote]


def run_server(host, store, action, *arguments):
    """Runs the server half of THIS file on the VPS (`python3 -` reads the program from stdin)."""
    remote = " ".join(shlex.quote(a) for a in ["python3", "-", "server", action, "--store", store] + list(arguments))
    program = pathlib.Path(__file__).read_bytes()
    result = subprocess.run(ssh_command(host, remote), input=program, stdout=subprocess.PIPE)
    if result.returncode != 0:
        raise ReleaseError("server step '%s' failed (exit %d)" % (action, result.returncode))
    return result.stdout.decode("utf-8")


def upload(host, store, token, release, missing):
    """One tar stream over ssh into incoming/<token>/: manifest.json + objects/<sha256> of the missing objects.
    -m: the extracted files get the extraction time as mtime, so Caddy's ETag (mtime + size) differs between two
    different contents of one URL even when their sizes are equal."""
    remote = "set -e; d=%s/incoming/%s; mkdir -p $d/objects; tar -x -m -C $d" % (store, token)
    process = subprocess.Popen(ssh_command(host, remote), stdin=subprocess.PIPE, bufsize=1 << 20)
    now = int(time.time())
    try:
        with tarfile.open(fileobj=process.stdin, mode="w|", format=tarfile.PAX_FORMAT) as tar:
            members = [("manifest.json", release.manifest)] + [("objects/" + sha, release.sources[sha]) for sha in missing]
            for name, source in members:
                info = tarfile.TarInfo(name)
                info.mode, info.mtime = 0o444, now
                if isinstance(source, bytes):
                    info.size = len(source)
                    tar.addfile(info, io.BytesIO(source))
                else:
                    info.size = os.path.getsize(source)
                    with open(source, "rb") as handle:
                        tar.addfile(info, handle)
        process.stdin.close()
    except (BrokenPipeError, OSError) as error:
        process.kill()
        raise ReleaseError("upload interrupted: %s" % error) from None
    if process.wait() != 0:
        raise ReleaseError("upload failed (remote tar exit %d)" % process.returncode)


def portal_arguments(arguments):
    """What the server half is told of a portal's release: the portal, to which it binds the store (and asks no staging gate)."""
    portal = getattr(arguments, "portal", None)
    return ["--portal", portal] if portal else []


def publish(arguments, stage=False):
    store = checked_store(arguments.store)
    started = time.time()
    portal = getattr(arguments, "portal", None)
    if portal:
        release = build_portal_release(arguments.build, arguments.build_info, arguments.sha256_table, portal)
    else:
        release = build_release(arguments.build, arguments.build_info)
    print("release %s: %d files, %.1f MB, %d distinct objects"
          % (release.id, len(release.entries), release.total_bytes / 1e6, len(release.sources)))
    info = json.loads(release.manifest)["buildInfo"]
    print("client build: commit %s%s" % (info.get("commit"), " (DIRTY working tree)" if info.get("dirty") else ""))
    if portal:
        print("portal %s: store %s; no staging gate (the owner's sandbox, tested on its site)" % (portal, store))
    without = without_staging_of(arguments) if not stage and not portal else None
    if arguments.dry_run:
        print("dry run: nothing sent")
        return 0
    if without is not None:
        print("WITHOUT STAGING (the owner's word): by %s: %s" % without)
    elif not stage and not portal:
        # Early, before uploading anything; checked again under production's lock before the switch.
        sys.stdout.write(run_server(arguments.host, store, "gate", "--release", release.id))
    bound = portal_arguments(arguments)
    present = set(run_server(arguments.host, store, "list", *bound).split())
    missing = sorted(sha for sha in release.sources if sha not in present)
    sizes = {sha: size for _, sha, size in release.entries}
    upload_bytes = sum(sizes[sha] for sha in missing)
    print("store has %d objects; uploading %d missing (%.1f MB)" % (len(present), len(missing), upload_bytes / 1e6))
    token = "%s-%s" % (release.id, secrets.token_hex(4))
    sent = time.time()
    upload(arguments.host, store, token, release, missing)
    elapsed = max(time.time() - sent, 0.001)
    print("uploaded in %.1f s (%.1f MB/s)" % (elapsed, upload_bytes / 1e6 / elapsed))
    extra = ["--without-staging", "--by", without[0], "--note", without[1]] if without is not None else []
    sys.stdout.write(run_server(arguments.host, store, "stage" if stage else "activate", "--incoming", token,
                                "--release", release.id, "--keep", str(arguments.keep), *extra, *bound))
    if stage:
        print("staged %s in %.1f s: tools/vps.sh stage --client %s" % (release.id, time.time() - started, release.id))
    else:
        print("published %s in %.1f s" % (release.id, time.time() - started))
    return 0


def without_staging_of(arguments):
    """(by, note) when the owner let this publication past the staging gate — both said, each one line of at most 200
    characters — or None. Like `deploy --without-staging`: for the owner's explicit word only, and logged on the VPS."""
    if not getattr(arguments, "without_staging", False):
        return None
    by, note = (getattr(arguments, "by", None) or "").strip(), (getattr(arguments, "note", None) or "").strip()
    for name, value in (("--by", by), ("--note", note)):
        if not value or len(value) > 200 or any(ord(c) < 32 for c in value):
            raise ReleaseError("--without-staging needs %s: one line, 1 to 200 characters (who gave the word, and why)" % name)
    return by, note


def stage(arguments):
    arguments.dry_run = False
    return publish(arguments, stage=True)


def rollback(arguments):
    sys.stdout.write(run_server(arguments.host, checked_store(arguments.store), "rollback", *portal_arguments(arguments)))
    return 0


def status(arguments):
    sys.stdout.write(run_server(arguments.host, checked_store(arguments.store), "status", *portal_arguments(arguments)))
    return 0


# ------------------------------------------------------------------------------------------------ server side (VPS)

class Store(object):
    def __init__(self, root, portal=None):
        self.root = root
        # A portal's store (deploy/scripts/portal.sh init made it, its door serves current/), or Sunwin's (None).
        self.portal = portal
        self.objects = os.path.join(root, "objects")
        self.releases = os.path.join(root, "releases")
        self.manifests = os.path.join(root, "manifests")
        self.incoming = os.path.join(root, "incoming")
        self.current = os.path.join(root, "current")
        self.history = os.path.join(root, "history.log")
        # Publications the owner let past the staging gate (publish --without-staging): who, why — a log of its own, so
        # history.log keeps its three fields.
        self.without_staging = os.path.join(root, "without-staging.log")
        # Every immutable path ever published and its content; never pruned (check_immutable_history).
        self.immutable_index = os.path.join(root, "immutable-paths.json")
        for directory in (root, self.objects, self.releases, self.manifests, self.incoming):
            if not os.path.isdir(directory) or not os.access(directory, os.W_OK):
                raise ReleaseError("%s is missing or not writable: %s" % (
                    directory, "tools/vps.sh portal %s init makes it" % portal if portal
                    else "run deploy/scripts/client-store-init.sh as root"))

    def lock(self):
        import fcntl
        handle = open(os.path.join(self.root, ".lock"), "a")
        try:
            fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            handle.close()
            raise ReleaseError("another client release operation holds %s/.lock" % self.root) from None
        return handle

    def object_path(self, sha):
        return os.path.join(self.objects, sha)

    def current_id(self):
        if not os.path.islink(self.current):
            if os.path.exists(self.current):
                raise ReleaseError("%s exists but is not a symlink" % self.current)
            return None
        target = os.readlink(self.current)
        if self.portal and target == PORTAL_PLACEHOLDER:
            return None  # the page portal.sh init leaves until the portal's first release: no release is live
        match = re.match(r"^releases/([0-9a-f]{16})$", target)
        if not match:
            raise ReleaseError("unexpected target of %s: %r" % (self.current, target))
        return match.group(1)

    def events(self):
        """history.log as [(line number, action, release id)]; a malformed line stops everything."""
        events = []
        if not os.path.exists(self.history):
            return events
        with open(self.history, encoding="ascii") as handle:
            for number, line in enumerate(handle, 1):
                fields = line.split()
                if not fields:
                    continue
                if len(fields) != 3 or fields[1] not in ("publish", "rollback", "stage") or not RELEASE_ID_RE.match(fields[2]):
                    raise ReleaseError("history.log line %d is malformed: %r" % (number, line))
                events.append((number, fields[1], fields[2]))
        return events

    def activation_stack(self):
        """Replays history.log: publish pushes, rollback pops (and must land on the id it recorded)."""
        stack = []
        for number, action, release_id in self.events():
            if action == "stage":
                continue
            if action == "publish":
                stack.append(release_id)
            else:
                if len(stack) < 2 or stack[-2] != release_id:
                    raise ReleaseError("history.log line %d: rollback to %s does not match the stack"
                                       % (number, release_id))
                stack.pop()
        return stack

    def publications(self):
        return [release_id for _, action, release_id in self.events() if action == "publish"]

    def stagings(self):
        return [release_id for _, action, release_id in self.events() if action == "stage"]

    def record(self, action, release_id):
        stamp = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())
        with open(self.history, "a", encoding="ascii") as handle:
            handle.write("%s %s %s\n" % (stamp, action, release_id))
            handle.flush()
            os.fsync(handle.fileno())

    def record_without_staging(self, release_id, commit, by, note):
        stamp = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())
        with open(self.without_staging, "a", encoding="utf-8") as handle:
            handle.write("%s %s production-commit=%s by=%s note=%s\n" % (stamp, release_id, commit, json.dumps(by), json.dumps(note)))
            handle.flush()
            os.fsync(handle.fileno())

    def immutable_history(self):
        if not os.path.exists(self.immutable_index):
            return {}
        with open(self.immutable_index, "rb") as handle:
            document = read_json(handle.read(), "immutable path history")
        if not isinstance(document, dict) or not all(isinstance(v, str) and SHA256_RE.match(v) for v in document.values()):
            raise ReleaseError("%s is corrupt; refusing to publish without it" % self.immutable_index)
        return document

    def remember_immutable(self, history):
        """Written before the switch: a crash after it can only make the guard stricter, never forget a live path."""
        temporary = self.immutable_index + ".tmp"
        with open(temporary, "wb") as handle:
            handle.write(dump_json(dict(sorted(history.items()))))
            handle.flush()
            os.fsync(handle.fileno())
        os.replace(temporary, self.immutable_index)

    def switch(self, release_id):
        """Atomic: a new symlink renamed over the old one; a request sees either the old or the new release."""
        temporary = os.path.join(self.root, ".current-%s" % secrets.token_hex(4))
        os.symlink("releases/" + release_id, temporary)
        os.replace(temporary, self.current)

    def verify_release(self, release_id, entries):
        """Every manifest path is a hard link to its object (same inode) of the recorded size; nothing else is there."""
        directory = os.path.join(self.releases, release_id)
        expected = set()
        for path, sha, size in entries:
            expected.add(path)
            info = os.lstat(os.path.join(directory, *path.split("/")))
            target = os.stat(self.object_path(sha))
            if not stat.S_ISREG(info.st_mode) or info.st_ino != target.st_ino or info.st_size != size:
                raise ReleaseError("release %s: %s is not the object %s" % (release_id, path, sha))
        actual = set()
        for root, _, files in os.walk(directory):
            for name in files:
                actual.add(os.path.relpath(os.path.join(root, name), directory).replace(os.sep, "/"))
        if actual != expected:
            raise ReleaseError("release %s: %d unexpected and %d missing file(s)"
                               % (release_id, len(actual - expected), len(expected - actual)))


def read_manifest(data, release_id):
    if release_id_of(data) != release_id:
        raise ReleaseError("manifest does not hash to release id %s" % release_id)
    document = read_json(data, "manifest")
    if document.get("format") != MANIFEST_FORMAT:
        raise ReleaseError("unsupported manifest format %r" % document.get("format"))
    entries = []
    for path, sha, size in document["files"]:
        if not SHA256_RE.match(sha) or not isinstance(size, int) or size < 0:
            raise ReleaseError("bad manifest entry for %r" % (path,))
        entries.append((validate_release_path(path), sha, size))
    return entries


def accept_uploads(store, incoming_objects):
    """Moves uploaded objects into the store after checking each one hashes to its name."""
    added = 0
    if not os.path.isdir(incoming_objects):
        return added
    for entry in sorted(os.scandir(incoming_objects), key=lambda e: e.name):
        if not SHA256_RE.match(entry.name) or not entry.is_file(follow_symlinks=False):
            raise ReleaseError("unexpected upload %s" % entry.name)
        if sha256_file(entry.path) != entry.name:
            raise ReleaseError("object %s is corrupted (its content does not hash to its name)" % entry.name)
        os.chmod(entry.path, 0o444)
        if os.path.exists(store.object_path(entry.name)):
            os.unlink(entry.path)
        else:
            os.rename(entry.path, store.object_path(entry.name))
            added += 1
    return added


def most_recent(ids, count):
    distinct = []
    for release_id in reversed(ids):
        if release_id not in distinct:
            distinct.append(release_id)
        if len(distinct) == count:
            break
    return distinct


def prune(store, keep):
    """Keeps the release dirs of the `keep` most recently published releases, of the `keep` newest entries of the
    activation stack (the rollback targets) and of the `keep` most recently staged ones, and the current one; removes the
    rest with their manifests, plus leftovers of interrupted builds."""
    kept = (set(most_recent(store.publications(), keep)) | set(most_recent(store.activation_stack(), keep))
            | set(most_recent(store.stagings(), keep)))
    current = store.current_id()
    if current:
        kept.add(current)
    removed = []
    for entry in os.scandir(store.releases):
        if entry.name.startswith(".tmp-") or (RELEASE_ID_RE.match(entry.name) and entry.name not in kept):
            shutil.rmtree(entry.path)
            if RELEASE_ID_RE.match(entry.name):
                removed.append(entry.name)
                manifest = os.path.join(store.manifests, entry.name + ".json")
                if os.path.exists(manifest):
                    os.unlink(manifest)
    return sorted(removed)


def remove_stale_uploads(store, keep_seconds=86400):
    """Uploads left behind by an interrupted publish (ssh dropped, build changed while sending)."""
    removed = 0
    for entry in os.scandir(store.incoming):
        if time.time() - entry.stat(follow_symlinks=False).st_mtime > keep_seconds:
            if entry.is_dir(follow_symlinks=False):
                shutil.rmtree(entry.path)
            else:
                os.unlink(entry.path)
            removed += 1
    return removed


def collect_garbage(store):
    """An object no release links to has exactly one link left (its own name in objects/)."""
    count, freed = 0, 0
    for entry in os.scandir(store.objects):
        info = entry.stat(follow_symlinks=False)
        if info.st_nlink == 1:
            os.unlink(entry.path)
            count, freed = count + 1, freed + info.st_size
    return count, freed


class ProductionGate(object):
    """What production runs once `current` switches: the commit the last deploy or rollback that went through recorded
    (tools/vps.sh) beside the new release — a pair that must have passed staging together (deploy/scripts/stage.sh writes
    <commit>.<release>.json; before P4.6 it wrote <commit>.json naming the client, still read). Checked under production's
    lock, the one deploy.sh and tools/vps.sh deploy|rollback hold while the commit moves (review P4.6 round 1: a client
    published beside a server it was never staged with ran untested). Not the deploy checkout's HEAD: a deploy that failed
    half-way has moved it to a commit production does not run (review P4.6 round 2)."""

    def __init__(self, checkout, results, lock_path, record_path=DEFAULT_PRODUCTION_RECORD):
        self.checkout = checkout
        self.results = os.path.expanduser(results)
        self.lock_path = os.path.expanduser(lock_path)
        self.record_path = os.path.expanduser(record_path)

    def lock(self):
        import fcntl
        os.makedirs(os.path.dirname(self.lock_path), exist_ok=True)
        handle = open(self.lock_path, "a")
        try:
            fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            print("waiting for production's lock (a deploy holds it)", file=sys.stderr, flush=True)
            fcntl.flock(handle, fcntl.LOCK_EX)
        return handle

    def commit(self):
        """The commit production runs; None on a new VPS (no record and no deploy checkout yet)."""
        try:
            with open(self.record_path, encoding="utf-8") as handle:
                text = handle.read().strip()
        except FileNotFoundError:
            if not os.path.isdir(os.path.join(self.checkout, ".git")):
                return None
            raise ReleaseError("production's commit is not recorded (%s): tools/vps.sh rollback <the commit it runs> records it "
                               "— a redeploy that changes nothing" % self.record_path) from None
        if text.startswith("unknown"):
            raise ReleaseError("the last deploy did not go through (%s): production may run a mix of two commits — deploy, or "
                               "roll back, first" % text)
        if not COMMIT_RE.match(text):
            raise ReleaseError("unreadable %s: %r" % (self.record_path, text[:80]))
        return text

    def require(self, release_id):
        """The staging record of (production's commit, release_id) — staging's, or production's own copy of it
        (deploy/scripts/production-record.sh: an older commit's stage.sh prunes staging's by count; review P4.6 round 6) —
        ReleaseError without one."""
        commit = self.commit()
        if commit is None:
            # A new VPS: no server runs yet, so no pair to break — its first deploy then needs a PASS with this release.
            return "none needed: production runs no server yet (no deploy checkout at %s)" % self.checkout
        copies = os.path.join(os.path.dirname(self.record_path), "records")
        for path in (os.path.join(self.results, "%s.%s.json" % (commit, release_id)),
                     os.path.join(copies, "%s.%s.json" % (commit, release_id)),
                     os.path.join(self.results, "%s.json" % commit)):
            try:
                with open(path, encoding="utf-8") as handle:
                    record = handle.read()
            except FileNotFoundError:
                continue
            # Exactly this pair: a record copied or renamed proves nothing.
            if '"commit":"%s","client":"%s",' % (commit, release_id) in record:
                return record.strip()
        raise ReleaseError("refused: production runs commit %s, and client release %s never passed staging with it: "
                           "tools/vps.sh stage --client %s on that commit first" % (commit, release_id, release_id))


def server_activate(store, token, release_id, keep, stage=False, gate=None, without_staging=None, immutable=CADDY_HASHED_RE):
    """Builds and verifies the uploaded release; switches `current` to it — or, staged, only keeps it for the staging
    stack: the guard on immutable paths is checked, not extended (a staged release may never be published). A switch
    passes the gate first (server_main gives one for Sunwin's store, none for a portal's), before anything here changes: a
    refused release extends no guard and moves nothing. `immutable`: the paths the site serves as immutable (None: a portal's
    door, which serves none so — no guard to keep)."""
    if not TOKEN_RE.match(token) or not RELEASE_ID_RE.match(release_id) or not token.startswith(release_id + "-"):
        raise ReleaseError("invalid upload token %r for release %r" % (token, release_id))
    if not stage and gate is not None and store.current_id() != release_id:
        if without_staging is not None:
            # The owner's word, not a staging PASS (publish --without-staging): said and logged, never silent.
            print("WITHOUT STAGING: no staging PASS asked for release %s; by %s: %s"
                  % (release_id, without_staging[0], without_staging[1]))
        else:
            print("staging PASS on record: %s" % gate.require(release_id))
    incoming = os.path.join(store.incoming, token)
    if not os.path.isfile(os.path.join(incoming, "manifest.json")):
        raise ReleaseError("no upload at %s" % incoming)
    with open(os.path.join(incoming, "manifest.json"), "rb") as handle:
        manifest = handle.read()
    entries = read_manifest(manifest, release_id)
    added = accept_uploads(store, os.path.join(incoming, "objects"))

    missing = [sha for _, sha, _ in entries if not os.path.exists(store.object_path(sha))]
    if missing:
        raise ReleaseError("%d object(s) missing from the store (removed meanwhile?); publish again: %s"
                           % (len(missing), ", ".join(missing[:5])))
    for path, sha, size in entries:
        if os.path.getsize(store.object_path(sha)) != size:
            raise ReleaseError("object %s has the wrong size for %s" % (sha, path))

    directory = os.path.join(store.releases, release_id)
    built = False
    if not os.path.isdir(directory):
        temporary = os.path.join(store.releases, ".tmp-%s-%s" % (release_id, secrets.token_hex(4)))
        for path, sha, _ in entries:
            target = os.path.join(temporary, *path.split("/"))
            os.makedirs(os.path.dirname(target), exist_ok=True)
            os.link(store.object_path(sha), target)
        os.rename(temporary, directory)
        built = True
    store.verify_release(release_id, entries)

    if immutable is not None:
        history = store.immutable_history()
        check_immutable_history(history, entries, immutable)
        if not stage:
            history.update(immutable_paths(entries, immutable))
            store.remember_immutable(history)

    manifest_path = os.path.join(store.manifests, release_id + ".json")
    with open(manifest_path + ".tmp", "wb") as handle:
        handle.write(manifest)
        handle.flush()
        os.fsync(handle.fileno())
    os.replace(manifest_path + ".tmp", manifest_path)

    previous = store.current_id()
    if stage:
        store.record("stage", release_id)
    elif previous != release_id:
        store.switch(release_id)
        store.record("publish", release_id)
        if without_staging is not None:
            store.record_without_staging(release_id, gate.commit() if gate is not None else None, *without_staging)
    # else: already live — recording it again would make the next rollback a silent no-op (it pops back to itself).
    pruned = prune(store, keep)
    removed, freed = collect_garbage(store)
    shutil.rmtree(incoming)
    remove_stale_uploads(store)
    if stage:
        switched = "%s (unchanged: %s staged)" % (previous, release_id)
    elif previous != release_id:
        switched = "%s -> %s" % (previous, release_id)
    else:
        switched = "%s (already live)" % release_id
    print("release %s %s; %d new object(s); current %s; pruned %s; garbage %d object(s), %.1f MB"
          % (release_id, "built" if built else "already present", added, switched,
             ", ".join(pruned) or "nothing", removed, freed / 1e6))


def server_rollback(store, gate=None):
    stack, current = store.activation_stack(), store.current_id()
    if not stack or stack[-1] != current:
        raise ReleaseError("current (%s) is not the top of the history (%s)" % (current, stack[-1] if stack else None))
    if len(stack) < 2:
        raise ReleaseError("nothing to roll back to: %s is the only activation" % current)
    target = stack[-2]
    if not os.path.isdir(os.path.join(store.releases, target)):
        raise ReleaseError("release %s was pruned; publish its build again instead" % target)
    if gate is not None:
        print("staging PASS on record: %s" % gate.require(target))
    store.switch(target)
    store.record("rollback", target)
    print("rolled back: current %s -> %s" % (current, target))


def server_status(store):
    stack, current = store.activation_stack(), store.current_id()
    print("current: %s" % current)
    print("activations (newest first): %s" % " ".join(reversed(stack[-10:])))
    print("releases on disk: %s" % " ".join(sorted(e.name for e in os.scandir(store.releases))))
    count, total = 0, 0
    for entry in os.scandir(store.objects):
        count, total = count + 1, total + entry.stat(follow_symlinks=False).st_size
    print("objects: %d, %.1f MB" % (count, total / 1e6))


def check_store_binding(store, portal):
    """A portal's release goes to its own store (~/portals/<portal>/client, deploy/scripts/portal.sh init) and only there; a store
    under ~/portals takes nothing without --portal. So Sunwin's gate is never skipped by naming Sunwin's store as a portal's, and a
    portal's store is never switched by Sunwin's rules."""
    portals = os.path.realpath(os.path.expanduser("~/portals"))
    real = os.path.realpath(store)
    if portal is None:
        if real == portals or real.startswith(portals + os.sep):
            raise ReleaseError("%s is a portal's store: name its portal (--portal)" % store)
        return
    expected = os.path.realpath(os.path.join(portals, portal, "client"))
    if real != expected:
        raise ReleaseError("portal %s's store is %s, not %s" % (portal, expected, store))


def server_main(argv):
    parser = argparse.ArgumentParser(prog="client_release.py server")
    parser.add_argument("action", choices=["list", "gate", "activate", "stage", "rollback", "status"])
    parser.add_argument("--store", required=True)
    parser.add_argument("--incoming")
    parser.add_argument("--release")
    parser.add_argument("--keep", type=int, default=DEFAULT_KEEP)
    parser.add_argument("--production-checkout", default=DEFAULT_PRODUCTION_CHECKOUT)
    parser.add_argument("--stage-results", default=DEFAULT_STAGE_RESULTS)
    parser.add_argument("--production-lock", default=DEFAULT_PRODUCTION_LOCK)
    parser.add_argument("--production-record", default=DEFAULT_PRODUCTION_RECORD)
    parser.add_argument("--without-staging", action="store_true")
    parser.add_argument("--by")
    parser.add_argument("--note")
    parser.add_argument("--portal")
    arguments = parser.parse_args(argv)
    portal = arguments.portal
    if portal is not None:
        checked_portal(portal)
        if arguments.action in ("gate", "stage"):
            raise ReleaseError("a portal has no staging stack: nothing to %s" % arguments.action)
        if arguments.without_staging:
            raise ReleaseError("a portal has no staging gate: --without-staging means nothing there")
    store_path = checked_store(arguments.store)
    check_store_binding(store_path, portal)
    without = without_staging_of(arguments) if arguments.action == "activate" and portal is None else None
    store = Store(store_path, portal)
    # A portal's store has no gate: no staging stack, and production's lock is Sunwin's (deploy/scripts/portal.sh takes none).
    gate = None if portal is not None else ProductionGate(arguments.production_checkout, arguments.stage_results,
                                                          arguments.production_lock, arguments.production_record)
    if arguments.action == "list":
        for entry in os.scandir(store.objects):
            print(entry.name)
        return 0
    if arguments.action == "status":
        server_status(store)
        return 0
    if arguments.action == "gate":
        if not RELEASE_ID_RE.match(arguments.release or ""):
            raise ReleaseError("invalid release %r" % arguments.release)
        if store.current_id() == arguments.release:
            print("release %s is already live" % arguments.release)
        else:
            print("staging PASS on record: %s" % gate.require(arguments.release))
        return 0
    # Production's lock first, then the store's: a switch of `current` and a deploy never interleave.
    production = gate.lock() if gate is not None and arguments.action in ("activate", "rollback") else None
    try:
        lock = store.lock()
        try:
            if arguments.action in ("activate", "stage"):
                if arguments.keep < 1:
                    raise ReleaseError("--keep must be at least 1")
                server_activate(store, arguments.incoming or "", arguments.release or "", arguments.keep,
                                stage=arguments.action == "stage", gate=gate, without_staging=without,
                                immutable=None if portal is not None else CADDY_HASHED_RE)
            else:
                server_rollback(store, gate=gate)
        finally:
            lock.close()
    finally:
        if production is not None:
            production.close()
    return 0


# ------------------------------------------------------------------------------------------------ entry point

def resolve_target(arguments):
    """The store and the build an invocation means: a portal's (--portal names its store; its build is always said, with the
    build-info and the table that describe it), or Sunwin's, as before."""
    portal = getattr(arguments, "portal", None)
    if portal is None:
        if getattr(arguments, "sha256_table", None):
            raise ReleaseError("--sha256-table is for a portal's release (--portal)")
        arguments.store = arguments.store or DEFAULT_STORE
        if hasattr(arguments, "build"):
            arguments.build = arguments.build or DEFAULT_BUILD
        return
    checked_portal(portal)
    if arguments.store is not None:
        raise ReleaseError("--portal names the store (%s): give one or the other" % (PORTAL_STORE % portal))
    if getattr(arguments, "without_staging", False):
        raise ReleaseError("a portal has no staging gate: --without-staging means nothing there")
    if hasattr(arguments, "build"):
        missing = [flag for flag, value in (("--build", arguments.build), ("--build-info", arguments.build_info),
                                            ("--sha256-table", arguments.sha256_table)) if not value]
        if missing:
            raise ReleaseError("a portal's release needs %s" % ", ".join(missing))
    arguments.store = PORTAL_STORE % portal


def main(argv=None):
    argv = sys.argv[1:] if argv is None else argv
    try:
        if argv[:1] == ["server"]:
            return server_main(argv[1:])
        parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
        commands = parser.add_subparsers(dest="command", required=True)
        publish_parser = commands.add_parser("publish", help="build a release from a client build and publish it")
        publish_parser.add_argument("--build", help="client web-mobile build directory (default: Sunwin's, %s)" % DEFAULT_BUILD)
        publish_parser.add_argument("--build-info", help="build-info.json (default: <build>/build-info.json; a portal's: beside the build)")
        publish_parser.add_argument("--sha256-table", help="with --portal: the build's sha256 table, beside the build")
        publish_parser.add_argument("--dry-run", action="store_true", help="build and verify locally, send nothing")
        publish_parser.add_argument("--keep", type=int, default=DEFAULT_KEEP, help="release dirs kept on the VPS")
        publish_parser.add_argument("--without-staging", action="store_true",
                                    help="publish without a staging PASS: the owner's explicit word only; needs --by and --note, logged on the VPS")
        publish_parser.add_argument("--by", help="with --without-staging: who gave the word")
        publish_parser.add_argument("--note", help="with --without-staging: why")
        stage_parser = commands.add_parser("stage", help="put a release on the VPS for the staging stack, current untouched")
        stage_parser.add_argument("--build", default=DEFAULT_BUILD, help="client web-mobile build directory")
        stage_parser.add_argument("--build-info", help="build-info.json (default: <build>/build-info.json)")
        stage_parser.add_argument("--keep", type=int, default=DEFAULT_KEEP, help="staged release dirs kept on the VPS")
        for name, helptext in (("rollback", "switch back to what was live before the current activation"),
                               ("status", "show the current release and the store")):
            commands.add_parser(name, help=helptext)
        for sub in commands.choices.values():
            sub.add_argument("--host", default=DEFAULT_HOST, help="ssh host alias (default %(default)s)")
            sub.add_argument("--store", help="store directory on the VPS (default: Sunwin's, %s)" % DEFAULT_STORE)
        for name in ("publish", "rollback", "status"):  # a portal has no staging stack: no stage
            commands.choices[name].add_argument(
                "--portal", help="a portal's client: its own store (%s), no staging gate" % (PORTAL_STORE % "<portal>"))
        arguments = parser.parse_args(argv)
        resolve_target(arguments)
        return {"publish": publish, "stage": stage, "rollback": rollback, "status": status}[arguments.command](arguments)
    except ReleaseError as error:
        print("FAIL: %s" % error, file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
