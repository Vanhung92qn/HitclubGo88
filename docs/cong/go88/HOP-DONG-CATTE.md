# Hợp đồng dây — Catte (Go88, Hitclub; gid client 18 ↔ mã chuẩn 603)

Ngày: 2026-12-17 · Trạng thái: HIỆN HÀNH — dây trong bàn Catte của client đời B và luật server chơi theo. Catte là họ game mới, không
có ở Sunwin; mã chuẩn **603** do lead cấp (`docs/cong/README.md` §5: họ mới của cổng lấy 601–999). Phiếu làn cấp 5003; lead đổi
thành 603 ngày 2026-12-17 sau khi bài PG thật C6 cho thấy số pool của bàn bài chỉ mang game < 4096 (`PoolNumber.MostGames`): tạo bàn
5003 đóng socket.

Khung bàn chung (sảnh, đặt phòng, vào / ra, dòng ghế, `200`, `203`, `204`, `5`, chat, lỗi, vào lại) ở hợp đồng khung bàn đời B
[`HOP-DONG-BAN-CHOI.md`](HOP-DONG-BAN-CHOI.md) và thiết kế [`THIET-KE-BAN-CHOI.md`](THIET-KE-BAN-CHOI.md). Ở đây chỉ ghi Catte dùng
chúng thế nào, cộng phần riêng của Catte.

Mục lục: 0 Tóm tắt · 1 Vận chuyển, gid, sảnh · 2 Phần của khung bàn chung · 3 Lá bài · 4 Luật · 5 `1800` · 6 `1802` · 7 `1801` ·
8 `202` · 9 Lệnh client gửi · 10 Lỗi · 11 Lá úp — ai thấy gì · 12 Tiền · 13 Thời gian · 14 Hành vi sẵn của client · 15 Hitclub khác
gì · 16 Việc phải làm · 17 Câu hỏi

**Nguồn.** Mã client dịch ngược, chỉ đọc: Go88 `C:\Hitclubgo88\Client\go88-m1` (HEAD `1fba74710`), Hitclub `C:\Hitclubgo88\Client\hitclub` (HEAD
`de367fd5c`), gốc `assets/`. Các tệp dẫn ở đây không đổi từ `d7158991d` / `4902cd4a6` tới hai HEAD trên [ĐO: `git diff --stat`].
Bundle `catte` của hai client giống hệt nhau sau khi thay `T[0-9]{3}` bằng `T###`, trừ thứ tự khai báo một thuộc tính ở CC:31-34
(§15); hai ảnh luật trùng từng byte [ĐO: diff, md5 2026-12-17]. Phía ta: worktree của làn, main `ee736fc91`.

Ký hiệu: **[ĐỌC]** người lập mở dòng đó ngày 2026-12-17 · **[ĐO]** đo bằng lệnh · **[SUY]** rút ra, chưa kiểm trên client chạy ·
**[ĐỊNH NGHĨA]** client và ảnh luật không ràng buộc, hợp đồng tự đặt (đề xuất, lead duyệt). Mọi dòng dẫn là [ĐỌC] trừ khi ghi khác.

Viết tắt (dòng của Go88; Hitclub ở cột phải):

| Viết tắt | Go88 | Hitclub |
|---|---|---|
| CC | `subgames/catte/scripts/T017/CatteController.ts` | `…/T016/CatteController.ts`, cùng dòng (trừ :31-34, §15) |
| CM · CR | `subgames/catte/scripts/T017/CatteMessage.ts` · `…/CatteRequest.ts` | `…/T016/…`, giống hệt [ĐO] |
| ẢNH | `resources/Help/luatCHoiCatte.png` (1195×671) | trùng từng byte [ĐO] |
| GC | `scripts/T606/GameController.ts` | cùng đường; :338 → :336, :352 → :350, :1086-1096 → :1082-1092 (HOP-DONG-BAN-CHOI §8) |
| GCM | `scripts/T606/GameConfigManager.ts` | cùng đường; :243 → :228 |
| GCS · PV | `scripts/T604/GameCardSprite.ts` · `scripts/T608/PlayerView.ts` | cùng đường, cùng dòng |
| MCH | `scripts/T642/MessageCardGameHandler.ts` | `scripts/T643/…`; bảng `GAME` cùng dòng |
| GBCF | `scripts/_bundle/GameBundleConfig.ts` | — (không mở) |
| BS | `scripts/T070/BaseScene.ts` | :382 → :393 |
| RC · TLRN · TBV | `scripts/T638/RoomController.ts` · `scripts/T638/TableListRoomChongQuayNew.ts` · `scripts/T631/TaoBanViewController.ts` | `scripts/T639/…` (RC :103 → :100; TLRN cùng dòng) · `scripts/T632/…`, cùng dòng |

---

## 0. Tóm tắt

1. **gid 18 ↔ 603**, chỉ dây đời B (`SimmsJsonTables`); dây Sunwin không có Catte. Bundle `catte`, cảnh `CatteScene` (GBCF:22, :164).
   Ô sảnh `vgcg_18` đã có trong `configLobby` của cả hai cổng (§1) ⇒ không phải sửa sảnh.
2. **Năm mã riêng** `1800`–`1804` (CM:2-6). Client chỉ gửi hai lệnh riêng: `1803` (lá ngửa: đánh, bắt, trưng, cúp) và `1804` (thiệp:
   lá úp), cả hai `{cs:[mã lá]}` (CR:28-41). Bắt đầu ván: lệnh `5` của chủ bàn (CC:952-954) ⇒ `StartPolicy.OwnerStarts`, như Tiến Lên.
3. **Bàn 2 ghế (solo) hoặc 6 ghế** (TBV:67-72; RC:103-106; TLRN:77-82). Mỗi người 6 lá. Vòng 1–4 là vòng tùng (đánh ngửa hoặc thiệp);
   sau vòng 4 ai không có tùng nào là **văng tùng**; vòng 5 là **trưng** (mọi người còn lại đánh ngửa); vòng 6 **xổ** lá cuối, máy tự
   làm, không ai gửi gì.
4. **Một người thắng ăn mọi người** (ẢNH). Ăn trắng lúc chia ⇒ ván kết ngay, không có `1800` (§4.2, §7.3).
5. **Tiền giữ theo ván** như mọi game bài đời B (khung giữ `HoldFor` lúc chia, quyết toán một giao dịch). Không kiểu tài khoản, không
   kiểu tham chiếu mới; đối soát là bộ `CardTablesReconciliation` sẵn có của mọi bàn bài (§12).
6. Không hũ, không lịch sử trong bàn. Chat đi khung chung (`102`); câu chat mẫu do client tự có (CC:552-554).
7. Ẩn danh: bàn 6 ghế ẩn danh như mọi bàn bài đời B (GCM:243; CC:84-88); bàn 2 ghế (`Mu: 2`) không ẩn danh (CC:556-559).

## 1. Vận chuyển, gid, sảnh

- Socket bài đời B. Lên: `[5,"Simms",rid,{cmd,…}]` (CR:20-22, :28-41); xuống `[5,{cmd,…}]` (HOP-DONG-BAN-CHOI §1).
- gid: `CATTE = 18` (MCH:82; `GameDefine.ts:19`), mã sảnh `vgcg_18` (MCH:128). Cảnh tải ở BS:382-383.
- Ô sảnh: `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/go88.configLobby.json:248`, `hitclub.configLobby.json:246` (có sẵn; ô hiện
  bất kể công tắc — quyết định C7b của khung). Bấm ô ⇒ danh sách bàn chống quay (RC:103-106 `isChongQuay = true`), hai thẻ: **SOLO**
  (2 ghế) và **6 người** (RC:105 `avtiveTab(true, …, true)`); thẻ mặc định SOLO, hoặc thẻ đã nhớ ở `localStorage["roomtype18"]`
  (TLRN:77-82). Tạo bàn: chọn 2 hoặc 6 ghế (TBV:67-72).
- Bảng gid đời B: thêm `new(18, 603)` vào `SocketDialects.SimmsJsonTables`
  (`backend/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs:145`). Không thêm gì vào bảng Sunwin.

## 2. Phần của khung bàn chung

Catte dùng nguyên khung (HOP-DONG-BAN-CHOI): danh sách bàn `300` (kiểu `TableListing.PoolsWithPlayers` như Tiến Lên — danh sách chống
quay), vào bàn `307` / `311`, đặt phòng `315` / `316`, `200`/`203`/`204` ghế vào ra, `5` sẵn sàng / chủ bàn bắt đầu, `205`, `102` chat,
`107`, `310`, `1` lỗi. Không có `699` (không mua chip: tiền giữ theo ván).

`CatteController` kế `GameController` **trực tiếp**, không qua `GameBaseController` (CC:21): mọi xử lý `202` của
Catte nằm ở CC:555-605 (§8).

Mức cược: 15 mức của Tiến Lên (100 … 10.000.000; `THIET-KE-BAN-CHOI.md` Q1). Phế 200 phần vạn (2 %) của tiền người thắng thu, như mọi
game bài (`Games.Phom/Settlement.cs:173`, `Games.TienLen/HeavyBombs/HeavyBombsRules.cs:48`).

## 3. Lá bài

- Mã lá 0–51: `S = mã % 4 + 1` (1 bích, 2 chuồn, 3 rô, 4 cơ), `N = ⌊mã / 4⌋ + 1`, `N = 1` đổi thành 14 (A) (GCS:126-142, :159-160).
  Ở Catte **2 giữ là 2** (GCS:139 loại `GAME.CATTE` khỏi phép đổi 2 → 15). Thứ tự: 2 < 3 < … < K < A (ẢNH: "Giá trị lá bài 2<3<…<K<A").
- Chất không xếp hạng: chỉ so lá **cùng chất** (ẢNH: "Cần ra bài theo chất nhưng giá trị lớn hơn người ra trước đó"; CC:691-705).
- `-1` = lá úp (thiệp) trên dây: client vẽ mặt sau (GCS:114-121, CC:224). Tên lá trong bong bóng: `getCardNameCatte` (GCS:162-164).

## 4. Luật

Ảnh luật (ẢNH) ràng buộc; chỗ nó im lặng thì theo hành vi client, còn lại [ĐỊNH NGHĨA]. Nguyên văn ẢNH (chép tay 2026-12-17):

> **HƯỚNG DẪN** — Giá trị lá bài 2<3<…<K<A · Chất ♥ ♦ ♣ ♠ · Cần ra bài theo chất nhưng giá trị lớn hơn người ra trước đó · Văng tùng
> vẫn giữ lá A sẽ bị phạt.
> **THUẬT NGỮ** — Ăn trắng: Tứ quý bất kỳ, 6 lá đồng chất, 6 lá có giá trị nhỏ hơn 6 · Tùng: lá bài mở có giá trị lớn nhất trong vòng
> chơi · Thiệp: lá bài úp có giá trị nhỏ hơn trong vòng chơi · Văng Tùng: úp bài cả 4 vòng chơi · Trưng: người có Tùng ở vòng 4 sẽ đi
> đầu ở vòng 5 · Xổ bài: người có bài giá trị lớn nhất trong vòng 5 sẽ xổ bài trước ở vòng 6.
> **CÁCH TÍNH TIỀN** — Người thắng sẽ ăn hết tiền những người còn lại · Ăn trắng: Ăn mỗi người chơi còn lại 12 lần tiền cược · Văng
> Tùng: thua tiền cược x8 · Cháy lá A: thua x2 tiền cược x số lá A · Thua ở vòng 6: tiền cược x (6 − Số Tùng) của người thua.

### 4.1 Ván, chia

- 2–6 người; bàn 2 hoặc 6 ghế (§1). Bộ 52 lá, mỗi người 6 lá (PV `initCatteCard`: 6 lá; CC:126-175), RNG mật mã (`CLAUDE.md` rule 15).
- Người đi đầu vòng 1 [ĐỊNH NGHĨA, như Phỏm]: người thắng ván trước nếu được chia ván này; không thì rút ngẫu nhiên.
- Thứ tự lượt: ghế tăng dần, vòng quanh, từ người đi đầu [SUY: client xếp vòng 6 theo `sit` tăng dần từ người xổ đầu, CC:419-430].

### 4.2 Ăn trắng (xét lúc chia)

Ba kiểu (ẢNH), số `wcr` của client (CC:1159-1192: hiệu ứng 1 = bài bé hơn 6, 2 = đồng chất, 3 = tứ quý):

| `wcr` | Kiểu | Điều kiện |
|---|---|---|
| 1 | 6 lá nhỏ hơn 6 | cả 6 lá thuộc 2, 3, 4, 5 (A là 14, không nhỏ) |
| 2 | đồng chất | cả 6 lá một chất |
| 3 | tứ quý | 4 lá cùng giá trong 6 lá |

Có người ăn trắng ⇒ ván kết ngay lúc chia: không đánh vòng nào, không có `1800`, chỉ `1801` dạng ăn trắng (§7.3). Người ăn trắng ăn
**12 × cược của mỗi người còn lại**. Nhiều người cùng ăn trắng (lead chốt, Q3): kiểu cao hơn thắng (tứ quý 3 > đồng chất 2 > nhỏ hơn 6 1);
cùng kiểu thì người gần người đi đầu hơn theo thứ tự lượt; chỉ dòng người thắng mang `wcr`. Client vẽ được nhiều hiệu ứng ăn trắng cùng
lúc (CC:1159-1192 nhân bản nút hiệu ứng khi nút đầu đang chạy) và coi mọi dòng `mX > 0` là thắng (CC:527-533), nên một người thắng là đủ
cho màn.

### 4.3 Vòng 1–4 (vòng tùng)

- Người đi đầu đánh **ngửa** một lá bất kỳ (`1803`). Không được thiệp khi đi đầu (client ẩn nút thiệp khi vòng chưa có lá, CC:669-676).
- Người sau, mỗi người một lá: **đánh ngửa** (`1803`, "Bắt") chỉ khi lá cùng chất với lá đi đầu và **lớn hơn mọi lá ngửa** đang có
  trong vòng (CC:691-705); hoặc **thiệp** (`1804`) một lá bất kỳ, úp. Client cho thiệp cả khi bắt được (CC:693-695); lead chốt: cho (Q4).
- **Tùng** của vòng = lá ngửa lớn nhất (cùng chất lá đi đầu). Chủ tùng đi đầu vòng sau và được tính một tùng.

### 4.4 Văng tùng, cháy A

- Hết vòng 4, ai **không có tùng nào** là văng tùng [SUY: ẢNH "úp bài cả 4 vòng chơi"; lá ngửa bị bắt cũng bị client lật úp, CC:289-296
  — nên "úp cả 4 vòng" = không giữ được tùng nào]. Người văng không chơi vòng 5, 6 (client khoá bài của mình, CC:195-203).
- Người văng thua **8 × cược**, cộng **2 × cược cho mỗi lá A còn giữ** (cháy A): lá A trong hai lá còn trên tay sau vòng 4; lá A đã thiệp
  thì không còn giữ (lead chốt, Q1).
- Chỉ còn **một** người không văng ⇒ người đó thắng ngay, không có vòng 5, 6 (client: CC:407-419, hiệu ứng "GietTung" CC:443-450).

### 4.5 Vòng 5 (trưng)

- Chủ tùng vòng 4 đi đầu ("Trưng", ẢNH). Mọi người còn lại (không văng), theo lượt, đánh **ngửa** một lá bất kỳ (`1803`); không có thiệp
  (client chỉ hiện nút trưng / cúp ở vòng 5, CC:677-684, :714-748).
- Người thắng vòng 5 = lá lớn nhất **cùng chất lá trưng** (lá "Cúp"; client: CC:297-305, :706-720). Không ai cúp ⇒ người trưng thắng.

### 4.6 Vòng 6 (xổ) — máy tự làm

- Người thắng vòng 5 xổ lá cuối trước; rồi lần lượt theo ghế. Người thắng **ván** = lá lớn nhất cùng chất với lá xổ đầu (client tự vẽ
  "Xổ" / "Bắt" / "Thất Bại", CC:482-511).
- Không lệnh nào của client ở vòng 6: hết vòng 5, server quyết toán và gửi `1801`.

### 4.7 Tiền

Người thắng `W`; mỗi người còn lại `L` trả `W` (cược = mức cược của bàn):

| Cách kết | `L` trả |
|---|---|
| Ăn trắng | 12 × cược |
| `L` văng tùng | 8 × cược + 2 × cược × số lá A **còn trên tay sau vòng 4** (Q1) |
| `L` thua ở vòng 6 | (6 − số tùng của `L` ở vòng 1–4) × cược (Q2) |

`W` nhận tổng, trừ phế 2 % (§2). Lỗ lớn nhất của một ghế: **12 × cược** — văng với hai lá A
trên tay (8 + 2 × 2), bằng thua ăn trắng (12). Khung giữ đúng số đó mỗi ghế (`HoldFor`), một bài kiểm chạm đúng mức (§16 C1).

### 4.8 Hết giờ — nước máy [ĐỊNH NGHĨA]

Hết lượt mà người chơi chưa gửi ⇒ máy đánh hộ: đi đầu (vòng 1–5) đánh ngửa lá **nhỏ nhất**; người sau ở vòng 1–4 **thiệp** lá nhỏ nhất;
người sau ở vòng 5 đánh lá nhỏ nhất. Nước máy đi đường thường (khung `Checked`), kể như người chơi gửi.

## 5. `1800` — chia bài

```
xuống: [5,{cmd:1800, cs:[6 mã lá của mình], lpi:["uid", …]}]
```

- `cs` bắt buộc là mảng (CC:96-97; `t.length` ở CC:136). Ghế được chia: 6 lá của chính ghế đó (`Narration.Private` từng ghế). Ghế không
  được chia và người xem: `cs:[]` (`Narration.Undealt`) — client không vẽ tay bài (CC:136-142).
- `lpi`: uid **chuỗi** của mọi ghế được chia (CC:98-104 so `userID.localeCompare`); client đánh dấu ai chơi (`startGameUI`).
- Không có `1800` khi ăn trắng (§4.2).

## 6. `1802` — lượt

```
lượt đầu:   [5,{cmd:1802, tP:{uid, r:0}}]
sau một lá: [5,{cmd:1802, fP:{uid, r, c[, iGC]}, tP:{uid, r}[, iDTA:["uid", …]]}]
```

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `fP.uid` | ghế vừa đánh (chuỗi) | CC:213 |
| `fP.r` | vòng của lá vừa đánh, **đếm từ 1** (1–5) | CC:215 (`min(r − 1, 4)` là chỉ số lá) |
| `fP.c` | mã lá nếu ngửa, `-1` nếu thiệp | CC:216, :224 |
| `fP.iGC` | mã thật của lá thiệp — **chỉ** gửi cho chính người thiệp; client của họ dùng nó để tìm lá trên tay | CC:217-219 |
| `tP.uid` | ghế tới lượt | CC:263 |
| `tP.r` | vòng ghế đó sẽ đánh, **đếm từ 0** (nhãn vòng hiện `r + 1`) | CC:260 |
| `iDTA` | uid các ghế văng tùng, chỉ ở khung kết vòng 4 | CC:195-203 |

Quy ước client đọc:
- **Hết vòng** khi không có `tP` hoặc `fP.r === tP.r` (người đi đầu vòng sau): client chờ 2 s rồi mới hiện lượt, xoá lá vòng cũ (CC:184-188,
  :250-252). Trong vòng: `fP.r = k`, `tP.r = k − 1`, chờ 0,5 s.
- Lá cuối vòng 5: `fP.r = 5`, **không** `tP` ⇒ client không hiện lượt nào (CC:187-188); `1801` theo sau.
- Kết sau vòng 4 vì chỉ còn một người (§4.4): `fP.r = 4`, `iDTA`, không `tP`; `1801` theo sau.
- Thiệp: server gửi **hai** khung: một khung riêng cho người thiệp có `fP.iGC`, một khung cho mọi người khác không có `iGC`
  (`Narration.Private` + `Narration.AllExcept`). `iGC` tới người khác là lộ bài (§11).
- Người xem ở bàn ẩn danh bỏ qua mọi `1802` (CC:177) — không đổi gì ở server.

## 7. `1801` — kết ván

Gửi **sau** quyết toán (`IRoundResult.Tell(settled)`), cho cả bàn. Ba dạng, client chọn theo `wcr` (CC:544-551) rồi theo số người có
lượt vòng 6 (CC:393-406, :321-329). Mọi dòng: `uid` chuỗi, `mX` = tiền thắng thua ròng (sau phế; > 0 là người thắng, CC:402-403,
:527-533), `m` = số dư sau quyết toán (CC:526). **Không** gửi `pS` (dòng có `pS: 0` bị bỏ qua, CC:518-519). Chỉ ghế được chia; không
có dòng `pi:false`.

### 7.1 Kết thường (qua vòng 6)

```
[5,{cmd:1801, fP:{uid, c, mX, m}, ps:[{uid, c, mX, m}, …, {uid, lt:2, mX, m}, …]}]
```

- `fP` = người thắng vòng 5 (người xổ đầu). Client tô lá vòng 5 của nó (CC:451-469) và xếp vòng 6 bắt đầu từ ghế nó (CC:419-430). `fP`
  **không** lặp trong `ps` (lặp ⇒ tiền hiện hai lần, CC:512-524).
- `c` = lá thứ sáu, trên dòng của mọi người chơi vòng 6 kể cả `fP` (CC:492: người khác đọc `c` của dòng; máy mình dùng lá của mình).
- Người văng: `lt: 2`, không `c` (hai lá còn lại không lộ). `lt` vắng hoặc 0 = có lượt vòng 6 (CC:395-399).

### 7.2 Kết sớm sau vòng 4 (một người còn lại)

```
[5,{cmd:1801, fP:{uid, mX, m}, ps:[{uid, lt:2, mX, m}, …]}]
```

Client thấy ≤ 1 người có lượt vòng 6 ⇒ hiệu ứng "GietTung" + tiền (CC:407-419, :443-450).

### 7.3 Ăn trắng

```
[5,{cmd:1801, ps:[{uid, cs:[6 lá], wcr, mX, m}, {uid, cs:[6 lá], lt:1, mX, m}, …]}]
```

- **Không `fP`**: nhánh ăn trắng chỉ duyệt `ps` (CC:339-376); `fP` sẽ bị tính tiền lần nữa (CC:513-516).
- Mọi dòng có `cs` = 6 lá (bắt buộc: `setArrayCard(a.cs)`, CC:342-344) — cả bàn lộ bài, sau quyết toán. Client tự chia lại bài trên màn
  (CC:345-361), nên không cần `1800`.
- Người ăn trắng: `wcr` 1–3 (§4.2). Người thua: `lt: 1` ⇒ hiệu ứng "cóng" và nhạc thua cho chính họ (CC:384-391) [SUY: thiếu `lt` thì
  người thua nghe nhạc thắng].

## 8. `202` — phần riêng của Catte

Khung chung dựng `202` (`TableFrames.Snapshot`); Catte thêm:

| Ô | Khi nào | Nguồn |
|---|---|---|
| `tfegTb` | mọi `202`: thời gian hiện kết quả của ván qua vòng 6 (ms); vắng thì client dùng `tfeg` | CC:571-574 |
| `re: true`, `gS: 4`, `rmT` | ảnh chụp vào lại của ghế đang chơi (`ViewOf`) | CC:583-587, :974-1019 |
| dòng: `pi: true` | ghế được chia ván này (vào lại đọc `pi == 1`) | CC:983 |
| dòng: `dCs` | lá đã đánh của ghế, theo thứ tự vòng; `-1` cho lá đang úp | CC:1025-1055 |
| dòng: `iTn: true` | ghế đang tới lượt (so `=== true`) | CC:988, :1007-1014 |
| dòng **của chính mình**: `cs` | lá còn trên tay (6 − số lá đã đánh) | CC:1056-1071 |

- `gS` 3, 4, 5 ⇒ client coi là đang chơi (CC:575-577). Khung không bao giờ gửi 5 (nó gửi 1 trong pha kết quả) ⇒ nhánh "vào lại khi đang
  hiện kết quả" (CC:595-597, :1003-1005, `r5W` ở CC:960-973) không dùng.
- Người xem / ghế không được chia khi ván đang chạy: `gS: 4` không `re` ⇒ "Bàn đang chơi, xin vui lòng chờ!" (CC:587-594). Không dòng
  nào có `cs`.
- `dCs` [ĐỊNH NGHĨA]: một lá đánh ra ghi mã khi **trên màn của người chơi lúc đó nó còn ngửa**: tùng đã ăn của vòng 1–4, lá ngửa lớn nhất
  của vòng đang đánh, mọi lá vòng 5. Lá bị bắt (client đã lật úp, CC:289-296) và lá thiệp ghi `-1` — kể cả trên dòng của chính mình
  (màn của chính họ cũng úp lá đó, CC:217-224). Lá ngửa đã từng công khai nên gửi mã cũng không lộ gì; chọn "như màn" để ảnh chụp không
  hiện hơn lúc chơi (lead chốt "như màn", Q12).
- Client dựng lại vòng đang đánh từ lá cuối của các ghế đã đánh nhiều hơn ghế tới lượt và có mã ≥ 0 (CC:994-1001): đủ cho kiểm "bắt
  được" vì lá ngửa lớn nhất có trong đó.
- `rmT` = thời gian còn lại của lượt trừ biên (§13), không âm.

## 9. Lệnh client gửi

| Lệnh | Thân | Server nhận khi | Từ chối khi |
|---|---|---|---|
| `1803` | `{cs:[mã]}` | tới lượt; vòng 1–4: đi đầu (lá bất kỳ) hoặc bắt (cùng chất lá đầu, lớn hơn mọi lá ngửa của vòng); vòng 5: lá bất kỳ | không tới lượt, lá không có trên tay, bắt không đúng luật, ván không chạy, `cs` không đúng một số |
| `1804` | `{cs:[mã]}` | tới lượt, vòng 1–4, không đi đầu | đi đầu, vòng 5, các lỗi như trên |
| `5` | — | khung chung (chủ bàn bắt đầu) | khung chung |

`RoomCommands = {1803, 1804}`. Lệnh của ghế văng bị từ chối (không bao giờ tới lượt).

## 10. Lỗi

Từ chối đi đường chung: `RoundStep.Refused(Words)` ⇒ `{cmd:1, mgs}` chỉ tới người gửi (HOP-DONG-BAN-CHOI). CC không có xử lý `1`
riêng [ĐO: `grep mgs` trên CC: 0 dòng] ⇒ một popup của phần chung. Câu [ĐỊNH NGHĨA] trong `CatteWords`, ví dụ "Chưa tới lượt bạn!",
"Phải đánh cùng chất và lớn hơn!", "Không được thiệp khi đi đầu!". Client tự chặn trước gần hết (nút xám, popup "Vui lòng chọn bài để
…", CC:721-748) nên lời từ chối chỉ tới client sửa đổi hoặc gói chậm.

## 11. Lá úp — ai thấy gì

| Khung | Mang lá của | Ai nhận |
|---|---|---|
| `1800.cs` | người nhận | chỉ người nhận |
| `1802.fP.iGC` | người thiệp | chỉ người thiệp |
| `1802.fP.c` (≥ 0) | lá ngửa | cả bàn |
| `202` dòng mình `cs` | người nhận | chỉ người nhận (ảnh chụp vào lại đi riêng từng ghế) |
| `202.dCs` | lá ngửa còn hiện | cả bàn (§8) |
| `1801` `c` | lá thứ sáu của người chơi vòng 6 (xổ) | cả bàn, sau quyết toán |
| `1801` `cs` | 6 lá mọi ghế khi ăn trắng | cả bàn, sau quyết toán |

Không bao giờ lộ **trên dây**: lá thiệp (trừ cho chính người thiệp), hai lá còn lại của người văng, bài của ai trước khi xổ.

Bot (lead chốt, theo chủ dự án 2026-10-31): não "Siêu cao thủ" của game bài **nhìn bài thật của mọi ghế** trong tiến trình
(`ITableRound.ViewOf` → `IMachineWatch.SeeTruth`) và biết "nhả" (`RoundIntent.Give`), như mọi game bài đang có
(`docs/THIET-KE-BOT-GAME-BAI.md` §4.9 phần F; `docs/TINH-NANG-CHO-PHEP.md`). Đây là chỗ cố ý vượt rule 17; phần bảo mật của rule 17 giữ:
không lá úp nào ra socket thật.

Chốt (§16 C4): ở bàn thật, mỗi socket chỉ thấy mã của bài mình cộng các lá đã công khai tới thời điểm đó; quét **mọi** khung gửi tới
từng socket. Đột biến: chép `iGC` vào khung `AllExcept` ⇒ đỏ; gửi `cs` của ghế khác ở `202` ⇒ đỏ; gửi `c` cho người văng ⇒ đỏ.

## 12. Tiền

- Giữ theo ván: lúc chia khung giữ `HoldFor(cược, số ghế)` = 12 × cược mỗi ghế (Q1); quyết toán cả ván một giao
  dịch (`RoundEnd`: Σ ròng + phế = 0, không ghế nào âm quá phần giữ, `Collected` = tổng người thua trả). Ghế có số dư dưới phần giữ thì
  không được chia (khung).
- Sổ cái, tài khoản, kiểu tham chiếu: của bàn bài chung (V013). **Không** kiểu tài khoản / tham chiếu mới; **không** bộ đối soát riêng:
  `CardTablesReconciliation` đã phủ mọi ván bàn bài theo `game.card_game` (câu hỏi Q10 để lead xác nhận).
- Số trên dây ≤ 2^53 − 1: 12 × 10.000.000 × 5 người thua = 6 × 10^8, xa trần.

## 13. Thời gian [ĐỊNH NGHĨA, theo nhịp client]

| Mốc | Client | Server đề xuất |
|---|---|---|
| Lượt | đếm `timeForTurn − 2 = 18` s (CC:58, :265), bắt đầu sau 0,5 s (trong vòng) hoặc 2 s (hết vòng) | hạn 21 s kể từ `1802` (2 + 18 + biên 1) |
| Lượt đầu | chia bài ~1,4 s (`delayTime 0,2 + 0,4 + quãng bay`, CC:170-173) rồi mới hiện lượt (`1802` tới sớm thì xếp hàng, CC:178-179) | 23 s (21 + 2) |
| `rmT` vào lại | `startCountDown(rmT/1000)` (CC:1009-1010) | hạn còn lại − 3 s, không âm |
| `tfeg` | thời gian hiện tiền (`timeToFinish`, CC:571-573) | 5 000 ms, như Tiến Lên |
| `tfegTb` | thời gian hiện kết quả ván qua vòng 6 (CC:574) | 9 000 ms |
| Pha kết quả, ván qua vòng 6 (k người) | tiền hiện ở 2k + 4 s, xử lý hàng chờ ở `tfegTb + 2k` (CC:329-336, :431-441) | `tfegTb` + 2k + 1,5 s |
| Pha kết quả, kết sớm | tiền ở ~3,9 s, hàng chờ ở `tfeg + 4` (CC:407-419) | `tfeg` + 4 + 1,5 s |
| Pha kết quả, ăn trắng | hàng chờ ở `max(9,5; tfeg + ~4,7)` (CC:316-319, :367-375) | 11,5 s |

"Sẵn sàng" gửi trong pha kết quả được khung giữ tới khi pha xong (client cũng tự xếp hàng `5` khi đang kết, CC:92-93).

## 14. Hành vi sẵn của client — ghi lại, không sửa

- Vào lại giữa vòng 5: client lấy `listServerCodeCurrentTurn[0]` làm lá trưng (CC:706-720) nhưng dựng danh sách theo thứ tự dòng `ps`,
  không theo thứ tự đánh (CC:994-1001) ⇒ nhãn nút "Cúp" có thể sai. Chỉ là nhãn: nút trưng vẫn gửi `1803` (CC:739-748) [SUY].
- Người xem ở bàn không ẩn danh (`Mu: 2`, `hpwd`) nhận `1802` và vẽ lá lên ghế người khác (CC:220) dù chưa dựng bài của ghế đó [SUY: chưa
  chạy thử]. Không lộ gì (chỉ lá ngửa).
- Nhãn "Không cúp" ở vòng 5 hiện cho lá ngửa không thắng (CC:237-238); server không gửi gì riêng cho nó.

## 15. Hitclub khác gì

- Bundle `catte`: giống hệt Go88 sau thay `T###`; `CatteController` chỉ đổi chỗ khai báo `btnTrungBai` (Go88 :31-32 → Hitclub :33-34),
  không đổi dòng mã nào [ĐO: diff]. Prefab khác một uuid/fileId (của bản build), không đổi ô dây.
- Phần chung: lệch dòng như HOP-DONG-BAN-CHOI §8 (bảng viết tắt ở trên). Dây giống nhau ⇒ một hiện thực cho cả hai cổng; không công tắc cổng.

## 16. Việc phải làm

Họ mới **`Catte`** (một bản ⇒ mã ở tầng họ, `CLAUDE.md` §2). Migration SQL **V760** (dải làn V760–V769), EF **20261222100000** (dải
20261222100000 … 20261222190000). PG test: container `game-catte-pg`, cổng 55502, `-m 2g`. Mỗi bước một commit (tiếng Anh).

| # | Bước | Verify | Đột biến |
|---|---|---|---|
| C0 | Hợp đồng này; dòng 603 ở `docs/cong/README.md` §5; dòng thuật ngữ cuối `docs/THUAT-NGU.md` (đi cùng commit mã đầu tiên) | `python -B tools/doc_refs.py` sạch | — |
| C1 | Luật thuần `backend/src/Games.Catte` + `tests/Games.Catte.Tests`: chia, ăn trắng 3 kiểu, nước hợp lệ từng vòng, tùng, văng, vòng 5, 6, quyết toán, `MaximumLoss` | bài kiểm từng luật §4 + chạy ngẫu nhiên hàng vạn ván (Σ = 0, lỗ ≤ phần giữ, ván nào cũng kết); `MaximumLossTests` chạm đúng 12× | bỏ điều kiện cùng chất ⇒ đỏ; phần giữ 11× ⇒ đỏ; tính văng 7× ⇒ đỏ; ăn trắng bỏ kiểu "nhỏ hơn 6" ⇒ đỏ |
| C2 | Khung dây `Platform.Protocol/Catte` (`CatteWire`, `CatteFrames`): `1800`, `1802` (hai khung khi thiệp), `1801` ba dạng, `202` | bài vàng từng khung, tên ô đúng từng ký tự (thuộc tính tường minh) | `iGC` → `igc` ⇒ đỏ; `tP.r` đếm từ 1 ⇒ đỏ; `fP` lặp trong `ps` ⇒ đỏ |
| C3 | Khối host `Platform.GameHost/Games/Catte`: `CatteGame` (`ITableGame`, `ISteerableDeal`), `CatteRound`, `CatteClock`, `CatteWords`; `CatteModule` trong `CardTableModules`; `new(18, 603)` trong `SimmsJsonTables` | bài kiểm vòng đời ván (như `PhomGameTests`): lượt, nước máy khi hết giờ, đồng hồ cũ không đổi gì, vào lại thấy đúng §8, mọi lệnh là nước đi hoặc từ chối | bỏ kiểm "tới lượt" ⇒ đỏ; nước máy thiệp khi đi đầu ⇒ khung `Checked` từ chối ⇒ đỏ |
| C4 | Chốt lộ bài ở bàn thật (như `PhomTableRunTests`): mọi khung tới mỗi socket | đếm số khung đã quét > 0 và có mặt một lá biết trước của chính ghế | ba đột biến ở §11 |
| C5 | Migration V760: `game.game_switch` (603, **đóng**) rồi `game.card_game` (603), khuôn V579; EF `20261222100000_CatteTable` (+ `.Designer.cs`); sửa `GameSwitchTests`, `LiveMigrationTests`; dòng `docs/README.md` §3 | test migration xanh; `doc_refs` thấy công tắc 603 có dòng | công tắc mở ⇒ `GameSwitchTests` đỏ |
| C6 | PG thật (Hitclub host): ba ván — thường, kết sớm, ăn trắng (lái bài) — quyết toán đúng §4.7 trên sổ; `CardTablesReconciliation` sạch | `COUNT`/tổng trên `ledger.*` khớp bảng tiền; bộ đối soát chạy trên ván Catte (đếm > 0) | lệch ròng 1 đồng ⇒ khung `CheckEnd` từ chối; xoá một bút toán ⇒ đối soát đỏ |
| C7 | Bot (phần F): `Games.Catte/SuperExpertBrain` nhìn sự thật (`RoundIntent.Give` để nhả), rơi về não `skill` (Novice / Baseline / Expert) khi sự thật không khớp khung; `CatteBotGame` + `CatteBotPlayer` (`See`) như Liêng, Phỏm; `ISteerableDeal` cho `win_deals`; trang "Bot game bài" có Catte | ván toàn bot ở bàn thật chạy hết, không lời từ chối nào; ngoài tuyến vài nghìn ván: bot có sự thật thắng nhiều hơn bot không có; `Give` làm tỉ lệ người thắng tăng | lá úp không ra socket thật (đột biến như C4); bỏ sự thật ⇒ bài "thắng nhiều hơn" đỏ; bỏ `Give` ⇒ bài "nhả" đỏ |
| C8 | Admin: `CardReplays` (phát lại 603 theo luật Catte), `CardDealAdmin.NamedHands[603]` (ăn trắng 3 kiểu), tên bước ("Đánh", "Thiệp"), `CARD_GAMES[603] = 'Catte'` | `CardReplayCatteTests`; trang "Game bài" lọc được 603 | phát lại sai luật ⇒ đỏ |
| C9 | Golden Composition ghi lại (commit riêng) | `*Composition*` của GameHost.Tests và Api.Tests xanh | — |
| C10 | e2e `genb-local` (gid 18, `e2e/genb-catte-wire.mjs`, không trình duyệt): đăng nhập, sảnh, bàn 6 ghế qua popup tạo bàn (`308` `Mu:6`), ba người thật — bot 603 tắt tới khi có dòng `card_bot_settings` (lead chốt (a), 17/12) —, một ván chơi hết có vào lại giữa ván, một ván ăn trắng do admin set (`named:four_of_a_kind`); kiểm số dư và sổ | kịch bản PASS cả hai cổng, đối soát của worker sạch | `iGC` ra khung người khác ⇒ đỏ đúng bước |
| C11 | `docs/NHAT-KY.md`, báo lead: bảng commit, số bài, đột biến, golden, migration | — | — |

Chạy kiểm: build `dotnet build Platform.slnx --no-incremental -nodeReuse:false`, rồi `dotnet test --project tests/<P> --no-build --
--filter-class "*Catte*"` + Architecture + Composition + `*Reconcil*` + test migration.

## 17. Câu hỏi cho lead — đã trả lời 2026-12-17

Lead duyệt hợp đồng và kế hoạch ngày 2026-12-17. Cột cuối là câu trả lời.

| # | Câu hỏi | Chốt |
|---|---|---|
| Q1 | "Cháy A" đếm lá A còn trên tay sau vòng 4 (tối đa 2) hay trong cả 6 lá được chia (tối đa 3)? Cộng thêm vào 8× của văng? | **trên tay, cộng vào 8×** ⇒ `HoldFor` = 12×, bài kiểm chạm đúng 12× |
| Q2 | "Số Tùng" của người thua vòng 6 đếm vòng 1–4 hay cả vòng 5? | **vòng 1–4** (client không hiện số tùng nào ở `1801`) |
| Q3 | Hai người cùng ăn trắng một ván? | **như đề xuất**: kiểu cao hơn thắng (tứ quý 3 > đồng chất 2 > nhỏ hơn 6 1); cùng kiểu: người gần người đi đầu hơn (§4.2) |
| Q4 | Bắt được mà vẫn thiệp? | **cho** (client cho) |
| Q5 | Vòng 5 đánh lá bất kỳ? | **cho** (client cho) |
| Q6 | Phế 2 % tiền người thắng thu | **như mọi game bài** |
| Q7 | Người đi đầu vòng 1: người thắng ván trước, không thì rút | **như Phỏm** |
| Q8 | Admin: không trang riêng; cắm vào mục "Game bài" chung (phát lại, lái bài, bot, bàn, ván). Không Auto thua (game người–người, không nhà cái; `AutoLose.tsx` không có game bài nào) | **như đề xuất**; phong cách SunRong chỉ cho game có trang riêng |
| Q9 | Bot không có phần F (nhìn mọi tay bài) | **có phần F** — câu của phiếu sai; bot như mọi game bài (§11, §16 C7) |
| Q10 | Không kiểu tài khoản / tham chiếu mới, không bộ đối soát riêng (dùng `CardTablesReconciliation`) | **đồng ý**, với điều kiện chứng minh bộ đó phủ ván 603: đột biến quyết toán trả thừa 1 xu cho người thắng (hoặc giữ ký quỹ không nhả) ⇒ đối soát ĐỎ, ghi vào nhật ký |
| Q11 | Ăn trắng: không gửi `1800`, chỉ `1801` (client tự diễn chia bài) | **như đề xuất** |
| Q12 | `dCs` vào lại: "như màn" (lá bị bắt, lá thiệp `-1`) hay mã mọi lá ngửa từng đánh | **"như màn"** |
| Q13 | Thời gian §13 (lượt 21 s, `tfeg` 5 s, `tfegTb` 9 s) | **như đề xuất** |
