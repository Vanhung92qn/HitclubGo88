# Hợp đồng dây — Roulette (họ game) · bản "3D" (gid 427, bundle `cc30-roulette-3D-3959`)

> 🗄️ **[LƯU-TRỮ — Roulette 3D 427 bỏ ở gói 2E, 2026-12-17; dây cc30 của nó không còn.]** Giữ vì `../THIET-KE-HU.md` dẫn về
> đây cho dây hũ của Roulette (§9) và số dư trong khung trả tiền, và vì thiết kế lưu trữ cùng chỗ (`THIET-KE-ROULETTE.md`) dựa vào nó.

Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-01** (cùng `THIET-KE-ROULETTE.md` §10); hợp đồng dây client của họ Roulette, đọc từ mã client.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client). Ký hiệu:
- **[TỰ ĐỌC]** — người lập tự mở dòng đó ngày 2026-11-01. Không ghi nhãn nghĩa là [TỰ ĐỌC];
- **[ẢNH]** — đọc từ ảnh luật trong bundle;
- **[CẦN ĐỌC]** — mượn từ hợp đồng Sicbo/Baccarat, phải tự đọc lại trước khi cài phần dựa vào nó;
- **[ĐỀ XUẤT]** — client không quy định, server chọn.

Chưa bắt khung bản live nào ⇒ mọi tham số game (thời lượng, trần, tỷ lệ) là đề xuất ở thiết kế, không phải số đo.

**Viết tắt** (gốc `Client/assets/`; `R/` = `cc30-roulette-3D-3959/_restored_scripts/`, `CC/` = `cc-common/_restored_scripts/`):

| Viết tắt | Tệp | | Viết tắt | Tệp |
|---|---|---|---|---|
| CFG / DEF | `R/r000/Config3959.ts` / `GameDefine3959.ts` | | BGS / BGT | `CC/r023/BTGameState.ts` / `BTGameStateTable.ts` |
| GS / GW | `R/r000/GameState3959.ts` / `GameWriter3959.ts` | | GBM | `CC/r023/bt-betting-gate-manager.ts` |
| BW / PW | `R/r000/BetWriter3959.ts` / `PlayerWriter3959.ts` | | BPW | `CC/r025/BTPlayerWriter.ts` |
| DR / GD | `R/r000/Director3959.ts` / `R/r012/GameDirector3959.ts` | | CB | `R/r002/CompoBet3959.ts` |
| FS / BS | `R/r012/FinishState3959.ts` / `BettingState3959.ts` | | TM | `R/r000/TableManager3959.ts` |
| PA / PAM | `R/r007/PopupAnalytic3959.ts` / `PopupAnalyticMini3959.ts` | | HC / NA / CA | `R/r007/HotColdAnalytic3959.ts` / `NumberAnalytic3959.ts` / `ConnectAnalytic3959.ts` |
| PH / HI / RI | `R/r009/PopupHistory3959.ts` / `HistoryItem3959.ts` / `ResultItem3959.ts` | | JH / IJ / UJ | `R/r010/PopupJackpotHistory3959.ts` / `ItemJpHistory3959.ts` / `UserInfosJp3959.ts` |
| HS / HB | `docs/HOP-DONG-SICBO.md` / `docs/HOP-DONG-BACCARAT.md` | | | |

## Mục lục
1. Bản đồ và mở game · 2. Vận chuyển · 3. Lệnh client gửi · 4. Khung server gửi · 5. Ngữ pháp ô và 🔴 đơn vị tiền · 6. Vòng đời, thời lượng ·
7. REST · 8. Bánh xe và cửa · 9. Hũ Thần Tài · 10. Giống và khác Baccarat · 11. Đừng nhầm

---

## 1. Bản đồ và mở game

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| gid → bundle | 427 `ROULLET` → `cc30-roulette-3D-3959`, scene `R3959L` | `base/_restored_scripts/r000/Define.ts:46, 414, 558-562`; `r000/GameInfo.ts:164-165` |
| Sảnh | đã bật: `{"gameID": 427, "prefabName": "data/prefabs/ico_roullet3d", …, "isEnable": true}` | `deploy/client/available-games.json:52` |
| Bản khác cùng họ | 435 `C5_ROULLET` → bundle `c5-roullet`, giao thức C5, làm sau | `Define.ts:86, 423, 890-893`; `GameInfo.ts:200-201` |
| Mã dịch vụ trên dây | `"3959"` (khác gid) | CFG:43 |
| Bàn | 7 ghế | CFG:79 |
| Cấu hình từ xa | dùng chung mọi bundle cc30 (`/cc30/config.json`) | HB §2, HS §1 |
| Bản build | `Client/build/web-mobile/assets/cc30-roulette-3D-3959/` có sẵn trên máy viết code | đã `ls`; **chưa từng chạy với server** |

⇒ Không thấy cần vá client để kết nối. Bundle 3D (`.glb`, `resources/db2.txt` đường bay bóng) chưa chạy lần nào: bước đầu của thiết kế phải chạy thử thật.

## 2. Vận chuyển

Y hệt HS §3 (engine.io v3, `socket-info`/`sId`, khoá XOR, `q52` lên, `"2"`/`"1"` xuống, ack, `eid`/`id` duy nhất, kênh `presence-*`): cùng thư viện
`game-network`. Khác duy nhất: `serviceId`, `chatServiceId`, tiền tố kênh là `"3959"`. `GameState3959` kế thừa `BTGameStateTable` (GS:18, 344) — cùng máy lệnh, hàng đợi, Panic_Mode.

## 3. Lệnh client gửi

Cùng bảng HS §4 (`client-join-game-request`, `glt`, `client-leave-table-request`, `get-chat-history`, `chat-message`, `client-state-request`), thay `serviceId:"3959"`. Riêng:

### 3.1 `client-betting-request` — GS:149-192 (ghi đè BGT:516-566)

`{serviceId, bettingDetails:[{type:<cửa>, betAmount:<xu>}], reqType, token, gn, idx, remains?, commandId}`
- 🔴 Ngữ nghĩa `betAmount` = **TỔNG** của người chơi trên cửa, `idx`/`remains` như HS §4 (GBM:215-224).
- `reqType` = `e ? e+1 : 1`, `e` là hệ số nhấn nút (1 cược lại, 2 gấp đôi, 3 kéo-rải; BS:191-192, 245, 249) (GS:155). Tên ô khác Baccarat (`type`); server **bỏ qua**, không có nghĩa tiền.
- Cược bảng phụ (Zero / Voisins / Orphelins / Tiers) **không phải cửa riêng**: client bung thành nhiều cửa đơn cùng một phỉnh (BS:197-212; DEF:28) ⇒ server chỉ thấy cửa 1..37.
- Client tự dừng cược khi còn **5 s** tới `nt` của pha 1 (`getTimeStopBetting`, GS:95-97; Baccarat 3 s, Sicbo 2 s); `fe0030` là lỗi cục bộ. Server vẫn tự kiểm giờ khoá.

### 3.2 🔴 `cancel-bet` — huỷ cược (KHÔNG có ở Baccarat, Sicbo)

`{serviceId, token, gn, commandId}` (GS:193-232). Client chỉ gửi khi:
- đang pha cược và còn hơn 5 s tới `nt` (`TIME_DISABLE_BTN_CANCEL_BET`, DEF:1062; GS:198; nút cũng tắt lúc còn ≤ 5 s: `R/r005/Timer3959.ts:62-68`);
- có cược (`canCancelBet`, BW:49-51) và **mọi cược đã xác nhận, không có lô đang lỗi** (`canActionCancelBet`, BW:53-55; BS:252-255).

Lệnh **không nêu cửa**: huỷ TOÀN BỘ cược của người đó trong ván. Trả lời:
- Thành công: `cbs` riêng (§4.5).
- Thất bại: `ep` với `code:"0049"` (`ERROR_CANCEL_BET_FAIL`, CFG:47-50) ⇒ toast "Huỷ cược thất bại" (CFG:57; DR:292-298), mở lại nút (BS:357).
- Người chơi không còn gì để huỷ: `ep` với `code:"0039"` [ĐỀ XUẤT]. Tiền đã về từ trước (mất `cbs`, hoặc tab khác). `0039` xoá lệnh chờ của client, không toast (GS:260-266; client không gán nghĩa nào khác cho mã này ở khung `ep`). Nếu trả `0049` thì client giữ lệnh chờ, lần nối lại sau trong ván sẽ huỷ luôn các cược đặt sau đó.
- Không có `cbs`/`ep` trong 3 s ⇒ Panic_Mode, client gửi `glt` (GS:211-220).

Sau khi huỷ, client **được cược lại trong cùng ván**: tổng từng cửa tính lại từ 0 (GS:245 `bettingGateManager.reset()`), `idx` vẫn tăng tiếp.

Gửi lại: nối lại giữa pha cược mà lệnh huỷ chưa có trả lời ⇒ client gửi lại lệnh huỷ với **commandId mới** (`onEnterBetting` → `resendCancelBet`, GS:255-259). `"0039"` xoá lệnh chờ (GS:260-266); `"0049"` thì không.

## 4. Khung server gửi

Tên ô trên dây là tên NGẮN; client đổi sang tên dài bằng `_convertProp(o, dài, ngắn)` chỉ khi có ô ngắn (BGS:1851-1853). Roulette đổi (GS:72-94):
- bảng: `v→version`, `tId→tableId`, `tbd→tbds`, `lbd→lbds`, `cp→cps`, `gwr→gwrs`, `pss→ps`, `psm→psms`;
- người: `v→version`, `tId→tbId`, `pbd→pbds`, `gwr→gwrs`, `ttb→ttbam`, `tbr→tbrs`, `pwr→pwrs`, `pss→ps`, `psm→psms`.

⇒ Server ghi tên ngắn như Baccarat (`tbd`, `lbd`, `cp`, `gwr`, `pbd`, `ttb`, `tbr`, `pwr`, `v`, `tId`). `ps` và `psm` ghi nguyên (ô `pss`/`psms` vắng thì không đổi gì). Bảng thêm `pss`/`psms` so với Baccarat chỉ là tên phụ.

### 4.1 `nlr` (vào bàn) và `mst` (trả `glt`) — GW:67-168, GW:247-352

Phong bì như HS §5.1 (khoá `userId` = dòng người, khoá `userInfo.tableId` = dòng bàn, `cId`/`commandId`; `mst` ghi cả hai ô commandId, HS §5.7).

| Dòng | Ô | Nghĩa | Nguồn |
|---|---|---|---|
| bàn | `gn`, `cs`, `ps`, `cp`, `tbd` | như Baccarat | GW:73-92, 152-157 |
| bàn | 🔴 **`gg`** | thay `mxa`+`gr`: tỷ lệ + trần theo NHÓM cửa (§5). **Thiếu ở lần đầu ⇒ client không dựng được cửa, không cược được** | GS:108-125, 300-304; GW:82-83 |
| bàn | `rob` | phỉnh, đơn vị nghìn xu (§5) | GW:85-89 |
| bàn | `hc` | số nóng / lạnh tô trên bàn cược | GW:117-119; CB:469-490 |
| bàn | `rh` | lịch sử kết quả trên thanh (14 ô) | GW:121-122; scene `listPos` 14 con |
| bàn | `lhr` | số của ván trước: bóng nằm sẵn trong ô lúc vào bàn. Gửi **chuỗi** (`"0"` truthy; client `x && Number(x)`) | GW:129-131; GD:533 |
| bàn | `ja` | tiền hũ, xu | GW:124-125 |
| bàn | `mc` | số dư tối thiểu để chat, nghìn xu | GW:126-128; `R/r000/DataStore3959.ts:75-80` |
| người | `pi`, `pbd`, `ttb`, `idx` | như Sicbo (`idx` "cur:last", HS §5.1) | GW:74-77, 95-100; BGT:662-680 |
| người, chỉ `mst` | `wcb` | đang chờ huỷ cược. **Server không gửi** (§4.5) | GW:321-322 |
| người, **pha 4** | `cs`, `dr`, `gwr`, `pwr`, `pbr`, `tbr`, `prd`, `wam`, `mn`, `ja`, `jpw`, `jaw`, `jp`, `nw` | kết quả, như `pfe`. 🔴 **Phải có `dr` và `cs`**: không `dr` ⇒ `_renderBallResult(null)` (FS:118-136); không `cs` ⇒ `duration` NaN (GW:210) | GW:165, 170-228, 350 |

Vào bàn: `GW:80` đọc tổng người chơi ở `cps`; `gg`, `rob` đọc mỗi lần `nlr` nhưng `GATE_IDS`/trần cửa chỉ dựng **lần đầu** (GS:108).

### 4.2 `tsu` — đổi pha (kênh bàn) — GW:354-406

`{tId, v, gn, cs, cp, tbd, ps, gg?, ja?, hc?, rh?}`; `v` tăng ngặt (BGT:209-224, như Sicbo).
- `gn` đổi hoặc `cs` lùi ⇒ client xoá ván cũ (GW:359-365).
- Chỉ pha 0 client đọc `hc`, `rh`, xếp lại ghế và làm mới danh sách (GW:389-399) ⇒ gửi `hc` + `rh` ở `tsu` pha 0 mỗi ván.
- `gg` có mặt thì cập nhật bảng tỷ lệ popup luật (GW:384, 487-497).
- 🔴 **Không bao giờ gửi `cs:3`**: `TIMELINE_OF_STATE[3]` không tồn tại (GS:39-62) ⇒ `.fsmState` của `undefined` ném lỗi (BGT:108, 629).

### 4.3 `tbr` — tổng cược cả bàn — BW:84-127

`{tId, v, gn, tbd, lbd, ps?, psm?, ja?}` — như HS §5.3 (`lbd` = cược mới theo người, `"a"` cho người không ngồi; `v` không nhảy quá 1).
- Đơn vị `tbd`, `lbd` là **nghìn xu**, `psm` là **trăm xu** (§5).
- 🔴 Sau một lần huỷ, `tbd` phải ghi cả **cửa về 0** (`"39:0"`): `updateTableBettingBoxes` chỉ gán các cửa có mặt (BW:234-247).
- `ja` có mặt ⇒ đồng hồ hũ nhảy (BW:95-97).

### 4.4 `cbr` — xác nhận cược (riêng) — như HS §5.4 (BGT:248-283), `pbd` nghìn xu (GS:135-148).

### 4.5 🔴 `cbs` — xác nhận huỷ cược (riêng) — GS:233-247, BW:176-206

`{v, gn, cbd, ttb, cId, commandId}`, người chơi không ô `pbd`.
- `gn` phải là ván đang chạy, `v` tăng so với bản đang giữ (GS:239-243); `cId`/`commandId` phải **đúng** lệnh huỷ đang chờ, không thì Panic_Mode (GS:245).
- `cbd` = `"<cửa>:<nghìn xu>,…"` mọi cửa vừa huỷ. 🔴 **Bắt buộc khác rỗng**: `i.forEach` trên `null` ném lỗi (BW:181, 188) ⇒ không có gì để huỷ thì trả `0049`, không trả `cbs` rỗng.
- `ttb` = tổng cược còn lại (0): `null != n` ⇒ cập nhật nhãn (BW:184-187).
- Client trả phỉnh về người chơi, cộng tiền khi ví về (BS:393-415; DR:234-242).
- `wcb`: client coi "đang chờ huỷ" khi nối lại giữa chừng (GW:321-322). Server xử lý huỷ gọn trong một giao dịch ⇒ **không gửi** [ĐỀ XUẤT]; `mst` đọc từ DB nói đúng sự thật ở mọi thời điểm (GW:303-320 nhận cả trường hợp `pbd` đã mất).

### 4.6 Không có `pse`: `pfe` mang kết quả — GW:170-228, 447-485; FS:82-141

🔴 **Khác Baccarat, Sicbo.** Không có pha 3, kết quả ra **một lần** trong `pfe` riêng, đầu pha 4:

`{cs:"4:st:nt", v, gn, tId, dr, gwr, pwr, pbr, tbr, prd, wam, mn?, ja?, jpw?, jaw?, jp?, nw?}`

| Ô | Dạng | Nguồn |
|---|---|---|
| `dr` | số 0..36 viên bi về (số, không phải id cửa). Client quay bánh xe tới ô đó: thời lượng lấy từ `nt − svt` | GW:172, 192; FS:82-141; TM:113-130 |
| `gwr` | mọi cửa thắng nối `,` (id cửa, §8). Cửa thua client tự suy từ `MapGateInfo` | GW:188-190, 714-721 |
| `pbr` | của mình: `"<cửa>:<GỘP nghìn xu>,…"` chỉ cửa thắng. Client tính ròng = gộp − cược trên cửa | GW:194, 627-641 |
| `tbr` | cả bàn: `"<cửa>:<RÒNG nghìn xu>,…"` (phỉnh thắng bay về ô); client tách phần của mình theo `pbr` | GW:196-198, 643-667; FS:459-480 |
| `prd` | `"<id>:<cửa>\|<GỘP nghìn xu>;…,a:…"` (phỉnh từ ô về người); `a` = nhóm không ngồi; id không có trong `mapPlayerById` ⇒ nhóm | GW:202, 669-691; FS:482-507 |
| `pwr` | `"<id>:<GỘP nghìn xu>,…"` số thắng cạnh ghế; id của mình bị bỏ; `a` không vẽ gì (`showWonAmountFor` bỏ qua khi `player` rỗng) | GW:204, 693-712; `R/r003/PlayerManager3959.ts:82-90` |
| `wam` | tiền thắng GỘP của mình, **xu nguyên** | GW:199-200; FS:378-389 |
| `mn` | ví sau quyết toán, xu: có thì client hiện `mn − wam − jpw` trước khi cộng thưởng | GW:230-245 |
| `jp`, `jpw`, `jaw`, `ja`, `nw` | hũ (§9); vắng là không có | GW:178-184, 206, 571-602 |

- Client chỉ nhận `pfe` có `gn` đúng và `v` lớn hơn (BGT:358-363).
- Không gửi `brs`, `tam`, `ti`, `cr`, `sr`, `key*`, `md5`, `feav`, `rh2`, `er`, `mxa`, `gr`: Roulette không đọc ô nào trong số này. MD5: client không có (chỉ có dòng import trong `Declaration3959.ts:71`).
- 🔴 **Ván huỷ-hoàn không kể ở pha 4**: không có `dr` thì client quay tới ô rác. Giữ ở pha 2 tới khi ván sau mở, cùng cách Baccarat (HB §12).
- 🔴 `tbr` trong khung này là tiền ròng, còn `tbr` là tên SỰ KIỆN ở §4.3: hai thứ khác nhau, như Sicbo.

### 4.7 Khác — `psu`, `ep`, `wallet-updated`, `state-pushed`, `chat-message`, `chat-history`, `lg`, `update-token`

Như HS §5.7 và §4. `ep` cho lệnh cược: mã `0031 W2001 W2004 W2008 W2408 W2500 W29999 0101` (BGT:295-297). Câu chat gợi ý riêng Roulette (CFG:89).

## 5. Ngữ pháp ô và 🔴 đơn vị tiền

🔴 **Khác toàn bộ game cc30 đang chạy.** Sicbo, Baccarat dùng xu/100 cho tiền bàn; Roulette ghi đè bộ đọc (`Multiplication`, DEF:56-59):

| Ô | Đơn vị trên dây | Nguồn |
|---|---|---|
| `tbd`, `pbd`, `lbd`, `cbd`, `pbr`, `tbr` (ở `pfe`), `prd`, `pwr` | **xu / 1.000** | BW:108, 134; GS:139; GW:632, 648, 679, 700 |
| `rob` | **xu / 1.000** (`"1,5,10,…"` = 1K, 5K, 10K…) | GW:87 |
| `mc` | **xu / 1.000** | GW:128 |
| `gg` (ô trần) | **xu / 1.000.000** | GS:119; GW:534, 548 |
| `ps`, `pi`, `psm` | xu / 100, như Sicbo | PW:29; BW:164 (mặc định `e = 100`) |
| `wam`, `mn`, `ttb`, `ja`, `jpw`, `jaw`, `jp` | xu nguyên | GW:200, 236, 240; GD:501-503 |

⇒ Mọi số tiền cược phải là **bội 1.000 xu**: `Number("0.3") * 1000` không `safeRound` ở BW:134 ⇒ số lẻ sẽ sai.

| Ô | Dạng | Nguồn |
|---|---|---|
| `gg` | `"<nhóm>:<tỷ lệ>:<trần triệu>,…"` đủ 10 nhóm, **đúng thứ tự 1..10** (client lấy `l[gr − 1]`). Popup luật in `"1:" + tỷ lệ` | GS:115-119; GW:527-553; `R/r008/DynamicPayout3959.ts`, `HelpItem3959.ts:34-40` |
| `hc` | `"<nóng>:<nóng>:…,<lạnh>:<lạnh>:…"`, mỗi phần là **số** 0..36 (client +1 ra id cửa) | GW:555-569; CB:472-486 |
| `rh` | `"<số>:<bonusType>:<isWinJackpot>,…"`, **mới trước** (ô đầu sáng lên); hai ô sau `0` khi không hũ | GW:513-525; `R/r000/TableHistory3959.ts:61-77`; `TableHistoryItem3959.ts:108-125` |
| `ps` / `pi` | `id:tên:avatar:tiền:uenv?:rank?` | PW:23-32; BGT:682-689 |
| `cs`, `gn`, `idx`, `tbd`, `lbd` | như HS §6 (`gn` = `"#<số>"`: client `gn.slice(1)` ở REST, GS:292-295) | |

## 6. Vòng đời, thời lượng

Bốn trạng thái: **0 Start_Table → 1 Betting → 2 End_Betting → 4 Finish → 0** (GS:39-62; DEF:60-64). Client chờ khung đổi pha trong `nt − svt + 1000` ms, không thì Panic_Mode (BGT:625-646).

Không có số nào cho pha 0, 1, 2 trong client. Pha 4 quyết định có chạy trọn hoạt cảnh không (`duration = nt − svt`, FS:96-127; `TIME_FINISH`, CFG:191-214):

| Trường hợp | Ngưỡng `duration` để chạy trọn (client so) | Tổng hành động thật |
|---|---|---|
| Không Thần Tài, mình không thắng | 22,75 s (15,25 + 1,5 + 4 + 2) | 15 + 0,25 + 1,5 + 0,25 + 1 + 1 + 4 + 2 = **25 s** |
| Không Thần Tài, mình thắng | 25,75 s (+3 `DELAY_ZOOM_IN_CAMERA`) | **28 s** |
| Có `nw`, mình không thắng hũ | 26,75 s (3 + 15,25 + 2,5 + 4 + 2) | thêm 3 + 1 = **29 s** (32 s nếu thắng cửa) |
| Có `nw`, mình thắng hũ (`jpw`) | 33,75 s (thêm 7 `SHOW_BIG_WIN`) | **36 s** |

Ngắn hơn ngưỡng ⇒ client bỏ hoạt cảnh bi lăn (`r >= M`, `r >= E`, FS:127). Các hành động chạy lần lượt (FS:159-178, 267-292).

Phụ: pha 1 bật `_delayChangeCamera` 5 s (BS:454-464), pha 0 có thể chạy icon Thần Tài trang trí 40 % **do client tự rút** (GD:800-816, không liên quan hũ).

## 7. REST (gốc `API_URL` = `/cc30/`)

Token: `Authorization` thô khi `includeToken` (GS:290-292). Mọi lần gọi có `includeGn` nhận thêm `gn` (bỏ `#`) khi đang không ở pha 0 (GS:292-295); server bỏ qua.

| Lệnh | Tham số | Client đọc | Nguồn |
|---|---|---|---|
| `POST auth/token/login`, `GET config.json` | như HS §2.1 | | dùng chung |
| `GET history/getUserHistory` | `gameId=ktrng_3959`, `size=1`, `curPage`, token | §7.1 | PH:175-202, 229-250 |
| 🔴 `GET history/getStatisticHistoryFull` | `gameId=ktrng_3959`, `tableId`, `sizes=50-100-150`, `latestSize=100`; **KHÔNG token** (không `includeToken`) | §7.2 | CFG:150, 157-160; PA:135-155; PAM:159-178 |
| `GET history/getLastResult` | — | khai ở CFG:151 nhưng không popup nào của bundle gọi: chỉ phát sự kiện `UPDATE_LAST_RESULT` không ai nghe (`grep`, GD:562-565) ⇒ cổng chung trả rỗng | |
| `GET action/3959/getTopWinnersInfo` | `size=100`, token | `{data:{winners:[{rank,displayName,winAmount:<số>,avt,isCU?}]}}`; rank ≤ 3 bục, 4..10 danh sách | `R/r011/PopupTopWinner3959.ts:82-93, 139-152`; `CC/r038/BTPopupTopWinner.ts:48-56` |
| `POST action/3959/getTablePlayers` | JSON `{currPage, pageSize:15}`, token | 🔴 **dạng Sicbo, KHÁC Kim Tài**: `{data:{currPage,totalPage,players:"id:tên:avatar:tiền/100:,…"}}` | BGS:1744-1762; BPW:140-162; `R/r011/PopupListUser3959.ts:126-147`; PW:50-57 |
| `GET jackpothistory/rng` | `serviceId=ktrng_3959`, `from`, `size=5`, `type=GRAND`, token | §9.3, chỉ khi có hũ | JH:128-148 |

### 7.1 `getUserHistory`

`{data:{curPage,totalPage,resultList:[{gameNum,timeMilli,gain,jpAmt?,items:[{code,value,gain}],result:[{type}]}]}}`
- `code` = id cửa (`betBoxName[code].code`, HI:168-170): thiếu cửa ⇒ ném lỗi; `value` = cược, `gain` = ròng có dấu (HI:157-162).
- `result[0].type` = số 0..36; popup hiện số đó và hai ô kề trên bánh xe (RI:90-99, 123-135). `gain` cấp ván là số thắng hiện ở đầu.

### 7.2 `getStatisticHistoryFull`

`{data:{statistic:[<khối 50>,<khối 100>,<khối 150>],latestRsList:[…]}}` — `statistic` rỗng **hoặc** `latestRsList` rỗng ⇒ "Chưa có dữ liệu Thống Kê" (PA:196; PAM:200). Nút chọn khối tên `"0","1","2"` ở x −89, 0, 89 (`PopupAnalytic3959.prefab`) ⇒ `statistic[0]` là 50 ván.

| Ô | Dạng | Nguồn |
|---|---|---|
| `latestRsList[]` | **mới trước**, tối đa 100, `{type:<số>, luckyType:<0/5>, isWinJp:<0/1>}` | PA:272-285; CA:47-60, 74-96 |
| `statistic[i].hot`, `.cold` | mảng **số** tối đa 5 | HC:97-106, 126-143 |
| `.numberDetails[]` | 37 phần tử `{type:<số>, per}`; 🔴 **[0] phải là số 0** (client lấy `numberDetails[0]` làm "zero") | HC:145-177, 214-226; NA:39-57 |
| `.blackRed` | `[đỏ, đen]`, `{per}` | HC:217-218; NA:42-43 |
| `.evenOdd` | `[lẻ, chẵn]` — client gán `odd = [0]`, `even = [1]` | HC:220-221; NA:45-46 |
| `.numbers` | `[nhỏ, lớn]` | HC:222-223; NA:47-48 |
| `.columns` | `[cột 1, cột 2, cột 3]` | NA:49-51 |
| 🔴 `.dozens` | **5 phần tử**: tá 1, 2, 3 ở chỉ số **2, 3, 4** (`first12: dozens[2]`) | NA:52-54 |

`per` in `Number(per).toFixed() + "%"`. Popup tự hỏi lại khi đang mở lúc ván mới (`UPDATE_STATISTIC`, PA:157-159; `R/r012/StartState3959.ts`).

## 8. Bánh xe và cửa

**37 ô, MỘT số 0** (kiểu châu Âu): `WHEEL_NUMBER` 37 phần tử DEF:26, `NUMBER_LIST` DEF:30, `COMMON.NUMBER` 0..36 DEF:1063, `R = 360 / 37` TM:21, `new 37 ô` HC:77; [ẢNH] `content_helpinfo1.png` "37 SỐ".

**157 cửa** (id trong `MapGateInfo`, DEF:65-1045; 38, 101, 114 không có). `gate` là danh sách id cửa số (số = id − 1); các cửa ngoài có cả chính nó trong `gate` để tô sáng, không tính.

| Nhóm `gr` | Id | Số cửa | Bao | Tên ảnh luật [ẢNH] |
|---|---|---|---|---|
| 1 | 1..37 | 37 | 1 số | Cược đơn (Straight up) |
| 2 | 39..98 | 60 | 2 số | Cược đôi (Split), kể cả 0-1, 0-2, 0-3 |
| 3 | 99, 100, 102..113 | 14 | 3 số | Cược hàng (Street) + Trio 0-1-2, 0-2-3 |
| 4 | 115..137 | 23 | 4 số | Cược góc (Corner) + Basket 0-1-2-3 (137) |
| 5 | 138..148 | 11 | 6 số | Cược 2 hàng (Line) |
| 6 | 149, 150, 151 | 3 | 12 số | Cược cột (`LINE1` 1,4,7… · `LINE2` · `LINE3`) |
| 7 | 152, 153, 154 | 3 | 12 số | Cược tá (`GROUP1` 1-12 · `GROUP2` · `GROUP3`) |
| 8 | 155, 156 | 2 | 18 số | Đỏ / Đen (`RED`, `BLACK`) |
| 9 | 157, 158 | 2 | 18 số | Chẵn / Lẻ (🔴 `ODD` 157 = số lẻ, `EVEN` 158 = số chẵn) |
| 10 | 159, 160 | 2 | 18 số | Nửa bàn (`SMALL` 1-18, `BIG` 19-36) |

Đã kiểm vị trí trong scene: ô `EVEN` x −240, `ODD` x 238, khớp ảnh "CHẴN ở trái, LẺ ở phải" (`R3959L.scene`, node `BetBox`). Số 0 thua mọi cửa ngoài. Màu: `color` DEF:66-324, 0 lục, 1 đỏ, 2 đen.

**Tỷ lệ:** client không ghi cứng, lấy từ `gg`. Hai chứng cứ cho thấy `"1:N"` là **lãi N, chưa gồm vốn** — 🔴 NGƯỢC Sicbo/Baccarat (ở đó `1:N` gồm vốn):
- ô cột in sẵn `1:2` trên bàn [ẢNH `content_helpinfo2.png`]: nếu gồm vốn thì cửa 12 số chỉ hoàn 64,9 %;
- nhãn mặc định `35` ở ô ví dụ của popup luật, tổng `1,06M` (`PopupHelp3959.prefab`; công thức `1e4·t·2 + 36e4`, `R/r008/BonusRate3959.ts`).

"Cửa bonus": `BONUS_TYPE` x2/x9/x39/x79 (DEF:1048-1055) và skin tương ứng là **đồ thừa**: `getBonusIdByName` không có nơi gọi, `GateBonus3959` chỉ phân biệt hũ/không (`i ? 5 : 0`, GB:59). Không có cửa bonus nào trả tiền ngoài hũ §9.

## 9. Hũ Thần Tài

### 9.1 Luật [ẢNH `content_helpinfo3.png`]

"Mỗi ván sẽ có tỷ lệ ngẫu nhiên xuất hiện Thần tài… rải vàng lên các tụ đơn, các thỏi vàng có thể biến thành Hũ. Nếu kết quả ván đó trùng với tụ đơn có Hũ thì người chơi đặt cược vào tụ sẽ được nổ Hũ Thần Tài." Tiền thắng = cược của người / tổng cược trên tụ × tổng hũ.

🔴 **Khác Kim Tài**: ảnh luật Kim Tài không nhắc hũ; ở đây có trọn một trang, đồng hồ hũ (`jackpotControl`, GD:171-174) luôn trên bàn, có nút lịch sử hũ (GD:711-714), chữ gợi ý "Jackpot về!" (CFG:89).

### 9.2 Dây

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `nw` | số 0..36 mang Hũ, nối `,`, chỉ ở `pfe`. Có ⇒ Thần Tài + vàng rải. Client tự thêm 4 ô giả "không phải hũ" (`FAKE_BONUS`) rồi trộn | GW:206, 571-602; DEF:1060; FS:350-376; CB:441-463 |
| `jp` | > 0: tên hũ sáng (ván có người trúng) | GW:222; FS:152, 428-434 |
| `jpw` | tiền hũ của mình, xu; > 0 hiện màn Big Win thêm 7 s | GW:221; FS:101; R/r004/BigWin3959.ts:74-80 |
| `jaw` | số hũ sau khi nổ (đồng hồ về đó) | GW:220; FS:155, 421-426 |
| `ja` | tiền hũ, xu, ở `nlr`/`mst`/`tsu`/`tbr`/`pfe` | GW:124, 262, 385; BW:95-97 |
| `rh` ô 2, 3 · `luckyType`, `isWinJp` | khác 0 ⇒ viền hũ trên ô cầu; `isWinJp` 0 = hũ không ai trúng | THI:113; R/r007/ResultAnalyticItem3959.ts:47 |
| `jpAmt` (lịch sử) | > 0: icon hũ, dòng tiền | PH:143; RI:98 |

### 9.3 `jackpothistory/rng`

`{total, data:[{time, gn, jpAmt, extDt:{gate}, pl:[{dn, winAmt, isCU}]}]}`; `data` rỗng ⇒ "Chưa có dữ liệu Lịch Sử Hũ" (JH:150-160; IJ:184-212; UJ).

Không gửi `isJPMode`: mặc định `false` ở client (BGS:493-495) ⇒ `jackpot-updated`, `jackpot-win` không dùng, hũ chỉ đi theo các ô trên.

## 10. Giống và khác Baccarat Kim Tài

| Mục | Baccarat 3971 | Roulette 3959 | Hệ quả server |
|---|---|---|---|
| Vận chuyển, phong bì, ack | cc30 | **giống** | không đổi `Games/Cc30` |
| Vào bàn, `glt`, rời, chat, ví | có | **giống** | khuôn `BaccaratSession` |
| Số ghế | 7 | **giống** | |
| Pha | 0 1 2 3 4 | 🔴 0 1 2 **4**, không pha 3 | không `pse`, kết quả ở `pfe`, cấm `cs:3` |
| Đơn vị tiền bàn | xu/100 | 🔴 **xu/1.000** | bộ dựng khung riêng, cược bội 1.000 |
| Cấu hình cửa | `mxa` + `gr` theo cửa | 🔴 `gg` theo 10 nhóm, trần theo triệu | cửa thiếu ⇒ client không cược được |
| Nghĩa `1:N` | gồm vốn | 🔴 lãi N | trả = cược × (N + 1) |
| Số cửa | 5 | 🔴 157 | bảng thuần, đối chiếu máy với `GameDefine3959.ts` |
| Huỷ cược | không | 🔴 `cancel-bet` / `cbs` / `0049` | đường tiền mới |
| Dừng cược ở client | 3 s | 🔴 5 s | |
| Kết quả | `cr`, `gwr`, `sr` | 🔴 `dr` (số), `gwr` | |
| Tiền của mình trong `pfe` | `brs`, `wam`, `tam` | 🔴 `pbr` (gộp), `wam`, không hoàn hoà | |
| MD5 | có (`feav:1`) | 🔴 không | rút kết quả lúc KHOÁ, không lệch MD5 khi lái |
| Bài / bi | lá 0..51 | 🔴 số 0..36 | |
| Thống kê | `getStatisticBaccarat` | 🔴 `getStatisticHistoryFull` 3 khối + `latestRsList` | không token: **giống** |
| Danh sách người chơi | `{totalHits, players}` | 🔴 `{currPage,totalPage,players}` như Sicbo | |
| Số nóng/lạnh | không | 🔴 `hc` + thống kê | luật thuần |
| Hũ | không (chủ chốt) | 🔴 client đầy đủ | chờ §10.Q3 của thiết kế |
| `lhr` | không | 🔴 có (bi nằm sẵn trong ô) | |

## 11. Đừng nhầm

- `c5-roullet` (gid 435): giao thức C5, cổng khác. Không dùng `gg`/`dr` cho nó.
- `tbr` sự kiện (tổng cược) ≠ ô `tbr` trong `pfe` (ròng theo cửa) — như Sicbo.
- Id cửa ≠ số: cửa 1 là số 0, cửa 37 là số 36. `dr`, `rh`, `lhr`, `hc`, `nw`, `type` trong REST là **số**; `gwr`, `tbd`, `pbd`, `code` là **id cửa**.
- `MAP_SIDE_BET_ID_GROUP` (DEF:28) là bảng phụ trên client, không phải cửa.
- `AutoRebet3959` chỉ bật khi không `IS_PRODUCTION`: nút thử của đội gốc, không có giao thức riêng.
