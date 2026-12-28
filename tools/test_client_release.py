"""Tests of tools/client_release.py — standard library only, no network.

  python -m unittest discover -s tools -p "test_*.py" -v

The generator tests run anywhere (Windows workstation included). The store tests need POSIX (hard links, symlinks,
flock) and run in CI on the VPS (deploy/scripts/ci.sh); on Windows they are skipped and say so.
"""
import contextlib
import hashlib
import io
import json
import os
import pathlib
import posixpath
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
import zlib

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import client_release as cr  # noqa: E402
import client_subasset_names as names  # noqa: E402

REPOSITORY = pathlib.Path(__file__).resolve().parent.parent
CADDYFILE = REPOSITORY / "deploy" / "caddy" / "Caddyfile"
PORTAL_CADDYFILE = REPOSITORY / "deploy" / "portal" / "Caddyfile"
DEPLOY_CLIENT = REPOSITORY / "deploy" / "client"
REAL_BUILD = pathlib.Path(cr.DEFAULT_BUILD)
CLIENT_FIXTURE = pathlib.Path("C:/Sunwin/Client/_TAI_LIEU/mock/tro_choi_san_co.json")
# sha256 of Client/_TAI_LIEU/mock/tro_choi_san_co.json at client commit c00cd275 (Rong Ho at gid 507), copied byte for byte.
AVAILABLE_GAMES_SHA256 = "26e8c4ff52867bde7a64b71fe62875332b26e4e36521b61b88722cb9936461a0"

GOOD_ENDPOINTS = {"web_config_1": "cau-hinh/swebv363.json", "api100": "/api100", "theo_doi": "", "other": "kept"}
GAME = {"gameID": 1, "prefabName": "data/prefabs/ico_TLMN", "position": 3, "type": 2, "isEnable": True}


def write(path, data):
    path = pathlib.Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data if isinstance(data, bytes) else data.encode("utf-8"))


def make_build(root, endpoints=None, extra=None):
    """A miniature Cocos web-mobile build with md5Cache names, laid out like Client/build/web-mobile."""
    bundles = {"internal": ("ea747", []), "main": ("aac1e", ["internal"]),
               "base": ("31f1f", ["internal", "main"]), "lobby": ("d0612", ["base", "internal", "main"])}
    write(os.path.join(root, "src", "settings.69b1d.json"),
          json.dumps({"assets": {"bundleVers": {name: version for name, (version, _) in bundles.items()}}}))
    for name, (version, deps) in bundles.items():
        write(os.path.join(root, "assets", name, "config.%s.json" % version), json.dumps({"name": name, "deps": deps}))
        write(os.path.join(root, "assets", name, "index.%s.js" % version), "// %s" % name)
        write(os.path.join(root, "assets", name, "import", "0f", "0fb6bc546.f22e0.json"), "[1]")
    write(os.path.join(root, "assets", "base", "native", "6f", "6f3a9339.f2379", "font.ttf"), b"\x00\x01")
    write_avatars(root, bundles["base"][0])
    write(os.path.join(root, "index.html"), "<!doctype html>")
    write(os.path.join(root, "index.ba5de.js"), "System.register([], 0);")
    write(os.path.join(root, "cocos-js", "cc.2012a.js"), "/* engine */")
    write(os.path.join(root, "src", "system.bundle.692e9.js"), "/* systemjs */")
    write(os.path.join(root, "lib", "howler.min.js"), "/* not hashed, served no-cache */")
    write(os.path.join(root, "endpoints.json"), json.dumps(GOOD_ENDPOINTS if endpoints is None else endpoints))
    write(os.path.join(root, "build-info.json"), json.dumps({"clientCommit": "0123abc"}))
    for path, data in (extra or {}).items():
        write(os.path.join(root, path), data)


PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"


def avatar_uuid(number):
    return "aaaaaaaa-0000-4000-8000-%012d" % number


def write_avatars(root, version, numbers=range(1, 21)):
    """The base bundle's avatars as a real build has them: a config entry (path, cc.ImageAsset), a uuid, a native
    version, and native/<first 2>/<uuid>.<md5>.png. Rewrites the base config with them."""
    paths, uuids, natives = {}, [], []
    for index, number in enumerate(numbers):
        uuids.append(avatar_uuid(number))
        paths[str(index)] = ["data/sprites/avatar/avatar_%02d" % number, 0]
        natives += [index, "%05x" % number]
        # A sub-asset of the same name must not count: only the image itself is published.
        paths[str(1000 + index)] = ["data/sprites/avatar/avatar_%02d/spriteFrame" % number, 1, 1]
        write(os.path.join(root, "assets", "base", "native", uuids[-1][:2], "%s.%05x.png" % (uuids[-1], number)),
              PNG_SIGNATURE + b"avatar %02d" % number)
    write(os.path.join(root, "assets", "base", "config.%s.json" % version),
          json.dumps({"name": "base", "deps": ["internal", "main"], "types": ["cc.ImageAsset", "cc.SpriteFrame"],
                      "uuids": uuids, "paths": paths, "versions": {"native": natives, "import": []}}))


class TempDir(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="client-release-test-")

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)


class BundleConfigTests(TempDir):
    def test_golden_text(self):
        make_build(self.tmp)
        self.assertEqual(
            b'{"base":{"md5":"593616de15330c0fb2d55e55410bf994","version":"31f1f","deps":["internal","main"]},'
            b'"lobby":{"md5":"d8671d1cb097a3bd26b2344ee25a0562","version":"d0612","deps":["base","internal","main"]}}',
            cr.generate_bundle_config(self.tmp))

    def test_bundles_the_engine_loads_itself_are_left_out(self):
        make_build(self.tmp)
        config = json.loads(cr.generate_bundle_config(self.tmp))
        self.assertEqual(["base", "lobby"], sorted(config))

    def test_exactly_one_settings_file(self):
        make_build(self.tmp)
        write(os.path.join(self.tmp, "src", "settings.aaaaa.json"), "{}")
        with self.assertRaisesRegex(cr.ReleaseError, "exactly one src/settings"):
            cr.generate_bundle_config(self.tmp)
        shutil.rmtree(os.path.join(self.tmp, "src"))
        with self.assertRaisesRegex(cr.ReleaseError, "no src/"):
            cr.generate_bundle_config(self.tmp)

    def test_a_bundle_without_its_config_is_refused(self):
        make_build(self.tmp)
        os.remove(os.path.join(self.tmp, "assets", "lobby", "config.d0612.json"))
        with self.assertRaisesRegex(cr.ReleaseError, "lobby: assets/lobby/config.d0612.json is missing"):
            cr.generate_bundle_config(self.tmp)

    def test_an_empty_version_is_refused(self):
        make_build(self.tmp)
        write(os.path.join(self.tmp, "src", "settings.69b1d.json"),
              json.dumps({"assets": {"bundleVers": {"base": ""}}}))
        with self.assertRaisesRegex(cr.ReleaseError, "base has no version"):
            cr.generate_bundle_config(self.tmp)

    def test_base_is_required(self):
        make_build(self.tmp)
        write(os.path.join(self.tmp, "src", "settings.69b1d.json"),
              json.dumps({"assets": {"bundleVers": {"lobby": "d0612"}}}))
        with self.assertRaisesRegex(cr.ReleaseError, "no 'base' bundle"):
            cr.generate_bundle_config(self.tmp)

    def test_bundle_names_the_rewrite_cannot_route_are_refused(self):
        make_build(self.tmp)
        write(os.path.join(self.tmp, "src", "settings.69b1d.json"),
              json.dumps({"assets": {"bundleVers": {"base": "31f1f", "a.b": "12345"}}}))
        with self.assertRaisesRegex(cr.ReleaseError, "outside"):
            cr.generate_bundle_config(self.tmp)


class CaddyAgreementTests(TempDir):
    """The release tool and deploy/caddy/Caddyfile must agree, or a bundle URL 404s / a stale file is cached."""

    @staticmethod
    def caddy_regex(name):
        for line in CADDYFILE.read_text(encoding="utf-8").splitlines():
            parts = line.split()
            if len(parts) == 4 and parts[0] == "@" + name and parts[1] == "path_regexp" and parts[2] == name:
                return parts[3]
        raise AssertionError("no '@%s path_regexp %s <regex>' line in the Caddyfile" % (name, name))

    def test_the_regexes_are_the_caddyfile_ones(self):
        self.assertEqual(self.caddy_regex("bundleFile"), cr.CADDY_BUNDLE_FILE_RE)
        self.assertEqual(self.caddy_regex("hashed"), cr.CADDY_HASHED_RE)

    def test_every_bundle_url_the_client_builds_is_rewritten_to_a_file_of_the_build(self):
        make_build(self.tmp)
        config = json.loads(cr.generate_bundle_config(self.tmp))
        rewrite = re.compile(self.caddy_regex("bundleFile"))
        checked = 0
        for name, entry in config.items():
            base = "./rs/"  # rs_domain of the web config template
            urls = [
                base + "bundles/" + name + "-" + entry["md5"],    # BundleManager.ts:1526-1533
                base + "/bundles/" + name + "-" + entry["md5"],   # WebDownloadingView.ts:326 (double slash)
            ]
            for url in urls:
                for leaf in ("config.%s.json" % entry["version"], "index.%s.js" % entry["version"]):
                    # The page is "/"; Caddy matches the cleaned path (merged slashes, dot segments resolved).
                    path = posixpath.normpath("/" + url[2:] + "/" + leaf)
                    match = rewrite.match(path)
                    self.assertIsNotNone(match, path)
                    target = os.path.join(self.tmp, "assets", match.group(1), *match.group(2).split("/"))
                    self.assertTrue(os.path.isfile(target), "%s -> %s" % (path, target))
                    checked += 1
        self.assertEqual(8, checked)  # 2 bundles x 2 URL forms x 2 files: the loop really ran

    def test_the_generated_files_are_not_on_immutable_paths(self):
        hashed = re.compile(self.caddy_regex("hashed"))
        for path in (cr.WEB_CONFIG_PATH, cr.BUNDLE_CONFIG_PATH, cr.DEFAULT_BANNER_PATH, "index.html", "endpoints.json"):
            self.assertIsNone(hashed.search("/" + path), path)

    def test_the_portal_door_caches_no_release_file_so_portal_mode_keeps_no_immutable_paths(self):
        # A portal's release passes immutable=None (server_main): no guard on paths, because its door serves every file "no-cache".
        # A door that cached a file for good would need that guard back (Sunwin's CADDY_HASHED_RE and immutable-paths.json).
        text = PORTAL_CADDYFILE.read_text(encoding="utf-8")
        cache_lines = [line.split(None, 2) for line in text.splitlines() if "Cache-Control" in line]
        self.assertEqual([["header", "Cache-Control", '"no-cache"']], cache_lines)  # the release's one cache header: it was read
        self.assertNotIn("immutable", text.lower())
        self.assertNotIn("max-age", text.lower().replace('strict-transport-security "max-age=31536000"', ""))


class WebConfigTests(unittest.TestCase):
    def template(self):
        return (DEPLOY_CLIENT / "swebv363.template.json").read_bytes()

    def games(self, games):
        return json.dumps({"_mock": "provenance note", "availableGames": games}).encode("utf-8")

    def generate(self, template=None, games=None):
        return cr.generate_web_config(template if template is not None else self.template(),
                                      self.games([GAME] if games is None else games))

    def test_golden_text(self):
        self.assertEqual(
            '{"status":0,"rs_domain":"./rs/","host_domain":"./gw/","lp_domain":"/","tracking_url":"",'
            '"availableGames":[{"gameID":1,"prefabName":"data/prefabs/ico_TLMN","position":3,"type":2,"isEnable":true}],'
            '"loginConfig":{"sun.win":{"authorizationEndpoint":"./gw/gw/auth/authorize",'
            '"tokenEndpoint":"./gw/gw/auth/token"}}}'.encode("utf-8"),
            self.generate())

    def test_the_real_template_and_games_are_accepted(self):
        config = json.loads(cr.generate_web_config(self.template(), (DEPLOY_CLIENT / "available-games.json").read_bytes()))
        self.assertEqual(73, len(config["availableGames"]))
        self.assertNotIn("://", json.dumps(config))

    def mutated(self, **changes):
        template = json.loads(self.template())
        for key, value in changes.items():
            if value is KeyError:
                del template[key]
            else:
                template[key] = value
        return json.dumps(template).encode("utf-8")

    def test_rs_domain_must_be_relative_with_a_trailing_slash(self):
        for bad in ("./rs", "rs/", "/rs/", None):
            with self.assertRaisesRegex(cr.ReleaseError, "rs_domain"):
                self.generate(template=self.mutated(rs_domain=bad))

    def test_host_domain_needs_its_trailing_slash(self):
        with self.assertRaisesRegex(cr.ReleaseError, "host_domain"):
            self.generate(template=self.mutated(host_domain="./gw"))

    def test_lp_domain_must_be_a_string(self):
        for bad in (KeyError, None, 1):
            with self.assertRaisesRegex(cr.ReleaseError, "lp_domain"):
                self.generate(template=self.mutated(lp_domain=bad))

    def test_tracking_stays_off(self):
        with self.assertRaisesRegex(cr.ReleaseError, "tracking_url"):
            self.generate(template=self.mutated(tracking_url="./gw/tracking"))

    def test_login_config_keeps_the_sun_win_key(self):
        for bad in ({"sun_win": {}}, {}, KeyError):
            with self.assertRaisesRegex(cr.ReleaseError, "sun.win"):
                self.generate(template=self.mutated(loginConfig=bad))

    def test_absolute_urls_are_refused(self):
        with self.assertRaisesRegex(cr.ReleaseError, "relative URLs only"):
            self.generate(template=self.mutated(lp_domain="https://varder4.online/"))

    def test_available_games_rules(self):
        cases = [
            ([], "non-empty"),
            ([dict(GAME, position=2)], "position >= 3"),
            ([dict(GAME, isEnable=False), dict(GAME, position=1)], "position >= 3"),
            ([dict(GAME, position="3")], "position must be int"),
            ([dict(GAME, isEnable=1)], "isEnable must be bool"),
            ([dict(GAME, gameID=True)], "gameID must be int"),
            ([dict(GAME, prefabName="https://x/ico")], "URLs"),
        ]
        for games, reason in cases:
            with self.assertRaisesRegex(cr.ReleaseError, re.escape(reason)):
                self.generate(games=games)

    def test_available_games_is_a_byte_copy_of_the_client_fixture(self):
        data = (DEPLOY_CLIENT / "available-games.json").read_bytes()
        self.assertEqual(AVAILABLE_GAMES_SHA256, hashlib.sha256(data).hexdigest())
        if CLIENT_FIXTURE.is_file():
            self.assertEqual(CLIENT_FIXTURE.read_bytes(), data)


class PlaceholderTests(unittest.TestCase):
    def test_is_a_valid_png_of_the_mock_size_and_colour(self):
        data = cr.placeholder_png()
        self.assertEqual(b"\x89PNG\r\n\x1a\n", data[:8])
        offset, chunks = 8, []
        while offset < len(data):
            length, kind = struct.unpack(">I4s", data[offset:offset + 8])
            body = data[offset + 8:offset + 8 + length]
            (crc,) = struct.unpack(">I", data[offset + 8 + length:offset + 12 + length])
            self.assertEqual(zlib.crc32(kind + body) & 0xFFFFFFFF, crc, kind)
            chunks.append((kind, body))
            offset += 12 + length
        self.assertEqual([b"IHDR", b"IDAT", b"IEND"], [kind for kind, _ in chunks])
        self.assertEqual((64, 32, 8, 2), struct.unpack(">IIBB", chunks[0][1][:10]))
        self.assertEqual((b"\x00" + bytes((40, 40, 48)) * 64) * 32, zlib.decompress(chunks[1][1]))
        self.assertEqual(data, cr.placeholder_png())


class AvatarTests(TempDir):
    def test_a_compressed_uuid_of_the_real_build_decompresses_to_its_native_file_name(self):
        # avatar_01 of the base bundle: config uuid -> native/3f/3fc62673-b08c-45d8-ace6-2d1079ebeaeb.1c3a0.png.
        self.assertEqual(cr.decompress_uuid("3fxiZzsIxF2KzmLRB56+rr"), "3fc62673-b08c-45d8-ace6-2d1079ebeaeb")
        self.assertEqual(cr.decompress_uuid(avatar_uuid(7)), avatar_uuid(7))
        for bad in ("3fxiZzsIxF2KzmLRB56+r", "zzxiZzsIxF2KzmLRB56+rr", "3fxiZzsIxF2KzmLRB56+r!"):
            with self.assertRaises(cr.ReleaseError):
                cr.decompress_uuid(bad)

    def test_the_twenty_avatars_are_published_byte_for_byte_at_their_stable_paths(self):
        make_build(self.tmp)
        avatars = cr.generate_avatars(self.tmp)
        self.assertEqual(sorted(avatars), ["rs/static/avatar/avatar_%02d.png" % n for n in range(1, 21)])
        self.assertEqual(avatars["rs/static/avatar/avatar_07.png"], PNG_SIGNATURE + b"avatar 07")

    def test_a_missing_avatar_or_file_is_refused(self):
        make_build(self.tmp)
        write_avatars(self.tmp, "31f1f", numbers=range(1, 20))
        with self.assertRaises(cr.ReleaseError):
            cr.generate_avatars(self.tmp)
        make_build(self.tmp)
        os.remove(os.path.join(self.tmp, "assets", "base", "native", "aa", "%s.%05x.png" % (avatar_uuid(3), 3)))
        with self.assertRaises(cr.ReleaseError):
            cr.generate_avatars(self.tmp)

    @unittest.skipUnless((REAL_BUILD / "build-info.json").is_file(),
                         "no finished client build on this machine (Client/tools/build-web.ps1 writes build-info.json last)")
    def test_the_real_build_yields_twenty_png_avatars(self):
        avatars = cr.generate_avatars(str(REAL_BUILD))
        self.assertEqual(len(avatars), 20)
        self.assertTrue(all(data.startswith(PNG_SIGNATURE) for data in avatars.values()))


class EndpointsTests(unittest.TestCase):
    def check(self, **changes):
        endpoints = dict(GOOD_ENDPOINTS, **changes)
        cr.check_endpoints(json.dumps(endpoints).encode("utf-8"))

    def test_the_server_layout_values_pass(self):
        self.check()

    def test_web_config_must_be_the_generated_path(self):
        with self.assertRaisesRegex(cr.ReleaseError, "web_config_1"):
            self.check(web_config_1="cau-hinh/other.json")

    def test_api100_must_stay_on_this_origin(self):
        for bad in ("", None, "https://api100.example", "/api100/"):
            with self.assertRaisesRegex(cr.ReleaseError, "api100"):
                self.check(api100=bad)

    def test_tracking_must_be_off(self):
        with self.assertRaisesRegex(cr.ReleaseError, "theo_doi"):
            self.check(theo_doi="https://tracking.example/")


class HashedLayoutTests(unittest.TestCase):
    def test_md5cache_names_pass(self):
        cr.check_hashed_layout([
            "assets/aviator/config.7921c.json", "assets/aviator/import/02/02ce6562.3abe3.cconb",
            "assets/cc-common/native/6f/6f3a9339-d396.f2379/fontNotification.ttf",
            "cocos-js/bullet.cocos-5b42d6f1.js", "cocos-js/assets/bullet.wasm-c98527b6.wasm",
            "src/settings.69b1d.json", "index.ba5de.js", "style.3c663.css",
            "index.html", "lib/howler.min.js", "fav_icons/icon-16x16.png", "rs/bundles/bundle_config.json"])

    def test_the_shell_files_vo_trang_goc_rewrites_are_not_immutable(self):
        # vo-trang-goc overwrites application.<hash>.js and style.<hash>.css after Cocos named them: measured on the
        # P2 build, their tags are not their md5. They are revalidated (no-cache), so they may change under one name.
        entries = [(p, "0" * 64, 1) for p in ("application.75c3f.js", "style.3c663.css", "index.5dc7d.js",
                                              "assets/base/config.31e6a.json")]
        self.assertEqual({"index.5dc7d.js", "assets/base/config.31e6a.json"}, set(cr.immutable_paths(entries)))

    def test_an_immutable_path_may_never_change_content(self):
        a, b = "a" * 64, "b" * 64
        history = {"assets/base/config.31e6a.json": a}
        cr.check_immutable_history(history, [("assets/base/config.31e6a.json", a, 1), ("index.5dc7d.js", b, 1)])
        cr.check_immutable_history(history, [("application.75c3f.js", b, 1)])
        with self.assertRaisesRegex(cr.ReleaseError, "1 immutable path.*assets/base/config.31e6a.json"):
            cr.check_immutable_history(history, [("assets/base/config.31e6a.json", b, 1)])

    def test_an_unhashed_file_on_an_immutable_path_is_refused(self):
        for path in ("assets/main/config.json", "assets/lobby/native/ab/abcdef.png", "src/settings.json",
                     "cocos-js/cc.js"):
            with self.assertRaisesRegex(cr.ReleaseError, "without a content hash"):
                cr.check_hashed_layout(["index.html", path])


class PathTests(unittest.TestCase):
    def test_unsafe_paths_are_refused(self):
        for bad in ("", "/etc/passwd", "a/../b", "a//b", "./a", "a\\b", "a\nb", "a\tb", "a/\x7f"):
            with self.assertRaises(cr.ReleaseError, msg=repr(bad)):
                cr.validate_release_path(bad)

    def test_store_paths_are_checked(self):
        cr.checked_store("/srv/client")
        for bad in ("srv/client", "/srv/client; rm -rf /", "/srv/../etc", "/srv/client name"):
            with self.assertRaises(cr.ReleaseError, msg=bad):
                cr.checked_store(bad)


class ReleaseTests(TempDir):
    def build(self, **kwargs):
        os.makedirs(os.path.join(self.tmp, "build"), exist_ok=True)
        make_build(os.path.join(self.tmp, "build"), **kwargs)
        return cr.build_release(os.path.join(self.tmp, "build"))

    def test_a_release_has_the_build_and_the_generated_files(self):
        release = self.build()
        paths = [path for path, _, _ in release.entries]
        self.assertEqual(sorted(paths), paths)
        for path in (cr.WEB_CONFIG_PATH, cr.BUNDLE_CONFIG_PATH, cr.DEFAULT_BANNER_PATH, "index.html",
                     "endpoints.json", "build-info.json", "assets/base/config.31f1f.json"):
            self.assertIn(path, paths)
        manifest = json.loads(release.manifest)
        self.assertEqual({"clientCommit": "0123abc"}, manifest["buildInfo"])
        self.assertEqual([list(e) for e in release.entries], manifest["files"])
        for path, sha, size in release.entries:
            source = release.sources[sha]
            data = source if isinstance(source, bytes) else pathlib.Path(source).read_bytes()
            self.assertEqual((sha, size), (hashlib.sha256(data).hexdigest(), len(data)), path)

    def test_the_release_id_is_the_manifest_hash_and_is_deterministic(self):
        first = self.build()
        self.assertEqual(hashlib.sha256(first.manifest).hexdigest()[:16], first.id)
        again = cr.build_release(os.path.join(self.tmp, "build"))
        self.assertEqual(first.id, again.id)
        write(os.path.join(self.tmp, "build", "lib", "howler.min.js"), "/* one byte changed! */")
        self.assertNotEqual(first.id, cr.build_release(os.path.join(self.tmp, "build")).id)

    def test_identical_contents_are_one_object(self):
        release = self.build(extra={"a/copy1.txt": "same", "a/copy2.txt": "same"})
        shas = [sha for path, sha, _ in release.entries if path.startswith("a/")]
        self.assertEqual(1, len(set(shas)))
        self.assertEqual(len({sha for _, sha, _ in release.entries}), len(release.sources))

    def test_the_build_may_not_carry_server_owned_paths(self):
        for path in (cr.WEB_CONFIG_PATH, "rs/static/x.png"):
            shutil.rmtree(os.path.join(self.tmp, "build"), ignore_errors=True)
            with self.assertRaisesRegex(cr.ReleaseError, "server layout owns"):
                self.build(extra={path: "x"})

    def test_a_build_with_the_wrong_endpoints_is_refused(self):
        with self.assertRaisesRegex(cr.ReleaseError, "api100"):
            self.build(endpoints=dict(GOOD_ENDPOINTS, api100=""))

    def test_build_info_is_required(self):
        os.makedirs(os.path.join(self.tmp, "build"))
        make_build(os.path.join(self.tmp, "build"))
        os.remove(os.path.join(self.tmp, "build", "build-info.json"))
        with self.assertRaisesRegex(cr.ReleaseError, "build-info.json not found"):
            cr.build_release(os.path.join(self.tmp, "build"))

    def test_a_build_without_md5cache_is_refused(self):
        with self.assertRaisesRegex(cr.ReleaseError, "without a content hash"):
            self.build(extra={"assets/lobby/native/ab/plain.png": b"png"})


class WithoutStagingTests(unittest.TestCase):
    """publish --without-staging: the owner's word in place of a staging PASS, never without who and why."""

    @staticmethod
    def arguments(**values):
        return type("Arguments", (), dict({"without_staging": False, "by": None, "note": None}, **values))()

    def test_no_flag_is_the_gate(self):
        self.assertIsNone(cr.without_staging_of(self.arguments(by="owner", note="why")))

    def test_the_flag_takes_who_and_why_as_one_line_each(self):
        self.assertEqual(("owner", "patch #8"), cr.without_staging_of(self.arguments(without_staging=True, by=" owner ", note="patch #8")))
        for by, note in ((None, "why"), ("owner", None), ("", "why"), ("owner", "a\nb"), ("x" * 201, "why"), ("owner", "y" * 201)):
            with self.subTest(by=by, note=note), self.assertRaisesRegex(cr.ReleaseError, "--without-staging needs"):
                cr.without_staging_of(self.arguments(without_staging=True, by=by, note=note))


@unittest.skipUnless((REAL_BUILD / "build-info.json").is_file(),
                     "no finished client build on this machine (Client/tools/build-web.ps1 writes build-info.json last)")
class RealBuildTests(unittest.TestCase):
    """The generators against Client/build/web-mobile (no hashing of the 1.6 GB tree)."""

    def test_bundle_config_of_the_real_build(self):
        config = json.loads(cr.generate_bundle_config(str(REAL_BUILD)))
        self.assertIn("base", config)
        self.assertIn("lobby", config)
        self.assertNotIn("main", config)
        self.assertNotIn("internal", config)
        self.assertGreaterEqual(len(config), 90)

    def test_hashed_layout_of_the_real_build(self):
        paths = cr.scan_build(str(REAL_BUILD))
        self.assertGreater(len(paths), 20000)
        cr.check_hashed_layout(paths)


@unittest.skipUnless(os.name == "posix", "the store's server half is the VPS's own code: it locks with fcntl.flock, switches `current` by "
                                         "renaming one symbolic link over another and keeps POSIX file modes: Windows has none of the three")
class StoreTests(TempDir):
    """The server half against a real directory tree, as the VPS runs it (minus ssh and tar)."""

    def setUp(self):
        super().setUp()
        self.root = os.path.join(self.tmp, "store")
        for name in ("objects", "releases", "manifests", "incoming"):
            os.makedirs(os.path.join(self.root, name))
        self.store = cr.Store(self.root)

    def release(self, files, info=None):
        entries, sources = [], {}
        for path, data in sorted(files.items()):
            sha = hashlib.sha256(data).hexdigest()
            entries.append((path, sha, len(data)))
            sources[sha] = data
        return cr.Release(info or {"n": len(files)}, entries, sources)

    def upload(self, release, only=None):
        """What `tar -x` leaves in incoming/<token>/."""
        token = "%s-%s" % (release.id, "0123abcd")
        incoming = os.path.join(self.root, "incoming", token)
        write(os.path.join(incoming, "manifest.json"), release.manifest)
        present = set(os.listdir(os.path.join(self.root, "objects")))
        for sha, data in release.sources.items():
            if sha not in present and (only is None or sha in only):
                write(os.path.join(incoming, "objects", sha), data)
        return token

    def publish(self, release, keep=5):
        with contextlib.redirect_stdout(io.StringIO()):
            cr.server_activate(self.store, self.upload(release), release.id, keep)

    def stage(self, release, keep=5):
        with contextlib.redirect_stdout(io.StringIO()):
            cr.server_activate(self.store, self.upload(release), release.id, keep, stage=True)

    def rollback(self):
        with contextlib.redirect_stdout(io.StringIO()):
            cr.server_rollback(self.store)

    def served(self, path):
        return pathlib.Path(self.root, "current", path).read_bytes()

    def test_publish_builds_hard_links_and_switches_current(self):
        release = self.release({"index.html": b"v1", "a/b.txt": b"shared"})
        self.publish(release)
        self.assertEqual("releases/" + release.id, os.readlink(os.path.join(self.root, "current")))
        self.assertEqual(b"v1", self.served("index.html"))
        for path, sha, _ in release.entries:
            linked = os.stat(os.path.join(self.root, "releases", release.id, path))
            self.assertEqual(os.stat(os.path.join(self.root, "objects", sha)).st_ino, linked.st_ino)
            self.assertEqual(0o444, stat_mode(os.path.join(self.root, "objects", sha)))
        self.assertTrue(os.path.isfile(os.path.join(self.root, "manifests", release.id + ".json")))
        self.assertEqual([], os.listdir(os.path.join(self.root, "incoming")))
        self.assertEqual([release.id], self.store.activation_stack())

    def test_a_second_release_reuses_the_objects_it_shares(self):
        first = self.release({"index.html": b"v1", "big.bin": b"x" * 1000})
        self.publish(first)
        second = self.release({"index.html": b"v2", "big.bin": b"x" * 1000})
        token = self.upload(second)
        self.assertEqual(["manifest.json", "objects"], sorted(os.listdir(os.path.join(self.root, "incoming", token))))
        self.assertEqual(1, len(os.listdir(os.path.join(self.root, "incoming", token, "objects"))))
        with contextlib.redirect_stdout(io.StringIO()):
            cr.server_activate(self.store, token, second.id, 5)
        self.assertEqual(b"v2", self.served("index.html"))
        self.assertEqual(3, len(os.listdir(os.path.join(self.root, "objects"))))

    def test_prune_keeps_the_newest_releases_and_collects_unreferenced_objects(self):
        releases = [self.release({"index.html": ("v%d" % i).encode()}) for i in range(4)]
        for release in releases:
            self.publish(release, keep=2)
        self.assertEqual(sorted(r.id for r in releases[-2:]), sorted(os.listdir(os.path.join(self.root, "releases"))))
        self.assertEqual(sorted(r.id + ".json" for r in releases[-2:]),
                         sorted(os.listdir(os.path.join(self.root, "manifests"))))
        self.assertEqual(sorted(r.entries[0][1] for r in releases[-2:]),
                         sorted(os.listdir(os.path.join(self.root, "objects"))))

    def test_an_immutable_path_that_changes_content_is_refused_even_after_its_release_was_pruned(self):
        first = self.release({"index.html": b"v1", "assets/base/config.31e6a.json": b"old"})
        self.publish(first, keep=1)
        for i in range(3):  # prunes `first` and its manifest
            self.publish(self.release({"index.html": ("v%d" % (i + 2)).encode()}), keep=1)
        self.assertNotIn(first.id, os.listdir(os.path.join(self.root, "releases")))
        live = os.readlink(os.path.join(self.root, "current"))
        changed = self.release({"index.html": b"v9", "assets/base/config.31e6a.json": b"new"})
        with self.assertRaisesRegex(cr.ReleaseError, "immutable path.*assets/base/config.31e6a.json"):
            self.publish(changed)
        self.assertEqual(live, os.readlink(os.path.join(self.root, "current")))
        # The same name with the SAME content, and a revalidated shell file with new content, are fine.
        self.publish(self.release({"index.html": b"v10", "assets/base/config.31e6a.json": b"old",
                                   "application.75c3f.js": b"shell v2"}))
        self.assertEqual(b"old", self.served("assets/base/config.31e6a.json"))

    def test_rollback_pops_back_to_what_was_live_before(self):
        a, b, c = (self.release({"index.html": v}) for v in (b"a", b"b", b"c"))
        for release in (a, b, c):
            self.publish(release)
        self.rollback()
        self.assertEqual(b"b", self.served("index.html"))
        d = self.release({"index.html": b"d"})
        self.publish(d)
        self.assertTrue(os.path.isdir(os.path.join(self.root, "releases", c.id)), "c is among the 5 latest published")
        self.rollback()
        self.assertEqual(b"b", self.served("index.html"), "rollback after a rollback+publish returns to b, not c")
        self.rollback()
        self.assertEqual(b"a", self.served("index.html"))
        with self.assertRaisesRegex(cr.ReleaseError, "nothing to roll back to"):
            self.rollback()
        self.assertEqual([a.id], self.store.activation_stack())

    def test_rollback_to_a_pruned_release_is_refused(self):
        releases = [self.release({"index.html": ("v%d" % i).encode()}) for i in range(3)]
        for release in releases:
            self.publish(release, keep=1)
        with self.assertRaisesRegex(cr.ReleaseError, "was pruned"):
            self.rollback()
        self.assertEqual(b"v2", self.served("index.html"))

    def test_republishing_the_current_release_changes_nothing(self):
        first, second = self.release({"index.html": b"first"}), self.release({"index.html": b"second"})
        self.publish(first)
        self.publish(second)
        self.publish(second)
        self.assertEqual([first.id, second.id], self.store.activation_stack())
        self.rollback()
        self.assertEqual(b"first", self.served("index.html"), "one rollback goes back to first, not to second again")

    def test_republishing_an_older_release_is_a_new_activation(self):
        first, second = self.release({"index.html": b"first"}), self.release({"index.html": b"second"})
        for release in (first, second, first):
            self.publish(release)
        self.assertEqual(b"first", self.served("index.html"))
        self.rollback()
        self.assertEqual(b"second", self.served("index.html"), "back to what was live before the re-publish")

    def test_a_corrupted_upload_is_refused_and_nothing_switches(self):
        good = self.release({"index.html": b"good"})
        self.publish(good)
        bad = self.release({"index.html": b"new"})
        token = self.upload(bad)
        sha = bad.entries[0][1]
        pathlib.Path(self.root, "incoming", token, "objects", sha).write_bytes(b"tampered")
        with self.assertRaisesRegex(cr.ReleaseError, "corrupted"):
            cr.server_activate(self.store, token, bad.id, 5)
        self.assertEqual(b"good", self.served("index.html"))
        self.assertFalse(os.path.exists(os.path.join(self.root, "objects", sha)))

    def test_a_manifest_that_does_not_hash_to_the_id_is_refused(self):
        release = self.release({"index.html": b"x"})
        token = self.upload(release)
        claimed = "0" * 16
        os.rename(os.path.join(self.root, "incoming", token),
                  os.path.join(self.root, "incoming", token.replace(release.id, claimed)))
        with self.assertRaisesRegex(cr.ReleaseError, "does not hash"):
            cr.server_activate(self.store, token.replace(release.id, claimed), claimed, 5)
        with self.assertRaisesRegex(cr.ReleaseError, "invalid upload token"):
            cr.server_activate(self.store, token, "f" * 16, 5)
        with self.assertRaisesRegex(cr.ReleaseError, "no upload"):
            cr.server_activate(self.store, token, release.id, 5)
        self.assertFalse(os.path.exists(os.path.join(self.root, "current")))

    def test_missing_objects_are_refused(self):
        release = self.release({"index.html": b"x", "b.txt": b"y"})
        token = self.upload(release, only={release.entries[0][1]})
        with self.assertRaisesRegex(cr.ReleaseError, "missing from the store"):
            cr.server_activate(self.store, token, release.id, 5)
        self.assertFalse(os.path.exists(os.path.join(self.root, "current")))

    def test_an_altered_release_tree_is_detected(self):
        release = self.release({"index.html": b"x"})
        self.publish(release)
        write(os.path.join(self.root, "releases", release.id, "extra.html"), "planted")
        with self.assertRaisesRegex(cr.ReleaseError, "1 unexpected"):
            self.publish(release)

    def test_uploads_left_by_an_interrupted_publish_are_removed_after_a_day(self):
        old = os.path.join(self.root, "incoming", "0123456789abcdef-00000000")
        recent = os.path.join(self.root, "incoming", "fedcba9876543210-00000000")
        for directory in (old, recent):
            write(os.path.join(directory, "objects", "x"), "partial")
        day_ago = os.path.getmtime(old) - 2 * 86400
        os.utime(old, (day_ago, day_ago))
        self.publish(self.release({"index.html": b"x"}))
        self.assertFalse(os.path.exists(old))
        self.assertTrue(os.path.exists(recent), "an upload in progress is left alone")

    def test_a_staged_release_is_built_and_kept_and_the_site_still_serves_the_current_one(self):
        live, staged = self.release({"index.html": b"live"}), self.release({"index.html": b"candidate"})
        self.publish(live)
        self.stage(staged)
        self.assertEqual(b"live", self.served("index.html"))
        self.assertEqual(b"candidate", pathlib.Path(self.root, "releases", staged.id, "index.html").read_bytes())
        self.assertEqual([live.id], self.store.activation_stack(), "a staging is no activation: rollback ignores it")
        self.assertEqual([staged.id], self.store.stagings())

    def test_pruning_keeps_the_newest_staged_releases_and_publishing_one_later_switches_to_it(self):
        staged = self.release({"index.html": b"candidate"})
        self.publish(self.release({"index.html": b"v0"}), keep=1)
        self.stage(staged, keep=1)
        for i in range(3):
            self.publish(self.release({"index.html": ("v%d" % (i + 1)).encode()}), keep=1)
        self.assertIn(staged.id, os.listdir(os.path.join(self.root, "releases")))
        # Published later: an ordinary activation (keep=2 leaves v3 to roll back to).
        self.publish(staged, keep=2)
        self.assertEqual(b"candidate", self.served("index.html"))
        self.rollback()
        self.assertEqual(b"v3", self.served("index.html"))

    def test_staging_checks_the_immutable_paths_but_records_none(self):
        self.publish(self.release({"index.html": b"v1", "assets/base/config.31e6a.json": b"old"}))
        with self.assertRaisesRegex(cr.ReleaseError, "immutable path.*assets/base/config.31e6a.json"):
            self.stage(self.release({"index.html": b"v2", "assets/base/config.31e6a.json": b"new"}))
        # A staged release that was never published leaves no trace a later release must agree with.
        self.stage(self.release({"index.html": b"v3", "assets/base/other.9f1c2.json": b"staged only"}))
        self.publish(self.release({"index.html": b"v4", "assets/base/other.9f1c2.json": b"published"}))
        self.assertEqual(b"published", self.served("assets/base/other.9f1c2.json"))

    def test_the_lock_refuses_a_second_operation(self):
        held = self.store.lock()
        try:
            with self.assertRaisesRegex(cr.ReleaseError, "holds"):
                self.store.lock()
        finally:
            held.close()

    def test_an_uninitialised_store_is_refused(self):
        with self.assertRaisesRegex(cr.ReleaseError, "client-store-init.sh"):
            cr.Store(os.path.join(self.tmp, "nowhere"))

    # The gate (review P4.6 round 1): `current` switches only to a release staged WITH the commit production runs.

    def production(self):
        """A deploy checkout, its staging records, its lock and the record of its commit: the gate of server_main."""
        checkout = os.path.join(self.tmp, "platform")
        os.makedirs(os.path.join(checkout, ".git"), exist_ok=True)
        results = os.path.join(self.tmp, "stage-results")
        os.makedirs(results, exist_ok=True)
        state = os.path.join(self.tmp, "deploy-state")
        return cr.ProductionGate(checkout, results, os.path.join(state, "production.lock"), os.path.join(state, "production.commit"))

    def deploy(self, gate, text):
        """A deploy that went through: tools/vps.sh records its commit, production runs it."""
        commit = hashlib.sha1(text.encode("utf-8")).hexdigest()
        write(gate.record_path, commit + "\n")
        return commit

    def passed(self, gate, commit, release_id, name=None):
        """The record deploy/scripts/stage.sh writes for a pair that passed."""
        write(os.path.join(gate.results, name or "%s.%s.json" % (commit, release_id)),
              '{"commit":"%s","client":"%s","passedAt":"2026-10-08T00:00:00Z","suites":["boot-to-login"]}\n' % (commit, release_id))

    def publish_through(self, gate, release):
        with contextlib.redirect_stdout(io.StringIO()):
            cr.server_activate(self.store, self.upload(release), release.id, 5, gate=gate)

    def test_a_release_goes_live_only_when_it_passed_staging_with_the_commit_production_runs(self):
        gate = self.production()
        commit = self.deploy(gate, "v1")
        staged, unstaged = self.release({"index.html": b"staged"}), self.release({"index.html": b"never staged"})
        self.passed(gate, commit, staged.id)
        self.publish_through(gate, staged)
        self.assertEqual(b"staged", self.served("index.html"))

        with self.assertRaisesRegex(cr.ReleaseError, "never passed staging with it"):
            self.publish_through(gate, unstaged)
        self.assertEqual(b"staged", self.served("index.html"))
        self.assertEqual([staged.id], self.store.activation_stack())

    def test_production_s_copy_of_the_pair_s_record_counts_once_staging_lost_its_own(self):
        # Review P4.6 round 6 (C6-2): an older commit's stage.sh prunes staging's records by count; production keeps a copy
        # of its own commits' (deploy/scripts/production-record.sh), which the gate in bash reads too.
        gate = self.production()
        commit = self.deploy(gate, "v1")
        release = self.release({"index.html": b"copied"})
        write(os.path.join(os.path.dirname(gate.record_path), "records", "%s.%s.json" % (commit, release.id)),
              '{"commit":"%s","client":"%s","passedAt":"2026-10-08T00:00:00Z","suites":["boot-to-login"]}\n' % (commit, release.id))
        self.publish_through(gate, release)
        self.assertEqual(b"copied", self.served("index.html"))

    def test_a_pair_staged_with_another_commit_does_not_count(self):
        gate = self.production()
        old = self.deploy(gate, "v1")
        release = self.release({"index.html": b"x"})
        self.passed(gate, old, release.id)
        self.deploy(gate, "v2")

        with self.assertRaisesRegex(cr.ReleaseError, "never passed staging"):
            self.publish_through(gate, release)
        self.assertFalse(os.path.exists(os.path.join(self.root, "current")))

    def test_a_refused_release_leaves_no_trace_in_the_guard_on_immutable_paths(self):
        gate = self.production()
        self.deploy(gate, "v1")
        refused = self.release({"index.html": b"v1", "assets/base/config.31e6a.json": b"refused"})
        with self.assertRaises(cr.ReleaseError):
            self.publish_through(gate, refused)
        # Had the refused release extended the guard, this content on its path would be refused as a change.
        later = self.release({"index.html": b"v2", "assets/base/config.31e6a.json": b"published"})
        self.passed(gate, gate.commit(), later.id)
        self.publish_through(gate, later)
        self.assertEqual(b"published", self.served("assets/base/config.31e6a.json"))

    def test_a_record_of_before_p46_counts_for_the_client_it_names_and_no_other(self):
        gate = self.production()
        commit = self.deploy(gate, "v1")
        named, other = self.release({"index.html": b"named"}), self.release({"index.html": b"other"})
        self.passed(gate, commit, named.id, name="%s.json" % commit)
        self.publish_through(gate, named)
        with self.assertRaisesRegex(cr.ReleaseError, "never passed staging"):
            self.publish_through(gate, other)

    def test_a_record_that_names_another_pair_proves_nothing(self):
        gate = self.production()
        commit = self.deploy(gate, "v1")
        one, two = self.release({"index.html": b"one"}), self.release({"index.html": b"two"})
        # one's record, under two's name.
        self.passed(gate, commit, one.id, name="%s.%s.json" % (commit, two.id))
        with self.assertRaisesRegex(cr.ReleaseError, "never passed staging"):
            self.publish_through(gate, two)

    def test_a_rollback_goes_only_to_a_release_staged_with_the_commit_production_runs(self):
        gate = self.production()
        first = self.deploy(gate, "v1")
        a, b = self.release({"index.html": b"a"}), self.release({"index.html": b"b"})
        for release in (a, b):
            self.passed(gate, first, release.id)
            self.publish_through(gate, release)
        # A new server, staged with b only: back to a would pair it with a client it never met.
        second = self.deploy(gate, "v2")
        self.passed(gate, second, b.id)
        with self.assertRaisesRegex(cr.ReleaseError, "never passed staging"):
            with contextlib.redirect_stdout(io.StringIO()):
                cr.server_rollback(self.store, gate=gate)
        self.assertEqual(b"b", self.served("index.html"))

        self.passed(gate, second, a.id)
        with contextlib.redirect_stdout(io.StringIO()):
            cr.server_rollback(self.store, gate=gate)
        self.assertEqual(b"a", self.served("index.html"))

    def test_before_the_first_deploy_a_release_goes_live_without_a_record(self):
        # A new VPS: no server to pair with yet; the first deploy then needs a PASS with this release (stage-gate.sh).
        gate = cr.ProductionGate(os.path.join(self.tmp, "no-platform-yet"), os.path.join(self.tmp, "results"),
                                 os.path.join(self.tmp, "deploy-state", "production.lock"),
                                 os.path.join(self.tmp, "deploy-state", "production.commit"))
        release = self.release({"index.html": b"first"})
        self.publish_through(gate, release)
        self.assertEqual(b"first", self.served("index.html"))

    def test_while_a_deploy_has_not_gone_through_no_release_goes_live(self):
        # Review P4.6 round 2: the gate read the deploy checkout's HEAD, which a deploy that failed half-way had already
        # moved — api and worker new, the gamehost old — and paired the client with a commit production did not run.
        gate = self.production()
        commit = self.deploy(gate, "v1")
        release = self.release({"index.html": b"x"})
        self.passed(gate, commit, release.id)
        write(gate.record_path, "unknown %s\n" % ("b" * 40))
        with self.assertRaisesRegex(cr.ReleaseError, "did not go through"):
            self.publish_through(gate, release)
        self.assertFalse(os.path.exists(os.path.join(self.root, "current")))

    def test_beside_a_deploy_checkout_with_no_recorded_commit_no_release_goes_live(self):
        gate = self.production()
        release = self.release({"index.html": b"x"})
        with self.assertRaisesRegex(cr.ReleaseError, "not recorded"):
            self.publish_through(gate, release)

    def test_republishing_the_live_release_needs_no_record(self):
        gate = self.production()
        commit = self.deploy(gate, "v1")
        release = self.release({"index.html": b"x"})
        self.passed(gate, commit, release.id)
        self.publish_through(gate, release)
        self.deploy(gate, "v2")
        self.publish_through(gate, release)
        self.assertEqual([release.id], self.store.activation_stack())

    def test_the_server_steps_switch_through_the_gate_under_productions_lock(self):
        # server_main is what the VPS runs: every switching step is gated, and waits for a deploy holding the lock.
        gate = self.production()
        commit = self.deploy(gate, "v1")
        live, unstaged = self.release({"index.html": b"live"}), self.release({"index.html": b"unstaged"})
        self.passed(gate, commit, live.id)
        production = ["--production-checkout", gate.checkout, "--stage-results", gate.results, "--production-lock", gate.lock_path,
                      "--production-record", gate.record_path]
        with contextlib.redirect_stdout(io.StringIO()) as out:
            cr.server_main(["gate", "--store", self.root, "--release", live.id] + production)
            cr.server_main(["activate", "--store", self.root, "--incoming", self.upload(live), "--release", live.id] + production)
        self.assertIn("staging PASS on record", out.getvalue())
        self.assertEqual(b"live", self.served("index.html"))
        with self.assertRaisesRegex(cr.ReleaseError, "never passed staging"):
            cr.server_main(["gate", "--store", self.root, "--release", unstaged.id] + production)
        with self.assertRaisesRegex(cr.ReleaseError, "never passed staging"):
            cr.server_main(["activate", "--store", self.root, "--incoming", self.upload(unstaged), "--release", unstaged.id]
                           + production)
        self.assertEqual(b"live", self.served("index.html"))

        # A deploy holds production's lock: the switch waits for it.
        import fcntl
        import threading
        self.passed(gate, commit, unstaged.id)
        token = self.upload(unstaged)
        held = open(gate.lock_path, "a")
        fcntl.flock(held, fcntl.LOCK_EX)
        done = threading.Event()

        def switch():
            with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                cr.server_main(["activate", "--store", self.root, "--incoming", token, "--release", unstaged.id] + production)
            done.set()

        worker = threading.Thread(target=switch)
        worker.start()
        self.assertFalse(done.wait(1), "the switch went ahead while a deploy held production's lock")
        held.close()
        worker.join(30)
        self.assertTrue(done.is_set())
        self.assertEqual(b"unstaged", self.served("index.html"))


# ------------------------------------------------------------------------------------------------ a portal's client

def make_portal_build(root, extra=None, drop=()):
    """A miniature Cocos Creator 2.4 web-mobile build with md5Cache, laid out like Go88's b24d (main.78299.js, src/settings.85282.js…)."""
    files = {
        "index.html": '<!doctype html><script src="src/settings.85282.js"></script><script src="main.78299.js"></script>',
        "main.78299.js": "window.boot = function () {};",
        "cocos2d-js-min.9479f.js": "/* engine */",
        "style-mobile.0419e.css": "body {}",
        "src/settings.85282.js": "window._CCSettings = {};",
        "assets/main/config.de2fe.json": "{}",
        "assets/main/index.de2fe.js": "// main bundle",
        "assets/internal/config.d0832.json": "{}",
        "assets/internal/index.d0832.js": "// internal bundle",
        "assets/main/import/0f/0fb6bc546.f22e0.json": "[1]",
        "fonts/SVN-Franko.ttf": b"\x00\x01",
        "app-config.json": '{"IS_DECODE": false}',
    }
    files.update(extra or {})
    for path, data in files.items():
        if path not in drop:
            write(os.path.join(root, *path.split("/")), data)


def describe_portal_build(build, beside, portal="hitclub", table=None, **overrides):
    """What the client lane hands over beside the build: its sha256 table, as `sha256sum -b` writes it from the build directory, and
    build-info.json naming the portal, the commit, a clean tree and the table's sha256. Returns (build-info path, table path)."""
    if table is None:
        table = "".join("%s *./%s\n" % (cr.sha256_file(os.path.join(build, *path.split("/"))), path)
                        for path in cr.scan_build(build)).encode("utf-8")
    table_path = os.path.join(beside, "sha256.txt")
    write(table_path, table)
    info = {"portal": portal, "commit": "a" * 40, "dirty": False, "editor": "Cocos Creator 2.4.15",
            "sha256Table": hashlib.sha256(table).hexdigest()}
    info.update(overrides)
    info_path = os.path.join(beside, "build-info.json")
    write(info_path, json.dumps(info))
    return info_path, table_path


class PortalReleaseTests(TempDir):
    """A portal's release is the build as the client lane made and tested it, file for file — nothing generated."""

    def setUp(self):
        super().setUp()
        self.build_dir = os.path.join(self.tmp, "build", "web-mobile")
        self.beside = os.path.join(self.tmp, "build")

    def made(self, **kwargs):
        shutil.rmtree(self.build_dir, ignore_errors=True)
        make_portal_build(self.build_dir, **kwargs)

    def release(self, portal="hitclub"):
        info, table = os.path.join(self.beside, "build-info.json"), os.path.join(self.beside, "sha256.txt")
        return cr.build_portal_release(self.build_dir, info, table, portal)

    def test_a_portal_release_is_the_build_file_for_file_and_its_build_info(self):
        self.made()
        describe_portal_build(self.build_dir, self.beside)
        release = self.release()
        self.assertEqual(cr.scan_build(self.build_dir), [path for path, _, _ in release.entries])
        manifest = json.loads(release.manifest)
        self.assertEqual("hitclub", manifest["buildInfo"]["portal"])
        self.assertEqual("Cocos Creator 2.4.15", manifest["buildInfo"]["editor"])
        for path in (cr.WEB_CONFIG_PATH, cr.BUNDLE_CONFIG_PATH, cr.DEFAULT_BANNER_PATH):
            self.assertNotIn(path, manifest["files"])
        self.assertEqual(release.id, self.release().id)

    def test_a_file_changed_after_the_table_was_made_is_refused(self):
        self.made()
        describe_portal_build(self.build_dir, self.beside)
        write(os.path.join(self.build_dir, "main.78299.js"), "window.boot = function () { changed(); };")
        with self.assertRaisesRegex(cr.ReleaseError, r"1 file\(s\) differ from the sha256 table.*main\.78299\.js"):
            self.release()

    def test_a_file_the_table_does_not_list_or_one_it_lists_that_is_gone_is_refused(self):
        self.made()
        describe_portal_build(self.build_dir, self.beside)
        write(os.path.join(self.build_dir, "extra.js"), "added after the table")
        with self.assertRaisesRegex(cr.ReleaseError, r"1 file\(s\) the table does not list \(extra\.js\)"):
            self.release()
        os.remove(os.path.join(self.build_dir, "extra.js"))
        os.remove(os.path.join(self.build_dir, "fonts", "SVN-Franko.ttf"))
        with self.assertRaisesRegex(cr.ReleaseError, r"1 it lists that are missing \(fonts/SVN-Franko\.ttf\)"):
            self.release()

    def test_build_info_must_name_the_portal_the_commit_a_clean_tree_and_the_table(self):
        self.made()
        for overrides, message in (({"portal": "go88"}, "portal must be 'hitclub'"),
                                   ({"commit": "943b859c0"}, "commit must be the client commit built"),
                                   ({"dirty": True}, "dirty must be false"),
                                   ({"dirty": None}, "dirty must be false"),
                                   ({"sha256Table": "0" * 64}, "sha256Table must be the sha256 of the table given")):
            describe_portal_build(self.build_dir, self.beside, **overrides)
            with self.assertRaisesRegex(cr.ReleaseError, message):
                self.release()
        describe_portal_build(self.build_dir, self.beside)
        with self.assertRaisesRegex(cr.ReleaseError, "portal must be 'go88'"):
            self.release("go88")

    def test_the_table_and_build_info_lie_beside_the_build_not_in_it(self):
        self.made()
        info, table = describe_portal_build(self.build_dir, self.build_dir)
        with self.assertRaisesRegex(cr.ReleaseError, "lies in the build"):
            cr.build_portal_release(self.build_dir, info, table, "hitclub")
        os.remove(info)
        os.remove(table)
        info, _ = describe_portal_build(self.build_dir, self.beside)
        with self.assertRaisesRegex(cr.ReleaseError, "needs the sha256 table"):
            cr.build_portal_release(self.build_dir, info, os.path.join(self.tmp, "nowhere.txt"), "hitclub")

    def test_a_malformed_table_is_refused(self):
        self.made()
        good = "".join("%s *./%s\n" % (cr.sha256_file(os.path.join(self.build_dir, *p.split("/"))), p)
                       for p in cr.scan_build(self.build_dir))
        first = good.splitlines()[0]
        for table, message in ((good.replace("\n", "\r\n"), "CR line ends"),
                               (good + "not a line\n", "is not '<sha256> \\*\\./<path>'"),
                               (good + first + "\n", "a second time"),
                               (good + "%s *./../escape.js\n" % ("0" * 64), "unsafe path"),
                               ("", "lists no file")):
            describe_portal_build(self.build_dir, self.beside, table=table.encode("utf-8"))
            with self.assertRaisesRegex(cr.ReleaseError, message):
                self.release()

    def test_only_a_cocos_2_web_mobile_build_with_md5cache_is_a_portal_release(self):
        for kwargs, message in (({"drop": ("main.78299.js",), "extra": {"main.js": "md5Cache off"}}, r"main\.<md5>\.js 0"),
                                ({"drop": ("cocos2d-js-min.9479f.js",), "extra": {"cocos2d-js.9479f.js": "debug"}},
                                 r"cocos2d-js-min\.<md5>\.js 0"),
                                ({"drop": ("assets/internal/config.d0832.json",)}, r"assets/internal/config\.<md5>\.json 0"),
                                ({"extra": {"main.11111.js": "a second shell"}}, r"main\.<md5>\.js 2")):
            self.made(**kwargs)
            describe_portal_build(self.build_dir, self.beside)
            with self.assertRaisesRegex(cr.ReleaseError, "not a Cocos 2.x web-mobile build with md5Cache.*" + message):
                self.release()
        # Sunwin's 3.x build is no portal's release.
        shutil.rmtree(self.build_dir)
        make_build(self.build_dir)
        describe_portal_build(self.build_dir, self.beside)
        with self.assertRaisesRegex(cr.ReleaseError, "not a Cocos 2.x web-mobile build"):
            self.release()


class MisnamedPartTests(TempDir):
    """Cocos 2.4's md5Cache writes a part of an asset that lies in no pack as "<uuid>.<md5>@<part>.json", a file the engine never asks for
    (28/12: six in every build, and Tho Ngo 9697's scene did not open)."""

    FRAME = "3bba437b-0778-4ad7-be22-9b6b43f24e8f"
    WRONG = "assets/game_chung/import/3b/%s.bcd63@6c48a.json" % FRAME

    def made(self, versions):
        root = os.path.join(self.tmp, "build", "web-mobile")
        shutil.rmtree(root, ignore_errors=True)
        config = {"uuids": ["3bukN7B3hK174im2tD8k6P", self.FRAME + "@6c48a"], "versions": {"import": versions, "native": []}}
        make_portal_build(root, extra={self.WRONG: "[1]", "assets/game_chung/config.11111.json": json.dumps(config),
                                       "assets/game_chung/import/0f/0fb6bc546.f22e0.json": "[2]"})
        return root

    def test_a_portal_build_with_one_is_refused_and_the_step_that_renames_it_is_named(self):
        root = self.made([0, "bcd63"])
        info, table = describe_portal_build(root, os.path.dirname(root))
        with self.assertRaisesRegex(cr.ReleaseError, r"1 file\(s\) under a name the engine never asks for.*client_subasset_names"):
            cr.build_portal_release(root, info, table, "hitclub")
        self.assertEqual(1, len(names.rename(root)))
        info, table = describe_portal_build(root, os.path.dirname(root))
        self.assertIn("assets/game_chung/import/3b/%s@6c48a.json" % self.FRAME,
                      [path for path, _, _ in cr.build_portal_release(root, info, table, "hitclub").entries])

    def test_it_gets_the_name_its_bundles_config_makes_the_engine_ask_for_and_a_second_run_changes_nothing(self):
        # The builder lists the md5 under the picture the frame is cut from (index 0), so the frame (index 1) has none; a config that
        # lists one for the frame itself makes the engine ask for it at the end.
        for versions, asked in (([0, "bcd63"], self.FRAME + "@6c48a.json"), ([0, "bcd63", 1, "77777"], self.FRAME + "@6c48a.77777.json")):
            root = self.made(versions)
            before = cr.scan_build(root)
            self.assertEqual(["game_chung: %s -> %s" % (self.WRONG.rsplit("/", 1)[-1], asked)], names.rename(root))
            self.assertEqual({"assets/game_chung/import/3b/" + asked}, set(cr.scan_build(root)) - set(before))
            self.assertEqual({self.WRONG}, set(before) - set(cr.scan_build(root)))
            self.assertEqual([], names.rename(root))


class ForeignMarkerTests(TempDir):
    """The code a tampered editor injected (RB_INIT): no release carries it, Sunwin's or a portal's."""

    def test_a_marker_in_any_script_of_a_portal_build_is_refused(self):
        build, beside = os.path.join(self.tmp, "build", "web-mobile"), os.path.join(self.tmp, "build")
        for path, data in (("main.78299.js", "/* RB_INIT_1 */ window.boot = function () {};"),
                           ("index.html", "<!doctype html><script>rbInitialization()</script>"),
                           ("assets/main/index.de2fe.js", "throw 'RB1003';")):
            shutil.rmtree(build, ignore_errors=True)
            make_portal_build(build, extra={path: data})
            info, table = describe_portal_build(build, beside)
            with self.assertRaisesRegex(cr.ReleaseError, r"1 script\(s\) carry the marker.*%s" % re.escape(path)):
                cr.build_portal_release(build, info, table, "hitclub")
        # Data is no script: a JSON of the build that names the marker is not refused.
        shutil.rmtree(build)
        make_portal_build(build, extra={"assets/main/import/0f/0fb6bc546.f22e0.json": '["RB_INIT"]'})
        info, table = describe_portal_build(build, beside)
        self.assertEqual(6, cr.check_foreign_markers(build, cr.scan_build(build)))
        cr.build_portal_release(build, info, table, "hitclub")

    def test_a_marker_in_sunwins_build_is_refused(self):
        build = os.path.join(self.tmp, "build")
        make_build(build, extra={"cocos-js/cc.2012a.js": "/* RB_INIT_1 */ /* engine */"})
        with self.assertRaisesRegex(cr.ReleaseError, r"carry the marker.*cocos-js/cc\.2012a\.js"):
            cr.build_release(build)

    def test_a_build_with_no_script_is_refused(self):
        write(os.path.join(self.tmp, "only.png"), b"png")
        with self.assertRaisesRegex(cr.ReleaseError, "no script to check"):
            cr.check_foreign_markers(self.tmp, ["only.png"])


class PortalTargetTests(TempDir):
    """--portal names the portal's store and asks for the build, its build-info and its table; Sunwin's defaults are as before."""

    def run_main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = cr.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def test_a_portals_name_is_one_portal_sh_takes(self):
        for portal in ("hitclub", "go88"):
            self.assertEqual(portal, cr.checked_portal(portal))
        for portal in ("sunwin", "platform", "Hitclub", "h", "hitclub\n", "../go88", "", None, "a" * 33):
            with self.assertRaisesRegex(cr.ReleaseError, "is not a portal's name"):
                cr.checked_portal(portal)

    def test_a_dry_run_builds_the_release_for_the_portals_own_store(self):
        build, beside = os.path.join(self.tmp, "build", "web-mobile"), os.path.join(self.tmp, "build")
        make_portal_build(build)
        info, table = describe_portal_build(build, beside, portal="go88")
        code, out, err = self.run_main("publish", "--portal", "go88", "--build", build, "--build-info", info,
                                       "--sha256-table", table, "--dry-run")
        self.assertEqual(0, code, err)
        self.assertIn("portal go88: store /home/deploy/portals/go88/client; no staging gate", out)
        self.assertIn("dry run: nothing sent", out)

    def test_a_portals_release_refuses_what_would_make_it_ambiguous(self):
        build, beside = os.path.join(self.tmp, "build", "web-mobile"), os.path.join(self.tmp, "build")
        make_portal_build(build)
        info, table = describe_portal_build(build, beside)
        given = ["--build", build, "--build-info", info, "--sha256-table", table, "--dry-run"]
        for argv, message in ((["--portal", "hitclub", "--store", "/srv/client"] + given, "give one or the other"),
                              (["--portal", "hitclub", "--without-staging", "--by", "owner", "--note", "test"] + given,
                               "no staging gate"),
                              (["--portal", "hitclub", "--build", build, "--build-info", info, "--dry-run"], "needs --sha256-table"),
                              (["--sha256-table", table, "--dry-run"], "for a portal's release")):
            code, _, err = self.run_main("publish", *argv)
            self.assertEqual(1, code, argv)
            self.assertIn(message, err)
        code, _, err = self.run_main("status", "--portal", "sunwin")
        self.assertEqual((1, True), (code, "is not a portal's name" in err))
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            cr.main(["stage", "--portal", "hitclub"])  # a portal has no staging stack

    def test_sunwins_defaults_are_unchanged(self):
        import argparse
        arguments = argparse.Namespace(portal=None, store=None, build=None, sha256_table=None)
        cr.resolve_target(arguments)
        self.assertEqual((cr.DEFAULT_STORE, cr.DEFAULT_BUILD), (arguments.store, arguments.build))
        arguments = argparse.Namespace(portal="hitclub", store=None)  # rollback, status: no build
        cr.resolve_target(arguments)
        self.assertEqual("/home/deploy/portals/hitclub/client", arguments.store)


@unittest.skipUnless(os.name == "posix", "the store's server half is the VPS's own code: it locks with fcntl.flock, switches `current` by "
                                         "renaming one symbolic link over another and keeps POSIX file modes: Windows has none of the three")
class PortalStoreTests(TempDir):
    """The server half on a portal's store, as deploy/scripts/portal.sh init leaves it: bound to its portal, with no gate."""

    def setUp(self):
        super().setUp()
        self.home = os.path.join(self.tmp, "home")
        previous = os.environ.get("HOME")
        os.environ["HOME"] = self.home
        self.addCleanup(lambda: os.environ.__setitem__("HOME", previous) if previous is not None else os.environ.pop("HOME"))
        self.root = self.portal_store("hitclub")

    def portal_store(self, portal):
        """What portal.sh init makes: the store's directories and its placeholder page as `current`."""
        root = os.path.join(self.home, "portals", portal, "client")
        for name in ("objects", "releases", "manifests", "incoming"):
            os.makedirs(os.path.join(root, name), exist_ok=True)
        write(os.path.join(root, "releases", "placeholder", "index.html"), "placeholder")
        os.symlink("releases/placeholder", os.path.join(root, "current"))
        return root

    def release(self, files):
        entries, sources = [], {}
        for path, data in sorted(files.items()):
            sha = hashlib.sha256(data).hexdigest()
            entries.append((path, sha, len(data)))
            sources[sha] = data
        return cr.Release({"portal": "hitclub", "n": len(files)}, entries, sources)

    def upload(self, root, release):
        token = "%s-%s" % (release.id, "0123abcd")
        incoming = os.path.join(root, "incoming", token)
        write(os.path.join(incoming, "manifest.json"), release.manifest)
        present = set(os.listdir(os.path.join(root, "objects")))
        for sha, data in release.sources.items():
            if sha not in present:
                write(os.path.join(incoming, "objects", sha), data)
        return token

    def server(self, *argv):
        with contextlib.redirect_stdout(io.StringIO()) as out:
            cr.server_main(list(argv))
        return out.getvalue()

    def activate(self, release, *flags, root=None):
        root = root or self.root
        return self.server("activate", "--store", root, "--incoming", self.upload(root, release), "--release", release.id, *flags)

    def current(self, root=None):
        return os.readlink(os.path.join(root or self.root, "current"))

    def test_the_first_release_replaces_the_placeholder_page_with_no_gate(self):
        self.assertIsNone(cr.Store(self.root, "hitclub").current_id())
        release = self.release({"index.html": b"go88 client", "main.78299.js": b"boot"})
        out = self.activate(release, "--portal", "hitclub")
        self.assertIn("current None -> %s" % release.id, out)
        self.assertEqual("releases/" + release.id, self.current())
        self.assertEqual(b"go88 client", pathlib.Path(self.root, "current", "index.html").read_bytes())
        self.assertEqual([release.id], cr.Store(self.root, "hitclub").activation_stack())
        # No gate, no production lock: nothing of Sunwin's deploy state was asked for or made.
        self.assertFalse(os.path.exists(os.path.join(self.home, "deploy-state")))
        self.assertFalse(os.path.exists(os.path.join(self.root, "immutable-paths.json")))

    def test_rollback_and_status_on_a_portal_store(self):
        first, second = self.release({"index.html": b"v1"}), self.release({"index.html": b"v2"})
        self.activate(first, "--portal", "hitclub")
        with self.assertRaisesRegex(cr.ReleaseError, "nothing to roll back to"):
            self.server("rollback", "--store", self.root, "--portal", "hitclub")
        self.activate(second, "--portal", "hitclub")
        self.assertIn("current: %s" % second.id, self.server("status", "--store", self.root, "--portal", "hitclub"))
        self.server("rollback", "--store", self.root, "--portal", "hitclub")
        self.assertEqual("releases/" + first.id, self.current())

    def test_a_portal_store_takes_its_own_portals_release_only(self):
        release = self.release({"index.html": b"go88 client"})
        elsewhere = os.path.join(self.tmp, "srv", "client")
        for name in ("objects", "releases", "manifests", "incoming"):
            os.makedirs(os.path.join(elsewhere, name))
        for root, flags, message in ((self.root, ["--portal", "go88"], "portal go88's store is"),
                                     (self.root, [], "is a portal's store: name its portal"),
                                     (elsewhere, ["--portal", "hitclub"], "portal hitclub's store is")):
            with self.assertRaisesRegex(cr.ReleaseError, message):
                self.activate(release, *flags, root=root)
        self.assertEqual("releases/placeholder", self.current())

    def test_a_portal_has_no_gate_and_no_staging(self):
        release = self.release({"index.html": b"go88 client"})
        for argv, message in ((["gate", "--release", release.id], "no staging stack: nothing to gate"),
                              (["stage", "--incoming", "x", "--release", release.id], "no staging stack: nothing to stage"),
                              (["activate", "--incoming", "x", "--release", release.id, "--without-staging", "--by", "o", "--note", "n"],
                               "no staging gate")):
            with self.assertRaisesRegex(cr.ReleaseError, message):
                self.server(*(argv + ["--store", self.root, "--portal", "hitclub"]))
        self.assertEqual("releases/placeholder", self.current())

    def test_a_portal_store_keeps_no_guard_on_immutable_paths(self):
        # Sunwin's Caddy serves assets/ as immutable, so its store refuses new content on an old path; a portal's door serves every
        # file no-cache, so a portal's next build may change any file under the same name.
        first = self.release({"index.html": b"v1", "assets/main/index.de2fe.js": b"one"})
        second = self.release({"index.html": b"v2", "assets/main/index.de2fe.js": b"two"})
        self.activate(first, "--portal", "hitclub")
        self.activate(second, "--portal", "hitclub")
        self.assertEqual(b"two", pathlib.Path(self.root, "current", "assets", "main", "index.de2fe.js").read_bytes())

    def test_only_a_portal_store_takes_the_placeholder_for_no_release(self):
        sunwin = os.path.join(self.tmp, "srv-client")
        for name in ("objects", "releases", "manifests", "incoming"):
            os.makedirs(os.path.join(sunwin, name))
        os.symlink("releases/placeholder", os.path.join(sunwin, "current"))
        with self.assertRaisesRegex(cr.ReleaseError, "unexpected target"):
            cr.Store(sunwin).current_id()

    def test_a_store_without_its_directories_says_how_to_make_them(self):
        os.rmdir(os.path.join(self.root, "objects"))
        with self.assertRaisesRegex(cr.ReleaseError, "tools/vps.sh portal hitclub init makes it"):
            cr.Store(self.root, "hitclub")


def stat_mode(path):
    return os.stat(path).st_mode & 0o777


if __name__ == "__main__":
    unittest.main()
