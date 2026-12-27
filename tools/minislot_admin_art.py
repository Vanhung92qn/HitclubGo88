"""Cut the symbols of Kim Cuong (2202), Than Tai (2204), Tay Du Ky (606) and Meo Tai Loc (605) for the admin's Mini Slot page from
the Hitclub client's atlases.

Reads the atlases from the client repository's git objects at one commit (never its working tree), cuts each symbol by its frame
(turned back where the atlas stores it turned, laid back on its untrimmed size), and writes
backend/src/Platform.Admin/web/public/minislot/{kimcuong,thantai,tayduky,meotailoc}/symbol-<server code>.png. Prints the rows of
SOURCES.md sections 5, 6, 7 and 8. The Go88 client's atlases are the same bytes. Run again, it writes the same files.

Two kinds of atlas: a cocos2d plist over a picture (SETS), and a Spine skeleton's libgdx atlas over its pages (SPINES). Meo Tai Loc
draws every symbol as a Spine animation, so its pictures come from the skeleton.

usage: python -B tools/minislot_admin_art.py <hitclub client repo> [--rev <commit>] [--spine-rev <commit>]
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

# (folder, plist, picture, the frame of each server code in order). Tay Du Ky's plist names a picture of its own
# (its metadata's realTextureFileName), so the two names are given apart.
SETS = [
    ("kimcuong", "kimcuong", "kimcuong", ["icDiamondWild"] + [f"icDiamond{code}" for code in range(1, 6)]),
    ("thantai", "slots_thantai", "slots_thantai", [f"thantai_symbol_1_{code}" for code in range(11)]),
    ("tayduky", "symbols_bad09d30", "symbols_4ce66ae5", [f"symbol_1_{code}" for code in range(15)]),
]

# (folder, the skeleton under assets/Spines/, the attachment of each server code in order). Meo Tai Loc's symbols are an sp.Skeleton
# whose animation is "<server code>_idle" (ItemCandy.ts:13), and each of those animations names the attachment of its own body: the
# list below is read back out of Cat_Symbol.json, not guessed. Only the body is cut - the glows, the masks, the lantern's animated
# glass (Lantern2, three frames under a mask) and the JACKPOT/SCATTER lettering are laid over it by bones, which a flat cut has not.
SPINES = [
    (
        "meotailoc",
        "Cat_Symbol",
        [
            "Jackpot/JP", "Scatter/Scatter_item", "EmeraldHeart", "Sakura", "Fan", "Lantern", "Firecracker",
            "LetterA", "LetterK", "LetterQ", "LetterJ",
        ],
    ),
]
SPINE_DIR = "assets/Spines/"
# A Spine symbol is drawn at 200 px a side where a plist one is near 110, and the page shows it at 20 to 60: the cut is brought down
# to this longest side, which is the only step here that is not the client's own bytes. Eleven symbols come to about 190 KB.
SPINE_SIDE = 128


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


def spine_atlas(text: str) -> dict[str, dict[str, str]]:
    """A libgdx atlas as Spine writes it: every region by name, each carrying the page it is on."""
    regions: dict[str, dict[str, str]] = {}
    page, name = None, None
    for line in text.splitlines():
        if not line.strip():
            continue
        if not line.startswith((" ", "\t")):
            if line.lower().endswith(".png"):
                page, name = line, None
            else:
                name = line
                regions[name] = {"page": page or ""}
            continue
        key, _, value = line.strip().partition(":")
        if name is not None:
            regions[name][key.strip()] = value.strip()
    return regions


def spine_cut(pages: dict[str, Image.Image], region: dict[str, str]) -> Image.Image:
    """One region of a libgdx atlas: turned back clockwise where it is packed turned, laid back on its untrimmed size."""
    x, y = numbers(region["xy"])
    w, h = numbers(region["size"])
    page = pages[region["page"]]
    part = page.crop((x, y, x + h, y + w)).rotate(-90, expand=True) if region["rotate"] == "true" else page.crop((x, y, x + w, y + h))
    full_w, full_h = numbers(region["orig"])
    dx, dy = numbers(region["offset"])
    full = Image.new("RGBA", (full_w, full_h), (0, 0, 0, 0))
    full.paste(part, (dx, full_h - dy - h))
    return full


def write(folder: str, code: int, image: Image.Image, frame: str) -> None:
    buffer = io.BytesIO()
    image.save(buffer, "PNG", optimize=True)
    data = buffer.getvalue()
    (OUT / folder).mkdir(parents=True, exist_ok=True)
    (OUT / folder / f"symbol-{code}.png").write_bytes(data)
    size = f"{len(data):,}".replace(",", ".")
    print(f"| `{folder}/symbol-{code}.png` | `{frame}` | {image.width}×{image.height} | {size} | `{hashlib.sha256(data).hexdigest()}` |")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("client", type=Path)
    parser.add_argument("--rev", default="bd5b8c747")
    # The skeleton's pages changed after bd5b8c747 and both clients hold the same bytes at their heads, so the Spine sets are
    # pinned at their own commit.
    parser.add_argument("--spine-rev", default="fa790affa")
    args = parser.parse_args()
    for folder, plist_name, picture_name, frames in SETS:
        picture = git_bytes(args.client, args.rev, f"{ATLASES}{picture_name}.png")
        listing = plistlib.loads(git_bytes(args.client, args.rev, f"{ATLASES}{plist_name}.plist"))["frames"]
        atlas = Image.open(io.BytesIO(picture)).convert("RGBA")
        (OUT / folder).mkdir(parents=True, exist_ok=True)
        print(f"{picture_name}.png sha256 {hashlib.sha256(picture).hexdigest()}")
        for code, frame in enumerate(frames):
            write(folder, code, cut(atlas, listing[frame] if frame in listing else listing[f"{frame}.png"]), frame)

    for folder, skeleton, attachments in SPINES:
        root = f"{SPINE_DIR}{skeleton}/"
        regions = spine_atlas(git_bytes(args.client, args.spine_rev, f"{root}{skeleton}.atlas").decode("utf-8"))
        pages: dict[str, Image.Image] = {}
        for name in sorted({region["page"] for region in regions.values()}):
            picture = git_bytes(args.client, args.spine_rev, f"{root}{name}")
            pages[name] = Image.open(io.BytesIO(picture)).convert("RGBA")
            print(f"{name} sha256 {hashlib.sha256(picture).hexdigest()}")
        for code, attachment in enumerate(attachments):
            image = spine_cut(pages, regions[attachment])
            if max(image.size) > SPINE_SIDE:
                scale = SPINE_SIDE / max(image.size)
                image = image.resize((round(image.width * scale), round(image.height * scale)), Image.LANCZOS)
            write(folder, code, image, attachment)


if __name__ == "__main__":
    main()
