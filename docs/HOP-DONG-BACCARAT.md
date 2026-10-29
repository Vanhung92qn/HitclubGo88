# Hợp đồng dây — Baccarat (họ game) · bản "Kim Tài" (gid 420, bundle `cc30-bacc-kimtai-3971`)
Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-10-28** (cùng THIET-KE §10); hợp đồng dây client của họ Baccarat (bản đầu: Kim Tài), thiết kế ở `THIET-KE-BACCARAT.md`.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client). Ký hiệu như `HOP-DONG-SICBO.md`:
- **[TỰ ĐỌC]** — người lập tự mở dòng đó ngày 2026-10-28;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày dẫn dòng, chưa tự mở lại (phải tự đọc trước khi cài phần dựa vào nó);
- **[ẢNH]** — đọc từ ảnh luật trong bundle (không có chữ trong mã);
- **[TÍNH]** — tính chính xác bằng liệt kê (kịch bản ở §9.4).
Chưa bắt khung bản live nào (khác Sicbo) ⇒ mọi tham số game (thời lượng, trần, tỷ lệ) là **đề xuất** ở thiết kế, không phải số đo.

**Viết tắt** (gốc `Client/assets/`; `K/` = `cc30-bacc-kimtai-3971/_restored_scripts/`, `CC/` = `cc-common/_restored_scripts/`):

| Viết tắt | Tệp |
|---|---|
| CFG / GS / GW | `K/r000/Config3971.ts` / `K/r000/GameState3971.ts` / `K/r000/GameWriter3971.ts` |
| BW / PW | `K/r000/BetWriter3971.ts` / `K/r000/PlayerWriter3971.ts` |
| GD | `K/r010/GameDirector3971.ts` |
| SR1 / SR2 / FS2 / SS2 | `K/r010/ShowResultState3971.ts` / `ShowResultState3971_v2.ts` / `FinishState3971_v2.ts` / `StartState3971_v2.ts` |
| PH / PA / DP / CB | `K/r009/PopupHistory3971.ts` / `K/r006/PopupAnalytic3971.ts` / `K/r002/DynamicPayout3971.ts` / `K/r003/CompoBet3971.ts` |
| BGS / BGT / MD5v2 | `CC/r023/BTGameState.ts` / `CC/r023/BTGameStateTable.ts` / `CC/r036/BTMD5v2.ts` |
| HS | `HOP-DONG-SICBO.md` (cùng khung cc-common — chỉ ghi phần KHÁC) |

## Mục lục
1. Bản đồ: năm bundle Baccarat trong client · 2. Mở game và cấu hình · 3. Vận chuyển · 4. Lệnh client gửi ·
5. Khung server gửi · 6. Ngữ pháp ô nén riêng Baccarat · 7. Vòng đời ván, hai "phiên bản backend" · 8. REST ·
9. Luật (từ ảnh luật client) · 10. Cửa, tỷ lệ, trần · 11. Đừng nhầm · Phụ lục A — các bản khác

---

## 1. Bản đồ: năm bundle Baccarat trong client

| gid | Bundle | Họ giao thức | Sảnh bật? | Server ta có sẵn? |
|---|---|---|---|---|
| **420** `BACCARAT` | `cc30-bacc-kimtai-3971` (scene `R3971L`) | **cc30** — socket.io v2 + phong bì XOR, khung cc-common, **cùng họ Sicbo 407** | **bật** (`deploy/client/available-games.json:66`, `ico_node_bacc.prefab:369`) | **có**: cổng cc30 của Sicbo (cần tách thành đường cắm, THIET-KE §3) |
| 324 `C5_BACCARAT_LIVESTREAM` | `c5_baccaratlivestream` | C5 — JSON `{code, tableId}`, bootstrap cấu hình base64 + `get-token`, chat WS riêng, video WebView | bật (`available-games.json:23`) | không (chưa game C5 nào) |
| 328 `C5_BACCARAT_LONGBAO` | `c5_baccaratlongbao` | C5 như 324; **9 cửa** (thêm Long Bảo P/B, Đôi bất kỳ, Đôi hoàn hảo, hệ số ngẫu nhiên) | bật (`available-games.json:27`) | không |
| 316 `BACCARATLIVESTREAM` (+10316 bàn người chia, 11316 máy slot) | `baccarat-livestream` | zone `Livestream`, plugin `BaccaratLivestreamPlugin`, cmd 1950–1972, video người chia | **tắt** (`available-games.json:14`) | không |
| 504 `BACCARAT_8_LIVESTREAM` (+10504, 11504) | `baccarat-8-livestream` | như 316, plugin `Baccarat8LivestreamPlugin` | **tắt** (`available-games.json:15`) | không |

Nguồn gid → bundle: `base/…/r000/Define.ts:376-381, 411, 417-418`; `base/…/r000/GameInfo.ts:124-135, 142-147, 174-175` [TỰ ĐỌC].
Chi tiết bốn bản còn lại (chưa làm): Phụ lục A.

## 2. Mở game và cấu hình (bản Kim Tài)

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| gid → bundle | 420 → `cc30-bacc-kimtai-3971`, scene `R3971L`, toàn màn hình | `base/…/GameInfo.ts:174-175`; `Define.ts:47, 564-569` [TỰ ĐỌC] |
| Mã dịch vụ trên dây | `"3971"` (khác gid) | CFG:35-38 [TỰ ĐỌC] |
| Cấu hình từ xa | **dùng chung mọi bundle cc30**: `mock.REMOTE_CONFIG_URL_FULL = "/cc30/config.json"` đã có (vá Sicbo) ⇒ `API_URL`/`SOCKET_URL` của Sicbo dùng nguyên | `Client/_TAI_LIEU/lop-client/build-templates/web-mobile/endpoints.json:129` [TỰ ĐỌC]; HS §1 |
| Khung chung | `GameState3971` kế thừa `BTGameStateTable` (cc-common) — cùng máy lệnh, cùng hàng đợi, cùng Panic_Mode như Sicbo | GS:11, 13-79 [TỰ ĐỌC] |
| Số ghế | 7 | CFG:54 [TỰ ĐỌC] |
| Phỉnh mặc định (`rob` của client) | `1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000` (Sicbo không có 2M) | CFG:62-69 [TỰ ĐỌC] |
| Chat | ngưỡng số dư nền cc-common 20K (Kim Tài KHÔNG ghi đè như vá #7 của Sicbo) — chữ gợi ý riêng Baccarat | CFG:77, 223-228 [TỰ ĐỌC]; `THIET-KE-SICBO.md` §5.4 |

⇒ **Không cần vá client để kết nối.** Vá tuỳ chọn (người chơi thấy — chờ duyệt): chat ở mọi số dư như Sicbo.

## 3. Vận chuyển

Y hệt HS §3 (engine.io v3, `socket-info`/`sId`, khoá XOR, `q52` lên, `"2"`/`"1"` xuống, ack, `eid`/`id` duy nhất, kênh `presence-*`)
— cùng thư viện `_chunks_common/game-network.ts`, cùng lớp cc-common. Khác duy nhất: `serviceId` / `chatServiceId` / tiền tố kênh
là `"3971"` thay `"3979"`.

🔴 Hệ quả cho server: **một** đường `/socket.io/` phục vụ cả hai game ⇒ phiên cc30 phải **định tuyến theo `serviceId`** của lệnh
(hôm nay `SicboSession` chỉ nhận `serviceId == "3979"`: `backend/src/Platform.GameHost/Games/Sicbo/SicboSession.cs:254-262`
[TỰ ĐỌC]); REST `history/*` dùng chung đường, phân biệt bằng `gameId=ktrng_3971` (`SicboRest.cs:178, 210` hôm nay từ chối
mọi `gameId` khác `ktrng_3979`).

## 4. Lệnh client gửi

Cùng bảng HS §4 (cùng cc-common), thay `serviceId:"3971"`, `chatServiceId:"3971"`:
`client-join-game-request`, `client-betting-request`, `glt`, `client-leave-table-request`, `get-chat-history`, `chat-message`,
`client-state-request`. 🔴 Ngữ nghĩa `betAmount` = **TỔNG** của người chơi trên cửa, `idx`/`remains` như HS §4 (BGT:516-545).

- `bettingDetails[].type` ∈ **{1, 2, 3, 4, 5}** = Player (Con), Banker (Cái), Tie (Hoà), PlayerPair (Con đôi), BankerPair (Cái đôi)
  — CFG:55-61, 234-240 [TỰ ĐỌC]. `type` là khoá của `mxa` (chuỗi) ⇒ **`mxa` phải có đủ 1..5**, thiếu một cửa thì client ném lỗi khi
  cược cửa đó (`CC/r023/bt-betting-gate-manager.ts:51-52`; BGS:1814-1823) [AGENT].
- Khác Sicbo, đều nhỏ:
  - mọi lệnh mang thêm `version: 1` (GS:81-85 `executeCommand`) [TỰ ĐỌC] — server bỏ qua;
  - client tự dừng cược khi còn **3 s** tới `nt` của pha 1 (`getTimeStopBetting` nền = 3000, BGT:79-81, 490-495; Sicbo ghi đè 2000)
    [TỰ ĐỌC];
  - đường cược giống Sicbo (`K/r010/BettingState3971.ts:103-160` → BGT:516-543): gấp đôi / cược lại chỉ đổi phỉnh ở client, lệnh vẫn
    mang TỔNG từng cửa [AGENT].
- **Không** có luật client nào cấm cược cả Con lẫn Cái (`K/r003/CompoBet3971.ts:292-299`; `CC/r026/BTCompoBet.ts:232`) [AGENT].

## 5. Khung server gửi

### 5.1 Tên ô trên dây — tên NGẮN (client tự đổi sang tên dài)

`_convertProp(o, dài, ngắn)` chép `o[ngắn]` sang `o[dài]` rồi xoá `o[ngắn]` (BGS:1851-1853) [TỰ ĐỌC]. Kim Tài đổi
(GS:61-79) [TỰ ĐỌC]:
- bảng: `v→version`, `tId→tableId`, `tbd→tbds`, `lbd→lbds`, `cp→cps`, `gwr→gwrs`;
- người: `v→version`, `tId→tbId`, `pbd→pbds`, `gwr→gwrs`, `ttb→ttbam`, `tbr→tbrs`, `pwr→pwrs`.

⇒ server ghi **đúng tên ngắn** như Sicbo (`tbd`, `lbd`, `cp`, `gwr`, `pbd`, `ttb`, `tbr`, `pwr`, `v`, `tId`). Ô không có trong danh
sách đổi thì ghi nguyên tên client đọc (`cr`, `sr`, `keyI`, `feav`, `rh2`, `tam`, `ti`…).

### 5.2 `nlr` (vào bàn) và `mst` (trả `glt`) — GW:50-175 (`makeScriptJoinTable`), GW:302-422 (`makeScriptResume`) [TỰ ĐỌC]

Phong bì như HS §5.1 (khoá `userId` = dòng người, khoá `userInfo.tableId` = dòng bàn, `cId`/`commandId`). Ô client đọc:

| Dòng | Ô | Dùng |
|---|---|---|
| bàn | `gn`, `cs` (`"pha:st:nt"`), `ps`, `cp`, `rob`, `gr`, `er`, `mxa`, `tbd`, `md5`, `feav` | dựng bàn (GW:55-138) |
| bàn | `rh` (chỉ khi `feav` 0) / `rh2` (chỉ khi `feav` 1) | lịch sử cầu trên bàn (GW:57-62; GD:428-434, 487, 764-772) |
| người | `pi`, `pbd`, `ttb` | ví, cược của mình, tổng cược (GW:63-87, 355-362) |
| người, pha 3 | `gwr`, `cr`, `sr`, `key`, `keyI`, `keyR` | hiện bài (GW:153, 192-231) |
| người, pha 4 | `cr`, `gwr`, `key`/`keyI`/`keyR`, `pwr`, `tbr`, `brs`, `ti`, `wam`, `tam`, `prd` | hiện bài + trả thưởng (GW:153-172, 233-281) |

- `feav` (phiên bản backend, số): `1` ⇒ chế độ có MD5 + cầu mini (`rh2`) + chia úp ở pha 0; khác ⇒ chế độ cũ (`rh`, chia ở pha 3,
  không MD5). Client lưu vào DataStore (GD:473, 486-488, 568, 637-644) [TỰ ĐỌC]. §7.
- `initCard` = `cs ∉ {0,"0_v2"}` và `feav == 1` ⇒ vào giữa ván thì hiện 4 lá úp sẵn (GW:113-115; GD:472) [TỰ ĐỌC].
- `mxa` chỉ đọc **lần đầu** (`!this._mxa`, GW:108); về sau qua `_updateDynamicMaxBet` khi chuỗi đổi (GW:344-347, 462-465).

### 5.3 `tsu` — đổi pha (kênh bàn) — GW:424-492 [TỰ ĐỌC]

`{tId, v, gn, cs, cp, tbd, ps, tw?, mxa, gr, md5?, rh?, rh2?}`; `v` tăng ngặt (BGT:209-224, như Sicbo).
- **Pha 0 + `feav` 1:** client chạy `_dealingCardV2` với `duration = (nt − svt)/1000` và `md5` của chính khung (GW:177-190, 457-462;
  SS2:36-41): `duration ≥ 6` (`TOTAL_TIME_DEAL_CARD_IN_INIT`, CFG:179) ⇒ hoạt cảnh chia 4 lá úp 8 s (CFG:118-120) rồi hiện MD5; ngắn
  hơn ⇒ hiện MD5 + 4 lá úp ngay. ⇒ **`md5` phải có trong `tsu` pha 0** (và trong `nlr`/`mst`).
- **Đổi `gn`:** client xoá ván cũ, cập nhật `rh`/`rh2` từ chính khung (GW:465-489).
- Pha > 2 khi `feav` > 0 ⇒ client dùng trạng thái `"3_v2"`/`"4_v2"`; pha 0 + `feav` 1 ⇒ `"0_v2"` (GD:598) [TỰ ĐỌC].

### 5.4 `tbr` — tổng cược cả bàn — BW:15-66 [TỰ ĐỌC]

`{tId, v, gn, tbd, lbd, ps?, psm?, tw?, gr?, er?}` — như HS §5.3 (`lbd` = cược mới theo người, `"a"` cho người không ngồi; `v` không
nhảy quá 1). `gr` + `er` cùng có ⇒ client cập nhật tỷ lệ ngay (BW:58-64).

### 5.5 `cbr` — xác nhận cược (riêng) — như HS §5.4 (BGT:248-283).

### 5.6 `pse` — kết quả (riêng, đầu pha 3) — GW:192-231, 575; SR2:36-118 [TỰ ĐỌC]

`{cs:"3:st:nt", v, gn, cr, gwr, sr?, key, keyI, keyR, pbd?, ttb?, pi?}`.
- Client chỉ hiện khi có **cả** `cr` và `gwr` (GW:203).
- Thời lượng hoạt cảnh = `(nt − svt)/1000`; đủ `TOTAL_TIME_DEAL_CARD_V2[n]` (n = số lá 4/5/6 ⇒ **5 / 8 / 11 s**, CFG:174-178) thì chạy
  trọn (lật từng lá, rút lá 3, hiện điểm); ≥ nửa thì chạy nhanh; ít hơn thì hiện ngay kết quả (SR2:43, 247-262). Chế độ `feav` 0:
  16 / 23 / 29 s (CFG:169-173; SR1:268-284).
- `sr` = các cửa **chắc thắng sớm** (`"4"`, `"5"`, `"4,5"` — Con đôi/Cái đôi, biết ngay sau 2 lá đầu): client sáng ô đó trước khi
  có kết quả (SR2:69, 150-173) — chỉ dựa trên bài **đã gửi trong chính khung này** ⇒ không lộ gì sớm.
- `gc` (lá nặn) được GW:197, 225 chuyển đi nhưng **không trạng thái nào đọc** (SR1/SR2 chỉ đọc `gwrs, cardResult, duration, sureWin,
  dataKey`) ⇒ không gửi. Nút "nặn bài" là tuỳ chọn hiển thị cục bộ (`getSqueeze()` của DataStore, `K/r008/SqueezeButton3971.ts`).

### 5.7 `pfe` — kết thúc ván (riêng, đầu pha 4) — GW:233-281, 577; FS2:58-173 [TỰ ĐỌC]

`{cs:"4:st:nt", v, gn, tId, gwr, ti?, brs, pwr, tbr, prd, wam, tam, key?, keyI?, keyR?}`.
- `gateWins` = `gwr` + `ti` nối `,` (GW:625-634). FS2:103: nếu `gwr` có cửa 3 (Hoà) client tự thêm 1, 2 vào "cửa giữ phỉnh" (phỉnh
  Con/Cái không bị thu — hoàn cược) ⇒ `ti` không bắt buộc; server không gửi `ti` trừ khi trinh sát §8 thấy chỗ đọc khác.
- `pwr` = `"<id>:<thắng/100>[:<hoàn hoà/100>]"` của người khác (client bỏ id của mình); mình: `wam` (thắng) và `tam` (tiền hoàn hoà),
  **xu nguyên** (GW:653-683). Client cộng `tieAmount` vào `wonAmount` khi có thắng; chỉ hoàn ⇒ hiện "hoàn" (FS2:142-163).
- `tbr` = `"<cửa>:<ròng/100>,…"` — phỉnh thắng bay về ô (FS2:108-117) — như Sicbo: **ròng** mỗi cửa thắng.
- `prd` = `"<id>:<cửa>|<gộp/100>;…,…"` — phỉnh từ ô về người (FS2:119-141), như HS §5.6.
- `brs` = `"<cửa>:<tiền/100>:<w|l>,…"` của mình; tiền **0** ⇒ ô hiện "hoàn" (CB:200-218; GW:248-261).
- Client chỉ nhận `pfe` có `gn` đúng và `v` lớn hơn (BGT:358-363).

### 5.8 Khác — `psu`, `mst`, `ep`, `wallet-updated`, `state-pushed`, `chat-message`, `chat-history`, `lg`, `update-token`: như HS §5.7
và §4 (`exTkn`).

## 6. Ngữ pháp ô nén riêng Baccarat

| Ô | Dạng | Nguồn |
|---|---|---|
| **lá bài** | số `0..51` = **chất × 13 + (hạng − 1)**, chất **♥ 0 · ♦ 1 · ♣ 2 · ♠ 3**, hạng A=1 … K=13; `52` = lưng bài. 🔴 KHÁC mã hoá game bài Simms (`(hạng−1)·4 + chất`, ♠0 ♣1 ♦2 ♥3 — `HOP-DONG-CLIENT-TONG-QUAN.md` §4) | skin spine `card_00`=`heart_a`, `card_12`=`heart_k`, `card_13`=`diamond_a`, `card_26`=`club_a`, `card_39`=`spade_a`, `card_51`=`spade_k`, `card_52`=lưng (`cc30-bacc-kimtai-3971/revamp-040823/Animation/3971_anim_nanbai/anim_nanbai.json`); atlas lịch sử `…/UIAssets/3971_AssetPack/Card/cardC5.plist` khung `0.png`…`52.png` cùng thứ tự (ảnh `cardC5.png`); `K/r004/CardItem3971.ts:107-113` (`"card_0"+n`), `K/r000/AssetsManager3971.ts:54-58` [TỰ ĐỌC] |
| `cr` | `"p1;p2[;p3]:<điểm 2 lá>:<điểm cuối>,b1;b2[;b3]:<điểm 2 lá>:<điểm cuối>"` — Con trước, Cái sau | GW:615-651 [TỰ ĐỌC] |
| (thắng) | client tự suy bên thắng từ **điểm cuối** server gửi: Con > Cái ⇒ 1, < ⇒ 2, = ⇒ 3 (GW:647). Client **không** tự tính điểm từ lá, **không** có luật rút lá | GW:647 [TỰ ĐỌC]; grep `_restored_scripts` của bundle |
| `sr` | cửa chắc thắng sớm, nối `,` | SR2:69, 150-173 [TỰ ĐỌC] |
| `gwr` | cửa thắng, nối `,` (Hoà ⇒ có `3`; đôi ⇒ `4`/`5`) | GW:203, 625-634; FS2:103 [TỰ ĐỌC] |
| `brs` | `"<cửa>:<tiền/100>:<w\|l>"`; 0 = hoàn | GW:248-261; CB:200-218 [TỰ ĐỌC] |
| `pwr` | `"<id>:<thắng/100>[:<hoàn/100>]"` | GW:653-683 [TỰ ĐỌC] |
| `wam` / `tam` | xu nguyên (thắng gộp / hoàn hoà) | GW:675-680 [TỰ ĐỌC] |
| `gr` | `"<cửa>\|1:<N>,…"` — ô cược in nguyên chuỗi tỷ lệ, popup luật in `"1 ăn " + N` | DP:57-63; CB:148-175; `CC/r026/BTBetItem.ts:95-97` [TỰ ĐỌC] |
| `mxa` | `"<cửa>:<trần>,…"`, xu; popup luật in tối thiểu (`rob[0]`) và tối đa mỗi cửa | DP:65-71; GW:104, 585-613 [TỰ ĐỌC] |
| `rh2` | `"<rs>\|<Cái đôi>;<Con đôi>,…[-<cửa chuỗi>:<số ván liền>]"`, **mới trước** (client đảo). `rs` 1 Con · 2 Cái · 3 Hoà (số); đôi `"0"` = không, khác `"0"` = có; cửa chuỗi `1` = Con, khác = Cái. Không trần độ dài — cầu mini hiện 6 hàng × 7 cột cuối (Hoà gộp vào cột trước) | GW:685-709 [TỰ ĐỌC]; `K/r006/BigRoadMiniItem3971.ts:72-83`, `ChainResults3971.ts:61-66`, `AnalyticMini3971.ts:49-69`; CFG:270-273 [AGENT] |
| `rh` | (chỉ chế độ `feav` 0) `"<rs>,…"` mới trước; client đảo, giữ 10, bỏ `0`; không có đôi | GW:494-505 [TỰ ĐỌC]; `K/r001/TableHistory3971.ts:22-26, 79-86` [AGENT] |
| **MD5** | `md5 = MD5( key[0 .. keyI] + keyR + key[keyI+1 ..] )` — `keyR` **chèn vào giữa** `key` sau ký tự thứ `keyI` (KHÁC Sicbo: `keyR + keyS + key`). Popup lịch sử gửi chỉ số dưới tên **`keyIndex`** | `K/r002/MD53971.ts:111-126`; MD5v2:238-258 (`_splitStringByIndex(key, keyI + 1)`); PH:421-429 [TỰ ĐỌC] |
| `keyR` | chuỗi kết quả HIỆN cho người chơi trong ô MD5 (`labelKeyResult.string = keyR`). **Không có mẫu live** ⇒ đề xuất ở thiết kế | `K/r002/MD53971.ts:117` [TỰ ĐỌC] |
| `cs`, `gn`, `ps`/`pi`, `tbd`/`pbd`, `rob`, `er`, `idx` | như HS §6 (cùng `PlayerWriter`: `id:tên:avatar:tiền/100:uenv?:rank?`, PW:15-24) | |

## 7. Vòng đời ván, hai "phiên bản backend"

- Trạng thái 0 Start_Table → 1 Betting → 2 End_Betting → 3 Show_Result → 4 Finish → 0 (GS:22-49) [TỰ ĐỌC] — như Sicbo.
- Client chọn trạng thái v2 (`"0_v2"`, `"3_v2"`, `"4_v2"`) theo `feav` (GD:227-234, 598). **Đề xuất server gửi `feav: 1`**: có MD5 (ô
  MD5 chỉ bật khi `feav` 1 — GD:642), cầu mini `rh2` + chuỗi kết quả (PA `chainResultsComp` chỉ khi `feav` 1), ảnh luật bản mới
  (`3971_version_new/content_helpinfo_2.png` có mục "MD5 — minh bạch tuyệt đối"; `PopupHelp3971.setContentHelp`), hoạt cảnh ngắn.
- Mốc client dùng (giây, chế độ v2 — CFG:118-126, 174-189): chia 4 lá úp 8 · lật mỗi lá 1 × 0,8 · rút lá 3 2 × 0,8 · trọn pha 3:
  5 / 8 / 11 (4 / 5 / 6 lá) · trọn pha 4: 7 (hiện tiền thắng ≥ 4, thu bài ≥ 2).
- Ảnh luật: **"Sau khi hết 25 giây thời gian cược, hệ thống sẽ mở bài"** (`…/3971_popup_help_info/content_helpinfo_1.png`) [ẢNH].
- Client đếm ngược pha 1 theo `nt` (`Timer3971`, GD:598-603) và tự dừng cược khi còn 3 s (`fe0030`, BGT:79-81, 490-495) — server vẫn
  tự kiểm giờ khoá.

## 8. REST (gốc `API_URL` = `/cc30/`)

| Lệnh | Tham số | Client đọc | Nguồn |
|---|---|---|---|
| `POST auth/token/login`, `GET config.json` | như HS §2.1 | như HS §2.1 | dùng chung |
| `GET history/getUserHistory` | `gameId=ktrng_3971`, `size=1`, `curPage` | `data.curPage`, `data.totalPage`, `data.resultList[0]` = `{gameNum, timeMilli, items:[{code, value, gain}], result:[{pScore, bScore, pIds:[…], bIds:[…], md5, keyR, key, keyIndex}]}` — 2 hoặc 3 lá mỗi bên; MD5/key chỉ hiện khi `feav` 1 và `md5` khác rỗng | PH:362-430 [TỰ ĐỌC] |
| `GET history/getStatisticBaccarat` | `gameId=ktrng_3971`, `tableId`; 🔴 **KHÔNG có header `Authorization`** (không `includeToken`) ⇒ đường này phải trả lời không cần token (chỉ có kết quả ván, không dữ liệu người) | §8.1 | PA:159-191, 246-252, 297-331 [TỰ ĐỌC]; `CC/r023/BTGameState.ts:1633-1660` [AGENT] |
| `GET history/getLastResult` | — | **client này không gọi** (PA kế thừa `BTPopupItem`, không phải `BTPopupAnalytic`; `ConnectAnalytic3977`, `LastResultPanel3971` là đồ thừa Sicbo, không prefab/scene nào dùng) ⇒ không làm | CFG:244; PA:13, 27 [AGENT] |
| `GET action/3971/getTopWinnersInfo` | `size=100`, `c`, header `Authorization` | `data.winners[]` = `{rank, displayName, winAmount: <số, xu>, avt}`; client đặt dòng **theo `rank`** (1–3 bục, 4–10 danh sách), > 10 bỏ; `avt` rỗng ⇒ ô trống | `CC/r038/BTPopupTopWinner.ts:87-99, 136-153`; `K/r009/PopupTopWinner3971.ts:48-88`; `K/r009/RankItem3971.ts:56-76` [AGENT] |
| `POST action/3971/getTablePlayers` | JSON `{from, pageSize}` (client gửi `from` nhưng lớp nền chỉ đọc `currPage` ⇒ luôn trang 1; `pageSize` 23, rồi 39, 55… khi cuộn) | 🔴 **KHÁC Sicbo:** thân `{data:{totalHits: <số>, players: "id:tên:avatar:tiền/100[:…],…"}}` — client KHÔNG đọc `currPage`/`totalPage`, tự tính số trang `ceil((totalHits − 7)/16)`; bỏ mình và người đang ngồi ghế | PW:56-90 [TỰ ĐỌC]; `K/r007/PopupListUser3971.ts:78-81, 108, 142-145`; `CC/r025/BTDirector.ts:738-752` [AGENT] |
| `jackpothistory/rng` | — | hũ — **không làm** (ảnh luật không nhắc hũ) | CFG:248 |

### 8.1 `getStatisticBaccarat` — thân trả lời

`{"data":{"results":[…], "statistics":[…], "cIdx":<số>, "latestGate":…, "countLatestGate":…}}` — `results` rỗng ⇒ popup báo "Chưa có dữ
liệu Thống Kê" (PA:248) [TỰ ĐỌC].

| Ô | Dạng | Nguồn |
|---|---|---|
| `results[]` | **mới trước** (client `.reverse()` rồi lấy đuôi). Mỗi phần tử `{rs, pair, natr, score}`: `rs` **số** 1 Con · 2 Cái · 3 Hoà (`switch` so nghiêm — chuỗi `"1"` không vẽ gì); `pair` = `"<Cái đôi>;<Con đôi>"` (`"0"` = không; bắt buộc có — client `.split` không kiểm); `natr` = `1` khi thắng tự nhiên (8/9 hai lá); `score` = `"<điểm Cái>;<điểm Con>"` (bắt buộc) | PA:302; `K/r006/DishRoadItem3971.ts:74-88`; `ScoreRoadItem3971.ts:86-112` [TỰ ĐỌC] |
| (dùng bao nhiêu) | bảng hạt 6 × 15 = 90 ván cuối; cầu lớn: xử mọi ván, hiện 29 cột cuối; 4 cầu phụ 6 × 14 cột cuối (cầu mắt to / nhỏ / gián tự suy) ⇒ đề xuất trả **≥ 200 ván** để cầu lớn đủ 29 cột | CFG:262-289; PA:302-346, 431-491 [AGENT] |
| `statistics` | **mảng** `[{tp, cWin, per}]`: `tp` "1".."5" = Con thắng · Cái thắng · Hoà · Con đôi · Cái đôi (so lỏng với tên nút prefab); `cWin` số lần; `per` in nguyên + `"%"` | `K/r006/StatisticAnalytic3971.ts:40-52` [TỰ ĐỌC]; `prefabs/popups/PopupAnalytic3971.prefab:3435-3479` [AGENT] |
| `cIdx` | tổng số ván của thống kê (nhãn "tổng") | `StatisticAnalytic3971.ts:44, 51` [TỰ ĐỌC]; PA:312 |
| `latestGate`, `countLatestGate` | chuỗi kết quả liền nhau đang chạy (cả hai phải "truthy"; chỉ dùng khi `feav` 1): `1` = Con, khác = Cái | PA:504-516 [TỰ ĐỌC]; `ChainResults3971.ts:21, 61-66` [AGENT] |

Popup tự hỏi lại mỗi ván mới (`_updateAnalytis` ⇒ `UPDATE_STATISTIC`, GD:574-575; GW:480-482) [TỰ ĐỌC].

## 9. Luật (từ ảnh luật client — bundle KHÔNG có mã luật)

Nguồn: `cc30-bacc-kimtai-3971/revamp-040823/UIAssets/3971_Popup/3971_popup_help_info/content_helpinfo_1.png` và
`3971_version_new/content_helpinfo_2.png` [ẢNH].

### 9.1 Điểm và thắng thua
- 2–9 theo mặt số; 10, J, Q, K = 0 (ảnh ghi "J, Q, K: tính 10 điểm" và "bỏ hàng chục") ; A = 1. Điểm = tổng mod 10.
- Bên nhiều điểm hơn thắng; bằng điểm ⇒ **Hoà thắng, cược Con/Cái được hoàn tiền**.
- **Đôi:** "2 lá đầu của Con hoặc Cái là đôi (2 lá giống điểm nhau)" ⇒ thắng Con đôi / Cái đôi. 🔴 **Mơ hồ**: "giống điểm" — theo nghĩa
  đen thì 10+K (cùng 0 điểm) cũng là đôi; luật Baccarat chuẩn và bản livestream 316 của chính client tính đôi theo **cùng hạng**
  (`baccarat-livestream/…/r000/BaccLiveStreamUtils.ts:55-65` [AGENT]). ⇒ hỏi chủ dự án (THIET-KE §10).

### 9.2 Thứ tự chia và lá thứ 3
- Chia (1) Con → (2) Cái → (3) Con → (4) Cái.
- Con hoặc Cái 8/9 điểm với 2 lá đầu ⇒ **thắng tự nhiên**, không ai rút thêm.
- **Con:** 0–5 phải rút · 6–7 không rút · 8–9 thắng tự nhiên.
- **Cái:** nếu Con không rút (6/7) thì Cái 0–5 rút, 6–7 không rút. Nếu Con đã rút lá 3:
  | Điểm 2 lá của Cái | Rút khi lá 3 của Con là |
  |---|---|
  | 0, 1, 2 | luôn rút |
  | 3 | khác 8 |
  | 4 | 2–7 |
  | 5 | 4–7 |
  | 6 | 6–7 |
  | 7, 8, 9 | không rút |
  ("lá 3 của Con" tính theo **điểm**: 10/J/Q/K = 0 ⇒ thuộc nhóm "khác 8", không thuộc 2–7.)
- Đây là luật Punto Banco chuẩn. [TÍNH] 8 bộ bài, xáo mới mỗi ván: Con thắng 44,6247 %, Cái 45,8597 %, Hoà 9,5156 %, Con đôi =
  Cái đôi = 7,4699 % (= 31/415, theo cùng hạng).

### 9.3 Khác trong ảnh
- "Khi cược thất bại, tiền cược sẽ được trả lại cho người chơi."
- Bảng tỷ lệ và bảng tối thiểu / tối đa trong ảnh **để trống** — client điền từ `gr`, `mxa`, `rob` (DP:50-71) ⇒ **tỷ lệ là quyết định
  của server**, không có số trong client cho bản này (§10).
- MD5: "Nhà cái sẽ chia bài ở đầu phiên cược. Mã MD5 xuất hiện chứa kết quả không thể thay đổi … Sau khi có kết quả sẽ xuất hiện mã KEY".

### 9.4 Kịch bản tính
Liệt kê chính xác mọi chuỗi rút (13 hạng, đếm lá còn lại, không hoàn lại, phân số — ~5 s bằng Python lúc lập hợp đồng); sẽ thành test
ghim phân số trong `Games.Baccarat` (THIET-KE §6), là nguồn sự thật của các con số trên.

## 10. Cửa, tỷ lệ, trần

| Cửa (`type`) | Tên ô (prefab) | Tỷ lệ trong client bản này |
|---|---|---|
| 1 | `Player` (Con) | không có — từ `gr` |
| 2 | `Banker` (Cái) | không có |
| 3 | `Tie` (Hoà) | không có |
| 4 | `PlayerPair` (Con đôi) | không có |
| 5 | `BankerPair` (Cái đôi) | không có |

CFG:55-61, 234-240 [TỰ ĐỌC]. Tham chiếu tỷ lệ của **chính client này** ở các bản khác (cùng kiểu "1:N" = trả N lần **gồm vốn**, như Sicbo
— `backend/src/Games.Sicbo/Paytable.cs:3-7`):
- bản 316: Cái 1.95, Con 2, Hoà 9, Đôi 13 — ghi cứng (`baccarat-livestream/…/r000/BaccLiveStreamController.ts:1199-1214` [AGENT]);
- bản C5 324: `ENTRIES_RATIO {player:2, banker:1.95, tie:10, player_pair:13, banker_pair:13}` (`c5_baccaratlivestream/…/r001/C5BCRL_Define.ts:198-204` [AGENT]);
- bản 328 (ảnh luật): Con 1:2, Cái 1:1.95, Hoà 1:9, Đôi 1:12 [AGENT].
Đề xuất cho Kim Tài: THIET-KE §4.1 + §10.

## 11. Đừng nhầm

- Bốn bản còn lại (324/328/316/504) là giao thức khác hẳn — Phụ lục A. Không dùng `gr`/`cr` cho chúng.
- Mã hoá lá Kim Tài ≠ mã hoá lá game bài Simms ≠ bản 316 (`floor(id/13)`: ♠0 ♣1 ♦2 ♥3 [AGENT]) ≠ C5 (`s<chất>v<hạng>` [AGENT]).
- Hũ (`ANIM_HIGHLIGHT_JACKPOT`, `JP_HISTORY`, chữ "Chúc mừng … đã trúng" trong `R3971L.scene`): client có, ảnh luật không nhắc ⇒ không gửi.
- `TYPE_RESULT {3:"TÀI",4:"XỈU",11:"BÃO"}` trong CFG:72-76 là đồ thừa chép từ Sicbo — không dùng cho Baccarat.


## 12. Đính chính khi cài (2026-10-29 — đọc lại mã client lúc viết khung, `Platform.Protocol/Baccarat/BaccaratFrames.cs`)

Mã nguồn thắng; các mục trên giữ nguyên chữ, đọc kèm mục này:
- 🔴 **Vào bàn ở pha 4 mà hàng người không có `cr` ⇒ client ném lỗi**: GW:153-170 luôn gọi `_showCardResult`, GD:737-750 đọc
  `cardResult.playerResult` không kiểm. ⇒ ván **huỷ-hoàn không bao giờ được kể ở pha 3/4**: server giữ nó ở pha 2 (khoá) tới khi ván sau
  mở (`BaccaratNarration.Shown`) — khác Sicbo (kể ván huỷ là "pha 4 không kết quả"). Bộ dựng khung từ chối bàn pha 3/4 đi với hàng
  không kết quả và ngược lại.
- `keyI` (khung) và `keyIndex` (lịch sử) phải là **số** JSON: client tính `keyI + 1` (MD53971.ts:100-103; PH:427, 499) — chuỗi `"5"` thành `"51"`.
- `pwr` phải có **cả dòng của chính người nhận** khi người đó có cược: client chỉ dựng dòng của mình (`+wam`, chữ "hoàn", hoạt cảnh nhà
  cái) khi `pwr` khác rỗng (GW:655, 675-680; FS2:192-210) — §5.7 ghi "người khác" là thiếu.
- Tiền **hoàn khi Hoà phải có trong `prd`**: FS2:123 xoá mọi phỉnh trên bàn trước khi bay phỉnh `prd` — phần hoàn Con/Cái thiếu ở `prd`
  sẽ biến mất thay vì bay về người.
- `feav` chỉ được đọc ở bàn của `nlr`/`mst` (GW:110, 342), không ở `tsu` (GW:424-492) ⇒ chỉ gửi ở đó.
- `winAmount` của top thắng phải là **số**, không thì client in "..." (RankItem3971.ts:61).
- Các dòng [AGENT] còn lại đã đọc lại và đúng: thứ tự đôi `rh2` "Cái;Con", `"0"` = không (BigRoadMiniItem3971.ts:72-83); cửa chuỗi `== 1`
  là Con (ChainResults3971.ts:57-66); `tp` "1".."5" (PopupAnalytic3971.prefab:3435-3479); thiếu một cửa trong `mxa` ⇒ "Cannot found
  BettingGate" (bt-betting-gate-manager.ts:51-52); `getTablePlayers` đọc `data.data.totalHits/players` (PW:68-89).
- Lựa chọn của server (client không quy định, test ghim): chuỗi kết quả bỏ qua Hoà (không đếm, không cắt); không có chuỗi thì
  `latestGate`/`countLatestGate` = 0/0; `per` là số làm tròn nửa lên 2 chữ số; `brs` chỉ liệt kê ô có trả (dạng Sicbo); không gửi `er`,
  `bam`, `ti`, `gc`.

---

## Phụ lục A — các bản khác (chưa làm; tóm tắt trinh sát [AGENT] 2026-10-28)

### A.1 C5 — 324 Livestream, 328 Long Bảo
- Khởi động: `GET CONFIG_URL` (thân base64) → khoá `c5_bacclive_ws_url`, `c5_bacclive_chat_ws_url`, `c5_bacclive_stream_token_api_url`,
  `entries_ratio`… (328: `c5_bacclivelongbao_*`) → `id?command=loginAccessToken` → `SPORT_DOMAIN?command=get-token` (`agentToken`)
  (`c5_baccaratlivestream/…/r001/C5_Initor.ts:32-78`). Mọi URL mặc định rỗng trong `endpoints.json`.
- Socket game: `WS?token=<agentToken>&tableId=77778&gameId=bacca_77778` (328: 77779), JSON `{code, tableId, gameId?}`, không LogIn, không
  ping — client tự nối lại nếu 6 s không có khung (server phải đẩy đều). Lệnh lên 200 BET `{bets:[{type, amount}]}`, 201 TIP, 211, 216,
  219/220; xuống 100 SUBSCRIBE_INFO, 101 UPDATE_BET_INFO (`timer`, `state` chuỗi `betting/locked/showResults/…`, `cards{P,B}`), 103, 104
  FINISH, 106, 111, 114, 116, 117/118, 406. Chat là WebSocket thứ hai (`FRONT_*`/`BACK_*`).
- Lá: chuỗi `s<chất>v<hạng>`, chất 1♠ 2♥ 3♦ 4♣. Cửa chuỗi: `banker, player, tie, banker_pair, player_pair` (+328: `player_dragon,
  banker_dragon, either_pair, perfect_pair`, hệ số ngẫu nhiên `multipliers`). Trần 500 tr/cửa kiểm ở client. Phỉnh từ 10K.
- Bài và điểm chỉ hiện trong **WebView video**; không có video thì vẫn cược/trả được nhưng không thấy lá.
- ⇒ Cần một **cổng C5** mới (dùng chung cho cả họ C5: Bầu Cua live 323, Rồng Hổ 320, Xóc Đĩa 321, Sicbo 322…).

### A.2 Livestream — 316, 504 (sảnh đang TẮT)
- `livestreamConfigs.baccarat_livestream_ws_url` (+ token), phong bì mảng `[6,"Livestream","BaccaratLivestreamPlugin",{cmd}]`, LogIn tên +
  mật khẩu, ping `[7,…]`; cmd 1950–1972 (`baccarat-livestream/…/r000/BaccLiveStreamNetworkController.ts:31-55`).
- Cửa chuỗi `BANKER, PLAYER, TIE, DOUBLE_BANKER, DOUBLE_PLAYER`; lá `0..51` với `floor(id/13)`: ♠0 ♣1 ♦2 ♥3; client TỰ tính điểm và bên
  thắng cho lịch sử (`BaccLiveStreamUtils.ts:25-65`); không có luật rút lá.
- Bài trong ván chỉ hiện trong WebView video; có cảnh "người chia" và "máy slot" (mở theo tên đăng nhập `dealer_sun_bacc*`).
