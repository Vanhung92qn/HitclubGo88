# Thiết kế — Lô Đề (gid 302) và Lô Đề Nhanh / Siêu Tốc (gid 303)

Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — **ĐỀ XUẤT; chủ dự án đã chốt Q1, Q2, Q3 (phần 303), Q5 — còn chờ Q3 (phần 302),
Q4, Q6, Q7 và lệnh bắt đầu** (§15); hợp đồng dây:
`HOP-DONG-LO-DE.md`. Làn `game/lode`, worktree `C:\game-lode`.

## Mục lục
0. Tóm tắt · 1. Phạm vi · 2. Họ game và bản game · 3. Kiến trúc · 4. Luật thuần `Games.LoDe` · 5. Kỳ quay và lịch ·
6. Lược đồ · 7. Đường tiền · 8. Cổng REST + WS · 9. Live, chat, xếp hạng · 10. Đối soát · 11. Can thiệp (P8) · 12. Vá client ·
13. Kế hoạch từng bước · 14. Rủi ro · 15. Câu hỏi cho chủ dự án · 16. Tệp dùng chung bị đụng · 17. Thuật ngữ mới

---

## 0. Tóm tắt

Lô Đề là **game nhà cái theo kỳ quay**: người chơi mua **vé** (một loại cược + một danh sách số + tiền mỗi con) cho **một kỳ**;
kỳ đóng thì có **bảng giải** (ĐB … G7/G8); vé được so với bảng giải, thắng thì nhà cái trả `tiền mỗi con × tỷ lệ × số nháy`.
Không cân cửa, không phế. Hai bản cùng họ:

| | Lô Đề Nhanh (303, `lodesieutoc`) | Lô Đề (302, `lode`) |
|---|---|---|
| Kỳ | 3 dòng kỳ máy quay, id = số giây (đề xuất 60 / 180 / 300) | mỗi **đài** (tỉnh) mỗi **ngày**, 3 miền |
| Bảng giải | khuôn Bắc, 27 số | Bắc 27 số; Trung/Nam 18 số (có G8) |
| Đặt | một bước, chỉ kỳ đang mở | hai bước (xem trước + xác nhận), tới 6 ngày trước |
| Nguồn kết quả | **RNG mật mã của server** (máy quay — không có gì để lấy từ ngoài) | **RNG mật mã, tự quay theo lịch thật** (chủ dự án chốt 2026-10-28, §15 Q2) |
| Live | trong `/time-left` | WS live riêng |

Năm quyết định đề xuất:
1. **Làm 303 trước** (tự chứa, giống Sicbo: kỳ máy, RNG, không phụ thuộc ngoài), **302 sau** khi chốt nguồn kết quả.
2. **DB là sự thật + người lái thuê quyền** đúng khuôn Sicbo/Tài Xỉu: bảng kỳ + vé riêng (`game.lode_*`), `game.lease`, chuyển trạng
   thái có điều kiện, trigger chỉ khẳng định.
3. **Kết quả rút lúc ĐÓNG kỳ**, trong giao dịch đóng (sau khi tập vé đã đóng băng) — như Tài Xỉu, nên can thiệp P8 nhìn được tiền
   cược; không có MD5 (client 302 có `/md5` nhưng không gọi — `HOP-DONG-LO-DE.md` §3.1).
4. **Tiền:** mỗi vé = một giao dịch `Bet` (ví → ký quỹ của kỳ); mỗi kỳ = MỘT giao dịch `Settle` (ký quỹ → người thắng, phần còn lại
   ↔ `house_capital`), **chỉ sau khi client đã diễn xong kết quả** — số dư `310` không lộ kết quả sớm.
5. **Tỷ lệ, `pay_number`, chữ hướng dẫn là DỮ LIỆU server** (client không ghi cứng số nào): bảng `game.lode_category`, tỷ lệ chụp
   vào từng vé lúc đặt. Đề xuất số ở §4.3, chờ duyệt.

## 1. Phạm vi

**Trong (bước 1–4):** 303 chơi đầu–cuối với client thật: chọn dòng kỳ, 13 loại cược, đặt vé, máy quay, lịch sử vé thắng/thua/huỷ,
kết quả các kỳ, thống kê số, top thắng ngày, chat, số dư sảnh; công tắc game; đối soát; nén sổ cái.
**Trong (bước 5):** 302 theo §15 Q2–Q3.
**Ngoài (đề xuất làm sau, có bước riêng):** can thiệp P8 (§11, bước 6); bot/tên ảo chat + top (THIET-KE-BOT-CHUNG §1 — bản 1 chỉ người
thật); dòng Lô Đề trong popup "Lịch sử chơi" của sảnh; vé phòng `lode_ticket` (client không vẽ).

## 2. Họ game và bản game (`CLAUDE.md §2`)

- **Họ `LoDe`** — dùng chung: luật thuần `backend/src/Games.LoDe` (bảng giải, loại cược, xét vé, quyết toán, rút bảng giải), bảng
  `game.lode_*` (cột `game_id`), loại ký quỹ / tham chiếu sổ cái, nén P7b, đối soát.
- **Bản** (thư mục con, mang gid): `Games/LoDe/SieuToc/` (gid 303: dòng kỳ, `/time-left`, `/analytics`…) và `Games/LoDe/Classic/`
  (gid 302: đài, lịch theo ngày, đặt hai bước, live). Hai bản có từ đầu ⇒ tách ngay, tầng họ không ghi cứng gid.

## 3. Kiến trúc

```
                      PostgreSQL — sự thật duy nhất
  game.lease(303|302) · game.game_switch · game.lode_draw · game.lode_ticket · game.lode_category · ledger.*
       ▲ đóng (rút bảng giải) / quyết toán / huỷ — có điều kiện      ▲ một vé = một giao dịch Bet
 ┌─────┴────────────── gamehost giữ quyền lái ─┴──────────────────────┐   ┌── gamehost khác ──┐
 │ LoDeDriver (mỗi bản một lease): mở kỳ · đóng+rút · quyết toán      │   │ REST + WS chat    │
 │ REST /lodesieutoc/* · /lode/*  (minimal API, như SicboRest)        │   │ (đọc DB)          │
 │ WS chat /lodesieutoc/ws · /lode/ws ; WS live /lode/live (302)      │   └───────────────────┘
 └────────────────────────────────────────────────────────────────────┘
   sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 sảnh (client Lô Đề nghe 310 — hợp đồng §1.5)
```

- Cùng tiến trình `gamehost` như Sicbo (ảnh `api` không mang mã game). Caddy: `handle /lode/*` và `handle /lodesieutoc/*` → `gamehost`.
- Phương án đã cân (như THIET-KE-SICBO §3): actor RAM là sự thật (chết mất kỳ) / Redis (thêm hạ tầng) / **DB + lease** ✅.

## 4. Luật thuần `Games.LoDe` (không I/O, không đồng hồ, RNG tiêm vào)

### 4.1 Bảng giải (`PrizeSheet`)
| Khuôn | ĐB | G1 | G2 | G3 | G4 | G5 | G6 | G7 | G8 | Số lô |
|---|---|---|---|---|---|---|---|---|---|---|
| Bắc (`North`) — 303 và 302 Bắc | 1×5 | 1×5 | 2×5 | 6×5 | 4×4 | 6×4 | 3×3 | 4×2 | — | **27** |
| Trung/Nam (`Central`/`South`) | 1×6 | 1×5 | 1×5 | 2×5 | 7×5 | 1×4 | 3×4 | 1×3 | 1×2 | **18** |

(số giải × số chữ số). Khuôn Bắc khớp scene 303 (G7 4 · G6 3 · G5 6 · G4 4 · G3 6 · G2 2 · G1 1, hợp đồng §2.3). Rút bảng giải =
mỗi chữ số đều 0–9 từ `IRandomSource` (nguồn mật mã ở host, `RandomNumberGenerator`).

### 4.2 Loại cược (`BetKind`) — nghĩa đề xuất, chờ chốt (§15 Q4)
"Lô" của một giải = 2 (hay 3) chữ số cuối của giải đó. "Nháy" = số lần khớp.

| `BetKind` | Mã client | Số | Thắng khi | Trả |
|---|---|---|---|---|
| `AnyPrize2` | Lô 2 số / `loto_2so` | 2 | lô 2 số của **mọi giải** khớp | đơn vị × tỷ lệ × **nháy** |
| `AnyPrize3` | Lô 3 số / `loto_3so` | 3 | 3 số cuối của mọi giải ≥ 3 chữ số (Bắc 23, Trung/Nam 17) | × nháy |
| `AllOf(2/3/4)` | Xiên 2/3/4 (`loxien_*`), Đá 2/3/4 (`loda`) | 2 | **mọi** số của vé đều có trong lô 2 số | một lần |
| `NoneOf(4/8/10)` | Trượt 4/8/10 (`lotruot*`) | 2 | **không** số nào có trong lô 2 số | một lần |
| `SpecialTens` / `SpecialUnits` | Đầu / Đuôi (`dauduoi_*`) | 1 | chữ số hàng chục / đơn vị của 2 số cuối ĐB | một lần |
| `Special2` | Đề Đặc Biệt (`de_dacbiet`) | 2 | 2 số cuối ĐB | một lần |
| `Head2` | Đề Đầu (`de_dau`) | 2 | Bắc: 2 số cuối **G1**; Trung/Nam: **G8** | một lần |
| `HeadAndSpecial2` | Đánh Đầu Đuôi (Nam) | 2 | G8 và/hoặc 2 số cuối ĐB (thanh toán 2) | × nháy (0–2) |
| `Special3` | 3 Càng (Bắc), 3 Càng Đuôi (Trung), Xỉu Chủ Đuôi | 3 | 3 số cuối ĐB | một lần |
| `Head3` | 3 Càng Đầu (Trung), Xỉu Chủ Đầu | 3 | **G7** (3 chữ số) | một lần |
| `HeadAndSpecial3` | 3 Càng Đầu-Đuôi (Trung), Xỉu Chủ Đầu-Đuôi | 3 | G7 và/hoặc 3 số cuối ĐB (thanh toán 2) | × nháy (0–2) |

Mỗi số trong vé thắng độc lập (trừ `AllOf`/`NoneOf`: cả vé một kết cục). Chi phí vé = `đơn vị × pay_number × n` (n = số con; `AllOf`,
`NoneOf` có n = 1) — đúng công thức client (hợp đồng §2.6).

### 4.3 Tỷ lệ đề xuất (tính chính xác, bảng giải đều) — chờ duyệt (§15 Q5)
`RTP` = tiền trả kỳ vọng / tiền cược. Nhà cái có lợi ở **mọi** loại (RTP < 100 %).

| Loại | Bắc (303, 302 Bắc): `pay_number` · tỷ lệ · RTP | Trung/Nam: `pay_number` · tỷ lệ · RTP |
|---|---|---|
| Lô 2 số | 27 · 98 · 98,0 % | 18 · 98 · 98,0 % |
| Lô 3 số | 23 · 950 · 95,0 % | 17 · 950 · 95,0 % |
| Xiên/Đá 2 · 3 · 4 | 1 · 17 · 93,3 % — 1 · 75 · 92,2 % — 1 · 350 · 93,5 % | 1 · 36 · 94,0 % — 1 · 240 · 93,8 % — 1 · 1.700 · 94,4 % |
| Trượt 4 · 8 · 10 | 1 · 2,9 · 96,3 % — 1 · 9 · 94,7 % — 1 · 16 · 93,0 % | 1 · 2 · 95,9 % — 1 · 4,3 · 95,9 % — 1 · 6,4 · 96,1 % |
| Đầu / Đuôi | 1 · 9,8 · 98,0 % | như Bắc |
| Đề ĐB · Đề Đầu | 1 · 98 · 98,0 % | như Bắc; Đầu-Đuôi (Nam) 2 · 98 · 98,0 % (cả ba con `de` Nam **cùng tỷ lệ** — lỗi L4) |
| 3 Càng / Xỉu Chủ | 1 · 950 · 95,0 % (Đầu-Đuôi: 2 · 950) | như Bắc |

- Tỷ lệ lưu **số nguyên phần vạn** (`rate_bp`, 98 → 980.000; 2,9 → 29.000); trên dây là số (`98`, `2.9`). Trả = `⌊đơn vị × rate_bp ×
  nháy / 10.000⌋` — phần lẻ ở lại ký quỹ và về `house_capital` trong cùng bút toán quyết toán (không đồng nào bốc hơi, quy tắc 8).
- Rủi ro lớn nhất một vé (trần client 900 tr): 3 càng 900 tr × 950 = **855 tỷ xu** ≤ 2^53 − 1. Lab xu ảo — chấp nhận.
- Danh mục nhóm theo miền (302): Bắc = Bao Lô, Lô Xiên, Đầu Đuôi, Đánh Đề, 3 Càng, Lô Trượt; Trung = Bao Lô, Lô Đá, Đầu Đuôi, Đánh
  Đề, 3 Càng, Lô Trượt; Nam = Bao Lô, Lô Đá, Đầu Đuôi, Đánh Đề, Xỉu Chủ, Lô Trượt (**không** 3 Càng — lỗi L5). 303 = 6 nhóm khuôn Bắc.
- `guide` mỗi con: hai câu trở lên, có `{{ODDS}}` (hợp đồng §2.5); chữ do agent soạn theo §4.2, chủ dự án duyệt cùng Q4.

### 4.4 Xét nhận vé (`TicketAdmission`) — server kiểm lại mọi thứ client đã kiểm
Đúng độ dài chữ số, không trùng, số con trong [ít nhất; nhiều nhất] của loại (hợp đồng §2.12); `amount_one` nguyên ≥ 1.000;
`amount == amount_one × pay_number × n` **đúng từng đồng** (lệch ⇒ từ chối, không tự sửa); tổng ≤ 900.000.000; `category_id` thuộc
danh mục đúng miền/bản; kỳ còn mở theo **đồng hồ DB**. Đề xuất không thêm trần theo số mỗi kỳ (§15 Q6).

### 4.5 Quyết toán (`Settlement`)
`Settle(sheet, tickets) → {mỗi vé: nháy, số về (numbers_win), giải trúng (resultWin), tiền trả}` + `HouseNet = Σcost − Σtrả`.
Tất định, chạy lại được trong đối soát. Cùng hàm cho người lái, đối soát, lịch sử và can thiệp P8.

## 5. Kỳ quay và lịch

### 5.1 Lô Đề Nhanh (303)
- Dòng kỳ `P` giây (đề xuất 60/180/300 — §15 Q3). Kỳ thứ k của ngày nghiệp vụ D (`Asia/Ho_Chi_Minh`, qua `BusinessCalendar`) đóng
  lúc `đầu ngày D + k·P`; mã kỳ `D:yyyyMMdd + "-" + k:0000` (vd `20261028-0754`).
- Vé cho kỳ k nhận từ lúc kỳ k−1 đóng tới lúc kỳ k đóng (`clock_timestamp() < closes_at`, kiểm trong trigger chèn vé).
- **Đóng** (một giao dịch): `status 1 → 2`, rút bảng giải (thứ tự ưu tiên P8 §11 > RNG), lưu bảng. **Cửa sổ quay** `R = 18 s`
  (hợp đồng §2.4): `/time-left` trả `status 1`, `current = k`, `result[0]` = bảng của k. **Quyết toán** lúc `closes_at + R` (`2 → 3`).
- Người lái trễ: không vé nào vào sau `closes_at` (DB chặn) nên rút muộn vẫn công bằng; khi kỳ đã quá giờ đóng mà chưa có bảng,
  `/time-left` vẫn trả `status 0, timeleft 0` (client hỏi lại sau 0,5 s) — không bao giờ `status 1` khi chưa có `result[0]`.
- Server chết: sống lại ⇒ đóng + rút + quyết toán bù theo thứ tự; không có "huỷ-hoàn vì lỡ giờ" (khác Sicbo — Sicbo rút lúc mở).
  Huỷ-hoàn (`2 → 4` hoặc `1 → 4`) chỉ khi lỗi không sửa được hoặc admin ra lệnh.
- ~2.208 kỳ/ngày (1.440 + 480 + 288): kỳ không có vé đóng/quyết toán **không** ghi sổ cái (chỉ đổi trạng thái).

### 5.2 Lô Đề (302) — phụ thuộc §15 Q2/Q3
- Danh mục đài theo thứ trong tuần (`game.lode_station`: mã, tên, miền, các thứ, giờ xổ); kỳ = (ngày, đài); người lái giữ sẵn các kỳ
  `[hôm nay; hôm nay + 6]` ở trạng thái mở (client cho đặt tới +6 ngày).
- **Phương án A — tự quay theo lịch thật** (✅ chủ dự án chọn 2026-10-28; B và C dưới đây chỉ còn là hồ sơ): giờ xổ Nam 16:15, Trung 17:15, Bắc 18:15; đóng = giờ xổ (giờ đóng: §15 Q3);
  rút bảng giải lúc đóng; WS live **diễn dần** từng số (G8/G7 → G1 → ĐB, ~15 phút); `/results` trả "chưa có" cho tới khi diễn xong;
  quyết toán lúc diễn xong.
- **Phương án B — kết quả xổ số thật**: đóng ở giờ xổ; lấy bảng giải từ một nguồn công khai sau khi đài xổ xong; live = chuyển tiếp
  dần theo nguồn; nguồn hỏng/chậm ⇒ kỳ đứng ở `2` (vé "Đang chờ") rồi quyết toán khi có, quá hạn (vd 24 h) ⇒ huỷ-hoàn. Thêm phụ thuộc
  mạng ngoài + bộ đọc phải chống giả/nhầm (kiểm khuôn, hai nguồn khớp nhau); can thiệp P8 không áp được.
- **Phương án C** — A và B có công tắc mỗi miền.

## 6. Lược đồ (một migration, số thứ tự sau mọi migration trên `main` lúc gộp — hiện `main` tới V094)

| Bảng | Khoá | Cột chính | Ràng buộc |
|---|---|---|---|
| `game.lode_draw` | `id` identity | `game_id` (302/303), `stream` (303: 60/180/300; 302: mã đài), `draw_key`, `business_day`, `status` (1 mở · 2 đã rút · 3 quyết toán · 4 huỷ), `opens_at`, `closes_at`, `reveal_ends_at`, `sheet` (mảng số theo khuôn), `drawn_by` (rng/override/auto_lose), `stake_total`, `returned_total`, `settled_at`, `voided_at` | `UNIQUE(game_id, stream, draw_key)`; một kỳ mở mỗi (game, stream, draw_key); `sheet` NULL ⇔ status 1; khuôn đúng số giải/chữ số (trigger khẳng định); chuyển 1→2→3, 1→4, 2→4 (trigger như V006) |
| `game.lode_ticket` | `id` identity | `draw_id`, `player_id`, `login_id`, `category_id`, `bet_kind`, `numbers text[]`, `unit`, `cost`, `rate_bp`, `pay_number`, `request_key uuid` UNIQUE, `placed_at`, `hits`, `returned` | chỉ chèn khi kỳ status 1 và `clock_timestamp() < closes_at` (trigger); `cost = unit × pay_number × n` (CHECK); `unit ≥ 1000`; số đúng độ dài; `hits/returned` ghi một lần ở quyết toán |
| `game.lode_category` | `(game_id, region, id)` | `type`, `code`, `name`, `ord`, `bet_kind`, `pay_number`, `rate_bp`, `guide`, `enabled` | seed theo §4.3 sau khi duyệt; `platform_app` chỉ đọc (admin sửa sau ở P8) |
| `game.lode_station` (302) | `code` | `name`, `region`, `weekdays`, `draw_time` | seed theo §15 Q3 |
| `ledger.account_kind` + 1 dòng | — | `LoDeDrawEscrow` (không âm, không singleton) | như V014 |
| `game.lease`, `game.game_switch` + dòng 302, 303 | — | switch chèn **ĐÓNG** | V012 |

`AccountKind` + `LoDeDrawEscrow`, `LedgerReferenceKind` + `LoDeDraw` (Core, chỉ thêm, số kế tiếp lúc gộp). Quyền `platform_app`:
`SELECT/INSERT`, `UPDATE` theo cột, không `DELETE`. Chat dùng lại `game.chat_message` (`game_id` 302/303 — kiểm lại trần 50 ký tự
khi soạn bước 3).

## 7. Đường tiền (`CLAUDE.md §3`)

| Bước | Giao dịch | Bút toán | Khoá chống trùng |
|---|---|---|---|
| Đặt vé | `Bet`, tham chiếu `(LoDeDraw, draw.id)` | `player_main` −cost; `lode_draw_escrow(draw)` +cost | `ld:bet:{request_key}` |
| Quyết toán | `Settle` | escrow −Σcost; mỗi người thắng +Σtrả; `house_capital` ±(Σcost − Σtrả) | `ld:settle:{draw}` |
| Huỷ-hoàn | `VoidRefund` | escrow −Σcost; mỗi người +cost | `ld:void:{draw}` |

- **Một POST = một vé = một nghiệp vụ.** Client không gửi mã yêu cầu (hợp đồng §2.6, §3.5) ⇒ server sinh `request_key` (uuid) **khi
  nhận POST**, trước mọi I/O. Kết quả không rõ (timeout lúc có thể đã commit) ⇒ server tự gửi lại **cùng khoá** rồi mới trả lời; cấm
  thử lại bằng khoá mới (quy tắc 10). Bấm hai lần = hai vé (đúng bản gốc).
- Giao dịch vé: `SELECT … FOR SHARE` kỳ, kiểm còn giờ (đồng hồ DB), login còn sống, số dư dưới khoá ⇒ chèn vé + bút toán (quy tắc 2, 11).
  Trả `"Đánh đề thành công"` **sau COMMIT** (quy tắc 19). Thiếu tiền / hết giờ / sai luật ⇒ HTTP 4xx `{msg}` tiếng Việt, chưa ghi gì.
- Quyết toán: câu đầu là `UPDATE … SET status = 3 WHERE id = $1 AND status = 2 AND now ≥ reveal_ends_at` (quy tắc 18); phanh trong
  giao dịch: escrow dưới khoá = Σcost; tính lại bằng `Games.LoDe.Settlement` từ bảng giải đã lưu; `Σtrả + house_delta = Σcost`.
- Khoá dòng tăng dần `account_id`; `house_capital` sau mọi người chơi (một dòng nóng, ≤ ~1 quyết toán/giây khi đủ ba dòng kỳ có vé).
- Tiền chỉ về ví lúc `reveal_ends_at` ⇒ `310` không lộ kết quả trước khi máy quay diễn xong.

## 8. Cổng REST + WS (gamehost)

- Minimal API như `SicboRest.cs`: tiền tố `/lodesieutoc/` và `/lode/` (302 gộp "//" — hợp đồng §1.2); xác thực `Authorization` thô qua
  `IIdentityService.AuthenticateAccessTokenAsync`; lỗi luôn JSON `{msg}` (hết hạn: HTTP 401 `{"msg":"Token Không được xác thực"}`);
  đọc DB qua `DatabaseWork.BoundedAsync`; mọi ô `[JsonPropertyName]`, khung vàng mỗi trả lời.
- Cấu hình từ xa: `GET /lodesieutoc/config` và `GET /lode/config` = base64 của `{sport_domain, ws_sport_domain, api_domain}`.
- get-bid: thêm `lodeConfigs {lodeEndpoint, lodesieutocEndpoint, lodeWsEndpoint}` vào `BootWireModels` (`Platform.Api`) + test vàng.
- WS chat: `/lodesieutoc/ws`, `/lode/ws` — `login` xác thực một lần, sau đó quét phiên như `LoginSweep`; phát lại tin trong phòng;
  bỏ qua `{c:"p"}`. WS live 302: `/lode/live`.
- Công tắc đóng ⇒ người lái không mở kỳ mới; `POST /order` trả `{msg}` "Trò chơi đang bảo trì"; đọc vẫn chạy.

## 9. Live, chat, xếp hạng
- `/winner-list`: lãi ròng trong ngày nghiệp vụ (303) / khoảng ngày (302) từ vé đã quyết toán — **chỉ người thật** (kind 1; bỏ tài
  khoản thử khỏi bảng có thưởng nếu sau này có — THIET-KE-BOT-CHUNG §1.2).
- `/analytics`: tính từ N bảng giải gần nhất của dòng kỳ (chỉ đọc DB).
- Chat: người thật; client chặn < 20.000 xu và 1 tin/s, server chặn lại y hệt (đừng tin client).

## 10. Đối soát (`LedgerReconciler.LoDe.cs`, partial như `.Sicbo.cs`)
Escrow kỳ đã kết thúc = 0; escrow kỳ mở/đã rút = Σcost; tổng trả quyết toán = `Settlement` tính lại từ bảng giải đã lưu; delta
`house_capital` khớp; mọi vé của kỳ đã quyết toán có `returned`; lịch kỳ không đứng (kỳ quá `reveal_ends_at` + 60 s mà chưa quyết
toán ⇒ báo). `ClosedSwitchSql` + `game-status` học bảng `game.lode_draw`; nén P7b học `LoDeDraw`.

## 11. Can thiệp (P8, bước 6 — `TINH-NANG-CHO-PHEP.md`, `THIET-KE-ADMIN-CAN-THIEP.md`)
Móc sẵn từ bước 2: bảng giải quyết **trong giao dịch đóng** theo thứ tự `set kết quả (một kỳ)` > `auto thua (thanh %)` > `RNG`.
- **Set kết quả**: admin nhập ĐB (và tuỳ chọn cả bảng) cho kỳ kế của một dòng kỳ/đài; phần thiếu rút RNG.
- **Auto thua**: không gian bảng giải quá lớn để quét ⇒ rút **K bảng ứng viên** bằng RNG mật mã (như "K bộ chia ứng viên" của
  `THIET-KE-CAN-THIEP-GAME-BAI.md`), chấm `HouseNet` bằng `Settlement`, lấy lớn nhất; bảng nhìn tự nhiên vì là bảng RNG thật.
- Phanh hỏng ⇒ RNG (quy tắc 16); chỉ áp khi đăng ký đóng; audit cùng giao dịch. Phương án B của 302 không có can thiệp.

## 12. Vá client (`CLAUDE.md §7` — kỹ thuật, người chơi không thấy khác; ghi `VA-CLIENT.md`)
| # | Vá | Vì sao |
|---|---|---|
| V0 | `endpoints.json`: `lode.RemoteConfigURL`, `lodesieutoc.RemoteConfigURL` = `https://<host>/lode/config`, `…/lodesieutoc/config` | điểm cắm có sẵn |
| V1 | 302 tự gia hạn token mỗi 900 s như 303 (SC:458) và đọc đúng `data.accessToken` (L1, L3) | token 15 phút ⇒ quá 15 phút mọi lệnh lỗi |
| V2 | đường lỗi WS hai bản đọc `data.accessToken` thay `data.assToken` (L2) | đang ghi `"undefined"` vào `localStorage.user_token` |
Kiểm: e2e ngồi > 16 phút vẫn đặt vé; ép WS báo 500 ⇒ `localStorage.user_token` vẫn là token thật.

## 13. Kế hoạch từng bước (sau khi duyệt)
Theo `feedback`: deploy thẳng lab, soát đối kháng 1–2 vòng chỉ đường tiền, đột biến chỉ ở mã tiền mới, agent không chạy trọn bộ test.

1. **Luật thuần `Games.LoDe` + test** → verify: `Games.LoDe.Tests` xanh (khuôn bảng giải, 23 sub-mode ⇒ `BetKind`, xét vé, quyết toán
   theo từng loại, RTP §4.3 ghim bằng **phân số chính xác**) + đột biến: đưa G7 vào Lô 3 số Bắc ⇒ test RTP/số lô ĐỎ; trả `AllOf` theo nháy ⇒ ĐỎ.
2. **Migration + `LoDeDrawStore`** (đặt vé, đóng+rút, quyết toán, huỷ) → verify trên **PostgreSQL thật**: tổng bút toán = 0 mỗi giao
   dịch; vé sau `closes_at` bị trigger chặn; quyết toán hai lần ⇒ lần hai 0 dòng; cùng `request_key` khác nội dung ⇒ lỗi to; hai luồng
   đặt song song không âm ví; đếm `COUNT(*)` vé/bút toán sau mỗi kịch bản + đột biến: bỏ trigger giờ đóng ⇒ test ĐỎ; bỏ điều kiện
   `status = 2` ⇒ test trả hai lần ĐỎ; quyết toán trước `reveal_ends_at` ⇒ ĐỎ.
3. **303: người lái + REST + WS chat + cấu hình** (`Games/LoDe/SieuToc`, get-bid `lodeConfigs`, Caddy + `caddy-selftest.sh`) → verify:
   test vàng từng trả lời đúng hợp đồng §2 (tên ô, kiểu, `" - "`, id 11/12/13, đúng 6 nhóm); test người lái (lease, chết giữa cửa sổ quay
   ⇒ quyết toán đúng một lần; `status 1` không bao giờ thiếu `result[0]`) + đột biến: đổi `JsonPropertyName("timeleft")` ⇒ test vàng ĐỎ;
   `msg` lệch một ký tự ⇒ e2e ĐỎ.
4. **Vá client V0–V2 + build lại + deploy lab + e2e client thật** (buồng lái Chrome `e2e/cockpit/`) → verify: vào 303 từ sảnh, đặt đủ
   13 mã, xem máy quay, lịch sử thắng/thua/trượt, số dư `310` chỉ đổi sau cửa sổ quay, `/health/version` đúng commit, đối soát sạch, 0
   lỗi console; mở công tắc 303 khi chủ dự án cho.
5. **302** theo Q2/Q3 (đài, danh mục ba miền, đặt hai bước, live, `/results`, `/history`, `/winner-list`) → verify như bước 3–4 cho
   từng miền + live diễn dần đủ 27/18 số.
6. **Can thiệp P8** (§11 + trang admin) → verify: set ĐB ⇒ kỳ ra đúng ĐB, sổ cân; auto thua 100 % ⇒ `HouseNet` ≥ mọi ứng viên; phanh
   đọc lỗi ⇒ RNG + đột biến: đảo dấu `HouseNet` ⇒ ĐỎ.
7. Mỗi bước: `NHAT-KY.md`, bảng thuật ngữ `CLAUDE.md` (§17), `VAN-HANH.md` (công tắc, đối soát), `README.md`, commit tiếng Anh.

## 14. Rủi ro
- Hợp đồng chỉ đọc từ mã (không bắt gói được bản gốc) ⇒ năm điểm còn mở (hợp đồng §5) phải chốt bằng e2e client thật ở bước 4.
- 2.208 kỳ/ngày tạo dòng `lode_draw` dù không ai chơi (~800 nghìn dòng/năm) ⇒ nén P7b/xoá kỳ trống cũ vào bước 3.
- 302 phương án B: phụ thuộc mạng ngoài, dữ liệu sai = trả sai tiền thật trong sổ ⇒ cần hai nguồn đối chiếu.

## 15. Câu hỏi cho chủ dự án

### 15.1 Chủ dự án đã chốt (2026-10-28)
- **Q1** ✅ **303 trước, 302 sau.**
- **Q2** ✅ **302 tự quay RNG mật mã theo lịch thật** (phương án A, §5.2) — có can thiệp P8.
- **Q3 (phần 303)** ✅ **ba dòng kỳ 1 / 3 / 5 phút** (id 60/180/300), cửa sổ quay 18 s.
- **Q5** ✅ **bảng tỷ lệ + `pay_number` theo đề xuất §4.3.**

### 15.2 Còn chờ
- **Q3 (phần 302)** Đủ 3 miền theo lịch đài thật hay rút gọn (vd mỗi miền một đài/ngày)? Đóng cược đúng giờ xổ hay trước 15 phút?
  (Chỉ cần trước bước 5.)
- **Q4** Nghĩa từng loại cược ở §4.2 (nhất là Đề Đầu, Đầu-Đuôi, Lô Đá, Xỉu Chủ, 3 Càng Trung) — 303 chỉ dùng phần khuôn Bắc
  (Lô 2/3 số, Xiên, Trượt, Đầu/Đuôi, Đề Đầu = G1, Đề ĐB, 3 Càng).
- **Q6** Trần: chỉ trần client (≥ 1.000/con, ≤ 900 tr/vé) hay thêm trần mỗi số mỗi kỳ?
- **Q7** Bot/tên ảo trong chat + top: bản 1 không có (đề xuất), bàn riêng sau.
- **Lệnh bắt đầu** bước 1–4 (§13).

## 16. Tệp dùng chung bị đụng (báo lead trước khi gộp)
`Platform.Core/Ledger/LedgerPrimitives.cs` (thêm enum) · `Platform.Api/ClientConfig/BootWireModels.cs` + `ClientConfigEndpoints.cs` + test
vàng boot · `Platform.GameHost/Program.cs` · `deploy/caddy/Caddyfile` + `caddy-selftest.sh` · `LedgerReconciler.cs` (dòng gọi) ·
`ClosedSwitchSql` · lệnh `game-status` · nén P7b · repo client `build-templates/web-mobile/endpoints.json` + mã 2 bundle (V1–V2).

## 17. Thuật ngữ mới (thêm vào bảng cuối `CLAUDE.md` cùng commit mã)
| Tiếng Việt | Trong mã |
|---|---|
| Lô Đề (họ) / Lô Đề thường (302) / Lô Đề Nhanh – Siêu Tốc (303) | `LoDe` / `Classic` / `SieuToc` |
| kỳ quay / mã kỳ / dòng kỳ (303: 60/180/300 s) | `Draw` / `DrawKey` / `DrawStream` |
| bảng giải / giải (ĐB, G1…G8) / khuôn bảng giải | `PrizeSheet` / `Prize` (`Special`, `First`…`Eighth`) / `SheetLayout` |
| miền / đài | `Region` (`North`, `Central`, `South`) / `Station` |
| vé / loại cược (sub mode) / nhóm cược (`type`) / danh mục | `Ticket` / `BetKind` / `BetGroup` / `Category` |
| tiền mỗi con / số lô thanh toán / tỷ lệ "1 ăn N" / nháy | `UnitStake` / `PayCount` / `Rate` (`rate_bp`) / `Hits` |
| cửa sổ quay (diễn kết quả) | `RevealWindow` (`reveal_ends_at`) |
| xét nhận vé | `TicketAdmission` |
