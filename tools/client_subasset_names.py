#!/usr/bin/env python3
"""The step between a Cocos Creator 2.4 build and its sha256 table: give some pictures the names the engine asks for.

A sprite frame whose uuid is a part of another asset's ("<uuid>@6c48a") and that lies in no pack is misnamed by the builder's md5Cache:
it writes "<uuid>.<md5>@6c48a.json" and lists that md5 under the OTHER asset, "<uuid>". The engine finds no version for the frame, asks
"<uuid>@6c48a.json", gets 404, and the scene that needs the picture does not open (Cocos error 1210: Tho Ngo 9697's g9697L, 28/12).
Every build of both portals had the same six.

  python tools/client_subasset_names.py <build>/web-mobile

Renames each to the name its bundle's config makes the engine ask for, says which, and changes nothing the second time. It runs BEFORE the
sha256 table is made: tools/client_release.py refuses a portal's build that still has such a name. A portal's door serves every file
"no-cache", so a name without a hash costs nothing.
"""
import json
import os
import re
import sys

from client_release import MISNAMED_PART_RE


def asked_name(config, uuid, part):
    """The file the engine asks for the part of an asset: with its md5 at the end when the config lists one, plain when it does not.
    A config writes a part under its whole uuid; only an asset's own is shortened."""
    index = config["uuids"].index(uuid + part)
    versions = config["versions"]["import"]
    version = dict(zip(versions[::2], versions[1::2])).get(index)
    return uuid + part + (".%s" % version if version else "") + ".json"


def read_config(bundle_dir):
    names = [name for name in os.listdir(bundle_dir) if re.fullmatch(r"config\.[0-9a-f]{5}\.json", name)]
    if len(names) != 1:
        raise SystemExit("expected one config.<md5>.json in %s, found %r" % (bundle_dir, names))
    with open(os.path.join(bundle_dir, names[0]), encoding="utf-8") as handle:
        return json.load(handle)


def rename(build_dir):
    assets = os.path.join(build_dir, "assets")
    renamed = []
    for bundle in sorted(os.listdir(assets)):
        for folder, _, names in os.walk(os.path.join(assets, bundle, "import")):
            for name in sorted(names):
                match = MISNAMED_PART_RE.fullmatch(name)
                if not match:
                    continue
                right = asked_name(read_config(os.path.join(assets, bundle)), match.group("uuid"), match.group("part"))
                if os.path.exists(os.path.join(folder, right)):
                    raise SystemExit("%s/%s: %s is there already" % (bundle, name, right))
                os.rename(os.path.join(folder, name), os.path.join(folder, right))
                renamed.append("%s: %s -> %s" % (bundle, name, right))
    return renamed


if __name__ == "__main__":
    if len(sys.argv) != 2 or not os.path.isfile(os.path.join(sys.argv[1], "index.html")):
        raise SystemExit(__doc__)
    lines = rename(sys.argv[1])
    print("\n".join(lines + ["%d picture(s) renamed" % len(lines)]))
