# Thiết kế và plan — BẮN CÁ (gid 400, bundle `cc30-fish4-1993`)
Ngày: 2026-11-07 (mục admin §11.2, khách ảo §12.2, lịch sử hũ ảo §12.3: 2026-11-11) · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server và plan của làn `game/banca`. **Chủ dự án duyệt theo đề xuất 2026-11-07** (Q1–Q12, §14); plan §15 xong (A–K), **LIVE prod** từ 2026-11-07 (`df1ee97`, công tắc 400 mở); §11.2, §12.2, §12.3 LIVE 2026-11-11 (`70cbfab8`).

- Hợp đồng dây (mọi trường có `file:dòng`): [`HOP-DONG-BAN-CA.md`](HOP-DONG-BAN-CA.md).
- Chính sách can thiệp: [`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md).
- Khuôn đã dùng:
  - phiên và ký quỹ phiên: [`THIET-KE-TREN-DUOI.md`](THIET-KE-TREN-DUOI.md) §4–§7;
  - mỗi bước một giao dịch: [`THIET-KE-SLOT-CC30.md`](THIET-KE-SLOT-CC30.md) §5;
  - trọng tài bằng DB và người kể chạy ở mọi host: [`THIET-KE-AVIATOR.md`](THIET-KE-AVIATOR.md) §7–§9;
  - hũ: [`THIET-KE-HU.md`](THIET-KE-HU.md);
  - can thiệp: [`THIET-KE-ADMIN-CAN-THIEP.md`](THIET-KE-ADMIN-CAN-THIEP.md);
  - bot: [`THIET-KE-BOT-CHUNG.md`](THIET-KE-BOT-CHUNG.md).
- Làn: worktree `H:\game-banca`, nhánh `game/banca`. Migration V340–V349, dấu EF từ `20261107180000`, `AccountKind` 72, `LedgerReferenceKind` 30.

Mục lục: 0 Tóm tắt · 1 Phạm vi và các đợt · 2 Luật thuần · 3 Kiến trúc · 4 Cổng gf · 5 Bàn và thế giới cá · 6 Đường tiền ·
7 Một lô đi thế nào · 8 Kịch bản hỏng · 9 Cá đặc biệt và súng kỹ năng · 10 Rồng, Thiềm Thừ và hũ · 11 Can thiệp · 12 Bot ·
13 Lịch sử, REST, đối soát, nén · 14 Câu hỏi cho chủ dự án · 15 Plan từng bước · 16 Tệp dùng chung · 17 Đột biến · 18 Rủi ro

## 0. Tóm tắt

Sáu điều định hình thiết kế, đều rút từ mã client:

1. **Giao thức riêng, không phải cổng cc30.**
   - Bắn Cá dùng khung "gf" của `cc-common`: WebSocket thô, token trong subprotocol, khung MessagePack `{requestId, content}` có khoá rút gọn, hai chặng (sảnh rồi bàn).
   - Chỉ bundle này dùng khung gf ⇒ một cổng riêng trong thư mục của game, ở `/ws/banca`. Đường này nằm dưới `/ws/*` mà Caddy đã trỏ về gamehost, nên **không sửa Caddyfile**.
   - Phần dùng chung duy nhất: thêm khoá `IPMaster88` vào `/cc30/config.json`.
2. **Client không bao giờ tự tính tiền.**
   - Nó không trừ ví khi bắn; số dư của mình chỉ đến từ khung `2037` tuyệt đối do server gửi (`gfWallet.ts:31-67`).
   - ⇒ Ghi tiền theo **lô**, rồi đẩy `2037` sau mỗi lần COMMIT. Không có trạng thái tiền nào phía client phải đuổi theo.
3. **Server tự sinh và gửi trọn đường bơi** (2–4 điểm).
   - Tốc độ cố định theo loại cá ở client ⇒ server tính **đúng** thời điểm mỗi con cá hết đường.
   - Thế giới cá của một bàn là **hàm thuần của (hạt giống, thời gian)**. Hạt giống lưu ở DB, nên host nào cũng dựng lại đúng đàn cá: nối lại, đổi màu, khởi động lại.
4. **Trúng hay không do server quyết** bằng RNG mật mã: xác suất = RTP ÷ hệ số, tính bằng số nguyên. Kỳ vọng mỗi phát đúng bằng RTP.
   - Client chỉ báo "đạn `bid` chạm cá `fid`", không kèm vị trí ⇒ server xét đạn đã trả tiền chưa, đã dùng chưa, cá còn sống không.
   - Kết quả bắt chỉ phát ra **sau COMMIT**.
5. **Đường tiền:** ký quỹ phiên (kiểu 72) giữ tiền của người trong bàn; mỗi lô bắn và trúng là **một giao dịch sổ kép** có khoá `banca:b:<phiên>:<số lô>`.
   - Vòng đời mỗi viên đạn nằm trong DB: bắn (đã trừ) → đúng một trong ba {trượt, bắt, hoàn}.
   - Đối soát kiểm được từng lô, từng viên.
6. **Giới hạn đã đo:**
   - Mỗi lô khoá `house_capital`: tài khoản được âm phải là tài khoản hệ thống duy nhất (`ck_account_kind_negative_is_singleton`), nên không chia mảnh được.
   - Trần một dòng chung đo được là **~150–270 giao dịch/s cho mọi game cộng lại** (§6.1).
   - Thừa cho sandbox (1–5 người). Đường mở rộng đã ghi sẵn ở §6.1.

## 1. Phạm vi và các đợt

Prompt dặn "làm một phòng, một loại súng trước" ⇒ chia đợt (thứ tự cần chủ dự án duyệt, Q1):

| Đợt | Nội dung | Bước plan (§15) |
|---|---|---|
| **Lõi** | Phòng 1 "Khám phá Đại Dương", súng thường, cá thường (0–25, cá ngẫu nhiên), 4 kiểu đàn diễu hành 0–3, vào/rời/ẩn/hiện/nối lại, tiền, lịch sử, đối soát, nén, công tắc | A–F |
| Cá đặc biệt | Mực Laser + súng laser, Cá Bom, Vua Cá + lính, Cá Đầu Đàn + đàn âm dương | G |
| Phòng hũ | Phòng 3 Rồng + hũ; phòng 4 Thiềm Thừ + súng cóc + hũ | H |
| Quản trị | Cần gạt theo phòng, lệnh nổ hũ, trang admin "Bắn Cá" | I |
| Bot | Người bắn ảo, chỉ hiển thị | J |
| Bàn giao | Soát đối kháng, hướng dẫn thử, bàn giao lead | K |

**Không làm** (client chạy bình thường khi server không gửi; Q11):
- sự kiện (khay sự kiện, 1010/2053/2054);
- súng khuyến mãi 99, săn nhanh 2200;
- chat 2027;
- cài đặt "bot" 2048–2050 (mã chết ở client);
- Hàn Băng (đóng băng): để sau, hoặc bỏ;
- mọi tính năng không có tài nguyên trong bundle (khoan, bão lửa, mini boss…).

Ngoài làn (lead làm): gộp `main`, deploy, mở công tắc 400, phát hành client.

## 2. Luật thuần `Games.BanCa` (mới; không I/O, đồng hồ và RNG tiêm vào)

Hai bản: Thiềm Thừ (400) và Hải Thần (2400). Luật chung ở tầng họ `BanCa`; dữ liệu riêng mỗi bản (danh mục cá, đàn, thế giới từng
phòng, trần mức đạn) ở thư mục của bản (§2.6; Hải Thần: §2.7). Tầng họ không ghi cứng gid (`CLAUDE.md` §2).

### 2.1 Danh mục cá (danh mục của bản: `BanCaRules.Kinds`; Thiềm Thừ: `BanCaThiemThuRules`)
- Chép từ client: tốc độ (`NodePoolConfig1993.ts:35-315`), hệ số theo ảnh `Info_HSC.png` (hợp đồng §5.7), vai trò (thường, ngẫu nhiên, Mực Laser, Cá Bom, Vua Cá, Cá Đầu Đàn, boss).
- Bài test giữ bảng này khớp từng dòng với bảng trong hợp đồng.
- **Cá ngẫu nhiên** (Q6): hệ số rút đều trong các bội 10 của khoảng, lúc cá chết. Ví dụ `x20~60` ⇒ {20, 30, 40, 50, 60}; `x100~500` ⇒ 41 mức. Kỳ vọng = giữa khoảng.

### 2.2 Bắt được hay không (`CatchOdds`)
- Mọi phép tính là **số nguyên**. Với RTP `r` (phần vạn) và hệ số `m`: rút `U` đều trong `[0, 10000·m)` bằng `RandomNumberGenerator`, bắt được ⇔ `U < r`.
  - ⇒ xác suất đúng `r/(10000·m)`, kỳ vọng trả `r/10000 × mức đạn`, không sai số làm tròn.
- **Cá ngẫu nhiên:** dùng `Σ trọng số × hệ số` thay `m`. Bắt được rồi mới rút hệ số theo trọng số. Kỳ vọng vẫn đúng.
- **Cá kéo theo nhiều con** (Vua Cá, Cá Đầu Đàn, Cá Bom, đợt G): `m` = tổng hệ số của mọi con sẽ chết theo, tính lúc xét phát trúng. Kỳ vọng mỗi phát vẫn đúng `r`.
- **Cần gạt** (§11): `r` lấy theo phòng; "auto thua" X% buộc một phát trượt ⇒ RTP thực `r × (1 − X)`; lệnh admin đi trước RNG. Đọc cần gạt lỗi ⇒ dùng mặc định, không ép (rule 16).
- 🔴 RNG mật mã chỉ dùng ở đây và khi rút hệ số. Lịch thả cá (§2.4) dùng PRNG có hạt giống, vì nó **không quyết tiền**; bài kiến trúc chặn nó lọt vào `CatchOdds`.

### 2.3 Đường bơi và đời cá (`FishPath`)
- Điểm theo khung ghế dưới, gốc dưới trái, 1280×720. Điểm đầu và cuối nằm ngoài màn (kể cả màn rộng tới x −162…1442), và đường phải cắt vùng nhìn thấy.
- **Thời lượng `D`:** đúng thuật toán client (hợp đồng §5.2): thẳng; hoặc Bézier lấy 100 mẫu, cộng độ dài, chia tốc độ.
- **Đời cá trên server:** `BuildTick + D + TimeFreeze/2 + biên`. Biên 1,5 s cho trễ mạng, vì cá 2 điểm của 2006 bắt đầu lúc client nhận.
- Phát trúng tới sau hết đời ⇒ "cá không còn", không bắt được.

### 2.4 Lịch thả cá (`FishSchedule`) — client không có, server tự sinh (Q5)
- Hàm thuần `(hạt giống, cấu hình phòng, khoảng thời gian) → danh sách lần thả`. Mỗi lần thả gồm `fid`, `fkd`, đường, `BuildTick`, kèm sự kiện đàn diễu hành và `SceneKind`.
  - `fid` tăng dần từ 1 trong đời bàn.
  - Cùng hạt giống ⇒ cùng khung, từng byte.
- **Đề xuất nhịp** (đổi được trong cấu hình phòng):
  - pha thường 180 s: luôn ~25–40 con trên màn; cá nhỏ dày, cá to thưa; có "đàn nhỏ" 3–6 con cùng loại trên các đường song song;
  - rồi một đàn diễu hành, xoay vòng kiểu 0–3 (kiểu 4 ở đợt G), thời lượng theo hợp đồng §5.4 cộng 3 s;
  - đổi `SceneKind` 0..3 ở mỗi đàn.
- **Đã đo (bước A):** khoảng thả 0,7–1,7 s, 30% cá nhỏ (hệ số ≤ 10) bơi đàn 3–6 con ⇒ trung bình **31,5 con** trên màn rộng nhất (14–59; 1.440 mẫu trên 6 giờ thế giới). Đàn nhỏ vẽ đường thụt vào 120 px để con dịch ngang vẫn cắt qua màn; con của đàn không được thả sau mốc cuối pha.
- Không gửi `buildTick` trong 2022 (bẫy kiểu 3, hợp đồng §5.4).

### 2.5 Vòng đời một viên đạn (`BulletBook`)
- **Bắn:** đạn chỉ được nhận khi:
  - `bmul` thuộc `BetConfig` của phòng;
  - chưa quá 20 + 4 đạn chưa xong (biên cho trễ);
  - nhịp: thùng token — một cụm 10 phát dồn (mạng gom gói, server thấy chúng sát nhau), rồi một phát mỗi 25 ms (bản đầu đo
    từng phát ≥ 25 ms theo giờ server nhận: khung dồn làm rơi phát hợp lệ — bài 205 qua socket bắt được);
  - `bid` chưa dùng trong phiên.
- **Mỗi viên đi đúng một trong ba ngả:** trượt (trúng nhưng không bắt), bắt, hoàn.
  - Phát trúng cho đạn lạ, đạn bị từ chối, hay đạn đã xong ⇒ bỏ qua, không tiền.
  - `mult` của 2007 khác mức lúc bắn ⇒ dùng mức lúc bắn.
- **Hoàn tiền (Q4):** khi client bỏ đạn đang bay mà không gửi 2007 thì server hoàn mọi viên chưa xong của phiên. Các lúc đó là:
  - mỗi 2002 server gửi để đồng bộ lại (sau 2038, sau 3001 khi nối lại);
  - khi rời bàn, khi phiên đóng.

### 2.6 Mỗi bản một bộ luật (bước B3; lead cổng duyệt 14/12, kiến trúc A)

- **`BanCaRules`** (tầng họ, `Games.BanCa/BanCaRules.cs`) là một thể hiện, không có static mang dữ liệu. Nó gồm:
  - danh mục cá của client bản đó: tốc độ, vai trò, hệ số;
  - các đàn diễu hành (kiểu 0, 1, 2… theo thứ tự);
  - thế giới của từng phòng bản đó có (`PlanOf`, `WorldOf`);
  - trần mức đạn của client bản đó (`MostBetLevels`; trần chung của họ là `Rooms.MostBetLevels` = 10, CHECK của V340).
- **`BanCaRules.Of(mã game)`**: mã không có bộ luật ⇒ ném lỗi. Host lấy luật theo `row.GameId` của bàn (`BanCaDesk.Version`); ghế, khách
  ảo và các phép quyết đều đi qua đó.
- **Hàm tạo kiểm**:
  - mỗi kind một lần;
  - mỗi ô đàn là kind có trong danh mục;
  - đàn của đầu đàn tính từ danh mục (vai trò `SchoolLeader`);
  - thế giới mỗi phòng chỉ thả cá bơi được, chỉ gọi đàn có thật;
  - Rồng chỉ ở phòng 3.
- **Dữ liệu mỗi bản** ở thư mục của bản: Thiềm Thừ `Games.BanCa/ThiemThu/BanCaThiemThuRules.cs` (nguyên số cũ của `FishKinds`,
  `Parades`, `WorldPlans`); Hải Thần `Games.BanCa/HaiThan/BanCaHaiThanRules.cs` (§2.7). Các static cũ bị BỎ HẲN để trình biên dịch chỉ ra mọi chỗ phải nói rõ bản.
- **Tầng họ giữ**:
  - kiểu `FishKind` / `FishRole` và hằng số kind dùng chung (`FishKinds`: 27, 32, 43, 64, 911, 11);
  - `ParadeShape`, `WorldPlan`, `FishSchedule` (nhận luật của bản);
  - `CatchOdds`, `SpecialFish` (nhận danh mục của bản), `DragonBalls`, `BossJackpots`, `GoldenFrog`.
- **Đối soát** (`LedgerReconciler.BanCa.cs`): tập cá bom/laser được giết và luật "đầu đàn kéo theo" lấy HỢP các bản; chuỗi SQL sinh ra
  không đổi một byte so với trước khi tách.
- **Bằng chứng 400 không đổi**: `WorldGoldenTests` + `WorldGolden400.jsonl`, chụp bằng mã TRƯỚC khi tách: 3 phòng × 5 hạt giống × 12
  pha. Mỗi thế giới ghi một SHA-256 của toàn bộ mô tả (mỗi cá: id, kind, lúc thả, đường, hết đời, hạn trúng; mỗi lượt Rồng và bên bơi;
  mỗi đàn: kiểu, mốc, ô, đầu đàn), kèm số cá / số ô / số Rồng để chứng minh bài có nhìn thấy dữ liệu.

### 2.7 Bản Hải Thần (2400; bước B3, V600; lead cổng duyệt 14/12)

Dữ liệu: `Games.BanCa/HaiThan/BanCaHaiThanRules.cs`. Hợp đồng dây: `docs/cong/go88/HOP-DONG-BAN-CA.md`. Nguồn từng luật: **[ẢNH]** =
bắt buộc theo ảnh luật hoặc mã client 1999 (không sửa); **[LEAD]** = lead cổng chốt 14/12 (ảnh không ghi).

- **Danh mục** [ẢNH] (HĐ go88 §4.1):
  - hệ số kind 0–25 và 30 trùng Thiềm Thừ (ảnh `Info_HeSoCa`, nhãn popup tự bắn);
  - tốc độ = `NodePoolConfig1999.js:12-285` × 1,005; khác Thiềm Thừ ở 4 kind: 4 = 80,4 · 6 = 40,2 · 13 = 40,2 · 16 = 20,1;
  - có 27 (mực laser), 43 (cá bom), 32 (Rồng, chỉ phòng 3);
  - không có 31 (client không bao giờ tạo, `FishManager1999.js:14-18`), 911 và đầu đàn 90/91/92/96/910 (kind 11 là cá thường x18),
    64 (phòng 4 đóng);
  - từ bước B3b có thêm boss 33 và bốn hộ vệ 34–37 (§2.8) — chỉ Hải Thần có.
  - Mỗi kind của Hải Thần trùng Thiềm Thừ ở vai trò và hệ số, trừ 33–37 (bài `HaiThanRulesTests` ghim) ⇒ đối soát đọc cá kéo theo
    theo bản của bàn (B3b-2, §2.8).
- **Lịch thả** [LEAD B-1]: bộ trọng số Core của Thiềm Thừ, bỏ 911 (3) và 31 (2), thêm kind 11 trọng số 45; nhịp giữ nguyên (pha thường
  180 s, khoảng cách 700–1 700 ms, 30 % thành đàn nhỏ 3–6 con cá ≤ x10). Thứ tự xoay đàn [0..4] như 400 [LEAD B-3].
- **Năm đàn** — số ô và thời lượng [ẢNH] (`FishGroup0x1999.js`; mọi cá hiện 4 s sau mốc nhận 2022, `gfFishGroupHelper.js:65-113`);
  loại cá từng ô [LEAD B-2]: hàng dài và vòng là cá nhỏ, ô lẻ ở tâm là cá lớn; đàn 2 cùng hình với 1993 ⇒ chép nguyên của 400.

  | `pkd` | lớp | ô | thời lượng từ mốc | loại cá theo thứ tự ô |
  |---|---|---|---|---|
  | 0 | `FishGroup011999.js:46-115` | 124 | 72 000 ms (dải 2 + 63 + ≤ 3 s) | đoàn 18: thân = boss 33, bốn con dẫn = hộ vệ 34, 35, 36, 37 (B3b, §2.8; B3 là 22 và 4 × 12), một con sau 18, hai hàng sáu con 8; hàng 17 + 17 con kind 5; hàng 36 + 36 con kind 1 |
  | 1 | `FishGroup021999.js:44-118` | 134 | 51 000 ms (cá lớn cuối: 30 + 17 s) | hàng 60 + 60 con kind 0; hai dòng bảy cá lớn, mỗi dòng 13, 14, 16, 18, 19, 21, 22 |
  | 2 | `FishGroup031999.js:43-133` | 182 | 51 000 ms (`moveTime` 47 s) | như đàn 2 của 400: 40 × 1, 30 × 2, 20 × 3, tâm 4; 40 × 1, 30 × 2, 20 × 3, tâm 5 |
  | 3 | `FishGroup041999.js:42-70` | 64 | 41 500 ms (17,5 + 20 s) | tám hàng chéo tám con: 5, 6, 7, 8, 6, 5, 8, 7 (hai hàng cùng đường thì cùng loại) |
  | 4 | `FishGroup051999.js:47-60` | 174 | 36 442 ms (25,33 + 1 280 / 180 s) | vòng 30 + 30 kind 1, 30 + 30 kind 2, 18 + 18 kind 5, 8 + 8 kind 9; hai tâm kind 22 |

- **Id cá**: không cấp 320000 (client hiểu là "không bắt được"). Theo cách đánh số `pha × 10 000 + hạng + 1`, 320000 là hạng 9 999 của
  pha 31 — một pha đàn, không đàn nào tới 10 000 ô; Rồng chỉ ở pha thường (id (pha + 1) × 10 000, pha chẵn). Bài thuần quét 40 pha ×
  5 hạt giống × 2 phòng.
- **Rồng** [LEAD B-4]: `DragonVisit.Path` 1..3 (client đọc `ip`, `gfDragon.js:13-17, 87`; dây ở B4), rút đều **sau** bên bơi, từ dòng
  ngẫu nhiên riêng của lượt Rồng (`WorldRandom(seed, −3 − pha)`). Thiềm Thừ cũng rút (không gửi) — mọi lượt rút có sẵn của 400 không
  đổi: `WorldGolden400.jsonl` xanh, không sửa một dòng. Đây là `WorldRandom`, không quyết tiền.
- **Laser, bom** [LEAD B-5]: số của 400 (mực x50 + ngân sách laser 100; bom x30 + 100–500).
- **Ngọc Rồng** [LEAD B-6]: công thức theo chỉ số mức (2 % + 0,5 % mỗi mức) ⇒ bảy mức cho 2 %…5 %. Mức 100 000 (mức thứ bảy): ngọc rơi
  5 %, trả 96 % × 100 000 / 5 % = **1 920 000**; trang `jpif`: 1 920 000 × 1…6.
- **Mức đạn** [LEAD] — nguồn sự thật là `game.banca_room.bets` (V600 ghi bằng giá trị chữ):

  | phòng | bảy mức | RTP |
  |---|---|---|
  | 1 | 100 · 200 · 500 · 1 000 · 2 000 · 5 000 · 10 000 | 96 % |
  | 3 | 1 000 · 2 000 · 5 000 · 10 000 · 20 000 · 50 000 · 100 000 | 96 % |

  Trần trong mã là giới hạn của client: `BanCaRules.MostBetLevels` (Hải Thần 7 — client có 7 ảnh súng; Thiềm Thừ 10). Trong DB:
  `ck_banca_room_levels CHECK (cardinality(bets) <= CASE game_id WHEN 2400 THEN 7 ELSE 10 END)` (V600). "Cùng số mức mọi phòng" là luật
  giữa các dòng, CHECK không giữ được: giữ bằng `Rooms.Validate` và bài trên DB đã migrate. Hiện không lệnh runtime nào ghi `bets`; ai
  thêm cần gạt mức đạn thì phải kiểm luật này trong cùng giao dịch.
- **Hũ Rồng 2400** [LEAD B-7]: mầm **5 000 000** (đạn cao nhất 100 000 — một phần mười của 400), góp 1 %. Nổ với xác suất
  rtp × đạn / hũ: đạn 100 000 ở hũ bằng mầm ⇒ 96 % × 100 000 / 5 000 000 = 1,92 %. V600 chỉ đổi mầm khi tài khoản hũ 2 400 000 000 003
  chưa có bút toán nào (mầm ghi một lần dưới khoá `banca:seed:2400:3` kèm số tiền; cùng khoá khác số tiền bị từ chối); có ⇒ RAISE.
  Hũ ảo (`VirtualPops`) là hàm của mầm và mức đạn ⇒ lịch sử ảo của 2400 tính theo số mới. Chưa ai thấy lịch sử cũ vì công tắc 2400
  đóng từ V590.
- **Phòng**: 1 và 3. Phòng 4 bị chặn hai lớp: DB không có dòng phòng 4 của 2400 (V590; khoá ngoại từ chối bàn) và luật không có thế
  giới phòng 4 (`PlanOf(Frog)` ném lỗi). Dây trả `1002 {code:103}` ở B4 (HĐ go88 §8.1).

### 2.8 Trấn Hải Thần và cá may mắn (2400; bước B3b; lead cổng duyệt 15/12)

Mã: `Games.BanCa/MiniBoss.cs`, `Games.BanCa/LuckyFish.cs`; danh mục và đàn ở `BanCaHaiThanRules`. Nguồn: **[ẢNH]** = ảnh luật hoặc mã
client 1999 (đường dẫn dưới `subgames/ktek_fish_1999/` của client go88; Hitclub giống từng byte); **[LEAD]** = lead cổng chốt 15/12.
Dây làm ở B4.4 (`docs/cong/go88/HOP-DONG-BAN-CA.md` §4.2, §4.4, §4.5): `mul` trên 2006 và 2002, `lItm` của ô boss trong 2002, 2007 `mnbi`.
Công tắc 2400 đóng tới hết B4.

- **Boss đi đâu** [ẢNH, LEAD Q5]: ảnh `Info_TranHaiThan_1.png` gọi nó là "màn hành quân của Trấn Hải Thần cùng đoàn hộ vệ". Boss không tự
  đi (`gfMiniBoss33.js:146-179`); trình đàn đặt và đẩy nó (`gfFishGroupHelper.js:86-111`). Đàn 0 là đàn duy nhất đủ dài (đoàn 18 đi
  thẳng ≈ 67 s, `FishGroup011999.js:71-88`) ⇒ đàn 0 của 2400 **luôn** chở boss ở ô 0 (thân đoàn) và bốn hộ vệ 34, 35, 36, 37 ở ô 1–4
  (hình thoi dẫn đầu), mỗi loại một con. Đàn xoay như 400 ⇒ boss đến một trong năm đàn. Phát trúng boss tính từ 4 s sau mốc đàn tới
  `UntilMs` của đàn (hết đàn + biên mạng).
- **Hộ vệ** [ẢNH]: cá thường (`Fixed`, tốc độ 20,1 = `NodePoolConfig1999.js:240-273` × 1,005): 34 ×80, 35 ×20, 36 ×5, 37 ×40 (popup tự
  bắn, `ktf1999Loading.fire:16147-16600`). Bắt riêng được (client chỉ bỏ 2007 của boss khác 33, `FishManager1999.js:19-26`); bom và tia
  giết được.
- **Pháp Bảo** [ẢNH]: vỡ theo thứ tự khiên ×120 → đinh ba ×90 → giáp tay ×60 → mũ ×30 (ItemID 5, 4, 2, 3 —
  `gfMiniBoss33.js:304-351`, điểm ngắm `:514-533`), rồi ngọc hồn ×150 (ItemID 6) là hạ boss. Vảy ×2–×10 (ItemID 1) rơi ở mọi chặng,
  không đổi chặng (client chỉ trừ món còn lại khi ItemID > 1, `:353`). Mỗi món vỡ một lần mỗi lượt boss.
- **Mỗi phát vào boss** [LEAD Q1]: rút lớp theo trọng số trên 100 — vảy 6; ngọc **4 · 8 · 15 · 30 · 94** theo số món đã vỡ 0..4; món kế
  = phần còn lại (hằng `MiniBoss.FinWeight`, `GemWeights`) — rồi rút lớp đó như một con cá đáng đúng số nó trả
  (`CatchOdds.CatchesWorth`; vảy như cá chín hệ số 2..10). Kỳ vọng mỗi phát = r **chính xác** ở mọi chặng và mọi tập hộ vệ còn sống, với
  mọi trọng số: trọng số chỉ quyết boss hay chết sớm hay muộn. Ngọc đáng **W = 150 + Σ hệ số hộ vệ còn sống** (≤ 295) [LEAD L5]: hạ boss
  trả 150 cho boss và mỗi hộ vệ còn sống hệ số của nó — chúng chết theo (client cho chúng "tự sát", `MiniBossGuardFish1999.js:20-34`).

  Xác suất mỗi phát ở r = 96 % (phân số đúng ghim ở `MiniBossTests.Every_chance_is_the_approved_tables`):

  | món đã vỡ | ngọc (W = 295 / 150) | món kế | vảy |
  |---|---|---|---|
  | 0 | 1/7 682 · 1/3 906 | khiên 1/138,9 | 1/104,2 |
  | 1 | 1/3 841 · 1/1 953 | đinh ba 1/109,0 | 1/104,2 |
  | 2 | 1/2 049 · 1/1 042 | giáp tay 1/79,1 | 1/104,2 |
  | 3 | 1/1 024 · 1/521 | mũ 1/48,8 | 1/104,2 |
  | 4 | 1/326,9 · 1/166,2 | — | 1/104,2 |

  Xác suất hạ boss trong một lượt theo số phát của cả bàn vào nó (xích chính xác; mô phỏng 10^5 lượt khớp trong 4σ):
  100 phát 2 % / 4 % (W 295 / 150) · 300 phát 17 % / 28 % · 700 phát 64 % / 83 % · 1 500 phát 97 % / 99,8 %.
- **Bom, tia không chạm boss** [LEAD Q2]: `SpecialFish.Blastable` chỉ nhận cá thường, boss có vai `MiniBoss`. Không coi là lệch ảnh:
  ảnh `Info_TinhNangDacBiet_x28.png` (ngư lôi giết mọi cá trừ một danh sách) là luật chung cá trong pool; ảnh TranHaiThan 1–2 là luật
  riêng của Trấn Hải Thần (phá Pháp Bảo, điểm yếu) — luật riêng thắng luật chung; boss là cuộc hành quân của đàn; dây client không có
  đường hiện boss chết vì bom (khung bom → `catchListFish` không mang `MiniBossInfo`, `gfFishManager.js:144-157`). HĐ go88 ghi cùng lý do.
- **Cá may mắn** [ẢNH, LEAD Q3, Q4]: ảnh `Info_TinhNangDacBiet_x28.png` — cá trong vòng sáng trả hệ số × một trong x2…x5; client nhận
  hệ số lúc sinh (`gfBaseFish.js:120, 195-202`, phần chung của client dưới `assets/scripts/`) và quay bánh xe tới đúng số đó khi bắt (`:320-338`).
  - **3 %** cá thường (`Fixed`, `Ranged`) của pha thường, L đều **2..5** (`WorldPlan.LuckyPercent` = 3 của Hải Thần, 0 ở Thiềm Thừ);
    không ở đàn, boss, hộ vệ, Rồng.
  - Rút sau khi đã rút xong pha, từ dòng ngẫu nhiên riêng `WorldRandom(seed, −2^32 − pha)` ⇒ mọi lượt rút có sẵn không đổi
    (`WorldGolden400.jsonl` không sửa một dòng; bài `The_luck_is_drawn_apart_from_the_arrivals`).
  - Phát trúng: P = r·|V| / (10000·L·ΣV), trả v·L (`CatchOdds.Odds(kind, lucky, rtp)`) ⇒ kỳ vọng = r. Lớn nhất: kind 24 × 5 — mẫu rút
    615 000 000 < 2^31, trả ≤ 2 500 ≤ `CatchOdds.MostMultiplier`.
  - Bom KHÔNG giết cá may mắn (ảnh). Tia: **được hết hoặc không gì** — v·L vừa ngân sách thì chết và trả v·L, không vừa thì bỏ qua như
    mọi cá; không bao giờ trả v thiếu L (`SpecialFish.Spend` có thêm số lần của cá).
- **Bàn** (B3b-2, `BanCaDesk`):
  - Phát vào boss: `DecideMiniBossLocked`. Món vỡ **ngay ở bàn** (lạc quan), bàn đếm món đang ghi và số lần đổi như ếch (§10.1).
  - Ngọc là quyết định bắt (33, ×150, đi kèm = hộ vệ còn sống, hệ số của loại). Vảy là phần thưởng loại 4 thứ tự 1, không đổi chặng.
  - Trong lúc boss đi, bàn đọc dòng của nó mỗi `Refresh` (`ReadMiniBossAsync`). Số món nhiều hơn thì nhận từ mọi lần đọc. Số món ít hơn chỉ
    nhận khi lần đọc **yên**: không món nào của host đang ghi trước và sau lần đọc. Nhờ vậy một món đã quyết mà không đứng thì liền lại;
    một lần đọc bị món mới vượt thì không phải sự thật.
  - Cá thường: `CatchOdds.Decide(kind, L, …)`, quyết định mang `Lucky`. Bom: `OnScreenLocked` bỏ cá L ≠ 1. Tia: `Spend` nhận số lần của
    từng cá.
- **Tiền** (`BanCaSessionStore`, luật 18 như `banca_frog`):
  - **Món**: phần thưởng loại 4, thứ tự = ItemID, kèm `FromStage`. Món chỉ đứng khi
    `UPDATE banca_miniboss SET stage = from + 1 WHERE stage = from` đổi đúng 1 dòng. Không đứng (ghế khác phá trước) ⇒ viên chỉ trượt,
    không trả gì.
  - **Vảy**: luôn đứng, như đồng xu của ếch.
  - **Ngọc**: `SET stage = 5 WHERE stage < 5` đổi đúng 1 dòng ⇒ kill 33 (via 0, ×150) và hộ vệ (via 1). Đổi 0 dòng ⇒ trượt. Dòng nâng
    rồi mà kill boss đã có ⇒ ném lỗi (không có đường nào tới đó).
  - **Cá may mắn**: cột `banca_kill.lucky`, chỉ ở kill do đạn (via 0) hoặc tia (via 2). Khoá nội dung của lô chỉ thêm `x{L}` khi L ≠ 1
    ⇒ lô của 400 giữ nguyên từng byte.
  - Store từ chối (`ArgumentException`, chưa ghi gì):
    - L ngoài 1..5, hoặc hệ số không chia hết cho L;
    - L ≠ 1 đi cùng pháo, đi kèm, tia được cấp, phần thưởng hay nổ hũ; cá đi kèm có L ≠ 1;
    - phần thưởng loại 4 không phải của loại 33, hoặc sai cặp thứ tự ↔ hệ số;
    - kill 33 khác ×150, do pháo hay tia, đi kèm quá 4 con hoặc ngoài 34–37.
- **DB**:
  - **V601** (`20261215092000`):
    - Bảng `game.banca_miniboss` (desk_id, game_id = 2400, boss_fish_id, stage 0–5, version). Khoá chính (bàn, boss); khoá ngoại
      (bàn, bản) → bàn.
    - Trigger `AFTER UPDATE` khẳng định stage và version chỉ tăng, khoá không đổi.
    - CHECK phần thưởng nhận thêm loại 4 với cặp thứ tự ↔ hệ số: 1 ↔ 2..10, 5 ↔ 120, 4 ↔ 90, 2 ↔ 60, 3 ↔ 30.
    - Cột `banca_kill.lucky smallint NOT NULL DEFAULT 1` và `ck_banca_kill_lucky`: L 1..5, hệ số chia hết cho L, L > 1 chỉ ở via 0/2.
    - Cả hai CHECK đều NOT VALID. Quyền theo từng cột cho `platform_app`.
  - **V602** (`20261215093000`), mỗi câu chạy riêng, ngoài giao dịch:
    - VALIDATE hai CHECK;
    - `uq_banca_award_piece (desk_id, boss_fish_id, ordinal) WHERE kind = 4 AND ordinal > 1`: mỗi món một lần mỗi boss;
    - `ix_banca_kill_lucky (session_id) WHERE lucky > 1` — chỉ mục cho phép đối soát cá may mắn; **thêm ngoài danh sách lead duyệt**.
    - Mỗi chỉ mục: `DROP INDEX CONCURRENTLY IF EXISTS` (bỏ chỉ mục INVALID một lần dựng hỏng để lại) rồi `CREATE … CONCURRENTLY IF NOT EXISTS`.
  - **Nén**: `banca_miniboss` là bảng cấp bàn, như `banca_frog`. `compact_rounds` không xoá nó; kill và phần thưởng đi theo phiên như
    trước. SQL nén không đổi.
- **Đối soát** (`LedgerReconciler.BanCa.cs`):
  - Hai phép kiểm mới:

    | Phép kiểm | Đối tượng | Kiểm gì |
    |---|---|---|
    | `BanCaMiniBossBrokeInOrder` | bàn | phần thưởng loại 4 chỉ ở bàn 2400; món theo thời gian đúng thứ tự khiên → đinh ba → giáp tay → mũ, không trùng; món cuối ≤ stage của dòng; có món thì phải có dòng; kill 33 chỉ khi stage = 5, via 0, ×150, L = 1 |
    | `BanCaLuckyFishOfItsVersion` | phiên | kill L > 1 chỉ ở via 0/2, và chỉ ở (bản, phòng, loại) có cá may mắn: phòng 2400 có `LuckyPercent` > 0 × cá `Fixed`/`Ranged` |

    Phiên bị nén một phần thì `BanCaMiniBossBrokeInOrder` chỉ kiểm các món còn lại nằm trong stage, không đòi số món = stage.
  - Đi kèm, roar, pháo nay đối soát **theo bản** của bàn (nối `d.game_id`):
    - bom → cá thường của bản, tổng hệ số ≤ ngân sách lớn nhất (500);
    - vua → loại 11, tối đa 8 con (chỉ 400);
    - 33 → 34–37, tối đa 4 con (chỉ 2400);
    - đàn theo bản.

    ⚠ Phần này đổi đối soát của 400: lead soát riêng.

### 2.9 Phòng 4 của Hải Thần: "Đón Lộc Thần Tiền" — Thần Vàng, Thần Bạc (2400; bước P4; lead cổng duyệt 15/12)

Mã luật (bước P4a): `Games.BanCa/Gods.cs` (`Gods`, `GoldenGod`, `SilverGod`, `GodHit`), `FishSchedule` (`RoomBoss`, `GodVisit`),
`BossJackpots.CappedContribution`. Nguồn: **[ẢNH]** = ảnh luật `1999_info_huvang.png` / `1999_info_hubac.png` hoặc mã client 1999 (dưới
`subgames/ktek_fish_1999/` của client go88); **[LEAD]** = lead cổng chốt 15/12 (Q1–Q12). Dây, bàn, tiền, quản trị: các bước P4b–P4e;
tiền và DB (P4b): §10.3.

- **Thế giới** [ẢNH, LEAD]: phòng 4 là thế giới phòng 1 (cá may mắn 3 %, Trấn Hải Thần ở đàn 0), không có Rồng. Mỗi pha thường có một
  Thần, đến lúc 60 s (cảnh báo 2044 lúc 56 s), **Thần Vàng hoặc Thần Bạc 50/50** (Q6). Mỗi lần Thần đến rút ở dòng ngẫu nhiên riêng
  `WorldRandom(seed, −2^34 − pha)`, nên mọi lượt rút có sẵn không đổi (cá đến, cá may mắn, `WorldGolden400.jsonl`). Thần lấy id cuối
  của pha, như Rồng.
  - **Thần Vàng (79)**: đường `ip` 1..12. Client đi đường `ip` hoặc `ip − 6`, lật theo ghế (`GoldenGod1999.js:42-49, 83-98`).
    `dur` = số khung của đường × 1000 / 30. Số khung path1..6 = 1904, 1869, 1614, 1602, 1618, 1990, đếm ở
    `SG/_frompack/GodCacheData_6beadcf9.json`; `dur` 53,4–66,3 s.
  - **Thần Bạc (39)**: hai điểm cùng độ cao y ∈ 200..520, từ ngoài mép trái tới ngoài mép phải màn rộng nhất (hoặc ngược lại);
    `dur` 45 s (`SilverGod1999.js:15-20`).
  - Thần ra trước khi pha hết (60 s + 66,3 s + biên 1,5 s < 180 s), nên không bao giờ bị 2022 `moveOutAllFishes` đuổi. Mỗi lúc chỉ có
    một Thần (`GodManager1999.js:23, 86-99`).
  - `WorldPlan.Dragon` (bool) thành `WorldPlan.Boss` (`RoomBoss`: None, Dragon, Frog, Gods). `BanCaRules` khẳng định Rồng chỉ ở phòng 3,
    Ếch hoặc Thần chỉ ở phòng 4. 400 phòng 4 = `Boss = Frog` (thế giới không đổi: ếch không phải cá của lịch).
  - Phòng 4 của 2400 đăng ký ở P4c, cùng lúc với bàn (§10.4): `PlanOf(Frog)` = thế giới phòng 1 với `Boss = Gods`.
    `BanCaRules.RoomOf(RoomBoss)` tra phòng theo boss (2400: `RoomOf(Gods)` = 4; `RoomOf(Frog)` = null). Từ P4a tới P4b, `PlanOf(Frog)`
    ném lỗi và sảnh trả 1002 {code:103}.
- **Mỗi phát vào Thần Vàng** [ẢNH, LEAD Q1–Q3]: rút một lần trên **6·10^8** = 100 × 10 000 × 600 (600 = BCNN các hệ số):
  - Món i rơi nếu số rút nằm trong vạch của nó: `vạch_i = %ngân sách_i × (r − 10 %) × 600 / hệ số_i`. Tổng món trả đúng (r − 10 %)
    của viên ở **mọi** r 0..10 000 (kiểm bằng số nguyên). Nhà cái trả món; hũ không đổi khi món rơi. HĐ ghi: "lead chốt 15/12, ảnh
    không ghi nguồn tiền món" (Q1).
  - Bảng món (Q2; ảnh: ô "Lên đến x10" = món 1–3, ô "Lên đến x100" = món 4–7). Cột "xác suất" tính ở r = 96 %:

    | ItemID | hệ số | % ngân sách món | xác suất mỗi phát |
    |---|---|---|---|
    | 1 | ×2 | 25 | 10,75 % |
    | 2 | ×4 | 20 | 4,30 % |
    | 3 | ×10 | 15 | 1,29 % |
    | 4 | ×20 | 12 | 0,516 % |
    | 5 | ×40 | 10 | 0,215 % |
    | 6 | ×60 | 10 | 0,143 % |
    | 7 | ×100 | 8 | 0,0688 % |

    Một phát rơi món với q = 17,2831 %; món trả 86 % (Q3: 86/10).
  - Không rơi món thì nổ hũ vàng với xác suất `min(1, 10 % × viên × 6·10^8 / (10 000 × hũ × vạch không món))`. Tính trên mọi phát, hũ
    trả đúng 10 % của viên.
  - Phần của hũ = min(1 000, r): r dưới 10 % thì hũ lấy hết và món không còn phần.
  - Câu "Đạn càng cao…" của ảnh nghĩa là đạn càng lớn càng góp nhiều và xác suất ∝ viên; KHÔNG nghĩa là hũ đầy thì dễ nổ hơn (Q5).
- **Mỗi phát vào Thần Bạc** [ẢNH]: nổ hũ bạc với xác suất r × viên / hũ (`BossJackpots.Pops`), như chặng cuối của ếch.
- **Hũ** [LEAD Q4, Q5, Q9]:
  - Hai hũ riêng của phòng 4: Thần Vàng (nền 10 000 000, đầy ở 80 000 000) và Thần Bạc (nền 2 000 000, đầy ở 10 000 000).
  - Mỗi viên của phòng góp **1 % + 1 %**, mỗi hũ 1 %.
  - **"Đầy ở X" là TRẦN** (Q5 = B): lô vẫn tính K = Σ⌊viên/100⌋. Trong giao dịch lô, với dòng hũ đã khoá, hũ chỉ nhận
    `min(K, X − số dư đọc dưới khoá)` (`BossJackpots.CappedContribution`). Phần còn lại ở lại nhà cái. Hũ đầy thì lô không ghi bút
    toán góp. X có **một nguồn**: cột `full_at` của `banca_jackpot` (bước P4b), và jpifn đọc từ cột đó.
  - Nổ thì một người thắng cả hũ (Q9). Tia không chạm Thần (Q8).
- **Mô phỏng** (`GodsTests`; 10^7 phát, r = 96 %):

  | Thần | viên / hũ | lần nổ | trả về | yêu cầu |
  |---|---|---|---|---|
  | Vàng | 100 000 / 10 000 000 | 10 084 | 95,82 % ± 0,17 % | mỗi món và hũ đúng tần suất, r trong 4σ |
  | Bạc | 10 000 / 2 000 000 | 48 128 (kỳ vọng 48 000 ± 874 ở 4σ) | 96,26 % | — |

## 3. Kiến trúc

| Tầng | Chỗ | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.BanCa` (mới) + `tests/Games.BanCa.Tests` | `BanCaRules` (luật theo bản, §2.6), `CatchOdds`, `FishPath`, `FishSchedule`, `BulletBook`, `IRandomSource` (dùng lại của họ khác nếu có sẵn) |
| Giao thức | `Platform.Protocol/BanCa/` | `BanCaWire` (mã lệnh, khoá dây viết tường minh), `BanCaFrames`; bộ mã MessagePack nhận float64 cho trường nguyên |
| Lưu + sổ cái | `Platform.Infrastructure/Games/BanCa/` | `BanCaSessionStore` (mở/mua vào, lô, nạp thêm, đóng/trả, quét), `BanCaDeskStore`, `BanCaHistoryStore`; `Reconciliation/LedgerReconciler.BanCa.cs` |
| Host | `Platform.GameHost/Games/BanCa/` | `BanCaHosting` (`/ws/banca`), `BanCaConnection` (khung, ping), `BanCaLobby` (1031, 1006), `BanCaDesk` (một bàn: thế giới, ghế, phát khung), `BanCaSeat` (một người: hàng lệnh, bộ ghi lô), `BanCaSweeper` |
| REST | trong `Cc30Rest` (một dòng) + `BanCaRest` | khoá `IPMaster88`; `/cc30/jackpothistory/fish/v2` (đợt H) |
| Admin | `Platform.Admin` + `web/src` | đợt I |

- **Không lease bàn.** Bàn sống ở host nào có socket của nó.
  - Thế giới là hàm của hạt giống, nên hai host cùng phục vụ một bàn (lúc đổi màu) thấy cùng đàn cá. DB phân xử cá chết (§5.3).
  - Bình thường chỉ một màu chạy (`VAN-HANH.md` §6).
- **`SIGTERM`:** ngừng nhận lệnh mới, chờ lô đang bay ra kết quả và ghi nốt lô chờ, rồi đóng socket theo đường xả chung. Không gửi `3000`, để client tự nối lại sang màu mới bằng cùng vé. Bàn và phiên ở DB.

## 4. Cổng gf (`/ws/banca`)

- **Một đường cho cả sảnh và bàn.** `IPMaster88` và `url` của 1006 cùng là `wss://<host>/ws/banca`.
  - Socket sảnh mang token `encodeURIComponent("<access>|5|1|1|1")`; socket bàn mang vé `bc1<32 hex>` ⇒ phân biệt bằng dạng token.
  - Đường cố định `/ws/banca` thắng đường bắt-tất `/ws/{endpoint}` của cổng realtime (luật định tuyến), nên không chạm `Realtime/**`. Bài test chứng minh.
- **Bắt tay:** đọc `Sec-WebSocket-Protocol`, xác thực (token sảnh theo dây của cổng, `IBanCaDialect`: Sunwin access token, đời B chữ ký
  socket; vé qua băm SHA-256 lưu ở dòng phiên), rồi `AcceptWebSocketAsync` với **đúng** chuỗi đó.
  - Sai token ⇒ vẫn nhận socket, gửi `3000 {code:2}` rồi đóng. Từ chối ngay lúc nâng cấp làm client thử lại 5 lần mới thôi.
- **Khung:** nhị phân, MessagePack map, khoá dây là hằng tường minh, không dựa chính sách đặt tên (`CLAUDE.md` §2).
  - Nhận float64 cho `bid`, `ag`, `bmul`, `mult`; đổi chính xác sang số nguyên, từ chối số lẻ.
  - Không bao giờ gửi `nil` cho trường tiền, không ext type.
- **Ping:** trả `3999` ngay ở vòng đọc, không xếp sau lệnh tiền.
- **Đá:** `2019` (không thao tác) hoặc `3000 {code}` trước khi đóng. Đăng nhập nơi khác ⇒ `3000 {code:1}` cho socket cũ.
- **Ngân sách lệnh:** 2005 theo `fs`, các lệnh khác như cổng chung (`PlayerBudgets`); vượt thì bỏ khung, không đóng socket.
- **Mã hoá:** chỉ MessagePack. Client gf không có chế độ JSON ⇒ quy tắc "cả hai mã hoá" của `CLAUDE.md` §4 áp như "mọi khung đi thật bằng MessagePack" (ghi rõ để soát khỏi hỏi).
- **Khung riêng từng bản** (`IBanCaWire` = `IBanCaDialect.Wire`; bàn lấy nó qua `BanCaServices.Wire`):
  - B4.3: `av` của 1001, `1007`, tin nổ hũ `1008` / `2036`, trả lời `2048`;
  - B4.4: `av` của ghế (2002 `lu`, 2003), 2002 (`Board`: đời B luôn có `lpf`), Rồng (`Dragon`: `ip` hay `isL`);
  - B4.5: REST lịch sử hũ (`JackpotHistoryPath`, `JackpotAsk`): Thiềm Thừ `/cc30/jackpothistory/fish/v2` với `roomType` + `betIDs`;
    Hải Thần `/jackpothistory/fish`, luôn hũ Rồng, `type` + `betIds`, dòng có `jpType` "GRAND".

  Thiềm Thừ (`BanCaThiemThuWire`) giữ nguyên byte cũ. Hải Thần (`BanCaHaiThanWire`, khung ở `BanCaHaiThanFrames`) theo
  `docs/cong/go88/HOP-DONG-BAN-CA.md` §2.1, §2.2, §4.4, §5, §6, §7, §9.

  Trường chỉ thế giới Hải Thần sinh ra thì ghi theo dữ liệu trong `BanCaFrames` chung: `mul` của cá may mắn, `lItm` của ô boss. Thế giới
  Thiềm Thừ không có dữ liệu đó nên byte không đổi. Khung 2007 `mnbi` của boss (`BanCaHaiThanFrames.MiniBossItem` / `MiniBossCaught`) chỉ
  dựng từ phần thưởng và con bắt ĐÃ GHI của lô. Mọi khung khác là `BanCaFrames`, chung hai bản.

### 4.1 Đã làm ở bước C (`Platform.GameHost/Games/BanCa`, `Platform.Protocol/BanCa`)

- **Nhận socket** (`BanCaHosting.ServeAsync`), theo khuôn cổng cc30:
  - chỉ nhận yêu cầu WebSocket (400 nếu không); hết chỗ hoặc host đang xả ⇒ 503 trước khi nâng cấp;
  - đọc đúng **một** subprotocol (`WebSocketRequestedProtocols`), `BanCaCredential.Read` phân loại: có `%7C` ⇒ sảnh (phần trước `|` đầu
    tiên là access token); `bc1` + 32 hex thường ⇒ vé bàn; còn lại ⇒ không hợp lệ;
  - kiểm danh tính **trước** khi nâng cấp, qua cửa DB của host, hạn 5 s (`RealtimeEndpoints.AdmissionBudget`):
    - sảnh: `IBanCaDialect.AdmitLobbyAsync` (bước B4.1) — Sunwin `IIdentityService.AuthenticateAccessTokenAsync`, đời B
      `AuthenticateSocketAsync`;
    - bàn: phiên theo băm vé phải còn mở **và** đăng nhập của phiên còn sống (`CheckLoginsAsync`) — vé không sống quá phiên lẫn
      đăng nhập;
  - luôn nhận với **đúng** chuỗi được đưa (`WebSocketAcceptContext.SubProtocol`), kể cả khi từ chối:
    - không xác thực ⇒ `3000 {code:2}` rồi đóng (`BanCaRefusal`);
    - DB không trả lời ⇒ đóng 1013 không lời (`BanCaClose`), client tự nối lại sau 2 s.
- **Truyền tải** (`BanCaConnection`): hàng gửi 256 khung, một vòng ghi; đóng = xả hàng trước rồi mới gửi khung đóng; khách không
  đáp khung đóng trong 5 s thì cắt. `3999` trả ngay ở vòng đọc. Khung chữ, khung không giải được, không có `requestId` nguyên ⇒
  đóng (1007). Quá 100 khung tức thì / 1 khung mỗi 25 ms ⇒ đóng: chỉ chặn lụt, ngân sách từng lệnh để bước E.
- **Sảnh** (`BanCaLobby`): lệnh xếp hàng 32, trả lần lượt ngoài vòng đọc.
  - `1031` ⇒ `1001` + `1007` (một nhóm). `nn` = tên hiển thị, `av` = `avatar_NN` như sảnh chính, `wl` = ví chính đọc từ sổ cái
    (lỗi thì ném, không bao giờ 0), `bc` = mức đạn phòng 3 (chỉ làm `betIDs` cho REST hũ), `jpif` 6 số 0 và `1007` mọi phòng 0
    cho tới bước H.
  - `1005` ⇒ `1005 {wl, toc, cr, jpif}`. `1010`, `2052` và lệnh lạ: bỏ, không trả.
  - `1006 {kind}`:
    1. chỉ phòng 1 tới bước H (phòng 3, 4, mã lạ ⇒ `1002 {103}`);
    2. công tắc đóng ⇒ `1002 {503}`;
    3. người chơi còn phiên mở (trang khác, hoặc trang của mình bỏ lại) ⇒ đóng và trả về trước;
    4. ghế: bàn đông nhất còn ghế, không có thì mở bàn mới (hạt giống 64 bit mật mã, thế giới bắt đầu 30 s trước);
    5. mở phiên với vé mới (thử lại tối đa 4 lần khi ghế bị người khác lấy):
       `None` ⇒ `1006 {url, tok, kind}` · thiếu tiền ⇒ `{106}` · công tắc đóng ⇒ `{503}` · trang khác vừa vào ⇒ `{300}` ·
       đăng nhập hết ⇒ `3000 {code:2}` · hết lượt thử ⇒ `{203}` · DB tạm hỏng ⇒ `{105}`.
- **Socket bàn** (`BanCaDeskSocket`): bước C chỉ giữ socket và trả ping; 3001/2001/2002 là bước D.
- **Đăng nhập hết** (`BanCaBus` trên bus cụm): bị đăng nhập khác thay ⇒ `3000 {code:1}`; lý do khác hoặc người chơi bị khoá ⇒
  `3000 {code:2}`. **Xả host:** đóng 1012 rải trong cửa sổ xả, không `3000` (client nối lại sang màu kia).
- **Quét phiên bỏ rơi** (`BanCaSweeper`, mọi host, 10 s một lần): phiên quá `held_until` (60 s sau 1006 và sau khi rớt socket)
  ⇒ đóng, hoàn đạn bay, trả ký quỹ về ví. Hai host cùng đóng một phiên gặp nhau ở khoá `banca:out:` ⇒ trả một lần.
- **`IPMaster88`** = `wss://<host>/ws/banca` trong `/cc30/config.json` (thêm một ô vào `Cc30Rest.RemoteConfig`), cùng gốc
  `Host` như các ô có sẵn.
- 🔴 **Đã biết, để bước E:** access token chỉ sống 15 phút và client chỉ làm mới khi một lời gọi HTTP lỗi
  (`base/r001/GameHTTPNetwork.ts:374-387`). Vào Bắn Cá bằng token cũ ⇒ `3000 {code:2}` ⇒ client về sảnh chính im lặng. Cách sửa
  đề xuất: vá client gia hạn token (như vá Lô Đề #2, `VA-CLIENT.md`) trước khi mở socket sảnh — cần chủ dự án duyệt, lead phát
  hành. **Đã làm:** vá client #31 (`c737416d`, nhánh `banca/token`; chủ duyệt 07/11) — sảnh gia hạn trước khi mở mọi game `cc30-*`; chờ lead
  phát hành.

## 5. Bàn và thế giới cá

### 5.1 Bàn
- Mỗi phòng (KindID 1/3/4) có nhiều bàn, mỗi bàn 4 ghế.
- `1006`: tìm bàn của phòng đó còn ghế (ưu tiên bàn đang có người thật), không có thì mở bàn mới (hạt giống 32 byte từ RNG mật mã, mốc = đồng hồ DB). Giữ ghế, mở phiên (§6.3), trả `1006 {url, tok, kind}`.
- Bàn không còn ai 10 phút thì đóng; hạt giống và dòng cá chết ở lại tới khi nén.

### 5.2 Khung thế giới (người kể của bàn, ở mọi host có socket của bàn)
- **Lần thả tới hạn** ⇒ `2006` (mảng trần), mỗi con mang `BuildTick` = lúc thả theo lịch.
  - Vua Cá xếp sau lính của nó.
  - Một khung gom các con thả trong 100 ms.
- **Đàn diễu hành** ⇒ `2022 {pkd, lf, skd}`. Hết đàn ⇒ `2028 {skd}`, rồi 2006 lại.
- **Đồng bộ lại** ⇒ `2002 {st, rd, lu}`, gồm:
  - mọi cá đang sống còn ≥ 1 s đời (đúng `BuildTick` và đường gốc);
  - nếu đang có đàn: `pkd`, `lpf` (ô chết gửi `fkd: −1`), `pttl` = mốc đàn;
  - `skd`.
- 2002 được gửi:
  - sau `3001` (vào bàn, nối lại);
  - sau `2038` (hiện lại app), bỏ qua 2038 tới khi đã nhận 2052 gần nhất;
  - không gửi khi người đó đang ẩn (client bỏ).

### 5.3 Cá chết — trọng tài là DB
- Phát trúng quyết "bắt" ⇒ bàn đánh dấu con cá **đang chết** (không ai khác bắt được nữa) và xếp vào lô của người bắn.
- Lô COMMIT xong (§7) ⇒ cá **đã chết**, phát `2007` cả bàn.
- Lô bị từ chối ⇒ cá **sống lại** (`2007` không bao giờ đi). Lô "không rõ" ⇒ giữ "đang chết" tới khi gửi lại cùng khoá ra kết quả.
- Dòng `game.banca_kill` khoá chính `(desk_id, fish_id)`, chèn `ON CONFLICT DO NOTHING` trong chính giao dịch lô.
  - Không chèn được (host khác đã giết con đó lúc đổi màu) ⇒ phát đó thành "trượt", tiền tính lại ngay trong giao dịch (§7 bước 4).
- Bàn đọc lại cá chết của chính nó mỗi 1 s (một truy vấn theo chỉ mục) để thấy cá do host khác giết.
- Host mới dựng bàn ⇒ thế giới từ hạt giống + mốc, cá chết từ `banca_kill`.

### 5.4 Ghế
- `2003` cho người đã ngồi khi có người mới.
- `2008 {staId}` cho cả bàn, **kể cả người rời**, khi:
  - rời bàn;
  - hết hạn giữ ghế lúc mất mạng (60 s, Q10);
  - bị đá vì không bắn 5 phút (Q10; gửi `2019` trước).

### 5.5 Đã làm ở bước D (`BanCaDesk`, `BanCaDesks`, `BanCaNarration`, `BanCaDeskSocket`)

- **Kể thế giới là hàm thuần** (`BanCaNarration`): từ `FishSchedule` (hạt giống của bàn), mốc thế giới (`world_started_at`, đồng
  hồ DB) và tập cá đã chết.
  - `Between(từ, tới)`: 2022 khi đàn bắt đầu trong khoảng; 2028 khi pha thường sau đàn bắt đầu; một 2006 cho mọi con đến trong khoảng
    (`bt` = mốc + thời điểm đến, đường gốc, `tf`/`etf` 0). Cá đã chết trước khi đến (host khác bắt) không kể.
  - `Room(lúc)` cho 2002: pha thường ⇒ mọi con đang bơi còn ≥ 1 s đường, chưa chết, giữ `bt` và đường gốc, `pkd` −1; pha đàn ⇒
    `lf` rỗng, `pkd`, `lpf` (ô đã chết −1), `pttl` = mốc đàn.
  - Mã cá không theo thứ tự thời gian (cá trong đàn nhỏ đến sau con có mã lớn hơn): kiểm "kể đúng một lần, đúng nhịp chứa thời
    điểm đến", không kiểm theo thứ tự mã.
- **Bàn trên một host** (`BanCaDesk`): mở khi socket đầu tiên của bàn ngồi xuống ở host này; nghỉ khi không ai ngồi 1 phút.
  - Mỗi socket có mốc "đã kể tới" riêng: người vào giữa nhịp không nhận lại con đã có trong 2002 của mình.
  - Mỗi giây đọc lại DB: ghế đang mở (kèm tên hiển thị, số ký quỹ) và cá đã chết từ pha trước trở đi (khoá `(desk_id, fish_id)`).
    Ghế mới ⇒ 2003 cho người khác; ghế mất (người rời ở host khác, quét đóng phiên) ⇒ 2008 cho cả bàn, kể cả socket của ghế đó.
  - Giữ ghế: gia hạn `held_until` 20 s một lần khi socket còn ở đây; socket rời ⇒ giữ thêm 60 s từ lúc rời.
  - Một nhịp 100 ms cho mọi bàn của host (`BanCaDesks`); nhịp của một bàn lỗi thì nhịp sau làm lại, mốc của socket không nhích.
- **Socket bàn** (`BanCaDeskSocket`), lệnh xếp hàng 32, làm lần lượt:
  - `3001` ⇒ ngồi: đọc ghế và cá chết ngay, `2001` (`staId`, `dId`, `bc`, `kind`, `fs` [0,15; 0,25], `tgt` 5, `lItm` [], `toc`, `cr`,
    `jpif`) rồi `2002`. Phiên đã đóng từ lúc nhận vé ⇒ chỉ `2008` của ghế mình (client về sảnh). Socket mới của cùng phiên thay socket cũ.
  - `2008` ⇒ đóng phiên (trả ký quỹ về ví) rồi `2008 {staId}` cho cả bàn, kể cả người rời.
  - `2052` ⇒ không kể gì nữa; `2038` sau `2052` ⇒ một `2002` đầy đủ.
  - `2800`, và bắn/trúng cho tới bước E: bỏ.
  - Lỗi tạm của DB ⇒ `2029 {105}`; lỗi khác ⇒ `2029 {300}`.
- **Chưa làm (để sau):** đóng bàn trống (bàn được dùng lại, thế giới chạy mãi; mã cá tăng theo pha nên không trùng); khung 2007 chéo
  host lúc đổi màu (người xem ở host kia thấy cá chết trễ: chấp nhận, chỉ trong lúc đổi màu).

## 6. Đường tiền (`CLAUDE.md` §3)

### 6.1 Chọn mô hình — số đo trước khi chốt

**Số đo sổ cái** (độ trễ một lần ghi, COMMIT gồm cả, fsync bật):

| Nơi | Kịch bản | 1 luồng | 4 luồng | 8 luồng | 16 luồng | 32 luồng |
|---|---|---|---|---|---|---|
| VPS (P4-R2, `THIET-KE-P4.md:1489`) | mọi giao dịch khoá một dòng chung | p50 4,77 / p99 9,42 ms | | p50 34,6 / p99 69,3 | | p50 118 / p99 630 |
| VPS | chuyển tiền giữa tài khoản ngẫu nhiên | 351/s | | 1.517/s | | 1.682–1.917/s |
| Máy viết mã, 07/11 (`LedgerBenchmarkTests`, PG 18.6) | khoá một dòng chung | 147/s · 6,6 / 11,9 | 153/s · 24,3 / 54,0 | | 170/s · 94,8 / 159,2 | |
| Máy viết mã, 07/11 | ngẫu nhiên | 265/s · 3,6 / 7,5 | 1.145/s · 3,3 / 6,2 | | 1.641/s · 9,0 / 28,8 | |

⇒ Mọi giao dịch khoá chung `house_capital` thì **trần ~150–270/s cho mọi game cộng lại**. Không có dòng chung thì sổ lên ~1.600/s.

**Ba mô hình:**

| | **A — ký quỹ phiên (đề xuất)** | B — trừ thẳng ví chính | C — ký quỹ phiên + quỹ nhà theo phiên |
|---|---|---|---|
| Vào bàn | ví chính → ký quỹ (toàn bộ ví) | — | như A; nhà cái → quỹ phiên |
| Mỗi lô | ký quỹ ↔ `house_capital` (ròng) | ví chính ↔ `house_capital` | ký quỹ ↔ quỹ phiên: **không dòng chung** |
| Rời bàn | ký quỹ → ví chính | — | như A; quỹ phiên → nhà cái |
| Dòng bị khoá mỗi lô | ký quỹ của mình + `house_capital` | ví chính + `house_capital` | chỉ hai tài khoản của phiên |
| Đẩy số dư sảnh chính | chỉ lúc vào và rời | mỗi lô (phải loại kiểu tham chiếu 30 khỏi bộ đẩy) | như A |
| Ví bị game khác tiêu giữa lô | không: ký quỹ chỉ của Bắn Cá | có: lô thấy thiếu tiền sau khi đạn đã bay | không |
| Trần (5 lô/s/người) | ~30–50 người bắn liên tục, chung trần với mọi game | như A | ~300 người |
| Cần thêm | kiểu 72 | không cần kiểu mới | kiểu 72 **và một kiểu nữa** (lead cấp) |

**Đề xuất A** (Q4). Lý do:
- tiền rủi ro nằm ở tài khoản có tên (ký quỹ phiên);
- mỗi lô không chạm ví chính ⇒ không đẩy số dư sảnh 5 lần/s, không đua với game khác của cùng người;
- đúng đề xuất của prompt.

Sandbox có 1–5 người, nên trần A chỉ dùng 2–10%. Có ngày cần nhiều người thật thì sang C: đổi chỗ khoá, không đổi lược đồ phiên.

**Đổi lại:** trong lúc ngồi bàn, ví chính về 0 (toàn bộ ở ký quỹ). Có tiền mới vào ví chính trong lúc đó (game khác trả thưởng) thì khi ký quỹ không đủ một phát nhỏ nhất, server **tự nạp thêm** từ ví chính (một giao dịch, §6.3).

### 6.2 Tài khoản và tham chiếu
- `ledger.account_kind (72, 'ban_ca_session_escrow', false, false)`; `AccountKind.BanCaSessionEscrow = 72`; một ký quỹ mỗi phiên, chủ = `game.banca_session.id`.
- `LedgerReferenceKind.BanCaSession = 30`: mọi giao dịch của phiên (mua vào, lô, nạp thêm, trả về).
- Hũ phòng 3/4 (đợt H): `JackpotReal` (40), chủ `400·10⁹ + KindID`, như Trên Dưới. Không cần kiểu mới.

### 6.3 Các giao dịch (bước B, `BanCaSessionStore`; dòng game ghi trong cùng giao dịch với tiền)

| Việc | Lời gọi sổ cái | Khoá chống trùng | Bút toán (tổng 0) | Ghi trong cùng giao dịch |
|---|---|---|---|---|
| Vào bàn (1006) | `PostWithinLockedAsync` [ví chính, ký quỹ] | `banca:in:<phiên>` | ví chính `−B`, ký quỹ `+B` (B = toàn bộ ví đọc dưới khoá, ≥ mức nhỏ nhất của phòng) | dưới khoá ví: chưa có phiên mở (`AlreadyOpen`), đăng nhập còn sống; `INSERT` phiên chỉ khi công tắc mở |
| Lô `n` | `PostWithinAsync`: dòng phiên khoá trước, tài khoản khoá lúc ghi bút toán | `banca:b:<phiên>:<n>` | ký quỹ `−S + W + R`, `house_capital` `+S − W − R` (S tiền bắn, W tiền thắng, R tiền hoàn) | khoá phiên; mỗi viên đạn một dòng; cá chết; hoàn; dòng lô **cuối cùng** (kèm `intent_hash`); `UPDATE` phiên `batch_seq = n WHERE batch_seq = n−1 AND status = 1` (đúng 1 dòng) |
| Lô ròng 0 | giao dịch thường (sổ cái không nhận giao dịch 0 đồng) | — (dấu là `intent_hash` của dòng lô) | — | như dòng trên |
| Nạp thêm `k` | `PostWithinLockedAsync` [ví chính, ký quỹ] | `banca:up:<phiên>:<k>` | ví chính `−T`, ký quỹ `+T` (T = toàn bộ ví dưới khoá) | `UPDATE` phiên `top_ups += T, top_up_count = k WHERE top_up_count = k−1` |
| Đóng | `PostWithinAsync` | `banca:out:<phiên>` | nhà cái `−R`, ký quỹ `R − P`, ví chính `+P` (P = tổng của phiên + R) | khoá phiên; hoàn mọi đạn còn bay (một lô cuối); `UPDATE status 1 → 2 … WHERE status = 1 AND batch_seq = …` |
| Đóng phiên không còn gì | giao dịch thường | — | — | như dòng trên |

- **Dưới khoá dòng phiên, tổng của phiên LÀ số dư ký quỹ.** Mọi giao dịch đổi ký quỹ đều ghi dòng phiên trong cùng giao dịch, nên
  `buy_in + top_ups − staked + won + refunded` luôn bằng số dư ký quỹ. Lô và lần đóng quyết trên tổng đó, không đọc bảng sổ cái.
  - Ký quỹ thiếu so với tổng ⇒ sổ cái từ chối (số dư không âm) — đóng.
  - Ký quỹ thừa (chỉ có thể do lỗi) ⇒ phần thừa nằm lại ký quỹ, không trả ra; đối soát (bước G) báo.
  - `CHECK ck_banca_session_holds` giữ tổng không âm — đột biến M7 cho thấy nó chặn trước cả sổ cái.
- **Thứ tự khoá.** Lô, đóng: dòng phiên → ký quỹ → nhà cái (id tăng dần). Vào bàn, nạp thêm: ví chính → ký quỹ → dòng phiên.
  - Nạp thêm không bao giờ chạy cạnh lô hay lần đóng của cùng phiên: ghế làm tuần tự, quét chỉ đóng phiên bỏ rơi.
    Có lỡ thì PostgreSQL phát hiện khoá chết và sổ cái chạy lại giao dịch bị chọn.
  - Lý do: bản đầu khoá `house_capital` ngay đầu giao dịch (như slot) ⇒ dòng nhà cái bị giữ suốt mười lệnh SQL của lô ⇒ đo B1
    thấy 4 người × 150 ms đã nghẽn (§6.4). Giờ dòng nhà cái chỉ bị giữ từ lúc ghi bút toán tới hết COMMIT.
- Ký quỹ mở **trước** giao dịch vào bàn (để khoá được). Bị từ chối ⇒ để lại tài khoản rỗng không chủ — bước F (V341) dọn.
- **Khoá và nội dung dựng NGOÀI vòng thử lại.** Trước lời gọi đầu tiên, lô đã cố định: đạn bắn, phát trúng đã quyết bằng RNG
  (kể cả hệ số), đạn hoàn. Intent ghi đủ các giá trị đó; `intent_hash` = SHA-256 của intent, ghi ở dòng lô.
  - Kết quả không rõ ⇒ gửi lại **cùng lô** (rule 10). Đã áp — dù qua sổ cái hay giao dịch thường — thì khoá sổ cái hoặc
    `intent_hash` nhận ra nó, kết quả đọc lại từ các dòng, không ghi lần hai.
  - Cùng số khác nội dung ⇒ `Stale` (sổ cái: `IdempotencyConflictException`, ghi Warning), không bao giờ bù.
  - Lô tới sau khi phiên đã đóng ⇒ `Closed` (kể cả khi lần đóng đã ghi lô cuối dưới đúng số đó).
- **Trần số.** Mức đạn ≤ `CatchOdds.MostBet` = 900.719.925.474; một con trả ≤ `CatchOdds.MostMultiplier` = 10.000 viên ⇒ tiền một
  con luôn ≤ 2⁵³ − 1 (rule 13), lô không bao giờ hỏng giữa chừng vì phép nhân. `CHECK` ở `banca_room`, `banca_bullet`,
  `banca_kill` giữ cùng trần.
- Chỉ báo ra ngoài (`2007` bắt, `2037`, `2014`) **sau COMMIT** (rule 19). Sau COMMIT chỉ xếp khung vào hàng gửi: không gì ném lỗi,
  không xin kết nối thứ hai.
- Bản sao số dư trong RAM của ghế (để xét "còn bắn được") lấy từ `Escrow` của kết quả lô, làm mới sau **mọi** lô, cả đường lỗi
  (rule 12).

### 6.4 Khi nào xả lô — và số đo B1
- Có phát trúng chờ ⇒ xả sau 150 ms kể từ phát chờ đầu. Chỉ có phát bắn ⇒ 300 ms. Đủ 64 lệnh ⇒ xả ngay.
- Rời, đồng bộ lại, đóng phiên ⇒ xả ngay.
- Mỗi ghế một lô đang bay; lô sau đợi lô trước ra kết quả.
- Với tự bắn 0,15–0,25 s một phát: ~3–5 lô/s một người, mỗi phát trúng chờ thêm trung bình ~90 ms trước khi cá chết trên màn.

**Đo B1** (`BanCaBatchBenchmarkTests`, `BANCA_BENCH=1`; máy viết mã 07/11, PG 18.6 cổng 55433, fsync bật). Mỗi người một lô theo
nhịp; độ trễ tính từ lúc lô **đến hạn** tới khi có kết quả (lô phải đợi lô trước của mình hay đợi khoá thì hiện ra). Mỗi lô bắn
một viên 100 và trúng viên của lô trước, cứ hai phát trúng thì một phát bắt (cá ×2). Luật viết trước khi đo: **4 người, nhịp
150 ms ⇒ p99 ≤ 30 ms**.

| Lần | Người × nhịp | lô/s | p50 | p99 | max |
|---|---|---|---|---|---|
| 1 — khoá nhà cái từ đầu giao dịch | 4 × 150 ms | 26,8 | 12.065 ms | 25.692 ms | 25.780 ms |
| 1 | 16 × 100 ms | 160 | 3.729 ms | 9.344 ms | 9.430 ms |
| 3 — khoá nhà cái lúc ghi bút toán, máy yên | 1 × 150 ms | 6,7 | 12,6 ms | 50,2 ms | 50,2 ms |
| 3 | **4 × 150 ms** | 26,8 | 14,2 ms | **26,8 ms** | 28,8 ms |
| 3 | 4 × 100 ms | 40 | 13,5 ms | 22,7 ms | 72,4 ms |
| 3 | 16 × 100 ms | 160 | 22,1 ms | 43,0 ms | 184,9 ms |
| 3 | 16 × 150 ms | 107 | 24,6 ms | 262,0 ms | 407,7 ms |

- Lần 2 (cùng mã với lần 3, khi cụm có bộ test của phiên khác đang chạy): 4 × 150 ms p99 86 ms; 1 người một mình p99 52–125 ms
  ⇒ nhiễu của máy dùng chung cùng cỡ với số cần đo. Số tuyệt đối chỉ có nghĩa trên máy đo.
- Kết luận: luật đạt ở lần máy yên; lô của 16 người bắn liên tục (160 lô/s) giữ p50 ~22 ms. Nhịp xả 150/300 ms giữ nguyên.

### 6.5 Số dư hiển thị
Sau mỗi lô COMMIT, gửi theo thứ tự (hợp đồng §8.1):
1. `2007` các con bắt được (cả bàn);
2. `2037 {staId, wl = ký quỹ sau lô}` (cả bàn).

Lô có phát bị từ chối vì không đủ tiền ⇒ thêm `2029 {code:205}` cho người đó.

## 7. Một lô đi thế nào

1. **Ngoài giao dịch, trong ghế** (một hàng lệnh mỗi người):
   - 2005 qua kiểm §2.5 ⇒ ghi "đạn chờ trừ", phát 2005 cho người khác ngay (chỉ là hình, không phải báo thành công về tiền).
   - 2007 ⇒ kiểm đạn (đã trừ hoặc đang chờ trừ trong lô này, chưa xong) và cá (sống, trong đời, không "đang chết") ⇒ cần gạt rồi RNG ⇒ "bắt" (cá thành "đang chết") hoặc "trượt".
2. **Cố định lô `n`:** danh sách lệnh theo thứ tự tới, khoá `banca:b:<phiên>:<n>`, intent ghi đủ mọi giá trị, `intent_hash` = SHA-256.
3. **`PostWithinAsync`** (lô có thể đổi tiền) hoặc giao dịch thường (chỉ có trượt): không khoá tài khoản nào trước phần việc.
4. **Trong giao dịch** (`ApplyAsync`, chung cho hai đường):
   - (a) Khoá dòng phiên (`FOR UPDATE`), kèm dòng lô cùng số nếu có: cùng `intent_hash` ⇒ đã áp, đọc lại; phiên đóng ⇒ `Closed`;
     số lô khác `n − 1` hoặc dòng lô khác nội dung ⇒ `Stale`. Tổng của phiên = số dư ký quỹ (§6.3).
   - (b) Phát bắn theo thứ tự với số dư chạy: mức ngoài `1..MostBet`, mã đạn đã dùng, hoặc thiếu tiền ⇒ từ chối; còn lại thành
     dòng `banca_bullet` (một viên một dòng).
   - (c) Phát trúng: đạn phải đang bay. Trượt ⇒ `outcome = 1`. Bắt ⇒ `INSERT banca_kill … ON CONFLICT (desk_id, fish_id) DO
     NOTHING` trước, không chèn được (người khác đã bắt và COMMIT) thì thành trượt; rồi `outcome = 2`. Đạn không bay ⇒ bỏ (`Void`).
   - (d) Hoàn: đạn còn bay ⇒ `outcome = 3`.
   - (e) `INSERT banca_batch` (đếm và tổng của lô, `intent_hash`), rồi `UPDATE` phiên có điều kiện số lô (đúng 1 dòng).
   - (f) Ròng 0 ⇒ đường sổ cái lùi lại, đường thường chạy; ngược lại cũng vậy (tối đa 4 lần chuyển). Còn lại trả bút toán ròng;
     sổ cái khoá ký quỹ rồi nhà cái lúc ghi.
5. **COMMIT** ⇒ cá "đang chết" thành "đã chết"; xếp `2007` + `2037` (+ `2029 {205}`) vào hàng gửi.
6. **Lỗi:**
   - Bị từ chối (bất biến, thiếu tiền ở cấp sổ cái) ⇒ cá sống lại; ghế đọc lại số dư ký quỹ; báo lỗi theo mã; ghi Error. Lỗi DB tạm (`DatabaseWork.IsTransient`) thì ghi Warning.
   - Không rõ ⇒ gửi lại cùng khoá tối đa 3 lần. Vẫn không rõ ⇒ ghế dừng nhận lệnh, `3000 {code:503}`. Phiên ở DB; lần vào sau đọc `batch_seq` để biết lô đã áp hay chưa.

### 7.1 Đã làm ở bước E (`BanCaSeat`; `BanCaDesk.Decide`)

- **Ghế bắn** sống theo **phiên** (không theo socket): socket mới của cùng phiên dùng lại ghế cũ, đạn đang bay được hoàn vì client
  vừa nhận 2002. Ghế mới đọc phiên (ký quỹ, số lô) và đạn DB còn bay — hoàn chúng ở lô đầu.
- **2005** xét ngay trên vòng đọc, trong RAM: `BulletBook` (mức phòng có, nhịp ≥ 25 ms, ≤ 24 viên bay, mã chưa dùng), rồi
  ký quỹ trừ các phát chưa trừ tiền phải đủ. Nhận ⇒ vào lô, chuyển 2005 cho các ghế khác (`staId`, `ag` nguyên số, `bmul`, `lfid`,
  `bid`, `fty`). Thiếu tiền ⇒ đạn bị từ chối, ghế thử **nạp thêm** từ ví chính; không có gì ⇒ `2029 {205}` (một lần cho tới khi ví tăng).
  Đạn có `sid` (súng kỹ năng): bước G, H.
- **2007** xét ngay: đạn còn bay (mức là của chính viên đạn); con cá thuộc thế giới bàn, trong cửa sổ trúng, chưa chết, chưa "đang chết", loại
  bắn thường được (cá đặc biệt: G; boss: H) ⇒ `CatchOdds` trên RNG mật mã với RTP của phòng. Bắt ⇒ cá "đang chết" ở host này tới
  khi lô ra kết quả. Con không hợp lệ ⇒ phát trượt (đạn vẫn đã dùng).
- **Lô:** xả khi phát trúng đầu chờ 150 ms, phát bắn đầu chờ 300 ms, đủ 64 lệnh, hoặc ngay khi được yêu cầu (2002, rời, xả host);
  một lô một lúc. Kết quả không rõ ⇒ ghi lại **đúng lô đó** (lùi 200 ms, gấp đôi, tối đa 5 s, 8 lần); vẫn không rõ ⇒ `3000 {503}`,
  phiên để quét đóng theo DB.
- **Sau COMMIT** (chỉ xếp khung): mỗi con bắt được ⇒ `2007 {fid, staId, grw, bmul, wl}` cả bàn; rồi `2037 {staId, wl = ký quỹ}`
  cả bàn nếu lô đổi tiền. Bắt mà thua cuộc đua (host khác ghi trước) ⇒ trượt, cá hết "đang chết". Trượt không gửi gì.
  Bài kiểm: trigger tạm trên `game.banca_kill` làm mọi lô có cá chết hỏng lúc ghi ⇒ 2 s ghi lại không một `2007` nào đi; gỡ
  trigger ⇒ lô vào ở lần ghi kế, `2007` đi đúng các con trong DB, mỗi con một lần (M10).
- **2002 gửi cho người chơi** (ngồi xuống lại, hiện app) ⇒ client bỏ mọi đạn đang bay ⇒ ghế hoàn: phát chưa ghi (cùng lô, ròng 0),
  đạn đã trừ chưa trúng, và đạn của lô đang ghi khi lô đó trừ xong. Hoàn được quyết **trước** khi gửi 2002: phát client bắn sau
  2002 là của nó, không bị hoàn nhầm.
- **Socket gắn với ghế trước khung đầu tiên** (2001/2002), dưới khoá bàn: client bắn ngay khi có 2002. Bản đầu gắn sau lệnh giữ ghế
  (một lần gọi DB) ⇒ phát tới trong khoảng đó bị bỏ im lặng — bài hoàn đạn qua socket bắt được.
- **`mult` của 2007 không xét:** phát trúng luôn tính theo mức của chính viên đạn (§2.5; kho trả theo `bet` của dòng đạn).
- **Đá ghế im:** không bắn `IdleKick` (5 phút, Q10) ⇒ `2019`, ghế ghi nốt, đóng phiên, `2008` cả bàn.
- **Rời (2008):** ghế ghi nốt lô chờ rồi mới đóng phiên — phát bắt đã quyết vẫn được trả.
- **Xả host:** bàn tham gia xả **trước** sổ socket: mọi ghế ghi nốt rồi dừng; phiên còn mở, client nối sang màu kia bằng vé.
- Thứ tự khoá: khoá ghế rồi khoá bàn; bàn không bao giờ gọi vào ghế khi đang giữ khoá của mình (gom ra ngoài rồi mới gọi).

## 8. Kịch bản hỏng

| Kịch bản | Xử lý | Bài test (PostgreSQL thật trừ khi ghi khác) |
|---|---|---|
| Mất câu trả lời lô sau COMMIT | Gửi lại cùng khoá ⇒ `AlreadyApplied`, đọc lại kết quả; không tiền lần hai | `A_batch_applied_twice_moves_money_once` |
| Giết phiên DB ở từng điểm của lô | Rollback: phiên, lô, cá chết, ký quỹ nguyên vẹn; gửi lại cùng khoá áp đúng một lần | `A_batch_killed_anywhere_applies_nothing_and_the_same_key_applies_it_once` (`pg_terminate_backend`, `FaultInjector`) |
| Hai lô cùng số (hai socket, hai host) | Điều kiện `batch_seq` ⇒ một lô 0 dòng, rollback | `Two_batches_with_one_number_apply_one` |
| Hai người cùng bắt một con | Khoá chính `(desk_id, fish_id)` ⇒ một người được trả, người kia thành trượt, sổ cân | `One_fish_pays_once_across_sessions` (song song 200 lần) |
| Một viên đạn trúng hai lần, hoặc vừa bắt vừa hoàn | `UNIQUE (session_id, bullet_id)` trên cá chết + kiểm trong luật + đối soát | `A_bullet_resolves_once` |
| Trúng bằng đạn chưa trả tiền | Đạn chưa trừ không bao giờ vào ngả "bắt"; đạn trừ không được thì phát trúng của nó bị bỏ | `A_hit_of_an_unpaid_bullet_pays_nothing` |
| Cá đã chết, hết đời, chưa thả | Không "bắt" | thuần + `Dead_or_gone_fish_cannot_be_caught` |
| Hai 1006 cùng lúc | Chỉ mục duy nhất một phiên mở mỗi người ⇒ một phiên, một lần mua vào | `Double_entry_opens_one_session` (10 luồng) |
| Socket rơi giữa bàn | Ghế giữ 60 s. Nối lại cùng vé ⇒ 3001 ⇒ `2002` + hoàn đạn bay dở. Quá hạn ⇒ xả, hoàn, trả về ví | `A_dropped_socket_comes_back_to_its_seat_and_wallet`; `An_abandoned_seat_pays_back_its_escrow` |
| Host chết giữa phiên | Lô chưa COMMIT mất cả phần trừ lẫn phần thắng (nhất quán). Host mới dựng bàn từ hạt giống + cá chết; phiên vẫn mở; quét đóng phiên bỏ rơi | `A_new_host_rebuilds_the_same_world`; `Sweeper_closes_abandoned_sessions` |
| Đổi màu (xanh/lam) | Cả hai host thấy cùng thế giới; DB phân xử cá chết; client nối lại sang màu mới cùng vé | gộp vào hai bài trên |
| Ẩn rồi hiện app | 2052 bỏ qua; 2038 ⇒ xả lô, hoàn đạn bay dở, `2002` | `Showing_again_resyncs_and_refunds_the_bullets_in_flight` |
| Không bắn 5 phút | `2019`, xả, hoàn, trả về ví, `2008` cho người khác | `An_idle_seat_is_sent_away_and_paid_back` (đồng hồ tiêm) |
| Không đủ tiền | Lô từ chối phát bắn, `2029 {205}`, `2037` đúng | `A_shot_beyond_the_escrow_is_refused` |
| Ví chính có tiền mới | Ký quỹ dưới mức nhỏ nhất ⇒ nạp thêm một lần | `An_empty_escrow_tops_up_from_the_main_wallet` |
| Đọc lỗi trên đường tiền | Ném, không trả mặc định 0 (rule 20); đọc cần gạt lỗi ⇒ RTP mặc định, không ép (rule 16) | `A_lever_read_failure_keeps_the_default_odds` |
| Công tắc đóng | 1006 ⇒ `1002 {503}`; người đang ngồi chơi tiếp tới khi rời | `A_closed_switch_refuses_entry_and_lets_seated_players_finish` |

## 9. Cá đặc biệt và súng kỹ năng (đợt G)

Hợp đồng §9. Mọi phát kỹ năng đều trong lô của chủ súng, cùng một giao dịch.

| Tính năng | Cách làm | Tiền |
|---|---|---|
| **Mực Laser (27)** | 2007 bắt 27 mang `sid: 1` ⇒ ghi quyền laser vào phiên (một phát, 24 giờ như ảnh tính năng). 2014 lên: server lọc `lf` (cá sống, trong đời), quyết từng con bằng xác suất của súng; luôn trả 2014 cho cả bàn | Không trừ tiền; thắng theo mức của phát bắt Mực |
| **Cá Bom (43)** | 2007 bắt 43 ⇒ server chọn cá quanh vị trí bom tại thời điểm đó (theo đường bơi), tổng hệ số ≤ ngân sách bom; ngay sau đó đẩy `2014 {sid:5}` | Thắng của bom gồm vào `m` khi xét phát trúng cá 43 (§2.2) |
| **Vua Cá (911) + lính 11** | Thả cùng lính; mỗi phát trúng không bắt được làm `PayOut` tăng (`2055`) tới x268; bắt được ⇒ `lf` gồm mọi lính còn sống | `m` = `PayOut` hiện tại + Σ lính sống |
| **Cá Đầu Đàn + âm dương** | Đàn kiểu 4 (59 ô); bắt đầu đàn ⇒ `lf` cá theo; `2032` dựng lại một nhóm khi nó bị diệt hết | `m` = đầu đàn + cá theo còn sống |

**Mô phỏng RTP gồm các tính năng** (≥ 10⁷ phát, ±1σ báo cáo). Hệ số Mực Laser, Cá Bom, ngân sách bom, luật tăng `PayOut`: chủ dự án chốt (Q6).

### 9.1 Luật đợt G — **chủ dự án duyệt theo đề xuất 2026-11-07** (Q6)

Nguồn duy nhất trong client là ảnh `Info_TinhNang.png` (chỉ có lời) và `Info_HSC.png` (hàng "Cá đặc biệt": ×4 · ×6 · ×8 · ×16 · ×30).
Ảnh nói: Cá Bom "có cơ hội hạ gục toàn bộ cá trên màn hình"; laser "trong 30 giây … có khả năng hạ gục nhiều cá trong tầm bắn …
giữ súng trong 24h"; Vua Cá "hệ số tăng mỗi khi bị trúng đạn (tối đa x268) … tiêu diệt toàn bộ cá lính còn lại"; Cá Đầu Đàn "hạ gục
tất cả cá nhỏ còn lại trong đoàn". Bom và laser **không** đụng cá tính năng đặc biệt, Thiềm Thừ, Rồng. Con số dưới đây là đề xuất.

| Cá | Đề xuất | Xác suất bắt mỗi phát trúng (RTP 96 %) |
|---|---|---|
| **Mực Laser 27** | Bản thân ×50, cho súng laser. Laser có **ngân sách ×100** mức đạn đã bắt Mực: cá trong tia (client gửi), theo thứ tự client gửi, chết lần lượt khi tổng hệ số còn ≤ ngân sách (con vượt thì bỏ qua, xét con sau); trả tổng cá chết, ngân sách thừa mất. Bắn trượt hết thì không được gì. Súng giữ 24 h cả khi rời phòng | 0,96 / (50 + 100) ≈ 0,64 % |
| **Cá Bom 43** | Bản thân ×30. Khi nổ, server **rút ngân sách đều trong ×100 – ×500** mức đạn; cá thường đang hiện trên màn chết theo thứ tự ngẫu nhiên khi tổng còn ≤ ngân sách. Ngân sách đủ lớn ⇒ cả màn chết | 0,96 / (30 + 300) ≈ 0,29 % |
| **Vua Cá 911 + 8 lính (cá 11, ×18)** | Hệ số Vua bắt đầu **×50**, mỗi phát trúng không bắt được (của bất kỳ ai) **+1**, tối đa ×268 (`2055` cho cả bàn). Bắt Vua ⇒ trả hệ số hiện tại + ×18 mỗi lính còn sống, lính chết theo. Lính bắn riêng được như cá ×18 | 0,96 / (hệ số Vua lúc đó + 18 × lính còn sống) — đúng 96 % từng phát |
| **Cá Đầu Đàn 90 · 91 · 92 · 96 · 910** | Hệ số theo ảnh ×4 · ×6 · ×8 · ×16 · ×30, mỗi con dẫn đàn của nó (20 × cá ×2 · 14 × ×3 · 10 × ×4 · 5 × ×8 · 3 × ×15) trong **đàn diễu hành kiểu 4** (59 ô, có Âm 22 và Dương 31), thêm vào vòng xoay đàn 0–3. Bắt đầu đàn ⇒ cá trong đàn còn sống chết theo, trả cả. Đàn bị diệt hết thì hết (không dựng lại bằng `2032`) | 0,96 / (đầu đàn + tổng cá theo còn sống) — đúng 96 % |

- Laser và bom trả **tổng cá thật sự chết** (không quá ngân sách): RTP của Mực, Bom tính theo ngân sách đầy (trường hợp xấu nhất cho
  nhà cái) nên thực tế ≤ 96 %, phần thiếu phụ thuộc người ngắm laser và mật độ cá lúc nổ.
- Cá chết theo (bom, laser, lính, cá theo) do DB phân xử như mọi con: con nào người khác đã bắt trước thì không trả.
- Hàn Băng vẫn để sau đợt J (Q11).
- Kỹ thuật (agent tự chọn): migration V342 cho cá chết theo, quyền laser 24 h, trạng thái Vua Cá; admin dời sang V343, hũ V344.

### 9.2 Đã làm ở bước G

- **Luật thuần** (`SpecialFish`, `CatchOdds.CatchesWorth`, `Parades.Of(4)`): mỗi phát trúng cá đặc biệt quyết theo **giá trị cả cụm**
  (của nó + thứ nó kéo theo) với xác suất đúng rtp / (10000 · giá trị). Vua và đầu đàn: đúng 96 % từng phát; Mực, Bom: ≤ 96 % (ngân sách
  có thể thừa). Mô phỏng 10⁷ phát cả cơ cấu phòng 1: **95,86 % ± 0,13 %**, ngân sách thừa 0,05 % tiền đặt.
- **Lịch thả cá**: Vua Cá đến cùng 8 lính ngang hàng (đường của vua dịch ngang), lính đứng **trước** vua trong 2006/2002 — client chỉ gắn
  lính cho những con cá 11 đã có khi vua đến (`LeaderFish1993.ts:82-88`); cá 11 không còn bơi lẻ. Mực, Bom bơi một mình. Đàn kiểu 4
  vào vòng xoay (59 ô đúng thứ tự client, 45 s). Mỗi pha thường ~0,5 Mực, ~0,5 Bom, ~0,4 Vua.
- **Tiền** (V342 + kho): `game.banca_kill` thêm cá kéo theo (`cause_fish_id`, cùng viên đạn, cùng mức; khoá ngoại tự tham chiếu) và cá
  của tia laser (`laser_id`, mức của laser, không viên đạn). Mỗi con trả một lần nhờ khoá chính (desk, fish) — con người khác bắt trước
  thì bỏ, không trả. `game.banca_laser`: một quyền một lúc mỗi người (chỉ mục duy nhất từng phần), giữ 24 h, bắn một lần (`FOR UPDATE`
  + cập nhật có điều kiện), hết hạn thì lần cấp sau kết thúc nó. Phát trúng Mực khi đang giữ laser: tính giá trị ×50 (không laser).
- **Bàn** (`BanCaDesk.Decide`, `Beam`): bom lấy cá thường **đang trên màn** (vị trí theo đường bơi; trong đàn: mọi con đã hiện), xáo
  ngẫu nhiên mật mã, tiêu ngân sách; Vua lấy lính còn sống (8 con đứng ngay trước nó); đầu đàn lấy cá theo còn sống của đàn nó; tia laser
  lấy cá client gửi, đúng thứ tự, chỉ cá thường còn sống. Mọi con đã quyết thành "đang chết" tới khi lô ra kết quả. Phát trúng Vua mà
  không bắt được: hệ số +1 (tối đa ×268), `2055` cho cả bàn ngay (nhãn, không phải tiền). Nguồn ngẫu nhiên của bàn tiêm qua
  `BanCaServices.Draws` (mặc định RNG mật mã; test kịch bản hoá).
- **Khung** (sau COMMIT): Vua, đầu đàn ⇒ `2007` có `lf` (mảng, kể cả rỗng); Mực ⇒ `2007` có `sid: 1` khi được cấp laser; Bom ⇒ `2007` rồi
  `2014 {sid:5}` với cá nổ; laser ⇒ `2014 {sid:1, ag}` cả bàn; bắn laser khi không giữ ⇒ trả ngay `2014` rỗng cho chính người bắn (súng
  không bị khoá). Vua mang `po`/`lvl` trong 2006/2002; cấp 1–4 theo hệ số 50/100/150/200 (agent chọn: client không có ngưỡng). Người giữ
  laser: `skInf: [{sid:1, br:1, bmul}]` trong 2002/2003 (dạng mảng client đọc ở `gfGunSkillController.ts:290-302`).
- **Đối soát**: kiểm "mỗi viên một ngả" chỉ xét cá của chính viên đạn; thêm `BanCaLaserPaidWithinItsBudget`,
  `BanCaAlongComesWithItsFeature`. Nén P7b không đổi (cá kéo theo và cá laser xoá theo phiên; dòng laser ở lại, không khoá ngoại tới phiên).
- **Chưa làm**: `2032` (dựng lại đàn của đầu đàn — không gửi), Hàn Băng (sau J, Q11).

## 10. Rồng, Thiềm Thừ và hũ (đợt H)

- **Hũ** (Q7): hũ thật trong sổ, theo khuôn Trên Dưới và Mini Slot (`THIET-KE-HU.md` §1 đã tách game tự nổ ra khỏi Mô hình A).
  - Hai hũ: phòng 3, phòng 4, ở `JackpotReal` (40).
  - Mầm nạp lần đầu và nạp lại khi nổ đều từ nhà cái.
  - Góp một phần vạn của mỗi phát bắn ở phòng đó, lấy từ phần nhà cái nhận (không trừ thêm người chơi).
  - Nổ theo luật in trên màn, người trúng nhận cả hũ trong lô của mình; admin đặt lệnh nổ được (§11).
  - Số hũ lên `1007` (sảnh) và `2033` (phòng). REST lịch sử `jackpothistory/fish/v2`.
- **Rồng (phòng 3):**
  - Lịch: mỗi ~5 phút, `2044` cảnh báo rồi thả kind 32, sống 42 s.
  - Phát trúng rồng trả `fid: 0`; mỗi phát có xác suất rơi ngọc (mức đạn cao ⇒ tỉ lệ cao, như chữ trên màn) ⇒ `2042` tổng mới.
  - Hết 42 s ⇒ `2043`: ghế đủ 7 ngọc nhận hũ; ghế 1–6 ngọc nhận thưởng `jpif[k−1]` (×mức đạn?).
  - **Chưa chốt được từ client:** tỉ lệ rơi, thưởng theo số viên, khi nhiều ghế cùng đủ 7. Hỏi ở đầu đợt H.
- **Thiềm Thừ (phòng 4):** 6 trạng thái giáp, vật phẩm theo trạng thái, kết thúc cấp súng cóc 300 s với hệ số {2, 5, 8, 16, 32, 88}. Luật chi tiết hỏi ở đầu đợt H.
- **RTP:** ngân sách hũ và thưởng boss nằm trong RTP của phòng (mô phỏng đợt H).

### 10.1 Luật đợt H — **chủ dự án duyệt theo đề xuất 2026-11-07** (Q7)

Nguồn trong client chỉ có lời: `Info_HuRong.png` ("bắn Rồng có cơ hội nhận Ngọc Rồng … đủ 7 viên thắng toàn bộ Hũ Rồng … đạn càng cao,
tỷ lệ rớt Ngọc càng lớn"), `Popup_Info_HuThiemThu.png` (4 giai đoạn: nổ giáp trái — Thiềm Thừ gầm rú tiêu diệt cá thưởng người chơi;
rơi giáp phải ×140; nổ giáp toàn thân ×220; nổ hũ; Xu Âm Dương ×3~×5; phát "Chí Mạng" hạ ngay; Thiềm Thừ Pháo 100 viên miễn phí 300 s,
cá chết nhân ngẫu nhiên ×2~×88). Mọi con số dưới đây là đề xuất.

| Mục | Đề xuất |
|---|---|
| **Hai hũ** | Tiền thật trong sổ (`JackpotReal`), một hũ phòng 3, một hũ phòng 4. **Mầm 50.000.000**, nhà cái nạp lần đầu và nạp lại ngay khi nổ (cùng giao dịch). **Góp 1 %** mỗi viên đạn bắn ở phòng đó. Cá thường ở phòng 3, 4 **RTP 95 %** ⇒ cả phòng ~96 % (Q2). Admin đặt lệnh nổ được (đợt I). Số hũ lên `1007`, `2033`; REST lịch sử hũ |
| **Rồng (phòng 3)** | Mỗi pha thường (180 s) một lần, ở giây 60: `2044` cảnh báo rồi Rồng bơi 42 s. Mỗi phát trúng Rồng (đạn vẫn trừ như thường) **rơi 1 ngọc** với xác suất theo mức đạn: mức thấp nhất 2 %, mỗi mức cao hơn +0,5 % (cao nhất 6,5 %). Mỗi ngọc **trả ngay** 0,95 × mức đạn / xác suất (×47,5 ở mức thấp nhất, ×14,6 ở mức cao nhất) ⇒ mỗi phát trúng Rồng trả đúng 95 %. Ngọc tính theo từng lượt Rồng. Ghế nào **đủ 7 ngọc trong một lượt ⇒ nổ cả Hũ Rồng**, Rồng chết; hết 42 s không ai đủ ⇒ Rồng bỏ đi. `2043` cho cả bàn tổng thưởng ngọc từng ghế của lượt đó |
| **Thiềm Thừ (phòng 4)** | Ngồi giữa màn suốt; 4 giai đoạn. Mỗi phát trúng (đạn trừ như thường) đẩy sang giai đoạn kế với xác suất 0,95 / giá trị giai đoạn, người bắn nhận: **gđ 1** gầm rú — cá thường trên màn chết trong ngân sách ×60 (như Cá Bom), **gđ 2** ×140, **gđ 3** ×220 ⇒ đúng 95 % mỗi phát. Ở gđ 3, mỗi phát trúng **nổ Hũ Thiềm Thừ** với xác suất mức đạn / số hũ (đạn càng lớn càng dễ nổ). "Chí Mạng": mọi giai đoạn, mỗi phát 1/20.000 cơ hội nổ hũ ngay. Nổ xong Thiềm Thừ hồi giáp sau 30 s |
| **Xu Âm Dương** | Mỗi phát trúng Thiềm Thừ không đẩy giai đoạn: 1 % rơi xu ×3~×5 (đều), nằm trong 95 % (xác suất giai đoạn hạ tương ứng) |
| **Thiềm Thừ Pháo** | Người nổ hũ nhận 100 viên miễn phí, 300 s, ở **mức đạn thấp nhất của phòng** (1.000); cá bắt bằng pháo nhân ×2, ×5, ×8, ×16, ×32, ×88 với trọng số 40/25/15/10/7/3 (kỳ vọng ×9,7). Nhà cái trả (là một phần giải). Pháo không bắn Thiềm Thừ; hết 300 s mất đạn còn lại |
| **Chưa làm ở H** | Hàn Băng (sau J, Q11); súng khuyến mãi, sự kiện (Q11 bỏ) |

- Đơn giản hoá so với ảnh: ngọc trả tiền **ngay** (không dồn tới lúc Rồng đi) để mỗi phát đúng RTP; trang "Hũ Rồng" (`jpif`, 6 số) hiện giá
  trị k ngọc ở mức đạn cao nhất.
- RTP phòng 3, 4 kiểm bằng mô phỏng ≥ 10⁷ phát gồm hũ (góp 1 %, nổ trả lại) trước khi bật.

**Điều chỉnh khi làm (H1, giữ nguyên luật đã duyệt, sửa toán):** nếu "đủ 7 ngọc" và "giai đoạn cuối" nổ cả hũ mà không xét cỡ hũ, người
bắn mức cao nhất (6,5 %/phát, ~4 phát/s) gom đủ 7 ngọc trong ~một nửa số lượt Rồng ⇒ trả hũ 50 triệu sau mỗi ~200 triệu tiền đặt —
RTP phòng vượt 120 %. Nên:
- viên ngọc thứ 7 của một lượt **là chính hũ**: rơi với xác suất rtp × mức đạn / số hũ (đúng RTP từng phát, hũ lớn thì khó, đạn lớn thì
  dễ); ngọc 1–6 như đề xuất;
- Thiềm Thừ: ở giai đoạn cuối mỗi phát nổ hũ với xác suất rtp × mức đạn / số hũ; **Chí Mạng** cũng tính theo cỡ hũ (1 % mức đạn / số
  hũ ở giai đoạn 0–2) — 1/20.000 cố định sẽ cho đạn 1.000 kỳ vọng 2,5 lần tiền đặt;
- mọi thứ ở phòng 3, 4 theo **RTP của phòng (96 %, như phòng 1)**: góp 1 % chỉ làm hũ lớn dần, không cộng thêm RTP (nổ đã tính theo cỡ hũ).
  Ngọc mức thấp nhất trả ×48, mức cao nhất ×14,77; Thiềm Thừ: Chí Mạng 1 %, xu 4 %, giai đoạn phần còn lại (9 191 phần vạn trên số
  phát không rơi xu).
- Mô phỏng 10⁷ phát vào Thiềm Thừ ở 1 triệu / hũ 50 triệu: 96,29 % ± 0,38 %.

### 10.2 Đã làm ở bước H

- **H1** `Games.BanCa/Bosses.cs` (luật thuần, như §10.1 sau điều chỉnh).
- **H2 tiền** — V343 `banca_bosses`, V344 nén:
  - `game.banca_jackpot` (mầm, phần góp của phòng 3, 4 — test giữ bằng `BossJackpots`); hũ là `JackpotReal` chủ `400 000 000 000 + phòng`.
  - Mầm lần đầu: `BanCaSessionStore.SeedJackpotAsync` (`banca:seed:<room>`, nhà cái → hũ, một lần), gọi trong `OpenDeskAsync` trước bàn
    đầu tiên của phòng ⇒ không viên nào góp trước mầm. Từ 2026-11-08 (chủ dự án: icon sảnh hiện 0) mọi game host còn gọi nó cho cả hai
    phòng ngay khi công tắc 400 mở (`BanCaJackpotSeeder`, thử lại sau `SweepEvery` khi lỗi — cùng khoá nên không bao giờ hai lần) ⇒ sảnh
    cá, phòng và icon sảnh chính thấy hũ từ đầu. Từ bước B4.2: bộ gieo gieo các phòng có hũ trong số phòng của bản host phục vụ
    (`BanCaRules.Rooms`): 400 phòng 3 và 4, 2400 chỉ phòng 3.
  - Viên đạn có thêm hai kết cục: **4** thắng thưởng boss (`game.banca_award`: ngọc 1–6 trả `rtp × đạn / xác suất`, xu ×3–×5, giai đoạn
    ×140 / ×220; giai đoạn 1 — tiếng gầm — trị giá 0, tiền đi qua cá nó giết, `banca_kill.via = 3`), **5** nổ hũ (`game.banca_pop`: số
    hũ đã trả, mầm nạp lại). Một phát boss không đứng (số ngọc đã có, Rồng đã nổ, Thiềm Thừ đã sang giai đoạn khác) là trượt (1).
  - Mỗi viên phòng 3, 4 đã xử (1, 2, 4, 5 — không tính hoàn) góp `⌊đạn / 100⌋` vào hũ, trong giao dịch của lô; lô chỉ có trượt vẫn có
    giao dịch (đạn < 100 thì không).
  - `game.banca_frog` (một dòng mỗi bàn phòng 4): giai đoạn 0–3, 4 = đã nổ tới `rearms_at` (+30 s); đổi bằng cập nhật có điều kiện từ
    giai đoạn đã quyết; hồi giáp lười ở lần trúng kế tiếp.
  - Lô có lần nổ đi đường khoá trước [ký quỹ, nhà cái, hũ] (`WritePoppingAsync`): trả đúng số hũ đọc dưới khoá, hũ còn lại = mầm + phần
    góp của chính lô. Lô thường không khoá trước (hũ khoá lúc chèn bút toán).
  - Đối soát: lô đúng giao dịch tính cả hũ; mỗi viên một ngả gồm 4, 5; lô dẫn tới phiên gồm thưởng và nổ; thêm nổ trả đúng số hũ giữ
    (`balance_after − amount` của bút toán hũ; rồng có đủ 6 ngọc của lượt), hũ chỉ đi theo mầm và lô của phòng, hũ không dưới mầm, tiếng
    gầm chỉ giết cá thường trong ×60.
- **H2b súng cóc** — V345:
  - `game.banca_cannon`: cấp trong giao dịch của lô nổ Thiềm Thừ (100 viên, mức đạn thấp nhất của phòng, 300 s); một khẩu sống mỗi
    phiên — nổ khi đang giữ súng thì không cấp thêm; hết đạn, quá giờ (kết thúc lười ở lần bắn/cấp kế tiếp) hoặc đóng phiên ⇒ kết thúc.
  - `game.banca_cannon_shot`: đạn miễn phí như `banca_bullet` — trượt 1, trúng 2, bỏ 3 (client bỏ chưa bay, hoặc đóng phiên lúc đang
    bay; đạn miễn phí không bao giờ hoàn). Không trừ tiền, không góp hũ; id đạn là của phiên một lần, mua hay miễn phí.
  - `banca_kill.via = 4`: cá đạn miễn phí bắt, `boost` = hệ số súng (×2…×88), `won = mức súng × hệ số cá × boost` (CHECK). Súng chỉ
    bắt cá thường (máy chủ quyết).
  - `banca_frog.life`: con cóc là `BanCaGame.FrogFishId(life)` (2⁴⁰ + đời), +1 mỗi lần hồi giáp; giai đoạn hay lần nổ quyết trên con
    đã nổ thì không đứng (cập nhật có điều kiện theo cả giai đoạn và đời).
  - Nén mang súng và đạn của phiên; đối soát thêm: súng bắn đúng điều được cấp (lần nổ Thiềm Thừ của phiên, mức thấp nhất, 100 viên,
    số đạn = số đã bắn, không bắn quá giờ), mỗi viên miễn phí một ngả.
- **H3a hũ trên dây** (`BanCaJackpots`, `BanCaJackpotPump`): mỗi host đọc hai hũ mỗi 3 s khi có socket Bắn Cá — 1007 tới các sảnh và 2033
  tới bàn phòng 3/4 khi số đổi, 1008 / 2036 cho mỗi lần nổ (của mọi host, đọc từ DB sau lần nổ mới nhất lúc bắt đầu kể: lần nổ lúc
  không ai ở host không kể muộn). Sảnh 1001 có 1007 thật; `jpif` = 1–6 ngọc ở mức cao nhất (`DragonBalls.InfoPage`); vào bàn phòng 3/4 kể
  2033 ngay sau 2002. Mở phòng 3, 4 ở sảnh.
- **H3b Rồng** (phòng 3): `WorldPlans.DragonRoom` — mỗi pha thường một lượt Rồng ở giây 60, 42 s, mã cá = mã cuối của pha
  (`DragonVisit`, `isL` rút từ luồng riêng, cá của pha không đổi); 2044 lúc 56 s, cá 2006 không đường (`isL`), 2002 có rồng khi còn
  bơi và `dgbtyp` của từng ghế. Bàn quyết: < 6 ngọc (đã ghi + đang ghi) ⇒ ngọc số nhỏ nhất chưa có theo mức đạn; đủ 6 đã ghi ⇒ rút nổ
  theo số hũ đọc gần nhất (chưa đọc ⇒ không nổ). Ngọc và lần nổ của lượt gộp theo số (DB mọi host mỗi giây + lô của ghế ở host này, một
  dòng hai lần vẫn là một): 2042 tổng mới khi rồng còn bơi; nổ ⇒ 2043 `w:true` (người trúng, số hũ) ngay; không ai nổ ⇒ 2043 `w:false`
  sau khi rồng đi + 4,5 s và một lần đọc DB từ sau mốc đó. `r` chỉ các ghế đang có người (client đọc không kiểm).
- **H3c Thiềm Thừ + súng cóc** (phòng 4): con cóc không thuộc lịch — đời của nó theo DB (`banca_frog.life`, cá `FrogFishId(life)`),
  BuildTick đời 1 = lúc mở bàn, đời sau = lúc hồi giáp (2006 cóc `stt` 0, hoạt cảnh vào 4 s — trong 4 s đó không trúng được). Bàn quyết
  bằng `GoldenFrog.Hit` (chí mạng / xu / giai đoạn, giai đoạn cuối chỉ nổ; chưa đọc số hũ ⇒ không nổ), giai đoạn 1 gầm lấy cá thường trên
  màn trong ×60; quyết xong bước cóc ngay (DB phân xử hai ghế, lần đọc kế sửa). Kể theo trạng thái client: giai đoạn 1 ⇒ `stt` 1 rồi 2
  (`lf` cá gầm, chỉ ở bước này), 2 ⇒ 3 rồi 4 (giáp `iid` 2), 3 ⇒ 5, 6 (`iid` 3) rồi 7; xu `iid` 1 ở trạng thái hiện tại; nổ ⇒ 2043 `r`
  đối tượng với `skInf {sid 64, br, bmul, ttl}` (người trúng đã rời ⇒ `w:false`). Đọc chéo host mỗi giây (`ReadFrogAsync`).
  Súng cóc: 2005/2007 `sid` 64 ⇒ đạn miễn phí (`FireCannon`, ghế nhớ viên nào là của súng), chỉ bắt cá thường, hệ số rút
  `FrogCannon.DrawMultiplier`; 2007 của người bắn mang `skInf {sid 64, br}` + `mulier`, người khác không (client ném lỗi); trượt ⇒ 2007
  `fid` 0 cho người bắn để đếm; hết đạn ⇒ 2056 ẩn súng; 2057 ⇒ `{sid 64, ttl}`; ngồi xuống khi đang giữ súng ⇒ `skInf` mảng có súng.
- **Sửa lỗi (DoS, từ bước D/E):** `FishSchedule.Find` với mã cá client gửi rất lớn (vd. 2⁴⁰) bắt lịch vẽ mọi pha tới đó (hàng trăm triệu
  mục). Nay mọi mã từ client (2007, tia laser, đạn súng cóc) qua `FindUpTo(fishId, pha hiện tại + 1)`.
- **H4 REST lịch sử hũ** `GET /cc30/jackpothistory/fish/v2` (`BanCaRest`, nối trong `MapBanCa`): client không gửi xác thực ⇒ không đòi,
  giới hạn theo địa chỉ như socket; lần nổ của phòng `roomType` (3/4), lọc mức đạn `betIDs` (gạch nối; không có ⇒ mọi mức), mới nhất
  trước, `{data:[{time (ms), dn, betAmt, jpAmt}], total}`; phòng khác ⇒ trang rỗng; DB không trả lời ⇒ 503 không thân.

### 10.3 Hũ của Thần — tiền và DB (2400 phòng 4; bước P4b, V605–V606; lead cổng duyệt 15/12: Q1, Q5, Q8, Q9, Q12, D1–D3)

Luật ở §2.9. Bước này chỉ là nửa DB và tiền. Lúc P4b, công tắc 2400 vẫn đóng, `BanCaRules` của 2400 chưa có phòng 4 và sảnh vẫn trả
1002 {code:103}. P4c đăng ký phòng 4 và nối bàn, dây (§10.4).

- **Lược đồ (V605)**:
  - `game.banca_jackpot` có `pot_kind` (0 = hũ duy nhất của phòng, mọi dòng cũ; 79 = Thần Vàng; 39 = Thần Bạc) và `full_at` (trần; NULL
    với pot 0). Khoá (game_id, room_kind, pot_kind). `ck_banca_jackpot_pot`: pot 0 không trần và không phải 2400 phòng 4; 79/39 chỉ ở
    2400 phòng 4, `seed < full_at ≤ 2^53 − 1`.
  - `pot_kind` DEFAULT 0 trên `banca_virtual_board`, `banca_pop_order`, `banca_pop`; khoá và khoá ngoại ba cột (bốn với lệnh của lần
    nổ). Một lệnh chờ mỗi hũ (`uq_banca_pop_order_pending`).
  - Nguyên nhân nổ 4 (Thần Vàng, pot 79) và 5 (Thần Bạc, pot 39) — `ck_banca_pop_cause` buộc cặp nguyên nhân/pot; một lượt Thần nổ một lần
    mỗi bàn (`uq_banca_pop_god`).
  - Thưởng loại 5 = món của Thần Vàng (ItemID 1–7, hệ số ×2 ×4 ×10 ×20 ×40 ×60 ×100, `won = viên × hệ số`); CHECK thêm NOT VALID, V606
    VALIDATE và dựng `ix_banca_award_god_item` CONCURRENTLY.
  - Dòng của 2400 phòng 4: phòng (7 mức như phòng 3, r 96 %), hai hũ (Vàng nền 10 000 000 đầy 80 000 000; Bạc nền 2 000 000 đầy
    10 000 000; mỗi hũ 1 %), hai bảng ảo (tắt). V605 tự dừng nếu đã có bàn 2400 phòng 4 hoặc tài khoản hũ Thần đã có bút toán.
  - Hàm admin giữ chữ ký V591 (tác động pot 0), thêm bản có `p_pot`; hàm đọc trả thêm `pot`, `fullAt`, mảng `pots`. Giữ chữ ký cũ ⇒
    **không có cửa sổ 500 của trang admin** khi deploy (khác V591).
- **Chủ hũ**: `game × 10^9 + pot × 1 000 + phòng` (`BanCaGame.JackpotOwnerOf`): Vàng 2 400 000 079 004, Bạc 2 400 000 039 004; chủ cũ (pot 0)
  không đổi. Khoá mầm `banca:seed:2400:4:79` / `:39` (pot 0 giữ khoá cũ). Bàn phòng 4 mở ⇒ gieo cả hai hũ (`SeedRoomJackpotsAsync`).
- **Lô của phòng Thần (D1)**: lô mang cờ `BanCaBatch.Gods` (ghế đặt theo `WorldPlan.Boss`, bước P4c; không nằm trong intent). Store đối
  chiếu cờ với phòng của bàn dưới khoá phiên (`GodsRoomSql`: phòng có hơn một hũ) — lệch ⇒ từ chối, không ghi gì. Lô có tiền đi
  `PostWithinLockedAsync` khoá trước [ký quỹ, nhà cái, hũ 39, hũ 79] theo id tăng dần. ⇒ **dòng `house_capital` bị giữ trong mọi lô có
  tiền của phòng 4** (đánh đổi đã duyệt: hai hũ phải đọc dưới khoá cho trần; nhà cái là đối ứng).
- **Trần (Q5)**: K = Σ⌊viên/100⌋ của các viên lô đã xử, nợ **mỗi** hũ. Với mỗi hũ: `sau = giữ − nổ + mầm`, hũ nhận
  `min(K, full_at − sau)` (0 nếu đầy), phần còn lại ở nhà cái. Hũ đầy và không gì khác đổi ⇒ lô không có giao dịch (đường không tiền:
  `AnyGodJackpotBelowFullAsync`, đọc không khoá).
- **Món (Q1)**: nhà cái trả, hũ không đổi ngoài phần góp. **Nổ**: trả đúng số hũ giữ dưới khoá, mầm nạp lại trong cùng giao dịch, một người
  thắng (Q9); lần nổ thứ hai của cùng lượt Thần là trượt. Lệnh admin chỉ thực hiện được bởi lần nổ của đúng pot.
- **Kiểm ở store** (`GodHitStands`): Thần chỉ trúng ở lô `Gods`, không bao giờ bị bắt (hệ số 0, không kéo theo, không tia, không đạn súng
  cóc, không may mắn); Thần Vàng chỉ rơi món đúng bảng hoặc nổ Hũ Vàng, Thần Bạc chỉ nổ Hũ Bạc; lô `Gods` không có ngọc / xu / giai đoạn
  ếch / nguyên nhân 1–3; ngoài phòng Thần không có món loại 5 hay nguyên nhân 4/5; tia và cá kéo theo không chạm Thần (Q8).
- **Đường pot 0 không đọc cột nào của V605**: mọi câu của hũ duy nhất giữ nguyên văn (test migration cũ chạy store hiện tại trên lược đồ
  trước V605). Phòng Thần nhận ra bằng số dòng hũ (`GodsRoomSql`); đọc hũ duy nhất ở phòng Thần ⇒ ném lỗi, không lặng lẽ lấy dòng đầu.
- **Đối soát (D2, D3)**:
  - `BanCaBatchSql`: phòng pot 0 giữ biểu thức cũ; phòng có trần thêm nhánh mỗi pot — c = bút toán hũ của lô + đã trả − mầm nạp:
    **R2** 0 ≤ c ≤ K; **R3** c < K mà có bút toán ⇒ `balance_after = full_at`; **R4** c < K không bút toán ⇒ hũ từng đầy (có bút toán
    `balance_after = full_at`, hoặc bút toán đã bị nén). **R1** (`BanCaJackpotSeedSql`): mọi bút toán còn giữ của hũ có trần
    `balance_after ≤ full_at`. Không thêm cột bộ đếm.
  - `BanCaPopSql`, `BanCaJackpotMovesSql`, `BanCaJackpotSeedSql` đọc hũ theo pot; kiểm mới `BanCaGodItemOfItsRoom` (món loại 5 chỉ ở bàn
    phòng có trần).
  - D3 (d): bốn câu đổi, chạy trên cùng dữ liệu (400 phòng 3/4 + 2400 phòng 3, có dòng vi phạm) trước và sau V605 ⇒ trùng từng dòng
    (`BanCaGodsMigrationTests`).
  - **Giới hạn đã biết** (lead chấp nhận): (1) R4 chỉ là điều kiện cần — "hũ từng đầy lúc nào đó", không chứng minh nó đầy đúng lúc lô
    ghi. (2) Cửa sổ của đường không tiền: lô đọc hai hũ đầy (không khoá) rồi ghi không giao dịch; nếu một hũ nổ giữa lần đọc và `COMMIT`,
    nhà cái giữ ≤ K của một lô mà lẽ ra hũ nhận (tiền không mất: nó chưa từng rời nhà cái; R4 vẫn im vì hũ đã từng đầy).
- **Nén**: `banca_pop_kept` giữ `cause` (4/5) — pot suy được từ nguyên nhân, không cần cột; món loại 5 bị xoá cùng phiên. Test nén phòng
  Thần: sổ sạch, lần nổ giữ đúng nguyên nhân.
- **Để bước sau**: lịch sử hũ và tin nổ (`ReadPopPageAsync`, `ReadPopsAfterAsync`, REST, 1008/2036 loại 79/39) — xong ở P4c (§10.4); nổ
  ảo và trang admin theo pot (`VirtualPops`, `BanCaAdmin`) — P4d. `ReadJackpotsAsync` vẫn chỉ đọc pot 0. Từ P4c nó chỉ đọc các phòng có
  boss Rồng hoặc Ếch; hai hũ Thần đọc bằng `ReadGodJackpotsAsync`.

### 10.4 Bàn và dây của phòng Thần (2400 phòng 4; bước P4c; lead cổng: Q7, Q8, Q9, Q11)

Dây: `docs/cong/go88/HOP-DONG-BAN-CA.md` §2.1, §2.2, §5.1, §6, §7. Bản 400 không đổi byte nào (`WorldGolden400`, các bài khung
Sunwin, câu đối soát của 400).
- **Theo boss, không theo tên phòng (Q11)**: `RoomKind.Frog = 4` giữ tên, có chú thích. Mọi nhánh hành vi của `BanCaDesk` đọc
  `Boss => _world.Plan.Boss`: súng cóc, quyết định phát bắn, theo dõi ếch / Rồng / Thần, lô ghi, tầm nhìn khách, đọc định kỳ, 2002.
  - `BanCaSeat` đặt `BanCaBatch.Gods = Boss == Gods` (D1 của P4b).
  - Các chỗ `RoomKind.Frog` còn lại chỉ là định danh: khai báo và kiểm luật, "phòng có hũ" (gieo, mở bàn), dây riêng của Thiềm Thừ,
    danh sách phòng của khách, ràng buộc DB.
- **Đọc**:
  - `BanCaJackpots` đọc hai hũ Thần mỗi lượt (`ReadGodJackpotsAsync`); tin mới có `GodsMoved`.
  - Bàn đọc các dòng của lượt Thần (`ReadGodAsync`: món loại 5 và lần nổ nguyên nhân 4/5 của bàn) cùng lượt đọc định kỳ, từ lúc Thần đến
    tới khi lượt Thần xong. Đọc ở bất kỳ host nào: món và lần nổ do host khác ghi cũng được kể lại.
  - Tin nổ mang `Cause`, `DeskId`, `At` (`BanCaPopNotice`).
- **Quyết định một phát** (`DecideGodLocked`):
  - Thần Vàng: `GoldenGod.Hit` với hũ đã đọc. Chưa đọc ⇒ dùng `long.MaxValue`: món vẫn rơi, nổ thì không thể.
  - Thần Bạc: `SilverGod.Hit` chỉ khi đã đọc hũ. Chưa đọc ⇒ trượt, không rút: chốt hỏng thì đóng.
  - Đang ghi một lần nổ, hoặc lượt Thần đã xong ⇒ trượt.
  - Nổ ⇒ `BanCaPopAsk(phòng, GoldenGod | SilverGod)`; store trả đúng số hũ giữ dưới khoá (Q9).
- **Kể** (`MergeGodLocked`, mỗi món / lần nổ một lần, dù đến từ lô của host này hay từ DB):
  - món ⇒ 2042 khi Thần còn trên đường;
  - nổ ⇒ lượt Thần xong, id Thần vào danh sách chết. Bàn có ghế người thắng ⇒ 2043 `w: true`; không có ⇒ 2057 (quyết định của làn,
    HĐ-B §5.1);
  - Hũ Vàng nổ ở bàn khác sau lúc Thần đến (`GodsPoppedElsewhere`, Q7) ⇒ lượt xong, 2057 một lần;
  - bơi hết đường mà lần đọc lúc `EndMs + DragonEndMarginMs` không thấy nổ ⇒ lượt xong, không khung nào.
- **REST** (`BanCaJackpotAsk.Causes`): loại → nguyên nhân. Lần nổ thật đọc theo danh sách nguyên nhân (`ReadPopPageAsync` bản mới). Lần nổ
  ảo: mỗi nguyên nhân được hỏi, của đúng hũ đó (`BanCaRest.InventedAsync`, §11.4); bản 400 (`Causes` null) giữ đường cũ.
- **Kiểm**:
  - `BanCaGodsTests`, 11 bài không DB, gồm M10–M14 (P4d thêm 3, §11.4);
  - bài socket `A_generation_B_room_4_tells_its_gods_as_Hai_Than_reads_them`: hai bàn, chạy trên PG thật, mọi lượt rút đặt trước.
  - e2e `fish4` (P4e; `cong/go88/HOP-DONG-BAN-CA.md` §5.2): client thật của hai cổng qua hai tầng Caddy, bàn hạt giống 7 (Thần
    Vàng ở pha đầu), bắn tới món, lệnh nổ đặt từ trang admin, rồi 2043, lần nổ theo lệnh trong sổ, popup thắng; đối soát sạch.

## 11. Can thiệp (đợt I; chính sách: `TINH-NANG-CHO-PHEP.md`, không hỏi lại)

| Cần gạt | Nơi | Ghi chú |
|---|---|---|
| RTP mỗi phòng ("set %") | `game.banca_room.rtp_bp` | Bắn Cá là game mỗi phát một kết quả riêng ⇒ đúng chỗ của "set %" mà `THIET-KE-ADMIN-CAN-THIEP.md` §8 để dành |
| Auto thua % | `game.result_control` (400) | mỗi phát trúng rút mật mã; trúng ⇒ buộc trượt |
| Lệnh nổ hũ phòng 3/4 | bảng lệnh, khuôn `trenduoi_pop_order` | áp ở con rồng/cóc kế tiếp; một ghế được chỉ định hoặc ghế bắn nhiều nhất |
| Theo người (tuỳ chọn) | `game.banca_player_lever` | RTP riêng một người trong N phút |

- Thứ tự: lệnh admin > auto thua > RTP phòng > RNG.
- Chỉ áp khi đăng ký đóng; đọc lỗi ⇒ không ép.
- Hàm `SECURITY DEFINER` của trang admin thuộc vai trò NOLOGIN (`admin_board_reader`, `result_setter`, `jackpot_asker`; V140).
- Trang admin "Bắn Cá": bàn đang chạy (ghế, người, ký quỹ, đạn chờ), lãi lỗ người thật theo ngày/kỳ, phiên vừa xong, cần gạt, hũ.

### 11.1 Đã làm ở bước I

- V346 `banca_admin`: `game.banca_pop_order` (một lệnh chờ mỗi phòng; chuyển một lần: chờ → đã nổ / đã huỷ, trigger giữ), `banca_pop.pop_order`
  (lệnh lần nổ đã thực hiện); hàm `game.admin_set_banca_rtp` (`result_setter`), `admin_order_banca_pop` / `admin_cancel_banca_pop`
  (`jackpot_asker`), `game.banca_admin_board` (`admin_board_reader`; bàn chỉ cột hiển thị, không seed thế giới).
- Phía game: bàn đọc cần gạt mỗi 10 s (`ReadLeversAsync`: luật phòng — RTP —, % auto thua game 400 từ `game.result_control`, lệnh nổ chờ
  của phòng); chỉ áp khi đăng ký đóng (`BanCaServices.LeversOn`). Thứ tự: lệnh nổ (chỉ phát vào boss của người được chỉ định: Rồng rơi ngọc
  chắc chắn — trả như rơi chắc, 0,96 × mức, từ bước K — và viên thứ 7 nổ chắc chắn — vẫn đủ 6 ngọc trước; Thiềm Thừ nổ ở phát kế) > auto
  thua (mọi phát có thể trả, cả đạn súng cóc)
  > RTP phòng > rút mật mã. Lô nổ theo lệnh khoá lệnh trước mọi thay đổi (còn chờ, đúng phòng, đúng người của phiên), ghi `pop_order`, đánh
  dấu đã nổ trong cùng giao dịch; lệnh của người khác hoặc đã huỷ ⇒ không nổ (trượt).
- Admin: `BanCaAdmin` (back-office, ghi audit, khoá khi đăng ký mở — trừ huỷ lệnh là phanh), `AdminBanCaEndpoints`
  (`GET /api/admin/ban-ca`, `POST …/rtp` 50–100 %, `POST|DELETE …/pop`), trang `BanCa.tsx` (bảng phòng + đổi RTP, lệnh nổ hũ + huỷ, bàn
  đang chơi, tiền người thật hôm nay, lần nổ gần nhất); auto thua dùng trang chung "Auto thua" (thêm game 400).
- Chưa có bài socket thật cho lệnh nổ: máy chủ test mở đăng ký (cần để tạo người chơi) nên cần gạt tắt; phần tiền của lệnh được kiểm ở kho
  (PostgreSQL), phần bàn quyết auto thua / RTP ở bài quyết định. Chủ dự án thử lệnh nổ theo hướng dẫn.

### 11.2 Mục admin riêng của Bắn Cá (2026-11-11, V348–V349)

Chủ dự án: "Admin chưa có thống kê, quản lý … các trang dành riêng cho bắn cá". Nhóm **"Bắn Cá"** trong thanh bên (như nhóm "Game bài"),
kiểu Sun Rồng bản 2 (`SunRong.tsx` + `sunrong.css`): sáu trang, mọi số đọc từ DB qua `backoffice_app`.

| Trang | Tệp | Đọc | Có gì |
|---|---|---|---|
| Tổng quan | `BanCaOverview.tsx` | `GET /api/admin/ban-ca/day` → `game.banca_admin_day` (5 s) | tiền hôm nay (tổng, từng phòng, trả thực), hai hũ, đường cong nhà cái + hũ theo 10 phút, cá bị bắt theo loại, 10 người chơi nhiều nhất, lần nổ hôm nay, bàn + người đang ngồi |
| Bàn đang chơi | `BanCaDesks.tsx` | `GET /api/admin/ban-ca` (V346, 2 s) | mỗi bàn một thẻ 4 ghế: người thật, ký quỹ đang giữ, bắn, trúng, đạn đang bay; bấm ghế mở phiên |
| Lịch sử phiên | `BanCaSessions.tsx` | `…/sessions` → `game.banca_admin_sessions`; `…/sessions/{id}` → `game.banca_admin_session` | lọc ngày, phòng, tên / mã; ngăn chi tiết: người chơi (số dư, lãi lỗ trọn đời, IP), tiền, nổ hũ, cá theo loại, phát trúng lớn nhất, mức đạn, theo phút, thưởng boss, laser, súng cóc |
| Thống kê | `BanCaStats.tsx` | `…/stats` → `game.banca_admin_stats` | từng ngày × phòng (phiên, người, phát, bắn, trả, trả thực, nhà cái + hũ), cá theo loại, cá theo mức đạn, nổ hũ theo hũ |
| Người chơi | `BanCaPlayers.tsx` | `…/players` → `game.banca_admin_players` | người chơi của các ngày, nhiều tiền bắn nhất trước; ngăn: các phiên của người đó |
| Hũ & cài đặt | `BanCa.tsx` (cũng mở từ "Chỉnh cầu → Bắn Cá") | `GET /api/admin/ban-ca` | hai hũ, RTP từng phòng, công tắc lịch sử hũ ảo (§12.3), khách ảo bật/tắt + tối đa mỗi bàn (§12.2), lệnh nổ hũ, lần nổ thật gần nhất |

- **Tiền** như lô và dòng phiên ghi: "bắn" đã trừ đạn hoàn, "trả" gồm cá, thưởng boss, nổ hũ (đều vào ký quỹ phiên); phần người chơi thua
  (bắn − trả) là của nhà cái **và** hai hũ. Người thật = `kind <> 2` như V346. Khách ảo không có dòng nên không có trong số liệu.
- **Ngày nghiệp vụ** do tiến trình admin tính (`BusinessCalendar`, luật 14): trang Tổng quan gửi hai mốc của hôm nay; các trang khoảng ngày lọc
  theo `banca_session.business_day` (ngày mở phiên, V340). Tối đa 62 ngày một lần đọc; nén P7b xoá phiên cũ (~1 tháng) nên trang chỉ thấy tới đó.
- **V348** (EF `20261111141000`): `banca_admin_day`, `banca_admin_sessions`, `banca_admin_session` — `SECURITY DEFINER` của
  `admin_board_reader`, `EXECUTE` cho `backoffice_app`; cấp thêm cột cho người đọc (phiên: `batch_seq`, `top_up_count`, `business_day`,
  `last_batch_at`; lô; cá chết; `bet` của đạn; thưởng boss; laser; súng cóc). Hàm liệt kê từng cột phiên, không `s.*` (người đọc không
  có quyền đọc vé, đăng nhập của phiên).
- **V349** (EF `20261111142000`): `banca_admin_stats`, `banca_admin_players` (như trên) + bảng một dòng `game.banca_bot_settings`
  (`enabled`, `most_per_desk` 0–3; khởi đầu **bật, 3**), ghi bằng `game.admin_set_banca_bots` (`result_setter`), đọc cho trang bằng
  `game.admin_banca_bots` (`admin_board_reader`), host đọc bằng `platform_app` (§12.2).
- **Ghi** (đều ghi nhật ký kiểm toán, cần Super Admin + CSRF): `POST …/rtp`, `…/pop` (+ `DELETE`), `…/virtual` (V347), `…/bots` (V349).
  Bật lịch sử ảo / bật khách là cần gạt (chỉ khi đăng ký đóng); tắt là phanh (lúc nào cũng được).
- **Ảnh**: biểu tượng loại cá cắt từ ảnh bảng hệ số của chính client (`public/banca/fish.png` = `Info_HSC.png`, `SOURCES.md`); toạ độ
  từng ô đo trên ảnh (`FISH` trong `BanCaParts.tsx`). Cá đặc biệt + boss không có ô: huy hiệu chữ.
- **CSS** `banca.css`, tiền tố **`bca-`** — 🔴 `bc-` đã là của trang Bầu Cua (`baucua.css`: `.bc-pot`, `.bc-chip`…); CSS của SPA là toàn cục.

### 11.3 Mỗi bản một trang (bước B2b, V591)

Từ V591 mục admin Bắn Cá phục vụ cả Thiềm Thừ (400) lẫn Hải Thần (2400). Mỗi trang đọc và ghi đúng bản đang chọn.

- **Hàm**: V591 xoá 13 hàm của V346–V349 (V590 ghim 400) rồi tạo lại với `p_game smallint` là tham số ĐẦU. Giữ nguyên chủ, `SECURITY
  DEFINER`, `search_path`; `REVOKE ALL … FROM PUBLIC`, chỉ `backoffice_app` được gọi. Mỗi hàm chỉ chạm dòng của bản đó.
- **Phòng bản không có**: cần gạt trên phòng mà bản không có (phòng 1 không có hũ) bị từ chối có tên —
  `ERRCODE no_data_found`, `CONSTRAINT banca_room_of_game`. Từ V605 Hải Thần có phòng 4: RTP của phòng đặt được như mọi phòng; lệnh
  nổ và bảng ảo theo chữ ký V591 (pot 0) ở đó vẫn bị từ chối như trên, vì hai hũ của phòng là của các Thần (§10.3; cần gạt theo pot:
  §11.4). Đường đi tiếp:
  - `BanCaAdmin` đổi thành `BanCaAdminResult.NoRoom`;
  - endpoint trả `404 no_room`;
  - trang hiện "Phòng này không có ở bản {tên}.".
  Còn kết quả rỗng vẫn nghĩa là "không có gì để làm" (đã có lệnh chờ, không có lệnh để huỷ).
- **Endpoint**: mọi đường `/api/admin/ban-ca*` BẮT BUỘC có `?game=` (400 hoặc 2400). Thiếu, rỗng hoặc không phải bản Bắn Cá ⇒
  `400 bad_request`, không mặc định 400, không ghi gì.
- **Kiểm toán**: đích ghi `game:{mã}:room:{phòng}` (RTP, lệnh nổ, bảng ảo) và `game:{mã}` (khách ảo).
- **Trang**: một ô chọn bản (`VersionPicker` trong `BanCaParts.tsx`) ở đầu cả sáu trang, dùng chung lựa chọn qua `localStorage`
  (`banca.admin.game`). Ô phòng của lệnh nổ lấy từ các phòng có hũ của bản đó. Trang "Auto thua" và tên game (`gameNames.ts`) có 2400.
- **Deploy**: V591 đi RIÊNG, sau khi V590 đã lên và đối soát sạch ít nhất một lượt. V591 bỏ hai thứ V590 giữ cho cửa sổ deploy: mặc định
  `banca_pop.game_id` và cột `banca_bot_settings.id`. Từ lúc migrator chạy tới lúc admin mới lên, admin cũ gọi chữ ký cũ (đã xoá): trang
  Bắn Cá trả 500 trong cửa sổ đó và tự hết khi admin mới lên. Không đồng tiền nào đi qua các hàm này.

### 11.4 Cần gạt theo hũ của phòng Thần (2400 phòng 4; bước P4d; lead cổng Q10)

Phòng 4 của Hải Thần có hai hũ (§2.9, §10.3), mỗi hũ một cần gạt riêng. Chữ ký V591 (pot 0) giữ nguyên cho mọi phòng khác.
- **Lệnh nổ**: phát trúng **kế tiếp** của người được chỉ định vào **đúng Thần đó** nổ hũ của Thần (như Rồng / ếch: lệnh đi trước auto thua).
  - Bàn đọc các lệnh đang chờ theo pot (`BanCaLevers.GodOrders`, cùng lượt đọc cần gạt) vào `BanCaDesk._godOrders`.
  - `Decide`: Thần Vàng / Bạc, cần gạt đang chạy, người bắn là người của lệnh pot đó ⇒ bỏ qua auto thua. `DecideGodLocked` nổ ngay —
    không rút, không món — khi đã đọc được hũ; chưa đọc ⇒ đường thường (chốt hỏng thì đóng). Một lần nổ một lượt như cũ.
  - Lô mang `OrderId`; store nhận lệnh dưới khoá (P4b: đúng pot, trạng thái 1 → 2). Lô đã ghi lần nổ ⇒ bàn bỏ lệnh đó khỏi bộ nhớ,
    không chờ lượt đọc kế (lượt Thần sau không nổ lại bằng lệnh đã dùng).
  - Người khác, Thần kia, đăng ký đang mở ⇒ lệnh không làm gì.
- **Lịch sử ảo theo hũ**:
  - `VirtualPops.Of(phòng, pot, mầm, trần, …)`: dãy rút `Salt ^ phòng ^ (pot << 32)` ⇒ pot 0 **đúng từng byte** như trước P4d (bài ghim
    lấy từ mã trước P4d); mỗi Thần một dãy riêng. Tiền không vượt `full_at`. Trần ≤ mầm hoặc quá 2^53 − 1 ⇒ ném lỗi.
  - `BanCaVirtualHistory` giữ bộ nhớ theo (phòng, pot); dòng của Thần mang nguyên nhân 4 / 5. Đọc công tắc + mầm + mức + trần
    (`ReadVirtualRoomAsync(…, pot)`, `BanCaVirtualRoom.FullAt`) 30 s một lần như cũ.
  - REST: hỏi theo nguyên nhân ⇒ trộn lần ảo của từng hũ được hỏi: Rồng (phòng có boss Rồng, pot 0), Thần Vàng / Bạc (phòng có boss
    Thần, pot 79 / 39). Bảng ảo hai Thần tắt khi V605 tạo.
- **Khách không nhắm Thần**: tầm nhìn khách (`GuestSightLocked`) chỉ gồm cá pha thường / diễu hành, Rồng của lượt, ếch. Thần nằm ở
  `Phase.God`, không trong `Spawns` ⇒ khách không bao giờ bắn vào hũ thật. Bài `The_guests_never_aim_at_a_god` đi qua mọi lượt Thần của
  80 pha đầu (đọc qua `BanCaDesk.GuestSight`, chỉ cho test).
- **Admin**:
  - `BanCaAdmin.OrderPopAsync` / `CancelPopAsync` / `SetVirtualAsync` có bản nhận `BanCaPot`: pot 0 gọi đúng hàm cũ (cùng đích kiểm toán
    `game:{mã}:room:{phòng}`); pot 79 / 39 gọi hàm `p_pot` của V605, đích `game:{mã}:room:{phòng}:pot:{pot}`. Pot phòng không có ⇒ `NoRoom`.
  - Endpoint nhận `pot` trong thân (lệnh, bảng ảo) hoặc query (huỷ): thiếu hoặc 0 ⇒ pot 0; 79 / 39; số khác ⇒ `400 bad_request`.
  - Trang "Hũ & cài đặt": một thẻ mỗi hũ (`rooms[].pots`: số dư, mầm, "đầy ở X"); ô lệnh nổ chọn theo (phòng, pot); công tắc ảo mỗi hũ;
    huỷ theo pot. Tên phòng 2400 theo client (`LANG:25-29`: "Khám Phá Đại Dương", "Săn Hũ Rồng Thần", "Đón Lộc Thần Tiền";
    `roomsOf`), tên hũ `potName` ("Hũ Thần Vàng", "Hũ Thần Bạc"); thống kê đếm theo phòng nên phòng 4 là "Hũ Thần (vàng + bạc)".
    Thêm nhãn nguyên nhân 4 / 5 và thưởng 4 / 5.

## 12. Bot người bắn ảo (đợt J, Q8)

- Loại 1 của `THIET-KE-BOT-CHUNG.md` (toàn ảo): **0 dòng DB, 0 bút toán**.
- Khách kind 3 từ `CrowdNames` (`Crowd__Uses__400__Seats`) ngồi ghế trống. Tiền ảo trong RAM theo dải ghế; bắn 2005 ảo; "bắt" cá bằng cùng luật.
- Cá khách bắt cũng chết với người thật, vì đó là thế giới chung: chỉ là hình với khách, nhưng không còn để người thật bắn. Kỳ vọng mỗi phát của người thật không đổi.
- Lúc đổi host, khách biến mất, cá khách đã bắt có thể "sống lại" trong 2002: chấp nhận.
- Người thật vào thì nhường ghế. Khách không đụng hũ.

### 12.1 Đã làm ở bước J

- `BanCaGuests.cs` (host): `BanCaBotOptions` (`BanCa:Bots:Enabled`, mặc định **tắt**; `BanCa:Bots:MostPerDesk` 0–3, mặc định 2 — từ §12.2 là 3),
  `BanCaCrowd` (tên công dụng `Seats` của game 400 đang tới lượt, một tên một chỗ trên host; tiền ngồi rải đều theo log trong dải
  20 tr–200 tr, tròn nghìn, rút từ id), `BanCaGuestTable` (khách của một bàn), `BanCaCrowdRoster` (đọc tên đám đông mỗi 5 phút:
  `BanCaSessionStore.ReadCrowdNamesAsync`, kind 3, không tài khoản thử, không quỹ đám đông).
- *(Cách ngồi và cách bắn ở gạch này là bản đầu của bước J; bản hiện hành ở §12.2.)*
  Bàn chạy một lượt khách mỗi nhịp, dưới khoá bàn, **chỉ khi có người thật ở bàn**: khách ngồi ghế trống (tới `MostPerDesk`), mức bắn
  là một trong ba mức thấp của phòng; bắn mỗi 350–1 400 ms (2005, `lfid` −1), đạn bay 300–1 100 ms rồi trúng một con cá thường đang trên
  màn (`OnScreenLocked`: còn sống, không đang chết, chỉ `Fixed`/`Ranged` — không boss, không cá đặc biệt) và bắt bằng
  `CatchOdds` theo RTP phòng (rút `Random`, không quyết tiền nào); bắt ⇒ 2007 + cá vào `_killed` của bàn; 2037 mỗi 5 s; hết tiền một
  phát hoặc hết lượt của tên ⇒ 2008. Không còn người thật ⇒ mọi khách rời. Người thật ngồi vào ghế của khách ⇒ 2008 của khách trước 2003
  của người; 2002 vẽ khách ở ghế chưa có người.
- Không bảng, không migration, không bút toán. Cần gạt (bước I) không áp lên khách.
- **Bật**: cần `Crowd__Uses__400__Seats__Size` + `…__StayMinutes` **và** `BanCa__Bots__Enabled: "true"` ở `deploy/compose.yml`
  (như game 12, 16). Thêm một công dụng làm các game đứng sau 400 trong thứ tự rút tên (404, 415, 420…) đổi tên đang hiện lúc deploy.
  **Chủ dự án "Bật" (2026-11-08):** ba dòng đã vào `deploy/compose.yml` (`Size` 8, `StayMinutes` 14; sức chứa tên vẫn vừa: phần ghế +
  khách 0,367 trên 0,975 tên không đua top) — lead deploy. Từ §12.2: `Size` 24.

### 12.2 Khách giống người, mỗi phòng một nhóm (2026-11-11)

Chủ dự án thử trên prod và báo: vào ba phòng thì thấy **cùng mấy khách**; khách bắn "gà, ngơ ngơ". Mã bước J có năm lỗi gốc:

| Thấy | Gốc ở mã bước J |
|---|---|
| Ba phòng cùng người | lấy tên rảnh **đầu tiên** theo thứ tự cố định; chỉ 8 tên trực (`Size` 8) |
| Súng chĩa lung tung, có lúc chĩa xuống | góc rút −80…80; dây chỉ nhận [0, 180] ở khung của ghế bắn (`gfGameLayer.ts:93-110`) |
| Cá chết dù không ai bắn vào nó | đạn "trúng" một con rút ngẫu nhiên trên màn, không phải con đã nhắm |
| Nhịp đều đều, chậm | một phát mỗi 350–1 400 ms, không loạt, không nghỉ |
| Mức cược đứng yên | một mức rút lúc ngồi, không bao giờ đổi |

Chủ chốt (2026-11-11): tối đa **3 khách một bàn** (đầy bàn với một người thật), số khách theo giờ.

**Ai ngồi** (`BanCaCrowd`):
- `Size` 24 tên trực; mỗi tên thuộc **một** phòng, chia theo băm của id (`RoomOf`: thường · Rồng · Thiềm Thừ, mỗi phòng ~1/3) — như nhau
  ở mọi host, mọi ngày. Ba phòng không bao giờ cùng người.
- Bàn rút **ngẫu nhiên** trong các tên rảnh của phòng mình (`Take`); một tên một chỗ trên host. Vào lại phòng không gặp đúng mấy người cũ.
- Số khách: `WantedAt` = `MostPerDesk` × hình dạng ngày (`BotAudience.OfDay`: 0,28 lúc rạng sáng → 1 lúc 21–22 h), làm tròn, ít nhất 1.
  Với 3 (giờ Việt Nam): 1 khách ~1 h 15–8 h 40; 2 khách ~8 h 40–17 h 15 và ~23 h–1 h 15; 3 khách ~17 h 15–23 h.
- Khách tới **từng người một**: người đầu sau 0,8–4 s khi có người thật, người sau cách 4–25 s; ghế vừa trống để trống 4–25 s.

**Cách chơi** (`BanCaGuestStyle`, cố định theo id — một tên quay lại vẫn là người chơi đó):
- nhịp tự bắn của client (`fs`): 0,15 s (turbo, 40 % tên) hoặc 0,25 s;
- **loạt rồi nghỉ**: loạt 2,5–18 s, nghỉ 0,3–3,9 s; 5–15 % lần nghỉ là nghỉ dài 4–12 s (rời mắt khỏi màn);
- thích con to cỡ nào (`Greed`: chọn cá theo trọng số giá trị^Greed), thích khoá cá cỡ nào (`LockLove` 0,2–0,9);
- mức ưa thích: 45 % mức thấp nhất, 30 % mức 2, 15 % mức 3, 7 % mức 4, 3 % mức 5 — luôn để lại tiền cho ít nhất 150 viên.

**Cách bắn** (`BanCaGuest.Act`, `BanCaAim`):
- giữ một con cá 1,5–6 s (hoặc tới khi nó chết / ra khỏi màn), rồi chọn con khác;
- cá có đường bơi (pha thường) ⇒ **ngắm đón**: tính chỗ cá sẽ tới khi đạn tới (đạn 938 đơn vị/s, `gfBaseConfig.ts:106`; súng ghế 0–3 ở
  (380, 72) · (900, 72) · (900, 648) · (380, 648) trên màn 1280 × 720, `PersisNodeContainer.prefab`), góc ở khung của ghế bắn
  (ghế 2, 3 xoay nửa vòng, `gfPlayerLayer.ts:140-145`), điểm dưới tầm súng thì bắn ngang như `_updateAngle` của client;
- cá to (giá trị ≥ 10) khoá với xác suất `LockLove`, cá nhỏ `LockLove`/4 (2005 `lfid` = cá, loại bắn 0); cá chỉ client biết chỗ (đàn diễu
  hành, Rồng, Thiềm Thừ) ⇒ luôn khoá;
- không có gì để nhắm ⇒ quét đạn qua biển (góc trôi 15–165);
- tối đa **20 viên đang bay** như client người chơi (`gfBaseConfig.ts:85`); tối đa 2 phát một nhịp bàn (100 ms);
- mức cược: 20–90 s nhìn lại một lần, nửa số lần bước một nấc về mức ưa thích (hoặc lệch một nấc); thắng ≥ 20 × mức ⇒ 30 % nhìn lại ngay.

**Khách thấy gì** (`BanCaDesk.GuestSightLocked`): cá pha thường còn sống trong màn (cách mép 40), kèm đường bơi; cá đàn diễu hành đã vào;
Rồng của lượt ghé (từ 3 s sau khi tới đến 2 s trước khi đi); Thiềm Thừ ở phòng 4 khi chưa tới giai đoạn cuối. Giá trị trong mắt khách:
cá thường = hệ số cao nhất; Mực 50, Cá Bom `BombWorth`, Vua Cá 150, boss 300.

**Bắt** (`BanCaGuestTable.Turn`): chỉ viên đạn **tới con cá nó đã bắn vào**, con đó vẫn còn trong tầm nhìn, và là **cá thường**
(`SpecialFish.Blastable`: `Fixed`/`Ranged`) — boss, cá đặc biệt, hũ, tính năng là của người thật (khách bắn chúng cho đông vui, không
bao giờ bắt). Xác suất `CatchOdds` theo RTP phòng, tiền = mức của **chính viên đó** × hệ số ⇒ 2007 (`bmul`, `grw`, `wl`); 2037 mỗi 5 s.
Vẫn **0 dòng DB, 0 bút toán**, rút bằng `Random` (không quyết tiền nào).

**Admin bật/tắt + số khách** (V349, §11.2): `BanCaCrowdRoster` đọc `game.banca_bot_settings` 30 s một lần (tên 5 phút một lần);
`BanCaCrowd.Set` ⇒ `Enabled` = cấu hình **và** công tắc admin; `MostPerDesk` = nhỏ hơn của cấu hình và admin (admin không nâng quá cấu
hình). Tắt ⇒ khách rời ở lượt kế; giảm số ⇒ khách dư rời từng người một lượt. Chưa đọc được lần nào ⇒ theo cấu hình.

**Kiểm** (`BanCaGuestTableTests`, 18 bài thuần): khách tới từng người; công tắc admin (giảm số, tắt); ba phòng không chung tên, vào lại có người khác, `RoomOf` chia
~1/3; `WantedAt` theo giờ; góc và thời gian bay; 180 s chơi: góc ∈ [0, 180], mức thuộc phòng, có loạt và nghỉ, có khoá, ≤ 20 viên
bay, chỉ bắt cá thường đã bắn vào, tiền khớp từng khung 2007/2037; nhường ghế; hết tiền; tắt; tiền và cách chơi tất định theo id.

### 12.3 Lịch sử nổ hũ ảo — "xếp hạng ảo" (2026-11-11, V347)

Chủ dự án: "chưa có xếp hạng ảo". Client Bắn Cá **không có** màn xếp hạng hay Vinh danh; chỗ duy nhất hiện tên người thắng là popup
**"Lịch sử hũ"** của phòng 3 và 4 (REST `jackpothistory/fish/v2`, `HOP-DONG-BAN-CA.md` §13). Chủ chốt: khoảng **1–2 lần nổ ảo một ngày
mỗi hũ**, **chỉ ghi vào lịch sử** — không thông báo 1008/2036, không đổi số hũ, không tiền.

- **Luật thuần** `Games.BanCa/VirtualPops.cs` (khuôn `SlotVirtualBoard` V350, rút bằng `WorldRandom` — không quyết tiền):
  - mỗi ngày nghiệp vụ, từ `Epoch` 2026-11-08 (game mở 07/11): số lần nổ theo luật Poisson trung bình **1,5**; giờ theo nhịp ngày (tối nhiều nhất);
  - tiền = mầm + phần hũ "tăng" từ lần nổ ảo trước (**25 % mầm một ngày**) + 0–3 % mầm, chẵn chục (như tiền thật: 1 % của mức đạn chẵn nghìn);
    mầm 50 tr ⇒ thường ~55–70 tr, sau quãng dài tới ~100 tr;
  - mức đạn: một mức của phòng, mức giữa nhiều nhất (trọng số 6 · 10 · 14 · 16 · 16 · 13 · 10 · 7 · 5 · 3 từ rẻ tới đắt);
  - người nổ: một tên đám đông **của phòng đó** (`BanCaCrowd.RoomOf` — chính nhóm khách ngồi ở phòng, §12.2), chọn bằng băm trọng số cao nhất
    trong các tên **đã có lúc đó** (`created_at`): thêm tên mới không bao giờ đổi lịch sử đã qua.
  - Cùng phòng, mầm, mức, tên, ngày ⇒ cùng lịch sử ở mọi host, mọi lần.
- **Host** `BanCaVirtualHistory` (game host): đọc công tắc + mầm + mức của phòng 30 s một lần (`ReadVirtualRoomAsync`), tên đám đông 10 phút
  một lần, dựng lịch sử của phòng một lần mỗi ngày nghiệp vụ; chỉ đưa ra lần nổ đã tới giờ (lần của chiều nay hiện dần trong ngày).
- **REST** `BanCaRest.JackpotsAsync`: lần nổ ảo lọc theo `betIDs` như lần thật, trộn với lần thật theo giờ (`Merge`), `total` đếm cả hai.
  Không có lần ảo nào (tắt, chưa có tên) ⇒ đúng đường cũ.
- **Công tắc** V347 `game.banca_virtual_board` (mỗi phòng 3, 4 một dòng, **BẬT** sẵn — chủ yêu cầu). Ghi bằng
  `game.admin_set_banca_virtual_board` (`result_setter`), đọc cho trang admin bằng `game.admin_banca_virtual_board` (`admin_board_reader`).
  Trang admin "Bắn Cá": cột "Lịch sử hũ ảo" trong bảng phòng; **bật** chỉ khi đăng ký đóng (cần gạt), **tắt** là phanh (lúc nào cũng được);
  ghi nhật ký `banca.virtual.set`. Tắt ⇒ popup hết lần ảo trong ≤ 30 s.
- **Không đổi:** số hũ thật (2033, 1007, icon sảnh), thông báo, đối soát, nén, bảng lần nổ thật của trang admin.
- **Chấp nhận:** số hũ đang hiện không về mầm sau một lần nổ ảo (nó là số thật); một lần nổ ảo không biết lần nổ thật xen giữa.

## 13. Lịch sử, REST, đối soát, nén

- **Popup "Lịch sử chơi":** một dòng mỗi phiên đã đóng, mã **`CA`** (Q12; `BC` đã là Bầu Cua). `#CA<phiên> - Bắn N phát, Đặt X, Thắng Y`; tiền ròng đọc từ sổ cái như mọi game.
- **Đối soát** (`LedgerReconciler.BanCa.cs`; mỗi kiểm có đột biến đỏ hoặc mục biết trước, và đếm số mục đã kiểm):
  1. phiên mở: ký quỹ = `buy_in + top_ups − staked + won + refunded`; phiên đóng: ký quỹ = 0;
  2. mỗi lô: bút toán ký quỹ của giao dịch `banca:b:<phiên>:<n>` = `−staked + won + refunded` của dòng lô, nhà cái ngược dấu;
  3. mỗi viên đạn của phiên đi **đúng một** ngả {trượt, bắt, hoàn}, ở lô ≥ lô trừ tiền nó; phiên đóng không còn đạn chưa xong;
  4. mỗi cá chết có đạn đã trừ cùng phiên và cùng mức; `won` = mức × hệ số;
  5. phiên mở quá 30 phút không lô nào ⇒ thông báo (không phải vi phạm).
- **Nén P7b** (V341): tham chiếu 30 vào cả năm hàm.
  - Chép **mỗi hàm từ định nghĩa có dấu cao nhất** trên `origin/main` lúc viết. Lúc lập plan cả năm ở `V281_cc30slot_compaction.sql` (`20261106151000`); `sweep_orphan_escrows` ở V281 trùng từng dòng với V261 (đã `diff`). Lúc viết, `compact_rounds` đã sang V265 (§13.1).
  - Chỉ thêm nhánh kiểu 30 và ký quỹ 72; ghi tên tệp gốc trong commit.
  - Phiên đóng quá 30 ngày đi trọn cùng lô, đạn, cá chết, giao dịch, ký quỹ. Bàn đóng mà không còn phiên ⇒ xoá bàn.
    Mã cá tăng theo pha suốt đời bàn (§2.4), nên xoá cá chết cũ không mở lại được con nào.
  - Ký quỹ mở cho lần vào bàn bị từ chối (rỗng, không có dòng phiên, §6.3) ⇒ `sweep_orphan_escrows` thêm nhánh kiểu 72.
- **Công tắc:**
  - `game.game_switch` 400 **đóng** trong V340; `game.session_game` thêm 400;
  - Không có bảng ván ⇒ `GameSwitches.StatusSql` không đổi (như 206, 421: `session_game` cho trang admin biết game có người phục vụ;
    `banca_session` không có `opens_at`/`closes_at` nên `GameStatusCoverageTests` không coi là bảng ván). Sửa `GameSwitchTests`
    (đếm công tắc) và `CardTableSchemaTests` (thêm kiểu 72) cùng commit.
- **REST lịch sử hũ** (đợt H): `GET /cc30/jackpothistory/fish/v2` (hợp đồng §13), không xác thực như client gọi.

### 13.1 Đã làm ở bước F

- **Lịch sử chơi** (`HistoryRounds.BanCaAsync`): `#CA<phiên> - Bắn N phát, Đặt X, Thắng|Thua Y`. N = phát đã trừ trừ phát được hoàn
  (`Σ shots − Σ refunds` của các lô), X = `staked − refunded`, Y = ròng của phiên trên ví chính (sổ cái). Phiên còn mở: chưa có dòng.
  Tên dịch vụ "Bắn Cá" là của dự án — sảnh chỉ gọi game bằng biểu tượng (`deploy/client/available-games.json:4`, `ico_banca`).
- **Đối soát** (`LedgerReconciler.BanCa.cs`), 6 kiểm + 1 thông báo:
  - `BanCaEscrowHoldsWhatTheSessionSays`: phiên mở — ký quỹ = công thức; phiên đóng — 0.
  - `BanCaBatchMovedAsItSays`: lô ròng ≠ 0 ⇒ giao dịch `banca:b:<phiên>:<n>` đúng ròng ở ký quỹ, ngược dấu ở nhà cái, không tài khoản
    khác; lô ròng = 0 ⇒ không có giao dịch. Lô hoàn lúc đóng (nhận ra bằng `intent_hash` = SHA-256 của `banca:out:<phiên>`) là của
    giao dịch đóng.
  - `BanCaMainMovedAsTheSessionSays`: ví chính đi `−buy_in − top_ups + cashed_out`.
  - `BanCaSessionHasOnlyItsTransactions`: mọi giao dịch tham chiếu phiên là vào bàn, một lần nạp thêm (`1..top_up_count`), một lô, hay đóng.
  - `BanCaBulletGoesOneWay` (M12): mỗi viên một ngả, không sớm hơn lô trừ nó, chỉ còn bay khi phiên mở; bắt ⇔ có dòng cá chết đúng
    mức, `won = mức × hệ số`, cùng lô.
  - `BanCaBatchesLeadToTheSession`: lô 1..`batch_seq`; tổng lô, tổng đạn (trừ, hoàn), tổng cá chết = tổng của phiên.
  - Thông báo: phiên mở 30 phút không lô nào (không làm bẩn lượt). Ký quỹ rỗng của lần vào bàn bị từ chối: thông báo ký quỹ mồ côi
    (lời riêng cho Bắn Cá); có tiền hoặc có bút toán thì là vi phạm (`RoundOrphansSql`, như mọi game).
- **Nén P7b** (`V341_banca_compaction.sql`, EF `20261107181000_BanCaCompaction`): sau khi gộp `origin/main` 9774a27, định nghĩa có
  dấu cao nhất của `ledger.compact_rounds` là **V265** (khách Xì Hoàng Gia, `20261106172000`) — không phải V281 như ghi lúc lập plan;
  bốn hàm kia vẫn ở V281. V341 chép đúng từng hàm từ chỗ đó (kịch bản dựng khẳng định mỗi chỗ sửa áp đúng một lần) rồi thêm nhánh 30/72.
  - `staked` của vị thế = `buy_in + top_ups` (thứ rời ví chính); `won − lost` = ròng của phiên — để danh tính N3 của `compact_rounds`
    khớp. Doanh số đạn (`banca_session.staked`) không vào thống kê sau khi nén, như slot cc30.
  - Xoá theo thứ tự cá chết → đạn → lô → phiên. Bàn **không** xoá (dùng lại mãi, §5.5): bỏ ý "bàn đóng không còn phiên ⇒ xoá bàn".
  - Chỉ mục `ix_banca_session_closed` đã có từ V340; V341 chỉ nới CHECK `ck_compaction_batch_kind`, cấp quyền theo cột cho
    `ledger_compactor` và `admin_board_reader` (không cột vé, không đọc bàn), thay năm hàm.
- **Công tắc, game-probe:** không đổi gì thêm — 400 có trong `game.session_game` (V340), `game-probe` coi là game phục vụ theo phiên.

## 14. Câu hỏi cho chủ dự án — **đã chốt 2026-11-07: duyệt theo cột Đề xuất**

Can thiệp là hợp lệ, không hỏi lại. Dưới đây là luật, phạm vi, con số; cột "Đề xuất" là quyết định.

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **Q1** | Thứ tự đợt | **Lõi phòng 1 (A–F) → cá đặc biệt (G) → phòng Rồng, Thiềm Thừ + hũ (H) → admin (I) → bot (J)** | Prompt: một phòng, một súng trước. Phòng 1 chơi trọn được mà không cần G–J (hợp đồng §9). Muốn admin sớm thì đổi I lên sau F |
| **Q2** | RTP mặc định | **96%** mỗi phòng (gồm cả hũ và tính năng khi có); admin chỉnh từng phòng | Game slot của dự án ~93,5%; game bắn cá thường 95–98%. Mỗi phát đúng kỳ vọng RTP nên chỉnh rất thẳng |
| **Q3** | Mức đạn (tối đa 10 mức, cùng số mức ở mọi phòng — giới hạn của client) | Phòng 1: **100 · 200 · 500 · 1K · 2K · 5K · 10K · 20K · 50K · 100K**. Phòng 3 và 4: **1K · 2K · 5K · 10K · 20K · 50K · 100K · 200K · 500K · 1M**. Vào phòng cần ví ≥ mức thấp nhất | Client không có mức nào. Sảnh không hiện mức, chỉ có tên phòng |
| **Q4** | Mô hình tiền (§6.1); đạn client bỏ thì sao | **A — ký quỹ phiên, mang toàn bộ ví chính vào bàn**, tự nạp thêm khi cạn, trả về khi rời. **Hoàn tiền** đạn bay dở mà client bỏ (đồng bộ lại, rời, mất mạng) | B đơn giản hơn nhưng mỗi lô khoá ví chính và đẩy số dư sảnh 5 lần/s. C nhanh gấp ~6 lần nhưng cần thêm một kiểu tài khoản. Không hoàn thì người chơi mất tiền đạn chưa từng được trúng (client tự bỏ, không do người chơi) |
| **Q5** | Nhịp thả cá (client không có) | Như §2.4: pha thường 180 s, ~25–40 con trên màn, rồi một đàn diễu hành (xoay kiểu 0–3), đổi nền mỗi đàn | Mọi con số ở cấu hình phòng, chỉnh sau khi chủ dự án chơi thử |
| **Q6** | Hệ số cá | **Theo ảnh `Info_HSC.png`** (hợp đồng §5.7); cá ngẫu nhiên rút đều theo bước 10. Mực Laser, Cá Bom, ngân sách bom, Vua Cá: chốt ở đầu đợt G | Ảnh là nguồn duy nhất. Cá Đầu Đàn là suy luận (gấp đôi cá gốc) |
| **Q7** | Hũ phòng 3, 4 | **Hũ thật trong sổ** (khuôn Trên Dưới, Mini Slot), nổ theo luật in trên màn (rồng: đủ 7 ngọc; cóc: hạ Thiềm Thừ), admin đặt lệnh nổ được; mầm và góp chốt ở đầu đợt H | Mô hình A (ảo, chia theo cửa) không khớp: game không có cửa, client chỉ có popup nổ cho một người |
| **Q8** | Bot "người bắn ảo" | **Chỉ hiển thị**, 0 dòng DB (loại 1), làm ở đợt J | Bot ví chỉ dành cho game bài (`THIET-KE-BOT-CHUNG.md` §2.4) |
| **Q9** | Can thiệp | **RTP mỗi phòng + auto thua % + lệnh nổ hũ + trang admin "Bắn Cá"** (§11); thêm RTP theo người nếu muốn | |
| **Q10** | Mất mạng, không thao tác | **Giữ ghế 60 s** khi mất mạng; **5 phút không bắn** thì mời ra (`2019`), trả ký quỹ về ví | Client không có hẹn giờ nào; ẩn app (2052) không tính là không thao tác |
| **Q11** | Bỏ các tính năng không cần | **Bỏ**: sự kiện, súng khuyến mãi, săn nhanh, chat. **Hàn Băng: làm sau đợt J** nếu chủ dự án muốn | Client chạy bình thường khi không có chúng (hợp đồng §9.6) |
| **Q12** | Mã lịch sử | **`CA`** (gid 400 tên `CA` ở client) | `BC` đã là Bầu Cua |

**Agent tự chọn** (kỹ thuật; báo nếu muốn khác):
- một đường `/ws/banca` cho cả sảnh và bàn;
- vé bàn `bc1<32 hex>` lưu băm;
- lô 150/300 ms (đo ở B1 rồi chốt);
- trọng tài cá chết bằng DB;
- không lease bàn;
- thế giới từ PRNG có hạt giống (không quyết tiền);
- ghế giữ 60 s;
- bàn trống đóng sau 10 phút;
- câu từ chối dùng đúng mã client có chữ (hợp đồng §14).

## 15. Plan từng bước

Mỗi bước: test của phần đổi xanh (tuần tự `-parallel none`, PG thật `C:\pg-test` cổng 55433) → commit → `NHAT-KY.md`.

```
A. Luật thuần Games.BanCa (+ Games.BanCa.Tests)
   → verify:
     - thời lượng đường = thuật toán client trên 10.000 đường ngẫu nhiên (đối chiếu số tính lại bằng chính công thức JS);
     - RTP đúng tuyệt đối theo từng loại (liệt kê) và mô phỏng ≥ 10⁷ phát trên cơ cấu cá phòng 1: lệch ≤ 3σ;
     - cùng hạt giống ⇒ cùng khung từng byte; mọi đường 2–4 điểm, đầu cuối ngoài màn, cắt vùng nhìn thấy;
     - fid ≥ 1 không trùng; số ô đàn 143/75/182/127; mọi số tiền ≤ 2^53−1;
     - bài kiến trúc: PRNG lịch thả không lọt vào CatchOdds.
     Đột biến M1, M2, M3.
B. B1 đo lô tiền dạng Bắn Cá (ký quỹ + house_capital + dòng lô + 0–3 cá chết), 1/4/16 người × chu kỳ 100/150/250 ms ⇒ chốt chu kỳ
     (luật: p99 ≤ 30 ms ở 4 người). Ghi số vào §6.4 và NHAT-KY.
   B2 V340 (20261107180000) + BanCaSessionStore (vào bàn, lô, nạp thêm, rời, quét)
   → verify trên PG thật:
     - COUNT bút toán; ký quỹ = công thức sau từng việc; tổng ví + ký quỹ + nhà cái không đổi;
     - mọi kịch bản tiền ở §8 (giết phiên DB từng điểm, đua, gửi lại cùng khoá / khác nội dung);
     - LiveMigrationTests, GameSwitchTests (+400 đóng), CardTableSchemaTests (+72), DependencyRules, GameRulesPurity.
     Đột biến M4–M8.
C. Cổng gf + sảnh: /ws/banca, bắt tay subprotocol, mã MessagePack (nhận float64), 3999, 3000/2019, 1031 → 1001 + 1007,
   1006 (bàn, ghế, phiên, vé), 1002, các khung bỏ qua; IPMaster88 trong /cc30/config.json (một dòng)
   → verify: socket thật đầu–cuối MỖI khung (Platform.GameHost.Tests, bộ mã như msgpack-lite: float64 cho số lớn);
     subprotocol được trả đúng; đường /ws/banca không lọt vào cổng realtime.
     Đột biến M9.
D. Bàn + thế giới cá: BanCaDesk (2006, 2022/2028, 2002 RoomData, 2038/2052), vào lại bằng vé (3001), 2003/2008,
   xả host, đọc lại cá chết
   → verify (đồng hồ tiêm):
     - người vào sau nhận cá với BuildTick gốc;
     - dựng lại vị trí từ 2002 bằng công thức client khớp thế giới server;
     - host mới dựng lại đúng thế giới từ hạt giống + cá chết.
E. Bắn – trúng nối tiền: 2005 → lô, 2007 → xét → RNG → lô → (sau COMMIT) 2007 cả bàn + 2037; 205; hoàn; đá 2019; giữ ghế khi mất mạng
   → verify:
     - socket thật: 500 phát, sổ cái khớp từng viên; kịch bản §8 qua socket;
     - client thật cục bộ (e2e/banca-local.mjs, phòng 1): vào, bắn, bắt, ẩn/hiện, rớt mạng, rời; đối soát sạch.
     Đột biến M10, M11.
F. Lịch sử "CA", LedgerReconciler.BanCa, V341 nén P7b (chép từ V281), GameSwitches.StatusSql, session_game, game-probe
   → verify: mỗi kiểm đối soát đỏ khi sửa tay một dòng DB nháp, đếm số mục đã kiểm > 0; LedgerCompactionTests; bài nén của làn.
     Đột biến M12.
   ⇒ Hướng dẫn thử phòng 1 cho chủ dự án (chơi như người thật).
G. Cá đặc biệt (§9) sau khi chốt Q6 → verify: mô phỏng RTP gồm tính năng; socket thật mỗi khung 2014/2055/2032; client thật.
H. Phòng 3, 4 + hũ (§10; V343) sau khi chốt luật rơi ngọc, Thiềm Thừ, mầm/góp → verify: nổ hũ đúng sổ, gửi lại cùng khoá,
   chết giữa lúc nổ; REST lịch sử hũ; client thật.
I. Admin (V342; định nghĩa hàm thuộc vai trò NOLOGIN) → verify: bấm thật trên trang admin cục bộ; audit.
J. Bot hiển thị → verify: 0 dòng DB cho khách (e2e đếm), không tên nào ở hai nơi.
K. Soát đối kháng 1 vòng (đường tiền + bắt cá); vòng 2 chỉ khi có lỗi cao về tiền. python -B tools/test_service_tags.py.
   Gộp origin/main vào game/banca, build cả solution, chạy lại test của làn, đẩy origin game/banca, báo lead.
```

## 16. Tệp dùng chung (chỉ thêm dòng của làn)

- **Mã và cấu hình:**
  - `CLAUDE.md` (thuật ngữ);
  - `backend/Dockerfile`, `Platform.slnx`, `Platform.Infrastructure.csproj`, test `csproj`;
  - GameHost `Program.cs` (hai dòng: `AddBanCa`, `MapBanCa`);
  - `Games/Cc30/Cc30Rest.cs` (khoá `IPMaster88` trong `RemoteConfig`);
  - `LedgerPrimitives` (72, 30), `LedgerCompactor`, `LedgerReconciler*`, `ReconciliationReport` (thêm ở **cuối** enum);
  - `GameSwitches`, `HistoryRounds` (`RoundCode`/`GameName`; đợt H thêm `JackpotGate`);
  - `deploy/compose.yml` (đợt H/J: công tắc hũ, `Crowd__Uses__400__*`).
- **Test dùng chung:** `DependencyRulesTests`, `GameRulesPurityTests`, `LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `CardTableSchemaTests`, `LedgerCompactionTests`, `CompactionWorld`, `RoundReconciliationTests`, `AdminDefinerTests`.
- **Trang admin (đợt I):** `Platform.Admin/web/src` (`Games.tsx`, `App.tsx`, `AutoLose.tsx`, `api.ts`), `BackofficeServiceCollectionExtensions`, `AdminGameEndpoints`.
- **Tài liệu:** `docs/README.md`, `docs/NHAT-KY.md`.
- **Không chạm:** `Games/Cc30/` ngoài một dòng `IPMaster88`; `Realtime/**`; `Caddyfile`.

## 17. Đột biến (12, chỉ mã tiền và bắt cá; ghi kết quả vào `NHAT-KY.md`)

| # | Đột biến | Bài phải đỏ |
|---|---|---|
| M1 | `CatchOdds` dùng `m + 1` | RTP liệt kê từng loại |
| M2 | Kỳ vọng cá ngẫu nhiên tính sai (lấy hệ số nhỏ nhất) | RTP liệt kê, mô phỏng |
| M3 | Thời lượng đường bỏ lấy mẫu Bézier (đo dây cung) | đối chiếu thuật toán client |
| M4 | Bỏ `UNIQUE (session_id, bullet_id)` của cá chết | `A_bullet_resolves_once` |
| M5 | Bỏ điều kiện `batch_seq = n − 1` (rule 18) | `Two_batches_with_one_number_apply_one` |
| M6 | Ký quỹ không cộng tiền thắng | ký quỹ = công thức sau từng lô |
| M7 | Bỏ khoá chính `(desk_id, fish_id)` | `One_fish_pays_once_across_sessions` |
| M8 | Dựng intent của lô trong vòng thử lại (RNG lại mỗi lần) | `A_batch_killed_anywhere…` (cùng khoá khác nội dung) |
| M9 | Đổi khoá dây `staId` → `staid` | e2e socket |
| M10 | Gửi `2007` bắt cá trước COMMIT | `A_catch_is_told_only_once_its_batch_has_committed` (trigger tạm làm lô có cá chết hỏng lúc ghi) — **đỏ** |
| M11 | Kho trả phát trúng của đạn chưa từng trừ (như đạn 100) | `A_bullet_resolves_once_and_a_bullet_never_charged_catches_nothing` — **đỏ** (lô vỡ ở `fk_banca_kill_bullet`: khoá ngoại là lớp chặn cuối, kiểm C# giữ lô không vỡ) |
| M12 | Tắt kiểm "mỗi viên một ngả" của đối soát | bài đối soát với DB nháp sửa tay |

## 18. Rủi ro và giới hạn đã biết

- **Dòng nóng `house_capital`** (§6.1): mọi game chung trần ~150–270 giao dịch/s. Bắn Cá thêm ~3–5 lô/s mỗi người bắn. Đủ cho sandbox; nhiều người thật thì sang C.
- **Client nhận vơ được:** 2007 không mang vị trí, nên client sửa có thể báo trúng bất kỳ cá nào đang sống. Server chỉ chặn được theo đời cá, đạn và nhịp. Kỳ vọng mỗi phát vẫn đúng RTP; sandbox không có người chơi ngoài.
- **Đồng hồ client:** `ServerTime` không bù trễ mạng ⇒ cá lệch vài chục ms giữa máy khách và server. Biên đời cá 1,5 s che việc này.
- **Đổi host:** cá do khách ảo bắt (đợt J) có thể hiện lại sau khi đổi host. Đạn bay dở được hoàn.
- **Luật không có trong client:** nhịp thả cá, rơi ngọc rồng, luật Thiềm Thừ, Vua Cá, Cá Bom là do dự án tự định. Ghi rõ trong cấu hình phòng, chủ dự án chỉnh được.
- **Soát đối kháng bước K (đã sửa):** cóc của một bàn có thể kẹt (bước host quyết mà DB không nhận thì không ai kéo xuống ⇒ mọi phát
  vào cóc trả 0) — giờ lần đọc DB khi host không còn bước cóc nào đang ghi là sự thật, hạ được; Rồng có thể quyết hai lần nổ trong một
  lô (lô bị từ chối 8 lần rồi đá người) — giờ một lần nổ đang ghi thì không quyết lần nữa; ghế bị từ chối (`Stale`, `Closed`) vẫn nhận
  lệnh mà không ghi — giờ thôi nhận lệnh, nhả cá đang chết, `Stale` thì đá với mã "đăng nhập nơi khác"; cần gạt đọc lỗi vẫn ép — giờ quên
  lệnh và auto thua tới khi đọc lại được; ngọc theo lệnh trả như rơi hiếm (6 ngọc ở mức 1 tr ≈ 88,6 tr, hơn mầm hũ) — giờ trả như rơi
  chắc (`chance_bp` 10 000: 0,96 × mức); nạp thêm mà mất câu trả lời thì ghế giữ ký quỹ cũ và báo 205 — giờ lấy số ký quỹ DB trả về;
  mở phiên đọc lại dòng phiên sau COMMIT — giờ chỉ đọc khi lần trước đã ghi.
- **Còn lại sau soát (chưa sửa, hiếm):** lô nổ khoá [ký quỹ, nhà cái, hũ] trước rồi mới tới dòng phiên/bàn, lô thường ngược lại ⇒ có thể
  deadlock giữa một lô nổ và lô của ghế khác cùng chạm một con cá (PostgreSQL gỡ, sổ cái thử lại; không lệch tiền). Kho tin host ở vài
  điểm (bậc thưởng cóc đúng bậc kế, cóc còn sống khi rơi xu, lần nổ Rồng đủ 6 ngọc — đối soát bắt điểm cuối sau sự việc). Lô không có
  tiền commit bằng token ngân sách 5 s (gửi lại cùng lô gỡ được).
- ~~**Hũ hiện 0 ở sảnh** tới lần đầu có người vào phòng 3 / 4~~ — sửa 2026-11-08: game host nạp mầm hai hũ ngay khi công tắc 400 mở
  (`BanCaJackpotSeeder`); icon "SUN CÁ" ở sảnh chính hiện **hũ lớn hơn** trong hai hũ (chủ dự án chọn; `BanCaJackpotReader`, một dòng
  gid 400 trong `/api100/gameapi/public/jackpot/all`, chỉ khi công tắc mở; hũ chưa nạp hiện mầm như icon Trên Dưới / slot cc30). Icon
  đọc danh sách này một lần lúc tải trang (như mọi game không phải mini slot).
- **15–20 s đầu vào phòng không thấy cá** (lead thấy trên prod 07/11) — **đã rõ, sửa ở client: vá #32** (`docs/VA-CLIENT.md`). Máy chủ gửi
  đúng từ đầu (bàn prod 1 lúc người đầu tiên vào, giây 30,019 của thế giới: 31 cá sống, 22 trong màn trong 2002); client dựng cá ngay, đúng chỗ,
  đục, đúng lớp camera — nhưng material của cá (`colorMask_spine`, `colorMask_sprite`), của Rồng và Thiềm Thừ (`brightness_spine`) và vài hiệu
  ứng trỏ tới effect mà dự án client dựng lại không có ⇒ material không có pass ⇒ không vẽ. Cá thường **chưa bao giờ** hiện; thứ hiện sau vài
  chục giây là Cá Đầu Đàn (`LeaderFish1993`, vật liệu mặc định) và hiệu ứng. Vá #32 dựng lại 6 effect theo đúng uuid; kiểm bằng
  `e2e/banca-fish-flow.mjs` (cá được vẽ trong 2 s, ở bàn mới và ở bàn đang chạy).
