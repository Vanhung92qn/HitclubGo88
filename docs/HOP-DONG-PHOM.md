# Hợp đồng dây — Phỏm / Tá Lả (gid 8)
Ngày: 2026-10-26 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng dây client Phỏm và bộ luật chủ dự án chốt ngày 2026-10-26.

**Tình trạng mã (2026-10-26):** đã có **luật thuần** `backend/src/Games.Phom/` (test 10.000 ván, 12 đột biến) và **khung dây**
`backend/src/Platform.Protocol/Phom/` (khung vàng hai bộ mã, 8 đột biến). **Chưa có** lớp game (`Platform.GameHost/Games/Phom/`):
nó chờ gói khung `p6-framework` của lead (§12). ⇒ **Chưa server nào phục vụ gid 8.** Mỗi câu "server phải …" dưới đây là
nghĩa vụ của bước cắm game, chưa phải mô tả mã đang chạy.

**Nguồn:** mã client `Client/assets/` (repo client riêng), **tự mở ngày 2026-10-26**. Client **không có** bảng luật Phỏm:
nút "Luật chơi" mở một URL ngoài (`helpURL + gid`, BBG:1960-1963). Luật ở §8 là của **chủ dự án**, không suy từ client.
Không có hợp đồng hệ cũ / Go88 nào cho Phỏm (`HOP-DONG-CLIENT-TONG-QUAN.md:166`); `mock_p7.py` không có Phỏm.

**Ký hiệu:**
- `tệp:dòng` — người lập tự mở. **[SUY TỪ CÁCH DÙNG]** — client không đặt tên giá trị đó; nghĩa suy từ chỗ client dùng nó.
- **[TỰ ĐỊNH NGHĨA]** — client không đọc giá trị; server này tự chọn. **[CHƯA THỬ]** — chưa thấy chạy trên client thật.

| Viết tắt | Tệp (dưới `Client/assets/`) |
|---|---|
| PFS / PMM / PMC / PPV | `phom/_restored_scripts/r000/{AlonePhomFullScreenGameView,AlonePhomMessageManager,AlonePhomMessageCode,AlonePhomPlayerView}.ts` |
| BBG | `poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts` — lớp `BaseBettingGame` (dòng 79), cha của màn Phỏm |
| BMC / APMC | `poker/_restored_scripts/r000/{BaseMessageClass,AlonePokerMessageCode}.ts` |
| ACF | `base-card-game/_restored_scripts/r001/AloneConfig.ts` |
| MBC / DEF | `base/_restored_scripts/r003/MauBinh_CardLib.ts`, `base/_restored_scripts/r000/Define.ts` |
| GPM / TLV / CTP | `lobby/_restored_scripts/r000/GamePlayManager.ts`; `base-tableview/_restored_scripts/r000/{TableListView,CreateTablePopup}.ts` |

## Mục lục
1. Nhận diện · 2. Sảnh · 3. Khung dùng chung của bàn · 4. `202` phần Phỏm · 5. Ván — lệnh lên, khung xuống · 6. `pS` ·
7. Lỗi `cmd 1` · 8. Luật đã chốt · 9. Tiền · 10. Đồng hồ · 11. Lá úp · 12. Việc còn mở · 13. Mã hiện thực

---

## 1. Nhận diện

- **gid 8**: `GameId.Phom = 8` (ACF:27); màn Phỏm đặt `gameID = S.Phom` (PFS:126). Bundle/scene `"phom"`
  (`TableViewController.ts:355-358`; PFS `release`).
- Họ client **B** (`AlonePhomFullScreenGameView extends BaseBettingGame`, PFS:41 · BBG:79), nhưng **bắt đầu ván như Tiến Lên**
  (§3.2). Lệnh phòng đi `[5,"Simms",roomId,{cmd,…}]` (BMC:26-34).
- **Bàn 4 ghế**: popup tạo bàn gửi `Mu = 4` cho Phỏm (CTP:177); màn bàn chỉ có 4 vị trí (`POS4`, PFS `onLoad`). Chơi từ 2 người
  (§8.1).

## 2. Sảnh (khung dùng chung — việc của gói `p6-framework`)

| Lệnh | Phỏm gửi gì | Hệ quả cho server | Nguồn |
|---|---|---|---|
| `313` ô mức cược | `{cmd:313,gid:8,aid:1,b}` — **không có `Mu`** (chỉ Sâm, TLMN, Binh có) | gói `p6-framework` (món 1): game một cỡ bàn lấy luôn cỡ đó, có `Mu` hay không | GPM:161-173 |
| `308` tạo bàn | `Mu: 4` | như TLMN | GPM:189-203; CTP:177 |
| `300` danh sách | nhánh riêng của Binh/Phỏm: gộp dòng server theo `b`, cộng `uC`, **không lọc `maxUser`**, và **chỉ vẽ ô cho mức có dòng** (client không tự thêm 15 mức như TLMN) | gói `p6-framework`: `TableRules.Listing = TableListing.EveryStake` ⇒ một dòng cho mỗi mức cược, kể cả `uC 0`. *(Bản trước của mục này đọc nhầm sang nhánh 15 mức của TLMN — lead đọc lại và sửa, 2026-10-26.)* | TLV:390-412 |
| nút "chơi nhanh" Binh/Phỏm | mở popup **vào bàn theo số** (không gửi `307`) | như TLMN: chưa phục vụ vào bàn theo số | TLV:204-207, 472 |

## 3. Khung dùng chung của bàn

Khung P6 lo các khung này cho mọi game (`HOP-DONG-TIEN-LEN.md` §3–§5, §11). Chỗ Phỏm **khác** hoặc cần nói riêng:

### 3.1 Client đọc gì ở các khung chung (PMM:60-127)
- `102` chat `{uid,mgs}` → `showChat`; bàn ẩn danh thì không hiện (PFS `showChat`).
- `5` `{uid}` → `setReadyForPlayer`; `203` `{uid}` → `setHostPlayer`; `303` `{us}`; `310` `{As:{gold}}`; `100` (`As.gold`, `id`,
  `uid`, `dn`, `a`, rồi `reJoinRoom(lr || lg)`); `7` `{t,message}` — `t === 3` thì báo và (đang chờ) rời bàn, (đang chơi) rời sau ván.
- `200` `{t, p}`: `t = 1` vào (`p: {C,a,m,sit,dn,uid,r,As,id,pid}`) — đang chờ ⇒ ngồi ngay, đang chơi ⇒ hàng chờ; `t = 2` rời (`p.uid`).
- `106` (Báo quây) `{mgs}` → popup.

### 3.2 Sẵn sàng và bắt đầu — như Tiến Lên
- Ghế thường bấm SẴN SÀNG ⇒ `cmd 5` (BMC:43-45). Chủ bàn bấm BẮT ĐẦU ⇒ **`cmd 5`**, vì `sendReady(this._autoReady ? 698 : undefined)`
  và `_autoReady = this.gameID !== Phom` = **false** (BBG:272, 1943-1956). ⇒ `StartPolicy.OwnerStarts` có sẵn, không cần lệnh `698`.
- 🔴 **Server KHÔNG BAO GIỜ gửi `204`**: nhận nó, client của chủ bàn tự gửi `cmd 5` — tức là tự bắt đầu ván (PMM:192-197).
- Bàn ẩn danh ("Giấu Mặt") khi `202` không `re` và `hpwd` false (PMM:98; PFS `setRoomIncognito`): tên ghế khác che tới lúc chia,
  chat tắt — như TLMN.

## 4. `202` — phần riêng của Phỏm

Handler: PMM:75-99. Ô cấp bàn **giống TLMN** (`b`, `gS`, `rmT`, `aid`, `Mu`, `hpwd`, `tfeg`, `ps`, `re`; `setGameConfig` BBG:706-740),
cộng ba ô của Phỏm. `gS` 3 / 4 ⇒ `VIEWING`, khác ⇒ `WAITING`; chỉ ở `VIEWING` client mới dựng lại ván (PMM:77, 99).

| Ô cấp bàn | Kiểu | Client làm gì | Nguồn |
|---|---|---|---|
| `cP` | uid | ghế đang tới lượt: thanh đồng hồ từ `rmT` (chặn trên 20 s) | PMM:99; PFS:981-984 |
| `ns` | số | số lá còn trong nọc (nhãn bộ đếm; 0 ⇒ ẩn nút bốc) | PMM:99; PFS:986-992 |
| `mes` | `[{uid,meid,cs:[mã]}]` | mọi phỏm đã hạ trên bàn, **kể cả lá đã gửi vào** | PMM:99; PFS:1220-1286 |

Dòng `ps[i]` — ngoài các ô chung (`uid`, `C`, `a`, `id`, `m`, `pS`, `sit`, `dn`, `r`, `pid`, `As`, PMM:80-95):

| Ô | Kiểu | Client làm gì | Nguồn |
|---|---|---|---|
| `pi` | bool | ở `VIEWING`: ghế có `pi` (hoặc là chính mình) mới được vẽ ngay, còn lại vào hàng chờ ⇒ ghế được chia phải có `pi: true` | PMM:84, 95 |
| `cs` | mảng mã | **chỉ dòng của mình**: tay bài hiện có (không gồm lá đã hạ), vẽ theo thứ tự mảng | PFS:998-1029 |
| `rmC` | số | ghế khác: số lá trên tay (gồm cả lá ăn chưa hạ) | PFS:1032-1055 |
| `dCs` | mảng mã | các lá đánh ra **còn trên chiếu**, cũ trước — client đảo lại khi vẽ | PFS:1030, 1056-1090 |
| `sCs` | mảng mã | các lá **đã ăn, chưa hạ** (ngửa, lấp lánh) | PFS:1031, 1091-1136 |
| `ssc` | bool | dòng của mình, `pS = 1`, tới lượt: hiện nút ĂN | PFS:1167-1200 |
| `puid` | uid | đi cùng `ssc`: ghế có lá để ăn (đặt nút ăn cạnh chiếu của ghế đó) | PFS:1175-1199 |
| `sMs` | mảng mã | dòng của mình, `pS` 2 / 3: gợi ý lá để hạ (≥ 9 lá ⇒ nút BÁO Ù) | PFS:1205-1208, 1580-1606 |
| `sAMC` | mảng mã | dòng của mình, `pS` 2 / 5: lá gửi được | PFS:1209-1213, 1608-1640 |
| `sAC` | mảng mã | dòng của mình, tới lượt: thứ tự xếp bài gợi ý (đúng số lá trên tay, nếu không bị bỏ qua) | PFS:1137-1166, 1488-1496 |

- **Nối lại** (ghế được chia): `gS: 3`, `re: 1`, `cP`, `ns`, `mes`; mọi dòng ghế được chia có `pi: true`, `pS`, `rmC`, `dCs`, `sCs`;
  dòng ghế không được chia chỉ có `pi: false`, `pS: 0`; dòng của mình có `cs` (và các gợi ý khi tới lượt; `cs` **có thể rỗng**: ghế đã hạ và đánh lá cuối trong khi ghế khác còn chơi — PFS:1005-1012 chỉ bớt lá cho khớp danh sách). Không bao giờ `re: 1`
  trong pha kết quả (như TLMN §4.3). Ảnh chụp dùng chung của khung **không có** `pi` — Phỏm tự thêm vào (`PhomFrames.ResumeSnapshot`).
- **Người ngồi xem** (từ 2026-11-02; `PhomFrames.WatchSnapshot`): dạng nối lại **không `re`** và **không `cs` ở dòng nào** —
  `rmT`, `cP`, `ns`, `mes`; mỗi dòng được chia `pi`, `pS`, `rmC`, `dCs`, `sCs`. Trang ở `VIEWING` vẽ cả ván (PMM:95-99): dòng có
  `pi` được vẽ, lưng bài từ `rmC`; rời được ngay. **Vá client #22** (PMM:98): trang đang xem được bỏ che "Giấu Mặt" như ghế được
  chia — thấy tên và mặt lá trên chiếu, phỏm, lá đã ăn. Trước 2026-11-02 người xem nhận ảnh chụp trơn: không dòng nào có `pi` nên
  mọi khung của ván về các ghế đó bị bỏ (`getPlayerByUID` chỉ tìm trong `players`, BBG:379-383) — câu cũ "vẫn vẽ được" ở đây sai.

## 5. Ván — lệnh lên, khung xuống

### 5.1 Lá bài
`mã = (mặt − 1) × 4 + chất`, mặt 1 = A … 13 = K, chất 0 ♠ · 1 ♣ · 2 ♦ · 3 ♥ (MBC:46-52; client đổi A/2 thành 14/15 chỉ để vẽ).
Cùng cách mã hoá dây với Tiến Lên. Lá úp của client mang mã −1.

### 5.2 Lệnh client gửi (`[5,"Simms",rid,{cmd,…}]`)

| cmd | Thân | Nút | Nguồn |
|---|---|---|---|
| `852` bốc | — | BỐC | PFS:2547-2552 |
| `853` ăn | — | ĂN | PFS:2422-2431 |
| `854` hạ | `{cs:[mã]}` — mảng phẳng, server tự chia phỏm; **có thể rỗng** khi mình đã ăn (client cho bấm) | HẠ | PFS:2524-2538 |
| `856` gửi | `{cs:[mã]}` — mảng phẳng, server tự chọn phỏm đích | GỬI | PFS:2508-2522 |
| `857` đánh | `{cs: mã}` — **một số**, không phải mảng | ĐÁNH | PFS:2501-2506 |
| `858` báo ù | — | BÁO Ù | PFS:2540-2545 |

Server đọc thân bằng hàm toàn phần (`Round.CardsOf`): mã ngoài 0…51, lặp, sai kiểu ⇒ lời từ chối, không bao giờ ngoại lệ.

### 5.3 Khung server gửi

**`850` chia bài — riêng từng ghế** (PMM:128-130; PFS:729-966):
`{cmd:850, cs:[9|10 mã], tP:{uid}, lpi:[uid…], cfl}`
- `cs`: tay bài của chính ghế, **theo thứ tự xếp gợi ý** (client xáo rồi lấy `cs` làm thứ tự cho nút XẾP, PFS:909-910). 10 lá ⇔ ghế đi đầu.
- `tP.uid` đi đầu; `lpi` các ghế được chia. **Không gửi `ps`**: client đọc `ps[].m` nếu có để đặt nhãn tiền (PFS:772-778), nhưng nhãn
  tiền không nhảy lúc chia (cùng nghĩa TLMN: ví chính + phần giữ ở bàn) — như `250` của TLMN, không gửi.
- `cfl`: ghế này **báo ù được ngay** (ù khan, hoặc 10 lá của ghế đi đầu đã ù) ⇒ client hiện BÁO Ù sau hoạt ảnh chia (PFS:937).
- Tới lúc client đang `PLAYING` ⇒ client tự nối lại (PMM:129).

**`851` một lá đánh ra, và lượt mới** (PMM:131-136; PFS:1354-1486):
`{cmd:851, fP:{uid, dCs: mã}, tP:{uid}, ssc?, sAC?}`
- `fP.dCs` là **một số** (mảng sẽ bị đọc thành 0 = A♠). `tP.uid` ghế tới lượt.
- `ssc` bật/tắt nút ĂN **ở bất kỳ client nào nhận nó** (không xét lượt) ⇒ chỉ gửi cho ghế tới lượt: `AllExcept(ghế đó)` không có
  `ssc` + `Private(ghế đó)` có `ssc`. `sAC` (thứ tự xếp) không gửi ở `851` — gửi ở `852` / `853` riêng.
- Chiếu đủ 4 lá mà chưa hạ phỏm nào ⇒ client tự hiện "Móm" (PFS:1482).

**`852` bốc — `AllExcept` + `Private`** (PMM:137-141; PFS:1498-1578):
- người bốc: `{cmd:852, uid, cs: mã, mom, sMs?, sAMC?, sAC}`; mọi người khác: `{cmd:852, uid, mom}` (không `cs`).
- `mom`: ghế đang ở lượt hạ mà không có phỏm nào ⇒ bong bóng "Móm" + tiếng (PFS:1510).

**`853` ăn — `AllExcept` + `Private`** (PMM:142-146; PFS:1642-1766):
`{cmd:853, fP:{uid: ghế ăn, puid: ghế bị ăn, mX}, cs: mã, ic, sMs?, sAC?}` — `sMs`, `sAC` chỉ trong khung riêng của ghế ăn.
- `mX` > 0 ⇒ hiệu ứng −`mX` ở `puid`, +`mX` ở `uid` (chỉ hiệu ứng; nhãn tiền đổi ở `855`). `mX` = giá cây × mức cược (§8.3).
- `ic`: cây chốt ⇒ bong bóng "Ăn Chốt" (PFS:1655). `cmc` (chuyển bài): **không bao giờ gửi** (§8.2) ⇒ client coi là −1 (PMM:144).
- `fP.lm` client đọc rồi bỏ (PFS:1653-1655) — không gửi.

**`854` hạ — `AllExcept` + `Private`** (PMM:147; PFS:1768-1826): `{cmd:854, uid, mes:[{meid, cs:[mã]}], sAMC?}`; `sAMC` chỉ cho ghế hạ.
`meid` là số của phỏm trong ván, từ 1, không dùng lại (`LaidMeld.Id`).

**`856` gửi — công khai** (PMM:147; PFS:1828-1986): `{cmd:856, uid, aMs:[{meid, cs: mã}]}` — mỗi lá một dòng, `cs` là **một số**;
client tìm phỏm theo `meid` ở mọi ghế.

**`855` kết ván — công khai, dựng SAU quyết toán** (PMM:147-191; PFS:472-641, 2193-2202):
`{cmd:855, fP?, ps:[{uid, mX, fT, m, pt, cs, mes?}]}`
- `fP` = nước kết ván. Server này chỉ gửi hai dạng:
  - **báo ù**: `fP:{uid, pS: 6, lCs:[{meid?, cs}]}` — các phỏm của ván ù (rỗng cho ù khan); client hiện chúng rồi kết (PMM:156-167).
  - **lá đánh cuối**: `fP:{uid, pS: 4, cs: mã}` — client vẽ lá đánh rồi kết (PMM:176-179; ô là `cs`, **không** `dCs`).
  - Client còn hiểu `pS` 2 (kết bằng nước ăn), 3 (bằng nước bốc), 7 (bằng nước gửi): server này **không gửi** — ù luôn đi qua `858`,
    và hạ/gửi không được làm trống tay (§8.1).
- `ps[]` mọi ghế được chia: `mX` số ròng, `fT` chữ hiện (bảng dưới), `m` ví chính sau quyết toán, `pt` điểm, `cs` các lá còn trên tay
  (client lật bài ghế khác bằng nó, PFS:518-560). `mes` chỉ dùng khi client đang `WAITING` (PFS:584-629).

| `fT` | Chữ | `ResultPlace` | | `fT` | Chữ | `ResultPlace` |
|---|---|---|---|---|---|---|
| 0 | (không chữ) | `None` | | 8 | Ù Đền Tròn | `CoveredFullWin` |
| 2 | Nhì | `Second` | | 9 | Ù Tròn | `FullWin` |
| 3 | Ba | `Third` | | 10 | Ù | `Win` |
| 4 | Bét | `Last` | | 11 | Nhất | `First` |
| 5 | Móm | `NoMeld` | | 12 | Đền Làng | `CoversTable` |
| 6 | Ù Khan | `DryWin` | | 13 | Xào Khan | `Undecided` — **không bao giờ gửi ở bản đầu** (chủ dự án) |
| 7 | Ù Đền | `CoveredWin` | | | | |

## 6. `pS` của một ghế — [SUY TỪ CÁCH DÙNG] (`TurnStep`, `RoundState.LastMove` của luật)

Client dùng chung `PlayerState` của Poker (APMC:30-37), các tên ở đó không phải của Phỏm. Nghĩa dưới đây suy từ PFS:1167-1214 và PMM:149-179:

| `pS` | Nghĩa (server này) | Client làm gì (ghế của mình, tới lượt) |
|---|---|---|
| 0 | không được chia | — |
| 1 | tới lượt, chưa bốc/ăn (cả lượt đầu 10 lá của ghế đi đầu) | `ssc` ⇒ nút ĂN; không thì ≤ 9 lá ⇒ nút BỐC, 10 lá ⇒ nút ĐÁNH |
| 2 | vừa ăn | gợi ý hạ (`sMs`), gợi ý gửi (`sAMC`), nút ĐÁNH |
| 3 | vừa bốc | gợi ý hạ (`sMs`), nút ĐÁNH |
| 4 | được chia, không tới lượt [TỰ ĐỊNH NGHĨA] | — |
| 5 | vừa hạ | gợi ý gửi (`sAMC`), nút ĐÁNH |
| 6 | (chỉ ở `855.fP`) đã báo ù | — |
| 7 | vừa gửi | nút ĐÁNH |

## 7. Lỗi — `cmd 1 {mgs}` chỉ tới người gửi

Client có câu riêng cho sáu mã `c` (PMM:198-201) và hiện `mgs` khi không có mã. Lời từ chối của một ván đi đường chung của khung
(`RoundStep.Refused(Words)` ⇒ `TableFrames.Error`: `{cmd:1, mgs}`, không `c`), nên server gửi **chính câu của client** làm `mgs`:
màn hình như nhau. (Bước 2 từng có hàm dựng khung `{cmd:1, c, mgs}`; nó không có đường nào dùng tới nên đã gỡ khi cắm host.)

| Câu (`mgs`) | Nguồn câu | Khi nào (`MoveRefusal` của luật, theo lệnh) |
|---|---|---|
| Ăn bài không hợp lệ! | client, mã 400 | `853` bị từ chối (`NothingToEat`, `CannotEat`, `AlreadyTook`, `MustTakeFirst`…) |
| Ù không hợp lệ! | client, mã 401 | `858` bị từ chối |
| Hạ phỏm không hợp lệ! | client, mã 402 | `854` bị từ chối |
| Gửi bài không hợp lệ! | client, mã 403 | `856` bị từ chối |
| Đánh bài không hợp lệ! | client, mã 405 | `857` bị từ chối, trừ `MustLayFirst` |
| Phải hạ trước khi đánh bài! | client, mã 406 | `MustLayFirst` |
| Chưa tới lượt của bạn. | câu h đã duyệt của TLMN | `NotYourTurn`, ở mọi lệnh |
| Bốc bài không hợp lệ! | mới, theo lối câu của client — **chủ dự án duyệt 2026-10-28** | `852` bị từ chối vì lý do khác lượt (vd. bốc lần hai) |

## 8. Luật đã chốt — chủ dự án, 2026-10-26

Chủ dự án duyệt "theo đề xuất" bộ luật Tá Lả phổ biến (plan mục D), chọn **không chuyển bài**, và giữ cờ Xào Khan mà không gửi.
Mã: `backend/src/Games.Phom/` — mỗi luật ghim bằng test (`backend/tests/Games.Phom.Tests/`).

### 8.1 Chia bài và lượt
- 52 lá, 2–4 người; mỗi ghế 9 lá, ghế đi đầu 10 lá; **nọc = 4 × số ghế − 1 lá** (`Deal.StockSize`), phần còn lại của bộ bài
  không dùng và không bao giờ lộ. Đi đầu: ván đầu của bàn ngẫu nhiên; ván sau **người thắng ván trước** nếu còn được chia
  (`Deal.Shuffle(seats, firstSeat, …)` — bộ nhớ bàn ở lớp game).
- Ghế đi đầu bắt đầu bằng **đánh** (đã có lá thứ 10). Mọi lượt khác: **ăn** lá vừa đánh của ghế trước, hoặc **bốc**; rồi kết lượt bằng **đánh** một lá.
- **Phỏm** (`Meld`): bộ 3–4 lá cùng mặt, hoặc sảnh ≥ 3 lá cùng chất liên tiếp; **A thấp** (A-2-3 được, Q-K-A và K-A-2 không).
- **Ăn**: lá phải tạo phỏm với bài trên tay sao cho **mọi lá đã ăn, mỗi lá một phỏm riêng**, vẫn hạ được; hai lá ăn không chung một phỏm;
  lá ăn và lá mà lá ăn cần thì không đánh ra được. Đã hạ thì không ăn nữa. Một ghế ăn tối đa 3 lá một ván (hệ quả, không phải luật thêm).
- **Lượt hạ** = lượt ghế **bắt đầu với 3 lá trên chiếu** và chưa hạ. Trong lượt đó: có phỏm (hoặc có lá ăn) thì **phải hạ trước khi đánh**
  (406); hạ một lần; sau khi hạ được **gửi** lá vào phỏm của **ghế khác**; hạ và gửi **không được làm trống tay** (lượt luôn kết bằng một lá đánh).
- Ghế không có phỏm nào ở lượt hạ thì đánh luôn — **móm**.

### 8.2 Không chuyển bài (chủ dự án chọn, 2026-10-26)
- Lá bị ăn rời chiếu của chủ nó; **không lá nào được dời** để bù (server không gửi `cmc`). Ghế bị ăn vì thế có **thêm một lượt**.
- Ván kết khi **mọi ghế có đủ 4 lá trên chiếu**; lượt đi theo thứ tự ghế tăng dần, bỏ qua ghế đã đủ — ghế cuối cùng có thể chơi liền
  hai lượt (không ăn được lá của chính mình).
- Hệ quả đã chứng minh: một ván chơi hết dùng **đúng** `4n − 1` lượt bốc (mỗi lần ăn bớt một lượt bốc của người ăn và thêm một lượt
  bốc cho người bị ăn), nên đầu mỗi lượt luôn còn lá để bốc. Bộ đếm và gợi ý hạ/móm của client (đếm theo số lá trên chiếu) khớp server.
- Ghế đã hạ mà bị ăn lá cuối thì được thêm lượt: chỉ bốc, gửi, đánh (không ăn, không hạ lại, không ù).

### 8.3 Tiền (đơn vị: mức cược)

| Khoản | Bao nhiêu | Ai trả ai |
|---|---|---|
| Ăn một lá | 1 | ghế bị ăn → ghế ăn, ai thắng cũng vậy |
| **Ăn chốt** (ăn trong lượt hạ của chính người ăn) | 4 | như trên |
| Nhì / Ba / Bét | 1 / 2 / 3 | → Nhất |
| Móm | 4 (ở bất kỳ vị trí nào) | → Nhất |
| Ù, Ù tròn, Ù khan | 5 mỗi ghế | mọi ghế khác → người ù |
| **Đền làng** | 5 × (số ghế − 1) | một mình ghế đền → người ù; các ghế khác không trả |

- **Phế 2%** (`Settlement.DefaultRakeBasisPoints` = 200, như TLMN) trên **phần cuối ván** người thắng thu (`Collected`), làm tròn xuống;
  **không phế trên tiền ăn** (như không phế trên tiền chặt của TLMN).

### 8.4 Ù
- Sau khi bốc hoặc ăn, ghế chưa hạ **báo ù** (`858`) được khi bài xếp được thành phỏm (mọi lá ăn, mỗi lá một phỏm) mà **dư tối đa 1 lá**.
  Dư 0 lá = **Ù tròn**. Ghế đi đầu báo được ngay với 10 lá chia (`cfl`).
- **Ù khan**: bài **lúc chia** không có phỏm và không có **cạ** (cạ = đôi cùng mặt, hoặc hai lá cùng chất cách nhau 1–2 mặt). Báo được
  **bất kỳ lúc nào trước nước đầu tiên của chính ghế đó**, kể cả khi chưa tới lượt (client hiện nút ngay sau khi chia).
- **Đền**: người ù đã ăn **3 lá của cùng một ghế** ⇒ ghế đó đền làng (`fT` 12), người ù hiện Ù Đền / Ù Đền Tròn.
- Ván ù kết ngay; tiền ăn trước đó vẫn tính.

### 8.5 Kết ván chơi hết
- Điểm = tổng mặt các lá còn trên tay (A = 1 … K = 13). Các ghế **đã hạ** xếp theo điểm tăng dần; bằng điểm thì **ai hạ trước** hơn.
  Ghế chưa hạ = **Móm**, đứng sau mọi ghế đã hạ.

### 8.6 Máy đánh hộ (hết giờ / rớt mạng) — `Round.TimeoutMove`, mỗi lần một nước
Ù khan nếu có → bốc (không bao giờ ăn) → ù nếu được → ở lượt hạ: hạ cách xếp **ít điểm dư nhất** → đã hạ: gửi từng lá một →
đánh lá **cao nhất** ngoài phỏm.

### 8.7 Chỗ agent tự chọn khi luật im lặng — chủ dự án sửa được, mỗi chỗ một test
- Bàn 3 người: hạng 3 là **Ba** (2), không phải Bét; bàn 2 người: người thua là **Nhì** (1).
- **Mọi ghế móm**: người ít điểm nhất là Nhất (bằng điểm: ghế số nhỏ hơn), các ghế còn lại trả Móm 4.
- Gửi chỉ vào phỏm **của ghế khác**; ghế móm không gửi (chưa hạ thì không gửi).
- Hạ `cs` rỗng ⇒ server hạ cách xếp ít điểm dư nhất; `cs` có lá ⇒ hạ đúng các lá đó cộng mọi lá đã ăn, phải chia hết thành phỏm.
- Không cho hạ/gửi làm trống tay (thay vì kết ván bằng nước gửi): đánh lá cuối cho cùng kết quả điểm.

## 9. Tiền trên dây và tiền giữ

- **Tiền giữ lúc chia** = `FlatEatsRules.Rules.MaximumLoss(stake, n)` = **11 × (n − 1) × mức cược** (2 người 11, 3 người 22, 4 người 33): mỗi
  ghế khác ăn tối đa 3 lá của mình (1 + 1 + 4), rồi mình đền làng 5 × (n − 1). Chạm đúng ở bàn 2 người
  (`MaximumLossTests.A_seat_whose_three_cards_were_eaten_by_the_winner_owes_the_whole_hold`); 10.000 ván ngẫu nhiên không ván nào vượt.
- Mô hình **giữ-theo-ván** của khung P6: không bút toán nào giữa ván; tiền ăn ghi vào kết cục và trả trong **một** quyết toán.
- `m` ở ghế (`202`, `200`, `850.ps`, `855`) và `mX` (`853`: giá cây × mức cược; `855`: số ròng) cùng nghĩa với TLMN §9.

## 10. Đồng hồ
- Client vẽ thanh **20 s** mỗi lượt (`startCountDown(20)`, PFS:466); nối lại chặn `rmT` ở 20 s (PFS:983). **Một** đồng hồ cho cả lượt
  (bốc/ăn, hạ, gửi, đánh): nước của chính ghế (ăn, hạ, gửi) **không** đặt lại đồng hồ; chỉ lượt mới mới có đồng hồ mới.
- Số đã chốt khi cắm game (`Platform.GameHost/Games/Phom/PhomClock.cs`, cùng lối TLMN — server chỉ đi sau khi cái client vẽ đã hết):

| Tên | Bao lâu | Nguồn |
|---|---|---|
| Lượt (`Turn`) | thanh 20 s + `TurnMargin` 1 s = **21 s** | PFS:466 |
| Lượt đầu ván (`FirstTurn`) | hoạt cảnh chia 2,5 s + 21 s | lá thứ mười bay sau 0,92 s + 1,2 s (PFS:903-962); bằng số của TLMN |
| `tfeg` (`ResultDisplay`) | **5 s**, gửi trong mọi ảnh chụp | như TLMN |
| Pha kết quả, ván chơi hết | 5 s + 1,5 s = **6,5 s** | client hiện kết quả `tfeg` (PFS:568-570) |
| Pha kết quả, ván ù | 1,3 s + 5 s + 1,5 s = **7,8 s** | client bày phỏm người ù, chờ 0,8 s, rồi hiện `tfeg` + 0,5 s (PFS:1818-1824, 2188) |

- Hết giờ: máy đánh nốt **cả lượt** của ghế đó trong một bước (`TimeoutMove` lặp tới khi đánh một lá hoặc ván kết), đánh dấu từng nước
  "máy đánh" trong biên bản; khung đếm lượt máy (ghế chỉ có nước máy mà không có nước nào của mình trong ván ⇒ rời bàn sau ván, câu
  chung của khung).

## 11. Lá úp — ai thấy gì
- Tay bài của một ghế: chỉ ghế đó (`850.cs`, `202.cs` dòng của mình, lá bốc `852.cs`).
- Công khai: lá đánh, chiếu, lá ăn (ngửa), phỏm đã hạ, lá gửi, số lá trên tay; `mom` ở `852`.
- Gợi ý `ssc`, `sMs`, `sAMC`, `sAC` suy từ tay bài ⇒ **riêng** ghế đó.
- Nọc và phần bộ bài không dùng: **không bao giờ** lên dây, kể cả sau ván.
- Kết ván: mọi tay bài còn lại công khai (`855.ps[].cs`).
- Mã: chỉ `Round.ViewOf` đưa tay bài ra khỏi trạng thái; `OtherSeat` không có chỗ cho tay bài ghế khác (`RoundViewTests`).

## 12. Việc còn mở
| # | Việc | Ai |
|---|---|---|
| 1 | `313` không `Mu` ⇒ cỡ bàn duy nhất (§2) | **lead đã làm** trong gói `p6-framework` (2026-10-26): game một cỡ lấy luôn cỡ đó; `Mu: 0` hay thiếu `Mu` đều vào bàn |
| 2 | `300` của Phỏm đếm người (§2) | **lead đã làm** trong gói `p6-framework`: `300` gửi một dòng mỗi mức cược cho game kiểu Phỏm/Binh |
| 3 | `TienLenPlugInTests` quét tên `RoundState` / `RoundTranscript` trên **mọi** `src/` ⇒ đỏ khi có luật thuần thứ hai | **lead đã sửa** trong gói `p6-framework`: test chỉ soi tệp Tiến Lên; mỗi game đặt tên trong luật của nó và tệp `*Round.cs` của nó |
| 4 | Người ngồi xem giữa ván (§4) | e2e client thật (sau khi gộp) |
| 5 | Câu `mgs` "Bốc bài không hợp lệ!" (§7) | **xong** — chủ dự án duyệt 2026-10-28; `tfeg`, `TurnMargin` đã chốt (§10) |
| 6 | Bot ví cho bàn Phỏm | sau bản nguyên xi (`THIET-KE-BOT-CHUNG.md` §3.4) |
| 7 | Ba bài kiểm dùng chung đếm cứng danh sách game: `CardTableSchemaTests` (`card_game` = "1"), `GameSwitchTests` ×2 (7 công tắc) | **HANDOFF lead** — V070 làm chúng thành "1,8" / 8; làn không sửa dòng dùng chung (`NHAT-KY.md`) |

## 13. Mã hiện thực
- Luật thuần: `backend/src/Games.Phom/` — `Card`, `CardSet`, `Meld` (+ `Melds`: xếp bài, chia phỏm, gửi), `Deal`, `Round`
  (máy trạng thái, nước máy, `ViewOf`), `RoundView`, `Settlement`, `RoundTranscript`.
- Test: `backend/tests/Games.Phom.Tests/` — 10.000 ván ngẫu nhiên có hạt giống (`RoundPropertyTests`), kịch bản từng luật
  (`RoundTests`, `MaximumLossTests`), đối chiếu vét cạn của phép xếp bài (`MeldsTests`), tiền (`SettlementTests`), biên bản, góc nhìn.
- Khung dây: `backend/src/Platform.Protocol/Phom/` — `PhomWire` (số lệnh, `PhomSeatStatus` = `pS`),
  `PhomFrames` (mỗi khung một hàm; hàm nào mang bài chỉ có chỗ cho MỘT tay bài; gợi ý rỗng thì bỏ khoá). Khung vàng:
  `backend/tests/Platform.GameHost.Tests/PhomFramesTests.cs` — từng ký tự JSON, từng byte MessagePack (byte viết theo đặc tả bằng
  một bộ ghi khác bộ ghi của server).
- e2e: `e2e/phom-rules.mjs`, `e2e/phom-frames.mjs` (+ `*.test.mjs`, `node --test`; `phom-frames.test.mjs` đọc lại mọi khung vàng
  của server ở chỗ chúng được viết), `e2e/phom-flow.mjs` (khung chờ host).
- Lớp game (cắm vào khung P6): `backend/src/Platform.GameHost/Games/Phom/` — `PhomGame` (`ITableGame`: luật bàn, `HoldFor` =
  `FlatEatsRules.Rules.MaximumLoss`, chia,
 bộ nhớ "người thắng ván trước"), `PhomRound` (`ITableRound`; tệp DUY NHẤT ngoài luật giữ trạng thái
  ván và biên bản, cả hai là trường riêng), `PhomFrameTypes` (khung cho MỘT ghế dựng từ góc nhìn của ghế đó; khung cho cả bàn chỉ từ sự
  kiện công khai của luật — không bao giờ từ `CardDrawn`), `PhomClock`, `PhomWords`. Đăng ký: `CardTableHosting`.
- Migration **V070** (`Persistence/Sql/V070_phom.sql`, `20261027030000_Phom`): công tắc gid 8 chèn **ĐÓNG** + dòng `game.card_game (8)`.
  Nhà vận hành mở bằng trang admin (`Games.tsx` có tên "Phỏm"); lịch sử chơi gọi tên "Phỏm" (`HistoryRounds`).
- Test lớp game: `backend/tests/Platform.GameHost.Tests/Phom/` — `PhomGameTests` (luật bàn, chia, một ván kịch bản từng khung, máy
  đánh hộ, nối lại, ù), `PhomTableRunTests` (720 ván ở bàn thật qua `TableActor` — §11 và tiền, xem `NHAT-KY.md`), `PhomOnPostgresTests`
  (một ván trên sổ cái PostgreSQL thật); kiến trúc: `backend/tests/Platform.Architecture.Tests/PhomPlugInTests.cs`.
