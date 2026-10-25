# Thiết kế P7a — Bot Tài Xỉu (bot cược + bot chat)

Ngày: 2026-10-11 · Trạng thái: **[LỊCH SỬ] ĐÃ CODE & TRIỂN KHAI (P7a) — NHƯNG mô hình "bot ví kind=2 cược ở Tài Xỉu" ĐÃ BỊ THAY bởi `docs/THIET-KE-BOT-CHUNG.md` v3 (Tài Xỉu TOÀN ẢO; bot ví chỉ dùng cho game bài). Giữ tệp này làm nguồn gốc quyết định, không làm chuẩn mô hình bot hiện hành.**
Nối tiếp: `docs/lich-su/BAN-GIAO-P7-BOT-TAI-XIU.md`, `docs/THIET-KE-P5.md` (Tài Xỉu), bộ nhớ `bot-decisions-roadmap-p7`.

---

## 0. Phạm vi

**Trong P7a (làm bây giờ):**
- Tài khoản bot + ví + nạp vốn (qua sổ cái).
- Bot **cược thật** qua đúng đường cược của người chơi (`BetWriter`), bê **hành vi bot cũ** (khung giờ, số bot/phiên, bot top, 1–3 lần đặt, cửa 50/50, bảng mức cược × hệ số, rải trong giờ cược).
- Bot **chat** theo diễn biến phiên, dùng lại kho câu cũ (đã lọc).
- Bot **lên bảng xếp hạng** như người thật.
- **Quỹ bot tự bù** từ nguồn phát xu khi cạn.
- **Phế 2%** như mọi cược.
- Dịch vụ **điều phối** + **công tắc bật/tắt** + **số đo** + **báo cáo lãi/lỗ bot riêng**.

**Ngoài P7a (để sau, chủ dự án chốt 2026-10-11 "tạm thời chưa đụng tới"):**
- Lái kết quả theo quỹ (steer-by-fund).
- Set cầu / ép kết quả ván qua admin — **chưa làm; đợi trang quản trị P8**.
- Dòng chữ chạy sảnh (sau Sicbo).

**Ghi chú:** hệ chạy **xu ảo**, chỉ tài khoản chủ dự án vào được. RNG xúc xắc vẫn công bằng mật mã; chức năng set kết quả qua admin sẽ xây ở P8.

---

## 1. Quyết định nghiệp vụ (chủ dự án đã chốt)

| # | Chốt |
|---|---|
| B1 | **Không trần lỗ bot** ("tiền hệ thống, lab/dev"). |
| B2 | Bot **đóng phế 2%** như cược thường. |
| B3 | Bot **lên bảng xếp hạng** như người thật. |
| B4 | Tên bot **tiếng Việt không dấu, viết liền** (vd `tungcoi1992`). |
| B5 | Chat **giữ hết** kho câu cũ (chỉ bỏ câu trỏ web ngoài / chức năng không còn); nói theo diễn biến phiên, đúng với chính bot. |
| B6 | **Quỹ bot tự bù** từ xu ảo khi cạn. |
| B7 | **Quy mô cũ** + kế hoạch dọn dữ liệu (xem §5 — cần chốt lại theo số đo). |

---

## 2. Kiến trúc

### 2.1 Bot là người chơi `kind = 2`, ví `player_main`, có phiên đăng nhập nội bộ

Lý do (agent chọn, theo chỉ thị "tự quyết kỹ thuật"): để bot cược qua **đúng** `BetWriter` + lối quyết toán đã hội tụ ở P5 **mà không sửa một dòng nào** của lõi tiền (BetWriter, `TaiXiuRoundStore`, `RoundRules`, đối soát). Đường cược Tài Xỉu đòi: ví người cược là `player_main`, `game.bet.login_id NOT NULL`, và "lớp kiểm thứ ba" đòi phiên đăng nhập **sống**. Cho bot đáp ứng đúng ba điều đó thì lõi tiền coi bot y hệt người chơi — mà đúng là bot **đang cược xu thật trong sổ cái**.

- `identity.player.kind = 2` (đã có trong lược đồ; phân biệt bot/người tường minh).
- Mỗi bot: `player_main` + `player_safe` (như người), nạp vốn từ `coin_issuance` qua giao dịch `coin_issue` (đúng đường cấp xu).
- Mỗi bot: **một phiên đăng nhập** tạo lúc provision, giữ sống bằng `TouchLoginsAsync` định kỳ (hạn nhàn rỗi 7 ngày ⇒ chạm mỗi ngày là đủ). Bot **không** đăng nhập qua API (đăng nhập mật khẩu chỉ `kind=1`), không socket — phiên chỉ để qua lớp kiểm cược.
- Bot **không vào cây giới thiệu**: provision không gán người giới thiệu; **vá** `FindReferrerAsync` lọc `kind=1` (chặn người chơi dùng mã mời của bot — lỗi sẵn đã phát hiện).

> `bot_main`(10)/`bot_treasury`(11) **tạm để dành**: chúng sinh ra cho mô hình "trần lỗ = CHECK số dư quỹ". Chủ dự án bỏ trần ⇒ chưa cần; dùng `player_main` cho bot là ít rủi ro nhất với lõi tiền. Nếu sau này cần trần cứng, chuyển sang `bot_main` là một migration + sửa có kiểm.

### 2.2 Điều phối chạy trong gamehost giữ quyền lái Tài Xỉu

- `TaiXiuBotDirector` — một actor, chỉ chạy ở host **đang giữ `game.lease`** (như `RoundDriver`), nên đúng **một** bản điều phối ⇒ không nhân đôi đàn bot. Đổi màu: theo lease sang host mới.
- Mỗi ván, director quyết đàn bot cược và lịch, rồi gọi **`BetWriter.PlaceAsync` tại host** (in-process, không socket) cho từng cược bot. Trả lời cược đi vào hư không (bot không có socket) — tiền vẫn đúng vì đi qua đúng giao dịch sổ cái.
- Chat: director ghi vào `TaiXiuChatStore` (người kể phát lại cho mọi socket như chat người thật).

### 2.3 Sơ đồ

```
gamehost giữ lease Tài Xỉu
  RoundDriver ─ mở/đóng/quyết toán ván (P5, không đổi)
  BetWriter ── gom lô cược (P5, không đổi) ──▶ sổ cái
     ▲ PlaceAsync(botLogin, botPlayer, side, amount)
  TaiXiuBotDirector (MỚI, bám lease)
     ├─ lịch cược theo khung giờ + hành vi bot cũ
     ├─ chat theo diễn biến phiên (kho câu đã lọc)
     └─ tự bù ví bot khi cạn (coin_issue)
  TaiXiuNarrator ─ phát 1002/1004/1008/1011 (P5, không đổi) ─▶ socket người chơi
```

---

## 3. Thành phần chi tiết

### 3.1 Provision bot (`identity`, lệnh worker `create-bots`)
- Tạo N người chơi `kind=2`: username/display không dấu viết liền (sinh theo kho tên cũ — 3.723 tên hợp luật, hoặc bộ sinh ghép), mật khẩu ngẫu nhiên vứt đi (bot không đăng nhập API), vốn ban đầu từ `coin_issuance`, **không referrer**, kèm một phiên đăng nhập.
- Idempotent theo username; chạy lại chỉ thêm bot còn thiếu.
- Lệnh worker (mẫu `create-account`): `create-bots <count> <starting-balance>`.

### 3.2 Director — lịch & hành vi (bê hệ cũ)
- **Khung giờ** → dải số bot hoạt động/phiên (bảng cấu hình, bê `BotGroups`/`BotTimeSets` cũ: vd 02–07h thưa hơn, 19–24h đông).
- **Số bot/phiên**: ngẫu nhiên trong [min,max] của khung.
- **Mỗi bot**: 1 lần đặt 80% / 2 lần 15% / 3 lần 5%; cửa chọn 50/50 (RNG), giữ cả phiên; mức cược bốc từ **bảng mức × hệ số** (bê `BotStyleSets.RangeValues` cũ; 39% nhân ×6–15 tùy giờ); rải vào **giây ngẫu nhiên trong giờ cược** (không dồn một cục).
- **Bot top**: ít, cược lớn (bê `BotTopGroups`).
- Chỉ cược khi `sid` còn nhận cược (BetWriter tự từ chối nếu trễ — an toàn).

### 3.3 Quỹ bot tự bù (B6, không trần B1)
- Mỗi bot: khi `player_main` < ngưỡng, nạp thêm từ `coin_issuance` (giao dịch `coin_issue`, có khoá chống trùng theo bot+ngày+lần). Ghi log + số đo.
- 🔴 **Hệ quả phải nói rõ:** không trần + tự bù = xu ảo được phát thêm không giới hạn khi bot thua chuỗi. Trong sandbox kín: chấp nhận được (tiền ảo, dev). Khi tính mở cửa: phải xem lại (đây là lạm phát xu). Ghi vào rủi ro.

### 3.4 Chat bot
- Kho câu: nhập 493 câu cũ, **lọc tay** bỏ ~176 (chửi tục nặng/xúc phạm người khác; câu trỏ web ngoài/đối thủ; xin code/đại lý/thẻ — chức năng không còn), giữ ~317. Chủ dự án muốn "giữ hết" ⇒ tôi chỉ bỏ nhóm **trỏ ra ngoài / chức năng không tồn tại** (sẽ trông hỏng), giữ cả tiếng lóng; danh sách bỏ trình chủ dự án xem.
- Chọn câu theo **loại sự kiện** + đúng với chính bot (học bot Ba Cây): câu gọi cửa đúng cửa bot đặt; "ăn rồi" chỉ khi bot thắng; câu về cầu chỉ khi đúng bệt/gãy thật.
- Nhịp: qua đúng luật chat người kể (≤ 4 dòng/giây cả phòng, ngân sách/người). Director tự giới hạn ~10–30 dòng/phút để không chèn hết chat người thật.
- Ghi qua `TaiXiuChatStore` (hiện `display_name` bot như người thường).

### 3.5 Xếp hạng (B3)
- Không cần sửa: bảng xếp hạng lọc `is_test_account`, **không** lọc `kind` ⇒ bot (`kind=2`, không phải test) **tự lên bảng**. Số là lãi ròng thật của bot. Đúng ý B3.

### 3.6 Công tắc + số đo + báo cáo
- Công tắc bật/tắt bot theo mẫu `game-switch` (bảng cấu hình trong DB; director đọc, tắt thì ngừng thả bot, ván người chơi không ảnh hưởng).
- Số đo: số bot hoạt động, cược bot/phiên, quỹ đã bù, lãi/lỗ bot.
- **Báo cáo lãi/lỗ bot riêng** trong đối soát: net của người chơi `kind=2` = Σ(xu cấp cho bot) − Σ(số dư bot hiện tại); đối soát vẫn sạch (bot là tài khoản thật trong sổ).

---

## 4. Thay đổi mã (gói gọn, lõi tiền KHÔNG đổi)

| Chỗ | Đổi | Rủi ro |
|---|---|---|
| `identity` provision bot + lệnh `create-bots` | MỚI | thấp (mẫu `create-account`) |
| `FindReferrerAsync` lọc `kind=1` | sửa 1 câu + test | thấp (vá lỗi sẵn) |
| `TaiXiuBotDirector` (gamehost, bám lease) | MỚI | vừa (actor nhịp, như RoundDriver) |
| Kho hành vi/chat bot (bảng cấu hình + nhập liệu) | MỚI | thấp |
| Tự bù ví bot (`coin_issue`) | MỚI, chạm sổ cái | **cần test tiền + 1 vòng soát** |
| Công tắc bot + số đo + báo cáo P&L | MỚI | thấp |
| `BetWriter`, `TaiXiuRoundStore`, `RoundRules`, đối soát lõi | **KHÔNG đổi** | — |

---

## 5. 🔴 Quy mô & tăng trưởng DB — CẦN CHỐT

Đo thật trên production: mỗi lượt cược bot ≈ **0,9–1 KB** DB (dòng `game.bet` + vị thế + **bút toán sổ cái**).

- **Khác hệ cũ ở điểm cốt lõi:** hệ cũ xoá dòng cược bot mỗi ngày (`SP_DonCuocBot`) vì tiền bot là **ảo trong Redis**. Hệ mới bot cược **thật trong sổ cái** — mà sổ cái **chỉ-ghi-thêm, không xoá được** (phá bất biến Σ=0 + kiểm toán). Nên "dọn như cũ" **không áp dụng cho sổ cái**.
- **Quy mô cũ** (~800 bot/phiên × ~1.300 phiên/ngày) ⇒ ~**1 GB/ngày** sổ cái không xoá được. Đĩa VPS trống **56 GB** ⇒ đầy ~**50 ngày** (chưa tính sao lưu).

**CHỐT (B) 2026-10-11:** quy mô cũ + **giữ sổ sách 30 ngày, sau đó nén chỉ giữ số thống kê tổng** (chủ dự án: "server dev test").

**"Nén chỉ giữ số tổng" = nén sổ cái (ledger compaction) — là một việc RIÊNG, cẩn thận, KHÔNG gộp vào việc bot:**
- Xoá thẳng bút toán cũ sẽ **phá** `số dư = Σ bút toán` và đối soát. Làm đúng phải: với dữ liệu > 30 ngày, (1) chụp **số dư mở màn** mỗi tài khoản thành một bút toán snapshot cân bằng (Σ = 0) để số dư vẫn đối soát được, (2) kết lại **bảng thống kê tổng** cho báo cáo, (3) rồi mới xoá chi tiết cũ — kèm cập nhật đối soát để hiểu snapshot, và **diễn tập trên bản sao lưu** trước khi chạy thật.
- ⇒ Đây là **P7b** (pha riêng, có soát + đột biến + diễn tập). KHÔNG chặn việc bot: ở quy mô cũ, 56 GB trống đủ **~50 ngày** chạy dev; trong thời gian đó **công cụ reset sandbox** (đã làm hôm nay) là van an toàn nếu đĩa căng trước khi P7b xong.
- Bot (P7a) cứ chạy **quy mô cũ** ngay; P7b làm trước khi tới hạn ~50 ngày (hoặc khi chủ dự án muốn).

---

## 6. Kiểm chứng & đột biến (chỉ mã tiền mới)

| Verify (hiện vật) | Đột biến |
|---|---|
| Bot cược nhiều phiên: đối soát **clean**, Σ cược − Σ trả − phế = biến động nhà cái đến từng đồng; ký quỹ mỗi ván = 0 | — |
| Tiền bot thua = tiền người chơi thắng (khớp cược hai cửa), phế 2% vào `house_rake` | Bỏ phế bot → lệch đối soát → đỏ |
| Tự bù ví bot: mỗi lần là một `coin_issue` đúng khoá chống trùng; chạy đua/gọi hai lần → chỉ một | Bỏ khoá chống trùng → đỏ |
| Bot KHÔNG vào cây giới thiệu; người chơi KHÔNG dùng được mã mời bot | Bỏ lọc `kind=1` ở `FindReferrerAsync` → đỏ |
| Báo cáo P&L bot = Σ cấp − Σ số dư bot; khớp sổ | — |
| Tắt công tắc bot: ngừng thả bot trong ≤ 1 phiên, ván người chơi không đổi | — |

Đột biến ≤ 12, chỉ mã tiền mới (tự bù, provision). Một vòng soát đối kháng cho mã tiền mới.

---

## 7. Lộ trình con

1. **P7a.1** — Provision bot (`kind=2` + ví + phiên + vốn) + lệnh `create-bots` + vá `FindReferrerAsync`. → verify: tạo 50 bot thử, đối soát clean, bot không là referrer được.
2. **P7a.2** — `TaiXiuBotDirector` cược (lịch + hành vi cũ) + tự bù ví + công tắc + số đo. → verify: bot cược thật, đối soát clean, P&L báo đúng.
3. **P7a.3** — Chat bot (kho câu + chọn theo sự kiện). → verify: câu đúng với bot, nhịp dưới ngân sách.
4. **P7a.4** — Báo cáo P&L bot trong đối soát + tài liệu vận hành. → 1 vòng soát mã tiền mới → CI → deploy (lab) → bật bot quy mô nhỏ, theo dõi 1–2 giờ, đối soát.

---

## 8. Khác bản gốc / quy tắc

- Bot dùng `player_main` + phiên đăng nhập (không `bot_main`, không "ghế bot không phiên" của V013 — đó là bàn bài) để tái dùng trọn lõi tiền Tài Xỉu. Ghi rõ ở §2.1.
- Steer-by-fund + set cầu: **hoãn** theo chủ dự án; đợi P8.
- Thuật ngữ mới (thêm vào bảng CLAUDE.md khi code): bot điều phối → `BotDirector`; đàn bot → `BotPopulation`; lịch cược bot → `BotSchedule`; tự bù → `BotRefill`.
