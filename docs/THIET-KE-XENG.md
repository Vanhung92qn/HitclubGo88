# Thiết kế — Xèng (họ game) · bản "Xèng Tài Xỉu" (gid 404), đi hết đường tiền
Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-05** (§10); thiết kế server của họ Xèng, bản đầu "Xèng Tài Xỉu". Hợp đồng dây: `HOP-DONG-XENG.md`.

## Mục lục
0. Tóm tắt · 1. Phạm vi · 2. Họ game và bản · 3. Kiến trúc · 4. Thiết kế chi tiết · 5. Vá client · 6. Kiểm chứng ·
7. Lộ trình (các bước, tiêu chí verify) · 8. Rủi ro · 9. Đụng tệp dùng chung · 10. Câu hỏi chờ chủ dự án

---

## 0. Tóm tắt

Xèng Tài Xỉu là **game nhà cái loại 1** (`THIET-KE-BOT-CHUNG.md` §3.1): một bàn chung, 7 ghế, 10 cửa đứng một mình, nhà cái trả theo bảng
cố định. **Không có lá bài**: đó là máy xèng hoa quả (đèn chạy trên vòng 24 ô, ô LUCKY, ô JACKPOT) cộng cửa Tài/Xỉu theo điểm 1–13
(`HOP-DONG-XENG.md` §2). Client cùng vận chuyển cc30 với Sicbo, Baccarat, Roulette nên cắm bằng một `ICc30Game` mới, **`Games/Cc30` không
sửa dòng nào** (`ICc30Seat.HandleAsync` nhận mọi sự kiện của game, `Platform.GameHost/Games/Cc30/ICc30Game.cs:11-34`). Nhưng lớp trạng
thái client khác hẳn Baccarat/Roulette (`HOP-DONG-XENG.md` §11).

Năm quyết định:

1. **Luật theo ảnh luật của client** (bảng trả, Tài/Xỉu, JACKPOT ×10 mọi cửa đã cược, LUCKY 2–3 lần, trần 50M/200M). **Xác suất là việc của
   server** (client không có số nào): đề xuất bảng trọng số vòng cho **mọi cửa hoàn ~96 %** (§4.1b, câu hỏi Q1).
2. **Kết quả rút lúc KHOÁ** bằng RNG mật mã (client không có MD5). Set kết quả và auto thua áp ngay lúc đó, không ghi đè gì.
3. **Năm pha 0 → 4**; kết quả lên dây trong `tsu` **của bàn** ở pha 3; quyết toán đầu pha 4, `pfe` sau `COMMIT`. Độ dài pha 3, pha 4 theo kết quả
   (LUCKY, JACKPOT), ghi lúc khoá.
4. **Đường tiền khuôn Roulette, bỏ huỷ cược.** Khác duy nhất ở cửa vào: lệnh cược **không có `idx`**, nên danh tính lệnh là **`commandId`**
   (UUID của client); `betAmount` vẫn là TỔNG nên gửi lại không thu hai lần.
5. **JACKPOT là một dòng ×10 trong bảng trả**, nhà cái trả trong cùng giao dịch quyết toán — không khung hũ (client không có đồng hồ hũ).

Thứ tự: lõi tiền và game → admin chỉnh kết quả + auto thua → bàn ảo + bot chat + Vinh danh ảo (nếu §10 duyệt).

## 1. Phạm vi

**Trong:** bàn 404 chơi đầu–cuối với client thật: vào bàn, cược 10 cửa, quay đèn (thường, LUCKY, JACKPOT), quyết toán, ví cc30 và `310` sảnh,
nối lại (`glt`/`mst`), 7 ghế, chat, lịch sử cược, thanh lịch sử 15 ván, top thắng ngày, danh sách người chơi; công tắc (đóng sẵn); đối soát;
huỷ-hoàn khi server chết; nén P7b + "lịch sử chơi" sảnh; set kết quả + auto thua + trang admin "Chỉnh cầu → Xèng".

**Trong, nếu duyệt (§10):** bàn ảo + bot chat + Vinh danh ảo; vá client chat mọi số dư.

**Ngoài:** quỹ hũ (§4.13), đo bản live, gộp main, deploy, mở công tắc, phát hành client (lead làm).

## 2. Họ game và bản (CLAUDE.md §2)

Game mới, một bản ⇒ mã tạm ở tầng họ: luật `Games.Xeng`, host `Platform.GameHost/Games/Xeng/`, bảng `game.xeng_*` có `game_id`. Tầng họ không ghi
cứng gid (bộ lưu nhận gid làm tham số). Bản thứ hai tới thì tách `Games/Xeng/<Bản>/` trong cùng đợt.

## 3. Kiến trúc

```
                     PostgreSQL — sự thật duy nhất
  game.lease(404) · game.game_switch(404) · game.xeng_round · _round_player · _round_gate · _bet · _result_override · ledger.*
     ▲ chuyển pha có điều kiện      ▲ lô cược (1 giao dịch / lô)           ▲ đọc 4 lần/s
  ┌──┴────── gamehost giữ quyền lái 404 ──┴───────────────────────────┐   ┌─── gamehost khác ───┐
  │ XengDriver: mở · khoá (rút điểm + vòng + cần gạt) · quyết toán · huỷ │   │ XengBetWriter       │
  │ XengBetWriter · XengNarrator (tsu/tbr/psu/pfe)                      │   │ XengNarrator        │
  │ Cc30Gateway (không đổi) ─► Sicbo 3979 │ Baccarat 3971 │ Roulette 3959 │ Xèng 3985 │   └──────────┘
  └─────────────────────────────────────────────────────────────────────┘
     sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 (sảnh) + wallet-updated (cc30)
```

### 3.1 Cắm (như `RouletteHosting.cs`)

- `XengHosting.AddXeng` đăng ký store, driver (tham gia xả), writer, narrator, room, rồi `AddSingleton<ICc30Game, XengGame>()` (dịch vụ
  `"3985"`) — **trước** `AddCc30` (`Program.cs:35-39`; `AddCc30` ném lỗi nếu chưa game nào, trùng `ServiceId` thì host không lên:
  `Cc30Hosting.cs:28-31, 73-83`).
- `XengRest`: `ICc30History` (`ktrng_3985`, trùng `GameId` ⇒ ném lỗi, `Cc30Rest.cs:87-92`) + `action/3985/getTopWinnersInfo`,
  `action/3985/getTablePlayers`. Không đường thống kê, không lịch sử hũ (client không gọi). Hai đường `getStatisticHistoryFull` và
  `jackpothistory/rng` hôm nay chỉ của Roulette, không định tuyến theo `gameId` — Xèng không chạm.
- `Program.cs` thêm 3 dòng (`AddXeng`, `AddXengRest`, `MapXengRest`); `Platform.Infrastructure.csproj` tham chiếu `Games.Xeng` (host tới qua
  Infrastructure như Roulette); `backend/Dockerfile` thêm `COPY src/Games.Xeng/Games.Xeng.csproj src/Games.Xeng/`; `python -B
  tools/test_service_tags.py` xanh (bài này đòi mọi dự án host chạm tới có dòng `COPY` và đầu vào host = `backend/src` trừ năm dự án).
- **Chứng minh không đổi Sicbo, Baccarat, Roulette:** `git diff --stat origin/main -- backend/src/Platform.GameHost/Games/{Cc30,Sicbo,Baccarat,Roulette}
  backend/src/Games.{Sicbo,Baccarat,Roulette} backend/src/Platform.Protocol/{Cc30,Sicbo,Baccarat,Roulette}` **rỗng**, và
  `SicboGatewayTests`, `BaccaratGatewayTests`, `RouletteGatewayTests`, `Cc30RoutingTests` xanh không sửa.

### 3.2 Mã

- `Games.Xeng` (thuần, không I/O, RNG và đồng hồ tiêm vào): `Ring` (bố cục 24 ô), `SymbolKind`, `Gate`, `ScoreSide`, `Paytable`, `RoundResult`
  (điểm + ô dừng + ô LUCKY; dựng là kiểm luật, sai ⇒ ném lỗi), `RingWeights`, `RoundDraw`, `RoundRules.Settle`, `BetAdmission`, `RoundSchedule`,
  `AutoLose`, `OutcomeClass`, `ResultOrder` (lệnh set kết quả).
- `Platform.Protocol/Xeng/`: `XengFrames`, `XengRestBodies`, `XengWire` (dịch vụ `"3985"`).
- `Platform.Infrastructure/Games/Xeng/`: `XengRoundStore`, `XengHistoryStore`, `XengRecords`; `Reconciliation/LedgerReconciler.Xeng.cs`;
  `Backoffice/XengResultAdmin.cs`.
- `Platform.GameHost/Games/Xeng/`: `XengDriver`, `XengBetWriter`, `XengNarrator`, `XengNarration`, `XengRoom`, `XengSession`, `XengRest`,
  `XengHosting`, `XengOptions`, `XengMetrics` (bàn ảo sau: `XengCrowd`, `XengVirtual*`, `XengBotChatter`, `XengChatComposer`, `XengVirtualTop`).
- `tools/xeng-diff/`: đọc thẳng `R3985L.scene` + `Config3985.ts`, so bố cục 24 ô, 19 loại, 10 cửa, thứ tự ô cược với bảng C# (khuôn `roulette-diff`).

Khuôn Roulette đã qua nhiều vòng vá trên production: chép khuôn, không phát minh lại; chỗ khác ghi rõ dưới đây.

## 4. Thiết kế chi tiết

### 4.1 Luật, tham số (ảnh luật client — `HOP-DONG-XENG.md` §9)

| Cửa (`type`) | Ô thắng trên vòng ⇒ trả (gồm vốn) |
|---|---|
| 9 Ngôi sao · 5 Táo · 3 Xoài · 4 Dưa hấu · 6 Cam · 7 Chuông · 10 777 | ô thường: ×5 · ×10 · ×15 · ×20 · ×20 · ×30 · ×40; ô "x3" của chính hình đó: ×3 |
| 8 BAR | ô BAR x25 ⇒ ×25 · x50 ⇒ ×50 · x100 ⇒ ×100 |
| 1 Tài · 2 Xỉu | điểm 8–13 ⇒ Tài ×2 · 1–6 ⇒ Xỉu ×2 · **7 ⇒ cả hai thua** |
| mọi cửa đã cược | đèn dừng ở **JACKPOT** ⇒ thêm ×10 tiền cược của cửa đó (cộng với Tài/Xỉu nếu thắng theo điểm) |

- **Một ván** = điểm (1..13) + **ô dừng** (1..24); dừng ở LUCKY thì thêm **2 hoặc 3 ô may mắn** (không bao giờ JACKPOT, LUCKY; không trùng —
  Q3), mỗi ô tính thắng như ô dừng. Tài/Xỉu không quay lại ở LUCKY. Trả của một cửa = cược × (Σ hệ số các ô sáng thuộc cửa đó + 10·[JACKPOT] +
  2·[Tài/Xỉu đúng điểm]).
- **Điểm** đều trên 1..13 (ảnh luật "chạy ngẫu nhiên các điểm từ 1 đến 13"), độc lập với vòng (Q2).
- Tối thiểu 1.000 xu, mọi số tiền **bội 1.000** (phỉnh nhỏ nhất) — mọi hệ số là số nguyên ⇒ không phép chia, không phần dư (quy tắc 8).
- Trần mỗi người mỗi cửa mỗi ván (`mxa`): 8 cửa hoa quả + BAR **50M**, Tài/Xỉu **200M** — đúng ảnh luật và `Config3985.MAX_BET` (Q4).
- Phỉnh `rob` = mặc định client `1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000` (CFG:46-52).
- `gr` = `"1|1:2,2|1:2,3|1:15,4|1:20,5|1:10,6|1:20,7|1:30,8|1:100,9|1:5,10|1:40"` (BAR in hệ số cao nhất, như ảnh chụp bàn ở IMG1); `j` = `"1:10"`.
- Cho cược cả Tài lẫn Xỉu cùng ván: client không cấm.
- Bố cục vòng: đúng bố cục mặc định của cảnh client (`HOP-DONG-XENG.md` §10), hằng số trong `Ring`, `tools/xeng-diff` ghim.
- Trả tối đa một người một ván: LUCKY sáng cả ba ô BAR ⇒ 50M × 175 = 8,75 tỷ xu (≪ 2^53 − 1); JACKPOT cược đủ trần cả 10 cửa ⇒ 8,4 tỷ.

### 4.1b Xác suất và RTP (Q1) — đề xuất, tính chính xác

Ảnh luật và mã client **không có xác suất nào**. Nếu đèn dừng đều 24 ô, cửa BAR hoàn 729 %, Tài/Xỉu 134 % (JACKPOT 1/24 × 10) ⇒ server gốc
chắc chắn rút có trọng số. Đề xuất (mô hình mọi ô cùng loại cùng trọng số):

- **JACKPOT 0,4 %** (≈ 1 ván / 250), **LUCKY 3 %** (≈ 1 ván / 33), LUCKY chạy 2 hay 3 lần mỗi bên 50 %, các ô may mắn rút theo cùng trọng số (bỏ
  JACKPOT, LUCKY, bỏ loại đã ra).
- Mọi cửa hoa quả hoàn như nhau: mỗi cửa lấy ~32 % phần hoàn từ ô "x3" của nó, phần còn lại từ ô thường; BAR chia đều cho x25 / x50 / x100.

| Loại ô | Số ô | Xác suất cả loại | | Loại ô | Số ô | Xác suất cả loại |
|---|---|---|---|---|---|---|
| Ngôi sao | 2 | 11,568 % | | Ngôi sao x3 | 1 | 9,177 % |
| Táo | 2 | 5,784 % | | Táo x3 | 1 | 9,177 % |
| Xoài | 2 | 3,856 % | | Xoài x3 | 1 | 9,177 % |
| Dưa hấu | 2 | 2,892 % | | Dưa hấu x3 | 1 | 9,177 % |
| Cam | 2 | 2,892 % | | Cam x3 | 1 | 9,177 % |
| Chuông | 1 | 1,928 % | | Chuông x3 | 1 | 9,177 % |
| 777 | 1 | 1,446 % | | 777 x3 | 1 | 9,177 % |
| BAR x25 · x50 · x100 | 1 · 1 · 1 | 1,138 · 0,569 · 0,285 % | | JACKPOT · LUCKY | 1 · 1 | 0,400 · 3,000 % |

**Kết quả (liệt kê chính xác mọi chuỗi LUCKY, phân số):** Ngôi sao 95,83 % · Táo 96,09 % · Xoài 96,18 % · Dưa hấu 96,22 % · Cam 96,22 % · Chuông
96,26 % · 777 96,28 % · BAR 96,49 % · **Tài/Xỉu 96,31 %** (= 12/13 + 10 × 0,4 %). Cách hiểu "LUCKY không trùng ô" thay vì "không trùng loại" cho
95,8–96,4 %, gần như nhau. Hệ quả nhìn thấy: đèn dừng ở ô "x3" **~64 %** số ván (ô rẻ là phần lớn — tất yếu khi 8 cửa cùng hoàn 96 % mà mỗi ván chỉ
một ô sáng).

Bảng trọng số nguyên (phần triệu) ghim trong `RingWeights` cùng **test RTP bằng phân số** (như xác suất Baccarat). Đổi đích (vd. 95 % / 97 %) hay tần
suất JACKPOT/LUCKY thì tính lại theo cùng công thức, chạy lại test.

### 4.2 Lịch một ván (đồng hồ DB)

```
opens_at=T ─ pha 0 Start 3 s ─▶ T+3 ─ pha 1 Betting 25 s ─▶ T+28 khoá (rút điểm + vòng + cần gạt)
  ─ pha 2 End_Betting 2 s ─▶ T+30 lộ ─ pha 3 Show_Result 8 s (+3 s mỗi ô LUCKY) ─▶ quyết toán + pfe + pha 4 Finish 7 s (JACKPOT 14 s) ─▶ ván sau
```
- Chu kỳ: thường 45 s; LUCKY 2 / 3 ô: 51 / 54 s; JACKPOT 52 s. Pha 3 đủ cho đèn chạy thường ≥ 5 s rồi mỗi ô LUCKY ≤ 2,4 s (`HOP-DONG-XENG.md` §7);
  pha 4 đủ hàng hoạt cảnh (~5 s; JACKPOT ~11,5 s) + dư.
- `opens_at`, `betting_at`, `closes_at`, `reveals_at` cố định lúc mở; `settles_at`, `ends_at` **chỉ ghi ở 1→2** (lúc khoá, khi đã biết kết quả) —
  như Baccarat ghi mốc pha 3 lúc khoá. `nt` của pha 3 chỉ lên dây ở pha 3 ⇒ không lộ "ván này có LUCKY" sớm.
- Server nhận cược tới `closes_at` (= `nt` pha 1); client tự dừng trước 1,5 s.
- Mọi mốc nằm trong dòng ván; pha là hàm của đồng hồ DB; hai lần ghi chuyển pha (khoá, quyết toán).

### 4.3 Lược đồ (`V250_xeng.sql`, nén `V251_xeng_compaction.sql`, admin `V252_xeng_admin_table.sql`; EF `20261106040000_Xeng`, `…041000_XengCompaction`, `…042000_XengAdminTable`)

Khuôn `V190_roulette.sql`, bỏ huỷ cược. Khác:

| Bảng | Cột và ràng buộc |
|---|---|
| `game.xeng_round` | `id`, `game_id`, `gn`, `status` (1 mở · 2 khoá · 3 quyết toán · 5 đang huỷ · 4 đã huỷ), sáu mốc, `score smallint` (1..13), `cells smallint[]` (vị trí 1..24: một ô, hoặc ô LUCKY + 2–3 ô), `steered boolean`, dấu `closed_at/settled_at/voided_at`. CHECK: `score`, `cells` có ⇔ `status IN (2, 3)`; độ dài 1, 3 hoặc 4; một chiều; giá trị 1..24, không phần tử NULL. Luật đầy đủ (ô đầu là LUCKY ⇔ có ô may mắn; ô may mắn không JACKPOT/LUCKY, khác loại — tức cũng không trùng ô) do `RoundResult.Of` kiểm **mỗi lần đọc** — sai ⇒ ném lỗi, không trả đồng nào (như `Coup` của Baccarat). Trigger chỉ từ chối: chuyển 1→2, 1→5, 2→3, 5→4; kết quả, `steered`, `settles_at`, `ends_at` chỉ ghi ở 1→2; lịch còn lại bất biến. `UNIQUE (game_id, gn)`; một ván sống mỗi game (chỉ mục từng phần) |
| `game.xeng_round_player` | `(round_id, player_id)`, `stake` chỉ tăng khi ván mở, `returned` ghi một lần lúc quyết toán (trigger) |
| `game.xeng_round_gate` | `(round_id, gate)`, `gate` 1..10, `stake` chỉ tăng khi ván mở |
| `game.xeng_bet` | khuôn `roulette_bet` bỏ `idx`, `cancelled_by`; thêm 🔴 **`command_id text NOT NULL`** (1..64 ký tự `[A-Za-z0-9_-]`: client gửi 32 chữ số hex, `game-network.ts:1983-1988`; mã khác dạng bị từ chối `Malformed` trước khi chạm DB). `UNIQUE (round_id, player_id, command_id, gate)` (khoá yêu cầu gửi lại), `UNIQUE (request_id, gate)`; `amount % 1000 = 0`, `gate` 1..10; chỉ chèn khi ván mở (trigger câu lệnh, khuôn GAM03) |
| `game.xeng_result_override` | `score` (NULL = rút), `stop_symbol` 1..19 (NULL = rút), `lucky_symbols smallint[]` (2–3 loại thường khác nhau, chỉ khi `stop_symbol` = 19; CHECK đủ luật của `ResultOrder`, kể cả `stop_symbol` NULL và phần tử NULL), `status` 1 chờ / 2 đã áp / 3 huỷ, `created_by`, `note`, `applied_round_id`. Một dòng chờ mỗi game; quyền cột `backoffice_app`/`platform_app` như V190 |
| `ledger.account_kind` | `(65, 'xeng_round_escrow', false, false)` — tên = snake_case của thành viên enum (`LedgerSmokeTests.cs:20-21`) |
| `game.lease`, `game.game_switch` | dòng 404; switch chèn **ĐÓNG** (`changed_by 'migration V250'`) |

`AccountKind.XengRoundEscrow = 65`, `LedgerReferenceKind.XengRound = 22`. Quyền `platform_app` theo cột, không `DELETE`. Trước khi tạo migration: so
dấu EF với `origin/main` (hôm nay cao nhất `20261105180000`).

### 4.4 Đường tiền (CLAUDE.md §3)

| Bước | `TransactionKind` | Bút toán | Khoá chống trùng |
|---|---|---|---|
| Lô cược | `Bet` (20) | −stake mỗi `player_main`, +Σ vào `xeng_round_escrow(round)` | `xg:bet:{round}:{instance}:{n}` |
| Quyết toán | `Settle` (21) | escrow −Σstake; `player_main` +returned; `house_capital` ±(Σstake − Σreturned) | `xg:settle:{round}` |
| Huỷ-hoàn ván | `VoidRefund` (22) | escrow −Σstake; `player_main` +stake | `xg:void:{round}` |

- Tham chiếu mọi giao dịch: `(XengRound, round.id)`. Chỉ ba kiểu 20/21/22: nén P7b từ chối kiểu khác trên ván không phải bàn bài (`V201:514-526`).
- `returned` = `Games.Xeng.RoundRules.Settle` trên **kết quả đã lưu** + cược đã khoá. JACKPOT, LUCKY chỉ là hệ số trong `Settle` — cùng một giao dịch.
- Quyết toán: câu đầu `UPDATE … SET status = 3 WHERE id = $1 AND status = 2` (quy tắc 18); escrow đọc dưới khoá phải = Σ vị thế, lệch ⇒ ném lỗi, không
  trả (quy tắc 16); khoá `account_id` tăng dần; tiền về ví đầu pha 4 (không lộ kết quả qua `310` trước khi client quay xong).
- Lỗi ba loại, "không rõ" gửi lại cùng khoá, outbox cùng giao dịch, sau `COMMIT` không làm gì có thể ném: dùng nguyên `PostgresLedger.PostWithinLockedAsync`
  như `RouletteRoundStore` (`PostgresLedger.cs:206-270`; hợp đồng lỗi `ILedger.cs:5-22`).

### 4.5 Đặt cược — 🔴 không có `idx`

Nguyên khuôn `RouletteRoundStore.PostBetBatchAsync` + `RouletteBetWriter` (lô ≤ 256 lệnh / giao dịch, một lô bay, giữ thứ tự từng socket, trả lời sau
`COMMIT`), đổi **danh tính lệnh**:

| | Roulette | Xèng |
|---|---|---|
| Danh tính lệnh | `(người, idx)` khắp nơi: lô từ chối trùng, dò gửi lại trên `roulette_bet`, đọc số phận lô, chữ ý định sổ cái | **`(ván, người, command_id)`** — `commandId` là UUID client, giữ nguyên khi gửi lại (`game-network.ts:301-305`). Lệnh không có `commandId` ⇒ từ chối `ep 0031`, chưa ghi gì |
| `remains` | từ chối lệnh nêu tên lệnh đã bị từ chối (`NamesARefusedRequest`) | không có ô này ⇒ không có luật đó (xem dưới) |
| Gửi lại sau Panic_Mode | `idx` cũ | commandId **mới**, vẫn là tổng ⇒ chỉ thu phần chênh |
| Kết quả "không rõ" của một lô | session trả `ep 0031` | 🔴 **không trả gì**: client hết 3 s ⇒ Panic_Mode ⇒ `glt` ⇒ `mst` đọc DB (quy tắc 10, 19). Báo lead xem lại chỗ này ở Roulette, không sửa ở làn này |
| `cbr` | một khung một lệnh (đã vậy) | như vậy, `cId` = đúng một commandId (client so khớp nguyên) |

- Tổng trên cửa ⇒ thu `max(0, tổng − đang giữ)` từng cửa; lệnh mà mọi cửa đều đã đủ ⇒ không giao dịch, vẫn `cbr` với tổng hiện tại (khuôn `IsMetBy`).
- Hệ quả của việc không có `remains`: lệnh A bị từ chối (client trả phỉnh A), lệnh B gửi trước khi biết, tổng của B gồm phỉnh của A ⇒ server thu cả phần
  đó **chỉ khi** lý do từ chối A đã hết lúc xử B (số dư vừa tăng). Khi đó `cbr` của B mang `pbd` thật nên client hiện đúng số đã thu. Tiền luôn khớp DB;
  chỉ là phỉnh "bay về rồi bay ra". Không vá được ở server mà không có `remains` — ghi để biết, test ghim hành vi.
- Kiểm ở server: ván mở và trước `closes_at` (đọc `FOR SHARE` dòng ván), cửa 1..10, bội 1.000, trần `mxa`, số dư (sổ cái từ chối khi thiếu).

### 4.6 Người lái, khôi phục, xả

`XengDriver` chép `RouletteDriver` (lease 10 s / gia hạn 2 s / tự rào 6 s), `game_id` truyền vào. Bước ghi DB: **mở** (lịch, chưa kết quả), **khoá** (1→2 lúc
`closes_at`: rút điểm + vòng + cần gạt, ghi `settles_at`/`ends_at` theo kết quả, trong giao dịch khoá), **quyết toán** (2→3 lúc `settles_at`), **huỷ** (1→5→4).
Sống lại trước giờ khoá ⇒ chạy tiếp; lỡ giờ khoá ⇒ huỷ-hoàn; ván đã khoá luôn được quyết toán. `SIGTERM`: kết thúc hoặc huỷ-hoàn ván dở rồi thoát. Lỗi
DB tạm (`DatabaseWork.IsTransient`) ⇒ Warning, không Error.

### 4.7 Người kể

Khuôn `RouletteNarrator` (nhịp 250 ms, đọc ván + đồng hồ DB):
- `tsu` mỗi lần đổi pha: pha 0 mang `mxa`, `rh`; **pha 3 mang `r` + `p`**; pha 4 mang `rh` đã có ván này. `tbr` ~500 ms khi tổng đổi (bộ đếm `v` riêng
  mỗi ván); `psu` ≤ 1 lần/s khi ghế đổi; `pfe` riêng đầu pha 4 **sau COMMIT quyết toán**, rồi `wallet-updated`.
- 🔴 **Kết quả không rời DB trước pha 3**: bộ dựng khung chỉ nhận ván `status IN (2, 3)` **và** đồng hồ ≥ `reveals_at`; test "không lộ sớm" dò `r`, `p`, `nt`
  pha 3 ở mọi khung trước đó (tương đương "lá chưa lật không xuống client").
- Ván huỷ-hoàn giữ ở pha 2 tới khi ván sau mở (như Baccarat/Roulette): pha 3/4 mà thiếu `r`, `gwr` là client hỏng (`HOP-DONG-XENG.md` §5.6).
- **Hạn báo cho client** (`XengNarration.Shown`): pha 3 và pha 4 báo hết **muộn hơn mốc DB 1 s** (`Tail`). Khung kế tiếp của chúng chờ server (quyết
  toán, ván sau mở) rồi mới đi ở nhịp kế của người kể, còn client chỉ chờ tới hạn + 1 s rồi Panic_Mode → `glt` (`GameState3985.ts:209-227`). Đo trên
  client thật 06/11: `tsu` pha 4 tới sau hạn pha 3 1,07 s ⇒ client panic. Đèn vẫn dừng trước hạn được báo (client rải đường chạy theo thời gian còn lại,
  `RollerSymbols3985.ts:411-437`). Pha đang chờ server (ván mở chưa khoá, ván đã khoá chưa quyết toán, ván sau chưa mở, ván huỷ-hoàn) báo hạn **≥ now + 3 s**
  (`Hold`) ở mọi khung báo pha đó — lúc đổi pha, lúc người vào bàn, lúc `glt`.
- `p` = ô dừng cuối của ván trước; `rh` = 15 ván đã quyết toán, mới trước, `"<mã điểm>:<loại ô dừng>"`.
- Bộ dựng khung nhận **xu**, tự chia 100 theo ô; ném lỗi nếu số tiền không bội 100 (mọi số tiền đã bội 1.000).
- Lỗi đọc: Warning, hạn một dòng mỗi 10 s (như Roulette).

### 4.8 REST

`history/getUserHistory` qua `ICc30History` (`XengHistoryStore`): ván đã quyết toán có cược; `items` theo cửa (`gain` = trả − cược), `result[0]` = loại các
ô sáng + mã điểm + điểm. `getLastResult`: client không gọi ⇒ trả rỗng. `getTopWinnersInfo`: như Baccarat (thắng ròng trong ngày nghiệp vụ, `winAmount` là
số). `getTablePlayers`: dạng Sicbo/Roulette `{currPage,totalPage,players}`.

### 4.9 Đối soát

`LedgerReconciler.Xeng.cs` (khuôn `.Roulette.cs`, bỏ phép huỷ cược): escrow ván đã đóng = 0; ván sống: escrow = Σ cược = Σ vị thế; vị thế = Σ cược của người
đó; tổng cửa = Σ cược theo cửa; sổ cái mỗi người: nợ = `stake`, có = `returned` (quyết toán) / `stake` (huỷ); không ván sống quá `settles_at` + biên; ván
quyết toán trong 2 ngày được **tính lại bằng `RoundRules.Settle`** trên kết quả đã lưu và so. `LedgerReconciler.cs` (`RunAsync`, `ClosedSwitchSql`),
`LedgerReconciler.Compaction.cs`, `ReconciliationReport.cs` (các `ReconciliationCheck` + dòng `IsOperational`) thêm dòng.

### 4.10 Công tắc, P7b, lịch sử chơi

- `game-switch 404 open|close` có sẵn; migration chèn ĐÓNG; `GameSwitches.StatusSql` thêm nhánh; `GameStatusCoverageTests`, `GameSwitchTests` (đếm dòng)
  thêm dòng.
- **Nén `V251`**: dựng 5 hàm (`report.round_positions`, `ledger.compactable_rounds`, `ledger.overdue_rounds`, `ledger.compact_rounds`,
  `ledger.sweep_orphan_escrows`) từ **định nghĩa mới nhất trên `origin/main`** (hôm nay V201; V203, V270, V105 không thay hàm nào), thêm nhánh Xèng;
  nới `ck_compaction_batch_kind`; chỉ mục theo giờ kết thúc; quyền `ledger_compactor`, `admin_board_reader`. 🔴 Các làn đợt 6 cùng thay 5 hàm này ⇒ lead
  dựng lại chuỗi khi gộp (ghi trong handoff).
- `LedgerCompactor.cs` (`Kinds`, hợp các ngày), `CompactionWorld.cs` (bảng có cột thời gian, loại escrow), `LedgerCompactionTests.cs:52` (thêm `0L`),
  `XengCompactionTests` mới (khuôn `RouletteCompactionTests`).
- `HistoryRounds.cs` (nhánh đọc, `ServiceOf` 404 ⇒ "Xèng", tên cửa: Tài, Xỉu, Xoài, Dưa hấu, Táo, Cam, Chuông, BAR, Ngôi sao, 777) + `GameHistory.IsRound`.

### 4.11 Can thiệp admin (sandbox — `TINH-NANG-CHO-PHEP.md`, `THIET-KE-ADMIN-CAN-THIEP.md`)

Client không có MD5 ⇒ `steered` chỉ để trang admin hiện "đã lái".
- **Không gian kết quả theo LỚP:** vòng tính theo loại ô (17 loại thường + JACKPOT + LUCKY × {2, 3 loại khác nhau} = 834 lớp) × mặt điểm (Xỉu / 7 / Tài)
  = 2.502 lớp; `HouseNet` của lớp quét bằng chính `RoundRules.Settle`.
- **Set kết quả (một ván):** admin chọn điểm (1..13 hoặc để ngẫu nhiên) và/hoặc ô (một loại 1..19; LUCKY thì chọn 2–3 loại may mắn). Áp lúc khoá, một lần
  (`xeng_result_override`, `FOR UPDATE SKIP LOCKED`); phần để trống rút RNG; vị trí cụ thể của loại đã chọn rút RNG mật mã trong các ô cùng loại.
- **Auto thua (% 0–100):** `Strikes(%, roll)` trúng ⇒ lớp có `HouseNet` lớn nhất trên **cược thật đã khoá**; hoà nhau ⇒ rút theo **xác suất tự nhiên** của
  các lớp hoà (để cầu nhìn tự nhiên — nhiều lớp hoà khi người chơi chỉ cược vài cửa). Đọc `result_control` lỗi ⇒ giữ RNG (quy tắc 16).
- Ưu tiên: set > auto > RNG. Đăng ký mở ⇒ về RNG (lab-gate). Mọi bật/tắt ghi `audit.event` cùng giao dịch.
- **Trang "Chỉnh cầu → Xèng"** (khuôn Roulette/Baccarat, ảnh hình cắt từ chính client vào `web/public/xeng/`): đọc `game.xeng_admin_table(smallint)` (V252,
  chủ `admin_board_reader`, chỉ `backoffice_app` EXECUTE); pha + đếm ngược; vòng 24 ô; tiền thật + số người mỗi cửa; bảng người cược thật; cột phải chọn
  điểm + ô (lưới 19 loại tô lời/lỗ nhà cái trên tiền thật, nút "Nhà lời nhất"), ghi chú, Đặt / Huỷ, auto thua ngay trong trang; dưới: 15 ván gần nhất. Kết
  quả ván chỉ hiện khi ván đã khoá (test `AdminDefinerTests`). `AdminGameEndpoints.cs` + `App.tsx`, `Games.tsx`, `AutoLose.tsx`, `api.ts` thêm dòng.
- **Đã làm (bước G, 06/11):** lưới là 19 hình × 3 mặt điểm (57 ô; `pictures[].houseNet` = [Xỉu, 7, Tài]) — bấm một ô là chọn hình + mặt, điểm rút trong mặt đó
  (đổi được bằng hàng nút điểm). Dòng LUCKY là bộ hình tốt nhất cho nhà cái của từng mặt (bấm thì mang theo bộ hình đó). LUCKY trả ít nhất bằng một hình của
  nó ⇒ mức giữ cao nhất mọi lớp (`bestNet`, đúng thước của auto thua) luôn nằm ở một dòng hình thường; "Nhà lời nhất" rút ngẫu nhiên trong các ô đạt mức đó.
  Bảng còn trả `ring` (24 ô theo hình) và `boxes` (10 hộp, hệ số in trên hộp) từ chính luật game, trang không chép bảng nào. Đơn không đặt được (điểm ngoài
  1–13, hình ngoài vòng, LUCKY sai số hình / trùng / có JACKPOT, đơn rỗng) ⇒ 400, không ghi gì (`XengResultAdmin.IsOrder`, dùng chính `ResultOrder.Of`).

### 4.12 Bàn ảo + bot chat + Vinh danh ảo (nếu duyệt — khuôn Baccarat §4.12, Roulette §4.14)

Chỉ hiển thị: không cược, không dòng DB, không bút toán; tiền khách chỉ trong bộ nhớ host. Tên đám đông kind 3 qua `CrowdNames(404, …)`;
`Crowd__Uses__404__*` trong compose (Seats 13 / 5,5 phút, Guests 90 / 5 phút, Racers 20); `BotAudience` đỉnh 1.000. 🔴 404 đứng trước 407/420/427/506/507
theo gid ⇒ thêm dòng 404 **dời tên một lần** ở các game đó lúc ship (như 420, 427 đã dời 507).
- Ghế: 7 người giàu nhất, người thật hay khách như nhau; khách ghế cược ~90 % ván, 1–3 cửa; đám đông `"a"` trên cả 10 cửa, Tài/Xỉu nặng nhất (cửa ăn 1
  như Tài/Xỉu Sicbo), hoa quả nhẹ, BAR/777 nhỏ — **số của agent, chưa đo live**, chủ dự án xem thử rồi chỉnh.
- `pfe` tính thắng ảo bằng `RoundRules.Settle` trên kết quả thật của ván; đám đông là người cược id 0; ván JACKPOT: `jpn` có cả khách.
- Chat: từ vựng gieo từ `CHAT_SUGGEST` (Tài, Xỉu, BAR, Cam, ngôi sao, nổ hũ — CFG:58); ≤ 30 ký tự (khung chat cắt `limittedStr` 30,
  `ChatPopup3985.ts:195, 490`); câu thắng/thua đúng lãi/lỗ của chính khách; 20 dòng/phút.
- Vinh danh ảo khuôn `BaccaratVirtualTop`. Công tắc riêng, mã mặc định TẮT.
- **Đã làm (bước H, 06/11) — chép khuôn Roulette, bỏ phần hũ:** `XengBotOptions` (`Xeng:Bots:Enabled/ChatEnabled/ChatPerMinute/VirtualTopEnabled`, mã mặc
  định TẮT cả; compose BẬT như Roulette), `XengCrowd`, `XengChips`, `XengVirtualShape`, `XengVirtualPlan`, `XengVirtualTable`, `XengChatComposer`,
  `XengBotChatter`, `XengVirtualTop`; người kể ghép `lbd`/`tbd`/`psm` và thắng ảo vào `pfe`; `cp` cộng khán giả; REST top ghép người đua; `BotAudience` 404
  đỉnh 1.000; `XengHistoryStore.ReadCrowdNamesAsync`. Số đề xuất (chưa đo live): ở đỉnh tối mỗi cửa Tài/Xỉu ~50 tr lúc khoá (như Tài/Xỉu Sicbo đo live
  ~51/~58 tr), mỗi cửa hình ~1 tr, BAR/777 ~300K — tổng ~107 tr/ván; lượt bay/giây/cửa 2,28 · 0,6 · 0,25 (×⅔ như Sicbo); ghế cược 90 % ván, 1–3 cửa/lượt
  (80/15/5 %), Tài/Xỉu 50 % · hình 40 % · cửa xa 10 %, không bao giờ cả Tài lẫn Xỉu. Mặt cười: bộ chung cc30 (`cc-common/cc30-lobby-999/.../smiley/N`, N 1–30)
  — đánh số khớp ảnh `smiley_N` Roulette/Sicbo (đã so ảnh số 2 và 12) ⇒ dùng bảng tâm trạng của Roulette. `jpn` không bao giờ ghi người cược 0 (đám đông).
  E2E cục bộ có chế độ `E2E_VIRTUAL=1` (40 tên bằng `create-crowd` của Worker, bật bàn ảo + chat + Vinh danh ảo).

### 4.13 Hũ — không làm (Q5)

"JACKPOT" của Xèng là một ô trên vòng trả ×10 mọi cửa đã cược (ảnh luật), **không** phải quỹ tích luỹ: client không có đồng hồ tiền hũ (không đọc `ja`,
`jaw`, `jp`), không lịch sử hũ; `Jackpot3985.show(wam)` chỉ cuộn tiền thắng của chính mình (JP:65-93). ⇒ Không cần `jackpot_pool`, `JackpotStore`, lệnh nổ,
`LedgerReferenceKind.JackpotPop`. Admin "nổ" JACKPOT bằng set kết quả (ô 18).

## 5. Vá client

1. **Không cần vá để kết nối** (`HOP-DONG-XENG.md` §1). Bước A0 chạy thử mới chắc.
2. Tuỳ chọn (người chơi thấy — Q8): chat ở mọi số dư như vá #7, #15, #19: thêm `LIMIT_CHAT_MONEY: -1` vào `CHAT_CONFIG` đã có ở `Config3985.defineConfig`
   (CFG:67-72; chặn ở `ChatPopup3985.ts:347`; **-1** chứ không 0 vì `injectConfig` thay giá trị falsy bằng của nền, `VA-CLIENT.md` vá #7).
3. Nếu có: commit trên nhánh `xeng/client` cắt từ `origin/main` của repo client, worktree `H:\client-xeng`; ghi `VA-CLIENT.md`, **số vá do lead cấp**; không
   build khi đang có CocosCreator khác chạy; không phát hành.

## 6. Kiểm chứng

Chạy lớp test của phần mình đổi, tuần tự, trên `C:\pg-test` cổng 55433 (chuỗi kết nối chỉ trong biến môi trường, `VAN-HANH.md` §5). Không chạy trọn bộ, không
CI VPS. Bẫy: xUnit v3 ghép `-class` với `-method` là AND (Total 0 = xanh giả) ⇒ đếm số bài đã chạy. Timeout `CREATE DATABASE` = máy quá tải, chạy lại. 12 bài
đỏ có sẵn trên main (11 bài hũ 40 tr / 50 tr, `CardDealLeversTests`) không thuộc làn này.

- **Luật thuần:** `tools/xeng-diff` so bảng C# với cảnh + cấu hình client (đếm mục, đòi ô 23 = JACKPOT, ô 11 = LUCKY); RTP từng cửa bằng **phân số** khớp
  §4.1b; 100.000 ván ngẫu nhiên: `Σ returned + HouseNet = Σ stake`, ô may mắn luôn hợp lệ; phân bố điểm và ô theo trọng số (chi-square có ngưỡng);
  `AutoLose` so với quét tay.
- **Dây:** khung vàng `nlr/tsu/tbr/cbr/pfe/mst/psu` (tên ô đúng hoa thường, đơn vị /100 đúng ô, `s` 24 ô, `j` luôn có, `mxa` đủ 10 cửa); `r`/`p`/`nt` pha 3
  không có trước pha 3; `cbr` đúng một `cId`; pha 4 luôn có `gwr`.
- **Tiền (PostgreSQL THẬT):** lô trùng `commandId` không thu hai lần (gửi lại cùng lô, gửi lại sau "không rõ"); lệnh tổng nhỏ hơn đang giữ không thu; quyết
  toán đúng từng xu (ván thường, x3, LUCKY ba BAR, JACKPOT + Tài, điểm 7); chết giữa quyết toán; hai người lái; huỷ-hoàn; đua lô cược ↔ khoá; nén N3 xanh;
  đối soát sạch sau 1.000 ván. Soát đối kháng **1 vòng** store + quyết toán; vòng 2 chỉ khi có lỗi cao về tiền.
- **Đầu–cuối:** client giả trong `XengGatewayTests` (vào bàn → cược → `cbr` → `tsu` 0–4 → `pfe` → `glt` giữa pha 2/3/4 → REST); client thật cục bộ
  `e2e/xeng-flow` (khuôn `roulette-flow`).

**Đột biến (≤ 12, chỉ mã tiền và chỗ "không lộ sớm"):** ① đổi một ô bố cục; ② Táo ×10 → ×11; ③ JACKPOT bỏ ×10 cho Tài/Xỉu; ④ điểm 7 trả Tài; ⑤ ô may mắn cho
trùng loại hoặc trúng JACKPOT; ⑥ quyết toán rút lại kết quả thay vì đọc kết quả đã lưu; ⑦ khoá lô bỏ `command_id` (gửi lại thu hai lần); ⑧ trigger cho đổi
kết quả sau khoá; ⑨ nhánh Xèng của `round_positions` sai dấu (N3 phải đỏ); ⑩ `r` lọt vào `tsu` pha 2; ⑪ auto thua lấy `HouseNet` nhỏ nhất; ⑫ đọc
`result_control` lỗi mà vẫn ép.

### 6.1 Chủ dự án tự thử như người chơi

**Cần trước:** lead đã gộp `game/xeng`, deploy, và mở công tắc 404 (trang admin → Game). Chưa có: trang "Chỉnh cầu → Xèng" (bước G), bàn ảo + bot chat
+ Vinh danh ảo (bước H), chat mọi số dư (vá client Q8). Một ván ~45 s: 3 s chuẩn bị · 25 s cược · 2 s khoá · 8 s đèn chạy · 7 s trả thưởng.

1. **Vào bàn:** đăng nhập, bấm biểu tượng Xèng ở sảnh. Thấy vòng 24 ô, 10 hộp cửa (Tài, Xỉu x2; Sao x5, Táo x10, Xoài x15, Dưa, Cam x20, Chuông x30,
   777 x40, BAR x100), đồng hồ đếm, mã ván `#…` dưới hộp, thanh lịch sử ở trên. Lần đầu có trang hướng dẫn: đóng nó.
2. **Cược:** chọn phỉnh, bấm vài hộp — được cược cả Tài lẫn Xỉu cùng ván. Phỉnh nằm trong hộp, số dư góc trái dưới **giảm đúng tổng vừa cược** sau chưa
   tới một giây. Trần mỗi hộp mỗi ván: 50 tr (hoa quả, BAR), 200 tr (Tài, Xỉu).
3. **Khoá rồi đèn:** hết giờ cược thì không bấm được nữa; đèn chạy quanh vòng và dừng ở ô kết quả, ô giữa hiện điểm 1–13 (8–13 Tài, 1–6 Xỉu, 7 cả hai
   thua). Ô LUCKY (≈ 3 % số ván): đèn chạy thêm 2–3 ô hình khác nhau, mỗi ô trả theo hình của nó. Ô JACKPOT (≈ 0,4 %): mọi hộp đã cược ×10.
4. **Trả thưởng:** hộp thắng hiện `+…`; số dư tăng đúng bằng tổng các số đó. Ô hình nhỏ (vd. "Táo") trả theo hệ số in ở hộp; ô "x3" trả ×3.
   Muốn thấy LUCKY/JACKPOT ngay thì chờ bước G (đặt kết quả từ trang admin).
5. **Mất mạng / tải lại:** bấm F5 lúc đang cược, lúc đèn chạy, lúc trả thưởng — vào lại đúng ván, phỉnh của mình còn nguyên, số dư đúng, không ván nào
   bị trả hai lần.
6. **Menu:** Lịch sử (ván của mình: điểm, ô, cược, trả), Vinh danh (top ngày), danh sách người chơi (nút cạnh ghế).
7. **Về sảnh:** số dư sảnh bằng số dư trong game; hồ sơ → Lịch sử chơi có dòng "Xèng" mã `XG…`.

Thấy gì sai: chụp màn hình, ghi giờ và mã ván `#…`, gửi lại — tra được ván đó trong DB.

## 7. Lộ trình (sau khi duyệt)

Mỗi bước: việc → verify (hiện vật) + đột biến. Xong mỗi bước ghi `NHAT-KY.md`, commit tiếng Anh, push `origin game/xeng`.

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| A | Chủ dự án duyệt §10 | dòng "DUYỆT" ghi vào §10 | — |
| A0 | Chạy thử bundle: client thật cục bộ (Chrome riêng) mở 404 với **server giả tối thiểu** (`nlr` có `s`/`j`/`mxa`/`gr`/`rob`, `tsu` 0→4, một ván thường, một LUCKY 3 ô, một JACKPOT, `pfe` tối thiểu); không mã tiền | ảnh chụp: vòng đúng 24 ảnh theo `s`; đèn dừng đúng ô gửi; LUCKY chạy đủ ba ô trong 17 s; hiệu ứng JACKPOT; thanh lịch sử thêm ô; không lỗi console; đếm `glt` = 0. Vỡ ⇒ báo trước khi làm tiếp | — |
| B | `Games.Xeng` + `Games.Xeng.Tests` + `tools/xeng-diff`; thuật ngữ vào `CLAUDE.md` | `dotnet test` (trong `backend/`) số bài > 0; RTP phân số đúng §4.1b; xeng-diff báo 24 ô / 19 loại / 10 cửa khớp | ①②③④⑤ |
| C | `V250`, `V251`, `XengRoundStore`, đối soát, nén, lịch sử chơi, công tắc + soát đối kháng 1 vòng | test PG thật mục §6; `COUNT(*)` bảng/quyền/dòng `account_kind` 65; `dotnet ef` thấy migration đúng dải và đứng sau `20261105180000` | ⑥⑦⑧⑨ |
| D | `Platform.Protocol/Xeng` | khung vàng; so tên ô với `HOP-DONG-XENG.md` §5–§6 từng ô | ⑩ |
| E | `Games/Xeng/*`, `Program.cs`, Dockerfile `COPY`, `tools/test_service_tags.py` | `XengGatewayTests` đi hết luồng; `git diff --stat` Cc30/Sicbo/Baccarat/Roulette rỗng; ba bộ Gateway kia + `Cc30RoutingTests` xanh; `test_service_tags` xanh | — |
| F | `e2e/xeng-flow` với client thật, cục bộ | cược đủ 10 cửa, Tài + Xỉu cùng ván, ván thường / LUCKY / JACKPOT (ép bằng bước G hoặc hạt RNG thử), `pfe` khớp sổ, ví cc30 + `310`, nối lại giữa pha 1/3/4, 3 popup (lịch sử, top, người chơi); **hướng dẫn thử cho chủ dự án** | — |
| G | `V252`, `XengResultAdmin`, cần gạt lúc khoá, endpoint, trang admin | PG: đặt điểm 9 + BAR x100 ⇒ ra đúng, sổ cân; LUCKY Cam + Táo ⇒ đúng; 100 % ⇒ lớp `HouseNet` max; đọc lỗi ⇒ RNG; `AdminDefinerTests` (kết quả chỉ khi đã khoá) | ⑪⑫ |
| H | Bàn ảo + chat + top ảo (nếu duyệt) | Gateway test: `"a"` trong `lbd`/`prd`, **0 dòng DB** cho khách; `CrowdComposeTests` dòng 404; tên không hiện hai nơi | — |
| I | `NHAT-KY.md`, `README.md`, memory `lane-xeng`; commit + push `origin game/xeng`; báo chủ dự án để lead gộp | `git log`, `git ls-remote origin game/xeng` | — |

Không gộp main, không deploy, không mở công tắc, không phát hành client.

## 8. Rủi ro

- **Bundle chưa chạy lần nào** với server: làm A0 trước mọi mã tiền.
- **Không có `idx`/`remains`:** đổi danh tính lệnh sang `commandId` chạm mọi chỗ của khuôn writer/store; ca "phỉnh bay về rồi bay ra" (§4.5) chấp nhận và ghim
  bằng test.
- **Xác suất không có nguồn:** RTP và "cảm giác" (x3 ~64 %, JACKPOT 1/250) là đề xuất; chủ dự án chơi thử rồi chỉnh.
- **Pha 3, pha 4 dài theo kết quả:** client tự tính tốc độ đèn theo thời gian còn lại; A0 kiểm bằng mắt cả ba loại ván.
- **Năm hàm nén** cùng được các làn đợt 6 thay ⇒ lead dựng lại chuỗi lúc gộp.
- **Bàn ảo dời tên** các game gid > 404 một lần.
- **Tài nguyên test dùng chung:** timeout `CREATE DATABASE` thì chạy lại, đừng coi là đỏ.

## 9. Đụng tệp dùng chung (chỉ thêm dòng)

`CLAUDE.md` (thuật ngữ), `backend/Dockerfile`, `Platform.slnx`, `Platform.Infrastructure.csproj`, `Platform.GameHost` `Program.cs`, csproj test,
`LedgerPrimitives.cs`, `LedgerCompactor.cs`, `LedgerReconciler.cs` + `.Compaction.cs`, `ReconciliationReport.cs`, `GameSwitches.cs`, `HistoryRounds.cs`,
`GameHistory.cs`, `BackofficeServiceCollectionExtensions.cs`, `AdminGameEndpoints.cs`; test: `DependencyRulesTests` (`GameRuleProjects`), `GameRulesPurityTests`,
`LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `CardTableSchemaTests` (thêm 65), `RoundReconciliationTests` (thêm `xeng_round`),
`LedgerCompactionTests`, `CompactionWorld`, `AdminDefinerTests`; `Platform.Admin/web/src` (`Games.tsx`, `App.tsx`, `AutoLose.tsx`, `api.ts`);
`deploy/compose.yml` (chỉ bước H); `docs/README.md`, `docs/NHAT-KY.md`, `docs/VA-CLIENT.md` (nếu vá). Caddy: `/socket.io/`, `/cc30/` đã có. Không đụng
`Games/Cc30`, Sicbo, Baccarat, Roulette.

## 10. Câu hỏi chờ chủ dự án

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | **Xác suất / RTP** (bảng trả cố định theo ảnh luật; xác suất client không có) | Bảng §4.1b: mọi cửa hoa quả ~96 %, Tài/Xỉu 96,3 %; JACKPOT 0,4 % (≈ 1/250 ván), LUCKY 3 % (≈ 1/33), LUCKY 2 hay 3 lần mỗi bên 50 %; ô "x3" ra ~64 % số ván. Muốn đích khác (95 / 97 %) hay JACKPOT hiếm/dày hơn thì nói số, tôi tính lại |
| Q2 | Điểm Tài/Xỉu | Đều 1–13 như ảnh luật (7 ⇒ cả hai thua) |
| Q3 | LUCKY "không trùng lặp" nghĩa là gì | **Không trùng biểu tượng** (không hai lần Táo; Táo và Táo x3 là hai hình khác). Cách kia: chỉ không trùng ô (có thể sáng hai ô Táo). RTP gần như nhau |
| Q4 | Trần cược, tối thiểu, phỉnh | Theo ảnh luật: mỗi người mỗi cửa mỗi ván 50M (8 cửa hoa quả + BAR), 200M (Tài, Xỉu); tối thiểu 1.000; phỉnh mặc định client 1K…50M (11 mức, có 2M) |
| Q5 | Hũ | **Không làm quỹ hũ**: JACKPOT là ô ×10 trong bảng trả (nhà cái trả trong giao dịch quyết toán); client không có đồng hồ hũ. Admin ép JACKPOT bằng set kết quả |
| Q6 | Thời lượng pha | 3 / 25 / 2 / 8 (+3 mỗi ô LUCKY) / 7 (JACKPOT 14) s; chu kỳ 45–54 s |
| Q7 | Bàn ảo + bot chat + Vinh danh ảo (ghế ảo khuôn Baccarat) | Có, sau khi admin xong; số §4.12 là đề xuất của agent, chủ xem thử rồi chỉnh |
| Q8 | Vá client chat mọi số dư (như Sicbo, Kim Tài, Roulette) | Có; nhánh `xeng/client`, số vá lead cấp, lead phát hành |
| Q9 | Can thiệp admin | Set kết quả (điểm + ô / JACKPOT / LUCKY kèm hình) + auto thua + trang "Chỉnh cầu → Xèng" ở bước G |

### Chủ dự án đã chốt (2026-11-05)
- **"Duyệt theo đề xuất"** — Q1–Q9 đúng cột "Đề xuất" ở bảng trên: bảng trọng số §4.1b (mọi cửa hoa quả ~96 %, Tài/Xỉu 96,3 %, JACKPOT 0,4 %, LUCKY
  3 %, 2 hay 3 lần mỗi bên 50 %) · điểm đều 1–13 · LUCKY không trùng **biểu tượng** · trần 50M / 200M, tối thiểu 1.000, phỉnh mặc định client · **không
  làm quỹ hũ** · thời lượng 3 / 25 / 2 / 8 (+3 mỗi ô LUCKY) / 7 (JACKPOT 14) s · bàn ảo + bot chat + Vinh danh ảo sau admin · vá client chat mọi số dư ·
  set kết quả + auto thua + trang admin ở bước G.

### Chủ dự án đã chốt (2026-11-06, khi làn xong A0–H)
- **Gộp + deploy: để lead làm cùng cả đợt 6** (không phải làn này). **Sau khi deploy**: **mở công tắc 404** và **phát hành vá client chat mọi số dư**
  (nhánh client `xeng/client` = `064f9f2f`, đã dựng sạch ở `H:\client-xeng`; lead cấp số vá) — thứ tự: server có V250–V252 lên và `/health/version` đúng
  commit ⇒ phát hành client ⇒ mở 404 (`game-switch 404 open`).
