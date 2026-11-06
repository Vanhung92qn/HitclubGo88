# Hợp đồng dây — KỲ LÂN / Sun Lân (Qilin, gid 508)
Ngày: 2026-11-06 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng giao thức client của Kỳ Lân (bundle `qilin_game`), đọc từ mã client; chưa có
bắt gói. Thiết kế server: `docs/THIET-KE-QILIN.md`. Cổng: `docs/HOP-DONG-DUAL.md`.

**Nguồn:** `C:\SourceCode\Client\assets\qilin_game\_restored_scripts\` (repo Client, chỉ đọc). Tên tệp dưới đây bỏ tiền tố `Qilin` và
thư mục `rNNN/` (vd. `GameData.ts` = `r001/QilinGameData.ts`). Ký hiệu: **[TỰ ĐỌC]** phiên Qilin tự mở dòng đó (2026-11-06);
**[AGENT]** lượt trinh sát chỉ-đọc cùng ngày dẫn dòng — tự đọc lại trước khi cài phần dựa vào nó. Số trong prefab/scene đếm bằng
python (chỉ đọc). Luật: ảnh `qilin_game/sprites/huongdan.png` — chữ nằm ở kênh alpha, ghép lên nền tối mới đọc được.

Mục lục: 1 Mở game · 2 Kết nối và đăng nhập · 3 Phong bì · 4 Lệnh lên · 5 Khung xuống · 6 Vòng đời ván · 7 Bàn cờ · 8 Minislot và hũ
· 9 Lịch sử, xếp hạng · 10 Chat · 11 Người trong phòng · 12 Chữ từ chối · 13 Không gửi · 14 Vá client

## 1. Mở game

- gid **508** (`Config.ts:40`) [TỰ ĐỌC]; sau đó client lấy gid theo ack 1950 (`ConnectionController.ts:65`) [AGENT].
- Icon `ico-game-pack/data/prefabs/ico_qilin_game.prefab`: `FullScreenGameItemView` `gameID 508`, `ico_name "Ic_Sunlan_anim"`, có
  `JackpotItemView` ⇒ nhãn hũ ở sảnh theo `jackpot/all` [TỰ ĐỌC]. `deploy/client/available-games.json:6` đã có dòng 508, màn ngang.
- Lọc gid: khung có `gid > 0` khác game đang chơi bị bỏ, trừ 1950 (`GameManager.ts:340-347`) [TỰ ĐỌC].
- App ẩn: client chỉ xử 908 (chỉ cộng tiền), 1, 100, 310 (`GameManager.ts:242-245`) [TỰ ĐỌC].

## 2. Kết nối và đăng nhập

| Việc | Client làm gì | Nguồn [TỰ ĐỌC] |
|---|---|---|
| Lấy ảnh đăng nhập | `GET <IDdomainURL>?command=loginAccessToken`, header `Authorization: <localStorage.user_token>`; tối đa 3 lần cách 1 s; cần `status == 0 && data` | `HttpManager.ts:76-121`; `Config.ts:22-24` |
| Dùng phản hồi | `{loginInfo: JSON.stringify(data.info), signature, serverAccessToken: data.accessToken, serverRefreshToken: data.refreshToken}`; **ghi đè** `localStorage.user_token`, `refresh_token`; `wsToken` lưu nhưng không ai dùng | `HttpManager.ts:96`; `LoginSnapshot.ts:10-18` |
| Thiếu `loginInfo` hoặc `signature` | đóng game "Không tìm thấy thông tin đăng nhập máy chủ!" | `SocketConnection.ts:79-110` |
| Địa chỉ | `new WebSocket(__EP.url('qilin_socket'))` — không khoá get-bid, **không `?token=`**; `endpoints.json:24` đang `""` ⇒ `https://khong-cau-hinh.invalid/qilin_socket` | `Config.ts:21`, `:79` |
| Mã hoá | **JSON chữ** hai chiều; khung nhị phân ⇒ cảnh báo, không đọc được | `BaseWebSocket.ts:109-112`, `:142-165` |
| LogIn | `[1,"ShakeDisk",user_name,user_password,{info,signature,pid:4,subi:true,slom:false}]` (`info` là chuỗi) | `SocketConnection.ts:152-157`; `GameData.ts:614-616` |
| Kết quả LogIn | `[1,x]`, `x` ∈ {true, 1, "1", "true"} ⇒ gửi 1950; khác ⇒ "Đăng nhập thất bại!", đóng game. Mở socket hạn 8 s, LogIn hạn 8 s | `GameData.ts:38-42`; `SocketConnection.ts:140-151`, `:176-182` |
| LogOut / đá | `[2,…,R]`: `R = 4` "Bạn đã đăng nhập trên máy khác.", khác "Bạn đã bị đá ra khỏi game" ⇒ đóng game | `GameData.ts:44-48`; `SocketConnection.ts:125-131` |
| Ping | `[7,"Simms",seq,0]` mỗi 10 s; chờ `[6,seq]` 3 s; pong lệch `seq` bị bỏ | `EventSocket.ts:53-62`; `BaseWebSocket.ts:154-160` |
| Nối lại | socket đóng ⇒ thử 3 lần cách 3 s, rồi đóng game | `SocketConnection.ts:176-182` |
| Làm mới token | mỗi 1.200 s `GET <services.id>?command=refreshToken&refreshToken=<rt>` (lệnh đã có) | `HttpManager.ts:188`; `Config.ts:25-38` |

⇒ Không vá client thì không nối được `/ws/dual` (đòi `?token=`, `HOP-DONG-DANG-NHAP.md` §4.1) và không có `loginAccessToken`. Vá: §14.

## 3. Phong bì

- Lên: `[6,"ShakeDisk","QilinPlugin",{cmd,…}]`, không mang `gid` (`EventSocket.ts:24-25`; `GameData.ts:618-713`) [TỰ ĐỌC].
- Xuống: `[kênh, {cmd, gid, …}]`, client đọc `e[1]` (`GameData.ts:14-19`) ⇒ khung cổng `[5,{…,gid:508}]` (`DualFrames.Extension`) đúng.
- Qilin có **socket riêng** (không qua `DualSocket` của Bầu Cua / Tứ Linh): mọi `cmd` do `QilinEventSocket.parseMessage` xử
  (`EventSocket.ts:169-222`); `cmd` lạ bị bỏ.
- 🔴 Ô bắt buộc (thiếu ⇒ TypeError, khung mất): 100 `As`; 200 `p`; 202 `dice` (object); 907 `dice` **và** `resultDice`; 908 `dice`
  (`GameData.ts:209`, `:242`, `:312`, `:382`, `:386`, `:510`) [TỰ ĐỌC: `toDice(e)` đọc `e.d1`, `toAsset(e)` đọc `e.gold`].

## 4. Lệnh lên (`GameData.ts:614-713`, `EventSocket.ts:100-156` [TỰ ĐỌC]; khi nào gửi [AGENT])

| cmd | Thân | Khi nào | Server trả |
|---|---|---|---|
| 1950 SUBSCRIBE_GAME | `{cmd}` | sau mỗi LogIn thành công; khi app hiện lại mà socket còn mở (`ConnectionController.ts:105-115`) | `1950 {gid}` → `100` → `202` (§5.1); công tắc đóng ⇒ `369` |
| 1951 UNSUBSCRIBE_GAME | `{cmd}` | **chỉ** khi app ẩn (`ConnectionController.ts:93-103`); thoát game chỉ đóng socket | gỡ watch, idempotent, không trả |
| 900 BETTING_REQUEST | `{cmd,eid,v}` | bấm cửa với chip đang chọn — client **không kiểm gì** (tiền, pha, chip 0) (`BetController.ts:113-118`) | 900 riêng người cược; lỗi ⇒ `1 {mgs}` |
| 1953 BETTING_MULTI_REQUEST | `{cmd,bs:[{eid,v}]}` | "Cược lại phiên trước" (v = tổng theo cửa ván trước) / "Cược x2" (gấp đôi); client chặn khi tổng > tiền (`QuickBetController.ts:48-59`, `:126-140`) | 1953 riêng; lỗi ⇒ `1 {mgs}` |
| 102 CHAT | `{cmd,mgs}` | Enter / rời ô nhập; trim, ≤ 50 ký tự, client tự chặn khi tiền < 50.000 (§10) | 102 cho **mọi** watch kể cả người gửi |
| 1969 FETCH_CHAT_HISTORY | `{cmd}` | mỗi lần nhận ack 1950 (`ConnectionController.ts:67`) | `1969 {messages}` |
| 1106 UPDATE_HIDDEN_USER_ONLINE | `{cmd,L:13,S}` | popup người chơi (§11) | `1106 {ps}` |
| 1960 FETCH_TOP_PLAYERS | `{cmd,t:"BET"}` | nút xếp hạng; hạn 1 s | `1960 {d}` |
| 1954 FETCH_BETTING_HISTORY | `{cmd,limit:7,skip}` (skip bước 6) | nút lịch sử; hạn 1 s | `1954 {items}` |
| 1963 FETCH_JP_HISTORY | `{cmd,limit:7,skip}` | nút lịch sử hũ; hạn 1 s | `1963 {items}` |

Client **không bao giờ gửi** 310, 1964, 1965 (không có chỗ gọi) [AGENT].

## 5. Khung xuống

### 5.1 Sau 1950: `1950 {gid}` → `100` → `202`

- **1950** `{cmd,gid:508}`: client huỷ hạn chờ ack (**15 s**, quá hạn ⇒ đóng game "Không nhận được xác nhận vào bàn chơi…"), hiện
  bàn, gửi 1969 (`ConnectionController.ts:60-68`, `:120-136`) [AGENT].
- **100** USER_INFO `{cmd,gid,uid,dn,a,id,As:{gold,safe}}`: **nguồn duy nhất** của uid, tên, tiền "của mình"
  (`GameManager.ts:349-353` → `PlayerSnapshot.replace`) [TỰ ĐỌC]; phải tới **trước** 202 để client tìm mình trong `ps`. `uid` = id
  người chơi dạng **chuỗi** (client so `===`), `dn` = tên hiển thị phiên. 🔴 Trên Dual, game gửi 100 phải được lead duyệt (L7,
  `HOP-DONG-DUAL.md` §2.6); ở đây vô hại vì socket Qilin không có game Dual nào khác — **lead duyệt 2026-11-06** (thiết kế Q12): chỉ trong lệnh 1950 của
  Qilin, chỉ cho socket vừa vào.
- **202** GAME_DETAIL (`GameData.ts:282-330`) [TỰ ĐỌC]:

| Ô | Nghĩa | Ghi chú |
|---|---|---|
| `gid`, `sid` | 508, số phiên | 202 có `sid` cũ hơn bị bỏ; `sid` = phiên vừa kết mà `rmT > 0` cũng bị bỏ (`GameManager.ts:404-424`) |
| `gS` | trạng thái (§6) | |
| `rmT` | thời gian cược còn lại, **ms** | `> 28` ⇒ ms, `≤ 28` ⇒ hiểu là giây (`ResultUtils.ts:52-57`) ⇒ **gửi 0 khi còn < 1 s** |
| `ets` | `[{eid,ert,v,uC}]` đủ 7 cửa | `ert` tỷ lệ in "1:ert" — **luôn gửi** (thiếu ⇒ "1:0"); `v` tổng cửa; `uC > 0` ⇒ "N người" (`BetItemView.ts:88-93`) |
| `ps` | `[{uid,dn,a,m,b:[{eid,v}]}]` | **phải có mình kèm `b`** (tổng theo cửa) để khôi phục cược khi vào lại (`BetController.ts:132-143`, `:213-223`); người khác cho danh sách (§11) |
| `coins` | mệnh giá chip | chỉ giữ giá có hình: 100, 500, 1K, 5K, 10K, 50K, 100K, 500K, 1M, 2M, 5M, 10M, 50M, 100M, 150M, 200M; **tối đa 11**; mỗi 202 chọn lại chip đầu (`ChipsPanel.ts:189-234`) [AGENT] |
| `cpos` | ô kỳ lân đang đứng 1..32 | lúc cược = ô xuất phát; từ khi đóng = ô dừng; ≤ 0 ⇒ ô 1 |
| `resultDice` `{d1,d2,d3}` | 3 xúc xắc 1..6 | lúc cược: của ván trước; 0 ⇒ 1; > 6 làm hỏng hoạt cảnh (`DiceTest.ts:155-156`) [AGENT] |
| `dice` `{d1,d2,d3}` | 3 viên minislot 0..6 | **bắt buộc là object**; lúc cược: của ván trước (slot quay mãi, không hiện) |
| `gr` | `["màu,chẵnlẻ,hũ", …]` cũ → mới | thanh soi cầu vẽ 13, popup phân tích 52 (§9.4) |
| `J` | số hũ | (§8) |
| `isB` / `lrB` | ván này / ván trước có bộ ba | bật dấu ×1,5 trên cửa thắng khi xem kết quả (`RoundController.ts:156-164`) |

Không đọc: `ruc`, `b` (gốc), `hpwd`, `Mu`, `Jw`, `lrij`, `re`, `aid`, `tr`, `dices`, `inc` [AGENT] ⇒ không gửi.

### 5.2 `904` START_GAME — `{cmd,gid,sid}` (`GameData.ts:365-373`) [TỰ ĐỌC]
Client: huỷ đóng-game-bảo-trì đang chờ, xoá phỉnh, slot quay mãi, đồng hồ 28 s, banner "Bắt đầu cược!" (`RoundController.ts:102-124`).
Bỏ 904 có `sid` cũ hơn, bằng phiên vừa kết, hoặc bằng phiên mới nhất khi không chờ vào lại (`GameManager.ts:274-279`).

### 5.3 `907` END_GAME_ANNOUNCE — `{cmd,gid,resultDice,qM,qP,dice,isB}` (`GameData.ts:375-388`) [TỰ ĐỌC]
- `resultDice` 1..6; `qM` = d1+d2+d3; `qP` ô dừng; `dice` 3 viên; `isB` bộ ba. `rt` không đọc ⇒ không gửi.
- Client: khoá cược, chờ 1,5 s, lắc, hiện tổng ("số bước"), 2 s sau rút bát, kỳ lân đi `qM` ô **từ chỗ nó đang đứng**, slot quay tới
  `dice` (`RoundController.ts:126-144`, `:30-38`). Đã đứng ở `qP` ⇒ đi 0 bước; 10 s chưa tới ⇒ nhảy thẳng `qP`; đi sai ô thì client
  không sửa ⇒ server luôn giữ `qP = (ô xuất phát − 1 + qM) mod 32 + 1` (`PayoutController.ts:97-113`) [AGENT, khớp mã đã đọc].
- 907 bị bỏ khi client đang chờ vào lại (`GameManager.ts:280-283`) ⇒ người vào giữa hoạt cảnh nhận kết quả qua 202 `gS 6`.
- 🔴 Khung đầu tiên mang kết quả; chỉ gửi sau `COMMIT` đóng.

### 5.4 Cược: `900` / `901` / `1953` (`GameData.ts:390-459`, `BetController.ts:145-177`, `:213-276`) [TỰ ĐỌC]
- **900** (riêng người cược) `{cmd,gid,eid,b,m,teb}`: `b` = **phần vừa thêm** (> 0, thiếu ⇒ cả khung bị vứt), `m` số dư sau (number),
  `teb` tổng cả bàn của cửa. Client chỉ vẽ phỉnh khi nhận 900 ⇒ từ chối không cần gỡ gì. **Không có khung "lỗi 900"**: từ chối = `1 {mgs}`.
- **901** (mọi watch, gộp ~400 ms) `{cmd,gid,ets:[{eid,ert,v,uC}],ps:[{uid,dn,m,b}]}`: phần tăng = `ets.v` − tổng client đang nhớ ⇒
  thả phỉnh; `ps` toàn là mình ⇒ không thả (tránh bay đôi); có mình ⇒ số dư theo `m`.
- **1953** (riêng) `{cmd,gid,m,bs:[{eid,b}]}`: `b` = **TỔNG** của mình ở cửa sau lô. 🔴 Nếu khung có `ps`/`ets` không rỗng, client thay
  cược của mình bằng `b` của mình trong `ps` — **không có mình ⇒ xoá sạch** ⇒ server gửi 1953 **không** kèm `ps`/`ets`; tổng cửa đến qua 901.

### 5.5 `908` PAYOUT — `{cmd,gid,ew:[{eid,wns:[uid]}],ps:[{uid,dn,m,wm}],dice,isD:0}` (`GameData.ts:491-518`) [TỰ ĐỌC]
- `ew`: hai cửa thắng; client tô cửa, thêm chấm soi cầu từ `ew` (`UIResultController.ts:68-84`). `wns` không đọc (gửi `[]` hoặc uid).
- `ps`: client chỉ đọc `uid`, `m` (số dư mới), `wm` (tiền ván trả về, gồm vốn — hiện "+wm", chia phỉnh thắng theo tỷ lệ cược,
  `PayoutController.ts:276-378`). Người thắng hũ: `wm` **gồm** suất hũ, `m` đã gồm (§8).
- `dice` bắt buộc (giá trị không dùng); `isD` ⇒ banner "trúng thưởng x2" ⇒ luôn 0. `rt`, `kes`, `dices`, `qm` không đọc ⇒ không gửi.
- Client giữ 908 tới khi kỳ lân dừng (chốt 10 s, `PayoutController.ts:115-126`).

### 5.6 Khung khác
- **310** `{cmd,gid,m}` (tiền) và tuỳ chọn `safe` (`GameData.ts:218-236`): server đẩy khi ván bị huỷ-hoàn hoặc số dư đổi ngoài ván.
- **369** MAINTAIN `{cmd,gid,mgs}`: popup bảo trì; **3 s sau đóng game** trừ khi có 904 tới trước (`ConnectionController.ts:73-86`) [AGENT].
- **1** `{cmd,gid,mgs,t:0,c:0}`: banner 1,5 s — cách duy nhất báo lỗi lên màn hình. 🔴 `t == 3` hoặc `c == 3` ⇒ đóng game (coi như đăng
  nhập máy khác); `mgs` rỗng ⇒ bị bỏ (`ConnectionController.ts:69-72`) [AGENT].

## 6. Vòng đời ván (`GameTypes.ts:14-22`; `RoundController.ts:67-100`, `:196-206`; `BetController.ts:209-211`) [TỰ ĐỌC]

`gS`: 1 WAITING_FOR_PLAYER · 2 WAITING_FOR_READY · 3 WAITING_FOR_START · 4 SHAKING · 5 BETTING · 6 OPEN_DISK · 7 PAYOUT.

| Pha server | 202 `gS` | `rmT` | Client |
|---|---|---|---|
| đang cược | **5** | ms còn lại | mở cược, slot quay mãi, đồng hồ; banner bị nén khi còn < 23 s |
| đã đóng, đang hoạt cảnh | **6** | 0 | ván đã kết: tô cửa thắng theo phần tử cuối `gr`, không chạy lại hoạt cảnh |
| đã quyết toán, chờ ván kế | **7** | 0 | như trên, banner "Đang trả thưởng!" |

`gS` 1–4 với `rmT > 0` cũng bị coi là đang cược — server không dùng. Đồng hồ tối đa 28 s (`GameUIManager.ts:671`), tiếng tích khi
≤ 5 s. Hoạt cảnh sau 907 (ước từ mã): 1,5 s chờ + lắc (đường lăn ghi sẵn) + 2 s (`GameUIManager.ts:673`) + rút bát + kỳ lân 0,25 s
mỗi ô cộng góc quay + slot (0,4 s mỗi cuộn) ⇒ khoảng 12–17 s.

## 7. Bàn cờ (`TileConfig.ts:17-114`; `Board.ts` `configById(t + 1)`; 32 ô trong scene) [TỰ ĐỌC]

| Ô | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 | 16 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Màu | Vàng | Lam | Tím | Đỏ | Lam | Hồng | Lam | Tím | Đỏ | Lam | Vàng | Tím | Lam | Đỏ | Tím | Lam |
| `isEven` client | F | T | F | T | F | T | F | T | F | T | F | T | F | T | F | T |

| Ô | 17 | 18 | 19 | 20 | 21 | 22 | 23 | 24 | 25 | 26 | 27 | 28 | 29 | 30 | 31 | 32 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Màu | Hồng | Tím | Đỏ | Tím | Lam | Vàng | Tím | Đỏ | Tím | Lam | Hồng | Lam | Tím | Đỏ | Tím | Lam |
| `isEven` client | F | T | F | T | F | T | F | **F** | **T** | **F** | **T** | **F** | **T** | **F** | **T** | **F** |

- Màu khớp từng ô với ảnh hướng dẫn. `isEven` chỉ được lưu (`Tile.ts:277`), không ai đọc; ô 24–32 ngược với số ô. Chẵn/lẻ của kết quả do
  server quyết (`gr`, `ew`) — thiết kế Q3.
- Cửa (`eid`, `GameTypes.ts:56-65`): 0 Chẵn · 1 Lẻ · 2 Vàng · 3 Hồng · 4 Đỏ · 5 Tím · 6 Lam. Tỷ lệ (ảnh): 1:2 · 1:2 · 1:10 · 1:10 · 1:5 ·
  1:3 · 1:3, gồm vốn.

## 8. Minislot và hũ

- Slot 3 cuộn, giá trị dây 0..6 = cửa (7 ⇒ 6) (`ResultUtils.ts:31-37`, `:59-62`); màu viên: Chẵn đen · Lẻ lục · Vàng · Hồng · Đỏ ·
  Tím · Lam (`SlotMachineController.ts:21`) [TỰ ĐỌC]. Cuộn đầu chọn kiểu hiệu ứng nổ.
- Luật (ảnh): 3 viên giống nhau **và** trùng cửa thắng ⇒ nổ hũ cửa đó; thưởng = cược của bạn ÷ tổng cược × tiền hũ.
- "Số kết quả" ở ô hũ = d1+d2+d3 của `resultDice` (hai chữ số) (`ResultUtils.ts:23-29`); client không đối chiếu với `qM`.
- **207** `{cmd,gid,ba}`: số hũ. Hũ đã nổ trong ván ⇒ để dành tới 904; đang chờ kỳ lân / phỉnh ⇒ treo; còn lại chạy số trong 2 s
  (`PayoutController.ts:128-131`) [TỰ ĐỌC].
- **206** `{cmd,gid,wns:[{uid}],ba}`: có `uid` của mình ⇒ mình trúng: tiền cộng là **`wm` của mình trong 908** (sau hiệu ứng phỉnh); `ba`
  = số hũ cho ván sau; mỗi ván một lần; phải tới **trước khi 908 được xử lý** (trước khi kỳ lân dừng) thì chấm soi cầu mới đánh dấu hũ
  (`PayoutController.ts:190-234`) [TỰ ĐỌC]. `mX` không đọc.
- **1963** `{cmd,gid,items:[{timestamp,jackpotAmount,results,winners:[{displayName,betAmount,jackpotWin}]}]}` — ô **tên dài**;
  `timestamp` epoch ms (≤ 0 ⇒ "--"); `results` ≤ 3 số 0..6 = 3 viên; `winners` mở danh sách người trúng (hạng 1–3 có huy chương).
  `blacks`, `count` không đọc. Popup 6 dòng, `limit 7` để biết còn trang (`JackpotRankingItem.ts:53-93`, `TopJackpotList.ts:60-118`)
  [AGENT].
- **1964**: client không gửi ⇒ không trả.

## 9. Lịch sử, xếp hạng

### 9.1 `1954` — `{cmd,gid,items:[{sid,et,st,ew,rs,wm,bs:[{eid,v}]}]}` [AGENT]
- Popup 6 dòng; còn trang sau khi `items.length > 6`; không trả trong 1 s ⇒ banner "Không thể lấy dữ liệu!" (trả muộn vẫn hiện)
  (`UIHistoryController.ts:31`, `:77-124`).
- `sid` ⇒ "#sid"; `et` (hoặc `st`) **epoch ms số** ⇒ `HH:mm:ss DD-MM-YYYY` giờ máy; `ew` **đúng hai phần** `"màu,chẵnlẻ"` (ba phần ⇒
  không hiện); `rs` chỉ xét truthy (gửi như `ew`); `wm` **ròng có dấu** (≥ 0 "+" trắng, < 0 "-" đỏ cam); `bs` tổng theo cửa
  (`BetHistoryItem.ts:57-104`). `gS`, `count` không đọc.

### 9.2 `1960` — `{cmd,gid,d:[{r,dN,m}]}` (`dN` chữ N hoa), tối đa 10 dòng (`RankingPopup.ts:42-56`) [AGENT].

### 9.3 Người chơi: §11. Chat: §10.

### 9.4 Soi cầu (`StaticsView.ts:242-260`, `AnalysisPopup.ts`) [AGENT]
`gr` cũ → mới; phần 1 = cửa màu 2..6, phần 2 = 0 chẵn / 1 lẻ, phần 3 > 0 = ván nổ hũ. Thanh chính 13 chấm, popup 52 chấm + phần trăm
⇒ server gửi **52** ván gần nhất. 908 tự thêm chấm theo `ew`. `1965` không dùng.

## 10. Chat [AGENT, trừ chỗ ghi]

- Lên `102 {mgs}`: trim, rỗng không gửi, **≤ 50 ký tự** (EditBox `_maxLength` 50 trong scene), client tự chặn khi tiền < **50.000**
  (`ChatController.ts:35`, `:61-87`). Client **không** tự hiện dòng mình ⇒ server phát 102 lại cho cả người gửi.
- Xuống `102 {cmd,gid,uid,dn,mgs}`: hiện `dn: mgs` (`mgs` là JSON có `chatContent` thì lấy ô đó); `top`, `t` không đọc.
- `1969 {cmd,gid,messages:[{fromUser,message,top,t}]}` (hoặc `d` với `dn`/`mgs`): **cũ trước, mới sau**, giữ 30 dòng cuối; `t == "TIP"` bị
  bỏ; `top > 0` ⇒ tiền tố "[TOP n]" tô nổi (`GameData.ts:472-489` [TỰ ĐỌC]; `ChatView.ts:215-229`; `ChatItemView.ts:81-98`).

## 11. Người trong phòng [AGENT]

- **Không có ghế quanh bàn**: `sit` không ai đọc; khung người chơi góc màn chỉ hiện **chính mình** (tên, `money`, avatar)
  (`UserInfoView.ts:62-66`, `:140-152`).
- Nhãn tổng người = số người trong `ps` (202) và 200, trừ mình, **cộng** `ruc` của **1105** (`GameManager.ts:383-402`).
- **200** `{cmd,gid,t,p:{uid,dn,a,m}}`: `t` 1 vào (thêm/thay theo `uid`), 2 rời; **`p` bắt buộc**.
- **1105** `{cmd,gid,ruc}`: số người ẩn (`ruc` của 202 không đọc).
- **1106** `{cmd,gid,ps:[{uid,dn,a,m}]}`: trang 12 người; lên `L:13, S` (`S` = 0 lúc mở popup, rồi `(trang − số trang cục bộ) × 12`); còn
  trang khi nhận đủ 13 hoặc `S + 12 < ruc` (`TopUserList.ts:62-143`). `a`: phần sau `/` cuối phải chứa `avatar_01`…`avatar_20` (khác ⇒ ảnh
  ẩn danh). `uid` so `!==` chặt với `uid` của 100.

## 12. Chữ từ chối (khung `1 {mgs}`; đề xuất, chủ dự án đổi được)

| Trường hợp | Chữ |
|---|---|
| Ngoài giờ cược / phiên đã đóng | "Hết thời gian cược!" (`BannerTexts.ts`, chữ có sẵn của client) |
| Thiếu tiền | "Không đủ tiền để cược" (chữ có sẵn của client) |
| Dưới tối thiểu / chip 0 / cửa sai | "Cược không hợp lệ" |
| Vượt trần một cửa | "Vượt mức cược tối đa của cửa" |
| Bấm quá nhanh (ngân sách) | "Thao tác quá nhanh, vui lòng thử lại." (như Rồng Hổ) |
| Công tắc đóng (lúc 1950) | khung `369` "Game đang bảo trì. Vui lòng quay lại sau." |
| Lỗi không rõ khi ghi tiền | "Hệ thống bận, vui lòng thử lại." (lệnh có thể đã ghi; số dư thật đến ở khung kế) |

## 13. Không gửi

`isD = 1`; `1965`; `1964`; `10000`; `1` thiếu `mgs` hoặc có `t/c = 3`; ô không đọc ở §5; `gS` 1–4.

## 14. Vá client #28 (thiết kế §4.2, cách B)

Nhánh `qilin/client` từ `origin/main` repo client (06/11: `064f9f2f`), worktree `H:\client-qilin`:

1. `r004/QilinHttpManager.ts` `getLoginInfo`: ảnh đăng nhập dựng từ phiên sảnh (`GameConfigManager.loginInfo`, `.signature`,
   `localStorage.user_token`, `localStorage.refresh_token`) khi sảnh đã có chữ ký; không gọi `loginAccessToken`, không ghi đè token sảnh.
2. `r001/QilinConfig.ts` `socketUrl`: `__EP.url('qilin_socket') || GameConfigManager.DualWSURL.split("?")[0]`, nối
   `"?token=" + GameConfigManager.wsToken` — cùng cách vá #12 (Rồng Hổ), #20 (Aviator).

Kiểm: socket mở `/ws/dual?token=…`, khung đầu `[1,"ShakeDisk",…]`, không yêu cầu nào tới `khong-cau-hinh.invalid` hay
`command=loginAccessToken`.
