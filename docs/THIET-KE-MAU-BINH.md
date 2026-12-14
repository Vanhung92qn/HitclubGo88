# Thiết kế — Mậu Binh (gid 4)

Ngày: 2026-10-27. Nhánh `game/maubinh` (worktree `C:\game-maubinh`, cắt từ `main` `6e5cff4`). Hợp đồng dây: `docs/HOP-DONG-MAU-BINH.md`.

**Trạng thái:**
- ✅ **Luật thuần** `backend/src/Games.MauBinh`: đối chứng toàn bộ với JS gốc của client; 94 test; 24 phép đột biến (commit `f5cc2b2`).
- ⏳ **Khung**: lead làm cách bắt đầu ván thứ hai + móc `202` trong gói `p6-framework`. Yêu cầu ở §4.
- 🟡 **Cắm game**: `MauBinhGame`/`MauBinhRound` + khung dây (cả `202` nối lại) + bản chép ván **đã viết và test theo seam hiện tại** (chưa đăng ký với host: còn `StartPolicy.OwnerStarts`). Sau tag `p6-framework`: rebase, đổi sang StartPolicy #2 + móc `202` của lead, `600 {cs:[]}` cho người xem, migration V080, đăng ký DI (§5).

---

## 1. Họ game và bản

Mậu Binh hiện có **một bản** (gid 4, bundle `binh`) ⇒ mã nằm ở tầng họ `MauBinh` (CLAUDE.md §2: bản thứ hai tới thì tách
ngay). Tầng họ không ghi cứng gid — gid chỉ có ở bản cắm (`MauBinhGame.GameId`, bước 5).

Từ 2026-12-14 luật có **hai bản**; phần khác nhau nằm sau `IMauBinhRules`:
- Sunwin: `FlatScoops/FlatScoopsRules`, luật L1–L4 dưới đây.
- Go88/Hitclub: `ScaledScoops/ScaledScoopsRules`. Thưởng chi của ảnh luật Go88; sập và lủng tính theo số chi; hàm lủng của client Go88.
  Điểm chi như client, trừ A-2-3-4-5 đồng chất: thùng phá sảnh nhỏ nhất, theo ảnh ([`cong/SO-LUAT-NHOM-A.md`](cong/SO-LUAT-NHOM-A.md) §13.5).
- Điểm chi theo bản: `IMauBinhRules.Mark`. So chi giữa hai người, thưởng chi, lủng, tự xếp và bot đều đọc điểm này.
- Mã chuẩn chọn bản ở một chỗ duy nhất, `MauBinhVariants`: 4 → `FlatScoops`, 2004 → `ScaledScoops`; mã lạ ném lỗi. Bàn (giữ, chia,
  quyết toán, phế), bot và trang xem lại ván của admin đều hỏi ở đó. Mọi host đăng ký cả hai bản; 2004 vào bằng V580, đóng
  ([`cong/SO-LUAT-NHOM-A.md`](cong/SO-LUAT-NHOM-A.md) §13.4).
  Luật tiền ở `docs/cong/SO-LUAT-NHOM-A.md` §13.3. Cắm host ở bước M4.

## 2. Luật — chủ dự án chốt ngày 2026-10-27

| # | Luật | Nguồn | Mã |
|---|---|---|---|
| L1 | **Thưởng chi — bảng của CLIENT ĐÍCH Sunwin:** Xám ở Chi 3 ăn **3** · Cù lũ Chi 2 **2** · Tứ quý Chi 2 **7** · TPS Chi 2 **9** · Tứ quý Chi 1 **4** · TPS Chi 1 **5**; khác ⇒ 1. Chỉ **người thắng** chi đó ăn mức **của mình** | `getSpecialCard` BV:3629-3636 + `compareChi1/2/3` BV:2053-2066 + khoá nhãn `binh_*+N` TXT:295-300 (hai chỗ độc lập cùng một bảng). **Không** dùng số Go88 (6/4/16/20/8/10) | `FlatScoopsRules.RowMultiplier`, `Settlement.RowChi` |
| L2 | Sập hầm: thắng cả 3 chi một nhà ⇒ +3 từ nhà đó. Sập làng: sập hầm **mọi** nhà mình so chi cùng (ít nhất 2 nhà) ⇒ +6 mỗi nhà, **cộng dồn** với sập hầm | [GO88] đo trên dây | `FlatScoopsRules.ScoopChi/ScoopAllChi` |
| L3 | Mậu Binh (ăn trắng), mỗi nhà khác trả: 3 Sảnh 8 · 3 Thùng 8 · 6 Đôi 8 · 5 Đôi 1 Xám 10 · Đồng Hoa 30 · Sảnh Rồng 50 · Sảnh Rồng Đồng Hoa 100. Hai nhà cùng Mậu Binh: **payout cao hơn** ăn mức của mình, bằng nhau hoà | bảng duy nhất có (client Go88); Sunwin không có | `Naturals.Payout` |
| L4 | Binh lủng: trả **6 chi** cho mỗi nhà so chi; gặp Mậu Binh trả mức Mậu Binh; hai nhà cùng lủng hoà. Tính ở chặng "So Binh" (`rp`) | suy từ cách client vẽ (lủng/Mậu Binh không so chi, BV:926-930, 1057-1075) | `Settlement.ShowdownChi` |
| L5 | Mậu Binh chỉ được trả khi **báo binh** (`605`); server kiểm lại, sai ⇒ `{cmd:1,c:600}`. Không báo ⇒ chơi như bài thường | luồng nút của client | `Round.Declare` |
| L6 | Hết giờ mà ghế chưa "Xếp xong" ⇒ server **tự xếp** cách hợp lệ mạnh nhất (không bao giờ lủng). Chia theo thứ tự xáo (không xếp sẵn) | thuật toán tự xếp cũ | `AutoArrange`, `Deal.Shuffle` |
| L7 | Phế 2% (200 phần vạn) trên **tiền thắng** từng ghế, làm tròn xuống, phần lẻ ở lại người thắng; người thua trả đủ | [GO88] đo (100→98, 2400→2352) | `Settlement.RakeOf` |
| L8 | 12 mức cược 100 … 1M, bàn 4 ghế; `607` 7 s; xếp bài 60 s + 3 s ân hạn; pha kết quả theo công thức hoạt cảnh client | CTP:88; BV:690, 948-1085; [GO88] | §4, §5 |

**Tiền giữ** (FYI chủ dự án chấp nhận): mỗi ghế giữ `(số ghế được chia − 1) × 100 × mức cược` — **300×** ở bàn 4. Lý do: một nhà
mất tối đa 100 chi cho một nhà khác (Rồng đồng hoa), hơn đường chi (Chi 1 tối đa 5 + giữa 9 + Chi 3 tối đa 3 + sập hầm 3 + sập
làng 6 = 26) và hơn lủng (6). Đạt được đúng biên: ba nhà Rồng đồng hoa báo binh, nhà thứ tư không báo ⇒ −300× (test
`The_hold_is_the_most_a_seat_can_lose_and_a_round_can_take_all_of_it`). Muốn giữ ít hơn: hạ bảng L3.

### 2.1 Server tự chọn (không có nguồn — ghi rõ để chủ dự án/lead phủ quyết được)

- **So chi giữa hai người = điểm `getMark` của client trước, bằng điểm thì phá hoà kiểu chuẩn** (nhóm hạng theo số lá giảm dần,
  rồi hạng giảm dần) — `RowContest`. Điểm là của bản (`IMauBinhRules.Mark`): bản Sunwin dùng đúng điểm client. Client không bao giờ so giữa hai người (nó chỉ cộng `gr` server gửi), nên điểm đúng của
  client là đủ để mũi tên không cãi nhãn. Các hàm so của chính client có lỗi gọi K-Q-9 với K-Q-8 Mậu Thầu là **hoà** ⇒ không
  dùng chúng giữa hai người.
- **Lủng = đúng hàm so của client** (`FlatScoopsRules.IsFouled`, kể cả lỗi hoà ở trên) — vì client tự hiện "Binh Lủng" lúc xếp từ
  chính hàm đó; server khác một nhánh là trả lủng một tay mà màn hình bảo "ổn".
- **Nhận Mậu Binh = đúng `getMarkMauBinh` của client**, thêm một chỗ cố ý: 13 lá đồng chất ⇒ Sảnh Rồng Đồng Hoa (`rr` 11) — client
  không bao giờ tự nhận ra (chia không làm tròn, BV:2469) nhưng in đúng nhãn từ `r`/`rr` server gửi.
- **Một Mậu Binh nằm trong tay mà không báo ⇒ chơi như bài thường** (có thể lủng). Server không tự báo hộ.
- Đồng Hoa gửi `rr` 8 (client in 8 và 9 như nhau).

## 3. Tiền — giữ-theo-ván của khung P6, không mô hình tiền mới

- Mậu Binh dùng **nguyên** đường tiền giữ-theo-ván của khung bàn bài (THIET-KE-P6 §5.6–5.7): lúc chia giữ `HoldFor` ở từng ghế,
  hết ván quyết toán một giao dịch nhiều bút toán, huỷ-hoàn / cách ly như Tiến Lên. **Không thêm loại tham chiếu sổ cái**
  (mọi game bài dùng chung `TableRound`), không thêm bảng tiền.
- Véc-tơ kết quả: mỗi ghế `SeatResult(Seat, Net, RakePaid)` của khung = `SeatResult.Net`, `SeatResult.Rake` của luật;
  `Collected` = tổng tiền thắng trước phế; `Rake` = Σ phế từng ghế ≤ `⌊Collected × 200 / 10⁴⌋` (đúng điều `CheckEnd` của khung đòi).
- Bất biến luật tự kiểm trước khi trả (`Settlement.Check`, đóng khi sai): Σ `tp` = 0, Σ net + phế = 0, mọi ô `gr` là số đối của ô
  gương, không net nào dưới −tiền giữ, không gross nào trên tiền giữ, số ≤ 2^53 − 1.
- Đối chiếu với số Go88 đo trên dây: ván 3 người cùng hình (A sập làng B và C) ra đúng `tp` 24 / −13 / −11 và `mX` 2352 / −1300 /
  −1100 (`Scooping_everyone_compared_adds_sap_ham_and_sap_lang_on_top`).
- **Bias chia bài / set kết quả / auto thua** (P8): chưa làm; móng chung ở `THIET-KE-ADMIN-CAN-THIEP.md`. Ép kết quả chỉ đổi
  bài chia, không đổi cách ghi sổ.

## 4. 🔴 Yêu cầu gửi lead — gói `p6-framework` (cách bắt đầu ván thứ hai + móc `202`)

Chủ dự án chốt 2026-10-27: lead làm toàn bộ phần lõi khung; nhánh này **không** sửa `Platform.GameHost/Tables`.
Nguồn từng ý: `HOP-DONG-MAU-BINH.md` §2–§5. Các mục **"đề xuất"** là server tự chọn — lead chốt trong gói khung.

### 4.1 StartPolicy thứ hai — họ `BaseBettingGame`

1. **`204` mời sẵn sàng** — đề xuất: gửi cho cả bàn khi bàn chờ có ≥ 2 người ngồi, và ngay sau pha kết quả (GO88: 2,0 s sau).
   Client: chủ bàn tự gửi `5`; ghế khác tự gửi `5` nếu bật "Tự động sẵn sàng", không thì hiện nút (BM:136-141).
2. **`cmd 5` từ MỌI ghế kể cả chủ bàn = sẵn sàng**, không phải bắt đầu (khác `StartPolicy.OwnerStarts` của Tiến Lên). Dội
   `{cmd:5,uid}` như luật dội/phát lại của Tiến Lên (HOP-DONG-TIEN-LEN §5.3, mục 1, 3–6); ghế im bị bỏ như cũ.
3. **`698` từ chủ bàn = bắt đầu ngay** — đề xuất: chia ngay nếu ≥ 2 ghế sẵn sàng (gồm chủ bàn), không thì `{cmd:1, mgs}` rồi phát
   lại các `cmd 5` (như FC-1 của Tiến Lên). `698` từ ghế khác: bỏ qua.
4. **`607 {T}` đếm ngược do server phát** — đề xuất: khi số ghế sẵn sàng ≥ 2, `607 {T:7000}` cho cả bàn, đồng hồ bàn, hết giờ ⇒ chia
   cho các ghế sẵn sàng còn người đứng sau (≥ 2). Số ghế sẵn sàng tụt dưới 2 lúc đang đếm ⇒ huỷ đồng hồ và gửi `202` chờ mới
   (client không có khung nào tắt đồng hồ bàn ngoài `202`, PK:239). `202` lúc đang đếm mang `rmT` = ms còn lại.
5. **Chia** (`DealAsync` như cũ: giữ tiền, kiểm công tắc game, kiểm còn người đứng sau). Mậu Binh cần thêm **khung cho người
   KHÔNG được chia** (người xem / người chưa sẵn sàng): `600 {cs:[], lpi}` — nếu không, client của họ ở `WAITING` suốt ván và
   không dựng lá úp của các ghế khác (BV:555-576, 698-719). Narration hiện có (`Public` / `Private` / `AllExcept`) chưa nói
   được "mọi người không được chia".
6. Ván Mậu Binh không có lượt: lệnh `603/604/605/606` từ **mọi** ghế được chia, nhiều lần, dưới **một đồng hồ bàn** (`ClockRequest`
   `Seat: null`) — đã có sẵn trong seam (THIET-KE-P6 phản biện P6-9); `606` được nhận không narration (`Keep`).
7. **Pha kết quả dài ngắn theo ván** (`RoundEnd.ResultPhase`, đã có): công thức ở HOP-DONG §5.5. Hết pha ⇒ `204`.

### 4.2 Móc `202` cho họ này

| Ô | Tiến Lên | Mậu Binh cần |
|---|---|---|
| `gS` | 1 chờ / 3 có ván | **1** chờ (kể cả đang đếm `607`) · **4** đang xếp · **5** pha kết quả — client chỉ coi 4/5 là `VIEWING` (BM:66) |
| `rmT` | ms còn của lượt | chờ: ms còn của `607` (0 nếu không đếm) · 4: ms còn của 60 s xếp · 5: ms còn của pha kết quả |
| `re` | số `1` | **boolean** `true` (client so truthy; giữ cùng một kiểu cho cả hai bộ mã) |
| `fi` | — | thân `602` khi gS 5 (game cung cấp) |
| `tfeg` | có | không cần (thừa thì client bỏ qua) |
| dòng `r` | không bao giờ hiện | **được hiện** ⇒ phải đúng sự thật lúc gửi (PPV:150-152, PK:666-676) |
| dòng `pi` | — | true cho ghế được chia ván đang chạy (BM:83) |
| dòng `pS`, `cs`, `rr` | game cung cấp | game cung cấp (`pS` 2/3; `cs`/`rr` chỉ dòng người nhận khi `re`) |

### 4.3 `Mu` tùy chọn ở sảnh

`313` của Binh gửi **`Mu: 0`** (ô vẽ bằng `show(0,…)`, TIV:71-74, 148-156) ⇒ khung nhận 0 (hoặc thiếu) là "kích cỡ bàn duy nhất
của game" khi `TableRules.TableSizes` chỉ có một phần tử. `300` phải trả **một dòng cho mỗi mức cược** (kể cả `uC: 0`) — Binh không
tự điền mức (TLV:390-412).

## 5. Cắm game (sau tag `p6-framework`)

| Việc | Ở đâu | Ghi chú |
|---|---|---|
| `MauBinhGame : ITableGame` | `Platform.GameHost/Games/MauBinh/` | `GameId` 4; `Rules`: `TableSizes [4]`, 12 mức, `MinimumPlayers` 2, StartPolicy #2, phế 200, kết quả theo ván; `RoomCommands {603,604,605,606}`; `HoldFor(stake, dealt)` = `Settlement.MaximumLoss`; `Deal` → `MauBinhRound` |
| `MauBinhRound : ITableRound` | như trên | `Begin`: `600` riêng từng ghế + đồng hồ bàn 63 s · `Handle`: `Round.Update/Submit/Rearrange/Declare` → `603` (cả bàn; `r` chỉ cho người báo — `Private` + `AllExcept`) / `{cmd:1,c:600}` · hết người xếp hoặc hết giờ ⇒ `Round.Close` → `RoundEnd` (véc-tơ ghế, `Collected`, phế, pha kết quả, bản ghi) · `MayLeave` = false với ghế được chia · `ViewOf` = dòng `re` |
| Khung dây | `Platform.Protocol/MauBinh/{MauBinhWire,MauBinhFrames}` | khung vàng **cả MessagePack và JSON** (`FrameAssert.Golden`) cho 600, 602, 603 (hai dạng), 607, `{cmd:1,c:600}`, dòng `202` |
| Bản ghi ván | `card_round.record`, format 1 (`Games.MauBinh.RoundTranscript`) | ✅ bài chia + cách xếp cuối + mã Mậu Binh + ghế server tự xếp; đọc lại phải đúng một cách viết; phát lại = `Settlement.Settle` ra đúng véc-tơ đã ghi (kiểm 1/10 ván của test 10.000 ván) |
| Migration **V080** | `Persistence/Sql/V080_maubinh.sql` + `20261027040000_MauBinh.cs` | một dòng `game.card_game` (gid 4) + một dòng `game.game_switch` **đóng**; thêm tên vào cả 4 mảng `LiveMigrationTests` |
| Đăng ký | `CardTableHosting.cs` (1 dòng DI), `Platform.GameHost.csproj`, `DependencyRulesTests.AllowedForHosts` | chỉ thêm dòng Mậu Binh |
| Khác | admin `Games.tsx` (gid 4 "Mậu Binh"), `HistoryWords.ServiceOf` (`4 => "Mậu Binh"`, textclient.ts:271), trang luật `deploy/caddy/rules/4.{html,png}` | chỉ thêm dòng; `game-probe` không cần sửa (nhận game bài qua `game.card_game`, game đóng thì đạt) |

**Trạng thái (2026-10-27):** đã rebase lên tag `p6-framework-2` (f007850) và cắm: `Rules` dùng
`StartPolicy.ReadyThenCountdown(607, 7 s)` + `TableListing.EveryStake`, `BuyIn` null (giữ tiền theo ván — ví bàn của gói khung
không chạm Mậu Binh); `698` là lệnh của khung (không nằm trong `RoomCommands`); `Begin` báo `600 {cs:[]}` cho ghế không được
chia qua `Narration.Undealt`. Đăng ký DI, V080, admin, lịch sử, trang luật đã vào.
- **Ảnh chụp bàn** (`MauBinhFrames.TableSnapshot`, dùng làm `ITableGame.Snapshot`): `gS 1` khi chờ (`rmT` = đếm ngược), `gS 4`
  khi đang ván, `gS 5` trong pha kết quả với `fi` = thân `602` mọi ghế đã đọc (`TableSnapshot.Result`) và `rmT` = phần còn lại
  của pha; mọi dòng có `pi` (`TableSeat.Dealt`) và `pS` (0 không được chia, 2 đang ván, 3 pha kết quả). Không lá nào ngoài lá của
  kết quả, không `re`. Ghế của ván vào lại **giữa lúc xếp** vẫn đi `ViewOf` (`re`, `cs`, `rr`).
- **Hai chỗ khác bản gốc, chỉ là hiển thị:** (1) người xem vào giữa ván thấy mọi ghế của ván "đang xếp" (`pS 2`) — khung không
  nói ai đã xong — cho tới `603` kế tiếp của từng ghế; (2) ghế của ván vào lại **trong pha kết quả** nhận ảnh chụp chung của bàn
  (không `re`): client hiện "đang xem" và ẩn danh như người mới vào, rồi phát lại kết quả từ `fi`; số tiền dưới tên lấy từ `m`
  của dòng `202` — server ghi đúng số dư sau quyết toán (= `m` của `602`; kiểm ở `MauBinhTableTests`, probe B3 6/6). Lead
  (2026-10-27): `Row(seat)` trả số dư sau quyết toán trong pha kết quả là hành vi khung giữ; móc theo người nhận cho pha kết
  quả (để có `re`) là mối nối 2 sửa đổi 5 — làm chung với Liêng khi chủ dự án muốn giống hệt bản gốc, chưa làm bây giờ.
- **Mời ra mọi ghế treo máy** (lead quyết 2026-10-27, mối nối 2 sửa đổi 4): hết 63 s, `Close` đặt ghế thấp nhất được server
  tự xếp vào `MachineMoveFor`, các ghế còn lại vào `MachineMovesAlsoFor`; khung mời ra mọi ghế trong số đó không tự thao tác
  (`TableWords.PlayedNoMove`). Bàn mà mọi ghế đều bị mời ra thì trống và đóng.
- Câu từ chối `MauBinhWords.BadCommand` = "Thao tác không hợp lệ." — **chủ dự án duyệt 2026-10-28** (client gốc không bao giờ gửi lệnh
  bị từ chối nên không có câu gốc).

## 6. Kiểm

| Chốt | Hiện vật | Trạng thái |
|---|---|---|
| Bộ chấm chi = client | SHA-256 của 2.598.960 + 22.100 điểm khớp bản đóng băng từ `binh.js` gốc (`tools/maubinh-diff`, `check` tái lập đúng từng byte) | ✅ |
| Lủng / Báo Binh = client | 1,4 triệu phán quyết trên luồng có hạt + 33.600 tay dựng sẵn (Mậu Binh và suýt Mậu Binh) | ✅ |
| Luật tiền | kịch bản tính tay (gồm hình Go88 24/−13/−11) + 10.000 ván ngẫu nhiên giữ mọi bất biến | ✅ |
| Đột biến | 24 phép; 1 phép tương đương có lý do (xám chi giữa = xám chi 3 cùng hạng cần 6 lá) | ✅ |
| Khung vàng hai bộ mã | `Platform.Protocol/MauBinh` + `MauBinhFramesTests` 12/12 (600 có bài / người xem, 603 ba dạng, `{cmd:1,c:600}`, 607, 602); 4 đột biến (`Iar`, ô `gr` thiếu `uid`, bỏ kiểm ô gương, cho `r:1`) đều đỏ | ✅ (dòng `202` chờ móc của lead) · sau `p6-framework-2`: `202` pha kết quả (`gS 5`, `fi` = byte của `602`, `rmT` còn lại, `pi`/`pS`) vàng hai bộ mã; `gS 1`/`4` có `pi`/`pS`, không lá/`re`; pha kết quả sai hình ⇒ ném lỗi — 17/17 |
| Phép thử client thật trên server giả | `e2e/stub/maubinh-world.mjs` + `e2e/probes/b1-b3.mjs` (`node e2e/probes/binh-run.mjs`): 6/6 lượt hai bộ mã; 4 đột biến stub đều bị bắt | ✅ (khi cắm game: chạy lại với host thật) · 2026-10-27 sau `p6-framework-2`: stub sửa cho khớp server (pha kết quả không `re`, số dư theo `602`) ⇒ B1–B3 lại 6/6 hai bộ mã; đột biến `no-fi` vẫn bị B3 bắt |
| Seam của plug-in | `MauBinhGameTests` 12/12 (chia riêng từng ghế + một đồng hồ bàn 63 s; 606 im lặng; 603/604 công khai không bài; 605 hỏng = `{cmd:1,c:600}` riêng, được = `r` riêng + 603 cho người khác; ghế cuối xong ⇒ kết thúc, 602 sau quyết toán; hết giờ ⇒ server tự xếp; lệnh rác bị từ chối; `ViewOf` gS 4); 6 đột biến (phế không trả, gốc phế sai, lộ mã cho cả bàn, chia nhầm bài, thiếu khoảng chờ, bỏ ghế máy) đều đỏ | ✅ · `MachineMoveFor` + `MachineMovesAlsoFor` cho mọi ghế đồng hồ xếp hộ (13/13) |
| Bàn thật (`TableActor` + kho giả) | `MauBinhTableTests`: một ván kịch bản (204 → sẵn sàng → 607 `T` 7000 → 600 → 603/605 → 602; ròng −56.000/+98.000/−44.000, phế 2.000); hết 63 s server xếp, không lủng, trong tiền giữ; lượt chạy 300 bàn × 3 ván = 900 ván 2–4 ghế với trang làm đủ trò (gửi, dời bài, báo đúng/sai, xếp lại, rớt mạng vào lại, để đồng hồ): không socket nào đọc lá không phải của mình trước 602 (3.424 mảng bài đã quét), 602 giống nhau mọi socket, mọi `mX`/`m` = luật quyết toán = kho ghi, xu bảo toàn, tiền giữ (n−1)×100×cược, ghế bị mời ra đúng quy tắc khung; 6 đột biến (chia nhầm tay, lá trong 600 của người xem, vào lại thấy hàng ghế khác, đảo số ròng, server xếp lại hàng đã gửi, tiền giữ thiếu một mức) đều đỏ | ✅ · sau `p6-framework-2`: người xem giữa ván (`gS 4`, `pi`/`pS`, không lá), người mới và ghế của ván vào lại trong pha kết quả (`gS 5`, `fi` = 602, `rmT` đúng, `m` = số dư sau quyết toán), mời ra ghế treo máy không phải ghế đầu; lượt chạy: 293 ghế mời ra (96 không phải ghế đầu); 5 đột biến (`AlsoFor` rỗng, `pi` luôn sai, thiếu `fi`, `gS 4` ở pha kết quả, `rmT` lấy đếm ngược) đều đỏ |
| Đường tiền trên PostgreSQL thật | `C:\pg-test` cục bộ: `MauBinhOnPostgresTests` (V080 để gid 4 đóng; mở rồi giữ 200 mức/ghế, quyết toán qua phanh của kho, biên bản phát lại ra đúng số ròng, 602 = số dư DB; đột biến đảo số ròng và gốc phế = 0 đều đỏ) + LiveMigration/CardTableSchema/GameStatusCoverage 25/25, bàn của host 109/109, đường tiền bàn bài 100/100, admin 129/129 — 0 skipped. VPS chỉ bước cuối, tuần tự, báo lead (không chạy song song lane khác: `ALTER ROLE` toàn cụm ⇒ XX000) | ✅ cục bộ · ⏳ VPS |
| Soát đối kháng | 1 vòng trên đường tiền sau khi cắm (2026-10-27, người soát độc lập, chỉ đọc mã + chạy `Games.MauBinh.Tests` 97/97): **không lỗi tiền** — thua tối đa một đối thủ = 100 chi (So Binh) ≥ 17+3+6 (chi + sập + sập hết) ⇒ đúng `MaximumLoss`; Σ ròng + phế = 0; `Collected` trong phanh; `checked` + Int128; phế sàn theo từng người thắng, dư ở lại người thắng; bài/Mậu Binh do server xét lại; 602 lấy số từ dòng kho sau `COMMIT`; không lộ lá. Ghi chú (không chạm tiền): lủng dùng hàm so của client (K-Q-8 vs K-Q-9 "hoà" ⇒ chi giữa mạnh hơn chi đầu theo so người–người mà không bị lủng — đã chấp nhận ở §2.1); `MachineMoveFor` một ghế (lead sửa ở `p6-framework-2`) | ✅ |
