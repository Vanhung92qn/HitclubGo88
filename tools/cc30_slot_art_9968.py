"""Cut the eleven symbols of Cung Hy Phat Tai (gid 629, bundle ktek_slot_9968) for the admin's page of the version.

The symbols of this bundle have no file of their own: they are packed into one picture, _atlas/Symbols_Winline.png, which a
cocos2d plist (format 2) carves into thirty-five frames. This cuts the eleven the server sends, turns back the five the atlas
stores turned, lays each back on its untrimmed size at the plist's own offset, and writes
backend/src/Platform.Admin/web/public/cc30/629/symbol-<server code>.png. Run again, it writes the same bytes.

Which frame is which code is not guessed: _frompack/SlotSymbol9968.prefab lists eleven sprite frames in the order the server's
codes run, and every uuid in that list resolves to a subMeta of _atlas/Symbols_Winline.plist.meta - the frame names being
"2".."9", "L", "Q", "K". The chain is written out in the SOURCES.md this prints the table of.

The standard library is all it uses: the atlas is an 8-bit RGBA, non-interlaced PNG, so zlib and the five PNG filters suffice.
The Go88 bundle holds the same bytes (the sha256 below is checked against both when --go88 is given).

usage: python -B tools/cc30_slot_art_9968.py [--client <hitclub client>] [--go88 <go88 client>]
"""
import argparse
import hashlib
import plistlib
import re
import struct
import zlib
from pathlib import Path

OUT = Path(__file__).resolve().parent.parent / "backend/src/Platform.Admin/web/public/cc30/629"
BUNDLE = "assets/subgames/ktek_slot_9968/_atlas"
# The bundle this was cut from; a different one means the version was repacked, and the table in SOURCES.md is stale.
SOURCE = {
    "Symbols_Winline.png": "c5e283b84948985913ae5b4146201f41bcbbbd4ac11e1309ae86efa308e45283",
    "Symbols_Winline.plist": "0abe8f70b8962f11e375b87b225030c5a1e02bf2bc59c1aa5d0b2582e4dcd0b3",
}
# frame name in the atlas -> the server's own code (Games.Slots.CungHyPhatTai.CungHyPhatTaiSymbols)
CODES = {"2": 1, "3": 2, "4": 3, "5": 4, "6": 5, "7": 6, "8": 7, "9": 8, "L": 9, "Q": 10, "K": 11}


def numbers(text: str) -> list[int]:
    return [int(float(n)) for n in re.findall(r"-?\d+(?:\.\d+)?", text)]


def read_png(path: Path) -> tuple[int, int, bytearray]:
    """An 8-bit RGBA, non-interlaced PNG as width, height and its pixels, four bytes a pixel, row by row."""
    data = path.read_bytes()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError(f"{path} is not a PNG")
    width, height = struct.unpack(">II", data[16:24])
    if (data[24], data[25], data[28]) != (8, 6, 0):
        raise ValueError(f"{path}: want 8-bit RGBA, not interlaced")
    body, i = bytearray(), 8
    while i < len(data):
        length = struct.unpack(">I", data[i:i + 4])[0]
        if data[i + 4:i + 8] == b"IDAT":
            body += data[i + 8:i + 8 + length]
        i += 12 + length
    raw = zlib.decompress(bytes(body))
    stride = width * 4
    out, prev, pos = bytearray(width * height * 4), bytearray(stride), 0
    for y in range(height):
        kind, pos = raw[pos], pos + 1
        line, pos = bytearray(raw[pos:pos + stride]), pos + stride
        if kind == 1:                                        # Sub
            for x in range(4, stride):
                line[x] = (line[x] + line[x - 4]) & 255
        elif kind == 2:                                      # Up
            for x in range(stride):
                line[x] = (line[x] + prev[x]) & 255
        elif kind == 3:                                      # Average
            for x in range(stride):
                left = line[x - 4] if x >= 4 else 0
                line[x] = (line[x] + ((left + prev[x]) >> 1)) & 255
        elif kind == 4:                                      # Paeth
            for x in range(stride):
                a = line[x - 4] if x >= 4 else 0
                b = prev[x]
                c = prev[x - 4] if x >= 4 else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                line[x] = (line[x] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
        elif kind:
            raise ValueError(f"{path}: filter {kind} on row {y}")
        out[y * stride:(y + 1) * stride] = line
        prev = line
    return width, height, out


def write_png(path: Path, width: int, height: int, pixels: bytearray) -> bytes:
    """The pixels back out as an 8-bit RGBA PNG, every row unfiltered, so the bytes are the same every run."""
    raw = bytearray()
    for y in range(height):
        raw += b"\x00" + pixels[y * width * 4:(y + 1) * width * 4]

    def chunk(tag: bytes, body: bytes) -> bytes:
        return struct.pack(">I", len(body)) + tag + body + struct.pack(">I", zlib.crc32(tag + body))

    blob = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b""))
    path.write_bytes(blob)
    return blob


def cut(sheet: bytearray, sheet_width: int, info: dict) -> tuple[int, int, bytearray]:
    """One frame of the atlas: turned back where it is stored turned, laid back on its untrimmed size at its own offset."""
    x, y, w, h = numbers(info["frame"])
    part = bytearray(w * h * 4)
    if info["rotated"]:
        # stored a quarter turn clockwise: a block h wide and w tall, turned back counter-clockwise to give w by h
        for row in range(w):
            for col in range(h):
                s = ((y + row) * sheet_width + x + col) * 4
                d = ((h - 1 - col) * w + row) * 4
                part[d:d + 4] = sheet[s:s + 4]
    else:
        for row in range(h):
            s = ((y + row) * sheet_width + x) * 4
            part[row * w * 4:(row + 1) * w * 4] = sheet[s:s + w * 4]
    full_w, full_h = numbers(info["sourceSize"])
    dx, dy = numbers(info["offset"])
    left, top = (full_w - w) // 2 + dx, (full_h - h) // 2 - dy
    if not (0 <= left and left + w <= full_w and 0 <= top and top + h <= full_h):
        raise ValueError(f"frame {w}x{h} at {left},{top} falls outside {full_w}x{full_h}")
    full = bytearray(full_w * full_h * 4)
    for row in range(h):
        d = ((top + row) * full_w + left) * 4
        full[d:d + w * 4] = part[row * w * 4:(row + 1) * w * 4]
    return full_w, full_h, full


def check(client: Path) -> None:
    for name, digest in SOURCE.items():
        blob = (client / BUNDLE / name).read_bytes()
        got = hashlib.sha256(blob).hexdigest()
        if got != digest:
            raise SystemExit(f"{client / BUNDLE / name}: sha256 {got}, expected {digest}")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--client", type=Path, default=Path("C:/Hitclubgo88/Client/hitclub"))
    parser.add_argument("--go88", type=Path, default=None, help="the Go88 client, to prove its bundle is the same bytes")
    args = parser.parse_args()
    check(args.client)
    if args.go88 is not None:
        check(args.go88)
    atlas = args.client / BUNDLE
    frames = plistlib.loads((atlas / "Symbols_Winline.plist").read_bytes())["frames"]
    sheet_width, _, sheet = read_png(atlas / "Symbols_Winline.png")
    OUT.mkdir(parents=True, exist_ok=True)
    total = 0
    for frame, code in CODES.items():
        info = frames[frame]
        width, height, pixels = cut(sheet, sheet_width, info)
        blob = write_png(OUT / f"symbol-{code}.png", width, height, pixels)
        total += len(blob)
        x, y, w, h = numbers(info["frame"])
        dx, dy = numbers(info["offset"])
        turned = " xoay" if info["rotated"] else ""
        size = f"{len(blob):,}".replace(",", ".")
        print(f"| `{code}` | `{frame}` | `{x},{y} {w}×{h}{turned}` | `{dx},{dy}` | {width}×{height} | {size} | "
              f"`{hashlib.sha256(blob).hexdigest()}` |")
    print("TOTAL", f"{total:,}".replace(",", "."))


if __name__ == "__main__":
    main()
