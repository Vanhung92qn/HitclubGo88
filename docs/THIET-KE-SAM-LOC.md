# Thiết kế server — Sâm Lốc (gid 2)

Ngày: 2026-10-26 · Trạng thái: 🟢 HIỆN HÀNH — Sâm Lốc lắp vào khung bàn bài: luật đã chốt, tiền giữ, đồng hồ, máy đánh hộ, lớp cắm
(đã làm, nhánh `game/sam` trên tag `p6-framework`, chưa gộp).

**Mục lục:** 1. Phạm vi và trạng thái · 2. Luật và tiền đã chốt · 3. Tiền giữ · 4. Đồng hồ · 5. Máy đánh hộ · 6. Lớp cắm vào
khung · 7. Kiểm chứng · 8. Còn mở, và đã chốt.

Hợp đồng dây: `docs/HOP-DONG-SAM-LOC.md`. Khung bàn bài (đường tiền giữ-theo-ván, quyết toán / huỷ / cách ly, sảnh, nối lại):
`docs/THIET-KE-P6.md` — Sâm dùng lại nguyên, **không viết đường tiền mới**.

---

## 1. Phạm vi và trạng thái

| Phần | Nơi | Trạng thái (2026-10-26, nhánh `game/sam`, chưa gộp) |
|---|---|---|
| Luật thuần | `backend/src/Games.SamLoc` | ✅ xong, 155 bài + 10.000 ván ngẫu nhiên, 15 đột biến; soát đối kháng 1 vòng (230.000 ván) |
| Máy đối chứng với luật của client | `tools/sam-diff` | ✅ 0 khác biệt ngoài X1, X2 |
| Khung dây | `backend/src/Platform.Protocol/SamLoc` | ✅ khung vàng hai bộ mã |
| Probe client thật | `e2e/sam-probes`, `e2e/stub/sam-world.mjs` | ✅ 12/12 lượt |
| Ô `tfbs` trong `202` thường | `SamLocGame.Snapshot` → `SamLocFrames.Snapshot` (điểm cắm `ITableGame.Snapshot` của `p6-framework`) | ✅ mọi `202` (bộ chạy bàn kiểm từng cái) |
| Lớp cắm `ITableGame` / `ITableRound` | `backend/src/Platform.GameHost/Games/SamLoc` | ✅ đăng ký ở `CardTableHosting` (§6) |
| Migration **V051** (`game_switch` 2 **đóng**, `card_game` 2) | `Platform.Infrastructure/Persistence` | ✅ `20261027010000_SamLoc` (V050 là của gói khung) |
| Test trên PostgreSQL thật | `C:\pg-test` (lead cài); VPS chỉ bước cuối, tuần tự, báo lead trước | ✅ cục bộ (§7); VPS ⏳ |

## 2. Luật và tiền đã chốt (chủ dự án, S1–S13 "theo đề xuất", 2026-10-26)

Đơn vị: **lá × mức cược**. Mã: `Games.SamLoc.Settlement`.

| # | Khi | Ai trả ai |
|---|---|---|
| S1 | người báo Sâm về, không ai chặn | mỗi người khác trả người báo **20** |
| S2 | có người đánh chặn người báo | ván dừng ngay; người báo trả **người chặn** 20 × (số người − 1) |
| S3 | thắng thường (một người hết bài) | mỗi người thua trả **số lá còn** |
| S4 | người thua còn giữ lá 2 | **+10** mỗi lá 2 |
| S5 | người thua chưa đánh lá nào (cóng) | **15** thay cho 10 lá, cộng S4 |
| S6 | người về mà nước cuối có lá 2 | người đó trả **mỗi người khác 15**, không ai trả người đó |
| S7 | ghế X còn 1 lá; ghế G liền trước X đi đầu bằng lá lẻ không phải lá lớn nhất của G, hoặc bỏ lượt khi trên bàn là lá lẻ mà G có lá lớn hơn; X về ngay nước sau | G trả X **15 × số người thua**; người khác không trả. Không áp ở ván có báo Sâm. S6 thắng S7 |
| S8 | tứ quý chặt một lá 2 (hai tứ quý chặt đôi 2) | người có lá 2 trả người chặt **10 mỗi lá 2**, ai thắng cũng vậy; tính ngay (`703 fP.mX`), trả trong quyết toán. Tứ quý đè tứ quý: không tiền |
| S9 | ăn trắng lúc chia (6 loại `wcr`) | mỗi người khác trả **20**; nhiều người cùng có ⇒ người đi trước theo chiều đánh (từ người đi đầu) |
| S10 | người đi đầu khi không ai báo | ván đầu của bàn: rút ngẫu nhiên; ván sau: người thắng ván trước (nếu còn được chia) |
| S11 | ván có báo Sâm | chỉ tính 20; không chặt 2, không thối, không báo 1 |
| S12 | hai tứ quý đánh đầu vòng | từ chối |
| S13 | phế | **2%** phần mỗi ghế nhận lúc kết ván, làm tròn xuống, từng ghế; **không phế tiền chặt** |

`RoundEnd` cho khung: `Seats` = số ròng từng ghế; `Collected` = tổng các khoản cuối ván (không gồm tiền chặt); `Rake` = tổng phế
từng ghế ≤ ⌊Collected × 2%⌋. Ván ăn trắng / về bằng 2 có thể có **nhiều** ghế nhận — mỗi ghế trả phế trên phần của mình.

## 3. Tiền giữ (`HoldFor`)

`Settlement.MaximumLoss(b, n)` = **45 / 60 / 75 / 90 lá × b** cho n = 2 / 3 / 4 / 5 ghế được chia. Là max của:

| Trường hợp xấu nhất | Lá |
|---|---|
| thua cóng giữ 3 lá 2 (giữ đủ 4 lá 2 là ăn trắng ⇒ không có ván đánh nào ai giữ 4) | 15 + 30 = 45 |
| người giữ cửa đã bị chặt 3 lá 2 trước đó | 15 × (n − 1) + 30 |
| về bằng 2, hai lá 2 kia đã bị chặt | 15 × (n − 1) + 20 |
| người báo bị chặn (ván báo không có chặt) | 20 × (n − 1) |

Chứng minh: `MaximumLossTests` (mọi cách nợ ở trường hợp xấu nhất đều ≤ mức giữ và chạm đúng mức; ván chơi thật chạm trần ở 2 và 5
ghế); `RoundPropertyTests` (10.000 ván, không ghế nào vượt). Chốt chặn: `SeatSettlement` **không dựng được** khi một ghế nợ quá mức
giữ — tiền không đi, khung cách ly ván. Tiền tối thiểu để ngồi = `HoldFor(b, Mu)`: bàn 2 = 45 × b, bàn 5 = 90 × b.

## 4. Đồng hồ (số đo: `HOP-DONG-SAM-LOC.md` §7, §10)

| Đồng hồ | Giá trị đề xuất | Vì sao |
|---|---|---|
| Hỏi "Báo Sâm?" — chặn dưới | **2,5 s** sau `700` (hoạt cảnh chia đo 1,42 s) | `703` mở ván trước khi lá thứ mười hạ ⇒ nút Sâm bật lại giữa ván (P1-b) |
| Hỏi — chặn trên | 2,5 s + 8,8 s (thanh cạn) + 1 s biên = **12,3 s** ⇒ đồng hồ 2 = **9,8 s** | server hành động sau khi thanh của client cạn, không trước |
| Đóng sớm | ngay khi có người báo **hoặc** mọi ghế đã trả lời — nhưng không sớm hơn chặn dưới | Go88 đóng sớm như vậy |
| Lượt | 20 s + 1 s biên; lượt đầu sau `703` mở ván cũng vậy (hoạt cảnh chia đã xong) | thanh 20 s là hằng của client |
| Kết quả | `tfeg` 5 s + 1,5 s biên = 6,5 s; ăn trắng: 2,5 s + 5 s + 2 s + 1,5 s = 11 s | P4 đo 5,4 s / 8,8 s |
| Nối lại | `gS 4`: lượt còn lại − 1 s (chặn 20 s). `gS 3`: số giây nguyên lớn nhất mà thanh (n nhịp + nhịp cuối × 0,8 s) cạn trước khi hết hỏi ≥ 1 s — tính trên phần còn lại của đồng hồ 1 **cộng** cả đồng hồ 2 khi việc hỏi chưa xong (chặn 10 s) | thanh báo Sâm của client đi theo nhịp 0,8 s, không theo giây |

Cài trong lớp cắm bằng hai đồng hồ liên tiếp của cả bàn (`ClockRequest.For(null, …)`): đồng hồ 1 = chặn dưới; hết đồng hồ 1 mà đã
xong việc hỏi (`Round.DeclaringSettled`) thì `Round.OpenPlay` ngay, chưa xong thì đồng hồ 2 = phần còn lại tới chặn trên; trong đồng
hồ 2, câu trả lời cuối cùng mở ván ngay. Câu trả lời lúc đồng hồ 1 chạy được ghi nhận (`Keep`) nhưng không mở ván.

## 5. Máy đánh hộ (`Round.TimeoutMove`)

Đi đầu: lá nhỏ nhất. Theo: bỏ lượt. **Trừ** ván không báo mà ghế kế còn đúng 1 lá **và chưa bỏ lượt trong vòng**: đi đầu thì lá
**lớn nhất**; theo một lá lẻ mà có lá lớn hơn thì đánh lá **lớn nhất** — để máy không bao giờ gây lỗi người giữ cửa (S7, đền 15 × số
người thua) thay người vắng. Và **không bao giờ đánh lá cuối là lá 2 khi được bỏ lượt** (về bằng 2 mất 15 × (n − 1), bỏ lượt thì không
mất gì hoặc mất bằng). Lựa chọn của agent (không có trong ảnh luật) — **chủ dự án duyệt 2026-10-28**. Máy **không bao giờ** báo Sâm; hết giờ hỏi = không
báo. Hai điều kiện in đậm là sửa sau vòng soát đối kháng (bản đầu bỏ qua chúng: máy từng về bằng 2 thay vì bỏ lượt miễn phí).

## 6. Lớp cắm vào khung

- `SamLocGame : ITableGame` — `GameId 2`; `TableSizes [2, 5]`; 15 mức cược `100 … 10.000.000`; `MinimumPlayers 2`;
  `StartPolicy.OwnerStarts` (có sẵn); `RakeBasisPoints 200`; `ResultDisplay 5 s`; `RoomCommands {704, 705, 706}`;
  `HoldFor = Settlement.MaximumLoss`; `Deal` = `Deal.Shuffle` với nguồn của khung; khai **`tfbs` = 10.000** qua điểm cắm ô game của
  `202` (`Snapshot` → `SamLocFrames.Snapshot`); `TableListing.PoolsWithPlayers` (client tự vẽ 15 ô, như Tiến Lên).
- **Bộ nhớ của bàn** (`RoundEnd.Memory`): ghế thắng ván **và người ngồi ở đó** (`DealtSeat`). Ván sau người ấy đi đầu khi không ai
  báo — chỉ khi **cùng người, cùng ghế** được chia lại; người khác ngồi ghế đó, hay ghế không được chia ⇒ rút ngẫu nhiên.
  `ParametersOf` = `{"previousWinner":<ghế>|null}`, lưu cùng ván. Ván **về bằng 2** không có người thắng (người về trả mọi người)
  ⇒ ván sau rút ngẫu nhiên (lựa chọn agent, §8).
- `SamLocRound : ITableRound` — mỗi sự kiện luật → đúng khung của hợp đồng §6; `Handle` toàn phần (thân lệnh đọc như dữ liệu thù
  địch); `MayLeave` = không khi đang được chia; `ViewOf` → `SamLocFrames.ResumeSnapshot` (`gS` 3/4); `RoundEnd.Result` → `701`.
- Test như Tiến Lên: kiến trúc (`SamLocPlugInTests`: lá úp chỉ từ `RoundView`), chạy trọn ván qua `TableActor`
  (`SamLocTableRunTests`, hai bộ soi lá úp), mọi tập con của tay gửi qua `Handle` khớp `Round.Check` (`SamLocGameTests`), ván trên
  PostgreSQL thật (`SamLocOnPostgresTests`: giữ → quyết toán có tiền chặt và phế; chặn Sâm; dừng → huỷ-hoàn).

## 7. Kiểm chứng đã có

`Games.SamLoc.Tests` (155), `ClientCorpusTests` (corpus đóng băng + chạy đầy đủ 60.000 ván thử), `SamLocFramesTests` (12 khung vàng),
`e2e/sam-probes` (6 probe × 2 bộ mã). Đột biến đã chạy: 12 luật/tiền, 2 máy đối chứng, 3 khung vàng, 2 probe — đều ĐỎ.

Lớp cắm (đợt 2): `SamLocGameTests` (19 — ván như giá trị: khung từng sự kiện, hai đồng hồ hỏi, lời từ chối §9, nối lại `gS 3`/`4`,
người đi đầu ván sau, thân lệnh đọc như nhau từ hai bộ mã, mọi tập con của tay ≈ 100.000 nước khớp luật); `SamLocTableRunTests` (4 — 400 bàn × 4 ván = 1.600 ván qua
`TableActor` thật: 2–5 ghế, đủ 6 kiểu kết ván, 217 ván báo, rớt / nối lại / ngồi xem giữa ván; sau MỖI thao tác soi lá úp mọi khung
cả hai bộ mã — 270.000 khung —, khung game khớp từng chữ, tiền = quyết toán của luật, biên bản phát lại đúng; 109 bàn phát lại với
lá úp khác ⇒ mọi khung người xem nhận trước kết quả giống từng byte); `SamLocOnPostgresTests` (3, `C:\pg-test`); `SamLocPlugInTests`
(5). Đột biến đợt 2 (đều ĐỎ, đúng bài): 8 lớp cắm, 4 kiến trúc, 2 migration. Chi tiết: `docs/NHAT-KY.md` mục 2026-10-26 Sâm Lốc.

## 8. Còn mở, và đã chốt

- Bot ở bàn Sâm: chưa (bàn Tiến Lên cũng chưa có bot).
- **Lựa chọn của agent ở lớp cắm — chủ dự án xác nhận cả bốn (a)–(d) "theo đề xuất", 2026-10-28**: (a) ván **về bằng 2** không có người thắng ⇒ ván sau rút ngẫu nhiên người đi đầu;
  (b) báo Sâm **trong** hoạt cảnh chia: ván mở khi hoạt cảnh xong (không sớm hơn — P1-b); ai nối lại trong quãng đó thấy `gS 3` mà
  chưa thấy "Báo Sâm" ở dòng người báo — **và cả thanh**: thanh chỉ rút ngắn theo điều ghế đó biết (nó tự báo, hoặc nó đã trả lời
  và mọi ghế khác đều "Không Sâm" — mỗi câu có `702`), không theo lời báo còn giấu (vòng soát lớp cắm, điểm 1); (c) `rmT` khi nối lại
  lúc hỏi đổi ra nhịp 0,8 s của thanh client (§4); (d) **câu trả lời "Báo Sâm?" là một nước của chính ghế** (khung đếm `OwnMoves`):
  ghế đã bấm "Không Sâm" rồi để máy đánh hết lượt **không** bị đứng dậy vì "không tự đánh nước nào", và `card_round_seat.turns`
  tính cả câu trả lời — một cú bấm chứng tỏ có người (vòng soát, điểm 2).
- **Rủi ro có tên** (vòng soát, điểm 3): chặn dưới 2,5 s là đồng hồ cả bàn, khung không cộng phần "yên lặng sau ảnh chụp" của ghế vừa
  vào (600 ms) ⇒ ghế được chia ngay trong quãng yên lặng nhận `700` trễ tới 0,6 s, lá thứ mười hạ ≈ 2,02 s — còn 0,48 s trước
  `703`. Nếu `SnapshotQuiet` có lúc vượt ≈ 1,08 s thì lỗi P1-b quay lại; khi đó nâng `SamLocClock.DealAnimation` cùng lúc.

**Đã chốt sau vòng soát (chủ dự án, 2026-10-26):** câu chữ từ chối `HOP-DONG-SAM-LOC.md` §9 d–g **duyệt**; S7 **giữ đúng hai trường
hợp** (đi đầu lá lẻ không lớn nhất / bỏ lượt dù chặn được) — người giữ cửa **theo** bằng lá nhỏ hơn lá lớn nhất của mình **không**
bị phạt.

**Đã chốt (chủ dự án, 2026-10-28):** bốn lựa chọn (a)–(d) ở trên và máy đánh hộ §5 (không về bằng 2 khi được bỏ lượt, không gây
lỗi người giữ cửa) — **đồng ý theo đề xuất**. Gộp `game/sam` vào `main`: **đồng ý** (lead gộp). Probe trên VPS: sau gộp, báo lead
trước.
