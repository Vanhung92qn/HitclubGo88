# Thiết kế: Xì Dách 7994 đời B (Hitclub, Go88) — bản thứ hai của họ `XiDach`

Ngày: 2026-12-14 · Trạng thái: HIỆN HÀNH — plan đưa Xì Dách của client đời B (gid client 7994, bundle `ktek_rng_7994`) vào họ `XiDach`
làm bản thứ hai, cạnh Xì Hoàng Gia 422 của Sunwin: dây, tách họ và bản, đường tiền, admin, Sunwin không đổi byte, các bước gộp được
riêng, A/B và câu hỏi. Gốc: [`SO-LUAT-NHOM-A.md`](SO-LUAT-NHOM-A.md) §26, [`../THIET-KE-XI-HOANG-GIA.md`](../THIET-KE-XI-HOANG-GIA.md),
[`../lich-su/HOP-DONG-XI-HOANG-GIA.md`](../lich-su/HOP-DONG-XI-HOANG-GIA.md).

Mục lục: 1 Kết luận · 2 Dây: bằng chứng từ client · 3 Họ và bản · 4 Đường tiền · 5 Admin · 6 Sunwin không đổi byte · 7 Các bước X0–X6 ·
8 A/B và các chốt cho lead cổng · 9 Câu hỏi cho chủ · 10 Số · 11 Việc còn phải đo, rủi ro · 12 Khách ảo

Viết tắt.
- Client Go88 (repo client, nhánh `portal/go88-m1` @ `b29a73f31`), gốc `assets/`:
  - `B/` = `subgames/ktek_rng_7994/scripts/`;
  - `KNS` = `scripts/T205/ktNetworkGameState.js` · `GS` = `scripts/T456/gameState7994.js` · `CFG` = `scripts/T456/config7994.js` ·
    `GN` = `scripts/T240/game-network.js`;
  - `KI` = `B/T205/ktIndex.js` · `GAME` = `B/T457/g7994Game.js` · `PLY` = `B/T206/ktPlayer.js` · `PVM` = `B/T454/G7994PlayerViewManager.js` ·
    `PSET` = `B/T454/PopupSetting7994.js`.
- Hitclub (`portal/hitclub-m1` @ `d92db989d`): cùng đường dẫn. 112/113 tệp mà 7994 dùng trùng từng byte với Go88: 74 tệp của bundle cộng
  27 tệp ngoài bundle mà bundle `require`, cùng `T021/KtekEventHandler.ts` và vài tệp chung. Tệp khác duy nhất là
  `scripts/T256/loadConfigAsync.js`, và chỉ khác ở dòng chú thích [ĐO 14/12, sha256]. ⇒ Một phép đo dùng cho cả hai cổng. Lối vào sảnh khác
  id: Go88 `xidealer`, Hitclub `ktc_7994`; cả hai mở scene `R7994` ([`go88/README.md`](go88/README.md) §4 dòng 16,
  [`hitclub/README.md`](hitclub/README.md) dòng 45).
- Ta, gốc `backend/src/`: `XD/` = `Platform.GameHost/Games/XiDach/` · `XDS/` = `Platform.Infrastructure/Games/XiDach/` ·
  `Sql/` = `Platform.Infrastructure/Persistence/Sql/`.

## 1. Kết luận

- **Luật:** khớp Xì Hoàng Gia R1–R13, như SO-LUAT §26 đã chốt theo ảnh `Info_XiDealer_Normal.png`. Chỉ khác **mốc chống non**: client cho
  chọn 16–21 (`PSET:44`), bật lên chọn sẵn 18 (`PSET:125`); ta đang nhận 16–18. Không hỏi lại SO-LUAT.
- **Vận chuyển:** giống cc30. Cùng thư viện `GN`: socket.io 2 / engine.io 3, đường `/socket.io`, khung `socket-info` mang khoá XOR, gửi lên
  `q52`, nhận xuống `"2"` / `"1"`, có ack, khử trùng theo `id`/`eid` (`GN:1885-1893`, `:2063-2072`, `:1678-1770`, `:5559`).
  Khác nhỏ: query có thêm `stkn=` rỗng (`GN:1629`, `:1664`); đăng nhập REST là `auth/token/login?v=4` (`GN:1116-1159`).
- **Lớp game:** KHÁC 3966. 7994 dùng khung Ktek `kt*` (`KNS`), không dùng `BTBonusGameState`. Nhiều ô bàn cùng tên với 3966 (`pi` 16 ô,
  `pbds`, `tbds`, `pbrs`, `tbrs`, `ws`…), nhưng sự kiện, cách khớp lệnh, cách nhận diện nhà cái, version và thời điểm lộ lá khác (§2.3).
  **Chỉ có bàn chung**: trong bundle không có lệnh nào của bàn solo (grep `private|confirm-bet|next-game|handId` chỉ ra `isPrivate` của danh
  sách bàn và kênh `private-<userId>`).
- **Mã dịch vụ trên dây:** `"7994"` (`KNS:86-104`). Nó đi trong `data.serviceId`, `sid`, khoá phòng `data["7994"]`, kênh `presence-7994*`,
  tiền tố mã lỗi `7994XXXX` (`KI:264-272`), và REST `ktc_7994`.
- **Đề xuất kiến trúc** (A/B ở §8.1): cắm một `ICc30Game` mới (`"7994"`) vào cửa cc30 sẵn có, cùng một seam token theo phương ngữ (đời B
  dùng chữ ký socket). Họ `XiDach` tách thành bản `HoangGia` (422) và bản mới (đề xuất `AutoDrawTo21`, mã chuẩn 2422).
- **Không có:** hũ, MD5, cầu, bàn solo. Không câu nào phải hỏi chủ (§9).

## 2. Dây: bằng chứng từ client

Hợp đồng dây đầy đủ viết ở bước X4: một hợp đồng mới ở thư mục `cong/go88/`, khuôn [`go88/HOP-DONG-TAI-XIU.md`](go88/HOP-DONG-TAI-XIU.md). Mục này chỉ
ghi những gì quyết định hình dạng server.

### 2.1 Mở game, đăng nhập, địa chỉ

- **Token:** sảnh ghi localStorage `user_token` = `GamePlayManager.token` trước khi mở scene (`scripts/T070/BaseScene.ts:561-563`). Giá trị
  đó là `data[0].token` của đăng nhập sảnh (`scripts/T606/GamePlayManager.ts:547-548`). Ở cổng của ta, ô này là **chữ ký socket** `sg_…`
  (`Platform.Api/Dialects/SimmsJson/SimmsJsonWireModels.cs:41`).
- **Địa chỉ:** framework Ktek đọc `API_URL` và `SOCKET_URL` từ `/app-config.json` (`scripts/T256/loadConfigAsync.js:36-57`, `:91-97`).
  Bản hiện tại có `API_URL ""`, `SOCKET_URL []` (`build-templates/web-mobile/app-config.json:2-3`).
  - Socket: `<origin>/socket.io/?token=…&stkn=&sv=v5&env=portal&games=all&ssid=…&EIO=3&transport=websocket`.
  - REST là đường **tương đối** theo trang: `auth/token/login?v=4`, `history/getUserHistory`, `action/7994/getTopWinnersInfo`.
- **Phản hồi đăng nhập:** `data.userId` bắt buộc. Có `v` thì `userId` bị giải XOR (`GN:1059-1070`) ⇒ server KHÔNG gửi `v`. Lệnh và header
  `Authorization` dùng `data.token` của phản hồi này (`GN:1071`).

### 2.2 Sảnh trong game

| Việc | Lệnh lên | Trả | Nguồn |
|---|---|---|---|
| Vào game | `client-join-game-request {serviceId, token, delay:0}` | `client-join-game-result`. Bắt buộc có `extendData.mdu {av, dn, eui, mn}` và `data["7994"]` | `KNS:552-574`, `:1287-1328`; `KI:204-211` |
| Vào bàn | `client-join-table-with-id-request {channelId:"", tableId}` | `client-join-table-result`: bàn ở `data[data.groupId]`, người ở `data[userId]` | `KNS:700-731` |
| Chơi nhanh | `client-quick-join-table-request {channelId:""}`, **không** mang mức cược | như trên | `KNS:733-763` |
| Rời bàn | `client-leave-table-request {channelId: tableId, tableId}` | `client-leave-table-result` | `KNS:835-868` |
| Danh sách bàn | server đẩy `state-updated` trên `/p-7994`, có `data["7994"].data` với `stateType:"room"` | ảnh chụp đầy đủ | `KNS:1441-1452`; `B/T208/ktRoomList.js:42-128` |

- `tl` có **7 ô**: `tableId:betAmount:minAmount:currentSeat:capacity:isPrivate:isChangeHost` (`KI:673-689`). 3966 có 5 ô và ô 3 mang
  nghĩa khác. `isPrivate` phải là 0: hộp mật khẩu không có trong bundle (`B/T454/G7994RoomDetail.js:28-58`).
- Tiền để nguyên đơn vị xu (×1) ở mọi chỗ. 3966 nhân `qp`/`rh` ×100, `pt` ×1.000.
- Rời game không gửi khung nào (`KI:289-307`).

### 2.3 Trong bàn: những chỗ khác 3966 làm đổi server

| # | 7994 | 3966 | Nguồn 7994 |
|---|---|---|---|
| W1 | Mọi lệnh chờ sự kiện **`state-update`** (không có "d"), khớp `data.commandId`, trong 5 s; quá hạn ⇒ PANIC ⇒ `glt` | `state-updated` riêng, khớp `cId` | `GS:608-612`; `KNS:391-420` |
| W2 | Mỗi lúc một lệnh; lệnh mới huỷ lần gửi lại của lệnh cũ. Cược gửi lại **99** lần, cho trùng; rút/dằn 3 lần | 3 lệnh; cược 3, rút/dằn 100 | `KNS:102`; `GS:602-606`; `GN:298-347` |
| W3 | `client-betting-request {channelId, tableId, betAmount: TỔNG, delay}`, **không có `gn`** | có `gn` | `GS:585-617` |
| W4 | Rút: `{channelId, tableId}`; dằn: cùng dạng; nút dằn cần `sc` trong `ac` | rút `{gn, handId}`, dằn theo `sdc` | `GS:150-209`, `:244-260` |
| W5 | Chống non: `{userId, enable, maxScore}`, `maxScore` 16–21; tắt ⇒ `{enable:false}` không có `maxScore`; trả `state-update` | luôn gửi 16; trả `ust` | `GS:551-583`; `PSET:44`, `:125`, `:137-158` |
| W6 | `ac` **chỉ** dạng `{cmds: "bt,sbt,dc,sc,ltb"}` (chuỗi, client gọi `.split`). Khung người chơi phải luôn có `ac` hoặc `le` | mảng / chuỗi / `{cmds:[]}` | `KNS:1668-1692`; `GAME:179-180` |
| W7 | Ô `version` (không phải `v`), hai chuỗi riêng cho bàn và người chơi, tăng ngặt | một `v` mỗi socket | `B/T206/ktPublicModel.js:14-21`, `:180-221` |
| W8 | Nhà cái là một mục trong `ps` có `isHost = 1` và **`isReady = 1`**, id ổn định | `externalId = -1` | `B/T206/ktTable.js:177-267`; `GAME:360-361` |
| W9 | Mã lá của mình phải đủ ngay ở khung `cs=6` đầu tiên, thiếu thì client báo "lỗi mạng" | đủ ở `cs=7` đầu tiên | `GAME:208-220` |
| W10 | `winLose` rỗng bị đọc là HOÀ ⇒ chuỗi người chơi phải **cắt còn 14 ô** tới lúc có kết quả | `"0"` là hoà | `PVM:375-404` |
| W11 | Sang ván mới bằng `psId` đổi hoặc pha 11; `gn` chỉ để hiển thị | `gn` mới | `GAME:90-114`, `:322-334` |
| W12 | Lỗi là `error-pushed` (mảng); client đọc phần tử cuối, bỏ tiền tố `7994`. **Không có mã nào trả phỉnh**: phỉnh chưa xác nhận bay về khi vào `cs=5`. `0026` = "chừa đủ chung gấp đôi" | `ep`, `0031` trả phỉnh; `0026` = thiếu số dư | `KI:264-283`; `CFG:261-288`; `B/T458/g7994WaitingState.js:175-191` |
| W13 | `tbi` 5 ô `tableNum:capacity:betAmount:minAmount:maxBetAmount`; `mxa` theo id cửa thật (1, 2, 15–18), thiếu cửa thì lùi về trần cửa 1 | 6 ô; thiếu `mxa` ⇒ ném | `KNS:1619-1631` (`tbi`); `GS:336-356` (`mxa`, `gr`); `B/T457/g7994Table.js:110-126` |
| W14 | Sức chứa `tbi[1]` ∈ {5, 7}; mình ghế 1, nhà cái ghế = capacity; đánh biên chỉ cho ghế 2–5 | 5 ghế + nhà cái | `CFG:192`; `B/T206/ktTable.js:95`, `:209`; `B/T457/g7994CurrentPlayer.js:168-174` |
| W15 | Thời lượng tối thiểu khác: chia `0,3·(2N−1)+0,6` s rồi lật bài mình 1 s; xét hết 1,6 s; kết thúc ≈ 4,81 s; không có nặn bài 12,2 s | chia `0,2·(2N−1)+0,7`; nặn 12,2 s | `B/T458/g7994DealState.js:51`; `B/T458/g7994FinishState.js:77-503` |

Giống 3966: mã pha 0, 4–11 (`GS:213-227`); thứ tự 16 ô của `pi`/`ps` (`GS:280-334`); ngữ pháp `pbds`, `tbds`, `pbrs`, `tbrs`, `sc`, `ob`,
`or`, `otb`, `otr`, `ws`, `pp`; mã lá `AC…KB` với `M` = 10 (`scripts/T208/ktBaseCard.js:7-10`); tiền là xu nguyên; `betAmount` là TỔNG
trên cửa; đánh biên là `{type 2, betAmount, externalId}`; hạn chờ pha `nt − svt + 1000` ms (`KNS:1219-1235`); mã `0039`
"Hệ thống đang tự động rút bài".

### 2.4 Lá úp và kết quả: client đọc gì (chốt "không lộ")

- **Mã lá người khác và nhà cái:** client ghi lặng lẽ vào mọi lá chưa có mã (`PLY:209-216`) ⇒ gửi là lộ, dù chưa vẽ. Chỉ gửi khi tay đó lật.
- **`score` và `cardStrength` của người khác** được vẽ mà không kiểm `isShowCards` (`PVM:321-364`). `winLose` và huy hiệu dằn cũng hiện
  ngay ⇒ để trống tới lúc lật.
- **Kết quả cửa phụ** (`w` trong `pbrs`/`tbrs`) hiện ngay kể cả ở pha chia ⇒ Cái Đôi chỉ gửi sau bước lật nhà cái; Con Đôi của người X
  chỉ gửi khi tay X lật. Đây là quy tắc §8 của thiết kế 422, áp lại.
- **Số dư người khác** (`ps[4]`) không đổi giữa ván: quyết toán một lần, như 422.

### 2.5 REST

| Lời gọi | Tham số | Client đọc | Nguồn |
|---|---|---|---|
| POST `auth/token/login?v=4` (form `token`, `device`) | — | `data.userId`, `token`… (§2.1) | `GN:1116-1159` |
| GET `history/getUserHistory` | `gameId=ktc_7994`, `size=1`, `curPage`; header `Authorization` = token thô | `data.{totalPage, curPage, resultList[]}`: `timeMilli`, `result[0].gn`, `betInfos`, `crossBetInfos`, `player`, `dealer`, `crossPlayers` | `B/T454/G7994DialogHistory.js:190-397` |
| GET `action/7994/getTopWinnersInfo` | `size=10` | `data.winners[{rank, displayName, winAmount}]` | `B/T454/G7994DialogTopWiner.js:48-133` |
| POST `history/update-settings` | — | chỉ khi localStorage có khoá cài đặt riêng ⇒ không phục vụ, ghi vào hợp đồng | `B/T455/ktHistorySetting.js:112-135` |

### 2.6 Việc phía client phát sinh (gom gửi làn Client đời B; không hỏi chủ từng vá, `hitgo-CHUNG` §9)

1. `app-config.json` của **cả hai** client: `API_URL` thành `"/cc30/"` để REST Ktek tới cửa cc30 sẵn có (`Cc30Rest.Prefix`,
   `Platform.GameHost/Games/Cc30/Cc30Rest.cs:54`). Nên đổi luôn `SOCKET_URL` từ `[]` thành `""`: `[]` hiện chỉ chạy được nhờ chuỗi tình cờ
   `GN:1281-1287` → `:1662`. Người chơi không thấy khác. Phương án không vá: §8.1 B2.
2. `user-logged-out` phát `LOGIN_ANOTHER_DEVICE` mà không ai nghe (`B/T453/Index7994.js:42-69`) ⇒ server không dựa vào nó. Đăng nhập nơi khác
   thì đóng socket bằng `force-disconnect` (`GN:1850-1857`). Không cần vá.

## 3. Họ và bản

### 3.1 Tên bản và mã chuẩn (đề xuất; lead cổng xin lead chung chốt)

- Bản Sunwin giữ tên **`HoangGia`** (gid 422, đã ở `docs/THUAT-NGU.md` dòng 343).
- Bản mới: **`AutoDrawTo21`**. Tên nói đúng chỗ khác duy nhất về luật: chống non tới 21, so với 18 của `HoangGia`. Không mang tên cổng
  hay nhà cung cấp. Phương án khác: `WideAutoDraw`.
- **Mã chuẩn 2422** = 2000 + 422, theo [`README.md`](README.md) §5. Đã kiểm: không có trong `game.game_switch` (grep `Sql/*.sql`: 0
  dòng) và không có trong bảng §5. Gid client 7994 ↔ 2422: ánh xạ ở dây của bản (`ICc30Game.ServiceId = "7994"`, `GameId = 2422`).

### 3.2 Chỗ đang ghi cứng 422 phải thành tham số

Đã quét bằng `grep -rnw 422`, `3966`, `ktrng`, `XiDachHosting.GameId`, `XiDachResultAdmin.GameId` trên `backend/src` và
`Platform.Admin/web/src`. Có 14 dòng mã và dữ liệu của Xì Dách; số còn lại là chú thích. Không view, hàm, chỉ mục hay `CHECK` SQL nào có
`game_id = 422`.

| Chỗ | Hôm nay | Sau tách |
|---|---|---|
| `XD/XiDachHosting.cs:23`, `:30-35` | `const short GameId = 422`; store đăng ký singleton, không khoá theo gid | Tầng họ `AddXiDachVersion(variant…)`, đăng ký **khoá theo gid** (`AddKeyedSingleton`, khuôn `Games/BauCua/BauCuaHosting.cs:33-64`). Mỗi bản tự gọi nó |
| `Games.XiDach/DealerPlan.cs:132-134`, `:141-144` | `AutoDraw.MostTarget = 18`; ngoài 16..18 thì ném lỗi | Mốc tối đa là tham số của bản (`XiDachVariant.AutoDrawMost`: 18 / 21). `XiDachVariants.Of(gid)` là chỗ duy nhất gid chọn luật (khuôn `Games.MauBinh/MauBinhVariants.cs:12-53`) |
| `Games.XiDach/XiDachClock.cs:12-120` | Lớp tĩnh; mọi thời lượng lấy từ hoạt cảnh của client 3966 | Thời lượng thành tham số của bản (`XiDachTimings`). `HoangGia` giữ đúng từng giá trị; `AutoDrawTo21` theo W15 |
| `XDS/XiDachRoundStore.cs:327-331` | Store từ chối ngoài 16..`MostTarget` | Theo mốc của bản |
| `Sql/V260_xihoanggia.sql:122-129` | `xidach_setting(player_id PK, …)`, không có `game_id`, `CHECK 16..18` | V720: thêm `game_id`, khoá chính `(player_id, game_id)`, `CHECK 16..21`; mốc của từng bản kiểm ở C# (§8.6) |
| `Sql/V260_xihoanggia.sql:98` · `XDS/XiDachRoundStore.cs:675`, `:682` | Một ghế sống mỗi người **trong cả họ**; đọc và chạm ghế theo `player_id`, không lọc gid | Giữ ràng buộc cả họ; mọi chỗ đọc ghế lọc theo gid qua bàn (§8.7) |
| `XD/XiDachSession.cs:25`, `XD/XiDachNarrator.cs:382` | `XiDachHosting.GameId` | Chuyển vào `XD/HoangGia/`, lấy gid của bản |
| `XD/XiDachGuests.cs:27-58`, `XD/XiDachVirtualTop.cs:74-181`, `XD/XiDachBotChatter.cs:70`, `XD/XiDachBotOptions.cs:14-17` | gid và mục cấu hình `XiDach:Bots:*` của một bản | Theo bản (khuôn `botsSection` của BauCua). Bản mới: bot TẮT (§11) |
| `XD/XiDachDriver.cs:409` | chữ "game 422" trong log | gid của bản |
| `Platform.Infrastructure/Backoffice/XiDachResultAdmin.cs:39` (dùng ở :50…:207) · `Platform.Admin/AdminXiDachEndpoints.cs:54`, `:68`, `:85`, `:156` | `const 422`; mọi id khác trả 404 | Nhận gid thuộc `XiDachVariants.All`. Các hàm SQL đã nhận `p_game_id`: `Sql/V262_xihoanggia_steering.sql:201-211`, `V266_xihoanggia_admin_v2.sql:152-444` |
| `Platform.Admin/web/src/api.ts:3960-3993`, `AutoLose.tsx:25-30`, `Bots.tsx`, `gameNames.ts:53-80`, `Games.tsx:54` | `/games/422/xidach-*` | Theo gid; thêm 2422 vào `AutoLose.tsx` |
| `Platform.Infrastructure/Lobby/HistoryRounds.cs:1029` · `:813` | tên game theo 422; tiền tố `"XH"` cho mọi ván của họ | Thêm 2422 ("Xì Dách"); tiền tố giữ cho cả họ |
| `Platform.Protocol/XiDach/XiDachFrames.cs:16-49`, `XD/XiDachRest.cs:20`, `:78` | `"3966"`, `ktrng_3966` | Dây của `HoangGia`: chỉ chuyển thư mục, không đổi byte |

Đã nhận gid sẵn, không phải sửa logic: kho ván (`XDS/XiDachRoundStore.cs:26-27`, `:51`; mọi đọc bàn / ván / lease lọc `game_id`), đối soát
(`Platform.Infrastructure/Reconciliation/LedgerReconciler.XiDach.cs:19-154` đi theo bảng), nén P7b (`compact_rounds` theo tham chiếu 23,
giữ ván mới nhất theo từng `game_id`, `Sql/V261_xihoanggia_compaction.sql:404`), công tắc (`Platform.Infrastructure/Games/GameSwitches.cs:358`).

### 3.3 Cây thư mục sau tách

- `Games.XiDach/`: luật thuần của họ, cộng `XiDachVariants.cs` (gid ↔ mốc chống non, thời lượng; cờ bàn solo `HasSolo` bỏ ở 2D-solo). Không thư mục con:
  hai bản cùng luật, chỉ khác tham số.
- `XD/`: tầng họ (người lái, khách ảo, đăng ký theo bản).
  - `XD/HoangGia/`: `XiDachHoangGiaSession`, `…Narrator`, `…PublicView`, `…SoloView`, `…SoloEvents`, `…Timeline`, `…Rest`, `…Hosting`.
  - `XD/AutoDrawTo21/`: `XiDachAutoDrawTo21Session`, `…Narrator`, `…View`, `…Rest`, `…Hosting` (dây Ktek).
- `Platform.Protocol/XiDach/HoangGia/` (khung cc30 3966) · `Platform.Protocol/XiDach/AutoDrawTo21/` (khung Ktek 7994).
- `XDS/` giữ nguyên chỗ: tầng họ, đã nhận gid.
- Seam đông cứng: `FrozenSeamsTests.cs:16-31` không ghim cc30 ⇒ không đụng. `PortalNeutralityTests` cấm tên cổng ⇒ tên bản không vướng.
  Phải sửa đường dẫn ở `GameRulesPurityTests.cs:45` và `Cc30StakeDeclarationTests.cs:8-70`.

## 4. Đường tiền (`CLAUDE.md` §3)

Bản mới dùng **đúng** đường tiền của họ: thao tác M1–M8 của [`../THIET-KE-XI-HOANG-GIA.md`](../THIET-KE-XI-HOANG-GIA.md) §6, ký quỹ
`AccountKind.XiDachRoundEscrow = 66` (`Platform.Core/Ledger/LedgerPrimitives.cs:69`), tham chiếu `XiDachRound = 23` (`:234`, "every version
of the family"), quyết toán **một** giao dịch đầu pha 10 có chân ròng, huỷ-hoàn chỉ trước khi chia, khoá `xidach:settle:{ván}` /
`xidach:void:{ván}`. Không có quỹ nhà cái riêng: nhà cái là `HouseCapital` như 422. Lý do: không hũ, không MD5, phế 0 %. Chỉ khác ở dây:

| # | Điểm | Bản mới làm gì | Chốt có đột biến (PG thật) |
|---|---|---|---|
| T1 | Lệnh cược không có `gn` (W3), client gửi lại cùng `commandId` tới 99 lần, kể cả sau khi nối lại | Khoá `xd:bet:{ván}:{người}:{commandId}` như 422, **cộng** chặn: `commandId` đã ghi ở ván khác của cùng người ⇒ từ chối, không ghi gì (§8.8). Không có chặn này thì một lần gửi lại tới muộn, rơi vào pha cược của ván sau, sẽ đặt lại cả TỔNG cũ | Bài "gửi lại sang ván sau ⇒ số dư không đổi, 0 dòng `xidach_bet` mới". Đột biến bỏ chặn ⇒ đỏ |
| T2 | Trả lời lệnh là `state-update` có `commandId` (W1) | Chỉ gửi **sau COMMIT** (quy tắc 19). Từ chối = `error-pushed` có `commandId`, chưa ghi gì | Đột biến trả lời trước COMMIT (lỗi giả sau ghi) ⇒ đỏ |
| T3 | Dự trữ "chung gấp đôi" | Phép kiểm client `2·chính + Σphụ ≤ ví + đã xác nhận` (`B/T455/g7994CommandManager.js:290-311`) tương đương phép của store "số dư sau khi trừ Δ ≥ Σ tụ chính": đặt Δ = chính + phụ − đã xác nhận thì hai bất đẳng thức là một. Lời từ chối là `79940026` | Bài biên: đúng bằng ngưỡng thì nhận, kém 1 xu thì từ chối. Đột biến `>` thành `>=` ⇒ đỏ |
| T4 | Phỉnh chưa xác nhận bay về ở `cs=5` (W12) | Đóng nhận cược ở `closes_at` theo giờ DB, như 422 | Có sẵn (đua M1–M4) |
| T5 | Mốc chống non 16–21 | Store kiểm theo mốc của bản; luật kiểm lần nữa; DB `CHECK 16..21` | `DealerPlanTests` cho bản 2422: 21 rút được, 22 ném. `XiDachRoundStoreTests`: 2422 nhận 21; 422 vẫn từ chối 19. Đột biến đổi mốc 2422 thành 18 ⇒ đỏ |
| T6 | Lỗi sẵn có ở 422: `XD/XiDachSession.cs:426-442` bỏ qua lời từ chối của store, vẫn đáp `adc` theo điểm client xin | Sửa ở tầng họ: đáp điểm **đã lưu**. Client Sunwin luôn gửi 16 (`docs/lich-su/HOP-DONG-XI-HOANG-GIA.md` §4) ⇒ Sunwin không đổi hành vi thấy được | Bài cổng: gửi 19 ở 422 ⇒ `adc` giữ điểm cũ. Đột biến bỏ sửa ⇒ đỏ |

Mỗi game mới phải có đủ (`hitgo-CHUNG` §7.1), trên PG thật: đặt cược, quyết toán, hoàn, khoá chống trùng, giao lại, chết giữa chừng, đua
song song, đối soát bản 2422 sạch, P7b nén ván 2422. Lớp chung đã có các bài này cho 422 (`tests/Platform.Ledger.Tests/XiDach/*`); bản mới
chạy lại chúng với tham số gid (theory hai bản), không chép bài.

## 5. Admin (`docs/TINH-NANG-CHO-PHEP.md`)

- **Set kết quả:** cần gạt của 422 chỉ đổi **các lá nhà cái rút**, áp lúc lập kế hoạch nhà cái (M6, đầu pha 8), không đổi chiến lược
  ([`../THIET-KE-XI-HOANG-GIA.md`](../THIET-KE-XI-HOANG-GIA.md) §18.2). Lúc đó mọi tay đã xong và chưa lá rút nào của nhà cái lộ. Bản mới
  dùng nguyên, với gid 2422. Không MD5 ⇒ không có ràng buộc "trước khi công bố md5".
- **Auto thua:** thêm 2422 vào `AutoLose.tsx` (mục Auto thua; không đặt ô auto thua ở trang chỉnh cầu, `hitgo-CHUNG` §7.6).
- **Trang chỉnh cầu:** trang Xì Hoàng Gia bản 2 (`XiDach.tsx`) nhận gid làm tham số; hai mục trong menu.

## 6. Sunwin 422 không đổi byte

- **Bước X0, bài vàng, trước mọi lần tách** (khuôn Mậu Binh M1, commit `08f9cf70`):
  - **Luật:** N ván có seed qua `Games.XiDach`: chia, chống non 16–18, kế hoạch nhà cái, xét, quyết toán, đôi, đánh biên. Băm theo khối vào
    `TestData/xidach-rules-golden.txt`, dòng cuối ghim số đã thấy. Cộng các giá trị của `XiDachClock` cho 422.
  - **Dây:** bản ghi từng byte của mọi khung mà từng socket nhận, trong các kịch bản cổng của 422: solo, bàn chung hai người đánh biên, nhà
    cái Xì Bàng lúc chia, chống non, từ chối cược. Đồng hồ giả, bộ bài kịch bản `DealtFirst`, DB clone mới. Chỉ chuẩn hoá `id`/`eid`
    (uuid ngẫu nhiên), và ghi rõ điều đó.
  - **Đột biến** (mỗi cái riêng, phải đỏ rồi khôi phục bằng `git checkout --` và build `--no-incremental`): đổi tên ô `pbrs`; đổi mã lá
    `M`; `XiDachClock.Draw` 25 → 24 s; `AutoDraw.MostTarget` 18 → 19; tỉ lệ đôi 15 → 16.
  - cc30 chỉ có một mã hoá, JSON trong gói nhị phân XOR, không có MessagePack: grep `msgpack|MessagePack` ở `Games/Cc30` và
    `Platform.Protocol/Cc30` ra 0 dòng. ⇒ "cả hai mã hoá" của `hitgo-CHUNG` §7.4 ở đây là một.
- **X1 (tách) có chạm đường quyết toán Sunwin không:** có, ở **dây nối**, không ở logic.
  - Chạm: đăng ký store và người lái 422 (khoá theo gid); mốc chống non và thời lượng lấy từ `XiDachVariants`; bảng `xidach_setting`
    (V720).
  - Không đổi: SQL quyết toán, khoá chống trùng, thứ tự khoá, kế hoạch nhà cái.
  - ⇒ Đề xuất **gộp và deploy X1 riêng** (Sunwin), trước X2. Kiểm sau deploy:
    - một ván 422 quyết toán;
    - đối soát sạch;
    - `adc` của người cũ giữ nguyên (backfill V720);
    - `count(*)` của `xidach_setting` trước và sau bằng nhau.

## 7. Các bước X0–X6 (mỗi bước gộp được riêng)

| Bước | Việc | Verify bằng hiện vật + đột biến | Tệp, module chạm | Seam / Sunwin |
|---|---|---|---|---|
| **X0** | Bài vàng 422 (§6). Chỉ thêm test và docs | Bài vàng xanh trên `origin/main`; 5 đột biến đỏ | `tests/Games.XiDach.Tests`, `tests/Platform.GameHost.Tests/XiDach` | không đổi mã |
| **X1** | Tách họ / bản (khuôn gần nhất: Bắn Cá B1, `00d96fc1`, gid thành giá trị qua store, đối soát, host): đổi tên, chuyển `XD/HoangGia/`; `XiDachVariants`, `XiDachTimings`, đăng ký khoá theo gid; admin nhận gid; sửa T6; **V720** | Bài vàng X0 xanh **không sửa một byte**. Bộ XiDach PG (Ledger, GameHost, Identity, Compaction) xanh. V720 thử bằng `PostgresFixture.MigrateThroughAsync` với dòng `xidach_setting` đã seed (bẫy V554), đếm dòng trước/sau. Đột biến: backfill sai gid ⇒ đỏ | `Games.XiDach`, `XD`, `XDS` (sửa nhỏ), `Platform.Protocol/XiDach`, Admin, web admin, `Sql/V720_*`, migration EF | Sunwin: chạm dây nối của quyết toán (§6) ⇒ deploy riêng |
| **X2** | Bản `AutoDrawTo21` ở tầng luật và tiền: mục `XiDachVariants`; **V721** (công tắc 2422 ĐÓNG, lease, bàn chung theo §8.5, chặn T1) | PG: theory hai bản cho M1–M8; T1, T3, T5 có đột biến; đối soát và P7b ván 2422; `GameSwitchTests` 67 → 68 ở **hai** chỗ (`:73`, `:273`) | `Games.XiDach`, `XDS`, `Sql/V721_*`, `tests/Platform.Ledger.Tests/TaiXiu/GameSwitchTests.cs` | Sunwin: chỉ chạy lại bộ 422 |
| **X3** | Cửa cc30 cho đời B: seam token theo phương ngữ (`Cc30Hosting.cs:129`, `Cc30Rest.cs:150`, `:184`, gia hạn ở `Cc30Tokens.cs`); cửa cổng mở `/socket.io/*` và `/cc30/*` | Bài: chữ ký `sg_` qua được cửa đời B; access token Sunwin vẫn qua cửa đời A; chữ ký `sg_` bị từ chối ở cửa đời A. Đột biến: chọn cửa sai phương ngữ ⇒ đỏ. `DeployConsistencyTests.PortalDoor` ghim đường mới | `Games/Cc30` (3 chỗ), `Realtime/Dialects/SocketDialects.cs`, `deploy/portal/Caddyfile`, `DeployConsistencyTests.PortalDoor.cs` | Sunwin: chạy lại bài cổng của mọi game cc30 (Sicbo, Kim Tài, Roulette, Keno, Xèng, Xì Hoàng Gia, slot cc30) |
| **X4** | Dây Ktek của 2422: viết hợp đồng dây (tệp mới ở `cong/go88/`) TRƯỚC, rồi mới viết `ICc30Game "7994"`: sảnh, vào/rời bàn, khung bàn và người chơi, `state-update`, `error-pushed`, REST lịch sử và top | Mỗi lệnh và mỗi khung client dùng có một bài đi thật qua socket. Bài "không lộ": đổi lá úp ⇒ mọi khung trước mốc lật giống từng byte; gửi mã / `score` / `winLose` / Cái Đôi sớm ⇒ đỏ; cắt 14 ô (W10) có đột biến | `XD/AutoDrawTo21/`, `Platform.Protocol/XiDach/AutoDrawTo21/`, hợp đồng dây mới ở `docs/cong/go88/` | không chạm 422 |
| **X5** | Vá client §2.6 (làn Client, cả hai repo); e2e | Cả hai cổng qua dây trước (khuôn `genb-wire.mjs`); qua giao diện khi có build mang vá §2.6 và sảnh có ô game: bản Hitclub `a4589828` còn lỗi C2, sảnh không có ô game; bản Go88 trong gói laptop đóng dở, 0/12306 tệp khớp bảng băm của nó; lead cổng xác nhận 14/12 và sẽ gửi lại. Đối soát sổ cái sạch sau e2e | `e2e/` (khuôn `genb-local.mjs`, `genb-wire.mjs`) | — |
| **X6** | Admin trên cổng: chỉnh cầu, auto thua, lịch sử chơi; `docs/README.md` danh mục game; `docs/cong/README.md` §5 dòng 2422; `THUAT-NGU` | Gọi endpoint thật: set kết quả 2422 ⇒ ván sau đúng lá; auto thua 2422 | `Platform.Admin`, web admin | — |

Chung cho mọi bước: plan con chi tiết gửi lead nếu khác bảng này; `python -B tools/doc_refs.py` OK; `git ls-files --eol` các tệp đổi; đếm
số bài bằng `--list-tests`; mục `docs/NHAT-KY.md`.

## 8. A/B và các chốt cho lead cổng

### 8.1 Chỗ cắm dây Ktek — đề xuất **A**

- **A. Cắm vào cửa cc30 sẵn có** (`ICc30Game` thêm `"7994"`; `Cc30Session` đã định tuyến theo `serviceId`, `Cc30Session.cs:72`, `:339-346`).
  - Dùng lại: vận chuyển, XOR, ack, ví, chat, `update-token`, cổng cấm, chặn trùng `ServiceId` lúc khởi động (`Cc30Hosting.cs:78-88`).
  - Phải thêm seam token (X3) và mở `/socket.io/*`, `/cc30/*` ở cửa cổng.
  - Rủi ro: chạm cửa dùng chung của mọi game cc30 Sunwin ⇒ X3 là bước riêng, chạy lại bài cổng của mọi game cc30.
- **B. Cửa Ktek riêng** (đường socket mới): chép lớp vận chuyển cc30 ⇒ hai bản mã cùng việc. Không đề xuất.
- REST, nếu chọn A, có hai cách:
  - **B1 (đề xuất)** vá `API_URL "/cc30/"` (§2.6.1);
  - **B2** cửa cổng chuyển `/auth/token/login`, `/history/getUserHistory`, `/action/7994/*` ở gốc sang `/cc30/…`. Không cần build client mới,
    nhưng chiếm đường gốc của origin cổng, và game Ktek nào sau này cũng kéo thêm đường.

### 8.2 Seam token theo phương ngữ

Đời A giữ `AuthenticateAccessTokenAsync` và gia hạn token khi ngồi bàn. Đời B dùng `AuthenticateSocketAsync`: chữ ký sống cùng lần đăng
nhập, không gia hạn (`PostgresIdentityService.cs:668-711`). Chọn một lần lúc khởi động ở lớp phương ngữ (`SocketDialects.cs:33-39`); nghiệp
vụ không rẽ nhánh theo cổng (`PortalNeutralityTests`).

### 8.3 Tên bản: `AutoDrawTo21` (hay `WideAutoDraw`) · 8.4 Mã chuẩn: 2422

### 8.5 Bàn chung (ảnh không ghi ⇒ lead chốt)

- **Sức chứa** (W14):
  - **5** = 4 nhà con + nhà cái: mọi người khác đều đánh biên được. Đề xuất cách này.
  - 7 = 6 nhà con: ghế 6 không đánh biên được (`mapGateIdBySeat` chỉ 2–5).
- **Mức bàn:** như 422 (3 hạng × 2 bàn: mức cược 1.000 / 100.000 / 1.000.000; tụ chính tối đa 200.000 / 20.000.000 / 200.000.000; tụ phụ,
  đánh biên tối đa = 1/10), [`../THIET-KE-XI-HOANG-GIA.md`](../THIET-KE-XI-HOANG-GIA.md) §4.3. Ô `minAmount` của `tl`/`tbi` (tiền vào bàn)
  = 2 × mức cược.

### 8.6 `xidach_setting` theo (người, game) — đề xuất

Nếu dùng chung cả họ, một mốc 20 đặt ở 2422 sẽ tới bàn 422 trên cùng database, và luật 422 ném lỗi ngoài 16..18 ⇒ ván đứng. Cách khác chỉ
nới `CHECK` mà không thêm `game_id` thì phải kẹp ở chỗ đọc, tức là im lặng sửa dữ liệu. Không đề xuất.

### 8.7 Ghế: giữ "một ghế sống mỗi người trong cả họ"

Đọc ghế thì lọc theo gid qua `xidach_table`. Cách khác: thêm `game_id` vào `xidach_seat` cho mỗi bản một ghế. Mỗi cổng chỉ phát một bản,
nên ràng buộc cả họ không chặn ai. Đề xuất giữ, vì ít đổi lược đồ hơn.

### 8.8 Chặn gửi lại sang ván khác (T1)

Kiểm dưới khoá dòng bàn bằng chỉ mục `xidach_bet (player_id, command_id)`. Áp cho **mọi** bản của họ: với 422 vô hại (`commandId` là uuid
mỗi lệnh: client Sunwin sinh nó bằng `(0, a.uuid)()` rồi gán vào trường `commandId` của lệnh, `game-network.ts:301-302` — kho lưu
`Client/assets/_restored_scripts/_chunks_common/`; gửi lại giữ nguyên nó, :338-352; đã đọc lại 16/12). Cách khác: chỉ áp cho bản mới.
Giới hạn (soát của lead 16/12): chặn chỉ nhớ `commandId` ĐÃ có dòng cược. Lần gửi đầu bị từ chối mà không ghi gì (sai pha, không có gì
mới) rồi client gửi lại muộn sang pha cược của ván sau ⇒ thành một cược mới ở ván đó (trừ một lần, nhưng người chơi thấy "cược ma"). Ghi
nợ ở hợp đồng §11, cùng mục rút/dằn không mang `gn`.

### 8.9 Thời lượng pha của 2422 (đề xuất, chốt bằng client thật ở X5)

| Pha | Thời lượng |
|---|---|
| 0 | 2 s |
| 4 | 15 s (ảnh) |
| 5 | 1 s |
| 6 | `0,3·(2N−1) + 1,6` s + 0,5 s |
| 7 | 20 s: không có nặn 12,2 s; mọi tay xong ⇒ kết thúc sớm, không sớm hơn 3,5 s sau việc cuối |
| 8 | theo kế hoạch nhà cái: lá nhà cái 1,01 s; lật tay khi xét 0,5 + 1,25 s |
| 9 | 2 s |
| 10 | 5 s (+1,5 s khi có thua x2) |
| 11 | 1 s |

## 9. Câu hỏi cho chủ

Không có:
- luật đã chốt theo ảnh (SO-LUAT §26; `hitgo-CHUNG` §9);
- phần ảnh không ghi (mức bàn, sức chứa, thời lượng) là của lead cổng (§8);
- mở công tắc 2422 và phát hành client có vá vẫn chờ chủ duyệt trực tiếp như mọi game (`hitgo-CHUNG` §2.5, §11).

## 10. Số

| V | EF | Bước | Việc |
|---|---|---|---|
| V720 | `20261220100000` (lead cấp lại) | X1 | `xidach_setting`: thêm `game_id` (backfill 422 bằng `DEFAULT`), khoá chính `(player_id, game_id)`, `CHECK 16..21`, cấp lại `INSERT` theo cột (V260:560-561 cấp theo cột). Giữ tạm cho cửa sổ deploy (lead duyệt 15/12): `DEFAULT 422` và `uq_xidach_setting_player` `UNIQUE (player_id)` |
| V721 | trong `20261215113000`–`20261215113959` (lead cấp lại) | X2 | `game.game_switch` 2422 ĐÓNG, `game.lease` 2422, bàn chung 2422, chỉ mục chặn T1; bỏ `DEFAULT 422` và `uq_xidach_setting_player` của V720, cùng lần ghi lại của store (`XiDachRoundStore.SetAutoDrawAsync`). 🔴 Chỉ deploy khi MỌI host đã chạy mã X1: host trước X1 ghi `ON CONFLICT (player_id)`, sẽ chết 42P10. Tới khi V721 lên, 2422 phải ĐÓNG |
| V595–V596 | (mốc cũ `20261215040000`, `20261215045000` đã thấp hơn main: xin lead cấp lại khi dùng) | dự phòng | |

Lúc gửi gộp, so mốc với mốc mới nhất trên `origin/main`; nhỏ hơn hay bằng thì xin lead cổng mốc mới trong dải (`hitgo-CHUNG` §5).

## 11. Việc còn phải đo, rủi ro

- **Đọc tiếp ở X4** (chưa rõ): giá trị `ch` server phải gửi để bộ chờ pha khớp (client viết sai `"precense"`, `KNS:1240`, `:430-447`);
  `inf` khác `pi` thế nào; ô đầu của `adc`; nghĩa `psId`; bố cục 5 / 7 ghế có thật trong `R7994L.fire`; `le.currentRound`.
- **Bot / bàn ảo:** có từ 28/12, ở §12.
- **Hai lớp khung cùng một luật:** sửa luật một lần cho cả hai bản; bài vàng 422 giữ Sunwin.
- **Cửa cc30 chung:** X3 là chỗ duy nhất chạm Sunwin ngoài X1; đi riêng để soát riêng.

## 12. Khách ảo, chat của khách, top ảo (28/12)

Thiết kế là §19 của tài liệu họ ([`../THIET-KE-XI-HOANG-GIA.md`](../THIET-KE-XI-HOANG-GIA.md)), chủ đã duyệt: khách là tên của đám đông, cầm **lá thật** từ bộ bài
của ván nên có dòng DB (`xidach_guest`, `xidach_guest_bet`, `xidach_hand`), cược chỉ để nhìn, **không dòng sổ cái nào**. Người lái, kho ván, não khách, lời chat và top ảo là
phần chung của họ và chạy theo gid. Bản này chỉ thêm phần kể, công tắc và số.

| Việc | Ở 2422 |
|---|---|
| Công tắc | `XiDach:AutoDrawTo21:Bots:Enabled`, bật trong `deploy/compose.portal.yml`. Mọi số còn lại chỉnh ở trang "Bot & bàn ảo" |
| Số ban đầu (V1125) | 12 tên ghế, mỗi tên ở 10 phút (0,00097 kho tên); cược 85 % số ván; chat tối đa 600 câu một giờ; 20 tay đua của top, người đầu bảng 50–200 triệu |
| Ngồi khi nào | chỉ ở bàn đang có người chơi, và luôn chừa một ghế. Bàn 4 ghế nên một người chơi thấy một hoặc hai khách tuỳ giờ; hai người thì một; ba người thì không |
| Trong khung | khách là một dòng của `ps` như người chơi, xếp theo giờ vào. Cược hiện ở giây 2–12 của pha cược; trước đó khách chưa sẵn sàng, chưa có tụ. Ví hiển thị trừ cược khi ván đang chạy |
| Đánh biên | cược được vào Con Đôi của khách từ lúc cược của khách hiện, trả bằng xu thật theo hai lá đầu của khách |
| Lá úp | như lá của người khác: chỉ lộ khi tay được lật. Bài giữ: hai bàn chỉ khác lá của khách cho cùng một khung tới lúc đó |
| Cuối ván | `ws` có cả tiền hiển thị của khách; `pp` có khách đã cược |
| Người kể hỏi lại lúc nào | thêm lúc cược khách hiện vào `XiDachAutoDrawTo21Timeline.NextChange`; thiếu nó thì cược chỉ hiện khi có việc khác |
| Top trong ngày | người thắng thật trộn với 20 tay đua, xếp theo tiền; chỉ khi khách đang bật |

Bật mà chưa có dòng 2422 trong cài đặt bot thì không ai ngồi: `CrowdUses` không cấp tên cho game chưa có dòng.
