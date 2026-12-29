# Thiết kế: Bot game bài — bot ví chơi như cao thủ + bảng điều khiển bot trong admin

Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — **chủ dự án đã chốt toàn bộ (§10, §11, §12) và cho triển khai (2026-10-28)**. Gỡ lỗ mặc định **Nhẹ** (bias, gỡ từ từ, không bất chấp). Bước 1–8 xong (§9). **2026-10-29: bot ngồi chờ thật (§4.7, hướng D)** — số ở sảnh là bot ngồi thật, lõi bàn không chia ván không có người. **2026-10-30: ván dàn sẵn chờ người (§4.8, phần E)** — mỗi bể từ 3 ghế một ván bot đánh tới gần cuối rồi đứng chờ, khoảng 30% lần vào gặp ván đó. **2026-10-31: chủ dự án đổi hướng — một não "Siêu cao thủ" nhìn bài, biết nhả, mỗi bể một bàn (§4.9, phần F): LIVE prod `1c556c9`, kiểm sống.** **2026-11-01: đợt 1 bot đánh như người, số bot có vào có ra (§4.10): LIVE prod `aeaecb2`, kiểm sống.**

## Mục lục

1. Yêu cầu
2. Hiện trạng (kiểm 2026-10-28)
3. Nguyên tắc
4. Kiến trúc
5. Não "cao thủ" từng game
6. Đo "cao thủ": sàn đấu
7. Admin
8. An toàn và chốt kiểm
9. Kế hoạch từng bước
10. Câu hỏi cho chủ dự án — đã chốt
11. Nhãn VIP (thiết kế theo yêu cầu chủ dự án)
12. Trần lỗ ngày + chế độ gỡ lỗ (thiết kế theo yêu cầu chủ dự án)
13. Bot nói chuyện trong bàn (chủ dự án chốt 2026-12-29)

## 1. Yêu cầu

Chủ dự án, 2026-10-28:
- "phần bot này rất quan trọng cần bot chơi thật thông minh như một cao thủ thực thụ";
- "điều chỉnh bot trong admin có thể cho bot nghĩ, tăng giảm số lượng bot v,v,v, bật chế độ bot siêu bài bot hay test siêu bài
  tốt, hoặc để ngẫu nhiên cả test cả bot cả user".

Quyết định cũ còn hiệu lực:
- 11/10: một mức khó, bot chơi hết sức, không bao giờ hơn người về thông tin; được có bàn toàn bot làm mồi
  (`docs/soat/p5/findings.md:1002`).
- 16/10: bot ví (kind 2) có não, cược tiền thật qua đường tiền của game như người chơi. Đây là chỗ duy nhất dùng bot ví
  (`THIET-KE-BOT-CHUNG.md` §3.4).
- 28/10: bias chia bài theo nhãn + set bài một ván đã chạy (`THIET-KE-CAN-THIEP-GAME-BAI.md`).

Phạm vi: Tiến Lên (gid 1), Sâm (2), Mậu Binh (4), Liêng (5), Phỏm (8). Ngoài phạm vi lúc đó: chat bot trong bàn bài (§10 câu 8; làm
2026-12-29, §13), Ba Cây (đã dừng, không có client).

## 2. Hiện trạng (kiểm 2026-10-28)

| Thứ | Hiện trạng | Bằng chứng |
|---|---|---|
| Bot ngồi bàn bài | **Chưa có.** Backend chỉ có bot của Tài Xỉu và Sicbo | grep `BotBrain\|IBotBrain\|CardBot\|BotSeat\|BotDirector` trong `backend/src`: chỉ ra `TaiXiuBotDirector`, `SicboBotDirector`, `BotSeats` (dải tiền ghế ảo) |
| Kho bot trên production | **0 tài khoản kind 2.** DB dựng lại 25/10, chỉ còn 4 kind 1 + 15.002 tên kind 3 | đếm `identity.player` theo `kind` trên prod |
| Tạo bot | Có sẵn `create-bots <total> <starting-balance>`: tài khoản + ví + vốn phát từ `coin_issuance` + phiên đăng nhập, tên giống người | `Platform.Worker/CreateBotsCommand.cs`; `VAN-HANH.md` mục "Tạo bot Tài Xỉu" |
| Giữ đăng nhập bot | `BotLoginKeeper` trên worker, 30 phút một lần | `Platform.Infrastructure/Identity/BotLoginKeeper.cs` |
| Bias chia bài + set bài | Đang chạy (V093). Bot (kind 2) tự mang hạng BOT | `Tables/DealLevers.cs` (`RankOf`) |
| Cửa cho bot ngồi bàn | Mối nối 3: socket gắn ghế bằng `ITableRooms.JoinAsync(Session, RoomId, ISeatWatch)`, gửi lệnh bằng `ITableRooms.Command`; mọi khung của ghế đi qua `ISeatWatch.Tell`. Một `ISeatWatch` không phải socket đã có trong test | `Tables/Abstractions/RoomGateway.cs:78, 272-340`; `tests/Platform.GameHost.Tests/Tables/RecordingWatch.cs:29` |
| Ghép bàn | Vào một bể thì được đưa tới bàn đang chờ đông nhất trước ⇒ bot vào bể của bàn có người đang chờ thường rơi đúng vào bàn đó | `Tables/TableDirectory.cs:141-175` |
| Đọc khung như client | Bộ sinh tải có mô hình ghế Tiến Lên dựng từ khung (chơi hợp lệ, không thông minh) | `Platform.LoadGen/TienLenLoad.cs:725` (`SeatModel`) |

### 2.1 `_ke-thua` — có gì, dùng được gì

Nguồn gốc: luật + test của lần xây lại trước (namespace `CardGame.Server`), không phải mã của nhà vận hành cũ.

| Tệp | Là gì | Đánh giá | Dùng lại |
|---|---|---|---|
| `CardGame-rules/TienLen/TienLenBotBrain.cs`, `TienLenBrainOptions.cs` | Bot Tiến Lên viết tay. 3 năng lực sống sót sau đo: chọn nước để lại ít lượt nhất, dẫn bài rác, chặn người còn 1 lá khi ván còn 2 người. Các ý bị loại đều ghi số đo | Tốt nhất trong `_ke-thua`: hơn mốc +953..+1.157 chip/ván. Chính tác giả kết luận viết tay "đã cạn", muốn mạnh hơn phải lấy mẫu bài đối thủ rồi mô phỏng | Viết lại LOGIC trên `Games.TienLen` (luật và namespace cũ khác) làm não mốc + chính sách mô phỏng cho não cao thủ |
| `CardGame-tests/TienLenArena.cs`, `TienLenAbilityTests.cs` | Sàn đấu bot với bot qua engine thật: xoay ghế, quyết toán thật, bot ngẫu nhiên làm sàn tham chiếu, mỗi năng lực phải tự chứng minh bằng số | Phương pháp đáng giữ: không xoay ghế thì hai bản sao y hệt ra 53,3 / 46,7 (vị trí đáng ~3 điểm thắng) | Dựng lại cho cả 5 game trên luật mới (§6) |
| `CardGame-rules/Lieng/LiengBotBrain.cs` | Chấm bài 0–100 rồi so tỉ lệ nồi, cộng ±12 ngẫu nhiên | Cố ý không chơi giỏi ("Bot giỏi hơn người thật là một kiểu gian lận khác", `:20-22`), ngược yêu cầu hôm nay | Chỉ làm đối thủ yếu trong sàn đấu |
| `CardGame-rules/MauBinh/Rules/MauBinhTuXep.cs` | Duyệt hết 72.072 cách chia 5-5-3, chọn mạnh nhất theo thứ tự chi 1 → chi 2 → chi 3 | Hợp lệ nhưng mục tiêu sai với cao thủ: dồn bài vào chi 1, không tính kỳ vọng thắng từng chi | Giữ ý duyệt hết; đổi mục tiêu sang kỳ vọng tiền (§5.3) |
| `CardGame-tests/BotTests.cs` | Chốt "góc nhìn bot không chứa bài của ai" bằng danh sách cho phép có lý do; thời gian nghĩ phải tản ra, nghiêng về nhanh | Ý tốt | Ý cho chốt kiểm (§8) và thời gian nghĩ (§4.5) |
| `CardGame-rules/BaCay/BaCayBotBrain.cs` | Lật bài | Ba Cây đã dừng | Không |
| — | **Không có**: Sâm, Phỏm; khung điều phối bot, ví bot, chỗ ngồi (`IBotBrain`, `BotPolicy`, `BotView` không nằm trong `_ke-thua` — `docs/soat/p6/recon-tlmn-sources.md:28`) | | Làm mới |

Số đo và kết luận của sàn đấu cũ: `docs/lich-su/BACKUPMEMORY/memory/tlmn-bot-arena.md` (dòng 26, 40, 65-69).

## 3. Nguyên tắc

1. **Bot là người chơi kind 2 không có socket.** Ngồi, sẵn sàng, mua chip, đánh, rời đều đi qua ĐÚNG các cửa của mối nối 3 mà
   socket dùng (`JoinAsync`, `BookAsync`, `Command`, `LeaveAsync`). Không sửa 3 tệp mối nối đóng băng.
2. **Không có đường tiền mới.** Tiền bot đi đúng đường của người chơi: giữ tiền lúc chia, quyết toán, phế, mua chip và trả chip
   Liêng. Sổ cái mỗi ván vẫn tổng bằng 0 như hôm nay (`verify.sh`).
3. **Bot chỉ thấy đúng thứ ghế đó thấy, bằng cấu tạo.** Thứ duy nhất bot nhận là các khung bàn gửi cho ghế của nó qua
   `ISeatWatch` của nó — cùng byte client nhận. Nó không giữ tham chiếu nào tới ván, bộ bài hay ghế khác (CLAUDE.md luật 17).
4. **Lợi thế của bot có hai nguồn, đều có công tắc:** chơi giỏi (não cao thủ), và bias chia bài khi admin chọn "BOT trước" (§7.2).
   Không có chế độ bot nhìn bài.
5. **Não bot là hàm thuần** trong dự án luật của game: không I/O, không đồng hồ, ngẫu nhiên tiêm vào. Nhờ vậy chạy được hàng chục
   nghìn ván ngoài tuyến.
6. **Hỏng thì đóng.** Đọc cài đặt lỗi ⇒ không bot mới nào vào bàn; bot đang ngồi chơi nốt ván rồi rời. Não lỗi hoặc chậm ⇒ đồng hồ
   lượt của bàn đánh hộ như với người vắng (`MachineMoveFor`), bàn không bao giờ kẹt; ghế không tự đánh lượt nào bị khung bàn mời ra.

## 4. Kiến trúc

### 4.1 Các phần

```
CardBotDirector  (mỗi host bàn bài)  đọc cài đặt mỗi 2 s, nhìn các bàn của host, quyết bot nào vào hay rời bàn nào
  └─ BotSeat     (một bot đang ngồi)  ISeatWatch riêng + gửi lệnh qua ITableRooms
       ├─ SeatReader<game>             khung dây (JSON) → góc nhìn của ghế, như client (mẫu: SeatModel của LoadGen)
       └─ Brain<game>  (dự án luật)    góc nhìn + nguồn ngẫu nhiên + ngân sách → nước đi
CardBotSettings  (game.card_bot_settings) ← trang admin "Bot game bài"
```

`SinceLastPing` của watch bot luôn gần 0 khi bot còn chạy, nên bàn không coi bot là ghế im.

### 4.2 Vòng đời một bot

1. **Vào bàn.** Hai đường (từ 2026-10-29, §4.7):
   - **Ngồi chờ ở bể:** mỗi bể (mức cược × cỡ bàn) của game bật bot giữ đủ số bot `CardBotPresence` nêu, ở bàn không có người,
     mỗi bàn từ 1 tới số ghế − 1 bot.
   - **Ngồi cạnh người:** director thấy một bàn có người (không phải bot của nó), còn ghế, game bật bot, mức cược trong dải. Sau
     2–8 s ngẫu nhiên, nó chọn một bot rảnh đủ tiền ngồi (tiền tối thiểu của bàn; Liêng: đủ mua chip), **đặt chỗ đúng bàn đó
     (`BookAsync` theo id) rồi `JoinAsync`** — mọi game, vì vào bể thì việc ghép bàn sẽ đưa bot tới bàn chờ đông nhất, có khi là
     bàn của bot.
2. **Sẵn sàng.** Game chủ bàn bắt đầu (Tiến Lên, Sâm, Phỏm): bot khách bấm sẵn sàng sau 0,5–2 s; bot làm chủ bàn bắt đầu khi đủ
   người sẵn sàng — bàn đủ ghế thì ngay, chưa đủ thì đợi 4–9 s từ lần "sẵn sàng" đầu tiên (`CardBotOwnerPatience`, chủ dự án
   duyệt 2026-10-29). Game sẵn sàng rồi đếm ngược (Mậu Binh, Liêng): bot sẵn sàng khi được mời (204). Liêng: mua chip (699)
   trong [mMBI; MMBI].
3. **Trong ván.** Mỗi khung → reader cập nhật góc nhìn → đến lượt thì não chạy trên luồng nền (giới hạn số bot nghĩ cùng lúc) →
   chờ đủ thời gian nghĩ → `Command`. Lệnh bị từ chối (cmd 1) là lỗi, ghi log Error; đồng hồ của bàn đánh hộ lượt đó.
4. **Rời bàn.** Chỉ director bảo bot rời; `LeaveAsync`, bị từ chối giữa ván thì rời sau ván.
   - Ở bàn có người: sau số ván ngẫu nhiên trong dải; hoặc admin tắt game.
   - Ở bàn chỉ có bot (§4.7): sau 20–90 phút ngồi (nhường chỗ cho bot khác); bể giữ thừa hơn 1 bot; bể không còn được giữ (số
     bot ngồi chờ = 0, công tắc game đóng, mức cược ra ngoài dải); hoặc admin tắt game. Vài bot mỗi lần nhìn.
   - **Bàn chỉ còn bot** (sửa 2026-10-29 sau ván #1540 trên prod: người rời giữa hai ván, một bot thành chủ bàn và bắt đầu 0,5 s
     sau): ghế bot tự đọc ai đang ngồi từ CHÍNH khung của nó (202 rồi mỗi 200) và hỏi director ai là bot (`CardBotSeat.Alone`).
     Bàn chỉ còn bot ⇒ không "sẵn sàng", không bắt đầu (mua chip thì vẫn mua). Lần sửa đầu (`fd41f16`) cho bot rời ngay; từ §4.7
     bot **ngồi chờ** người, và chốt cứng nằm ở lõi bàn: không ván nào được chia mà không có người thật — trừ đúng một ván
     director dàn sẵn cho người (§4.8, giấy phép của bàn). Chưa có ảnh chụp đầu tiên ⇒ coi là chưa biết, không phải "chỉ còn bot".
5. **Host dừng hoặc khởi động lại.** Bot là người chơi như mọi người: khung bàn đã lo ván và ghế; director mới bắt đầu sạch.

### 4.3 Bàn toàn bot (mồi) — ❌ BỎ (chủ dự án chốt 2026-10-29)

~~Director cho một bot vào bể chưa có ai (khung mở bàn mới), rồi cho bot khác vào cùng bàn. Mặc định 0 bàn. Ván ở bàn mồi là ván
thật trong sổ (bot đấu bot, phế về nhà), tốn ghi DB như ván thật.~~

Bỏ hẳn: trái luật "không có người thì bot không chơi" (§4.2). Thay vào đó bot ngồi chờ thật, không đánh (§4.6, §4.7). Cột
`decoy_tables` (V094) để nguyên ở 0; không mã nào đọc nó, trang admin không hiện ô này.

### 4.4 Tiền và kho bot

- **Kho:** `create-bots N vốn` (đã có; production hiện 0 bot). Chủ dự án chốt **300 bot**.
- **Tên bot:** lệnh đã đặt tên theo đúng quy tắc cũ (`LifelikeNames` / `BotNames`, hiệu chỉnh theo 722 người thật của hệ cũ) và
  đã **tránh trùng**: provision qua đường đăng ký nên trùng tên bị từ chối, và `LifelikeNames` đổi tên như người thật khi đụng
  (`VAN-HANH.md` "Tạo bot Tài Xỉu"). Lệnh chỉ tạo phần thiếu nên chạy lại an toàn, không đụng bot đang có. ⇒ Không cần mã mới cho
  việc đặt tên.
- **Vốn:** lệnh từng cho mọi bot cùng một số; một bàn có 3 bot cùng 200.000.000 là lộ. **Đã thêm dạng ba số (2026-10-28):**
  `create-bots 300 20000000 500000000` — vốn mỗi bot rút riêng, đều theo log, tròn nghìn, RNG mật mã (`BotGrants.Spread`). Vẫn
  một giao dịch phát xu mỗi bot, qua đúng đường đăng ký (`ProvisionBotAsync(…, grant, …)`).
- **Bù ví:** chưa làm ở bước đầu. Bot hết tiền thì không ngồi; cần thì nạp hay thu bằng đường điều chỉnh sẵn có.
- **Báo cáo:** lãi/lỗ bot theo game theo ngày, đọc từ `game.card_round_seat` của kind 2 (có `net`, `player_id`; ngày nghiệp vụ qua
  `Platform.Core/Time/BusinessCalendar.cs`). Doanh thu thật vẫn chỉ tính phế của kind 1 không phải tài khoản thử
  (`THIET-KE-BOT-CHUNG.md` §1.3).

### 4.5 Thời gian nghĩ

**Từ 2026-11-01:** cách tính và số nằm ở §4.10 (`CardBotThinking`). Phần dưới là nguyên tắc ban đầu.

- Không bao giờ 0 ms; tản ra, nghiêng về nhanh (bình phương một số ngẫu nhiên đều, như `_ke-thua`).
- Mặc định: nước bắt buộc hay hiển nhiên 0,6–1,5 s; nước khó 1,5–5 s; Mậu Binh xếp bài 15–45 s. Luôn xong trước khi hết thanh lượt
  ít nhất 2 s.
- Admin chỉnh dải theo game.
- **Thời gian nghĩ khác độ sâu suy nghĩ.** Độ sâu là ngân sách tính toán, tức sức chơi (§5). Việc tính chạy song song trong lúc
  chờ, không cộng thêm thời gian.

### 4.6 Danh sách bàn thấy bot — từ 2026-10-29: bot ngồi thật

**Yêu cầu** (chủ dự án 2026-10-28, kèm ảnh danh sách bàn Tiến Lên toàn số 0): "ở ngoài chọn bàn luôn hiện 0, vậy nếu user thấy bàn
không có người thì họ vào làm gì … không có người thì bot không chơi nhưng chọn bàn phải thấy bot".

**Bản đầu (2026-10-28 → 29, bỏ):** cmd 300 cộng vào `uC` một **con số ảo**; không bàn, không bot. Chủ dự án 2026-10-29 (kèm ảnh ô
1K "14 người"): bấm vào thì bàn trống rồi bot mới vào ⇒ người để ý biết ngay là bot; và "hiển thị nhiều mà vào có 1 người cũng lộ —
hiển thị bao nhiêu thì bot ngồi chờ sẵn bấy nhiêu" ⇒ §4.7.

**Bây giờ:** `uC` là đúng số ghế đang có người ngồi — bot ngồi chờ là người ngồi như mọi người. Không cộng gì thêm. `CardBotPresence`
giờ là **số bot director giữ ngồi ở mỗi bể** (§4.7), cùng hình dạng:

| Yếu tố | Giá trị |
|---|---|
| Đỉnh | `list_peak` (V095, mặc định 40, 0–500; ô "Bot ngồi chờ (cao điểm)" trong trang admin) lúc tối cao điểm, ở mức cược đông nhất |
| Theo mức cược | hình chuông theo thứ tự mức cược, đông nhất ở ~18% dải (Tiến Lên: 1K–2K), thưa dần về hai phía |
| Theo cỡ bàn | bàn nhỏ hơn bàn lớn nhất của game: 45% |
| Theo giờ | `BotAudience.OfDay`: 28% lúc 4–5 h sáng → 100% lúc 21–22 h, nội suy trong giờ |
| Nhấp nháy | ±15%, riêng từng bể, hai sóng sin chu kỳ 9 và 27 phút |
| Theo kho | cả đường cong nhân một hệ số để lúc cao điểm vừa kho bot trừ phần để dành (một phần mười, ít nhất 10) |

Ví dụ prod (5 game, `list_peak` 40, kho 300 ⇒ hệ số ≈ 0,2): ô Tiến Lên 1K bàn 4 ~8 người lúc 21–22 h, ~2 lúc 4–5 h; bàn Solo ~4
và ~1. Bể nào ra 0 thì không có bot ngồi chờ, ô hiện 0 — khớp. Muốn số to hơn: tạo thêm bot (`create-bots`), hệ số tự lên.

**Theo từng kiểu danh sách của client:** `PoolsWithPlayers` (Tiến Lên, Sâm) — bể có người ngồi thì có dòng; `EveryStake` (Mậu Binh,
Phỏm) — dòng mọi mức với số ngồi thật; `EveryTable` (Liêng) — mỗi bàn đang mở một dòng với số ngồi thật, mức chưa có bàn hiện 0.

**Mã:** `CardBots/CardBotPresence.cs` (`Wanted`, `AtPeak`) · `Realtime/TableTileCommand.cs` (`TablePoolsCommand`) ·
`V095_card_bot_list_peak.sql`. **Test:** `CardBotPresenceTests` (điều kiện, hình dạng, trôi ≤ 1 mỗi giây trong 3.600 giây) ·
`RoomTileTests` (cmd 300 chỉ đếm ghế, cả MessagePack và JSON).

### 4.7 Bot ngồi chờ thật + lõi bàn biết ghế máy — 2026-10-29

**Chủ dự án chốt:** hướng D (thay hướng A "mỗi bể một bot chờ, sảnh vẫn số ảo"), giữ kho 300 bot, bot chủ bàn chờ 4–9 s; phần E
(khoảng 30% lần vào thấy bot đang chơi dở gần hết) làm ngay sau D, lần deploy riêng.

**Vì sao bản đầu lộ:** số ở ô là số ảo (§4.6); bấm ô thì server ghép vào bàn đang chờ đông nhất, không có thì mở bàn mới trống
(`TableRooms.MatchAsync`); bot chỉ được gửi tới khi đã có người ngồi, sau 2–8 s.

**Cách làm:**
1. **Mỗi bể giữ đủ bot ngồi chờ** (`CardBotDirector.KeepThePools`): số của §4.6 cho lúc này, nhân hệ số kho, rồi quy về số của **bể**
   (`CardBotPresence.InPool`, 2026-11-01, §4.10; trước đó là số ở một bàn, §4.9 phần D). Thiếu ⇒ thêm 1 bot sau 0,5–4 s; thừa quá 1 ⇒ bot ngồi lâu nhất ở
   bàn không người rời; tối đa 4 bot vào và 4 bot rời mỗi giây (khởi động lấp đầy trong khoảng một phút, không dồn DB).
2. **Bàn của bể** (trước 2026-10-31: nhiều bàn, mỗi bàn một số riêng — ô cộng cả bể nên "hiện 3 mà vào thấy 1"; 2026-10-31: mỗi bể một bàn;
   từ 2026-11-01: đủ bàn cho số bot của bể, `TablesFor`, §4.10). Bot mới vào bàn của bể còn chỗ (đặt chỗ đúng bàn, `BookAsync`), không có thì mở bàn
   mới (`CreateNew`); luôn chừa chỗ cho người. Bàn Solo: mỗi bàn 1 bot.
3. **Người bấm ô** ⇒ việc ghép bàn sẵn có đưa người vào bàn của bể: bot đã ngồi đó từ trước có ngay trong ảnh chụp đầu tiên. Bot thấy
   có người thì sẵn sàng; bot chủ bàn bắt đầu như §4.2. Bàn của người được lấp thêm như cũ (`SeatABotAt`, "Bot mỗi bàn").
4. **Không có người thì không ván nào**, chốt ở **lõi bàn** (`IMachineWatch`): ghế ngồi bằng watch của bot là **ghế máy**
   (`Seat.Machine`).
   - Bàn chỉ có máy: luật "chưa sẵn sàng 60 s", "chủ bàn không bắt đầu 15 s", "một ghế 15 phút" không đếm (không ai chờ ai); luật
     ghế mất socket / im lặng vẫn chạy.
   - Đếm ngược chỉ bắt đầu khi có **người** sẵn sàng (`PersonReady`), và dừng nếu người đó rời.
   - Ván không chia nếu trong các ghế được chia không có người (`DealAsync`: `TrueForAll(seat => seat.Machine)` ⇒ "chưa ai sẵn
     sàng").
   - Bàn có người: mọi luật như cũ, cho cả ghế máy. Poker, Xì Tố, game khác không có bot ⇒ không đổi gì.
5. **Bot im lặng khi bàn chỉ còn bot** (`CardBotSeat.Alone`): không "sẵn sàng", không bắt đầu; mua chip thì vẫn mua (Liêng: ghế
   thiếu chip bị bàn mời ra sau 30 s kể cả khi không ai chờ). Không tự rời nữa: người rời thì bot ngồi lại chờ người khác.
6. **Đổi bot:** bot ở bàn không người ngồi 20–90 phút (`SitLeast`, `SitMost`) rồi nhường chỗ. Bể không còn được giữ (số = 0, công
   tắc game đóng, mức cược ra ngoài dải) ⇒ bot rời dần; game tắt ⇒ bot rời hết.
7. **Đặt chỗ đúng một bàn của mọi game** (`TableRooms.BookTableAsync`; trước chỉ game mua chip): vào bể thì bot đi theo việc ghép
   bàn và có thể vào nhầm bàn của bot thay vì bàn của người. Client game giữ tiền theo ván không bao giờ gửi 315; bể vẫn chỉ đặt
   được ở game mua chip.

**Chi phí** (prod, kho 300; số của bản nhiều bàn — bản một bàn ít bot hơn): khoảng 270 bot ngồi lúc cao điểm, khoảng 80 lúc khuya; CPU
gần 0 (không ván); mỗi lần đổi bot vài câu lệnh nhỏ (mở bàn, ghi ghế, đóng ghế) — vài chục nghìn mỗi ngày; Liêng thêm 2 giao dịch sổ
cái mỗi lần ngồi (mua chip, trả chip).

**Còn hở (nói thật):** gõ "Vào Bàn" theo số bàn của người khác thì server đóng socket như trước (chỉ vào lại bàn của chính
mình). (Người vào luôn gặp bàn đang chờ, không bao giờ giữa ván — đã lấp ở §4.8.)

**Mã:** `Tables/MachineWatch.cs` · `Tables/TableActor.Policy.cs`, `.Countdown.cs`, `.Round.cs`, `.Seats.cs` · `Tables/TableRooms.cs`
(`BookTableAsync`) · `CardBots/CardBotDirector.cs` · `CardBots/CardBotSeat.cs` · `CardBots/CardBotOwnerPatience.cs` · bot Tiến Lên,
Sâm, Phỏm (`_places` từ `Mu` của 202).
**Test:** `TableMachineSeatTests` (máy một mình không được chia dù ai bắt đầu; bàn chỉ máy không ai bị mời ra suốt 1 giờ, bàn một
máy không đóng; có người thì luật như cũ; máy sẵn sàng không đếm ngược, người sẵn sàng thì đếm và chia cả máy) ·
`TableRoomsTests.A_table_of_a_game_that_holds_per_round_is_booked_by_its_own_id…` · `CardBotTableTests` (bể một bàn, chừa chỗ; người
vào gặp đúng số bot ô đếm ngay ảnh chụp đầu rồi chơi; bot đặt đúng bàn người mở; Liêng bot chờ có chip; số bot về 0 ⇒ bể trống trong
30 s; người rời ⇒ bot ở lại, chơi tiếp) · bot Tiến Lên/Sâm/Phỏm: bàn đủ ⇒ bắt đầu ngay, còn chỗ ⇒ đợi.
**Đột biến (đều đỏ rồi khôi phục):** bỏ chốt chia ván · bỏ `PersonReady` của đếm ngược · bỏ miễn "chưa sẵn sàng" ở bàn máy · bot
vào bàn người qua bể thay vì đặt chỗ · bỏ "bot im lặng khi chỉ còn bot" · bỏ việc rời bể không còn được giữ.

**Phần E:** §4.8.

### 4.8 Ván dàn sẵn chờ người (phần E) — 2026-10-30

**Chủ dự án chốt** (2026-10-29): "khoảng 70% vào thấy bot ngồi chờ, 30% vào thấy bot đang chơi dở gần hết"; cả 5 game một lượt;
không ai vào thì giữ ván tối đa 30 phút rồi bot đánh nốt; ván chỉ có bot **không tính** vào lãi/lỗ ngày của bot (gỡ lỗ) và ô
"Hôm nay" của admin; tỉ lệ cố định 30% (không ô admin).

**Từ 2026-10-31 (§4.9 phần D):** mỗi bể chỉ còn **một bàn**, nên chính bàn đó dàn ván theo nhịp; số phút, tỉ lệ dưới đây là số mới.
**Từ 2026-11-01 (§4.10):** 5 mức cược đầu nghỉ 1–4 phút thay vì 8–25, và một bể có thể có hai bàn; tỉ lệ 30% dưới đây chỉ còn đúng với các mức khác.

**Cách chạy:**
1. **Bể thỉnh thoảng dàn một ván.** Bể bot đang ngồi chờ (§4.7), bàn từ 3 ghế (Tiến Lên 4, Sâm 5, Mậu Binh 4, Liêng 5 và 9, Phỏm 4),
   không có ván nào đang dàn — không bàn chỉ-bot nào đang chơi, không giấy phép nào còn hạn ⇒ hết quãng nghỉ (ván đầu của bể 30 s–3
   phút, sau đó **8–25 phút** kể từ lúc ván trước xong) director chọn bàn của bể: không người, ≥ 2 bot (không bot nào đang rời), còn
   chỗ (`CardBotDirector.StageRoundsAsync`). Bàn chưa đủ ⇒ chờ tới khi đủ, không tính lại quãng nghỉ. **Người vừa rời bàn ⇒ quãng
   nghỉ còn 2–6 giây**: bot còn lại chơi tiếp như người thật.
2. **Giấy phép của bàn** (`ITableStaging.StageAsync`): các ghế máy được chia **một** ván trong 1 phút (`TablePolicy.StagePermit`);
   người ngồi xuống ⇒ giấy phép mất; chia xong là hết giấy phép, ván sau cần giấy phép mới — nhịp do director quyết (bỏ quy tắc cũ
   "mỗi bàn một ván tới khi có người ngồi": một bể một bàn thì quy tắc đó làm bể đứng im). Director báo các bot của bàn
   (`CardBotSeat.Stage`, 50 s, trong hạn giấy phép): bot sẵn sàng / bắt đầu như khi có người; bot thấy có người ngồi xuống thì bỏ hạn
   đó ngay, như bàn bỏ giấy phép (người rời lại thì bot chỉ đi tiếp khi có giấy phép mới, không bắt đầu một ván bàn sẽ từ chối). Game
   đếm ngược (Mậu Binh, Liêng): giấy phép cho đếm ngược chạy với máy.
3. **Gần cuối** — đọc từ chính khung bot nhận, đúng góc nhìn người chơi (`ICardBotPlayer.NearTheEnd`):

   | Game | Gần cuối |
   |---|---|
   | Tiến Lên, Sâm | một ghế còn ≤ 3 lá (Sâm: sau khi hết hỏi "Báo Sâm?") |
   | Phỏm | nọc còn ≤ 1 lá mỗi ghế: vòng bốc cuối (sau một lần nối lại thì không biết ⇒ không giữ) |
   | Mậu Binh | mọi ghế khác đã "Xếp Xong": bot là ghế cuối |
   | Liêng | tới lượt bot, và mọi ghế khác còn trong ván đã đi ít nhất một nước: nước này có thể khép vòng cược |
   | Catte (603) | vòng 5 "trưng": lá cuối mỗi ghế còn đánh; vòng 6 là của máy (`CatteBotPlayer.NearTheEnd`). Sau một lần nối lại vẫn biết: số lá mỗi ghế đã đánh (`dCs`) nói vòng |
   | Cào Rùa (604) | mọi ghế khác đã lật đủ ba lá (đếm mã mới trong `1504` của từng ghế), bot còn lá úp: bot là ghế cuối (`CaoRuaBotPlayer.NearTheEnd`). Sau một lần nối lại thì không biết (trang không được kể ai đã lật gì) ⇒ không giữ |

4. **Giữ:** tới nước của mình, gần cuối, bàn chỉ có bot ⇒ bot giữ nước lại và xin bàn giữ đồng hồ (`ITableStaging.HoldAsync`): bàn
   kéo dài đồng hồ đang chạy thành 30 phút (`TablePolicy.StagedHold`) — đúng hợp đồng "khung được để đồng hồ chạy lâu hơn, không
   bao giờ ngắn hơn" (`ClockRequest.For`). Một lần mỗi ván; `TableGlance.Held` bật.
5. **Người vào:** bấm ô ⇒ ghép bàn (`TableDirectory.Match`) tới bàn của bể. **Khoảng 30% lần vào gặp ván đang giữ là do nhịp** — giữ 6
   phút + đánh ~1 phút trên chu kỳ nghỉ trung bình ~16 phút — chứ không còn do phép bốc (`TablePolicy.HeldJoinPercent` chỉ còn có tác
   dụng khi bể tạm có hai bàn). Người vào ngồi xem; bàn trả đồng hồ về đủ thanh từ lúc đó; bot thấy có người ⇒ đánh tiếp sau thời
   gian nghĩ; ván xong trong khoảng 10–30 s; ván sau chia cả người. Liêng: người chọn bàn trong danh sách (`EveryTable`), không qua
   ghép bàn — bàn đang giữ hiện ở đó với số người thật.
6. **Không ai vào:** bot tự thả sau **6 phút** (`CardBotSeat.HoldMost`, trước giới hạn 30 phút của bàn) và đánh nốt bằng nước của chính
   nó, không nước máy; hết quãng nghỉ bàn đó dàn ván tiếp. Chu kỳ ngắn để người vào lại vài lần trong vài phút thấy cảnh khác nhau
   (giữ 25 phút thì vào mấy lần cũng một cảnh). Đổi bot (hết 20–90 phút) và cắt bể thừa **không đụng** bàn đang chơi ván dàn — bảo bot
   ở đó rời là bắt nó thả ván. Bể về 0 hoặc tắt game ⇒ bot của cả bàn đó cũng được bảo rời: thả ngay, đánh nốt rồi rời. Host nghỉ
   (deploy) ⇒ bàn trả đồng hồ, **bot thấy bàn đã thả (`ITableStaging.IsHeld`) nên đánh nước đang giữ ngay** — không còn nước máy mỗi
   lần chuyển deploy.
7. **Tiền:** ván dàn sẵn là ván thật trong sổ (bot với bot, phế về nhà). Gỡ lỗ (`ICardDealLevers.NetsSinceAsync`) và ô "Hôm nay"
   (`CardBotAdmin.DayAsync`) chỉ tính ván có ít nhất một ghế không phải bot. Bot ở bàn người đếm số ván từ ván bắt đầu khi có người
   (`CardBotSeat.RoundsPlayed`): ván dàn sẵn không làm bot rời sớm.

**Chi phí:** tối đa một ván dàn sẵn mỗi bể từ 3 ghế; không ai vào thì mỗi bể khoảng 2,5 ván/giờ, phần lớn thời gian đứng chờ — CPU, DB
gần 0. Phế các ván này trừ vào ví bot.

**Sau soát của lead (2026-10-30, không lỗi cao/vừa; ba điểm thấp):**
- L1 — `LedgerReconciler.CardRoundOutlivesItsHostAfter` (90 phút) coi ván chạy lâu hơn là host treo và khuyên khởi động lại (huỷ
  ván). Ván dàn sẵn dài nhất theo thiết kế ~30 phút + các lượt trước / sau: `TableStagedRoundTests` buộc `StagedHold` + 30 phút ≤ 90
  phút, và `CardBotSeat.HoldMost` < `StagedHold`; ghi chú của phép đối soát nhắc ván dàn sẵn.
- L2 — công tắc game đóng: bàn không giữ ván mới (`OnHold`), và lượt kế của bàn thả ván đang giữ (`UpkeepAsync`). Phía bot, bể của
  game đóng không còn được giữ ⇒ bot được bảo rời vài con mỗi lần nhìn, bot đang giữ thả ngay ⇒ ván chơi nốt trong vài giây.
- L3 — phế ván chỉ có bot (~800 nghìn xu/ngày theo nhịp hai giờ đầu) không hiện ở đâu: chủ dự án chọn **một bảng chỉ đọc** "Ván dàn
  sẵn hôm nay" trên trang "Bot game bài" (§7.1). Không đổi đường tiền.

**Sửa kèm** (lỗi có từ D, lộ ra ở test phần E): bot chủ bàn Tiến Lên / Sâm / Phỏm đợi sau kết quả đúng thời gian **client** hiện
kết quả (5 s), trong khi bàn chỉ nhận lời bắt đầu sau cả **pha kết quả** của nó (5 s + 1,5 s; ăn trắng / ù dài hơn) ⇒ lời bắt đầu
sớm bị từ chối "bàn đang bận", log Error, rồi bắt đầu chậm thêm 3 s. Giờ bot đợi đúng pha của bàn: `TienLenClock.ResultPhase` /
`InstantWinResultPhase` (khung 252 không `fP`), `SamLocClock.ResultPhase` / `InstantWinResultPhase`, `PhomClock.ResultPhase` /
`WinResultPhase` (khung 855 `fP.pS` 6).

**Mã:** `Tables/TableActor.Staging.cs` (giấy phép, giữ, thả) · `TableActor.Round.cs` (chốt chia ván) · `.Countdown.cs` · `.Seats.cs`
(`PersonSat`) · `TableActor.cs` (`Held`, `MachinesDealt`, `Retire`) · `TableMessages.cs` (`StageRound`, `HoldRound`) ·
`TableStaging.cs` (`ITableStaging`) · `TableDirectory.cs` (`Match`) · `TableHost.cs` · `TablePolicy.cs` · `CardBots/CardBotDirector.cs`
· `CardBots/CardBotSeat.cs` · bot 5 game (`NearTheEnd`) · `CardDealLevers.NetsSinceAsync` · `CardBotAdmin.DayAsync`.
**Test:** `TableStagedRoundTests` (7: một ván mỗi giấy phép, ván sau cần giấy phép mới; giấy phép hết hạn, người lấy mất; không giấy
phép khi có người, một máy, không còn chỗ; giữ tới khi người ngồi xuống thì đủ thanh; giữ hết 30 phút thì máy đánh; không giữ cho ván
có người, sai người, sai chỗ, khi có người xem; host nghỉ thì thả; đếm ngược của máy) · `CardBotTableTests` (bể 4 ghế giữ một ván vài
phút, người tới xem bot đánh nốt < 30 s rồi chơi ván sau; không ai vào ⇒ bot tự thả sau 6 phút, không nước máy, chính bàn đó dàn tiếp
sau quãng nghỉ; host nghỉ ⇒ bot đánh nước đang giữ, không nước máy; Liêng: một ván mỗi bể, giữ 5 phút) · `NearTheEnd` 5 game · PG
`CardRecoveryNetsTests`, `CardBotAdminViewsTests`.

### 4.9 Một não "Siêu cao thủ" nhìn bài — phần F (2026-10-31, chủ dự án đổi hướng)

**Chủ dự án chốt (2026-10-31):** bỏ hẳn các tầng sức (Mới tập/Mốc) khỏi bot ngồi bàn — chỉ **một** loại não **"Siêu cao thủ"**. Não
**nhìn thấy bài thật của mọi ghế** và đánh tối ưu, nhưng còn biết **"nhả"** cho người chơi thắng một cách **tự nhiên** (giả vờ đánh hụt,
không ngớ ngẩn như hạ cấp). Mục tiêu kèm theo: **bot không bị lộ** dù người chơi thoát ra vào lại nhiều lần.

🔴 **Chính sách:** "bot nhìn bài" cố ý **vượt quy tắc 17** (§3.2 — *bot chỉ thấy góc nhìn người chơi*). Hợp lệ trong sandbox (xu ảo, admin
= người chơi duy nhất; §"Bối cảnh" 4 của CLAUDE.md, `TINH-NANG-CHO-PHEP.md`). Giữ **phần bảo mật** của rule 17: **dây vẫn trung thực** —
server KHÔNG gửi lá úp cho socket thật nào; bot đọc sự thật **trong tiến trình**.

**Nói thật về "bất bại":** chỉ nhìn bài thôi thì chưa đủ — Liêng và Mậu Binh do bài quyết định (bot nhìn bài ở bàn 2 ghế chỉ hơn công bằng
một chút), Tiến Lên hai ghế có giới hạn (tăng 10 lần nút tìm kiếm cũng chỉ giảm 2–3 điểm %). Phần còn lại do **chia bài** (cần gạt
`win_deals`, bên dưới). Số đo cuối phần này. Không có gì bảo đảm 0% tuyệt đối: người vẫn có thể thắng ván có bài tốt.

**Phần A — đường "nhìn bài".** Không đổi chữ ký seam đóng băng. Bàn dựng view từng ghế bằng chính `ITableRound.ViewOf(seat)` (trả bài của
ghế đó), gom lại và **đẩy cho riêng ghế-máy** (`IMachineWatch.SeeTruth` → `TableAudience.SeeTruth`, chỉ giao khi watch là `IMachineWatch`
— lá úp vẫn nằm trong `TableAudience`). **Thứ tự** (`TableActor.Commit`): `_round = step.Next` → `ShowTruthToMachines` → giao khung của
bước — bot đọc "tới lượt" là đã có sự thật của lượt đó. Đẩy ở chia bài, mỗi bước, và khi ghế-máy nối lại. View không dựng được ⇒ log
`TruthNotShown`, ván không hề hấn, bot đánh theo khung của nó. `CardBotSeat` xếp sự thật vào cùng hàng khung (`Incoming`); hàng đầy thì
bỏ sự thật (bot đánh theo cái đã thấy), không giết ghế. `CardBotSight` chỉ giải mã khi não cần.

**Phần B — một não mỗi game** (`SuperExpertBrain`, Mậu Binh `SuperExpertArranger`; bot không khớp được sự thật — hàng đầy, sự thật lệch
khung — thì rơi về não `skill`, V098 đặt mọi game về 3):

| Game | Cách quyết định | "Nhả" (`RoundIntent.Give`) |
|---|---|---|
| Tiến Lên, Sâm (`SightSearch`) | Alpha-beta đào sâu dần trên bài thật, hai phe: các bot cùng bàn là một phe với người; bàn không người thì mỗi ghế một mình. Bảng chuyển vị từ `ArrayPool`, tay bài là bit, lá cây mô phỏng bằng bản nhanh của Mốc, trả bằng số lá. Ngân sách là **số nút** (40.000 có người, 2.000 không người) nên vẫn thuần. Luật viết lại cho nhanh bị test ép trùng `Round` / `Settlement`. Sâm: báo chỉ khi không ai chặn nổi; nhả thì không báo | Không tìm nước đáp của người (mô phỏng bằng Mốc nhanh); giá trị = thưởng khi người thắng trừ tiền bot phải trả ⇒ người thắng, tốn ít nhất. Bot nào hết bài được thì hết (không lộ) |
| Liêng | Luật trên bài đã biết: `Extract` (biết thắng thì moi tiền), `InCompany`, `Behind` có tỉ lệ tố lừa, `AmongBots` | `Giving`: theo nhẹ rồi bỏ đúng lúc |
| Mậu Binh | Best response bằng quyết toán thật. **Bot cuối đợi người xếp xong** (`LastBot`, `LastBotWaits` 50 s) rồi đáp đúng các chi đó; các bot khác xếp theo nhịp thường | Xếp mạnh nhất mà vẫn thua, không binh lủng |
| Phỏm | Lấy mẫu chỉ trên **thứ tự nọc** (bài đã thấy), giá trị cả phe bằng quyết toán thật | `GivingMove`: không ăn, không ù khi còn đường, nhả lá người cần |
| Catte (603) | Đánh thử mọi nước hợp lệ tới hết ván trên bài thật (Mốc ở mọi ghế, nước người thỉnh thoảng ngẫu nhiên; 8 lượt thử), giá trị cả phe bằng quyết toán thật (tùng, văng, cháy át, xổ) | Nước để người thắng mà bot trả ít nhất; trong lượt thử các bot khác đánh lá mạnh nhất ở vòng 5, giữ lá yếu nhất cho vòng 6 |
| Cào Rùa (604) | Không có não: ván không hỏi ai quyết định gì — chia bài là xong, lật bài không đổi kết cục (`HOP-DONG-CAO-RUA.md` §4.5, Q8). Bot chỉ lật bài theo nhịp người | Chỉ qua chia bài (phần B2): `CaoRuaGame.Strength` là kết cục thật của ghế, kể cả các vòng rút thêm khi hoà |

**Phần B2 — "nhả" và ván thường** (`TableDealer`, nhật ký `card_deal_rigging` lever 4 và 5; thứ tự: set bài > gỡ lỗ > nhả > bias > ván thường):
- **Nhả** (lever 4, `give`): mỗi ván có người, nguồn mật mã của bàn bốc theo `GiveShare`; trúng ⇒ `DealChoice.Biased` đưa bài mạnh về người
  và **báo bot** (`_giving`, kèm sự thật). Thắng là do bài đẹp + bot "đánh hụt", không phải bot ngớ ngẩn.
- **Tự động** (`give_auto`, `GiveShare.PercentOf`): `give_percent` là phần của người hoà trong ngày; giảm tuyến tính về 0 ở +40 mức cược, tăng
  tới ×2,5 ở −200 mức cược; +5 điểm mỗi ván thua liên tiếp từ ván thứ ba (tối đa +30); trần 90%. Đọc net lỗi ⇒ không nhả, bot đánh để thắng.
- **Ván thường** (lever 5, `win`, `win_deals`): ván đầu tiên có tay mạnh nhất không ở ghế người (`DealChoice.TopNotAmong`): bài người vẫn
  ngẫu nhiên như thường, chỉ tay mạnh nhất bàn đi nơi khác.
- **Mặc định V098:** `give_percent` 25, `give_auto` bật, `win_deals` bật. Admin: "Bot game bài" → "Nhả cho người".

**Phần C — bỏ tầng sức:** trang admin bỏ cột "Sức chơi"; `skill` còn trong DB/DTO chỉ để gọi tên não dự phòng.

**Phần D — không lộ bot** (mục 1, 2 đã thay bằng §4.10: số bot theo bể, một ô được cộng hai bàn):
1. **Con số thành thật:** **mỗi bể một bàn** (§4.7) nên ô sảnh = đúng số người ngồi cùng. Trước đó ô cộng cả bể (TL/Sâm:
   `TableListView.ts`, `userCount` = tổng `uC`) mà người vào một bàn ⇒ "hiện 3 vào thấy 1". Bàn thứ hai xuất hiện (người tự mở rồi rời) ⇒
   nhường cho bàn đông nhất (`SecondTablesGiveWay`); người đang ngồi trong bể thì bể không mở thêm bàn.
2. **Số bot đổi tự nhiên:** `CardBotPresence.AtOneTable`: 0 khi giờ đó hỏi dưới nửa bot, còn lại 1 → `min(số ghế − 1, 4)`, trôi theo sin một giờ, mỗi bể một pha.
   Ít bot hơn nhiều (chủ dự án: "game không cần quá nhiều bot"). Bàn 2 ghế luôn 1 bot; mức cược xa vùng đông không có bot.
3. **Vào giữa ván rẻ và dễ gặp:** §4.8 (chu kỳ ngắn, ~30% theo thời gian ở bàn từ 3 ghế có ≥ 2 bot). **Bàn 2 ghế và bàn đang 1 bot thì không
   có cảnh này** — chỉ có bot chờ, đúng như chủ dự án chấp nhận.
4. **Người rời ⇒ bot chơi tiếp:** 2–6 s sau khi người rời, các bot còn lại được phép chơi ván của chúng; quay lại thấy họ đang đánh.
5. **Nhịp người:** giữ nguyên (§4.5).

**Số đo đầu–cuối** (Tiến Lên, Sâm: số mới sau đợt 1 ở §4.10; 2026-10-31, bàn thật + cần gạt thật + não thật + khung thật, 60 ván mỗi ô; "người" là não Mốc; `%` người thắng, ngoặc là
lãi/lỗ của người tính bằng mức cược mỗi ván; 0 nước máy, bài mạnh nhất về bot 100% số ván thường):

| Bàn | Không nhả (`win_deals` bật) | Nhả 25% | Nhả 100% |
|---|---|---|---|
| Tiến Lên 2 ghế | 12% (−7,7) | 22% (−8,4) | 95% (+1,1) |
| Tiến Lên 4 ghế | 3% (−14,8) | 25% (−10,4) | 65% (+5,0) |
| Sâm 2 ghế | 13% (−7,6) | 43% (−5,0) — bốc trúng 22/60 | 100% (+2,9) |
| Sâm 5 ghế | 0% (−14,7) | 15% (−11,0) | 78% (+8,0) |
| Liêng 5 ghế | 0% (−2,8) | 25% (−0,4) | 100% (+5,7) |
| Mậu Binh 4 ghế | 17% (−8,4) | 35% (−4,9) | 98% (+9,4) |
| Phỏm 4 ghế | 2–5% (−3,3) | 30% (−1,2) | 98% (+6,6) |

Đọc số: tỉ lệ thắng của người bám sát mức nhả, nhưng **ván nhả thắng ít, ván thường thua đậm** ⇒ người vẫn lỗ ở mức nhả 25%; `give_auto` nâng
phần nhả khi lỗ sâu. Không kèm `win_deals` (chỉ não nhìn bài), đo trên sàn luật: người (Cao thủ) thắng Tiến Lên 2 ghế 32%, Liêng 2 ghế 47%.

**Lỗi cũ bắt được nhờ phép đo:** ghế Phỏm đã hạ và đánh lá cuối còn **0 lá** trong khi ghế khác còn chơi ⇒ khung nối lại đòi ≥ 1 lá nên ném lỗi
— mọi lần đẩy sự thật tới hết ván đều hỏng, và **người chơi nối lại đúng lúc đó cũng dính**. Sửa: `cs` được rỗng (client chỉ bớt lá cho
khớp: `AlonePhomFullScreenGameView.ts:1005-1012`). Kèm: ghế 0 lá có lượt lại khi lá vừa đánh bị ăn; bot từng không đi nước đó nên thành nước máy
(~1/200 ván) ⇒ `PhomBotPlayer.Want` bỏ chốt "tay rỗng".

**Mã:** `Tables/MachineWatch.cs`, `TableAudience.cs`, `TableActor.Round.cs`, `TableActor.Seats.cs`, `TableActor.Staging.cs`, `TableDealer.cs`,
`GiveShare.cs`, `DealLevers.cs`, `TableStaging.cs`, `TableDirectory.cs` · `CardBots/CardBotSight.cs`, `CardBotSeat.cs`, `CardBotDirector.cs`,
`CardBotPresence.cs` · `Games.*/SuperExpertBrain.cs`, `Games.TienLen|SamLoc/SightSearch.cs`, `Games.MauBinh/SuperExpertArranger.cs` · bot 5 game
(`See`, `TableOf` / `HandsOf` / `OthersOf`) · `Persistence/Sql/V098_card_bot_give.sql` · admin `AdminCardBotEndpoints.cs`, `web/src/CardBots.tsx`,
`CardDeal.tsx`.
**Test:** `TableGodViewTests` · `CardBotSightTableTests` (5 game không đánh mù; bot cuối Mậu Binh đáp sau người; cần gạt nhả tới được bot và người
thắng; ván thường bài mạnh nhất về bot) · `SightSearchTests` Tiến Lên, Sâm (luật viết lại trùng luật thật; sàn đấu) · `SuperExpertBrainTests`
Liêng, Phỏm · `SuperExpertArrangerTests` · `GiveShareTests` · `TableDealerTests`, `DealLeversTests` · `CardBotPresenceTests` · `CardBotTableTests`
(một bàn, bot chơi tiếp khi người rời, bàn thứ hai giải tán, host nghỉ không nước máy) · `TableStagedRoundTests` · PG `CardDealLeversTests`.

### 4.10 Bot đánh như người, số bot có vào có ra (đợt 1) — 2026-11-01

**Chủ dự án (2026-11-01, sau khi chơi thử Tiến Lên):** bàn nhỏ 100, 500, 2K, 5K "khoảng 2-3 bot, thỉnh thoảng lên 5-6 bot, có vào có ra", không phải
"room nào cũng có 1 bot"; "khi mới chia bài bắt đầu ván, chưa gì bot đã đánh liền"; "bot nhìn bài nhưng hành vi tâm lý phải giống con người": chạy bài
lẻ, bài nhớp trước, nhỏ trước lớn sau, cân nhắc có nên bắt, lúc cần mới xé sảnh. "Mọi game khác cũng tương tự".

**Đã chốt:**
- **Theo đợt:** đợt 1 gồm nhịp nghĩ và số bot cả 5 game, não người Tiến Lên, Sâm. Đợt 2 (Phỏm, Liêng, Mậu Binh) làm sau khi chủ dự án chơi đợt 1 và nhận xét.
- **Một ô được cộng hai bàn:** 5–6 bot ở bàn 4 ghế là hai bàn. Ô hiện tổng, vào một bàn thấy phần của bàn đó.
- **Giữ ván thắng:** bot chọn nước người nhất trong các nước còn giữ được điều nó muốn của ván; mọi nước tự nhiên đều thua thì dùng nước tối ưu.

**Thay phần cũ:** thay "mỗi bể một bàn" (§4.7 mục 1–2, §4.9 phần D mục 1–2) và `AtOneTable`. §4.5 chỉ còn là nguyên tắc, số ở đây.

#### Nhịp nghĩ (`CardBotThinking`, 5 game)

- **Nước đầu ván:** không sớm hơn `chia + hoạt cảnh chia của game + nhìn bài + thời gian nghĩ`. Nhìn bài 0,8–2,5 s × tempo. Hoạt cảnh chia: `ICardBotGame.DealAnimation`.
- **Theo độ khó của nước** (`CardBotEffort`), tính trên dải admin "Thời gian nghĩ", phần lớn ở đầu nhanh (bình phương một số đều):

  | Độ khó | Phần của dải | Tiến Lên, Sâm | Liêng | Phỏm |
  |---|---|---|---|---|
  | `Nothing` | 0–20% | bỏ lượt khi không có nước nào | | bốc khi không ăn được |
  | `Easy` | 5–40% | hết bài, chỉ có một nước, còn ít lá; Sâm: không báo | xem | gửi, báo ù |
  | `Usual` | 15–65% | còn lại | theo, úp | ăn, hạ, đánh; bốc khi ăn được |
  | `Hard` | 35–100% | bỏ lượt dù có nước, 2 hoặc hàng trên bàn, dẫn với tay dài (Tiến Lên ≥ 9, Sâm ≥ 7); Sâm: báo | tố | đánh khi tay ≥ 9 lá |

- **Đánh nhiều lá:** cộng 120–280 ms mỗi lá từ lá thứ hai. **Thỉnh thoảng lâu:** 5% quyết định (trừ `Nothing`) thêm 2–6 s.
- **Mỗi bot một tempo** 0,75–1,35 theo id: giữ qua mọi bàn, mọi host. Xếp bài Mậu Binh: dải admin × tempo.
- **Kẹp:** không dưới mức thấp của admin, không quá `MostThink` của game.
- **Không quá đồng hồ của bàn:** nước đầu muộn nhất = hoạt cảnh + nhìn bài + `MostThink`. Tiến Lên, Phỏm 17,9 s, lượt đầu 23,5 s. Mậu Binh 55,9 s, thanh 60 s. Liêng không có nước trong pha nặn bài.
- **Sâm có đồng hồ riêng:** hỏi "Báo Sâm?" hết sau 12,3 s từ lúc chia, ngắn hơn cả nước đầu muộn nhất, nên câu trả lời mang hạn `CardBotIntent.Latest` = `SamLocClock.LatestAnswer` (10,3 s, thanh còn 1 s). Trả lời trễ thì bàn đi tiếp và bot mất quyền báo.
- **Phỏm: một đồng hồ cho cả lượt** (21 s cho bốc hoặc ăn, hạ, gửi, đánh; `ClockRequest.Keep`). Các bước cộng lại có thể quá đồng hồ nên mỗi bước mang hạn `Latest` = đầu lượt + 17 s (`MostOfATurn`): gần hết thanh thì bot làm nốt ngay, như người vội lúc sắp hết giờ. Đo ở dải nghĩ cố định 5 s, trước khi có hạn này: 14 nước máy trong 20 ván. Lượt được giữ cho người (§4.8) có đồng hồ mới khi hết giữ, nên hạn tính lại từ đó (`ICardBotPlayer.ClockRenewed`).

#### Số bot, có vào có ra (`CardBotPresence.InPool`)

Vẫn là hàm thuần của thời gian và bể: mọi host muốn cùng một số, không bốc thăm.

| Bể (theo thứ tự mức cược của game) | Thường | Lúc đông |
|---|---|---|
| 5 mức đầu (Tiến Lên 100–5K, `CheapStakes`) | 2–3 | +3 trong khoảng 20% thời gian (nhịp 67 phút): 5–6 |
| 3 mức kế | 1–2 | không |
| Còn lại | 1, thỉnh thoảng 2 | không |

- **Trôi:** hai sóng riêng từng bể, chu kỳ 13 phút và 5,3 phút. **Giờ khuya:** nhân `0,55 + 0,45 × OfDay`, kẹp ít nhất 1.
- **Vẫn về 0** khi đường cong cũ (`Wanted`, §4.6) dưới nửa bot: mức cược xa vùng đông, kho bot không đủ.
- **Bàn:** mỗi bàn tối đa `MostAt` = min(số ghế − 1, 4) bot, luôn chừa chỗ cho người. Bể cần `TablesFor` = ⌈bot / `MostAt`⌉ bàn. Bàn thừa không đang chơi thì rời (`SpareTablesGiveWay`).
- **Đổi bot nhanh hơn ở bàn rẻ:** ngồi 5–25 phút (mức khác 20–90 phút).
- **Ván dở dễ gặp hơn ở bàn rẻ:** nghỉ giữa hai ván dàn 1–4 phút (mức khác 8–25 phút). Vẫn cần bàn từ 3 ghế, ≥ 2 bot.
- **Giới hạn của tab Solo:** bàn 2 ghế có hai bot là đầy, nên mỗi bot một bàn và **không có ván dở ở Solo**. Ô Solo hiện 3 nghĩa là ba bàn, mỗi bàn một bot.

#### Não người: người trước, nhìn bài sau (Tiến Lên, Sâm)

1. **Đề xuất** (`HumanPlay.Propose`): chỉ dùng thứ người thấy (bài mình, bài trên bàn, số lá các ghế). Trả tối đa 3 nước, tự nhiên nhất trước. Lúc dẫn: bài lẻ, thấp trước; ưu tiên lá thấp nhất; không xé bộ khi không cần; sảnh dài, 2, hàng để về sau. Lúc bắt: rẻ thì bắt, 2 đè lá thấp thì không, chặt khi đáng; có ghế sắp hết thì xé bộ, chi 2. Tay ngắn thì chạy bộ dài.
2. **Phủ quyết** (`SightSearch.Chosen`): đi từ nước đầu, chạy tìm kiếm trên bài thật. Nước nào không làm mất điều bot muốn của ván thì đánh. Không nước nào qua được thì dùng nước của tìm kiếm.
3. **Cá tính** (`PlayStyle`, theo id): `Whim` (độ tuỳ hứng), `LikesRuns` (thích sảnh), `Holds` (hay giữ bài). Thêm chút ngẫu nhiên (`Wander`), nên cùng tay bài không phải lúc nào cũng cùng nước.
4. **Nhả vẫn phải nhẹ:** nước tự nhiên không được tốn quá 4 lá so với đường rẻ nhất tìm được (`GiveSlack`, `GoodEnough`). Không có mức này, người lấy +24,5 mức cược mỗi ván nhả ở Tiến Lên 4 ghế và +46,9 ở Sâm 5 ghế, gấp 5 lần bản trước. `RunsAhead` chặn nước làm bot còn ít lá hơn hoặc bằng người ít lá nhất, nếu không bot đánh tự nhiên lại về trước người yếu.
5. **Ván chỉ có bot:** đánh luôn nước đầu, không tìm kiếm: rẻ hơn trước. Sâm đã có người báo: tìm kiếm trả lời như cũ.

**Số đo, trên luật thật** (200 ván mỗi dòng "người + phủ quyết", 100 ván mỗi dòng "chỉ tìm kiếm"; không cần gạt, bài chia ngẫu nhiên; "người" là não Mốc, ngồi xoay vòng. "Dẫn sớm" là khi còn 10+ lá ở Tiến Lên, 7+ lá ở Sâm; "2 khi còn nhiều bài" là khi còn 5+ lá ở Tiến Lên, 4+ lá ở Sâm):

| Bàn | Não | Người thắng | Mức mỗi ván | Dẫn sớm bằng lẻ | Dẫn sớm bằng sảnh | Giữ lá thấp nhất khi dẫn sớm | Bỏ lượt dù có nước | 2 khi còn nhiều bài |
|---|---|---|---|---|---|---|---|---|
| Tiến Lên 4 ghế | chỉ tìm kiếm | 8% | −11,4 | 25–27% | ~39% (5+: 12%) | 26–33% | 22% | 18–19% |
| Tiến Lên 4 ghế | người + phủ quyết | 3,5% | −4,2 | 68% | 16% (5+: 0%) | 65% | 41% | 15% |
| Tiến Lên 2 ghế | chỉ tìm kiếm | 33% | −4,8 | | | | | |
| Tiến Lên 2 ghế | người + phủ quyết | 28% | −2,8 | 52% | 24% (5+: 5%) | 67% | 25% | 13% |
| Sâm 5 ghế | chỉ tìm kiếm | 3% | −13,7 | 33% | 36% (5+: 5%) | 36% | 23% | 20% |
| Sâm 5 ghế | người + phủ quyết | 4,5% | −4,9 | 67% | 19% (5+: 2%) | 65% | 43% | 15% |
| Sâm 2 ghế | chỉ tìm kiếm | 32% | −5,1 | 23% | 39% (5+: 12%) | 20% | 2% | 14% |
| Sâm 2 ghế | người + phủ quyết | 37,5% | −1,7 | 49% | 29% (5+: 7%) | 64% | 25% | 14% |

Ở Tiến Lên 4 ghế, 93,9% quyết định là nước đầu tiên của đề xuất, 4,9% là nước đề xuất khác, 1,2% là nước của tìm kiếm (2 ghế: 78,8 / 17,2 / 4,0%).

**Chưa đạt mục tiêu đã nói:** 2 khi còn nhiều bài đặt ≤ 6%, đo được 13–15%: gần như toàn bộ là nước đề xuất qua được phủ quyết. Giữ lá thấp nhất đặt ≥ 70%, đo được 64–67%.

**Số đo đầu–cuối** (bàn thật + cần gạt thật + não thật + khung thật, 60 ván mỗi ô, sai số khoảng ±10 điểm; người là não Mốc; `%` người thắng, ngoặc là lãi/lỗ của người bằng mức cược mỗi ván; 0 nước máy, 0 dòng Error ở mọi ô, bài mạnh nhất về bot 100% số ván thường):

| Bàn | Không nhả (`win_deals` bật) | Nhả 25% | Nhả 100% | Trước đợt 1 (không nhả · 25% · 100%, §4.9) |
|---|---|---|---|---|
| Tiến Lên 2 ghế | 17% (−2,4) | 25% (−2,3) | 87% (+2,5) | 12% (−7,7) · 22% (−8,4) · 95% (+1,1) |
| Tiến Lên 4 ghế | 2% (−3,6) | 13% (−2,1) | 80% (+7,4) | 3% (−14,8) · 25% (−10,4) · 65% (+5,0) |
| Sâm 2 ghế | 8% (−4,9) | 25% (−4,9) | 93% (+3,1) | 13% (−7,6) · 43% (−5,0) · 100% (+2,9) |
| Sâm 5 ghế | 5% (−9,0) | 20% (−1,0) | 65% (+5,8) | 0% (−14,7) · 15% (−11,0) · 78% (+8,0) |

**Đánh đổi:** tỉ lệ thắng của người gần như không đổi, nhưng **bot lấy ít tiền hơn hẳn mỗi ván** (Tiến Lên 4 ghế −14,8 → −3,6): bot thắng khi người còn ít lá hơn, không còn đè cho kẹt nhiều bài. Ở mức nhả 25%, người vẫn lỗ nhưng nhẹ hơn nhiều. Liêng, Mậu Binh, Phỏm chưa đổi não nên số §4.9 vẫn đúng.

#### Sửa kèm: bot xin bắt đầu sau khi giấy phép đã hết

Ván dàn thắng ngay lúc chia (khoảng 1/100) tiêu giấy phép của bàn mà không bot nào từng `InRound`, nên hạn `_stagedUntil` của bot vẫn mở và bot chủ bàn xin bắt đầu lại ⇒ bàn từ chối "Chưa có người chơi nào sẵn sàng" mỗi 3 s. Prod: 10 dòng Error trong 4 giờ, test đỏ 2/84. Bot giờ hỏi chính bàn (`ITableStaging.IsPermitted`, đọc `TableGlance.StagePermit`, không chờ). `OnStage` đăng lại ảnh nhanh trước khi trả lời để bot đọc thấy ngay.

**Mã:** `CardBots/CardBotThinking.cs`, `CardBotGame.cs`, `CardBotSeat.cs`, `CardBotPresence.cs`, `CardBotDirector.cs` · `Tables/TableActor.cs`, `TableActor.Staging.cs`, `TableStaging.cs`, `TableDirectory.cs`, `TableHost.cs` · bot 5 game, `Games/SamLoc/SamLocClock.cs` · `Games.TienLen|SamLoc/HumanPlay.cs`, `SightSearch.cs`, `SuperExpertBrain.cs`.
**Test:** `CardBotThinkingTests` · `CardBotPresenceTests` · `CardBotTableTests` (`No_bot_moves_before_a_page_has_shown_the_deal`, `The_slowest_bot_answers_bao_sam…`, `A_phom_turn_of_several_steps…`, `A_phom_turn_held_for_a_person…`, `Bots_whose_table_has_no_permit_left…`, `A_pool_of_five_bots_takes_two_tables…`, `At_tables_of_two_each_bot_waits…`) · `PhomBotPlayerTests` (`The_steps_of_a_turn_share_a_latest…`) · `TableStagedRoundTests` · `HumanPlayTests` Tiến Lên, Sâm (`A_round_given_away_goes_softly…`) · `SightSearchTests`.
**Đột biến (23, đều đỏ rồi khôi phục):** bỏ chờ hoạt cảnh · mọi nước cùng thời gian · không tempo riêng · hạn trả lời Sâm không được giữ · câu trả lời không đặt hạn · lượt Phỏm không có hạn · lượt mới giữ mốc của lượt trước · nước đã giữ mang hạn cũ · phần còn lại của lượt đã giữ theo đồng hồ cũ · bể không có bàn thứ hai · không lúc đông · bàn rẻ như bàn đắt · bàn thừa ở lại · bot chỉ theo lời director · ảnh nhanh báo giấy phép đã tiêu vẫn còn · không giới hạn chi phí nước nhả · bot chạy trước người khi nhả · Tiến Lên: bỏ phủ quyết, dùng nước của tìm kiếm, lá thấp không được ưu tiên, bỏ lượt như thường khi có người sắp hết · Sâm: bỏ phủ quyết, quên giữ cửa.

**Đợt 2 (chưa làm), chỗ lộ đọc từ mã:** Liêng `Behind` luôn úp khi bị tố, `Extract` luôn tố trước · Phỏm `Candidates` tránh mọi lá người ăn được · Mậu Binh `LastBot` luôn đáp sau người, cách xếp theo best response có thể không tự nhiên.

## 5. Não "cao thủ" từng game

### 5.0 Cách chung

- **Lấy mẫu thế giới (PIMC).** Bài úp nên bot không biết bài đối thủ. Nó rút S cách chia các lá chưa thấy cho đối thủ sao cho khớp
  mọi điều đã công khai: số lá mỗi người, lá đã đánh/ăn/hạ, ai bỏ lượt trước bộ nào (làm trọng số mềm).
- **Chấm từng nước.** Với mỗi nước ứng viên (lọc còn K nước hợp lý), cho cả bàn đánh tiếp tới hết ván bằng não mốc. Chấm bằng hàm
  quyết toán THẬT của game, kể cả phạt thối, cóng, đền. Bot chọn nước có kỳ vọng tiền cao nhất. Đây đúng là hướng `_ke-thua` kết
  luận phải đi tiếp.
- **Ngân sách:** tính bằng số mẫu × số nước, không theo đồng hồ, để não vẫn là hàm thuần. Cỡ 100–300 ms CPU mỗi quyết định.
- **Ba não mỗi game:** ngẫu nhiên-hợp lệ (sàn tham chiếu), mốc (viết tay), cao thủ (mô phỏng/kỳ vọng). Ô "Sức chơi" trong admin
  chọn một (§10 câu 3).

### 5.1 Tiến Lên (gid 1, 2001, 3001)

- **Mốc:** logic `_ke-thua`: ít lượt nhất, dẫn bài rác, chặn người còn 1 lá khi còn 2 người, giữ heo và hàng để chặt.
- **Cao thủ:** mốc + lấy mẫu thế giới, đếm bài, suy luận từ bỏ lượt. Tính cả tiền thối heo/hàng, cóng, chặt chồng.

**Đã làm (2026-10-29) — Cao thủ Tiến Lên** (`Games.TienLen/ExpertBrain.cs`; bước 3 của §9):

| Phần | Cách làm |
|---|---|
| Nước ứng viên | Nước của Mốc, bỏ lượt (khi theo), rồi các bộ để lại ít lượt nhất, lá yếu trước — tối đa **6** |
| Lấy mẫu | **16** cách chia các lá chưa thấy (`SeatMemory.Unseen`) cho đối thủ, đúng số lá mỗi người, mọi cách đều như nhau |
| Chấm | Mỗi nước × mỗi cách chia: dựng lại ván (`RoundState`: tay mình, tay mẫu, ai đã bỏ lượt, bộ trên bàn và người đánh nó), cả bàn đánh tiếp bằng Mốc tới hết ván qua CHÍNH `Round.Apply`, trả bằng CHÍNH `CardCountSettlement.Settle` (thối, cóng, chặt, đút 3 bích). Chọn tổng lớn nhất; hoà thì nước của Mốc |
| Ra ngay | Nước hết bài thì đánh luôn |
| Vào lại ván | Ghế không biết ai đánh bộ trên bàn ⇒ không dựng lại được vòng ⇒ nước của Mốc |
| Ngân sách | Số đếm (16 × 6), không theo đồng hồ — não vẫn là hàm thuần |

- **Sàn đấu** (`Games.TienLen.Tests/BotBrainTests`, 120 ván mỗi cỡ bàn, cùng bộ bài cho mọi ghế xoay vòng): bàn 2 Cao thủ thắng 67/120,
  **+2.833 ± 905** xu/ván ở cược 1.000; bàn 4 thắng 41/120 (chia đều là 25 %), **+6.283 ± 1.780** — cả hai quá 3 sai số chuẩn.
  Thời gian một quyết định (bản Release, máy viết mã): p50 1–2 ms, **p99 60–125 ms**, max 150 ms.
- **Chỗ khác thiết kế:** (1) chưa suy luận từ bỏ lượt (mọi cách chia như nhau) — đã hơn Mốc rõ; (2) đo sức trên luật thuần với ĐÚNG
  `SeatMemory` mà bộ đọc khung dựng (cùng các trường), còn đường đi thật (khung dây → `TienLenBotPlayer` → não) được kiểm ở
  `CardBotTableTests` bàn Tiến Lên mức Cao thủ — không dựng sàn đấu thứ hai ở tầng host; (3) các lần chặt trước quyết định bị bỏ
  khỏi ván mô phỏng: mỗi lần chặt là một khoản nợ riêng, cộng như nhau cho mọi nước.

**Đã làm (2026-12-18) — mỗi bản một luật: Đếm Lá 2001, Miền Nam 3001** (gói "bot Tiến Lên 2001/3001", nhánh `bots/genb-tienlen`):

- **Luật của bàn:** `TienLenBotGame(gid)` — một cho mỗi bản (1, 2001, 3001) — đưa mọi não `TienLenVariants.Of(gid).OtherRounds`
  (ván mở bàn chỉ khác ở ăn trắng, não không đọc). `BrainRules` cũ (luật riêng của não, chỉ đúng Sunwin) **đã xoá**: gid 1 đi qua luật
  `LightBombsRules` và không đổi một nước — `LightBombsBrainDecisionsTests` ghim 2.534 quyết định của cả bốn não (băm SHA-256 đo trên
  `f3d795c31`, trước khi đổi).
- **Dẫn bài:** một chỗ `TienLenRules.MayLead` (bàn tính nước, `HandAnalysis`, `Round` cùng dùng): 3001 không cho dẫn bốn đôi thông.
- **Mốc, Mới tập, Cao thủ:** nhận luật của bàn. Cao thủ đánh tiếp ván mẫu bằng `Round` thật — 3001 đi tới khi đủ hạng, có cóng và
  ghế đã ra (`SeatMemory.Placed`, `FirstPlacePlay`) — và quyết toán bằng `TienLenSettlement` của bản. 3001 lấy mẫu **64** cách chia
  (`ExpertBrain.PlacesDeals`; 1 và 2001 giữ 16): với 16, Cao thủ 3001 không hơn Mốc rõ (+12 ± 121 xu/ván ở bàn 2).
- **Siêu cao thủ** (`SightSearch`): giá chặt theo luật của bàn (2001 hàng nặng: ba đôi thông 14, tứ quý 14, bốn đôi thông 18) và chặt
  chồng đúng luật — 2001 người chặt cuối trả cả chuỗi (`LastChopper`, `TableSight.OnTableChain`), Sunwin mỗi lần chặt
  một khoản (`EachChopper`). Chỉ chơi bàn trả theo số lá (`SuperExpertBrain.Plays`): **1 và 2001. 3001 không có Siêu cao thủ**: bot
  3001 đánh bằng não ghế (Mốc / Cao thủ) trên luật thật; **ở 3001 "nhả" / "thắng" chỉ đi qua chia bài** (`give` / `win_deals`, §4.9;
  lead chốt Q1 = A, 18/12). Dạy `SightSearch` "đi tới đủ hạng" là gói riêng, chỉ khi chủ dự án muốn.
- **Bộ đọc khung** (`TienLenBotPlayer`): tin `nR` của 3001 (lượt tự do sau mỗi 251, kể cả khi không phải "mọi người khác bỏ lượt"),
  đọc `gS` 4 và `re` true của dây đời B, ghi thứ tự ghế ra và chuỗi chặt.
- **Sàn đấu 3001** (120 ván lặp bài, cược 1.000): Cao thủ hơn Mốc **+329 ± 137** xu/ván ở bàn 2, **+383 ± 133** ở bàn 4. Một quyết
  định ở bàn 4 (bản Debug): p99 2,0 s, max 3,4 s. `VersionBrainsTests` chạy 10.020 quyết định của mọi não ở 2001 và 3001, 0 nước luật từ
  chối (172 sau khi có ghế ra, 51 bên ghế cóng) — cả tệp khoảng 6 phút ở Debug.
- **Chỗ gần đúng:** (1) Cao thủ không mang các mắt trước của chuỗi chặt `LastChopper` vào ván mẫu (như "chỗ khác thiết kế" (3) ở trên);
  (2) vào lại ván (`re`) thì ghế không biết thứ tự các hạng đã có và hạng nhất ra bằng gì: coi như không phải 3♠ lẻ.

### 5.2 Sâm Lốc (gid 2)

- Như Tiến Lên.
- **Báo Sâm?** Ước xác suất đánh hết mà không ai chặn, mô phỏng đối thủ cố chặn. Báo khi kỳ vọng dương, tính bằng tiền ăn Sâm và
  tiền đền khi bị bắt theo luật đã chốt.
- **Có người báo Sâm** ⇒ ưu tiên chặn. Luật giữ cửa (báo 1) đi theo luật bàn.

**Đã làm (2026-10-28) — bot Mốc của Sâm** (`Games.SamLoc`: `HandAnalysis`, `SeatMemory`, `SamOdds`, `BaselineBrain`,
`NoviceBrain`; host: `Games/SamLoc/SamLocBotPlayer.cs`, `SamLocBotGame.cs`):

| Việc | Cách Mốc làm |
|---|---|
| Báo Sâm | Chỉ xét tay ≤ 3 nước (`SamOdds.MostPlays`). Chia 300 lần các lá chưa thấy cho các nhà khác (10 lá mỗi nhà, nguồn mật mã); một cách chia tay "qua" khi không nhà nào chặn được nước nào trừ nước cuối (ván hết ngay khi lá cuối xuống). Báo khi ≥ 70% lần chia qua (`DeclareOdds`) — ăn 20 lá mỗi nhà, mất bằng ấy, và tay mạnh thế không báo cũng thường thắng |
| Mình báo | Dẫn theo cách chia qua nhiều nhất, nước dễ bị chặn nhất để cuối |
| Nhà khác báo | Chặn ngay bằng nước rẻ nhất chặn được (chặn = thắng 20 lá mỗi nhà từ người báo) |
| Về bằng 2 | Không về bằng nước có lá 2, trừ khi giữ lại còn đắt hơn (15 × số nhà khác < số lá + 10 × số lá 2) |
| Gần cuối | Tay ≤ 2 nước và có lá 2: đánh lá 2 trước, để còn nước khác mà về |
| Báo 1 (nhà kế còn 1 lá) | Dẫn bộ nhiều lá; chỉ có lá lẻ thì dẫn lá cao nhất; lá lẻ trên bàn mà chặn được thì chặn bằng lá cao nhất |
| Chặt 2 | Tứ quý chặt lá 2, hai tứ quý chặt đôi 2: chặt ngay |
| Giữ 2 và tứ quý | Khi tay > 4 lá và chưa ai ≤ 4 lá; sau đó tiêu (thối 2 mất 10 lá mỗi lá) |
| Cóng | Chưa đánh lá nào mà có nhà ≤ 4 lá ⇒ đánh nước rẻ nhất được phép |

- **Câu trả lời "Báo Sâm?"**: sau 1 s nhìn bài (client hiện nút ở 1,42 s), đi nhịp **nước đi** (thời gian nghĩ admin), không nhịp
  lời: bot đang rời bàn vẫn trả lời, vì đó là một phần của ván. Câu trả lời bị từ chối (nhà khác báo trước, hoặc pha hỏi đã đóng)
  không phải lỗi của bot ⇒ không ghi Error.
- **Sàn đấu** (`Games.SamLoc.Tests/BotBrainTests`, 300 ván qua `Round` + quyết toán thật, có pha hỏi Báo Sâm): bàn 5 — Mốc thắng
  179/300, mỗi Mới tập 20–37, Mốc +16.187 xu/ván ở cược 1.000; bàn 2 — 267/300, +5.823 xu/ván. Mốc báo 4 lần mỗi lượt chạy, cả 4
  đều ăn.
- **Cao thủ** (lấy mẫu thế giới + mô phỏng nước đi) còn lại; "Cao thủ" tạm đánh như Mốc.

**Đã làm (2026-10-29) — Cao thủ Sâm** (`Games.SamLoc/ExpertBrain.cs`; bước 4 của §9): khuôn Cao thủ Tiến Lên (§5.1 "Đã làm")
— nước của Mốc + bỏ lượt + các bộ ít lượt nhất (tối đa 6), mỗi nước trên 16 cách chia lá chưa thấy, dựng lại ván
(`SamLocRoundState`, pha đánh, không ai báo, người giữ cửa chưa lỗi), cả bàn đánh tiếp bằng Mốc qua CHÍNH `Round.Apply`, trả bằng
CHÍNH `Settlement.Settle` (thối 2, về bằng 2, cóng, Báo 1, chặt 2). Chỉ lấy mẫu ở ván **không ai báo sâm**:
- **Báo Sâm?** như Mốc (`SamOdds`, 300 lần chia).
- **Mình báo** ⇒ kế hoạch của Mốc.
- **Nhà khác báo** ⇒ mọi bộ trên bàn là của người báo, chặn được là ván hết và người báo đền ⇒ như Mốc: chặn ngay.
- **Vào lại ván** không biết ai đánh bộ trên bàn ⇒ nước của Mốc.

Sàn đấu (150 ván mỗi cỡ bàn, cùng bộ bài cho mọi vòng xoay ghế, cược 1.000): bàn 2 **+3.347 ± 850** xu/ván (thắng 81/150); bàn 5
**+5.380 ± 1.847** (thắng 40/150, chia đều là 30). Release p99 28–29 ms một quyết định (tay 10 lá nhẹ hơn Tiến Lên). Đột biến "Cao
thủ = Mốc" ⇒ sàn đấu đỏ ở cả hai cỡ bàn.

### 5.3 Mậu Binh (gid 4)

- Duyệt mọi cách xếp hợp lệ (≤ 72.072) và lọc nhanh. Rồi chấm kỳ vọng tiền trước S tay đối thủ rút ngẫu nhiên (mỗi tay xếp bằng bộ
  xếp mốc), bằng quyết toán thật: thưởng chi, sập hầm, sập làng, binh lủng, tới trắng.
- Có tới trắng thì báo binh (605).
- Đây là game bot giỏi hơn người dễ thấy nhất: người hay dồn bài mạnh vào chi 1.

**Đã làm (2026-10-28) — bot Mậu Binh cả ba mức** (`Games.MauBinh/Arrangers.cs`; host: `Games/MauBinh/MauBinhBotPlayer.cs`,
`MauBinhBotGame.cs`):

| Mức | Cách xếp |
|---|---|
| Mới tập (`NoviceArranger`) | Xáo ngẫu nhiên tới khi ra cách xếp không lủng; không bao giờ báo binh |
| Mốc (`BaselineArranger`) | Báo binh nếu có (`NaturalSearch`); không thì bộ xếp sẵn của server (`AutoArrange.Best`: chi 1 mạnh nhất, rồi chi 2, rồi chi 3) |
| Cao thủ (`ExpertArranger`) | Báo binh nếu có; không thì: rút 24 tay từ 39 lá chưa thấy, mỗi tay xếp như Mốc. Mọi chi 5 lá và 3 lá của tay mình chấm một lần với chi cùng vị trí của các tay rút (thắng thì cộng thưởng chi của mình, thua thì trừ thưởng chi của họ — so như `RowContest`). Xếp mọi cách chia theo điểm đó, lấy 16 cách không lủng cao nhất (cộng cách xếp của server), rồi tính tiền từng cách với 24 tay rút bằng **quyết toán thật** (chi, thưởng chi, sập hầm, lủng, Mậu Binh). Chọn cách nhiều tiền nhất |

- **`NaturalSearch`**: Mậu Binh theo lá (6 đôi, 5 đôi 1 xám, đồng hoa, sảnh rồng) hiện ở mọi cách xếp; 3 sảnh và 3 thùng chỉ ở một số
  cách ⇒ thử mọi chi 3 lá có thể là sảnh/thùng với mọi chi 5 lá còn lại có thể là sảnh/thùng; phán quyết là `Naturals.Of` (của
  client). Chọn loại trả nhiều nhất.
- **Nhịp**: bot nói "sẵn sàng" khi được mời (204) — kể cả chủ bàn, vì bàn đếm ngược chia cho các ghế sẵn sàng; được chia thì xếp
  một lần, gửi 603 (hoặc 605) sau thời gian xếp của admin, **chặn trần 50 s** (`MostThink`; đồng hồ client 60 s, server xếp hộ ở
  63 s). Báo binh bị từ chối (`{cmd:1, c:600}`) ⇒ ghi lỗi một lần, gửi lại bằng cách xếp của server.
- **Sàn đấu** (`BotArrangerTests`, quyết toán thật, 60 ván 2 ghế): Cao thủ +46 chi trước Mốc; Mốc +254 chi trước Mới tập. Chi phí
  một quyết định Cao thủ ~0,2 s CPU.
- 🔴 **Bàn đóng ngay khi ghế cuối nói "Xếp Xong" và không kể 603 của ghế đó** (602 đến thẳng) — kiểm "bot tự xếp" phải tính điều này.

### 5.4 Liêng (gid 5)

- **Sức bài:** chính xác, có sẵn ở luật. Từ đó tính xác suất thắng trước N tay ngẫu nhiên.
- **Thu hẹp bài đối thủ** theo hành động của từng người (tố, theo, xem; lá đã lật 709), tỉ lệ nồi, chip còn lại, nồi phụ.
- **Cược:** tố lấy giá trị theo sức bài; tố lừa với tần suất có tính toán; úp bài rác trước cú tố lớn.
- **Đọc đối thủ:** nhớ thói quen từng người trong phiên (hung hăng, hay úp), chỉ từ hành động công khai.
- Mua chip theo dải admin.

**Đã làm (2026-10-28) — bot Liêng mức Mốc** (`Games.Lieng`: `SeatMemory` (+ `RaiseRange` tính từ thông tin công khai, khớp
`Round.RaiseRange` trên mọi trạng thái thử), `LiengOdds`, `Brains.cs`; host: `Games/Lieng/LiengBotPlayer.cs`, `LiengBotGame.cs`):

| Việc | Cách làm |
|---|---|
| Vào bàn | Director chọn số chip = dải admin (`buy_in_min/max_stakes`, mặc định 20–60 mức cược) trong [mMBI; MMBI]; bot cần ví ≥ 2 lần số đó. Ghế **đặt đúng id bàn (315) rồi vào** — như trang Liêng, vì danh sách liệt kê từng bàn |
| Mua chip | Có ít hơn một mức cược ⇒ 699 {m}; sau ván thua hết thì mua lại; bị từ chối 2 lần thì thôi (luật "ghế thiếu chip" của bàn mời ra sau 30 s) |
| Sẵn sàng | Khi được mời (204) và đã có chip — mọi ghế, kể cả chủ bàn |
| Cược (Mốc) | Xác suất thắng = chia 400 lần bài chưa thấy cho các ghế còn trong (giữ lá họ đã lật). ≥ 62% ⇒ tố (1/2/4 mức cược theo độ chắc, tối đa 2 lần một ván); không phải theo ⇒ xem; còn lại theo nếu xác suất × (nồi + phần theo) ≥ phần theo, không thì úp. Không tố lừa |
| Mới tập | Xem/theo phần lớn, thỉnh thoảng tố tối thiểu, úp 1/4 khi phải theo |

- **Sàn đấu** (`Games.Lieng.Tests/BotBrainTests`, 300 ván qua `Round` + quyết toán thật, 50 mức cược mỗi ghế): bàn 5 Mốc
  +1.597 xu/ván ở cược 1.000 (Mới tập −173 tới −720); bàn 2 +360 xu/ván.
- **Cao thủ** (đọc đối thủ, tố lừa có tính toán) còn lại; "Cao thủ" tạm cược như Mốc.

**Đã làm (2026-10-29) — Cao thủ Liêng** (`Games.Lieng`: `HandStrength`, `ExpertBrain` trong `Brains.cs`, `LiengOdds.WinChance` có
trọng số; host: `LiengBotPlayer` đếm `Opponent.Raises`; bước 6 của §9):

| Phần | Cách làm |
|---|---|
| Sức bài | `HandStrength`: 22.100 tay xếp theo CHÍNH `Hand.Strength` của luật, tỉ lệ tay nó thắng (0 = yếu nhất, 1 = Sáp A) |
| Đọc bàn | Mỗi cách chia lá chưa thấy (800 lần) được tính nặng theo khả năng các ghế còn trong cược như đã cược với bài đó: mỗi lần **tố** ⇒ × sức³, đã bỏ vào hơn tiền sàn mà không tố (theo một cú tố) ⇒ × sức¹, chỉ xem ⇒ × 1 |
| Cược | Khung của Mốc trên xác suất đã đọc: ≥ 62 % ⇒ tố 1/2/4 mức (tối đa 2 lần); không phải theo ⇒ xem; theo khi xác suất × (nồi + phần theo) ≥ phần theo, không thì úp |
| Lần tố | Bộ đọc khung đếm mỗi 701 có `cb` vượt mức bàn trước đó (tố, hoặc tất tay vượt mức) — công khai; vào lại ván ⇒ chưa biết ai đã tố (0) |

- **Sàn đấu** (600 ván mỗi cỡ bàn, cùng bộ bài cho mọi vòng xoay ghế, ghế đi đầu cố định mỗi bộ, 50 mức cược mỗi ghế): bàn 2
  **+460 ± 116** xu/ván ở cược 1.000; bàn 5 **+467 ± 189**. Số ván thắng ngang nhau — bài quyết định ai thắng; tiền khác vì Cao thủ
  úp sớm trước cú tố của bài mạnh và cú tố lấy giá trị của nó được Mốc (không đọc) trả. Đột biến "bỏ đọc bàn" (mọi trọng số 1) ⇒
  +7 và −35 xu/ván ⇒ sàn đấu đỏ.
- **Chỗ khác thiết kế:** chưa tố lừa, chưa nhớ thói quen từng người qua nhiều ván (chỉ đọc hành động trong ván) — đã hơn Mốc rõ.

### 5.5 Phỏm (gid 8)

- **Mốc:**
  - giữ phỏm, và cạ có khả năng thành cao nhất theo lá chưa thấy;
  - đánh lá an toàn: không nuôi người sau, suy từ lá họ ăn, không ăn, hay đánh;
  - ăn khi lợi lớn hơn rủi ro (cây chốt);
  - hạ và gửi sao cho ít điểm nhất; ù khi được.
- **Cao thủ:** lấy mẫu thế giới cho quyết định ăn hay bốc, và đánh lá nào.

**Đã làm (2026-10-28) — bot Phỏm mức Mốc** (`Games.Phom/Brains.cs`: `SeatMemory`, `ISeatBrain`, `BaselineBrain`, `NoviceBrain`; host:
`Games/Phom/PhomBotPlayer.cs`, `PhomBotGame.cs`):

| Việc | Cách Mốc làm (khuôn `Round.TimeoutMove` của luật + ăn) |
|---|---|
| Ù khan (`cfl` lúc chia) | Báo (858) trước nước đầu tiên, tới lượt hay không |
| Đầu lượt | Máy chủ báo ăn được (`ssc`) ⇒ ăn (853); không thì bốc (852). Người đi đầu cầm 10 lá: đánh luôn |
| Ù | Cách xếp ít lá dư nhất còn ≤ 1 lá ⇒ báo ù |
| Lượt hạ (3 lá của mình trên chiếu, chưa hạ) | Hạ các phỏm để ít điểm nhất (854) |
| Đã hạ | Gửi từng lá vào phỏm nhà khác (856), rồi đánh lá cao nhất |
| Đánh | Lá rác cao nhất — không bao giờ lá đã ăn hay lá mà phỏm có cây ăn cần |
| Mới tập | Bốc (ăn một nửa số lần được ăn), hạ khi luật bắt, không gửi, đánh ngẫu nhiên một lá được phép |

- **Bộ đọc khung** tự theo dõi: bài, cây đã ăn, số lá của mình trên chiếu (giảm khi bị ăn ⇒ lượt hạ lùi), phỏm nhà khác (lớn
  dần theo lá gửi), một nước một lần — nước sau khi bàn đã kể nước trước. Đánh bài gửi `{cs: code}` MỘT số (client cũng vậy).
- **Sàn đấu** (`Games.Phom.Tests/BotBrainTests`, 300 ván qua `Round` + quyết toán thật): bàn 4 Mốc thắng 221/300, +5.983 xu/ván ở
  cược 1.000; bàn 2 thắng 250/300, +2.290 xu/ván.

**Đã làm (2026-10-29) — Cao thủ Phỏm** (`Games.Phom/ExpertBrain.cs`, `SeenTable`/`SeenSeat` trong `Brains.cs`; host:
`PhomBotPlayer.TableSight`; bước 7 của §9):

| Phần | Cách làm |
|---|---|
| Quyết định | Hai việc mỗi lượt: ăn hay bốc (khi máy chủ báo được ăn), và đánh lá nào. Báo ù, hạ, gửi vẫn là nước của Mốc (nước của luật) |
| Nước ứng viên | Nước của Mốc trước; được ăn thì thêm "bốc"; khi đánh thì thêm các lá được phép đánh khác — lá rác trước, điểm cao trước — tối đa **6** |
| Bàn đã thấy | `SeenTable`: mỗi ghế số lá, cây đã ăn chưa hạ, lá trên chiếu, thứ tự hạ, đã đi chưa; mọi phỏm trên bàn (cả lá gửi), số lá nọc, lá vừa đánh, mọi lần ăn (giá, cây chốt). Bộ đọc khung (`PhomBotPlayer.TableSight`) dựng từ 850–856, đánh số từ chính ghế đó theo thứ tự đánh (`lpi` xếp theo ghế; mỗi 851 kiểm người tới lượt đúng là ghế kế còn lượt) |
| Lấy mẫu | **32** cách chia các lá chưa thấy (`ExpertBrain.Unseen`: phải khớp ĐÚNG số lá ẩn — tay các ghế khác trừ cây đã ăn, nọc, và ở bàn dưới 4 người các lá không chia). Tay mỗi ghế khác được rút sao cho hạ được các cây nó đã ăn, không là ù khan khi nó chưa đi, và — khi nó chưa hạ — **không ăn được lá nào nó đã để qua** (lá của ghế trước nó còn trên chiếu: Mốc ăn mỗi khi được) |
| Chấm | Mỗi nước × mỗi cách chia: dựng lại ván (`RoundState`), cả bàn đánh tiếp bằng Mốc qua CHÍNH `Round.Apply`, trả bằng CHÍNH `Settlement.Settle` (điểm, móm, ù, đền làng, mọi lần ăn) |
| Ngưỡng | Chỉ bỏ nước của Mốc khi nước khác hơn **0,5 mức cược mỗi cách chia** (đo 2026-10-29: không ngưỡng thì chơi theo nhiễu và thua ở bàn 2) |
| Không đủ biết | Vào lại ván (không biết các lần ăn đã qua), hay một khung không khớp điều đã biết ⇒ không có bàn tới hết ván ⇒ nước của Mốc |

- **Sàn đấu** (cùng bộ bài cho mọi vòng xoay ghế, cược 1.000): bàn 2 **+203 ± 98** xu/ván (1.200 ván — ván hai người ngắn, nọc 7
  lá, hên xui lấn át); bàn 4 **+622 ± 225** (600 ván). Release p99 5–11 ms một quyết định. Đột biến "Cao thủ luôn trả nước của
  Mốc" ⇒ 0 ± 95 và 0 ± 213 xu/ván ⇒ sàn đấu đỏ ở cả hai cỡ bàn.
- **Bộ đọc** (`PhomBotPlayerTests`): 150 ván 2–4 ghế (số ghế có lỗ) qua CHÍNH `PhomRound` và khung của server, ghế nào cũng là
  bot; ở mỗi quyết định điều bot biết đúng bằng điều trạng thái luật cho thấy (hơn 3.000 quyết định, có ăn, ăn chốt, hạ, gửi).
  Đột biến: không bỏ lá bị ăn khỏi chiếu ⇒ đỏ; thứ tự hạ luôn 0 ⇒ đỏ.
- **Chỗ khác thiết kế:** không viết tay "giữ cạ" hay "không nuôi người sau" — mô phỏng chấm thay (lá đánh ra mà người sau ăn được
  thì ván mô phỏng mất tiền ăn). Suy luận "để qua" là xấp xỉ: xét bằng tay HIỆN GIỜ (không biết tay lúc lá được đưa — lá bốc là
  bài úp) và giả định ghế khác ăn mỗi khi được; người thật có thể không ăn ⇒ cách chia nào không rút được tay khớp thì bỏ cách
  chia đó.

### 5.6 Poker (gid 6)

**Chủ dự án chốt (2026-11-02, "theo đề xuất"):** bot mua **60–200 mức cược** (30–100 mù lớn); não có **tố lừa, tần suất thấp**; **thêm khoảng 150 bot** vào kho; dòng cài đặt
**tắt sẵn**, chủ dự án bật ở trang "Bot game bài". Kế hoạch viết chưa tính phần F (§4.9): làm theo hướng đã chốt từ 31/10, não chính là Siêu cao thủ, ba não còn lại là dự phòng và thước đo.

| Việc | Cách làm |
|---|---|
| Vào bàn | Như Liêng: director chọn chip trong dải admin kẹp vào [mMBI; MMBI]; ghế đặt đúng id bàn (315) rồi vào. V111 đặt dải 60–200 vì mặc định 20–60 gặp mức tối thiểu 40 của bàn |
| Mua chip | Có ít hơn **một mù lớn** (2 mức cược: `DealtFromStakes`) ⇒ 699 {m}. Dưới mức đó ghế không được chia, khác Liêng (1 mức) |
| Bộ đọc | `PokerBotPlayer` chỉ đọc khung ghế nhận: 202, 699, 204, 750 (tự trừ mù như client), 751, 753, 752. Nối lại (`202 re 1`) không biết ai đã tố ⇒ biết ít hơn, không biết nhiều hơn |
| Nhịp | Đợi hoạt cảnh chia của bàn đông nhất, nhìn bài, nghĩ (§4.10). Sang vòng: chờ trang lật xong lá (flop 0,85 s, một lá 0,69 s) rồi mới nghĩ. Tối đa `MostThink` 12 s |
| Mới tập | Xem/theo phần lớn, thỉnh thoảng tố tối thiểu, úp 1/4 khi phải theo |
| Mốc | `PokerOdds.Share`: chia 400 lần bài chưa thấy cho các ghế còn trong và phần bảng còn lại, hoà thì chia. Phần nồi × số ghế ≥ 1,25 ⇒ tố nửa nồi; ≥ 1,6 ⇒ 3/4; ≥ 2,2 hoặc ≥ 90% ⇒ cả nồi (ít nhất 2 mù lớn trước flop, 1 sau đó; tối đa 2 lần một vòng; gần hết chip ⇒ tất tay). Không phải theo ⇒ xem. Theo khi phần nồi × (nồi + phần theo) ≥ phần theo. Không tố lừa |
| Cao thủ | Khung của Mốc trên phần nồi **đọc bàn** (800 lần): mỗi lần tố trước flop nhân trọng số × (hạng theo Chen)³, mỗi lần tố sau flop × (hạng của tay đang có trên bảng)³, đã theo một cú tố × hạng¹. Mỗi ghế chưa nói cộng 0,1 vào ngưỡng tố. Mọi ghế còn trong đã xem qua, tối đa 3 ghế, sau flop ⇒ **tố lừa 20%** với cỡ của tay thật |
| Siêu cao thủ (`SuperExpertBrain`) | Thấy lá úp mọi ghế qua `See`, **không thấy lá bảng chưa lật** (không view nào có chúng). `ShareKnown` tính phần nồi trên 300 bảng. Các bot cùng bàn là một phe, và cả phe thống nhất một ghế bằng phép tính không ngẫu nhiên (hạng tay, hoà thì theo lá). Ghế đó mà đang hơn người ⇒ tố theo sức người trả được (33/50/75/100% nồi, ± 25%), 25% xem trước khi người còn chưa nói (trừ river). Ghế khác ⇒ xem, theo nhỏ nếu bài đáng ở lại. Người đang hơn ⇒ chỉ theo khi nồi trả đủ, bài rất mạnh theo nửa số lần nếu cược nhỏ, người cầm yếu thì 25% bị tố đuổi. Chỉ có bot ⇒ đi rẻ tới river |
| Nhả (`Give`) | Không tố; theo cược nhỏ (≤ 3 mù lớn) 3/4 số lần tới river; trên river tay hơn người thì úp |
| Gần cuối (ván dàn sẵn) | Lượt của bot trên river, mọi ghế khác còn cược được đã nói |

**Số đo sàn đấu** (`BotBrainTests`, `SuperExpertBrainTests`; luật + quyết toán thật, phế 2%, 130 mức cược mỗi ghế, cùng bộ bài xoay ghế; xu/ván ở cược 1.000):

| So | 2 ghế | 5 ghế | 9 ghế |
|---|---|---|---|
| Mốc hơn Mới tập | +3.969 ± 1.069 | +15.712 ± 2.711 | +26.927 ± 3.670 |
| Cao thủ hơn Mốc | +4.293 ± 1.328 | +3.188 ± 757 | +2.421 ± 646 |
| Siêu cao thủ hơn Cao thủ (đánh để thắng) | +2.279 ± 534 | +1.969 ± 383 | |
| Siêu cao thủ khi nhả (Cao thủ lấy lại) | −3.160 ± 100, thắng 6/600 ván | −3.291 ± 70, thắng 12/1.500 ván | |

Tố lừa so với không tố lừa, 2 ghế: **+192 ± 55** (24.000 bộ bài). Trên 1.000 bộ chỉ +228 ± 261, tức chưa phân biệt được, nên bài kiểm chạy 24.000 ván. Một quyết định của Cao thủ: 0,8 ms (2 ghế), 4,9 ms (9 ghế) trên bản Release.

**Giới hạn đã biết:**
- Ván nhả có thể thua nhả: nếu bot đi trước trên river và người xem qua thì tới so bài. Bot hơn người trên river thì úp cả khi được xem miễn phí, đây là một dấu lộ nhỏ, chấp nhận vì nếu không ván nhả thành ván thắng.
- Sức tay trong `HoleStrength` chỉ tính tay đang có, chưa tính bài chờ: cú tố bán lừa bằng bài chờ bị đọc yếu hơn thực tế.
- Chưa có số đo đầu–cuối kiểu §4.9 (bàn thật + cần gạt, 60 ván mỗi ô), chỉ có bài bàn thật: bot không bị máy đánh hộ khi nghĩ ở mức tối đa, ván nhả 5 ván người thắng ít nhất 4, ván thường bài mạnh nhất về bot.
- Admin đặt mức nghĩ thấp nhất vượt đồng hồ (ô cho tới 60 s) thì mọi game đều bị máy đánh hộ: `CardBotThinking.Over` để mức thấp thắng `MostThink`. Có từ trước, không sửa ở đây.

**Lên production 2026-11-05** (`943c84a`, migration `20261105100000_PokerBots`); kho bot 450; dòng cài đặt tắt cho tới khi chủ dự án bật.

**Mã:** `Games.Poker/SeatMemory.cs` (`SeatMemory`, `PokerOdds`, `HoleStrength`) · `Brains.cs` · `SuperExpertBrain.cs` · `Platform.GameHost/Games/Poker/PokerBotPlayer.cs`, `PokerBotGame.cs` · `Persistence/Sql/V111_poker_bots.sql`.
**Test:** `Games.Poker.Tests/BotBrainTests`, `SuperExpertBrainTests` · `Platform.GameHost.Tests/CardBots/PokerBotPlayerTests` (150 ván thật, điều bot nhớ khớp trạng thái luật) · `CardBotTableTests` (bàn, bể giữ ván dàn trên river, nghĩ tối đa, nhả, ván thường, không đánh mù).

### 5.7 Xì Tố (gid 7) — 2026-11-02

**Chủ dự án (2026-11-01):** "Game xì tố chưa thấy bot"; duyệt kế hoạch "theo đề xuất" (2026-11-02). Theo chốt của §4.9 (một não, không tầng sức) nên Xì Tố có
**Siêu cao thủ** ngay từ đầu, không làm "Cao thủ" riêng; `skill` chỉ gọi tên não dự phòng khi bàn không cho sự thật khớp (Mốc, hoặc Mới tập khi `skill` = 1).

| Phần | Cách làm (`Games.XiTo`: `SeatMemory.cs`, `Brains.cs`, `SuperExpertBrain.cs`, `HandKeys.cs`; host: `Games/XiTo/XiToBotPlayer.cs`, `XiToBotGame.cs`) |
|---|---|
| Thấy gì | Sự thật là `ResumeFrame` của từng ghế (`ITableRound.ViewOf`): **mọi lá tẩy và mọi lá ngửa tới vòng hiện tại, KHÔNG có lá của vòng sau** vì `RoundView` không chứa chúng. Lá sắp tới được chia thử (`XiToOdds.Chances`, 300 lần; đủ 5 lá thì một lần là xong). Khác Liêng, nơi cả ba lá đã biết |
| Tốc độ | `HandKeys`: bảng 201.376 khoá do chính `Hand.Key` dựng một lần, tra bằng chỉ số tổ hợp; bài test so đủ 201.376 tay với luật |
| Chọn lá lật (`805`) | Thường lật lá thấp, giữ lá cao làm tẩy; 1/5 lật lá cao, để người chơi không suy ra tẩy luôn lớn hơn lá ngửa. Nhịp `Easy`, hạn `Latest` = 10 s từ lúc chia (`XiToClock.LatestReveal`), vì pha chọn chỉ có 12,5 s, ngắn hơn nước đầu muộn nhất. Không dùng sự thật |
| Cược, ván thắng | Phe bot gồm mọi bot còn trong. Phe dẫn (bot thắng ≥ 50% số lần chia) thì bot khả năng cao nhất **tố với xác suất bằng khả năng thắng của nó** (không phải lúc nào cũng tố), cỡ theo bài người: mậu thầu 1, đôi 2, thú 4, xám 8, sảnh/thùng 12, cù lũ trở lên 20 mức, nhân đôi từ vòng 3, xê dịch ±25%; chắc ≥ 90% trước cù lũ trở lên thì tố tất. Bot khác xem, theo ít (≤ 3 mức) |
| Cược, bị dẫn | Theo khi nồi đủ bù rủi ro. Không phải lúc nào cũng úp: cược nhỏ (≤ 2 mức) đôi khi vẫn theo (1/4; vòng cuối ≤ 1 mức, 1/10). Người có đôi trở xuống, chưa ai tố: 15% tố lừa |
| Nhả | Không tố. Chưa tới vòng cuối thì xem miễn phí; có cược thì chỉ theo khi đang sau và ≤ 3 mức. **Vòng cuối, đủ 5 lá mà thắng người thì úp, kể cả khi xem được miễn phí** (bài cuối đã biết chắc): đây là chỗ lộ duy nhất của nhả, chấp nhận |
| Chỉ có bot | Rẻ tới vòng cuối (tố tối thiểu 1/6 khi đang nhất, theo cược nhỏ) để ván dàn sẵn tới được chỗ giữ |
| Giữ cho người (§4.8) | `NearTheEnd`: vòng 4, tới lượt mình, mọi ghế khác còn cược được đã hành động trong vòng |
| Mua chip | Như Liêng: dải admin trong [10; 100] mức cược, thiếu một mức thì mua lại, bị từ chối 2 lần thì thôi. Nước đầu sau `802` và sau mỗi lá mới chờ `StreetAnimation` 1 s, vì client chỉ trao lượt khi lá đã đáp xuống |
| Dòng cài đặt | **V121** gieo dòng gid 7, **tắt**: trang admin chỉ liệt kê dòng đang có, nên không gieo thì không bật được |

**Không làm:** "Cao thủ" đọc lần tố (đã bị §4.9 thay); nhớ thói quen từng người.

**Lên production 2026-11-05** (`2f63583`, migration `20261102120000_XiToBots`), bot gid 7 **bật**. Kiểm sống trên DB: bot ngồi chờ 9 bàn, ván dàn
sẵn giữ ở vòng cuối rồi quyết toán, 0 nước máy, đối soát sạch (`NHAT-KY.md`).

**Cách thử (chủ dự án):** vào Xì Tố, mức 100–5K. (1) Ô sảnh có số bot; bấm vào thấy bot ngồi, có lúc đang chơi dở. (2) Mua chip, sẵn sàng:
bot chọn lá lật trong thanh 10 s (không phải máy lật), cược sau khi lá đáp, nghĩ lâu hơn khi tố. (3) Thử tố lớn, úp, tất tay; xem bot có lúc
theo cược nhỏ khi đang sau, có lúc xem thay vì tố khi đang dẫn. (4) Rời bàn: bot còn lại chơi tiếp, vào lại thấy họ đang chơi. Thấy chỗ lộ
bot (lật lá, nhịp, cách cược) thì báo để chỉnh.

## 6. Đo "cao thủ": sàn đấu

- **Chạy như bàn thật.** Mỗi game một sàn đấu ngoài tuyến chạy CHÍNH `ITableRound` của game (`Begin`, `Handle`, `Elapsed` — một giá
  trị bất biến, không I/O). Khung đi qua CHÍNH `SeatReader`, nên não được nuôi đúng như trên bàn thật. Bài học `_ke-thua`: thước đo
  nuôi não ít hơn bàn thật thì phán quyết sai mà vẫn tự tin.
- **Giảm nhiễu:** xoay ghế, và đánh lại cùng bộ chia với ghế hoán vị. Quyết toán thật, đã trừ phế.
- **Thước đo phải tự được đo:**
  - mốc thắng ngẫu nhiên cách biệt;
  - cao thủ thắng mốc có ý nghĩa thống kê ở mọi cỡ bàn;
  - 0 nước sai luật;
  - p99 thời gian quyết định dưới ngân sách.
- **Cuối cùng:** anh chơi thật với bot (tắt bias) và xem số ván, lãi lỗ.

## 7. Admin

### 7.1 Trang mới "Bot game bài" (menu Quản lý)

Theo từng game:

| Nút | Mặc định đề xuất |
|---|---|
| Bật bot | tắt (bật từng game khi game đó xong) |
| Số bot tối đa ở một bàn có người | lấp đủ bàn (Tiến Lên 4 ghế: 3 bot; Liêng tới 9 ghế) |
| Bot vào bàn sau (giây) | 2–8 |
| Mức cược bot được ngồi | mọi mức |
| Số ván ngồi rồi rời | 5–30 |
| Thời gian nghĩ (giây), riêng Mậu Binh xếp bài | theo §4.5 |
| ~~Sức chơi~~ | **Bỏ khỏi trang 2026-10-31** (§4.9 phần C): mọi bot là một não Siêu cao thủ. Bản đầu: Cao thủ, thêm 2 mức thấp để so sánh (Mốc, Mới tập) |
| ~~Bàn toàn bot (mồi)~~ | bỏ (§4.3) |
| **Bot ngồi chờ (cao điểm)** — trước là "Hiện ở danh sách bàn" (số ảo); từ 2026-10-29 là số bot ngồi thật ở mức cược đông nhất lúc cao điểm, thu theo kho (§4.6, §4.7) | 40 |
| Liêng: mua chip (số mức cược) | 20–60 |
| **Trần lỗ ngày** (xu) | 500.000 (§12) |
| **Chế độ gỡ lỗ** | Nhẹ: chỉ bài đẹp hơn (bias), gỡ từ từ (§12) |
| **Gỡ tới đâu** | hoà (net ngày ≥ 0) |

- **Phần xem:**
  - bot đang ngồi (bàn, ghế, tiền, số ván);
  - kho bot (số tài khoản, tổng xu, bao nhiêu bot đủ tiền ngồi ở từng mức);
  - lãi/lỗ bot hôm nay theo game.
- **Nút "Gọi bot rời hết":** bot rời sau ván đang chơi.
- **Audit:** mỗi lần đổi ghi audit, như trang "Can thiệp game bài".
- **Lưu:** `game.card_bot_settings`, một dòng mỗi game, mỗi cột có CHECK trần trên (như V019, V093). Host đọc lại mỗi 2 s.

**Đã làm (2026-10-29, bước 8) — phần xem + "Gọi bot rời hết"** (`CardBotAdmin`, `GET /api/admin/card-bots`, V097 cấp quyền đọc):

| Phần | Lấy từ đâu |
|---|---|
| Bot đang ngồi | Lần ngồi đang mở (`game.card_seat`, `left_at` rỗng) của người chơi kind 2: game, bàn, mức cược, ghế, ngồi từ; số ván và net = các ván ĐÃ quyết toán ở bàn đó từ lúc ngồi (`CardBotSitting`); ví chính lúc này; cột "Đang" (từ 2026-10-29): "Chờ người" khi bàn chỉ có bot, "Chơi" khi có người (`Waiting`) |
| Hôm nay | Các ván quyết toán từ 00:00 giờ VN (`BusinessCalendar`, như gỡ lỗ): theo game — số ván có bot, số bot, net của bot (số của sổ), phế bot trả (`CardBotDay`); từ 2026-12-17 (Cào Rùa R9) thêm nhà trả vào các ván đó (`HousePaid`: thưởng J♥ Q♥ K♥ của 604, tính một lần mỗi ván; phần bot nhận đã nằm trong net; mọi game khác 0). Người chơi không tính vào; ván chỉ có bot (dàn sẵn, §4.8) không tính |
| Ván dàn sẵn hôm nay | Chỉ đọc (lead soát phần E, L3; chủ dự án 2026-10-30): theo game — số ván chỉ có bot đã quyết toán từ 00:00 VN và phế bot trả trong các ván đó (`CardBotStagedDay`, `CardBotAdmin.StagedDayAsync`): khoản đi từ ví bot sang nhà cái mà bảng trên không hiện; từ 2026-12-17 thêm nhà trả bot (`HousePaid`, Cào Rùa): khoản đi từ nhà cái sang ví bot |
| Kho bot | Số bot và tổng xu theo dải ví chính: < 20 tr, 20–50, 50–100, 100–200, 200–500, ≥ 500 tr (`CardBotBand`). Thay cho "bao nhiêu bot đủ tiền ngồi ở từng mức": số tiền tối thiểu là luật của game ở host, trang admin không có — dải tiền đủ để thấy kho còn sức không |
| Gọi bot rời hết | `POST /api/admin/card-bots/stop`: một giao dịch tắt `enabled` mọi game, audit `card.bots.stop`; bot rời sau ván đang chơi (director đọc trong 2 s) |

- Quyền (V097): `backoffice_app` chỉ đọc đúng các cột cần — `card_table (id, game_id, stake, seats)`, `card_seat (table_id, seat,
  player_id, seated_at, left_at)`, `card_round (table_id, game_id, held_at, ended_at)`, `card_round_seat (rake)`. Không lá bài, không
  địa chỉ, không thiết bị.

**Game chưa có dòng (2026-12-18, bot bài đời B, bước B2):** `GET /api/admin/card-bots` trả thêm `unstored`. Đó là các game có trong
`game.card_game` nhưng chưa có dòng `card_bot_settings`. Mỗi game trả về đúng dòng mà DB sẽ tạo khi Lưu: lấy mặc định của cột
(`CardBotAdmin.Unstored`). Test `CardBotAdminTests` ghim `Unstored` khớp với mặc định cột thật: đổi mặc định V094/V095/V098 mà quên
sửa `Unstored` thì test đỏ.
- Trang ghép `settings` và `unstored` rồi chỉ hiện các game bot chơi được: 1, 2, 4, 5, 6, 7, 8, 603, 604, 2002, 2004, 2005, 2007, 2008.
- Dòng chưa lưu ghi "chưa có dòng: Lưu để tạo". Lưu (`POST …/{id}`) tạo dòng như trước.
- Tiến Lên 2001/3001 vẫn có trong `unstored` nhưng trang không hiện: bot chưa chơi dây đời B của hai game này.
- Tên "Sâm Lốc" cho cả gid 2 và 2002 (tương tự Mậu Binh, Liêng, Xì Tố, Phỏm): dòng dưới tên có `#gameId` để phân biệt. Lead quyết để
  nguyên (Q5).

### 7.2 "Can thiệp game bài": chọn ai được bài đẹp

- Trước 2026-10-29 thứ tự cố định TEST > BOT > VIP > USER (`DealLevers.RankOf`: test 6→3, bot 2→2, vip 7→1, còn lại 0).
- **Chủ dự án chốt 2026-10-28: VIP vẫn là user ⇒ thứ tự là TEST > BOT > USER** (✅ làm 2026-10-29 cùng bước 2: `RankOf` vip → 0).
  VIP bỏ khỏi thang hạng (vip → 0, như admin và
  tài khoản chưa gắn nhãn). Nhãn VIP chuyển thành thứ khác — xem §11.
- Thêm ô chọn cho mỗi game:
  - **TEST trước** (mặc định, như nay nhưng không còn hạng VIP);
  - **BOT trước** (BOT > TEST > USER);
  - **Tuỳ chỉnh** (gán hạng 0–4 cho từng nhãn — chỗ DUY NHẤT VIP có thể được một hạng, nếu chủ dự án muốn mô phỏng đại gia thắng nhiều).
- "Ngẫu nhiên cả test cả bot cả user" = đưa % về 0 (đã có).
- Lưu một cột thứ tự nhãn trong `game.card_deal_bias`; `DealLevers.RankOf` đọc theo game. Thay đổi nhỏ, chung migration với §7.1.

**Đã làm (2026-10-29, bước 8, V097):** `game.card_deal_bias` có bốn cột hạng `rank_test`, `rank_bot`, `rank_vip`, `rank_other` (0–4,
CHECK; mặc định 3/2/0/0 = "TEST trước", nên dòng cũ và game chưa có dòng xếp như trước). Host đọc cùng bias mỗi 2 s
(`CardLabelRanks`; `DealLevers.RankOf(nhãn, hạng của game)`). Trang "Can thiệp game bài" thêm cột "Thứ tự nhãn": **TEST trước**
(3/2/0/0), **BOT trước** (2/3/0/0), **Tuỳ chỉnh** (bốn số 0–4); `POST /api/admin/card-deal/ranks/{id}`, audit `card.ranks.set`.
Đặt hạng cho game chưa có dòng ⇒ tạo dòng với bias 0. Bảng "Ván đã can thiệp" giờ hiện "hạng N" (nhật ký giữ con số, không giữ
nhãn: cùng hạng 3 có thể là TEST hôm nay, BOT ngày khác).

## 8. An toàn và chốt kiểm

Không có đường tiền mới, nên các chốt kiểm tiền đang có bao luôn bot: giữ tiền, quyết toán, R1–R4 ví bàn, `verify.sh`.
Chế độ gỡ lỗ (§12) **chỉ đổi bộ chia** qua đúng cơ chế V093 đã có — quyết toán vẫn sổ kép tổng bằng 0, không ghi số dư thẳng. Mọi
ván bị gỡ đều vào nhật ký `card_deal_rigging` (cần gạt 3, mục tiêu `recover:light` / `recover:strong`, V096), hiện ở bảng "Ván
đã can thiệp".

Chốt kiểm mới (mỗi cái phải đột biến thử, chứng minh đỏ):

1. **Kiến trúc.** Mã bot ở GameHost (director, seat, reader) không nhắc tới `ITableRound`, `RoundState`, `RoundTranscript` hay bộ chia;
   não chỉ nhận góc nhìn reader dựng. Đột biến: cho reader đọc một trường của ván ⇒ đỏ.
2. **Đúng người nhận.** Khung gửi tới binding khác ⇒ bot bỏ, đếm, log Error (như kiểm người nhận của socket).
3. **Thời gian nghĩ.** Luôn > 0, luôn xong trước thanh lượt ít nhất 2 s, có tản ra. Đột biến: trả 0 ⇒ đỏ.
4. **Sàn đấu.** Mốc thắng ngẫu nhiên cách biệt. Đột biến: thay não mốc bằng ngẫu nhiên ⇒ đỏ.
5. **Hỏng thì đóng.** Đọc cài đặt lỗi ⇒ 0 bot mới vào bàn. Đột biến: mở ⇒ đỏ.
6. **Gỡ lỗ đọc từ sổ.** Net ngày của bot tính từ ván đã quyết toán, không từ bộ đếm RAM; làm mới cả ở đường lỗi (CLAUDE.md luật 12).
   Đột biến: cho nguồn là bộ đếm RAM cộng dồn ⇒ đỏ. Và: ra khỏi gỡ lỗ khi net ngày ≥ ngưỡng ra; đột biến giữ gỡ mãi ⇒ đỏ.

**Kiểm sống mỗi game:**
- anh (hoặc tài khoản thử) ngồi một bàn, bot vào trong vài giây;
- chơi ≥ 10 ván, `verify.sh` sạch;
- 0 lệnh bot bị từ chối;
- bot rời khi anh rời.

## 9. Kế hoạch từng bước

| # | Bước | Kiểm |
|---|---|---|
| 1 | Kho bot (`create-bots` + rải vốn) + V094 (cài đặt bot + trần lỗ — **xong 2026-10-28**; thứ tự nhãn đi cùng bước 8) + `CardBotDirector` + `BotSeat` + reader và não mốc **Tiến Lên** + admin tối thiểu (bật, số bot, thời gian nghĩ) | prod: anh ngồi bàn Tiến Lên ⇒ bot vào, ≥ 10 ván, `verify.sh` sạch, 0 lệnh bị từ chối; chốt kiểm 1, 2, 3, 5 đột biến đỏ |
| 2 | **Trần lỗ ngày + chế độ gỡ lỗ** (§12): đọc net ngày của bot, tự đẩy set bài/bias qua `TableDealer` khi quá ngưỡng, ra khi gỡ xong + ô admin | prod: ép một bot lỗ quá 500K ⇒ các ván sau nó được set bài tới khi net ngày ≥ 0; nhật ký `card_deal_rigging` ghi `recover:light` / `recover:strong`; `verify.sh` sạch; chốt kiểm 6 đột biến đỏ |
| 3 | Sàn đấu Tiến Lên (`ITableRound` thật + reader) + não cao thủ Tiến Lên | sàn đấu: cao thủ hơn mốc có ý nghĩa ở bàn 2 và 4 ghế; p99 dưới ngân sách; chốt kiểm 4 đỏ khi đột biến; deploy, anh chơi thử |
| 4 | Sâm | như bước 3, thêm Báo Sâm |
| 5 | Mậu Binh | như bước 3 |
| 6 | Liêng | như bước 3, thêm mua chip và nồi phụ |
| 7 | Phỏm | như bước 3 |
| 8 | Admin đầy đủ: bot đang ngồi, lãi/lỗ, bàn mồi, "BOT trước" + §11 (nhãn VIP) | gọi endpoint thật; đổi cài đặt có hiệu lực ≤ 2 s |
| 9 | **Bot ngồi chờ thật (hướng D, §4.7)**: số ở sảnh là bot ngồi thật; lõi bàn biết ghế máy; bot đặt chỗ đúng bàn; bot chủ bàn đợi 4–9 s | prod: bấm ô Tiến Lên 1K bằng client thật ⇒ vào bàn đã có bot; số ô = số ghế đang ngồi trong DB; 0 ván ở bàn không người; `verify.sh`, đối soát sạch |
| 10 | **Ván dàn sẵn chờ người (phần E, §4.8)**: ~30% lần vào thấy bot đang chơi dở gần hết | prod: mỗi bể từ 3 ghế có một bàn đang giữ; bấm ô Tiến Lên 1K bàn 4 khoảng 10 lần ⇒ khoảng 3 lần vào giữa ván, bot đánh nốt < 30 s rồi chơi ván sau; `verify.sh`, đối soát sạch; số ván chỉ-bot/giờ khớp ước lượng |
| 11 | **Một não Siêu cao thủ nhìn bài, biết nhả, không lộ bot (phần F, §4.9)** | prod: `/health/version` đúng commit; `card_deal_rigging` có lever 4, 5; ô sảnh = số người ở bàn khi vào; rời bàn rồi vào lại thấy bot đang chơi; 0 nước máy mới; `verify.sh`, đối soát sạch |
| 12 | **Bot đánh như người, số bot có vào có ra (§4.10), đợt 1:** nhịp nghĩ, số bot cả 5 game, não người Tiến Lên, Sâm | prod: ô rẻ 2–3, lúc đông 5–6, đổi theo phút; bấm ô từ 3 ghế có lần vào giữa ván; nước đầu không rơi trong hoạt cảnh chia; 0 nước máy; 0 dòng `refused what bot`; đối soát sạch |
| 13 | **Bot Xì Tố (§5.7)**: một não Siêu cao thủ, nhịp nghĩ và số bot như 5 game kia | prod: migrator chạy V121; bật dòng gid 7; ô Xì Tố hiện số bot, vào bàn chơi với bot; lật tẩy không do máy; 0 nước máy; `verify.sh 7`, đối soát sạch |

- **Bước 1 XONG + kiểm sống (2026-10-28):** cài đặt V094 (`57687a9`) · kho bot rải vốn (`3f7917c`) · não Mốc/Mới tập + sàn đấu nhỏ
  (`c358154`) · bot ngồi bàn qua mối nối 3 (`561a3ac`) · trang admin "Bot game bài" (`679f2c3`). Production `679f2c3`: 300 bot,
  ván #833–#834 với 3 bot, `machine_turns = 0`, `verify.sh` PASS; bot Tiến Lên đang BẬT. Chi tiết: `docs/NHAT-KY.md`.
- **Danh sách bàn thấy bot (§4.6, 2026-10-28):** V095 `list_peak` + `CardBotPresence`; chỉ hiển thị, không ván, không DB.
- **Bot Sâm mức Mốc (§5.2, 2026-10-28):** chủ dự án "Làm tiếp các game tiếp theo" ⇒ làm bot Mốc cho từng game còn lại trước (Sâm
  xong), cao thủ từng game làm sau theo bước 3–7.
- **Bot Mậu Binh cả ba mức (§5.3, 2026-10-28):** Cao thủ (kỳ vọng tiền bằng quyết toán thật) làm luôn vì rẻ và rõ lợi.
- **Bot Liêng mức Mốc (§5.4, 2026-10-28):** thêm vào hạ tầng bot: ghế đặt bàn (315) theo id rồi vào; `ICardBotGame.NewPlayer`
  nhận số chip mua; director tính tiền theo mức mua chip với game ngăn chip (`HoldFor` của Liêng không dùng được).
- **Bước 2 XONG + kiểm sống (2026-10-29, prod `6ee5257`):** trần lỗ ngày + gỡ lỗ (§12.5), VIP về hạng 0. Ván #1219–#1222 gỡ
  bằng `recover:light` (trần thử 1.000), bot ra gỡ khi net ngày ≥ 0; `verify.sh` PASS. Chi tiết: `docs/NHAT-KY.md`.
- **Bước 3 XONG + kiểm sống (2026-10-29, prod `14176bf`):** Cao thủ Tiến Lên (§5.1 "Đã làm") — hơn Mốc quá 3 sai số chuẩn ở
  bàn 2 và 4; đột biến "Cao thủ = Mốc" ⇒ sàn đấu đỏ ở cả hai cỡ bàn. Prod: ván #1281–#1284 bot mức 3 `machine_turns = 0`.
- **Bước 4 XONG + kiểm sống (2026-10-29, prod `605f505`):** Cao thủ Sâm (§5.2 "Đã làm") — hơn Mốc quá 2,9 sai số chuẩn ở bàn 2
  và 5; đột biến "Cao thủ = Mốc" ⇒ sàn đấu đỏ ở cả hai cỡ bàn. Prod: ván #1409–#1411 bot mức 3 `machine_turns = 0`.
- **Bước 6 XONG + kiểm sống (2026-10-29, prod `be548af`):** Cao thủ Liêng (§5.4 "Đã làm") — đọc lần tố của từng ghế; hơn Mốc quá
  2,4 sai số chuẩn ở bàn 2 và 5; đột biến "bỏ đọc bàn" ⇒ sàn đấu đỏ. Prod: ván #1473–#1475 bot mức 3 `machine_turns = 0`.
- **Bước 7 XONG + kiểm sống (2026-10-29, prod `367d02c`):** Cao thủ Phỏm (§5.5 "Đã làm") — bộ đọc theo dõi cả bàn (`SeenTable`);
  hơn Mốc quá 2 sai số chuẩn ở bàn 2 và 4; đột biến "Cao thủ = Mốc" ⇒ sàn đấu đỏ. Prod: ván #1537 (2 ghế), #1538–#1539 (4 ghế)
  bot mức 3 `machine_turns = 0`. Lúc kiểm, bắt được ván #1540 ba bot tự chơi sau khi người rời ⇒ sửa "bàn chỉ còn bot" (§4.2,
  prod `fd41f16`): kiểm lại ván #1601, người rời ⇒ ba bot rời trong 6 ms, không ván nào mở.
- **Bước 8 XONG (2026-10-29, prod `3869425`):** chủ dự án duyệt kế hoạch và **bỏ bàn mồi** (§4.3). V097 hạng nhãn theo game (§7.2
  "Đã làm"); trang "Bot game bài" có bot đang ngồi, hôm nay, kho theo dải, "Gọi bot rời hết" (§7.1 "Đã làm"); §11 VIP không cần
  thêm (VIP được hạng chỉ qua "Tuỳ chỉnh"). Prod: migration áp, ba truy vấn của trang chạy dưới `backoffice_app` trên số liệu thật,
  bốn tuyến trả 401 khi chưa đăng nhập. Chưa có ván "BOT trước" thật: công cụ trình duyệt mất kết nối lúc kiểm.
- **Bước 10 XONG + kiểm sống (2026-10-30, prod `2eaa6af`):** ván dàn sẵn chờ người (§4.8). 6,5 phút sau khi host chạy: 41 ván chỉ-bot
  đang giữ, mỗi bể một, 0 nước máy, log 0 Error. Client thật ô Tiến Lên 1K bàn 4: lần bấm thứ 4 vào giữa ván #2753 (giữ ~2,5 phút), bot
  đánh nốt 13 s; ván sau #2793 chia người cùng 3 bot; net + phế = 0; `reconcile` sạch. Chi tiết: `docs/NHAT-KY.md`.
- **Bước 9 XONG + kiểm sống (2026-10-29, `467fd24`, lên prod trong lượt gộp `abc824e` của làn Lô Đề):** 21:48 giờ VN, 283 bot
  ngồi chờ ở 159 bàn, 0 bàn chỉ-bot đầy ghế, 0 ván không người; số ô Tiến Lên trên client thật = số ghế đang ngồi trong DB; bấm ô
  1K bàn 4 ⇒ bàn 100 đã có 3 bot (chờ 54 phút), bàn đủ ⇒ chia khoảng 1 s sau SẴN SÀNG; ván #2497 `verify.sh` PASS; người rời ⇒ bot
  ở lại chờ; `reconcile` sạch. Chi tiết: `docs/NHAT-KY.md`.
- **Bước 11 XONG + kiểm sống (2026-10-31, prod `1c556c9`):** phần F (§4.9). Mỗi bể đúng một bàn, ô = số người ở bàn; rời bàn ⇒ 16 s sau ba bot tự chia ván, 0 nước máy,
  vào lại đúng bàn đang chơi; cần gạt `give` · `win` ở cả 5 game có nhật ký; net + phế = 0; `reconcile` sạch. Chi tiết: `docs/NHAT-KY.md`.
- **Bước 12 đợt 1 XONG + kiểm sống (2026-11-02, prod `aeaecb2`):** ô rẻ 2–3 bot 81%, 5–6 bot 16%, đổi số khoảng 7 lần trong 35 phút; bấm 20 lần ở 5 ô rẻ Tiến Lên 4 ghế thì 11 lần vào giữa ván; nước đầu 7,3–10,9 s sau chia; 183 ván, 0 nước máy, 0 dòng Error, `reconcile` sạch. Đợt 2 chờ chủ dự án chơi. Chi tiết: `docs/NHAT-KY.md`.
- **Bot Catte (603, 2026-12-17, làn Catte C7):** `CatteBotPlayer` đọc đúng khung ghế nhận (`1800`, `1802` kể cả `iGC` lá úp của chính
  mình, `1801`, `202` nối lại); một não Siêu cao thủ (§4.9 phần B), sự thật không khớp khung thì về não `skill` (Mốc / Mới tập — Catte
  chưa có Cao thủ riêng); gần cuối = vòng 5 (§4.8). Ăn trắng không có `1800`: bot biết mình được chia qua dòng của nó trong `1801`.
  V760 **không** thêm dòng `game.card_bot_settings` (như các bản đời B 2001–2008) ⇒ bot Catte tắt tới khi có dòng. Chi tiết: `docs/NHAT-KY.md`.
- **Bot Cào Rùa (604, 2026-12-17, làn Cào Rùa R7):** `CaoRuaBotPlayer` đọc đúng khung ghế nhận (`204`, `5`, `1500`, `1504`, `1502`,
  `202` nối lại) và không có não (ván không có quyết định — §4.9 phần B): sẵn sàng theo `204`; được chia thì lật bài như người — kéo
  0–3 lá từng lá theo thứ tự ngẫu nhiên rồi "Lật tất cả" (ba mã, như trang gửi), lần đầu 3–10 s sau chia, mỗi lần sau 0,4–1,6 s, không
  lần nào quá 12 s (đồng hồ 15 s, nút rung ở 13,5 s); nối lại thì lật cả ba một lần. "Nhả" và "thắng" đi qua chia bài. Gần cuối:
  §4.8. V763 **không** thêm dòng `game.card_bot_settings` ⇒ bot Cào Rùa tắt tới khi có dòng. Chi tiết: `docs/NHAT-KY.md`.
- **Bot bài đời B (2026-12-18, làn Catte + Cào Rùa, nhánh `bots/genb-card`, V764):** bật bot cho các bản đời B, cả Hitclub và Go88:
  Catte 603, Cào Rùa 604, Sâm 2002, Mậu Binh 2004, Liêng 2005, Xì Tố 2007, Phỏm 2008. Bật thêm Poker 6.
  - **Bàn thật (B1):** test bàn thật có thêm hàng cho dây đời B (`TableWireKind.GenerationB`): Sâm, Liêng, Phỏm, Mậu Binh, Xì Tố.
    Bot đọc đúng khung đời B; dây đời B chỉ thêm ô mà bot không đọc. Bot tự đánh mọi lượt (`machine_turns = 0`).
  - **V764:** mỗi game trên có một dòng `enabled = true`. Các số khác lấy mặc định của cột (mặc định chủ dự án đã chốt).
    `bots_per_table` = bàn lớn nhất − 1: Catte 5, Cào Rùa 8, Sâm 4, Mậu Binh 3, Liêng 8, Xì Tố 4, Phỏm 3.
    - Dòng đã có thì giữ nguyên (`ON CONFLICT DO NOTHING`).
    - Poker 6 chỉ được bật khi dòng còn là của seed (`updated_by = 'worker:seed'`): dòng admin đã lưu giữ nguyên.
    - Tiến Lên 2001/3001 không có dòng: bot chưa chơi dây đời B (`TienLenBotGame` gid 1). Đây là gói sau (V765, gạch dưới).
  - **Kho bot:** lúc cao điểm, các game bật có `list_peak` cộng lại 7 × 40 + Poker 40 = 320 bot. Room của kho là 450 − 45 = 405
    (prod 18/12: 450 bot mỗi cổng), nên không bị thu nhỏ. Bot ngồi cạnh người không phụ thuộc room; chỉ cần ví đủ tiền.
  - **Kiểm:** e2e cục bộ `genb-local.mjs` pha `cardsbots`: một người vào bàn 604 / 2005, bot ngồi cạnh, ván quyết toán có bot tự đánh,
    trang admin hiện bot ngồi và "Hôm nay", đối soát sạch. Chi tiết: `docs/NHAT-KY.md`.
- **Bot Tiến Lên 2001/3001 (2026-12-18, làn Catte + Cào Rùa, nhánh `bots/genb-tienlen`, V765):** mỗi bản một `TienLenBotGame`,
  não đánh luật của bàn (§5.1 "Đã làm 2026-12-18").
  - **Bàn thật:** `CardBotTienLenTableTests` — 2001 và 3001 trên dây đời B, bàn 2 và 4: bot tự đánh mọi lượt (`machine_turns = 0`),
    sổ cân, bot rời sau ván; ở 3001 người chỉ bỏ lượt bị cóng khi bot đầu tiên ra, và ván đi tiếp qua hạng đó.
  - **V765:** dòng `enabled = true`, `bots_per_table` 3 (bàn 4 − 1) cho 2001 và 3001; dòng đã có thì giữ (`ON CONFLICT DO NOTHING`).
    Lúc cao điểm: V764 320 + 2 × 40 = **400** bot, dưới room 405 của kho. Trang admin "Bot game bài" hết dòng "chưa có".
  - **Kiểm:** e2e `genb-local.mjs` pha `cardsbots` thêm gid 1 (2001) và 11 (3001), bàn 4: người chơi tự đánh lượt của mình, ba bot ngồi,
    ván quyết toán có bot tự đánh. Chi tiết: `docs/NHAT-KY.md`.
- Mỗi bước deploy thẳng production (chính sách lab). Anh test; tôi kiểm bằng buồng lái và `verify.sh`.
- Phần chạm khung bàn ngoài 3 tệp đóng băng (vd. director đọc ảnh nhanh các bàn): tôi làm và báo lead, như lần can thiệp chia bài.

## 10. Câu hỏi cho chủ dự án — đã chốt (2026-10-28)

1. **Bot vào bàn khi nào?** ✅ Theo đề xuất: khi có người không phải bot đang chờ ở bàn còn ghế. Bàn mồi mặc định tắt.
2. **Lấp đầy bàn?** ✅ Theo đề xuất: lấp đầy; chỉnh trong admin.
3. **Sức chơi:** ✅ Theo đề xuất: thêm 2 mức thấp (Mốc, Mới tập), mặc định Cao thủ.
4. **Thứ tự game:** ✅ Theo đề xuất: Tiến Lên → Sâm → Mậu Binh → Liêng → Phỏm.
5. **Kho bot:** ✅ 300 bot, vốn rải 20 tr–500 tr (thêm tham số rải vốn). Tên theo quy tắc cũ, tránh trùng — đã có sẵn (§4.4).
6. **Ai được bài đẹp:** ✅ **TEST > BOT > USER**; VIP vẫn là user (§7.2). Thêm "BOT trước" và "Tuỳ chỉnh". Nhãn VIP thiết kế lại ở §11.
7. **Trần lỗ bot:** ✅ **CÓ, ~500K/ngày**, nhưng không phải để dừng bot mà để **kích hoạt chế độ gỡ lỗ** — bot ăn bài đẹp / ăn trắng
   tới khi gỡ xong. Thiết kế ở §12.
8. **Chat bot trong bàn bài:** ✅ Theo đề xuất: làm sau. Làm 2026-12-29 (§13).

## 11. Nhãn VIP (thiết kế theo yêu cầu chủ dự án)

**Vấn đề chủ dự án nêu (2026-10-28):** "nhãn vip chỉ là nhãn chỉ user đó là đại gia… nếu set user nhãn vip thì nó cũng như nhãn
user thôi tác dụng gì đâu… chưa rõ mục đích làm nhãn vip ở đây tác dụng gì."

**Kiểm 2026-10-28:**
- Nhãn là một danh sách đóng (`identity.player_label`, V034): user/bot/crowd 1–3 (trùng `kind`), marketing/admin/test/vip 4–7.
- Chỗ DUY NHẤT nhãn có tác dụng hôm nay là **bias chia bài** (`DealLevers.RankOf`). VIP ở hạng 1 (giữa BOT và USER).
- **Client KHÔNG có hệ thống hạng VIP** — grep `Client/assets/_restored_scripts` không có `vipLevel`/`vipPoint`/`vipExp`; chỉ có
  `vipLiveChatUrl` (một URL chat, không liên quan). Vậy "VIP" ở nền tảng mới chưa có nghĩa gì ngoài cái tag.

**Thiết kế (đề xuất):** tách VIP làm **hai thứ khác hẳn nhau**, đừng trộn:

1. **Nhãn VIP (admin tag)** — giữ như một nhãn để lọc/nhận dạng "đại gia" trong trang Người chơi. Trong bias nó = USER (hạng 0).
   Nếu một ngày chủ dự án muốn "đại gia thắng nhiều", dùng ô **Tuỳ chỉnh** ở §7.2 để gán cho nhãn VIP một hạng — không mặc định.
2. **Hạng VIP (hệ thống riêng, tương lai — V1, V2, V3…)** — đây mới là "mục đích" chủ dự án mơ hồ. Là một **thang bậc theo hoạt
   động** (turnover / tổng cược tích luỹ), mỗi bậc một quyền lợi (huy hiệu sảnh, hoàn trả, quà mốc…). Đây là tính năng riêng, cần:
   - thiết kế riêng (`THIET-KE-VIP.md` khi làm) — công thức lên hạng, quyền lợi, reset;
   - hầu như chắc chắn phải **thêm UI client** (client chưa có màn VIP) ⇒ việc lớn, không nằm trong làn bot này;
   - nguồn sự thật là turnover trong sổ; kind 3 (ảo) không bao giờ vào (`THIET-KE-BOT-CHUNG.md` §1.2).

**Chốt đề xuất:** làn bot này chỉ làm (1) — bỏ VIP khỏi thang bias mặc định. (2) để riêng, làm khi chủ dự án muốn hệ thống hạng
thật. Như vậy trả lời đúng câu "set nhãn vip giờ chả tác dụng gì": đúng vậy, và nó sẽ có tác dụng khi (2) được xây.

## 12. Trần lỗ ngày + chế độ gỡ lỗ (thiết kế theo yêu cầu chủ dự án)

**Yêu cầu (2026-10-28):** "có đặt trần lỗ bot mỗi ngày khoảng 500K, mà… nếu chạm lỗ 500K thì bot sẽ kích hoạt chế độ ăn user bài
tốt, hay ăn trắng gì đó để gỡ lại số tiền đã lỗ."

### 12.1 Ý nghĩa

- **Trần lỗ 500K là NGƯỠNG KÍCH HOẠT GỠ, không phải mức bot không bao giờ lỗ quá.** Một bot đang lỗ 400K rồi thua một ván 200K vẫn
  xuống −600K; từ ván SAU nó mới vào chế độ gỡ. Muốn trần cứng (bot không ván nào làm nó quá −500K) thì phải chặn mức cược hoặc
  không cho ngồi — xâm phạm hơn; đề xuất dùng nghĩa "ngưỡng kích hoạt" như chủ dự án mô tả.
- "Mỗi ngày" = ngày nghiệp vụ `Asia/Ho_Chi_Minh` (`BusinessCalendar`). Qua 00:00 VN, net ngày về 0, gỡ lỗ tự tắt.

### 12.2 Cơ chế

1. **Đo.** `CardBotDirector` (đã đọc DB mỗi 2 s) tính **net ngày** của mỗi bot nó đang cho ngồi: `SUM(net)` trên
   `game.card_round_seat` của bot đó, các ván đã quyết toán trong ngày nghiệp vụ. Nguồn là SỔ, không phải bộ đếm RAM (CLAUDE.md
   luật 12) — đọc rẻ, có index theo người + thời gian.
2. **Vào gỡ.** Net ngày ≤ −(trần lỗ) ⇒ bot vào trạng thái "đang gỡ".
3. **Khi đang gỡ, ở các ván bot đó tham gia**, `TableDealer` đẩy bộ chia theo cấu hình (reuse đúng cơ chế V093, không đường tiền mới):
   - **Nhẹ (bias — MẶC ĐỊNH, chủ dự án chốt 2026-10-28):** bot được hạng cao nhất bàn ⇒ bài đẹp nhất, nhưng vẫn phải chơi để
     thắng. Gỡ từ từ, kín; TLMN/Sâm/Phỏm không chắc thắng. Chủ dự án: "gỡ từ từ thôi, đừng gỡ bất chấp".
   - **Mạnh (set bài):** mỗi ván tự set cho bot bài mạnh nhất; nơi có "tới trắng / ăn trắng" thì set cái đó. Thắng chắc, gỡ nhanh —
     chỉ bật khi muốn gỡ gấp.
4. **Ra gỡ.** Net ngày ≥ ngưỡng ra (mặc định ≥ 0 — gỡ tới hoà). Admin chỉnh được (vd. "gỡ tới còn lỗ 100K").
5. **Ưu tiên:** set bài admin tự nhập (một ván) > gỡ lỗ > bias đứng > RNG. Lệnh tay của admin luôn thắng.

### 12.3 An toàn

- Chỉ đổi bộ chia; quyết toán vẫn sổ kép tổng 0. Mọi ván gỡ vào `card_deal_rigging` (cần gạt 3, `recover:light` / `recover:strong`),
  hiện ở "Ván đã can thiệp".
- Bàn toàn bot: gỡ lỗ là nước lờ (lấy của bot khác, tổng trong quỹ bot = 0). Đề xuất chỉ gỡ ở bàn có ghế không phải bot; bàn mồi thì
  bỏ qua.
- Hỏng thì đóng: đọc net lỗi ⇒ coi như chưa tới ngưỡng (không tự ý bật gỡ trên dữ liệu không chắc) **và** ghi log; không bao giờ
  đoán "chắc lỗ rồi" mà bật.

### 12.4 Ô admin (trong trang "Bot game bài", §7.1)

Trần lỗ ngày (xu, mặc định 500.000) · Chế độ gỡ (Tắt / Nhẹ / Mạnh, **mặc định Nhẹ**) · Gỡ tới đâu (net ngày ngưỡng ra, mặc định 0) ·
Chỉ gỡ ở bàn có người thật (mặc định bật). Mỗi cột CHECK trần trên trong DB.

### 12.5 Đã làm (2026-10-29) — chỗ khác thiết kế

| Thiết kế ghi | Mã làm | Vì sao |
|---|---|---|
| Director tính net ngày (§12.2.1) | `DealLevers` (cấp host, đọc DB mỗi 2 s) đọc net: `ICardDealLevers.NetsSinceAsync` — các ván đã quyết toán (status 2) của bot đang ngồi, từ 00:00 VN (`BusinessCalendar`), theo thứ tự kết thúc, chỉ ván có người được chia (từ 2026-10-30: ván dàn sẵn §4.8 không tính); quy tắc lấy từ cài đặt director đã đọc (`CardBotDirector.Settings()`) | Bộ chia hỏi `DealLevers` đồng bộ, không chờ; một chỗ đọc DB cho mọi cần gạt. Director đọc cài đặt lỗi ⇒ không còn cài đặt ⇒ không gỡ (đóng) |
| Net ngày = `SUM(net)` | Đi theo thứ tự ván: vào khi net ≤ −trần, ra khi net ≥ ngưỡng ra, ở giữa giữ nguyên (`BotRecovery.IsRecovering`) | Cần trạng thái trễ (vào −500K, ra 0) mà không giữ gì trong RAM: tính lại từ sổ mỗi lần đọc |
| Net "của bot" | Mọi game bài trong ngày; quy tắc (trần, chế độ, ngưỡng ra, chỉ bàn có người) là của game đang chia, và chỉ khi bot game đó đang bật | Ví bot là một; cài đặt theo game |
| Nhẹ = bias | MỌI ván của bot đang gỡ (không theo %): ứng viên đầu tiên mà bot mạnh hơn mọi ghế không gỡ (`DealChoice.Biased`, 64 ứng viên) | "Bài đẹp nhất bàn, vẫn phải đánh" — gỡ từ từ |
| Mạnh = set bài / ăn trắng | Mạnh nhất trong 200 bộ chia cho bot lỗ sâu nhất bàn (`DealChoice.Strongest`) — không tìm bài đích danh | Một luật cho cả 5 game; điểm mạnh của từng game đã xếp ăn trắng / tới trắng cao nhất |
| Nhật ký `recover:bot` | Cần gạt 3, mục tiêu `recover:light` / `recover:strong`; CHECK `(lever = 3) = (goal ~ '^recover:')` (V096) | Phân biệt hai chế độ ở "Ván đã can thiệp" |
| Đọc net lỗi ⇒ coi như chưa tới ngưỡng | Như thiết kế, và chỉ phần gỡ tắt: bias + set bài vẫn chạy (log `RecoveryNotRead`) | Lỗi một câu đọc không tắt các cần gạt khác |
| Chỉ gỡ ở bàn có người | Ghế "có người" = nhãn đã đọc và khác BOT; người vừa ngồi < 2 s (chưa đọc nhãn) chưa tính; mọi ghế đều đang gỡ ⇒ không gỡ | Phía đóng: không chắc có người thì không gỡ |

**Tệp chính:** `Tables/BotRecovery.cs`, `Tables/DealLevers.cs` (`RecoveryOf`, `RecoveringAsync`), `Tables/TableDealer.cs`
(`DealLever.Recovery`, `RecoveryMode`, `DealRecovery`, nhánh gỡ giữa set bài và bias), `CardBots/CardBotDirector.cs` (`Settings()`),
`Platform.Infrastructure/Tables/CardDealLevers.cs` (`NetsSinceAsync`), `V096_card_bot_recovery.sql`; admin `web/src/CardBots.tsx`
(bảng "Trần lỗ ngày và gỡ lỗ"), `web/src/CardDeal.tsx` (tên mục tiêu gỡ).

## 13. Bot nói chuyện trong bàn (chủ dự án chốt 2026-12-29)

Chủ duyệt: bot thỉnh thoảng nói vài câu theo ván như người gõ thật, bật tắt ở trang "Bot & bàn ảo", chỉ sửa máy chủ. Áp cho mười game bài đời
B: 6, 603, 604, 2001, 2002, 2004, 2005, 2007, 2008, 3001.

### 13.1 Khi nào nói

**Chỉ bàn có người chơi**, từ ván đầu tiên người đó được chia bài (hoặc từ câu đầu người đó gõ). Bàn toàn bot và ván dàn sẵn (§4.8) thì im. Sáu game
603, 2001, 2002, 2004, 2008, 3001 là bàn ẩn danh: client giấu tên và bong bóng chat tới đúng ván đó, nên nói sớm hơn cũng không ai thấy.

| Dịp | Bot nói | Khi nào |
|---|---|---|
| Người mới được chia bài | chào | 3–8 giây sau khi chia, 1–2 bot |
| Hết ván | thắng, thua, thắng lớn, thua lớn, chuỗi từ ba ván, gỡ được sau chuỗi thua | **sau khi trang chiếu xong kết quả** (Mậu Binh nửa phút); mỗi ván nhiều nhất 2 bot, 3 nếu bàn từ 4 bot |
| Người khác thắng lớn, người chơi thua lớn | khen, an ủi | sau các câu trên |
| Bàn im 10 giây giữa ván (Mậu Binh 35), hoặc 12 giây chưa ai bắt đầu | giục | 110 giây một lần |
| Có câu hiểu được trong khung chat | trả lời | người viết: 85 %, cách nhau 7 giây; bot viết: 15 %, cách nhau 40 giây |
| Không có dịp nào | câu vu vơ, theo giờ trong ngày và theo game | khi bàn còn nợ câu |
| Vào bàn, rời bàn có người | chào, tạm biệt | khoảng một nửa số lần |

**Nhịp là của MỘT bàn**, không phải của cả game: bàn nợ `chat_per_hour` câu mỗi giờ (một bot thì một phần ba, hai bot hai phần ba), để dành tối đa 3
câu, nói một câu trừ một. Nợ càng ít bot càng ít nói về ván, nên ván 20 giây hay 100 giây đều ra đúng số đã đặt. Bot nào hay nói, bot nào ít nói là cố
định theo mã người chơi.

### 13.2 Nói gì, không nói gì

- Câu ghép từ mẫu (`CardBotLines`) rồi gõ bằng "tay" riêng của từng bot (`ChatHand`): có dấu, không dấu, viết tắt, gõ sai. 60 câu và 24 mẫu gần nhất
  của cả máy chủ không nói lại; không câu nào trùng câu nhanh của client.
- 🔴 **Không bao giờ nói về bài**: bài mình, bài được nhìn (§4.9), nước sắp đánh. Bộ nói chỉ nhận `TableRoundSeen`: ai được chia, ai thắng thua bao
  nhiêu; trong đó không có lá bài nào.
- Số tiền trong câu là tiền thắng thua thật của chính bot đó ở ván vừa xong.
- Câu có "bot", "auto", "robot", "tool", "hack": không bot nào trả lời, và không câu nào nhận mình là người.
- 🔴 Mỗi câu tối đa 40 ký tự và 6 "chữ số" theo cách đếm của client (`CheckContentChatInvalid.ts` đếm cả chữ "hai", "ba", "bảy"…): đủ 7 thì client giấu
  câu và giấu luôn người viết 10 phút. Thêm mẫu câu thì chạy `CardBotLinesTests`.

### 13.3 Đường đi

- `CardBotTalk` (một cái mỗi máy chủ) quyết định ai nói, khi nào, nói gì; nó không có vòng lặp riêng. Mỗi ghế bot (`CardBotSeat`) hỏi nó trong vòng của
  mình, rồi gửi lệnh `102` như trang của người chơi.
- Bàn báo cho ghế máy sau khi đã kể cho cả bàn: `IMachineWatch.SeeRound(TableRoundSeen)` lúc chia ván và lúc bày kết quả.
- Người chơi đọc chat ở **bong bóng tại ghế**, năm giây một câu. Khung "Tán gẫu" của client chỉ có ô gõ, hình và câu nhanh.
- Bàn giữ 30 câu cuối trong RAM (`TablePolicy.ChatKept`, không lưu DB) và gửi ở ô `cH` của `202` đời B. 🔴 Client của cả hai cổng nhận ô này mà
  **chưa vẽ** ở bàn bài: prefab của khung "Tán gẫu" không gắn `ChatController` (`T071/CardGameTableController.ts:317-325`). Muốn vào lại bàn mà thấy
  câu cũ thì phải vá client.

### 13.4 Chỉnh ở đâu

- Trang Hệ thống › Bot & bàn ảo → chọn game bài → mục Chat: công tắc, và "Câu mỗi giờ của một bàn". V1132 bật sẵn mười game, 90 câu mỗi giờ. Tắt "Hiện
  bot" cũng im. Bot bị admin cấm chat thì im.
- Máy phát triển không đọc cài đặt bot từ DB: `CardBots:ChatPerHour` (mặc định 0, im).

### 13.5 Số đo và phép kiểm

- "Thắng lớn", "thua lớn" theo mức cược, khoảng một phần mười số ván thắng và số ván thua (Hitclub, 26–29/12): `CardBotTalk.Great`.

  | Game | 6 | 603 | 604 | 2001 | 2002 | 2004 | 2005 | 2007 | 2008 | 3001 |
  |---|---|---|---|---|---|---|---|---|---|---|
  | Thắng từ | 10 | 18 | 2,9 | 30 | 35 | 19 | 3,9 | 5,5 | 5,8 | 3,5 |
  | Thua từ | 8 | 8 | 2 | 24 | 25 | 13 | 3 | 3 | 5 | 3 |

- Nhịp đo bằng đồng hồ ảo (`CardBotTalkTests`): đặt 90 câu mỗi giờ thì ván 15, 45 hay 100 giây đều ra 78–102 câu; đặt 30 ra 24–36, đặt 240 ra 200–255.
- Bộ lọc thật của hai client chạy trên 299.470 câu: không câu nào bị giấu, nhiều nhất 6 "chữ số".
- `CardBotLinesTests` (lời), `CardBotTalkTests` (khi nào nói), `CardBotTableTests` (bàn thật, bot thật), `TableMachineSeatTests` (`SeeRound`),
  `TableChatAndReportTests` (`cH`), `CardBotTalkSettingsMigrationTests` (V1132). `CardBotSightTests` đọc mã: bộ nói
  không nhắc tới thứ gì mang lá bài.
