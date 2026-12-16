# Hợp đồng dây — Mậu Binh đời B (Go88, Hitclub; gid client 4 ↔ mã chuẩn 2004)

Ngày: 2026-12-14 · Trạng thái: **lead cổng soát ĐẠT hướng 2026-12-14; L-M1–L-M4 đã trả lời (§18); D1–D5 đã làm 16/12 (§18, khối "Trạng thái")**. Giai đoạn 1 của làn Game bài 2. Nội dung: dây trong bàn Mậu Binh của client
đời B, và chỗ khác hợp đồng Sunwin `../../HOP-DONG-MAU-BINH.md`.

Luật của bản đời B đã xong trên main: bản `ScaledScoops`, mã chuẩn 2004, mọi host, công tắc đóng (bước M1–M4 của làn So luật A, SO-LUAT
§13.3–§13.4, main từ `e55858c5`; thùng phá sảnh A-2-3-4-5 ở §13.5, main `d4b4422f`). Bước M4 để lại cho làn này: "dây đời B (client
gửi 4, dây ánh xạ 4 ↔ 2004)". Khung bàn chung (sảnh, vào / ra, dòng ghế, `200`, `203`, `204`, `5`, `698`, chat, lỗi, vào lại) viết ở hợp
đồng khung bàn đời B `HOP-DONG-BAN-CHOI` của làn Bàn game bài (nhánh `portal/card-table`, `5f38f499`): ở đây chỉ ghi Mậu Binh dùng chúng
thế nào.

Mục lục: 0 Tóm tắt, nguồn luật · 1 Vận chuyển, gid · 2 Phần của khung bàn chung · 3 Lá và thứ tự 13 lá · 4 `202` · 5 `607`, `600` · 6 Lệnh
client gửi · 7 `603` và lời từ chối Báo Binh · 8 `602` · 9 Vào lại, ngồi xem · 10 Chế độ "xếp bài mới" (`608`, `10`, `11`) · 11 Ẩn danh ·
12 Lá úp · 13 Tiền · 14 Thời gian · 15 Hành vi sẵn của client · 16 So với Sunwin · 17 Hitclub khác gì · 18 Việc phải làm

**Nguồn:** mã client dịch ngược, chỉ đọc: Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`), Hitclub `H:\out\hitclub_PROJECT` (HEAD
`a2227eca9`), gốc `assets/`. Phía ta: main `88fdc610` (worktree của làn), cộng phần M2–M4 trên main tới `10657ab2`. Ký hiệu: **[ĐỌC]**
người lập mở dòng đó 2026-12-14 · **[ĐO]** đo bằng lệnh (diff, sha256, đọc prefab) · **[SUY]** rút ra, chưa kiểm trên client chạy ·
**[ĐỊNH NGHĨA]** client không ràng buộc, hợp đồng tự đặt (đề xuất, lead duyệt). Mọi dòng dẫn là [ĐỌC] trừ khi ghi khác.

Viết tắt (dòng của Go88; Hitclub ở cột phải và §17):

| Viết tắt | Go88 | Hitclub |
|---|---|---|
| MBC | `subgames/maubinh/scripts/T598/MauBinhController.ts` | cùng đường; tới :1318 cùng dòng, từ :1322 **trừ 1** |
| MBR · MBV · MBX · MBQ | `subgames/maubinh/scripts/T598/{MauBinhRequest,MauBinhViewModel,MauBinhXapBai,MauBinhQuickGuide}.ts` | cùng đường, cùng dòng |
| MBM · PIX | `scripts/T598/MauBinhMessage.ts` · `scripts/T598/PopupIntroduceXepBaiMauBinh.ts` | cùng đường, cùng dòng |
| MCC · MBAI · GCS | `scripts/T071/MauBinhCheckCard.ts` · `scripts/T597/MBAI.ts` · `scripts/T604/GameCardSprite.ts` | cùng đường, cùng dòng |
| GC · MGVM · GPM | `scripts/T606/{GameController,MainGameViewModel,GamePlayManager}.ts` | cùng đường; dòng Hitclub của GC ở §17; GPM :282 → :283, còn lại cùng dòng |
| GCM | `scripts/T606/GameConfigManager.ts` | cùng đường; dòng ghi từng chỗ ở §17 |
| CGR · MCH | `scripts/T642/{CardGameCommonRequest,MessageCardGameHandler}.ts` | `scripts/T643/…`; CGR và bảng `GAME` cùng dòng; `Global_Message` :253-254 → :251-252 |
| BS · RC · TLRN · TBV · PST | `scripts/T070/BaseScene.ts` · `scripts/T638/RoomController.ts` · `scripts/T638/TableListRoomChongQuayNew.ts` · `scripts/T631/TaoBanViewController.ts` · `scripts/T609/PopupSetting.ts` | BS :254 → :267, :301 → :312 · `T639/RoomController.ts` (:62 → :59, :132 → :122, :157 → :147) · `T639/…`, cùng dòng · `T632/…`, cùng dòng · PST :241 → :257, :262 → :278 |
| CPM | `scripts/T641/CommonPrefabsManager.ts` | `scripts/T642/…`: :707 → :727, :772 → :792 |
| PF | `subgames/maubinh/_frompack/MauBinhController_a6386f3e.prefab` (tên theo mã dịch ngược) | cùng tên; khác byte ở một nút giao diện (§17) |
| ẢNH | `resources/Help/luatCHoiMauBinh.png`, `luatCHoiMauBinh2.png` (prefab `Help/PopupHelpMauBinh`, CPM:707, :772) | trùng từng byte [ĐO sha256] |

---

## 0. Tóm tắt: đời B khác Sunwin ở đâu

Luật KHÁC Sunwin (SO-LUAT §13.1) nên đời B là bản 2004 `ScaledScoops`, đã có trên mọi host (M4). Dây trong bàn thì **gần trùng** Sunwin:
mã lệnh `600`–`607`, ba mã `gS` 1 / 4 / 5, `re`, `fi`, thứ tự 13 lá, cách đọc `gr`, mã `rr`, công thức độ dài màn kết quả đều như hợp đồng
Sunwin [ĐỌC]. Bộ khung `MauBinhFrames` (`backend/src/Platform.Protocol/MauBinh/MauBinhFrames.cs`) dùng lại nguyên. Chỗ khác:

1. **gid 4 ↔ 2004** trên dây đời B (§1). gid 4 trên dây Sunwin vẫn là bản 4 `FlatScoops`.
2. **Báo Binh bị từ chối**: client đời B không có nhánh nào cho `{cmd:1, c:600}`. Khung lỗi thiếu `mgs` thì không hiện gì (MGVM:165-176), và
   hai nút Xếp xong / Báo Binh khoá tới khi client tự nộp lúc đồng hồ còn 1,9 s (§7.2). Lead chốt L-M1: gửi `mgs` kèm `603 {iar:false}` cho
   riêng người báo.
3. **Chế độ "xếp bài mới"** của client: `608` (lúc xếp) và plugin `10` / `11` (lưu / hỏi cài đặt) server bỏ qua; `202` không bao giờ mang
   `nArr`, `fPNArr`, `aCs`, `aiCs` (§10; M4 đã duyệt phần `608` và `nArr`).
4. **`606` là nhịp 5 s** (MBC:992, :1024-1027), không phải "sau mỗi lần đổi lá" như Sunwin. Server vẫn nhận im lặng; ván lấy bản cuối.
5. **`rr` 4 / 5 trùng Sunwin**: 4 = 6 Đôi, 5 = 5 Đôi 1 Xám [ĐO: uuid prefab gắn vào ô hiệu ứng]. Bẫy §9 mục 1 của hợp đồng Sunwin
   ("Go88: 4 = 5 đôi 1 xám") là của client Go88 CŨ (bắt gói hệ cũ), không áp cho client đời B này (§8.2).
6. **Ẩn danh mặc định bật** trên mọi bàn bài đời B: profile của cổng không gửi `isAnDanh`; lead giữ mặc định đó (§11, L-M2 — chung cho Tiến
   Lên, Sâm, Phỏm, Catte).
7. **Tạo bàn bắt buộc mật khẩu** (TBV:122) ⇒ bị từ chối như gid 1 / 2 / 11 chừng nào ta chưa có bàn mật khẩu; vá V2 phủ cả gid 4
   (§2, L-M4).
8. Client đời B đọc thêm ô `hsc` theo DÒNG cho dòng có `rr` (MBC:1107). Server không gửi ô đó ⇒ dòng `rr` không vào màn so chi, như Sunwin
   (§8.1).
9. Người xem không thấy màn kết quả: client chỉ chờ rồi dọn bàn (MBC:1219, :1723-1731). Hành vi sẵn, không sửa.

Không có vá client mới. Vá `checkTPS` của SO-LUAT §13.5 là việc của làn Client (hàng "Chờ gói").

### 0.1 Nguồn của từng luật

Chủ chốt 14/12: luật theo ảnh luật của client; ảnh không ghi thì lead chốt; ảnh có thì bắt buộc, không tự sửa. Đối chiếu đầy đủ ở SO-LUAT
§13.1; tiền ở §13.3; host ở §13.4 (main). Tóm lại:

| Luật | Nguồn | Theo | Sunwin |
|---|---|---|---|
| 4 người, chi 5 / 5 / 3, so với từng nhà | ảnh | ảnh | khớp |
| Thứ tự bộ; sảnh A-2-3-4-5 nhỏ nhất, 10-J-Q-K-A lớn nhất | ảnh | ảnh; bộ chấm chi của client đo 0 chi lệch (SO-LUAT §13.1) | khớp |
| Thùng phá sảnh A-2-3-4-5 nhỏ nhất trong các thùng phá sảnh | ảnh; client chưa vá chấm nó ngang thùng phá sảnh lớn (`checkTPS`, MCC:223-230) | ảnh, chỉ bản 2004 (lead chốt 14/12, SO-LUAT §13.5); vá `checkTPS` ở mục "Chờ gói" của làn Client | khác |
| Mỗi chi = một lần tiền cược | ảnh | ảnh | khớp |
| Thưởng chi (xám chi cuối 6, cù lũ chi giữa 4, tứ quý chi đầu 8 / chi giữa 16, TPS chi đầu 10 / chi giữa 20) | ảnh; client không giữ bảng, chỉ hiện `gr[].sc` server gửi (MBC:1116-1138) | ảnh (bản 2004) | **khác** (L1) |
| Mậu Binh ăn trắng (6 đôi 8 … sảnh rồng đồng hoa 100) | ảnh | ảnh | khớp (L3) |
| Sập hầm 1 ×, sập làng 2 × "tổng số chi đã thua" | ảnh | ảnh; chủ chốt cách đọc 13/12 và 14/12 (A11) | **khác** (L2) |
| Binh lủng "mỗi chi thua đền x2" | ảnh | ảnh; chủ chốt 13/12 + 14/12 (A12) | **khác** (L4) |
| Lủng khi hai chi bằng điểm | ảnh không ghi; client so bằng `soSanhMauThau` (MBC:811) | lead chọn (a) 13/12: theo client Go88 | khác ở bốn nhóm (SO-LUAT §13.1) |
| Phế | ảnh không ghi | 2% theo số đo hệ cũ 7/7 (M4); báo chủ khi xin mở 2004 | khớp (L7) |
| Mức giữ | suy từ luật tiền | 432 × cược ở bàn 4 (M4); báo chủ khi xin mở 2004 | khác (300 ×) |
| 12 mức cược, bàn 4 ghế, đếm ngược 7 s, 60 s xếp | ảnh không ghi | như Sunwin (M4) | khớp |

Không có câu hỏi luật mới cho làn So luật A: mọi điều trên đã chốt ở M1–M4.

## 1. Vận chuyển, gid

- Socket card, zone `"Simms"`, chỉ JSON. Lệnh lên `[5,"Simms",roomID,{cmd,…}]` (MBR:28-75; `RoomPlugin_Type`) — **không mang gid**. Khung
  xuống `[5,{cmd,…}]` → MGVM → GC → MBC:266-277 (gọi `super.onReceiveMessage` trước) → `onMauBinhEventReciveHandle` (MBC:278-318).
- gid client **4** (`GAME.BINH = 4`, MCH:84; `"vgcg_4"`, MCH:130); màn bàn đặt `gameID = GAME.BINH` (MBV:21). gid 4 của Sunwin cũng là Mậu
  Binh, nhưng luật khác ⇒ bảng gid đời B ghi **4 ↔ 2004**. Không bao giờ hiểu gid 4 của đời B là bản 4 Sunwin.
- Định tuyến `603`–`606` theo (zone, phòng → game, cmd) (`CLAUDE.md` §8).
- MBC nhận `600`, `603`, `602`, `607`, `604`, `605`, `606` (MBC:266-277), nhưng chỉ có nhánh cho `600`, `607`, `603`, `602` (MBC:278-318).
  `604`, `605`, `606`, `608` là lệnh LÊN; server không gửi xuống.
- Mã lệnh: MBM:2-10 (`608 UPDATE_ARRANGE_NEW_CARDS_STATE` là mã chỉ đời B có).

## 2. Phần của khung bàn chung

Mậu Binh kế thừa `GameController` (MBC:73) như Poker, không qua `GameBaseController` như Tiến Lên / Sâm. Vì vậy `gS` và `re` do MBC tự đọc
(§4), không theo bảng `gS` của `HOP-DONG-BAN-CHOI` §3.2.

| Khung | Mậu Binh dùng | Nguồn |
|---|---|---|
| Sảnh `300` | `{cmd:300, aid:"1", gid:4}`. Ngoài hai thẻ chung, chỉ bật thẻ "BÀN 4 NGƯỜI", và đó là thẻ mặc định (`RoomType.BAN4NGUOI`); thẻ "TẤT CẢ" đổi nhãn thành "MẬU BINH (n)". Dòng `rs` mang `Mu: 4` để hiện ở thẻ mặc định | RC:62-66; TLRN:75-76, :133-142, :389-390 |
| Chơi nhanh `307` | `{cmd:307, aid:1, gid:4, inc:false}`: **không `b`, không `Mu`** (gid 4 không thuộc nhánh Liêng / Xì Tố / Poker). Sunwin đã xử (`HOP-DONG-BAN-CHOI` §2.3) | RC:157-176; GPM:402-409 |
| Tạo bàn `311` → `308` | `311` cần trả `b[]` (12 mức của 2004). Popup: chỉ "4 Người" (TBV:60-66). 🔴 **Ô mật khẩu bắt buộc**: gid 4 không nằm trong danh sách miễn (Xóc Đĩa, Poker, Liêng, Xì Tố, Ba Cây) ⇒ `308` luôn mang `pwd`, và ta từ chối bàn mật khẩu (`HOP-DONG-BAN-CHOI` §2.4). Lead (L-M4): vá V2 bỏ bắt buộc mật khẩu cho mọi game bài đời B chưa có bàn mật khẩu, gồm gid 4 và 8 — cả hai đi nhánh `t === GAME.PHOM \|\| t === GAME.BINH` (TBV:60-66) và điều kiện ô mật khẩu (TBV:122); Hitclub `scripts/T632/TaoBanViewController.ts`, cùng dòng | TBV:60-66, :122; GPM:428-440 |
| `202` phần chung | `hpwd`, `cH` (GC:338-362); dòng ghế qua `addPlayerWithDict` (GC:440-445). Dòng cần `As`, `pi` (`HOP-DONG-BAN-CHOI` §3.3) | |
| `204`, `5`, `698` | `getCmdStart()` = 698 (GC:1033-1035); MBC không ghi đè. `MBR.sendStart` (MBR:62-67) không ai gọi | |
| `310` | `gameRutTien` = false (GC:61, không ghi đè) ⇒ số dưới tên = ví (§13) | `refreshMoney`, GC:936-947 |
| Lỗi `1` | hiện `mgs`; **thiếu `mgs` thì không hiện gì** | MGVM:165-176 |

## 3. Lá và thứ tự 13 lá

- Mã `0…51`: chất `t % 4 + 1`, mặt `⌊t / 4⌋ + 1`, A thành 14; với `GAME.BINH` lá 2 giữ `N = 2` (GCS:126-141). Trùng Sunwin; bộ chấm chi
  MCC đo 0 chi lệch với bộ chấm của client Sunwin (SO-LUAT §13.1). Bản 2004 chấm khác MCC đúng 4 chi: A-2-3-4-5 đồng chất (§13.5).
- **Thứ tự dây trùng Sunwin** (`../../HOP-DONG-MAU-BINH.md` §5.1): `cs[0..4]` chi 5 lá mạnh nhất, `cs[5..9]` chi giữa, `cs[10..12]` chi 3
  lá. Client giữ ngược, lá `cs[i]` là lá `12 − i` của nó:
  - nhận: chia MBC:515, vào lại :410, kết quả :1071;
  - gửi: `603` MBC:654-657, `606` :696-699, `605` :723-726;
  - chia chi lúc xếp: lá 0–2 của client là chi 3 lá, 3–7 chi giữa, 8–12 chi mạnh (MBC:782-797).
- Lúc so chi: `showChi3` = `showChi(0, 5)` đọc `gr[0]` và in "CHI 1"; `showChi2` đọc `gr[1]` "CHI 2"; `showChi1` = `showChi(10, 3)` đọc
  `gr[2]` "CHI 3" (MBC:1299-1314, :1360, :1368-1376). ⇒ `gr[0]` ứng `cs[0..4]`, như Sunwin.

## 4. `202` — phần riêng của Mậu Binh

MBC:319-392 (gọi `super` trước):

| Ô | Client làm | Nguồn | Sunwin gửi |
|---|---|---|---|
| `b`, `aid`, `Mu`, `hpwd` | `setGameConfig(b, gS, rmT/1000, aid, Mu, hpwd)`; `b ≤ 110` mới hiện nút Tự sắp | MBC:321-330, :346; :1693-1696 | có |
| `gS` | **4 hoặc 5 ⇒ VIEWING**, khác ⇒ WAITING | MBC:342-345 | 1 / 4 / 5 (`MauBinhWire`) — trùng |
| `rmT` | ms. WAITING ⇒ `startBetting(rmT/1000)`; VIEWING không `fi` ⇒ `countDown(rmT/1000)` (bàn ẩn danh thì không, §11); VIEWING có `fi` ⇒ nhảy cóc màn kết quả | MBC:372-389; :1149-1215 | có |
| `re` | **truthy** (không so nghiêm như GBC) ⇒ dựng lại ván của mình (§9) | MBC:349-367 | `true` (`MauBinhFrames.ResumeSnapshot`, MauBinhFrames.cs:297) |
| dòng của mình khi `re` | `uid` **chuỗi** (`localeCompare`); `cs` **bắt buộc** (`t.length`, MBC:408); `rr` tuỳ chọn; `aCs`, `aiCs` chỉ ở chế độ xếp bài mới | MBC:350-360 | `cs`, `rr` — trùng; không `aCs` / `aiCs` (§10) |
| `fi` | có ⇒ `fi.ps.length` không kiểm; `> 0` ⇒ `finishThisGame(fi, true)` | MBC:372-376 | thân `602` (MauBinhFrames.cs:215) — trùng |
| `nArr`, `fPNArr` | có thì ghi đè cài đặt "xếp bài mới" của người chơi | MBC:335-341 | **không gửi** (§10) |

Ba dạng `202` của Sunwin dùng nguyên: `TableSnapshot` (chờ / đang xếp / pha kết quả), `WatchSnapshot` (ngồi xem lúc xếp), `ResumeSnapshot`
(vào lại lúc xếp) — MauBinhFrames.cs:215, :255, :297. 🔴 Phép đổi `gS` 3 ⇒ 4 của khung chung (`HOP-DONG-BAN-CHOI` §7) **không được chạm** 1 / 4 / 5
của Mậu Binh; `re:true` đã đúng.

## 5. `607`, `600`

- **`607 {T}`** (MBC:300-306): `T` ms ⇒ dọn bàn (`hideALLForStart`), `startBetting(T/1000)`. Trùng Sunwin (`MauBinhFrames.Countdown`,
  MauBinhFrames.cs:83).
- **`600 {cs, lpi}`** (MBC:281-299):
  - `lpi` bắt buộc là mảng (`o.length` không kiểm); so `uid` bằng `localeCompare` ⇒ chuỗi;
  - `cs` bắt buộc là mảng: rỗng với người không được chia (MBC:511, :530);
  - mình trong `lpi` ⇒ chia ngay; không ⇒ chia sau 0,3–3,3 s ngẫu nhiên (hình);
  - đồng hồ xếp bài **cứng 60 s** (MBC:568); client không đọc thời gian nào trong `600`;
  - khác Sunwin: nhận `600` lúc đang chơi KHÔNG tự nối lại (Sunwin BM:134); đang ở màn kết quả thì dọn trước (MBC:506-509).

  Trùng `MauBinhFrames.Deal` (MauBinhFrames.cs:32): mỗi ghế chỉ nhận bài của chính mình.

## 6. Lệnh client gửi khi xếp

Đều là `[5,"Simms",rid,{…}]` (MBR):

| Lệnh | Thân | Khi nào | Nguồn |
|---|---|---|---|
| `606` | `{cs}` | **nhịp**: lần đầu khi đồng hồ còn 50 s, rồi mỗi 5 s (chỉ khi lớp xếp đang mở, không chạy hoạt cảnh); khi trang mất focus; sau một lần đổi lá lúc còn < 3 s | MBR:49-55; MBC:672, :992, :1024-1027, :1701-1706; MBX:226-227 |
| `603` | `{cs}`; ở chế độ xếp bài mới `{cs, nIM, nRM, nSM}` | nút Xếp xong; **tự gửi khi đồng hồ còn < 1,9 s** (2,85 s khi trang mất focus). Trước khi gửi client tự sắp lá TRONG từng chi (`sapXepBai`) | MBR:35-48; MBC:616-670, :165-166, :1018-1022, :1697-1703 |
| `604` | `{}` | nút Xếp lại | MBR:56-61; MBC:708-711 |
| `605` | `{cs}` | nút Báo Binh — chỉ hiện khi client thấy tay là Mậu Binh (`getMarkMauBinh`, MBC:806, :820-827) | MBR:28-34; MBC:712-729 |
| `608` | `{aCs, aiCs}` | chỉ ở chế độ xếp bài mới, thay cho `606` (§10) | MBR:68-75; MBC:673-694 |

Server: `606` nhận im lặng, giữ bản xếp cuối (như Sunwin); `603` thừa ô `nIM`, `nRM`, `nSM` bỏ qua (M4); `608` không có trong bảng lệnh ⇒
bỏ khung, đếm `unlisted` (M4).

## 7. `603` và lời từ chối Báo Binh

### 7.1 `603` xuống

MBC:307-313: `iar` true ⇒ `soBaiResponse(uid, r)` (MBC:830-858); false ⇒ `xepLaiResponse(uid)` (MBC:918-937). `r` đọc bằng `parseInt`, vắng ⇒
−1.
- **Ghế khác**: true ⇒ đánh dấu "đã xếp"; false ⇒ về "đang xếp".
- **Mình, `iar:true`**: đóng lớp xếp; `r > 0` ⇒ hiện hiệu ứng Mậu Binh theo mã (MBC:834-836, :859-870) và **ẩn nút Xếp lại** (MBC:872-875:
  chỉ `r <= 0` mới hiện). `r:1` không có hiệu ứng nào nhưng vẫn khoá Xếp lại ⇒ như Sunwin, **không bao giờ gửi `r:1`** khi Xếp xong.
- **Mình, `iar:false`**: mở lại lớp xếp; sau 0,2 s (MBC:928-930) bật lại nút Xếp xong và Báo Binh (`xepLaiMovingDone`, MBC:893-897).
- Trùng `MauBinhFrames.Arranged` (MauBinhFrames.cs:62): `r` chỉ gửi riêng người báo.

### 7.2 Báo Binh bị từ chối — L-M1 (lead chốt 14/12)

- Client: bấm Báo Binh ⇒ khoá nút Báo Binh VÀ nút Xếp xong, gửi `605` (MBC:712-729). Không có nhánh nào cho lời từ chối: `{cmd:1, c:600}`
  của Sunwin (MauBinhFrames.cs:79-80) đi vào `onErrorMessage` (BS:254-255), thiếu `mgs` ⇒ không hiện gì (MGVM:165-176).
- Hậu quả nếu giữ khung Sunwin: hai nút khoá tới cuối; client tự nộp `603` lúc còn 1,9 s (lớp xếp vẫn mở, MBC:1018-1022). Người chơi mất
  quyền xếp lại mà không được báo.
- **Lead chốt [ĐỊNH NGHĨA]**: khi server từ chối `605` và ghế CÒN đang xếp, gửi riêng người báo hai khung:
  1. `{cmd:1, c:600, mgs:"Báo Binh không thành công!"}`. Nguồn chữ: client đời B không có câu nào cho trường hợp này (grep cả hai cổng:
     không có), nên đây là **chữ của ta**, chép đúng câu client Sunwin tự hiện khi nhận `c:600` (`AloneBinhMessageManager.ts:146` của
     repo client Sunwin);
  2. `{cmd:603, uid, iar:false}` — đi đường `xepLaiResponse` của chính mình ⇒ mở lại hai nút.

  Ghế đã xếp xong hoặc ván đã khoá thì không gửi khung 2 (nếu không, client mở lại lớp xếp trong khi server coi là xong). Bàn không nhận gì.
  Chỗ đổi: `DeclareRefusedFrame` (`backend/src/Platform.GameHost/Games/MauBinh/MauBinhFrameTypes.cs:45-51`) đã là khung của riêng một ghế ⇒
  bản đời B của khung này thêm `mgs` và khung thứ hai. Dây Sunwin giữ nguyên `{cmd:1, c:600}`.
- Client vẫn tự thấy tay là Mậu Binh nên nút Báo Binh hiện lại; bấm lại thì lại bị từ chối. Vô hại: bộ nhận Mậu Binh của client đo 0 tay lệch
  với server (SO-LUAT §13.1) ⇒ đường này chỉ gặp khi khung bị sửa tay hoặc đua với lúc khoá ván.

## 8. `602` — kết quả

MBC:1031-1221. Chỉ chạy khi người nhận có dòng trong `ps` (MBC:1053-1058); không thì sang `finishThisGameForAnDanh` (MBC:1219,
:1723-1731): chờ 3–5 s (thêm 8 s nếu `hsc`) rồi dọn bàn, không hoạt cảnh nào.

### 8.1 Ô

| Ô | Client làm | Nguồn | Sunwin |
|---|---|---|---|
| `hb`, `hsc`, `hsh`, `hsl` | bật từng chặng: so ba chi · "So Sập Hầm" · "So Sập Làng" · "So Binh" | MBC:1053, :1149-1215, :1473-1483 | trùng |
| `ps[]` | mọi ghế được chia | MBC:1053 | trùng |
| `ps[].uid` | chuỗi (`localeCompare`) | MBC:1054 | trùng |
| `ps[].cs` | **bắt buộc** (`S.length`), 13 lá thứ tự dây | MBC:1067-1083 | trùng |
| `ps[].gr` | **bắt buộc**, kể cả dòng có `rr` (`O.length`); `gr[c][k]` `{sc, uid}`, thiếu ⇒ 0 / `""`. Client **chỉ cộng** `sc` của một chi ⇒ thứ tự ô không quan trọng | MBC:1116-1138, :1313-1314 | trùng |
| `psh`, `psl`, `rp`, `tp` | số chi từng chặng; "Kết Quả" hiện `tp` | MBC:1090-1097, :1503-1513 | trùng |
| `rr` | có ⇒ 1 "Binh Lủng" (bài xám), khác ⇒ hiệu ứng Mậu Binh (§8.2); dòng này chỉ vào màn so chi khi **dòng** có `hsc` VÀ bàn có `hsc` | MBC:1098-1115 | trùng; Sunwin không gửi `hsc` theo dòng ⇒ dòng `rr` không so chi, như Sunwin |
| `mX` | hiệu ứng ±N, thắng / thua | MBC:1085-1086, :1560 | trùng |
| `m` | tiền dưới tên sau ván | MBC:1088-1089, :1558 | trùng |

Bộ khung `MauBinhFrames.Finished` (MauBinhFrames.cs:100) đã đòi đủ mọi ô trên và kiểm `tp` = tổng các phần, tổng `tp` = 0, ô gương nhau.
**Không gửi** ô `hsc` theo dòng [ĐỊNH NGHĨA], và không gửi `dn`, `nbSCs` (client không đọc).

### 8.2 Mã `rr` (và `r` của `603`)

`showSpecialChi` (MBC:1233-1259) và `showEffectMauBinh` (MBC:863) chọn hiệu ứng theo mã:

| `rr` | Ô prefab | Prefab gắn vào [ĐO: uuid trong PF] | Bộ |
|---|---|---|---|
| 1 | `prefabBinhLung` | — | Binh lủng |
| 2 | `prefab3Sanh` | — | 3 Sảnh |
| 3 | `prefab3Thung` | — | 3 Thùng |
| **4** | `prefab6Doi` | `_MauBinh6Doi_f62c2165` | **6 Đôi** |
| **5** | `prefab5doi1Xam` | `_MauBinh5doi1xam_e6d4d8ad` | **5 Đôi 1 Xám** |
| 8, 9 | `prefabDongHoa` | — | Đồng Hoa |
| 10 | `prefabSanhRong` | — | Sảnh Rồng |
| 11 | `prefabSanhRongDongHoa` | — | Sảnh Rồng Đồng Hoa |

Trùng `MauBinhWire.NaturalCodes` {2, 3, 4, 5, 8, 9, 10, 11} và mã lủng 1 (`backend/src/Platform.Protocol/MauBinh/MauBinhWire.cs:65-72`).
Bản ghi Go88 cũ (bắt gói hệ cũ, `MauBinhO.getRankMb`) đảo 4 / 5. Đó là client cũ: client đời B này gắn đúng như Sunwin. Hitclub gắn cùng
uuid [ĐO].

### 8.3 Độ dài màn kết quả

MBC:1144-1215: `x = 0,8 × (k − 1) + 2` với `k` = số dòng vào màn so chi (dòng không `rr`; server không gửi `hsc` theo dòng). Tổng =
`hsc ? 3 × (x + 3) : 0` + `hsh ? 3 : 0` + `hsl ? 3 : 0` + `hb ? 3 : 0` + 3 ("Kết Quả") + 1 (bảng), rồi client tự dọn bàn. **Trùng công thức
Sunwin** (`../../HOP-DONG-MAU-BINH.md` §5.5) ⇒ pha kết quả của server dùng nguyên.

Sau bảng: số dư của mình `< 10 × b` ⇒ client về WAITING và **dừng chuỗi hoạt cảnh**, không dọn bàn (MBC:1570-1572). Server không phụ thuộc
điều này: ghế không đủ mức giữ bị đưa ra ở lần giữ tiền ván sau (§13).

## 9. Vào lại, ngồi xem

- **Vào lại lúc xếp**: `202` `gS:4`, `re:true`, dòng mình có `cs` (+ `rr` nếu đã báo), mọi dòng có `pS` ⇒ `reconnectLastGame` (MBC:399-468): đặt
  13 lá, mở lại các nút; ghế `pS` 2 ⇒ "đang xếp", 3 ⇒ "đã xếp" (MBC:451-467), của mình có `rr > 0` thì ẩn Xếp lại. Không `aCs` / `aiCs` ⇒ ở
  chế độ xếp bài mới thì client vẫn bày bài kiểu thường (MBC:359-361) [SUY]. Trùng `ResumeSnapshot`.
- **Vào lại hoặc vào xem ở pha kết quả**: `gS:5` + `fi` + `rmT` còn lại ⇒ phát lại từ đó (MBC:372-376; :1149-1215). Người nhận không có dòng
  trong `fi.ps` ⇒ chỉ chờ (§8).
- **Ngồi xem lúc xếp**: `202` `gS:4` không `re` ⇒ "Bàn đang chơi, xin vui lòng chờ!" (MBC:1644-1648) và đồng hồ chạy theo `rmT` (trừ bàn ẩn
  danh, §11). Trùng `WatchSnapshot`.
- Rời phòng: khung chung (`HOP-DONG-BAN-CHOI` §2.7); `lr` của cmd 100 khi vào lại: `HOP-DONG-BAN-CHOI` §4.

## 10. Chế độ "xếp bài mới" (`608`, `10`, `11`)

Client đời B có một kiểu xếp khác: kéo lá vào 13 ô trống.
- **Bật khi** người chơi chọn trong popup giới thiệu (PIX:13-23) hoặc trong cài đặt (PST:241, :262) **và** cờ profile `isNewXepBaiMauBinh`
  đúng (GPM:282-284). Cờ mặc định `true` (GCM:397); profile ghi đè (GCM:1284). Popup giới thiệu chỉ tự mở khi cờ đó đúng (MBV:30) và server gửi
  `{cmd:11, fINArr:1}` (MBV:58-59).
- **Khác ở dây**: lúc xếp gửi `608 {aCs, aiCs}` thay `606` (MBC:673-694); `603` kèm `nIM`, `nRM`, `nSM` (MBR:35-48). `603` vẫn mang đủ 13 lá:
  trước khi gửi, client tự lấp ô trống (MBC:638-648).
- **Lưu / hỏi cài đặt**: plugin `[6,"Simms","channelPlugin",{cmd:10, nArr, fINArr, fPNArr, gid}]` (CGR:175-184; gọi ở PIX:16, :22, PST:264,
  MBQ:31, MBC:1835) và `{cmd:11, gid}` mỗi lần hiện danh sách bàn Mậu Binh (CGR:168-174; RC:132). Trả lời `11` đi về `fetchSettingLobbyRoom`
  (BS:301-302 → MBV:51-61).
- **Server** (M4, lead duyệt): `608` bỏ (lệnh lạ của bàn, đếm `unlisted`); `10`, `11` là lệnh plugin không có trong bảng ⇒ ghi log rồi bỏ,
  không trả lời, không đóng socket (`backend/src/Platform.GameHost/Realtime/SocketSession.cs:758-764`); `202` không gửi `nArr`, `fPNArr`,
  `aCs`, `aiCs`. Hệ quả:
  - chế độ mới vẫn chơi được; cài đặt chỉ sống trong phiên (không lưu server);
  - server không biết bản xếp dở ⇒ vào lại giữa chừng thì về kiểu thường; hết giờ mà chưa `603` thì server tự xếp theo luật 2004 (M4).
    Client tự nộp ở 1,9 s nên đường này hiếm.
- **Profile** không gửi `isNewXepBaiMauBinh` (giữ mặc định của client) — lead đồng ý (L-M3), kèm một bài chứng minh bỏ qua `608` /
  `10` / `11` không làm hỏng ván (§18).

## 11. Ẩn danh — L-M2 (lead chốt 14/12: giữ mặc định client)

- Cờ `isAnDanh` mặc định `true` (GCM:242); profile gửi khoá `isAnDanh` với BẤT KỲ giá trị không rỗng nào thì tắt (GCM:921). Profile của cổng
  hiện **không gửi** khoá này (`HOP-DONG-DANG-NHAP.md` §1.5: khoá chỉ có trong danh mục khoá client đọc, không trong danh sách khoá
  cổng gửi) ⇒ ẩn danh BẬT.
- Mậu Binh bật ẩn danh khi cờ bật (MBC:198-203); `202` có `hpwd:true` thì tắt (GC:350-353). Khi mình được chia, client tự gỡ (`showuserAnDanh`,
  GC:1086-1096, gọi ở MBC:569 và lúc vào lại :400).
- Lúc ẩn danh, người xem thấy ghế khác bị che; bàn 3 người thì 70% lần có thêm một ghế giả thứ tư (MBC:379-381; GC:1161-1182); đồng hồ không
  chạy (MBC:378-384). Người chơi thì mọi thứ hiện sau khi chia.
- Sunwin cũng có bàn "Giấu Mặt" (`../../HOP-DONG-MAU-BINH.md` §2.3). Đây là quyết định CHUNG cho mọi game bài đời B (Tiến Lên, Sâm, Phỏm,
  Catte, Mậu Binh đều đọc cờ này), không riêng Mậu Binh. Lead giữ mặc định của client và báo làn Bàn game bài.

## 12. Lá úp

Như Sunwin (`MauBinhFrameTypes.cs`: khung ghế / khung bàn):
- `600` chỉ mang bài của người nhận;
- `603` có `r` chỉ tới người báo;
- `202` `re` chỉ dòng của người nhận có `cs`; `WatchSnapshot` không có lá nào;
- chỉ `602` (ván đã quyết toán) mang bài mọi ghế.

Đời B không thêm đường lộ nào: `608` và `11` không được trả lời; `aCs` / `aiCs` không bao giờ gửi.

## 13. Tiền

- Mậu Binh giữ tiền mỗi ván (như Sunwin; `card_game` 2004, V580). Số dưới tên = **số dư ví** (`gameRutTien` false, GC:61, :945-947); `m` của
  `602` là số dư sau quyết toán, của `202` / `200` là số dư hiện tại.
- Mức giữ 432 × cược ở bàn 4 (M4). Ghế không đủ bị đưa ra ở lần giữ tiền ván sau với câu "không đủ tiền" của bàn
  (`backend/src/Platform.GameHost/Tables/TableActor.Round.cs:597-602`); khung đưa ra theo `HOP-DONG-BAN-CHOI`.
- Phế 2% trên tiền thắng (M4). Mọi số trên dây ≤ 2^53 − 1.

## 14. Thời gian

| Pha | Client | Server (2004 = Sunwin) |
|---|---|---|
| Đếm ngược trước khi chia | `607.T` | 7.000 ms |
| Xếp bài | cứng 60 s (MBC:568); tự nộp ở 1,9 s / 2,85 s (MBC:165-166, :1697-1703) | 60 s + 3 s ân hạn (`../../HOP-DONG-MAU-BINH.md` §10 U3) |
| Nhịp `606` | 50 s rồi mỗi 5 s | nhận im lặng |
| Kết quả | công thức §8.3 | trùng |
| Người xem | 3–5 s (+8 s nếu `hsc`) | không ảnh hưởng: `204` / `607` theo pha của server |

## 15. Hành vi sẵn của client — ghi lại, không sửa

- Nút Tự sắp chỉ hiện ở bàn `b ≤ 110`; bấm ở bàn lớn hơn ⇒ "Tính năng chỉ hỗ trợ cho mức cược 100!" (MBC:1695, :730-733).
- Ba ván liền không thao tác ⇒ tự rời bàn (MBC:1593-1596). Game bảo trì ⇒ tự rời sau ván (MBC:1581-1584).
- `603` tới trong lúc hoạt cảnh chia bị bỏ qua ở hình (`_dangPhatBai`, MBC:831); trạng thái bàn vẫn đúng ở `602`.
- Chặng "So Binh" gọi `showSpecialChi(g)` với biến `g` còn lại từ vòng trước (MBC:1201-1204): hiệu ứng đặt nhầm chỗ, chỉ là hình.
- Người xem không thấy màn kết quả (§8).
- Ca hiếm của SO-LUAT §13.5, tới khi bản build có vá `checkTPS`: chi 1 = A-2-3-4-5 đồng chất, chi giữa = thùng phá sảnh 6-high … K-high ⇒
  client không báo "Binh lủng" (MBC:811-814), server tính lủng ở bản 2004. Dây không đổi gì: `602` mang `rr:1` như mọi tay lủng.

## 16. So với Sunwin (gid 4)

| Mục | Sunwin (`../../HOP-DONG-MAU-BINH.md`) | Đời B | Việc |
|---|---|---|---|
| Luật | bản 4 `FlatScoops` | bản 2004 `ScaledScoops` (M4) | đã có |
| gid trên dây | 4 | 4 | bảng gid đời B 4 ↔ 2004 |
| Mã hoá | MessagePack + JSON | JSON | phương ngữ |
| Màn bàn | `BaseBettingGame` | `GameController` | — |
| `202` | 1 / 4 / 5, `re`, `fi`, `cs`, `rr` | đọc y hệt; thêm `nArr`, `fPNArr`, `aCs`, `aiCs` | không gửi phần thêm |
| `600` lúc đang chơi | tự nối lại | không | — |
| `606` | sau mỗi lần đổi lá | nhịp 5 s | — |
| `608`, plugin `10` / `11` | không có | có | bỏ qua |
| `603` `r` | 1 hiện "Binh Lủng" | 1 không hiện gì; cả hai khoá Xếp lại | không gửi `r:1` (trùng) |
| Báo Binh bị từ chối | `{cmd:1, c:600}` có nhánh riêng | không có nhánh | L-M1 |
| `rr` 4 / 5 | 6 Đôi / 5 Đôi 1 Xám | trùng | — |
| `602` dòng `hsc` | không | đọc cho dòng `rr` | không gửi |
| Độ dài màn kết quả | công thức §5.5 | trùng | — |
| Người xem ở `602` | thấy kết quả (vá #22) | chỉ chờ | — |
| Ẩn danh | "Giấu Mặt" | cờ profile `isAnDanh` | L-M2 |
| Tạo bàn | không mật khẩu | bắt buộc mật khẩu | L-M4 |

## 17. Hitclub khác gì

- Sáu tệp mã của bundle (`subgames/maubinh/scripts/T598/*.ts`), cộng `MauBinhMessage`, `PopupIntroduceXepBaiMauBinh`, MCC, MBAI — giống hệt
  sau khi thay `T[0-9]{3}` bằng `T###`, trừ MBC :1319-1321 (Go88 ba dòng, Hitclub hai dòng; cùng phép gán `g = this.prefabMauThau`) [ĐO, diff]. Từ MBC
  :1322, dòng Hitclub = dòng Go88 − 1.
- PF khác byte: Hitclub thêm một nút `layerChat` và gắn nó vào ô `chatLayer` của controller; mọi ô khác, kể cả tám ô hiệu ứng `rr`, cùng uuid
  [ĐO, so JSON]. Không đổi dây.
- Hai ảnh luật trùng từng byte (sha256 `709b1c6b27a8…`, `7f4d03c4104c…`) [ĐO].
- Tệp chung, dòng Hitclub: GCM `isAnDanh` :223, :925; `isNewXepBaiMauBinh` :400, :1297-1298; GPM :283; RC :59, :122, :147; CGR :168, :175; BS
  :267, :312; MCH :251-252; PST :257, :278; MGVM :165; GC :336, :348, :438, :941, :1029, :1082, :1157 (:61 cùng dòng); TBV :60, :122;
  TLRN :75, :390; CPM :726-727, :791-792.

⇒ Một bảng dây đời B cho cả hai cổng.

## 18. Việc phải làm

**Host / DB**: không có. Bản 2004, các host, V580 (công tắc đóng) đã xong ở M4. Mở 2004 là việc của chủ; khi xin mở, lead báo chủ phế 2% và
mức giữ 432 × (SO-LUAT §13.4).

**Dây** (đời B, chọn một lần trong `SocketDialects` như mọi game của làn — điểm chọn chung theo plan `THIET-KE-BAN-CHOI` §3.1 của làn Bàn game
bài):
- D1. Bảng gid đời B: dòng **4 ↔ 2004**, vào (gid của `300`, `307`, `308`, `311`) và ra (`rs[].gid`, `ri.gid`, `lr.gid`), theo
  `HOP-DONG-BAN-CHOI` §6.
- D2. Báo Binh bị từ chối (L-M1): bản đời B của `DeclareRefusedFrame` gửi hai khung của §7.2.
- D3. Mọi khung khác của bàn: `MauBinhFrames` nguyên, qua phần chung của phương ngữ (`As`, `pi`, `lr`). Phép đổi `gS` của khung chung không
  chạm 1 / 4 / 5 của Mậu Binh.
- D4. Không bao giờ gửi: `nArr`, `fPNArr`, `aCs`, `aiCs` trong `202`; `hsc` theo dòng, `dn`, `nbSCs` trong `602`; trả lời plugin `11`.
- D5. `608`, `10`, `11` bỏ qua như đã có (M4; `SocketSession.cs:758-764`).

**Client**: không có vá mới của riêng Mậu Binh (vá `checkTPS` của SO-LUAT §13.5 đã ở làn Client). Tạo bàn bắt buộc mật khẩu: vá V2 phủ
cả gid 4 (L-M4; lead chuyển làn Client và làn Bàn game bài).

**Profile**: không đổi (L-M2, L-M3).

**Câu đã hỏi lead cổng** (lead trả lời 2026-12-14):
- L-M1. Báo Binh bị từ chối trên đời B: gửi riêng người báo `{cmd:1, c:600, mgs:"Báo Binh không thành công!"}` rồi `{cmd:603, uid, iar:false}`
  (chỉ khi ghế còn đang xếp) — hay giữ khung Sunwin, để người chơi khoá nút tới lúc client tự nộp? — **Gửi hai khung**; Sunwin giữ
  nguyên; chữ ghi nguồn (§7.2); có bài dây cho ca từ chối.
- L-M2. Cờ `isAnDanh` của profile (chung mọi game bài đời B): giữ mặc định của client (ẩn danh bật, như bản gốc và như "Giấu Mặt" của Sunwin)?
  — **Giữ mặc định client**; lead báo làn Bàn game bài (khung chung).
- L-M3. Cờ `isNewXepBaiMauBinh`: không gửi (chế độ xếp bài mới vẫn dùng được, `608` bỏ như M4)? Phương án khác: gửi `false` để ẩn hẳn chế
  độ đó — người chơi thấy khác (mất một mục cài đặt) nên phải chủ duyệt. — **Không gửi**; có bài chứng minh bỏ qua `608` / `10` / `11`
  không làm hỏng ván.
- L-M4. Tạo bàn Mậu Binh bắt buộc mật khẩu (TBV:122) ⇒ luôn bị từ chối như 1 / 2 / 11. Vá V2 của làn Bàn game bài có tính cả gid 4 (và Phỏm
  8, cùng nhánh TBV:60) không? — **Có**: V2 phủ mọi game bài đời B chưa có bàn mật khẩu, gồm 4 và 8 (TBV:60-66, :122; §2). Lead chuyển
  làn Client và làn Bàn game bài.

**Chốt kiểm khi nối** (ngoài mục 7 của phiếu chung):
- gid: `300` / `307` gid 4 trên dây đời B ⇒ bàn 2004; gid 4 trên dây Sunwin ⇒ bàn 4; `rs[].gid`, `ri.gid`, `lr.gid` ra 4; đột biến bỏ dòng
  4 ↔ 2004 ⇒ đỏ.
- Một ván đầu–cuối qua dây đời B, JSON: `307` → `[3]` → `202` → `204` / `5` / `698` / `607` → `600` → `606` / `603` / `604` / `605` → `602`; tiền từng
  ghế theo luật 2004; sổ cân.
- `600`: mỗi ghế chỉ thấy `cs` của mình; người không được chia nhận `cs: []`.
- Báo Binh bị từ chối (L-M1), bài dây: người báo nhận đủ hai khung, ghế khác không nhận gì; ghế đã xếp xong thì không có `603 iar:false`;
  đột biến bỏ `mgs` ⇒ đỏ; dây Sunwin vẫn đúng `{cmd:1, c:600}`.
- `602`: mọi dòng có `cs` 13 lá và `gr` ba mảng, kể cả dòng `rr`; không dòng nào có `hsc`; đột biến bỏ `gr` của dòng `rr` ⇒ đỏ.
- `202`: không bao giờ có `nArr`, `fPNArr`, `aCs`, `aiCs`; vào lại lúc xếp có `re:true` và `cs` ở dòng của mình, không ở dòng khác.
- `608`, `10`, `11` trên socket đời B (L-M3): không khung trả lời, socket còn mở (đếm khung nhận được trong một khoảng, đòi có một khung
  biết trước sau đó để chứng minh socket còn sống); và một ván có `608` giữa lúc xếp vẫn tới `602` với tiền đúng luật 2004.
- e2e client thật hai cổng (Hitclub qua giao diện; Go88 khi có bản build): vào bàn, xếp, Báo Binh được và bị từ chối, Xếp lại, vào lại giữa lúc
  xếp và ở pha kết quả.

**Trạng thái (16/12, chat #5 đợt 3, nhánh `game/maubinh2004` trên `d8280613`; gói gửi lead "Prompt Game")**:
- D1–D5 đã làm. Không migration (V580 có sẵn, công tắc 2004 vẫn đóng).
  - D1: dòng 4 ↔ 2004 ở `SocketDialects.cs:139`. Host Sunwin không tới được 2004 (bài
    `The_generation_b_wire_names_mau_binh_2004_by_the_clients_4_and_sunwins_wire_never_reaches_2004`).
  - D2: dây chọn một lần theo host: `MauBinhGame(gameId, wire)` (`CardTableModules.cs:138`), `MauBinhRound._wire`. Lời từ chối:
    `MauBinhFrames.DeclareRefused(TableWireKind)` (`MauBinhFrames.cs:87`), chữ `MauBinhWire.DeclareRefusedWords`; khung 2 là
    `StillArrangingFrame` (`MauBinhFrameTypes.cs:63`), chỉ gửi khi ghế còn đang xếp: đọc trạng thái ghế của ván
    (`MauBinhRound.RefusedDeclaration`, `MauBinhRound.cs:178`), không đọc lý do từ chối (lead duyệt 16/12). Dây Sunwin giữ nguyên byte.
  - D3–D5: không đổi mã. Phần chung của khung bàn đời B đã thêm `As`, `pi`, `a`, `re` và không chạm `gS` 1 / 4 / 5; `608`, `10`, `11`
    bỏ như M4.
- Chốt kiểm (mục "Chốt kiểm khi nối" ở trên):
  - Không PG: `MauBinhGenerationBFramesTests` (bảng gid; lời từ chối hai dây; `202` gS 1 / 4 / 4 / 5 có `As`, `a`, `pi`, không khoá
    của "xếp bài mới"; `202` vào lại; `602`), `MauBinh/MauBinhGenerationBTests` (ván: từ chối lúc đang xếp, lúc đã xong, sau Báo Binh
    được nhận; dây Sunwin; mọi khung khác giống nhau ở hai dây).
  - PG (`GenerationBTablesOnPostgresTests.MauBinh.cs`), host Hitclub thật, dây JSON: (1) ván ba ghế + một người xem: `311` / `307` /
    `300` dưới gid 4, `202` gS 1, `607` T 7000, `600` từng ghế, `606` / `608` / plugin `10` / `11` không ai nhận gì và socket còn trả
    `303`, Báo Binh được, Báo Binh bị từ chối lúc đang xếp (hai khung) và lúc đã xong (chỉ lời), Xếp lại, `602` trên sổ: mX
    1.960.000 / −880.000 / −1.120.000 ở mức 20.000, sổ cân; (2) vào lại lúc đang xếp: `lr` gid 4, `202` gS 4 `re` true, `cs` ở dòng
    của mình theo lần `606` cuối, không ở dòng khác, chơi tiếp tới `602`.
  - Đột biến: xem NHAT-KY 16/12.
  - e2e không trình duyệt: `e2e/genb-maubinh-wire.mjs` (pha `cardswire`, `E2E_CARD_GID=4`), client đang phát hành (Hitclub `a4589828e`,
    Go88 `41bdc9a86`): mỗi cổng 23 PASS, đối soát sạch — từ chối lúc đang xếp và lúc đã xong, Xếp lại, vào lại lúc đang xếp, `602` khớp
    sổ. Đột biến bỏ `mgs` ⇒ đỏ đúng bước từ chối.
- Chưa chép MB1 (re-freeze của bản client ứng viên, `c31d0c87` + `a4f1bebd` trên `archive/portal/rules-a-4`): lead chốt 16/12 bài test
  phải khớp client đang phát hành. Chờ phát hành MB1 thì chép hai commit đó.
- Còn mở:
  - e2e qua giao diện (Hitclub; Go88 khi có bản build): xếp, Báo Binh được và bị từ chối, Xếp lại, vào lại giữa lúc xếp và ở pha kết quả.
  - Mở 2004 trên cổng: việc của chủ (lead báo phế 2 % và mức giữ 432 × khi xin mở).
