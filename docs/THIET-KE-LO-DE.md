# Thiết kế — Lô Đề (gid 302) và Lô Đề Nhanh / Siêu Tốc (gid 303)

Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-10-28** (§15: Q2 đổi sang **kết quả xổ số thật** cho 302; còn
lại theo đề xuất); hợp đồng dây:
`HOP-DONG-LO-DE.md`. Làn `game/lode`, worktree `C:\game-lode`.

> 🔴 **Dây của 302 đã đổi 2026-12-27** (chat 27, gói 1). Luật nghiệp vụ (§4, §5, §7, §10, §11) vẫn đúng từng chữ; phần **dây** thì
> không: 302 chạy dây đời B của client Hitclub/Go88 — [`cong/go88/HOP-DONG-LO-DE.md`](cong/go88/HOP-DONG-LO-DE.md) §3 là nguồn.
> Đã **xoá** khỏi mã: WS live `/lode/live` và `LoDeLiveDrawing` (client đời B không có hộp live), `/winner-list` và Vinh danh ảo 302
> (`LoDeClassicVirtualTop`), hai đường trực tiếp của nguồn (`ILoDeLiveFeeds`). Phần 302 của §8 (REST Sunwin), §9 (live, `/winner-list`),
> §13 bước 5b và §19 nói về chúng là **lịch sử**. Chat trong bàn 302 (`lodeChatPlugin`) làm ở gói 3 của chat 27.

## Mục lục
0. Tóm tắt · 1. Phạm vi · 2. Họ game và bản game · 3. Kiến trúc · 4. Luật thuần `Games.LoDe` · 5. Kỳ quay và lịch ·
6. Lược đồ · 7. Đường tiền · 8. Cổng REST + WS · 9. Live, chat, xếp hạng · 10. Đối soát · 11. Can thiệp (P8) · 12. Vá client ·
13. Kế hoạch từng bước · 14. Rủi ro · 15. Câu hỏi cho chủ dự án · 16. Tệp dùng chung bị đụng · 17. Thuật ngữ mới ·
18. Bot chat và Vinh danh ảo (303) · 19. Vinh danh ảo và bot chat (302) · 20. Trang admin Lô Đề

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
| Nguồn kết quả | **RNG mật mã của server** (máy quay — không có gì để lấy từ ngoài) | **kết quả xổ số kiến thiết thật**, lấy từ hai nguồn công khai, chỉ quyết toán khi hai nguồn khớp (§5.2) |
| Chốt sổ | lúc kỳ đóng | **15 phút trước giờ xổ** (Nam 16:00, Trung 17:00, Bắc 18:00 — theo chữ của client, hợp đồng §3.3) |
| Live | trong `/time-left` | WS live riêng, chuyển tiếp từ nguồn |
| Can thiệp P8 | có (§11) | **không** — kết quả là của nhà nước |

Năm quyết định:
1. **Làm 303 trước** (tự chứa, giống Sicbo: kỳ máy, RNG, không phụ thuộc ngoài), **302 sau**.
2. **DB là sự thật + người lái thuê quyền** đúng khuôn Sicbo/Tài Xỉu: bảng kỳ + vé riêng (`game.lode_*`), `game.lease`, chuyển trạng
   thái có điều kiện, trigger chỉ khẳng định.
3. **303: kết quả rút lúc ĐÓNG kỳ**, trong giao dịch đóng (sau khi tập vé đã đóng băng) — như Tài Xỉu, nên can thiệp P8 nhìn được
   tiền cược; không có MD5 (client có `/md5` nhưng không gọi — `HOP-DONG-LO-DE.md` §3.1). **302: kỳ đóng lúc chốt sổ, bảng giải tới
   sau từ nguồn ngoài** (§5.2).
4. **Tiền:** mỗi vé = một giao dịch `Bet` (ví → ký quỹ của kỳ); mỗi kỳ = MỘT giao dịch `Settle` (ký quỹ → người thắng, phần còn lại
   ↔ `house_capital`), **chỉ sau khi client đã diễn xong kết quả** — số dư `310` không lộ kết quả sớm.
5. **Tỷ lệ, `pay_number`, chữ hướng dẫn là DỮ LIỆU server** (client không ghi cứng số nào): bảng `game.lode_category`, tỷ lệ chụp
   vào từng vé lúc đặt. Đề xuất số ở §4.3, chờ duyệt.

## 1. Phạm vi

**Trong (bước 1–4):** 303 chơi đầu–cuối với client thật: chọn dòng kỳ, 13 loại cược, đặt vé, máy quay, lịch sử vé thắng/thua/huỷ,
kết quả các kỳ, thống kê số, top thắng ngày, chat, số dư sảnh; công tắc game; đối soát; nén sổ cái.
**Trong (bước 5):** 302 với kết quả xổ số thật (§5.2): ba miền theo lịch đài thật, đặt hai bước tới +6 ngày, chốt sổ, lấy và đối
chiếu bảng giải, live chuyển tiếp, quyết toán, huỷ-hoàn khi không có kết quả.
**Ngoài (làm sau, có bước riêng):** can thiệp P8 cho 303 (§11, bước 6); bot/tên ảo chat + top (THIET-KE-BOT-CHUNG §1 — bản 1 chỉ
người thật, chủ dự án chốt Q7); dòng Lô Đề trong popup "Lịch sử chơi" của sảnh; vé phòng `lode_ticket` (client không vẽ).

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
 │ Chat 302: socket mini đời B (lodeChatPlugin), phòng chat live lõi  │   └───────────────────┘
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

### 4.2 Loại cược (`BetKind`) — đã chốt (§15 Q4)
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

### 4.3 Tỷ lệ (tính chính xác, bảng giải đều) — đã chốt (§15 Q5)
`RTP` = tiền trả kỳ vọng / tiền cược. Nhà cái có lợi ở **mọi** loại (RTP < 100 %). Số tính bằng phân số chính xác và ghim trong
`Games.LoDe.Tests/PaytableTests.cs` (bản đầu của bảng này làm tròn tay lệch 0,1 điểm ở Xiên 4 Bắc và Đá 3 — đã sửa theo test).

| Loại | Bắc (303, 302 Bắc): `pay_number` · tỷ lệ · RTP | Trung/Nam: `pay_number` · tỷ lệ · RTP |
|---|---|---|
| Lô 2 số | 27 · 98 · 98,0 % | 18 · 98 · 98,0 % |
| Lô 3 số | 23 · 950 · 95,0 % | 17 · 950 · 95,0 % |
| Xiên/Đá 2 · 3 · 4 | 1 · 17 · 93,3 % — 1 · 75 · 92,2 % — 1 · 350 · 93,4 % | 1 · 36 · 94,0 % — 1 · 240 · 93,9 % — 1 · 1.700 · 94,4 % |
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
danh mục đúng miền/bản; kỳ còn mở theo **đồng hồ DB**. Không thêm trần theo số mỗi kỳ (§15 Q6).

### 4.5 Quyết toán (`Settlement`)
`Settle(sheet, tickets) → {mỗi vé: nháy, số về (numbers_win), giải trúng (resultWin), tiền trả}` + `HouseNet = Σcost − Σtrả`.
Tất định, chạy lại được trong đối soát. Cùng hàm cho người lái, đối soát, lịch sử và can thiệp P8.

## 5. Kỳ quay và lịch

### 5.1 Lô Đề Nhanh (303)
- Dòng kỳ `P` giây (60/180/300 — §15 Q3). Kỳ thứ k của ngày nghiệp vụ D (`Asia/Ho_Chi_Minh`, qua `BusinessCalendar`) đóng
  lúc `đầu ngày D + k·P`; mã kỳ `D:yyyyMMdd + "-" + k:0000` (vd `20261028-0754`).
- Vé cho kỳ k nhận từ lúc kỳ k−1 đóng tới lúc kỳ k đóng (`clock_timestamp() < closes_at`, kiểm trong trigger chèn vé).
- **Đóng** (một giao dịch): `status 1 → 2`, rút bảng giải (thứ tự ưu tiên P8 §11 > RNG), lưu bảng. **Cửa sổ quay** `R = 18 s`
  (hợp đồng §2.4): `/time-left` trả `status 1`, `current = k`, `result[0]` = bảng của k. **Quyết toán** lúc `closes_at + R` (`2 → 3`).
- Người lái trễ: không vé nào vào sau `closes_at` (DB chặn) nên rút muộn vẫn công bằng; khi kỳ đã quá giờ đóng mà chưa có bảng,
  `/time-left` vẫn trả `status 0, timeleft 0` (client hỏi lại sau 0,5 s) — không bao giờ `status 1` khi chưa có `result[0]`.
- Server chết: sống lại ⇒ đóng + rút + quyết toán bù theo thứ tự; không có "huỷ-hoàn vì lỡ giờ" (khác Sicbo — Sicbo rút lúc mở).
  Huỷ-hoàn (`2 → 4` hoặc `1 → 4`) chỉ khi lỗi không sửa được hoặc admin ra lệnh.
- ~2.208 kỳ/ngày (1.440 + 480 + 288): kỳ không có vé đóng/quyết toán **không** ghi sổ cái (chỉ đổi trạng thái).
- Mỗi dòng kỳ chỉ một kỳ mở (V130) ⇒ người lái đóng kỳ k rồi mở k+1 **ngay trong cùng nhịp** (bước 3): lệnh mua rơi vào khe vài ms
  giữa hai việc bị từ chối "kỳ chưa mở" (client hiện `msg`), không mất tiền.

### 5.2 Lô Đề (302) — kết quả xổ số kiến thiết thật (chủ dự án chốt 2026-10-28)

**Lịch và kỳ.**
- Đài theo thứ trong tuần: bảng `game.lode_station` (mã **không có "-"** — hợp đồng §3.3; tên như nguồn; miền; các thứ; giờ xổ).
  Seed theo lịch hiện hành, đã đối chiếu 5/7 ngày với nguồn (24–28/10/2026, CN → thứ Tư: chưa đổi sau sáp nhập tỉnh 2025); thứ
  Năm, thứ Sáu theo lịch đã biết — ✅ bản lưu 29/10 của Minh Ngọc đủ bảy ngày: test `LoDeStationCalendarTests` đối chiếu lịch V132
  với mọi ngày hai nguồn hiện (40 đài-ngày, đủ 36 đài). Đài có trong lịch mà hai nguồn không cùng có bảng ⇒ 24 h sau giờ xổ huỷ-hoàn
  (log Warning); bảng nguồn có dưới một tên không đài nào của lịch xổ hôm đó ⇒ log Warning, mỗi tên-ngày một lần (`Unlisted`).

  | Thứ | Nam (xổ 16:15) | Trung (xổ 17:15) |
  |---|---|---|
  | CN | Tiền Giang, Kiên Giang, Lâm Đồng (Đà Lạt) | Kon Tum, Khánh Hòa, Thừa Thiên Huế |
  | 2 | Hồ Chí Minh, Đồng Tháp, Cà Mau | Phú Yên, Thừa Thiên Huế |
  | 3 | Bến Tre, Vũng Tàu, Bạc Liêu | Đắk Lắk, Quảng Nam |
  | 4 | Đồng Nai, Cần Thơ, Sóc Trăng | Đà Nẵng, Khánh Hòa |
  | 5 | Tây Ninh, An Giang, Bình Thuận | Bình Định, Quảng Trị, Quảng Bình |
  | 6 | Vĩnh Long, Bình Dương, Trà Vinh | Gia Lai, Ninh Thuận |
  | 7 | Hồ Chí Minh, Long An, Bình Phước, Hậu Giang | Đà Nẵng, Quảng Ngãi, Đắk Nông |

  Bắc: một kỳ mỗi ngày, xổ 18:15, tên đài "Miền Bắc" (agent chọn — nguồn không ghi tỉnh).
- Kỳ = (ngày, đài). Người lái giữ sẵn kỳ mở cho `[hôm nay; hôm nay + 7]`: client cho chọn tới +6 ngày, còn câu "hết giờ chốt sổ"
  của bước 1 `/order` mời đặt ngày xổ kế của đài — một tuần sau với đài xổ mỗi tuần một lần (soát bước 5b, LOW).
- **Chốt sổ** = giờ xổ − 15 phút (Nam 16:00, Trung 17:00, Bắc 18:00): kỳ `1 → 2`, chưa có bảng giải. Đặt sau mốc đó ⇒ bước 1 của
  `/order` trả `note` + ngày kế — đúng nhãn có sẵn của client (hợp đồng §3.3).

**Nguồn và đối chiếu.**
- Hai nguồn công khai, độc lập; thử 2026-10-28 lúc 18:53: cả hai đã có bảng của ngày và **khớp từng số** (Bắc ĐB 74175; Cần Thơ ĐB
  155455, G7 043, G8 59):
  - **Chính — RSS của xskt.com.vn**: `https://xskt.com.vn/rss-feed/mien-bac-xsmb.rss`, `…/mien-nam-xsmn.rss`, `…/mien-trung-xsmt.rss`
    (XML, 5–9 ngày gần nhất, số nối `" - "`, đài trong `[...]`). Lỗi dính chữ ở Trung/Nam: `"7: 0438: 59"` = G7 `043` + G8 `59`.
  - **Đối chiếu — Minh Ngọc**: `https://www.minhngoc.net.vn/ket-qua-xo-so/mien-bac.html` (`mien-nam`, `mien-trung`; trang theo
    ngày `/kqxs/<miền>/DD-MM-YYYY.html`). HTML có lớp `giaidb`, `giai1`…`giai8`, mỗi số một `<div>`, tên đài ở `td.tinh`.
- Bộ đọc mỗi nguồn trả **bảng giải đã kiểm khuôn** (đúng số giải × số chữ số, §4.1) hoặc lỗi — không bao giờ trả bảng thiếu hay mặc
  định (quy tắc 20). Mỗi lần đọc ghi `game.lode_sheet_fetch` (nguồn, miền, lúc đọc, mã HTTP, băm thân trả lời, số bảng đọc được,
  10 vấn đề đầu) để tra lại.
- **Chỉ quyết toán khi hai nguồn trả CÙNG một bảng** (so từng số). Lệch nhau ⇒ kỳ đứng ở `2`, báo; không bao giờ tự chọn một bên
  (phanh hỏng thì đóng, quy tắc 16). Lệnh vận hành có audit để chủ dự án xác nhận tay một bảng khi một nguồn chết lâu — **chưa làm**;
  tới khi có: chèn tay `sheet_from = 5` (`VAN-HANH.md`), người lái ghi vào kỳ và quyết toán ở lượt sau.
- Bảng hai nguồn khớp được **giữ mãi** ở `game.lode_sheet` (một dòng một đài-ngày, chỉ chèn); kỳ luôn lấy bảng từ đó. Hai nguồn đính
  chính sau khi đã giữ ⇒ log Error, bảng đã giữ đứng nguyên (vé có thể đã quyết toán theo nó), các đài-ngày khác của miền đi tiếp.
- Không có bảng khớp sau **24 giờ** kể từ giờ xổ ⇒ huỷ-hoàn kỳ (vé "Huỷ vé").
- Nhịp đọc (lịch sự với nguồn): trong cửa sổ xổ của miền (giờ xổ → +45 phút) mỗi nguồn **30 s** một lần (đúng lời User-Agent
  "twice a minute at most"; bản đầu ghi 20 s); ngoài cửa sổ mà còn kỳ chờ thì 10 phút một lần. Game mở thì miền còn được đọc **cả
  khi không có kỳ nào chờ**, từ giờ xổ tới khi mọi đài của ngày đều có bảng giữ: lịch kết quả của client hiện mọi đài, có kỳ hay không
  (chủ dự án 2026-10-29 — ngày đầu 302 không có kỳ Nam/Trung nên không đài Nam/Trung nào có kết quả). Game đóng bằng công tắc thì chỉ
  đọc cho kỳ còn dở (host trong test, công tắc đóng theo V130, không gọi nguồn thật). Timeout 20 s, tối đa 4 MB, User-Agent rõ ràng,
  không thử dồn.
- Bảng giải ghi vào kỳ **một lần** (NULL → giá trị, trigger khẳng định) rồi quyết toán ở lượt sau — kết quả đã công khai, không cần
  cửa sổ diễn như 303. Hai chốt ở DB (V132): kỳ 302 chỉ nhận **đúng bảng đã giữ** của đài-ngày đó và đúng nguồn của nó
  (`trg_lode_draw_assert_kept_sheet`, GAM02); kỳ 302 có bảng đã giữ **không huỷ được** (điều kiện nằm trong câu chuyển trạng thái của
  `LoDeDrawStore.VoidAsync`, quy tắc 18). Bảng đã giữ (đọc trước, hay xác nhận tay) được ghi vào kỳ chờ ở mọi lượt, không chờ lượt đọc.

**Live.** Trong cửa sổ xổ, `live-schedule` báo `RUNNING` cho đài đang xổ (giờ xổ → +45 phút, rồi `DONE`). WS live (`/lode/live`) hiện
đài **đã giữ bảng** (hai nguồn khớp, đủ giải) nguyên bảng; đài **còn đang quay** thì hiện dần số (chủ dự án 2026-10-31); ô chưa có số giữ
hoạt cảnh "…" của client. Gửi lúc mở, khi được hỏi (`command 1`) và **lại mỗi 3 s, đổi hay không**: popup live của
  client xoá bảng về "…" một giây sau khi socket mở (LC:921-928, `LodeResultLive.ts:84-88`) và mỗi lần mở lại (LC:901-906) — bản đầu chỉ
  gửi khi đổi nên bảng đã có vẫn hiện "…" tới khung kế (chủ dự án 2026-10-29: "load ~15 s"). `command 2` ⇒ `PONG`.

**Hiện dần số (`LoDeLiveDrawing`, chỉ để xem).** RSS của xskt và trang miền của Minh Ngọc không có số dở (mẫu 30/10: cả bảng hiện một lần),
nên số dở đọc từ đường trực tiếp mà chính trang của hai nguồn dùng; chủ dự án chốt 2026-10-31 dùng cả hai, đã biết điều khoản của xskt:

| Nguồn | Đường | Hình dạng (mẫu thật 31/10, `Pages/2026-10-31-live-*.gz`) |
|---|---|---|
| xskt | SSE `njs.xskt.com.vn/sse?channel=XSKTMN\|XSKTMT\|XSKTMB` | Nam, Trung: `{"kqxs":"HCM,LA,BP,HG:digits;mark\|…"}`, chữ số nối liền theo thứ tự quay G8 → ĐB. Bắc: `digits;mark` theo thứ tự G1 → G7 (102 chữ số), rồi mã lô dạng chữ (`3KP 6KP 8KP`), rồi `-ĐB` trước `;`. `-1` = nghỉ Tết |
| Minh Ngọc | `server-live20.minhngoc.net.vn/xstt/js_m1.js` (Nam), `js_m3.js` (Trung), `js_m2.js` (Bắc) | `kqxs.mn={run:1,tinh:"…",kq:{<id đài>:{lv,8,7,6:[…],…,0}}};`: `*` chưa quay, `+` đang quay. Bắc: `kqxs.mb`, một đài với id là thứ trong tuần, thêm khối `dt` (Vietlott, bỏ qua). `run:0` = không có kq. Hết quay vẫn `run:1` thêm vài phút |

- **Khi nào đọc:** chỉ trong `[giờ xổ, +ReadingWindow)` của miền **và** có người đang mở socket live (`Watch`). Một kết nối SSE một miền cho mọi
  người xem; Minh Ngọc đọc 5 s một lần (nhịp chậm nhất của chính trang). Không ai xem ⇒ không một yêu cầu nào.
- **Hiện gì:** mỗi giải, các số **liền từ trái** mà **cả hai nguồn đều đủ chữ số và bằng nhau** (`LiveBoard.Of`). Số dở không phải số. Client lọc chuỗi
  rỗng rồi điền từ trái (LC:862-873), nên có lỗ sẽ đẩy số sang ô sai. Giải chưa có số gửi `""`. Số đã hiện không lùi (bảng chỉ nhường bảng đủ số hơn hoặc bằng),
  nguồn nào reset thì bảng vẫn đứng; đổi ngày là xoá.
- **Không chạm tiền:** chỉ nằm trong bộ nhớ host, không vào `game.lode_sheet`, không vào kỳ, không vào vé. Tiền vẫn chờ bảng trọn hai nguồn khớp
  (`LoDeClassicDriver`); bảng đã giữ thắng bảng live. Nhiều host thì mỗi host tự đọc khi có người xem của nó.
- **Hỏng:** nguồn nào đổi hình dạng hay chết ⇒ log Warning một lần mỗi đợt (`Lô Đề live box: … did not read`), đọc lại, đài đó không hiện gì cho tới khi có
  bảng trọn, đúng như trước đợt này.
- **Mã đài:** bảng tĩnh `LiveStations` (35 đài, ngoài miền Bắc); `LoDeStationCalendarTests` đối chiếu với `game.lode_station`. Mã lạ của nguồn thì đài đó không hiện.

Phương án tự quay bằng RNG cho 302 đã cân và bỏ (2026-10-28): chủ dự án muốn đúng kết quả thật như người Việt vẫn chơi.

## 6. Lược đồ — `V130_lode.sql` (✅ bước 2, 2026-10-28)

Số **V130** là của làn (V100–V119 đã có làn khác giữ), dấu thời gian `20261029100000_LoDe` ⇒ áp sau V140 của main (đổi từ
`20261028130000` khi gộp main 2026-10-29: V131 phải cấp quyền cho `admin_board_reader` mà V140 tạo); V131 `20261029101000_LoDeCompaction`. Ba bảng của bước 2; ba
bảng của 302 (`lode_station`, `lode_sheet`, `lode_sheet_fetch`) + danh mục ba miền + chốt "kỳ chỉ nhận bảng đã giữ" ở **V132**
`20261029163000_LoDeClassic` (bước 5).

| Bảng | Khoá | Cột chính | Ràng buộc (V130) |
|---|---|---|---|
| `game.lode_draw` | `id` identity | `game_id` (302/303), `stream` (303: `60`/`180`/`300`; 302: mã đài), `draw_key` (303 `yyyyMMdd-NNNN`, 302 `yyyyMMdd`), `business_day`, `region` (1/2/3), `status` (1 mở · 2 đã đóng · 3 quyết toán · 4 huỷ), `opens_at`, `closes_at`, `settles_at`, `closed_at`, `settled_at`, `voided_at`, `sheet text[]`, `sheet_from` (1 rút · 2 admin đặt · 3 auto thua · 4 nguồn · 5 xác nhận tay), `drawn_at` | `UNIQUE(game_id, stream, draw_key)`; một kỳ mở mỗi dòng kỳ 303 (chỉ mục duy nhất từng phần); `sheet` vừa khuôn miền (`lode_sheet_fits`); không có `sheet` khi đang mở; 303 đã đóng ⇒ có `sheet`; quyết toán ⇒ có `sheet`; trigger khẳng định: chuyển 1→2→3, 1→4, 2→4 (2→2 chỉ để ghi `sheet` lần đầu), không đổi khoá/lịch, `sheet` ghi một lần, **đóng không trước `closes_at`, quyết toán không trước `settles_at`** (GAM05) |
| `game.lode_ticket` | `id` identity | `request_id uuid` UNIQUE, `draw_id`, `player_id`, `login_id`, `category_id`, `bet_kind`, `numbers text[]`, `unit_stake`, `pay_count`, `rate_bp`, `cost`, `placed_at`, `hits`, `returned` | chỉ chèn khi kỳ mở **và** `clock_timestamp() < closes_at` (trigger, khoá kỳ FOR SHARE — người lái trễ vẫn không lọt vé); `cost = unit_stake × pay_count × n` (CHECK; n = 1 cho kind 3–8); 1–10 số, cùng độ dài, không trùng (`lode_numbers_fit`); kết quả ghi một lần, chỉ khi kỳ đã quyết toán (trigger) |
| `game.lode_category` | `(game_id, region, id)` | `type`, `type_ord`, `group_name`, `code`, `name`, `ord`, `bet_kind`, `pay_count`, `rate_bp`, `guide`, `enabled` | seed 13 dòng của 303 (id 11/12/13 = trượt) theo §4.3; 302 seed ở bước 5; `platform_app` chỉ đọc |
| `ledger.account_kind` + 1 dòng | — | `26 lo_de_draw_escrow` (không âm, không singleton) | 24, 25 là của Baccarat, Rồng Hổ |
| `game.lease`, `game.game_switch` + dòng 302, 303 | — | switch chèn **ĐÓNG** | V012 |

`AccountKind.LoDeDrawEscrow = 26`, `LedgerReferenceKind.LoDeDraw = 13` (11, 12 là của Baccarat, Rồng Hổ — người gộp xếp lại nếu
cần). Quyền `platform_app`: `SELECT`; `INSERT`/`UPDATE` theo cột; không `DELETE`. `game-status` (`GameSwitchStore.StatusSql`) và
thông báo công tắc đóng (`ClosedSwitchSql`) đọc `game.lode_draw`; kiểm mồ côi của nén sổ cái học kind 26 và tham chiếu 13. Chat
**không** dùng `game.chat_message` (đã kiểm ở bước 3: bảng chặn 50 ký tự, EditBox chat của client cho 150) — phòng chat nằm trong bộ nhớ
host như chat bàn Sicbo (§8). Bước 3 thêm hai chỉ mục vào V130 (chưa từng áp lên production): `ix_lode_draw_live` (kỳ còn sống — người
lái đọc mỗi nhịp, đối soát đọc) và `ix_lode_draw_day` (kỳ của một ngày nghiệp vụ — top thắng).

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
- Kỳ không có ai mua (đường tắt không đụng sổ cái): khoá kỳ `FOR UPDATE` TRƯỚC — chờ mọi lần bán đang bay — rồi câu lệnh thứ hai mới
  nhìn lại "không có vé" (soát vòng 1, HIGH: một câu duy nhất có ảnh chụp từ trước lúc chờ khoá, huỷ kỳ đè lên vé đầu tiên).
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
- Chat 302 (27/12, chat 27 gói 3): **socket mini đời B**, plugin `lodeChatPlugin` (1105 / 1106 / 1111 / 1112), phòng của chat live lõi
  (`game.live_chat`, gid 302) — xem [`cong/go88/HOP-DONG-LO-DE.md`](cong/go88/HOP-DONG-LO-DE.md) §9. Dây chat và live cũ của Sunwin
  (`/lode/ws`, `/lode/live`, `LoDeChatSocket`, `LoDeChatRoom`) đã **xoá hẳn**: không client nào ở repo này mở chúng. `/lodesieutoc/*` của
  303 cũng không còn ở gamehost này; 2303 đời B có chat riêng (`LoDeMd5Chat`).
- Công tắc đóng ⇒ người lái không mở kỳ mới (kỳ đang mở vẫn bán tới giờ đóng, được rút và quyết toán như thường); `POST /order` cho một
  kỳ không nhận vé trả "Trò chơi đang bảo trì" khi công tắc đóng; đọc vẫn chạy (`/time-left` báo kỳ theo lịch).
- **Đặt vé (bước 3):** mã yêu cầu sinh MỘT lần khi POST tới; kết quả không rõ (COMMIT không trả lời, DB mất, hết ngân sách một lần đọc)
  ⇒ `LoDeSales.SellAsync` gửi lại **cùng đơn, cùng mã** tới khi biết (tối đa 10 s, rồi một lần cuối chỉ với ngân sách 5 s của cửa
  DB), không gắn với việc client còn chờ hay không; vẫn không rõ — hoặc một lỗi mà hợp đồng sổ cái không gọi tên — ⇒ 503 "Chưa rõ kết
  quả…" và log mã yêu cầu (vé có trong `game.lode_ticket` với mã đó, hoặc không có gì được bán). Không bao giờ trả "lỗi, thử lại".
- **Người lái, mỗi nhịp:** mọi bước đóng/mở của mọi dòng kỳ trước, rồi mọi quyết toán tới hạn (quyết toán chờ khoá không làm trễ một lần
  đóng; hỏng thì chờ 5 s); kỳ của dòng kỳ không còn trong cấu hình vẫn được đóng và quyết toán, không có kỳ kế (soát bước 3).

## 9. Live, chat, xếp hạng
- `/winner-list`: lãi ròng trong ngày nghiệp vụ (303) / khoảng ngày (302) từ vé đã quyết toán — **chỉ người thật** (kind 1; bỏ tài
  khoản thử khỏi bảng có thưởng nếu sau này có — THIET-KE-BOT-CHUNG §1.2).
- `/analytics`: tính từ N bảng giải gần nhất của dòng kỳ (chỉ đọc DB).
- Chat: người thật; client chặn < 20.000 xu và 1 tin/s, server chặn lại y hệt (đừng tin client).

## 10. Đối soát (`LedgerReconciler.LoDe.cs`, partial như `.Sicbo.cs`) — ✅ bước 2

| Phép kiểm (`ReconciliationCheck`) | Bắt gì |
|---|---|
| `LoDeEndedDrawEscrowIsEmpty` | kỳ đã quyết toán / huỷ mà ký quỹ còn tiền |
| `LoDeLiveDrawEscrowHoldsItsTickets` | kỳ mở / đã đóng: ký quỹ ≠ Σ cost vé |
| `LoDeDrawPaidEachBuyerItsReturn` | tiền ghi có cho từng người mua ≠ Σ `returned` (quyết toán) / Σ cost (huỷ) / 0 (còn sống); vé thiếu kết quả |
| `LoDeHouseTookWhatTheDrawLeft` | phần `house_capital` của kỳ ≠ Σcost − Σtrả (quyết toán) hoặc ≠ 0 (kỳ khác) |
| `LoDeTicketsGotWhatTheirSheetSays` | **chạy lại `Settlement.Settle`** từ bảng giải + vé đã lưu (kỳ quyết toán trong 2 ngày): kết quả lưu ≠ kết quả của bảng giải — thứ duy nhất thấy được lỗi đọc bảng giải hay một cần gạt ghi sai |
| `LoDeGameKeepsItsSchedule` (vận hành) | kỳ còn sống quá `settles_at` (302: + 24 h) + 60 s |

`ClosedSwitchSql`, `game-status` (`StatusSql`) và hai kiểm mồ côi của nén sổ cái (giao dịch / ký quỹ không có kỳ) học `game.lode_draw`,
kind 26, tham chiếu 13. Nén P7b cho Lô Đề: ✅ V131 (bước 3b) — `THIET-KE-P7B.md` §2.

## 11. Can thiệp (P8, bước 6 — `TINH-NANG-CHO-PHEP.md`, `THIET-KE-ADMIN-CAN-THIEP.md`) — ✅ 303 xong 2026-10-29, chi tiết §20
Móc sẵn từ bước 2: bảng giải quyết **trong giao dịch đóng** theo thứ tự `set kết quả (một kỳ)` > `auto thua (thanh %)` > `RNG`.
- **Set kết quả**: admin nhập ĐB (và tuỳ chọn cả bảng) cho **kỳ đang bán** của một dòng kỳ; phần thiếu rút RNG.
- **Auto thua**: không gian bảng giải quá lớn để quét ⇒ rút **K bảng ứng viên** bằng RNG mật mã (như "K bộ chia ứng viên" của
  `THIET-KE-CAN-THIEP-GAME-BAI.md`), chấm `HouseNet` bằng `Settlement`, lấy lớn nhất; bảng nhìn tự nhiên vì là bảng RNG thật.
- Phanh hỏng ⇒ RNG (quy tắc 16); chỉ áp khi đăng ký đóng; audit cùng giao dịch.
- **302 không có can thiệp** (kết quả là của nhà nước, chủ dự án chốt 2026-10-28); chỉ có lệnh vận hành xác nhận tay một bảng khi nguồn
  chết lâu (§5.2, có audit).

## 12. Vá client (`CLAUDE.md §7` — kỹ thuật, người chơi không thấy khác; ghi `VA-CLIENT.md`)
| # | Vá | Vì sao | Bước |
|---|---|---|---|
| V0 | `endpoints.json`: `lodesieutoc.RemoteConfigURL` = `/lodesieutoc/config` ✅ (client `f86f43e9`); `lode.RemoteConfigURL` = `/lode/config` — đường **tương đối**, không ghi tên miền vào bản build (như `mock.REMOTE_CONFIG_URL_FULL` của cc30; `__EP.url` trả nguyên chuỗi, `diem-cuoi.js:50-55`) | điểm cắm có sẵn | 303: 4 · 302: 5 |
| V1 | 302 gia hạn token như V3 của 303 (một chỗ trong bộ HTTP, không thêm bộ hẹn) và đọc đúng `data.accessToken` (L1, L3) | token 15 phút ⇒ quá 15 phút mọi lệnh lỗi | 5 |
| V2 | đường lỗi WS đọc `data.accessToken` thay `data.assToken` (L2) — 303 ✅ (`LDSTWebSocketHandler.ts:91-93`), 302 (WSH:115) | 303: socket đăng nhập lại bằng `undefined`, bị từ chối, gia hạn, lặp mãi; 302: ghi `"undefined"` vào `localStorage.user_token` | 303: 4 · 302: 5 |
| V3 | 303 ✅: lời gọi REST có token bị **401** ⇒ gia hạn token MỘT lần (refresh token sảnh đang giữ trong `localStorage` — lệnh `refreshToken` không xoay nó, `PostgresIdentityService.cs` `RefreshAccessTokenAsync`) rồi gửi lại với token mới; các lời gọi cùng bị 401 chờ chung một lần gia hạn (`LDSTGameHTTPManager.ts`) | L8: 303 chỉ gia hạn mỗi 900 s **tính từ lúc vào game** mà token sống 15 phút ⇒ token sảnh mang vào (hay token lúc tab ẩn — bộ hẹn Cocos dừng) hết hạn giữa hai lần gia hạn, mọi lời gọi có token lỗi tới lần kế. Lời gọi bị 401 chưa làm gì ở server ⇒ gửi lại an toàn | 4 |

Vá của 302 đi cùng bước 5: chỉ kiểm được đầu–cuối khi server 302 đã có. Kiểm: e2e vào game bằng token sảnh đã cũ / ngồi > 16 phút vẫn
đặt vé (V3, V1); ép WS báo 500 ⇒ socket đăng nhập lại bằng token thật, `localStorage.user_token` vẫn là token thật (V2).

## 13. Kế hoạch từng bước (đã duyệt 2026-10-28)
Theo `feedback`: deploy thẳng lab, soát đối kháng 1–2 vòng chỉ đường tiền, đột biến chỉ ở mã tiền mới, agent không chạy trọn bộ test.

1. ✅ (2026-10-28) **Luật thuần `Games.LoDe` + test** → verify: `Games.LoDe.Tests` xanh (khuôn bảng giải, 23 sub-mode ⇒ `BetKind`, xét vé, quyết toán
   theo từng loại, RTP §4.3 ghim bằng **phân số chính xác**) + đột biến: đưa G7 vào Lô 3 số Bắc ⇒ test RTP/số lô ĐỎ; trả `AllOf` theo nháy ⇒ ĐỎ.
2. ✅ (2026-10-28) **Migration + `LoDeDrawStore`** (đặt vé, đóng+rút, quyết toán, huỷ) + **đối soát** (§10) → verify trên **PostgreSQL thật**: tổng bút toán = 0 mỗi giao
   dịch; vé sau `closes_at` bị trigger chặn; quyết toán hai lần ⇒ lần hai 0 dòng; cùng `request_key` khác nội dung ⇒ lỗi to; hai luồng
   đặt song song không âm ví; đếm `COUNT(*)` vé/bút toán sau mỗi kịch bản + đột biến: bỏ trigger giờ đóng ⇒ test ĐỎ; bỏ điều kiện
   `status = 2` ⇒ test trả hai lần ĐỎ; quyết toán trước `reveal_ends_at` ⇒ ĐỎ.
3. ✅ (2026-10-29, phần 3a) **303: người lái + REST + WS chat + cấu hình** (`Games/LoDe/SieuToc`, get-bid `lodeConfigs`, Caddy +
   `caddy-selftest.sh`) → verify: test vàng từng trả lời đúng hợp đồng §2 (tên ô, kiểu, `" - "`, id 11/12/13, đúng 6 nhóm); test người
   lái (lease, chết giữa cửa sổ quay ⇒ quyết toán đúng một lần; `status 1` không bao giờ thiếu `result[0]`) + đột biến: đổi
   `JsonPropertyName("timeleft")` ⇒ test vàng ĐỎ; `msg` lệch một ký tự ⇒ ĐỎ. ✅ (2026-10-29, phần 3b) **nén P7b cho Lô Đề (V131)**: kỳ đã
   kết thúc quá 30 ngày đi trọn (vé, giao dịch sổ cái, ký quỹ), giữ kỳ mới nhất của từng dòng kỳ/đài; thống kê đếm vé của mỗi người
   trong mỗi kỳ là một vị thế — phải triển khai V131 trước khi mở công tắc 303.
4. **Vá client của 303 (V0, V2, V3 — §12) + build lại + deploy lab + e2e client thật** (buồng lái Chrome `e2e/cockpit/`) → verify: vào
   303 từ sảnh, đặt đủ 13 mã, xem máy quay, lịch sử thắng/thua/trượt, số dư `310` chỉ đổi sau cửa sổ quay, `/health/version` đúng commit,
   đối soát sạch, 0 lỗi console; mở công tắc 303 khi chủ dự án cho. Triển khai (Q8): gộp `game/lode` vào `main`, `deploy
   --without-staging --without-ci` từ một bản clone tạm — như làn Baccarat 2026-10-29.
5. **302 — kết quả thật** (§5.2: lịch đài, danh mục ba miền, đặt hai bước + chốt sổ, hai bộ đọc nguồn + đối chiếu, live, `/results`,
   `/history`, `/winner-list`) → verify: bộ đọc chạy trên **bản lưu thật** của hai nguồn (đủ 3 miền, nhiều ngày, gồm ca dính chữ
   `"7: 0438: 59"`) ra đúng bảng; hai nguồn lệch một số ⇒ không quyết toán; nguồn trả trang lỗi/thiếu giải ⇒ bộ đọc ném lỗi, không trả
   bảng; 24 h không khớp ⇒ huỷ-hoàn; như bước 3–4 cho từng miền + một ngày thật: vé đặt trước 18:00, quyết toán theo kết quả nhà nước
   + đột biến: bỏ phép so hai nguồn ⇒ test "lệch không quyết toán" ĐỎ; nới kiểm khuôn ⇒ test "trang thiếu giải" ĐỎ.
   Bảng giải 302 (Q9): **một bảng riêng theo (đài, ngày xổ), không thuộc kỳ ⇒ nén P7b không xoá, giữ mãi** (~8 dòng/ngày); kỳ 302 và vé
   vẫn nén sau 30 ngày như 303. Vì lịch tra kết quả của client không có cận dưới (`ComboDatePicker.ts:50`: chế độ `GET_RESULT` chỉ khoá
   ngày sau `lastdate`) — xoá bảng giải sau 30 ngày thì ngày cũ hiện "chưa có kết quả" dù nhà nước đã xổ. Đối soát
   `LoDeTicketsGotWhatTheirSheetSays` của 302 đọc bảng đó.
   ✅ (2026-10-29, phần 5a) bộ đọc hai nguồn trên bản lưu thật (`059f8f8`: 6 bài, hai nguồn khớp 35/35 đài-ngày chung). ✅ (2026-10-29,
   phần 5b) server: V132, `LoDeClassicDriver`, REST `/lode/*` (11 lệnh), chat `lode`, live `/lode/live`, Caddy `/lode/*` gộp `//` —
   test trên PostgreSQL thật (kho 4, người lái 8, REST 9 khung vàng, socket 2 trên host thật, lịch đài 1) + đột biến (`NHAT-KY.md`).
   ✅ (2026-10-29) vá client #17 (`ba0efdbd37bc97dd`), deploy `e3966ea`, công tắc MỞ; kỳ thật đầu tiên (Bắc 29/10): chốt 18:00:00, bảng
   giữ 18:34:30 (hai nguồn khớp; xoso.com.vn, xosodaiphat.com trùng 27/27), quyết toán 5/5 vé khớp phép tính độc lập, ký quỹ về 0, đối
   soát sạch (`NHAT-KY.md`).
6. **Can thiệp P8** (§11 + trang admin) → verify: set ĐB ⇒ kỳ ra đúng ĐB, sổ cân; auto thua 100 % ⇒ `HouseNet` ≥ mọi ứng viên; phanh
   đọc lỗi ⇒ RNG + đột biến: đảo dấu `HouseNet` ⇒ ĐỎ.
7. Mỗi bước: `NHAT-KY.md`, bảng thuật ngữ `docs/THUAT-NGU.md` (§17), `VAN-HANH.md` (công tắc, đối soát), `README.md`, commit tiếng Anh.

## 14. Rủi ro
- Hợp đồng chỉ đọc từ mã (không bắt gói được bản gốc) ⇒ năm điểm còn mở (hợp đồng §5) phải chốt bằng e2e client thật ở bước 4.
- 2.208 kỳ/ngày tạo dòng `lode_draw` dù không ai chơi (~800 nghìn dòng/năm) ⇒ ✅ nén P7b (V131, bước 3b) xoá kỳ quá 30 ngày, kể cả kỳ
  trống: còn ~66 nghìn dòng (30 ngày × 2.208).
- 302: phụ thuộc mạng ngoài và hai trang công khai có thể đổi khuôn bất cứ lúc nào ⇒ bộ đọc kiểm khuôn chặt + hai nguồn phải khớp +
  24 h thì huỷ-hoàn; đổi khuôn = kỳ đứng "Đang chờ" và có báo, không bao giờ trả sai.
- 302: lịch đài thứ Năm/thứ Sáu chưa thấy trong cửa sổ feed (5 ngày) ⇒ tuần đầu chạy thật phải xem báo đối chiếu lịch.
- 302 (soát bước 5b, LOW, chưa sửa): một lần huỷ chạy đua với một lần giữ bảng đồng thời — chèn tay `sheet_from = 5` đúng mốc 24 h, hay
  một host vừa mất lease còn giữa lượt (`KeepSheetAsync` không theo lease) — có thể huỷ-hoàn kỳ vừa có bảng: tiền hoàn đủ, sổ cân, chỉ
  trái luật "không huỷ kỳ đã có bảng". Một người lái không gặp được (giữ → ghi → huỷ tuần tự). Sửa khi cần: câu huỷ khoá dòng kỳ ở câu
  riêng trước khi chuyển trạng thái, `KeepSheetAsync` khoá FOR SHARE các kỳ của đài-ngày trong cùng giao dịch chèn.

## 15. Quyết định của chủ dự án (2026-10-28)
- **Q1** ✅ 303 trước, 302 sau.
- **Q2** ✅ 303: server tự sinh kết quả (RNG mật mã). **302: kết quả xổ số kiến thiết thật**, lấy từ nguồn công khai (lần trả lời thứ
  hai — thay cho "tự quay RNG" của lần đầu cùng ngày). Agent chọn nguồn + cách đối chiếu (§5.2).
- **Q3** ✅ 303: ba dòng kỳ 1 / 3 / 5 phút (id 60/180/300), cửa sổ quay 18 s. 302: đủ ba miền theo lịch đài thật; chốt sổ 15 phút
  trước giờ xổ (bằng chứng: nhãn `LbTimeoutNote` của client, hợp đồng §3.3).
- **Q4** ✅ nghĩa loại cược theo §4.2.
- **Q5** ✅ bảng tỷ lệ + `pay_number` theo §4.3.
- **Q6** ✅ chỉ trần của client (≥ 1.000/con, ≤ 900 tr/vé), không thêm trần mỗi số mỗi kỳ.
- **Q7** ✅ bản 1 không bot / tên ảo; chat và top chỉ người thật. 303 đổi 2026-10-29 (bot chat + Vinh danh ảo, chủ dự án duyệt — §18);
  302 vẫn chỉ người thật.
- ✅ Bắt đầu theo §13.
- 2026-10-29 — chủ dự án giao agent quyết ("Tùy bạn hãy quyết giúp tôi cho hợp lý"):
  - **Q8** ✅ triển khai bước 4: agent gộp `game/lode` vào `main` rồi deploy từ `main` (bản clone tạm, `--without-staging
    --without-ci`), không deploy từ nhánh làn: production chạy chung mọi game, lần deploy kế của làn khác từ `main` sẽ gỡ mã Lô Đề trong
    khi V130/V131 đã áp vào DB.
  - **Q9** ✅ bảng giải 302 giữ mãi trong bảng riêng (bước 5, lý do ở bước 5 §13).

## 16. Tệp dùng chung bị đụng (báo lead trước khi gộp)
`Platform.Core/Ledger/LedgerPrimitives.cs` (thêm enum) · `Platform.Api/ClientConfig/BootWireModels.cs` + `ClientConfigEndpoints.cs` + test
vàng boot + `BootRouteContractTests` · `Platform.GameHost/Program.cs` · `deploy/caddy/Caddyfile` + `caddy-selftest.sh` · `LedgerReconciler.cs`
(dòng gọi) · `ClosedSwitchSql` · lệnh `game-status` · nén P7b · `tests/Platform.GameHost.Tests/Platform.GameHost.Tests.csproj` (liên kết
`LoDeWorld.cs`) · repo client `build-templates/web-mobile/endpoints.json` + mã 2 bundle (V1–V2). Đã gộp `main` vào làn 2026-10-28
(`e385310`: Rồng Hổ V100/V101, V095) — mọi danh sách dùng chung giữ cả hai game. Bot 303 (§18, 2026-10-29): `Games/Bots/BotAudience.cs`
(đỉnh 303) · `deploy/compose.yml` (`Crowd__Uses__303__*`, `LoDe__SieuToc__Bots__*`) · `CrowdComposeTests` (6 công tắc top ảo, tiền tố
`LoDe`) · `BotAudienceTests`.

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
| chốt sổ (302, 15 phút trước giờ xổ) | `Cutoff` |
| nguồn kết quả (302) / bộ đọc một nguồn / hai nguồn khớp | `LoDeResultSource` / `XsktSheetReader` · `MinhNgocSheetReader` / `SheetAgreement` |
| lịch đài / bảng giải đã giữ (giữ mãi) / một lần đọc trang miền | `LoDeStation` / `LoDeKeptSheet` / `LoDeSheetFetch` |
| người lái / REST / bảng live / nguồn qua HTTP (302) | `LoDeClassicDriver` / `LoDeClassicRest` / `LoDeClassicLiveSocket` / `LoDeSheetSources` |

## 18. Bot chat và Vinh danh ảo của Lô Đề Nhanh (303) — chủ dự án duyệt 2026-10-29

Chủ dự án (e2e 2026-10-29): "Lô đề nhanh chưa thấy Xếp hạng, bot chat ảo" ⇒ kế hoạch (dùng lại bộ chung của Sicbo/Baccarat,
`THIET-KE-BOT-CHUNG.md` §2) ⇒ **"DUYỆT"**, cùng hai con số: người dẫn đầu cuối ngày 300 tr – 1 tỷ, ~10 dòng chat/phút mỗi host.
Chỉ hiển thị: tên đám đông (kind 3) — 0 vé, 0 dòng DB, 0 bút toán (test REST đếm). Lô Đề không cho xem vé của người khác theo tên
⇒ số tiền bịa được phép trên bảng xếp hạng (`THIET-KE-BOT-CHUNG.md` §1.2), và CHỈ ở đó.

- **Tên trong phòng và người đua:** `CrowdNames` cho 303 — `Crowd__Uses__303__Guests` (60 lúc đông nhất × độ đầy theo giờ, 15 phút
  mỗi tên) và `Crowd__Uses__303__Racers` (20/ngày); một tên một nơi một lúc. `BotAudience` có đỉnh 303 (= 100, màn hình không hiện
  số) chỉ để có hình dạng ngày — không có thì top ảo trống cả ngày và dòng Guests làm host không khởi động. Thêm chỗ dùng tên cho 303
  (gid nhỏ hơn 407/420/507) ⇒ tên khách ở Sicbo/Baccarat/Rồng Hổ xáo lại MỘT lần lúc deploy (chủ dự án đã biết).
- **Vinh danh ảo** (`LoDeVirtualTop`, tầng họ, gid là tham số): khuôn `BaccaratVirtualTop` — `CrowdRace` (đích theo băm ngày + id,
  dẫn đầu 300 tr – 1 tỷ, hạng k × k^-1,2 ± 15 %, nhịp 0,6–1,6), phần ngày đã qua theo `BotAudience` 303, nhích ± 3 %/phút, tròn
  nghìn. `/lodesieutoc/winner-list` trộn người thắng thật (đã loại tài khoản thử, kind 3) với người đua theo số tiền, lấy 10. Công
  tắc riêng `LoDe__SieuToc__Bots__VirtualTopEnabled` (tắt trước khi có tiền thật / Grand Opening).
- **Bot chat** (`LoDeSieuTocBotChatter` + `LoDeSieuTocBotChatterLoop`, mỗi host, nói với người của host đó):
  - Gọi số: mỗi kỳ của mỗi dòng kỳ tối đa 2 lời gọi (60 % × độ đầy mỗi chỗ), trong cửa sổ mở của kỳ; kỳ 3/5 phút gắn "3p"/"5p".
    Loại gọi: lô 40 · đề 25 · xiên 2 12 · 3 càng 8 · đầu 8 · đuôi 7 — đều là `BetKind` thật.
  - Phản ứng: kỳ hiện xong (đóng + 18 s), vòng lặp đọc bảng giải của kỳ (như `/time-left`); 60 % người đã gọi nói mình ăn/trượt —
    **tính bằng luật của chính game** (`BetKinds.FaceOf`/`MatchOf`, như `Settlement.SettleOne`; test so 2.000 bảng giải ngẫu nhiên với
    vé thật, đột biến "lô luôn ăn" ⇒ ĐỎ). 50 % một tên đọc một số trên bảng ("đề về 75", "3 càng 175", "lô 41 về 2 nháy").
  - Câu vu vơ: 8–16 s một lần lúc đông, thưa dần theo độ đầy (đêm ~ ¼); không câu nào nói số tiền hay điều bảng giải không có.
  - Trần: `ChatPerMinute` (mặc định 10), dồn tối đa 5. Nói cả khi phòng chưa có ai: 30 dòng giữ lại của phòng luôn có ⇒ người vào thấy
    phòng đang nói chuyện (khác Baccarat/Sicbo im khi bàn không người). Kỳ thấy lần đầu đã hiện quá 15 s (host vừa lên) ⇒ không phản ứng.
  - Công tắc `LoDe__SieuToc__Bots__ChatEnabled`; bật mà không có dòng Guests ⇒ Error lúc khởi động ("nobody talks").
- **Không nhắm 302:** chat 302 theo lịch xổ thật (một kỳ/ngày/đài) — làm cùng bước 5 nếu chủ dự án muốn.

## 19. Vinh danh ảo và bot chat của Lô Đề (302) — chủ dự án duyệt 2026-10-29 (kế hoạch 6 bước, bước 4–5)

Chủ dự án (ngày thật đầu tiên): "Chưa có bảng xếp hạng ảo, chưa có chat ảo". Dùng lại phần của 303 (§18) trên lịch xổ thật. Chỉ hiển thị:
tên đám đông (kind 3), 0 vé, 0 dòng DB, 0 bút toán (test REST đếm).

- **Vinh danh ảo** (`LoDeClassicVirtualTop`, bản 302): người đua của ngày là tên `CrowdNames` cho top 302 (`Crowd__Uses__302__Racers`, 20 một
  ngày), tổng tiền như 303 (`LoDeVirtualTop.RacersOf`: dẫn đầu 300 tr – 1 tỷ). Khác 303: xổ số trả thưởng **một lần, theo kết quả** ⇒ mỗi người
  đua thắng trên **một đài của ngày** (băm ngày + id, đài theo mã), hiện **đủ** tổng tiền khi bảng của đài đó đã giữ; ngày đã qua hiện đủ mọi
  người; ngày chưa tới không ai. Client hỏi từng ngày (`from` = `to`, `RankingPopup.ts:36-41`; trước 18:45 là hôm qua, LC:147) ⇒
  `/lode/winner-list` của một ngày trộn người thắng thật (đã loại tài khoản thử, kind 3) với người đua theo số tiền, lấy 20, `city_name` là
  tên đài. Công tắc riêng `LoDe__Classic__Bots__VirtualTopEnabled` (tắt trước khi có tiền thật / Grand Opening).
- **Bot chat** (`LoDeClassicBotChatter` + `LoDeClassicBotChatterLoop`, mỗi host, nói với người của host đó; phòng `lode`): tên của
  `Crowd__Uses__302__Guests` (40 lúc đông nhất × độ đầy theo giờ — `BotAudience` 302 = 100 —, 15 phút mỗi tên).
  - Gọi số: 20–40 s một lần lúc đông (thưa dần theo độ đầy), **dày gấp 2,5** trong 90 phút trước một giờ chốt; trên một đài **đang bán**
    (hôm nay trước giờ chốt, hết thì của ngày kế), Miền Bắc nặng gấp 3; loại như 303 (`LoDeChatComposer.DrawCall`) nhưng **không bao giờ
    3 càng cho đài miền Nam** (Nam không bán, L5); tên đài đứng đầu câu ("Bình Định đề 27 nào", Bắc là "MB"/"miền bắc").
  - Phản ứng: vòng lặp đọc bảng giữ của hôm nay 10 s một lần; đài thấy lần đầu ⇒ 60 % người đã gọi đài đó nói mình ăn/trượt, **tính bằng
    luật của chính game** (`LoDeChatComposer.OutcomeOf`); 50 % một tên đọc một số trên bảng, có tên đài. Bảng đã giữ trước lần nhìn đầu
    của host (host vừa lên) ⇒ không phản ứng.
  - Câu vu vơ của Lô Đề (không nói "1p/3p/5p" như 303), 12–24 s một lần lúc đông. Trần `ChatPerMinute` (mặc định 10), dồn tối đa 5.
  - 🔴 Bắt được nhờ test: danh sách người trong phòng đệm 10 s ⇒ một tên vừa hết lượt ở còn nói tới 10 s. Giờ người nói được kiểm với phòng
    **đúng lúc nói**; cùng hình dạng ở bot chat 303 ⇒ vá luôn (các bot chat của làn khác không dùng khuôn này).
  - Công tắc `LoDe__Classic__Bots__ChatEnabled`; bật mà không có dòng Guests ⇒ Error lúc khởi động ("nobody talks").
- Thêm chỗ dùng tên cho 302 (gid nhỏ nhất trong các game có tên đám đông) ⇒ tên khách/người đua của 303, 407, 420, 507 xáo lại mỗi lần
  deploy thêm dòng Crowd:Uses của 302 (hai lần: top ảo, rồi chat), như lúc thêm 303.

## 20. Trang admin Lô Đề — thống kê 302 + 303, set kết quả và auto thua của 303 (chủ dự án duyệt 2026-10-29, kế hoạch 6 bước, bước 6)

Chủ dự án: "Chưa có theo dõi thống kê … trên admin, ví dụ như lô đề nhanh nếu được xây thêm phần set kết quả theo ý muốn"; chốt **set kết
quả chỉ cho 303** (302 là kết quả nhà nước, §11). Migration `V133_lode_admin.sql` (`20261029180000_LoDeAdmin`).

### 20.1 Thống kê (302 và 303)
- Trang **Lô Đề** (SPA `web/src/LoDe.tsx`, nhóm "Điều khiển"; từ 2026-10-30 tách hai trang, §20.6): hai thẻ 302 / 303, khoảng ngày
  nghiệp vụ (tối đa 62 ngày), làm mới 3 s một lần.
- Một lần đọc: `GET /api/admin/games/{302|303}/lode-board?from=yyyy-MM-dd&to=yyyy-MM-dd` ⇒ `game.lode_admin_board` (`SECURITY DEFINER`
  của `admin_board_reader`, như V140). Gồm:
  - **tổng**: kỳ đã quyết toán, vé, người, tiền vé, tiền trả; vé đang chờ; vé đã huỷ-hoàn;
  - **theo loại cược**, **theo dòng kỳ** (303) / **đài** (302);
  - **20 người** lãi/lỗ nhiều nhất (đánh dấu tài khoản thử);
  - **30 kỳ quyết toán mới nhất**: ĐB và nguồn bảng giải (rút · admin đặt · auto thua · nguồn · xác nhận tay);
  - riêng 303: các **kỳ đang bán** và **20 lệnh set kết quả** mới nhất.

### 20.2 Set kết quả (303)
- `POST /api/admin/games/303/lode-result {stream, special, numbers?, note?}` / `DELETE …?stream=` — superadmin + CSRF (`LoDeResultAdmin`).
- Cho **kỳ đang bán** của một dòng kỳ (`60` / `180` / `300`). Hai cách:
  - chỉ **ĐB** (5 chữ số): 26 số còn lại rút RNG mật mã lúc đóng (`AutoLose.WithSpecial`);
  - **cả 27 số** (ĐB đứng đầu, đúng số chữ số từng giải miền Bắc: 10 × 5, 10 × 4, 3 × 3, 4 × 2).
- Một lệnh chờ mỗi dòng; đặt lại ⇒ lệnh cũ huỷ ("Thay bằng lệnh mới."). Huỷ tay ⇒ "Admin huỷ lệnh.".
- Từ chối:
  - `closed`: giữa hai kỳ, hoặc còn ≤ 1 s tới giờ đóng;
  - `special` / `numbers`: số không đọc được;
  - `Disabled`: đăng ký công khai đang mở (cổng lab).
- Mọi lần đặt / từ chối / huỷ ghi `audit.event` cùng giao dịch (`lode.result.set`, `lode.result.set.refused`, `lode.result.clear`).
- Hàm ghi duy nhất `game.admin_set_lode_result` (`SECURITY DEFINER` của `result_setter`, như Rồng Hổ V104). `backoffice_app` chỉ đọc và
  huỷ: không INSERT, không sửa số (test: 42501).
- Trigger chỉ khẳng định, trên **mọi** UPDATE: lệnh chờ (1) chỉ sang đã áp (2) hoặc đã huỷ (3); lệnh đã xong không đổi gì nữa, kể cả
  `reason` / `applied_at` (GAM01).
- Đua nhau (soát đối kháng 2026-10-29):
  - **Hai lần đặt cùng lúc trên một dòng**: khoá tư vấn theo dòng (`pg_advisory_xact_lock`, lớp `'LDRS'`) ⇒ lần sau chờ lần trước commit
    rồi thay nó. Không khoá thì lần sau đụng chỉ mục "một lệnh chờ" ⇒ 23505 ⇒ admin nhận lỗi 500.
  - **Kỳ bị đóng trong lúc đang ghi lệnh**: bước tìm kỳ không khoá gì. Từ INSERT, khoá ngoại của lệnh giữ kỳ (KEY SHARE) tới commit ⇒ lần
    đóng (FOR UPDATE) chờ rồi áp lệnh. Nếu lần đóng giữ kỳ trước, INSERT chờ nó xong; hàm đọc lại kỳ sau INSERT, thấy đã đóng ⇒ huỷ chính
    INSERT đó, trả `closed` (không bao giờ báo "đã đặt" cho một lệnh không lần đóng nào áp).

### 20.3 Lúc đóng kỳ (`LoDeDrawStore.CloseAsync`, cùng giao dịch đóng)
Chỉ khi chooser là `ILoDeLeveredChooser` và `LeversOn` (= đăng ký đóng). 303 dùng `LeveredSheets`; **302 đóng với `chooser: null`**
(`LoDeClassicDriver.CloseAsync`) ⇒ không bao giờ chạm cần gạt.
1. Lệnh chờ của **kỳ trước** cùng dòng (kỳ đó đóng mà chưa áp) ⇒ huỷ, lý do "Kỳ … đã đóng khi lệnh chưa áp".
2. Khoá lệnh của **chính kỳ này** (`FOR UPDATE SKIP LOCKED`).
3. Chỉ khi không có lệnh **và** kỳ có vé: đọc `game.result_control.auto_lose_percent`.

Thứ tự của `LeveredSheets`: set > auto thua > RNG.
- Đọc cần gạt nằm trong một **savepoint**: lỗi PostgreSQL ⇒ quay về savepoint, kỳ rút RNG, lệnh vẫn chờ (lần đóng sau của dòng huỷ nó, có lý
  do). Phanh hỏng thì không ép gì (quy tắc 16). Ghi log **Error** (`Lô Đề draw … its levers could not be read (<SQLSTATE>)`): lỗi kéo dài
  (vd. mất quyền) tắt lặng mọi cần gạt của mọi kỳ.
- Bảng của lệnh không dựng được ⇒ lệnh huỷ ("Bảng giải của lệnh không đọc được"), kỳ rút RNG.
- Sau UPDATE đóng: lệnh đã áp ⇒ `status 2` + `applied_at`. Phải đúng 1 dòng, không thì ném ⇒ cả giao dịch đóng lùi lại.
- **Quyết toán không đổi**: đọc bảng giải đã ghi lúc đóng, trả từ ký quỹ kỳ như mọi kỳ. Cần gạt chỉ chọn **bảng nào được ghi**.

### 20.4 Auto thua (303)
- Thanh % chung của nền tảng (trang Auto thua, thêm 303). Mỗi kỳ có vé: trúng khi số RNG mật mã 0–99 `<` % (`AutoLose.Strikes`).
- Trúng ⇒ rút **200 bảng ứng viên** bằng RNG mật mã, chấm `HouseNet` bằng `Settlement`, lấy bảng nhà cái giữ nhiều nhất (`AutoLose.Worst`;
  hoà thì bảng đầu). Kỳ không vé không bao giờ bị auto thua.

### 20.5 Kiểm
- Test PG:
  - `LoDeLeverTests` (8): set ĐB, cả bảng, cần gạt tắt + huỷ lệnh cũ, auto thua 100 % / 0 %, cần gạt đọc lỗi (+ log Error), bảng không
    đọc được, lược đồ, **lần đóng chờ lệnh đang ghi rồi áp nó**.
  - `LoDeResultAdminTests` (6): đặt / thay / huỷ + audit, từ chối, quyền `backoffice_app` (kể cả sửa lệnh đã xong), nội dung bảng thống
    kê 303 và 302, **hai lần đặt cùng lúc**, **kỳ bị đóng trong lúc ghi lệnh**.
- Test thuần: `AutoLoseTests` (8).
- Đột biến đều đỏ:
  - bỏ qua bảng của lệnh;
  - `Worst` lấy bảng **ít** nhất;
  - không đánh dấu lệnh đã áp;
  - bỏ `catch` của savepoint;
  - bỏ khoá tư vấn (23505 trên `uq_lode_result_override_pending`);
  - bỏ bước đọc lại kỳ sau INSERT;
  - trigger về `UPDATE OF status`;
  - lần đóng khoá kỳ bằng `FOR NO KEY UPDATE` (không chờ KEY SHARE của lệnh);
  - bỏ dòng log.
- Còn để lại (soát đối kháng, không với tới ở số dư sandbox): một bảng ứng viên của auto thua có tổng trả > 2^53 làm `Settlement` ném ⇒ lần
  đóng ném, người lái thử lại với lượt rút mới.

### 20.6 Hai trang riêng, giao diện của chính game (chủ dự án duyệt 2026-10-30)
Chủ dự án: "làm rõ ràng 2 trang lô đề, và lô đề nhanh tách ra … tìm asset nào phù hợp … học hỏi các trang chỉnh cầu khác như Baccarat,
Rồng Hổ … có chất riêng của nó". Đã chốt: bố cục 303 "ba máy trên, chỉnh dưới"; **có** lưới tiền theo số 00–99; deploy `--without-ci`.
Migration `V134_lode_admin_pages.sql` (`20261030090000_LoDeAdminPages`).

**Hai trang** (nhóm "Chỉnh cầu"; SPA họ game `LoDeParts.tsx` + `lode.css`, bản game `LoDeClassic.tsx` / `LoDeSieuToc.tsx`; trang gộp
`LoDe.tsx` bỏ):
- **Lô Đề Nhanh (303)** — "máy quay siêu tốc":
  - ba máy 1 / 3 / 5 phút (kỳ đang bán, đếm ngược trên đồng hồ của client, vé · tiền, lệnh chờ, số nặng nhất, kết quả vừa ra);
  - dưới: bảng chỉnh (ĐB trên 5 bóng, nút ngẫu nhiên; hoặc cả 27 số xếp như popup kết quả của client) + dự tính nhà cái giữ + auto thua;
  - cạnh đó: lưới tiền 00–99; rồi kết quả vừa quay (bấm xem cả bảng + lô tô) và thống kê khoảng ngày.
- **Lô Đề (302)** — "bảng kết quả xổ số kiến thiết", chỉ xem:
  - lịch xổ một ngày theo thứ tự xổ Nam → Trung → Bắc; mỗi đài: đang bán · chờ kết quả · đã trả (ĐB trên bóng đỏ, nguồn kết quả);
  - bảng giải kỳ chọn với nhãn giải bằng ảnh của client + lô tô; các kỳ đang mở bán của các ngày sau; thống kê theo miền, đài, loại cược;
  - **đếm ngược giờ chốt** ở đầu mỗi miền và trên thẻ đài đang bán (bổ sung 2026-12-27): chạy trên **giờ máy chủ** — `now` của bảng trừ
    đồng hồ trình duyệt, `useLoDeBoard` đã trả sẵn `skew` —, không bao giờ tin đồng hồ máy xem;
  - **tiền theo từng con số của kỳ chưa xổ** (bổ sung 2026-12-27, V852): chọn một kỳ còn vé, xem mỗi số đề/đầu/đuôi đặt bao nhiêu, trả bao
    nhiêu nếu ĐB tận cùng là nó, nhà cái giữ lại bao nhiêu, lô 2 số đặt bao nhiêu và trả mỗi nháy; dưới cùng là 3 càng. Kỳ quá nhiều vé
    thì trang nói **"đang cắt"** (`partial`), không hiện một phần như thể là tất cả. 302 **không bao giờ** có `overrides`
    (`ck_lro_game CHECK (game_id = 303)`), nên trang không có mục đó — nguồn kết quả đã hiện bằng pill ở mỗi kỳ.

**Dữ liệu (chỉ đọc, không chạm đường tiền; đặt kết quả giữ nguyên §20.2):**
- `game.lode_admin_board` thay bằng `CREATE OR REPLACE` (chủ vẫn `admin_board_reader`, như V104 làm với `rongho_admin_table`):
  - `recent[]` thêm `sheet` (cả bảng, ĐB đầu, thứ tự `SheetLayout`), `region`, `name` (tên đài 302);
  - `streams[]` thêm `region`;
  - `live` của 302: các kỳ **chưa trả** — đang bán (1) hoặc đã chốt chờ kết quả (2) — kèm đài, miền, ngày (trước đây rỗng); 303 như cũ.
- Hàm mới `game.lode_admin_exposure()` (`SECURITY DEFINER` của `admin_board_reader`, `EXECUTE` cho `backoffice_app`): vé của các kỳ 303
  **đang bán**, mỗi dòng một vé (kỳ chưa có vé: một dòng vé null). `backoffice_app` vẫn không đọc thẳng `game.lode_ticket` (test: 42501).
- Hàm mới `game.lode_admin_exposure_classic(p_rows int)` (V852, 2026-12-27; cùng khuôn: `STABLE`, `SECURITY DEFINER` của
  `admin_board_reader`, `EXECUTE` cho `backoffice_app`): vé của các kỳ **302 chưa xổ** (status 1, 2), mỗi dòng một **NHÓM** vé giống nhau
  (cùng danh mục, kiểu, bộ số, giá) — kỳ đông vé không kéo về cả vạn dòng. Mỗi dòng kèm `draw_groups` / `draw_tickets` (cả kỳ có bao
  nhiêu) nên `LoDeResultAdmin.BoardAsync` biết mình bị cắt và đánh dấu `exposure.partial`; nó gắn `exposure` vào từng kỳ của `live[]`
  bằng chính `Games.LoDe.Exposure.Of` trên bảng giải của miền (`SheetLayout.Of`).
- `GET /api/admin/games/303/lode-exposure` (phiên admin, như bảng thống kê) ⇒ `LoDeResultAdmin.ExposureAsync` ⇒ **`Games.LoDe.Exposure.Of`**
  (luật thuần) cho từng dòng kỳ:
  - mỗi số 00–99: `staked` (đề đặc biệt đặt trên số), **`paysIfSpecial`** — đầu, đuôi, đề đặc biệt trả bao nhiêu nếu 2 số cuối ĐB là số
    đó: **chính xác**, vì quyết toán bằng `Settlement.SettleOne` trên một bảng có ĐB tận cùng như vậy (các loại này không nhìn giải nào
    khác) —, `loStaked`, `loPaysPerMatch` (lô 2 số, trả mỗi nháy; ĐB về số đó là ít nhất một nháy);
  - 3 càng: mỗi số 3 chữ số có vé, trả bao nhiêu nếu 3 số cuối ĐB là nó; `specialCost` / `tripleCost` (tiền thu của các loại đó);
  - các loại khác (lô 3 số, xiên, trượt, đề đầu, đầu-đuôi, 3 càng đầu) nhìn giải mà ĐB không quyết ⇒ chỉ đếm vé và tiền.
- Trang tính "nhà cái giữ nếu ĐB = X" = `specialCost + tripleCost − paysIfSpecial(2 số cuối) − 3 càng(3 số cuối)`: phép cộng trên số
  server đã tính bằng luật thật, không chép luật sang TypeScript.

**Ảnh lấy từ client** (chép nguyên, đổi tên cho đường dẫn không dấu cách; không dùng ảnh có logo nhà vận hành cũ "SUN" —
`Logo_sun.png`, và ba ảnh thiết kế `LDN_v2e_1.png` / `KQ.png` / `Chonso.png` có logo đó chỉ để tham khảo bố cục):

| `web/public/lodesieutoc/` | nguồn `Client/assets/lodesieutoc/` | | `web/public/lode/` | nguồn `Client/assets/lode/` |
|---|---|---|---|---|
| `logo.png` | `assets/auto_atlas/Logo.png` | | `logo.png` | `Images/AutoAtlas/reskin/ICON LO DE.png` |
| `bg.jpg` | `assets/big_sprites/BG.png` (JPEG 1600 px, 49 KB) | | `bg.jpg` | `Images/BigImages/lb_bg.png` (vốn là JPEG) |
| `clock.png` | `assets/auto_atlas/Oclock_1.png` | | `clock.png` | `Images/AutoAtlas/reskin/dong ho.png` |
| `ball.png` | `assets/auto_atlas/Ball-001.png` | | `live.png` | `Images/AutoAtlas/reskin/Icon_Live.png` |
| `dac_biet.png` | `assets/auto_atlas/Dacbiet.png` | | `giai_db.png`, `giai_1..8.png` | `Images/AutoAtlas/reskin/text_dac biet.png`, `text_giai 1..8.png` |
| `thong_ke.png` | `assets/auto_atlas/Thong ke.png` | | `ket_qua.png` | `Images/AutoAtlas/reskin/text_ket qua_on.png` |
| `title.png` | `assets/auto_atlas/Tittle.png` | | `title.png` | `Images/AutoAtlas/reskin/Tittle-001.png` |
| `rank_1..3.png` | `assets/auto_atlas/1.png`, `2.png`, `3.png` | | `rank_1..3.png` | `Images/AutoAtlas/reskin/lb_icon_rank_1..3.png` |

Tổng ~370 KB.

**Màu nền theo theme** (chủ dự án 2026-10-31: "nên để màu nền sáng tối, theo hệ thống"): mọi mặt nền và chữ của hai trang dùng token của
admin (sáng, tối, One Dark, theo hệ thống), không còn luôn tối như bản đầu. Chất game nằm ở ảnh và điểm nhấn: logo, bóng số, đồng hồ, thanh
"KẾT QUẢ", huy chương, tab cam, viền vàng. Khác nhau giữa sáng và tối gom ở các token `--ld-*` đầu `lode.css`:
- ảnh nền game (`bg.jpg`) chỉ hiện ở theme tối (ảnh vốn tối; `--ld-photo` 0 / .55);
- chữ vàng dạng ảnh của client (`ĐẶC BIỆT`, `THỐNG KÊ`, nhãn giải) vẽ cho nền tối ⇒ ở theme sáng làm đậm bằng `filter` (`--ld-art`);
- chữ vàng, màu ĐB, màu ba miền, chấm trên lưới: mỗi theme một màu đủ tương phản.
Đo bằng màu tính ra trên trình duyệt: 16/16 tổ hợp (2 trang × 4 theme × hệ điều hành sáng/tối) đúng, panel bằng đúng `--surface`, kể cả
chọn Sáng khi hệ điều hành tối.

**Kiểm:**
- Test thuần `ExposureTests` (15): ví dụ tính tay; loại nào chỉ ĐB quyết; **300 kỳ ngẫu nhiên mỗi miền** — quyết toán bảng rút thật trả
  đúng số lưới đã báo cho ĐB của bảng đó (đề/đầu/đuôi, 3 càng, và lô cộng theo nháy).
- Test PG: `LoDeResultAdminTests` (8, thêm 2): bảng 303 có cả bảng giải + miền; bảng 302 có kỳ đã trả với cả bảng 18 số + tên đài, kỳ chờ
  kết quả và kỳ đang bán của ngày sau; lưới 303 từ vé thật (kỳ đã chốt không lẫn vào), `backoffice_app` không đọc thẳng vé.
  `AdminDefinerTests`, `LiveMigrationTests` thêm hàm/migration mới.
- Đột biến đều đỏ: bỏ `sheet` khỏi `recent` (3 test đỏ); lưới đọc cả kỳ đã chốt; `live` 302 chỉ còn kỳ đang bán; loại nhìn cả giải đầu
  tính như chỉ-ĐB (9 test đỏ); lô mỗi nháy tính gấp đôi (3 test đỏ).
- Giao diện: harness cục bộ (khung admin thật, API giả) chụp bằng Chrome riêng qua CDP ở 1280 px và 390 px, theme sáng và tối; không
  lỗi JS, không cuộn ngang. Bắt được nhờ chụp: lưới thống kê nở theo bảng 720 px ⇒ tràn mép điện thoại (sửa `minmax(0, 1fr)`, đúng lỗi
  Baccarat từng có).
