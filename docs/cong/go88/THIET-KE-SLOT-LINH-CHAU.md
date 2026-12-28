# Thiết kế: Linh Châu Ất Tỵ (623) trên ngăn xếp slot cc30

Slot Ktek của dòng Hitclub + Go88, bản **biến thể dây B** (khoá ngắn, thân bước phẳng) — cùng dây với Hắc Thoại Ngộ Không 621.
Khảo sát họ: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md). Danh mục việc phải chạm khi thêm một slot cc30:
[`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md). Mẫu đường cố định đi trước: Sơn Tinh Thuỷ Tinh 625,
[`THIET-KE-SLOT-SON-TINH-THUY-TINH.md`](THIET-KE-SLOT-SON-TINH-THUY-TINH.md). Dây: [`HOP-DONG-LINH-CHAU.md`](HOP-DONG-LINH-CHAU.md).

| Mục | Nội dung | Gói |
|---|---|---|
| 1 | Quyết định | 1–5 |
| 2 | Luật thuần | 1 |
| 3 | Phiên và bước | 1 |
| 4 | Cược, hũ | 1 |
| 5 | Tỉ lệ trả: số đã chọn và số đo được | 1 |
| 6 | Bảng DB | 2 |
| 7 | Can thiệp của admin | 1 (luật) · 4 (trang) |
| 8 | Danh sách hũ công khai · lịch sử | 3 |
| 9 | Trang quản trị | 4 |
| 10 | Đối soát và nén | 2 |
| 11 | Kiểm thử | 1–5 |
| 12 | Còn lại | — |

---

## 1. Quyết định

| Thứ | Giá trị | Nguồn |
|---|---|---|
| Mã chuẩn (gid) | **623** | phiếu 39 |
| Dịch vụ (`sId`) | `9848` | `T565/Config9848.js:120` `GAME_ID` |
| Gói client | `ktek_slot_9848` | — |
| Ô sảnh | `kts_9848` | `jackpotConfig.json:65` (đã có sẵn) |
| Cảnh | `g9848` | sảnh đã bắt được (`sceneName`) |
| Tên hiện | Linh Châu Ất Tỵ · biểu tượng `linhchauatty` | sảnh đã bắt được |
| Biến thể dây | **B** — khoá ngắn, thân bước phẳng | `Config9848.js:202` `USE_SHORT_PARAM: true` |
| Bàn | 5 cuộn × 3 hàng, **20 đường cố định** | `Config9848.js:124` `PAY_LINE_LENGTH`, `:171` `TABLE_FORMAT`, `:176` `PAY_LINE_ALLWAYS: false` |
| Mệnh giá | 1 xu một đường ⇒ **20 xu một lượt** | `Config9848.js:125` `TOTAL_BET_CREDIT`, `9848_Info_7.png` |
| Mức cược | **10**, khoá `1`…`9`, `a`; mức phụ một, khoá `0` | `bId` "40" của bản ghi; 10 khoá `trialJpl` |
| Hũ | **một GRAND mỗi mức cược**, khoá `9848_<mức>_GRAND` | `Config9848.js:122` `JP_NAMES: ["GRAND"]`, `:158-169` |

🔴 **`Config9848.js:212` `INTRO_GAME_PLAY` là văn bản CHÉP NHẦM từ game khác**: nó nói "15 JP" và nhắc ký hiệu `[A]`, `[R]`
không hề có trong `SYMBOL_NAME_LIST`. Không dùng nó làm nguồn luật — bảy ảnh luật `9848_Info_1.png`…`_7.png`
(`_autoatlas/trang_1504e4175`) mới là luật, và chúng khớp với bản ghi.

🔴 **`Config9848.js:145` `STEPS` là mã chết**: server gửi thang cược trong `extendData.mBet`, client dựng lại thang của nó
từ đó (`T310/Director.js:298-332`, khoá mỗi mục bằng **ký tự đầu**).

## 2. Luật thuần (`backend/src/Games.Slots/LinhChau/**`, không I/O)

**Ký hiệu** (`LinhChauSymbols`). Mã trong server = chỉ số của client trong `SYMBOL_NAME_LIST` + 1, nên mã giảm dần theo giá:

| Mã | Client | Hình | 3 / 4 / 5 |
|---|---|---|---|
| 1 `Ingot` | `"2"` | thỏi vàng | 20 / 40 / 80 |
| 2 `Sceptre` | `"3"` | như ý ngọc | 15 / 30 / 60 |
| 3 `Charm` | `"4"` | rắn ngọc | 10 / 20 / 40 |
| 4 `Firecracker` | `"5"` | pháo xanh | 8 / 15 / 30 |
| 5 `Envelope` | `"6"` | bao lì xì | 5 / 10 / 20 |
| 6 `Knot` | `"7"` | nút thắt hồng | 5 / 10 / 20 |
| 7 `Melon` | `"8"` | dưa hấu | 2 / 5 / 8 |
| 8 `Tangerine` | `"9"` | quả quýt | 2 / 5 / 8 |
| 9 `Wild` | `"K"` | rắn đội mũ đỏ | — / — / 150 |
| 10 `Jackpot` | `"JP"` | cây phát tài | không trả đường |

Bảng trả là `9848_Info_5.png`. Ghép hình vào mã đọc từ `_frompack/SlotSymbol9848.prefab` (mảng `symbols`, giải uuid qua
`.meta`). 🔴 Hai mục cuối của mảng prefab **đảo so với thứ tự tên** (chỉ số 8 → tệp `9848_JP.png`, chỉ số 9 → `9848_K.png`):
client tra ký hiệu bằng **tên khung** (`9848_<tên>`), không bằng chỉ số, nên chỉ tên khung mới tin được.

**Đọc đường.** Dùng lớp dùng chung `Games.Slots/Cc30/Lines.cs` (`LineTable`, `PayLineWin`) trên `LinePays`: từ cuộn 1 sang
phải, Wild thay mọi ký hiệu trả và tự chạy chuỗi của mình, mỗi đường một giá, lấy cách đọc cao nhất. Cây phát tài **không**
được Wild thay và **chặn** chuỗi nó đứng giữa. Hai mươi đường là `Config9848.js:179-200` `PAY_LINE_MATRIX`, vẽ ở
`9848_Info_6.png`.

**Linh Châu** (`LinhChauPearl`) — viên châu treo trên bàn, không phải ký hiệu, nên mọi thứ của nó là rút riêng:

- **Hệ số nhân.** Lượt tính tiền: 45 % có **một** hệ số ×2 / ×5 / ×10; lượt miễn phí: **2 hoặc 3** hệ số, **CỘNG lại**
  (`9848_Info_2.png` vẽ x5 + x10 + x2 = x17). Giá trị hệ số rút theo trọng số 40 : 45 : 15 cho ×2 : ×5 : ×10 — đúng tỉ lệ
  của 22 hệ số trong bản ghi (9 / 10 / 3). Ba hệ số thay vì hai: 55 % (bản ghi: 3 trong 7 lượt chưa nâng cấp được hai).
- **Bậc châu 1–3.** Spine `9848_UI_Multiply` chỉ có `Lv1_Idle`, `Lv2_Idle`, `Lv3_Idle` và các nước đi giữa chúng
  (`T572/TriggerFreeGameLevel9848.js`), nên châu có đúng **ba bậc**. Lượt tính tiền **không trúng đường nào mà có Wild** thì
  châu lên một bậc (`9848_Info_1.png`: Wild "tăng tỉ lệ kích hoạt" vòng quay miễn phí); đứng yên ở bậc 3.
- **Vòng quay miễn phí.** Rút ở **đầu lượt**, độc lập hoàn toàn với bàn: xác suất theo bậc châu (mục 5). Nổ thì được **8**
  lượt miễn phí (`9848_Info_2.png`), **không** có tái kích hoạt trong vòng, và châu về bậc 1
  (`T565/NormalGameDirector9848.js:219` `resetLevel(1)`).
- **Cuộn giấy nâng cấp.** Trong vòng miễn phí, một lượt **có Wild mà không trúng đường nào** nâng cuộn lên **4** hệ số
  (`9848_Info_3.png`); nâng cấp giữ tới lượt miễn phí trúng tiếp theo thì đóng. Bản ghi chỉ ra cả hai: lượt 6 ăn nâng cấp
  (`neMl`), lượt 7 chơi 4 hệ số và trúng, đóng lại (`eMl`).
- **Hũ.** **3 cây phát tài** trong một lượt miễn phí thì nổ hũ (`9848_Info_4.png`). Cây chỉ rơi ở cuộn 2, 3, 4 và chỉ trong
  lượt miễn phí (`Config9848.js:103-109`). Nổ hũ **không** kết thúc vòng: bản ghi nổ ở lượt miễn phí thứ 5 và chơi nốt 3 lượt.
- **Cảnh trí.** `mTf` (hụt kích hoạt, 5 % số lượt tính tiền không nổ) và `nWw` / `nWm` (châu chạy qua hệ số lớn, 25 % số lượt
  miễn phí — `nWw` khi danh sách có ×10, `nWm` khi không) **không trả đồng nào**; tỉ lệ là của server, chọn khớp bản ghi
  (2 trong 8 lượt miễn phí có một trong hai).

🔴 **Khung đầu tiên của bản ghi (`v1`) có `mx` là 15 ô `"2"` giống hệt nhau nhưng KHÔNG trả gì** (`wa`, `pl` đều vắng, ví chỉ
trừ đúng 10.000 tiền cược). Đó là khung **dựng sẵn của hướng dẫn**, không phải khung thật của server: 15 ô `"2"` sẽ trúng cả
hai mươi đường. Chỉ lấy ở `v1` các số `fg: 8`, `fRe: 8`, `fta: 8`, `tFl: 1`, `mul: [1]`.

## 3. Phiên và bước

Một phiên = **một lượt tính tiền** (`ng`) + 0 hoặc 8 **lượt miễn phí** (`fg`). Không có `fo`, `mg`, `rg`.

| Bước | Lệnh | Tiền | Hũ |
|---|---|---|---|
| Mở phiên | `ng` | trừ `TotalBet`, nuôi hũ 1 %, trả đường × tổng hệ số | — |
| Lượt miễn phí | `fg` | chỉ trả, không trừ, không nuôi hũ | 3 cây ⇒ nổ |

`LinhChauSession` giữ đúng những gì khung cần (bàn lượt tính tiền, bàn lượt miễn phí cuối, đường trúng, danh sách hệ số,
bậc châu, cờ nâng cấp, cảnh trí, tổng xu đã trả). Bậc châu **đi theo mức cược** qua `game.cc30_slot_carry`
(`Cc30SlotStep.Carry`): châu leo ở mức rẻ không tiêu được ở mức đắt. Carry chỉ ghi khi bậc **đổi**.

## 4. Cược, hũ

**Thang cược.** `9848_Info_7.png` liệt kê mười giá cược một đường: 50 · 100 · 250 · 500 · 1.000 · 2.500 · 5.000 · 10.000 ·
25.000 · 50.000 ⇒ tổng cược 1.000 … 1.000.000. Mức 4 (xu 500) khớp đúng bản ghi: `bId` "40", ví 100.000.000 → 99.990.000.

**Hũ.** Một bậc GRAND mỗi mức cược, mầm **10.000 xu** của mức, nuôi **100 phần vạn (1 %)** mỗi lượt tính tiền. Cả hai đọc
thẳng từ bản ghi: `trialJpl` khung 1 cho `9848_4_GRAND;5000000` = 10.000 × 500, khung 2 cho `5000100` sau đúng một lượt
10.000 (1 % = 100), và nổ ra `jpAmt: 5000100`.

🔴 Khoá pool phải đúng dạng `9848_<1 ký tự>_GRAND`: `T565/SlotGameWriter9848.js:293-295` cắt tên bậc bằng
`y[0].slice(7, 12)` (vị trí cố định, không tìm dấu `_`), nên thêm hay bớt một ký tự là client đọc ra rác.

## 5. Tỉ lệ trả: số đã chọn và số đo được

Client **không** giữ dải cuộn của nó — nó vẽ đúng cái bàn server gửi — nên mọi trọng số là của server. Chọn cho **95 % kể cả
hũ** ([`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md)).

**Túi cuộn** (`LinhChauReels`), giống nhau cả năm cuộn, tổng 11.700:

| `"2"` | `"3"` | `"4"` | `"5"` | `"6"` | `"7"` | `"8"` | `"9"` | `"K"` |
|---|---|---|---|---|---|---|---|---|
| 600 | 800 | 1.000 | 1.200 | 1.600 | 1.600 | 2.200 | 2.200 | 500 |

Lượt miễn phí: cuộn 2, 3, 4 thêm `"JP"` trọng số **123** (cuộn 1 và 5 không bao giờ có).

**Xác suất nổ vòng miễn phí** theo bậc châu, phần vạn: **24 · 60 · 149**.

Tính chính xác (liệt kê đủ tổ hợp một đường) rồi đo lại bằng Monte Carlo 2.000.000 lượt tính tiền
(`LinhChauRtpTests`, hạt 98_48_623):

| Phần | Tính | Đo |
|---|---|---|
| Đường của lượt tính tiền | 0,60266 | 0,60256 |
| Đường của lượt miễn phí | 0,33278 | 0,33384 |
| Hũ (1 % nuôi + mầm) | 0,01491 | 0,01616 |
| **Tổng** | **0,95036** | **0,95256** |

Số kèm theo: châu đứng ở bậc 1 / 2 / 3 với 6,1 % / 6,0 % / 87,9 % số lượt (đo: 6,14 / 6,05 / 87,82); một vòng miễn phí mỗi
**73,5** lượt (đo: 73,3); ba cây một lần mỗi **11.081** lượt miễn phí ⇒ **một lần nổ hũ mỗi ~101.900 lượt tính tiền** của một
mức cược (đo: 25 lần nổ trong 2 triệu lượt, kỳ vọng 19,6 — nổ hũ là thứ không lặng ở cỡ mẫu này, nên bài đo chặn **số lần**
riêng chứ không chỉ chặn trong tổng).

Dải chấp nhận của bài đo: tổng 0,94–0,96; đường tính tiền 0,590–0,615; đường miễn phí 0,320–0,345; hũ 0,005–0,030.

## 6. Bảng DB (gói 2)

Không bảng mới. `V1020_linhchau.sql`: mười dòng `game.cc30_slot_pool` (gid 623, bậc 4 GRAND, mầm `10000 × xu`,
`contribution_bp` 100), một dòng `game.game_switch` **đóng** (lead mở), một dòng `game.session_game`. Phiên và bước đi vào
`game.cc30_slot_session` / `game.cc30_slot_step` dùng chung; ký quỹ AK 67, tham chiếu RK 25 — **không xin mã mới**.

## 7. Can thiệp của admin (sandbox, [`../../TINH-NANG-CHO-PHEP.md`](../../TINH-NANG-CHO-PHEP.md))

Ba lệnh đặt, đúng ba như 621: **Nổ hũ** (mở vòng rồi đặt 3 cây vào lượt miễn phí ĐẦU TIÊN) · **Vòng miễn phí** (mở vòng, các
lượt rút bình thường) · **Không gì cả** (không trả, không nổ, **và không leo châu** — rút lại tới khi bàn không có Wild).
Auto thua dùng chung đường "không gì cả". Mọi lệnh hợp với mọi mức cược.

## 8. Danh sách hũ công khai · lịch sử (gói 3)

`jackpotConfig.json:65` **đã có sẵn** `kts_9848` với ba khoá `9848_8_GRAND`, `9848_9_GRAND`, `9848_a_GRAND`. Sảnh đã bắt
được thì có **bốn** dòng hũ (`9848_7_GRAND` thêm vào), nên ô sảnh (`Cc30LobbyTiles.All`) khai mức **7, 8, 9, 10**.

Lịch sử cược: `SimmsJsonRest.AllGamesHistory.cs` + `HistoryRounds.cs` ("Linh Châu Ất Tỵ"), chi tiết đọc bởi
`T568/BetDetailHistory9848.js` (🔴 `latestWinJackpotInfo` là **mảng**), `T568/SlotTableHistory9848.js`,
`T568/SlotHistorySummary9848.js` — xem [`HOP-DONG-LINH-CHAU.md`](HOP-DONG-LINH-CHAU.md) §6.

## 9. Trang quản trị (gói 4)

Một mục `623` trong `Platform.Admin/web/src/cc30Slots.ts` — và không gì khác: trang riêng dưới **Chỉnh cầu**, hàng ở **Auto
thua**, tên và huy hiệu trên mọi trang mục Slot đều dựng từ mục ấy. Không thêm endpoint ⇒ `Listings/Admin*.frozen.txt` không đổi.

- `name` `Linh Châu Ất Tỵ (Hitclub/Go88)` · `rtp` **95,04** (số tính đủ tổ hợp ở §5; `rtpSource` ghi cả số đo 95,256 %).
- `orders` đúng thứ tự `LinhChauGame.Orders`: `1:4` nổ hũ GRAND (ba Cây Phát Tài) · `2` vòng quay miễn phí (8 lượt) · `3` không
  trúng gì. Trang **không** có ô auto thua (chủ dự án chốt) — chỉ hiện số.
- `art.accent` = `192, 36, 7`, đỏ Tết của khung hũ `_autoatlas/trang_1d9e897fd/9848_Frame_Jackpot.png` (mầu hay gặp nhất trong
  vùng đỏ của ảnh). Không có `title`, `tall`, `swapped`, `mark`: bản này không có ảnh chữ tựa, không ký hiệu phủ cả cuộn, không
  ký hiệu phụ (`ReadGrid` trả `Marks` rỗng).
- `badge` = `symbol-9.png`, con rắn Wild — ký hiệu duy nhất đọc được ở cỡ huy hiệu.

**Ảnh**: mười tệp `symbol-1.png` … `symbol-10.png` trong `Platform.Admin/web/public/cc30/623/`, chép **nguyên byte** từ
`_autoatlas/trang_1403a7310/`, tổng **373.409 byte** (dưới trần ~1,5 MB). Bản Go88 giống hệt — đã băm đối chiếu cả mười.
Nguồn, px, byte, sha256 và bằng chứng "mã nào là ảnh nào" ở `public/cc30/623/SOURCES.md`.

🔴 Mảng `symbols` của `_frompack/SlotSymbol9848.prefab` **đảo hai mục cuối** (`… 9848_9, 9848_JP, 9848_K`) so với
`SYMBOL_NAME_LIST`: tra theo **tên khung**, không theo chỉ số, nếu không thì Wild và Cây Phát Tài đổi chỗ.

`ReadGrid` (gói 1) đã trả lưới 5 × 3 cho cả lượt tính tiền lẫn lượt miễn phí, nên bước vẽ lưới của `e2e/cc30slot-admin.mjs`
chạy nguyên si; kịch bản ấy nhận `E2E_CC30_GAME=623` và có mục `623` trong bảng `VERSIONS` của nó (gói 4).

## 10. Đối soát và nén (gói 2)

Dùng chung của họ, không thêm gì: `ReconciliationSnapshot.cs` và golden Composition do lead ghi lúc gộp.

## 11. Kiểm thử

| Bài | Ở đâu | Gói |
|---|---|---|
| `LinhChauRulesTests` — 9 khung của bản ghi, cây phát tài, Wild, 20 đường, châu leo/đặt lại/carry, cuộn nâng cấp, lệnh đặt, lưới admin | `tests/Games.Slots.Tests` | 1 |
| `LinhChauRtpTests` — 2 triệu lượt, từng phần một | như trên | 1 |
| `Cc30SlotOrdersTests`, `Cc30BetLadderTests` — tự quét mọi bản của họ | như trên | 1 |
| `LinhChauSchemaTests` — pool, công tắc, `session_game`, đua hai lượt quay cùng mức, cần gạt không đụng châu | `tests/Platform.Ledger.Tests/Cc30Slot` | 2 |
| `LinhChauFramesTests` — 8 khung miễn phí của bản ghi dựng lại từng khoá, khung mở vòng, mười quỹ chơi thử, `exD`, hai khung resume, lịch sử | `tests/Platform.GameHost.Tests` | 3 |
| `Cc30LobbyTilesTests` (mức 7–10), `GenBAllGamesGuardTests`, `LobbyGameNamesTests` | tương ứng | 2–3 |
| `e2e/genb-linhchau-flow.mjs`, `e2e/cc30slot-admin.mjs`, `e2e/genb-reenter-flow.mjs` | `e2e/` | 5 |

**Đột biến đã thử** (gói 1): `MultiplierSum` đổi `Sum()` → `Max()` ⇒ 9 bài khung bản ghi ĐỎ; trọng số Wild 500 → 900 ⇒
`LinhChauRtpTests` ĐỎ ("Value not in range"). Khôi phục bằng ghi tệp mới rồi `dotnet build --no-incremental` ⇒ 33 bài XANH.

**Đột biến đã thử** (gói 2): mầm hũ `10000` → `9000` xu, và bỏ ghi bậc châu (`carry` luôn `null`) ⇒ **cả 3 bài
`LinhChauSchemaTests` ĐỎ** (3/3), xanh lại sau khi khôi phục.

**Đột biến đã thử** (gói 3): `Decimals4` → `Decimals` trong `pl`, và `tFl` của lượt miễn phí gửi `session.Pearl` thay cho bậc
đỉnh ⇒ **3 trên 8 bài `LinhChauFramesTests` ĐỎ** (khung bản ghi dừng ngay ở `v2` vì `pl` sai số lẻ; khung resume và lịch sử cũng
đỏ), xanh lại 8/8. Mỗi lần khôi phục đều **ghi tệp mới** rồi `dotnet build --no-incremental`.

**Chạy thử trên client thật** (gói 5, 28/12). Bản client `hitclub-2712b` và `go88-2712b` (`E2E_CLIENT_ROLE=candidate`),
PostgreSQL của làn, công tắc 623 do worker mở trên chính cơ sở dữ liệu của lượt chạy:

| Lượt | Hitclub | Go88 |
|---|---|---|
| `e2e/genb-linhchau-flow.mjs` — 19 bước + 7 phép kiểm cuối | XANH | XANH |
| `e2e/cc30slot-admin.mjs` (`E2E_CC30_GAME=623`) | 21/21 | 21/21 |
| `e2e/genb-reenter-flow.mjs` (9 game, có 623) | — | 9/9 |

Số của lượt nổ hũ, giống nhau ở cả hai cổng: quỹ trước 500.050 + phần góp của chính lượt quay trả tiền (1.000 × 100 phần vạn
= 10) = **500.060** trả ra; quỹ về **đúng mầm 500.000**; vòng miễn phí vẫn chạy hết 8 lượt sau khi nổ (9 bước một phiên);
`unbalanced = 0` trên mọi giao dịch loại tham chiếu 25; 6 phiên × 1.000 xu, ví cuối = ví đầu − tổng cược + tổng trả.

🔴 **Lượt chạy bắt một lỗi thật mà không bài kiểm nào thấy**: dòng lịch sử cược gửi `bettingLines` là **số**, và
`T568/BetCellHistory9848.js:8` gọi lớp cha cũ trước khi tự ghi nhãn — lớp cha đếm dấu phẩy của một danh sách
(`t.bettingLines.match(/,/g)`, `T244/BetCellHistory.js:59`) ⇒ `match is not a function`, popup lịch sử **không vẽ dòng nào**.
Nay ô đó là `JsonNode?` để mỗi bản tự nói cách viết của mình: 623 gửi chữ `"20"`, các bản khác giữ nguyên số từng byte. Bài
`LinhChauFramesTests` thêm một dòng khẳng định đúng chỗ này.

**Một lỗi của engine được đặt sang bên**, đếm ra số trong chính tên phép kiểm: trên trang vừa tải lại, một clip âm thanh còn
đang tải thì bị gọi dừng; lúc tải xong clip đã bị thu hồi nên `cocos2d-js-min` ném `reading 'pause'` trong callback của chính
nó. Rơi đúng một lần, cùng một chỗ, ở cả ba lượt chạy (lượt quay đầu sau khi tải lại ở bước 6b), và mọi phép đọc sau đó đều
đạt, kể cả tiền. Là phía client, không phải dây — đã báo lead cho làn client. Chưa chỉ đích danh được clip nào.

## 12. Còn lại

- `posK` / `posK_JP` / near-win hũ là **client tự tính** từ `mx` (`T565/DataStore9848.js:33-35`, `:109-116`) — khung không gửi.
- 🔴 `T565/DataStore9848.js:53` `if (!u) { freeGameTrigger = u; }` — chỉ đặt lại bậc châu khi `tFl` **rỗng**. Khung phải gửi
  `tFl` 1–3 ở **mọi** bước; thiếu nó thì bậc châu của client thành `undefined`.
- Khung resume **không** mang `lastEvent` — bản này đọc thẳng các ô của khung ([`HOP-DONG-LINH-CHAU.md`](HOP-DONG-LINH-CHAU.md) §1).
- Golden Composition của host (`gamehost.hitclub.txt`, `gamehost.hitclub-slot1.txt`) nhận thêm một `ICc30Game` 623/9848 và đánh số
  lại các dòng sau nó — **lead ghi lại lúc gộp**.
- Công tắc game để **đóng** ở migration; lead mở sau khi chủ chơi thử.
- 🔴 **Lỗi âm thanh của engine** (xem §11): clip còn đang tải bị gọi dừng, `cocos2d-js-min` ném `reading 'pause'` ra ngoài. Phía
  client, làn client quyết. Bài chơi thử đặt riêng đúng chuỗi lỗi đó và **đếm ra số** trong tên phép kiểm; mọi lỗi hình dạng khác
  vẫn làm đỏ. Chưa biết clip nào: chỗ gọi dừng không đi qua `cc.audioEngine` nên bộ ghi của bài không thấy.
