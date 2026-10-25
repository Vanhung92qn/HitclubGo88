---
name: tlmn-bot-arena
description: "Sàn đấu đo bot TLMN — 16 ý tưởng đo, 3 sống; quy luật \"hình dạng thắng, thái độ thua\"; bot hiện +950..1150 chip/ván so mốc"
metadata: 
  node_type: memory
  type: project
  originSessionId: 7dfcb026-2be1-4b17-b6c1-77656d30f6e6
  modified: 2026-10-17T11:32:25.850Z
---

🔴 **CHỐT 2026-10-17 — Bias thiết kế não bot game bài (xem [[p8-admin-labels-and-cardgame-bias]]):**
Thứ tự ưu tiên thắng khi nhiều loại tài khoản cùng bàn: **MARKETING > BOT > USER**.
Bot được thiết kế để thắng user (chủ dự án). Tính năng này hợp lệ — server xu ảo, 1 người chơi = chủ.
Agent thiết kế BotBrain TLMN và mọi game bài khác **phải** bảo đảm bot có lợi thế hơn user.

**Bot TLMN chơi bằng tiền nhà cái, và hai sổ cái tách rời nên bot thua = IN TIỀN THẬT.** Vì vậy
sức mạnh bot là vấn đề **đường tiền**, không phải trải nghiệm. Quy tắc đã chốt: **không ý tưởng
nào lên bàn nếu sàn đấu chưa nói nó kiếm được tiền.**

## Sàn đấu

`tests/CardGame.Tests/TienLenArena.cs` — bot đánh bot qua **chính engine luật thật**, quyết toán
bằng `TienLenQuyetToan` thật nên "chip" ở đây = chip trên bàn thật, đã trừ phế.

🔴 **Thước đo phải tự được đo.** `TienLenRandomBrain` là sàn tham chiếu; sàn đấu bắt buộc phải cho
khoảng cách rõ rệt (**89,5% / 10,4%** ở bàn 2). Khoảng cách đó teo lại thành nhiễu ⇒ **mọi con số
khác vô giá trị**, sửa sàn đấu trước.

🔴 **Xoay ghế.** Bản đầu để mỗi đấu thủ một ghế cố định: hai bản sao **y hệt** ra `53,3 / 46,7` qua
4.000 ván (>4 độ lệch chuẩn). Vị trí đáng ~3 điểm thắng. Đấu thủ `b` nay ngồi ghế `(b + ván) % n`.

## Bot đang chạy (3 năng lực sống sót)

| | |
|---|---|
| `BlockFinisher` | chặn người còn **đúng 1 lá**, **chỉ khi ván còn ≤2 người** |
| `MinimiseTurns` | chọn nước để lại tay bài cần **ít lượt nhất** — cải tiến lớn nhất |
| `LeadGarbageFirst` | dùng quyền dẫn **bào rác**, không khoe cơ bắp |

**So với mốc:** +1.157 (2 ghế) · +1.000 (3 ghế) · +953 (4 ghế) chip/ván.

## 🔴 QUY LUẬT RÚT RA — 16 ý đo, 3 sống

**Sống sót = về HÌNH DẠNG BÀI.** **Bị loại = về THÁI ĐỘ.**

Riêng họ "đừng ăn vòng này" bị loại **4 lần** (−246 → −675 chip/ván). Lý do có vẻ cấu trúc:
*từ chối một vòng là giao lại quyền dẫn, mà quyền dẫn là cơ chế DUY NHẤT để hết bài.*

Đã bị loại (đều ghi số trong `TienLenBrainOptions.cs`): đếm bài riêng lẻ · giữ quyền dẫn · không
xé bộ (bị `MinimiseTurns` bao trùm) · biết nhịn/bỏ lượt (−491) · gài bẫy (−220) · ép bài cuối ·
xả bài phạt · đọc bỏ lượt khi DẪN (−847, tệ nhất) · cướp cái khi ĐỠ · lao khi dẫn sâu · ôm khi
thua sâu (−675) · tránh bài chết.

## Ba bài học đắt nhất

1. **Trực giác đúng, cắm sai chỗ.** Ba ý hỏng cùng kiểu: "biết nhịn" (cắm vào *bỏ lượt*), "giữ
   quyền dẫn" (cắm lúc *đã có* quyền dẫn), "đọc bỏ lượt" (cắm vào nhánh *dẫn* thay vì *đỡ*).
   Không lần nào suy luận ra được — **chỉ sàn đấu tách được**.
2. **Số trông như "chẳng có gì xảy ra" thì thường là thật.** Ba cấu hình trùng khít từng chữ số
   với một công tắc chẳng liên quan ⇒ lộ ra **điều kiện bị ngược**: phải là `M >= T` (nước tôi đỉnh
   M, họ bỏ lượt trước bộ đỉnh T), tôi viết `T >= M`.
3. **Đừng gộp hai thay đổi vào một công tắc.** Gộp "lao + ôm" ra −763; tách ra mới thấy **ôm gánh
   toàn bộ lỗ**, lao thì gần như vô hại.

## Bước tiếp theo, nếu muốn mạnh hơn

Heuristic viết tay **đã cạn** — 9 ý liên tiếp bị loại, cả hai họ. Muốn hơn nữa phải đổi **LOẠI**
phương pháp: lấy mẫu bài đối thủ khớp với những gì đã đánh/đã bỏ lượt, mô phỏng vài lượt, chọn
theo **kết quả** thay vì theo đại lượng thay thế. Đó là hạng mục riêng, phải quyết có chủ đích.

🔴 **CẤM tuyệt đối:** cho bot nhìn bài nhau/bài người chơi. Chốt kiểm
`BotTests.BotView_KHONG_duoc_chua_bai_cua_ai` canh điều này bằng **danh sách cho phép có ghi lý do**
— thêm trường mang thông tin bài mà không khai là đỏ. Xem [[cardgame-socket-lac-may-chu]],
[[tlmn-loi-choi-2026-09-24]].
