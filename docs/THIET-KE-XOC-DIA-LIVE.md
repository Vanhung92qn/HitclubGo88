# Thiết kế Xóc Đĩa Live (gid 306) trên lõi Live

Ngày: 2026-11-13 · Trạng thái: 🟢 HIỆN HÀNH — **chủ dự án duyệt 2026-11-13** (Q1–Q10 theo đề xuất, trừ bốn chỉnh sửa ở §11: cấm
Chẵn + Lẻ cùng ván, hũ thật theo Sunwin chia ở bàn ta, tip có tiền, chat ta + bot; bàn ảo của ta) · Thiết kế server và plan của làn
`game/live-xocdia` (`H:\game-live-xocdia`): luật thuần, khung dây, kể ván, nối client, kiểm. Hợp đồng dây: `HOP-DONG-XOC-DIA-LIVE.md`. Lõi
(tiền, ván, người lái, vỏ zone): `THIET-KE-LIVE.md`, `HUONG-DAN-VIET-GAME-LIVE.md`.

## Mục lục

0. Tóm tắt
1. Phạm vi và ranh giới
2. Bằng chứng đã kiểm
3. Luật thuần `XocDiaLiveRules`
4. Khung dây
5. Host: game, lệnh, người kể
6. Cửa sổ cược và đếm ngược
7. Vào bàn giữa ván, vào lại
8. Trả lời lệnh cược
9. Tính năng phụ (chat, tip, xếp hạng, hũ, bảo trì)
10. Client và video
11. Câu hỏi cho chủ dự án
12. Plan G1–G5
13. Phụ thuộc lõi, tài nguyên, tệp dùng chung

## 0. Tóm tắt

- Hình Dealer và kết quả mượn từ upstream (worker ghi `game.live_round`, `result_raw` = số mặt đỏ `0`–`4`); cược, tiền, ván là của ta qua
  lớp tiền Live chung (AK 73, RK 32). Làn **không** viết đường tiền: mọi cược đi qua `ILiveBetDesk`, lõi mở / khoá / quyết toán / huỷ-hoàn.
- Làn viết: (1) luật `XocDiaLiveRules : ILiveRules` ở `Games.XocDia/Live` — 6 cửa, dùng lại điều kiện thắng của họ (`Gates.Wins`); (2) khung
  dây 1950–1967 ở `Platform.Protocol/XocDia/Live`; (3) game `IDualGame` + người kể ở `Platform.GameHost/Games/XocDia/Live`; (4) hai dòng
  đăng ký (`LiveRulesCatalog`, `LiveGameCatalog`); (5) test, e2e client thật, hướng dẫn thử.
- Không công tắc mới, không dự án mới. Client: socket đã có từ get-bid (lõi); video chờ lõi C3a.2.
- **Chủ dự án chốt 2026-11-13 (§11; bản cuối "dùng của riêng ta", chung cho 305/306/323):** bàn hiện người chơi ta + khách bàn ảo của ta
  (không số Sunwin); hũ thật nổ đúng ván Sunwin nổ, số hũ của Sunwin, chia TRỌN cho người thật + khách ảo của bàn ta theo cược ở cửa nổ (phần
  khách ảo chỉ hiện); tip trừ ví thật, tiền về server; chat của ta + bot chat ảo (không chép chat Sunwin). Tiền, feed hũ, kho chat là của lõi
  (`live-core-3`, `live-core-4` — §13); làn làm luật, bàn ảo, khung.

## 1. Phạm vi và ranh giới

| Trong làn | Ngoài làn (của ai) |
|---|---|
| `Games.XocDia/Live/**` (mới) | Họ `Games.XocDia` hiện có (14, 9): chỉ ĐỌC `Gates.Wins` — không sửa |
| `Platform.Protocol/XocDia/Live/**` (mới) | Lõi `Platform.Core/Live/**`, `Platform.Infrastructure/Games/Live/**`, `Platform.GameHost/Games/Live/**` (trừ một dòng mỗi catalog) |
| `Platform.GameHost/Games/XocDia/Live/**` (mới) | `Games/XocDia/{TuLinh,Classic}` và tệp chung của họ (đang chạy prod) — không sửa |
| Test của làn, `e2e/xocdialive-*.mjs`, docs của làn | `backend/tools/live-monitor`, `deploy/live-monitor` (phiên game-live) |
| — | Làn 4 (`game/live-c5xocdia`, 321/329) ở `XocDia/C5Live`, `XocDia/C5Jackpot`: không chạm |

Kết quả từ Dealer: không RNG, không người lái ván kiểu RNG, không cần gạt kết quả (D2 của lõi).

## 2. Bằng chứng đã kiểm

- **Client** (`HOP-DONG-XOC-DIA-LIVE.md` §2–§3): 10 lệnh gửi, 16 loại khung nhận, mỗi ô có `file:dòng`.
- **Khung thật của upstream** — bản bắt của tool cũ (`…/SunwinGateway/capture/ws-messages.jsonl`, 2026-04 → 05, 575 khung `ws-xocdia-ls`,
  bộ quét che token / chữ ký / tên): `result_raw` "3" đi cùng `betTypeResult` "ODD,RED_X3", "2" cùng "EVEN" ⇒ **số mặt ĐỎ**; `odds` không đổi
  qua 11 mẫu (Chẵn/Lẻ 0.98, X3 2.91, X4 14.4); `htr` 200 dòng cũ → mới; 1957 mỗi giây, `uC` = Σ người cược từng cửa; 1955 đếm theo `timeBet`.
- **Dashboard** (2026-11-12 16:37 UTC): 306 sống, `result_raw` một chữ số, `timeBet` 30, ván ~55 s.
- **Phiên game-live** xác nhận từ mã feed: `SunwinResultParser.cs:58-67` đọc "0".."4" là số đỏ; feed bỏ 1957 / 1967 (`SunwinFeedClient.cs:349`).
- 🔴 **Bảng trả upstream ≠ nhãn trên nút:** nút ghi "1:16", "1:4"; ảnh hướng dẫn ghi "x2 / x4 / x16"; server upstream gửi `odds` ăn ròng
  0.98 / 2.91 / 14.4 (= trả gồm vốn 1,98 / 3,91 / 15,4). Chọn bảng nào là Q1.

## 3. Luật thuần `XocDiaLiveRules` (G1)

**Tệp:** `backend/src/Games.XocDia/Live/XocDiaLiveRules.cs` (+ `XocDiaLiveGate.cs`), namespace `Games.XocDia.Live`. Chỉ tham chiếu
`Platform.Core` (đã có trong `Games.XocDia.csproj`). Đăng ký: `[306] = new Games.XocDia.Live.XocDiaLiveRules(),` trong `LiveRulesCatalog`.

| Thành phần | Giá trị |
|---|---|
| `GameId` | 306 |
| `Gates` | `XocDiaLiveGate`: 1 `EVEN` · 2 `ODD` · 3 `RED_X4` · 4 `WHITE_X4` · 5 `RED_X3` · 6 `WHITE_X3` (số lưu trong `live_bet.gate`; tên trên dây bất di bất dịch, ánh xạ hai chiều một chỗ) |
| `Returns(raw)` | `raw` phải đúng MỘT ký tự `0`–`4` (không khoảng trắng, không dấu, không "03", không chữ số Unicode khác) — còn lại `null` ⇒ lõi hoàn ván. `reds` = giá trị; `whiteCount = 4 − reds`; cửa thắng theo **`Games.XocDia.Gates.Wins`** của họ (EVEN→`Even`, ODD→`Odd`, RED_X4→`FourRed`, WHITE_X4→`FourWhite`, RED_X3→`ThreeRed`, WHITE_X3→`ThreeWhite`); thắng ⇒ bps của bảng trả, thua ⇒ 0; đủ 6 cửa |
| Bảng trả (Q1, đề xuất A) | Chẵn/Lẻ **19 800** · 3 Đỏ/3 Trắng **39 100** · 4 Đỏ/4 Trắng **154 000** bps (gồm vốn) — riêng của bản, KHÔNG dùng `Games.XocDia.Paytable` (đó là 19 800 / 39 600 / 158 400 và có Sấp Đôi) |
| `Limits` (Q2) | `LeastBet` 1 000 (phỉnh nhỏ nhất, `VC:251`), `StakeUnit` 1 000 (mọi phỉnh và ×2 đều chia hết), `MostPerGate` = `MostPerRound` = 500 000 000 000 000 (đề xuất A: "không trần thực tế" như họ Xóc Đĩa — chọn để Σ tiền về của mọi dạng kết quả ≤ 2⁵³ − 1: 15,4 × 5·10¹⁴ ≈ 7,7·10¹⁵) |
| `ExclusiveGates` (Q3, chủ chốt) | `[]` từ 2026-12-03: một người được cược cả Chẵn lẫn Lẻ trong một ván (bản 13/11 là `[[EVEN, ODD]]`, lõi từ chối `ExclusiveGate`) |
| `RakeBp` | 0 (chủ dự án chốt 2026-11-12) |
| `GateWords` | "Chẵn", "Lẻ", "4 Đỏ", "4 Trắng", "3 Đỏ", "3 Trắng" (`VC:981`) |
| `ResultWords(raw)` | đúng chữ lịch sử của client: "Chẵn/4 Trắng", "Lẻ/3 Trắng", "Chẵn/Sấp Đôi", "Lẻ/3 Đỏ", "Chẵn/4 Đỏ" (`VC:973-976`, bỏ dấu cách thừa trước "Sấp Đôi"); dạng lạ ⇒ chuỗi nguyên văn |

RTP từng cửa trên 16 cách sắp đều nhau (1, 4, 6, 4, 1) — bảng A (đã duyệt): Chẵn/Lẻ 99 %, X3 97,75 %, X4 96,25 %. Phế 0. Hũ không nằm
trong `Returns` (§9.1).

**Luật hũ (thuần, cùng thư mục — `XocDiaLiveJackpotRule`):** chuỗi máy slot `jackpot_raw` là 4 xúc xắc cách `,` (bắt gói: "5,3,2,1",
"3,4,3,4"). Nổ khi đúng 4 số `1`–`6` bằng nhau; mặt → cửa theo hình xúc xắc trên nút cược (prefab: `chan_bet` `Ig_bet_chan` 6,
`le_bet` `Ig_bet_le` 1, `4_do` `Ig_bet_2` 2, `3_trang` `Ig_bet_3` 3, `4_trang` `Ig_bet_4` 4, `3_do` `Ig_bet_5` 5; ảnh hướng dẫn trùng):
1 `ODD` · 2 `RED_X4` · 3 `WHITE_X3` · 4 `WHITE_X4` · 5 `RED_X3` · 6 `EVEN`. Chuỗi lạ ⇒ không nổ (không bao giờ đoán). Test hết 6⁴ = 1 296
bộ + dạng lạ. Cắm vào giao diện lõi khi lõi có (§13).

## 4. Khung dây (G2a)

**Tệp:** `backend/src/Platform.Protocol/XocDia/Live/XocDiaLiveWire.cs` (mã lệnh, tên ô, tên cửa — hằng tường minh) và `XocDiaLiveFrames.cs`
(dựng `JsonObject` thuần, kiểu `SunRongFrames`). Không chính sách đặt tên tự động. Mỗi khung chỉ mang **ô client đọc** (+ `gid` do
`DualFrames.Extension` thêm như mọi game Dual); các ô thêm của upstream (`odds`, `status`, `roundId`…) không gửi vì client không đọc.

| Khung | Dựng từ |
|---|---|
| 1950 | ván Dealer mới nhất, ván ta, tổng theo cửa + số người (§9.2: người ta + khách ảo), cược của người nhận (`StandingAsync`), `view.Results` (200 dòng, lõi lo "không bao giờ đúng 100"; đảo thành cũ → mới, không cắt), số hũ Sunwin (§9.1), §6 |
| 1955 | ván ta vừa mở trên phiên Dealer mới, số hũ Sunwin |
| 1956 | kết quả Dealer + `betTypeResult` từ luật (cửa có bps > 10 000 — Chẵn/Lẻ không bao giờ hoà vốn nên "thắng" = "trả > vốn"), `wns` CHỈ dòng của người nhận; ván nổ: `totalBetJackpotAmount` > 0 + `Jws` CHỈ dòng của người nhận (§9.1) |
| 1952 | `Stakes` (đủ 6 cửa, 0 cho cửa chưa cược — client gán) + số dư |
| 1957 | tổng theo cửa (đủ 6) + số người (§9.2), tối đa 1 lần / giây; `bs[].uC` không gửi (client không đọc khi có `uC` ngoài) |
| 1954, 1958, 1959, 1960, 1961, 1963, 1964, 1967, lỗi 1 | §8, §9 |

Số tiền trên dây: số nguyên ≤ 2⁵³ − 1 (CLAUDE.md quy tắc 13), như lõi đã giữ.

## 5. Host: game, lệnh, người kể (G2b)

**Tệp** (`backend/src/Platform.GameHost/Games/XocDia/Live/`):

| Tệp | Vai trò |
|---|---|
| `XocDiaLiveGame.cs` | `IDualGame`: `GameId` 306, `Plugins` [`ShakeDiskLivestreamPlugin`], `Commands` (10 lệnh §2 của hợp đồng). Một dòng trong `LiveGameCatalog`: `services => services.AddSingleton<IDualGame, XocDia.Live.XocDiaLiveGame>().AddHostedService<XocDia.Live.XocDiaLiveNarrator>()` (`HUONG-DAN-VIET-GAME-LIVE.md` §2.2) |
| `XocDiaLiveCommands.cs` | handler từng lệnh (đọc thân, gọi bàn cược / kho đọc, trả khung) |
| `XocDiaLiveNarrator.cs` | **một người kể mỗi host** (`BackgroundService`): chờ `ILiveBetDesk.WaitForChangeAsync(306, …)`, so với điều đã kể, dựng khung chung (1955, 1957, 1956 phần bàn, 1967) mã hoá một lần mỗi bộ mã |
| `XocDiaLiveWatcher.cs` | `IZoneWatch` mỗi socket đã `1950` (khuôn `SunRongWatcher`): nhận khung chung + khung riêng của người đó (1956 `wns`, 1952 sau "không rõ", 1964 hoàn tiền); bỏ ở `1951` hoặc khi socket đóng |
| `XocDiaLiveStory.cs` | **luật thuần của việc kể**: (điều đã kể, `LiveTableView`, bây giờ) ⇒ việc phải kể. Không I/O — test hết các nhánh mà không cần host |

**Luật kể** (`XocDiaLiveStory`, mỗi lần phiên bản bàn đổi hoặc mỗi giây):

| Thấy | Kể |
|---|---|
| Phiên Dealer mới N (pha 1) và ván ta trên N đang mở | `1955` (đếm ngược §6) |
| Phiên Dealer mới N mà ván ta chưa có sau **2 s** (driver quét 1 s + bàn đọc 0,5 s), hoặc lõi không mở (ván thấy muộn, `LeastWindow`) | `1955` với `timeBetCountdown` 0 (nhãn phiên, Dealer đổi; client tự chặn cược). Ván ta mở muộn sau đó ⇒ `1955` lại với đếm ngược thật |
| Ván ta mở, tổng / số người đổi | `1957`, tối đa 1 lần / giây |
| Ván ta đã quyết toán (3) | `1956`; người kể đọc mỗi NGƯỜI đang xem một lần: `StandingAsync` (stake, returned) + `BalanceReader` (số dư) ⇒ `wns` [`{uid, wm: returned, m}`] nếu người đó có cược, `[]` nếu không |
| Ván ta đã hoàn (4) — kết quả ghi trước giờ khoá / không đọc được / quá hạn / người vận hành | có kết quả Dealer ⇒ `1956` không tiền (cầu vẫn đi); người có cược ⇒ `1964` `{msg, m}` ("Phiên #N đã huỷ, hoàn tiền cược", Q10) |
| Ván ta đóng băng chờ hoàn (5) | chưa kể tiền; chờ 4 |
| Kết quả Dealer có mà ván ta chưa kết sau **15 s** (quyết toán đứng — đối soát `LivestreamGameKeepsItsSchedule` gọi tên) | `1956` không `wns`, ghi log; tiền tới qua refresh-money của sảnh ở `1955` kế (`VC:526`). Không bao giờ đoán `wm` |
| Phiên Dealer có kết quả mà không có ván ta | `1956` không tiền |
| Không phiên Dealer mới nào **3 phút** (feed chết, Q8 = A) | `1967` `{m: true}`; có phiên mới ⇒ `{m: false}` |
| Ván ta đã quyết toán và Sunwin nổ hũ ván đó (§9.1) | `1956` thêm `totalBetJackpotAmount` (> 0 ⇒ mọi socket chạy hoạt cảnh hũ) và `Jws` [`{uid, wM}`] của người nhận nếu có phần |
| Dòng chat mới (người ta, khách ảo) / dòng tip (§9.3–9.4) | `1958` cho mọi socket đang xem trên host: người kể nghe phòng chat của lõi (`ILivestreamChat.Listen(306)`) |

Chỉ kể điều DB đã giữ: `LiveTables` đọc DB, nên "đã quyết toán" nghĩa là đã COMMIT (CLAUDE.md quy tắc 19). Người kể không mở kết nối thứ
hai trong giao dịch nào; mọi lần đọc đi qua `DatabaseWork` có hạn (khuôn Sun Rồng). Không static mang trạng thái; thời gian qua
`TimeProvider`. Lệnh và người kể không bao giờ log URL hay vé.

## 6. Cửa sổ cược và đếm ngược

Lõi: ván ta khoá ở `closes_at = LEAST(bet_close_at, first_seen_at + time_bet) − CloseMargin` (3 s, đè được theo gid) và chép
`dealer_closes_at` lúc mở (`THIET-KE-LIVE.md` §5.3). Client đếm bằng số nguyên và tự chặn khi `đếm <= stopBetSecond` (`HOP-DONG` §5).

- `timeBetCountdown = max(0, ⌊dealer_closes_at − bây giờ⌋)` khi ván ta trên phiên đó đang mở, `0` khi không.
- `stopBetSecond = ⌈dealer_closes_at − closes_at⌉` (= 3 với cấu hình mặc định) — gửi ở `1950`.
- ⇒ Client chặn lúc `bây giờ + T − S ≤ D − (D − C) = C`: **không muộn hơn lúc lõi khoá**, sớm hơn tối đa 1 s; đồng hồ trên video (đếm
  về `D`) và đồng hồ client lệch < 1 s. Lệnh tới sau `C` (trễ mạng) bị lõi từ chối `RoundClosed` ⇒ "Ngưng đặt cược!" (chữ của chính
  client, `VC:898`).
- Đồng hồ: host và PostgreSQL chạy cùng một VPS (cùng đồng hồ nhân) ⇒ dùng `TimeProvider` của host. Q9: có thêm 1 s đệm không (câu chung
  với Tài Xỉu Live 305).

## 7. Vào bàn giữa ván, vào lại

`1950` dựng từ bàn lúc này (client gửi lại `1950` khi nối lại, quay về từ nền, mở lại game — `VC:474-476, 1234-1236`):

| Lúc | `sessionId` | `timeBetCountdown` | `bs` / `uC` | `b` |
|---|---|---|---|---|
| ván ta đang mở | phiên đó | còn lại (§6), có thể ≤ `stopBetSecond` | người ta + khách ảo (§9.2) | cược của người nhận (`StandingAsync`) |
| ván ta đã khoá, chờ kết quả | phiên đó | 0 | người ta + khách ảo | cược của người nhận |
| đã có kết quả, chưa phiên mới | phiên đó | 0 | người ta + khách ảo | cược của người nhận (client hiện lại cược ván vừa xong như upstream giữ) |
| không ván ta trên phiên Dealer mới nhất | phiên Dealer | 0 | Sunwin | `[]` |

Luôn kèm `htr` (`view.Results`: lõi giữ 200, đảo thành cũ → mới — client chỉ vẽ 50 ô), `dealerName`, `startTime` (giờ mở ván Dealer
`view.Table.Dealer.OpensAt` của upstream, ms; upstream không nói ⇒ giờ mở ván ta — không bao giờ `null`, `new Date(null)` vẽ năm 1970), `coins` (13 giá trị client đang hiện, `VC:251`), `stopBetSecond`, `jackpotAmount` (số hũ Sunwin, §9.1), `maintain` (công tắc đóng; Q8).

## 8. Trả lời lệnh cược

`1952 {b, eid, sid}` ⇒ một dòng; `1953 {bs:[{b, eid}], sid}` ⇒ nhiều dòng, nhận trọn hoặc từ chối trọn (lõi). Thân hỏng (thiếu ô, `b` không
nguyên dương, `eid` lạ, cửa trùng trong `1953`) ⇒ không gọi bàn cược. `sid` khác phiên của ván ta đang mở ⇒ không gọi bàn cược.

| Kết cục (`LiveDeskAnswer`, `HUONG-DAN-VIET-GAME-LIVE.md` §2.4) | Trả |
|---|---|
| `Taken` / `AlreadyTaken` | `1952 {bs: Stakes đủ 6 cửa, m: Balance}`; `Balance` null (lô đọc lại sau gửi lại) ⇒ đọc số dư (`BalanceReader`) rồi mới trả — không bao giờ thiếu `m` |
| `NoRound`, `RoundClosed`, `sid` lệch | lỗi `1 {mgs: "Ngưng đặt cược!"}` (`VC:898`) |
| `InsufficientFunds` | "Không đủ tiền để cược!" (`VC:898`) cho `1952`; "Số dư của bạn không đủ!" (`VC:931`) cho `1953` |
| `Malformed`, `UnknownGate`, `BelowLeast`, `NotAUnit`, thân hỏng | "Cược không hợp lệ" — đúng chuỗi client giấu (`VC:1044`); client không bao giờ gửi những lệnh đó |
| `OverGateLimit`, `OverRoundLimit` | "Vượt mức cược tối đa!" (Q10) |
| `ExclusiveGate` | "Không được cược cả Chẵn và Lẻ!" (Q3, Q10). Từ 2026-12-03 luật không còn cửa loại trừ nên câu này không bao giờ ra; giữ ánh xạ |
| `SessionEnded` | "Phiên đăng nhập đã kết thúc!" (Q10); vỏ của lõi đá socket |
| `Busy` | "Hệ thống bận, vui lòng thử lại!" (Q10) |
| `MayBeTaken` (không ai biết) | không nói gì lúc đó; người kể đọc lại vị thế của người đó sau 2 s và gửi `1952` sự thật (cược + số dư) cho các socket của họ. Không bao giờ nói "thua"/"bị từ chối", không tự gửi lại (CLAUDE.md quy tắc 10) |

`1954 {limit, skip}` ⇒ `ILiveBetDesk.ReadPlayerRoundsAsync(306, người, skip, limit, inPlayToo: false)` của lõi (`live-core-2`; `limit`
chặn vào 1..100, `skip` ≥ 0 trước khi gọi): chỉ ván đã kết, mới nhất trước. Ván đã quyết toán ⇒ `{sid: SessionId, et: FirstBetAt (ms),
bs: [{eid, b}] (Stakes > 0), wm: Net, gS: 1, rs: ResultRaw}`; ván đã hoàn ⇒ `wm: 0, gS: 2, rs: ""` (client hiện "(Đã Huỷ)", `BHI:56`);
`count` = `Count`. Ván đã nén P7b (> 30 ngày) không còn — đúng như lõi ghi.

## 9. Hũ, bàn ảo, tip, chat, bảo trì (chủ dự án chốt 2026-11-13)

Client không gửi gì về tiền của hũ (lệnh duy nhất là `1963` xin lịch sử; máy slot hũ chỉ ở cảnh của tài khoản Dealer, `HOP-DONG` §6). Mọi
đồng tiền của hũ và tip đi qua lõi (`live-core-3`, `live-core-4`); làn chỉ có luật thuần và khung.

### 9.1 Hũ thật theo Sunwin (G2d, lõi `live-core-4` — đã cắm 2026-11-13)

- **Nổ khi nào:** đúng ván Sunwin nổ — máy slot của ván (`jackpot_raw`, 4 xúc xắc "f,f,f,f") ra 4 mặt bằng nhau **VÀ cửa của mặt đó THẮNG
  ván** (bằng chứng prod 2026-11-13: ván 2586621 slot 3,3,3,3 kết quả 3 — 3 Trắng thua — `is_jackpot = f`, hũ không về mầm; ván 2586636 slot
  1,1,1,1 kết quả 1 — Lẻ thắng — `is_jackpot = t`, hũ về 10.000.000). Làn cài `ILiveJackpotRules.PoppedGates(resultRaw, jackpotRaw)` trên
  `XocDiaLiveRules` (`XocDiaLiveJackpotRule.PoppedGate(jackpotRaw, reds)`): MỘT cửa (mã cửa của `ILiveRules`, không phải mã mặt) khi 4 mặt trùng
  và cửa đó thắng; rỗng khi không trùng hoặc cửa đó thua; null khi kết quả hoặc chuỗi slot không phải của game. Lõi (`live-core-8`) còn đòi cờ
  `is_jackpot` của Sunwin cho mọi lần nổ; luật làn chỉ nói cửa nào. 🔴 **Đính chính:** câu cũ "cửa nổ THUA ván vẫn được chia" (lựa chọn của chủ
  khi chưa thấy ván nổ thật) không có ca nào với Sunwin — Sunwin không nổ trên cửa thua. Trước bản sửa chưa trả sai đồng nào (paid = 0).
- **Bao nhiêu:** số hũ ván Dealer mở ra như Sunwin nói (`LiveDealerRound.JackpotAmount`, 1955 của feed). Đồng hồ hũ ở `1950`/`1955`/`1964` là
  số đó; không biết ⇒ 0 (không bịa).
- **Chia (lõi):** TRỌN số hũ cho những ai ở cửa nổ của bàn ta — người thật và khách ảo đã hiện — theo cược, `JackpotShares.Split` (tổng các phần
  đúng bằng hũ; phần dư hoà thì người thật được). Cửa nổ luôn là cửa thắng ván (xem trên). Người thật nhận bằng xu trước quyết toán ván; khách ảo chỉ
  hiện. Làn KHÔNG viết tiền hũ, không xét phanh (`HUONG-DAN-VIET-GAME-LIVE.md` §2.11).
- **Cược khách lúc khoá:** bàn ảo là `ILiveShownStakes` (đăng ký trong dòng catalog). `AtClose(sessionId)` — gọi TRONG giao dịch khoá của lõi,
  chỉ đọc bộ nhớ dưới một khoá ngắn — trả mọi chip kế hoạch của ván (mọi chip xuống trước 90 % thời gian cược nên đều đã hiện lúc khoá), một
  dòng mỗi (khách, cửa). Bàn ảo tắt ⇒ rỗng (không bao giờ hiện khách; bật/tắt là cấu hình lúc khởi động, không tắt giữa ván). Host không có
  kế hoạch của ván (vừa khởi động, người kể chưa thấy ván mở) ⇒ null ⇒ lõi không trả ai lần nổ đó (Q-J6). Bàn nhớ kế hoạch của 4 ván mới nhất.
- **Khung:** `1956` của ván nổ được chia: `totalBetJackpotAmount` = tổng cược ở cửa nổ (người + khách, `pop.Staked`; > 0 ⇒ client chạy hoạt
  cảnh hũ ở mọi socket, `VC:577-592`), `Jws` chỉ dòng của chính người nhận `{uid, wM}` (phần ví của người đó, `Wallet` và `PersonId` khớp —
  khách trùng số không bao giờ thành phần của người). Không nổ, nổ mà không ai ở cửa nổ, ván hoàn, số hũ không biết, khách không biết… ⇒ `0`,
  `[]` (không hoạt cảnh). Đọc lần nổ lỗi ⇒ kết quả vẫn kể, không có hũ (ví đã đúng).
- **Lịch sử `1963` (chủ chọn (b) 2026-11-13: nổ thật Sunwin, xếp hạng có khách ảo; khuôn của 305):** `LiveJackpotStore.ReadSunwinPopsAsync(306,
  skip, 5, 25)` (lõi `live-core-7`: MỌI lần Sunwin nổ theo luật của bản, kể cả khi công tắc đóng / không ai cược; lấp các lần đã có trong gương)
  ⇒ `{sid, T: lúc DB ghi kết quả (ms), jackpotValue: số hũ (0 khi không biết), jackpotResult: jackpot_raw, wns: [{wm, dn, bA}]}`, `count` = tổng.
  Người được chia (phần > 0), phần lớn trước, tối đa 25: có ván ta (`Ours`) ⇒ ĐÚNG suất lõi đã ghi (bị phanh / không ai ⇒ rỗng, không bù khách);
  không có ván ta ⇒ khách ảo tất định của chính phiên đó (đám đông lúc `OpensAt`, không có thì 58 s trước kết quả; kế hoạch bàn ảo của phiên),
  những khách có cược ở cửa nổ, chia số hũ bằng `JackpotShares.Split` của lõi — chỉ hiển thị, không DB, không sổ cái. Số hũ không biết ⇒ không chia.
- Thử: `LiveFakeFeed.OpenAsync(gid, sid, bet, new LiveFakeJackpot(amount, raw), ct)` rồi `RevealAsync(gid, sid, result, jackpot, ct)`. Dữ liệu
  Sunwin thật chỉ vào DB sau bước lật Sunwin sang worker.

### 9.2 Bàn ảo của ta (khách ảo, không ví)

- Client 306 không có ghế: chỉ hiện tổng từng cửa (`bs[].v`) và số người (`uC`). Bàn ảo vì vậy chỉ là **đám đông khách có tên** (tên đám
  đông của ta, `CrowdNames`), mỗi khách cược vài phỉnh trong thời gian cược — một trong Chẵn/Lẻ (như luật cấm cả hai), có khi thêm một cửa
  phụ — tiền theo dải của đám đông các game khác, số khách theo độ đầy phòng trong ngày (`BotAudience`).
- **`XocDiaLiveVirtualPlan` thuần:** cùng (số ván Dealer, cửa sổ cược, độ đầy, danh sách tên) ⇒ cùng khách, cùng cược, cùng thời điểm, trên
  mọi host (khuôn `XocDiaVirtualPlan` / `SicboVirtualPlan`: hạt giống từ số ván + muối của bản; không đồng hồ, không DB, không sổ cái).
  Không nhận kết quả; mọi cược trước giờ khoá của ta.
- Hiện: `bs[].v` = tổng người thật ta + tổng khách ảo đã hiện; `uC` = `view.Table.Players` + số khách đã cược.
- Lúc khoá: cược khách ảo đã hiện theo cửa (và theo khách, để lịch sử hũ có tên) được đưa cho lõi lưu (`live-core-4`) — mẫu số chia hũ là đúng
  thứ người chơi đã thấy.
- **Số mới (lead chọn (A) 2026-11-13, theo ý chủ "bot đông hơn Sunwin" của 305, bằng số của chính 306):** Guests 700 lúc cao điểm, ở trọn
  stint (không StayMinutes; ~0,047 kho tên — tổng mọi game cùng 305-2 ~0,484 ≤ 0,5); BetChance 0,9 (`uC` vẫn là người đã cược, như Sunwin);
  cách chơi 79 · 10 · 11 (chỉ Chẵn/Lẻ · thêm một cửa xa · chỉ cửa xa); phỉnh 1K 14 · 5K 22 · 10K 26 · 50K 20 · 100K 10 · 500K 5 · 1M 2 · 5M 1
  (trung bình ~119 nghìn một phỉnh ⇒ ~200 nghìn một người cược). Ước tính ~280 người cược lúc 04:00, ~600 lúc 21:30; Sunwin 306 (bản bắt cũ,
  13 ván): 24–256 người cược cuối ván, Chẵn+Lẻ ~85 % tiền, ván giữa ~26 triệu. Các số cũ dưới đây đã thay.
- **Số cũ (G2d, đã thay):** `Crowd__Uses__306__Guests__Size` 60 lúc cao điểm, `BotAudience` 306 = 100 (trang không
  ghế, như 323 / Aviator); mỗi khách cược với xác suất 0,6; cách chơi: một phía Chẵn/Lẻ (60) · một phía + một cửa xa (25) · một cửa xa (15);
  cửa xa 3 Đỏ / 3 Trắng 30 mỗi bên, 4 Đỏ / 4 Trắng 20; phỉnh 1 K–10 M theo trọng số nghiêng về phỉnh nhỏ, 1–3 lần bấm; mọi chip trước 90 %
  thời gian cược. Công tắc `XocDia:Live:Bots:Enabled` (compose: bật; không có ván ta thì không hiện gì).

### 9.3 Tip (G2c, lõi `live-core-3`)

- `1961 {m, sid}` (`XocDiaLiveStreamNetworkHandler.ts:124-133`) ⇒ `XocDiaLiveTipCommand`: `m` phải là một quà của trang
  (`XocDiaLiveWire.Tips`: 1 000 · 5 000 · 10 000 · 50 000 · 100 000 · 500 000 · 1 000 000 · 10 000 000 — `PF` `tipAmount`; nút "Tip Dealer
  10k" của sảnh gửi 10 000, `VC:1075-1080`), rồi `ILiveBetDesk.TipAsync(306, session, m)`: MỘT giao dịch sổ cái của lõi (ví chính −m, AK 74
  +m, RK 33), dòng tip của phòng chat ghi trong cùng giao dịch. `sid` không dùng (lõi gắn tip vào ván Dealer bàn đang đọc).
- **Trả lời** chỉ sau COMMIT: `Taken` ⇒ `1961 {m, ba, dn}` (client: "Bạn Đã Tip `dn` `m`", số dư `ba`, `VC:1029-1035`), `dn` = tên Dealer
  của bàn (không có ⇒ "Dealer"). `Refused`: ví thiếu ⇒ "Số dư của bạn không đủ!" (`VC:935`), login hết ⇒ "Phiên đăng nhập đã kết thúc!",
  công tắc đóng ⇒ "Trò chơi đang bảo trì!", sai dạng ⇒ "Cược không hợp lệ" (client giấu, `VC:1044`). `Busy` ⇒ "Hệ thống bận…".
  `Unknown` ⇒ **không nói gì** (quy tắc 10: không "thất bại", không tip lại; số dư thật tới ở lần làm mới tiền kế của trang).
- Mức lạ (client không bao giờ gửi) ⇒ "Cược không hợp lệ", không gọi lõi. Ngân sách: 3 tip rồi 1 tip / giây mỗi người; lõi chỉ nhận một tip
  bay mỗi người (thêm ⇒ `Busy`).
- Tip xong ⇒ dòng `1958 {t: "TIP", dn: người tip, mgs: "", tA: m, dN: Dealer}` tới cả phòng, người tip cũng nhận (`CC:123-131`: trang chỉ
  vẽ dòng có `mgs` ≠ undefined ⇒ `mgs` luôn có, `""`).

### 9.4 Chat (G2c, lõi `live-core-3`)

- **Phòng:** dòng catalog đăng ký `new LivestreamChatRoom(306, null, new LivestreamChatRules(20 000, 150))` (`XocDiaLiveGame.ChatRoom`):
  số dư tối thiểu 20 000 như trang (`c.gold < 2e4` thì chặn, `CC:166`), dài nhất 150 (ô `input_chat` maxLength 150 của `PF`). Bảng
  `game.live_chat` của lõi (V386) — KHÔNG dùng `game.xocdia_chat` của Xóc Đĩa thường.
- **`1958 {mgs}`** ⇒ `ILivestreamChat.SayAsync(306, session, mgs)` (lõi: cắt khoảng trắng, 3 dòng rồi 1 dòng / 2 s mỗi người, số dư đọc từ
  sổ cái). Nhận ⇒ không trả lời: dòng quay về MỌI socket qua người nghe, người gửi cũng thế (trang không tự vẽ dòng của mình). Từ chối ⇒ lời
  của game: dài quá "Tin nhắn quá dài!", nhanh quá "Bạn không thể spam chat", số dư thấp "Số dư của bạn phải trên 20.000 để có thể chat" (chữ
  của trang, `CC:166`), DB lỗi "Hệ thống bận…", không phòng "Chat đang tạm khoá!"; dòng rỗng ⇒ im.
- **Dòng mới:** người kể `Listen(306, …)` ⇒ `1958 {t: "CHAT", dn, mgs, tA: 0}` (người ta, khách ảo) hoặc dòng TIP §9.3, cho mọi socket đang
  xem trên host. Socket tụt lại (hàng khung đầy) có thể lỡ một dòng — `1959` vẫn có nó.
- **🔴 RichText:** `XDLiveStreamChatItem.ts:116, 121` dựng chuỗi RichText từ tên và câu, không thoát ký tự ⇒ `XocDiaLiveFrames.Plain` đổi
  `<` `>` thành `‹` `›` ở `dn`, `mgs`, `dN` (và tên trong xếp hạng) — không ai tô màu / chèn thẻ vào dòng người khác (cách của làn Tài Xỉu Live).
- **`1959`** ⇒ `RecentAsync(306)`: 50 dòng gần nhất (DB + dòng khách ảo trong bộ nhớ host), cũ → mới; DB lỗi ⇒ phần bộ nhớ host.
- **Bot chat ảo như người (`XocDiaLiveBotChatter` + `XocDiaLiveChatComposer`; đại tu chủ dự án 2026-11-16):** khách ảo của bàn (§9.2) —
  - gọi cửa vừa được hiện cược (chỉ cửa khách đó có, chỉ khi ván còn nhận cược); phản ứng thắng / thua sau `1956`;
  - **đọc cầu THẬT** (`XocDiaLiveCau.From(view.Results)`, cầu newest-first): chỉ nói "bệt {chẵn/lẻ}", "theo cầu", "bẻ cầu", "cầu 1-1",
    "4 đỏ / 4 trắng mấy ván liền" khi cầu thật bệt / nhảy / chuỗi — KHÔNG còn "cầu bệt rồi" ngẫu nhiên trong rổ vu vơ;
  - **câu vu vơ theo giờ Việt Nam** (buổi lấy từ lõi `live-shared-1` qua `ILiveChatClock.NowPart()` → `DayPart` 5 buổi; biên giờ ở một chỗ
    `BusinessCalendar.TimeZone`): câu đêm ("khuya", "tối nay") chỉ ra buổi tối / đêm; câu sáng · trưa · chiều đúng buổi;
  - **nói với dealer, chỉ xưng "em" / "chị"** (chủ dự án 2026-11-16, chỉnh lại ở vòng 3 sau khi thử prod; `XocDiaLiveChatComposer.Dealer`):
    ~1/5 câu vu vơ là câu nói với dealer, "em …" 65 %, "chị …" 35 % — **KHÔNG BAO GIỜ có chữ "dealer"** trong câu của bot. Người kể đưa
    `view.Table.Dealer.DealerName` vào `Look`; tên chỉ được nói khi là **tên người** (`IsPersonName`: chỉ chữ cái + dấu + khoảng trắng, ≥ 2
    chữ, không chứa "dealer", không chữ số) ⇒ "em {tên} lắc mạnh tay", "chị {tên} cho chẵn đi"…; nhãn chung ("Dealer", "Dealer 05"), không
    tên, tên có `<` `>`, hoặc câu quá 60 ký tự ⇒ câu không tên ("em ơi mở bát đi", "chị cho chẵn"…). Câu xin cửa là lời xin, không phải lời
    nói về cầu;
  - **không rep nhau** (vòng 3: người thật ở bàn này không "@tên" nhau): bỏ hẳn `LiveBanter.ReplyAfter` ở 306, không bot nào đáp bot nào;
  - **tip dealer dày + spam** (chủ dự án 2026-11-16, tăng ở vòng 3; `ILivestreamChat.TellTip`): lịch tip RIÊNG, KHÔNG ăn trần `ChatPerMinute`
    (tip là khung TIP, không phải dòng chat) — một lượt tip trung bình mỗi `XocDia:Live:Bots:TipEverySeconds` (mặc định 15 s, dao động
    0,8–1,2× ⇒ 12–18 s; chỉnh được, KHÔNG phải công tắc game). Lượt thường: một quà theo tỉ trọng `TipGifts` 1 000 ~60 % · 5 000 ~28 % ·
    10 000 ~10 % · 50 000 / 100 000 ~1 % mỗi mức (bỏ 500 000). ~30 % lượt là **tràng spam**: một khách, CÙNG một quà nhỏ (1 000; 25 % là
    5 000), 3–8 lần, cách nhau 0,5–2 s; khách rời giữa tràng thì thôi. Không có trần tip/phút riêng — chỉ lịch: ≈ 60 / TipEverySeconds ×
    2,35 ≈ 9 tip / phút / host ở mặc định. Mỗi tip hiện đúng dòng TIP (`1958 t "TIP"`), KHÔNG xu nào đi, KHÔNG dòng `game.live_chat`,
    KHÔNG `game.live_tip`, KHÔNG sổ cái;
  - **tiếng lóng mạnh** (chủ duyệt, sandbox) cưỡi `BotPersonas.SlangChance` (cá mập 65 % · khá 40 % · thường 20 %);
  - **nhịp**: dồn phản ứng quanh kết quả, giãn câu vu vơ khi đang nhận cược; trần `XocDia:Live:Bots:ChatPerMinute` (mặc định 20 / phút /
    host, dồn tối đa 5). Nói qua `ILivestreamChat.Tell` — mỗi host nói với người chơi của nó, không ghi DB; nói cả khi chưa ai xem, không nói
    khi bảo trì. Công tắc `XocDia:Live:Bots:ChatEnabled`.
- **Tên / avatar header (cmd 100):** do `SocketSession` của lõi gửi sau `[1,true]` cho socket trang Live (`_speaksLivestream`: 305/306 Cocos),
  test lõi `SocketProtocolTests.Live` đã khoá — làn 306 chỉ cần KHÔNG đè (không có khung cạnh tranh), kiểm hình ảnh sau deploy.
- **Không chép chat Sunwin** (chủ chốt bản cuối 2026-11-13).
- **Lỗi gốc của client — vá client #36 (`VA-CLIENT.md`, nhánh client `live-xocdia/client` `a95c172b`, chưa phát hành):** khung chat chỉ vẽ dòng mới sau khi đã vẽ một lịch sử — `onFetchChatBox` bỏ qua `loadChatHistory` khi lịch sử rỗng (`XDLiveStreamChatController.ts:119`), nên `is_loaded_history` không bao giờ bật (`XDLiveStreamChatView.ts:105, 111`) và mọi dòng mới nằm lại trong `chatArray`, không hiện, tới khi tải lại trang có lịch sử. Sunwin không bao giờ rỗng (31 dòng); phòng của ta rỗng được (ngày đầu, sau deploy khi chưa ai nói). e2e chứng minh: lịch sử rỗng lúc vào ⇒ trang ĐỌC đủ dòng TIP và CHAT nhưng vẽ 0. Đỡ phía server: bot chat bật thì lịch sử hầu như luôn có dòng (khách nói 6–12 s một lần, cả khi chưa ai xem). Vá #36: bỏ điều kiện `this.chatArray.length > 0 &&` ở dòng 119 (gọi `loadChatHistory([])` cũng bật `is_chat_layout_dirty` ⇒ lần vẽ kế bật `is_loaded_history`); e2e phòng rỗng: bản cũ ĐỎ, bản vá XANH 23/23.

### 9.5 Xếp hạng, bảo trì

- `1960 {t: "TIP"}` ⇒ `ReadTopTippersAsync(306, 10)`: top người tip của ngày nghiệp vụ hôm nay (giờ Việt Nam, tài khoản thử không vào)
  ⇒ `{t: "TIP", d: [{r, dN, m}]}` (`r004/XocDiaLiveStreamTipRankView.ts:36-47`); DB lỗi ⇒ rỗng.
- `1960 {t: "BET"}` (chủ thấy thiếu ở 305, 13/11; khuôn của làn 305, cùng dải tiền chủ duyệt) ⇒ top thắng của ngày: người thật từ
  `ReadTopWinnersAsync(306, 10)` (lõi `live-core-6`: Σ tiền về − tiền cược các ván đã quyết toán + suất hũ, chỉ người dương, bỏ tài khoản thử
  và đám đông) xếp chung với **người đua ảo** `XocDiaLiveVirtualTop` (khuôn Sun Rồng / Aviator: 20 tên công dụng `Racers` của 306 trong
  ngày, không bao giờ là khách bàn ảo; người dẫn đầu cuối ngày 200–800 triệu, tiền tăng theo phần ngày đã qua có trọng số độ đầy phòng, lắc
  ±3 % theo phút, tròn nghìn) theo tiền giảm dần, bằng tiền thì id nhỏ trước, lấy 10 dòng (`r004/XocDiaLiveStreamBetRankItemView.ts:37-40`,
  prefab 10 dòng). Câu trả lời giữ 10 s mỗi host; DB lỗi / quá ngân sách ⇒ lần đọc trước. 🔴 Số của người đua chỉ hiện trong câu trả lời này
  — không chat, không lịch sử, không DB; người thật giữ đúng số thật. Công tắc `XocDia:Live:Bots:VirtualTopEnabled` (chỉ khi bàn ảo bật;
  compose: bật) + `Crowd__Uses__306__Racers__Size` 20.
- Bảo trì: công tắc 306 đóng (hoặc đọc công tắc lỗi — phanh hỏng thì đóng) ⇒ `1950` mang `maintain: true` (khuôn `SunRongSubscribeCommand`:
  vẫn trả bàn, kèm báo bảo trì; `SunRongCommands.cs:99-138`); feed chết 3 phút ⇒ `1967 {m: true}` (Q8 = A). `VC:943-946, 1137-1138`.

## 10. Client và video

- **Socket:** get-bid `xd_livestream_ws_url` (lõi đã thêm) thắng `endpoints.json` `ws_xd_live` (để `""` — dự phòng). `api100` đã là
  `/api100`. Không REST nào khác (`xd_livestream_domain` không ai gọi). ⇒ socket không cần vá; chat cần vá #36 (§9.4); G3 chứng minh bằng client thật cục
  bộ. Nếu lộ lỗi của bản dịch ngược ⇒ vá ở nhánh `live-xocdia/client` (cắt từ `origin/main` `b5178747`), số vá lead cấp (từ #35), ghi
  `VA-CLIENT.md`.
- **Video (lõi C3a.2):** client gọi `auth-stream {gameId: 306, platformId}` rồi nạp `internal/livestream_page/xocdialive_withautoplay_213_017d.html`
  (và `…_nosound_…`) — trang và vé là của lõi (Q12 lõi). Khi C3a.2 có: G3b chứng minh Dealer 306 phát trong client thật trên tên miền ta
  (ảnh chụp + `setDealerName` tới trang). Tới lúc đó game chạy không video (vé 404 ⇒ `authenLiveStream` không gọi lại).

## 11. Quyết định của chủ dự án (2026-11-13)

| # | Câu hỏi | Chốt |
|---|---|---|
| Q1 | Bảng trả (gồm vốn) | **Theo `odds` upstream**: Chẵn/Lẻ ×1,98 · 3 Đỏ/3 Trắng ×3,91 · 4 Đỏ/4 Trắng ×15,4 (19 800 / 39 100 / 154 000 bps) |
| Q2 | Trần cược | Ít nhất 1 000, bước 1 000; trần 500 000 tỷ mỗi cửa và mỗi ván |
| Q3 | Chẵn + Lẻ cùng ván | **ĐƯỢC** (chủ đổi 2026-12-03). Trước đó, từ 13/11: **CẤM** (chỉnh sửa của chủ), "Không được cược cả Chẵn và Lẻ!" |
| Q4 | Số người / tổng cược trên bàn | **Người chơi ta + khách bàn ảo của ta** (bản cuối "dùng của riêng ta", chung 305/306/323; §9.2) — không số Sunwin |
| Q5 | Hũ | **Hũ thật theo Sunwin** (§9.1): nổ đúng ván Sunwin nổ, số hũ của Sunwin, chia TRỌN cho người thật + khách ảo của bàn ta theo cược ở cửa nổ (phần khách ảo chỉ hiện) — thay D7 của lõi cho 306. Đính chính 13/11 (prod): Sunwin chỉ nổ khi cửa của mặt slot THẮNG ván, nên "cửa nổ thua vẫn được chia" không có ca nào (§9.1) |
| Q6 | Chat | **Chat của ta + bot chat ảo** (§9.4); không chép chat Sunwin |
| Q7 | Tip | **Tip có tiền thật**, tiền về server (chỉnh sửa của chủ, §9.3) — thay Q6 của lõi cho 306 |
| Q8 | Ảnh bảo trì khi feed chết | Bật khi 3 phút không có phiên Dealer mới, tắt khi có |
| Q9 | Đệm đếm ngược | Không thêm (⌊⌋ / ⌈⌉ của §6) |
| Q10 | Chữ mới | Duyệt: "Vượt mức cược tối đa!", "Phiên đăng nhập đã kết thúc!", "Hệ thống bận, vui lòng thử lại!", "Phiên #N đã huỷ, hoàn tiền cược", "(Đã Huỷ)" |

Giữ nguyên: phế 0; xếp hạng cược rỗng (Q8 lõi); xếp hạng tip theo top tip của lõi (`live-core-3`, §9.5).

## 12. Plan G1–G5

Mỗi bước: kiểm bằng hiện vật + đột biến (chỉ ở chốt mới, tổng ≤ ~12). Test chỉ lớp của làn, tuần tự (`-parallel none`), luôn đòi
`Total > 0`; PG thật cổng 55433 qua `ConnectionStrings__PlatformTest`. Xong mỗi bước: `NHAT-KY.md`, thuật ngữ `CLAUDE.md`, commit, đẩy
`origin game/live-xocdia`.

| Bước | Việc | Kiểm bằng hiện vật | Đột biến (phải ĐỎ) |
|---|---|---|---|
| G1 | `XocDiaLiveGate`, `XocDiaLiveRules`, `XocDiaLiveJackpotRule` + dòng `LiveRulesCatalog` | `Games.XocDia.Tests/Live/XocDiaLiveRulesTests`: bảng 5 kết quả × 6 cửa đúng từng bps; mọi dạng lạ ⇒ null (`""`, `" 3"`, `"3 "`, `"5"`, `"-1"`, `"03"`, `"３"`, `"a"`, `"34"`); 6 cửa khác nhau trong 1..999, ánh xạ tên ↔ số hai chiều; mọi cửa có giá trị; `ExclusiveGates` = [[EVEN, ODD]] và `LiveBetAdmission` từ chối Chẵn rồi Lẻ (cùng lệnh và lệnh sau); `Limits.AreSound`; RTP từng cửa trên 16 cách sắp = số tính tay; tiền về tối đa ở `MostPerRound` ≤ 2⁵³ − 1; `LiveSettlement.TrySettle` tổng 0; chữ đủ. `XocDiaLiveJackpotRuleTests`: cả 1 296 bộ 4 xúc xắc (đúng 6 bộ nổ, đúng cửa theo mặt) + dạng lạ ⇒ không nổ. `GameRulesPurityTests` / `DependencyRulesTests` xanh | RED_X3 thắng ở `1` ⇒ đỏ; đổi chẵn/lẻ ⇒ đỏ; nhận `"5"` ⇒ đỏ; 39 100 → 39 600 ⇒ đỏ; bỏ một cửa khỏi `Returns` ⇒ đỏ; bỏ nhóm loại trừ ⇒ đỏ; mặt 2 → `WHITE_X4` ⇒ đỏ |
| G2a | `XocDiaLiveWire`, `XocDiaLiveFrames`, `XocDiaLiveStory` | `XocDiaLiveFramesTests`: bài vàng mọi khung, tên ô đúng từng ký tự (dẫn `file:dòng`), JSON và MessagePack; `XocDiaLiveStoryTests`: chuỗi bàn ⇒ việc kể cho mọi nhánh §5 (mở, mở muộn, tổng, quyết toán, hoàn có/không kết quả, đứng 15 s, không ván ta, feed chết), đếm ngược §6 ở biên (⌊⌋, ⌈⌉, đã quá giờ ⇒ 0) | `timeBetCountdown` → `timeBetcountdown` ⇒ đỏ; `wns` mang dòng người khác ⇒ đỏ; ⌊⌋ thành làm tròn ⇒ bài biên đỏ |
| G2b | `XocDiaLiveGame`, lệnh, người kể, watcher + dòng `LiveGameCatalog` (lõi `live-core-2` đã gộp) | `SocketGatewayTests.XocDiaLive` (host thật + PG thật + `LiveFakeFeed`, cả JSON lẫn MessagePack, gom vào ≤ 2 host): đăng nhập → 1950 → ván giả mở → 1955 → 1952 (số dư đúng từng xu) → 1953 → 1957 (`uC`) → khoá → kết quả → 1956 (`wm`, `m` đúng từng xu) → socket thứ hai vào giữa ván nhận `b` của mình; ván kết quả trước giờ khoá ⇒ hoàn ⇒ 1956 + 1964; 1954 có dòng thắng và dòng "(Đã Huỷ)"; Chẵn + Lẻ bị từ chối; lệnh lạ / rank / lịch sử hũ trả đúng khung (tip, chat: tạm báo lỗi / rỗng tới G2c); sau mỗi kịch bản `LedgerReconciler` sạch các kiểm `Livestream*` | gửi 1956 trước khi ván ta `Settled` ⇒ bài số dư đỏ; bỏ kiểm `sid` ⇒ bài cược lạc phiên đỏ |
| G2c ✅ 2026-11-13 | Tip + chat của ta + bot chat ảo (`live-core-3` đã gộp) | thêm vào `SocketGatewayTests.XocDiaLive`: tip trừ đúng ví, `1961 {m, ba, dn}` sau COMMIT, dòng TIP tới socket thứ hai, mức lạ / ví thiếu bị từ chối không trừ gì; chat một dòng tới cả phòng (hai host nếu bài cho phép), `1959` có dòng đó; bot nói ở phòng có người; đối soát tip của lõi sạch | gửi `1961` trước COMMIT ⇒ bài đỏ; nhận mức tip lạ ⇒ đỏ |
| G2d ✅ 2026-11-13 | Bàn ảo (`XocDiaLiveVirtualPlan`) + hũ thật (`live-core-4` đã gộp) | `XocDiaLiveVirtualPlanTests` thuần: cùng đầu vào ⇒ cùng kế hoạch; không khách nào cược cả Chẵn và Lẻ; mọi cược trước giờ khoá; số khách theo độ đầy. Host: `1957`/`1950` = người ta + khách đã hiện; lúc khoá cược khách đã hiện tới lõi đúng như đã hiện; ván giả mang hũ: phần người thật = ⌊cược × hũ / (người thật + khách ở cửa nổ)⌋ đúng từng xu (cả khi cửa nổ thua), `totalBetJackpotAmount` > 0, `Jws` chỉ dòng mình, `1963` có ván nổ với người + khách được chia; ván không nổ `0`/`[]`; đối soát hũ của lõi sạch | khách cược cả Chẵn và Lẻ ⇒ đỏ; `Jws` mang dòng người khác ⇒ đỏ; mặt sai cho cửa nổ ⇒ bài phần hũ đỏ |
| G3 | Nối client: chứng minh socket qua get-bid, không vá; video khi lõi C3a.2 có | client thật cục bộ (build hiện có) vào Xóc Đĩa Live, ảnh chụp: nhãn phiên, đếm ngược, cầu 50 ô, chip 13 giá trị. Video: ảnh Dealer phát + tên Dealer trên trang | — |
| G4 | e2e client thật cục bộ + `HUONG-DAN-THU-XOC-DIA-LIVE.md` | `e2e/xocdialive-local.mjs` (khuôn `sicbo-local.mjs`, ván giả bằng `live-fake-round 306`): vào bàn, cược 2 cửa, Chẵn + Lẻ bị từ chối, Đặt lại, X2, "Ngưng đặt cược" đúng lúc, kết quả nhấp đúng nút, "+tiền" đúng, số dư = sổ cái, vào lại giữa ván, ván huỷ-hoàn có chữ hoàn tiền, lịch sử 4 dòng / trang, tip, chat, ván nổ hũ (popup "+wM", lịch sử hũ); đối soát sạch | — |
| G5 | Bàn giao | gộp `origin/main`, build cả solution, chạy lại lớp test của làn, đẩy `origin game/live-xocdia`, nhắn lead | — |

Soát đối kháng 1 vòng sau G2b (mã của làn không chạm tiền, nhưng chạm thứ tự "kể sau COMMIT" và số dư hiện ra).

## 13. Phụ thuộc lõi, tài nguyên, tệp dùng chung

- **Lõi `live-core-2`** (tag `2cff2e6f`, đã gộp vào nhánh làn `6300eb2d` 2026-11-13): `view.Table.Players` / `PlayersByGate`,
  `ILiveBetDesk.ReadPlayerRoundsAsync`, `view.Table.Dealer.OpensAt` + `LiveResult.OpensAt`, 200 kết quả, đăng ký người kể trong
  `LiveGameCatalog`. Không còn chờ gì của lõi cho G1–G2b.
- **Lõi `live-core-3`** (tag `a10a9a98`, đã gộp vào nhánh làn `06261b82` 2026-11-13): `ILiveBetDesk.TipAsync` / `ReadTopTippersAsync`,
  `ILivestreamChat` (phòng do làn đăng ký, `SayAsync`, `Tell`, `RecentAsync`, `Listen`) ⇒ G2c xong. 306 không gửi `1966` (đã báo Lõi Live).
- **Lõi `live-core-4`**: feed 306 lưu hũ (`jackpotAmount`, `totalBetJackpotAmount`, `Jws`); lõi lưu cược khách ảo đã hiện theo cửa lúc khoá
  (làn đưa vào), chia và trả phần người thật trong quyết toán ván nổ từ quỹ hũ Live (AK 75); ván giả mang hũ ⇒ G2d. Luật "mặt → cửa nổ" của
  làn cắm vào giao diện lõi khi có. (Bản cuối của chủ: không lưu tổng 1957 Sunwin, không chép chat 1958.) Dữ liệu Sunwin thật chỉ vào DB sau bước lật Sunwin sang worker (monitor đang giữ socket) — kiểm bằng ván giả trước.
- **Lõi C3a.2** (vé video + trang player): G3b chờ.
- `htr` của Xóc Đĩa đọc bằng `forEach` (`VC:1174-1180`) — không có lỗi biên "đúng 100 dòng" của Tài Xỉu (`TaiXiuLiveStreamController.ts:1199`);
  lõi đã lo cho cả hai, làn gửi đúng `view.Results`.
- **Tài nguyên:** dự kiến không migration của làn (bảng chat, hũ, tip là của lõi; không mở CHECK của `game.xocdia_chat` — bảng của Xóc Đĩa
  thường đang chạy prod); giữ V363–V365 tới khi lõi giao xong `live-core-4`, không dùng thì trả lead. Không AK/RK mới của làn (AK 75 quỹ hũ là
  của lõi), không công tắc mới (306 đóng sẵn ở V356). Mã lịch sử LX đã có (`HistoryWords.LiveCodeOf`).
- **Tệp dùng chung (chỉ THÊM dòng):** `LiveRulesCatalog.cs`, `LiveGameCatalog.cs`, `CLAUDE.md` (thuật ngữ), `docs/README.md`, `docs/NHAT-KY.md`;
  có thể `GameRulesPurityTests` / `DependencyRulesTests` nếu chúng liệt kê namespace (kiểm ở G1). Không `Program.cs`, không `Dockerfile`, không
  `Platform.slnx`, không `compose.yml`.
- **Thuật ngữ mới (vào bảng `CLAUDE.md` cùng commit G1/G2):** luật Xóc Đĩa Live / cửa `XocDiaLiveRules` / `XocDiaLiveGate`; luật hũ (mặt
  máy slot → cửa nổ) `XocDiaLiveJackpotRule`; luật kể ván `XocDiaLiveStory`; người kể / watcher `XocDiaLiveNarrator` / `XocDiaLiveWatcher`;
  khung dây `XocDiaLiveWire` / `XocDiaLiveFrames`; bot chat `XocDiaLiveBotChatter`; bàn ảo (khách có tên, không ví) `XocDiaLiveVirtualPlan`.
