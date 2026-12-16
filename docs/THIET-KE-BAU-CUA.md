# Thiết kế — BẦU CUA "Lộc Thú" (gid 16), đi hết đường tiền

Trạng thái: **CHỜ CHỦ DỰ ÁN DUYỆT**. Q1 (làm gid 16 trước) và Q2 (tỷ lệ trả + phế) đã duyệt 2026-10-15. Còn Q3–Q7 (phần người
chơi thấy) đề xuất ở §10, xin duyệt. Hợp đồng dây: `docs/HOP-DONG-BAU-CUA.md`. Luật thuần: `backend/src/Games.BauCua` (A.3 xong,
commit `7af65fb`). Khuôn: `docs/THIET-KE-SICBO.md` (nhà cái, 3 xúc xắc).

## 0. Tóm tắt

Bê game **Bầu Cua Lộc Thú** (bundle `baucualocthu`, gid 16, icon chính ở sảnh) lên nền tảng mới. Game **nhà cái ăn/thua** 3 xúc
xắc 6 con vật, cùng họ Sicbo/Tài Xỉu. Backend chép khuôn Sicbo: luật thuần + bảng ván riêng + ký quỹ theo ván + người lái +
người kể + đối soát riêng. Khác Sicbo ở **giao thức**: Bầu Cua nói **Simms** (WebSocket thô, `[type,zone,target,{cmd}]`), KHÔNG
phải cc30. gid 16 đi qua **endpoint Dual dùng chung** (`ws_dual`) với Xóc Đĩa Tứ Linh — cổng Dual do phiên Xóc Đĩa (server-58)
dựng game-agnostic, Bầu Cua **cắm plug-in** (lead điều phối). Kết quả gieo bằng **RNG mật mã lúc MỞ ván**; admin set kết quả qua P8 (đợi).
Giai đoạn lab: chỉ xu ảo.

## 1. Phạm vi

- **Làm trước (chốt Q1): `baucualocthu` gid 16 "Bầu Cua Lộc Thú"** — icon chính (`available-games.json:22`, position 1).
- Sau: `baucua` gid 12 (endpoint riêng `ws_bc`, model phòng — lead quyết có nhập khung bàn-bài P6 không); rồi bản
  **livestream** gid 323 (video người lắc, bonus nhiều mức — cần luồng livestream riêng).
- 🔴 Luật thuần (`Games.BauCua`) và lõi ván viết để **dùng lại được** cho gid 12 và bản live: không gắn chết vào giao diện gid 16.
- 🔴 **Đặt tên (chủ dự án chốt 2026-10-15, `CLAUDE.md` "Họ game và bản game"):** `BauCua` trần = họ game (luật, bảng ván, sổ
  cái, nén — dùng chung gid 16/12/323). **ĐÃ TÁCH 2026-10-16, trước mọi mã gid 12 (nhánh `baucua/split`):** tầng họ
  (`Games/BauCua/`, `Platform.Infrastructure/Games/BauCua/`, `Platform.Protocol/BauCua/BauCuaStake.cs`) không ghi gid — bộ lưu
  ván và lịch sử nhận gid (`IBauCuaRoundStore.GameId`), `BauCuaOptions` mang gid của bản. Mã riêng Lộc Thú ở
  `Games/BauCua/LocThu/` + `Platform.Protocol/BauCua/LocThu/`, tên `BauCuaLocThu…` (khung Dual, lệnh, người kể, watch, máy xèng,
  Vinh danh ảo, bot chat, `BauCuaLocThuWire.GameId = 16`, `BauCuaLocThuOptions.Production`); bản thường sẽ vào `…/Classic/`.
  Khoá bàn ảo `BauCua:Bots:*` giữ tên cũ — là của Lộc Thú, dòng compose viết thẳng không đổi; bản thường có khoá riêng.
  Bản live sẽ thêm lớp bonus (×1.5…×500) chồng lên cùng luật nền — không làm bây giờ.

## 2. Sự thật nền (dẫn `file:dòng` ở hợp đồng)

- **Giao thức:** Simms, zone `"ShakeDisk"` + plugin `"BauCuaPlugin"` + lọc gid 16; cược cộng dồn từng cửa (`eid` 0..5, `v`);
  opcode ván `GameBCStruct` 900–912 (client dùng `SELF_BET=900`, `BET_MULTI=1953`; nhận `OTHERS_BET=901`, `START_GAME=904`,
  `FINISH_GAME=907`, `PAY_MONEY=908`); vào bàn `SUBSCRIBE_INFO=1950`; lịch sử cược `GET_BET_HISTORY=1954`; vinh danh
  `FETCH_TOP=1960` `t="BET"`; hũ `INGAME_JACKPOT=206`/`FETCH_JP_HISTORY=1963`/`JACKPOT_IN_GAME_DUAL=10000`.
- **Xác thực:** `wsToken` (trên URL) + `signature` + `loginInfo` trong khung LogIn. 🔴 **R14 đã trung hoà** (vá P3 đặt
  `GameConfigManager.password=""`): server auth bằng wsToken/signature, **không đọc/lưu/log** ô password index[3]. Không vá client.
- **Server dùng lại được:** lõi sổ cái (P1), `PostWithinLockedAsync` (P5), khuôn `RoundDriver`/`Narrator`/`RoundStore` của
  Tài Xỉu/Sicbo, công tắc game, đối soát khung. Cổng Simms cho gid 16 = **plug-in trong cổng Dual của server-58** (chưa tự dựng).

## 3. Kiến trúc

Chép khuôn Sicbo, viết **bên cạnh** (không tách lõi chung lúc này — luật bàn giao):
- `backend/src/Games.BauCua` — luật thuần (XONG).
- `backend/src/Platform.Infrastructure/Games/BauCua/BauCuaRoundStore` — bảng ván + ký quỹ + quyết toán trong một giao dịch.
- `backend/src/Platform.GameHost/Games/BauCua/` — tầng họ: người lái (`BauCuaDriver`), bộ ghi cược (`BauCuaBetWriter`), ván
  như host đọc (`BauCuaRoundView`), bàn ảo (`BauCuaCrowd`/`BauCuaVirtualPlan`/`BauCuaVirtualTable`); `LocThu/` — người kể
  (`BauCuaLocThuNarrator`), lệnh và **plug-in** cắm vào cổng Dual (`BauCuaLocThuDualGame`), Vinh danh ảo, bot chat.
- `backend/src/Platform.Protocol/BauCua/` — `BauCuaStake`/`BauCuaDice` (họ); `LocThu/` — khung dây + khung vàng của Lộc Thú.
- Một tiến trình gamehost giữ bàn; định tuyến theo (zone `"ShakeDisk"`, plugin `"BauCuaPlugin"`, gid 16).

## 4. Thiết kế chi tiết

### 4.1 Luật & tham số (Q2 DUYỆT)
- 6 cửa = 6 con vật (`eid` 0..5: Nai/Bầu/Gà/Cá/Cua/Tôm). 3 xúc xắc (Q8: **3 xúc xắc**, gid 16 không có con thứ 4).
- Tỷ lệ trả: trùng **1/2/3 mặt → trả 2×/3×/4×** (gồm vốn); không trùng → thua. **Phế 0%** — biên nhà cái trong tỷ lệ: mỗi cửa
  hoàn **199/216 ⇒ RTP 92,13%, nhà cái ~7,87%**. Đã test vét cạn 216×6 + đột biến 7/7 (A.3).
- Không cửa phụ, không bonus ở bản thường (bonus là của bản live).

### 4.2 Lịch một ván (đồng hồ DB; khớp client)
Client `START_GAME` đếm **20 s** cứng (`BauCuaController.startCountDown(20)`), dừng cược trước `stopBetSecond`; vào giữa ván dùng
`rmT` của server. ⇒ cửa sổ cược **20 s** để khớp thanh đếm client. Đề xuất pha (tinh chỉnh ở pha B, đo với client thật):
**Mở ~2 s → Cược 20 s → Khoá + gieo kết quả đã chốt lúc mở → Kết quả/trả thưởng ~8 s → ván mới** (~30 s/ván). Mốc thời gian là
cấu hình, không hardcode.

### 4.3 Lược đồ (migration — số V0xx đánh lúc gộp, mốc EF muộn hơn mọi migration trên `main`)
- Bảng ván riêng `game.baucua_round` (khuôn `game.sicbo_round`): máy trạng thái `open→closed→settled`, `open→voiding→voided`;
  trigger cấm bước sai; chỉ mục "một ván sống" mỗi game. Kết quả (3 con) **lưu lúc MỞ**.
- Ký quỹ: `AccountKind` **23** (`BauCuaRoundEscrow`); tham chiếu `LedgerReferenceKind` **7** (`BauCuaRound`).
- Giao dịch: **dùng lại** `Bet 20 / Settle 21 / VoidRefund 22` (không thêm loại mới — nén sổ cái P7b từ chối loại lạ, LDG08).
- Công tắc game gid 16 chèn trạng thái **ĐÓNG**; chủ dự án mở bằng `worker game-switch 16 open`.
- `game-status`/probe đọc bảng ván của chính game (bài học Sicbo: game mới có bảng ván riêng phải nối vào game-status).

### 4.4 Đường tiền (CLAUDE.md §3 — không thương lượng)
- Cược: GOM LÔ mỗi host, ký quỹ/ván qua `PostWithinLockedAsync`; khoá chống trùng theo (người, ván, idx); số dư đọc trong giao
  dịch có khoá; `betAmount` của Bầu Cua là **số cộng thêm từng cửa** (Simms, KHÁC cc30 nơi là TỔNG — xác nhận ở §4.5).
- Đóng cược KHÔNG tiền (đóng băng + lưu kết quả từng người). Quyết toán **một giao dịch nhiều bút toán** ở cuối pha kết quả:
  thu cửa thua, trả cửa thắng theo `RoundRules.Settle`, phế 0%. Tổng bằng 0, tới từng đồng (A.3 đã chứng minh).
- Chỉ báo "thắng" ra client **sau COMMIT**. Mọi số ≤ 2^53−1 (client JS).
- Set kết quả / set cầu qua admin: chưa làm, đợi P8. Hệ chạy xu ảo, chỉ tài khoản chủ dự án vào được.

### 4.5 Đặt cược (xác minh ở pha B)
- Lệnh `SELF_BET(900) {eid, v}` và `BET_MULTI(1953) {bs:[{eid,b}]}`. 🔴 **Phải đọc client xác nhận `v`/`b` là SỐ CỘNG THÊM
  hay TỔNG trên cửa** (Sicbo từng thu thừa vì hiểu nhầm — bài học `sicbo-cc30-trinh-sat`). Simms kiểu Tài Xỉu thường là cộng
  thêm, nhưng PHẢI kiểm `BauCuaController` trước khi cài bộ ghi cược.
- Trần mỗi cửa / min / chip: §10 Q5.

### 4.6 Người lái, khôi phục, xả
Khuôn `RoundDriver` của Tài Xỉu/Sicbo: giữ quyền thuê (`game.lease`, rào epoch), vòng bước + keepalive độc lập; khôi phục ván dở
khi khởi động; xả SIGTERM êm (không mở ván mới, quyết toán/huỷ-hoàn ván dở rồi thoát). Người kể ở MỌI gamehost (hỏi DB ~250 ms +
gợi ý bus).

### 4.7 Cổng (plug-in Dual) — lead điều phối
gid 16 cắm vào **cổng Dual game-agnostic** do server-58 dựng (`Games/Dual/**`): cổng lo transport/framing/handshake/auth/định
tuyến; Bầu Cua cài **handler plug-in** cho `SUBSCRIBE_INFO`, `SELF_BET`, `BET_MULTI`, `START_GAME`/`FINISH_GAME`/`PAY_MONEY`,
chat, lịch sử, vinh danh. Tôi review "hợp đồng plug-in" của server-58 trước khi họ code; §4 hợp đồng giữ FACTS Dual. **Không tự
viết mã cổng Dual.**

### 4.8 Người kể
Khuôn `SicboNarrator`/`TaiXiuNarrator`: đọc DB theo nhịp, phát khung bàn (`INGAME_JOIN_TABLE_INFOS`, trạng thái ván, cược cả bàn,
kết quả `FINISH_GAME`, trả thưởng `PAY_MONEY`), bản riêng từng người (cược/thắng của mình). Phiên bản tăng ngặt; nối lại gửi ảnh chụp.

### 4.9 Đối soát
`LedgerReconciler.BauCua.cs` + nhánh enum trong `ReconciliationReport` (tệp dùng chung — thêm, giữ cả hai phía lúc gộp). Quét ván
`game.baucua_round`: Σ bút toán = 0, ký quỹ rỗng sau quyết toán, vị thế từng người khớp ví. Thêm Bầu Cua vào `LiveMigrationTests`.
Từ 16/12 thêm `BauCuaRoundReturnsFollowItsDiceAndCells`: mỗi ván đã trả, mọi bản, `returned` phải bằng tiền tính lại bằng SQL từ xúc xắc
đã lưu (và ô thưởng nếu có; tỉ lệ viết trong câu, không đọc `Paytable`). Lý do: trả sai bội số thì lưu và ghi sổ cùng số sai, các phép
kiểm khác không thấy. Hũ không bao giờ nằm trong `returned` (Mô hình A không đi qua sổ; hũ bản 2 trả bằng giao dịch riêng).
Cũng 16/12 thêm `BauCuaPopSharedEveryWalletOnItsGate` (docs/THIET-KE-HU.md §9): lần nổ đã nổ, từng người cược cửa nổ có đúng một suất
người thật bằng tổng cược của mình ở cửa đó, và không suất người thật nào của ai khác. Lý do: chia sót hay chia nhầm cửa thì giao dịch
hũ vẫn khớp các dòng suất, tiền trả vẫn khớp xí ngầu, chỉ phép này thấy.
Cũng 16/12 thêm `BauCuaFourCellsAlikeExactlyWhenPopped`, phép **vận hành** (không chặn nén sổ cái): ván có bốn ô (2012) trùng cả bốn
khi và chỉ khi lần nổ của ván đã nổ, và trùng đúng con của cửa nổ. V640 không viết được luật này trên dòng (lần nổ nằm ở `game.jackpot_pop`).
Bốn ô không chuyển tiền (bể hũ và các suất đã có phép sổ sách); lệch nghĩa là client chiếu một lần nổ không ai được trả, hoặc trả hũ mà
không chiếu.
Khi store xong: gửi lead **bảng ván + loại tham chiếu/ký quỹ + nghĩa vị thế** (cược/trả/huỷ/hoàn) để lead đưa vào nén/thống kê P7b.

### 4.10 Công tắc, vận hành
Công tắc gid 16 (mở/đóng/bảo trì); mốc ngày 00:00 VN; số đo meter `Platform.Games`. Triển khai theo luật lab: CI (mã tiền) →
ping lead chờ trả lời → ff + `deploy --without-staging` → probe + đối soát.

### 4.11 Bàn ảo + bot chat + Vinh danh có bot — §10 Q4/Q7 (CHỦ DỰ ÁN DUYỆT 2026-10-15/16; mã xong trên `baucua/vt`)
Duyệt: bàn ảo **như Sicbo**, **gần 100 người** cho đông (không cần y live), bot chat **thưa**, **Vinh danh có bot như Tài Xỉu**.
🔴 **Chủ dự án 2026-10-16 (mẫu chung `docs/THIET-KE-BOT-CHUNG.md` §3.1, loại 1, nguồn ghế (b)):** bot ví (kind 2) CHỈ cho game bài —
mọi người ảo ở bàn Bầu Cua là **TÊN kind 3** (không ví, không đăng nhập), lớp bot chia tên giữa các game (`CrowdNames`, một tên một
nơi một lúc); tiền và cược của họ ẢO: không dòng DB, không sổ cái, không đổi tiền ai — Bầu Cua là nhà cái trả từng cửa độc lập, cược
ảo chỉ để NHÌN. Hình dạng theo số đo live (§11). (Đã thay, đừng dựng lại: khách từ bot kind 2, "một bot một game" qua
`Bots:ActiveGames`, nhóm bot ví ngồi ghế, dàn lại ví.)
- **Phòng (người kể):** người thật đang xem trên host (vàng đọc sổ cái) + khách ảo (vàng ảo trong bộ nhớ host). 202 liệt kê HẾT như
  live (`ruc` 0): client tự xếp 8 người GIÀU NHẤT vào ghế (prefab `playerViews` = 8) ở mỗi START_GAME, người còn lại vào danh sách
  người online; khách vào/ra báo bằng khung 200 `t:1`/`t:2` ở đầu ván.
- **Tên ghế** (`CrowdNames` Seats; compose `Crowd__Uses__16__Seats__Size "14"`, `__StayMinutes "14"`): 14 tên luôn có (không co theo
  giờ), mỗi tên ở ~14 phút ⇒ ghế đổi **≈ 0,6/ván như Sunwin** (chủ dự án: "Tốc độ đổi ghế như sunwin"; live 0,62 — Phụ lục A); tiền
  `BauCuaVirtualPlan.SeatMoney`: **20–200 tr** rải đều theo log (chủ dự án chọn A; ghế live trung vị 6,4 tr), tròn nghìn, rút từ id.
- **Khách đứng** (`CrowdNames` Guests; `Crowd__Uses__16__Guests__Size "90"`, `__StayMinutes "6.4"`): 90 × độ đầy giờ đó (`BotAudience`
  16), mỗi tên ở ~6,4 phút (~12 ván, live ~3,5/43 vào/ra mỗi ván); tiền theo phân vị live (20% = 0, trung vị 100K, đỉnh 120 tr) — CHẶN
  DƯỚI tên ghế nghèo nhất có mặt, ở mỗi đầu ván (đến giàu hơn hay thắng vượt thì về dưới). Mô phỏng 15.000 tên: 21h ~100 người, 4h ~42,
  ghế đổi 0,56/ván (`BauCuaVirtualTableTests`).
- **Sàn cược ghế** (như Sicbo): khách ngồi ghế không cược xuống dưới người đứng giàu nhất — khách đứng, tên ghế chưa vào top 8, người
  thật đang xem (vàng đọc lúc đầu ván). Chặt LÚC CƯỢC; khách đứng Bầu Cua cũng cược (như live) nên sau 908 người đứng thắng lớn có thể
  vượt ghế tới START_GAME kế, khi client xếp lại — như bàn live.
- **Cược ảo:** ~44 % khách cược mỗi ván (live 19/43); 1–9 lượt mỗi người (trung vị 4); mệnh giá theo bảng live (1K 28 %, 10K 24 %,
  5K 19 %, 100K 7 %, 50K 6 %, 20K 5 %, …); cửa theo tỉ lệ live (Cua 38 %, Nai 17 %, Cá 14 %, Bầu 13 %, Gà 11 %, Tôm 7 %); rải theo
  dốc live; không vượt vàng ảo. Kể trong 901 cùng cược thật: `ets` = thật + ảo, `ps` = người có chip mới; nhịp 901 **400 ms** như live.
- **Trả:** tiền khách thắng tính bằng xúc xắc thật qua `Paytable` (như Sicbo); 908 `ps` gồm khách được trả, `ew` gồm uid khách.
- **Thuần, tất định:** tên ở bàn (CrowdNames), tiền đến bàn và kế hoạch cược là hàm thuần của (ván, tên, giờ) — mọi host vẽ cùng một
  bàn (khác nhau chỉ ở sàn cược ghế, vì người thật đang xem mỗi host một khác).
- **Bot chat** (`BauCuaLocThuBotChatter`): khách có mặt nói thưa (trần 15 dòng/giờ cả bàn, cụm 2; ~9–15 dòng/giờ), gọi con vật lúc chip đầu,
  khen/than sau 908, câu vu vơ mỗi 8–16 phút; 9/12 câu nhanh của client + emo theo tâm trạng; qua 102 dưới id của khách.
- **Vinh danh:** khuôn `SicboVirtualTop`: tối đa 20 "người đua" của ngày = tên `CrowdNames` Racers (`Crowd__Uses__16__Racers__Size
  "20"`) — không bao giờ ở bàn hôm đó; xếp chung với người thật theo tiền. Quy mô theo bảng live (22:00: người đầu 13,2 tr, người thứ 10
  2,6 tr ≈ hạng^-0,7): người đầu cuối ngày 15–40 tr.
  🔴 **Quyết định của chủ dự án (như Sicbo `d2e0c04`, đừng "sửa" lại):** số tiền bịa CHỈ xuất hiện trong câu trả lời Vinh danh
  (1960) của Bầu Cua — không bao giờ trong chat, thông báo, bảng xếp hạng khác, lịch sử, bot-report, VIP hay bất cứ thứ gì được
  lưu; người thật luôn giữ số thật của họ. Công tắc riêng `VirtualTopEnabled`.
- **Bất biến (lead):** tiền ảo chỉ trong bộ nhớ host — test: một ván có khách ghi **0 dòng khách** (không baucua_bet, không
  baucua_round_player, không sổ cái); đối soát và P7b chỉ thấy người thật. Danh sách tên đọc (`ReadCrowdIdentitiesAsync`) bỏ quỹ đám
  đông (kind 3 có tiền thật — CrowdNames không biết) và tài khoản test.
- **Công tắc** `BauCua:Bots:Enabled` / `ChatEnabled` / `ChatPerHour` / `VirtualTopEnabled` — mặc định TẮT trong mã. Production: bàn
  ảo `"true"` VIẾT THẲNG trong `deploy/compose.yml` cạnh các dòng `Crowd__Uses__16__*` (lead: đổi cùng nhau trong một commit); chat và
  Vinh danh qua `.env`, mặc định bật, chỉ chạy khi bàn bật. Bàn bật mà thiếu `Crowd:Uses:16` ⇒ log Error lúc khởi động, bàn không ai.
  Trình tự bật/tắt + kiểm sau deploy: `docs/VAN-HANH.md` §17 "Bàn ảo Bầu Cua".
- **Mã:** riêng Lộc Thú, ở `Games/BauCua/LocThu/` từ khi tách (2026-10-16; quy tắc họ/bản, `0dfd1a5`).
### 4.12 Hũ "Lộc Thú" — §10 Q3
### 4.13 Vinh danh — §10 Q7

## 5. Vá client
- R14: **không cần vá** (đã trung hoà, §2).
- Có thể cần (xác minh pha B): khoá cấu hình để client gid 16 trỏ endpoint của ta (như Sicbo vá `endpoints.json` cho cc30) —
  nhưng Bầu Cua dùng `NetworkStandaloneBrigde` + config `shakedisk_ws_url`/`ws_dual`; kiểm xem server config đã đủ chưa. Mọi vá ghi
  `docs/VA-CLIENT.md`, build từ **worktree client sạch** (không build ở `C:\SourceCode\Client`).
- Atlas: chạy `tools/fix-atlas-frame-keys.py` trên bundle `baucualocthu` phải ra 0 (bẫy khung atlas của bundle bê sau).

## 6. Kiểm chứng
- Luật thuần: vét cạn 216×6 + quyết toán + đột biến (XONG, A.3).
- Store/quyết toán: test trên PostgreSQL thật (đua song song, chết giữa chừng, gửi lại), đột biến ≤12 mã tiền mới.
- Cổng/khung: mỗi loại khung đi thật đầu–cuối; e2e `e2e/baucua-flow` (khuôn `sicbo-flow`) với client thật, 2 người lệch tiền tới
  từng đồng. Soát đối kháng **1 vòng** cho module tiền mới (store/quyết toán).

## 7. Lộ trình con (sau khi duyệt thiết kế)
B1 migration (V0xx, switch ĐÓNG, kind 7/23) → B2 store + quyết toán → B3 người lái → B4 người kể + plug-in cổng Dual (chờ hợp
đồng plug-in server-58) → B5 bộ ghi cược + REST (lịch sử/vinh danh) → B6 đối soát + e2e → B7 vá client nếu cần.
C: CI → lead đồng ý → ff + deploy → chủ dự án mở gid 16 → kiểm client thật → gửi lead thông tin P7b.

## 8. Rủi ro
- `betAmount` cộng-thêm vs TỔNG (§4.5) — kiểm client trước khi cài bộ ghi cược, kẻo thu sai (bài học Sicbo).
- Cổng Dual dùng chung: phụ thuộc lịch server-58; không rò khung chéo gid 14↔16 (đã ghi vào hợp đồng plug-in).
- Máy xèng "Lộc Thú" khi tắt hũ: phải chắc client vẫn render bình thường (như hũ tắt của Sicbo) — kiểm pha B.

## 9. Đụng tệp dùng chung (báo lead/giữ cả hai phía lúc gộp)
`Platform.Core/Ledger/LedgerPrimitives.cs` (chỉ thêm số 7/23), `Platform.slnx` (ĐÃ thêm), `backend/Dockerfile` (COPY khi GameHost
ref Games.BauCua — pha B), đăng ký game trong GameHost + `availableGames`, `deploy/compose.yml` (cờ), `ReconciliationReport` enum
+ `LedgerReconciler.BauCua.cs`, `LiveMigrationTests`, `DependencyRulesTests.GameRuleProjects` (ĐÃ thêm), `CLAUDE.md` thuật ngữ
(ĐÃ thêm), `NHAT-KY.md`.

## 10. Quyết định

### Chủ dự án đã chốt
- **Q1 (2026-10-15):** làm `baucualocthu` gid 16 "Bầu Cua Lộc Thú" trước.
- **Q2 (2026-10-15):** tỷ lệ trả cổ điển 1/2/3 mặt → 2×/3×/4× (gồm vốn), **phế 0%** (biên nhà cái ~7,87% trong tỷ lệ).

### Xin chủ dự án duyệt (phần người chơi thấy)
- **Q3 — Hũ "Lộc Thú":** đề xuất **V1 KHÔNG hũ tiền thật** (máy xèng để trang trí như hũ tắt của Sicbo; server không gửi nổ hũ).
  Hũ thật là tính năng riêng (cần quỹ hũ + điều kiện nổ + tài khoản sổ cái) — làm sau nếu muốn. Đồng ý tắt hũ V1?
  → **V2 (chủ dự án chốt 2026-10-18): CÓ hũ, cả hai bản** — `docs/THIET-KE-HU.md` Mô hình A: chỉ nổ khi admin set (không tự nổ), cổng
  Chặt, khách ảo chia; mã ở nhánh riêng `baucua/jackpot` (lead không gộp); dây `docs/HOP-DONG-BAU-CUA.md` §10.
- **Q4 — Bot / bàn đông:** đề xuất **giống Sicbo: bàn ảo CHỈ HIỂN THỊ** (bot ngồi ghế + đám đông, tiền ảo, KHÔNG cược tiền thật,
  không vào sổ cái) + **bot chat**; dùng lớp bot dùng chung (phối hợp phiên bot server-17). Đồng ý?
- **Q5 — Mức cược:** đề xuất min **1.000**; chip theo client Lộc Thú (`1K,5K,10K,50K,100K,500K,1tr,5tr,10tr,20tr,50tr,100tr,500tr`);
  **trần mỗi cửa/người/ván 100.000.000**. Chủ dự án chốt con số (nhất là trần)?
- **Q6 — Thời lượng:** cược **20 s** (khớp thanh đếm client) + kết quả ~8 s (~30 s/ván). Đồng ý? → **Đổi 2026-10-15 (chủ dự án duyệt,
  theo số đo live §11): 32 s/ván** — mở 3 + cược 20 + khoá 0,5 → kết quả 23,5 s → trả 25,5 s → ván kế 32 s.
- **Q7 — Vinh danh (top người cược):** đề xuất **V1 chỉ người thật**; thêm "đại gia ảo" có công tắc như Sicbo sau nếu muốn. Đồng ý?

### Agent tự chọn (kỹ thuật, nêu lý do)
- Bảng ván riêng + ký quỹ kind 23/ref 7 (đối soát Tài Xỉu/Sicbo quét mọi `game.round` không lọc game_id ⇒ tách bảng là sạch nhất).
- Kết quả gieo lúc MỞ bằng RNG mật mã (commit-reveal MD5); admin set kết quả qua P8 (đợi).
- Quyết toán một giao dịch ở cuối pha kết quả (client tự hỏi lại trạng thái — không lộ kết quả sớm).
- Simms wire cho gid 16 = plug-in trong cổng Dual của server-58 (không tách lõi chung; lead điều phối).

## 11. Phụ lục A — Bàn live Sunwin Bầu Cua Lộc Thú (đo 2026-10-15)

**Cách đo:** Chromium riêng qua proxy lối ra VN của chủ dự án (chỉ trong biến môi trường của tiến trình); chủ dự án tự đăng nhập
và mở game, agent chỉ ghi khung nhận được (khung gửi: chỉ số lệnh). Socket Dual live: `wss://xdtl.<miền>/websocket`, khung JSON
văn bản. **28 ván trọn, 21:45–22:00 giờ VN**, chỉ xem, không cược. Tệp ghi (có tên người chơi khác) để ngoài repo; dưới đây chỉ
số tổng hợp. Script: `analyze.py` trong scratchpad phiên (cùng chỗ tệp ghi).

| Đo | Live |
|---|---|
| Nhịp ván | **32,1 s** đều (p10–p90 đều 32); START 0 s → cược thấy từ ~3,8 s tới ~21,9 s → **kết quả 907 ở 23,0 s** (đúng lúc đếm ngược client hết) → **trả 908 ở 25,1 s** → ván kế 32,1 s |
| Tiền mỗi ván lúc khoá | trung vị **1,52 tr** (p10 1,21 tr · p90 3,44 tr), σ log 0,45 |
| Tỉ lệ theo cửa | Cua **38 %** · Nai 17 % · Cá 14 % · Bầu 13 % · Gà 11 % · Tôm 7 %; trung vị Cua 522K, các cửa khác 122K–253K, σ log mỗi cửa 0,56–0,98 |
| Dốc tiền | 10 % thời gian → 9 % tiền · 25 % → 20 % · 50 % → 36 % · 80 % → 65 % · 90 % → 82 % |
| Khung 901 | ~36/ván, cách nhau trung vị **405 ms** (p10 360 · p90 817) |
| Lượt chip (`ps[].b[]`: một cửa, một số tiền) | ~**90/ván**; mỗi người cược trung vị 4 lượt (p90 9); mệnh giá hay gặp: 1K 28 % · 10K 24 % · 5K 19 % · 100K 7 % · 50K 6 % · 20K 5 % · 15K/2K/3K ~3 % · hiếm 500K/1 tr |
| Người cược mỗi ván | trung vị **19** (p10 16 · p90 21) |
| Người ở bàn (202 `ps`) | **42–44, liệt kê HẾT, `ruc` = 0**; tiền: trung vị ~92K, p75 2,2 tr, p90 6,6 tr, cao nhất ~45 tr; 8 người giàu nhất 45 / 12 / 8 / 7 / 6 / 5 / 5 / 3 tr |
| Ghế (dựng lại theo luật client: 8 người giàu nhất lúc mỗi START_GAME, vàng theo 202/200/901/908; 30 lần, 36–48 người ở bàn; `seats.py`) | giàu nhất 44,6–95,6 tr (trung vị 44,7 tr — gần như luôn một người; người 95,6 tr tới rồi đi) · ghế thứ 4 trung vị 6,4 tr (6,4–10,9) · ghế thứ 8 trung vị 3,4 tr (2,6–5,2) · cả 8 ghế p10 3,7 tr, trung vị 6,4 tr, p90 44,7 tr; ván điển hình 44,7 / 12,2 / 8,2 / 6,4 / 5,3 / 5,2 / 3,8 / 2,7 tr. **Ghế đổi trung bình 0,62/ván** (0–2, 29 lần chuyển ván) |
| Vào/ra bàn (200 `t:1/2`) | trung vị 3 vào, 4 ra mỗi ván |
| Trả tiền (908) | ~14 người/ván; tiền trả về trung vị 30K (p90 400K) |
| Chat (102) | **2 dòng trong 16 phút**, người thật; khung live có thêm `dn` (client không đọc) |
| Hũ (207 `ba`) | tăng ~100K/ván (44,4 → 47,2 tr), không nổ |
| Máy xèng (907 `dice`) | **2 cuộn** (prefab `colums` = 2), live gửi `{d1,d2}` = **2 con ngẫu nhiên, độc lập với xúc xắc** (`rt`) |
| Khác | `ets[]` có `uC` (luôn 0); 202 có `b:0`, `ps[]` có `r`, `As`, `id`, `pid` |

## 12. Bầu Cua thường — gid 12 (`baucua`): CHỦ DỰ ÁN CHỐT 2026-10-16, dây ở HOP-DONG-BAU-CUA §9 — CHƯA DỰNG

- **Quyết định (chủ dự án, 2026-10-16):** (a) luật + tiền giống Lộc Thú (2×/3×/4× gồm vốn, phế 0 %, tối thiểu 1.000, trần
  100 tr/cửa), 10 nút chip 1K → 50 tr, hũ TẮT; (b) MỘT bàn chung, một ván chung; (c) bàn ảo như Lộc Thú (tên ảo ngồi 8 ghế,
  tiền 20–200 tr; khách đứng ~90 × độ đầy; bot chat thưa) — bản thường KHÔNG có Vinh danh nên không có người đua; (d) không bắt
  gói Sunwin: dây theo mã client, nhịp Lộc Thú 32 s.
- **Kiến trúc (lead, 2026-10-16):**
  - Tiền, ván, sổ cái, P7b, đối soát = mã HỌ (`BauCuaRoundStore` với gid 12; kind 7 / 23 dùng chung). KHÔNG dựng trên khung bàn
    bài P6 (ván ở đó phải Σ net = 0, ghế cố định — nhà cái không có chỗ).
  - Phòng: seam `IHouseRoomGame` (HOP-DONG-PHONG-NHA; server-58 viết, lead soát). Phòng chung rid 2.100.120.000; `ws_bc` chỉ gắn
    gid 12.
  - Mã riêng: `Games/BauCua/Classic/` + `Platform.Protocol/BauCua/Classic/`, tên `BauCuaClassic…`.
  - DB: KHÔNG đổi bảng (`baucua_round.game_id`, `UNIQUE (game_id, gn)`, một ván sống mỗi game). Migration chỉ thêm lease + công
    tắc 12 ĐÓNG. Một phòng ⇒ P7b (giữ ván mới nhất theo game) không cần đổi.
- **Các bước** (mỗi bước CI xanh, lead ff + deploy):
  1. Hợp đồng §9 + mục này → lead duyệt.
  2. Khung dây Classic (`BauCuaClassicWire` / `BauCuaClassicFrames`) + test vàng — thuần, không chờ seam.
  3. Migration `V0xx_baucua_classic` (lead đánh số lúc ff) + EF; sửa các test ghim khi thêm game (chạy trọn Ledger.Tests).
     🔴 Test HAI store họ 12 + 16 trên một DB (lead): cược, quyết toán, huỷ ván, lịch sử, đối soát không bao giờ đọc / ghi dòng
     của game kia — TRƯỚC khi 12 nhận cược.
  4. DI mỗi bản một bộ (store / lịch sử / driver / round view / bộ ghi cược / bàn ảo) theo gid; metric `baucua.*` thêm nhãn game;
     `BauCuaBotOptions` nhận section (bản thường: `BauCua:Classic:Bots:*`). — ĐÃ LÀM: `BauCuaHosting.AddBauCuaVersion` (khuôn
     `XocDiaHosting`), test `BauCuaHostingTests`; log driver / round view nói gid.
  5. Sau khi diff seam vào main: `BauCuaClassicGame : IHouseRoomGame` (Lobby 307, vào / rời, lệnh 1101 / 102 / 1106), người kể
     Classic (202 / 200 / 1100 / 1101 / 1103 / 1104 / 1105 / 1106 / 102), mount `ws_bc` + get-bid `cardGameServer2{id ≠ 1, 2}`
     (Api; test vàng get-bid đổi) — lead soát phần Realtime. — Mount + get-bid ĐÃ LÀM (`99194bf` + `f9cbd90`): bản cắt đầu chưa
     phục vụ phòng — vào được, 202 rỗng, lệnh 7 "đang bảo trì", client tự rời. Người kể + lệnh 1101 / 102 / 1106 ĐÃ LÀM: công tắc 12
     đọc lúc vào phòng — mở ⇒ phòng thật (1104 kể lúc QUYẾT TOÁN, kết quả + tiền một khung), đóng ⇒ vẫn đường bảo trì.
  6. Bàn ảo 12: `Crowd__Uses__12__{Seats,Guests}` + `BauCua__Classic__Bots__Enabled` trong CÙNG một commit (như 16); đường cong
     `BotAudience` cho gid 12 (lớp bot, server-17). — ĐÃ LÀM (server-17 OK): số của Lộc Thú (ghế 14 tên × 14', khách 90 × độ đầy
     × 6,4'), không Racers; khách chat như Lộc Thú: bộ chat chuyển lên HỌ (`BauCuaBotChatter` / `BauCuaChatComposer`), mỗi bản một
     `BauCuaChatVoice` — 16: 200 ký tự + nguyên bộ từ; 12: 150 ký tự (ô chat của nó) + bộ từ bỏ hai câu nhắc "Lộc Thú".
  7. `e2e/baucua-flow` (khuôn `sicbo-flow`) cho cả hai bản. — XONG (đạt 3 lần staging liên tiếp + self-test 10/10 ⇒ bộ mặc định, 17/10): `run.sh
     baucua-flow` / `baucua-self-test` (10 đột biến, chỉ theo tên), hook `baucua-round`, `tools/test_e2e_baucua.py`.
  8. CI → lead ff + deploy → chủ dự án mở 12 (`game-switch 12 open`) → kiểm (đối soát, game-probe, log, DB).
- **Bẫy client:** xem HOP-DONG-BAU-CUA §9 (`d4`, 1103 `b` là TỔNG, ERROR luôn có `mgs`, cửa `v:0`, 202 trong 5 s, rời rid −1).
