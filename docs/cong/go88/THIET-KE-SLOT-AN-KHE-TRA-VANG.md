# Thiết kế: Ăn Khế Trả Vàng (624) trên ngăn xếp slot cc30

Ngày: 2026-12-27 · Trạng thái: ĐÃ DỰNG (phiếu 40) — công tắc game đang **đóng**, lead mở sau khi deploy. Dây: [`HOP-DONG-AN-KHE-TRA-VANG.md`](HOP-DONG-AN-KHE-TRA-VANG.md).
Khuôn chung của một bản slot Ktek: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).

## 1. Quyết định

| Quyết định | Vì sao |
|---|---|
| Cắm vào tầng họ cc30 đã có (`Games.Slots/Cc30`, `Platform.GameHost/Games/Slots/Cc30`) | một bản slot Ktek nữa; không thêm bảng, không thêm loại tài khoản — AK 67 và RK 25 dùng chung (lead chốt, KTEK-CHUNG) |
| **Một quỹ mỗi (mức cược, bậc hũ)** ⇒ 20 quỹ | khoá hũ client đọc mang số của mức cược (hợp đồng dây §7) — khác The Witcher, vốn một quỹ |
| `PoolKeyOf` **đè** ở tầng bản bằng bảng tra năm số `1, 4, 20, 100, 400` | `ICc30SlotFrames.PoolKeyOf` là default interface method; không phải sửa tầng họ (chốt với phiên "Phiếu 35-ktek-khao-sat") |
| Bậc cược **liền mạch 1..5**, không nới thang của tầng họ | server quyết bậc qua `mBet`; game này không cần 11 bậc như bản 9831 |
| Tỉ lệ trả **95,32 %, hũ tính cả**, bằng nhau ở mọi mức cược | lead chốt 95 % ± 0,5 điểm; mầm hũ tính bằng **xu** nên tỉ lệ không đổi theo mức |
| Công tắc game vào **đóng** | KTEK-CHUNG: lead mở sau khi deploy |
| Không khách ảo, không chat trong bàn | slot không hiện người chơi khác (lead chốt, KTEK-CHUNG) |
| Không vẽ lại ảnh luật | `9998_Info_1..4.png` đã có sẵn trong bundle |
| Không thêm tuyến REST, không đổi cửa | bốn tuyến `/cc30/` đã mở từ 620 (hợp đồng dây §6) |

## 2. Luật thuần (`backend/src/Games.Slots/AnKheTraVang/**`, không I/O)

| Tệp | Giữ gì |
|---|---|
| `AnKheTraVangSymbols.cs` | 13 ký hiệu, tên client của từng cái, bảng trả 10 dòng của 9998_Info_3.png |
| `AnKheTraVangReels.cs` | trọng số ký hiệu, mật độ WILD, tỉ lệ SCATTER/BONUS, bộ rút lưới |
| `AnKheTraVangSpin.cs` | lượt tính tiền và lượt miễn phí: đọc lưới ra số cách thắng |
| `AnKheTraVangMiniGame.cs` | ba cửa chim, và bàn 12 đồng xu chia dần khi mở |
| `AnKheTraVangGame.cs` | `ICc30Slot`: cược, hũ, lệnh của admin, phiên và từng bước |

## 3. Phiên và bước

Một phiên = lượt tính tiền (`ng`) + những gì nó mở. `fo` → chọn cửa (không trả tiền) → `fg` lặp tới hết lượt;
hoặc `mg` lặp tới khi đủ 3 đồng một bậc hũ thì nổ hũ đó. Trạng thái giữa các bước là JSON của chính bản
(`AnKheTraVangSession`), tầng họ không đọc.

## 4. Cược, trọng số cuộn, tỉ lệ trả 95 %

**Cược.** Một lượt 25 xu; năm bậc xu 10 · 40 · 200 · 1.000 · 4.000 ⇒ tổng cược 250 · 1.000 · 5.000 · 25.000 · 100.000.
Bậc keyed 1..5 (xem hợp đồng dây §9).

**Những gì ảnh luật KHÔNG nói, server chọn** — chọn cho ra 95 % và ghi ở đây (lệnh lead: 95 % tính cả hũ, ở mọi mức
cược, lệch tới 0,5 điểm là được):

| Chỗ | Số đã chọn |
|---|---|
| Trọng số 10 ký hiệu trả tiền (từ cao xuống thấp) | 10 · 15 · 20 · 25 · 35 · 50 · 70 · 95 · 135 · 185 (tổng 640) |
| WILD ở ván tính tiền | trọng số 32 ⇒ **1 ô trong 21** của cuộn 2–5 (cuộn 1 không có WILD: `SYMBOL_NAME_LIST`) |
| WILD ở vòng miễn phí | trọng số 15 ⇒ **1 trong 43,7** — thưa hơn, vì một ô đếm thành cả hệ số |
| SCATTER mỗi cuộn 2–4, ván tính tiền | 185 phần nghìn ⇒ vòng miễn phí mở **1 trong 158 lượt** |
| BONUS mỗi cuộn 2–4 | 48 phần nghìn ⇒ mini pick mở **1 trong 9.042 lượt** |
| SCATTER mỗi cuộn 2–4, vòng miễn phí | 50 phần nghìn ⇒ 12 lượt chơi thành ~14,1 |
| Góp quỹ hũ | 2 · 8 · 30 · 160 phần vạn (tổng 200 bp = 2 %) |

Mỗi cuộn 2–4 giữ **nhiều nhất một** ký hiệu đặc biệt: rút ô đặc biệt trước (SCATTER / BONUS / không), rồi lấp các ô
còn lại. Nhờ vậy một lượt không bao giờ mở cả hai chế độ, và "3 SCATTER ở cột 2-3-4" đúng nghĩa là ba cuộn.

**Tỉ lệ trả 95,32 %, như nhau ở mọi mức cược** (mầm hũ tính theo xu của chính mức):

| Phần | Trả |
|---|---:|
| Dãy thắng của ván tính tiền | 54,15 % |
| Vòng miễn phí | 27,47 % |
| Mầm bốn hũ | 11,70 % |
| Góp quỹ hũ | 2,00 % |
| **Tổng** | **95,32 %** |

Đo hai cách trong `AnKheTraVangRtpTests`: **chính xác bằng giải tích** (số cách thắng của một ký hiệu là tích kỳ vọng
số ô theo cuộn, **trừ đi** cùng tích chỉ tính WILD — vì tầng họ không trả dãy không có chính ký hiệu đó — nhân xác
suất cuộn kế tiếp cắt dãy) **và** mô phỏng 1.000.000 lượt bằng chính bộ rút thật, ghim trong 5 độ lệch chuẩn. Các số
trên được **ghim bằng assert**: đổi một trọng số là bài đỏ trước khi ra khỏi dải.

## 5. Vòng miễn phí: ba cửa và hệ số nhân

Ba con chim của 9998_Info_2.png: trắng **37 lượt ×2~×4**, vàng **20 lượt ×4~×6**, đỏ **12 lượt ×6~×8**. Mỗi SCATTER
trong vòng miễn phí thêm **1 lượt**. Hệ số nhân **rút một lần lúc chọn cửa**, **đều** trong dải của cửa đó, và giữ
nguyên cả vòng.

Vì sao rút đều và vì sao mật độ WILD vòng miễn phí là 1/43,7: hai số đó là thứ làm **ba cửa đáng giá như nhau** —
1.079 · 1.069 · 1.106 xu một lần mở (chênh 3,5 %), nên tỉ lệ trả không phụ thuộc người chơi bấm cửa nào. WILD dày hơn
thì giá trị tăng **siêu tuyến tính** theo hệ số (dãy dùng hai cuộn WILD trở lên), cửa đỏ hơn hẳn; WILD thưa quá thì
hệ số gần như vô nghĩa, cửa trắng hơn hẳn. 1/43,7 là chỗ cắt nhau. Bài `The_three_birds_are_worth_the_same…` ghim việc
đó.

## 6. Mini pick và bốn hũ

**Bàn 12 đồng xu, mỗi bậc hũ đúng 3 đồng**, mở tới khi đủ 3 đồng một bậc (3–9 lần mở; 8 lần có thể ra 2 đồng mỗi bậc,
lần thứ 9 buộc phải đủ một bậc). Mỗi bậc **đồng khả năng** là bậc được ăn, do rút không hoàn lại.

Bàn **chia dần khi mở**, không xáo trước: client chỉ biết phần đã mở, theo thứ tự mở (`miniGameMatrix` lấp tuần tự từ
ô 0), và tự lấp phần chưa mở bằng số còn lại (`TableMiniGame9998b.js:75-112` ghi cứng `[3,3,3,3]`). Rút không hoàn lại
từ phần còn lại **đúng bằng** xáo 12 đồng rồi lật theo thứ tự, nên không mất tính công bằng.

**Hai mươi quỹ**, mầm theo xu của mức cược: Mini 200 · Minor 600 · Major 5.000 · Grand 100.000 xu; góp 2 · 8 · 30 ·
160 phần vạn. Khoá client đọc: `AKTV_JP_<tổng cược / 250>_<TIER>` (hợp đồng dây §7). Mầm Grand chiếm gần hết phần hũ
(100.000 / 4 = 25.000 trong 26.450 xu kỳ vọng một lần mini), nên tỉ lệ mở mini (1/9.042) là nút vặn chính của 11,70 %.

## 7. Bảng DB

`V1025_an_khe_tra_vang.sql` (EF `20261229000000_AnKheTraVang`): 20 dòng `game.cc30_slot_pool`, một dòng
`game.game_switch` **đóng**, một dòng `game.session_game`. Không thêm bảng, không thêm loại tài khoản.

## 8. Can thiệp của admin (sandbox, `../../TINH-NANG-CHO-PHEP.md`)

Bốn lệnh `Jackpot` (một cho mỗi bậc hũ: mở mini game và bàn chia ra đúng bậc đó), `FreeGame`, `MiniGame` (bàn không ai
xếp), `Nothing`. Auto thua: rút tới khi được một lượt không trả gì và không mở gì.

## 9. Danh sách hũ công khai

Hai đường, khác nhau ở **cái gì đọc**:

1. **Trong bàn** — khung vào bàn mang cả **20 quỹ**, mỗi quỹ dưới khoá `AKTV_JP_<1|4|20|100|400>_<TIER>`; `jud` trên kênh
   `groupChannelName` đẩy số mới (`Cc30SlotJackpotPump` của tầng họ, không sửa gì).
2. **Ngoài sảnh** — `LobbyJackpotRows.ReadKeyedAsync` thêm **ba hàng keyed** cho ô `kts_9998`: mức cược 2, 3 và 5
   (khoá `AKTV_JP_4_GRAND`, `AKTV_JP_20_GRAND`, `AKTV_JP_400_GRAND`) — đúng ba khoá hai bản chụp sảnh ghi, chỉ bậc GRAND.
   Nhãn trên chính ô thì đọc **một** khoá của `jackpotConfig.json` (hợp đồng dây §7.1).

🔴 `ReadKeyedAsync` đọc bảng quỹ **một lần** cho cả hai bản (trước đây một lần cho 620); đó là thay đổi tầng họ duy nhất
của gói này ngoài `Cc30SlotHosting` — commit `feat(cc30): …` riêng.

## 10. Trang quản trị

**Không có trang mới, không có endpoint mới** (KTEK-CHUNG). Trang "Slot cc30" đã có từ 620 tự hiển game này khi
`CC30_SLOTS` biết tên nó. Phiếu này thêm đúng **một mục** vào `web/src/cc30Slots.ts`, khoá `624`:

| Ô | Giá trị |
|---|---|
| `name` | `Ăn Khế Trả Vàng (Hitclub/Go88)` |
| `badge` | `/cc30/624/symbol-11.png` — chim phượng Wild (bốn người trong khung nhìn na ná nhau ở cỡ huy hiệu) |
| `rtp` · `rtpSource` | 95,32 · `AnKheTraVangRtpTests` |
| `orders` | 7 lệnh: `1:4` `1:3` `1:2` `1:1` (nổ hũ GRAND…MINI) · `2` mở vòng miễn phí · `3` mở mini pick không can thiệp · `4` không trúng gì |
| `art.dir` · `art.accent` | `/cc30/624` · `53, 166, 234` — nền trời của game (`Sprites/9998_BG_MainG.jpg`) |
| `art.symbols` | 13 tên tiếng Việt, kèm tên client trong ngoặc (`Người em (10)`…) vì `matrix` trên dây mang chính tên đó |

Không dùng `title`, `tall`, `swapped`, `mark`: lưới game này là **hình chữ nhật 5×3**, mọi ô đều có ký hiệu, không có ký hiệu
phụ nào (`ICc30Slot.ReadGrid` đã viết ở gói 1; `WaysTable.Lit` chỉ ra ô nào ăn tiền).

**Ảnh**: 13 tệp `symbol-1.png`…`symbol-13.png` trong `web/public/cc30/624/`, chép **từng byte** từ
`_autoatlas/trang_1e41b0518/` của bundle; `SOURCES.md` cùng thư mục giữ bảng đối chiếu mã ⇄ khung prefab ⇄ tệp ⇄ cỡ ⇄ sha256.
CSP `default-src 'self'` ⇒ ảnh là tệp thật, không `data:`.

## 11. Lịch sử

Ba tầng, cả ba đều của `AnKheTraVangFrames` trừ tầng cuối:

| Tầng | Hàm | Client đọc |
|---|---|---|
| Danh sách phiên | `HistorySummary` | `A/T521/BetCellHistory9998b.js` — `sessionId`, `time`, `totalBetAmount`, `totalWinAmount`, `totalJpWinAmount`, `freeGameTotal`, `bettingLines` |
| Trang tóm tắt | `HistorySummary` | `SlotHistorySummaryImages9998.js` qua `T328/SlotHistorySummaryImagesv2.js:44-70` — **ảnh**, không phải chữ |
| Từng bước | `HistoryScroll` + `HistoryStep` | `T328/BetDetailHistory.js:279-315` và `A/T521/SlotTableHistory9998b.js` |
| Dòng ván ngoài sảnh | `HistoryRounds.Cc30Result` | sảnh đời B — "Đảo Vàng - chim trắng/vàng/đỏ", "Chim Thần Nhả Ngọc - nổ hũ `<TIER>`" |

Ba chỗ riêng của bản này, đều là bẫy:

- 🔴 `matrixResult` của lịch sử xếp **theo cuộn**, còn `matrix` trên dây xếp **theo hàng** (hợp đồng dây §4).
- `free_option` (bước chọn chim) **không thành tab**: client đếm qua nó (`BetDetailHistory.js:375-390`). Vì
  `BetHistory.prefab:5151` đặt `hasFreespinOption` = true, các vòng miễn phí đánh số Free1, Free2… và **trường thứ ba**
  của chuỗi cuộn không được đọc ⇒ để `0`.
- Trang tóm tắt có **FREE, FREE_1, FREE_2, FREE_3, JACKPOT** nhưng **không có NORMAL, không có BONUS**
  (`SlotHistorySummaryImages9998.prefab:6034-6244`). Vẫn gửi `totalNormalWinAmount` và `totalBonusWinAmount` — client bỏ
  qua ô nó không có — và gửi `freeSummary: [{selectOption, winAmount}]` để tiền vòng miễn phí rơi đúng dòng con chim đã chọn.
- Bàn mini trong lịch sử vẽ **12 ô trong 4 cột** (`matrixFormat = [3,3,3,3]`, ô `c` ở cột `c % 4`, hàng `c / 4`) và **làm mờ**
  mọi đồng xu mà `latestWinJackpotInfo.jackpotId` không gọi tên ⇒ khoá đó phải là khoá thật của quỹ đã nổ.

## 12. Đối soát và nén

Dùng nguyên của tầng họ, **không có gì riêng**: `Cc30SlotReconciler` đối chiếu `game.cc30_slot_session` với sổ cái qua
RK 25, quỹ hũ qua AK 67; P7b nén `game.cc30_slot_step` theo lịch của họ. Vì game dùng chung bảng và chung loại tham chiếu,
chỉ cần **một dòng `game.session_game`** (V1025) để đối soát biết ván 624 thuộc họ nào.

`ReconciliationSnapshot.cs` và `BaseStreamSwitches` **không sửa ở làn này** — lead chỉnh lúc gộp (KTEK-CHUNG).

## 13. Kiểm thử

| Lớp | Giữ gì |
|---|---|
| `AnKheTraVangRulesTests` | cược, bảng trả, cuộn nào giữ được gì, ba cửa, bàn mini, 20 quỹ, lệnh admin, auto thua, lưới trang admin |
| `AnKheTraVangRecordedTests` | chơi lại **hai phiên bản ghi của máy chủ hãng** (hợp đồng dây §5) |
| `AnKheTraVangRtpTests` | 95,32 % — chính xác và mô phỏng; ba cửa ngang nhau |
| `Cc30SlotSchemaTests` | 20 dòng quỹ trong DB khớp `AnKheTraVangGame.Pools`, công tắc đóng |

## 14. Còn lại

- Mức pool `1000` có trong bảng thử của client nhưng ladder hiện tại không dùng tới (tổng cược 250.000 không phải một
  mức của game). Không tạo quỹ cho nó, và **bỏ** khoá `AKTV_JP_1000_GRAND` khỏi `jackpotConfig.json`.
- Nhánh "vừa vòng miễn phí vừa mini pick trong một lượt" của client **không tới được**: mỗi cuộn 2-4 chỉ giữ được
  một ô đặc biệt, nên không lượt nào vừa đủ ba SCATTER vừa đủ ba BONUS. Không viết nhánh đó ở server.
- Công tắc game: **lead mở sau khi deploy**.
