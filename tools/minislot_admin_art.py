"""Cut the symbols of Kim Cuong (2202) and Than Tai (2204) for the admin's Mini Slot page from the Hitclub client's atlases.

Reads the atlases from the client repository's git objects at one commit (never its working tree), cuts each symbol by its plist frame
(turned back where the atlas stores it turned, laid back on its untrimmed size), and writes
backend/src/Platform.Admin/web/public/minislot/{kimcuong,thantai}/symbol-<server code>.png. Prints the rows of SOURCES.md sections 5 and 6.
The Go88 client's two atlases are the same bytes. Run again, it writes the same files.

usage: python -B tools/minislot_admin_art.py <hitclub client repo> [--rev <commit>]
"""
import argparse
import hashlib
import io
import plistlib
import re
import subprocess
from pathlib import Path

from PIL import Image

OUT = Path(__file__).resolve().parent.parent / "backend/src/Platform.Admin/web/public/minislot"
ATLASES = "assets/_atlas/"

# (folder, atlas, the frame of each server code in order).
SETS = [
    ("kimcuong", "kimcuong", ["icDiamondWild"] + [f"icDiamond{code}" for code in range(1, 6)]),
    ("thantai", "slots_thantai", [f"thantai_symbol_1_{code}" for code in range(11)]),
]


def git_bytes(client: Path, rev: str, path: str) -> bytes:
    return subprocess.run(["git", "-C", str(client), "show", f"{rev}:{path}"], capture_output=True, check=True).stdout


def numbers(text: str) -> list[int]:
    return [int(float(n)) for n in re.findall(r"-?\d+(?:\.\d+)?", text)]


def cut(atlas: Image.Image, info: dict) -> Image.Image:
    """One frame of a cocos2d plist (format 2): its rectangle, turned back, at its place in the untrimmed picture."""
    x, y, w, h = numbers(info["frame"])
    if info["rotated"]:
        part = atlas.crop((x, y, x + h, y + w)).rotate(90, expand=True)
    else:
        part = atlas.crop((x, y, x + w, y + h))
    full_w, full_h = numbers(info["sourceSize"])
    dx, dy = numbers(info["offset"])
    full = Image.new("RGBA", (full_w, full_h), (0, 0, 0, 0))
    full.paste(part, ((full_w - w) // 2 + dx, (full_h - h) // 2 - dy))
    return full


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("client", type=Path)
    parser.add_argument("--rev", default="bd5b8c747")
    args = parser.parse_args()
    for folder, atlas_name, frames in SETS:
        picture = git_bytes(args.client, args.rev, f"{ATLASES}{atlas_name}.png")
        listing = plistlib.loads(git_bytes(args.client, args.rev, f"{ATLASES}{atlas_name}.plist"))["frames"]
        atlas = Image.open(io.BytesIO(picture)).convert("RGBA")
        (OUT / folder).mkdir(parents=True, exist_ok=True)
        print(f"{atlas_name}.png sha256 {hashlib.sha256(picture).hexdigest()}")
        for code, frame in enumerate(frames):
            image = cut(atlas, listing[frame] if frame in listing else listing[f"{frame}.png"])
            buffer = io.BytesIO()
            image.save(buffer, "PNG", optimize=True)
            data = buffer.getvalue()
            (OUT / folder / f"symbol-{code}.png").write_bytes(data)
            size = f"{len(data):,}".replace(",", ".")
            print(f"| `{folder}/symbol-{code}.png` | `{frame}` | {image.width}×{image.height} | {size} | `{hashlib.sha256(data).hexdigest()}` |")


if __name__ == "__main__":
    main()
