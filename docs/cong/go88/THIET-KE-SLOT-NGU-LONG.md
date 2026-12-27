# Thiết kế: Ngũ Long — "5 Dragon" (627) trên ngăn xếp slot cc30

Ngày: 2026-12-27 · Trạng thái: ĐANG LÀM (gói 1 chat 42 đợt 4: luật thuần + phép đo tỉ lệ trả).
Dây: [`HOP-DONG-NGU-LONG.md`](HOP-DONG-NGU-LONG.md). Nhóm: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §6.1, §8.3.
Khuôn các chỗ phải chạm: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).

Mục lục: 1 Quyết định · 2 Luật thuần · 3 Phiên và bước · 4 Cược, hũ, tỉ lệ trả · 5 Lấy từ đâu ·
6 Bảy con rồng · 7 Bảng DB · 8 Can thiệp của admin · 9 Danh sách hũ công khai · 10 Trang quản trị ·
11 Lịch sử · 12 Kiểm thử · 13 Còn lại

## 1. Quyết định

Slot Ktek thứ hai của dòng, sau The Witcher 620 ([`THIET-KE-SLOT-WITCHER.md`](THIET-KE-SLOT-WITCHER.md)). Cùng ngăn xếp
cc30, **không thêm bảng, không thêm loại tài khoản, không thêm loại tham chiếu** (AK 67, RK 25 của họ dùng chung).
Bundle `ktek_slot_9987`, service `9987`, ô sảnh `kts_9987`, cảnh `g9987`, biến thể dây **A** (tên ô dài, thân lồng
`data[serviceId].data`).

Ba điều riêng của bản này so với The Witcher:

1. 🔴 **Quỹ hũ khoá theo bậc CƯỢC THÊM** ("Cược Xu"), không theo bậc cược ("Giá Xu") — mục 4.
2. **Bậc cược thêm nhân cả tiền cược lẫn tiền thắng** (`Info_page1.png`), nên luật trả về *số xu của bảng trả* và
   `NguLongGame.Pay` nhân với bậc thêm trước khi `CoinBet.Pay` định giá một xu.
3. **Lưới vòng miễn phí cao thấp khác nhau**: `[3, 4, 4, 4, 3]`. Luật giữ lưới là **hình chữ nhật 5 × 4** với ô không có
   thật mang `Cc30SlotGrid.NoCell` ở cuối cuộn 1 và cuộn 5 (quy ước lead chốt, chat 35). Trên dây client đọc lưới **dồn
   18 ô** — việc dồn/giãn là của lớp khung, không rò xuống tầng luật.

Không phải nới `Ways.cs`: ô mã 0 không bằng ký hiệu nào và không bằng wild nào, nên `WaysTable.Wins` đã bỏ qua nó sẵn.

## 2. Luật thuần (`backend/src/Games.Slots/NguLong/**`, không I/O)

Lưới 5 × 3 vòng tính tiền, **243 cách thắng**, trái sang phải từ cuộn 1, mỗi ký hiệu chỉ trả chuỗi **dài nhất**, trả một
lần cho mỗi cách (`Info_page1.png`).

| Ký hiệu | id | Ô client | 3 cuộn | 4 cuộn | 5 cuộn |
|---|---|---|---|---|---|
| Phượng Hoàng | 1 | `2` | 50 | 100 | 1.000 |
| Kỳ Lân | 2 | `3` | 35 | 100 | 800 |
| Cá chép | 3 | `4` | 30 | 100 | 800 |
| Rùa | 4 | `5` | 20 | 50 | 300 |
| Bao lì xì | 5 | `6` | 15 | 35 | 300 |
| A | 6 | `7` | 10 | 30 | 200 |
| K | 7 | `8` | 10 | 20 | 200 |
| Q | 8 | `9` | 10 | 15 | 100 |
| J | 9 | `10` | 10 | 15 | 100 |
| 10 | 10 | `J` | 5 | 15 | 100 |
| 9 | 11 | `Q` | 5 | 10 | 100 |
| Scatter (xu vàng) | 12 | `A` | ×2 tổng cược | ×5 | ×20 |
| Wild | 13 | `K` | — | — | — |

- **Wild** (`Info_page3.png`) thay mọi ký hiệu trừ Scatter, **chỉ lên cuộn 2, 3, 4**, ở cả vòng tính tiền lẫn vòng miễn
  phí. Mỗi vòng rút **một** bội số trong chín giá trị `×1, ×2, ×3, ×5, ×8, ×10, ×15, ×30, ×40`; bội số ấy chỉ nhân những
  cách **có wild góp mặt** (client đánh dấu `K`), cách không có wild trả ×1 (`NK`). Hai wild trong một chuỗi vẫn chỉ nhân
  một lần — bội số là của *vòng quay*, không của từng ô.
- **Scatter** (`Info_page4.png`) trả theo chuỗi liên tiếp **từ cuộn 1**: 3 ô ×2, 4 ô ×5, 5 ô ×20 **tổng cược**. Từ 3 ô
  trở lên mở vòng miễn phí. Mỗi cuộn nhiều nhất một Scatter.
- **Vòng miễn phí**: lưới `[3, 4, 4, 4, 3]` (768 cách), đọc y hệt vòng tính tiền; bội số của wild lấy trong bộ của con
  rồng người chơi chọn (mục 6). Scatter trong vòng miễn phí **vẫn trả** và 3 ô trở lên thì **nổ lại**.
- **Hũ** (`Info_page6.png`): ký hiệu Hũ Rồng phủ lên **một ô trả tiền** của cuộn (không bao giờ lên Scatter hay wild).
  Chuỗi liên tiếp từ cuộn 1: **5 ô ⇒ KIM TÀI (Grand)**, **đúng 4 ô ⇒ NGÂN LỘC (Major)**. Vòng miễn phí cũng nổ được
  (bản ghi: khung 18 của phiên 3 nổ Grand bằng `fSubSym [0, 3, 7, 11, 15]`).

Tiền một vòng, tính theo **xu của bảng trả**:
`Σ (số cách × trả của chuỗi × bội số nếu có wild) + ×tổng cược của Scatter`, rồi `NguLongGame.Pay` nhân **bậc cược thêm**
(1, 2, 4, 6, 10) và `CoinBet.Pay` nhân **giá một xu**. Công thức này khớp **từng đồng** với cả 14 dòng `payLines` trong
bản ghi của server Ktek cũ.

## 3. Phiên và bước

| Pha | Chờ lệnh | Sang pha nào |
|---|---|---|
| `Finished` | — | — |
| `FreeOption` | `fo` (đối số = lựa chọn 1–7) | `FreeGame` |
| `FreeGame` | `fg` | `FreeGame` còn vòng · `FreeOption` nếu đang nợ một lượt chọn · `Finished` |

- Vòng `ng` có ≥ 3 Scatter ⇒ `OptionOwed` (`extend.fsor`), chờ `fo`.
- `fo` cộng số vòng của con rồng vào **cả** `FreeLeft` và `FreeTotal`, xoá `fsor`, ghi `extend.fgoi` = con rồng **đã
  chốt** (chọn Tử Long thì ghi con nó rút ra).
- `fg` nào có ≥ 3 Scatter thì bật `fsor`, nhưng **lượt chọn mới chỉ đến khi hết loạt đang chạy** — đúng như bản ghi:
  `fsor` bật ở khung 9, giữ qua khung 10 và 11, khung 12 mới là `fo` mới (`fg: 6`, `fgoi: 7`), `freeGameTotal` 10 → 16.

## 4. Cược, hũ, tỉ lệ trả

Một vòng cược **50 xu** ở bậc thêm thấp nhất (`Config9987.js TOTAL_BET_CREDIT`).

| Bậc cược (Giá Xu) | Khoá | Giá một xu | Tổng cược ở bậc thêm 1 | Ký hiệu hũ / cuộn |
|---|---|---|---|---|
| 1 | `1` | 5 | 250 | 402 / 10.000 |
| 2 | `2` | 50 | 2.500 | 637 / 10.000 |
| 3 | `3` | 200 | 10.000 | 840 / 10.000 |
| 4 | `4` | 1.000 | 50.000 | 1.160 / 10.000 |
| 5 | `5` | 5.000 | 250.000 | 1.600 / 10.000 |

Bậc cược thêm (Cược Xu): 50, 100, 200, 300, 500 xu một vòng = `EXTRA_BET_STEPS` ×1, ×2, ×4, ×6, ×10.
Tổng cược chạy từ **250** tới **2.500.000**.

🔴 **Quỹ hũ khoá theo bậc CƯỢC THÊM, mỗi bậc một quỹ (5 bậc × 2 hũ = 10 quỹ).** Ba nguồn nói cùng một điều:

1. `T504/Jackpot9987.js:36-58` ghi đè `renderJackpot` để tra khoá bằng `findKeyByValue(extraSteps, currentExtraBetData)`
   — lớp cha `T322/Jackpot.js:98-112` tra bằng `steps`/`currentBetData` (bậc cược).
2. Bản ghi của server cũ: vòng `betId` **"41"** (bậc cược 4, bậc thêm 1, cược 50.000) đẩy `FDRAGON_JP_1_MAJOR` +250 và
   `FDRAGON_JP_1_GRAND` +500; vòng `betId` **"52"** (bậc cược 5, bậc thêm 2, cược 500.000) đẩy `FDRAGON_JP_2_*` +2.500
   và +5.000. Quỹ đi theo **bậc thêm**, không theo bậc cược.
3. `Info_page6.png`: đổi **Cược Xu** thì giá trị hũ nhân lên tương ứng; tăng **Giá Xu** thì chỉ **tỉ lệ ra ký hiệu Hũ**
   tăng. Đúng hai trục của thiết kế này.

Góp quỹ: **Grand 100 phần vạn (1 %), Major 50 phần vạn (0,5 %) của tổng cược thật** — đo từ bản ghi, khớp từng đồng ở
hai bậc cược khác nhau. Hạt giống: Grand **200.000 xu**, Major **2.000 xu** của *xu quỹ* (= số xu bậc thêm), tức
Grand 10 triệu → 100 triệu và Major 100 nghìn → 1 triệu. Hạt giống Grand ở bậc thêm cao nhất là **100.000.000**, đúng
con số `jackPotDefault` của ô sảnh.

**Tỉ lệ trả** (`NguLongRtpTests`, hai cách khớp nhau — một phép tính chính xác, một mô phỏng 8.000.000 vòng
`Xoshiro(9_987_627)`):

| Phần | Bậc 1 (cược 250) | Bậc 5 (cược 250.000) |
|---|---|---|
| Cách thắng vòng tính tiền | 0,632292 | 0,632292 |
| Scatter vòng tính tiền | 0,017648 | 0,017648 |
| Vòng miễn phí (1 trên 171,5 vòng; 15,22 vòng một lượt mở) | 0,280000 | 0,280000 |
| Hũ (gồm 1,5 % góp quỹ) | 0,020664 | 0,019806 |
| **Tổng** | **0,950602** | **0,949745** |

Năm bậc: **0,94975 … 0,95060** — trong **95 % ± 0,5 điểm** lead chốt, lệch nhau 0,086 điểm. Hũ nhỏ dần khi Giá Xu lên vì
hạt giống đo bằng xu quỹ (của bậc thêm) còn cược đo bằng giá xu; tỉ lệ ký hiệu Hũ dựng theo `j⁵ ∝ giá xu` nên phần Grand
gần như không đổi.

Mô phỏng 8 triệu vòng: vòng tính tiền 64,9518 % (chính xác 64,9939 %, lệch 0,22 σ), cả vòng miễn phí 92,7927 % (chính xác
92,9938 %, 0,66 σ), Grand nổ 915 lần (kỳ vọng 913), Major 4.805 (kỳ vọng 4.793).

**Bậc cược thêm không dời tỉ lệ trả**: nó nhân cược và thắng như nhau, còn hạt giống quỹ nó khoá cũng tính bằng xu của
chính nó ⇒ `seed / totalBet = SeedCoins / Coin`, triệt tiêu bậc thêm (`The_extra_bet_leaves_the_return_where_it_is`).

## 5. Lấy từ đâu

**Ảnh luật bắt buộc theo** (`Client/hitclub/assets/subgames/ktek_slot_9987/Sprites/…`): bảng trả (`Info_page2.png`) ·
243 cách, trả mỗi cách, Cược Xu nhân thắng (`Info_page1.png`) · wild chỉ cuộn 2–4, chín bội số, hai wild nhân một lần
(`Info_page3.png`) · Scatter ×2/×5/×20 tổng cược, 3 ô mở vòng miễn phí (`Info_page4.png`) · bảy con rồng với số vòng và
bộ bội số, Tử Long là rồng bí ẩn (`Info_page5.png`) · KIM TÀI 5 ô, NGÂN LỘC 4 ô, Cược Xu nhân giá trị hũ, Giá Xu tăng tỉ
lệ ra ký hiệu Hũ (`Info_page6.png`).

**Bản ghi server cũ bắt buộc theo** (`ktek_slot_9987/_frompack/TutorialData9987.json`, 4 phiên / 22 khung): thang cược ·
quỹ khoá theo bậc thêm · góp quỹ 1 % và 0,5 % · máy trạng thái `fsor`/`fgoi` · nổ lại cộng vòng của con rồng mới · hũ nổ
được trong vòng miễn phí · lưới dồn 18 ô và `freeGameTableFormat`.

**Ảnh luật và bản ghi KHÔNG nói, lane tự chọn cho đủ 95 %** (mọi con số ở mục 4 và 6):

| Chọn gì | Giá trị | Vì sao |
|---|---|---|
| Trọng số 11 ký hiệu | 100, 115, 132, 152, 175, 201, 231, 266, 306, 352, 405 (mỗi bậc xuống ~15 % dễ ra hơn) | hình thang trơn, không bậc nào nhảy |
| Scatter mỗi cuộn | 18/100 vòng tính tiền · 12/100 vòng miễn phí | mở vòng miễn phí 1 trên 171,5; nổ lại 1 trên 579 |
| Wild mỗi cuộn 2–4 | 11/100 vòng tính tiền · 10/100 vòng miễn phí | cân phần cách thắng |
| Trọng số 9 bội số vòng tính tiền | 4870, 2480, 1290, 670, 350, 170, 100, 50, 20 / 10.000 (bình quân 2,535) | đưa tổng về đúng 95 % ở bậc giữa |
| Trọng số bội số từng con rồng | mục 6 | để bảy lựa chọn bằng nhau |
| Tỉ lệ ký hiệu Hũ theo bậc | 402 … 1.600 / 10.000 | `j⁵ ∝ giá xu` ⇒ phần Grand đều ở mọi bậc |
| Hạt giống hũ | Grand 200.000 xu, Major 2.000 xu của xu quỹ | khớp `jackPotDefault` 100 triệu ở bậc thêm cao nhất, và vừa ngân sách 95 % |

Một chỗ **cố ý lệch bản ghi**: `DEFAULT_TRIAL_JACKPOT` trong `Config9987.js` để hạt giống Grand 100 triệu … 1 tỉ, gấp
10 lần bản này. Đó là số **client tự bày khi chơi thử** của nhà vận hành cũ; theo nó thì riêng hạt giống hũ đã ăn 4,2 %
ngân sách, phải kéo tỉ lệ ký hiệu Hũ xuống 10 lần (Grand 1 trên 95 triệu ở bậc 1 — coi như không bao giờ nổ). Bản này
lấy hạt giống khớp **ô sảnh** thay vì khớp cấu hình chơi thử.

## 6. Bảy con rồng

Người chơi chọn một con khi mở vòng miễn phí **và chọn lại ở mỗi lần nổ lại**, nên không con nào được lợi hơn con nào —
nếu có, mọi người sẽ chỉ chọn đúng con ấy. Trọng số bội số dựng để **giá trị một lượt vòng miễn phí bằng nhau cả bảy**:

| # | Tên | Số vòng | Bội số (trọng số / 1.000) | Bình quân | Phần trả |
|---|---|---|---|---|---|
| 1 | Ngân Long | 25 | ×2 (51) · ×3 (191) · ×5 (758) | 4,471 | 0,280015 |
| 2 | Hỏa Long | 20 | ×3 (51) · ×5 (633) · ×8 (316) | 5,853 | 0,279995 |
| 3 | Hắc Long | 15 | ×5 (50) · ×8 (801) · ×10 (149) | 8,158 | 0,279986 |
| 4 | Tử Long | (của con nó rút) | rút đều một trong sáu con kia | — | 0,279999 |
| 5 | Thanh Long | 13 | ×8 (345) · ×10 (604) · ×15 (51) | 9,576 | 0,279992 |
| 6 | Kim Long | 10 | ×10 (599) · ×15 (351) · ×30 (50) | 12,765 | 0,280039 |
| 7 | Lục Long | 6 | ×15 (570) · ×30 (379) · ×40 (51) | 21,960 | 0,279970 |

Lệch nhau **0,007 điểm**. Mỗi bội số giữ ít nhất 5 % trọng số, để không giá trị nào thành đồ trang trí.

Phương trình cân: một lượt vòng miễn phí của con `d` đáng `E` như nhau, mà trong `N_d` vòng thì kỳ vọng có `N_d · t`
lần nổ lại, mỗi lần lại tặng một lượt đáng `E` ⇒ `V_d = E · (1 − N_d · t)`, với `V_d` là giá trị `N_d` vòng không kể nổ
lại. Đây là **tuyến tính**, không phải hình học — chính vì nổ lại cho chọn con rồng **mới** và **cộng** vòng, như bản ghi
cho thấy. Con nào số vòng nhiều thì bình quân bội số phải thấp hơn tỉ lệ thuận, nên các con "ít vòng, bội số to" dồn
trọng số về giá trị **nhỏ** trong bộ của nó, và ngược lại.

## 7. Bảng DB

Dùng lại nguyên bảng của họ slot cc30: `game.cc30_slot_session`, `…_step`, `…_pool`, `…_force`, `…_lever`.
Migration của bản này (gói 2): 10 hàng `game.cc30_slot_pool` (5 bậc thêm × 2 hũ), hàng `game.session_game`, công tắc
`game.game_switch` 627 để **đóng**.

## 8. Can thiệp của admin (sandbox, [`../../TINH-NANG-CHO-PHEP.md`](../../TINH-NANG-CHO-PHEP.md))

`NguLongOrders`: nổ KIM TÀI · nổ NGÂN LỘC · mở vòng miễn phí · vòng trắng (không trả, không mở). Mọi lệnh hợp với mọi
bậc cược. Auto thua dùng chung cơ chế của họ (`Cc30SlotLevers.AutoLoseBp`) và cũng rút tới khi ra vòng trắng.
Lệnh nổ hũ mà cuộn bị ép không còn ô trả tiền nào thì **dừng vòng** chứ không ra chuỗi ngắn hơn (CLAUDE.md rule 16).

## 9. Danh sách hũ công khai

Hai chỗ khác nhau, đừng lẫn:

**1. Nhãn hũ trên ô sảnh — BA khoá.** `T589/LobbyViewController.ts:1117-1150` đọc
`jackpotConfig.jackpots["kts_9987"].jackpotKeys[indexKey]`, và mặc định của chính client đã ghi sẵn ba khoá
`["FDRAGON_JP_3_GRAND", "FDRAGON_JP_4_GRAND", "FDRAGON_JP_5_GRAND"]`, `indexKey` `"0"`
(`Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json:60`) ⇒ tệp ấy **không phải sửa**, và khung 10000 (`JsKt`)
mang **ba** hàng của ô này. `T588/JackpotContent.ts:66-71` tra `t[gameIdJackpot][jackpotMucCuoc]`, nên thiếu một khoá là
một tab hiện rỗng. Đúng như phiếu ghi "3, 4, 5".

**2. Bảng hũ của sảnh — HAI hàng.** Bản chụp sảnh (`{hitclub,go88}.capturedLobby.json`) để ô này hai hàng:
`mucCuocJackpots[0]` → `FDRAGON_JP_4_GRAND` (nhãn "1K"), `mucCuocJackpots[1]` → `FDRAGON_JP_5_GRAND` ("5K"). Nhãn
"1K"/"5K" là chữ của nhà vận hành cũ (giá xu 1.000 và 5.000), không phải tên bậc thêm — giữ nguyên bản chụp.

🔴 Bản nháp ngày 27/12 của mục này viết "chỉ có hai khoá, phiếu ghi 3, 4, 5 là nhầm": **sai**, vì lúc ấy mới đọc bảng hũ
mà chưa đọc `JackpotConfigManager.ts`. Phiếu đúng.

## 10. Trang quản trị

Một dòng trong `Platform.Admin/web/src/cc30Slots.ts`, không khai `reels`/`rows` (trang lấy hình lưới từ server:
[`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md) §6.1). `NguLongGame.ReadGrid` trả lưới 5 × 3 cho vòng tính tiền và 5 × 4 cho
vòng miễn phí, ô không có thật mang `Cc30SlotGrid.NoCell` ⇒ trang tự vẽ hai hình khác nhau.

## 11. Lịch sử

Theo khuôn của họ: `SimmsJsonRest.AllGamesHistory.cs` và `HistoryRounds.cs` thêm đúng một dòng của 627 (gói 2).

## 12. Kiểm thử

- `NguLongRtpTests` — mục 4: phép tính chính xác ở hai đầu thang, bảy con rồng bằng nhau, bậc cược thêm không dời tỉ lệ,
  và mô phỏng rút thật khớp phép tính trong 5 σ.
- Gói 2: khung và bản ghi thật (4 phiên của `TutorialData9987.json`), `Cc30SlotGridTests`, e2e hai cổng.

## 13. Còn lại

Gói 2 (xong 27/12, `caad0fec2`): lớp khung `NguLongFrames` + bài vàng bốn phiên, migration V1035 mười quỹ, cắm vào
lịch sử và sảnh, trang quản trị, `HOP-DONG-NGU-LONG.md` đủ mục.

Còn lại, chờ chat 47 gộp `Cc30SlotHosting.Version` theo gid: đăng ký 627 vào host (một dòng trong `Version`, một dòng
trong `WireDialect`, nới điều kiện tiêm `Cc30SlotPoolReader`), rồi `Cc30SlotGridTests`, `*Composition*` hai bộ và e2e
hai cổng.
