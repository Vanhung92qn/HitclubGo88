# Thiết kế — Xóc Đĩa Tứ Linh (gid 14), đi hết đường tiền

> Phiên Xóc Đĩa (server-58), worktree `C:\SourceCode-xocdia`, nhánh `xocdia/main`. Chủ dự án **duyệt thiết kế 2026-10-15**.
> Hợp đồng dây (wire) ở `docs/HOP-DONG-XOC-DIA.md`; dữ kiện cổng Dual ở `docs/lich-su/DUAL-GATEWAY-RECON.md`; trinh sát gốc trong
> `[[xocdia-hemoi-trinh-sat]]`. Mọi `file:dòng` trỏ mã client dưới `C:\SourceCode\Client`.

## 0. Tóm tắt (chủ dự án chốt 2026-10-15)

- **Game:** Xóc Đĩa 4 đồng xu (mỗi xu một mặt đỏ, một mặt trắng). Kết quả `rt` = số xu trắng (0..4). Nhà cái **cố định**
  (không có nhà cái người chơi — cmd 902-912 của client là rác copy-paste, không nối dây).
- **Bản làm trước:** `xocdiatulinh` (gid 14, khung **dual**, zone `"ShakeDisk"`, WS `ws_dual`). Bản `xocdia` (gid 9, card-game
  socket) để sau (khung bàn bài P6 của lead).
- **Tỷ lệ:** lợi thế nhà cái **1%**, **RNG mật mã công bằng**. Bảng tỷ lệ đã viết + test
  (`Games.XocDia`, §4.1).
- **Không giới hạn** cược/trần thua (lab chấp nhận; trước Grand Opening xem lại — chỉ là cấu hình).
- **Nhãn tỷ lệ trên ảnh cửa — QUYẾT CỦA CHỦ DỰ ÁN 2026-10-16, đừng mở lại (cả Tứ Linh lẫn bản thường):** GIỮ ảnh Go88 — "1:16" (4-0),
  "1:4" (3-1), Tứ Linh "1:2.65" (Sấp Đôi) — và GIỮ phí 1% mọi cửa ("người chơi tự hiểu luật cắt phế"). 🔴 Nhãn cửa Go88 theo kiểu
  **GỒM VỐN** (đặt 1 nhận về N) — bằng chứng trên client Tứ Linh đang chạy: `xocdiatulinh/data/sprites/xdtl_images_packed/ig_xocdia_4tr*.png`
  "1:16", `…/xdtl_images_packed_md5/xdtl-sd-3tr.png` "1:4", `xdtl-sd-sd.png` "1:2.65" = Sấp Đôi công bằng gồm vốn 16/6 = 2,667 — nên mỗi
  nhãn = số trả thật (15,84 / 3,96 / 2,64 gồm vốn) cộng đúng phí 1%. (Đọc kiểu tiền LỜI như dòng "Chẵn – Lẻ 1:0.98" của ảnh hướng dẫn
  bản thường thì lệch ~8 % / ~35 % — lý do lead + server-58 đã hỏi lại; chủ dự án giữ nguyên.) Lead đã gỡ điều kiện phát hành client gid 9
  sau khi chủ dự án nói thẳng với lead (2026-10-16).
- **7 cửa** (có Sấp Đôi). **MD5 commit-reveal** (hiển thị per-phòng). **Đặt cược 20 s/ván.** **Hũ: để sau bản 1.**
- **Bàn ảo như Sicbo** (bot chỉ hiển thị, không vào sổ). **4 phòng linh thú** mức tăng dần (§4.12).
- **Cổng Dual:** lead giao phiên này dựng (`Games/Dual/**` game-agnostic), Bầu Cua gid 16 cắm vào sau. Interface ở §7, cần
  lead + server-69 ký trước khi code cổng.

## 1. Phạm vi

- **Trong phạm vi bản 1:** Xóc Đĩa Tứ Linh gid 14 trên cổng Dual; 4 phòng; luật thuần + quyết toán; bàn ảo hiển thị; MD5
  commit-reveal; đối soát; e2e.
- **Để sau:** hũ (§8); bản `xocdia` gid 9 (card socket); các bản LIVESTREAM (306/317…). Luật thuần + lõi ván viết **dùng lại
  được** cho các bản này (không gắn chết vào giao diện bản thường).
- **Không làm trong phiên này:** nhà cái người chơi (client không có); admin chỉnh cầu (đợi P8); tách lõi ván chung với Bầu Cua lúc này (viết bên cạnh
  theo khuôn Sicbo).
- 🔴 **Đặt tên (chủ dự án chốt 2026-10-15, `CLAUDE.md` "Họ game và bản game"):** `XocDia` trần = họ game (luật `Games.XocDia`,
  bảng `game.xocdia_round/_round_player/_round_gate/_bet` có `game_id` + `room`, sổ cái ref 6 / ký quỹ 22, nén P7b V024, đối soát,
  bộ ghi cược). Mã RIÊNG của Tứ Linh HIỆN còn ở tầng họ vì mới có một bản: `XocDiaWire`/`XocDiaFrames` (khung Dual, gid 14),
  `XocDiaDualGame` + mọi lệnh, `XocDiaNarrator`/`XocDiaWatcher`/`XocDiaPlugins`, `XocDiaLiveChat`, 4 phòng của `XocDiaRoom` /
  `XocDiaOptions` (Sấp Đôi theo phòng), `XocDiaRoundStore.GameId = 14` (gid ghi cứng), và bảng `game.xocdia_chat` (phòng 0..3,
  CHƯA có `game_id`). Khi làm gid 9: tách ngay sang `Games/XocDia/TuLinh/` (tên `XocDiaTuLinh…`), bản thường vào
  `Games/XocDia/Classic/`, bộ lưu ván nhận gid làm tham số, chat thêm `game_id` nếu bản thường dùng chung bảng.
  ✅ **Đã tách (2026-10-16, chỉ đổi tên — không đổi hành vi):** `Platform.GameHost/Games/XocDia/TuLinh/` (namespace `….XocDia.TuLinh`) giữ
  người kể/watch/lệnh Dual/người lái/bàn ảo/chat/top ảo/tuỳ chọn 4 phòng — mọi kiểu `XocDiaTuLinh…`, `AddXocDiaTuLinh()`;
  `Platform.Protocol/XocDia/TuLinh/` giữ `XocDiaTuLinhWire`/`XocDiaTuLinhFrames`; test `XocDiaTuLinh…Tests`. Ở tầng họ còn
  `XocDiaBetWriter` (+ `XocDiaBetPlacement`), `XocDiaMessages`, `XocDiaMetrics`, luật `Games.XocDia`, bộ lưu ván và chat
  (`Platform.Infrastructure/Games/XocDia`). Khoá cấu hình (`XocDia:Virtual:*`), tên số đo (`xocdia.*`) và chữ log GIỮ NGUYÊN; chỉ
  category log đổi theo tên lớp. ✅ **Bước 3 (bộ lưu nhận gid, 2026-10-16, không đổi hành vi):** `XocDiaRoundStore(…, short gameId, short
  rooms)` + `IXocDiaRoundStore.GameId/Rooms` (khuôn Bầu Cua 31ceca4); ở tầng họ phòng là CHỈ SỐ `short` (bản ghi, đọc, chat, `XocDiaRoomsSeen`
  theo chỉ số); enum 4 phòng có tên thành `XocDiaTuLinhRoom` của Tứ Linh (ép kiểu ở chỗ gọi bộ lưu); `XocDiaMetrics.Transition` nhận nhãn
  phòng do bản đặt (`XocDiaTuLinhRooms.Tag`, giá trị giữ nguyên); `XocDiaTuLinhOptions.GameId` = 14.
  ✅ **Bước 4 (V027 `XocDiaClassic`, 2026-10-16, gid 9 ĐÓNG):** (1) `game.lease` + `game.game_switch` cho 9, công tắc ĐÓNG;
  (2) `game.xocdia_chat.game_id smallint NOT NULL DEFAULT 14` (dòng cũ là của Tứ Linh) + `ck_xocdia_chat_room` theo game +
  `ix_xocdia_chat_game (game_id, id)` + `GRANT INSERT (game_id, room, player_id, body)`; (3) `ck_xocdia_round_room` theo game:
  14 → 0..3, 9 → 0..5 (game khác không có ván ở bảng họ) — đặt CUỐI để khoá bảng ván chỉ giữ lúc CHECK + commit (8.360 dòng
  prod). 🔴 **DEFAULT 14 của chat là cho màu cũ** đang chạy lúc migration áp (bộ lưu chat cũ không ghi game) — quy tắc tương
  thích ngược VAN-HANH; **bỏ DEFAULT ở một migration sau, khi không còn host nào ghi dòng thiếu game** (sớm nhất: bản phát hành
  sau bản mang V027 — việc của bước 6). Bộ lưu chat nhận gid (`XocDiaChatStore(dataSource, gameId)`): ghi, đọc, "dòng mới nhất"
  đều theo game. **Bảo đảm của gid (lead yêu cầu):** mọi câu theo MÃ VÁN của bộ lưu ván khoá vào game của nó (`OfTheGame` /
  `r.game_id`): đọc ván, tổng cửa, cược, người chơi trong ván, cổ phần, số phận lô cược, lô cược (đọc ván FOR SHARE); chuyển
  trạng thái / quyết toán / hoàn đã khoá sẵn qua `HeldBy` (game của ván = của lease = của bộ lưu). Ngoại lệ duy nhất, ghi rõ: lô
  cược cho ván game khác bị từ chối, không ghi dòng, không động xu — nhưng tài khoản ký quỹ của ván đó (của chính ván, theo id) có
  thể đã được `EnsureAccount` tạo RỖNG trước khi đọc ván (danh sách khoá của sổ cái); thêm một truy vấn kiểm game trước đó là thêm
  một lượt đi DB vào đường cược nóng nhất của 14 — không làm. Đối soát đi theo từng ván (id duy nhất trong họ), thông báo ghi
  `game %s`. Test: `XocDiaTwoVersionsTests` (hai bộ lưu 14 và 9 cùng DB, cùng phòng 0), chat / nén / đối soát hai game,
  `LiveMigrationTests` + V027; đột biến 3/3 bị bắt. `deploy/scripts/compaction-drill.sh` hết ngưỡng cứng 7: đếm theo từng
  (game, phòng) từ dữ liệu bản sao, sai khi một phần nào còn hơn 1 ván đã kết thúc.

## 2. Sự thật nền (client)

4 đồng xu, `rt` = số xu trắng. Bằng chứng: `showResult` lặp đúng 4 coin, `count<rt`→trắng còn lại→đỏ
(XocDiaTuLinhGameView.ts:2459-2514; xocdia XocDiaFullScreenGameView.ts:1466-1485); ảnh luật `assets/xocdia/data/sprites/tut/
lc_xd.png` ("4 con vị 2 mặt, 1 đỏ 1 trắng"). Cửa (eid) đọc từ `showHistory`/glow (GameView:909-926, :2469-2488):
0=4 Đỏ(rt0), 1=3 Đỏ(rt1), 2=Chẵn(rt∈0/2/4), 3=3 Trắng(rt3), 4=4 Trắng(rt4), 5=Lẻ(rt∈1/3), 6=Sấp Đôi(rt2). Cmd Xóc Đĩa
(GameXDTLStruct.ts:24-38): SELF_BET=900, OTHERS_BET=901, START_GAME=904, FINISH_GAME=907, PAY_MONEY=908. Giao thức Simms
`[type, zone, room, {cmd, gid}]`, lọc `gid==14`. Chi tiết đầy đủ: `docs/HOP-DONG-XOC-DIA.md`.

Tỷ lệ trả **không có trong code** (setRate chết; server gửi `ert`). Chỉ ảnh `lc_xd.png`: Chẵn/Lẻ 1:0.98, vị 3-1 1:4, vị 4-0
1:16 — nhưng đó là tỷ lệ **hệ cũ** sống nhờ ÉP CẦU. RNG công bằng không giữ được 1:4/1:16 (người chơi lời) ⇒ đặt lại theo
edge 1% (§4.1).

## 3. Kiến trúc

- **Luật thuần `backend/src/Games.XocDia`** (chỉ Platform.Core, không I/O, không đồng hồ, RNG tiêm) — §4.1. **XONG** (commit
  `0553820`).
- **Cổng Dual `backend/src/Platform.GameHost/Games/Dual/**`** — game-agnostic, dựng TRÊN tầng Realtime P4 (SocketConnection,
  WireCodec, admission, IIdentityService, drain 1012). Interface `IDualGame` (§7). **Của phiên này** (lead giao); Bầu Cua cắm
  vào. KHÔNG nhét luật Xóc Đĩa vào đây.
- **Plug-in Xóc Đĩa `backend/src/Platform.GameHost/Games/XocDia/**`** (cài `IDualGame`): phiên bàn, đặt cược (bộ ghi gom lô),
  người lái ván, người kể, bàn ảo, MD5.
- **Store `backend/src/Platform.Infrastructure/Games/XocDia/**`** (khuôn `SicboRoundStore`): bảng ván, escrow, quyết toán qua
  `PostWithinLockedAsync`.
- **Một tiến trình giữ bàn** — DB là sự thật của ván; người lái giữ quyền thuê (lease, rào epoch); người kể ở mọi gamehost.
- Trạng thái nằm sau interface; không static mang trạng thái; I/O async; thời gian qua `TimeProvider`; tiền là số nguyên.

## 4. Thiết kế chi tiết

### 4.1 Luật, tỷ lệ (XONG — `Games.XocDia`, commit `0553820`)

- `Coins` (4 xu đỏ/trắng, `WhiteCount`=rt, `Roll(IRandomSource)` + `CryptoRandomSource` — RNG mật mã).
- `Gate`/`Gates`: 7 cửa eid 0-6; `Wins(gate, rt)` (điều kiện thắng theo rt); `Winning(coins)` (eid thắng, luôn đúng 2 cửa:
  một trong Chẵn/Lẻ + một cửa riêng). Layout 6 cửa (bỏ Sấp Đôi) có sẵn `SixGateLayout`.
- `Paytable`: tỷ lệ **phần vạn (basis point)** vì có phần lẻ (KHÁC bội số nguyên của Sicbo). Edge 1%: Chẵn/Lẻ **19.800**,
  3 Đỏ/3 Trắng **39.600**, Sấp Đôi **26.400**, 4 Đỏ/4 Trắng **158.400**. Mỗi cửa Σ = 158.400 trên 16 kết cục ⇒ **RTP 0,99
  chính xác**, edge đúng 1% mọi cửa.
- `RoundRules.Settle(bets, coins)`: `returned = floor(stake × bps / 10000)` (Int128 rồi chia nguyên); dư làm tròn xuống
  **ở lại nhà cái** qua `HouseNet = Σstake − Σreturned` ⇒ cân đến từng đồng, không đồng nào bốc hơi (R8); chặn JS-safe (R13).
- Hiện vật: `Games.XocDia.Tests` 49/49 (vét cạn kết cục×cửa, RTP pin, tiền tới đồng); đột biến 3/3 bắt.

### 4.2 Lịch một ván (đồng hồ DB)

Pha theo máy trạng thái client (START_GAME→FINISH_GAME→PAY_MONEY). Đề xuất (chép vào dòng ván lúc mở, mỗi ván giữ lịch nó mở):
`Start` (xóc đĩa, ~3 s) → **Betting 20 s** (chủ dự án chốt) → `EndBetting`/khoá (ngắn) → `ShowResult` (mở bát) → `Settle`
(tiền chuyển) → `Finish`. Kết quả **gieo lúc MỞ ván** (như Sicbo): MD5 cam kết hiện trước khi nhận cược; không gì gieo sau khi
thấy cược. Thời lượng chính xác đo/tinh chỉnh lúc chạy; để cấu hình.

### 4.3 Lược đồ (migration **V023** `V023_xocdia.sql`, EF `20261015063437_XocDia` — đánh số lúc gộp sau Bầu Cua V021/V022; nén P7b của lead = V024; chat = V025)

- Bảng ván Xóc Đĩa riêng (khuôn `game.*` của Sicbo): máy trạng thái `open→closed→settled`, `open→voiding→voided`; trigger cấm
  bước sai; chỉ mục "một ván sống" mỗi phòng.
- `LedgerReferenceKind` **6** (XocDiaRound), `AccountKind` **22** (XocDiaRoundEscrow) — đã chia. Loại giao dịch **dùng lại**
  Bet 20 / Settle 21 / VoidRefund 22 (không thêm loại mới gắn ván nếu chưa hỏi lead — nén sổ cái từ chối loại lạ, LDG08).
- Công tắc game chèn trạng thái **ĐÓNG** (`game-switch 14 open` do chủ dự án mở sau kiểm).
- Nối bảng ván vào `game-status`/`game-probe` (game mới có bảng ván riêng phải khai, nếu không deploy ghi "unknown").
- 🔴 Trước khi gộp xem số `V0xx` + mốc EF mới nhất trên `main`; Bầu Cua gộp trước thì đổi số theo. Chỉ phiên này viết migration
  Xóc Đĩa. Nén/thống kê P7b là của lead — khi store xong gửi lead: bảng ván, ref/escrow, nghĩa vị thế từng người (cược/trả/huỷ/hoàn).

### 4.4 Đường tiền

- **Nhà cái cố định.** Đặt cược: ký quỹ (chính → escrow kind 22). Quyết toán cả ván = **MỘT giao dịch nguyên tử** nhiều bút
  toán (thu người thua về nhà cái, trả người thắng từ escrow + nhà cái, nhà cái giữ `HouseNet`), qua `PostWithinLockedAsync`
  (khuôn Sicbo). Sổ kép tổng = 0; `idempotency_key NOT NULL UNIQUE`; khoá dòng theo `account_id` tăng dần; số dư đọc **trong**
  giao dịch có khoá; chỉ báo "thành công" ra client **sau COMMIT**. Tuân 6 bảo đảm đường tiền (CLAUDE.md §3).
- **"Không giới hạn":** giới hạn mỗi cửa = trần JS-safe suy từ bps (stake sao cho `floor(stake×bps/10000) ≤ 2^53−1`), không
  có trần nhân tạo. Người chơi vẫn không cược quá số dư.
- 🔴 **Quỹ nhà cái với "không giới hạn":** quyết toán **không bao giờ được lỗi** dù lỗ lớn một ván. Cách kỹ thuật tôi chọn ở
  Giai đoạn B theo khuôn Sicbo (quỹ nhà cái của game). Nếu cần tài khoản quỹ `allow_negative` (chạm **danh sách đóng** của sổ
  cái lõi, R1) thì **báo lead trước** (lõi sổ cái là mã của lead) — gửi diff, chờ duyệt.

### 4.5 Đặt cược

- 🔴 **`v` là SỐ CỘNG THÊM, KHÔNG phải tổng** (NGƯỢC Sicbo/cc30). `{cmd:900 SELF_BET, eid, v}` với `v` = giá trị chip đang chọn,
  mỗi lần bấm một chip (`getBetAmount` = `chipPanel.getSelectedBetValue`, XocDiaTuLinhGameView.ts:1434-1438). `BET_MULTI`
  (đặt lại/x2) gửi `bs:[{eid, b}]`, `b` = số cộng thêm mỗi cửa (:1459-1466). Khung vào **không mang gid** (§7.4). Server
  **thu `v` trực tiếp** (không "tổng − đang giữ" như Sicbo), cộng vào tổng người đó trên cửa và trả về `teb` (tổng cửa), `m`
  (số dư), `b` (phần vừa thêm).
- **Chống trùng ở mức SERVER:** client **không gửi idx/remains** trên dây; DualSocket là fire-and-forget (chưa thấy cơ chế
  gửi lại — xác nhận lúc wiring). Mỗi SELF_BET nhận được sinh một bet id, là khoá chống trùng của ledger; TCP không giao trùng
  khung ⇒ mỗi khung thu đúng một lần. Gom lô mỗi host (ký quỹ/ván là dòng nóng). Từ chối: hết giờ / phiên chết / cửa lạ (eid
  ngoài 0-6) / amount ≤ 0 hoặc > JS-safe / không đủ tiền / dưới mức tối thiểu phòng.
- 🔴 **Quyết toán gộp:** một người có thể bấm nhiều chip trên cùng cửa ⇒ quyết toán **gộp (người, cửa) → tổng rồi làm tròn MỘT
  lần** (`RoundRules.Settle` đã làm; làm tròn từng increment sẽ lệch đồng — đã test + đột biến).

### 4.6 Người lái, khôi phục, xả

Khuôn Tài Xỉu/Sicbo `RoundDriver`: vòng bước + vòng giữ quyền thuê (lease) độc lập (keepalive tách khỏi việc nó bảo vệ); khôi
phục ván dở khi khởi động. 🔴 **Xả (SIGTERM) KHÔNG tự huỷ ván** (lead #5): host đang xả đóng socket bằng 1012, ván **vẫn chạy
dưới lease** và trao sang màu kia; ván chỉ bị huỷ bởi **luật ván** (vd mất lease quá hạn, lỡ giờ đóng không ai nhận), không bao
giờ vì một host xả. (Đây là điều giữ cho deploy không huỷ ván.)

### 4.7 (xem §7 — Cổng Dual + hợp đồng plug-in)

### 4.8 Người kể

Khuôn `TaiXiuNarrator`/`SicboNarrator`: hỏi DB làn nền (~250 ms) + gợi ý bus; mỗi zone nhận ảnh chụp; khung `tbr`/`pse`/`pfe`
tương đương (chi tiết wire ở hợp đồng). Góc nhìn người chơi — bot chỉ thấy đúng thứ người chơi thấy (R17).

### 4.9 Đối soát

Kiểm riêng của game (`LedgerReconciler.XocDia.cs` — enum kiểm trong ReconciliationReport): mọi ván settled sổ cân, escrow về 0,
vị thế hợp lệ, không ván sống quá hạn. Thêm vào `LiveMigrationTests`.
✅ **XONG 2026-10-15** (NHAT-KY): 5 kiểm `XocDia*` (escrow kết thúc rỗng; escrow ván sống = Σbet = Σvị thế; vị thế = TỔNG increment;
trả đúng `returned`/hoàn đúng `stake`; ván quá giờ — VẬN HÀNH, không chặn nén P7b); `game-status 14` + notice công tắc đóng biết
`game.xocdia_round`.

### 4.10 Công tắc, vận hành

`game-switch 14 open/closed`; `game-status`/`game-probe` đọc bảng ván Xóc Đĩa; cờ phòng/bàn ảo trong compose.

### 4.11 MD5 — minh bạch kết quả (per-phòng)

Commit-reveal như Sicbo: gieo kết quả lúc MỞ ván → cam kết `md5` hiện trước cược (dict `md5`); lộ `rmd5`+`rs` lúc FINISH. Chuỗi
cam kết: `md5(keyR + "|" + key)` với **keyR = 4 mặt xu** (vd `"d1-d2-d3-d4"`), key ngẫu nhiên (định dạng chốt khi wiring, khớp
chỗ client hiện — client KHÔNG tự verify, chỉ hiển thị để người chơi tự đối chiếu). 🔴 **Hiển thị per-phòng:** bật ở **Chu Tước
+ Huyền Vũ**, tắt ở **Long + Bạch Hổ** (khớp bản gốc). Kết quả **cả 4 phòng đều gieo công bằng như nhau** — tắt MD5 chỉ là ẩn
phần hiển thị xác minh; kết quả vẫn gieo bằng RNG mật mã như các phòng bật MD5.

**Admin set kết quả trong phiên (P8 — chưa làm):** admin có thể set kết quả ngay trong ván đang chạy (đang nhận cược). MD5 đã publish sẽ không khớp với kết quả mới — **chấp nhận được** vì hệ chạy xu ảo, chủ dự án là người chơi duy nhất và cũng là admin. MD5 commit-reveal vẫn giữ nguyên cho các ván RNG bình thường; ván admin-set chỉ lệch hash ở phần xác minh cuối.

### 4.12 Bàn ảo (chủ dự án chốt 2026-10-15 — như Sicbo, chỉ hiển thị)

Khuôn Sicbo `SicboVirtualTable` (chép bên cạnh, không sửa tệp Sicbo): khách ngồi ghế + đám đông, **chỉ hiển thị** — không cược,
không dòng DB, không sổ cái. Số đo live định hình (mật độ, nhịp). Tiền ảo theo host (đổi màu thì rút lại từ id). Cấu hình
**per-phòng** (§4.13). "Bàn ảo" hiện nằm trong tệp Sicbo ⇒ đọc cách Sicbo làm, chép khuôn; muốn tách thành phần dùng chung thì
hỏi phiên Sicbo + bot + lead (không làm lúc này). Lớp bot dùng chung `Games/Bots` là của phiên bot — cần sửa thì nhắn họ.

**Chủ dự án chốt 2026-10-15:** số liệu của anh (bảng §4.13 + đề xuất cho 3 phòng nhỏ: ~30–40 online, ~15 khách, tiền 1–20 triệu,
Chẵn/Lẻ 5–30 triệu/ô, cửa khác 0,5–5 triệu) + **nhịp Sicbo** (đường dốc tiền, lượt bay/giây, cách ghế cược — đo 18 ván live Sicbo);
**có bot chat** (công tắc riêng); 🔴 một tên chỉ ở MỘT bàn tại một lúc. 🔴 **2026-10-16 ĐẢO (tài liệu bot chung v3,
`docs/THIET-KE-BOT-CHUNG.md`, chủ dự án chốt):** bot ví CHỈ cho game bài ⇒ bàn ảo Xóc Đĩa TOÀN tên ảo kind 3 (ghế + khách đứng, tiền ảo,
0 dòng DB); BỎ `BotPresence` / `Bots:ActiveGames` / `NamedActiveGames` / trần 0,6 trên bot / phiên 5 ván (lịch sử: NHAT-KY 15–16/10).

**Đã làm (nhánh `xocdia/main`):** `XocDiaVirtualShape` (số mỗi phòng + nhịp Sicbo), `XocDiaGuests` (tên ảo game 14 giữ lúc mở ván, qua
`CrowdNames`; mỗi tên một phòng suốt lượt ở), `XocDiaVirtualPlan` (thuần theo id ván: đám đông rút TỔNG trước rồi chia lượt bay theo đường dốc ⇒ tổng luôn trong dải
của anh; khách ngồi ghế mỗi lượt bấm MỘT phỉnh, một phía Chẵn/Lẻ), `XocDiaVirtualTable` (tiền khách trong bộ nhớ host, trả theo xu
thật bằng `RoundRules.Settle`, hoàn khi huỷ), `XocDiaSeating` (danh sách của mỗi zone: **14** người GIÀU NHẤT — 8 ghế + 6 đứng = một
trang popup, 16/10 — trong người thật khác trên host + khách, người với khách như nhau — chủ dự án 14/10, THIET-KE-BOT-CHUNG §3.1;
người thật nghèo hơn thì đứng; ghế trống ⇒ người giàu kế tiếp trong danh sách thế ngay; ai ngoài 14 vào 1106; thứ tự theo
tiền lúc ĐẦU ván, người mới tới theo tiền lúc tới; `ruc` = phần còn lại + khán giả; 200/1105 theo phần chênh mỗi zone), người kể gộp vào
202/901/908/1950/1106. Sàn cược ghế: khách ngồi ghế không cược tụt dưới người đứng giàu nhất — khách đứng VÀ người thật đứng trên host
(tiền người thật đọc lúc đầu ván, trước khi đánh dấu đã thấy ván). Công tắc `XocDia:Virtual:Enabled` mặc định TẮT. Ghế khách đổi giữa
các ván (200); ghế người thật đổi lúc họ tới/đi; tiền đổi trong ván qua 901/908 (client không xếp lại ghế giữa ván).

**Bot chat (`XocDiaBotChatter` + `XocDiaChatComposer`):** khuôn `SicboBotChatter` cho từng phòng — chỉ khách NGỒI GHẾ nói (chủ dự án
15/10; `XocDiaSeating.SeatedGuests` — từ 16/10 danh sách có cả 6 người đứng, họ im), dưới uid của chính nó (bong bóng trên ghế, GV:2143-2156).
Mỗi ván mỗi khách tối đa 1 câu mỗi loại: **gọi cửa** 30% sau 901 có lượt bấm của nó (cửa nó dồn nhiều nhất; 25% là mặt suy nghĩ), trễ
0,3–1,5 s; **phản ứng** 40% sau 908 theo lãi/lỗ ròng của chính nó (hoà ⇒ im; 50% là biểu cảm), trễ 0,8–3 s; **câu rảnh** mỗi 3–6 s một
khách (30% biểu cảm). Trần **20 dòng/phút/phòng, dồn 5** (số Tài Xỉu/Sicbo). Phòng không có người thật trên host này, hoặc không có ván
⇒ im và bỏ câu đang chờ. Câu chỉ KỂ (102), không ghi bảng chat. Lời = 8 câu nhanh của client (bỏ 4 câu hũ), mỗi câu MỘT nhóm để không
nói sai: rảnh "Bẻ cầu nào anh em 😉", "Xin củ tam thất 😘"; thắng "Mang tiền về cho mẹ 😎" (+ "Nhà tôi ba đời đặt Chẵn 😎" chỉ khi nó
đặt Chẵn và Chẵn trả); thua "Toang rồi bu ạ 😭", "Xin là xin vĩnh biệt cụ 😅", "Còn thở là còn gỡ 😤" (+ "Thôi rồi Lẻ ơi 😔" chỉ khi nó
đặt Lẻ và Lẻ thua); gọi cửa là lời ngắn tự soạn gọi đúng tên cửa. Biểu cảm `emo_1..16` = `assets/base-emotions/N.json`, CÙNG bộ xương
(bones/slots) với mặt cười N của Sicbo ⇒ dùng lại nhóm tâm trạng của Sicbo (vui 2,7,9,11 · buồn 1,5,12,15 · nghĩ 3,14 · rảnh 4,8,13;
bỏ 6,10,16). Công tắc riêng `XocDia:Virtual:ChatEnabled` (mặc định TẮT, cần cả bàn ảo bật) + `XocDia:Virtual:ChatPerMinute` (0–600,
mặc định 20); giá trị sai ⇒ host không khởi động. Mỗi host tự chat cho zone của mình (hai host ⇒ lời khác nhau, như Sicbo).

**Nguồn khách = tên ảo (`CrowdNames` của server-17; mã ở nhánh thử `xocdia/crowd-try`, chuyển lên `xocdia/main` khi `CrowdNames` lên
main):** lúc mở ván (đồng hồ chung 4 phòng), `CrowdNames.InUse(tên, 14, …)` cho:
- **Ghế** (`Crowd:Uses:14:Seats`) = **tên ghế** của 4 phòng, số như nhau mọi giờ (không co theo giờ vắng), chia phòng theo băm (tên,
  đầu lượt ở) trọng số `XocDiaRoomShape.SeatNames` **Long 14 : 20 : 20 : 20** (2026-10-16, chủ dự án "ghế không được trống"):
  - Long = **ứng viên ghế** (nguồn ghế (b) của §3.1 tài liệu bot chung — đo: một phân phối chung để ghế thứ 8 dưới 100 triệu ở 94 % ván
    vắng, 15 % ván đỉnh): tiền log-normal trung vị 140 triệu σ 0,2 trong [100; 200 triệu], RÚT LẠI khi ra ngoài dải (không kẹp ⇒ không
    dồn ở biên); không cược tụt dưới 100 triệu (`SeatLeastMoney`).
  - Phòng nhỏ = **20 khách quen**, tiền theo dải phòng (như khách đứng) ⇒ lúc vắng nhất phòng nhỏ vẫn ~24 người: thiếu người cho 8 ghế
    ~0,004 % ván (Poisson(24,2) ≤ 7) — trước đó chỉ khách đứng (~4 lúc 5h sáng) ⇒ ~93 % ván trống ghế.
- **Khách** (`Crowd:Uses:14:Guests`) = khách đứng 4 phòng, co theo `BotAudience.Fullness`, chia phòng theo băm (tên, đầu lượt ở) trọng số
  `GuestsAtPeak − SeatNames` = 46 : 15 : 15 : 15. Tiền phòng nhỏ [1; 20 triệu] trung vị 4; Long [5 triệu; 100 triệu) — luôn dưới ghế;
  đều rút lại. Ghế = 8 người giàu nhất phòng (khách quen hay khách đứng, như nhau).
- Tiền khách giữ khi tên ở lại phòng CÙNG vai (ứng viên / đứng); đổi vai ⇒ rút mới. Tên đọc 5 phút/lần (`ReadCrowdNamesAsync`): kind 3,
  không phải tài khoản test, không phải quỹ Tài Xỉu (`CrowdNames` không biết quỹ — người gọi lọc).
- Bàn ảo bật khi `XocDia:Virtual:Enabled` VÀ có `Crowd:Uses:14`; thiếu ⇒ TẮT + log Error (không bao giờ lấy tên game khác đang dùng).
- **Cấu hình production (đo bằng mô phỏng 300 ván × 33 s, 15.000 tên):** Seats 14 / 5 phút, Guests 91 / 4 phút (giữ 56 + 455 = 511 tên).
  **Từ 2026-10-16:** Seats **74** / 5 phút (14 Long + 3 × 20 khách quen; giữ 296 + 455 = 751 tên) + Racers **120**/ngày (top ảo).
  🔴 Băng tên các game nằm cạnh nhau theo gid tăng dần (`CrowdNames`) ⇒ nới băng 14 làm tên ở ghế/khách của Bầu Cua (16) và Sicbo
  (407) xáo MỘT lần lúc triển khai (vẫn một tên một nơi; sau đó ổn định như cũ).

| Ứng viên / ở ghế / ở khách | Đổi ghế Long (đỉnh / vắng) | Thiếu ứng viên (đỉnh / vắng) | Đổi ghế phòng nhỏ (đỉnh / vắng) |
|---|---|---|---|
| 12 / 6' / 6' | 1,13 / 1,11 | 9,3 % / 8,7 % | 1,03–1,09 / 0,46–0,49 |
| 14 / 6' / 6' | 1,14 / 1,13 | 0,3 % / 2,3 % | 1,08–1,14 / 0,44–0,45 |
| **14 / 5' / 4' (chọn)** | **1,36 / 1,34** | **0,3 % / 2,7 %** | **1,53–1,55 / 0,66** |
| 14 / 4' / 4' | 1,65 / 1,66 | 3,0 % / 4,7 % | 1,54–1,58 / 0,67–0,70 |
| 14 / 5' / 3' | 1,36 / 1,34 | 0,3 % / 2,7 % | 1,94–1,96 / 0,88–0,92 |
| 16 / 5' / 4' | 1,39 / 1,35 | 0,0 % / 1,3 % | 1,49 / 0,62–0,71 |

(Bảng trên đo trước 16/10, khi phòng nhỏ chỉ có khách đứng: lúc vắng ~5 khách < 8 ghế ⇒ trống ghế — đã sửa bằng 20 khách quen.) Thiếu
ứng viên Long (< 8) ⇒ khách đứng giàu nhất lấp ghế (§3.1 tài liệu bot chung: chấp nhận, hiếm).

**Sửa 2026-10-16 (chủ dự án: ghế luôn đủ; số người hiện 0 lúc vào bàn; màn chọn phòng thiếu tên/avatar; chưa có top ảo):**
- **Số người hiện 0 lúc vào bàn** — nguyên nhân ở client: sau ack 1950, hiệu ứng mờ 0,2 s rồi `showFull()` → `updateViewPostions()` ghi
  nhãn = số người popup, BỎ `ruc` (GV:538-542, 1228-1254, 1771); popup chỉ chứa người ngoài 8 ghế mà server gửi đúng 8 ⇒ 0, popup trống.
  Sửa phía server (không vá client): danh sách 14 (8 ghế + 6 đứng); gửi lại 1105 cho mọi zone 1 s sau khi một zone vào và mỗi 5 s.
  1106: client hỏi trang ẩn đầu với `S = 6` ⇒ server bỏ `S − 6` (trước đó mất 6–12 người ẩn đầu).
- **Màn chọn phòng**: tên/tiền/avatar chỉ đặt khi có USER_INFO (cmd 100) trên socket Dual (GV:629-655 → TableListViewTuLinh.ts:98-107);
  LogIn Dual không gửi ⇒ Xóc Đĩa gửi MỘT khung 100 (không `lr`/`lg`) ngay sau danh sách bàn. Lệch hợp đồng Dual §2.6 — đã báo lead.
- **Top ảo** (`XocDiaVirtualTop`, khuôn Sicbo/Bầu Cua): tên đua `CrowdNames(14, Racers)` của ngày, mỗi tên MỘT phòng (băm theo ngày),
  ≤ 20/phòng; 1960 Tứ Linh = TỔNG CƯỢC hôm nay ⇒ số chỉ TĂNG (tổng × phần-ngày^nhịp, không dao động xuống); hạng 1 cuối ngày Long 3–8 tỷ,
  phòng nhỏ 200–500 triệu (server-58 suy từ phỉnh ghế — chủ dự án chỉnh được), hạng k ≈ hạng 1 × k^-0,7; trộn với người thật theo số
  tiền, người thật giữ số thật; công tắc riêng `XocDia:Virtual:TopEnabled` (cần bàn ảo bật + Racers); 0 dòng DB.

### 4.13 Bốn phòng (cấu hình per-phòng — chủ dự án mô tả 2026-10-15)

| Phòng (plugin) | MD5 | Cửa | Hũ | Mức cược người thật | Bàn ảo (bot hiển thị) |
|---|---|---|---|---|---|
| **Hoàng Kim Long** `SD_HoangKimLongPlugin` (VIP) | ❌ | 6 | ✅ (sau) | không giới hạn | ~900-1000 bot; ghế đại gia 100-200M; Chẵn/Lẻ ảo 100-200M/ô; vị vài chục M→100M |
| **Hoa Chu Tước** `SD_HoaChuTuocPlugin` | ✅ | 7 | ❌ | vài trăm→vài triệu | vài chục người; ghế + cược nhỏ |
| **Hải Huyền Vũ** `SD_HaiHuyenVuPlugin` | ✅ | 7 | ❌ | vài trăm→vài triệu | vài chục người; ghế + cược nhỏ |
| **Phong Bạch Hổ** `SD_PhongBachHoPlugin` | ❌ | 6 | ❌ | vài trăm→vài triệu | vài chục người; ghế + cược nhỏ |

Luật ván + tỷ lệ + MD5 (cách gieo) **giống nhau 4 phòng**; khác nhau chỉ ở **cấu hình hiển thị** (bật/tắt MD5, số cửa, tham số
bàn ảo, mức chip gợi ý) và **hũ** (chỉ Long, sau). Mức cược "tăng dần" = chip/gợi ý per-phòng; không có trần cứng (chủ dự án chọn
không giới hạn).

🔴 **Sấp Đôi chỉ ở 2 phòng MD5** (chủ dự án 2026-10-15: "làm như bê nguyên xi"): client LUÔN dựng Long 6 cửa (GV:704-708); bộ ảnh
7 cửa (`xdtl-sd-*`) nằm CHUNG gói `data/sprites/xdtl_images_packed_md5` với giao diện MD5 ⇒ bản gốc thêm "Sấp Đôi + MD5" thành một
kiểu bàn. Bàn 6 cửa: ván ra 2 đỏ 2 trắng tính là **Chẵn** (Chẵn thắng, 4 cửa vị thua); tỷ lệ các cửa khác KHÔNG đổi (mỗi cửa 1%
riêng). Cược eid 6 ở phòng 6 cửa bị từ chối ở lệnh (client gốc không bao giờ gửi).

## 5. Vá client

Chưa xác định. Nếu cần (vd URL cấu hình trỏ hạ tầng cũ, atlas `.meta` mất tên khung) thì hỏi chủ dự án + ghi `docs/VA-CLIENT.md`,
sửa ở nguồn rồi build lại từ worktree client sạch. Không đổi `@property`/hàm prefab gọi/uuid `.meta`/tên sự kiện.

## 6. Kiểm chứng

- Luật thuần: test vét cạn + đột biến (XONG, §4.1).
- Store/quyết toán: test trên PostgreSQL THẬT (container test), kịch bản giao lại/chết giữa chừng/đua song song; đột biến ≤12
  mã tiền mới; soát đối kháng 1 vòng mã tiền (store/quyết toán).
- Cổng/người kể: mỗi khung client dùng (cả MessagePack + JSON) có ≥1 bài đi thật.
- e2e `e2e/xocdia-flow` (khuôn `sicbo-flow`): 2 người, 2 ván lệch tiền, tới từng đồng.
- Đối soát production sau deploy; game-probe PASS gid 14.

## 7. 🔴 DUAL PLUG-IN CONTRACT (lead OK 2026-10-15 với 7 bổ sung dưới; chờ server-69 OK)

> ⚠️ **ĐÃ THAY (2026-10-15):** chủ dự án giao cổng Dual cho **server-69**; hợp đồng DUY NHẤT nay là
> `C:\SourceCode-baucua\docs\HOP-DONG-DUAL.md` (gồm mục này + 7 bổ sung của lead + dữ kiện Tứ Linh). server-58 đã soát OK kèm 2 yêu
> cầu (Watch/Unwatch kiểm theo GAME; Watch thay-thế theo plugin). Mục dưới chỉ còn là lịch sử — đừng code theo nó.

Cổng Dual (`Games/Dual/**`, game-agnostic, trên Realtime P4) và một interface `IDualGame` mỗi game dual cài. **Cổng CUNG CẤP cho game:**

1. **Vận chuyển + phiên đã xác thực.** Cổng mở/giữ WebSocket trên `ws_dual`, bắt tay LogIn
   `[LogIn_Type,"ShakeDisk",user,pass,{info,signature,pid:4,subi,slom}]`, xác thực **wsToken + signature** qua
   `IIdentityService` — 🔴 **index[3] (password) KHÔNG đọc, KHÔNG log** (R14; có test). Trao game một `session` mang
   `loginId`/`playerId` đã xác thực. Ping `[Ping_Type,"Simms",n,0]`, LogOut do cổng lo.
   - **Khung bắt tay (lead #6):** LogIn với phiên đã kết thúc/thu hồi/không rõ trả **đúng khung + chữ từ chối như zone MiniGame**
     (THIET-KE-P4 §11). Viết **khung vàng** cho: thành công, từ chối, ping, LogOut.
2. **Kết thúc phiên từ NỀN TẢNG, không chỉ từ socket (lead #1).** Socket Dual vào **chung đường đá phiên** sẵn có: đăng nhập nơi
   khác (`[2,true,4]`, P4-D1 một thiết bị), đăng xuất, thu hồi, nghỉ. Đóng **y như socket MiniGame** qua `SocketSession` + bus
   listener — **dùng lại, KHÔNG viết lại**. Game nhận `OnSessionEnded`. Test: đăng nhập thiết bị thứ 2 đóng socket Dual.
3. **Giải mã/đóng gói khung** `[type, zone, room, {cmd, gid, …}]` (MessagePack + JSON); cổng **gắn `gid`** mọi khung ra.
   **Ngân sách + giới hạn KẾ THỪA (lead #2):** ngân sách truy vấn/lệnh mỗi người + giới hạn vào (`SocketConnection.MaxMessageBytes`
   8 KB, `WireCodec.MaxNodes`) áp cho khung Dual **y nguyên** — lũ cược do **ngân sách** chặn, không phải game. Áp lực ngược đầu
   ra = hàng gửi sẵn có (256 khung, consumer chậm xử như hiện tại).
4. **Định tuyến vào theo (zone `"ShakeDisk"`, plugin) → gid từ ĐĂNG KÝ + cách ly HAI chiều (lead #3, server-69):** 🔴 khung VÀO
   **KHÔNG mang gid** trong payload — SELF_BET là `{cmd,eid,v}`, BET_MULTI `{cmd,bs}` (Xóc Đĩa NetworkHandler.sendBet:72-76; Bầu
   Cua BauCuaController.ts:977-980, 1020-1022). Cổng **keys theo (zone, plugin) → gid từ đăng ký** của game; khung tới
   `ShakeDiskPlugin`/`SD_*Plugin` → gid 14, tới `BauCuaPlugin` → gid 16. Khung KHÔNG có gid **không bị từ chối** vì "thiếu gid".
   Luật từ chối gid-lệch chỉ áp khi khung **có mang** gid khác với gid của plugin (phòng vệ). Game đăng ký **gid + 1..N
   plugin/room** (tôi: `ShakeDiskPlugin` + 4 `SD_*Plugin`; Bầu Cua: `BauCuaPlugin`, gid 16 — N=1). Cách ly RA ở §7.5. Test cả hai chiều.
5. **Gửi ra** tới **một socket** (riêng) hoặc **audience một plugin/room** (phát) — audience theo **(plugin, gid)**, không rò chéo.
   **Nhiều host (lead #4):** ván do **người giữ lease** lái (như Tài Xỉu/Sicbo), socket sống trên **cả hai màu**; plug-in **phát
   từ cái HOST CỦA NÓ đọc** (DB hoặc bus), mẫu người kể Tài Xỉu, để mọi host hiện cùng ván. Contract **không cho** plug-in giả
   định mọi người chơi của nó nằm trên host đang lái.
6. **3 cmd mức sảnh** (client tự xử ở tầng socket, DualSocket.ts:105-109): `JACKPOT_IN_GAME_DUAL`, `USER_INFO`, `ERROR_MESSAGE`
   — cổng cho gửi; còn lại chuyển plug-in. **Số phải THẬT (lead #7):** hũ chỉ gửi nếu có **sổ cái hũ được duyệt** (thông báo chỉ
   sự kiện thật); game không có hũ duyệt thì **không gửi** (🔴 bản 1 Xóc Đĩa KHÔNG hũ ⇒ không gửi `JACKPOT_IN_GAME_DUAL`).
   ↪ 2026-10-18: chủ dự án chọn hũ ẢO mô hình A (docs/THIET-KE-HU.md) — ở main từ 2026-10-22 theo lệnh chủ dự án (thay #7 cho
   main); khung ở HOP-DONG §5.6, `JACKPOT_IN_GAME_DUAL` do lõi hũ chung gửi.
   `USER_INFO` số dư lấy từ **đọc sổ cái** (như cmd 310).

**Game (`IDualGame`) cài:** (a) khai gid + danh sách plugin/room; (b) xử lý khung vào `(session, room, cmd, payload)` → khung ra;
(c) vòng đời phiên: login, **`OnSessionEnded`** (do nền tảng, #1/#2), mất kết nối; (d) **drain KHÔNG tự huỷ ván (lead #5):** host
đang xả **đóng socket bằng 1012**, ván **vẫn chạy dưới lease**, trao sang màu kia; ván chỉ bị huỷ bởi **luật ván** (vd mất lease
quá hạn), **không bao giờ vì host xả**; (e) cung cấp trạng thái ván cho game-status/probe.

**Chung vs riêng:** CHUNG (cổng) = transport/auth/ping/envelope/gid/demux/cách ly/ngân sách/đá phiên/drain. RIÊNG (plug-in) = bộ
cmd + ngữ nghĩa (SELF_BET=900…), phòng, luật, quyết toán, bàn ảo, MD5. Dữ kiện: `docs/lich-su/DUAL-GATEWAY-RECON.md`. **Ranh giới
Realtime/** = mã lead**; cần hook (vd đăng ký path/zone mới) gửi lead diff trước. 🔴 Lead OK 2026-10-15 kèm 7 bổ sung trên; **chờ
server-69 OK**; đủ HAI OK mới code cổng.

## 8. Rủi ro

- 🔴 **Long VIP + không giới hạn:** một người thật cược rất to vào cửa 4-0 (trả ~1:15) mà trúng ⇒ nhà cái lỗ đậm một ván
  (quỹ rút mạnh). Dài hạn edge 1% vẫn thắng. Trong lab (xu ảo) vô hại; trước Grand Opening đề xuất bật giới hạn (chỉ là cấu hình).
- Quỹ nhà cái phải chịu lỗ lớn mà quyết toán không lỗi (§4.4) — chốt ở Giai đoạn B, báo lead nếu chạm lõi sổ cái.
- Cổng Dual dùng chung với Bầu Cua: xung đột lúc gộp; điều phối qua lead; rò khung chéo (§7.4) phải có test.
- Bàn ảo chép khuôn Sicbo: không sửa tệp Sicbo; tiền ảo không bao giờ vào câu trả lời riêng người chơi / không vào sổ.

## 9. Đụng tệp dùng chung (báo trước khi gộp)

`Platform.Core/Ledger/LedgerPrimitives.cs` (chỉ thêm số 6/22), `backend/Dockerfile` (COPY project mới), `backend/Platform.slnx`,
đăng ký game trong GameHost + `availableGames` client config, `deploy/compose.yml` (cờ), `ReconciliationReport` enum +
`LedgerReconciler.XocDia.cs`, `LiveMigrationTests`, `deploy/caddy/Caddyfile` (route ws_dual) + `caddy-selftest.sh`
(expected_checks), `CLAUDE.md` (thuật ngữ), `docs/NHAT-KY.md`. Realtime/** = mã lead (gửi diff trước commit).

## 10. Quyết định

### Chủ dự án chốt 2026-10-15 (qua câu hỏi lựa chọn)
- Lợi thế nhà cái **1%**, RNG mật mã công bằng. Admin chỉnh cầu / set kết quả: chưa làm, đợi P8.
- **Không giới hạn** cược/trần thua. **Hũ để sau.** **Bàn ảo như Sicbo.** **4 phòng mức tăng dần.** **7 cửa** (Sấp Đôi).
  **MD5 commit-reveal** (per-phòng: Long/Bạch Hổ tắt, Chu Tước/Huyền Vũ bật). **Đặt cược 20 s.**
- Cấu hình per-phòng: §4.13 (Long VIP ~900-1000 bot ảo có hũ; 3 phòng nhỏ vài chục người).
- **Duyệt thiết kế 2026-10-15.**
- (sau, cùng ngày) **Sấp Đôi "bê nguyên xi"**: chỉ 2 phòng MD5 (Chu Tước, Huyền Vũ); Long + Bạch Hổ 6 cửa (client ép Long 6 cửa) — §4.13.
- **Mức cược + phỉnh: giữ mặc định client** — 4 phòng tối thiểu 1.000, 13 phỉnh 1K…500M; "tăng dần" thể hiện qua bàn ảo.
- **Xếp hạng (1960 `t:"BET"`) = tổng cược HÔM NAY theo PHÒNG**, top 10, dữ liệu thật.
- **Chat: có, bê nguyên xi** — theo phòng, lưu DB (mọi máy chủ thấy), giới hạn tốc độ như Tài Xỉu.
  Thực hiện (V025 `game.xocdia_chat`, `XocDiaChatCommand`, `XocDiaLiveChat`): dòng ≤ **200** ký tự (ô chat của client, KHÁC
  Tài Xỉu 50); dòng dài hơn ⇒ trả riêng người viết câu của client "Không được chat quá dài!"; dòng không hiện được thành một
  dòng ⇒ bỏ im (`TaiXiuChatCommand.Line`, như bàn Tiến Lên/Sicbo); chỉ viết được trong phòng đang xem. Ngân sách mỗi NGƯỜI
  2 dòng rồi 1 dòng/3 s; mỗi phòng tối đa 4 dòng/giây, chia lượt theo người viết lâu chưa được nói nhất; dòng quá 5 s hoặc
  vượt trần chờ ⇒ trả về riêng người viết (client không tự hiện dòng của mình). Hai luật client tự kiểm (số dư ≥ 20.000, từ
  > 10 ký tự) server KHÔNG kiểm lại — như mọi game khác. Không có lịch sử chat (client chỉ hiện bong bóng) ⇒ không index phòng.

### Agent tự chọn (kỹ thuật)
- Tỷ lệ phần vạn + floor (tỷ lệ có phần lẻ, KHÁC bội số nguyên Sicbo); dư về nhà cái qua HouseNet.
- Bảng + escrow kind riêng (22); quyết toán `PostWithinLockedAsync`; kết quả gieo lúc mở; cổng Dual trên Realtime.
- Mô hình quỹ nhà cái chịu "không giới hạn": chốt Giai đoạn B theo khuôn Sicbo, báo lead nếu chạm lõi sổ cái.

## 11. Lộ trình con (sau duyệt)

A (còn): nốt luật thuần (`RoundDraw`/`Commitment` MD5, `RoundSchedule`, `BetAdmission`); `HOP-DONG-XOC-DIA.md`; gửi §7 cho
lead + server-69.
B (sau §7 được OK): migration (V0xx, ref6/acct22, switch ĐÓNG); store + quyết toán; cổng Dual + plug-in Xóc Đĩa; REST/socket;
bàn ảo; đối soát; e2e. C: CI → lead OK → ff + deploy → chủ dự án mở game → kiểm client thật → gửi lead nối P7b.

## 12. Xóc Đĩa thường (gid 9) — thiết kế bản `Classic` (NHÁP 2026-10-16, chờ lead duyệt kiến trúc + chủ dự án chốt 5 câu)

Dây: `docs/HOP-DONG-XOC-DIA.md` §11. Đường phòng nhà cái: `docs/HOP-DONG-PHONG-NHA.md` (mã §9, lead duyệt, nhánh `xocdia/house-seam`).

### 12.1 Đã chốt (chủ dự án 2026-10-16)

- Bàn CỐ ĐỊNH theo mức 100 / 1K / 5K / 10K / 50K / 100K, mỗi mức MỘT bàn, 50 chỗ, luôn chạy ván; "Tạo bàn" / "Chơi nhanh"
  đưa vào bàn sẵn có. Bàn ảo như Tứ Linh. SỬA soi cầu (client). Nhãn 1:16 / 1:4 trên ảnh GIỮ, phí 1% mọi cửa (§0).
- Luật và tiền của họ: RNG công bằng (gieo lúc mở ván), lợi thế 1%, không trần; 6 cửa (không Sấp Đôi), không MD5 hiển thị.
- Bước 1–5 xong: hợp đồng phòng nhà; Tứ Linh vào `TuLinh/`; bộ lưu nhận gid; V027 (gid 9 ĐÓNG, LIVE); đường cắm (lead duyệt).

### 12.2 Kiến trúc đề xuất (lead duyệt trước khi viết mã)

**Nâng lên tầng họ — mỗi bước một commit KHÔNG đổi hành vi Tứ Linh:**
- **6a. DI theo khoá gid.** Hai bản trong một host ⇒ bộ lưu ván / chat / bộ ghi cược mỗi bản một cái: `AddKeyedSingleton<…>(gid,
  …)` (Tứ Linh khoá 14, bản thường 9); `XocDiaMetrics` một cái chung (nhãn phòng của hai bản khác nhau). Host thử không DB: MỘT
  dòng `services.AddNoXocDia()` (stub cho mọi bản, ở `NoXocDiaRounds.cs`) thay cho các dòng stub trong 4 host thử của lead.
- **6b. Người lái ván → `Games/XocDia/XocDiaDriver`**: lease của bản, vòng các phòng, mở / khoá / quyết toán / hoàn / xả — tham số
  là bộ lưu, các phòng (chỉ số + mức tối thiểu từng phòng), lịch ván, nhãn phòng (log + số đo). Tứ Linh dùng với 4 phòng (nhãn
  giữ nguyên), bản thường với 6; test người lái chạy cho cả hai.
- **6c. Watcher → `Games/XocDia/XocDiaWatcher`** (phiên bản, ảnh chụp thay phần tụt, không bao giờ đóng socket vì tụt): trên một
  giao diện người kể nhỏ (ảnh chụp, tụt, rời) và một "lối ra" (`PushCodec` + `Waiting`): Tứ Linh lối ra là zone Dual
  (`IZoneWatches`), bản thường là `IHouseRoomSocket`.
- Người kể KHÔNG nâng: khung của hai bản khác nhau từ gốc (Tứ Linh: server xếp ghế, 901 phần thêm, 907 + 908, MD5, top, lịch sử;
  bản thường: client tự xếp ghế, 901 TỔNG, MỘT 907). Mỗi bản một người kể, dùng chung các mảnh nhỏ của họ.

**Riêng bản thường — `Games/XocDia/Classic/` + `Platform.Protocol/XocDia/Classic/`:**
- `XocDiaSevenGatesOptions` (từ 2026-12-17 ở `Games/XocDia/SevenGates/`, bản thường mượn qua `XocDiaClassicHosting.Options`): 6 bàn
  (chỉ số 0..5 ↔ mức), mức tối thiểu, `mM`, phỉnh (chờ §12.4).
- `XocDiaClassicGame : IHouseRoomGame` (gid 9): sảnh 300 / 307 / 308; vào / rời (đang có cược trong ván ⇒ từ chối rời); lệnh 900
  (qua bộ ghi cược của họ; `v ≤ 0` ⇒ `{cmd:1,"Cược không hợp lệ"}`), 102 (chat theo bàn, chính sách LiveChat như Tứ Linh).
- `XocDiaClassicNarrator`: mỗi host tự đọc DB và kể 202 / 200 / 900 / 901 / 904 / 907 / 102 / 1105 / 205 / 7 cho watcher của bàn.
- Bàn ảo: khách = tên kind 3 qua `CrowdNames` (gid 9, Guests theo bàn); tiền theo dải mức; KHÔNG xếp ghế ở server (client xếp 8
  người giàu nhất): `ps` = 14 người giàu nhất (8 ghế + 6 trong popup) + `ruc` cho phần còn lại; cược ảo hiển thị như Tứ Linh.
- Khung vàng JSON + MessagePack cho mọi khung §11.6; e2e qua socket thật + DB (như `XocDiaTuLinhGatewayTests`).
- Migration nhỏ: BỎ `DEFAULT 14` của `game.xocdia_chat.game_id` (mọi host đang chạy đã ghi game từ bản mang V027) — đi cùng bản
  phát hành này.

### 12.3 Đụng tệp chung (báo trước)

- 4 host thử của lead (`RoomHost`, `SocketProtocolTests`, `TableHostSocketTests`, `RoomTileTests`): đổi dòng stub Xóc Đĩa thành
  `AddNoXocDia()` (6a). `Program.cs`: thêm `AddXocDiaClassic()`. Compose: `Crowd__Uses__9__*` + công tắc bàn ảo bản thường.
- 🔴 `CrowdNames` rút chỗ theo gid TĂNG (server-17): gid 9 đứng TRƯỚC 14 / 16 / 407 ⇒ thêm chỗ của 9 làm tên ghế / khách của các game
  sau xáo MỘT lần lúc triển khai (phần tên 9 chiếm) — báo server-17 / a2 / 69 trước khi bật.
- `availableGames`: gid 9 tên hiển thị "Xóc Đĩa" (bản mẫu client ghi nhầm "Bầu Cua").

### 12.4 Số của bàn — ĐÃ CHỐT 2026-10-17 (chủ dự án, qua lead) — xem `HOP-DONG-XOC-DIA.md` §11.8

`mM` = 1 × mức · phỉnh 1/5/10/50/100 × mức · chơi nhanh = bàn mức cao nhất đủ `mM` · cược tối thiểu = mức, không trần — một chỗ:
`XocDiaSevenGatesOptions.For` (bản thường: `XocDiaClassicHosting.Options`).

### 12.6 Bàn ảo — phương án A (lead), mã 2026-10-17, phát hành TẮT

- **S0** `XocDiaTuLinhVirtualPinTests`: 5 ghim SHA-256 đầu ra Tứ Linh (tiền khách, kế hoạch ván, khách theo phòng, đời bàn, chatter
  seed) trên mã CŨ trước khi dời — test thống kê không thấy một lần rút bị đổi thứ tự.
- **S1–S6** nâng lên họ: `XocDiaPerson`, `XocDiaVirtualShape` (RoomShape, GateFamily, VirtualRhythm, VirtualChips),
  `XocDiaVirtualPlan` (+PlanSalts), `XocDiaGuests` (+GuestSalts), `XocDiaVirtualTable` trừu tượng (phòng theo chỉ số; bản cung cấp
  shape, tiền khách, phân phòng, kế hoạch), `XocDiaBotChatter` + `IXocDiaChatVoice`. Tứ Linh = lớp con/chuyển tiếp, ghim giữ băm.
- **C1–C7** bản thường: `BotAudience` 9 ⇒ 100 (chỉ để có độ đầy; ghim tên các game khác giữ băm); `XocDiaSevenGatesVirtualShape` (đề
  xuất, HOP-DONG §11.10); `XocDiaSevenGatesVirtualTable` + `XocDiaSevenGatesBotChatter` (giọng client bản thường); hosting khoá riêng; 901
  dòng đám đông (bộ ghi riêng, không nới `TableWire.Uid`); xếp ghế có khách; người kể. Ranh giới tiền: test phản chiếu (kiểu ảo
  không giữ writer/store/ledger/balances/DB), e2e canh `ILedgerAccounts` (đọc số dư mã khách ⇒ đỏ), DB chỉ dòng người chơi.
- **Bật**: hỏi chủ dự án số (lead đưa), rồi một commit compose (HOP-DONG §11.10) + báo các luồng về xáo tên một lần.

### 12.5 Lộ trình con

6a DI theo gid → 6b người lái của họ → 6c watcher của họ (mỗi bước: test Tứ Linh xanh nguyên) → 6d bản thường (options, khung,
game, người kể, bàn ảo, e2e) → 6e vá client (worktree sạch) → 6f CI + triển khai (gid 9 ĐÓNG; game-probe ĐẠT "closed and not driven
yet" → sau khi người lái chạy là "driven") → chủ dự án nói "phát hành client" + "mở gid 9" với phiên chạy lệnh.
