# Hợp đồng dây — Sâm Lốc (gid 2)

Ngày: 2026-10-26 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng dây giữa client Sâm Lốc và server: phần riêng của Sâm, mỗi ô dẫn dòng client.

**Mục lục:** 1. Danh tính, lệnh, lá bài · 2. Danh sách bàn · 3. `202` · 4. Lệnh client gửi · 5. Khung server gửi (700–703, 701) ·
6. Sự kiện luật → khung · 7. Thời gian · 8. Luật đã chốt · 9. Câu chữ · 10. Phép thử client · 11. Khác Go88.

Kế hoạch: chủ dự án duyệt 2026-10-26 (luật S1–S13 "theo đề xuất"). Sâm là game thứ hai của **khung bàn
bài** (`docs/THIET-KE-P6.md` §5.1); tệp này chỉ ghi phần **riêng của Sâm**. Phần dùng chung — vận chuyển, sảnh và số bể, vào /
rời phòng, gắn socket–ghế, `200` / `203` / `5`, nối lại, chat và "Báo quây" — là của khung, như `docs/HOP-DONG-TIEN-LEN.md`
§1–§3, §5, §7, §11 đã viết; ở đây chỉ dẫn dòng client Sâm cho những chỗ đó và ghi chỗ nào Sâm khác.

**Trạng thái:** hợp đồng + **phép thử client thật** (§10: sáu probe, hai bộ mã, 12/12 lượt đúng như ghi — 2026-10-26). Đã có
**luật thuần** (`backend/src/Games.SamLoc`), máy đối chứng `tools/sam-diff`, khung dây (`Platform.Protocol/SamLoc`), lớp cắm
vào bàn (`Platform.GameHost/Games/SamLoc`) và migration V051 (nhánh `game/sam` trên tag `p6-framework`, chưa gộp). `tfbs` có trong
mọi `202` của bàn Sâm qua `ITableGame.Snapshot` (§3.1).

**Nguồn:** mã client ở `Client/assets/`, người lập tự mở ngày 2026-10-26. Ký hiệu:
- **[TỰ ĐỊNH NGHĨA]** — giá trị client không đọc; server này tự chọn và sẽ ghim bằng khung vàng.
- **[SUY LUẬN]** — suy từ mã, chưa thấy chạy. **(Pn)** — hành vi **đã thấy chạy** ở phép thử Pn (§10): client thật (bản build
  `Client/build/web-mobile`), server giả `e2e/stub/sam-world.mjs`, cả hai bộ mã.
- **[GO88]** — đối chứng với `_ke-thua/tai-lieu-cu/GO88-SAMLOC-HOP-DONG.md`: bắt gói của client **Go88** (khác client của ta),
  chỉ dùng làm đối chứng, không làm nguồn.

| Viết tắt | Tệp |
|---|---|
| SFS | `sam/_restored_scripts/r000/SamFullScreenGameView.ts` (màn bàn Sâm) |
| SCL | `base/_restored_scripts/r003/Sam_CardLib.ts` (luật tổ hợp phía client) |
| MBC | `base/_restored_scripts/r003/MauBinh_CardLib.ts` (`GameCard.decodeCard`) |
| GPM | `lobby/_restored_scripts/r000/GamePlayManager.ts` |
| DEF | `base/_restored_scripts/r000/Define.ts` |
| TLV / TVC | `base-tableview/_restored_scripts/r000/{TableListView,TableViewController}.ts` |
| GBPV | `base-card-game/_restored_scripts/r000/GameBaiPlayerView.ts` |
| IMG | `base-tableview/data/sprites/luatchoi/lc_sam.png` (ảnh luật) |
| PRF | `sam/data/prefab_sam.prefab` (vị trí các ghế) |

---

## 1. Danh tính game, lệnh, lá bài

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| `gid` | **2** (`GameID.SAM`) | DEF:355 |
| Cảnh | bundle `sam`, nạp từ danh sách bàn | TVC:335-339 |
| S→C | **700** chia · **701** kết ván · **702** "Huỷ Sâm" · **703** lượt (mở ván / đánh / bỏ lượt) | DEF:1291-1299; SFS:772-834 |
| C→S | **704** `{ib}` báo / không báo Sâm · **705** `{cs}` đánh · **706** bỏ lượt | DEF:1295-1298; GPM:362-386 |
| Khung chung | `202` `200` `203` `5` `102` `106` `1` `100` `310` `303` `7` — như Tiến Lên | SFS:573-628, 673-771, 835-844 |
| Lá bài | `code = (mặt − 1) × 4 + chất`, A = mặt 1, chất ♠0 ♣1 ♦2 ♥3; Sâm đọc 2 là hạng 15, A là 14 — **trùng mã Tiến Lên** | MBC:46-52; SFS:140, 930, 1222 |

Lệnh của Sâm đi trong khung phòng `[5,"Simms",rid,{cmd,…}]`, **không mang gid**: 703 chỉ có nghĩa này ở bàn Sâm (CLAUDE.md §8 —
server định tuyến socket → bàn → game → `cmd`). Game khai `RoomCommands = {704, 705, 706}`; `5`, `102`, `106` là của khung.

---

## 2. Danh sách bàn và vào bàn

| Ô | Sâm | Nguồn |
|---|---|---|
| Số ghế `Mu` | **2** (công tắc "solo") hoặc **5** — Tiến Lên là 2 / 4 | TLV:285-290 |
| Mức cược | đúng 15 ô `100 … 10.000.000`, như Tiến Lên | TLV:414 |
| Bố cục | `Mu == 2` ⇒ một đối thủ ở giữa trên, ẩn nút "Báo quây"; khác ⇒ bốn đối thủ | SFS:1488-1495 |
| Chiều đánh | ghế tăng dần = **ngược chiều kim đồng hồ** ở mọi `mySit` (ghế kế bên phải, rồi trên-phải, trên-trái, trái) | SFS:1501-1562; PRF (`opponent-001` −265,294 · `002` −559,118 · `003` 568,118 · `004` 282,295) |
| Tiền tối thiểu để ngồi | = tiền giữ của bàn: **45 × b** (bàn 2), **90 × b** (bàn 5) — `HoldFor(b, Mu)` | `Games.SamLoc.Settlement.MaximumLoss` |

Lệnh sảnh `300` / `313` / `308` / `307`, số bể, `ri`, `lr`: của khung (`HOP-DONG-TIEN-LEN.md` §2), không có gì riêng.

---

## 3. `202` — ảnh chụp bàn ở bàn Sâm

Cùng handler với Tiến Lên (SFS:674-748), thêm ba thứ: `tfbs`, ý nghĩa riêng của `gS` 3 / 4, và hai ô dòng `ib`, `icbs`.

```
chờ:       [5,{"cmd":202,"b":1000,"gS":1,"rmT":0,"aid":1,"Mu":5,"hpwd":false,"tfeg":5000,"tfbs":10000,"ps":[…]}]
đang hỏi:  [5,{"cmd":202,…,"gS":3,"rmT":7400,"tfbs":10000,"re":1,"ldc":[],"ps":[
              {…,"uid":"1001","pS":1,"rmC":10,"icbs":true},
              {…,"uid":"1002","pS":1,"rmC":10,"cs":[8,13,…]}]}]
đang đánh: [5,{"cmd":202,…,"gS":4,"rmT":14500,"tfbs":10000,"re":1,"ldc":[20,21],"ps":[
              {…,"uid":"1001","pS":2,"rmC":7,"ib":true},
              {…,"uid":"1002","pS":3,"rmC":4,"cs":[9,30,43,5]}]}]
```

### 3.1 Ô cấp bàn — phần khác Tiến Lên

| Ô | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|
| `tfbs` | `_thoiGianBaoSam = tfbs / 1000`: độ dài thanh đếm ngược của nút Sâm / Không Sâm, ở **mọi** ván sau đó | thanh đếm `NaN` (`Math.round(NaN)`, tiến độ `NaN / NaN`) | SFS:691-693, 1347-1354, 869-876 |
| `gS` | `3` hoặc `4` ⇒ `VIEWING`; **3 = đang hỏi "Báo Sâm?"** ⇒ `setBaoSamState`; **4 = đang đánh** ⇒ hiện "Báo Sâm" ở dòng có `ib` | `gS 3` giữa lúc đánh ⇒ dòng có `icbs` hiện "Huỷ Sâm", người tới lượt thấy lại nút Sâm | SFS:685-686, 731-746 |
| `rmT` | nối lại: thời gian còn lại (giây, chặn trên 20) — của **lượt** khi `gS 4`, của **thanh báo Sâm** khi `gS 3` (`setBaoSamState` dùng chính `remainingTime`) | `NaN` | SFS:679-680, 869-870, 975-976 |

- **`tfbs` phải có ở MỌI `202` của bàn Sâm**, kể cả dạng chờ và dạng ngồi xem mà khung dựng — người chơi vào bàn bằng một `202`
  thường rồi mới được chia. Khung hiện **không có chỗ** cho ô của game trong `202` thường (`TableFrames.Snapshot`): lead đang
  dựng điểm cắm đó trong gói `p6-framework`; Sâm khai `tfbs` qua nó, không sửa khung (chỉ thị lead 2026-10-26). Giá trị: **10.000**
  [TỰ ĐỊNH NGHĨA; GO88 đo `tfbs=10000` 6/6 lần].
- `gS` [TỰ ĐỊNH NGHĨA trên nền client]: **1** bàn chờ / đang hiện kết quả; **3** đang hỏi "Báo Sâm?"; **4** đang đánh. Dạng nối lại
  của ghế được chia do game dựng nên mang đúng 3 hoặc 4. **Dạng ngồi xem** (từ 2026-11-02; `SamLocFrames.WatchSnapshot`) là
  dạng nối lại với tay bài **rỗng** ở dòng của người xem, `gS` thật (3 / 4): lưng bài từng ghế, bài trên bàn, `icbs` / `ib` như
  bàn đã được báo — một "Báo Sâm" lúc đang hỏi KHÔNG hiện (703 mở ván mới báo; `Round.PublicOf`). **Vá client #22** (SFS:910,
  981, 1120): tay rỗng ⇒ trang giữ `VIEWING` — không nút Sâm, rời được ngay, avatar không dời, vòng bài kết thúc sau ít hơn một
  lần bỏ lượt. Trước 2026-11-02: dạng trơn của khung, `3` suốt ván, không lá nào (P3-f).
- `tfeg`: **5.000** như Tiến Lên (quyết định L6 của lead cho khung). [GO88 đo 2.000 — chỉ để đối chứng.]

### 3.2 Dòng `ps[i]` — phần khác Tiến Lên

| Ô | Client làm gì | Nguồn |
|---|---|---|
| `icbs` | `gS 3`: dòng có `icbs` hiện chữ "Huỷ Sâm" (`baoSamResponse(uid, false)`), và nếu là mình thì ẩn hai nút | SFS:862, 882-892 |
| `ib` | `gS 4`: dòng **đầu tiên** có `ib` hiện "Báo Sâm" — người đã báo | SFS:731-738, 739-746 |
| `pS`, `rmC`, `cs` | như Tiến Lên: 3 tới lượt, 2 đã bỏ lượt trong vòng, `rmC` số lưng bài, `cs` chỉ ở dòng của người nhận | SFS:705-717, 722-729, 911-941; GBPV:78-88 |

- `icbs` [TỰ ĐỊNH NGHĨA]: `true` **chỉ** ở dòng ghế đã chọn "Không Sâm" — không gửi ở dòng nào khác (client đọc theo kiểu
  truthy). Khi có người báo thì việc hỏi kết thúc ngay — nhưng không sớm hơn hoạt cảnh chia (§5.4) — nên không bao giờ có `gS 3`
  kèm `ib`.
- Người **báo** trong lúc hoạt cảnh chia (≤ 2,5 s đầu, việc hỏi đã xong nhưng ván chưa mở): một ghế nối lại đúng lúc đó nhận `gS 3`
  và dòng người báo **không** mang `ib` lẫn `icbs` — "Báo Sâm" chỉ được nói ở `703` mở ván; `rmT` cũng không rút ngắn vì lời báo đó
  (chỉ rút khi ghế ấy biết việc hỏi đã xong: chính nó báo, hoặc nó đã trả lời và mọi ghế khác đều có `702`). Bấm lại nút Sâm lúc ấy
  ⇒ lời từ chối §9 f/g.
- `ib` [TỰ ĐỊNH NGHĨA]: `true` chỉ ở dòng người báo, chỉ trong `gS 4`.
- `pS` lúc đang hỏi: mọi ghế được chia là **1** (không ai tới lượt) — `pS 3` khi đang hỏi sẽ làm client chạy thanh lượt.

---

## 4. Lệnh client gửi

| Lệnh | Thân | Khi nào client gửi | Nguồn |
|---|---|---|---|
| **704** | `{cmd:704, ib:true}` "Báo Sâm" · `{cmd:704, ib:false}` "Không Sâm" | bấm một trong hai nút (hiện khi lá thứ mười chia xong — §5.1); bấm xong hai nút ẩn ngay, không chờ server | SFS:437-447, 479-481; GPM:362-369 |
| **705** | `{cmd:705, cs:[mã lá, …]}` | bấm ĐÁNH BÀI với các lá đang chọn, theo thứ tự chọn | SFS:453-472, 487-492; GPM:379-386 |
| **706** | `{cmd:706}` | bấm BỎ LƯỢT | SFS:449-451, 483-485; GPM:371-377 |

**Server đọc thân như đọc dữ liệu thù địch** (`ITableRound.Handle` toàn phần): `ib` phải là `true`/`false` thật; `cs` là mảng
1–10 số nguyên 0–51; mọi thứ khác là lời từ chối `[5,{cmd:1,mgs}]`. Ở bàn Sâm client **hiện** `cmd 1` thành toast (SFS:835-837) —
khác Go88, nơi màn Sâm nuốt mọi lỗi [GO88 §7.1].

Nút ĐÁNH BÀI của client (SFS:467-469) chấp nhận: một lá (đánh đầu vòng, hoặc theo một lá — **chỉ so độ dài, không so hạng**);
từ hai lá: đôi, xám, tứ quý, sảnh, hoặc hai tứ quý — và khi đang theo thì `getRecommendCards(bàn, chọn)` phải trả đủ số lá đã
chọn. Server xét lại mọi nước (§8): một lá thấp hơn, hoặc hai tứ quý đánh đầu vòng, bị từ chối.

---

## 5. Khung server gửi

### 5.1 `700` — chia bài (riêng từng ghế)

```
[5,{"cmd":700,"cs":[8,13,17,22,26,31,36,40,45,50],"lpi":["1001","1002","1003"]}]
```

| Ô | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|
| `cs` | **mười** mã của người nhận, vẽ theo thứ tự mảng; khi lá thứ **mười** bay xong mới hiện nút Sâm / Không Sâm và thanh `tfbs` | ít hơn 10 ⇒ không bao giờ hiện nút | SFS:774, 1288-1311, 1340-1356 |
| `lpi` | mọi ghế được chia (cả mình): mỗi ghế khác được mười lưng bài; thứ tự không quan trọng | TypeError | SFS:775, 1313-1329 |
| `ps` | đọc nếu có rồi **bỏ** (đối số không dùng của `startGame`) | — (không gửi) | SFS:776-778, 1282 |

- **Không có `tP`**: không khung nào nói ai đi đầu cho tới `703` mở ván (§5.4). [GO88 cũng vậy.]
- `700` tới khi client còn `PLAYING` ⇒ client tự nối lại (SFS:773) — như Tiến Lên: không chia khi trang còn hiện kết quả.
- `cs` xếp **lá yếu trước** (thứ tự `Card.Order`); client không tự xếp tay bài lúc chia.

### 5.2 `702` — một ghế chọn "Không Sâm" (cho cả bàn)

```
[5,{"cmd":702,"uid":"1002"}]
```
Client hiện "Huỷ Sâm" ở ghế đó; nếu là mình thì ẩn hai nút (SFS:831-834, 882-892). Gửi **ngay** khi nhận `704 {ib:false}`,
cho mọi người ở bàn (người ngồi xem cũng được — không lộ gì). [GO88: kèm `dn`; client ta không đọc.]

### 5.3 `704 {ib:true}` không có khung riêng

Người báo được biết qua `703` mở ván (`tP.ib`). Từ lúc có người báo, không ai báo được nữa (lời từ chối); "Không Sâm" của ghế
khác vẫn nhận (nút của họ còn hiện tới `703`).

### 5.4 `703` mở ván — hết hỏi, người đi đầu

```
[5,{"cmd":703,"tP":{"uid":"1002"}}]              không ai báo
[5,{"cmd":703,"tP":{"uid":"1001","ib":true}}]    ghế 1001 đã báo Sâm và đi đầu
```

| Ô | Client làm gì | Nguồn |
|---|---|---|
| (không `fP`) | nhánh mở ván: tắt thanh `tfbs`, ẩn nút Sâm, `nextTurn(tP.uid)` — người đi đầu được nút ĐÁNH, **không** có nút BỎ LƯỢT | SFS:784-791, 1373-1395 |
| `tP.ib` | **có mặt** (bất kể giá trị) ⇒ hiện "Báo Sâm" ở ghế đó | SFS:786 |

- `ib` chỉ gửi khi người đi đầu **đã báo** — `ib:false` cũng làm client hiện "Báo Sâm".
- Người đi đầu: người báo; không ai báo thì **người thắng ván trước ở bàn này** nếu còn được chia, ván đầu (hoặc người đó đã đi)
  thì rút ngẫu nhiên (chủ dự án, S10) — `Games.SamLoc.Deal.FirstSeat`.
- 🔴 **Không gửi trước khi hoạt cảnh chia bài của client xong.** Lá thứ mười hạ xuống ⇒ `finishPhatBai` **bật lại** hai nút Sâm
  và thanh `tfbs` nếu client đang `PLAYING` (SFS:1340-1356) — một `703` tới sớm hơn để lại nút Sâm giữa lúc đánh. Server giữ cửa
  sổ hỏi ít nhất bằng hoạt cảnh chia (§7) dù mọi ghế đã trả lời. **(P1-b)**: `703` gửi 0,4 s sau `700` ⇒ khi lá thứ mười hạ
  (1,42 s) hai nút Sâm và thanh bật lại **đè lên ĐÁNH BÀI**, và **còn nguyên sau kết quả, sang lúc chờ ván sau** — client chỉ tắt
  chúng ở `nextTurn`, `baoSamResponse`, khi bấm, và `initUI`. [GO88 §7.2 gặp đúng loại lỗi này.]
- Hết hỏi khi: có người báo, **hoặc** mọi ghế đã trả lời, **hoặc** hết giờ (ghế im lặng = không báo) — và không sớm hơn hoạt
  cảnh chia. Máy không bao giờ báo Sâm thay ai.

### 5.5 `703` một nước đánh / một lần bỏ lượt

```
[5,{"cmd":703,"fP":{"uid":"1001","pS":1,"dCs":[20,21]},"tP":{"uid":"1002"}}]           đánh
[5,{"cmd":703,"fP":{"uid":"1003","pS":1,"dCs":[36,37,38,39],"mX":10000},"tP":{"uid":"1001"}}]   tứ quý chém 2 (b = 1.000)
[5,{"cmd":703,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1003"}}]                         bỏ lượt
```

| Ô | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|
| `fP.pS` | **1** đánh · **2** bỏ lượt; giá trị khác: chỉ ẩn nút | bài không lên bàn, không chữ "Bỏ" | SFS:792-811 |
| `fP.dCs` | lá vừa đánh; client tự xếp (`sortVector2`) để vẽ | `pS 1` thiếu `dCs` ⇒ TypeError | SFS:794, 1220-1225 |
| `fP.mX` | **> 0** ⇒ "+mX" ở người vừa đánh, "−mX" ở **người đánh trước gần nhất** (`lastPlayingUserId`), 3 s; không đổi số dư | — | SFS:799, 1196-1211 |
| `tP.uid` | người tới lượt: thanh 20 s; là mình thì nút ĐÁNH, nút BỎ LƯỢT trừ khi đầu vòng | — | SFS:796, 808-810, 1378-1395 |
| `fP.rfu` | có mặt ⇒ đọc `rfu` **cấp ngoài** (không có) rồi gọi hàm rỗng | TypeError | SFS:799-805, 1278-1280 |

- `mX` **chỉ** ở nước tứ quý (hoặc hai tứ quý) chém 2 trong ván không ai báo: giá × mức cược = 10 × b mỗi lá 2 (S8). Người bị
  chém luôn là người đánh trước gần nhất (lá 2 nằm trên bàn) ⇒ hiệu ứng đúng người. Không bao giờ gửi `rfu`, `lm`.
- **Vòng mới không có khung**: client tự xoá bàn khi số lần bỏ lượt đếm được ≥ số đối thủ còn bài (SFS:1116-1122). Ở Sâm ván kết
  thúc ngay khi có người hết bài nên ngưỡng luôn là "số ghế − 1"; server reset vòng đúng lúc đó vì bỏ lượt là **ra khỏi vòng**
  (đã kiểm trên 10.000 ván ngẫu nhiên — `RoundPropertyTests`).
- Nước **kết thúc ván** không có `703`: nó đi trong `701` (§5.6).
- "Báo 1" là chữ client **tự** hiện khi một đối thủ còn một lá (SFS:850-856, 1271, 1574): không khung nào.

### 5.6 `701` — kết ván

Gửi **sau** khi giao dịch quyết toán đã `COMMIT` (`RoundEnd.Result`): `m`, `mX` là thứ giao dịch đã ghi.

```
ván có đánh:  [5,{"cmd":701,"fP":{"uid":"1002","dCs":[44],"m":512000,"mX":9800,"lt":0},
                 "ps":[{"uid":"1001","m":95000,"mX":-5000,"cs":[8,9,13,30,44],"lt":4},
                       {"uid":"1003","m":40000,"mX":-5000,"cs":[…10 lá…],"lt":2}]}]
ăn trắng:     [5,{"cmd":701,"ps":[{"uid":"1001","m":…,"mX":-20000,"cs":[…10…]},
                                   {"uid":"1002","m":…,"mX":19600,"cs":[…10…],"wcr":2}]}]
```

| Ô | Client làm gì | Nguồn |
|---|---|---|
| `fP` | có ⇒ ván có đánh: vẽ `fP.dCs` như một nước của `fP.uid` rồi coi `fP` là **dòng kết quả đầu tiên**; không có ⇒ **ăn trắng**: client tự chạy hoạt cảnh chia từ `cs` của dòng mình rồi mới hiện kết quả | SFS:813-830 |
| `ps` | mỗi ghế được chia **khác `fP`** một dòng (ăn trắng: mọi ghế, cả người thắng) | SFS:824-829 |
| `mX` | số ròng của ghế cả ván (tiền chém gồm trong đó); dấu chọn hiệu ứng thắng / thua | SFS:997, 1005-1006 |
| `m` | số dư hiện dưới tên từ giờ | SFS:1003-1004 |
| `cs` | lá còn trên tay, lật ngửa cạnh ghế **khác** mình | SFS:1009-1094 |
| `lt` | chữ dưới ghế (bảng dưới) | SFS:1000, 1109-1114 |
| `wcr` | băng-rôn ăn trắng 1–6, chỉ ở dòng người thắng | SFS:1002, 1112 |
| `sm` | cấp ngoài: phát lại hiệu ứng chém của `fP`; ở dòng: thay cho `mX` — **không gửi** | SFS:820, 998 |

`lt` (`Games.SamLoc.ResultMark`, mã của client): chữ chỉ hiện khi dấu của `mX` hợp —

| `lt` | Chữ | Hiện khi | Ai |
|---|---|---|---|
| 5 | "Ăn Sâm" | `mX > 0` | người báo đã về |
| 6 | "Chặn Sâm" | `mX > 0` | người chặn người báo |
| 1 | "Bị Bắt Sâm" | `mX ≤ 0` | người báo bị chặn |
| 2 | "Cóng" | `mX ≤ 0` | người thua chưa đánh lá nào |
| 3 | "Đền" | `mX ≤ 0` | người về bằng lá 2 (S6); người giữ cửa (S7) |
| 4 | "Thối 2" | `mX ≤ 0` | người thua còn giữ lá 2 |
| 0 | — | | mọi ghế khác |

`wcr`: 1 Đồng Hoa · 2 Tứ Quý 2 · 3 "3 Xám" · 4 "5 Đôi" · 5 Sảnh Rồng · 6 Sảnh Rồng Đồng Hoa (`InstantWinKind`).

- **`fP` là ghế có nước kết thúc ván** — người về, hoặc người chặn người báo. Người chặn vẫn còn bài: dòng `fP` của họ có `cs`
  (chín lá nếu chặn bằng một lá) [GO88 §5: "fP = NGƯỜI THẮNG, không phải người về nhất"]. `fP` của người về không có `cs`.
- Ván "về bằng 2": `fP` là người về, `mX` **âm**, `lt 3` — đúng nghĩa "về nhất bằng 2 bị tính đền".
- Mọi ghế được chia có đúng một dòng (`fP` hoặc `ps`): ghế không có dòng giữ thanh lượt chạy mãi; ghế có hai dòng nhận hiệu ứng
  hai lần.
- Client hiện kết quả `tfeg` giây (ăn trắng: `tfeg + 2`), rồi về chờ (SFS:1096-1106).
- `lt` đi theo **lý do**, client lọc theo **dấu**: một ghế "Đền" (3) hay "Thối 2" (4) mà tiền chặt nhận được làm `mX` dương thì client
  không hiện chữ (SFS:1111) — tiền vẫn đúng; server không đổi `lt` theo dấu (vòng soát 2026-10-26 thấy 66 lần / 200.000 ván).

---

## 6. Sự kiện luật → khung

| Sự kiện (`Games.SamLoc`) | Khung | Ai nhận |
|---|---|---|
| `RoundStarted` | `700` | mỗi ghế được chia, **tay của chính nó** (`Narration.Private`) |
| `SamDeclined(seat)` | `702 {uid}` | cả bàn |
| `SamDeclared(seat)` | (không khung) — nói ở `703` mở ván | — |
| `PlayOpened(leader, declarer)` | `703 {tP:{uid, ib?}}` | cả bàn |
| `CardsPlayed` (+ `MoveResult.Chop`) | `703 {fP:{uid,pS:1,dCs,mX?}, tP}` | cả bàn |
| `TurnPassed` | `703 {fP:{uid,pS:2}, tP}` | cả bàn |
| `TrickReset` | (không khung) | — |
| `RoundFinished` | `701` qua `RoundEnd.Result`, **sau** quyết toán | cả bàn |

---

## 7. Thời gian

| Hằng | Giá trị | Nguồn / lý do |
|---|---|---|
| Hoạt cảnh chia | **1,42 s** từ `700` tới lúc lá thứ mười hạ và nút Sâm hiện (P1-a, máy này, hai bộ mã) — server tính **2,5 s** như Tiến Lên | SFS:1304-1311; P1 |
| Thanh báo Sâm | `tfbs` = 10 s ⇒ client chạy thanh `round(tfbs)` nhịp × 0,8 s + 0,8 s: cạn sau **8,78–8,79 s** (P1-a); cạn rồi client không làm gì, không gửi gì | SFS:1347-1354; P1 |
| Cửa sổ hỏi của server | hai đồng hồ của cả bàn: **2,5 s** (hoạt cảnh chia — không bao giờ mở ván sớm hơn) rồi, nếu còn ghế chưa trả lời, **9,8 s** (tới khi thanh cạn + 1 s biên ⇒ muộn nhất **12,3 s** sau `700`); trong đồng hồ thứ hai, câu trả lời làm xong việc hỏi mở ván ngay (`SamLocClock`, `SamLocRound`) | §5.4 |
| Lượt | thanh **20 s** là hằng trong mã (không lấy từ khung); server: 20 s + 1 s biên rồi máy đánh hộ | SFS:1379, 1389 |
| Nối lại | `gS 4`: `rmT` = phần còn lại của lượt − 1 s biên, chặn trên 20.000. `gS 3`: thanh chạy `round(rmT/1000)` nhịp + nhịp cuối, mỗi nhịp 0,8 s ⇒ server gửi số giây nguyên lớn nhất mà thanh cạn trước khi hết hỏi ít nhất 1 s (`SamLocClock.DeclareBarLeft`), chặn trên 10.000 | SFS:869-876, 975-976 |
| `tfeg` | 5 s: từ `701` tới lúc client về chờ **5,36–5,40 s**; ăn trắng (hoạt cảnh chia + `tfeg` + 2 s) **8,80–8,81 s** (P4) | SFS:688-690, 1099; P4 |

Máy đánh hộ (ghế hết giờ): đi đầu ⇒ lá thấp nhất; theo ⇒ bỏ lượt — **trừ** khi ghế kế còn một lá, chưa bỏ lượt, trong ván không
ai báo: đi đầu thì lá cao nhất, theo một lá lẻ mà có lá lớn hơn thì đánh lá cao nhất — để máy không bao giờ gây lỗi "người giữ cửa"
thay người vắng; và không bao giờ đánh lá cuối là lá 2 khi được bỏ lượt (lựa chọn của agent, chủ dự án duyệt 2026-10-28; `Round.TimeoutMove`;
`THIET-KE-SAM-LOC.md` §5). Máy không báo Sâm.

---

## 8. Luật — đã chốt (chủ dự án S1–S13, 2026-10-26)

Mã: `backend/src/Games.SamLoc/` (`Combination`, `Round`, `Settlement`, `InstantWin`). Tóm tắt:

- **Chặn** (SCL:159-304, IMG): lá lẻ hạng cao hơn (chất không bao giờ tính); **heo lẻ chỉ tứ quý chặn**; đôi / xám / tứ quý hạng
  cao hơn; **đôi heo chỉ hai tứ quý chặn**; sảnh cùng độ dài, lá thấp nhất lớn hơn, `A23 < 234 < … < QKA`, không vòng `K-A-2`.
  Hai tứ quý không đánh đầu vòng (S12). Không có đôi thông.
- **Vòng**: bỏ lượt là ra khỏi vòng; mọi người khác bỏ ⇒ người đánh cuối đi tiếp. **Ván kết thúc khi người đầu tiên hết bài**
  (không có nhì, ba).
- **Tiền** (× mức cược, mỗi lá = 1 lần cược): thua thường trả số lá còn · cóng 15 · mỗi lá 2 còn giữ +10 · về bằng 2 ⇒ người về
  trả mỗi người 15 · người giữ cửa (ghế liền trước người còn 1 lá, đi đầu bằng lá lẻ không phải lá lớn nhất hoặc bỏ lượt khi có
  lá chặn được lá lẻ trên bàn, và người kia về ngay nước sau) ⇒ trả 15 × số người thua, người khác không trả · báo Sâm về ⇒ mỗi
  người trả 20 · bị chặn ⇒ người báo trả người chặn 20 × (số người − 1) · ăn trắng ⇒ mỗi người trả 20 · tứ quý chém 2 ⇒ 10 mỗi
  lá 2, tính ngay, trả trong quyết toán. Ván có người báo: chỉ tính 20 lá. **Phế 2%** phần mỗi ghế nhận lúc kết ván, làm tròn
  xuống; **không phế tiền chém**.
- **Tiền giữ** mỗi ghế lúc chia (`HoldFor`): **45 / 60 / 75 / 90 lá** cho 2 / 3 / 4 / 5 ghế được chia — đã chứng minh không ghế
  nào nợ quá (`MaximumLossTests`), và ván chơi thật chạm đúng trần ở 2 và 5 ghế.

Chỗ client và server khác nhau — có chủ ý, server thắng:

| # | Client | Server |
|---|---|---|
| X1 | theo một lá: nút ĐÁNH chỉ so **độ dài** (SFS:469) — gửi được lá thấp hơn (nếu chọn được) | từ chối "Bài đánh không hợp lệ!" |
| X2 | hai tứ quý được gửi cả khi đầu vòng (SFS:467) | từ chối (S12) |

Máy đối chứng (`tools/sam-diff`) chạy chính `Sam_CardLib` đã phát hành và so với luật C# trên hàng chục nghìn ca: mọi khác biệt
ngoài X1, X2 là lỗi.

---

## 9. Câu chữ người chơi thấy (chủ dự án duyệt 2026-10-26)

| # | Khi | Câu |
|---|---|---|
| a | đánh / bỏ lượt khi chưa tới lượt | "Chưa tới lượt của bạn." (như Tiến Lên) |
| b | lá không hợp lệ, không chặn được, hai tứ quý đầu vòng | "Bài đánh không hợp lệ!" (câu của chính client, SFS:467-469) |
| c | bỏ lượt khi đang đi đầu | "Bạn đang được đánh trước, hãy ra bài." (như Tiến Lên) |
| d | đánh khi đang hỏi "Báo Sâm?" | "Đang chờ báo Sâm, chưa đánh được." |
| e | báo / không báo khi đã hết giờ hỏi | "Đã hết thời gian báo Sâm." |
| f | báo Sâm khi đã có người báo | "Đã có người báo Sâm." |
| g | trả lời lần hai | "Bạn đã chọn rồi." |

---

## 10. Phép thử client (client thật + server giả)

`node e2e/sam-probes/run.mjs [P1 …] [--codec msgpack|json|both]` — bản build thật của client trong Chromium (Playwright), server
giả `e2e/stub/sam-world.mjs` (kế thừa thế giới của Tiến Lên, không sửa nó), bấm thật vào nút. **Chạy 2026-10-26: 12/12 lượt (sáu
probe × hai bộ mã) AS RECORDED**, 36 hành vi mỗi bộ mã. Đột biến của chính các probe (stub sai có chủ ý) đều bị bắt: `tP.ib:false`
khi không ai báo ⇒ P5 CHANGED (client hiện "Báo Sâm"); chia 9 lá ⇒ P1 CHANGED (nút Sâm không bao giờ hiện).

| # | Đã thấy | Hệ quả cho server |
|---|---|---|
| P1 | 10 lá hạ sau 1,42 s ⇒ nút Sâm + thanh; thanh cạn sau 8,8 s, client không tự làm gì; "Không Sâm" gửi `704 {ib:false}` và ẩn nút ngay, "Báo Sâm" gửi `{ib:true}`; `702` của mình ⇒ "Huỷ Sâm"; `703` mở ván ⇒ tắt thanh, đồng hồ người đi đầu; `703 {ib:true}` cho mình ⇒ "Báo Sâm", ĐÁNH BÀI, không BỎ LƯỢT. `703` tới **trước** lá thứ mười ⇒ nút Sâm bật lại giữa ván và sót sang ván sau | cửa sổ hỏi không bao giờ đóng sớm hơn hoạt cảnh chia (§5.4) |
| P2 | `202` thiếu `tfbs` ⇒ `_thoiGianBaoSam` = NaN, thanh hiện NaN và không chạy (nút vẫn hiện) | cần điểm cắm ô game của khung cho `202` (§3.1) |
| P3 | nối lại ở `gS 3`: bài, nút Sâm, thanh chạy tiếp từ `rmT`; `icbs` ⇒ "Huỷ Sâm", nút mình tắt; `gS 4` + `ib` ⇒ "Báo Sâm" ở người báo, đồng hồ `pS 3`; người ngồi xem (`gS 3` không `re`) ⇒ không nút, không thanh; **`gS 3` gửi giữa lúc đánh ⇒ nút Sâm + thanh bật lại đè ĐÁNH BÀI** | nối lại lúc đánh phải là `gS 4`; `rmT` lúc hỏi = phần còn lại của thanh |
| P4 | đủ `lt` 1–6 hiện đúng chữ ở đúng ghế theo dấu `mX`; người chặn là `fP` (nước của nó được vẽ rồi là dòng kết quả đầu); `701` không `fP` ⇒ client tự chia rồi hiện "Tứ Quý 2" (`wcr 2`) | §5.6 đúng như viết |
| P5 | `702` của ghế khác ⇒ "Huỷ Sâm" ở ghế đó, nút mình còn; `703` mở ván không `ib` ⇒ không chữ "Báo Sâm"; `fP.mX` 10.000 ⇒ +10.000 ở người chém, −10.000 ở người đánh lá 2; bàn 2 người một lần bỏ lượt ⇒ client tự xoá bàn | §5.2–5.5 đúng như viết |
| P6 | bàn 5: `mySit` 4 ⇒ ghế 0 phải (`opponent-003`), 1 trên-phải (`004`), 2 trên-trái (`001`), 3 trái (`002`) — ngược chiều kim đồng hồ; chia 5 ghế ⇒ mỗi ghế khác 10 lưng bài | §2 đúng như viết |

## 11. Khác với bản bắt gói Go88 (`_ke-thua/tai-lieu-cu/GO88-SAMLOC-HOP-DONG.md`)

| Go88 | Client của ta (Sunwin) |
|---|---|
| Màn Sâm nuốt mọi `cmd 1` (§7.1) | hiện toast (SFS:835-837) |
| Đôi heo: không gì chặn được (§8.1) | hai tứ quý chặn được (SCL:174, 325-347) |
| Có ba / bốn đôi thông (§8.1) | không có đôi thông nào (SCL; SFS:467) |
| `703` bỏ lượt mang `dCs` cũ (§5) | client không đọc `dCs` khi `pS 2` (SFS:806-810) — không gửi |
| Luật tiền chưa tách được (§6) | chủ dự án chốt S1–S13 (§8) |
| `tfeg` 2.000 | 5.000 (lead, khung) |
