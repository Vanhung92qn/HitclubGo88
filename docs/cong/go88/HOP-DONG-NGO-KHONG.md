# Hợp đồng dây: Hắc Thoại Ngộ Không (`kts_9831`, mã chuẩn 621)

Ngày: 2026-12-27 · Trạng thái: **ĐỦ** — mọi mục chốt từ nguồn; phần server xong cả ba gói, bài chơi thử trên client đang chạy ở
hai cổng (phiếu 36). Đọc cùng [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) (dây chung của họ Ktek) và [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md)
(những chỗ một bản mới phải chạm). Bản đã làm trọn để so: [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md).

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ · 6 REST và cửa ·
7 Hũ: MỘT tầng, MỘT quỹ MỖI mức cược · 8 Từ chối · 9 Câu đã chốt · 10 Chờ gói client

## 1. Phạm vi và nguồn

| | |
|---|---|
| Ô sảnh | `kts_9831` (`T589/LobbyConstants.ts:61` `WUKONG`), cảnh `g9831`, biểu tượng `wukong` |
| Bundle | `assets/subgames/ktek_slot_9831` — **hai cổng trùng từng byte** (đã băm năm ảnh ký hiệu, sha256 khớp) |
| Dịch vụ | `"9831"` (`scripts/T578/Config9831.js:77` `GAME_ID`) |
| Mã chuẩn | **621** (lead cấp) |
| Biến thể dây | **B** — `USE_SHORT_PARAM: true` (`Config9831.js:131`) ⇒ tên ô ngắn, thân **phẳng** (`Cc30SlotDialect.Short`) |
| Bản ghi thật | `_frompack/TutorialData9831.json` — một phiên 43 bước ở mức cược `"50"` (tổng cược 10.000), gọi tắt **TDATA** |
| Ảnh luật | `Sprites/9831_Info_1.png` … `_5.png` (5 ảnh, nằm sẵn trong bundle) |

Đây là bản slot cc30 **thứ hai** của dòng (sau The Witcher 620) và là bản **đầu tiên dùng biến thể B**: GSS:815 đọc một bước là
`t.data` chứ không `t.data[serviceId].data`. TDATA có lồng một tầng `{"9831": {"data": …}}` — đó là **vỏ của tệp hướng dẫn**, không
phải của dây.

## 2. Vào bàn

Như mọi bản cc30 (`KHAO-SAT-KTEK.md` §2): socket.io v2 ở gốc trang, `q52`, XOR. Riêng bản này, `exD` của khung vào bàn phải có:

| Ô | Giá trị | Vì sao |
|---|---|---|
| `mb` | mười một tổng cược `1.000 · 2.000 · 3.000 · 5.000 · 10.000 · 20.000 · 30.000 · 50.000 · 100.000 · 500.000 · 1.000.000` | `Config9831.js:83-95` `STEPS`; `Director.js:325-330` khoá theo **ký tự đầu** mỗi mục ⇒ khoá mức là `1`…`9`, `a`, `b` |
| `ed` | `"bw:20;50;80"` | 🔴 `T577/UIManager9831.js:36` đọc `bigWinConfig[0]` **không chắn**: vào bàn mà thiếu ô này thì client ném lỗi ở lần thắng đầu. `Director.js:298-316` tách `eData` theo "#" rồi lấy đoạn có "bw" |

Một lượt cược là **50 xu** (`TOTAL_BET_CREDIT: 50`, và ảnh luật `9831_Info_5.png`: "Tổng cược = 50 × [Giá xu]"), giá xu chạy
`20 | 40 | 60 | 100 | 200 | 400 | 600 | 1.000 | 2.000 | 10.000 | 20.000`. Chỉ một bậc cược thêm, khoá `"0"`
(`EXTRA_BET_STEPS: [0]`), nên `bId` là hai ký tự: `"50"` = mức 5, bậc 0.

## 3. Lệnh lên

Của họ, không có lệnh riêng: quay tính tiền (`NormalSpin`), quay miễn phí (`FreeSpin`), quay lại sau khi ký hiệu nổ (`Respin`,
mã 5). Không có trò nhỏ chọn tay, không có tuỳ chọn vòng miễn phí ⇒ không có `mg`, không có `fo`.

## 4. Khung xuống

Một bước mang (ô nào không có giá trị thì **không gửi**, đúng như TDATA):

| Ô | Là gì |
|---|---|
| `id` `sId` `cId` `v` `bId` `isF` `isT` | đầu khung của họ (phiên, dịch vụ, mã lệnh, số thứ tự bước, mức cược, kết thúc chưa, chơi thử chưa) |
| `s` / `ss` | 1/1 quay tính tiền · 2/2 quay miễn phí · 8/81 quay lại ở vòng thường · 8/82 quay lại trong vòng miễn phí (`KHAO-SAT-KTEK.md` §6.2; `T578/FreeGameWriter9831.js:261`) |
| `mx` | 20 ô của ma trận, **tên ký hiệu** chứ không phải số: `"2".."7"`, `"K"`, `"A"`, `"C1".."C3"`, `"D1".."D6"`, `"B"` |
| `pl` | dòng trả: `ký hiệu;tiền(4 số lẻ);số cuộn;số cách;hệ số` |
| `wa` `wat` `fa` `cfa` | thắng của bước · tổng đã vào ví · cộng dồn các bước **miễn phí** · cộng dồn chuỗi nổ hiện tại |
| `fg` `fRe` `fta` | số lượt miễn phí vừa được thưởng · còn lại · tổng. 🔴 Lượt tính tiền trúng vòng miễn phí mà Ngộ Không còn đánh trúng quái thì `fg` đi **hai lần**: ở bước quay và ở bước quay lại **cuối cùng**. Client chỉ mở vòng từ khung kết thúc lượt (`MainGameWriter9831.js:164-245`: còn `tw` thì chạy bước rơi rồi thoát) và không giữ gì của khung trước (`DataStore9831.js` `formatData`). Bản ghi không có ca này |
| `rRe` `rta` | lượt quay lại còn nợ · tổng lượt quay lại |
| `iCs` | quái trên bàn: `ô:máu:thưởng` (`"8:3:700000.0"` = ô 8, 3 máu, thưởng 700.000) |
| `rFw` | Ngộ Không: `ô:kiểu` — kiểu 1 đánh thường, 2 **Chí Mạng** (giết ngay) |
| `hPs` | máu còn lại: `ô:máu` |
| `tw` | các ô bị phá trong bước |
| `lGk` | các Yêu Vương đã giết, nối bằng dấu phẩy: `"D1,D2,D3"` |
| `wPs` | thưởng Nhị Lang Thần đang giữ (gấp đôi mầm hũ), trả cùng lúc nổ hũ |
| `wt` `bwa` | tên cỡ thắng (`"BIG"` / `"MEGA"` / `"SUPER"`) và số tiền, gửi ở **cuối** một chuỗi nổ |
| `jp` `jpAmt` | nổ hũ: `["9831_<mức>_GRAND;<số>.0"]` và số nguyên của quỹ |
| `trialJpl` | mười một quỹ chơi thử, một dòng mỗi mức |

🔴 **`pl` và `tw` không bao giờ cùng có mặt.** Bước nào PHÁ được quái thì chỉ trả tiền quái (`tw` + `wa` = tổng thưởng của các ô bị phá) và **không tính dòng trả nào cả**; bước không phá được gì thì trả dòng (`pl`). Bản ghi nói hai lần: v 3 có Giày 3 cuộn và Thú 5 cuộn, v 5 có Mũ 3 cuộn, server cũ **không gửi `pl`** và `wa` đúng bằng tiền quái; còn v 2 có Ngộ Không đánh trúng nhưng chỉ **trừ máu** (`hPs ["5:2"]`, không `tw`, không `rRe`) thì trả Thú 5 cuộn 2.000. Cả 43 bước đều theo luật này.

🔴 **Thứ tự trong `tw` không mang nghĩa gì** — server cũ viết theo thứ tự sổ sách của nó, tự mâu thuẫn bốn lần: v 5 xếp hai C1 thưởng bé trước, v 24 thưởng lớn trước; v 35 lên C1, C1, C2, C3 nhưng v 6 và v 28 xuống C3 → C1; v 7 và v 19 đặt Yêu Vương cuối cùng còn v 11 và v 38 đặt đầu. Client cất `wonSymbols` rồi không đọc lại (`T581/SlotTablePayline9831.js:80`), người kể vòng miễn phí chỉ hỏi danh sách có rỗng không (`T578/FreeGameDirector9831.js:27`). Ta gửi theo thứ tự ô tăng dần.

🔴 `wat` ở bước nổ hũ cộng **cả ba**: `wa` + `jpAmt` + `wPs` (TDATA v38: 2.127.800 → 15.129.900 = 1.002.000 + 4.000.100 + 8.000.000).

## 5. Bản ghi thật của server cũ

TDATA: 43 bước, mức cược `"50"`, một phiên đi trọn từ ba Scatter tới nổ hũ.

- bước 0: quay tính tiền, `fg 5`, `fta 5` — ba Scatter mở 5 lượt miễn phí;
- các bước 1…36: quay miễn phí và quay lại xen kẽ; `lGk` lớn dần `D1` → `D1,D2,D3,D4,D5`, mỗi lần giết thêm `fta` cộng 3 (5 → 8 → 11 → 14 → 17 → 20);
- bước 31: `mx[13] = "B"`, `iCs ["13:3:0.0"]`, `rFw ["6:2"]` (Chí Mạng), `tw [13]` ⇒ Nhị Lang Thần chết, `wPs` hiện ra **8.000.000 = 2 × mầm hũ** và còn nguyên ở mọi bước sau;
- bước 37: `mx[16] = "D6"`, `iCs ["4:1:2000.0", "16:1:1000000.0"]`, `lGk` đủ sáu ⇒ `jp ["9831_5_GRAND;4000100.0"]`, `jpAmt 4000100`, `wa 1002000`, ví cộng đủ ba khoản;
- `trialJpl` của bước 37 cho `9831_5_GRAND;4000000` — quỹ đã gieo lại đúng mầm.

## 6. REST và cửa

Không có tuyến mới: lịch sử của họ (`getHistoryUserSpins`, `…Summary`, `…Details`) và cửa `/cc30` đã mở cho cả họ
(`Cc30SlotsModule`). Lịch sử chung của sảnh: `SimmsJsonRest.AllGamesHistory.cs` thêm `[621] = new("kts_9831")` — client **không có**
khoá `gameNameConvert` cho ô này (chỉ có hằng `WUKONG` ở `LobbyConstants.ts:61`), nên tên là của `HistoryWords`
("Hắc Thoại Ngộ Không"), và `kts_9831` **không nằm** trong `allowShowGameYourBet` ⇒ ô chi tiết in "-".

## 7. Hũ: MỘT tầng, MỘT quỹ MỖI mức cược

- `JP_NAMES: ["GRAND"]`, `JP_PREFIX_EVENT: "9831_"` (`Config9831.js:78-79`) ⇒ một tầng.
- Khoá mang **mức cược**: `9831_<mức>_GRAND`. Ô sảnh có **bốn** hàng `mucCuoc` (`go88.capturedLobby.json` :194, :425, :686, :887 —
  `9831_7`, `9831_8`, `9831_a`, `9831_b`; Hitclub y hệt), còn `jackpotConfig.json:64` kê `9831_9`, `9831_a`, `9831_b`. Hai danh sách
  khác nhau ⇒ **gửi quỹ của mọi mức**, client đọc cái nó cần (`Cc30LobbyTiles`).
- Mầm **20.000 xu của chính mức ấy**, góp **1 %** mỗi lượt cược tính tiền. Mầm = 400 lượt cược ở mức nào cũng vậy. Khớp từng số với
  `DEFAULT_TRIAL_JACKPOT` (`Config9831.js:106-118`) và với `trialJpl` của bản ghi: 400.000 · 800.000 · 1.200.000 · 2.000.000 ·
  4.000.000 · 8.000.000 · 12.000.000 · 20.000.000 · 40.000.000 · 200.000.000 · 400.000.000.
- Nổ khi **giết đủ sáu Yêu Vương** trong một vòng miễn phí (`9831_Info_3.png`: "Thu thập đủ Lục Căn: NỔ HŨ"). Giết Nhị Lang Thần
  thì hũ **gấp ba mầm** — dây trả làm hai số: `jpAmt` là quỹ, `wPs` là hai mầm nữa, nhà cái chịu (`JackpotPop.Boost`).

## 8. Từ chối

Của họ: cược không có trong bảng, phiên đã đóng, lệnh sai pha. Không có từ chối riêng của bản này.

## 9. Câu đã chốt

1. **Biến thể B** (`USE_SHORT_PARAM`) — không rẽ nhánh trong mã game, chỉ đặt `Dialect` ở lớp khung.
2. **Một quỹ mỗi mức cược**, không phải một quỹ chung như The Witcher: khoá của sảnh mang mức.
3. `ed` = `"bw:20;50;80"` là **bắt buộc** ở khung vào bàn.
4. Thưởng Nhị Lang Thần đi ở `wPs`, **không** cộng vào `jpAmt`.

## 10. Chờ gói client

🔴 **Mười ký hiệu vẽ ra ô trong suốt** trong bản dịch ngược. `cctool` dồn ảnh tĩnh và ảnh nhoè vào cùng một thư mục auto-atlas
`_autoatlas/trang_11aaada23/`, nên mười frame trùng tên bị thêm đuôi băm (`9831_3_09bef523`, `9831_4_533b1280`,
`9831_C1_d59c83c2`, `9831_2_9bf9a90d`, `9831_5_bd592fb6`, `9831_6_ae8ff3d4`, `9831_7_b8eb20c0`, `9831_C2_a7381676`,
`9831_C3_ed039227`, `9831_K_d3eed2d1`). `CustomUtils9831.js:141-148` khoá bảng ảnh bằng `_name` sau khi bỏ tiền tố `9831_`, nên
khoá thành `3_09bef523` — không khớp tên server gửi, và `T331/SlotSymbol.js:53-54` đặt `opacity = 0`. Hậu quả: ký hiệu `3`, `4`,
`C1` mất hình khi đứng yên; `2`, `5`, `6`, `7`, `C2`, `C3`, `K` mất hình khi cuộn đang quay. Lỗi của bản đục bundle, không phải của
dây — **chat 04 (gói client) sửa**: tách ảnh nhoè sang thư mục riêng rồi trả tên frame về `9831_<mã>` ở cả hai cổng; giữ nguyên
uuid trong `.meta` (prefab trỏ bằng uuid nên không đứt). Ảnh của trang admin đã lấy theo **mảng `symbols`** nên không dính lỗi này
(`backend/src/Platform.Admin/web/public/cc30/621/SOURCES.md`).
