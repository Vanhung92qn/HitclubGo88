## Hệ mới C:\SourceCode

- [🔴 Hệ mới C:\SourceCode](he-moi-sourcecode.md) — .NET 10+PG; Tài Xỉu + Tiến Lên + Sicbo LIVE + bot cược/chat/persona/P&L + roaming đa game + bot Sicbo LIVE + ngân sách bot 25/s + dọn outbox + nén sổ cái P7b + Sicbo remains (prod = main e7c5d7c1 (… + HŨ 16/12/14 + CHỈNH CẦU Tài Xỉu (bảng kiểu bàn, lọc người thật/marketing) LIVE; "AUTO thua" lead KHÔNG gộp; V031–V033 + V037–V038 + V040; pha 4 = V039; cổng lab dùng chung; client LIVE 01355f5dedc6115f (#10+#11+bảo trì), V030+V034+V035+V036; Client main fdd7d108 (#10+#11 chưa phát hành); bảo trì game đang làm (server-b8); luồng lobby V035; CSP admin chặt; bàn ảo Xóc Đĩa thường BẬT) + client 01355f5dedc6115f (patch #9→#11 + bảo trì), main 55d4583f, 2026-10-17; 22/10 chủ ra lệnh gộp hũ/set kết quả vào main ⇒ lead gộp CHỈ KHI có cổng lab (đăng ký đóng + --owner-account + audit + ép chỉ ván không vị thế); sandbox docs (CLAUDE.md §Bối cảnh + P8 game-control + THIET-KE-HU) ĐÃ commit f16f0da3+55d4583f (20:00 17/10); phát hành client: dry-run → client-stage → stage --client trên commit prod → client; Xóc Đĩa thường gid 9 LIVE MỞ (17/10 15:57 VN); Bầu Cua thường gid 12 LIVE MỞ + bàn ảo; lead = server-2d sau khởi động lại; game 9 + 12 đưa vào ĐÓNG trước mã — game-probe đã cho qua; Xóc Đĩa thường gid 9 + seam phòng nhà cái (server-58); Bầu Cua thường gid 12 bắt đầu (server-69); Tài Xỉu TOÀN ẢO: đại gia BẬT, bot ví TẮT; bàn ảo Sicbo+Bầu Cua+Xóc Đĩa BẬT, tên kind 3; bàn ảo Bầu Cua BẬT; keeper đăng nhập bot trên worker; Bầu Cua Lộc Thú gid 16 LIVE MỞ; Xóc Đĩa Tứ Linh gid 14 LIVE MỞ (2026-10-16 01:12 VN, bàn ảo TẮT); cổng Dual; roster 2.000 bot; thiết kế bot chung ĐÃ CHỐT main afb1575; quy ước họ/bản game trong CLAUDE.md); đọc "ĐIỂM NỐI LẠI"; CI chạy trên VPS prod; Write/Edit đổi chuỗi thoát unicode
- [Lưu trữ 2026-10-04](luu-tru-ban-giao-2026-10-04.md) — 🔴 DỪNG hệ cũ; kho C:\SumClub-LuuTru
- [Reset nạp/rút 2026-10-05](reset-du-lieu-nap-rut.md) — 🔴 đã xoá 8 bảng; lùi bằng zz_Reset20261005_*
- [Bầu Cua (hệ mới)](baucua-trinh-sat.md) — 🟢 XONG 17/10: gid16 Lộc Thú + gid12 thường LIVE MỞ, bàn ảo cả hai BẬT, baucua-flow trong bộ staging mặc định (main 125e329); bàn ảo tên kind 3 qua CrowdNames; 🔴 cấm tạo tài khoản prod để soi (đúc xu); bot ví CHỈ game bài
- [Hũ Bầu Cua 16+12](baucua-jackpot-plan.md) — ✅ LIVE prod 3641be8d 22/10 (MÔ HÌNH A, chỉ nổ khi admin set; cùng Tứ Linh; chủ ra lệnh không test, chủ tự thử nổ); nhánh baucua/jackpot-main c95ad09b; đọc hũ trong vòng kể hạn 1 s; lệnh jackpot-pop/-status; 317 sảnh để ngoài; 🔴 bẫy commit-msg cũ trong scratchpad
- [Sicbo cc30 (hệ mới)](sicbo-cc30-trinh-sat.md) — gid 407; ✅ 17/10 CrowdRace LIVE a1bde34 (người đua Sicbo+Bầu Cua 16+Tứ Linh 14 theo băm riêng, kiểm id thật sạch); 16/10 ed3e410 LIVE: khách, ứng viên ghế (13/5,5') và người đua đều là tên kind 3 qua CrowdNames — KHÔNG còn bot ví; trước đó prod d2e0c04 (bot ẢO TOÀN BỘ, ghế = 7 người giàu nhất người/bot như nhau, Vinh danh ảo kind-3, LOW hai tab, 🔴 token tự gia hạn — client KHÔNG gửi exTkn) + client a6fa11a28a77106e (chat 0K); 🔴 khung BT: betAmount là TỔNG, client tự gửi lại lệnh
- [Xóc Đĩa hệ mới](xocdia-hemoi-trinh-sat.md) — gid 14 Tứ Linh MỞ (33 s/ván); gid 9 thường MỞ 17/10 08:57Z (6 bàn 100…100K, mM = 1× mức, client #8 463cd193036d5973 LIVE); tiếp: bàn ảo A, bỏ DEFAULT 14, e2e xocdia-flow; tôi server-39, lead server-2d (tên đổi mỗi lần khởi động)
- [Nén sổ cái P7b](ledger-compaction-p7b.md) — LIVE 35a9c9c, lịch 04:30 VN BẬT; giữ 30 ngày; 🔴 LDG08 = sự cố tiền; loại giao dịch mới gắn ván phải khai trong compact_rounds
- [Sicbo bot 1 request/ván](sicbo-bot-one-request-per-round.md) — Index=1; tách nhiều request phải gửi TỔNG dồn + đổi Index
- [Tài khoản ở sảnh (server-fd)](lobby-account-features.md) — két/lịch sử/thư/OTP SĐT/Telegram; chủ CHỐT Q1–Q6 18/10; Bước 1 KÉT + Bước 2 LỊCH SỬ LIVE; 🔴 lịch sử chơi = CHỈ ván cược LIVE (main=prod 20433160, dịch vụ f8a17e9f, 18/10); vá client #11 trên Client main fdd7d108 (chưa build, phát hành cùng #10 + bảo trì b8); Bước 3 phần 1 (hộp thư/tin REST) LIVE 54697de6; phần 2 lõi cmd 104 (chuông/chấm theo sảnh + gia cố) LIVE 18/10 main=prod=46994a69 (gamehost; api/worker/admin fbcaceb0), lobby/account = main; tiêu đề HOP-DONG §3 còn ghi "chờ lead soát" — sửa ở commit sảnh kế; 🔴 xUnit v3 -class+-method = VÀ (0 ca); chữ chạy = thanh floating_message (cmd 104 bcm) — nguồn chờ chủ chốt 3 câu

## Bot hệ mới

- [Bot P7: quyết định + thứ tự](bot-decisions-roadmap-p7.md) — 🔴 Tài Xỉu: KHÔNG trần, bot đóng phế, lên xếp hạng, bê hành vi bot cũ; set cầu/admin đợi P8 (hợp lệ — xu ảo sandbox); P7a XONG TRỌN (provision+cược+tự bù+chat+persona+báo cáo P&L) LIVE prod 82740c9; TIẾP lớp dùng chung roaming+VIP CÙNG Sicbo
- [Bot kiến trúc đa game + nền VIP](bot-architecture-multigame-vip.md) — 🔴 16/10 CHỦ CHỐT: bot ví CHỈ game bài; game có ghế toàn kind 3; Tài Xỉu toàn ảo bước 4 LIVE 9431995 (bot mặt TẮT, đo xong); CrowdNames rút theo chỗ LIVE 6ebce2c (16/10); doanh thu thật = phế kind 1 không thử
- [Bot đám đông quy mô lớn](bot-crowd-scale-design.md) — 🔴 P7c LIVE; MỖI BOT MỘT GAME LIVE 09d6c60 (2026-10-15), roster 2.000; top 15/10 thấp do vận, đo lại 16/10; chủ chốt GIỮ 15.000 tên đám đông
- [BotBrain + Harness](botbrain-harness.md) — harness 100k ván offline; hợp đồng 5 điều

## P8 Admin Panel (Cấp 1 — Pha 0 XONG)

- [P8 build state](p8-admin-build.md) — 🔴 Pha 0 LIVE prod `8fe3028c` (host Platform.Admin + vỏ SPA; main=prod=8fe3028c, Pha 1 base trên đó); kế hoạch Cấp 1 7 pha ĐÃ DUYỆT; chốt Q1-Q4 (nạp/rút kênh người chơi, nhãn cột `label`, seed Super Admin); 🟢 Cấp 2 (set kết quả/chỉnh cầu, steer-by-fund, auto win/lose, nổ hũ ảo, bias) là mục tiêu nghiên cứu hợp lệ theo CLAUDE.md §Bối cảnh; Pha 1 cần V030 + bí mật
- [P8: nhãn tài khoản + bias game bài](p8-admin-labels-and-cardgame-bias.md) — nhãn USER/BOT/MARKETING/ADMIN trong admin; bias chia bài: marketing > bot > user (hợp lệ — xu ảo 1 người); 3 phương án thiết kế
- [Khung HŨ jackpot](jackpot-hu-design.md) — ✅ CHỐT 2026-10-17: hũ ẢO tách sổ cái, 1 hũ/game, không tự nổ, admin set, chỉ chia bot; mô hình A cho Tứ Linh + Bầu Cua (B không game nào dùng); lõi chung game.jackpot_* + lệnh worker jackpot-pop; doc THIET-KE-HU.md

## Game logic (C:\SourceCode — hệ mới)

> 🔴 Client hệ mới = Cocos 3.x Sunwin tại `C:\SourceCode\Client` — ĐÃ ĐẦY ĐỦ, KHÔNG bê từ Go88, KHÔNG liên quan Roy88.
> Game bài chưa có trong C:\SourceCode — sẽ xây mới trực tiếp cho Sunwin/Cocos 3.x.

- [Sàn đấu bot TLMN](tlmn-bot-arena.md) — 🔴 bias bot thắng user (marketing > bot > user); heuristic đã cạn — **luật/số đo từ C:\Server, dùng làm tham khảo khi xây lại cho C:\SourceCode**

- [Redis 5.0](redis-nang-cap-5.md) — 🔴 bật AOF lần đầu MẤT SẠCH key; chốt chỉ IN là trang trí

## Feedback / phong cách làm việc

- [Trả lời tiếng Việt](feedback-tra-loi-tieng-viet.md) — báo cáo/hướng dẫn cho chủ dự án bằng tiếng Việt
- [Code tiếng Anh](coding-standard-english.md) — 🔴 code+comment tiếng Anh; cấm mass-rename
- [Sửa client cho hợp server mới](feedback-client-fit-new-server.md) — nâng cấp dứt điểm; agent tự chọn kỹ thuật, chỉ hỏi nghiệp vụ
- [Phản biện có bằng chứng](feedback-evidence-based-pushback.md) — phản biện khi có số đo; đọc → kế hoạch → duyệt → code
- [Hạ tầng sập do nhà cung cấp](feedback-focus-main-goal.md) — VPS sập ⇒ báo một câu, chờ; đừng điều tra dài
- [Agent song song](feedback-parallel-agents.md) — 3–4 agent, mỗi luồng một worktree, chỉ lead gộp; PG cục bộ C:\pg-test
- [Soát đối kháng vừa phải](feedback-review-moderation.md) — 🔴 1–2 vòng, chỉ đường tiền; lỗi nhỏ không chặn triển khai
- [Kiểm thử nhanh hơn](feedback-test-cost.md) — 🔴 đột biến ≤12 chỉ ở mã tiền mới; agent không chạy trọn bộ
- [Lab: triển khai thẳng production](feedback-direct-deploy-lab.md) — 🔴 17/10: BỎ staging + CI VPS; chỉ chạy cục bộ các lớp test liên quan rồi giao lead deploy --without-staging --without-ci; chủ test trên prod; phá dữ liệu vẫn hỏi
- [Bẫy script Windows→VPS](windows-vps-script-traps.md) — Python write_text ra CRLF; docker exec -i nuốt script đưa qua stdin

## Môi trường dev

- [Dev environment](dev-environment.md) — Cursor+GitHub+Chocolatey; secret trong Web.config
- [Hũ Xóc Đĩa Tứ Linh](xocdia-tulinh-jackpot.md) — ✅ LIVE 22/10 main = prod = 3641be8d (cùng hũ Bầu Cua); trigger GAM02 trên jackpot_pop; hũ đọc theo nhịp; bấm thử jackpot-pop 14 --gate N
