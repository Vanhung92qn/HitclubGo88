# Thiết kế — HŨ (Jackpot tích luỹ) — KHUNG CHUNG cho mọi game

## Hai mô hình — game nào dùng mô hình nào (cập nhật 2026-10-22)

| Game | Mô hình | Trạng thái |
|---|---|---|
| Bầu Cua Lộc Thú (16) | **A** — nổ do admin đặt | chủ dự án chốt 2026-10-18 ("không thiết kế tự nổ, chỉ nổ qua admin khi admin set, bám tài liệu"); **ở main từ 2026-10-22** — chủ dự án ra lệnh gộp + deploy (qua lead server-2d); cách áp: "Bầu Cua theo Mô hình A" dưới (server-74) |
| Bầu Cua thường (12) | **A** — nổ do admin đặt | như trên |
| Xóc Đĩa Tứ Linh (14, phòng Hoàng Kim Long) | **A** — nổ do admin đặt | chủ dự án duyệt (giữ A, hỏi lại 2026-10-18); ở main từ 2026-10-22 cùng đợt với Bầu Cua (server-39; chốt DB: trigger GAM02 trên `game.jackpot_pop`) |
| Rồng Hổ (507) | **A** — nổ do admin đặt | chủ dự án duyệt 2026-10-28/29 (Q4, Q5, Q7, Q8 của `THIET-KE-RONG-HO.md`): nổ ở 1 Rồng / 2 Hổ / 3 Hòa ↔ 5 viên vàng / tím / xanh; số như Lộc Thú; ván bị đặt kết quả cũng huỷ lệnh; làn `game/rongho`. **2026-10-29 (Q9–Q10): cổng theo cửa** — chỉ cược thật đúng cửa nổ mới chặn (lúc hỏi: từ chối; lúc khoá: huỷ), cược thật cửa khác không chặn; DB chặn nổ trên cửa có ví (GAM02, V104) |

Game hũ mới: theo Mô hình A (chủ dự án). Lead (server-2d, 2026-10-18) đã KHÔNG gộp mã hũ Mô hình A vào main — kể cả phần đồng
hồ hũ, vì đó là nửa hiển thị của chính mô hình này: mã ở nhánh riêng của từng game, chủ dự án quyết đường deploy. 2026-10-22 chủ
dự án ra lệnh gộp hũ Bầu Cua (16 + 12) vào main và deploy; lead gộp sau khi soát ba chốt (công tắc ⇔ đăng ký đóng, ngoại lệ GAM02
hẹp, `create-account --owner-account`). Mô hình B (nổ tự nhiên) là đề xuất của agent, không game nào dùng; giữ để tham khảo.

**Dùng chung hai mô hình** (viết một lần, ở Mô hình A): Phần 1 tích luỹ, Phần 3 chia thưởng, §5 một dòng hũ mỗi game + lịch sử
lần nổ + suất chia, §7 hiển thị, §8 cảnh báo khi chuyển sang tiền thật. **Khác nhau:** cái gì làm hũ nổ (A §3 ↔ B1) và cổng chặn
(A §4 ↔ B2).

---

# Mô hình A — nổ do admin đặt (chủ dự án chốt 2026-10-17; Bầu Cua 16 + 12 và Tứ Linh 14 ở main từ 2026-10-22)

Nguyên văn bản chủ dự án chốt 2026-10-17 (commit `55d4583f`), không sửa.

Trạng thái: **ĐÃ CHỐT với chủ dự án 2026-10-17.** Đây là chuẩn chung: game hũ nào sau này cũng làm theo khung này.
Giai đoạn: **CHỈ LAB** (xu ảo, chủ dự án = người chơi duy nhất = admin). Xem `CLAUDE.md §Bối cảnh dự án`.

## 0. Tóm tắt

"Hũ" ở đây = **jackpot tích luỹ gắn vào game thường** (Tài Xỉu, Xóc Đĩa, Bầu Cua, Baccarat, Sicbo…). Nhà cái ăn **phế**;
để thu hút, trích một phần phế dồn vào **một hũ duy nhất của game đó**; khi "nổ", người cược đúng **cửa nổ** được chia hũ,
nhân lên nhiều lần ("nhà cái chơi xộp").

🔴 **KHÔNG phải game slot quay hũ.** Slot quay hũ là một game độc lập; hũ ở đây là lớp phủ trên một game cược-theo-cửa có sẵn.

🔴 **Mỗi game chỉ có 1 hũ** (không tầng Grand/Major/Minor).

## 1. Ba quyết định gốc (bối cảnh lab)

Vì server là lab xu ảo, người chơi thật chỉ có chủ dự án, hũ được thiết kế như sau:

1. **Hũ là ẢO — tách rời sổ cái.** Phế vẫn vào `house_rake` như cũ; con số hũ là **bản sao hiển thị song song**, không rút
   một đồng nào khỏi `house_rake`. ⇒ đối soát (`tiền vào = tiền ra`) **không đổi**, không phát sinh luồng tiền mới.
2. **Hũ KHÔNG BAO GIỜ tự nổ.** Không random, không auto theo điều kiện game. **Chỉ nổ khi admin SET.**
3. **Nổ chỉ chia cho BOT ảo (kind=3).** Ghi vào **lịch sử hũ riêng** (bảng riêng, KHÔNG phải giao dịch ví). Bot không cần ví.

> Lý do: nếu hũ chia thật cho người chơi sẽ sinh một luồng tiền mới khó đối soát; nếu chỉ lấy phế của người thật thì chỉ có
> một mình chủ dự án, không đủ. Giải pháp: hũ ảo, tăng bằng công thức (kể cả cược bot), nổ ảo cho bot — đẹp mắt, không lừa ai.

## 2. Khung chung = 3 phần

### Phần 1 — Tích luỹ (CHUNG mọi game)

- Một hũ/game, giá trị lưu ở DB, bền qua restart.
- Mỗi ván: `hũ += tỉ_lệ_góp × phế_của_ván` (hoặc × tổng cược bàn — cấu hình per-game). Cược bot ảo **cũng tính** ⇒ hũ phình
  to mà không cần người thật.
- **Giá trị mầm (seed):** sau mỗi lần nổ, hũ về mầm — không bao giờ hiển thị 0.
- **Trần mềm (tuỳ chọn):** tới ngưỡng thì tăng chậm lại cho thật.
- 🔴 Con số này **không trừ vào `house_rake`** — chỉ là số hiển thị. (Mô hình mental "phế cộng vào hũ" đúng ở phần hiển thị;
  tiền thật vẫn nằm nguyên ở `house_rake`.)

### Phần 2 — Luật trúng (RIÊNG mỗi game)

Đây là **phần duy nhất mỗi game viết khác nhau**. Game khai:
- **Điều kiện nổ**: mẫu kết quả làm hũ nổ (ví dụ bên dưới).
- **Cách xác định cửa nổ**: cửa nào được chia.

Khung chung lo tích luỹ, chia thưởng, admin, lịch sử — game chỉ cắm phần luật trúng.

### Phần 3 — Chia thưởng (CHUNG mọi game)

Công thức chuẩn (áp cho mọi game cược-theo-cửa):

```
Thưởng của một người = (cược của người đó ở CỬA NỔ ÷ TỔNG cược ở CỬA NỔ) × tiền hũ lúc nổ
```

- Tổng các suất = đúng tiền hũ ⇒ sau khi chia, hũ về **mầm**.
- Bối cảnh lab: "người" ở cửa nổ là các **bot ảo** ⇒ chia ảo, ghi lịch sử, **không đụng ví**.

## 3. Nổ hũ = một ca đặc biệt của "set kết quả" (P8)

Admin điều khiển nổ; mỗi game nổ theo một mẫu kết quả cụ thể. Nên:

> **Nổ hũ = admin đặt kết quả ván = đúng mẫu trúng hũ của game đó.**

Hũ **dùng chung hạ tầng "set kết quả" của P8**, không cần cơ chế riêng:
1. Admin chọn game + cửa muốn nổ.
2. Hệ đặt kết quả ván khớp **mẫu trúng hũ** của game đó (minislot + bát/xúc xắc).
3. Client hiện hiệu ứng nổ như thật.
4. Khung chung chia hũ cho bot ở cửa nổ theo công thức Phần 3, ghi lịch sử, hũ về mầm.

## 4. Quyền kích nổ của Admin & Phân định môi trường

Theo `CLAUDE.md §Bối cảnh dự án`: Trong môi trường Sandbox xu ảo của chủ dự án, Admin có toàn quyền kích nổ hũ để kiểm thử giao diện và luồng hiệu ứng:
- **Cơ chế nổ chính (Mô hình A):** Admin kích hoạt lệnh nổ hũ từ trang quản trị P8 (hoặc qua worker `jackpot-pop`). Thưởng được chia và ghi danh cho bot/khách ảo hiển thị trên bàn.
- **Nút "Nổ demo về tài khoản tôi":** Cho phép chủ dự án nhận tiền hũ về tài khoản để kiểm tra hiệu ứng trúng thưởng trên chính client của mình.
- *Lưu ý về "cổng chặn người thật":* Đây là ý tưởng do agent trước đặt ra vì nhầm lẫn rằng sandbox có người chơi ngoài; trong sandbox riêng tư chỉ có tài khoản chủ dự án, Admin được tự do kích nổ bất kỳ lúc nào mà không bị chặn.

## 5. Lưu trữ (phác thảo — chốt chi tiết khi code)

- `game.jackpot_pool` (hoặc tương đương): mỗi game 1 dòng — `game_id`, `amount`, `seed`, `contrib_rate`, `cap`, `updated_at`.
- `game.jackpot_history`: mỗi lần nổ — `game_id`, `round_id`, `winning_door`, `jackpot_amount`, `popped_by` (admin),
  `popped_at`; kèm bảng con các suất chia `(crowd_name, bet_on_door, share_amount)`.
- 🔴 **KHÔNG phải bảng sổ cái.** Lịch sử hũ chỉ để hiển thị (bảng "Người trúng hũ gần đây") + kiểm toán admin — không dính
  `ledger`, không ảnh hưởng đối soát.

## 6. Luật trúng — ví dụ hai game (tham khảo khi làm game mới)

### Bầu Cua Lộc Thú (gid 16)
- Minislot ra **2 con giống nhau**.
- Nếu **3 xí ngầu trong bát** ra đúng con đó → **nổ ở cửa con đó**.
- Chia cho người (bot) cược cửa đó theo công thức Phần 3.

### Xóc Đĩa Tứ Linh (gid 14)
- Minislot quay **trước khi mở bát**, kết quả hiện ngay khi mở bát.
- Nếu **4 xúc xắc trùng nhau** và trùng điểm tượng cho 1 trong **6 cửa cược** → **nổ cửa đó**.
- Chia cho người (bot) cược cửa đó theo công thức Phần 3.

**Tứ Linh áp mô hình A thế nào (server-39, trên lõi chung của server-74; ở main từ 2026-10-22):**
- Chỉ phòng Hoàng Kim Long (room 0, 6 cửa). Số chủ chốt 2026-10-18: mầm 50 tr, **không trần**, góp 50 phần vạn tổng cược bàn
  (½ biên 1% — Xóc Đĩa không có phế riêng, biên nằm trong bảng trả), gồm bàn ảo (V033).
- Mặt ↔ cửa theo ảnh cửa HKL: 1 Lẻ · 2 4 Đỏ · 3 3 Trắng · 4 4 Trắng · 5 3 Đỏ · 6 Chẵn. Ván thường: 4 mặt rút từ id ván (mọi
  1.290 tổ hợp không-4-trùng như nhau, mọi host giống nhau). Ván nổ: 4 × mặt cửa nổ. **Bát (xu) KHÔNG đổi** — minislot không nằm
  trong dòng ván ⇒ không cần ngoại lệ trigger như Bầu Cua.
- Lệnh nổ áp vào ván HKL đang mở (`XocDiaJackpotAsker`, khoá ván FOR SHARE như lô cược). Quyết định nằm TRONG giao dịch khoá cược
  (`XocDiaRoundStore.CloseAsync(…JackpotClose…)`): UPDATE close (chờ mọi lô cược/lệnh đang giữ ván) → đọc lại vị thế ví → lõi
  quyết ⇒ narrator thấy ván Closed là thấy kết cục. Phần hũ lỗi ⇒ ván vẫn khoá bình thường, lệnh bị huỷ ở ván sau.
- Tên được chia = khách ảo ngồi ghế theo click trên cửa + tiền đám đông trên cửa đặt dưới tối đa 20 khách đứng (rút theo ván+cửa,
  bội 1.000). Narrator trao bàn ảo của ván cho driver (cùng host) — bàn ảo không ghi gì (test ranh giới cấm giữ JackpotStore).
- Khung client: HOP-DONG-XOC-DIA §5.6.

## 7. Hiển thị (client)

- **Đồng hồ hũ** to, tăng mượt trên màn game (lấy từ `jackpot_pool.amount`).
- **Minislot / mẫu trúng** theo từng game.
- **Bảng "Người trúng hũ gần đây"** ở sảnh/game — nguồn từ `jackpot_history` (tên bot ảo + số tiền + giờ). Đây là chỗ phô
  bày chính, làm hũ "sống".

## 8. Phạm vi và cảnh báo chuyển tiền thật

🔴 Thiết kế này **CHỈ cho giai đoạn lab**. Khi Grand Opening / có người chơi thật:
- Cổng chặn ở §4 sẽ khiến hũ không bao giờ nổ cho người thật ⇒ **phải thiết kế lại thành hũ thật** (tích luỹ thật từ phế,
  nổ theo điều kiện game thật, chia tiền thật qua sổ cái).
- Lúc đó hũ không còn tách rời sổ cái; mọi lần chia hũ là giao dịch sổ cái thật + kiểm toán.

---

**Checklist làm một game hũ mới (theo khung này):**
1. Khai `jackpot_pool` cho game (seed, contrib_rate, cap).
2. Viết **luật trúng riêng** (điều kiện nổ + cách xác định cửa nổ) — phần duy nhất khác nhau.
3. Cắm vào hạ tầng chung: tích luỹ, chia thưởng (Phần 3), ghi `jackpot_history`.
4. Nối nút nổ vào "set kết quả" P8 + cổng chặn §4.
5. Client: đồng hồ hũ + minislot/mẫu + bảng người trúng gần đây.

---

# Bầu Cua theo Mô hình A (chủ dự án chốt 2026-10-18)

Bầu Cua 16 + 12 làm đúng Mô hình A ở trên: hũ ảo tách sổ cái (§1.1), **không bao giờ tự nổ, chỉ nổ khi admin set** (§1.2, §3),
chỉ chia cho khách ảo (§1.3), cổng Chặt (§4), chia theo Phần 3, lưu theo §5. Mục này chỉ ghi cách áp cho Bầu Cua.

**Mẫu trúng hũ khi admin set** (§3 bước 2 — luật client in sẵn): Lộc Thú (16) — 2 cuộn minislot và 3 xí ngầu trong bát cùng một con
= con của cửa admin chọn ("Tiền hũ Bầu Cua sẽ nổ khi: 3 xí ngầu trong bát giống với 2 xí ngầu minislot", "5 xí ngầu giống nhau thì
nổ hũ"); thường (12) — 3 xí ngầu cùng con đó ("3 xí ngầu giống nhau thì nổ hũ"). Ván không được set giữ nguyên kết quả RNG; hai
cuộn minislot rút bằng RNG mật mã lúc mở ván, cùng câu INSERT với xí ngầu (trước 2026-10-18 chỉ là trang trí, băm công khai theo
số ván).

**Lệnh admin** (§3 bước 1): admin chọn game + cửa — lệnh worker dùng chung mọi game `jackpot-pop <gid> --gate <cửa> --by <tên>
[--note …]` (`docs/VAN-HANH.md` §20; trang P8 gọi cùng chỗ sau). Lệnh áp vào ván đang nhận cược (không có ván nào đang nhận cược ⇒
từ chối, thử lại sau vài giây), ghi ai đặt, lúc nào, rồi chờ ván quyết.

**Cổng Chặt** (§4) kiểm hai lần: lúc đặt lệnh — ván đã có cược tiền thật ⇒ từ chối, kèm lý do; lúc KHOÁ ván — trong giao dịch khoá,
sau câu khoá (câu này chờ mọi lô cược đang ghi, chúng giữ dòng ván FOR SHARE) bằng một câu đọc vị thế mới — có cược tiền thật lọt
vào ⇒ huỷ lệnh, ván giữ kết quả RNG. Không có khách ảo nào cược cửa đã chọn ⇒ huỷ lệnh. Kết quả được đặt LÚC KHOÁ vì Lộc Thú lộ
xí ngầu (907) lúc lật bát, trước quyết toán. ⇒ Xí ngầu chỉ bị đặt ở ván KHÔNG có một đồng tiền thật nào.

**Ngoại lệ DB:** trigger GAM02 (`V021_baucua.sql`) cấm mọi thay đổi kết quả sau khi mở ván. Ngoại lệ hẹp: chỉ ván không có vị thế
nào, chỉ khi có lệnh set đã nhận cho đúng ván đó, ghi lại ai set.

**Ba chốt an toàn** (thực hiện §8 bằng máy, không đổi gì trong lab): (1) hũ chạy chỉ khi `Identity:RegistrationOpen` = false — game
host đọc đúng khoá API dùng để đóng đăng ký (`IdentityOptions.cs:13`; thiếu khoá = MỞ), từ CÙNG dòng compose (`deploy/compose.yml:30`,
khối `&app-env`); mở đăng ký / thiếu khoá ⇒ hũ **Tắt** (không đồng hồ, không nổ, log Error); (2) tiền đề của cổng Chặt: khi đăng ký
đóng, MỌI tài khoản kind 1 là của chủ dự án ⇒ lệnh worker `create-account` từ chối khi còn hũ đang chạy, trừ khi có cờ
`--owner-account`; (3) cổng Chặt kiểm hai lần như trên.

**Số** (chủ dự án duyệt 2026-10-18; cấu hình, đổi không cần sửa mã):

| | Lộc Thú (16) | Thường (12) |
|---|---|---|
| Mầm | 40.000.000 | 5.000.000 |
| Góp mỗi ván (Phần 1: Bầu Cua không phế ⇒ theo tổng cược ván, người thật + khách ảo đang hiện) | 6,5 % — ~100K/ván lúc bàn đông, như bàn live (44,4 → 47,2 tr) | 6,5 % |
| Trần | 200.000.000 (tới trần thì thôi tăng) | 50.000.000 |

**Dây:** client đã có sẵn popup / spine / chữ — không vá client: tiền hũ 207 `{ba}` (server đẩy), nổ 206 `{ba, wns:[{uid, mX}]}`
ngay sau khung trả tiền, lịch sử (Lộc Thú 1963; thường HTTP `fetchCardGameJackpot`), icon sảnh (`jackpot/all`, 317), Dual 10000 —
`docs/HOP-DONG-BAU-CUA.md` §10.

**Đọc hũ không giữ ván** (lead 2026-10-22): người kể đọc tiền hũ lúc vào ván và lần nổ lúc trả tiền — mỗi lượt tối đa 1 s
(`BauCuaJackpot.ReadBudget`, Platform.GameHost); lỗi hoặc quá hạn ⇒ ván vẫn được kể: đồng hồ giữ số đã hiện, không có 206 (hũ vẫn đã
nổ trong DB, lịch sử có, ván sau đồng hồ đúng), log tối đa 1 dòng / 10 s.

**Chưa làm** (tài liệu ghi là tuỳ chọn): cổng Linh hoạt, nút "nổ demo về tài khoản tôi". Và 317 trên socket sảnh (icon sảnh
chạy số lúc đang ở sảnh): nằm trong cổng socket dùng chung (`Platform.GameHost/Realtime` — đường dẫn bảo vệ,
`tools/protected_paths.py`: game gắn BÊN CẠNH, không bên trong) — lead 2026-10-22: để ngoài lần gộp main này, chưa dựng. Tới lúc
đó icon sảnh hiện tiền hũ lúc tải trang (`jackpot/all`); trong game đồng hồ 207 vẫn chạy từng ván.

---

# Mô hình B — nổ tự nhiên theo RNG ván (đề xuất của agent 2026-10-18 — KHÔNG game nào dùng)

Chủ dự án chọn Mô hình A cho Bầu Cua (2026-10-18); bản dưới giữ để tham khảo. Khác Mô hình A ở cách nổ và cổng; phần còn lại dùng
chung (xem đầu tài liệu). Các điều kiện gộp của lead (server-2d, 2026-10-18) nằm trong các mục dưới.

## B1. Nổ: tự nhiên, lúc quyết toán ván

- Kết quả ván do RNG mật mã quyết như mọi ván; ra đúng **mẫu trúng** của game (B5) là nổ — **không ai đặt kết quả, không có nút
  nổ, không có "nổ demo về tài khoản tôi"**.
- Vì sao Bầu Cua dùng B: client in sẵn luật nổ tự nhiên cho người chơi ("5 xí ngầu giống nhau thì nổ hũ", "3 xí ngầu giống nhau thì
  nổ hũ"); hũ chỉ nổ khi admin bấm sẽ làm luật trên màn hình sai mỗi lần xí ngầu ra đúng mẫu mà hũ im.
- Mỗi ván, lúc quyết toán, trong CÙNG giao dịch DB với quyết toán ván: (1) luật trúng đọc kết quả ván (rút lúc mở ván) → cửa nổ
  hoặc không; (2) cổng B2 quyết ván này được nổ không — không ⇒ hũ giữ lại, tăng tiếp; (3) người trúng chia theo A Phần 3, ghi lịch
  sử, hũ về mầm. Client hiện hiệu ứng nổ (206) ngay sau khung trả tiền của ván.
- 🔴 **Không có móc ép xí ngầu trong game host**, kể cả loại production từ chối (lead; staging đã gỡ — phương án "xí ngầu kịch bản
  chỉ staging" chủ dự án duyệt 2026-10-18 vì thế bị rút). Đường nổ kiểm bằng **test thuần**: đưa kết quả thẳng vào luật trúng và
  vào hàm quyết toán.

## B2. Cổng lab Chặt ⇔ đăng ký đóng

- Hũ mỗi game ở một trong hai chế độ (cấu hình): **Tắt** — không đồng hồ, không nổ, client không nhận khung hũ nào; **Chặt (lab)**.
- **Chặt:** ván có **bất kỳ khoản cược tiền thật** (người có ví, mọi kind, cược bất cứ cửa nào) ⇒ ra đúng mẫu cũng không nổ, hũ giữ
  lại. Kiểm TRONG giao dịch quyết toán, trên chính các vị thế quyết toán đọc sau khi ván đã khoá — một cược sát giờ không lọt qua.
  Không có cược thật ⇒ khách ảo (kind 3) ở cửa nổ chia hũ: chỉ hiển thị (206 + lịch sử), không sổ cái. ("Linh hoạt" của A §4:
  chưa làm.)
- 🔴 **Chặt ⇔ đăng ký đóng, gắn cứng:** game host đọc đúng khoá API dùng để đóng đăng ký — `Identity:RegistrationOpen`
  (`IdentityOptions.cs:13`, đọc lúc khởi động `:56-66`, thiếu khoá = MỞ; API chặn đăng ký ở `IdentityEndpoints.cs:102`) — từ CÙNG
  dòng compose (`deploy/compose.yml:29`, khối `&app-env` mà cả hai màu game host gộp vào). Đăng ký mở (hoặc thiếu khoá) mà cấu hình
  là Chặt ⇒ hũ rơi về **Tắt** (log Error) — không bao giờ thành một hũ hiện ra mà không trả được cho người thật.
- 🔴 **Tiền đề của Chặt: khi đăng ký đóng, MỌI tài khoản kind 1 là của chủ dự án.** Lệnh worker `create-account` vẫn tạo được tài
  khoản lúc đăng ký đóng (`IdentityEndpoints.cs:100-101`) ⇒ nó **từ chối khi còn cổng Chặt nào đang bật**, trừ khi có cờ
  `--owner-account` (chủ dự án tạo thêm tài khoản của chính mình) — lead 2026-10-18, phương án (a). Cấu hình hũ của mọi game nằm ở
  khối `&app-env` để worker đọc cùng giá trị với game host.

## B3. Tiền hũ, chia thưởng, lưu trữ

- Tích luỹ như A Phần 1; game không phế (Bầu Cua) góp theo **tổng cược của ván** (người thật + khách ảo đang hiện).
- Chia như A Phần 3; làm tròn xuống từng suất, phần lẻ (ít hơn số người trúng, tính bằng xu) cho người cược nhiều nhất (hoà thì id
  nhỏ) ⇒ tổng suất đúng bằng hũ tới từng xu.
- Lưu như A §5 (một dòng hũ mỗi game, lần nổ + suất chia — không phải sổ cái), khác: mầm, tỉ lệ góp (điểm cơ bản của tổng cược ván)
  và trần (tuỳ; không có = không trần) là **cấu hình** của game, không nằm trong bảng; lần nổ ghi người thật hay khách ảo, không có
  `popped_by` (không ai bấm nổ).

## B4. Trả người thật — commit RIÊNG, làm TRƯỚC khi mở đăng ký (lead 2026-10-18)

- Hũ phải **có sổ cái** (tài khoản `JackpotReal` 40), góp **từ `house_rake` mỗi ván** (như A §8); người thật ở cửa nổ **chia trọn
  hũ giữa họ** — khách ảo ở cửa đó không tính, người thật không bao giờ bị khách ảo chia mất phần; suất trả bằng một giao dịch sổ cái
  (loại mới) tham chiếu tới **lần nổ** chứ không tới ván — `ledger.compact_rounds` chỉ nhận cược/quyết toán/hoàn gắn ván, gắn sai là
  LDG08; đối soát: tổng tiền trả = tổng suất.
- Góp từ cược ẢO vào một hũ trả tiền thật là khoản nợ của nhà cái ⇒ quyết định riêng của chủ dự án lúc làm, không ngầm định.
- Tới lúc đó: mở đăng ký ⇒ hũ Tắt (B2).

## B5. Bầu Cua — luật, số, dây (đề xuất; Bầu Cua dùng Mô hình A)

- **Lộc Thú (16):** 3 xí ngầu trong bát ra cùng một con với 2 cuộn minislot ⇒ nổ cửa con đó. Client: "Tiền hũ Bầu Cua sẽ nổ khi: 3
  xí ngầu trong bát giống với 2 xí ngầu minislot", "5 xí ngầu giống nhau thì nổ hũ". 1/1.296 mỗi ván (~2 lần/ngày ở ván 32 s). Hai
  cuộn rút bằng RNG mật mã lúc mở ván, cùng câu INSERT với xí ngầu, không lộ trước khi quyết toán (Bầu Cua không có md5 —
  `BauCuaDriver.cs:24`); trước 2026-10-18 chỉ là trang trí, băm công khai theo số ván.
- **Thường (12):** 3 xí ngầu trong bát giống nhau ⇒ nổ cửa con đó. Client: "3 xí ngầu giống nhau thì nổ hũ", "Nổ hũ nếu 3 xí ngầu
  giống nhau". 1/36 mỗi ván (~75 lần/ngày, ~19 phút một lần) ⇒ hũ nhỏ, nổ dày.

| | Lộc Thú (16) | Thường (12) |
|---|---|---|
| Mầm | 40.000.000 | 5.000.000 |
| Góp mỗi ván | 6,5 % tổng cược ván — ~100K/ván lúc bàn đông, như bàn live (44,4 → 47,2 tr) | 6,5 % |
| Trần | 200.000.000 (tới trần thì thôi tăng) | 50.000.000 |
| Chế độ (production lab, đăng ký đóng) | Chặt | Chặt |

Dây: client đã có sẵn popup / spine / chữ — **không vá client**. Tiền hũ 207 `{ba}` (server đẩy: client không bao giờ hỏi), nổ 206
`{ba, wns:[{uid, mX}]}` ngay sau khung trả tiền, lịch sử (Lộc Thú 1963; thường HTTP `fetchCardGameJackpot`), icon sảnh
(`jackpot/all`, 317), Dual 10000. Chi tiết, có `file:dòng`: `docs/HOP-DONG-BAU-CUA.md` §10.

**Checklist một game hũ mới theo mô hình B:** (1) luật trúng tự nhiên — kết quả ván → cửa nổ; (2) nguồn khách ảo trúng — tên + tiền
khách ảo đã hiện cược mỗi cửa, như nhau trên mọi host; (3) cấu hình hũ của game (chế độ, mầm, tỉ lệ góp, trần) ở `&app-env`;
(4) khung dây của game (tiền hũ, nổ, lịch sử, sảnh).
