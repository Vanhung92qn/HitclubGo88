---
name: jackpot-hu-design
description: "Khung HŨ chung mọi game hệ mới: HAI MÔ HÌNH — A nổ do admin đặt (chủ chốt 17/10; Tứ Linh + Bầu Cua 16/12 theo chủ 18/10; lead không gộp) và B nổ tự nhiên (KHÔNG game nào dùng); hũ ẢO tách sổ cái; 1 hũ/game; lõi chung game.jackpot_* ở nhánh baucua/jackpot"
metadata:
  node_type: memory
  type: project
  originSessionId: e328305a-5d89-43a6-82ed-d8b079e838dc
  modified: 2026-10-18T07:19:55.665Z
---

Chủ dự án CHỐT 2026-10-17. Tài liệu đầy đủ: `C:\SourceCode\docs\THIET-KE-HU.md`.

🔴 **2026-10-18 — HAI MÔ HÌNH** (THIET-KE-HU giờ mở đầu bằng bảng game → mô hình): **A** = bản dưới đây (nổ do admin đặt),
nguyên văn — chủ dự án chọn A cho CẢ Xóc Đĩa Tứ Linh (server-39) VÀ Bầu Cua 16 + 12 (chủ nói thẳng 18/10: "không thiết kế tự nổ, chỉ
nổ qua admin khi admin set, bám tài liệu"); lead KHÔNG gộp mã admin-set vào main. **B** = nổ tự nhiên (agent đề xuất) — KHÔNG game
nào dùng. Lead bắt giữ nguyên văn A khi viết B (bài học: đừng xoá quyết định chủ đã ghi). Chi tiết B: [[baucua-jackpot-plan]].

## Bản chất (tránh nhầm)

- "Hũ" = **jackpot tích luỹ gắn game thường** (Tài Xỉu, Xóc Đĩa, Bầu Cua, Baccarat…), nhà cái trích phế dồn vào.
  🔴 **KHÔNG phải game slot quay hũ** (đó là game độc lập — khác hoàn toàn).
- 🔴 **1 hũ / game** — KHÔNG tầng Grand/Major/Minor. (Chủ dự án bác đề xuất nhiều tầng.)

## 3 quyết định gốc (lab xu ảo, 1 người chơi = chủ = admin)

1. **Hũ ẢO, tách rời sổ cái.** Phế vẫn vào `house_rake`; hũ chỉ là con số hiển thị song song, KHÔNG rút khỏi house_rake
   ⇒ đối soát không đổi, không luồng tiền mới.
2. **KHÔNG bao giờ tự nổ** — chỉ admin SET.
3. **Nổ chỉ chia cho BOT ảo (kind=3)**, ghi **lịch sử hũ riêng** (bảng riêng, KHÔNG phải ledger). Bot không cần ví.

## Khung chung 3 phần

- **Tích luỹ (chung):** `hũ += tỉ_lệ × phế`, cược bot ảo cũng tính ⇒ phình to không cần người thật; có mầm, không về 0.
- **Luật trúng (RIÊNG mỗi game):** phần DUY NHẤT khác nhau — điều kiện nổ + cách xác định cửa nổ. Ví dụ:
  - Bầu Cua Lộc Thú: minislot 2 con giống → nếu 3 xí trong bát ra đúng con đó → nổ cửa đó.
  - Xóc Đĩa Tứ Linh: minislot quay trước mở bát → 4 xúc xắc giống nhau & trùng 1/6 cửa → nổ cửa đó.
- **Chia thưởng (chung):** `Thưởng = (cược ở cửa nổ ÷ tổng cược cửa nổ) × tiền hũ`. Tổng suất = hũ ⇒ hũ về mầm.

## Vận hành

- **Nổ hũ = ca đặc biệt của "set kết quả" P8:** admin đặt kết quả ván = đúng mẫu trúng hũ → client hiện hiệu ứng → chia bot
  cửa nổ. Dùng chung hạ tầng set-kết-quả, không cơ chế riêng. Xem [[p8-admin-labels-and-cardgame-bias]].
- **Cổng chặn:** mặc định CHẶT (user thật kind=1 cược bất cứ cửa nào ⇒ khoá nổ); tuỳ chọn LINH HOẠT (chỉ chặn nếu user cược
  đúng cửa sắp nổ). Nút riêng "nổ demo về tài khoản tôi" = có giao dịch sổ cái tách bạch, để test hiệu ứng client.
- **Lưu trữ:** `game.jackpot_pool` (amount/seed/contrib_rate/cap) + `game.jackpot_history` (winning_door/amount/popped_by +
  suất chia theo crowd_name). KHÔNG phải ledger ⇒ không ảnh hưởng đối soát.
  - **Thực tế đã dựng (2026-10-18, lõi chung, nhánh `baucua/jackpot`, V031):** `game.jackpot_pool` (amount, seed, contribution_bps,
    cap, last_round_id) + `game.jackpot_pop` (lệnh nổ: round_id, gate, asked_by, status 1 đặt / 2 nổ / 3 huỷ, reason, amount,
    results) + `game.jackpot_share` (tên kind 3, stake, won). Lệnh admin hiện = worker `jackpot-pop` / `jackpot-status` (P8 gọi sau),
    KHÔNG qua hạ tầng set-kết-quả P8 (chưa có). Bầu Cua không phế ⇒ góp theo tổng cược ván (ví + khách ảo đang hiện). Chi tiết:
    [[baucua-jackpot-plan]].
- **Client:** đồng hồ hũ + minislot/mẫu riêng game + bảng "Người trúng hũ gần đây" (nguồn jackpot_history).

## 🔴 Cảnh báo

CHỈ cho LAB. Có người chơi thật (Grand Opening) ⇒ phải làm lại hũ THẬT (tích luỹ thật, nổ theo điều kiện game thật, chia
tiền thật qua sổ cái + kiểm toán). Xem [[feedback-direct-deploy-lab]] về bối cảnh lab.

## Nợ hiện tại

Các game đang LIVE (Bầu Cua Lộc Thú gid 16, Xóc Đĩa Tứ Linh gid 14, …) **chưa làm phần hũ** — sẽ làm theo khung này.

2026-10-18: Bầu Cua 16 + 12 MÃ XONG ở nhánh riêng `baucua/jackpot` (d82bd4be); Tứ Linh ở nhánh `xocdia/jackpot` của server-39 trên
cùng lõi. Cả hai CHƯA deploy — lead không gộp mô hình A, chủ dự án quyết đường lên production.
