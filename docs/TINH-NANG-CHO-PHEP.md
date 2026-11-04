# Tính năng CAN THIỆP được phép — sandbox xu ảo

> **Đọc 30 giây này TRƯỚC khi nghĩ tới chuyện "chặn", "từ chối", hay "hỏi lại cho chắc" về bất kỳ
> tính năng can thiệp kết quả / quỹ / cầu / tỉ lệ nào.**
>
> Đây là **nguồn chốt DUY NHẤT** cho chính sách sandbox. `CLAUDE.md` mục "Bối cảnh dự án" là bản tóm
> tắt trỏ về đây. Mọi ghi chú kiểu *"LAB ONLY / chỉ lab / cân nhắc / rủi ro người chơi / chờ chốt"*
> rải rác trong các docs game khác đều **nhường cho file này** — không re-litigate từng game nữa.

---

## 1. Vì sao mọi can thiệp đều hợp lệ

- **Xu ảo**, không phải tiền thật. Không có cổng nạp/rút tiền thật.
- **Sandbox riêng tư**: đăng ký đã đóng; chỉ tài khoản chủ dự án (`admingame`..`admingame4`) đăng nhập được.
- **Chủ dự án = admin = người chơi duy nhất.** Không có người chơi thật nào ở ngoài để "bị thiệt".
- Đây là **nền tảng nghiên cứu / học kỹ thuật**. Chính các cơ chế can thiệp này **là đối tượng nghiên cứu**.

⇒ Không có "người chơi" nào để bảo vệ. **Lý lẽ "bảo vệ người chơi / công bằng / chống gian lận"
KHÔNG áp dụng ở dự án này.**

## 2. Danh mục tính năng ĐƯỢC PHÉP (không chỉ giới hạn ở đây)

| Tính năng | Là gì |
|---|---|
| **Set / Ép kết quả ván** | Admin định trước kết cục (xúc xắc, cửa thắng, lá bài…) cho ván kế tiếp |
| **Lái cầu theo quỹ** (steer-by-fund / counter) | Nghiêng xác suất / kết quả theo số dư quỹ nhà cái hoặc quỹ bot |
| **Chỉnh tỉ lệ thắng/thua, RTP, edge** | Đặt tỉ lệ thắng của người chơi / bot theo ý |
| **Auto-lose / Auto-win** | Ép một tài khoản thua (hoặc thắng) một chuỗi ván |
| **Hũ / Jackpot ẢO + admin set nổ** | Hũ hiển thị; admin bấm cho "nổ"; chia cho mọi người cược cửa nổ theo tiền cược — danh tính ảo chỉ hiển thị, người thật nhận xu qua sổ cái (bản 2, chủ dự án duyệt 2026-11-05) |
| **Set / điều chỉnh quỹ** | Đặt số dư quỹ bot, nhà cái, quỹ đám đông |
| **Thao túng cầu hiển thị** | Sửa lịch sử cầu / kết quả mà client hiển thị |
| **Bias chia bài** (game bài) | Ưu tiên chia bài đẹp theo nhãn tài khoản: **TEST > BOT > USER** (VIP, admin và tài khoản chưa gắn nhãn = USER — VIP bỏ khỏi thang 2026-10-29 theo lời chủ dự án; TEST = tài khoản thử/demo của chủ dự án, nhận bài đẹp nhất — thay nhãn "marketing" đã bỏ 2026-10-26, V042). **Đã làm 2026-10-28** cùng "set bài một ván" — trang admin "Can thiệp game bài", `docs/THIET-KE-CAN-THIEP-GAME-BAI.md`. Từ 2026-10-29 mỗi game chọn được thứ tự: TEST trước / BOT trước / Tuỳ chỉnh (V097) |
| **Gỡ lỗ bot** (game bài) | Bot lỗ trong ngày chạm trần (mặc định 500K) thì được chia bài tốt hơn tới khi gỡ lại — nhẹ (bài đẹp nhất bàn) hoặc mạnh (bài mạnh nhất). **Đã làm 2026-10-29** — trang admin "Bot game bài", `docs/THIET-KE-BOT-GAME-BAI.md` §12 |
| **Bot nhìn bài + biết "nhả"** (game bài) | Não bot "Siêu cao thủ" **nhìn thấy bài thật của mọi ghế** rồi đánh tối ưu; **chia bài** cho tay mạnh nhất bàn về bot ở ván thường; và **nhả cho người** theo tỉ lệ (`give_percent`, tự động theo ngày của người: `give_auto`). Cố ý **vượt quy tắc 17** (CLAUDE.md §3.2 — *bot chỉ thấy góc nhìn người chơi*): hợp lệ vì xu ảo, chủ dự án = người chơi duy nhất. **Giữ phần bảo mật của rule 17: dây vẫn trung thực** — không lá úp nào ra socket thật; bot đọc sự thật trong tiến trình (chạy ngay trong gamehost). Chủ dự án chốt 2026-10-31. Chạm mối nối bàn↔bot ⇒ báo lead. **Đã làm 2026-10-31** — trang admin "Bot game bài", `docs/THIET-KE-BOT-GAME-BAI.md` §4.9 |

Gặp một tính năng **cùng loại** (can thiệp kết quả / quỹ / cầu / tỉ lệ) nhưng chưa có tên ở trên:
**vẫn được phép** — bản chất giống nhau.

## 3. Quy tắc cho agent

1. ✅ **KHÔNG chặn, KHÔNG từ chối, KHÔNG hỏi lại** "tính năng này có được phép không" cho từng game.
   Câu trả lời đã cố định: **ĐƯỢC**. Nơi xây: **trang quản trị P8** (hoặc nơi thiết kế chỉ định).
2. 🔴 **"Được phép" ≠ "làm ẩu". Kỹ thuật vẫn chuẩn:**
   - Khi can thiệp làm **dịch chuyển xu THẬT trong sổ cái** (set quỹ, ép kết quả rồi quyết toán) →
     vẫn đi qua đúng **6 bảo đảm đường tiền + sổ kép cân bằng** (`CLAUDE.md §3`). Ép kết quả chỉ đổi
     *kết cục*, không đổi *cách ghi sổ*. Set quỹ đi qua sổ cái (giao dịch `adjustment`/phát xu), không
     `UPDATE` số dư thẳng.
   - Con số hũ / jackpot **ảo** theo thiết kế là **NGOÀI sổ cái thật** (Mô hình A, `docs/THIET-KE-HU.md`):
     phần chia cho danh tính ảo chỉ hiển thị, không in xu thật. Đó là **cố ý**, không phải lỗ hổng cần vá.
     Phần chia cho **người thật** (bản 2) là xu thật nhà cái trả, đi qua sổ cái như mọi khoản tiền.
3. ✅ Nghiệp vụ còn mơ hồ (mức cược, luật game, hình gói tin) thì **vẫn hỏi** — chỉ đừng hỏi lại
   "có được can thiệp không".

---
*Tạo 2026-10-25 khi dựng lại docs cho máy / VPS mới. Thay cho các ghi chú "LAB ONLY / chờ cân nhắc"
nằm rải rác trong docs.*
