"""Make the Xi Hoang Gia admin page's pictures from the client's own (docs/THIET-KE-XI-HOANG-GIA.md section 18.7).

Reads every source from the client repository's git objects at one commit (never its working tree, which may be behind or dirty), writes
backend/src/Platform.Admin/web/public/xidach/ and its SOURCES.md (each file: source, size, what it is, sha256 of the source and of the
output). Run again, it writes the same bytes: the sources are pinned by commit, the encoders by their settings.

  * byte copies: the logo, the dealer's tray, the result badges and the frames (PNG, as the client has them);
  * cut from the client's atlases by their plist: the 53 card faces (cards.plist; 11 frames stored turned a quarter clockwise are turned
    back) laid on one sheet of 13 x 5 cells, and the 20 avatars (avatar.plist) one file each - the server names a player's avatar
    avatar_NN, NN = |id mod 20| + 1 (Platform.GameHost Avatars.UrlFor), and the client draws that frame;
  * made smaller for the page: the table (the client mirrors its left half, boardgame.png; here both halves on one picture) and the
    treasure-room backdrop, as WebP.

usage: python -B tools/xidach_admin_art.py <client repo> [--rev <commit>]
"""
import argparse
import hashlib
import io
import plistlib
import re
import subprocess
import sys
from pathlib import Path

from PIL import Image

BUNDLE = "assets/cc30-xi-hoang-gia-3966/resources/images/"
OUT = Path(__file__).resolve().parent.parent / "backend/src/Platform.Admin/web/public/xidach"

# Byte copies: (output, source under the bundle, what it is).
COPIES = [
    ("logo.png", "lobby/banner.png", "Logo của game: \"XÌ DÁCH HOÀNG GIA\" (sảnh của game)."),
    ("tray.png", "main_ui/PackAtlas/frame_info_1.png", "Khay bài của nhà cái (đỉnh bàn: chồng bài úp giữa các ô)."),
    ("xibang.png", "main_ui/PackAtlas/frame_xibang.png", "Huy hiệu kết quả XÌ BÀNG."),
    ("xidach.png", "main_ui/PackAtlas/frame_xidach.png", "Huy hiệu kết quả XÌ DÁCH."),
    ("ngulinh.png", "main_ui/PackAtlas/frame_ngulinh.png", "Huy hiệu kết quả NGŨ LINH."),
    ("quac.png", "main_ui/PackAtlas/frame_quac.png", "Huy hiệu kết quả QUẮC."),
    ("x2.png", "main_ui/PackAtlas/text_x2.png", "Chữ \"x2\" (thắng gấp đôi)."),
    ("minus_x2.png", "main_ui/PackAtlas/text_-x2.png", "Chữ \"-x2\" (thua gấp đôi)."),
    ("caidoi.png", "main_ui/PackAtlas/text_caidoi.png", "Chữ \"Cái Đôi\" (cửa phụ)."),
    ("condoi.png", "main_ui/PackAtlas/text_condoi.png", "Chữ \"Con Đôi\" (cửa phụ)."),
    ("score.png", "main_ui/PackAtlas/frame_score.png", "Khung điểm của một tụ."),
    ("ring_turn.png", "main_ui/PackAtlas/Highlight/highlight_player_1.png", "Vòng sáng ghế đang tới lượt."),
    ("ring_win.png", "main_ui/PackAtlas/Winlight/winlight_player_1.png", "Vòng sáng ghế thắng."),
    ("win_light.png", "popups/popup_history/card_win_light.png", "Quầng sáng sau bài thắng (lịch sử của game)."),
    ("rules_line.png", "main_ui/PackAtlas/text_xibangngulinh.png", "Dòng chữ trên mặt bàn: \"XÌ BÀNG - NGŨ LINH - 1 ĂN 2\"."),
]

CARDS_PLIST = "main_ui/PackAtlas/cards/cards.plist"
CARDS_PNG = "main_ui/PackAtlas/cards/cards.png"
AVATAR_PLIST = "main_ui/player/avatar.plist"
AVATAR_PNG = "main_ui/player/avatar.png"
TABLE = "main_ui/boardgame.png"
TABLE_SOLO = "main_ui/boardgame_private.png"
BACKDROP = "main_ui/backgound.jpg"

CARD_W, CARD_H, CARD_COLUMNS, CARD_ROWS = 128, 172, 13, 5
TABLE_WIDTH = 1200
BACKDROP_WIDTH = 1400


def git_bytes(client: Path, rev: str, path: str) -> bytes:
    return subprocess.run(["git", "-C", str(client), "show", f"{rev}:{path}"], capture_output=True, check=True).stdout


def sha(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def rect(text: str) -> tuple[int, int, int, int]:
    x, y, w, h = (int(n) for n in re.findall(r"-?\d+", text))
    return x, y, w, h


def frame(atlas: Image.Image, info: dict) -> Image.Image:
    """One frame of a cocos2d plist (format 3), turned back when the atlas stores it turned a quarter clockwise."""
    x, y, w, h = rect(info["textureRect"])
    if info.get("textureRotated"):
        return atlas.crop((x, y, x + h, y + w)).rotate(90, expand=True)
    return atlas.crop((x, y, x + w, y + h))


def dotted(n: int) -> str:
    """A count as the docs write it: 1.234.567."""
    return f"{n:,}".replace(",", ".")


def webp(image: Image.Image, quality: int) -> bytes:
    buffer = io.BytesIO()
    image.save(buffer, "WEBP", quality=quality, method=6)
    return buffer.getvalue()


def png(image: Image.Image) -> bytes:
    buffer = io.BytesIO()
    image.save(buffer, "PNG", optimize=True)
    return buffer.getvalue()


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("client", type=Path)
    parser.add_argument("--rev", default="b903f6eb")
    args = parser.parse_args()
    rev = subprocess.run(["git", "-C", str(args.client), "rev-parse", "--short=8", args.rev], capture_output=True, check=True, text=True).stdout.strip()
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / "avatars").mkdir(exist_ok=True)
    rows: list[tuple[str, str, str, int, str, str, str]] = []

    def write(name: str, data: bytes, source: str, source_bytes: bytes, what: str) -> None:
        (OUT / name).write_bytes(data)
        size = Image.open(io.BytesIO(data)).size
        rows.append((name, source, f"{size[0]}×{size[1]}", len(data), what, sha(source_bytes), sha(data)))

    for name, source, what in COPIES:
        data = git_bytes(args.client, rev, BUNDLE + source)
        write(name, data, source, data, what)

    # The card faces on one sheet: frame N at column N mod 13, row N div 13 (N = the client's CARDS_CODE index, 52 the back).
    cards_png = git_bytes(args.client, rev, BUNDLE + CARDS_PNG)
    cards_plist = git_bytes(args.client, rev, BUNDLE + CARDS_PLIST)
    atlas = Image.open(io.BytesIO(cards_png)).convert("RGBA")
    frames = plistlib.loads(cards_plist)["frames"]
    if sorted(frames) != sorted(f"{n}.png" for n in range(53)):
        sys.exit("cards.plist: not the 53 frames 0..52")
    sheet = Image.new("RGBA", (CARD_W * CARD_COLUMNS, CARD_H * CARD_ROWS), (0, 0, 0, 0))
    for n in range(53):
        face = frame(atlas, frames[f"{n}.png"])
        if face.size != (CARD_W, CARD_H):
            sys.exit(f"card {n}: {face.size}")
        sheet.alpha_composite(face, ((n % CARD_COLUMNS) * CARD_W, (n // CARD_COLUMNS) * CARD_H))
    write("cards.webp", webp(sheet, 90), f"{CARDS_PNG} + cards.plist", cards_png,
          "53 mặt lá của game trên một tấm 13 × 5 ô 128×172: lá N (thứ tự CARDS_CODE của client, Config3966.ts:393 — "
          "chất ♥ ♦ ♣ ♠, hạng A..K) ở cột N mod 13, hàng N div 13; lá 52 là lưng bài. WebP q90.")

    # The avatars, one file each.
    avatar_png = git_bytes(args.client, rev, BUNDLE + AVATAR_PNG)
    avatar_frames = plistlib.loads(git_bytes(args.client, rev, BUNDLE + AVATAR_PLIST))["frames"]
    avatars = Image.open(io.BytesIO(avatar_png)).convert("RGBA")
    for n in range(1, 21):
        face = frame(avatars, avatar_frames[f"avatar_{n:02d}.png"])
        write(f"avatars/avatar_{n:02d}.webp", webp(face, 88), f"{AVATAR_PNG} + avatar.plist (avatar_{n:02d})", avatar_png,
              f"Ảnh đại diện {n} của game (người chơi có |id mod 20| + 1 = {n}).")

    # The table: the client's left half and its mirror, side by side, made smaller.
    for name, source, what in (("table.webp", TABLE, "Mặt bàn chung (nỉ xanh, viền vàng)"), ("table_solo.webp", TABLE_SOLO, "Mặt bàn riêng (solo)")):
        half_bytes = git_bytes(args.client, rev, BUNDLE + source)
        half = Image.open(io.BytesIO(half_bytes)).convert("RGBA")
        whole = Image.new("RGBA", (half.width * 2, half.height), (0, 0, 0, 0))
        whole.paste(half, (0, 0))
        whole.paste(half.transpose(Image.Transpose.FLIP_LEFT_RIGHT), (half.width, 0))
        whole = whole.resize((TABLE_WIDTH, round(whole.height * TABLE_WIDTH / whole.width)), Image.Resampling.LANCZOS)
        write(name, webp(whole, 86), source, half_bytes,
              f"{what}: nửa trái của client và ảnh lật của nó ghép thành cả bàn (client tự lật nửa phải), thu về rộng {TABLE_WIDTH}. WebP q86.")

    backdrop_bytes = git_bytes(args.client, rev, BUNDLE + BACKDROP)
    backdrop = Image.open(io.BytesIO(backdrop_bytes)).convert("RGB")
    backdrop = backdrop.resize((BACKDROP_WIDTH, round(backdrop.height * BACKDROP_WIDTH / backdrop.width)), Image.Resampling.LANCZOS)
    write("backdrop.webp", webp(backdrop, 72), BACKDROP, backdrop_bytes,
          f"Nền phòng kho báu sau bàn chơi (tên tệp gốc của client viết sai \"backgound\"), thu về rộng {BACKDROP_WIDTH}. WebP q72.")

    total = sum(row[3] for row in rows)
    lines = [
        "# Ảnh Xì Hoàng Gia — nguồn trong client",
        f"Ngày: 2026-11-11 · Trạng thái: 🟢 HIỆN HÀNH — {len(rows)} ảnh của Xì Hoàng Gia (gid 422) cho trang admin (`src/XiDach.tsx`), "
        f"tổng {dotted(total)} byte; mỗi tệp: nguồn, cỡ, sha256 nguồn và sha256 bản ra.",
        "",
        f"- **Nguồn**: repo client, đọc từ đối tượng git ở commit `{rev}` (không đọc thư mục làm việc); đường dẫn tính từ "
        f"`{BUNDLE}`.",
        "- **Dựng lại**: `python -B tools/xidach_admin_art.py <repo client> --rev " + rev + "` ghi lại đúng các byte này.",
        "- **Chép nguyên byte**: logo, khay bài, huy hiệu kết quả, các khung và chữ (sha256 nguồn = sha256 bản ra).",
        "- **Cắt từ atlas theo plist**: mặt lá (`cards.plist`, 11 khung lưu xoay một phần tư theo chiều kim đồng hồ được xoay lại) và ảnh "
        "đại diện (`avatar.plist`). Server gọi ảnh đại diện của người chơi là `avatar_` + (|id mod 20| + 1) "
        "(`Platform.GameHost/Realtime/Avatars.cs`), client vẽ đúng khung đó; trang tính như vậy.",
        "- **Thu nhỏ cho trang** (WebP): mặt bàn (hai nửa ghép) và nền phòng. Không chép gì in thương hiệu nhà vận hành cũ.",
        "",
        "| Tệp | Nguồn | px | byte | Hình gì | sha256 nguồn | sha256 bản ra |",
        "|---|---|---|---|---|---|---|",
    ]
    for name, source, size, length, what, source_sha, out_sha in rows:
        lines.append(f"| `{name}` | `{source}` | {size} | {dotted(length)} | {what} | `{source_sha}` | `{out_sha}` |")
    (OUT / "SOURCES.md").write_bytes(("\n".join(lines) + "\n").encode("utf-8"))
    print(f"{len(rows)} files, {total} bytes -> {OUT}")


if __name__ == "__main__":
    main()
