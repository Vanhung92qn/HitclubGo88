# Thiết kế — KỲ LÂN / Sun Lân (Qilin, gid 508), đi hết đường tiền
Ngày: 2026-11-06 (cập nhật 2026-11-10: trang admin bản 2, §10.1) · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server Kỳ Lân và plan; **chủ dự án duyệt theo đề xuất 2026-11-06** (Q1–Q11, §13; Q12 chờ lead).

Hợp đồng dây: `docs/HOP-DONG-QILIN.md`. Cổng: `docs/HOP-DONG-DUAL.md`. Khuôn: Rồng Hổ (`THIET-KE-RONG-HO.md`, cùng cổng Dual, có hũ
bản 2, chỉnh cầu, auto thua) và Sun Rồng (`origin/game/sunrong`, rút kết quả lúc đóng, mỗi lệnh cược một giao dịch). Chính sách can
thiệp: `TINH-NANG-CHO-PHEP.md`. Hũ: `THIET-KE-HU.md` (Mô hình A bản 2).

Mục lục: 0 Tóm tắt · 1 Phạm vi · 2 Luật (từ ảnh hướng dẫn) và toán · 3 Họ game · 4 Đăng nhập và socket · 5 Kiến trúc · 6 Luật thuần
· 7 Lược đồ · 8 Đường tiền · 9 Người lái, người kể, không lộ · 10 Can thiệp · 11 Hũ · 12 Bàn ảo, chat, top · 13 Câu hỏi · 14 Plan ·
15 Đụng tệp dùng chung

## 0. Tóm tắt

Game nhà cái một phòng. Mỗi ván: 28 s cược vào 7 cửa (Chẵn, Lẻ, Vàng, Hồng, Đỏ, Tím, Lam); lắc **3 xúc xắc**; **kỳ lân đi đúng
tổng số chấm (3–18 ô)** trên bàn cờ **32 ô** vòng tròn, **từ ô nó đứng ở ván trước**; ô dừng cho **một màu và chẵn/lẻ** — hai cửa
thắng. Ba xúc xắc giống nhau ⇒ tỷ lệ ăn ×1,5. Một minislot 3 viên ngọc: 3 viên cùng màu cửa thắng ⇒ nổ hũ cửa đó, chia theo tỷ lệ
cược trên cửa (đúng công thức của bản 2). Toàn bộ luật có trong ảnh hướng dẫn của client (chữ nằm ở kênh alpha của
`qilin_game/sprites/huongdan.png`, đọc bằng cách ghép lên nền tối).

Năm điều định hình thiết kế, đều rút từ mã client:

1. **Họ game mới `Qilin`.** Luật không trùng Xóc Đĩa, Sicbo hay Tài Xỉu (§3). Một bản ⇒ mã ở tầng họ.
2. **Ván mang trạng thái từ ván trước**: ô xuất phát = ô dừng của ván trước. Lưu trong dòng ván (`start_position`), không trong RAM.
3. **Kết quả rút lúc đóng cược** (client không có MD5): xúc xắc, ô dừng, 3 viên ngọc = `NULL` tới bước đóng (CHECK), ghi đúng một
   lần trong giao dịch đóng. 202 lúc đang cược chỉ mang ô xuất phát.
4. **Không nối được nếu không vá client**: URL socket chỉ lấy từ khoá `qilin_socket` của `endpoints.json` (đang `""`) và không gắn
   `?token=`; đăng nhập gọi `loginAccessToken` mà server chưa có. Đề xuất một vá client nhỏ, không đụng identity (§4).
5. **Toán của ảnh hướng dẫn không có biên cho nhà cái ở Chẵn/Lẻ** (101,39 %) và cửa màu đổi RTP theo ô đang đứng (55,6–125 %).
   Chủ dự án chọn (Q2, Q3); thiết kế mặc định theo đúng ảnh.

## 1. Phạm vi

- **Làm:** bundle `qilin_game`, scene `qilin_scene`, gid **508** (`QilinConfig.ts:40`), icon `ico_qilin_game` (đã có ở
  `deploy/client/available-games.json:6`, màn ngang). Zone `"ShakeDisk"`, plugin `"QilinPlugin"` (`QilinEventSocket.ts:24-25`).
- **Thứ tự** (prompt lead + Q8): đăng nhập + lõi tiền + game → chỉnh cầu + auto thua + trang admin → hũ → bàn ảo + chat + top ảo
  nếu chủ dự án duyệt.
- **Không làm:** gộp `main`, deploy, mở công tắc, phát hành client (việc của lead). Không đổi hành vi Xóc Đĩa Tứ Linh, Bầu Cua Lộc
  Thú, Aviator, Rồng Hổ: không chạm `Games/Dual/**`, `Realtime/**` (chỉ thêm một `IDualGame`).

## 2. Luật (từ ảnh hướng dẫn) và toán

### 2.1 Luật nguyên văn ảnh hướng dẫn

> "Sun Lân là trò chơi dựa vào kết quả của 3 viên xúc xắc để xác định quãng đường mà Lân di chuyển. Ô cuối cùng mà Lân di chuyển đến
> là kết quả của phiên. Lân sẽ đi được tối thiểu là 3 ô và tối đa là 18 ô." · "Lân sẽ di chuyển từ ô hiện tại của phiên trước đến
> cuối cùng của phiên này dựa vào kết quả của 3 viên xúc xắc." · "Khi ra 3 xúc xắc giống nhau thì tỷ lệ ăn sẽ được x1.5 lần." ·
> "Dựa vào ô cuối cùng Lân dừng là màu gì và Chẵn hoặc Lẻ để làm kết quả của phiên." · Điều kiện nổ hũ: "Kết quả của 3 màu minislot ở
> hũ giống nhau và trùng với màu cửa thắng của phiên thì nổ hũ cửa đó." · "Thưởng hũ = Cược của bạn / Tổng cược × Tiền hũ".

Ảnh bàn cược: **Chẵn 1:2 · Lẻ 1:2 · Lam 1:3 · Tím 1:3 · Đỏ 1:5 · Hồng 1:10 · Vàng 1:10**. Client in nhãn tỷ lệ từ server
(`QilinBetItemView.ts:91` `"1:" + ert`) ⇒ server gửi đúng các số này.

### 2.2 Bàn cờ (hợp đồng §7)

32 ô, mã 1..32 (`QilinBoard.settitleCount` → `configById(t + 1)`), màu theo `QILIN_TILE_TABLE` (`QilinTileConfig.ts:17`), khớp
từng ô với ảnh hướng dẫn: Vàng 3 ô (1, 11, 22) · Hồng 3 (6, 17, 27) · Đỏ 6 (4, 9, 14, 19, 24, 30) · Tím 10 · Lam 10. Bước đi:
`end = (start − 1 + d1 + d2 + d3) mod 32 + 1` (`QilinGameManager.ts:518` tính ngược đúng công thức này).

🔴 Chẵn/lẻ của ô: bảng client có trường `isEven` nhưng **client không dùng nó** (chỉ lưu, `QilinTile.ts:277`); kết quả chẵn/lẻ đến
từ server (`gr`). Bảng đó khớp **số ô** ở ô 1–23 và **ngược** ở ô 24–32 (ô 24 `isEven: false`…) — 15 ô chẵn / 17 ô lẻ. Q3.

### 2.3 Toán (vét cạn 216 cách gieo × 32 ô xuất phát bằng một kịch bản python của làn; bước 1 biến nó thành test phân số trong `Games.Qilin`)

"1:N" = trả N lần cược, gồm vốn (cửa màu nào cũng đúng 30/32 khi ô dừng đều — dấu hiệu đúng nghĩa). ×1,5 áp lên số trả của mọi cửa
thắng khi ba xúc xắc giống nhau (`setBonusEntries` bật dấu "x1.5" trên **cả hai** cửa thắng, `QilinRoundController.ts:160-163`).

| Cửa | RTP trung bình (ô xuất phát đều) | thấp nhất theo ô | cao nhất theo ô | số ô xuất phát cho > 100 % |
|---|---|---|---|---|
| Vàng, Hồng (1:10) | 95,05 % | 55,56 % | 125,00 % | 14 / 32 |
| Đỏ (1:5) | 95,05 % | 83,33 % | 104,17 % | 16 / 32 |
| Tím, Lam (1:3) | 95,05 % | 64,6–66,7 % | 118,75 % | 13–15 / 32 |
| Chẵn, Lẻ (1:2), chẵn/lẻ theo **số ô** | **101,39 %** | 101,39 % | 101,39 % | 32 / 32 |
| Chẵn / Lẻ theo bảng `isEven` của client | 95,05 % / 107,73 % | | | |

- Không ×1,5: cửa màu 93,75 %, Chẵn/Lẻ (số ô) đúng 100 %.
- Vì ô xuất phát là công khai, người chơi tính được ván nào cửa nào > 100 % (tổng 3 xúc xắc dồn ở 9–12). Trung bình dài hạn vẫn như
  cột 2 vì vị trí kỳ lân trải đều trên 32 ô (bước 3..18 có cả chẵn lẫn lẻ ⇒ xích Markov đều).
- Trả lớn nhất: 100 tr × 10 × 1,5 = 1,5 tỷ < 2^53.

## 3. Họ game: `Qilin` mới (Q1)

| Họ có sẵn | Kết quả quyết định bởi | Vì sao không phải bản của họ đó |
|---|---|---|
| Xóc Đĩa | 4 đồng xu đỏ/trắng | Qilin không có xu; cửa là màu ô bàn cờ |
| Sicbo | tổ hợp 3 xúc xắc (tổng, bộ ba, cặp, mặt) | Qilin chỉ dùng **tổng** để đi bước; tiền phụ thuộc ô dừng và ô xuất phát (trạng thái giữa các ván) |
| Tài Xỉu | tổng 3 xúc xắc lớn/nhỏ, cân cửa | như trên; Qilin là game đối nhà cái |

Chung với Xóc Đĩa Tứ Linh chỉ có **hình dạng dây** (zone `ShakeDisk`, lệnh 900/901/1953/904/907/908/202, trạng thái `OPEN_DISK`):
khung dây là việc riêng mỗi game, không phải "luật họ". ⇒ đề xuất **họ mới `Qilin`**, một bản (gid 508) nên mã ở tầng họ; bảng
`game.qilin_*` có `game_id`, tầng họ không ghi cứng gid (CLAUDE.md §2).

## 4. Đăng nhập và socket (Q4)

### 4.1 Client làm gì (hợp đồng §2)

1. `GET <IDdomainURL>?command=loginAccessToken`, header `Authorization: <user_token>` (`QilinHttpManager.ts:87`; `QilinConfig.ts:22`).
   Thành công khi `status == 0 && data` ⇒ dựng ảnh đăng nhập `{loginInfo: JSON.stringify(data.info), signature, accessToken,
   refreshToken}` rồi **ghi đè `localStorage.user_token` và `refresh_token`** bằng giá trị trả về (`QilinHttpManager.ts:96`).
2. `new WebSocket(qilin_socket)` — **chỉ** khoá `qilin_socket` của `endpoints.json` (`QilinConfig.ts:21`, `:79`), không có khoá
   get-bid, **không gắn `?token=`** (`wsToken` được lưu nhưng không ai dùng: `grep wsToken` chỉ ra `QilinHttpManager.ts:96`, getter, và
   `QilinChatHelper.ts:45`).
3. `[1,"ShakeDisk",user_name,user_password,{info,signature,pid:4,subi:true,slom:false}]` (`QilinSocketConnection.ts:152-157`).
4. Mỗi 1.200 s gọi `?command=refreshToken&refreshToken=<rt>` (`QilinHttpManager.ts:188`) — lệnh đã có.

Server hôm nay: `/ws/dual` đòi `?token=<wsToken>` trước khi nâng cấp (401 nếu thiếu, `HOP-DONG-DANG-NHAP.md` §4.1); `loginAccessToken`
chưa có (`grep -r loginAccessToken backend/src` = 0; `HOP-DONG-DANG-NHAP.md:293`). ⇒ **Không vá client thì không nối được**, dù chọn
cách nào dưới đây.

### 4.2 Hai cách

| | **B — vá client, không `loginAccessToken` (đề xuất)** | A — thêm `loginAccessToken` ở identity + vá URL |
|---|---|---|
| Vá client | `QilinHttpManager.getLoginInfo`: ảnh đăng nhập lấy từ phiên sảnh đang có (`GameConfigManager.signature`, `.loginInfo`, `localStorage.user_token`/`refresh_token`), không gọi HTTP; `QilinConfig.socketUrl`: `__EP.url('qilin_socket') \|\| GameConfigManager.DualWSURL.split("?")[0]` + `"?token=" + GameConfigManager.wsToken` — đúng cách vá #12 Rồng Hổ, #20 Aviator | Chỉ phần URL + token như B |
| Server | Không đổi gì ngoài `IDualGame` | Lệnh mới ở `/id` (tệp dùng chung identity, báo lead): kiểm access token, cấp **chữ ký mới** + **refresh token anh em không xoay** (client ghi đè `refresh_token` của sảnh bằng nó — trả rỗng thì lần tải trang sau sảnh mất tự đăng nhập), trả lại access token đã nhận, `wsToken`, `info{username,displayName}` |
| Rủi ro | Không thêm bề mặt xác thực | Thêm một đường cấp chữ ký + refresh token ⇒ soát đối kháng đường auth; đổi ngữ nghĩa "RT anh em" (hôm nay chỉ cấp trong 60 s hai tab) |
| Lợi | Làm ngay, như hai game Dual đã vá | 17 bundle khác (họ C5, livestream, sportbook…) cũng gọi `loginAccessToken` — làm một lần thì chúng bớt một vá, nhưng chúng còn nhiều khoá Tier-2 khác phải vá |

Đề xuất **B**: kỹ thuật, người chơi không thấy khác (CLAUDE.md §7 "được sửa thẳng"). `loginAccessToken` để dành tới khi một game cần nó
mà không vá được. Số vá do lead cấp; nhánh `qilin/client` từ `origin/main` repo client, worktree `H:\client-qilin`.

## 5. Kiến trúc (khuôn Rồng Hổ, viết bên cạnh)

| Tầng | Chỗ | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.Qilin` (mới) | `Door`, `Board` (32 ô), `Dice`, `Walk`, `Paytable`, `SlotGems`, `RoundRules`, `BetAdmission`, `RoundSchedule`, `AutoLose`, `ResultChoice` — không I/O, không đồng hồ, RNG tiêm (`IRandomSource`) |
| Giao thức | `Platform.Protocol/Qilin/` | `QilinWire` (plugin, lệnh, `coins`, `ets` có `ert`), `QilinFrames` (mọi khung qua `DualFrames.Extension(508, …)`) + khung vàng |
| Lưu ván + sổ | `Platform.Infrastructure/Games/Qilin/` | `IQilinRoundStore`, `QilinRoundStore` (mở / cược / đóng / quyết toán / huỷ-hoàn), `QilinHistoryStore`, `QilinRecords` |
| Host | `Platform.GameHost/Games/Qilin/` | `QilinDualGame : IDualGame`, `QilinCommands`, `QilinDriver` (lease), `QilinNarrator` + `QilinWatcher` (mọi host), `QilinHosting`, `QilinServiceCollectionExtensions` |
| Đối soát | `LedgerReconciler.Qilin.cs` + nhánh cuối enum `ReconciliationReport` | §8.6 |
| Admin (bước 7–8) | `Backoffice/QilinResultAdmin.cs`, `Platform.Admin/web/src/Qilin.tsx` | §10, §11 |

## 6. Luật thuần (`Games.Qilin`)

- `Door`: `Even=0, Odd=1, Yellow=2, Pink=3, Red=4, Purple=5, Blue=6` (= `eid`, `QilinGameTypes.ts:56-62`).
- `Board`: 32 ô, màu theo bảng client; chẵn/lẻ theo Q3 (mặc định số ô). `Board.DoorsOf(tile)` = {màu, chẵn/lẻ}.
- `Dice(d1,d2,d3)` 1..6; `Steps = d1+d2+d3`; `IsTriple`. `Walk(start, dice)` → ô dừng.
- `Paytable.Rate(door)` = 2/2/10/10/5/3/3 (phần vạn trong mã: 20000…); `Paytable.Return(stake, door, triple)` =
  `stake × rate × (triple ? 3 : 2) / 2`, chia nguyên làm tròn xuống — phần lẻ (chỉ khi cược lẻ đồng) ở lại với nhà cái qua `HouseNet`
  (quy tắc 8: không đồng nào bốc hơi, tài khoản có tên là `house_capital`).
- `SlotGems`: 3 viên, mỗi viên một cửa 0..6 (màu viên: Chẵn đen, Lẻ lục, …, `QilinSlotMachineController.ts` bảng skin). Ván thường:
  rút đều trên 7³ − 7 = 336 bộ **không** ba viên giống nhau. Ván nổ hũ: 3 viên của cửa nổ.
- `RoundRules.Settle(bets, start, dice)` → mỗi người Σ `Return`; `HouseNet` = Σ cược − Σ trả.
- `BetAdmission` (Q6): tối thiểu 1.000; trần 100 tr mỗi (người, cửa, ván); chỉ khi ván mở theo **đồng hồ DB**; `eid` 0..6; ≤ 2^53 − 1.
- `RoundSchedule` (Q5): `bet 28 s` → đóng + 907 → quyết toán + 908 sau `reveal` → 904 kế sau `rest`. Lịch chép vào dòng ván lúc mở.
- `AutoLose.Worst(bets, start)`: vét 216 cách gieo, chọn `HouseNet` lớn nhất, hoà thì rút đều (RNG mật mã).
- `ResultChoice` (chỉnh cầu, Q7): từ ô đích (+ có/không bộ ba) ra một cách gieo, rút đều trong các cách gieo hợp lệ.

## 7. Lược đồ (V290–V299; dấu EF từ `20261106120000`, phải sau mọi dấu đã áp trên prod lúc lead gộp)

**V290 `qilin`** (`20261106120000_Qilin`, khuôn V100 Rồng Hổ + V230 Sun Rồng):

- `game.qilin_round`: `id`, `game_id`, `gn` (số phiên client thấy, `UNIQUE(game_id, gn)`), `status` (1 mở · 2 đóng · 3 quyết toán ·
  4 đang huỷ · 5 đã huỷ), mốc `opens_at / closes_at / settles_at / next_at` (đồng hồ DB), `start_position` 1..32 (NOT NULL, lúc mở),
  `d1 d2 d3` 1..6, `end_position` 1..32, `gem1 gem2 gem3` 0..6 — **NULL khi `status = 1`, NOT NULL từ 2** (CHECK), `end_position =
  (start_position − 1 + d1 + d2 + d3) % 32 + 1` (CHECK); `jackpot` bool. Một ván sống mỗi game (chỉ mục từng phần). Trigger chỉ khẳng
  định: bước trạng thái hợp lệ; kết quả chỉ ghi được ở bước 1 → 2 và không đổi sau đó.
- `game.qilin_bet` (một dòng mỗi lệnh, `UNIQUE(round_id, player_id, request_id)`), `game.qilin_round_player` (vị thế theo cửa),
  `game.qilin_round_door` (tổng thật mỗi cửa).
- Sổ cái: `AccountKind.QilinRoundEscrow = 68` (`qilin_round_escrow`), `LedgerReferenceKind.QilinRound = 26`. Giao dịch dùng lại
  `Bet 20 / Settle 21 / VoidRefund 22`.
- `game.lease(508)`, `game.game_switch(508, ĐÓNG)`, `GameSwitchStore.StatusSql` thêm `qilin_round`; quyền `platform_app` theo cột.
- Ô xuất phát của ván mới = `end_position` của ván gần nhất đã đóng (status 2/3) của game, không có thì 1 — tính trong câu `INSERT`
  mở ván (cùng giao dịch với kiểm "một ván sống").

**V291 `qilin_compaction`** (`20261106121000_QilinCompaction`): chép **nguyên** 5 hàm nén từ bản có dấu EF cao nhất trên `origin/main`
lúc làm (hôm nay `V251_xeng_compaction.sql`, `20261106041000`; nếu Sun Rồng gộp trước thì V231 `20261106061000`), chỉ thêm nhánh
tham chiếu 26; ghi tên tệp gốc trong commit. **V292** chỉnh cầu (bước 7), **V293** hũ (bước 8), **V294** trang admin bản 2 (chỉ đọc,
§10.1, `20261110120000_QilinAdminBoard`).

## 8. Đường tiền (CLAUDE.md §3 — không thương lượng)

### 8.1 Cược `900` — mỗi lệnh một giao dịch (khuôn Sun Rồng/Aviator)
Khoá `account_id` tăng dần; ván phải còn mở theo đồng hồ DB (`UPDATE … WHERE status = 1 AND now() < closes_at` giữ khoá dòng ván);
số dư đọc **trong** giao dịch có khoá; −stake `player_main` / +stake `qilin_round_escrow(round)`; dòng `qilin_bet` + vị thế + tổng cửa;
khoá chống trùng `ql:bet:{round}:{player}:{request}` (request 62 bit do server sinh **ngoài** vòng thử lại), intent ghi đủ nội dung.
Chỉ trả 900 sau `COMMIT`.

### 8.2 Lô `1953` ("Cược lại phiên trước", "Cược x2") — một giao dịch, tất cả hoặc không
Một lệnh người chơi = một nghiệp vụ tiền. Cửa nào vượt trần / thiếu tiền ⇒ từ chối cả lô, chưa ghi gì.

### 8.3 Đóng (lúc `closes_at`)
`open → closed` có điều kiện (kiểm số dòng = 1), cùng giao dịch: rút xúc xắc + 3 viên (RNG mật mã) → cần gạt (bước 7–8) → ghi kết quả
một lần. Không tiền. Hũ góp ở đây (bước 8).

### 8.4 Quyết toán (lúc `settles_at`)
`closed → settled` + MỘT giao dịch nhiều bút toán: escrow → `player_main` từng người theo `RoundRules.Settle` (đọc kết quả **đã lưu**,
không tính lại từ RNG); phần dư escrow ↔ `house_capital` theo `HouseNet` (âm thì nhà cái bù); escrow về 0; tổng = 0 (ràng buộc hoãn tới
COMMIT). Khoá `ql:settle:{round}`. Ván nổ hũ: `JackpotStore.PayWalletSharesAsync` **trước** giao dịch này (§11).

### 8.5 Huỷ-hoàn
Chỉ ván **chưa đóng** (lỡ giờ đóng / mất lease quá hạn): `open → voiding → voided`, hoàn đủ từng cược, khoá `ql:void:{round}`; client
nhận 310. Ván đã đóng luôn đi tới quyết toán. Ván huỷ không di chuyển kỳ lân.

### 8.6 Đối soát (`LedgerReconciler.Qilin.cs`)
Tám phép `Qilin*` (cuối enum `ReconciliationCheck`):
- ký quỹ ván xong = 0; ván sống giữ đúng Σ cược; vị thế khớp cược;
- mỗi người nhận đúng phần của mình; ván trả đúng cửa thắng của ô đã lưu × tỷ lệ (× 1,5 khi bộ ba, làm tròn xuống từng cược);
- không cược nào sau giờ đóng; game giữ đúng lịch;
- chuỗi ô: `start_position` mỗi ván = ô ván trước để lại (ô dừng, hoặc ô xuất phát nếu ván đó bị huỷ).

Phép "không thấy lỗi" phải đếm số ván đã kiểm.

Không kiểm (giống Sun Rồng, vòng soát 06/11 chỉ ra): bút toán Bet trừ đúng ví của `player_id` trên dòng cược. Hiện chỉ so tổng ký quỹ;
lệch người sẽ chỉ bị phép N3 của bước nén bắt. Mã hiện tại không tạo được lệch đó (giao dịch cược ghi dòng cược và bút toán cùng một
người). Ghi cho lead: thiếu chung của mọi game cược theo ván.

### 8.7 Lỗi
Hợp đồng lỗi ba loại của P1; kết quả không rõ ⇒ gửi lại **cùng khoá**. Không nuốt lỗi; không trả "thành công" trước `COMMIT`.

## 9. Người lái, người kể, không lộ

- **Người lái** `QilinDriver` (khuôn `RongHoDriver`): lease `game.lease(508)` có rào epoch, vòng bước mở → đóng → quyết toán → ván
  kế; khôi phục ván dở khi khởi động; `IDrainParticipant` trao lease, không void (L5). Lỗi DB tạm (`DatabaseWork.IsTransient`) ⇒
  Warning, không Error.
- **Người kể** ở MỌI gamehost (L4): đọc DB theo nhịp (~250 ms + gợi ý bus), phát 202/200/904/901 (gộp 400 ms)/907/908/207/206 cho
  watch trên host đó. Ảnh chụp khi tụt.
- 🔴 **Không lộ kết quả**: bản ghi người kể đọc từ DB chỉ có cột kết quả khi `status ≥ 2`; 907 chỉ sau `COMMIT` đóng; 202 lúc đang cược
  mang `cpos` = ô xuất phát, `resultDice`/`dice` của **ván trước**; kết quả không bao giờ vào log. Có test quét mọi khung trước 907.
- **Cổng:** `QilinDualGame : IDualGame` — `GameId 508`, `Plugins ["QilinPlugin"]`; lệnh và ngân sách: hợp đồng §4. Ngân sách theo
  người chơi như Rồng Hổ (900 + 1953: 10 rồi 1/200 ms, Ordered; 102 Droppable; 1954/1960/1963 Foldable).
- **Trả lời 1950:** `1950 {gid}` → **`100`** (uid, tên, số dư đọc lúc đó — nguồn duy nhất của "mình" ở client, hợp đồng §5.1) → `202`.
  🔴 Gửi 100 trên Dual cần lead duyệt (L7) — Q12. Công tắc đóng ⇒ `369` (client đóng game sau 3 s).
- **Cược:** 900 riêng người cược sau `COMMIT`; 901 gộp ~400 ms cho **mọi** watch (kể cả người cược: client tự bỏ phỉnh của mình); 1953
  riêng, **không kèm `ps`/`ets`** (có thì client xoá cược của mình nếu thiếu mình, hợp đồng §5.4).

## 10. Can thiệp (bước 7, V292) — khuôn Rồng Hổ 2c / Sun Rồng bước 7

| Cần gạt | Cách làm |
|---|---|
| Chỉnh cầu (Q7) | Admin chọn **ô đích** trong 16 ô kỳ lân tới được từ ô xuất phát của phiên đang cược (3..18 bước), tuỳ chọn "ba xúc xắc giống nhau" (chỉ ô cách 3/6/9/12/15/18). Hàm `game.admin_set_qilin_result` (vai trò `result_setter`) ghi lệnh gắn `round_id`. Bước đóng áp lệnh của đúng phiên đó: rút đều một cách gieo cho ô đó |
| Auto thua | `game.result_control(508)` %, trang "Auto thua" chung; trúng % và có cược thật, không chỉnh cầu, không nổ hũ ⇒ `AutoLose.Worst` |

Thứ tự lúc đóng: chỉnh cầu > nổ hũ > auto thua > RNG. Câu cần gạt bị DB từ chối ⇒ về savepoint, ván dùng RNG (phanh hỏng thì ĐÓNG,
quy tắc 16). Chỉ khi đăng ký đóng. Trang **Chỉnh cầu → Kỳ Lân**: bản 1 (bàn cờ 32 ô, tiền thật mỗi cửa, lệnh chờ, 60 phiên, nhật
ký) đã thay bằng bản 2 — §10.1; bảng đọc qua `game.qilin_admin_table` (`admin_board_reader`).

### 10.1 Trang admin bản 2 (V294, 2026-11-10)

Chủ dự án (2026-11-08) duyệt trang Sun Rồng bản 2 làm mẫu — "đẹp, hiện đại, nhiều hiệu ứng, vừa mắt" (`THIET-KE-SUN-RONG.md` §9.2) —
và bảo làm lại trang Kỳ Lân theo đó. Ô auto thua không có ở trang này (chỉ ở mục **Auto thua**). Tiền đi đúng như trước: trang chỉ đọc
thêm, cần gạt vẫn là `admin_set_qilin_result` / huỷ lệnh chờ / `admin_ask_qilin_jackpot` của V292–V293.

- **Sân khấu:** bàn cờ 32 ô đúng bố cục client (lưới 9 × 9: 9 ô trên, 8 phải, 8 dưới, 7 trái, đánh số theo chiều kim đồng hồ; màu
  ô theo `Games.Qilin.Board`), hào quang bảy màu quanh bàn. Lúc cược: vòng đếm ngược giữa bàn (đỏ 5 s cuối), **chỉ các ô lệnh tới
  được sáng** (không bộ ba: cách 4–17 ô; bộ ba: 3, 6, …, 18), mỗi ô ghi "nhà cái nếu dừng ở đây" (±), ô lời nhất có sao (chỉ khi một
  ô duy nhất), ô đã đặt có viền nhịp, ô xuất phát viền đứt. Sau lúc đóng (đồng hồ của server, không phải của trình duyệt): xúc xắc lăn
  ~2,6 s, rồi **kỳ lân nhảy từng ô** (≤ 0,52 s một bước, nén lại nếu sắp tới `settles_at`), ô đã đi qua sáng dần; trang mở giữa chừng
  thấy kỳ lân đúng chỗ nó đang đứng (vị trí là hàm của thời gian). Dừng: ô sáng rực, chùm hạt màu ô, ba viên máy hũ rơi vào; ván nổ hũ:
  hào quang vàng, hạt vàng rơi, bảng "NỔ HŨ" kèm số. Kỳ lân và xúc xắc vẽ bằng SVG/CSS (client là spine/3D, không có ảnh tĩnh để chép).
- **Bên phải:** số ván, pha (nhận cược · chờ đóng · gieo · đang đi · đã dừng · huỷ), cần gạt đã áp (ô xúc xắc rút → ô đặt), thanh đếm
  ngược + ô kỳ lân đứng, kết quả (ô, màu · chẵn lẻ, ×1,5 nếu bộ ba, nguồn), ba viên, 4 ô số (người chơi · tổng cược thật · ô nhà cái
  lời nhất · ô nhà cái lỗ nhất lúc cược; sau khi dừng: nhà cái ván này · trả người thật), **công tắc "Bộ ba"** (áp cho cả bấm ô lẫn bấm
  cửa), lệnh chờ (huỷ được) và lệnh hẹn nổ (sọc chạy).
- **Bảy cửa:** viên ngọc màu cửa (Chẵn là viên đen của client — xám đá, sáng hơn ở giao diện tối), "1 : N" và số ô / 32, tiền thật (số
  chạy), thanh %, số người, **"nhà cái nếu ra"** = tốt nhất cho nhà cái trong các ô lệnh tới được thắng cửa đó (một ô thắng hai cửa:
  chẵn/lẻ + màu, nên nhà cái giữ = tổng cược thật − hai cửa thắng × N, bộ ba × 1,5 làm tròn xuống; phần hũ người thật tính riêng) kèm
  số ô đó. **Bấm một cửa = đặt ô đó** (ô nhà cái lời nhất của cửa); bấm một ô trên bàn = đặt đúng ô. Cửa của ô đã đặt (hai cửa) có viền
  xoay, cửa hẹn nổ viền vàng, cửa thắng rực sáng; "Nhà lời nhất" trên hai cửa của ô lời nhất. Ngoài lúc cược: cửa thắng ghi "nhà cái ván
  này".
- **Hũ, người cược, hôm nay, lịch sử, nhật ký:** như Sun Rồng §9.2 — 7 cửa hẹn nổ; hai thẻ "Ván này" / "Ván vừa kết thúc" (ảnh đại
  diện như game chọn: `avatar_` + |id mod 20| + 1, 22 ảnh chép từ client vào `public/qilin/avatars/` — `public/qilin/SOURCES.md`, sha256
  từng tệp); hôm nay: lãi lỗ nhà cái, đường cộng dồn, **tần suất cửa thắng** so với tỷ lệ ô trên bàn (16, 16, 3, 3, 6, 10, 10 / 32),
  **cột ô kỳ lân dừng** (32 cột theo thứ tự đi), người chơi hôm nay (huy hiệu hạng vẽ CSS, sắp xếp theo cột); 60 ván lọc tất cả / có
  người cược / có can thiệp / nổ hũ (ô ghi số ô dừng + chẵn/lẻ, màu ô); ngăn chi tiết (ô xuất phát, xúc xắc, số bước, ô dừng, ba viên,
  tiền mỗi cửa — hai cửa thắng sáng, người cược, lần hẹn nổ, cần gạt), Esc đóng; 30 lệnh cần gạt.
- **Chuyển động** CSS + SVG, không thư viện mới; giảm chuyển động ⇒ tắt hết, kỳ lân không nhảy (tới thẳng ô dừng sau xúc xắc). Màu 7 cửa là
  biến CSS (`.q0`…`.q6`); vị trí kỳ lân và mọi giá trị động ghi qua CSSOM (CSP không có `unsafe-inline`). 390 px không trượt ngang.
  Hỏi bảng mỗi 2 s, ngày mỗi 15 s và ngay khi có ván mới kết thúc (đo trên máy chủ giả: 34 yêu cầu / phút < 60).
- **Dữ liệu (V294 `20261110120000_QilinAdminBoard`, chỉ đọc, khuôn V234):** `game.qilin_admin_players(gid, round)` (quyền người gọi,
  thuộc `admin_board_reader`, chỉ chạy trong ba hàm dưới) — người thật của một ván: tên, tài khoản, nhãn hiệu lực, số dư ví + két, lãi
  lỗ trọn đời (`report.player_lifetime`), IP lần đăng nhập gần nhất, cược từng cửa (`gate`), số lệnh, nhận, phần hũ ví;
  `game.qilin_admin_table` thay (cùng chữ ký): thêm `players`, `last` (ván kết thúc gần nhất 3/4 + người chơi), lịch sử thêm số người /
  hũ trả người thật / lúc kết thúc, hũ thêm `cap`; **bỏ `bets` và `autoLose`**; `game.qilin_admin_day(gid, since)` (ván kết từ đầu ngày
  nghiệp vụ — admin tính bằng lịch, quy tắc 14: tổng, `tiles` = số lần dừng mỗi ô, từng người ≤ 200, ván có người cược ≤ 500; ván hoàn
  tính riêng); `game.qilin_admin_round(gid, gn)` (một ván; không có ⇒ NULL ⇒ 404; ván đang cược không có kết quả — V290). Không thêm
  quyền bảng nào (V292/V140/V234 đã cấp đủ). Endpoint `qilin-day`, `qilin-round/{gn}` (cần phiên, như bảng).

## 11. Hũ (bước 8, V293 — Mô hình A bản 2, Q8)

- `game.jackpot_pool(508)`: mầm 50 tr · góp 650 phần vạn tổng cược ván · không trần (như Rồng Hổ, Sun Rồng — chủ dự án đổi được).
- Lệnh nổ: admin chọn cửa 0..6 cho phiên đang cược (`jackpot-pop 508 --gate`, nút trang admin, hàm của `jackpot_asker`).
- Lúc đóng: có chỉnh cầu ⇒ huỷ (`ForcedAtClose`); có người (khách ảo hoặc ví) cược cửa đó ⇒ nổ: rút đều một cách gieo cho ô dừng
  thuộc cửa đó (cửa màu: ô màu đó; Chẵn/Lẻ: ô chẵn/lẻ — 16 ô tới được luôn có đủ 5 màu và cả hai tính chẵn lẻ: khoảng cách lớn nhất
  giữa hai ô cùng màu là 11 < 16), 3 viên của cửa đó; chia theo `JackpotStore.CloseRoundWithinAsync` (bản `wallets`). Không ai cược ⇒ huỷ.
- Quyết toán: `PayWalletSharesAsync` trước giao dịch quyết toán; 908 có số dư gồm suất; 206 `{ba, wns:[{uid,mX}]}` **trước** 908 (hợp đồng §8: phải tới trước khi 908 được xử lý).
- Dây 207/206/1963, icon sảnh: hợp đồng §8. Bật bằng `Jackpot__Games__508__Enabled` + đăng ký đóng.
- Ván thường: không bao giờ 3 viên giống nhau.

## 12. Bàn ảo, chat, top ảo (bước 9 — chỉ khi chủ dự án duyệt Q9)

Client **không có ghế** (hợp đồng §11): chỉ tổng cửa, số người mỗi cửa (`uC`), nhãn tổng người, popup danh sách 12 người/trang,
chat, xếp hạng 1960. ⇒ khuôn **Aviator** (bàn ảo không ghế): tên `CrowdNames` (không ví, 0 dòng DB/sổ cái), cược ảo vào tổng cửa và
`uC`, danh sách người (200/1105/1106), chat sôi ~20 dòng/phút (≤ 50 ký tự), Vinh danh ảo 1960. Tiền thắng ảo tính bằng kết cục thật.
Mỗi thứ một công tắc, mặc định TẮT trong mã.

Đã làm (bước 9), khuôn Sun Rồng:
- `QilinVirtualPlan` (thuần, hạt giống từ số ván + id tên): 55 % khách cược mỗi ván, 1–3 cửa (Chẵn/Lẻ nhiều nhất, Vàng/Hồng ít nhất),
  phỉnh của client, mọi lệnh trong 90 % đầu giờ cược. 🔴 Không nhận lần gieo: chỉ biết ván mở bao lâu; ô dừng chỉ tới lúc 908 (trả khách).
- `QilinVirtualTable`: tiền khách trong bộ nhớ host (1 tr–200 tr, rải log), 0 dòng DB, 0 bút toán. Tổng cửa và `uC` của 901 = người
  thật + khách; 1105 đếm cả khách; 1106 người thật trước rồi khách (giàu trước). Hũ: lần đóng nhận tên khách theo cửa
  (`ShownToTheClose`), chưa kể tới lệnh cuối của kế hoạch thì không quyết lệnh nổ.
- `QilinBotChatter` + `QilinChatComposer`: gọi cửa vừa cược, phản ứng sau 908, câu vu vơ; trần 20 dòng/phút; im khi không ai xem; mọi
  câu ≤ 50 ký tự.
- `QilinVirtualTop`: 20 tên đua/ngày (`Crowd:Uses:508:Racers`), số tiền bịa chỉ ở 1960.
- Công tắc `Qilin:Bots:Enabled` / `ChatEnabled` / `VirtualTopEnabled` (mặc định tắt trong mã); compose bật cả ba cùng dòng
  `Crowd__Uses__508` (ghế 12 × 15 phút, khách 70 × 6 phút, đua 20). 508 đứng sau mọi game trong thứ tự `CrowdNames`: tên game khác không đổi.
- Số đo trên 15.000 tên (bài `QilinCrowdTests`): đỉnh tối ~83 khách ở bàn, ~45 người cược một ván; đêm ~32 / ~17. Đề xuất, chưa đo live.

## 13. Câu hỏi và quyết định

**Chủ dự án chốt 2026-11-06: "duyệt theo đề xuất"** — cả Q1–Q11 và plan §14. Q12 thuộc lead (báo lúc bàn giao).

| # | Câu hỏi | Đề xuất | Vì sao |
|---|---|---|---|
| Q1 | Họ game | **Họ mới `Qilin`**, một bản | §3: luật không trùng Xóc Đĩa / Sicbo / Tài Xỉu; chỉ trùng hình dạng dây |
| Q2 | Bảng trả và ×1,5 | **Đúng ảnh**: 2/2/3/3/5/10/10 gồm vốn; bộ ba ⇒ ×1,5 trên số trả của **cả hai** cửa thắng. RTP: màu 95,05 %, Chẵn/Lẻ 101,39 % | Phương án khác: Chẵn/Lẻ không nhận ×1,5 ⇒ đúng 100 %; hoặc giữ ảnh và dùng auto thua làm biên nhà cái. Không có phương án nào cho biên dương ở Chẵn/Lẻ mà vẫn đúng ảnh |
| Q3 | Chẵn/lẻ của ô | **Theo số ô** (người chơi nhìn thấy số) | Bảng `isEven` của client không được dùng và lệch ô 24–32 (15/17) ⇒ Lẻ 107,7 % |
| Q4 | Đăng nhập | **B: vá client** (ảnh đăng nhập từ phiên sảnh + URL Dual kèm token), không làm `loginAccessToken` | §4.2 |
| Q5 | Nhịp ván | Cược **28 s** (đồng hồ client tối đa 28, `QilinGameUIManager.ts:671`); 907 lúc đóng; quyết toán + 908 sau **13,5 s** (hoạt cảnh dài nhất ≈ 1,5 + ~3 lắc + 2 + ~1,5 + ≤ 7 đi + ~2 slot); 904 kế sau **6 s** ⇒ **~48 s/ván**; ván nổ hũ +3 s | Không có bắt gói; client giữ 908 tới khi kỳ lân dừng (`QilinPayoutController.ts:116`, chốt 10 s) nên 908 sớm không vỡ hình. Chỉnh khi thử client thật |
| Q6 | Mức cược | Tối thiểu **1.000**; trần **100 tr mỗi (người, cửa, ván)**; chip theo `coins` (hợp đồng §5) | Như Rồng Hổ, Sun Rồng |
| Q7 | Chỉnh cầu chọn gì | **Ô đích** trên bàn cờ (16 ô tới được) + tuỳ chọn bộ ba | Tiền phụ thuộc màu, chẵn/lẻ, bộ ba — ô đích quyết hai thứ đầu và người chơi thấy kỳ lân dừng đúng ô admin chọn |
| Q8 | Hũ | **Mô hình A bản 2**: mầm 50 tr · góp 650 phần vạn · không trần; admin chọn cửa nổ (7 cửa) | Ảnh in đúng công thức chia của bản 2 |
| Q9 | Bàn ảo, chat, top ảo | **Có, sau lõi + admin + hũ**, khuôn Aviator (client không có ghế), mỗi thứ một công tắc | Không làm thì tổng cửa, số người, danh sách chỉ có chủ dự án |
| Q10 | Cờ `isD` ("trúng thưởng x2") của 908 | **Không gửi** (luôn 0) | Ảnh hướng dẫn không có luật ×2; banner chỉ hiện khi server bật cờ |
| Q11 | Chữ người chơi thấy khi bị từ chối | Bảng hợp đồng §12 | Lỗi chỉ hiện được qua khung `1 {mgs}` (banner 1,5 s) |
| Q12 (**lead**) | Gửi `100` trên Dual sau ack 1950 | **Cho phép riêng Qilin** (như ngoại lệ Xóc Đĩa) — **lead duyệt 2026-11-06**: chỉ trong lệnh 1950 của Qilin, chỉ cho socket vừa vào, cùng giá trị như 100 của LogIn | Client chỉ biết uid/tên/tiền của mình qua 100 (`QilinGameManager.ts:351`); thiếu ⇒ không nhận ra cược, tiền thắng, hũ của mình. Socket Qilin là socket riêng, không game Dual nào khác nghe |

### Đã có đáp án từ mã client, không cần hỏi
- Socket nói **JSON chữ** (`QilinBaseWebSocket.ts`: `JSON.parse`, khung nhị phân bị cảnh báo) — cổng trả theo bộ mã của LogIn (C11).
- Lịch sử cược, lịch sử hũ, top hũ, xếp hạng, chat đều qua **socket** (1954/1963/1964/1960/102/1969), không có REST.
- Kết quả xuống lúc 907 (`resultDice`, `dice` slot, `qM`, `qP`, `isB`); 908 sau đó (client giữ tới khi kỳ lân dừng).
- `gr` = mảng chuỗi `"màu,chẵnlẻ,hũ"` (`QilinUIResultController.ts:80`), gửi 52 ván (popup phân tích vẽ 52).
- **Không có ghế**; lịch sử cược `ew` đúng hai phần `"màu,chẵnlẻ"`, `wm` ròng có dấu; chat ≤ 50 ký tự, client tự chặn dưới 50.000.
- Client không bao giờ gửi 310, 1964, 1965; gửi 1951 chỉ khi app ẩn, 1950 lại khi hiện.

## 14. Plan — mỗi bước: test xanh → commit → `NHAT-KY.md`

Test chỉ lớp của làn, tuần tự (`-parallel none`), PG `C:\pg-test` cổng 55433 (chuỗi kết nối chỉ trong biến môi trường). Đột biến tổng
≤ 12, chỉ ở mã tiền và kết quả ẩn. Không chạy trọn bộ, không chạy CI VPS.

| # | Bước | Verify bằng hiện vật | Đột biến (phải đỏ) |
|---|---|---|---|
| 0 | Vá client (Q4) trên `qilin/client` (`H:\client-qilin`), `VA-CLIENT.md` (vá #28) | Diff đọc lại; phía server: bài socket thật nối `/ws/dual?token=…` bằng đúng khung LogIn của Qilin (JSON chữ); lead build + phát hành | |
| 1 | `Games.Qilin` + test | Bảng ô khớp hợp đồng §7 (đếm 3/3/6/10/10); RTP mỗi cửa = **phân số** §2.3 (vét 216 × 32); 1.000.000 ván: tần suất trong sai số; 100.000 ván thường không ba viên giống; `Walk` vét mọi (ô, gieo); `AutoLose.Worst` = argmax `HouseNet`; `ResultChoice` chỉ ra ô đã chọn | M1 đổi Vàng 10→11 · M2 ván thường ra ba viên giống · M3 ×1,5 áp cả ván không bộ ba |
| 2 | `Platform.Protocol/Qilin` + khung vàng | Mọi khung hợp đồng §5, JSON + MessagePack; tên ô chép từng ký tự (`[JsonPropertyName]`) | đổi `qP`→`qp`: bài vàng đỏ (ngoài ngân sách) |
| 3 | V290, V291 + EF + `LedgerPrimitives` 68/26 | PG thật: bảng, kind 68, ref 26, công tắc 508 ĐÓNG, lease; CHECK chặn kết quả khi mở; `LiveMigrationTests`, `LedgerCompactionTests` | M4 bỏ CHECK "ván mở không có kết quả" |
| 4 | `QilinRoundStore`, lịch sử, đối soát | PG thật: cược đua với đóng (không dòng nào sau `closes_at`); gửi lại cùng khoá ⇒ một lần; cùng khoá khác nội dung ⇒ lỗi to; lô tất cả hoặc không; quyết toán tổng 0, escrow về 0; chết giữa `COMMIT` rồi gửi lại; huỷ-hoàn; chuỗi ô xuyên ván huỷ; đối soát sạch và bắt đúng sổ hỏng cố ý | M5 đóng thiếu `WHERE status = 1` · M6 cược không kiểm đồng hồ DB · M7 trần không kiểm · M8 quyết toán từ gieo rút lại thay vì kết quả đã lưu · M9 ván mới không lấy ô dừng ván trước |
| 5 | Host: `QilinDualGame`, lệnh, người lái, người kể, watcher | Socket thật, cả hai mã hoá: LogIn → 1950 → 202 → 900 → 1953 → 904/907/908, tiền khớp sổ; mỗi lệnh lên và mỗi khung xuống đi thật; giết host từng pha; quét khung không lộ; log 0 dòng Error | M10 người kể gửi 907 / `cpos` ô dừng trước `COMMIT` đóng |
| 6 | Sảnh: `HistoryRounds`, `GameHistory`, `GameStatus`, `GameSwitch`, game-probe, `tools/test_service_tags.py` | `GameStatusCoverageTests`, `GameSwitchTests`, `GameHistoryTests`; Dockerfile có `Games.Qilin` | |
| — | **Soát đối kháng 1 vòng** đường tiền bước 3–5; hướng dẫn thử cho chủ dự án (chơi như người thật) | | |
| 7 | Chỉnh cầu + auto thua + trang admin (V292) | PG: hàm thuộc vai trò NOLOGIN, áp đúng phiên, huỷ lệnh phiên khác; auto thua chỉ khi có cược thật + đăng ký đóng; bấm thật trên admin host cục bộ | M11 auto thua đè chỉnh cầu |
| 8 | Hũ bản 2 (V293) | PG: nổ có cược ví (suất trả trước quyết toán; gửi lại cùng khoá; chết giữa đóng và quyết toán vẫn trả đúng một lần); socket 207/206/1963; `HistoryWords.RoundCode` + `JackpotGate` + dòng theory `GameHistoryTests` | M12 quyết toán ván nổ không trả suất ví |
| 9 | Bàn ảo + chat + top ảo (nếu Q9) | 0 dòng DB cho khách; cược ảo chỉ trước đóng; mô phỏng số khách | |
| — | **Bàn giao:** gộp `origin/main` vào `game/qilin`, build cả solution, chạy lại test của làn, push `origin game/qilin`, SendMessage "Prompt Game" | | |

## 15. Đụng tệp dùng chung (chỉ thêm dòng của làn)

`CLAUDE.md` (thuật ngữ), `backend/Dockerfile`, `Platform.slnx`, `Platform.GameHost.csproj`, `Program.cs`/Hosting,
`Platform.Infrastructure.csproj`, test csproj, `LedgerPrimitives` (68, 26), `LedgerCompactor`, `LedgerReconciler*`,
`ReconciliationReport` (cuối enum), `GameSwitches`, `HistoryRounds`, `GameHistory`, `DependencyRulesTests`, `GameRulesPurityTests`,
`LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `CardTableSchemaTests`, `LedgerCompactionTests`,
`CompactionWorld`, `RoundReconciliationTests`, `docs/README.md`, `docs/NHAT-KY.md`. Bước 7–8: `Platform.Admin/web/src` (`Games.tsx`,
`App.tsx`, `AutoLose.tsx`, `api.ts`), `AdminGameEndpoints`, `BackofficeServiceCollectionExtensions`, `JackpotPopCommand`,
`PublicJackpots`, `AdminDefinerTests`, `deploy/compose.yml`. Bước 9: `BotAudience`, `CrowdComposeTests`, `deploy/compose.yml`.
Không cần: `Realtime/**`, `Games/Dual/**`, `Caddyfile` (`/ws/*` đã về gamehost), `endpoints.json` (cách B), get-bid.
