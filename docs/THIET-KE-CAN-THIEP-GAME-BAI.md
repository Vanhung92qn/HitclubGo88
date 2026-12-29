# Thiết kế: Can thiệp game bài — bias chia bài theo nhãn + set bài một ván

> **Trạng thái: ĐÃ LÀM (2026-10-28).** Chủ dự án duyệt §11 "theo đề xuất" cùng ngày. Mã khác thiết kế ở đâu: **§12**.

## Mục lục
1. Mục tiêu & phạm vi
2. Sự thật kỹ thuật
3. Cách làm: chọn trong K bộ chia ứng viên
4. Hai cần gạt
5. Điểm chấm tay bài từng game
6. Móc vào đâu (không sửa mối nối đóng băng)
7. Lưu trữ + trang admin
8. An toàn đường tiền
9. Kiểm thử
10. Kế hoạch từng bước
11. Câu hỏi đã chốt
12. Đã làm — chỗ khác thiết kế

## 1. Mục tiêu & phạm vi

- Làm tính năng đã ghi trong `TINH-NANG-CHO-PHEP.md` §2: **"Bias chia bài (game bài) — chia bài đẹp theo nhãn tài khoản
  TEST > BOT > USER"**. Trong mã nó đang ghi là "Cấp 2, chưa làm" (`AdminPlayerEndpoints.cs:14`, `PlayerDirectory.cs:28`).
- Theo đúng khuôn hai cần gạt của `THIET-KE-ADMIN-CAN-THIEP.md` §3: **một thanh % đứng mỗi game** + **set một ván**.
- Áp cho 5 game bài trên khung bàn: Tiến Lên (1), Sâm (2), Mậu Binh (4), Liêng (5), Phỏm (8). Game bài sau cắm vào theo cùng
  interface (§6).
- Nhãn có sẵn (`identity.player_label`): `1 user · 2 bot · 3 crowd · 5 admin · 6 test · 7 vip`. Hiện tại: `admingame4` = TEST,
  `admingame` / `admingame2` / `admingame3` chưa gắn nhãn.

## 2. Sự thật kỹ thuật

### 2.1 Chia bài ở đâu
Khung gọi `ITableGame.Deal(DealRequest, IRandomSource)` (`TableActor.Round.cs:644`) — mối nối đóng băng (`TableGame.cs`).
Mỗi game tự xáo bằng `IRandomSource.NextBelow` qua luật thuần của mình: Tiến Lên, Sâm, Phỏm, Mậu Binh xáo Fisher-Yates từ cuối
bộ; Liêng xáo từ đầu, chỉ đủ số lá cần; Sâm, Phỏm, Liêng còn rút người đi đầu từ cùng nguồn. Nguồn thật: `CryptoRandomSource`.
`ITableRound` không có hàm đọc tay bài của một ghế (chỉ `ViewOf` ra khung dây).

### 2.2 Game bài là người đấu người
Không có nhà cái: "thắng/thua" là giữa các ghế.
- **Game so bài** (Liêng, Mậu Binh): bộ chia quyết định gần hết kết cục ⇒ bias / set bài là **gần như chắc chắn**.
- **Game đánh** (Tiến Lên, Sâm, Phỏm): bộ chia chỉ nghiêng phần thắng, cách đánh vẫn quyết định ⇒ chỉ bài **ăn trắng / tới
  trắng** mới bảo đảm thắng.

## 3. Cách làm: chọn trong K bộ chia ứng viên

Gọi chính hàm `Deal` thuần của game **K lần**, mỗi lần một nguồn ngẫu nhiên mật mã mới, chấm điểm tay bài từng ghế của mỗi
ứng viên (§5), chọn ứng viên hợp mục tiêu (§4), bỏ các ứng viên còn lại.

- **Vì sao không dùng "nguồn ngẫu nhiên có kịch bản"** (ép đúng hoán vị): phụ thuộc chiều xáo và thứ tự các lần rút ngẫu nhiên
  bên trong từng game (§2.1) — mỗi lần một game đổi cách xáo là gãy im lặng. Chọn trong K ứng viên không cần biết gì về thuật
  toán xáo, không sửa mối nối, dùng được cho mọi game sau.
- **Chi phí**: một lần `Deal` là dựng một bộ bài trong bộ nhớ (micro giây); K = 64 cho bias, tới 20.000 cho bài đích danh
  (§4.2) — vài mili giây, một lần mỗi ván.
- **Điều kiện**: `Deal` phải thuần (không I/O, không trạng thái tĩnh) — bước 1 (§10) kiểm và ghi bằng test cho từng game.

## 4. Hai cần gạt

### 4.1 Bias chia bài (đứng — thanh % 0–100 mỗi game)
Như "auto thua": mỗi ván rút một số mật mã 0–99; `< X` ⇒ bias, ngược lại RNG thường. Khi bias: chọn ứng viên xếp tay bài các
ghế **khớp thứ hạng nhãn nhất** — TEST mạnh nhất, rồi BOT, rồi USER (so theo điểm §5; ghế cùng hạng không ưu tiên nhau).
`0` = tắt · `100` = mọi ván · ở giữa = nghiêng dần, nhìn tự nhiên. Bàn không có hai hạng nhãn khác nhau ⇒ không có gì để
nghiêng ⇒ RNG thường. Từ 2026-10-29 (V097) thứ tự nhãn đặt được theo từng game: "TEST trước" (mặc định), "BOT trước", hay
"Tuỳ chỉnh" hạng 0–4 cho TEST / BOT / VIP / còn lại (`THIET-KE-BOT-GAME-BAI.md` §7.2).

### 4.2 Set bài một ván (một lần, theo tài khoản + game)
Admin chọn: game, tài khoản, kiểu — **mạnh nhất** / **yếu nhất** / **bài đích danh** (danh sách §5). Áp ở ván kế tiếp mà tài
khoản đó được chia ở game đó, đúng một lần (trạng thái chờ → đã áp, ghi mã ván). Bài đích danh tìm trong tối đa 20.000 ứng
viên; không thấy ⇒ dùng ứng viên mạnh nhất + ghi lại "không tìm được".

Mỗi bản của một game đặt riêng theo gid của nó, bài đích danh theo họ (2001 và 3001 như Tiến Lên, 2002 Sâm, 2004 Mậu Binh, 2005 Liêng,
2007 Xì Tố, 2008 Phỏm). Danh sách ở `CardDealAdmin.NamedHands`: gid không có dòng ở đó thì lệnh đặt bài bị từ chối, nên
`SteerableGamesTests` đòi đủ mọi bản mà máy chủ dựng.

### 4.3 Thứ tự + cổng
`set bài một ván` > `bias %` > `RNG mật mã` (như `THIET-KE-ADMIN-CAN-THIEP.md` §3.3). Chỉ áp khi đăng ký đóng
(`IdentityOptions.RegistrationClosed`, như các can thiệp khác). **Từ 2026-10-29** có thêm cần gạt thứ ba giữa hai bậc đầu —
**gỡ lỗ bot** (`THIET-KE-BOT-GAME-BAI.md` §12): `set bài một ván` > `gỡ lỗ bot` > `bias %` > `RNG mật mã`.

## 5. Điểm chấm tay bài từng game

Mỗi game một hàm thuần `điểm(tay bài lúc chia)` — số càng lớn càng mạnh; có test riêng.

| Game | Điểm | Bài đích danh đề xuất (set một ván) |
|---|---|---|
| Liêng | thứ hạng theo luật: Sáp > Liêng > Ảnh > điểm; hoà thì lá cao nhất (`Hand` của `Games.Lieng`) — **chính xác** | Sáp, Liêng |
| Mậu Binh | tới trắng trước (`Natural`); không thì sức thế xếp tốt nhất (tổng 3 chi) — **gần chính xác** | Mậu Binh tới trắng |
| Tiến Lên | ăn trắng trước (`InstantWin`); không thì: số heo, hàng (tứ quý, đôi thông), lá lớn, ít lá lẻ | Ăn trắng (tứ quý 2, sảnh rồng, …) |
| Sâm | tới trắng trước (đồng hoa, tứ quý 2, 3 xám, 5 đôi, sảnh rồng); không thì như Tiến Lên theo số | Tới trắng |
| Phỏm | điểm rác thấp nhất của bộ phỏm tốt nhất + số cạ | — |
| Catte (603, 2026-12-17) | ăn trắng trên hết, kiểu mạnh hơn cao hơn (tứ quý > đồng chất > 6 lá nhỏ hơn 6); không thì tổng bình phương (hạng lá − 1): át 169, K 144, 2 là 1 — chỉ để xếp thứ tự, tùng ăn bằng cách đánh (`CatteGame.Strength`) | Ăn trắng tứ quý · đồng chất · 6 lá nhỏ hơn 6 (`four_of_a_kind` · `same_suit` · `all_below_six`) |
| Cào Rùa (604, 2026-12-17) | **kết cục thật** của ghế — lật bài không đổi gì, bài chia quyết định (`HOP-DONG-CAO-RUA.md` §4.5): thắng (một mình, hoặc chia đều khi cạn bộ) trên hết; rồi hạng tay (Ba Tây trên 9 điểm … 0); rồi số vòng rút thêm còn hoà (`CaoRuaGame.Strength`) — **chính xác** | Ba Tây · J♥ Q♥ K♥ (`three_faces` · `jqk_hearts`; J♥ Q♥ K♥ do game dựng bài cho ghế, `Deal.Around`, Q13) |

## 6. Móc vào đâu (không sửa mối nối đóng băng)

- **Interface mới, tệp mới** `Tables/Abstractions/DealScoring.cs`: `IDealScorer.Score(ITableRound round, int seat)` + danh
  sách bài đích danh của game. Game nào cài thì có can thiệp; game chưa cài thì RNG thường. Mỗi game cài trong lớp
  `XGame` của nó, ép `round` về kiểu ván của chính nó để đọc tay bài (vì `ITableRound` không lộ tay bài — §2.1).
- **Khung**: trong `TableActor.BeginRoundAsync`, `_game.Deal(request, _random)` → một bộ chia (`TableDealer`) đọc cần gạt
  (bất đồng bộ, trước lúc chia), chọn ứng viên, trả ván được chọn. Đọc cần gạt lỗi ⇒ **chia RNG thường + ghi log, không
  chặn bàn** (can thiệp không phải chốt an toàn; chặn bàn mới là hỏng).
- 3 tệp đóng băng (`TableGame.cs`, `TableStoreContract.cs`, `RoomGateway.cs`) **không đổi**. Phần khung là của lead gói
  khung ⇒ báo lead trước khi gộp.

## 7. Lưu trữ + trang admin (theo khuôn Xóc Đĩa / Bầu Cua)

- **Migration `V093`** (số kế sau `V090`–`V092` của Xóc Đĩa):
  - `game.card_deal_bias (game_id PK, percent CHECK 0–100, updated_by, updated_at)`.
  - `game.card_deal_override (id PK, game_id, player_id FK, kind, status 1 chờ / 2 đã áp / 3 huỷ, created_by, note,
    created_at, applied_round_id, applied_at)` + UNIQUE "một lệnh chờ mỗi (game, tài khoản)".
  - `game.card_deal_rigging (round_id PK FK card_round, lever 'bias' | 'override', target, candidates, chosen_score,
    created_at)` — nhật ký mọi ván đã can thiệp.
  - Quyền: `backoffice_app` ghi cần gạt / lệnh; `platform_app` đọc, đánh dấu đã áp, ghi nhật ký.
- **Trang admin "Can thiệp game bài"**: mỗi game một thanh bias % (như trang Auto thua); form set một ván (game, tài khoản,
  kiểu); danh sách lệnh chờ + nhật ký ván đã can thiệp. Gắn nhãn TEST/BOT vẫn ở bảng người chơi sẵn có. Superadmin + CSRF.

## 8. An toàn đường tiền

- **Không đổi dòng mã tiền nào**: quyết toán chạy trên bộ chia được chọn như mọi ván; tổng net + phế = 0, tiền giữ / ví bàn
  không đổi — `e2e/cockpit/verify.sh` kiểm được ngay.
- Ứng viên và lần rút % đều dùng RNG mật mã (§15 `CLAUDE.md`); lựa chọn là can thiệp được phép (mục Bối cảnh của `CLAUDE.md`).
- Bài úp: mọi ứng viên chỉ nằm ở server, ứng viên bỏ đi không gửi cho ai (§17 `CLAUDE.md`).
- Mọi ván bị can thiệp có dòng trong `card_deal_rigging` (audit), lệnh set một ván có `applied_round_id`.

## 9. Kiểm thử

- **Thuần**: điểm từng game trên tay bài biết trước; bộ chọn lấy đúng max / min; bias 0% không bao giờ can thiệp, 100% luôn
  can thiệp. Đột biến: đảo max/min, bỏ thứ hạng nhãn ⇒ phải đỏ.
- **Khung**: `TableActor` với kho giả — bias 100% ⇒ ghế TEST có điểm cao nhất ở mọi ván trong N ván; đọc cần gạt lỗi ⇒ vẫn chia.
- **DB** (PostgreSQL thật `C:\pg-test`): lệnh chờ áp đúng một lần; UNIQUE lệnh chờ; cổng đăng ký. Đột biến: bỏ UNIQUE ⇒ đỏ.
- **Sống** (buồng lái `e2e/cockpit/`): `admingame4` (TEST) + bias 100% ở Liêng ⇒ thắng mọi lần lật bài trong N ván; bias 0%
  ⇒ khoảng 1/số người; set một ván "Mậu Binh tới trắng" ở Mậu Binh ⇒ đúng tài khoản đó tới trắng; `verify.sh` tổng 0.

## 10. Kế hoạch từng bước

| # | Bước | Verify |
|---|---|---|
| 1 | Hàm điểm 5 game + bộ chọn ứng viên (thuần) + test `Deal` thuần | unit test + đột biến đảo max/min |
| 2 | `IDealScorer` cho 5 game + `TableDealer` trong khung (kho giả) | test `TableActor` (bias 100% / 0% / đọc lỗi) |
| 3 | `V093` + kho + cổng đăng ký | `LiveMigrationTests` + test DB + đột biến bỏ UNIQUE |
| 4 | Endpoint admin + trang "Can thiệp game bài" | test endpoint + mở trang |
| 5 | Deploy + kiểm sống bằng buồng lái | `verify.sh` + đếm ván thắng |

## 11. Câu hỏi đã chốt (chủ dự án, 2026-10-28: "theo đề xuất")

1. Làm **cả hai** cần gạt (bias % theo nhãn + set bài một ván). ✅
2. Thứ hạng nhãn: **TEST > BOT > VIP > USER**; admin và tài khoản chưa gắn nhãn = USER. ✅ → **Đổi** (chủ dự án 2026-10-28,
   làm 2026-10-29): **TEST > BOT > USER** — VIP vẫn là user, hạng 0 (`THIET-KE-BOT-GAME-BAI.md` §7.2, §11).
3. Tiến Lên / Sâm / Phỏm: bias chỉ cho "bài đẹp hơn", không bảo đảm thắng; muốn chắc thắng thì set một ván "ăn trắng / tới
   trắng". ✅
4. Bài đích danh như §5: Liêng Sáp + Liêng · Mậu Binh tới trắng · Tiến Lên ăn trắng · Sâm tới trắng · Phỏm không có. ✅
5. Phiên chính làm phần móc trong khung bàn (không sửa 3 tệp đóng băng) rồi báo lead. ✅

## 12. Đã làm — chỗ khác thiết kế

| Thiết kế ghi | Mã làm | Vì sao |
|---|---|---|
| `IDealScorer.Score(ITableRound round, int seat)` (§6) | `ISteerableDeal` (`Tables/Abstractions/DealSteering.cs`): `Draw` · `Strength` · `Holds` · `Round`; `Deal = Round(Draw)` ở cả 5 game | `ITableRound` không lộ tay bài và tệp ván của từng game bị chốt kiểm "không đọc tay bài" (`TienLenPlugInTests`…). Game chấm chính bộ chia của luật thuần **trước khi** thành ván — không tệp ván nào phải đổi |
| Bộ chia "đọc cần gạt (bất đồng bộ, trước lúc chia)" (§6) | `DealLevers` cấp host đọc DB **mỗi 2 giây** ngoài vòng lặp bàn; bàn hỏi đồng bộ, không chờ | `TableFrameCoreTests`: bàn chỉ được chờ tiền của chính ván mình. Đổi cần gạt có hiệu lực trong ≤ 2 s; người vừa ngồi < 2 s có thể chưa có nhãn (hạng 0) |
| Bias chọn ứng viên "khớp thứ hạng nhất" | Lấy ứng viên **đầu tiên** xếp đúng mọi cặp hạng (nhìn tự nhiên: bài chỉ đẹp hơn, không phải bài khủng); không có thì lấy ứng viên đúng nhiều cặp nhất | Bias 100% mà ván nào TEST cũng có Sáp thì lộ. Muốn bài khủng: set một ván "mạnh nhất" (lấy mạnh nhất trong 200 bộ) |
| Mậu Binh tới trắng | Tìm các loại chỉ cần lá (6 đôi, 5 đôi 1 xám, đồng hoa, sảnh rồng…) + 3 thùng (chia theo chất 5-5-3). **Không tìm 3 sảnh** | 3 sảnh phải thử cách xếp; hiếm. Người chơi vẫn phải tự báo binh (luật L5) |
| Điểm Mậu Binh "sức thế xếp tốt nhất" | Xếp tham lam: 5 lá mạnh nhất, 5 lá mạnh nhất còn lại, 3 lá cuối (~1.350 lần chấm, không phải 72.072 của `AutoArrange`) | Thời gian: bias Mậu Binh ~50 ms, set mạnh nhất ~110 ms, tìm bài đích danh không thấy ~300 ms (đo bản Release trên máy viết code) |
| Đọc cần gạt lỗi ⇒ RNG | Như thiết kế; thêm: lái bài ném lỗi ⇒ chia RNG thường + dòng log `DealNotSteered`, không đóng bàn | Cần gạt không phải phanh |
| Hai cần gạt (§4) | 2026-10-31: cần gạt 4 **nhả** (`give`: bài mạnh về người, bot được báo) và 5 **ván thường** (`win`: tay mạnh nhất bàn về bot) — đặt ở trang "Bot game bài", `THIET-KE-BOT-GAME-BAI.md` §4.9, V098; thứ tự chọn: set bài > gỡ lỗ > nhả > bias > ván thường. 2026-10-29: cần gạt thứ ba **gỡ lỗ bot** — nhật ký `lever` 3, mục tiêu `recover:light` / `recover:strong` (V096); hạng VIP về 0 | `THIET-KE-BOT-GAME-BAI.md` §12 (chủ dự án chốt 2026-10-28) |

**Tệp chính:** khung `Tables/TableDealer.cs` (bộ chọn + `DealChoice`), `Tables/DealLevers.cs` (cache + ghi nhật ký nền),
`TableActor.Round.cs:644` (một dòng), `TableServices.Dealer`; game `Games/*/…Game.cs` + `TienLenStrength`, `SamLocStrength`,
`MauBinhStrength`; hạ tầng `Platform.Infrastructure/Tables/CardDealLevers.cs` (platform_app),
`Backoffice/CardDealAdmin.cs` (backoffice_app); `V093_card_deal_levers.sql`; admin `AdminCardDealEndpoints.cs` + `web/src/CardDeal.tsx`.
**Kiểm:** `TableDealerTests`, `SteerableGamesTests`, `DealLeversTests` (GameHost) · `CardDealLeversTests` (PostgreSQL thật) ·
`LiveMigrationTests` (V093 trong thứ tự). Đột biến (đều đỏ rồi khôi phục): đảo mạnh/yếu ở set một ván; bỏ thứ hạng nhãn ở bias;
đảo trọng số loại/chiều cao của điểm Liêng; bỏ UNIQUE "một lệnh chờ".
