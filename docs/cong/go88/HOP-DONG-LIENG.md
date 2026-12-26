# Hợp đồng dây — Liêng đời B (Go88, Hitclub; gid client 5 ↔ mã chuẩn đề xuất 2005)

Ngày: 2026-12-14 · Trạng thái: **lead cổng duyệt 2026-12-14; L-L1–L-L5 đã trả lời (§18)** (Giai đoạn 1 của làn Game bài 2). Nội dung: dây trong bàn Liêng của client
đời B, và chỗ khác hợp đồng Sunwin [`../../HOP-DONG-LIENG.md`](../../HOP-DONG-LIENG.md).

Luật: luật bài KHỚP Sunwin, số vòng cược KHÁC: **ba vòng trọn**, chủ chốt A13 ngày 2026-12-13 ([`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md)
§14.2). Bản mới của máy cược do làn So luật A làm, **chưa có trên main** (main `ec3a0802`). Vì vậy Giai đoạn 2 của Liêng chờ bản đó
(phiếu: "Game nào luật chưa gộp thì nhảy qua"). Khung bàn chung (sảnh, đặt phòng, vào / ra, dòng ghế, `200`, `203`, `204`, `5`, `698`,
chat, lỗi, vào lại) viết ở hợp đồng khung bàn đời B `HOP-DONG-BAN-CHOI` của làn Bàn game bài (nhánh `portal/card-table`, `5f38f499`).
Ở đây chỉ ghi Liêng dùng chúng thế nào. Mục mức tố theo khuôn chung của [`HOP-DONG-POKER.md`](HOP-DONG-POKER.md) §11.

Mục lục: 0 Tóm tắt, nguồn luật · 1 Vận chuyển, gid · 2 Phần của khung bàn chung · 3 Lá bài · 4 `202` · 5 `708` · 6 `700` · 7 `701` ·
8 `709` · 9 `702` · 10 Lệnh client gửi, lệnh trùng · 11 Mức tố: không kẹp, vá client · 12 Lá úp · 13 Tiền · 14 Thời gian · 15 Hành vi
sẵn của client · 16 So với Sunwin · 17 Hitclub khác gì · 18 Việc phải làm

**Nguồn.** Mã client dịch ngược, chỉ đọc: Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`), Hitclub `H:\out\hitclub_PROJECT` (HEAD
`a2227eca9`), gốc `assets/`. Năm tệp của bundle `lieng` giống hệt nhau sau khi thay `T[0-9]{3}` bằng `T###`, cùng số dòng [ĐO: `diff`
2026-12-14] ⇒ **mọi dòng LC, LMH, LSU, TBU dưới đây đúng cho cả hai cổng**. `GameBaseController`, `PlayerView`, `PlayerStatusUI` cũng giống
hệt [ĐO]. Ảnh luật trùng từng byte [ĐO: sha256]. Phía ta: worktree của làn (main `88fdc610`). Các tệp Liêng và tầng bàn dẫn ở đây không đổi
trên main tới `ec3a0802` [ĐO: `git diff --stat`].

Ký hiệu: **[ĐỌC]** người lập mở dòng đó ngày 2026-12-14 · **[ĐO]** đo bằng lệnh · **[SUY]** rút ra, chưa kiểm trên client chạy ·
**[ĐỊNH NGHĨA]** client không ràng buộc, hợp đồng tự đặt (đề xuất, lead duyệt). Mọi dòng dẫn là [ĐỌC] trừ khi ghi khác.

Viết tắt (dòng của Go88; Hitclub ở cột phải):

| Viết tắt | Go88 | Hitclub |
|---|---|---|
| LC | `subgames/lieng/scripts/T585/LiengController.ts` | cùng đường, cùng dòng |
| LMH | `subgames/lieng/scripts/T584/LiengMessageHandler.ts` | cùng đường, cùng dòng |
| LSU | `subgames/lieng/scripts/T585/LiengScoreUI.ts` | cùng đường, cùng dòng |
| TBU | `subgames/lieng/scripts/T639/TableBetUI.ts` | `…/T640/TableBetUI.ts`, cùng dòng |
| GBC · PV · PSU | `scripts/T605/GameBaseController.ts` · `scripts/T608/PlayerView.ts` · `scripts/T608/PlayerStatusUI.ts` | cùng đường, cùng dòng |
| GD | `scripts/T063/GameDefine.ts` | cùng đường; `ELiengPlayState` cùng dòng (:163-170) |
| GC | `scripts/T606/GameController.ts` | cùng đường; từ :289 trở đi **trừ 2**, riêng `refreshMoney` :936-948 → :934-944 |
| GPM | `scripts/T606/GamePlayManager.ts` | cùng đường; :378-386 cùng dòng |
| GCS | `scripts/T604/GameCardSprite.ts` | cùng đường, cùng dòng |
| MCH | `scripts/T642/MessageCardGameHandler.ts` | `scripts/T643/…`; bảng `GAME` cùng dòng |
| BS | `scripts/T070/BaseScene.ts` | :393-416 → :404-427 |
| TCB · RC | `scripts/T638/TableCellRoomBinhThuong.ts` · `scripts/T638/RoomController.ts` | `scripts/T639/…`: TCB cùng dòng; RC :162-163 → :152-153 |
| TBV | `scripts/T631/TaoBanViewController.ts` | `scripts/T632/…`, cùng dòng |
| ẢNH | `resources/Help/luatCHoiBaiLieng.png` | trùng từng byte [ĐO] |

---

## 0. Tóm tắt: đời B khác Sunwin ở đâu

Mã lệnh `699`–`710`, mã `pS` 1–6 (GD:163-170), `gS` 1 / 4, và các ô của `700` / `701` / `709` / `702` như hợp đồng Sunwin [ĐỌC]. Bộ khung
`LiengFrames` (`backend/src/Platform.Protocol/Lieng/LiengFrames.cs`) dùng lại. Chỗ khác:

1. **gid 5 ↔ 2005** trên dây đời B (§1): bản ba vòng, chưa có trên main. gid 5 trên dây Sunwin vẫn là bản một vòng. Số 2005: lead chung
   xác nhận 2026-12-14 (`hitgo-CHUNG.md` §5).
2. **`700` thêm `ps[]`**: client đọc `ps.length` không kiểm ngay sau khi chia (LC:626 → :629). Mỗi ghế được chia một dòng `{uid, pi:true}`,
   không `cb`, để client tự trừ tiền sàn như Sunwin (§6).
3. **`202`: dòng của người nhận luôn phải có `cs` là mảng**, ở MỌI `202` (LC:449). Đời B gửi `cs:[]` ở mọi dòng không mang bài. `re` phải là
   `true` (GBC:64); Sunwin gửi `re:1` (§4).
4. **`702.fP` bắt buộc và phải là ghế thật** (LC:950, :961 → :840-841). Ván kết mà chưa ai đi nước nào (Sunwin bỏ `fP`) cần một `fP`
   [ĐỊNH NGHĨA, §9]. **`702` thêm `iw`** trên dòng kết quả (LC:1038), `iw = mX > 0` như Poker.
5. **Lệnh trùng**: bật một ô tự động thì client gửi THEO / ÚP / XEM hai lần cho một `701` (LC:886, rồi :889 hoặc :894). Lead chốt L-L1: hai
   luật bỏ im (R1, R2) ở `LiengRound.Handle`, chỉ bật cho dây đời B; không ở tầng bàn, không ở `ISocketDialect`. Sunwin tắt cả hai (§10).
6. **Danh sách mức Tố tính trần khác luật** (SO-LUAT §14.3). Không kẹp: server từ chối như Sunwin (lead 14/12). Vá client VL-1 (§11; lead duyệt
   L-L4). Lời từ chối không khoá nút ⇒ không cần vá kiểu VP-1 của Poker (§11.3).
7. **Nhãn Q-K-A**: client tự chấm "1 điểm" lúc lật bài mình, server chấm Liêng. Vá ở làn Client, đã ghi ở SO-LUAT §7 (§3).
8. Khác nhỏ, server không phải làm gì: không tự gửi `699` sau `202` (mua chip đi cùng JoinRoom, khung chung); `pots[].id` không đọc;
   số nồi không giới hạn ô; ghế khác lật bài thì client chỉ vẽ `cs[0]`.

### 0.1 Nguồn của từng luật

Chủ chốt 14/12: luật theo ảnh luật của client; ảnh không ghi thì lead chốt; ảnh có thì bắt buộc, không tự sửa. Đối chiếu đầy đủ ở SO-LUAT
§14.1–§14.4. Chữ trong ảnh [ĐỌC ẢNH]:

| Luật | Nguồn | Theo | Sunwin (`../../THIET-KE-LIENG.md` §3) |
|---|---|---|---|
| 2–9 người | ảnh: "Tối thiểu 2 người chơi và tối đa 9 người chơi." | ảnh | khớp |
| Tiền sàn bằng nhau; 3 lá mỗi người | ảnh | ảnh | khớp |
| **Số vòng cược** | ảnh: "Có tối đa 3 vòng cược."; chủ đọc là **ba vòng trọn** (A13, 2026-12-13) | ảnh + chủ | **khác**: L3 một vòng |
| Điểm: A = 1; 10, J, Q, K = 0; 2–9 theo số | ảnh | ảnh | khớp |
| Sáp, Liêng, Ảnh (định nghĩa) | ảnh | ảnh | khớp |
| Thứ tự Sáp > Liêng > Ảnh > điểm | ảnh liệt kê ba bộ, không ghi phép so; hệ cũ, chủ chốt | chủ | khớp |
| Q-K-A là Liêng | ảnh không ghi; chủ chốt như Sunwin (2026-09-22) | chủ | khớp; client chấm khác (§3) |
| Độ lớn A > K > … > 2; bằng điểm so lá có chất cao nhất; rô > cơ > chuồn > bích; cùng chất so độ lớn | ảnh | ảnh | khớp (L2) |
| Lật tối đa 2 lá cho cả bàn | ảnh không ghi; client giới hạn 2 (LC:1249) | client | khớp |
| Người đi đầu | ảnh không ghi | theo Sunwin (L4) [SUY, SO-LUAT §14.1] | — |
| Hết giờ lượt: thiếu ⇒ Úp, đủ ⇒ Xem; 20 s | ảnh không ghi; client đếm 20 s (LC:827) | theo Sunwin (L5) | khớp |
| Trần tố, mức tố ít nhất | ảnh không ghi | theo Sunwin, không kẹp (lead 14/12, §11) | `Round.RaiseRangeOf` |
| Phế, mức bàn, mua chip, số ghế | ảnh không ghi | đề xuất theo Sunwin như Poker P1 (P1, §18) | M1–M3, 2% |

Chỉ số vòng khác ⇒ cần bản mới, mã chuẩn đề xuất 2005 (= 2000 + gid Sunwin của bản, như Mậu Binh 4 ↔ 2004).

## 1. Vận chuyển, gid

- Socket card, zone `"Simms"`, chỉ JSON (`JSON.stringify` của mảng, LMH:72-122). Lệnh trong bàn `[5,"Simms",roomID,{cmd,…}]` (LMH:41-46),
  **không mang gid**. Khung xuống `[5,{cmd,…}]` đi qua `GameController` (GC:226) rồi tới LC:237-267, như Poker.
- gid client **5** (`GAME.LIENG`, MCH:87; `"vgcg_5"`, MCH:133). gid 5 của Sunwin cũng là Liêng nhưng một vòng ⇒ bảng gid đời B ghi tường
  minh **5 ↔ 2005**. gid lạ không có dòng thì bị từ chối. Số 2005: lead chung xác nhận 2026-12-14, cùng 2007 và 2008.
- Định tuyến `699`–`710` theo (zone, phòng → game, cmd) như mọi game bàn (`CLAUDE.md` §8): `704` ở bàn Liêng là TỐ, ở bàn Sâm là báo Sâm.
- Bộ xử lý của màn bàn (LC:237-267): `1` lỗi; `701`, `700`, `702`, `708`, `709` có nhánh; `704`, `705`, `706`, `710` bỏ qua (:242-246) ⇒ server
  không dội các lệnh đó, như Sunwin. `699` xuống do GC xử (GC:291-295).
- `LMH.receiveMessage` (LMH:47-71) tự gọi chính nó với `704`–`710`. Không ai gọi hàm này [ĐỌC: tìm `LiengMessageHandler` trong `assets/`:
  chỉ LC import, chỉ gọi các hàm `request…`] ⇒ mã chết.

## 2. Phần của khung bàn chung

Viết ở `HOP-DONG-BAN-CHOI` (làn Bàn game bài). Liêng dùng như Poker (`HOP-DONG-POKER.md` §2) [ĐỌC]:

| Khung | Liêng dùng | Nguồn |
|---|---|---|
| Bấm dòng bàn | `rid` −1 ⇒ tạo bàn; khác ⇒ đặt phòng `315` (`bookRoom`), không xét `mM` | TCB:44-72 |
| Tạo bàn | 5 hoặc 9 ghế; không bắt mật khẩu (TBV:122 loại `LIENG`) — khác Mậu Binh | TBV:88-93, :122 |
| Chơi nhanh | `requestquickPlayBet(gid, bet)` | RC:162-163 |
| Trả lời `315` | ví < `mMBI` ⇒ "Bạn không đủ tiền vào phòng!"; chơi nhanh ⇒ `joinRoomAndBuyIn(rid, sid, pwd, mMBI)`; còn lại ⇒ popup mua chip | BS:393-416 |
| Vào bàn có mua chip | `[3,"Simms",rid,pwd,null,{m}]` (6 phần tử). 🔴 Server phải đọc `{m}` cho gid 5: việc còn mở của khung chung | GPM:378-386 |
| `202` phần chung | `b`, `gS`, `rmT`, `aid`, `Mu`, `hpwd`, `tfeg`, `mMBI`, `MMBI`, `ps[]` | GBC:21-84 |
| `699` | Lên `{cmd:699, m}` (LMH:116-122; gọi ở LC:284-288). Xuống `{uid, m}`: chip ghế, số tuyệt đối (GC:291-295 → :558-572) | như Sunwin §6 |
| `698` BẮT ĐẦU | `getCmdStart()` = 698 | LC:192-194 |
| `310` | `gameRutTien = true` (LC:109) ⇒ `_realMoney = gold` | GC:936-948 |

Ngưỡng client tự xét sau mỗi ván (`handlePendingPlayers`, LC:1292-1344):
- `_realMoney < b` ⇒ "Bạn không đủ tiền tham gia bàn chơi!" rồi tự rời bàn (:1306-1309);
- 3 ván liền không thao tác ⇒ tự rời (:1310-1316);
- chip < `b` ⇒ `withdrawMoney` (:1335): ví < `mMBI` ⇒ "Bạn không đủ tiền để buy-in"; bật tự mua ⇒ gửi `699` ngay; không thì mở popup,
  nút mua gửi `699` (:289-303).
- Nút "Buy In" hiện sau ván (:1092), ẩn lúc chia (:538).

Khác Sunwin: client đời B **không tự gửi `699` sau `202`** (Sunwin: `../../HOP-DONG-LIENG.md` §4.3) [ĐỌC: `onJoinRoomPlaying` không gọi
`buyIn`]. Ghế vào bàn đã có chip nhờ `{m}` của JoinRoom.

## 3. Lá bài

Mã `0…51`: mặt = mã / 4 + 1, chất `mã % 4 + 1` (1 bích, 2 chuồn, 3 rô, 4 cơ); với Liêng A giữ 1 (GCS:126-141). Trùng Sunwin (SO-LUAT §14.1).

Client tự chấm nhãn tay của CHÍNH MÌNH khi lật đủ ba lá (`flipAllCard`, LC:715-771; khối chấm :737-768). Khớp server trên mọi bộ trừ 64
bộ A-Q-K: client ra "1 điểm", server ra Liêng [ĐO ở SO-LUAT §14.1]. Vá ở làn Client (SO-LUAT §7). Nhãn lúc kết ván của mọi ghế, kể cả
mình, lấy từ `rh` của `702` (LC:1064 → LSU:16-38) ⇒ màn kết ván đúng luật, có vá hay chưa.

## 4. `202` — phần riêng của Liêng

GBC:21-84 → LC:151-158 → `onReconnect` (có `re`, LC:397-399) hoặc thẳng `onJoinRoomPlaying` → LC:400-519. 🔴 `onJoinRoomPlaying` chạy
cho **MỌI** `202`: bàn chờ, ngồi xem, vào lại (GBC:75-79; LC:397-399).

| Ô | Đọc ở | Nghĩa | So Sunwin |
|---|---|---|---|
| `gS` | GBC:34-36 | 4 ⇒ VIEWING; khác ⇒ WAITING. LC còn nhánh cho `gS` 5 (:474, :637) mà server không gửi | Giống (`LiengWire.cs:58`, `:61`) |
| `re` | GBC:64 | 🔴 so nghiêm `true === e.re` | **Khác**: Sunwin `re:1` (`LiengFrames.cs:266`) ⇒ đời B `true` |
| `rmT` | LC:153-157; :416-417; :459-467 | > 0 ⇒ ẩn Sẵn sàng / Bắt đầu; thanh của ghế `pS` 6; vào lại lúc nặn bài (mọi dòng `pS` 0) ⇒ thanh `rmT` ở mọi ghế | Giống (lúc nặn bài Sunwin gửi 0, §15) |
| `tfeg` | GBC:38-40, :57-61 | ghi vào `timeToFinish`, không ai dùng [ĐỌC: grep] | Giống |
| `mb`, `pots` | — | không đọc | Thừa, vô hại |

Dòng `ps[i]` (phần chung ở khung chung, GC:405-439):

| Ô | Đọc ở | Nghĩa | So Sunwin |
|---|---|---|---|
| `pi` | LC:414; :640 | `isPlaying`. 🔴 `0 != o.pi` (:640): vắng `pi` bị coi là đang chơi ⇒ mọi dòng có `pi` tường minh | Giống (`LiengFrames.cs:293`) |
| `pS` | LC:414-432; :690-692; :434-447 | 6 ⇒ thanh lượt, chọn Theo / Xem theo `cb` (:418-424); 1 ⇒ nhãn Úp, tối bài; trạng thái của mình chọn nút khi vào lại | Giống |
| `cb` | LC:647-653 | có ⇒ chồng cược = `cb`, chip giữ nguyên; vắng ⇒ client tự trừ `b` | Giống (Sunwin luôn có) |
| `fc` | LC:488-515 | lá ghế đó đã lật | Giống |
| **`cs`** | LC:449 | 🔴 dòng của người nhận: `e.cs.length` không kiểm ⇒ thiếu là `TypeError`, khung bỏ dở (không vẽ bài, không vẽ chồng cược) | **Khác**: Sunwin chỉ có ở bản vào lại (`LiengFrames.cs:300-303`) |

[ĐỊNH NGHĨA] Đời B gửi `cs:[]` ở MỌI dòng không mang bài: không mang lá nào, và tầng dây khỏi phải biết dòng nào là người nhận. Dòng của
người vào lại vẫn mang ba lá của chính nó, chỉ tới socket đó, như Sunwin.

Khung `200` `t:1` (có người ngồi) mang đúng dòng ghế của `202` (`TableFrames.SeatJoined(JsonObject)`, `TableActor.Stack.cs:180-190`) ⇒ ở
đời B dòng đó cũng có `cs:[]`: không lá nào. Client Liêng đời B không đọc `cs` của `200` [ĐO: `grep "\.cs\b"` trong bundle `lieng` và
`T605`–`T608` chỉ ra LC:449, :493, :544, :1045, :1102 — `202`, `700`, `709`, `702`].

## 5. `708` — đếm ngược tới ván

`{T}` ms ⇒ `startBetting(T / 1000)`, chủ bàn có nút Bắt đầu (LC:258-263). Giống Sunwin (15.000 ms).

## 6. `700` — chia bài

LC:250-253 → `dealCards` LC:520-627 [ĐỌC]:
- `cs` (:544): ba lá của mình; `[]` ⇒ chỉ xem (:548). `lpi` (:551-553): `getPlayer` từng `uid` ⇒ ghế thật. Giống Sunwin.
- 🔴 `ps`: sau khi chia bài mình, `setOtherPlayerCards(i)` (:626 → :628-699) đọc `t.ps.length` không kiểm (:629). Sunwin `700` chỉ có
  `{cs, lpi}` (`LiengFrames.cs:33-48`) ⇒ thiếu `ps` là `TypeError`: không chồng cược, không trừ tiền sàn, ghế khác không có bài úp.
- [ĐỊNH NGHĨA] Đời B: `ps` = mỗi ghế của `lpi` một dòng `{uid, pi:true}`, cùng thứ tự; **không `cb`, không `pS`**.
  - `cb` vắng ⇒ client tự đặt chồng cược = `b` và trừ `b` khỏi chip ghế (:647-649). Đúng như Sunwin: client tự trừ tiền sàn
    (`LiengFrames.cs:18-21`).
  - Gửi `cb` thì client giữ chip nguyên (:651) ⇒ chip hiện dư một tiền sàn.
- Ghế ngồi mà không được chia nhận cùng `700`, `cs:[]`, cùng `ps` (khung `Narration.Undealt`, như Sunwin).
- Thanh 10 s cho mình (:567) và cho mọi ghế được chia (:654-656).

## 7. `701` — đổi lượt

LC:247-249 → `changeTurn` LC:818-922 [ĐỌC]:

| Ô | Đọc ở | Nghĩa | So Sunwin |
|---|---|---|---|
| `tP` | :824-829 | tuỳ chọn; có ⇒ `getPlayer(tP.uid).startCountDown(20)` không kiểm ⇒ 🔴 ghế thật | Giống: Sunwin luôn gửi (`LiengFrames.cs:53-54`, `:73`) |
| `fP` | :830-896 | tuỳ chọn; vắng ⇒ hết nặn bài, client lật bài mình (:897-900); có ⇒ `getPlayer(fP.uid).setLiengStatus` không kiểm (:840-841) ⇒ ghế thật | Giống |
| `fP.pS` | :836-845, :874-884 | 1–5; nhãn `PSU:8` "Úp, Theo, Xem, Tố, Tất tay"; Theo mà `cb == b` ⇒ nhãn Xem (:875-876) | Giống |
| `fP.cb` | :846-849, :877-883 | `currentBet` khi `pS` ≠ 1; chồng cược bay tới `cb` | Giống |
| `fP.m` | :850-852 | chip ghế | Giống |
| `mb` | — | không đọc | Thừa |

Chỗ giữ `{uid:""}` của Poker **không dùng được** ở Liêng: client gọi `getPlayer("")` rồi dùng kết quả không kiểm.

Ba vòng: client không đếm vòng (SO-LUAT §14.2). [ĐỊNH NGHĨA, gửi làn So luật A] Bước đóng một vòng cược và mở vòng sau ra **một** `701`:
`fP` = nước đóng vòng, `tP` = ghế mở vòng sau. Không có khung mới. Hết vòng 3 ⇒ `702` như mọi nước kết ván. Ở đầu vòng mới cược mọi ghế
bằng nhau ⇒ client hiện Xem (:886 nhánh sau).

## 8. `709` — lật bài cho cả bàn

- Lên `{cmd:709, cs:[mã]}`, **một lá mỗi lệnh** (LMH:100-110; gọi ở LC:1240-1247); tối đa 2 lá (:1244, :1249).
- Xuống `{uid, cs}` (LC:1100-1120):
  - ghế mình: đánh dấu lá đang chọn `listCardScripts[flipCardIndex]` (:1104-1112). 🔴 `flipCardIndex` = −1 thì `TypeError` ⇒ server chỉ gửi
    `709` của một ghế để trả lời lệnh `709` của chính ghế đó. Sunwin đã vậy: `709` chỉ sinh từ `Round.Show` (`LiengRound.cs:81-97`).
  - ghế khác: chỉ lật `cs[0]` (:1116). Client gửi một lá mỗi lệnh nên đủ.

Giống Sunwin.

## 9. `702` — kết ván

`finishGame` LC:939-963 → `changeTurn(e, i, true)` (:961) → `runFinishAnimation` (:962, :964-988) [ĐỌC].

**`fP` bắt buộc, là ghế thật.** `i.fP.uid` đọc không kiểm (:950). Rồi `changeTurn` đi nhánh `fP` (:830-896; phần tự gửi bị bỏ vì `n` = true)
và `updateUserFinishGame(fP)` (:975). Sunwin bỏ `fP` khi ván kết mà chưa ai đi nước nào: mọi ghế, hoặc mọi ghế trừ một, đã hết chip vì tiền
sàn (`Round.cs:362-376` → `LiengFrames.cs:102-109`).
- [ĐỊNH NGHĨA, lead chốt L-L2] Ca đó đời B gửi `fP` = dòng kết quả của ghế **đầu tiên trong `lpi`**, `pS` 3 (Xem), `cb` = cược của nó; ghế đó không lặp
  trong `ps`. `pS` 3 không gây gì thấy được: không đổi `maxBet` (:875), không chạy chồng cược (:877, vì `n` = true), không tối bài; nhãn
  "Xem" bị ẩn cùng nhịp (:1056).
- Cũng ca đó, client không lật bài của mình: nó chỉ lật ở `701` không `fP` (:897-900), mà Sunwin không gửi `701` nào (`LiengRound.cs:182-184`).
  Bài mình nằm úp suốt màn kết quả, trừ khi người chơi đã tự lật lúc nặn. [ĐỊNH NGHĨA, lead chốt L-L3] Đời B gửi thêm `701` trần `{cmd:701}` (không
  `tP`, không `fP`), CHỈ ở ca này, ngay trước `702` ⇒ client lật bài mình (:897-900). Thanh không chạy vì không có `tP` (:824). Bảng ô tự
  động (`listBtnTool`) hiện một nhịp ở ghế chưa úp (:911-916: `tP` vắng nên không ghế nào là ghế tới lượt), rồi `finishGame` ẩn đi (:945).
  e2e phải thấy bài mình lật trên màn kết quả và không còn bảng ô tự động.

Một dòng kết quả (`ps[i]`, và `fP`; LC:1036-1084):

| Ô | Đọc ở | Nghĩa | So Sunwin |
|---|---|---|---|
| `uid` | :1037, :1043 | ghế thật (`playerStatusUI` dùng không kiểm, :1056) | Giống |
| `m` | :1039; :1066 / :1082 | chip sau quyết toán; ghế thắng thì đặt sau 3,7 s | Giống |
| `mX` | :1040, :1076 | số trên hoạt cảnh thắng | Giống |
| `rM` | :1041, :1055 | `_realMoney` (ngưỡng rời bàn) | Giống |
| `rh` | :1042, :1064 | 0–9 điểm, 10 Ảnh, 11 Liêng, 12 Sáp (LSU:16-38); vắng ⇒ khung điểm không hình, không lỗi | Giống |
| `cs` | :1044-1046 → :926-938 | lật bài ghế khác; kiểm `null` | Giống |
| **`iw`** | :1038, :1047-1054, :1064-1083 | dòng mình: tiếng thắng / thua; mọi dòng: hình điểm `_win` / `_lose`, hoạt cảnh thắng, `MoneyUI(mX)`, đặt chip trễ. [ĐỊNH NGHĨA] `iw = (mX > 0)` mọi dòng, như Poker L1 | **Mới** |
| `pS`, `cb` | :955-957 → `changeTurn` | chỉ ở `fP` | Giống |
| `u`, `dn`, `mX` ở gốc khung | :954-956, :1038 | đọc rồi bỏ | không gửi |

`pots[{m, uid}]` (LC:989-1035): `getPlayer(uid)` rồi `c.node.parent` không kiểm (:1010-1014) ⇒ ghế thật. Mỗi nồi một chồng dựng mới theo
danh sách (:996-1009) ⇒ không giới hạn số nồi (Poker chỉ 5 ô). `id`, `dn` đọc rồi bỏ (:996) ⇒ `id` giữ từ 0 như Sunwin.

Mọi `uid` ở `702` phải còn ngồi trên client: không gửi `200` `t 2` cho ghế được chia trước `702`. Như Sunwin.

## 10. Lệnh client gửi

Mọi lệnh là `[5,"Simms",roomID,{…}]` [ĐỌC]:

| cmd | Thân | Gửi khi | Nguồn |
|---|---|---|---|
| `704` | `{cmd, b}` | TỐ lần hai (lần một mở danh sách mức); `b` = mức đã chọn, ≠ 0 — phần THÊM trên mức theo, như Sunwin (§11) | LMH:72-77; LC:1158-1199 |
| `705` | `{cmd}` | THEO; tự gửi khi bật "Theo mọi cược" và còn thiếu (:886, :889) | LMH:78-82; LC:1138-1147 |
| `706` | `{cmd}` | ÚP; tự gửi khi bật "Úp / Xem" và còn thiếu (:886, :889) | LMH:88-92; LC:1129-1137 |
| `710` | `{cmd}` | XEM; tự gửi khi bật "Úp / Xem" và đã đủ (:886, :894) | LMH:83-87; LC:1148-1157 |
| `709` | `{cmd, cs}` | lật bài (§8) | LMH:100-110 |
| `699` | `{cmd, m}` | mua chip (§2) | LMH:116-122 |

- Nút chính chỉ hiện khi tới lượt mình (:902-916). Chặn bấm lại 2 s cho Úp / Theo / Xem, 0,3 s cho Tố; mốc đặt lại ở mỗi `701` (:822).
  **Không khoá nút sau khi gửi** (khác cờ `isClick` của Poker).
- Hai ô tự động: `isCheckCall` ("Theo mọi cược") và `isCheckUpXem` ("Úp / Xem"). Bật ô này thì tắt ô kia (:1210-1225). Xoá lúc chia và lúc
  kết ván (:344-345, :1090-1091).

### 10.1 Lệnh trùng: hai bản cho một `701`

Khi `701` trao lượt cho mình và đó không phải `702`, client chạy hai bước liền (:885-896):
1. Theo mức: còn thiếu (`maxBet` > cược mình) ⇒ THEO nếu `isCheckCall`, không thì ÚP nếu `isCheckUpXem`; đã đủ ⇒ XEM nếu `isCheckUpXem`.
2. Theo `fP.pS`: Tố / Tất tay ⇒ lại THEO nếu `isCheckCall`, không thì ÚP nếu `isCheckUpXem`; Xem ⇒ lại XEM nếu `isCheckUpXem`.

⇒ Hai bản giống hệt (`705 705`, `706 706` hoặc `710 710`) đi liền nhau trong cùng một nhịp JS. Điều kiện: ghế ngay trước mình vừa Tố / Tất tay
và mình bật một ô tự động; hoặc ghế đó vừa Xem và mình bật "Úp / Xem". Bấm tay không bao giờ gửi đôi (chặn 2 s).

Server hôm nay (luật Sunwin) xử bản thứ hai:

| # | Lúc bản thứ hai tới | Kết quả |
|---|---|---|
| a | Lượt đã sang ghế khác | `NotYourTurn` ⇒ `[5,{cmd:1, mgs:"Chưa tới lượt của bạn."}]` ⇒ popup (LC:232-236). Gặp ở hầu hết lần tự động |
| b | Mình vừa ÚP | cũng `NotYourTurn`: ghế đã úp không bao giờ tới lượt (`Round.cs:607`) ⇒ popup |
| c | Nước của mình kết ván | bàn đã sang quyết toán ⇒ bỏ im (`TableActor.Round.cs:81-85`). Ổn |
| d | Ba vòng: nước của mình đóng vòng, và vòng sau mở ở chính mình | bản thứ hai rơi vào lượt mới. `705` khi cược đã bằng mức bàn được nhận như XEM ("a call with nothing to call is a check", `Round.cs:415-418`) ⇒ người chơi mất quyền quyết ở vòng mới |

Ví dụ ca d: hai ghế, mình mở vòng 1. Mình Xem, đối thủ Tố, mình tự Theo (hai bản). Vòng 1 đóng; vòng 2 mở ở mình; bản thứ hai Xem hộ mình.
Hệ cũ đã đo đúng lỗi này (`_ke-thua/CardGame-rules/Lieng/Rules/LiengBetting.cs`, chú thích "Chốt 2"). Hệ cũ chặn bằng khoảng cách thời
gian; đề xuất dưới đây không dùng đồng hồ.

Ca d chỉ có với `705` [SUY, theo thứ tự lượt L4]:
- `706`: ghế đã úp thì không còn lượt.
- `710` đóng vòng nghĩa là mọi ghế đều Xem, ghế đóng là ghế cuối. Vòng sau mở ở ghế đầu còn cược được, khác ghế đóng.

### 10.2 Bỏ bản trùng — lead chốt L-L1 (14/12) [ĐỊNH NGHĨA]

- **R1.** Bỏ im ĐÚNG MỘT lời từ chối: `NotYourTurn` (`Round.cs:607` → `LiengWords.NotYourTurn`, `LiengRound.cs:231`), và chỉ cho ghế mang
  dấu R1. Ghế mang dấu = ghế đã có một lệnh cược **của chính nó** (`704`, `705`, `706`, `710`; không phải máy làm hộ) được nhận kể từ lần
  được trao lượt gần nhất. Bỏ im = `Handle` trả `RoundStep.Unchanged` (`TableGame.cs:250-251`): không khung `1`, không đổi lượt, không đổi
  đồng hồ. Giải ca a, b.
  - Mọi lời từ chối khác vẫn ra khung `1` như Sunwin, kể cả cho ghế mang dấu: `704` có `b` không hợp lệ (bị từ chối trước luật,
    `LiengRound.cs:107-110`), lật bài sai (`709`), Tố sai mức, phải theo hoặc úp, đang nặn.
  - **Dấu là trạng thái bàn trong bộ nhớ, không chạm tiền**: một tập ghế, ô riêng của giá trị `LiengRound` như `_clock` (:44-45). Không vào
    bản ghi ván (`_transcript`), không vào DB, không vào khung. Ván mới bắt đầu với tập rỗng (`Dealt`, :57-68).
  - **Đặt dấu**: trong `Handle`, ở nhánh luật nhận lệnh của người chơi (`Round.Apply` không từ chối, `byMachine: false`; :112-115) ⇒ thêm
    `seat`. Nước máy làm hộ (`Elapsed`, :132-142) không đặt dấu. Lật bài (`709`, :81-97) không đặt, không xoá.
  - **Xoá dấu**: mỗi lần trao lượt, trong `Told` (:163-209): ghế được trao lượt ở bước mới (`state.TurnSeat`; tức `tP` của `701`, kể cả
    `701` mở cược) bị bỏ khỏi tập. Vì vậy lệnh trễ của ghế đã được trao lượt lại rồi bị máy làm hộ vẫn nhận "Chưa tới lượt của bạn." như
    Sunwin.
- **R2.** Chỉ `705`, của ghế đang tới lượt, khi cược của ghế đã bằng mức bàn ⇒ bỏ im (`RoundStep.Unchanged`); lượt và đồng hồ vẫn của ghế
  đó. Giải ca d. Một `705` còn phải theo thì đi luật như thường (Theo).
  - Client đời B không bao giờ gửi `705` khi đã đủ: nút Theo ẩn (:886 nhánh sau, :907-910, :418-424), và ô "Theo mọi cược" không gửi
    gì khi đủ (:886). Lead đọc thêm LC:874-875: client chọn Theo hay Xem theo `maxBet`, là `fP.cb` lớn nhất đã thấy (đặt về 0 ở `reset`,
    :333), không bao giờ lớn hơn mức bàn ⇒ mỗi `705` client tự gửi (không phải bản trùng) đều có mức bàn > cược mình. Vậy `705` khi đủ trên
    dây đời B chỉ có thể là bản trùng. Lệch trần ở §11.1 chỉ nằm ở danh sách Tố (`currentBet`), không ở nút Theo / Xem.
  - Dây Sunwin giữ "Theo khi đủ là Xem": ô "Theo tất" của client Sunwin tự đếm cược và có thể gửi THEO khi đã đủ (`Round.cs:415-418`).
  - **Vì sao đời B không hiểu `705` khi đủ thành Xem như Sunwin** (L-L1): trên dây đời B `705` đó chỉ có thể là bản trùng (trên). Hiểu
    thành Xem tức là bản trùng quyết hộ người chơi ở vòng mới (ca d): lượt mất, đồng hồ của ghế sau chạy. Bỏ im là cách đọc duy nhất
    không quyết gì thay người chơi; lượt và đồng hồ vẫn của ghế đó, nó tự chọn Xem / Tố / Úp.
- **Ca còn sót** [SUY]: một ghế khác tố lại, và lượt quay về mình TRƯỚC khi bản thứ hai tới. Hai bản đi liền trong một lần gửi, nên ghế kia
  (người hay bot) phải nhận `701` và trả lời trong khe giữa hai khung. Nếu có, bản thứ hai làm đúng điều ô tự động của client sẽ làm ở
  lượt ấy (Theo hoặc Úp) ⇒ không cần chặn.
- **Chỗ đặt**: `LiengRound.Handle` (`Platform.GameHost/Games/Lieng/LiengRound.cs:73-116`), trước `Round.Apply`. Đây là tầng game của host:
  không phải tầng bàn (seam đông cứng), không phải `ISocketDialect`. Luật thuần không đổi: R1, R2 chỉ quyết định một lệnh có tới luật hay
  không.
  - Bật theo dây của bàn: `TableWireKind` chọn một lần trong `SocketDialects.TablesOf` (`SocketDialects.cs:130`), đọc một lần ở
    `CardTableHosting` (`configuration.CardTablesWire()`, `CardTableHosting.cs:95`) và đưa vào `LiengGame(gameId, wire)` như Poker. Không
    có kiểu `IPokerWire` nào: Poker cũng chọn bằng `TableWireKind` (lead cổng, Q2 15/12). Không rẽ nhánh theo tên cổng.
  - **Đã làm (15/12, nhánh `portal/lieng-genb`)**: `LiengRound` giữ `_wire` và `_echoSeats` (tập ghế mang dấu, `ImmutableHashSet<int>`).
    R2 ở `LiengRound.cs:139`, trước `Round.Apply`; R1 ở :150, chỉ khi luật trả `NotYourTurn`; đặt dấu ở :155 (lệnh của người chơi được
    nhận); xoá dấu trong `Told` (:205-207) cho `state.TurnSeat`. `Elapsed` (nước máy, mở cược) và `709` chuyển tập đi nguyên.
  - **Dấu không sống qua gì ngoài ván**: ván mới bắt đầu với tập rỗng (`Dealt`, :81-91). Trang vào lại (`202` có `re:true`) chỉ đọc
    `ViewOf`, không đổi ván, nên không đổi dấu: lệnh đầu của ghế ở lượt kế vẫn được nhận vì lượt mới đã xoá dấu của nó. Host khởi động
    lại thì không có ván nào chạy tiếp: lượt quét các epoch cũ huỷ-hoàn mọi ván dở (`TableHost.cs:324-345`), nên không có dấu nào phải
    khôi phục.
  - Dây Sunwin: R1, R2 tắt, khung giữ nguyên byte. Lead: chưa có bằng chứng client Sunwin gửi đôi.
- **Chốt kiểm** (Giai đoạn 2; PostgreSQL thật; dây đời B, JSON):
  - hai `705` liền nhau từ một socket sau một lần Tố ⇒ đúng một `701`, không khung `1`, sổ ghi một lần Theo. Đột biến bỏ R1 ⇒ có khung `1`
    "Chưa tới lượt" ⇒ đỏ.
  - ca d (hai ghế, ba vòng) ⇒ sau bản thứ hai lượt vẫn của ghế đó; không `701` nào mang `fP` Xem của nó. Đột biến bỏ R2 ⇒ đỏ.
  - `705` còn phải theo (ghế trước vừa Tố; lệnh đầu tiên của ghế trong lượt) ⇒ nhận là Theo: một `701` có `fP.pS` 2, sổ ghi Theo. Đột biến
    R2 nuốt mọi `705` ⇒ đỏ.
  - lệnh trễ sau khi máy làm hộ ⇒ vẫn có khung `1`. Đột biến đặt dấu cả ở nước máy ⇒ đỏ.
  - ghế mang dấu gửi `704` với `b:-1`, rồi `709` với lá không có ⇒ mỗi lệnh một khung `1`. Đột biến R1 nuốt mọi lời từ chối của ghế mang
    dấu ⇒ đỏ.
  - dây Sunwin: bản thứ hai nhận khung `1`; `705` khi đủ là Xem; khung giữ nguyên byte.

## 11. Mức tố: không kẹp — server giữ luật Sunwin, vá client chỗ tính sai

Theo khuôn `HOP-DONG-POKER.md` §11 (lead cổng, 2026-12-14): server từ chối TỐ ngoài khoảng như Sunwin; dây đời B không có cờ kẹp; client
tính sai thì vá client. SO-LUAT §14.3 trên main vẫn ghi "lead chọn (a) kẹp" (13/12); quyết định đó đã bị thay ⇒ báo làn So luật A sửa.

### 11.1 (a) Trần danh sách Tố của client KHÁC trần luật [ĐỌC, G và H]

- Luật (`Games.Lieng/Round.cs:613-619`): trần = min(chip mình sau khi theo, chip-sau-khi-theo lớn nhất của các ghế khác CHƯA ÚP); thấp
  nhất = min(`b`, trần); trần ≤ 0 ⇒ không được tố.
- Client (`onBtnToClicked`, LC:1158-1199):
  - phần phải theo `n = currentBet − cược mình`, `o = chip còn − n` (:1163);
  - `a` = chip còn lớn nhất của ghế khác trong `playersPlaying` (:1163-1173); `o = min(o, a)` (:1174);
  - các mức: `b`, `2b`, … dưới `o`, rồi chính `o` (:1176-1188).
- Khác luật ở ba chỗ (SO-LUAT §14.3):
  - `currentBet` là `cb` của nước không-úp cuối (:846-849), không phải mức bàn: lệch khi nước đó là tất tay thiếu;
  - ghế khác tính bằng chip còn, không trừ phần ghế đó còn phải theo;
  - `playersPlaying` dựng lúc chia (:551-553, :568), không bỏ ghế đã úp.
- Ba bàn ví dụ ở SO-LUAT §14.3 đều cho trần danh sách cao hơn trần luật ⇒ chọn mức trên cùng bị từ chối.
- Mức thấp nhất của client là `b`, hoặc `o` khi `o ≤ b` ⇒ trùng mức thấp nhất của luật. Các mức `2b`, `3b`… hợp lệ: luật không đòi bước.

### 11.2 (b) Trần ≤ 0: client KHÔNG chắc ẩn nút Tố [ĐỌC]

- Nút Tố ẩn khi `currentBet − playerBetBefore ≥ chip mình` (:860-867). `playerBetBefore` là cược CŨ của ghế vừa đi (:848), không phải của
  mình ⇒ client so phần tăng của ghế đó với chip mình, không so phần mình còn phải theo.
- Nút ẩn khi mọi ghế khác có chip 0 (:853-859, :868-872): đếm cả ghế không được chia và ghế đã úp.
- `701` mở cược (không `fP`) không xét gì: nút Tố giữ như lúc chia, tức là hiện (:537).
- Bấm Tố khi `o ≤ 0`: danh sách chỉ có `[o]` (:1176-1178). `o` = 0 ⇒ không gửi (:1191). `o` < 0 ⇒ gửi `704` với `b` âm ⇒ server không
  nhận `b ≤ 0` (`LiengRound.cs:242-243`) ⇒ "Mức tố không hợp lệ.", không đổi gì.

### 11.3 (c) Lời từ chối: server đúng; nút không treo

- **Server**: `Round.Check` trả `CannotRaise` / `RaiseOutOfRange` (`Round.cs:399-410`) ⇒ `LiengWords.BadRaise` (`LiengRound.cs:229-239`).
  Tầng bàn chỉ gửi `[5,{cmd:1, mgs}]` cho ghế đó rồi dừng: không đổi lượt, không ghi gì (`TableActor.Round.cs:92-95`).
- **Client**: popup `mgs` (LC:232-236). Không có cờ khoá nút. Tố chặn 0,3 s (:1160), danh sách đã đóng sau khi gửi (:1192) ⇒ bấm Tố lại mở
  danh sách, chọn mức khác được ngay. Không cần vá kiểu VP-1 của Poker.

### 11.4 Vá client VL-1 (gửi làn Client)

Trong LC, tính trần như luật:
- mức bàn `M`: lấy `mb` server đã gửi ở `701` / `202` (client hôm nay không đọc), hoặc cược lớn nhất của các chồng còn trong ván;
  `701` mở cược không có `mb` ⇒ `M = b`.
- trần = min(chip mình − (`M` − cược mình), lớn nhất trên các ghế khác CHƯA ÚP của chip − (`M` − cược ghế đó)).
- Danh sách mức giữ cách dựng hôm nay (`b`, `2b`, … dưới trần, rồi trần), trên trần mới. Trần ≤ 0 ⇒ ẩn Tố, ở mọi `701` tới lượt mình, kể cả
  `701` mở cược.
- Ghế đã úp: client biết từ `fP.pS` = 1 (:836-845) và `202` `pS` 1 (:425-431).
- Sửa ở G `T585` và H `T585` (cùng dòng).
- **Người chơi thấy gì khác**: mức trên cùng của danh sách Tố có thể nhỏ hơn hôm nay, bằng đúng mức server nhận; nút Tố ẩn khi không tố được.
  Theo chỉ thị chủ 14/12 (luật ảnh không ghi ⇒ theo backend, vá client), không cần hỏi chủ.
- **Cách kiểm**: Preview của editor; dựng lại ba bàn i / ii / iii của SO-LUAT §14.3 ⇒ mức trên cùng là 1.800 / 2.900 / 3.900; bấm ⇒ có
  `701`, không popup lỗi.
- **Lead duyệt VL-1 (L-L4)**: em gửi thẳng làn Client 14/12; vá vào gói sau (gói 14/12 đang build). Trước khi có bản build vá, lead chấp
  nhận như Poker: ở các bàn kiểu i / ii / iii, chọn mức trên cùng ⇒ popup "Mức tố không hợp lệ."; server không ghi gì, người chơi chọn
  lại được (§11.3).
- **Tình trạng 14/12** (làn Client báo; người lập xem diff Go88): đã làm, mỗi client một commit: Go88 `eb90b6a13` (`portal/go88-m1`), Hitclub
  `d1356d781` (`portal/hitclub-m1`). Mức bàn `M` lấy `mb` của `701` / `202`; trần tính trên các ghế chưa úp; trần ≤ 0 thì ẩn Tố. Preview đạt
  cả hai client: ba bàn i / ii / iii ra 1.800 / 2.900 / 3.900; trần 0 thì ẩn nút; đột biến tính cả ghế úp ⇒ bàn i ra lại 9.800. **Chưa build**:
  vào lần build gộp kế. Còn phải kiểm khi có server đời B (Giai đoạn 2): bấm mức trên cùng ⇒ `701`, không popup.

### 11.5 Chốt kiểm (Giai đoạn 2; PostgreSQL thật)

- Bài dây đầu–cuối, JSON, dây đời B: tới lượt, gửi `704` với `b` = trần + 1.
  - Nhận đúng một khung `[5,{cmd:1, mgs:"Mức tố không hợp lệ."}]`, chỉ ở socket đó.
  - Không có `701` / `702`; lượt vẫn của ghế đó.
  - Số dòng cược và sổ cái của bàn không đổi: đếm trước và sau, trên DB.
- Cùng bài với `b` = trần ⇒ nhận. Với `b` = −1 ⇒ từ chối như trên.
- Dây Sunwin: cùng lệnh, cùng lời từ chối, khung giữ nguyên byte, cả MessagePack lẫn JSON.

## 12. Lá úp — ai thấy gì

Như Sunwin (`../../HOP-DONG-LIENG.md` §8). Ô mới không mang lá:

| Khung | Mang lá của | Ai nhận |
|---|---|---|
| `700.cs` | người nhận | chỉ người nhận; ghế không được chia nhận `[]` |
| `700.ps` | không lá nào (`uid`, `pi`) | cả bàn |
| `202.ps[mình].cs` (vào lại) | người nhận | chỉ người nhận |
| `202.ps[*].cs:[]` | không lá nào | người nhận `202` |
| `200.p.cs:[]` | không lá nào | cả bàn trừ người ngồi |
| `709.cs` | lá ghế đó tự lật | cả bàn |
| `702.*.cs`, `*.rh` | tay lộ lúc kết ván | cả bàn |

`iw`, `fP` chọn ở ca không nước đi, `701` trần: không mang lá. Chốt (Giai đoạn 2): bộ soi bất-can-thiệp của Sunwin chạy trên dây đời B. Đổi
tay của ghế khác X ⇒ mọi khung tới người nhận giống từng byte cho tới `702`. Đột biến: `700.ps` mang `cs` của ghế ⇒ đỏ.

## 13. Tiền trên dây

Như Sunwin (`../../HOP-DONG-LIENG.md` §9): `m` chip ghế, `cb` cược cả ván, `mX` lãi / lỗ sau phế, `rM` ví chính + chip, `mMBI` / `MMBI`;
mọi số nguyên ≤ 2^53 − 1, số tuyệt đối. Client tự tính đúng một thứ: trừ tiền sàn lúc chia (LC:647-649). Điều đó đúng nhờ `700.ps` không có
`cb` (§6). Khác Sunwin: `iw`. `_realMoney` lấy `rM` ở `202` / `702` và `gold` ở `310` (§15).

## 14. Thời gian

| Mốc | Đời B | Server (Sunwin) | Kết luận |
|---|---|---|---|
| Nặn bài | thanh 10 s tính từ lúc nhận `700` (LC:567, :654-656); lật bài mình ở `701` không `fP` (:897-900) | mở cược sau 10,5 s: hoạt cảnh 1,5 + nặn 8 + đệm 1 (`LiengClock.cs:22-31`) | server đi sau khi thanh hết 0,5 s ⇒ giữ |
| Lượt | 20 s cứng (LC:827) | 20 + 1 s (`LiengClock.cs:13-19`) | Giống |
| Kết quả | dọn ở 5,5 s, `endGame` ở 6 s (LC:976-987); không dùng `tfeg` | `tfeg` 7.000 ms, pha kết quả 8,5 s (`LiengClock.cs:34-40`) | server mời ván sau khi client đã dọn ⇒ giữ |
| Tới ván | `708.T` | 15.000 ms (`LiengClock.cs:43`) | Giống |

## 15. Hành vi sẵn của client — ghi lại, không sửa

1. Không `try … catch` quanh bộ xử lý khung: một ô thiếu làm khung bỏ dở mà không báo gì (như Poker §15.1).
2. Vào lại lúc nặn bài: Sunwin gửi `rmT` 0 vì chưa ai tới lượt ⇒ thanh 0 s ở mọi ghế (LC:459-467). Chỉ là hình.
3. Ghế khác lật bài: chỉ vẽ `cs[0]` (LC:1116).
4. Dòng kết quả không `rh` ⇒ khung điểm không hình (LSU:16-38, `getSpriteFrame("_win")`).
5. Tự rời bàn khi `_realMoney < b` và sau 3 ván không thao tác (§2).
6. `310` đặt `_realMoney = gold` (ví, không cộng chip; GC:936-948), trong khi `202` / `702` đặt `rM` = ví + chip. Như Poker §15.4.
7. `LMH.receiveMessage` tự gọi đệ quy; mã chết (§1).
8. Nhãn Q-K-A lúc lật bài mình (§3).
9. Nhãn trạng thái `pS` ngoài 1–5 thì `listStringText[t − 1]` không có phần tử (PSU:14-23). Server chỉ gửi 1–5 ở `fP` (`LiengFrames.cs:311-314`).

## 16. So với Sunwin

| Mục | Sunwin (`../../HOP-DONG-LIENG.md`) | Đời B | Kết luận |
|---|---|---|---|
| Mã hoá | MessagePack, JSON | JSON | Khác (khung chung) |
| Số vòng cược | một (L3) | ba trọn (A13) | **Khác luật**: bản 2005 |
| `202.re` | `1` | `true` | Khác (§4) |
| `202` dòng mình | `cs` chỉ khi vào lại | `cs` mảng ở mọi `202`; gửi `[]` | Khác (§4) |
| `700` | `{cs, lpi}` | thêm `ps[{uid, pi}]` | Khác (§6) |
| `701` | `tP` luôn có; `fP` sau một nước | như vậy; ghế thật | Giống |
| `702.fP` | vắng khi không ai đi | luôn có, ghế thật | Khác (§9) |
| `702` dòng | `uid, m, mX, rM, rh?, cs?` | thêm `iw` | Đời B thêm ô |
| Ca không nước đi | không `701` | thêm `701` trần (L-L3) | Khác (§9) |
| Lệnh trùng | R1, R2 tắt | hai bản cho một `701` ⇒ R1, R2 bật (L-L1) | Khác (§10) |
| `704.b` vượt trần | từ chối | từ chối | Giống |
| Danh sách Tố | khớp trần luật | trần khác ⇒ VL-1 | Khác hành vi client (§11) |
| Lời từ chối | popup | popup, nút không khoá | Giống |
| `699` sau `202` | tự gửi khi chip 0 | không; mua chip cùng JoinRoom | Khung chung |
| `pots[].id` | từ 0 | không đọc | Giống |
| Nhãn Q-K-A tự chấm | Liêng | "1 điểm" tới khi vá | Khác hành vi client (§3) |

## 17. Hitclub khác gì

- Bundle `lieng`: năm tệp giống hệt sau khi chuẩn hoá `T###`, cùng số dòng (`TableBetUI` ở `T640` thay `T639`) [ĐO]. Ảnh luật trùng từng byte.
- `GameBaseController`, `PlayerView`, `PlayerStatusUI`: giống hệt [ĐO].
- `GameController`: Hitclub không đọc `As.chip` ở `310` (GC:281-288 Go88) ⇒ lệch dòng (bảng viết tắt); không chạm khung Liêng.
- `BaseScene`, `RoomController`: lệch dòng (bảng viết tắt), cùng mã ở các chỗ dẫn.

⇒ Một bảng dây đời B cho cả hai cổng.

## 18. Việc phải làm

**Phụ thuộc** (trước Giai đoạn 2):
- Bản ba vòng trọn (A13) của làn So luật A; mã chuẩn **2005** (lead chung xác nhận 2026-12-14). Bản ghi ván Liêng chọn luật theo gid
  (SO-LUAT §7). Yêu cầu dây cho máy mới: §7 (một `701` đóng vòng + mở vòng), §10.2 (R2 cần "cược ghế = mức bàn" lúc tới lượt).
- Khung chung (làn Bàn game bài): đọc `{m}` của JoinRoom cho gid 5; `re:true`. Em đã báo thẳng làn Bàn game bài 14/12 (theo lời lead).

**Host:**
- H1. Bàn gid client 5 dùng bản 2005: `LiengGame` / `LiengRound` như nay, với máy cược ba vòng.
- H2. R1, R2 trong `LiengRound.Handle`, bật bằng thuộc tính của dây Liêng đời B; dấu R1 đặt / xoá như §10.2 (L-L1).

**Dây** (đời B; cách gắn theo khung bàn chung):
- D1. Dây Liêng chọn một lần trong `SocketDialects`: Sunwin (`LiengFrames` như nay) và đời B. Các kiểu khung (`LiengFrameTypes.cs`) dựng qua
  dây; `ToWire()` của seam đông cứng giữ chữ ký.
- D2. `700` thêm `ps[{uid, pi:true}]`, không `cb`, không `pS` (§6).
- D3. `202`: `cs:[]` ở mọi dòng không mang bài; `re:true` (§4).
- D4. `702`: `fP` luôn có (ca không nước đi: §9, L-L2); `iw = mX > 0` mọi dòng.
- D5. `701` trần ngay trước `702`, chỉ ở ca không nước đi (§9, L-L3).
- D6. Bảng gid đời B 5 ↔ 2005; lệnh `699`, `704`–`706`, `709`, `710` đăng ký theo bàn → game.

**Client** (gửi làn Client; ghi "người chơi thấy gì khác" trong gói soát):
- VL-1. Danh sách và nút Tố tính trần như luật (§11.4). Lead duyệt (L-L4); em gửi làn Client 14/12; vào gói sau gói 14/12. **Đã làm 14/12**
  (Go88 `eb90b6a13`, Hitclub `d1356d781`), trong bản build 15/12 và mọi bản sau.
- Nhãn Q-K-A: đã có ở việc của làn Client (SO-LUAT §7).

**Thiết lập bàn:**
- P1. Bàn Liêng đời B theo Sunwin: mức cược, mua chip (`mMBI` 10 ×, `MMBI` 100 × mức cược), bàn 5 và 9 ghế, phế 2% từng nồi (M1–M3,
  SO-LUAT §14.4). **Lead chốt 14/12 (ảnh không ghi)**. Client đời B không có số nào: sảnh, mức và mua chip đều do server gửi.

**Câu trả lời của lead cổng (14/12):**
- L-L1. Duyệt R1 + R2 ở `LiengRound.Handle`, chỉ dây đời B; Sunwin tắt cả hai, giữ nguyên byte. Điều kiện: R1 chỉ bỏ im `NotYourTurn`; R2
  chỉ `705` khi cược đã bằng mức bàn, kèm bài cho `705` còn phải theo; dấu R1 là trạng thái bàn trong bộ nhớ, ghi rõ chỗ đặt và xoá. Đã
  ghi vào §10.2.
- L-L2. Duyệt: `fP` = dòng kết quả của ghế đầu `lpi`, `pS` 3, `cb` = cược của nó, không lặp trong `ps` (§9).
- L-L3. Duyệt `701` trần ngay trước `702`, chỉ ở ca không nước đi; e2e phải thấy bài mình lật và không còn bảng ô tự động (§9).
- L-L4. Duyệt VL-1; gửi thẳng làn Client, vào gói sau. Trước bản build vá: chấp nhận popup như Poker (§11.4).
- L-L5. P1 theo Sunwin (trên).

**Chốt kiểm khi nối** (ngoài mục 7 của phiếu chung):
- Một ván đầu–cuối trên PostgreSQL thật qua dây đời B: chia (`700` có `ps`), nặn, đủ ba vòng (có ván cả ba vòng chỉ Xem), tố, tất tay + nồi
  phụ ≥ 2, `702`. Sổ cân; tiền từng ghế đúng luật bản 2005.
- `700.ps`: bài dây; đột biến bỏ `ps` ⇒ đỏ.
- `202` dòng người nhận có `cs` mảng ở mọi `202` (chờ, ngồi xem, vào lại): bài dây; đột biến ⇒ đỏ.
- `702.fP` ở ca không nước đi: bài dây; đột biến bỏ ⇒ đỏ.
- Bỏ bản trùng: §10.2. Tố vượt trần bị từ chối, không ghi gì: §11.5. Không lộ: §12. Mỗi chốt có đột biến.
- Sunwin: `LiengFramesTests`, bài dây Liêng Sunwin, cả hai mã hoá, giữ nguyên byte.
- e2e client thật hai cổng (Hitclub qua giao diện; Go88 qua dây tới khi có bản build mới, phiếu chung mục 7.5): một ván ba vòng có bật ô
  tự động (không popup "Chưa tới lượt"); một ván không ai đi nước nào (bài mình lật trên màn kết quả, không còn bảng ô tự động; L-L3);
  sau bản build có VL-1: mức trên cùng của danh sách Tố ở vòng 1 và ở `701` mở vòng 2, 3 ⇒ `701`, không popup; đối soát sổ cái sạch.

**Trạng thái (15/12, nhánh `portal/lieng-genb` trên `cb05cd9b`; gói gửi lead cổng)**:
- H1, H2, D1–D6 đã làm.
  - Dây chọn bằng `TableWireKind` (§10.2): `LiengGame(gameId, wire)`, `CardTableHosting.cs:95`.
  - Bảng gid đời B: `SocketDialects.cs:124` (5 ↔ 2005). Host Sunwin không có dòng nào tới 2005 (bài
    `The_generation_b_wire_names_lieng_2005_by_the_clients_5_and_sunwins_wire_never_reaches_2005`).
  - Khung: `LiengFrames` (dây Sunwin giữ nguyên byte), `LiengFrameTypes`, R1/R2 ở `LiengRound` (§10.2).
  - Bot đọc `re` cả hai dạng (`1` và `true`, `LiengBotPlayer.cs:220-221`).
- Mua chip khi vào bàn (`{m}` của JoinRoom) chạy cho 2005: bài PG `BuyInAtJoin` nay dùng 2005 thật, không còn bảng gid "chỉ cho test".
- Chốt kiểm đã có:
  - PG (`GenerationBTablesOnPostgresTests.Lieng.cs`), ba ván qua dây đời B JSON:
    - (1) ba vòng: R1 (bản trùng của Xem, của Úp), R2 (ca d, khung `701` vàng), tố trên trần và tố −1 bị từ chối không ghi gì, tất tay;
    - (2) tất tay vào nồi phụ: hai nồi, mỗi dòng `702` khớp sổ;
    - (3) không ai cược được: `701` trần ngay trước `702`, `fP` là ghế đầu `lpi`.
  - Ván chỉ Xem cả ba vòng: ở tầng luật (`ThreeBettingRoundsTests.cs:23`); trên PG chưa có bài riêng (bài 1 có vòng 1 chỉ Xem).
  - Không PG: `LiengGenerationBFramesTests`, `LiengGenerationBTests`, `LiengTableRunTests` (ván ngẫu nhiên cả hai dây, hash vàng Sunwin giữ
    nguyên), bot đọc ảnh chụp vào lại ở cả hai dây.
  - Đột biến: xem NHAT-KY 15/12.
  - e2e không trình duyệt (`e2e/genb-lieng-wire.mjs`, pha `cardswire`, `E2E_CARD_GID=5`), client ứng viên 15/12: Go88 và Hitclub mỗi
    cổng 22 PASS, đối soát sạch. Ván ba vòng, mọi Xem / Theo gửi đôi như ô tự động, hai lần tố bị từ chối; đột biến tắt R1 ⇒ đỏ đúng bước R1.
- Còn mở:
  - e2e qua giao diện (Hitclub; Go88 sau bản build mới): ván có ô tự động, ván không ai đi nước nào (L-L3), VL-1 sau bản build.
  - Mở 2005 trên cổng: việc của lead cổng.
