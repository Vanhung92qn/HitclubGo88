# Thiết kế — Baccarat (họ game) · bản "Kim Tài" (gid 420) và bản "Classic" (gid 2420), đi hết đường tiền
Ngày: 2026-10-28 (bổ sung bản Classic 2026-12-27) · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-10-28** (§10); thiết kế server của họ
Baccarat. Hợp đồng dây: Kim Tài `HOP-DONG-BACCARAT.md`, Classic `cong/go88/HOP-DONG-BACCARAT-3997.md`.

## Mục lục
0. Tóm tắt · 1. Phạm vi · 2. Họ game và bản · 3. Kiến trúc (đường cắm cc30) · 4. Thiết kế chi tiết · 5. Vá client · 6. Kiểm chứng ·
7. Lộ trình (các bước, tiêu chí verify) · 8. Rủi ro · 9. Đụng tệp dùng chung · 10. Quyết định chờ chủ dự án

---

## 0. Tóm tắt

Baccarat Kim Tài là **game nhà cái loại 1** (`THIET-KE-BOT-CHUNG.md` §3.1): một bàn chung, 7 ghế, 5 cửa (Con, Cái, Hoà, Con đôi,
Cái đôi), mỗi cược đứng một mình, nhà cái trả theo tỷ lệ cố định. Client là bundle cc30 **cùng khung cc-common với Sicbo 407** —
cùng vận chuyển, cùng máy trạng thái 5 pha, cùng `nlr/tsu/tbr/cbr/pse/pfe/mst`; khác ở ô kết quả (`cr` thay xúc xắc), MD5 chèn khoá
(`keyI`), tỷ lệ do server gửi (`gr`) và hoàn cược khi Hoà.

Năm quyết định đề xuất:

1. **Làm bản Kim Tài (420) trước**, vì đã bật ở sảnh và tái dùng được cổng cc30 của Sicbo. Bốn bản còn lại cần hai cổng mới
   (C5, Livestream) và video người chia — để sau, mỗi họ cổng một đề xuất riêng (`HOP-DONG-BACCARAT.md` Phụ lục A).
2. **Tách cổng cc30 thành đường cắm dùng chung** (`ICc30Game`, định tuyến theo `serviceId` / `gameId`) — commit riêng, **không đổi
   hành vi Sicbo**, lên production và chạy e2e Sicbo trước khi có mã Baccarat (như cách tách Tứ Linh, `HOP-DONG-PHONG-NHA.md` §8).
3. **Lõi ván theo đúng khuôn Sicbo**: DB là sự thật, người lái thuê quyền (`game.lease` dòng 420), người kể ở mỗi host, cược gom lô một
   giao dịch sổ cái. Bảng ván/cược/vị thế **riêng** (`game.baccarat_*`, có `game_id`), ký quỹ riêng (`baccarat_round_escrow`).
4. **Bài chốt lúc MỞ ván** bằng RNG mật mã (8 bộ bài xáo mới mỗi ván), MD5 công bố ở pha 0 (`feav: 1`), lộ khoá ở pha 3; can thiệp admin
   (set kết quả, auto thua) ghi đè bài **lúc khoá cược** — MD5 lệch ở ván đó, đã được chấp nhận (`THIET-KE-ADMIN-CAN-THIEP.md` §2.1).
5. **Tiền:** cược ⇒ ký quỹ ván; quyết toán đầu pha 4 = MỘT giao dịch; Hoà hoàn cược Con/Cái; Cái thắng trả 0,95 (làm tròn xuống — mọi
   số tiền là bội 1.000 nên không có phần dư, vẫn khẳng định bằng mã).

---

## 1. Phạm vi

**Trong (bản 1):** bàn Kim Tài chơi được đầu–cuối với client thật: vào bàn, cược 5 cửa, chia bài + MD5 + khoá, quyết toán, ví cc30 và
`310` sảnh, nối lại (`glt`/`mst`), 7 ghế, chat, lịch sử cược của mình, thống kê/cầu, top thắng ngày, danh sách người chơi; công tắc
game; đối soát; huỷ-hoàn khi server chết; nén sổ cái P7b + "lịch sử chơi" sảnh; **set kết quả + auto thua** (móng admin có sẵn).

**Bước tiếp (Q7, làm 2026-10-29 — §4.12):** bàn ảo + bot chat + vinh danh ảo, khuôn Sicbo.

**Không làm:** hũ — **Kim Tài không có hũ** (chủ dự án chốt 2026-10-29; client có khung hũ nhưng ảnh luật không nhắc).

**Ngoài (để sau):** bốn bản 316/504/324/328 (chờ luồng Livestream),
nặn bài (tuỳ chọn hiển thị cục bộ — không cần server).

## 2. Họ game và bản (CLAUDE.md §2 — "Họ game và bản game")

- **Họ `Baccarat`** (phần chung mọi bản): luật thuần `Games.Baccarat` (lá, điểm, rút lá, cửa, tỷ lệ, quyết toán, MD5), bảng
  `game.baccarat_*` có cột `game_id`, loại ký quỹ / tham chiếu sổ cái, nén P7b, đối soát.
- **Bản `KimTai`** (gid 420, dịch vụ `"3971"`, bundle `cc30-bacc-kimtai-3971`): khung dây cc30, người kể, REST. **Bản này KHÔNG
  chạy ở cổng nào của dòng Hitclub/Go88** — nó là của dòng Sunwin; mã của nó còn ở đây vì họ game sinh ra cùng nó. Mã bản vẫn nằm
  ở tầng họ (`Platform.GameHost/Games/Baccarat/`): nó không chạy nên không tách, lead giữ danh sách tệp chỉ-Sunwin để dọn.
- **Bản `Classic`** (gid 2420, dịch vụ `"3997"`, bundle `ktek_rng_3997`, ô sảnh `ktrng_3997`): bản chạy ở hai cổng của dòng này.
  Mã riêng ở `Platform.GameHost/Games/Baccarat/Classic/` và `Platform.Protocol/Baccarat/Classic/`.
- Tầng họ **không ghi cứng gid** (bộ lưu ván nhận gid làm tham số). Phần đổi theo bản được gom vào **một chỗ duy nhất**,
  `Games.Baccarat.BaccaratVariants`: bảng tỷ lệ (`Paytable`) và **số bộ bài** (`DecksOf`). Thêm một bản = thêm một nhánh ở đó,
  không rẽ nhánh theo gid ở nơi nào khác.

| | `KimTai` 420 | `Classic` 2420 |
|---|---|---|
| Dịch vụ / bàn trên dây | `3971` / `3971000001` | `3997` / `3997T000001` |
| Ghế client vẽ | 7 (`BTBaseConfig.js:156` MAX_SEAT) | 6 (`ConfigBacarat.js:42` MAX_SEAT) |
| Tên ô khung | ba tên ngắn (`ep`, `mst`, `lg`) | **tên dài hết** (`BTGameState.js:359-362` trả `{}`) |
| Bộ bài / ván | 8 | **1** |
| Con · Cái · Hoà · Đôi | 2 · 1,95 · 9 · 12 | 2 · 1,95 · 10 · 16 |
| Trần mỗi cửa | Con/Cái 1 tỷ · Hoà, Đôi 120 tr | Con/Cái 200 tr · Hoà, Đôi 60 tr |

## 3. Kiến trúc

```
                         PostgreSQL — sự thật duy nhất
  game.lease(420) · game.game_switch(420) · game.baccarat_round · game.baccarat_bet · game.baccarat_round_player · ledger.*
        ▲ chuyển pha có điều kiện        ▲ lô cược (1 giao dịch / lô)               ▲ đọc 4 lần/s
  ┌─────┴──────── gamehost giữ quyền lái 420 ─┴───────────────────────────┐   ┌──── gamehost khác ────┐
  │ BaccaratDriver: mở (xáo + chia + MD5) · khoá (+can thiệp) · quyết toán │   │ BaccaratBetWriter     │
  │ BaccaratBetWriter · BaccaratNarrator (tsu/tbr/psu/pse/pfe)             │   │ BaccaratNarrator      │
  │ Cc30Gateway (đường cắm) ──► Sicbo (3979) │ Baccarat (3971)             │   └───────────────────────┘
  └────────────────────────────────────────────────────────────────────────┘
        sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 (sảnh) + wallet-updated (cc30)
```

### 3.1 Đường cắm cc30 — vì sao bắt buộc, chọn cách nào

Một đường `/socket.io/` cho mọi bundle cc30; hôm nay `SicboSession` / `SicboRest` chỉ nhận `"3979"` / `ktrng_3979`
(`HOP-DONG-BACCARAT.md` §3). Hai cách:

| | (A) Đường cắm `ICc30Game` ✅ đề xuất | (B) Thêm nhánh Baccarat vào `SicboSession` |
|---|---|---|
| Làm gì | Tách phần vận chuyển + phiên + token + ví + REST chung (`auth/token/login`, `config.json`) khỏi Sicbo thành `Games/Cc30/`; mỗi game khai `ServiceId`, `HistoryGameId`, bộ xử lý lệnh (`join`/`glt`/cược/rời/chat) và REST riêng. Phiên ràng buộc vào game của `client-join-game-request` | Thêm `case` `"3971"` vào bảng định tuyến của Sicbo |
| Được | ~15 bundle cc30 khác (Chắn, Xì, Keno, Roulette…) cắm cùng cách; Sicbo và Baccarat không biết nhau | nhanh |
| Mất | Sửa mã Sicbo đang LIVE ⇒ phải chứng minh không đổi hành vi (e2e Sicbo + khung vàng giữ nguyên) | Hai game lẫn trong một tệp — đúng điều CLAUDE.md §2 cấm ("không bao giờ để hai bản lẫn tên"); game cc30 thứ ba còn tệ hơn |

Như `HOP-DONG-PHONG-NHA.md` (đường cắm nhà cái Simms) và `HOP-DONG-DUAL.md`: kiểm khởi động (hai game cùng `ServiceId` / `HistoryGameId`
⇒ host không lên), lệnh của `serviceId` lạ ⇒ bỏ + đếm + một dòng debug, không đóng socket; một socket ràng buộc tối đa một game.

### 3.1b Cách cắt (bước C — chốt khi đọc mã 2026-10-28, KHÔNG đổi dây Sicbo)

Thư mục mới `Platform.GameHost/Games/Cc30/` (namespace `…Games.Cc30`):
- **dời nguyên** `Cc30Connection` (+ `ICc30Protocol`) — vận chuyển, đã không biết Sicbo; `SicboTokens` → `Cc30Tokens`; `SicboClock` →
  `Cc30Clock` (đồng hồ DB + bộ đếm phiên bản dòng người chơi — một cái cho mọi game cc30: cùng DB, bộ đếm chung vẫn tăng ngặt mỗi socket).
- **`Cc30Session`** (phần chung tách khỏi `SicboSession`): hàng việc của socket, kiểm token mọi lệnh, `exTkn`/gia hạn token, ví
  (`client-state-request` → `state-pushed`, `wallet-updated`), `LoginEnded`, đóng; định tuyến lệnh theo `serviceId` (chat theo
  `chatServiceId`) tới **ghế** của game (`ICc30Seat`), tạo ở lệnh đầu tiên của game đó — một socket một game (lệnh game khác ⇒ bỏ + log).
- **`Cc30Sockets`** ← `SicboSockets`: sổ socket + xả, **không phụ thuộc game nào** (`Tell` báo ví từng socket, `EndLogins`/`EndPlayer`).
  Đăng ký SAU mọi game (xả: ván trao trước, socket đóng sau — như hôm nay). **`Cc30Bus`**: bus (`player.balance` ⇒
  `ICc30Game.Offer` của mọi game + `Tell`; `login.ended`/`player.locked` ⇒ `LoginEnded`). Tách hai vì narrator của game cần sổ
  socket mà game lại cần narrator: sổ socket giữ danh sách game ⇒ vòng phụ thuộc DI (qua các lambda nhà máy, DI không phát hiện) ⇒
  host **treo** lúc khởi động — bản đầu của bước C bị đúng vậy (`SicboGatewayTests` treo, không đỏ). Narrator đọc lại số dư cuối ván
  thì báo phòng của chính nó + `Tell` (như `SicboSockets.Offer` cũ).
- **`Cc30Hosting`**: `/socket.io/` (nhận socket như `SicboHosting.ServeAsync`), giới hạn mở theo địa chỉ; **`Cc30Rest`**: `config.json`,
  `auth/token/login`, và hai đường chung `history/getLastResult` / `history/getUserHistory` định tuyến theo `gameId` (lạ ⇒ như hôm nay).
- **Sicbo** thành một `ICc30Game` (`SicboGame`, dịch vụ `"3979"`); `SicboSession` giữ tên, chỉ còn phần Sicbo (vào bàn/glt, cược, rời,
  chat) và gửi qua `Cc30Session`. `SicboRoom`/`SicboNarrator`/`SicboBetWriter` không đổi ngoài tên kiểu.
- Kiểm: `SicboGatewayTests` + `SicboRestTests` + `Cc30TokensTests` + `Cc30CodecTests` xanh **không sửa khung vàng nào**; test định
  tuyến mới (serviceId lạ không tới Sicbo, trùng `ServiceId` ⇒ host không lên).

### 3.2 Mã

- `Games.Baccarat` (thuần, mới): `Card`, `Hand`, `Shoe` (xáo bằng `IRandomSource`), `ThirdCardRule`, `Coup` (một ván: lá + điểm + bên
  thắng + đôi), `Gate`, `Paytable`, `RoundRules.Settle`, `BetAdmission`, `RoundSchedule`, `Commitment` (MD5 có `keyI`), `OutcomeClass`
  (cho can thiệp), `CoupSearch` (tìm ván thoả một lớp kết quả — §4.11).
- `Platform.Protocol/Baccarat/`: khung `nlr tsu tbr cbr pse pfe mst psu` + ngữ pháp ô (`cr`, `gwr`, `sr`, `brs`, `pwr`, `prd`, `rh2`, `gr`).
- `Platform.Infrastructure/Games/Baccarat/`: `BaccaratRoundStore` (mở / khoá / quyết toán / huỷ / lô cược), `BaccaratHistoryStore`.
- `Platform.GameHost/Games/Cc30/` (đường cắm, tách từ Sicbo) + `Games/Baccarat/`: `BaccaratDriver`, `BaccaratBetWriter`,
  `BaccaratNarrator`, `BaccaratRoom` (7 ghế), `BaccaratRest`.

## 4. Thiết kế chi tiết

### 4.1 Luật, tham số

| Hạng mục | Đề xuất | Nguồn / lý do |
|---|---|---|
| Luật điểm, rút lá 3, Hoà hoàn Con/Cái | đúng ảnh luật client (Punto Banco chuẩn) | `HOP-DONG-BACCARAT.md` §9 |
| Bộ bài | **theo bản** (`BaccaratVariants.DecksOf`): Kim Tài **8 bộ (416 lá)**, Classic **1 bộ (52 lá)** — xáo mới mỗi ván bằng `RandomNumberGenerator` | ván độc lập ⇒ MD5 từng ván có nghĩa, không "đếm lá", xác suất tính chính xác được (§9.2 hợp đồng); không cần sự kiện "đổi shoe" (client không có). Vì sao Classic 1 bộ: xem khung 🔴 dưới bảng RTP |
| Đôi | **cùng hạng** (A-A, K-K; 10-K KHÔNG phải đôi) | luật chuẩn + bản 316 của chính client — chờ §10.Q2 |
| **Tỷ lệ "1 ăn N" (gồm vốn)** | **Con 2 · Cái 1,95 · Hoà 9 · Con đôi 12 · Cái đôi 12** (= 1:1, 0,95:1, 8:1, 11:1 kiểu sòng) | §10.Q1 — bảng dưới |
| Cược tối thiểu (`rob[0]`) | 1.000 | như Sicbo |
| Bội số cược | **bội 1.000** (phỉnh nhỏ nhất) | 0,95 × cược và /100 trên dây luôn nguyên |
| Trần mỗi người mỗi cửa mỗi ván (`mxa`) | Con/Cái 1 tỷ · Hoà 120 tr · mỗi Đôi 120 tr | theo bậc của Sicbo (cửa chẵn 1 tỷ, cửa trả cao 120 tr) — §10.Q3 |
| Phỉnh `rob` | `1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000` | = mặc định client (CFG:63) |
| Phế | 0 % (hoa hồng 5 % của Cái đã nằm trong tỷ lệ 1,95) | |
| Cược cả Con lẫn Cái cùng ván | cho phép (client không cấm — hợp đồng §4) | §10.Q4 |
| `feav` | `1` (chế độ MD5 + cầu mini) | `HOP-DONG-BACCARAT.md` §7 — §10.Q5 |

**Tỷ lệ hoàn trả (RTP)** — tính chính xác, 8 bộ xáo mới mỗi ván:

| Cửa | Xác suất thắng | N = 9 / 12 (đề xuất) | Phương án gần bản live C5/316 |
|---|---|---|---|
| Con (N 2) | 44,62 % (Hoà 9,52 % hoàn) | **98,76 %** | như nhau |
| Cái (N 1,95) | 45,86 % | **98,94 %** | như nhau |
| Hoà | 9,52 % | N 9: **85,64 %** | N 10 (C5): 95,16 % |
| Con đôi / Cái đôi | 7,47 % | N 12: **89,64 %** | N 13 (316/C5): 97,11 % |

Mọi cửa < 100 % ở cả hai phương án. Đề xuất N 9 / 12 (= luật sòng và ảnh luật bản 328 của chính client); chủ dự án muốn rộng tay như
bản live thì chọn Hoà 10 / Đôi 13. Rủi ro tiền lớn nhất một cược: Đôi 120 tr × 12 = 1,44 tỷ xu (≪ 2^53 − 1).

#### 🔴 Vì sao bản Classic chia MỘT bộ bài (lead chốt 2026-12-27)

Ảnh luật trong chính bundle 3997 (`Sprites/Info_Baccarat.png`) ghi thẳng: Nhà Con **1 ăn 1**, Nhà Cái **1 ăn 0,95**, Hoà **1 ăn 9**,
đôi **1 ăn 15** — tức tổng trả 2 · 1,95 · 10 · 16 lần tiền cược. Ba cửa đầu không có vấn đề gì, nhưng **cửa đôi trả 16 lần thì số bộ
bài quyết định nhà cái lãi hay lỗ**: một đôi là 7,47 % số ván khi chia 8 bộ, nhưng chỉ 5,88 % khi chia 1 bộ (8 bộ: còn 31 lá cùng hạng
trong 415; 1 bộ: còn 3 lá trong 51).

| Số bộ | Con | Cái | Hoà (×10) | Đôi (×16) |
|---|---|---|---|---|
| 8 bộ | 98,7649 % | 98,9421 % | 95,1560 % | **119,5181 %** 🔴 nhà cái lỗ |
| 2 bộ | 98,7435 % | 98,9611 % | 94,4191 % | **108,7379 %** 🔴 nhà cái lỗ |
| **1 bộ** | **98,7136 %** | **98,9883 %** | **93,6154 %** | **94,1176 %** ✅ |

Hai lối ra: hạ tỷ lệ cửa đôi (trái ảnh luật người chơi đọc được), hoặc chia một bộ. Lead chọn **giữ nguyên tỷ lệ của ảnh luật và chia
một bộ**: người chơi thấy đúng cái client ghi, còn số bộ thì người chơi không thấy (client 3997 không có sự kiện "đổi shoe", mỗi ván
một lượt chia mới — y như Kim Tài). Bốn con số của bản Classic bị **ghim** ở `OddsTests.Classic_returns_less_than_it_takes`, và
`Classics_rates_lose_the_house_money_out_of_eight_decks` ghim luôn con số 119,5181 % để ai đổi `DecksOf(2420)` về 8 là test đỏ ngay.

### 4.2 Lịch một ván (đồng hồ DB)

```
opens_at=T ─ pha 0 Start 9 s (chia 4 lá úp 8 s + MD5) ─▶ T+9 ─ pha 1 Betting 25 s ─▶ T+34 khoá
  ─ pha 2 End_Betting 3 s ─▶ T+37 lộ ─ pha 3 Show_Result 6 / 9 / 12 s (4 / 5 / 6 lá) ─▶ quyết toán + pha 4 Finish 8 s ─▶ ván sau
```
Chu kỳ 51–57 s. Căn cứ: ảnh luật "25 giây" (cược); mốc hoạt cảnh client v2 (chia 8 s; pha 3 trọn 5/8/11 s; pha 4 trọn 7 s) + 1 s dư.
Server nhận cược tới `closes_at` (= `nt` khai báo của pha 1); client tự dừng khi còn 3 s (hợp đồng §4).
- Như Sicbo: mọi mốc lưu trong dòng ván lúc mở ⇒ pha là hàm của đồng hồ DB; chỉ hai lần ghi chuyển pha (khoá, quyết toán).
- Độ dài pha 3 phụ thuộc số lá ⇒ **không gửi `nt` của pha 3 trước khi pha 3 tới** (giống luật thưởng 22 s của Sicbo, §8 của Sicbo) —
  test khung. Can thiệp lúc khoá có thể đổi số lá ⇒ mốc lộ/quyết toán/kết thúc là cột **được ghi lại lúc khoá** (chỉ ở 1→2), không cố
  định từ lúc mở. Lịch tới lúc khoá (`opens_at`, `betting_at`, `closes_at`, `reveals_at`) vẫn bất biến.
- Gửi `tsu` pha 0 mỗi ván (như Sicbo ta làm), có `md5`.
- Số giây: đề xuất — chưa đo bản live (§10.Q6: có muốn đo như Sicbo không).

### 4.3 Lược đồ (migration `V150_baccarat.sql`, nén P7b `V151` — dải V150–V159 của Baccarat; V095 thuộc bot game bài, V100–V139 thuộc Rồng Hổ / Poker / Xì Tố / Lô Đề, V140 thuộc bản vá bảo mật trang admin)

| Bảng | Khoá | Cột chính | Ràng buộc |
|---|---|---|---|
| `game.baccarat_round` | `id` identity | `game_id`, `gn`, `status`, `opens_at`, `betting_at`, `closes_at`, `reveals_at`, `settles_at`, `ends_at`, `player_cards smallint[]`, `banker_cards smallint[]`, `result_key` (37 ký tự), `key_index`, `md5`, `steered`, `min_stake`, `closed_at`, `settled_at`, `voided_at` | `UNIQUE(game_id, gn)`; một ván sống mỗi game (chỉ mục duy nhất từng phần); mỗi bên 2–3 lá `0..51`, không NULL (CHECK — đúng luật rút lá là việc của luật thuần: mọi lần đọc ván dựng `Coup`, lá sai luật thì đọc **ném lỗi**, không ván nào trả tiền được); 🔴 **CHECK `md5 = md5(key[..keyI] ‖ keyR ‖ key[keyI+1..])`** (công thức client) trừ ván `steered`; chuyển trạng thái 1→2→3, 1→5→4; số ván, lịch tới lúc lộ, khoá, `key_index`, `md5` bất biến; bài + `settles_at`/`ends_at` + `steered` chỉ đổi ở 1→2 **và phải đánh dấu `steered`** (trigger khẳng định); chỉ ván 2/3 mới `steered` |
| `game.baccarat_round_player` | `(round_id, player_id)` | `stake`, `returned` (gồm phần hoàn khi Hoà) | khuôn Sicbo/Rồng Hổ: chỉ tăng khi ván mở, `returned` ghi một lần lúc quyết toán |
| `game.baccarat_round_gate` | `(round_id, gate)` | `stake` (`tbd`) | `gate` 1..5; chỉ ghi khi ván mở |
| `game.baccarat_bet` | `id` identity | `request_id`, `round_id`, `player_id`, `login_id`, `idx`, `gate`, `amount` | `UNIQUE(round_id, player_id, idx, gate)` (khoá yêu cầu gửi lại), `UNIQUE(request_id, gate)`; `amount` **bội 1.000**, 1.000..2^53−1; chỉ chèn khi ván mở |
| `game.baccarat_result_override` | `id` identity | `game_id`, `winner` 1..3, `player_pair`, `banker_pair`, `status` 1 chờ / 2 đã áp / 3 huỷ, `applied_round_id` | một dòng chờ mỗi game; admin ghi **lớp kết quả**, không ghi lá (như `baucua_result_override` V047) |
| `ledger.account_kind` + 1 dòng | — | `24 baccarat_round_escrow` (không âm) | — |
| `game.lease`, `game.game_switch` + dòng 420 | — | switch chèn **ĐÓNG** | như V014; `result_control` không cần dòng (admin upsert) |

Lệch so với bản duyệt (chốt khi viết mã 2026-10-29, cùng ý): vị thế giữ khuôn **mỗi người một dòng** + tổng theo cửa + từng cược của
Sicbo/Rồng Hổ (thay cho `baccarat_position` theo cửa) — để nén P7b, `report.round_positions`, lịch sử chơi và đối soát dùng nguyên
khuôn; `keyR` không lưu (suy từ lá — CHECK MD5 dựng lại nó trong SQL).

`AccountKind.BaccaratRoundEscrow = 24`, `LedgerReferenceKind.BaccaratRound = 11` (Core, chỉ thêm). Quyền `platform_app` theo cột, không
`DELETE`. Cột `key` không bao giờ vào khung trước pha 3 (test khung).

### 4.4 Đường tiền (CLAUDE.md §3 — không thương lượng)

| Bước | Giao dịch | Bút toán | Khoá chống trùng |
|---|---|---|---|
| Lô cược | `Bet`, tham chiếu `(BaccaratRound, round.id)` | −stake mỗi `player_main`, +Σ vào `baccarat_round_escrow(round)` | `bac:bet:{round}:{batch}` |
| Quyết toán (đầu pha 4) | `Settle` | escrow −Σstake; `player_main` +returned; `house_capital` ±(Σstake − Σreturned) | `bac:settle:{round}` |
| Huỷ-hoàn | `VoidRefund` | escrow −Σstake; `player_main` +stake | `bac:void:{round}` |

- Tiền tố `bac:` từ B5 (12/12). Trước đó là `bc:` — của Bầu Cua, mà mã ván hai game chạy trên hai sequence riêng ⇒ ván N của game đến
  sau gặp khoá của game đến trước và không bao giờ quyết toán được (THIET-KE-P7B §3.4).
- `returned` mỗi vị thế = `Paytable` × stake: Con thắng 2×; Cái thắng `stake + ⌊stake × 95 / 100⌋`; Hoà ⇒ Con/Cái **= stake** (hoàn),
  Hoà 9×; đôi 12×; thua 0. Phần dư của phép chia: bằng 0 vì cược bội 1.000 — `RoundRules` **khẳng định** điều đó (ném lỗi nếu khác),
  không im lặng nuốt (quy tắc 8).
- Quyết toán: câu đầu tiên `UPDATE … SET status = 3 WHERE id = $1 AND status = 2` (quy tắc 18); escrow đọc dưới khoá = Σ cược; kết quả tính
  lại bằng `Games.Baccarat.RoundRules` từ **bài đã lưu**; khoá `account_id` tăng dần; tiền chỉ về ví đầu pha 4 (không lộ kết quả qua `310`).
- Mọi thứ khác (lỗi ba loại, "không rõ" gửi lại cùng khoá, outbox cùng giao dịch, không làm gì sau COMMIT có thể ném): dùng nguyên bộ
  máy Sicbo (`SicboRoundStore`) — chép khuôn, không phát minh lại.

### 4.5 Đặt cược

Nguyên khuôn Sicbo §4.5 (đã qua 3 vòng vá trên production): `betAmount` là TỔNG trên cửa (thu phần chênh), khoá (người, gn, idx),
`remains` (`BetRefusal.NamesARefusedRequest`), bản sao do client gửi lại, trả lời sau COMMIT (`cbr` / `ep` mã lỗi cược của client).
Khác: cửa 1..5, bội 1.000, trần §4.1. Lô bot: không có (bàn ảo không ghi DB).

### 4.6 Người lái, khôi phục, xả

`BaccaratDriver` chép `SicboDriver` (lease 10 s / gia hạn 2 s / tự rào 6 s), `game_id = 420` truyền vào. Bước ghi DB: **mở** (xáo 8 bộ,
chia 4–6 lá theo luật, khoá + MD5, trong giao dịch chèn ván), **khoá** (1→2 lúc `closes_at`; can thiệp admin áp ở đây — §4.11),
**quyết toán** (2→3 đầu pha 4), **huỷ** (1→5→4). Server chết: sống lại trước giờ khoá ⇒ chạy tiếp; lỡ giờ khoá ⇒ huỷ-hoàn; ván đã khoá
luôn được quyết toán. `SIGTERM`: kết thúc hoặc huỷ-hoàn ván dở rồi thoát.

### 4.7 Cổng cc30 — xem §3.1. Baccarat khai: `ServiceId "3971"`, `HistoryGameId "ktrng_3971"`, kênh `presence-3971…`, bàn
`"3971000001"`; REST riêng `history/getStatisticBaccarat` (🔴 client gọi **không token** ⇒ trả lời không xác thực, chỉ kết quả ván, ≥ 200
ván mới trước), `action/3971/getTopWinnersInfo`, `action/3971/getTablePlayers` (thân `{totalHits, players}` — khác Sicbo); REST chung
`history/getUserHistory` (định tuyến theo `gameId`). `getLastResult`: client Kim Tài không gọi ⇒ không làm (hợp đồng §8).

### 4.8 Người kể

Khuôn `SicboNarrator`: đọc ván 4 lần/s; `tsu` mỗi lần đổi pha (pha 0 mang `md5`, `rh2` khi `gn` đổi); `tbr` ~0,4 s khi tổng đổi;
`psu` khi ghế đổi; `pse` riêng đầu pha 3 (`cr`, `gwr`, `sr`, `key`/`keyI`/`keyR`); `pfe` riêng đầu pha 4 **sau COMMIT quyết toán** (`brs`,
`pwr` với phần hoàn hoà, `tbr` ròng mỗi cửa, `prd`, `wam`, `tam`). Không khung nào nói trước điều DB chưa ghi; bài và `key` không rời DB
trước pha 3. `keyR` đề xuất: `"p1,p2[,p3]-b1,b2[,b3]"` (mã lá của §6 hợp đồng, Con trước — cùng khuôn chuỗi kết quả bản 316) — §10.Q5.

### 4.9 Đối soát

`LedgerReconciler.Baccarat.cs` (partial, khuôn `.RongHo.cs`): năm phép kiểm — escrow ván đã đóng = 0; ván sống: escrow = Σ cược = Σ vị thế;
vị thế = tổng cược của người đó; sổ cái trả mỗi người đúng `returned` (ván quyết toán) / `stake` (ván huỷ); lịch ván không đứng yên.
`ClosedSwitchSql` và kiểm mồ côi của nén học bảng `game.baccarat_round`. Hai điều bản duyệt giao cho đối soát nằm ở chỗ chặt hơn
(chốt khi viết mã): **MD5** là CHECK của V150 (ván không `steered` không thể ghi với MD5 sai); **bài đúng luật rút lá** do `Coup` từ chối
khi đọc — một ván sai luật làm mọi lần đọc ném lỗi, không trả được đồng nào (phanh hỏng thì đóng). `returned` = `RoundRules.Settle` tính
lúc quyết toán; lịch sử người chơi tính lại và đòi khớp (`BaccaratHistoryStore`).

### 4.10 Công tắc, vận hành, P7b, lịch sử chơi

`game-switch 420 open|close` có sẵn; migration chèn ĐÓNG; mở sau probe với client thật. `game-status` thêm nhánh Baccarat. Nén sổ cái
P7b: thêm hàm nén cho `BaccaratRound` (khuôn V022/V024) + đối soát nén. "Lịch sử chơi" sảnh (`GameHistory`, `HistoryRounds`): thêm
nguồn `baccarat_round` (khuôn Sicbo).

### 4.11 Can thiệp admin (sandbox — `TINH-NANG-CHO-PHEP.md`, móng `THIET-KE-ADMIN-CAN-THIEP.md`)

- **Lớp kết quả** (`OutcomeClass`): (bên thắng ∈ {Con, Cái, Hoà}) × (Con đôi?) × (Cái đôi?) = 12 lớp; `HouseNet` của một ván chỉ phụ thuộc
  lớp ⇒ không gian kết quả nhỏ, quét được như 216 bộ xúc xắc.
- **Set kết quả (một ván):** admin chọn lớp (vd. "Hoà + Cái đôi"); lúc khoá, `CoupSearch` rút ván ứng viên bằng RNG mật mã (xáo 8 bộ, chia
  theo luật) tới khi ra đúng lớp — lớp hiếm nhất (Hoà + hai đôi) ~0,05 %, trần 200.000 lần thử ≈ chắc chắn tìm được; hết trần ⇒ **giữ bài
  RNG** (phanh hỏng thì đóng, quy tắc 16) + một dòng cảnh báo. Bài vẫn đúng luật rút lá (đối soát kiểm).
- **Auto thua (thanh % 0–100):** lúc khoá, `Strikes(%, roll)` trúng ⇒ chọn lớp có `HouseNet` lớn nhất trên cược đã khoá (hoà nhau ⇒ RNG),
  rồi `CoupSearch` lớp đó. Ưu tiên: set kết quả > auto thua > RNG.
- Chỉ khi đăng ký đóng (lab-gate), đọc `result_control` trong giao dịch khoá, mọi bật/tắt ghi `audit.event`. Trang admin: thêm Baccarat vào
  trang "Chỉnh cầu" và "Auto thua" (đọc "game nào hỗ trợ"). MD5 lệch ở ván bị can thiệp: phải **kiểm client không vỡ** (e2e).
- **Trang "Chỉnh cầu → Baccarat"** (chủ dự án 2026-10-29: "kiểu như trang chỉnh bầu cua, tài xỉu, xóc đĩa … mà đẹp hơn, có chất riêng";
  kế hoạch "DUYỆT"). Asset của chủ dự án cắt từ client (`web/public/baccarat/`, 21 ảnh: bi / vòng / chấm / gạch / tam giác của bảng
  cầu, chữ 5 tụ); bảng màu Kim Tài (Cái vàng kim, Con tím hồng, Hoà cam, Đôi xanh), bàn nỉ tím viền vàng.
  - **Đọc** `game.baccarat_admin_table` (V152, chủ `admin_board_reader`, chỉ `backoffice_app` EXECUTE; `GET …/420/baccarat-table`):
    ván MỚI NHẤT mọi trạng thái (pha theo đồng hồ DB; ván đã trả thưởng hiện kết quả tới ván sau, ván huỷ hiện "huỷ"), MD5, đã lái;
    🔴 **lá bài chỉ khi ván đã khoá** (status 2/3 — như Rồng Hổ V102; đột biến "luôn trả lá" ⇒ `AdminDefinerTests` đỏ); tiền thật +
    số người mỗi tụ; người cược thật (kind 1: nhãn, IP gần nhất, số dư, lãi/lỗ trọn đời qua `report.player_lifetime`, cược từng tụ,
    tiền trả sau quyết toán); **200** ván đã trả thưởng (đúng cửa sổ popup của client) cho bảng cầu; cầu chờ.
  - **Trang** (`Baccarat.tsx`, `baccarat.css`, `baccaratRoads.ts`): dải 5 pha + vòng đếm ngược; hai tay bài (úp tới khi khoá, ngửa sau
    khoá — kèm "người chơi chưa thấy" trước giờ lật; lá thứ ba nằm ngang), huy chương kết quả, "Đã lái"; 5 tụ (nhãn client, "1 ăn N",
    tiền, người, tỉ trọng, Thắng / Hoàn); bảng người cược thật. Cột phải: chọn bên thắng + đôi, **nhà cái dự tính** trên tiền thật
    (`Paytable` chép sang TS: Con 2 · Cái 1,95 · Hoà 9 hoàn Con/Cái · Đôi 12), **bảng 12 kết quả** tô màu lời/lỗ (bấm để chọn, ♛ lời
    nhất, viền đứt = kết quả ván này), nút nhanh "Nhà lời nhất / Theo cầu / Bẻ cầu", ghi chú, Đặt / Huỷ cầu, **auto thua** ngay trong
    trang (API có sẵn). Dưới: **soi cầu** — bảng hạt 6×15, cầu lớn 6×29 (gạch Hoà + số, chấm đôi), cầu điểm, mắt to, cầu nhỏ, gián
    6×14, **hỏi cầu** (cầu phụ thêm ô gì nếu ván tới ra Con / Cái), thống kê + chuỗi bệt; lịch sử 12 ván (lá, điểm, đôi, tự nhiên, lái).
  - **Luật vẽ cầu chép đúng client** (`PopupAnalytic3971.ts`: `logicBeadPlate`, `logicBigRoad`, `logicScoreRoad`, `logicSpecialRoad`,
    `formatDataBigRoad`, `formatDataByMaxCloumn`; cỡ bảng `Config3971.ts` CONFIG_TALBE; icon theo mảng `assets` của
    `PopupAnalytic3971.prefab`: mắt to = vòng, cầu nhỏ = bi, gián = gạch, "đỏ" vẽ bằng ảnh Cái, "xanh" bằng ảnh Con). Kiểm đối chiếu:
    chạy chính các hàm của client (lấy nguyên từ tệp, lodash giả tối thiểu) và của trang trên 3.000 dãy ngẫu nhiên — 1,64 triệu ô
    khớp; đột biến (đảo đỏ/xanh; va chạm đuôi rồng về hàng 0) ⇒ báo LỆCH (một đột biến tương đương — rẽ đuôi ở đáy — được nhận ra và
    thay).
  - Không thêm can thiệp mới: vẫn ép theo lớp (bên thắng + đôi). "Lá bài đích danh" (như Rồng Hổ) đụng đường tiền lúc khoá — đề xuất riêng.

### 4.12 Bàn ảo + bot chat + Vinh danh ảo (Q7 — làm 2026-10-29, khuôn Sicbo §4.12)
Chủ dự án chốt Q7 "ngay sau khi đường tiền chạy trên production" và giao "làm phần còn lại như bàn ảo, chat…" (2026-10-29). Đúng
khuôn Sicbo (`THIET-KE-SICBO.md` §4.11–4.12, `THIET-KE-BOT-CHUNG.md` §3.1 loại 1 "toàn ảo"): **chỉ hiển thị** — không cược, không dòng
DB, không bút toán; tiền khách chỉ trong bộ nhớ từng host. Chỗ khác Sicbo ghi dưới đây.

- **Khách** (`BaccaratCrowd`): tên đám đông kind 3 từ `CrowdNames(420, …)` lúc ván mở — không còn đường dự phòng roster bot kind 2
  (Sicbo còn giữ). Compose: Seats 13 / 5,5 phút, Guests 90 / 5 phút, Racers 20 (số của Sicbo — cùng bàn cc30 7 ghế). Bật mà không có
  dòng `Crowd__Uses__420` ⇒ bàn không có ai + một dòng Error lúc khởi động. Dòng 420 dời tên của game 507 một lần lúc ship (CrowdNames
  xếp chỗ theo gid).
- **Ghế** (`BaccaratRoom`): 7 người GIÀU NHẤT bàn, người thật hay khách như nhau (luật Sicbo 2026-10-14); người vào giữa ván lọt top 7
  ngồi ngay vào ghế trống hoặc ghế khách nghèo nhất. Tiền ứng viên ghế đều theo log 20–200 tr (`BotSeats`), khách đứng log-chuẩn trung
  vị 5 tr, σ 1,3, rút lại khi chạm 20 tr; thắng ảo chặn ở 200 tr. Bus số dư không chạm tiền khách.
- **Khán giả** (`cp`): người có socket + khách + `BotAudience(420)`, đỉnh **1.000** như Sicbo (số live Kim Tài chưa đo).
- **Một ván** (`BaccaratVirtualPlan`, thuần, hạt giống từ id ván ⇒ mọi host như nhau; khung 500 ms = một `tbr`):
  - *Khách ngồi ghế cược* (khách đứng không cược): 92 % ván; ~3 mục/ván (Sicbo 5 trên 52 cửa; Kim Tài 5 cửa), mục 1 cửa 80 % · 2: 15 %
    · 3: 5 %; 55 % đặt thêm cửa đang giữ; cửa mới Con 40 · Cái 46 · Hoà 8 · mỗi Đôi 3 (%); **không bao giờ cả Con lẫn Cái** (luật cho
    phép — Q4 — nhưng người theo một cửa); tiền ý định trung vị 100K ở Con/Cái, 20K ở Hoà/Đôi (σ 1,8 như Sicbo, tối đa 30 tr), phỉnh
    1–4 như ghế live Sicbo; không cược làm tiền mình xuống dưới khách đứng giàu nhất, người thật đứng giàu nhất hay 300 nghìn; không
    quá trần cửa.
  - *Đám đông "a"* trên CẢ 5 cửa mỗi ván: trung vị lúc khoá ở đỉnh Con 52 tr · Cái 58 tr · Hoà 4,5 tr · mỗi Đôi 1,8 tr (~118 tr; Tài +
    Xỉu live Sicbo ~108 tr), × độ đầy; dao động giữa các ván, số phỉnh mỗi lượt, tỷ lệ lượt có phỉnh 1K/5K và tốc độ lượt lấy của họ
    cửa Sicbo cùng tính chất — **Con/Cái ↔ Tài/Xỉu** (ăn 1), **Hoà/Đôi ↔ Đôi N** ("1 ăn 11", gần 9 và 12 nhất) —, bay 2/3 tốc độ live
    (lệnh chủ dự án 2026-10-13); tiền dốc theo đường dốc live Sicbo. Mỗi lượt là tổng phỉnh của client (có phỉnh **2M**, tối đa **5**
    phỉnh một lượt — `Config3971.ts:63-68` — Sicbo 6; `BaccaratChips`).
  - 🔶 **Đề xuất của agent, chưa có số đo live Kim Tài** (Q6 "giữ đề xuất"): mọi con số của `BaccaratVirtualShape` — chủ dự án xem
    thử rồi chỉnh.
- **Kể** (`BaccaratNarrator`): `lbd` khách ghế dưới id, đám đông dưới "a"; `tbd` = tổng thật (DB) + ảo đã kể; `psm` tiền ảo. Khoá ⇒ đếm
  hết khung. `pfe`: thắng ảo tính bằng CHÍNH `RoundRules.Settle` trên bộ bài thật của ván (kể cả ván bị lái) — khách ghế dưới id,
  đám đông là một người cược `CrowdBettor` (id 0, không ghế, không bao giờ là người nhận) ⇒ khung `prd`/`pwr`/`tbr` không phải sửa
  (Hoà: tiền Con/Cái của đám đông về dưới "a" phần "hoàn"). Ván huỷ ⇒ hoàn tiền ảo (cả khi bị giữ ở pha khoá).
- **Không bao giờ** trong phần riêng của người chơi: lịch sử, ví, xếp hạng, dòng của chính nó trong `nlr`/`mst`/`cbr`/`pse`/`pfe` —
  đều đọc DB. Auto thua / set kết quả chỉ nhìn cược thật (`AutoLose.Worst` trên cược đã khoá), không nhìn cược ảo.
- **Bot chat** (`BaccaratBotChatter`, `BaccaratChatComposer`; mọi host): gọi cửa vừa cược (30 %, ¼ là biểu cảm "suy nghĩ"), phản ứng
  đúng lãi/lỗ ròng của chính nó (40 %, ½ biểu cảm; hoà ròng ⇒ im), câu vu vơ mỗi 3–6 s; ngân sách 20 dòng/phút, dồn 5. Từ vựng Kim
  Tài — Con, Cái, Hoà, Con đôi, Cái đôi — gieo từ `CHAT_SUGGEST` (`Config3971.ts:77`; bỏ "Còn cái nịt." vì chứa "cái"); ≤ 40 ký tự
  (`ChatPopup3971.ts:39`). Câu thắng/thua/vu vơ không chứa chữ cửa nào (test giữ — đã bắt "ngồi hoài" chứa "hoà"). Biểu cảm: bàn
  3971 có bộ `smiley_1..30` riêng nhưng CÙNG ảnh với sảnh (so từng ảnh, 2026-10-29) ⇒ dùng nguyên bảng tâm trạng của Sicbo.
- **Vinh danh ảo** (`BaccaratVirtualTop`): khuôn Sicbo — 20 tên đua/ngày (`Crowd:Uses:420:Racers`), top 1 cuối ngày 300 tr–1 tỷ,
  hạng k ≈ top 1 × k^-1,2; số bịa CHỈ trong `getTopWinnersInfo` của Baccarat; người thắng thật giữ đúng số của mình.
- **Công tắc** (compose, viết thẳng như Rồng Hổ): `Baccarat__Bots__Enabled: "true"` + `Crowd__Uses__420__*` (đổi cùng một commit);
  `BACCARAT_BOTS_CHAT_ENABLED`, `BACCARAT_VIRTUAL_TOP_ENABLED` mặc định bật (`.env` đặt `false` để tắt riêng). Mã mặc định TẮT.
- **Kiểm:** `BaccaratVirtualTableTests` (rút như nhau mọi host; khách ghế trong tiền + trần, không cả hai bên; đám đông đủ 5 cửa, trung
  vị ±25 %, tiền dốc; ghế 7 người giàu nhất, không ai đứng giàu hơn ghế; trả theo bộ bài thật, Hoà hoàn; hoàn khi huỷ; tắt ⇒ chỉ người
  thật), `BaccaratChatComposerTests`, `CrowdComposeTests` (dòng 420); `BaccaratGatewayTests` trên PostgreSQL thật: tên đám đông ngồi
  ghế, danh sách người chơi không ai đứng giàu hơn ghế, "a" trong `lbd`/`pwr`/`prd`, `tbd` khoá đủ 5 cửa, và DB **chỉ có dòng của
  người chơi** (cược, vị thế, tổng cửa, ký quỹ, 0 bút toán trên tài khoản tên); khách nói chuyện dưới id của mình, có trong lịch sử chat.

## 5. Vá client

1. **Không cần vá để kết nối** (cấu hình cc30 dùng chung — hợp đồng §2).
2. Kiểm atlas `.meta` mất tên khung (`VA-CLIENT.md` mục 1) cho bundle 3971 trên bản build; hỏng thì sửa ở nguồn.
3. Tuỳ chọn (người chơi thấy — §10.Q8): chat ở mọi số dư như Sicbo (ghi đè `CHAT_CONFIG.LIMIT_CHAT_MONEY` = -1 trong `Config3971`).
Mỗi vá ghi `VA-CLIENT.md`, build lại bằng quy trình tái lập.

## 6. Kiểm chứng

- **Luật thuần:** xác suất 5 cửa ghim bằng **phân số** (liệt kê chính xác 8 bộ) và RTP từng cửa; mọi ô của bảng rút lá 3 (10 × 11 ca);
  100.000 ván ngẫu nhiên: bài luôn đúng luật, `Σ returned + HouseNet = Σ stake`; `CoupSearch` ra đúng lớp; đột biến: đổi một ô bảng
  rút lá, đôi theo điểm thay hạng, Cái 1,95 → 2, Hoà không hoàn ⇒ test ĐỎ.
- **Dây:** khung vàng `nlr/tsu/tbr/cbr/pse/pfe/mst` (tên ngắn đúng hoa thường, `cr`, `keyI`); MD5 chèn khoá khớp công thức client; test
  "không lộ sớm" (`cr`/`key`/`nt` pha 3 không có trước pha 3); đột biến: `keyI` lệch 1, `gwr`→`gwrs`, `tbr` không ròng ⇒ ĐỎ.
- **Đường cắm cc30:** toàn bộ test Sicbo hiện có xanh **không sửa khung vàng nào**; định tuyến theo `serviceId` hai chiều (lệnh 3979 không
  tới Baccarat và ngược lại); kiểm khởi động trùng `ServiceId`; `e2e/sicbo-flow` đạt trên production sau khi tách.
- **Tiền (PostgreSQL thật, `pg-test`):** lô trùng `idx` không ghi hai lần; quyết toán đúng tới từng xu (Hoà hoàn, Cái 0,95, đôi); chết giữa
  quyết toán; hai người lái; huỷ-hoàn; can thiệp lúc khoá đổi bài + mốc mà sổ vẫn cân; đối soát sạch sau 1.000 ván. Một vòng soát đối
  kháng store/quyết toán; đột biến ≤ 12 chỉ trên mã tiền mới (theo `feedback-test-cost`).
- **Đầu–cuối (client thật):** `e2e/baccarat-flow` khuôn `sicbo-flow`: vào bàn, cược 5 cửa, `cbr`, chia úp + MD5 ở pha 0, lật bài pha 3, MD5
  khớp `key`/`keyI`/`keyR`, `pfe` + ví cc30 + `310` đúng, nối lại giữa ván, ván Hoà (ép bằng set kết quả) hiện "hoàn", không Panic_Mode ngoài
  ý muốn (đếm `glt`), popup Lịch sử / Thống kê / Vinh danh / Danh sách người chơi.

## 7. Lộ trình (sau khi duyệt) — mỗi bước: việc → verify (hiện vật) + đột biến

| Bước | Việc | Verify | Đột biến chứng minh chốt kêu |
|---|---|---|---|
| A | Chủ dự án duyệt hợp đồng + thiết kế (§10) | dòng "DUYỆT" ghi vào §10 | — |
| B | `Games.Baccarat` + test (luật, xác suất phân số, `CoupSearch`, MD5) | `dotnet test` trong `backend/` — số bài > 0, bảng xác suất khớp §4.1 | đổi ô bảng rút lá / đôi theo điểm / 1,95→2 ⇒ đỏ |
| C | Đường cắm cc30 (tách khỏi Sicbo, không đổi hành vi) — commit riêng, **deploy production trước** | test Sicbo xanh, khung vàng không đổi; `/health/version` đúng commit; `e2e/sicbo-flow` đạt trên production; Sicbo chơi được bằng tay | lệnh `serviceId` lạ tới Sicbo ⇒ test định tuyến đỏ |
| D | Migration + `BaccaratRoundStore` + đối soát + P7b + lịch sử chơi | test PG thật; `COUNT(*)` bảng/quyền trên DB test; soát đối kháng 1 vòng | bỏ `CHECK` lá / bỏ `UNIQUE request_key` / trigger cho đổi bài sau khoá ⇒ đỏ |
| E | `Platform.Protocol/Baccarat` + `BaccaratDriver/BetWriter/Narrator/Room/Rest` | khung vàng; đồng hồ giả: lịch ván, chết/đổi màu; client giả chạy trọn ván | `keyI` lệch, `nt` pha 3 lộ sớm ⇒ đỏ |
| F | Can thiệp admin: override + auto thua + trang admin | PG thật: đặt "Hoà" ⇒ ra Hoà, sổ cân; 100 % auto thua ⇒ lớp `HouseNet` max | `CoupSearch` trả sai lớp / control đọc lỗi mà vẫn ép ⇒ đỏ |
| G | Caddy (đã có `/socket.io/`, `/cc30/`), Dockerfile `COPY Games.Baccarat`, `e2e/baccarat-flow` | CI nhánh đạt; e2e trên máy viết code | — |
| H | Deploy lab (production, `VAN-HANH.md`), công tắc ĐÓNG → probe client thật → mở 420 | `/health/version` = commit; ván chạy, sổ cân (`reconcile`), chủ dự án chơi thử | — |
| I | `NHAT-KY.md`, bảng thuật ngữ `CLAUDE.md`, `README.md` (docs mới), `VA-CLIENT.md` nếu có vá | — | — |

## 8. Rủi ro

- **Chưa có số đo bản live** (khác Sicbo): thời lượng, trần, tỷ lệ là đề xuất; nếu muốn khớp live phải bắt khung (chỉ xem) — §10.Q6.
- Tách đường cắm chạm Sicbo đang LIVE ⇒ commit riêng, deploy trước, e2e; lỗi thì quay lui bằng git.
- Phần lớn ô REST/cầu (`rh2`, `getStatisticBaccarat`, top, danh sách người chơi) mới ở mức [AGENT] — phải tự đọc lại từng dòng trước
  khi cài (bước E); `rs` phải là SỐ, `pair`/`score` bắt buộc (client `.split` không kiểm) — khung vàng theo mã client.
- Ván bị can thiệp có thể đổi số lá ⇒ đổi độ dài pha 3; mốc đó ghi lúc khoá (trước khi client thấy gì) — test chứng minh.
- Atlas cc30 thiếu khung có thể làm thiếu hình lá/phỉnh — kiểm bản build ở bước G.

## 9. Đụng tệp dùng chung

`Platform.GameHost/Program.cs` (`AddBaccarat`/`MapBaccarat` + đường cắm cc30), mọi tệp `Games/Sicbo/` bị tách (bước C), `backend/Dockerfile`,
`LedgerPrimitives.cs` (2 hằng), `LedgerReconciler.cs` (`RunAsync`, `ClosedSwitchSql`), `LedgerCompactor.cs` + migration nén, `GameHistory.cs` /
`HistoryRounds.cs`, `GameSwitches.cs`, `RoundReconciliationTests`, `DependencyRulesTests`, lệnh `game-status`, trang admin (`Games.tsx`,
`AdminGameEndpoints.cs`). Không đụng tệp Tài Xỉu, khung bàn bài, Identity.

## 10. Quyết định chờ chủ dự án

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q0 | Làm bản nào trước? | **Kim Tài 420** (đã bật ở sảnh, tái dùng cổng cc30); C5 / Livestream mỗi họ một đề xuất sau |
| Q1 | Tỷ lệ "1 ăn N" | Con 2 · Cái 1,95 · Hoà 9 · Đôi 12 (luật sòng, = ảnh luật bản 328) — hay rộng tay như bản live 316/C5: Hoà 10, Đôi 13 |
| Q2 | "Đôi" = cùng hạng hay cùng điểm (ảnh luật ghi "giống điểm")? | **cùng hạng** |
| Q3 | Trần mỗi cửa (`mxa`) và tối thiểu | Con/Cái 1 tỷ · Hoà 120 tr · Đôi 120 tr · tối thiểu 1.000 |
| Q4 | Cho cược cả Con lẫn Cái cùng ván? | cho phép |
| Q5 | Chế độ `feav` 1 (MD5, cầu mini) và chuỗi `keyR` hiện trong ô MD5 | `feav` 1; `keyR = "p1,p2[,p3]-b1,b2[,b3]"` |
| Q6 | Thời lượng pha (9 / 25 / 3 / 6–12 / 8 s) — giữ đề xuất hay đo bản live (chỉ xem, tài khoản thử của chủ dự án) như Sicbo? | giữ đề xuất |
| Q7 | Bàn ảo + bot chat + vinh danh ảo: trong bản 1 hay làm ngay sau? | ngay sau, khi đường tiền đã chạy trên production |
| Q8 | Vá client cho chat ở mọi số dư (như Sicbo)? | có |
| Q9 | Can thiệp admin (set kết quả + auto thua) trong bản 1? | có (bước F) |

### Chủ dự án đã chốt (2026-10-28)
- **"Chốt theo những đề xuất của bạn"** — Q0–Q9 đúng cột "Đề xuất" ở bảng trên: Kim Tài 420 trước · tỷ lệ Con 2 · Cái 1,95 · Hoà 9 ·
  Đôi 12 · đôi theo **cùng hạng** · tối thiểu 1.000, trần Con/Cái 1 tỷ, Hoà 120 tr, mỗi Đôi 120 tr · cho cược cả Con lẫn Cái · `feav` 1,
  `keyR = "p1,p2[,p3]-b1,b2[,b3]"` · thời lượng 9 / 25 / 3 / 6–12 / 8 s · bàn ảo + bot chat ngay sau khi đường tiền chạy trên production ·
  vá chat mọi số dư · set kết quả + auto thua trong bản 1.
- **Game Livestream để sau** — "sau này có luồng Livestream mới làm game Livestream được": bản 316/504 và cả C5 324/328 (đều cần video
  người chia, `HOP-DONG-BACCARAT.md` Phụ lục A) chờ luồng Livestream.

### Chủ dự án giao (2026-10-29)
- "Tiếp tục làm phần còn lại như bàn ảo, chat … để hoàn thiện nốt" ⇒ §4.12 làm theo khuôn Sicbo. Số của `BaccaratVirtualShape` là đề
  xuất của agent (không có số đo live Kim Tài), chờ chủ dự án xem thử rồi chỉnh.
- "Baccarat kim tài hiện không có hũ, còn Baccarat livestream đợi sau này" ⇒ **không làm hũ** cho Kim Tài; Livestream chờ luồng live.
- "Giờ bạn làm tiếp theo là trang chỉnh cầu cho baccarat kim tài … đẹp hơn có chất riêng" ⇒ kế hoạch (bảng ván V152 + trang mới + deploy)
  — chủ dự án "DUYỆT" (§4.11).
