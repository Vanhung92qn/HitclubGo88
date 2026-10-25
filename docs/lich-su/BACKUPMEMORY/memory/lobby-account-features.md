---
name: lobby-account-features
description: "Luồng TÀI KHOẢN Ở SẢNH (két, lịch sử chơi, hộp thư/tin/chữ chạy, xác minh SĐT, bot Telegram admin) cho C:\SourceCode — phiên server-fd; chủ ĐÃ CHỐT Q1–Q6 2026-10-18 (email hoãn, chữ chạy tự động ảo+thật, cược người thật báo Telegram); Bước 1 két + Bước 2 lịch sử + Bước 3 phần 1 hộp thư/tin LIVE; Bước 3 phần 2 lõi cmd 104 (chuông/chấm theo sảnh) LIVE 46994a69; chữ chạy chờ chủ trả lời 3 câu"
metadata:
  type: project
---

Nhận việc 2026-10-18 (bản giao của lead server-2d). Nền: [[he-moi-sourcecode]]; quy trình [[feedback-direct-deploy-lab]], [[feedback-parallel-agents]].
Worktree dự kiến `C:\SourceCode-lobby` nhánh `lobby/account` từ main 928fe970 (chưa tạo — chờ duyệt). Migration của luồng: **V035**
(V031–33 nhánh hũ, V034 = server-b8 P8 Pha 2 `20261018140000_PlayerLabel`); stamp đề xuất `20261018210000` (sau `20261018200200` của
nhánh hũ) — báo lead trước khi dùng. Đề xuất `LedgerReferenceKind.SafeTransfer = 8` (chưa nhánh nào dùng số 8, đã soát 6 worktree).

**Phát hiện không hiển nhiên (đã dẫn file:dòng khi trình):**
- Hẹn giờ ẩn lịch sử có nghĩa rõ trong ẢNH client `base-popup/data/sprites/privacy_popup/baomat_3.png` ("Thời gian lưu lịch sử
  giao dịch"): 0 = xoá ngay, 2 = khuyến nghị, **15 = MẶC ĐỊNH**, 60 = không khuyến khích. Server đang trả 0 cứng.
- Client còn POST `history/config {timeCountDown}` (PrivacySettings.ts:141-153) — server chưa có route POST. `cleanup` đọc
  `code`+`status`+`message` TẦNG TRÊN CÙNG (GameHistoryPopup.ts:100-117). `ON_UPDATE_PRIVACY_SETTING` không ai phát.
- Lịch sử: `createdTime` GIÂY; tin/thư `createdTime`/`sendTime` qua `new Date(x)` ⇒ MILI-GIÂY. `exchangeValue` ≤ 0 in "-" đỏ
  (0 ⇒ "-0"). Mẫu mô tả Sunwin "#XD4426407 - Đặt Lẻ(100)…" KHÔNG có trong repo (không kiểm được nguồn).
- Két: client không gửi mã yêu cầu ⇒ khoá chống trùng do server sinh/yêu cầu; rút két KHÔNG chặn ≤ 0 ở client (SafePopup.ts:91-127);
  popup tự đóng trước khi gửi. `withdraw` chỉ SafePopup dùng. Giftcode POST JSON lên paygate (GiftCodeView.ts:114-133) ⇒ route
  paygate nhận cả GET lẫn POST. Ngồi bàn bài mà chuyển hết vào két ⇒ ván sau `CannotCover` (CardTableStore.Money.cs:229) — đã có đường.
- Email: sau verifyEmail client tự đặt email (che) trong phiên (OTPMailPopup.ts:60) — chỉ mất khi tải lại (đọc JWT wsToken);
  `emailVerified` không ai đọc. Lệnh email POST /id KÈM Authorization.
- mailsPopup.prefab có đúng 20 ô NewsItemView. Chấm chuông chỉ theo `ur`; `na` chỉ chấm trong tab Tin tức.
- 104 hiện mã hoá MỘT lần cho mọi sảnh (TickerBoard) — `ur`/`na` theo người cần khoá mã theo (bộ mã, ur, na) — vùng lõi lead.
- P8 Q1 (server-b8): nạp đi kênh người chơi ⇒ paygate sẽ là chỗ chung với P8 Pha 4 — phải chia ranh giới bộ phân lệnh.

**CHỦ ĐÃ CHỐT (2026-10-18, trả lời Q1–Q6 — ghi vào KE-HOACH-NEN-TANG §9 Q11/Q12/Q19 khi giao):**
- Q1 SĐT: bot Telegram RIÊNG cho người chơi (chia sẻ số ⇒ mã 6 số); CHỈ số VN; một số ↔ một tài khoản (bắt buộc).
- Q2 Email: HOÃN toàn bộ (chủ chưa rõ để làm gì). Trong client email = "Quên mật khẩu" (LoginPopup.ts:151-157, LVC:500-506 →
  forgotPassword → OTP email → forgotPasswordVerify); "chỉ thêm email không OTP" KHÔNG làm được vì client luôn mở ô OTP sau registerEmail.
  Sửa wsToken mang email: chủ đồng ý hướng server, nhưng phải xin lead trước — chỉ khi làm email.
- Q3: lệnh worker soạn (sau này admin P8 gọi cùng service); thư theo TỪNG người (username), "Từ:" = "Hệ thống"; KHÔNG thư tự động.
  🔴 Chữ chạy: chủ muốn TỰ ĐỘNG từ dữ liệu hệ thống, "ảo lẫn thật" (không phải dòng soạn tay) ⇒ phải trình thiết kế riêng trước khi code
  (nguồn ảo khớp Vinh danh ảo CrowdRace: Sicbo 407, Bầu Cua 16, Xóc Đĩa 14; nguồn thật: thắng lớn đã quyết toán).
- Q4 Két: tối thiểu 1, không trần ngoài số dư, không hạn mức ngày, không PIN/OTP; câu lỗi nguyên văn client.
- Q5 Lịch sử: mọi game, đọc sổ cái + dòng két + dòng cộng xu; "theo đúng popup client" ⇒ prefab gameHistoryPopup.prefab có cột
  Thời Gian|Dịch Vụ|Chi Tiết Chơi|Thay Đổi|Số Tiền và dòng mẫu "#XD4426407 - Đặt Lẻ(100), Kết quả : Sấp đôi, Thua 100" (Dịch vụ "Xóc dĩa")
  ⇒ MỖI VÁN MỘT DÒNG; giờ ẩn theo client (0/2/15/60, mặc định 15). (Lần trinh sát đầu tôi kết luận nhầm "mẫu không có trong repo" — nó nằm
  trong prefab; rg của C:\SourceCode bỏ qua Client/ do .gitignore ⇒ tìm trong Client phải chỉ thẳng đường dẫn.)
- Q6 Telegram admin: bật đủ 6 sự kiện đề xuất; "thông báo cược" = MỌI cược của người thật (kind 1, trừ tài khoản thử), gộp 3 s/tin;
  chủ tự tạo bot rồi đưa token + chat id cho lead.
Thứ tự: Bước 1 két (không cần migration) → Bước 2 lịch sử → Bước 3 thư/tin + chữ chạy tự động (sau khi duyệt thiết kế) → Đợt 2 Telegram
admin → Đợt 3 SĐT. main lúc bắt đầu code = 0c831676 (V034 đã LIVE).

**BƯỚC 1 KÉT XONG — đã BÀN GIAO lead 2026-10-18** (worktree `C:\SourceCode-lobby`, nhánh `lobby/account`): `fcaf6e07` feat +
`d49467a6` vá sau soát + `342a634e` docs. Lead (server-2d) duyệt trước: SafeTransfer=8, V035 stamp `20261018210000_LobbyAccount`, đối soát,
route paygate, điều kiện (a)–(g); server-b8 sẽ thêm lệnh nạp P8 Pha 4 thành nhánh mới trong `PaygateEndpoints` (và xin số tham chiếu
KHÁC 8); b8 được V036 (grant backoffice_app trên schema lobby). Đột biến 12/12 + 3/3 ĐỎ (scratchpad `lobby/mutate_step1.py`,
`mutate_review.py`). Soát: không CRITICAL/HIGH; để lại: bấm đúp OK popup xác nhận (CommonPopup.ts:110-111) ⇒ 2 lần chuyển — đề xuất vá client.
**LIVE prod 2026-10-18:** lead cherry-pick Bước 1 ⇒ main `4a8407af` (a58efb8a/e1a71a1f/4a8407af), prod e1a71a1f, game-probe 7/7,
reconcile sạch; SQL 2 phép kiểm két read-only trên prod = 0 dòng. Nhánh lobby/account đã rebase = main 4a8407af (+ docs 7cadc49f).
**Vá client #10** (chủ duyệt; CHỈ gộp mã, KHÔNG build — lần build lớn sau tự mang theo): Client main `215342cc` — SafePopup.ts:73/110
toast thành công kiểu 1 `noti_succeed` (NotiView mặc định 2 = `noti_error`, lỗi có sẵn từ JS gốc); CommonPopup OK bỏ qua khi
`black_screen` tắt (chống bấm đúp). V036 (P8 pha 3, stamp 20261018220000) vào main TRƯỚC V035 (210000): đã chứng minh migrator dùng
tập pending của EF (bài LiveMigrationTests "A_migration_stamped_before_one_already_applied…", đột biến ĐỎ); danh sách kỳ vọng xếp theo
stamp: …PlayerLabel, LobbyAccount, GameSwitchAdmin. Bảng chữ cửa/kết quả từng game: scratchpad `lobby/game-wording.md` (đã chép vào
HOP-DONG §2). Tên biến Telegram đã chốt với lead: `TELEGRAM_ADMIN_BOT_TOKEN`,
`TELEGRAM_ADMIN_CHAT_ID` (worker đọc `Telegram__AdminBotToken`/`Telegram__AdminChatId`), sau này `TELEGRAM_PLAYER_BOT_TOKEN`.

**CHỮ CHẠY — tra cứu 18/10 (chủ hỏi):** client chỉ có MỘT chỗ: node `floating_message` (`FloatStringCmp`, base/r001) ở sảnh (bật khi đã
đăng nhập, LVC showNews ~1900) + thanh đầu danh sách bàn (`TopHeaderPopup`); nguồn = cmd 104 `bcm`; KHÔNG cuộn ngang — mỗi dòng mờ vào,
đứng 5 s, mờ ra, quay vòng; tô vàng gạch chân chuỗi cứng "SUN.WIN" (tên miền khác không tô). BROADCAST_MESSAGE 10/101: client không hiện
(mã chết). Sunwin dùng thanh này cho câu thương hiệu (chủ thấy). Hệ cũ: "dòng chạy ngang" = Portal `System/GetNotify` (SystemController.cs:392)
→ `SP_BigWinner_GetNotify` (BettingGameCore.History; đệm 60 s): 1 dòng admin ngẫu nhiên (`PortalGameNotify`, soạn ở CSKH) + mỗi slot/mini
thắng lớn mới nhất 24 h (`BigWinnerHistory`, game tự ghi khi ≥ ngưỡng) + Tài Xỉu/MD5 thưởng cao nhất phiên vừa xong (≥ 20.000) + game bài;
KHÔNG có mã chèn tên ảo — "ảo" = tiền thắng của BOT (bot cũ là tài khoản ví thật). Yếu điểm hệ cũ: mỗi game phải tự thêm UNION (nhiều đoạn
bị comment). Đề xuất trình chủ 18/10: thật đọc chung từ sổ cái + bảng tên game dùng chung với lịch sử + test kiến trúc chặn họ game thiếu
khai báo; ảo = Vinh danh ảo/đám đông của từng game qua một giao diện chung; tuỳ chọn dòng thương hiệu admin soạn.

**BƯỚC 3 — lead DUYỆT 18/10:** (a) phương án A (LogIn + ReadPlayerBalancesAsync GIỮ NGUYÊN; InboxReader riêng sau trả lời, 104 thứ
hai nếu ≠ (0,0)); (b) tôi viết lõi, lead soát — ràng buộc: không cấp phát mỗi khung (cache (codec,ur,na) có trần), (ur,na) trên
LobbyMember; test: LogIn⇒104(0,0)⇒104 thật, chữ chạy giữ ur/na riêng, thư tới mọi sảnh đúng người mọi host, tin ⇒ na=1 mọi sảnh,
resync theo lô, ur>20 mã hoá riêng; đột biến: chữ chạy ur=0, thư nhầm người, bỏ resync; (c) pg_notify TRONG CÙNG giao dịch ghi
thư/tin (kênh `platform_events`, `ClusterEventCodec.Pack` cùng assembly) — không outbox; (d) phần 1 làm trước, giao riêng.
**Phần 1 GIAO lead 18/10:** `07d78f4d` feat + `54697de6` docs (+ `af88fd58`) — REST fetchInbox/readMessage/deleteMessage/getTopNews,
LobbyMailbox/LobbyNews/LobbyCommands, lệnh worker `lobby-mail`, `lobby-news publish|retract|list` (4 chỗ: Program.cs, LABEL
Dockerfile, VAN-HANH, test_worker_commands.py); test 14 + 64; đột biến 6/6 ĐỎ. **LIVE 18/10: main = prod = 54697de6** (dịch vụ
07d78f4d); lead gửi thư + tin "[Thử nghiệm]" cho `admingame` (player 1) để chủ xem; lead sẽ thu hồi tin 1 sau.
**Phần 2 — lead DUYỆT thêm:** KHÔNG CoalescingReader (vỡ ReadersAtWorst 18→21); LobbyPush giữ hàng chờ huy hiệu CÓ GIỚI HẠN (đầy ⇒ bỏ +
đếm + log ≤1/phút), LogIn TryWrite sau trả lời, vòng nền gom ≤1.000 đọc qua DatabaseWork.BackgroundAsync (làn 2 quyền), resync chung
vòng; test ghim số học cổng; test huy hiệu chạy cùng resync không bỏ đói nhau. `player.inbox {p,u,n}` DUYỆT (getTopNews phát n=0; test:
mở tin ⇒ các lần đẩy sau na=0 chỉ người đó).
**Phần 2 XONG, GIAO lead 18/10:** lobby/account `fa9fcfb3` (mã+test) + `2b7973ef` (docs) trên 54697de6 (ff được). BadgeQueue
(32.768) → LobbyPush đọc lô ≤1.000 trên làn nền, vòng nền lần lượt resync↔lô; InboxBadge trên LobbyMember + đếm sự kiện (đọc cũ bị
bỏ); TransactionalNotify (pg_notify trong giao dịch LobbyMailbox/LobbyNews); TickerBoard cache (codec, ur 0–20, na). Test:
SocketProtocolTests 207, host DB thật 770, Ledger 51, API 21, Arch 31; đột biến 12/12 ĐỎ (`lobby/mutate_step3b.py`). Không
migration/.env/client. 🔴 Bài học: (a) xUnit v3 `-class` + `-method` là phép VÀ ⇒ 0 ca, mã thoát 0 (đột biến "sống" giả) — dùng
toàn `-method "Lớp.*"`, wildcard chỉ ở đầu/cuối; (b) FakeBus của SocketProtocolTests chỉ có người nghe SAU khi host khởi động (lần
ConnectAsync đầu) — sự kiện gửi trước đó mất; (c) client KHÔNG BAO GIỜ tắt chấm tin bằng na=0 ⇒ đừng viết "xem tin tắt chấm ở mọi
tab" — chỉ tab vừa mở tắt, server chỉ ngăn sáng lại; thu hồi tin cũng không tắt chấm. Lead soát SAU đợt bảo trì 1 của server-b8
(deploy tách riêng để lùi riêng được), sẽ rebase/cherry-pick lên main mới; đã soát: không trùng file với bảo trì, merge-tree sạch, gộp
thử main bdf2913d + 2 commit ⇒ GameHost 489/489 + Ledger 35/35 (worktree tạm đã gỡ). (d) Gộp thử không đụng ref: `git merge-tree
--write-tree` ⇒ `git commit-tree` ⇒ `git worktree add --detach` ⇒ build/test ⇒ `git worktree remove`.
**Lead SOÁT OK 18/10:** cherry-pick lên main = `d08d7147` (feat) + `4566c05b` (docs); deploy TẠM GIỮ — không do mã của tôi: đợt bảo trì 1
(Tài Xỉu) cho narrator chờ đọc công tắc trên LÀN NỀN trong vòng lặp (lead bisect ra test A_1005_answered_by_a_turn… đỏ); làn nền 2 quyền
dùng CHUNG mọi narrator + LoginSweep + LobbyPush (LobbyPush 1 vòng tuần tự ⇒ ≤1 quyền/lúc; bão đổi màu ≤25 câu liên tiếp) ⇒ chờ b8 dời
đọc công tắc khỏi vòng narrator; lead deploy fix b8 TRƯỚC rồi mới tới tôi. Gia cố lead nêu (để sau): WaitToReadAsync trả false ⇒ thoát
vòng thay vì quay rỗng — lead bảo LÀM NGAY: lobby/account rebase lên main 4566c05b (bỏ 2 commit trùng) + `802b2519` (1 commit, ff
được): `if (!await woke) throw InvalidOperationException(...)` — ném chứ không return im lặng, theo BackgroundLoops (vòng tắt khi host
chạy ⇒ hỏng host); test Theory đóng 2 hàng qua trường private (reflection, không thêm API) đỏ trước/xanh sau. Lead: KHÔNG giãn lô chuông,
chỉ xem lại nếu realtime.badge.* hoặc chờ làn nền cho thấy áp lực sau deploy. 🔴 Test A_1005_answered_by_a_turn_of_its_zone… CHẬP CHỜN
trên main (gốc 5/6 hỏng, có gia cố 4/6) do đợt bảo trì 1 Tài Xỉu — không phải của tôi (chỉ dùng socket minigame, không xin đọc chuông).
Lead duyệt 802b2519 OK, rồi GỠ 3 commit khỏi main (main = prod = 1e76a06f) để hai thay đổi đi riêng; 🔴 lobby/account
(d08d7147→4566c05b→802b2519, ff từ 1e76a06f) là BẢN DUY NHẤT — KHÔNG rebase/reset/commit thêm tới khi lead ff/cherry-pick (sau khi
fix narrator của b8 đã deploy); việc sảnh khác trước lúc đó ⇒ nhánh riêng từ main, báo lead.
**LIVE 18/10:** main = prod = `46994a69` (cherry-pick fbcaceb0 feat + 83dea4ee docs + 46994a69 gia cố, trên fix narrator của b8
22bfb1e7/cc1dbdff); gamehost chạy 46994a69, api/worker/admin chạy fbcaceb0; game-probe 7/7, 0 Error/Critical; test trên main xanh
(GameHost 324, Ledger 35, Identity 21, Arch 31). Lead gửi thư thử nghiệm 2 "[Thử nghiệm] Chuông thư mới" cho `admingame` — chủ kiểm
chuông sáng không tải lại. lobby/account đã rebase = main 46994a69. Còn nợ: tiêu đề HOP-DONG §3 ghi phần 2 "ĐÃ LÀM, chờ lead soát"
⇒ sửa thành LIVE 46994a69 trong commit sảnh kế (không đẩy commit chỉ-docs để main = prod). TIẾP: chữ chạy (thiết kế gửi lead trước,
chưa code) khi chủ trả lời 3 câu.

**BƯỚC 3 THIẾT KẾ gửi lead 18/10** (docs `af88fd58`, HOP-DONG §3; CHƯA code): REST fetchInbox(50 + unread toàn bộ)/readMessage/
deleteMessage(mềm)/getTopNews(≤20, ghi news_seen_at); service LobbyMailbox/LobbyNews chung worker + P8; lõi 104: (ur, na) mỗi
LobbyMember, mã hoá cache (codec, ur, na) có trần, bus `player.inbox`{p,u} + `lobby.news`{}, resync lô 1.000; đọc lúc LogIn: A
(InboxReader riêng SAU trả lời LogIn, đề xuất) / B (chung câu số dư). Hỏi lead: A/B, ai viết lõi, outbox hay PublishAsync, làm REST
trước được không. Bus = PG NOTIFY ≤ 7.900 byte/gói; lobby.ticker không cắt được.

**SỬA SAU KHI CHỦ THỬ PROD (18/10, qua lead) — giao lead:** (1) 🔴 chủ chốt **"lịch sử chơi = lịch sử cược"**: CHỈ ván; két/quà đăng
ký/cộng xu KHÔNG hiện ở popup này (có thể chỗ khác sau) — lobby/account `f8a17e9f` + docs `20433160`; test giờ dùng ván Tài Xỉu thật
(dự án Identity.Tests liên kết thêm TaiXiuWorld.cs + TestLedgers.cs + Backends.cs); đột biến 10/10 ĐỎ. (2) **Vá client #11** nhánh
`lobby/client-11` = `fdd7d108` (worktree `C:\SourceCode-lobby-client`, trên main 215342cc): PrivacySettings phát
`ON_UPDATE_PRIVACY_SETTING` khi POST status 0 (6 popup nhúng privacy.prefab đã NGHE mà KHÔNG AI PHÁT, kể cả JS gốc); người nghe thay hẹn
giờ + đọc lại trang 1 ngay; 🔴 lỗi gốc `this.IsOpening` thiếu `()` (hàm ⇒ luôn đúng) — phát sự kiện mà không sửa thì popup đã đóng tự
hiện/toast lỗi. **LIVE 18/10:** main = prod = 20433160 (dịch vụ f8a17e9f, game-probe 7/7); Client main ff lên fdd7d108 (cục bộ, chưa
push/build — phát hành cùng #10 + phần client bảo trì của server-b8). Huy hiệu giờ giữ ở ProfilesPopup: tôi báo nhầm là cũ, lead đồng ý
sửa, soát lại thì KHÔNG cần (mọi nút Hồ sơ → popup có ô giờ lưu đều đóng Hồ sơ; mỗi lần mở Hồ sơ fetchInfo → getTimePrivacy) — đã đính
chính, docs ac0db0d5 chờ lead ff. 🔴 Bài học: trước khi báo lỗi giao diện, lần theo cả đường người chơi đi tới nó.

**BƯỚC 2 LỊCH SỬ CHƠI LIVE 18/10** (lead ff main af32faf9, prod 16b5fb64, reconcile sạch; trước đó bàn giao): trên `lobby/account` sau 7cadc49f:
`10919f81` V035 (schema lobby: player_setting/mail/news + LobbySchemaTests + LiveMigrationTests) · `16b5fb64` lịch sử
(`Platform.Infrastructure/Lobby/GameHistory.cs` + `HistoryRounds.cs`, `Platform.Api/Lobby/LobbyEndpoints.History.cs`) · `af32faf9` docs.
Route: `sa fetch-user-transaction3` (mỗi ván ĐÃ KẾT THÚC 1 dòng, ròng trên ví chính, giờ/số dư của bút toán cuối; ván ròng 0 không dòng),
`history/config` GET/POST (0/2/15/60, mặc định 15, POST chỉ JSON ≤1 KiB), `history/cleanup` (code/status/message tầng NGOÀI). Không chạm
tiền; chỉ ghi lobby.player_setting. Test: GameHistoryTests 24, HistoryEndpointContractTests 33 (+lobby/paygate/schema = 104), đột biến 10/10 ĐỎ
(`lobby/mutate_step2.py` — không phải mã tiền, chạy vì xanh ngay lần đầu).
Điều không hiển nhiên: (a) Xóc Đĩa thường gid 9 có **6 cửa** (`XocDiaClassicWire.Gates`) ⇒ hai trắng = "Chẵn", "/Sấp Đôi" chỉ Tứ Linh phòng 1,2;
(b) `BotFund` dùng CoinIssue tham chiếu Player như quà đăng ký ⇒ dòng bot đọc "Tặng xu…"; (c) tên lớp `GameHistory` vì "PlayerHistory" =
lịch sử cược TRONG từng game (`ReadPlayerHistoryAsync`); (d) `sum(bigint)` PG ra numeric ⇒ `::bigint`; (e) 🔴 KHÔNG sửa tệp nguồn khi bộ đột biến
đang chạy nền (nó ghi đè/khôi phục tệp — lần này may không đè); (f) dòng `Given` của test world = CoinIssue không tham chiếu ⇒ "Cộng xu".
**Phát hiện cho Bước 3 (đã báo lead):** client gán `unreadMessages = ur` ở MỌI cmd 104 (LVC getMessageAndNews), `newNews=true` chỉ khi na>0 ⇒
lượt đẩy chữ chạy dùng chung (TickerBoard mã hoá 1 lần, ur=0) sẽ xoá chấm thư của mọi người ⇒ 104 phải mã hoá theo (codec, ur, na).
TIẾP: thiết kế lõi cmd 104 gửi lead trước khi code; chủ CHƯA trả lời đề xuất chữ chạy tự động (thắng thật ≥1 tr + người đua Vinh danh ảo
Sicbo/Bầu Cua 16/Tứ Linh 14, "Chúc mừng {tên} thắng {tiền} tại {game}", ~10 dòng/phút).
