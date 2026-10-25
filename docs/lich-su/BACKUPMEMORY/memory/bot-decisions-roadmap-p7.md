---
name: bot-decisions-roadmap-p7
description: "Hệ mới: chủ dự án CHỐT 2026-10-11 — bot chỉ 1 mức KHÓ; cho bàn toàn bot (chim mồi); Tài Xỉu KHÔNG trần lỗ + phế 2% + tự bù ví; thông báo sảnh CHỈ sự kiện thật; THỨ TỰ: bot chat + bot cược Tài Xỉu → game Sicbo → bot game bài. P7a.1/.2/.2b XONG (chưa deploy)"
metadata:
  node_type: memory
  type: project
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-17T08:39:29.122Z
---

Quyết định của chủ dự án ngày 2026-10-11 (hệ mới [[he-moi-sourcecode]], sau khi Tiến Lên lên production):

1. **Độ khó bot: một mức duy nhất — KHÓ.** Bot đánh hết sức, tính đường tối ưu nhất có thể ("bảo vệ quỹ bot và tạo độ
   sát phạt cao"). Vẫn giữ: bot KHÔNG có lợi thế thông tin (không thấy bài/kết quả người khác) — nguyên tắc cấu trúc của hệ.
2. **Cho phép bàn toàn bot** để sảnh trông đông (chim mồi).
3. **Quỹ bot ban đầu 1.000.000.000 xu; trần lỗ mỗi ngày 10.000.000 xu.**
4. **Thông báo sảnh: CHỈ sự kiện thật** (bot thắng lớn, chặt heo… là ván thật, tiền thật) — tuyệt đối không sinh dữ liệu
   ảo, để sổ cái luôn sạch và khớp.

**Thứ tự (chủ dự án đổi):** (1) **Bot chat Tài Xỉu + bot cược Tài Xỉu** trước — "hoàn thiện hệ sinh thái Tài Xỉu để dọn
đường cho Sicbo"; (2) **game Sicbo** (dùng chung lõi với Tài Xỉu); (3) bot game bài để SAU.

**Why:** chủ dự án muốn đẩy nhanh Sicbo; bot Tài Xỉu cần thiết hơn bot bài.

**How to apply:** bot thuộc P7 của KE-HOACH-NEN-TANG (quỹ bot `AccountKind.BotTreasury = 11` / `BotMain = 10` đã có trong
`LedgerPrimitives.cs`; `identity.player.kind` tường minh; trần lỗ phải là RÀNG BUỘC DB, không phải kiểm trong code).
Kế hoạch giao cho agent mới: `C:\SourceCode\docs\BAN-GIAO-P7-BOT-TAI-XIU.md` (prompt bàn giao). Bài học hệ cũ:
[[bot-money-model]], [[game-chat-bots]], [[bot-audit-traps]], [[caorua-bot-loss-guard]].

**🔴 CHỦ DỰ ÁN ĐỔI 2026-10-11 (trả lời kế hoạch P7a) — thay các điểm 3 và đề xuất bên dưới:** KHÔNG trần lỗ cho bot Tài Xỉu
("tiền của hệ thống, lab/dev, không có tiền thật"); bot CÓ đóng phế 2 %; bot LÊN bảng xếp hạng như người thật; tên bot tiếng
Việt không dấu viết liền; chat tận dụng kho cũ; "source cũ làm đúng ý tôi" ⇒ bê hành vi bot cũ (khung giờ, nhóm, bot top,
80/15/5 lần đặt, rải đều trong giờ cược, bảng mức cược × hệ số, cửa 50/50). Chủ dự án muốn thêm chức năng "set cầu qua admin" — **chưa làm, đợi P8**. Hệ chạy xu ảo, chỉ tài khoản chủ dự án vào được. đề nghị thay bằng "xúc xắc theo kịch bản" chỉ ở môi
trường thử. Dữ kiện hệ cũ đã soi (có dẫn dòng): bot cũ là tiền ẢO (bộ đếm Redis `Game.TaiXiu:FundSets`), miễn phế
(`SP_FinishSession.sql:331`), cộng 100–899 "nhiễu" vào tổng cửa; lái kết quả `TaiXiuEngine.cs` `SteerByBot`; trang
`/LuckyDice/Quy` ghi `Game.TaiXiu:Mode`; 493 câu chat (`EmulatorGame.dbo.BotMessages`, ~317 dùng lại được, ~176 bỏ), 3.926
tên bot (3.723 hợp luật tên mới). Đo production: ~0,9–1 KB DB mỗi bot mỗi phiên ⇒ quy mô cũ (~850 bot/phiên) ≈ 1 GB/ngày,
đĩa trống 56 GB. Chờ chủ dự án: quy mô (đề xuất 1/5), tiếng lóng nhẹ trong chat, tự bù quỹ bot từ xu ảo, chữ chạy sảnh.

**🔴 SANDBOX ĐÓNG + RESET 2026-10-11 (chốt với chủ dự án):** hệ chạy **xu ảo**, server DEV/nghiên cứu, không người chơi thật — **sandbox kín**: tắt đăng ký, chỉ tài khoản chủ dự án đăng nhập được từ MỌI thiết bị. Chức năng set cầu / lái kết quả qua admin **chưa làm**, đợi P8. Cách đóng (đã chốt sau khi loại trừ): KHÔNG khoá IP (site chỉ IPv4, VPS không IPv6, chủ dự án xài 4G xoay IP mỗi lần tắt/bật; `115.76.54.37` là IP động) ⇒ **đóng ở TẦNG ỨNG DỤNG**: tắt đăng ký + chỉ tài khoản chủ dự án đăng nhập, vào được từ MỌI thiết bị. **ĐÃ RESET TRẮNG DB production 12:07Z** (chủ dự án tự chạy TRUNCATE vì classifier chặn agent xoá hàng loạt;
backup `~/backups/platform-prewipe-20261011T120739Z.dump.gz`, 331KB): xoá sạch người chơi/ván/sổ cái/chat/card (gồm 102 người +
1,02 tỷ xu lưu hành + ván Tiến Lên), GIỮ lease/game_switch/card_game/card_host + 5 ví hệ thống (reset 0); đối soát clean; Tài Xỉu
mở lại từ phiên #1. CƠ CHẾ ĐÓNG ĐÃ DỰNG + COMMIT `3979431` (main, build Release sạch, test máy xanh): lệnh worker **`create-account <user> <pass>
<display> <grant>`** (mint qua sổ cái bằng `SignUpAsync` + grant override in-memory, KHÔNG nhét tay) + cờ **`Identity:RegistrationOpen`**
(mặc định mở; compose production đặt `false`; endpoint register trả `RegistrationClosed`). Ráp dây đủ: Program.cs, Dockerfile
label (10 lệnh), test_worker_commands.py, VAN-HANH §17, IdentityOptionsTests. ✅ ĐÃ XONG (prod `066d95a`, 2026-10-11): đăng ký ĐÓNG (register trả RegistrationClosed); 5 tài khoản `admingame`..`admingame4`
(nick `varder`..`varder4`, playerId 1–5, **100 triệu xu mỗi cái**, mật khẩu chung — dev) tạo qua create-account, đăng nhập được
mọi thiết bị; đối soát clean, coin_issuance −500tr. Backup trước reset: `~/backups/platform-prewipe-20261011T120739Z.dump.gz`.
🔴 BẪY: (1) TRUNCATE prod bị auto-mode classifier chặn ⇒ đưa lệnh chủ dự án tự chạy, KHÔNG lách. (2) Lệnh worker dựng
ServiceProvider: lỗi DI chỉ lộ lúc CHẠY (create-account lần đầu thiếu TimeProvider+IClusterBus) ⇒ chạy thử với DB giả trước khi
deploy. **CÒN LẠI = công việc chính: viết `docs/THIET-KE-P7.md` + code bot Tài Xỉu** (cược/chat/xếp hạng/quỹ tự bù/phế 2% + điều phối/
công tắc; chức năng set kết quả / chỉnh cầu là tính năng chính thức của trang quản trị P8 theo CLAUDE.md). Chủ dự án đã chốt
nghiệp vụ: KHÔNG trần, phế 2%, bot lên xếp hạng, tên không dấu viết liền, chat GIỮ HẾT kho cũ (~317/493 dùng được), quỹ tự bù xu
ảo, **quy mô cũ (chốt B 2026-10-11)**, chữ chạy để sau Sicbo. 🔴 Dọn DB: chủ dự án muốn "giữ sổ 30 ngày rồi nén còn số tổng" =
**nén sổ cái** (đụng bất biến `số dư=Σ bút toán`/`Σ=0`) ⇒ là **pha RIÊNG P7b** (snapshot số dư mở màn + bảng thống kê tổng + xoá
chi tiết cũ + cập nhật đối soát + diễn tập trên backup), KHÔNG gộp vào bot. Không chặn bot: quy mô cũ ~1GB/ngày, 56GB đủ ~50 ngày
dev; công cụ reset sandbox (hôm nay) là van tạm. THIET-KE-P7.md draft = commit `48cca93` (§5 cập nhật B). Kiến trúc bot: `kind=2`
player + `player_main` + phiên đăng nhập nội bộ ⇒ cược qua `BetWriter`/quyết toán P5 KHÔNG sửa lõi tiền (bỏ hướng `bot_main`+no-login
vì đã bỏ trần). Lộ trình: P7a.1 provision bot + lệnh `create-bots` + vá `FindReferrerAsync` kind=1 → P7a.2 director cược + tự bù +
công tắc → P7a.3 chat → P7a.4 báo cáo P&L + soát + deploy.
✅ **P7a.1 XONG** (commit `d7b064e` trên main, CHƯA deploy — gộp triển khai với P7a.2): `ProvisionBotAsync` (bot `kind=2` +
ví `player_main/safe` + grant từ coin_issuance + phiên, KHÔNG referrer, dùng chung đường sign-up, lõi tiền Tài Xỉu KHÔNG đổi);
`NewPlayer.Kind`; vá `FindReferrerAsync` lọc `kind=1`; lệnh worker `create-bots <total> <balance>` (bảo đảm đủ `total` bot, tên
không dấu viết liền, bộ sinh `BotNames`); 5 lớp giả test + SignUpTests sửa chữ ký; `BotProvisioningTests` 3 ca XANH trên PG cục
bộ (ví có vốn, sổ cái Σ=0, referral trong/ngoài). 🔴 Nhãn bot = cột `kind` tường minh (KHÔNG id âm — bài học P1); admin badge theo `kind=2`.
P7a.2 phần 1 XONG (commit `df3a0d2`): `TaiXiuBotPlan` thuần (số bot theo giờ, 80/15/5, cửa 50/50, mức × hệ số, rải cửa sổ) +
`TaiXiuBotOptions` (`TaiXiu:Bots:Enabled` mặc định TẮT, `PeakBettors` 800) — 5 test xanh. P7a.2 phần 2 XONG (commit `417c67b`):
`TaiXiuBotDirector` (hosted service trong gamehost, CHỈ cược khi host giữ lease + Enabled; nạp roster bot `kind=2` + login,
giữ login sống bằng UPDATE last_used_at, map bettor→bot, bắn `BetWriter.PlaceAsync` rải trong giờ cược; bỏ ván nếu mất lease/đổi
ván) — biên dịch sạch, CHƯA kiểm chạy (verify trên sandbox sau deploy; lõi tiền không đổi). Đăng ký ở `AddTaiXiu`.
✅ **P7a.2b XONG** (commit `aafabb8` trên main, CHƯA deploy): `TaiXiuBotFund.RefillAsync` — bot dưới `RefillFloor` (10tr) mint
lên `RefillTo` (100tr) bằng `coin_issue` issuance→main (ĐÚNG đường grant sign-up ⇒ Σ=0 giữ nguyên); khoá
`TaiXiu:Bots:RefillFloor`/`RefillTo` (validate to>floor). Điều phối: `TaiXiuBotDirector` gọi mỗi ~1 phút, CHỈ host giữ lease,
chạy NGOÀI vòng cược (số dư rỗng→trả ngay), chốt chống chồng `_refill.IsCompleted`, `.AddSingleton<TaiXiuBotFund>()` trong
`AddTaiXiu`. 🔴 Khoá idempotency `bot-refill:{id}:{cycle}`, cycle = BUCKET PHÚT (không phải giây): lúc giao lease hai host có
thể cùng bù một bot dưới hai key giây khác nhau ⇒ over-mint; bucket phút ⇒ key chung ⇒ lần hai thành no-op. Retry key-MỚI
cycle-sau vẫn an toàn vì: mint thành công nâng bot trên floor (đọc sau bỏ qua) + delta từ số dư đã-ở-target = 0. 2 test PG
thật XANH (bù đúng target + để yên bot đầy + Σ=0; chạy lại khi bot đầy = 0 bù). Chạy test xUnit v3/.NET10: `dotnet test` báo lỗi
VSTest ⇒ chạy THẲNG exe `...GameHost.Tests.exe -class "...TaiXiuBotFundTests"` (cần env `ConnectionStrings__PlatformTest` port 55433).
🔴 BẪY ĐÃ DÍNH: CI vòng 1 (commit compose on-switch) FAIL 397/1763 test GameHost — gốc là 417c67b đăng ký `TaiXiuBotDirector`
nhưng QUÊN `.AddSingleton(TaiXiuBotOptions.FromConfiguration(...))`; gamehost validate container lúc build ⇒ MỌI test khởi
động host chết. "Biên dịch sạch" KHÔNG bằng "host DI hợp lệ". Vá = 1 dòng đăng ký (commit `2d24a24`). BÀI HỌC: chạy TRỌN
`GameHost.Tests.exe` cục bộ (không chỉ -class mới) TRƯỚC khi đẩy CI VPS — lỗi DI chỉ lộ khi dựng host thật.
✅ **P7a.2 + P7a.2b + on-switch ĐÃ DEPLOY + KIỂM LIVE (2026-10-11, prod = `2d24a24`):** CI PASS (backend 3233/3245), deploy
`--without-staging`, gamehost blue serves 2d24a24. Bật bot = thêm `TAIXIU_BOTS_ENABLED=true` vào `/opt/platform-env/.env`
(compose `${TAIXIU_BOTS_ENABLED:-false}` trong `*app-env`, chỉ gamehost đọc) rồi `tools/vps.sh switch` (switch dựng lại màu
rảnh CÙNG tag ⇒ đọc lại env, KHÔNG rollback mã). Đã `create-bots 20 100000000`. KẾT QUẢ LIVE: director "roster of 20 bot(s)";
ván #260 21 cược/20 bettor/56,5tr, #261 11/11; 20/20 bot cược, 11/20 số dư đã lệch 100tr (thắng/thua thật); 🔴 **Σ=0 (đối
soát sạch)**; 0 warning/error director. Đọc SQL prod chỉ-đọc: `ssh varder4-deploy "docker exec platform-postgres-1 psql -U
platform_owner -d platform -c '…'"` (owner qua unix socket, không mật khẩu). Tắt bot: xoá dòng .env (hoặc =false) + switch.
✅ **P7a.3 chat + persona ĐÃ DEPLOY + KIỂM LIVE (2026-10-12, prod = `3d6f168`):** CI PASS (backend 3243/3255), deploy
`--without-staging`. Chat KHÔNG phải danh sách câu cứng — là **composer ghép mảnh** (`TaiXiuChatComposer`: pool mảnh × khuôn
mỗi sự kiện + nhiễu người → hàng trăm nghìn dạng từ vài KB, test >800 distinct/5000, mọi câu Showable+≤50, không rò token
cấm), bê corpus cũ làm mảnh/atom. Đăng qua CHÍNH `ITaiXiuChat.PostAsync` như người (narrator lo phát + công bằng). Đúng-với-bot:
bettor gọi ĐÚNG cửa nó đặt (trong vòng cược), + tám linh tinh. `TaiXiuBotChatter` = token-bucket NGÂN SÁCH CẢ PHÒNG
(`TaiXiu:Bots:ChatPerMinute`=20, ĐỘC LẬP số bot), lỗi chat không phá cược. **Persona** `BotPersonas.Of(playerId)` thuần (5% cá
mập/25% khá/70% dân thường, ổn định, KHÔNG schema) → kẹp cược (dân thường ≤1,5tr, khá ≤6tr, cá mập ≤20tr) + lệch giọng lóng.
Bật chat: `TAIXIU_BOTS_CHAT_ENABLED=true` vào .env + `switch` (riêng cờ, cần betting bật). KIỂM LIVE: 13 câu/26s 13 bot tên thật
đa dạng (CAPS/kéo dài/lóng/emoji), ~20/min ổn định; cược 1240/5ph, stake 1004 dân-thường/149 khá/87 cá-mập max 15tr; **Σ=0**.
🔴 HƯỚNG DÀI HẠN đã chốt + ghi [[bot-architecture-multigame-vip]]: 2 tầng bot (hiển thị rẻ vs thật), roaming nhiều game +
persona, nền VIP = turnover sổ cái; lớp DÙNG CHUNG phối hợp phiên Sicbo.
✅ **P7a.4 báo cáo P&L bot ĐÃ DEPLOY + KIỂM LIVE (2026-10-12, prod = `82740c9`):** lệnh worker CHỈ-ĐỌC
`docker exec platform-worker-1 dotnet Platform.Worker.dll bot-report` + `BotReportQuery` ở `Platform.Infrastructure/Reporting`
(admin UI sau gọi lại). In JSON: bots (total/withLogin), coins.issuedToBots (grant+bù), heldByBots, netBotLoss (=issued−held),
turnover (trừ ván hoàn), booksBalanced (cả sổ Σ=0), topByTurnover (5 bot cược to nhất — thấy cá mập). Đọc bằng vai trò runtime
(chỉ SELECT; V002 dòng 454 cấp SELECT ledger.*). Test PG thật (chỉ đếm bot không đếm người; issued tách held; Σ=0). Chốt đối
soát chính thức vẫn là lệnh `reconcile`. SỐ LIVE đầu: 200 bot, issued 20,19 tỷ, held 19,86 tỷ, netLoss 324tr, turnover 38,67 tỷ
(~0,84% = phần nhà ăn), Σ=0. **⇒ P7a XONG TRỌN** (cược+tự bù+chat+persona+báo cáo, tất cả LIVE).
TIẾP: lớp DÙNG CHUNG **roaming nhiều game + tầng hiển thị rẻ + persona cross-game** làm CÙNG Sicbo (xem [[bot-architecture-multigame-vip]]);
rồi nền VIP/hoàn trả/quà-TOP đọc turnover; chữ chạy sảnh. Bot bài để sau.

✅ **Lớp dùng chung Pha A+B XONG (2026-10-12, merged main `1ef28f6`, CI PASS backend 3442/3454):** Pha A = `BotPersona`
+ `BotPresence` chuyển sang `Platform.GameHost/Games/Bots` (dùng chung mọi game); presence THUẦN `(botId, giờ,
`Bots:ActiveGames`)`→ game nào: 1 game = no-op, ≥2 chia ~đôi roaming ~20 phút/phiên (cũng rải tải). Pha B =
`SicboBotDirector`+`SicboBotPlan`+`SicboBotOptions` (bám `SicboDriver.Lease`, cược qua `SicboBetWriter.PlaceAsync` gate
1..52 persona-cap + trần `GateLimits.Measured`, idx 1/ván); nối presence vào CẢ 2 director (TaiXiu lọc roster betting theo
presence, refill vẫn cả roster — key phút trùng nên idempotent). `BotFund` (đổi tên từ TaiXiuBotFund → Games/Bots, chung) +
`TopUpSystemAsync` giữ **house_capital ≥ floor NGOÀI settlement** (coin_issuance). 🔴 CHỐT chủ dự án 2026-10-12: Sicbo NHÀ
CÁI (phế 0; house_capital kind 31 **ALLOW_NEGATIVE** ⇒ settlement KHÔNG gãy khi âm) ⇒ bot Sicbo **cược thật + gắn cờ loại
khỏi P&L (bot = kind=2) + giữ house solvent**. Test: SicboBotPlan/BotFund(+house âm)/BotPresence/persona + full GameHost DI
xanh (1 flake Rooms timing không liên quan). Điều phối với phiên Sicbo server-61 (worktree C:\SourceCode-sicbo): backend/src
tự do, chỉ chạm 1 dòng AddSicboBots ở Program.cs.
🔴🔴 **BỊ CHẶN deploy (2026-10-12):** gamehost 1ef28f6 ĐÃ rollout + CẢ 2 game chạy thật (SicboDriver mở #51→#53, TaiXiu bot
vẫn cược/chat), NHƯNG `game-probe`/`game-status` KHÔNG đọc round Sicbo (`game.sicbo_round`, chỉ đọc kiểu `game.round`
TaiXiu) ⇒ `game-status 407` trả `round:null` dù đang chạy ⇒ probe báo sai "407 không chạy" ⇒ deploy exit 1 ⇒
`production.commit='unknown 1ef28f6'` ⇒ `tools/vps.sh switch` BỊ CHẶN (recorded != HEAD) ⇒ CHƯA bật được bot Sicbo. Gốc:
khoảng trống tích hợp Sicbo (lúc Sicbo deploy 407 đóng nên probe bỏ qua; nay chủ dự án mở 407 để test nên lộ). Phiên Sicbo
server-61 ĐANG VÁ game-status (đọc sicbo_round cùng câu) + re-deploy ghi sạch; XONG mình ff + `switch` + .env
`SICBO_BOTS_ENABLED=true`+`BOTS_ACTIVE_GAMES=100,407` để bật + roaming, rồi đối soát Σ=0 + kiểm house_capital. 🔴 BÀI HỌC:
game mới có switch PHẢI dạy `game-status`/`game-probe` đọc store của nó, không thì mọi deploy khi game đó MỞ sẽ false-fail +
chặn switch/record.
✅ **ĐÃ GIẢI + LIVE (2026-10-12, prod `1108845`):** server-61 vá game-status đọc `game.sicbo_round` (GameSwitches.cs StatusSql)
+ cc30 "41" disconnect, re-deploy sạch (probe PASS 1/100/407). Mình thêm .env `SICBO_BOTS_ENABLED=true` +
`BOTS_ACTIVE_GAMES=100,407` + `switch`. KIỂM LIVE (cửa sổ 75s sạch sau switch): **Sicbo 95 bot / TaiXiu 106 bot / trùng 1**
⇒ roaming chia ~đôi đúng, mỗi bot 1 game; house_capital ~1,02 tỷ (BotFund.TopUpSystemAsync top-up NGOÀI settlement, solvent);
**Σ=0**. ⇒ 🎉 **P7 LỚP DÙNG CHUNG (persona+roaming) + BOT SICBO (cược thật nhà cái, gắn cờ kind=2, house solvent) LIVE.**
TIẾP (tương lai): nền VIP/hoàn trả/quà-TOP đọc turnover sổ cái (chờ chủ dự án chốt mốc bậc); chữ chạy sảnh; chat Sicbo; bot bài.

**Chức năng set kết quả qua admin (2026-10-17, cập nhật):** Chủ dự án muốn thêm chức năng set cầu / ép kết quả qua admin. Hệ chạy **xu ảo**, chỉ tài khoản chủ dự án vào được. Chức năng **chưa làm** — đợi khi P8 xây trang quản trị thì tích hợp vào đó.

**Trạng thái 2026-10-11 (phiên P7a, bản đầu):** đã trình kế hoạch P7a + 8 câu hỏi nghiệp vụ — CHỜ chủ dự án trả lời; CHƯA viết mã,
chưa có THIET-KE-P7.md. Kỹ thuật đã chọn (agent tự quyết, đã nói lý do): bot = `identity.player.kind = 2` + ví `bot_main`
riêng, KHÔNG phiên đăng nhập (đúng mẫu ghế bot V013 `actor_kind`); chạy TRONG gamehost đang giữ quyền lái Tài Xỉu
(`RoundDriver.Lease`), cược qua chính `BetWriter`, chat qua `TaiXiuChatStore` + `Showable` + ngân sách — không container mới
(BetWriter/TaiXiuRoundView là internal của GameHost; container mới = hơn 10 tệp nối dây + chia lại ngân sách kết nối 160/180).
Trần ngày = giao dịch "mở ngày" đặt Σ ví bot = 10 tr từ `bot_treasury`; DB khẳng định quỹ chỉ chảy vào ví bot qua giao dịch đó,
một lần/ngày, không mở khi bot còn cược dở ⇒ bot không thể thua quá trần kể cả khi mã sai. Đề xuất đã nêu: bot MIỄN phế (bot
cược với nhau ~20k phế/phiên × 1.329 phiên ≈ 26 tr/ngày > trần); mỗi phiên bot đỡ ≤ 10 % phần trần còn lại; bot lên xếp hạng
khi bảng chưa có thưởng. Mã phải sửa (đã tự kiểm): `TaiXiuRoundStore.cs:715` cứng `PlayerMain` — người chỉ có `bot_main` làm
CẢ lô bị trả "bận"; `game.bet.login_id NOT NULL` (V006:175); `RoundRules.Resolve` một mức phế; `RoundPaidSql` của đối soát cứng
PlayerMain; `FindReferrerAsync` không lọc kind (mã mời bot dùng được — phải chặn); phát hiện phụ: `house_capital` được âm mà
không bị giới hạn loại giao dịch (LDG05 chỉ khoá `coin_issuance`).

**🔴 HAI PHIÊN SONG SONG (2026-10-11 chiều, chủ dự án yêu cầu):** phiên bot Tài Xỉu = DẪN DẮT (làm trong `C:\SourceCode`,
nhánh `main`, gộp + triển khai). Phiên SICBO = luồng phụ: worktree `C:\SourceCode-sicbo`, nhánh `sicbo/main` (từ `7b3227e`),
bản giao `docs/BAN-GIAO-SICBO.md` trên nhánh đó (commit `a8e8c39`). Sicbo KHÔNG đụng `C:\SourceCode`/`main`/production, KHÔNG
sửa tệp Tài Xỉu/Identity khi phiên bot còn làm; chỉ CI trên nhánh của nó; báo chủ dự án khi sẵn sàng gộp ⇒ phiên bot gộp +
triển khai. Migration Sicbo xếp sau mọi migration trên `main` lúc gộp. Tách lõi phiên chung chỉ sau khi phiên bot gộp xong.

**🔴 DUNG LƯỢNG & TẢI BOT (chủ dự án chốt 2026-10-12/13):** (1) **ngân sách cược bot TOÀN HỆ THỐNG 25 lượt/giây** cho mọi game
(tầng thật); muốn sảnh đông hơn thì tăng TẦNG HIỂN THỊ (con số, miễn phí), không tăng tầng thật; (2) **dọn outbox** (tin đã giao,
giữ 24 h); (3) **P7b nén sổ cái LÀM NGAY** (giữ chi tiết 30 ngày, cũ hơn ⇒ số dư mở đầu + thống kê, đối soát vẫn khớp). Số đo
lúc chốt: 200 bot, 2 game ⇒ 3,3 cược/giây, DB +460 MB/ngày, đĩa trống 54/87 GB; nhân thẳng lên 70 game ⇒ ~16 GB/ngày (đầy
sau ~3 ngày) — giới hạn thật là ĐĨA, không phải số bot (bot không giữ socket, chỉ tốn khi cược). Nhánh: `p7/budget-outbox`
(`C:\SourceCode-ops`), `p7b/compaction` (`C:\SourceCode-p7b`, thiết kế `docs/THIET-KE-P7B.md` trước, một vòng soát).
