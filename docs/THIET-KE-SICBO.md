# Thiết kế — Sicbo "Tài Phú" (gid 407), đi hết đường tiền

Ngày: 2026-10-11. Trạng thái: **ĐÃ DUYỆT 2026-10-11** ("DUYỆT" — cả Q1–Q4 của mục 10, và phần agent tự chọn). Hợp đồng dây: `docs/HOP-DONG-SICBO.md`. Luật thuần đã có:
`backend/src/Games.Sicbo` (commit `cef8c4b`). Luồng phụ của P7 — nhánh `sicbo/main`, xem `docs/lich-su/BAN-GIAO-SICBO.md`.

---

## 0. Tóm tắt

Sicbo là **game nhà cái**: mỗi cược (người, cửa 1..52, tiền) đứng một mình, thắng thì nhà cái trả theo tỷ lệ cố định của ảnh
luật, thua thì tiền về nhà cái. Không cân cửa, không phế. Một bàn chung cho mọi người, một ván ~60 s.

Năm quyết định:

1. **Lõi ván theo đúng khuôn Tài Xỉu, viết bên cạnh, không sửa tệp Tài Xỉu.** DB là trạng thái của ván (máy trạng thái +
   cập nhật có điều kiện + ràng buộc), một người lái có quyền thuê (`game.lease` dòng 407), người kể ở mỗi `gamehost`, cược
   gom lô một giao dịch sổ cái mỗi lô. Bảng ván, cược, ký quỹ **riêng** của Sicbo — bảng của Tài Xỉu cấm "một cửa mỗi người",
   cấm xúc xắc lúc mở, và bộ đối soát Tài Xỉu quét mọi dòng `game.round` (§2.3).
2. **Kết quả chốt lúc MỞ ván** (khác Tài Xỉu chốt lúc đóng): client công bố MD5 của kết quả trước khi nhận cược và lộ khoá lúc
   có kết quả (`md5 = MD5(keyR + "|" + key)`, đã kiểm trên 100 ván live). Xúc xắc, cửa thưởng và khoá được gieo bằng RNG mật mã
   trong cùng giao dịch mở ván, lưu kín; commit-reveal — hash publish trước cược. Admin set kết quả trong phiên qua P8 (chưa làm): MD5 sẽ lệch ở ván đó — chấp nhận được (hệ xu ảo, chủ dự án là admin và người chơi duy nhất); ván RNG bình thường không ảnh hưởng.
3. **Tiền:** cược ⇒ ký quỹ của ván; **quyết toán đầu pha 4** (sau khi client lộ kết quả) là MỘT giao dịch: ký quỹ trả người
   thắng, `house_capital` bù phần thiếu hoặc nhận phần dư. `house_capital` đã được phép âm (V002:107).
4. **Cổng cc30 mới** trong `gamehost`: engine.io v3 / socket.io v2 chỉ websocket ở `/socket.io/`, phong bì XOR / +1, ack;
   REST `/cc30/…` (`auth/token/login`, lịch sử). Xác thực bằng chính access token của sảnh (`AuthenticateAccessTokenAsync`
   có sẵn). Làm một lần, dùng lại cho ~15 bundle cc30 khác (Chắn, Xì Hoàng Gia, Poker AOF, Keno, Xèng…).
5. **Tham số theo bản live**, trừ thưởng Thiềm Thừ (§4.1 — con số của live làm người chơi có lời trên cửa Tổng 7/14).

---

## 1. Phạm vi

**Trong:** một bàn Sicbo chơi được đầu–cuối với client thật: vào bàn, cược 52 cửa, kết quả + MD5, thưởng, quyết toán, ví
cc30 và số dư sảnh, nối lại (`glt`/`mst`), 7 ghế, chat, lịch sử 100 ván, lịch sử cược của mình, top thắng ngày; công tắc game;
đối soát; huỷ-hoàn khi server chết đúng lúc.

**Ngoài (để sau):** bot Sicbo (P7 thứ tự 3), hũ (`jpwin` — ảnh luật không nhắc), đa bàn / mời bàn / bàn mật khẩu (client
có lệnh nhưng game là một bàn), tiền tệ ngoài VND (`rc`), ép cầu (§10.Q4).

---

## 2. Sự thật nền

### 2.1 Client (chi tiết ở hợp đồng)

- gid 407 → bundle `cc30-sicbo-taiphu-3979`, mã dịch vụ `"3979"`; khung cc-common, thư viện mạng socket.io-client 2.1.2.
- Năm pha: 0 Start → 1 Betting → 2 End_Betting → 3 Show_Result → 4 Finish; mốc tuyệt đối `cs = "pha:st:nt"` + `svt`.
- Client vào **Panic_Mode** (rồi tự nối lại bằng `glt`) khi: `tsu` có phiên bản không tăng; `tbr` nhảy phiên bản > 1; không có
  `cbr` trong 3 s sau khi cược; không có khung đổi pha trong `nt − svt + 1 s`; vào bàn thiếu dữ liệu người / bàn.
- Client tự gửi lại lô cược khi chưa có ack/`cbr` ⇒ khoá chống trùng phải là (người, ván `gn`, `idx`).
- Tiền xuống dây tính bằng xu/100 (`tbd`, `pbd`, `pwr`…); `mxa`, `rob`, cược gửi lên tính bằng xu.

### 2.2 Bản live (đo 2026-10-11, chỉ xem)

Pha 5 / 32 / 3 / 10 (22 khi có thưởng) / 8 s; trần cược mỗi cửa `mxa`; tối thiểu 1.000; tỷ lệ đúng ảnh luật; MD5 100/100;
thưởng 6/100 ván, toàn ×10, chỉ vào Đôi / Cặp / Tổng; server không gửi `tsu` pha 0 (client tự `glt` mỗi ván).

### 2.3 Server hiện tại — cái gì dùng lại được (trinh sát 2026-10-11, dẫn dòng ở `docs/HOP-DONG-SICBO.md` và bản trinh sát)

| Thành phần | Dùng thế nào | Vì sao |
|---|---|---|
| Sổ cái: `PostWithinLockedAsync`, `EnsureAccountAsync`, `FindAccountsAsync`, outbox → `PlayerBalancesChanged` → `310` sảnh | nguyên | chung mọi loại, khoá riêng tiền tố `sb:` |
| `house_capital` (31) | nguyên | được âm, một tài khoản, không bị giới hạn loại giao dịch |
| `game.lease`, `game.game_switch`, `game.chat_message`, lệnh `game-switch` | nguyên + dòng 407 do migration chèn | khoá theo `game_id` |
| `IIdentityService.AuthenticateAccessTokenAsync` / `CheckLoginsAsync` | nguyên | trả `Session(PlayerId, LoginId…)`; token sống 15 phút ⇒ xác thực lúc nối, rồi quét phiên |
| `SocketCapacity`, `DatabaseGate`, `IDrainParticipant`, `IClusterBus`, `WakePump`, `LeaseTiming` | nguyên (cùng assembly) | chỉ phụ thuộc interface |
| `game.round` / `round_player` / `bet` / `round_side` | **không** | cấm xúc xắc lúc mở (V006:83-85, quyền INSERT V006:200), một cửa mỗi người (PK), cửa ∈ {1,2}; đối soát Tài Xỉu quét mọi dòng `game.round` không lọc `game_id` |
| `RoundEscrow` (20) + tham chiếu `GameRound` | **không** | đối soát nối `owner_id`/`reference_id` với `game.round.id` ⇒ id Sicbo trùng id Tài Xỉu sẽ báo sai |
| `RoundDriver`, `BetWriter`, `TaiXiuRoundStore`, narrator | **viết bên cạnh** theo đúng khuôn | gắn cứng kiểu Tài Xỉu và `GameId = 100` — sửa là đụng tệp Tài Xỉu (cấm ở giai đoạn này) |
| `SocketConnection` / `SocketSession` / `SocketRegistry` | **viết bên cạnh** | khung Simms; thư mục `Realtime/` là đường bảo vệ |

---

## 3. Kiến trúc

```
                         PostgreSQL — sự thật duy nhất
  game.lease(407) · game.game_switch(407) · game.sicbo_round · game.sicbo_bet · game.sicbo_position · ledger.*
        ▲ chuyển pha có điều kiện        ▲ lô cược (1 giao dịch sổ cái / lô)        ▲ đọc 4 lần/s
  ┌─────┴──────────── gamehost giữ quyền lái 407 ─┴──────────────────────────────┐   ┌──── gamehost khác ────┐
  │ SicboDriver: mở (gieo + MD5) · khoá · lộ · quyết toán · huỷ-hoàn             │   │ SicboBetWriter        │
  │ SicboBetWriter: gom cược của socket trên host này                            │   │ SicboNarrator         │
  │ SicboNarrator: đọc ván → tsu / tbr / psu / pse / pfe / wallet-updated        │   └───────────────────────┘
  │ Cc30Gateway: /socket.io/ (engine.io v3) + REST /cc30/                        │
  └──────────────────────────────────────────────────────────────────────────────┘
        sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 (sảnh) + wallet-updated (cc30)
```

**Mã:**
- `Games.Sicbo` (thuần, đã có): cửa, tỷ lệ, thưởng, quyết toán; thêm `BetAdmission`, `RoundSchedule`, `Commitment` (MD5).
- `Platform.Protocol/Cc30/` (mới): mã hoá engine.io v3 + socket.io (văn bản + phụ kiện nhị phân), XOR / +1, phong bì `q52`/`2`/`1`
  — **khung vàng** cả hai chiều. `Platform.Protocol/Sicbo/`: khung `nlr tsu tbr cbr pse pfe mst ep psu wallet-updated…` và
  ngữ pháp ô nén (§6 hợp đồng).
- `Platform.Infrastructure/Games/Sicbo/`: `SicboRoundStore` (giao dịch mở / khoá / quyết toán / huỷ, lô cược), đọc lịch sử.
- `Platform.GameHost/Games/Sicbo/`: `SicboDriver`, `SicboBetWriter`, `SicboNarrator`, `Cc30Gateway` (kết nối, namespace, ack,
  quét phiên), REST `/cc30/`.

**Ba phương án đã cân** (giống P5 §3): actor trong RAM là sự thật (chết là mất ván, cược dồn về một chỗ) / Redis (thêm hạ
tầng, không thêm bảo đảm) / **DB là sự thật + người lái thuê quyền** ✅ — đã chạy được ở Tài Xỉu, qua `kill -9`, đổi màu, DB chậm.

---

## 4. Thiết kế chi tiết

### 4.1 Luật, tham số và thưởng Thiềm Thừ

| Hạng mục | Giá trị | Nguồn / quyết định |
|---|---|---|
| Cửa, tỷ lệ | 52 cửa, "1 ăn N" theo ảnh luật; ra bão: Tài/Xỉu, Chẵn/Lẻ, Đôi thua, Tổng vẫn thắng | chủ dự án 2026-10-11; live xác nhận Tổng 12 thắng ở 4-4-4 |
| Phế | 0 % | chủ dự án 2026-10-11 |
| Cược tối thiểu | 1.000 (`bam`) | live |
| Trần mỗi người mỗi cửa mỗi ván (`mxa`) | Tài/Xỉu/Chẵn/Lẻ 1 tỷ · Đôi 120 tr · Bão bất kỳ 120 tr · Bộ ba 12 tr · Cặp 240 tr · 1 mặt 120 tr · Tổng 4,17: 24 tr · 5,16: 50 tr · 6,15: 120 tr · 7–14: 240 tr | live |
| Phỉnh | 1K 5K 10K 50K 100K 500K 1M 5M 10M 50M | live = client |
| **Thưởng** | **đề xuất — §10.Q1** | |

**Thưởng — vì sao không chép số live:** tôi tính chính xác (đếm đủ 216 tổ hợp × 52 cửa, phân số) tỷ lệ hoàn trả (RTP) mỗi cửa:

| Cách chọn cửa thưởng | Tần suất · hệ số | Cửa cao nhất | Tài/Xỉu/Chẵn/Lẻ |
|---|---|---|---|
| đều trong **mọi** cửa thắng (quyết định cũ) | 6 % · ×10 (như live) | **103,77 %** (Tài/Xỉu/Chẵn/Lẻ) | 103,77 % |
| đều trong cửa thắng thuộc Đôi/Cặp/Tổng | 6 % · ×10 (như live) | **104,90 %** (Tổng 7/14) | 97,22 % |
| đều trong Đôi/Cặp/Tổng | 4 % · ×10 | 100,03 % | 97,22 % |
| **đều trong Đôi/Cặp/Tổng — ĐỀ XUẤT** | **3 % · ×2 40 %, ×5 30 %, ×10 25 %, ×88 5 %** | **96,94 %** (Tổng 7/14) | 97,22 % |

> RTP > 100 % = người chơi đánh mãi cửa đó thì có lời đều. Bản live gần như chắc chắn không chọn đều (có lẽ chọn theo tiền
> cược — hiện không làm; cân RTP theo băng cược là tính năng chưa có).

Đề xuất: **3 % số ván có thưởng (~1 lần mỗi 33 ván ≈ 35 phút), cửa thưởng chọn đều trong các cửa thắng thuộc Đôi / Cặp số /
Tổng, hệ số ×2 40 % · ×5 30 % · ×10 25 % · ×88 5 %** (đủ bốn mức ảnh luật hứa; ×88 ≈ 1 lần mỗi 667 ván ≈ 11 giờ). Mọi cửa giữ
RTP ≤ 97,22 % (= Tài/Xỉu), nhà cái có lợi ≥ 2,78 % trên MỌI cửa. Ván có thưởng kéo dài pha 3 thành 22 s (như live).
Mã: `BonusOdds` thêm tập loại cửa được thưởng; test ghim bảng RTP trên bằng phân số.

Rủi ro tiền lớn nhất một cược: Tổng 4 ở trần 24 tr × 61 × 88 = **128,8 tỷ xu** (vẫn ≤ 2^53 − 1). Lab xu ảo — chấp nhận được;
trước khi có tiền thật phải xem lại trần.

### 4.2 Lịch một ván (đồng hồ DB, theo số đo live)

```
opens_at=T  ─ pha 0 Start 5 s ─▶ T+5  ─ pha 1 Betting (cs khai báo 35 s) ─▶ T+37 khoá ─ pha 2 3,05 s ─▶ T+40,05 lộ
  ─ pha 3 Show_Result 10 s (22 s nếu thưởng) ─▶ quyết toán + pha 4 Finish 8 s ─▶ ván sau mở (T+58,05 / T+70,05)
```
(Live: 60,6 s một chu kỳ = 58,05 s + thời gian mở ván. Ta mở ván sau ngay khi pha 4 hết.)

- Mọi mốc lưu trong dòng ván lúc mở (`opens_at` + độ dài từng pha + có thưởng hay không) ⇒ pha hiện tại là **hàm của đồng hồ DB**;
  không có "chuyển pha" nào ghi DB ngoài **khoá cược** (đóng băng tập cược) và **quyết toán**.
- Nhận cược khi `clock_timestamp() < betting_closes_at` (T+37 s), đúng như live (pha 2 tới ở giây 32 của pha 1). Client tự dừng
  trước 2 s; server vẫn tự kiểm.
- `cs` gửi đúng như live: pha 1 khai báo `nt = st + 35 s` dù khoá ở 32 s (client đếm ngược theo `nt`).
- **Gửi cả `tsu` pha 0** (live không gửi, client tự `glt` mỗi ván): bảng chuyển trạng thái của client cho 4 → 0; bỏ một vòng
  hỏi–đáp mỗi người mỗi ván. Kỹ thuật, người chơi không thấy khác — kiểm bằng e2e.

### 4.3 Lược đồ (migration Sicbo, số thứ tự sau mọi migration trên `main` lúc gộp)

| Bảng | Khoá | Cột chính | Ràng buộc |
|---|---|---|---|
| `game.sicbo_round` | `id` identity | `game_id` (407), `gn` (số ván, liên tiếp), `status`, `opens_at`, mốc các pha, `die1..3`, `bonus_gate`, `bonus_multiplier`, `key_r`, `key` (37 ký tự), `md5`, `min_stake`, `stake_total`, `returned_total`, `settled_at`, `voided_at` | `UNIQUE(game_id, gn)`; một ván sống mỗi game (chỉ mục duy nhất từng phần); `CHECK` xúc xắc 1..6 **có ngay từ lúc mở**; `md5` = 32 hex; cửa thưởng ∈ Đôi/Cặp/Tổng và thắng theo xúc xắc (trigger khẳng định); trigger chuyển trạng thái 1→2→3, 1→5→4 (như V006) |
| `game.sicbo_bet` | `id` identity | `request_key` (người, gn, idx) UNIQUE, `round_id`, `player_id`, `login_id`, `gate`, `amount`, `placed_at` | `gate` 1..52; `amount` 1..2^53−1; chỉ chèn khi ván status 1 (trigger như V009) |
| `game.sicbo_position` | `(round_id, player_id, gate)` | `stake`, `returned` (ghi lúc quyết toán, một lần) | tổng theo cửa ≤ trần (kiểm trong C# dưới khoá, CHECK ≥ 0) |
| `ledger.account_kind` + 1 dòng | — | `21 sicbo_round_escrow` (không âm, không singleton) | — |
| `game.lease`, `game.game_switch` + dòng 407 | — | switch chèn **ĐÓNG** | như V012 yêu cầu |

`LedgerReferenceKind` thêm `SicboRound = 5`; `AccountKind` thêm `SicboRoundEscrow = 21` (Core, chỉ thêm). Quyền `platform_app`:
`SELECT/INSERT`, `UPDATE` theo cột; không `DELETE`. Cột `key` chỉ đọc được bởi vai trò runtime — **không bao giờ** vào khung
trước pha 3 (kiểm bằng test khung).

### 4.4 Đường tiền

| Bước | Giao dịch | Bút toán | Khoá chống trùng |
|---|---|---|---|
| Lô cược | `Bet`, tham chiếu `(SicboRound, round.id)` | −stake mỗi `player_main`, +Σ vào `sicbo_round_escrow(round)` | `sb:bet:{round}:{batch}` |
| Quyết toán (đầu pha 4) | `Settle` | escrow −Σstake; `player_main` +returned; `house_capital` ±(Σstake − Σreturned) | `sb:settle:{round}` |
| Huỷ-hoàn | `VoidRefund` | escrow −Σstake; `player_main` +stake | `sb:void:{round}` |

- Quyết toán là MỘT giao dịch; bước `UPDATE … SET status = 3 WHERE id = $1 AND status = 2` là câu đầu tiên bên trong (quy tắc 18).
- Phanh trong giao dịch: escrow đọc dưới khoá phải đúng bằng Σ cược của ván; `Σ returned + house_delta = Σ stake` (đã là bất
  biến của `RoundRules.Settle`); kết quả tính lại bằng `Games.Sicbo.RoundRules` từ xúc xắc + cửa thưởng **đã lưu lúc mở**.
- Thứ tự khoá: tăng dần `account_id` (quy tắc 11) — `house_capital` (8000000000000031) đứng sau mọi người chơi: một dòng nóng
  mỗi ván, không tranh chấp (một quyết toán / 60 s).
- Tiền chỉ về ví đầu pha 4 (sau lúc lộ ở pha 3) — số dư sảnh `310` và ví cc30 không lộ kết quả sớm (bài học V12 của Tài Xỉu).

### 4.5 Đặt cược

- `client-betting-request` → kiểm khung (cửa 1..52, tiền nguyên > 0, `gn` là ván đang nhận) → vào `SicboBetWriter` của host
  (một lô bay, ≤ 256 cược / giao dịch, như `BetWriter`) → giao dịch: đọc ván `FOR SHARE`, kiểm còn giờ cược (đồng hồ DB),
  login còn sống, số dư dưới khoá → ghi cược + vị thế + bút toán. 🔴 Mỗi `betAmount` là TỔNG của người chơi trên cửa (hợp
  đồng §4): thu (tổng − đang giữ), không âm; tối thiểu và trần áp lên tổng; đủ tiền cho phần thu; lệnh không còn gì để thu
  trả "đã nhận", không ghi. (người, gn, idx) đã có trong ván: gửi lại khi ván đã giữ đủ mọi tổng nó nêu, nhiều hơn thì từ chối
  (vá `1e71a8b`, 2026-10-13 — trước đó server CỘNG từng lệnh).
- 🔴 `remains` (hợp đồng §4): lệnh nêu tên một lệnh của CÙNG socket trong ván đã được trả lời KHÔNG nhận (từ chối, bận, không
  rõ — mọi lần client nghe `ep 0031` và trả phỉnh) bị từ chối cả lệnh (`BetRefusal.NamesARefusedRequest`): tổng của nó gồm
  phỉnh client đã trả. Ba chỗ, khoá (ván, socket, idx): phiên ghi lại lệnh nó tự từ chối (`SicboBetWriter.NoteRefused`); bộ
  ghi ghi lại mọi trả lời không nhận trước khi dựng lô sau, kiểm từng lệnh lúc dựng lô (lệnh gửi lại cùng số vẫn theo trả lời
  của lệnh đầu); luật kiểm trong lô (`BetAdmission.Decide`, gồm số đã có trong ván mà đòi hơn — tab khác). Ván mới quên ván
  cũ. Lệnh không có socket (bot) không dính. Vá 2026-10-13.
- 🔴 Client tự gửi lại nguyên lệnh (cùng commandId/idx/remains) khi chưa có ack sau ~1,5 s (game-network.ts
  `onCannotSendMessage`, ≤ 3 lần). Bản sao của lệnh đã đặt trong ván (còn bay hay đã trả lời) ⇒ phiên bỏ qua, trả lời của bản
  đầu (gửi trước trên cùng socket) trả lời nó; bản sao của lệnh bị từ chối trước khi đặt ⇒ kiểm lại như lệnh đầu, và bộ ghi từ
  chối theo chính số của nó. "Gửi lại" chỉ trong CÙNG socket: lệnh cùng số của tab khác sang lô sau, tự được quyết (soát
  2026-10-13) — cùng CẢ ĐUÔI của socket đó trong lượt dựng lô (lệnh sau có thể nêu nó trong remains: không lệnh nào được nhận
  trước khi nó có kết cục), giữ thứ tự từng socket; lô vẫn điền tiếp bằng lệnh của người khác, nên hai tab gửi trùng số không
  cắt lô được (vá LOW 2026-10-13, `SicboBetWriter`: hàng `waiting` đọc trước kênh).
- Trả lời **sau COMMIT** (quy tắc 19): `cbr` mang `pbds` (cược của người đó theo cửa, xu/100), `idx`, `cId` = các commandId
  đã ghi; từ chối ⇒ `ep` với mã lỗi cược của client (chốt trong hợp đồng: hết giờ, thiếu tiền, quá trần, phiên hết).
- Lô không rõ kết cục (timeout lúc có thể đã commit): gửi lại **cùng khoá**; ván đã khoá thì đọc lại số phận lô (như `BetWriter`).
- Gửi lại của client (cùng `idx`) trả lại đúng `cbr` cũ — không ghi lần hai.

### 4.6 Người lái, khôi phục, xả

- `SicboDriver` chép khuôn `RoundDriver` (lease 10 s / gia hạn 2 s / tự rào 6 s, mọi bước có điều kiện + `HeldBy`), với
  `game_id = 407`. Bốn bước ghi DB: **mở** (gieo xúc xắc + thưởng + khoá + MD5 bằng `CryptoRandomSource`, trong giao dịch chèn
  ván), **khoá** (1→2 lúc `betting_closes_at`), **quyết toán** (2→3 lúc đầu pha 4), **huỷ** (1→5→4).
- Server chết (theo quyết định E7 của Tài Xỉu): sống lại trước giờ khoá ⇒ ván chạy tiếp; lỡ giờ khoá ⇒ huỷ-hoàn; ván **đã
  khoá luôn được quyết toán** (kết quả có từ lúc mở).
- Đổi màu không huỷ ván (trao quyền lái giữa ván như Tài Xỉu); `SIGTERM` không ai nhận ⇒ kết thúc hoặc huỷ-hoàn ván dở rồi thoát.

### 4.7 Cổng cc30 (`/socket.io/`) và REST (`/cc30/`)

> **2026-10-28 (làn Baccarat, bước C):** cổng cc30 thành **đường cắm dùng chung** `Platform.GameHost/Games/Cc30/` — `Cc30Hosting`
> (`/socket.io/`), `Cc30Session` (token, ví, định tuyến theo `serviceId`), `Cc30Sockets` (sổ socket, xả), `Cc30Bus` (bus), `Cc30Rest` (`config.json`, login,
> lịch sử theo `gameId`), `Cc30Tokens`, `Cc30Clock`; Sicbo là một `ICc30Game` (`SicboGame` + ghế `SicboSession`). Dây Sicbo KHÔNG đổi.
> Chi tiết: `THIET-KE-BACCARAT.md` §3.1b. Tên cũ dưới đây (`SicboSockets`, `SicboTokens`…) đọc theo tên mới.

- **Kết nối:** `SocketCapacity` → đọc `token` (query) → `AuthenticateAccessTokenAsync` → mở WebSocket → gói mở engine.io
  (`pingInterval 10000`, `pingTimeout 3000` như live) → `40` → `socket-info {server:"v5", client:"v5", sId}` (`sId` = uuid,
  khoá XOR lấy từ ký tự 9..12). Namespace `/p-<kênh>` cho kênh bàn / phòng; ack mọi gói có id.
- **Phiên:** login hết hạn / đăng xuất nơi khác ⇒ `ep` mã thoát + đóng (quét như `LoginSweep`); token gia hạn qua `exTkn` — CÀI 2026-10-13 (`Cc30Tokens`, `IIdentityService.IssueAccessTokenAsync`; server-b6 duyệt phần Identity): lúc vào bàn và theo `exTkn`, tối đa 1 lần/4 phút; trước đó token 15 phút của sảnh hết dưới người đang ngồi ⇒ popup 401, nối lại (mỗi lần deploy) mất bàn. 🔴 Client KHÔNG BAO GIỜ gửi `exTkn` (bộ hẹn GN:876 không ai khởi động) ⇒ sửa 2026-10-13 (server-b6 duyệt): gia hạn cả sau `glt` thành công, và server TỰ gia hạn mỗi 10 phút khi socket ở bàn và người chơi có gửi yêu cầu (vào bàn, glt, cược, chat, ví…) trong 30 phút qua — ping/pong của tầng truyền và khung server đẩy không tính; ≤ 6 token/giờ/socket + 1 lúc vào/glt. Quá 30 phút không thao tác: popup bị 401 — client hiện popup rỗng (`serviceRest.getWithHeader` gọi callback với thân trả lời rồi với rỗng), nối lại bị từ chối khi token hết; thao tác lại thì kỳ 10 phút sau gia hạn. `update-token` tới đâu: `updateToken` dựng lại `io.uri`/`query` (URL nối lại, GN:1504-1508) và `playerStateInfo.setToken` (GN:937-940) trên singleton `PlayerInfoStateManager` (GN:704) — chính cái popup REST đọc lúc gọi (BTGameState.ts:32, 212, 1655-1791; BTRestAPI.ts:22, 66, 103) và lệnh socket đọc khi dựng (BTGameState.ts:587…). Token không bao giờ vào log: `Microsoft.AspNetCore.Hosting.Diagnostics` ở Warning (`PlatformLoggingTests`).
- **Hàng gửi mỗi socket** riêng (không dùng `SocketSession` của Simms): khung kể cả bàn mã hoá một lần mỗi kiểu (`1`/`2`);
  `tbr` đánh **số phiên bản theo từng socket** (client chỉ đòi không nhảy quá 1) ⇒ host được gộp nhiều cập nhật tổng làm một
  khung mà không làm client hoảng; socket tụt hàng ⇒ đóng (client tự nối lại + `glt`).
- **Ví cc30:** `auth/token/login` trả `wallet` = số dư `player_main`; mỗi `PlayerBalancesChanged` của người đó ⇒ `wallet-updated`
  (như `LobbyPush` đẩy `310`).
- **REST:** `POST /cc30/auth/token/login`, `GET /cc30/history/getLastResult` (100 ván, kèm key/md5/thưởng như live),
  `GET /cc30/history/getUserHistory`, `GET /cc30/action/3979/getTopWinnersInfo` (lãi ròng trong ngày nghiệp vụ, như Tài Xỉu),
  `GET /cc30/config.json` (cấu hình từ xa — §5). Cùng tiến trình `gamehost` (ảnh `api` không mang mã game).
- **Caddy:** `handle /socket.io/*` và `handle /cc30/*` → `gamehost` (khối như `/ws/*`), trước khối bắt-hết; thêm ca vào
  `caddy-selftest.sh`. CSP `connect-src 'self' wss://{host}` đã đủ.

### 4.8 Người kể

- `SicboNarrator` (mỗi host): đọc ván 4 lần/s; pha suy từ mốc đã lưu + đồng hồ DB; gửi `tsu` mỗi lần đổi pha (cả pha 0), `tbr`
  mỗi 0,4 s khi tổng đổi, `psu` khi 7 ghế / số người đổi, `pse` (riêng, đầu pha 3: xúc xắc, `gwr`, `gb`, key), `pfe` (riêng,
  đầu pha 4 sau quyết toán: `brs`, `pwr`, `tbr` ròng mỗi cửa), chat.
- Không khung nào nói trước điều DB chưa ghi; **`key`/xúc xắc không rời DB trước pha 3**; `pfe` chỉ sau COMMIT quyết toán.
- **Ghế và đám đông** (chủ dự án chốt 2026-10-12; ĐỔI 2026-10-13 ba lần — người thật ngồi trước; rồi **bàn ảo**, §4.12; rồi khách
  giàu nhất ngồi): 7 ghế `ps` = người có socket ngồi TRƯỚC (giàu trước), rồi khách GIÀU NHẤT của bàn ảo (như live), chọn mỗi ván lúc
  người kể thấy ván, giữ suốt ván; người vào giữa ván ngồi NGAY vào ghế trống hoặc ghế của khách nghèo nhất đang ngồi (`psu` trong
  ≤ 1 s). Popup danh sách người chơi (`getTablePlayers`, REST): người có socket + khách, giàu trước, trang 15 — không khách đứng nào
  giàu hơn một ghế. `cp` = người có socket + khách + `BotAudience`
  (chỉ con số). `tbr` mang `lbd` (cược mới: người ngồi ghế dưới id, còn lại dưới "a"), `tbd` và `psm` (tiền 7 ghế) — gồm cả của
  bàn ảo. Bàn ảo tắt ⇒ bàn chỉ có người thật.

### 4.9 Đối soát

Tệp mới `LedgerReconciler.Sicbo.cs` (partial, như `LedgerReconciler.CardTables.cs`) + vài dòng gọi trong `RunAsync`:
escrow ván đã kết thúc = 0; escrow ván sống = Σ cược; tổng trả của quyết toán = `RoundRules.Settle` tính lại từ xúc xắc + thưởng
đã lưu (chạy luật thuần trong đối soát); `house_capital` delta của ván khớp; MD5 lưu = MD5(key_r|key); lịch ván không đứng yên.
`ClosedSwitchSql` học thêm bảng `game.sicbo_round` (test "biết mọi bảng ván" đổi theo).

### 4.10 Công tắc, vận hành

`game-switch 407 open|close` có sẵn (chung). Migration chèn switch **đóng**; mở bằng lệnh worker sau khi triển khai. `game-status`
hiện chỉ đọc `game.round` ⇒ thêm nhánh Sicbo (tệp lệnh chung, không phải tệp Tài Xỉu).

### 4.11 Bot chat (chủ dự án duyệt 2026-10-13)

"Bot ngồi ghế chat / thả biểu cảm trong bong bóng ghế, và có dòng trong chat chung của bàn." Không đồng tiền nào đi qua.

- **Một đường kể chat:** `SicboRoom.Tell(id, tên, chữ)` giữ dòng vào lịch sử (40 dòng, `get-chat-history`) và gửi `chat-message` cho
  mọi socket **của host này** đã mở kênh bàn — dòng của người chơi (`SicboSession.ChatAsync`, vẫn kiểm như cũ) và của bot cùng một
  đường. `content` = `"<id>:::<chữ>"`, đúng một tiền tố id (GameWriter3979.ts:429-450): id có trong `ps` ⇒ client hiện bong bóng trên
  **ghế** (PlayerItem3979.ts:113-122, BTPlayerItem.ts:162-171), không có ⇒ bong bóng **đám đông** (BTPlayerManager.ts:389-410, chỉ hiện
  khi bàn > 7 người). Biểu cảm = chữ `Emotion_N` (1..30); bong bóng chỉ hiện khi người chơi bật "hiện chat" (GameDirector3979.ts:383-390).
- **Chạy ở MỌI host** (`SicboBotChatter`): chat và bàn sống trong bộ nhớ từng host ⇒ dòng bot phải do chính host có người chơi nói.
  Người kể (chạy ở mọi host, thấy mọi cược và kết quả qua DB) đánh thức nó: `Betting` sau mỗi `tbr`, `Finished` sau `pfe`, `Tick` mỗi
  lần đọc khi có ván đang chơi (game tắt ⇒ im). Không đi qua bộ điều khiển bot (chỉ chạy ở host giữ quyền lái).
- **Bật:** `Sicbo:Bots:Enabled` **và** `Sicbo:Bots:ChatEnabled` (mặc định tắt). Host không có người chơi nào ở bàn ⇒ im, bỏ cả dòng
  đang chờ. Chỉ **khách của bàn ảo đang ở bàn** (`SicboRoom.Guests`, §4.12 — trước 2026-10-13: bot ở Sicbo theo `BotPresence`)
  được nói — kiểm lúc quyết và lúc kể — dưới id của chính nó, cũng là id ghế của nó trong `ps`. Người kể đưa nó `lbd`/`pfe` ĐÃ GỘP
  phần bàn ảo: khách ngồi ghế gọi cửa chính nó vừa cược, phản ứng đúng lãi/lỗ của chính nó.
- **Ba kiểu; mỗi bot mỗi ván tối đa một dòng mỗi kiểu:**
  - *Gọi cửa:* bot ngồi ghế có cược mới trong `tbr` (phỉnh bay từ ghế) — 30% (như Tài Xỉu) gọi cửa nó vừa đặt nhiều tiền nhất ("Tài đê",
    "Bão 6 nào", "Tổng 11 nào ae") hoặc (¼ số lần) thả biểu cảm "suy nghĩ"; 0,3–1,5 s sau.
  - *Phản ứng kết quả:* sau `pfe`, bot ngồi ghế có cược — 40% nói hoặc (½) thả biểu cảm **đúng kết quả của chính nó**: lãi ròng ván > 0 ⇒
    thắng, < 0 ⇒ thua (thắng một cửa mà ròng lỗ vẫn là thua); hoà hoặc không cược ⇒ im; 0,8–3 s sau.
  - *Vu vơ:* mỗi 3–6 s (nhịp Tài Xỉu) một khách ở bàn, ngồi ghế hay không, nói một câu không khẳng định gì về bàn (chào, cười,
    mong Thiềm Thừ…) hoặc (30%) biểu cảm "rảnh".
- **Ngân sách cả bàn, mỗi host:** `Sicbo:Bots:ChatPerMinute` dòng/phút (mặc định 20 = số đã chỉnh của Tài Xỉu), dồn tối đa 5, không phụ
  thuộc số bot.
- **Lời** (`SicboChatComposer`): từ vựng Sicbo — Tài, Xỉu, Chẵn, Lẻ, Đôi N, Bão / Bão N / Bộ ba N, Cặp a-b, mặt N / con N, Tổng N /
  N điểm, Thiềm Thừ — gieo từ `CHAT_SUGGEST` của client (Config3979.ts:66), ghép mảnh + nhiễu như người gõ (hoa thường, kéo dài nguyên
  âm, đuôi cười/thở dài); ≤ 40 ký tự (ô chat của client, ChatPopup3979.ts:38). Không mượn kho câu Tài Xỉu (có "hoàn", "bệt"… là
  khái niệm Tài Xỉu). Câu gọi chỉ nêu đúng cửa đã cược, không nêu tiền; câu thắng / thua / vu vơ không nêu cửa nào (test giữ).
- **Biểu cảm theo tâm trạng** (đã xem ảnh `cc30-lobby-999/data/clientData4/Emoji/smiley_N.png`; `R3979L.scene` nối `smileySprites[N-1]`
  = ảnh N, `smileySpines[N-1]` = `clientData4/smiley/N.json`): thắng 2, 7, 9, 11, 17, 19, 23, 25 · thua 1, 5, 12, 15, 18, 21, 24, 26 · suy
  nghĩ 3, 14, 20, 27 · rảnh 4, 8, 13, 22, 28, 29, 30. Không dùng: 6 (liếc), 10 (cười lăn), 16 (bị đánh).

### 4.12 Bàn ảo (chủ dự án chốt 2026-10-13 — thay kế hoạch đám đông tiền thật)

Chủ dự án: "với bot sicbo tôi thấy khác bot tài xỉu, tiền cược với bot có thể fake kiểu sicbo người dùng không check được, nên mình
thiết kế sao cho phù hợp, cho server nhẹ nhàng nhất có thể" ⇒ chọn **"Ảo toàn bộ"**: mọi bot Sicbo chỉ để HIỂN THỊ. Sicbo là game nhà
cái: tiền trả của một người không phụ thuộc tiền ai khác, và không ai kiểm được người khác cược gì. Và: "bot ngồi ghế … hiện toàn tiền
tỷ, tôi muốn nó tầm vài chục triệu đến tầm 200Tr thôi cho thật, các game có ghế ngồi sau này cũng như thế thôi" (`BotSeats`: dải
[20 tr; 200 tr], dùng chung cho mọi game có ghế sau này). Kế hoạch cũ — một quỹ `kind = 3` cược tiền thật — ĐÃ BỎ
(`docs/lich-su/THIET-KE-SICBO-DAM-DONG.md`, giữ lại vì số đo live ở §1.2 và Phụ lục A: nguồn của `SicboLiveShape`).

**Chỉnh sau lần thử web thứ ba (chủ dự án 2026-10-13):** "có 1 vấn đề người chơi cùng bàn lại nhiều tiền hơn người ngồi ghế" ⇒ khách
GIÀU NHẤT ngồi, tiền khách phân bố như bàn thật; "hạ nhẹ số lượng hiệu ứng chip bay vào" ⇒ 2/3 số lượt phỉnh, cùng số tiền; "Tôi thấy
bot ngồi ghế ít đổi chỗ quá" ⇒ phiên khách 5 ván (trước 20). Số đo trước/sau: `docs/NHAT-KY.md` (mục 2026-10-13 cùng chủ đề).

**Không ghi gì.** Không dòng `sicbo_bet`/`sicbo_round_player`, không bút toán, không ngân sách cược bot, không bù ví bot.
`SicboBotDirector` chỉ còn bù `house_capital` (dưới 100 tr ⇒ lên 1 tỷ từ `coin_issuance`, mỗi phút, trên host giữ quyền lái) — chạy
dù bàn ảo bật hay tắt. Compose ghi cứng `Bots__ActiveGames: "100"`: không bot nào sang 407; bot thật cược Tài Xỉu như cũ.

**Một ván của bàn ảo** (`SicboVirtualPlan`, thuần; hạt giống từ id ván ⇒ mọi host rút như nhau; không đồng hồ, không DB):
- *Độ đầy* = `BotAudience` lúc ván mở / 1.000 (đỉnh tối ~1; đêm ~0,28): nhân số khách, tiền và số lượt phỉnh của đám đông.
- *Khách — từ 2026-10-16 (chủ dự án: bot ví chỉ cho game bài; docs/THIET-KE-BOT-CHUNG.md §3.1 nguồn ghế (b)):* tên đám đông (kind 3,
  không quỹ, không tài khoản thử) `CrowdNames` dành cho Sicbo lúc ván mở (`SicboCrowd.GuestsAt`; compose `Crowd__Uses__407__*`), mỗi tên
  một nơi một lúc: **13 ứng viên ghế** mọi giờ, mỗi tên ngồi bàn 5,5 phút trong lượt 20 phút, tiền **đều theo log trong 20–200 tr**
  (`SeatMoney`, người giữa ~63 tr); **90 khách đứng** lúc đỉnh (nhân `BotAudience.Fullness`), ở 5 phút, tiền như cũ (trung vị 5 tr, σ
  1,3) rút lại khi chạm 20 tr (`StandingMoney`) ⇒ khách đứng luôn dưới ứng viên. Mô phỏng 15.000 tên × 300 ván (`SicboVirtualTableTests`):
  ghế đổi 1,79/ván lúc 21h, 1,78 lúc 4h (Sunwin 1,76, bản ghi 11/10); thiếu ứng viên (< 7) 1,3% số ván — khi đó khách đứng giàu nhất
  lấp ghế; ghế: người giữa ~113 tr, 1/10 dưới ~51 tr. Không có dòng Uses ⇒ như dưới (bot ví kind 2 theo phiên).
- *Khách (trước 2026-10-16, còn là đường dự phòng):* bot của danh sách (`SicboCrowd`: kind 2, login sống) ở bàn theo phiên 5 ván (~5
  phút, lệch nhau theo id; trước 2026-10-13 lần 3: 20 ván): ~100 lúc đỉnh, ít nhất 40; danh sách nhỏ hơn ⇒ tất cả. Ngồi **giàu trước** (như live: 7 người giàu nhất bàn) — không
  khách đứng nào giàu hơn một ghế; trước đó ngồi theo thứ tự đến, tiền đều 20–200 tr ⇒ danh sách luôn có khách giàu hơn ghế. 🔴 Từ
  2026-10-14 (chủ dự án: "người với bot như nhau, ai nhiều tiền thì được ngồi ghế … bản chất thiết kế không phân biệt được đâu là bot
  đâu là người"): 7 ghế = 7 người GIÀU NHẤT bàn, người thật hay khách như nhau (`SicboRoom.Seat`, bằng tiền ⇒ id nhỏ trước) — bỏ luật
  "người thật ngồi trước" của 2026-10-13 (người thật ít tiền ngồi trên bot nhiều tiền). Người vào giữa ván ngồi ngay chỉ khi lọt top 7:
  vào ghế trống, hoặc ghế của khách nghèo nhất đang ngồi nếu giàu hơn khách đó; người thật đang ngồi giữ ghế hết ván (ván sau xếp lại).
  Bàn ảo hỏi phòng số ghế còn cho khách (`SicboRoom.SeatsFor`) và tiền người thật đứng giàu nhất: khách ngồi ghế cược không bao giờ
  xuống dưới AI đứng — khách hay người. Đo (200 bot như production, tiền chạy thật qua 1.500
  ván): lúc đỉnh 90% khách và 84% ghế giữ nguyên sang ván sau (1,15 ghế đổi mỗi ván), lúc khuya 84% và 77% (1,6), cả ngày 79% ghế
  (1,5) — trước: 96% ghế (0,27).
- *Tiền của khách:* trong bộ nhớ từng host, CHỈ khi nó còn ở bàn: đến bàn mang tiền rút từ id (`InitialMoney`: log-chuẩn trung vị 5 tr,
  σ 1,3, bội 1.000, kẹp [300 nghìn; 200 tr] — p10 0,9 tr · p50 5 tr · p90 27 tr · p99 105 tr; trước: đều 20–200 tr, lẻ tới đồng); giảm
  theo cược của chính nó, tăng theo tiền thắng (chặn ở 200 tr = `BotSeats.MaxSeatMoney`); rời bàn rồi đến lại ⇒ lại mang tiền rút từ id.
  Lý do: cược ảo chịu lợi thế nhà cái, giữ tiền mãi thì ghế về đáy trong khoảng một ngày — bản trước ≥ 10% ghế đứng đúng 20 tr sau
  1.500 ván; với giàu-ngồi-trước, cả danh sách lần lượt về 300 nghìn. Đo lúc đỉnh: ghế p10 26 tr · p50 40 tr · p90 76 tr (tối đa
  200 tr), khách đứng p50 4 tr · p90 18 tr; lúc khuya ghế p10 15 tr · p50 24 tr; ổn định qua 2 ngày. Tin số dư của bus KHÔNG chạm vào
  nó (khách là bot thật, ví thật của nó có thể đổi ở Tài Xỉu) — `SicboRoom.Offer` chỉ nhận người chơi.
- *Khách ngồi ghế cược như ghế live* (số đo §1.2 bản cũ) — chỉ khách ngồi ghế (số ghế người thật ở host để lại, tính lúc rút ván;
  khách đứng không cược): 92% ván có cược, ~5 mục/ván (p25 3, p75 10, tối đa 26); mục 1 cửa 76% · 2: 15% · 3: 5% · 4: 4%; 48% đặt thêm
  vào cửa đang giữ; họ cửa Tổng 36 · Bộ ba 25 · Tài/Xỉu 18 · Cặp 9 · Bão 6 · Đôi 5 · 1 mặt 1 · Chẵn/Lẻ 0 (%); tiền một cửa 1 phỉnh
  75% · 2: 19% · 3: 5% · 4: 1%, trung vị ~40–50K, p90 ~300K, tối đa 30 tr, 1% có phỉnh 1K/5K; không quá `mxa`. Không bao giờ cược làm
  tiền mình xuống dưới tiền của khách đứng giàu nhất (người không cược) hay dưới 300 nghìn (`LeastMoney`) ⇒ suốt ván và sau trả thưởng
  không khách đứng nào giàu hơn một ghế (đo 1.500 ván mỗi giờ, có và không có người thật: 0 lần). Người vào giữa ván lấy ghế khách
  nghèo nhất: khách đó cược nốt phần đã rút, phỉnh bay từ "a".
- *Đám đông "a":* 52/52 cửa mỗi ván. Tiền mỗi cửa = trung vị live × độ đầy × nhiễu log-chuẩn σ của họ (live: Bão 0,11 … Chẵn/Lẻ 0,82).
  Lượt phỉnh = 2/3 tần suất live của họ (`FlightShare`; trước 2026-10-13 lần 3: đúng như live): ~38 lượt/giây lúc đỉnh = ~15 cửa mỗi
  400 ms (live ~57 = ~23), cùng số tiền ⇒ mỗi lượt lớn hơn; rải đều các khung 500 ms (một `tbr` một khung — người kể gửi `tbr` mỗi nhịp
  thứ hai của 250 ms). Tiền dốc như live (10/50/80/90% thời gian ⇒ 8/40/71/83% tiền; đo 7/39/68/81). Mỗi lượt là tổng phỉnh: số phỉnh
  đúng phân bố live của họ (`SicboLiveShape.Chips`, client vẽ tối đa 6), có phỉnh 1K/5K đúng tỷ lệ live ⇒ ~90% tổng cửa lúc khoá có
  hàng nghìn ≠ 0 (live 92%). Phần phỉnh "cắt mất" (một phỉnh thì còn phỉnh dưới) bù bằng tỷ lệ đo một lần trên chính cách tạo lượt, ở
  cỡ lượt mới — không bù thì tiền các họ ít phỉnh hụt một nửa và dồn về cuối đường dốc. Kiểm bằng `SicboVirtualPlanTests` (200 ván so
  với số live).

**Hiển thị** (`SicboVirtualTable`, mỗi host, chỉ vòng người kể gọi): ván mới ⇒ rút, xếp khách vào phòng; mỗi `tbr` lấy các khung đã
qua ⇒ `lbd` (khách ngồi ghế dưới id, đám đông dưới "a"), `tbd` = tổng thật (DB) + tổng ảo đã kể, `psm` = tiền ảo.
Lúc khoá đếm hết khung (khung cuối không kịp bay chỉ hiện trong `tbd` của `tsu` pha 2). Host thấy ván giữa chừng: phần trước được
đếm, không kể (như cược thật). `pfe`: tiền thắng ảo tính bằng CHÍNH `RoundRules.Settle` trên xúc xắc + thưởng thật của ván ⇒ `prd`/
`pwr` (khách ghế dưới id, đám đông dưới "a" — `SicboRoundWins.Crowd`), `tbr` ròng mỗi cửa gồm phần ảo; rồi trả tiền ảo cho khách. Ván
huỷ ⇒ hoàn tiền ảo. `cp` = người có socket + khách + `BotAudience`. `getTablePlayers` = người có socket + khách (tiền ảo).

**Không bao giờ trong câu trả lời của riêng một người chơi:** lịch sử, số dư/ví, xếp hạng ngày, thông báo, popup REST — đều đọc DB;
dòng của chính người chơi trong `nlr`/`mst`/`cbr`/`pse` (`gbr`)/`pfe` (`wam`, `brs`) chỉ là của nó.

**Top thắng ảo (chủ dự án 2026-10-14: "top lấy từ bot như tài xỉu", top 1 cuối ngày 300 tr–1 tỷ, người thật xếp chung theo tiền):**
🔴 QUYẾT ĐỊNH CỦA CHỦ DỰ ÁN, ĐẢO điều kiện ngày 13/10 "Vinh danh chỉ còn người thật" (cái giá ghi kèm lựa chọn "Ảo toàn bộ", server-b6
đặt làm điều kiện). Lý do: bàn ảo làm Vinh danh trống trơn (sáng 14/10: 1 người thật, đang lỗ). ĐỪNG "sửa" ngược lại; muốn gỡ thì tắt
công tắc riêng `Sicbo:Bots:VirtualTopEnabled` (compose `SICBO_VIRTUAL_TOP_ENABLED`, mặc định BẬT trên production; cần cả bàn ảo bật) —
gỡ được một mình trước khi có tiền thật / khai trương mà bàn ảo vẫn chạy (server-b6). Giới hạn cứng (kiểm bằng grep 14/10): tiền bịa CHỈ
có trong câu trả lời `getTopWinnersInfo` của Sicbo (`SicboVirtualTop` chỉ được `SicboRest.TopWinnersAsync` gọi; không lệnh ghi nào); KHÔNG
bao giờ tới thông báo nổ hũ/thắng lớn ở sảnh, chat, xếp hạng Tài Xỉu hay game khác, lịch sử người chơi, báo cáo bot, VIP, thống kê, hay
bất cứ thứ gì được lưu (Platform.Api/Worker không tham chiếu tới nó); dòng của người thắng thật giữ đúng số tiền thật của nó.
Khi bàn ảo và top ảo cùng bật, Vinh danh (`getTopWinnersInfo`) = người thắng thật (DB, như trước) TRỘN với 20 "đại gia" của ngày (`SicboVirtualTop`):
tên bot ĐÁM ĐÔNG (kind 3 — không ví, không bao giờ ngồi bàn Sicbo, nên không ghế nào hiện người đó ít tiền hơn số đã "thắng"), chọn
theo ngày — từ 16/10 (`Crowd__Uses__407__Racers__Size` "20") trong số tên `CrowdNames` dành cho top Sicbo hôm đó (`NamesOf`): cả ngày
tên đó không ngồi ghế, không đứng bàn nào, không vào đám đông Tài Xỉu; không bao giờ là quỹ (câu đọc loại `game.crowd_pool`) hay đại
gia ảo Tài Xỉu (docs/THIET-KE-BOT-CHUNG.md §2.1); ~20 ± 4 tên mỗi ngày, hiện tối đa 20; tiền = hàm THUẦN của ngày + giờ: đích cuối ngày top 1 ∈ [300 tr; 1 tỷ], hạng k ≈ top 1 × k^-1,2 (±15%; hạng 10 ≈ vài chục
triệu), đi theo phần khán giả đã qua của ngày (`BotAudience`, tối dồn nhiều nhất) mũ "nhịp" 0,6–1,6 mỗi người (người về sớm, người về
muộn ⇒ đua top, đổi hạng), dao động ±3% mỗi phút; bội 1.000. Không ghi DB, không trạng thái ngoài 20 tên của ngày (đọc đám đông một lần
mỗi ngày mỗi host) ⇒ mọi host/màu ra cùng kết quả, deploy không mất bảng. Người thật lãi trong ngày xếp chung theo số tiền (lãi nhỏ ⇒
dưới các đại gia, như Tài Xỉu). Bàn ảo hoặc top ảo tắt ⇒ chỉ người thật. Test cổng (PostgreSQL thật,
bàn ảo bật): sau một ván, DB chỉ có dòng của người chơi, trong khi socket của nó thấy phỉnh "a", ghế là khách giàu nhất và danh
sách người chơi (`getTablePlayers`) không có khách đứng nào giàu hơn ghế.

**Công tắc:** `Sicbo:Bots:Enabled` bật bàn ảo (mặc định tắt; staging giữ tắt — `e2e/sicbo-flow` đòi bàn chỉ có tiền của hai người của
nó); chat như §4.11. **Tải:** không truy vấn nào thêm (bỏ cả lần đọc số dư ~100 bot mỗi ván); không dòng DB nào (trước đó ~130 dòng
cược bot/ván, ~190 nghìn dòng/ngày); mỗi ván rút một lần (~1.200 lượt; trước 2026-10-13 lần 3: ~1.800), mỗi `tbr` gộp một khung.

**Chấp nhận (chủ dự án):** top thắng chỉ người thật; báo cáo P&L bot không còn phần Sicbo. Tiền khách theo host: đổi màu ⇒ host mới
rút lại từ id (không ai kiểm được). **Giới hạn (agent):** danh sách bot không lớn hơn số khách (mọi bot luôn ở bàn) ⇒ ghế không đổi và
khách ghế tụt dần tới mức tiền của khách đứng giàu nhất rồi gần như thôi cược — production 200 bot (~100 khách lúc đỉnh): không xảy ra.
Số khách ngồi ghế được cược tuỳ số người thật ở host lúc rút ván ⇒ hai host có số người khác nhau thì cược ảo của khách khác nhau (chỉ
hiển thị).

---

## 5. Vá client (chủ dự án đã cho phép "vá thoải mái cho khớp server")

1. `endpoints.json`: `mock.REMOTE_CONFIG_URL_FULL` → `/cc30/config.json` (server phục vụ `{API_URL, SOCKET_URL, USER_TOKEN,
   IS_PRODUCTION}`) — cấu hình, người chơi không thấy khác.
2. Atlas `.meta` mất tên khung ở `cc-common` + bundle cc30 (`docs/VA-CLIENT.md` mục 1) — **kiểm bản build trước**; hỏng thì sửa ở
   nguồn (điền `displayName` từ `.plist`), so khoá atlas với bản build cũ.
3. Không vá gì khác nếu e2e không đòi. Mỗi vá ghi `docs/VA-CLIENT.md`, build lại bằng quy trình tái lập.
4. Chat ở mọi số dư (chủ dự án 2026-10-13; vá client #7): `Config3979` ghi đè `CHAT_CONFIG.LIMIT_CHAT_MONEY` = -1 (nền
   `cc-common` 20K; 0 không được — `injectConfig` coi 0 là chưa đặt). Server chưa bao giờ kiểm số dư khi chat.

---

## 6. Kiểm chứng

- **Luật:** đã có (51 test, đột biến 8/8) + bảng RTP có thưởng ghim bằng phân số.
- **Dây:** khung vàng cc30 cả hai chiều (XOR, +1, phụ kiện, ack, namespace); đột biến: đổi khoá XOR, bỏ ack, đổi `sId`, đổi
  tên ô ⇒ đỏ.
- **Tiền (PostgreSQL thật):** lô cược trùng `idx` không ghi hai lần; quyết toán đúng tới từng xu, kể cả thưởng ×88; nhà cái âm;
  chết giữa quyết toán; hai người lái cùng tưởng mình lái; huỷ-hoàn; đối soát sạch sau 1.000 ván ngẫu nhiên. **Một vòng soát
  đối kháng** cho store/quyết toán; đột biến ≤ 12 chỉ trên mã tiền mới.
- **Đầu–cuối:** `e2e/sicbo-flow` theo khuôn `taixiu-flow`: client thật vào bàn, cược nhiều cửa, nhận `cbr`, thấy kết quả, MD5
  khớp key, ví cc30 + `310` đúng sau quyết toán, nối lại giữa ván, không Panic_Mode ngoài ý muốn (đếm `glt`). Mở rộng 2026-10-13
  (chủ dự án: "Mở rộng e2e: popup, nối lại, ván có thưởng"):
  - **Token:** mỗi socket nhận `update-token` (sự kiện thường trên "/") ngay sau khi vào bàn; mọi lệnh sau đó, các lệnh REST của
    popup (`Authorization`) và URL nối lại đều đi bằng token mới (so bằng dấu vân tay SHA-256, token không vào hiện vật).
  - **Ván 2 — nối lại giữa ván:** A cược Tài 10K (có `cbr`), socket bị đóng từ trang như mất mạng; client tự nối lại (socket mới
    → `socket-info` → Panic_Mode → `glt` → `mst` cùng commandId), về đúng ván, `mst pbd` và ô cửa vẫn hiện 10K, cược tiếp Tài 5K
    ⇒ lệnh nêu TỔNG 15K, `cbr` 15K; `pfe wam`, DB, số dư đúng; A đúng một `glt`, B không có. Cùng ván, B rải "lưới thưởng":
    1.000 trên cả 35 cửa Đôi/Cặp/Tổng.
  - **Popup** (trang A, lúc ván kế đang cược — mọi popup tự hỏi lại ở pha 0): Lịch sử (menu → nút Lịch sử) hiện ván A chơi gần
    nhất, MD5/key/xúc xắc, từng cửa và lãi lỗ đúng luật; Thống kê (`showAnalyticPopup`) hiện kết quả mới nhất trang đã nhận, MD5
    của câu trả lời khớp key; Vinh danh (nút trên bàn) liệt kê người của lượt chạy có lãi ròng > 0 đúng số, popup hiện đúng 10 dòng
    đầu câu trả lời; Danh sách người chơi (`onClickShowUserPopup`) — câu trả lời có B, vòng quay dừng, client liệt kê người không ngồi
    ghế: trên staging cả hai ngồi ⇒ rỗng (đúng mã client, BTPlayerWriter.makeScriptAllPlayerList bỏ mình và người ngồi ghế).
  - **Thưởng:** server hiện chưa có đường ép thưởng (RNG commit-reveal: kết quả chốt trước khi nhận cược; admin set kết quả đợi P8). Thưởng tự nhiên (~3 % ván) kiểm
    khi gặp: cửa thắng, đúng họ Đôi/Cặp/Tổng, ×2/5/10/88, khớp DB, hiện trên ô của mọi trang; người có cược cửa đó (B với lưới
    thưởng ở ván 2) nhận `gbr` = cược × tỷ lệ × hệ số và banner BigWin mở. Riêng phía CLIENT: đường kết quả của trang A ở ván 2
    được nạp một thưởng tổng hợp (`pse` thật thêm `gb`/`gbr` tại `GameWriter3979.makeScriptPlayerState`) ⇒ phải gọi
    `BigWin3979.showWinGateBonus` đúng số tiền và ×88. Hoạt cảnh thưởng tới banner mất ~14 s mà pha 3 ván không thưởng chỉ 10 s
    (22 s khi có thưởng, như live) ⇒ chuỗi hành động của `ShowResultState3979` chạy nhanh ×4 riêng ván đó.
  - **Tự kiểm:** 15 đột biến (`run.sh sicbo-self-test`), 16 lượt × 2 đăng ký = 32, tự giãn nhịp dưới 30/giờ/địa chỉ (~1 h 20).
    Kiểm thưởng tự nhiên không đột biến được (không ép được thưởng); phần so sánh của nó dùng chung với kiểm tổng hợp.

## 7. Lộ trình con (sau khi duyệt)

| Bước | Việc | Xong khi |
|---|---|---|
| B1 | `Platform.Protocol/Cc30` + `/Sicbo`: mã hoá, khung vàng | khung vàng đạt, đột biến đỏ |
| B2 | Migration + `SicboRoundStore` (mở/khoá/quyết toán/huỷ/lô cược) + đối soát Sicbo | test DB thật, soát đối kháng 1 vòng |
| B3 | `SicboDriver` + `SicboBetWriter` | test đồng hồ giả: lịch ván, chết/đổi màu |
| B4 | `Cc30Gateway` + `SicboNarrator` + REST | client giả theo hợp đồng chạy trọn ván |
| C | Vá client + build, Caddy, Dockerfile, `e2e/sicbo-flow`; CI nhánh đạt ⇒ báo "sẵn sàng gộp" | e2e đạt trên CI |

## 8. Rủi ro

- Client live mới hơn bản của ta (ký hiệu phụ kiện khác) ⇒ có thể còn chỗ khác; nguồn đúng là mã client của ta + e2e.
- `tbr` không được nhảy phiên bản: đánh số theo từng socket giải quyết, cần e2e đo Panic_Mode.
- Atlas cc30 có thể làm game thiếu hình (chưa kiểm build).
- Một chỗ "lộ sớm": ván có thưởng làm pha 3 dài 22 s — biết từ lúc mở; **không** gửi độ dài pha 3 trước khi pha 3 tới (`nt` của
  pha 2 không được lộ) — kiểm bằng test khung.

## 9. Đụng tệp dùng chung (phải báo phiên bot trước khi gộp)

`Platform.GameHost/Program.cs` (2 dòng `AddSicbo`/`MapSicbo`), `backend/Dockerfile` (dòng `COPY` Games.Sicbo), `deploy/caddy/
Caddyfile` (+2 khối), `LedgerPrimitives.cs` (thêm 2 hằng), `LedgerReconciler.cs` (vài dòng `RunAsync` + `ClosedSwitchSql`),
`RoundReconciliationTests` (danh sách bảng ván), `DependencyRulesTests` (`AllowedForHosts` + Games.Sicbo), lệnh `game-status`.
**Không** tệp Tài Xỉu, **không** Identity.

---

## 10. Quyết định

### Chủ dự án đã chốt (2026-10-11)
- Bundle `cc30-sicbo-taiphu-3979`; tỷ lệ đúng ảnh luật; phế 0 %; luật và mức cược bám client; thời lượng đo live; vá client
  thoải mái.

### Chủ dự án duyệt 2026-10-11 ("DUYỆT")
- **Q1 — Thưởng Thiềm Thừ:** 3 % số ván; cửa thưởng chọn **đều** trong các cửa thắng thuộc **Đôi / Cặp số / Tổng**; hệ số ×2 40 % ·
  ×5 30 % · ×10 25 % · ×88 5 % (§4.1). Thay cho "đều trong mọi cửa thắng" (làm Tài/Xỉu hoàn trả 103,77 %). Mã: `BonusOdds.Approved`, ghim bằng `BonusReturnTests` (mọi cửa ≤ 210/216, tính bằng phân số).
- **Q2 — Server chết giữa ván:** như E7 Tài Xỉu (sống lại trước giờ khoá thì chạy tiếp; lỡ giờ khoá thì huỷ-hoàn; đã khoá thì
  luôn trả).
- **Q3 — Trần cược:** theo live (§4.1), kể cả rủi ro một cược tối đa 128,8 tỷ xu ở Tổng 4 × 88.
- **Q4 — Ép cầu:** Sicbo **không có** (MD5 công bố trước cược; ép sau khi thấy cược là gian lận người chơi thấy được).

### Chủ dự án chốt 2026-10-12 (sau lần thử trên web)
- Bot ngồi ghế là **bot thật** (tài khoản kind 2, cược qua sổ cái); tổng người chơi là **bot ảo** — chỉ con số, chưa đệm tiền.
- Ghế "như live": 7 người giàu nhất, chọn lại **mỗi ván**. → **Đổi 2026-10-13:** người thật ngồi trước (bot lấp chỗ trống),
  người vào giữa ván ngồi ngay.
- Sửa atlas cho **cả 58 atlas, 17 bundle** (vá client #6).

### Chủ dự án chốt 2026-10-13 (lỗi tiền "cược bị hoàn không rõ lý do")
- `betAmount` là TỔNG trên cửa: "Duyệt cách sửa"; lệch +11.965.000 của tài khoản thử (player 1): "Để nguyên"; sửa xong thì
  deploy, game vẫn mở.
- `remains`: "Làm ngay" — từ chối lệnh nêu tên lệnh đã bị từ chối (client trả phỉnh, người chơi bấm lại).

### Chủ dự án chốt 2026-10-13 (bot Sicbo — §4.12)
- "Ảo toàn bộ": mọi bot Sicbo chỉ hiển thị, không cược tiền thật ("tiền cược với bot có thể fake kiểu sicbo người dùng không check
  được … cho server nhẹ nhàng nhất có thể"). Chấp nhận: top thắng chỉ người thật; báo cáo P&L bot không còn phần Sicbo.
- Tiền bot ngồi ghế "tầm vài chục triệu đến tầm 200Tr thôi cho thật, các game có ghế ngồi sau này cũng như thế thôi" (`BotSeats`).

### Chủ dự án 2026-10-13, thử web lần 3 (bàn ảo — §4.12)
- "có 1 vấn đề người chơi cùng bàn lại nhiều tiền hơn người ngồi ghế" ⇒ khách giàu nhất ngồi; tiền khách phân bố như bàn thật
  (log-chuẩn, trung vị 5 tr, tối đa 200 tr) để 7 ghế vẫn "tầm vài chục triệu đến tầm 200Tr".
- "hạ nhẹ số lượng hiệu ứng chip bay vào" ⇒ 2/3 số lượt phỉnh của live, cùng số tiền.
- "Tôi thấy bot ngồi ghế ít đổi chỗ quá" ⇒ phiên khách 5 ván (trước 20): ~1–2 ghế đổi mỗi ván.

### Agent tự chọn (kỹ thuật)
Bảng và ký quỹ riêng (§2.3); kết quả chốt lúc mở; gửi `tsu` pha 0; `tbr` đánh số theo socket; REST trong `gamehost`;
`/socket.io/` ở gốc (client ghép `SOCKET_URL` + `/socket.io/`, đường của URL là namespace của socket.io); viết bên cạnh lõi Tài
Xỉu, tách lõi chung để sau khi cả hai đã chạy (giai đoạn B của bản giao, nếu còn đáng).
