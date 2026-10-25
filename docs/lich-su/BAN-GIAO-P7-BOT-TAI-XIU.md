# Bàn giao cho agent mới — P7: Bot Tài Xỉu (bot chat + bot cược), rồi game Sicbo

> 🗄️ **[LƯU-TRỮ — bàn giao mở màn P7 (team cũ, 2026-10-11). Đã xong VÀ mô hình bot ĐÃ THAY.]**
> Mô hình "bot ví cược Tài Xỉu" nay bị `docs/THIET-KE-BOT-CHUNG.md` v3 thay (Tài Xỉu TOÀN ẢO; bot ví chỉ
> game bài). Nguồn hiện hành về bot: `docs/THIET-KE-BOT-CHUNG.md`.

> Dán toàn bộ tệp này làm tin nhắn đầu tiên của phiên chat mới. Viết ngày 2026-10-11 bởi agent dẫn dắt phiên trước.

## Bạn là ai, làm gì

Bạn là **agent dẫn dắt (lead)** của nền tảng game mới ở `C:\SourceCode`. Việc của bạn bây giờ là **P7 phần Tài Xỉu**:
**bot chat Tài Xỉu** và **bot cược Tài Xỉu**, chạy trên production; xong thì mở **game Sicbo** (dùng chung lõi với Tài Xỉu).
**Bot game bài để SAU** — chủ dự án đã chốt thứ tự này.

Trao đổi với chủ dự án bằng **tiếng Việt**; mã, comment, tên test, commit message **100 % tiếng Anh**.

## Đọc trước khi làm (theo thứ tự)

1. `C:\SourceCode\CLAUDE.md` — quy tắc của repo (đường tiền §3, tên dây bất di bất dịch, bảng thuật ngữ cuối tệp).
2. Bộ nhớ dự án (tự nạp chỉ mục `MEMORY.md`); đọc kỹ các tệp:
   `he-moi-sourcecode.md` (mục "ĐIỂM NỐI LẠI" ở đầu), `bot-decisions-roadmap-p7.md`, `feedback-direct-deploy-lab.md`,
   `feedback-test-cost.md`, `feedback-review-moderation.md`, `feedback-parallel-agents.md`,
   `feedback-client-fit-new-server.md`, và bài học bot của hệ cũ: `bot-money-model.md`, `game-chat-bots.md`,
   `bot-audit-traps.md`, `caorua-bot-loss-guard.md`, `sicbo-rebuild-analysis.md`.
3. `docs/KE-HOACH-NEN-TANG.md` — mục **P7** (bot/quan sát/vận hành), rủi ro R17, câu hỏi Q8, vai trò "Bot".
4. `docs/THIET-KE-P5.md` + `docs/HOP-DONG-TAI-XIU.md` — Tài Xỉu như đã xây: vòng đời phiên, ký quỹ, khớp cược, phế 2 % trên
   phần khớp của bên thắng, người kể (narrator), chat, xếp hạng, tài khoản thử (`is_test_account`).
5. `docs/NHAT-KY.md` (vài mục đầu) và `docs/soat/p5/findings.md` (sổ quyết định; phần cuối là P6 + triển khai).
6. `docs/VAN-HANH.md` — lệnh vận hành (`tools/vps.sh …`, lệnh `worker …`).

## Tình trạng hiện tại (2026-10-11 ~08:40 UTC)

- **Production** (VPS Ubuntu, `https://varder4.online`, ssh `varder4-deploy`, chỉ bằng khoá): `main` = `26b161a`.
  - **Tài Xỉu (gid 100)** chạy thật từ 2026-10-09.
  - **Tiến Lên Miền Nam (gid 1)** mở 2026-10-11 06:54 UTC: bàn 2 và 4 người; mỗi màu game host giữ một slot bàn (blue = 1,
    green = 2); đổi bản không huỷ ván đang chơi. Trang luật `/rules/<gid>` do Caddy phục vụ.
  - Kiểm đầu–cuối trên production sau lần triển khai cuối: `e2e-tienlen` 59/59, `e2e-taixiu` 89/89; đối soát sổ cái sạch.
- **Chưa có bot nào.** Không có người chơi thật — chỉ chủ dự án test tay.
- `lead/next` và các worktree `C:\SourceCode-*` là đồ thừa của P6 (đã gộp hết vào `main`); dọn được sau khi kiểm sạch.

## 🔴 Quyết định của chủ dự án về bot (2026-10-11) — KHÔNG mở lại

1. **Một mức độ khó duy nhất: KHÓ** — bot chơi hết sức. Bot **không bao giờ** có lợi thế thông tin (không biết kết quả
   trước, không thấy thứ người chơi không thấy).
2. **Cho phép bàn / phiên toàn bot** để sảnh trông đông (chim mồi).
3. **Quỹ bot ban đầu 1.000.000.000 xu; trần lỗ mỗi ngày 10.000.000 xu.**
4. **Thông báo sảnh CHỈ dùng sự kiện thật** — tuyệt đối không sinh dữ liệu ảo; sổ cái luôn sạch và khớp.
5. **Thứ tự:** bot chat Tài Xỉu + bot cược Tài Xỉu → game Sicbo → bot game bài (sau).

## Việc của bạn — P7a: bot Tài Xỉu

Viết **thiết kế ngắn trước** (`docs/THIET-KE-P7.md`), trình chủ dự án phần nào người chơi thấy hoặc nghiệp vụ; phần kỹ thuật
bạn tự chọn (chỉ thị 2026-10-05). Tối thiểu phải trả lời:

- **Tài khoản bot:** `identity.player.kind` tường minh; bot không vào cây giới thiệu, không hoa hồng. Tên/avatar bot lấy từ
  đâu (người chơi thấy bot như người thường; admin phân biệt được). Bot có lên **bảng xếp hạng** Tài Xỉu không — hỏi chủ dự án.
- **Tiền bot:** ledger đã có `AccountKind.BotMain = 10`, `BotTreasury = 11` (`backend/src/Platform.Core/Ledger/LedgerPrimitives.cs`).
  Quỹ 1 tỷ cấp vào qua đường **có hai người duyệt / bút toán tường minh** như mọi đồng xu khác (không in tiền). **Trần lỗ
  10 triệu/ngày phải là RÀNG BUỘC DB** (KE-HOACH P7: "quỹ bot `CHECK ≥ 0` ⇒ trần lỗ là ràng buộc DB"), không phải một phép
  kiểm trong code; khi chạm trần thì bot tự không cược được nữa (bị từ chối ở DB) — chứng minh bằng test đỏ trước.
  Đọc `bot-money-model.md`: hệ cũ "bot thua = in tiền thật" vì hai sổ cái tách rời — hệ mới mọi xu bot đi qua cùng sổ cái.
- **Bot cược:** đặt cược THẬT qua đúng đường cược của người chơi (`BetWriter`), phân bố theo nhịp phiên (dồn cuối phiên như
  người thật), mức cược và số "người" cược mỗi phiên cấu hình được; không bao giờ biết xúc xắc trước. Tài Xỉu là **khớp
  cược giữa hai cửa** (đọc THIET-KE-P5): bot cược là đối ứng của người chơi ⇒ tiền bot thua = tiền người chơi thắng.
  "Mức KHÓ" ở Tài Xỉu nghĩa là gì khi kết quả là ngẫu nhiên — đề xuất cụ thể (ví dụ cân cửa, quản lý vốn, né thua chuỗi)
  và nói rõ với chủ dự án là không có chiến lược nào thắng được xúc xắc công bằng.
- **Bot chat:** dòng chat theo diễn biến phiên (mở phiên, sắp đóng, kết quả, thắng lớn), kho câu tiếng Việt, nhịp có giới
  hạn, qua đúng luật chat hiện có (giới hạn 4 dòng/giây của người kể, luật một dòng hiển thị được, ngân sách theo người).
  Hệ cũ có bot chat (đọc `game-chat-bots.md`).
- **Thông báo sảnh:** chỉ từ sự kiện thật trong sổ (bot hoặc người thắng lớn).
- **Điều phối:** một dịch vụ điều phối bot (trong `worker` hay tiến trình riêng — bạn chọn, nói lý do), có **công tắc
  bật/tắt** từng loại bot (theo mẫu `worker game-switch`), số đo, và **báo cáo lãi/lỗ bot riêng** trong đối soát.

## Cách làm việc (chủ dự án đã chốt — bắt buộc)

- **Chính sách lab** (`feedback-direct-deploy-lab.md`): KHÔNG dựng staging. CI trên VPS đạt là triển khai thẳng production:
  ```
  cd C:\SourceCode            # nhánh main, cây sạch, HEAD = commit cần triển khai
  bash tools/vps.sh test main                  # CI ~10–15 phút; một test trượt được chạy lại 1 lần, có ghi tên
  bash tools/vps.sh deploy --without-staging   # CI phải đạt; rollback vẫn cần staging
  bash tools/vps.sh ps
  bash tools/vps.sh e2e-taixiu ; bash tools/vps.sh e2e-tienlen
  ```
  Chủ dự án đã cho phép triển khai trong giai đoạn lab; dữ liệu thử nằm trong DB thật (dọn trước Grand Opening). Thao tác
  PHÁ dữ liệu (xoá bảng, rollback migration) vẫn phải hỏi.
- **Tiết kiệm token/thời gian** (`feedback-test-cost.md`, `feedback-review-moderation.md`): soát đối kháng chỉ cho module
  TIỀN mới, **một vòng**; đột biến ≤ 12, chỉ trên mã tiền mới; agent con chỉ chạy test vùng của nó, lead chạy MỘT lượt test
  đầy đủ trên cây đã gộp; 3–4 agent song song, mỗi agent một worktree, chỉ lead gộp vào `main`.
- **Test cục bộ** (Windows này): build `cd backend; dotnet build Platform.slnx -c Release`; test cần PostgreSQL cục bộ:
  `ConnectionStrings__PlatformTest="Host=127.0.0.1;Port=55433;Database=platform_test;Username=platform_test;Password=platform_test;GSS Encryption Mode=Disable"`
  (thiếu biến này thì test DB bị BỎ QUA im lặng). Đừng chạy hai bộ test DB cùng lúc (nghẽn → đỏ giả hàng loạt).
- **Bẫy đã dính, đừng dính lại:** test phụ thuộc đồng hồ thật thì xanh ở máy này, đỏ trên CI của VPS (chậm hơn) — dùng đồng
  hồ giả (`StagedClock`/`FakeTimeProvider`), chờ điều kiện chứ không chờ thời gian; thêm project mà host tham chiếu thì
  thêm dòng `COPY` trong `backend/Dockerfile` (test `test_service_tags` giữ điều này); thêm kiểm vào
  `deploy/scripts/caddy-selftest.sh` thì sửa `expected_checks`; một test không được tự BỎ QUA trong CI (CI chỉ cho phép đúng
  các phép đo opt-in đã đếm).

## Bảo mật — tuyệt đối

- Không bao giờ ghi mật khẩu root VPS ở đâu; ssh chỉ bằng khoá (`varder4`, `varder4-deploy`).
- `.env` thật chỉ ở `/opt/platform-env/.env` trên VPS — không đọc, không in. Không đọc / trích cấu hình hay bí mật của hệ cũ
  `C:\Server` (Web.config, App.config, appsettings, chuỗi kết nối, token).
- `C:\SourceCode\Client` là repo client riêng (công khai): không đưa bí mật server vào đó; không sửa tên `@property`,
  hàm prefab gọi, uuid `.meta`, tên sự kiện, lớp tra bằng chuỗi.

## Sau P7a: game Sicbo

Client có nhiều bundle Sicbo (`Client/assets/`: `sicbolivestream`, `c5-sicbo-livestream`, `c5_sicbowar`,
`cc30-sicbo-taiphu-3979`, …) — tìm bundle mà sảnh thực sự mở, lập hợp đồng dây từ chính mã client (dẫn `file:dòng`, không
đoán), rồi thiết kế trên lõi phiên của Tài Xỉu (bộ lái phiên, ký quỹ, người kể). Hệ cũ có SicBo riêng (cửa 1..52) — đọc
`sicbo-rebuild-analysis.md` để học bài học, không bê kiến trúc cũ.

## Việc tồn (không chặn P7a)

Trong `docs/soat/p5/findings.md`: khoảng ~2 giây sau đổi bản máy chủ cũ còn mở bàn mới (kho cần `card_host.state = 1`
trong câu lệnh mở bàn / ngồi); M4 (độ trễ cược khi có bàn bài) chưa chốt trên VPS bị lấy CPU; lượt soát cuối P6.9 chưa
làm; dọn dữ liệu thử trước Grand Opening.

## Việc đầu tiên

Đọc các tệp trên, rồi trả lời chủ dự án bằng **một kế hoạch ngắn cho P7a** (các bước, thứ tự, cái gì chủ dự án sẽ thấy) và
**các câu hỏi nghiệp vụ còn mở** (bot có lên bảng xếp hạng không; tên/avatar bot; mức cược và mật độ bot mỗi phiên; chat
bot nói gì). Không viết mã trước khi chủ dự án duyệt kế hoạch.
