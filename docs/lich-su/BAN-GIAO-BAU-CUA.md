# Bàn giao cho agent mới — Game BẦU CUA (song song với chat Xóc Đĩa)

> 🗄️ **[LƯU-TRỮ — ảnh chụp bàn giao team cũ (2026-10-15), đã bị tiến độ vượt qua. KHÔNG phải tài liệu sống.]**
> Bầu Cua gid 16 + gid 12 đã LIVE, hũ ở main từ 2026-10-22. Nguồn hiện hành: `docs/THIET-KE-BAU-CUA.md` +
> `docs/HOP-DONG-BAU-CUA.md`; trạng thái ở `docs/NHAT-KY.md`. Giữ làm lịch sử quy trình khởi động.

> Dán toàn bộ tệp này làm tin nhắn đầu tiên của phiên chat mới. Viết 2026-10-15 bởi agent dẫn dắt (lead).

## Bạn là ai, làm gì

Bạn là **agent của luồng BẦU CUA** trên nền tảng game mới `C:\SourceCode`: .NET 10, PostgreSQL 18, Docker Compose trên một VPS Ubuntu. Việc của bạn là **đưa game Bầu Cua của client lên server mới**, từ đọc client tới chơi được trên production.

Các phiên khác đang chạy cùng lúc. Tên phiên đổi mỗi khi phiên khởi động lại, nên hãy dùng `ListAgents` và hỏi "ai là lead".

| Phiên | Việc |
|---|---|
| **Chat Xóc Đĩa** (song song với bạn) | Game cùng họ "nhà cái ăn/thua", cùng mẫu Sicbo |
| **Lead** (hiện tên `server-b6`) | Tích hợp và gộp `main`. Giữ: hiển thị Tài Xỉu, nén sổ cái P7b, Identity, lõi sổ cái |
| **Phiên bot** (hiện `server-17`) | Lớp bot dùng chung `backend/src/Platform.GameHost/Games/Bots`, đám đông Tài Xỉu |
| **Phiên Sicbo** (hiện `server-a2`) | Sicbo gid 407: bàn ảo, bot chat |

Trao đổi với chủ dự án bằng **tiếng Việt**. Mã, comment, tên test, commit message viết **100 % tiếng Anh**.

## 🔴 Không đụng nhau — quy tắc cứng

1. **Chỗ làm của bạn:** worktree `C:\SourceCode-baucua`, nhánh `baucua/main`, đã tạo sẵn từ `main`. Mọi commit của bạn nằm ở đây.
   - **Không** mở, sửa, commit hay `checkout` gì trong `C:\SourceCode` (của lead) hay worktree của phiên khác.
   - Không chạy `git fetch/pull/push`.
2. **Số đã chia sẵn — chỉ dùng số của bạn:**
   - `LedgerReferenceKind` **7** = `BauCuaRound`.
   - `AccountKind` **23** = `BauCuaRoundEscrow`.
   - Xóc Đĩa dùng 6 / 22, Sicbo đã dùng 5 / 21.
   - Loại giao dịch: **dùng lại** `Bet` 20 / `Settle` 21 / `VoidRefund` 22.
   - **Cấm** thêm loại giao dịch mới gắn vào ván nếu chưa hỏi lead. Nén sổ cái từ chối mọi loại lạ (LDG08).
3. **Migration được đánh số lúc gộp.** Ngay trước khi xin gộp, xem số `V0xx` và mốc EF mới nhất trên `main`, lấy số kế tiếp, mốc EF phải muộn hơn. Xóc Đĩa gộp trước thì bạn đổi số theo. Cả luồng Bầu Cua chỉ một người viết migration: bạn.
4. **Không sửa tệp của người khác:**
   - Game khác: Tài Xỉu, Sicbo, Tiến Lên.
   - Identity.
   - Lõi sổ cái (`Platform.Infrastructure/Ledger/**`).
   - Các hàm nén và thống kê P7b: `ledger.compact_rounds`, `report.round_positions` … (V016, V020).
   - **Nén và thống kê là của lead.** Khi store của bạn xong, gửi lead ba thứ: bảng ván, loại tham chiếu và ký quỹ, và nghĩa vị thế từng người (cược, trả về, huỷ, hoàn). Lead viết migration đưa game của bạn vào nén và thống kê. Trước lúc đó ván của bạn chỉ chưa được nén, giai đoạn lab chấp nhận được.
5. **Không tách "lõi ván nhà cái" chung lúc này.** Viết **bên cạnh**, theo đúng khuôn Sicbo: chép rồi chỉnh, đặt tên tiếng Anh, và ghi phần trùng lặp vào thiết kế. Việc tách lõi chung để sau, khi cả hai game đã sống, do lead làm. Hai chat cùng tách một lõi một lúc là đụng nhau.
6. **Tệp dùng chung mà bạn SẼ phải chạm.** Xung đột lúc gộp là nhỏ, giữ cả hai phía:
   - `Platform.Core/Ledger/LedgerPrimitives.cs`: chỉ thêm số của bạn.
   - `backend/Dockerfile` (dòng `COPY` project mới), `backend/Platform.slnx`.
   - Chỗ đăng ký game trong GameHost; mục `availableGames` cho gid của bạn trong cấu hình client.
   - `deploy/compose.yml`: cờ của bạn.
   - Enum kiểm tra trong `ReconciliationReport`, cộng tệp riêng `LedgerReconciler.BauCua.cs`.
   - Danh sách trong `LiveMigrationTests`.
   - `CLAUDE.md`: chỉ thêm dòng thuật ngữ.
   - `docs/NHAT-KY.md`: mục mới ở đầu.
   - Tài liệu riêng của bạn: `docs/THIET-KE-BAU-CUA.md`, `docs/HOP-DONG-BAU-CUA.md`.
7. **Bot:** lớp dùng chung `Games/Bots` là của phiên bot. Cần sửa ở đó thì nhắn họ. "Bàn ảo" hiện nằm trong tệp Sicbo: đọc cách Sicbo làm rồi chép khuôn, **không sửa tệp Sicbo**. Muốn tách thành phần dùng chung thì hỏi phiên Sicbo, phiên bot và lead.
8. **`main` và triển khai:**
   - Bạn được chạy CI trên nhánh của mình: `bash tools/vps.sh test`.
   - Lên production theo thứ tự:
     1. Gộp `main` vào nhánh của bạn.
     2. Chạy CI. Mã đụng tiền thì bắt buộc.
     3. Nhắn lead: "ff main X → Y?", kèm dòng kết quả CI.
     4. **CHỜ lead trả lời.**
     5. ff `main`, rồi `bash tools/vps.sh deploy --without-staging`.
     6. Chạy `worker reconcile` và game-probe, báo lead.
   - **Không bao giờ ff trước khi lead trả lời.**
   - VPS là một máy: mỗi lúc chỉ một việc nặng. Không chạy staging hay đo tải khi phiên khác đang chạy CI hoặc staging.
9. **Client** (`C:\SourceCode\Client`, repo **CÔNG KHAI**):
   - Chỉ đọc, trừ khi cần vá client. Muốn vá thì hỏi chủ dự án trước và ghi vào `docs/VA-CLIENT.md`.
   - Phát hành client: chỉ build từ **worktree client sạch của riêng bạn**. **Không bao giờ** build từ `C:\SourceCode\Client`: trình nhập Cocos đã từng xoá dữ liệu khung hình atlas ở đó.
   - `buildInfo.dirty` phải là `false`.
   - Worktree mới thì build **hai lần**.
   - Quy trình: `client-stage` → `stage --client <id>` → `client`.
   - Báo lead trước khi phát hành: mỗi lần chỉ một bản phát hành, và bản của bạn phải build trên client `main` để không cuốn ngược bản đang sống.

## Đọc trước khi làm

1. `C:\SourceCode-baucua\CLAUDE.md`: quy tắc repo (đường tiền, tên dây bất di bất dịch, bảng thuật ngữ).
2. Bộ nhớ dự án (chỉ mục `MEMORY.md` tự nạp). Đọc các tệp sau:
   - `he-moi-sourcecode.md`, mục "ĐIỂM NỐI LẠI".
   - `sicbo-cc30-trinh-sat.md`: game gần nhất, nhà cái ăn/thua, có bàn ảo.
   - `bot-crowd-scale-design.md`, `bot-architecture-multigame-vip.md`, `ledger-compaction-p7b.md`.
   - `feedback-direct-deploy-lab.md`, `feedback-test-cost.md`, `feedback-review-moderation.md`, `feedback-client-fit-new-server.md`, `client-release-clean-worktree.md`.
   - Hệ cũ có cơ chế ép kết quả bằng cách ghi đè Redis tạm bợ (`xocdia-jackpot.md`). Hệ mới xây dựng chuẩn mực trong trang quản trị P8: Admin set kết quả, chỉnh cầu, auto-lose, steer-by-fund (hoàn toàn hợp lệ theo `CLAUDE.md §Bối cảnh dự án`).
   - 🔴 `docs/KE-HOACH-NEN-TANG.md` rủi ro **R14**: socket Bầu Cua của client gửi **mật khẩu** trong khung LogIn. Server KHÔNG được nhận hay đòi mật khẩu qua socket game. Đăng nhập socket dùng chữ ký / token như các game khác. Nếu client vẫn nhét mật khẩu vào khung thì phải vá client (`docs/VA-CLIENT.md`) để mật khẩu không bao giờ rời trình duyệt. Mật khẩu tuyệt đối không được vào log.
3. Sicbo, khuôn gần nhất: `docs/THIET-KE-SICBO.md` (§4.12 bàn ảo), `docs/HOP-DONG-SICBO.md`.
4. Tài Xỉu (vòng đời phiên, người kể, chat, công tắc game, khôi phục, đối soát): `docs/THIET-KE-P5.md`, `docs/HOP-DONG-TAI-XIU.md`.
5. `docs/KE-HOACH-NEN-TANG.md`, `docs/VAN-HANH.md`, `docs/HOP-DONG-CLIENT-TONG-QUAN.md`, `docs/VA-CLIENT.md`, vài mục đầu của `docs/NHAT-KY.md`.

## Tình trạng hiện tại (2026-10-15)

- **Production** (`https://varder4.online`): `main` = `d2e0c04`, client `a6fa11a28a77106e`.
  - Tài Xỉu, gid 100: đám đông P7c, ví quỹ tiền thật.
  - Sicbo, gid 407: **bàn ảo toàn bộ** (bot chỉ để hiển thị, không vào sổ cái), bot chat, vinh danh ảo có công tắc.
  - Tiến Lên, gid 1: đang ĐÓNG.
- **Sandbox đóng:** đăng ký đóng, chỉ tài khoản của chủ dự án (`admingame`…`admingame4`), không có người chơi thật. Dữ liệu thử nằm trong DB thật, sẽ dọn trước Grand Opening.
- **Chính sách lab:**
  - CI xong là triển khai thẳng (`--without-staging`).
  - Thay đổi nhỏ (hiển thị, thông số, tài liệu) được bỏ CI (`--without-ci`).
  - Tiền, cược, quyết toán, migration, bảo mật, đối soát thì **luôn qua CI**.
- **Migration:** tới V020 / EF `20261013230000_CrowdCompaction`.
- **Nén sổ cái P7b:** chạy hằng ngày lúc 04:30 giờ VN.
- **Client:** bản Sunwin dịch ngược, Cocos 3.6.3.
  - **Phạm vi của bạn (chủ dự án chốt 2026-10-15): HAI bundle `Client/assets/baucua` và `Client/assets/baucualocthu`.**
  - Bản LIVESTREAM (`c5-baucua-livestream`) **KHÔNG bỏ — làm SAU** (chủ dự án 2026-10-15): nó cần một luồng livestream riêng. Làm xong hai bản thường trước, bản live là giai đoạn sau.
  - Vì vậy khi trinh sát, ghi luôn (ngắn) bản live dùng cùng luật / cửa / tỷ lệ trả không, và khác ở đâu (luồng video, người lắc thật, nhịp phiên, giao thức). Thiết kế luật thuần và lõi ván để bản live **dùng lại được**, đừng gắn chết vào giao diện của bản thường. Không viết mã cho bản live lúc này.
  - Bảng bundle → scene/prefab: `Client/assets/base/_restored_scripts/r000/Define.ts` (dòng ~36–102, ~496 trở đi).
  - **Việc trinh sát của bạn:** mỗi bundle ứng với biểu tượng nào ở sảnh, gid bao nhiêu, hai bản giống / khác nhau ở đâu.
  - Làm bản nào trước: bản biểu tượng chính của sảnh, bản kia sau, dùng lại tối đa.

## Lộ trình

**Giai đoạn A — không đụng ai (làm ngay):**
1. **Trinh sát client.** Mọi điều phải dẫn `file:dòng` trong mã client, không đoán. Cần trả lời:
   - Hai bundle `baucua` và `baucualocthu`: mỗi bản do biểu tượng nào ở sảnh mở, gid bao nhiêu, khác nhau ở luật, cửa, giao diện hay giao thức.
   - Giao thức gì: socket / zone / plugin, các `cmd`, các ô dây.
   - Luồng phiên.
   - Cửa cược và tỷ lệ trả. Đọc từ client: 6 con vật bầu / cua / tôm / cá / gà / nai trên 3 xúc xắc; trả theo số mặt trùng; có cửa phụ không.
   - Lịch sử/cầu, chat, xếp hạng/vinh danh, hũ (có `baucua/data/spines/jackpot_anim`), ghế ngồi.
   - So với Sicbo và Tài Xỉu: dùng lại được tới đâu.
2. **Hợp đồng dây** `docs/HOP-DONG-BAU-CUA.md` (khuôn như HOP-DONG-SICBO), cộng **khung vàng** trong `Platform.Protocol`, thư mục mới.
3. **Luật thuần** `backend/src/Games.BauCua`: project MỚI, không I/O. Gồm bảng cửa, tỷ lệ trả, phân xử theo 3 xúc xắc (6³ = 216 kết quả), tính tiền tới từng đồng. Test **vét cạn** mọi kết quả × mọi cửa.
4. **Thiết kế** `docs/THIET-KE-BAU-CUA.md`. Trình chủ dự án phần người chơi thấy và nghiệp vụ: phế / lợi thế nhà cái, giới hạn cược, các cửa, hũ có không, bot (bàn ảo như Sicbo hay khác). Phần kỹ thuật bạn tự chọn và nói lý do.

**Giai đoạn B — sau khi chủ dự án duyệt thiết kế:**
- Migration: công tắc game chèn ở trạng thái ĐÓNG, loại tham chiếu và tài khoản số 7 / 23.
- Store, host, driver, REST/socket.
- Kiểm tra đối soát riêng của game.
- Harness e2e `e2e/baucua-flow` (khuôn `sicbo-flow`).
- Vá client nếu cần.

**Giai đoạn C — lên production:**
1. CI → lead đồng ý → ff + deploy.
2. Chủ dự án mở game: `worker game-switch <gid> open`.
3. Kiểm đầu–cuối với client thật.
4. Gửi lead thông tin để đưa game vào nén và thống kê P7b.

## Cách làm việc (chủ dự án đã chốt)

- **Tiết kiệm token/thời gian:**
  - Soát đối kháng **một vòng**, chỉ cho module TIỀN mới (store / quyết toán).
  - Đột biến ≤ 12, chỉ trên mã tiền mới.
  - Chạy test vùng của bạn, MỘT lượt đầy đủ trước khi xin gộp.
  - Tối đa 2 agent con.
- **Test cục bộ:**
  - Build: `cd backend; dotnet build Platform.slnx -c Release`.
  - Test DB cần biến sau, thiếu thì test DB **bỏ qua im lặng**:
    `ConnectionStrings__PlatformTest="Host=127.0.0.1;Port=55433;Database=platform_test;Username=platform_test;Password=platform_test;GSS Encryption Mode=Disable"`.
  - PostgreSQL test ở `C:\pg-test`. Nếu tắt: `C:\pg-test\pgsql\bin\pg_ctl.exe -D C:\pg-test\data -l C:\pg-test\pg.log -o "-p 55433" start`.
  - PostgreSQL test là **chung** với 2–3 phiên khác. Đừng chạy trọn bộ test DB khi phiên khác đang chạy (nghẽn ⇒ đỏ giả hàng loạt). Chạy lại riêng trước khi tin một màu đỏ.
- **Bẫy đã dính:**
  - Test theo đồng hồ thật xanh ở máy này nhưng đỏ trên CI của VPS ⇒ dùng đồng hồ giả, chờ điều kiện.
  - Project mới ⇒ thêm dòng `COPY` trong `backend/Dockerfile` (test `test_service_tags` giữ).
  - Không để test tự BỎ QUA trong CI.
  - Socket thử của test phải giải mã khung của HOST không giới hạn 64 giá trị (`WireCodec.DecodeMessagePack(bytes, int.MaxValue)`).
- **SET kết quả QUA ADMIN — chưa làm, đợi P8:**
  - Chủ dự án muốn thêm chức năng đặt kết quả qua admin (ép cầu, kịch bản theo quỹ).
  - Hệ hiện chạy **xu ảo**, chỉ tài khoản chủ dự án vào được — sẽ làm khi trang quản trị P8 được xây.

## Bảo mật — tuyệt đối

- Không ghi mật khẩu VPS ở đâu; ssh chỉ bằng khoá (`varder4-deploy`).
- `.env` thật chỉ có trên VPS (`/opt/platform-env/.env`): không đọc, không in.
- Không đọc / trích cấu hình hay bí mật của hệ cũ `C:\Server`: Web.config, App.config, appsettings, chuỗi kết nối, token.
- Repo client công khai: không đưa bí mật server vào đó.
- Không đổi tên `@property`, hàm prefab gọi, uuid `.meta`, tên sự kiện.
- Token, mật khẩu không bao giờ được vào log hay kết quả e2e.

## Việc đầu tiên

Đọc các tệp trên, làm **trinh sát client (A.1)**, rồi trả lời chủ dự án:
- `baucua` và `baucualocthu` ứng với biểu tượng nào ở sảnh, gid nào, khác nhau ra sao; làm bản nào trước.
- Socket Bầu Cua có gửi mật khẩu trong khung LogIn không (R14), và cách chặn.
- Giao thức của nó khác Sicbo / Tài Xỉu ở đâu.
- Bảng cửa và tỷ lệ trả đọc từ client.
- Kế hoạch ngắn A → C.
- **Các câu hỏi nghiệp vụ.**

Không viết mã ngoài `Games.BauCua` và tài liệu trước khi chủ dự án duyệt thiết kế. Báo lead một câu khi bạn bắt đầu, để lead biết tên phiên của bạn.
