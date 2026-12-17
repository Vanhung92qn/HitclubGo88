# Thiết kế — Roulette (họ game) · bản "3D" (gid 427), đi hết đường tiền

> 🗄️ **[LƯU-TRỮ — Roulette 3D 427 bỏ ở gói 2E, 2026-12-17; host, kho ván, đối soát và trang admin của nó không còn.]** Giữ vì
> tầng họ còn phục vụ Roulette C5 (435, `../THIET-KE-ROULETTE-C5.md`) dẫn về đây: bảng cửa (§6, khoá bằng `tools/roulette-diff`),
> bánh xe châu Âu và trả 36/37 (§10.Q1) — `Games.Roulette` (`Gate`, `Wheel`, `Paytable`).

Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-01** (§10); thiết kế server của họ Roulette, bản đầu 3D. Hợp đồng dây: `HOP-DONG-ROULETTE.md`.

## Mục lục
0. Tóm tắt · 1. Phạm vi · 2. Họ game và bản · 3. Kiến trúc · 4. Thiết kế chi tiết · 5. Vá client · 6. Kiểm chứng ·
7. Lộ trình (các bước, tiêu chí verify) · 8. Rủi ro · 9. Đụng tệp dùng chung · 10. Câu hỏi chờ chủ dự án

---

## 0. Tóm tắt

Roulette 3D là **game nhà cái loại 1** (`THIET-KE-BOT-CHUNG.md` §3): một bàn chung, 7 ghế, mỗi cược đứng một mình, nhà cái trả theo tỷ lệ cố định. Client cùng khung
cc-common với Sicbo và Baccarat Kim Tài, nên cắm được bằng một `ICc30Game` mới. **`Games/Cc30/` không phải sửa dòng nào**: `Cc30Session` đưa mọi sự kiện cho ghế của game
(`Cc30Session.cs:250-253`), kể cả `cancel-bet`. Nhưng trong khung đó Roulette khác Baccarat nhiều chỗ (`HOP-DONG-ROULETTE.md` §10).

Năm quyết định:

1. **Một số 0, 37 ô, 157 cửa, 10 nhóm**; trả = cược × (N + 1) với N chuẩn châu Âu. Mọi cửa hoàn đúng 36/37 = 97,297 %.
2. **Kết quả rút lúc KHOÁ** bằng RNG mật mã (client không có MD5). Set kết quả và auto thua áp ngay lúc đó, không ghi đè gì, không lệch gì.
3. **Bốn pha** 0 → 1 → 2 → 4, kết quả chỉ lên dây trong `pfe` đầu pha 4, sau `COMMIT` quyết toán.
4. **Huỷ cược là đường tiền mới**: một giao dịch sổ cái `VoidRefund` trả từ ký quỹ về ví chính, cùng khoá `FOR SHARE` với lô cược nên đua với lúc khoá ván phải có một bên thắng.
5. **Thứ tự**: lõi tiền và game → admin chỉnh cầu + auto thua → bàn ảo + chat → hũ. Mỗi nhóm sau chỉ làm nếu §10 duyệt.

## 1. Phạm vi

**Trong:** bàn 427 chơi đầu–cuối với client thật: vào bàn, cược đủ 157 cửa, huỷ cược, quyết toán, ví cc30 và `310` sảnh, nối lại (`glt`/`mst`), 7 ghế, chat, lịch sử cược, thống kê 3 khối + cầu,
số nóng/lạnh, top thắng ngày, danh sách người chơi; công tắc (đóng sẵn); đối soát; huỷ-hoàn khi server chết; nén P7b + "lịch sử chơi" sảnh; set kết quả + auto thua + trang admin.

**Trong, nếu duyệt (§10):** bàn ảo + bot chat + vinh danh ảo; hũ Mô hình A.

**Ngoài:** bản C5 (gid 435), đo bản live, gộp main, deploy, mở công tắc, phát hành client (lead làm).

## 2. Họ game và bản (CLAUDE.md §2)

Game mới một bản ⇒ mã tạm ở tầng họ: luật `Games.Roulette`, host `Platform.GameHost/Games/Roulette/`, bảng `game.roulette_*` có `game_id`. Tầng họ không ghi cứng gid (bộ lưu nhận gid làm tham số).
C5 tới thì tách `Games/Roulette/Mitek3D/` trong cùng đợt.

## 3. Kiến trúc

```
                     PostgreSQL — sự thật duy nhất
  game.lease(427) · game.game_switch(427) · game.roulette_round · _bet · _cancel · _round_gate · _round_player · ledger.*
     ▲ chuyển pha có điều kiện     ▲ lô cược (1 giao dịch / lô)   ▲ huỷ cược (1 giao dịch / lần)   ▲ đọc 4 lần/s
  ┌──┴────── gamehost giữ quyền lái 427 ──┴─────────────────┴──────────────┐   ┌─── gamehost khác ───┐
  │ RouletteDriver: mở · khoá (rút số + cần gạt) · quyết toán · huỷ         │   │ RouletteBetWriter   │
  │ RouletteBetWriter (cược + huỷ, một hàng) · RouletteNarrator (tsu/tbr/psu/pfe) │   │ RouletteNarrator    │
  │ Cc30Gateway (không đổi) ──► Sicbo 3979 │ Baccarat 3971 │ Roulette 3959  │   └─────────────────────┘
  └─────────────────────────────────────────────────────────────────────────┘
     sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 (sảnh) + wallet-updated (cc30)
```

### 3.1 Cắm (như `BaccaratHosting.cs`)

- `RouletteHosting.AddRoulette` đăng ký store, driver, writer, narrator, room, `RouletteGame : ICc30Game` (dịch vụ `"3959"`), `ICc30History` (`ktrng_3959`).
- `RouletteRest.MapRouletteRest`: `history/getStatisticHistoryFull` (không token), `action/3959/getTopWinnersInfo`, `action/3959/getTablePlayers`, và `jackpothistory/rng` nếu có hũ.
- `Program.cs` thêm 3 dòng. Kiểm khởi động có sẵn bắt trùng `ServiceId` / `gameId`.
- Chứng minh không đổi Sicbo, Baccarat: `git diff --stat origin/main -- …/Games/Cc30 …/Games/Sicbo …/Games/Baccarat backend/src/Games.Sicbo backend/src/Games.Baccarat` **rỗng**, và bộ `SicboGatewayTests`, `BaccaratGatewayTests` xanh không sửa.

### 3.2 Mã

- `Games.Roulette` (thuần): `Wheel`, `Gate` + `GateGroup`, `Paytable`, `RoundRules.Settle`, `BetAdmission`, `RoundDraw`, `RoundSchedule`, `Levers` (`AutoLose`), `RoundStatistics` (nóng/lạnh, 3 khối).
- `Platform.Protocol/Roulette/`: `RouletteFrames`, `RouletteRestBodies`, `RouletteWire`.
- `Platform.Infrastructure/Games/Roulette/`: `RouletteRoundStore` (+ `CancelBetsAsync`), `RouletteHistoryStore`, `RouletteRecords`.
- `Platform.Infrastructure/Reconciliation/LedgerReconciler.Roulette.cs`.
- `Platform.GameHost/Games/Roulette/`: `RouletteDriver`, `RouletteBetWriter`, `RouletteNarrator`, `RouletteNarration`, `RouletteRoom`, `RouletteSession`, `RouletteRest`, `RouletteHosting`, `RouletteOptions`, `RouletteMetrics`.

Vì khuôn Baccarat đã qua nhiều vòng vá trên production, chép khuôn, không phát minh lại; chỗ khác ghi rõ dưới đây.

## 4. Thiết kế chi tiết

### 4.1 Luật, tham số (đề xuất — §10)

| Nhóm `gr` | Cửa | N (lãi) | Trả gồm vốn | Trần mỗi người mỗi cửa mỗi ván | Trả tối đa một cược |
|---|---|---|---|---|---|
| 1 | số đơn | 35 | ×36 | 50 tr | 1,8 tỷ |
| 2 | đôi | 17 | ×18 | 100 tr | 1,8 tỷ |
| 3 | hàng, Trio | 11 | ×12 | 150 tr | 1,8 tỷ |
| 4 | góc, Basket | 8 | ×9 | 200 tr | 1,8 tỷ |
| 5 | 2 hàng | 5 | ×6 | 300 tr | 1,8 tỷ |
| 6 | cột | 2 | ×3 | 500 tr | 1,5 tỷ |
| 7 | tá | 2 | ×3 | 500 tr | 1,5 tỷ |
| 8, 9, 10 | đỏ/đen, chẵn/lẻ, nửa bàn | 1 | ×2 | 1 tỷ | 2 tỷ |

- `gg` = `"1:35:50,2:17:100,3:11:150,4:8:200,5:5:300,6:2:500,7:2:500,8:1:1000,9:1:1000,10:1:1000"`.
- Số trần lấy bậc của Sicbo (cửa chẵn 1 tỷ) và san để cửa nào cũng trả tối đa cỡ 1,8–2 tỷ.
- Tối thiểu 1.000 xu; mọi số tiền **bội 1.000** (dây chia 1.000). Phỉnh: 1K, 5K, 10K, 50K, 100K, 500K, 1M, 5M, 10M, 50M ⇒ `rob` = `"1,5,10,50,100,500,1000,5000,10000,50000"`. Đủ ảnh trong `chipsSelect.plist` và `ChipTable`.
- Không phế, không en prison / la partage: số 0 thua mọi cửa ngoài. Hoàn trả mọi cửa = 36/37.
- Cho cược đồng thời các cửa đối nhau (đỏ + đen): client không cấm.

Toàn bộ là số nguyên, không có phép chia ⇒ không có phần dư (quy tắc 8).

### 4.2 Lịch một ván (đồng hồ DB)

```
opens_at=T ─ pha 0 Start 5 s ─▶ T+5 ─ pha 1 Betting 35 s ─▶ T+40 khoá (rút số + cần gạt)
  ─ pha 2 End_Betting 3 s ─▶ T+43 quyết toán + pfe + pha 4 Finish 29 s ─▶ T+72 ván sau
```
- Pha 4 ≥ 28 s để hoạt cảnh trọn (`HOP-DONG-ROULETTE.md` §6), cộng 1 s dư. Client tự dừng cược trước 5 s ⇒ dùng được 30 s. Chu kỳ 72 s, bằng Sicbo khi có thưởng.
- Server nhận cược và huỷ tới `closes_at` (= `nt` pha 1).
- `ends_at` chỉ được đổi lúc khoá (1→2): ván có Thần Tài cần 33–37 s (§4.15). Bản chưa hũ: cố định.
- Mọi mốc lưu trong dòng ván lúc mở; pha là hàm của đồng hồ DB; hai lần ghi chuyển pha (khoá, quyết toán).

### 4.3 Lược đồ (`V190_roulette.sql`, nén `V191`, admin `V192`, hũ `V193`; EF `20261101040000` trở đi, dưới `20261101050000`)

Khác `V150_baccarat.sql`:

| Bảng | Cột và ràng buộc khác Baccarat |
|---|---|
| `game.roulette_round` | bỏ bài, `result_key`, `key_index`, `md5`, `reveals_at`. Thêm `result smallint` (0..36, NULL khi chưa khoá), `steered boolean`. CHECK: `result` có ⇔ `status IN (2, 3)`. Trigger: `result`, `steered`, `ends_at` chỉ ghi ở 1→2, sau đó bất biến. Lịch `opens < betting < closes < settles < ends`. Một ván sống mỗi game (chỉ mục từng phần) |
| `game.roulette_round_player` | thêm `cancelled bigint NOT NULL DEFAULT 0`. `stake` **≥ 0** và **được giảm** nhưng chỉ khi ván mở và chỉ cùng lúc `cancelled` tăng đúng phần đó (trigger) |
| `game.roulette_round_gate` | `gate` trong tập 157 (CHECK liệt kê), `stake ≥ 0`, được giảm khi ván mở |
| `game.roulette_bet` | khuôn `baccarat_bet`, `amount % 1000 = 0`, `gate` 157 id, thêm `cancelled_by bigint NULL` FK. Chỉ đổi NULL → có, khi ván mở (trigger) |
| `game.roulette_cancel` (mới) | `id`, `request_id uuid UNIQUE`, `round_id`, `player_id`, `login_id`, `command_id text`, `amount > 0`, `cancelled_at`. `UNIQUE (round_id, player_id, command_id)`. Chỉ chèn khi ván mở |
| `game.roulette_result_override` | `number` 0..36, `status`, `created_by`, `applied_round_id`… (khuôn V150). Một dòng chờ mỗi game |
| `ledger.account_kind` | `(60, 'roulette_round_escrow', false, false)` |
| `game.lease`, `game.game_switch` | dòng 427; switch chèn **ĐÓNG** |

`AccountKind.RouletteRoundEscrow = 60`, `LedgerReferenceKind.RouletteRound = 17`. Quyền `platform_app` theo cột, không `DELETE`.

### 4.4 Đường tiền (CLAUDE.md §3)

| Bước | `TransactionKind` | Bút toán | Khoá chống trùng |
|---|---|---|---|
| Lô cược | `Bet` | −stake mỗi `player_main`, +Σ vào `roulette_round_escrow(round)` | `rl:bet:{round}:{batch}` |
| 🔴 Huỷ cược | `VoidRefund` | escrow −x; `player_main` +x | `rl:cancel:{request_id}` |
| Quyết toán | `Settle` | escrow −Σstake; `player_main` +returned; `house_capital` ±(Σstake − Σreturned) | `rl:settle:{round}` |
| Huỷ-hoàn ván | `VoidRefund` | escrow −Σstake; `player_main` +stake | `rl:void:{round}` |

- Tham chiếu mọi giao dịch: `(RouletteRound, round.id)`. Không cần `TransactionKind` mới: `ledger.compact_rounds` chỉ nhận 20, 21, 22 (`V151_baccarat_compaction.sql`) và 22 đúng nghĩa "trả cược".
- `returned` mỗi vị thế = Σ cửa thắng `stake × (N + 1)`, tính lại bằng `RoundRules` từ **`result` đã lưu** + cược còn sống (`cancelled_by IS NULL`).
- Quyết toán: câu đầu `UPDATE … SET status = 3 WHERE id = $1 AND status = 2` (quy tắc 18); escrow đọc dưới khoá phải = Σ cược sống, lệch ⇒ ném lỗi; khoá `account_id` tăng dần; tiền về ví đầu pha 4.
- Lỗi ba loại, "không rõ" gửi lại cùng khoá, outbox cùng giao dịch, sau `COMMIT` không làm gì có thể ném: dùng nguyên `PostgresLedger.PostWithinLockedAsync` như `BaccaratRoundStore`.

### 4.5 Đặt cược

Nguyên khuôn Baccarat `PostBetBatchAsync` (`BaccaratRoundStore.cs:661-719`): `betAmount` là TỔNG, thu phần chênh, khoá (người, gn, idx), `remains`, bản sao gửi lại, `cbr`/`ep` sau `COMMIT`. Khác:
- Tổng "đang giữ" (`held`) chỉ đếm **cược sống**. Đọc trong giao dịch, sau khi khoá ví, nên không cũ so với một lần huỷ.
- Lệnh gửi lại cùng `idx` sau khi đã huỷ: `IsMetBy(held)` sai ⇒ bị từ chối, **không thu tiền lần nữa** (test riêng).
- Client tính `betAmount` lại từ 0 sau khi huỷ (GS:245), khớp với `held` về 0.

### 4.6 🔴 Huỷ cược — đua với lúc khoá ván

**`RouletteRoundStore.CancelBetsAsync(CancelRequest{RequestId, RoundId, PlayerId, LoginId, CommandId})`**, MỘT giao dịch qua `PostWithinLockedAsync` (khoá ví chính + escrow, tăng dần):
1. Đã có `roulette_cancel` theo `request_id` hoặc `(round, player, command_id)` ⇒ trả đúng câu trả lời cũ, không chuyển tiền (lệnh gửi lại khi kết quả không rõ, hoặc client gửi lại cùng commandId).
2. `SELECT … FROM roulette_round WHERE id = $1 FOR SHARE` — cùng khoá lô cược. Phải `status = 1` và `clock_timestamp() < closes_at`, không ⇒ `Refused(BettingClosed)`, chưa ghi gì.
3. Đọc cược sống của người chơi; không có ⇒ `Refused(NothingToCancel)`, chưa ghi gì.
4. `INSERT roulette_cancel`; `UPDATE roulette_bet SET cancelled_by` các dòng sống; giảm `round_gate`; `round_player.stake −= x, cancelled += x`; Σ dòng vừa huỷ phải = `stake` cũ, lệch ⇒ ném lỗi (phanh hỏng thì đóng).
5. Trả bút toán `escrow −x`, `player_main +x`.

**Vì sao đua không mất tiền:**
- **Huỷ ↔ khoá:** khoá dùng `FOR UPDATE` trên dòng ván, chờ mọi `FOR SHARE`, và không `FOR SHARE` nào theo sau được nữa (như lô cược). Huỷ `COMMIT` trước ⇒ khoá thấy cược đã huỷ. Khoá trước ⇒ huỷ đọc `status = 2`, từ chối. Trigger "chỉ ghi khi ván mở" là chốt thứ hai ở DB.
- **Huỷ ↔ huỷ** (hai socket): khoá ví xếp hàng; người sau thấy 0 cược sống ⇒ từ chối, không trả hai lần.
- **Huỷ ↔ lô cược:** cùng khoá ví. Lô sau đọc `held` mới.
- **Huỷ ↔ auto thua:** khoá đọc vị thế sau `FOR UPDATE`, chỉ tính cược sống.
- **Không rõ:** timeout có thể đã commit ⇒ writer gửi lại cùng `request_id` (quy tắc 10); bước 1 đọc lại.

Trả lời ra dây **sau** `COMMIT`: `cbs` hoặc `ep 0049`. Không có câu trả lời chắc chắn ⇒ không trả gì; client hết 3 s, vào Panic_Mode, `glt` đọc DB (quy tắc 19).

Huỷ đi qua **hàng của `RouletteBetWriter`** để đúng thứ tự với lô cược cùng socket, mỗi lần huỷ một giao dịch riêng (không gộp vào lô). Không giới hạn số lần huỷ một ván [ĐỀ XUẤT]; `tbd` về sau có cửa 0.

Tài khoản bị đóng / login hết hạn: như lô cược (`SessionEnded` ⇒ `0049`).

### 4.7 Người lái, khôi phục, xả

`RouletteDriver` chép `BaccaratDriver` (lease 10 s / gia hạn 2 s / tự rào 6 s), `game_id` truyền vào. Bước ghi DB: **mở** (lịch, chưa có số), **khoá** (1→2 lúc `closes_at`: rút số + cần gạt trong giao dịch khoá), **quyết toán** (2→3), **huỷ** (1→5→4). Sống lại trước giờ khoá ⇒ chạy tiếp; lỡ giờ khoá ⇒ huỷ-hoàn; ván đã khoá luôn được quyết toán. `SIGTERM`: kết thúc hoặc huỷ-hoàn ván dở.

### 4.8 Người kể

Khuôn `BaccaratNarrator`, đọc ván 4 lần/s: `tsu` mỗi lần đổi pha (pha 0 mang `hc`, `rh`, `gg`); `tbr` ~0,4 s khi tổng đổi; `psu` khi ghế đổi; `pfe` riêng đầu pha 4 **sau COMMIT quyết toán**.
- `result` không rời DB trước pha 4: bộ dựng khung chỉ nhận bản ghi đã quyết toán (test "không lộ sớm").
- Ván huỷ-hoàn giữ ở pha 2 tới ván sau, như Baccarat. Hàng người ở pha 4 luôn có `dr` và `cs`; bộ dựng từ chối ngược lại.
- Bộ dựng khung nhận **xu**, tự chia theo đơn vị từng ô (`HOP-DONG-ROULETTE.md` §5); ném lỗi nếu số tiền không bội 1.000.

### 4.9 REST

`history/getUserHistory` qua `ICc30History` (`RouletteHistoryStore`): ván đã quyết toán có cược sống. Ván huỷ sạch cược không hiện. `gain` cửa = trả − cược, ván = ròng.
`getLastResult`: `ICc30History` bắt buộc có, client không gọi ⇒ trả danh sách rỗng.
`getStatisticHistoryFull`: không token, chỉ kết quả ván (không dữ liệu người); `getTablePlayers` dạng Sicbo; `getTopWinnersInfo` như Baccarat.

### 4.10 Thống kê

`RoundStatistics` thuần, nhận dãy số mới trước:
- Ba khối 50/100/150 ván gần nhất đã quyết toán; ít ván hơn thì tính trên số có.
- `per` = tỷ lệ % làm tròn nửa lên, số nguyên. Cầu đọc thẳng từ `result`.
- `hot` / `cold`: 5 số về nhiều / ít nhất; hoà thì số về gần hơn đứng trước / số về lâu hơn đứng trước; cuối cùng số nhỏ trước. Test ghim [lựa chọn của server].
- `dozens`: 5 phần tử, `[0]` = `{per:0}`, `[1]` = `{per:0}`, `[2..4]` = ba tá (`HOP-DONG-ROULETTE.md` §7.2). `numberDetails` đủ 37 theo thứ tự số.
- `hc` trên bàn lấy theo khối 50 [ĐỀ XUẤT]; đọc 150 số mới nhất một lần lúc ván mở, giữ trong bộ nhớ narrator.

### 4.11 Đối soát

`LedgerReconciler.Roulette.cs` (khuôn `.Baccarat.cs`), thêm phép riêng cho huỷ:
1. Escrow ván đã đóng = 0; ván sống: escrow = Σ cược sống = Σ `stake`.
2. Mỗi người: `stake` = Σ cược sống; `cancelled` = Σ `roulette_cancel.amount` = Σ cược có `cancelled_by`.
3. Sổ cái mỗi người trong ván: nợ = Σ mọi cược (sống + huỷ); có = `cancelled` + `returned` (quyết toán) / + `stake` (ván huỷ).
4. Tổng cửa = Σ cược sống theo cửa.
5. Ván quyết toán có `result` và `returned` = `RoundRules.Settle` chạy lại. Lịch ván không đứng yên.

`LedgerReconciler.cs` và `ClosedSwitchSql` thêm dòng; kiểm mồ côi của nén học bảng mới.

### 4.12 Công tắc, P7b, lịch sử chơi

- `game-switch 427 open|close` có sẵn; migration chèn ĐÓNG; `game-status`, `GameStatusCoverageTests`, `GameSwitchTests` thêm dòng.
- Nén `V191`: thay 5 hàm (`report.round_positions`, `ledger.compactable_rounds`, `ledger.overdue_rounds`, `ledger.compact_rounds`, `ledger.sweep_orphan_escrows`) dựng từ `V151` (hoặc bản mới hơn trên main lúc gộp; lead hoà giải với các làn V160–V189).
- 🔴 Đẳng thức N3 của nén: `nợ ví = staked`, `có ví = staked + won − lost`. Cộng cả tiền đã huỷ: nhánh Roulette của `report.round_positions` trả `staked = stake + cancelled`, `refunded = cancelled`; `won`/`lost` tính trên phần sống. Thứ tự xoá con: `roulette_bet` → `roulette_cancel` → `round_gate` → `round_player`. Cần soát báo cáo nào đọc `refunded`, `staked` để doanh số không thổi phồng bởi huỷ cược (bước C).
- `HistoryRounds.cs`: nguồn `roulette_round`, tên `427 => "Roulette"`, chỉ các ván còn cược sống.

### 4.13 Can thiệp admin (sandbox — `TINH-NANG-CHO-PHEP.md`, `THIET-KE-ADMIN-CAN-THIEP.md`)

Client không MD5 ⇒ `steered` chỉ để trang admin hiện dấu "đã lái".
- **Không gian kết quả: 37 số.** `RoundOutcome.HouseNet` quét bằng chính `RoundRules.Settle`.
- **Set kết quả:** admin chọn một số 0..36 cho ván kế tiếp; áp lúc khoá, một lần (`roulette_result_override`, `FOR UPDATE SKIP LOCKED`).
- **Auto thua (% 0–100):** `Strikes(%, roll)` trúng ⇒ số có `HouseNet` lớn nhất trên cược đã khoá, hoà nhau ⇒ RNG đều trong các số đó. Chỉ nhìn tiền thật. Đọc `result_control` lỗi ⇒ giữ RNG (quy tắc 16).
- Ưu tiên: set > auto > RNG. Đăng ký mở ⇒ về RNG (lab-gate). Mọi bật/tắt ghi `audit.event`.
- **Trang "Chỉnh cầu → Roulette":** đọc `game.roulette_admin_table` (V192, chủ `admin_board_reader`); ghi bằng quyền cột `INSERT`/`UPDATE (status)` của `backoffice_app` trên `game.roulette_result_override` (V190), như Baccarat (V150). Bản nháp định ghi qua hàm `game.admin_set_roulette_result`: không cần, vì lệnh chỉ áp lúc khoá, không có gì phải kiểm với ván đang chạy (Rồng Hổ cần hàm vì gắn lệnh vào phiên đang chạy).
  - Pha + đếm ngược, bánh xe tô số, bàn cược 157 cửa tô tiền thật, bảng người cược thật.
  - Cột phải: chọn số (lưới 37 ô tô lời/lỗ nhà cái trên tiền thật), nút "Nhà lời nhất", ghi chú, Đặt / Huỷ, auto thua ngay trong trang.
  - Dưới: chuỗi kết quả + số nóng/lạnh như client. Số chỉ hiện khi ván đã khoá (test `AdminDefinerTests`).

### 4.14 Bàn ảo + bot chat + Vinh danh ảo (nếu duyệt — khuôn Baccarat §4.12)

Chỉ hiển thị: không cược, không dòng DB, không bút toán; tiền khách chỉ trong bộ nhớ host. Tên đám đông kind 3 qua `CrowdNames(427, …)`; `Crowd__Uses__427__*` trong compose (Seats 13 / 5,5 phút, Guests 90 / 5 phút, Racers 20); `BotAudience` đỉnh 1.000.

Khác Baccarat: 157 cửa. Đề xuất [số của agent, chưa đo]:
- Khách ghế: 92 % ván; ~3 mục, gồm **cửa ngoài** 60 % (đỏ/đen, chẵn/lẻ, nửa bàn, cột, tá) và **cửa trong** 40 % (số đơn nhiều nhất).
- Đám đông "a": đỉnh ~100 tr một ván: cửa chẵn 55 tr, cột + tá 15 tr, số đơn 15 tr rải 8–15 số mỗi ván (thiên số nóng), đôi/hàng/góc/2 hàng 15 tr rải ngẫu nhiên.
- Khách **không huỷ cược** (không đổi `tbd` lùi).
- Chat: từ vựng từ `CHAT_SUGGEST` (CFG:89: đỏ, đen, số Hot, Cold, 0, "Jackpot về!"), gọi cửa, phản ứng theo lãi/lỗ, `BotChatter` khuôn Baccarat.
- `pfe` tính thắng ảo bằng `RoundRules.Settle` trên số thật của ván; đám đông là người cược id 0. Top ảo khuôn `BaccaratVirtualTop`.
- Compose: 427 chèn thứ tự gid ⇒ dời tên của 507 (một lần, như 420 đã dời).

### 4.15 Hũ Thần Tài (nếu duyệt — Mô hình A, `THIET-KE-HU.md`)

"Game hũ mới: theo Mô hình A" là quy định có sẵn của chủ dự án; câu hỏi ở đây là có làm ở game này không (Kim Tài chốt không). Khi làm:
- **Hũ ảo**, tách sổ cái; mầm 50 tr, góp 50 phần vạn tổng cược ván gồm bàn ảo, không trần (số của Tứ Linh, §10).
- **Chỉ nổ khi admin set** (`jackpot-pop 427 --gate <id cửa số đơn = số + 1>`, hoặc nút ở trang admin): lúc khoá, số ép = số nổ, `nw` chứa nó, chia cho khách ảo trên cửa đó; `jp` > 0, `jaw`, `rh`/`isWinJp`, lịch sử hũ. Số không có khách ngồi nào cược: chia cho vài khách của ván, rút theo id ván (`RouletteVirtualPlan.ShownToTheClose`); người chơi chỉ thấy tên ở lịch sử hũ.
- **Thần Tài trang trí** để khớp ảnh luật "mỗi ván có tỷ lệ xuất hiện": X % ván thường (đề xuất 10 %) gửi `nw` 1–3 số **khác kết quả** ⇒ Thần Tài rải vàng, bi về chỗ khác, hũ không nổ. Rút lúc khoá, sau khi có kết quả, RNG mật mã.
- **Cổng theo cửa** như Rồng Hổ V104: chỉ cược thật đúng số nổ mới chặn (lúc hỏi: từ chối; lúc khoá: huỷ lệnh). ⇒ `jpw` luôn 0 cho người thật ở bản này.
- `ends_at` ván có `nw`: 33 s (29 + 4); ghi lúc khoá cùng `lucky_numbers`. Trang admin có nút nổ. Hũ chỉ chạy khi `Jackpot__Games__427__Enabled` bật và đăng ký đóng (`JackpotSwitch`).

## 5. Vá client

1. **Không cần vá để kết nối** (`HOP-DONG-ROULETTE.md` §1). Bước A0 chạy thử mới chắc.
2. Tuỳ chọn (người chơi thấy — §10.Q7): chat ở mọi số dư như vá #7, #15. Roulette có hai chỗ chặn: `CHAT_CONFIG.LIMIT_CHAT_MONEY` (`ChatPopup3959.ts:702`) và `getMinChatAmount` (`DataStore3959.ts:78-80`, `ChatPopup3959.ts:317, 512`).
3. Nếu có: commit trên nhánh `roulette/client` cắt từ `origin/main` của repo client, ghi `VA-CLIENT.md`, không build, không phát hành.

## 6. Kiểm chứng

Chạy test vùng của mình, tuần tự (`-parallel none`), trên `C:\pg-test` cổng 55433, chuỗi kết nối trong biến môi trường (`VAN-HANH.md`). Đột biến tối đa ~12, chỉ ở mã tiền mới; soát đối kháng 1 vòng, vòng 2 chỉ khi có lỗi cao về tiền.

- **Luật thuần:** `tools/roulette-diff` đọc thẳng `GameDefine3959.ts`, so 157 cửa + nhóm + danh sách số + màu với bảng C#, đếm số mục và đòi có cửa 160. RTP từng cửa = đúng 36/37 bằng liệt kê 37 kết quả. 100.000 ván ngẫu nhiên: `Σ returned + HouseNet = Σ stake`. Phân bố đều (chi-square có ngưỡng). `AutoLose` so với quét tay.
- **Dây:** khung vàng `nlr/tsu/tbr/cbr/cbs/pfe/mst/psu` (tên đúng hoa thường, đơn vị /1000 và /100 đúng ô); bộ dựng từ chối số tiền không bội 1.000; `dr` không có trước pha 4; `cs:3` không bao giờ có.
- **Tiền (PostgreSQL THẬT):** lô trùng `idx`; quyết toán đúng từng xu trên mọi nhóm; chết giữa quyết toán; hai người lái; huỷ-hoàn ván; và:
  - 🔴 **Đua huỷ ↔ khoá:** N lần lặp, huỷ và khoá cùng lúc trên hai kết nối thật ⇒ đúng một bên thắng, escrow khớp, sổ cân, không trả hai lần.
  - Đua huỷ ↔ huỷ (8 luồng): một lần thành công.
  - Đua huỷ ↔ lô cược: tổng tiền khớp mọi thứ tự.
  - Giết phiên giữa `COMMIT` huỷ: gửi lại cùng `request_id`, không trả hai lần.
  - Gửi lại lệnh cược cũ sau khi huỷ: không thu thêm. Huỷ rồi cược lại rồi quyết toán: chỉ tính phần sau.
  - Nén P7b ván có huỷ cược: N3 xanh, đối soát sạch sau nén.
- **Đầu–cuối:** client giả trong `RouletteGatewayTests` đi hết vào bàn → cược → huỷ → cược lại → `pfe` → `glt` giữa pha 2 và pha 4 + REST. Client thật: `e2e/roulette-flow` khuôn `sicbo-flow`, chạy cục bộ với host + PG trên máy viết code.

**Đột biến dự kiến (≤ 12):** ① đổi một số trong danh sách RED; ② N 35 → 36; ③ trả N thay vì N+1; ④ quyết toán tính cả cược đã huỷ; ⑤ huỷ không `FOR SHARE`; ⑥ huỷ bỏ kiểm `closes_at`; ⑦ `held` đếm cả cược đã huỷ; ⑧ khoá gửi lại mới mỗi lần thử; ⑨ `round_positions` bỏ `cancelled` (N3 phải đỏ); ⑩ đối soát phép 3 bỏ `cancelled`; ⑪ auto thua lấy `HouseNet` nhỏ nhất; ⑫ đọc `result_control` lỗi mà vẫn ép.

## 7. Lộ trình (sau khi duyệt)

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| A | Chủ dự án duyệt §10 | dòng "DUYỆT" ghi vào §10 | — |
| A0 | Chạy thử bundle: client thật cục bộ mở 427 với server giả tối thiểu (`nlr` + `tsu` đủ để vào bàn, quay bi `pfe`), không mã tiền | ảnh chụp bàn 3D + bi lăn tới đúng số gửi, không lỗi console; nếu vỡ ⇒ báo trước khi làm tiếp | — |
| B | `Games.Roulette` + test + `tools/roulette-diff` | `dotnet test` trong `backend/` số bài > 0; diff báo 157 cửa khớp, có cửa 160; RTP 36/37 mọi cửa | ①②③ |
| C | `V190`, `V191`, store + huỷ cược, đối soát, nén, lịch sử chơi + soát đối kháng | test PG thật; `COUNT(*)` bảng/quyền; `dotnet ef` thấy migration đúng dải | ④⑤⑥⑦⑧⑨⑩ |
| D | `Platform.Protocol/Roulette` | khung vàng; so tên ô với §4–§5 hợp đồng từng ô | — |
| E | `Games/Roulette/*`, `Program.cs`, Dockerfile `COPY`, `tools/test_service_tags.py` | `RouletteGatewayTests` đi hết luồng; `git diff --stat` Cc30/Sicbo/Baccarat rỗng; `SicboGatewayTests`, `BaccaratGatewayTests` xanh | — |
| F | `e2e/roulette-flow` với client thật, cục bộ | cược cửa từng nhóm, huỷ, cược lại, bi về đúng số, `pfe` khớp sổ, đếm `glt` không Panic_Mode ngoài ý muốn, 4 popup | — |
| G | `V192`, cần gạt, trang admin | PG: đặt 17 ⇒ ra 17, sổ cân; 100 % ⇒ `HouseNet` max; đọc lỗi ⇒ RNG; `AdminDefinerTests` | ⑪⑫ |
| H | Bàn ảo + chat + top ảo (nếu duyệt) | Gateway test: "a" trong `lbd`/`prd`, **0 dòng DB** cho khách; `CrowdComposeTests` | — |
| I | Hũ Mô hình A, `V193` (nếu duyệt) | nổ lệnh ⇒ `nw`, `jp`, `jaw`, lịch sử; cổng theo cửa; sổ không đổi | — |
| J | `NHAT-KY.md`, `CLAUDE.md` thuật ngữ, `README.md`, memory; commit + push `game/roulette`; báo chủ dự án để lead gộp | `git log`, `git ls-remote` | — |

Mỗi bước xong ghi `NHAT-KY.md`. Không gộp main, không deploy, không mở công tắc, không phát hành client.

## 8. Rủi ro

- **Bundle 3D chưa chạy lần nào** (bản dịch ngược, `.glb`, `db2.txt`, camera render-texture): nặng nhất. Làm A0 trước khi viết mã tiền. Máy không có GPU có thể chạy chậm, xem `chrome-cockpit-card-tests`.
- **Đơn vị /1000:** dễ chép nhầm /100 từ Baccarat; khung vàng + bộ dựng khẳng định bội 1.000.
- **Client chưa có số đo live:** thời lượng, tỷ lệ, trần là đề xuất. Tỷ lệ có chứng cứ gián tiếp (`HOP-DONG-ROULETTE.md` §8); trần không.
- **Báo cáo đọc `staked`:** huỷ cược làm `staked` lớn hơn tiền thật chạy ván. Soát ở bước C.
- **Năm hàm nén** cùng được các làn V160–V189 thay ⇒ lead phải dựng lại V191 trên bản cuối cùng lúc gộp; ghi rõ trong handoff.
- **Tài nguyên test dùng chung:** timeout `CREATE DATABASE` thì chạy lại, đừng coi là đỏ.

## 9. Đụng tệp dùng chung (chỉ thêm dòng)

`backend/Dockerfile`, `Platform.slnx`, `Platform.GameHost.csproj` + `Program.cs`, csproj test, `DependencyRulesTests`, `GameRulesPurityTests`, `LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `HistoryRounds.cs`, `LedgerPrimitives.cs`, `LedgerReconciler.cs`, `AdminGameEndpoints.cs`, `Platform.Admin/web/src`: `Games.tsx`, `App.tsx`, `api.ts`; `deploy/compose.yml` (bước H); `docs/README.md`, `docs/NHAT-KY.md`, `CLAUDE.md` (thuật ngữ). Caddy: `/socket.io/`, `/cc30/` đã có, không phải sửa. Không đụng `Games/Cc30`, Sicbo, Baccarat.

## 10. Câu hỏi chờ chủ dự án

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Tỷ lệ (client lấy từ server, không ghi cứng) | Chuẩn châu Âu: 35 / 17 / 11 / 8 / 5 / 2 / 2 / 1 / 1 / 1. Hoàn 97,3 % mọi cửa |
| Q2 | Trần mỗi người mỗi cửa + phỉnh | Đơn 50 tr · đôi 100 tr · hàng 150 tr · góc 200 tr · 2 hàng 300 tr · cột, tá 500 tr · đỏ đen, chẵn lẻ, nửa bàn 1 tỷ. Tối thiểu 1.000. Phỉnh 1K…50M (10 mức) |
| Q3 | **Có làm hũ không?** Client có đầy đủ: trang luật, đồng hồ luôn hiện, lịch sử hũ. Khác Kim Tài (ảnh luật không nhắc hũ) | **Có, Mô hình A, làm sau bàn ảo.** Không làm thì đồng hồ hũ nằm chết trên bàn và trang luật sai, trừ khi vá client ẩn đi |
| Q4 | Số của hũ, nếu làm | Mầm 50 tr, góp 50 phần vạn tổng cược, không trần (như Tứ Linh); Thần Tài trang trí 10 % ván |
| Q5 | Thời lượng pha | 5 / 35 / 3 / 29 s, chu kỳ 72 s (client dừng cược trước 5 s ⇒ dùng được 30 s) |
| Q6 | Bàn ảo + bot chat + vinh danh ảo | Có, khuôn Baccarat, sau khi admin xong; số §4.14 là đề xuất của agent, chủ xem thử rồi chỉnh |
| Q7 | Vá client cho chat ở mọi số dư (như Sicbo, Kim Tài) | Có; commit nhánh `roulette/client`, lead phát hành |

### Chủ dự án đã chốt (2026-11-01)
- **"Duyệt theo đề xuất"** — Q1–Q7 đúng cột "Đề xuất" ở bảng trên: tỷ lệ chuẩn châu Âu · trần và phỉnh theo Q2 · **có hũ Mô hình A, làm sau bàn ảo**, mầm 50 tr, góp 50 phần vạn, không trần, Thần Tài trang trí 10 % ván · thời lượng 5 / 35 / 3 / 29 s · bàn ảo + bot chat + vinh danh ảo khuôn Baccarat · vá client chat mọi số dư.
