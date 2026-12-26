# Thiết kế: Công cụ can thiệp admin (móng chung cho mọi game)
Ngày: 2026-10-26 · Trạng thái: 🟢 HIỆN HÀNH — móng để mọi game cắm vào các lever can thiệp của admin (set kết quả, auto thua, nổ hũ, bonus) mà không phải điều tra lại từng game.

> Bối cảnh sandbox (xu ảo, đăng ký đóng, chủ dự án = admin = người chơi duy nhất): mọi lever ở đây là **mục tiêu nghiên cứu hợp lệ** — xem `TINH-NANG-CHO-PHEP.md`. Tệp này chỉ bàn **thiết kế kỹ thuật**.

## Mục lục
1. Mục tiêu & phạm vi (đã chốt)
2. Hai sự thật kỹ thuật định hình lever
3. Hai lever: SET KẾT QUẢ + AUTO THUA
4. Engine chung + không gian kết quả mỗi game
5. An toàn đường tiền
6. Nổ hũ (UI cho lệnh có sẵn)
7. Sicbo bonus X2/X5/X10/X88
8. KHÔNG làm: set %, set quỹ — và vì sao (phân tích "quỹ")
9. Kế hoạch từng bước + verify + đột biến

---

## 1. Mục tiêu & phạm vi (đã chốt với chủ dự án 2026-10-26)
Nền móng can thiệp dùng chung cho 60+ game sau. **Chốt:**
- **LÀM**: `set kết quả` (chỉnh cầu, một ván) + `auto thua` (chế độ đứng, mỗi game một nút bật/tắt).
- **KHÔNG làm**: `set %`, `set quỹ` (lý do ở §8). `set %` để dành game slot/quay hũ.
- Làm kiểu **trong-phiên, quyết lúc chốt ván** như Tài Xỉu — **không đặt trước**. Chấp nhận **MD5 không khớp** khi chỉnh (chủ dự án đồng ý; §2.1).
- `auto thua` là **trang admin RIÊNG**, tách khỏi trang chỉnh cầu; game mới thêm nút của game đó.

## 2. Hai sự thật kỹ thuật định hình lever

### 2.1 Kết quả rút lúc nào + MD5 (chấp nhận lệch)
| Game | Rút kết quả | MD5 "minh bạch" |
|---|---|---|
| Tài Xỉu (100) | lúc **CHỐT** (`RoundDriver.cs:861`) | không |
| Sicbo (407) | lúc **MỞ** (`SicboDriver.cs:605`) | **có** (`SicboNarration.cs:28`) |
| Xóc Đĩa (14/9) | lúc **MỞ** (`XocDiaDriver.cs:681`) | có vài phòng (`XocDiaTuLinhOptions.cs:41-44`) |
| Bầu Cua (16/12) | lúc **MỞ** (`BauCuaDriver.cs:658`) | — |
| Tài Xỉu MD5 (2100; chỉ Hitclub/Go88) | lúc **MỞ** (`TaiXiuMd5RoundStore.cs:353`, cam kết ghi cùng giao dịch mở ván) | **có** (md5 hiện trước khi cược; hợp đồng `cong/go88/HOP-DONG-TAI-XIU-MD5.md` §5) |
| Bầu Cua Bonus (3012; chỉ Hitclub/Go88) | xúc xắc lúc **MỞ** như họ; **ô thưởng lúc CHỐT** (`BauCuaRoundStore.Bonus.cs:138`, cùng giao dịch chốt) | — |

Vì **quyết lúc chốt** (sau khi có cược), lever **nhìn được tiền cược** → `auto thua` khả thi. Với game rút-lúc-mở (Sicbo/XĐ/BC), chỉnh lúc chốt nghĩa là **ghi đè kết quả đã rút**; MD5 khoe lúc mở sẽ **không khớp** → chủ dự án chấp nhận. 🔴 Khi làm phải **kiểm client vẫn chạy** (hiện kết quả, quyết toán) khi MD5 lệch, không vỡ UI (verify bước Sicbo/XĐ). Tài Xỉu + Bầu Cua **không có MD5** nên 2 bước đầu né hẳn.

### 2.2 Tài Xỉu là game cân cửa
Tài Xỉu cân cửa (`Games.TaiXiu/RoundRules.cs:39-49`): phế `= ⌊matched × bp⌋`, `matched = min(Tài,Xỉu)` — **không phụ thuộc xúc xắc**. Nhà cái luôn ăn đúng phế dù ra gì; kết quả chỉ **chuyển tiền giữa hai bên người chơi**. ⇒ "nhà cái thắng %" vô nghĩa; lever Tài Xỉu là **chọn bên thắng**. Vì thế **`auto thua` ở Tài Xỉu = cho bên NHẸ tiền thắng** (bên nặng — thường là người cược to — thua).

**Trang "Chỉnh cầu → Tài Xỉu"** (`GameResult.tsx`, `gameresult.css`; phần chung với trang MD5: `taixiuParts.tsx`): mỗi cửa có tiền thật, tiền ảo,
số người và số "nhà cái nếu ra cửa này". Số đó **không** luôn bằng phế: tiền thật thắng ăn tiền của bot và đám đông, nên tính trên riêng tiền thật,
theo đúng luật cân cửa của game (`Games.TaiXiu/RealMoney.cs`: phần cược sau cùng của bên nặng được hoàn trước). Đọc qua ba hàm chỉ-đọc của V970
(`game.taixiu_admin_board`, `…_day`, `…_round`) ở `GET /api/admin/games/100/taixiu-board`, `/taixiu-day`, `/taixiu-round/{sid}`; ván chưa khoá thì
không có xúc xắc để đọc. Lever và nút nổ hũ vẫn là các endpoint cũ.

**Tài Xỉu MD5 (2100) KHÔNG cân cửa:** nhà cái trả ⌊cược × 1,98⌋ gồm vốn từ quỹ của game, không phế (chủ chốt 14/12). Hai lever dùng lại
đúng endpoint của Tài Xỉu (`/api/admin/games/2100/result`, `…/auto-lose`), áp lúc chốt lên xúc xắc rút lúc mở ⇒ md5 lệch `rs`; chủ chấp
nhận (14/12). Auto thua: bên người chơi thật cược NẶNG hơn thua (`TaiXiuMd5RoundStore.cs:532`); không có người thật thì như Tài Xỉu. Trang:
"Chỉnh cầu → Tài Xỉu MD5", chỉ ở cổng chạy 2100 (`cong/go88/HOP-DONG-TAI-XIU-MD5.md` §12).

**Bầu Cua Bonus (3012)** dùng lại hai lever của họ Bầu Cua (`/api/admin/games/3012/baucua-result`, `…/auto-lose`), cùng giao dịch chốt
với ô thưởng: ô rút trước (`BauCuaRoundStore.Bonus.cs:138`), rồi cầu chờ của admin đè xúc xắc, không có cầu thì auto thua chọn bộ xúc xắc
tệ nhất cho người chơi **tính cả ô vừa rút** (`BauCuaRoundStore.Bonus.cs:183`, `Games.BauCua/AutoLose.cs:24`). Admin **không** đặt ô
thưởng (lead chốt, hợp đồng `cong/go88/HOP-DONG-BAU-CUA-BONUS.md` §16). Bản không có hũ: nổ hũ bị từ chối vì công tắc hũ của 3012 tắt
(`JackpotPopAdmin.cs:83`), trang ẩn khung hũ. Trang: "Chỉnh cầu → Bầu Cua", thẻ "Bầu Cua Bonus" chỉ hiện ở cổng chạy 3012
(`/api/admin/portal-games`); "Auto thua" có dòng 3012 theo cùng điều kiện.

## 3. Hai lever

### 3.1 Set kết quả (chỉnh cầu — một ván)
Admin ấn kết quả chính xác cho **ván kế tiếp**; áp lúc chốt, một lần. Đã có ở Tài Xỉu (`V037_taixiu_result_override.sql`, `GameResultAdmin.SetAsync`, `TaiXiuRoundStore.CloseAsync:345-402`). Mở rộng cùng khuôn cho 3 game kia (ghi đè kết quả lúc chốt, chấp nhận MD5 lệch).

### 3.2 Auto thua (chế độ đứng — THANH % 0–100 mỗi game)
**Thanh % = "cắn dần nhẹ nhàng"** (chủ dự án 2026-10-26): `auto_lose_percent` 0 tắt · 100 ép mọi ván · ở giữa = ép ~X%
số ván (nhà cái nghiêng nhẹ dài hạn, nhìn tự nhiên). Mỗi ván lúc chốt rút một số ngẫu nhiên **mật mã** 0–99; `< X` ⇒ ép,
ngược lại giữ RNG (`AutoLose.Strikes`). Khi ép, server chọn **kết quả mà người chơi mất nhiều nhất** = cửa/bên thắng là cửa **ít tiền nhất** (hoặc không ai đặt):
- **Game đối nhà cái** (Sicbo/XĐ/BC): chọn kết quả có **`HouseNet` lớn nhất** trên không gian kết quả. User đặt hết các cửa ⇒ tự ra kết quả **nhà cái lỗ thấp nhất** (đúng yêu cầu chủ dự án).
- **Tài Xỉu** (cân cửa): nhắm **người chơi thật (kind 1 = chủ dự án)** — bên HỌ đặt NHIỀU hơn sẽ THUA (bỏ qua đám đông ~450tr/bên, vốn làm "bên nhẹ tổng" thành nhiễu, cược owner quá nhỏ không lật được). Không ai thật đặt ⇒ lùi về bên nhẹ tổng (`AutoLose.Winner`).

Quy tắc **không nhìn được "ai là chủ dự án"** — chỉ nhìn **tiền trên cửa**; vì cược to làm cửa đó nặng nên người cược to tự thua. (Lưu ý: ở Tài Xỉu, cược của **đám đông ảo** cũng tính vào — chủ dự án bật/tắt khi biết điều này; có thể tinh chỉnh "loại đám đông" sau nếu cần.)

### 3.3 Thứ tự ưu tiên (trong một lần chốt)
`set kết quả (một ván, nếu đang chờ)` > `auto thua (nếu bật)` > `RNG mật mã`.

## 4. Engine chung + không gian kết quả
Bốn họ game đã có tầng luật thuần hình dạng giống nhau — nền để chuẩn hoá:
- `RoundOutcome.HouseNet = TotalStake − TotalReturned` ở Sicbo/XĐ/BC (`Games.Sicbo/RoundRules.cs:30`, `XocDia:33`, `BauCua:28`).
- `Resolve/Settle(bets, result[, bonus])` thuần, tất định — chạy được cả vạn lần ngoài tuyến.

**Auto thua = quét không gian kết quả, lấy kết quả có `HouseNet` lớn nhất** (Tài Xỉu: quy về "bên nhẹ thắng" vì phế ~cố định). Không gian nhỏ: Tài Xỉu/Sicbo/Bầu Cua 216 bộ xúc xắc; Xóc Đĩa 16 tổ hợp đồng → quét-và-chấm bằng chính `Resolve` của game, không cần phân tích paytable tay. Tie-break & nền: **RNG mật mã** (`CryptoDieSource`).

Mỗi game khai: `không gian kết quả` + `Resolve`. Host áp lúc chốt. Bảng admin đọc "game nào hỗ trợ auto thua" → tự hiện nút. Lưu trạng thái: bảng chung `game.result_control (game_id PK, auto_lose, updated_by, updated_at)` (V044) + bảng một-ván kiểu `*_result_override` (đã có cho Tài Xỉu).

## 5. An toàn đường tiền
- **RNG mật mã** (`§3.15`): nền + tie-break là `RandomNumberGenerator` (`Games.TaiXiu/Dice.cs:52`). Không dùng `Random`.
- **Phanh hỏng thì ĐÓNG = KHÔNG ép** (`§3.16`): đọc `result_control` lỗi / cược rỗng ⇒ giữ **xúc xắc ngẫu nhiên** (không bao giờ ép thua khi chưa chắc).
- **Lab-gate** (`§15`): auto thua chỉ áp khi **đăng ký đóng** (giống set-cầu). Mở đăng ký ⇒ về RNG.
- **Tiền không chạy ở lever**: chỉ đổi kết quả mà close/settle quyết toán theo; vẫn trả đúng outcome đã lưu; sổ cái vẫn cân (escrow về 0).
- **Audit**: mọi bật/tắt/clear ghi `audit.event` cùng giao dịch (`BackofficeAudit.WriteAsync`).
- **MD5 lệch chấp nhận** nhưng phải **kiểm client không vỡ** (§2.1).
- Đọc `result_control` **trong** giao dịch chốt (ảnh chụp nhất quán); `backoffice_app` ghi, `platform_app` đọc.

## 6. Nổ hũ (UI cho lệnh có sẵn)
Bầu Cua (`V032`) + Xóc Đĩa (`V033`) có hũ; lệnh `jackpot-pop` (worker, Model A, chia tên ảo, LAB) **đã chạy**. Việc: nút trong admin gọi đúng lệnh — không cơ chế mới.

## 7. Sicbo bonus X2/X5/X10/X88 (Thiềm Thừ)
Bonus kèm xúc xắc (`Games.Sicbo/RoundDraw.cs:40-53`), phải rơi cửa thắng (`RoundRules.cs:48-50`). Khi **set kết quả Sicbo**, admin đặt bonus kèm (ràng buộc: nằm trên cửa thắng — luật thuần đã kiểm). Khi **auto thua**: bonus = rỗng (không thêm tiền trả) để `HouseNet` lớn nhất.

## 8. KHÔNG làm: set %, set quỹ — và vì sao
- **Set %** (RTP): game nhiều-cửa-một-kết-quả không có "xác suất thắng riêng từng user" (§2.2). Chỉ có nghĩa ở **slot** (mỗi lượt một kết quả riêng). Làm khi có slot.
- **Set quỹ / "quỹ"**: **KHÔNG xây.** "Quỹ" hệ cũ là **bộ điều khiển RTP tự động** — nồi lãi chạy nền, quỹ đầy thì "nhả", cạn thì "thu", để vận hành có lãi **tự động với đám đông người lạ** mà vẫn trông công bằng. Mình: một người chơi, xu ảo, mục tiêu nghiên cứu — **không có biên lãi để moi, không ai cần trông công bằng**. Mình có công cụ **mạnh hơn**: điều khiển **từng ván tất định** (set kết quả + auto thua); quỹ chỉ là xấp xỉ thống kê của đúng việc đó, dùng khi KHÔNG set tay được ở quy mô lớn.
  - **Điểm mạnh khi KHÔNG có quỹ**: đường tiền sạch, mọi can thiệp tường minh + ghi audit (không vòng phản hồi ngầm quyết định tiền); **tránh đúng ổ lỗi giết hệ cũ** — bảng quỹ không khoá chính (rule 21), đếm cache làm nguồn sự thật (rule 12), đọc quỹ lỗi trả 0 ghi đè (rule 20); ít hạ tầng (`§8`).
  - **Điểm yếu**: không nhắm biên lãi dài hạn **tự động** (auto thua là tất-cả-hoặc-không mỗi ván, không có "giữ ~8%, thỉnh thoảng cho thắng cho tự nhiên").
  - **Khi nào xem lại**: cần kết cấu RTP thống kê dài hạn → quỹ chính là cơ chế "set %" làm bằng vòng phản hồi, làm chung với set-% của slot.
  - **Quỹ nhà cái của Tài Xỉu MD5 (2100, V581) KHÔNG phải "quỹ" này.** Nó là tài khoản tiền nhà cái giữ để trả cho một game nhà cái ăn
    (CLAUDE.md §3.1 bảo đảm 5: tiền nhà cái là một tài khoản quỹ có thật trong cùng sổ). Không vòng phản hồi nào đọc nó để quyết kết quả.
    Tiền vào / ra chỉ qua lệnh admin tường minh (step-up, audit; worker thực hiện). Kết quả vẫn chỉ do set kết quả + auto thua quyết.

## 9. Kế hoạch từng bước
Deploy thẳng (lab); chủ dự án test trên `varder4.online`. Verify bằng hiện vật.

1. **Tài Xỉu auto thua** (dựng bộ xương móng — làm trước vì đã có sẵn bộ máy chốt-ván):
   - `game.result_control` (toggle `auto_lose` mỗi game) + grants (live-safe). · verify: `COUNT` bảng/cột trên DB thật · đột biến: nhét `updated_by` rác ⇒ CHECK ĐỎ.
   - Auto thua trong `TaiXiuRoundStore.CloseAsync`: sau khoá & đọc cược, nếu `auto_lose_percent` > 0 + `Strikes(%, roll)` trúng + đăng ký đóng + không có set-cầu chờ → `AutoLose.Winner(bets)` (bên nhẹ) + `Dice.RollOn`. · verify trên PG thật: cược Tài 1tr / Xỉu 10k, đặt 100% → ra Xỉu, sổ cái cân · đột biến: `RollOn` trả sai bên ⇒ test ĐỎ; control đọc lỗi ⇒ phải giữ RNG.
   - **Thanh % (V045):** thêm `auto_lose_percent` (0–100, `Strikes` quyết mỗi ván) bên cạnh `auto_lose`. Endpoint + **trang admin "Auto thua"** (thanh % 0–100) cho Tài Xỉu, tách trang chỉnh cầu. · verify: đặt % → DB `auto_lose_percent` + audit `game.autolose.set`; đặt 100% cầu luôn về bên nhẹ, ~20% thì ~1/5 ván nghiêng.
2. **Bầu Cua** (đối nhà cái, không MD5): set kết quả + auto thua qua engine `argmax HouseNet` lúc chốt. · verify: đặt "3 nai" → cả 3 ra nai; bật auto thua, cược lệch → ra cửa ít tiền, `HouseNet` đúng.
3. **Sicbo + Xóc Đĩa**: set kết quả + auto thua lúc chốt (ghi đè kết quả rút-lúc-mở) + **kiểm MD5 lệch không vỡ client** + bonus Sicbo (§7).
4. **Nút nổ hũ** (Bầu Cua, Xóc Đĩa) gọi `jackpot-pop` (§6).
5. *(tuỳ chọn)* set % khi có slot.

---
*Nguồn: đọc trực tiếp `backend/src/Games.*/RoundRules.cs`, `Platform.GameHost/Games/*/*Driver.cs`, `Platform.Infrastructure/{Games/TaiXiu/TaiXiuRoundStore.cs, Backoffice/GameResultAdmin.cs}`, `Persistence/Sql/V03{1,2,3,7}*.sql` (2026-10-26). Mâu thuẫn với mã ⇒ mã thắng, sửa tệp này.*
