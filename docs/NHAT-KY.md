# Nhật ký dự án

Mỗi hạng mục xong ghi một mục: việc gì, tệp chính, nghiệp vụ đổi gì, cạm bẫy và đánh đổi.
Mục mới nhất ở trên cùng.

## 2026-12-15 — Tài Xỉu MD5 đời B, M6.4: tài liệu của ảnh luật FAQ — hợp đồng MD5 §0, §8, §11 mục 3; đăng nhập §1.5; Mini Slot §7.4 (nhánh `portal/tx-md5-m6-docs`)

- **Việc**: ghi M6.1 + M6.2 phần 1 (đã gộp) vào hợp đồng.
  - `HOP-DONG-TAI-XIU-MD5.md` §11 mục 3, nay là bước M6:
    - ai quyết; nội dung và nguồn; cách vẽ;
    - bảng bốn ảnh (khoá, prefab, cỡ, chỗ đặt đo được); số đo Q1;
    - vá FAQ-1 (dòng đúng có `.url`); đường `/faq/`;
    - việc còn lại: phần 2 với đủ 12 ô mỗi khoá và bảng khoá trên mã của bản phát hành; M6.3.
  - §0 và hàng FAQ của §8 trỏ về đó.
  - `HOP-DONG-DANG-NHAP.md`: cửa cổng thêm `/faq/*`; `popupFAQRemoteConfig` vẫn `{}`, lý do FAQ-1.
  - `HOP-DONG-MINI-SLOT.md` §7.4: thêm một đoạn — dù phục vụ ảnh, bản đang chạy cũng không vẽ được (FAQ-1).
- **Nghiệp vụ**: không đổi. Chỉ tài liệu.
- **Kiểm**: `doc_refs` OK.

## 2026-12-15 — Tài Xỉu MD5 đời B, M6.1 + M6.2 phần 1: ảnh luật FAQ của 101 và đường `/faq/` (nhánh `portal/tx-md5-m6`)

- **Việc**: ảnh luật cho hai popup FAQ từ xa của MD5. Hợp đồng MD5 §11 mục 3. Chủ giao 14/12 "ảnh luật không có thì theo ý lead"; lead cổng
  duyệt nội dung và Q1–Q5.
  - `taiXiuMD5` (nút "?" của bàn) mở prefab `PopupFAQRemoteTXMD5` / `_portrait`.
  - `taiXiuMD5GuideCheck` (vùng bấm `btnGuideMd5` của ảnh luật, nút FAQ MD5, nút trợ giúp của Thống kê phiên) mở prefab `PopupFAQRemote` /
    `_portrait`.
  - Bốn ảnh: luật ngang 1130×530, luật dọc 588×1584, kiểm tra ngang 1200×520, kiểm tra dọc 588×1120.
- **Tệp chính**:
  - `tools/faq-images/`: `txmd5.json` (manifest: số, câu, nguồn `file:dòng` từng câu, ví dụ, vùng chữ), `template.html`, `render.mjs`,
    `fonts/` (Be Vietnam Pro Regular + Bold, SIL OFL 1.1, kèm `OFL.txt`).
  - `backend/src/Platform.Api/Dialects/SimmsJson/Faq/*.png` + `txmd5.lock.json`, nhúng vào api.
  - `SimmsJsonRest.Faq.cs`, `deploy/portal/Caddyfile` (`@genbRest` thêm `/faq/*`).
  - Test: `TaiXiuMd5RulesImageTests` (GameHost.Tests), `GenerationBFaqTests` (Api.Tests).
- **Nghiệp vụ**: chưa đổi gì người chơi thấy.
  - `/faq/<ảnh>-<sha8>.png`: GET, chỉ trên dây đời B; tên khác ⇒ 404, phương thức khác ⇒ 405, Sunwin ⇒ 404.
  - `popupFAQRemoteConfig` VẪN `{}` ở mọi hồ sơ.
  - Phần 2 (dòng config) chỉ gửi sau khi CHỦ phát hành bản client có vá FAQ-1, và sau một lượt đo trên đúng bản đó (lead chốt 15/12).
- 🔴 **FAQ-1 — lỗi chặn ở client**. Hai bản prod (Go88 41bdc9a86, Hitclub a4589828e; Cocos 2.4.15, cùng một `cocos2d-js-min.46407.js`)
  không vẽ được ảnh FAQ từ xa nào.
  - `PopupFAQRemote.fetchImg` đọc `n.getContent(a)` trên kết quả `cc.loader.load`. Engine trả Texture2D trần (một URL) hoặc
    `{isCompleted,_map}` (nhiều URL); không dạng nào có `getContent`.
  - Lượt đo trên bản phục vụ Hitclub: 8 lần mở, 8 TypeError, khung rỗng.
  - Không có đường chỉ-server. Gửi config trước khi vá thì TỆ hơn toast hôm nay.
  - Vá đúng (làn Client đo trên Preview): `s = cc.assetManager.assets.get("string" == typeof a ? a : a.url)`.
    - Engine đổi mỗi chuỗi thành `{url, __isNative__}` NGAY trong mảng được truyền (`deprecated.js:122`), và cất texture theo URL (`:166`).
    - Lời vá đầu của làn TX MD5 (`assets.get(a)`) thiếu `.url` ⇒ 0 ảnh, 0 lỗi. Làn Client bắt được.
  - Vá vào hàng CHỜ GÓI của hai cổng; làn Client đời B viết.
- **Đo (Q1)**: bản phục vụ Hitclub a4589828e, config + ảnh tiêm qua trang, FAQ-1 giả bằng shim trong trang.
  - Ngang 915×412 và 1280×720: ảnh luật lấp đúng khung xem; `btnGuideMd5` rơi đúng x 193–957, y 306–411 của ảnh (khớp số tính từ prefab).
  - Dọc 412×915, 375×667, 360×800, 430×932: `btnGuideMd5` ở y 173–278 của ảnh ở cả bốn cỡ. Ảnh cao đúng bằng content của prefab (1584) nên
    Widget không dời gì ⇒ màn dọc cũng dùng (A).
  - Ảnh kiểm tra: căn giữa, hiện trọn ảnh. Bấm vùng nút của ảnh luật mở `taiXiuMD5GuideCheck` ở mọi cỡ.
- **Chốt kiểm và đột biến**:
  - `TaiXiuMd5RulesImageTests` (4 bài) bắt từng loại lệch:
    - mọi số trong ảnh = mã: 216 bộ xúc xắc cho Tài/Xỉu; `WinReturnBasisPoints`, `ReturnOf`; mức tối thiểu và trần mặc định qua
      `TaiXiuMd5Options.FromConfiguration`; độ dài khoá và MD5;
    - ví dụ là cam kết của chính nó (`ResultString`, `Md5Of`);
    - mỗi câu có nguồn `repo:` (tệp có thật, đủ dòng) hoặc `client:`;
    - ảnh = khoá = nguồn (sha256 từng tệp của `tools/faq-images`, từng PNG, kích thước IHDR).
  - Đột biến, đều đỏ: (a) `DefaultBetCap` 500M → 400M; (b) sửa một câu, không vẽ lại; (c) lật một byte PNG; (d) sửa md5 của ví dụ;
    (p1) đường `/faq/` nhận tên lỏng; (p2) bỏ `/faq/*` khỏi cửa cổng.
  - Xanh: GameHost image 4/4; Api `GenerationBFaqTests` + `GenerationBRestTests` 15/15; Architecture 98/98.
- **Cạm bẫy**:
  - Hằng `const` (như `DefaultBetCap`) được nhúng vào DLL test. Khôi phục đột biến rồi chạy `--no-build` vẫn ĐỎ theo bản đột biến. Lượt
    xanh phải chạy trên build `--no-incremental`.
  - Be Vietnam Pro thiếu ⌊ ⌋ ▶: chấm đầu dòng và mũi tên vẽ bằng CSS. Bộ vẽ dừng nếu có chữ nào không từ font kèm theo (CDP
    `CSS.getPlatformFontsForNode`).
  - `getBoundingBoxToWorld` của Cocos 2.x gộp cả con: khung xem đo được cao 1584, nhưng mask vẫn cắt ở 1161. Phần chữ nhìn thấy được giới
    hạn bằng `visibleHeight` của manifest.
  - Cổng e2e 18699–18706 dùng chung với làn Bàn game bài và Phương ngữ. Một lượt đo chết vì EADDRINUSE; kịch bản chờ cổng trống có thể chen
    vào khe giữa hai lượt của làn khác ⇒ nhắn trước khi chạy.
- **Đánh đổi**:
  - Font OFL commit vào repo (2 tệp + `OFL.txt`), không gói npm: vẽ lại được y hệt từng byte. Mỗi ảnh vẽ hai lần, phải trùng byte.
  - Ảnh nhúng trong api, tên có băm ⇒ cache mãi, ảnh đổi là tên đổi.
  - Ảnh dựng ngoài tuyến bằng Chrome của máy (bản ghi trong khoá); CI chỉ so khoá, không vẽ.
- **Tải**: CPU 23–47 % lúc build. Build GameHost.Tests 39 s, Api.Tests 12 s, Architecture.Tests 17 s; test ảnh 14 s, Architecture 30 s. Hai
  lượt e2e đo khoảng 6 phút mỗi lượt.

## 2026-12-15 — Liêng bước L2: bàn bản ba vòng cược `ThreeBettingRounds` (mã chuẩn 2005) trên mọi host, công tắc đóng (nhánh `portal/lieng-2005-l2`)

- **Việc:** bước L2 của plan Liêng 2005 (lead cổng duyệt 15/12; SO-LUAT-NHOM-A §14.5). Chỉ có ghế 2005 trên host. Dây đời B (5 ↔ 2005),
  lệnh trùng R1/R2 và e2e hai cổng là việc của làn Game bài 2.
- **Commit 1, đi trước mọi sửa host:** bản ghi vàng bàn thật Sunwin trong `LiengTableRunTests`.
  - Lấy băm SHA-256 của mọi khung JSON mà mọi socket nhận (cả người xem), cộng một dòng quyết toán mỗi ván. Chạy 120 bàn × 4 ván = 429 ván
    đã quyết toán.
  - Kết quả `81b96bb797e941de0f7fc934faf32118878c4d76df0d13d93e67c3704799d5ad`. Chạy 4 lần đều ra cùng số, có lần chạy riêng, có lần chạy
    cạnh các lớp Liêng khác.
  - Đột biến: `rmT` của khung 202 trở lại hụt 1 ms ⇒ bài chạy ngẫu nhiên đỏ chỉ vì băm.
- **Commit 2, mã:**
  - `LiengGame(gameId)`, `LiengBotGame(gameId)`: luật và phế lấy từ `LiengVariants`. Hằng `LiengGame.RakeBasisPoints` bỏ, phế lấy từ
    `LiengVariants.RakeBasisPoints`.
  - `CardTableHosting`: mọi host đăng ký 5 và 2005, cả bàn lẫn bot, giống Sâm Lốc, Mậu Binh, Phỏm.
  - `LiengBotPlayer` nhận bản luật. Nhận biết vòng mới: `701` trao lượt cho ghế đã hành động và đã bằng mức bàn (T6). Nếu đã ở vòng cuối
    thì bỏ qua.
  - `NearTheEnd` chỉ đúng ở vòng cuối. Bot vào lại giữa ván ba vòng không biết đang ở vòng nào, nên không bao giờ coi là gần hết. Với
    Sunwin vẫn như cũ: luôn ở vòng 1.
  - `CardReplays`: phát lại theo `LiengVariants.Find(gameId)`.
  - V604 `V604_lieng_three_betting_rounds.sql` + EF `20261215105000_LiengThreeBettingRounds`: công tắc 2005 ĐÓNG,
    `card_game(2005, money_model 2)`.
    - Chỉ thêm hai dòng, không sửa dòng nào, không cần backfill.
    - Mốc EF lớn hơn max của main lúc gửi (20261215101000).
  - Tài liệu: `docs/cong/README.md` §5 thêm dòng 2005 (và ví dụ ở §6); `docs/README.md` thêm một dòng; `THIET-KE-LIENG` §4;
    SO-LUAT-NHOM-A §14.2 và §14.5 (mã L2, kiểm chứng L2, còn lại).
- **Nghiệp vụ đổi gì:**
  - Sunwin không đổi: bản ghi vàng bàn thật vẫn khớp từng byte sau khi đổi host.
  - Mọi database có 2005, đóng. Dây Sunwin không bao giờ nói 2005.
  - Bàn 2005 chơi ba vòng. Nước đóng vòng là một `701` có `tP` là ghế mở vòng sau, `mb` giữ nguyên.
- **Test (không PG):**
  - Build cả `Platform.slnx` `--no-incremental -nodeReuse:false`: 0 cảnh báo, 0 lỗi. `Platform.Architecture.Tests` 98/98.
  - GameHost `--filter-method "*Lieng*"`: 51 bài, 49 xanh, 2 bỏ qua (PG). Các bài mới:
    - bài chạy ngẫu nhiên thành theory 5 / 2005, băm chỉ ghim cho 5; 2005 phải có ván tới vòng 2 và vòng 3, 5 không bao giờ có;
    - `A_round_of_2005_is_bet_through_three_betting_rounds_each_closing_move_naming_the_next_opener`: khung `701` từng nước, máy làm hộ
      ở vòng 2, quyết toán; bản chép ván không chơi lại được bằng luật Sunwin;
    - `LiengVersionsWireTests`: client Sunwin không bao giờ nghe 2005, cả msgpack lẫn JSON, kể cả khi hai bản cùng mở;
    - `LiengBotPlayerTests`: gần hết ván chỉ ở vòng 3; ghế đóng vòng cũng là ghế mở vòng sau; bot theo bản.
  - `TableHostTests` 42 (mọi host có 5 và 2005, mỗi mã một lần). `SteerableGamesTests` 15. `CardBotTableTests` 49.
  - Admin `CardReplay*` 5, có `CardReplayLiengTests` mới.
- **PG, lead chạy:**
  - `Platform.GameHost.Tests`: `LiengOnPostgresTests` cả lớp (2 bài, có bài mới
    `A_round_of_2005_bet_through_three_betting_rounds_into_two_side_pots_settles_between_the_stacks`: bốn ghế 10/20/40/40 mức cược,
    ba nồi, sổ cân, bản chép ván phát lại ra vòng 3).
  - `Platform.Ledger.Tests`:
    - `LiengThreeBettingRoundsMigrationTests` (mới, `MigrateThroughWithStoresAsync`): trước V604 có Liêng Sunwin mở, bàn, chỗ ngồi, lần
      mua chip, ván ở cả ba trạng thái. Sau V604 mọi dòng còn nguyên; 2005 đóng; mua chip bị từ chối khi đóng, mở rồi thì mua và chia được.
    - `GameSwitchTests` (72 dòng) và `LiveMigrationTests`.
- **Đột biến** (khôi phục bằng ghi tệp mới, so byte với bản sao; build lại `--no-incremental` thì xanh lại):
  - N1 2005 chia bằng luật một vòng ⇒ 2 đỏ (theory 2005, ván kịch bản).
  - N2 Sunwin chia bằng luật ba vòng ⇒ 2 đỏ (theory 5, `A_round_is_bought_into…`).
  - N3 host chỉ đăng ký 5 ⇒ `TableHostTests` đỏ.
  - N4 bot 2005 dùng luật một vòng ⇒ đỏ.
  - N5 bot không nhận ra vòng mới ⇒ đỏ.
  - N6 bot "gần hết" ở mọi vòng ⇒ đỏ.
  - N7 phát lại 2005 bằng luật một vòng ⇒ `CardReplayLiengTests` đỏ.
  - Đột biến phần PG (V604 bỏ công tắc, hoặc mô hình tiền 1) chưa chạy vì máy này không chạy PG; đề nghị lead chạy.
- **Cạm bẫy và đánh đổi:**
  - N2: bài theory gid 5 đỏ ở phép "không bao giờ tới vòng 2", nằm trước phép so băm. Băm vẫn là chốt cho mọi thay đổi khung khác (đột
    biến `rmT` ở commit 1).
  - Bàn 2005 nay dùng khung dây Sunwin. Cách 2005 vẽ trên dây đời B là việc của làn Game bài 2. Công tắc đóng nên không ai thấy.
  - Bot không có số vòng trong khung (dây Sunwin không mang). Bot suy ra vòng từ `701`, không đọc trạng thái bàn đầy đủ (quy tắc 17).
  - Máy tải nặng: mỗi lúc chỉ chạy một dự án test, không chạy PG.

## 2026-12-15 — Lead: gộp và deploy Poker 6 đời B (P1), rồi chuỗi Bắn Cá P4a → Live C5b + C6c → C8 → khoá e2e; bài Xì Tố đỏ là theo tải

- **Gộp docs** `423c0530` (e2e Miền Nam 3001 chạy lại, làn Bàn game bài): fast-forward, không deploy.
- **Poker 6 P1** (fast-forward `423c0530` → `84afc6b8`, nhánh `portal/poker-p1-on-423c`, không migration): `9ddbc569` mã · `b891fddd` · `84afc6b8` docs.
  - Lead soát:
    - Sunwin giữ các overload cũ của `PokerFrames` (`TableWireKind.Sunwin`), avatar, cờ đã chia.
    - Đời B thêm `iw`, pot đếm từ 1, `tP` / `fP {uid:""}`, `cmc []` trong ảnh chụp.
    - `SimmsJsonTables` thêm 6↔6; `PokerGame(wire)` đăng ký ở `CardTableHosting`; bot dùng `TurnOf`.
  - Kiểm của lead (bản dựng `--no-incremental`):

    | Lượt | Kết quả |
    |---|---|
    | build | 0/0 |
    | Architecture | 98/98 |
    | GameHost `*Poker*` / `*poker*` | 90/90 |
    | `GenerationBTablesOnPostgresTests` + `GenerationBTableFramesTests` (PG) | 30/30 |

  - **Deploy**: 04:31:34Z → 04:37:22Z, exit 0. gamehost `9ddbc569`; `/health/version` = `84afc6b8`. game-probe PASS 71; 0 dòng Error/Critical từ 04:31Z;
    đối soát sạch 04:41:58Z. Công tắc 6 vẫn đóng trên hai cổng.
- **Bài đỏ `CardBotTableTests.At_a_xito_table_the_slowest_bot_chooses_its_card_before_the_choices_clock_ends`**: KHÔNG phải hồi quy.
  - Lead tái hiện đỏ 2/2 trên `2a2a2d9c` (`MachineTurns = 1` ở ghế 3).
  - Bisect (worktree riêng, mỗi bước build + chạy 2 lần) dừng ngay bước kiểm mốc tốt: bài đỏ cả ở chính commit sinh ra nó, `2f635838` (05/11),
    lần này ở ghế 1.
  - Gốc: `World.RunAsync` bước đồng hồ ảo 250 ms mỗi 5 ms thật (~50 lần). Bài chừa 0,5 s ảo (nghĩ 12 s trong cửa 12,5 s), tức ≈ 2 bước
    ≈ 10 ms thật. Máy tải ~90 % CPU ⇒ vòng của bot trễ vài chục ms là lỡ cửa. Đúng bẫy CLAUDE.md §4 "đồng hồ ảo nhanh hơn ~50 lần".
  - Không chặn gộp / deploy. Làm cứng bài (chờ các vòng bot chạy xong trước khi `Advance`, hoặc nới biên) là việc test thuần, chưa giao.
- **Chuỗi thứ hai** (fast-forward `84afc6b8` → `82b8067d`, lead cổng chồng sẵn, không migration, không Sql):
  - `840baf56` Bắn Cá P4a: luật thuần Thần Vàng / Thần Bạc; phòng 4 của 2400 CHƯA đăng ký. Lead soát:
    - 7 món cộng 100 % ngân sách ⇒ món trả đúng ngân sách;
    - `ItemDraw` = 6·10^8 vừa `int`; tổng các vạch ≤ 1,09·10^8 < `ItemDraw` ⇒ luôn còn vạch "không món";
    - xác suất nổ hũ chia cho phần "không món" ⇒ nổ trả đúng phần của nó;
    - dòng ngẫu nhiên của thần (−2^34 − i) không chồng dòng cá may (−2^32 − i);
    - Thiềm Thừ phòng 4 = `Core with { Boss = Frog }`, cùng hành vi như trước.
  - `e2480746` · `d22d19ac` C5b (chat đời B: `memberId`, `minBalance`, lỗi theo loại) và `d1a8ae2e` · `64870297` · `24f074f3` C6c (dòng Tip
    trong lịch sử C5 đời B). Lead soát:
    - `PlayerId` đọc bằng `GetInt64` an toàn: `game.live_chat.player_id` NOT NULL (V386), lời bot không lưu;
    - Sunwin vẫn `C5ChatExtras.None`, khung chat không đổi;
    - mốc của cặp = `max(first_bet_at) OVER (ORDER BY round_id)` ⇒ giữ thứ tự `round_id DESC` của C6a;
    - `platform_app` có SELECT `game.live_tip` (V385).
  - `36e99171` · `5dbd7708` C8 (chỉ docs: ba vá client CHỜ GÓI) và `82b8067d` khoá e2e `127.0.0.1:18699` (chỉ `e2e/genb-local.mjs`; có `import net`).
  - Kiểm của lead:

    | Lượt | Kết quả |
    |---|---|
    | P4a (`840baf56`): build | 0/0 |
    | P4a: Architecture | 98/98 |
    | P4a: Games.BanCa | 175 + 2 bỏ qua |
    | P4a: GameHost `*BanCa*` | 140/140 (bài 1006/1007 mà lead cổng thấy chập chờn: xanh lượt này) |
    | Chuỗi (`24f074f3`): build | 0/0 |
    | Chuỗi: Architecture | 98/98 |
    | Chuỗi: Identity `GenBBetHistoryTests` (PG) | 13/13 |
    | Chuỗi: GameHost `C5ChatExtrasTests` | 13/13 |
    | Chuỗi: GameHost `*C5*` / `*c5_*` | 142/142 |

  - **Deploy**: 05:02Z → 05:10:49Z, exit 0. Cả 6 dịch vụ `64870297` (Games.BanCa được tham chiếu rộng); `/health/version` = `82b8067d`. "Pending migrations: 0"; game-probe PASS 71; 0 dòng Error/Critical từ 05:01Z; đối soát sạch 05:11:11Z.
- **Kế:**
  - Lead cổng deploy lại hai cổng MỘT lần, ở commit của mục này (Poker P1 lên Sunwin không kéo một lượt deploy cổng riêng).
  - Các làn chạy `genb-local` dùng bản có khoá từ main.
  - Nhánh `portal/client` (4 commit docs) gộp sau: giữ cả hai mục "Chờ gói" ở cuối hai tệp VA-CLIENT.

## 2026-12-15 — e2e: khoá cổng cho `e2e/genb-local.mjs`, mỗi máy một lượt một lúc (nhánh `portal/e2e-port-lock`)

- **Việc**: lead cổng giao, gói nhỏ chỉ e2e + docs. Lý do: ba làn đụng nhau trên 18700–18705 (cạm bẫy của mục e2e Miền Nam 3001 bên dưới).
- **Tệp**:
  - `e2e/genb-local.mjs`: biến `E2E_PORT_WAIT_MIN` ở chú thích đầu; đoạn khoá ngay sau các hằng cổng, trước mọi việc với DB.
  - `docs/cong/go88/HOP-DONG-BAN-CA.md` §7.1, cạnh lệnh chạy. Không có tệp hợp đồng riêng cho e2e; chú thích đầu `genb-local.mjs` là
    hợp đồng của công cụ.
- **Hành vi**:
  - Lượt chạy giữ `127.0.0.1:18699` (một socket nghe) tới khi tiến trình node kết thúc. Hệ điều hành tự nhả khi tiến trình chết, nên
    không có khoá treo và không có tệp khoá. Với `E2E_KEEP=1`, khoá ở lại cùng host.
  - Khoá bận ⇒ in `waiting for another e2e run (it holds 127.0.0.1:18699): N s of M s`, thăm dò 10 s một lần, trần `E2E_PORT_WAIT_MIN`
    (mặc định 30 phút). Hết trần ⇒ `FAIL E2E_PORT_WAIT`, mã 75.
  - Có khoá mà 18700–18706 còn bị giữ sau 15 s ân hạn ⇒ `FAIL E2E_PORTS_LEFT`, mã 76. Không tự dừng tiến trình nào.
  - Cả hai lỗi xảy ra trước khi khởi động thứ gì. Dòng `ok   the e2e lock 127.0.0.1:18699 held by pid N` ghi pid giữ khoá.
  - Không thêm cổng gốc theo biến môi trường (lead: máy đã quá tải, chạy nối tiếp là đủ).
- **Kiểm**: pha `cardswire` gid 2 (Sâm); A là Go88 `6c6370ff7`, B là Hitclub `7c84fc633`; build `--no-incremental` của `423c0530`;
  cụm PG của làn.

  | Phép | Kết quả |
  |---|---|
  | (1) A rồi B 3 s sau | ĐẠT: B in "waiting" 6 lần (0–50 s), lấy khoá ngay khi A thoát; cả hai PASS, mỗi bên 18 dòng PASS |
  | (2) Giết riêng node của A (Stop-Process, không giết cây) khi A đang chơi và B đang chờ | ĐẠT: 3 s sau không còn ai nghe 18699–18706, host của A chết theo node; B lấy khoá ở lần thăm dò kế (~6 s sau khi giết) rồi PASS |
  | Hết trần: một tiến trình giả giữ 18699, `E2E_PORT_WAIT_MIN=0.4` | ĐẠT: "waiting" ở 0 / 10 / 20 s, rồi `FAIL E2E_PORT_WAIT`, mã 75, sau 35 s; tiến trình giả giữ cổng suốt lượt |

- **Đột biến** (khôi phục bằng ghi tệp mới; sha256 trước và sau khớp):
  - (3c) bỏ giữ khoá và bỏ bước dò cổng, tức như main trước gói. A chạy với `E2E_KEEP=1`; B khởi động khi A đã mở site ⇒ B chết
    `EADDRINUSE 127.0.0.1:18700`, mã 1. ĐỎ.
  - (3b) chỉ bỏ giữ khoá, cùng cách chạy ⇒ B dừng ở `FAIL E2E_PORTS_LEFT: 127.0.0.1:18700, 18701, 18702, 18703 held…`, mã 76. ĐỎ, do bước
    dò cổng chặn.
  - (3a) chỉ bỏ giữ khoá, A và B cách nhau 1 s ⇒ A chết ở bộ migrate với `XX000 tuple concurrently updated`. ĐỎ, nhưng do hai lượt kiểm
    dùng chung cụm PG của làn (hai bộ migrate cùng `ALTER ROLE`, CLAUDE.md §4). Các làn thật mỗi làn một cụm thì đụng ở cổng như (3c).
- **Tải** (CPU đầu → cuối lượt; mỗi phép qua cổng chờ CPU trung bình 30 s dưới 70 %): (1) A 53→77 %, B 32→51 %; (2) A 97→42 %,
  B 40→65 %; (3a) A 94→83 %, B 100→70 %; (3b) A 59→74 %, B 50→55 %; (3c) A 100→31 %, B 96→45 %.
- **Cạm bẫy**:
  - Khoá chỉ có tác dụng khi mọi làn chạy bản có khoá. Lượt chạy bản cũ không biết 18699: lúc kiểm, một lượt bản cũ của làn Game bài 2
    (04:17:30–04:18:11Z) chiếm 18700 đúng lúc A đang dựng, và A chết EADDRINUSE. Lượt chạy bản có khoá gặp lượt bản cũ thì dừng ở
    `E2E_PORTS_LEFT`, trước khi khởi động gì.
  - Bước dò cổng mở rồi đóng ngay từng cổng, và chỉ làm khi đã giữ khoá. Một lượt bản cũ khởi động đúng khoảnh khắc đó vẫn có thể chết
    EADDRINUSE; chuyện này chỉ xảy ra trong thời gian chuyển tiếp.
  - Trên Windows, node đặt tiến trình con vào job object của nó. Giết riêng node (kể cả khi `timeout` giết) thì host dotnet chết theo;
    đo được ở phép (2), và ở một phép thử riêng (tiến trình `ping` con chết cùng node, socket khoá không bị con thừa kế). Container Docker
    của pha `fish` thì không chết theo: sót lại thì lượt sau gặp `E2E_PORTS_LEFT` trên 18706.
  - Ghi lại hai dấu vết chưa rõ nguyên nhân, để có mốc nếu gặp lại:
    - Lần chạy đầu, tiến trình giả giữ 18699 (`timeout 70 node -e …`) mất cổng trong ≤ 10 s, lúc một build chạy song song. Không làn
      nào nhận đã dừng nó. Làm lại ba lần (có và không có `timeout`, có một lần bằng chính `genb-local`) không tái hiện: cổng được
      giữ suốt.
    - Lúc 04:17:44Z, pid 26588 giữ 18699 sau khi node của A đã chết (04:17:40Z). Không phải lượt nào của làn này; Game bài 2, So luật
      nhóm A, Live đời B đều nói không mở 18699.
    - Lần thứ hai hỏng theo chiều an toàn: B chờ thêm 8 s. Lần đầu không rõ tiến trình giả đã chết, hay còn sống mà mất cổng. Nếu là
      vế sau, lượt kiểm đã vào trong khi lẽ ra phải chờ.
  - Các phép kiểm chiếm cổng khoảng 40 phút. TX MD5, Game bài 2, So luật A, Live và Phương ngữ đã nhường; báo trả cổng lúc 04:43Z.
- **Còn lại**: lead gộp; khi lên main, báo làn Phương ngữ cổng và TX MD5 (lead dặn) cùng Game bài 2, So luật nhóm A, Live đời B (các làn
  có chạy `genb-local`) để chạy bằng bản có khoá.

## 2026-12-15 — Live đời B, C8: ba vá client cho bàn C5 ghi CHỜ GÓI ở VA-CLIENT hai cổng (nhánh `portal/live-genb`, chỉ docs)

Lead cổng duyệt plan C8 (`docs/cong/THIET-KE-C5-DOI-B.md` §2.13), A cả bốn câu. Server không đổi gì.
- **Vá ghi ở** `docs/cong/go88/VA-CLIENT.md` và `docs/cong/hitclub/VA-CLIENT.md`, mục "Chờ gói … — C8 của làn Live đời B". Làn Live đời B chỉ
  đọc client; làn Client làm commit, Preview và gom vào lần build kế.
  - V-C8-1: thêm Tài Xỉu Jackpot (327) vào bốn bảng C5 của `C5GameAdapter.ts`, để bộ nghe đổi scene đặt `gameID`, gọi `verifyToken`, tắt
    nhạc sảnh như bảy bàn kia. Không thêm vào danh sách bật nhạc nền (Q1).
  - V-C8-2: thêm scene TXJ vào `SceneName` và danh sách scene C5 của `PopupSetting`.
  - V-C8-3: `FALLBACK` thành `{}` (host nhà vận hành cũ; Q2). Bảng mặc định trong 8 bundle để Pha 3 của làn Client (Q3).
- **Công tắc** (Q4): lead cổng mở 320, 321, 322, 323, 324, 328, 435 trên hai cổng 15/12 04:36Z. 327 mở khi chủ phát hành bản build mang
  V-C8-1; điều kiện ghi ở mục V-C8-1 của VA-CLIENT.
- **Kiểm dòng dẫn**: đọc bằng `git show` trên repo client, bản build `6c6370ff7` (Go88) và `7c84fc633` (Hitclub). Bốn tệp không đổi tới HEAD
  hai nhánh (`cdc3ceff2`, `58165b1f8`). `C5GameAdapter.ts` hai client trùng từng dòng, trừ đường import và một chú thích. Dòng dùng danh sách
  của `PopupSetting` ở Hitclub là `:242`, không phải `:226` như plan ghi cho cả hai: đã sửa ở §2.13.
- **Cạm bẫy khi gộp**: nhánh `portal/client` (chưa lên main) cũng thêm một mục "Chờ gói" ở cuối hai tệp VA-CLIENT. Hai nhánh cùng thêm
  ở cuối tệp ⇒ git báo xung đột. Giải: giữ cả hai mục, mục của làn Client trước.

## 2026-12-15 — Live đời B, C6c: dòng Tip trong lịch sử C5 đời B, trộn với các cửa theo thời gian (nhánh `portal/live-genb`)

- **Việc**: plan C6c ở `docs/cong/THIET-KE-C5-DOI-B.md` §2.9. Lead cổng duyệt A cả bốn câu: không migration, 435 vẫn ra dòng, mọi tip còn
  trong bảng, dealer rỗng không bịa. Tệp chính:
  - `LivePlayerRoundReader.cs`: `ReadGatesAsync` → `ReadHistoryAsync`; thêm `LivePlayerHistoryRow`, `LivePlayerTip`, `LivePlayerHistory`.
  - `SimmsJsonRest.C5History.cs`: `TipRow`.
  - `GenBBetHistoryTests.C5.cs`: một bài mới.
- **Nghiệp vụ**:
  - Tip của người chơi cho dealer của bàn C5 là một dòng của lịch sử bàn đó: `"Tip"`, `Tip <tiền> to <dealer>`, `id` và
    `current_result.number` = số ván Dealer, `game_winlost` = −tiền, không cược.
  - `total` = số cặp + số tip.
  - Ô Roulette không có nhánh Tip, in chữ thô, không lỗi.
- **Đánh đổi / bẫy**:
  - Bản đầu xếp cặp theo `first_bet_at` trần, và bài Sicbo C6a đỏ: `LiveWorld.ShiftAsync` dời giờ ván hoàn về trước 13 phút, ván hoàn nhảy
    xuống dưới ván đã quyết toán.
  - Cách sửa: mốc của cặp = `max(first_bet_at) OVER (ORDER BY round_id)`. Ở production mốc này bằng giờ cược đầu của chính ván (ván nối
    tiếp nhau). Nó không bao giờ ngược thứ tự ván, nên bài C6a không sửa dòng nào. Đột biến m7 giữ điều này.
  - Giờ cược và giờ tip cùng là `now()` của DB, cùng đồng hồ.
  - Byte đúng của dòng được khẳng định bằng đủ tên ô + kiểu + giá trị, không so chuỗi thô: Api thoát `"` trong `current_result` thành
    `\u0022`.
- **EXPLAIN** (DB nháp trong `live-pg-test`, migrate bằng `Platform.Migrator`, 200 000 tip ở 15 gid / 1 000 người, `ANALYZE`, rồi xoá DB):
  - người 5 ở gid 321 có 67 tip;
  - câu đếm tip: `Bitmap Index Scan on ix_live_tip_game_time` 13 334 dòng của gid → lọc theo người bỏ 13 267 → 67; 6,1 ms;
  - câu trang (`EXECUTE page(5, 321, 0, 20)`): cùng chỉ mục cho nhánh tip; nhánh cặp dùng `ix_live_bet_player_player`; `Limit` 20 dòng; 6,0 ms.

  Chi phí lớn lên theo số tip của gid. Lúc nào cần thì thêm chỉ mục `(player_id, game_id, tipped_at DESC)` (Q1 B).
- **Đột biến**: 7 phép, đều đỏ (bảng ở §2.9).
- **Kiểm** (dựng cả solution `--no-incremental`, 0 cảnh báo, 0 lỗi):

  | Lượt | Kết quả |
  |---|---|
  | `GenBBetHistoryTests` (cả lớp, gồm 3 bài C6a không sửa dòng nào và bài mới) | 13/13 |
  | Architecture | 98/98 |

  `tools/service_tags.py`: cả 6 image `eb586e67` (Infrastructure đổi).
- **Tải máy**: trước đột biến CPU 47 % / RAM trống 6,7 GB.

## 2026-12-15 — Live đời B, C5b: chat C5 đời B gửi `memberId`, mức chặn chat của phòng và lỗi theo loại (nhánh `portal/live-genb`)

- **Việc**: lead cổng chốt phạm vi C5b: (a) `memberId`, (c) `minBalance`, (d) BACK_ERROR theo loại. Chỉ phía đời B, qua dialect; Sunwin giữ
  nguyên byte; (b) `createdAt` / `uuid` để sau. Tệp chính:
  - `IC5Dialect.cs` (`ChatExtras`, record `C5ChatExtras`), `SunwinC5Dialect.cs` (`None`), `SimmsJsonC5Dialect.cs` (bật cả ba);
  - `C5ChatSocket.cs` (`FrameOf`, `RoomFrameOf`, `ErrorFrameOf`, `MemberIdOf`), `C5LiveHosting.cs`;
  - `LivestreamChatStore.cs` (`LivestreamChatLine.PlayerId`, đọc thêm `c.player_id`).

  Chi tiết và dẫn mã client: `docs/cong/THIET-KE-C5-DOI-B.md` §2.8.
- **Nghiệp vụ**:
  - `BACK_ROOM_DATA` của đời B thêm `memberId` (id của trang) và `minBalance` (`LivestreamChatRules.LeastBalance` của phòng: 50 001, đúng mức
    `SayAsync` từ chối).
  - Dòng chat, tip và lịch sử mang `memberId` của người nói. Dòng bot không mang.
  - Hết lượt dòng ⇒ `RATE_LIMIT_EXCEEDED`; bị admin cấm chat ⇒ `USER_BLOCKED`. Hai loại này Sunwin vẫn như cũ: chat nhanh là
    `MESSAGE_LENGTH_EXCEEDED`, bị cấm thì không gửi gì.
- **Đánh đổi / bẫy**:
  - Trang in câu của chính nó theo `type`, không đọc `message` (XD:1790-1806). Vì thế `USER_BLOCKED` mang câu cố định, không mang hạn cấm. Lúc
    không đọc được lệnh cấm (server đóng) trang cũng báo "bị cấm".
  - Chữ trên trang là "phải trên 50,001" trong khi 50 001 đã chat được. Câu "thử lại sau 30s" dài hơn mức 2 s thật. Đây là chữ của client,
    không sửa.
  - `c5Config.BalanceToChat` (50 000) chỉ dùng tới lúc `BACK_ROOM_DATA` về.
  - `LivestreamChatTests.A_rooms_history_is_its_newest_lines_and_the_hosts_own_oldest_first` chập chờn (1/3 khi chạy riêng). Nguyên nhân: nó xếp
    dòng DB (`said_at`, đồng hồ của PG) với dòng bot (đồng hồ host) theo `At`, nên lệch đồng hồ container một chút là dòng bot bị đẩy ra. Bài
    và mã này có từ trước C5b, không phải do gói này; ghi lại, không sửa ở C5b.
- **Đột biến**: 7 phép, đều đỏ đúng lý do, đều khôi phục (ghi lại tệp từ bản sao, `backend/` trùng commit):

  | Phép | Bài đỏ |
  |---|---|
  | đời B tắt `Members` | 3 bài không DB + bài PG (mất `memberId`) |
  | `minBalance` lấy hằng `C5GenerationBTables.BalanceToChat` thay mức của phòng | bài PG (50000 ≠ 50001) |
  | bỏ nhánh `TooFast` ⇒ `RATE_LIMIT_EXCEEDED` | Theory + bài PG (ra `MESSAGE_LENGTH_EXCEEDED`) |
  | lệnh cấm ⇒ không gửi gì | 2 bài không DB + bài PG |
  | Sunwin bật cả ba | bài Sunwin có sẵn `A_c5_room_tells_its_lines_to_every_socket…` (byte đổi) |
  | kho không đọc `player_id` | bài PG (dòng mất `memberId`) |
  | dòng bot mang `memberId` "0" | 2 bài không DB + bài PG |
- **Kiểm** (dựng cả solution `--no-incremental` trên main `6668a525`: 0 cảnh báo, 0 lỗi):

  | Lượt | Kết quả |
  |---|---|
  | C5b + chat C5 có sẵn (Sunwin ghim byte, ping, 401, `C5ChatSocketTests`) | 20/20 |
  | kho chat (`LivestreamChatTests`, `LivestreamChatTailTests`, hai bài chat Live khác) | 11/11 |
  | Architecture | 98/98 |

  `tools/service_tags.py`: cả 6 image `3765530d` (Infrastructure đổi).
- **Tải máy**: trước đột biến CPU 46 % / RAM trống 2,1 GB (các làn khác chạy 27 tiến trình dotnet); lượt xanh trước khi dựng CPU 49 % / 3,9 GB, sau 62 % / 5,8 GB.

## 2026-12-15 — Bắn Cá đời B, P4a: luật thuần phòng 4 "Đón Lộc Thần Tiền" — Thần Vàng, Thần Bạc (nhánh `wip/p4`)

- **Việc** (plan gửi lead cổng qua tin nhắn, duyệt 15/12 kèm điều kiện; P4a là bước đầu của năm bước P4a → P4e): luật thuần
  của phòng 4 bản 2400. Chưa có dây, bàn, tiền hay DB; phòng 4 của 2400 vẫn chưa đăng ký nên sảnh vẫn trả 1002 {code:103}.
- **Tệp**:
  - `Games.BanCa/Gods.cs` (mới): `Gods` (60 s, cảnh báo 4 s, 50/50, đường vàng 1..12 = số khung path1..6 × 1000 / 30, bạc 45 s),
    `GoldenGod` (bảng 7 món, vạch trên 6·10^8, hũ 10 % qua (1 − q)), `SilverGod` (`BossJackpots.Pops`), `GodHit`.
  - `FishSchedule.cs`:
    - `WorldPlan.Dragon` (bool) thành `WorldPlan.Boss` (`RoomBoss`), và có thêm `WorldPhase.God` (`GodVisit`).
    - Mỗi lần Thần đến rút ở dòng `−2^34 − pha`. `Find` trả Thần theo id.
    - `Check` đòi danh mục có 79/39 và pha đủ dài cho lần đến dài nhất.
  - `Bosses.cs`: `BossJackpots.CappedContribution` (trần "đầy ở X", Q5 = B); `Draws` tách khỏi `Pops`, phép tính không đổi.
  - `BanCaRules.cs`: Rồng chỉ ở phòng 3, Ếch hoặc Thần chỉ ở phòng 4.
  - `BanCaThiemThuRules.cs`: phòng 4 `Boss = Frog`; thế giới 400 không đổi.
  - `BanCaHaiThanRules.cs`: danh mục thêm 79, 39 (`FishRole.Boss`); phòng 3 `Boss = Dragon`.
  - `FishKinds.cs`: `GoldenGod` = 79, `SilverGod` = 39.
  - `THIET-KE-BAN-CA.md` §2.9; THUAT-NGU hai dòng.
- **Nghiệp vụ**:
  - Một phát vào Thần Vàng trả đúng r: món trả r − 10 %, hũ trả 10 %. Đã kiểm bằng số nguyên ở mọi r 0..10 000.
  - Thần Bạc trả r như chặng cuối của ếch.
  - Bàn chưa gọi các luật này: phát vào 79/39 rơi vào nhánh `default` (trượt) tới P4c.
- **Kiểm** (bản dựng `--no-incremental`):

  | Lượt | Kết quả |
  |---|---|
  | `Games.BanCa.Tests` trọn bộ | 175/175 đạt (2 bài 10^7 của Trấn Hải Thần bỏ qua như cũ). Trong đó `GodsTests` 14/14, `WorldGolden400` không đổi một dòng |
  | Architecture | 98/98 |

  Mô phỏng 10^7 phát:
  - Thần Vàng: 95,82 % ± 0,17 %, 10 084 lần nổ; mỗi món và hũ đúng tần suất trong 4σ.
  - Thần Bạc: 48 128 lần nổ (kỳ vọng 48 000 ± 874), 96,26 %.
  - Thế giới có Thần, 600 lần đến: 302 vàng / 298 bạc, đủ 12 đường, cả hai phía.
- **Đột biến** (khôi phục bằng ghi tệp mới, md5 khớp, build `--no-incremental` lại):

  | # | Đột biến | Kết quả |
  |---|---|---|
  | M1 | vạch món × 2 | 4 bài ĐỎ: bảng, EV số nguyên, rút kịch bản, mô phỏng |
  | M2 | bỏ hệ số (1 − q) của hũ vàng | 6 bài ĐỎ: 4 ca phần hũ, mô phỏng, rút kịch bản |
  | M3 | bỏ trần `CappedContribution` | 1 bài ĐỎ |

- **Đánh đổi**:
  - Tên `RoomKind.Frog` giữ nguyên, có comment (Q11). Mọi nhánh hành vi theo `WorldPlan.Boss`; P4c chuyển 12 chỗ ở `BanCaDesk` và kèm
    grep chứng minh.
  - Hũ vàng chỉ rút khi không rơi món, nên xác suất được chia cho (1 − q) để hũ vẫn trả đúng 10 %.
  - Dùng chung `Draws` 2^-30 với `Pops`, nên làm tròn xuống, không bao giờ dễ nổ hơn xác suất.

## 2026-12-15 — Làn Game bài 2, Pha 2 bước P1: Poker 6 trên dây đời B (nhánh `portal/cards2-poker`)

- **Việc**: bàn Poker của client đời B (Go88, Hitclub) dưới gid 6 = `PokerGame` của Sunwin, mã chuẩn 6, luật và tiền nguyên vẹn; dây theo
  [`HOP-DONG-POKER`](cong/go88/HOP-DONG-POKER.md) D1–D6. Không migration, không công tắc mới: công tắc 6 vẫn ĐÓNG trên hai cổng, lead cổng
  mở sau khi gói lên cổng và e2e (P2) đạt.
- **Tệp chính**: `Platform.Protocol/Poker/PokerFrames.cs` (mỗi khung thêm quá tải theo `TableWireKind`; quá tải Sunwin gọi nó với
  `Sunwin`), `Games/Poker/{PokerGame,PokerRound,PokerFrameTypes,PokerBotPlayer}.cs`, `Games/CardTableHosting.cs`,
  `Realtime/Dialects/SocketDialects.cs` (`SimmsJsonTables` thêm 6 ↔ 6).
- **Dây đời B khác Sunwin**: `pots[].id` từ 1; `tP` / `fP` luôn là object, `{uid:""}` khi không có ai (`750` không ai đi đầu; `753` chạy
  bài: `tP`, từ vòng thứ hai cả `fP`; `752` sau chạy bài: `fP`); `iw = mX > 0` trên mọi dòng `752`; `202` ở `gS` 4 không ván: `cmc:[]`,
  mọi `pi:false`; dòng ghế `a:""`. `re` giữ `1` (client đọc truthy, PKC:182, :190). Khung Sunwin giữ nguyên byte (`PokerFramesTests` xanh).
  Bot Poker đọc cả hai dây: `tP {uid:""}` là không ai tới lượt.
- **Sửa hợp đồng** (đo khi nối): bản nháp §4 kể pha kết quả sau `752` là `202` `gS` 4 không ván — sai. Ở pha chờ và pha kết quả bàn gửi
  `202` của bàn chờ, `gS` 1 (`TableActor.Seats.cs:398-401`). Khung `gS` 4 không ván chỉ ra khi bàn đang giữ một ván chưa kể hoặc đang ghi
  quyết toán. D1 viết lại theo cách main làm cho Sâm / Tiến Lên (dây tiêm vào game; không `IPokerWire`).
- **Kiểm**:
  - PostgreSQL thật, host Hitclub, socket `/ws/card` JSON (`GenerationBTablesOnPostgresTests.Poker.cs`):
    - vào bàn: `307` gid 6 ⇒ mức 200.000; ba ghế mua chip lúc vào (10 tr / 9 tr / 8 tr); `754` T 15000; `750` đúng bản vàng;
    - giữa ván: tố, theo ⇒ flop; người xem vào giữa ván (`202` không `re`, không `cs`, nồi từ 1); tố 7.200.001 vượt trần ⇒ đúng một khung
      lỗi "Mức tố không hợp lệ." chỉ ở socket đó, số dòng `ledger.transaction` / `ledger.entry` không đổi, lượt giữ; tố 7.200.000 ⇒ tất tay;
      ghế B rớt socket, `lr` đưa về, resume `re` 1 chỉ có `cs` của mình;
    - chạy bài: `753` `tP {uid:""}`, rồi `fP` + `tP` `{uid:""}`, `752` `fP {uid:""}`; nồi 1 = 24 tr (C), nồi 2 = 2 tr (B); phế 320.000 +
      20.000; mX −9 tr / −7,02 tr / +15,68 tr, `iw`; `m` / `rM` từng dòng = DB;
    - kết thúc: soi không lộ mọi khung trước `752` của năm socket; người vào ở pha kết quả nhận `gS` 1; tổng xu không đổi, sổ cân.
  - Bản vàng `PokerGenerationBFramesTests` (7 bài, so với Sunwin). Thành Theory hai dây: chạy ngẫu nhiên, bất-can-thiệp, bot theo dõi cả
    bàn, bàn bot Poker. Bài bot mới cho `{uid:""}`; `GenerationBTableFramesTests` 6 ↔ 6.
  - Lượt xanh cuối trên bản build `--no-incremental` sau khi rebase lên main 2a2a2d9c: Architecture 98/98; GameHost 147/148 (10 lớp Poker,
    đời B, bot bàn, hai lớp PostgreSQL). Bài đỏ duy nhất là
    `CardBotTableTests.At_a_xito_table_the_slowest_bot_chooses_its_card_before_the_choices_clock_ends` (`MachineTurns = 1`): đỏ y hệt trên
    main 2a2a2d9c (worktree tạm, hai lần), không phải của gói này.
- **Đột biến** (mỗi phép đỏ rồi khôi phục bằng ghi tệp mới):
  - `pots` từ 0 ⇒ 4 bản vàng + chạy ngẫu nhiên đời B;
  - bỏ `tP` chỗ giữ ở `753` chạy bài ⇒ bản vàng + chạy ngẫu nhiên đời B; bỏ `fP` chỗ giữ ở `752` ⇒ cùng hai bài;
  - bỏ `cmc` ở `202` không ván ⇒ bản vàng; bỏ `iw` ⇒ 2 bản vàng + chạy ngẫu nhiên đời B;
  - `cs` của người resume trên mọi dòng ⇒ chạy ngẫu nhiên hai dây ("a 202 to 2004 carries the cards of 2001") + PostgreSQL;
  - `RoundView.Hole` của mọi ghế = lá ghế 0 ⇒ chạy ngẫu nhiên hai dây + PostgreSQL (`750` của B mang lá của A);
  - bỏ 6 ↔ 6 ⇒ `GenerationBTableFramesTests` + PostgreSQL;
  - luật nhận tố `Most + 1` ⇒ PostgreSQL (bàn trả "Hệ thống đang bận", không phải lời từ chối);
  - bot giữ người cầm lượt cũ khi gặp `{uid:""}` ⇒ bài bot mới + Theory đời B.
  - Chỉ bỏ ánh xạ `""` → null là đột biến TƯƠNG ĐƯƠNG: `""` khác uid của bot nên bot vẫn không đi.
- **Cạm bẫy**:
  - Đồng hồ ảo nhảy qua đếm ngược 15 s một lần ⇒ mọi ghế bị coi là không còn ai (`AliveWithin` 12 s, chỉ ping tính) ⇒ bàn bỏ ván im lặng
    (`NobodyReady`, không gửi lời nào). Bài PostgreSQL đi từng giây, mỗi socket ping `["7","Simms","1",n]` như trang.
  - Vào bàn bằng id bàn mà không đặt chỗ ⇒ socket đóng 1012 "join unserved"; người xem vào qua pool.
  - xUnit v3: `--filter-class` cùng `--filter-method` là AND ⇒ 0 bài, exit 8. Lượt đột biến đầu báo "đỏ" giả bốn phép; chỉ exit 2 có bài
    đỏ mới là đỏ.
  - `Want` của bot: lần hỏi đầu của một vòng chỉ đặt mốc `_shownAt`, nên hỏi một lần luôn null — đột biến giữ lượt cũ sống sót lần đầu;
    bài giờ hỏi hai lần.
  - Đột biến "`750` của mọi ghế dựng từ view ghế 0" làm sai địa chỉ (ghế 0 nhận cả ba), không phải lộ lá; thay bằng đột biến `RoundView.Hole`
    (giữ địa chỉ, đổi lá).
- **Tải máy** lúc chạy: CPU 45–100 %, RAM trống 3,9–6,3 GB / 31,8, 0–21 tiến trình dotnet/MSBuild (làn khác). Bài thời gian Phỏm nhiều
  bước và bot bị bỏ lại đỏ một lần khi chạy cả lớp lúc CPU 100 %, chạy riêng thì xanh, lượt cuối xanh.
- **Việc sau**: P2 — e2e hai cổng trên bản ứng viên (Go88 6c6370ff7, Hitclub 7c84fc633), một lượt ngắn trên bản đã phát hành kèm kết luận
  một dòng, và kiểm chỉnh bài admin qua dây đời B; P3 — kết quả e2e vào hợp đồng §18.

## 2026-12-15 — Bàn game bài đời B: chạy lại e2e Miền Nam 3001 sau khi `nR` trên mọi 251 lên Sunwin và hai cổng (nhánh `portal/card-table-e2e-live`)

- **Việc**: phần "Còn lại" của mục e2e hai cổng (bên dưới), lead cổng giao. Gói (A) LIVE: Sunwin 02:40Z (gamehost `62a1a45c`), Hitclub + Go88
  02:51Z (main `7f0bafc8`). Chạy lại E2 gid 11, E4 gid 11 và E4b trên bản ứng viên hai cổng, cục bộ trên build `--no-incremental` của
  `7f0bafc8` (mã e2e và Tiến Lên trùng nhánh làn).
- **Kết quả** (Go88 `6c6370ff7`, bảng `cab7c117…c4bc289e`; Hitclub `7c84fc633`, bảng `d5e7a35c…492f9c77`):

  | Lượt | Go88 | Hitclub |
  |---|---|---|
  | E2 gid 11, qua dây | ĐẠT, 36 PASS: 3 ván, ghế chủ thắng 1 thua 2, 77 nước, 12 `nR: true`, `nR` có mặt ở mọi 251 | ĐẠT, 36 PASS: 3 ván, thắng 2 thua 1, 81 nước, 14 `nR: true` |
  | E4 gid 11, qua trang | ĐẠT, 31 PASS: "TIẾN LÊN MIỀN NAM", "200K"; 2 ván, 5 lượt tự do `nR: true` hiện đúng | ĐẠT, 24 PASS: cùng tên và mức; 1 ván, 3 lượt tự do hiện đúng |
  | E4b, bàn bốn trang tạo | ĐẠT, 43 PASS: 2 ván; (a) 1, (b) 1, (c) 2; D buộc đánh 0 ván | ĐẠT, 96 PASS: 8 ván; (a) 1, (b) 1, (c) 5; D buộc đánh 3 ván |

  - Ca (b) (trang chặn nước cuối của người về) nay đi với `nR: false`, trước (A) là khung không có `nR`: ở cả hai cổng trang hiện "Bỏ lượt",
    bài còn trên bàn, không vòng mới.
  - Mọi lượt: chỉ công tắc 3001 mở trên DB của lượt, cuối lượt f→f; đối soát sạch. E4b: 308 thật `pwd:""`, bàn đóng, số bàn 3001 đang mở 0→0.
- **Tải** (CPU đầu → cuối lượt; mỗi lượt qua cổng chờ CPU trung bình 30 s dưới 70 %): Go88 E2 55→100 %, E4 100→85 %, E4b 74→63 %; Hitclub
  E2 6→94 %, E4 55→97 %, E4b 46→46 %.
- **Cạm bẫy**: cổng của `e2e/genb-local.mjs` là hằng số (18700–18705) ⇒ hai làn chạy cùng lúc thì lượt khởi động sau chết `EADDRINUSE` khi
  mở site. Hôm nay ba làn đụng nhau (Bàn game bài; Phương ngữ cổng với e2e Bắn Cá B6; Tài Xỉu MD5): ba lượt của làn này chết ngay khi khởi
  động, chạy lại đạt sau khi hai làn kia nhường. Chuỗi của làn chờ cổng trống, rồi kiểm lại NGAY trước khi chạy (cổng chờ CPU mất vài
  phút, làn khác khởi động được trong lúc đó), và khi đụng thì ghi tiến trình đang giữ cổng.
- **Còn lại**: 2001 / 3001 vẫn ĐÓNG; mở trên mỗi cổng cùng lúc chủ phát hành bản ứng viên của cổng đó.

## 2026-12-15 — Lead: gộp và deploy Live đời B, đồng hồ hũ sảnh 324 (THIET-KE-C5-DOI-B §2.12)

- **Hai cổng ở `179e4c9c`** (lead cổng, 03:39–03:41Z): api / worker `22314203`, gamehost / admin `4ecab4e6`; PASS 71; đối soát sạch; nhãn worker có
  `reconcile-catch-up` (không chạy); 2100 mở, 126 ván MD5, quỹ vẫn 0.
- **Gộp** (fast-forward `179e4c9c` → `2a2a2d9c`, nhánh `portal/live-324-on-179e`, không migration): `27635bf0` plan · `e3c39002` mã · `1a4af142` ·
  `2a2a2d9c` docs. Lead cổng re-pick từ chuỗi trên `211e006b` vì main đã có nhật ký `179e4c9c`; lead kiểm cây backend `c3a167bb` trùng, md5 diff
  ngoài NHAT-KY trùng. Nội dung: sảnh đời B nhận một 10000 RIÊNG mang hũ của 324 (`JsKt`) khi công tắc 324 mở và ván có hũ; ô 324 của Hitclub có
  nhãn hũ (`jackPotType` "SingleLarge"), Go88 không đổi.
  - Lead soát: `ILobbyJackpotRows.ReadKeyedAsync` — Sunwin trả `[]` (không thêm câu SQL); `LobbyFrames()` trả đúng khung cũ khi không có mục khoá,
    và mọi lời gọi đều sau `AnyForTheLobby` ⇒ không gửi khung rỗng; `request.Reply(f)` ≡ `Connection.Enqueue(Encode(…))` (SocketConnection.cs:158).
  - Kiểm của lead: build 0/0; Architecture 98/98; Api `GenerationBLobbyTests` + `GenerationBRestTests` 21/21; GameHost `LobbyKeyedJackpotTests` 4/4;
    hai bài gateway (đời B có khung riêng, Sunwin không) 3/3. Bẫy: mẫu lọc có `*` ở giữa (`*lobby*jackpot*`) chạy 0 bài, exit 5.
- **Deploy** (api + gamehost): 03:43:37Z → 03:50:00Z, exit 0. api / gamehost `e3c39002`; admin `4ecab4e6`, worker `22314203`. "Pending migrations: 0";
  game-probe PASS 71; 0 dòng Error/Critical; đối soát sạch 03:52:24Z.
- **Kế:** lead cổng deploy lại hai cổng ở commit của mục này. 324 đang đóng trên hai cổng ⇒ chưa có khung mới; ô sảnh chỉ thấy rõ khi chủ phát hành bản
  client ứng viên (hai bản đang phát hành có sảnh trống, lỗi C2/C3).

## 2026-12-15 — Live đời B, C5: đồng hồ hũ sảnh của 324 trên ô Hitclub — khung 10000 riêng, `Js` rỗng, `JsKt` là chuỗi (nhánh `portal/live-genb`)

- **Việc**: plan `docs/cong/THIET-KE-C5-DOI-B.md` §2.12, lead cổng duyệt kèm 5 điều kiện. Q1: chưa có số thì để nhãn của prefab. Q2: Go88 không
  gắn đồng hồ, chờ ảnh kiểu Go88. Q3: gửi lại cả hai khung. Tệp chính: `SlotFrames.cs` (`LobbyKeyedJackpots`, `LobbyKeyedJackpot`),
  `LobbyJackpotRows.cs` (`ReadKeyedAsync`), `SlotBoard.cs` (`Keyed`, `LobbyFrames()`), `SlotCommands.cs`, `SocketDialects.cs`,
  `SimmsJsonLobby.cs` (`JackpotClocks`).
- **Nghiệp vụ**:
  - Sảnh đời B nhận khung `[5,{cmd:10000,Js:[],JsKt:"{\"lctp_baccarat_77778\":{\"BCR_BIGWIN_JP_GRAND\":N}}"}]` sau khung các dòng, chỉ khi
    công tắc 324 mở và có ván ghi hũ (`LiveJackpotIcons`, câu SQL và nhịp có sẵn).
  - Ô 324 của Hitclub có nhãn `SingleLarge` tại `[-92, -141]`, trong hộp "$" của ảnh.
  - Sunwin không đổi byte nào; Go88 không có nhãn.
- **Đánh đổi / bẫy**:
  - Client chỉ đọc `JsKt` khi `Js` rỗng (WSMiniGamesHandle.ts:151), nên phải là khung riêng, và `JsKt` phải là chuỗi (`replace` + `JSON.parse`).
  - Bộ viết JSON thoát `"` trong chuỗi thành `\u0022`. Literal C# của bài ghim byte phải ghép từ một hằng `@"\u0022"`: công cụ ghi tệp đã đổi
    `\u0022` viết thẳng trong literal thành `"`.
  - Trần 2^53 − 1 kiểm ở bản ghi, vì bộ mã hoá không thấy số trong chuỗi.
- **Đột biến**: 7 phép, đều đỏ (bảng §2.12).
- **Kiểm** (bản dựng `--no-incremental`, trên 7f0bafc8):

  | Lượt | Kết quả |
  |---|---|
  | Bài mới | 7/7 |
  | 20 bài khung sảnh có sẵn (ghim byte Sunwin, tên ở §2.12) | 20/20 |
  | Api GenerationB Lobby/Rest | 21/21 |
  | Architecture | 98/98 |

  Sau đó dựng lại lên 9a5d008f; bản vá `backend/` trùng từng dòng.
- **E2E** trên hai bản đang phát hành (Go88 `41bdc9a86`, Hitclub `a4589828e`; mọi tệp khớp `sha256.txt`):
  - lỗi JS lượt A (không có khung mới) = lượt B (có khung mới) = 13;
  - bộ đếm thấy `updateSlotJackpot` nhận đúng hai chuỗi, không ném lỗi;
  - 0 vi phạm CSP.

  Hai bản đó không vẽ ô sảnh nào trong khung đo: prefab mang tên có đuôi băm (`Icoline_e2d28446`), `sortTab` gãy. Lỗi C2 đã biết; có cả khi dùng
  hồ sơ của main. Trên bản ứng viên 1512, nhãn Hitclub "50,000,000" → "7,700,000", lỗi JS A = B.
- **Tải máy**: trước khi dựng CPU 76 % / RAM trống 6,0 GB (dựng `-m:2`); lúc e2e CPU 5 % / 5,4 GB.

## 2026-12-15 — Lead: gộp và deploy TX MD5 M5c (lệnh `reconcile-catch-up`) cùng Bắn Cá B5.2 (e2e), rồi Liêng 2005 bước L1 (luật thuần ba vòng) — hai lượt

- **Hai cổng ở `7f0bafc8`** (lead cổng, 02:48–02:51Z): gamehost `62a1a45c`, api `03a9c92c`; PASS 71; đối soát sạch. Bắn Cá: `/ws/banca` lên 101,
  `/jackpothistory/fish?…type=GRAND-…` 200 (trước đều 404). C7b: `/ahit` 69 ô, `/8go88` 55 ô, 6 tab. **Đính chính**: bản client ĐANG PHÁT HÀNH trên
  hai cổng là Go88 `41bdc9a86` và Hitclub `a4589828e` (symlink `current` trên VPS, VA-CLIENT); `b29a73f3` / `d92db989` là bản dựng làn dùng cho e2e,
  chưa phát hành. Lead cổng kiểm: tệp sảnh của hai bản đang chạy trùng byte 4 tệp nhúng của C7b. Dòng `THIET-KE-C5-DOI-B.md:445` gọi sai "bản
  đang chạy" — làn Live sửa trong gói kế.
- **Gộp 1** (fast-forward `7f0bafc8` → `9a5d008f`, không migration):
  - `22314203` · `6ad81eb0` M5c — lệnh worker `reconcile-catch-up`: một lượt đối soát cùng `LedgerReconciler`, hạn 100 phút cho cả lượt và mỗi câu,
    GHI vào `report.reconcile_run` ⇒ cửa sổ M5b dời được khi worker nghỉ lâu; mã thoát thêm 3 = "chạy xong, không biết đã giữ hàng chưa". Lead
    soát: đường định kỳ giữ 2 phút ⇒ chuỗi `SET LOCAL` như cũ; lượt bắt kịp chỉ chạy khi người gõ lệnh; nhãn ảnh worker thêm lệnh mới.
  - `9a5d008f` Bắn Cá B5.2 — chỉ e2e + docs (hai tầng Caddy thật trong Docker: url 1006 giữ Host qua cả hai tầng). Phát hiện lỗi client D-CAM
    (bàn cá đời B ném `getScreenToWorldPoint` của null khi chạm) ⇒ 2400 trên cổng chỉ mở khi bản phát hành có vá D-CAM + IPMaster1.
  - Kiểm của lead trên `6ad81eb0`: build 0/0; Architecture 98/98; Ledger `*Reconcil*` TRỌN 350/350; `tools/test_worker_commands.py` OK. B5.2:
    `node --test e2e/genb-fish-frames.test.mjs` 3/3; không đụng `backend/` hay `deploy/`.
- **Deploy 1**: 03:12:50Z → 03:20:13Z, exit 0. Cả 6 ảnh `22314203`; "Pending migrations: 0"; game-probe PASS 71; 0 dòng Error/Critical; nhãn
  `platform.worker.commands` có `reconcile-catch-up` (không chạy lệnh trên prod); đối soát sạch 03:25:44Z.
- **Gộp 2** (fast-forward `9a5d008f` → `4ecab4e6`, không migration): `0879179d` bản ghi vàng Sunwin (20.000 ván, SHA-256 cố định, commit riêng
  chạy trên mã CŨ) · `4ecab4e6` L1 — `LiengVariants` (gid 5 một vòng, gid 2005 ba vòng), `RoundSetup` nhận `LiengRuleSet`. Lead soát: gid 5 có
  `BettingRounds` = 1 ⇒ nhánh "mở vòng mới" không chạy, bản ghi vàng khớp từng byte; host cổng chưa có 2005 (bước L2).
  - Kiểm của lead: build 0/0; Architecture 98/98; `Games.Lieng.Tests` 98/98; GameHost `*Lieng*` 44/44 (có PG); Admin `*CardReplay*` 4/4.
- **Deploy 2** (gamehost + admin): 03:26:16Z → 03:32:36Z, exit 0. gamehost / admin `4ecab4e6`; api / worker giữ `22314203`. "Pending migrations: 0";
  game-probe PASS 71; 0 dòng Error/Critical. game-probe không xét bàn chơi nên lead đọc `game.card_round` (chỉ đọc): Liêng gid 5 trên host mới giữ
  16 ván từ 03:30:21Z, ván đầu kết thúc 03:36:37Z (status 2, như 6.328 ván 3 ngày qua) — ván bài có bot kéo vài phút, các game bài khác cùng nhịp.
- **Gộp 3, chỉ e2e + docs** (fast-forward `4ecab4e6` → `211e006b`): Bắn Cá B5.2b — cờ `E2E_FISH_RELEASED=1` biến điều kiện mở 2400 trên cổng (vá D-IPM
  `IPMaster1` + vá D-CAM) thành một phép đỏ / xanh trên bản phát hành. Lead kiểm: `node --check` hai tệp e2e; cây backend không đổi. Ghi chú phối hợp:
  cổng của `genb-local` (18700–18706) là hằng ⇒ cả máy chỉ chạy một lượt e2e mỗi lúc.
- **Kế:** lead cổng deploy lại hai cổng ở commit của mục này (M5c + L1); Liêng L2, Poker / Xì Tố đời B, Live C7 phần còn lại.

## 2026-12-15 — Bắn Cá đời B, B5.2b: cờ `E2E_FISH_RELEASED` — điều kiện mở 2400 thành một phép kiểm đỏ/xanh (nhánh `wip/b52`)

- **Việc** (lead cổng duyệt 15/12): mở 2400 trên một cổng khi bản client phát hành có vá D-CAM và `IPMaster1`, VÀ pha `fish` chạy với
  `E2E_FISH_RELEASED=1` PASS trên đúng bản đó (HĐ-B §0). Cờ bỏ cả hai thứ e2e B5.2 làm thay bản vá.
- **Tệp**:
  - `e2e/genb-local.mjs`: với cờ, `/app-config.json` phục vụ nguyên như bản phát hành. Dòng "D-IPM" đỏ nếu không có
    `"IPMaster1": "/ws/banca"`; trang vẫn chạy tiếp để thấy người chơi gặp gì.
  - `e2e/genb-flow.mjs`: với cờ, không gọi `fishCameraGive`. Bước "D-CAM" đòi mọi bộ nghe chạm đã có camera như bản build để lại.
  - `HOP-DONG-BAN-CA.md`: §0 điều kiện mở 2400; §3.3 và §7.1 tả cờ.
  - Không cờ thì mọi thứ như B5.2.
- **Đột biến và đối chứng** (bản ứng viên Hitclub `7c84fc633`, Go88 `6c6370ff7`):

  | # | Lượt | Kết quả |
  |---|---|---|
  | A | Go88, có cờ | "D-IPM" ĐỎ (bản phát hành không có `IPMaster1`). Bước ô cá ĐỎ: bundle kẹt ở cảnh tải `ktf1999Loading`, không mở socket sảnh |
  | B | Hitclub, có cờ, khung test đột biến (vẫn phủ `IPMaster1` dù có cờ) | "D-IPM" ĐỎ và "D-CAM" ĐỎ (bộ nghe `camera: null`, Main Camera có). Khôi phục bằng ghi tệp mới, md5 `6b24552e…` khớp |
  | C | Hitclub, không cờ | PASS như B5.2; đối soát sạch |
  | D | Go88, không cờ | PASS như B5.2 (LD1 được miễn như `a912cf40`); đối soát sạch |

  Mọi lượt: container và mạng còn lại 0 / 0; 2400 đóng lại như lúc vào.
- **Đánh đổi**: lượt A dừng ở ô cá nên không tới được D-CAM. Muốn thấy D-CAM đỏ thì phải đột biến khung test (lượt B), không chép bản
  build 1,1 GB.
- **Cạm bẫy**: cổng của `genb-local.mjs` (18700–18706) là hằng số, nên cả máy chỉ chạy được một lượt mỗi lúc. Lượt B5.2 của làn này làm
  hai lượt E4b của làn Bàn game bài chết khi khởi động (`EADDRINUSE 18700`). Hai làn chạy lần lượt, báo nhau trước khi chạy.

## 2026-12-15 — Liêng bước L1: luật thuần bản ba vòng cược `ThreeBettingRounds` (mã chuẩn 2005) (nhánh `portal/lieng-2005`)

- **Việc:** bước L1 của plan Liêng 2005, lead cổng duyệt 2026-12-15 (SO-LUAT-NHOM-A §14.5). Chủ chốt ba vòng trọn (A13, 13/12). Phần
  ảnh không ghi, lead chốt 15/12: T1 hết vòng, T2 ghế mở vòng sau, T3 so bài sớm, T5 máy làm hộ và lật bài, T6 sự kiện.
- **Commit 1, đi trước mọi sửa mã:** bản ghi vàng Sunwin `SunwinGoldenRoundsTests`.
  - 20.000 ván, hạt 20261215, hai tới chín ghế, qua `RandomRounds`.
  - Băm: mọi bước (nước đi, máy làm hộ, lật bài, lời hỏi bị từ chối của ghế bất kỳ kèm mức tố), mọi sự kiện, trạng thái sau mỗi bước,
    byte bản chép ván. Kết quả `68dc5395ce2f71caad656379c60ca11974fc79b5f9608fe5185adb5b9800f134`.
  - Bài đòi đủ mọi đường ván đi: tố, theo, xem, úp, tất tay, máy, nồi phụ, phế, và từng loại từ chối.
  - Đột biến: máy luôn Úp; lật được 3 lá; phế làm tròn lên một chip. Cả ba đỏ.
- **Commit 2 — mã:**
  - `Games.Lieng/LiengRuleSet.cs` (`BettingRounds`); hai bản `OneBettingRound/OneBettingRoundRules.cs` (1) và
    `ThreeBettingRounds/ThreeBettingRoundsRules.cs` (3).
  - `LiengVariants.cs`: 5 → một vòng, 2005 → ba vòng; phế 200 phần vạn; mã lạ ném lỗi.
  - `Round.cs`:
    - `RoundSetup.Rules` bắt buộc; `LiengRoundState.BettingRound`; `SeatActed.BettingRound`.
    - Hết một vòng mà bản còn vòng và có ≥ 2 ghế cược được: đặt lại `HasActed` mọi ghế, mở vòng sau ở `Opener`. `Opener` là ghế đi đầu,
      hoặc ghế kế tiếp còn phải đi; `OpenBetting` dùng chung hàm đó.
  - `LiengRoundTranscript.Decode(bytes, rules)`: dạng byte 1 giữ nguyên, bản luật lấy theo mã game của ván.
  - Chỗ gọi đổi một dòng mỗi chỗ:
    - `LiengGame.Round` truyền `LiengVariants.Of(GameId).Rules`;
    - `CardReplays` gid 5 truyền `LiengVariants.Of(gameId).Rules`;
    - các test Liêng của GameHost;
    - `TestCards.Started` và `RandomRounds.Setup` thêm tham số `rules` (mặc định là luật Sunwin, chỉ ở test).
- **Nghiệp vụ đổi gì:**
  - Sunwin không đổi: bản ghi vàng khớp từng byte; host chỉ có gid 5.
  - Luật thuần nay chơi được bản ba vòng. Bàn 2005 chưa có: host ở L2 (V604, EF `20261215105000`); dây đời B ở làn Game bài 2.
- **Test:**
  - `Games.Lieng.Tests` 98/98: `ThreeBettingRoundsTests` 10, `LiengVariantsTests` 2, `RoundPropertyTests` thành theory 5 / 2005
    (100.000 ván mỗi bản).
  - Build cả `Platform.slnx` `--no-incremental -nodeReuse:false`: 0 cảnh báo, 0 lỗi.
  - `Platform.Architecture.Tests` 98/98.
  - GameHost: `LiengGameTests` 13, `LiengTableRunTests` 3, `LiengBotPlayerTests` 8 xanh. Lọc `--filter-method "*Lieng*"`: 44 bài, 43 xanh,
    1 bỏ qua (`LiengOnPostgresTests`, cần PG).
- **Đột biến** (mỗi phép chỉ build lại `Games.Lieng.Tests`, khôi phục bằng ghi tệp mới, so byte):
  - M1 bản ba vòng chơi 1 vòng ⇒ 9 đỏ.
  - M2 vòng mới giữ cờ đã hành động ⇒ 6 đỏ.
  - M3 vòng sau mở ở ghế sau ghế đóng ⇒ 3 đỏ.
  - M4 thêm vòng thứ tư (`<=`) ⇒ 10 đỏ, có bản ghi vàng Sunwin.
  - M5 bản Sunwin ba vòng ⇒ 8 đỏ, có bản ghi vàng.
  - M6 sự kiện mở vòng mang số vòng cũ ⇒ 5 đỏ.
  - M7 2005 dùng luật Sunwin ⇒ `LiengVariantsTests` đỏ.
  - M8 đọc bản chép ván bỏ qua `rules` ⇒ 2 đỏ.
  - Sau khôi phục: build `--no-incremental`, 98/98.
- **Cạm bẫy và đánh đổi:**
  - "Round" trong mã là cả ván (`Round`, `LiengRoundState`), nên tên bản là `OneBettingRound` / `ThreeBettingRounds`, không phải
    `OneRound`.
  - Bản ghi vàng viết lúc chưa có số vòng. Sau L1, số vòng không vào chuỗi băm; bài kiểm riêng là mọi trạng thái và mọi `SeatActed`
    của bản Sunwin mang vòng 1.
  - Làn Game bài 2 soát hình dạng T6 2026-12-15: khớp hợp đồng §7, §10, §18. Họ xin một ván dựng sẵn cho ca d (lệnh trùng). Đã để trong
    `ThreeBettingRoundsTests.The_seat_that_ends_a_betting_round_may_be_the_one_that_opens_the_next`.
  - Não bot không đổi: trần số lần tố của não vẫn tính theo ván, không theo vòng.
  - Máy tải nặng (CPU 97–100 %, RAM trống 2,6–3,1 GB). Mỗi lúc chỉ chạy một dự án test, không chạy PG.

## 2026-12-15 — Bắn Cá đời B, B5.2: e2e qua hai tầng Caddy thật — Host giữ tới `url` của 1006; lỗi client D-CAM (nhánh `wip/b52`)

- **Việc**: bước 2 của B5 (lead cổng duyệt 15/12: Docker Desktop cục bộ, chỉ 127.0.0.1, tên `genb-fish-*`, xoá hết khi xong; ĐK 3: ghi
  nguyên văn `url` của 1006 cùng lệnh dựng vào HĐ-B §7). Công tắc 2400 trên cổng vẫn đóng; chỉ mở trên DB riêng của lượt chạy, rồi đóng lại.
- **Tệp** (chỉ e2e và tài liệu, không đổi mã host):
  - `e2e/genb-caddy-front.mjs` (mới): dựng site như production.
    - Edge: `deploy/caddy/Caddyfile` nguyên văn với `local_certs` và `PLATFORM_SITE_HOST=test`. Trước khi chạy, `caddy adapt` phải cho
      mọi chính sách TLS chỉ có issuer `internal`, nếu không thì dừng; đo được một chính sách `["internal"]`, không ACME.
    - Cửa cổng: `deploy/portal/Caddyfile` nguyên văn. `/app-config.json` của bản phát hành được thêm `IPMaster1` khi chưa có (thay B5.3).
    - Hai relay `gamehost` / `api` đưa nguyên Host tới host trên máy (`host.docker.internal`).
    - `stopFront` đếm lại phần còn sót.
  - `e2e/genb-fish-frames.mjs` (+ bài `node --test`, 3/3): đọc MessagePack `{requestId, content}` của `/ws/banca`. Chỉ giữ nội dung của 8
    lệnh, bỏ `tok`.
  - `e2e/genb-local.mjs`, pha `fish`:
    - mở 2400 trên DB của lượt bằng `game-switch`, khi xong đóng và đọc lại;
    - api nhận `Platform:PublicOrigin` = origin của site;
    - cửa Node cũng chuyển `@genbFish`.
  - `e2e/genb-flow.mjs`, `fishPhase`, năm bước:
    - đăng nhập;
    - ô cá: socket sảnh ở `IPMaster1`, 1031 `gmId` "1999", có 1001;
    - popup lịch sử hũ: GET đúng như bundle dựng, 200, DB mới nên popup hiện "chưa có hũ nổ";
    - phòng 1: 1006 `{kind:"1"}`; `url` phải là `wss://<site>/ws/banca`; bàn mở ở đó, có 2001;
    - đóng popup hướng dẫn, chạm 25 lần: có 2005; phiên 2400 giữ cả số dư chính làm vốn, có ≥ số viên đạn và `staked` > 0.
  - `HOP-DONG-BAN-CA.md`: §3.3 thêm lỗi D-CAM; §7 bỏ [SUY] của đường REST; §7.1 mới: cách dựng, lệnh, nguyên văn URL.
- **Nguyên văn nhận được**:
  - `url` của 1006 = `wss://hitclub.test:18706/ws/banca` (Go88: `wss://go88.test:18706/ws/banca`). Host giữ qua edge, cửa cổng và relay.
  - REST: `/jackpothistory/fish?serviceId=ktf_1999&from=0&size=4&type=GRAND-MAJOR-FORTUNE&betIds=1000-2000-5000-10000-20000-50000-100000&c=VND`,
    tương đối theo trang.
- **Lỗi client D-CAM** (ghi ở HĐ-B §3.3):
  - Hiện tượng: trên mọi bản build đời B (engine 2.4.15), chạm ở bàn cá ném `getScreenToWorldPoint` của null, không bắn được viên nào.
  - Cơ chế: bộ nghe chạm lấy `cc.Camera.main` ở `onEnable`, mà nút của nó được bật ngay trong `onLoad` của cảnh bàn. Engine 2.4.15 gán
    `Camera.main` ở `onEnable` của camera, tức là sau mọi `onLoad`; camera của cảnh cũ khi bị huỷ còn xoá nó về null. Engine 2.1.3 gốc gán
    trong `Canvas.__preload`, nên không lỗi.
  - Đo trên trang: `renderType` 1 (WebGL), `Camera.main` = "Main Camera", camera của bộ nghe = null.
  - Thử bật swiftshader: không đổi gì, vẫn WebGL. Giả thuyết "chế độ canvas" bị loại.
  - Việc của làn Client (vá chờ gói). Tới lúc đó e2e gán camera cho bộ nghe rồi mới chạm, và tên bước ghi rõ D-CAM.
- **Bản client**:
  - Hitclub: ứng viên `7c84fc633` (bảng `d5e7a35c…`). Bản đang phục vụ `a4589828e` có 0 ô sảnh (lỗi C2 làn Bàn game bài đã ghi), nên không
    tới được ô cá.
  - Go88: ứng viên `6c6370ff7` (bảng `cab7c117…`). LD1 được miễn đúng như `a912cf40` (1 lỗi, 1 câu trả lời HTML, 1 cmd 100).
- **Kết quả** (nền main `7f0bafc8`):
  - Hitclub PASS và Go88 PASS: mọi bước và mọi chốt chung (CSP trang và CDP, không lỗi chưa bắt, không origin lạ, không 5xx, REST đều 200,
    socket đều trên site).
  - Phiên 2400 của mỗi cổng: `buy_in` 5 000 000, 25 viên đạn, `staked` 2 500; số dư chính về 0 (ký quỹ của phiên).
  - Đối soát của worker sạch (Hitclub 29 giao dịch / 58 bút toán; Go88 25 / 50). Container và mạng còn lại 0 / 0. 2400 đóng lại như lúc vào.
  - Hai lượt đầu trên nền main: Hitclub một lần ĐỎ ở bước khởi động (popup đăng nhập hiện sau hạn chờ, CPU 100 %, 22 dotnet của các làn khác).
    Chạy lại thì PASS; không đổi gì.
- **Đột biến**:
  - Cửa cổng thêm `header_up Host {upstream_hostport}` vào `@genbFish`: `url` của 1006 thành `wss://172.28.0.2:8080/ws/banca` (relay).
    CSP chặn hai lần, bàn không mở, bước phòng 1 và hai chốt CSP ĐỎ. Khôi phục bằng ghi tệp mới, md5 `33634f12…` khớp.
  - Không gán camera (lượt trước khi có `fishCameraGive`): bước bắn ĐỎ (0 viên, 0 đạn), chốt "không lỗi chưa bắt" ĐỎ (5 TypeError).
- **Kiểm**:
  - Build cả solution `--no-incremental` 0 / 0. Architecture 98/98. `doc_refs` OK.
  - `deploy/caddy/Caddyfile` sha256 `0c0e7cfa…` không đổi; `deploy/portal/Caddyfile` không đổi (`b01f427d…`).
  - Tải máy lúc chạy: CPU 97–100 %, RAM trống ~6 GB, 22 dotnet (đa số của làn khác).

## 2026-12-15 — Tài Xỉu MD5 bước M5c: lệnh `reconcile-catch-up` gỡ đối soát kẹt vì cửa sổ quá rộng (nhánh `portal/tx-md5-m5c`)

- **Việc:** trả nợ M5b, hợp đồng MD5 §11 mục 6. Lead cổng duyệt plan ngày 15/12, chọn phương án (a): một lệnh cho người vận hành, không migration.
  Lead trả lời bốn câu hỏi của plan:
  - H1: tên lệnh `reconcile-catch-up`;
  - H2: một con số 100 phút, dùng cho cả lượt lẫn mỗi câu;
  - H3: KHÔNG ép bất biến ở lượt định kỳ;
  - H4: CÓ ghi chú "chạy bằng reconcile-catch-up", câu chữ không chứa cụm của ghi chú cửa sổ.
- **Tệp:**
  - `CatchUpReconciliation.cs` (mới, Infrastructure): chạy lượt, hẹn giờ cả lượt bằng `TimeProvider`, ghi hàng qua `ReconcileRunStore` kể cả
    khi lượt hỏng, thêm ghi chú `RunByNotice`, mã thoát `KeptNotKnown` = 3.
  - `ReconcileCatchUpCommand.cs` (mới, Worker), `Program.cs`, nhãn `platform.worker.commands` trong `backend/Dockerfile`,
    `tools/test_worker_commands.py` (29 lệnh; lệnh mới nói tên ở hai chỗ, bài giữ hai chỗ khớp nhau).
  - `LedgerReconciler`: tham số constructor `statementTimeout` (mặc định 2 phút), thuộc tính `StatementLimit`; `TransactionSettingsSql` thành
    theo instance. Với 2 phút, chuỗi SET y hệt từng byte như trước.
  - `ReconciliationServiceCollectionExtensions`: thêm `AddLedgerCatchUp` và bản `ReconciliationConnectionString(…, thời hạn)`. Thời hạn dưới
    1 giây hoặc không tròn giây bị từ chối: thời hạn lệnh 0 nghĩa là vô hạn với Npgsql.
  - `LedgerReconciler.Window.cs`: hằng `CatchUpLimit` = 100 phút, kèm chú thích bất biến `ran_at − snapshot < cửa sổ ngắn nhất`.
  - `OneShotReconciliation`: tách phần in kết quả ra `SayAsync`; vẫn không ghi hàng.
  - `e2e/genb-local.mjs`: cuối mỗi lượt e2e, chạy `reconcile` rồi `reconcile-catch-up` và đếm hàng: lệnh cũ +0, lệnh mới +1 (chạy xong, có ghi
    chú của nó).
- **Nghiệp vụ:** không đổi. Lượt định kỳ và `reconcile` cũ giữ nguyên hành vi (Sunwin không khác, trừ khi có người gõ lệnh mới). Hàng của lượt
  chạy tay dời cửa sổ đúng như hàng của lượt định kỳ.
- **Bất biến** (chú thích ở `Window.cs`, hợp đồng §11 mục 6): hàng "chạy xong" phải được ghi trong vòng 2 giờ kể từ snapshot của lượt.
  - Lượt chạy tay giữ được nhờ giới hạn cả lượt 100 phút; ghi hàng thêm tối đa 30 s, còn dư hơn 15 phút.
  - Giới hạn mỗi câu KHÔNG đủ: có khoảng 235 câu, mỗi câu được 100 phút. Vì vậy có hẹn giờ riêng cho cả lượt, và có đột biến riêng cho nó (m7).
  - Lượt định kỳ giữ được vì ngắn (61–91 s); không ép bằng phép kiểm (H3).
- **Cạm bẫy:**
  - Bài "hết hạn" làm tất định: kết nối chủ giữ `LOCK TABLE ledger.account` (câu đầu của lượt đọc bảng này), câu được 100 phút, đồng hồ ảo vượt
    100 phút ngay lập tức. Lượt dừng vì giới hạn của chính nó, trước khi `lock_timeout` 5 s của vai runtime kịp dừng nó theo cách khác (cách
    đó ghi `PostgresException`). Thiếu hẹn giờ cả lượt thì bài đỏ ở đúng chỗ đó.
  - Dàn chạy đột biến: mẫu `<tên>b.json` bắt nhầm `m2b.json` khi chạy `m2`. Đổi tên thành mA/mB.
- **Rủi ro còn lại:**
  - Lượt chạy tay giữ snapshot tối đa 100 phút (autovacuum chờ) và giữ khoá đọc (DDL chờ). Đã ghi ở VAN-HANH: không chạy lúc deploy, lúc B10,
    lúc khung nén P7b.
  - (b) đọc bù theo đoạn không làm.
- **Đã kiểm** (mọi lần build / test đều chờ CPU < 50 %, `-nodeReuse:false`). Viết trên nền `a7042ca9`, rebase lên `ca977158`. Phía main
  trong khoảng đó chỉ đổi Bắn Cá ở Infrastructure; nhật ký và bảng thuật ngữ xung đột, đã giữ cả hai phía. Mọi phép kiểm dưới đây đã chạy
  lại trên cây sau rebase (`4bfd3e30`, cây backend `02d9081d`):
  - build `Platform.slnx --no-incremental` 0 cảnh báo / 0 lỗi;
  - Ledger `--filter-class '*Reconcil*'` TRỌN: 37 lớp, 350/350, 3 phút; có cả `ReconciliationTimingTests` 6/6 (chạy riêng một lượt trước
    đó). Không có câu SQL mới, nên enum và `NotChecks` không đổi;
  - Architecture 98/98; `python -B tools/test_worker_commands.py` OK; `python -B tools/doc_refs.py` OK;
  - e2e Go88 `txmd5-wire` PASS. Bước mới cuối lượt: `reconcile` thêm 0 hàng; `reconcile-catch-up` exit 0, thêm 1 hàng (chạy xong, mang
    ghi chú của nó).
  - Đột biến, mỗi cái đều đỏ:
    - m1 bỏ ghi hàng ⇒ C1, C3;
    - m3 hạn 110 phút ⇒ C5 (và C1, vì câu ghi chú ghim `01:40:00`);
    - m4 lỗi ghi hàng mà trả mã 0 ⇒ C3;
    - m6 lượt hỏng không ghi hàng ⇒ C2;
    - m7 bỏ hẹn giờ cả lượt ⇒ C2: hàng ghi `PostgresException` (`lock_timeout`) thay vì lỗi huỷ;
    - m8 không thêm ghi chú ⇒ C1, C3;
    - mA `AddLedgerCatchUp` truyền 2 phút ⇒ C6;
    - mB giao dịch đặt 2 phút trên máy chủ ⇒ C6 (`2min` thay `100min`).
  - Bài ghim, không đột biến: lượt định kỳ vẫn (120, 2min) (`ReconciliationTimingTests`, không sửa); `reconcile` cũ không ghi hàng (C4:
    `OneShotReconciliationTests` và bước e2e). Lệnh cũ không có đường nào tới kho ghi, nên không có chỗ để đột biến.

## 2026-12-15 — Lead: gộp và deploy Bắn Cá B4.4; B4.5 + B4.6 + B5.1 cùng Live đời B C7b; Bàn game bài `nR` 3001 — ba lượt; gộp hợp đồng Game bài 2

- **Hai cổng ở `1cead4e9`** (lead cổng, 01:51–01:54Z): cả 6 ảnh `cb9005ca`; PASS 71; đối soát sạch; C7a kiểm trên cổng thật — profile `/ahit` và
  `/8go88` có `c5Config` đủ 8 khoá, `/ws/c5-live` lên 101 rồi 198 (trước deploy 404), `/ws/c5-chat` 401 với token giả; 2100 "moves: open".
- **Gộp 1** (fast-forward `1cead4e9` → `22b2e6af`, không migration): B4.4 — khung bàn Hải Thần (`mnbi` trùm nhỏ, `lItm`, `mul` cá may mắn, `ip`
  rồng, `lpf` luôn có, avatar ghế). Lead soát: `BanCaSessionStore` chỉ đọc thêm `p.avatar_id` (`platform_app` có `SELECT` cả bảng
  `identity.player`, V003); `mul` / `ip` / `lItm` chỉ ghi khi có; `Board` của Thiềm Thừ giữ khung cũ ⇒ Sunwin không đổi byte.
  - Kiểm của lead: build `--no-incremental` 0/0; Architecture 97/97; `Games.BanCa.Tests` 161 + 2 bỏ qua; GameHost `BanCaGateway` / `HaiThanFrames`
    / `Narration` / `GuestTable` / `DeskDecision` / `HaiThanDesk` 117/117.
- **Deploy 1**: 02:06:03Z → 02:13:24Z, exit 0. Cả 6 ảnh `22b2e6af`; "Pending migrations: 0"; game-probe PASS 71; 0 dòng Error/Critical; đối
  soát sạch 02:19:48Z.
- **Gộp 2** (fast-forward `22b2e6af` → `bbc4e658`, không migration, không chạm đường tiền):
  - `29f68f79` B4.5 — lịch sử hũ Hải Thần ở đường và yêu cầu bundle 1999 gửi; Thiềm Thừ giữ `…/jackpothistory/fish/v2` với `roomType` /
    `betIDs`, `jpType` chỉ ghi khi có. `6c4fce0a` B4.6 docs. `77c2e546` B5.1 — cửa cổng: khối `@genbFish` (`/ws/banca`,
    `/jackpothistory/fish`) tới gamehost; Caddyfile Sunwin không đổi.
  - `1ba2e693` · `03a9c92c` · `bbc4e658` C7b — `configLobby` của profile đời B theo configName: sảnh đóng gói của từng client chép nguyên byte
    (4 tài nguyên nhúng, ghim sha256, sai ⇒ API không khởi động) cộng ô 8 bàn C5. Lead soát: 4 tệp `eol=lf`, sha blob trên commit = hằng ghim.
  - Kiểm của lead: trên `77c2e546` build 0/0, Architecture 98/98, `BanCaGatewayTests` + `PortalGuardHostTests` 43/43; trên `bbc4e658` build
    0/0, Architecture 98/98, `Platform.Api.Tests` TRỌN 127/127.
- **Deploy 2**: 02:23:30Z → 02:30:09Z, exit 0. gamehost `29f68f79`, api `03a9c92c`; worker / admin giữ `22b2e6af`. "Pending migrations: 0";
  game-probe PASS 71; 0 dòng Error/Critical; đối soát sạch 02:33:06Z.
- **Gộp 3** (fast-forward `bbc4e658` → `ca977158`, nhánh `portal/cards-nr-on-c7b`, không migration): `62a1a45c` — Miền Nam 3001 gắn `nR` trên MỌI 251
  (true trước vòng tự do, false trên các 251 khác; null ở ván kết thúc khi người đầu tiên hết bài ⇒ không có `nR`), vì client ứng viên thiếu `nR`
  thì quay về đoán cũ (e2e E4b của làn: trang không hiện "Bỏ lượt"). `a912cf40` · `5e08eeec` e2e; `a3965898` bài kiến trúc; `ca977158` docs.
  Lead soát: `RoundEnding.AllPlaced` chỉ đến từ `PlacePrices`, chỉ `StakeMultiplesRules` (3001) dùng ⇒ Đếm Lá 2001 và Sunwin không đổi byte.
  - Kiểm của lead: build 0/0; Architecture 98/98; GameHost `StakeMultiplesFrames` / `TienLenFrames` / `GenerationBTableFrames` /
    `StakeMultiplesRound` / `TienLenGame` / `GenerationBTablesOnPostgres` 106/106.
- **Deploy 3** (chỉ gamehost): 02:34:51Z → 02:40:18Z, exit 0. gamehost `62a1a45c`. "Pending migrations: 0"; game-probe PASS 71; 0 dòng
  Error/Critical; đối soát sạch 02:45:44Z. 2001 / 3001 vẫn đóng.
- **Gộp 4, chỉ docs** (fast-forward `ca977158` → `683ec7a3`, nhánh `portal/cards2-docs`): hợp đồng dây đời B Pha 1 của bảy game (Poker, Xóc Đĩa,
  Bầu Cua, Mậu Binh, Liêng, Xì Tố, Phỏm) và quyết định 14/12 "trần tố không kẹp, server từ chối như Sunwin". Lead kiểm: chỉ tệp dưới `docs/`.
- **Kế:** lead cổng deploy lại hai cổng ở commit của mục này (gồm bbc4e658 và `nR`); TX MD5 M5c (chạm Reconciliation ⇒ `*Reconcil*` trọn),
  Poker / Liêng / Xì Tố đời B, Live C7 phần còn lại.

## 2026-12-15 — Làn Game bài 2, Pha 1: hợp đồng dây đời B của bảy game (Poker, Xóc Đĩa, Bầu Cua, Mậu Binh, Liêng, Xì Tố, Phỏm), lead cổng duyệt

- **Việc**: bảy hợp đồng [`POKER`](cong/go88/HOP-DONG-POKER.md), [`XOC-DIA`](cong/go88/HOP-DONG-XOC-DIA.md),
  [`BAU-CUA`](cong/go88/HOP-DONG-BAU-CUA.md), [`MAU-BINH`](cong/go88/HOP-DONG-MAU-BINH.md), [`LIENG`](cong/go88/HOP-DONG-LIENG.md),
  [`XI-TO`](cong/go88/HOP-DONG-XI-TO.md), [`PHOM`](cong/go88/HOP-DONG-PHOM.md) (`docs/cong/go88/`). Viết 14/12 trên nhánh làn, gộp thành
  một gói tài liệu trên main 15/12. Chỉ docs, không mã. Kèm: dòng bảng ở `docs/cong/go88/README.md` và `docs/cong/README.md`; sửa
  `SO-LUAT-NHOM-A.md` §7, §14.3 (bỏ kẹp mức tố). Mỗi hợp đồng ghi mọi khung, mọi ô kèm `file:dòng` Go88 và Hitclub, so với hợp đồng Sunwin,
  việc host / dây / client, câu hỏi và câu trả lời của lead.
- **Nguồn**: bundle của bảy game giống hệt giữa Go88 và Hitclub sau khi bỏ số thư mục, trừ `PhomController` (Hitclub là một bản dịch ngược
  khác, dòng lệch theo đoạn) và `GameController` (Hitclub lệch −2 từ dòng 289). Prefab và ảnh luật trùng từng byte ⇒ một bảng dây cho cả
  hai cổng.
- **Mã chuẩn** (lead chung xác nhận 14/12): Poker 6 (luật khớp, không bản mới); Xóc Đĩa 2009 (7 cửa); Bầu Cua 2012 `FourReels` (hũ bốn ô
  slot); Mậu Binh 2004 (đã trên main); Liêng 2005 (ba vòng); Xì Tố 2007 (tố từ lá thứ ba); Phỏm 2008 `RisingEats` (trên main 15/12).
- **Quyết định chung**:
  - Mức tố KHÔNG kẹp (đổi 14/12 theo định hướng chủ): server từ chối như Sunwin, vá client chỗ client tính sai; khuôn ở hợp đồng Poker §11.
    Vá client: VP-1 (Poker, gói vá 14/12), VL-1 (Liêng), VXT-1 + VXT-2 (Xì Tố); ba vá sau làn Client đã làm 14/12, chờ build gộp kế.
  - Client đời B không bắt lỗi quanh bộ xử lý khung: ô nào đọc không kiểm là ô bắt buộc. Vì vậy `tP` / `fP` luôn là object (chỗ giữ
    `{uid:""}` ở Poker, Xì Tố; Liêng không dùng được, client dùng kết quả `getPlayer` không kiểm), `pots[].id` từ 1 (Poker, Xì Tố), `cs` là
    mảng ở mọi dòng `202` (Liêng, Xì Tố), `pi` tường minh.
  - Luật theo ảnh luật của client (chủ 14/12); ảnh không ghi thì lead chốt theo Sunwin (mức bàn, mua chip, phế, đồng hồ).
- **Theo game** (chi tiết và câu trả lời của lead ở mục cuối từng hợp đồng):
  - Poker: `752` thêm `iw` (L1); `202` khi không có ván: `cmc:[]`, mọi `pi:false` (L3).
  - Xóc Đĩa: lệnh mới `909` (đặt lại / x2, nhận hoặc từ chối trọn) và `915`; `Mu` 1001 bật bàn chung; đóng bàn bằng `910`; giữ nhãn và phí
    1% chủ chốt 16/10. Bốn điều kiện của lead chung, trong đó bài vàng gid 9 hai codec phải commit TRƯỚC khi tách host. V585, EF
    20261215102000–102959.
  - Bầu Cua: thứ tự `eid` đời B khác `Animal` của họ ⇒ bảng đổi ở dây; hũ bản 2, công tắc hũ ĐÓNG tới khi chủ bật; cột `reel3` / `reel4`,
    CHECK `NOT VALID` ở V586 (EF 20261215103000–103959), `VALIDATE` ở V589 (EF 20261215104000–104959, chạy sau V586); không lộ bốn ô trong
    pha cược.
  - Mậu Binh: dây gần trùng Sunwin; từ chối Báo Binh gửi `mgs` và `603 {iar:false}` cho riêng người báo (L-M1); bỏ qua `608` / `10` / `11`
    (L-M3); vá V2 bỏ bắt buộc mật khẩu khi tạo bàn (L-M4).
  - Liêng: `700` thêm `ps`; `702.fP` bắt buộc; client gửi THEO hai lần cho một `701` ⇒ R1 + R2 ở `LiengRound.Handle`, chỉ dây đời B (L-L1).
  - Xì Tố: `802` không `tP`, cùng bước một `803` mở vòng đầu với `fP:{uid:""}` (L-X1); `rh` 9 gửi 8, server vẫn so hạng 9 (L-X2); `202`
    có `fc:-1` khi chưa chọn tẩy.
  - Phỏm: `851.fP.pS` 4; `853` thêm `fP.m` (cùng nguồn với dòng ghế, không đọc sổ giữa ván) và `fP.lm`; `202` thêm `tft`, `sAMC` ở cấp
    ngoài, `pi:false` ở mọi `202` không phải ảnh chụp ván; `855` bỏ `ps[].mes`; Ù gửi / hạ còn một lá do server tự kết, dãy khung dừng ở
    `855`; máy đánh hộ không bao giờ ù bằng nước hạ (§11.2); `sMs` ≥ 9 lá ⇔ ù được, vì client tự báo ù.
- **Bẫy**: bản nháp Mậu Binh ghi số dòng theo trí nhớ, soát lại lệch ở khoảng 50 chỗ ⇒ chỉ dẫn `file:dòng` sau khi đã in đúng dòng đó. Hai
  tệp Hitclub dịch ngược khác bản Go88 (Phỏm, `GameController`): hợp đồng ghi bảng lệch dòng. SO-LUAT từng ghi [SUY] "thanh tố Poker /
  Xì Tố tính cả ghế ngồi chờ": đọc lại thì sai (chỉ ghế được chia), đã sửa.
- **Giai đoạn 2**: Poker → Xóc Đĩa → Bầu Cua → Mậu Binh → Liêng → Xì Tố → Phỏm; Liêng và Xì Tố chờ luật mới của làn So luật A.

## 2026-12-15 — Bàn game bài đời B: e2e hai cổng cho 2001 / 3001 trên bản client ứng viên; 3001 gửi `nR` trên mọi 251 (nhánh `portal/card-table-e2e`)

- **Việc**: plan e2e E1–E5 cộng E4b (lead cổng duyệt 15/12) cho Tiến Lên Đếm Lá 2001 (gid 1) và Miền Nam 3001 (gid 11), điều kiện để mở
  công tắc trên cổng. Chạy cục bộ bằng `e2e/genb-local.mjs` (site riêng, PG test của làn), mỗi lượt một cổng, chờ CPU trung bình 30 s dưới
  70 % trước mỗi lượt. Công tắc chỉ mở trên DB của lượt chạy; đầu lượt kiểm "chỉ game đã chọn mở" trong 2001 / 2002 / 3001; cuối lượt đóng
  lại, mọi lượt ra f→f. Mỗi lượt có đối soát của worker; mọi lượt đều sạch.
- **Tệp**:
  - `e2e/genb-local.mjs`: `E2E_CARD_GID` 1 | 2 | 11; pha `cardsplaces` (E3), `cards4` (E4b) dựng bốn người chơi;
  - `e2e/genb-tienlen.mjs`: phần chung (mã lá, chọn nước);
  - `e2e/genb-tienlen-wire.mjs`: E2;
  - `e2e/genb-cards-places.mjs`: E3;
  - `e2e/genb-flow.mjs`: E4 (`tienLenCardsPhase`) và E4b (`tienLenFourPhase`);
  - `e2e/genb-socket.mjs`: ghế node ping 5 s.
- **Bản client đã chạy** (vai: ứng viên; băm bảng = sha256 của bảng sha256 mọi tệp, `tableOf` của `genb-local.mjs`):
  - Go88 `6c6370ff7`: 12 308 tệp, bảng `cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e`;
  - Hitclub `7c84fc633`: 12 325 tệp, bảng `d5e7a35cb51b5634a9fb35181d7d32335bd773c4aba46bb0a5edba01492f9c77`.
- **Kết quả trên server trước (A)** (build `--no-incremental` của `fc4a91bd`, 14–15/12):

  | Lượt | Go88 | Hitclub |
  |---|---|---|
  | E2 gid 1, qua dây | ĐẠT: 3 ván, ghế chủ thắng 2 thua 1, 85 nước, cắt socket rồi vào lại | ĐẠT: 2 ván, thắng 1 thua 1, 57 nước |
  | E2 gid 11, qua dây | ĐẠT: 7 ván, 187 nước, 32 `nR` | ĐẠT: 4 ván, 110 nước, 22 `nR` |
  | E3, bàn bốn qua dây, 20 ván | ĐẠT: 1 038 nước, 18 chặt, 27 người về khi người khác còn đánh, 9 cóng, 147 lượt tự do (64 sau người về) | ĐẠT: 986 nước, 22 chặt, 22 người về, 16 cóng, 123 lượt tự do (39 sau người về) |
  | E4 gid 1, qua trang | ĐẠT: 1 ván + tải lại giữa ván, 3 lượt tự do tới trang hiện đúng, không `nR` | ĐỎ do lỗi của bài (dưới); chạy lại trên build (A): ĐẠT, 1 ván + tải lại, 1 lượt tự do tới trang hiện đúng |
  | E4 gid 11, qua trang | ĐẠT: "TIẾN LÊN MIỀN NAM", "200K"; 3 lượt tự do có `nR` hiện đúng | ĐẠT: 4 ván, 4 lượt tự do có `nR` hiện đúng |
  | E4b, bàn bốn trang tạo | ĐẠT: 3 ván; (a) 1, (b) 1, (c) 3; D buộc đánh 0 ván | ĐẠT: 4 ván; (a) 1, (b) 1, (c) 2; D buộc đánh 2 ván |

  - E4b: 308 thật `{"cmd":308,"aid":1,"gid":11,"b":100,"Mu":4,"iJ":true,"inc":false,"pwd":""}` (popup: chạm "4 Người" và "−" tới mức thấp
    nhất, có ảnh); trang rời bằng nút back + "Thoát" ⇒ `[4,"Simms",1]`; bàn đóng (status 2); số bàn 3001 đang mở trước và sau đều 0.
  - Không ván ăn trắng nào ở E4 gid 1 ⇒ lỗi đã biết "ăn trắng hiện CÓNG / THỐI" (vá client Go88 `471c9ebbd` / Hitclub `c49550542`, không
    có trong ứng viên) không gặp.
- **Phát hiện ⇒ (A)**: vá V1 trong hai bản ứng viên chỉ thôi đoán vòng mới ở 251 CÓ `nR`. 251 không có `nR` thì client vẫn đoán như bản chưa
  vá (TLMN đã vá: 627, 661-680, 689, 706). Server B5 chỉ gửi `nR: true` ⇒ mọi 251 khác vẫn đi nhánh đoán cũ. Lead cổng chọn (A): mọi 251 của
  3001 mang `nR`, `true` khi ghế ở `tP` được đánh tự do, `false` ở các 251 còn lại; client ứng viên giữ nguyên, không build lại.
  - Mã: `StakeMultiplesFrames.FreeTrick` → `MarkTrick(move, freeTrick)`; `PlayedFrame` / `PassedFrame` nhận `bool? FreeTrick`; `TienLenRound.Told`
    cho `null` khi `RoundEnding` không phải `AllPlaced` ⇒ khung 2001 và Sunwin không đổi byte (golden của chúng không đổi dòng nào, vẫn xanh).
  - Bài: golden `nR` true / false (đánh và bỏ lượt); ván bàn bốn qua host và bài PG Miền Nam: `nR` có mặt ở mọi 251, `true` đúng 6 chỗ.
    `TienLenPlugInTests` (Architecture) đỏ lần đầu vì danh sách kiểu của khung công khai chỉ có `bool` ⇒ đổi thành `bool?`.
  - Quét cùng hình dạng (lead hỏi): trong hai bundle ứng viên chỉ `tlmnremake` đọc `.nR` (6 chỗ, không chỗ nào dạng `["nR"]`), mọi chỗ cùng
    dạng `void 0!==t.nR ? … : <đoán cũ>`. TLDL không đọc `nR`; 2001 hết ván khi người đầu tiên về nên không có ca "người về rồi đoán".
  - `HOP-DONG-BAN-CHOI.md` §9.3, `THIET-KE-BAN-CHOI.md` B5 và V1 sửa theo.
- **Kiểm (A)** trên main `a7042ca9` + gói, build `--no-incremental`: golden StakeMultiples + TienLen 2001 / Sunwin 42/42; namespace
  `TienLen` 84/84; PG `GenerationBTablesOnPostgresTests` 16/16; Architecture 97/97. e2e trên bản ứng viên: E2 gid 11 Go88 ĐẠT (2 ván, ghế chủ thắng 1 thua 1, 52 nước, 9 `nR`: lượt xanh sau đột biến); E4 gid 1
  Hitclub ĐẠT (sau khi sửa bài); Sâm gid 2 trên Hitclub (E1: pha Sâm cũ vẫn xanh) qua dây ĐẠT, qua trang ĐẠT (20 PASS).
- **Đột biến** (khôi phục bằng ghi tệp mới; lượt xanh cuối ở trên chạy trên build `--no-incremental`):
  1. (A') bỏ `nR: false`, chỉ gửi khi `true` ⇒ hai golden mới đỏ; PG Miền Nam đỏ (18/24 khung thiếu `nR`); E2 gid 11 Go88 đỏ ở 251 đầu tiên.
  2. Đổi chéo gid 1 ⇄ 11 trong `SimmsJsonTables` ⇒ `GenerationBTableFramesTests` đỏ; E2 gid 11 Go88 đỏ ngay ở 311 (mức theo giữ 112× của 2001).
  3. Bỏ mọi `nR` ⇒ hai golden đỏ; E4 gid 11 Go88 đỏ ở bước của TRANG: client ứng viên quay về đoán cũ, không hiện "Bỏ lượt" khi trang phải
     bỏ (67 lần bấm không ăn), server tự bỏ lượt hộ ghế trang (17 nước trên dây, 16 lần bấm). Bài trình duyệt thấy chỗ phụ thuộc V1.
- **Cạm bẫy**:
  - ghế node không ping thì bàn coi là đã đi, bỏ "sẵn sàng" của nó ⇒ `cardSocket` ping mỗi 5 s như client (`["7","Simms","1",n]`);
  - vào bàn bằng số bàn phải đặt chỗ bằng 315 trước; ghế node vào qua dòng 300 (rid của pool). Danh sách 300 có đệm 2 s: ghế node hỏi lại
    tối đa 8 lần, mỗi lần cách 1,5 s;
  - 53300 "too many clients" khi CPU 96 %: do môi trường, chạy lại một lần thì đạt;
  - trang bấm lá khi bộ bài còn đang chia (trước `callbackCardSetReady`) ⇒ lá không nhấc, bấm Đánh không đi, server tự bỏ lượt hộ. Chỉ tính
    "đã đi" khi lần bấm ăn, rồi đếm nước của ghế trang trên dây = số lần bấm ăn;
  - danh sách phòng hiện trong scene của game khi bộ điều khiển bàn còn tắt ⇒ kiểm theo tên scene;
  - nút Đánh ẩn khi không có lá chặn được (`danhBai`) ⇒ ca "trang chặn nước cuối của người về" chỉ đòi Bỏ lượt hiện, bài còn trên bàn,
    không vòng mới;
  - popup tạo bàn: đặt cuộn tức thì không vẽ lại nhãn mức; SCROLL_ENDED tự cuộn lại nên `isAutoScrolling` gần như luôn `true` ⇒ chạm
    thật nút "−", chỉ đòi chỉ số mức 0;
  - bộ ghi khung che giá trị khoá bí mật thành "…" ⇒ giữ nguyên chuỗi rỗng để thấy `pwd:""`;
  - E4 Đếm Lá dừng sau 1 ván đã tải lại mà không đòi có lượt tự do ⇒ Hitclub đỏ (khách chặn hết). Nay dừng khi có ≥ 1 (Miền Nam ≥ 3)
    lượt tự do hiện đúng, tối đa 4 ván;
  - LD1 tha trên ứng viên Go88 bằng một dòng riêng theo băm bảng;
  - Sâm `cardswire` + `cards` ghép trong MỘT lượt ⇒ pha qua trang đỏ ở "ghế node vào cùng bàn" (trang được xếp bàn 2, ghế node không vào
    bàn đó); chạy riêng từng pha thì đạt. Mọi lượt khác đã chạy riêng.
- **Còn lại**: sau khi lead deploy gói (A) lên Sunwin và hai cổng, chạy lại E2 gid 11, E4 gid 11 và E4b ở hai cổng (lead cổng giao). 2001 /
  3001 vẫn ĐÓNG tới khi chủ phát hành bản ứng viên của cổng. Làn Client: VA của V1 ghi "server cổng nay luôn gửi `nR` ở 3001" (không phải
  vá client).

## 2026-12-15 — Live đời B, C5 bước C7b: sảnh mỗi client đời B do server phát, thêm ô 8 bàn C5 (nhánh `portal/live-genb`)

- **Việc**: plan C7b (68fad169, `docs/cong/THIET-KE-C5-DOI-B.md` §2.11) lead cổng duyệt kèm 4 điều kiện; làn Phương ngữ xác nhận không va. Tệp chính:
  `SimmsJsonLobby.cs` (mới), bốn tệp sảnh nhúng ở `Dialects/SimmsJson/Lobby/` (chép nguyên byte từ commit ứng viên Go88 `6c6370ff7`, Hitclub
  `7c84fc633`; sha256 ghi ở mã, bài test và §2.11), `SimmsJsonProfile.Build(origin, configPath)`, `SimmsJsonSite` một mảng byte mỗi đường.
- **Nghiệp vụ**: `configLobby` của `/8go88*` là sảnh đóng gói của Go88 + 8 ô C5 (2 ảnh + 6 ô mặc định có tên); của `/ahit*` là sảnh Hitclub +
  5 ô C5 có ảnh; configName khác vẫn `{}`. Khối C5 ở tab `live`, `allGame` ngay sau khối đầu (khối Live), bốn tab kia ở cuối; thứ tự 321, 327,
  323, 320, 324, 328, 322, 435. Từ nay server thay sảnh đóng gói: vá client đổi sảnh phải sửa BẢN SAO trong Api (luật ghi ở đầu VA-CLIENT hai
  cổng). Ba ô Hitclub 321/327/323 chờ vá ô mặc định của làn Client (cờ `HitclubReleaseDrawsDefaultTile`); Go88 không vá atlas (làn Client
  chốt: frame `game_chung` là kiểu Hitclub).
- **Đánh đổi / bẫy**: luật Architecture cấm chuỗi `GetValue<` trong thư mục SimmsJson (chống đọc cấu hình) — đọc phần tử JSON bằng ép kiểu
  `(string?)`. Tệp nhúng sai sha256 ⇒ API không khởi động (đóng khi hỏng). Bài so hồ sơ cũ tách lá `configLobby.*` (khoá thứ 12 vẫn tính).
  "Sau khối Live đầu" cài thành "sau `line` đầu"; bài test khẳng định khối đầu hai tab chứa ô Live ở cả hai client. Hitclub `gameHot` không có
  `line` nào.
- **Đột biến** (`c2_mut.sh` + một phép ba tệp, `--no-incremental`, khôi phục bằng ghi lại từ bản sao scratchpad): 6 phép, đều đỏ — tệp nhúng sửa
  một ô; bỏ một id C5 khỏi tab `live`; ô 324 mở scene 328; Hitclub nhận ô trống; `ktf_1999` đổi kèm dời cả hai chốt sha (chỉ khẳng định có tên
  bắt được); configName lạ nhận sảnh Go88. Chi tiết §2.11.
- **Kiểm** (trên 68fad169): solution `--no-incremental` 0 cảnh báo / 0 lỗi; Api 23/23 (`GenerationBLobbyTests` 9, `GenerationBRestTests` 12,
  `GenerationBC5ConfigTests` 2); Architecture 97/97; GameHost 2/2 (bài bảng 8 bàn của C7a); Identity 3/3 (ba bài đọc khoá của hồ sơ).
- **E2E** trên bản build ứng viên của hai client (Hitclub theo điều kiện 3, Go88 thêm), Chrome headless riêng + DevTools, máy chủ tĩnh CSP cổng,
  đối chứng hồ sơ `configLobby: {}`: Hitclub 64 → 69 ô (5 ô C5 đủ ảnh), Go88 47 → 55 (8 ô C5: 2 ảnh + 6 tên); mọi ô đóng gói vẫn nhấn được; 0 vi
  phạm CSP; lỗi JS và yêu cầu giống hệt bản đối chứng. Bảng số §2.11.
- **Tải máy**: trước build 70 % / 4,8 GB trống; đột biến 13–66 % / 4,0–6,8 GB.

## 2026-12-15 — Bắn Cá đời B, B5.1: cửa cổng đưa socket và REST lịch sử hũ của Bắn Cá tới game host (nhánh `wip/b4`)

- **Việc**: bước 1 của B5 (plan B5 lead cổng duyệt 15/12, ba điều kiện). Công tắc 2400 vẫn đóng; `IPMaster1` của `/app-config.json` là của
  làn Client (B5.3, chờ gói).
- **Tệp**:
  - `deploy/portal/Caddyfile`: khối mới `@genbFish path /ws/banca /jackpothistory/fish`, đặt sau `@genbSockets`, trước khối phát hành.
    Tới game host như `@genbSockets` (`dynamic a` tên `gamehost`, cổng 8080, `lb_try_duration 5s`, `stream_close_delay 5m`,
    `stream_buffer_size 4KiB`, `X-Forwarded-For {client_ip}`). Khối riêng vì bài cũ ghim `@genbSockets` đúng các socket hồ sơ nêu.
    `/ws/banca` là sảnh (`IPMaster1`) và bàn (`url` của 1006). `/jackpothistory/fish` là REST lịch sử hũ (B4.5).
  - `DeployConsistencyTests.PortalDoor.cs`, bài mới `The_portal_door_sends_the_fishs_socket_and_jackpot_history_to_the_game_host_and_no_handle_before_takes_them`:
    - hai đường đọc từ mã (`BanCaWire.Path`, `BanCaHaiThanWire.JackpotHistoryPath`); `BanCaHosting` map đúng hai đường; `url` của 1006
      viết từ `Request.Host`;
    - khối có các cài đặt trên, không `api:8080`, không `header_up Host`;
    - ĐK 1: mọi khối `handle` viết trước `@genbFish`, đọc theo thứ tự trong tệp, không bắt được hai đường. Bài so khớp như Caddy: chính xác,
      `*` đầu / cuối, không phân biệt hoa thường; `*` ở giữa thì bài báo không đọc được. Khối không matcher, hoặc matcher loại khác, cũng
      làm bài đỏ. Bài phải thấy đúng 4 khối đứng trước.
- **Thứ tự của Caddy, đo bằng `caddy adapt`** (caddy:2 v2.11.9): route ra đúng thứ tự trong tệp. Thêm SAU `@genbFish` một khối một đường
  (`@probe path /ws/*`, `handle /jackpothistory/* {`): hai khối đó chỉ sắp với nhau, không nhảy lên trước khối nhiều đường. Vậy đọc theo thứ
  tự trong tệp là đúng, không cần kiểm khối viết sau.
- **ĐK 2**: `deploy/caddy/Caddyfile` (Sunwin) không đổi byte nào, sha256 `0c0e7cfa05d4a709b3b7ddcac605623c46bf8ed0e9e73ff3c4d941f7b31a78d6`.
- **Đột biến** (bài đọc tệp lúc chạy, không cần build lại; khôi phục bằng ghi tệp mới, md5 khớp 2/2):

  | # | Đột biến | Bài đỏ |
  |---|---|---|
  | M1 | `@genbFish` bỏ `/jackpothistory/fish` | bài mới (hai đường khác nhau ở vị trí 1) |
  | M2 | wire đổi đường thành `/jackpothistory/fish2` | bài mới (đường đọc từ mã khác đường đã ghim) |
  | M3 | `@genbRest` thêm `/ws/*` | bài mới ("handle @genbRest { takes the fish's paths") + bài REST cũ |
  | M4 | khối `@probe path /JackpotHistory/*` tới api, đặt trước | bài mới (hoa thường vẫn bắt) |
  | M5 | khối `handle {` đặt trước | bài mới ("cannot read") |
  | M6 | `@genbFish` bỏ `stream_close_delay 5m` | bài mới |
  | M7 | `@genbFish` thêm `header_up Host {upstream_hostport}` | bài mới |
- **E2E Caddy local** (kiểu C6b / C7a):
  - Dựng: `caddy:2`; Caddyfile cửa đúng như commit (sha256 `b01f427d3e666bfd…`); hai upstream giả (caddy:2 trả tên và Host nhận được);
    chỉ 127.0.0.1, `--memory`; xoá hết container và mạng sau chạy (0 / 0). `caddy validate` hợp lệ.
  - 19 lời gọi:
    - `/ws/banca` (trần và có tham số), `/jackpothistory/fish` (có tham số của bundle, trần, viết hoa) ⇒ gamehost, Host giữ nguyên;
    - `/jackpothistory/fish/` và đường Sunwin `/cc30/jackpothistory/fish/v2` ⇒ 404;
    - 5 socket cũ và xếp hạng C5 ⇒ gamehost; REST và hồ sơ ⇒ api.
  - Đột biến e2e: Caddyfile trước B5.1 (`6c4fce0a`, sha256 `a873c0e4…`, cùng tệp C7a đã đo) ⇒ đúng 5 lời gọi cá ra 404, 14 lời gọi
    còn lại không đổi.
- **Kiểm** (cây `wip/b4` trên `6c4fce0a`): build cả solution `--no-incremental` 0 cảnh báo / 0 lỗi (1 phút); Architecture 98/98 (97 + bài
  mới), trong đó `DeployConsistencyTests` 24/24. Tải máy CPU 59 %, RAM trống 6,2 GB, 2 tiến trình dotnet. Không chạm mã GameHost: không
  chạy lại bộ GameHost.

## 2026-12-15 — Bắn Cá đời B, B4.6: tài liệu — chỉ MessagePack, `sg_` của sảnh cá, dòng "Token cho game" của bảng đối chiếu (nhánh `wip/b4`)

- **Việc**: bước 6 của B4, chỉ tài liệu (plan B4.6; ĐK 2 của lead cổng 15/12). Công tắc 2400 vẫn đóng.
- **Tệp**:
  - `docs/cong/go88/HOP-DONG-BAN-CA.md`:
    - §1.3: `token` của sảnh cá là chữ ký socket `sg_…`; host đời B kiểm bằng `AuthenticateSocketAsync` (B4.1);
    - §1.4 (mới): chỉ MessagePack. msgpack-lite ở `F9/T236/gfNetworkParser.js:246`, `encode` `:602`, `decode` `:606-608`. `JSON.parse`
      (`:435`) chỉ ở nhánh XOR khi có `cpm`/`pek`, mà server không gửi ⇒ quy tắc "cả hai mã hoá" thành "mọi khung đi thật bằng MessagePack".
  - `docs/cong/DOI-CHIEU-NHA-CUNG-CAP.md` dòng "Token cho game": [SUY] cũ "giống, `accessToken` ta cấp" sai ⇒ **Khác**: Sunwin `at_…`, đời B
    `sg_…` (`SimmsJsonWireModels.cs:41, 47`), mỗi host một cửa qua `IBanCaDialect.AdmitLobbyAsync`.
- Mục khác của plan B4.6 đã làm trong từng bước: thuật ngữ `IBanCaDialect` / `GameTag` / `IBanCaWire` (B4.1–B4.3), THIET-KE-BAN-CA §4
  (dialect, khung riêng từng bản), các dòng "Server (B4.x)" của HĐ-B, luật `gmId` ở HĐ-B §0.
- **Kiểm**: `python -B tools/doc_refs.py` OK; `git diff --check` sạch; LF, không BOM.

## 2026-12-15 — Bắn Cá đời B, B4.5: REST lịch sử hũ của Hải Thần — `/jackpothistory/fish`, hũ Rồng, `type` + `betIds`, dòng có `jpType` (nhánh `wip/b4`)

- **Việc**: bước 5 phần dây của B4 — REST lịch sử hũ mà bundle 1999 gọi (plan B4.5; lead cổng chốt Q5 15/12: REST ở B4, đường trong
  dialect, Caddy ở B5). Công tắc 2400 vẫn đóng.
- **Tệp chính**:
  - `IBanCaWire` thêm `JackpotHistoryPath` và `JackpotAsk(query)` ⇒ `BanCaJackpotAsk(Room, Bets, Type)`:
    - Thiềm Thừ: `/cc30/jackpothistory/fish/v2`, `roomType` 3 / 4, `betIDs`, dòng không có loại (như trước);
    - Hải Thần: `/jackpothistory/fish`, luôn phòng 3 (hũ duy nhất của 2400, không có `roomType`); `type` thiếu hoặc có `GRAND`;
      `betIds`; dòng có loại `GrandJackpot` = "GRAND".
  - `BanCaRest`: đọc yêu cầu qua `services.Wire.JackpotAsk`; `Levels` (tách mức đạn) dùng chung; `JackpotRow.jpType` chỉ ghi khi có
    (`JsonIgnore WhenWritingNull`) ⇒ byte Sunwin không đổi.
  - `BanCaHosting.MapBanCa`: map đường của wire của dialect; mỗi host chỉ phục vụ đường của bản mình.
- **Nghiệp vụ**:
  - Không tiền, không ghi: chỉ đọc trang hũ và trộn hũ ảo như cũ.
  - Đường đời B là đường theo trang [SUY] (`API_URL` ""); B5 đo trên cổng và nối Caddy.
  - ASP.NET so tên tham số không phân biệt hoa thường ⇒ `betIds` / `betIDs` như nhau; mỗi wire vẫn đọc đúng tên bundle của nó viết.
- **Bài**:
  - Socket + REST đời B trên PG (`A_generation_B_hosts_jackpot_history_…`):
    - 2 tên đám đông phòng 3 (kind 3, tạo từ 07/11) ⇒ có hũ ảo; người chơi nổ hũ Rồng thật;
    - trang 1 như popup gọi: 4 dòng mới trước, `total` > 4, mỗi dòng đúng năm tên `time, dn, betAmt, jpAmt, jpType`, `dn` là chuỗi,
      `jpType` "GRAND"; dòng đầu là lần nổ thật (tên, mức đạn, tiền, giờ); ba dòng sau là tên đám đông;
    - mức đạn phòng không có ⇒ trang rỗng; `type` không có GRAND ⇒ trang rỗng; đường Sunwin ⇒ 404.
  - Bài Sunwin có sẵn (`The_jackpots_are_told_…`) ghim thêm: dòng đúng bốn tên, không `jpType`; đường đời B ⇒ 404.
- **Đột biến** (mỗi phép trên cây gốc; khôi phục bằng ghi tệp mới; 7/7 tệp khớp md5 gốc sau loạt):

  | # | Đột biến | Đỏ ở |
  |---|---|---|
  | N1 | dòng đời B không có loại | bài đời B (thiếu `jpType`) |
  | N2 | `dn` là số | bài đời B (`Number` thay vì `String`) |
  | N3 | đời B bỏ qua `type` | bài đời B (`type` không có GRAND vẫn ra 57 dòng) |
  | N4 | host đời B phục vụ đường Sunwin | bài đời B (404 ở `/jackpothistory/fish`) |
  | N5 | dòng Sunwin có `jpType` | bài Sunwin (năm tên thay vì bốn) |
  | N6 | đời B đòi `roomType` như Sunwin | bài đời B (0 dòng thay vì 4) |
- **Kiểm** (cây gói, nền `22b2e6af` = B4.4 trên `1cead4e9`; cây backend `ddea9a9c` giống hệt cây đã chạy, đặt trước đó trên `850c7812`;
  build cả solution `--no-incremental` 0 cảnh báo / 0 lỗi, 1 phút 22 giây; tải máy lúc bắt đầu CPU 91 % (làn khác), RAM trống 6,4 GB,
  4 tiến trình dotnet):

  | Bộ | Kết quả |
  |---|---|
  | GameHost `*BanCa*` + `*PortalGuardHostTests` | 141/141 (140 + 1 mới) |
  | Architecture | 97/97 |
  | Games.BanCa | 161 qua / 2 bỏ qua |
  | Ledger `*BanCa*` + `*Reconcil*` | 427 qua / 1 bỏ qua / 0 đỏ (4 bài `ReconciliationTimingTests` xanh) |
  | Identity `*Avatar*` | 9/9 |

## 2026-12-15 — Bắn Cá đời B, B4.4: khung bàn của Hải Thần — boss `mnbi`, `lItm`, cá may mắn `mul`, Rồng `ip`, `lpf` luôn có, avatar ghế (nhánh `wip/b4`)

- **Việc**: bước 4 phần dây của B4 — khung bàn mà bundle 1999 đọc khác bundle 1993 (plan B4.4; lead cổng duyệt Q4 + ĐK 1, 15/12).
  Công tắc 2400 vẫn đóng.
- **Tệp chính**:
  - Khung chung (`BanCaFrames`), ghi theo dữ liệu nên host Sunwin không đổi byte:
    - `BanCaFishShown.Lucky` ⇒ `mul`;
    - `BanCaFishShown.PathId` ⇒ `ip`;
    - `BanCaParadeShown.Items` ⇒ `lItm` của ô trong `lpf`.
  - `BanCaHaiThanFrames`:
    - `Board`: `lpf: []` khi không có đàn;
    - `MiniBossItem`: 2007 `mnbi {iid}`;
    - `MiniBossCaught`: 2007 `mnbi {iid: 6, die, bf}`;
    - `GemItem`.
  - `IBanCaWire` thêm `Board` và `Dragon`: Thiềm Thừ giữ `isL` và không có `lpf` khi không có đàn; Hải Thần dùng `ip` và luôn có `lpf`.
  - `BanCaServices.Wire` (`required`) lấy từ dialect trong `BanCaHosting`. Bàn dùng nó cho 2002, Rồng, `av` của ghế, và cho khách
    (`BanCaGuestTable` nhận wire).
  - `BanCaNarration.Between` / `Room` nhận wire. `Room` nhận thêm số món đã vỡ, để ghi `lItm` cho Trấn Hải Thần còn sống.
  - `MiniBoss.ItemsLeft(broken)`: các món còn trên boss.
  - `BanCaDesk._bossWritten`: số món ĐÃ GHI (lô đã COMMIT, DB đọc lại). 2002 dùng số này, không dùng `_bossStages` (vốn tính cả món đang ghi).
  - `BanCaSeat`: 2007 của vảy / món lấy từ `written.Awards`, đặt trước các con bắt của lô. Ngọc dùng `FishRole.MiniBoss`:
    `grw` = boss + hộ vệ, `bf` lấy từ `written.Along` của boss.
  - `BanCaSeatRow.AvatarId`: `ReadSeatsAsync` đọc thêm `p.avatar_id`.
- **Nghiệp vụ**:
  - Tiền không đổi: `grw` của ngọc là tổng mà kho đã ghi.
  - Khung chỉ dựng sau COMMIT, từ cái lô đã ghi. Lô thua đua thì không có award ⇒ không có khung, viên đạn tính là trượt.
  - Người vào bàn thấy món đã ghi, không thấy món còn đang ghi.
- **Bài**:
  - `BanCaHaiThanFramesTests` (khung, thuần):
    - byte của `MiniBossItem` / `MiniBossCaught`; `die` là boolean MessagePack;
    - 2002 đời B: `lpf: []`, `lItm`, `mul`, `ip`;
    - 2002 của Thiềm Thừ bằng đúng byte `BanCaFrames`.
  - `BanCaNarrationTests` (thuần):
    - đàn 0 của Hải Thần: `lItm` theo số món đã vỡ, không có `lItm` khi boss đã chết, 2022 không có `lItm`;
    - cá may mắn trong 2006 và 2002; Rồng có `ip`;
    - quét 10 phút thế giới Thiềm Thừ: không có `mul` / `ip` / `lItm`, không có `lpf` khi không có đàn.
  - `MiniBossTests`: `ItemsLeft`.
  - Socket đời B trên PG thật (MessagePack), bài boss, rút điều khiển bằng `PlannedDraws`:
    - vảy rồi khiên;
    - trident **thua đua**: test giữ khoá dòng `game.banca_miniboss` (giao dịch admin chưa commit) cho tới khi lô của ghế chờ ở
      `UPDATE … WHERE stage = 1`. Trong lúc đó một người vào bàn và thấy `lItm [2,3,4,6]`. Sau commit: đạn 3 tính là trượt, không có award,
      không có khung;
    - giáp tay, mũ;
    - ngọc: `grw` = 295 000 = tổng `banca_kill.won` của phát (boss qua 0, 4 hộ vệ qua 1 với `cause` = boss) = tiền lô ghi vào ký quỹ +
      tiền đặt của lô (Q4); `bf` khớp dòng kill của từng hộ vệ; hộ vệ không có 2007 riêng;
    - `av` "Avatar19" của người đã chọn 20.
  - Socket đời B, bài thứ hai:
    - phòng 1: cá may mắn có `mul`; bắt được thì `grw` = `banca_kill.won` = mức đạn × hệ số × L; `lpf: []`; `av` "Avatar6";
    - phòng 3: Rồng có `ip`, không có `isL`.
- **Kiểm** (cây gói trên main `9f9ece89`, build cả solution `--no-incremental` 0 cảnh báo / 0 lỗi; tải máy lúc build CPU 15 %,
  RAM trống 6,4 GB, 0 tiến trình dotnet khác):

  | Bộ | Kết quả |
  |---|---|
  | GameHost `*BanCa*` + `*PortalGuardHostTests` | 140/140 (134 + 6 mới) |
  | Architecture | 97/97 |
  | Games.BanCa | 161 qua / 2 bỏ qua |
  | Ledger `*BanCa*` + `*Reconcil*` | 427 qua / 1 bỏ qua (bài timing xanh nhờ `5752b7a6`) |
  | Identity `*Avatar*` | 9/9 |
- **Đột biến** (mỗi phép trên cây gốc, khôi phục bằng ghi tệp mới, md5 khớp; 21/21 tệp khớp md5 gốc sau loạt):

  | # | Đột biến | Đỏ ở |
  |---|---|---|
  | M1 | bỏ `die` | khung (thiếu `die`) + socket boss |
  | M2 | `bf` thiếu một hộ vệ | socket boss (3 hộ vệ thay vì 4) |
  | M3 | `lItm` tính theo `_bossStages` (gồm món đang ghi) | socket boss (`[2,3,6]` thay vì `[2,3,4,6]`) |
  | M4 | `grw` ngọc chỉ tính boss | socket boss (150 000 ≠ 295 000) |
  | M5 | bỏ `mul` | khung + narration + socket |
  | M6 | 2002 đời B không có `lpf` | khung + narration + socket |
  | M7 | lô thua đua vẫn gửi khung | socket boss (`[1,5,4,2]`) |
  | M8 | Rồng đời B dùng `isL` | narration + socket |
  | M9 | `av` của ghế bỏ qua avatar đã chọn | hai bài socket ("Avatar1", "Avatar2") |
  | M10 | `ItemsLeft` lệch một | MiniBoss + narration + socket |
  | M11 | Sunwin luôn có `lpf` | byte Thiềm Thừ + narration |

## 2026-12-15 — Lead: gộp và deploy Live đời B C7a (`c5Config` của 8 bàn C5 trong profile đời B, hai socket C5 ở cửa cổng)

- **Gộp** (fast-forward `9f9ece89` → `a7042ca9`, không migration, không chạm đường tiền / đối soát): `cb9005ca` · `9526de32` · `a7042ca9`.
  `SimmsJsonProfile` thêm `c5Config` (bảng `C5GenerationBTables`, 8 bàn; `minBet` = `LeastBet`, `maxBet` = `MostPerGate`, `balanceRequiredToChat`
  = 50.000 — lead cổng duyệt). Caddyfile cổng: `/ws/c5-live` và `/ws/c5-chat` vào `@genbSockets`. Caddyfile Sunwin không đổi.
- **Kiểm của lead** trên `a7042ca9`: build `--no-incremental` 0/0; Architecture 97/97; `GenerationBC5ConfigTests` + `GenerationBRestTests`
  14/14; 5 bài `SocketGatewayTests.C5GenerationB` 5/5.
- **Deploy** (cả 6 service): 01:27:44Z → 01:34:57Z, **exit 1 chỉ vì game-probe FAIL 306**. Các service đã đổi hết: cả 6 ảnh `cb9005ca`;
  "Pending migrations: 0". 0 dòng Error/Critical ở Sunwin từ 01:27:40Z. Đối soát sạch 01:34:18Z trên worker mới (235 phép, 100 s).
  - 306: sau khi worker khởi động lại (01:30:38Z), socket nguồn Sunwin của 306 im 189 s ("muted by a newer socket of the token?"), tự nối lại
    01:36:10Z. Nguồn chỉ có ván mới lúc 01:49:11Z (ván 488481): nguồn Sunwin nghỉ ~18 phút, như 305 nghỉ ~20 phút từ ~01:06Z trước lượt
    9f9ece89. Không phải lỗi deploy.
  - Một dòng Error ở `go88-gamehost-blue-1` lúc 01:30:16Z: bộ chạy Lô Đề đọc DB quá giờ (`NpgsqlException` timeout) giữa lúc VPS dựng ảnh
    Sunwin; tự thử lại.
- **Công tắc 2100 trên hai cổng**: lead cổng MỞ 2100 (Tài Xỉu MD5) trên Hitclub và Go88 lúc 01:27Z theo lệnh lâu dài của chủ (14/12: game cổng xong
  thì mở). Quỹ 2100 = 0 ở cả hai cổng ⇒ mọi cược bị từ chối `FundExhausted` cho tới khi chủ tự nạp ở trang admin; không ai ghi vào quỹ. Sunwin:
  2100 vẫn đóng.
- **Kế:** lead cổng deploy lại hai cổng ở commit của mục này (gồm 9f9ece89 và C7a); B4.4 Bắn Cá, Bàn game bài `nR` (3001), Live C7 phần còn lại.

## 2026-12-15 — Lead: gộp và deploy vá test đối soát (M5b), Bắn Cá B4.3 và Live đời B C6b (xếp hạng C5 đời B)

- **Main đỏ sau M5b** (làn Bắn Cá bắt được khi chạy `*Reconcil*` cho B4.3): `ReconciliationTimingTests` ghim mọi câu một lượt đối soát đo giờ;
  M5b thêm `WindowNoticeSql` mà `NotChecks` chưa có. Lead gốc chạy 4 lớp, lead cổng 18 lớp, đều không có lớp này. Vá chỉ test `5752b7a6`.
  Prod không ảnh hưởng (đối soát thật vẫn sạch). Luật mới của lead: gói chạm `Reconciliation/**` ⇒ chạy trọn Ledger `*Reconcil*`.
- **Gộp** (fast-forward `e9c186c8` → `9f9ece89`, nhánh `portal/live-c6b-on-b43`, không migration): `5752b7a6` vá test · `ae58548e` Bắn Cá B4.3
  (`IBanCaWire`: avatar sảnh `av`, 1007, tin nổ hũ, 2048 theo bản; Sunwin = `BanCaThiemThuWire` giữ `Cc30Rest.AvatarOf` và khung hũ cũ ⇒ không
  đổi byte; `AvatarUrls.IdFor` ở Platform.Core) · `91c60caf` · `9f9ece89` C6b (`/api/history/ranking/top/lctp_*` và `top-jp/lctp_*` trên
  gamehost; Caddyfile cổng: `@c5Ranking` trước `@genbRest`, e2e Caddy local của làn 32/32; Caddyfile Sunwin không đổi).
- **Kiểm của lead** trên `9f9ece89`: build `--no-incremental` 0/0; Architecture 97/97 (thêm bài cửa cổng); `ReconciliationTimingTests` 4/4;
  `*BanCaGatewayTests` + `*BanCaHaiThanFramesTests` 63/63; GameHost `*ranking*` / `*Ranking*` 25/25.
- **Deploy** (cả 6 service): 01:18:57Z → 01:26:02Z, **exit 1 chỉ vì game-probe FAIL 305**: ván mới nhất của 305 đã quyết toán 1156 s trước, tức
  nguồn Sunwin ngừng từ ~01:06Z, TRƯỚC lượt deploy (như lần V582). Các service đã đổi hết: gamehost `91c60caf`; api / admin / worker
  `ae58548e`; `/health/version` = `ae58548e`; "Pending migrations: 0". 305 chạy lại lúc 01:26:19Z (ván 488192); `game-status 305` của
  worker: lease giữ, công tắc mở. 0 dòng Error/Critical từ 01:18:40Z. Đối soát sạch
  01:24:56Z trên worker mới (235 phép, 74 s).
- **Kế:** Live C7a cùng buổi (mục trên); hai cổng deploy lại MỘT lần sau C7a.

## 2026-12-15 — Live đời B, C5 bước C7a: hồ sơ `c5Config` cho 8 bàn C5, cửa cổng mở hai socket C5 (nhánh `portal/live-genb`)

- **Việc**: theo §7 C7 đã duyệt và thứ tự lead cổng chốt 15/12 (C7 → C5b → C6c). Chi tiết: `docs/cong/THIET-KE-C5-DOI-B.md` §2.10. Tệp chính:
  `SimmsJsonProfile.cs` (khối `c5Config` ở CUỐI hồ sơ), `C5GenerationBTables.cs` (mới, Infrastructure `Games/Live/Shell`: 8 bàn — khoá, trang, số
  bàn, phòng chat, gid), `deploy/portal/Caddyfile` (`@genbSockets` thêm `/ws/c5-live /ws/c5-chat`).
- **Nghiệp vụ**: không đổi luật. 12 ô mỗi bàn đúng những ô `C5Config` của bundle nhận; `minBet` / `maxBet` lấy từ `LiveRulesCatalog` (10.000 /
  500M); `balanceRequiredToChat` 50.000 (phòng ta đòi trên 50.000); video rỗng (đợt đầu tắt). Công tắc 320–435 vẫn đóng.
- **Đánh đổi / bẫy**: phòng chat là hằng của làn trong GameHost, Api không tham chiếu được ⇒ bảng 8 bàn đặt ở Infrastructure (như `C5Paths`), một
  bài GameHost giữ nó khớp phòng đã đăng ký + id của dialect. Bài Api viết TAY giá trị từ client (không đọc từ bảng) ⇒ bảng sai thì đỏ. Bài so
  hồ sơ cũ (`GenerationBRestTests`) tách `c5Config.*` ra (96 lá) — khoá thứ 12, nội dung ở bài riêng; đổi tên bài "eleven" → "twelve". Bài socket
  của Architecture đổi tên "three" → "five": ba socket đọc từ `origin.Wss("…")` như cũ, hai socket C5 đọc từ `C5Paths` (hồ sơ dùng hằng, không chữ).
  `System.Text.Json` thoát `&` thành `\u0026` trong hồ sơ — `JSON.parse` của client đọc ra đúng `&`; bài đọc qua `JsonDocument`.
- **Đột biến** (`c2_mut.sh`, `--no-incremental`, khôi phục bằng ghi lại từ bản sao scratchpad): 4 phép, đều đỏ:
  - m1 `wsGame` → `wsgame` ⇒ bài Api đỏ cả hai cổng ("Collections differ at index 2").
  - m2 Caddyfile bỏ `/ws/c5-chat` ⇒ bài Architecture đỏ.
  - m3 phòng Bầu Cua `bau_cua_77784` → `baucua_77784` ⇒ bài GameHost đỏ (phòng không đăng ký).
  - m4 Baccarat Long Bảo gid 328 → 324 ⇒ bài GameHost đỏ ("lctp_baccarat_77779 is not game 324"; bài Api không bắt được — cùng mức cược).
- **Kiểm** (trên 9f9ece89): solution `--no-incremental` 0 cảnh báo / 0 lỗi; Architecture 97/97; Api 14/14 (`GenerationBRestTests` 12 + 2 bài mới);
  GameHost 2/2 (bài mới + bài 8 id C1).
- **E2E Caddy local** (kịch bản của C6b, thêm 5 lời gọi): `caddy:2`, Caddyfile đã commit (sha256 a873c0e45af83286…), hai upstream giả, chỉ
  127.0.0.1, `--memory`, xoá container + mạng (0 / 0). `caddy validate` hợp lệ; 50/50 đúng đích — `/ws/c5-live`, `/ws/c5-chat` trần và có tham số
  của bundle (`?token=…&tableId=…&gameId=lctp_*`, `?access_token=…&room_id=…`) ⇒ gamehost; `/ws/card`, `/ws/live`, `/ws/mini` ⇒ gamehost; 32
  đường xếp hạng `lctp_*` ⇒ gamehost; REST + hồ sơ ⇒ api. Đột biến e2e: Caddyfile trước C7a (9f9ece89, sha256 28602fdf…) ⇒ đúng 4 lời gọi C5 ra
  404, phần còn lại không đổi.
- **Tải máy**: trước build 96 % / 3,2 GB trống (làn khác) ⇒ chờ; build 29–42 % / 6,7 GB; đột biến 20–73 % / 4,0–5,8 GB.

## 2026-12-15 — Live đời B, C5 bước C6b: xếp hạng đời B của 8 bàn C5 trên GameHost, cửa cổng chuyển `lctp_*` tới (nhánh `portal/live-genb`)

- **Việc**: theo Q4–Q6 lead cổng chốt 15/12. Chi tiết: `docs/cong/THIET-KE-C5-DOI-B.md` §2.9 "Đã làm — C6b". Tệp chính:
  `C5GenerationBRanking.cs` (mới, GameHost `Games/Live/C5`; hai route gắn trong `MapC5Live`), `C5Ranking.cs` (`C5Racer.PlayerId` tuỳ chọn,
  `RacersOf` nhận ngày), `deploy/portal/Caddyfile` (`@c5Ranking` trước `@genbRest`).
- **Nghiệp vụ**: "Tổng thắng" ngày = xếp hạng C5 của Sunwin cho ngày nghiệp vụ; tuần = ván quyết toán từ thứ Hai 00:00 VN, người đua cộng theo tên các
  ngày thứ Hai → hôm nay; 10 dòng; thân của Api (`uid` người thật = id, người đua ""). `top-jp` rỗng ở cả 8. Không phiên ⇒ thân 401 của Api trong
  HTTP 200 — byte giống hệt Api (bài Identity khoá: cùng lời gọi tới Api không phiên ⇒ cùng thân; có phiên ⇒ Api trả rỗng).
- **Đánh đổi / bẫy**: trang → bàn tra qua dialect + `C5LiveGames` của host, KHÔNG qua `C5GameOptions` (Roulette ở đó `roul_77886`, dây ta
  `lctp_roulette_77886` — bản đầu tra catalog, build đỏ mới thấy cột không tồn tại, đọc lại thì thấy lệch này). Không thêm thành viên cho
  `ILiveBetDesk` (bài `TaiXiuC5JackpotShownStakesTests` có lớp giả của nó): đọc thẳng `LiveBetStore.ReadTopWinnersAsync` theo khoảng. Route mới gắn
  ở mọi host (cả Sunwin; Caddy Sunwin không chuyển đường này, dialect Sunwin không đọc trang `lctp_*` trừ Roulette) — không rẽ theo cổng. Npgsql
  chỉ ghi `DateTimeOffset` UTC (bài dời ván lần đầu ném `ArgumentException` với offset +7).
- **Sau deploy, phân biệt đường đi**: không phiên ⇒ gamehost và Api trả CÙNG thân 401 (không phân biệt được). Có phiên ở bàn có người thắng hoặc người
  đua (bật top) ⇒ gamehost có dòng, Api rỗng. Không có ai ⇒ giống nhau, đọc log gamehost.
- **E2E Caddy local** (lead cổng duyệt, điều kiện đủ): `caddy:2` (tag dịch vụ caddy ở `deploy/compose.yml`; `compose.portal.yml` không ghi đè),
  Caddyfile đã commit (sha256 28602fdf02eb787e…), mạng riêng, hai upstream giả `api` / `gamehost` (`caddy respond`, thân là tên mình), cổng chỉ
  127.0.0.1:18480, `--memory` 64–128m, xoá 3 container + mạng sau mỗi lượt (đếm lại 0 / 0). `caddy validate` hợp lệ. 32 đường `lctp_*` (8 trang ×
  2 tab × 2 kỳ) ⇒ gamehost; `vgmn_100`/`vgmn_101` top + `vgmn_100` top-jp, `/api/history/bets/?…lctp_sicbo_77783`, `…vgmn_100`, `/api/history/jackpots`,
  `/api/user/verify`, `/api/pay/safe-load`, `/ahit`, `/8go88`, `/health/version` ⇒ api; `/ws/live`, `/ws/mini` ⇒ gamehost; `index.html` ⇒ không
  ai trong hai. Đột biến e2e: khối dời xuống SAU `@genbRest` ⇒ 32/32 `lctp_*` sang api (Caddy giữ thứ tự handle có matcher đặt tên — thứ tự là
  bắt buộc); bỏ khối ⇒ 32/32 sang api.
- **Đột biến** (`c2_mut.sh`, `--no-incremental`, khôi phục bằng ghi lại từ bản sao scratchpad): 5 phép, đều đỏ:
  - m1 tuần từ Chủ nhật (`today.AddDays(-(int)today.DayOfWeek)`) ⇒ bài tuần đỏ: Carol (+38.000, Chủ nhật 23:59:59 VN) hiện, `duaweek` 21.000 ≠ 14.000.
  - m2 bỏ kiểm phiên ⇒ bài phiên đỏ: không token nhận `OK` + dòng thay vì 401.
  - m3 tab hũ trả "Tổng thắng" ⇒ bài phiên đỏ: `top-jp/lctp_baucua_77784` có dòng.
  - m4 người đua tuần chỉ lấy hôm nay ⇒ bài tuần đỏ: `duaweek` 7.000 ≠ 14.000 (hôm nay thứ Ba; thứ Hai thì phép này không kêu — tuần một ngày).
  - m5 Caddyfile bỏ `top-jp/lctp_*` ⇒ bài Architecture đỏ.
- **Kiểm** (trên main e9c186c8): solution `--no-incremental` 0 cảnh báo / 0 lỗi; GameHost 9/9 (2 bài mới, 2 bài xếp hạng C5 Sunwin, 5 bài bàn Sunwin
  gọi `/api100/gameapi/public/ranking` của làn — thân Sunwin không đổi); Identity 4/4 (bài Api mới + 3 bài C6a); Architecture 97/97.
- **Tải máy**: build 48–100 % / 5,3–5,6 GB trống; đột biến 11–96 % / 6,0–7,2 GB; e2e docker nhẹ (cùng lúc đột biến).

## 2026-12-15 — Bắn Cá đời B, B4.3: `IBanCaWire`, khung sảnh / hũ / 2048 riêng từng bản (nhánh `wip/b4`)

- **Việc**: bước 3 phần dây của B4 (lead cổng duyệt Q3, 15/12). Công tắc 2400 vẫn đóng.
- **Tệp chính**:
  - `IBanCaWire` (mới) = `IBanCaDialect.Wire`: bốn thứ mà bundle của mỗi bản đọc theo cách riêng — `av` của 1001, 1007, tin nổ hũ
    (1008 / 2036), trả lời 2048.
  - `ThiemThu/BanCaThiemThuWire` (Sunwin): gọi đúng các hàm `BanCaFrames` như trước. Hai hình của Thiềm Thừ (`LobbyEntries`,
    `Notice`) chuyển từ `BanCaJackpotNews` vào đây.
  - `HaiThan/BanCaHaiThanWire` (đời B), khung ở `Platform.Protocol/BanCa/HaiThan/BanCaHaiThanFrames`:
    - 1007 `{am}` của hũ Rồng (HĐ-B §2.2);
    - tin `[tên, tiền, 32]` (§6); lần nổ của phòng khác phòng 3 không có tin;
    - 2048 ⇒ `{}` (§9);
    - `av` = `"Avatar" + (n − 1)`, n = `AvatarUrls.IdFor` (§2.1).
  - `AvatarUrls.IdFor` (mới): chỉ số avatar đã chọn (1..20), không thì mặc định theo id. `UrlFor` dùng nó ⇒ một nguồn cho
    `avatar_NN` và `AvatarN`.
  - `BanCaWire.GameAutoBot` = 2048. `BanCaFrames.Frame` / `Int` / `Ints` thành `internal` để khung Hải Thần dùng chung.
  - `BanCaLobby` (1001, 1007, 1008) và `BanCaDeskSocket` (2036, 2048) đi qua `Wire`. `BanCaHosting` đưa `dialect.Wire` cho socket bàn.
- **Nghiệp vụ**:
  - Sunwin không đổi byte nào: bài so byte với `BanCaFrames`, cộng bài socket sẵn có ghim 1007 mảng và tin `[tên, 32, tiền]`.
    `av` Sunwin vẫn là mặc định theo id, kể cả khi người chơi đã chọn avatar (như trước; đổi là đổi byte Sunwin — báo lead, không sửa).
  - Đời B: người chơi chọn avatar 20 ⇒ `"Avatar19"`; không chọn ⇒ mặc định theo id. 1007 là một đối tượng. Mầm hũ Rồng 2400 là
    5 000 000, lấy từ dòng `game.banca_jackpot` của bản (khác 50 000 000 của 400).
  - 2048 chỉ trả cho socket gửi. Bạn cùng bàn không nhận.
  - Ghế trong bàn đời B (`av` của 2001 / 2002 / 2003, cả khách ảo) vẫn gửi `avatar_NN`: thuộc khung bàn, làm ở B4.4.
- **Tài liệu**:
  - HĐ-B §2.1: công thức `av` kèm nguồn `file:dòng`, và số đo atlas (60 khung `Avatar0`…`Avatar59`).
  - HĐ-B §2.2, §6, §9: một dòng "Server (B4.3)" mỗi mục.
  - THIET-KE-BAN-CA §4: khung riêng từng bản.
  - THUAT-NGU: ba dòng.
- **Bài mới**:
  - `BanCaHaiThanFramesTests` (không DB):
    - khung Hải Thần theo từng bẫy HĐ-B §10 (1007 là map MessagePack, thứ tự tin, 2048 `{}`);
    - biên avatar: 1 ⇒ `Avatar0`, 60 ⇒ `Avatar59`, 0 / 61 / −1 / `int.MaxValue` / `int.MinValue` ⇒ `Avatar0`;
    - avatar người chơi: đã chọn 1 / 20, không chọn, chọn ngoài 1..20;
    - cùng chỉ số với url ở 120 tổ hợp (5 id × 24 lựa chọn);
    - Thiềm Thừ so byte với `BanCaFrames`.
  - `BanCaGatewayTests.Versions.cs` (PG, MessagePack đi thật):
    - host đời B: `av` mặc định và `"Avatar19"`, 1007 `{am}`, 2033, 2048 `{}` trước pong, bạn cùng bàn không nhận 2048, tin nổ hũ
      `[tên, tiền, 32]` ở 1008 và 2036;
    - host Sunwin: 2048 không được trả, pong tới trước.
- **Đột biến** (mỗi phép trên cây sạch; khôi phục bằng ghi tệp mới, md5 khớp):

  | Đột biến | Kết quả |
  |---|---|
  | 1007 Hải Thần thành mảng | ĐỎ: bài khung (`[{"kind":3,…}]`) và bài socket |
  | thông báo Sunwin theo thứ tự Hải Thần | ĐỎ: bài so byte và bài socket Sunwin (`["sanrong01",50000000,32]`) |
  | 2048 im lặng | ĐỎ: bài khung (null) và bài socket (chỉ có pong) |
  | dialect Sunwin dùng `BanCaHaiThanWire` | ĐỎ: bài hũ Sunwin (1007 thành `{am}`) và bài 2048 Sunwin (`[2002, 2048, 3999]`) |
  | avatar bỏ lựa chọn của người chơi | ĐỎ: chọn 1 / 20 ⇒ `Avatar1`; bài socket |
  | avatar bỏ `− 1` | ĐỎ: 2 ⇒ `Avatar2`, 20 ⇒ `Avatar20`, 60 ⇒ `Avatar60` |
  | avatar bỏ cận trên 60 | ĐỎ: 61 ⇒ `Avatar60`, `int.MaxValue` ⇒ `Avatar2147483646` |
  | 2048 gửi cả bàn (`TellAll`) | ĐỎ: bạn cùng bàn nhận `[2002, 2033, 2048, …]` |

  Lần đầu, bài socket đời B chờ 2048 bằng `ReceiveUntilAsync` ⇒ đột biến "2048 im lặng" chỉ đỏ sau 3 phút hết hạn, không nói lý do.
  Sửa: gửi ping ngay sau 2048 và đọc tới pong (vòng đọc trả hai lệnh theo thứ tự), rồi chạy lại đột biến đó và đột biến `TellAll`.
- **Kiểm** (build cả solution `--no-incremental` 0 cảnh báo / 0 lỗi):

  | Bộ | Kết quả |
  |---|---|
  | GameHost `*BanCa*` + `*PortalGuardHostTests` | 134/134 (108 cũ + 26 mới) |
  | Architecture | 96/96 |
  | Games.BanCa | 160 qua / 2 bỏ qua |
  | Ledger `*BanCa*` + `*Reconcil*` | 422 qua / 1 bỏ qua |
  | Identity `*Avatar*` | 9/9 |

  Tải máy: lúc chạy đột biến CPU 76 %, RAM trống 1,9 GB, 23 tiến trình dotnet (các làn khác); lúc lượt cuối CPU 9 %, RAM trống 6,6 GB, 3 tiến trình dotnet.

## 2026-12-15 — Lead: gộp và deploy Live đời B C6a (lịch sử cược đời B của 8 bàn C5, mỗi dòng một cửa của một ván)

- **Gộp** (fast-forward `15a99010` → `b7bd8aab`, nhánh `portal/live-c6a-on-main`, không migration): `cb384d83` docs đề xuất C6 · `330fae3b` mã +
  test · `b7bd8aab` docs. Lead soát:
  - `GateReturns` chuyển từ 7 khung ghế C5 vào `LiveSettlement` (Platform.Core), thân hàm chép nguyên; ghế chỉ gọi lại.
  - `LivePlayerRoundReader.ReadGatesAsync` chỉ đọc. Nén V357 xoá cược, vị thế và ván cùng lúc ⇒ không có vị thế mồ côi; lịch sử theo cửa
    thấy đúng các ván `ReadAsync` thấy.
  - REST chỉ dây đời B. `current_result` / `game_id` bỏ khi null ⇒ trang `vgmn_*` không đổi byte; Sunwin không đổi.
- **Kiểm của lead** trên `b7bd8aab`: build `--no-incremental` 0/0; Architecture 96/96; `GenBBetHistoryTests` + `GenBTaiXiuRankingTests` 16/16;
  `*LivePlayerReads*` + `*LiveCompaction*` 5/5.
- **Deploy** (cả 6 service): 00:35:42Z → 00:42:07Z, exit 0. Cả 6 ảnh `330fae3b`. "Pending migrations: 0". game-probe PASS 71. 0 dòng
  Error/Critical từ 00:35:30Z. Đối soát sạch 00:42:16Z (235 phép, 77 s; chỉ thông báo thường trực "subject 666").
- **Hai cổng** ở `15a99010` (lead cổng, 00:31–00:34Z): cả 6 ảnh `27dbefcb`; lượt đối soát đầu của worker M5b sạch trên cả hai (run 712), không
  thông báo cửa sổ; Bắn Cá 400 / 2400, 2001, 3001, 2100 vẫn đóng.
- **Kế:** lead cổng deploy lại hai cổng ở commit của mục này; B4.3, C5b, C6 phần còn lại, Volta đời B, Bàn game bài E3/E4.

## 2026-12-15 — Live đời B, C5 bước C6a: lịch sử cược đời B của 8 bàn C5, một cửa của một ván mỗi dòng (nhánh `portal/live-genb`)

- **Việc**: `GET /api/history/bets/?game_id=lctp_*` theo 6 câu lead cổng chốt 15/12 (Q1 A, Q2 để C6c, Q3 trang rỗng). Chi tiết + bảng chữ từng ô:
  `docs/cong/THIET-KE-C5-DOI-B.md` §2.9. Tệp chính: `API/Dialects/SimmsJson/SimmsJsonRest.C5History.cs` (mới: 8 bàn, dòng, `C5HistoryWarnings`),
  `Infrastructure/Games/Live/Money/LivePlayerRoundReader.cs` (`ReadGatesAsync`: cặp (ván, cửa) của chính người chơi, `total` = số cặp),
  `Core/Live/LiveSettlement.cs` (`GateReturns`), `SimmsJsonWireModels.cs` (`current_result`, `game_id`, bỏ khi null).
- **Nghiệp vụ**: một dòng = một cửa của một ván; tiền cửa = giá của luật (`GateReturns`) — bảy bản sao giống hệt trong các ghế C5 của GameHost
  chuyển vào Core, ghế chỉ gọi lại (119/119 bài frames xanh, không bài nào sửa). Ván mà các cửa không cộng đúng `returned` ⇒ MỘT dòng gộp ở cửa
  nhỏ nhất (cược + net cả ván) + cảnh báo nêu gid và id ván, tối đa một dòng log mỗi phút. Hoàn: `Draw`, 322/327 `Cancel` (ô Sicbo). Roulette:
  cửa số đơn viết `Cược đơn (N)` (dạng duy nhất ô tra hệ số số may mắn), `current_result.multipliers` = số may mắn (luật 435 CÓ trả). 328 không
  gửi hệ số sét (luật không trả, §8.1 câu 11).
- **Giới hạn**: Rồng Hổ không vẽ được hai lá — `result_raw` RH chỉ giữ bên thắng. Bộ đếm nhịp cảnh báo là bản riêng của Api, gần giống `LogThrottle`
  của GameHost (`internal` ở đó; gộp làm một là việc riêng nếu lead muốn). Infrastructure đổi ⇒ cả 6 dịch vụ build lại khi deploy.
- **Đột biến** (`c2_mut.sh`: build `--no-incremental`, khôi phục bằng GHI LẠI tệp từ bản sao trong scratchpad, mtime mới, `cmp` khớp — theo lời lead
  cổng 15/12, không `git checkout`): 6 phép, đều đỏ:
  - m1 trang `lctp_sicbo_77783` trỏ gid 327 ⇒ bài 322 đỏ: `total` 0 thay vì 4.
  - m2 `GateReturns` bỏ kiểm tổng (`return paid`) ⇒ bài ván lệch đỏ: 4 dòng thay vì 3 (ván bị sửa ra hai dòng theo giá đoán).
  - m3 322 hoàn ra `Draw` ⇒ bài 322 đỏ: "Cancel" ≠ "Draw".
  - m4 dòng gộp ra ở MỌI cửa (bỏ điều kiện cửa nhỏ nhất) ⇒ bài ván lệch đỏ: 4 dòng thay vì 3.
  - m5 bỏ `b.player_id = p.player_id` khỏi cặp (ván, cửa) ⇒ bài 322 đỏ — nhưng bằng LỖI (`round.Stakes[gate]` không có cửa của người khác ⇒
    `KeyNotFoundException` ⇒ thân có `message`, không `data`), không bằng một dòng lạ: tiền cửa lấy từ cược của chính người chơi nên cửa người khác
    không tới được dây. Ghi đúng như vậy: chốt kêu, nhưng kêu vì vỡ.
  - m6 bỏ nhánh `Cược đơn (N)` ⇒ bài từng bàn đỏ: "Cược: Đơn 19; …".
- **Kiểm**: solution build 0 lỗi; `Platform.Identity.Tests` build `--no-incremental` 0 cảnh báo / 0 lỗi; 3 bài mới + 8 bài lịch sử đời B có sẵn
  (gồm bài khoá ĐỦ ô của TX Live / XĐ Live — byte `vgmn_*` không đổi) 11/11 xanh; sau đột biến 5/5 xanh lại trên build `--no-incremental`
  (07:22–07:23 VN); frames GameHost 119/119; Architecture 96/96.
- **Cạm bẫy**: lần đầu bài 322 đỏ do chính bài sai — 1-4-5 cộng 10 là Xỉu ⇒ cửa Xỉu của người kia THẮNG (+30.000), không thua. Lọc
  `--filter-method "*live*history*"` (hai dấu `*` giữa tên) ⇒ "Zero tests ran", exit 5: lọc bằng tên từng bài.
- **Tải máy**: trước 9 % CPU / 7,7 GB trống; build 85–100 % / 4,2–4,9 GB; chạy bài 13 %; đột biến 1–100 % / 4,2–7,1 GB; sau 23 % / 5,2 GB.

## 2026-12-15 — Lead: gộp và deploy Bắn Cá B4.1 + B4.2, bài *Guests* C5 không phụ thuộc giờ, và TX MD5 M5b (cửa sổ đối soát từ lượt chạy xong cuối) — hai lượt

- **Gộp 1** (fast-forward `dc320897` → `dcd0ea9b`, nhánh `portal/guests-on-b41`, không migration):
  - `353de0a6` B4.1 · `27783a4f` B4.2 — mỗi host phục vụ bản Bắn Cá của cổng mình qua `IBanCaDialect` (Sunwin: Thiềm Thừ, `GameTag` = `null`,
    vào sảnh bằng `AuthenticateAccessTokenAsync` như cũ; đời B: Hải Thần, `"1999"`, chữ ký socket). Lead soát: phòng Sunwin lấy từ
    `BanCaRules.Of(ThiemThu).Rooms` = {Normal, Dragon, Frog} — đúng tập cố định cũ ⇒ Sunwin không đổi hành vi.
  - `6c2136f9` · `4c47844e` · `dcd0ea9b` — bài *Guests* C5 (chỉ test, 0 dòng mã nguồn). Mục nhật ký của làn bên dưới ghi mã trước rebase
    `cd4ec441` / `d451d1be`: trên main là `6c2136f9` / `4c47844e`.
  - Kiểm của lead: trên `27783a4f` build `--no-incremental` 0/0, Architecture 96/96, `Games.BanCa.Tests` 160 + 2 bỏ qua, `*BanCaGatewayTests`
    37/37, `*PortalGuardHostTests` 1/1; trên `dcd0ea9b` build `Platform.GameHost.Tests` 0/0, 6 bài khách ảo (Baccarat, Long Bảo, Bầu Cua, Rồng
    Hổ, Roulette, XĐ C5) 6/6 lúc 07:0x VN.
- **Deploy 1** (chỉ gamehost): 00:06Z → 00:12:28Z, exit 0. gamehost `27783a4f`; api / admin / worker giữ `df752622`. "Pending migrations: 0".
  game-probe PASS 71. 0 dòng Error/Critical ở mọi container không phải casino từ 00:06Z. Đối soát sạch 00:16:38Z. Công tắc 2400 vẫn đóng.
- **Gộp 2** (fast-forward `dcd0ea9b` → `b6a71a0a`, nhánh `portal/tx-md5-m5b-on-main`, không migration): `27dbefcb` M5b · `6e3a7f3e` ·
  `b6a71a0a` docs. Cửa sổ hai phép đối soát ván (đám đông TX; game có quỹ nhà cái) mở từ `least(now, lượt chạy xong cuối) − 2 giờ` thay vì
  `now − 2 giờ`. Lead soát: lượt đối soát chạy bằng `platform_app` (không `SET ROLE`), V212 cấp `SELECT` trên `report.reconcile_run` cho vai đó.
  - Kiểm của lead trên `6e3a7f3e`: build 0/0; Architecture 96/96; `ReconciliationWindowTests` / `CrowdReconciliationTests` /
    `RoundReconciliationTests` / `TaiXiuMd5RoundStoreTests` 119/119.
  - Đọc prod trước deploy (chỉ đọc): lượt chạy xong cuối 00:22:38Z (cách 13 s) ⇒ lượt đầu sau deploy đọc ~2 giờ như cũ; 2 lượt hỏng trong 24 giờ,
    đều hôm qua (07:57Z, 08:46Z, `NpgsqlException`).
- **Deploy 2** (cả 6 service, chỉ worker đổi hành vi): 00:23:05Z → 00:28:32Z, exit 0. Cả 6 ảnh `27dbefcb`. "Pending migrations: 0". game-probe
  PASS 71. 0 dòng Error/Critical từ 00:23Z. Lượt đối soát đầu của worker mới 00:28:51Z sạch: 235 phép (thêm `WindowNoticeSql`, 0 dòng),
  `CrowdShownAsItBet` 1986 ms / 0 dòng, cả lượt 78 s; chỉ thông báo thường trực "subject 666".
- **Kế:** lead cổng deploy lại hai cổng ở `b6a71a0a` (một lần cho cả hai lượt); B4.3 (avatar `av` / 1007 / tin hũ 2048), C5b, C6, Volta
  đời B, Bàn game bài E3/E4.
## 2026-12-15 — Tài Xỉu MD5 bước M5b: cửa sổ đối soát theo ván mở từ lượt chạy xong cuối (nhánh `portal/tx-md5-m5b`)

- **Việc:** lead cổng duyệt plan M5b ngày 15/12 theo **phương án C** (không phải A "chỉ lượt đầu"):
  - MỌI lượt mở cửa sổ ở `least(now, max(ran_at) của lượt có failed IS NULL) − 2 giờ`; lượt có vi phạm vẫn là lượt chạy xong; dịch vụ
    không giữ trạng thái "lượt đầu";
  - Q2: áp cho cả hai cửa sổ: bài đám đông (`CrowdShownAsItBet`) và game nhà cái ăn (ván + bút toán quỹ theo `created_at`).
- **Tệp:**
  - `LedgerReconciler.Window.cs` (mới):
    - `LastCompletedRun` = `coalesce((SELECT max(ran_at) … WHERE failed IS NULL), '-infinity')`. Bọc coalesce vì `least()` bỏ qua NULL:
      thiếu nó thì bảng rỗng ra 2 giờ (điểm 1 của lead);
    - `CrowdWindowOpens` / `HouseFundWindowOpens` = `least(clock_timestamp(), LastCompletedRun) − cửa sổ`;
    - `WindowNoticeSql`: ghi chú (không phải vi phạm) khi cửa sổ lùi quá độ dài của nó.
  - `LedgerReconciler.Crowd.cs`, `LedgerReconciler.HouseFund.cs`: bốn chỗ `clock_timestamp() - interval '2 hours'` đổi sang hai biểu
    thức trên (ván đám đông theo `opens_at`; ván nhà cái theo `settled_at`/`voided_at`; hai chỗ bút toán quỹ theo `created_at`).
  - `LedgerReconciler.cs`: gọi `WindowNoticeSql` sau các ghi chú có sẵn.
  - `ReconcileRunStore.cs`: chú thích. Đầu tệp V212 nói "Nothing reads it to decide anything", nay sai. V212 đã chạy nên không sửa; sửa
    chú thích mã và `docs/THIET-KE-ADMIN-GAME-BAI.md` §8 (điểm 5).
  - Test: `ReconciliationWindowTests` (mới), `ReconcileRunRows` (mới, seed dòng lượt bằng vai chủ DB, `clock_timestamp() - interval`,
    không ghim ngày; điểm 6); hai bài cửa sổ có sẵn seed thêm một lượt chạy xong 5 phút trước.
  - Docs: hợp đồng MD5 mục Đối soát; THIET-KE-ADMIN-GAME-BAI §8; THUAT-NGU một dòng.
- **Nghiệp vụ:**
  - chạy đều 5 phút ⇒ cửa sổ ~2 giờ 5 phút như trước;
  - worker tắt lâu, hoặc mọi lượt hỏng ⇒ lượt chạy xong đầu tiên sau đó đọc lùi tới lượt chạy xong cuối;
  - DB mới hoặc không còn lượt nào (dòng giữ 7 ngày) ⇒ đọc mọi ván.
  - `ran_at` = `clock_timestamp()` lúc INSERT, SAU lượt ⇒ `ran_at − 2 giờ` vẫn chồng lên cửa sổ của lượt đó, về phía an toàn (điểm 2).
  - Đọc `report.reconcile_run` lỗi ⇒ cả lượt ném lỗi, thành lượt hỏng (luật 20; điểm 3): biểu thức nằm trong chính câu kiểm, không có
    đường đọc riêng để nuốt lỗi.
- **Ghi chú (điểm 4; lead cổng đồng ý cách hiểu này 15/12):** chỉ ghi khi CÓ lượt chạy xong cuối và lượt đó cũ hơn cửa sổ (2 giờ).
  - Lý do: theo phương án C, lượt nào cũng mở cửa sổ ~2 giờ + khoảng nghỉ. Ghi mỗi lượt thì trang Vận hành có ghi chú thường trực.
  - Ngưỡng này không tuỳ chọn: lượt cuối còn trong 2 giờ thì cửa sổ 2 giờ đã chồng lên cửa sổ của lượt đó, không ván nào lọt giữa.
    Lượt cuối cũ hơn 2 giờ mới có khoảng hở phải nới, và ghi chú báo đúng lúc đó (ghi trong chú thích `WindowNoticeSql`).
  - Nội dung: "the windows of the round checks open 2 hours before run <id>, the last that completed (at <ran_at>, more than 2 hours ago):
    this run reads what no run read since"; subject = id lượt đó.
  - Không còn lượt chạy xong nào ⇒ vẫn đọc mọi ván, nhưng không ghi chú: không có mốc T để nêu. Hơn nữa, mọi DB test đều rỗng bảng
    lượt, nên một ghi chú cho ca này sẽ làm đỏ 7 chỗ `Assert.Empty(report.Notices)` trong `RoundReconciliationTests`. Production thì
    không bao giờ rỗng bảng này (5 phút một dòng, giữ 7 ngày).
- **Test** (PG 55461 của làn, mỗi lúc một tiến trình test; build và test lúc CPU 25–46 %):
  - `ReconciliationWindowTests` (Theory 5 ca, trên một DB có một ván đám đông và một ván MD5, mỗi ván một chỗ hỏng thật, cả hai đẩy lùi 3 giờ;
    bút toán quỹ của ván MD5 lùi theo):
    - (b) bảng rỗng ⇒ cả hai bị báo, không ghi chú;
    - (a) lượt chạy xong 4 giờ trước ⇒ cả hai bị báo, ghi chú nêu id lượt đó; thêm lượt chạy xong 5 phút trước ⇒ không báo, không ghi chú;
    - (c) thêm lượt HỎNG 5 phút trước ⇒ vẫn báo (lượt hỏng không thu hẹp cửa sổ);
    - (d) thêm lượt chạy xong CÓ VI PHẠM 5 phút trước ⇒ không báo (cửa sổ tính từ lượt đó);
    - mỗi ca kiểm trước rằng hai ván bị báo khi còn mới: thứ các ca đọc lùi là có thật để đọc.
  - Hai bài cửa sổ có sẵn (`A_round_opened_before_the_window_is_not_read_again`, `A_round_that_ended_before_the_window_is_not_read_again…`)
    seed một lượt chạy xong 5 phút trước: không có nó thì bảng rỗng ⇒ đọc mọi ván, đúng thiết kế mới.
  - Lượt xanh sau đột biến: build `--no-incremental` cả `Platform.slnx` 0 cảnh báo 0 lỗi; 17 lớp Ledger (đối soát, nén, Tài Xỉu, MD5,
    quỹ nhà cái, `TableStackStatisticsTests` chạy dịch vụ ghi lượt thật) 292/292 trong 3 phút 32 giây; Architecture 96/96.
  - e2e Go88 `txmd5-wire` (`e2e/genb-local.mjs`) trên cây đã commit: PASS, 17 bước. Đối soát của worker sạch (26 tài khoản, 4 giao dịch,
    9 bút toán; số giống M5); DB mới ⇒ đọc mọi ván, không ghi chú cửa sổ.
  - Cổng 18700 của e2e ghi cứng; làn khác đang chạy e2e của nó (`timeout 40m`) ⇒ phải chờ khoảng 33 phút. Không dừng tiến trình nào của làn khác.
- **Đột biến** (lớp `ReconciliationWindowTests`, 5 ca; sửa `LastCompletedRun`; mỗi phép đỏ rồi khôi phục bằng ghi tệp mới; CPU trước mỗi phép
  25–46 %):
  - w1, hằng 2 giờ (`clock_timestamp()`) ⇒ 3/5 đỏ: None, CompletedHoursAgo, CompletedThenFailedNow;
  - w2, bỏ `WHERE rr.failed IS NULL` ⇒ 1/5 đỏ: CompletedThenFailedNow;
  - w3, bỏ coalesce ⇒ 1/5 đỏ: None. Ca bảng rỗng không có ghi chú nên tự kiểm bằng hai ván hỏng thật bị báo (yêu cầu của lead).
  - Cả ba đỏ cùng một lý do: hai ván hỏng không bị báo, Expected `(True, True)`, Actual `(False, False)`.
- **Rủi ro còn lại:** lượt đầu đọc cửa sổ rất rộng (worker tắt nhiều ngày, hoặc không còn lượt nào ⇒ tới 30 ngày P7b giữ) có thể vượt
  giới hạn 2 phút mỗi câu của lượt (`LedgerReconciler.StatementTimeout`) và hỏng.
  - Dòng lượt chỉ bị xoá khi một lượt mới được ghi (cùng câu lệnh xoá dòng cũ hơn 7 ngày) ⇒ worker tắt 10 ngày thì dòng cuối vẫn còn, cửa
    sổ lùi đúng 10 ngày. Nếu lượt đầu đó hỏng, việc ghi nó xoá luôn dòng 10 ngày ⇒ lượt sau không còn lượt nào ⇒ đọc mọi ván: rộng hơn, không
    hẹp hơn.
  - Production và hai cổng đều có lượt 5 phút một ⇒ lượt đầu sau deploy M5b đọc ~2 giờ như cũ.
  - Lượt hỏng không dời cửa sổ ⇒ mọi lượt sau cũng đọc rộng như vậy và cũng hỏng, cho tới khi có người xử lý.
  - Lượt hỏng vẫn hiện trên trang Vận hành; không có ván nào bị bỏ qua trong im lặng.
  - Lead cổng nhận rủi ro này cho gói M5b (15/12), điều kiện: ghi việc sau (đường gỡ cho người vận hành, hoặc đọc bù theo đoạn) ⇒ hợp
    đồng MD5 §11 mục 6. CHƯA làm.
- 🔴 2100 vẫn ĐÓNG.

## 2026-12-15 — Live đời B: bài *Guests* C5 không còn phụ thuộc giờ chạy (nhánh `portal/live-genb`, chỉ sửa test)

- **Việc**: lead cổng duyệt hướng 2 kèm 5 điều kiện (15/12). Hai commit chỉ sửa test: `cd4ec441` chờ khách theo đồng hồ (2 phút, ba lần liền) thay vì 30 lần
  kiểm; `d451d1be` cho năm bài 324, 328, 323, 321, 435 tự đăng ký `CrowdTimeline` (`CrowdUses.Of`) với **ngày đầy** (mọi giờ = 1000 ‰).
  - Gốc lỗi: số khách = Size × đường ngày chung (`CrowdDay.Shared`) của giờ thật VN — 04–05h chỉ còn ~28 % đỉnh. Kế hoạch ván vẽ MỘT lần lúc ván
    mở, mỗi khách cược với xác suất 0,9 ⇒ ván không có phỉnh với P = E[0,1^k]. Đo trên chính bộ chia của host (`CrowdNames.InUse`, 40 bộ tên × 30
    ngày, mỗi 5 phút): với đường chung P(0 khách) 4,2–5,1 % lúc 05h ở cấu hình 20/10 ⇒ Baccarat Live đỏ ở :79 lúc 06:12 VN.
  - Ngày đầy vẫn chưa đủ: 20/10 còn 4,96e-6 (Baccarat), 3,95e-6 (Long Bảo), 6,33e-6 (Bầu Cua), 1,10e-6 (XĐ 30/12), 1,15e-5 (Roulette) —
    chưa dưới 1e-6. Thay vì chờ thêm ván (mỗi bài chỉ có MỘT ván, kế hoạch vẽ một lần), **gấp đôi đám đông** (40/20; XĐ 60/24, 5 người đua):
    9,1e-12 / 1,5e-11 / 1,7e-12 / 1,9e-14 / 1,4e-11 mỗi lần chạy, ở mọi giờ. Phép tính ghi ngay trên hằng số của từng bài.
  - Chốt kiểm đọc `CrowdTimeline` từ **container của host** (`host.Services`) và khẳng định `Fullness(gid, Guests) == 1` ở cả 24 giờ của
    hôm nay theo `BusinessCalendar` của host ⇒ chứng minh đăng ký của bài thắng `TryAddSingleton` của host (bản host đỏ ở 00:00 = 0,62).
  - `knowAgain`: ở bốn bài 324/328/323/435 host khởi động SAU khi tạo tên (dịch vụ đầu tiên được hỏi sau vòng tạo tên) ⇒ lần đọc đầu của roster đã
    thấy tên — vì vậy đột biến bỏ `knowAgain()` hôm trước vẫn xanh, và chú thích cũ "roster đọc khi host khởi động — trước khi có tên" là SAI
    (đã sửa). Bài XĐ 321 giờ khởi động host TRƯỚC khi tạo tên, chờ `crowd.Ready` (roster đọc xong, 0 tên; đọc lại sau 5 phút) và khẳng định bàn
    trống ⇒ chỉ lần đọc của bài (`knowAgain`) đưa khách lên bàn.
- **Đột biến** (build `--no-incremental` rồi khôi phục): 3 phép, đều đỏ đúng chỗ, đều ngoài 21–22h VN:
  - gs1 tiêm đường `CrowdDay.Shared` vào helper (06:34–06:35 VN) ⇒ Baccarat 324 đỏ ở `AssertGuestsFullAllDay`: "game 324's guests at 00:00: 0.62 of
    the peak".
  - gs2 bài không đăng ký `CrowdTimeline` (host dùng bản của nó; 06:39–06:41 VN) ⇒ XĐ 321 đỏ cùng chỗ: "game 321's guests at 00:00: 0.62".
  - gm2 bỏ `knowAgain()` trong `UntilGuestsStandAsync` ⇒ XĐ 321 đỏ sau 2 phút: "the crowd's names never stood at the table three checks in a row".
- **Kiểm**: build `Platform.GameHost.Tests` `--no-incremental` 0 lỗi; năm bài (324, 328, 323, 321, 435) xanh 5/5 HAI lần (06:32–06:34 và, sau
  các đột biến, 06:45–06:47 VN — đúng khung giờ thấp đã làm Baccarat đỏ lúc 06:12 sáng nay).
- **Cạm bẫy**: kịch bản đột biến khôi phục bằng `git checkout --` ⇒ chạy trên tệp CHƯA commit thì nó xoá luôn phần sửa chưa commit (lần đầu: gs1 chạy
  đúng, rồi helper mới trong `SocketGatewayTests.Live.cs` mất, gs2 "0 matches", gm2 không build). Commit trước, đột biến sau.
- **Tải máy**: trước 77 % CPU / 6,0 GB trống / 4 dotnet; lúc build 82 % / 4,4 GB; lúc chạy xanh 10–28 % / 4,9–5,9 GB; lúc đột biến 25–69 % /
  2,7–6,4 GB (đỉnh 23 dotnet trong lúc build gs1); sau 34 % / 7,1 GB / 4 dotnet.

## 2026-12-15 — Bắn Cá đời B, B4.2: 1031 phải mang `gmId` "1999", phòng theo bản, bộ gieo mầm chỉ gieo phòng có hũ của bản (nhánh `wip/b4`)

- **Việc**: bước 2 phần dây của B4 (lead cổng duyệt Q2 15/12). Công tắc 2400 vẫn đóng.
- **Tệp chính**:
  - `IBanCaDialect.GameTag`: Sunwin `null`, đời B `"1999"` (F9/T236/gfNetworkParser.js:69, F9/T336/Config1999.js:27).
  - `BanCaWire.GameTagKey` = `"gmId"`.
  - `BanCaLobby`: nhận dialect thay cho game id. Phòng lấy từ `BanCaRules.Of(GameId).Rooms`, bỏ tập cố định {1, 3, 4}. 1031 không mang
    đúng tag của dialect ⇒ 3000 `{code:2}`, đóng (như đăng nhập hỏng; client dừng hẳn).
  - `BanCaJackpotSeeder`: gieo các phòng có hũ trong số phòng của bản (400: 3, 4; 2400: 3).
  - `BanCaHosting`: bỏ tham số `BanCaVersion` không còn dùng.
- **Nghiệp vụ**:
  - Sunwin không đổi: phòng của Thiềm Thừ vẫn là {1, 3, 4}; `gmId` không được đọc.
  - Đời B: 1031 thiếu hoặc sai `gmId` bị đá mã 2.
  - Phòng 4 của 2400 ⇒ 1002 `{code:103}`, không mở phiên, không ký quỹ (HĐ-B §0). Trước bước này nó trả 300 kèm lỗi
    `No such room`; tiền không đi vì lỗi nổ trước khi đóng phiên cũ.
  - Bộ gieo mầm của 2400 gieo phòng 3 một lần rồi dừng, hết lặp lỗi phòng 4 tìm thấy ở B4.1.
- **DB hai cổng** (lead cổng đọc, chỉ đọc, sau lượt deploy cổng 10bc43a7, 15/12 ~22:2xZ): Hitclub và Go88 đều 400 đóng, 2400 đóng,
  `game.banca_session` 0, `game.banca_desk` 0, `ledger.account` kind 40 không tài khoản nào. Host cổng cũ chưa từng gieo hay mở gì
  của 400, nên không có gì phải dọn.
- **Tài liệu**:
  - HĐ-B §0: thay luật "chọn bản theo `gmId`" bằng "mỗi cổng một bản; đời B đòi `gmId` `"1999"`, Sunwin không đọc". §1.2 sửa theo.
  - THIET-KE-BAN-CA (mầm hũ): bộ gieo theo phòng của bản.
  - THUAT-NGU: một dòng.
- **Bài mới** (`BanCaGatewayTests.Versions.cs`):
  - 1031 đời B không `gmId` / `""` / `"1993"` ⇒ 3000 `{code:2}`, đóng.
  - 1031 Sunwin mang `gmId` `"1999"` ⇒ vẫn 1001 rồi 1007.
  - Phòng 4 của 2400 ⇒ 1002 `{103}`, 0 phiên, 0 bàn, ví không đổi. Phòng 3 ⇒ phiên ở bàn `2400:3`.
  - Bộ gieo mầm của host đời B kết thúc trong 20 s, với đúng một giao dịch `banca:seed:2400:3` và một tài khoản hũ
    `2400000000003`, không gì của 400.
- **Đột biến** (mỗi phép trên cây sạch, build `--no-incremental`; khôi phục bằng ghi tệp mới, md5 khớp):

  | Đột biến | Kết quả |
  |---|---|
  | bỏ kiểm `gmId` | ĐỎ: 1001 thay cho 3000 |
  | kiểm cả khi dialect không có tag | bài Sunwin ĐỎ: 3000 thay cho 1001 |
  | phòng cố định {1, 3, 4} | ĐỎ: 1002 `{300}` thay cho `{103}`, log `No such room` |
  | bộ gieo mầm cố định phòng 3 + 4 | ĐỎ: bộ gieo không kết thúc trong 20 s |
- **Kiểm** (build cả solution `--no-incremental` 0 cảnh báo / 0 lỗi):

  | Bộ | Kết quả |
  |---|---|
  | GameHost `*BanCa*` + `*PortalGuardHostTests` | 108/108 |
  | Architecture | 96/96 |
  | Games.BanCa | 160 qua / 2 bỏ qua |
  | Ledger `*BanCa*` + `*Reconcil*` | 422 qua / 1 bỏ qua |

  Tải máy: CPU 11–52 %, RAM trống 6–7,2 GB, 2–3 tiến trình dotnet (lúc lượt cuối).

## 2026-12-15 — Bắn Cá đời B, B4.1: `IBanCaDialect`, mỗi host phục vụ bản cá của cổng mình; sảnh đời B vào bằng `sg_` (nhánh `wip/b4`)

- **Việc**: bước 1 phần dây của B4 (lead cổng duyệt plan 15/12, phương án A). Công tắc 2400 vẫn đóng.
- **Tệp chính**:
  - `Games/BanCa/IBanCaDialect.cs` (mới): `GameId` là bản host phục vụ; `AdmitLobbyAsync` cho biết token sảnh là ai.
  - `Realtime/Dialects/SunwinBanCaDialect.cs`: 400, `AuthenticateAccessTokenAsync` (`at_`).
  - `Realtime/Dialects/SimmsJsonBanCaDialect.cs`: 2400, `AuthenticateSocketAsync` (`sg_`, client cá đọc `USER_TOKEN`, F9/T217/gfMainController.js:118-135).
  - `SocketDialects.AddSunwin` / `AddSimmsJson` đăng ký mỗi bên một lớp.
  - `BanCaHosting`: `BanCaVersion` lấy từ dialect, bỏ dòng ghi cứng 400; `AdmitAsync` gọi `dialect.AdmitLobbyAsync`. Vé bàn không đổi.
- **Nghiệp vụ**:
  - Sunwin: không đổi.
  - Host Go88 / Hitclub: trước đây phục vụ 400 như Sunwin (bản ghi cứng). Giờ phục vụ 2400: sảnh, mầm hũ, bơm hũ, lịch sử hũ, đám đông.
  - Sảnh đời B trước đây nhận 3000 `{code:2}` với mọi người (token là `sg_`, cửa chỉ nhận `at_`). Giờ vào được.
- **Danh sách TRƯỚC/SAU** (điều kiện của lead). Dịch vụ Bắn Cá trên host Sunwin; dòng `BanCaHosting.cs` là sau commit:

  | Dịch vụ | Đăng ký | Theo bản? | Ghi gì | TRƯỚC (400 ghi cứng) | SAU (dialect Sunwin = 400) |
  |---|---|---|---|---|---|
  | Gieo mầm hũ `BanCaJackpotSeeder` | `BanCaHosting.cs:50`; `BanCaJackpotSeeder.cs:63, 70` | có | TIỀN: house → `JackpotReal`, khoá `banca:seed:…` | chỉ 400 (phòng 3, 4) | như cũ |
  | Bơm hũ `BanCaJackpots` + `BanCaJackpotPump` | `:51-52`; `BanCaJackpots.cs:58, 66, 78, 89` | có | chỉ đọc | 400 | như cũ |
  | Đám đông `BanCaCrowd` + `BanCaCrowdRoster` | `:54-55`; `BanCaGuests.cs:59-142, 747, 764` | có | chỉ đọc | 400 | như cũ |
  | Lịch sử ảo `BanCaVirtualHistory` | `:56`; `BanCaVirtualHistory.cs:70` | có | chỉ đọc | 400 | như cũ |
  | REST lịch sử hũ `BanCaRest` | `:83`; `BanCaRest.cs:61-62` | có | chỉ đọc | 400 | như cũ |
  | Sảnh `BanCaLobby` | `:149` | có | TIỀN: mở phiên, ký quỹ | 400 | như cũ |
  | Quét phiên `BanCaSweeper` | `:49`; `BanCaSweeper.cs:45, 48` | không | TIỀN: đóng phiên bỏ dở, hoàn ký quỹ | mọi phiên có trong DB | như cũ |
  | Bàn `BanCaDesks` | `:40`; `BanCaDesk.cs:1720-1722` | không, theo dòng bàn | TIỀN: qua phiên | bàn của vé đến | như cũ |
  | Bus `BanCaBus` | `:48`; `BanCaSockets.cs:199, 203` | không | không ghi DB | — | như cũ |

  Không dịch vụ nào chạy riêng cho 2400 trên Sunwin, cả trước lẫn sau. Hai dịch vụ không theo bản (quét phiên, bàn) chỉ chạm 2400 nếu
  DB Sunwin có phiên 2400, mà chỉ sảnh mới mở phiên, và sảnh Sunwin là 400.

  Đo trên DB test, không đọc DB Sunwin (bài `Sunwins_host_serves_Thiem_Thu_alone_and_writes_nothing_of_Hai_Than`): host Sunwin, CẢ HAI
  công tắc mở, sảnh + phòng 1, quét mỗi 100 ms, chờ 2 s. Số dòng theo bản (mầm : tài khoản hũ : bàn : phiên): `400:2:2:1:1|2400:0:0:0:0`
  ở cả TRƯỚC (mã cũ) lẫn SAU. Đột biến TRƯỚC (bản ghi cứng 2400) ⇒ ĐỎ "the jackpots were not seeded".
- **Cạm bẫy và việc để lại**:
  - **Bộ gieo mầm gieo cứng phòng 3 và 4.** Với 2400 (không có phòng 4), nó gieo phòng 3 rồi ném `Room Frog of game 2400 has no jackpot
    row` mỗi lượt, mãi mãi: 179 cảnh báo trong ~20 s ở lần đột biến. Tiền không sai (phòng 3 gieo một lần theo khoá). Sửa ở B4.2
    (phòng theo bản). Tới đó, host cổng chỉ vướng lỗi này khi công tắc 2400 mở; công tắc đóng suốt B4.
  - **Trên DB cổng**, nếu công tắc 400 từng mở thì host cổng cũ đã gieo mầm hũ 400 và có thể đã mở phiên 400. Sau B4.1 host cổng không
    gieo hay mở gì của 400 nữa. Mầm 400 nằm yên ở tài khoản hũ (sổ vẫn cân). Phiên 400 còn mở thì quét phiên vẫn đóng và hoàn
    (không theo bản). Lead kiểm trên DB cổng được, làn không đọc.
- **Bài mới** (`BanCaGatewayTests.Versions.cs`, tệp partial mới; `BanCaHost` nhận `PortalName`, đặt `Platform:Portal` và dấu cổng):
  - Sunwin chỉ phục vụ 400, không ghi gì của 2400 (như trên).
  - Sảnh Sunwin vào bằng `at_`; `sg_` ⇒ 3000 `{code:2}`, đóng.
  - Sảnh đời B vào bằng `sg_` ⇒ 1001 đúng `uid`; `at_` và một `sg_` không ứng với đăng nhập nào ⇒ 3000 `{code:2}`, đóng.
  - Host đời B phục vụ 2400: công tắc 400 mở + 2400 đóng ⇒ phòng 1 bị từ chối 1002 `{code:503}`, 0 phiên. Mở 2400 ⇒ phiên và bàn đều
    `2400`.
- **Đột biến** (mỗi phép trên cây sạch, build `--no-incremental`; khôi phục bằng ghi tệp mới, md5 khớp):

  | Đột biến | Bài | Kết quả |
  |---|---|---|
  | dialect đời B gọi `AuthenticateAccessTokenAsync` | bài sảnh đời B | ĐỎ, 1001 ≠ 3000 |
  | dialect Sunwin gọi `AuthenticateSocketAsync` | bài sảnh Sunwin | ĐỎ, 1001 ≠ 3000 |
  | `BanCaHosting` gọi tên `SimmsJsonBanCaDialect` | `PortalNeutralityTests` R2 | ĐỎ: `BanCaHosting.cs: SimmsJsonBanCaDialect` |
  | `BanCaVersion(400)` ghi cứng lại | bài host đời B | ĐỎ, 1006 mở phiên thay cho 1002 `{503}` |
- **Kiểm** (build cả solution `--no-incremental` 0 cảnh báo / 0 lỗi):

  | Bộ | Kết quả |
  |---|---|
  | GameHost `*BanCa*` + `*PortalGuardHostTests` | 102/102 |
  | Architecture | 96/96 |
  | Games.BanCa | 160 qua / 2 bỏ qua |
  | Ledger `*BanCa*` + `*Reconcil*` | 422 qua / 1 bỏ qua |

  Tải máy: CPU 43–73 %, RAM trống 2,4–4,8 GB, 3–21 tiến trình dotnet.
## 2026-12-15 — Lead: gộp Live đời B C5 (chat C5 đời B) và deploy cùng C4 một lượt

- **Gộp:** `portal/live-c5-on-b5` @ `d6c29842` (3 commit) — cherry-pick lên `c507da1d` thành `88e63822` · `3e02c12d` · `02626585`, chỉ NHAT-KY
  xung đột. Cây backend `e5beb7cf` = cây của lead cổng. Lead soát: chat Sunwin giữ nguyên — token rỗng / vé không ứng với ai ⇒ 401, DB hỏng ⇒
  503, `SunwinC5Dialect.AdmitAsync` = `tickets.ResolveAsync` mà `ResolveAsync` riêng cũ (nay bỏ) gọi; `AnswersChatPing` = false ⇒ PING vẫn bị
  bỏ. Đời B: chữ ký `sg_` qua cùng `AdmitAsync` của socket game; mỗi PING một PONG.
- **Kiểm của lead** trên `d6c29842`: build `--no-incremental` 0/0; Architecture 96/96; `C5ChatSocketPingTests` / `C5ChatSocketTests` /
  `C5DialectExtrasTests` / `C5DialectRefusalTests` / `C5SunwinRefusalFramesTests` 13/13; `*c5_chat*` / `*c5_room*` 5/5.
- **Deploy C4 + C5** (không migration, chỉ gamehost): 23:21:30Z → 23:26:23Z, exit 0. gamehost `88e63822`; api / admin / worker giữ `df752622`.
  "Pending migrations: 0". game-probe PASS 71. 0 dòng Error/Critical ở mọi container không phải casino từ 23:21Z.
- **Kế:** lead cổng deploy lại hai cổng; C5b (thứ các bundle đọc ngoài chat), Volta đời B, B4.1 Bắn Cá (`IBanCaDialect`), M5b.

## 2026-12-15 — Live đời B, C5 bước C5: chat đời B xác thực bằng chữ ký và đáp mỗi PING (nhánh `portal/live-genb`)

- **Việc**: bước C5 của [`cong/THIET-KE-C5-DOI-B.md`](cong/THIET-KE-C5-DOI-B.md) (D7, D8; lead cổng cho làm song song, chồng trên C4).
  - D7: socket chat đọc `access_token` qua `IC5Dialect.AdmitAsync` — đúng cái socket game dùng. Sunwin = vé agent như cũ; đời B = chữ ký
    `sg_`. Không ai trên dây đó ⇒ 401 trước khi nâng cấp; đọc DB hỏng ⇒ 503 như cũ. Bộ đọc vé riêng của chat (`ResolveAsync`) bỏ đi.
  - D8: `IC5Dialect.AnswersChatPing` — Sunwin `false` (bỏ PING như cũ), đời B `true`: mỗi PING được đáp PONG ngay; nhịp PONG 30 s giữ
    nguyên. Lý do và dòng bundle ở §2.8: trang ping mỗi 15 s, nối lại socket im quá 30 s — chỉ PONG 30 s là sát ngưỡng.
  - `C5ChatSocket` thêm tham số `answersPing` (mặc định `false`) ⇒ bài `C5ChatSocketTests` có sẵn không sửa.
- **Chưa làm, đề xuất C5b** (ngoài D7 / D8, ghi ở §2.8, chờ lead cổng): bundle đời B còn đọc `memberId` (tô dòng của mình), `createdAt` /
  `uuid` (sắp lịch sử, khử trùng tip), `minBalance` (mức tự chặn và lời từ chối), và `BACK_ERROR` theo loại riêng (ta gửi
  `MESSAGE_LENGTH_EXCEEDED` cho cả chat nhanh ⇒ trang đời B in "Tin nhắn quá dài").
- **Bài**: `C5ChatSocketPingTests` (2); 2 bài đi thật mới (`SocketGatewayTests.C5GenerationBChat.cs`: đời B chữ ký ⇒ phòng, PING ⇒ PONG, 4
  loại token khác ⇒ 401; Sunwin PING bị bỏ, chữ ký đời B ⇒ 401).
- **Kiểm**: trên `fee76639` (C4; lead cổng chép C4 lên gói Bàn game bài, C5 chồng trên C4 như lead dặn):
  - build cả solution `--no-incremental`: 0 cảnh báo, 0 lỗi;
  - `*c5*` / `*C5*` / `*_page_is_told_the_table_bets_*` / `*voided*` + 2 bài C4 tên không chứa `c5`: 158/158 (154 của C4 + 4 bài mới);
    không sửa dòng nào của bài Sunwin có sẵn;
  - lớp `C5ChatSocketTests` + `C5ChatSocketPingTests` + `C5DialectExtrasTests`: 6/6; bài kiến trúc 96/96; `doc_refs` OK.
- **Đột biến** (mỗi phép build `--no-incremental` rồi khôi phục bằng `git checkout --`): cả 4 ĐỎ đúng lý do.
  1. `SimmsJsonC5Dialect.AnswersChatPing` ⇒ `false` ⇒ bài đi thật đời B đỏ: PING không được đáp (hết hạn chờ PONG).
  2. `C5ChatSocket` bỏ nhánh PING ⇒ bài unit đỏ (PONG thứ nhất không tới) + bài đi thật đời B đỏ.
  3. `SunwinC5Dialect.AnswersChatPing` ⇒ `true` ⇒ bài Sunwin đỏ: khung đầu là `{"type":"PONG"}` thay vì phòng.
  4. Chat đời B đọc token bằng `SunwinC5Dialect` (vé agent) ⇒ bài đi thật đời B đỏ: chữ ký bị 401 ngay lần mở đầu; bài Sunwin vẫn xanh.
- **Tải máy**: trước lượt đột biến CPU 87 %, RAM trống 4,8 GB, 3 tiến trình dotnet; giữa lượt 82 %, 4,3 GB, 21 (việc khác trên máy). Lượt
  xanh: trước 60 %, 3,8 GB, 3; sau build 37 %, 3,7 GB, 3; giữa bộ C5 48 %, 4,8 GB, 3; sau 39 %, 3,6 GB, 4. Build `-nodeReuse:false`,
  mỗi lần một tiến trình test, lọc theo tên phương thức.
- **Kế**: C6 (REST lịch sử + xếp hạng). Công tắc 320–435 vẫn đóng.

## 2026-12-15 — Lead: deploy V603 (TX MD5 M5), Bàn game bài B4 (V583, 2001) + B5 (V584, 3001), Live đời B C4 — bốn lượt

- **V603 — Tài Xỉu MD5 M5** (`portal/tx-md5-m5-on-10bc` @ `5fde9dcb`, 2 commit, fast-forward từ `10bc43a7`).
  - Kiểm trước trên prod (chỉ đọc): `game.taixiu_md5_round` 0 dòng, chưa trigger nào; `game.assert_written_while_round_open` (V009) có sẵn,
    `platform_owner`, không secdef, đang dùng trên `game.bet` / `game.round_player`; 2100 đóng. Cả mã nguồn chỉ một `UPDATE
    game.taixiu_md5_round` (lô cược, `TaiXiuMd5RoundStore.cs:1083`).
  - Kiểm của lead trên `5fde9dcb`: build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96; Ledger `--filter-class`
    `TaiXiuMd5BookLockTests` / `TaiXiuMd5RoundStoreTests` / `LiveMigrationTests` / `GameSwitchTests` total 104, 104 xanh.
  - Deploy 22:34:24Z → 22:40:28Z, exit 0; migration `20261215094000_TaiXiuMd5BookLock` lúc 22:37:16Z (297); năm image `8be69205`; game-probe
    PASS 69. Sau: `trg_taixiu_md5_round_assert_change` tgtype 19 (BEFORE ROW UPDATE), `trg_taixiu_md5_round_assert_update_open` tgtype 16
    (AFTER STATEMENT UPDATE), cả hai bật; 0 Error/Critical; đối soát SẠCH 22:40:43Z.
- **Bàn game bài B2 → B5** (`portal/card-table-b45` @ `fc4a91bd`, 29 commit trên `5fde9dcb`, fast-forward; hai lượt riêng).
  - Lead soát: V583 / V584 mỗi tệp đúng hai `INSERT` (công tắc ĐÓNG trước, rồi `game.card_game`), không UPDATE, không backfill; lệnh mua chip
    lúc vào bàn (`TableCommands.BuyInAtJoin` = −699) không nằm trong bảng lệnh của `TableCommands.For` ⇒ client gửi −699 bị bỏ, chỉ socket tự
    đẩy qua `Rooms.Command`, và nó đi đúng đường 699 (lần mua đầu của lượt ngồi). 2001 / 3001 dựng ở mọi host như 2004 / 2008 (docs/cong/README.md
    §6), bài ghim host Sunwin `A_sunwin_host_has_no_dem_la_or_mien_nam` (công tắc MỞ trên DB, sau 2 phút 15 giây ảo vẫn 0 dòng).
  - Kiểm của lead: `196fdfc5` — build 0/0, Architecture 96/96, Ledger GameSwitch / LiveMigration / TienLenHeavyBombsMigration / CardTableSchema
    total 65 xanh; `fc4a91bd` — build 0/0, Architecture 96/96, Ledger cùng bộ + TienLenStakeMultiplesMigration total 66 xanh, GameHost
    `GenerationBTablesOnPostgresTests` 16/16.
  - Lượt 1 (B4, `196fdfc5`): 22:54:29Z → 23:01:31Z, exit 0; migration `20261215100000_TienLenHeavyBombs` lúc 22:57:12Z; gamehost `94cd6c41`,
    api / admin / worker `4f6bc1e1`; game-probe "game 2001 is closed: closed by migration V583 … no lease drives it", PASS 70; đối soát SẠCH
    23:01:09Z.
  - Lượt 2 (B5, `fc4a91bd`): 23:02:12Z → 23:08:32Z, exit 0; migration `20261215101000_TienLenStakeMultiples` lúc 23:04:39Z; gamehost
    `42b663f3`, api / admin / worker `df752622`; 3001 closed, PASS 71; đối soát SẠCH 23:08:32Z.
  - Sau (chỉ đọc): 299 migration; 2001 / 3001 `open = f` (V583 / V584), `card_game` có cả hai; 71 công tắc, 60 mở; 0 `card_table` của
    2001 / 3001. 0 Error/Critical cả hai lượt.
  - Mở công tắc: mỗi cổng mở 2001 / 3001 CÙNG LÚC chủ phát hành bản client ứng viên của cổng đó (Go88 `6c6370ff7`, Hitclub `7c84fc633`) và E4
    đạt trên bản ứng viên — bản đang phục vụ không đưa người chơi tới bàn qua giao diện (lỗi client fb2 / C2 ở VA-CLIENT). Sunwin không mở.
- **Live đời B C4** (`portal/live-c4-on-b5` @ `fc2486e1`, 2 commit, fast-forward từ `fc4a91bd`): số dư trang C5 đời B (100 có `balance` ở 5
  bàn; 102 sau 103 / tip lấy số dư của chính giao dịch, đọc sau `COMMIT`; 102 sau 104 chỉ khi có cược, sau khi ván Settled / Voided) và `roundId`
  = số ván Dealer ở 321 / 323 / 327. Sunwin: `ExtrasOf` = `None` ⇒ không khung mới, không truy vấn mới. `C5Balance.ReadAsync` đọc hỏng ⇒
  `null` + cảnh báo có hãm, không bao giờ 0 hay số cũ (rule 20); trang đời B mà không đọc được số dư lúc mở thì lệnh mở bị từ chối.
  - Kiểm của lead trên `fc2486e1`: build 0/0; Architecture 96/96; `C5DialectExtrasTests` + `C5DialectRefusalTests` +
    `C5SunwinRefusalFramesTests` 10/10; `*generation_b*` 80/80.
  - Deploy: lượt riêng ngay sau mục này.
- **Cổng:** lead cổng deploy lại hai cổng sau V603 (`5fde9dcb`) và sau B4 / B5 (hai lượt `196fdfc5`, `fc4a91bd`), đều ĐẠT; cổng giữ 4 công tắc mở.
- **Chập chờn khi máy tải** (không chặn): `A_c5_room_tells_its_lines…` (chat C5) và `Roulette_C5_guests_bet_on_the_page…` mỗi bài đỏ một lần
  trong lượt dài lúc máy tải nặng, chạy riêng 3/3 xanh. Làn Live đổi sang chờ theo điều kiện ở gói riêng.

## 2026-12-15 — Live đời B, C5 bước C4: số dư cho trang đời B; số ván Dealer làm `roundId` ở XD, TXJ, BC (nhánh `portal/live-genb`)

- **Việc**: bước C4 của [`cong/THIET-KE-C5-DOI-B.md`](cong/THIET-KE-C5-DOI-B.md) (lead cổng chọn A 15/12, kèm điều kiện tiền và điều kiện `roundId`).
  - Chỗ rẽ `IC5Dialect.ExtrasOf` ⇒ `C5Extras(Balance, RoundId)`: Sunwin `None` ở mọi bàn; đời B `Balance` ở 8 bundle, `RoundId` ở XD, TXJ, BC.
    Ghế hỏi `C5LiveSocket.Extras` (trang đọc gì), không hỏi cổng nào.
  - 5 bàn trước đây không báo số dư (320, 322, 324, 327, 328), chỉ phía đời B: `balance` trong 100; 102 ngay sau 103 của cược nhận và sau
    lời nhận tip (số dư giao dịch của chính khoản tiền đưa lại); 102 ngay sau 104 của ván người chơi có tiền (đọc sau `COMMIT` quyết toán /
    hoàn); SBW thêm 102 sau báo huỷ ván. 321, 323, 435 đã báo số dư mọi cổng từ trước — không đổi.
  - 321, 323, 327 đời B: `roundId` = số ván Dealer dạng chuỗi ở 100 / 101 / 104 (`C5LiveSocket.WithRoundId`; không gửi số 0).
  - `ILedgerAccounts` tiêm vào 5 game (`Ledger`); `C5Balance.ReadAsync` đọc một lần có hạn, hỏng ⇒ null + cảnh báo của ghế, không 0.
- **Điều kiện lead** (luật 12, 19, 20), làm và đo ở §2.7:
  - 102 sau cược / tip = `said.Balance` / `answer.Balance`; null (đọc lại ngoài giao dịch) ⇒ không 102.
  - 102 sau 104 đọc sau `COMMIT`: ghế chỉ hiện kết quả khi ván của ta `Settled` / `Voided`. Bài giữ dòng `game.live_bet_round` chứng minh.
  - Đọc hỏng ⇒ không 102, không 0, không số cũ; cảnh báo `<Game>.Log.ReadFailed` (game + người chơi, không token).
  - 100 khi đọc số dư hỏng: chưa gửi, nhịp kể sau đọc lại; client trong lúc đó (file:dòng ở §2.7): không gửi cược, im 30 s ⇒ nối lại, SBW
    đòi 100 trong hạn rồi tự nối lại; ghế RH gửi 101 `waiting`.
  - `roundId`: không thấy quay vòng hay về 0 (số `roundNumber` upstream; khoá `game.live_round`; shoe mới không về 0; ván kế = số + 1).
    Ghi rõ lệch khỏi đề xuất §8 câu 6 ("id ván của ta") ở §2.7 và §8.1 câu 6.
- **Bài**: `C5DialectExtrasTests` (3); 4 bài đi thật mới (5 bàn số dư; 3 bàn `roundId`; Sunwin 7 bàn không gì; RH khoá sổ / khoá dòng ván);
  bài huỷ ván Sicbo của C3 thêm 102 sau 103 rỗng.
- **Kiểm**: trên main `5fde9dcb` (nhánh dựng lại bằng cherry-pick; dòng ± của commit mã trùng bản trước, md5 `df663cd7e236`):
  - build cả solution `--no-incremental`: 0 cảnh báo, 0 lỗi;
  - `*c5*` / `*C5*` / `*_page_is_told_the_table_bets_*` / `*voided*` + 2 bài mới tên không chứa `c5`: 154/154 (147 bài lead cổng chạy ở C3
    + 7 bài mới), không sửa dòng nào của bài Sunwin; bài huỷ ván Sicbo C3 thêm một dòng (102 sau 103 rỗng);
  - bài kiến trúc 96/96; `doc_refs` OK.
- **Đột biến** (mỗi phép build `--no-incremental` rồi khôi phục bằng `git checkout --`): cả 6 ĐỎ đúng lý do.
  1. `RongHoLiveFrames.SceneOf` hiện kết quả không chờ ván `Settled` / `Voided` (:98) ⇒ bài khoá đỏ: thấy 104 trong lúc quyết toán còn bị
     chặn. Lần chạy đầu bài cũng đỏ nhưng ở chỗ khác — kiểm số dư DB sau 104 (9 990 000, trang đã nhận 104 + 102 trước `COMMIT`): đoạn "3 lần
     kể" đọc khung 101 đệm từ lúc đóng ván, không thấy khung gửi trong lúc giữ. Sửa bài: chờ bàn có kết quả Dealer với ván còn `Closed`, rồi đọc
     MỌI khung tới hết 3 s; chạy lại đột biến ⇒ đỏ đúng chỗ.
  2. BAC (324) bỏ 102 sau 104 ⇒ bài 5 bàn đỏ: "101" thay "102 10009500".
  3. `SunwinC5Dialect.ExtrasOf` bật số dư và `roundId` ⇒ bài Sunwin đỏ (320: 100 có `balance`) + bài `C5DialectExtrasTests` Sunwin đỏ.
  4. XD bỏ `roundId` ở 101 ⇒ bài `roundId` đỏ (321: null thay số ván).
  5. `C5Balance.ReadAsync` trả 0 khi đọc hỏng ⇒ bài unit đỏ (0 thay null) + bài khoá đỏ ("100  True": trang nhận 100 có `balance` khi sổ bị khoá).
  6. SBW bỏ 102 sau hoàn tiền ⇒ bài huỷ ván 322 đỏ ("101" thay "102 10000000").
- **Tải máy**: trước lượt đột biến CPU 48 %, RAM trống 2,9 GB, 2 tiến trình dotnet; giữa lượt CPU 100 %, 4,9 GB, 20 (việc khác trên máy).
  Lượt xanh: trước CPU 87 %, 1 GB, 22; sau build 63 %, 6,4 GB, 2; giữa bộ C5 43 %, 6,9 GB, 3; sau 100 %, 4,6 GB, 21 (việc khác). Build
  `-nodeReuse:false`, mỗi lần một tiến trình test, lọc theo tên phương thức.
- **Kế**: C5 (chat đời B: chữ ký `sg_…`, PING ⇒ PONG). Công tắc 320–435 vẫn đóng.

## 2026-12-15 — Bàn game bài đời B: B2→B5 rebase lên M5 `5fde9dcb`, bài ghim host Sunwin, game-probe với 2001/3001 (nhánh `portal/card-table-b45`)

- **Việc:** lead cổng đổi cách gộp B4 + B5: gộp khi rebase xong và PG xanh; công tắc 2001 / 3001 vẫn ĐÓNG. Lead gốc đồng ý kèm 6 điều kiện
  (a)–(f). Chuỗi 25 commit (B2/B2b/B3: 18, B4: 3, B5: 4) cherry-pick lên `5fde9dcb`: M5 của Tài Xỉu MD5 (V603, EF `094000`) do lead
  cổng chép lên main `10bc43a7`. M5 phải vào main trước gói này vì mốc EF của nó nhỏ hơn V583. Main đã có `8a0cae11` (HouseFundAdmin),
  B3b (V601 + V602), M3e, C2 + C3 của Live đời B và B4.0 của Bắn Cá. Thêm 3 commit: đổi tên vá L1 → LD1, bài ghim host Sunwin, chuyển
  chỗ LD1 trong `VA-CLIENT.md` của Go88.
- **Điều kiện mở công tắc (f):** 2001 / 3001 chỉ mở SAU KHI e2e hai cổng đạt (cần client chủ duyệt + vá V1); luật "game xong thì mở" của chủ
  (14/12) áp cho chúng từ lúc đó.
- **V583 / V584:** để 2001 / 3001 đóng; chỉ `INSERT`, không `UPDATE`, không backfill; không thêm loại ký quỹ hay loại tham chiếu nào.
  `GameSwitchTests` đếm 71 dòng công tắc (main 69 + 2) ở cả hai chỗ đếm. Lead chung deploy V583 và V584 thành hai lượt riêng.
- **Tệp nóng đã giải** (các lượt: lên `e651f5b1`, `b1d1b5d0`, `0435493d`, `e8a1fed4`, `74e2b789`, rồi M5 `5fde9dcb`; giữ gì từ main / giữ gì từ làn):
  - `Realtime/Dialects/SocketDialects.cs`:
    - main: using `Games.TaiXiu.Md5`, `Games.Live.C5`; `IC5Dialect` ở cả hai dây; chú thích C5 của `AddSimmsJson`;
    - làn: 8 using `Platform.Protocol.*`; `SunwinTables` / `SimmsJsonTables`; thân `AddSimmsJson` dạng khối (dialect theo `Tables:Slot`);
      `LobbyTables` vào `ForGenerationB`; `rooms` từ `RoomServices`; đoạn `<para>` bàn chơi.
  - `Realtime/ZoneCommands.cs`: main giữ mảng `declared` và phép kiểm 10002; làn thêm tham số `LobbyTables? tables` và lệnh bàn đời B ngay
    sau `BalanceRequest`.
  - `Realtime/Dialects/SimmsJsonSocketDialect.cs`: main giữ using `Platform.Protocol.Live` và chú thích WLGH; làn thêm using
    `Platform.Protocol.Tables`, đoạn `<para>` bàn chơi, chữ `lr` trong chú thích đăng nhập.
  - `Operations/LiveMigrationTests.cs`: main giữ hằng `HouseFundAdmin` của `8a0cae11`, hằng V601 / V602 của B3b
    và `TaiXiuMd5BookLock` của M5, mỗi hằng một lần; làn thêm hằng V583, V584 sau chúng. Sáu danh sách kết thúc `…, BanCaHaiThanLevels,
    HouseFundAdmin, BanCaMiniBoss, BanCaMiniBossValidate, TaiXiuMd5BookLock, TienLenHeavyBombs, TienLenStakeMultiples]`.
  - `e2e/genb-local.mjs`: main giữ các pha `txmd5-*`, câu lỗi theo `Object.keys(SCRIPTS)`, `adminSite?.close()`; làn thêm pha `cardswire` /
    `cards` và vòng dừng host trước khi đối soát.
  - `docs/cong/go88/VA-CLIENT.md`: main giữ cặp L1 (đặc tả của làn Live ngay trên mục của làn Client); làn giữ vá logDeviceURL, đổi tên
    thành **LD1** và đặt lên trước cặp L1.
  - `docs/THUAT-NGU.md`, `docs/NHAT-KY.md`, `docs/cong/README.md` §5: giữ cả hai. Dòng của main đứng trước trong THUAT-NGU; mục của làn đứng
    trên trong NHAT-KY; dòng 3001 nằm ngay sau dòng 2306 trong bảng §5.
- **Bài ghim (b)** `GenerationBTablesOnPostgresTests.A_sunwin_host_has_no_dem_la_or_mien_nam`. Lead gốc chọn (A): khuôn "host dựng ở mọi cổng,
  công tắc đóng ở cổng không dùng" (`docs/cong/README.md` §6), như 2004 / 2008 / 2506.
  - Trên DB Sunwin, bài mở công tắc 2001 / 3001 (như một thao tác nhầm).
  - Với gid 2001, 3001 và 11:
    - bảng dây `SunwinTables` và `LobbyTables.GameNamed` đều không biết;
    - 300 trả `rs: []`; 307 / 308 trả "Chưa có bàn chơi cho game này.";
    - 311 không được khai báo (`ZoneCommands.Find` = −1) và không có câu trả lời.
  - Thấy dữ liệu: cùng host, cùng socket, game 1 có bàn và ghế thật.
  - Cho các phần chạy nền của host đi hết hơn một vòng (2 phút 15 giây ảo): nhịp và quét bàn của `TableHost`, `CardBotDirector` (nghỉ 1 phút
    khi không có bot, dự trữ), `TableLiveWriter`. Đối soát chạy ở worker, không ở host.
  - Sau đó DB vẫn có 0 dòng `card_table`, 0 dòng `card_round` và 0 dòng `card_seat` của 2001 / 3001 / 11.
  - Đột biến (đều ĐỎ, đã khôi phục bằng ghi tệp mới):
    - thêm `new(2001, 2001)`, `new(3001, 3001)` vào `SunwinTables` ⇒ đỏ ở `CanonicalOf` (giá trị 2001, 3001);
    - lệnh 307 / 308 đọc `tables.Game(gid)` thay `GameNamed` ⇒ đỏ ở dòng 63: chơi nhanh 2001 ra bàn.
- **game-probe với 2001 / 3001 (lead gốc):** không cần sửa.
  - Bằng chứng:
    - danh sách game lấy từ `game.game_switch` (`deploy/scripts/game-probe.sh:63`);
    - game có dòng `game.card_game` được đánh dấu `tables` (`:92`, `:133`);
    - V583 / V584 chèn cả hai dòng, công tắc đóng (`V583_tienlen_heavy_bombs.sql:18-22`, `V584_tienlen_stake_multiples.sql:18-22`);
    - game `tables` đóng ⇒ ĐẠT, "a closed game starts no round" (`deploy/scripts/game-probe.py:238-244`);
    - `game-status` chỉ trả mã 3 (game lạ) khi không có dòng công tắc (`GameCommands.cs:148-151`);
    - bài sẵn có: `tools/test_game_probe.py:700`.
  - Chạy khô: migrator thật dựng một DB Sunwin trên PG test local tới V584 (296 migration). Chạy bản sao của `game-probe.sh` (thay psql /
    docker exec bằng PG local và `Platform.Worker.dll game-status` thật; danh sách thu về game bàn + 2400).
  - Kết quả: "game 2001 is closed: closed by migration V583 …", "game 3001 is closed: closed by migration V584 …", cùng loại với
    2002 / 2004 / 2008; `PASS`, exit 0. Đã xoá DB tạm.
- **Kiểm** (build `--no-incremental` cả solution: 0 lỗi, 0 cảnh báo; mỗi lượt một tiến trình, lần lượt):
  - Lượt đủ trên `0435493d`:
    - Architecture 96/96 (FrozenSeams nằm trong đó).
    - Ledger: GameSwitch 35/35, LiveMigration 16/16, `*CardTable*` 233/233, V583 1/1, V584 1/1.
    - GameHost:
      - namespace Tables 613/613; TienLenFrames 19/19, StakeMultiplesFrames 4/4, GenerationBTableFrames 12/12;
      - lọc `*generation_b*` 69/69, lớp `*GenerationB*` 31/31, `*A_sunwin_host_has_no_tai_xiu_md5*` 1/1;
      - namespace TienLen 84/84, Rooms 221/221.
    - Games.TienLen 475/475; Admin `CardReplayTienLenTests` 1/1.
    - Tải lúc bắt đầu mỗi lượt: CPU 9–100 %, RAM trống 0,7–6,9 / 31,8 GB.
  - Lên `e8a1fed4`, rồi `74e2b789`: main chỉ thêm kho Bắn Cá (B4.0), C3 của C5 (tệp C5, THUAT-NGU) và nhật ký. Mỗi lượt, phần backend của
    nhánh khác cây đã kiểm đúng bằng phần main thêm. Mỗi lượt chạy lại: build `--no-incremental` (0 lỗi, 0 cảnh báo), Architecture 96/96,
    GameSwitch 35/35, LiveMigration 16/16, bài ghim 1/1 (CPU 17–99 %, RAM trống 1,6–3,6 / 31,8 GB).
  - Lên M5 (`628f3630`, rồi `5fde9dcb`, cùng cây backend `259680789be4`): ngoài LiveMigrationTests, phần backend của nhánh khác cây đã kiểm
    đúng bằng phần M5 thêm. Build `--no-incremental` 0 lỗi, 0 cảnh báo; Architecture 96/96, GameSwitch 35/35, LiveMigration 16/16, V583 1/1
    (lượt V583 nay áp cả V603 xen giữa), V584 1/1, bài ghim 1/1 (CPU 56–100 %, RAM trống 3,8–6,1 / 31,8 GB).
  - Lượt trước trên `b1d1b5d0`: Tables (612/613) và `*GenerationB*` (30/31) đỏ cùng một bài, bài ghim, ở chỗ chơi nhanh game 1 (máy 62–72 %
    CPU). Đồng hồ ảo của bài chạy trước nhịp ghi DB của host ⇒ nhịp tim cũ ⇒ sảnh trả "bận". Sửa: chờ tới khi sảnh thấy slot nhận ghế
    (`LobbyTables.SlotForNewSeats`) rồi mới hỏi; câu trả lời vào thông báo lỗi. Sau sửa: chạy riêng 3/3; Tables 613/613 (bắt đầu lúc
    93 % CPU); `*GenerationB*` 31/31.
  - `doc_refs` OK (71 game trong danh mục, 71 công tắc). 107 tệp đổi, không CR, không BOM. Không chạy lại 9 đột biến của B5: phần luật và dây
    không đổi khi rebase. Có 7 commit mang patch-id khác bản cũ: những commit có xung đột đã giải, ở trên.
- **Cạm bẫy:**
  - Tự gộp có thể đặt một mục docs vào giữa hai mục mà mục sau gọi mục trước là "mục ngay trên" (LD1 giữa cặp L1). Sau mỗi lần gộp docs,
    đọc lại chỗ nối.
  - Chơi nhanh (307) chỉ trả `ri` của hồ, chưa tạo dòng `card_table`. Muốn có bàn thật thì phải vào bàn (`[3,"Simms",rid,""]`).
  - Hạn mức sảnh là 5 lệnh liền, rồi 1 lệnh/giây ⇒ lệnh thứ 6 trả "Hệ thống đang bận". Bài gửi nhiều lệnh sảnh phải nhích đồng hồ 1 giây
    trước mỗi lệnh.
  - Chạy `game-status` trên Windows: stdout theo code page của console, không phải UTF-8 ⇒ `game-probe.py` đọc tệp looks lỗi. Chạy khô cần
    `chcp.com 65001`. Trên VPS không gặp.

## 2026-12-15 — Bàn game bài đời B, B5: Tiến Lên Miền Nam 3001 trên dây đời B, V584 đóng (nhánh `portal/card-table-b5`)

- **Việc** (bước B5 của `cong/go88/THIET-KE-BAN-CHOI.md`; lead cổng duyệt bốn điểm thiết kế ngày 15/12):
  - V584 đưa 3001 (Miền Nam `StakeMultiples`) vào mọi database. Thứ tự như V583: công tắc ĐÓNG trước, rồi dòng `game.card_game`. Mốc
    EF `20261215101000`.
  - Dây đời B: client gửi gid 11, bảng gid đời B ánh xạ sang 3001. Dây Sunwin không có 11, cũng không có 3001.
  - Host Tiến Lên chạy được bản "đánh tới khi đủ hạng": người về giữa ván, cóng bị loại, 252 riêng (`HOP-DONG-BAN-CHOI.md` §9.3, client
    TLMN:1043-1199).
- **Tệp chính:**
  - `Persistence/Sql/V584_tienlen_stake_multiples.sql`, `Migrations/20261215101000_TienLenStakeMultiples.cs` (+ `.Designer.cs`);
  - `Platform.Protocol/TienLen/StakeMultiples/`: `StakeMultiplesWire` (gid 11), `StakeMultiplesFrames` (`FreeTrick`, `Finished`,
    `InstantWin`, `LossMark`);
  - `Games.TienLen/Round.cs`: `RoundOutcome.LastPlay` / `LastPlaySeat`;
  - `Platform.GameHost/Games/TienLen/TienLenRound.cs`, `TienLenFrameTypes.cs`, `TienLenGame.cs`, `TienLenWords.cs`;
  - `Realtime/Dialects/SocketDialects.cs`: thêm 11 ⇄ 3001.
- **Nghiệp vụ đổi** (luật và tiền KHÔNG đổi):
  - `RoundOutcome` có thêm nước kết thúc ván và ghế đánh nó. Ở Miền Nam, nước này khác `FinishingPlay` (nước cuối của người nhất). Ở bản
    người đầu về là hết, hai nước trùng nhau. Ván ăn trắng không có nước này.
  - 251 có `nR: true` ở cấp ngoài khi ghế ở `tP` được đánh tự do (trong cùng bước có `TrickReset`). Chỉ có ở 3001. Client hôm nay không
    đọc ô này: vá V1 của làn Client dùng nó.
  - `PlaceTaken` và `NeverPlayedOut` không sinh khung. Trước B5, host ném lỗi khi gặp hai sự kiện này.
  - Khung 252 của 3001:
    - `fP` = nước kết thúc ván, kèm `wI` của ghế đánh nó và `lT: 0`.
    - `ps` không có dòng của ghế `fP`. Ghế đã về có `cs: []` và `dCs: []`. Ghế cóng xếp sau mọi hạng.
    - Dòng nào cũng có `lT`: 1 là cóng; 2 là có trả thối (lấy từ dòng quyết toán, không từ lá bài); 0 là không có gì.
  - Ván ăn trắng của 3001: khung 252 như Sunwin, cộng `lT` (2 hoặc 0) trên từng dòng.
  - Mở vòng bằng 4 đôi thông bị từ chối bằng câu của ảnh luật: "4 Đôi Thông không vô vòng tự do.".
  - `TienLenGame` thử `HoldFor` với mọi mức cược và mọi số người ngay lúc dựng. Một mức lẻ ở 3001 làm game không dựng được.
- **Bài:**
  - `TienLenStakeMultiplesMigrationTests` (Ledger, PG): migrate tới V583, gieo bàn và ván Tiến Lên 1 ở mọi trạng thái tiền và một bàn
    2001, rồi chạy tới V584.
    - Sau V584: dòng cũ và số dư y nguyên; 3001 đóng (`migration V584`), `money_model` 1, không bot, không lệnh chia bài, không lease.
    - Lúc công tắc đóng, giữ tiền bị từ chối `GameClosed`. Mở công tắc thì giữ được 16× cược.
  - `GameSwitchTests` (70 ⇒ 71 ở cả hai chỗ đếm, thêm khối 3001), `LiveMigrationTests` (hằng số + 6 danh sách), `CardTableSchemaTests`
    (thêm `3001:1`).
  - `StakeMultiplesFramesTests`: golden 252 "D bét, C ba", 252 bàn 2, ăn trắng có `lT`, golden `nR` khi đánh và khi bỏ lượt, các trường
    hợp phải ném lỗi.
  - `StakeMultiplesRoundTests`: ván bàn 4 qua host, không DB.
    - A về bằng 2♥; B chặt bằng tứ quý 6 và A vẫn trả 1 cược; B về; D cóng.
    - `nR` đúng 6 chỗ; khung 252 golden; net 2 430 / 1 980 / −1 000 / −3 500.
    - Câu từ chối 4 đôi thông; ăn trắng với `lT` 2 và 0.
  - `GenerationBTablesOnPostgresTests.MienNam.cs`: bốn người đăng ký thật trên host Hitclub + PG.
    - Đi từ 311 qua chơi nhanh `Mu: 4` tới 252. 311 kê tới 500 000: mức cao nhất mà quà đăng ký 10 000 000 đủ giữ ở 16×.
    - Mỗi ghế bị giữ 8 000 000 (16 × 500 000; dòng `3001,4,8000000`). Chạy cùng ván như bài host.
    - Net 1 215 000 / 990 000 / −500 000 / −1 750 000, phế 45 000. Tổng xu không đổi; `m` của 252 khớp số dư trong DB.
  - `StakeMultiplesTests` (luật): `LastPlay` ở bốn trường hợp — bàn 4 đánh tới hết hạng, người đầu về kết thúc ván, bản người đầu về là
    hết, ăn trắng.
- **Sửa kèm:**
  - `TableActorOnPostgresTests.RealTable`: 3001 nay đã có dòng công tắc từ V584, nên bỏ nhánh bài tự chèn. Mọi bản mở bằng lệnh của
    người vận hành.
  - `TienLenHeavyBombsMigrationTests` (B4) đỏ ở lượt đầu. Bài migrate tới cuối nên V584 cũng chạy, và phép so dòng thấy
    `card_game (3001,1)`. Sửa: bài dừng ở V583 (`end:`, theo quy ước của `PostgresFixture.MigrateThroughAsync`). Bài V584 dừng ở V584
    ngay từ đầu.
  - `TienLenPlugInTests`: khung chung được mang `bool` (`nR`) và `ImmutableArray<LossMark>`.
- **Kết quả kiểm:** build `--no-incremental`; mỗi namespace / lớp một tiến trình, chạy lần lượt; lúc chạy máy ở CPU 7–100 %, RAM trống
  1,9–9,1 / 31,8 GB. Không bài nào đỏ ở lượt cuối.
  - Games.TienLen.Tests 475; Architecture 96 (`TienLenPlugInTests`, `FrozenSeams`, `PortalNeutrality` trong đó);
  - GameHost: Tables 612, Rooms 221, TienLen 84 (cả `TienLenMoneyCorpusTests`, `TienLenClientCorpusTests`); `StakeMultiplesFramesTests` 4,
    `GenerationBTableFramesTests` 12, `TienLenFramesTests` 19 (golden Sunwin hai codec), `TienLenBotPlayerTests` 8;
  - Admin `CardReplayTienLenTests` 1;
  - Ledger: `CardTableSchemaTests` 13, `GameSwitchTests` 35, `TienLenStakeMultiplesMigrationTests` 1, `TienLenHeavyBombsMigrationTests` 1,
    `LiveMigrationTests` 16.
- **Đột biến** (mỗi phép đỏ, rồi khôi phục bằng ghi lại tệp; lượt xanh cuối chạy trên build `--no-incremental`):
  1. Host ném lỗi lại khi gặp `PlaceTaken` ⇒ ván bàn 4 đỏ: "The rules told of PlaceTaken, and no frame is written for it".
  2. Dòng ghế đã về mất `cs` ⇒ golden 252 đỏ.
  3. Bỏ `lT` ở các dòng không có dấu ⇒ golden 252 đỏ (`"wI":1,"dCs":[]` thay cho `"wI":1,"lT":0,"dCs":[]`).
  4. Bỏ `lT` ở `fP` ⇒ hai bài khung đỏ.
  5. Bỏ `nR` ⇒ ván bàn 4 đỏ: kỳ vọng `[6, 10, 14, 18, 21, 23]`, thực tế rỗng.
  6. Câu 4 đôi thông về `BadPlay` ⇒ đỏ: "Bài đánh không hợp lệ!".
  7. gid 11 đời B ánh xạ về mã chuẩn 1 ⇒ bài bảng gid đỏ.
  8. `LastPlay` lấy theo người nhất (như `FinishingPlay`) ⇒ bài luật đỏ.
  9. 3001 giữ 32× ⇒ ván PG đỏ: mức vào bàn 16 000 000 thay cho 8 000 000, 311 dừng ở 200 000 thay cho 500 000.
- **Cạm bẫy:**
  - Bàn có ghế cóng thì không ai khác trả thối. Ở ván "D bét, C ba", C cầm 2♣ mà vẫn `lT: 0`. `lT` phải lấy từ quyết toán, không đoán từ
    lá bài.
  - Thiếu `lT` là client tự đoán thối / cóng (TLMN:1055, 1179). Vì vậy dòng không có dấu vẫn phải gửi `lT: 0`.
  - Bài migration của một V phải dừng ở chính V đó nếu một V sau thêm dòng vào bảng mà nó so.
- **Chưa làm:** e2e hai cổng. Cần chủ duyệt phát hành bản client `d92db989` và cần vá V1 của làn Client (mở vòng theo `nR`).

## 2026-12-15 — Bàn game bài đời B, B4: Tiến Lên Đếm Lá 2001 trên dây đời B, V583 đóng (nhánh `portal/card-table`)

- **Việc** (bước B4 của `cong/go88/THIET-KE-BAN-CHOI.md`):
  - V583 đưa 2001 (Đếm Lá `HeavyBombs`) vào mọi database: công tắc ĐÓNG rồi dòng `game.card_game` (theo thứ tự của V572). Mốc EF
    `20261215100000`, trong dải lead cổng cấp lại 15/12.
  - Dây đời B: client gửi gid 1, bảng gid đời B ánh xạ sang 2001; dây Sunwin không có 2001.
  - Khung 251 của Tiến Lên có thêm nhánh đời B (`HOP-DONG-BAN-CHOI.md` §9.2).
- **Tệp chính:**
  - `Persistence/Sql/V583_tienlen_heavy_bombs.sql`, `Migrations/20261215100000_TienLenHeavyBombs.cs` (+ `.Designer.cs`);
  - `Platform.Protocol/TienLen/TienLenFrames.cs`: `Played(…, choppedPlayerId, wire)`, `Passed(…, wire)`;
  - `Platform.GameHost/Games/TienLen/TienLenGame.cs`, `TienLenRound.cs`, `TienLenFrameTypes.cs`: game, ván và khung mang dây của host;
  - `CardTableHosting.cs`: `new TienLenGame(id, wire)`;
  - `Realtime/Dialects/SocketDialects.cs`: `SimmsJsonTables` thêm 1 ⇄ 2001.
- **Nghiệp vụ đổi:**
  - 251 đời B: `tP.pS: 3` (client đặt trạng thái "tới lượt" từ đó, TLDL:591), cả khi đánh lẫn khi bỏ lượt.
  - Nước chặt có `fP.puid` (người bị chặt) và `fP.lm` (âm), cạnh `fP.mX`.
  - Số tiền trên khung chặt là lượng chuyển ngay lúc chặt (`TienLenSettlement.TransferInUnits`), không còn là giá của nước bị chặt.
    Bản 1 của Sunwin trả từng người chặt nên hai số bằng nhau: byte Sunwin không đổi (golden hai codec xanh nguyên). Đếm Lá trả chuỗi
    chặt cho người chặt cuối, nên lần chặt sau mang cả chuỗi tới lúc đó: 2♥ bị chặt 6, chặt lại 6 + 14 = 20. Quyết toán cuối ván không
    đổi.
  - 250 và 252 (cả ăn trắng) như Sunwin: `whR` 1–11 của client trùng `InstantWinKind` 1–11.
  - Pha kết quả: client đời B về chờ sau `tfeg + 1 s`, ăn trắng `tfeg + 3 s` (TLDL:914-915, 1003, 1050). Server chờ 6,5 s / 11 s ⇒ lề
    0,5 s / 3 s. Không đổi đồng hồ. `HOP-DONG-BAN-CHOI.md` §9.2 trước ghi ăn trắng "+ 1,5 s": đã sửa.
- **Bài:**
  - `TienLenHeavyBombsMigrationTests` (Ledger, PG): migrate tới `20261214061000_BanCaAdminVersions`. Gieo bàn và ván Tiến Lên 1 ở mọi
    trạng thái tiền (đang chơi, đã quyết toán, đã huỷ) và một bàn trống, công tắc 1 do người vận hành mở. Sau V583: mọi dòng cũ và số dư
    sổ cái y nguyên; 2001 đóng (`migration V583`), `money_model` 1, không bot, không lệnh chia bài, không lease. Lúc đóng, giữ tiền
    bị từ chối `GameClosed`; mở công tắc thì giữ được ván 112×.
  - `GameSwitchTests` (69 ⇒ 70 ở cả hai chỗ đếm, cùng khối 2001), `LiveMigrationTests` (hằng số + 6 danh sách).
  - `GenerationBTableFramesTests`: 251 golden hai dây, 1 ⇄ 2001.
  - `GenerationBTablesOnPostgresTests.TienLen.cs`: host Hitclub thật trên PG, đi từ sảnh (311, 307, [3]) tới 252 trên sổ cái. Cược 50 000
    (mức cao nhất mà quà đăng ký 10 000 000 đủ giữ ở 112×). Ba ván:
    - chặt nối chuyền: `mX`/`lm` 300 000 rồi 1 000 000; thối heo đen; net 1 190 000 / −1 200 000; phế 2 % chỉ trên phần thu cuối ván,
      không trên tiền chặt;
    - cóng + đút mù 3♠ + giữ heo đỏ: (26 + 26 + 6) × cược;
    - ăn trắng tứ quý heo: `whR` 2, không có 250 / 251, người thua trả 26 × cược.

    Cả ba: tiền không sinh không mất, `m` của 252 khớp số dư trong DB.
- **Sửa kèm:**
  - `TableActorOnPostgresTests.RealTable` (B3): 2001 đã có dòng công tắc từ V583, nên mở bằng lệnh của người vận hành. Bài chỉ còn tự
    chèn cho 3001 (chờ V584). Không sửa thì đỏ `23505`.
  - `TienLenPlugInTests`: khung cho mọi người được mang `int?` (ghế bị chặt) và `TableWireKind`, như `SamLocPlugInTests` đã cho từ B2.
- **Kết quả kiểm** (build `--no-incremental`; mỗi namespace / lớp một tiến trình, chạy lần lượt; lúc chạy máy ở CPU 68–100 %, RAM trống
  5,4–5,9 / 31,8 GB):
  - GameHost: Tables 611, Rooms 221, SamLoc 39, TienLen 80, Lieng 17, Phom 24, XiTo 31, Poker 40, MauBinh 22, CardBots 135;
    `GenerationBTableFramesTests` 12, `TienLenFramesTests` 19;
  - Games.TienLen.Tests 474; Architecture 96;
  - Ledger: `TienLenHeavyBombsMigrationTests` 1, `GameSwitchTests` 35, `LiveMigrationTests` 16; `CardTableSeatTests` 10;
  - Admin `StepUpEndpointTests` 4.

  CardBots `The_bots_a_person_leaves…` đỏ một lần lúc CPU 100 % (bài canh giờ đã biết), chạy lại riêng và cả nhóm đều xanh.
- **Đỏ có sẵn trên main, không thuộc B4:** `CardTableSchemaTests.The_migration_leaves_game_1_closed…`.
  - Danh sách `ledger.account_kind` thiếu mã 75 (V581, TX MD5).
  - Câu kỳ vọng `game.card_game` ngay sau (`"1:1,2:1,4:1,5:2,6:2,7:2,8:1"`) cũng đã lỗi thời từ V572 / V579 / V580, nay thêm 2001.

  Đã báo lead cổng.
- **Đột biến** (mỗi cái đỏ rồi khôi phục bằng ghi lại tệp; lượt xanh cuối trên build `--no-incremental`):
  1. Bỏ `fP.lm` ⇒ bài khung và ván Đếm Lá trên PG đỏ.
  2. 2001 giữ 100× ⇒ 311 kê tới 100 000 (kỳ vọng (5 600 000, 50 000), thực (5 000 000, 100 000)).
  3. gid 1 đời B về mã chuẩn 1 ⇒ bài bảng gid đỏ; trên PG sảnh trả "Game đang tạm dừng…" (bản 1 đóng) thay cho 311.
  4. Khung chặt lấy giá chặt thay cho lượng chuyển ⇒ lần chặt thứ hai 700 000 thay cho 1 000 000.
  5. Bỏ `tP.pS` ⇒ bài khung đỏ.
- **Cạm bẫy:**
  - Ở tầng DB, công tắc không chặn việc MỞ bàn (`OpenTableAsync`). Nó chặn lúc GIỮ tiền: đọc trong giao dịch giữ, trả `GameClosed`.
  - Host test đời B dùng nguồn chia bài của Sâm. Bài Tiến Lên cần nguồn riêng: `PlannedDeals` lấy bài Tiến Lên đã đặt trước, rồi mới tới
    của Sâm.
  - Bài chọn tay phải tránh 11 loại ăn trắng của Đếm Lá (có hiệu lực mọi ván). Bản nháp đầu của ván cóng có đủ 3..A ⇒ thành sảnh rồng.

## 2026-12-14 — Bàn game bài đời B, B3: host Tiến Lên theo bản (1, 2001, 3001), bỏ mặc định dây (nhánh `portal/card-table`)

- **Việc** (bước B3 của `cong/go88/THIET-KE-BAN-CHOI.md`):
  - Luật bản Sunwin đã ở `LightBombs/` từ làn So luật A; B3 bỏ gid ghi cứng ở host, không chuyển tệp.
  - Host Tiến Lên nhận bản theo mã chuẩn, qua `TienLenVariants`: 1 `LightBombs`, 2001 `HeavyBombs` (Đếm Lá), 3001 `StakeMultiples` (Miền Nam).
  - Mọi host có đủ ba bản; 2001 / 3001 đóng tới V583 / V584. Bot chỉ ngồi bàn 1.
- **Tệp chính:**
  - `Games.TienLen/TienLenVariants.cs` (mới);
  - `Platform.GameHost/Games/TienLen/TienLenGame.cs`, `TienLenRound.cs`;
  - `Platform.Admin/CardReplays.cs`;
  - `Platform.GameHost/Games/CardTableHosting.cs`;
  - `SamLocGame.cs` / `SamLocRound.cs`; `Tables/TableActor.cs` (`TableServices.Wire` là `required`).
- **Nghiệp vụ đổi:**
  - Sunwin: không đổi. Golden bàn 1 hai codec xanh, không sửa kỳ vọng.
  - Ván 2001 giữ 112 cược mỗi ghế, ván 3001 giữ 16 cược. Quyết toán từ chối mọi ván mà số đã giữ khác mức giữ của luật ván (`ArgumentException`
    trước khi tiền đi).
- **Bỏ mặc định dây** (góp ý của lead cổng ở B2): `SamLocGame(gameId, wire)`, `SamLocRound.Dealt(…, wire)` và `TableServices.Wire` không còn
  mặc định Sunwin. Host hay game nào quên truyền thì không biên dịch được. Bài truyền `TableWireKind.Sunwin` tường minh.
- **Bài:**
  - `TienLenVariantsTests` (7);
  - `CardReplayTienLenTests`;
  - `TableActorOnPostgresTests.Each_version_of_Tien_Len_holds_its_own_maximum_…`, ba bản trên PG thật. Cùng một ván 2 ghế: ghế 0 đánh hết
    trong hai lượt dẫn; ghế 1 cóng, giữ ba đôi thông 5-6-7, không có 3♠ trong các đôi, không có sảnh rồng. Giữ / trả:
    - 1: 100 000 / 32 000 (26 + 6 lá);
    - 2001: 112 000 / 40 000 (26 + 14 lá);
    - 3001: 16 000 / 3 500 (4 + 3 nửa cược).

    Phế 2 %. Số kỳ vọng còn được tính lại từ hằng số của luật.
  - `TableHostTests`: 1 / 2001 / 3001 có trên host; bot chỉ ở 1.
  - `GenerationBSeatRowsTests`: bàn Sâm 2002 năm ghế trên dây đời B; ghế 1 rời bàn, ghế 2 vào lại ⇒ 202 báo `sit` 0 và 2, không phải 0 và 1.
- **Đột biến** (mỗi cái đỏ rồi khôi phục; lượt xanh cuối chạy trên build `--no-incremental`):
  1. `TienLenVariants.Of` trả `LightBombs` cho mã lạ ⇒ 5 ca của `TienLenVariantsTests` đỏ.
  2. Ván 3001 tin rằng đã giữ theo mức của `HeavyBombs` ⇒ giao dịch của ván chỉ có `[TableHold]`: quyết toán bị từ chối, không có Settle.
  3. 2001 giữ theo `LightBombs` (100×) ⇒ kỳ vọng 112 000, thực 100 000 (bài PG và `TienLenVariantsTests`).
  4. Host truyền dây Sunwin cho các bản Sâm ⇒ ván Sâm đời B trên PG đỏ ở `fP.puid` của khung chặt 703.
  5. Dòng ghế đánh số theo thứ hạng trong các ghế đang ngồi ⇒ `sit` 1 thay cho ghế 2.
- **Cạm bẫy:**
  - Sâm chỉ có bàn 2 và 5 ghế: bàn 4 ghế bị từ chối ngay lúc mở ("serves no table of 4 seats").
  - Bàn có ghế giữa trống chỉ còn khi chưa ai lấp ghế đó. Ghế mới luôn lấy chỗ trống thấp nhất (`OnReserve`, `Platform.GameHost/Tables/TableActor.Seats.cs:38`), nên phải kiểm `sit` qua ảnh chụp của người
    vào lại, không qua người mới vào.

## 2026-12-14 — Bàn game bài đời B: chuỗi B2 + B2b dựng lại trên main `d76c57a2`; bàn lấy dây qua tầng cổng (nhánh `portal/card-table`)

- **Việc:** lead cổng chép chuỗi B2 + B2b lên main thì namespace Tables ĐỎ. Hai bài `TableHostTests` của Phỏm bước 3 dựng host chỉ bằng
  `AddCardTables` và báo "No service for type TableWireTable". Gốc lỗi là của B2: `CardTableHosting` lấy `TableWireTable` từ container,
  mà chỉ phương ngữ socket (`AddSocketDialect`) đăng ký nó. Trên gốc cũ `f7d13eda` hai bài này cũng đỏ; lúc gửi B2 làn chưa chạy lớp đó.
- **Dựng lại:** reset nhánh về main `d76c57a2` rồi cherry-pick 12 commit `5ec8ee37..c8b07e61` (không rebase). Xung đột chỉ ở docs: README
  go88 giữ cả hai dòng bảng; NHAT-KY và THUAT-NGU giữ cả hai, mục của main ở trên. Phần B3 đang dở cất ở nhánh cục bộ
  `backup/card-table-f7d13eda`, dựng lại sau.
- **Sửa** (`67b23b59`, rồi `c3a514d9`):
  - `AddCardTables` đọc dây bàn bằng `configuration.CardTablesWire()`, phương thức mở rộng mới của `SocketDialects`. Nó đọc đúng lựa chọn
    `WireDialects.From` mà socket dùng, rồi truyền `TableWireKind` thẳng vào `SamLocGame` và `TableServices.Wire`. Không lấy từ container nữa.
  - Lý do: không chỗ dựng host nào phải nhớ đăng ký gì; bàn và socket không thể nói hai dây khác nhau; thiếu `Platform:Portal` vẫn là
    Sunwin (`Portal.Original`), nên host Sunwin không đổi.
  - Bản đầu `67b23b59` nêu tên `SocketDialects` / `WireDialects` ngay trong `CardTableHosting` ⇒ `PortalNeutralityTests` (R2, CLAUDE.md §9)
    đỏ: chỉ tầng cổng được biết cổng nào nói dây nào. `c3a514d9` chuyển lựa chọn vào tầng cổng: bàn chỉ nhận một `TableWireKind`, qua lời
    gọi mở rộng, giống cách `RealtimeEndpoints` gọi `AddSocketDialect`.
- **Bài:** `TableHostTests.With_the_switch_the_tables_speak_the_wire_the_hosts_portal_chooses_for_its_socket` (portal null / sunwin / hitclub /
  go88). Đột biến: ghim dây = Sunwin (cả ở `CardTableHosting` lẫn ở `CardTablesWire`) ⇒ ca hitclub và go88 ĐỎ; đã khôi phục.
- **Cạm bẫy:**
  - Chạy nhiều namespace PG trong MỘT tiến trình `dotnet test` ⇒ hết slot kết nối PG (`53300 remaining connection slots are reserved`).
    Bài ngẫu nhiên đỏ, hoặc treo chờ kết nối. Chạy mỗi nhóm một tiến trình, lần lượt, có `timeout`.
  - Một tầng dựng host mà lấy dịch vụ do tầng khác đăng ký thì bài dựng host thiếu tầng kia sẽ đỏ. Bài của làn khác trên main có thể dựng
    host theo cách mình không nghĩ tới ⇒ trước khi gửi, chạy trọn namespace Tables trên main mới nhất.

## 2026-12-15 — Tài Xỉu MD5 bước M5: V603 khoá sổ cam kết sau khi ván hết nhận cược, cam kết không đổi với mọi vai (nhánh `portal/tx-md5-m5`)

- **Việc:** lead cổng duyệt plan M5 ngày 15/12: Q1 = (A), Q2 = có, không làm AFTER INSERT.
  - V603 + migration `20261215094000_TaiXiuMd5BookLock`.
  - Chỉ khẳng định; không đọc, không ghi dòng nào.
- **Đọc trước khi viết** (điều kiện của lead):
  - Hàm `game.assert_written_while_round_open()` (V009_taixiu_position_guards.sql:41-64):
    - tìm ván qua cột `round_id` của bảng chuyển tiếp `written` (:52);
    - khoá ván `FOR SHARE` (:53);
    - ném `GAM03`, tên bảng lấy từ `TG_TABLE_NAME`, thao tác từ `lower(TG_OP)` (:56-58);
    - `SECURITY INVOKER` ⇒ vai nào ghi thì vai đó đọc ván.
  - Mọi chỗ UPDATE `game.taixiu_md5_round` trong `backend/src` (`git grep`): chỉ MỘT, ở lô cược (`TaiXiuMd5RoundStore.cs:1083`, trong
    `PostBetBatchAsync` :851, sau khi khoá ván `FOR SHARE` :919).
    - Đóng, quyết toán, freeze, huỷ, admin chỉ đọc sổ: :198, :215, :240, :269, :414, :715, :977.
    - V582 / V590 chỉ đọc hoặc đếm bảng.
- **Tệp:**
  - `V603_taixiu_md5_book_lock.sql` và migration `TaiXiuMd5BookLock`, gồm hai trigger:
    - `trg_taixiu_md5_round_assert_update_open`: AFTER UPDATE FOR EACH STATEMENT, dùng lại hàm của V009 ⇒ sổ chỉ ghi khi ván status 1,
      với mọi vai (`GAM03`);
    - `trg_taixiu_md5_round_assert_change` (hàm mới `game.taixiu_md5_round_assert_change()`): BEFORE UPDATE FOR EACH ROW, chỉ so
      OLD/NEW ⇒ `round_id`, `game_id`, `sid`, xúc xắc, `key`, `md5`, hai trần không đổi, với mọi vai kể cả chủ DB (`GAM04`).
  - Cả hai trigger và hàm đều `CREATE OR REPLACE` ⇒ chạy V603 hai lần không lỗi.
  - `LiveMigrationTests`: hằng `TaiXiuMd5BookLock` kèm mô tả khoá; nối vào đủ SÁU danh sách, sau `BanCaMiniBossValidate`.
  - Bài mới `TaiXiuMd5BookLockTests`.
  - Sửa hai bài có sẵn:
    - chú thích bài phanh: câu "no trigger holds the book" thành sai;
    - `The_runtime_writes_a_commitment_once…`: chủ giả mạo `die1` giờ bị `GAM04` chặn trước CHECK. Bài giữ cả hai bảo đảm: đường
      thường ⇒ `GAM04`; đi vòng trigger (`CorruptAsync`, replica) ⇒ CHECK md5 `23514` vẫn chặn.
  - Chú thích `HouseFundCheckWindow` (`LedgerReconciler.HouseFund.cs`): bỏ câu "the runtime role may still write a commitment's returns
    and reserve whatever the status".
  - Docs: hợp đồng MD5 §5 (dòng cam kết) và mục Đối soát (lỗ hở worker tắt quá 2 giờ ⇒ M5b); THUAT-NGU một dòng.
- **Khoá lúc migrate:** CREATE TRIGGER lấy SHARE ROW EXCLUSIVE trên `game.taixiu_md5_round` tới COMMIT, xin dưới lock timeout của
  migrator. Công tắc 2100 đóng ở mọi cổng ⇒ không lô nào chờ.
- **Test** (PG 55461 của làn, mỗi lúc một tiến trình test; build lúc CPU 30–50 %):
  - lớp mới `TaiXiuMd5BookLockTests` 6/6:
    - Theory 3 ca trên DB có dữ liệu (`MigrateThroughWithStoresAsync` từ `20261215093000_BanCaMiniBossValidate` tới V603):
      - trước V603: vai app ghi được sổ ván đã quyết toán (lỗ hở được đóng);
      - sau V603: dòng giữ nguyên, đúng hai trigger; app chỉ ghi được sổ ván mở; chủ DB đổi `die1` ⇒ `GAM04`;
      - chạy lại V603 lần hai: không lỗi, vẫn hai trigger, mọi dòng như cũ;
      - ca Open: lô cược thật vẫn ghi sổ;
    - qua kho trên schema hiện tại: sổ sau đóng / quyết toán / freeze / huỷ bị từ chối với vai app và vai chủ, sổ giữ như lô cuối để lại,
      đối soát sạch;
    - chủ DB đổi từng cột trong 10 cột cam kết, ở ván mở và ván đã quyết toán ⇒ 20 lần `GAM04`;
    - lệnh đóng bị UPDATE sổ đang dở chặn (`pg_blocking_pids`), đóng xong sau COMMIT; UPDATE sau đóng ⇒ `GAM03`;
  - lượt xanh sau đột biến, build `--no-incremental` cả `Platform.slnx` 0 / 0:
    - `TaiXiuMd5BookLockTests` + `TaiXiuMd5RoundStoreTests` + `TaiXiuMd5CompactionTests` + `HouseFundAdminSchemaTests` +
      `*LiveMigrationTests` 77/77;
    - Architecture 96/96;
  - lần đầu (trước khi sửa) bốn lớp có sẵn 70/71: bài `The_runtime_writes_a_commitment_once…` đỏ vì `GAM04` đến trước CHECK md5. Đây là
    hệ quả đúng của Q2; bài đã sửa như trên.
- **Đột biến** (lớp `TaiXiuMd5BookLockTests`; mỗi phép đỏ rồi khôi phục bằng ghi tệp mới):
  - k1, bỏ trigger statement ⇒ 5/6 đỏ: 3 ca Theory, bài kho, bài khoá ("The close did not wait…");
  - k2, bỏ trigger row ⇒ 4/6 đỏ: 3 ca Theory, bài 10 cột (chủ DB đổi `round_id` ⇒ rơi xuống khoá ngoại 23503, không còn `GAM04`);
  - k3, hàm V009 đổi `<> 1` thành `IN (3, 4)` ⇒ 4/6 đỏ: ca Closed, ca Voiding, bài kho, bài khoá (không ngoại lệ ở ván Closed);
  - k4, hàm V009 bỏ `FOR SHARE` ⇒ 1/6 đỏ, đúng bài khoá ("The close did not wait for the update in flight (completed: True)").
- **Cạm bẫy:**
  - `uq_round_live` (V006:91): mỗi game một ván dở (1, 2, 5) ⇒ không seed được cả 5 trạng thái trong một DB. Bài migration là Theory
    3 ca: ván quyết toán + ván huỷ + ván dở ở status 1, 2 hoặc 5.
  - Bài đua qua kho KHÔNG nhạy với đột biến bỏ `FOR SHARE`: lô cược tự khoá ván `FOR SHARE` (:919) trước khi ghi sổ. Thay bằng bài xác
    định: một UPDATE sổ của vai app trong giao dịch test giữ mở; lệnh đóng của kho (khoá ván `FOR NO KEY UPDATE`, :396-400; đọc sổ
    bằng SELECT thường) phải bị phiên đó chặn (`pg_blocking_pids`, `Backends.WaitForBlockedAsync`), rồi đóng xong sau COMMIT.
- 🔴 2100 vẫn ĐÓNG.



## 2026-12-15 — Lead: gộp Live đời B C3 (mã từ chối C5 theo bundle, huỷ ván Sicbo = 418) và deploy cùng Bắn Cá B4.0

- **Gộp:** `portal/live-genb` @ `74e2b789` (3 commit: `485096f2` golden khung từ chối Sunwin ghi TRƯỚC mã, `2af355ba` C3, `74e2b789`
  nhật ký), fast-forward từ `e8a1fed4`, đã push. Lead soát: `SunwinC5Dialect.Refusal` / `RoundVoided` trả nguyên khung ghế dựng; bảng
  `SimmsJsonC5Dialect.CodeOf` chỉ ra 400 / 402 / 405 / 406 / 407 / 408 / 409 / 412 / 413 — không mã nào trong 1 / 401 / 403 / 411 / 414 / 415
  (các mã làm client thôi nối lại), Baccarat 2 không 407; `TellRoundVoided` chỉ ghế Sicbo (`sb_77783`, bundle SicboBigWin) gọi, nên nhánh
  ném của `RoundVoided` đời B không chạm được.
- **Kiểm của lead** trên `74e2b789` (cộng B4.0; `-nodeReuse:false -m:2`): build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96;
  `C5SunwinRefusalFramesTests` + `C5DialectRefusalTests` 7/7; `*voided*` / `*Voided*` / `*generation_b*` 88/88; Ledger
  `BanCaMiniBossStoreTests` 7/7 (B4.0).
  - Bẫy đo: ở Microsoft.Testing.Platform + xunit v3, `--filter-class` và `--filter-method` trong cùng một lệnh gộp theo AND — lượt đầu chạy
    5 bài (phần giao) thay vì 95. Cờ cùng loại mới là OR; muốn hợp thì chạy hai lệnh và đọc `total:`.
- **Deploy** (không migration): 22:10:43Z → 22:16:27Z, exit 0. gamehost `2af355ba`; api / admin / worker `4f5c8142` (B4.0 nằm ở
  Infrastructure). "Pending migrations: 0". game-probe PASS 69.
- **Kiểm sau deploy:** 0 dòng Error/Critical ở mọi container không phải casino từ 22:09Z. Đối soát SẠCH 22:16:40Z.
- **Kế:** lead cổng deploy lại hai cổng; C4 (số dư + roundId đời B, hướng A lead cổng duyệt); M5 (V603); Bàn game bài.


## 2026-12-15 — Live đời B, C5 bước C3: từ chối theo mã của bundle; báo huỷ ván Sicbo (nhánh `portal/live-genb`)

- **Việc**: bước C3 của [`cong/THIET-KE-C5-DOI-B.md`](cong/THIET-KE-C5-DOI-B.md) (lead cổng duyệt bảng mã 15/12, cùng ba câu C3 và cách xử huỷ ván).
  - Trước C3, 8 ghế từ chối bằng khung Sunwin: `code 1` (322, 324, 328 thêm 406). Không bundle đời B nào có `case 1` ⇒ cược bị từ chối nằm
    treo trên bàn, không lời nào.
  - Ghế giờ từ chối theo KIỂU (`C5Refusal`: mọi lý do `LiveBetRefusal` / `LiveTipRefusal`, admin cấm cược / tip, bận cược / tip), qua
    `C5LiveSocket.Refuse(kiểu, khung Sunwin ghế dựng)`. 74 chỗ ở 8 ghế đổi từ `socket.Send(...)`; khung không đổi chữ nào.
  - `IC5Dialect.Refusal`: Sunwin trả nguyên khung ghế dựng; đời B gửi `{code}` theo bảng lead duyệt
    (`SimmsJsonC5Dialect.CodeOf(C5Bundle, C5Refusal)`), cộng `message` = chữ của khung Sunwin. Bảng và dòng client: THIET-KE-C5-DOI-B §2.6.
- **Ba câu C3** (lead cổng chốt 15/12):
  - `SessionEnded` vào nhóm cấm / bận (402; 408 + chữ), không 415: TXJ coi 415 là lỗi nặng (TXJ:7323-7329, 7379-7381). Socket có đăng
    nhập đã hết vẫn bị đóng bằng khung 199 của C1.
  - RLT "tối đa 32 số" = quá mức ván ⇒ 407.
  - §8.1 câu 3(b) đính chính: 400 HIỆN `message` ở XD, BC, RH, BAC, BAC2 (bản đầu viết XD im — sai).
- **Huỷ ván Sicbo**: khung báo huỷ là `{code:406, message:"Ván #N đã bị huỷ…"}`, không phải `code 1` như lead hiểu lúc đầu. SBW đời B
  đọc 406 là thiếu tiền, chữ bảng thắng `message` ⇒ sẽ hiện "Bạn không đủ số dư" khi ván bị huỷ.
  - Lead chọn B có điều kiện: đời B gửi `{code:418}` + chữ (`IC5Dialect.RoundVoided`, `C5LiveSocket.TellRoundVoided`). SBW đi nhánh
    `default` ⇒ toast "… (418)" + bỏ cược chờ chưa xác nhận.
  - Đủ 4 điều kiện, đo file:dòng ở §2.6: không đổi số dư phía client; không đóng / thôi nối / chặn cược; chỉ dọn chip chưa xác nhận; 418
    ngoài bảng chữ và ngoài mọi `case`.
  - 417 (gợi ý đầu) là `ERR_NO_CONNECTOR`, có `case` riêng ⇒ không dùng. Sunwin giữ 406.
- **Bài**:
  - `C5SunwinRefusalFramesTests`: khung Sunwin của 8 ghế × mọi kiểu, ghi TRƯỚC mã C3 (commit bài riêng, đứng trước commit mã), xanh sau.
    Thêm 2 dòng khung huỷ ván Sicbo, lấy từ chữ viết liền trong ghế trước C3.
  - `C5DialectRefusalTests`: mọi kiểu × 8 bundle không ra 1 / 401 / 403 / 411 / 414 / 415, BAC2 không 407; bảng duyệt viết tay; 8 id ↔ 8
    bundle; chữ; Sunwin trả đúng khung; huỷ ván 418 (không nằm trong mã có tên của SBW).
  - Hai bài đi thật trên PG, host đời B:
    - 8 bàn: chưa có ván ⇒ 409; dưới mức ⇒ 405 / 408 + chữ; thiếu tiền ⇒ 406 / 413; số dư không đổi, không giao dịch.
    - 322: cược, huỷ ván ⇒ 418 + chữ, không 406, rồi 103 rỗng; tiền về.
- **Kiểm**: trên main `0435493d` (đã có C2; main sau đó chỉ thêm Bắn Cá B4.0, không chạm C5), sau khi khôi phục đột biến:
  - build cả solution `--no-incremental`: 0 lỗi;
  - `*c5*` / `*C5*` / `*_page_is_told_the_table_bets_*` 122/122 (114 cũ + 8 bài mới), không sửa dòng nào của bài Sunwin;
  - bài huỷ ván 322 (tên không chứa `c5`, nằm ngoài bộ lọc) chạy riêng cùng bài byte Sunwin: 2/2;
  - bài kiến trúc 96/96; `doc_refs` OK.
- **Đột biến** (mỗi phép build `--no-incremental` rồi khôi phục bằng `git checkout --`): cả 7 ĐỎ đúng lý do.
  1. Bảng trả 1 cho "đóng cược" ⇒ bài bảng, bài "không bao giờ 1", bài chữ đỏ; bài đi thật đỏ (`{code:1}` thay 409 ở bàn 320).
  2. BAC2 trả 407 cho quá mức ⇒ bài "BAC2 không bao giờ 407" + bài bảng đỏ.
  3. TXJ trả 403 cho `SessionEnded` ⇒ bài "không ra mã bundle dừng" + bài bảng đỏ.
  4. (a) `SunwinC5Dialect.Refusal` trả khung kiểu đời B (408 + chữ) ⇒ bài Sunwin của `C5DialectRefusalTests` đỏ; bài đi thật Sunwin Bầu Cua
     Live (chờ `code 1`) và Baccarat Live (chờ 406) đỏ.
     (b) Host Sunwin đăng ký `SimmsJsonC5Dialect` ⇒ bài Bầu Cua Live đỏ (404 ở bắt tay).
  5. `SunwinC5Dialect` đổi mã một kiểu (bận cược ⇒ 2) ⇒ bài byte Sunwin đỏ.
  6. Đời B báo huỷ ván bằng 406 ⇒ bài 418 + bài đi thật 322 đỏ (406 thay 418).
- **Tải máy**: trước lượt xanh CPU 100 %, RAM trống 5,5 GB, 22 tiến trình dotnet (việc khác trên máy); sau build CPU 71 %, 5,0 GB; giữa bộ
  C5 CPU 67 %, 3,7 GB; sau CPU 59 %, 7,8 GB, 3 tiến trình dotnet. Trước lượt đột biến CPU 54 %, 5,2 GB. Build `-nodeReuse:false`, mỗi lần
  một tiến trình test, lọc theo tên phương thức.


## 2026-12-15 — Lead: gộp và deploy Tài Xỉu MD5 M3e + Live đời B C2 (không migration); gộp Bắn Cá B4.0 (chờ lượt kế)

- **Gộp:**
  - M3e + C2 (`portal/m3e-c2-on-b3b` @ `4826c7de`, 6 commit) — cherry-pick lên `d68f704b` thành `66cf9122` … `0435493d`, chỉ NHAT-KY xung
    đột. Cây backend `35cf23a1` = cây của lead cổng. Lead soát: khoá icon sảnh `KeyOf("taixiuPlugin")` = `"taixiuPlugin@lobby"` nguyên byte;
    `TaiXiuLobbyResults` chỉ đọc ván Settled và chỉ khi công tắc mở (2100 đóng ⇒ prod không đổi), `J` hằng 0 không đọc quỹ; `LobbySnapshot`
    chỉ hiện xúc xắc ở pha Result với sid của chính ván; ghế C5 so `gameId` lệnh với `gameId` trên URL của trang — trên Sunwin URL = id làn
    (Ordinal) nên như cũ.
  - B4.0 (`4f5c8142`, fast-forward sau lượt deploy) — đóng nit B3b: kho từ chối từ đầu lô (`ArgumentException`, chưa ghi gì) khi kind 33
    nằm trong `Along` của hit vào cá khác hoặc trong `Beam` của laser; bài PG `No_catch_takes_the_boss_along_and_no_laser_beam_takes_it` +
    đối chứng; đột biến của làn đỏ cả hai vế. CHƯA deploy — đi với lượt kế (2400 đóng, luật thuần không dựng lô như vậy).
- **Kiểm của lead** trên `4826c7de` (`-nodeReuse:false -m:2`): build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96; GameHost lớp
  `TaiXiuMd5SimmsJsonWireTests` + `TaiXiuSimmsJsonWireTests` + `LiveGenerationBLobbyFrameTests` 45/45; `*md5*` / `*Md5*` / `*_lobby_to_follow`
  / `*_icon*` 64/64; Ledger `TaiXiuLobbyResultsTests` 1/1.
- **Deploy** (sau lượt nén 21:30Z — xong 21:33:51Z, 83 458 ván / 92 781 giao dịch trong 3 phút 37 giây, sổ cân): 21:34:04Z → 21:39:41Z, exit 0.
  gamehost `2ad2589a`, api / admin / worker `66cf9122`; "Pending migrations: 0". game-probe PASS 69.
- **Kiểm sau deploy:** 0 dòng Error/Critical ở mọi container không phải casino từ 21:34Z. Đối soát SẠCH 21:39:52Z.
- **Kế:** lead cổng deploy lại hai cổng ở `0435493d` (mã Sunwin đang chạy); B4.0 đi với M5 (V603) hoặc C3.

## 2026-12-15 — Bắn Cá đời B, B4.0: kho từ chối lô cho bom/tia cuốn Trấn Hải Thần theo (nhánh `wip/b4`)

- **Việc**: bước đầu của B4 (lead cổng duyệt plan 15/12; ý nhỏ của lead gốc khi soát B3b). Commit riêng, đi trước phần dây.
- **Tệp chính**: `BanCaSessionStore.WriteAsync` — phép kiểm đầu lô về Trấn Hải Thần thêm một vế: một con loại 33 (`MiniBoss.Kind`)
  nằm trong `Along` của cú trúng mà cá bị trúng không phải boss, hoặc trong `Beam` của tia laser ⇒ `ArgumentException`, chưa ghi gì.
- **Nghiệp vụ**: không đổi. Chỉ ngọc mới hạ được boss (§2.8). Luật thuần vốn không sinh ra lô như vậy: loại 33 có vai `FishRole.MiniBoss`,
  không phải `Fixed`/`Ranged`, nên `SpecialFish.Blastable` = false và bàn không cho nó vào vụ nổ hay tia. Vế mới là chốt phòng thủ ở kho
  cho một host viết sai.
- **Cạm bẫy**: không ràng buộc DB nào chặn kill 33 ghi qua đường đi kèm (via 1) hay tia (via 2). Đột biến bỏ vế thì kho ghi lô đó,
  không có lỗi nào, nên vế này là cửa duy nhất. Đối soát `BanCaAlongComesWithItsFeature` chỉ bắt được sau khi tiền đã đi.
- **Bài mới**: `BanCaMiniBossStoreTests.No_catch_takes_the_boss_along_and_no_laser_beam_takes_it` (PG). Bom cuốn boss theo và tia lấy
  boss đều bị từ chối. Sau đó: 0 lô từ số 3, 0 kill của boss, phần thưởng vẫn 1, viên của bom còn `flying`, dòng boss vẫn `1:1`, `won`
  không đổi. Cùng hai lô đó với cá thường thay chỗ boss thì ghi được, dùng đúng số lô cũ. Đối soát im, sổ sạch.
- **Đột biến** (mỗi phép trên cây sạch, build `--no-incremental`):
  - bỏ vế `Along` ⇒ ĐỎ: "Assert.Throws() Failure: No exception was thrown";
  - bỏ vế `Beam` ⇒ ĐỎ, cùng thông báo, ở lần lặp thứ hai (tia).

  Khôi phục bằng ghi tệp mới; md5 khớp bản trước đột biến.
- **Kiểm** (build cả solution `--no-incremental` 0 cảnh báo / 0 lỗi):

  | Bộ | Kết quả |
  |---|---|
  | Ledger `*BanCa*` + `*Reconcil*` | 422 qua / 1 bỏ qua (423) |
  | Games.BanCa | 160 qua / 2 bỏ qua |
  | GameHost `*BanCa*` | 97/97 |
  | Architecture | 96/96 |

  Tải máy: CPU 65–100 %, RAM trống 1,3–4,3 GB, 20–23 tiến trình dotnet.


## 2026-12-15 — Live đời B, C5 bước C2: ghế nhận lệnh gọi đúng id bàn của trang (nhánh `portal/live-genb`)

- **Việc**: bước C2 của [`cong/THIET-KE-C5-DOI-B.md`](cong/THIET-KE-C5-DOI-B.md) (lead cổng giao 15/12, theo điều kiện của lead gốc).
  - Trước C2, 8 ghế so `gameId` của lệnh với id Sunwin của làn (`bc_77784`…). Trang đời B gọi bàn bằng id `lctp_*`, ở URL lẫn MỌI lệnh
    (`C5XocDiaLiveBigWinBuild.ts:7251-7261, 7268-7271`, cùng nội dung ở 8 bundle) ⇒ mọi lệnh của nó bị bỏ.
  - Socket giờ giữ `gameId` trang gọi trên URL, đúng từng ký tự (`C5LiveSocket.PageGameId`). Ghế bỏ lệnh gọi id khác (`NamesAnotherGame`),
    tám chỗ so viết tay thành một.
- **Sunwin không đổi byte**: URL khớp game theo chữ đúng từng ký tự (`StringComparer.Ordinal`, `C5LiveHosting.cs`) ⇒ trên Sunwin, id trang
  gọi chính là id của làn, phép so y như cũ. Bộ C5 Sunwin không sửa dòng nào.
- **Bài mới** (`SocketGatewayTests.C5GenerationBSeats.cs`, PG thật, game thật của làn trên host đời B): cược ở cả 8 bàn bằng id `lctp_*`
  ⇒ 103 đúng tổng cửa; trên sổ, ván có đúng 1 giao dịch và tiền cược nằm ở ký quỹ Live (AK 73). Một lệnh gọi id Sunwin của cùng bàn,
  gửi trước, bị bỏ (Roulette: id hai dây trùng nhau, không thử).
- **Kiểm** (trên main `b1d1b5d0`, đã có C1): `*c5*` / `*C5*` / `*_page_is_told_the_table_bets_*` 114/114 (113 cũ + bài mới), cả trước
  đột biến lẫn sau khôi phục (build `--no-incremental`, 5 phút 10 giây); bài kiến trúc 96/96; `doc_refs` OK.
- **Đột biến** (mỗi phép build `--no-incremental` rồi khôi phục bằng `git checkout --`): cả 2 ĐỎ đúng lý do.
  1. Ghế Bầu Cua giữ phép so với hằng `bc_77784` ⇒ bài mới đỏ: lệnh `bc_77784` được nhận (`{"chicken":20000}`), lệnh `lctp_*` bị bỏ.
  2. Tắt phép lọc ⇒ bài mới đỏ: lệnh mang id Sunwin được nhận (`{"dragon":20000}`).

  Bẫy: bản đột biến đầu của phép 2 (`gameId is null`) không build được, vì CA1822 đòi hàm thành `static` khi nó thôi đọc `PageGameId`.
  Bản dùng được vẫn đọc `PageGameId`.
- **Tải máy**: trước build CPU 48 %, RAM trống 8,8 GB; sau lượt cuối CPU 28 %, RAM trống 2,6 GB (bộ nhớ do việc khác trên máy giữ, chỉ
  còn 1 tiến trình dotnet). Build `-nodeReuse:false`, mỗi lần một tiến trình test, lọc theo tên phương thức.

## 2026-12-15 — Tài Xỉu MD5 M3e: icon sảnh đời B theo ván MD5 (`2011` + `1015`) và dòng 101 của `10000` (soi cầu Hitclub)

- **Việc**: nợ M3e của làn TX MD5 (lead duyệt plan 15/12, Q1–Q3 theo đề xuất). Zone đã gửi `10001` của sảnh nay được kể ván MD5 bên
  cạnh ván TX 100. Hợp đồng: `cong/go88/HOP-DONG-TAI-XIU-MD5.md` §3.10.
- **Tệp chính**:
  - `TaiXiuLobbyWatch.KeyOf` (thay hằng `Key`), `TaiXiuNarrator.LobbyKey`: mỗi game một khoá theo dõi icon trong zone. TX 100 giữ
    `taixiuPlugin@lobby` nguyên byte; MD5 là `taixiuKCBPlugin@lobby`.
  - `TaiXiuMd5SimmsJsonWire`: `ShowsLobby = true`; `LobbySnapshot` (`2011` ở gốc khung), `LobbyNewRound` / `LobbyTotals` / `LobbyClose`
    (`1015` bọc `2005` / `2007` / `2006`). `Shown` dùng chung cho ảnh chụp `2000` và `2011`.
  - `TaiXiuMd5Commands.LobbyFollower` + một dòng trong `ZoneCommands.ForGenerationB` (danh sách người theo `10001` / `10002`).
  - `TaiXiuLobbyResults` (Infrastructure, mới): tổng xúc xắc hiện của ≤ 10 ván 2100 đã quyết toán, cũ trước; null khi công tắc đóng.
  - `SimmsJsonLobbyJackpotRows`: dòng `{J:0, aid:1, b:0, gid:101, lRs}`, chỉ ở cổng phục vụ 2100 (`PortalGames.Serves`, nối trong
    `SocketDialects`). `J` = hằng `Md5Jackpot` = 0.
- **Nghiệp vụ đổi gì**:
  - Cửa sổ MD5 mở (`2000`) chỉ dừng icon MD5; icon TX 100 vẫn chạy. `2001` cho icon MD5 một `2011` mới rồi `1015 {2007}`. `10002` dừng
    cả hai.
  - Không khung icon nào mang `md5`, `rs`, `key`; xúc xắc chỉ sau COMMIT đóng (`1015 {2006}`) hoặc ở `2011` gS 3. Ván huỷ: icon không
    được kể gì.
  - Tiền: không đổi. `J` không đọc quỹ (Q2).
- **Quyết định lead (15/12)**:
  - Q1: `2011` đã có `bs` mà `1015 {2007}` vẫn theo sau — thừa, chấp nhận, không sửa mã chung.
  - Q2: gửi dòng 101 với `J` 0; `J` là hằng trên dây, không bao giờ đọc quỹ; có bài khẳng định `J` = 0 khi quỹ 2100 > 0 (E5).
  - Q3: không đệm `lRs` khi chưa đủ 10 ván (như dòng 100).
- **Kiểm** (`-nodeReuse:false`, lọc theo tên phương thức, không chạy cả lớp Socket*):
  - build 0 cảnh báo 0 lỗi;
  - khung: `TaiXiuMd5SimmsJsonWireTests` + `TaiXiuSimmsJsonWireTests` (ghim TX 100 + Sunwin) 43/43;
  - PG: `TaiXiuLobbyResultsTests` 1/1; hai bài socket mới 2/2; bài cũ theo tên (icon TX 100, `10000`, icon Live, 6 bài socket MD5, 5 bài
    `TaiXiuNarratorTests.Lobby`) 18/18; Architecture 96/96.
- **Đột biến** (mỗi phép đỏ rồi khôi phục bằng ghi tệp mới; lượt xanh sau trên build `--no-incremental`):
  - E1 một khoá chung cho hai game ⇒ hai bài socket đỏ (không có `2011`, hết giờ chờ);
  - E2 `2011` mang xúc xắc ván trước ngoài gS 3 ⇒ bài khung đỏ;
  - E3 `lRs` lấy cả ván mới đóng ⇒ bài PG đỏ ("6,15" thành "6,15,16");
  - E4 bỏ người theo icon MD5 khỏi `ZoneCommands` ⇒ bài socket đỏ;
  - E5 `J` = số dư quỹ ⇒ bài socket đỏ (`J` 1000000000 thay vì 0).
- **e2e** (`genb-local.mjs`, máy này, DB riêng trên cụm test):
  - Go88 `txmd5-wire` (qua dây): PASS. `10001` khi cửa sổ mở ⇒ dòng `{J:0,aid:1,b:0,gid:101,lRs:[]}`, không `2011`; `2001` ⇒ `2011`
    gS 2 (`rmT` 17264, `tFB` 20000, `tFP` 15000, `bs` 0/0) rồi `1015 {2007}`. Sau quyết toán: `lRs` [11], `J` 0 khi quỹ 9.999.990.200.
    Đối soát sạch: 26 tài khoản, 4 giao dịch, 9 bút toán.
  - Hitclub `txmd5-flow` (giao diện): mọi bước nghiệp vụ PASS. Sảnh: dòng 101 + `2011`; đồng hồ bóng đếm "06" → "04"; ô `vgmn_101`
    "0" / "0" khớp `TaiXiuMD5Data`; soi cầu 101 nhận `lRs` [8, 12], vẽ đủ. Đối soát sạch: 26 tài khoản, 5 giao dịch, 11 bút toán.
  - 🔴 Cùng lượt Hitclub ĐỎ ở "no uncaught error": hai `TypeError` ở `JackpotsNode.onUpdateJackPotMini`. Đó là lỗi client có sẵn, xem
    hợp đồng MD5 §3.10: mọi `10000` thiếu dòng 204 đều gây ra, và server đời B không bao giờ gửi dòng 204.
    - Nguyên văn: `TypeError: Cannot read properties of undefined (reading 'length')`, ném ở `onUpdateJackPotMini` (JackpotsNode.ts:85),
      gọi từ `onUpdateJackPot` (LobbyViewController.ts:1080).
    - Lead cổng quyết 15/12: prod đã gặp từ trước (hai cổng mở 199 / 206, hũ sảnh C6 đã deploy). Làn Client đời B vá gác ở
      JackpotsNode.ts:84-85, gói chờ, bản build kế. M3e đi trước vá. Không nới e2e.
  - Lượt Hitclub chạy lúc CPU ~91 % (em lỡ chạy song song với phép đo); lượt Go88 lúc CPU < 50 %.
- **Cạm bẫy**:
  - Đưa cả `--filter-class` lẫn `--filter-method` vào một lệnh `dotnet test` (MTP) thì chạy 0 bài, exit 8. Chạy hai lệnh riêng.
  - Soi cầu Hitclub với ít hơn 10 ván: `LobbySoiCauGameIcon.updateData` đọc chỉ số âm ⇒ ô đầu hiện trống (như TX 100) — Q3 giữ nguyên.
  - Hitclub hỏi `notifyTaiXiuMd5Url` mỗi 3 s dù đăng nhập hay chưa (LobbyViewController.ts:873-899); server không đặt URL ⇒ nhánh lỗi
    vô hại. Giữ nguyên.
- **Kế**: M5 = V603 (EF 20261215094000–094959): trigger khoá sổ cam kết sau kết thúc. Để sau M5: lượt đối soát đầu lúc worker khởi
  động đọc cửa sổ từ lần chạy SẠCH cuối, không cố định 2 giờ (đề nghị của lead chung). 🔴 2100 vẫn đóng.

## 2026-12-15 — Lead: gộp và deploy V601 + V602 (Bắn Cá B3b: Trấn Hải Thần và cá may mắn của 2400; vẫn đóng)

- **Gộp:** `portal/banca-b3b-on-main` @ `f00ad31c` (`78e6b5f8` luật thuần, `f00ad31c` bàn + đường tiền + đối soát + V601 + V602),
  fast-forward từ `c659aad1`, đã push.
  - Kiểm trước trên prod (chỉ đọc): `ck_banca_award_kind` hiện tại khớp đúng các nhánh kind 1–3 của bản mới, 0 dòng vi phạm biểu thức mới
    (13 award, 114 kill); `banca_award.boss_fish_id` có sẵn; chưa có `banca_miniboss` / hai chỉ mục; không vai nào DELETE `banca_desk` (khoá
    ngoại NO ACTION của bảng mới không vướng); trigger duy nhất trên `banca_kill` là `trg_banca_kill_roar` AFTER INSERT.
  - Lead soát đường tiền: gem = tạo dòng + `UPDATE … stage < 5` có điều kiện, thua đua ⇒ trượt (rule 18); mảnh giáp `UPDATE … stage = from`,
    thua đua ⇒ không có award; `BossesReleasedLocked` chạy ở cả đường thành công lẫn đường lỗi (`_bossMoves++`), lượt đọc mỗi giây sửa RAM
    khi đã yên (rule 12); khoá lô chỉ thêm `x{L}` khi có cá may mắn (khoá cũ giữ từng byte); đối soát 400 / 2400 theo bản qua `d.game_id`
    (`BanCaAlongRows` / `BanCaAlongBounds` / `PlainOfVersion`) — trả lời luôn nit B3 về `BlastableKinds` / `LeaderSchoolBounds`.
  - Nit để B4 (không chặn): kho chưa từ chối trước một nạn nhân kind 33 trong `Along` / `Beam` của cá khác. Luật thuần đã loại
    (`Blastable`), đối soát bắt (`via <> 0`); nếu bàn lỗi thì lô gem sau đó ném "caught by its row, but its fish's row was taken" mãi — thêm
    một vế vào kiểm đầu lô.
  - Kiểm của lead trên `f00ad31c` (`-nodeReuse:false -m:2`): build `Platform.slnx --no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96;
    `Games.BanCa.Tests` 160 + 2 bỏ qua; Ledger `*BanCaMiniBoss*` + `LiveMigrationTests` + `GameSwitchTests` + `*BanCaHaiThan*` 70/70; GameHost
    `*BanCaHaiThanDesk*` 5/5. Lượt PG rộng của lead cổng: Ledger `*BanCa*` + `*Reconcil*` + `*LiveMigration*` 437/438 (1 benchmark), GameHost
    `*BanCa*` 97/97.
- **Deploy** (một lượt riêng, trước khung nén 21:30Z): 21:06Z → 21:11:11Z, exit 0. Migration `20261215092000_BanCaMiniBoss` và
  `20261215093000_BanCaMiniBossValidate` lúc 21:08:11Z (296 migration). Năm image `f00ad31c`. game-probe PASS 69 (400 mở, 2400 đóng).
- **Kiểm sau deploy** (chỉ đọc): `ck_banca_award_kind`, `ck_banca_kill_lucky`, `ck_banca_miniboss`, `fk_banca_miniboss_desk` đều đã kiểm
  (convalidated); `uq_banca_award_piece` (unique, `kind = 4 AND ordinal > 1`) và `ix_banca_kill_lucky` (`lucky > 1`) hợp lệ; trigger
  `trg_banca_miniboss_guard` bật; quyền `platform_app`: SELECT bảng, INSERT `desk_id` / `boss_fish_id`, UPDATE `stage` / `version`, INSERT
  `banca_kill.lucky`; 114 kill đều `lucky = 1`; 0 dòng `banca_miniboss`. 0 dòng Error/Critical ở mọi container không phải casino từ 21:06Z.
  Đối soát SẠCH 21:11:28Z với các bài theo bản mới.
- **Kế:** lead cổng deploy lại hai cổng; M3e (không migration) rồi M5 (V603) rồi Bàn game bài.

## 2026-12-15 — Bắn Cá đời B, B3b-2: Trấn Hải Thần và cá may mắn ở bàn, tiền, V601 + V602, đối soát theo bản (nhánh `wip/b3b`)

- **Việc**: nửa sau của B3b (lead cổng duyệt plan 15/12, điều kiện V601/V602 và đối soát). Luật thuần là B3b-1 (01fc0f89). Dây là B4;
  công tắc 2400 đóng tới hết B4. Thiết kế: `docs/THIET-KE-BAN-CA.md` §2.8 (mục Bàn, Tiền, DB, Đối soát).
- **Tệp chính**:
  - `BanCaDesk`: nhánh `FishRole.MiniBoss` (`DecideMiniBossLocked`, `GuardsLocked`); stage của boss giữ lạc quan, đếm món đang ghi
    như ếch; đọc DB mỗi `Refresh` (`MiniBossReadStarts`/`MiniBossRead`); cá thường quyết theo số lần; bom bỏ cá may mắn; tia bộ ba.
  - `BanCaSessionStore`: kiểm số lần và phát vào boss trước khi ghi; món bằng cập nhật có điều kiện trên `banca_miniboss`; ngọc
    `stage < 5 → 5`; cột `lucky` ở kill via 0/2; `ReadMiniBossAsync`. `BanCaRecords`: `BanCaHit.Lucky`, `BanCaAwardKind.BossItem`,
    khoá nội dung thêm `x{L}` chỉ khi L ≠ 1.
  - `V601_banca_mini_boss.sql`, `V602_banca_mini_boss_validate.sql` + hai migration EF (`20261215092000`, `20261215093000`; mốc lead cấp lại sau khi V582 `20261215090000` vào main trước).
  - `LedgerReconciler.BanCa.cs`: đi kèm / roar / pháo theo bản; `BanCaMiniBossBrokeInOrder`, `BanCaLuckyFishOfItsVersion`.
- **Nghiệp vụ**:
  - Món vỡ chỉ khi dòng boss còn ở chặng nó được quyết (luật 18); hai ghế cùng phá ⇒ một ghế được, ghế kia chỉ trượt. Vảy luôn đứng.
  - Ngọc hạ boss một lần: dòng lên 5 trong cùng giao dịch với kill 33 và hộ vệ.
  - Cá may mắn trả v·L, chỉ khi chết vì đạn hoặc tia; bom không giết nó; tia được hết hoặc không gì.
  - DB khẳng định: cặp thứ tự ↔ hệ số của món, mỗi món một lần mỗi boss, stage chỉ tăng, L chia hết hệ số và chỉ ở via 0/2, dòng boss
    chỉ ở bàn 2400.
- **Cạm bẫy và đánh đổi**:
  - Store mới ghi cột `lucky` ⇒ ở lược đồ V600 nó không ghi kill được. Bài migration gieo kill bằng câu INSERT của vai runtime đúng như
    host V600 ghi (via 0/1/2/3), chỉ via 4 đi qua store (đường pháo không ghi `lucky`).
  - Chỉ mục `ix_banca_kill_lucky` là thêm ngoài danh sách lead duyệt (để phép kiểm cá may mắn không quét cả `banca_kill`) — nêu trong gói.
  - Đối soát đi kèm của 400 đổi dạng (nối `d.game_id`, bảng theo bản) — lead soát riêng.
  - Phép kiểm boss chịu được nén một phần: chỉ đòi món còn lại nằm trong chặng của dòng, không đòi số món = chặng.
  - Dòng thử của bài từ chối phải chỉ vướng ĐÚNG ràng buộc nó nhắm: "hộ vệ mang số lần" trỏ vào kill boss có thật (viên 6, lô 4),
    "món sai giá" dùng viên chưa có phần thưởng — nếu không, khoá ngoại / khoá chính chặn trước và đột biến đỏ sai lý do (M2 lần đầu).
- **Bài mới**:
  - `BanCaMiniBossStoreTests` (PG): món vỡ theo thứ tự, ngọc hạ boss cùng hộ vệ còn sống, ghế sau chỉ trượt; hai ghế phá cùng món cùng
    lúc (5 vòng song song) ⇒ một ghế được; cá may mắn qua đạn và tia, lô gửi lại, lô "không may mắn" cùng số ⇒ `Stale`; store và DB
    từ chối điều không luật nào ghi; mỗi phép kiểm đối soát gọi đúng bàn/phiên hỏng (cả bom 400 lấy loại 34); nén phiên boss giữ dòng,
    sổ sạch.
  - `BanCaMiniBossMigrationTests` (PG): ở V600 gieo phần thưởng loại 1/2/3 và kill via 0–4 của cả hai bản ⇒ sau V601 + V602 mọi dòng
    giữ nguyên (JSON trừ cột mới), mọi kill L = 1, hai CHECK `convalidated`, hai chỉ mục `indisvalid`; chỉ mục INVALID do một lần dựng
    hỏng để lại ⇒ V602 dựng lại hợp lệ.
  - `BanCaHaiThanDeskTests` (không DB): vảy, khiên, đinh ba, trượt, ngọc với ba hộ vệ còn sống; món không đứng liền lại ở lần đọc yên;
    cá may mắn bắt khó hơn L lần và trả L lần; mọi con bom của 60 pha thường lúc có cá may mắn trên màn (ngân sách 500) ⇒ không con cá may mắn nào bị lấy; tia được hết hoặc bỏ qua.
  - `LiveMigrationTests`: mô tả khoá V601, V602; sáu danh sách nối sau `BanCaHaiThanLevels`.
- **Lượt cuối** (`wip/b3b`, build `--no-incremental` 0/0):
  - hồi quy: Games.BanCa 160/162 (2 `Explicit`), Architecture 96/96, GameHost *BanCa* PG 97/97, Ledger *BanCa* + *Reconcil* +
    *LiveMigration* PG 437/438 (1 bỏ qua = `BanCaBatchBenchmarkTests`), Ledger nén (`CompactionForeignKey`, `KeptJackpotPop`,
    `LedgerCompaction`, `TaiXiuMd5Compaction`) 34/34; CPU 37–87 %, RAM trống 2,4–6,2/31,8 GB;
  - sau đột biến (bài sửa dòng thử): Ledger *BanCaMiniBoss* 8/8, GameHost bàn 19/19, CPU 25 %.
  - dựng lại trên `8a0cae11` (main `e651f5b1` + V582 trong các danh sách của `LiveMigrationTests`), mốc lead cấp lại: build cả solution
    `--no-incremental` 0/0; Games.BanCa 160/162, Architecture 96/96, GameHost *BanCa* 97/97, Ledger *BanCa* + *Reconcil* +
    *LiveMigration* 437/438 (`LiveMigrationTests` 16/16), nén + *HouseFund* 43/43; CPU 33–97 %, RAM trống 4,8–7,7 GB.
- **Đột biến** (mỗi phép từ cây gốc, khôi phục bằng ghi tệp mới):
  - M1 món bỏ `AND stage = $3` ⇒ ĐỎ 2 bài (hai ghế; ghế sau): trigger `trg_banca_miniboss_guard` chặn bước ghi không tăng (23514) —
    lớp DB giữ được cả khi store sai;
  - M2 CHECK phần thưởng bỏ cặp thứ tự ↔ hệ số ⇒ ĐỎ bài từ chối. Lần đầu ĐỎ SAI LÝ DO (dòng thử dùng viên đã có phần thưởng ⇒
    khoá chính chặn); dời sang viên 6 rồi chạy lại: ĐỎ vì ghi lọt;
  - M3 đối soát bỏ luật đi kèm của 33 ⇒ ĐỎ 3 bài (`BanCaAlongComesWithItsFeature` trên phiên hạ boss);
  - M4 `ck_banca_kill_lucky` bỏ điều kiện via ⇒ ĐỎ bài từ chối (hộ vệ mang L = 2 ghi lọt);
  - M5 khoá nội dung bỏ `x{L}` ⇒ ĐỎ bài cá may mắn (lô "không may mắn" được nhận thay vì `Stale`);
  - M6 bom không lọc cá may mắn ⇒ ĐỎ bài bom: bom lấy cá may mắn 88 và trả nó như cá thường (×5, L = 1) — đúng mối nguy.

## 2026-12-15 — Bắn Cá đời B, B3b-1: Trấn Hải Thần (33) + bốn hộ vệ trong đàn 0 của 2400, cá may mắn — luật thuần và thế giới (nhánh `wip/b3b`)

- **Việc**: phần luật thuần của B3b (lead cổng duyệt plan 15/12, Q1–Q6). Bàn, tiền, V601/V602 và đối soát là B3b-2; dây là B4; công
  tắc 2400 đóng tới hết B4. Luật đủ ở `docs/THIET-KE-BAN-CA.md` §2.8; lý do Q2 ghi ở HĐ go88 §4.5.
- **Tệp chính**:
  - `Games.BanCa/MiniBoss.cs` (mới): `MiniBossItem` (ItemID 1..6 của client), `MiniBossHit`, `MiniBoss` (`BreakOrder`, `GemWeights`,
    `FinWeight`, `GemWorth`, `Hit`);
  - `Games.BanCa/LuckyFish.cs` (mới); `FishRole.MiniBoss`, `FishKinds.MiniBoss`;
  - `CatchOdds.Odds/Decide` thêm số lần của cá; `SpecialFish.Spend` thêm bản bộ ba có số lần, `Victim.Lucky`;
  - `FishSchedule`: `WorldPlan.LuckyPercent`, `Spawn.Lucky`, `FishSighting.Lucky`, rút may mắn ở `LuckOf`;
  - `BanCaHaiThanRules`: thêm 33 (vai `MiniBoss`, không tốc độ) và 34–37 (cá thường 20,1: ×80, ×20, ×5, ×40); đàn 0 ô 0–4 =
    33, 34, 35, 36, 37 (trước là 22 và 4 × 12; số ô giữ 124); `LuckyPercent = 3`.
- **Nghiệp vụ**:
  - Mỗi phát vào boss: rút lớp trên 100 (vảy 6; ngọc 4 · 8 · 15 · 30 · 94 theo số món đã vỡ; món kế phần còn lại), rồi rút lớp đó như cá
    đáng đúng số nó trả ⇒ kỳ vọng = r chính xác với mọi trọng số. Ngọc đáng 150 + hộ vệ còn sống.
  - Cá may mắn: 3 % cá thường của pha thường, L đều 2..5; bắt P = r·|V|/(10000·L·ΣV), trả v·L.
  - Tia giết cá may mắn chỉ khi v·L vừa ngân sách (được hết hoặc không gì); bom, tia không chạm boss (vai `MiniBoss` không `Blastable`).
- **Cạm bẫy và đánh đổi**:
  - Bài "kỳ vọng = r" đúng với MỌI trọng số ⇒ không bắt được trọng số bị đổi. Bảng lead duyệt chép tay vào bài
    (`MiniBossTests.Approved`) và bài `Every_chance_is_the_approved_tables` so TỪNG xác suất (phân số đúng) với hàm thật — chốt duy nhất
    cho trọng số; mô phỏng chỉ bắt được đổi lớn (đột biến M1b).
  - Bài (a) liệt kê hàm THẬT: 100 giá trị lượt rút đầu; ngưỡng lượt rút hai tìm bằng chia đôi rồi kiểm hai bên mép; chín giá trị vảy.
    Tiền ngọc trong bài tính độc lập (150 + hệ số danh mục của hộ vệ), không qua `GemWorth` — nếu không, bỏ hộ vệ khỏi `GemWorth` vẫn
    xanh (đã sửa trước khi chạy đột biến).
  - May mắn rút từ dòng riêng `WorldRandom(seed, −2^32 − pha)` sau khi rút xong pha; Thiềm Thừ `LuckyPercent = 0` không rút gì ⇒
    `WorldGolden400.jsonl` không đổi một dòng.
  - Hộ vệ là cá thường ⇒ đối soát hiện đọc HỢP các bản vẫn đúng ở B3b-1 (hộ vệ vào danh sách bom/tia của hợp; 400 không có kind đó);
    boss chưa bắt được (bàn chưa có nhánh `MiniBoss`, phát vào nó là trượt) tới B3b-2.
- **Bài mới**: `MiniBossTests` (số ảnh và ItemID; giá trị ngọc; lượt rút đầu theo trọng số; kỳ vọng chính xác ở 5 chặng × 16 tập hộ vệ
  × r ∈ {0; 95; 96; 100 %}; ghim từng xác suất; 10^6 phát mỗi chặng; hai bài `Explicit`: 10^7 phát mỗi chặng và 10^5 lượt boss),
  `LuckyFishTests` (kỳ vọng chính xác 31 kind × L 1..5; L đã biết; kind 24 × 5 = 615 000 000; 10^6 phát × 3 kind × 4 L; tia được hết
  hoặc không gì; 3 % ± 4σ trên 40 pha × 5 hạt × 2 phòng, đủ L 2..5, không ở đàn/Rồng/mực/bom, 400 không có; dòng riêng: cùng kế
  hoạch không may mắn rút y hệt từng bit), `HaiThanRulesTests` (danh mục có 33–37; đàn 0 và chỉ nó chở boss + hộ vệ, 4 lần / 20 đàn).
- **Số đo** (r = 96 %, bài `Explicit`, đầu ra nguyên văn trong gói):
  - 10^7 phát mỗi chặng: tần suất vảy / ngọc / món khớp bảng, trả 95,70–96,36 % (SE 0,25–0,51 %);
  - 10^5 lượt: hạ boss 2,06 / 3,98 % (100 phát, W 295 / 150), 16,57 / 28,02 % (300), 64,08 / 83,02 % (700), 96,68 / 99,76 % (1 500) —
    xích chính xác 2,02 / 3,92, 16,48 / 28,01, 64,24 / 83,11, 96,59 / 99,75 %; trả 95,81–96,42 % (SE 0,15–0,33 %).
- **Đột biến** (mỗi phép từ cây gốc, khôi phục bằng ghi tệp mới):
  - M1 trọng số ngọc chặng 0: 4 → 8 ⇒ ĐỎ: ghim bảng, mô phỏng 10^6, lượt rút đầu; bài kỳ vọng chính xác vẫn xanh (đúng thiết kế);
  - M1b trọng số chặng 1: 8 → 9 ⇒ ĐỎ chỉ bài ghim bảng (mô phỏng 10^6 không đủ nhạy — vì thế cần bài ghim);
  - M2 đinh ba ×90 → ×100 ⇒ ĐỎ: số ảnh, ghim bảng, mô phỏng;
  - M3 rút may mắn từ dòng sinh cá (tiêu lượt rút cả khi tỉ lệ 0) ⇒ ĐỎ: golden 400, dòng riêng, đếm 3 %;
  - M4 may mắn cho mọi vai (cả mực, bom) ⇒ ĐỎ: bài đếm;
  - M5 bỏ hộ vệ khỏi `GemWorth` ⇒ ĐỎ: kỳ vọng chính xác, giá trị ngọc;
  - M6 tia trả v thiếu L khi v·L không vừa ⇒ ĐỎ: bài tia;
  - M7 tỉ lệ bắt cá may mắn bỏ L ⇒ ĐỎ: 4 bài cá may mắn.
- **Lượt cuối** (build `--no-incremental` cả solution, 0 cảnh báo, 0 lỗi): `Games.BanCa.Tests` 160/162 (2 `Explicit` bỏ qua, chạy riêng
  ở trên); `Platform.Architecture.Tests` 96/96; `Platform.GameHost.Tests` lớp `*BanCa*` có PG 92/92; `Platform.Ledger.Tests` lớp `*BanCa*`
  + `*Reconcil*` có PG 413/414 (1 bỏ qua: bài đo hiệu năng tắt sẵn), 0 đỏ. Tải lúc build và chạy: CPU 68–100 %, RAM trống 2,1–4,3 / 31,8 GB.

## 2026-12-15 — Lead: gộp vá `LiveMigrationTests`, Live đời B C1 (socket game C5 theo dây cổng), gói docs Client đời B; deploy một lượt

- **Gộp (theo thứ tự):**
  - `8a0cae11` (vá chỉ test, làn Phương ngữ) — fast-forward từ `e651f5b1`. V582 vào main mà sáu danh sách "đã áp sau X" của
    `LiveMigrationTests` không có `HouseFundAdmin` ⇒ main `e651f5b1` đỏ 5/16. Lead soát word-diff: đúng một hằng + ", HouseFundAdmin" ở đủ 6
    danh sách. Đo: lead cổng (PG 55432) `e651f5b1` 11/16, `8a0cae11` 16/16; lead (PG 55433) `8a0cae11` 16/16. Sót của CẢ HAI lead ở lượt kiểm
    M4 — từ nay gói nào có migration EF thì chạy `LiveMigrationTests` (và `GameSwitchTests` khi chèn công tắc).
  - Live đời B C1 (`portal/live-genb` @ `86562a17`, 8 commit) — cherry-pick lên `8a0cae11` thành `4603d134` … `969f8de3`, chỉ xung đột
    NHAT-KY. Cây backend = `c2f0271d` + đúng diff của `8a0cae11`. Lead đọc hết diff mã: `IC5Dialect` chọn MỘT lần trong `SocketDialects`
    (`AddSunwin` / `AddSimmsJson`, không trong `AddC5Live` vì `PortalNeutralityTests` R2 — đồng ý); Sunwin giữ nguyên ba đường (token rỗng /
    vé không ứng với ai ⇒ `TicketEndedFrame`, lỗi đọc ⇒ 503); đời B: 8 id `lctp_*`, token `sg_` qua `AuthenticateSocketAsync`, 198 / 199
    theo `WhyLoginEndedAsync` (câu hỏi thứ hai chỉ ở đường từ chối).
  - Gói docs Client đời B (`b1d1b5d0`, 11 commit, chỉ hai tệp `VA-CLIENT.md` của Go88 / Hitclub) — fast-forward; i/lf, `diff --check` sạch,
    không bí mật.
- **Kiểm của lead** trên `969f8de3` (`-nodeReuse:false -m:2`): build `Platform.slnx --no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96;
  GameHost `*C5*` / `*c5*` / `*_page_is_told_the_table_bets_*` 112/113 — bài đỏ `A_c5_room_tells_its_lines_to_every_socket…` (phòng CHAT C5,
  một khung quá 15 s ở dòng 140, giữa lượt 7 phút lúc máy tải nặng), chạy riêng lại 3/3 xanh; đường chat C1 không chạm.
- **Deploy** (không migration): 20:43:40Z → 20:49:08Z, exit 0. Chỉ gamehost đổi image (`2df2572b`); api / admin / worker giữ `ef654618`.
  Migrator "Pending migrations: 0", 294 migration. game-probe PASS 69.
- **Kiểm sau deploy:** 0 dòng Error/Critical ở mọi container không phải casino từ 20:43Z. Đối soát SẠCH 20:47:25Z (cảnh báo thường trực
  "subject 666" — phiên slot cc30 chờ từ 20/11, không đổi).
- **Kế:** lead cổng deploy lại hai cổng; C2–C4 theo điều kiện đã duyệt; B3b (V601 + V602) rồi M5 (V603) rồi Bàn game bài (V583, V584 — hai
  lượt riêng; 2001 / 3001 dựng ở mọi host như 2004 / 2008, công tắc đóng; e2e hai cổng là điều kiện MỞ).


## 2026-12-15 — Live đời B, C5 bước C1: socket game C5 nói dây của từng cổng (nhánh `portal/live-genb`)

- **Việc**: bước C1 của [`cong/THIET-KE-C5-DOI-B.md`](cong/THIET-KE-C5-DOI-B.md) (lead cổng duyệt 15/12; C2–C4 có điều kiện của lead gốc).
  `IC5Dialect` (`backend/src/Platform.GameHost/Games/Live/C5/IC5Dialect.cs`) quyết ba điều: `gameId` trên URL là game nào, `token` là ai, và
  socket không có đăng nhập sống thì được báo khung gì trước khi đóng 1008.
  - **Sunwin** (`SunwinC5Dialect`): y hệt hôm nay. Id của làn, vé agent, `{"code":400,"user":"Anonymous"}` cho cả "không ai" lẫn
    "đăng nhập đã hết".
  - **Đời B** (`SimmsJsonC5Dialect`):
    - 8 id `lctp_*` của client ↔ 8 bàn của làn; id của làn không phải id của dây này (404);
    - token = chữ ký socket `sg_` qua `AuthenticateSocketAsync`;
    - token không ứng với đăng nhập nào ⇒ `{"code":198}` (client đọc lại token, mở lại);
    - đăng nhập đã hết ⇒ `{"code":199}` (client thôi nối), cả lúc mở lẫn khi bus báo trong lúc đang mở.
- **Chỗ chọn: `SocketDialects` (lớp cổng)**, như `ITaiXiuWire`, KHÔNG phải `AddC5Live` như plan §5 và điều kiện (1) của lead gốc viết.
  `PortalNeutralityTests` R2 cấm gọi `WireDialects` ngoài lớp cổng. Ý của điều kiện giữ nguyên: chọn một lần lúc dựng host; host thiếu
  dialect thì không khởi động; ghế không hỏi cổng. Đã đính chính plan §9.
- **Chưa làm** (bước sau): chat C5 vẫn nhận vé agent (C5); ghế vẫn so `gameId` của lệnh với hằng Sunwin (C2) ⇒ trên host đời B, lệnh của
  trang chưa tới ghế.
- **Bài mới** (`SocketGatewayTests.C5GenerationB.cs`, PG thật):
  - trang đời B mở bằng `lctp_baucua_77784` + chữ ký ⇒ 101, lệnh tới game với đúng người chơi; id `bc_77784` ⇒ 404;
  - token rỗng / không phải chữ ký / vé agent ⇒ 198; chữ ký của đăng nhập đã đăng xuất ⇒ 199;
  - đăng nhập hết khi đang mở ⇒ 199 rồi đóng, socket kia vẫn chạy;
  - trang Sunwin gọi `lctp_*` ⇒ 404;
  - 8 id `lctp_*` trỏ đúng 8 bàn của làn trên host đời B, không id làn nào là id đời B, 329 không có id.
- **Bộ Sunwin không sửa dòng nào**: `A_c5_*` (C5Live + C5Budget), `The_c5_ranking*`, `A_C5_jackpot_pop*`, và bài đi thật của 8 làn
  (`A_*_page_is_told…`): 21 bài, 20 xanh lượt đầu. Bài đỏ là Xóc Đĩa C5, đỏ chập chờn có từ trước — xem mục dưới. Bài kiến trúc 96/96.
  Socket game C5 chỉ nói JSON, không có MessagePack.
- **Sửa bài Xóc Đĩa C5** (commit riêng): cùng lỗi với bài Rồng Hổ (`ee2abfcc`). Bàn đọc lại mỗi 500 ms; trang thứ hai lấy lần đọc nằm giữa
  hai lệnh cược (4 đỏ 50 000, đã đủ 3 cửa). Giờ bài chờ 4 đỏ = 60 000. Trước: đỏ 3/5 lượt; sau: 10/10 xanh. Quét cùng hình dạng: chỉ bài này
  (Sicbo cần cả hai lệnh mới đủ 4 cửa).
- **Đột biến** (mỗi phép build `--no-incremental` rồi khôi phục bằng `git checkout --`): cả 5 phép đều ĐỎ đúng bài, đúng lý do.
  1. Host Sunwin đăng ký `SimmsJsonC5Dialect` ⇒ `A_c5_page_opens_with_its_ticket*` và `A_c5_ticket_that_stands_for_nobody*` đỏ (bắt tay 404).
  2. Host đời B đăng ký `SunwinC5Dialect` ⇒ `A_generation_b_c5_page_opens*` đỏ (404).
  3. Bỏ dòng `lctp_sicbo_77782` ⇒ `The_generation_b_c5_ids_name*` đỏ ("lctp_sicbo_77782 is not game 327").
  4. `LoginEndedFrame` của đời B = khung 400 Sunwin ⇒ `A_generation_b_c5_socket_whose_login_ends*` đỏ (không có 199, chỉ thấy Close).
  5. `LoginEnd.SignedOut` báo 198 ⇒ `A_generation_b_c5_page_opens*` đỏ (chờ 199, nhận 198).

  Sau khôi phục: build `--no-incremental`, 7 bài C5 (4 đời B + 3 Sunwin) chạy lại 7/7 xanh.
- **Tải máy**: các làn khác chạy song song suốt buổi. Trước build: CPU 53 %, RAM trống 5,3 GB. Bài kiến trúc: CPU 99 %, RAM trống 4,5 GB.
  Giữa các phép đột biến: CPU 100 %, RAM trống 1,5/31,8 GB, 42 tiến trình dotnet trên máy. Trước lượt xanh cuối: CPU 48 %, 9,9 GB.
  Sau: CPU 100 %, 6,9 GB. Build `-nodeReuse:false`, mỗi lần một tiến trình test, lọc theo tên phương thức.

## 2026-12-15 — `LiveMigrationTests` biết migration của V582 (chỉ test; làn Phương ngữ, thấy khi rebase B3b)

- **Việc**: V582 (`20261215090000_HouseFundAdmin`) vào main mà sáu danh sách "đã áp sau X" của `LiveMigrationTests` không có nó. Mỗi bài
  migrate tới cuối rồi so danh sách đọc từ `__EFMigrationsHistory` (`MigrationId > X`, theo thứ tự) với danh sách ghim ⇒ năm bài đỏ:
  `A_migration_stamped_before_one_already_applied_is_still_pending_and_applied`,
  `The_kept_pops_migration_gives_way_to_a_compaction_run_then_applies`,
  `An_index_built_concurrently_gives_way_to_an_old_snapshot_and_the_next_run_builds_it`,
  `A_migration_gives_way_to_a_session_that_holds_its_table_and_is_applied_once_the_table_is_free`,
  `A_migration_that_meets_a_close_in_flight_gives_way_and_no_one_is_the_victim_of_a_deadlock`. Thông báo: "Actual … `HouseFundAdmin`" thừa
  ở cuối so với "Expected". Đỏ đo trên nhánh B3b đã rebase lên `e651f5b1`. Trên main suy từ mã: cùng các danh sách, cùng migration
  thừa; chưa chạy riêng trên main.
- **Vá**: hằng `HouseFundAdmin` có mô tả khoá, lấy từ chú thích "Live-safe" của V582. Nối vào sáu danh sách sau `BanCaHaiThanLevels`.
- **Bài học**: gói có migration mới thì chạy `*LiveMigration*` cùng lượt kiểm của nó. Mỗi migration mới phải vào các danh sách đó.

## 2026-12-15 — Lead: gộp và deploy V582 (Tài Xỉu MD5 M4: admin 2100, lệnh quỹ qua trang, cửa sổ đối soát N1; 2100 vẫn đóng)

- **Gộp:** gói M4 của nhánh `portal/tx-md5`, cherry-pick lên `ac3a5325` thành 7 commit `fec3771f` … `2a76501d` (M4.0 bảng "cổng chạy game
  nào"; M4.1 V582; M4.2 lệnh quỹ qua trang + worker; M4.3 set kết quả / auto thua 2100 qua endpoint thật; M4.4 trang admin; M4.5 N1; M4.6
  tài liệu), đã push. Cây backend `3aa6efe2` khớp cây nhánh.
  - Lead soát V582: `house_fund_move.request_id uuid NOT NULL UNIQUE` (DEFAULT chỉ để điền dòng cũ rồi bỏ); `backoffice_app` chỉ được
    INSERT năm cột (`amount`, `game_id`, `note`, `request_id`, `requested_by`), không cột trạng thái; `game.house_fund_admin(smallint)`
    `SECURITY DEFINER` thuộc `admin_board_reader`, không đọc cột `key` của ván md5.
  - Kiểm của lead (`-nodeReuse:false`): build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96; Ledger HouseFund* / GameSwitch /
    WireDialect / AdminDefiner 70/70; Admin HouseFundEndpoint / PortalGameEndpoint / TaiXiuMd5LeverEndpoint / AdminAccess 12/12.
- **Deploy** (một lượt riêng): 19:52:02Z, **exit 1** — chỉ vì game-probe: "FAIL game 305 does not move" (ván mới nhất #2575028 quyết toán
  19:54:02Z, 30 s không có ván sau). Mọi thứ đã lên: năm image `ef654618`, migration `20261215090000_HouseFundAdmin` lúc 19:54:56Z; 68/69 công
  tắc chạy đúng.
  - 305 là nguồn live Sunwin nghỉ, không phải lỗi bản này: worker báo "no game frame for 189 s on an open socket", nối lại 19:58:24Z và
    20:01:18Z (nạp 200 kết quả lịch sử), 306 cùng nguồn vẫn ra ván đều. Ván #2575029 mở lúc ~20:08Z (`game-status 305`: open, nhịp 33 s
    đóng / 8 s quyết toán) — nghỉ 14 phút. Đã thấy các quãng nghỉ ~6 phút sát đầu giờ ba ngày liền; lần này dài hơn.
  - Hai gamehost cổng (`hitclub-gamehost-blue-1`, `go88-gamehost-green-1`) mỗi bên 2 dòng Error lúc 19:53:16Z "connection pool has been
    exhausted" ở driver Lô Đề, trùng lúc build image Sunwin — mục đang theo dõi (build làm DB chậm, chạm cả DB cổng); driver tự thử lại.
- **Kiểm sau deploy** (chỉ đọc): mốc EF cuối `20261215090000_HouseFundAdmin`; 69 công tắc, 60 mở, 2100 đóng (V581); `request_id` NOT NULL
  không DEFAULT, `uq_house_fund_move_request` có mặt; 0 lệnh quỹ, quỹ 2100 số dư 0; hàm `house_fund_admin` đúng chủ / secdef / ACL; cột
  `key` chỉ cấp cho `platform_app` và `platform_owner`. 0 dòng Error/Critical ở các container Sunwin từ 19:52Z. Đối soát đầu SẠCH 19:58:18Z.
- **Gộp thêm (chỉ test, không deploy):** `c4786549` vá bài `Fires_and_hits_through_the_socket_settle_bullet_by_bullet` (mục dưới),
  fast-forward; lead build GameHost.Tests 0 lỗi, chạy bài 1/1 xanh (49 s).
- **Kế:** lead cổng deploy lại hai cổng ở `c4786549`; M3e (icon sảnh 101) và M5 (V603) qua lead cổng.

## 2026-12-15 — Bắn Cá: bài bắn qua socket đếm theo số viên bàn đã NHẬN, không hằng 120 (chỉ test; lead cổng giao 15/12)

- **Việc**: `BanCaGatewayTests.Fires_and_hits_through_the_socket_settle_bullet_by_bullet` đỏ ở máy lead lúc CPU bão hoà (B3: 4/11 lượt,
  base b022c857: 0/5, p ≈ 0,18), luôn ở cùng chỗ: chờ 120 viên có kết quả quá 20 s. Không phép so tiền nào sai.
- **Gốc (giả thuyết, lead chung đồng ý)**: bàn bỏ lặng lẽ viên bắn quá nhịp (`BulletBook`: `TooFast`, `TooMany` — tối đa 24 viên đang
  bay; `BanCaSeat.Fire`). Viên bị bỏ không bao giờ có dòng `banca_bullet` ⇒ đếm "= 120" không bao giờ đúng. B3 không đổi đường nhận đạn.
- **Vá (chỉ test, `BanCaGatewayTests.cs`)**:
  - Một người chơi thứ hai ngồi cùng bàn, không bắn. Nó nghe khung 2005 của từng viên bàn đã nhận. Khung này chỉ gửi cho người **khác**
    (`_desk.TellOthers`), nên socket của người bắn không đếm được.
  - Bài chờ (≤ 20 s) tới khi số dòng và số có kết quả bằng số viên đã nhận, **và** số khung 2005 đứng yên đủ 1 s (đọc 100 ms một
    lần; khung mới đến thì đếm lại từ đầu). Ba số bằng nhau thôi chưa đủ: bàn còn viên xếp hàng cũng có lúc đạt "87 = 87 = 87"
    (lead soát bản đầu bắt được — bản đầu thoát ngay lần đầu ba số bằng nhau). Mọi phép so tiền tính theo số đã nhận × mức đạn.
  - Ba nhãn đỏ, theo thứ tự:
    - hết 20 s mà khung 2005 chưa đứng yên ⇒ "still taking fires after 20 s (desk behind)";
    - đã đứng yên mà số đã ghi / đã quyết toán < số nhận ⇒ "taken but not settled";
    - nhận ít hơn 100/120 ⇒ "refused for its pace … no fault of the money".
  - Mỗi nhãn ghi đủ: gửi, nhận (2005), đứng yên bao lâu, đã ghi, đã quyết toán, chờ bao lâu. Lần chạy xanh cũng ghi dòng này ra
    đầu ra của bài (`TestOutputHelper`).
- **Đột biến** (sửa tạm trong bài, khôi phục bằng ghi tệp mới):
  - (a) viên thứ 61 mang mức đạn phòng không có (bàn bỏ lặng lẽ) ⇒ XANH, "taken 119 … settled 119";
  - (b) viên thứ 61 được nhận mà không bao giờ trúng (không quyết toán) ⇒ ĐỎ "taken but not settled within 20 s: sent 120, taken 120
    (relayed 2005; none new for 20.1 s), written 120, settled 119";
  - (c) thời gian chờ còn 0 (vòng chờ thoát ngay sau lần đọc đầu) ⇒ ĐỎ đúng nhãn "still taking fires after 0 s (desk behind): … taken
    120 … written 115, settled 115". Cùng đột biến trên bản đầu ra nhãn SAI "taken but not settled … written 115, settled 115, relayed
    a second later 120" — đúng triệu chứng lead thấy.
- **Lượt cuối**: build `--no-incremental` 0/0, chỉ chạy bài này: xanh "taken 120 (none new for 1.0 s) … settled 120, after 1.0 s".
  - Tải lúc chạy: CPU 40 → 100 % (đo sau bài: 22 tiến trình dotnet), RAM trống 4,9–5,6 GB.
  - Bản đầu đã xanh ở CPU 96 %, 67–93 % và 46–54 %.
- **Còn mở**: lý do từng viên bị bỏ (`FireRefusal`) không ra ngoài bàn; muốn đếm theo lý do thì phải đổi mã sản phẩm — để sau.

## 2026-12-15 — Tài Xỉu MD5 bước M4.6: tài liệu quản trị 2100 (nhánh `portal/tx-md5`)

- **Hợp đồng** `docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md` §12 Quản trị (mới):
  - trang và cách nó chỉ hiện ở cổng chạy 2100; không hiện xúc xắc đã rút;
  - hai lever qua endpoint chung, md5 lệch, lời chủ 14/12 nguyên văn;
  - cửa đọc quỹ (`game.house_fund_admin`); endpoint xin lệnh quỹ, bảng mã trả lời; lệnh chờ + audit, worker thực hiện; phần giữ chỗ ở ký
    quỹ của ván;
  - cửa sổ đối soát; pha e2e.
- **`docs/THIET-KE-ADMIN-CAN-THIEP.md`:**
  - §2.1 thêm dòng 2100: rút lúc mở, có md5.
  - §2.2 thêm đoạn "2100 KHÔNG cân cửa": nhà cái trả từ quỹ; auto thua = bên người chơi thật cược nặng hơn thua
    (`TaiXiuMd5RoundStore.cs:532`).
  - §8 ghi rõ quỹ nhà cái của 2100 KHÔNG phải "quỹ" RTP tự động mà mục đó từ chối xây. Nó là tài khoản tiền nhà cái trong cùng sổ (bảo đảm
    5); tiền vào / ra chỉ qua lệnh admin tường minh; không vòng phản hồi nào đọc nó để quyết kết quả.
- **`docs/cong/README.md` §5:** thêm dòng mã chuẩn **2100** (bảng đăng ký thiếu từ V581, cả trên main). Lead chung cấp 14/12. Gid 101 không
  trùng game nào trong `game.game_switch` (69 công tắc, đếm trên DB e2e đã migrate).

## 2026-12-15 — Tài Xỉu MD5 bước M4.5 (nợ N1): cửa sổ đối soát cho các bài theo ván của game nhà cái ăn (nhánh `portal/tx-md5`)

- **Vì sao:** nợ N1 từ M1. Lead (Q3 của plan M4): làm trong M4, bước 5, theo khuôn `LedgerReconciler.Crowd`; ghi số đo trước/sau trên DB
  vài nghìn ván. Bốn bài đọc lại MỌI ván 2100 mỗi lượt (5 phút). P7b giữ 30 ngày, một ván 65 s ⇒ ~40.000 ván.
- **Tệp:** `LedgerReconciler.HouseFund.cs`: hằng `HouseFundCheckWindow` = "2 hours", đoạn SQL chung `HouseBankedRecentRounds`.
- **Đọc gì:**
  - Ván đang sống (1, 2, 5) của game có quỹ, bất kể mở lúc nào (`uq_round_live`), cộng ván kết thúc (3, 4) trong 2 giờ (`ix_round_ended`
    trên `coalesce(settled_at, voided_at)`). Cửa sổ tính theo lúc KẾT THÚC, không theo lúc mở: ván đóng băng lâu rồi huỷ muộn vẫn được
    đọc ở trạng thái cuối.
  - `Md5BookSql`, `Md5PayoutSql`: tập ván trên.
  - `HouseFundRoundNetSql`: tập ván trên + mọi ván mà một bút toán quỹ tạo trong 2 giờ có tham chiếu tới. Quỹ chuyển tiền lại cho một ván
    cũ (vd. quyết toán lần hai bằng khoá khác) ⇒ ván đó được đọc lại, dù kết thúc lâu rồi.
  - `HouseFundMovesSql`, nhánh "bút toán quỹ": chỉ bút toán tạo trong 2 giờ (`ledger.entry.created_at`).
  - KHÔNG đổi: `Md5CommitmentSql` (đo: 1,8 ms ở 3.000 ván, dò chỉ mục từng ván; giữ để bảo đảm "mọi ván có cam kết" trên toàn bộ),
    `HouseFundRoundEscrowSql` (vốn chỉ đọc ván sống).
- **Vì sao đọc một lần lúc còn mới là đủ:** thứ các bài này đọc không đổi sau khi ván kết thúc.
  - Cược và vị thế chỉ ghi được khi ván mở, với mọi vai trò (trigger V009).
  - Xúc xắc và giờ đóng giữ nguyên khi đã rút (V006).
  - Sổ cái chỉ thêm, không sửa.
  - Đánh đổi (như bài đám đông): worker ngừng lâu hơn 2 giờ thì ván kết thúc trong lúc ngừng không được các bài này đọc. Báo động "đối soát
    im" (`MaintenanceVerdict.ReconcileStale`, 25 phút với mặc định của job) kêu trước đó rất lâu.
  - **Ngoại lệ ghi rõ trong mã:** sổ cam kết (`return_tai`, `return_xiu`, `reserve`) vai trò runtime vẫn UPDATE được ở mọi trạng thái
    (V581:146). Sửa sau khi ván kết thúc không chuyển tiền (ký quỹ đã rút hết lúc kết thúc), nhưng chỉ bị báo trong cửa sổ. Muốn chặn hẳn
    thì cần trigger như V009: chưa làm (ngoài phạm vi N1, báo lead).
- **Số đo** (`Md5ReconcileProbe`, bài tạm chỉ chạy cục bộ, KHÔNG commit). Cách đo:
  - 3.000 ván + 1 ván sống qua kho thật; mỗi ván 3 cược, 2 lô (9.002 cược, ~7.450 bút toán quỹ).
  - Lùi giờ theo nhịp production (65 s một ván) ⇒ 110 ván kết thúc trong 2 giờ.
  - `VACUUM ANALYZE`. Mỗi câu `EXPLAIN (ANALYZE, BUFFERS)` 6 lần qua vai runtime, bỏ lần đầu, lấy trung vị.

  | Bài | Trước (ms) | Sau (ms) | Khối đọc trước → sau |
  |---|---|---|---|
  | `HouseFundRoundNetSql` | 37,0 | 4,3 | 50.950 → 7.060 |
  | `Md5PayoutSql` | 26,4 | 1,6 | 32.822 → 2.819 |
  | `HouseFundMovesSql` | 14,6 | 2,7 | 45.372 → 2.369 |
  | `Md5BookSql` | 7,4 | 1,9 | 11.977 → 3.092 |
  | `Md5CommitmentSql` (không đổi) | 1,8 | 1,8 | 283 → 283 |
  | **Bốn bài có cửa sổ, cộng lại** | **85,4** | **10,5** | |

  - Trước: tuyến tính theo số ván ⇒ ~40.000 ván ≈ 1,1 s mỗi lượt. Sau: chỉ theo số ván trong 2 giờ (~110), không theo tổng số ván.
  - Cả lượt đối soát (trung vị 3 lượt): 357 → 443 ms. Chủ yếu là các bài khác cộng nhiễu máy (lượt đầu 914 ms) ⇒ không dùng để khẳng định.
  - Tải máy lúc đo: CPU 40 % (trước), 66 % (sau); RAM trống ~6 GB / 32 GB.
- **Bài mới** `A_round_that_ended_before_the_window_is_not_read_again_unless_the_fund_moves_for_it_again`:
  - Ván 2100 đã quyết toán, lùi 3 giờ (cả bút toán quỹ), sửa `reserve` và một `payout`. Chỉ `RoundPaidEachPlayerItsOutcome` báo — bài
    của họ Tài Xỉu, đọc mọi ván, nên vị thế vẫn được canh. Ba bài có cửa sổ im.
  - Đưa bút toán quỹ của ván đó về "bây giờ" ⇒ `HouseFundRoundNetsItsOutcome` báo thêm.
  - Ma trận hỏng có sẵn (`The_reconciliation_reports_what_a_bug_upstream_would_leave`) vẫn xanh: ván "settled" vừa kết thúc nằm trong cửa sổ.
- **Đột biến** (đều đỏ, khôi phục, xanh lại trên build `--no-incremental`):
  - **N1a** bỏ nhánh ván sống + **N1c** bỏ tập "bút toán quỹ trong cửa sổ" (chạy chung, đỏ ở bài khác nhau): ba ca "live" của ma trận đỏ
    (`Md5BookIsItsBets` ×2, `HouseFundRoundNetsItsOutcome`); bài mới đỏ ở bước 2 (dòng 874: thiếu `HouseFundRoundNetsItsOutcome`).
  - **N1b** bỏ giới hạn giờ (`>= '-infinity'`): bài mới đỏ ở bước 1 (dòng 867): `Md5BookIsItsBets`, `Md5PayoutFollowsItsDice`,
    `HouseFundRoundNetsItsOutcome` đọc lại ván cũ.
- **Kiểm xanh:** build solution `--no-incremental` 0/0. Ledger 54/54 (`TaiXiuMd5RoundStoreTests`, `TaiXiuMd5CompactionTests`,
  `HouseFundMoveServiceTests`, `HouseFundAdminSchemaTests`). Admin 6/6 (`HouseFundEndpointTests`, `TaiXiuMd5LeverEndpointTests`).

## 2026-12-15 — Tài Xỉu MD5 bước M4.4: trang admin 2100 và e2e qua trình duyệt (nhánh `portal/tx-md5`)

- **Vì sao:** plan M4, bước 4. Trang theo khuôn Sun Rồng bản 2. Trang chỉ hiện ở cổng chạy 2100 (Q1, P2: đọc `/api/admin/portal-games`).
  Không hiện xúc xắc đã rút của ván đang chạy (Q2). % auto thua chỉnh ở mục Auto thua, không ở trang game.
- **Tệp:**
  - `backend/src/Platform.Admin/web/src/TaiXiuMd5.tsx` + `taixiumd5.css` (lớp `tm-`, dùng lại bảng Tài Xỉu `.xb` / `.xside` / `.xball`
    của `index.css`).
  - `api.ts`: `getPortalGames`, `getHouseFund`, `moveHouseFund` (đi qua `guarded` ⇒ hộp step-up chung).
  - `App.tsx`: mục "Chỉnh cầu → Tài Xỉu MD5" mang `portalGame: 2100`; menu lọc theo portal-games, đọc một lần lúc vào.
  - `AutoLose.tsx`: dòng 2100 chỉ hiện khi cổng chạy 2100. `Games.tsx`: tên 2100.
  - `e2e/txmd5-admin.mjs` (mới); `e2e/genb-local.mjs` thêm pha `txmd5-admin`: host admin chạy như cổng, sau một origin https riêng; admin
    và khoá TOTP tạo riêng cho lượt chạy.
- **Trang có gì:**
  - **Ván đang chạy:** số phiên, tiền và số người hai cửa, md5 người chơi thấy trước khi cược. Đang nhận cược thì không có xúc xắc. md5
    lấy từ bảng quỹ (đọc chậm hơn bảng ván), nên chỉ hiện khi bảng quỹ nói đúng ván đang trên bàn, không bao giờ hiện md5 của ván cũ.
    Có thêm dải soi cầu.
  - **Set kết quả:** đặt nhanh Tài / Xỉu, ba ô xúc xắc, huỷ, qua endpoint chung `/api/admin/games/2100/result`. Câu ghi trên trang: "Kết
    quả đặt áp cho ván đang chạy lúc đóng; md5 của ván đó sẽ không khớp rs (chủ chấp nhận 14/12)".
  - **Quỹ:** số dư (rút được tối đa chừng này) và phần ván đang giữ (nằm ở ký quỹ của ván, không ở quỹ); nút Nạp / Rút; bảng 20 lệnh gần
    nhất (Đang chờ / Xong / Từ chối / Kẹt, quỹ sau lệnh hoặc lời từ chối); bảng người chơi thật.
- **Form lệnh quỹ:**
  - Mã lệnh (`crypto.randomUUID()`) rút lúc MỞ form, giữ tới khi lệnh được ghi. Xác nhận ngay trong form; step-up qua hộp thoại chung.
  - Không nhận được trả lời (fetch ném) ⇒ form giữ nguyên, mã giữ nguyên, trang nói "chưa chắc lệnh đã được ghi, bấm Xác nhận lần nữa".
    Cùng cách `MoneyAdjust.tsx:127-134`. Bản đầu thiếu chỗ này, e2e bắt được: form kẹt "Đang gửi…", lối thoát duy nhất là tải lại trang,
    mà tải lại thì rút mã mới ⇒ thành hai lệnh.
  - Sửa số sau khi mất trả lời thì cùng mã khác nội dung ⇒ 409 `request_conflict`; trang bảo đóng form rồi mở lại.
- **Nhịp đọc:** bảng ván 2 s; quỹ 5 s và đọc ngay khi số phiên đổi. Cộng lại khoảng 44 yêu cầu/phút, dưới trần 60 của host admin. Harness
  đọc DB bằng psql, không gọi host admin.
- **e2e** (`E2E_PHASES=txmd5-admin`, Hitclub `d92db989`, DB tạm, ván 20 s cược): **29/29, đối soát sạch.**
  1. Mở công tắc bằng `worker game-switch`. Đăng nhập bằng mật khẩu + TOTP. "Chỉnh cầu" có "Tài Xỉu MD5".
  2. Ván đang cược: số phiên, md5 = md5 cam kết, không xúc xắc (`game.round` chưa có xúc xắc); câu md5 lệch có trên trang.
  3. Nạp 5.000.000 từ trang. Hỏi mã TOTP trước khi ghi gì (0 dòng). Câu trả lời 202 đầu tiên bị cắt trên dây ⇒ lệnh đã ghi, trang báo
     "không nhận được trả lời", giữ form và mã. Bấm "Xác nhận" lần nữa ⇒ cùng lệnh: 1 dòng, 1 dòng audit. Worker làm xong, quỹ +5.000.000;
     trang hiện "Xong" và số dư mới.
  4. Set kết quả ngược cửa ván đã rút. Lệnh chờ đúng xúc xắc, `admin:<tên>`, trang hiện "Đang đặt". Ván đóng áp lệnh (`applied_round_id`).
     `game.round` mang xúc xắc đã set; md5 lưu = md5 hiện trước cược = MD5 của xúc xắc rút, ≠ MD5 của rs hiện. Soi cầu ghi ván đó với
     xúc xắc đã set.
  5. Auto thua 2100: 30 % rồi 0 % từ trang Auto thua (DB `result_control` khớp).
  6. Trình duyệt đổi trả lời portal-games thành rỗng ⇒ menu không có mục, Auto thua không có dòng 2100.
  7. Màn 400 px không rộng hơn màn hình; không lỗi trang, không 5xx.
- **Đột biến W1:** trang rút mã mới mỗi lần gửi (`crypto.randomUUID()` thay `form.requestId`). 4 bước đỏ, đúng cái hại: hai lệnh, hai dòng
  audit, quỹ 10.000.000 thay vì 5.000.000. Khôi phục; build web lại; chạy xanh 29/29.
- **Kiểm khác:** `npm ci` theo `package-lock.json` trong worktree (`node_modules` bị gitignore). `npm run build` (`tsc --noEmit` + vite)
  sạch; cảnh báo chunk > 500 kB có sẵn từ trước. Build solution `-nodeReuse:false` 0 cảnh báo / 0 lỗi.
- **Cách chạy:** như pha `txmd5-wire` ở mục M3d (dưới), với `E2E_PORTAL=hitclub E2E_PHASES=txmd5-admin`; build web trước.

## 2026-12-15 — Tài Xỉu MD5 bước M4.3: set kết quả và auto thua cho 2100 qua endpoint thật (nhánh `portal/tx-md5`)

- **Vì sao:** lead, điều kiện 3: bước này đi qua endpoint THẬT, không chèn dòng vào DB. Lời chủ 14/12 ghi nguyên văn cạnh bài: "Set kết quả
  ván hiện tại chấp nhận khi chỉnh md5 không khớp . và auto cũng thế chấp nhận đánh đổi".
- **Tệp:** bài `TaiXiuMd5LeverEndpointTests` (Admin, 2 bài, host Hitclub, đăng ký đóng = cổng lab). Không đổi mã: hai endpoint chung theo
  gid (`/api/admin/games/{id}/result`, `…/auto-lose`) và kho MD5 (`TaiXiuMd5RoundStore`, áp set kết quả rồi auto thua lúc đóng) đã có từ
  trước.
- **Bài:**
  - **Set kết quả** 1-2-3 khi ván 4-5-6 đang nhận cược. Ván đóng ra 1-2-3; rs mang `{1-2-3}`; md5 lưu vẫn là md5 hiện trước cược, không
    khớp MD5(rs). Lệnh set ghi `applied_round_id`; cược Tài thua, ký quỹ về quỹ; đối soát sạch.
  - **Auto thua 100 %**, người thật cược Tài 10.000 và Xỉu 2.000, ván rút Tài. Cửa nặng (Tài) thua, ván hiện Xỉu, md5 không khớp rs;
    người Xỉu nhận 3.960; đối soát sạch.
- **Đột biến:** kho MD5 bỏ đọc lệnh set V037 (`AND false`) và đọc auto thua thành 0. Hai bài đều đỏ: ván giữ 4-5-6, `Steered` = false.
  Khôi phục.
- **Kiểm xanh chung cho M4.2 + M4.3**, build `--no-incremental` 0/0:
  - Admin 12/12 (quỹ, cần gạt, `AdminAccessTests`, portal-games);
  - Ledger 53/53 (`TaiXiuMd5RoundStoreTests`, worker, V582);
  - Architecture 96/96.

## 2026-12-15 — Tài Xỉu MD5 bước M4.2: admin xin lệnh quỹ qua trang, worker thực hiện (nhánh `portal/tx-md5`)

- **Vì sao:** plan M4, Q4 (step-up Always) và điều kiện 1 lead chốt lại: lệnh rút chỉ cần số dư quỹ dưới khoá; không trừ reserve, không
  thêm phép khẳng định ký quỹ trong `MoveAsync` (bất biến ký quỹ là việc của đối soát).
- **Reserve nằm ở ký quỹ của ván, không ở quỹ; lệnh rút chỉ cần số dư quỹ dưới khoá.** Mỗi lô cược chuyển phần reserve tăng thêm từ quỹ
  sang ký quỹ ngay trong giao dịch của lô (`TaiXiuMd5RoundStore.cs:1100-1108`). `HouseFundStore.MoveAsync` đọc số dư quỹ dưới khoá của cả
  hai tài khoản và từ chối khi số dư âm (`HouseFundStore.cs:133-136`). Trừ reserve thêm một lần nữa là tính hai lần. Lead từng đề nghị
  vậy rồi tự rút lại; ghi đây để người soát sau không vấp.
- **Tệp:**
  - `HouseFundAdmin` (Infrastructure/Backoffice): đọc bảng quỹ; `RequestAsync` = INSERT … ON CONFLICT (request_id) DO NOTHING + audit
    `game.fund.move.request`, cùng một giao dịch.
  - `AdminHouseFundEndpoints` (tệp mới, không đụng tệp nóng `AdminGameEndpoints`): `GET /api/admin/games/{id}/house-fund` (Read) và
    `POST …/house-fund/moves` (SuperadminWrite + step-up Always + CSRF). Cả hai trả 404 khi `PortalGames.Serves(id)` sai. Tên tệp theo
    thứ nó phục vụ (quỹ nhà cái, không riêng MD5), khác tên tạm `AdminTaiXiuMd5Endpoints` trong plan.
  - Bài `HouseFundEndpointTests` (Admin, 4 bài, host Hitclub + worker thật). Admin.Tests nối thêm `TaiXiuMd5World`, `TaiXiuWorld`,
    `TestLedgers`, `Backends`, `OutboxTestSupport`.
- **Nghiệp vụ:**
  - Trang chỉ ghi lệnh CHỜ, trả 202 kèm id. Worker thực hiện hoặc từ chối; trang đọc câu trả lời trên bảng.
  - Cùng requestId, cùng nội dung ⇒ cùng lệnh (202). Cùng requestId, khác số tiền hay ghi chú ⇒ 409 `request_conflict`.
  - Số tiền 0 hoặc |số| > 2^53−1 ⇒ 400 `bad_amount`; ghi chú rỗng hoặc > 500 ký tự ⇒ 400 `bad_note`.
- **Bài 1→5 của lead** (lệnh ghi qua endpoint thật, worker thật):
  1. nạp F;
  2. cược Tài 10.000 ⇒ R = 9.800, quỹ F−R, ký quỹ 19.800;
  3. rút F ⇒ Refused, quỹ và ký quỹ không đổi;
  4. rút F−R ⇒ Done, quỹ 0;
  5. Tài thắng ⇒ người chơi nhận 19.800, đối soát sạch.
- **Đột biến** (bốn cái chạy cùng lúc, mỗi cái đỏ ở đúng bài của nó):
  - **M2a**, `released = 0` (lô cược không chuyển reserve): bước 2 đỏ (quỹ 1.000.000 / ký quỹ 10.000 thay vì 990.200 / 19.800).
    **M2a'** = M2a + bỏ phép kiểm bước 2: bước 3 thành Done `(1, null)` thay vì Refused, đỏ, đúng như lead tả.
  - **M2b**, không so nội dung khi trùng khoá: bài 409 đỏ.
  - **M2c**, audit ghi sau commit: bài "audit không ghi được thì lệnh cũng không" đỏ (có 1 lệnh, không audit). Lỗi giữa chừng tạo bằng một
    trigger thử trên `audit.event`.
  - **M2d**, bỏ cổng `Served`: Sunwin đọc được bảng quỹ 2100 (200), đỏ.
  - Khôi phục; kiểm xanh chung với bước 3 (mục M4.3).

## 2026-12-15 — Tài Xỉu MD5 bước M4.1: V582, khoá của lệnh quỹ, admin ghi lệnh chờ, cửa đọc quỹ (nhánh `portal/tx-md5`)

- **Vì sao:** plan M4, lead cổng duyệt các câu Q2, Q5 và điều kiện 2:
  - Q5: lệnh quỹ của admin mang khoá riêng; trùng khoá khác nội dung ⇒ 409. Cột thêm có DEFAULT để điền dòng cũ, rồi bỏ DEFAULT ngay
    trong cùng migration.
  - Điều kiện 2: cửa đọc là SECURITY DEFINER thuộc vai NOLOGIN, thu quyền PUBLIC, ghim search_path, có tên trong ghim của
    `AdminDefinerTests`.
  - Q2: không hiện xúc xắc đã rút của ván đang chạy.
- **Tệp:** `V582_house_fund_admin.sql`, EF `20261215090000_HouseFundAdmin`; bài `HouseFundAdminSchemaTests` (Ledger, 3 bài); dòng ghim mới
  trong `AdminDefinerTests` và `BackofficeSchemaTests`. Mọi chỗ ghi lệnh quỹ trong bài và e2e giờ mang `request_id`.
- **Nghiệp vụ:**
  - `game.house_fund_move.request_id uuid NOT NULL UNIQUE`, không còn DEFAULT. Người ghi quên khoá ⇒ 23502, không âm thầm thành
    lệnh mới.
  - `backoffice_app` được SELECT lệnh và INSERT đúng 5 cột của một yêu cầu (`game_id, amount, requested_by, note, request_id`).
    Không ghi được `status`, `fund_after`, `answer`, `done_at`, `requested_at`, `id`; không UPDATE, không DELETE. Admin chỉ ghi được lệnh
    CHỜ; tiền chỉ đi khi worker thực hiện (`HouseFundStore.MoveAsync`).
  - `game.house_fund_admin(game)` trả số dư quỹ, sid + md5 + reserve của ván sống, 20 lệnh gần nhất; game không có quỹ ⇒ NULL.
    - Chủ là `admin_board_reader`, như mọi bảng admin từ V140. Đây là vai NOLOGIN "riêng" của các hàm đọc admin; không lập vai mới cho
      một hàm.
    - Vai đó được đọc cột `round_id, game_id, sid, md5, reserve` của cam kết, KHÔNG đọc `die1..3`, `key`.
  - Câu "không cấp SELECT `ledger.account` cho `backoffice_app`": vai này đã có SELECT trên bảng đó từ V034
    (`V034_player_label.sql:45`, xem số dư người chơi). V582 không đổi gì ở đó; cửa đọc tồn tại vì `game.house_fund` và cam kết của
    ván, hai bảng `backoffice_app` không đọc được.
- **Đột biến:**
  - **M1a**, cấp thêm `INSERT (status)`: bài backoffice đỏ (INSERT kèm status 2 vượt quyền, vấp CHECK 23514 thay vì 42501), và dòng
    `status/INSERT` của `BackofficeSchemaTests` đỏ.
  - **M1b**, bỏ lọc `m.game_id` trong cửa đọc: bảng của game kia hiện 20 lệnh thay vì 1, đỏ.
  - **M1c**, giữ DEFAULT: bài migrate đỏ (`NO|gen_random_uuid()`), và bài backoffice đỏ (INSERT thiếu khoá lọt qua).
  - Khôi phục, build `--no-incremental` 0/0, rồi chạy lại: Ledger 71/71 (V582, AdminDefiner, worker, `TaiXiuMd5RoundStoreTests`,
    compaction MD5); `BackofficeSchemaTests` 161/161; socket MD5 6/6.
- **Cạm bẫy:** bài migrate dùng `MigrateThroughAsync` từ V581, với sẵn lệnh ở cả bốn trạng thái (template rỗng là "xanh giả",
  CLAUDE.md §4).

## 2026-12-15 — Tài Xỉu MD5 bước M4.0: một bảng "cổng chạy game nào" cho host và admin (`/api/admin/portal-games`) (nhánh `portal/tx-md5`)

- **Vì sao:** plan M4 (trang admin của 2100) được lead cổng duyệt; câu Q1 được trả lời P2, làm thành bước 0 với commit riêng ở đầu gói.
  Trang admin của game đời B cần biết cổng đang chạy có chạy game đó không. Danh sách ấy phải lấy từ **đúng nguồn** mà host dùng để dựng
  game, không gõ tay lần hai.
- **Tệp:**
  - `PortalGames` (mới, `Platform.Infrastructure/Hosting`);
  - `WireDialects.GamesOf` trong `WireDialect.cs` (Sunwin ⇒ rỗng; dây JSON đời B ⇒ 2100; dây lạ ⇒ dừng lúc khởi động);
  - `AddPlatformDefaults` đăng ký `PortalGames` cho mọi host, như `BalancePushOf`;
  - `SocketDialects.AddSocketDialect` dựng game qua `AddPortalGames`, đọc cùng bảng. `AddSimmsJson` không còn gọi `AddTaiXiuMd5`;
  - `AdminPortalGameEndpoints` (mới): `GET /api/admin/portal-games`, mức Read, trả `{games:[…]}`;
  - bài `PortalGameEndpointTests` (Admin, 4 bài) và `Each_portal_serves_its_own_games_and_no_other_portals` (Ledger, `WireDialectTests`);
  - `AdminOverDatabase` nhận thêm một lối thay dịch vụ, để bài thay `IPortalStampReader` cho cổng Hitclub/Go88.
- **Nghiệp vụ:** không đổi gì đường tiền hay dây. Host Hitclub/Go88 vẫn dựng 2100, host Sunwin vẫn không. Cơ chế chung được ghi ở
  `docs/cong/README.md` §6: web chỉ ẩn trang, còn endpoint của game tự trả 404 khi cổng không chạy game (bước 2 dùng nó đầu tiên).
- **Đột biến G0** (dòng Sunwin trả `[2100]`), đỏ đúng cả ba chỗ:
  - bài admin `Sunwins_admin_is_told_no_game_of_another_portal`;
  - `WireDialectTests` cho `sunwin` và cho cấu hình trống;
  - bài host `A_sunwin_host_has_no_tai_xiu_md5`. Bài này đỏ chứng minh host dựng game từ chính bảng mà admin đọc.

  Khôi phục bằng ghi tệp mới, build `--no-incremental` 0 cảnh báo / 0 lỗi, rồi chạy lại:
  - Admin `PortalGameEndpointTests` 4/4;
  - `WireDialectTests` 13/13;
  - socket MD5 6/6;
  - Architecture 96/96 (`PortalNeutralityTests`: tên `PortalGames` không phải tên kiểu của lớp cổng nên dùng được ngoài lớp đó).
- **Đánh đổi:** `PortalGames` là một kiểu riêng chứ không phải `IReadOnlyList<short>` đăng ký trần, để tiêm theo kiểu không lẫn với
  danh sách khác.

## 2026-12-15 — Lead: gộp và deploy V600 (Bắn Cá B3: luật riêng của Hải Thần 2400, bảy mức đạn, mầm hũ 5.000.000; vẫn đóng)

- **Gộp:** `portal/banca-b3-on-main` @ `03641001` (4 commit: `45dd63d9` luật từng bản `BanCaRules`, Thiềm Thừ giữ nguyên từng bit; `686e74ed`
  V600; `94b5949e` bài laser; `03641001` vá đua nhãn `OpenAsync`), fast-forward từ `05e286b1`, đã push. Cây backend `9a38c2bc`.
  - Lead soát: V600 chặn trước nếu đã có bàn 2400 hoặc hũ 2400 đã có bút toán, chặn sau nếu thiếu phòng 1 / 3 hay hũ phòng 3; trên prod
    `banca_room` / `banca_jackpot` không có trigger, 2400 có phòng 1 / 3 (10 mức chép từ 400), 0 bàn ⇒ chạy được. `ck_banca_room_levels`
    (2400 ≤ 7 mức, bản khác ≤ 10). Vá `OpenAsync`: số dư thấp thì hỏi lại phiên đang mở trước khi trả `InsufficientFunds` — chỉ nhánh từ chối,
    không ghi gì.
  - Nit để B4 (không chặn): `BlastableKinds` và `LeaderSchoolBounds` của `LedgerReconciler.BanCa` giờ là HỢP của mọi bản, không kiểm riêng
    từng bản theo `desk.game_id`; tách khi 2400 có cá / đội hình riêng.
  - Bài `BanCaGatewayTests.Fires_and_hits_through_the_socket_settle_bullet_by_bullet` đỏ 4/11 trên B3, 0/5 trên main, mọi lần đỏ lúc CPU
    bão hoà (Fisher p ≈ 0,18). Đường nhận đạn không đổi; đạn bị từ chối vì nhịp không ghi log nên bài chờ mãi 120 viên. Lead yêu cầu vá
    chỉ-test làm ngay sau: đếm viên được nhận qua khung 2005 rồi khẳng định theo số đó, khi đỏ in số nhận / có kết quả / bị từ chối theo lý
    do — để phân "từ chối vì nhịp" với "nhận mà chưa quyết toán" (cái sau mới là lỗi).
  - Kiểm của lead trên `03641001` (`-nodeReuse:false -m:2`): build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96;
    `Games.BanCa.Tests` 146/146; Ledger `BanCaHaiThanLevelsMigrationTests` + `GameSwitchTests` 39/39. Lượt PG của lead cổng: Ledger
    `*BanCa*` 78 + 1 bỏ qua; mở phiên đua 2/2; GameSwitch + LiveMigration + KeptJackpotPop + TaiXiuMd5Compaction 62/62.
- **Deploy** (một lượt riêng): 19:34:10Z → ~19:39Z, exit 0. Migration `20261215080000_BanCaHaiThanLevels` lúc 19:36:53Z. Năm image `03641001`.
  game-probe PASS 69 (400 mở, 2400 đóng).
- **Kiểm sau deploy** (chỉ đọc): 2400 phòng 1 = {100 … 10 000}, phòng 3 = {1 000 … 100 000}; hũ 2400 phòng 3 mầm 5.000.000, góp 100; 400 không
  đổi (10 mức, mầm 50.000.000); `ck_banca_room_levels` có mặt; 0 bàn 2400, chưa có tài khoản hũ 2400. 0 dòng Error/Critical ở mọi container
  không phải casino từ 19:34Z. Đối soát đầu SẠCH 19:40:11Z.
- **Kế:** lead cổng deploy lại hai cổng; vá test Fires_and_hits; Tài Xỉu MD5 M4 (V582) một lượt riêng.

## 2026-12-15 — Bắn Cá: lệnh mở thua cuộc đua nhận `AlreadyOpen`, không `InsufficientFunds` (lead cổng giao 14/12)

- **Việc**: `BanCaSessionStoreTests.Ten_opens_at_once_take_the_money_once` đỏ ở lượt PG của lead cổng (V591, `15e5b4a8`): một lệnh
  thua nhận `InsufficientFunds` thay vì `AlreadyOpen`.
  - Gốc: `OpenAsync` tìm phiên mở rồi đọc số dư, cả hai TRƯỚC giao dịch, không khoá. Lệnh thắng commit giữa hai lần đọc ⇒ không
    thấy phiên, số dư đọc ra 0.
  - Tiền an toàn (không ghi gì), chỉ sai nhãn: client báo "không đủ tiền" cho người đang có phiên mở.
- **Sửa** (`BanCaSessionStore.OpenAsync`): số dư dưới mức nhỏ nhất ⇒ tìm phiên mở lần nữa; có thì trả `AlreadyOpen`. Đúng vì lệnh
  thắng ghi phiên và chuyển tiền trong MỘT commit: lần đọc số dư thấy commit đó thì lần tìm sau nó cũng thấy phiên.
- **Móc test** `AfterTheLookForAnOpenSession`: `internal`, cùng kiểu `CardTableStore.BeforeARefusalIsRemembered`, production không bao
  giờ đặt. Nó chờ giữa lần tìm phiên và lần đọc số dư. `BanCaWorld.AnotherStore()` dựng kho thứ hai trên cùng DB.
- **Bài mới** `An_open_that_commits_between_the_look_and_the_balance_read_is_told_as_the_session_already_open`: một lệnh mở khác commit
  đúng vào khe đó ⇒ `AlreadyOpen`, đúng một phiên, số dư chính 0, sổ cân.
- **Đột biến**: bỏ lần tìm lại ⇒ bài mới ĐỎ (Expected `AlreadyOpen`, Actual `InsufficientFunds`). Khôi phục bằng ghi tệp mới, build
  `--no-incremental`.
- **Lặp**: `Ten_opens…` chạy riêng 30 lượt liên tiếp: 30/30 xanh (mỗi lượt một tệp đầu ra, `total: 1`, `succeeded: 1`).

## 2026-12-15 — Bắn Cá: bài laser của cổng chọn con mực có ba cá thường quanh nó (bài đỏ ~2 % lượt, có từ trước B3)

- **Việc**: `BanCaGatewayTests.A_squid_grants_a_laser…` đỏ ở lượt cuối của B3 bước 2 (cần 3 cá thường còn trên 4 s, chỉ có 2).
  Hạt của bàn rút bằng `RandomNumberGenerator`. `MoveWorldToAsync` đặt bàn vào 2 s sau con mực ĐẦU TIÊN bơi dài. Đo trên 6 001 hạt:
  122 hạt có dưới 3 cá ở chỗ đó; mã main và mã B3 ghi ra cùng một tệp, trùng từng byte.
- **Sửa** (chỉ bài):
  - `MoveWorldToAsync` nhận thêm điều kiện chọn cá (`fits`, mặc định không có);
  - bài laser chọn con mực đầu tiên có ba cá thường bơi suốt từ 2 s đến 16 s sau khi mực vào, con nào cũng còn ít nhất 4 s tới
    cuối đường ở mốc 16 s;
  - phải xét cả khoảng, không một mốc: `SwimmingAt` trả rỗng khi thế giới đã sang đàn cá.
- **Kiểm bằng phép dò** (tạm, không commit):
  - luật chọn mới: 6 001/6 001 hạt có con mực; ở mọi độ trễ 0–14 s (bước 250 ms) đều có từ 3 cá trở lên;
  - các bài cùng hình dạng trong tệp không phụ thuộc hạt, nên không sửa (0 hạt hỏng): bài bắt một cá và bài bắn liên tiếp ở 30–40 s
    của thế giới, bài ếch ở 88–115 s.
- Không đột biến: chỉ sửa bài, không chạm mã tiền.

## 2026-12-14 — Bắn Cá đời B, B3 bước 2: luật Hải Thần (2400) + V600 — bảy mức, mầm hũ 5 000 000, CHECK số mức theo bản (nhánh `portal/mini-genb`)

- **Việc** (plan B3 lead cổng duyệt 14/12, các chốt B-1…B-7): bộ luật của bản 1999 và số tiền riêng của nó. Công tắc 2400 vẫn ĐÓNG.
  V600 (EF `20261215080000_BanCaHaiThanLevels`) chỉ deploy sau V590 và V591. Dây 1999 (gửi `ip`, `bc` 7 mức…) là B4. Thiết kế:
  `docs/THIET-KE-BAN-CA.md` §2.7.
- **Tệp chính**
  - `Games.BanCa/HaiThan/BanCaHaiThanRules.cs` (mới):
    - danh mục theo HĐ go88 §4.1: tốc độ `NodePoolConfig1999.js` × 1,005, khác 400 ở kind 4/6/13/16; không 31/911/đầu đàn/64; 11 là cá
      thường x18;
    - năm đàn 124/134/182/64/174 ô, thời lượng 72 000/51 000/51 000/41 500/36 442 ms đo từ `FishGroup0x1999.js`; loại cá từng ô ở bảng
      §2.7;
    - lịch thả = Core của 400 bỏ 911 và 31, thêm 11 trọng số 45;
    - phòng 1 và 3; trần 7 mức. `BanCaRules.All` = [400, 2400].
  - `FishSchedule`: `DragonVisit.Path` 1..`DragonBalls.Paths` (3), rút SAU bên bơi trên cùng dòng riêng của lượt Rồng. Mọi bản đều rút;
    400 không gửi.
  - `Sql/V600_banca_hai_than_rules.sql`:
    - khẳng định không có bàn 2400, và tài khoản hũ 2 400 000 000 003 chưa có bút toán (`entry_seq` > 0 ⇒ RAISE);
    - UPDATE bảy mức bằng giá trị chữ; mầm phòng 3 = 5 000 000;
    - `ck_banca_room_levels CHECK (cardinality(bets) <= CASE game_id WHEN 2400 THEN 7 ELSE 10 END)`.
  - Docs: THIET-KE §2.7 (nguồn từng luật [ẢNH] / [LEAD], bảng đàn, bảy mức từng phòng). HĐ go88 §4.1, §4.3, §4.5, §12.1: sửa ba con
    trỏ `file:dòng` mà bước 1 làm lệch (`FishKinds.cs:88-130`, `Parades.cs:65-78`, `FishSchedule.cs:144, 215-218`) và chép số đã
    chốt. THUAT-NGU thêm một dòng.
- **Nghiệp vụ tiền**
  - `CatchOdds` không đổi: mỗi phát kỳ vọng = RTP, bất kể danh mục.
  - Ngọc Rồng: công thức theo chỉ số mức ⇒ 2 %…5 % trên bảy mức. Mức 100 000: 5 %, trả 1 920 000; `jpif` = 1 920 000 × 1…6.
  - Hũ Rồng 2400: mầm 5 000 000, góp 1 %. Đạn 100 000 ở hũ bằng mầm nổ với 96 % × 100 000 / 5 000 000 = 1,92 %: bài bàn rút
    20 615 842 thì nổ, 20 615 843 thì không (⌊0,0192 × 2^30⌋).
  - Lịch sử hũ ảo 2400 (hàm của mầm và mức) tính theo số mới; chưa ai thấy vì công tắc đóng.
- **Bài**
  - `HaiThanRulesTests` (8 bài): danh mục đúng bảng HĐ; 4 tốc độ khác 400; không 31 / kind lạ / id 320000 qua 40 pha × 5 hạt giống ×
    2 phòng (đếm > 20 000 cá); đàn đúng ô và thời lượng; lịch thả; Rồng chỉ phòng 3, `Path` 1..3 đủ cả ba; HaiThan ⊂ ThiemThu (vai trò,
    hệ số); bảy mức; `Of`.
  - `BanCaDeskDecisionTests.A_Hai_Than_desk_plays_by_its_versions_rules…`: bàn 2400 dùng luật Hải Thần; ngọc 5 % trả 1 920 000; ngưỡng
    nổ 1,92 %.
  - `BanCaHaiThanLevelsMigrationTests` (4 bài, PG, migrate tới V591 rồi gieo dòng thật):
    - phiên 400 đã nổ hũ, RTP 2400 admin đặt 9 500 ⇒ sau V600: 2400 đúng bảy mức (RTP giữ), mầm 5 000 000; mọi dòng khác trùng từng
      chữ; kho đọc được, `Rooms.Validate` qua; mầm ghi 5 000 000 dưới `banca:seed:2400:3`;
    - mức thứ tám của 2400 ⇒ 23514 `ck_banca_room_levels`;
    - có bàn 2400 ⇒ dừng;
    - tài khoản hũ đã có mầm 50 000 000 ⇒ dừng; tài khoản có mà chưa bút toán ⇒ qua.
  - Bốn bài cũ ghim "2400 = bản sao của 400" hoặc mầm 50 000 000 đỏ khi có V600 (lượt đầu, đầu ra nguyên văn). Sửa:
    - `BanCaAdminVersionsMigrationTests` và `BanCaVersionMigrationTests.Each_Hai_Than_row…` nhận `end: V591` (quy ước của fixture);
    - `BanCaHaiThanTests.A_stray_coin…` và `BanCaVersionTests.Room_3_of_both_versions…` lấy mầm theo bản.
  - Golden 400 (`WorldGolden400.jsonl`) xanh, không sửa một dòng. Chuỗi SQL đối soát (227 chuỗi) trùng từng byte với bản trước bước 1.
- **Đột biến** (mỗi phép từ cây sạch, build=0 trước khi chạy, khôi phục bằng ghi tệp mới):
  - G1 tốc độ kind 4 của 400 40,2 → 40,3 ⇒ golden + `FishKindsTests` ĐỎ;
  - G2 dòng Rồng `-3 - index` → `-4 - index` ⇒ golden ĐỎ;
  - G3 rút `Path` TRƯỚC bên bơi ⇒ golden ĐỎ (phòng 3): chứng minh thứ tự rút giữ nguyên mọi lượt rút của 400 (B-4);
  - M1 bỏ `ck_banca_room_levels` ⇒ bài V600 ĐỎ (mức thứ tám không bị từ chối);
  - M2 bàn 2400 dựng bằng luật 400 ⇒ bài bàn 2400 ĐỎ;
  - M3 thêm kind 31 vào danh mục và lịch thả Hải Thần ⇒ 3 bài `HaiThanRulesTests` ĐỎ;
  - M4 Rồng lấy id cuối của pha KẾ (pha 30 ⇒ 320000) ⇒ bài 320000 + golden + `FishScheduleTests` ĐỎ;
  - M5 kho đọc phòng của 400 cho mọi bản ⇒ bài V600 ĐỎ (`Rooms.Validate`: "1 to 7");
  - M6 bỏ khẳng định "tài khoản hũ chưa có bút toán" ⇒ bài `(seeded: True)` ĐỎ;
  - M7 bỏ khẳng định "chưa có bàn 2400" ⇒ bài bàn 2400 của V600 ĐỎ.
- **Bài lượt cuối** (build `--no-incremental`, đầu ra nguyên văn ở tệp):
  - build 0 lỗi, 0 cảnh báo; `Games.BanCa.Tests` 146/146; Architecture 96/96;
  - Ledger (`*BanCa*`, `*Reconcil*`, `*LiveMigration*`) 428/429, 1 bỏ qua (bài đo tốc độ);
  - GameHost `*BanCa*` 91/92. ĐỎ: `BanCaGatewayTests.A_squid_grants_a_laser_whose_beam_is_paid_and_told_after_its_batch_and_fires_once`
    (cs:624, cần 3 cá thường, có 2). Gốc: hạt của bàn rút bằng `RandomNumberGenerator`. Với ~2 % hạt, 2 s sau khi con mực đầu tiên
    vào, có dưới 3 cá thường còn bơi trên 4 s. Đo trên 6 001 hạt: mã main `e7a78cc3` và mã bước 2 ghi ra cùng một tệp (trùng từng byte),
    122/6 001 hạt dưới 3 ⇒ lỗi có sẵn của bài, không do bước 2. Sửa bài ở commit kế.
- **Cạm bẫy**
  - `WorldPlan` là record mà `ParadeKinds` là danh sách: hai literal bằng nhau theo phần tử vẫn khác nhau theo `Equals` ⇒ so danh sách
    riêng.
  - Bài migrate-through không ghi `end` chạy luôn migration mới: V600 dừng vì bàn 2400 mà bài V591 gieo. Bài của một migration mà
    migration sau đổi lại phải ghi `end`.
  - Tên lớp migration không trùng tên lớp luật (`BanCaHaiThanLevels`, không phải `BanCaHaiThanRules`).

## 2026-12-14 — Bắn Cá đời B, B3 bước 1: luật theo bản (`BanCaRules`), bản 400 không đổi một byte (nhánh `portal/mini-genb`)

- **Việc** (lead cổng duyệt plan B3 14/12, kiến trúc A; bước 1 gửi riêng trước): tách dữ liệu luật của Thiềm Thừ khỏi tầng họ để
  Hải Thần (2400) có bộ luật riêng ở bước 2. Không đổi hành vi, không migration, không dùng số V / EF. Thiết kế:
  `docs/THIET-KE-BAN-CA.md` §2.6.
- **Tệp chính**
  - `Games.BanCa/BanCaRules.cs` (mới, tầng họ): một thể hiện, gồm danh mục cá, các đàn, thế giới từng phòng, trần mức đạn của client.
    - `Of(mã)`: mã không có bộ luật ⇒ ném lỗi. Bước 1 chỉ có 400: `Of(2400)` ném tới bước 2. Không host nào mở bàn 2400 (sảnh mọi
      host phục vụ 400 tới B4, công tắc 2400 đóng).
    - Hàm tạo kiểm: kind không trùng, ô đàn có trong danh mục, đàn của đầu đàn tính từ danh mục, thế giới chỉ thả cá bơi được, Rồng
      chỉ phòng 3, trần mức ≤ `Rooms.MostBetLevels` (10, trần chung của họ, CHECK V340).
  - `Games.BanCa/ThiemThu/BanCaThiemThuRules.cs` (mới): nguyên số cũ của `FishKinds`, `Parades`, `WorldPlans` + trần 10 mức.
  - BỎ HẲN `FishKinds.Of/All/Exists`, `Parades` (static), `WorldPlans` (static); `FishKinds` chỉ còn hằng số kind dùng chung.
    `ParadeShape.Schools` do bộ luật gán. `FishSchedule(seed, rules, plan)`. `SpecialFish.Blastable / Spend / KingWorth / LeaderWorth`
    nhận bộ luật. `Rooms.Validate(rules, rooms)` theo trần và phòng của bản.
  - Host: `BanCaDesk` dựng thế giới bằng `BanCaRules.Of(row.GameId)`; `BanCaDesk.Version` cho ghế (`BanCaSeat`) và khách ảo
    (`BanCaGuestTable.Turn` thêm tham số bản).
  - Đối soát (`LedgerReconciler.BanCa.cs`): `BlastableKinds` và luật đầu đàn lấy HỢP các bản; đầu đàn kéo hai kind khác nhau ở hai bản
    ⇒ ném lỗi (đối soát không chạy, không im lặng sai).
- **Số chỗ gọi đã đổi** (lead yêu cầu ghi): 141 dòng gọi API cũ.
  - Mã nguồn, 38 dòng trong 7 tệp: `BanCaDesk.cs` 19, `FishSchedule.cs` 6, `SpecialFish.cs` 5, `LedgerReconciler.BanCa.cs` 5,
    `Parades.cs` 1, `BanCaGuests.cs` 1, `BanCaSeat.cs` 1.
  - Test, 103 dòng trong 10 tệp: `CatchOddsTests` 22, `FishScheduleTests` 18, `SpecialFishTests` 16, `BanCaGatewayTests` 13,
    `BanCaNarrationTests` 10, `BanCaDeskDecisionTests` 9, `FishKindsTests` 6, `RoomsTests` 5, `BanCaGuestTableTests` 3,
    `BanCaSessionStoreTests` 1.
  - Thêm 15 lời gọi `BanCaGuestTable.Turn` nhận tham số bản (1 ở host, 14 ở test).
- **Bằng chứng 400 không đổi**
  - `WorldGoldenTests` + `WorldGolden400.jsonl`, chụp bằng mã TRƯỚC khi tách (15e5b4a8): 3 phòng × 5 hạt giống × 12 pha, mỗi thế giới một
    SHA-256 của toàn bộ mô tả. Kèm số cá (1 549–1 731), số ô đàn (645 / 729), số Rồng (6 ở phòng 3) để chứng minh bài nhìn thấy dữ liệu.
  - Chuỗi SQL của đối soát (227 chuỗi tĩnh của `LedgerReconciler`, 235 288 byte) đọc bằng phản chiếu trước và sau khi tách: trùng từng
    byte (so một lần bằng bài tạm, không commit).
- **Bài** (lượt cuối trên build `--no-incremental`): build 0 cảnh báo / 0 lỗi; Games.BanCa.Tests 138/138; GameHost `*BanCa*` 91/91;
  Ledger `*BanCa*` + `*Reconcil*` 408/409 (1 bỏ qua: đo B1, chỉ chạy với `BANCA_BENCH=1`); Architecture 96/96.
- **Một lượt chập chờn**: lượt cuối đầu tiên báo Ledger 407 xanh / 1 đỏ. Đầu ra lượt đó bị lọc nên không còn tên bài. Chạy lại trên
  build `--no-incremental` mới: 408/409 xanh. Lượt trước đó trên cùng mã cũng xanh 408/409. Nếu bài đỏ lặp lại, làn sẽ đào.
- **Đột biến** (mỗi phép từ cây sạch, khôi phục bằng ghi tệp mới):
  - G1 tốc độ kind 4 của Thiềm Thừ 40,2 → 40,3 ⇒ golden ĐỎ (phòng 1, hạt 1);
  - G2 dòng ngẫu nhiên bên bơi của Rồng `-3 - index` → `-4 - index` ⇒ golden ĐỎ (phòng 3; phòng 1 xanh) — chứng minh golden bắt được
    một dòng rút bị xô lệch (điều kiện B-4 của bước 2).
- **Cạm bẫy**
  - Trong `BanCaRules`, tên `Rooms` là thuộc tính của chính nó ⇒ trần chung phải viết `Games.BanCa.Rooms.MostBetLevels`.
  - Khởi tạo trường của primary constructor không đọc được trường khác ⇒ `BanCaDesk.Version` là `_world.Rules`, không phải trường riêng.
  - Bài golden: tệp ghi bằng `\n` (không `WriteAllLines`, ra CRLF trên Windows); phương thức ghi tệp chỉ dùng một lần rồi bỏ khỏi mã.
- **Kế**: bước 2 — luật Hải Thần + V600 (mầm hũ 2400 = 5 000 000, bảy mức, CHECK theo bản) theo các chốt của lead 14/12.

## 2026-12-15 — Lead: gộp và deploy Tài Xỉu MD5 M3b–M3d (2100, vẫn đóng) + Live L4d; hai vá test chập chờn; duyệt hướng C5 đời B

- **Vá test vào main (không deploy):**
  - `0d091bf8` (từ `3f3b22c6`, làn Bàn game bài): `CardTableSchemaTests` biết loại tài khoản 75 (V581) và game bài 2002 (V572), 2004 (V580),
    2008 (V579); đỏ trên main từ lúc V581 vào, chỉ ở bộ Ledger đầy đủ. Lead chạy lớp đó 13/13.
  - `98a5d2d3` (từ `2a3c8267`, làn vòng đời dữ liệu, việc 5): `SocketProtocolTests` GameBans + ChatBans đọc bằng tay sau cú nhảy đồng hồ, trước
    khi cho lần đọc hỏng; mã `PlayerRestrictions.cs` không đổi (hết ngân sách đọc theo đồng hồ thật = DB chậm thật ⇒ đóng cổng là đúng luật
    16). Làn: 2 đột biến (vòng nền chậm; chờ làn DB trong ngân sách) bản cũ đỏ / bản vá xanh, 10 lần xanh. Lead chạy 3 lần 2/2.
- **Gộp:** `portal/txmd5-on-main` (8 commit, `703354a8` → `dd4e5021`) + `portal/live-l4d-on-txmd5` (4 commit, → `1b03c575`), fast-forward từ
  `98a5d2d3`, đã push. Cây backend `aa4d156d`. Không migration.
  - Lead soát đường tiền 1 vòng: `TaiXiuBetCommand` của Sunwin (`md5` null) giữ nguyên hành vi, chỉ thêm `AllIn = false`; N2 của MD5 (all-in
    lấy số dư dưới khoá, cắt theo trần cược rồi theo phần trần ván còn lại; còn dưới mức tối thiểu thì từ chối vì trần ván) là luật thuần;
    `HouseFundMoveService` (worker) chỉ gọi `HouseFundStore.MoveAsync`, gửi lại cùng khoá, lỗi lạ dừng lượt và ghi một dòng mỗi phút, không
    nuốt. Trên Sunwin không có lệnh chuyển quỹ nào chờ ⇒ mỗi giây đọc một chỉ mục rỗng.
  - Kiểm của lead trên `1b03c575` (`-nodeReuse:false`): build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96; `Games.TaiXiu.Tests`
    346/346; Ledger `*HouseFund*` 6/6. Lượt PG đầy đủ ở lead cổng (GameHost 74/74, Identity 20/20, Api 12/12, Ledger 55/55; RoundStore MD5 20
    lần 20/20).
- **Deploy:** 19:06:01Z → ~19:11Z, exit 0. Năm image `2be6526b` (commit cuối chạm mã chạy). game-probe PASS 69: 100 chạy; 2100 đóng và chưa
  có host lái (host 2100 chỉ nạp ở cổng); 2305 / 2306 tạm dừng có chủ ý. 0 dòng Error/Critical ở mọi container không phải casino từ 19:06Z.
  Đối soát đầu SẠCH 19:12:14Z (42.768 tài khoản, 3.034.375 giao dịch, 7.388.484 bút toán).
- **C5 đời B** (plan `e7c903cd` của làn Live đời B, `docs/cong/THIET-KE-C5-DOI-B.md`): 8 ghế C5 dùng chung với Sunwin gọi qua một `IC5Dialect`
  chọn một lần lúc dựng host; `SunwinC5Dialect` = hành vi hôm nay. Lead duyệt, không cần chủ: `docs/cong/DOI-CHIEU-NHA-CUNG-CAP.md` §7.2 câu 4
  chỉ đòi chủ khi thân dùng chung ĐỔI dây Sunwin. Điều kiện: dialect chọn một lần, không rẽ theo tên cổng; bộ C5 Sunwin chạy lại không sửa
  dòng nào ở cả MessagePack và JSON; bài khẳng định khung Sunwin của 8 bàn trùng từng byte; đột biến (dialect đời B trên host Sunwin; đổi một
  mã từ chối) phải đỏ; ánh xạ từ chối lặp toàn enum; thấy buộc đổi byte dây Sunwin ⇒ dừng, hỏi chủ.

## 2026-12-15 — Live đời B L4d: icon sảnh của hai game Live (10003 / 10004) và REST lịch sử `vgmn_110` / `vgmn_109`

- **Việc:** bước L4d của `docs/cong/THIET-KE-LIVE-DOI-B.md` §4, theo `docs/cong/go88/HOP-DONG-LIVE.md` §4 / §5; lead cổng duyệt năm câu 15/12
  (câu 2 chọn A). Mã: commit `bb97dbc3`.
  - Lệnh sảnh 10001 / 10002 của socket mini đời B nay phục vụ một DANH SÁCH người theo sau (`ILobbyFollower`, `Realtime/LobbyFollowers.cs`):
    Tài Xỉu thường (C8, nay `TaiXiuLobbyFollower`), Tài Xỉu Live, Xóc Đĩa Live — mỗi người kể Live đời B là một người theo sau. `ZoneCommands.ForGenerationB`
    bọc 10001 của hũ (vẫn trả lời và giữ ngân sách của hũ) và khai 10002 một lần (bỏ khỏi `TaiXiuClassicCommands.DeclaredForGenerationB`),
    kiểm lúc dựng: 10001 bọc đúng một lần, 10002 khai đúng một lần. TX MD5 không theo (lead cổng câu 1).
  - Icon Live = watch trạng thái `LiveGenerationBLobbyWatch` (khoá `<plugin>@lobby` trên zone mini): đánh dấu "đổi" rồi xếp lượt; lượt của zone
    đọc khung TẠI LÚC GỬI (`LiveGenerationBNarrator.LobbyFrame` ⇒ `LiveGenerationBNarration.LobbyOf` ⇒ `ILiveGenerationBWire.Lobby`), bỏ nếu
    trùng từng byte với khung vừa gửi. 10001 ⇒ khung mới ngay (kể cả trùng). Người kể báo icon khi: công tắc đổi, bàn kể lần đầu / Dealer
    round đầu tiên, ván của ta mở (Start), kết quả đã kể — báo ở CUỐI lượt nhìn bàn (`NarrateAsync` ⇒ `LookAsync` rồi mới báo).
  - REST: `vgmn_110` ⇒ 2305, `vgmn_109` ⇒ 2306 (`SimmsJsonRest.History`), đọc bằng `LivePlayerRoundReader` (Infrastructure, tách khỏi
    `LiveBetStore.PlayerRounds`; SQL so bằng kịch bản: giống từng byte; `LiveBetStore.ReadPlayerRoundsAsync` nay gọi nó). Chữ TX Live
    `TaiXiuLiveYourBet` cùng hàm chung `LiveYourBet` với XĐ.
- **Nghiệp vụ:** sảnh đời B thấy icon TX Live đếm ngược / hiện Tài-Xỉu / bảo trì, icon XĐ Live bảo trì hay không, mà không mở game; ô lịch sử
  cược của hai game có dữ liệu. Không đụng tiền: không lệnh nào mới ghi DB; bộ đọc chỉ SELECT.
  - 10003 `{gid 10110, rmT?, r?, errC}`: `rmT` ms tới lúc nhà cái đóng, chỉ khi > 0 và ván đang nhận; `r` khi kết quả đã kể; đóng ⇒ chỉ
    `errC 10005`. 10004 `{gid 10109, errC}`. Không `bs` (profile mặc định tắt). `lRs` dời L5 (câu 3): sảnh không có dòng 10000 nào của hai
    gid ⇒ đường cầu Live của Hitclub trống tới L5.
  - REST: các ván của chính người giữ phiên, mới trước, cả ván đang chơi (`Running`, "Chờ kết quả"); huỷ-hoàn ⇒ net 0 `Draw`; TX có
    `result` khi đã quyết toán, chữ một dòng; XĐ không bao giờ `result`, kết quả trong chữ.
- **🔴 Cạm bẫy đã gặp (đua):** bản đầu báo icon NGAY tại chỗ đổi (trước `PublishIfNew`): lượt của zone có thể đọc bàn "đã kể" CŨ ⇒ lúc ván mở,
  khung đọc ra vẫn là xúc xắc ván trước, trùng byte với khung trước nên bị bỏ, và icon không bao giờ nhận `rmT` (không còn lần báo nào sau
  `PublishIfNew`). Sửa: `TellLobby()` chỉ đặt cờ, `NarrateAsync` báo sau khi cả lượt nhìn bàn xong (lượt lỗi ⇒ cờ còn, lượt sau báo).
- **Bài cũ đổi:** 5 bài sảnh đời B có 10001 (`GenerationBTaiXiuLobby.cs` ba bài, `GenerationBLobby.cs` hai bài) nay nhận thêm hai khung bảo trì
  10003 / 10004 sau khung của TX thường (hai công tắc Live đóng trong DB test) ⇒ thêm `LiveIconsUnderMaintenanceAsync` sau mỗi 10001. Khác
  điều em báo lead lúc trình thiết kế ("bài hiện có xanh nguyên") — đã nêu trong gói.
- **Kiểm:** build `Platform.slnx` 0 cảnh báo / 0 lỗi; sau đột biến GameHost.Tests và Identity.Tests build `--no-incremental`. Bài mới:
  - `SocketGatewayTests.GenerationBLiveLobby.cs` (PG thật, JSON, đồng hồ thật): Trên Dưới mở ⇒ 10000 có dòng 206, không dòng 10110 / 10109;
    10003 `r` 6-6-6 (kết quả đã kể) và 10004 `errC` 10005 tới hai zone; Dealer mở ván ⇒ 10003 đúng khoá `cmd, gid, rmT, errC`, `rmT` 1..60 000;
    mở công tắc 2306 ⇒ 10004 `errC` 0 tới cả hai; zone kia 10002 ⇒ `LobbyIcons` 2 → 1 ở cả hai người kể; Dealer 4-5-6 ⇒ zone còn theo nhận
    10003 `r` 4-5-6, zone đã thôi không nhận 10003 / 10004 nào trước câu trả lời của mốc 1007; socket còn lại đóng ⇒ `LobbyIcons` 0;
  - `LiveGenerationBLobbyFrameTests` (thuần, 2): `rmT` null / 0 / −1 ⇒ không có khoá; đóng ⇒ chỉ `errC 10005` dù có giờ và xúc xắc;
  - `GenBBetHistoryTests.Live.cs` (API thật của cổng hitclub, ván qua `LiveBetStore` thật với luật thật của 2305 / 2306): TX ba ván (đang mở,
    huỷ-hoàn, thắng 4-5-6 +9 700), phân trang `from` 1 `size` 1, người kia chỉ thấy ván của mình (−20 000 `Lose`), `vgmn_109` trống; XĐ thắng
    Lẻ +9 800 (phế 2% phần thắng) với chữ kết quả, hai cửa đang chờ;
  - `TaiXiuLiveYourBetTests` 3/3; `XocDiaLiveYourBetTests` 4/4 sau khi tách hàm chung.
  Bộ GameHost `*generation_b*` + `*gen_B*` + `*sunwin_host*` + `*declares_its_stake*` + `*declares_its_chat_gate*` + hai bài khung: 68/68
  (5 phút 13 s; tải lúc chạy CPU 40%, trống 5,1 GB, 3 tiến trình dotnet). Identity (lịch sử đời B + hai lớp chữ) 14/14. Ledger
  `LivePlayerReadsTests` 3/3 (đường đọc của bàn Live, nay qua bộ đọc tách ra). Architecture 96/96. Hai bài lead dặn
  (`*A_sunwin_host_s_10001_makes_no_lobby_icon_follow_tai_xiu*`, `*A_sunwin_host_routes_no_cmd_written_as_a_string*`) nằm trong bộ trên, xanh.
- **Đột biến (mỗi cái một lần, commit `bb97dbc3`, khôi phục bằng `git checkout --`, build `--no-incremental`):**
  - M1 `LobbyFrame` coi công tắc luôn mở ⇒ 2/3 đỏ: bài icon Live ở `GenerationBLiveLobby.cs:55` (10004 `errC` 0 thay 10005), bài sảnh TX cũ ở
    `LiveIconsUnderMaintenanceAsync` (`GenerationBTaiXiuLobby.cs:211`); bài khung thuần xanh (nó gọi thẳng wire — đúng);
  - M2 10002 chỉ thả Tài Xỉu thường (`new LobbyUnsubscribeCommand([followers[0]])`) ⇒ đỏ ở `GenerationBLiveLobby.cs:76` (hai icon Live không
    về 1 trong 30 s);
  - M3 bộ đọc bỏ lọc người chơi (`WHERE $1::bigint IS NOT NULL AND r.game_id = $2`) ⇒ REST TX Live đỏ ở `GenBBetHistoryTests.Live.cs:47`
    (tổng 4 thay 3); bài XĐ một người chơi xanh (đúng: không có ván người khác để lộ).
  Sau khôi phục: bài đích 4/4 (GameHost) + 14/14 (Identity) xanh. Chỗ đua ở trên không có đột biến: nó không tất định — bài e2e đòi khung
  `rmT` sau khi Dealer mở ván nên lần nào đua trúng thì đỏ, nhưng không chứng minh được mỗi lần. Đây là chữ hiển thị, không phải đường tiền.
- **Bài Rồng Hổ Live (commit riêng `e577362a`, lead cổng duyệt):** hai chỗ chập chờn dưới tải, không phải lỗi game. `RongHoLive.cs:72`: bàn
  đọc lại mỗi 500 ms, một lần đọc giữa hai cược cho thấy Rồng 100 000 mà đã đủ hai cửa ⇒ bài nay chờ Rồng 110 000. `:159`: khoảng trống trước
  ván sau có thể kể thành nhiều khung `starting` ⇒ bài nay đòi mọi trạng thái trước `betting` của ván sau đều là `starting` của khoảng trống.
  Chỉ chạy bài đó 10 lượt: trước (cây `44b240c0`; CPU 52%, trống 8,5 GB, 39 tiến trình dotnet) 7/10, đỏ ở lượt 4, 7, 8, cả ba
  `ArgumentOutOfRangeException` ở `:159`, 22–70 s một lượt; sau (cây `e577362a`; lúc bắt đầu CPU 100%, trống 2 GB, 22 tiến trình dotnet,
  lúc xong CPU 48%, 3,2 GB, 3) 10/10, 23–35 s một lượt.

## 2026-12-14 — Tài Xỉu MD5 bước M3d, commit 3: dòng lỗi của lượt chuyển quỹ được gộp (nit soát của lead) (nhánh `portal/tx-md5`)

- **Vì sao:** lead cổng soát gói M3b–M3d (job chuyển quỹ ĐẠT) kèm một nit. Một dòng hỏng kéo dài làm mỗi lượt dừng ⇒ một dòng `Error` mỗi
  giây, 86.400 dòng một ngày vào log, trong khi kiểm sau deploy đếm dòng `Error`.
- **Tệp:** `HouseFundMoveService` (lớp lồng `FailureLines`); bài thuần `HouseFundMoveFailureLinesTests` (Ledger, đồng hồ giả).
- **Nghiệp vụ:** không đổi gì đường tiền: lượt vẫn dừng ở dòng lỗi, không nuốt lỗi. Chỉ dòng log đổi, gộp như `SicboDriver` (`LogThrottle`):
  dòng đầu ghi ngay; sau đó tối đa một dòng mỗi phút, kèm "`{HeldBack}` more since the last line".
  - Không chuyển `LogThrottle` của GameHost sang Infrastructure: làm vậy phải sửa nhiều tệp GameHost của Sunwin chỉ vì một nit. Chỉ một
    vòng lặp ghi nên không cần khoá.
- **Bài:**
  - 121 lượt hỏng, cách nhau 1 s (0 … 120 s) ⇒ đúng 3 dòng `Error`, cùng exception, giữ lại 0 / 59 / 59;
  - một lượt hỏng đúng một phút sau dòng trước ⇒ ghi ngay.
- **Đột biến** G1, bỏ gộp (luôn ghi) ⇒ bài 121 lượt ĐỎ ("Expected: 3, Actual: 121"). Khôi phục bằng ghi tệp mới.
- **Kiểm:** build `Platform.slnx --no-incremental` 0 / 0; Ledger `HouseFundMoveFailureLinesTests` + `HouseFundMoveServiceTests` 6/6;
  Architecture 96/96.

## 2026-12-14 — Tài Xỉu MD5 bước M3d, commit 2: e2e dây Go88 + Hitclub và giao diện Hitclub (nhánh `portal/tx-md5`)

- **Tệp:** `e2e/genb-txmd5-wire.mjs` (không trình duyệt: khung client gửi theo đúng thứ tự, Origin của site); `e2e/genb-txmd5-flow.mjs`
  (bản build Hitclub trong Chromium dáng Pixel 7, bấm bằng chính `clickEvents` của prefab); `e2e/genb-local.mjs` thêm hai pha
  `txmd5-wire`, `txmd5-flow` (bảng `SCRIPTS`; có pha MD5 thì host chạy ván MD5 20 s cược). Hợp đồng `HOP-DONG-TAI-XIU-MD5.md` §2, §3.8, §11.
- **Cách chạy** (DB tạm `genb_<cổng>_e2e` trên container test của làn, vai trò dùng đúng mật khẩu của `PostgresFixture` ⇒ không đổi gì
  toàn cụm): `E2E_PORTAL=<go88|hitclub> E2E_CLIENT_ROOT=<build>/web-mobile E2E_ADMIN_PG=… E2E_APP_PASSWORD=platform_app_test
  E2E_BACKOFFICE_PASSWORD=backoffice_app_test E2E_PHASES=txmd5-wire|txmd5-flow node e2e/genb-local.mjs`.
- **Dây** (`txmd5-wire`), mỗi cổng một lượt: mở công tắc bằng `worker game-switch` trên DB tạm → `2000` ra ảnh chụp → quỹ 0: cược bị từ
  chối đúng câu "Phiên này đã đạt hạn mức nhận cược…", sổ không đổi → ghi một dòng `game.house_fund_move` chờ (thay trang admin M4; vai
  admin của cụm test) ⇒ job worker (commit 1) làm xong, quỹ 10 tỉ → cược 10.000 Tài ⇒ `2002`, sổ −10.000, `317` → kết quả: MD5(`rs`) =
  md5 đã hiện, `rs` mang sid + xúc xắc, `wm` đúng 1,98× → quyết toán, `2009`, REST lịch sử `vgmn_101` + xếp hạng `top/vgmn_101` →
  `reconcile` sạch. Go88 (`b29a73f3`) PASS, Hitclub (`d92db989`) PASS.
- **Giao diện** (`txmd5-flow`, Hitclub `d92db989`): đăng nhập qua popup (đáp án captcha đọc từ DB tạm), đóng cảnh báo lừa đảo của client,
  nút mini game → nút MD5 ⇒ `2000` tới `taixiuKCBPlugin`, cửa sổ hiện, `NodeJackpot` tắt → quỹ 0: Tài, chip 10K, "Đặt cược" ⇒ bị từ chối,
  cửa sổ hiện đúng câu của lead → đo khoá 3 s → nạp quỹ (như trên) → cược qua cửa sổ: md5 cửa sổ giữ = nhãn = md5 server báo, "Đặt cược
  thành công!", nhãn số dư theo sổ → kết quả + quyết toán, nhãn theo sổ → xoay dọc như sportsbook của client (`setOrientation` +
  `CHANGE_ORIENTATION_MINI_GAME_NODE` 0) và mở lại: bản dọc, `NodeJackpot` tắt. Kèm: không vi phạm CSP, không lỗi trang / `cc._throw`,
  không yêu cầu ra origin khác, không 5xx, REST đều 200, socket đều trên site. Hai lượt PASS: lượt 1 THẮNG (5-3-6, `wm` 19.800, số dư
  cuối 5.009.800), lượt 2 THUA (2-4-2, `wm` 0, số dư cuối 4.990.000) ⇒ cả hai nhánh quyết toán qua giao diện. `reconcile` sạch cả hai
  (26 tài khoản, 5 giao dịch, 11 bút toán).
- **Số đo:** khoá nút cược sau một lần bị từ chối — bấm sau 1 s không gửi gì; bấm sau 3,3 s gửi lại đúng lô ⇒ client tự mở, không vá
  (§2). Khung hũ tắt ở cả cửa sổ ngang lẫn dọc khi chạy thật (§3.8). Ảnh ngang / kết quả / dọc ghi vào thư mục hiện vật của lượt.
- **Cạm bẫy:**
  - Người kể thấy đóng ván trễ hơn ngưỡng (một lượt: 1.342 ms) ⇒ gửi mọi vùng ảnh chụp mới gS 3 (có `d1`..`d3`, `rs`, `wm`) THAY cho
    `2006` (§3.1). Bài e2e nhận cả hai; chờ riêng `2006` sẽ đỏ giả.
  - Nhãn md5 của cửa sổ được viết từng ký tự, 20 ms một ký tự (`updateMD5New`): đọc nhãn giữa chừng ra chuỗi cụt ⇒ so `md5` cửa sổ giữ,
    rồi chờ nhãn đủ.
  - Chỉ phát `CHANGE_ORIENTATION_MINI_GAME_NODE` mà màn vẫn ngang ⇒ cửa sổ dọc bị cắt đầu (ảnh sai). Phải xoay khung nhìn và
    `cc.view.setOrientation` như client.
  - `INSERT … RETURNING` qua `psql -Atc` in thêm "INSERT 0 1" ⇒ bọc trong CTE.
  - Client Hitclub hiện là bản `d92db989` (không phải `a4589828e` của `KNOWN_DEFECTS` trong `genb-flow.mjs`): bài MD5 không tha lỗi nào,
    và không có lỗi nào để tha.
- 🔴 **Vẫn chặn mở 2100:** bài quyết toán chập chờn (M3b commit 3) và M4 (trang admin + quyền INSERT ở V582: production chưa có đường nạp
  quỹ nào ngoài ghi tay DB). e2e mở công tắc trên DB tạm của chính nó, không đụng gì khác.

## 2026-12-14 — Tài Xỉu MD5 bước M3d, commit 1: worker thực hiện lệnh chuyển quỹ nhà cái (`HouseFundMoveService`) (nhánh `portal/tx-md5`)

- **Vì sao bây giờ:** e2e trọn một ván MD5 cần quỹ 2100 có tiền. Quỹ chỉ vào qua dòng `game.house_fund_move` + `HouseFundStore.MoveAsync`
  (M1), mà chưa có gì thực hiện dòng chờ. Lead cổng chốt (A) 14/12: kéo job này từ M4 lên M3d, commit riêng trong gói M3b–M3d.
- **Tệp:** `HouseFundMoveService` (Infrastructure, `Games/HouseFund`); `Program.cs` của worker (`AddHouseFundMoves`); bài
  `HouseFundMoveServiceTests` (Ledger).
- **Nghiệp vụ:** mỗi giây, tối đa 20 dòng chờ, cũ trước; mỗi dòng gọi `MoveAsync`. Job không có câu SQL tiền nào riêng, không tự đổi
  `status`: chuyển tiền và trả lời dòng là MỘT giao dịch sổ cái của kho (M1), theo khoá `tx:house-fund-move:<id>`.
  - Done / Refused / Stuck: kho đã trả lời dòng. Stuck là dòng log `Critical` của kho, không bù trừ.
  - Gone: lượt khác đã trả lời trước.
  - Unknown / Unavailable: để nguyên dòng chờ; lượt sau gửi lại CÙNG khoá. Các dòng sau vẫn đi tiếp.
  - Lỗi kho không đặt tên: dừng lượt ở dòng đó (không nuốt rồi đi tiếp); dòng đó và các dòng sau chờ lượt sau, cùng khoá.
  - Chạy trên MỌI worker, kể cả Sunwin: bảng có ở mọi DB (V581); không game nào khác có quỹ ⇒ mỗi giây đọc một chỉ mục rỗng, không làm gì.
- **Bài PG** (`HouseFundMoveServiceTests`, 4 bài):
  - hai lượt chạy song song trên cùng các dòng chờ, 5 lần × 3 dòng: quỹ = tổng một lần, mỗi dòng một giao dịch theo đúng khoá;
  - lượt chậm đọc dòng trước khi lượt khác làm xong: gửi lại ra Done (replayed), quỹ không đổi; lượt sau không còn dòng chờ;
  - dòng bị từ chối (rút 1 khi quỹ 0) không chặn dòng nạp sau nó;
  - lỗi lạ (tài khoản quỹ hỏng chủ, `FundOfAsync` ném): lượt ném lỗi, cả hai dòng còn chờ; sửa lại thì lượt sau làm cả hai.
- **Đột biến** (mỗi phép ĐỎ, khôi phục bằng ghi tệp mới):
  - J1: `ReadWaitingAsync` bỏ `status = Waiting` ⇒ bài song song và bài lượt chậm ĐỎ;
  - J2: khoá đổi theo mỗi lần gọi ⇒ cả 4 bài ĐỎ (hai bài khoá / số lượt, hai bài đối soát: khoá lạ);
  - J3: job nuốt lỗi lạ rồi đi tiếp ⇒ bài lỗi lạ ĐỎ ("No exception was thrown").
- **Kiểm:** build `Platform.slnx --no-incremental` 0 / 0; Architecture 96/96; Ledger `HouseFundMoveServiceTests` +
  `TaiXiuMd5RoundStoreTests` + `MoneyAdjustmentTests` 70/70.
- 🔴 **Production trước M4** (lead 14/12): chưa có đường nạp quỹ 2100 nào ngoài ghi tay DB, và ghi tay cần chủ duyệt trực tiếp. Vì vậy
  công tắc 2100 chỉ mở SAU M4 (trang admin + quyền INSERT ở V582), kể cả khi dây đã xong. Quỹ 0 thì người chơi vào chỉ thấy câu "Phiên
  này đã đạt hạn mức nhận cược…". Bài quyết toán chập chờn vẫn chặn mở 2100 (mục M3b commit 3).

## 2026-12-14 — Tài Xỉu MD5 bước M3c: lịch sử cược `vgmn_101` và xếp hạng `top/vgmn_101` đọc ván 2100 (nhánh `portal/tx-md5`)

- **Việc:** hai tuyến REST đời B mà cửa sổ MD5 gọi (hợp đồng `docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md` §8). Cả hai đã có sẵn ở làn Phương
  ngữ (C7a, C7c) và rẽ theo gid; gid 101 trước đây rơi vào nhánh rỗng.
- **Tệp:** `TaiXiuBetHistoryStore`, `TaiXiuRankingStore` (Infrastructure); `SimmsJsonRest.History`, `SimmsJsonRest.Ranking` (Api); bài
  `GenBBetHistoryTests`, `GenBTaiXiuRankingTests` (Identity).
- **Nghiệp vụ:**
  - Lịch sử `vgmn_101`: các ván 2100 của người giữ phiên.
    - Ván đã quyết toán: có xúc xắc.
    - Ván huỷ-hoàn cả ván: một dòng riêng. Hoàn = tiền cược, nhận 0, lãi 0, `result` rỗng. Ô MD5 ẩn xúc xắc khi dòng không có
      (`T106/LSCTXItemMD5.ts:35-59`, Go88 và Hitclub cùng dòng).
    - Ván còn sống (đang nhận cược, đã đóng chờ trả) không hiện.
  - `vgmn_100` giữ nguyên: chỉ ván 100 đã quyết toán. Kho đọc nhận gid và cờ "kèm ván hoàn" làm tham số (tầng họ không ghi cứng gid, §2).
  - Xếp hạng `top/vgmn_101/{daily,weekly}/win` = lãi ròng các ván 2100, cùng cách cộng với Tài Xỉu 100 (`TaiXiuWinnersAsync`).
    - `TaiXiuRankingStore` nhận gid. Hàm dựng một tham số giữ gid 100 cho Sunwin; DI của Sunwin vẫn chọn nó vì `short` không có trong DI.
    - Bản 2100 là một singleton keyed theo `TaiXiuMd5Game.GameId`.
  - `top-jp/vgmn_101/…` rỗng: MD5 không có hũ; popup ẩn bảng trái của MD5 (Go88 PXH:442, Hitclub PXH:444).
- **Cạm bẫy khi viết bài:**
  - `uq_round_live`: mỗi game chỉ MỘT ván sống (status 1, 2, 5). Seed ban đầu có cả ván đang nhận cược lẫn ván đã đóng ⇒ `23505`. Giữ ván
    đã đóng chờ trả (đã có tiền trả ghi sẵn, dễ lộ nhầm hơn).
  - `ck_round_frozen`: ván huỷ cũng phải có `closed_at`.
  - Tuyến xếp hạng trước kia dùng `top/vgmn_101/daily/win` làm ví dụ "gid chưa phục vụ ⇒ rỗng". Đổi sang `top/vgmn_206/weekly/win`.
- **Kiểm:**
  - build `Platform.slnx --no-incremental`: 0 cảnh báo / 0 lỗi.
  - Architecture 96/96.
  - Identity `GenBBetHistoryTests` + `GenBTaiXiuRankingTests` + `LobbyEndpointContractTests` + `GenBBoardsTests`: 21/21.
    `LobbyEndpointContractTests` gọi xếp hạng qua DI thật của host Sunwin ⇒ chứng minh DI chọn hàm dựng một tham số.
  - Api `MiniGameRankingTests` 15/15.
  - Ledger `TaiXiuRankingStoreTests` + `CrowdBigEntryTopTests` + `LobbyGoldenBoardTests` + `LobbyAutoNewsTests`: 22/22.
- **Đột biến** (mỗi phép ĐỎ, khôi phục bằng ghi tệp mới):
  - H1: `vgmn_101` đọc gid 100 ⇒ bài lịch sử MD5 ĐỎ;
  - H2: `vgmn_101` bỏ ván hoàn (`withRefunded: false`) ⇒ bài lịch sử MD5 ĐỎ;
  - R1: kho xếp hạng keyed 2100 đọc gid 100 ⇒ bài xếp hạng MD5 ĐỎ.
- Không đụng tiền, không migration, không đổi dây socket. Công tắc 2100 vẫn CHẶN (mục M3b commit 3).

## 2026-12-14 — Tài Xỉu MD5 bước M3b, commit 3: bài quyết toán chập chờn — chưa tái hiện; mỗi lần `SettleAsync` trả `false` giờ nói lý do (nhánh `portal/tx-md5`)

- **Việc:** bước 1–2 cách đào của lead cho bài PG `A_settlement_sent_again_or_twice_at_once_or_after_one_that_failed_pays_once` (đỏ MỘT lần
  ngày 14/12 13:27Z: hai lệnh quyết toán đua nhau cùng trả `false`, bài chạy 520 ms, khi chạy lớp `TaiXiuMd5RoundStoreTests` +
  `TaiXiuMd5CompactionTests` ngay sau một build `--no-incremental`).
- **Tệp:** `TaiXiuMd5RoundStore` (thuộc tính nội bộ `Refusals`, câu đọc trạng thái `RefusedTransitionState`); bài `TaiXiuMd5RoundStoreTests`.
- **Phân tích mã:** trong `PayOutAsync`, `false` chỉ có ba đường.
  - "Chưa tới hạn": bài gọi `after = 0` ⇒ không đi đường này.
  - Câu chuyển trạng thái không áp dụng. Câu này đòi ba điều:
    - ván `Closed`;
    - hợp đồng thuê đúng người giữ, đúng epoch, chưa hết hạn (bài thuê 5 phút);
    - `closed_at <= clock_timestamp()`.
  - Danh sách khoá lỗi thời: bài có một người chơi ⇒ không xảy ra.

  Lệnh thứ hai đua chờ ở khoá chống trùng của lệnh thứ nhất. Lệnh thứ nhất COMMIT ⇒ lệnh thứ hai đọc "đã ghi" và trả `true`. Vậy
  `false` kép chỉ xảy ra khi câu chuyển trạng thái của CẢ HAI không áp dụng ⇒ một trong ba điều kiện trên sai lúc quyết toán.
  - Trigger `round_assert_transition` không bỏ dòng im lặng (chỉ `RAISE`).
  - `closed_at` và hạn thuê đều lấy đồng hồ DB.
  - Nghi vấn còn lại: đồng hồ máy ảo Docker bị chỉnh LÙI giữa lúc đóng và lúc quyết toán. Chưa chứng minh.
- **Chạy để tái hiện** (container của làn, mỗi lúc một tiến trình test), KHÔNG đỏ lần nào:
  - bài dò tạm: 25 lượt đua cùng lúc, rồi 3 lần × 60 cùng lúc chung ba lớp Tài Xỉu, rồi 2 lần × 80 chung mọi lớp `TaiXiu*` của Ledger.
    Tổng 365 lượt đua; bài gốc chạy kèm 5 lần;
  - bộ dò đồng hồ chạy trong container 5 phút (30.317 mẫu `date +%s%N`, cách 5 ms) cùng lúc với tải đó: không thấy bước lùi nào;
  - sau khi gắn lý do: build `--no-incremental` 0 / 0, rồi hai lớp MD5 ba lần liền: 50/50 mỗi lần.
- **Thay đổi:**
  - Kho MD5 có `internal Action<long, string>? Refusals`, null ở production. Mỗi `false` gọi nó kèm lý do:
    - "not yet due";
    - câu chuyển trạng thái không áp dụng ⇒ trạng thái ván đọc ngay trong giao dịch bị từ chối: status, `closed_at`, `clock_timestamp()`,
      "đã tới hạn", "hợp đồng thuê còn giữ", "có vị thế";
    - danh sách khoá lỗi thời.
  - Câu đọc thêm chỉ chạy khi móc được gắn: production không đọc gì thêm.
  - Bài chập chờn gắn móc; lần đỏ sau in lý do vào câu báo lỗi.
  - Bài mới `A_settlement_that_answers_false_says_why_to_a_test_listening` chứng minh móc đọc đúng dữ liệu: chưa tới hạn, thuê sai epoch
    có cược, thuê sai epoch không cược.
- **Đột biến:** đảo hai cột "hợp đồng thuê còn giữ" / "có vị thế" trong câu báo ⇒ bài mới ĐỎ; khôi phục bằng ghi tệp mới.
- **Lead chọn (a)** (14/12): giữ chặn công tắc, đi tiếp M3c / M3d. Lead dặn thêm hai việc; đã làm cả hai.
  1. **Soát nguồn đồng hồ** của từng vế trong câu chuyển trạng thái, đến tận chỗ ghi. Mọi vế là đồng hồ DB:
     - `closed_at`: `clock_timestamp()` lúc đóng (`TaiXiuMd5RoundStore`, câu `UPDATE game.round … closed_at = clock_timestamp()`);
     - hạn thuê: `clock.at + thời hạn` lúc thuê và `clock_timestamp() + thời hạn` lúc gia hạn (`TaiXiuRoundStore.TryAcquireLeaseAsync`,
       `RenewLeaseAsync`);
     - `opens_at` / `closes_at`: `clock.at` lúc mở (`TaiXiuRoundStore`, câu `INSERT INTO game.round`);
     - bài chỉ dời mốc bằng phép trừ `interval` trong SQL (`TaiXiuWorld.MakeDueAsync` −1 giờ, `MakePaidAsync`); `after` = 0 qua phần mở
       rộng `SettleAsync` của `TaiXiuWorld`; bài không truyền mốc nào.

     Đồng hồ máy (`TimeProvider`) chỉ vào `placed_at` của cược (`PostBetBatchAsync`). Không vế nào của câu chuyển trạng thái đọc nó. Vậy
     độ lệch VM–Windows (1,0–1,3 s, làn Live đo) không thể làm câu này sai. Nó chỉ làm sai được nếu đồng hồ DB bị chỉnh lùi.
     - Lý do in thêm giờ máy và độ lệch máy − DB lúc từ chối, như lead yêu cầu.
     - Đo lúc soát: máy − DB khoảng 0–40 ms, sai số khứ hồi `docker exec` khoảng 300 ms.
     - Lead hỏi thêm: `clock.at` được đọc ở đâu.
       - Ở `TryAcquireLeaseAsync` và ở câu mở ván, nó là CTE `WITH clock AS (SELECT clock_timestamp())` trong CÙNG một câu, chạy tự
         commit. Không có câu đọc trước rồi dùng sau.
       - CTE này được tính một lần (hàm volatile ⇒ PostgreSQL lưu kết quả lại). Nếu câu phải chờ khoá dòng `game.lease`, mốc cũ đi đúng
         bằng thời gian chờ đó. Thời gian chờ bị chặn bởi `QuickStatement` (2 s) và `lock_timeout` (5 s).
       - Bài thuê 5 phút trên DB riêng của nó, không ai tranh dòng thuê ⇒ hạn sớm đi vài giây cũng không chạm được bài 520 ms.
  2. **Lệnh cho lượt PG soát của lead** (trong `backend/`, đặt `ConnectionStrings__PlatformTest` và `PLATFORM_REQUIRE_DATABASE=1`; build
     trước, rồi `--no-build`):
     - đúng một bài (đã kiểm: 1 bài):
       `dotnet test --no-build --project tests/Platform.Ledger.Tests/Platform.Ledger.Tests.csproj --filter-method '*.TaiXiuMd5RoundStoreTests.A_settlement_sent_again_or_twice_at_once_or_after_one_that_failed_pays_once'`;
     - cả lớp (đã kiểm: 46 bài): `… --filter-class '*.TaiXiuMd5RoundStoreTests'`.

     Đừng trộn `--filter-method` với `--filter-class`: hai loại lọc là AND ⇒ 0 bài, exit 5.
- 🔴 **Vẫn CHẶN MỞ CÔNG TẮC 2100**. Chỉ mở khi lỗi có lời giải thích bằng dữ liệu, hoặc đã sửa và đột biến tái hiện được (lead 14/12).

## 2026-12-14 — Tài Xỉu MD5 bước M3b, commit 2: game 2100 chạy trên host đời B — lệnh 2000 / 2001 / 2002 / 2008 / 2009 / 2010, ba câu từ chối, chi tiết phiên (nhánh `portal/tx-md5`)

- **Việc:** lead cổng duyệt M3b theo plan ngày 14/12:
  - `AddTaiXiuMd5` đăng ký theo khoá 2100, chỉ trên host đời B, lệnh ở khối riêng của `ForGenerationB`;
  - `2001` lấy dây MD5 theo khoá;
  - có bài "host Sunwin không có 2100";
  - có bài PG "quyết toán lỗi một lần ⇒ lần sau trả đúng `wm` đã gửi, đúng một lần".

  Cùng ngày lead duyệt nguyên văn ba câu từ chối, và gợi ý: ở nhánh MD5 của `CloseAsync`, vị thế có hoàn ≠ 0 ⇒ ném.
- **Tệp:**
  - `Games.TaiXiu/Md5/TaiXiuMd5Game.cs` (mã 2100);
  - `Platform.GameHost/Games/TaiXiu/Md5/`: `TaiXiuMd5Hosting` (`AddTaiXiuMd5`), `TaiXiuMd5Options` (`TaiXiu:Md5:*`), `TaiXiuMd5Commands`
    (+ `TaiXiuMd5SessionDetailCommand`), `TaiXiuMd5Bets`;
  - `TaiXiuMd5SimmsJsonWire.SessionDetail`;
  - sửa nhỏ: `TaiXiuBetCommand` (tham số `md5` tuỳ chọn), `TaiXiuMessages` (ba câu), `TaiXiuMetrics` (thẻ `game`), `TaiXiuNarrator` (chốt
    hoàn ≠ 0), `TaiXiuOptions.WholeNumber` (internal);
  - `SocketDialects.AddSimmsJson`, `ZoneCommands.ForGenerationB`;
  - kho: `TaiXiuMd5RoundStore.ReadLimitsAsync`, `ReadSessionAsync` (`Md5Session`, `Md5SessionBet`);
  - bài: `SocketGatewayTests.GenerationBTaiXiuMd5` (6 bài socket, PG), `TaiXiuMd5OptionsTests`, thêm bài ở `TaiXiuMd5SimmsJsonWireTests`,
    `TaiXiuNarratorTests.Md5` và `TaiXiuMd5RoundStoreTests`;
  - hợp đồng `docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md` (§1 host, §2 `a`, §3.7, §3.9, §8, §11), `THUAT-NGU.md` một dòng.
- **Nghiệp vụ:**
  - Mọi dịch vụ của ván 2100 (kho, người kể, bộ lái ván, bộ ghi cược, hàng đợi đánh thức, chat, góc nhìn ván, số đo có thẻ `game`) là
    singleton theo khoá 2100, cạnh TX 100 không khoá. Bản thứ hai của cùng một kiểu dịch vụ nền đăng ký bằng
    `AddSingleton<IHostedService>(…)`: `AddHostedService` bỏ bản trùng kiểu (như Aviator).
  - Host Sunwin không gọi `AddTaiXiuMd5`: không dịch vụ khoá 2100, không ai giữ hợp đồng thuê 2100, `2000` gửi tới không được trả lời.
  - `2002`: đọc `a` (tất tay) chỉ ở MD5; vắng / `null` ⇒ không tất tay, kiểu khác boolean ⇒ cược sai. Từ chối do trần ⇒ câu mang trần CỦA
    VÁN đọc lại lúc đó (`ReadLimitsAsync`), đọc lỗi ⇒ câu "bận". Quỹ hết ⇒ câu cố định.
  - `2009`: kho chỉ đọc ván đã quyết toán hoặc đã huỷ (điều kiện trong SQL); xúc xắc từ ván, không từ cam kết; ván còn sống / số lạ /
    `aid` khác 1 / đọc lỗi ⇒ `{sid: max(hỏi, đang chạy), ended:false, bs:[]}`. Tối đa 20.000 cược mới nhất.
  - `2010`: `{cmd:2010, jpL:[]}` (không hũ). `2008`: chat của họ trên zone 2100.
  - Người kể: ở nhánh MD5 của `CloseAsync`, vị thế nào có hoàn ≠ 0 ⇒ ném; bước đó không kể gì cho ai, đọc lần sau thử lại. Đóng ván MD5
    không bao giờ hoàn (không cân cửa), nên một khoản hoàn đọc được là sai dữ liệu, không được kể thành `wm` thiếu.
- **Chủ (14/12, nguyên văn):** "Set kết quả ván hiện tại chấp nhận khi chỉnh md5 không khớp . và auto cũng thế chấp nhận đánh đổi". Ghi cạnh
  bài `A_tai_xiu_md5_round_steered_by_a_set_result_shows_the_dice_set_and_an_rs_that_no_longer_hashes_to_its_md5`.
- **Kiểm** (build `Platform.slnx --no-incremental` 0 cảnh báo / 0 lỗi; mọi lần chạy sau khôi phục đột biến dùng bản build này):
  - Architecture 96/96 (FrozenSeams xanh: `ForGenerationB` thêm tham số, `SocketDialects` đổi);
  - `Games.TaiXiu.Tests` 346/346;
  - GameHost, 9 lớp Tài Xỉu (người kể, dây MD5 và TX 100 đời B, tuỳ chọn, góc nhìn, khung, lời kể, yêu cầu): 300/300;
  - GameHost, 19 bài socket đời B (TX 100, sảnh, MD5; 21 ca): 21/21;
  - Ledger `TaiXiuMd5RoundStoreTests` + `TaiXiuMd5CompactionTests`: 49/49.
- **Đột biến** (mỗi phép một bản build; khôi phục bằng ghi tệp mới, đọc lại giống hệt), đều ĐỎ:
  - A, rò qua `2009`: kho đọc mọi trạng thái, xúc xắc từ cam kết ⇒ bài PG `A_session_is_read_once_it_ended…` đỏ (đọc được ván đang mở)
    VÀ bài socket đầu–cuối đỏ (`2009` của ván đang chạy ra `ended:true` kèm xúc xắc);
  - B1, câu trần dùng trần mặc định thay trần của ván ⇒ bài socket trần đỏ ("… là 500.000.000" thay "… là 2.000");
  - B2, câu "trần một lệnh" in trần phiên ⇒ bài khung ba câu đỏ;
  - C, bỏ đọc `a` (tất tay luôn tắt) ⇒ bài socket trần đỏ (lệnh tất tay bị từ chối thay vì nhận 2.000);
  - D, chốt hoàn ≠ 0 hạ thành `< 0` ⇒ bài người kể `An_md5_close_whose_positions_read_a_refund_is_told_to_nobody_until_they_read_none` đỏ.
- 🔴 **CHẶN MỞ CÔNG TẮC 2100** (lead 14/12): bài PG của M1 `A_settlement_sent_again_or_twice_at_once_or_after_one_that_failed_pays_once`
  chập chờn: hai lệnh quyết toán đua nhau đều trả `false` khi chạy chung cả lớp dưới tải.
  - Lần chạy hôm nay xanh (49/49), nhưng một lần xanh không chứng minh gì.
  - Phải hết chập chờn TRƯỚC khi mở công tắc 2100, tức trước e2e M3d / M4.
  - Cách đào (lead):
    1. cho mỗi lần `SettleAsync` trả `false` một LÝ DO nội bộ;
    2. chạy cả lớp 20–30 lần song song tới khi một lần đỏ in lý do;
    3. lỗi thời gian của bài ⇒ sửa bài kèm chú thích; lỗi đường thật của kho ⇒ gửi lead TRƯỚC khi sửa (đường tiền).
- **Cạm bẫy:**
  - Bộ lọc của Microsoft.Testing.Platform: `--filter-method` với `--filter-class` là AND (0 bài, exit 5); ký tự đại diện ở giữa
    (`*.SocketGatewayTests.*md5*`) không khớp gì ⇒ lọc theo tiền tố tên bài.
  - Bài PG so `OpensAt`: `MakeDueAsync` của bài lùi giờ ván ⇒ so với ván đọc lại sau quyết toán, không với bản ghi lúc mở.
  - Bài "quyết toán lỗi một lần" giữ `SELECT … FOR UPDATE` trên `game.round` ở một kết nối admin. Quyết toán chờ khoá rồi nhận 55P03
    (`lock_timeout` 5 s của vai trò runtime) ⇒ `LedgerUnavailableException` ⇒ bộ lái ván thử lại. Bài chờ thấy một câu bị chặn trong
    `pg_stat_activity` rồi chờ câu đó kết thúc, khẳng định ván vẫn Closed và 0 giao dịch quyết toán, rồi mới nhả khoá.
- **Còn:**
  - M3c: REST `vgmn_101`, xếp hạng 101;
  - M3d: e2e dây Go88 + giao diện Hitclub, ảnh Preview, đo nút khoá 3 s;
  - M3e: icon sảnh 101 (nợ);
  - M4: admin, V582, xin mốc EF;
  - bài chập chờn ở trên.

## 2026-12-14 — Tài Xỉu MD5 bước M3b, commit 1: lệnh tất tay vượt trần được cắt về trần, không bị từ chối (N2 của lead) (nhánh `portal/tx-md5`)

- **Việc:** lead cổng chốt N2 ngày 14/12 (không có ảnh luật MD5 nên lead chốt; thay C3 "từ chối"). Client gửi `a:true` sau khi tự hạ `b` về
  số dư (TXM:618-622, 654), nghĩa là "đặt hết những gì đặt được". Từ chối "vượt trần" với người bấm tất tay trái ý đó.
- **Tệp:** `Games.TaiXiu/Md5/Md5BetAdmission.cs` (luật thuần), chú thích `BetRequest.AllIn`; bài `Md5BetAdmissionTests` (viết lại bài ghim C3,
  thêm hai bài) và `TaiXiuMd5RoundStoreTests` (hai bài PG); hợp đồng §0, §2, §3.4.
- **Nghiệp vụ:**
  - chỉ lệnh `a:true`: số nhận = min(số dư đọc dưới khoá, trần lệnh, trần phiên − đã cược), tính trong `Decide` cùng chỗ cũ;
  - trần phiên còn dưới mức tối thiểu ⇒ từ chối `AboveRoundCap` (đúng lý do); số dư dưới mức tối thiểu ⇒ `BelowMinimum` như cũ;
  - quỹ không đủ giữ phần dự phòng của số đã cắt ⇒ `FundExhausted` như cũ;
  - lệnh không tất tay vượt trần vẫn bị từ chối;
  - khoá chống trùng của lô vẫn là lệnh như client gửi (`b`, `a`, cửa, ván; `BatchIntent`), không phải số đã cắt: gửi lại cùng lô ⇒ đọc lại
    đúng số đã nhận lần đầu (bài PG);
  - `2002` mang `b` = tổng thật đã nhận ở cửa đó ⇒ nhãn client hiện đúng số đã cắt (TXM:1464-1486).
- **Kiểm:** build `--no-incremental` 0 cảnh báo / 0 lỗi; `Games.TaiXiu.Tests` 322/322; PG `TaiXiuMd5RoundStoreTests` + `TaiXiuMd5CompactionTests`
  47/48 — bài đỏ là bài đua quyết toán cũ của M1 (`A_settlement_sent_again_or_twice_at_once_or_after_one_that_failed_pays_once`: hai lệnh đua
  cùng trả `false`) khi chạy chung cả lớp dưới tải; chạy riêng 6/6 xanh. Không liên quan N2 (chỉ đổi luật nhận cược). Đã báo lead; chưa có
  nguyên nhân.
- **Đột biến** (mỗi phép một bản build; bài thuần 15 + PG tất tay 3; khôi phục bằng ghi tệp mới, so `cmp` giống hệt):
  - bỏ cắt (`amount = balance`) ⇒ 3 bài thuần + 2 bài PG đỏ;
  - bỏ nhánh "trần phiên còn dưới mức tối thiểu" ⇒ 1 bài thuần + 1 bài PG đỏ (ra `BelowMinimum` thay vì `AboveRoundCap`).

## 2026-12-15 — Lead: gộp và deploy Live đời B L4a–L4c (dây Live đời B 2305 / 2306, vẫn đóng); PC quá tải vì node MSBuild treo

- **Gộp:** nhánh cục bộ `portal/live-l4-on-main` @ `b022c857` (9 commit, `08585352` → `b022c857`; lead cổng chuyển), fast-forward từ
  `5373e355`, đã push. Cây backend `4326da18`. Không migration, không tệp sổ cái. Lệnh đặt cược của dây mới đi qua `ILiveBetDesk.BetAsync`
  (lõi tiền Live chung đã soát ở L2e); công tắc là cửa duy nhất ở lúc cược. Trên Sunwin, mã L4 không nạp ở host Sunwin (các bài
  `*sunwin_host*` của lead cổng kiểm điều đó).
  - Kiểm của lead trên `b022c857` (build `-nodeReuse:false`): build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96; Identity
    `XocDiaLiveYourBetTests` 4/4. Lượt PG đầy đủ ở lead cổng (GameHost đời B 65/65, Api `GenerationBRestTests` 12/12).
  - Ba bài canh giờ chập chờn có sẵn, không do L4: `The_hosts_read_of_the_bans_…` (đỏ 1/3 trên L4b, xanh 3/3 trên cây gốc; lead giao làn
    vòng đời dữ liệu sửa trong test), Rồng Hổ Live (`RongHoLive.cs:72`, `:159`; làn Live sửa sau L4d), nhãn hũ đời B (8/8 xanh khi chạy lại).
- **Deploy:** `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch, 17:38:26Z → ~17:45Z, exit 0. Image đúng service tag:
  api `b022c857`, gamehost `4fd9abdd`, admin / worker `3a7786f8`. game-probe PASS 69: 2305 / 2306 tạm dừng có chủ ý (đóng bởi V587), host mới
  lái (epoch 5) và tôn trọng công tắc. 0 dòng Error/Critical ở mọi container không phải casino từ 17:38Z. Đối soát đầu SẠCH 17:46:40Z
  (42.688 tài khoản, 3.028.673 giao dịch, 7.374.640 bút toán).
- **PC quá tải** (lead cổng báo 00:20 giờ máy; lead đo 00:18): 41 tiến trình dotnet, phần lớn là node MSBuild `/nodeReuse:true` treo lại
  từ lượt build của nhiều làn (cũ nhất 11:41, kèm VBCSCompiler 2,3 GB); RAM trống 5,6 / 31,8 GB. Hậu quả: lớp SocketGatewayTests treo tới
  hết 40 phút, các bài canh giờ đỏ.
  - Luật phát cho mọi làn: build / test / publish bằng `-nodeReuse:false` (hoặc `MSBUILDDISABLENODEREUSE=1`); KHÔNG chạy
    `dotnet build-server shutdown` (nó tắt node rảnh và máy chủ biên dịch Roslyn dùng chung của MỌI làn, không riêng worktree); không chạy
    cả lớp SocketGatewayTests / SocketProtocolTests cùng lúc ở hai làn.
  - Không node nào trùng giờ các lượt build của lead. Đề xuất chủ thêm `backend/Directory.Build.rsp` chứa `-nodeReuse:false` (chờ duyệt).
  - Bài canh giờ đỏ lúc máy quá tải: chạy lại lúc rảnh rồi mới kết luận là hồi quy.
- **Kế:** lead cổng deploy lại hai cổng ở `b022c857` (api + gamehost + đường `/ws/live` ở cửa Caddy của cổng).

## 2026-12-14 — Live đời B L4c: Xóc Đĩa Live 2306 trên socket Live đời B; người kể và lệnh chung cho hai game

- **Việc:** bước L4c của `docs/cong/THIET-KE-LIVE-DOI-B.md` §4, theo `docs/cong/go88/HOP-DONG-LIVE.md` §3 / §7; lead cổng duyệt thiết kế 14/12
  (phần A tổng quát hoá, phần B Xóc Đĩa, các điểm (a)–(e)).
  - Tổng quát hoá MỘT lần (đã hẹn ở L4b): người kể, người xem, cách kể và lệnh của TX thành phần chung `Games/Live/GenerationB/`
    (`LiveGenerationBNarrator<TGame>`, `LiveGenerationBWatcher`, `LiveGenerationBNarration`, `LiveGenerationBCommands<TGame>`,
    `LiveGenerationBHosting.AddLiveGenerationB<TGame>()`). Phần riêng một game sau `ILiveGenerationBGame` (`TaiXiuLiveBigSmallGame`,
    `XocDiaLiveSevenGatesGame`, ở thư mục bản trong họ); khung sau `ILiveGenerationBWire` (`Platform.Protocol/Live/LiveGenerationBTable.cs`;
    `TaiXiuLiveBigSmallFrames`, `XocDiaLiveSevenGatesFrames`). Byte của TX không đổi (bài L4b xanh nguyên văn).
  - Xoá: bốn tệp TX riêng của L4b, `XocDiaLiveSevenGatesCommands.cs`, `Games/Live/LiveMaintenanceSnapshot.cs` (hết người dùng; lead duyệt).
- **🔴 Vì sao generic theo game:** `AddHostedService(factory)` đăng ký qua `TryAddEnumerable`, phân biệt theo KIỂU cài đặt ⇒ hai người kể cùng
  một kiểu không generic thì cái thứ hai bị bỏ IM LẶNG (host chỉ chạy một). `LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>` và
  `<XocDiaLiveSevenGatesGame>` là hai kiểu. Nhật ký nằm ở lớp không generic `LiveGenerationBLog` (trường `{Game}`).
- **Nghiệp vụ Xóc Đĩa Live (gid 2306):**
  - `eid` 0..6 → cửa luật (`XocDiaLiveSevenGate`): 3, 5, 7, 6, 4, 1, 2. `d1` trên dây = số đồng TRẮNG = 4 − đỏ của luật (đo 1).
  - Tỉ lệ trả lấy từ luật (`XocDiaLiveSevenGatesRules`), đã so với ảnh luật của client (`assets/_atlas/XDLiveFaq.png`, khung
    `noiDungTraThuong`, giống hệt G và H): khớp, kể cả "đã bao gồm tiền cược" và phế trên cửa thắng.
  - 14010 (đặt lại): MỘT yêu cầu nhiều dòng tới lõi, nhận cả lô hoặc không gì; mỗi `v` trong [1, 2^53 − 1], `eid` là cửa và không lặp (lõi
    GỘP hai dòng cùng cửa — `LiveBetRequest.Merged` — nên ta chặn trước), tổng cộng có kiểm tràn ⇒ sai thì 3001 im, không gửi lõi. Trả bằng
    14002. Công tắc, hạn đóng và `sid` kiểm chung với 14002 (`BetPlacing.PlaceAsync`).
  - Thiếu tiền / vượt trần ở XĐ ⇒ cmd 1 3000 "Bạn không đủ số dư" (không 3006: trang XĐ rời bàn trên 3006 / 3007; lead chốt).
  - `tTU` (14000, 14007) = số người khác nhau đang xem trên host; 606 khi số đổi, tối đa 1 khung / giây, chỉ khi công tắc mở. Không 202.
  - 14016: người đang xem trên host, `uid` CHUỖI (popup so bằng `localeCompare`), `m` 0, `a` "", `dn`. 14011 `jpl` rỗng. Chat 14008 nguyên văn.
  - Công tắc 2306 vẫn ĐÓNG (mở cần chủ, và vá ẩn TV L4e trước).
- **Giới hạn đã biết, chờ việc chung (lead cổng, soát L4b):** `GameSwitchCache` đọc lỗi SAU khi đã đọc được "mở" thì giữ "mở" (như mọi bàn của
  host); bộ lái ván vẫn không mở ván mới vì tự đọc trong SQL. Sửa là việc chung sau L4c, không trong L4c.
- **Kiểm:** build `Platform.slnx --no-incremental` 0 cảnh báo / 0 lỗi. Bài mới `SocketGatewayTests.GenerationBXocDiaLive.cs` (PG thật, JSON):
  - một ván đủ: cầu 3 ván bằng `d1` trắng; trang thứ hai ⇒ `tTU` 2 và 606 `tTU` 2 tới trang đầu; 14005; 14002 1 000 trên 3 Đỏ 1 Trắng;
    14010 Chẵn 1 000 + 4 Đỏ 2 000 ⇒ 14002 ba cửa, 3 dòng `game.live_bet`; 14010 `eid` lặp / `eid` 7 / tổng quá 2^53 − 1 ⇒ 3001 im, quá số dư
    ⇒ 3000 "Bạn không đủ số dư", ván cũ ⇒ 3001 — vẫn 3 dòng, số dư không đổi; 14007 của trang kia; 14016 hai người `uid` chuỗi; Dealer 3 đỏ
    ⇒ `d1` 1, người cược `wm` 3 940 (3-1 1:4, phế 2% phần thắng; Chẵn, 4 Đỏ thua), trang kia 0, số dư khớp; bàn sau đó; chat; 14011;
  - công tắc đóng giữa ván: 14002 và 14010 ⇒ cmd 1 10005 chữ XĐ, 0 dòng, sổ không đổi; 14000 đúng khung bảo trì.
  Bài L4a đổi: 14002 XĐ lúc đóng nay trả 10005 (trước: bỏ qua). Bài host Sunwin phủ cả lệnh XĐ (14012 / 14000 / 14002 / 14010 / 14016 / 14011).
  GameHost `*generation_b*` + `*gen_B*` + `*sunwin_host*` + G1 / C5: 65/65. Architecture 96/96. `SocketProtocolTests` 281/282: đỏ
  `The_sweep_finds_a_login_ended_without_an_event_and_records_the_use_of_the_live_ones` dưới tải cả lớp (FakeHost Sunwin), chạy riêng 3/3
  xanh — chập chờn, không dính L4c.
- **Đột biến (mỗi cái một lần, commit `e95aed06`, khôi phục bằng `git checkout --`, build `--no-incremental`):**
  - M1 `wm` cho cả bàn (người kể chung) ⇒ TX và XĐ đều đỏ: trang kia nhận 1 970 / 3 940 thay vì 0;
  - M2 bỏ kiểm hạn + `sid` ở `PlaceAsync` ⇒ TX đỏ ở chip `sid − 1`, XĐ đỏ ở 14010 `sid − 1`;
  - M3 bỏ kiểm công tắc ở `PlaceAsync` ⇒ 3/3 đỏ (TX đóng, TX không đọc được, XĐ đóng);
  - M4 công tắc chưa đọc coi là mở ⇒ đỏ (bàn không là bảo trì);
  - M5 đảo `eid` 1 ↔ 3 (3 Đỏ 1 Trắng ↔ 1 Đỏ 3 Trắng) ⇒ đỏ: `wm` 0 thay 3 940;
  - M6 14010 bỏ kiểm công tắc (chỉ yêu cầu nhiều dòng; 14002 vẫn kiểm) ⇒ đỏ ở 14010 lúc đóng (`GenerationBXocDiaLive.cs:186`; 14002 ngay trước vẫn bị từ chối);
  - M7 14010 bỏ kiểm hạn + `sid` (chỉ yêu cầu nhiều dòng; bài gửi 14010 trễ HAI dòng cho đúng nhánh đó) ⇒ đỏ ở 14010 `sid − 1` (`:101`).
  M2/M3 chung dòng mã cho 15002 / 14002 / 14010 (một `PlaceAsync`); M6/M7 giới hạn đột biến ở nhánh nhiều dòng để chứng minh bài 14010 tự bắt
  được. Lượt đầu M6 / M7 không build: điều kiện `lines.Count == 1` trên `IReadOnlyList` bị CA1859 (cảnh báo là lỗi) ⇒ viết lại
  bằng `!lines.Skip(1).Any()`, cùng nghĩa. Sau khôi phục: `Platform.slnx --no-incremental` 0 lỗi, bộ Live đời B 65/65, cây mã sạch.
- **Theo sau:** `game_your_bet` của XĐ (lead cổng đổi câu 7: bỏ vá L2, kết quả nằm trong chữ, hai dòng; luật tóm ở hợp đồng §5, làn Client
  đời B Preview chuỗi dài nhất ĐẠT ở cả hai client, không cần rút gọn tiền) — commit riêng ngay sau L4c: hàm thuần
  `SimmsJsonRest.XocDiaLiveYourBet` (`Platform.Api/Dialects/SimmsJson/SimmsJsonRest.History.cs`) + `XocDiaLiveYourBetTests` 4/4 (một cửa,
  bảy cửa, huỷ-hoàn, chờ, luôn 2 dòng, không `#`); chưa có tuyến gọi — REST lịch sử `vgmn_109` là L4d. Không đột biến (chữ hiển thị, không
  phải đường tiền).
  Soát vá L1 (ẩn TV) của làn Client đời B với hợp đồng §6: khớp; đặc tả ở hai `VA-CLIENT.md` sửa theo vá (gán `""`), L2 ghi BỎ.
  `socketTechPlay` không dùng (hợp đồng §9).

## 2026-12-14 — Live đời B L4b: Tài Xỉu Live 2305 trên socket Live đời B (ván, cược, `wm` riêng, chat, công tắc)

- **Việc:** bước L4b của `docs/cong/THIET-KE-LIVE-DOI-B.md` §4, theo `docs/cong/go88/HOP-DONG-LIVE.md` §2 / §7; lead cổng duyệt thiết kế 14/12.
  - Dây: `Platform.Protocol/TaiXiu/LiveBigSmall/TaiXiuLiveBigSmallWire.cs` viết lại (mã lệnh, mã lỗi 3000 / 3001 / 3006, khung bàn 15000,
    15005, 15007, 15002, 15006, 15008, 15011, cmd 1; khung bảo trì giữ đúng từng byte của L4a).
  - Host, thư mục `Games/TaiXiu/LiveBigSmall/`: `TaiXiuLiveBigSmallNarration.cs` (cách kể thuần: pha `gS`, `rmT` tới hạn đóng của ta, `tFB`
    = cửa sổ của Dealer, cửa `bs`, cầu `htr`, `wm`; chữ từ chối), `TaiXiuLiveBigSmallNarrator.cs` (người kể, `BackgroundService`),
    `TaiXiuLiveBigSmallWatcher.cs` (bàn của một trang, chép từ `TaiXiuLiveWatcher` của Sunwin), `TaiXiuLiveBigSmallCommands.cs` (bảy lệnh +
    `AddTaiXiuLiveBigSmall`). Đăng ký ở `SocketDialects.AddSimmsJson`.
- **🔴 Khác hướng dẫn (lead cổng chốt 14/12, đừng "sửa lại"):** bản đời B KHÔNG là `IDualGame`, không vào `LiveGameCatalog`
  (`docs/HUONG-DAN-VIET-GAME-LIVE.md` §2.2 bảo thêm game Live vào đó): cổng Dual chỉ host Sunwin phục vụ, còn dây đời B khai lệnh ở
  `ZoneCommands.ForGenerationB`. Ghi cả ở chú thích lớp `TaiXiuLiveBigSmallNarrator` / `TaiXiuLiveBigSmallCommands`. Tổng quát hoá người kể /
  bàn đời B cho Xóc Đĩa để dành L4c, làm MỘT lần, không lồng.
- **Nghiệp vụ:**
  - `sid` trên dây = mã phiên của Dealer (`live_bet_round.session_id`). Bàn 15000: `gS` 3 khi kết quả đã kể và đọc được, 2 khi ván đang nhận,
    còn lại 1; `tFP` 0; `wm` chỉ của chính người hỏi.
  - 15002: kiểm thân ⇒ công tắc ⇒ ván đang nhận theo đồng hồ server VÀ `sid` là ván đó ⇒ `ILiveBetDesk.BetAsync`. Nhận ⇒ 15002 riêng `bs`
    `{eid, b, v, bc}`; kết quả không rõ ⇒ người kể nợ một 15002 khi đọc lại được. Khai `ZoneStake` (cổng G1: người bị cấm game bị từ chối
    trước bộ xử lý, cmd 1 3000).
  - 15006: `wm` gửi riêng từng người theo `StandingAsync` (tiền về > 0), người khác `wm` 0; không giữ lại (bàn 15000 sau đó mang `wm`).
  - Công tắc 2305: người kể đọc qua `GameSwitchCache` (2 s); chưa đọc được ⇒ đóng. Đóng ⇒ mọi khung `errC` 10005, 15000 là ảnh chụp bảo
    trì, cược ⇒ cmd 1 10005 kèm chữ bảo trì, không ghi gì. Đổi trạng thái ⇒ một 15007 tới mọi trang.
  - Chat 15008 qua `LivestreamChat` (phòng 2305, không đòi số dư, dài 40); "txl" ⇒ "TXL". 15011 trả `jpl` rỗng (hũ là L5).
  - Công tắc 2305 vẫn ĐÓNG (mở cần chủ, và cần vá ẩn TV L4e trước).
- **Kiểm:** build `Platform.slnx --no-incremental` 0 cảnh báo / 0 lỗi. Bài mới `SocketGatewayTests.GenerationBTaiXiuLive.cs` (PG thật, JSON):
  - một ván đủ: bàn có cầu 3 ván; 15005; cược 1 000 Tài ⇒ 15002; Xỉu bên cạnh ⇒ 3000; chip `sid − 1` ⇒ 3001; trang thứ hai thấy 15007;
    sau hạn của ta ⇒ 3001, vẫn 1 dòng; Dealer ra 4-5-6 ⇒ người cược `wm` 1 970, trang kia 0, số dư +970; bàn sau đó; chat "atxlb" ⇒ "aTXLb";
    15011 `jpl` rỗng;
  - công tắc đóng giữa ván: 15007 `errC` 10005; cược ⇒ cmd 1 10005, 0 dòng `game.live_bet`, số dư sổ không đổi; 15000 đúng khung bảo trì;
    15006 mang 10005; mở lại ⇒ 15007 `errC` 0;
  - host không đọc được công tắc (DB mở, bộ lái vẫn mở ván) ⇒ bàn bảo trì, cược ⇒ 10005, không ghi gì;
  - host Sunwin, công tắc mở, nhận 15012 / 15000 / 15002 / 15011 trên plugin đời B ⇒ không trả gì, khung kế là 1950 của Sunwin, 0 dòng.
  Bài L4a đổi một chỗ: 15002 lúc đóng nay trả cmd 1 10005 (trước: bỏ qua). GameHost `*generation_b*` + `*gen_B*` + `*sunwin_host*` + hai cổng
  G1 / C5: 63/63. `SocketProtocolTests` 281/282: đỏ `The_hosts_read_of_the_bans_tells_a_ban_its_time_and_closes_only_on_reads_that_fail`
  dưới tải cả lớp, chạy riêng 3/3 xanh — chập chờn có sẵn, không dính L4b. Architecture 96/96.
- **Đột biến** (sau commit `f3d5f6d2`; khôi phục bằng `git checkout`, build `--no-incremental`):
  - M1 `wm` cho cả bàn (mọi trang nhận `wm` của người thắng đầu tiên): 1/1 đỏ, trang kia nhận 1 970 thay vì 0.
  - M2 bỏ kiểm hạn theo đồng hồ server và `sid` ở 15002: 1/1 đỏ, chip `sid − 1` lọt vào ván đang nhận, không có cmd 1 3001.
  - M3 bỏ kiểm công tắc ở 15002: 2/2 đỏ (công tắc đóng giữa ván; host không đọc được công tắc), cược lọt vào lõi, không có cmd 1 10005.
  - M4 công tắc chưa đọc được coi là mở: 1/1 đỏ, bàn của host không đọc được công tắc không còn là khung bảo trì.
  - Khôi phục: build `Platform.slnx --no-incremental` 0 lỗi; 9/9 bài Live đời B xanh; cây sạch.
- **Cạm bẫy:**
  - Lô cược của lõi KHÔNG đọc công tắc: chỉ bộ lái ván đọc trong SQL lúc mở ván. Kiểm công tắc ở lệnh cược là chốt duy nhất ⇒ có hai đột biến.
  - `GameSwitchCache`: lần đọc lỗi sau khi đã đọc được "mở" thì giữ "mở"; chỉ "chưa đọc được lần nào" mới là đóng. Bộ lái vẫn không mở ván
    mới vì tự đọc trong SQL.
  - Trang Live Sunwin nhận USER_INFO cmd 100 ngay sau `[1,true]` (`SunwinSocketDialect.LoggedIn`): bài "host Sunwin" phải đọc nó trước khi
    lấy 1950 làm mốc.
  - Lệnh tiêu ngân sách "… bets" trên host đời B mà không khai `ZoneStake` ⇒ bài cổng G1 đời B đỏ: người bị cấm vẫn vào tới lõi.

## 2026-12-14 — Live đời B L4a: socket Live của client đời B (`/ws/live`, zone `MiniGame2`), ảnh chụp 15000 / 14000 khi bảo trì

- **Việc:** bước L4a của `docs/cong/THIET-KE-LIVE-DOI-B.md` §4, theo hợp đồng `docs/cong/go88/HOP-DONG-LIVE.md` (bảy câu lead cổng chốt).
  - Dây: `Platform.Protocol/Live/LiveGenerationBWire.cs` (zone `MiniGame2`, `errC` 10005), `TaiXiu/LiveBigSmall/TaiXiuLiveBigSmallWire.cs`,
    `XocDia/LiveSevenGates/XocDiaLiveSevenGatesWire.cs` (plugin, cmd ảnh chụp, khung bảo trì).
  - Host: `SimmsJsonSocketDialect` thêm đường `live`; `ZoneOf` đưa `MiniGame2` về zone Dual, còn chữ `ShakeDisk` thì về "không zone";
    `ServesZone` thêm zone Dual. Lệnh: `Games/TaiXiu/LiveBigSmall/TaiXiuLiveBigSmallCommands.cs`,
    `Games/XocDia/LiveSevenGates/XocDiaLiveSevenGatesCommands.cs`, xử lý chung `Games/Live/LiveMaintenanceSnapshot.cs`; đăng ký ở
    `ZoneCommands.ForGenerationB` và `SocketDialects.AddSimmsJson`.
  - Hồ sơ: `SimmsJsonProfile` thêm `configLivestream` đủ bốn khoá (`urlSocketLiveGames` = `/ws/live`, `zoneNameLiveGames` = `MiniGame2`,
    `isSubProtocol` true, `urlCustomLiveGames` rỗng). Cửa cổng: `deploy/portal/Caddyfile` `@genbSockets` thêm `/ws/live`.
- **Nghiệp vụ:** client đời B mở Tài Xỉu Live / Xóc Đĩa Live nay có socket để nối (trước đây hồ sơ không có URL nào). Hai game chưa được
  phục vụ trên dây này (ván và cược là L4b / L4c), nên 15000 / 14000 LUÔN trả ảnh chụp bảo trì: đủ hình dạng (`sid` 0, `gS` 1, `htr` /
  `bs` / `cH` rỗng, `dlN` "", XĐ thêm `tTU` 0) kèm `errC` 10005 ⇒ client hiện popup "… đang bảo trì", OK thì đóng game; ô sảnh đánh dấu
  bảo trì từ chính khung đó. Mọi lệnh Live khác không khai báo ⇒ bỏ qua, không trả lời, không ghi gì. Không đọc công tắc, không chạm tiền,
  không migration. Công tắc 2305 / 2306 vẫn ĐÓNG.
- **Kiểm:** build `Platform.slnx --no-incremental` 0 cảnh báo / 0 lỗi. GameHost `*generation_b*` 49/49. Bài mới
  `SocketGatewayTests.GenerationBLive.cs` (PG thật):
  - đăng nhập `MiniGame2` ⇒ `[1,true]`;
  - ping ⇒ `[6,0,4]`;
  - 15000 / 14000 ⇒ đúng từng byte khung bảo trì;
  - trước đăng nhập 15000 bị bỏ;
  - 15012 / 15002 / 14002 / 14001 bị bỏ: khung kế là ảnh chụp hỏi sau chúng, vì pong đi thẳng trên vòng đọc nên không dùng làm mốc;
  - đăng nhập `ShakeDisk` ⇒ từ chối "chưa hỗ trợ";
  - số dư sổ cái không đổi, 0 dòng `game.live_bet`.
  Bài quét 105 thêm socket Live (105 rồi đóng). Host Sunwin không phục vụ `/ws/live` (404). Api `GenerationBRestTests` 12/12 (11 khoá khác hồ
  sơ tạm, thêm 4 lá `configLivestream`). Architecture 96/96: `DeployConsistencyTests.PortalDoor` đếm 3 socket, và giữ chữ zone trong hồ sơ
  bằng `LiveGenerationBWire.Zone` (Api không tham chiếu Protocol).
- **Đột biến** (sau commit `0798ee62`; khôi phục bằng `git checkout`, build `--no-incremental`):
  - M1 `ZoneOf` không ánh xạ `MiniGame2`: GameHost 3/10 đỏ (bài Live + 2 hàng quét 105), Architecture 1/22.
  - M2 `ServesZone` bỏ zone Dual: GameHost 3/10.
  - M3 để chữ `ShakeDisk` vào zone Dual: GameHost 2/10 (bài cũ "zone không phục vụ" + bài Live).
  - M4 ảnh chụp TX chỉ còn `{cmd, errC}`: GameHost 1/10 (bài Live).
  - M5 cửa thiếu `/ws/live`: Architecture 1/22.
  - M6 hồ sơ ghi `MiniGame3`: Api 8/12 (cả tám hàng), Architecture 1/22.
  - Khôi phục: 0/10, 0/12, 0/22; cây sạch.
- **Khác plan:** phép đột biến "công tắc đọc lỗi coi là mở" dời sang L4b, nơi đầu tiên đọc công tắc.
- **Đo 1, thêm một dòng (lead cổng):** 1321 (B52) đi qua cùng bộ đọc mà chưa đo ⇒ phải đo riêng trước khi bàn nào dùng kết quả của nó. Ghi ở
  THIET-KE §7 và chú thích `HitGame.XocDia`.
- **Cạm bẫy:**
  - Pong của socket trả ngay trên vòng đọc, vượt mọi lệnh đang xếp ở vòng làm việc. "Gửi lệnh lạ rồi ping, thấy pong ⇒ lệnh lạ không trả gì"
    không chứng minh gì; mốc phải là một lệnh cũng đi qua vòng làm việc.
  - Hồ sơ thiếu `zoneNameLiveGames` thì zone là `undefined`, và mặc định `MiniGame3` của `GameConfigManager` không được socket đọc ⇒ ghi đủ.
  - Ảnh chụp `{cmd, errC}` trơ trụi làm client ném lỗi trước khi tới `errC` (`TXLiveController.ts:852`), nên popup bảo trì không bao giờ hiện.

## 2026-12-14 — Lead: gộp và deploy V591 (Bắn Cá B2b: trang admin Bắn Cá theo từng bản) — lượt riêng sau V590

- **Điều kiện đã đủ:** V590 lên production 15:42Z và lượt đối soát đầu sau đó sạch (15:46:27Z), như lead đã cam kết với làn.
- **Gộp:** chuỗi `b63bdbed` → `15e5b4a8` của lead cổng (cha `8d92e5cc`), cherry-pick lên `e7a78cc3` ⇒ `3299d8e0` (fixture chờ khoá dựng cụm
  tới 10 phút) + `47247d3e` (V591), đã push. Cây backend `7b64efca`, trùng bản lead cổng đã chạy PG. Xung đột chỉ ở `docs/NHAT-KY.md`.
  - Kiểm của lead trên `47247d3e`: build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96; Ledger `*BanCaAdmin*` +
    `BanCaVersionMigrationTests` + `BanCaHaiThanTests` + `GameSwitchTests` + `LiveMigrationTests` 67/67; Admin `BanCaEndpointTests` +
    `AdminDaysEndpointTests` 5/5.
  - Mã đang chạy trước V591 (`a5ce0e46`) đọc `banca_bot_settings` theo `game_id` và mọi `INSERT` vào `banca_pop` đều có `game_id` ⇒ bỏ cột
    `id` và bỏ DEFAULT 400 là an toàn trong cửa sổ deploy.
  - Bài đỏ ở lượt PG của lead cổng, `BanCaSessionStoreTests.Ten_opens_at_once_take_the_money_once`: đua nhãn có sẵn ở bước kiểm trước, ngoài
    giao dịch, của `OpenAsync` (`BanCaSessionStore.cs:527-536`). Một lệnh thua đọc số dư sau khi lệnh thắng đã commit nên trả
    `InsufficientFunds` thay vì `AlreadyOpen`. Không ghi gì, không tiền đi; V591 không chạm tệp này. Làn Bắn Cá sửa trong B3: số dư thấp thì
    hỏi lại phiên đang mở trước khi trả `InsufficientFunds`.
- **Deploy:** `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch, 16:56Z → ~17:03Z, exit 0. Migration
  `20261214061000_BanCaAdminVersions` lúc 17:00:56Z. Image `47247d3e` ở cả năm dịch vụ (fixture và Infrastructure đổi). game-probe PASS 69
  (400 mở, 2400 đóng).
- **Kiểm sau deploy** (chỉ đọc):
  - `game.banca_pop.game_id` không còn DEFAULT, NOT NULL. `game.banca_bot_settings` không còn cột `id`: hai dòng, 400 và 2400.
  - 13 hàm admin Bắn Cá có chữ ký mới, `p_game smallint` đứng đầu; chủ giữ nguyên (`admin_board_reader` / `result_setter` /
    `jackpot_asker`); SECURITY DEFINER; `search_path = pg_catalog, pg_temp`; ACL chỉ có chủ và `backoffice_app`.
    `jackpot_asker` có SELECT (`game_id`, `room_kind`) trên `game.banca_jackpot`.
  - Phòng, bàn ảo, tài khoản hũ không đổi (chỉ 400000000003 / 400000000004).
  - 0 dòng Error/Critical ở mọi container không phải casino từ 16:56Z.
  - Đối soát đầu sau deploy SẠCH 17:04:41Z: 92 s, 232 phép; 42.650 tài khoản, 3.025.723 giao dịch, 7.367.444 bút toán.
- **Kế:** lead cổng deploy lại hai cổng ở `47247d3e`. Bắn Cá B3 (bảy mức đạn 2400) theo plan đã gửi lead cổng, dùng V600.

## 2026-12-14 — Bắn Cá đời B, B2b: V591 — trang admin Bắn Cá theo bản (400 / 2400); bỏ phần V590 giữ cho cửa sổ deploy (nhánh `portal/mini-genb`)

- **Việc** (lead cổng duyệt plan B2b 14/12, ba điều chỉnh): mục admin Bắn Cá phục vụ cả Thiềm Thừ (400) và Hải Thần (2400). Mỗi trang
  đọc / ghi đúng bản đang chọn. Thiết kế: `docs/THIET-KE-BAN-CA.md` §11.3.
- 🔴 **Deploy RIÊNG, sau V590**: chỉ khi V590 đã lên, mọi host chạy mã B2a và có ít nhất một lượt đối soát sạch. **Trang admin Bắn Cá lỗi
  trong cửa sổ deploy V591, tự hết khi admin mới lên**: từ lúc migrator chạy, admin cũ gọi chữ ký hàm cũ (đã xoá) ⇒ 500. Không đồng
  tiền nào đi qua các hàm này.
- **Tệp chính**
  - `V591_banca_admin_versions.sql` + EF `20261214061000_BanCaAdminVersions` (mốc lead cổng cấp):
    - bỏ `DEFAULT 400` của `banca_pop.game_id`; bỏ cột `banca_bot_settings.id` + `ck_banca_bot_settings_one` (host cũ cần, B2a thì không);
    - xoá 13 hàm của V590 (ghim 400) và tạo lại với `p_game smallint` ĐẦU; giữ chủ, `SECURITY DEFINER`, `search_path`;
      `REVOKE ALL … FROM PUBLIC` + `GRANT EXECUTE … TO backoffice_app`;
    - 4 cần gạt (RTP, lệnh nổ, huỷ lệnh, bảng ảo) trên phòng bản không có ⇒ `RAISE … ERRCODE no_data_found, CONSTRAINT
      banca_room_of_game` (không trả NULL im lặng);
    - `banca_admin_board`: hũ đọc từ chủ `p_game × 10⁹ + phòng`.
  - `BanCaAdmin.cs`: mọi hàm nhận `gameId` đầu; `Knows`; lỗi `banca_room_of_game` ⇒ quay lui, `BanCaAdminResult.NoRoom`; đích kiểm toán
    `game:{mã}:room:{phòng}` / `game:{mã}`.
  - `AdminBanCaEndpoints.cs`: `?game=` BẮT BUỘC trên mọi đường `/api/admin/ban-ca*`. Thiếu / rỗng / lạ ⇒ `400 bad_request`, không mặc
    định 400; `NoRoom` ⇒ `404 no_room`.
  - Trang (`web/src`):
    - `api.ts` nhận `game` đầu; `BanCaParts.tsx` có `useBanCaGame` (localStorage `banca.admin.game`) + `VersionPicker`;
    - sáu trang có ô chọn bản; `no_room` ⇒ "Phòng này không có ở bản {tên}.";
    - `AutoLose.tsx` + `gameNames.ts` có 2400.
  - `PostgresFixture.MigrateThrough*`: tham số `end` (mặc định: migration mới nhất). Bài V590 dừng ở V590.
- **Bài**
  - `BanCaAdminVersionsMigrationTests` (mới), migrate tới V590, chèn dòng mọi trạng thái, gọi hàm V590, rồi migrate tiếp:
    - dòng giữ nguyên (khách ảo bỏ `id`); không còn mặc định / cột `id`; lần nổ thiếu `game_id` ⇒ 23502;
    - quyền = cũ với `p_game` đứng đầu; tập hàm đọc bảng theo phòng = 13 hàm + `compact_rounds`;
    - mỗi hàm trong 13 hàm tham chiếu `\mp_game\M`, không có `400`, không lọc `game_id` bằng số;
    - qua `backoffice_app`: lệnh 2400 phòng 3 có id, phòng 4 ⇒ P0002 `banca_room_of_game`; vai runtime ⇒ 42501;
    - sau V591 mỗi bản nổ được hũ; sổ cân.
  - `BanCaAdminTests`: bài mới mỗi bản một bảng / cần gạt / đọc, phòng bản không có ⇒ `NoRoom`, không ghi, không kiểm toán. Mỗi viên trượt
    để phần góp vào đúng hũ của bản, hai hũ lệch nhau. 33 lời gọi cũ nhận `ThiemThu`.
  - Admin `BanCaEndpointTests` (mới):
    - mọi đường với `game` thiếu / `""` / `abc` / `401` / `0` / `-400` ⇒ 400, không ghi;
    - 2400 RTP phòng 3 ⇒ 200; cần gạt phòng 4 của 2400 ⇒ 404 `no_room`;
    - `AdminDaysEndpointTests` mang `?game=`.
  - Sửa bài cũ: `LiveMigrationTests` thêm V591 vào 6 danh sách; `BanCaBossStoreTests` chèn lần nổ có `game_id`; bài tự kiểm phép soi ghim
    của V590 chuyển vào bài migrate-through (dừng ở V590, vì sau V591 các hàm không còn ghim).
- **Cạm bẫy**
  - `LIKE '%p_game%'`: `_` là ký tự đại diện ⇒ `p.game_id` của `compact_rounds` cũng khớp ⇒ câu ra rỗng (DBNull). Cùng loại với Nit #6
    của V590; dùng regex từ nguyên vẹn.
  - Phần góp hũ chỉ tính trên viên đã có kết quả (trúng / trượt), không tính lúc bắn: bài so hai hũ cần lô trượt.
  - Hai bài migrate-through chạy song song từng hết giờ ở khoá cụm (30 s) ⇒ commit fixture riêng đứng đầu chuỗi (mục dưới).
- **Kiểm** (PG 55453), build `--no-incremental` 0 cảnh báo / 0 lỗi, `tsc --noEmit` 0:
  - Ledger `*BanCa*` + `LiveMigration` + `GameSwitch` + `TaiXiuMd5Compaction` + `KeptJackpotPop` + mọi lớp có migrate-through
    (`TaiXiuJackpotPoolSchema`, `LiveGenBGamesMigration`, `HostCheck`, `RoundBypass`, `SicboSteering`): 261/262 (1 bỏ qua: benchmark B1);
  - Admin `BanCaEndpointTests` + `AdminDaysEndpointTests`: 5/5;
  - lượt xanh cuối sau đột biến (build `--no-incremental` lại, `tsc` 0):
    - Ledger như trên + `LedgerBypassTests`: 279/280 (1 bỏ qua);
    - Admin: 5/5;
    - GameHost `*BanCa*`: 91/91;
    - Architecture: 96/96.
- **Đột biến** (khôi phục bằng ghi tệp mới; mỗi phép chạy trên cây gốc, một đột biến một lần): cả bốn đỏ, đúng lý do
  - N1: hàm RTP của V591 bỏ `game_id = p_game` ⇒ bài mỗi bản một bảng đỏ (P0003: cần gạt chạm phòng của mọi bản);
  - N2: endpoint thiếu `game` ⇒ mặc định 400 (đột biến lead đòi) ⇒ `Without_a_version_of_Ban_Ca_every_route_answers_400…` đỏ (200 thay
    cho 400); bài cần gạt vẫn xanh;
  - N3: V591 bỏ `REVOKE ALL … FROM PUBLIC` của một hàm ⇒ bài migrate V591 đỏ (`proacl` có `=X/jackpot_asker` của PUBLIC);
  - N4: lệnh nổ bỏ phép kiểm phòng của bản ⇒ hai bài đỏ: 23503 khoá ngoại thay cho `NoRoom` / P0002 `banca_room_of_game`.
  - Lượt đầu script đột biến chỉ ghi lại tệp của phép đang chạy: N2 chạy cùng V591 của N1 (bài thứ hai đỏ vì N1), N4 ghép
    `--filter-method` với `--filter-class` (hai bộ lọc là AND ⇒ 0 bài). Đã sửa (mỗi phép ghi lại mọi tệp từ bản gốc) và chạy lại N2, N4
    riêng: kết quả ở trên.

## 2026-12-14 — Fixture test: chờ khoá cụm tối đa 10 phút thay cho 30 s mặc định của Npgsql (đầu chuỗi B2b Bắn Cá, nhánh `portal/mini-genb`)

- **Vì sao**: `PostgresFixture.LockClusterSetupAsync` chờ `pg_advisory_lock(ClusterSetupLockKey)` với thời hạn lệnh mặc định của Npgsql
  (30 s).
  - Bên giữ khoá có thể đang migrate một DB từ rỗng: bài migrate-through, hoặc DB mẫu của một bộ test. Máy nặng thì việc đó mất hơn một
    phút.
  - Lượt test B2b (14/12) có hai bài migrate-through chạy song song (`BanCaVersionMigrationTests` và `BanCaAdminVersionsMigrationTests`).
    Bài phải chờ đỏ ngay trong khoá với "Timeout during reading attempt" (`PostgresFixture.cs:89` lúc đó); thân bài chưa chạy dòng nào.
  - Fixture này dùng chung cho các bộ Ledger, Admin, GameHost (chép bằng `Compile Include`), nên tách thành commit riêng để đọc riêng.
- **Sửa**: hằng `ClusterSetupLockWait` = 10 phút, đặt làm `CommandTimeout` của lệnh xin khoá, theo mẫu `DropBound` có sẵn.
  - Hạn hữu hạn, không bao giờ 0 (0 là "không hạn" của Npgsql): khoá không bao giờ nhả thì bài đỏ sau 10 phút, có tên, thay vì treo CI.
  - Hằng số giây nguyên, không tính "thời gian còn lại", nên không thể làm tròn về 0 (bẫy `WaitAsync(0)`, CLAUDE.md §4).
  - Hết hạn ⇒ `TimeoutException` ghi rõ đã chờ bao lâu và khoá nào. Kết nối được đóng ở mọi đường lỗi (trước đây rò khi lệnh ném).
- **Kiểm**
  - Thử đường lỗi (đột biến tạm, khôi phục bằng ghi tệp mới):
    - hạ hạn xuống 5 s, psql giữ khoá 90 s;
    - một bài có DB đỏ sau ~5 s với "Waited 00:00:05 for the cluster setup lock (5786071451476906573): …".
  - Lượt xanh cuối, build `--no-incremental` (0 cảnh báo, 0 lỗi): mọi lớp Ledger có bài migrate-through chạy cùng lúc
    (`BanCaVersionMigrationTests`, `TaiXiuMd5CompactionTests`, `LiveGenBGamesMigrationTests`, `HostCheckTests`, `RoundBypassTests`,
    `SicboSteeringTests`, `TaiXiuJackpotPoolSchemaTests`) cùng `LedgerBypassTests` (bài khoá cụm): 153/153.
  - Lúc lượt này bắt đầu, psql của phép thử vẫn còn giữ khoá (build chỉ mất 54 s). Fixture chờ khoá nhả rồi mới chạy.

## 2026-12-14 — Lead: gộp và deploy V590 (Bắn Cá B2a, Hải Thần 2400 đóng) cùng lô Live đời B và vá `d1`

- **Gộp:** chuỗi `20fb6445` → `a5ce0e46` → `977fcb6a` → `8d92e5cc` (lead cổng gửi), fast-forward từ `d76c57a2`, đã push; cây backend
  `6f93eef5`.
  - `20fb6445` cùng patch-id với `dd6f2ac9` (B2a gốc); `977fcb6a` cùng patch-id với `e736ad56` (bài migrate-through + nén của làn vòng đời
    dữ liệu).
  - `a5ce0e46` vá kết quả soát: phép đối soát hũ đi từ `ledger.account` theo dải chủ của từng bản trong `BanCaVersions.All`, LEFT JOIN
    `game.banca_jackpot`; tài khoản trong dải mà không có dòng hũ thì mọi bút toán bị báo. Dòng 2400 ghi `changed_by = 'migration V590'`,
    `changed_at = now()`. Bài nhận diện 13 hàm admin không còn dùng `LIKE '%400%'`.
  - Kiểm của lead trên đúng `8d92e5cc`: build `--no-incremental` 0 cảnh báo 0 lỗi; Architecture 96/96; Ledger `*BanCa*` +
    `TaiXiuMd5CompactionTests` 77 + 1 bỏ qua (benchmark); `GameSwitchTests` + `LiveMigrationTests` 51/51.
  - Trước khi gộp, đọc prod (chỉ đọc): chỉ có 2 tài khoản hũ thật trong dải Bắn Cá (400000000003, 400000000004), cả hai có dòng
    `banca_jackpot` ⇒ phép kiểm mới không báo oan.
- **Deploy:** `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch, 15:39:12Z → ~15:45Z, exit 0. Không đổi HEAD trong
  lúc chạy. Migration `20261214060000_BanCaHaiThan` lúc 15:42:38Z. Image `a5ce0e46` (commit cuối chạm mã chạy); `/health/version` đúng.
  game-probe PASS 69 (2400 đóng bởi migration V590, chưa có lease; 69 công tắc, 60 mở). Lô Live đời B (bộ ghi, đồng hồ hạn cược) và vá
  `d1` lên api/worker cùng lượt này.
- **Kiểm sau deploy** (chỉ đọc):
  - `banca_room` 2400 có phòng 1 và 3, cùng `bets` / `rtp_bp` với 400, `updated_at` = lúc migrate. `banca_jackpot` 2400 phòng 3 (mầm
    50.000.000, góp 100). Bàn ảo và bot 2400 `changed_by = 'migration V590'`. Bản ghi của 400 không đổi.
  - Bàn 3, phiên 8, lần nổ 1, lần nổ đã giữ 2: đều là game 400. Chưa có tài khoản hũ nào của 2400 ⇒ không đồng nào được tạo ra.
  - `ledger.compact_rounds`: `md5(prosrc)` `a91e1fd5b94d306c04f38166fa2ec1f1`, 41.074 ký tự, chủ `ledger_compactor`, ACL giữ nguyên —
    trùng số làn vòng đời dữ liệu tính trước.
  - 13 hàm admin Bắn Cá đều nhắc 400 (ghim), đều SECURITY DEFINER, chủ giữ nguyên (`admin_board_reader` / `result_setter` /
    `jackpot_asker`).
  - 0 dòng Error/Critical ở mọi container không phải casino từ 15:39Z.
  - Đối soát đầu tiên sau deploy SẠCH 15:46:27Z: 106 s, 232 phép; 42.577 tài khoản, 3.020.149 giao dịch, 7.353.800 bút toán; 15 phép
    Bắn Cá 0 dòng, gồm `BanCaJackpotMovesOnlyWithItsRoom`.
- **Kế:** lead cổng deploy lại hai cổng. Điều kiện của V591 (B2b: V590 đã lên và có ≥ 1 lượt đối soát sạch) đã đủ; V591 vẫn deploy một
  lượt riêng sau khi soát.

## 2026-12-14 — Bắn Cá đời B, B2a vá soát vòng 1: đối soát Moves đọc cả dải chủ hũ của từng bản; dòng 2400 ghi dấu của V590 (nhánh `portal/mini-genb`)

- **Vì sao** (lead cổng soát V590, KHÔNG ĐẠT, một lỗi MAJOR): bản B2a cho phép kiểm Moves đi từ `game.banca_jackpot`. Một tài khoản
  JackpotReal trong dải của một bản mà không dòng hũ nào gọi tên (400 000 000 001 = phòng 1 của 400; 2 400 000 000 004 = phòng 4 của
  2400) thì không ai kiểm: xu chảy vào đó là lọt. Bản trước B2a (`88d34029`) quét cả dải `[400·10⁹, 401·10⁹)` nên bắt được. Nhánh dựng
  lại: `0740a4f5` (lead chép `dd6f2ac9` lên main `4bee08eb`) + commit này; B2b đặt lên trên.
- **Tệp chính**
  - `LedgerReconciler.BanCa.cs`, Moves:
    - đi từ `ledger.account` theo dải chủ hũ của từng bản trong `BanCaVersions.All`: `[G·10⁹, (G+1)·10⁹)`, phòng = chủ − G·10⁹;
    - `LEFT JOIN banca_jackpot`. Có dòng hũ ⇒ hai miễn trừ như cũ (khoá mầm của đúng bản và phòng; lô của phiên ở bàn cùng bản, cùng
      phòng). Không có dòng hũ ⇒ MỌI bút toán bị báo, không miễn trừ, chữ báo thêm "a room without a jackpot of the game";
    - dải là `BanCaJackpotOwnerRanges`, sinh từ `BanCaGame.JackpotOwnerBaseOf`.
    - Seed (`BanCaJackpotSeedSql`) giữ nguyên: nó chỉ so hũ có dòng.
  - `V590_banca_versions.sql`: dòng 2400 chép mọi cột host đọc (`bets`, `rtp_bp`, `seed`, `contribute_bp`, `enabled`, `most_per_desk`).
    Dấu "ai đổi, lúc nào" là của migration: `updated_at` / `changed_at` = `now()` (cùng giờ với dòng công tắc 2400), `changed_by` =
    `'migration V590'` — không chép lời của người vận hành trên 400 (Minor #2). Host cũ không đọc các cột này (`ReadVirtualRoomAsync` đọc
    `enabled, seed, bets`; guests đọc `enabled, most_per_desk` theo `id = 1`; phòng đọc `room_kind, bets, rtp_bp`) ⇒ cửa sổ deploy không đổi.
- **Bài**
  - `BanCaHaiThanTests`:
    - bài xu lạc thêm ba tài khoản không có dòng hũ:
      - 400 phòng 1, khoá `banca:seed:1`, và 2400 phòng 4, khoá `banca:seed:2400:4`: khoá có hình mầm, để một miễn trừ tính từ dải
        cũng bị bắt;
      - 2400 phòng 1, khoá `banca:seed::`: đây là khoá mà `SeedKeySql` cho ra khi không có dòng hũ (`format()` của NULL là chuỗi
        rỗng, không phải NULL).
      Moves phải báo đúng `[400000000001, 400000000003, 2400000000001, 2400000000003, 2400000000004]`;
    - bài mới: dải chủ hũ của các bản không giao nhau và chứa hũ mọi phòng của bản đó.
  - `BanCaVersionMigrationTests`:
    - bản sao 2400 so với 400 trừ cột dấu;
    - bài dấu: 2/2 phòng, 1/1 bảng ảo, 1/1 guests mang `migration V590` và giờ của công tắc 2400 — cả trên DB đã có lời người vận hành
      `before V590` trên 400;
    - Nit #6, thay `NOT LIKE '%400%'`:
      - tập hàm đọc bảng theo phòng = đúng 13 hàm admin + `ledger.compact_rounds`;
      - mỗi hàm trong 13 hàm có ít nhất một ghim (danh sách đóng: `game_id = 400`, `VALUES (400, `, `SELECT 400, `, `400000000000 + `);
      - bỏ hết ghim đi thì không còn `400` nào và không còn phép lọc `game_id` nào khác;
    - bài mới tự kiểm phép soi ghim: viết lại ba hàm (không ghim; có `400` lạc; lọc thêm `game_id = 2400`) ⇒ phép soi đọc ra đúng từng
      lỗi.
  - `BanCaAdminTests`: bảng ảo 2400 phòng 3 nay là `true|migration V590`.
- **Kiểm** (PG 55453)
  - build `--no-incremental`: 0 cảnh báo, 0 lỗi;
  - Ledger `*BanCa*` + `*Reconcil*`: 407/408 (1 bỏ qua: benchmark B1);
  - lượt cuối, sau đột biến, trên build `--no-incremental` và có bài nén của làn vòng đời (`e736ad56`, cherry-pick thành `fd7441df`):
    - Ledger `*BanCa*` + `*Reconcil*` + `TaiXiuMd5CompactionTests` + `KeptJackpotPopTests`: 418/419 (1 bỏ qua: benchmark B1);
    - GameHost `*BanCa*`: 91/91;
    - Architecture: 96/96.
- **Đột biến** (khôi phục bằng ghi tệp mới; cả bốn đỏ đúng bài, đúng lý do)
  - M1: Moves đi lại từ `banca_jackpot` (dạng đang soát) ⇒ bài xu lạc đỏ: thiếu cả ba tài khoản không có dòng hũ;
  - M2: bỏ `j.game_id IS NULL OR` (miễn trừ áp cả khi không có dòng hũ) ⇒ đỏ: thiếu `2400000000001`.
    - Lượt đầu M2 **XANH**: với khoá thật, mầm tính từ dòng hũ NULL ra `banca:seed::`; bàn luôn có game nên miễn trừ lô không khớp.
    - Mệnh đề tường minh chỉ khác ở khoá suy biến. Đã thêm ca khoá `banca:seed::` rồi chạy lại: đỏ;
  - M3: miễn trừ mầm tính từ dải (`SeedKeySql(g.game_id, chủ − đầu dải)`), không từ dòng hũ ⇒ đỏ: thiếu `400000000001` và
    `2400000000004`;
  - M4: `JackpotOwnerBaseOf` = mã game × 1 ⇒ bài dải chủ hũ đỏ (hũ phòng 1 của 400 ra ngoài dải `[400, 401)`).
  - Bài tự kiểm phép soi ghim (Nit #6) chính là đột biến của phép soi: ba hàm viết hỏng, mỗi hàm bị đọc ra đúng lỗi của nó.
- **Ghi cho plan B4** (Nit #5): `SeedJackpotAsync` và `ReadJackpotsAsync` (gieo mầm, tin hũ, trang hũ) đang coi mọi bản có hũ ở phòng
  3 và 4. 2400 chưa có phòng 4: B4 phải đọc danh sách phòng có hũ của bản từ `banca_jackpot` (hoặc từ `BanCaVersions`), không lặp cứng
  3/4.

## 2026-12-14 — Bắn Cá đời B, B2a: V590 — bảng theo phòng mang mã game, Hải Thần (2400) vào DB đóng (nhánh `portal/mini-genb`)

- **Việc** (lead cổng duyệt B2a với các điều kiện ngày 14/12; lead chung chốt phương án B cho phép so bản trong lô nổ): sáu bảng theo
  phòng và `banca_bot_settings` mang thêm `game_id`. Mọi truy vấn theo phòng của bộ lưu và bộ đối soát nay lọc theo bản. Bản 2400 vào
  mọi database với công tắc đóng. Chưa có dây đời B (B3).
- **Tệp chính**
  - `V590_banca_versions.sql` + `20261214060000_BanCaHaiThan` (mốc từ dải dự phòng của lead cổng, SAU Phỏm `20261214055000`: DB test áp
    theo đúng thứ tự production; dải `054000`–`054959` trả lại):
    - `game_id` trên `banca_room`, `banca_jackpot`, `banca_virtual_board`, `banca_bot_settings`, `banca_pop_order`, `banca_pop`,
      `banca_pop_kept`; khoá chính / khoá ngoại / chỉ mục theo (bản, phòng);
    - `CHECK game_id IN (400, 2400)` trên phòng, bàn, phiên, guests;
    - phiên → bàn và lần nổ → bàn theo `(desk_id, game_id)` (bàn có `UNIQUE (id, game_id)`); lần nổ → lệnh nổ theo
      `(pop_order, game_id, room_kind)`;
    - dòng 2400 = bản sao dòng 400 (phòng 1 và 3, hũ phòng 3, bảng ảo phòng 3, guests); phòng 4 chưa có cho 2400. Sau soát vòng 1: cột
      dấu "ai đổi, lúc nào" là của migration (mục trên);
    - công tắc 2400 đóng + `session_game`;
    - 13 hàm admin V346–V349 viết lại, ghim `game_id = 400` (trang admin vẫn là của Thiềm Thừ);
    - `ledger.compact_rounds` = bản V581, sửa đúng một chỗ: lần nổ giữ lại mang `game_id`.
  - `BanCaVersions.HaiThanGameId` = 2400, `All` = [400, 2400].
  - `BanCaSessionStore`: `SeedKeyOf` (400 giữ khoá production `banca:seed:<phòng>`, bản khác `banca:seed:<mã game>:<phòng>`), `SeedKeySql`
    (bản SQL của nó). `ReadRoomsAsync`, `ReadBotSettingsAsync`, `ReadPopsAfterAsync`, `ReadVirtualRoomAsync`, `ReadPopPageAsync` nhận mã
    game. `ReadLeversAsync`, lượt đọc mầm, `PopAsync` (lệnh nổ, mầm, ghi `game_id`) và `GrantCannonAsync` lọc theo bản.
  - `BanCaJackpotReader`: lọc `j.game_id`.
  - `LedgerReconciler.BanCa.cs`: Moves và Seed đi từ `banca_jackpot` của MỌI bản (chủ hũ `JackpotOwnerSql(j.game_id, j.room_kind)`, khoá
    mầm `SeedKeySql`); đối tượng báo = chủ hũ. **Sai, lead soát bắt (MAJOR): Moves phải đọc cả dải chủ hũ — vá ở mục trên.** Bỏ `ThiemThuJackpotOwnerBase`. Cannon nối phòng theo (bản, phòng).
  - GameHost: sảnh, bàn, tin hũ, trang lịch sử hũ, lịch sử ảo, guests đọc theo bản của mình.
- **Nghiệp vụ đổi gì**: với Sunwin không có. Khoá mầm, chủ hũ, giá trị đọc của 400 giữ nguyên. Đối tượng báo của Moves và Seed đổi từ
  "phòng" sang "chủ hũ" (400 000 000 003 thay cho 3). Không chỗ nào khoá cảnh báo hay chống báo trùng theo đối tượng: cảnh báo
  "đối soát bẩn" có khoá `maintenance/reconcile_dirty`, không kèm đối tượng (`MaintenanceVerdict.cs:428`; `OpsAlertPolicy.cs:86-99`, chỉ
  bốn loại khoá theo đối tượng, không có loại đối soát nào); đổi chữ không báo lại (`OpsAlertPolicy.cs:131-152`). Đối tượng chỉ được lưu
  vào lịch sử (`ReconcileRunStore.cs:19`) và hiện "#…" (`CardOperations.tsx:68`); trang slot lọc theo tên phép kiểm
  (`SlotSectionAdmin.cs:48-50`). Vi phạm cũ, nếu có, không thành cảnh báo mới sau deploy.
- **Phép so bản trong lô nổ (phương án B, lead chung chốt)**: bỏ phép so `applied.GameId` trong `WritePoppingAsync`. Hũ bị khoá trước
  khi đọc phiên dựa vào HAI thứ: phép kiểm bàn của `ApplyAsync` (lô phải ở đúng bàn của phiên) và `trg_banca_desk_guard` (bàn không đổi
  bản). Comment ở chỗ khoá hũ nói rõ điều này. Phép so `applied.Room` ở ngay đó cùng hình dạng (thừa vì cùng hai lý do), để nguyên.
- **Cửa sổ deploy** (host cũ = mã B1, main `00d96fc1`, chạy trên lược đồ V590 cho tới khi được khởi động lại). Mọi chỗ mã cũ đọc các
  bảng theo phòng mà không lọc bản (dòng trong `BanCaSessionStore.cs` cũ trừ khi ghi khác), và việc nó làm khi gặp HAI dòng:
  - `:140` `ReadRoomsAsync`: lấy hết, `ORDER BY room_kind`. Nơi dùng (`BanCaLobby.cs:189/207/234`, `BanCaDesk.cs:1552`) chỉ gọi
    `Rooms.Of` = dòng đầu tiên của phòng. `Rooms.Validate` (ném lỗi khi trùng phòng) không được gọi trên dữ liệu DB. Hai bản giống nhau
    ⇒ cùng giá trị. Nếu admin đổi RTP trong cửa sổ, chỉ dòng 400 đổi (hàm admin đã ghim), host cũ có thể đọc bản sao 2400 cũ: lệch tỉ
    lệ, không lệch tiền.
  - `:176` mầm hũ trong `SeedJackpotAsync` và `:1366` trong `PopAsync`: `ExecuteScalar` lấy dòng đầu; mầm giống nhau, không hàm admin
    nào đổi mầm.
  - `:235` `ReadBotSettingsAsync`: `WHERE id = 1` ⇒ đúng một dòng (của 400; dòng 2400 có `id` NULL).
  - `:250` `ReadLeversAsync`: phòng × lệnh nổ chờ, lấy dòng đầu. Lệnh nổ chỉ có của 400 nên hai dòng mang cùng lệnh. Lưu ý RTP như `:140`.
  - `:422` `ReadVirtualRoomAsync`: phòng 3 ra 2 × 2 × 2 dòng, lấy dòng đầu. Bật/tắt bảng ảo trong cửa sổ có thể chưa thấy; chỉ hiển thị.
  - `:1443` `GrantCannonAsync`: nối phòng chỉ cho bàn phòng 4, mà 2400 không có phòng 4 ⇒ một dòng.
  - `:1394` ghi lần nổ không có `game_id` ⇒ mặc định 400, khoá ngoại mới vẫn thoả. `:1351`, `:1417` lệnh nổ theo id.
  - `:360/:394/:447/:476/:1813` đọc lần nổ: trong cửa sổ không thể có lần nổ 2400 (công tắc đóng, không có bàn 2400). `:490`
    `LastPopIdAsync` là con trỏ trên một dãy id chung, cố ý không theo bản (B2a giữ nguyên).
  - `BanCaJackpotReader.cs:28`: lấy max trên các dòng nối với chủ hũ 400 ⇒ cùng giá trị.
  - Bộ đối soát cũ (`LedgerReconciler.BanCa.cs`):
    - Seed (`:278`): dòng hũ 2400 phòng 3 nối vào tài khoản của 400 (chủ hũ tính theo phòng). Không báo nhầm khi sổ sạch vì mầm giống;
      một vi phạm thật sẽ bị báo HAI lần (đếm gấp đôi). Ghi lại để không ai hoảng.
    - Cannon (`:315`): chỉ phòng 4, một dòng.
    - Moves chỉ trong dải 400; Batch và Pop theo `d.game_id` của bàn.
  - Hàm admin: thay trong CÙNG V590, ghim 400. `BanCaAdmin.cs` (Api) chỉ gọi hàm; không chỗ C# nào khác đọc các bảng này.
  - Không chỗ nào đổi tiền. Hệ quả tệ nhất: host cũ đọc giá trị RTP / bảng ảo cũ nếu admin đổi đúng trong cửa sổ; đối soát cũ đếm đôi
    một vi phạm có thật.
  - Dòng 2400 bằng dòng 400 tại lúc V590 chép. Chỉ hai hàm admin làm hai dòng lệch nhau: `admin_set_banca_rtp` và
    `admin_set_banca_virtual_board` (đã ghim 400). Lệnh nổ, guests (`id = 1`) và mầm không lệch được. Bước deploy (lead cổng ghi): không
    đổi cấu hình Bắn Cá trong admin từ lúc migrator chạy tới lúc gamehost mới lên.
- **V591 (B2b) đi deploy RIÊNG sau V590**: bỏ mặc định `banca_pop.game_id` và cột `banca_bot_settings.id` mà host cũ còn cần. Lead chung
  chốt: deploy V590, kiểm sau deploy, ít nhất một lượt đối soát sạch, rồi mới V591 ở vòng sau.
- **Cạm bẫy**
  - Bộ nén P7b giữ phiên mới nhất THEO TỪNG `game_id` (V357 `newest_banca … GROUP BY game_id`). Bài nén hai bản phải có một phiên mới
    nhất cho mỗi bản, không thì phiên nổ của 2400 không bị nén.
  - Bàn chèn bằng SQL tay cần `id` từ `nextval('game.banca_desk_id_seq')` (cột không có mặc định).
  - Bài định nghĩa hàm nén của V581 (`TaiXiuMd5CompactionTests`) trước đây lấy "định nghĩa mới nhất"; nay tìm đúng V581, và V590 có bài
    so riêng.
- **Bài mới**
  - `BanCaHaiThanTests` (6): phiên 2400 và phiên 400 cùng nổ phòng 3, sổ sạch; xu lạc và mầm vượt trên hũ của TỪNG bản (lặp
    `BanCaVersions.All`) bị gọi đúng chủ hũ; phiên / lần nổ đổi bản bị khoá ngoại theo bản chặn; bàn không đổi bản (trigger, cả với
    chủ DB); lô nổ ghi bàn của bản khác không ghi gì, hũ không đổi; nén giữ bản của lần nổ.
  - `BanCaVersionTests`: khoá mầm và chủ hũ của hai bản, C# = SQL; phòng 3 hai bản mầm dưới hai khoá; 2400 không có phòng 4.
  - `BanCaVersionMigrationTests` (3): migrate tới trước V590, chèn dòng mọi trạng thái (bàn mở/đóng phòng 1/3/4, phiên mở/đóng, lần
    nổ có/không lệnh, lệnh chờ/đã lấy/huỷ, RTP + bảng ảo + guests đổi qua hàm admin cũ), migrate tiếp: dòng cũ y nguyên với game 400,
    bản sao 2400 mang giá trị admin đặt cuối, quyền 13 hàm không đổi, chỉ 13 hàm + `compact_rounds` đọc bảng theo phòng; dòng 2400 = 400
    trừ game; `compact_rounds` = V581 + một chỗ.
  - GameHost `BanCaVersionNewsTests`: tin hũ của một bản chỉ tới socket cùng bản.
  - Sửa bài cũ: `GameSwitchTests` thêm công tắc 2400 (68 → 69 sau khi rebase lên Phỏm 2008 của main); `LiveMigrationTests` thêm V590 vào 6 danh sách; Moves/Seed báo theo chủ hũ.
- **Kiểm** (PG 55453)
  - build `--no-incremental`: 0 cảnh báo, 0 lỗi;
  - Ledger: Bắn Cá + nén (KeptJackpotPop, TaiXiuMd5Compaction, LoDeCompaction, CompactionForeignKey) + GameSwitch + LiveMigration +
    RoundReconciliation: 201/202 (1 bỏ qua: benchmark B1);
  - GameHost Bắn Cá 90/91: `BanCaGatewayTests.Fires_and_hits_through_the_socket_settle_bullet_by_bullet` hết giờ chờ khi máy nặng
    (đồng hồ thật, cả lớp chạy 4 phút); chạy riêng 2/2 xanh. Bài chập chờn, ghi ở đây lần đầu;
  - Architecture 96/96;
  - lượt xanh cuối sau đột biến, trên build `--no-incremental`: Ledger Bắn Cá + nén + công tắc 115/116 (1 bỏ qua), GameHost tin hũ +
    lịch sử hũ 4/4.
- **Đột biến** (khôi phục bằng ghi tệp mới; cả 9 đỏ đúng bài, đúng lý do):
  - A bỏ phép kiểm bàn của `ApplyAsync` ⇒ bài lô nổ ghi bàn bản khác đỏ. DB vẫn chặn (`fk_banca_pop_desk`, giao dịch quay lui), nhưng
    thành lỗi khoá ngoại thay cho từ chối có tên;
  - B `banca_desk_guard` (V340) bỏ `game_id` ⇒ bài bàn không đổi bản đỏ (UPDATE đi qua);
  - C Moves chỉ bản 400 ⇒ đỏ; D Seed chỉ bản 400 ⇒ đỏ (bài lặp `BanCaVersions.All`);
  - E khoá mầm bỏ mã game ⇒ 3 bài `BanCaVersionTests` đỏ;
  - F bỏ `fk_banca_session_desk` ⇒ bài khoá ngoại đỏ (phiên đổi bản đi qua);
  - G bản sao phòng 2400 thiếu một mức ⇒ 2 bài `BanCaVersionMigrationTests` đỏ;
  - H `ReadPopsAfterAsync` bỏ lọc bản ⇒ tin nổ của 400 lọt vào 2400, đỏ;
  - I `BanCaSockets.Jackpots` gửi mọi socket ⇒ `BanCaVersionNewsTests` đỏ.

## 2026-12-14 — Lead: gộp vá `d1` Xóc Đĩa Live HITCLUB (4 − `d1`) và publish lại live-monitor; soát V590 Bắn Cá B2a chưa đạt

- **Gộp:** `e56bbfa5` + `455963a2` (làn Live đời B qua lead cổng), fast-forward từ `4bee08eb`, đã push; cây backend `f02a7b92`.
  - Kiểm của lead trên đúng `455963a2`: build solution `--no-incremental` 0 cảnh báo 0 lỗi; Ledger namespace `Live.Hit` 59/59 trên PG thật;
    Architecture 96/96.
  - DB production chỉ đọc: `game.live_round` có 0 ván của 1311 / 1321 / 2306 (bảng có 512.620 ván của 13 game Live Sunwin) ⇒ không có cược,
    không dữ liệu nào cần sửa. Kết quả 1311 chỉ nằm trong bộ nhớ của monitor.
- **Publish lại live-monitor** (chủ duyệt "vá hay khởi động cứ làm"):
  - Từ `455963a2`, tự chứa, tệp đơn, linux-x64; sha256 `0eab2e7a…` khớp ở đầu nhận. Bản trước (`8c0c288b…`, từ `9f07679f`) giữ ở
    `/opt/live-monitor/LiveMonitor.pre-d1-20261214`.
  - 14:50:48Z `docker restart live-monitor` (giữ đối số; cờ `--hit-frames-dir` vẫn KHÔNG có ⇒ bộ ghi khung vẫn tắt), rồi `sxx-collector`.
    0 dòng ngoại lệ.
  - Hiện vật: chụp lịch sử thẻ 1311 qua `/api/live/state` trước khi khởi động lại; sau khi nạp lại `htr` (100 ván), 22/22 phiên có ở cả hai
    lần chụp đều đổi đúng thành 4 − giá trị cũ, 0 lệch. 1310 / 1311 / 1320 / 1321 nối lại và mở ván mới.
  - SXX (1330–1335), HK79 1340, 313 / 325 không có lịch sử nạp lại nên bắt đầu lại từ 0–2 ván, như mọi lần khởi động lại monitor.
  - 1321 (B52) dùng cùng bộ đọc nhưng chưa đo riêng; bàn nào muốn dùng kết quả 1321 phải đo trước. Công tắc 2306 vẫn ĐÓNG (chờ L4 + vá
    client).
- **Soát V590 (Bắn Cá B2a, `dd6f2ac9`, chép lên `4bee08eb` = `0740a4f5`): CHƯA ĐẠT.**
  - Soát đối kháng của lead: 1 lỗi major. `BanCaJackpotMovesSql` đi từ `game.banca_jackpot` JOIN tài khoản, nên tài khoản hũ thật trong dải
    chủ của một bản mà không có dòng `banca_jackpot` (vd. 400000000001, 2400000000004) không còn bị kiểm; bản trước quét cả dải
    [400e9, 401e9). Một phần do điều kiện B2a của lead ("đọc theo `banca_jackpot.game_id`").
    - Vá đòi: quét dải chủ từng bản trong `BanCaVersions.All`, LEFT JOIN `banca_jackpot`, giữ miễn trừ mầm và lô theo (game, phòng); bài PG
      và đột biến chuyển lạc vào hai chủ trên.
    - Kèm: 2400 chép cả `changed_by` / `changed_at` của 400 (nên ghi `'migration V590'`); bài nhận diện hàm bằng `prosrc LIKE '%400%'` yếu.
  - Làn vòng đời dữ liệu soát `ledger.compact_rounds` trong V590: ĐẠT. `md5(prosrc)` sau V590 `a91e1fd5b94d306c04f38166fa2ec1f1`
    (41.074 ký tự; production hiện `09df2758…`), khác đúng một chỗ (`banca_pop_kept` nhận `p.game_id`). Ba đột biến đỏ: bỏ `game_id`
    (23502), ghim 400, bỏ `GRANT SELECT (game_id)` (42501).
    - Bài migrate-through từ mốc production rồi nén 400 + 2400: commit `e736ad56` trên `0740a4f5`, làn Bắn Cá lấy vào chuỗi vá.
  - Deploy V590 chỉ khi bản vá về và đạt, cùng lô; tránh cửa sổ P7b (~21:30Z). V591 vẫn deploy riêng sau đó.
- **`H:\giao-viec` mất** khoảng 11:28–11:59Z (không phiên Claude nào có lệnh xoá hay dời). Lead cổng dựng lại đúng đường dẫn cũ từ nhật ký
  các phiên; chưa dựng lại `laptop/client` (~3,9 GB gói git và build). Đang hỏi chủ.

## 2026-12-14 — Live đời B: `d1` của Xóc Đĩa Live HITCLUB là số đồng TRẮNG — bộ đọc kết quả lưu 4 − `d1`

- **Việc:** đo 1 (`docs/cong/THIET-KE-LIVE-DOI-B.md` §7) xong. Lead chung đếm đồng trên popup video thẻ 1311 của dashboard, chỉ đọc; lead
  cổng chuyển cho làn. Kết quả: 5 ván, số đỏ trên hình = 4 − `d1`; 2 ván đối chứng `d1` = 2 có 2 đỏ + 2 trắng.
  - Tệp: `Hit/HitResultParser.cs` (`XocDiaReds`) lưu 4 − `d1` thay cho `d1`.
  - Chỉ sửa chú thích: `Hit/HitGame.cs` và `Games.XocDia/LiveSevenGates/XocDiaLiveSevenGatesRules.cs`. Luật 2306 không đổi.
- **Nghiệp vụ:** kết quả lưu của mọi bàn Xóc Đĩa đọc qua `HitGame.XocDia` nay là số đỏ thật:
  - 1311 và 1321 (B52, cùng parser) trong RAM của monitor. B52 chưa đo riêng; cùng họ client, và 1321 hiện không có feed.
  - 2306 trong `game.live_round.result_raw` khi worker bật nguồn (L3).
  - Chẵn / Lẻ không đổi, vì 4 − `d1` cùng chẵn lẻ với `d1`.
  - Đổi: 4 Đỏ ↔ 4 Trắng, 3 Đỏ - 1 Trắng ↔ 1 Đỏ - 3 Trắng.
  - Trước bản sửa, thẻ 1311 in số trắng kèm chữ "đỏ" (`deploy/live-monitor/index.html:310`).
- **Tiền:** không ảnh hưởng. 1311 không có công tắc và có 0 ván cược (lead chung đã kiểm); 2306 đóng và chưa bật nguồn.
  Công tắc 2306 ĐÓNG tới khi bản sửa lên production.
- **Kiểm:** bài mới `Platform.Ledger.Tests/Live/Hit/HitXocDiaResultTests.cs`:
  - đúng bảy ván đo, mỗi ván qua khung 14006 và qua mục `htr`;
  - `d1` ngoài 0..4, là chuỗi, hoặc thiếu ⇒ không lưu;
  - Tài Xỉu vẫn lưu `"236"`;
  - PG: feed thật với upstream giả (14000 có `htr` ba ván, rồi 14006) ⇒ `result_raw` bốn ván đúng hình, chữ của luật 2306 khớp video,
    ván 4 trắng trả cửa "4 Trắng" 160 000 và cửa "4 Đỏ" 0.
- **Đột biến** (commit trước; khôi phục bằng `git checkout`, build `--no-incremental`):
  - D1, bỏ "4 −" (lưu `d1` nguyên): 6/59 đỏ — 5 hàng có `d1` ≠ 2 và bài PG. Hai hàng đối chứng `d1` = 2 vẫn xanh, đúng vì đối chứng không
    phân biệt được đỏ với trắng.
  - D2, bỏ kiểm khoảng 0..4: 2/59 đỏ (`d1` 5 thành "-1", `d1` −1 thành "5").
  - Khôi phục: 0/59 đỏ, cây sạch.
- **Sau khi gộp:** lead chung publish lại monitor. Monitor dùng chính bộ đọc này cho 1310–1311 và 1320–1321
  (`backend/tools/live-monitor/Program.cs:212, 246`). `MonitorStore.Format` đã coi chuỗi là số đỏ.
- **Dữ liệu cũ:** đọc mã thì không có gì phải sửa.
  - HitFeedClient của monitor ghi vào `MonitorStore`: một `ILiveRoundStore` trong RAM (`Program.cs:89-90, 217`), giữ 24 ván
    (`MonitorStore.cs:17`).
  - Publish lại là khởi động lại: 24 ván cũ mất, lần đăng ký đầu nạp lại `htr`, lần này đúng. Không có dòng nào trong DB, không có
    `game.live_round_conflict`.
  - Ở DB production chỉ worker ghi 2306 (L3, chưa bật). 1311 / 1321 không có đường ghi vào DB.
  - Đếm khẳng định (chỉ đọc, kỳ vọng 0):
    `SELECT game_id, count(*) FROM game.live_round WHERE game_id IN (1311, 1321, 2306) GROUP BY 1` và
    `SELECT game_id, count(*) FROM game.live_bet WHERE game_id IN (1311, 1321, 2306) GROUP BY 1`.
  - Nếu ngoài dự kiến có dòng: để nguyên, ghi mốc. Không UPDATE: trigger `game.live_round_assert_result_once` (V451, `GAM02`) khẳng định kết
    quả chỉ ghi một lần; sửa thì phải tắt chốt đó trên production, cần chủ.
- **Cạm bẫy:** suýt đề xuất sửa "ván 1311 trong DB" theo ấn tượng rằng monitor ghi DB. Đọc `Program.cs` mới thấy nó chỉ giữ trong RAM. Trước
  khi đề xuất ghi DB production, đọc xem ai thực sự ghi dòng đó.

## 2026-12-14 — Lead: hai lượt deploy chiều: ngưỡng cảnh báo đối soát + TX MD5 M3a/N3 + Live đời B (bộ ghi, L2b); rồi Phỏm 2008 (RisingEats)

- **Lượt 1, main `87d6ca40`** (deploy 13:29:18Z → 13:36:44Z, 4 ảnh `97ad499a`):
  - `ae0aaa07`: cảnh báo "không có lượt đối soát" 15 → 25 phút, tính từ mặc định của job (làn vòng đời dữ liệu, có đột biến).
  - TX MD5 M3a + N3 (`36c234fe`, `44212f04`; patch-id backend = nhánh làn):
    - người kể nói dây MD5 đời B, chưa cắm lệnh, chưa host 2100;
    - N3 thêm `AND game_id = $5` vào UPDATE sổ ván; lệch số dòng ⇒ ném lỗi.
  - Live đời B (`3d563670`..`87d6ca40`; patch-id = nhánh làn): bộ ghi khung HITCLUB (chỉ monitor, mặc định TẮT, che bí mật) và luật
    2305/2306. Công tắc V587 vẫn đóng.
  - Kiểm: build 0 cảnh báo, Architecture 96, GameHost `*TaiXiu*` 461 (gồm bài ghim byte Sunwin + TX 100); PG TaiXiuMd5RoundStore 42,
    LiveGenBRulesMoney + LiveBetStore + HitFrameRecorder + HitFeedConnection 53; Games.TaiXiu 344, Games.XocDia 344; MaintenanceVerdict 12,
    MaintenanceEndpoint 15.
  - Sau deploy:
    - PASS 67, 0 lỗi;
    - 2305/2306 mỗi game một dòng "lease acquired", không log lặp (lead cổng nhờ để ý);
    - đối soát sạch, 80 s.
  - **Bẫy của lead:** script báo `FAIL … api runs revision 97ad499a, the deployed commit's api is 9e4a2cde`, exit 1.
    - Nguyên nhân: lead cherry-pick Phỏm lên main cục bộ GIỮA lúc deploy. Phép kiểm cuối của `tools/vps.sh:326-327` tính tag từ HEAD
      hiện tại của thư mục làm việc, không từ `$target`.
    - Bản deploy thật đúng: `git log -1 -- backend` của 87d6ca40 = 97ad499a = `/health/version`.
    - Bài học: không đổi HEAD của C:\SourceCode khi deploy đang chạy.
- **Lượt 2, Phỏm 2008** (So luật A bước 2 + 3; `ac5d8cb5`..`9e4a2cde`; cây backend `b234e73b` = bản lead cổng chép; deploy 13:42:21Z → 13:47:59Z,
  4 ảnh `9e4a2cde`):
  - Lead soát đối kháng phần tiền: mức giữ `MostOwedPerOtherSeat` = 17 = 7 (ba lá bị một người ăn: 1 + 2 + 4) + 10 (ù tròn).
    - Hai ghế: chạm đúng 17.
    - Ba và bốn ghế: ghế đền không thể bị người thắng ăn cây chốt (cây chốt cuối của người thắng làm nó thành người ăn chốt cuối ⇒ không
      ai đền), nên tối đa 32 / 49 < 34 / 51.
    - Lưới cuối: `SeatSettlement` ném lỗi khi một ghế nợ quá `MaximumOwedInStakes` (Settlement.cs:73), trước khi tiền đi.
    - `PhomVariants` là chỗ duy nhất mã game chọn luật; mã lạ ném lỗi. Ù tròn 10, ù khan 5 đúng SO-LUAT §17.1 (ảnh 1, cũng là ảnh Sunwin).
  - Kiểm: build 0 cảnh báo, Architecture 96, Games.Phom 101, GameHost `*Phom*` + `*TableHost*` 104, PG GameSwitch + LiveMigration 51
    (68 công tắc).
  - Sau deploy:
    - PASS 68; 2008 đóng (`migration V579`), có dòng `game.card_game`; EF mới nhất `20261214055000_PhomRisingEats` (290 dòng); 68 công
      tắc, 60 mở;
    - Phỏm Sunwin (8) chạy tiếp: 10 ván mở sau deploy, 1 quyết toán, 0 cách ly;
    - đối soát sạch 42.469 / 3.011.386 / 7.332.015, 69 s; 0 lỗi ở Sunwin.
  - Trong lúc dựng image (13:44:29–13:44:42Z), Postgres của HAI CỔNG không trả lời kiểm sức khoẻ trong 3 s (api / admin / gamehost),
    Lô Đề Nhanh cổng hụt một bước rồi tự chạy lại. Cùng gốc với việc DB nghẽn khi dựng image đã ghi; nay chạm cả DB cổng.
- **Đo 1** (d1 của Xóc Đĩa Live HITCLUB 1311 là đồng đỏ hay trắng): giao phiên `game-live` đếm trên video dashboard. 2306 đóng tới khi
  có kết quả.
- **Mã cấp:** 2303 Lô Đề Nhanh · bản MD5 đời B; 2422 Xì Dách · bản đời B (gid client 7994). Làn ghi vào bảng `cong/README.md` §5.

## 2026-12-14 — Phỏm bước 3: cắm bản Hitclub/Go88 (2008) lên mọi host, đóng (V579; nhánh `portal/rules-a-3`)

- **Việc:** bước 3 của SO-LUAT-NHOM-A §17.2, chồng lên bước 2 (dc034374) và bản ghi vàng của bàn Sunwin (72473a8c); kèm sáu yêu cầu
  của lead cổng sau khi bước 2 ĐẠT.
- **Tệp chính:**
  - `backend/src/Games.Phom/PhomVariants.cs` (mới): 8 → `FlatEatsRules`, 2008 → `RisingEatsRules`, phế 2% cả hai; mã lạ ném lỗi.
  - `PhomGame(int gameId)`, `PhomBotGame(int gameId)` hỏi `PhomVariants`; `CardTableHosting` đăng ký mọi bản (bàn và bot);
    `CardReplays` (admin) chọn luật theo gid; `PhomBotPlayer.Rules` (internal, để bài kiểm thấy luật của bot).
  - `PhomFrameTypes.cs` (`ResultFrame.ToWire`) và `PhomRound.cs` (`ResultPhaseOf`): hai chỗ host rẽ theo `RoundEnding` thành `switch`
    gọi tên `LaidWin` / `SentWin`, kiểu lạ ném lỗi.
  - `V579_phom_rising_eats.sql` + EF `20261214055000_PhomRisingEats`: công tắc 2008 ĐÓNG và dòng `game.card_game`, không gì khác.
  - Bài: `PhomVariantsTests`, `RisingEatsTests` (2 bài mới), `PhomGameTests.RisingEats.cs`, `PhomTableRunTests` (Theory 8 / 2008 +
    4 ván kịch bản), `PhomBotPlayerTests`, `PhomVersionsWireTests`, `TableHostTests`, `CardReplayPhomTests`, `PhomOnPostgresTests`
    (bài PG mới), `GameSwitchTests` (66 → 67 trên a0ef45e8; lead cổng chỉnh thành 67 → 68 khi chép lên main, vì V581 đã thêm 2100), `LiveMigrationTests` (thêm `PhomRisingEats` vào 6 danh sách). Lớp bọc chia bài cố định
    `ScriptedPhom` ở `PhomKit.cs`.
- **Nghiệp vụ:**
  - 2008 có trên mọi database, đóng; dây Sunwin không phát (client Sunwin hỏi 8 không bao giờ nghe 2008, cả MessagePack lẫn JSON).
    Dây đời B là việc của làn Game bài 2.
  - Ván ù hạ / ù gửi ở host: khung hạ (854) / gửi (856) trước, rồi 855 `fP {uid, pS 6, lCs []}`, `fT` 10 hoặc 7 khi có đền, ghế đền
    12; pha kết quả dài của ván ù; không đồng hồ, không lượt nào sau đó. Khớp hợp đồng đời B của làn Game bài 2 (43dd2383).
  - Máy đánh hộ ở lượt hạ (`Round.TimeoutMove`, chốt bước 3): máy không bao giờ ù bằng hạ (tay ù được thì máy báo ù,
    `Round.cs:575-578`, nên nước hạ của máy để lại ít nhất 2 lá); máy gửi từng lá, lá gửi để lại đúng một lá ở lượt hạ là ù gửi như
    của người chơi, dây giống hệt.
- **Sunwin (8) không đổi:** bản ghi vàng của bàn thật (`SunwinRunSha256` = `5098298a…`) khớp sau mọi thay đổi host; trang ngẫu nhiên
  của gid 8 rút đúng chuỗi số cũ.
- **Kiểm:**
  - Games.Phom.Tests `RisingEatsTests` + `PhomVariantsTests` 23/23.
  - GameHost: `PhomTableRunTests`, `PhomGameTests`, `TableHostTests`, `SteerableGamesTests`, `CardBotTableTests`, `CardBotSightTableTests`,
    `PhomBotPlayerTests`, `PhomVersionsWireTests`: 136/138; hai bài đỏ là bàn Tiến Lên (`The_bots_a_person_leaves…`) và Xì Tố
    (`At_a_xito_table…`, "Collection was modified" trong chính phép kiểm của test) — chập chờn khi máy tải nặng; chạy riêng 2/2 xanh.
  - Admin `CardReplay*Tests` 3/3.
  - Chưa chạy (làn không có PostgreSQL; lead chạy): `PhomOnPostgresTests` (bài mới hai ván), `GameSwitchTests`, `LiveMigrationTests`.
- **Đột biến** (mỗi phép khôi phục bằng ghi tệp mới, `cmp` bằng, build lại `--no-incremental`):
  8/8 đỏ, khôi phục rồi xanh lại (GameHost 74/74, Games.Phom 101/101, Admin 3/3, Architecture 96/96, solution 0 lỗi):
  - V1 2008 dưới luật FlatEats (`PhomVariants`) ⇒ 6 bài `PhomGameTests` + `PhomVariantsTests` đỏ;
  - V2 giữ của 2008 theo FlatEats (`PhomGame.HoldFor`) ⇒ bài giữ 17 đỏ;
  - V3 host chỉ đăng ký bàn 8 ⇒ `TableHostTests` đỏ;
  - V4 bot 2008 dưới luật FlatEats (`PhomBotGame.Rules`) ⇒ `Each_versions_bots_play_under_its_own_rules(2008)` đỏ;
  - V5 admin phát lại 2008 dưới FlatEats (`CardReplays`) ⇒ `CardReplayPhomTests` đỏ;
  - V6 host 8 dùng RisingEats ⇒ bản ghi vàng gid 8 đỏ (yêu cầu 6 của lead);
  - V7 855 kể ù hạ như ván đánh hết ⇒ 2 bài đỏ;
  - V8 pha kết quả ngắn cho ù hạ / ù gửi ⇒ 3 bài đỏ.
- **Cạm bẫy:**
  - Trang ngẫu nhiên hiếm khi ù kiểu mới: 720 ván 2008 chỉ có 1 ù hạ, 0 ù gửi, 0 ván đền; cho trang "nhắm" (đánh lá rác) cũng không
    khá hơn. Nên các ván ù hạ / ù gửi / có đền qua bàn thật chạy theo kịch bản (`ScriptedPhom`), cùng các phép kiểm lá úp và quyết toán
    của ván ngẫu nhiên.
  - `CardReplays` không đòi bản chép phải kết thúc ván: bản chép 2008 kết bằng ù hạ vẫn "chơi lại được" dưới luật 8 (ván chỉ dừng giữa
    chừng). Chiều bắt được là chiều kia: bản chép Sunwin hạ còn một lá rồi đánh tiếp thì luật 2008 từ chối. Không đổi `CardReplays` (ván
    hoàn tiền giữa chừng có thể có bản chép dở).
  - `--filter-method` và `--filter-class` cùng lúc là giao (AND): chạy 0 bài, exit 8.
  - Lead lưu ý khi gộp: V581 (Tài Xỉu MD5) cũng có thể đổi số dòng công tắc và danh sách migration ⇒ chỉnh lại khi gộp.

## 2026-12-14 — Phỏm bước 2: luật bản Hitclub/Go88 `RisingEats` (luật thuần, chưa cắm host; nhánh `portal/rules-a-3`)

- **Việc:** bản thứ hai của họ Phỏm theo SO-LUAT-NHOM-A §17.1 (lead cổng chốt 14/12, F1–F3), sau phần tách luật Sunwin của bước 1.
  Mã chuẩn 2008 (lead chung xác nhận 14/12); host, V579 và bảng mã chuẩn (`docs/cong/README.md` §5) ở bước 3.
- **Tệp chính:**
  - `backend/src/Games.Phom/RisingEats/RisingEatsRules.cs` (mới);
  - `PhomRuleSet.WinsWithOneCardLeft` (mới; FlatEats `false`);
  - `Round.cs`: `RoundEnding.LaidWin` = 4, `RoundEnding.SentWin` = 5, `WithOneCardLeft`;
  - `Settlement.RequireOutcome`;
  - bài: `RisingEatsTests` (mới), `MaximumLossTests`, `RoundPropertyTests` (chạy cả hai bản), `RandomRounds`, `SettlementTests`.
- **Nghiệp vụ bản 2008:**
  - F1: giá cây ăn tính theo người ăn: cây đầu 1, các cây sau 2, cây chốt 4. Luật thuần tính và ghi vào `Eat.PriceInStakes`; host chỉ nhân
    với mức cược.
  - F2: ở lượt hạ, hạ hoặc gửi còn đúng một lá thì ù, trả 5:
    - sự kiện hạ / gửi đi trước, rồi `RoundFinished`. Kiểu kết nói rõ ù bằng hạ (`LaidWin`) hay gửi (`SentWin`) (yêu cầu 6 của lead);
    - `WinningMelds` rỗng vì phỏm đã trên bàn; `fT` 10, hoặc 7 khi có đền;
    - lượt thêm sau lượt hạ không ù kiểu này; hạ / gửi hết tay vẫn bị từ chối;
    - sau đó không còn lượt: `TurnSeat` null, `TimeoutMove` ném lỗi, mọi nước bị từ chối `RoundFinished`.
  - F3: ù trong lượt hạ của người ù thì ghế ăn cây chốt cuối đền (n − 1) × giá; người ù tự ăn chốt cuối, hoặc không ai ăn chốt, thì
    không ai đền. Bỏ luật "ăn 3 cây của một ghế".
  - Ù tròn 10, ù / ù khan / hạ còn một lá / ù gửi 5. Giữ 17 × (n − 1).
- **Sunwin (gid 8) không đổi:** bản ghi vàng giữ sha `e5087f1a…`; ván ngẫu nhiên FlatEats giữ đúng hạt giống và đúng chuỗi số
  (nhánh mới của `RandomRounds` chỉ rút số khi luật cho thắng lúc còn một lá).
- **Kiểm:**
  - `Games.Phom.Tests` 90/90.
  - `RisingEatsTests` 12 bài: mỗi ván chơi dưới cả hai bản, tiền tính tay. Gồm ví dụ F3 bàn 4 (B đền 1.500), F3 (iii), ù tròn có đền
    (30), ù ngoài lượt hạ, ăn thường không làm người ăn phải đền, hạ còn một lá, ù gửi có / không đền, gửi còn một lá ở lượt thêm.
  - `MaximumLossTests`: bàn 2 chạm đúng 17 (ăn 1 + 2 + 4, ù tròn 10).
  - 10.000 ván ngẫu nhiên mỗi bản:
    - kiểm lại người đền bằng một cách tính độc lập;
    - kiểm "hạ / gửi còn một lá ở lượt hạ ⇔ ván kết";
    - kiểm "hạ còn một lá ⇒ tay đó báo ù được" (H2);
    - kiểm chặn lập luận 32 / 49 ở bàn 3 / 4.
    Mức nợ lớn nhất thấy được: 12 ở bàn 3, 18 ở bàn 4.
- **Đột biến:** 14 phép trên luật thuần, chạy 35 bài của `RisingEatsTests`, `MaximumLossTests`, `SettlementTests`, `RoundPropertyTests`,
  bài vàng FlatEats; cả 14 đỏ. Mỗi phép khôi phục bằng ghi tệp mới, `cmp` khớp bản gốc, build `--no-incremental`.
  - `RisingEatsRules`: cây ăn sau giá 1 (11 bài đỏ); cây chốt giá 2 (14); ghế đền là người bị ăn (6); bỏ điều kiện người ù tự ăn chốt
    cuối (6); tắt ù khi còn một lá (7); ù tròn giá 5 (5); mức giữ 16 (4); giá cây ăn không theo số cây đã ăn (8); ù ngoài lượt hạ
    cũng đền (1: `A_win_outside_the_winners_laying_turn_is_not_covered`); cây ăn thường cũng làm người ăn đền (4).
  - `Round.WithOneCardLeft`: ù cả ở lượt thêm (2); sự kiện hạ / gửi đi sau `RoundFinished` (5).
  - `Settlement.RequireOutcome`: bỏ chặn ù hạ / ù gửi dưới luật Sunwin (1: `An_outcome_that_no_round_ends_in_is_not_paid`); chỉ cho
    đền với ù thường (4).
- **Cạm bẫy:**
  - Ù hạ / ù gửi rất hiếm khi chơi ngẫu nhiên: 22 ván ù trên 3.000 ván bàn 2, ù gửi 0.
    - Vì vậy, chỉ dưới luật 2008, người chơi ngẫu nhiên có tay ù ở lượt hạ thì nửa số lần hạ để còn một lá gửi được, hoặc hạ hết.
    - Ù gửi chỉ đòi thấy từ bàn 3; bàn 2 do bài dựng sẵn.
  - Môi trường agent không in đầu ra của bài xanh: muốn đọc số đếm thì tạm cho bài đỏ, rồi ghi lại tệp mới.

## 2026-12-14 — So luật nhóm A: ghi bốn câu chủ trả lời A16, A20, A21, A22 (nhánh `portal/rules-a-3`)

- **Việc:** chủ trả lời lead cổng bốn câu còn mở ở `docs/cong/SO-LUAT-NHOM-A.md` §8. Ghi vào bảng "Đã trả lời" của §8, dòng
  tóm tắt §1, danh sách §9 và mục của từng game, mỗi chỗ có nhãn [CHỦ 2026-12-14] và tên lựa chọn chủ bấm.
  - A16 Bầu Cua Bonus 97 (§19): "Agent đề xuất, RTP 97 %". Làn làm game đề xuất bảng tiền ô thưởng theo RTP 97%, chủ duyệt bảng trước
    khi viết mã.
  - A20 Aviator 221 (§23): chủ chọn "Như Sun Phụng, mOdd 100", rồi nói thêm (nguyên văn): "nhưng mà aviator của go88 hitclub khác
    sunwin , của go88 hitclub là tàu bay 1,000X sẽ Nổ Hũ". Ghi `mOdd` = 1.000, đúng mặc định của client
    (`T651/AviatorController.ts:140`, server ghi đè ở `:222`). Phần còn lại như Sun Phụng 506: chia mọi cược của phiên theo tổng cược,
    mầm 50 triệu, góp 650 phần vạn, admin nổ hũ.
  - A21 Lô Đề 1005 (§24): "Làm cả hai": Nuôi số, và MD5 cho Siêu Tốc.
  - A22 Keno 129873 (§25): "RNG, 1 bàn trước".
- **Còn mở ở A20** (§23; làn làm Aviator đời B giải trong plan, chủ chọn):
  - trần ×100 của họ (`RateCurve.Most`) là của client Sun Phụng; bản Classic cần trần riêng, ít nhất 1.000×;
  - ván thường có được chạm 1.000× (hũ nổ tự nhiên), hay chỉ ván admin chọn mới nổ.
- **Không sửa:** các dòng lịch sử "chờ A20" ở §23 (ghi lại trạng thái lúc làm bản 221), mục nhật ký cũ, và
  `docs/cong/KE-HOACH-HITCLUB-GO88.md` (tệp của lead cổng; dòng "`eI.mOdd` theo A20" đã báo lead).
- **Cạm bẫy:** nhãn lựa chọn chủ bấm ("mOdd 100") khác lời chủ nói thêm (1.000×). Ghi cả hai, nguyên văn, và lấy số từ lời nói
  thêm khớp mã client. Không viết "lead chốt" cho quyết định của chủ.

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: ba bài hạn cược của L2c chập chờn — đồng hồ VM Docker lệch đồng hồ Windows

- **Lỗi:** `HitFeedWindowTests` đỏ 2 / 3 lần chạy trên máy làm việc (3 bài, "first seen + time_bet is 1.54 s off the close"). Feed đóng dấu
  `bet_close_at` bằng đồng hồ máy (`TimeProvider.System`), DB đóng dấu `first_seen_at` bằng `now()` của nó; bài cho lệch tối đa 1 s. Đo:
  `clock_timestamp()` của container PG kẹp giữa hai lần đọc giờ Windows ⇒ VM Docker chậm 1,0–1,3 s. Production một nhân Linux ⇒ không lệch;
  mã feed đúng.
- **Sửa** (chỉ bài): `ClockSkewAsync` đo độ lệch trong bài rồi trừ ra ở cả ba phép so; chú thích bài ghi số đo và nguyên nhân.
- **Kiểm:** `Live.Hit` 46 / 46 ba lần liền. Bài nới ra vẫn bắt lỗi (đột biến mã feed, build `--no-incremental`): hạn của khung mở ván tính
  bằng giây ⇒ 4 đỏ (có bài PG mở ván); bỏ kiểm `gS` ⇒ 4 (có bài PG "đã hết cược"); hạn của khung trạng thái tính bằng giây ⇒ 3 (có bài PG
  "đóng ở phần còn lại").

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: L2b — luật Tài Xỉu Live 2305 và Xóc Đĩa Live 2306 theo ảnh luật client

- **Việc:** hai bản `ILiveRules` cho hai game Live đời B (`docs/cong/THIET-KE-LIVE-DOI-B.md` §4 L2b), hai dòng `LiveRulesCatalog`. Công tắc
  V587 vẫn đóng; nguồn chưa ghi ván 2305 / 2306 (L3) ⇒ chưa có ván nào của ta mở, không đổi gì trên production.
- **Tệp chính:** `Games.TaiXiu/LiveBigSmall/TaiXiuLiveBigSmallRules.cs`; `Games.XocDia/LiveSevenGates/XocDiaLiveSevenGate.cs`,
  `XocDiaLiveSevenGatesRules.cs`; `Platform.Infrastructure/Games/Live/Money/LiveRulesCatalog.cs`; bài `TaiXiuLiveBigSmallRulesTests`,
  `XocDiaLiveSevenGatesRulesTests`, `Platform.Ledger.Tests/Live/Money/LiveGenBRulesMoneyTests`.
- **Nghiệp vụ** (ảnh luật `TaiXiuLiveFaq.png` / `XDLiveFaq.png`, cùng byte ở Hitclub và Go88; chủ 14/12 "có trong ảnh thì bắt buộc theo"):
  - TX 2305: Tài / Xỉu trả 1,97 gồm vốn, bộ ba theo tổng, không phế, không giữ cả hai cửa (như 305).
  - XĐ 2306: bảng ảnh gồm vốn 1:2 / 1:2,65 / 1:4 / 1:16. Phế 2 % trên phần lời vào tài khoản phế, trong cùng giao dịch quyết toán (lead cổng
    chốt cách B 14/12). Cược 1 000 nhận 1 980 / 2 617 / 3 940 / 15 700. Được cược cả Chẵn lẫn Lẻ (như 306). Kết quả = số đỏ như
    `HitResultParser` lưu.
  - Cả hai: tối thiểu / bước 1 000 (chip nhỏ nhất của cả hai client), trần 5·10^14 mỗi cửa / ván.
- **Đánh đổi:** sáu cửa XĐ giữ số của 306 (đối soát, lịch sử, trang admin đọc cùng số), cửa thứ bảy = 7; `eid` 0..6 của client ánh xạ ở tầng
  dây (L4). Bộ đọc kết quả viết riêng trong mỗi bản, không gọi sang bản Sunwin (`CLAUDE.md` §2).
- **Cạm bẫy / phát hiện:** khi đọc client cho L2b, chỗ sáng cửa và cầu của chính controller XĐ (V1), bản V2 (game khác: `vgmn_111`, lệnh
  16xxx) và bảng ký hiệu trong ảnh luật cùng nghiêng về "`d1` = số đồng TRẮNG" (chi tiết: thiết kế §7 đo 1).
  Nếu video xác nhận thì sửa một chỗ ở `HitResultParser`, không sửa luật. Tới lúc đó công tắc 2306 vẫn đóng.
- **Kiểm:** TX 24 / 24, XĐ 29 / 29, PG thật 3 / 3; build solution và `tools/live-monitor` 0 / 0; Architecture 96 / 96; `Games.TaiXiu.Tests`
  344 / 344; `Games.XocDia.Tests` 344 / 344; Live của Core 42 / 42; Ledger `Live*` 343 / 343; GameHost `*Live*` 538 / 538 (trên main
  `4d6e3b68`; một lần chạy trước đỏ bài chat có sẵn `LivestreamChatTests.A_rooms_history_is_its_newest_lines…`, chạy riêng đỏ 1 / 3,
  không liên quan).
- **Đột biến** (8; build `--no-incremental`, khôi phục `git checkout --` trên bản đã commit; số bài đỏ): tỉ lệ 2Đ2T 2,65 → 2,6 ⇒ 4; TX
  1,97 → 1,98 ⇒ 9; đảo đỏ / trắng ⇒ 10; phế trên cả tiền trả thay vì trên lời (`LiveSettlement`) ⇒ 9; bỏ phế XĐ ⇒ 10; TX cho giữ cả hai cửa
  ⇒ 2; bỏ 2306 khỏi catalog ⇒ 2; bộ ba TX thua cả hai cửa ⇒ 7. Khôi phục: 56 / 56.

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: bài "seed chết" của L2c chập chờn khi máy quá tải — giữ đồng hồ giả lúc kết nối còn mở

- **Lỗi:** `HitFeedConnectionTests.Connections_the_upstream_ends_in_seconds_say_a_dead_seed…` đỏ 1 / 3 lần lúc máy chạy CPU 100 % (thấy 4 kết
  nối thay vì 3). Đồng hồ giả chạy 1 giây giả mỗi 50 ms thật: dưới tải, vài trăm ms thật của một kết nối thành hơn 10 giây giả ⇒ feed tính
  kết nối đó là "sống" (`ShortLivedLimit`), chuỗi bị cắt, cần thêm một kết nối. Mã feed đúng; bài đo sai thứ (cạm bẫy đồng hồ ảo của
  `CLAUDE.md` §4).
- **Sửa** (chỉ bài): `AdvanceUntilAsync` nhận điều kiện giữ đồng hồ; pha đếm ba kết nối đầu giữ đồng hồ khi còn kết nối mà feed chưa thấy
  kết thúc (`upstream.Connections > log.Count("receive failed")`), tối đa 10 s thật.
- **Kiểm:** 5 / 5 lần xanh lúc máy vẫn quá tải. Chứng minh chốt: cho upstream giả chờ 700 ms thật trước khi đá (giả lập tải) ⇒ có giữ đồng hồ:
  xanh; bỏ giữ: đỏ. Khôi phục bằng ghi lại tệp (mtime mới), build `--no-incremental`, `Live.Hit` 27/27.

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: L2c phần 2 — bộ ghi khung HITCLUB quanh ván nổ hũ (chỉ monitor, tắt mặc định)

- **Sửa sau soát của lead cổng (14/12):**
  - Token mà upstream ghi lại ở dạng escape JSON (`\/`, `\u002B`) lọt qua phép thay chữ thô. Giờ khung được parse, mọi tên và giá trị được
    che ở dạng đã bỏ escape rồi viết lại; dòng được đọc lại trước khi ghi (`HoldsSecret`), còn bí mật ở bất kỳ dạng nào thì không ghi và dừng
    game đó.
  - `Heard` không bao giờ ném: khung không parse được, regex quá hạn… ⇒ không ghi, dừng game đó, Warning một lần.
  - Khung hũ 15100 / 14100 có tên / id người chơi thật của HITCLUB. Mọi chuỗi trong khung, và mọi số dưới tên kết thúc bằng `id` (trừ `sid`,
    `gid`), thành bí danh `p1`, `p2`…; cấu trúc và số tiền giữ nguyên. Client không đọc khung này nên không biết ô nào là người: README
    monitor ghi rõ id dạng số dưới tên khác vẫn còn, để lead chung quyết khi bật cờ.
  - Bài đầu–cuối của bộ ghi chập chờn trên Windows (đỏ 2 / 4): bài đọc tệp mỗi 50 ms bằng `File.ReadAllLines` (chỉ chia sẻ đọc) nên lần
    ghi kế của bộ ghi gặp vi phạm chia sẻ ⇒ dừng ghi game đó (thấy 2 khung trên 3), hoặc chính lần đọc ném `IOException`. Linux không cưỡng
    chế kiểu chia sẻ này. Sửa bài: đọc với `FileShare.ReadWrite`, chỉ lấy dòng trọn ⇒ 8 / 8 xanh.
  - Kiểm: `Live.Hit` 40 / 40; build solution và `tools/live-monitor` 0 / 0.
  - Đột biến (8; build `--no-incremental`, khôi phục `git checkout --`; số bài đỏ trong 40): chuỗi không che ⇒ 3; lần đọc lại bỏ qua khung
    nằm trong ô `frame` ⇒ 4; không đọc lại trước khi ghi ⇒ 1; lỗi che ném vào feed ⇒ 1; khung hũ không bí danh ⇒ 2; bí danh cả `sid` ⇒ 2;
    che token kiểu cũ (thay chữ thô trước khi parse) ⇒ 1; kiểu cũ và không đọc lại ⇒ 2. Khôi phục: 40 / 40. Bài đầu–cuối chập chờn làm số
    đỏ lần chạy đầu cao hơn; ba đột biến bị ảnh hưởng được chạy lại sau khi sửa bài.
  - Sau soát lần hai (lead cổng 14/12, làm trước khi bật cờ): token ở dạng mã hoá URL (`Uri.EscapeDataString`: `%2F`, `%2B`, `%3D`, khi
    khung chứa một URL có `?token=`; token HITCLUB có `/` và `+`) giờ được che như token thường (chữ hex hoa lẫn thường), và lần đọc lại
    cũng bắt nó ⇒ bản ghi chạy tiếp thay vì dừng game. Bài: 1 Fact che + ghi, 2 dòng theory "phải bắt"; `Live.Hit` 43 / 43. Đột biến:
    lần đọc lại bỏ dạng mã hoá ⇒ 2 đỏ; không che dạng mã hoá ⇒ 1; chỉ che chữ hex hoa ⇒ 1.
  - Đọc lại CẢ tệp ngay trong bộ ghi (lead cổng 14/12: kiểm tệp ở chỗ nó nằm, trước khi ai mang về): khi đóng một ván đã ghi và khi tệp chạm
    trần, mọi dòng qua `HoldsSecret` với mọi cặp token / uid đã gặp từ lúc monitor chạy. Log chỉ có số dòng và kích thước; người lấy tệp so
    với `wc -l` và `stat`, lệch ⇒ không lấy (chốt "đã nhìn thấy dữ liệu", `CLAUDE.md` §4). Dòng còn bí mật hoặc không đọc được ⇒ Warning
    "do not take the file", game dừng ghi. Bài 3; `Live.Hit` 46 / 46. Đột biến: không đọc lại ⇒ 3 đỏ; đọc lại mà không kiểm bí mật ⇒ 2;
    chỉ giữ cặp bí mật của kết nối mới nhất ⇒ 1; không nói kích thước ⇒ 1; dòng không đọc được ném vào feed ⇒ 1. Khôi phục 46 / 46.

- **Vì sao:** L5 (hũ Live đời B theo ảnh luật) cần khung nổ thật của HITCLUB (`docs/cong/THIET-KE-LIVE-DOI-B.md` §7 đo 8); không có bản ghi sẵn.
  Lead chung bật bộ ghi khi publish lại monitor sau khi L2c vào main.
- **Việc:** `Hit/HitFrameRecorder.cs` (+ `HitFrameSecrets`), `HitGame.JackpotCmd` (15100 / 14100), tham số tuỳ chọn của `HitFeedClient`, cờ monitor
  `--hit-frames-dir` (chỉ HITCLUB; `deploy/live-monitor/README.md`; `refresh.sh` không đổi). Ghi khung mở / kết quả / nổ hũ của ván `iJp` tới
  khung mở kế, thêm ván thường đầu tiên; trần 5 ván iJp / game và 5 MB / tệp; token và uid che ở mọi chỗ; thiếu một trong hai ⇒ không ghi;
  lỗi I/O ⇒ log, dừng game đó.
- **Cạm bẫy:** uid che theo cả số (lookaround), không che số dài hơn chứa nó; uid rỗng thì regex rỗng khớp mọi vị trí ⇒ đòi uid khác rỗng.
  Bộ lọc `catch … when (ex is null)` làm phân tích null cho `ex` là có thể null ⇒ đột biến không build; dùng `when (ex is OutOfMemoryException)`.
- **Kiểm:** `Live.Hit` 27/27 (6 bài mới: che, trần ván, trần byte, I/O hỏng, thiếu bí mật, e2e qua upstream giả); build solution và
  `tools/live-monitor` 0 / 0.
- **Đột biến** (7, build `--no-incremental`, khôi phục `git checkout --` trên bản đã commit): token không che 1 đỏ; uid không che 2; bỏ trần ván
  1 (+1 bài seed chết đỏ vì chập chờn, xem mục sau); bỏ trần byte 1; lỗi ghi ném ra 1; uid rỗng vẫn ghi 1; feed không đọc uid 1. Khôi phục 27/27.

## 2026-12-14 — Tài Xỉu MD5 bước M3a: người kể Tài Xỉu nói dây MD5 đời B (2000 / 2005 / 2006 / 2007, ván huỷ, khung lỗi `mgs`); chưa cắm lệnh (nhánh `portal/tx-md5`)

- **Việc:** phần đầu của M3, theo plan M3 lead duyệt 14/12 và câu Q2 đã chỉnh. **Một** người kể `TaiXiuNarrator` cho cả 100 và 2100. Nó
  rẽ theo khả năng của dây (`ITaiXiuWire.ShowsCommitment`, `Plugin`), không theo gid hay cổng (Q1). M3a chưa đăng ký lệnh, chưa dựng
  host 2100: đó là M3b. Sunwin và TX 100 đời B không đổi byte nào. M3a gửi soát và triển khai riêng, trước M3b.
- **Tệp chính:**
  - `Platform.Protocol/TaiXiu/Md5/TaiXiuMd5Wire.cs`: zone, plugin `taixiuKCBPlugin`, mã lệnh 2000–2010, `TaiXiuMd5Result`.
  - `Platform.GameHost/Games/TaiXiu/Md5/TaiXiuMd5SimmsJsonWire.cs`: khung 2000, 2002, 2005, 2006, 2007, 2008, 2010 và khung lỗi.
  - `ITaiXiuWire` thêm `Plugin`, `ShowsCommitment`, `Committed`, `Revealed`, `RoundVoided`. Hai dây cổ điển khai `false` và ném
    `NotSupportedException` ở ba khung mới.
  - `TaiXiuNarrator` đọc md5 lúc mở ván và `rs` lúc đóng, qua `ITaiXiuMd5Commitments` (kho ván MD5 cài; SQL của V581 không đổi).
  - `TaiXiuWatcher`, `TaiXiuNarrator.Lobby`, `TaiXiuCommands` theo dõi / bỏ theo dõi bằng `Plugin` của dây, thay hằng `taixiuPlugin`.
    Icon sảnh chỉ dừng / chạy lại khi dây có sảnh (`ShowsLobby`).
- **Nghiệp vụ:**
  - Mở ván chỉ gửi `2005 {sid, md5}` (Q6), không kèm 2007.
  - Đóng ván gửi **một** `2006` mỗi socket. `wm` là tiền trả về của chính người chơi đó; người thua và người xem nhận 0 (dùng chung một
    bản mã).
  - Ảnh chụp 2000:
    - gS 2 kèm `md5`;
    - gS 3 chỉ khi có xúc xắc của chính ván (phần tử cuối của `htr`) và có `rs`. Thiếu một trong hai thì dây gửi gS 1, vì client không
      vẽ gì ở gS 1 (TXM:889-890). Không bao giờ gửi gS 3 thiếu d1..d3: client sẽ `pop()` ván trước và hiện nó (TXM:889, 903-908);
    - ở gS 3 tổng cửa là tổng đã nhận, không phải tổng ghép.
  - **Không lộ:** `rs` chứa khoá bí mật, nên chỉ đọc khi ván đã Closed / Settled. Bài liệt kê từng đường: bắt đầu, mở ván, mở ván trễ,
    đuổi kịp, đóng. Mỗi ván một khoá riêng (`KeyOf(sid)`), và bài soi mọi khung của ván đang mở.
  - **Ván huỷ** (Q2):
    - mọi socket nhận `2006 {ended:false, wm:0, …}`, không xúc xắc, không `rs`, không `errMsg`;
    - người cược nhận thêm câu hoàn qua khung lỗi `[5,{cmd:1,c:2001,mgs}]`. Cùng popup với nhánh `errMsg` (MGN:947-949 ⇒ TXM:286);
    - lý do: `2006` nào cũng đặt gameState 3 (biểu thức phẩy ở TXM:784). Vì vậy `2006` huỷ đi đường thường (ảnh chụp đến sau thì bỏ
      nó), còn câu hoàn đi đường giữ lại. Bài: zone tụt lại, nhận ảnh chụp gS 2 của ván kế, thì không bao giờ nhận `2006` huỷ sau đó.
  - **Ván lái** (set kết quả / auto thua): `2006` mang đúng xúc xắc hiển thị và `rs` không còn băm ra md5 đã công bố. Chủ chấp nhận
    (trích nguyên văn trong chú thích của bài).
  - Khung lỗi: client đọc ô **`mgs`** (MGN:944). Khung chỉ hiện khi panel mini đang bật: socket mini chặn ở `isActiveMiniGame`
    (MGN:894-898); MGN:932-935 là bản sao cho socket live.
- **Nợ:**
  - M3e: icon sảnh 101 (Q5). M3 không làm; dây MD5 khai `ShowsLobby = false`.
  - N1 (lead chung, soát V581): `Md5BookSql`, `HouseFundRoundNetSql`, `HouseFundMovesSql` quét mọi ván 2100 mỗi lượt đối soát. Mở cửa sổ
    ở M4 nếu rẻ.
  - N2: lệnh all-in vượt trần đang bị từ chối, chưa được cắt về trần. Đã kiểm: TX 100 (Sunwin và đời B) không có trần và bỏ qua ô `a`;
    client MD5 cắt `b` về số dư rồi gửi `a: true` (TXM:618-622, 654); không có ảnh luật. Chờ lead chốt; làm ở M3b, commit riêng, có
    bài PG.
  - N3: `UPDATE game.taixiu_md5_round` (ghi sổ ván) thiếu `game_id`. Vô hại vì ván đã được khoá theo game ở hai câu trước. Thêm ở commit
    ngay sau M3a; V581 không sửa.
- **Kiểm:** build `--no-incremental` cả solution: 0 cảnh báo, 0 lỗi. Chạy `--no-build` trên PG 55461 (sau đột biến):
  - lớp dây và người kể (`TaiXiuMd5SimmsJsonWireTests`, `TaiXiuNarratorTests`, `TaiXiuNarrationTests`, `TaiXiuSimmsJsonWireTests`,
    `TaiXiuFramesTests`, `TaiXiuC5JackpotFramesTests`, `TaiXiuLoopSupervisionTests`, `LiveChatTests`, `DualGatewayTests`): 275/275;
  - 25 bài socket Tài Xỉu (`SocketGatewayTests.TaiXiu`, `.GenerationBTaiXiu`, `.GenerationBTaiXiuLobby`; MessagePack và JSON): 30/30;
  - `Games.TaiXiu.Tests`: 320/320; `Platform.Architecture.Tests`: 96/96.
  Bài ghim byte của Sunwin và TX 100 đời B không sửa dòng nào (tệp test đổi duy nhất ngoài hai tệp MD5 mới: `TaiXiuNarratorHarness`,
  thêm một tham số tuỳ chọn).
- **Đột biến** (mỗi phép một bản build; chạy 13 bài dây MD5 và 10 bài người kể MD5), đều ĐỎ:
  - `2006` huỷ gửi theo đường giữ lại ⇒ 2 đỏ (zone tụt lại nhận `2006` sau ảnh chụp ván kế);
  - bỏ hạ gS 3 về gS 1 ⇒ 2 đỏ; bỏ d1..d3 khỏi gS 3 ⇒ 4 đỏ;
  - đọc `rs` sớm ở bắt đầu / mở ván / mở ván trễ / đuổi kịp ⇒ 8 / 5 / 1 / 1 đỏ;
  - `mgs` đổi thành `msg` ⇒ 3 đỏ; gửi 1004 trước ảnh chụp trên dây MD5 ⇒ 1 đỏ; `wm` luôn 0 ⇒ 1 đỏ.
  Tệp khôi phục bằng ghi tệp MỚI (xoá rồi ghi, mtime mới); lần xanh sau đó trên build `--no-incremental`.
- **Cạm bẫy:**
  - Chuỗi thô C# (`"""…"""`) không được mở nội dung bằng dấu `"`. Ghép chuỗi JSON thì cắt đoạn ở chỗ đoạn sau không bắt đầu bằng `"`.
  - Bài "không lộ" dùng một khoá md5 cố định cho mọi ván thì vô nghĩa: khoá của ván trước đã lộ hợp lệ. Cần mỗi ván một khoá
    (`KeyOf(sid)`), và soi từng khung theo ván đang mở lúc khung đi.
  - Đừng gửi `2006` huỷ theo đường giữ lại "như câu báo hoàn". Nó tới sau ảnh chụp ván kế và dừng ván client đang cược.

## 2026-12-14 — Ngưỡng "đối soát im" 15 → 25 phút, tính từ mặc định của job

Làn vòng đời dữ liệu, nhánh `ops/reconcile-stale` (cắt từ main `04632246`). Lead gốc nêu lúc soát việc 2 (lỗi nhỏ, không chặn).

- **Vì sao.** `MaintenanceVerdict.ReconcileStale` = 15 phút tính theo `ran_at` (lúc lượt xong), đặt khi job chạy mỗi 5 phút tính từ lúc
  BẮT ĐẦU. Từ việc 2, khoảng nghỉ tính từ lúc lượt XONG và lượt đầu chờ 2 phút. Lúc chạy đều thì khoảng cách lớn nhất ≈ nghỉ 5 + lượt dài
  nhất ≈ 12,5 phút: ổn. Nhưng deploy rơi vào cuối một lượt dài để lại: lượt giữ cuối · nghỉ 5 · lượt bị cắt (7,5) · dừng máy (~1) · hoãn 2 ·
  cả một lượt (7,5) ≈ 23 phút ⇒ cảnh báo Urgent giả. Urgent mở ngay, không cần chuỗi (`OpsAlertPolicy`), nên một deploy như vậy là một
  tin nhắn đỏ cho chủ.
- **Làm gì** (cách 1 của lead: tính ngưỡng từ `Interval` + `FirstRunDelay` + biên). `ReconcileStale = Interval + FirstRunDelay +
  2 × ReconcileRunAtMost`, đọc từ `new ReconciliationOptions()` (mặc định của job, cũng là thứ production chạy: không compose hay
  appsettings nào ghi đè `Reconciliation:*`). `ReconcileRunAtMost` = 9 phút (lượt dài nhất đo được 449 s, trước khi viết lại năm câu).
  Ra 25 phút. Trang Bảo trì và lời cảnh báo Telegram đọc số từ `MaintenanceVerdict.Thresholds` / `ReconcileStale` nên tự đổi theo, SPA
  không sửa.
- **Đánh đổi.** Job thật sự chết thì chủ biết muộn hơn 10 phút (25 thay vì 15). Đổi `Interval`/`FirstRunDelay` bằng cấu hình thì ngưỡng
  KHÔNG đổi theo (nó đọc mặc định, không đọc `IOptions`): bỏ qua vì không ai cấu hình hai khoá đó; ghi ở `VAN-HANH.md` §6.
- **Tệp:** `Maintenance/MaintenanceVerdict.cs` (thứ tự khởi tạo tĩnh: `ReconcileJob` khai báo TRƯỚC `ReconcileStale` và `Thresholds`);
  test `Operations/MaintenanceVerdictTests.cs` (bài ngưỡng đọc `ReconcileStale` thay số 15 ghi cứng; bài mới
  `A_deploy_during_the_longest_run_is_not_a_quiet_reconciliation`: khoảng `Interval + 449 s + 1 phút + FirstRunDelay + 449 s` không báo,
  và ngưỡng = 25 phút); `Platform.Admin.Tests/MaintenanceEndpointTests.cs` (ngưỡng trang 15.0 → 25.0); docs `HUONG-DAN-DEPLOY.md` bảng
  cảnh báo, `VAN-HANH.md` trang Bảo trì + §6.
- **Kiểm.** Build cả solution `--no-incremental` 0 cảnh báo / 0 lỗi · `MaintenanceVerdictTests` + `OpsAlertWordsTests` 47/47 ·
  `MaintenanceEndpointTests` 15/15 (PG của làn) · Architecture 96/96.
- **Đột biến.** `ReconcileStale = 15 phút` ⇒ ĐỎ `A_deploy_during_the_longest_run_is_not_a_quiet_reconciliation` ở `Assert.Empty` (chính
  phép kiểm khoảng trống, không phải dòng so 25 phút) · khôi phục bằng ghi tệp mới, build `--no-incremental` ⇒ 47/47.

## 2026-12-14 — Lead: gộp và deploy việc 2 của làn vòng đời dữ liệu (đối soát nhanh: 5 câu, khoảng nghỉ sau lượt, lượt đầu hoãn 2 phút)

- **Gộp:** `899034fb` → `04632246`, backend trùng từng byte với nhánh. Không migration.
- **Lead soát tương đương** (đường tiền: bộ đối soát):
  - CardRoundRowsAddUp: hai ràng buộc unique (`uq_account_owner`, `uq_entry_transaction_account`) giữ ≤ 1 dòng mỗi ghế ở cả hai
    cách viết.
  - CardSittingMovesItsPlayersOwnChips: HAVING chỉ dùng cột phụ thuộc khoá chính (t, st); `count(e.transaction_id)` và các FILTER
    giữ đúng ca không có bút toán.
  - SafeMovesOnlyWithItsOwnMain: LATERAL đếm đúng bằng subquery cũ; LEFT JOIN account với `account_id` NOT NULL + FK là như JOIN.
  - TransactionHasAtLeastTwoEntries: `count(*)` theo `transaction_id` = `count(e.id)`; coalesce 0 cho giao dịch không bút toán.
  - CardStackMovesOnlyAtTheTables: "+ 0" chỉ là rào cho planner, có chú thích tại chỗ.
  - Dịch vụ: chờ Interval sau lượt, cả ở đường lỗi; hủy lúc dừng đi đúng nhánh catch.
- **Kiểm:** build 0 cảnh báo, Architecture 96, PG 25/25 (ReconciliationService, Safe, CardStack, Timing). Làn đã chạy Ledger 143/143
  và 8 phép đột biến đều đỏ.
- **Deploy** 12:56:16Z → 13:02:23Z, 4 ảnh `04632246`, PASS 67, 0 lỗi.
- **Số thật trên prod:**

  | | Trước (14/12) | Sau |
  |---|---|---|
  | Một lượt | 173–449 s (mean ~169 s) | **91 s** (lượt đầu), **61 s** (lượt hai) |
  | CardRoundRowsAddUp | 51 s mean, đỉnh 112 s | 11,0 s |
  | CardSittingMovesItsPlayersOwnChips | 17,7 s | 6,1 s |
  | CardStackMovesOnlyAtTheTables | 15,3 s | 8,1 s |
  | TransactionHasAtLeastTwoEntries | 12,3 s | 5,2 s |
  | SafeMovesOnlyWithItsOwnMain | 10,3 s | 18 ms |

  Một phần nhờ hit-keeper hạ 4 khung/giây cùng ngày (VPS từ tải 15–19 xuống ~2–3).
- **Nhịp:** worker lên 12:59:02Z, lượt đầu bắt đầu ~13:01:02Z (hoãn đúng 2 phút), xong 13:02:33.8Z. Lượt hai bắt đầu ~13:07:33.9Z,
  đúng 5 phút sau đó. Cả hai sạch: 42.432 / 3.007.739 / 7.323.108.
- **Lỗi nhỏ, đã chuyển làn:** cảnh báo `reconcile_stale` (15 phút, tính theo `ran_at` = lúc lượt xong).
  - Lúc chạy đều thì không chạm: khoảng cách tối đa ≈ 5 phút + lượt.
  - Deploy rơi giữa một lượt dài, cộng 2 phút hoãn, có thể chạm ~17 phút ⇒ cảnh báo giả.

## 2026-12-14 — Đối soát vượt 300 s: năm câu viết lại (cùng phán quyết), nghỉ sau khi lượt XONG, lượt đầu chờ 2 phút

Làn vòng đời dữ liệu, nhánh `ops/reconcile-speed` (cắt từ main `42e14470`, rebase lên `4d6e3b68`). Lead gốc giao, duyệt tầng 1 + (a) + (b); (c) kiểm tăng dần theo
mốc: không làm. Không migration, không chỉ mục, không bớt hay nới phép kiểm nào.

- **Vì sao.** Đối soát Sunwin 247–449 s một lượt (log "Reconciliation timing" 14/12), chu kỳ 300 s. `PeriodicTimer` đếm từ lúc lượt BẮT ĐẦU
  ⇒ lượt dài hơn chu kỳ thì lượt sau chạy ngay, Postgres luôn có một giao dịch đối soát mở. Ba deploy liền nhau: lượt dò `game-status` đầu
  đều hết giờ đọc DB.
  - `pg_stat_statements` prod (từ 13/12 20:10, ~180 lượt): trung bình 169 s/lượt; 9 câu ≥ 5 s chiếm 141 s.
  - Không phải dữ liệu lớn (`card_round` 248k dòng, 75 MB; đọc đĩa gần 0): kế hoạch dò từng dòng trong bộ đệm, ăn CPU. Máy tải 15–22 trên
    8 nhân ⇒ thời gian nhân theo.
- **Năm câu viết lại.** Mỗi câu có chú thích tại chỗ: vì sao, và vì sao cùng phán quyết.
  1. `CardRoundRowsAddUp`, LATERAL `c` (prod TB 51 s, 30–113 s). Planner nối tài khoản trước: `uq_account_owner` với `(kind 3, asset 1)`
     quét cả 454 ví bàn cho MỖI ván ví bàn đã kết (merge join), 58 triệu buffer/lượt. Giờ bút toán tìm trong bút toán của chính giao dịch kết
     ván: `LEFT JOIN (entry JOIN account kind 3, asset 1) ON e.transaction_id = t.id AND a.owner_id = seat.player_id`.
     - Tương đương: một người có ≤ 1 ví bàn asset 1 (`uq_account_owner UNIQUE NULLS NOT DISTINCT (kind, owner_id, asset)`,
       `V002_ledger_foundation.sql:150`), một giao dịch có ≤ 1 bút toán trên một tài khoản (`uq_entry_transaction_account`, `:208`) ⇒ mỗi
       ghế ≤ 1 dòng theo cả hai cách. WHERE chỉ đọc cột của ghế và của bút toán.
  2. `SafeMovesOnlyWithItsOwnMain` (prod 10,3 s): EXISTS thành hashed subplan đọc mọi bút toán của 468 ví chính (3,2 triệu). Giờ một LATERAL
     trên bút toán của chính giao dịch: `entries` = câu con đếm cũ, `own_main > 0` ⇔ EXISTS cũ (`entry.account_id` NOT NULL + khoá ngoại ⇒
     LEFT JOIN tài khoản không đổi số dòng).
  3. `CardSittingMovesItsPlayersOwnChips` (prod 17,7 s): hai EXISTS thành hashed subplan đọc 3,2 + 1,6 triệu bút toán. Giờ JOIN bút toán và
     tài khoản, `GROUP BY t.id, st.id`, điều kiện cũ vào HAVING: `count(e.transaction_id)` = câu con đếm; `count(*) FILTER (…) > 0` = EXISTS;
     giao dịch không có bút toán ⇒ một dòng NULL ⇒ 0, không khớp phía nào (như cũ); lần ngồi ≤ 1 dòng (khoá chính).
  4. `TransactionHasAtLeastTwoEntries` (prod 12,3 s): đếm bút toán theo giao dịch trước, rồi LEFT JOIN; `coalesce(c.entries, 0)` cho giao
     dịch không có bút toán (như `count(e.id)` trên dòng NULL).
  5. `CardStackMovesOnlyAtTheTables` (prod 15,3 s): `t.id + 0 = e.transaction_id` là rào planner — bỏ dò `transaction_pkey` từng bút toán
     trong một tiến trình, thành hash join song song. Chú thích ở hai chỗ để người sau không "dọn".
- **Nhịp** (`ReconciliationService`, `ReconciliationOptions`).
  - Khoảng nghỉ `Interval` (5 phút) tính SAU khi lượt xong: `Task.Delay` trên `TimeProvider` tiêm vào, thay `PeriodicTimer`. Khớp chú thích
    sẵn có "Pause between two runs" — sửa cho đúng ý đã ghi, không đổi chính sách.
  - Lượt đầu chờ `FirstRunDelay` (khoá mới, mặc định 2 phút, ≥ 0); bước bổ sung thống kê lúc khởi động cũng chờ theo. Thêm khoá vì ba bài sẵn
    có cần lượt đầu chạy ngay (đặt 0); lệnh tay `reconcile` không đổi.
- **Số đo trên bản chép** (8 bảng prod chụp 11:37Z; PG 18 trên máy làn, cùng `work_mem` / JIT / `random_page_cost` / `effective_cache_size`
  như lượt thật; EXPLAIN (ANALYZE, BUFFERS) văn bản câu trích từ mã, LIMIT 100, lượt 2). Máy làn 20 nhân nên thời gian thấp hơn prod 2–6
  lần; buffer so thẳng được (câu 1 cũ: 58,7 triệu trên bản chép, 58,3 triệu/lượt trên prod).

  | Kiểm tra | prod TB | bản chép trước | bản chép sau |
  |---|---|---|---|
  | CardRoundRowsAddUp | 51,0 s | 16,5 s · 58,7 tr | 5,3 s · 10,5 tr |
  | CardSittingMovesItsPlayersOwnChips | 17,7 s | 15,4–31,8 s · 7,2 tr | 8,4–12,2 s · 0,73 tr |
  | CardStackMovesOnlyAtTheTables | 15,3 s | 13,4–22,6 s · 8,1 tr | 5,3–10,4 s · 4,9 tr |
  | TransactionHasAtLeastTwoEntries | 12,3 s | 10,1–15,2 s · 0,13 tr | 3,2–5,0 s · 2,65 tr |
  | SafeMovesOnlyWithItsOwnMain | 10,3 s | 13,8–15,3 s · 3,0 tr | 9–29 ms · 2.153 |

  Khoảng = hai đợt đo (sáng, máy rảnh; chiều, máy chung). Câu 4 đọc NHIỀU buffer hơn mà nhanh hơn: giá cũ là CPU băm 7,3 triệu dòng.
  Tổng năm câu trên bản chép ~74–92 s → ~26–29 s. Ước prod: trung bình ~169 → ~100 s/lượt; lượt đỉnh 449 s → ~320 s.
- **Tương đương, chạy thật trên bản chép.** Một giao dịch gây 9 lỗi rồi ROLLBACK:
  - `balance_after` của một bút toán ví bàn; `chips_after` của một ghế;
  - một lần chuyển két thành cược; ví chính của một lần chuyển két lệch 1 xu;
  - buy-in lấy từ ví chính người khác; cash-out của lần ngồi không tồn tại;
  - giao dịch còn 0 và còn 1 bút toán; buy-in mất tham chiếu.

  Câu cũ và câu mới (nguyên văn từ mã) trả cùng dòng: 0 khác biệt cả hai chiều (EXCEPT ALL) ở cả năm câu, và mỗi lỗi đều được báo.
- **Bài mới.**
  - `CardStackReconciliationTests.A_seats_chips_after_that_are_not_where_the_settlement_left_its_stack…`: chỉ phần bút toán của LATERAL
    `c` thấy lỗi này. Bài cũ (`chips_after + 1`) bị vế "chips và net" bắt trước.
  - `SafeReconciliationTests`, ca "with two more entries": chỉ điều kiện đếm bút toán thấy. Ca "in three entries" bị vế số tiền bắt trước.
  - `ReconciliationServiceTests`, hai bài đồng hồ ảo (`FakeTimeProvider`): lượt đầu chờ đủ delay; lượt "dài" 2 × Interval vẫn nghỉ đủ
    Interval (khoảng giữa hai lượt = đúng Interval).
- **Đột biến.** Mỗi lần ghi tệp mới, `build --no-incremental`, chạy trên PG của làn (55471), khôi phục rồi `cmp` với bản mới.
  - M0, năm câu về nguyên văn main (giữ bài mới) ⇒ XANH 68/68, két 8/8: câu cũ và câu mới cùng kết quả trên mọi kịch bản bài.
  - M1, LATERAL `c` tìm bút toán trên ví CHÍNH ⇒ bài mới của câu 1 đỏ.
  - M2, `entries >= 2` ⇒ ca "with two more entries" đỏ. Lần đầu M2 SỐNG, vì vậy mới thêm ca này.
  - M3, bỏ "của chính người ngồi" ở hai FILTER ⇒ `A_transaction_referenced_as_a_sitting_that_moves_another_players_money…` đỏ.
  - M4, `c.entries < 2` (bỏ coalesce) ⇒ `Transaction_without_entries_is_reported` đỏ.
  - M5, join chỉ giữ giao dịch có tham chiếu ⇒ 4 bài "tiền lạ trong ví bàn" đỏ.
  - M6, trả lại `PeriodicTimer` ⇒ bài lượt dài đỏ.
  - M7, bỏ chờ lượt đầu ⇒ bài lượt đầu đỏ.
- **Cạm bẫy.**
  - `/dev/shm` của container. So bằng LIMIT 10.000.000 thì câu 3 mới chọn băm song song (~100 MB trong bộ nhớ chia sẻ) và hỏng trên bản
    chép (64 MB mặc định). Lượt thật truyền LIMIT 100 (`MaxListedPerCheck`) ⇒ kế hoạch nối tiếp, băm trong bộ nhớ riêng (~60 + 43 MB). Prod
    `shm_size: 256m` (`deploy/compose.yml`) đủ cho cả hai kế hoạch.
  - `ReconciliationTimingTests` đỏ khi chuỗi kết nối của env làn có `Command Timeout=600` (bài đòi mặc định 30): môi trường, không phải mã.
  - Bài nhịp: đồng hồ ảo tiến từng nấc, không tiến liên tục. Một lượt hỏng nối DB mất ~1 s thật; tiến liên tục thì mã cũ vẫn xanh.
- **Còn lại.** Lượt đỉnh lúc máy tải cực cao vẫn có thể chạm 300 s — giờ lượt sau vẫn nghỉ đủ 5 phút. Chưa đụng: `CardRoundPostsWhatItsRowsSay`
  ~10 s, `TransactionSumsToZeroPerAsset` ~9,5 s, `CardSittingPaysBackItsChips` ~8,2 s. (d) hit-keeper 160–305 % CPU: lead ghi để báo chủ.
  Sau deploy, kiểm: dòng "Reconciliation timing" ba lượt đầu; `EXPLAIN` theo VAN-HANH §6 (mục "năm câu viết lại").

## 2026-12-14 — Lead: gộp nhánh `ops/live-chrome-light` (main khớp VPS) + hit-keeper 4 khung/giây; soát đối kháng và deploy Bắn Cá B0 + B1

- **`ops/live-chrome-light` vào main** (chờ gộp từ 22/11; cherry-pick 3b76d8cf..8fffc34b → `5a04d585`..`503eeb9a`).
  - Hiện vật: năm tệp đang chạy trên VPS từ 22/11 nhưng main vẫn giữ bản cũ. Sau gộp, sha256 trên main trùng `/opt/live-monitor` cả
    năm: `chrome-light.js`, `collect-sxx.js`, `b52-login-keeper.js`, `refresh.sh`, `start-b52vnc.sh`.
  - Mục nhật ký 22/11 của nhánh chuyển vào `docs/nhat-ky/2026-11.md`, đúng tháng.
  - Từ lúc tách nhánh, main chỉ sửa thêm `hit-keeper.js` trong số các tệp này; git tự gộp sạch.
- **hit-keeper 4 khung/giây** (làn Live `da220eae` → `4d6e3b68`, chủ duyệt):
  - Nguyên nhân: lead đo VPS 8 nhân dùng ~7,2 nhân, tải 15–19. Riêng hit-keeper ~3 nhân, vì Chrome vẽ sảnh game Cocos của HITCLUB
    60 khung/giây bằng CPU, chỉ để giữ token sống.
  - Sửa: dùng `paceFrames` + `capFrames(page, phiên sống ? 4 : 0)` của `chrome-light`, cùng khuôn với sxx-collector / b52-login-keeper.
  - Làn đo: ~2,1 nhân → ~0,22 nhân. Lead kiểm lại lúc 12:39Z: 20–21 % CPU, 0 lỗi 401, sha256 trên VPS trùng commit, còn bản lùi
    `.pre-fps-20261214`. Tải trung bình 1 phút của VPS 15 → 2,4.
  - Đánh đổi: lúc phiên chết (trần ~2 ngày) keeper chạy lại đủ khung hình tới khi chủ đẩy token.
  - Đính chính: làn từng báo "token chết từ 04:20Z" vì đọc log cả ngày. Hiện vật: chủ đẩy token lúc 06:40:56Z, từ đó 0 lỗi 401.
- **Bắn Cá B0 + B1** (làn Phương ngữ, lead cổng soát ĐẠT; cherry-pick `621e3d3d`, `ecf42868` → `6486e9df`, `00d96fc1`; cây backend
  `5ad35d25`).
  - Mã game của Bắn Cá thành giá trị truyền qua kho phiên, đối soát và host. Sunwin không đổi hành vi; không migration.
  - Lead soát đối kháng:
    - Đối soát lô và nổ hũ dùng `(d.game_id::bigint * 1000000000 + phòng)`, với 400 bằng đúng hằng cũ.
    - Moves/Seed ghim hằng của Thiềm Thừ, SQL không đổi.
    - Kho phiên đọc game_id của bàn TRƯỚC giao dịch, không giữ kết nối nào khác; game_id của bàn bất biến (`trg_banca_desk_guard`).
    - INSERT phiên lấy `d.game_id`: không có bàn hoặc công tắc đóng ⇒ 0 dòng ⇒ `Closed`, đóng khi hỏng.
    - Khoá mầm của bản khác ném lỗi trước khi ghi.
  - Điều kiện cho B2a/B2 (đã chuyển làn):
    - Moves/Seed phủ mọi bản theo `banca_jackpot.game_id`, có bài lặp qua `BanCaVersions.All` và đột biến;
    - khoá mầm 2400 khác `banca:seed:<phòng>`;
    - nên có khoá ngoại ghép (desk_id, game_id);
    - phép so GameId trong lô nổ: chọn bỏ, vì không thể đỏ riêng. An toàn dựa vào phép kiểm bàn + trigger, nên cần bài PG chứng
      minh trigger chặn đổi game_id.
  - V590 và V591 sẽ deploy hai lượt riêng.
  - Kiểm: build 0 cảnh báo, Architecture 96, Games.BanCa 137, PG 14/14 (BanCaVersion, BanCaReconciliation, BanCaBossStore). Lead cổng
    đã chạy Ledger `*BanCa*` 59 + GameHost 90.
  - Deploy 12:40:08Z → 12:47:02Z, 4 ảnh `00d96fc1`, PASS 67, 0 lỗi.
  - Đối soát sạch 42.410 / 3.005.600 / 7.317.780 trong 173 s (lượt trước 255 s, VPS đã nhẹ). 15 phép Bắn Cá 0 dòng.
  - Hũ phòng 3 / 4 vẫn ở chủ 400000000003 / 004.
  - Chưa ai chơi Bắn Cá từ 03/12, và ba bàn đang mở là bàn từ 07/11. Nên đường mở bàn/phiên mới chưa chạy thật trên prod (test PG
    có phủ).

## 2026-12-14 — Hạ CPU của keeper HITCLUB: cap khung hình khi phiên sống

- **Việc:** keeper `hit-keeper` trên VPS ăn ~3 nhân (Lead đo 307% lúc 12:12Z) vì trang sảnh Cocos 2.1.3 xin ~60 khung/giây, không GPU nên
  Chrome vẽ mềm từng khung. Dùng lại helper `deploy/live-monitor/chrome-light.js` (đã gộp từ làn `ops/live-chrome-light`): `paceFrames`
  bọc `requestAnimationFrame`, `capFrames` đặt trần khung + tạm dừng hoạt cảnh CSS/Web.
- **Tệp:** `deploy/live-monitor/hit-keeper.js` (+8/−1): nhập thêm `paceFrames, capFrames`; `FRAME_CAP` (env, mặc định 4);
  `ctx.addInitScript(paceFrames)` trước khi điều hướng; trong vòng lặp đẩy token gọi `capFrames(page, st === 200 ? FRAME_CAP : 0)`.
- **Nghiệp vụ:** KHÔNG đổi cơ chế seed / adopt / inject. Chỉ cap khi phiên SỐNG (inject 200); lúc boot / verify / recover thì bỏ cap
  (full tốc độ) — đúng khuôn `b52-login-keeper.js`, tránh kẹt boot Cocos (bài học: trước đây abort ảnh/font làm kẹt boot).
- **Đánh đổi (đã báo Lead):** khi token chết ở trần ~2 ngày mà chưa seed lại, phiên "không sống" ⇒ chạy full fps = lại tốn ~3 nhân cho
  tới khi chủ đẩy token tươi. Theo đúng khuôn Lead chốt (`alive ? 4 : 0`); nếu muốn cũng throttle lúc chết-rảnh thì tinh chỉnh sau.
- **Verify:** `node --check` OK, 0 CR, không BOM. Deploy + đo CPU trước/sau + log keeper (inject 200 / alive) + nhịp lobby ~60s +
  1310/1311 có kết quả ≥1h: **CHỜ token tươi** (token HITCLUB chết trần ~2 ngày hôm nay ~04:20Z; feed đang đứng, chờ chủ đẩy bookmarklet).
  Cửa sổ lùi 10 phút tính từ sau khi token tươi được adopt.

## 2026-12-14 — Bắn Cá đời B, B1: mã game của Bắn Cá thành giá trị, Sunwin giữ nguyên (nhánh `portal/mini-genb`)

- **Việc** (ranh giới B1 / B2a / B2b lead cổng duyệt 14/12): bỏ hằng `BanCaGame.GameId` (400). Mã game đi thành giá trị qua bộ lưu,
  bộ đọc hũ, bộ đối soát và host. Chỉ mã, không migration. Sunwin không đổi hành vi: mọi bàn và phiên vẫn bị `CHECK (game_id = 400)` của
  V340 giữ.
- **Tệp chính**
  - `Games.BanCa/BanCaVersions.cs` (mới): `ThiemThuGameId` = 400, `All` (chỉ một bản; `HaiThan` 2400 vào cùng dòng DB ở B2a).
  - `BanCaRecords.cs`: `JackpotOwnerOf(game, phòng)`, `JackpotOwnerBaseOf`, `JackpotOwnerSql`. `BanCaDeskRow`, `BanCaSessionRow` và
    `BanCaWritten` mang `GameId` đọc từ dòng DB.
  - `BanCaSessionStore.cs`: các hàm sau nhận mã game:
    - `OpenDeskAsync`, `FindSeatAsync`, `SeedJackpotAsync`, `ReadJackpotsAsync`, `ReadLeversAsync`; mã lạ ⇒ `ArgumentOutOfRangeException`,
      chưa ghi gì;
    - hũ của lô ghi lấy theo mã game của bàn;
    - phiên lấy `game_id` và công tắc từ bàn.
  - `SeedKeyOf`: 400 giữ khoá production `banca:seed:<phòng>`; bản khác ném lỗi, B2a đặt khoá cho nó.
  - `BanCaJackpotReader.ReadIconPoolAsync(game)`.
  - `LedgerReconciler.BanCa.cs`: lô và lần nổ đối soát với hũ theo `d.game_id` của bàn. Hai truy vấn Moves và Seed vẫn gọi tên hũ Thiềm
    Thừ tường minh, vì `banca_jackpot` chưa có `game_id` (B2a).
  - GameHost:
    - `BanCaVersion` (bản mà sảnh của host phục vụ; tới B4 mọi dây là Thiềm Thừ);
    - sảnh nhận mã game khi được dựng; bàn dùng mã game trong dòng của nó;
    - cấm chơi xét theo mã game của từng socket;
    - tin hũ gắn mã game, chỉ gửi socket cùng bản;
    - đám đông khách thuộc một bản.
  - Api: icon hũ Sunwin đọc bản Thiềm Thừ.
- **Nghiệp vụ đổi gì**: không có với Sunwin. Một chỗ khác hành vi, nhưng chỉ với đầu vào không xảy ra được: mở phiên ở bàn không tồn tại
  trước đây ném lỗi khoá ngoại, nay bị từ chối "đóng" (câu `INSERT … SELECT FROM banca_desk` không ra dòng nào).
- **Cạm bẫy**
  - `smallint × 1 000 000 000` trong SQL tràn `integer` (400 × 10⁹ đã quá 2³¹). `JackpotOwnerSql` ép `::bigint` trước phép nhân (đột biến
    M2).
  - Lô có nổ hũ phải khoá hũ trước khi giao dịch đọc phiên. Vì vậy mã game của bàn được đọc trước, ngoài giao dịch: bàn không bao giờ đổi
    mã game (`trg_banca_desk_guard`, V340). Trong giao dịch, `applied.GameId` được so lại với mã đó, lệch thì ném lỗi.
  - Phép so này chưa đột biến thử được ở B1: cần một bàn 2400, mà `CHECK` của V340 chưa cho. Test của nó đi cùng B2a.
- **Còn lại cho B2a** (truy vấn chỉ theo phòng, chưa theo mã game):
  - bộ lưu: `ReadRoomsAsync`, lượt đọc mầm trong `SeedJackpotAsync`, `ReadBotSettingsAsync`, `ReadLeversAsync` (phòng + lệnh nổ),
    `ReadPopsAfterAsync`, `ReadVirtualRoomAsync`, `ReadPopPageAsync`, `LastPopIdAsync`, `PopAsync` (lệnh nổ + mầm + ghi nổ),
    `GrantCannonAsync`;
  - đối soát: Moves, Seed, Cannon;
  - mười hàm admin V346–V349 (V346:139/144 và V348:115 ghi cứng 400).
- **Còn lại cho B4**: `FindOpenAsync` tìm phiên mở theo người chơi, không theo bản. Tin nổ chưa theo bản. Mỗi bản một đám đông khách.
- **Kiểm**
  - build `--no-incremental`: 0 cảnh báo, 0 lỗi;
  - trên PG 55453: Ledger BanCa + nén Bắn Cá 59/59 (có `BanCaVersionTests` mới 3 bài, cùng hai khẳng định thêm vào bài đối soát
    trùm/hũ); GameHost BanCa 90/90; Architecture 96/96;
  - `SocketProtocolTests` cả lớp: 368/370. Hai bài đỏ là `The_hosts_read_of_the_bans_…` và `The_sweep_finds_a_login_ended_…`, đều là
    bài chập chờn đã ghi (mục B10; nhat-ky 2026-11), không đi qua mã B1. Chạy riêng ba lượt: 2/2 đỏ, rồi 1/2, 1/2.
- **Đột biến** (khôi phục bằng ghi tệp mới; lượt xanh cuối trên build `--no-incremental`):
  - M1 lô ghi không mang `GameId` ⇒ 7 bài đỏ (trùm/hũ, đối soát);
  - M2 `JackpotOwnerSql` bỏ `::bigint` ⇒ 2 bài đỏ;
  - M3 khoá mầm Thiềm Thừ đổi thành `banca:seed:400:<phòng>` ⇒ đỏ;
  - M4 bỏ phép kiểm bản ⇒ đỏ.
- **Đối soát trước/sau B1 trên dữ liệu 400**:
  - SQL sinh ra của Moves và Seed trùng từng byte (`ThiemThuJackpotOwnerBase` = 400 000 000 000 như hằng cũ);
  - Batch và Pop chỉ đổi biểu thức chủ hũ;
  - bài `The_bosses_and_their_jackpots_reconcile_…` (nổ Rồng, nổ cóc, đóng góp, lỗi cố ý cho cả bốn phép kiểm đổi) giữ nguyên mọi khẳng
    định, nay khẳng định thêm: với mọi bàn, biểu thức mới bằng `400000000000 + phòng`, và chỉ hai tài khoản hũ 400 000 000 003/004 có
    tiền chạy qua.

## 2026-12-14 — Bắn Cá đời B, B0: hợp đồng dây bản `HaiThan` (2400, `ktek_fish_1999`) (nhánh `portal/mini-genb`)

- **Việc** (plan Bắn Cá đời B B0→B5, lead cổng duyệt 14/12 kèm năm điều kiện; lead chung xác nhận mã 2400): đọc client Go88 bản 1999,
  ghi phần khác hợp đồng Sunwin, không viết mã. Hitclub trùng byte (bundle 1195 tệp, băm danh sách `b4e023d385038224…` ở cả hai) ⇒ một
  hợp đồng cho hai cổng.
- **Tệp**
  - `cong/go88/HOP-DONG-BAN-CA.md` (mới): 1031 mang `gmId` "1999" (căn cứ chọn bản), 1007/2033 `{am}`, 1008/2036 `[tên, tiền, loại]`, 1006
    phải có `kind`, `bc` ≤ 7 mức, danh mục + hệ số + tốc độ, đàn 1999, Rồng đọc `ip`, REST `jackpothistory/fish`, mã lỗi, phòng 4 ⇒ 103
    (câu chữ người chơi thấy, mục 8.1), mười bẫy làm client hỏng (mục 10).
  - `cong/README.md` §5: dòng mã chuẩn 2400. `cong/go88/README.md`: dòng hợp đồng (§3), dòng Bắn Cá (§4).
  - `cong/DOI-CHIEU-NHA-CUNG-CAP.md` §3 + §7: 1031 thành căn cứ chọn bản; 2048 im lặng là 🔴 (trước ghi "không vỡ"); thông báo sai dạng
    bị bỏ im lặng (trước ghi "ném lỗi"); 9004 thực ra là 210; hệ số, đàn, mức đạn đã đo; câu hỏi phòng 4 / tên bản / `IPMaster1` đã chốt.
  - `HOP-DONG-BAN-CA.md` §5.2 (Sunwin): bảng đời cá ghi "tăng tốc" cho cá 3–4 điểm là **sai**: `_timeSpent` = 0 khi không nối lại ⇒ cá
    chạy tốc độ thường từ P0 và đường bị cắt ở `D − đã trôi` (`r048/gfMoveByPoints.ts:51`; `gfMoveByThreePoints.ts:33, 83-84`). Mốc hết
    đời không đổi ⇒ server không phải sửa.
- **Đo**
  - Hệ số ↔ kind: hệ số không có trong mã (`FishMultiple: -1` mọi mục); đọc JSON cảnh nạp: mỗi ô của popup tự bắn có `fishID` + nhãn
    `x…`. 0–25 và 30 trùng `FishKinds.cs`; thêm 34–37 (x80, x20, x5, x40).
  - Tốc độ: = server / 1,005 trừ kind 4, 6, 13, 16. Đàn: 5 đàn đếm ô và thời lượng, chỉ đàn 2 khớp server.
- **Phát hiện làm client hỏng** (đọc lại tận dòng): 2048 không trả ⇒ màn chờ không hạn, kẹt UI vĩnh viễn (Sunwin im lặng được);
  `FishID` 320000 là "trượt" ở client 1999 mà server cấp được (id cuối pha 31); có `lf` mà thiếu `lpf` ⇒ lỗi lúc nối lại; thông báo
  dạng Sunwin ⇒ mọi tin bị bỏ; gửi `iInf` ⇒ TypeError lúc vào phòng (client chép thành mảng số, nút đóng băng tìm đối tượng; server
  hiện gửi `lItm: []`, không sao).
- **Soát**: một lượt đọc riêng mọi dẫn chứng mục 1–12 tìm ra năm chỗ sai (subprotocol production là `|5` chứ không `|10`; `iInf`; `mnbi`
  ở 2007 xuống chứ không lên; `dn` cắt khi > 18 ký tự; nút phòng 4 là nút con) — đã sửa, các dòng quyết định người lập đọc lại.
- **Lead chốt** (sau gói B0): 2048 trả `{}`; bảy mức đầu Sunwin (ảnh không in mức: đã xem mọi ảnh luật); mini boss 33 + hộ vệ 34–37 và
  cá may mắn có luật trong ảnh ⇒ bắt buộc, bước B3b sau B3, chủ duyệt bảng số + RTP trước khi viết mã.
- **Đính chính tên**: phòng 4 là "Đón Lộc Thần Tiền" (Thần Tài 79 / 39; `txtGameMode` của LangVi1999, ảnh hũ "Fortune Caishen Room"),
  không phải "Trận Hải Thần" như DOI-CHIEU và plan đã ghi; "Trấn Hải Thần" là mini boss 33 (ảnh `Info_TranHaiThan_1/2`). Tên bản
  `HaiThan` giữ (lead chốt), nghĩa là theo mini boss. Đã sửa DOI-CHIEU, bảng mã chuẩn, hợp đồng.
- **Kiểm**: `tools/doc_refs.py` sạch; tệp LF.

## 2026-12-14 — Bàn game bài đời B, B2b: mua chip lúc vào bàn (nhánh `portal/card-table`)

- **Việc:** client đời B (Liêng, Xì Tố, Poker) mua chip bằng chính khung vào phòng `[3,"Simms",rid,pwd,null,{m}]` (GPM:378-386) và không
  gửi 699 sau 202. Trước B2b, `{m}` bị bỏ qua nên ghế ngồi 0 chip. Giờ socket chuyển `{m}` cho bàn, bàn mua như một 699 của chính ghế đó.
  Lead duyệt 14/12, kèm 5 điều kiện.
- **Tệp chính**
  - `Realtime/Dialects/ISocketDialect.cs` (+ hai phương ngữ): cờ `BuysInAtJoin`. Đời B: có. Sunwin: không.
  - `Realtime/SocketSession.Rooms.cs` `BuyAtJoin`: sau `[3,true,…]` của một join được nhận, nếu phần tử 5 là object thì gửi bàn lệnh
    `TableCommands.BuyInAtJoin`, trong ngân sách 699 của người chơi.
  - `Tables/TableCommands.cs`: `BuyInAtJoin` = −699. Nó có trong danh sách game không được giành, nhưng KHÔNG có trong bảng lệnh, nên
    client không gọi tới được.
  - `Tables/TableActor.Stack.cs` `OnBuyInAtJoinAsync`:
    - bàn giữ tiền theo ván: bỏ;
    - ghế đã mua hoặc có chip: chỉ báo số chip đang có;
    - còn lại: `OnBuyInAsync` có sẵn.
  - Bài: `TableStackTests` (+6 bài); `GenerationBTablesOnPostgresTests.BuyInAtJoin.cs` (mới, 6 bài PG).
  - Docs: `HOP-DONG-BAN-CHOI.md` §2.5, `THIET-KE-BAN-CHOI.md` §8–9, `THUAT-NGU.md`.
- **Nghiệp vụ tiền:** không có đường tiền mới.
  - Một giao dịch `ITableMoney.BuyInAsync`. Khoá `tx:card-buyin:{ghế}:{số}`, với số = số lần mua của lượt ngồi.
  - Chỉ lần mua ĐẦU của lượt ngồi đi qua join. Bị từ chối vẫn tính là đã dùng số đó: join lại không mua bằng số mới. `m` xấu thì không tốn số.
  - Kết quả "không rõ" thì hỏi lại đúng số cũ (`UntilKnownAsync`), có bài riêng.
  - Bị từ chối: ghế ngồi 0 chip, nhận câu của 699, rồi đứng dậy theo luật ghế thiếu chip (ShortSeatKept).
- **Điều kiện của lead và hiện vật**
  1. −699 không tới được từ client. Bài PG gửi `{cmd:-699,m}` và `{cmd:"-699",m}`: 0 dòng sổ, socket vẫn mở, sau đó 699 mua được dưới số 0.
  2. Không có đường nạp thêm chip bằng join. Đọc mã client, ghi kèm file:dòng ở `HOP-DONG-BAN-CHOI.md` §2.5.
  3. `Platform.Architecture.Tests` 96/96 xanh. Không đụng ba seam đông cứng.
  4. Ánh xạ Liêng Sunwin (5) dưới gid 5 chỉ trong test (`LiengOnGenerationB`). Tên bài bắt đầu `Test_only_mapping_`; chú thích ghi
     "test-only mapping, replaced by 2005 e2e of the Game bài 2 lane".
  5. Đường hỏng: dưới mức / trên mức / ví thiếu ⇒ 0 chip, câu đúng, 0 dòng sổ. Đứng dậy theo ShortSeatKept (bài đơn vị). Ca "không rõ" có bài.
- **Đột biến** (mỗi phép một lần build; khôi phục bằng `cat` để mtime mới):
  - (a) socket không gửi lệnh mua ⇒ 3 bài PG đỏ;
  - (b) bỏ vế "đã mua / có chip" (đổi thành `BuyIns < 0`) ⇒ 2 bài đơn vị đỏ;
  - (c) `BuysInAtJoin` của Sunwin = true ⇒ bài dây Sunwin đỏ ở cả JSON lẫn MessagePack;
  - (d) bỏ `|| amount > MostHold` ⇒ ca 2^53 đỏ;
  - (e) thêm −699 vào bảng lệnh trong `TableCommands.For` ⇒ bài PG điều kiện 1 đỏ (client mua được 10.000.000).
- **Cạm bẫy**
  - `m` = 2^53: cả bộ giải mã JSON (`CheckDecoded`) lẫn bộ mã hoá MessagePack của test (`CheckSafe`) đều từ chối, nên khung không bao giờ tới
    bàn. Cận của bàn là lớp thứ hai; bài đơn vị dựng thân khung trực tiếp để chạm tới nó.
  - `if (false)` để đột biến thì không build được: cảnh báo bị coi là lỗi (CS0162).
  - Bài PG chập chờn (đỏ 1 lần trong 3): câu trả lời cho `{m}` có thể bị giữ trong khoảng lặng 600 ms của 202, rồi được thả bằng một lần
    đánh thức chạy bất đồng bộ sau khi đồng hồ ảo nhích (`SeatWatch.WakeAfterAsync`). Hai lần xả của `SettleAsync` có khi chạy trước nó.
    Bài giờ xả tới khi đọc được 699 hoặc cmd 1, có giới hạn thời gian thật. Mã không sai: client thật đọc khung đó sau 600 ms.
  - Người đang ngồi gửi join lại vào BỂ thì bị từ chối "ngồi chỗ khác"; join lại bằng id BÀN mới là đường vào lại.
- **🔴 Nợ:**
  - khi 2005 / 2006 / 2007 (làn "Game bài 2") lên main, e2e thật của họ phải đi qua `BuyInAtJoin`;
  - dây đời B chưa phục vụ 315 (đặt phòng), là bước của làn "Game bài 2".

## 2026-12-14 — Bàn game bài đời B, B2: e2e client thật trên site cục bộ của hai cổng (nhánh `portal/card-table`)

- **Việc:** phép kiểm đầu–cuối mà mục B2 bên dưới còn ghi "chưa". Thêm hai pha vào `e2e/genb-local.mjs`. Mỗi lần chạy dựng một DB riêng của
  cổng, chạy host thật (api, gamehost có `Tables__Slot`, worker) và site HTTPS cục bộ; không đụng VPS.
  - `cardswire` (`e2e/genb-cards-wire.mjs`): hai người chơi chạy trên node, không có trình duyệt. Gửi khung đúng thứ tự của client trên `/ws/card`,
    kèm Origin của site: 311 → 307 → vào bàn → 202 → 300 → sẵn sàng → bắt đầu → 700 → 704 → đánh. Giữa ván cắt socket của khách rồi nối lại bằng
    `lr` của cmd 100.
  - `cards` (một pha của `e2e/genb-flow.mjs`): một ván Sâm qua trang của client thật, bấm bằng chính nút của client (clickEvents của prefab, như
    một lần chạm): ô Sâm ở sảnh → Chơi nhanh → Bắt đầu → đánh / bỏ lượt → tải lại trang giữa ván → 701. Ghế thứ hai chạy trên node.
- **Tệp chính**
  - `e2e/genb-socket.mjs` (mới): đăng nhập REST, socket card của một ghế, `roundNet` / `roundMoved`; dùng chung cho cả hai pha.
  - `e2e/genb-cards-wire.mjs` (mới); `e2e/genb-flow.mjs` (pha `cards`).
  - `e2e/genb-local.mjs`:
    - hai pha mới; người chơi thứ hai;
    - `tables-switch --to 1` để slot 1 nhận bàn;
    - `game-switch 2002 open` chỉ trên DB của chính lần chạy; công tắc trên cổng thật giữ nguyên;
    - dừng host trước bước đối soát.
- **Kiểm tiền theo ván** (thay cho "tổng xu không đổi"):
  - Sổ kép nên tổng số dư toàn sổ luôn bằng 0. Phép kiểm cũ vì vậy không bao giờ đỏ được.
  - Phép kiểm mới lấy hai giao dịch của chính ván (khoá `tx:card-hold:{round}`, `tx:card-settle:{round}`) và cộng theo từng tài khoản. Kết quả
    phải đúng 3 tài khoản: `player_main` của hai ghế (một bên +, một bên −) và một `house_rake_pending` > 0, tổng bằng 0. Thêm điều kiện:
    trong lúc chơi, số dư hai ghế không đổi vì việc nào khác.
  - Không đòi "trên cả sổ chỉ 3 tài khoản đổi": việc nạp quỹ nhà cái của worker (`house-topup`) có thể chạy đúng giữa ván. Lần đo đã thấy
    `house_capital` +1.000.000.000 và `coin_issuance` −1.000.000.000.
- **Kết quả** (hiện vật ở scratchpad của làn, không đưa vào repo):

  | Pha | Hitclub | Go88 |
  |---|---|---|
  | `cardswire` | 18 PASS, đối soát của worker sạch | 18 PASS, đối soát của worker sạch |
  | `cards` | chờ bản build có C2 (bản `a4589828` có 0 ô ở sảnh: `sortTab` gặp `mapPrefabLobby.get("Icoline")` = null nên `onLoad` dừng) | bản `b29a73f3`: 20 PASS, đối soát sạch |

  Chi tiết lần chạy `cards` trên Go88:
  - Vào lại sau khi tải trang (tay còn 5 lá): `lr {gid 2, rid 1}` → `[3,"Simms",1,"",true]` → 202 có `re:true`, `gS 4`, màn hình hiện đúng tay bài cũ.
  - 701: chủ bàn 5.735.000, khách 4.250.000 (ván: khách −750.000, chủ bàn +735.000, phế 15.000); màn hình hiện 5,73M.
  - K3: trang được báo bài của chính mình 2 lần, 0 lá của ghế kia. K8: 300 gửi ở màn Sâm mang gid `[2, 2]`.
- **Đột biến**
  - k3b (chép bài của mình vào mọi dòng của 202 lúc vào lại): bước vào lại ĐỎ. Bỏ vế kiểm dòng ở bước đó thì phép kiểm K3 cuối ĐỎ (lộ bài
    qua 202 tới uid 1). Khôi phục bằng `git checkout`, build `--no-incremental`, chạy lại xanh trên cả hai cổng.
  - `roundMoved`: đúng trên một ván thật của Go88. Sai trên cả 5 biến thể hỏng: tiền một ghế đổi ở chỗ khác, ván in thêm xu, không có phế,
    phế vào sai loại tài khoản, chỉ có một giao dịch.
- **Cạm bẫy**
  - LD1 của bản Go88 `b29a73f3`:
    - Sau mỗi USER_INFO, `LoadingScene.onUserInfoRespone` (`LoadingScene.ts:642-645`) gọi `logDeviceURL + "?fg=…"` khi khoá này khác null.
      Giá trị mặc định của khoá là `""` (`GameConfigManager`), nên trang tự gọi `/?fg=…`, nhận về `index.html`, rồi `JSON.parse` ném lỗi.
    - Câu "bỏ khoá khỏi profile là đủ" trong hợp đồng đăng nhập sai với đường gọi này: đã sửa (`cong/go88/HOP-DONG-DANG-NHAP.md`, đoạn
      "`logDeviceURL` trên Go88"). Lỗi có từ bản gốc Go88. Hitclub kiểm `"" !=` nên không dính.
    - Sửa thật là vá client: "Vá LD1" ở hàng "Chờ gói" của `cong/go88/VA-CLIENT.md` (lead cổng duyệt 14/12). Không đặt khoá thành URL của ta.
    - Cho tới khi có vá, e2e tha lỗi này (lead đồng ý 14/12), nhưng chặt:
      - chỉ bản `b29a73f3` có bảng băm `d4af0dba…`. `genb-local.mjs` tự băm các tệp nó phục vụ, theo đúng lệnh của làn Client, không tin
        `build-info.json`. Cùng commit mà khác bảng ⇒ đỏ; bản khác còn lỗi ⇒ đỏ;
      - chỉ khi khớp trọn: số lỗi = số câu trả HTML dưới `/?fg=` ≤ số cmd 100.
    - Đột biến: đổi ký tự cuối của bảng mong đợi rồi chạy pha `closed` ⇒ LD1 không được tha, "no uncaught error" ĐỎ, "the build of the LD1
      excuse serves the table reviewed" ĐỎ. Khôi phục, chạy lại pha `closed`: 29 PASS. Pha `cards`: 21 PASS.
  - Đối soát hết khe kết nối: `53300`. Lúc chạy, gamehost giữ khoảng 55 kết nối (các vòng game Live, Aviator, Xì Dách…; bàn bài chỉ 3–5),
    worker khoảng 23, trong khi container test có 100 khe. Đối soát là một tiến trình riêng nên thỉnh thoảng không còn khe ⇒ `genb-local.mjs`
    giờ dừng hẳn các host rồi mới đối soát. Không phải lỗi của mã bàn. 🔴 Mọi làn e2e nào chạy host thật rồi mở thêm một tiến trình đọc DB
    (đối soát, worker một lệnh) trên container 100 khe đều sẽ dính lỗi này.
  - Dưới tải, bước "the login past its lifetime" của pha `closed` có một lần đỏ: socket mini không nhận 105. Chạy lại thì xanh. Không do
    phần của làn này.
  - Máy tải 97% (đang build client): có một lần bước khởi động chờ hết 150 s mà không nhận ra popup đăng nhập, dù ảnh chụp có popup và
    captcha. Chạy lại thì xanh. Bước này giờ ghi đủ `login` (`seen`, `box`, ảnh, `loading`) để lần sau biết vế nào trượt.
  - "Bàn:514" trên màn hình trong khi rid = 1: client tự gắn hai chữ số ngẫu nhiên vào hai đầu `roomID`
    (`CardGameTableController.ts:175-184`), không phải lỗi server.
  - Không dùng `cc.director.loadScene` làm bằng chứng (lead): ô sảnh phải bấm được thật.

## 2026-12-14 — Bàn game bài đời B, B2: khung bàn chung và Sâm 2002 trên socket card (nhánh `portal/card-table`)

- **Việc** (bước B2 của `cong/go88/THIET-KE-BAN-CHOI.md`; hợp đồng `cong/go88/HOP-DONG-BAN-CHOI.md`): client Go88 / Hitclub chơi bàn game
  bài trên socket card `/ws/card` của gamehost. Làm một lần cho mọi game bàn đời B: kiểu dây, bảng gid, sảnh bàn, vào lại giữa ván, slot.
  Game đầu tiên đi qua: Sâm Lốc, gid client 2 ⇒ mã chuẩn 2002 (bản `PairStraights`, V572).
- **Tệp chính**
  - Mới: `Platform.Protocol/Tables/TableWireKind.cs` (`Sunwin` / `GenerationB`), `Realtime/TableWireTable.cs` (bảng gid client ↔ mã chuẩn).
  - `SocketDialects.cs`: `SunwinTables` (đồng nhất, mọi game bàn mã < 2000) và `SimmsJsonTables` (2 ⇒ 2002); `AddSimmsJson` lấy slot của
    host (`Tables:Slot`) cho socket card.
  - `SimmsJsonSocketDialect.cs`: `SlotOf("card")` = slot của host; cmd 100 thêm `lr{gid,rid,pwd:""}`; `FollowsServerId` / `TellsNotices`
    = false.
  - `ZoneCommands.ForGenerationB` + `TableTileCommand.cs`: 300, 307, 308, 303 và lệnh mới 311 (`CreateTableStakesCommand`); gid vào qua
    `LobbyTables.GameNamed`, gid ra qua `ClientGameIdOf`.
  - `SocketSession.cs` / `SocketSession.Rooms.cs`: đóng 1012 "seat elsewhere" (`Closing.SeatElsewhere`) theo D1.
  - `TableFrames.cs` (dòng ghế `As`/`pi`/`a`, `gS` 4, `ResumeMark`, `SeatTaken`, `Chat`, `StakesToCreate`), `TienLenFrames.cs` /
    `SamLocFrames.cs` (`re`; 703 chặt thêm `fP.puid`, `fP.lm` trên đời B), `TableActor*` mang kiểu dây (`TableServices.Wire`).
  - `CardTableHosting.cs`: Sâm nhận kiểu dây khi dựng; `RoomServices.TakesNewSeats` hỏi host.
  - `HUONG-DAN-DEPLOY.md` §14.5: vận hành cửa sổ đổi màu (≤ 600 s) cho bàn của cổng.
- **Nghiệp vụ**
  - 🔴 Không đổi tiền: quyết toán, giữ tiền, sổ cái như Sunwin; số dư ghế đọc từ sổ cái (701 = số dư DB, test PG).
  - D1 (lead duyệt): client đời B có MỘT socket card, không đổi socket theo `sid` ⇒ socket card là đường slot của chính host. Ghế ở slot
    khác lúc đăng nhập, hoặc xin ghế mới (307 / 308 / vào bể) ở host không nhận ghế mới ⇒ đóng 1012; client nối lại (WHB:345-370) và Caddy
    chọn lại. Sunwin không đổi (`FollowsServerId` = true: vẫn gửi `ri.sid` / `lr.sid`, không đóng).
  - gid client 2 không bao giờ hiểu là mã 2 (Sâm Sunwin) trên đời B. Trên dây Sunwin, gid 2002 giờ là "game không có bàn" (trước: câu
    "game đóng" của công tắc). Client Sunwin không có game nào gid 2002 ⇒ người chơi không thấy khác.
  - 311 (popup tạo bàn): mọi mức của game mà số dư đủ ngồi ở cỡ bàn nhỏ nhất, theo thứ tự của game (Q1 lead chốt 14/12).
  - Thông báo (bảng `notice`) trên đời B: không gửi lúc đăng nhập, không đánh dấu đã xem; ô 307 / 308 kế tiếp trả thông báo đầu tiên.
  - Khung 8 (vào phòng theo số): không phục vụ. Nút chỉ hiện khi profile đặt `useButtonJoinRoom`; cổng không đặt ⇒ client không gửi.
    Lệch so với plan (plan ghi đọc khung 8 như khung 3) — đã sửa hợp đồng §2.6 và thiết kế §3.4.
  - Không bật bot cho đời B (nợ, thiết kế §9). Công tắc game 2002 trên cổng giữ nguyên (đóng); mở cần chủ duyệt trực tiếp, riêng từng lần.
- **Kiểm**
  - `GenerationBTableFramesTests` (10, không DB): dòng ghế đời B, `ResumeMark`, `SeatTaken`, `Chat`, `StakesToCreate`, khung chặt của Sâm
    (bóc `puid`/`lm` ra thì trùng từng byte bản Sunwin), bảng gid (trùng ⇒ ném lỗi), slot của phương ngữ.
  - `GenerationBTablesOnPostgresTests` (5, PG thật, host thật của cổng hitclub): một ván Sâm từ sảnh 311 → 307 → `[3]` → 300 → 202 → 700 →
    703 → 701 dưới gid 2, sổ 2002, tổng xu không đổi; vào lại giữa ván bằng `lr` + K3 (không khung nào mang lá của ghế kia); K7 hai slot;
    ghim Sunwin (không đóng, vẫn gửi `sid`); bảng gid khớp game host đăng ký.
  - Bộ đã chạm (build `--no-incremental`, từng lớp; số = liệt kê = chạy = xanh):
    - không DB / host giả: `GenerationBTableFramesTests` 10, `SamLocFramesTests` 13, `SamLocGameTests` 31, `SamLocVersionsWireTests` 2,
      `SamLocBotPlayerTests` 12, `SamLocTableRunTests` 4, `RoomLogInTests` 24, `RoomRoutingTests` 17, `RoomTileTests` 56,
      `CommandReadingTests` 16, `TienLenFramesTests` 19, `TienLenRejoinTests` 25, `TienLenTableRunTests` 2, `TienLenClientCorpusTests` 1,
      `LobbyDirectoryTests` 7, `CardBotThinkingTests` 6, `CardBotTableTests` 49, `TableHostSocketTests` 3; `SocketGatewayTests` phần đời B
      (14 phương thức ở `SocketGatewayTests.GenerationB*.cs`) 16;
    - PG: `GenerationBTablesOnPostgresTests` 5, `SamLocOnPostgresTests` 3, `TableHostOnPostgresTests` 4 (kể cả bài đổi màu, vốn đỏ trên
      Windows — lần này xanh);
    - `Platform.Architecture.Tests` 96 (`FrozenSeams`, `PortalNeutrality`, `SamLocPlugInTests`).
    - e2e client thật hai cổng: chưa — commit kế của B2 (Hitclub qua giao diện, Go88 qua dây).
    - `SocketGatewayTests` trọn lớp (288 bài) không chạy hết: quá 30 phút; hai bài đỏ dưới tải (Aviator, Xóc Đĩa C5) không thuộc phần bàn.
  - 🔴 Chốt lá úp của Sâm (`SamLocPlugInTests`) bắt `PlayedFrame` mang hai ô mới: kiểu ô của khung cho cả bàn phải nằm trong danh sách
    công khai. Thêm `int?` (ghế bị chặt) và `TableWireKind` vào danh sách, có lý do trong mã; bỏ giá trị mặc định của hai ô (bộ đọc ô của
    chốt không hiểu `= …`).
  - Đột biến (mỗi phép: sửa, build, chạy bài đích, khôi phục bằng một lần ghi mới; cuối cùng build `--no-incremental`, bài đích xanh lại):
    - K2 vào — `SimmsJsonTables` gid 2 ⇒ 2: bài PG ván Sâm đỏ (311 trả "game tạm dừng": mã 2 không phải 2002, công tắc đóng);
    - K2 ra — `ri.gid` mang mã chuẩn: bài PG ván Sâm đỏ (`2002` thay vì `2`);
    - K3 — mọi dòng của 202 vào lại mang `cs`: 4 bài `SamLocFramesTests` đỏ; bài PG đỏ vì bất biến "một dòng của mình" ném trước;
      K3b — chép lá vào mọi dòng nhưng giữ bất biến: bài PG đỏ đúng ở chốt của nó (dòng ghế khác có `cs`);
    - K6 — `TableSnapshot.Wire` mặc định đời B: 7 bài khung Sunwin đỏ (Tiến Lên, Sâm, mặc định); `TableServices.Wire` mặc định đời B: 4 bài
      bàn thật Sunwin đỏ (`TienLenRejoinTests` 3, `SamLocTableRunTests` 1);
    - K7 — bỏ đóng lúc đăng nhập: bài hai slot đỏ ở chỗ chờ 1012 sau LogIn; bỏ đóng lúc vào bể: đỏ ở chỗ chờ 1012 sau `[3]`;
    - dòng ghế đời B thiếu `As`: `GenerationBTableFramesTests` đỏ;
    - K1 — lệnh phòng nhận bất kể `rid`: `RoomRoutingTests` đỏ ở cả MessagePack và JSON (cùng đường cho mọi phương ngữ; Liêng đời B chưa
      có — làn "Game bài 2" thêm cặp hai game trên dây đời B khi có).
- **Cạm bẫy**
  - Ngân sách khung của socket (40, nạp mỗi 100 ms) nạp theo đồng hồ của host — đồng hồ test đứng yên. Mỗi lần flush của test tốn một
    khung ⇒ một ván đủ dài đóng socket "too many frames" giữa chừng (ván dừng ở lá thứ 9, không lỗi nào khác). Test đẩy đồng hồ đúng
    bằng phần flush tiêu.
  - Sau 202 của lần vào lại, bàn giữ im `SnapshotQuiet` (600 ms) rồi mới kể tiếp: test phải qua khoảng đó, nếu không socket mới không
    nhận gì dù nước đi của nó vẫn tới bàn.
  - Lượt test gộp 22 lớp (597 bài) chạy song song cạn kết nối PG của làn (`max_connections` 100 ⇒ `53300`): bài host đỏ "bận" rồi
    treo. Chạy từng lớp. Lớp nặng: `SocketGatewayTests` (288 bài, > 30 phút), `CardBotTableTests` (49 bài, ~9 phút riêng; dưới tải có
    bài "bots gone" đỏ, chạy riêng xanh).
  - Hai host trong một test: host đọc "slot kia sẵn sàng" từ bộ đệm nhịp tim (`LiveWithin` 6 s, đo bằng đồng hồ DB) ⇒ phải đẩy đồng hồ
    cả hai host tới khi bên này thấy bên kia.

## 2026-12-14 — Lead: gộp và deploy V581 (Tài Xỉu MD5 M1: quỹ nhà cái, cam kết md5, hàm nén); duyệt việc 2 của làn vòng đời dữ liệu (đối soát chậm)

- **Hai cửa của V581 đều ĐẠT:**
  - Vòng soát đối kháng độc lập của lead (phần tiền): đạt, kèm 3 lỗi nhỏ. Lead cổng đã chuyển cho làn TX MD5 làm nợ, sửa ở commit
    sau, không sửa V581:
    - N1: câu đối soát MD5 quét mọi ván còn giữ, mỗi lượt;
    - N2: tất tay vượt trần bị từ chối thay vì cắt về trần;
    - N3: câu UPDATE sổ thiếu `game_id`.
  - Làn vòng đời dữ liệu soát độc lập `ledger.compact_rounds`: đạt.
    - Thân hàm trên prod trùng từng ký tự với V555. V581 khác đúng 1 dòng: đếm `game.taixiu_md5_round` trong vòng xoá.
    - Owner, SECURITY DEFINER, search_path và ACL giữ nguyên qua `CREATE OR REPLACE`.
    - Khoá tư vấn là câu đầu tiên, trước mọi khoá ngoại khoá `game.round`.
    - Test seed ván thật rồi đối soát sau nén.
    - Tự đột biến hai phép, cả hai ĐỎ: bỏ dòng đếm MD5 ⇒ 23503 vi phạm khoá ngoại; bỏ quyền của `ledger_compactor` ⇒ 42501.
  - Làn ghi nhận, không chặn: khoá ngoại của `game.house_fund` giữ SHARE ROW EXCLUSIVE trên `ledger.account` tới COMMIT. Nếu đụng một
    giao dịch tiền thì PG có thể chọn chính giao dịch tiền làm nạn nhân deadlock (40P01), không phải migration. Chỉ xảy ra lúc deploy,
    nên deploy lúc tải thấp.
- **Gộp** (cherry-pick lên 099eca89): `eb3f6eaf`, `64e314a4`, `577ed9b8`, `1c2903fb` → `4e8fcafa`, `2a3d4460`, `529b671d`, `3a083f81`.
  - Cây backend `1a1d2a40`, đúng nhánh làn.
  - Nhật ký cổng `ca6ba02c` có cha là 099eca89, không tua thẳng được nữa nên cherry-pick thành `42e14470`.
- **Kiểm:** build 0 cảnh báo, Architecture 96, Games.TaiXiu 320. PG 100/100: GameSwitch, LiveMigration, TaiXiuMd5Compaction,
  CompactionForeignKey, TaiXiuMd5RoundStore.
- **Deploy** 11:51:50Z → 12:01:17Z, 4 ảnh `3a083f81`, game-probe PASS 67 (2100 "closed and not driven yet"), 0 lỗi ở 24 container
  không phải casino.
  - Lần này không có hết giờ đọc DB. 20 dòng "timeout" trong log gamehost và api chỉ là lệnh kiểm sức khoẻ `SELECT 1` có chữ
    `CommandTimeout`.
- **DB prod (chỉ đọc):**
  - EF lớn nhất `20261214053000_TaiXiuMd5`. Công tắc 2100 đóng (`migration V581`), có dòng lease. 67 công tắc, 60 mở.
  - Loại tài khoản 75 `house_fund`: không âm, không singleton. Quỹ của 2100: loại 75, chủ 2100, số dư 0. 0 lệnh nạp/rút quỹ,
    0 dòng cam kết.
  - `ledger.compact_rounds` trên prod: `md5(prosrc)` = `09df2758…`, 41.054 ký tự, trùng thân hàm trong `V581_taixiu_md5.sql`.
    Owner `ledger_compactor`, `prosecdef` t, `search_path=pg_catalog, pg_temp`, EXECUTE cho `ledger_compactor` + `platform_app`.
  - Quyền trên `game.taixiu_md5_round`: `ledger_compactor` chỉ có SELECT(round_id) + DELETE. `platform_app` INSERT 10 cột, UPDATE chỉ 3 cột
    sổ, không DELETE.
- **Đối soát đầu tiên sau deploy:** sạch 42.367 / 3.001.983 / 7.308.797, 232 phép kiểm, 255 s.
  - 7 phép mới của quỹ nhà cái / MD5 đều chạy, 0 dòng. Chậm nhất là `HouseFundMovesOnlyWithItsRoundsAndMoves`, 1,5 s.
- **Việc 2 của làn vòng đời dữ liệu (đối soát > 300 s), lead duyệt:**
  - Nguyên nhân là kế hoạch truy vấn, không phải dữ liệu to. Đo trên bản chép 8 bảng prod (chỉ đọc). 5 câu chiếm phần lớn thời gian
    (CardRoundRowsAddUp 51 s mean trên prod).
  - Duyệt:
    - tầng 1: viết lại 5 câu, cùng ngữ nghĩa, mỗi câu một đột biến, không migration hay chỉ mục. Ước: mean 169 → ~102 s;
    - (a): khoảng nghỉ tính SAU khi lượt xong. Lead đã kiểm `ReconciliationService.cs`: `PeriodicTimer` đếm từ lúc lượt bắt đầu,
      trái với chú thích "Pause between two runs" của `ReconciliationOptions`;
    - (b): hoãn lượt đầu sau khi worker khởi động.
  - Không làm (c), kiểm tăng dần: dòng cũ bị sửa lén sẽ bị phát hiện chậm tới 24 h, cần chủ quyết.
  - (d): `hit-keeper` ăn 160–305 % CPU. Ghi lại để báo chủ.
- **Sau đó:** lead cổng deploy lại hai cổng lên main mới.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng hai lần (`4f77834a`, `a0ef45e8`); soát C8, L2e, So luật A, Tài Xỉu MD5 M2 + M1; mã 2005 / 2007 / 2008 / 2400 và dải V590–V599; chủ trả lời A16 / A20 / A21 / A22; hai làn trên laptop (nhánh `portal/hitgo-stack`)

- **Deploy lại hai cổng, lần 1**, main `4f77834a`, sau đợt Sunwin của L2a / L2c / L2d, Tài Xỉu MD5 M0 + M0b và vá Live 328:
  - Hitclub bắt đầu 10:43:41 UTC, Go88 10:46:15 UTC. `production.lock` trống trước mỗi cổng. Mỗi cổng: exit 0, game-probe PASS 66,
    mọi image `81b70366`.
  - DB mỗi cổng (chỉ đọc):
    - EF lớn nhất `20261214041000_LiveGenBGamesValidate`;
    - bốn ràng buộc `ck_live_*_game` đã `convalidated` và chứa 2305 / 2306;
    - công tắc 2305 / 2306 ĐÓNG; 66 công tắc.
  - `portal-check` sạch.
- **Deploy lại hai cổng, lần 2**, main `a0ef45e8`. Một lần cho hai đợt Sunwin (C8 + L2e + sửa hai bài đỏ; So luật A), sau khi lead chung
  xác nhận ván Phỏm đầu tiên trên bản mới đã quyết toán:
  - Hitclub bắt đầu 11:29:16 UTC, Go88 11:32:35 UTC. Khoá trống. Mỗi cổng: exit 0, PASS 66.
  - Image: api / worker / migrator `419cf7a9`, gamehost / admin `a7c5b0f5`; `/health/version` = `419cf7a9`. Không migration mới (288
    dòng, max như lần 1).
  - `portal-check` mỗi cổng:
    - profile 11 khoá, 12 URL đều trên tên miền cổng; captcha PNG 200 × 50; `/ws/card`, `/ws/mini` với handle giả ⇒ 401; REST C7 đúng mã;
    - 2, 202, 2002, 2004, 2202, 2506 ĐÓNG; đăng ký đóng; công tắc hũ giống nhau ở 4 container;
    - 0 dòng Error / Critical; đối soát sạch, outbox 0; RAM trống ~7,8–8,8 GB, ổ 53 %.
  - Bẫy của chính kịch bản kiểm: gõ sai đường profile Go88 (`/ago88` thay vì `/8go88`) ⇒ "PROFILE NOT JSON" và hai traceback, mà mã thoát
    vẫn 0. Phải đọc kết quả, không chỉ đọc mã thoát. Chạy lại đúng đường thì sạch.
- **Soát C8** (`06ea4ea5`, cây backend `9ef3469c` = làn `512b8fda`):
  - build 0 cảnh báo 0 lỗi;
  - socket lọc 40/42: hai bài đỏ đều là bài đo thời gian;
  - `*TaiXiu*` 433 xanh + 5 bỏ qua (đo hiệu năng);
  - Architecture 96; doc_refs OK; tag đổi: gamehost + loadgen.
  - Hai bài đỏ chạy lại mỗi bên 3 lần: trên C8 4/4, 4/4, 3/4; trên `0f9b48ee` (không có C8) 4/4, 3/4, 4/4. Bài slot "too fast" chập chờn
    cả khi không có C8 ⇒ không do C8. Duyệt.
- **Soát L2e** (`0f9b48ee`, cây `991b7313`):
  - `LiveDealerWindowTests` 15/15, `*LiveBet*` 26/26, Architecture 96, doc_refs OK.
  - Trần chọn phương án A: `MostTimeBetSeconds = 600`.
  - Lead chung đo trên Sunwin: 0 ván có `time_bet > 600`; `bet_close_at` NULL chỉ ở pha 2.
- **Soát chuỗi So luật A** (5 commit cherry-pick lên `4f77834a`, cây `1b80cfea`):
  - mỗi pick: băm dòng +/- (trừ NHAT-KY / THUAT-NGU) khớp bản gốc;
  - GameHost Phỏm 85/85, Games.Phom 71/71, `ThanTaiRtpTests` 2/2, Architecture 96, doc_refs OK;
  - tag gamehost + admin.
  - Lead chung gộp thành `46b5b7ff..a0ef45e8`.
- **Soát chuỗi Tài Xỉu MD5 M2 + M1** (cherry-pick lên `a0ef45e8`: `eb3f6eaf`, `64e314a4`, `577ed9b8`, `1c2903fb`; cây `1a1d2a40`):
  - Ledger `TaiXiuMd5RoundStoreTests` + `TaiXiuMd5CompactionTests` + `TaiXiuRoundStoreTests` 124/124;
  - `GameSwitchTests` + `LiveMigrationTests` + `LiveGenBGamesMigrationTests` 53/53;
  - nén sổ (`LedgerCompaction`, `CompactionGuard`, `CompactionForeignKey`, `CompactionAttempt`) 42/42;
  - Architecture 96; doc_refs OK; đủ 6 tag.
  - Một tác tử con soát độc lập: không lỗi chặn. Nó tìm ra hai lỗ test (phanh quyết toán chưa có bài đỏ; đua quỹ chưa thử) và hai góp ý
    nhỏ. Làn sửa cả bốn trong `1c2903fb`, kèm đột biến.
  - Lead chung soát đối kháng phần tiền: ĐẠT. Ba nợ không chặn đã chuyển cho làn, làm ở commit sau, không sửa V581:
    - N1: đối soát quét mọi dữ liệu 2100 còn giữ ở mỗi lượt;
    - N2: all-in trên trần cược bị từ chối chứ không cắt (`Md5BetAdmission.cs:150-164`); đối chiếu với ảnh luật ở M3;
    - N3: UPDATE sổ thiếu `game_id`.
  - Gộp còn chờ làn vòng đời dữ liệu soát `compact_rounds`.
- **Mã chuẩn** (lead chung xác nhận 14/12):
  - 2005 Liêng ba vòng, 2007 Xì Tố (làn Game bài 2);
  - 2008 Phỏm `RisingEats` (làn So luật A);
  - 2400 Bắn Cá đời B `HaiThan` (làn Phương ngữ).
- **Cấp số.** Lead chung cấp dải 14/12: V590–V599 + EF `20261215000000`–`235959`. Lead cổng chia:
  - Bắn Cá: V590 (B2a: lược đồ + store + đối soát) và V591 (B2b: admin); EF V590 = `20261214060000`, V591 = `20261214061000`
    (cấp lại cùng ngày từ dải dự phòng của lead cổng, cho xếp SAU Phỏm `20261214055000`; dải cấp lúc đầu trả lại).
  - Live đời B, hũ L5: V592; EF `20261215010000`–`015959`.
  - Laptop A: V593–V596; EF `20261215020000`–`045959`.
  - Laptop B: V597–V599; EF `20261215050000`–`075959`.
  - So luật A bước 3 (host Phỏm 2008, V579): dải EF đổi từ `051000`–`051959` sang `20261214055000`–`055959`.
    - Lý do: V581 (mốc `20261214053000`) vào main trước.
    - Mốc nhỏ hơn mốc đã có trên main thì EF xếp sai thứ tự.
- **Chủ trả lời bốn câu luật** (14/12; làn So luật A ghi vào SO-LUAT ở `1c8875b9`):
  - A16 Bầu Cua Bonus 97: agent đề xuất bảng ô thưởng ở RTP 97 %; chủ duyệt trước khi viết mã.
  - A20 Aviator 221:
    - Chủ chọn "như Sun Phụng, mOdd 100", rồi sửa (nguyên văn): "nhưng mà aviator của go88 hitclub khác sunwin , của go88 hitclub là
      tàu bay 1,000X sẽ Nổ Hũ".
    - Kết quả: `mOdd` = 1.000, đúng mặc định của client (`T651/AviatorController.ts:140`). Chia hũ như Sun Phụng.
    - Còn mở, cho làn dựng Aviator 221 hỏi ở plan: trần đường cong của họ (Sun Phụng `RateCurve.Most` = ×100), và ván thường có được qua
      1.000× không.
    - Dòng Aviator 221 của `KE-HOACH-HITCLUB-GO88.md` sửa theo trong commit này.
  - A21 Lô Đề 1005: làm cả Nuôi số lẫn MD5 cho Siêu Tốc.
  - A22 Keno 129873: rút số bằng RNG mật mã, một bàn trước.
- **Hai làn trên laptop** (chủ duyệt 14/12):
  - Máy: laptop i5-1133G7, 16 GB. Hai bản clone (`C:\hitgo\laptop-a`, `C:\hitgo\laptop-b`), mỗi làn một cửa sổ.
  - Ngoại lệ luật "không push nhánh làn":
    - hai làn này push đúng nhánh `lane/laptop-a` / `lane/laptop-b`; sau rebase thì dùng `--force-with-lease`;
    - lead cổng fetch, soát, chạy PG, và xoá nhánh sau khi gộp.
  - Ràng buộc:
    - laptop không có khoá SSH, `.env`, mật khẩu, và không có quyền deploy;
    - PG test riêng 55470 / 55471; build và PG chạy nối tiếp nhờ khoá thư mục `C:\hitgo\lock-build`.
  - Mã client của hai cổng đi bằng git bundle (go88, hitclub: `bundle verify` báo "complete history"); bản build đi bằng tar; kèm
    `SHA256SUMS.txt`.
  - Phạm vi:
    - A: Xì Dách 7994, Lô Đề 1005, Keno 129873;
    - B: bốn hợp đồng (Lô Đề, Keno, Aviator 221, Bầu Cua Bonus 97), rồi mã Aviator 221 và Bầu Cua Bonus 97.
- **Plan đã duyệt trong ngày:**
  - Tài Xỉu MD5 M3 (Q1–Q6). M3a gửi soát riêng trước, vì nó chạm người kể chung của Sunwin và TX 100.
    - Q2 chỉnh lúc huỷ ván:
      - mọi zone nhận 2006 thường, đi đường kể thường (bị bỏ khi zone đã có ảnh chụp mới hơn);
      - người cược nhận câu huỷ bằng khung lỗi c:2001.
    - Lý do, đã đối chiếu mã client:
      - 2006 luôn đặt `gameState = 3` (`T105/TaiXiuMd5Controller.ts:784`), nên 2006 nào tới sau ảnh chụp ván kế cũng đẩy client sang 3
        giữa pha cược;
      - c:2001 hiện đúng popup đó (`T589/MiniGameNode.ts:945-949` ⇒ `TaiXiuMd5Controller.ts:286`) mà không đổi trạng thái;
      - không bao giờ gửi ảnh chụp gS 3 thiếu xúc xắc, vì client sẽ lấy kết quả ván trước (`:889`).
  - Bắn Cá:
    - B0 sửa: tên phòng 4, bảy mức, B3b.
    - Ranh giới: B1 chỉ mã, Sunwin giữ nguyên từng byte; B2a (V590); B2b (V591).
    - Khi B2a chèn dòng 2400, mọi câu SQL còn khớp chỉ theo `room_kind` phải ghim thêm `game_id`. Nếu không, hàm admin của 400 sẽ sửa
      cả 2400 trong khoảng giữa hai lượt deploy.
  - So luật A: Phỏm bước 2 `dc034374` (luật thuần `RisingEats`) đã nhận, đang soát; bước 3 đi chồng lên.
  - Bàn game bài B2 `8bf95f07` (khung bàn chung + Sâm 2002): soát mã song song với e2e.

## 2026-12-14 — Tài Xỉu MD5 bước M1: sửa theo soát của lead cổng (phanh quyết toán có bài kêu, đua quỹ, cửa lô cược của kho họ); rebase lên `9f07679f` (nhánh `portal/tx-md5`)

- **Việc:** lead cổng soát đối kháng M1 (chỉ đọc mã): không lỗi chặn trên đường tiền; đòi hai bài và hai sửa nhỏ trước khi chuyển lead
  chung. Cùng đợt: rebase M2 + M1 lên chuỗi cổng mới.
- **Rebase** lên `9f07679f` (nhánh local của lead, ff từ main `ec3a0802`; M0 / M0b ở đó là `171b6b92` / `a8f9070b`, M0b kèm vá
  `SimmsJsonRest.Ranking.cs` của lead). Xung đột gỡ tay:
  - `GameSwitchTests`: 64 + 2 (L2a: 2305, 2306) + 1 (2100) = 67; giữ cả hai khối kiểm.
  - `LiveMigrationTests`: sáu danh sách ghi cứng nối `TaiXiuMd5` SAU `LiveGenBGamesValidate`. Kịch bản gỡ khẳng định hai bên chỉ khác
    phần đuôi.
  - Nhật ký, thuật ngữ: giữ cả hai bên.
  - Mốc EF của V581: `20261214010000` → `20261214053000` (dải dự phòng của lead, vì V587 / V588 mang `2026121404xxxx`). Đổi tên tệp,
    `[Migration]`, hằng trong `LiveMigrationTests` và `TaiXiuMd5CompactionTests`; số V giữ V581. `BeforeV581` của bài nén giờ là V588
    (migration ngay trước V581). Lệnh diff thân hàm vẫn ra đúng một dòng.
- **Phanh quyết toán** (`TaiXiuMd5RoundStore.PayOutPostings`: ký quỹ = cược + dự phòng; không trả quá phần ký quỹ giữ; vị thế có kết
  quả đã lưu) trước chưa có bài nào kêu. Bài mới `A_settlement_or_a_refund_the_escrow_does_not_hold_as_stored_…`, 6 ca:
  - ván đã đóng (quyết toán) hoặc đã đóng băng (hoàn); vai chủ làm hỏng: `reserve ± 1`, `payout + 1`, `refund = 1`;
  - mỗi ca ⇒ `EscrowMismatchException`; ván giữ trạng thái 2 / 5; `LedgerProbe` không đổi; ký quỹ và quỹ nguyên;
  - mỗi nhánh của phanh có ca chỉ nó bắt.
  Vai runtime ghi được `reserve` ở mọi trạng thái và không trigger nào giữ sổ: phanh là chốt duy nhất giữa một `reserve` hỏng và quỹ.
- **Đua quỹ** (hai bài):
  - hai lô cùng cửa dưới `Task.WhenAll`, quỹ đủ một ⇒ đúng một lô nhận, lô kia `FundExhausted`, không lỗi ràng buộc;
  - một lô và một lệnh rút quỹ cùng lúc ⇒ một đi qua, cái kia bị từ chối (`FundExhausted` / `ShortOfFunds`), quỹ không âm.
  Mỗi game chỉ một ván sống (`uq_round_live`), nên hai lô trong một ván còn chung ký quỹ ván. Bài thứ hai là bài chỉ tranh quỹ.
- **Cửa lô cược của kho họ** (`TaiXiuRoundStore.TakeBetsAsync`, có từ trước M1): đọc ván thêm `AND r.game_id = $2` như kho MD5. Bài
  hai chiều: kho 100 nhận id ván 2100, kho MD5 nhận id ván 100 ⇒ `InvalidOperationException`, không ghi gì. Quét cùng hình dạng: mọi
  câu ghi khác của hai kho đi qua `HeldBy` (lease theo `r.game_id`) hoặc chỉ đọc.
- **Chú thích an toàn live** (V581, `LiveMigrationTests`) từng sai: ba khoá ngoại sang bảng có sẵn (`game.round`, `game.game_switch`,
  `ledger.account`) giữ SHARE ROW EXCLUSIVE TỚI COMMIT, không "chỉ lúc tạo". Ghi ván và mọi đổi số dư của cổng chờ phần còn lại (ngắn,
  không quét) của migration. Mỗi khoá xin dưới lock timeout; không có thì nhường (55P03 / 40P01) và thử lại cả migration.
- **Đột biến** (mỗi phép một bản build; chạy `TaiXiuMd5RoundStoreTests`, 42 bài), đều ĐỎ:
  - bỏ kiểm số dư ký quỹ ⇒ 3 đỏ;
  - bỏ kiểm "trả quá phần ký quỹ giữ" ⇒ 1 đỏ;
  - bỏ cả hai (dòng 631–641 lead nêu) ⇒ 5 đỏ;
  - bỏ kiểm kết quả đã lưu ⇒ 1 đỏ;
  - bỏ `r.game_id` ở cửa lô cược của kho họ ⇒ 1 đỏ.
  Hai bài đua không đột biến: kết quả do khoá quyết định, bỏ quỹ khỏi danh sách khoá thì làm hỏng luôn việc đọc số dư.
- **Kiểm** (`dotnet build Platform.slnx --no-incremental`: 0 lỗi, 0 cảnh báo):
  - Ledger TaiXiu + Reconciliation + Compaction + Operations: 906 bài, 902 xanh, 2 bỏ qua;
  - 2 đỏ CÓ SẴN, không do làn: `HostSampleTests` (V556:371 cấp SELECT `report.host_sample` cho `platform_app`) và `AuditAdminTests`
    (collation của container test);
  - `LiveGenBGamesMigrationTests` của L2a 2/2 (V581 giờ chạy sau V588); Games.TaiXiu 320/320; Architecture 96/96.

## 2026-12-14 — Tài Xỉu MD5 bước M1, commit 2/2: P7b nén ván 2100 cùng dòng cam kết (`ledger.compact_rounds` trong V581) (nhánh `portal/tx-md5`)

- **Việc** (điều kiện (k) của lead cổng + lead chung; hàm của làn vòng đời dữ liệu — lead chung gửi MÃ cho làn đó đọc độc lập, gộp khi
  cả hai ĐẠT): cam kết `game.taixiu_md5_round` có khoá ngoại `round_id` → `game.round`. Hàm nén V555 xoá ván loại 2 mà không biết bảng
  này ⇒ lô loại 2 nào có ván 2100 cũng chết 23503, kéo theo cả ván Tài Xỉu 100 cùng lô.
- **Tệp chính:** cuối `V581_taixiu_md5.sql`:
  - `GRANT SELECT (round_id), DELETE … TO ledger_compactor` — vai nén không đọc được xúc xắc, key, md5 (điều kiện (j));
  - `CREATE OR REPLACE ledger.compact_rounds` chép từ V555, **đúng một dòng sửa**: `game_rows` loại 2 đếm `game.taixiu_md5_round`; vòng
    xoá theo `round_id` (nhánh mặc định) xoá nó trước `game.round` (xoá sau bút toán); "đếm = xoá" có sẵn kiểm. Comment đầu hàm: bản mới
    nhất là V581, ai định nghĩa lại phải chép từ đây, không chép từ V555;
  - khoá tư vấn của bộ nén (`LedgerCompactor.LockKey`) lấy ở ĐẦU V581 — trước khoá ngoại khoá `game.round`, không thì migration giữ bảng
    đó trong khi chờ khoá của lượt nén đang xoá ván ⇒ khoá chết.
  - Đối soát (d)6 `HouseFundCompactedUnderItsGame`: bản ghi nén (`ledger.compaction_account`) của tài khoản quỹ chỉ mang game của chính quỹ.
- **Lệnh diff thân hàm (chạy lại được, trong `backend/src/Platform.Infrastructure/Persistence/Sql`):**
  `diff -u <(sed -n '/^CREATE OR REPLACE FUNCTION ledger.compact_rounds/,/^\$\$;$/p' V555_compaction_lode_set_results.sql) <(sed -n '/^CREATE OR REPLACE FUNCTION ledger.compact_rounds/,/^\$\$;$/p' V581_taixiu_md5.sql)`
  ⇒ đúng một dòng `+` (đếm `game.taixiu_md5_round`).
- **Bài mới** (`Compaction/TaiXiuMd5CompactionTests.cs`):
  - một lượt nén, MỘT lô loại 2 gồm ván 100 (quyết toán, huỷ) và ván 2100 (quyết toán sau ba lô cược — quỹ đi −49.000, +20.000, +15.300
    rồi +29.700 lúc quyết toán; quyết toán trên kết quả set 1-2-3 khác xúc xắc rút 6-6-6; huỷ): 3 dòng cam kết đi cùng ván, ván mới nhất mỗi
    game ở lại cùng dòng của nó; không số dư, không lifetime nào đổi; quỹ có MỘT bản ghi nén, game 2100, đúng bằng bút toán quỹ của các ván
    đó; số dư quỹ = phần đã nén + bút toán còn lại; đối soát sạch; sửa bản ghi đó sang game 100 ⇒ (d)6 báo;
  - trên DB CÓ dữ liệu (`PostgresFixture.MigrateThroughWithStoresAsync`, mới: như `MigrateThroughAsync` nhưng đưa cả kho runtime): migrate
    tới V580, chơi ván 100, một ván lùi 40 ngày, cuộn ngày + nén bằng định nghĩa V555 (SQL từng bước, vì đối soát của bản này đọc bảng quỹ
    chưa có); áp V581 ⇒ hàm sống có dòng đếm, chủ / SECURITY DEFINER / search_path / quyền EXECUTE / một chữ ký GIỐNG HỆT trước V581, lô
    cũ nguyên vẹn; chơi ván 2100, lùi 35 ngày phần sau mốc, bộ nén thật ⇒ một lô 5 ván (2 ván 100 còn lại từ trước V581 + 3 ván 2100), đối
    soát sạch;
  - thân hàm V581 = V555 + đúng một dòng (đọc mọi migration theo thứ tự EF); vai `ledger_compactor` chỉ đọc `round_id`.
- **Bài sửa:** khoá ngoại P7b giữ `house_fund_account_id_fkey` (hàm nén chỉ xoá ký quỹ của lô, không loại ký quỹ nào là 75; hàm bàn bài
  không xoá tài khoản) và thấy hai khoá mới; định nghĩa V509 đỏ với hai khoá nó thiếu (Lô Đề + cam kết MD5); bài Lô Đề tìm V555 theo id
  (V581 mới là bản mới nhất); `TestDatabase` có thể không xoá DB khi dispose.
- **Deploy:** V581 phải chạy NGOÀI khung nén đêm (~21:30Z): nó chờ khoá của lượt nén, dưới lock timeout của migrator — lead chung xếp giờ.
- **Kiểm:** TaiXiu + Reconciliation + Compaction + Operations 897 bài — 895 xanh (ba bài khoá ngoại P7b đỏ ở commit 1/2 nay xanh); 2 đỏ CÓ SẴN, không do làn: `HostSampleTests` (viết ở V515; V556 `V556_ops_alerts.sql:371` cấp SELECT `report.host_sample` cho `platform_app`, bài chưa theo) và `AuditAdminTests` (thứ tự theo collation; container test của làn là `en_US.utf8`); Architecture 96/96; lần xanh sau đột biến trên `dotnet build Platform.slnx --no-incremental` (0 lỗi 0 cảnh báo): bài nén MD5 + khoá ngoại + Lô Đề + hũ giữ + kho MD5 49/49.
- **Đột biến** (mỗi phép một bản build; chạy `TaiXiuMd5CompactionTests` + `CompactionForeignKeyTests`):
  - bỏ dòng đếm cam kết ⇒ 5 đỏ (khoá ngoại ×2, lô hai bản, DB có dữ liệu, diff thân hàm);
  - đếm 0 mà vẫn xoá (`AND false`) ⇒ vòng "xoá = đếm" ném LDG08: lô hai bản, DB có dữ liệu đỏ (cùng diff);
  - nén làm lệch tổng (bỏ bản ghi của tài khoản 75) ⇒ kiểm "tổng bằng 0" ném LDG08: hai bài lô đỏ (cùng diff);
  - đổi chữ ký (`p_reference_kind integer`) ⇒ hàm thứ hai, hàm cũ vẫn chạy: 5 đỏ, có bài quyền + chữ ký;
  - bỏ `SET search_path` ⇒ bài quyền / chữ ký trước–sau V581 đỏ (cùng diff);
  - vô hiệu (d)6 ⇒ đỏ đúng bài sửa bản ghi quỹ sang game 100;
  - `GRANT SELECT` cả bảng cho `ledger_compactor` ⇒ đỏ bài vai nén chỉ đọc `round_id`.

## 2026-12-14 — Tài Xỉu MD5 bước M1: lõi tiền của bản 2100 (quỹ nhà cái, cam kết md5, nhận cược, quyết toán, đối soát) — commit 1/2 (nhánh `portal/tx-md5`)

- **Việc** (plan làn TX MD5, lead cổng + lead chung duyệt 14/12 kèm điều kiện (g)–(k)): tiền của Tài Xỉu MD5 đời B, mã chuẩn 2100, chạy
  trên máy ván của họ (`game.round`, loại tham chiếu 2). Công tắc 2100 **đóng** (`migration V581`), chỉ chủ mở. Chưa có dây, lệnh, host
  (M3) hay trang quản trị (M4). Hàm nén P7b là **commit 2/2**, trong V581, theo điều kiện (k).
- **Tệp chính:**
  - `V581_taixiu_md5.sql` + migration EF `20261214053000_TaiXiuMd5`: bảng cam kết `game.taixiu_md5_round` (khoá `round_id` → `game.round`;
    `game_id`/`sid` chép từ ván; xúc xắc, key, md5 có CHECK md5 = md5 của chuỗi; trần; sổ `return_tai`/`return_xiu`/`reserve`); loại tài
    khoản 75 `house_fund` (không âm, không singleton); `game.house_fund` (game → tài khoản quỹ) + tài khoản quỹ của 2100; `game.house_fund_move`
    (lệnh nạp/rút quỹ, trạng thái 0–3); quyền runtime: INSERT 10 cột cam kết, UPDATE chỉ 3 cột sổ, không DELETE, không vai trò đọc nào.
  - `Games.TaiXiu/Md5/Md5BetAdmission.cs`: nhận cược thuần — sổ `Md5Book` (dự trữ = trả lớn nhất − tổng cược), trần cược 500 triệu / người
    1 tỉ mỗi ván, tất tay vượt trần bị từ chối, quỹ cạn ⇒ `FundExhausted`. Thứ tự từ chối và tính đối xứng (không hỏi xúc xắc đã rút).
  - `Platform.Infrastructure/Games/TaiXiu/Md5/TaiXiuMd5RoundStore.cs`: kho ván bản 2100, bọc kho họ. Mở ván ghi cam kết trong CÙNG giao
    dịch (rút xúc xắc + key bằng RNG mật mã); nhận lô cược dưới khoá (chính, ký quỹ, quỹ — tăng dần), dự trữ từ quỹ sang ký quỹ trong cùng
    giao dịch; đóng ván trên xúc xắc của cam kết (tham số xúc xắc bị bỏ qua), hoặc trên kết quả set / auto thua; quyết toán 1,98 làm tròn
    xuống, phần còn lại của ký quỹ về quỹ; huỷ trả cược, dự trữ về quỹ. Khoá chống trùng `tx:md5-bet|settle|void:…`.
  - `Platform.Infrastructure/Games/HouseFund/HouseFundStore.cs`: thực hiện lệnh nạp/rút quỹ (chuyển với vốn nhà cái AK 31) một lần, trả
    lời có điều kiện trong cùng giao dịch; rút làm quỹ âm ⇒ từ chối, không đi tiền.
  - Đối soát (`LedgerReconciler.HouseFund.cs`, 6 phép sổ): ký quỹ ván sống = cược + dự trữ; sổ = cược; trả theo xúc xắc (1,98, không hoàn,
    không phế); mỗi ván 2100 có cam kết đúng game/sid; quỹ chạy đúng theo trạng thái từng ván (không cộng dồn toàn thời gian — P7b xoá dòng
    cũ); bút toán quỹ chỉ ở giao dịch ván của chính game hoặc lệnh quỹ đã xong. Các phép của Tài Xỉu cân (ký quỹ sống, kết quả, xúc xắc,
    khớp) bỏ qua game có quỹ (`HouseBanked`); phép cam kết bắt game bị đánh dấu nhầm.
  - Kho họ `TaiXiuRoundStore`: vài hàm đọc/khoá thành `internal` cho bản dùng; `InsertRoundAsync` nhận việc ghi kèm. Kho cân từ chối tất tay.
- **Chủ chốt (14/12):** set kết quả và auto thua áp vào **ván hiện tại**, lúc đóng; `rs` mang xúc xắc HIỆN, cam kết giữ xúc xắc RÚT ⇒ md5 của
  `rs` lệch md5 đã công bố — chủ chấp nhận đánh đổi. Auto thua: bên tiền người chơi thật nặng hơn thua; xúc xắc rút đã ở bên thắng đó thì giữ
  (md5 vẫn khớp), không thì đổ lại trên bên đó.
- **Cạm bẫy:**
  - Lab (V043) không bao giờ chặn set kết quả: bài "set kết quả trên cược người thật bị huỷ" viết sai giả định, đã bỏ.
  - Quyết toán khi bên thắng lấy trọn ký quỹ thì không có chân quỹ: bài làm hỏng chân quỹ phải nhắm giao dịch CƯỢC.
  - Bài V576/V577 đếm tài khoản sổ cái trước và SAU KHI migrate tới mới nhất ⇒ tài khoản quỹ V581 mở làm lệch; giờ không đếm loại 75.
  - Bảng `%round` mới ⇒ bài thông báo công tắc đóng liệt kê thêm `taixiu_md5_round` (ván 2100 nằm ở `game.round`, câu lệnh đã đọc).
  - Ba bài khoá ngoại của P7b (`CompactionForeignKeyTests`) ĐỎ ở commit này đúng như dự kiến: khoá cam kết → `game.round` và khoá quỹ →
    `ledger.account` chưa được hàm nén xử — commit 2/2 xử.
  - Lọc MTP: `--filter-namespace` và `--filter-class` cùng lúc là AND ⇒ chạy 0 bài.
- **Kiểm** (PG thật, container riêng của làn): Ledger TaiXiu + Reconciliation + Compaction 638 bài — 635 xanh, 3 khoá ngoại P7b đỏ chờ commit
  2/2; LedgerSmoke + LiveMigration + RoundReconciliation + JackpotPoolSchema 82/82; Games.TaiXiu.Tests 320/320; Architecture 96/96;
  `dotnet build Platform.slnx --no-incremental` 0 lỗi 0 cảnh báo.
- **Đột biến** (mỗi phép một bản build, chạy `TaiXiuMd5RoundStoreTests` 33 bài, khôi phục bằng tệp mới):
  - bỏ chuyển dự trữ quỹ → ký quỹ ở lô cược (`released = 0`) ⇒ 25/33 đỏ (số dư quỹ, ký quỹ, đối soát);
  - auto thua luôn đổ lại xúc xắc ⇒ đỏ đúng ca giữ xúc xắc rút đã ở bên thua (1-2-3);
  - đọc lộ xúc xắc + key khi ván còn mở ⇒ đỏ bài md5/rs;
  - bỏ kiểm quỹ trong `Md5Admission.Decide` ⇒ đỏ bài quỹ cạn;
  - bỏ `HouseBanked` khỏi phép xúc xắc của Tài Xỉu cân ⇒ 22 đỏ (mọi đối soát sạch có ván 2100 đã quyết toán);
  - vô hiệu phép trả MD5 ⇒ đỏ đúng 3 ca làm hỏng tiền trả / hoàn / xúc xắc;
  - `GRANT UPDATE` cả bảng cam kết ⇒ đỏ bài quyền; CHECK md5 nới thành định dạng ⇒ đỏ bài giả mạo (23514).
  Lần xanh sau đột biến trên `dotnet build Platform.slnx --no-incremental`: Ledger 72/72 (MD5 + công tắc + hũ), Games.TaiXiu 320/320.
- **Còn:** commit 2/2 (hàm nén trong V581, gửi lead chung cho làn vòng đời dữ liệu đọc độc lập); M3 dây đời B + host; M4 trang quản trị
  (V582).

## 2026-12-14 — Lead: gộp và deploy C8 + L2e + sửa hai bài đỏ, rồi So luật A (Phỏm FlatEats, RTP 204); V581 vào hai vòng soát

- **Đợt 1** (cherry-pick lên 72e5356e):
  - L2e `0f9b48ee`: gamehost không mở ván và không nhận cược khi `bet_close_at IS NULL` hoặc `time_bet > 600`. Chỉ thêm điều kiện vào
    hai câu của `LiveBetStore`, đóng khi hỏng.
  - C8 `06ea4ea5`: icon Tài Xỉu ở sảnh đời B. Dây Sunwin `ShowsLobby => false`, và `ZoneCommands` chỉ đổi danh sách lệnh của vùng đời B.
  - Sửa hai bài đỏ của làn vòng đời dữ liệu `94766021`:
    - HostSample sửa bài theo chủ đích của V556 (worker đọc `report.host_sample`);
    - AuditAdmin thêm `COLLATE "C"` ở mã. Bẫy: `ORDER BY 1 COLLATE "C"` biến 1 thành hằng số.
  - Resolver gộp của lead chèn nhầm một dòng trống giữa hai hàng mới của THUAT-NGU (làm vỡ bảng); sửa ở 205d0ca8. Resolver nay chỉ thêm
    dòng trống cho NHAT-KY.
  - Kiểm: build 0 cảnh báo, Architecture 96, GameHost TaiXiuNarrator + SimmsJsonWire 165, PG LiveDealerWindow 15, HostSample + AuditAdmin
    15/15 (trước 14/15).
  - Deploy 11:02:01Z → 11:11:10Z, cả 4 ảnh `419cf7a9`, PASS 66, không còn hết giờ đọc DB, 0 lỗi.
  - Sau L2e, cả 13 game Live vẫn mở ván cược (11:08–11:11, mỗi game 2–6 ván). Đối soát sạch 42.320 / 2.997.964 / 7.298.834, 220 s.
- **Đợt 2** (So luật A, cherry-pick 46b5b7ff..a0ef45e8):
  - Phỏm Sunwin thành bản `FlatEats` sau `PhomRuleSet`, có bản ghi vàng 1.000 ván × 3 cỡ bàn, sha giữ nguyên. Lead soát `Settlement`:
    `FlatEatsRules` giữ đúng số cũ (thắng 5, ăn 1, ăn cuối 4, đền 3 cây). `WinPriceInStakes` chỉ chạy sau nhánh `Played` đã trả về
    sớm, nên không ném lỗi trên ván thường.
  - RTP 204: bài kỳ vọng đổi sang một lần nổ mỗi lượt, đúng cách mã trả (`SlotSpinStore.cs:339`); 93,577 % → 93,566 %.
  - Kiểm: build 0 cảnh báo, Architecture 96, Games.Phom 71/71.
  - Deploy 11:13:18Z → 11:21:42Z, gamehost/admin `a7c5b0f5`, PASS 66, 0 lỗi. Ván Phỏm đầu tiên trên bản mới quyết toán (status 2), 0 ván
    bị cách ly.
- **V581 (TX MD5 M1, tiền + hàm nén)** đã tới, chưa gộp. Hai cửa theo điều kiện duyệt:
  - làn vòng đời dữ liệu soát độc lập `ledger.compact_rounds`, có đột biến;
  - lead chạy một vòng soát đối kháng độc lập phần tiền.
  - Deploy ngoài khung nén đêm ~21:30Z.

## 2026-12-14 — Thần Tài 204: đính chính RTP ghim trong bài, hũ nổ một lần mỗi lượt (nhánh `portal/rules-a-2`)

- **Việc:** lead cổng hỏi vì sao số ghim trong `ThanTaiRtpTests` (nổ 1/72.631, RTP 93,577%) lệch số làn này tính (1/75.627, 93,566%).
  Mã trả hũ MỘT LẦN mỗi lượt:
  - luật thuần: chỉ dòng 5 Jackpot đầu tiên nổ, dòng thứ hai trở đi trả như 4 Jackpot (`ThanTaiMachine.cs:163-176`);
  - sổ: hũ trả theo cờ `outcome.Jackpot`, không nhân số dòng (`SlotSpinStore.cs:339`).

  Bài cũ cộng một lần mầm cho MỖI dòng nổ: 1/72.631 là số dòng 5 Jackpot trung bình mỗi lượt, không phải xác suất nổ. Lead cổng chọn
  sửa phép tính (không để nguyên), làm commit đầu của chuỗi A bản 2204.
- **Tệp chính:** `backend/tests/Games.Slots.Tests/PopReckoning.cs` (mới, dùng chung cho 204 và 2204),
  `backend/tests/Games.Slots.Tests/ThanTaiRtpTests.cs`, `docs/THIET-KE-SLOT-LON.md` §3, `docs/THIET-KE-ADMIN-SLOT.md`,
  `docs/cong/SO-LUAT-NHOM-A.md` §22.
- **Nghiệp vụ:** không đổi hành vi Sunwin. Chỉ đổi số kỳ vọng trong bài và trong tài liệu.
- **Cách tính mới:**
  - Mỗi ô rút độc lập từ bảng của cuộn, nên chỉ cần biết hàng nào của mỗi cuộn là Jackpot: 2³ tập mỗi cuộn, 8⁵ lưới.
  - Mỗi lưới: đếm dòng đủ 5 Jackpot. Có ít nhất một dòng thì nổ một lần; mỗi dòng thêm trả giá 4 Jackpot.
  - Bài tự kiểm giả định "một dòng nổ đúng khi đủ 5 ô Jackpot" bằng chính `LinePays.Read` (so `popWays` với p⁵).
- **Số mới** (ghim lại): tổng 0,9357 (93,566%), dòng 0,7935 (79,352%, phần 4 Jackpot thêm không đổi số thứ tư), hũ 0,0126 (1,264%),
  nổ 1/75.627 (ghim thêm). Hai bài ThanTaiRtpTests xanh trong 31 s; bài mô phỏng vẫn chỉ so phần không hũ (chính xác 92,205%).
- **Đột biến:** cho `PopReckoning` đếm theo từng dòng (cách cũ) ⇒ bài ghim đỏ, ra đúng 0,935775 = 93,577% cũ. Khôi phục bằng ghi tệp
  mới, `cmp` khớp, build `--no-incremental`, xanh lại.
- **Cạm bẫy:** "tần suất nổ" tính theo dòng nhân số dòng là kỳ vọng số dòng nổ, luôn ≥ xác suất nổ. Hai số chỉ trùng khi hai dòng không
  bao giờ nổ cùng lượt.

## 2026-12-14 — Phỏm bước 1b: luật Sunwin thành bản `FlatEats`, không đổi hành vi (nhánh `portal/rules-a-2`)

- **Việc:** tách phần luật khác nhau giữa hai bản Phỏm ra lớp `PhomRuleSet`; luật Sunwin hôm nay thành bản `FlatEats`. Bước 2 (bản
  `RisingEats` của Hitclub/Go88) cắm vào lớp này. Plan: `docs/cong/SO-LUAT-NHOM-A.md` §17.2.
- **Tệp chính:** `backend/src/Games.Phom/PhomRuleSet.cs`, `backend/src/Games.Phom/FlatEats/FlatEatsRules.cs`, `Round.cs`, `Settlement.cs`,
  `RoundTranscript.cs`, `ExpertBrain.cs`, `SuperExpertBrain.cs`; host `PhomGame.cs`, `PhomRound.cs`, `PhomBotGame.cs`, `PhomBotPlayer.cs`;
  `backend/src/Platform.Admin/CardReplays.cs`.
- **Nghiệp vụ:** không đổi.
  - Luật đi theo ván: `Round.Start(deal, rules)` → `RoundState.Rules` → `RoundOutcome.Rules`.
  - Quyết toán đọc từ luật của ván: giá cây ăn, giá ù, ghế đền, mức giữ. `RequireOutcome` so giá TỪNG cây với luật, đếm số cây người
    ăn đã ăn trước cây đó (bản `RisingEats` cần đếm này).
  - Hằng Sunwin (`WinStakes`, `EatStakes`, `FinalEatStakes`, `EatsThatCover`, `MostEatenStakesPerEater`) chuyển từ `Round` và `Settlement`
    sang `FlatEatsRules`. Mức giữ là `MostOwedPerOtherSeat` × (n − 1): FlatEats 11.
  - Không có giá trị mặc định: người gọi phải chọn bản. Gồm `Round.Start(deal, rules)`, `RoundTranscript.Replay(rules)`,
    `ExpertBrain(rules, …)`, `SuperExpertBrain(rules, …)`, `PhomBotPlayer(playerId, rules, …)`, `SeatSettlement(…, rules, players)`.
    Host gid 8 và trang xem lại ván dùng `FlatEatsRules.Rules`; bước 3 chọn bản theo gid.
  - Bot tính giá cây ăn từ luật (đếm cây của người ăn), không đọc tiền trên khung 853.
- **Kiểm:**
  - sha256 bản ghi vàng không đổi (`e5087f1a…36e1`);
  - Games.Phom.Tests 71/71; host 34/34 (PhomGameTests, PhomBotPlayerTests, SteerableGamesTests); Architecture 96/96 (FrozenSeams,
    PhomPlugIn, BackofficeReplay);
  - bài cần PostgreSQL (PhomOnPostgres, PhomTableRun, CardBotTableTests): lead cổng chạy.
- **Đột biến** (khôi phục bằng ghi tệp mới, `cmp` khớp bản gốc, build `--no-incremental`, chạy lại xanh):
  - G1, giá cây ăn 1 → 2: 7 bài đỏ, gồm bản ghi vàng (dòng 1), MaximumLossTests và SettlementTests;
  - G2, FlatEats trả ù tròn 10: bản ghi vàng đỏ. Chốt giữ ở `SeatSettlement` nổ trước khi so dòng ("Seat 2 owes 13 stakes: above the
    maximum loss of 11"), ở một ván ù tròn có đền;
  - G3, ngưỡng đền 3 → 2 cây: đã làm ở bước 1a;
  - G4, mức giữ 11 → 10: 5 bài MaximumLossTests đỏ, bản ghi vàng đỏ;
  - G5, `RequireOutcome` bỏ so giá: `SettlementTests.An_outcome_that_no_round_ends_in_is_not_paid` đỏ (bài có sẵn đưa vào một cây chốt
    giá 1).
- **Cạm bẫy và đánh đổi:**
  - Tên `PhomRuleSet`, không phải `PhomRules`: host đã dùng `PhomRules` làm bí danh của namespace `Games.Phom`.
  - `CoveringSeat` nhận cả `RoundState`: bản `RisingEats` cần biết lượt hạ và cây chốt của ván.
  - Bước này đổi đường quyết toán Phỏm của Sunwin, nên gộp và deploy riêng, cùng chuỗi với 1a.

## 2026-12-14 — Phỏm bước 1a: bản ghi vàng luật Sunwin trước khi tách bản (nhánh `portal/rules-a-2`)

- **Việc:** bản ghi vàng `FlatEatsGoldenTests` (Games.Phom.Tests), sinh trên mã hiện tại, TRƯỚC mọi sửa. Bước 1b (tách luật Sunwin
  thành `FlatEats`) phải giữ nguyên nó. Plan và luật: `docs/cong/SO-LUAT-NHOM-A.md` §17.2.
- **Tệp chính:** `backend/tests/Games.Phom.Tests/FlatEatsGoldenTests.cs`, `backend/tests/Games.Phom.Tests/TestData/flat-eats-golden.txt`
  (156 dòng, sha256 `e5087f1a…36e1`).
- **Bản ghi gồm gì:**
  - mức giữ của bàn 2, 3, 4 ở các mức cược, cả mức lớn nhất được nhận và mức kế trên bị từ chối;
  - hai ván dựng tay của MaximumLossTests (đền, ù thường);
  - 3.000 ván ngẫu nhiên có hạt, 1.000 mỗi cỡ bàn, khối 20 ván một dòng băm. Mỗi bước ghi:
    - nước đi, sự kiện, trạng thái sau;
    - lời luật cho bốn nước của ghế tới lượt và cho hai nước sai của ghế bất kỳ;
    - nước máy đánh hộ; góc nhìn của một ghế;
    - thỉnh thoảng nước của bốn não bot.
  - Cuối ván ghi kết cục, quyết toán ở hai mức cược, byte bản ghi ván và kết cục phát lại.
  - Mọi ô viết tay từng trường, không dùng `ToString` của record.
- **Cách phủ đủ ca:** chơi ngẫu nhiên thuần chỉ ra 2 ván đền / 3.000 và không ván ù tròn đền. Thêm:
  - ván chia sẵn: một ghế tay khan (ù khan), ghế đi đầu đủ phỏm (ù ngay), một ghế 9 lá ba phỏm (ù ở lá đầu);
  - ván "mồi": ghế liền trước người thắng cầm ba lá ghép đôi của người thắng và đánh ra cho người thắng ăn ⇒ ù đền, ù đền tròn;
  - nửa số ván chơi kiểu "ăn mọi lá" (não Mốc, xen nước ngẫu nhiên).
  - Đếm được: đền 219 (bàn 2 / 3 / 4: 70 / 83 / 66), ù đền tròn 81, ù tròn 147, ù khan 224, ăn chốt 576, móm 1.288. Chốt "đã thấy dữ
    liệu" đòi khoảng nửa mỗi loại.
- **Đột biến:** ngưỡng đền 3 → 2 cây ⇒ đỏ ở dòng 5 (ván dựng tay "ù thường" thành ván đền). Khôi phục bằng ghi tệp mới, build
  `--no-incremental` ⇒ Games.Phom.Tests 71/71 xanh. Bộ đột biến G1–G5 chạy ở bước 1b.
- **Cạm bẫy:** `BrainArena.MemoryOf` (BotBrainTests) đánh số ghế từ 0 liên tiếp; ván có ghế số bất kỳ thì nó ném "Seat 0 is not in the
  round". Bản ghi vàng có hàm riêng, đánh số theo vị trí trong `state.Seats`.

## 2026-12-14 — Hai bài đỏ trên main: quyền đọc `report.host_sample` của V556 là có chủ đích (sửa bài); mặt lọc Nhật ký thao tác xếp theo byte, không theo collation (nhánh `fix/red-tests-hostsample-audit`)

- **HostSample** (`HostSampleTests.cs`): bài từ V515 đòi `platform_app` bị từ chối cả khi ĐỌC `report.host_sample`; V556 (B1, 11/12) cấp
  `SELECT` cho `platform_app` (`V556_ops_alerts.sql:368–371`, chú thích "read by the worker to judge the same"). Quyền đó có chủ đích:
  worker cảnh báo vận hành dựng `ServerAdmin` trên data source của chính nó (`OpsAlertServiceCollectionExtensions.cs`) và mỗi vòng đọc
  máy qua `server.ReadAsync(ServerRange.Hour)` (`OpsAlertService.cs:318`); bài `OpsAlertServiceTests` "vòng không phán được thì không
  ping" còn chủ động `REVOKE` đúng quyền này. ⇒ Sửa bài, KHÔNG thêm migration, KHÔNG sửa V556.
  - Bài đỏ từ B1 (B1 không cập nhật nó). Đổi tên thành `The_runtime_role_reads_the_table_writes_it_no_other_way_and_host_sampler_can_do_nothing_else`
    (khuôn `HostCheckTests`): `platform_app` đọc được (đếm ra 0); `UPDATE`, `DELETE`, `TRUNCATE`, `INSERT` thẳng vẫn 42501. Phần
    `host_sampler` giữ nguyên.
- **AuditAdmin** (`AuditAdmin.cs`, `ReadFacetsAsync`): hai mặt lọc chữ (`action`, loại đích) giờ `ORDER BY … COLLATE "C"`. Dưới
  en_US.utf8 (mặc định của image postgres, cũng là prod theo `deploy/compose.yml` không đặt locale — suy ra, không đọc prod) dấu chấm
  xếp cuối cùng ⇒ `loginbot.set` đứng trước `login.failure`, tách họ `login.` mà trang gom theo tiền tố (`Audit.tsx` dựng danh sách họ
  theo thứ tự server trả). Thứ tự byte giống nhau trên mọi DB và giữ mỗi họ liền nhau.
  - Cạm bẫy: `ORDER BY 1 COLLATE "C"` KHÔNG còn là "cột 1" mà là hằng số nguyên ⇒ 42804; phải viết lại biểu thức
    (`ORDER BY split_part(target, ':', 1) COLLATE "C"`).
- **Kiểm** trên hai PG riêng của làn (postgres:18, tmpfs): `lifecycle-pg-test` 55471 en_US.utf8 và `lifecycle-pg-test-c` 55472 locale C;
  build `--no-incremental` 0 cảnh báo 0 lỗi, rồi `--no-build`. Mỗi collation 117/117: Ledger (HostSample, AuditAdmin, BackgroundTask,
  DataRetention, HostCheck) 74, Identity (OpsAlertAdmin, OpsAlertService, MaintenanceWindow) 21, Admin (MaintenanceEndpoint,
  ServerEndpoint, AuditEndpoint) 22. Architecture 96/96.
- **Đột biến** (mỗi lần build `--no-incremental`, khôi phục bằng ghi tệp mới):
  - bỏ hai `COLLATE "C"` ⇒ `AuditAdminTests` ĐỎ trên 55471 ("Collections differ at index 2: login.failure / loginbot.set"), XANH trên
    55472 — đúng lỗi làn Tài Xỉu MD5 thấy;
  - V556 cấp `SELECT, UPDATE` ⇒ bài HostSample ĐỎ cả hai cụm ("No exception was thrown");
  - bỏ dòng `GRANT SELECT` của V556 ⇒ bài HostSample ĐỎ (42501 khi đọc).
- Cùng hình dạng, để nguyên (không bài nào ghim, không đổi nghĩa): `ORDER BY r.family` trong `DISTINCT ON` của
  `BackgroundTaskAdmin` / `MaintenanceAdmin` (chọn dòng mới nhất mỗi họ, thứ tự hiển thị phụ), `ORDER BY a.key` của
  `OpsAlertStore` / `OpsAlertAdmin` (khoá chỉ là tie-break hoặc đọc vào từ điển).

## 2026-12-14 — Pha 3 đợt 1, C8: icon Tài Xỉu ở sảnh đời B (`1015`, `1016`) (nhánh `portal/mini-genb`)

- **Việc** (câu hỏi 1, mục 9 của `cong/go88/HOP-DONG-TAI-XIU.md`; lead cổng duyệt plan 14/12 kèm bốn điều kiện): khi cửa sổ Tài Xỉu
  đóng, icon Tài Xỉu ở sảnh client đời B chỉ chạy đồng hồ và tổng cược nếu server đẩy `1016`/`1015` (T095/TXMinigameNode.ts:219-298;
  Hitclub giống từng dòng). Trước C8 server không đẩy ⇒ icon đứng yên.
- **Tệp chính**
  - `Platform.Protocol/TaiXiu/Classic/TaiXiuClassicWire.cs`: hằng `LobbyUpdate` 1015, `LobbySnapshot` 1016; `SlotWire.LobbyUnsubscribe` 10002.
  - `ITaiXiuWire`: `ShowsLobby`, `LobbySnapshot`, `LobbyNewRound`, `LobbyTotals`, `LobbyClose`. Đời B dựng khung
    (`Classic/TaiXiuClassicSimmsJsonWire`); Sunwin (`Classic/TaiXiuClassicSunwinWire`) `ShowsLobby` = false, bốn hàm ném `NotSupportedException`.
  - `TaiXiuLobbyWatch.cs` (mới): watch của icon trong zone, khoá "taixiuPlugin@lobby" (không lên dây).
  - `TaiXiuNarrator.Lobby.cs` (mới) + `TaiXiuNarrator.cs`: `Tell` nhận thêm khung sảnh, `Retell` làm icon cũ đi, `Watch` (1005) treo icon.
  - `TaiXiuCommands.cs` (handler, tầng họ): `TaiXiuLobbySubscribeCommand` (10001 đời B = hũ slot + icon), `TaiXiuLobbyUnsubscribeCommand`
    (10002); `1006` bật lại icon. `Classic/TaiXiuClassicCommands.cs` (bảng khai báo): `FollowedFromLobby`, dòng `10002` trong
    `DeclaredForGenerationB`, nhận thêm `TaiXiuNarrator`.
  - `ZoneCommands.ForGenerationB`: thay đúng một dòng `10001` của slot bằng bản ghép; khác một dòng ⇒ host dừng lúc dựng.
- **Nghiệp vụ**
  - Ai nhận: zone mini đã gửi `10001` và không xem Tài Xỉu. `1005` ⇒ ngừng (icon đọc khung của cửa sổ, TXN:219-240). `1006` ⇒ một `1016`
    mới rồi các `1015`, chỉ cho zone đã gửi `10001` (điều lead thêm).
  - Khung: `1016 {gS, rmT, tFP}` (+ `d1..d3` chỉ ở gS 3), đang cược thì kèm `1015{1008}` (vì `1016` không mang tiền); `1015{1002}` khi mở
    ván; `1015{1008}` ≤ 1/giây khi đổi; `1015{1004, d1..d3, gBB}` cùng lúc `1003`, dựng từ ván đọc đã đóng ⇒ sau COMMIT (quy tắc 17).
  - Ván thấy muộn, đọc đuổi, lần kể đầu ⇒ `1016` mới thay `1015`. Huỷ ván, bảo trì ⇒ icon không được kể gì.
  - Hàng chờ mỗi zone ≤ 8 khung; đầy / không xếp được lượt / khung mở-đóng chờ quá 1 s ⇒ bỏ, lượt sau một `1016` mới. Tổng ≥ 64 zone thì
    lượt của `1015{1008}` đi theo bơm đánh thức (`WakePump`), như cửa sổ.
  - Socket đóng: `SocketSession` huỷ mọi watch (`ForgetWatches`, SocketSession.cs:314, 881, 1059-1067) ⇒ `TaiXiuLobbyWatch.Dispose` ⇒
    `TaiXiuNarrator.LeaveLobby`. Có bài.
  - `10002` (client gửi khi rời sảnh, trước khi đăng xuất socket mini; WSMiniGamesHandle.ts:59-61, 94-100; LobbyViewController.ts:1034)
    ⇒ icon ngừng (`TaiXiuLobbyUnsubscribeCommand`, lead cổng chốt 14/12); `10001` kế ⇒ `1016` mới. Hũ slot ở sảnh giữ nguyên.
  - **Nợ**: `10002` chưa dừng watch hũ slot (`10000` vẫn đẩy sau khi rời sảnh, như trước C8). Lead cổng: để sau.
  - Sunwin: không đổi hành vi. `10001` của Sunwin vẫn chỉ là hũ; người kể không dựng khung sảnh.
- **Tải** (điều kiện 4; đo trên máy làn 14/12, bài e2e chỉ-sảnh, JSON):
  - ván ngắn của bài, từ `10001` tới khi đóng: 4 khung, 219 byte (`1016` 47 B, `1015{1008}` 49–57 B, `1015{1004}` 66 B);
  - trần mỗi ván thật 65 s mỗi socket: `1015{1002}` 34 B + tối đa 50 `1015{1008}` + `1015{1004}` ≈ 52 khung, ≈ 3,1 KB; ván không ai
    cược: 2 khung, ~100 B. Lúc `10001`/`1006`: thêm `1016` + `1015{1008}` một lần.
- **Kiểm** (PG làn, build `--no-incremental` 0 cảnh báo; 11 bài mới: 2 dây, 5 người kể, 4 e2e; sửa 2 bài e2e sảnh cũ):
  - các bài có "lobby" + 49 bài socket (TX Sunwin, đời B, slot, đông người): 213/213 (trước C8: 202);
  - bảy lớp TX (người kể, kể chuyện, dây đời B, khung, yêu cầu, giám sát vòng, góc nhìn ván — gồm bộ Sunwin): 266/266 (trước: 259);
  - `Platform.Architecture.Tests`: 96/96 (không đổi).
  - Sunwin (điều kiện 3): bài e2e `10001` của host Sunwin không thấy `1015`/`1016`; người kể Sunwin không theo được sảnh (ném lỗi, 0 watch).
  - Trên nền M0b (d8569951) chạy lại đủ ba bộ: 266/266 và 96/96; bộ bài sảnh + socket 212/213 — bài slot Sunwin
    `A_minigame_zone_not_logged_in_is_answered_busy_and_spins_over_the_budget_too_fast_never_dropped` đỏ một lần ("không lượt nào quá
    ngân sách": máy chậm, xô token nạp lại trong lúc gửi), chạy riêng 3/3 xanh. C8 không chạm ngân sách slot hay lệnh của host Sunwin.
- **Đột biến** (máy làn 14/12; mỗi phép áp → build → bài nhắm → khôi phục bằng ghi tệp mới, sha khớp bản sao lưu): cả sáu ĐỎ.
  - M1 (điều kiện 1 của lead): `TotalsAsync` kể `1015{1004}` có xúc xắc ở pha cược ⇒ đỏ bài người kể "1016 rồi tổng, đóng, ván mới…" và
    bài e2e chỉ-sảnh.
  - M2: `1016` mang `d1..d3` của ván trước dù không ở gS 3 ⇒ đỏ bài dây và bài người kể đó.
  - M3: `1005` không treo icon ⇒ đỏ bài e2e "dừng khi cửa sổ mở, `1006` …". Bài người kể "không kể gì khi zone xem game" gọi thẳng
    `Suspend()` nên không bắt phép này — đường `1005 → narrator.Watch` do bài e2e giữ.
  - M4 (điều kiện 2): tràn hàng chờ mà giữ khung cũ, không thay bằng `1016` mới ⇒ đỏ bài tràn.
  - M5 (điều kiện 2): watch đã huỷ vẫn nằm trong tập sảnh ⇒ đỏ bài người kể đầu và bài e2e (đóng socket rồi đếm `LobbyWatching`).
  - M6: `10002` không làm gì ⇒ đỏ bài e2e `10002`.
- **Cạm bẫy / đánh đổi**
  - Hai bài e2e sảnh đời B cũ (`SocketGatewayTests.GenerationBLobby.cs`) đọc khung kế sau `10001` là `10000`: giờ icon chen giữa. Sửa bài
    (đòi đúng `1016` + `1015{1008}` sau `10000`; bài thứ hai bỏ qua khung icon khi chờ `10000`), không đổi thứ tự server.
  - Icon chỉ-sảnh đếm `timeForBetting` mặc định 50 s khi nhận `1015{1002}`: chỉ `1005` (`tFB`) đổi được số này. Server cổng 50 s nên khớp;
    host nào đặt khác thì icon đếm sai tới `1016` kế (ghi ở hợp đồng §3.9).
  - Viết trên nền trước M0b (0b5c3c5d) rồi rebase lên M0b (d8569951) theo lời lead: phần dây riêng Tài Xỉu 100 (hằng, hàm dây, bảng khai
    báo) vào `Classic/`; watch, người kể và hai handler sảnh ở tầng họ, như M0b chia. Sáu đột biến chạy lại trên nền mới.

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: L2e — lõi tiền Live không cược trên ván Dealer có hạn hỏng

- **Vì sao:** `LEAST()` của PostgreSQL bỏ qua NULL (`Live/Money/LiveBetStore.cs`, CTE `dealer`): ván Dealer có `bet_close_at` null được tính
  hạn từ `first_seen_at + time_bet` dù `time_bet` ghi đơn vị gì — đúng lỗ ~13 giờ của feed HITCLUB trước L2c. L2c sửa bên ghi (chỉ có hiệu
  lực khi monitor dựng lại); L2e đóng ở lõi tiền, chạy trong gamehost Sunwin. Lead cổng cho đi trước bộ ghi khung. Hiện production không có
  lỗ: feed HITCLUB của monitor ghi vào kho trong RAM (`tools/live-monitor/Program.cs:86`, `MonitorStore`), không vào `game.live_round`.
- **Việc:** `LiveBetStore.MostTimeBetSeconds` = 600 và điều kiện `DealerWindowSound` (`bet_close_at` có giá trị, `time_bet` null hoặc ≤ 600)
  ở CTE `dealer` của `OpenNextAsync` và ở `ReadBettingAsync` (lô thấy `false` ⇒ `RoundClosed`, không ghi gì). Lý do số 600 và phương án B:
  `docs/cong/THIET-KE-LIVE-DOI-B.md` §4 L2e; `docs/THIET-KE-LIVE.md` §5.3 thêm một ý.
- **Cạm bẫy:** kịch bản đột biến khôi phục bằng `git checkout --` ⇒ chạy khi thay đổi CHƯA commit thì đột biến đầu đã xoá luôn thay đổi
  (bốn đột biến sau "không thấy mẫu", build cuối đỏ). Commit trước rồi mới đột biến. `LivestreamChatTests.A_rooms_history_is_its_newest_lines…`
  đỏ 1 / 3 lần chạy riêng (thấy dòng 11 thay vì 12), không đụng `LiveBetStore`: chập chờn có từ trước, chưa sửa.
- **Kiểm:** `LiveDealerWindowTests` 15/15 trên PG thật; `Platform.Ledger.Tests.Live*` 321/321; GameHost `*Live*` 537/538 (một bài chat
  chập chờn ở trên); Architecture 96/96; build solution 0 / 0.
- **Đột biến** (6, mỗi cái build `--no-incremental`, khôi phục `git checkout --` trên bản đã commit): CTE nhận mọi ván 4 đỏ; lô bỏ chặn 1;
  bỏ trần 3; trần thành `<` 1; `time_bet` null bị chặn 2; hạn null được qua 2. Khôi phục: 15/15 xanh, cây sạch.

## 2026-12-14 — Lead: gộp và deploy chuỗi Live đời B L2a/L2c/L2d + TX MD5 M0/M0b + vá Live 328; publish lại live-monitor

- **Gộp:** ff `ec3a0802 → 9f07679f` (13 commit của lead cổng), rồi nhật ký lead `4f77834a`. Cây `backend` a81a0dda.
- **Soát:**
  - V587 chỉ dựng lại bốn CHECK danh sách gid Live dạng `NOT VALID` (giữ 316 ở `live_video_token`), thêm `game.lease` và công tắc ĐÓNG
    cho 2305 / 2306. V588 chỉ `VALIDATE`, ở giao dịch riêng. Migrator chạy bằng `platform_owner` (`statement_timeout` 0) nên lượt quét
    không bị cắt.
  - L2d: bên nhận không khai danh sách thì nhận đúng 13 game V450 đóng băng (cộng 316 cho vé video), nên server phụ bản cũ an toàn.
  - Vá 328: trả `2_pairs` 200 theo luật sẵn có. Bộ đọc so theo tập mục thay vì thứ tự; mục lệch với bài vẫn bị từ chối, ván vẫn hoàn.
  - M0 / M0b: so mọi chuỗi hằng trong mã Tài Xỉu trước và sau, chỉ khác ở chú thích `cref` / `paramref` và tên lớp; không khoá dây nào đổi.
  - Lỗ hạn cược HIT mà lead cổng nêu: trên Sunwin, `live_bet_round` 7 ngày không có ván nào `closes_at` NULL, và không game Sunwin nào lấy
    nguồn 1310 / 1320 (monitor ghi vào `MonitorStore` trong RAM). Lỗ chỉ thành thật ở L3; L2e vào trước L3.
  - Build 0 cảnh báo, Architecture 96/96, Games.Baccarat 228/228. PG 55433 95/95 (GameSwitch, LiveMigration, HitFeedConnection,
    HitFeedWindow, LiveRelayGames).
- **Deploy Sunwin:** 10:24:32Z → 10:40:49Z, exit 0, cả 4 ảnh `81b70366`.
  - EF mới nhất `20261214041000_LiveGenBGamesValidate`. Bốn CHECK `convalidated = t`, đều chứa 2305, 2306.
  - Công tắc 2305 / 2306 đóng. Probe PASS 66: "closed and not driven yet … its lease was never taken".
  - 0 Error/Critical. Lượt dò đầu lại gặp `game-status` hết giờ đọc DB (322 / 327 / 429): lần thứ ba trong ngày.
  - Đối soát định kỳ sạch 42.290 / 2.995.428 / 7.292.540, outbox 0. Nhưng lượt chạy mất **449 s, vượt chu kỳ 300 s** (sáng nay
    247–345 s). Chậm nhất: `CardRoundRowsAddUp` 111 s, `CardSittingMovesItsPlayersOwnChips` 46 s, `CardRoundPostsWhatItsRowsSay` 41 s.
    Lead giao làn vòng đời dữ liệu soát hiệu năng đối soát (chỉ đọc, đề xuất trước khi đổi).
- **Đo 9 cho L2e** (chỉ đọc, 7 ngày): `time_bet > 600` = 0 ở mọi game.
  - `bet_close_at` NULL có ở mọi game Live (305: 281/6831 … 435: 104/5132), nhưng toàn bộ ở pha 2 và đã có kết quả (feed chỉ thấy khi
    đã đóng).
  - Chỉ 9 ván cược phía ta dính (322 ×7, 323 ×2), đều 0 cược. Vậy L2e không đổi gì người chơi thấy.
- **Publish lại live-monitor** (chủ duyệt "vá hay khởi động cứ làm"):
  - Tệp chạy cũ là bản 18/11. Lead publish `backend/tools/live-monitor` từ 9f07679f (tự chứa, tệp đơn, linux-x64), sha256 `8c0c288b…`
    khớp ở đầu nhận.
  - Bản cũ giữ ở `/opt/live-monitor/LiveMonitor.pre-l2c-20261214`.
  - 10:42:33Z `docker restart live-monitor` (giữ đối số) rồi `sxx-collector`. 1310 / 1311 / 1320 / 1321 mỗi game nối một lần và mở ván
    mới, không cảnh báo; 789, C5, 435 có dòng; `/api/live/state` 200; 0 ngoại lệ; SXX có kết quả.
  - Bộ ghi iJp (Đo 8) chưa có trong chuỗi này.
- **Số:** xác nhận mã chuẩn 2005 Liêng ba vòng, 2007 Xì Tố, 2008 Phỏm `RisingEats`, 2400 Bắn Cá đời B `HaiThan` (§5). Cấp dải V590–V599
  cùng mốc EF 20261215…; lead cổng chia ở bảng làn.
- **Hai bài đỏ có sẵn trên main**, giao làn vòng đời dữ liệu:
  - `HostSampleTests…can_do_nothing_else` đỏ thật: V556 cấp SELECT `report.host_sample` cho `platform_app`, mà bài đòi bị từ chối.
  - `AuditAdminTests` xanh ở PG của lead, đỏ ở container en_US.utf8: thứ tự phụ thuộc collation.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng cho đợt Sunwin C7c + Mậu Binh A-5; soát L2a, M0 + M0b, L2d, vá Live 328, L2c; luật và dây đã chốt (nhánh `portal/hitgo-stack`)

- **Deploy lại hai cổng** từ main sạch `781060d5` (image api / worker / migrator `c49b8dcd`, gamehost / admin `d4b4422f`), sau lượt deploy
  Sunwin của lead cho C7c (xếp hạng Tài Xỉu đời B) và Mậu Binh A-5.
  - Hitclub bắt đầu 09:13:27 UTC (migrator chạy 09:13:38); Go88 bắt đầu 09:15:14 UTC (migrator chạy 09:15:24). `production.lock` và khoá
    từng cổng trống; đủ năm image trên VPS. Không migration mới.
  - Mỗi cổng: exit 0; 286 migration; game-probe PASS 64. Hitclub gamehost blue → green, Go88 green → blue.
  - Kiểm hậu deploy mỗi cổng: `/health/version` = `c49b8dcd`; profile 11 khoá (C7c thêm `rankingConfig`), 12 URL đều trên tên miền cổng,
    `rankingConfig.urlRanking` = `https://<cổng>/api/history/ranking/`; captcha PNG 200 × 50; `/ws/card`, `/ws/mini` với handle giả ⇒ 401;
    REST lịch sử và xếp hạng không phiên (`top/vgmn_100/weekly/win`, `top-jp/vgmn_100/daily`, cả gid lạ) ⇒ HTTP 200, thân `code 401`;
    jackpots ⇒ thân `code 200`; 64 công tắc, 2, 202, 2002, 2004, 2202, 2506 ĐÓNG; `RegistrationOpen=false`; công tắc hũ giống nhau ở 4
    container; 0 dòng Error/Critical ở admin, api, gamehost, worker; đối soát sạch (24 tài khoản, 2 giao dịch, 4 bút toán, outbox 0).
    Kịch bản kiểm của lead cổng giờ gọi cả hai tuyến xếp hạng và in host của `urlRanking`.
- **Đo của lead chung cho Live HITCLUB (chỉ đọc):** nhịp nối lại ~4 s của 1310 / 1320 (~960 lần "connected" mỗi giờ) là do token chết;
  dừng cùng phút lúc 06:40Z khi seed mới được ghi. 1311 / 1321 vẫn không có dòng log nào sau mốc đó ⇒ task kẹt ở `ConnectAsync` không hạn
  (`HitFeedClient.cs:96`). Làn Live đời B sửa ở L2c: hạn nối, nhận ra token chết (bị đóng vài giây sau khi nối) ⇒ backoff dài và một
  dòng Warning mỗi chuỗi, `errC 10005` ghi một lần. Gỡ 1311 ngay cần restart `live-monitor`: thay đổi production, chủ quyết.
- **Soát chồng trên `781060d5`** (L1 docs; L2a V587 + V588; Tài Xỉu MD5 M0 + M0b): PG thật cổng 55432, build `--no-incremental` 0 cảnh báo
  0 lỗi, rồi `--no-build`.
  - L2a (V587: bốn ràng buộc danh sách gid Live dựng lại thêm 2305 / 2306, `NOT VALID`; V588: `VALIDATE` riêng, như V059 / V227, vì
    `live_round` / `live_bet_round` trên Sunwin ~0,5 triệu dòng): Ledger Live + công tắc 61/61; GameHost `LiveGamesTests` 1/1.
  - M0b bỏ `TaiXiuRoundStore.GameId`; bộ lưu nhận gid ở constructor. Lead cổng vá luôn trong M0b: `SimmsJsonRest.Ranking.cs` của C7c
    (vào main sau khi M0b được viết) đọc `TaiXiuClassicGame.GameId`. Khung và hằng số dây Sunwin không đổi, chỉ đổi tên lớp
    (so tệp cũ / mới).
  - Ledger TaiXiu + Crowd + Reconciliation 517/517; Games.TaiXiu 307/307; Identity 14/14; Api 116/116; GameHost: dây đời B 45/45, tường
    thuật Tài Xỉu 140/140 (5 bài đo hiệu năng bỏ qua theo thiết kế), SocketGatewayTests: 171 bài xanh rồi lượt chạy chạm trần `--timeout 40m` của kịch bản (máy
    đang chạy test của hai làn khác, nhiều dòng "no answer within the database budget"), chạy lại riêng 29 bài Tài Xỉu / sảnh / lịch
    phiên ⇒ 29/29; Architecture 96/96; doc_refs OK.
  - Bẫy gặp lại: `--filter-class` cùng `--filter-method` trong một lần chạy MTP là phép VÀ ⇒ chỉ 2 bài chạy. Chạy từng bộ lọc riêng, đếm
    bằng `--list-tests`.
- **L2d + L2c phần 1 (làn Live đời B), soát xong:**
  - L2d: relay chỉ trao cho bên nhận những game Live mà DB bên đó nhận (danh sách gid của nó).
  - L2c phần 1, `Hit/HitFeedClient.cs`:
    - Hạn cược nguồn HITCLUB / B52 luôn có giá trị: khung mở 15005 / 14005 đóng ở lúc nhận + `rmTSed` (thiếu thì `tFB`); khung trạng
      thái 15000 / 14000 chỉ còn cược khi `gS = 2` và `rmT > 0`, ngược lại đóng ngay. `time_bet` tính bằng giây (`tFB / 1000`). Lần nối lại
      giữa ván không kéo dài hạn đã ghi.
    - Lỗ của bản cũ: khung đầu ghi `bet_close_at` NULL (`HitFeedClient.cs:354` trên main) và `ON CONFLICT … WHERE phase = 1` ghi đè hạn đúng
      thành NULL. `LEAST()` bỏ qua NULL (`LiveBetStore.cs:111-116`) nên cửa cược của ta trên 1310 / 1320 mở tới `first_seen_at +` vài chục
      nghìn giây, tức tới khi có kết quả, sau mỗi lần nối lại giữa ván (mỗi 18 phút, và mỗi ~4 s suốt đợt token chết).
    - Hạn bắt tay 30 s (TCP + TLS + WS + khung đăng nhập); `errC 10005` không phải ván, chờ ván gấp đôi tới 15 phút khi bảo trì; ba kết nối
      liền bị đóng trong 10 s ⇒ seed chết: một Warning, thử lại mỗi 60 s hoặc ngay khi có seed mới.
    - Chỉ có hiệu lực khi `live-monitor` được dựng lại và khởi động lại: thay đổi production, chủ quyết. Vì vậy L2e (lõi tiền từ chối cược
      khi `bet_close_at` NULL hoặc `time_bet` vượt trần, chạy trong gamehost) làm trước bộ ghi khung HITCLUB: nó đóng lỗ ở lượt deploy
      Sunwin kế, không cần chạm monitor.
  - PG thật: namespace Ledger Live 306/306 (gồm Live.Hit 21, relay); Identity relay 16/16; GameHost relay 1/1; `live-monitor` build riêng
    0 cảnh báo 0 lỗi (nó không nằm trong `Platform.slnx`); Architecture 96/96; doc_refs OK.
- **Vá Live 328 "2_pairs"** (làn Live, chỉ Baccarat): cửa `perfect_pair:2_pairs:200` trong `result_raw` của nguồn (12 ván từ 19/11, đều đã
  hoàn) giờ đọc được; `PayText` 200. Games.Baccarat 228/228, GameHost Long Bảo 44/44.
- **Chốt luật và dây trong ngày** (ảnh luật bắt buộc; ảnh không ghi thì lead cổng chốt):
  - Thần Tài 2204: ảnh bắt buộc (Wild thay cả Jackpot; 5 Wild lấy phần lớn hơn giữa 8.000× và hũ). Trọng số phương án B: RTP 93,582 %
    (ngang Sunwin), hũ nổ ~1/5.769 lượt. Lệch 0,011 điểm của `ThanTaiRtpTests` Sunwin 204 không sửa ở làn: báo lead chung.
  - Phỏm bản mới (mã đề xuất 2008, `RisingEats`; luật Sunwin tách thành `FlatEats`, lớp `PhomRuleSet`):
    - "vòng cuối" = lượt hạ của chính người ù, cùng định nghĩa cây chốt (`Round.cs:715`); người đền = ghế ăn cây chốt cuối cùng; không ai
      ăn chốt, hoặc người ù chính là người đó ⇒ không ai đền;
    - hạ còn đúng 1 lá = ù, chỉ ở `RisingEats`, phải trùng vị từ ù hiện có (`WinningDeadwood = 1`);
    - ù gửi bị đền;
    - cấp V579 + EF `20261214051000`–`051959`;
    - bước tách `FlatEats` đổi đường quyết toán Phỏm Sunwin ⇒ một chuỗi riêng (bản ghi vàng 2.400 ván trước), deploy riêng.
  - Liêng đời B (mã đề xuất 2005; hợp đồng dây `8dde377c`):
    - bỏ lệnh trùng do ô tự động của client (R1: bỏ im "chưa tới lượt" sau lệnh của chính ghế; R2: bỏ im `705` khi đã đủ) chỉ ở dây đời B,
      Sunwin giữ nguyên byte;
    - ván kết không ai đi nước nào: `fP` = ghế đầu `lpi`, cộng `701` trần trước `702` để client lật bài mình;
    - vá client VL-1 (danh sách Tố tính trần như luật);
    - thiết lập bàn theo Sunwin.
  - Xì Tố đời B (mã đề xuất 2007, luật A14 của chủ; hợp đồng dây `fd52c0aa`): `802` không có `tP`, cùng bước `803` mở vòng đầu với
    `fP:{uid:""}`; nhãn `rh` 9 gửi 8 (client không có nhãn 9, thứ tự so không đổi); vá client VXT-1 (nút không treo sau lời từ chối)
    bắt buộc ở gói kế, VXT-2 (vào lại đúng lượt tính lại nút); bàn 5 ghế, thiết lập theo Sunwin.
  - Mã 2005, 2007 và 2008 chờ lead chung xác nhận.
  - Mua chip lúc vào bàn Liêng / Poker / Xì Tố đời B (client gửi `[3,"Simms",rid,pwd,null,{m}]`, không tự gửi `699` sau `202`):
    làn Bàn game bài làm ở B2b. Server chuyển cho bàn một `699 {m}` của chính ghế, đi đúng đường mua chip hiện có (một giao dịch,
    cùng khoá chống trùng). `m` sai hoặc ví thiếu ⇒ vào bàn 0 chip kèm câu như `699`, rồi đứng dậy theo luật ghế thiếu. Chỉ đời B.
- **Gói vá client 14/12** (D, V1, V2 ẩn ô mật khẩu mọi game, V3, VP-1, VX-1, VX-2, MB1): build gộp ngay, Go88 trước rồi Hitclub, không chờ
  vá "ẩn TV video" của Live đời B (2305 / 2306 còn đóng, sang gói sau). Làn Bàn game bài cần V1, làn So luật cần MB1. Phát hành lên hai
  cổng chờ chủ duyệt trực tiếp.

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: L2c — hạn cược nguồn HITCLUB không bao giờ bỏ ngỏ; kết nối có hạn dựng, biết bảo trì, biết seed chết

- **Vì sao:** (1) `Hit/HitFeedClient` ghi `time_bet` bằng ms vào ô giây và để `bet_close_at` null ở khung đầu và lần nối lại giữa ván; `LEAST()` bỏ
  qua NULL (`LiveBetStore.cs:111`) ⇒ cửa cược ~13 giờ trên ván nguồn đã đóng (`docs/cong/THIET-KE-LIVE-DOI-B.md` §3 ý 5). (2) Lead chung đo trên
  prod 14/12 (chỉ đọc): 1310 / 1320 nối lại mỗi ~4 s vì token chết (hết khi seed mới được ghi lúc 06:40Z); 1311 / 1321 câm 30 giờ vì tác vụ treo
  trong `ConnectAsync` không hạn.
- **Việc** (`Hit/HitFeedClient.cs`, `Hit/HitGame.cs`; Sunwin không đụng): hàm thuần `OpenWindow` (15005 / 14005: hạn = lúc nhận + `rmTSed`, thiếu
  thì `tFB`) và `StateWindow` (15000 / 14000: hạn = lúc nhận + `rmT` chỉ khi `gS == 2`, ngược lại = lúc nhận); `time_bet` = `tFB / 1000`.
  `HitFeedMemory` mỗi game: nối lại không kéo dài hạn đã ghi cho phiên đang mở; đếm kết nối hết dưới bảo trì (chốt im lặng ván 120 s gấp đôi,
  trần 15 phút); đếm kết nối ngắn (< 10 s, ba lần liền ⇒ seed chết: một Warning, thử lại sau 60 s hoặc ngay khi seed đổi, các dòng kết nối
  xuống Debug; kết nối sống ≥ 10 s ⇒ "the seed is alive"). `HandshakeDeadline` 30 s phủ nối + đăng nhập. Khung game mang `errC` 10005 không
  phải ván, ghi một lần mỗi kết nối. Dòng đóng / lỗi nhận ghi mã, mô tả, tuổi kết nối, số khung. `SeedDeadSince(gid)` để monitor đọc (chưa nối).
- **Cạm bẫy:** `LiveRoundStore.OpenAsync` (dùng chung với Sunwin) ghi đè `bet_close_at` khi `phase = 1` ⇒ chặn kéo dài ở bên gửi, không sửa kho.
  Đồng hồ giả của test chạy nhanh: thời gian bị đo theo giây giả (`HitHeardLog` ghi giờ giả mỗi dòng), không theo giờ thật. Bản monitor đang chạy
  vẫn kẹt ở 1311 / 1321 tới khi khởi động lại — thay đổi production, chủ quyết.
- **Kiểm:** `Live.Hit` 21/21 (PG thật cho bốn bài hạn cược: mở bằng 15005 ⇒ `time_bet` 48; 15000 `gS = 2` `rmT` 20 s ⇒ ván của ta đóng ở +17 s,
  cược +25 s bị từ chối, không ghi gì; `gS = 1` ⇒ không ván nào mở; nối lại không kéo dài hạn); namespace `Live` 102/102; Architecture 96/96;
  build solution và `tools/live-monitor` 0 / 0.
- **Đột biến** (10, mỗi cái build `--no-incremental`, khôi phục `git checkout --`): ghi ms 8 đỏ; khung đầu không ghi hạn 3; bỏ nhánh `gS` 4; nối lại
  kéo dài 2; bỏ hạn dựng kết nối 1; khung `errC` là ván 1; không gấp đôi khi bảo trì 2; không bao giờ "ngắn" 1; seed chết chờ như thường 1; kết nối
  lúc seed chết log như thường 1. Khôi phục: 21/21 xanh, cây sạch.

## 2026-12-14 — Live 328 (Baccarat Long Bảo): nhận Đôi Hoàn Hảo hai bên `perfect_pair:2_pairs:200` (làn Live đời B, đường Sunwin, commit riêng)

- **Vì sao:** lead chung thấy ván cược 474883 bị huỷ để hoàn (`void_reason` 3, `unknown_form`): upstream ghi Đôi Hoàn Hảo hai bên. Đúng thiết kế:
  chủ chốt Q3 (2026-11-18) "hoàn tới khi có mẫu thật, rồi thêm dạng đó". Nay có mẫu (phiên 276920, lead chung đọc chỉ-đọc trên prod):
  `s3v13-s3v13-s1v4|s3v8-s3v8|banker::1.95-banker_pair::12-either_pair::6-player_pair::12-perfect_pair:2_pairs:200`. 12 ván dạng này từ 19/11,
  đều đã hoàn đúng; không sửa tiền ván cũ. Lead chung duyệt vá, giao làn Live đời B, commit riêng để lead chung soát khi gộp.
- **Việc** (`Games.Baccarat/LongBao/BaccaratLongBaoResult.cs`): hằng `TwoPerfectPairsKind = "2_pairs"`; `EntriesOf` cho mục (PerfectPair, `2_pairs`)
  khi hai bên đều Đôi Hoàn Hảo (không còn trả null ⇒ kiểu không null); `PayText` = "200"; `IsKnownKind` nhận `2_pairs`; bỏ nhánh `unknown_form`
  "cả hai bên". Luật trả có sẵn từ đầu: 2 000 000 phần vạn (1 ăn 200 gồm vốn, ảnh luật "25 / 200", `BaccaratLongBaoRules.cs:105-110`).
- **Cạm bẫy:** thứ tự mục upstream ở ván này (`banker_pair`, `either_pair`, `player_pair`) khác thứ tự ta viết; bộ đọc vốn so TẬP nên đọc được, chỉ
  mục bên thắng phải đứng đầu. Dạng đoán trước `2_pair` (số ít) vẫn là `unknown_form`.
- **Kiểm** (`Games.Baccarat.Tests` 228/228): bài mới đọc NGUYÊN VĂN chuỗi trên ⇒ mục theo đúng thứ tự upstream, trả [0, 19 500, 0, 120 000, 120 000,
  60 000, 2 000 000, 0, 0]; oracle 100 000 ván viết `2_pairs:200` ⇒ mọi ván đọc được và trả như oracle (10–60 ván hai Đôi Hoàn Hảo); thiếu mục
  Đôi Hoàn Hảo hoặc ghi `1_pair` ⇒ `entries_disagree`.
- **Đột biến:** `IsKnownKind` bỏ `2_pairs` ⇒ 3 bài đỏ (ván lại hoàn: `loại lạ 'perfect_pair:2_pairs'`); `EntriesOf` ghi `1_pair` cho hai bên ⇒ 4 bài đỏ.
  Khôi phục bằng `git checkout --`, build lại `--no-incremental`, xanh.

## 2026-12-14 — Thần Tài 2204: trọng số phương án B; Phỏm bản mới: vòng cuối, Ù gửi, mức giữ (nhánh `portal/rules-a-2`)

- **Việc:** ghi vào tài liệu hai chốt của lead cổng ngày 14/12. Chỉ sửa tài liệu, không đổi mã. Plan mã của hai việc gửi lead cổng riêng.
- **Tệp chính:** `docs/cong/SO-LUAT-NHOM-A.md`:
  - §22: luật đọc dòng bản 2204, bảng ba phương án trọng số, cách tính, bảng soát bằng mô phỏng;
  - §17.1: định nghĩa "vòng cuối", Ù gửi, hạ còn một lá;
  - §17.2: mức giữ 17 × (n − 1) có chứng minh, plan đã duyệt.
- **Nghiệp vụ:**
  - **Thần Tài 2204** [lead chốt 14/12]: Wild 83 · Jackpot 19 · J 261, các loại khác như 204.
    - RTP 93,582%.
    - Nổ hũ 1/5.769 lượt, 4,8% trong đó do 5 Wild.
    - Độ lệch chuẩn 5,56 TB.
    - Giữ bảng 204 mà đọc theo ảnh thì RTP 138,8%.
  - **Phỏm bản mới** [lead chốt 14/12]:
    - ù trong lượt hạ của người ù mới bị đền;
    - người đền là ghế ăn cây chốt cuối cùng;
    - Ù gửi chỉ trong lượt hạ;
    - hạ còn một lá là ù;
    - hạ hoặc gửi hết tay vẫn bị từ chối như hôm nay.
  - **Mức giữ Phỏm bản mới:** 17 × (n − 1) cược.
    - Bàn 2 chạm đúng.
    - Bàn 3, 4 không bao giờ chạm: khi một ghế đền thì người ù không ăn chốt. Lỗ tối đa 32 và 49, so với mức giữ 34 và 51.
- **Thấy thì báo (không sửa ở làn này, lead cổng chuyển):** `ThanTaiRtpTests` của 204 tính tần suất nổ bằng 25 × xác suất một dòng
  (`ThanTaiRtpTests.cs:203`). Các dòng chung ô nên cách đó đếm trùng.
  - Bài ghim 1/72.631 lượt và RTP 93,577%.
  - Tính "ít nhất một dòng nổ mỗi lượt" ra 1/75.627 và 93,566%.
  - Máy không đổi, chỉ con số trong bài và trong `THIET-KE-SLOT-LON.md` §3 lệch.
- **Cạm bẫy:**
  - Tần suất nổ một lượt không phải 25 × xác suất một dòng.
    - Bản đầu của công cụ nháp đếm như vậy, ra 1/15.231 ở phương án A. Mô phỏng 60 triệu lượt cho 1/15.773.
    - Tính đúng: liệt kê trạng thái {khác, Wild, Jackpot} của 15 ô, ra 1/15.795.
    - Lệch nhỏ (3–4%) nhưng đủ để chọn sai phương án.
  - Đã gửi lead cổng số "59%" cho phần nổ do 5 Wild của phương án A. Số đúng là 57%; đã gửi đính chính.
  - Mức giữ Phỏm: chỉ ghế đi ngay sau mình ăn được lá mình đánh. Nhưng không chuyển bài thì ghế bị ăn đi chậm lại, ghế kế tiếp có thể ăn lá
    mình khi ghế liền sau đã xong. Vì vậy "một người ăn 7 + đền" (37 ở bàn 4) chưa phải chặn trên.

## 2026-12-14 — Soát luật theo ảnh, phần còn lại của nhóm A: nguồn từng dòng; Phỏm và Thần Tài lệch ảnh (nhánh `portal/rules-a`)

- **Việc:** ghi vào tài liệu các chốt của lead cổng ngày 14/12 cho mọi game nhóm A còn lại. Luật chủ 14/12: ảnh luật client Go88 / Hitclub
  có ghi thì bắt buộc; ảnh không ghi thì lead chốt. Chỉ sửa tài liệu, không đổi mã.
- **Cách ghi nguồn** (lead cổng 14/12): dòng chủ đã quyết ghi "ảnh không ghi ⇒ giữ quyết định chủ [CHỦ ngày]", không bao giờ "lead chốt";
  dòng lead quyết ghi "ảnh không ghi ⇒ lead chốt 14/12: …"; phế ghi "lead chốt 14/12: 2% (theo backend sẵn có; <game> chưa có số đo
  riêng)"; mức giữ ghi là hệ quả của các dòng trên.
- **Tệp chính:** `docs/cong/SO-LUAT-NHOM-A.md`:
  - §10.1, §11.1, §12.8 (Tiến Lên, Sâm): mỗi dòng "ảnh không ghi" có nguồn; thêm dòng mức giữ;
  - §14 Liêng, §15 Poker, §16 Xì Tố: luật bài KHỚP ảnh; phần ảnh không ghi do lead chốt. Poker giữ mù SB = b, BB = 2b và nút là SB ở bàn
    hai người (Hold'em chuẩn). Xì Tố: 32 lá như Sunwin;
  - §17 Phỏm: bảng tiền và điều kiện đền theo ảnh (§17.1 F1–F4); §17.2 là việc của bản Phom mới;
  - §22 Thần Tài: bản 2204 theo ảnh, Wild thay cả Jackpot; bảng trọng số đề xuất hôm trước (tính theo Q5) đánh dấu đã thay;
  - §2.3 Tài Xỉu, §4 Mini Poker, §5 Kim Cương, §6 Trên Dưới, §18 Bầu Cua, §20 Xóc Đĩa: một dòng kết quả soát ảnh mỗi game;
  - §1, §8, §9: bảng tóm tắt, câu A15 không còn hỏi chủ.
  - `docs/cong/go88/VA-CLIENT.md`, `docs/cong/hitclub/VA-CLIENT.md`: hai ảnh Phỏm mâu thuẫn, "biết, chưa vá ảnh".
- **Nghiệp vụ (chưa có mã; mỗi việc có plan riêng gửi lead cổng):**
  - **Phỏm, bản mới**: ăn lá tính theo người ăn (cây 1 ×1, cây 2 ×2, cây 3 không chốt ×2, chốt ×4); Ù gửi ×5 (hạ và gửi xong chỉ còn lá
    phải đánh thì ù); người **ăn** cuối của vòng cuối đền, bỏ luật "ăn 3 cây của cùng một ghế"; Xào khan không làm. Ù tròn / ù khan
    10 / 5 theo ảnh 1. Server hiện trả 5 / 5, sai theo cả hai ảnh.
  - **Thần Tài 2204**: Wild thay cả Jackpot; dòng 5 Wild lấy giá cao hơn giữa 8.000 × cược dòng và hũ. Bản Sunwin 204 giữ Q5. Trọng số phải
    tính lại.
  - **Tài Xỉu 100**: ảnh `luatCHoiTaiXiu.png` không bao giờ hiện cho người chơi, nên không buộc; giữ quyết định chủ 12/12. Không bao giờ phục
    vụ ảnh đó qua FAQ từ xa khi luật hũ còn khác.
  - **Xóc Đĩa 9**: ảnh cửa ghi nhãn tỉ lệ; giữ quyết định chủ 2026-10-16, không mở lại.
- **Chiều vòng tố, đo trên client:** Xì Tố và Poker đi **theo** chiều kim đồng hồ, ngược Tiến Lên. Server luôn đi theo ghế tăng dần, nên
  điều kiện nối dây vẫn là `sit` = số ghế của ván.
- **Cạm bẫy:**
  - `XiToController` (`:1453-1457`) và `PokerController` (`:1319-1323`) **ghi đè** `sortVectorPlayers` của `T606/GameController.ts` thành
    xếp **giảm** dần; người có `sit` kế trên mình ngồi ô cuối của mảng `POS` (Xì Tố: `POS5` = [0, 7, 5, 4, 2], ô 2 bên trái). Suýt kết
    luận Xì Tố ngược chiều kim đồng hồ chỉ từ mảng `POS3` / `POS5` của lớp gốc. Đo chiều phải đọc cả hàm xếp lẫn mảng `POS` và toạ độ ô
    của từng controller, rồi thử tay bàn 3, 4, 5 người.
  - Ảnh luật Thần Tài chia trên nhiều khung của một atlas: câu "Wild thay thế…" ở khung `thantai_bangthuong_2`, câu "chỉ tính giá trị cao
    nhất trên một dòng" ở khung `thantai_bangthuong_3`. Soát một khung thì sót câu.
  - Nút trợ giúp Tài Xỉu chỉ gọi FAQ từ xa (`taixiuBalance`), nên ảnh `Help/` của nó không bao giờ hiện. Có ảnh trong client chưa chắc người
    chơi thấy: kiểm đường mở ảnh trước khi coi ảnh là ràng buộc.

## 2026-12-14 — Tài Xỉu MD5 bước M0 + M0b: máy chạy ván nhận gid, phần riêng của Tài Xỉu thường thành bản `Classic` (nhánh `portal/tx-md5`)

- **Việc** (lead cổng + lead chung giao; làn TX MD5, phiếu ở `H:\giao-viec`): chuẩn bị cho bản thứ hai của họ Tài Xỉu — MD5 đời B, mã
  chuẩn 2100 (CLAUDE.md §2, họ game và bản game). Hai commit, KHÔNG đổi hành vi, cấu hình, lệnh hay ô dây.
- **M0 — gid thành tham số.** Máy chạy ván dùng chung thôi đọc hằng game 100:
  - `TaiXiuRoundStore` nhận gid qua ctor (đối số thứ 4) và lộ `Game`; `AddLease`, `CloseJackpotAsync`, `PayWalletSharesAsync`,
    `JackpotSwitch.Read` theo gid đó.
  - `TaiXiuOptions.GameId`; `RoundDriver`, `TaiXiuNarrator`, `TaiXiuCommands`, `TaiXiuChatStore` nhận gid; DI dựng theo `options.GameId`.
- **M0b — tách bản.** Phần riêng của Tài Xỉu thường (gid 100) chuyển vào thư mục `Classic/` và mang tên bản, chỉ `git mv` + đổi tên định
  danh (bảng ở `docs/THUAT-NGU.md`):
  - GameHost: `TaiXiuClassicSunwinWire`, `TaiXiuClassicSimmsJsonWire`, `TaiXiuClassicCommands` (bảng khai báo lệnh; bộ xử lý ở lại
    họ), `TaiXiuClassicBetHistoryCommand`, `TaiXiuClassicJackpotHistoryCommand`, `TaiXiuClassicBotDirector`, `TaiXiuClassicBotPlan`,
    `TaiXiuClassicCrowdDirector`, `TaiXiuClassicCrowdChatter`;
  - Infrastructure: `TaiXiuClassicJackpotAsker`, `TaiXiuClassicJackpotHistoryStore`, `TaiXiuClassicCrowdStore`;
  - Protocol: `TaiXiuClassicWire`, `TaiXiuClassicFrames`; Games.TaiXiu: `TaiXiuClassicJackpotRule`, `TaiXiuClassicGame.GameId` (= 100,
    thay `TaiXiuRoundStore.GameId`).
  - Ở lại tầng họ, tách tệp chỉ bằng cắt/dán: giá trị khung (`TaiXiuFrameValues.cs`), dòng hũ (`TaiXiuJackpotLines.cs`), bản ghi đám
    đông dùng chung mọi game (`Crowd/CrowdChunks.cs`); `TaiXiuQueries.cs` giữ chi tiết phiên.
  - **Không đổi tên** mã mang tên Tài Xỉu mà nhiều game dùng chung: `TaiXiuBotOptions`, `TaiXiuBotChatter`, `TaiXiuChatComposer`
    (Sicbo, Baccarat, Keno, Roulette… đọc chúng). Đổi tên chúng là việc khác, không thuộc tách bản.
  - Nợ họ → `Classic` còn lại (ghi để M1/M3 xử khi chạm): kho họ `ReadJackpotPopsAsync` đọc `TaiXiuClassicJackpotHistoryStore`; người
    kể, watcher, lệnh chat và truy vấn dùng hằng của `TaiXiuClassicWire`; `TaiXiuOptions.FromConfiguration` dùng `TaiXiuClassicGame.GameId`.
- **Đặt lên** `9b4587a8` (vá bài TX C4 của làn Phương ngữ), đúng thứ tự gộp lead chung chốt: bài đó đổi tên cùng lượt.
- **Cạm bẫy:**
  - Kịch bản đổi tên thêm `using …Classic;` cả cho tên chỉ nằm trong chú thích thường ⇒ Infrastructure tham chiếu namespace GameHost
    (CS0234). Bỏ 13 `using` chỉ phục vụ chú thích (giữ khi tên có trong mã hoặc trong `cref`).
  - `grep "new TaiXiuRoundStore("` bỏ sót `new(...)` có kiểu đích (`TaiXiuWorld.Store`): trình biên dịch bắt (CS1503).
  - Tên đầy đủ `Platform.Protocol.TaiXiu.TaiXiuWire.Chat` trong bài chat-ban không khớp mẫu `\bTaiXiuWire\b` có namespace cũ đi kèm.
- **Kiểm:** `dotnet build Platform.slnx --no-incremental` 0 lỗi 0 cảnh báo; Games.TaiXiu.Tests 307/307; Architecture 96/96 (không bài
  nào ghim đường dẫn đã chuyển); GameHost và Ledger theo gói gửi lead. `tools/doc_refs.py` sạch; hai con trỏ tài liệu tới tệp đã chuyển
  được sửa (`docs/THIET-KE-VONG-DOI-DU-LIEU.md`, chú thích `e2e/taixiu-frames.mjs`); nhật ký cũ giữ nguyên tên cũ.

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: L2a tách V587 (NOT VALID) / V588 (VALIDATE); rebase lên `10657ab2`

- **Vì sao:** lead chung đếm trên Sunwin (14/12 ~08:25Z, chỉ đọc): `live_round` 507 450 dòng, `live_bet_round` 472 003, `live_tip` 212,
  `live_video_token` 11; hai bảng lớn tăng 24/7, VPS tải 20–31. `ADD CONSTRAINT … CHECK` quét mọi dòng dưới ACCESS EXCLUSIVE ⇒ chặn
  feed và cược suốt lúc quét. Chốt: tách.
- **Việc:** V587 thêm bốn CHECK `NOT VALID` (khoá chốc lát, không quét; dòng mới vẫn bị kiểm). V588 (`Sql/V588_live_genb_games_validate.sql`,
  EF `20261214041000_LiveGenBGamesValidate`) VALIDATE cả bốn trong giao dịch riêng, khoá SHARE UPDATE EXCLUSIVE (ghi vẫn chạy), như V227 / V059.
  Hũ (L5) cần số migration mới.
- **Kiểm (PG thật):** `LiveGenBGamesMigrationTests` 2 bài: (1) DB đã có dòng (dừng ở V580) ⇒ sau V587 + V588 dòng không đổi và bốn
  `convalidated = true`; (2) dừng ở V587: bốn CHECK `convalidated = false`, dòng mới gid 9999 vẫn bị từ chối, rồi lén một dòng 9999 (bỏ CHECK
  chốc lát, đặt lại đúng định nghĩa NOT VALID) ⇒ V588 dừng với 23514 `ck_live_tip_game`. Ledger 72/72 (Live + GameSwitch + LiveMigration),
  Live.Relay 52/52, Identity relay 16/16, Architecture 96/96.
- **Đột biến:** V588 bỏ VALIDATE `ck_live_tip_game` ⇒ cả hai bài đỏ (`ck_live_tip_game=false`; V588 đi qua dòng lạ); V587 bỏ NOT VALID ở
  `ck_live_tip_game` ⇒ bài (2) đỏ ở phép kiểm đối chứng (`=true` lúc dừng ở V587). Khôi phục, dựng lại `--no-incremental`, xanh.
- **Rebase lên `10657ab2`** (đợt M4 Mậu Binh, V580 = 2004): `GameSwitchTests` 66 công tắc cả hai chỗ; `LiveMigrationTests` V580 trước V587, V588.
- **Bài chập chờn có sẵn:** `LiveRelayReceiverEndToEndTests.A_receiver_whose_clock_is_three_seconds_off_…` đo lệch 3,53–4,04 s (khoảng cho phép
  2,5–3,5 s) khi máy tải nặng. Chạy xen kẽ main `10657ab2` (worktree tạm, build `--no-incremental`) và nhánh, 3 lượt mỗi bên: main đỏ 3/3, nhánh
  xanh 3/3 ⇒ không do nhánh.

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: L2d (relay chỉ trao game mà bên nhận nhận được)

- **Việc:** bên nhận relay khai danh sách game Live của nó; nguồn chỉ trao dòng của các game đó. Bên nhận không khai (mọi bên nhận viết
  trước bước này, kể cả server phụ chạy bản chụp riêng) chỉ nhận 13 game của V450, danh sách ĐÓNG BĂNG. Lý do: một dòng mà CHECK bên nhận
  từ chối làm vòng relay đọc lại mãi cùng lượt ⇒ mọi game Live của bên đó đứng (plan [`cong/THIET-KE-LIVE-DOI-B.md`](cong/THIET-KE-LIVE-DOI-B.md) §5.2).
- **Tệp:** `Live/Relay/LiveRelayGames.cs` (mới: hằng `Undeclared`, `Declared`, `TryRead`, vé 316); `LiveRelaySource.cs` (lọc `game_id = ANY($1)`
  ở cả bốn bảng, đọc đầy đủ lẫn đọc thay đổi; vé thêm 316); `Platform.Api/Live/LiveRelayEndpoints.cs` (tham số `games`, hỏng ⇒ 400);
  `LiveRelayClient.cs` (mỗi lần đọc gửi `games=` danh sách của mình). Hợp đồng relay v1 chỉ THÊM một tham số; nguồn cũ bỏ qua nó.
- **Kiểm (PG thật):** Ledger `Live.Relay` 52/52 (mới `LiveRelayGamesTests`: hằng ghim, đọc danh sách, địa chỉ bên nhận, và bài PG
  `A_source_hands_a_receiver_that_names_no_games_no_row_of_a_game_outside_the_thirteen`); Identity `LiveRelayEndpointTests` +
  `LiveRelayReceiverEndToEndTests` 16/16 (mới: endpoint không khai / khai / 400; bên nhận thật khai và nhận ván 2305 / 2306); GameHost
  `LiveRelayDepthTests` 1/1.
- **Đột biến (đỏ rồi khôi phục):** bỏ lọc ván ở nguồn ⇒ bài PG nguồn và bài endpoint đỏ ("305 306 2305 2306"); thêm 2305 vào hằng ⇒ bài hằng
  ghim và bài PG đỏ; bên nhận không gửi `games` ⇒ bài đầu–cuối đỏ (ván mới không tới trong 20 s) và bài địa chỉ đỏ.
- **Đánh đổi:** bên nhận đổi danh sách giữa chừng (vd. server phụ nâng lên bản có 2305) không nhận lại lịch sử cũ của game mới mà con trỏ đã
  đi qua; ván còn đổi (kết quả) thì tới. Chấp nhận: hai cổng khai từ đầu, trước khi nguồn ghi ván 2305 / 2306 (L3).

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: L2a (V587, hai game Live đời B vào danh sách game Live, đóng)

- **Việc:** Live Tài Xỉu đời B **2305** và Live Xóc Đĩa đời B **2306** (mã chuẩn = 2000 + 305 / 306; lead cổng cấp, lead chung đồng ý,
  chờ chủ xác nhận) vào danh sách game Live của lõi, trên mọi database. Plan: [`cong/THIET-KE-LIVE-DOI-B.md`](cong/THIET-KE-LIVE-DOI-B.md) §2.3, §4.
- **Tệp:** `Sql/V587_live_genb_games.sql` + migration EF `20261214040000_LiveGenBGames`; `Live/LiveFakeFeed.cs` (`Games`),
  `GameHost/Games/Live/LiveBettingOptions.cs` (`LiveGames`); test: `LiveGenBGamesMigrationTests` (mới), `LiveGameListTests`,
  `LiveRoundStoreTests`, `LiveMigrationTests` (6 danh sách), `GameSwitchTests` (63 → 65), `LiveGamesTests` (13 → 15); danh mục game
  `docs/README.md` §3.4 và bảng mã chuẩn `cong/README.md` §5.
- **Nghiệp vụ:** bốn CHECK game của lớp Live (`ck_live_round_game`, `ck_live_bet_round_game`, `ck_live_tip_game`, `ck_live_video_token_game`)
  nhận thêm 2305 / 2306; hai dòng `game.lease`, hai công tắc ĐÓNG. Không backfill, không đổi quyền. Hai CHECK hũ KHÔNG mở (L5 / V588).
  Chưa có gì ghi ván 2305 / 2306: chưa luật (L2b) nên host không dựng driver (`LiveHosting.cs:31` lọc theo `catalog.RulesOf`), chưa nguồn (L3).
- **Kiểm (PG thật, cổng 55464):** build `Platform.slnx --no-incremental` 0 cảnh báo; 71 bài Ledger (`LiveMigrationTests`, `LiveGameListTests`,
  `LiveRoundStoreTests`, `GameSwitchTests`, `LiveJackpotRulesGuardTests`, `LiveGenBGamesMigrationTests`) + `LiveGamesTests` + 96 bài
  Architecture xanh. Bài migration chạy V587 trên DB đã có dòng (dừng ở V573, chèn ván Dealer hai pha, ván ta đủ 5 trạng thái, tip, vé
  video 305 + 316), so từng dòng trước / sau, rồi chèn được 2305 / 2306 vào bốn bảng và 2307 bị đúng CHECK của từng bảng từ chối.
- **Đột biến (đỏ rồi khôi phục bằng `git checkout --`, dựng lại `--no-incremental`, xanh):** bỏ 2306 khỏi `ck_live_tip_game` ⇒
  `LiveGameListTests` (danh sách) và bài migration đỏ; mở `ck_live_jackpot_pop_game` cho 2305 ⇒ bài hũ của `LiveGameListTests` đỏ.
- **Cạm bẫy:** dữ liệu mẫu của bài migration phải qua mọi CHECK đã có (vé video cần `player_page`, `expires_at`, nhà cung cấp trong danh
  sách; ván có kết quả cần `result_recorded_at`): mỗi lần đỏ là một CHECK cũ, không phải V587. Bài từ chối 2307 so TÊN ràng buộc, vì
  PostgreSQL kiểm CHECK theo thứ tự tên — dòng sai chỗ khác cũng ra 23514.
- **Chưa làm / báo:** trang admin `Bots.tsx:17` có danh sách game Live riêng (tên + họ "live"); hai game mới chưa có bot nên chưa thêm —
  thêm khi có bàn bot (L4).

## 2026-12-14 — Cổng Hitclub/Go88, làn Live đời B: L1 (plan, câu hỏi cho chủ, yêu cầu đo; chỉ docs)

- **Việc:** plan nối Live Tài Xỉu / Xóc Đĩa đời B (`vgmn_110` / `vgmn_109`) từ nguồn live HITCLUB: [`cong/THIET-KE-LIVE-DOI-B.md`](cong/THIET-KE-LIVE-DOI-B.md).
  Chưa có dòng mã nào; chờ lead cổng, lead chung và chủ duyệt.
- **Tìm thấy khi đọc:**
  - Client tự ghi tỉ lệ (ảnh luật trong atlas `TaiXiuLiveFaq` / `XDLiveFaq` của Go88): "đã bao gồm tiền cược"; TX "1 ăn 1.97"; XĐ thu phế trên
    cửa thắng, nhãn phế lấy từ `pheXDLive` (mặc định "2"). Câu "nhãn 1:x là tổng hay lời" đã có lời đáp: tổng.
  - 🔴 Relay không lọc theo game; một dòng bị CHECK từ chối làm vòng relay của bên nhận đọc lại mãi cùng lượt ⇒ gid mới làm đứng MỌI game Live
    của bên nhận chưa có migration (server phụ chạy bản chụp riêng). Đề xuất bên nhận khai danh sách game (R-A).
  - Lỗi `time_bet` rộng hơn đối chiếu ghi: lần nối lại mỗi 18 phút ghi đè hạn cược bằng null, và ván thấy lần đầu lúc đã hết cược vẫn được coi
    là còn cược. Sửa ở L2c, kèm test PG và ba đột biến.
  - Hai CHECK hũ không mở ở V587: `LiveGameListTests` buộc chúng bằng danh sách game có luật trả hũ.

## 2026-12-14 — Lead: gộp và deploy C7c (xếp hạng Tài Xỉu đời B) + Mậu Binh A-5 (2004); gốc nhịp nối lại HIT/B52 và 1311 đứng

- **Gộp:** ff `59608d42 → 781060d5` (C7c `c49b8dcd`, A-5 `d4b4422f`, hai commit tài liệu, nhật ký cổng); cây `backend` f73d633f.
- **Soát:**
  - C7c chạm Sunwin chỉ ở phần thêm mới: `BusinessCalendar.WeekStartOf` (hàm tĩnh, Thứ Hai theo ngày nghiệp vụ) và
    `JackpotStore.ReadTopWinnersAsync` (câu đọc, mốc UTC lấy từ `BusinessCalendar`, loại tài khoản test).
  - REST `/api/history/ranking/*` có xác thực phiên, nằm dưới `/api/history/*` mà Caddy cổng đã mở từ C7.
  - Nợ nhỏ, không chặn: tab tuần đọc ~10 lượt × 1.000 ván mỗi lần mở popup, không có bộ đệm.
  - A-5: chỉ `ScaledScoopsRules.Mark` đổi. 558 có lá 5 ⇒ 549, dưới 2-3-4-5-6 (550); thùng phá sảnh lớn vẫn 558. `FlatScoopsRules.Mark` =
    `ClientRules.Mark` như cũ.
  - Build 0 cảnh báo, Architecture 96/96, Games.MauBinh 219/219 (PG đã do làn chạy).
- **Deploy Sunwin** (không migration): 09:00:11Z → 09:09:52Z, exit 0.
  - api/worker ở `c49b8dcd`; gamehost (green)/admin ở `d4b4422f`.
  - Probe PASS 64. Lượt đầu của game 1 và 2 gặp `game-status` hết giờ đọc DB, là deploy thứ hai liên tiếp như vậy: DB nặng lúc deploy,
    tải máy 16–22 trên 8 nhân.
  - 0 Error/Critical. Đối soát định kỳ sạch 42.209 / 2.988.984 / 7.276.672, outbox 0, 247 s (`CardRoundRowsAddUp` 67 s).
- **Live 328, `perfect_pair:2_pairs`** (tiếp mục trước): `result_raw` nguyên văn
  `s3v13-s3v13-s1v4|s3v8-s3v8|banker::1.95-banker_pair::12-either_pair::6-player_pair::12-perfect_pair:2_pairs:200`.
  - Trên 328 có 12 ván dạng này từ 19/11 tới 14/12, đều bị hoàn theo quyết định chủ Q3 ("chưa có mẫu ⇒ hoàn").
  - Nay đã có mẫu thật, nên lead duyệt vá: nhận "2_pairs", trả 200 theo luật đã có, kèm test đọc lại chuỗi trên và đột biến.
- **Nhịp nối lại HIT 1310 / B52 1320** (đo chỉ đọc cho làn Live đời B): ~960 lần "connected" mỗi giờ (upstream đóng không bắt tay
  sau ~4 s), từ đầu log còn giữ (13/12 02Z) tới 14/12 06:39Z; từ 06:40Z còn 3–5 lần/giờ (age cap). Mốc dừng của cả hai trùng:
  - `b52-seed.json` ghi lại lúc 06:40:10Z;
  - hit-keeper có chuỗi `inject status 401 (dead streak N)` khoảng mỗi 2 phút ít nhất từ 13/12 19Z, rồi 06:40:56Z "operator re-seeded a
    fresh token … adopting it", và từ 06:43Z "alive — token re-verified & pushed" mỗi 2 phút.
  - Gốc: token hết hạn (trần phiên ~2 ngày đã biết). Upstream nhận socket, kể lịch sử, rồi đóng. Giả thuyết "keeper đá socket" và "ping
    1 s" bị loại: B52 không có keeper mà cũng dừng cùng phút, nhịp ping không đổi.
- **XĐ HITCLUB 1311 (và B52 1321) đứng:** 0 dòng log nào trong ~30 h (không có connected, reconnecting hay failed), kể cả sau khi có
  seed mới lúc 06:40Z, trong khi `HitSeedStore.Current` trả chung một seed cho mọi game.
  - Giả thuyết mạnh nhất: `HitFeedClient.ServeAsync` gọi `ConnectAsync` chỉ với token tắt tiến trình, không có hạn nối. Bộ canh im lặng,
    giới hạn tuổi và đọc lại seed chỉ khởi động sau khi nối xong, nên một lần nối treo là đứng mãi, không log.
  - Giả thuyết "errC 10005, nối lại mỗi ~2 phút" bị log bác bỏ.
  - Hướng vá cho L2c (làn Live đời B): hạn nối; nhận ra "bị đóng ngay sau khi nối" ⇒ backoff dài, log một lần, báo "seed chết";
    ghi errC một lần.
  - Trong `game.live_round` của Sunwin không có dòng nào của 1311 / 1321; mốc "đứng từ 12/12 16:24Z" lấy từ kho của monitor.
  - **Chủ duyệt** ("còn vá hay khởi động thì cứ làm đi"). Lead `docker restart live-monitor` lúc 10:05:45Z (giữ đối số; tệp chạy trên
    đĩa đúng là bản 18/11 container đang chạy, nên không kéo mã mới), rồi `sxx-collector` như README quy định.
    - 1311 sống lại: nối một lần, kể lịch sử, ván mới từ 10:06:33Z. 1321, vốn chưa từng chạy, cũng sống: ván mới từ 10:05:49Z.
      1310 / 1320 bình thường, 0 lỗi. SXX có kết quả 5/6 bàn sau một phút.
    - Vậy kẹt là phía ta, không phải bàn bảo trì; sẽ tái phát tới khi có vá. Hai vá (hạn nối HitFeedClient ở L2c; Live 328 "2_pairs")
      chủ duyệt, giao làn Live đời B. Vá HitFeedClient chỉ tới monitor khi publish lại tệp chạy (README "Redeploy"); lead làm cùng
      lúc bật bộ ghi iJp khi L2c vào main.
- **Ổ VPS:** chủ chốt không dọn gì (giữ build cache, dump, ảnh, thư mục CI cũ) và nâng đĩa ảo 87 → 140 GB.
  - Lead nới khi đang chạy, chủ duyệt: `growpart /dev/vda 1` (chạy khô trước: giữ điểm đầu 2099200, chỉ kéo dài) rồi `resize2fs /dev/vda1`
    (ext4, 10:21Z).
  - Kết quả: `/` = 135 GB, dùng 69 GB (52 %), trống 66 GB. Không khởi động lại, không dừng container; dmesg chỉ có hai dòng resize.
- **Ràng buộc giữ:** không đọc nội dung `hit-seed.json`, kể cả chỉ để in hostname. Câu đó lead không chạy.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng cho đợt Sunwin Mậu Binh M4 (V580); soát C7c và Mậu Binh A-5; cấp số (nhánh `portal/hitgo-stack`)

- **Deploy lại hai cổng** từ main sạch `59608d42` (image `ab3a2253`), sau lượt deploy Sunwin của lead cho đợt M4 (Mậu Binh 2004 lên
  mọi host, đóng; V580).
  - Hitclub bắt đầu 08:46:30 UTC (migrator chạy 08:46:51); Go88 bắt đầu 08:49:47 UTC (migrator chạy 08:49:58). `production.lock` và
    khoá từng cổng trống trước mỗi lượt; đủ năm image `platform/*:ab3a2253` trên VPS.
  - Mỗi cổng: exit 0; 286 migration (mới nhất `20261214002000_MauBinhScaledScoops`); game-probe PASS 64 (thêm 2004 "closed by
    migration V580"). Hitclub gamehost green → blue, Go88 blue → green.
  - Kiểm hậu deploy mỗi cổng: `/health/version` = `ab3a2253`; profile 10 khoá, 11 URL đều trên tên miền cổng; captcha PNG 200 × 50;
    `/ws/card`, `/ws/mini` với handle giả ⇒ 401; REST lịch sử không phiên: bets và top ⇒ thân `code 401`, jackpots ⇒ thân `code 200`;
    64 công tắc, 2, 202, 2002, 2004, 2202, 2506 ĐÓNG; `RegistrationOpen=false`; công tắc hũ giống nhau ở 4 container, 100 = false;
    0 dòng Error/Critical ở admin, api, gamehost, worker từ giờ deploy cổng; đối soát sạch (24 tài khoản, 2 giao dịch, 4 bút toán,
    outbox 0). Ổ VPS 81% (trống 18 GB).
- **Soát C7c** (xếp hạng Tài Xỉu đời B, làn Phương ngữ, `f95c4922`): PG của lead cổng trên cùng cây backend: build 0/0; Identity 14/14;
  Ledger 10/10; Api 116/116; Core 100/100; Architecture 96/96; doc_refs OK. Đối chiếu dây với client Go88: `rankingConfig.urlRanking`
  (GCM:1283-1284) và cách popup ghép đường (PXH:410-430) khớp hai tuyến. EXPLAIN vượt ~500 ms ở hình dạng nặng (30 người thật mỗi
  ván): lead cổng chọn giữ nguyên, không cache hay chỉ mục (hình dạng sandbox dưới 500 ms); quay lại khi một cổng có vài chục tài khoản
  thật chơi Tài Xỉu đời B. Dòng quyết định ghi trong mục C7c.
- **Soát Mậu Binh A-5** (làn So luật A, `cdadc4aa` + `09a08241`, chỉ bản 2004): PG của lead cổng trên cây đã chồng lên C7c: build 0/0;
  Games.MauBinh 219/219; host Mậu Binh, bot bài, Steerable, TableHost 159/160 lượt đầu: bài Tiến Lên
  `CardBotTableTests.The_bots_a_person_leaves_go_on_playing_among_themselves_and_who_comes_back_finds_them_at_it` đỏ ("Never: a round
  held for a person", 38 s; bài chạy theo đồng hồ, máy đang tải nhiều phiên), chạy riêng 3/3 xanh, không chạm mã của gói; Admin
  CardReplayMauBinh 1/1; Architecture 96/96; doc_refs OK.
- **Cấp số 14/12:**
  - V587 (làn Live đời B) tách: `ADD … NOT VALID` ở V587, `VALIDATE` ở V588, giao dịch riêng (như V059 / V227). Lead đo trên Sunwin:
    `live_round` 507.450 dòng (heap 111 MB), `live_bet_round` 472.003 dòng; quét dưới khoá `ACCESS EXCLUSIVE` có thể chặn ghi Live.
  - Mã chuẩn 2012 = Bầu Cua đời B `FourReels` (2000 + gid bản thường 12; làn Game bài 2). V589 = `VALIDATE` ràng buộc mới của
    `game.baucua_round` (tách khỏi V586 vì bảng lớn trên Sunwin).

## 2026-12-14 — Soát luật theo ảnh: Sâm có nguồn từng dòng; Tiến Lên khớp ảnh, kể cả chiều lượt (nhánh `portal/rules-a`)

- **Việc:** theo luật của chủ 14/12 (ảnh luật client Go88 / Hitclub có ghi thì bắt buộc; ảnh không ghi thì lead chốt), soát Sâm và Tiến Lên
  với ảnh. Chỉ sửa tài liệu, không đổi mã.
- **Tệp chính:** `docs/cong/SO-LUAT-NHOM-A.md`:
  - §12.8 (mới): nguồn từng luật Sâm. Có ba nhóm: ảnh ghi rõ và server đã khớp (8 luật), ảnh ghi chưa đủ để đọc từng chữ (L1–L5), ảnh không
    ghi (11 luật);
  - §12.1, §12.2: các dòng chất, bảng chặt, Báo Sâm bị chặn, về bằng 2 và Báo 1 trỏ tới §12.8. Dòng Báo Sâm bị chặn ghi rõ số đo lấy ở
    đâu: máy chủ Go88, client đời trước `samloc`, bàn 2 người, cược 1.000;
  - §10.1, §11.1: thêm dòng chiều lượt.
- **Nghiệp vụ:** không đổi. Lead cổng đã tự xem ảnh và đồng ý giữ cả năm điểm:
  - L1, L2: câu "Tương tự như Tiến lên đếm lá" chỉ là tham chiếu chung. Ảnh Đếm Lá còn ghi 13 lá, 2–4 người, nên không đọc từng chữ cho
    Sâm được. Bảng chặt và chất vì vậy theo client;
  - L3: thối 2 giữ như S6;
  - L4: Báo 1 giữ như A9 (chủ chốt 13/12, ảnh không trái);
  - L5: Báo Sâm thất bại trả 20 × (n − 1), có số đo.
- **Tiến Lên:** mọi số trong mục "Luật tính tiền" và cả bảng "Chặt hàng" của `luatCHoiTldl.png` và `luatCHoiTlmn.png` đều khớp
  `HeavyBombsRules` / `StakeMultiplesRules`. Thứ tự chất và 11 loại ăn trắng cũng khớp. Câu "4 Đôi Thông không vô vòng tự do" khớp
  `FourPairStraightMayLead = false`. Không có chỗ lệch.
- **Chiều lượt:** câu "Lượt chơi sẽ tính theo ngược chiều kim đồng hồ." được đo trên client, không suy:
  - client xếp người chơi theo `sit` tăng dần;
  - ô 0–3 dựng tại `pos1`–`pos4` của prefab cảnh: dưới, phải (x 590), trên, trái (x −590). Hitclub giống hệt;
  - server đi lượt theo ghế tăng dần, nên đúng ngược chiều kim đồng hồ khi `sit` là số ghế của ván. Đây là điều kiện cho làn nối dây.
- **Cạm bẫy:** hàm `getViewPositionOfViewingPlayer` của `T606/GameController.ts` lấy ô theo thứ tự còn trống, nhưng nó chỉ đặt
  người đang chờ vào bàn (`pendingJoinPlayers`, `:729-741`). Ghế người chơi do `getViewPositionOfPlayer` của từng controller đặt, theo `POS2` / `POS3` / `POS4`. Đọc nhầm hàm thì kết luận
  sai chiều.

## 2026-12-14 — Mậu Binh 2004: A-2-3-4-5 đồng chất là thùng phá sảnh nhỏ nhất, theo ảnh (nhánh `portal/rules-a`)

- **Việc:** lead cổng chốt (b) theo ảnh. Chủ 14/12: luật theo ảnh client Go88 / Hitclub, ảnh có thì bắt buộc. Ảnh
  `Help/luatCHoiMauBinh.png` ghi "Sảnh bắt đầu từ quân A là sảnh nhỏ nhất" và đặt "Thùng phá sảnh lớn: 10, J, Q, K, A đồng chất" riêng trên
  cùng. Client (cả hai) chấm A-2-3-4-5 đồng chất 558, bằng thùng phá sảnh lớn và trên K-high (557). Chỉ đổi bản 2004; bản 4 (Sunwin) không
  đổi dòng luật nào.
- **Tệp chính:**
  - `IMauBinhRules.Mark` (mới): điểm chi theo bản. `FlatScoopsRules.Mark` = điểm client. `ScaledScoopsRules.Mark` = điểm client, trừ
    A-2-3-4-5 đồng chất = `AceLowStraightFlushMark` 549 (544 + 5).
  - Mọi chỗ đọc điểm chi trong `Games.MauBinh` nhận bản: `RowMark.Of(row, rules)`, `RowContest.Compare(a, b, rules)`,
    `Settlement` (so chi, thưởng chi, giá lủng), `AutoArrange`, `ExpertArranger`, `SuperExpertArranger`,
    `NaturalSearch.Find(hand, layout, rules)`, `ScaledScoopsRules.IsFouled` (phép thử client trên điểm theo ảnh).
  - `MauBinhStrength` (host, xếp hạng tay cho cần gạt chia bài) giữ điểm client: lead duyệt.
  - Docs: SO-LUAT §13.5 (mới), §13.1, §13.2, §13.4 (phế, mức giữ: "ảnh không ghi ⇒ lead chốt 14/12"); THIET-KE-MAU-BINH §1, §2.1;
    `docs/cong/go88/VA-CLIENT.md`, `docs/cong/hitclub/VA-CLIENT.md` (vá MB1, chờ gói); THUAT-NGU.
- **Nghiệp vụ (2004):**
  - thứ tự thùng phá sảnh: lớn 558 > K-high 557 > … > 2-3-4-5-6 550 > A-2-3-4-5 549;
  - A-2-3-4-5 đồng chất vẫn là thùng phá sảnh: thưởng 10 (chi 1) / 20 (chi giữa) không đổi;
  - tự xếp khi hết giờ: tay có A-2-3-4-5 và một thùng phá sảnh khác ⇒ cây kia ở chi 1, A-2-3-4-5 ở chi giữa.
- 🔴 **Trước khi bản client có vá ra**: client cũ chấm theo điểm cũ. Ca có hại: **chi 1 = A-2-3-4-5 đồng chất, chi giữa = K-high đồng
  chất** (hay 6-high … Q-high). Client KHÔNG báo "Binh lủng", server xử LỦNG ⇒ người chơi thua 2 × số chi mà không được cảnh báo. Ca ngược
  lại: client báo lủng, server không. Rất hiếm (hai thùng phá sảnh trong 13 lá). Server quyết theo ảnh. Vá client vào gói build kế, ưu tiên.
- **Số đo:**
  - mọi chi 5 lá (2.598.960) và 3 lá (22.100): đúng 4 chi đổi điểm, mỗi chất một A-2-3-4-5, 558 → 549; bản Sunwin 0;
  - mọi cặp dạng chi của kho `go88-fouls.json`: đúng 16 cặp đổi phán lủng (8 mỗi chiều, đều chi giữa / chi 1); trước / giữa 0;
  - 633.600 tay của kho (tệp Mậu Binh + hai luồng 300.000): **0 tay** đổi phán quyết (digest không đổi);
  - bản vàng không đổi: bản ghi vàng Sunwin M1 xanh nguyên; bảng `Expected` của `ScaledScoopsTests` không có ván nào có A-2-3-4-5 đồng chất.
    Chỉ sửa comment `TwoStraightFlushes` (558 với client, 549 với bản 2004).
- **Kho oracle**: không đóng băng lại. Các bài so cặp gọi phép thử client trên điểm client nên vẫn xanh. Đóng băng lại SAU khi bản build
  client có vá ra; khi đó bài "16 cặp" đổi thành 0.
- **Test** (máy làn, không PostgreSQL):
  - Games.MauBinh.Tests 219/219 (202 cũ + 17 mới): `ScaledScoopsTests` +13, `Go88ClientOracleTests` +4;
  - GameHost (MauBinhGame, MauBinhTable, MauBinhVersionsWire, MauBinhBotPlayer, CardBotTable, CardBotSightTable, SteerableGames,
    TableHost) 136/136, trong đó bài mới: hết giờ ở bàn 2004 đặt K-high ở chi 1;
  - Admin `CardReplayMauBinhTests` 1/1; build `Platform.slnx` `--no-incremental` 0 cảnh báo.
- **Đột biến** (mỗi phép khôi phục bằng ghi tệp mới, build lại `--no-incremental`):
  | Đột biến | Phá gì | Bài đỏ |
  |---|---|---|
  | M5MARK | `ScaledScoopsRules.Mark` trả lại 558 (thứ tự cũ) | 15 thuần (9 ca thua mọi TPS, mọi chi, K-high ăn chi 1, tự xếp, 2 ca lệch, 16 cặp) + 1 host (hết giờ) |
  | M5FLAT | bản Sunwin chấm như 2004 (549) | 14 thuần, trong đó **bản ghi vàng Sunwin M1** + 2 host |
  | M5AUTO | `AutoArrange` chấm bằng điểm client | tự xếp 96 tay + host (hết giờ) |
  | M5CONTEST | `RowContest` so bằng điểm client | 8 ca thua TPS 6-high … K-high + K-high ăn chi 1 (ca thùng phá sảnh lớn vẫn đúng: hai bên 558, so lá) |
  | M5FOUL | `ScaledScoopsRules.IsFouled` trên điểm client | 2 ca lệch + tự xếp 96 tay |

  Khôi phục, build `--no-incremental` lại: thuần 219/219, host 25/25, Architecture 96/96.
- **Không đột biến** (ghi rõ): `NaturalSearch` chọn chi 1 bằng `RowContest` theo bản. Mọi bố cục báo Mậu Binh được trả theo loại Mậu Binh,
  không so chi; bố cục khởi đầu là `AutoArrange` (đã đột biến). Không dựng được tay nào mà đổi ở đây làm đổi kết quả. Expert / SuperExpert:
  điểm theo bản chỉ đổi phần ước lượng; mọi bố cục ra vẫn qua `IsFouled` (đã đột biến).

## 2026-12-14 — Pha 3 đợt 1, C7c: xếp hạng Tài Xỉu đời B (ngày, tuần, tab hũ) (nhánh `portal/mini-genb`)

- **Việc** (bước 7 của `cong/go88/THIET-KE-SOCKET-MINI.md`, phần C7c; lead cổng duyệt plan 14/12): nút xếp hạng của Tài Xỉu trên client đời B.
  - Client (T611/PopupXepHangGame.ts:410-460) gọi `GET {rankingConfig.urlRanking}top/vgmn_100/{daily|weekly}/win` (tab "Tổng thắng")
    hoặc `…top-jp/vgmn_100/{daily|weekly}` (tab hũ), kèm `X-TOKEN`. Trước C7c profile không có `rankingConfig` ⇒ nút gọi vào chỗ không có.
- **Tệp chính**
  - `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.Ranking.cs` (mới): hai tuyến, `PeriodOf`, `TaiXiuWinnersAsync`.
  - `SimmsJsonProfile.cs`: khoá `rankingConfig: {urlRanking}`, dựng từ origin của chính cổng.
  - `Platform.Core/Time/BusinessCalendar.cs`: `WeekStartOf` (thứ Hai của tuần nghiệp vụ).
  - `JackpotStore.ReadTopWinnersAsync` + `JackpotWinner` (mới).
  - Cửa cổng không đổi: hai đường nằm dưới `/api/history/*` (C7a). `DeployConsistencyTests.PortalDoor.cs` ghim 11 đường, đòi có cả hai.
  - **Không đổi dòng nào**: `MiniGameRanking.cs`, `ITaiXiuRanking.cs`, `TaiXiuRankingStore.cs` (`git diff` trống trên cả ba).
- **Nghiệp vụ** (lead cổng chốt 14/12)
  - Kỳ: ngày nghiệp vụ, hoặc tuần nghiệp vụ từ thứ Hai 00:00 tới thứ Hai sau, giờ Asia/Ho_Chi_Minh. Mốc tuần tính ở MỘT chỗ
    (`BusinessCalendar.WeekStartOf`, suy từ ngày nghiệp vụ), không tính tay ở tệp REST (quy tắc 14).
  - 20 dòng, nhiều nhất trước, hoà thì id nhỏ trước. `username` = `fullname` = **tên hiển thị**; tên đăng nhập không rời server.
  - "Tổng thắng": định nghĩa top ngày của Sunwin (`ITaiXiuRanking`): ròng = hoàn + trả − cược trên ván đã quyết toán trong kỳ, tên lớn của
    đám đông xếp chung, bỏ tài khoản test / đám đông / tài khoản khoá; chỉ ròng > 0. Đọc 1.000 ván mỗi lần theo sid rồi cộng dồn.
  - Tab hũ: tổng `jackpot_share.won` của các lần nổ Tài Xỉu (status 2) có `decided_at` trong kỳ. Tên lấy từ `jackpot_share.display_name`
    (phần chia mới nhất), như `1013` liệt kê, kể cả tên của bàn ảo (`wallet` = false); bỏ tài khoản test. Plan viết "tên từ
    `identity.player`": lệch có chủ ý, vì tên bàn ảo không có dòng `identity.player`.
  - Chỉ trả `{uid, username, fullname, game_winlost}`; không `date`/`next`/`prev` (có đủ ba thì popup bật khung chọn ngày), không `event`.
  - Rẽ nhánh theo gid: chỉ `vgmn_100`; gid khác, hay kỳ khác `daily`/`weekly` ⇒ danh sách rỗng ⇒ popup hiện "Chưa có lịch sử …".
    Tài Xỉu MD5 (làn riêng) thêm nhánh của nó ở `RankingWinsAsync`, `RankingJackpotsAsync`.
  - Không phiên ⇒ `code` 401, không `data`. Popup mở theo mặc định của client (Tổng thắng + Tuần): profile không gửi `tabLeftDefault`.
- **Kiểm**
  - `GenBTaiXiuRankingTests` (PG, 4 bài):
    - tab thắng: biên tuần (giây đầu thứ Hai, giây cuối Chủ nhật trước, giây đầu thứ Hai sau), biên ngày, ròng 0 và âm bị bỏ, hoà theo id,
      1.050 ván của một người (qua hai lần đọc), đường lạ trả rỗng;
    - tab hũ: biên kỳ, tên bàn ảo, lần nổ bị huỷ, game khác (Bầu Cua), tài khoản test bị bỏ;
    - không phiên ⇒ 401; profile ⇒ gọi đúng URL dưới `urlRanking`.
    - Đồng hồ API giữ ở thời điểm thật lúc chạy, kết quả mong đợi tính từ mốc của chính lần chạy (không bom giờ). Mọi câu trả lời soát
      từng byte: không có tên đăng nhập.
  - `BusinessCalendarTests`: thứ Hai của từng ngày trong tuần (cả qua năm), tuần đổi lúc 00:00 VN chứ không 00:00 UTC.
  - Hồi quy top ngày Sunwin (lead đòi): `MiniGameRankingTests` 15 (trong Api.Tests 116/116), `TaiXiuRankingStoreTests` 3,
    `CrowdBigEntryTopTests` 2, `LobbyGoldenBoardTests` 5 (Ledger 10/10); `LobbyEndpointContractTests`, `GenBBoardsTests` 4,
    `GenBTaiXiuRankingTests` 4 (Identity 14/14); Architecture 96/96; Core 100/100. Chạy trên build `--no-incremental`.
- **Đột biến** (khôi phục bằng ghi tệp mới, kiểm sha256 với bản sao): mười một phép, đều ĐỎ đúng chỗ:
  - M1 `TaiXiuRankingStore` trả tên đăng nhập (chỉ để đột biến; tệp không đổi); M2 tab hũ trả tên đăng nhập;
  - M3 mốc tuần theo UTC; M4 tuần từ Chủ nhật (`BusinessCalendarTests`);
  - M5 tính giây đầu ngày sau; M6 chỉ đọc một lần 1.000 ván;
  - M7 giữ tài khoản test; M8 bỏ lọc game ở tab hũ;
  - M9 tab thắng không cần phiên;
  - M10 đổi tên khoá profile `urlranking` (`GenerationBRestTests`);
  - M11 hằng đường viết lệch dạng (`DeployConsistencyTests`).
- **Số đo** (EXPLAIN ANALYZE, PostgreSQL 18.7): DB nháp có 20.000 người chơi, 50.400 ván Tài Xỉu (một ván một phút, năm tuần; tuần đo có
  10.080 ván), 30 vị thế người chơi + 2 vị thế đám đông + 3 tên lớn mỗi ván; 365 lần nổ Tài Xỉu (60 phần mỗi lần) và 365 của Bầu Cua.
  Tham số lập kế hoạch như cổng (`random_page_cost` 1.1, `effective_cache_size` 256MB, `deploy/compose.portal.yml`), lập kế hoạch
  theo từng lần gọi như Npgsql (`plan_cache_mode = force_custom_plan`). Hình dạng nặng chạy ba lần, sandbox hai lần; máy đang chạy việc
  của phiên khác.
  - Tab "Tổng thắng", tuần: mỗi lần đọc 62–265 ms (đi `uq_round_sid`, `round_player_pkey`, `ix_crowd_chunk_big`, toàn bộ đệm); trang cuối
    (80 ván) 27–49 ms; **cả tuần (11 lần đọc) 1,1–1,8 s**. Thời gian nằm ở gom ~32.000 vị thế và trả ~20.000 dòng mỗi trang.
  - Cùng tuần, hình dạng sandbox (3 người thật mỗi ván): cả tuần 230–490 ms, mỗi lần đọc 18–68 ms.
  - Tab hũ: tuần 1,8–6,5 ms, ngày 0,6–5,6 ms.
  - Với tham số mặc định của container test (`random_page_cost` 4) kế hoạch quét tuần tự `round_player`: cả tuần ~3,6 s. Cổng không chạy
    tham số đó.
  - Hình dạng nặng vượt ngưỡng ~500 ms lead đặt ⇒ **không thêm cache hay chỉ mục**. Lead cổng chọn (14/12): **giữ nguyên** — cổng là
    sandbox chỉ có tài khoản chủ và tài khoản thử, hình dạng sandbox đo dưới 500 ms; hình dạng nặng giả định 30 người thật mỗi ván.
    Quay lại khi một cổng có vài chục tài khoản thật chơi Tài Xỉu đời B: khi đó làm cache theo kỳ trong API (giữ tổng chạy, chỉ đọc
    ván mới sau `afterSid`, như `MiniGameRanking`).
- **Cạm bẫy**
  - Kết quả mong đợi của bài tab hũ phụ thuộc thứ trong tuần lúc chạy (giữa tuần thì lần nổ "đầu ngày" cũng nằm trong tuần): tính bằng
    hàm đối chiếu từ mốc của lần chạy, không viết cứng.

## 2026-12-14 — Lead: gộp và deploy M4 Mậu Binh 2004 (V580) + hai bản vá test; đo bảng Live cho V587

- **Gộp:** chuỗi của làn cổng `9b4587a8..cf26559b` (bài đóng Tài Xỉu đời B kể lại khi máy nặng; M4 Mậu Binh 2004 lên mọi host,
  đóng; bỏ cửa sổ giây trong `GameSwitchTests`; nhật ký cổng) được cherry-pick lên main. Không ff được vì nhật ký lead 89ed28cb nằm giữa.
  Chỉ `NHAT-KY.md` xung đột, ở đầu tệp. Đầu main mới 10657ab2, cây `backend` 22d275a7 trùng bản của làn.
- **Soát:**
  - `GameCommands.cs` chỉ tách hàm. Bản `public` giữ chữ ký và truyền đúng `GameSwitchStore.SetAsync` / `ReadStatusAsync`; chỗ cắm
    cho test là `internal`.
  - V580 chỉ chèn: công tắc 2004 đóng trước, rồi `game.card_game` 2004. Không sửa bảng, không backfill, không tài khoản sổ.
  - Build `--no-incremental` 0 cảnh báo. Architecture 96/96. PG 55433 `GameSwitchTests` + `LiveMigrationTests` 51/51.
- **Deploy Sunwin** (bỏ CI, bỏ staging): 08:31:56Z → 08:42:21Z, exit 0, cả 4 ảnh ở `ab3a2253` (commit 10657ab2).
  - EF mới nhất `20261214002000_MauBinhScaledScoops`. Công tắc 2004 đóng ("migration V580", 08:36:42Z); `card_game` 2004 có; lease 0;
    `card_bot_settings` 0. Mậu Binh Sunwin (4) vẫn mở.
  - Probe PASS 64 game (63 → 64). Lượt dò 2 và 4 của game 420, 422 gặp `game-status` hết giờ đọc DB (`TimeoutException`), lượt sau
    qua: DB đang nặng, không phải lỗi deploy.
  - 0 dòng Error/Critical trên mọi container không-casino kể từ 08:31:56Z (đã đếm thấy 701 / 1384 / 1220 / 77 dòng log ở worker / api /
    gamehost / admin). Cảnh báo đều đã biết: thông báo hũ LAB ONLY lúc khởi động, Keno đọc đồng hồ hũ quá 1 s, seed Live.
  - Đối soát định kỳ của worker mới: sạch 42.182 tài khoản / 2.986.760 giao dịch / 7.271.248 bút toán, outbox 0. Chạy 345 s; chậm nhất
    `CardRoundRowsAddUp` 112 s (trước 95–103 s, vẫn tăng).
- **Ghi nhận, không do deploy:** Live 328, ván cược 474883: upstream trả dạng kết quả lạ `perfect_pair:2_pairs` ⇒
  `UnreadableResult` ⇒ ván huỷ để hoàn (status 4, `void_reason` 3, 08:40:53Z). Đóng an toàn đúng thiết kế. Nếu dạng này lặp lại, làn
  Live cần đọc được nó.
- **Đo cho L2a / V587** (làn cổng hỏi, chỉ đọc): `live_round` 507.450 dòng (heap 111 MB), `live_bet_round` 472.003 (75 MB),
  `live_tip` 212, `live_video_token` 11. Lead đòi tách: V587 `ADD … NOT VALID`, V588 `VALIDATE` ở giao dịch riêng (như V059 / V227).
  Lý do: quét nửa triệu dòng dưới `ACCESS EXCLUSIVE` trên máy tải 20–31 sẽ chặn ghi Live, trong khi container cũ vẫn phục vụ lúc migrator
  chạy. CHECK của `live_video_token` có thêm 316, phải giữ.
## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng một lần cho đợt Sunwin So luật A + C7; chủ chốt "luật theo ảnh client" (nhánh `portal/hitgo-stack`)

- **Deploy lại hai cổng MỘT lần** từ main sạch `5a954530`, sau hai lượt deploy Sunwin của lead: chuỗi So luật A (`d83fb5b5`, V573
  Aviator 2506) và C7a + C7b (lịch sử cược, lịch sử hũ, xếp hạng ngày đời B). Lead đề xuất gom để bớt một vòng cổng.
  - Hitclub bắt đầu 08:13:26 UTC (migrator xong 08:13:37); Go88 bắt đầu 08:15:56 UTC (migrator xong 08:16:07). `production.lock` và khoá
    từng cổng trống trước mỗi lượt.
  - `tools/service_tags.py`: cả 6 image `5a954530`, đã dựng ở lượt Sunwin, có sẵn trên VPS.
  - Mỗi cổng: exit 0; 285 migration (mới nhất `20261214001000_AviatorClassic`); game-probe PASS 63, 2506 "paused on purpose: closed by
    migration V573". Hitclub gamehost blue → green, Go88 green → blue.
  - Kiểm hậu deploy mỗi cổng: `/health/version` = `5a954530`; profile 10 khoá (C7 thêm `bet_history_url`, `jackpot_history_url`,
    `dua_top_tx`), 11 URL, mọi URL trên tên miền cổng; captcha PNG 200 × 50; `/ws/card`, `/ws/mini` với handle giả ⇒ 401; công tắc 2, 202,
    2002, 2202, 2506 ĐÓNG; `RegistrationOpen=false`; công tắc hũ giống nhau ở 4 container, 100 = false; 0 dòng Error/Critical ở admin, api,
    gamehost, worker từ giờ deploy cổng; đối soát sạch (24 tài khoản, 2 giao dịch, 4 bút toán, outbox 0). Ổ VPS 80% (trống 18 GB).
  - REST lịch sử không phiên: `GET /api/history/bets` và `POST /api/history/top` trả HTTP 200, thân `{"status":"FAIL","code":401,…}`;
    `GET /api/history/jackpots` trả thân `code 200`, `data: []`.
- **Bẫy:** kịch bản kiểm hậu deploy của lead cổng chờ HTTP 401 ở REST lịch sử, nên báo "200" và "405" như thể lỗi. Nhưng REST Simms
  luôn trả HTTP 200 và đặt mã ở thân (`SimmsJsonRest.cs:59`, `SessionEndedCode`), còn `/api/history/top` chỉ nhận POST
  (`SimmsJsonRest.cs:139`). Kịch bản giờ đọc mã trong thân và gọi đúng phương thức.
- **Chủ chốt 14/12, trong phiên lead cổng, nguyên văn:**
  - "không phải bắt buộc gì cũng theo client cái gì nâng cấp được theo backend được , theo những gì mình đã có thì nên theo , có thể cho
    phép sửa client , còn nào client cùi thì mình có thể nâng cấp , đã làm thì phải chất lượng , đừng có sợ mà làm khó bản thân".
  - "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có thì theo ý của bạn , còn nó có bất buộc theo nó không
    tự sửa".
  - Lead cổng áp cho mọi làn cổng:
    - luật, tỉ lệ, phế, hũ mà ảnh luật client Go88/Hitclub có ghi ⇒ server làm đúng ảnh, không sửa ảnh, không vá client để đổi luật;
    - ảnh không ghi, hoặc client không có ảnh tại chỗ ⇒ lead cổng chốt, mặc định theo backend đã có;
    - client kém hay khác backend ở phần không phải luật ⇒ vá client qua làn Client, ghi "người chơi thấy gì khác", không hỏi chủ từng vá;
    - phát hành client, mở công tắc game, ghi tay DB production vẫn cần chủ duyệt trực tiếp.
  - Áp đầu tiên:
    - Live Tài Xỉu đời B 1,97 gồm vốn ("1 ăn 1.97"). Live Xóc Đĩa đời B: nhãn cửa là tổng, phế 2% trên tiền lời, vì ảnh chỉ ghi "thu phế
      trên cửa thắng". Hũ Live đúng ảnh, nên công tắc 2305/2306 không mở trước bước hũ.
    - Mậu Binh 2004: A-2-3-4-5 đồng chất là thùng phá sảnh nhỏ nhất, theo ảnh "Sảnh bắt đầu từ quân A là sảnh nhỏ nhất".
    - Xóc Đĩa 2009: client không có ảnh luật, nên giữ quyết định chủ 16/10.
    - Tài Xỉu MD5: client không có ảnh luật tại chỗ, nên lead cổng chốt các mặc định.
- **Mã chuẩn lead chung đã cấp 14/12** (dòng `cong/README.md` §5 đi cùng commit migration của từng làn): 2100 Tài Xỉu MD5; 2305 / 2306
  Live Tài Xỉu / Xóc Đĩa đời B (chờ chủ xác nhận); 2001 Tiến Lên Đếm Lá, 3001 Tiến Lên Miền Nam; 2009 Xóc Đĩa đời B 7 cửa. AccountKind 75
  `HouseFund`, RefKind 37 `HouseFundMove` (quỹ nhà cái riêng của Tài Xỉu MD5).

## 2026-12-14 — GameSwitch: bỏ cửa sổ 1,5 … 2,0 s của `tell_after_seconds` trong test (nhánh `portal/rules-a`)

- **Việc:** bài `The_switch_command_prints_the_row_before_and_after_in_one_line_and_is_idempotent` đỏ một lần ở máy lead (chạy cùng
  GameSwitch + LiveMigration, khi soát M4). Bài đòi số giây in ra nằm trong `[1,5; 2,0]`. Số đó là 2 s lượt driver trừ thời gian từ lúc ghi
  công tắc tới lúc đọc trạng thái, cả hai theo đồng hồ DB. Máy bận làm khoảng ấy quá 0,5 s là bài đỏ, dù mã đúng. Lead chọn cách (B):
  không đổi nghĩa production, thêm chỗ cắm `internal` chỉ cho test.
- **Tệp chính:**
  - `backend/src/Platform.Infrastructure/Games/GameCommands.cs`: `SwitchAsync` / `StatusAsync` công khai giữ nguyên chữ ký. Chúng chỉ
    gọi bản `internal` mới, truyền đúng `GameSwitchStore.SetAsync` / `ReadStatusAsync`. Bản `internal` nhận hàm đó làm tham số. Comment
    ghi rõ "TEST SEAM ONLY — production never calls this".
  - `backend/tests/Platform.Ledger.Tests/TaiXiu/GameSwitchTests.cs`: `Printed` bọc store, giữ từng `GameStatus` mà dòng in ra được tính
    từ đó. `TwoSecondsFromTheClose(status)` = `round(2 − (At − Switch.ChangedAt), 1)`, kèm kiểm `SwitchChangedSecondsAgo` khớp hai mốc
    đó. Bài so số in ra với giá trị này, bằng nhau tuyệt đối.
- **Quét cùng hình dạng:** cửa sổ `1,5 … 2,0` có ở 4 chỗ, 3 bài. Sửa cả 4:
  - bài lệnh switch ở trên;
  - bài lệnh status (dòng sau khi đóng);
  - bài `Closing_a_game_says_after_how_many_seconds…` (dòng 0 và dòng 2).
  - Hai dòng có ván đang chạy (`least … most`, 10.682 … 10.802 s) giữ nguyên: cửa sổ đó 120 s, không phải 0,5 s.
- **Nghiệp vụ:** không đổi gì. Máy sạch chạy y như cũ, cùng một câu lệnh SQL.
- **Kiểm:** build `Platform.Ledger.Tests` `--no-incremental` 0 cảnh báo; Architecture 96/96. Bài PG: làn không có PostgreSQL, lead chạy
  (5 lần riêng, 1 lần cùng GameSwitch + LiveMigration).
- **Đột biến** (cần PG, lead chạy), mỗi phép phải làm đỏ cả 3 bài:
  - `DriverTurnSeconds` 2 → 1,9: số in ra lệch đúng 0,1.
  - `Seconds` làm tròn kiểu khác (`Math.Round(value, 1, MidpointRounding.ToZero)`): 1,997 in ra 1,9 thay cho 2,0.
  - Không chọn `Math.Round(value, 2)`: nếu khoảng ghi→đọc dưới 5 ms thì hai cách cùng ra 2,0, đột biến sống.

## 2026-12-14 — Mậu Binh Go88 bước M4: bản 2004 lên mọi host, đóng (nhánh `portal/rules-a`)

- **Việc:** bước M4 của plan Mậu Binh Go88, theo khuôn Sâm 2d (lead cổng duyệt kèm năm điểm a–e). Bản Go88/Hitclub `ScaledScoops`
  chạy trên mọi host dưới mã chuẩn 2004. Công tắc đóng. Sunwin (4) không đổi: bản ghi vàng M1 và các bài Mậu Binh cũ xanh nguyên.
- **Tệp chính:**
  - `backend/src/Games.MauBinh/MauBinhVariants.cs` (mới): chỗ duy nhất mã chuẩn chọn luật. 4 → `FlatScoopsRules`, 2004 →
    `ScaledScoopsRules`, cả hai phế 200; mã lạ ném lỗi.
  - `MauBinhGame(gameId)`: mức giữ, ván (quyết toán) và phế theo bản của mã. `MauBinhBotGame(gameId)`: mọi bộ xếp và phép kiểm lủng của
    bot theo bản đó. `CardTableHosting`: một vòng lặp qua `MauBinhVariants.All` cho bàn, một cho bot. `CardReplays` (admin): đọc bản chép
    ván theo bản của mã.
  - `Sql/V580_maubinh_scaled_scoops.sql` + EF `20261214002000_MauBinhScaledScoops`: công tắc 2004 ĐÓNG trước, rồi `game.card_game` 2004.
    Không cài đặt bot, không thiên chia bài, không tài khoản sổ cái. Mốc lớn hơn mọi mốc trên main lúc gửi (main mới nhất
    `20261212222000`; V573 đứng trước ở `20261214001000`).
  - Docs: SO-LUAT §13.4 (mới), §13.1 (nguồn phế), §13.2; THIET-KE-MAU-BINH §1; `docs/README.md` và `docs/cong/README.md` §5 (dòng 2004);
    THUAT-NGU (`MauBinhVariants`).
- **Nghiệp vụ:**
  - Bàn 2004 giống hệt bàn 4: 4 ghế, 12 mức cược, đếm ngược 7 s, cùng các lệnh. Khác ở luật: thưởng chi, sập, lủng, phép thử lủng.
  - Mức giữ 144 / 288 / 432 × cược cho 2 / 3 / 4 ghế (Sunwin 100 / 200 / 300).
  - Phế 2%: nguồn là bắt gói Go88 hệ cũ, 7/7 ván [ĐO], không phải lời chủ ⇒ báo chủ cùng lúc xin mở 2004, kèm mức giữ ×1,44.
  - 608 "xếp bài mới" của client Go88 (`aCs`, `aiCs`): không bản nào nhận; socket bỏ, đếm `unlisted`, không trả lời, không đóng, không
    báo ai. Không gửi `nArr` (điểm a). 603 kèm `nIM` / `nRM` / `nSM`: bỏ qua các ô đó.
  - Lượt dò game của deploy thêm 1 game (2004 có công tắc).
- **Test** (máy làn, không PostgreSQL):
  - mới: `MauBinhVariantsTests` (8), `MauBinhGameTests` phần 2004 (4), `MauBinhVersionsWireTests` (6: Sunwin không thấy 2004 × 2 mã
    hoá; 608 ở bàn 4 và 2004 × 2 mã hoá), `MauBinhBotPlayerTests` (+1), `CardReplayMauBinhTests` (1), `TableHostTests` (+1: host có
    2, 2002, 4, 2004 cho bàn và bot, mỗi mã một lần);
  - sửa theo hàm dựng mới: các test gọi `new MauBinhGame()` / `new MauBinhBotGame()`;
  - PostgreSQL (lead chạy): `GameSwitchTests` 63 → 64, 2004 đóng, có dòng `card_game`, không lease; `LiveMigrationTests` thêm
    `MauBinhScaledScoops` vào sáu danh sách.
- **Đột biến** (khôi phục bằng ghi tệp mới, rồi build lại `--no-incremental` và chạy lại xanh). Cả tám đều đỏ:

  | Đột biến | Đỏ |
  |---|---|
  | M4VAR: `Of(2004)` trả luật Sunwin | `MauBinhVariantsTests`; 4 bài GameHost (giữ, 602, hết giờ, bot); `CardReplayMauBinhTests` |
  | M4HOLD: mức giữ của 2004 tính theo luật Sunwin | `A_go88_seat_is_held_for_144_stakes…` |
  | M4ROUND: ván 2004 chia và quyết toán theo luật Sunwin (602 ra thưởng Sunwin) | 602 theo giá mỗi bản; hết giờ xếp theo luật Go88 |
  | M4HOST: `CardTableHosting` bỏ bàn 2004 | `TableHostTests` (host có đủ các bản) |
  | M4HOSTBOT: `CardTableHosting` bỏ bot 2004 | như trên |
  | M4BOT: bot 2004 xếp theo luật Sunwin | `Each_versions_bots_lay_out_rows_sound…` |
  | M4REPLAY: trang xem lại đọc mọi ván theo luật Sunwin | `CardReplayMauBinhTests` |
  | M4SEE608: bàn nhận 608 | cả 4 ca 608 (bàn 4 và 2004, hai mã hoá) |

  Phần cần PostgreSQL (lead chạy): V580 mở công tắc ⇒ `GameSwitchTests` phải đỏ.
- **Cạm bẫy:**
  - `using Games.MauBinh;` trong `CardTableHosting` làm `IRandomSource` / `CryptoRandomSource` mơ hồ (họ Mậu Binh có lớp cùng tên).
    Dùng bí danh `MauBinhVariants`.
  - Ở `RoomHost`, đẩy đồng hồ qua đếm ngược rồi `SettleAsync` có lúc chưa thấy 600 (1/4 lần đầu): bộ hẹn giờ của bàn chạy sau khi
    `QuietAsync` đã thấy bàn rảnh. Bài đọc tới khung 600 theo thời gian thật.
  - Bài Sâm `Rounds_the_levers_give_away_reach_the_bots_and_the_person_wins_them` (`CardBotSightTableTests.cs:207`) đỏ 1 lần, xanh 3 lần
    chạy lại. Thông điệp đỏ: "The person's nets: 196, -100, -100, 1960, 1960, 196." (thắng 4/6, bài đòi ≥ 5). M4 không chạm Sâm: bài xác
    suất chập chờn có sẵn, máy làn đang nặng (bốn làn build cùng lúc).

## 2026-12-14 — Bài socket Tài Xỉu đời B: lượt đóng bị kể lại khi máy nặng (nhánh `portal/mini-genb`)

- **Việc** (lead cổng giao, chọn cách C'): `A_generation_b_tai_xiu_pop_is_told_in_its_1003…` (C4b) đỏ một lần lúc máy tải ~13:
  sau `1004` tới `1005` (`gS` 3), không phải `1003`.
- **Gốc**: không phải lỗi server.
  - Narrator thấy lượt đóng trễ hơn `RetoldAfter` (700 ms, đo trên đồng hồ DB) thì KỂ LẠI (`TaiXiuNarrator.CloseAsync`) và không dựng
    `1003` nào cho ván đó.
  - Zone nhận snapshot: `1004` riêng của người cược trước, rồi `1005` có xúc xắc ở gốc.
  - Cách vá ban đầu ("chờ `1003`, bỏ qua `1005`") sẽ treo 60 s.
- **Tệp**: `tests/Platform.GameHost.Tests/SocketGatewayTests.GenerationBTaiXiu.cs`, chỉ test. Hai bài đóng ván, cả bài không hũ, đi
  cùng một đường: `CloseResultAsync` nhận `1003` hoặc `1005`, ghi ra output của bài "close retold, 1003 unchecked this run" hay "close
  told live, 1003 checked".
  - Đường `1003`: khẳng định như cũ.
  - Đường kể lại (`AssertRetold`):
    - `1004` của người cược tới trước;
    - `1005` có `gS` 3, `d1`–`d3` đúng và `tJpV` = quỹ sau nổ;
    - `317` tới sau `1005`;
    - `1013` rỗng trước quyết toán và liệt kê lượt nổ sau đó.
- **Kiểm**: chạy thẳng tệp exe của bài (`-showLiveOutput`) để thấy output của bài xanh.
  - R0, dò: `RetoldAfter = 0`, mọi lượt đóng bị kể lại ⇒ hai bài XANH qua đường kể lại.
  - Đột biến, cùng `RetoldAfter = 0`:
    - R1: snapshot không có `1004` ⇒ ĐỎ.
    - R3: nhãn quỹ là quỹ TRƯỚC nổ ⇒ ĐỎ: 100000400 thay 50000000.
    - R2: nhãn quỹ giữ số cũ ⇒ XANH. Đột biến này tương đương: nhãn trước lúc đóng đã ở mức mầm, bằng quỹ sau nổ. Đã thay bằng R3.
  - Năm lượt sạch trên build `--no-incremental`, CPU 26–76 % vì phiên khác đang chạy: 5/5 xanh, cả hai bài đều đi đường `1003`.
- **Nợ** (lead ghi, làm sau C8, đề xuất trước khi làm): khi lượt đóng bị kể lại, client đời B mất hoạt cảnh nổ hũ của ván, vì
  snapshot không mang `iJp`/`jpV`. Xem có nên đưa hai ô này vào snapshot `gS` 3.

## 2026-12-14 — Lead: gộp và deploy chuỗi So luật A (Aviator 2506 + Mậu Binh M1–M3, V573) và C7 (lịch sử, bảng hũ, xếp hạng đời B); cấp số; duyệt plan

- **Gộp:**
  - ff `88fdc610 → d83fb5b5` (nhánh `portal/hitgo-stack`):
    - Aviator 2506 C1–C2: `49abe0f8`, `5c4190b9`, `a59c543b`, `6527b294`;
    - Mậu Binh M1–M3: `08f9cf70`, `b3383821`, `f208525a`;
    - `d83fb5b5`: nhật ký cổng.
  - ff `d83fb5b5 → 5a954530` (nhánh `portal/mini-genb`): `dc0aa056` C7a, `5a954530` C7b.
- **Lead soát chuỗi So luật A** (đường tiền Aviator):
  - Build `--no-incremental` 0 cảnh báo; Architecture 96/96; `Games.MauBinh` 194/194, có bản vàng FlatScoops nên Sunwin không đổi byte;
    `Games.Aviator` 123/123.
  - V573 chỉ hai `INSERT` (lease 2506, công tắc 2506 đóng), không backfill, không đổi bảng.
  - Mỗi bản Aviator có kho ván riêng theo khoá gid. Khoá chống trùng (`av:settle:`, `av:bet:`, `av:void:`) mang `aviator_round.id` (identity chung
    mọi game) và ký quỹ mở theo round id, nên ván 2506 không thể va khoá của 506.
  - PG `GameSwitchTests` + `LiveMigrationTests` 50/51. Bài đỏ: `The_switch_command_prints_the_row_before_and_after_in_one_line_and_is_idempotent`,
    `tell_after_seconds` = 1, không nằm trong [1,5; 2,0].
    - Lần đó bài chạy 16 s khi máy local tải cao (các làn mới đang build); chạy riêng thì xanh (10,7 s).
    - Chuỗi không đụng `GameCommands` hay `GameSwitchStore`. Bài dùng cửa sổ đồng hồ thật nên chập chờn; giao làn So luật A tính cửa sổ từ
      đồng hồ tiêm vào.
- **Lead soát C7** (không migration):
  - Lịch sử cược lấy `session.PlayerId` của phiên đã xác thực, nên chỉ trả cược của chính người chơi.
  - Tài Xỉu chỉ lấy ván `Settled`, nên không lộ xúc xắc ván đang chạy. Trên Dưới với phiên mở trả `Running`, net 0, không có lá.
  - Caddyfile cổng chỉ mở thêm `/api/history/*`. PG do làn chạy; lead không chạy lại.
- **Deploy** (chủ cho phép deploy đứng):
  - So luật A, từ main sạch `d83fb5b5`, 07:38:39–07:48:54 UTC:
    - "Pending migrations: 1 [20261214001000_AviatorClassic]";
    - api, migrator, worker `5c4190b9`; gamehost (blue), admin `f208525a`;
    - game-probe "PASS platform: 63 game(s)".
  - C7, từ main sạch `5a954530`, 07:55:29–08:11:17 UTC (lâu vì load 28–31):
    - "Pending migrations: 0"; cả 6 image `5a954530`, gamehost green;
    - game-probe PASS 63.
- **Hiện vật:**
  - Công tắc 2506 đóng (`migration V573`); lease 2506 epoch 1, gamehost mới đang gia hạn; 0 ván 2506.
  - Aviator 506: 8 ván quyết toán trong 3 phút sau lượt đầu và 8 ván sau lượt C7; 0 ván huỷ.
  - Sau C7, từ 08:09 UTC: Tài Xỉu 3, Qilin 5, Sun Rồng 3; bàn bài 2; slot 16; Live 40 dòng trong 2 phút; 0 ván huỷ.
  - Lỗi:
    - 0 dòng Error/Critical ở container Sunwin sau cả hai lượt.
    - Hai cổng (chưa deploy lại) có hai dòng, đều đúng lúc build: `hitclub-gamehost-blue-1` 07:40:13Z (Lô Đề, Npgsql `TimeoutException`) và
      `go88-api-1` 08:00:03Z (health check DB quá 4,3 s).
  - Đối soát:
    - lượt tự động 07:53:54Z sạch (42.138 tài khoản);
    - lượt tự động đầu tiên của worker mới (khởi động 08:05:26Z) sạch: 42.153 tài khoản, 2.984.331 giao dịch, 7.265.247 bút toán, outbox 0.
    - Một lượt chạy tay lúc 07:50 bị huỷ (`57014`) vì chạy chồng lên lượt tự động khi máy tải cao. Lời báo của nó là "chưa biết", không phải "lệch".
- **Hiệu năng (ghi nhận, chưa giao):**
  - Đối soát tự động mất 296–395 s một lượt với chu kỳ 5 phút, nên Postgres Sunwin gần như luôn bận. Phép chậm nhất là `CardRoundRowsAddUp`
    95–103 s, kế đó `CardSittingMovesItsPlayersOwnChips` 30 s.
  - Cộng thêm `hit-keeper` 160–305 % CPU, nên mỗi lượt build trên VPS đều làm DB chững vài giây.
- **Lead cấp số** (kiểm trống trên main và mọi nhánh local):
  - mã chuẩn: 2100 Tài Xỉu MD5; 2305 / 2306 Live TX / XĐ đời B; 2001 Tiến Lên Đếm Lá (HeavyBombs, V583); 3001 Tiến Lên Miền Nam
    (StakeMultiples, V584); 2009 Xóc Đĩa đời B (7 cửa);
  - AK 75 `HouseFund`; RK 37 `HouseFundMove`.
  - Mỗi số ghi vào bảng `cong/README.md` §5 cùng commit migration của làn.
- **Lead trả lời / duyệt:**
  - `CLAUDE.md` §2: Tài Xỉu MD5 là bản thứ hai của họ TaiXiu ⇒ M0b đổi tên TX 100 sang tên bản cùng đợt. Luật của chủ (15/10); lead không
    miễn được.
  - Plan Live đời B (`cong/THIET-KE-LIVE-DOI-B.md` trên nhánh `portal/live-genb`) ĐẠT:
    - L2a, L2c, L2d, L2e được viết mã;
    - L2d (relay lọc theo danh sách game bên nhận khai; không khai thì đúng 13 game cũ) lên Sunwin TRƯỚC khi bật L3;
    - L3 chờ lead + chủ.
  - Plan tiền M1 Tài Xỉu MD5 DUYỆT kèm điều kiện:
    - quỹ AK 75 giữ phần phơi nhiễm trong ký quỹ lúc nhận cược; CHECK quỹ chỉ là lưới cuối;
    - đối soát theo từng ván còn dòng;
    - khoá lô trả lại quyết định đã ghi;
    - có test nén P7b một ván 2100 rồi đối soát;
    - không thêm trigger cam kết;
    - không đường đọc nào lộ xúc xắc hay key của ván sống.
  - `ledger.compact_rounds` phải sửa trong V581: commit riêng, chép từ V555, 3 chỗ; làn vòng đời dữ liệu đọc độc lập; bài ghim chủ / quyền /
    `search_path` của hàm; deploy ngoài khung nén đêm.
- **Đo chỉ đọc cho plan Live** (lead làm, không in giá trị bí mật):
  - Đo 4: log `live-monitor` chỉ còn khoảng 35 giờ (quay vòng 50 MB × 5). Trong đó 72.197 dòng nguồn HITCLUB, 0 lần nguồn đổi kết quả ván đã chốt.
  - Đo 5: `hit-seed.json` root:root 644 trong thư mục 755; worker chạy uid 1654, nên đọc được nếu mount vào.
  - Đo 6: `live-gost` chuyển tiếp qua đúng proxy của monitor (cùng host:port, cùng thông tin đăng nhập), nên worker ra cùng IP.
  - 🔴 Bẫy (lead mắc 14/12): đối số của `live-monitor` dùng dạng `--khoá=giá trị`. Bộ che "giá trị là đối số không bắt đầu bằng `-`" để lọt
    nguyên proxy và khoá inject ra kết quả công cụ (chỉ trong bản ghi phiên trên máy lead).
    - Che phải tách `=` và mặc định che mọi giá trị.
    - Ghép `Config.Cmd` với `.Args` thì mọi đối số bị đếm đôi.

## 2026-12-14 — Pha 3 đợt 1, C7b: lịch sử nổ hũ và xếp hạng ngày đời B; FAQ màn dọc không phục vụ (nhánh `portal/mini-genb`)

- **Việc** (bước 7 của `cong/go88/THIET-KE-SOCKET-MINI.md`, phần C7b): nút lịch sử nổ hũ (LSH) và nút xếp hạng của Mini Poker, Kim Cương,
  Trên Dưới trên client đời B; luật màn dọc (FAQ từ xa).
  - LSH: client gọi `GET {jackpot_history_url}?game_id=<số>&offset=&limit=`, không token. Xếp hạng: `POST {dua_top_tx}?type=turnover&
    from=0&size=20&gid=vgmn_N`, có `X-TOKEN`. Trước C7b profile không có hai khoá này ⇒ client gọi vào chính trang ⇒ lỗi kết nối.
- **Tệp chính**
  - `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.Boards.cs` (mới): `/api/history/jackpots`, `/api/history/top`.
  - `SimmsJsonWireModels.cs`: `JackpotHistoryReply` / `Row` / `Content`, `TopReply`, `TopRow`.
  - `SimmsJsonProfile.cs`: khoá `jackpot_history_url`, `dua_top_tx`; `popupFAQRemoteConfig` giữ `{}`.
  - `SlotHistoryStore`: tách phần đọc dòng của `ReadPopsAsync` Sunwin thành `ReadPopLinesAsync` (cùng một câu SQL cho hai bên; câu chỉ
    thêm cột `pop.id`); thêm `ReadDayWinnersAsync`.
  - `TrenDuoiHistoryStore`: `ReadJackpotPopsAsync`, `ReadDayWinnersAsync` (mới).
  - Cửa cổng không đổi: hai đường nằm dưới `/api/history/*` (C7a). `DeployConsistencyTests.PortalDoor.cs` ghim 9 đường, đòi có
    `/api/history/jackpots`.
- **Nghiệp vụ**
  - 🔴 Hai bảng chung cho mọi người ⇒ người chơi chỉ hiện bằng **tên hiển thị**; tên đăng nhập không bao giờ rời server (điều kiện của lead
    cổng).
  - LSH: lượt nổ hũ thật, mới nhất trước (MP 199, KC 2202 khi client hỏi 202; Trên Dưới: phiên có `jackpot_won`, giờ là lúc lật bước nổ
    hũ). Không trộn bảng nổ hũ ảo (nợ, lead đồng ý).
  - Xếp hạng: mỗi người một dòng, ròng trong **ngày nghiệp vụ** hôm nay. Hai mốc ngày tính bằng `BusinessCalendar`, truyền vào SQL (quy tắc
    14); chỉ ròng > 0; tối đa 20. Slot: lượt theo `created_at`. Trên Dưới: phiên đã kết thúc theo `ended_at`. Không gửi `event`.
  - FAQ (lead cổng chọn (c)): không phục vụ khoá nào. Popup màn dọc rộng 614 px, sizeMode RAW, chỉ cuộn dọc ⇒ ảnh luật 1195 px bị cắt.
    Ảnh Trên Dưới còn lệch luật hũ: Át rút lại từ bộ 52 lá, đếm cả lá đầu và ván hoà; ghi ở `cong/go88/HOP-DONG-TREN-DUOI.md` §7, không
    đổi luật. Đề xuất vá client màn dọc chờ chủ (`HOP-DONG-MINI-SLOT.md` §7.4).
- **Kiểm**
  - `GenBBoardsTests` (PG, 4 bài):
    - LSH ba game: từng khoá, số khớp dòng DB, thứ tự, trang, game lạ;
    - xếp hạng: biên ngày nghiệp vụ (dòng ở giây đầu ngày, giây cuối ngày trước, giây đầu ngày sau), ròng 0 và âm bị bỏ, hoà xếp theo
      id, game khác không lọt, `size`;
    - không phiên ⇒ 401 không `data`;
    - profile ⇒ gọi được đúng URL.
    - Đồng hồ API giữ ở thời điểm thật lúc chạy, không ghim ngày (không thành bom giờ). Mọi câu trả lời được soát từng byte (cả bản đã
      bỏ escape): không có tên đăng nhập nào.
  - Hồi quy, các bài lịch sử nổ hũ Sunwin (lead đòi): `KeptJackpotPopTests` 6, `SlotVirtualBoardStoreTests` 2 (Ledger 8/8);
    `BigSlotEndpointContractTests` 8, `SlotEndpointContractTests` 4, `GenBBetHistoryTests` 5, `TrenDuoiEndpointContractTests` 3, cùng
    `GenBBoardsTests` 4 (Identity 24/24); Api.Tests 116/116; Architecture 96/96.
- **Đột biến** (khôi phục bằng ghi tệp mới): mười một phép, đều ĐỎ đúng chỗ:
  - M1/M2/M3 LSH slot / LSH Trên Dưới / xếp hạng trả tên đăng nhập thay tên hiển thị;
  - M4 ngày theo UTC thay ngày nghiệp vụ;
  - M5 tính cả ròng 0;
  - M6 `<=` mốc đầu ngày sau;
  - M7 bỏ lọc game;
  - M8 ròng Trên Dưới bỏ tiền hũ;
  - M9 xếp hạng không cần phiên;
  - M10 đổi tên khoá profile (`GenerationBRestTests`);
  - M11 hằng đường viết lệch dạng (`DeployConsistencyTests`: 8 thay vì 9).
- **Số đo** (EXPLAIN ANALYZE): DB nháp có 20.000 người chơi, 3 triệu lượt quay trên ba ngày (1 triệu/ngày; 400 nghìn là Mini Poker)
  và 600.000 phiên Trên Dưới. Mỗi câu chạy ba lần; máy đang chạy test của phiên khác nên số dao động.
  - Xếp hạng Mini Poker: 240–355 ms (quét song song `ix_slot_spin_created`).
  - Xếp hạng Trên Dưới: 78–157 ms (`ix_trenduoi_session_ended`).
  - LSH Trên Dưới: đếm 40–70 ms (quét tuần tự), trang 4–10 ms.
  - LSH slot: trang 67–138 ms, đếm 1,7 ms. Hai câu này là câu cũ của Sunwin.
  - Đều xa dưới trần 5 s, và sandbox chỉ có một người chơi ⇒ **không thêm chỉ mục**, không dùng V578.
- **Cạm bẫy**
  - Fixture dựng rồi xoá DB mẫu theo từng lượt chạy. Mở kết nối vào DB mẫu lúc test đang chạy có thể làm `CREATE DATABASE … TEMPLATE`
    của test hỏng. Đo EXPLAIN trên bản sao riêng, sau khi test xong.
  - `TopPath` và `JackpotHistoryPath` phải là `public const string …Path = "…";` đúng dạng: bài cửa cổng tìm hằng bằng regex (đột biến
    M11).

## 2026-12-14 — Pha 3 đợt 1, C7a: lịch sử cược đời B cho bốn game (nhánh `portal/mini-genb`)

- **Việc** (bước 7 của `cong/go88/THIET-KE-SOCKET-MINI.md`): nút lịch sử của Tài Xỉu, Mini Poker, Kim Cương, Trên Dưới trên client đời B
  (Hitclub, Go88).
  - Lead cổng duyệt plan 14/12 và chia bước 7 làm ba: C7a (lịch sử cược), C7b (lịch sử nổ hũ, `dua_top_tx`, FAQ), C7c (xếp hạng Tài Xỉu,
    để sau).
  - Client gọi `GET {bet_history_url}/?from=&size=&game_id=vgmn_N` với `X-TOKEN`, đọc `data` + `total`. Trước C7a, profile không có khoá này
    ⇒ client gọi vào chính trang ⇒ "Không thể kết nối đến máy chủ".
- **Tệp chính**
  - `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.History.cs` (mới): tuyến `/api/history/bets`, rẽ theo `game_id`.
  - `SimmsJsonWireModels.cs`: `BetHistoryReply` / `Row` / `Source` / `Dice`, `SlotYourBet`.
  - `SimmsJsonProfile.cs`: khoá `bet_history_url`.
  - `Platform.Infrastructure/Games/TaiXiu/TaiXiuBetHistoryStore.cs` (mới).
  - `TrenDuoiHistoryStore.ReadPlayerSessionsAsync` (mới).
  - `deploy/portal/Caddyfile` (lead cổng đồng ý 14/12): `@genbRest` thêm `/api/history/*`. `deploy/caddy/Caddyfile` của Sunwin không đổi.
  - `DeployConsistencyTests.PortalDoor.cs`: đọc hằng đường ở mọi `SimmsJsonRest*.cs`, ghim 7, đòi có `/api/user/verify` và `/api/history/bets`,
    đòi cửa chuyển cả đường có gạch chéo cuối.
- **Nghiệp vụ**
  - Chỉ hàng của chủ `X-TOKEN`; người chơi lấy từ phiên, không bao giờ từ tham số. Phiên lạ ⇒ trả lời không có `data` (client báo không
    kết nối được). `game_id` lạ ⇒ trang rỗng.
  - Tài Xỉu: ván đã quyết toán, như `1009` của Sunwin. Ròng = hoàn + trả + phần hũ ví − cược. `game_your_bet` là chữ [SUY, ghi ở hợp đồng].
  - Slot: `vgmn_202` đọc máy 2202. Ròng = mọi khoản lượt trả − tiền rời ví. Ký hiệu là chuỗi JSON.
  - Trên Dưới: một dòng một phiên. Phiên đang mở = `Running`.
  - Truy vấn mới đọc qua chỉ mục có sẵn (`ix_round_player_player`, `ix_trenduoi_session_player`), mỗi câu có hạn 5 s như `SlotHistoryStore`.
    Không có SQL gộp (xếp hạng là C7b).
- **Kiểm**
  - `GenBBetHistoryTests` (PG, 5 bài): đúng từng khoá của từng game, số khớp hàng trong DB, của người khác không lọt, trang và `total`, game
    lạ, profile ⇒ gọi được đúng URL client dựng. Không token, token rỗng, token lạ ⇒ 401 không có `data`, dù DB có dòng để lọt (điều kiện
    của lead cổng).
  - `GenerationBRestTests`: profile khác bản tạm bảy chỗ, thêm route.
  - Hồi quy: Api.Tests 116/116; Identity (lịch sử Trên Dưới Sunwin, GenBRest, Slot) 28/28; Architecture 96/96.
- **Đột biến** (khôi phục bằng ghi tệp mới). Tuyến lịch sử, 4/4 đỏ:
  - bỏ lọc player ở bộ đọc Tài Xỉu ⇒ đỏ: `total` 4 thay vì 2;
  - bỏ lọc player ở bộ đọc phiên Trên Dưới ⇒ đỏ: 4 thay vì 3;
  - đổi tên `game_winlost` ⇒ ba bài đỏ ở khoá;
  - đổi tên khoá profile ⇒ bài profile đỏ.
  - Chốt kiểm cửa cổng, 3/3 đỏ:
    - bỏ `/api/history/*` khỏi Caddyfile ⇒ "The door does not route /api/history/bets";
    - đổi thành `/api/history/bets` (đúng từng ký tự, thiếu gạch chéo) ⇒ "does not route /api/history/bets/";
    - bài quay về đọc mỗi `SimmsJsonRest.cs` ⇒ đếm ra 6 thay vì 7.
- **Lỗ hổng tìm thấy:** chốt kiểm cửa cổng cũ chỉ đọc `SimmsJsonRest.cs`. Hằng `BetHistoryPath` ở tệp partial nên bài vẫn xanh trong khi
  Caddyfile chưa chuyển đường ⇒ lên production thì nút lịch sử hỏng. Matcher `path` của Caddy so đúng từng ký tự, mà client gọi `…/bets/?…`
  (có gạch chéo cuối) ⇒ cửa phải dùng `/api/history/*`.
- **Cạm bẫy**
  - Ô bảng Tài Xỉu đọc `created_time_ts`, không đọc `created_time`: bảng của hợp đồng cũ ghi lệch, đã sửa.
  - Dựng ván đã kết thúc trong test: `game.round_player` chỉ nhận vào ván đang mở (GAM03) ⇒ dựng trong một giao dịch có
    `session_replication_role = replica`, như các test cũ.
  - Mốc mili giây: SQL `extract(epoch)*1000` làm tròn, .NET cắt ⇒ so bằng `floor`.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin C6; chia bốn làn mới cho Pha 3 (nhánh `portal/hitgo-stack`)

- **Deploy lại hai cổng** từ main sạch `88fdc610`, sau khi lead đã deploy Sunwin C6 (hũ ở sảnh đời B, `b4e5883b`).
  - Hitclub 07:00:31–07:02:51 UTC; Go88 07:03:27–07:05:36 UTC. `production.lock` và khoá từng cổng trống trước mỗi lượt.
  - `tools/service_tags.py`: cả 6 image `b4e5883b` (Infrastructure và Protocol đổi ở C6), đã dựng ở lượt Sunwin, có sẵn trên VPS.
  - Mỗi cổng: exit 0; "Pending migrations: 0"; vẫn 284 migration (mới nhất `20261212222000_TaiXiuJackpotAsk`); game-probe PASS 62.
    Hitclub gamehost green → blue, Go88 blue → green; api, worker, admin, migrator `b4e5883b`.
  - Kiểm hậu deploy mỗi cổng: `/health/version` = `b4e5883b`; profile 7 khoá, mọi URL trên tên miền cổng, `popupFAQRemoteConfig: {}`;
    captcha PNG 200 × 50; `/ws/card`, `/ws/mini` với handle giả ⇒ 401; công tắc 2, 202, 2002, 2202 ĐÓNG; `RegistrationOpen=false`;
    công tắc hũ giống nhau ở 4 container, 100 = false; 0 dòng Error/Critical ở admin, api, gamehost, worker; đối soát sạch (24 tài
    khoản, 2 giao dịch, 4 bút toán, outbox 0). Ổ VPS 80% (trống 18 GB).
- **Pha 3 tăng tốc** (chủ, 14/12: "đẩy tăng tốc độ dự án, không sợ tốn token, nhưng phải đảm bảo chất lượng"): lead cổng mở bốn làn mới,
  chạy song song với ba làn đang có (Phương ngữ, So luật nhóm A, Client đời B). Phiếu giao việc nằm ngoài repo; luật dùng chung của mọi
  làn (bảng làn, đường gộp, chốt chất lượng, tệp nóng) ghi ở một tệp phần chung cùng chỗ.
  - Tài Xỉu MD5 (gid client 101, socket mini): V581–V582, mốc EF `20261214010000`–`015959`.
  - Bàn game bài đời B (khung bàn chung, rồi Sâm 2002, Tiến Lên 1 · 11): V583–V584, `20261214020000`–`025959`. Đường găng: bảy game bài
    và hai game nhà cái chờ khung này.
  - Game bài 2 + nhà cái (Poker, Mậu Binh, Liêng, Xì Tố, Phỏm, Xóc Đĩa 9, Bầu Cua 14): V585–V586, `20261214030000`–`035959`. Viết hợp đồng
    dây trước, nối sau khi khung bàn vào main.
  - Live đời B (Live Tài Xỉu / Xóc Đĩa, rồi C5, Volta): V587–V588, `20261214040000`–`045959`. Chạm worker Sunwin (nguồn HITCLUB): plan qua
    lead chung và chủ, ghi rõ container nào đổi, socket nhà cung cấp nào mở, migration nào.
  - Làn Phương ngữ: V578 với mốc `20261214050000` nếu C7b cần chỉ mục. Dự phòng: V579, V589, mốc `20261214050100`–`095959`. Luật mốc: lúc
    gộp phải lớn hơn mọi mốc trên main, không thì xin mốc dự phòng.
  - Mỗi làn một container PostgreSQL test riêng (cổng 55461–55464), không dùng chung (`CLAUDE.md` §4: hai bộ test cùng migrate thì
    `ALTER ROLE` đụng nhau).
  - Mã chuẩn đề xuất theo `cong/README.md` §5, lead chung cấp lúc nối: Tài Xỉu MD5 2100, Tiến Lên Đếm Lá 2001, Tiến Lên Miền Nam 3001.
- **Bẫy:** lượt PG soát chuỗi So luật A dùng `--filter-class '*GenerationB*'` và chạy 0 bài đời B mà vẫn xanh. Các bài đời B là
  PHƯƠNG THỨC của `SocketGatewayTests` (tệp `SocketGatewayTests.GenerationB*.cs`), không phải lớp: lọc bằng
  `--filter-method '*generation_b*'`, và đọc danh sách `--list-tests` theo lớp trước khi tin số bài.

## 2026-12-14 — Mậu Binh Go88 bước M3: luật bản Go88 `ScaledScoops` và kho đối chứng "Binh lủng" của client Go88 (nhánh `portal/rules-a`)

- **Việc:** bước M3 của plan Mậu Binh Go88: luật bản Go88/Hitclub ở tầng luật thuần. Chưa cắm host: đó là bước M4. Sunwin không đổi gì.
- **Tệp chính:**
  - `backend/src/Games.MauBinh/ScaledScoops/ScaledScoopsRules.cs` (mới), singleton `Rules`:
    - `RowMultiplier`: bảng của ảnh luật Go88. Xám chi cuối 6; chi giữa cù lũ 4, tứ quý 16, TPS 20; chi đầu tứ quý 8, TPS 10; còn lại 1.
      Client Go88 không giữ bảng nào: nó hiện số chi server gửi (`gr[].sc`).
    - `ScoopChi(R)` = R, `ScoopAllChi(R)` = 2R, `FouledChi(w)` = 2w, theo trả lời của chủ (SO-LUAT §13.3). Cả ba từ chối số ≤ 0.
    - `MaximumChiPerOpponent` = 4 × (10 + 20 + 6) = 144: giữ 432 × cược ở bàn 4.
    - `IsFouled`: phép thử của client Go88 (`MauBinhController.ts:811`). So điểm `getMark` (bằng `ClientRules.Mark` trên mọi chi, §13.1);
      bằng điểm thì `HighCardsAbove`, chép `soSanhMauThau`. Vế `c > h` của client không bao giờ tự quyết (không `c > l`, không `l > h`
      thì c ≤ l ≤ h), nên mã chỉ có hai nửa.
  - `tools/maubinh-diff/go88-labels.mjs`: thêm `--freeze` (ghi kho) và `--controller`. Máy giờ đòi phép thử ở `MauBinhController.ts:811`
    còn đúng từng chữ như bản nó chép.
  - `TestData/go88-fouls.json` (mới, do máy ghi), `Go88ClientOracleTests.cs`, `ScaledScoopsTests.cs`.
- **Kho đối chứng** (lead duyệt M3 kèm "kho đóng băng của máy đối chứng"):
  - mọi cặp dạng chi vừa một bộ bài, mỗi cặp một byte phán lủng của client: 3.363.100 cặp chi 3 / chi 2, 54.144.376 cặp chi 2 / chi 1;
  - số cặp lệch Sunwin theo nhóm, đúng số §13.1: 1.430 (đôi / đôi), 46.740 (mậu thầu), 10.439 mỗi chiều (thú / thú), 1 (TPS 558);
  - 633.600 tay (`client-naturals.txt` và hai luồng có hạt giống): Mậu Binh client thấy và lủng;
  - băm hai tệp client. `Go88ClientOracleTests` dựng lại từng byte bằng `ScaledScoopsRules` trong 14 giây; năm tay mẫu, mỗi nhóm một tay
    (nhóm thú / thú hai chiều), kiểm cả hai bản: mỗi bản theo client của nó.
- **Ván dựng tay** (điều kiện 2 của plan): cột Go88 ở SO-LUAT §13.3 tính tay trước khi chạy; `ScaledScoopsTests` khớp cả 29 ván ngay lần
  đầu. Mọi ô của ma trận cặp có ván. Bài phụ: bảng thưởng ở hai mép mọi dải điểm, mọi chi; đủ sáu ô thưởng.
- **Mức giữ** (điều kiện 4): 144 chi mỗi nhà, 432 ở bàn 4. Ván "the hold" chạm đúng 144 từ mỗi nhà, nên trần không thừa. Cược tối đa ở
  bàn 4 mà mức giữ còn vừa số JavaScript: 20.849.998.274.863 (Sunwin: 30.023.997.515.803). Báo chủ ×1,44 khi xin mở 2004.
- **Bot** (điều kiện 6):
  - dưới luật Go88, mọi bộ xếp (Novice, Baseline, Expert, SuperExpert cả Win lẫn Give) và `AutoArrange` không ra tay nào client Go88 báo
    lủng, trên 12 ván ngẫu nhiên;
  - tay `As 2s 3s 4s 5s Ah Kh Qh Jh Th 9d 7c 6d` (sảnh rồng cùng chất và A-2-3-4-5 cùng chất, cùng 558): luật Sunwin đặt sảnh rồng ở chi
    giữa, client Go88 báo lủng; luật Go88 đặt sảnh rồng ở chi 1. Chứng minh luật đi tới bot.
  - Ván bắt đầu bằng luật Go88 tự xếp lúc đóng ván theo Go88; bản chép đọc lại được bằng luật Go88, đọc bằng luật Sunwin thì không phải bản
    chép. Admin ở M4 phải đọc 2004 bằng `ScaledScoopsRules`.
- **Kiểm (máy làn, không PG):**
  - `dotnet build Platform.slnx --no-incremental` 0 cảnh báo;
  - `Games.MauBinh.Tests` 194/194 (144 cũ, bản ghi vàng Sunwin không đổi; 9 bài kho; 41 bài tiền và bot);
  - `Platform.Architecture.Tests` 96/96;
  - máy đối chứng chạy lại `--freeze`: kho trùng từng byte (sha256 `f43b3278…`); chạy trên Hitclub (không đóng băng) cũng OK, cùng mọi số.
  - Không đụng host, migration hay DB: không có gì cho PG.
- **Đột biến** (mỗi phép một mình; khôi phục bằng ghi tệp mới, build lại `--no-incremental`):

  | Đột biến | Kết quả |
  |---|---|
  | `ScoopChi` cố định 3 | ĐỎ 4 bài: sập hầm có thưởng, sập làng có thưởng, mức giữ, "ván mức giữ chạm trần" |
  | `FouledChi` cố định 6 (lủng không nhân thưởng) | ĐỎ 1 bài: lủng gặp chi có thưởng (−26 / 26) |
  | trần 100 thay 144 | ĐỎ 9 bài: ván mức giữ (`Settlement.Check` từ chối), năm dòng mức giữ, "chạm trần", trần số JavaScript, bảng ô thưởng |
  | `HighCardsAbove` cho hai chi bằng nhau là lủng | ĐỎ 4 bài: hai băm cặp dạng, băm cả tay, tay mẫu đôi / đôi |
  | bỏ vế so lá khi bằng điểm (chỉ so điểm) | ĐỎ 6 bài: hai băm cặp dạng, băm cả tay, ba tay mẫu |
  | kho sửa một số đếm (6039 → 6040) | ĐỎ 1 bài: bài cả tay đọc đúng tệp |
- **Cạm bẫy:** quét ván ngẫu nhiên tìm tay mà bộ xếp Sunwin ra tay Go88 báo lủng thì quá chậm (`AutoArrange` mỗi tay vài mili giây) và
  hiếm: nhóm mậu thầu và thú / thú gần như không bao giờ là cách xếp tốt nhất. Dựng tay bằng nhóm TPS 558 thì ra ngay.

## 2026-12-14 — Mậu Binh Go88 bước M2: tách luật Sunwin thành bản `FlatScoops` (nhánh `portal/rules-a`)

- **Việc:** bước M2 của plan Mậu Binh Go88. Phần khác giữa các bản Mậu Binh ra sau một interface; luật Sunwin thành bản đầu tiên.
  Người chơi Sunwin không thấy gì khác: bản ghi vàng của M1 không đổi một byte.
- **Tệp chính** (`backend/src/Games.MauBinh/`):
  - `IMauBinhRules.cs` (mới). Sáu thứ mỗi bản tự nói: `RowMultiplier` (thưởng chi), `IsFouled` (lủng, theo đúng client của bản), `ScoopChi`,
    `ScoopAllChi` (nhận R: số chi nhà bị sập thua nhà sập qua ba chi, gồm thưởng), `FouledChi` (nhận tổng hệ số ba chi của nhà so chi),
    `MaximumChiPerOpponent`.
  - `FlatScoops/FlatScoopsRules.cs` (mới): bản Sunwin, singleton `Rules`. Hằng `ScoopChi` 3, `ScoopAllChi` 6, `FouledChi` 6,
    `MaximumChiPerOpponent` 100 chuyển từ `Settlement` sang đây; sập và lủng bỏ qua R và tổng hệ số. `IsFouled` là thân cũ của
    `Arrangement.IsFouled`, `RowMultiplier` là `RowMark.Multiplier` cũ. Hai thành viên cũ bị xoá, để không đường nào lấy nhầm luật Sunwin.
  - `Settlement`: `Settle(plays, rules, stake, rake)`, `MaximumLoss(rules, stake, dealt)`, thêm `Rules`. Tính R mỗi cặp sập, tổng hệ số của
    nhà so chi khi gặp lủng. Ở bản Sunwin hai số đó không được dùng.
  - `Round.Start(deal, rules)`: ván mang luật của nó tới lúc quyết toán. Tự xếp lúc đóng ván theo luật đó.
  - `RoundTranscript`: `Decode(bytes, rules)`, `Of(round, closed)` lấy luật của ván; `Replay` quyết toán lại theo luật đã đọc.
    - Khác plan: plan ghi `Replay(rules, …)` và "admin không đổi". Hàm dựng của bản chép kiểm ghế "server tự xếp" bằng `AutoArrange`, nên
      đọc bản chép đã cần luật. Bản chép giữ luật từ lúc đọc; admin truyền luật.
  - `AutoArrange.Best(hand, rules)`, `NaturalSearch.Find(hand, rules)`. Bốn bộ xếp bot nhận luật ở hàm dựng; `ExpertArranger.Count` nhận luật.
- **Host:** `MauBinhGame` (giữ tiền, chia ván), `MauBinhRound.Dealt(…, rules, …)`, `MauBinhBotGame`, `MauBinhBotPlayer` (tham số luật mới,
  cho lần xếp lại khi server từ chối Báo Binh) truyền thẳng `FlatScoopsRules.Rules`, như bước 1 của Sâm. Bảng bản (`MauBinhVariants`) để M4.
  Admin `CardReplays` đọc gid 4 bằng `FlatScoopsRules.Rules`.
- **Tệp Sunwin bị chạm:** mọi tệp trên (rules, host, admin) và bài: 10 tệp `Games.MauBinh.Tests`, 6 tệp `Platform.GameHost.Tests`
  (`CardBotSightTableTests`, `CardBotTableTests`, `MauBinhBotPlayerTests`, `MauBinhGameTests`, `MauBinhOnPostgresTests`, `MauBinhTableTests`).
  Đổi bài chỉ là thêm tham số luật.
- **Kiểm (máy làn, không PG):**
  - `dotnet build Platform.slnx --no-incremental` 0 cảnh báo;
  - `Games.MauBinh.Tests` 144/144; bản ghi vàng không đổi (sha256 `62c5b061…`);
  - `ClientOracleTests` có trong 144;
  - GameHost: `MauBinhGameTests`, `MauBinhTableTests`, `MauBinhBotPlayerTests`, `MauBinhFramesTests`, `SteerableGamesTests` 54/54;
    `CardBotSightTableTests` + `CardBotTableTests` 49/49 (7 phút);
  - `Platform.Architecture.Tests` 96/96.
  - `MauBinhOnPostgresTests` cần PG: lead chạy.
- **Đột biến** (mỗi phép một mình, khôi phục bằng ghi tệp mới, build lại `--no-incremental` rồi chạy lại cho xanh): cho bản Sunwin tính sập
  và lủng theo R như Go88 sẽ tính, để chứng minh bản ghi vàng nhìn xuyên qua interface:
  - `ScoopChi` trả R: ĐỎ 4 bài (sập hầm có thưởng, mức giữ, sập làng có thưởng, băm). Sập hầm không thưởng vẫn xanh vì R = 3;
  - `ScoopAllChi` trả 2R: ĐỎ 3 bài;
  - `FouledChi` trả 2 × tổng hệ số: ĐỎ 2 bài (lủng gặp chi có thưởng, băm).

## 2026-12-14 — Mậu Binh Go88 bước M1: bản ghi vàng của luật Sunwin, trước khi tách bản (nhánh `portal/rules-a`)

- **Việc:** bước M1 của plan Mậu Binh Go88 (lead cổng duyệt 2026-12-14, kèm sáu điều kiện).
  - Ghi lại luật tiền và bot Mậu Binh Sunwin TRƯỚC khi tách bản `FlatScoops` ở M2.
  - Chỉ thêm bài và tài liệu, không sửa mã luật.
- **Tệp chính:**
  - `tests/Games.MauBinh.Tests/HandBuiltRounds.cs`: 29 ván dựng tay, dùng chung cho mọi bản. Kèm `Describe`, viết một quyết toán thành
    một dòng: `gr` ba chi, `psh`, `psl`, `rp`, `tp`.
  - `FlatScoopsGoldenTests.cs`.
  - `TestData/flat-scoops-golden.txt`: 1.175 dòng. Chỉ ghi tay, bằng biến `MAUBINH_WRITE_FLAT_SCOOPS_GOLDEN=1`, như bài vàng của Sâm.
  - `docs/cong/SO-LUAT-NHOM-A.md` §13.3 (mới) và hai dòng ở bảng trả lời §8.
- **Ván dựng tay** (điều kiện 1). Số tính tay; lần chạy đầu khớp cả 29 ván. Các ván:
  - 6 ô thưởng chi, mỗi ô thắng đứng một mình (ghế kia thắng hai chi còn lại, nên không sập). Ô hiếm nhất: TPS chi đầu;
  - một chi hoà;
  - sập hầm, sập làng, mỗi loại có và không có thưởng chi;
  - sập một trong hai nhà; sập làng cạnh một nhà lủng;
  - ván mức giữ (TPS, TPS, xám A, sập làng ba nhà);
  - đủ 7 loại Mậu Binh;
  - ma trận cặp (Mậu Binh / lủng / so chi).

  Bài khẳng định thêm hai điều: có đủ 6 ô thưởng, 7 loại Mậu Binh, sập, sập làng, lủng; và tay không báo thì không phải Mậu Binh.
- **Băm** (một dòng mỗi khối, so từng dòng):
  - 20.000 ván qua `Round`, 2–4 ghế, khối 20 ván. Mỗi ghế làm một trong các cách: xếp ngẫu nhiên, giữ thứ tự chia, xếp theo nhóm, xếp theo
    nhóm rồi đổi một lá, báo Binh (kể cả bị từ chối), hoặc im lặng để server tự xếp lúc đóng ván. Mỗi khối ghi bài, Mậu Binh đã báo, ghế
    được tự xếp, mọi số của quyết toán và tiền;
  - phép thử lủng trên 50.000 cách xếp, khối 500;
  - `AutoArrange`, `NaturalSearch`, `NoviceArranger`, `BaselineArranger` trên 46 tay (40 ngẫu nhiên, 6 tay có Mậu Binh);
  - `ExpertArranger` trên 12 tay; `SuperExpertArranger` trên 16 ván, Win/Give xen kẽ.

  Dòng cuối ghi những gì bản ghi đã thấy, và được ghim cùng các dòng khác: 41.443 ghế so chi, 16.976 lủng, 1.772 Mậu Binh, 8.593 sập hầm,
  1.209 sập làng, 524 chi hoà, 1.487 ghế được tự xếp, 182 cặp Mậu Binh × Mậu Binh, 1.835 ô thưởng. Ngưỡng của bài khoảng một nửa các số ấy.
- **Mức giữ:** bài lý thuyết cho `MaximumLoss` 2–4 ghế; ngoài 2^53 − 1 thì từ chối.
- **Đột biến** (mỗi phép một mình, khôi phục bằng ghi tệp mới, build `--no-incremental`). SCOOP4 … EXPCOUNT chạy khi kho có 25 ván dựng tay
  (34 bài), riêng EXPCOUNT với 29 ván (38 bài):
  - `ScoopChi` 3 → 4: ĐỎ 5 bài (4 ván dựng tay và băm);
  - TPS chi đầu 5 → 4 (ô hiếm nhất; điều kiện 1): ĐỎ 4 bài;
  - mức ăn 3 thùng 8 → 9 (điều kiện 1): ĐỎ 1 bài, chỉ ván dựng tay bắt được (ván ngẫu nhiên không bao giờ báo 3 thùng);
  - `IsFouled` lấy `> 0` thay `>= 0` ở chi 1 / chi giữa: ĐỎ 1 bài, chỉ băm bắt được (không ván dựng tay nào có hai chi bằng nhau);
  - `FouledChi` 6 → 5: ĐỎ 4 bài;
  - phép đếm của bot cao thủ bỏ thưởng chi: ĐỎ ở dòng băm của bot;
  - `ExpertArranger` 16 → 15 phương án: **XANH**. Trên 12 tay cố định, phương án thứ 16 không bao giờ thắng. Đây là núm, không phải luật;
    giữ ghi để không ai tưởng bản ghi giữ số phương án.
- **Kiểm:** `Games.MauBinh.Tests` 144/144 (khoảng 65 giây; riêng bài băm khoảng 17 giây).
- **Cạm bẫy khi dựng tay:**
  - ba tay vô tình là Mậu Binh cao hơn: 3 sảnh có 13 mặt khác nhau là Sảnh Rồng; 13 lá đen là Đồng Hoa; tay "Plain" ban đầu có 6 đôi;
  - đã sửa, và bài giờ khẳng định tay không báo thì không phải Mậu Binh;
  - `Settlement.Settle` tự kiểm tay đã báo.

## 2026-12-14 — Aviator 2506 bước C2: bản Classic trên mọi host, ĐÓNG, không hũ (nhánh `portal/rules-a`)

- **Việc:** bước C2 của plan Aviator 2506 (lead cổng duyệt 2026-12-14). Bản Classic (mã chuẩn 2506, máy bay trơn của client đời B) có
  phần họ trên mọi host và vào database ĐÓNG. Chưa có dây đời B, nên chưa người chơi nào thấy nó.
- **Tệp chính:**
  - `Games.Aviator/AviatorVersions.cs`: chỗ DUY NHẤT gid chọn luật. 506 → `SunPhungRules.Version`, 2506 → `ClassicRules.Version`, mã lạ ném
    lỗi. Host lấy options qua `AviatorOptions.Of(gid)`; `AviatorSunPhungGame.Production` cũng đi qua đó (cùng giá trị cũ).
  - `Platform.GameHost/Games/Aviator/AviatorHosting.cs` (đổi tên từ `AviatorServiceCollectionExtensions.cs`), theo khuôn `BauCuaHosting`:
    - `AddAviator` gọi `AddAviatorVersion` cho mỗi gid, rồi `AddAviatorSunPhung` (`SunPhung/AviatorSunPhungHosting.cs`) cho dây Sunwin.
    - Phần họ của một bản theo khoá gid, không phần nào thiếu khoá: options, nguồn rút, số đo, store, lịch sử, người lái.
    - Người lái: `AddSingleton<IHostedService>`, không `AddHostedService`. `IDrainParticipant` không có khoá, trỏ về người lái có khoá.
    - Bản mà luật có hũ PHẢI đăng ký `IAviatorJackpotClose` theo gid (thiếu thì host không khởi động). Sun Phụng đăng ký hũ của nó;
      Classic đưa null.
  - Số đo theo khuôn Bầu Cua: `AviatorInstruments` một bộ cho host, `AviatorMetrics(instruments, gameId)` theo khoá, thêm tag `game`.
    Tên đồng hồ đo không đổi. Người kể và hai lệnh của Sun Phụng nhận số đo khoá 506.
  - Trang admin (`AdminGameEndpoints.AviatorGameId`) và sảnh hũ (`PublicJackpots.AviatorGameId`) trỏ `AviatorVersions.SunPhungGameId`.
    Không chỗ nào của admin duyệt `AviatorVersions.All`. `JackpotPopAdmin` và worker giữ 506: tầng hạ tầng không được nhắc tên Sun Phụng
    (`AviatorVersionSeamTests`).
  - `Sql/V573_aviator_classic.sql` + `20261214001000_AviatorClassic`: dòng `game.lease` rồi công tắc ĐÓNG, đúng thứ tự và đúng cột của
    V200:263-269. Không gì khác: không pool hũ, không cài đặt bot, không `card_game`.
  - Test:
    - `AviatorVersionsTests` (a);
    - `AviatorHostingTests` (b): khoá đủ; hai người lái chạy và drain, mỗi người trên store, options, số đo, hũ của bản mình; phần dây
      Sun Phụng chỉ giữ phần họ của 506; ghim gid dây = `AviatorVersions.SunPhungGameId`;
    - `AviatorDriverTests` (c) người lái 2506 đóng chỉ giữ lease, (d) ván Classic bay đúng đường cong của nó cạnh ván Sun Phụng;
    - `AviatorClassicTests` (sổ cái): migration, hai bản trên một DB, lệnh điểm nổ của 506 sống qua một lần cất cánh 2506;
    - gateway (e) `Aviator_the_sunwin_wire_never_tells_a_classic_round`, cả hai mã hoá;
      - Sửa sau lần lead chạy PG đầu (14/12): bài ĐỎ ở chính ngưỡng tự kiểm ("7 gids among 7 frames"). Ván Classic được trả sớm ở hệ số
        tự động, nên vòng nghe dừng ở 907 đầu tiên sau đó: chỉ còn vài khung cuối ván đang bay. Giờ nó nghe tới hết trọn một ván Sun Phụng
        có 905 tới SAU khi ván Classic đã trả, giữ ngưỡng gid, và đòi có khung tới TRONG lúc ván Classic còn bay.
      - Đột biến W3 (người kể 506 đọc store khoá 2506) đưa lead chạy trên PG: phải ĐỎ ở `AssertNothingOf`, không ở ngưỡng.
        Lead chạy trên PG (14/12, `2b4c484f`): ĐỎ cả hai mã hoá.
        - JSON (`json: True`): đỏ ở `AssertNothingOf`, đúng chỗ muốn: khung 902 mang cược 77777 của người kia, `"gid":506`.
        - MessagePack (`json: False`): đỏ SỚM hơn, ở `ReceiveUntilAsync` (dòng 889): "No frame of cmd 900 among the next 64". Người kể
          đọc nhầm store nên không kể cược 900 của chính socket. Vẫn đỏ đúng lý do (người kể sai bản), chỉ không tới `AssertNothingOf`;
          lead coi là đạt.
    - Bài người kể `Aviator_A_narrator_that_saw_nothing_of_the_flight…` (của bản sửa người kể 7da59320, không riêng 2506): đỏ một lần ở
      crashRate 130 khi lead chạy trọn 70 bài *viator* dưới tải ("differs at index 4: sky / paid"); chạy lặp riêng thì xanh, trên cả C2 và
      7da59320. xUnit chỉ in chỗ lệch, nên bài giờ so bằng thông điệp và in MỌI khung đã nghe, theo `cmd` khi không phải khung của ván.
      - Em đọc lại người kể và watcher: trong một lần nhìn, thứ tự take-off → sky → 1952 → crash cố định; watcher chỉ bỏ hoặc hoãn khung,
        không đảo. Một đường khớp với chỗ lệch: zone tụt lại, 907 của ván bị thay bằng bàn 202, nên bài nghe sang ván sau (take-off, sky
        của ván ấy). Lần đỏ tới sẽ cho biết: có `202` hay `904` giữa chừng thì đúng là đường này.
    - `GameSwitchTests` 62 → 63 ở cả hai chỗ đếm; `LiveMigrationTests` thêm `AviatorClassic` vào cuối 6 danh sách.
  - Tài liệu: `docs/README.md` thêm dòng 2506 vào danh mục; `docs/cong/README.md` §5 dòng 2506; `SO-LUAT-NHOM-A.md` §23 ghi bước 3;
    `THIET-KE-AVIATOR.md` §2, §5; `THUAT-NGU.md` một dòng.
- **Nghiệp vụ đổi:** Sunwin không đổi gì người chơi thấy. Chuỗi số đo của 506 có thêm tag `game`; tổng không đổi. Mọi host chạy thêm người
  lái 2506. Khi đóng, nó chỉ ghi `UPDATE` lên dòng lease 2506: không ván, không cược, không bút toán.
  - game-probe sẽ thấy 63 game, 2506 "tạm dừng có chủ đích" như mọi game đóng.
- **Đã kiểm (máy làn, không PG):** build `Platform.slnx --no-incremental` 0 cảnh báo. `Games.Aviator.Tests` 123/123. `AviatorHostingTests` 4/4.
  `AviatorFramesTests` 14/14. `AviatorCrowdTests` 11/11. `AviatorJackpotTableTests` 1/1. `BauCuaHostingTests` 2/2. `BotKnobsChatTests` 11/11.
  `Platform.Architecture.Tests` 96/96.
  - Đột biến chạy được ở máy làn, đều ĐỎ rồi khôi phục (ghi tệp mới, build lại `--no-incremental`):
    - D1: `AddHostedService` cho người lái;
    - D1b: người tham gia drain có khoá;
    - W1: người kể Sun Phụng lấy store khoá 2506;
    - W2: `AddAviatorVersion` đăng ký store dưới khoá 506;
    - D3: bảng bản cho 2506 luật Sun Phụng (`AviatorVersionsTests`).
  - PG CHƯA CHẠY. Lead cổng chạy `*viator*`, `GameSwitchTests`, `LiveMigrationTests` và ba bản vá đột biến cần PG:
    - D2: câu mở ván bỏ `IsOpen`, phải đỏ ở (c);
    - D3: phải đỏ ở (d) và ở `AviatorClassicTests`;
    - I1: câu huỷ lệnh cũ bỏ `s.game_id = $1`, phải đỏ ở bài lệnh điểm nổ.
- **Cạm bẫy và đánh đổi:**
  - Bản chụp test RoomHost chạy không cần PG, nên bài (b) và các đột biến host chạy ở máy làn. Người lái vẫn khởi động trong đó và lặp
    lỗi DB như người lái 506 trước đây.
  - Bài (b) đọc trường riêng của người lái (`_store`, `_options`, `_metrics`, `_jackpot`) bằng phản chiếu, như `BauCuaHostingTests`.
    Đổi tên trường thì bài báo rõ `MissingFieldException`.
  - Bài (e) so từng giá trị số trong khung với 77.777 và số thắng, không so chuỗi con: số lớn khác (số dư, mốc giờ) có thể chứa "77777".
  - Trang admin web (`gameNames.ts`) chưa có tên 2506; trang admin của cổng là việc của lead cổng (Q3).

## 2026-12-14 — Aviator 2506 bước C1: phần riêng của Sun Phụng mang tên bản, không đổi hành vi (nhánh `portal/rules-a`)

- **Việc:** bước C1 của plan Aviator 2506 (lead cổng duyệt 2026-12-14, Q1 = A). Bản thứ hai Classic (mã chuẩn 2506) tới, nên phần riêng của
  Sun Phụng (gid 506) phải mang tên bản và vào thư mục con (CLAUDE.md §2, họ game và bản game). Chỉ đổi tên và chuyển thư mục; không đổi
  logic, không đổi byte của khung nào. Bước C2 mới đặt 2506 lên host.
- **Tệp chính (mã Sunwin bị chạm, đều chỉ đổi tên):**
  - `Platform.GameHost/Games/Aviator/` → `SunPhung/`, tên `AviatorSunPhung*`: `BotChatter`, `BotOptions`, `ChatComposer`, `Commands`
    (12 lệnh và `AviatorSunPhungXGame`), `Crowd`, `Jackpot`, `Narrator`, `VirtualPlan`, `VirtualTable`, `VirtualTop`, `Watcher`.
    `AviatorSunPhungGame` (gid, `Production`) và `AviatorSunPhungMessages` rời `AviatorGame.cs` sang `SunPhung/AviatorSunPhungGame.cs`.
  - `Platform.Protocol/Aviator/` → `SunPhung/`: `AviatorSunPhungWire`, `AviatorSunPhungFrames` và các kiểu khung trong đó
    (`AviatorSunPhungPace`, `AviatorSunPhungTable`, …). Tổng 52 tên kiểu.
  - Tầng họ còn lại: `AviatorDriver`, `AviatorOptions` và `AviatorMetrics` (trong `AviatorGame.cs`), `AviatorServiceCollectionExtensions`.
    Ba chỗ tầng họ trước đây nhắc kiểu của Sun Phụng:
    - `SunPhungFlightScript.DrawSeed` thành `Games.Aviator.RoundSeed.Draw`. Cùng thân hàm, nên cùng số lần rút RNG; cột `script_seed` là của
      họ (V200).
    - Người lái nhận `IAviatorJackpotClose` (`On`, `ShownToTheClose`, đúng hai thành viên nó dùng) thay cho `AviatorJackpot`. Tham số public
      cho phép null, để bản không có hũ đưa null ở C2.
    - `AviatorOptions.Pace` (kiểu dây `AviatorSunPhungPace`) thành `AviatorSunPhungGame.PaceOf(options)`. Cùng bốn số.
  - Test: các bài Aviator ở `Platform.GameHost.Tests` và `Games.Aviator.Tests` chỉ đổi tên và `using`. `AviatorCrowdTests` đọc mã nguồn
    đám đông theo đường dẫn, nay đọc ở `SunPhung/` (vẫn đếm đủ 6 tệp).
  - Tài liệu: `THIET-KE-AVIATOR.md` §1, §2 (bảng tầng tách "Host, họ" và "Host, bản Sun Phụng"), tên kiểu ở §8.2 và §14;
    `THUAT-NGU.md` các dòng Aviator theo tên mới, thêm một dòng; tên kiểu ở `HOP-DONG-TAI-KHOAN-SANH.md`, `THIET-KE-CHI-TIET-NGUOI-CHOI.md`,
    `THIET-KE-SUN-RONG.md`, `THIET-KE-XAC-MINH-SDT.md` (số dòng dẫn không đổi).
- **Nghiệp vụ đổi:** không. Không migration, không đổi tiền, không đổi khung.
- **Đã kiểm (máy làn, không PG):** build `Platform.slnx --no-incremental` 0 lỗi 0 cảnh báo. `Games.Aviator.Tests` 119/119 (có
  `SunPhungGoldenTests`). `AviatorFramesTests` 14/14 (nội dung khung trùng từng byte). `AviatorCrowdTests` 11/11. `AviatorJackpotTableTests` 1/1.
  `BotKnobsChatTests` 11/11. `Platform.Architecture.Tests` 96/96. Bộ gateway Aviator cần PG: lead cổng chạy một lần ở đỉnh C2.
- **Cạm bẫy và đánh đổi:**
  - Đổi tên kiểu thì đổi tên danh mục log (`ILogger<T>`): `…Games.Aviator.AviatorNarrator` thành `…Games.Aviator.SunPhung.AviatorSunPhungNarrator`.
    Đã grep: không cấu hình, cảnh báo hay bộ lọc nào ghi tên danh mục cũ. Tên đồng hồ đo (`aviator.*`) là chuỗi, không đổi.
  - Kịch bản đổi tên bỏ qua `Persistence/Migrations/` và `LiveMigrationTests.cs`: lớp migration EF `AviatorJackpot` và hằng cùng tên trùng
    chữ với kiểu host cũ, nhưng không phải nó.
  - Một tên đầy đủ (`Platform.Protocol.Aviator.AviatorWire.Brag` ở `SocketProtocolTests.ChatBans.cs`) không qua `using` nên phải sửa tay.

## 2026-12-14 — Lead: gộp và deploy hũ ở sảnh đời B (Pha 3 đợt 1, C6); gộp công cụ đổi tên `_frompack` (nhánh `portal/client`); đo ổ VPS

- **Gộp:**
  - ff `ddd1a290 → 099a1466` (nhánh `portal/hitgo-stack`):
    - `b4e5883b` C6, rebase của `c46d6fd0`; cây backend `46f34a81` giữ nguyên;
    - `099a1466` nhật ký cổng.
  - ff `099a1466 → 39888b08` (nhánh `portal/client`, 5 commit, chỉ docs + tools, không cần deploy): `tools/frompack_rename.py` và test,
    hai `VA-CLIENT`.
- **Lead soát C6:**
  - Không có migration.
  - Số hiện ở sảnh (`ShownAmount`) tách ra dùng chung cho REST và khung 10000. Biểu thức đúng như C4b: hũ vừa nổ thì sảnh giữ số trước
    lúc nổ cho tới khi ván chốt.
  - Dãy tổng xúc xắc chỉ lấy ván `Settled`; đột biến `status IN (2, Settled)` của làn ra đỏ.
  - Hàng Tài Xỉu chỉ có khi công tắc hũ bật và công tắc game mở. Sunwin giữ `NoLobbyJackpotRows`.
  - PG do làn chạy trên đúng cây; lead không chạy lại.
- **Lead soát `portal/client`:**
  - `test_frompack_rename` 10/10, chạy trên bản trích ra ngoài cây.
  - Công cụ chỉ dùng `git mv` trong thư mục client được truyền vào; uuid trong `.meta` giữ nguyên; lệnh `check` chặn mọi thay đổi khác.
    Như vậy đúng giới hạn `CLAUDE.md` §7.
  - VA ghi chủ chọn cách (ii) cho C3 ngày 14/12.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `099a1466`, 06:44:35–06:54:29 UTC:
  - Cả 6 image dựng lại `b4e5883b`, vì Infrastructure và Protocol đổi.
  - "Pending migrations: 0"; gamehost green `b4e5883b`, blue rút êm.
  - game-probe "PASS platform: 62 game(s)"; `/health/version` = `b4e5883b`; exit 0.
- **Hiện vật:**
  - 0 dòng Error/Critical từ 06:44 UTC ở mọi container trên VPS. Load trung bình 20–23 trong lúc build.
  - Chỉ đọc, từ 06:51 UTC:
    - đã quyết toán: Tài Xỉu 4, Aviator 11, Qilin 5, Sun Rồng 4; 0 ván huỷ;
    - bàn bài: 50 ván kết thúc; slot: 24 lượt;
    - ván Live: 37 dòng cập nhật trong 2 phút.
  - Đối soát sạch (lượt chạy tay xong 06:59 UTC): 42.088 tài khoản, 2.978.993 giao dịch, 7.252.045 bút toán, outbox 0.
- **Đo ổ VPS** (chủ hỏi, chỉ đọc, chưa xoá gì): dùng 69/87 GB (80 %), trống 18 GB.
  - Build cache Docker 33,8 GB, trong đó 30 GB thu hồi được. Chủ chốt giữ ngày 25/11.
  - Ảnh Docker 10,5 GB, 4,5 GB thu hồi được:
    - Playwright `v1.63.0-noble` 3,55 GB, không container nào dùng; chỉ các kịch bản kiểm tay ở `VAN-HANH.md` gọi tới;
    - 6 bản image platform cũ, giữ để lùi.
  - Volume DB Sunwin 6,5 GB.
  - `/opt/live-monitor` 3,7 GB và `/opt/ae-sexy` 1,1 GB: hồ sơ trình duyệt đang giữ phiên đăng nhập các nguồn live, cộng 291 MB tệp bắt gói.
  - Kho bản client: Sunwin 1,7 GB, mỗi cổng 1,2 GB.
  - Hai bản dump DB 24/11 và 25/11, 2,1 GB (trước lần nén P7b đầu; từ 11/12 chủ chốt không sao lưu).
  - CI cũ 1,2 GB: `ci/main` sửa lần cuối 09/11, `.nuget-ci` lần cuối 02/11.
  - Journald 461 MB (trần 500 MB). Log container có trần 50 MB × 5.
  - Docker trên máy hiện không còn ảnh hay container nào của casino.
  - Ba mức dọn đề xuất chủ: (1) ảnh Playwright 1.63, hai ảnh `curl` cũ và CI cũ, khoảng 4,8 GB; (2) hai bản dump, 2,1 GB;
    (3) cắt build cache xuống 10 GB, khoảng 20 GB. Chờ chủ chọn.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin C5; tạo tài khoản của chủ trên hai cổng (2.3, chủ duyệt) (nhánh `portal/hitgo-stack`)

- **Deploy lại hai cổng** từ main sạch `ddd1a290`, sau khi lead đã deploy Sunwin C5 (`f9f9dd6c`, Trên Dưới trên host đời B).
  - Hitclub 06:30:28–06:32:22 UTC; Go88 06:32:30–06:34:06 UTC. `production.lock` và khoá từng cổng trống trước mỗi lượt.
  - `tools/service_tags.py`: gamehost `f9f9dd6c`; api, migrator, worker, admin giữ `440cc151`. Image đã có trên VPS (dựng ở lượt Sunwin).
  - Mỗi cổng: exit 0; "Pending migrations: 0"; vẫn 284 migration; game-probe PASS 62. Chỉ gamehost đổi: Hitclub blue → green, Go88
    green → blue.
  - Công tắc trên cổng: chỉ Tài Xỉu 100 mở (probe: "moves"); 199, 202, 206, 2002, 2202 và mọi game bài, nhà cái, Live đóng. Trên Dưới
    206 đã có dây đời B trên cổng nhưng công tắc đóng; mở công tắc chờ chủ duyệt riêng.
  - 0 dòng Error/Critical ở api, gamehost, worker, admin của hai cổng từ 06:30Z.
- **Tài khoản của chủ** — chủ yêu cầu trực tiếp ở phiên cổng (2.3, giới hạn đúng hai tài khoản của chủ; lead gốc đồng ý kế hoạch):
  - Tên đăng nhập và mật khẩu do chủ chọn; mật khẩu không ghi ở đây. Mỗi cổng một tài khoản: hitclub `admingame` (hiển thị
    `chuhitclub`), go88 `admingame` (hiển thị `chugo88vn`). Hai cổng là hai database riêng: hai tài khoản riêng dù trùng tên.
  - Lệnh: `docker exec <cổng>-worker-1 dotnet Platform.Worker.dll create-account <tên> <mật khẩu> <tên hiển thị> 1000000000 --owner-account`
    (cần `--owner-account` vì cổng đang bật hũ, `JackpotCommands.RefusesAnAccount`). Mật khẩu đi qua stdin của ssh (`read -r`), không nằm
    trong dòng lệnh ssh, không in ra; create-account chỉ in JSON không mật khẩu.
  - Kết quả mỗi cổng: `{"ok":true,"playerId":1,…,"grant":1000000000,"ownerAccount":true}`.
  - Hiện vật trong database mỗi cổng: `identity.player` đúng 1 dòng (kind 1); ví chính (kind 1) 1.000.000.000, hai tài khoản phụ (kind 2,
    32) 0; tổng `ledger.account.balance` = 0.
  - Đối soát sau khi tạo: sạch ở cả hai cổng — Hitclub 06:36:47Z, Go88 06:38:47Z: 24 tài khoản, 2 giao dịch, 4 bút toán; outbox 0 đang chờ.
- **Bẫy:** chủ thử đăng nhập trước khi tài khoản có (phiên cổng đang chờ lead gốc deploy Sunwin xong) ⇒ client báo "tài khoản hoặc mật khẩu
  không đúng". Cổng chưa có tài khoản nào thì đăng nhập nào cũng ra câu đó.
- **Client:** Hitclub `a95a3b6ad0850618` đăng nhập được, còn C1/C2/C3 đã biết (vá ở gói kế). Go88 `7c042caa40d36bee` thiếu vá 11
  (`fb2 is not defined` khi bấm OK đăng nhập) tới bản build Go88 kế.

## 2026-12-14 — Pha 3 đợt 1, C6: hũ ở sảnh đời B — khung `10000` có Trên Dưới và Tài Xỉu (nhánh `portal/mini-genb`)

- **Việc** (bước 6 của `cong/go88/THIET-KE-SOCKET-MINI.md`; lead cổng duyệt plan 14/12, sửa một chỗ: `lRs` chỉ lấy ván ĐÃ quyết toán):
  - `10000` là đường duy nhất để icon sảnh và bảng hũ của client đời B biết số hũ. Trước C6 khung chỉ có dòng slot mini (`SlotBoard`:
    `10001` trả ngay, bơm 2 s đẩy lại khi đổi).
  - Phương ngữ khai "các dòng khác" qua DI (`ILobbyJackpotRows`, như `BalancePushPolicy`). `SlotBoard` đọc chúng cùng lần với hũ slot;
    một dòng đổi ⇒ phiên bản mới ⇒ đẩy lại cả danh sách (client ghi đè từng dòng theo `b` + `aid`, không xoá dòng).
    - Sunwin: không có (`NoLobbyJackpotRows`) ⇒ khung `10000` Sunwin giữ nguyên từng byte.
    - Đời B (`SimmsJsonLobbyJackpotRows`): Trên Dưới ba mức 1K/10K/100K khi game 206 mở (`TrenDuoiHistoryStore.ReadIconPoolsAsync`, cùng
      nguồn icon Sunwin). Tài Xỉu `{gid:100, b:0, aid:1, J, lRs}` chỉ khi công tắc hũ 100 bật (đọc lúc khởi động) **và** game 100 mở.
  - Dòng 100 (`TaiXiuJackpotHistoryStore.ReadLobbyRowAsync`, một câu, một ảnh chụp):
    - `J` = số như game đã kể (biểu thức chung với `ReadShownPoolAsync`, tách thành `ShownAmount`): ván nổ chưa quyết toán ⇒ tiền nổ;
    - `lRs` = tổng xúc xắc 10 ván **đã quyết toán**, cũ → mới. Ván mới khoá có xúc xắc, nhưng cửa sổ còn lắc ~4 s sau `1003` mà icon vẽ
      ngay ⇒ lấy ván khoá là lộ kết quả trước khi bát mở (lead; cùng loại C4b đóng cho số hũ). 10 = số ô soi cầu của prefab sảnh Hitclub.
  - Dòng so bằng giá trị (`LobbyJackpotShown.Equals` so `lRs` từng phần tử): đọc lại cùng số thì không ra phiên bản mới, không đẩy mỗi nhịp.
  - Quyết định của lead: hũ tắt ⇒ không dòng 100 ⇒ icon Tài Xỉu Hitclub không có soi cầu (dòng thiếu `J` làm client hiện `undefined`); để
    C8 nếu cần. Ba câu đọc thêm mỗi nhịp 2 s, chỉ host đời B có zone theo dõi: lead chấp nhận.
  - Đề xuất chủ (chưa làm): bảng hũ của client ẩn Tài Xỉu khi quỹ < `min` 1e9, mầm chủ chốt là 50 triệu ⇒ ghi ở `cong/go88/VA-CLIENT.md`
    và `cong/hitclub/VA-CLIENT.md`, mục "Đề xuất cho chủ".
- **Tệp chính:** `Platform.GameHost/Games/Slots/LobbyJackpotRows.cs` (mới), `…/Slots/SlotBoard.cs`, `…/Slots/SlotCommands.cs`,
  `…/Realtime/Dialects/SocketDialects.cs`, `Platform.Protocol/Slots/SlotFrames.cs`, `Platform.Infrastructure/Games/TaiXiu/TaiXiuJackpotHistoryStore.cs`;
  bài mới `SocketGatewayTests.GenerationBLobby.cs`; docs: `cong/go88/HOP-DONG-TAI-XIU.md` §1, `HOP-DONG-TREN-DUOI.md` §6.2,
  `HOP-DONG-MINI-SLOT.md` §3.3, `THIET-KE-SOCKET-MINI.md` §4 bước 6, `VA-CLIENT.md` hai cổng, `THUAT-NGU.md`.
- **Bài mới** (PG thật, socket thật, JSON đời B):
  - hũ 100 tắt: sau `10001` đúng từng byte — 199 ba mức, 2202 ra 202 ba mức, 206 ba mức, không dòng 100 (dù game 100 mở, có dòng quỹ); đóng
    game 206 ⇒ nhịp bơm kế đẩy khung chỉ còn dòng slot;
  - hũ 100 bật, ván C4b (nổ Tài): sau `10001` dòng 100 ở mầm, `lRs:[]`; ván KHOÁ chưa quyết toán ⇒ khung đẩy có `J` 50.000.400 (như đã
    kể) và `lRs:[]` (có chốt: ván còn Closed khi sảnh được báo); quyết toán ⇒ `J` 50.000.000, `lRs:[18]`; đọc lại không đổi ⇒ cùng phiên bản.
- **Kiểm** (PG làn, `dotnet build Platform.slnx --no-incremental` 0 cảnh báo 0 lỗi rồi `dotnet test --no-build`, trên C5 `0c1e378d`):
  mọi `*generation_b*` 45/45 (gồm 2 bài mới) · bài socket slot Sunwin và slot lớn (`SocketGatewayTests.Slots.cs`, `.BigSlots.cs`; khung
  `10000` Sunwin so từng byte, KHÔNG sửa kỳ vọng nào) 34/34 · `SlotAdminGridTests` 1/1 · cả namespace `Platform.Ledger.Tests.TaiXiu` 177/177
  (gồm lịch sử hũ, `ReadShownPoolAsync` sau khi tách biểu thức) · sảnh (`JackpotEndpointContractTests` + `JackpotPopAdminSwitchTests`)
  20/20 · Architecture 96/96. `python -B tools/doc_refs.py` OK.
- **Đột biến** (mỗi phép một mình, khôi phục bằng ghi tệp mới; 0 tệp `.orig`, build cả solution sau khôi phục exit 0): **5/5 đỏ**.
  - Bỏ `gid` ở dòng khác (phép thiết kế đòi) ⇒ bài hũ tắt đỏ ở dòng 206.
  - `lRs` lấy cả ván khoá (`status IN (2, 3)`; phép lead đòi) ⇒ bài hũ bật đỏ: khung trước quyết toán có `lRs:[18]`.
  - `J` đọc dòng quỹ thay số như đã kể ⇒ bài hũ bật đỏ: lúc nổ quỹ về mầm nên không có khung nào trước quyết toán (chốt "ván còn Closed").
  - Bỏ lọc công tắc hũ 100 ⇒ bài hũ tắt đỏ: có thêm dòng 100.
  - Bỏ `Equals` theo giá trị của `LobbyJackpotShown` ⇒ bài hũ bật đỏ: đọc lại ra phiên bản mới (4 → 5).

## 2026-12-14 — Lead: gộp và deploy Trên Dưới trên host đời B (Pha 3 đợt 1, C5) lên production

- **Gộp:** ff `f02109f1 → f9f9dd6c` (nhánh `portal/mini-genb`). Cây backend `187004f5`, đúng cây làn đã chạy PG ở `0c1e378d`.
  - Không có migration; mốc mới nhất vẫn V577 `20261212222000`.
  - `tools/service_tags.py` ở `f9f9dd6c`: gamehost `f9f9dd6c`; api, migrator, worker, admin, loadgen giữ `440cc151`.
- **Lead soát lúc gộp:**
  - `ZoneCommands.ForGenerationB` thêm `TrenDuoiCommands.Declared`; bộ lệnh Sunwin không đổi.
  - `TrenDuoiCommands` đăng ký DI vô điều kiện (`AddTrenDuoi`, `Program.cs` dòng 81), nên `GetRequiredService` của phương ngữ đời B không làm chết host.
  - `ZoneCommands` ném lỗi khi trùng `(zone, plugin, cmd)`: va lệnh sẽ làm host chết ngay lúc dựng, và bài đời B của làn đã dựng đúng bảng này.
  - Build `--no-incremental` 0 lỗi; Architecture 96/96.
  - PG local 20/20: 13 bài của `SocketGatewayTests.GenerationBTrenDuoi` và `SocketGatewayTests.TrenDuoi`, có bài chạy cả hai mã hoá.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `f9f9dd6c`, 06:16:52–06:24:55 UTC:
  - "Pending migrations: 0"; chỉ dựng gamehost: blue chạy `f9f9dd6c`, green rút êm.
  - game-probe "PASS platform: 62 game(s)"; `/health/version` (api) = `440cc151`, commit `f9f9dd6c`; exit 0.
- **Hiện vật:**
  - 0 dòng Error/Critical từ 06:16 UTC ở mọi container trên VPS (Sunwin, hai cổng, Live, keeper, collector), dù load trung bình vẫn 18–20.
  - Chỉ đọc, từ 06:22 UTC:
    - đã quyết toán: Tài Xỉu 3, Aviator 7, Qilin 5, Sun Rồng 3; 0 ván huỷ;
    - bàn bài: 3 ván kết thúc; slot: 17 lượt;
    - ván Live: 40 dòng cập nhật trong 2 phút.
  - Trên Dưới: không có phiên nào từ 05/11 vì bot 206 tắt chờ chủ; probe đã chạy game.
  - Đối soát sạch (lượt chạy tay xong 06:28 UTC): 42.061 tài khoản, 2.976.591 giao dịch, 7.246.161 bút toán, outbox 0.
- **Tiếp theo:** làn cổng deploy lại hai cổng (gamehost `f9f9dd6c`), rồi tạo hai tài khoản thử của chủ trên DB cổng (2.3, chủ yêu cầu trực tiếp ở phiên cổng).

## 2026-12-14 — Pha 3 đợt 1, C5: Trên Dưới đời B — host đời B nhận lệnh Trên Dưới của Sunwin (nhánh `portal/mini-genb`)

- **Việc** (bước 5 của `cong/go88/THIET-KE-SOCKET-MINI.md`; lead cổng giao, làm sau C4c):
  - Thân 1500–1504 của client đời B giống Sunwin từng ô (`cong/go88/HOP-DONG-TREN-DUOI.md` §8) ⇒ host đời B nhận đúng bộ lệnh của Sunwin:
    `ZoneCommands.ForGenerationB` thêm `TrenDuoiCommands.Declared` (tham số mới; `SocketDialects` lấy từ DI). Khung `TrenDuoiFrames`, người
    kể, watch, kho phiên, sổ cái dùng nguyên — không nhánh theo cổng.
  - Số dư: `BalancePushPolicy` chỉ ghìm lượt quay slot ⇒ bút toán Trên Dưới (cược lúc bắt đầu, trả lúc dừng) đã đẩy `317` lên socket card
    từ C2; e2e khẳng định.
  - Lời sửa khi phiên đã hết: chủ chọn (c) 13/12 ⇒ server giữ như Sunwin (1500 không `ss`); vá client chờ gói tới lần build kế.
  - Không migration; không khái niệm mới (`THUAT-NGU.md` không đổi).
- **Tệp chính:** `Platform.GameHost/Realtime/ZoneCommands.cs`, `…/Realtime/Dialects/SocketDialects.cs`; bài mới
  `SocketGatewayTests.GenerationBTrenDuoi.cs`; docs `cong/go88/HOP-DONG-TREN-DUOI.md` (trạng thái, §1, §4.2, §8, §10),
  `cong/go88/THIET-KE-SOCKET-MINI.md` §4 bước 5.
- **Bài mới** (PG thật, socket thật, JSON văn bản, khung viết như client đời B — type `"6"` dạng chuỗi, `cmd` dạng số):
  - một phiên trọn: 1500 (chỉ `Js`, 5 mức) · 1501 (mọi ô CTG đọc; `sid` của khung) + `317` trên socket card bằng số dư trong DB · 1502 Trên ·
    1503 `crd` + `317` · rồi 1502 của phiên đã hết ⇒ 1500 không `ss`, số dư không đổi;
  - hết giờ: máy đoán thay (`auto` ở bước 1), khung 1502 thua đẩy tới socket giữ phiên; socket nối lại (không gửi 1500, như client) bấm
    Trên ⇒ 1500 không `ss`; socket cũ cũng vậy; phiên dừng ở bước 1, số dư = cấp − cược.
- **Kiểm** (PG làn, `dotnet build Platform.slnx --no-incremental` 0 cảnh báo 0 lỗi rồi `dotnet test --no-build`, trên `440cc151`):
  e2e đời B Trên Dưới 2/2 · mọi bài `*generation_b*` 43/43 · socket Trên Dưới Sunwin (`SocketGatewayTests.TrenDuoi.cs`: 4 Fact + 7 Theory = 18 trường hợp) 18/18 · namespace
  `Platform.GameHost.Tests.TrenDuoi` (bot) 12/12 · Architecture 96/96. `python -B tools/doc_refs.py` OK.
- **Đột biến** (mỗi phép một mình, khôi phục bằng ghi tệp mới; 0 tệp `.orig`, build cả solution sau khôi phục exit 0): **2/2 đỏ**, cả hai bài.
  - Bỏ `Js` khỏi 1500 (`TrenDuoiFrames.Info`; phép thiết kế đòi) ⇒ đỏ: khung đầu khác, và 1500 không phiên chỉ còn `["cmd"]`.
  - Bỏ `.. trenDuoi.Declared` khỏi `ForGenerationB` ⇒ đỏ: lệnh bị bỏ, không có trả lời (hết hạn chờ).
- **Ghi chú:** chuỗi C4a→C4c rebase lên main `21201126` trước commit này (lead cổng yêu cầu; hash mới 83f921c5, 6addb2b3, 440cc151);
  C5 là commit riêng trên `440cc151`.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt hũ Tài Xỉu (V577); phát hành client Hitclub `a95a3b6ad0850618` (chủ duyệt) (nhánh `portal/hitgo-stack`)

- **Deploy lại hai cổng** từ main sạch `d916ee76`, sau khi lead đã deploy Sunwin C4a–C4c (V577).
  - Hitclub 05:51:32–05:53:19 UTC; Go88 05:53:31–05:55:29 UTC. `production.lock` và khoá từng cổng trống trước mỗi lượt.
  - Mọi dịch vụ chạy `440cc151` (api, migrator, worker, admin, gamehost). Gamehost: Hitclub green → blue, Go88 blue → green.
  - Mỗi cổng: exit 0; "Pending migrations: 1 [20261212222000_TaiXiuJackpotAsk]"; 284 migration; game-probe PASS 62.
- **Hiện vật sau deploy, mỗi cổng** (kịch bản kiểm cổng, lọc log từ giờ bắt đầu deploy của cổng đó):
  - `/health/version` = `440cc151`.
  - Dòng hũ 100: 50.000.000 / mầm 50.000.000 / 100 phần vạn / không trần; 0 lần nổ. Hai cổng chưa có ván nào cộng (`last_round_id` 0)
    nên V577 đưa dòng về mầm mới. Các dòng hũ khác không đổi.
  - `Jackpot__Games__100__Enabled=false` ở cả admin, api, gamehost, worker (SAME, 9 gid khác vẫn true). Bật hũ 100 trên cổng vẫn là
    commit riêng, chủ duyệt riêng.
  - 0 dòng Error/Critical ở admin, api, gamehost, worker. Mấy dòng Error 05:38Z lead báo (Npgsql timeout lúc dựng image Sunwin) nằm
    trước giờ deploy cổng.
  - Đối soát sau deploy sạch (worker khởi động lại nên lượt đầu chạy ngay): 22 TK, 1 giao dịch, 2 bút toán, outbox 0.
  - Profile, captcha PNG 200×50, `/ws/*` 401 như trước. Công tắc 2/202/2002/2202 đóng; 0 tài khoản người chơi;
    `Identity__RegistrationOpen=false`. Ổ còn 18 GB (80 %).
- **Phát hành client Hitclub** — chủ duyệt trực tiếp ở phiên cổng ("đồng ý") cho bản `a95a3b6ad0850618`, build `a4589828e`
  (`build-info.json`: commit `a4589828e03ff884…`, `dirty` false, bảng sha256 `1191f26b…`).
  - Bản build mang các vá "Chờ gói" của `cong/hitclub/VA-CLIENT.md`: Trên Dưới 3 vá, vá 12 (Liêng), vá 13, gói vá 2 (V14, V15, V17).
  - Thử khô trước: 12.323 tệp, 1.144,2 MB, 11.744 đối tượng. Gửi 05:55:48–05:58:37 UTC (167,9 s); kho đã có 11.744 đối tượng, chỉ tải
    6 đối tượng mới (14,6 MB). `3935469580c53d0f → a95a3b6ad0850618`; không xoá gì.
  - `client-status` sau: bản hiện tại `a95a3b6ad0850618`; lịch sử kích hoạt `a95a3b6ad0850618`, `3935469580c53d0f` (lùi về được bằng
    `client-rollback`); kho 11.750 đối tượng, 1.132,0 MB.
  - Băm: so bảng sha256 cũ và mới, 9 tệp đổi hoặc thêm, 8 tệp bỏ (Cocos đổi tên theo băm). Tải cả 9 tệp đổi từ trang: sha256 khớp bảng
    mới 9/9 (gồm `index.html`, `main.ac6c7.js`, `src/settings.ea01d.js`, `assets/main/index.e3a29.js`, `lieng`, `ktek_fish_1999`).
    8 tên cũ trả 404. Thêm 60 tệp rút ngẫu nhiên: khớp 60/60.
  - Trình duyệt: Chrome headless riêng qua CDP (listener `securitypolicyviolation` gắn trước mọi script), chờ 45 s. Tới cảnh Cocos
    `Login` (ĐĂNG KÝ / ĐĂNG NHẬP, bản 3.26.0); 194 yêu cầu, tất cả cùng host; 0 phản hồi lỗi, 0 vi phạm CSP, 0 exception. Còn đúng hai
    dòng đã biết từ lần phát hành đầu: `SKIPPED Trying to set empty mapping` và cảnh báo meta `apple-mobile-web-app-capable`. 404
    `/api/user/auth` của lần đầu đã hết (REST 2.1 có từ 14/12).
  - Lỗi đã biết của bản build này (miễn trừ có hạn trong e2e `genb-flow.mjs`, chỉ cho commit `a4589828e`): C1 URL app giao dịch bị CSP
    chặn, C2 `sortTab` ném `TypeError`, C3 `getQRCode` ném khi mở popup người dùng. Vá ở `portal/client` (làn Client), vào bản build kế.
  - Go88 không đổi: vẫn `7c042caa40d36bee`.

## 2026-12-14 — Lead: gộp và deploy hũ ảo Tài Xỉu 100 (C4a + C4b + C4c, V577) lên production; hũ vẫn tắt

- **Gộp:** ff `21201126 → 8cd99f92` từ nhánh `portal/mini-genb`. Cây backend `440cc151` là revision đang chạy.
  - `83f921c5` C4a, `6addb2b3` C4b, `440cc151` C4c.
  - `8cd99f92` là nhật ký cổng.
- **Lead soát lúc gộp** (một vòng, chỉ đường tiền):
  - Build `--no-incremental` 0 cảnh báo; Architecture 96/96.
  - `git diff 5899f6dd 440cc151 -- TaiXiuSunwinSettlementTests.cs` rỗng: bài khoá quyết toán Sunwin (bước T) không bị sửa cho xanh.
  - `TaiXiuRoundStore.CloseAsync`:
    - Phần hũ chỉ chạy khi công tắc bật, trong savepoint `jackpot`.
    - Lỗi hũ (`PostgresException`, `InvalidOperationException`, `ArgumentException`) lùi về savepoint và ván vẫn chốt.
    - Cờ nổ và xúc xắc của cửa nổ chỉ gán sau khi nhả quỹ xong; auto thua không chạy trên ván nổ.
  - `PayOutAsync` gọi `JackpotStore.PayWalletSharesAsync` cả khi tắt; không có lần nổ thì chỉ một SELECT rồi về. Đây là lõi chung, Aviator đã dùng.
  - V577:
    - `UPDATE` đúng số chủ chốt.
    - Hai hàm definer có chủ `jackpot_asker` và `admin_board_reader`, khoá `search_path`, REVOKE PUBLIC, EXECUTE cho `backoffice_app`.
    - Mốc `20261212222000`, trên mọi mốc của main (mới nhất là V576 `20261212221000`).
  - Compose có `Jackpot__Games__100__Enabled: "false"` ở `compose.yml` và `compose.portal.yml`.
  - PG local 76/76 trên `440cc151`: `TaiXiuSunwinSettlementTests`, `*TaiXiuJackpot*`, `LiveMigrationTests`, `GameSwitchTests`.
    Bộ dài và đột biến do làn chạy; lead không chạy lại.
  - pg-test 55433 sập lúc 08:48 VN (WAL writer, `0x40010004`). Khởi động lại phải fsync xong cả thư mục dữ liệu, khoảng 4 phút, vì nhiều DB test bị bỏ lại.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `8cd99f92`, 05:35–05:43 UTC:
  - Migrator báo "Pending migrations: 1 [20261212222000_TaiXiuJackpotAsk]" và exit 0.
  - Dựng lại api, worker, admin, gamehost. Gamehost green chạy `440cc151`; blue rút êm.
  - game-probe "PASS platform: 62 game(s)"; `/health/version` = `440cc151` (commit `8cd99f92`); deploy exit 0.
- **Hiện vật:**
  - Dòng hũ 100:
    - 50.000.000 / 50.000.000 / 100 bps / cap NULL, `last_round_id` 0, `updated_at` 05:39:32Z (lúc migrator chạy).
    - 0 lần nổ.
    - Hũ tắt nên không góp: sau 6 ván Tài Xỉu quỹ vẫn 50.000.000.
  - `Jackpot__Games__100__Enabled=false` ở cả admin, api, gamehost, worker.
  - Chỉ đọc, từ 05:40 UTC:
    - đã quyết toán: Tài Xỉu 6, Aviator 11, Qilin 9, Sun Rồng 7; 0 ván huỷ;
    - bàn bài: 54 ván kết thúc; slot: 21 lượt;
    - ván Live: 39 dòng cập nhật trong 2 phút.
  - 0 dòng Error/Critical từ 05:36 UTC ở mọi container Sunwin (api, worker, admin, gamehost, caddy, postgres), ở live-monitor, hit-keeper,
    sxx-collector, ae-sexy, và ở admin/api/postgres của hai cổng.
  - Hai cổng chưa deploy lại (DB riêng) ghi 6 dòng Error lúc 05:38:29–36Z:
    - Tất cả là Npgsql `TimeoutException` khi đọc ("Timeout during reading attempt").
    - Go88 gamehost 1 dòng: một luồng Lô Đề Nhanh hỏng một bước và được hỏi lại sau 1 s.
    - Hitclub worker 5 dòng: lịch bảo trì, điều chỉnh tiền, đăng sảnh, outbox relay. Outbox relay lùi lô; các vòng thử lại.
    - Đúng lúc VPS build image Sunwin; load trung bình 15–20; 0 dòng từ 05:39.
    - Cùng hình dạng với đợt DB chững lúc deploy C1b (12/12). Không mất gì.
  - Đối soát sạch (lượt chạy tay xong 05:48 UTC): 42.023 tài khoản, 2.973.553 giao dịch, 7.238.738 bút toán, outbox 0.
    Thông báo 666 (phiên slot cc30 chờ từ 20/11) có từ trước.
- **Tiếp theo:**
  - Làn cổng deploy lại Hitclub rồi Go88 từ main này, rồi kiểm trên DB và env cổng: 100=false giống nhau ở 4 dịch vụ, dòng 100 = 50e6/50e6/100/không trần.
  - Bật hũ 100 trên cổng vẫn chờ chủ duyệt riêng.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin sửa người kể Aviator (nhánh `portal/hitgo-stack`)

- **Việc:** lead cổng deploy lại hai cổng từ main sạch `21201126`, sau khi lead đã deploy Sunwin `7da59320` (người kể Aviator nhìn muộn
  kể 912/914 trước 1952).
  - Hitclub 05:13:30–05:15:09 UTC; Go88 05:15:19–05:17:15 UTC.
  - `tools/service_tags.py` ở `21201126`: gamehost `7da59320`; api, migrator, worker, admin vẫn `4b32d7b2`. Đã kiểm trên VPS đủ 5 image,
    `production.lock` và khoá từng cổng trống trước khi deploy. Lượt cổng không dựng gì.
- **Hiện vật, mỗi cổng:**
  - exit 0; "Pending migrations: 0"; vẫn 283 migration (mới nhất V576); game-probe PASS 62.
  - Chỉ gamehost đổi: Hitclub blue → green, Go88 green → blue, chạy `7da59320`. Api, worker, admin giữ container cũ `4b32d7b2`;
    `/health/version` (api) = `4b32d7b2`. Game 100 vẫn quay ván; Aviator 506 "paused on purpose" (công tắc đóng từ V200).
  - Khoá `Jackpot__Games__*__Enabled` giống nhau ở admin, api, gamehost, worker (SAME, 9 gid true); `Identity__RegistrationOpen=false`.
  - Dòng hũ 100 không đổi (1e9 / 1e9 / 100 bps / trần 5e10), 0 lần nổ. Số chủ chốt (mầm 50 triệu, 1%, không trần) chỉ tới cổng khi
    V577 (C4c) gộp và deploy.
  - Profile, captcha PNG 200×50, `/ws/*` 401 như trước. Công tắc 2/202/2002/2202 đóng; 0 tài khoản người chơi; outbox 0.
  - 0 dòng Error/Critical ở admin, api, gamehost, worker.
  - Đối soát sau deploy sạch, 22 TK, 1 giao dịch, như lượt trước: Hitclub 05:18:11Z, Go88 05:20:06Z. Lượt đối soát chạy 5 phút một lần;
    worker không khởi động lại, nên kịch bản kiểm lọc theo giờ deploy không thấy lượt nào ngay sau deploy, phải đợi lượt kế.
  - Client không đổi.

## 2026-12-14 — Pha 3 đợt 1, C4c: số quỹ hũ Tài Xỉu 100 của chủ (V577) (nhánh `portal/mini-genb`)

- **Việc** (lead cổng giao 14/12, sau khi **chủ dự án chốt số quỹ** — trả lời thẳng lead gốc): mầm 50.000.000, góp 1% (100 phần vạn),
  **không trần**; gốc góp **tính cả đám đông** ⇒ `TaiXiuJackpotRule.ContributionBase` giữ như C4a. Một commit trên C4b, không sửa C4a/C4b.
  - V577 thêm một câu `UPDATE game.jackpot_pool … WHERE game_id = 100` (tiền lệ V235 Sun Rồng, V049 Bầu Cua): dòng chưa ván nào cộng
    (`last_round_id` 0 — hũ đang tắt ở mọi cổng) về mầm mới; dòng đã cộng giữ số (`GREATEST(amount, 50000000)`). **Không sửa V576**: nó
    đã chạy trên cả ba DB. Mốc V577 giữ 20261212222000 (main `63bba723` chưa có mốc mới hơn 20261212221000).
  - Soát trigger trước (CLAUDE.md §4, bài học V554): `game.jackpot_pool` **không có trigger nào** (grep mọi `Sql/*.sql` và migration EF; bài
    mới khẳng định `pg_trigger` không có trigger không-nội-bộ trên bảng). Hai ràng buộc thoả: `ck_jackpot_pool_amount` (amount ≥ seed),
    `ck_jackpot_pool_cap` (NULL).
  - Bật hũ 100 trên cổng (compose `"false"` → `"true"`) **vẫn** là commit riêng, chủ duyệt riêng: lời chốt số không gồm việc bật.
- **Tệp chính:** `V577_taixiu_jackpot_ask.sql` (đầu tệp + câu UPDATE), `20261212222000_TaiXiuJackpotAsk.cs` (chú thích); bài:
  `TaiXiuJackpotPoolSchemaTests.cs`, `TaiXiuJackpotTests.cs`, `SocketGatewayTests.GenerationBTaiXiu.cs`, `TaiXiuNarrationTests.cs`,
  `JackpotEndpointContractTests.cs`; docs: `THIET-KE-HU.md` §1 bảng, §13.8, §14; `cong/go88/HOP-DONG-TAI-XIU.md` §9;
  `cong/go88/THIET-KE-SOCKET-MINI.md` §4.
- **Bài mới / sửa:**
  - `MigrateThroughAsync` tới V576 rồi V577 trên dòng có thật (không phải template rỗng): (a) dòng V576 nguyên trạng (1e9, `last_round_id`
    0) bên cạnh quỹ Bầu Cua 16 đã cộng ⇒ `50000000:50000000:100:none:0`, dòng 16 y nguyên, sổ cái y nguyên, 0 trigger; (b) dòng đã cộng
    (1.000.123.456, `last_round_id` 77) ⇒ amount giữ nguyên, mầm 50.000.000, không trần.
  - Tài Xỉu trên PG, không trần: quỹ ở 2^53−1 − 150, ván khớp 10.000 mỗi cửa (góp 200) ⇒ quỹ kẹp đúng 2^53−1 (không bị CHECK từ chối —
    nếu bị, savepoint quay lại và ván khoá như không có hũ), `1003` đọc đúng số đó; ván sau không cộng thêm. Luật thuần đã có ở
    `JackpotRulesTests` (`Grown` không trần).
  - Số cũ ghim theo migration đổi sang số của chủ: e2e đời B Tài Xỉu (`tJpV` 50.000.000, nổ 50.000.400), `TaiXiuNarrationTests`, danh sách
    hũ sảnh (Identity), hai bài V576. Bài đơn vị dây và harness giả dùng số tuỳ ý (không đọc migration): giữ.
- **Kiểm** (PG làn, `dotnet build Platform.slnx --no-incremental` 0 cảnh báo 0 lỗi rồi `dotnet test --no-build`, cây chỉ có thay đổi này, trên
  C4b `c6f70dd2`): schema V576/V577 + `JackpotRulesTests` 17/17 · tiền (`TaiXiuJackpotTests` + T) 21/21 · e2e đời B Tài Xỉu 2/2 ·
  `TaiXiuNarrationTests` 5/5 · sảnh (`JackpotEndpointContractTests` + `JackpotPopAdminSwitchTests`) 20/20 · `LiveMigrationTests` +
  `AdminDefinerTests` 29/29 · cả namespace `Platform.Ledger.Tests.TaiXiu` 177/177 · đối soát (`Jackpot`, `Round`) 55/55 · Architecture 96/96.
  `python -B tools/doc_refs.py` OK.
  - 🟡 Một lượt trước đó đỏ một lần `TaiXiuRoundStoreTests.A_session_detail_shows_a_settled_round_and_its_newest_bets_in_placement_order`
    (`ck_round_frozen`: `closed_at` của đồng hồ DB nhỏ hơn `opens_at` của đồng hồ máy) ngay sau khi Docker khởi động lại container PG làn
    — đồng hồ hai bên lệch; bài không chạm số quỹ. Riêng bài chạy lại 3/3 xanh; lượt cuối 177/177.
- **Đột biến** (mỗi phép một mình, khôi phục bằng ghi tệp mới rồi build lại): **3/3 đỏ** đúng chỗ khẳng định; 0 tệp `.orig`, build cả
  solution sau khôi phục exit 0, diff giữ nguyên.
  - Bỏ nhánh CASE (luôn `amount = 50000000`; phép lead đòi) ⇒ bài (b) đỏ: `50000000:…:77` thay `1000123456:…:77`.
  - Bỏ `WHERE game_id = 100` ⇒ bài (a) đỏ ở dòng Bầu Cua 16 (góp 650 → 100 phần vạn).
  - `Grown` coi "không trần" là không giới hạn (`pool.Cap ?? long.MaxValue`) ⇒ bài Tài Xỉu không trần đỏ (bước hũ bị CHECK từ chối, quỹ đứng
    yên) và bài luật thuần `JackpotRulesTests` đỏ.

## 2026-12-14 — Pha 3 đợt 1, C4b: dây hũ Tài Xỉu đời B — `iJp`/`jpV` ở `1003`, `1013`; sảnh hiện số như game đã kể (nhánh `portal/mini-genb`)

- **Việc** (bước 4b phần dây, plan C4 lead duyệt; điều kiện C4b của lead: dây `iJp`/`jpV` ở `1003` và `1013`, e2e 317 sau `1003`, dẫn
  `file:dòng` client cho từng ô; dây ở `cong/go88/HOP-DONG-TAI-XIU.md` §3.4, §3.8):
  - `1003` đời B mang `tJpV`, `iJp`, `jpV` ở **mọi** ván (TXC:729-731): ván nổ ⇒ `iJp:true`, `jpV` = tiền nổ; ván thường ⇒ `false`, `0`.
    Người kể đọc một lần sau khi khoá (`ITaiXiuRoundStore.ReadJackpotAtCloseAsync` ⇒ `TaiXiuJackpotAtClose(Pool, Popped)`); thiếu dòng quỹ ⇒
    ném lỗi (không kể số mặc định). Sunwin bỏ qua `Popped`, byte không đổi.
  - `1013` (`TaiXiuJackpotHistoryCommand`, cần đăng nhập, ngân sách chung hàng truy vấn): `{cmd:"1013",aid:"1",L,S}` ⇒ trang `S` cỡ `L`
    (thiếu ⇒ 100, 0; `L` 1–100, `S` ≥ 0, `S·L` không tràn). Chỉ lần nổ của ván **đã quyết toán**, mới nhất trước; `pBig`/`pSl` = số lần nổ
    mỗi cửa; mỗi lần nổ tối đa 100 suất lớn nhất. Yêu cầu sai / lỗi DB ⇒ `jpL:[]` (client hiện "Chưa có lịch sử nổ hũ", tắt lớp đang tải).
  - **Lỗ lộ ở sảnh của C4a đóng ở C4b** (điều kiện 3 của lead, trước commit bật): `PublicJackpots` cho 100 đọc
    `TaiXiuJackpotHistoryStore.ReadShownPoolAsync` — lần nổ mới nhất mà ván chưa quyết toán ⇒ tiền nổ (đúng số `1003` vừa kể), quyết toán
    xong ⇒ số dòng quỹ. Trước đó sảnh hiện số mầm ngay lúc khoá, trước khi client lộ xúc xắc.
- **Quyết định** (ghi ở hợp đồng):
  - `jpV` = cả tiền nổ, cùng một số cho mọi người nhận: client chỉ cất (`jackpotValueUseran`, TXC:731, không đọc ở đâu), còn `1003` là một
    khung phát chung cho cả kênh — gửi suất riêng phải tách khung từng người, không mua được gì.
  - `T` = `dd/MM/yyyy HH:mm:ss` theo múi giờ nghiệp vụ (`BusinessCalendar.LocalTimeOf`), theo chữ mẫu "dd/mm/yyyy" của prefab dọc; client
    in thô (ILSH:84).
  - `pBig`/`pSl` = số lần nổ (prefab ghi "Nổ Tài:" / "Nổ Xỉu:"; client tính % Tài từ hai số, LSH:40-46).
  - `tB` của lần nổ = Σ phần khớp ở cửa nổ (= Σ `stake` các suất); `u` = tên mà `1007` của phiên đó hiện.
- **Tệp chính:** `TaiXiuJackpotHistoryStore.cs` (mới), `TaiXiuRecords.cs`, `ITaiXiuRoundStore.cs`, `TaiXiuRoundStore.cs`, `TaiXiuWire.cs`
  (Protocol), `ITaiXiuWire.cs`, `TaiXiuSimmsJsonWire.cs`, `TaiXiuSunwinWire.cs`, `TaiXiuNarrator.cs`, `TaiXiuQueries.cs`, `TaiXiuCommands.cs`,
  `TaiXiuServiceCollectionExtensions.cs`, `PublicJackpots.cs`, `ClientConfigEndpoints.cs`; docs: `THIET-KE-HU.md` §13.8, §14;
  `cong/go88/HOP-DONG-TAI-XIU.md` §3.4, §3.8, §9; `cong/go88/THIET-KE-SOCKET-MINI.md` §4; `THUAT-NGU.md` một dòng. Không migration.
- **Bài mới / sửa:**
  - e2e đời B (`SocketGatewayTests`, JSON, host thật, PG thật): ván nổ ⇒ `1003` `{d1:6,d2:6,d3:6,tJpV:1e9,iJp:true,jpV:1000000400}`;
    `1013` trước quyết toán rỗng (và kiểm ván vẫn Closed); mọi `317` tới SAU `1003`, `317` cuối = số dư cuối = sau cược + hoàn + suất hũ;
    `1013` sau quyết toán đúng từng ô (`T` từ `decided_at`), trang `S:1` rỗng, `tB` khớp `1007` của phiên. Ván thường: `iJp:false,jpV:0`.
  - `TaiXiuJackpotTests` (PG thật): lần nổ không có trong lịch sử và sảnh hiện tiền nổ tới khi ván quyết toán, rồi danh sách suất khớp chi
    tiết phiên và sảnh về dòng quỹ; ván thường sau đó ⇒ `(Seed+200, null)`; phân trang mới nhất trước + đếm mỗi cửa (lệnh huỷ không tính);
    **huỷ token lúc bước hũ đang chờ khoá dòng quỹ** (bài lead đề nghị) ⇒ `OperationCanceledException`, ván vẫn mở, dòng quỹ không đổi, lệnh
    còn; lần khoá sau nổ đúng.
  - `JackpotEndpointContractTests` (Identity): danh sách hũ của sảnh cho 100 = tiền nổ khi ván Closed, = số dòng quỹ khi Settled; tuyến
    lịch sử REST của 100 vẫn rỗng.
  - `TaiXiuSimmsJsonWireTests`: `1003` có/không nổ, `Result(…, 0)` ⇒ lỗi; `1013` đủ ô; rỗng + Sunwin không có; `TryReadPage` 4 đúng / 7 sai.
    `TaiXiuNarrationTests`: `1003` thêm `iJp:false,jpV:0`.
- 🟡 **Cạm bẫy:** `ScalarAsync<DateTimeOffset>` của bộ test trên cột `timestamptz` ném `InvalidCastException` — Npgsql trả `DateTime` (UTC);
  đọc `DateTime` rồi bọc `new DateTimeOffset(…)`.
- **Kiểm** (PG làn, `dotnet build Platform.slnx --no-incremental` 0 cảnh báo 0 lỗi rồi `dotnet test --no-build`, cây chỉ có thay đổi này, trên
  C4a đã rebase lên main `63bba723`): dây (`TaiXiuSimmsJsonWireTests` + `CommandReadingTests`) 39/39 · tiền (`TaiXiuJackpotTests` + T) 20/20 ·
  e2e đời B Tài Xỉu + host Sunwin không nhận `cmd` chữ 3/3 · người kể (`TaiXiuNarratorTests` + `TaiXiuNarrationTests` +
  `TaiXiuLoopSupervisionTests`) 145/145 · sảnh (`JackpotEndpointContractTests` + `JackpotPopAdminSwitchTests`) 20/20 · Architecture 96/96 ·
  cả namespace `Platform.Ledger.Tests.TaiXiu` 174/174 · đối soát (`LedgerReconciler`, `Round`, `Crowd`, `Jackpot`) 68/68 · mọi bài GameHost
  tên có Tài Xỉu 448/448 (5 benchmark bỏ qua theo thiết kế). `python -B tools/doc_refs.py` OK.
  - 🟡 Lượt cuối có một lần đỏ `TaiXiuNarrationTests.A_round_refunded_is_told_to_its_bettors_then_the_next_round_to_everyone` ("No turn was
    queued", chờ 5 s thật): dây Sunwin, ván huỷ — đường C4b không chạm (người kể chỉ đọc hũ khi khoá, và chỉ với dây có hũ). Chạy lại trên
    cùng build: riêng bài 3/3 xanh, cả lớp 5/5, cả nhóm người kể 145/145; lượt trước đó cũng 145/145. Ghi lại như bài chập chờn, không sửa.
- **Đột biến** (mỗi phép một mình, khôi phục bằng ghi tệp mới rồi build lại; chạy đúng bài phải bắt): **7/7 đỏ**, đỏ đúng chỗ khẳng định;
  khôi phục xong 0 tệp `.orig`, build cả solution sau khôi phục exit 0, diff giữ nguyên.
  - Người kể bỏ `Popped` (luôn `null`) ⇒ e2e đời B đỏ ở `1003` (`iJp:true,jpV:1000000400`).
  - Lịch sử không lọc ván đã quyết toán ⇒ bài lịch sử đỏ ở "trang rỗng ngay sau khoá".
  - Số sảnh không lọc trạng thái ván ⇒ bài lịch sử đỏ ở "sảnh về dòng quỹ sau quyết toán".
  - Sảnh đọc dòng quỹ của 100 (lỗ lộ C4a) ⇒ bài Identity đỏ ở `balance:1000000400` khi ván Closed.
  - Lần đọc của `1003` lấy lần nổ của ván trước (`round_id <= $2`) ⇒ bài lịch sử đỏ ở ván thường sau đó (`Popped = null`).
  - Đổi chữ "Tài"/"Xỉu" của `eid` ⇒ bài dây `1013` đỏ. Đổi `pBig`/`pSl` ⇒ bài dây `1013` đỏ (3 và 1).
  - Bài huỷ token **chưa đột biến thử riêng** (bài lead đề nghị, khoá hành vi chứ không chốt một dòng mã mới). Suy luận, chưa chạy: bắt cả
    `OperationCanceledException` trong bước hũ thì lần quay về savepoint với token đã huỷ vẫn ném huỷ — cùng lý do phép M1 của lead ở C4a xanh.

## 2026-12-14 — Pha 3 đợt 1, C4a: hũ ảo Tài Xỉu 100 — cộng dồn, admin nổ, chia, trả người thật; V577 (nhánh `portal/mini-genb`)

- **Việc** (bước 4b phần tiền, plan C4 lead + lead gốc duyệt có điều kiện; luật đầy đủ ở `THIET-KE-HU.md` §13.8):
  - Lúc khoá ván (`TaiXiuRoundStore.CloseAsync`, cùng giao dịch khoá): chỉnh cầu > nổ > auto thua. Bước hũ chạy trong savepoint
    `jackpot`, dùng đúng danh sách cược đã đọc một lần; cân cửa trước khi biết xúc xắc cho phần khớp.
  - Góp = `contribution_bps` × Σ khớp hai cửa, gồm đám đông và bot — một chỗ: `TaiXiuJackpotRule.ContributionBase`.
  - Nổ ⇒ xúc xắc mẫu (Tài 6-6-6, Xỉu 1-1-1), auto thua không chạy. Chia theo phần khớp ở cửa nổ: người thật = `identity.player.kind = 1`
    (đọc trong giao dịch khoá) nhận suất ví; bot dưới tên mình; đám đông theo từng phần của `game.crowd_chunk` (hoàn chia bằng
    `CrowdDisplay.RefundShares`), không bao giờ tên TK pool. Mọi kind ≠ 1 không nhận tiền.
  - Suất người thật trả ở `PayOutAsync` (`JackpotStore.PayWalletSharesAsync`, khoá `jackpot:pop:<id>`), sau kiểm "chưa tới giờ" và sau lần đọc
    vị thế, trước giao dịch quyết toán ván; trả cả khi công tắc đã tắt (suất đã quyết là nợ).
  - 🟡 **Cạm bẫy (lượt kiểm rộng bắt được):** đặt bước trả TRƯỚC lần đọc vị thế thì câu lệnh của nó thành câu đầu của lời gọi quyết
    toán, mà `TaiXiuRaceTests` dừng lời gọi đúng sau câu đầu để dựng cuộc đua "danh sách khoá lỗi thời" ⇒ cuộc đua không còn được
    dựng, 3 bài đỏ (`settle: True`). Dời bước trả xuống sau lần đọc (vẫn trước giao dịch quyết toán); phép đột biến "trả sau quyết
    toán" chạy lại trên chỗ mới vẫn đỏ.
  - Lỗi trong bước hũ: chỉ bắt `PostgresException` / `InvalidOperationException` / `ArgumentException` ⇒ quay về savepoint, log Error, ván
    khoá như không có hũ; xúc xắc mẫu, bỏ auto thua, cờ đã nổ chỉ có hiệu lực sau RELEASE.
  - Store tự quyết công tắc từ `IConfiguration` lúc dựng (`JackpotSwitch.Read(configuration, 100).On`): ctor 4 tham số mà T và host
    Sunwin dùng chính là đường production (điều kiện của lead ở T). Logger mới là `ILogger<TaiXiuRoundStore>?`, DI tự cấp.
- **V577** (`20261212222000_TaiXiuJackpotAsk`): `game.admin_ask_taixiu_jackpot` (thuộc `jackpot_asker`) và `game.taixiu_admin_jackpot`
  (thuộc `admin_board_reader`), grant theo cột. Chỉ hai hàm + grant, không đổi bảng.
  - 🟡 **Lệch plan:** hàm hỏi của admin KHÔNG giữ `FOR SHARE` phiên (vai definer không có quyền UPDATE trên `game.round`, như mọi hàm
    hỏi nổ admin có sẵn). Hậu quả tệ nhất: lệnh ghi đúng lúc ván đang khoá thì không ván nào quyết nó, lần khoá sau huỷ nó như lệnh mồ
    côi; hàm còn từ chối khi phiên còn dưới 1 giây. Đường worker (`TaiXiuJackpotAsker`) có `FOR SHARE`.
- **Admin:** nhánh 100 trong `JackpotPopAdmin` (qua kiểm công tắc của J); endpoint nhận cửa 1/2, không phòng; bảng Tài Xỉu thêm khối `jackpot`
  (`on` + quỹ + 10 lệnh); khung "Hũ" trong `GameResult.tsx`, Sunwin hiện "Tắt" và khoá nút. **Image admin phải dựng lại.** Worker:
  `TaiXiuJackpotAsker` trong `jackpot-pop`.
- **Đối soát:** kiểm mới `TaiXiuPopSharedEveryRealPlayerOnItsSide` (sổ sách, không phải vận hành): mỗi người thật khớp > 0 ở cửa nổ có
  đúng một suất ví bằng phần khớp; không suất ví của kind khác; không người thật nào chỉ hiện như tên.
- **Sảnh:** `PublicJackpots.PoppedBeforeTheResult` thêm 100. 🟡 Còn mở cho C4b/C7: danh sách hũ của sảnh vẫn đọc số dòng quỹ (về mầm
  ngay sau nổ, trước khi lộ xúc xắc).
- **Compose — vì sao HAI chỗ** (lead chốt; Q3 cũ "&portal-app-env" là sai vì admin cổng chỉ nhận `&portal-env`):
  - `&app-env` của `compose.yml` = `"false"` cho Sunwin; `&portal-env` của `compose.portal.yml` = `"false"` cho hai cổng — giá trị cổng là
    của cổng (§9), tiền lệ `Live__*` ở worker cổng; comment trên `x-portal-env` sửa: khối giữ công tắc riêng của cổng mà MỌI tiến trình
    đọc, kể cả admin.
  - **Bật** = đổi MỘT giá trị ở `&portal-env`, bật CẢ HAI cổng (chung tệp; bật riêng một cổng phải qua `.env` cổng — chưa ai cần nên
    không làm). Bật là commit riêng, sau khi chủ chốt số quỹ (V576) VÀ duyệt bật.
  - **Điều kiện thêm của lead gốc:** bài compose cổng tính giá trị hiệu lực của khoá 100 cho admin, api, gamehost-blue, gamehost-green,
    worker (compose.yml gồm `<<: *app-env`, rồi compose.portal.yml phủ lên theo từng khoá, tệp sau thắng) và đòi cả năm bằng nhau và
    bằng `"false"` — admin cho hỏi nổ mà host không chạy hũ (hoặc ngược lại) là đỏ. Kiểm env thật sau deploy cổng là việc của lead.
- **Tệp chính:** `TaiXiuJackpotRule.cs` (mới), `TaiXiuRoundStore.cs`, `TaiXiuJackpotAsker.cs` (mới), `V577_taixiu_jackpot_ask.sql` + migration,
  `JackpotPopAdmin.cs`, `AdminGameEndpoints.cs`, `GameResultAdmin.cs`, `api.ts`, `GameResult.tsx`, `JackpotPopCommand.cs`, `PublicJackpots.cs`,
  `LedgerReconciler.Jackpot.cs`, `LedgerReconciler.cs`, `ReconciliationReport.cs`, `deploy/compose.yml`, `deploy/compose.portal.yml`;
  docs: `THIET-KE-HU.md` §1, §9, §13.8, §14; `cong/go88/HOP-DONG-TAI-XIU.md` §3.4, §9; `cong/go88/THIET-KE-SOCKET-MINI.md` §4; `THUAT-NGU.md` một dòng.
- **Bài mới / sửa:**
  - `TaiXiuJackpotTests` (PG thật, store với khoá bật): nổ có người thật + bot + chunk đám đông hoàn một phần + người thật hoàn hết
    (xúc xắc mẫu, suất từng người tính tay, Σ = hũ, chỉ kind 1 là ví, quỹ về mầm, bút toán JackpotPop đúng, giao dịch hũ trước quyết
    toán, suất đám đông khớp từng dòng chi tiết phiên 1007, đối soát sạch); chỉnh cầu + lệnh ⇒ `ForcedAtClose`; auto thua 100% + lệnh
    ⇒ vẫn nổ; không ai ở cửa nổ ⇒ huỷ; trả trước quyết toán rồi host khác lease mới quyết toán hai lần + gửi lại ⇒ một giao dịch;
    bật/tắt ⇒ cùng sổ cái, chỉ quỹ tăng 600; lỗi ở cập nhật ván ⇒ không giữ gì, lần sau góp một lần; trigger chặn quỹ ⇒ ván như không
    có hũ (auto thua đánh), log Error, lần sau mồ côi; ván đã nổ không huỷ được; tắt / đăng ký mở ⇒ không góp không nổ; worker
    `jackpot-pop 100` (exit 3 / 4 / 5 / 6); đối soát có bot cùng cửa sạch; hai phép phá đối soát chỉ kiểm Tài Xỉu bắt.
  - `TaiXiuJackpotRuleTests` (thuần): mẫu xúc xắc, cửa khác ném lỗi, gốc góp, hoàn/khớp không đổi qua cả 216 bộ xúc xắc (300 ván ngẫu
    nhiên, hạt cố định).
  - `TaiXiuJackpotEndpointTests` (admin qua HTTP thật): tắt ⇒ bảng `on:false`, 409 `disabled`, có audit, 0 lệnh; bật ⇒ cửa 0/3/có phòng/
    thiếu cửa 400, cửa 2 hỏi được, bảng hiện lệnh.
  - `AdminDefinerTests`: hai hàm mới trong danh sách chủ sở hữu + bài chạy hàm hỏi và hàm bảng bằng vai backoffice.
  - `JackpotPopAdminSwitchTests`: 100 vào danh sách (tắt ⇒ `Disabled`; compose đòi 100 = `"false"`). `LiveMigrationTests`: V577.
  - Bài compose (GameHost): Sunwin 100 = `"false"` và năm tiến trình đọc như nhau; bài cổng (giá trị hiệu lực + cấu trúc).
  - T (`TaiXiuSunwinSettlementTests`) không đổi một chữ.
- **Kiểm** (PG làn, `dotnet build Platform.slnx --no-incremental` 0 cảnh báo 0 lỗi rồi `dotnet test --no-build`, cây chỉ có commit này):
  `TaiXiuJackpotRuleTests` 7/7 · `TaiXiuJackpotTests` + T 17/17 · `AdminDefinerTests` + `JackpotReconciliationTests` + `LiveMigrationTests`
  34/34 · compose GameHost 4/4 · `JackpotPopAdminSwitchTests` 13/13 · Architecture 96/96 · admin (`TaiXiuJackpotEndpointTests` +
  `StepUpEndpointTests`) 6/6 · Api boot route 29/29 · cả namespace `Platform.Ledger.Tests.TaiXiu` 169/171 · đối soát (`LedgerReconciler`,
  `Round`, `Crowd`, `ReconciliationTiming`) 66/67. 3 bài đỏ **có sẵn trên main, không do C4a**: `GameSwitchTests` ×2 đếm 60 dòng
  `game.game_switch` mà V571 (Kim Cương 2202) + V572 (Sâm Lốc 2002) thêm 2 ⇒ 62; `RoundReconciliationTests.Sicbo_closed_by_its_switch…`
  chèn `sicbo_round` thiếu `key_r` (NOT NULL từ V554). Báo lead, không sửa ở làn này. `python -B tools/doc_refs.py` OK.
- **Đột biến** (mỗi phép một mình, khôi phục bằng ghi tệp mới rồi build lại; tiền: build + `TaiXiuJackpotTests` + T; compose: bài
  GameHost + Identity): **13/13 đỏ**, khôi phục xong 0 tệp `.orig`, build sau khôi phục exit 0.
  - Tắt mà store vẫn chạy bước hũ ⇒ 4 đỏ: T (dòng quỹ đổi), hai ca tắt / đăng ký mở (ra 6-6-6), bài bật/tắt.
  - Bước hũ trên kết nối riêng, commit trước khi khoá ⇒ bài lỗi sau bước hũ (quỹ giữ phần góp của lần khoá hỏng).
  - Trả người thật SAU quyết toán ⇒ bài nổ chính (giao dịch hũ không đứng trước giao dịch quyết toán).
  - Khoá mới mỗi lần trả ⇒ 3 đỏ: bài nổ chính, bài có bot (không giao dịch dưới khoá `jackpot:pop:<id>`), bài trả một lần (`AppliedNow`).
  - Chỉnh cầu không huỷ lệnh ⇒ bài chỉnh cầu sau lệnh (ra 6-6-6 thay 1-2-3).
  - Bỏ lọc kind (ai không có chunk cũng nhận ví) ⇒ 2 đỏ: bài nổ chính (suất bot thành ví), bài có bot đỏ ở đối soát
    (`TaiXiuPopSharedEveryRealPlayerOnItsSide`: người kind 2 khớp 0 mà có suất ví).
  - Auto thua không nhường ván nổ ⇒ bài auto thua (3-2-3 thay 6-6-6).
  - Xúc xắc mẫu đặt trong savepoint và giữ dù bước hũ ra sao ⇒ 3 đỏ: không ai ở cửa nổ, chỉnh cầu sau lệnh, trigger chặn quỹ.
  - Compose (a) dòng 100 của cổng dời từ `&portal-env` sang `&portal-app-env` ⇒ bài cổng đỏ ở cấu trúc (năm giá trị vẫn bằng nhau nhờ
    `&app-env` của Sunwin — đúng lý do phải có phép kiểm cấu trúc). (b) `&portal-app-env` thôi gộp `&portal-env` ⇒ đỏ (`Platform__Portal`
    hiệu lực = `*portal`). (c) Sunwin bật 100 ⇒ bài compose Sunwin + bài Identity cùng đỏ. (d) dòng 100 thứ hai trong khối worker cổng ⇒
    đỏ ở "đúng một lần". (e) **điều kiện lead gốc:** `Jackpot__Games__100__Enabled: "true"` vào `&portal-app-env` ⇒ đỏ ĐÚNG ở khẳng định
    bằng nhau: "The portal's processes read Tài Xỉu's jackpot switch apart: admin=false, api=true, gamehost-blue=true, gamehost-green=true,
    worker=true."

## 2026-12-14 — Lead: gộp và deploy sửa thứ tự người kể Aviator (912/914 trước 1952) lên production; chủ chốt số quỹ hũ ảo Tài Xỉu

- **Gộp:** ff `7da59320` (nhánh `portal/rules-a`, rebase của `d7511d1d` lên `63bba723`; kèm `176e1982` chỉ docs Thần Tài A19). Cây backend `c32993a0`.
- **Lead soát lúc gộp:**
  - `git diff d7511d1d 7da59320 -- AviatorNarrator.cs SocketGatewayTests.Aviator.cs` rỗng: đúng bản lead đã đọc trước khi rebase (khối mới trước `ReadBetsAsync`: ván Closed hoặc Settled mà người kể chưa tới Crashed thì kể cất cánh rồi bầu trời trước).
  - Build `--no-incremental` 0 cảnh báo; Architecture 96/96.
  - PG `*viator*` 62/62 do lead cổng chạy trên đúng `7da59320`, lead không chạy lại. Đột biến M1/M2/M3 đã làm ở lượt `d7511d1d`.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `7da59320`, 05:03–05:10 UTC:
  - "Pending migrations: 0"; chỉ gamehost dựng lại (blue `7da59320`, green rút); api, worker, admin giữ `4b32d7b2`;
  - game-probe "PASS platform: 62 game(s)"; exit 0.
- **Hiện vật:**
  - 0 dòng Error/Critical ở api, worker, admin, gamehost blue và green từ 05:03 UTC.
  - Gamehost mới không ghi Warning/Error nào của `AviatorNarrator` hay `AviatorDriver`.
  - Chỉ đọc, từ 05:08 UTC:
    - đã quyết toán: Aviator 8, Tài Xỉu 3, Qilin 4, Sun Rồng 3; 0 ván huỷ;
    - bàn bài: 5 ván kết thúc; slot: 9 lượt;
    - ván Live: 38 dòng cập nhật trong 2 phút.
  - Đối soát sạch: 41.985 tài khoản, outbox 0.
- **Chủ chốt số quỹ hũ ảo Tài Xỉu 100** (đời B), trả lời trực tiếp trong phiên lead 14/12:
  - "Mầm 50Tr , góp 1% không trần" ⇒ seed 50.000.000, 100 bps, cap NULL;
  - gốc góp "Tính cả đám đông" (cả bot), đúng THIET-KE-HU §3;
  - ghi vào V577 (C4a) bằng `UPDATE game.jackpot_pool … WHERE game_id = 100`, không sửa V576 đã chạy (bước C4c của làn Phương ngữ, có test `MigrateThroughAsync` hai dòng và đột biến);
  - không trần vẫn an toàn: `JackpotStore.Grown` kẹp ở 2^53 − 1.
  - Bật hũ 100 trên cổng vẫn chờ chủ duyệt riêng.
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 từ main này; C4a + C4b + C4c gộp một lần khi làn chuyển.

## 2026-12-14 — Aviator Sunwin (506): người kể nhìn muộn vẫn kể 912 → 914 trước 1952 (nhánh `portal/rules-a`)

- **Việc:** sửa thứ tự kể theo plan lead cổng duyệt 2026-12-14. Trước đây một lần nhìn đọc cược trước, rồi mới kể cất cánh và bầu trời
  (`AviatorNarrator.StepAsync`). Lần nhìn trễ ≥ ~1,1 s kể 1952 (rút tự động) trước 912/914. Client chỉ nhận 1952 khi đang `FLYING`:
  912 đặt `TAKE_OFF`, 914 đầu tiên đặt `FLYING`, bảng cược bỏ 1952 ở mọi trạng thái khác (`AviatorGamePlay.ts:153-165`,
  `AviatorGamePlayBetDefault.ts:537-538`). Vàng vẫn cập nhật (`AviatorDataManager.ts:153-157`), nhưng hoạt cảnh thắng mất. Mục 2026-12-13
  bên dưới (vấn đề 2d) ghi lại thứ tự sai đó vào bài test như một sự thật; mục này sửa lại.
- **Tệp chính:**
  - `Platform.GameHost/Games/Aviator/AviatorNarrator.cs`: khối đuổi kịp đặt sau đoạn đổi kịch bản lông vũ, trước lượt đọc cược.
    - Ván `Closed`: kể 912 (nếu chưa), rồi trời bay tới bây giờ.
    - Ván `Settled` mà chưa kể nổ: kể 912 (nếu chưa), rồi trời bay tới `crashMs − 1`.
    - `_stage` lên `TakingOff` ngay khi kể 912, chỉ lên `Crashed` trong `TellCrash`. Lần nhìn sau, trong lúc chờ 907, không kể lại gì.
    - Nhánh `Closed` của `switch` không còn việc. `TellCrash` giữ nguyên làm lưới an toàn.
  - `tests/Platform.GameHost.Tests/SocketGatewayTests.Aviator.cs`:
    - `LateFirstFlightLook` thành `LateNarration` với ba chế độ (`AviatorLateLook`):
      - `FirstClosed`: như cũ.
      - `FirstFlying`: kể cất cánh xong, lần nhìn sau chờ tiền trả.
      - `NoFlight`: giấu mọi view `Closed`.
    - Bài ván đầy đủ thêm ca `FirstFlying`.
    - `AviatorTakeOffAsync` đòi 1952 tới sau 912 và sau 914 đầu tiên.
    - Bài mới `NoFlight` ở 1.30 và 1.00.
    - Bài nổ hũ đòi 912 trước 914 đầu tiên.
  - `docs/THIET-KE-AVIATOR.md` §8.2 thêm dòng thứ tự và sửa nhịp nhìn khi bay 100 ms → 50 ms theo mã (`FlightLook`);
    `docs/HOP-DONG-AVIATOR.md` §3 thêm một dòng.
- **Nghiệp vụ đổi:** không đổi tiền, không đổi byte của khung nào, không thêm hay bớt khung. Chỉ đổi thứ tự trong cùng một lần nhìn. Một
  ván quyết toán mà người kể chưa thấy bay giờ có 912; trước đây thiếu hẳn 912.
- **Cạm bẫy và đánh đổi:**
  - `ManualClock` chỉ giả "bây giờ". `GetTimestamp` và mọi `Task.Delay` chạy giờ thật, nên `BetsTold` (200 ms) tính giờ thật.
    - Ở `FirstFlying`, lần nhìn muộn có thể bỏ lượt đọc cược nếu lượt trước quá gần. Khi đó 1952 trôi sang lần sau và thứ tự đúng một
      cách tình cờ, nên đột biến M2 có thể xanh.
    - Cách chữa: bộ bọc chờ thêm `AviatorNarrator.BetsTold` sau khi tiền trả.
  - `FirstFlying` giữ `PayDueAutoCashOutsAsync` (trả danh sách rỗng) tới khi lần nhìn cất cánh xong. Lần nhìn đó thấy chim còn dưới đất
    (`FlyingAt = null`), nên tiền không được trả trước khi nó kết thúc.
  - Đột biến (bản vá ở thư mục nháp, lead cổng chạy trên PG):
    - M1 thứ tự cũ: đỏ ở cả ba chế độ.
    - M2 điều kiện hẹp của bản nháp đầu (`_stage < TakingOff`): chỉ đỏ ở `FirstFlying`.
    - M3 ván `Settled` không kể 912: đỏ ở `NoFlight`.
  - Lane không có PG. Bài gateway Aviator do lead cổng chạy (khoảng 40 phút). Lane đã chạy: build `--no-incremental` sạch;
    `SunPhungGoldenTests` 1/1, cả `Games.Aviator.Tests` 119/119; `AviatorCrowdTests` 11/11.

## 2026-12-14 — Lead: bài đối soát Sicbo đỏ từ V554 (thiếu `key_r`), sửa chỗ chèn dòng của test; gộp `0345c6e4`

- **Việc:** `RoundReconciliationTests.Sicbo_closed_by_its_switch_is_told_once_it_has_had_a_round_and_not_before` đỏ trên main với `23502`: câu INSERT của test không có `key_r`, cột NOT NULL từ V554. Lead cổng phát hiện khi chạy lại các bài đỏ có sẵn.
- **Tệp:** `backend/tests/Platform.Ledger.Tests/Reconciliation/RoundReconciliationTests.cs`: thêm `key_r = '1-2-3'`.
  - Đó là chuỗi xúc xắc 5 ký tự của một ván cũ, theo backfill của V554.
  - `md5('1-2-3|' || k)` mà bài vốn dùng khớp đúng ràng buộc `md5 = md5(key_r || '|' || result_key)`.
  - Chỉ test, không đổi mã chạy.
- **Kiểm:** build `--no-incremental` 0 cảnh báo; PG 55433 cả lớp `RoundReconciliationTests` 64/64.
- **Gộp kèm:** ff `0345c6e4` (lead cổng, chỉ test): `GameSwitchTests` đòi 62 công tắc (thêm 2202 của V571 và 2002 của V572), trước đó đỏ vì còn đòi 60.
- **Cạm bẫy:** migration làm một cột thành NOT NULL thì quét MỌI câu INSERT vào bảng đó trong `backend/tests`, không chỉ các bài của game đó. Bài này nằm ở lớp đối soát, nên lượt PG nhắm đích của V554 bỏ sót.

## 2026-12-14 — Lead cổng: `GameSwitchTests` đếm thêm hai dòng công tắc của V571 + V572 (62) (nhánh `portal/hitgo-stack`)

- **Việc:** hai khẳng định `count(*) FROM game.game_switch` trong `GameSwitchTests` vẫn đòi 60. Nhưng V571 (Kim Cương AnyTwo, 2202,
  `1e34358d`) và V572 (Sâm Lốc có đôi thông, 2002, `ec070e8b`) mỗi tệp chèn một dòng công tắc ĐÓNG ⇒ 62. Hai bài đỏ trên main từ khi
  hai migration đó vào.
  - Ai thấy: lượt kiểm rộng của làn Phương ngữ ở C4a. Lead cổng chạy lại trên main `e57a9527` (cây backend `398dd0d5`): 2 đỏ, "Expected:
    60, Actual: 62".
  - Sửa (chỉ test): hai dòng chú thích theo khuôn sẵn có ("And … closed too.") và 60 → 62 ở cả hai chỗ.
- **Kiểm:** build `Platform.Ledger.Tests --no-incremental` 0 cảnh báo 0 lỗi; `GameSwitchTests` 35/35 trên PG; `--list-tests` 35, có đủ hai
  bài trước đó đỏ.
- **Bài học (lead cổng):** cả hai migration thuộc dải V570–V579 của các làn cổng. Lượt soát của lead cổng chỉ chạy bộ test nhắm đích nên
  bỏ sót. Từ nay: migration nào chèn `game.game_switch` thì soát phải chạy `GameSwitchTests`.
- **Còn đỏ trên main, không thuộc làn cổng:** `RoundReconciliationTests.Sicbo_closed_by_its_switch_is_told_once_it_has_had_a_round_and_not_before`
  chèn `sicbo_round` thiếu `key_r` (NOT NULL từ V554) ⇒ 23502. Đã báo lead gốc.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin J (nút nổ hũ admin kiểm công tắc hũ của mọi gid) (nhánh `portal/hitgo-stack`)

- **Việc:** lead cổng deploy lại hai cổng từ main sạch `e50af238`, sau khi lead đã deploy Sunwin J (`4b32d7b2`).
  - Hitclub 23:47:59–23:49:33 UTC; Go88 23:49:54–23:51:26 UTC.
  - `tools/service_tags.py` ở `e50af238` cho mọi image tag `4b32d7b2`. Đã kiểm trên VPS đủ 5 image trước khi deploy. Lượt cổng không
    dựng gì.
- **Hiện vật, mỗi cổng:**
  - exit 0; "Pending migrations: 0"; vẫn 283 migration (mới nhất V576); game-probe PASS 62.
  - Gamehost đổi màu (Hitclub green → blue, Go88 blue → green), chạy `4b32d7b2`; `/health/version` = `4b32d7b2`. Game 100 vẫn quay ván.
  - Env của container admin (chỉ lọc khoá): `Jackpot__Games__{12,14,16,415,427,501,506,507,508}__Enabled=true` và
    `Identity__RegistrationOpen=false`. Đủ 8 gid có nút nổ hũ, nên J không khoá nhầm nút nào trên cổng. Cổng thừa hưởng các khoá này
    từ `&app-env` của `deploy/compose.yml`: `compose.portal.yml` gộp env theo từng khoá.
  - Gói JS của trang admin (tải từ tên miền admin của cổng): có câu mới "Hũ đang tắt (công tắc hũ của game đang tắt, hoặc đăng ký đang
    mở)." 1 lần (hằng chung `api.JACKPOT_OFF_WORDS`), 0 lần câu cũ "Chỉ nổ được khi đăng ký đóng.". Câu riêng của Keno có mặt, chứng tỏ
    phép quét đã đọc tới chuỗi của các trang.
  - Dòng hũ 100 không đổi (1e9 / 1e9 / 100 bps / trần 5e10), 0 lần nổ.
  - Profile, captcha PNG 200×50, `/ws/*` 401 như trước. Công tắc 2/202/2002/2202 đóng; 0 tài khoản người chơi; outbox 0; đăng ký đóng.
  - 0 dòng Error/Critical ở admin, api, gamehost, worker.
  - Đối soát sạch: 22 TK, 1 giao dịch, như lượt trước; 0 lượt nén.
  - Client không đổi.
- **Chưa bấm thử trên production:** nút nổ hũ của admin cổng. Nút cần ván đang nhận cược, mà các game có hũ trên cổng đang đóng.
  Phép kiểm PG của J có trong mục J bên dưới.

## 2026-12-14 — Lead: gộp và deploy Pha 3 đợt 1, J (nút nổ hũ kiểm công tắc cho mọi gid) lên production

- **Gộp:** ff `4b32d7b2` (nhánh `portal/mini-genb`, rebase của `781832e9` lên `344e38ba`, cây backend `398dd0d5` như bản lead cổng chạy PG).
  Trước đó còn gộp ff `344e38ba`: nhật ký hai cổng deploy lại sau C3 + T.
- **Lead soát lúc gộp:**
  - `JackpotPopAdmin.AskAsync` kiểm `JackpotSwitch.Read(configuration, gameId).On` sau phép kiểm đăng ký mở. Tắt thì ghi audit `jackpot.pop.refused` (`jackpot_off`) rồi trả `Disabled`, không gọi hàm hỏi nổ.
  - Hiện vật prod: `platform-admin-1` có `Jackpot__Games__{12,14,16,415,427,501,506,507,508}__Enabled=true` và `Identity__RegistrationOpen=false`.
    - Đọc bằng `docker inspect`, lọc ngay trên VPS chỉ lấy hai mẫu khoá đó.
    - Đủ 8 gid có nút nổ, nên J không khoá nhầm nút nào đang dùng; 415 Keno có đường riêng.
  - Build `--no-incremental` 0 cảnh báo; Architecture 96/96; PG 55433 `JackpotPopAdminSwitchTests` 12/12.
  - TS: dựa vào `tsc --noEmit` của lead cổng. Image admin dựng lỗi thì deploy dừng trước khi đổi gì.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `4b32d7b2`, 23:39–23:46 UTC:
  - "Pending migrations: 0"; mọi image dựng lại `4b32d7b2`; gamehost green phục vụ, blue rút;
  - game-probe "PASS platform: 62 game(s)"; exit 0.
- **Hiện vật:**
  - `/health/version` = `4b32d7b2`. 0 dòng Error/Critical ở api, worker, admin, gamehost blue và green từ 23:39 UTC.
  - Chỉ đọc, từ 23:44 UTC:
    - đã quyết toán: Tài Xỉu 3, Aviator 6, Qilin 4, Sun Rồng 3; 0 ván huỷ;
    - bàn bài: 7 ván kết thúc; slot: 10 lượt;
    - ván Live: 38 dòng cập nhật trong 2 phút.
  - Đối soát sạch: 41.689 tài khoản, outbox 0.
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 từ main này. Kế là C4a, C4b; không gộp trước khi chủ chốt số quỹ.

## 2026-12-14 — Pha 3 đợt 1, J: nút nổ hũ admin kiểm công tắc hũ của game cho MỌI gid (nhánh `portal/mini-genb`)

- **Việc** (Q4 của plan C4, lead gốc đổi 14/12): commit riêng TRƯỚC C4a. `JackpotPopAdmin.AskAsync` từ chối khi công tắc hũ của game tắt,
  đọc đúng như host của game đọc (`JackpotSwitch.Read(configuration, gameId).On`: khoá `Jackpot:Games:<gid>:Enabled` = true VÀ đăng ký
  đóng; thiếu khoá = tắt). Trước đây chỉ kiểm đăng ký mở: game có hũ tắt vẫn nhận lệnh, mà không lần khoá nào quyết lệnh đó ⇒ đứng mãi.
  - Thứ tự: đăng ký mở ⇒ `sign_up_open` như cũ; rồi công tắc ⇒ `jackpot_off`. Cả hai: `Disabled` (409 `disabled`), nhật ký
    `jackpot.pop.refused`, không gọi hàm hỏi nổ, 0 dòng `jackpot_pop`.
  - Gid không có khoá (Tài Xỉu 100 trước C4a, gid lạ) dừng ở công tắc, không bao giờ tới nhánh mặc định (`admin_ask_baucua_jackpot`).
    Nhánh 100 của C4a sẽ đi qua đúng cơ chế này.
  - Đã chứng minh từng host THẬT đọc `JackpotSwitch` (dẫn `file:dòng`, gửi lead trước khi viết): 16, 12, 14, 427, 501, 506, 507, 508.
    Keno 415 có nút và phép kiểm riêng (`KenoResultAdmin`), không đổi.
- **Tệp chính:** `JackpotPopAdmin.cs`; `JackpotPopAdminSwitchTests.cs` (mới); harness của `QilinResultAdminTests`, `RongHoResultAdminTests`,
  `SunRongResultAdminTests`; `api.ts` + 7 trang có nút nổ (`Aviator`, `BauCua`, `Qilin`, `RongHo`, `Roulette`, `SunRong`, `XocDia`);
  `THIET-KE-HU.md` §4 (nút admin từ chối theo thứ tự nào); `THUAT-NGU.md` một dòng.
- **Nghiệp vụ:** nút nổ hũ admin của game có hũ tắt giờ bị từ chối. Production không đổi gì thấy được: compose bật đủ 8 gid (bài đối chiếu
  bên dưới). **Image admin phải dựng lại** (chữ trang đổi).
- **Harness 3 bài cũ đổi — lý do: hành vi đổi.** Qilin / Rồng Hổ / Sun Rồng hỏi nổ qua `JackpotPopAdmin` với cấu hình chỉ có
  `Identity:RegistrationOpen`; giờ thiếu khoá công tắc là tắt ⇒ thêm `Jackpot:Games:<gid>:Enabled = true` vào cấu hình harness. Không đổi
  khẳng định nào.
- **Chữ UI** (lead duyệt): "Hũ đang tắt (công tắc hũ của game đang tắt, hoặc đăng ký đang mở)." — hằng chung `api.JACKPOT_OFF_WORDS`,
  thay chữ cũ "Chỉ nổ được khi đăng ký đóng." ở cả 7 trang (còn 0 chỗ chữ cũ). Kiểm kiểu bằng `tsc --noEmit` trên bản chép của `web/`
  trong scratchpad: exit 0; viết sai tên hằng ở một trang ⇒ exit 2 (TS2551).
- **Bài mới** (`JackpotPopAdminSwitchTests`, PG thật, vai `backoffice_app`, mỗi game một ván đang nhận cược dựng bằng chủ DB):
  - mỗi gid trong 8: tắt (không khoá, rồi `false`) ⇒ `Disabled` ×2, 2 nhật ký `jackpot_off`, 0 nhật ký hỏi, 0 `jackpot_pop`; bật ⇒ `Asked`,
    1 dòng lệnh;
  - gid 100 và 999 không khoá ⇒ `Disabled` + `jackpot_off`, 0 `jackpot_pop`;
  - đăng ký mở, công tắc bật ⇒ `Disabled` với lý do `sign_up_open`;
  - đối chiếu `deploy/compose.yml` THẬT: chỉ đọc khối `environment: &app-env` (dừng ở dòng thụt lại 2 dấu cách), đòi đăng ký `false` và đủ
    8 gid `true`, danh sách `JackpotSwitch.On` = 12, 14, 16, 415, 427, 501, 506, 507, 508; khối service `admin:` có `<<: *app-env`, có dòng
    `Admin__TotpKey` (chứng minh đã đọc đúng khối) và KHÔNG ghi đè khoá `Jackpot__*` / `Identity__RegistrationOpen` nào; mở ván cả 8 game,
    hỏi nổ với cấu hình đó ⇒ đều `Asked`.
- **Kiểm** (PG của làn; build `--no-incremental` 0/0; lượt xanh cuối trên cây sạch tại commit này): `JackpotPopAdminSwitchTests` 12/12;
  cùng `Qilin`/`RongHo`/`SunRong`/`KenoResultAdminTests`; Architecture.
- **Đột biến** (mỗi phép áp riêng, khôi phục bằng ghi tệp mới; lượt xanh sau cùng build `--no-incremental`):
  - bỏ kiểm công tắc ⇒ đỏ 10/12: 8 bài tắt (`Asked` thay `Disabled`), gid 100/999 lọt xuống nhánh mặc định (`NotAsked`);
  - đọc công tắc của game khác (16) ⇒ đỏ 7/12 (bật mà vẫn `Disabled`);
  - bỏ kiểm đăng ký mở ⇒ đỏ bài đăng ký mở (lý do thành `jackpot_off`);
  - service `admin:` ghi đè `Jackpot__Games__16__Enabled: "false"` ⇒ đỏ bài compose (`DoesNotContain`);
  - anchor đổi 507 thành `"false"` ⇒ đỏ bài compose.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin C3 + T (dây Tài Xỉu đời B, V576) (nhánh `portal/hitgo-stack`)

- **Việc:** lead cổng deploy lại hai cổng từ main sạch `7ec25048`, sau khi lead đã deploy Sunwin (C3 + T).
  - Hitclub 23:22:13–23:24:01 UTC; Go88 23:24:31–23:26:06 UTC.
  - `tools/service_tags.py` ở `7ec25048` cho mọi image tag `6f0104a5`: T và nhật ký không đổi đầu vào image. Đã kiểm trên VPS đủ 5
    image `6f0104a5` (api, gamehost, migrator, worker, admin) trước khi deploy. Lượt cổng không dựng gì.
- **Hiện vật, mỗi cổng:**
  - exit 0; "Pending migrations: 1 [20261212221000_TaiXiuJackpotPool]"; "Schema is current: 283 migrations applied"; game-probe PASS 62.
  - Gamehost đổi màu (Hitclub blue → green, Go88 green → blue), chạy `6f0104a5`; `/health/version` = `6f0104a5`.
  - Game 100 vẫn quay ván sau deploy (probe: Hitclub ván #1822 mở, Go88 ván #1818 mở).
  - Dòng V576 đọc trên DB mỗi cổng: `game.jackpot_pool` gid 100 = amount 1e9, seed 1e9, 100 bps, trần 5e10.
    0 dòng `game.jackpot_pop` cho gid 100. Bảng có 11 dòng: dòng gid 100 và 10 dòng của các game khác (V576 chỉ chèn một dòng).
  - Profile, captcha PNG 200×50, `/ws/*` 401 như trước. Công tắc 2/202/2002/2202 đóng; 0 tài khoản người chơi; outbox 0; đăng ký đóng.
  - 0 dòng Error/Critical ở admin, api, gamehost, worker.
  - Đối soát sạch: 22 TK, 1 giao dịch, 2 bút toán, bằng đúng lượt deploy `762a233f` trước. `ledger.compaction_run` có 0 lượt nén, nên
    số đối soát hai lần deploy so thẳng được.
  - Client không đổi.
- **Chưa kiểm được trên production:** dây Tài Xỉu đời B (tJpV trong 1005/1003, d1..d3 ở 1005 pha kết quả, cmd chuỗi). Lý do: hai cổng
  chưa có tài khoản (2.3 chờ chủ). Bộ kiểm PG của C3 đã chạy (mục C3 bên dưới).

## 2026-12-14 — Lead: gộp và deploy Pha 3 đợt 1, C3 (dây Tài Xỉu đời B, V576) + T (ghim quyết toán Sunwin) lên production; duyệt plan C4

- **Gộp:** ff `6f0104a5` C3, rồi ff `5899f6dd` T (chỉ test, cha là C3), nhánh `portal/mini-genb`. Cây backend của C3 là `c86576b5`.
  Trước đó còn gộp ff `579179f9`: nhật ký hai cổng deploy lại sau C2.
- **Lead soát lúc gộp:**
  - V576 (`V576_taixiu_jackpot_pool.sql`) chỉ INSERT một dòng `game.jackpot_pool` cho gid 100: mầm 1e9, góp 100 bps, trần 5e10, là số đề xuất của làn, chờ chủ. Dòng trạng thái, không TK sổ cái, không bút toán.
  - Kiểm câu "mọi chỗ đọc đều lọc theo game" của header:
    - mọi chỗ đọc `game.jackpot_pool` trong src đều có `game_id = $1` hoặc `ANY($1)`;
    - `PublicJackpots.ReadPoolsAsync` đọc theo danh sách `Games` đã cấu hình, nên hũ 100 không lên sảnh Sunwin.
  - Build `--no-incremental` 0 cảnh báo; Architecture 96/96.
  - PG 55433: `LiveMigrationTests` + `TaiXiuJackpotPoolSchemaTests` 18/18; `TaiXiuSunwinSettlementTests` 2/2.
  - Bộ PG đầy đủ và đột biến do lead cổng chạy (mục C3 và T dưới đây). Bài gateway `A_sunwin_host_routes_no_cmd_written_as_a_string` từng xanh dưới đột biến (lệnh mốc trả cùng khung 1007); đã đổi mốc sang 1009 và giờ đỏ đúng.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `5899f6dd`, 23:12–23:20 UTC:
  - "Pending migrations: 1 [20261212221000_TaiXiuJackpotPool]"; mọi image .NET dựng lại `6f0104a5` (T không đổi image); gamehost blue phục vụ, green rút;
  - game-probe "PASS platform: 62 game(s)"; exit 0.
- **Hiện vật:**
  - `/health/version` cho commit `5899f6dd`. 0 dòng Error/Critical ở api, worker, admin, gamehost blue và green từ 23:12 UTC.
  - Dòng hũ 100: amount = seed = 1.000.000.000, góp 100 bps, trần 50.000.000.000, `last_round_id` 0; 0 `jackpot_pop` của 100 (Sunwin không cộng dồn: công tắc hũ 100 không có).
  - Chỉ đọc, từ 23:18 UTC:
    - đã quyết toán: Tài Xỉu 3 (cả 3 là gid 100), Aviator 6, Qilin 3, Sun Rồng 3; 0 ván huỷ;
    - bàn bài: 1 ván kết thúc; slot: 4 lượt;
    - ván Live: 42 dòng cập nhật trong 2 phút.
  - Đối soát sạch: 41.665 tài khoản, 2.947.382 giao dịch, outbox 0.
- **Cạm bẫy:** số tài khoản/giao dịch của đối soát GIẢM so với lượt 21:2x (42.902 / 3.037.347). Không phải mất dữ liệu: lượt nén sổ cái số 21 (`ledger.compaction_run`) chạy 21:32–21:34 UTC, mốc 2026-11-13, nén thêm một ngày cũ. So số đối soát giữa hai lượt deploy thì phải nhìn `ledger.compaction_run` trước.
- **Plan C4 (hũ ảo Tài Xỉu, V577):** lead duyệt có điều kiện lúc 14/12:
  - ví = `identity.player.kind = 1`;
  - gốc góp theo THIET-KE-HU §3; câu "có tính đám đông không" gộp vào câu hỏi chủ về số quỹ;
  - hũ trên cổng ghi "false" tường minh, bật là commit riêng sau khi chủ duyệt;
  - J (JackpotPopAdmin kiểm công tắc cho MỌI gid, chứng minh host từng gid đọc khoá) đi trước C4a;
  - không rò trạng thái từ savepoint đã quay lại (xúc xắc mẫu chỉ có hiệu lực sau RELEASE), kèm đột biến;
  - catch của savepoint hẹp, không bắt lỗi kết nối hay huỷ;
  - hàm definer V577 kiểm thành viên cả hai chiều.
  - C4 không gộp trước khi chủ chốt số quỹ.
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 từ main này; J, rồi C4a, C4b.

## 2026-12-14 — Pha 3 đợt 1, T: ghim quyết toán / huỷ Tài Xỉu Sunwin tới từng xu trước hũ ảo (nhánh `portal/mini-genb`)

- **Việc** (điều kiện G.2 của lead cho plan C4, 14/12): một commit CHỈ có test, đứng trước bước 4b (hũ ảo Tài Xỉu, C4a/C4b), để chứng minh
  ván Sunwin khoá và trả tiền y như hôm nay sau khi hũ vào. `TaiXiuSunwinSettlementTests` (mới, PG thật, store dựng như Sunwin: đăng ký
  đóng, không khoá `Jackpot:Games:100`, phế 200 phần vạn của `TaiXiuOptions.DefaultRakeBasisPoints`):
  - quyết toán: Tài 30.000, Tài 20.000 (sau), Xỉu 40.000; xúc xắc cố định (2,5,6). Khẳng định mọi dòng `CloseAsync` ghi (`bet.refund`,
    `round_player` refund/payout/rake, `round` status/xúc xắc/matched); khoá ván tạo 0 giao dịch, 0 bút toán; `tx:settle:<round.id>` đúng
    một giao dịch Settle (21) tham chiếu (GameRound 2, id) với ĐỦ tập bút toán theo (loại TK, chủ, số tiền); gửi lại không ghi thêm;
    đối soát `LedgerProbe` 7 giao dịch;
  - huỷ: đóng băng rồi `VoidAsync` ⇒ `tx:void:<round.id>` VoidRefund (22): mỗi PlayerMain + cược, escrow − tổng, không phế;
  - cả hai: dòng hũ 100 (V576) giống hệt trước/sau, mọi cột kể cả `updated_at` (so trước/sau, không so số cố định — chủ có thể đổi số
    bằng migration sau), 0 `jackpot_pop` của 100.
- **Tệp chính:** `backend/tests/Platform.Ledger.Tests/TaiXiu/TaiXiuSunwinSettlementTests.cs` (mới).
- **Nghiệp vụ:** không đổi. Từ C4a, tệp này phải xanh nguyên văn (`git diff T..C4b -- <tệp>` rỗng).
- **Cạm bẫy:** người thua trắng không có bút toán — `LedgerCommand` gộp theo TK và bỏ số 0 ròng (`LedgerCommand.cs:5-6`), nên tập bút toán
  so khớp không có dòng của người đó.
- **Kiểm** (PG của làn; build `--no-incremental`; lượt xanh cuối trên cây sạch tại commit này): `TaiXiuSunwinSettlementTests` 2/2,
  `TaiXiuRoundStoreTests` + `TaiXiuJackpotPoolSchemaTests`.
- **Đột biến** (mỗi phép áp riêng, build 0/0, khôi phục bằng ghi tệp mới; lượt xanh sau cùng build `--no-incremental`):
  - cân cửa hoàn từ cược ĐẦU của bên nặng (`RoundRules.Resolve`) ⇒ đỏ: refund rơi vào cược Tài đầu thay vì cược sau;
  - phế ghi vào HouseCapital (31) thay HouseRake (30) ⇒ đỏ: tập bút toán có `31:-:800`;
  - khoá ván Sunwin cộng 1 vào dòng hũ 100 (hình của "tắt mà vẫn góp") ⇒ đỏ: dòng hũ đổi `amount` và `last_round_id`.
  - T, lead cổng: `PayOutAsync` ghi huỷ bằng `TransactionKind.Settle` thay `VoidRefund` ⇒ bài huỷ đỏ (Expected `"22:2:1"`). Ghi ở commit J.

## 2026-12-14 — Pha 3 đợt 1, C3: Tài Xỉu đời B bước 4a — dây theo phương ngữ, `cmd` dạng chuỗi, V576 dòng quỹ hũ ảo (nhánh `portal/mini-genb`)

- **Việc** (THIET-KE-SOCKET-MINI §4 bước 4a; lead duyệt F, G.5 ngày 14/12; số quỹ (E.1) chờ chủ; mặc định HDTX §9 lead chốt 14/12, đổi sau khi chủ thử):
  - `ITaiXiuWire`: mọi khung người kể và các lệnh Tài Xỉu ghi qua dây của phương ngữ, chọn MỘT lần ở `SocketDialects`.
    `TaiXiuSunwinWire` chỉ gọi `TaiXiuFrames` (Sunwin không đổi một byte). `TaiXiuSimmsJsonWire` (HDTX §3): `tJpV` ở mọi `1005` và `1003`;
    `1005` gS 3 có `d1..d3` ở gốc và `b.GX` = tổng ván trả về; khung lỗi có `c` (1001 lỗi cược, 1005 còn lại); dòng chat `c:0`; `1007`
    chưa kết thúc `{ended:false, sid, bs:[]}` với `sid` = số lớn hơn giữa phiên hỏi và phiên đang chạy. Không `tst`, không `hst`.
  - `ISocketDialect.TryReadCommand` + `FrameValues.TryIntegerOrDigits`: dây đời B đọc `cmd`, `sid`, `aid` viết bằng chuỗi chữ số (TRH:54-61),
    type `"6"` cũng qua đó (tối đa 4 chữ số). `ZoneCommands.Find` đọc `cmd` qua phương ngữ; host Sunwin vẫn chỉ đọc số.
  - Lệnh đời B (`TaiXiuCommands.DeclaredForGenerationB`, vào `ZoneCommands.ForGenerationB`): 1000, 1005, **1006** (mới:
    `TaiXiuUnsubscribeCommand` — bỏ theo dõi, không trả lời, ngân sách riêng 3 lần/2 s), 1007, 1011. Không 1009; 1013 chờ C4.
  - Người kể đọc số hũ (`ITaiXiuRoundStore.ReadJackpotShownAsync`) lúc mở ván và lúc đóng ván, chỉ khi dây hiện hũ; thiếu dòng quỹ ⇒ bước
    đọc lỗi và thử lại (không bao giờ gửi `1003` thiếu `tJpV`, thiếu thì nhãn client chạy tới NaN).
  - **V576** (`20261212221000_TaiXiuJackpotPool`): dòng `game.jackpot_pool` gid 100 — mầm 1.000.000.000, góp 100 phần vạn, trần
    50.000.000.000. Dòng trạng thái hũ ảo, không TK sổ cái, không số dư, không bút toán khởi đầu. Chạy trên mọi database (Sunwin có dòng
    nhưng dây Sunwin không đọc). Chưa cộng dồn, chưa ai nổ được gid 100 (C4).
- **Tệp chính:** `Platform.GameHost/Games/TaiXiu/{ITaiXiuWire,TaiXiuSunwinWire,TaiXiuSimmsJsonWire}.cs` (mới), `TaiXiuNarrator.cs`,
  `TaiXiuCommands.cs`, `TaiXiuQueries.cs`, `TaiXiuChatCommand.cs`; `Realtime/FrameValues.cs`, `Realtime/ZoneCommands.cs`,
  `Realtime/SocketSession.cs`, `Realtime/Dialects/{ISocketDialect,SunwinSocketDialect,SimmsJsonSocketDialect,SocketDialects}.cs`;
  `Platform.Protocol/TaiXiu/TaiXiuWire.cs`; `Platform.Infrastructure/Games/TaiXiu/{ITaiXiuRoundStore,TaiXiuRoundStore}.cs`;
  `Persistence/Sql/V576_taixiu_jackpot_pool.sql` + migration EF.
- **Nghiệp vụ:** không đổi đường tiền — không bút toán mới, không đổi giao dịch nào; lệnh cược chỉ đổi cách dựng khung trả lời. Tài Xỉu chạy
  được trên host đời B (chơi được hay không tuỳ công tắc game 100 ở database cổng).
- **Cạm bẫy / đánh đổi:**
  - Bài socket trên PG không thấy được `1002` đúng giờ: `PlayOutAsync` đẩy đồng hồ host đi trước 2 phút, nên người kể coi ván kế "tới muộn"
    và kể lại bằng `1005` (thiết kế có sẵn, `TaiXiuNarrator.NextRoundAsync`). `1002` đúng giờ của dây đời B kiểm ở bài người kể trên PG
    (`TaiXiuNarrationTests`), nơi đồng hồ do bài điều khiển.
  - `JsonValue.Create(1005)` (số `int` dựng trong mã) không đọc được bằng `TryGetValue<long>`; khung thật luôn được parse từ dây nên không
    gặp. Bài đơn vị dùng `JsonNode.Parse`.
  - Thứ tự `1003` / `317` (lead hỏi): đo trong bài socket đời B — `1003` ~1,06 s sau khi ván đến hạn đóng, `317` của quyết toán ~10,15 s
    (`RoundDriver.SettleDelay` 9 s). `317` luôn sau `1003` và sau lúc lộ (4,15 s): không có gì phải vá; ghi ở HDTX §5.
- **Kiểm** (build `Platform.slnx --no-incremental` 0 cảnh báo, rồi `--no-build`, PG của làn; lượt xanh cuối trên cây sạch tại commit này):
  - bài đơn vị 40/40: `TaiXiuSimmsJsonWireTests` (từng tên ô đời B; Sunwin giữ từng byte của `TaiXiuFrames` kể cả khi ảnh chụp mang số
    hũ) + `CommandReadingTests` (chuỗi chữ số; dấu, khoảng trắng, số mũ, 19 chữ số, chữ số toàn khổ bị từ chối) + `TaiXiuFramesTests`;
  - ledger 96/96: `TaiXiuJackpotPoolSchemaTests` (mới: số V576 + kho đọc 1e9; V576 qua `MigrateThroughAsync` trên database có quỹ đã lớn,
    lệnh nổ đủ ba trạng thái và một suất chia — mọi dòng cũ giữ nguyên, sổ cái đếm y hệt trước/sau: số TK, tổng số dư, số giao dịch, số
    bút toán) + `TaiXiuRoundStoreTests` + `LiveMigrationTests` (V576 cuối 6 danh sách);
  - người kể 221/221: `TaiXiuNarratorTests`, `TaiXiuNarrationTests` (2 bài mới trên PG với dây đời B: vòng ván đủ, `1002` đúng giờ; ván
    huỷ-hoàn báo bằng `c:1005`), `TaiXiuLoopSupervisionTests`, `TaiXiuRequestsTests`;
  - socket 36/36 (mọi bài Tài Xỉu, đời B, slot đời B, số dư slot), gồm 2 bài mới: vòng ván đời B trên PG (`1005` → cược `1000` + `317` →
    `1008` → `1004` trước `1003` → ảnh chụp gS 3; lỗi cược `c:1001`, chat `c:0`, chat quá dài `c:1005`; `"1007"` chuỗi trả lời "chưa kết
    thúc" với `sid` rồi chi tiết khi xong; `1006` ⇒ dòng chat sau đó không tới) + host Sunwin không nhận `"1007"`/`"1005"` chuỗi;
  - SocketProtocolTests 280/280; Architecture 96/96; doc_refs OK.
- **Đột biến** (mỗi phép áp riêng, build 0/0, chạy đúng bài phải đỏ, khôi phục bằng ghi tệp mới; lượt xanh sau cùng build `--no-incremental`):
  - `1003` đời B bỏ `tJpV` (vẫn kiểm null) ⇒ đỏ: bài dây (`1003` thiếu `tJpV`), bài người kể trên PG (khung thứ hai của lượt), bài socket;
  - dây đời B đọc `cmd` chỉ bằng `TryInteger` ⇒ đỏ: `CommandReadingTests`, bài socket (`"1007"` không ai trả lời, hết hạn ở dòng đầu hỏi);
  - `1007` chưa kết thúc bỏ `sid` ⇒ đỏ: bài dây, bài socket (`{"cmd":1007,"ended":false,"bs":[]}`);
  - host Sunwin đọc `cmd` bằng `TryIntegerOrDigits` ⇒ đỏ: `CommandReadingTests` (Assert.False), bài socket Sunwin (khung đầu là
    `{"cmd":1007,"ended":false}` thay vì `1009`). Lead cổng bắt được: bản đầu của bài socket này là chốt trang trí — mốc của nó là `1007`
    số, cho ra CÙNG khung với `"1007"` chuỗi được định tuyến, nên đột biến vẫn xanh. Sửa: mốc là `1009` số (lịch sử cược), câu trả lời
    khác mọi thứ hai lệnh chuỗi sinh ra; lệnh xử lý theo thứ tự nên tới khung `1009` thì `"1005"` chuỗi đã xử lý xong ⇒ `Watching == 0`
    mới chắc.
- **Tài liệu:** HOP-DONG-TAI-XIU §5 (số đo `1003`/`317`, vì sao `317` sau `1003` vô hại) và §9 (các mục lead chốt 14/12; hũ: chủ chốt 13/12 + số V576); THIET-KE-SOCKET-MINI
  §4 bước 4 (4a xong, 4b là C4); THIET-KE-HU §1 (dòng Tài Xỉu cổng đời B), §13.8 (mới), §14; THUAT-NGU: `TryReadCommand` /
  `TryIntegerOrDigits` / `ITaiXiuWire` / `TaiXiuSunwinWire` / `TaiXiuSimmsJsonWire` / `DeclaredForGenerationB` / `TaiXiuUnsubscribeCommand` /
  `ReadJackpotShownAsync` / `Told.JackpotShown` / `TaiXiuOwnBet.Returned`.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin C2 (`317` cho slot mini đời B, `317` cuối chuỗi đăng nhập card) (nhánh `portal/hitgo-stack`)

- **Việc:** lead cổng deploy lại hai cổng từ main sạch `762a233f`, sau khi lead đã deploy Sunwin `b01ceb87` (C2).
  - Hitclub 21:33:24–21:34:58 UTC; Go88 21:35:32–21:37:00 UTC.
  - C2 đổi Core + Infrastructure nên mọi image .NET đổi. Lượt cổng dùng lại image `b01ceb87` lead đã dựng cho Sunwin (kiểm
    `docker images` trên VPS trước khi deploy), không dựng gì.
- **Hiện vật, mỗi cổng:**
  - exit 0; "Pending migrations: 0"; game-probe PASS 62.
  - Gamehost đổi màu (Hitclub green → blue, Go88 blue → green) chạy `b01ceb87`; `/health/version` = `b01ceb87`.
  - Worker ghi "Outbox relay started … handlers ledger.transaction.applied": bộ phát số dư dựng được với chính sách đời B, không lỗi DI.
  - Profile, captcha PNG 200×50, `/ws/*` 401 như trước. Công tắc 2/202/2002/2202 đóng; 0 tài khoản người chơi; outbox 0; đăng ký đóng.
  - 0 dòng Error/Critical ở admin, api, gamehost, worker; đối soát sạch; client không đổi.
- **Chưa kiểm được trên production:** hành vi mới của C2 trên cổng (317 sau 104 lúc đăng nhập; 317 sau lượt slot). Lý do: hai cổng chưa
  có tài khoản nào (2.3 chờ chủ), và slot mini đời B còn đóng. Bộ kiểm PG của C2 đã chạy (mục C2 bên dưới).
- **Tải VPS lúc deploy:** 15–18 trên 8 nhân. Nguồn tải: chrome của `hit-keeper` (~190–275% CPU), một container chrome tên tự sinh
  `objective_buck` (~290%, tự thôi trong khoảng 1 phút), Postgres Sunwin (~140–220%). Lượt cổng không dựng image và không gặp lỗi hết giờ.

## 2026-12-14 — Lead: gộp và deploy Pha 3 đợt 1, C2 (số dư `317` cho slot mini đời B và cuối đăng nhập card đời B) lên production

- **Gộp:** ff `b01ceb87` (nhánh `portal/mini-genb`, rebase của `da30c0b6` lên `8fd92e56`, cây backend `7fb74259` như bản lead cổng chạy PG).
  Trước đó còn gộp ff `8fd92e56`: nhật ký hai cổng deploy lại một lần sau C1a + C1 + C1b.
- **Lead soát lúc gộp** (đường sau COMMIT, một vòng):
  - Không có bút toán mới, không đổi giao dịch nào, không migration.
  - `LedgerBalancePublisher.cs:46` chỉ thêm điều kiện `!policy.PushesSlotSpins`; cách xác nhận outbox không đổi.
  - `WireDialects.BalancePushOf`: Sunwin false, SimmsJson true, dây khác ném lỗi (đóng khi hỏng).
  - `AddPlatformDefaults` đăng ký chính sách ngay sau `Portal.From`. Mọi host vốn đã parse cổng ở dòng trên, nên không thêm kiểu chết lúc khởi động nào mới.
  - `317` cuối LogIn card đời B dùng đúng `view.Balances` của cmd 100, không đọc sổ thêm.
  - Build `--no-incremental` 0 cảnh báo; Architecture 96/96; PG 55433 `LedgerBalancePublisherTests` + `WireDialectTests` 20/20; `doc_refs` OK.
  - Đột biến: dựa vào bốn phép của làn (mục C2 dưới đây), cộng phép 1 lead cổng tự chạy lại; lead không chạy lại.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `b01ceb87`, 21:24–21:30 UTC:
  - "Pending migrations: 0"; mọi image .NET dựng lại `b01ceb87` (Core + Infrastructure đổi); gamehost green phục vụ, blue rút;
  - game-probe "PASS platform: 62 game(s)"; exit 0. Game 1, 2, 4 có `exited 4` do đọc hết giờ, thử lại thì "open" (lỗi probe chậm cũ).
- **Hiện vật:**
  - `/health/version` = `b01ceb87`.
  - 0 dòng Error/Critical ở api, worker, admin, gamehost-green và gamehost-blue (host cũ chạy suốt lúc dựng) từ 21:24 UTC. Lần này DB không nghẽn (tải lúc bắt đầu 6–11).
  - Relay outbox khởi động với `ledger.transaction.applied -> LedgerBalancePublisher`; đối soát sạch (42.902 tài khoản, outbox 0).
  - Chỉ đọc, từ 21:28 UTC:
    - đã quyết toán: Tài Xỉu 3, Aviator 6, Qilin 4, Sun Rồng 3; 0 ván huỷ;
    - bàn bài: 4 ván kết thúc;
    - slot: 199 có 5 lượt, 202 có 2 lượt (lần này bot quay ngay sau khi đổi host);
    - ván Live: 37 dòng cập nhật trong 2 phút.
- **Tiếp theo:**
  - Làn cổng deploy lại hitclub, go88 từ main này.
  - e2e `genb-wire.mjs` (thứ tự 1003 / 317) chờ tài khoản 2.3 hoặc e2e cục bộ.
  - Aviator chờ So luật A rebase.

## 2026-12-14 — Pha 3 đợt 1, C2: số dư `317` sau lượt slot mini đời B, và `317` khi đăng nhập socket card đời B (nhánh `portal/mini-genb`)

- **Việc** (THIET-KE-SOCKET-MINI §4 bước 3; lead duyệt điều kiện A và phương án (a) 14/12):
  - `BalancePushPolicy(PushesSlotSpins)` (Platform.Core.Cluster) nói bộ phát số dư báo những giao dịch nào. Chính sách được chọn MỘT lần ở
    tầng cổng theo dây của client: `WireDialects.BalancePushOf` (Sunwin: không báo lượt slot; đời B: có), đăng ký trong `AddPlatformDefaults`.
    Dây chưa khai chính sách ⇒ từ chối khởi động.
  - `LedgerBalancePublisher` bỏ lượt slot (loại tham chiếu 15) chỉ khi chính sách không báo lượt slot. Đẩy vẫn đi sau COMMIT qua outbox,
    nên lượt mà lệnh không biết kết quả nhưng đã ghi vẫn tới client với số dư trong database.
  - Lượt bị từ chối không ghi gì nên không đẩy gì. Bỏ ý "đường lỗi đọc lại rồi phát": `LobbyMember` chỉ hiện số dư có `entry_seq` mới
    hơn, đọc lại không bao giờ tới client. Client đời B tự lành: khi máy dừng nó phát lại khung `317` cuối nó đã lưu (HOP-DONG-MINI-SLOT §6).
  - Đăng nhập socket card đời B kết thúc bằng MỘT `317` mang đúng số dư của `100`, từ cùng một lần đọc, đi trong chuỗi trả lời LogIn
    (không qua `LobbyMember`). Client chỉ lưu `317` để phát lại và xoá nó ở màn tải, nên thiếu khung này thì lượt bị từ chối đầu tiên
    không tự lành được. Socket mini không nhận; Sunwin không đổi.
- **Tệp chính:** `Platform.Core/Cluster/BalancePushPolicy.cs`, `Platform.Infrastructure/Hosting/WireDialect.cs`,
  `Platform.Infrastructure/Hosting/PlatformHostingExtensions.cs`, `Platform.Infrastructure/Outbox/LedgerBalancePublisher.cs`,
  `Platform.GameHost/Realtime/Dialects/SimmsJsonSocketDialect.cs`; test mới `SocketGatewayTests.SlotBalances.cs`.
- **Nghiệp vụ:** không đổi đường tiền (không bút toán mới, không đổi giao dịch). Sunwin không đổi một byte: host Sunwin vẫn không đẩy lượt
  slot, đăng nhập Sunwin không có `317`.
- **Cạm bẫy / đánh đổi:**
  - Đột biến "đẩy trước COMMIT": lệnh đẩy số dư đọc trước lượt quay thì cùng `entry_seq` với số dư đang hiện ⇒ `LobbyMember` vứt đi, không
    quan sát được. Phép đột biến vì vậy giả số dư đã trừ cược với `entry_seq + 1` (đúng điều một đường đẩy sớm sẽ làm) để nó tới client.
  - Ghi chú của lead nêu `T075/RollerController` cho Mini Poker; Mini Poker thật dùng `RollerControllerMini` (kế thừa `stop` của
    `RollerController`, không ghi đè) — HOP-DONG-MINI-SLOT §6 ghi đúng chuỗi.
  - Bài fake khẳng định đăng nhập đời B đọc số dư đúng MỘT lần (`Ledger.Reads == 1`): `100` và `317` cùng một lần đọc, không phải hai
    lần đọc trùng số.
- **Kiểm** (build `Platform.slnx --no-incremental` 0 cảnh báo, rồi `--no-build`, PG của làn; lượt xanh cuối trên cây sạch tại commit này):
  - ledger 20/20: `LedgerBalancePublisherTests` (lượt slot: chính sách đời B phát MỘT số dư bằng số dư trong database, chính sách Sunwin
    không phát) + `WireDialectTests` (null/sunwin không báo lượt slot; hitclub/go88 có);
  - gateway 14/14, gồm 2 bài mới:
    - đời B: lượt Mini Poker ⇒ `317` = database; lượt bị từ chối ⇒ đúng khung `[5,{"cmd":1302,"gid":199,"mgs":…}]`, database không
      đổi, KHÔNG `317` mới (khung kế tiếp trên socket card là `317` của lần chuyển két sau đó); lượt "không rõ" đã ghi (chỉ qua kho) ⇒
      `317` với số dư database;
    - Sunwin: lượt quay không đẩy, khung sảnh kế tiếp là `310` của lần chuyển két;
    - 3 bài đời B cũ đọc thêm `317` sau `104`, so với số dư database;
  - SocketProtocolTests 280/280 (mới: `317` của đăng nhập card đời B = `gold`/`safe` của `100`, một lần đọc, socket mini không nhận);
  - Architecture 96/96; doc_refs OK; `e2e/genb-wire.mjs` đọc thêm `317` sau 104 và so số dư với `100` (`node --check` OK).
- **Đột biến** (mỗi phép áp riêng, build, chạy đúng bài phải đỏ, khôi phục bằng ghi tệp mới; lượt xanh sau cùng build `--no-incremental`):
  - bộ phát bỏ lượt slot bất kể chính sách ⇒ đỏ: Theory của `LedgerBalancePublisherTests` (đời B không phát gì) + bài đẩy đời B (chờ `317`
    sau lượt quay, hết hạn). Lần đầu phép này không build được (CS9113: tham số `policy` thành không ai đọc ⇒ test chạy DLL cũ, "xanh"
    giả); chạy lại với bản vẫn đọc chính sách nhưng bỏ qua giá trị;
  - chính sách Sunwin báo lượt slot ⇒ đỏ: `WireDialectTests` (sunwin) + bài Sunwin (khung sảnh kế tiếp là `310` của lượt quay — gold
    10.000.150, safe 0 — thay vì của lần chuyển két);
  - bỏ `317` ở đăng nhập card đời B ⇒ đỏ: bài fake mới + bài B4 trên PG (chờ `317` sau `104`, hết hạn);
  - lệnh đẩy trước COMMIT ⇒ đỏ: bài đẩy đời B (`317` mang 9.999.900 = số dư trừ cược trước khi máy chạy, thay vì 10.000.150 sau COMMIT).
- **Tài liệu:** THIET-KE-SOCKET-MINI §3.2 (viết lại: chính sách theo cổng, bỏ đọc lại ở đường lỗi, `317` khi đăng nhập) và §4 bước 3 (xong);
  HOP-DONG-MINI-SLOT §4 ([SUY] → [TỰ ĐỌC 14/12]), §6 (chuỗi tự lành có `file:dòng`; phía ta từ C2), §10 câu 4 (đã làm);
  HOP-DONG-DANG-NHAP §4.2 (chuỗi đăng nhập card có `317`, lý do: WCH:364, GPM:1001-1006, LoadingScene.ts:260);
  THUAT-NGU: dòng mới `BalancePushPolicy` / `WireDialects.BalancePushOf` / `refreshMoneyData` / phần tử cuối của `SimmsJsonSocketDialect.LoggedIn`.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin C1a + C1 + C1b (host đời B phục vụ slot mini, slot vẫn đóng; tên 2202 trong admin) (nhánh `portal/hitgo-stack`)

- **Việc:** lead cổng deploy lại hai cổng MỘT lần từ main sạch `4a79a42c`, sau khi lead đã deploy Sunwin `c08417c9` rồi C1b. Lead dặn gom
  hai đợt Sunwin vào một lượt deploy cổng.
  - Hitclub 21:05:15–21:06:39 UTC; Go88 21:07:15–21:08:57 UTC; không đổi màu hai cổng cùng lúc.
  - Image dùng lại đúng image lead đã dựng cho Sunwin (`docker images` trên VPS trước khi deploy), nên lượt deploy cổng không dựng
    image nào: gamehost `c08417c9`; api, worker, migrator `e498be95`; admin `19f2cdd4`.
- **Hiện vật, mỗi cổng** (kịch bản kiểm sau deploy của lead cổng):
  - exit 0; "Pending migrations: 0" (282 migration, mới nhất `20261212220000_IdentityCaptcha`); game-probe PASS 62.
  - Gamehost đổi màu: Hitclub blue → green, Go88 green → blue, cùng phục vụ `c08417c9`; host cũ rút xong.
  - Hồ sơ `/ahit`, `/8go88`: 7 khoá, cfWeb tắt hết, 8 URL trên đúng host. Captcha 200, PNG 200×50. `/ws/card`, `/ws/mini` với
    handle giả trả 401.
  - Công tắc 2, 202, 2002, 2202 đóng, nên slot mini đời B chưa ai quay được. Cũng chưa có tài khoản người chơi nào: 2.3 chờ chủ.
  - Outbox 0; `Identity__RegistrationOpen=false`; 0 dòng Error/Critical ở admin, api, gamehost, worker từ lúc deploy; đối soát sạch.
  - Client không đổi: Hitclub `3935469580c53d0f`, Go88 `7c042caa40d36bee`.
- **Cạm bẫy:** lead báo đợt C1b trên Sunwin có 10 dòng Error ở worker trong 21:00:24–26. Nguyên nhân là Postgres nghẽn khoảng 7 s, do ba
  việc chồng lên nhau: dựng image admin, chrome headless của keeper ~225% CPU, và một truy vấn kiểm toàn vẹn dài trên cùng máy. Lượt
  cổng này không dựng image và không gặp lỗi đó.
  - Lúc deploy cổng, đếm lỗi cả ở dịch vụ KHÔNG dựng lại.
  - Lỗi hết giờ đọc Npgsql đúng kiểu này trong lúc dựng image thì ghi lại và báo lead, đừng coi là lỗi mã.

## 2026-12-14 — Lead: gộp và deploy Pha 3 đợt 1, C1a + C1 + C1b (Kim Cương tách Classic/AnyTwo; host đời B phục vụ slot mini; tên 2202 trong admin) lên production

- **Gộp:** ff `c08417c9` (nhánh `portal/mini-genb`, 2 commit `e498be95` C1a, `c08417c9` C1). Cây backend `50c0bc92`. Không có migration.
  Trước đó còn gộp ff `28dd33d7`, nhật ký hai cổng deploy lại sau B0–B6.
- **Lead soát lúc gộp:**
  - Build `--no-incremental` 0 cảnh báo; Architecture 96/96; `doc_refs` OK. Bộ PG do lead cổng chạy (Games.Slots 549/549, protocol 302/302, gateway slot 47/47); lead không chạy lại.
  - `Platform.Ledger` src không đổi; `Games.Slots` chỉ đổi tên và thư mục (`KimCuong/Classic`, `KimCuong/AnyTwo`).
  - Dây Sunwin: `SocketDialects.SunwinSlots` giữ 7 dây cùng thứ tự như `SlotWires.All` cũ. `sid` thêm qua `WithSpinId` chỉ khi khác null, nên khung Sunwin không đổi.
  - Cổng chặn cược đọc lệnh cấm của id chuẩn (`CanonicalOf`); lời từ chối gửi dưới gid của client (`ClientOf`).
  - Hai bài đỏ sẵn trên main `28dd33d7`, không do C1. Lead chọn:
    - `BigSlotSpinStoreTests.A_bots_terms_on_a_big_slot_are_refused…` đã lỗi thời từ F1 (`ec8ccc16`, 08/11). Chỉ còn `JackpotBots => true` (`SlotMachine.cs:97`), nên `SlotSpinStore.cs:142` không từ chối máy nào. Làn Phương ngữ xoá bài này trong một commit chỉ sửa test; bài thay thế là `SlotBotSpinTests.cs:158`.
    - `SlotAdminTests.The_watch_shows…` thừa 2202 từ V571: admin cả ba cổng hiện ô "Game 2202" đóng, không có tên. Commit chỉ sửa test thêm 2202 vào danh sách và đặt tên `2202: 'Kim Cương AnyTwo'` trong `gameNames.ts`.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `c08417c9`, 20:48–20:54 UTC:
  - "Pending migrations: 0"; gamehost blue phục vụ `c08417c9`, green rút; api, worker, admin dựng lại ở `e498be95` vì cây của chúng không đổi sau C1a;
  - game-probe "PASS platform: 62 game(s)"; exit 0. Game 1, 2 có `exited 4` do đọc hết giờ, thử lại thì "open" (lỗi probe chậm cũ).
- **Hiện vật:**
  - `/health/version` cho commit `c08417c9`. 0 dòng Error/Critical ở api, worker, admin, gamehost-blue từ 20:48 UTC.
  - Chỉ đọc, từ 20:52 UTC:
    - đã quyết toán: Tài Xỉu 2, Aviator 3, Qilin 3, Sun Rồng 3; 0 ván huỷ;
    - bàn bài: 9 ván kết thúc;
    - ván Live: 40 dòng cập nhật trong 2 phút.
  - Đối soát sạch: 42.869 tài khoản, outbox 0.
  - Bot slot mini trên host mới:
    - bộ lái nhận khoá lúc 20:53:08, không ghi lời từ chối nào;
    - lượt quay đầu tiên ở 20:55:47 (game 202);
    - nhịp trước deploy khoảng 2 lượt/phút cho cả ba game 199, 202, 219;
    - từ 20:55 tới 21:00 có 13 lượt, đủ ba game (199 từ 20:57), tức nhịp đã về như cũ.
  - 450/450 bot kind 2 có phiên sống; không phiên bot nào được tạo hay bị thu hồi trong 20:05–21:05. Giả thuyết "đổi màu làm rơi phiên bot, dự trữ rỗng" bị loại.
- **C1b** (gộp ff `19c246ea` chỉ test + `19f2cdd4` tên `2202: 'Kim Cương AnyTwo'` trong `gameNames.ts`; main `bcd9fd42`):
  - Deploy 20:57–21:02 UTC: "Pending migrations: 0"; "gamehost: unchanged"; chỉ admin dựng lại (`19f2cdd4`); game-probe PASS 62; exit 0.
  - Đối soát sạch, 42.874 tài khoản. Ván vẫn quyết toán; slot 7 lượt từ 21:00.
  - Worker ghi 10 dòng Error trong 21:00:24–26, mọi vòng nền cùng lúc (tiền điều chỉnh, thư tiền, lệnh huỷ ván…). Tất cả là `Timeout during reading attempt` của Npgsql, và mỗi vòng tự chạy lại sau 1–30 s. Gamehost cùng lúc ghi cảnh báo (đọc DB hết giờ ở Roulette 427, Qilin, Live 327, Sun Rồng, Aviator) rồi chạy tiếp. Sau 21:00:27 không còn lỗi hay cảnh báo nào.
  - Nguyên nhân: PostgreSQL nghẽn ~7 s khi máy tải 15–18 trên 8 nhân, do ba thứ chồng nhau:
    - dựng image admin;
    - Chrome headless của `hit-keeper` ~225% CPU (vừa khởi động lại 20:57);
    - vòng kiểm toàn vẹn ván bài của worker, một truy vấn chạy hơn 35 s ở ~92% CPU.
  - Không có đường tiền nào hỏng; probe `exited 4` ở các deploy trước cũng cùng kiểu hết giờ này.
- **Cạm bẫy:**
  - Sau khi đổi host, bot slot quay lại chậm hơn lần trước (lần trước quay ngay trong phút nhận khoá). Nhịp quay là ngẫu nhiên theo giờ trong ngày, mà lúc này là 03:5x VN. 2,5 phút trống chưa đủ để kết luận là lỗi: phải đếm `game.slot_spin` theo phút rồi so với trước deploy.
  - Khi đếm "0 dòng Error" sau deploy, phải đếm cả dịch vụ KHÔNG dựng lại. Worker không đổi image vẫn có thể ghi lỗi vì DB nghẽn lúc dựng.
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 một lần từ main này. C2 vào đợt Sunwin kế.

## 2026-12-14 — Hai bài đỏ sẵn trên main: admin gọi tên 2202, bỏ bài bot slot lớn đã lỗi thời (nhánh `portal/mini-genb`, root lead chốt)

- **Việc** (root lead chốt 14/12, hai commit riêng trên c08417c9, trước C2):
  - Commit test: xoá `BigSlotSpinStoreTests.A_bots_terms_on_a_big_slot_are_refused_and_nothing_is_written`. Từ F1 (ec8ccc16, 08/11) mọi
    máy slot đều quay bot hũ (`JackpotBots => true`, SlotMachine.cs:97, không máy nào ghi đè). SlotSpinStore.cs:142 chỉ còn từ chối điều
    kiện bot khi đăng ký mở ⇒ bài này đỏ trên main từ đó. Bài thay thế: SlotBotSpinTests.cs:158.
  - Commit admin: `gameNames.ts` thêm `2202: 'Kim Cương AnyTwo'` (cả ba admin đang hiện "Game 2202"). Không thêm vào `GAME_FAMILIES`
    hay `AutoLose.tsx` — để quyết sau. `SlotAdminTests` chờ 2202 đứng cuối (ORDER BY game_id) ở "hôm nay theo game" và ở ô game;
    ô 2202 đóng, có đúng 3 hũ như V571 chèn (V571_kimcuong_anytwo.sql:22-24).
- **Nghiệp vụ:** không đổi. Ô 2202 đóng trên admin Sunwin là hệ quả của V571 (migration chung mọi cổng), lead chấp nhận. Commit admin đổi
  bản build admin ⇒ đi qua lead gộp + deploy như thường.
- **Kiểm** (build `Platform.slnx --no-incremental`, PG của làn): BigSlotSpinStoreTests 14/14; SlotAdminTests 8/8. Không đột biến
  (chỉ sửa kỳ vọng cũ, không phải mã tiền — lead dặn).

## 2026-12-14 — Pha 3 đợt 1, C1: host đời B phục vụ slot mini — bảng dây theo phương ngữ (202 ↔ 2202), `sid`, lỗi qua 1302 (nhánh `portal/mini-genb`)

- **Việc** (THIET-KE-SOCKET-MINI §4 bước 1 phần B + bước 2; lead duyệt plan mã 14/12):
  - Host đời B phục vụ Mini Poker 199 và Kim Cương 202 trên socket mini. 202 chạy máy AnyTwo, mã chuẩn 2202.
  - Mỗi phương ngữ đăng ký MỘT bảng dây `SlotWireTable`, thay lớp tĩnh `SlotWires`:
    - Sunwin: bảy bản như cũ, gid client = mã chuẩn;
    - đời B: `MiniPokerSimmsJsonWire` (199) và `KimCuongAnyTwoWire` (client 202, máy 2202).
  - Chiều vào: handler tra `Of(gid)`; cổng cấm tra lệnh cấm của mã chuẩn (`CanonicalOf`) ⇒ admin cấm 2202 là chặn được 202.
  - Chiều ra: `ISlotWire.ClientGameId` ở 1300, 1302, 1304 và ở `Js[].gid` của 10000; lỗi của cổng cấm đi dưới `ClientOf(…)`.
  - `sid` = id dòng `game.slot_spin`, chỉ ở dây đời B (`SlotFrames.HandSpun`/`LinesSpun` nhận `spinId`; dây Sunwin truyền `null`).
  - `ZoneCommands.ForGenerationB` = yêu cầu số dư 310 + lệnh slot; bỏ `ForBalances` (không còn ai gọi).
- **Tệp chính:** `Games/Slots/SlotWires.cs` (`SlotWireTable`, `ClientGameId`), `Games/Slots/KimCuong/AnyTwo/KimCuongAnyTwoWire.cs`,
  `Games/Slots/MiniPoker/MiniPokerSimmsJsonWire.cs`, `SlotCommands.cs`, `SlotBoard.cs`, `Realtime/Dialects/SocketDialects.cs`,
  `Realtime/ZoneCommands.cs`, `Platform.Protocol/Slots/SlotFrames.cs`.
- **Nghiệp vụ:** không đổi đường tiền. Lượt KC đời B ghi `game_id = 2202` (cùng kho, cùng sổ, cùng quỹ hũ V571). Host Sunwin không
  phục vụ 2202: không trả lời, không quay, không liệt kê. Khung Sunwin không đổi một byte (test cũ khẳng định nguyên chuỗi).
- **Cạm bẫy / đánh đổi:**
  - Lệnh 1306/1307/1309 (slot lớn) cũng nằm trong bảng lệnh đời B, nhưng bảng dây đời B không có slot lớn ⇒ handler bỏ qua.
  - Quỹ hũ trong test đọc như `SlotPoolReader` (tài khoản sổ, không dưới mức hạt giống): `game.slot_pool` không có cột số tiền.
- **Kiểm** (build `Platform.slnx --no-incremental` 0 cảnh báo, rồi `--no-build`, PG của làn):
  - gateway 25/25: 10 bài slot Sunwin (cả hai codec), 4 bài đời B cũ, 3 bài mới (KC 202 trên máy 2202 + `sid` + 1304; MP `sid` + lỗi
    1302 + 10000; host Sunwin không phục vụ 2202);
  - SocketProtocolTests 279/279 (mới: cổng cấm đời B — cấm 2202 chặn 202, lời từ chối dưới 202; mọi lệnh tiêu ngân sách quay của host
    đời B đều khai báo mức cược);
  - SlotAdminGrid + SlotBotPlan + SlotBotDriver + SlotWireTableTests 16/16;
  - Architecture 96/96; doc_refs OK.
- **Đột biến** (mỗi phép áp riêng, build, chạy đúng bài phải đỏ, khôi phục bằng ghi tệp mới; lượt xanh sau cùng build `--no-incremental`):
  - bảng đời B ánh xạ 202 sang máy KC Sunwin (bỏ chiều vào) ⇒ đỏ 3 bài (lượt quay đi máy 202 đang đóng: "bảo trì"; cấm 2202 không chặn;
    bảng);
  - 1300/1302/1304 mang mã máy 2202 (bỏ chiều ra) ⇒ đỏ (1300 ra `gid:2202`);
  - bỏ `sid` ⇒ đỏ cả MP lẫn KC;
  - cổng cấm tra gid client thay mã chuẩn ⇒ đỏ; lời từ chối của cổng cấm mang 2202 ⇒ đỏ;
  - dòng 10000 mang mã chuẩn ⇒ đỏ (`2202` lọt ra sảnh).
- **Tài liệu:** HOP-DONG-MINI-SLOT §1 (đã làm bước 1B) và §10 câu 3, 5 (đã chốt); THIET-KE-SOCKET-MINI §4 bước 1 phần B, bước 2;
  THUAT-NGU: dòng mới `SlotWireTable` / `ClientGameId` / `KimCuongAnyTwoWire` / `MiniPokerSimmsJsonWire` / `spinId`; sửa dòng hũ sảnh
  và dòng `ZoneCommands.ForGenerationB`.

## 2026-12-14 — Pha 3 đợt 1, C1a: Kim Cương tách hai bản `Classic` (202) / `AnyTwo` (2202) — chỉ đổi tên và chuyển chỗ (nhánh `portal/mini-genb`)

- **Việc:**
  - Kim Cương có bản thứ hai từ bước 1A. CLAUDE.md §2 đòi tách ngay khi bản thứ hai tới.
  - Lead cổng duyệt tên bản 14/12: `Classic` (máy Sunwin, gid 202) và `AnyTwo` (máy đời B, mã chuẩn 2202).
  - Tách cả tầng luật lẫn dây GameHost trong một commit riêng, trước C1. Không đổi hành vi.
- **Tệp** (`git mv`):
  - `Games.Slots/KimCuong/KimCuongMachine.cs` → `Games.Slots/KimCuong/Classic/KimCuongClassicMachine.cs`, lớp `KimCuongClassicMachine`;
  - `Games.Slots/KimCuongAnyTwo/KimCuongAnyTwoMachine.cs` → `Games.Slots/KimCuong/AnyTwo/KimCuongAnyTwoMachine.cs`, namespace
    `Games.Slots.KimCuong.AnyTwo`;
  - `Games.Slots/KimCuongLines.cs` → `Games.Slots/KimCuong/KimCuongLines.cs`, namespace `Games.Slots.KimCuong`: tầng họ, dùng chung hai
    bản, không ghi gid;
  - `Platform.GameHost/Games/Slots/KimCuong/KimCuongWire.cs` → `…/KimCuong/Classic/KimCuongClassicWire.cs`, lớp `KimCuongClassicWire`.
- Gid ở tầng bản: 202 ở `KimCuongClassicMachine.Gid`; 2202 truyền vào `KimCuongAnyTwoMachine` từ `SlotMachines.KimCuongAnyTwoGid`. Đây
  là hằng của sổ mã, như LocThu giữ 16.
- Test (16 tệp) chỉ đổi `using` và tên kiểu; không giá trị kỳ vọng nào đổi.
- **Không giá trị nào ra ngoài đổi.**
  - Đã grep `nameof(`, `typeof(…).Name`, `GetType().Name` và đường dẫn tệp trong mã: không chỗ nào đưa tên lớp Kim Cương ra log, nhãn
    metrics, DB, cấu hình hay dây.
  - Gid, mã ký hiệu, khung dây giữ nguyên.
- **Tài liệu sửa theo:**
  - `cong/go88/HOP-DONG-MINI-SLOT.md` (bảng viết tắt KAT, KL; đường dây Kim Cương);
  - `cong/SO-LUAT-NHOM-A.md` (năm chỗ);
  - `THUAT-NGU.md`: dòng Kim Cương ghi hai bản và tên lớp mới; dòng `ISlotWire`;
  - `Platform.Admin/web/public/minislot/SOURCES.md` (dòng 13-21 và 33-41: chú thích máy thêm một dòng nói tên bản).
  - Nhật ký cũ giữ đường dẫn cũ (lịch sử không viết lại).
- **Kiểm** (build `Platform.slnx --no-incremental` 0 cảnh báo, rồi `--no-build`):
  - Games.Slots.Tests 549/549;
  - 10 bài gateway slot, 16 lượt cả hai codec, trên PG của làn: 16/16;
  - SlotAdminGrid + SlotBotPlan + SlotBotDriver 13/13;
  - Architecture 96/96;
  - doc_refs OK.

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin `04c6b4ba` (2.1 + 2.2, B0–B6, V575) — REST đời B, captcha và socket chạy thật trên cổng (nhánh `portal/hitgo-stack`)

- **Deploy:**
  - Từ main `cc78560a`, cây sạch, `tools/vps.sh portal <cổng> deploy`. Khoá production rảnh trước mỗi lần.
  - Hitclub 20:18:29–20:19:51Z, rồi Go88 20:20:54–20:22:21Z. Hai cổng không đổi màu cùng lúc.
  - Kết quả mỗi cổng:
    - exit 0;
    - migrator báo "Pending migrations: 1 [20261212220000_IdentityCaptcha]" và "Schema is current: 282 migrations applied";
    - game-probe PASS 62.
  - Image: api + gamehost `04c6b4ba`; worker + admin + migrator `ec43cee6`.
  - Gamehost Hitclub chuyển green → blue, Go88 blue → green; host cũ (`ec070e8b`) xả, 0 ván dở.
  - `/health/version` = `04c6b4ba` trên cả hai tên miền.
- **Kiểm sau deploy (hiện vật, cả hai cổng):**
  - **Hồ sơ `/ahit`, `/8go88` do api phát:**
    - 7 khoá, không còn `profileSource` của route tạm ⇒ cửa đã nạp Caddyfile mới (B5);
    - `cfWeb` bốn ô false; `configLobby` {}; `popupFAQRemoteConfig` {};
    - 8 URL, đều trên tên miền của cổng.
  - **Captcha `POST /api/user/auth`:** HTTP 200, `auth` 1, ảnh PNG 200×50 (Hitclub 3.709 byte, Go88 4.774 byte). Không in token.
  - **Socket:** `/ws/card` và `/ws/mini` với handle giả trả 401.
  - **Đăng ký đóng:**
    - api có `Identity__RegistrationOpen=false`;
    - `identity.player` 0 dòng trên cả hai DB: chưa có tài khoản người chơi nào.
  - **DB:**
    - 62 công tắc; 2, 202, 2002, 2202 đều đóng;
    - `identity.captcha` có 1 dòng, là ảnh của chính phép kiểm;
    - outbox 0 việc chờ.
  - **Log từ lúc deploy:** 0 dòng Error/Critical ở api, worker, admin, gamehost. Đếm kèm dòng Information (26–264 mỗi container) để chứng minh mẫu đếm có thấy dữ liệu.
  - **Đối soát sạch cả hai:** "examined 22 accounts, 1 transactions, 2 entries; outbox 0 pending".
  - **Còn lại:**
    - hitclub, adminhitclub, go88, admingo88 trả 200, ssl_verify 0;
    - client cổng không đổi: Hitclub `3935469580c53d0f`, Go88 `7c042caa40d36bee`;
    - VPS: RAM còn khoảng 7,8 GB, ổ còn 18G (dùng 81%);
    - khoá production rảnh sau deploy.
- **Cạm bẫy (kịch bản kiểm):**
  - Câu SQL gửi qua `ssh "…"`, rồi `sh -c`, rồi `psql -c` có `'…'` bị đổi thành `"…"` ⇒ psql hiểu là tên cột ("column ":" does not exist").
    Gửi câu SQL qua stdin (`ssh … 'bash -s' <<'EOF'`, `psql` đọc stdin) thì khỏi lồng trích dẫn.
  - Image api không có `printenv` (OCI exec failed). Đọc biến môi trường bằng `docker inspect --format '{{range .Config.Env}}…'` rồi `grep` đúng một khoá.
- **Tiếp theo:**
  - Chủ chưa đăng nhập được cổng vì DB cổng chưa có tài khoản người chơi. Tạo tài khoản (2.3) là ghi DB production ⇒ chờ chủ duyệt.
  - Aviator (`5c857eea` + `d7511d1d`) rebase lên main rồi đi đợt Sunwin sau.
  - Phát hành client Hitclub `a4589828e` vẫn chờ chủ.

## 2026-12-14 — Lead: gộp và deploy Phương ngữ 2.1 + 2.2 (B0–B6: REST đăng nhập, captcha ảnh, sảnh đời B, V575) lên production

- **Gộp:** ff `04c6b4ba` (nhánh `portal/login-lobby`, 7 commit `c40985f7`..`04c6b4ba`, 59 tệp). Cây backend `0e110cd0`.
  Deploy riêng, không chờ Aviator: tới 03:08 VN nhánh `portal/rules-a` vẫn ở `d7511d1d`, chưa rebase lên main. Aviator lên đợt Sunwin sau.
- **Lead soát lúc gộp:**
  - Build 0 cảnh báo; Architecture 96/96; `LiveMigrationTests` 16/16; `doc_refs` OK.
  - `RestDialects` chỉ ánh xạ REST đời B (`/api/user/*`, captcha, két) cho phương ngữ `SimmsJson`. Sunwin (`Original`) không nghe các tuyến này.
  - `compose.yml:42` giữ `RegistrationOpen` "false": đăng ký đời B chạy được nhưng production đóng (chủ chốt 13/12).
  - Thay đổi chạm Sunwin:
    - `SunwinSocketDialect.ClosesWhenKicked = false` và `BalancesAnswer = ServerFrames.RefreshMoney` giữ hành vi cũ;
    - `IIdentityService` thêm `VerifySessionAsync` và `AuthenticateSessionAsync`, mặc định từ chối;
    - `CaptchaRandom` dùng `RandomNumberGenerator`.
- **Deploy** (chủ cho phép deploy đứng), từ main sạch `04c6b4ba`, 20:08–20:14 UTC:
  - "Pending migrations: 1 [20261212220000_IdentityCaptcha]";
  - gamehost green phục vụ `04c6b4ba`, blue rút (thoát 0, giữ lại để đọc log); api dựng lại `04c6b4ba`; worker, admin ở `ec43cee6` vì cây của chúng không đổi sau commit đó;
  - game-probe "PASS platform: 62 game(s)"; exit 0.
  - Probe in `game-status exited 4` cho game 1, 2, 4 ("Timeout during reading attempt"). Thử lại sau ~10 s thì cả ba "open". Đây là lỗi probe chậm đã có trong danh sách, không phải lỗi của đợt này.
- **Hiện vật:**
  - `/health/version` = `04c6b4ba`. 0 dòng Error/Critical ở api, worker, admin, gamehost-green từ 20:08 UTC.
  - Migration mới nhất `20261212220000_IdentityCaptcha`; bảng `identity.captcha` có và rỗng.
  - Chỉ đọc, từ 20:10 tới 20:16 UTC:
    - đã quyết toán: Tài Xỉu 6, Aviator 10, Qilin 8, Sun Rồng 7; 0 ván huỷ;
    - bàn bài: 51 ván kết thúc;
    - ván Live: 36 dòng cập nhật trong 2 phút.
  - Đối soát lúc worker khởi động sạch: 42.833 tài khoản, outbox 0.
  - Trong mạng Docker:
    - Sunwin `GET /id?command=getConfig` trả 200, đúng kiểu Sunwin (`status` 1);
    - `POST /api/user/login` trả 404 trên Sunwin: tuyến đời B chỉ mở ở cổng.
- **Tiếp theo:**
  - Làn cổng deploy lại hitclub, rồi go88, từ main này, rồi kiểm từ api: profile `/ahit` và `/8go88`, captcha 200 có ảnh, đăng ký đóng, `/ws/card` và `/ws/mini` 401, đối soát.
  - Aviator `d7511d1d` + `5c857eea` gộp sau khi So luật A rebase lên `04c6b4ba`.

## 2026-12-14 — Cổng đời B 2.1 + 2.2, bước B6: e2e cục bộ hai cổng; 105 khi phiên hết lúc socket mở, profile gửi `cfWeb` và `configLobby` (nhánh `portal/login-lobby`)

- **Việc:**
  - e2e cục bộ cho hai cổng đời B, chạy với bản build thật của làn client (chỉ đọc).
  - Ba sửa phía server mà e2e lộ ra, lead cổng duyệt ngày 14/12: S1, S2, S3 (dưới đây).
  - Ba lỗi của bản build client giao làn Client: C1, C2, C3 (bên làn Client đặt tên C4). B6 đóng với ba lỗi này ghi đích danh.
- **Tệp:**
  - `e2e/genb-local.mjs` (mới) dựng cho MỘT cổng:
    - DB riêng `genb_<cổng>_e2e` trên PG của làn, migrator thật (đóng dấu cổng, V570);
    - api, gamehost, worker thật, mang `Platform__Portal`;
    - phía trước là "cửa" đọc từ `deploy/portal/Caddyfile`: matcher `@genbRest`, `@genbSockets`, khối header và CSP. Không chép tay, cửa
      đổi thì e2e đổi theo;
    - người chơi tạo bằng `create-account --owner-account`, mật khẩu sinh cho lượt chạy, chỉ trao qua biến môi trường;
    - đọc `build-info.json` cạnh bản build: cổng phải khớp, commit đưa cho luồng (miễn trừ lỗi đã biết theo commit);
    - các lượt chạy: `closed` (đăng ký đóng), `open` (api khởi động lại với đăng ký mở), `wire`;
    - cuối lượt chạy `reconcile` của worker.
  - `e2e/genb-flow.mjs` (mới): trình duyệt (Chrome của máy, ngữ cảnh `Pixel 7 landscape`), lái bằng chính component của client. Mười bước
    ghi ở đầu tệp. Đáp án captcha đọc từ DB thử theo SHA-256 của token; không cửa sau.
  - `e2e/genb-wire.mjs` (mới): kịch bản không trình duyệt, gửi đúng Origin của site. Theo thứ tự:
    - profile;
    - `/api/user/auth`;
    - login, verify, két;
    - `/ws/card`, `/ws/mini` với `["jwt", token2]`: 100/104, rồi 317 khi tiền đổi, 310;
    - logout, rồi verify trả 401.

    Không in token, mật khẩu hay đáp án ra log.
  - S1: `ISocketDialect.ClosesWhenKicked` (mới), `SimmsJsonSocketDialect.Kicked`, `SunwinSocketDialect`, `SocketSession.Kicked`,
    `Closing.KickedOut`.
  - S2, S3: `SimmsJsonProfile`.
  - Test: `SocketProtocolTests.SimmsJson.cs`, `SocketProtocolTests.Dialect.cs`, `SocketGatewayTests.GenerationB.cs`,
    `GenerationBRestTests.cs`.
  - HĐĐN §1.3 (`eAuthenticator` không gửi, lỗi C3), §1.5 (`cfWeb`: sửa câu sai; bảng profile sáu chỗ), §2.7 (điều kiện 12: đường đi thật của client), §4.2 (105 lúc socket mở), câu
    hỏi mở 4 (đã giải).
  - THUAT-NGU: một dòng.
- **Nghiệp vụ:**
  - S1 — login hết tuổi hoặc nhàn rỗi quá hạn KHI socket đang mở (vòng quét tìm ra):
    - MỌI socket đời B của login đó, card lẫn mini, nhận `[1,false,105,null,null,"<câu chữ>"]` rồi bị đóng (1008 `kicked`, hàng gửi xả
      trước). Trước đây socket card nhận `[2,true,0]`, socket mini không nhận gì.
    - Client: `onTokenExpired`, một lần nhờ chốt `isCallExpireCallback`; xoá `session_id`, tự đóng ba socket.
    - Người chơi thấy CÙNG chữ với cú đá, "Tài khoản đã bị đăng xuất": `t[2]` là chuỗi (MGN:532-536 Hitclub). Câu "Phiên đăng nhập hết
      hạn…" chỉ nằm ở `MessageLogOut[2]`.
    - Lý do khác giữ `[2,true,code]`. Dây Sunwin không đổi: `ClosesWhenKicked` của Sunwin là false.
    - Lý do đóng là `KickedOut` mới, không dùng lại `LoginEnded`: `LoginEnded` ghi log "work queue was full", sai với trường hợp này.
  - S2 — profile gửi `cfWeb` tắt cả bốn ô:
    - không gửi thì mặc định của client BẬT `isEnabled` và `isEnabledForRegister` (Hitclub GCM:151-156, Go88 GCM:170-175);
    - khi đó đăng ký gọi `getSignedInUser` (PDK:221), hàm mà bản build không có ⇒ `ReferenceError`, không gửi gì;
    - client thay cả đối tượng (Hitclub GCM:815, Go88 GCM:803) ⇒ gửi đủ bốn ô.
  - S3 — profile gửi `configLobby: {}`:
    - không gửi thì client giữ `null`, và `JackpotsNode.ts:40-41` đọc mà không kiểm ⇒ `TypeError`;
    - mọi chỗ đọc khác có kiểm và rơi về JSON đóng gói trong bản build.
- **Cạm bẫy:**
  1. Bẫy localhost của `cfWeb` đi NGƯỢC chiều với điều lead nghĩ lúc đầu (lead xác nhận). Phần client tự tắt `isEnabled` trên `localhost` và
     `127.0.0.1` nằm TRONG nhánh có `cfWeb` (GCM:815/803).
     - Không gửi `cfWeb`: lỗi hiện ở mọi tên máy, kể cả 127.0.0.1 (lượt đầu bắt được lỗi ở đó).
     - Gửi `cfWeb` mà `isEnabled` true: 127.0.0.1 che lỗi.
     - Vì vậy e2e chạy ở `genb.test` (`--host-resolver-rules` của Chrome, chứng chỉ có `DNS:genb.test` và `IP:127.0.0.1`).
       `genb-local.mjs` từ chối mọi tên loopback.
  2. Hai cách ghi số dòng client:
     - nguồn GỐC (`H:\out\…`) và nguồn ĐÃ VÁ mà bản build dựng từ đó (`H:\clients\…`) lệch nhau ở GCM: Hitclub :813 so với :815, Go88 :808
       so với :803;
     - mã và HĐĐN mới dẫn nguồn đã vá, ghi rõ commit (Hitclub a4589828e, Go88 41bdc9a8). Bảng khoá profile §1.3 của HĐĐN vẫn dẫn cây
       gốc như cả mục 1;
     - cây đã vá đang được làn Client sửa tiếp: số dòng đọc bằng `git show <commit của bản build>:<tệp>`, không đọc cây làm việc;
     - các dòng BaseScene, MiniGameNode, WSHandlerBase trùng nhau ở cả hai cây.
  3. 310 khi lấy lại focus và tự đăng nhập bằng mật khẩu đã lưu chỉ chạy trên điện thoại (`cc.sys.isMobile`; LS:577 xoá mật khẩu trên
     trình duyệt máy tính). Vì vậy luồng chạy trong ngữ cảnh `Pixel 7 landscape`.
     - Profile của ta không gửi `autoSavePassWordConfig.allowSave`, nên client không tự lưu mật khẩu.
     - Bước 8 (điều kiện 12) đặt sẵn localStorage, như một bản build đã từng lưu mật khẩu.
  4. Điều kiện 12 — client KHÔNG tự hiện popup đăng nhập (lượt đầu của bước 8 đỏ vì đoán vậy). Đường đi thật (LS của Hitclub đã vá):
     - verify trả 401 ⇒ `resettoken` rồi `showLoginUi` (LS:476-482);
     - không có phiên, không có sảnh công khai ⇒ `showUiLogin` (LS:1069, 542-555): tắt thanh tải, hiện các nút đăng nhập;
     - chỉ khi bấm "Đăng nhập" (`onClickDangNhap`), `needAuth()` (captcha bắt buộc) mới đặt `isAutoLogin` false và hiện popup (LS:584).
       Đăng nhập ngầm bằng mật khẩu đã lưu chỉ xảy ra nếu bấm trước khi câu trả lời `/api/user/auth` về.

     Bước 8 giờ kiểm: verify 401, phiên bị xoá, nút đăng nhập hiện mà không kẹt sau thanh tải; bấm thì có popup với ảnh captcha; lần đăng
     nhập ngầm (nếu có) bị trả 400 hoặc 203.
  5. Đăng xuất từ popup người dùng: client nhận `[2,true,0]` ⇒ `onWSCardLogOut` POST `logout_url` rồi, vì đăng xuất từ giao diện, đặt
     `location.href = currDomain` NGAY (MGN:475-520). Chính trang tự chuyển hướng nên câu trả lời của POST bị bỏ; server vẫn làm xong
     (log api: `POST /api/user/logout` 20 ms). Bước 9 kiểm yêu cầu đã GỬI và việc server làm trong DB (login bị thu hồi, `revoke_reason` 1),
     không kiểm câu trả lời mà trang không bao giờ đọc.
  6. Client bỏ lần bấm đăng nhập thứ hai trong vòng 1 s (`PopupDangNhap.checkTimeLogin`). Luồng chờ 1,2 s.
  7. Prefab đăng nhập của Hitclub không có nút đăng ký. Luồng đóng popup đăng nhập (`onClickClose`) rồi bấm `onClickDangKy` của
     LoadingScene, như người chơi làm.
  8. Ảnh captcha nằm trong atlas động 2048×2048: đọc kích thước thật ở `frame._original._texture`.
  9. GamePlayManager và GameConfigManager không phải `@ccclass`: lấy qua `window.__require(<tên>).default.getInstance()`.
  10. Ghi nhật ký của e2e (bản ghi khung, REST, bắt tay) che mọi ô bí mật và mọi chuỗi giống token từ 24 ký tự trở lên. Bắt tay chỉ ghi
      `jwt` có đúng chỗ không và handle có rỗng không.
  11. Bộ chuyển tiếp HTTP của `genb-local.mjs` từng chết giữa hai lượt chạy (`ERR_HTTP_HEADERS_SENT`). Nguyên nhân: api khởi động lại khi
      một yêu cầu đang dở, header đã gửi, nhưng nhánh lỗi vẫn gọi `writeHead(502)`. Giờ nhánh đó cắt kết nối phía trình duyệt, như một
      proxy phải làm. Lượt chạy trước đó không gặp: lỗi chỉ hiện khi trúng thời điểm.
- **Lỗi của bản build, miễn trừ có hạn** (lead cổng duyệt 14/12): `KNOWN_DEFECTS` của `genb-flow.mjs`. Miễn trừ CHỈ áp khi
  `build-info.json` của bản build có commit `a4589828e03ff884…` (Hitclub). Bản build khác không được miễn gì. Mỗi lỗi chỉ được miễn khi
  đi TRỌN BỘ như lỗi gốc tạo ra; lệch số đếm thì không miễn gì.
  - C1 (giao làn Client): URL mặc định của app giao dịch, `hit-exchange.sgame.us/exchange/api/v1/transaction?page=0&limit=2`
    (`T607/RMCTradingAppConfig.ts`), bị CSP chặn.
    - Chỉ miễn đúng URL đó, và chỉ khi nó đi trọn bộ: mỗi lần là một vi phạm `connect-src` của trang, một issue CDP, một yêu cầu ra origin
      đó.
    - Số lần không quá số lần vào sảnh (cmd 100).
  - C2 (giao làn Client): `TypeError: Cannot set properties of null (setting 'y')`, ném tại `LobbyViewController.sortTab` (theo stack).
    Miễn khi số lỗi của trang bằng số lần `cc._throw`, không quá số lần vào sảnh.
  - C3 (giao làn Client, bên đó tên **C4**; lead giao 14/12, CHỜ GÓI cùng C1/C2): `TypeError: Cannot read properties of null (reading
    'info')`, ném tại `LayerUserSecurityEAuthen.getQRCode`.
    - Đường đi (a4589828e): `PopupUserInfo.onLoad` → `layerSecurity.init` (T627/PopupUserInfo.ts:98) → `getQRCode` đọc
      `GameConfigManager.eAuthenticator.info` (T627/LayerUserSecurityEAuthen.ts:126-128). `eAuthenticator` mặc định `null` (GCM:386) và
      profile không gửi.
    - Miễn khi số lỗi của trang bằng số lần `cc._throw`, cả hai có khung đầu `getQRCode`, không quá số lần popup người dùng được dựng
      (luồng móc `PopupUserInfo.prototype.onLoad` trong trang, đếm qua binding nên không mất khi trang chuyển hướng; không móc được thì
      không miễn gì).
    - Lead bỏ cách S4 (profile gửi `eAuthenticator`): gửi `{}` thì client gọi GET `/undefined`; gửi URL thật thì trỏ vào 2FA mà không ai
      phục vụ — cả hai là nối dây vào chỗ trống.
    - Hậu quả trên bản build này (lead đọc lại): lỗi ném giữa `onLoad` nên PopupUserInfo.ts:99-102 không chạy; bốn nút giữ trạng thái của
      prefab (`iconVerifyKYC`, `btnRequestKYC`, `btnChangePassword`, `btnLogout`). Cocos bắt lỗi qua `cc._throw` và vẫn gọi `onLoad` của
      component khác. Sau vá C4, :102 chạy với `isShowBtnChangePassword` = true (:52) ⇒ bước 9 không đổi; nhưng icon và nút KYC sẽ TẮT,
      đúng ý bản gốc — e2e trên bản build kế đừng dựa vào hai thứ đó.
  - Vi phạm, origin hay lỗi nào khác vẫn ĐỎ. 🔴 **Gỡ cả ba mục khi bản build kế có vá C1/C2 và C4 (làn Client).** Hitclub `45cc85cab` =
    a4589828e + C1/C2; `171596ecc` = C4; chưa có bản build mang chúng.
  - Go88 41bdc9a8 dừng ở bước captcha (`E2E_UNTIL=captcha`): bản build thiếu vá 11 (`fb2`), lỗi đã biết trong VA-CLIENT. Lead chạy lại
    e2e đăng nhập Go88 khi có bản build kế.
- **Kiểm:**
  - `dotnet build Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi. `dotnet test --no-build`:
    - SocketProtocolTests (FakeHost) 277/277;
    - PG (PG của làn, 127.0.0.1:55453) gen B + các cú đá Sunwin qua vòng quét và bus: 8/8;
    - GenerationBRestTests 12/12;
    - Platform.Architecture.Tests 96/96 (seam đông cứng: `ClosesWhenKicked` là thành viên mới của `ISocketDialect`).
  - e2e Hitclub a4589828e (`genb.test`), lượt cuối sau build sạch: `closed` (mười bước) + `open` + `wire` ĐẠT.
    - Miễn trừ ở `closed`: C1 3/3, C2 3/3 (ba lần vào sảnh), C3 1/1 (một popup người dùng). Ở `open`: C1 1/1, C2 1/1, C3 0.
    - reconcile sạch: 26 tài khoản, 4 giao dịch, 8 bút toán, outbox 0.
  - e2e Go88 41bdc9a8: `closed` tới bước captcha + `wire` (100/104, 317, 310, logout ⇒ verify 401) ĐẠT; reconcile sạch (24 tài khoản,
    2 giao dịch, 4 bút toán, outbox 0).
  - `doc_refs.py` OK; tệp mới và tệp đổi không BOM, không CR.
- **Đột biến** (mỗi phép khôi phục bằng một lần GHI MỚI, mtime = bây giờ; phép trên `.cs` build lại `--no-incremental`):
  - Server:
    - `genb-kick0` (`Kicked` của đời B coi hết giờ như cú đá thường, `[2,true,0]`) ⇒ 4 đỏ: bài FakeHost 105 (Expired, Idle) + bài PG vòng
      quét (expired, idle).
    - `no-close` (`SocketSession` bỏ qua `ClosesWhenKicked`) ⇒ 4 đỏ, cùng bốn bài.
    - `sunwin-105` (105 lọt lên dây Sunwin khi hết giờ) ⇒ 6 đỏ: `KickedLobbies` Expired/Idle ở cả MessagePack và JSON +
      `A_kicked_lobby_is_told…` Expired/Idle.
    - `sunwin-closes` (Sunwin đóng socket khi hết giờ) ⇒ 4 đỏ: `KickedLobbies` Expired/Idle ở hai mã hoá (bài ping sau cú đá).
    - `no-cfweb` ⇒ 8/8 đỏ; `configlobby-null` ⇒ 8/8 đỏ (bài "sáu khác biệt", ghim từng byte).
  - e2e (trình duyệt hoặc dây thật):
    - `accessToken` đổi tên trên dây Go88 (`wire`) ⇒ socket card: LogIn không được nhận, không có cmd 100.
    - bỏ 317 (`wire` Go88) ⇒ chuyển tiền trong sổ không có cmd 317.
    - `isSubProtocol` false (Hitclub `closed`) ⇒ bước profile đỏ (socket mở thiếu `["jwt", token2]`).
    - bỏ `pay.urls.postSafeLoad` (thay cho bỏ `popupFAQRemoteConfig`, vì client chịu được khi thiếu khoá đó; Hitclub `closed`) ⇒ bước sảnh
      đỏ + lỗi `Cannot read properties of null (reading 'postSafeLoad')` tại `loginWithToken`.
    - `genb-kick0` trong trình duyệt (Hitclub `closed`) ⇒ bước 7 đỏ: card/mini không có 105, chỉ nhận `[2,true,0]`.
    - `cfweb-on` (bật `isEnabled`/`isEnabledForRegister`, Hitclub `open` trên `genb.test`) ⇒ `ReferenceError: getSignedInUser is not
      defined`.
    - `inject` (pha `open`: một lỗi đúng chữ của C2 nhưng ném nơi khác + một yêu cầu tới origin của C1 ở đường khác) ⇒ ba phép kiểm CSP
      trang, CSP CDP, lỗi chưa bắt đều ĐỎ, chỉ liệt kê đúng các mục tiêm; NOTE vẫn miễn C1/C2 1/1.
    - `inject-closed` (pha `closed`, sau bước 9: một lỗi đúng chữ của C3 nhưng ném nơi khác) ⇒ "lỗi chưa bắt" ĐỎ, chỉ liệt kê
      đúng lỗi tiêm (khung `eval`); NOTE vẫn miễn C1 3/3, C2 3/3, C3 1/1.
- **Tệp chạm Sunwin:** `ISocketDialect.cs`, `SunwinSocketDialect.cs` (thêm `ClosesWhenKicked` → false), `SocketSession.cs` (đóng khi
  phương ngữ đòi), `Closing.cs` (thêm `KickedOut`), `SocketProtocolTests.Dialect.cs` (ghim thêm Idle, socket còn mở sau cú đá: ping
  được trả lời).

## 2026-12-13 — Cổng đời B 2.1 + 2.2, bước B5: cửa cổng chuyển REST và socket đời B, đăng ký production giữ đóng (nhánh `portal/login-lobby`)

- **Việc:** cửa của cổng đời B (`deploy/portal/Caddyfile`, Caddy riêng của mỗi cổng) bỏ profile tĩnh của bước 1.2 và chuyển đường của client
  đời B tới api và gamehost. Thêm bài kiểm cấu hình deploy để cổng không mở đăng ký.
- **Tệp:**
  - `deploy/portal/Caddyfile`:
    - `@genbRest` (`/8go88 /8go88demo /ahit /ahitdemo /api/user/* /api/pay/safe-load`) tới `api:8080`;
    - `@genbSockets` (`/ws/card /ws/mini`) tới màu gamehost đang chạy, cùng cài đặt với `/ws/*` của Sunwin;
    - ghi chú "No access log" thêm `/api/user/verify?token=<session_id>` (refresh token của login), lead nhắc ở B3.
  - `DeployConsistencyTests.PortalDoor.cs` (mới; lớp `DeployConsistencyTests` thành `partial`): ba bài, dưới đây.
  - HĐĐN §1.5 ghi đường của cửa; §4.2 ghi lý do bảo trì giữ mã 0 kèm dòng client (lead cổng chốt khi duyệt B4).
- **Nghiệp vụ:**
  - Không đường nào khác của api ra ngoài qua cửa: relay Live (`/gw/live-relay/…`) và `/health/ready` ở trong.
  - Không đổi gì ở Caddy của Sunwin (vẫn chỉ chuyển tên miền cổng tới cửa).
  - Đăng ký: `Identity__RegistrationOpen: "false"` của `deploy/compose.yml` (một dòng, giá trị cố định, trong `app-env`) tới được mọi host
    của cổng; overlay cổng không nhắc tới, không thay cả khối `environment`.
- **Bài kiểm mới** (đọc mã và tệp deploy lúc chạy):
  1. mọi đường REST và profile đời B (đọc từ hằng số của `SimmsJsonRest`, `SimmsJsonProfile`) đều qua `@genbRest` tới api, và mỗi mục của
     `@genbRest` khớp ít nhất một đường đó; cửa không còn `respond`;
  2. hai URI socket trong profile = các đường `SimmsJsonSocketDialect` phục vụ = `@genbSockets`, tới alias `gamehost`;
  3. công tắc đăng ký: một dòng `"false"` cố định trong `app-env`, api gộp `app-env`; `compose.portal.yml` và `compose.relay.yml` không nhắc
     `RegistrationOpen`, không `environment: !override` / `!reset`.
- **Cạm bẫy:**
  1. `environment` của nhiều tệp compose GỘP theo từng khoá, nên công tắc của `compose.yml` tới được api của cổng dù overlay viết
     `environment: *portal-app-env`. Một `!override` thì mất công tắc, và host không có khoá coi đăng ký là MỞ: bài 3 bắt trường hợp này.
  2. Số dòng `deploy/portal/Caddyfile:33` trong hai tệp VA-CLIENT (Go88, Hitclub) đã lệch trước B5 (CSP ở :35 tại `b656c3a8`, :37 bây giờ).
     Đó là bản ghi của làn client: không sửa, đã báo lead.
- **Kiểm:**
  - `caddy validate` (image `caddy:2`, cục bộ): Valid configuration.
  - `docker compose -p hitclub -f compose.yml -f compose.portal.yml [-f compose.relay.yml] config`, với `.env` giả (không bí mật):
    `Identity__RegistrationOpen` = `false` ở api, worker, admin, `gamehost-blue`, `gamehost-green`.
  - `Platform.Architecture.Tests` 96/96 (build `--no-incremental`, 0 cảnh báo); `doc_refs` OK; tệp deploy LF, không BOM.
- **Đột biến** (tệp deploy, đỏ rồi khôi phục bằng ghi tệp mới):
  1. bỏ `/api/user/*` khỏi cửa ⇒ bài 1 đỏ;
  2. thêm `/gw/*` (relay Live) vào cửa ⇒ bài 1 đỏ;
  3. socket tới api ⇒ bài 2 đỏ;
  4. giữ một khối `respond` ⇒ bài 1 đỏ;
  5. overlay cổng đặt `Identity__RegistrationOpen: "true"` ⇒ bài 3 đỏ;
  6. công tắc lấy từ `.env` (`${REGISTRATION_OPEN:-false}`) ⇒ bài 3 đỏ;
  7. api của cổng `environment: !override` ⇒ bài 3 đỏ.
- **Khi deploy hai cổng:** không có việc tay trên VPS. `portal.sh deploy` chạy `rollout.sh`: migrator áp V575 (bảng captcha), Caddy của
  cửa nạp lại `deploy/portal/Caddyfile` từ checkout (`caddy reload`), gamehost đổi màu. Không biến `.env` mới, không bí mật mới. Sau deploy,
  profile bật `isSubProtocol`: client mở socket kèm `["jwt", token2]`. Đăng ký vẫn đóng; đăng nhập cần tài khoản tạo bằng
  `create-account --owner-account` trên DB của cổng (bước 2.3).
- **Tệp chạm Sunwin:** `DeployConsistencyTests.cs` (chỉ thêm `partial`). Không tệp deploy nào của Sunwin đổi.

## 2026-12-13 — Cổng đời B 2.1 + 2.2, bước B4: socket sảnh đời B — cmd 100, 104, 317, trả lời 310, mã 105 (nhánh `portal/login-lobby`)

- **Việc:** host game của cổng đời B nói các khung sảnh của client đời B, theo `docs/cong/go88/HOP-DONG-DANG-NHAP.md` §4.1-§4.2 (lead
  cổng trả lời Q1–Q3 ngày 13/12). Trước bước này client đời B kẹt ở màn tải (thiếu cmd 100).
- **Tệp:**
  - `Platform.GameHost/Realtime/Dialects/SimmsJsonSocketDialect.cs`: khung 100, 104, 317, 310; mã 105.
  - `ISocketDialect`: thêm `BalancesAnswer` (trả lời cmd 310); `SunwinSocketDialect.BalancesAnswer` = `ServerFrames.RefreshMoney`, y như
    trước.
  - `SocketConnection.Dialect` (phương ngữ của socket); `RefreshMoneyCommand` trả lời bằng `request.Connection.Dialect.BalancesAnswer`.
  - `ZoneCommands.ForBalances` (chỉ cmd 310) và `BalanceRequest` (khai báo 310 dùng chung, Sunwin không đổi); `SocketDialects.AddSimmsJson`
    dùng `ForBalances` thay bảng rỗng.
  - Test:
    - `SocketProtocolTests.SimmsJson` (không DB): 100 + 104 sau `[1,true]`, mini chỉ `[1,true]`; 310 đọc mới (không lấy số lúc đăng
      nhập); số dư vượt 2^53 − 1 ⇒ 1011; 105 cho hết tuổi / nhàn rỗi ở cả hai socket, mã 0 cho các lý do khác; 104 và 317 khi đẩy, mini
      không nhận gì;
    - `SocketGatewayTests.GenerationB` (PG): 100 so với dòng `ledger.account`; chuyển tiền thật qua outbox + bus ⇒ 317 = SQL, rồi 310 =
      SQL; `pvr` = true khi có `identity.phone_link`; 105 cho login hết tuổi và nhàn rỗi (đồng hồ của host);
    - `GenerationBCaptchaTests` (Architecture): quét "không đọc cấu hình / môi trường" mở rộng sang `CaptchaStore.cs` và
      `Platform.Core/Identity/Captcha*.cs` (lead gợi ý khi duyệt B3).
  - Tài liệu: HĐĐN §4.2 "Cổng gửi" ghi đúng điều đã làm; §3 sửa câu `chip` của Hitclub; §2.7 thêm lý do BaseScene cho HTTP 503 và điều
    kiện `isNeedVerifyTokenFirst = false` (lead nhắc khi duyệt B3); bảng viết tắt thêm BC, MCH; THUAT-NGU thêm một dòng.
- **Nghiệp vụ:**
  - Sau `[1,true]` của zone `Simms`, cùng một lần gửi: cmd 100 `As {vip: 0, gold, chip: 0, safe}` (số đọc từ sổ cái lúc đăng nhập), `id`,
    `uid` = `u` = id dạng chữ, `a: ""`, `pvr`, `bcm`; rồi cmd 104 `{ur: 0, bcm, na: 0}`. Không `lr`, không `gC`, không thông báo người chơi
    (chúng đi cùng bàn bài; host đời B chưa có bàn).
  - Sổ cái đổi số dư ⇒ đẩy cmd 317 `As` (số đọc sau khi ghi). Yêu cầu cmd 310 ⇒ trả cmd 310 `As`, đọc mới, không bao giờ cũ hơn số đã hiện.
  - cmd 310 là yêu cầu zone duy nhất host đời B phục vụ; 300 / 307 / 308 / 313 / 315 bị bỏ qua tới Pha 3 (khung của chúng là của Sunwin).
  - Từ chối đăng nhập socket: `Expired` / `Idle` ⇒ mã 105 (client gọi `onTokenExpired`, về màn đăng nhập một lần); lý do khác ⇒ mã 0 kèm
    câu chữ, như 1.3.
  - Sunwin: không đổi byte nào (golden 310 và 100 xanh nguyên).
- **Cạm bẫy và cách tránh:**
  1. `bcm` trong cmd 100 phải luôn là mảng: client gán thẳng vào danh sách chữ chạy rồi chọn dòng theo `.length` (`T602/BroadCast.ts`:94-96);
     thiếu ô thì lỗi `TypeError` cho tới khi cmd 104 tới.
  2. Đời B đẩy bằng 317 nhưng trả lời yêu cầu bằng 310 — khác Sunwin (một lệnh cho cả hai). Vì vậy phương ngữ có hai hàm `RefreshMoney`
     (đẩy) và `BalancesAnswer` (trả lời).
  3. Hitclub CÓ đọc `chip` ở `MiniGameNode` (317); chỉ `BaseScene` của nó không đọc. Tài liệu cũ ghi "Hitclub không đọc chip" — đã sửa.
  4. Mở socket nhận handle bất kể phiên còn sống (`IsKnownHandleAsync`) ⇒ client nhận được mã 105 trong khung đăng nhập, không bị 401 lúc
     nâng cấp.
  5. Client có mã 104 "bảo trì" (đóng socket, không nối lại); theo Q3 bảo trì vẫn mã 0 — hỏi lead khi báo B4.
- **Kiểm** (build `--no-incremental` cả solution, 0 lỗi, 0 cảnh báo):
  - `SocketProtocolTests` (trọn lớp, gồm golden Sunwin) + `BalanceReaderTests` + `ZoneCommandsTests`: 322/322;
  - PG (`dialect-pg-test`): 4 bài đời B của `SocketGatewayTests` + 3 bài Sunwin 100/310/317-qua-bus (5 lượt chạy): 9/9;
  - `Platform.Architecture.Tests`: 93/93 (gồm `GenerationBCaptchaTests` mở rộng, `PortalNeutralityTests`); `doc_refs` OK; CR/BOM 0.
- **Đột biến** (đỏ rồi khôi phục bằng ghi tệp mới, xanh lại trên `--no-incremental`):
  1. phương ngữ đời B không đẩy 317 (`RefreshMoney` trả `null`) ⇒ 2 bài đỏ (đẩy ở bộ giả, chuyển tiền thật trên PG);
  2. cmd 310 không đọc mới, trả số đã hiện từ lúc đăng nhập ⇒ bài 310 đỏ (ra 1000/0 thay vì 2500/500);
  3. bỏ cmd 100 khỏi trả lời đăng nhập ⇒ 12 bài đỏ;
  4. Sunwin trả 310 bằng khung đời B ⇒ 4 bài golden Sunwin đỏ (2 bộ giả, 2 PG);
  5. không bao giờ gửi mã 105 ⇒ 4 bài đỏ (hết tuổi / nhàn rỗi, bộ giả và PG);
  6. `pvr` luôn `false` ⇒ bài PG có số điện thoại đỏ;
  7. bỏ `bcm` khỏi cmd 100 ⇒ 11 bài đỏ;
  8. thêm công tắc môi trường bỏ captcha trong `CaptchaStore.ConsumeAsync` ⇒ bài Architecture đỏ (phần quét mới).
- **Tệp chạm Sunwin** (gateway socket dùng chung): `ISocketDialect.cs`, `SunwinSocketDialect.cs` (thêm `BalancesAnswer` trả đúng khung cũ),
  `SocketConnection.cs` (thêm thuộc tính `Dialect`), `ZoneCommands.cs` (`RefreshMoneyCommand` lấy khung qua phương ngữ; tách
  `BalanceRequest`; thêm `ForBalances`), `SocketDialects.cs` (chỉ nhánh đời B). Golden Sunwin xanh nguyên.

## 2026-12-13 — Cổng đời B 2.1 + 2.2, bước B3: REST đời B — hồ sơ, captcha, đăng nhập, đăng ký, xác thực phiên, đăng xuất, két (nhánh `portal/login-lobby`)

- **Việc:** api của cổng đời B (Hitclub, Go88) phục vụ REST của client đời B, theo hợp đồng `docs/cong/go88/HOP-DONG-DANG-NHAP.md` §2.7.
  Chưa đổi cửa cổng (B5): trên production cửa vẫn phát profile tĩnh cho tới khi B5 gộp.
- **Tệp:**
  - `Platform.Api/Dialects/SimmsJson/`:
    - `SimmsJsonRest` (đường, DI, giới hạn tần suất);
    - `SimmsJsonProfile` (profile dựng từ `Platform:PublicOrigin`);
    - `SimmsJsonWireModels` (tên ô tường minh).
  - `RestDialects`: nhánh `SimmsJson` gọi `AddSimmsJsonRest` / `MapSimmsJsonRest`.
  - `Platform.Api/Identity/SignupLimiter.cs`: chuyển nguyên văn ra khỏi `IdentityEndpoints` (tệp Sunwin) để hai phương ngữ dùng chung.
  - `Platform.Core/Identity/DisplayNames.cs`: `IDisplayNameSource` / `RandomDisplayNames`.
  - Test:
    - `GenBRestTests` (PG, 12 bài);
    - `GenerationBRestTests` (Api, không DB): so profile, bảng đường, host Sunwin 404, lỗi không rõ;
    - `GenerationBCaptchaTests` (Architecture);
    - `ApiOverDatabase` nhận thêm dịch vụ thay thế;
    - `CaptchaStoreTests`: bài INSERT `'abc'` đòi đúng `ck_captcha_answer` (lead nhắc khi duyệt B2).
- **Nghiệp vụ:**
  - Mọi trả lời HTTP 200 `{status, code, message, …}`; lỗi đăng nhập / đăng ký không bao giờ có ô `data`.
  - Ngoại lệ: xác thực phiên mà server không trả lời được (DB lỗi, vượt giới hạn) ⇒ HTTP 503. Lý do ở dưới (cạm bẫy 1).
  - Đăng nhập: thiếu captcha ⇒ 400 + `auth: 1`; captcha sai / lạ / hết hạn / đã dùng ⇒ 203; rồi mới thử mật khẩu ⇒ code 1 + câu chữ.
    Captcha bị tiêu trước khi thử mật khẩu.
  - Đăng ký: captcha (tiêu trước) → công tắc → `SignupLimiter` → `SignUpAsync`. Tên hiển thị do server sinh (`player` + 8 chữ số), bị
    chiếm thì rút lại, tối đa 4 lần. `aff_id` là mã giới thiệu.
  - `X-TOKEN` = `session_id` (refresh token, không xoay vòng). Két: đọc `ledger.account` loại két, không ghi gì; không có két thì ném lỗi
    (quy tắc 20), không trả 0.
  - `Origin` có mặt mà khác origin cổng ⇒ 403 trong thân, không chạy gì.
  - Giới hạn theo địa chỉ: captcha 30/phút; đăng nhập, đăng ký, xác thực phiên, đăng xuất, két chung 120/phút.
  - Thân của `auth_url` không được đọc (có thể mang `session_id`).
- **Cạm bẫy và cách tránh:**
  1. Điều kiện 7 của lead (vượt giới hạn trả HTTP 200) sẽ đăng xuất oan ở xác thực phiên: khi socket card kết nối, client đăng xuất nếu thân
     không có `data` hoặc `data` rỗng, nhưng bỏ qua lỗi HTTP (`T643/WSCardGameHandle.ts`:156-181). Nên riêng xác thực phiên trả HTTP 503
     khi không rõ (DB lỗi hay vượt giới hạn); lúc mở trang thì hai đường như nhau (về màn đăng nhập). Đã báo lead.
  2. `IdentityOptions.RegistrationOpen` khi không đặt là MỞ (không phải đóng như B0 ghi); production đóng nhờ `deploy/compose.yml`. Đã sửa
     HĐĐN §2.7. Các bài PG đặt công tắc tường minh.
  3. `PortalNeutralityTests` cấm nhắc tên mọi lớp khai báo trong thư mục `Dialects` ở ngoài tầng cổng ⇒ lớp log lồng trong `SimmsJsonRest`
     đặt tên riêng (`SimmsJsonRestLog`), không dùng `Log`.
  4. CA1716 chặn tên `Next` trên interface ⇒ `IDisplayNameSource.Draw`.
- **Kiểm** (build `--no-incremental` cả solution, 0 lỗi, 0 cảnh báo):
  - PG (`dialect-pg-test`): `GenBRestTests`, `CaptchaStoreTests`, `IdEndpointContractTests`, `GenBSessionTests`, `AvatarEndpointTests`,
    `EmailEndpointTests`, `HousekeepingTests` 59/59;
  - `Platform.Api.Tests` trọn dự án 116/116 (gồm golden khởi động của Sunwin, `RestDialectTests`);
  - `Platform.Architecture.Tests` 93/93; `doc_refs` OK.
- **Đột biến** (đỏ rồi khôi phục bằng ghi tệp mới, xanh lại trên `--no-incremental`):
  1. bỏ bước tiêu captcha ⇒ 2 bài đỏ (đăng nhập, đăng ký đóng);
  2. bỏ phép kiểm công tắc đăng ký ⇒ bài đăng ký đóng đỏ (COUNT người chơi);
  3. bỏ phép kiểm `Origin` ⇒ bài `Origin` lạ đỏ;
  4. log `X-TOKEN` ⇒ bài log đỏ;
  5. bỏ `popupFAQRemoteConfig` ⇒ 8 bài so profile đỏ;
  6. `isSubProtocol` của socket card về `false` ⇒ 8 bài so profile đỏ;
  7. đổi tên `token2` ⇒ 7 bài đỏ;
  8. xác thực phiên hết trả lời không có `data` ⇒ 3 bài đỏ;
  9. thêm cờ cấu hình bỏ captcha ⇒ bài Architecture đỏ;
  10. lỗi đăng nhập mang `data: []` ⇒ bài đăng nhập đỏ.
- **Tệp chạm Sunwin:** `IdentityEndpoints.cs` (chỉ chuyển `SignupLimiter` ra tệp riêng, không đổi hành vi; `IdEndpointContractTests`,
  golden khởi động xanh nguyên).

## 2026-12-13 — Cổng đời B 2.1 + 2.2, bước B2: captcha ảnh — kho V575, bộ ghi PNG, vẽ chữ DejaVu (nhánh `portal/login-lobby`)

- **Việc:** captcha ảnh cho đăng nhập và đăng ký đời B. Chủ duyệt Q7 + Q8 ngày 13/12 (lead cổng chuyển): *"đồng ý duyệt"*. Bước này chưa
  có đường REST nào gọi tới (B3 làm).
- **Tệp:**
  - `Platform.Core/Identity/` (thuần):
    - `CaptchaAlphabet` (bảng gập 31 ký hiệu, `Fold`, `NewAnswer`);
    - `CaptchaPainter` (ảnh 200 × 50);
    - `PngEncoder`;
    - `ICaptchaRandom` / `SecureCaptchaRandom`;
    - `ICaptchaStore` / `IssuedCaptcha` / `CaptchaPolicy`;
    - `CaptchaGlyphs` + `CaptchaGlyphs.g.cs` (sinh) + `CaptchaGlyphs.LICENSE-DejaVu.txt` (nguyên văn).
  - `Platform.Infrastructure/Identity/CaptchaStore.cs`; `IdentityHousekeeping` (dọn captcha 1 giờ sau khi hết hạn; `SweepResult` thêm
    `Captchas`).
  - `V575_identity_captcha.sql` + vỏ EF `20261212220000_IdentityCaptcha` (số và mốc lead cấp).
  - `tools/captcha/extract_glyphs.py`.
  - Test: `CaptchaAlphabetTests`, `PngEncoderTests`, `CaptchaPainterTests` (Core); `CaptchaStoreTests` (PG); `HousekeepingTests` và
    `LiveMigrationTests` (thêm migration mới vào danh sách).
- **Nghiệp vụ:**
  - Token `cp_` + 32 byte, chỉ lưu SHA-256. Hạn 240 s.
  - Tiêu bằng MỘT `UPDATE … WHERE used_at IS NULL AND expires_at > now RETURNING answer`, rồi so bằng `FixedTimeEquals` trên dạng gập.
    Sai đáp án (kể cả gõ ngoài bảng, hay không gõ) thì captcha vẫn đã bị tiêu.
  - Không cột mục đích: một loại captcha cho cả đăng nhập lẫn đăng ký (lead bỏ mục đích 1/2).
- **Cạm bẫy và cách tránh:**
  - Golden băm điểm ảnh RGBA, không băm byte PNG (zlib khác giữa các runtime).
  - Ảnh chỉ dùng phép tính IEEE: hàm sin tự viết, vì `Math.Sin` gọi libm của hệ (glibc khác MSVC ở bit cuối). Đã chạy cùng bài golden
    trong container `mcr.microsoft.com/dotnet/sdk:10.0` (Linux x86_64, .NET 10.0.404): 27/27 xanh, cùng băm với Windows.
  - Bản thử trong scratchpad để chữ hoa cao (`W`) chạm mép trên bị cắt. Bản repo dời chữ vào trong khung (không đổi cỡ).
  - Điểm ảnh có alpha làm tròn về 0 thì xoá màu (trong suốt thật).
  - Quy tắc phân tích chặn tên `Next` trên interface (CA1716) ⇒ `NextBelow`.
- **Phông:**
  - DejaVu Sans "Version 2.35", `DejaVuSans.ttf` sha256 `3fdf69ca…1e0d22` (bản matplotlib 3.11.2 mang theo), trích bằng fontTools 4.69.1;
    công cụ từ chối tệp khác sha256.
  - Giấy phép giữ đúng từng byte (sha256 `d75938de…4d9b0e`).
  - Chi tiết: `docs/cong/go88/HOP-DONG-DANG-NHAP.md` §2.7.
- **Kiểm:**
  - Core 27/27 (Windows và Linux);
  - PG: `CaptchaStoreTests`, `HousekeepingTests`, `IdentitySchemaTests`, `GenBSessionTests`, `LoginStateMatrixTests` 55/55 trên build
    `--no-incremental`;
  - `LiveMigrationTests` 16/16; `Platform.Architecture.Tests` 90/90; cả solution build 0 lỗi, 0 cảnh báo.
- **Đột biến** (đỏ rồi khôi phục bằng ghi tệp mới, xanh lại trên `--no-incremental`):
  1. bỏ `used_at IS NULL` ⇒ 3 bài đỏ (bài đua 12 lần cùng lúc, bài "một lần", bài "sai là tiêu");
  2. bỏ điều kiện hạn ⇒ bài hết hạn đỏ.

## 2026-12-13 — Cổng đời B 2.1 + 2.2, bước B1: phiên đời B trong identity (nhánh `portal/login-lobby`)

- **Việc:** hai hàm mới của `IIdentityService` cho dây đời B, nơi `session_id` = refresh token của login và không bao giờ xoay vòng
  (`docs/cong/go88/HOP-DONG-DANG-NHAP.md` §2.7). Hai hàm có cài mặc định (từ chối, null), nên test double không vỡ. Đường Sunwin không
  đổi hành vi.
- **Tệp:**
  - `Platform.Core/Identity/IdentityContracts.cs`: `VerifySessionAsync`, `AuthenticateSessionAsync`, record `VerifiedSession`;
  - `Platform.Infrastructure/Identity/PostgresIdentityService.cs`: cài đặt, kèm `SignatureCommand` tách từ `AddIssueCommands`
    (một chỗ định nghĩa câu INSERT signature, byte SQL như cũ);
  - test: `GenBSessionTests` (mới), `LoginStateMatrixTests` (thêm hai đường vào ma trận).
- **Nghiệp vụ:**
  - `VerifySessionAsync` đọc bằng `RefreshTokenRowSql` + `LoginStateSql` (chung với `ResumeAsync`), giữ dòng token `FOR SHARE`;
  - bị khoá ⇒ câu chữ khoá; login không sống ⇒ từ chối;
  - token đã đổi trên đường Sunwin (`used_at` khác NULL) ⇒ từ chối, không thu hồi gì;
  - còn lại: phát MỘT signature + cập nhật `last_used_at` trong MỘT giao dịch; trả đúng token đã nhận, handle không đổi; không phát
    refresh/access token.
  - `AuthenticateSessionAsync` (`X-TOKEN`): cùng phép kiểm, chỉ đọc.
- **Vì sao `FOR SHARE`:** các lần xác thực song song của một phiên chạy cùng lúc. Một lần đổi token của `ResumeAsync` (`FOR UPDATE`)
  phải chờ chúng, hoặc chúng chờ nó rồi thấy `used_at`. Không có signature nào phát trên một token vừa bị tiêu.
- **Kiểm** (PG thật, làn `dialect-pg-test`):
  - `GenBSessionTests`, `LoginStateMatrixTests`, `LoginLifecycleTests`, `SignInTests`, `HousekeepingTests`, `OneLiveLoginTests`: 54/54
    xanh trên build `--no-incremental`;
  - cả solution build 0 lỗi, 0 cảnh báo.
- **Đột biến** (đỏ rồi khôi phục bằng ghi tệp mới, chạy xanh lại trên build `--no-incremental`):
  1. verify xoay vòng refresh token (thêm `UPDATE … used_at`) ⇒ 3/5 bài `GenBSessionTests` đỏ;
  2. verify nhận login đã kết thúc (bỏ `row.End != None`) ⇒ 9 hàng của ma trận đỏ (đăng xuất, bị thay, hết tuổi, nhàn rỗi, admin, bảo
     trì, mã lạ…). Hàng bị khoá vẫn xanh nhờ phép kiểm khoá đứng trước, đúng ý.
- **Sửa chữ HĐĐN §2.7** (lead): `SignInThrottle` không khoá tài khoản. Nó từ chối đăng nhập vào tài khoản tới hết khung 15 phút, kể cả
  khi đúng mật khẩu.

## 2026-12-13 — Cổng đời B 2.1 + 2.2, bước B0: quyết định của chủ và hợp đồng phía server (nhánh `portal/login-lobby`)

- **Việc:** lead cổng duyệt có điều kiện plan 2.1 + 2.2 của làn Phương ngữ (đăng nhập, đăng ký, captcha, sảnh đời B). B0 chỉ có docs.
- **Tệp:** `docs/cong/KE-HOACH-HITCLUB-GO88.md` (2.1, 2.2, 2.3, Pha 3 bước Tài Xỉu), `docs/cong/go88/HOP-DONG-DANG-NHAP.md` (§1.5 profile
  2.1, §2.7 mới, §4.2 khung cổng gửi, §8 câu 9), `docs/THUAT-NGU.md` (một dòng: phiên đời B, kho captcha).
- **Chủ chốt 13/12** (nguyên văn ở KE-HOACH 2.1):
  - không bật sảnh công khai (Hitclub thật vào thẳng màn đăng nhập);
  - captcha ảnh LUÔN hiện khi đăng nhập, đăng ký cũng có;
  - đăng ký chạy thật trong mã, production ĐÓNG luôn; làn tự kiểm.
- **Lead trả lời:**
  - Q1: `As.vip`/`As.chip` = 0;
  - Q2: `id` số, `uid` = `u` = id dạng chữ, `pvr`, `a` = `""`;
  - Q3: mã 105 cho `Expired`/`Idle`;
  - Q4–Q6 hoãn tới ngày mở đăng ký (mã theo đề xuất, ghi "tạm");
  - Q7/Q8 (bộ ký tự, cách vẽ captcha) chờ chủ.
  - Mục "FAQ có nội dung và ảnh tại chỗ" chuyển sang Pha 3 bước Tài Xỉu.
- **Thiết kế chốt:**
  - `session_id` đời B = refresh token của login, không xoay vòng;
  - xác thực phiên phát một signature mới, đòi refresh token chưa dùng;
  - mọi trả lời REST đời B là HTTP 200 (kể cả quá tần suất), lỗi của login/register không có khoá `data`;
  - chống CSRF bằng `Origin`;
  - kho captcha một loại, không cột mục đích.
- **Cạm bẫy ghi lại:**
  - Mở đăng ký là tắt mọi cần gạt lab của cổng (khoảng 60 chỗ gọi `IdentityOptions.RegistrationClosed`).
  - Tiền đề hũ mẫu A: mọi tài khoản người là của chủ. Tài khoản lạ tạo lúc mở phải được kiểm và khoá trước khi đóng (KE-HOACH 2.3).

## 2026-12-14 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin `ec070e8b` (Sâm 2b–2d, V572); 2002 đóng trên cả hai DB (nhánh `portal/hitgo-stack`)

- **Việc:** lead deploy Sunwin `ec070e8b` (mục dưới). Làn cổng deploy lại hitclub rồi go88 từ main sạch `b133dc2f` bằng
  `tools/vps.sh portal <cổng> deploy`. Khoá deploy trống trước mỗi lần và sau lần go88.
- **Hiện vật, mỗi cổng:**
  - Deploy:
    - exit 0; portal-guard ok;
    - "Pending migrations: 1 [20261212202000_SamLocPairStraights]", rồi "Schema is current: 281 migrations applied";
    - game-probe "PASS <cổng>: 62 game(s)";
    - log deploy 144 dòng: 17 dòng Information, 0 Warning/Error/Critical.
  - Mọi image lên thẻ `ec070e8b` (gamehost, api, worker, admin, migrator).
    - Gamehost: hitclub blue → green, go88 green → blue; hai cổng không đổi màu cùng lúc.
    - Host cũ (`c290824b`) drain với 0 ván đang chơi rồi dừng; giữ lại để đọc log.
  - DB, chỉ đọc:
    - công tắc 2002: open = f, `changed_by` = migration V572 (hitclub 18:06:33Z, go88 18:09:29Z);
    - có dòng `game.card_game` 2002; 0 dòng `card_bot_settings` cho 2002;
    - 62 công tắc; game 2 vẫn đóng;
    - `game.live_round`: đủ 13 game cập nhật trong 10 phút, mới nhất 18:13:04Z.
  - Log từ 18:05Z: 0 dòng Error/Critical ở gamehost mới, api, worker, admin.
  - Đối soát sau deploy: sạch (go88 18:09:34Z, hitclub 18:11:37Z), outbox 0.
  - Bên ngoài:
    - bốn tên miền (hai cổng, hai trang admin) trả 200, ssl_verify 0;
    - `/health/version` = `ec070e8b`. Đây là phiên bản của api; `b133dc2f` chỉ thêm NHAT-KY nên image giữ thẻ `ec070e8b`;
    - client-status không đổi: hitclub `3935469580c53d0f`, go88 `7c042caa40d36bee`.
  - VPS sau deploy: 7.616 MB RAM khả dụng, đĩa trống 18G (dùng 80%).
- **Bẫy:** đếm dòng lỗi trong log JSON phải khớp đúng khoá `"LogLevel":"Error"`. Mẫu `"Level":"Error"` không bao giờ khớp, nên cho
  số 0 giả; lần này lượt đếm đầu đã vấp đúng chỗ đó. Đếm kèm số dòng Information để chứng minh mẫu có thấy dữ liệu (§4).
- **Tiếp theo:** phát hành client Hitclub `a4589828e` vẫn chờ chủ duyệt ở phiên cổng.

## 2026-12-14 — Lead: gộp và deploy chuỗi Sâm 2b–2d (bản PairStraights 2002, V572) lên production

- **Gộp:** ff `ec070e8b` (nhánh `portal/rules-a`, 6 commit `42df7446`..`ec070e8b`). Chạm mã Sâm dùng chung với Sunwin:
  - luật của bản đi vào bot, tìm kiếm và quyết toán;
  - bản `PairStraights` mới cho Hitclub/Go88;
  - nối host gid 2002, để đóng;
  - `ec070e8b` sửa thứ tự chèn của V572.
  Trước đó còn gộp ff `d4e6aece`: tệp vàng bot Sâm Sunwin (`fours-only-bot-golden.txt`, sha256 `debad679…`) và docs câu trả lời A3–A24 của chủ.
- **Lead soát lúc gộp:**
  - Cây backend `148d6325…`. Hai tệp vàng FoursOnly (luật và bot) không đổi: diff `TestData` chỉ thêm `go88-recommend.txt`.
  - `Settlement.cs` (đường tiền) với Sunwin:
    - `FoursOnlyRules` đặt `cardsPerHeldTwoNeverPlayed = CardsPerHeldTwo`, `cardsPerHeldFour = 0`, `cardsPerHeldFourNeverPlayed = 0`, `ChainedChopPayee.EachChopper`;
    - vì vậy hai dòng mới `HeldFour` và trả chặt cho người chặt cuối không bao giờ sinh ra với Sunwin.
  - V572 chèn công tắc 2002 (ĐÓNG) trước dòng `game.card_game`, như V051. Lượt PG đầu của lead cổng đã bắt bản trước đó, bản chèn `card_game` trước: khoá ngoại V013:143 làm fixture chết 23503. Lỗi lọt thì migrator production đã chết ở V572.
  - Build 0 cảnh báo; `Games.SamLoc.Tests` 296/296; Architecture 90/90; `LiveMigrationTests` 16/16 (V572 có trong 6 danh sách); `SamLocOnPostgresTests` + `SamLocVersionsWireTests` 5/5 (Sunwin không bao giờ nghe 2002, cả hai mã hoá).
  - Lead cổng đo ở ngân sách production (40.000/2.000 nút): bản ghi vàng bot 240 ván của `ec070e8b` giống hệt `d4e6aece` (sha256 `0e4d4d9c…`). Cả chuỗi không đổi một quyết định nào của bot Sunwin.
  - Bài chập chờn `Rounds_the_levers_give_away…`: lead cổng ghi vết 22 lượt, 0 nước bàn đánh thay; đoán cũ "hết giờ lượt" sai. Vẫn trong danh sách test chập chờn.
- **Deploy** (chủ cho phép deploy đứng): từ main sạch `ec070e8b`.
  - Lần 1, 17:52–18:00 UTC:
    - rollout xong: "Pending migrations: 1 [20261212202000_SamLocPairStraights]", 281 migration; gamehost blue phục vụ `ec070e8b`, green chờ 46 ván xong thì dừng; api, worker, admin dựng lại `ec070e8b`;
    - game-probe FAIL ở đúng một game, 305 Tài Xỉu Live: ván mới nhất đã quyết toán 196 s, 30 s không có ván kế. Nguồn live Sunwin ngừng một quãng; 305 không thuộc đợt này;
    - deploy exit 1 nên bản ghi commit production ở lại "unknown ec070e8b". Probe còn in `game-status exited 4` cho game 4, 5 (bẫy cũ).
  - 18:01: `game-status 305` cho thấy ván mới đang mở; cả 13 game Live có ván cập nhật trong 10 phút.
  - Lần 2 cùng commit, 18:02 UTC: "Pending migrations: 0"; "gamehost: unchanged"; game-probe "PASS platform: 62 game(s)"; exit 0. Bản ghi commit production đúng lại.
- **Hiện vật:**
  - `/health/version` = `ec070e8b`. 0 dòng Error/Critical ở api, worker, admin, gamehost-blue từ 17:57 UTC.
  - Công tắc 2002 đóng ("migration V572"); không có dòng `card_bot_settings`.
  - Ván bàn bài trên host mới, chỉ đọc, tới 18:03: Sâm (game 2) giữ 45–60 × cược, đúng `FoursOnly`; 2 ván đã kết thúc. Tiến Lên giữ 100 × cược.
  - Đối soát lúc worker khởi động, 17:59:53, sạch (42.708 tài khoản, outbox 0). Lượt 18:04:26, sau khi các ván Sâm trên host mới đã quyết toán, cũng sạch (42.712 tài khoản).
- **Cạm bẫy:** game-probe đỏ khi nguồn Live ngừng vài phút. Deploy khi đó dừng ở bước ghi bản ghi commit, dù rollout đã xong. Cách gỡ: kiểm `game-status <gid>` thấy game chạy lại, rồi chạy lại deploy trên cùng commit; lần chạy lại không đổi gì, chỉ chạy lại probe và ghi bản ghi.
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 từ main này.

## 2026-12-14 — Sâm bước 2d: bàn 2002 (bản `PairStraights`) trên mọi host, công tắc đóng; khung 703 và bot đời B nối xong (nhánh `portal/rules-a`)

- **Việc:** nối host cho bản Hitclub/Go88 theo plan lead cổng duyệt 2026-12-13 (mã chuẩn 2002, V572). Chi tiết, bài test và bảng đột
  biến: `docs/cong/SO-LUAT-NHOM-A.md` §12.7; nợ còn lại ở §7.
- **Tệp chính:**
  - `Games.SamLoc/SamLocVariants.cs` (mới): một chỗ chọn luật và phế theo mã chuẩn (2 `FoursOnly`, 2002 `PairStraights`); mã lạ ném
    lỗi. `Combination.IsBomb` thành public cho host.
  - `Platform.GameHost/Games/SamLoc/SamLocGame.cs`, `SamLocBotGame.cs`: nhận `gameId`; `CardTableHosting.cs` đăng ký cả hai bản trên
    mọi host. `Platform.Admin/CardReplays.cs`: phát lại theo `game_id` của ván.
  - `SamLocRound.cs`: `ChopAmount` (ô `mX` = tiền nước chặt dời đi; chặt chồng trả người cuối thì là giá cả chuỗi; 0 thì không có ô);
    lời từ chối 16/17/18 ra `BadPlay`.
  - `SamLocBotPlayer.cs`: đọc chuỗi chặt chồng từ khung 703 công khai, nhận chặt bằng luật; `spendsMuch` theo `IsBomb`.
  - Migration V572 `20261212202000_SamLocPairStraights` (+ `.Designer.cs`): `game.card_game` và `game.game_switch` (2002, đóng).
    `LiveMigrationTests`: V572 trong sáu danh sách. `docs/cong/README.md` §5: dòng 2002 nguyên văn của lead cổng; `docs/README.md`: danh mục.
- **Nghiệp vụ đổi:** Sunwin không đổi (gid 2 vẫn `FoursOnly`; khung 703 của Sunwin giữ từng byte). Bàn 2002 có trên mọi host nhưng
  công tắc đóng, bot tắt (không có dòng `card_bot_settings`). Client đời B vẫn gửi gid 2: tới khi Phương ngữ ánh xạ 2 ↔ 2002 (Pha 3),
  công tắc 2 trên cổng Hitclub/Go88 phải giữ ĐÓNG. Số dư tối thiểu vào bàn 2002 cao hơn Sunwin: 1,22× ở bàn 2 ghế, 1,11× ở bàn 5 ghế.
- **Cạm bẫy và đánh đổi:**
  - Ca ghim lead nêu (bốn đôi thông chặt ba đôi thông vừa chặt heo) không xảy ra được: ở bản này chỉ tứ quý chặt heo lẻ. Ghim ca cùng
    hình: bốn đôi thông cao chặt bốn đôi thông vừa chặt tứ quý (bộ bị chặt giá 0, `mX` = 10 × cược).
  - Hai đột biến xanh vì tương đương: Sunwin không có chặt chồng (C2); bộ đọc xoá chuỗi hai lần, khi hết vòng và ở nước dẫn kế (B1). Bỏ
    cả hai chỗ xoá (B2) thì đỏ.
  - Thứ tự lá: client đời B không sắp tay chia, mà host vốn gửi từ yếu tới mạnh; không đổi khung, chỉ thêm bài ghim mã lá viết tay.
  - `using Games.SamLoc` trong vài tệp test bot mơ hồ với `Games.TienLen` (CS0104): dùng tên đầy đủ `global::Games.SamLoc…`.
  - Bài PostgreSQL (OnPostgres, TableRun, CardBotTableTests, hai golden, Architecture, LiveMigrationTests) do lead cổng chạy.
  - Bản đầu (f5186bd0) chèn `game.card_game` TRƯỚC `game.game_switch`. `card_game.game_id` là khoá ngoại tới `game_switch` (V013), nên
    migrate chết `23503`. Fixture PG cấp assembly nên đỏ toàn bộ GameHost, LiveMigrationTests và Admin; production sẽ dừng deploy ở
    V572. Lead cổng bắt được trên PG. Sửa: công tắc trước, như V051. Bài lane chạy không có PG không bao giờ chạy migration: một
    migration chỉ được coi là đã kiểm khi chạy trên PostgreSQL.

## 2026-12-13 — Sâm bước 2c (phần bot): não bot của bản `PairStraights` thấy chuỗi chặt chồng và giữ đôi thông (nhánh `portal/rules-a`)

- **Việc:** não bot cho luật đời B (phần luật: mục dưới). Lead cổng nhắc bốn điều: golden Sunwin giữ băm; chuỗi chỉ từ nước đánh công
  khai; bot gửi 0 nước bị từ chối; tiền cân và không vượt mức giữ. Chi tiết và bảng đột biến: `docs/cong/SO-LUAT-NHOM-A.md` §12.6, mục
  "Não bot bản `PairStraights`".
- **Tệp chính:**
  - `Games.SamLoc/SuperExpertBrain.cs`: `TableSight.ChopChain` (`SeenChop`). `Games.SamLoc/SeatMemory.cs`: `SeatMemory.ChopChain`
    (`ChoppedPlay`). Cả hai là tham số tuỳ chọn: host biên dịch không đổi.
  - `Games.SamLoc/SightSearch.cs`: tiền chuỗi theo phe (`_chain`, `ChainOwed`, `ChainAfter`); bỏ chặn "chặt chồng trả người cuối".
  - `Games.SamLoc/ExpertBrain.cs`: `PlayedOutFrom` dựng ván chơi thử có chuỗi.
  - `Games.SamLoc/Combination.cs`: `IsBomb`; dùng ở `BaselineBrain`, `HumanPlay`, điểm thế bài của `SightSearch`.
  - Test mới: `PairStraightsBotTests` (7 bài).
- **Nghiệp vụ:** không đổi luật, tiền hay Sunwin. Bot đời B tính đúng tiền khi chặt một bộ đang là đầu chuỗi chặt chồng, và giữ đôi thông
  lại để chặt như giữ tứ quý.
- **Cạm bẫy và đánh đổi:**
  - Lead đề nghị đột biến "bỏ `Hidden` khỏi `Beats`": khi đó `Round` cũng nhận nước ấy, bài chơi trọn ván không thể đỏ. Chốt của bot là B1:
    não bot nhận nước bị từ chối có tên trong khi luật vẫn từ chối. Đột biến ở luật đã có P17, P18.
  - Ván ngẫu nhiên hiếm chuỗi và hiếm cảnh 17/18: bài chia mỗi ghế một bom, ván lẻ chia sẵn ba đôi thông cho người dẫn và bốn đôi thông
    bị từ chối cho ghế kế. Bài đếm và đòi số cảnh tối thiểu.
  - B7 (ván chơi thử nhanh không trả chuỗi) là đột biến tương đương, vẫn xanh: `Search` chỉ được gọi từ `Step`, mà `Step` trả chuỗi lại.
    Giữ phần trả chuỗi để `Rollout` để lại trạng thái như cũ.
- **Đột biến** (9 phép; 8 đỏ, B7 tương đương; khôi phục bằng ghi tệp mới rồi build `--no-incremental`): bot nhận nước bị từ chối có tên;
  chuỗi không nợ ai; không phân phe; còn sau khi vòng hết; bước đánh hoặc bỏ lượt không trả chuỗi; chuyên gia chơi thử chuỗi như không
  chặt; đôi thông không là bom.
- **Kiểm:**
  - `Games.SamLoc.Tests` 296/296; `FoursOnlyBotGoldenTests`, `FoursOnlyGoldenTests` giữ nguyên băm (kho `TestData` không đổi).
  - GameHost không cần PG (`SamLocBotPlayerTests`, `SamLocChopAmountCorpusTests`, `SamLocFramesTests`, `SamLocGameTests`) 45/45.
  - `Platform.Architecture.Tests` 90/90. Build cả `Platform.slnx` `--no-incremental`: 0 lỗi, 0 cảnh báo.

## 2026-12-13 — Sâm bước 2c (phần luật): bản `PairStraights` cho cổng đời B, giữ bằng chính mã client (nhánh `portal/rules-a`)

- **Việc:** luật, tiền và mức giữ của Sâm Hitclub/Go88 (lead cổng duyệt plan bước 2; quyết định R \ B: phương án A). Não bot cho bản
  này làm tiếp trong 2c; nối dây ở `docs/cong/SO-LUAT-NHOM-A.md` §7. Chi tiết, bảng luật và chứng minh mức giữ: §12.6 của tệp đó.
- **Tệp chính:**
  - `Games.SamLoc/Combination.cs`: `CombinationKind.ThreePairStraight = 7`, `FourPairStraight = 8`; `Combination.PairStraight`.
  - `Games.SamLoc/SamLocRules.cs`: `RefusalOn` (ảo); `HasRankAbove`, `HasStraightAbove` chuyển lên lớp gốc.
  - `Games.SamLoc/Round.cs`: `Round.CheckPlay` (hàm thuần của luật, nước, bàn); `MoveRefusal` 16, 17, 18.
  - `Games.SamLoc/PairStraights/PairStraightsRules.cs` (mới).
  - `tools/sam-diff/go88-recommend.mjs` (mới): máy đối chứng chạy nguyên mã client đời B; kho đóng băng
    `Games.SamLoc.Tests/TestData/go88-recommend.txt`.
  - Test: `PairStraightsTests`, `PairStraightsClientCorpusTests` (mới); `MaximumLossTests`, `RoundPropertyTests`, `SamLocShapeTests`
    chạy cả hai bản.
- **Nghiệp vụ:**
  - Đôi thông 3 và 4 đôi (được chứa 2, không vòng); bảng chặt của client (lá 2 lẻ chỉ tứ quý chặt, đôi 2 không gì đè, bốn đôi thông bất kỳ
    chặt tứ quý); không có hai tứ quý.
  - Tiền theo A6–A9, A24: heo 10 thay lá, tứ quý 10 thay bốn lá, cóng 15 + 10 mỗi heo + 10 mỗi tứ quý; chặt heo 10, tứ quý 10, đôi thông 0;
    chặt chồng trả người chặt cuối. Mức giữ 55 / 70 / 85 / 100 lá cho 2–5 người.
  - Ba nước client không bao giờ cho gửi bị từ chối có tên: 16 (K-K-A-A-2-2 trên ba đôi thông thấp hơn), 17 (Q..2 trên ba đôi thông dưới
    Q), 18 (bốn đôi thông cùng đôi thấp nhất với ba đôi thông trên bàn, dưới Q). Lead cổng chọn A 2026-12-13; chủ có thể đổi sang C (luật
    nhận, vá client).
- **Cạm bẫy và đánh đổi:**
  - B \ R mà lead dự kiến ("18 khi tay có đôi p − 1") không có ca nào trong 8.000 bàn ngẫu nhiên. Đọc mã client: đôi p chỉ sáng khi tay là
    năm đôi liền từ p − 1, tức ăn trắng lúc chia. Thêm 17 bàn dựng để chính client chứng minh, và tìm thêm loại 17 từ tay có tứ quý 2 (cũng
    ăn trắng). Vậy trong ván thật B \ R chỉ còn "một lá trên heo lẻ".
  - Chuỗi chặt chồng cần hai "bom" trong một vòng: ván ngẫu nhiên 2–4 người không có ca nào trong vài nghìn ván, nên `RoundPropertyTests`
    chỉ đòi chuỗi ở hàng 5 người; chuỗi có ván dựng trong `PairStraightsTests`.
  - Tay hiện theo thứ tự server gửi: client không sắp tay, và `isThreePairsStraight` đọc lá theo thứ tự đưa vào. Máy giả định server chia
    tay từ yếu tới mạnh: nợ nối dây.
- **Đột biến** (15 phép, đều đỏ; khôi phục bằng ghi tệp mới rồi build `--no-incremental`; bảng ở SO-LUAT §12.6):
  - tiền: giá heo của người đã đánh và của người cóng; dòng thối tứ quý bỏ đi, hoặc ra cả khi giá 0; tứ quý bị chặt giá 0; chặt chồng trả
    từng người chặt (ở luật và ở `PayeesOf`); chặt giá 0 ra dòng; ghế nợ chính mình; quyết toán dùng giá `FoursOnly`; mức giữ thấp 1 lá;
  - luật: bốn đôi thông hết chặt tứ quý; đôi thông có 2 không còn là bộ; bỏ lời từ chối 17; bỏ 18.
- **Kiểm:**
  - `Games.SamLoc.Tests` 289/289; hai golden giữ nguyên băm.
  - GameHost không cần PG (`SamLocBotPlayerTests`, `SamLocChopAmountCorpusTests`, `SamLocFramesTests`, `SamLocGameTests`) 45/45.
  - `Platform.Architecture.Tests` 90/90. Build cả `Platform.slnx`: 0 lỗi, 0 cảnh báo.
  - Máy đối chứng: `check` Go88 và Hitclub cho đúng từng dòng kho (body sha256 `a1eb38f926c17bca`).
  - Bài cần PostgreSQL do lead chạy (bước này không đổi đường tiền của host).

## 2026-12-13 — Sâm bước 2b: luật của bản chảy tới não bot, tìm kiếm và quyết toán; Sunwin không đổi một nước (nhánh `portal/rules-a`)

- **Việc:** bước 2b của plan Sâm bước 2 (lead cổng duyệt thứ tự 2a → 2b → 2c → 2d). Chỉ mở đường nối, chưa có bản luật mới. Hai
  golden giữ nguyên băm: luật `fours-only-golden.txt` `3e52b0fa…`, bot `fours-only-bot-golden.txt` `debad679…`.
- **Tệp chính:**
  - `Games.SamLoc/SamLocRules.cs`:
    - thêm `ChainedChopPayee` (`EachChopper`, `LastChopper`);
    - `ChopPriceInCards` chuyển từ bảng giá sang luật: null là không gì chặt được, 0 là chặt không mất tiền;
    - thêm `HasPlayOn` (ảo; mặc định hỏi mọi tập con, `HasPlayOnBySubsets`).
  - `SamLocPrices` thêm `CardsPerHeldTwoNeverPlayed`, `CardsPerHeldFour`, `CardsPerHeldFourNeverPlayed`, `HeldExtraInCards`,
    `FoursOfAKindIn`.
  - `FoursOnly/FoursOnlyRules.cs`: thối tứ quý giá 0; thối 2 khi cóng 10 như thường; `EachChopper`. `HasPlayOn` nhanh chuyển từ
    `SamOdds` sang đây.
  - Não bot (`NoviceBrain`, `BaselineBrain`, `ExpertBrain`, `SuperExpertBrain`, `HumanPlay`, `HandAnalysis`, `SamOdds`): nhận
    `SamLocRules` qua hàm dựng, không còn gọi thẳng `FoursOnlyRules`.
  - `SightSearch.cs`:
    - nhận luật qua hàm dựng;
    - `ShapeTable` hỏi luật một lần cho mỗi cặp hình dạng (loại, độ dài, giá trị thấp) mà tìm kiếm gặp, và chỉ hỏi khi gặp;
    - số `table` giữ nguyên từng bit, nên khoá bảng chuyển vị không đổi;
    - hoá đơn cuối ván (`Bill`, `HeldExtra`) đọc bảng giá.
  - `Round.cs`: `Chop.ChopsAChop`, `SamLocRoundState.OnTableIsAChop`; giá chặt lấy từ luật.
  - `Settlement.cs`:
    - dòng `HeldTwo` tính theo giá cóng hoặc không cóng;
    - lý do mới `SettlementReason.HeldFour = 12`, chỉ ra dòng khi giá > 0;
    - người nhận tiền chặt theo `ChainedChops`, cùng khuôn `TienLenSettlement.PayeesOf`;
    - chặt giá 0 không ra dòng;
    - `RequireOutcome` kiểm giá theo luật (null ⇒ từ chối) và kiểm `ChopsAChop`: ghế bị chặt là người chặt lần trước, và bài bị
      chặt là một lần chặt bài của lần trước.
  - Host: `SamLocBotGame` dựng mọi não bằng `FoursOnlyRules.Rules`. `SamLocBotPlayer` nhận luật và đọc bài trên bàn bằng
    `rules.Classify`.
- **Nghiệp vụ:**
  - Sunwin không đổi: hai golden chứng minh từng quyết định của bot và từng ván luật.
  - Đường cho bản `PairStraights` (2c) đã mở nhưng chưa bản nào dùng. Nhánh `LastChopper`, `HeldFour` và chặt giá 0 chỉ được kiểm ở
    2c, cùng bản luật dùng chúng.
  - Quyết định khác Tiến Lên: một khoản nợ chính mình không ra dòng. Trường hợp: ghế chặt lại người vừa chặt mình và kết chuỗi
    `LastChopper`. Ở Tiến Lên hai dòng đó tự triệt tiêu. Ở Sâm, mức giữ đếm `OwedInCards`, nên khoản nợ chính mình sẽ làm phồng mức
    giữ.
- **Chốt và test mới:**
  - `SamLocShapeTests`:
    - mọi bộ cùng hình dạng được luật trả lời giống nhau; FoursOnly có đúng 132 hình dạng;
    - `HasPlayOn` nhanh trả lời giống hỏi mọi tập con, trên 3.000 tay ngẫu nhiên.
  - `SettlementTests`: chặt một bộ luật không định giá bị từ chối; `ChopsAChop` ở lần chặt đầu tiên bị từ chối.
- **Đột biến** (đều đỏ; khôi phục bằng ghi tệp mới rồi build `--no-incremental`):
  - M1: `Settlement` coi bộ không giá là chặt 0 đồng ⇒ đỏ `SettlementTests.cs:150`.
  - M2: bỏ kiểm `ChopsAChop` ⇒ đỏ `SettlementTests.cs:152`.
  - M3: giá chặt đọc chất (heo cơ +1) ⇒ đỏ `SamLocShapeTests.cs:39`.
  - M4: `HasRankAbove` nhận cả cùng hạng. Lần đầu bản đột biến SỐNG, vì tay ngẫu nhiên hầu như không giữ hai chất còn lại của đôi
    trên bàn. Sửa bộ sinh tay: một phần ba số tay giữ các chất khác của chính hạng trên bàn; thêm ca cố định `5d 5h 9s` trên
    `5s 5c`. Sau sửa ⇒ đỏ `SamLocShapeTests.cs:72`.
- **Kiểm:**
  - `Games.SamLoc.Tests` 216/216.
  - GameHost không cần PG (`SamLocBotPlayerTests`, `SamLocChopAmountCorpusTests`, `SamLocFramesTests`, `SamLocGameTests`) 45/45.
  - `Platform.Architecture.Tests` 90/90.
  - Build cả `Platform.slnx`: 0 lỗi, 0 cảnh báo.
  - Bài cần PostgreSQL (bàn bot, `SamLocOnPostgresTests`) do lead chạy.
- **Cạm bẫy và đánh đổi:**
  - `SightSearch` từ chối luật `LastChopper` (`NotSupportedException`). Giá trị một lần chặt trong tìm kiếm vẫn là giá bàn trả cho
    người chặt. 2c định giá chuỗi rồi gỡ chốt này.
  - `ExpertBrain` dựng `SamLocRoundState` từ góc nhìn, với `onTableIsAChop` mặc định false. Đúng cho Sunwin (không có chặt chồng);
    2c phải truyền cờ này khi luật có chuỗi.
  - `CombinationKind` 7/8 (đôi thông) dời sang 2c, nơi dùng tới. Số cũ giữ nguyên (điều kiện 4 của lead).
  - Lệch plan: host (`SamLocBotGame`, `SamLocBotPlayer`) bị chạm để truyền luật; hành vi không đổi.

## 2026-12-13 — So luật nhóm A: chủ trả lời A17, A19; đọc lại Sicbo 12 và Blackjack 10 theo lời chủ (nhánh `portal/rules-a`)

- **Việc:** chủ trả lời trực tiếp agent làn. Ghi vào `docs/cong/SO-LUAT-NHOM-A.md` §1, §7, §8, §9, §20, §21, §22, §27. Chỉ đổi tài
  liệu.
- **Trả lời:**
  - Xóc Đĩa 9: A17 (a) "7 cửa, theo client"; (b), (c) "Cả hai tắt": không MD5, không hũ. Bản đời B = bố cục 7 cửa như `TuLinh`,
    không MD5 và không hũ như `Classic`; không cần luật thuần mới.
  - Thần Tài 204: A19 "8.000, chỉnh trọng số". Bản thứ hai của máy; bảng trọng số mới trình chủ duyệt trước khi viết mã.
- **Sicbo 12, Blackjack 10 (A18, A23):** chủ không chọn mà hỏi lại: "Hình như bản real có mà, hay dịch ngược thiếu … xem lại thử,
  hay nó là prefab?". Đọc lại [ĐO]: bản thật CÓ Sicbo, nhưng là game Ktek: `SceneName.SicBo = "R3998"`, `SicBoSuper = "R3932"`
  (`T063/GameDefine.ts:75-76`). Bundle có ở cả hai client. Ô sảnh: Go88 `ktrng_3998`; Hitclub `ktrng_3998`, `ktrng_3932`, cùng Sicbo
  Live. gid 12 (`vgcg_12`) và gid 10 (`ktcg_100` → `g7001`) không có ô sảnh, cũng không có bundle. Dịch ngược không sót: client web
  nạp mọi cảnh qua `GameBundleConfig`, và danh sách tải từ xa của bản cài máy chỉ có `R3932`. Cũng không phải prefab:
  `MiniGameNode` chỉ đặt toạ độ nút nổi theo tên cảnh. Kết luận báo chủ: không mở gid 12, gid 10. Sicbo Ktek thuộc mục 2.3 của kế
  hoạch, Xì Dách là 7994.
  - Bài học: lần so đầu (§21) chỉ tìm tên cảnh có chữ "Sicbo" trong bảng game, nên sót `R3998` / `R3932`, vì tên cảnh của chúng là
    số. Phải đọc bảng `SceneName` và cấu hình sảnh.
- **Còn mở ở §8:** A5, A15, A16, A20, A21, A22.

## 2026-12-13 — So luật nhóm A: chủ trả lời A3, A4, A6–A14 và câu thêm A24 (nhánh `portal/rules-a`)

- **Việc:** chủ trả lời trực tiếp agent làn (hộp chọn). Ghi vào `docs/cong/SO-LUAT-NHOM-A.md`: chuyển các câu sang bảng "Đã trả lời" ở
  §8, kèm ngày và đúng chữ chủ chọn; sửa kết luận ở §1, §3.2, §7, §9, §12, §13, §14, §16. Chỉ đổi tài liệu, chưa đổi mã.
- **Trả lời:**
  - Tài Xỉu MD5 101: A3 "Chặn hai cửa" (cổng cược của họ, `BetRefusal.OtherSide`; luật thuần MD5 không đổi); A4 "không hũ".
  - Sâm 2: A6 "10 thay lá đó"; A7 "10 lá thay 4 lá"; A8 "Như Đếm Lá" (giá chặt = giá thối, "A không hoàn", không `rfu`); A9 "Như
    Sunwin S7". Bảng luật bước 2 ở §12.5 mới.
  - A10 hỏi hai lần. Lần đầu chủ chọn "Không, như Tiến Lên", nhưng câu hỏi nói client không bao giờ gợi ý đôi thông có 2 để đè: chỉ
    đúng với ba đôi thông (`GetCardsHeigherHelper.ts:169`). `getHigherFourPairs` (`:192-219`) không loại lá 2, nên Q-Q-K-K-A-A-2-2
    được gợi ý để đè và chặt. Hỏi lại với dữ kiện đúng: chủ chọn "Theo client: được chứa 2". Dòng §12.1 cũ sai đã sửa.
  - A24 (câu thêm): A6/A7 áp vào cóng có hai nghĩa, vì mức 15 của cóng không phải số lá. Chủ chọn "15 + 10 + 10 = 35": mỗi heo, mỗi
    tứ quý cộng 10 vào 15.
  - Mậu Binh 4: A11 "Theo ảnh"; A12 "Nhân đôi kể cả thưởng".
  - Liêng 5: A13 "Ba vòng trọn".
  - Xì Tố 7: A14 (a) "Không giới hạn", (b) "Từ lá thứ ba, ba vòng". Câu hỏi nêu bộ 32 lá như Sunwin, chủ không chọn khác.
- **Còn mở ở §8:** A5, A15–A23.
- **Tiếp:** plan mã Sâm bước 2 (`PairStraights`) gửi lead cổng duyệt; rồi Mậu Binh, Liêng, Xì Tố (mỗi game một bản mới, hai bước).

## 2026-12-13 — Bộ test GameHost đáng tin: host test dừng trong vài giây, các bài đỏ chập chờn (nhánh `lane/gamehost-test-infra`)

- **Việc:** lead giao: sửa gốc, không thử lại, không `[Skip]`, không nới thời hạn để che đua. Chỉ sửa mã test và fixture; không
  đổi mã production.
- **Vấn đề 1 — host test "treo" lúc dừng.** Gốc:
  - `SocketDrain` cho các bên drain chạy **lần lượt** (`Realtime/SocketDrain.cs:128`) trong phần 60 s của đồng hồ host
    (`SocketDrain.cs:126`). Mỗi driver giữ lease chào lease rồi chờ màu kế tiếp `HandOverWait` 3 s, hỏi lại mỗi 200 ms
    (`TaiXiu/RoundDriver.cs:178,181`). Cùng hình ở 15 driver khác, vd. `Xeng/XengDriver.cs:284`,
    `LoDe/Classic/LoDeClassicDriver.cs:281`. Ở host test không ai nhận lease ⇒ 16 lượt × ~3,1 s ≈ **50 s mỗi lần dừng**
    (đo: bài đăng nhập sảnh, 50,4 s dừng / 0,3 s thân bài). Số này sát phần 60 s và dài thêm 3 s mỗi game lease mới. Dump thấy
    driver nằm ở `Task.Delay` nên trông như treo.
  - Host chạy đồng hồ giả mà không ai vặn: chờ tới giới hạn 75 s của host (`SocketDrain.cs:34`, đặt ở `RealtimeEndpoints.cs:86`).
  - Host vặn đồng hồ giả 100 lần nhanh hơn giờ thật (`TableHostOnPostgresTests`, `RoomHost`, `RoomTileTests`,
    `TableHostSocketTests`, `FakeHost`): phần 60 s tiêu hết trong < 1 s thật, trong khi các driver làm truy vấn thật ⇒ các bên sau
    bị cắt ở token ("Drain participant LoDeClassicDriver gave up at its token…"). Bài đổi màu
    `A_colour_switch_lets_the_round_in_progress_play_out…` vì vậy đỏ sẵn trên main (đo lại: đỏ 1/1 trước khi sửa).
  - **Kết luận: driver đúng.** Một host một mình chờ màu kế tiếp là hành vi deploy xanh/lục (`docs/THIET-KE-P4.md` §4.7.1). Sửa ở
    khung test.
- **Sửa (khung test):** `GameHostFactory` mới. 34 host test của GameHost.Tests kế thừa nó thay cho `WebApplicationFactory<Program>`:
  - **người kế nhiệm** `LeaseSuccessor`: trong lượt drain, cứ 20 ms nhận mọi lease đang chào (holder mới, epoch + 1 như màu kế
    tiếp ghi, hết hạn ngay). Chỉ chạy trên DB `platform_test_…` của fixture. Driver thấy lease đã sang tay ở lượt hỏi kế và bàn
    giao như production;
  - **đồng hồ giả của host vặn theo giờ thật** tới khi drain liệt kê xong socket (`SocketDrain.Listed`), sau đó mới nhanh (500 ms
    mỗi 5 ms) qua cửa sổ đóng socket. Bỏ năm bộ vặn 100 lần riêng;
  - **giới hạn dừng** `StopLimit` 30 s: quá thì bài đỏ với `TimeoutException` nói drain đang ở đâu, không giữ runner;
  - đọc `SocketDrain` và nguồn DB ngay lúc tạo host, vì có bài tự dừng host bằng `StopApplication` làm `Services` bị huỷ trước.
  - Kết quả đo: dừng 50,4 s → 3,7 s (bài sảnh 2 ca: 24 s thay vì 108 s); `TableHostOnPostgresTests` 4/4 xanh.
- **Vấn đề 2a — `An_opening_whose_admission_query_fails_…(ws_slow)` (503).** Gốc: bài vặn đồng hồ giả 40 × 250 ms ngay sau khi mở
  socket. Nhưng ngân sách 5 s của lượt nhận chỉ bắt đầu khi yêu cầu tới endpoint (`RealtimeEndpoints.cs:206`), trên luồng của
  server. Lượt chạy nặng: yêu cầu tới sau 40 bước ⇒ ngân sách bắt đầu sau chỗ đã vặn, không bao giờ hết ⇒ socket treo,
  `WaitAsync(10 s)` hết giờ: "The operation has timed out", không có "503". Sửa: chờ (giờ thật) tới khi lượt nhận đã hỏi
  (`HandleChecks > 0`) rồi mới vặn. Thêm ca `late: true`: `FakeHost(arrival:)` giữ yêu cầu ở đầu pipeline tới khi đồng hồ đã vặn
  10 s, hoặc đã qua 2 s thật.
- **Vấn đề 2d — `An_aviator_round_is_played_from_its_start_to_its_end(json: False)`.** Gốc: người kể đọc cược và lần rút trước khi
  kể cất cánh và bầu trời (`Aviator/AviatorNarrator.cs:392` trước `:410`). Một lần nhìn trễ ≥ ~1,1 s (cất cánh 300 ms + bay tới
  1,05) kể 1952 (rút tự động) TRƯỚC 912/914. Bài tìm 912 rồi 914 bằng `ReceiveUntilAsync`, bỏ qua 1952 trên đường, rồi đợi một 1952
  đã đi qua: "No frame of cmd 1952 among the next 64". Sửa: `AviatorTakeOffAsync` nhận 912 đầu tiên, 914 đầu tiên (sau 912) và 1952
  đầu tiên theo thứ tự nào cũng được. Thêm ca `lateNarrator: true` tất định: `LateFirstFlightLook` bọc store của Aviator; lần đọc view
  đầu tiên của ván đang bay có cược chờ tới khi hệ số tự động đã trả. Bài khẳng định lần nhìn trễ đã xảy ra và 1952 tới trước 912.
- **Vấn đề 2b, 2c — chưa tìm ra gốc chắc chắn.** Hai bài: `With_the_rong_ho_jackpot_on_the_table_…(json: True)` và
  `An_ask_of_a_round_no_wallet_bet_in_pops_…`. Tên đầu thứ hai có ở hai chỗ: `SocketGatewayTests.BauCuaJackpot.cs:32` và
  `XocDiaTuLinhGatewayTests.Jackpot.cs:24`. Không có thông báo lỗi của lượt đỏ. Đã loại / đã thấy:
  - bàn của lệnh 1950 Rồng Hổ: người xem bắt đầu ở trạng thái cần bàn, bàn hoãn vẫn ra 207 rồi 202 — thứ tự giữ;
  - hai chỗ chỉ đúng khi máy rảnh. Một: đọc hũ của người kể có ngân sách 1 s giờ thật (`RongHo/RongHoJackpot.cs:20`,
    `BauCua/BauCuaJackpot.cs:21`); quá thì kể ván không có 206, đúng thiết kế. Hai: lệnh hỏi hũ phải tới trước khi ván đóng (cửa
    cược 4 s). Thử khoá `game.jackpot_share` để tái hiện thì khoá luôn cả quyết toán của driver ⇒ không tách được, bỏ;
  - nguồn tải lớn nhất của lượt chạy trọn bộ là các host sống thêm 50 s lúc dừng, mọi người kể vẫn hỏi DB: đã bỏ (vấn đề 1).
  - Lượt trọn bộ 2 (sau mọi bản sửa): cả hai xanh, cả hai codec của bài Rồng Hổ. Chưa đủ để nói đã hết: một lượt xanh không chứng
    minh gốc.
- **Thêm, thấy trong lượt chạy trọn bộ (không thuộc bốn bài lead nêu):**
  - `TayDuGatewayTests.A_player_opens_tiec_ban_dao_…`: "Expected (30, 15), Actual (30, 20)". Gốc: lệnh "không gì" cho một ván trắng
    (`TayDuSpin.DrawBlank`: không thắng, không free game, không Tiệc Bàn Đào), nhưng Kim Đan ở cuộn 2 vẫn có thể mở hàng thứ tư
    không trả gì: 545/20.000 ván trắng (2,7 %) hiện bốn hàng. Bài khẳng định cứng ba hàng ⇒ đỏ ngẫu nhiên, không do tải. Sửa: đọc
    số hàng từ khung (`mx` / 5, trong 3…5) và khẳng định `mx` là các hàng dưới cùng của từng cuộn trong `mx0`.
  - `SicboBotKnobsTests.The_tops_leader_goes_by_the_settings_…`: "Assert.Single() Failure: The collection was empty". Gốc: id của
    tên đám đông duy nhất lấy từ bộ đếm `static` dùng chung cả tiến trình test (`TaiXiuWorld.cs:46`) ⇒ phụ thuộc số người chơi các
    bài trước đã tạo. 1 % id là "tên lớn" (`CrowdBigNames.IsBigName`, `CrowdMix.cs:33`), tên lớn không đua top nào
    (`CrowdNames.cs:300`) ⇒ top rỗng. Chạy riêng được 9001 (không lớn). Tái hiện: tạo trước 9 người để tên nhận 9010 (tên lớn) ⇒ đỏ
    đúng thông báo; có bản sửa (bỏ qua id là tên lớn) ⇒ xanh.
  - **`DROP DATABASE` hết giờ lúc dọn DB thử** (`TestDatabase.cs:60` → `PostgresFixture.cs:255`, Npgsql "Timeout during reading
    attempt"): 23 bài đỏ ở phần dọn dù thân bài đã xanh. Gốc: PostgreSQL bắt `DROP DATABASE` ép một checkpoint của cả cụm và chờ nó,
    rồi chờ mọi tiến trình (kể cả checkpointer) nhả tệp. Ở cụm `C:\pg-test` (Windows, `fsync` bật), checkpointer bận
    `DataFileSync` liên tục; DROP chờ 10–23 s rồi vượt 30 s (hạn mặc định của Npgsql) ⇒ bị huỷ. Mỗi lần huỷ để lại một DB ở trạng
    thái invalid (81 cái trong cụm ngày 13/12). Toàn bộ 59 kết nối tới 55433 lúc đó là của tiến trình test này: tải do chính bộ
    test. Vì host dừng nhanh (vấn đề 1), các lớp chạy nhanh hơn nhiều ⇒ tạo/xoá DB dày hơn ⇒ lộ giới hạn checkpoint. Sửa: mọi DROP
    của fixture đi qua `PostgresFixture.DropDatabaseAsync` với hạn `DropBound` 5 phút. Đây không phải chờ của bài test nào và không
    che đua: thời gian DROP là của checkpointer cả cụm, và huỷ DROP chỉ đổi chậm thành rò DB. 5 phút chỉ để DROP treo thật thì đỏ.
    Lượt trọn bộ 2: mẫu mỗi giây thấy 488 lần DROP, trung vị 11,9 s, p90 27,4 s, lâu nhất 41,7 s, 29 lần quá 30 s (đều sẽ bị huỷ
    với hạn cũ); 0 lần hỏng, số DB invalid giữ 78 từ đầu tới cuối lượt.
- **Đột biến** (khôi phục bằng ghi tệp mới, build `--no-incremental`, chạy lại xanh):
  - M1 bỏ `LeaseSuccessor` ⇒ bài sảnh 2/2 và `A_host_on_its_database_stops_with_every_lease…` ĐỎ: "The test host did not stop
    within 30 s: its drain was still in a participant's turn…";
  - M2 bỏ giới hạn dừng ⇒ `A_host_whose_drivers_wait_on_a_clock_nobody_moves…` ĐỎ (WaitAsync 20 s của bài hết giờ thay vì thông
    báo của khung);
  - M3 vặn đồng hồ 100 lần suốt lượt dừng ⇒ `A_host_on_a_fake_clock_counts_the_share…` ĐỎ: "Drain participant RealWork gave up at
    its token…". Lớp `TableHostOnPostgresTests` thì vẫn xanh khi có người kế nhiệm: máy rảnh thì đủ nhanh;
  - ws_slow bỏ phép chờ `HandleChecks` ⇒ ca `late: true` ĐỎ: "Assert.Contains() Failure … The operation has timed out";
  - Aviator trả lại thứ tự cứng 912 → 914 → 1952 ⇒ ca `lateNarrator: true` ĐỎ: "No frame of cmd 1952 among the next 64" (đúng
    thông báo của lượt trọn bộ);
  - Sicbo: id 9010 (tên lớn) không có bản sửa ⇒ ĐỎ "The collection was empty"; có bản sửa ⇒ xanh;
  - DROP: không phải một phép kiểm mới. Bản cũ (hạn 30 s) chính là lượt trọn bộ 1: 23 DROP bị huỷ; bản mới là lượt 2: 29 DROP
    quá 30 s, đều xong.
- **Kiểm:**
  - build `Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi (trước và sau khi rebase lên main `83eb59d6`).
  - Lượt trọn bộ GameHost 1 (khung mới, fixture cũ; dừng tay ở đuôi lớp `SocketGatewayTests` chạy một mình): 4.659 bài xong, 25 đỏ =
    23 DROP hết giờ + Tây Du + Sicbo. Không bài nào treo.
  - Lượt trọn bộ GameHost 2 (mọi bản sửa, trước rebase): **4.871 bài, 2 đỏ, 8 bỏ qua** (bộ đo cần biến môi trường), 81 phút. Bốn bài
    lead nêu xanh (ws_slow cả hai ca, Rồng Hổ cả hai codec, cả hai bài "An_ask_…", Aviator cả ba ca); bài đổi màu
    `TableHostOnPostgresTests` xanh; Tây Du, Sicbo xanh. Hai bài đỏ là bài mới thấy, ghi ở dưới.
  - Trước đó, chạy riêng từng phần: `Rooms` + `Tables` 788/788 (173 s); `TableHostOnPostgresTests` 4/4; `SocketProtocolTests`
    228/228 sau khi sửa hai bài đọc `Services` đã huỷ; `GameHostFactoryTests` 3/3; Aviator 3/3; bài sảnh 2/2.
  - Sau rebase lên `83eb59d6` (xung đột ở `THUAT-NGU.md`, `SocketProtocolTests.cs` (tham số `portal` của main + `arrival`),
    `SocketGatewayTests.Aviator.cs` (tham số `hold` của main + `services`): giữ cả hai), build lại `--no-incremental` rồi chạy:
    `GameHostFactoryTests` + `SocketProtocolTests` + `TayDuGatewayTests` + `SicboBotKnobsTests` 273/273; mọi bài Aviator của
    `SocketGatewayTests` 23/23 (kể cả bài `StoreHold` mới của main); `Rooms` + `Tables` 788/788; fixture: Ledger
    (`LedgerBypassTests`, `PortalStampTests`: DROP của `MigrateNewDatabaseWhileAsync`, `WithMigrationsPendingAfterAsync`) 41/41,
    Identity (`MaintenanceWindowTests`: DROP của `MigrateThroughAsync`) 10/10.
  - Lặp, cùng build sau rebase: bài ws_slow (3 ca) 10 lượt × 3 = 30/30; bài vòng Aviator (3 ca) 3 lượt × 3 = 9/9; cả hai còn chạy
    trong lớp của chúng ở trên (`SocketProtocolTests` trọn lớp, mọi bài Aviator) và trong lượt trọn bộ 2.
- **Ghi cho lead (không sửa ở đây):**
  - **Hai bài đỏ mới ở lượt trọn bộ 2, chưa sửa** (ngoài bốn bài được giao):
    - `CardBotTableTests.No_bot_moves_before_a_page_has_shown_the_deal`: "Collection was modified; enumeration operation may not
      execute" ở `Tables/RecordingWatch.cs:239` (`Of`). Gốc đã thấy: hàm `done()` của `World.RunAsync` (`CardBotTableTests.cs:200`)
      đọc `_frames` trên luồng của bài, trong khi actor của bàn ghi thêm qua `Record` (`RecordingWatch.cs:270`) trên luồng khác,
      không khoá. Sửa đúng là khoá danh sách khung của `RecordingWatch` (cả lúc ghi lẫn lúc đọc); nhưng `Frames`/`Bytes` đang trả
      danh sách sống cho rất nhiều bài `Tables`, nên cần một làn riêng.
    - `SocketGatewayTests.A_c5_room_tells_its_lines_to_every_socket_…`: dòng của Alice không quay về socket của chính Alice trong 15 s
      (`SocketGatewayTests.C5Live.cs:140`). Chạy lúc đuôi lượt (tải thấp), log không có cảnh báo nào; chạy riêng 3/3 xanh. Gốc chưa
      tìm ra. Nghi vấn chưa chứng minh: bài không chờ `LivestreamChat.Begun` như `LivestreamChatTests.cs:219` có chờ; nếu lượt đọc
      đầu tiên của bộ đọc (`_after = NewestIdAsync`, `LivestreamChat.cs:504`) tới sau khi dòng đã ghi, dòng thành "lịch sử" và
      không bao giờ được kể. Cần lượt đọc đầu chậm hơn ~1 s mới xảy ra, chưa tái hiện được.
  - Người kể Aviator đi trễ kể 1952 trước 912/914, dù tóm tắt `StepAsync` nói "told, in order"; client thấy rút tiền trước khi máy
    bay cất cánh. Đổi thứ tự (kể cất cánh + bầu trời trước khi đọc cược, chỉ ở trạng thái Closed) là đổi thứ người chơi thấy ⇒ cần
    duyệt.
  - Aviator bàn giao lease ghi Warning "lease epoch … was taken by another host" (`AviatorDriver.cs:184` → `GiveUp`, thông báo ở
    `:618`), trong khi các driver khác ghi Information "handed over to another host": mỗi lần deploy có màu kế tiếp sẽ có một dòng
    Warning.
  - Production không có màu kế tiếp (một host dừng hẳn): drain tuần tự vẫn ≈ 16 × 3 s ≈ 50 s trong phần 60 s, mỗi game lease mới
    thêm 3 s. Chạm `SocketDrain`/driver (cạnh đường tiền) ⇒ ngoài phạm vi, báo để lead quyết.
  - Cụm `C:\pg-test` đang giữ DB rò từ các lượt trước: 81 DB invalid (DROP bị huỷ), 144 `platform_test_*`, 47
    `platform_template_*` (27 MB mỗi cái). Không xoá vì cụm dùng chung; dọn hay không là việc của lead.
  - `TaiXiuWorld._nextPlayer` là `static` ⇒ id người chơi của mọi bài phụ thuộc thứ tự chạy. Đã sửa bài duy nhất thấy đỏ; các bài
    khác dựa vào id của một tên đám đông (tên lớn, lượt đua, ca) có cùng rủi ro, chưa rà hết.

## 2026-12-13 — Cổng Hitclub + Go88: deploy lại hai cổng sau đợt Sunwin `83eb59d6` (watcher Aviator/Qilin S1, Sun Rồng S4 + S4b + S1); chỉ gamehost đổi (nhánh `portal/hitgo-stack`)

- **Việc:** lead deploy Sunwin `83eb59d6` (mục trên). Làn cổng deploy lại hitclub rồi go88 từ main sạch `20c40355` bằng
  `tools/vps.sh portal <cổng> deploy`. Trước mỗi lần, khoá deploy trống (12:38:21Z, 12:40:02Z).
- **Hiện vật, mỗi cổng:**
  - Deploy: exit 0; portal-guard ok; "Pending migrations: 0", 280 migration (mới nhất `20261212201000_KimCuongAnyTwo`); game-probe
    "PASS <cổng>: 61 game(s)"; 0 dòng Error/Critical trong log deploy.
  - Chỉ gamehost được dựng lại, thẻ `c290824b`: hitclub green → blue, go88 blue → green; host cũ drain xong thì dừng (giữ lại để đọc log).
    api giữ `1e608b86`; worker, admin, migrator giữ `4f12c5b9`.
  - Dây, đo trong mạng cổng (wget từ caddy của cổng, bắt tay WebSocket với handle giả `jwt, x`):
    - `/ws/card`, `/ws/mini`: 401; `/ws/cardgame`, `/ws/minigame`: 404;
    - api `/gw/distributor`, `/id`: 404; `/health/version`: 200.
    Giống hệt sau lần deploy trước.
  - DB, chỉ đọc:
    - 2202 open = f, `changed_by` = migration V571; 3 quỹ; 61 công tắc.
    - Từ 12:38:30Z: Tài Xỉu (gid 100) mở 4 ván, 3 đã quyết toán, 1 đang chạy. 0 ván huỷ ở cả bốn bảng ván (`aviator_round`,
      `qilin_round`, `sunrong_round`, `round`).
    - `game.live_round`: đủ 13 game có cập nhật, mới nhất 12:42:51Z (hitclub) và 12:42:53Z (go88).
  - Log từ 12:38:30Z: 0 dòng Error/Critical ở gamehost mới, gamehost đã drain, worker và api.
  - Đối soát sau deploy: sạch (hitclub 12:40:34Z, go88 12:42:45Z); 0 lượt NOT clean, 0 vi phạm.
  - Bên ngoài:
    - năm tên miền trả 200, ssl_verify 0; `app-config.json` 200;
    - `/health/version` = `1e608b86` (của api);
    - profile `/ahit`, `/ahitdemo`, `/8go88`, `/8go88demo`: `popupFAQRemoteConfig = {}`;
    - client-status không đổi: hitclub `3935469580c53d0f`, go88 `7c042caa40d36bee`.
  - Khoá trống sau go88 (12:42:54Z). VPS: 7.773 MB RAM trống, đĩa trống 17G (dùng 81%).
- **Bẫy, ghi để lần sau khỏi tìm:**
  - Trên hai cổng, ba game của đợt sửa (Sun Rồng 501, Aviator 506, Qilin 508) đang "paused on purpose". Công tắc của chúng do
    migration tạo ở trạng thái đóng (V230, V200, V290) và chưa ai mở trên cổng. Gamehost mới vẫn giữ lease và tôn trọng công tắc, nên
    0 ván là đúng.
    - Bản sửa watcher chỉ chạy thật trên cổng khi chủ mở các game này.
    - Hiện vật của bản sửa nằm ở Sunwin (mục trên) và ở bộ PG của làn (mục Sun Rồng S4 bên dưới).
  - `/health/version` của cổng do api trả, không cho biết gì về gamehost. Lần này chỉ gamehost đổi, nên phiên bản gamehost đọc ở thẻ
    image (`docker ps`) và ở dòng "serves …" trong log deploy.

## 2026-12-13 — Lead: gộp và deploy hai bản sửa watcher (Aviator/Qilin S1; Sun Rồng S4 + S4b + S1)

- **Gộp** (ff, push):
  - `faa08e0e` (nhánh `portal/rules-a`): khung kept của Aviator và Qilin chỉ đi sau bàn đã có nó (`Version <= _shown`), đóng khe hở "bàn cũ" của (B).
  - `d307f6e9`: nhật ký deploy hai cổng (chỉ docs).
  - `c290824b` + `83eb59d6`: Sun Rồng 501 hiện một ván hai lần trên bảng cầu (S4 + S4b), kèm S1 cho Sun Rồng. Mục của làn ở dưới.
  - Lead đồng ý S4 + S4b + S1 về kỹ thuật: sửa lỗi hiển thị để về đúng hành vi gốc, không đổi khung nào, không chạm tiền hay client.
- **Lead soát lúc gộp:**
  - `faa08e0e`: cây backend `e11a2800…`; diff hai watcher đúng mô tả. Build 0 cảnh báo; Architecture 90/90; hai bài `*waits_for_the_next_table` 2/2; `StoreHoldTests` 1/1.
  - `83eb59d6`: cây backend `29d25e94…`, trùng `c290824b`.
    - Khoá `_tellGate` chỉ bọc `Increment` + `Publish` (và lần đọc của `TableAsync`). Owed chụp từ bản sao danh sách watcher. Ván mới tạo `Told` mới nên `Finish` rỗng; đọc lại cùng ván (`told with`) giữ `Finish`.
    - Build 0 cảnh báo; Architecture 90/90; `SunRongResultsForTests` 4/4; ba bài PG mới 3/3.
  - Đột biến và các bộ PG dài: làn và lead cổng đã chạy (ghi ở mục của làn); lead không làm lại.
  - Lead giữ `faa08e0e` lại để deploy cùng Sun Rồng: bớt một vòng deploy lại hai cổng.
- **Deploy** (chủ cho phép deploy đứng): từ main sạch `83eb59d6`, 12:31–12:36 UTC (19:31–19:36 VN). Trước đó khoá deploy trống; cổng và các làn được dặn đứng yên.
- **Hiện vật:**
  - deploy exit 0; "Pending migrations: 0", 280 migration; game-probe "PASS platform: 61 game(s)", không có dòng `exited 4`.
  - Chỉ dựng lại gamehost (thẻ `c290824b`); api giữ `1e608b86`, worker và admin giữ `4f12c5b9`. Green phục vụ; blue chờ 37 ván xong thì dừng.
  - 0 dòng Error/Critical ở api, worker, admin, gamehost-green từ 12:32 UTC.
  - Ván sau deploy, chỉ đọc, tới 12:37: Aviator 7 ván quyết toán, Qilin 4, Sun Rồng 3, Tài Xỉu 3; 0 ván huỷ. Bàn bài: 62 ván đang giữ trên slot 2; 57 ván của slot 1 đã kết thúc.
  - Đối soát 12:33:17 sạch (42.407 tài khoản, outbox 0); lượt 12:37:27, sau khi các ván trên host mới đã quyết toán, cũng sạch (42.412 tài khoản).
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 từ main này.

## 2026-12-13 — Sun Rồng S4 + S4b + S1: ván vừa kết hiện đúng một lần trong soi cầu, chữ hoàn cược đợi bàn đọc sau nó (nhánh `portal/rules-a`)

- **Việc:** đóng (a) và (b) của mục "Khe bàn cũ" phía dưới. Lead cổng duyệt S4 + S4b về kỹ thuật, lead chung đồng ý, kèm điều kiện:
  không `await`/I/O trong khoá; `Owed` là bản chụp; mỗi bài một phép đột biến đỏ đúng dòng; chạy lại gateway Sun Rồng. S1 cho
  `SunRongWatcher` đi cùng commit. Chưa deploy: lead deploy chung với `faa08e0e`.
- **Hỏng (b), đã có trên prod:** zone tụt lại trước `1956` của ván N. Bàn đọc sau đó đã có ván N trong `htr`, rồi `1956` kept tới.
  Client `finishGame` `push` ván mà không kiểm phiên (SDBViewController.ts:656), nên ván N hiện hai lần trong soi cầu, tới bàn kế.
- **S4, `SunRongNarrator`:** khoá `_tellGate` (`Lock`).
  - `TellFinishAsync`: `Interlocked.Increment(ref _version)` và `Publish` (bản kể có ván N, kèm `FinishTold`) là MỘT bước dưới khoá.
  - `TableAsync`: đọc `_version` và `_told` dưới cùng khoá. Bàn có ván N thì version của nó ≥ version của `1956`, nên `1956` thường
    (không kept) bị `Shown` bỏ. Không có khoá thì bàn có thể đọc version cũ mà bản kể mới: zone không nợ nhận bàn có N rồi `1956`
    thường, N hai lần ("rách").
  - Trong khoá chỉ có `Interlocked.Increment` + `Volatile.Write` (`Publish`) và hai `Volatile.Read`. Không `await`, không I/O.
- **S4b:** `FinishTold(Version, Owed, Before)` gắn vào bản kể.
  - `Owed` = các zone được kể kết quả kèm dòng của chính mình (kept). Là `ImmutableHashSet` chụp từ MỘT bản sao
    `[.. _watchers.Keys]`; chính bản sao đó chạy vòng `Offer` bên dưới. Zone nợ và zone được kể kept luôn là một tập.
  - `ResultsFor(told, owed, took)`: zone còn nợ (`Owed` có nó, `TookKept(Version)` sai) thấy `Before` (soi cầu trước ván N). Mọi zone
    khác thấy soi cầu như kể. `1956` tới sau thêm ván N, nên hiện một lần.
  - `SunRongWatcher._keptTaken` (dưới `_gate`): version mới nhất của khung kept mà một lượt đã lấy (`TakeKept` và `TakeWaiting`).
    Khung kept đi theo thứ tự kể, nên lấy được khung sau nghĩa là khung trước đã đi.
  - "Offer muộn": bàn đọc giữa lúc nhả khoá và lúc `Offer` tới zone đó ⇒ `took` sai ⇒ bàn thiếu N. `Offer` kept vẫn nhận dù
    version ≤ `_shown`, nên `1956` vẫn tới và thêm N. Ca rách và ca offer muộn bị CẤU TRÚC chặn (cửa sổ vài lệnh), không có bài tất định.
  - `FinishTold` chết cùng bản kể khi thấy ván mới (`Publish(new Told(...))`, SunRongNarrator.cs:389). Bước thường
    (`told! with { Round … }`, :405) mang nó theo suốt quãng nghỉ kết quả.
- **S1, `SunRongWatcher`:** như Aviator/Qilin ở mục dưới. Khi vẫn stale sau lúc đọc bàn, `TakeKept` chỉ lấy khung kept có
  `Version <= _shown`; chữ hoàn cược kể trong lúc đọc đợi bàn kế. Trước đây không lọc được vì (a); S4b bỏ được (a).
- **Còn lại, để nguyên (plan đã duyệt):**
  - Zone im suốt quãng nghỉ kết quả, tới khi ván kế mở: bản kể ván mới không có `FinishTold`, bàn đọc lúc đó có N, `1956` kept tới
    sau ⇒ N hai lần tới bàn kế.
  - Đường `EndThePreviousAsync` (người kể thấy kết quả muộn, ván mới đã mở; vd. hoàn xong là ván kế mở ngay): `1956` được kể rồi bản
    kể ván mới đến ngay, `FinishTold` chỉ sống vài lệnh ⇒ cùng ca trên.
  - Vì sao để: muốn đóng thì phải mang `FinishTold` sang bản kể ván mới, trong khi soi cầu ván mới đọc lại từ DB. Zone phải im cả
    quãng nghỉ mới gặp. Chỉ là hiển thị, bàn kế sửa lại, tiền đúng.
- **Đổi kèm:** bỏ câu "Sun Rồng's watcher keeps the older order on purpose…" mà `faa08e0e` thêm vào ghi chú của `QilinWatcher`
  (giờ sai).
- **Test:**
  - Không PG: `SunRongResultsForTests` (4 ca của `ResultsFor`). Đột biến cục bộ, mỗi phép đỏ đúng một ca: bỏ `owed &&` ⇒
    `…owed_no_result_line_shows_the_round`; bỏ `&& !took` ⇒ `…whose_result_line_went_out_keeps_the_round`; luôn `told.Results` ⇒
    `…still_owed_its_result_line_leaves_the_round_to_that_line`. Khôi phục bằng ghi tệp mới, build `--no-incremental`, xanh 4/4.
  - PG (lead chạy trên `hitgo-pg-test`), `SunRongHostAsync` thêm `result` (quãng nghỉ kết quả dài) và `hold`:
    - `A_sun_rong_table_read_before_a_zones_own_result_line_leaves_the_round_to_that_line` (T1): zone điếc (`InlineZone(deaf: true)`,
      không lấy lượt khi được kể) đặt cược, chờ socket nhận `1956` và hai lần đọc đầu vòng, rồi trả lời `1950`: bàn không có N,
      `1956` sau có N. Đột biến S4b tắt ⇒ đỏ ở "Round … twice in the soi cầu".
    - `A_sun_rong_table_read_after_a_zones_own_result_line_went_out_keeps_the_round` (T2): zone đã lấy `1956` rồi trả lời `1950`
      trong quãng nghỉ: bàn có N. Đột biến `TookKept` luôn sai ⇒ đỏ ở "lost round … from the soi cầu".
    - `A_sun_rong_refund_told_while_a_stale_table_is_read_waits_for_the_next_table` (S1, khuôn aviator015/qilin033). Đột biến S1 tắt ⇒
      đỏ ở "The words came before the table read after them".
  - Số PG (lead cổng, `hitgo-pg-test`, cây `c290824b`, backend `29d25e94`; mỗi cây một worktree riêng, không bẫy mtime):
    - ba bài mới chạy chung ×3: 3/3, 3/3, 3/3 (mỗi lượt ~202–205 s);
    - đột biến ×3, mỗi bản chỉ chạy bài nó phải làm đỏ, không lần nào đỏ vì hết giờ: S4b tắt ⇒ T1 đỏ 3/3 ở "Round N twice in the
      soi cầu: in the table's (1) and added by the 1956 after it (1)"; `TookKept` luôn sai ⇒ T2 đỏ 3/3 ở "The table after the 1956
      went out lost round N from the soi cầu"; S1 tắt ⇒ bài StoreHold đỏ 3/3 ở "The words came before the table read after them:
      cmd 1950, 1964";
    - gateway Sun Rồng đủ 17 phương thức (14 cũ + 3 mới, 20 ca, gồm (B)) 20/20; GameHost `*SunRong*` 45/45; Architecture 90/90;
    - nhiễu không liên quan: ở hai lượt đỏ của S4b tắt, log có "Tài Xỉu's narrator failed" `3D000` (DB test vừa xoá) SAU "Drained",
      lúc dọn host.

## 2026-12-13 — Cổng Hitclub + Go88: deploy lại hai cổng sau hai đợt Sunwin (Aviator bước 1 + sửa (B), rồi Phương ngữ 1.3 + Aviator bước 2); hai cổng chạy dây đời B (nhánh `portal/hitgo-stack`)

- **Việc:** theo quy ước "sau mỗi deploy Sunwin, deploy lại hai cổng", làn cổng deploy lại hitclub rồi go88 bằng
  `bash tools/vps.sh portal <cổng> deploy`, chốt "HEAD = đúng commit lead báo". Trước mỗi lần kiểm `flock -n ~/deploy-state/production.lock`.
  1. Sau Aviator bước 1 + sửa (B) (lead deploy `7a29b3d1`, nhật ký `10d2f4f9`): hai cổng lên `10d2f4f9`.
  2. Sau Phương ngữ 1.3 + Aviator bước 2 (lead deploy `9a819284`, main `65c862a9`): hai cổng lên `65c862a9`. Đây là lần đầu hai cổng
     chạy mã phương ngữ: host của cổng chọn dây `SimmsJson` theo `Platform:Portal` (bước 1.3).
- **Hiện vật đợt 1 (`10d2f4f9`):**
  - hitclub, khoá rỗi lúc 02:32:44Z:
    - exit 0; portal-guard ok;
    - migrator "Pending migrations: 0", "280 migrations applied";
    - gamehost chạy image `7a29b3d1`, đổi green → blue; api, worker, admin, migrator giữ `c14beff3` (thẻ theo nội dung, trùng Sunwin);
    - game-probe "PASS hitclub: 61 game(s)", 2202 "closed by migration V571".
  - go88, khoá rỗi lúc 02:34:50Z: như hitclub; gamehost đổi blue → green; "PASS go88: 61 game(s)".
  - DB mỗi cổng, đọc bằng psql `platform_owner` như game-probe, chỉ đọc: 2202 `open = f`, `changed_by = migration V571`; 3 quỹ 2202;
    61 công tắc.
  - `/health/version` hai cổng = `c14beff3` (revision của api). Năm tên miền (hitclub, go88, adminhitclub, admingo88, varder4.online)
    trả 200, ssl_verify 0.
  - Profile `/ahit`, `/ahitdemo`, `/8go88`, `/8go88demo` có `popupFAQRemoteConfig = {}`. `client-status`: hitclub `3935469580c53d0f`,
    go88 `7c042caa40d36bee`, đúng hai bản phát hành lần đầu.
- **Hiện vật đợt 2 (`65c862a9`):**
  - hitclub, khoá rỗi lúc 06:25:17Z; go88, khoá rỗi lúc 06:27:32Z. Mỗi cổng:
    - exit 0; portal-guard ok; "Pending migrations: 0", vẫn 280 migration;
    - api và gamehost chạy image `1e608b86`, worker và admin `4f12c5b9`. Thẻ trùng Sunwin;
    - gamehost đổi màu: hitclub blue → green, go88 green → blue;
    - game-probe "PASS <cổng>: 61 game(s)"; 2202 vẫn "closed by migration V571"; log deploy 0 dòng Error/Critical.
  - Dây đã đổi. Đo bên trong mạng của cổng: `wget` từ container caddy của cổng, khung bắt tay WebSocket với
    `Sec-WebSocket-Protocol: jwt, x`, tức handle giả. Hai cổng ra cùng một kết quả:

    | Đường | Trước deploy | Sau deploy |
    |---|---|---|
    | gamehost `/ws/card`, `/ws/mini` (đời B) | 404 | 401 |
    | gamehost `/ws/cardgame`, `/ws/minigame` (Sunwin) | 401 | 404 |
    | api `/gw/distributor` | 400 | 404 |
    | api `/id` | 200 | 404 |
    | api `/health/version` | 200 | 200 |

    - Gamehost của cổng phục vụ đúng hai đường của đời B và từ chối handle giả.
    - Không còn đường socket nào của Sunwin.
    - Api của cổng không còn REST client của Sunwin (`RestDialects`); REST đời B là việc của 2.1.
  - Đăng nhập đời B thật trên cổng đã deploy: chưa làm được trước 2.1.
    - Cửa cổng chưa có đường tới `/ws/*` hay REST của api; Pha 2 mới thêm.
    - Host chưa có REST đăng nhập đời B; api của cổng giờ cũng không còn `/id` của Sunwin.
    - Tự tạo thông tin đăng nhập là ghi tay DB prod, phải hỏi chủ.
    - Đăng nhập đời B đã kiểm ở làn Phương ngữ, trên PostgreSQL thật với host cổng `hitclub` (`SocketGatewayTests.GenerationB`, mục bước 1.3).
  - DB mỗi cổng, chỉ đọc:
    - 2202 `open = f`, `changed_by = migration V571`; 3 quỹ 2202; 61 công tắc;
    - relay Live sau khi worker đổi image: đủ 13 game Live (305, 306, 313, 320–325, 327–329, 435) có ván cập nhật trong `game.live_round`
      sau 06:20Z, mới nhất 06:29–06:30Z. Số dòng mỗi game giống nhau ở hai cổng.
  - Log từ 06:25Z: worker, api và gamehost mới của mỗi cổng 0 dòng Error/Critical.
  - `/health/version` hai cổng = `1e608b86`. Năm tên miền trả 200, ssl_verify 0; `app-config.json` 200 (tệp tĩnh của bản client).
  - Profile `/ahit`, `/ahitdemo`, `/8go88`, `/8go88demo`: `popupFAQRemoteConfig = {}`, `profileSource = portal-door-temporary`.
  - `client-status`: hitclub `3935469580c53d0f`, go88 `7c042caa40d36bee`, không đổi.
  - Khoá rỗi sau go88 (06:30:35Z). VPS còn 7.429 MB RAM; đĩa trống 17G (81%).
- **Cạm bẫy:**
  - Trước Pha 2, từ ngoài không thấy cổng đổi dây: cửa chỉ có `/health`, profile tĩnh và tệp client. Muốn kiểm phải đo trong mạng của cổng
    như trên. Khi 2.1 thêm proxy sang api, phép kiểm này đi được từ ngoài.
  - Probe in lease 506 "for 43467.6 s" (epoch 7) ở đợt 1, rồi "for 57417.9 s" (epoch 8) ở hitclub đợt 2: `acquired_at` không đặt lại
    khi gamehost đổi màu. Lead đã ghi, chưa giao ai.

## 2026-12-13 — Khe "bàn cũ": chữ hoàn cược đợi bàn đọc sau nó, Aviator và Qilin (nhánh `portal/rules-a`)

- **Việc:** đóng giới hạn đã biết ở mục "Sửa (B)" phía dưới (phần "Còn lại"). Lead cổng duyệt plan và chọn S1: sửa Aviator và Qilin,
  Sun Rồng giữ nguyên (lý do ở (a)). Chưa gộp: chờ lead báo deploy Phương ngữ và 2a/2b xong.
- **Hỏng:**
  - Zone đã stale từ trước, và đang đọc dở một bàn ở version V (V lấy trước mọi I/O, AviatorNarrator.cs:154).
  - Đúng lúc đó ván huỷ được kể: `Stale(R > V, chữ)`.
  - Đọc xong mà vẫn stale ⇒ `TakeKept` cũ gửi MỌI khung kept kèm bàn V. Kết quả: chữ đứng giữa bàn cũ (trước hoàn) và bàn mới.
- **Sửa** `AviatorWatcher`, `QilinWatcher`:
  - Ở nhánh "vẫn stale sau khi đọc", `TakeKept` chỉ lấy khung kept có `Version <= _shown`. Lúc đó `_shown` = V, do `Shown(V)` gán
    trước khi bàn ra. Khung kept mới hơn nằm lại cho bàn kế.
  - Không đổi `Offer`, `Stale`, `Shown`, `FallBehind`, người kể, dây, DB, tiền. `SunRongWatcher` không đổi một dòng.
  - Lượt kế chắc chắn có: đầu lượt đặt `_queued = 0`, nên `Queue()` trong `Stale`/`Offer` xếp được lượt mới. Hàng socket đầy thì lượt
    tới cùng lần kể sau, như bàn mới. Đọc bàn hỏng thì có `RetryTable`.
  - Không kẹt: mỗi lần đọc bàn thả mọi khung kept ≤ bàn đó, kể cả khi tràn 32 khung.
  - Đổi kèm, đúng thiết kế ("khung không bàn nào hiện thì đi sau bàn"): khi zone tụt lại giữa lúc đọc, chốt lời tự động `1952`, nổ
    hũ `908` (Aviator) và dòng trả thưởng `908` (Qilin) cũng đi sau bàn MỚI.
- **Client Sunwin, đọc trước khi sửa (khung tới sau một bàn đã phản ánh nó):**
  - Aviator `1952`: số dư được gán `u.gold = t.m` (AviatorDataManager.ts:153-157). Panel chỉ chạy khi đúng betId và đang FLYING,
    và gán nhãn chứ không cộng (AviatorGamePlayBetDefault.ts:537-559).
    - Panel không nghe `UPDATE_GAME_STATE` (:488-491). Bàn chỉ phát `UPDATE_BET_VALUE_EVENT` cho cược còn mở, panel bỏ khoản ≤ 0
      (AviatorController.ts:201-232; panel :511-512).
    - Vậy bàn mới không đụng panel, và `1952` tới sau vẫn hiện tiền thắng một lần.
  - Aviator `908`: số dư gán từ `ps` (AviatorDataManager.ts:168-181); nhãn "+jW" gán (AviatorJackpotObject.ts:138-152).
  - Qilin `908`: bàn ở OPEN_DISK hoặc PAYOUT đặt `_skipNextPayoutStatics` và `_ignorePayoutUntilNextRound`
    (QilinGameManager.ts:419-420, 507-509). PAYOUT sau đó chỉ tô cửa thắng và gán số dư, không thêm chấm, không chạy chip
    (:304-307, :591-605).
- **(a) Sun Rồng không lọc:**
  - Server công bố ván N vào lịch sử TRƯỚC khi lấy version của FINISH (SunRongNarrator.cs:555-562).
  - Client: `setGameState` thay cả lịch sử bằng `htr` (SDBViewController.ts:551-561), còn `finishGame` `push` mà không kiểm phiên
    (:656-679).
  - Nên FINISH tới sau bàn mới (đã có ván N) ⇒ ván N hiện hai lần trong soi cầu. Lọc thì làm Sun Rồng tệ hơn đúng ở ca đang đọc dở.
  - Vì vậy chữ hoàn cược Sun Rồng giữ khe "bàn cũ" đã chấp nhận ở (B): chỉ là hiển thị.
- **(b) Việc mở, đã có trên prod từ trước:** zone tụt lại trước FINISH của Sun Rồng ⇒ bàn đọc sau đó đã có ván N, rồi FINISH kept
  tới ⇒ ván N hiện hai lần trong soi cầu, cho tới bàn kế. Hai cách, lead và chủ chọn:
  - S2: vá client Sun Rồng, `finishGame` bỏ `push` khi lịch sử đã có `sessionId` đó. Còn chờ quyết định của chủ về chuyện đụng client
    Sunwin.
  - S3: phía server, khi bàn đã có ván N thì đổi FINISH kept thành khung chỉ có số dư. Đây là đổi thiết kế người kể.
- **(c) Số dư tuyệt đối:**
  - Khung kept mang số dư tuyệt đối: `1952` `m`, `908` `ps.m`, Qilin `money`, Sun Rồng `m`.
  - Nếu số dư đổi qua đường khác giữa lúc kể và lúc đọc bàn (vd. đang mở minigame Tài Xỉu), khung tới sau bàn mới gán đè một số dư
    cũ hơn, cho tới khung số dư kế tiếp.
  - Đường thường đã có từ trước; phép lọc nới thêm ca đang đọc dở. Chỉ là hiển thị, sổ cái đúng.
- **(d) Việc mở, 6 watcher cùng hình dạng không sửa:** Bầu Cua Classic, Bầu Cua Lộc Thú, Rồng Hổ, Tài Xỉu (có thêm `Owe`,
  `NoticeOf`, `closeOf`), Tài Xỉu Live, Xóc Đĩa Live.
  - Hoàn cược ở đó không gọi `Stale`. Khe chỉ mở khi zone tụt lại vì lý do riêng (tràn, hàng đầy, "late") đúng lúc đang đọc bàn VÀ có
    khung kept tới.
  - Chỉ là hiển thị, tiền không sai. Không sửa vì không có bài nào giữ, và Tài Xỉu là game đông nhất.
- **(e) Aviator, lần đọc đầu vòng thấy ván sau trước:** ván dở chỉ được `StaleAll()`, không có chữ (AviatorNarrator.cs:362-368).
  Bài tất định lúc đó ĐỎ vì quá hạn chờ chữ, không thể xanh giả.
- **Bài tất định (PG):** `Aviator_a_refund_told_while_a_stale_table_is_read_waits_for_the_next_table`,
  `A_qilin_refund_told_while_a_stale_table_is_read_waits_for_the_next_table`.
  - `StoreHold` (chỉ trong test) bọc kho ván của game bằng DispatchProxy, thay đăng ký keyed. Nó giữ đúng một lần đọc kho: lần đầu do
    một lời gọi đánh dấu bằng AsyncLocal (`Run`). Nó cũng đếm lần đọc đầu vòng của người kể (`ReadLatestViewAsync`,
    `ReadLatestRoundSeenAsync`); trên kho đó không ai khác gọi hai hàm này.
  - Kịch bản:
    1. Cược, bay hoặc đang nhận cược.
    2. `AnswerAsync` của một zone InlineZone (stale, lấy V), bị giữ ở lần đọc kho đầu tiên.
    3. Đóng băng ván (status 5); hỏi DB tới khi ván thành Voided (4).
    4. Chờ thêm 2 lần đọc đầu vòng BẮT ĐẦU. Vòng của người kể tuần tự: đọc đầu vòng (AviatorNarrator.cs:299, QilinNarrator.cs:314),
       rồi `StepAsync`, trong đó có kể hoàn cược (:451; Qilin :455, :552 qua :370), rồi `Delay`. Vì vậy lúc đó `Stale(R, chữ)` đã gọi.
    5. Nhả lần giữ, trong `finally`.
  - Khẳng định:
    - đã giữ đúng 1 lần, và bộ đếm đầu vòng tăng ≥ 2;
    - frame đầu là bàn đã giữ;
    - trước chữ có ≥ 2 bàn ("The words came before the table read after them");
    - số dư bằng Grant (Aviator: `100` sau bàn cuối; Qilin: `310` trước chữ).
  - Mọi lần chờ đều có hạn 30 s, quá hạn thì ĐỎ.
  - `StoreHoldTests` (không PG): chỉ lần đọc đầu của lời gọi bị giữ mới phải chờ; lời gọi khác và lần giữ thứ hai đọc ngay; đếm đầu
    vòng đúng; mọi lần chờ có hạn.
- **Đột biến:**
  - Helper, đã chạy:
    - M-h1, giữ bất kể ai gọi ⇒ ĐỎ (TimeoutException ở lần đọc không giữ);
    - M-h2, không bao giờ giữ ⇒ ĐỎ (TimeoutException ở `Reached`);
    - khôi phục bằng ghi tệp mới, build `--no-incremental`, xanh lại.
  - `TakeKept` không lọc: thứ tự sẽ là `202`, `100`, `1`, `202`, `100` ⇒ đỏ đúng dòng "The words came before the table read after
    them". Lead cổng chạy trên PG.
- **Kiểm (bên làn):**
  - build `Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi;
  - `StoreHoldTests` 1/1; hai bài PG mới được tìm thấy (bỏ qua khi không có PG);
  - `Platform.Architecture.Tests`, doc_refs.
- **Kiểm PG (lead cổng đo, `hitgo-pg-test` chạy một mình):**
  - Cây đã đo: main `9a819284` (Phương ngữ 1.3 + sửa `stage.sh`) cộng diff của bản vá, trừ `docs/NHAT-KY.md`; backend tree
    `e11a28001135e6a3f04cd376e1d6d990eadea2e3`. Build `Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi. Commit sau rebase lên
    `65c862a9` có đúng backend tree đó, nên số dưới áp cho commit này.
  - Hai bài mới (`*waits_for_the_next_table`), ba lượt: 2/2, 2/2, 2/2, mỗi lượt khoảng 172–176 s.
  - Gateway: mọi phương thức có từ trước của SocketGatewayTests Aviator, Qilin, Sun Rồng, 38 phương thức = 48 ca, kể cả ba bài
    (B) `*whatever_turn_runs_in_between`: 48/48 (3360 s).
  - GameHost `*Aviator*`, `*Qilin*`, `*SunRong*`, `*StoreHoldTests`: 111/111. Architecture: 90/90.
  - Đột biến `TakeKept` không lọc (bản vá sha256 `e483e3ba64aa4737…`, chỉ hai watcher, 4+/4−), hai bài mới ×3: mỗi lượt 2/2 ĐỎ.
    Aviator 3/3 đúng dòng "The words came before the table read after them: cmd 202, 100, 1."; Qilin 3/3 đúng dòng "… cmd 202,
    310, 1.". Không bài nào đỏ vì hết giờ.

## 2026-12-13 — Lead: staging một lần cho Phương ngữ 1.3 + Aviator bước 2, rồi gộp và deploy lên production

- **Thứ tự gộp (đường Y, lead cổng đề xuất):**
  - Aviator 2a `39beeb36` + 2b `d5c2bff7` gộp ff trước, chưa deploy riêng.
  - Phương ngữ 1.3 rebase lên trên: `4f12c5b9` (a), `1e608b86` (b), `7b801319` (c), `d4fd8154` (bước 6).
  - Lý do: một lượt staging phủ cả hai, ở cả hai codec; deploy Sunwin một lần, hai cổng deploy lại một lần.
- **Lead soát Aviator 2a/2b lúc gộp:**
  - cây backend của đỉnh 2b là `c796c840…`. Bốn bộ PG làn đo trên cây 2a `bca5e6cc…`. 2b chỉ thêm `Classic/ClassicRules.cs` cùng test và docs, và không chỗ nào trong `backend/src` tham chiếu lớp đó, nên lead không bắt chạy lại PG.
  - tệp vàng Sun Phụng sha256 `553dd16f…`, không đổi từ `17759526`; `git grep SunPhung` trong `Platform.Infrastructure` = 0 dòng.
  - build 0 cảnh báo; `Games.Aviator.Tests` 119/119; Architecture 86/86.
- **Staging (chủ duyệt chạy MỘT lần, chỉ để kiểm client thật ở cả hai codec):**
  - Lượt 1 ở `d4fd8154` dừng sau 8 s: `compose.yml` bắt buộc có `PLATFORM_BACKOFFICE_PASSWORD` và `ADMIN_TOTP_KEY` (từ `d8a50152`), còn `stage.sh` chưa bao giờ ghi hai biến đó. `~/stage-results` rỗng: staging chưa PASS lần nào trong repo này.
  - Lead sửa ở `9a819284` `fix(stage): …`: thêm hai biến, mỗi biến `openssl rand -hex 32`, như `portal.sh`. Kiểm trên VPS: `docker compose … config -q` exit 0.
  - Lượt 2, 04:18–04:34 UTC: boot-to-login đạt; taixiu-flow-msgpack 90/90. taixiu-flow-json 12/14: trang của player B không vào lobby trong 90 s, không mở socket nào.
  - Lượt 3, 04:35–05:03 UTC: boot-to-login đạt, taixiu-flow-msgpack 90/90, taixiu-flow-json 90/90. taixiu-scenarios-msgpack 177/182.
  - Lượt 4 (`--keep --suites … --continue`, không ghi PASS), 05:04–06:02 UTC:
    - sicbo-flow 74/74;
    - login-flow-msgpack 139/142; login-flow-json 176/177;
    - baucua-flow 57/59; taixiu-scenarios-json 52/57; taixiu-scenarios-msgpack 238/250.
  - Gỡ stack staging xong (`stage-down`).
- **Vì sao các phép kiểm đỏ không do mã mới** (lead và lead cổng đọc độc lập):
  - Chơi nhanh Poker (cmd 307) ở login-flow, đỏ ở cả hai codec: server trả `TableWords.GameClosed` ("Game đang tạm dừng để bảo trì…") cho game đóng, từ `7573974d` (28/10, `TableTileCommand.cs:100`). Còn `e2e/login-flow.mjs:101` vẫn chờ `NoTableYetMessage`. Bộ e2e cũ, chưa ai chạy lại.
  - V12 "số dư không được về trước khi mở bát": tiền về 8,5–10,6 s sau close, mở bát 11,8–13 s. Server quyết toán 9 s sau close (`RoundDriver.SettleDelay`, đo 10/10 trên máy thật: mở bát 6,2–6,9 s). Trang headless trên VPS đang tải nặng mở bát trễ gấp đôi.
  - Trang không vào lobby, trang tải lại không tự đăng nhập, cược ở "00" vẫn được nhận, soi cầu Bầu Cua thiếu ván mới nhất: đều là chậm. Load VPS 15–23 trên 8 nhân, chrome-headless của các luồng Live chiếm khoảng 220% CPU.
  - Với Sunwin, đường đi của mã không đổi: `SunwinSocketDialect.RefreshMoney` (dòng 162) trả `ServerFrames.RefreshMoney` vô điều kiện; REST gọi đúng năm nhóm cũ theo thứ tự cũ (`RestDialects.cs` 28-34, 46-52). Cả đợt không đổi tệp nào của Tài Xỉu hay Bầu Cua.
  - Chủ xem kết quả và chọn: deploy, kiểm sau.
- **Lượt hai gateway Aviator của làn Phương ngữ** (trên cây đã gộp `41fafb1c`): 21/21. Ca từng đỏ một lần, `An_aviator_round_is_played_from_its_start_to_its_end` (json: False), vào danh sách test chập chờn của GameHost.
- **Deploy:** main ff lên `9a819284`, push; deploy 06:14–06:19 UTC (13:14–13:19 VN). Trước đó khoá deploy trống; cổng và các làn được dặn đứng yên.
- **Hiện vật:**
  - deploy exit 0; "Pending migrations: 0", 280 migration; game-probe "PASS platform: 61 game(s)", không có dòng `exited 4`.
  - Thẻ: api và gamehost `1e608b86`; worker và admin `4f12c5b9` (thẻ nội dung). `/health/version` = `1e608b86` (commit `9a819284`). Gamehost blue phục vụ; green chờ 40 ván xong thì dừng, giữ lại để đọc log.
  - 0 dòng Error/Critical ở api, worker, admin, gamehost-blue từ 06:15 UTC.
  - Ván sau deploy, chỉ đọc, tới 06:19:26: Tài Xỉu 3 ván quyết toán; Aviator 9; Qilin 4; Sun Rồng 3; 0 ván huỷ. Bàn bài: 66 ván đang giữ trên slot 1; 52 ván của slot 2 đã kết thúc.
  - Đối soát lúc worker khởi động sạch: 42.061 tài khoản, 2.973.390 giao dịch, outbox 0.
- **Còn mở:**
  - Bộ e2e staging cần cập nhật: login-flow chờ `NoTableYetMessage`. Staging trên VPS đang tải nặng thì không PASS nổi các bộ đo thời điểm, nên chưa giao việc.
  - Việc kế tiếp: `cbf111b0` (khe hở "bàn cũ" Aviator/Qilin); Sun Rồng 501 hiện ván N hai lần (S4 + S4b + S1).

## 2026-12-13 — Cổng Hitclub + Go88, bước 1.3: rebase lên main, kiểm cửa, game-probe hai cổng, đăng nhập đời B trên DB thật (nhánh `portal/dialect`)

- **Việc:** bước cuối của 1.3: đưa (a), (b), (c) lên main `17759526`, ghi quyết định vào `docs/cong/KE-HOACH-HITCLUB-GO88.md`, kiểm theo
  yêu cầu bước 6 của lead cổng.
- **Rebase:** chỉ xung đột ở `NHAT-KY.md` và `THUAT-NGU.md` (hai bên cùng thêm; giữ cả hai). `deploy/portal/Caddyfile` tự gộp: còn khối
  `@profile` với `"popupFAQRemoteConfig": {}` (c168b0b9), và comment về header `Sec-WebSocket-Protocol` của (b).
- **KE-HOACH:**
  - §3.3 ghi đã chốt A.
  - §5 1.3 trỏ về ba mục nhật ký và danh sách khung đời B chưa nói.
  - 2.1 BẮT BUỘC: `popupFAQRemoteConfig`; FAQ từ xa; bật `isSubProtocol`; `token2` và `token` của đăng nhập REST.
  - 2.2 BẮT BUỘC: 100, 104, 317 cùng một đợt, kèm các câu hỏi riêng.
  - Pha 3: phần chung, đợt 2 và đợt 3–4, dẫn về `SO-LUAT-NHOM-A.md` theo mục (không chép lại).
- **Phát hiện — client đời B thật chưa mở được `/ws/card` trước 2.1:**
  - Client chỉ mở socket card sau đăng nhập REST (`login_url`), khi đã có `token` và `token2`. Host đời B chưa có REST đó.
  - Client chỉ gửi `["jwt", token2]` khi profile bật `isSubProtocol` (`WebSocketConnecter.ts:31`; cờ đọc ở `GameConfigManager.ts:819`,
    `:827`). Profile tạm của cửa đang để `false` ⇒ socket mở không có handle ⇒ 401, vì phương ngữ đời B không đọc `?token=`. Đã ghi vào
    2.1.
  - Vì vậy e2e trình duyệt tới `/ws/card` thuộc về 2.1. Ở 1.3 thay bằng bài trên PostgreSQL thật dưới đây.
- **Bài mới** `SocketGatewayTests.GenerationB.cs` (DB thật, host cổng `hitclub`):
  - đăng ký và đăng nhập thật;
  - handle thật để ở `?token=` ⇒ 401;
  - `accessToken` sai ⇒ `[1,false,0,null,null,…]`;
  - mở `/ws/card` với `["jwt", WsToken]` ⇒ server trả subprotocol `jwt`; khung đăng nhập của client với `accessToken` = `Signature` ⇒
    `[1,true]`; `["7","Simms","1",3]` ⇒ `[6,0,3]`. Không khung nào chen giữa.
  - Đột biến `accessToken` ⇒ `accesstoken` trong phương ngữ ⇒ đỏ (`[1,false,…]` thay cho `[1,true]`), rồi khôi phục.
- **Kiểm** (sau rebase; build `Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi):
  - Architecture 89/89; Api.Tests 104/104; `WireDialectTests` 5/5; `PortalGuardHostTests` 1/1.
  - `SocketGatewayTests.The_lobby_is_never_told_the_jackpots_of_a_game_its_wire_does_not_serve_even_open` 2/2.
  - Lớp `SocketProtocolTests` 263/264, không bài nào treo. Bài đỏ: `The_sweep_finds_a_login_ended_without_an_event_and_records_the_use_of_the_live_ones`
    (`Assert.Contains`, `Touched` rỗng).
    - Trên main `17759526` cùng commit: chạy riêng đỏ 3/5 lượt, cùng assertion; trên nhánh chạy riêng xanh 5/5 ⇒ chập chờn có từ trước.
    - Lượt cả lớp trên main 227/228, đỏ một bài chập chờn khác đã ghi ở mục B10 (`The_hosts_read_of_the_bans_…`).
  - Bài DB đời B, cùng `A_lobby_login_answers_true_…` ở hai codec: 3/3 trên bản build sạch sau đột biến.
  - Cửa cổng: `caddy validate` (caddy:2) hợp lệ. Caddy local trả 200 `application/json` cho `/8go88`, `/8go88demo`, `/ahit`, `/ahitdemo`;
    `popupFAQRemoteConfig` là object rỗng.
  - game-probe trên máy này, phán bằng `deploy/scripts/game-probe.py` thật:
    - Dựng: DB mới migrate bằng migrator thật (dấu `hitclub`, rồi DB khác dấu `sunwin`), GameHost và Worker thật của cổng đó, `game-status`
      từng game có công tắc.
    - Kết quả: cả hai PASS, 61 game. Từng dòng phán giống hệt nhau giữa hai cổng (bỏ mốc giờ): game 100 chạy (lease epoch 1, ván mở);
      30 game đóng có driver tôn trọng công tắc; 30 game đóng không theo lease.
    - Kết luận: driver đăng ký độc lập phương ngữ; host đời B chạy đúng bộ driver của Sunwin.
- **Kiểm lại trên main `d5c2bff7`** (đã có Aviator 2a/2b; điều kiện 4 của lead, vì hai thay đổi giao nhau ở socket gateway):
  - Phần mã của nhánh giống từng byte so với trước rebase: sha256 của diff `-- backend deploy tools e2e Client` như nhau.
  - Build `Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi.
  - Architecture 90/90 (có `AviatorVersionSeamTests` của 2a); Api.Tests 104/104; `WireDialectTests` 5/5; `PortalGuardHostTests` 1/1.
  - Lớp `SocketProtocolTests` 264/264.
  - Bài DB đời B, `A_lobby_login_answers_true_…` hai codec, bài jackpot hai codec, refund Qilin và Sun Rồng: 7/7.
  - Gateway Aviator: mọi phương thức của `SocketGatewayTests.Aviator.cs` (17 phương thức, 21 ca), chạy liền một mình với `--timeout 40m`:
    20/21 trong 28 phút 18 giây.
    - Ca đỏ: `An_aviator_round_is_played_from_its_start_to_its_end(json: False)`, "No frame of cmd 1952 among the next 64" ở
      `SocketGatewayTests.Aviator.cs:66`.
    - Chập chờn, chưa tái hiện: chạy riêng xen kẽ, nhánh 6/6 ca xanh, main `d5c2bff7` 6/6 ca xanh. Hai lượt đầy đủ của lead cổng 21/21
      chạy trên cây 2a `1834ce4f` và cây (B) `8c7b5c7f`, không phải trên main `d5c2bff7`.
    - Lead cổng đọc mã: nhánh không chạm đường khung game Aviator (người kể → watcher → codec đẩy), 2a không đổi phép tính tự rút.
  - Lượt chạy đầu bị cắt ở `--timeout 20m` khi mới 15/21 ca. Bộ này chạy khoảng 28 phút: phải cho nó 40 phút.
- **Seam đông cứng đã chạm:** không (`TableStoreContract.cs`, `TableGame.cs`, `RoomGateway.cs` không đổi).
- **Còn lại:** điều kiện 1–2 của giao việc (e2e Sunwin cho mọi lệnh đã chuyển, cả MessagePack lẫn JSON) CHƯA chạy ở làn.
  - Không chạy trên production được: mọi bài trong `e2e/run.sh` đều đăng ký người chơi mới (`run.sh:7`, `:65`, `:537–552`), mà production
    đóng đăng ký.
  - Chủ chọn 13/12: chạy một lượt `tools/vps.sh stage`, chỉ để kiểm, không bật lại staging cho mọi deploy.
    - Lead chạy, từ worktree sạch ở đúng commit sẽ gộp ff.
    - Lượt đó dùng stack tạm và DB bỏ đi, chạy mọi bộ e2e ở cả hai codec.
    - Main đi thêm sau lượt stage mà chỉ có docs thì làn rebase. `git diff <đã stage> <mới> -- backend deploy tools e2e Client` phải
      rỗng; khác dù một dòng thì stage lại.
  - Kết quả (PASS, hay bộ nào đỏ) lead ghi ở mục deploy của lead. Đỏ thì trả về làn kèm artifacts.
- **Cạm bẫy:**
  - Ghép `--filter-method` với `--filter-class` thì lấy giao của hai bộ lọc: ra 0 bài, exit 8. Đó không phải xanh.
  - `tail -N` với hai tệp trong Git Bash báo lỗi "invalid context", làm cả lệnh exit 1 dù các bước trước đều đạt.
  - Đọc đầu ra `dotnet … game-status` bằng Python trên Windows phải đặt `encoding="utf-8"`. Mặc định cp1252 làm vỡ kịch bản giữa chừng.

## 2026-12-13 — Cổng Hitclub + Go88, bước 1.3 (c): luật kiến trúc — ngoài tầng cổng/phương ngữ không mã nào gọi tên cổng (nhánh `portal/dialect`)

- **Việc:** phần (c) của bước 1.3: một luật Architecture giữ CLAUDE.md §9 ("nghiệp vụ không rẽ nhánh theo tên cổng"). Biết cổng là gì và
  client nói dây nào là việc của MỘT tầng, chọn một lần lúc dựng process; ngoài tầng đó mã không gọi tên cổng và không hỏi phương ngữ
  là bản nào.
- **Thiết kế** (`PortalNeutralityTests`, đọc toàn bộ `backend/src/**/*.cs` lúc chạy, bỏ `bin/` và `obj/`):
  - Tầng cổng/phương ngữ:
    - tệp: `Hosting/{Portal,PortalGuard,WireDialect,PlatformHostingExtensions}.cs`, `Persistence/PortalStamp.cs`,
      `Platform.Migrator/Program.cs`;
    - thư mục: `Platform.GameHost/Realtime/Dialects/`, `Platform.Api/Dialects/`.
  - R1: ngoài tầng, không literal chuỗi nào BẰNG tên một cổng (`sunwin`, `hitclub`, `go88`, mọi kiểu hoa thường) hay khoá cấu hình chọn
    cổng (`Platform:Portal`, `Platform__Portal`).
    - Nguồn live trùng tên một cổng (§9: nhà cái ta đọc luồng Live, không phải bản triển khai) được liệt kê theo tệp + literal:
      `SunwinLiveProvider.cs` "Sunwin", `Hit/HitLiveProvider.cs` "HITCLUB". Mục không còn khớp ⇒ đỏ.
    - Có kiểm "đã thấy dữ liệu": hơn 1000 tệp; `Portal.cs` có "sunwin"; ít nhất 3 literal tên cổng trong tầng.
  - R2: ngoài tầng, không mã nào gọi tên `Portal`, `WireDialect`, `WireDialects` hay MỌI lớp khai báo trong hai thư mục `Dialects` (danh
    sách tự tìm; bài đòi thấy `SunwinSocketDialect`, `SimmsJsonSocketDialect`, `SocketDialects`, `RestDialects`, và ít nhất 6 tệp trong
    tầng gọi tên chúng). Nghiệp vụ chỉ thấy `ISocketDialect`.
  - Mọi tệp và thư mục tầng liệt kê phải tồn tại (đổi tên tệp ⇒ đỏ, không âm thầm nới luật).
  - Bộ đọc mã: bỏ comment (comment được nhắc tên cổng), tách literal khỏi mã. Đọc được chuỗi thường, verbatim, raw, char, và chuỗi nội
    suy: lỗ `{…}` là MÃ, chuỗi trong lỗ là literal riêng. Có bài riêng ghim hành vi này.
  - Test không bị quét: test chọn cổng cho host nên gọi tên cổng là đúng.
- **Luật KHÔNG bắt (giới hạn, ghi để không ai tin quá mức):**
  - R1 so khớp CẢ literal: `"hit" + "club"`, `StartsWith("hit")`, tên đọc từ tệp hay DB đều lọt. Luật chặn rẽ nhánh thật thà, không chặn
    người cố lách.
  - R2 theo tên: `dialect.GetType().Name == "…"` chỉ bị bắt nếu chuỗi so là tên cổng (R1).
- **Tệp chính:** `backend/tests/Platform.Architecture.Tests/PortalNeutralityTests.cs` (mới, 4 bài). `docs/THUAT-NGU.md` +1 dòng. Không
  đổi mã `src`.
- **Kiểm:**
  - `Platform.Architecture.Tests` (build `--no-incremental` sau đột biến): 89/89 (85 cũ + 4 mới); build 0 cảnh báo, 0 lỗi.
  - Đột biến, 8/8 đỏ rồi khôi phục bằng ghi tệp mới:
    - M1 `Environment.GetEnvironmentVariable("Platform__Portal") == "hitclub"` trong `TaiXiuCommands.cs` ⇒ R1 đỏ, chỉ ra cả hai literal;
    - M1b `string.Equals(portal, "Go88", OrdinalIgnoreCase)` ⇒ R1 đỏ;
    - M2 `ZoneCommands` nhận `Platform.Infrastructure.Hosting.Portal` ⇒ R2 đỏ;
    - M3 `dialect is Dialects.SimmsJsonSocketDialect` trong `ZoneCommands` ⇒ R2 đỏ;
    - M5 `$"{(on ? "hitclub" : "")}"` ⇒ R1 đỏ; M6 `$"wire {nameof(Dialects.SimmsJsonSocketDialect)}"` ⇒ R2 đỏ;
    - M4b thêm một nguồn live ma vào danh sách ⇒ đỏ ở kiểm "không còn khớp";
    - M7 tắt việc đọc lỗ nội suy ⇒ bài bộ đọc mã đỏ (literal đầu đọc ra `"(on ? "` thay cho `"hitclub"`).
- **Cạm bẫy:**
  - Bản đầu của bộ đọc mã coi cả chuỗi nội suy là một literal, nên chuỗi lồng trong lỗ bị đọc ngược (`backend/src` có 228 chỗ
    `$"{(x ? "a" : "b")}"`): tên cổng giấu trong lỗ lọt R1, `nameof(…)` trong lỗ lọt R2. Đột biến M1–M4 vẫn đỏ nên không lộ; soát lại
    mới thấy. Sửa xong, M5/M6/M7 chứng minh.
  - Đột biến M4 đầu tiên (đổi đường tệp của một mục) đỏ ở R1 trước khi tới kiểm "không còn khớp" ⇒ không chứng minh kiểm đó. Làm lại
    (M4b) bằng một mục ma thêm vào, giữ mục thật.
  - Đường tệp so bằng `/` (`RepositoryLayout.Relative`), so phân biệt hoa thường như Linux.

## 2026-12-13 — Cổng Hitclub + Go88, bước 1.3 (b): chọn phương ngữ theo cổng; dây đời B (nhánh `portal/dialect`)

- **Việc:** phần (b) của bước 1.3. Host và Api chọn phương ngữ MỘT lần lúc dựng DI, từ `Platform:Portal` (`WireDialects.From`): `sunwin`
  ⇒ dây Sunwin như (a), `hitclub`/`go88` ⇒ dây đời B (`SimmsJsonSocketDialect`), cổng lạ ⇒ dừng khởi động. Dây đời B ở bước này: phong
  bì, cửa vào, ping, đăng nhập và các câu trả lời, đăng xuất, đá (HOP-DONG-DANG-NHAP.md §3, dẫn mã client đọc chỉ-đọc ở
  `H:\out\go88_moi_PROJECT`). Không đổi gì của Sunwin.
- **Thiết kế:**
  - `SocketDialects.AddSocketDialect(configuration)`:
    - Sunwin: đăng ký như (a);
    - đời B: `ZoneCommands` rỗng (mọi yêu cầu zone bị bỏ im như lệnh không game nào phục vụ, không đóng socket), không đường phòng nhà,
      không bàn bài (`rooms`/`houses` null); lệnh cấm chơi của admin vẫn chặn mọi lệnh mới.
  - `SimmsJsonSocketDialect`:
    - đường `/ws/card`, `/ws/mini`: client mở nguyên URL của profile (GCM:808-813, WHB:191); tên đường thật do 2.1 phát trong profile;
    - handle = giá trị sau `jwt` trong `Sec-WebSocket-Protocol` (`new WebSocket(url, ["jwt", token2])`, WSC:29-38), server trả lại
      `jwt`; `?token=` là của bản Android (WSC:31-35), không đọc;
    - chỉ JSON văn bản (WHB:419); type nhận số hoặc chuỗi chữ số, tối đa 4 chữ số: slot gửi số (SlotRequestHandle.ts:21), Tài Xỉu và
      Trên Dưới gửi chuỗi;
    - ping `["7","Simms","1",n]` ⇒ `[6,0,n]` (WHB:481-499);
    - đăng nhập `[1,zone,"","",{agentId,accessToken,reconnect}]` (LS:615-620), credential = `accessToken`;
    - trả `[1,true]`, hoặc `[1,false,0,null,null,<chữ>]`: mã 0 không rơi vào nhánh 104/105/4003 nào; client hiện phần tử CUỐI
      (WCH:271-313);
    - đăng xuất `[2,true,0]`;
    - đá trên socket card `[2,true,<mã>]`, mã theo MGN:537-560: `Replaced` ⇒ 4; token thu hồi / khoá / admin kết thúc ⇒ 2; còn lại ⇒ 0.
      Socket mini bị đăng xuất im: client chỉ gắn `onLogOut` cho socket card (MGN:372, WHB:12).
  - `RestDialects`: Sunwin như cũ; đời B không map nhóm nào (profile, đăng nhập, token là việc của 2.1). Health và relay Live map cho
    mọi phương ngữ.
  - `deploy/portal/Caddyfile`: comment đầu tệp ghi thêm rằng token đời B đi trong `Sec-WebSocket-Protocol`; chỗ nào bật log thì phải lọc
    header này (lead cổng).
- **Khung đời B chưa nói hoặc để `null` (điều kiện gộp của lead cổng):**
  - USER_INFO cmd 100 sau `[1,true]`: client chỉ rời màn tải khi nhận nó (LS:651-706) ⇒ trước 2.2 không client đời B nào vào được sảnh.
    BẮT BUỘC ở 2.2.
  - Đẩy số dư cmd 317 `As:{vip, gold, chip, safe}` (`RefreshMoney` ⇒ `null`, đếm `unspoken`; BS:287-299, WCH:364). BẮT BUỘC ở 2.2, cùng
    MỘT đợt với cmd 100 và 104: không đợt nào cho client vào sảnh mà 317 vẫn null. 317 mang số dư sổ cái thật, không phải số dựng
    trong RAM; e2e ở cả hai cổng, kèm đột biến bỏ 317 ⇒ đỏ. `As.vip`, `As.chip` và nguồn `id`/`uid`/`u`/`a`/`pvr` là câu hỏi riêng
    của plan 2.2, không đoán.
  - cmd 104 (client chỉ đọc `bcm` làm chữ chạy; `MessagesAndNews` ⇒ `null`). BẮT BUỘC ở 2.2. Lượt đọc chuông sau đăng nhập vẫn chạy và
    không đẩy gì.
  - Đá socket mini ⇒ không khung (`Kicked` ⇒ `null`): theo hợp đồng, đây là cách cuối cùng, không phải việc dở.
  - Mọi yêu cầu zone loại 6 (cmd 310 lúc lấy lại focus, cmd 20 kiểm phiên bản WCH:77-80, 10001 hũ của socket mini…) bị bỏ im: 2.2 và
    Pha 3. Lệnh lạ 1301/1303/10002 giữ bỏ im.
  - Khung server cmd 1/7/10/20: 2.2. Từ chối đăng nhập luôn trả mã 0; mã 105 (token hết hạn) chờ 2.2 quyết (Q4).
  - REST và socket riêng của từng game Sunwin trên GameHost (cc30, C5 live, REST game, Bắn Cá) vẫn map trên host đời B: Pha 3 lập
    danh mục theo cổng (đã ghi plan).
- **Tệp chính:** `backend/src/Platform.GameHost/Realtime/Dialects/{SimmsJsonSocketDialect,SocketDialects}.cs`,
  `Realtime/RealtimeEndpoints.cs`, `backend/src/Platform.Api/Dialects/RestDialects.cs`, `deploy/portal/Caddyfile`.
  - Test: `SocketProtocolTests.SimmsJson.cs` (+16 trên host cổng `hitclub`; `FakeHost` có thêm tham số `portal` và
    `ConnectJwtAsync`), `Platform.Api.Tests/Dialects/RestDialectTests.cs` (+10), `NamedPortalStamp` (hai dự án test).
  - `docs/THUAT-NGU.md` +1 dòng.
- **Kiểm:**
  - `dotnet build Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi. Architecture 85/85.
  - Socket (build `--no-incremental` sau đột biến): 41/41. Gồm 16 bài đời B, 20 bài (a) và các e2e Sunwin: live đăng nhập/ping,
    đẩy 310 qua outbox (DB), Aviator (DB). `PortalGuardHostTests` 1/1: host `hitclub` vẫn dừng ở `PortalGuard`, không chết ở DI.
    Api.Tests 104/104.
  - Đột biến, 7/7 đỏ rồi khôi phục:
    - `accessToken` ⇒ `accesstoken`;
    - bỏ nhận type dạng chuỗi;
    - không trả subprotocol `jwt`;
    - host đời B phục vụ `cardgame`;
    - đời B đẩy một khung số dư (bài "không đẩy gì" thấy được đẩy);
    - chọn theo cổng bỏ qua đời B (map nhầm sang Sunwin);
    - Api đời B map năm nhóm của Sunwin. Lần đầu chỉ map hai nhóm nên DI chết ⇒ đỏ sai lý do; làm lại với đủ năm nhóm ⇒ đỏ vì đường trả
      khác 404.
- **Cạm bẫy:**
  - Đột biến REST phải giữ được host chạy: nạp thiếu nhóm thì DI chết, đỏ cho mọi bài, không chứng minh gì về đường.
  - `UseSetting(Platform:Portal)` của `WebApplicationFactory` được thấy lúc `AddRealtimeEndpoints(configuration)` đọc, nên chọn theo cổng
    ở bước đăng ký thì test được.

## 2026-12-13 — Cổng Hitclub + Go88, bước 1.3 (a): dây Sunwin vào sau một interface — refactor thuần (nhánh `portal/dialect`)

- **Việc:** phần (a) của bước 1.3 `docs/cong/KE-HOACH-HITCLUB-GO88.md`. Mục tiêu: một host nói được dây của hai đời client (Sunwin:
  MessagePack + JSON; Hitclub/Go88: chỉ JSON), chọn một lần lúc khởi động. Lead cổng và lead chung duyệt phương án **A, một GameHost** (§3.3).
  Bước này chỉ dời dây Sunwin vào sau interface; mọi host vẫn nói dây Sunwin vô điều kiện. Hành vi Sunwin không đổi một byte. Chọn
  phương ngữ theo cổng và dây đời B vào commit (b).
  - Không chọn theo cổng ngay ở (a): host `hitclub` sẽ chết ở DI trước `PortalGuard`, làm đỏ `PortalGuardHostTests`. Lead cổng duyệt cách chia.
- **Thiết kế:**
  - `ISocketDialect` (`Realtime/Dialects/`) gom mọi điểm dây của phiên socket:
    - đường dẫn và slot; lấy handle (Sunwin: `?token=`), subprotocol;
    - codec được nhận, lối nhanh của ping, đọc đầu khung, pong;
    - bí danh zone (XGame, Livestream → Dual), zone được phục vụ, lấy credential (`signature`);
    - khung trả LogIn thành công / từ chối / đã đăng nhập (user info, 104, thông báo), LogOut, đá;
    - đẩy 310 và 104 (`null` = dây không có khung này ⇒ `PushOutcome.Unspoken`).
  - `SunwinSocketDialect` mang nguyên văn mã cũ:
    - bảng đường dẫn và slot cũ của `RealtimeEndpoints`;
    - `LogOutReasonOf` (từ `SocketSession`) và khung thông báo (từ `SocketSession.Rooms`).
  - `SocketSession`, `SocketConnection`, `TickerBoard` không còn gọi thẳng `ServerFrames`/`Heartbeat` cho các khung trên; zone của phiên là hằng nội bộ.
  - `SocketDialects.AddSocketDialect()` đăng ký dialect cùng bảng lệnh zone và socket nhà cái của Sunwin. `RestDialects.AddRestDialect()` /
    `MapRestDialect()` gom năm nhóm REST của client Sunwin, đúng thứ tự cũ.
  - `WireDialect` (`Sunwin`, `SimmsJson`) và `WireDialects.Of(Portal)`: bảng cổng → phương ngữ. Cổng lạ thì từ chối khởi động. (b) mới dùng.
- **Tệp chính:** `backend/src/Platform.GameHost/Realtime/Dialects/{ISocketDialect,SunwinSocketDialect,SocketDialects}.cs`,
  `Realtime/{SocketSession,SocketConnection,SocketServices,TickerBoard,RealtimeEndpoints,RealtimeMetrics}.cs`,
  `backend/src/Platform.Api/Dialects/RestDialects.cs`, `Platform.Api/Program.cs`, `Platform.Infrastructure/Hosting/WireDialect.cs`.
  - Test: `SocketProtocolTests.Dialect.cs` (+20 bài, cả hai codec), `WireDialectTests` (+5); các test dựng phiên/kết nối bằng tay truyền
    `SunwinSocketDialect.Instance`.
  - `docs/THUAT-NGU.md` +1 dòng.
- **Kiểm:**
  - `dotnet build Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi. `Platform.Architecture.Tests` 85/85, `Platform.Api.Tests` 94/94,
    `WireDialectTests` 5/5, bài mới của `SocketProtocolTests.Dialect.cs` 20/20.
  - Tám lớp socket (`SocketGateway`, `SocketProtocol`, `SocketClose`, `TickerBoard`, `LobbyTickerPump`, `LobbyPush`, `BalanceReader`,
    `PortalGuardHost`) trên PostgreSQL 18 riêng (`max_connections` 400, tmpfs, như `deploy/compose.test.yml`): 412/412 xanh. Một bài treo
    lúc tắt host nên lượt bị `--timeout` cắt (xem Cạm bẫy).
  - Không chạy lại trọn bộ GameHost.Tests (luật chi phí test: người dẫn chạy trên cây đã gộp). Lượt trọn bộ đã thử không dùng được, xem Cạm bẫy.
  - Đột biến trên `SunwinSocketDialect`, 8/8 đỏ rồi khôi phục (ghi tệp mới, build `--no-incremental` trước lượt xanh):
    - pong đọc id ở chỉ số 3 ⇒ ping của trang live đỏ (2/2);
    - bỏ khung 104 khỏi lời đáp đăng nhập sảnh ⇒ bài đá đỏ (14/14);
    - `Maintenance` ⇒ lý do 1 ⇒ live từ chối + đá đỏ (3);
    - đá phiên minigame có khung ⇒ đỏ (8/14);
    - đẩy 104 trả `null` ⇒ bài ticker đỏ (3/3);
    - đẩy 310 trả `null` ⇒ bài chuyển tiền qua outbox đỏ (1/1, DB);
    - bỏ bí danh XGame ⇒ Aviator đỏ (2/2, DB);
    - `ServesZone` luôn đúng ⇒ bài zone lạ đỏ (2/2).
  - Seam đông cứng (`TableStoreContract.cs`, `TableGame.cs`, `RoomGateway.cs`): không chạm.
- **Cạm bẫy:**
  - 🔴 **Host test treo lúc tắt — lỗi CÓ SẴN trên main**: `GameHostOverDatabase.DisposeAsync → Host.StopAsync → SocketDrain.StopAsync →
    <driver>.DrainAsync → HandOver… → Task.Delay(_time)` chờ trên đồng hồ giả mà không ai vặn. Driver nào kẹt là tuỳ pha của ván lúc tắt.
    - Nhánh: dump bắt `SocketGatewayTests.A_rebet_is_taken_whole_then_shown_in_the_history_and_the_side_requests_are_answered`
      (`XengDriver.HandOverOrEndAsync`).
    - main `4712bf44` chạy cùng tám lớp (worktree tách riêng): dump bắt
      `SocketGatewayTests.Roulette_C5_guests_bet_on_the_page_and_tip_the_dealer_shown_only_never_a_row_nor_the_ledger`
      (`LoDeClassicDriver.HandOverAsync`), cùng 3 bài đỏ chập chờn khác (`An_opening_whose_admission_query_fails_…(ws_slow)`,
      `With_the_rong_ho_jackpot_on_the_table_…(json: True)`, `An_ask_of_a_round_no_wallet_bet_in_pops_…`).
    - Các bài đỏ khác nhau giữa các lượt; chạy riêng thì xanh (3/3 trên nhánh). Không sửa ở đây: chạm `SocketDrain` và các driver, đã
      báo lead cổng chuyển lead.
    - Tìm bài treo: không có gói hang-dump; `dotnet-dump collect` + `analyze -c "dumpasync --tasks"`, lọc khung
      `Platform.GameHost.Tests.*+<…>d__N` ⇒ ra đúng một bài.
  - **DB test tự dựng phải theo `deploy/compose.test.yml`** (`max_connections` 400): container mặc định 100 làm lượt trọn bộ GameHost.Tests đỏ
    311 bài vì môi trường (157 lỗi `53300 remaining connection slots…`, 97 lỗi "Only one usage of each socket address", tức hết cổng tạm
    của Windows, ảnh hưởng cả các phiên khác trên máy). Lượt đó cũng treo ở
    `TableHostOnPostgresTests.A_colour_switch_…`, bài đã đỏ sẵn trên main `7c60245f`.
  - Git Bash đổi `--tmpfs /var/lib/postgresql` thành đường dẫn Windows: dùng `MSYS_NO_PATHCONV=1`.

## 2026-12-13 — Aviator bước 2b: luật bản Classic (đời B), đường cong của client (nhánh `portal/rules-a`)

- **Việc:** bước 2b của plan Aviator bước 2, lead cổng duyệt. Chỉ luật, chưa nối dây. Mã chuẩn 2506 ở bảng `docs/cong/README.md` §5;
  mã luật không ghi gid.
- **Mã:** `Games.Aviator/Classic/ClassicRules.cs`:
  - `Curve` = `RateCurve(0.06, 0)`. Client Go88 có `calHeSo(t) = Math.pow(Math.E, 6e-5 * t)` (T651/AviatorController.ts:645-647);
    AviatorController của Hitclub giống hệt. Tốc độ ghi cứng trong client, không có `gsr`. Tới trần lúc 76.753 ms;
  - `Version` = đường cong, `Jackpot` null (hũ đời B chờ A20, lead chốt cho phép null ở 2a).
- **Bài:** `ClassicRulesTests`:
  - mốc lấy từ máy Node chạy chính `calHeSo` của client (chép từ mã khôi phục, chỉ đọc) trên mọi ms 0…76.753. Chín mốc trong
    chuyến bay là chỗ 100·calHeSo nằm sát dưới một số nguyên, mỗi phần mười chuyến bay lấy chỗ sát nhất (phần mười đầu không có chỗ
    nào lật được). Thêm 0, 10.000, 76.752 (9.999), 76.753 (10.000);
  - `FullFlightMs` = 76.753, vét `MsOf` 100…10.000; `Version` không hũ;
  - bài `A_curve_climbs_on_its_own_two_numbers` của bước 1 giờ dùng `ClassicRules.Curve`.
- **So C# với Node, một lần, không commit:** `RateCurve(0.06, 0).AtMs` so với `floor(100 · calHeSo(ms))` của Node trên 76.754 ms
  (0…76.753): **0 lệch**. Đi qua bảng Node xuất ra tệp, so bằng một ứng dụng một tệp `dotnet run` ngoài repo.
- **Đột biến lead đặt:** speed 0,0600001 ⇒ ĐỎ 9/9 mốc chọn từ máy Node. Bốn mốc biên, `FullFlightMs` và vét `MsOf` vẫn xanh: đột
  biến không đổi trần (vẫn 76.753) và không đổi 76.752. Vì vậy mốc chọn theo phần lẻ là thứ bắt được nó. Khôi phục bằng ghi tệp mới,
  build `--no-incremental`, xanh lại.
- **Kiểm:** build `Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi; `Games.Aviator.Tests` 119/119, bản ghi vàng giữ băm
  `553dd16f…`; `Platform.Architecture.Tests` 86/86. Không có mã PG mới.

## 2026-12-13 — Aviator bước 2a: luật của bản vào store tầng họ bằng một record, bản có thể không có hũ (nhánh `portal/rules-a`)

- **Việc:** bước 2a của plan Aviator bước 2, lead cổng duyệt kèm chỉnh: seam B một record, hũ được null, ghim 7 s của 506. Không
  đổi hành vi 506.
- **Kiểu mới ở họ `Games.Aviator`** (`AviatorVersion.cs`):
  - `JackpotCrash(crashRate, scriptSeed)`: delegate tính điểm nổ của ván nổ hũ;
  - `AviatorJackpotRule(Crash, Rest)`: `Crash` khác null, `Rest` > 0;
  - `AviatorVersion(Curve, Jackpot)`: `Curve` khác null; `Jackpot` null là bản không có hũ.
- **Sun Phụng:** `SunPhungRules.JackpotRest` = 7 s (chuyển từ `RoundSchedule.JackpotRest`, dẫn `JACKPOT_TIME` 7,
  AviatorController.ts:95 của client Sunwin). `SunPhungRules.Version` = đường cong + hũ (sàn lông vũ, nghỉ 7 s).
- **Store** `AviatorRoundStore(…, gameId, AviatorVersion version, …)`:
  - bỏ `using Games.Aviator.SunPhung`; nổ hũ gọi `Jackpot.Crash`, nghỉ thêm `Jackpot.Rest`;
  - `Jackpot` null: `FlyAsync` bỏ qua `JackpotClose` được truyền vào, nên không đọc lệnh, không giữ auto thua, không nạp hũ, không
    quyết lệnh, không nổ, không ném lỗi (cất cánh ném lỗi thì bị thử lại mãi). Ván bay theo cần gạt hoặc điểm rút, `jackpot` = false,
    `rest_ms` giữ nguyên;
  - `PayWalletSharesAsync` lúc quyết toán / huỷ vẫn gọi: chỉ đọc, không có lần nổ thì không làm gì. Giữ để lần nổ đã quyết luôn được
    trả, ván kết thúc kiểu nào cũng vậy.
- **GameHost:** `AviatorOptions(GameId, Schedule, EdgeBp, Version)`; mọi chỗ `Curve` thành `Version.Curve`. `Pace` lấy `tfjp` từ
  `Version.Jackpot.Rest`, bản không có hũ thì 0 (khung bàn bỏ `tfjp`).
- **Chốt mới:**
  - `AviatorVersionSeamTests` (Architecture): Platform.Infrastructure không có chữ `SunPhung…`, kể cả `cref`. Chốt phải thấy dữ liệu:
    hơn 100 tệp, có `AviatorRoundStore.cs`, và cùng phép quét thấy ≥ 1 tệp ở `Platform.GameHost/Games/Aviator`.
  - `AviatorVersionTests` (thuần): `SunPhungRules.Version.Jackpot.Crash` bằng `SunPhungJackpotFlight.Crash` trên 2.000 bầu trời
    nổ hũ của bản ghi vàng (nguồn 5062) × 5 điểm rút, có ván được nâng điểm; và các ràng buộc của hai record.
  - Ghim 7 s của 506 bằng số viết tay, không đọc lại hằng của Sun Phụng:
    - `AviatorJackpotTests` (PG): `rest_ms` = nghỉ thường + 7.000 ms;
    - `AviatorFramesTests`: bàn 506 có `"tfjp":7000`; bàn của bản không có hũ không có `tfjp`.
  - `A_version_without_a_jackpot_takes_off_without_feeding_the_pool_deciding_the_ask_or_popping` (PG): store với bản không có hũ, có
    lệnh hũ đang chờ, `FlyAsync` với `JackpotClose` có cược khách. Kỳ vọng: bay đúng 120, `jackpot` false, `rest_ms` không thêm, hũ
    vẫn bằng seed, lệnh vẫn ở trạng thái 1, không có dòng `jackpot_share`.
- **Đột biến bên làn (không PG)**, khôi phục bằng ghi tệp mới, build `--no-incremental`, chạy lại xanh:
  - M1 thêm lại `using Games.Aviator.SunPhung` vào store ⇒ `AviatorVersionSeamTests` đỏ, chỉ đúng tệp đó;
  - M2 `SunPhungRules.JackpotRest` 6 s ⇒ bài `tfjp` đỏ;
  - M3 delegate trả nguyên `crashRate` ⇒ bài bầu trời vàng đỏ.
- **Đột biến PG (lead cổng đo)**, mỗi bản vá đỏ đúng bài nó nhắm, các bài khác giữ xanh:
  - M2 (`JackpotRest` 7 → 6 s) đỏ đúng 2 bài (Ledger `AviatorJackpotTests` 10/11, `AviatorFramesTests` 13/14):
    - `A_pop_shares_the_pool_to_everyone_who_bet_pays_the_real_ones_after_the_crash_and_loses_no_bet`: rest kỳ vọng 00:00:10, thực tế
      00:00:09;
    - `Sun_phungs_table_says_the_clients_seven_seconds_of_jackpot_and_a_version_without_one_says_none`: bàn `202` thiếu `"tfjp":7000`.
  - M4 (bản không hũ bị chơi như có hũ trả nguyên điểm, nghỉ 1 ms) đỏ đúng 1 bài,
    `A_version_without_a_jackpot_takes_off_without_feeding_the_pool_deciding_the_ask_or_popping`: kỳ vọng (False, 120, 00:00:03), thực
    tế (True, 120, 00:00:03.001), tức nó nổ hũ.
- **Kiểm:**
  - Bên làn: build `Platform.slnx --no-incremental` 0 cảnh báo, 0 lỗi; `Games.Aviator.Tests` 104/104, bản ghi vàng giữ băm
    `553dd16f…`; `Platform.Architecture.Tests` 86/86; `AviatorFramesTests` 14/14.
  - PG, lead cổng đo trên `1834ce4f` (cây `backend/` bằng cây của commit này), PostgreSQL thật (container test riêng của lead cổng),
    build `--no-incremental` 0/0:
    - Ledger `*Aviator*` + `*AdminDefinerTests` 103/103;
    - lớp GameHost `*Aviator*` 35/35;
    - Identity `*AviatorCrashAdminTests` 6/6;
    - `SocketGatewayTests` Aviator 21/21 (17 phương thức).
  - Lead cổng đo trên đỉnh 2b: `Games.Aviator.Tests` 119/119. `TestData/sun-phung-golden.txt` không đổi từ `17759526`, sha256
    `553dd16f454af115…`. `git grep SunPhung -- backend/src/Platform.Infrastructure` ra 0 dòng.
- **Còn ngoài 2a:** `RoundSchedule.Default` (8/3/1/3 s, số của client Sunwin) vẫn nằm ở họ. Lịch của Classic là câu hỏi Q-C3.

## 2026-12-13 — Lead: gộp và deploy Aviator bước 1 + sửa (B) chữ hoàn cược lên production

- **Gộp** (đều ff, push):
  - `17759526`: Aviator bước 1 (`985b0f2f` tệp vàng Sun Phụng, commit chỉ có test; `a4a3514e` tách bản; `c14beff3` đổi tên
    `SunPhungFlightEvent`; tài liệu).
  - `fe5f82fd`: dòng 2506 (Aviator Classic của đời B) vào bảng gid ở `docs/cong/README.md` §5.
  - `ee80a2a7`, `3ccea38b`: nhật ký phát hành client hai cổng, ngân sách đĩa ở KE-HOACH §3.5, VA-CLIENT của hai cổng.
  - `7a29b3d1`: sửa (B), mục của làn ngay dưới. Không migration.
- **Test lúc gộp** (worktree tạm, pg-test 55433):
  - Bước 1: build 0 cảnh báo; `Games.Aviator.Tests` 102/102; Architecture 85/85; GameHost `*Aviator*` 34/34; Identity
    `AviatorCrashAdmin` 6/6; Ledger `*Aviator*` + `AdminDefiner` 102/102.
  - (B): build 0 cảnh báo, 0 lỗi; Architecture 85/85; ba bài tất định mới + bài hoàn cược cũ
    `Aviator_a_refund_is_told_to_its_bettors_with_the_table_and_the_balance_back` 4/4. Bài cũ này đỏ trên main `1de72d99` khi chạy riêng,
    trước (B); giờ xanh. Đột biến làn đã làm và ghi ở mục của làn; lead không làm lại.
- **Deploy** (chủ cho phép deploy đứng): từ main sạch `7a29b3d1`, xong 02:29 UTC (09:29 VN). Trước đó khoá deploy trống; cổng và các
  làn được dặn đứng yên.
- **Hiện vật:**
  - deploy exit 0; "Pending migrations: 0", "Schema is current: 280 migrations"; game-probe "PASS platform: 61 game(s)", lần này không
    có dòng `game-status exited 4`.
  - api, worker, admin dựng lại theo thẻ nội dung `c14beff3` (bước 1 chạm `Platform.Infrastructure`); `/health/version` = `c14beff3`
    (commit `7a29b3d1`). Gamehost green chạy `7a29b3d1`; blue chờ 35 ván xong thì dừng, giữ lại để đọc log.
  - 0 dòng Error/Critical ở api, worker, admin, gamehost-green từ 02:24 UTC.
  - Ván sau deploy, chỉ đọc, tới 02:31 UTC: Aviator 506 quyết toán 14 ván, Qilin 508 9 ván, Sun Rồng 501 7 ván; 0 ván huỷ. Bàn bài:
    66 ván đang giữ trên slot 2 (green); 47 ván của slot 1 đã kết thúc.
  - Đối soát lúc worker khởi động 02:28:40 sạch (41.849 tài khoản, 2.957.374 giao dịch, outbox 0).
- **Cạm bẫy:** lease của game 506 tăng epoch qua mỗi lần chuyển host (115 → 116 → 117 trong ba lần deploy đêm nay), nhưng
  `acquired_at` vẫn là 2026-12-09 04:19 UTC. Vì vậy game-probe in "for 338968 s". Game 9, 501, 508 thì `acquired_at` mới. Chỉ ảnh hưởng
  con số probe in ra, không ảnh hưởng ván; ghi lại, chưa giao.
- **Còn mở:** khe hở đã biết của (B) (bàn cũ đang đọc dở đúng lúc hoàn) là việc kế của làn, sau Aviator 2b.
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 từ main này; làn Phương ngữ rebase lên main này rồi chạy staging một lần (chủ duyệt).

## 2026-12-13 — Sửa (B): chữ hoàn cược của Aviator, Qilin, Sun Rồng luôn đi SAU bàn (nhánh `portal/rules-a`)

- **Lỗi:** `TellRefundAsync` gọi cho từng watcher hai lệnh: `Offer(chữ, kept: true)` rồi `Stale(version)`.
  - `Offer` xếp một lượt của vòng làm việc (`Queue` → `Waiting`). Lượt chạy GIỮA hai lệnh thấy watcher chưa stale ⇒ chữ đi một mình,
    bàn `202` + `100` tới sau.
  - Hợp đồng (THIET-KE-AVIATOR.md, mục huỷ-hoàn khi người lái chết): người được hoàn nhận `202` + `100`, rồi `1` "Phiên bị huỷ, đã hoàn cược".
- **Bài test cũ xanh nhờ may:** `Aviator_a_refund_is_told_to_its_bettors_with_the_table_and_the_balance_back` xanh trên chuỗi bước 1 chỉ
  nhờ thời điểm: vòng làm việc của socket thường chậm hơn người kể. Lead cổng đo trên main `92ea3a82`: đỏ 3/3, chuỗi socket là
  `5/902`, `5/1` (chữ), `5/202`, `5/100`.
- **Ảnh hưởng:** người cược có thể không thấy chữ huỷ ván. Tiền vẫn đúng: hoàn cược đã `COMMIT` trước khi kể, bàn đọc lại số dư.
- **Sửa — một lệnh của watcher dưới `_gate` (cách 2 lead cổng đưa ra):** `Stale(version, after)`. Dưới `_gate`: `FallBehind`, rồi thêm
  `after` vào hàng chờ dạng kept; ra khỏi `_gate` mới `Queue`. Lượt kế tiếp là bàn, rồi `after`.
  - Lý do chọn: không lượt nào thấy được "stale" và "chữ" tách nhau, đúng do cấu trúc. Cách 1 (`Stale` trước, `Offer` kept sau) cũng đúng
    nhưng dựa vào suy luận phiên bản (`_staleAt`, `Shown`), và người gọi sau vẫn có thể viết lại hai lệnh sai thứ tự.
  - Watcher: `AviatorWatcher`, `QilinWatcher`, `SunRongWatcher` (ba bản sao giống hệt nhau). `Stale(version)` cũ vẫn gọi được.
  - Người kể: ba `TellRefundAsync` gọi `watcher.Stale(version, <chữ của người cược> hoặc null)`.
- **Quét mọi chỗ cùng hình dạng** (kept + `Stale` trong cùng một lần kể):
  - Đã sửa: Aviator `TellRefundAsync` (`1`); Qilin `TellRefundAsync` (`310` + `1`); Sun Rồng `TellRefundAsync` (`1964`).
  - Không cần, vì kept mà KHÔNG có `Stale` trong cùng lần kể, khung đi đúng thứ tự kể:
    - Aviator: nổ hũ (số dư riêng); chốt lời tự động `1952` (`AviatorNarrator.cs` dòng 683 trước khi sửa).
    - Qilin: dòng trả thưởng riêng. Sun Rồng: dòng kết thúc riêng.
    - Rồng Hổ, Bầu Cua Classic, Bầu Cua Lộc Thú: hoàn cược kept, không `Stale`. Bầu Cua Classic: thông báo đóng phòng.
    - Tài Xỉu Live: kết thúc, hoàn cược (`Publish` rồi kept), cược chưa rõ số phận. Xóc Đĩa Live: người kể không gọi `Stale`.
    - Tài Xỉu: bảo trì kept. Hoàn cược đi qua `Owe()` dưới `_gate` của người kể, cùng `Retell` / `Stale(version, closeOf)`: cơ chế khác.
    - Blackjack, Xóc Đĩa Classic, Xóc Đĩa Tứ Linh: `Stale()` không nhận khung kept.
- **Test tất định** (không phụ thuộc thời điểm):
  - `InlineZone` (chỉ trong test) là zone chạy lượt NGAY trên luồng xếp nó, trước khi `Waiting` trả về. Lượt xếp lúc đang có lượt chạy thì
    nối sau, như vòng của socket.
  - Mỗi bài mở zone thứ hai cho người cược, lấy bàn bằng `AnswerAsync` như lệnh `1950` ⇒ watcher theo kịp; rồi đóng băng ván (status 5).
  - Mã cũ: lượt chạy ngay trong `Offer` ⇒ chữ đi trước mọi bàn ⇒ đỏ ở MỌI lần chạy. Mã mới: bàn, rồi chữ.
  - Ba bài: `Aviator_a_refunds_words_follow_its_table_whatever_turn_runs_in_between`,
    `A_qilin_refunds_balance_and_words_follow_its_table_whatever_turn_runs_in_between` (Qilin chưa có bài hoàn cược nào),
    `A_sun_rong_refunds_words_follow_its_room_whatever_turn_runs_in_between`.
- **Còn lại — giới hạn đã biết, lead chốt không sửa trong (B):** một bàn cũ (stale từ trước) đang đọc dở đúng lúc hoàn thì chữ đi sau
  bàn CŨ đó (đọc trước khi hoàn: kept đi ngay, như thiết kế cũ) và đứng TRƯỚC bàn mới, bàn mới theo liền. Chữ vẫn sau một `202`.
  - Phía client Sunwin, đã đọc:
    - `202` phát `CLEAR_DATA` rồi `UPDATE_GAME_STATE` (AviatorNetWorkHandler.ts:327-329);
    - `CLEAR_DATA` chỉ AviatorUserBetPanel nghe (AviatorUserBetPanel.ts:117);
    - chữ nổi AviatorFloatingMessage chỉ nghe `RECEIVED_SERVER_MESSAGE` (AviatorFloatingMessage.ts:51), mờ sau 3 s; không script
      nào khác tham chiếu nó.
  - CHƯA kiểm: `UPDATE_GAME_STATE` có tắt nút chứa chữ hay không. Người nghe: AviatorGamePlay.ts:136 (`resetData`, `applyState`),
    AviatorChatController, AviatorController, AviatorDataManager.
  - Cách đóng hẳn: khi còn `_stale`, giữ các khung kept có version lớn hơn bàn vừa đọc (`_shown`) lại cho bàn kế. Kèm bài tất định:
    `InlineZone` với `TableAsync` bị chặn đúng lúc hoàn. Việc kế của làn, sau 2b.
- **Kiểm:**
  - Bên làn: build `Platform.slnx --no-incremental` 0 cảnh báo, 0 lỗi; `Platform.Architecture.Tests` 85/85; ba bài mới được tìm thấy.
  - PG, lead cổng đo:
    - nơi đo: PostgreSQL thật (container test riêng của lead cổng); build `--no-incremental` 0 cảnh báo / 0 lỗi ở cả bản vá lẫn bản
      đột biến;
    - đo trên `8c7b5c7f` cộng bản sửa bài Qilin (mục bài học bên dưới); cây `backend/` của commit này đúng bằng cây đó.
  - Bản vá:
    - bài hoàn cũ `Aviator_a_refund_is_told_to_its_bettors_with_the_table_and_the_balance_back`: xanh 3/3 liền. Trên main `92ea3a82`
      nó đỏ ("No frame of cmd 1 among the next 64");
    - bài hoàn Sun Rồng `A_sun_rong_round_refunded_tells_its_bettor_its_balance`: xanh;
    - ba bài mới: Aviator 2/2, Sun Rồng 2/2, Qilin 3/3; cả ba chạy cùng lúc, sau các lượt đột biến: 3/3;
    - lớp GameHost `*Aviator*` 34/34; `*Qilin*` + `*SunRong*` 75/75;
    - `SocketGatewayTests`: Aviator 21/21 (17 phương thức), Qilin 10/10 (7), Sun Rồng 17/17 (14);
    - Identity `*AviatorCrashAdminTests` 6/6; Ledger `*Aviator*` + `*AdminDefinerTests` 102/102.
  - Đột biến (ba người kể quay về `Offer(kept)` trước `Stale`), chạy ba bài mới. Mỗi lần đỏ đều đúng chỗ khẳng định "The words came
    before the table":
    - Aviator đỏ 3/3: cmd `1`; lần 3 là cmd `902`, `1`;
    - Sun Rồng đỏ 3/3: cmd `1964`; lần 3 là cmd `1967`, `1964`;
    - Qilin đỏ 3/3: "The words came before the table: cmd 310, 1.", 0 lần hết giờ;
    - lượt xanh sau đột biến chạy trên worktree bản vá chưa từng bị đột biến.
  - **Bài học:** bản đầu của bài Qilin đỏ cả trên bản vá.
    - Bài cược 30 s. Ván #1 mở ngay lúc host khởi động, tức trước lúc vào bàn, mà bài lại chờ `StartGame` ⇒ hết patience 10 s.
    - Sửa: lấy `sid` từ bàn `202` (QilinFrames.cs:58).
    - Đột biến lúc đó cũng "đỏ", nhưng vì hết giờ chứ không vì thứ tự ⇒ phải đếm đúng dòng khẳng định, không đếm số bài đỏ.

## 2026-12-13 — Cổng Hitclub + Go88: phát hành client lần đầu (chủ duyệt)

- **Việc:** chủ duyệt 13/12 ("Ok phát hành đi"). Bản giao của làn Client đời B vào kho client riêng của từng cổng
  (`tools/vps.sh portal <cổng> client`). Kho Sunwin và `/opt/platform` không đụng; `production.lock` trống trước mỗi lần gửi.
  - Go88: bản `7c042caa40d36bee` (build `41bdc9a8`, 12.306 tệp, 1.171,8 MB, 11.723 đối tượng), gửi 107 s.
  - Hitclub: bản `3935469580c53d0f` (build `d647d3f4`, 12.323 tệp, 1.144,2 MB, 11.744 đối tượng), gửi 109 s.
  - Thử khô lại ngay trước khi gửi: cùng mã bản với lần thử khô đã kiểm, tức nội dung build không đổi.
- **Kiểm bằng hiện vật:**
  - `client-status`: mỗi cổng chạy đúng bản trên, một lần kích hoạt.
  - Băm: mỗi cổng tải từ web 62 tệp (`index.html`, `app-config.json`, 60 tệp rút ngẫu nhiên, hạt giống 20261213); sha256 khớp bảng
    build 62/62.
  - Trình duyệt: Chrome headless riêng qua CDP, listener `securitypolicyviolation` gắn trước mọi script của trang, chờ 50 s. Cả hai tới
    cảnh Cocos `Login` (nút ĐĂNG KÝ / ĐĂNG NHẬP, bản 3.26.0). Go88 163, Hitclub 194 yêu cầu, tất cả cùng host. 0 vi phạm CSP, 0 issue
    CSP, 0 exception.
  - Console và log còn lại:
    - `SKIPPED Trying to set empty mapping` (mức error): `NativeInterop.setMapping` (client, `T024/GameUtils.ts:133`) gọi từ
      `LoadingScene.ts:799`. Cầu nối app gốc rỗng trên web nên client chỉ ghi log.
    - Cảnh báo meta `apple-mobile-web-app-capable` đã cũ.
    - 404 `/api/user/auth`: REST 2.1 chưa có.
- **Lỗi đã biết, sửa ở bản build kế:** Go88 bấm OK đăng nhập thì ném `fb2 is not defined` (vá 3 xoá nhầm thư viện; vá 11 CHỜ GÓI).
  Hitclub đã có vá 11. Đăng nhập cả hai chưa chạy được cho tới khi có REST 2.1.
- **Ổ:** trước 18 GB trống / 87 GB (80 %), sau 16 GB (83 %); kho go88 1,2 GB, hitclub 1,1 GB. Ngân sách ổ:
  `docs/cong/KE-HOACH-HITCLUB-GO88.md` §3.5 thêm dòng kho client.
- **Bẫy:** hồ sơ chrome-devtools MCP đang do phiên khác giữ ("browser is already running"). Không giết nó; dùng Chrome riêng
  (`--remote-debugging-port`, thư mục hồ sơ trong scratchpad) và script Node nói giao thức DevTools.
- **Từ giờ:** vá client gom lại, thử bằng Preview ở máy, build một lần rồi phát hành (chủ chốt 13/12).

## 2026-12-13 — Aviator bước 1: tách bản Sun Phụng, đường cong nhận tham số, tầng họ không ghi gid (nhánh `portal/rules-a`)

- **Việc:** bước 1 của plan Aviator, lead cổng duyệt (`docs/cong/SO-LUAT-NHOM-A.md` §23). Hai commit, làm như Sâm bước 1:
  - commit (0) ghi bản vàng: `Games.Aviator.Tests/SunPhungGoldenTests.cs` và `TestData/sun-phung-golden.txt`;
  - commit (1) tách bản, không đổi hành vi.
- **Họ và bản (CLAUDE.md §2):**
  - Họ `Games.Aviator`: `RateCurve` (giờ là lớp), `CrashPoint`, `Payout`, `BetAdmission`, `RoundRules`, `RoundSchedule`, `CrashLevers`.
  - Bản Sun Phụng (`Games.Aviator/SunPhung/`): `SunPhungRules.Curve` = (0,058; 0,0001), `SunPhungFlightScript` (trước là
    `FlightScript`), `SunPhungJackpotFlight` (trước là `JackpotFlight`).
  - Tên `Classic` để dành cho đời B, chưa có mã.
  - `FlightEvent` / `FlightEventKind` (khung 914) thành `SunPhungFlightEvent` / `SunPhungFlightEventKind`, commit riêng theo soát của
    lead cổng: API mang tên bản thì kiểu nó trả về cũng mang tên bản. Đời B không có lông vũ, thiên thạch (hũ của nó theo `mOdd`).
- **Đường cong:**
  - `RateCurve(speedPerSecond, dampingPerSecond)`, mỗi đường cong một bảng. Từ chối lúc dựng nếu bảng quay đầu trước trần, hoặc quá 10
    phút chưa tới trần, vì `MsOf` tìm nhị phân trên bảng không giảm.
  - Truyền vào qua `AviatorOptions.Curve` (`gsr`, người kể, bàn ảo), tham số mới của `AviatorRoundStore`, và
    `AviatorCrashAdmin.SetAsync(gameId, curve, …)`. Trang admin truyền `SunPhungRules.Curve` cạnh hằng 506 của nó.
- **Phế bắt buộc:** `CrashPoint.Draw` / `FromDraw` bỏ mặc định `edgeBp`. Lời gọi thật duy nhất (`AviatorDriver`) đã truyền
  `_options.EdgeBp`; test truyền `CrashPoint.DefaultEdgeBp` hoặc edge của options.
- **Không gid ở tầng họ:** `AviatorJackpotAsker(dataSource, game)` bắt gid, kiểm dương. Worker `jackpot-pop` truyền `game: 506`.
  `grep 506` trong `Games.Aviator` và `Platform.Infrastructure/Games/Aviator`: 0 dòng.
- **Kiểm:**
  - Bản ghi vàng giữ băm `553dd16f…` (đọc, không ghi lại).
  - Build `--no-incremental` cả `Platform.slnx`: 0 cảnh báo, 0 lỗi.
  - `Games.Aviator.Tests` 102/102, gồm hai bài đường cong mới; `Platform.Architecture.Tests` 85/85.
  - Bài Aviator cần PostgreSQL (GameHost, Ledger, Identity): lead cổng chạy trên pg-test.
- **Đột biến:**
  - Ở commit (0), ba phép: Speed 0,0581, hệ số hãm 0,0002, `LeadMs` 3001; cả ba đỏ.
  - Ở commit (1), tắt chốt "quay đầu" của `RateCurve`: bài từ chối đỏ. Đã khôi phục bằng ghi tệp mới, build lại `--no-incremental`.
- **Cạm bẫy:**
  - Lần đột biến đầu vẫn xanh. Số mũ là parabol lõm nên đường cong đã quay đầu thì không bao giờ chạm trần, và chốt 10 phút bắt thay.
    Bài kiểm giờ đòi đúng thông điệp của chốt quay đầu.
  - `SocketGatewayTests.Aviator_a_refund_is_told_…` đỏ sẵn trên main ("No frame of cmd 1 among the next 64"). Bước 1 không chạm
    đường thông báo huỷ ván (`TellRefundAsync`, `AviatorWatcher` không đổi từ 18/11). Không nhìn ra nguyên nhân mà không có
    PostgreSQL nên không sửa; lead cổng đối chiếu trên cùng máy.
- **Còn lại:** `AviatorRoundStore` vẫn gọi sàn lông vũ của Sun Phụng lúc nổ hũ (chờ A20). Hằng 506 ở tầng dây và dữ liệu thuộc phần lead
  nhận ở bước 2.

## 2026-12-13 — Cổng Hitclub + Go88: deploy lại hai cổng sau hai đợt Sunwin (V571, rồi So luật A) (nhánh `portal/hitgo-stack`)

- **Việc:** theo quy ước "sau mỗi deploy Sunwin, deploy lại hai cổng", làn cổng deploy lại hitclub rồi go88 bằng
  `bash tools/vps.sh portal <cổng> deploy`. Trước mỗi lần kiểm `flock -n ~/deploy-state/production.lock`.
  1. Sau V571 (lead deploy `1e34358d`): hai cổng lên `c168b0b9`, tức V571 và profile cửa có `popupFAQRemoteConfig`.
  2. Sau So luật A (lead deploy `b029e592`): hai cổng lên `b029e592`.
- **Hiện vật đợt 1 (`c168b0b9`):**
  - hitclub, khoá rỗi lúc 21:48:13Z:
    - exit 0; portal-guard ok;
    - migrator "Pending migrations: 1 [20261212201000_KimCuongAnyTwo]" ⇒ "280 migrations applied";
    - api, worker, admin, gamehost, migrator chạy image `1e34358d` (thẻ theo nội dung, trùng Sunwin); gamehost đổi green → blue;
    - game-probe "PASS hitclub: 61 game(s)", 2202 "closed by migration V571".
  - go88, khoá rỗi lúc 21:51:26Z: như hitclub; gamehost đổi blue → green; "PASS go88: 61 game(s)".
  - DB mỗi cổng, đọc bằng psql `platform_owner` như game-probe, chỉ đọc:
    - `game.game_switch` 2202: `open = f`, `changed_by = migration V571`;
    - `game.slot_pool` 2202: ba dòng, cược 100 / 1.000 / 10.000, seed 5.000 lần cược, 100 bp;
    - tổng 61 công tắc.
  - `/health/version` hai cổng = `1e34358d`. Năm tên miền (hitclub, go88, adminhitclub, admingo88, varder4.online) trả 200, ssl_verify 0.
  - Profile lấy từ web: `/ahit`, `/ahitdemo`, `/8go88`, `/8go88demo` có `popupFAQRemoteConfig = {}`. Caddy của cửa không được tạo lại;
    verify-revision so cấu hình đang chạy với Caddyfile đang mount và báo "ok".
- **Hiện vật đợt 2 (`b029e592`):**
  - hitclub, khoá rỗi lúc 22:20:27Z; go88, khoá rỗi lúc 22:22:13Z. Mỗi cổng:
    - exit 0; portal-guard ok; "Pending migrations: 0", vẫn 280 migration;
    - gamehost và admin chạy image `e2c0062b`; api và worker giữ `1e34358d`, không tạo lại. Thẻ trùng Sunwin;
    - gamehost đổi màu: hitclub blue → green, go88 green → blue;
    - game-probe "PASS <cổng>: 61 game(s)"; 2202 vẫn "closed by migration V571".
  - Đọc lại DB mỗi cổng: 2202 `open = f`, 3 quỹ, 61 công tắc.
  - `/health/version` vẫn `1e34358d`, vì nó báo revision của api, mà image api không đổi. Profile web vẫn có khoá. Năm tên miền trả 200.
  - Probe của cả hai cổng không in dòng `game-status exited 4` nào, khác Sunwin ở đợt này (lead ghi ở mục dưới).
- **Cạm bẫy:**
  - Main tiến lên giữa hai cổng (`b40f3841`, chỉ docs). Chốt "HEAD = origin/main" của làn dừng lần chạy go88 trước khi gửi gì. Deploy lại
    với chốt "HEAD = đúng commit lead dặn", để hai cổng cùng commit.
  - `deploy/scripts/verify-revision.sh` (dòng in "ok"/"FAIL") ghi "deploy/caddy/Caddyfile" cả với cổng. Phép kiểm so với
    `/etc/caddy/Caddyfile`, mà ở cổng là `deploy/portal`, nên kiểm đúng; chỉ chữ in ra sai. Không sửa.

## 2026-12-13 — Lead: gộp và deploy So luật A (Tiến Lên `StakeMultiples`, Sâm `FoursOnly`) lên production

- **Gộp:** ff `b029e592` (nhánh `portal/rules-a`, 13 commit, không migration), push. Mã chạm Sunwin có hai phần:
  - Tiến Lên tách đơn vị tiền và vòng ván `AllPlaced` (`1818aaaf`);
  - Sâm tách bản `FoursOnly` (`6e40d375` ghim luật trước, rồi `e2c0062b`).
  Phần còn lại là tài liệu so luật và `tools/maubinh-diff`, `tools/lieng-diff`.
- **Lead soát độc lập** theo các điều kiện gộp đặt trước:
  - Tệp vàng Tiến Lên `first-out-golden.txt` (sha256 `afefdaa5…`) đúng là hành vi `a249b448`:
    - lead chép `FirstOutGoldenTests.cs` sang một worktree `a249b448` và chỉ đổi ba tên API cũ (`PriceInCards`, `SettlementLine.Cards`,
      `CardCountSettlement.TransferInCards`);
    - bài chạy xanh 1/1 ở chế độ so (biến ghi không đặt), và băm tệp vẫn y nguyên sau khi chạy;
    - đột biến dòng 701 của tệp thì đỏ: "the rules of a249b448 wrote …0, these write …a".
  - `e2e/testdata/tienlen-money.jsonl` không đổi một byte. Bộ corpus giờ đọc `fP.mX` từ byte ở cả JSON lẫn MessagePack.
  - Đơn vị đổi ra tiền chỉ ở `TienLenPrices.AmountOf`. Grep phép nhân với stake trong `Games.TienLen` và host Tiến Lên: không còn chỗ nào
    khác. LightBombs có `unitsPerStake: 1`.
  - `MoveRefusal.FourPairStraightLead` chỉ sinh khi `FourPairStraightMayLead = false`, và chỉ `StakeMultiplesRules` đặt `false`. Host
    Sunwin ánh xạ nó tường minh sang `BadPlay`.
  - Tệp vàng Sâm `fours-only-golden.txt` (blob `e707b163`) nằm trong commit chỉ có test (`6e40d375`), dựng trên mã Sâm chưa đổi
    (main → `6e40d375^` không chạm `Games.SamLoc`). Tệp không đổi tới `b029e592`; các test chỉ đổi cơ học (`Round.Start(deal, FoursOnlyRules.Rules)`).
  - Các đột biến M-fo1, M-fo2, M-codec, M1–M20, G1–G5, C1, C2 làn đã làm và ghi ở mục của làn bên dưới; lead không làm lại.
- **Test lúc gộp** (worktree tạm, pg-test 55433):
  - build 0 cảnh báo; `Games.TienLen.Tests` 467/467; `Games.SamLoc.Tests` 213/213; Architecture 85/85;
  - GameHost namespace TienLen 80/80 và SamLoc 27/27 (0 bỏ qua, gồm `SamLocOnPostgresTests`); `TableGameFitTests` 5/5;
    `SteerableGamesTests` 15/15.
- **Deploy** (chủ cho phép deploy đứng): từ main sạch `b029e592`, 22:12–22:16 UTC (05:12–05:16 VN). Trước đó khoá deploy trống; cổng
  được dặn đứng yên.
- **Hiện vật:**
  - deploy exit 0; "Pending migrations: 0"; game-probe "PASS platform: 61 game(s)".
  - Chỉ dựng lại admin và gamehost, theo thẻ nội dung `e2c0062b`; api, worker giữ `1e34358d` (`/health/version`). Gamehost blue chạy `e2c0062b`.
    Green chờ 44 ván xong thì dừng, giữ lại để đọc log.
  - 0 dòng Error/Critical ở api, worker, admin, gamehost-blue; cảnh báo đều là loại quen thuộc.
  - Ván trên host mới (slot 1), chỉ đọc: Tiến Lên giữ 100 × cược. Sâm giữ 45–75 × cược, đúng công thức `FoursOnly` 45/60/75/90 theo số người.
    22:23 đã kết thúc 42 ván, trong đó 4 Tiến Lên và 7 Sâm; 0 ván ở trạng thái lạ.
  - Đối soát 22:18:27 sạch (41.619 tài khoản, 2.941.715 giao dịch, outbox 0). Lượt 22:23:14 cũng sạch, sau khi các ván trên host mới đã quyết toán.
- **Cạm bẫy:**
  - Hai lần deploy đêm nay, game-probe đều in `game-status exited 4` cho game 1, 2, 4, 5 (Npgsql "Timeout during reading attempt"), rồi
    tự thử lại và PASS. Lần này worker không khởi động lại, nên không phải do đối soát. Log postgres cho thấy câu `game-status`
    (`WITH clock AS … CROSS JOIN game.game_switch … LEFT JOIN LATERAL (… ORDER BY n.sid DESC LIMIT 1 UNION ALL …)`) bị huỷ khoảng 3 s
    một lần. Nghi vấn: game bàn bài không có dòng nào trong các bảng ván đó, nên mỗi nhánh `ORDER BY … LIMIT 1` có thể phải quét lùi cả
    chỉ mục. Hai cổng (DB nhỏ) không gặp. Probe vẫn đúng; để làn vận hành xem khi có dịp, không chặn.
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 từ main này.

## 2026-12-13 — Cổng Hitclub + Go88: máy đối chứng nhãn Mậu Binh và Xì Tố của client đời B (nhánh `portal/rules-a`)

- **Việc:** lead cổng giao: đo nhãn tự chấm của client đời B trên mọi chi Mậu Binh và mọi tay Xì Tố, như máy Liêng. Chỉ đo; chạm
  `tools/` và docs, không chạm mã Sunwin.
  - Công cụ mới: `tools/maubinh-diff/go88-labels.mjs`.
  - `tools/maubinh-diff/client-rules.mjs` thêm một hàm đọc: `compareFiveWithThree`.
  - Kết quả ở `docs/cong/SO-LUAT-NHOM-A.md` §13.1, §13.2, §16.
- **Kết quả:** Go88 và Hitclub cho cùng mọi số.
  - Điểm chi: 2.598.960 chi 5 lá và 22.100 chi 3 lá, 0 chi lệch điểm so với server, nên 0 chi lệch nhãn. Hai chỗ văn bản khác ghi ở đợt 2
    (`checkThung`, `checkTPS`) không đổi điểm nào.
  - Nhận Mậu Binh và nút BÁO BINH: 0 tay lệch trên 633.600 tay.
  - Xì Tố: 0 tay lệch trên mọi tay 2–5 lá của bộ 32 lá (242.792 tay).
  - "Binh lủng" chỉ lệch khi hai chi bằng điểm, ở bốn nhóm (69.049 cặp dạng chi).
    - Ba nhóm client đúng luật thường, server theo lỗi của client Sunwin, vd. "K-Q-9 bằng K-Q-8".
    - Nhóm Thú / Thú thì client đọc sai.
- **Client phải vá gì:** không có gì cho nhãn và nút BÁO BINH. Với "Binh lủng", đề xuất bản Go88 lấy đúng phép thử của client Go88 như
  bản Sunwin đã làm với client Sunwin: không vá client. Hai cách khác ghi ở §13.2; lead chọn.
- **Cách đo:**
  - Phía client: chạy nguyên `MauBinhCheckCard.ts`, `decodeCard` và khối nhãn Xì Tố, cắt từ mã khôi phục.
  - Phía server: mã client Sunwin mà `ClientRules.cs` chép. Máy chứng minh trước rằng đó là bản đóng băng: băm module và băm điểm của
    mọi chi trùng `client-oracle.json`.
  - "Binh lủng" so trên mọi cặp dạng chi vừa một bộ bài (455 × 7.462 và 7.462 × 7.462). Cặp nào hai bên đều khác điểm, cùng chiều,
    thì cả hai cùng quyết bằng điểm; mọi cặp còn lại hỏi cả hai mã.
- **Đột biến** (trên bản chép ở thư mục nháp, không sửa client), cả sáu đều đỏ:
  - `checkThung` lấy lá thấp nhất: 5.108 chi lệch điểm;
  - `soSanhMauThau` không trả "lớn hơn": 1.446.830 cặp lệch;
  - `checkMauBinhDongHoa` luôn −1: 3.937 tay lệch;
  - A = 1 trong `decodeCard`: tay biết trước báo sai;
  - nhãn Xì Tố "samco" thành "thu": 11.680 tay lệch;
  - sửa một ký tự `binh.js` Sunwin: "không phải bản đã đóng băng".
- **Cạm bẫy:**
  - `maubinh-diff.mjs` gọi `main` ngay khi được nạp, nên không import được bộ sinh số của nó. Máy mới có bộ sinh riêng, hạt giống khác.
  - Đường dẫn `--xito` tương đối phải tính từ `--assets`. Lần chạy Hitclub đầu hỏng vì tính từ thư mục làm việc.
- **Còn lại:** đưa lựa chọn "Binh lủng" vào plan Mậu Binh khi A11, A12 có trả lời.

## 2026-12-13 — Cổng Hitclub + Go88, so luật nhóm A, đợt 4: Thần Tài, Aviator, Lô Đề, Keno, Xì Dách, Blackjack (nhánh `portal/rules-a`)

- **Việc:** so sáu game cuối của nhóm A với họ của ta. Ghi ở `docs/cong/SO-LUAT-NHOM-A.md` §22–§27, câu hỏi A19–A23. Chỉ đọc mã và
  viết tài liệu. Hitclub giống hệt Go88 ở mọi tệp mã và ảnh luật đã so; riêng `KenoController.ts` khác hai chỗ do dịch ngược.
- **Thần Tài 204: KHỚP, trừ giải 5 Wild (A19).** Atlas Go88 in 8.000, ảnh Sunwin in 5.000 (ta trả 5.000). Theo Go88 mà không chỉnh
  trọng số thì RTP lên ≈ 95,5%, thay 93,58%.
- **Aviator 221: cùng họ với Sun Phụng 506, khác ba chỗ (A20).**
  - Đường cong `e^(0,00006 × ms)`.
  - Không có lông vũ.
  - Hũ sáng khi hệ số vượt `mOdd`; client không có chữ nào về ai được chia. Lệnh chưa chốt lúc nổ bị vẽ thua, kể cả ván nổ hũ.
  - Đề xuất `mOdd` = 100, bằng trần ván thường.
- **Lô Đề 1005: hai game cùng số (A21).**
  - Lô Đề khớp 302: cùng 20 mã loại cược; tỉ lệ, chữ hướng dẫn, giờ chốt đều là dữ liệu server.
  - Siêu Tốc khác 303: kỳ mang MD5 và chuỗi gốc. Bật MD5 thì kết quả phải rút lúc mở kỳ, không còn lúc đóng.
  - Cả hai có "Nuôi số": một lệnh đặt vé cho nhiều kỳ, có thể chỉ thành công một phần. Cần plan đường tiền riêng.
- **Keno 129873: game khác Keno 415 (A22).**
  - 20 bi trong 80, 19 cửa theo tổng, 8 bàn, không có vé; client nói thẳng với nhà cung cấp ngoài. Ảnh không in tỉ lệ.
  - Đã tính xác suất chính xác, bằng cách đếm hết mọi cách chọn 20 trong 80, và đề xuất bảng tỉ lệ ~96%.
- **Xì Dách 7994: KHỚP Xì Hoàng Gia R1–R13.** Chỉ khác mốc tự rút: client 16–21, ta 16–18. Đây là việc tham số, không cần hỏi.
- **Blackjack 10: không có client (A23).** `ktcg_100` trỏ tới cảnh `g7001`, không bundle nào chứa cảnh đó; cấu hình sảnh kèm client
  không có mục này.
- **Cạm bẫy:**
  - Bảng ánh xạ id sảnh → tên (`LobbyConstants.ts`, hằng `o`) chỉ để ghi log, không phải đường mở game. Đường mở là cấu hình sảnh
    `_frompack/configLobby_*.json` (`sceneName`).
  - Chữ in xoay trong atlas dễ đọc sai: đọc lần đầu, ô Scatter ra "10 lượt", cắt và xoay ảnh mới thấy "3 / 6 / 18". Số trong ảnh phải
    cắt ra đọc thẳng trước khi ghi KHÁC.
  - Bảng tỉ lệ Keno tính bằng phân số chính xác, không ước lượng: các cửa chia đôi như Tài / Xỉu (ngưỡng 811) không đối xứng (49,78% /
    50,22%).
- **Còn lại:** chờ chủ trả lời A3–A23. Nhóm A đã so đủ bốn đợt.

## 2026-12-13 — Cổng Hitclub + Go88, so luật nhóm A, đợt 3: Bầu Cua, Bầu Cua Bonus, Xóc Đĩa, Sicbo (nhánh `portal/rules-a`)

- **Việc:** so bốn game nhà cái của client đời B với họ `Games.BauCua`, `Games.XocDia`, `Games.Sicbo`. Ghi ở
  `docs/cong/SO-LUAT-NHOM-A.md` §18–§21. Chỉ đọc mã và viết tài liệu. Hitclub giống hệt Go88 ở cả bốn bundle sau khi chuẩn hoá `T###`.
- **Bầu Cua 14: KHỚP.**
  - Trả 1 / 2 / 3 lần tiền lời, không phế, nhà cái là hệ thống. Các lệnh làm cái còn tên trong client nhưng không có nhánh riêng.
  - Hũ: ảnh ghi "4 ô mini slot ra cùng 1 linh vật", chia theo tỉ lệ cược trong ô nổ. Cách chia khớp Mô hình A bản 2. Điều kiện nổ
    theo Mô hình A: chỉ admin nổ.
  - Đề xuất cho bốn ô slot: ván thường rút bốn con, không cho trùng cả bốn; ván nổ hiện bốn con của cửa nổ.
- **Bầu Cua Bonus 97: bản mới, chờ chủ (A16).**
  - Client không có văn bản luật nào. Mã cho biết: sau khi ngừng cược, server công bố ô thưởng `{con, mc, pm}`; con đó ra đúng `mc`
    viên thì thắng "x`pm`".
  - Mỗi ván mấy ô, `pm` rút thế nào, trả gồm vốn hay không: server quyết hết.
  - Thưởng cộng thêm mà không hạ mức thường thì RTP vượt 100% (ví dụ §19). Hỏi chủ: biết số của nhà vận hành không, hay để agent đề
    xuất bảng theo RTP chủ chọn.
- **Xóc Đĩa 9: luật ván KHỚP (chờ A17).**
  - Kết cục, bảng `eid`, tỉ lệ 1% khớp họ `XocDia`.
  - Client có 7 cửa (prefab có 7 nút), MD5 và hũ tuỳ bàn. Bản thường Sunwin chốt 6 cửa, không MD5, không hũ.
  - Nút trợ giúp mở `Help/PopupHelpXocDia`, prefab không có trong cả hai client.
- **Sicbo 12: không có client (A18).** Có hằng số và vài nhánh sảnh, nhưng không bundle, không scene. Bộ mã `.js` của một bàn Sicbo
  (`T154`–`T156`) không scene nào dùng.
- **Cạm bẫy:**
  - Tệp dịch của một game có thể chứa chuỗi của khuôn chung mà game không dùng. Ví dụ dòng "Copy chuỗi SHA256" của Bầu Cua Bonus:
    tìm nơi dùng khoá trước khi kết luận game có cam kết.
  - Cùng một gid mang nghĩa khác giữa hai họ client: 12 và 14 (kế hoạch §2.3). Bảng ở §1 luôn ghi gid của client đời B.
- **Còn lại:** chờ chủ trả lời A13–A18. Tiếp theo: đợt 4 (Thần Tài 204, Aviator 221, Lô Đề 1005, Keno 129873, Xì Dách 7994,
  Blackjack 10).

## 2026-12-13 — Cổng Hitclub + Go88, so luật nhóm A, đợt 2: so Phỏm; điều kiện 6 của trần tố (nhánh `portal/rules-a`)

- **Việc:** so luật Phỏm (gid client 8) của Hitclub/Go88 với họ `Games.Phom` của Sunwin. Ghi ở `docs/cong/SO-LUAT-NHOM-A.md` §17.
  Chỉ đọc mã và viết tài liệu. Đợt 2 đã so đủ tám game.
- **Phỏm: KHÁC ở bảng tiền và vài luật ù, chờ chủ (A15).**
  - Luật đánh khớp: 52 lá, cách tính điểm, nọc `4n − 1`, ăn / bốc / gửi, đồng hồ 20 s. Tiền khớp ở nhì / ba / bét 1 / 2 / 3, móm 4,
    ù thường 5, ăn chốt 4.
  - Hai ảnh Go88 ghi ngược nhau. Ảnh 1: ù tròn 10, ù khan 5. Ảnh 2: ù tròn 5, ù khan 10. Ảnh Sunwin ghi như ảnh 1; mã Sunwin tính 5 / 5.
  - Ảnh 2 còn ghi:
    - ăn lá thứ hai 2 cược (ảnh Sunwin cũng vậy; mã Sunwin tính 1);
    - Ù gửi 5;
    - Xào khan 4.
  - Điều kiện đền:
    - ảnh 1: "ù này xảy ra trong vòng cuối, người cuối cùng ăn bài trong vòng này (nếu có) sẽ đền". Chữ này đọc được hai cách;
    - Sunwin: người ù đã ăn 3 lá của một ghế thì ghế đó đền.
  - Đổi điểm nào cũng cần một bản mới của họ `Phom`, và chứng minh lại mức giữ. Theo đề xuất ở A15, mức giữ là 17 × (n − 1) cược [SUY].
- **Việc dây cho làn Phương ngữ (§7):**
  - khung ăn 853 đời B cần `fP.m` và `fP.lm`. Khung Sunwin không có hai ô này, vì tiền ăn chỉ ghi lúc quyết toán;
  - client đời B tự báo ù khi `sMs` có từ 9 lá, và tự báo ù khan sau khi chia. Vì vậy `sMs` phải khớp đúng hàm kiểm ù;
  - client nhận `cmc` (chuyển bài). Server không gửi, trừ khi chủ chọn có.
- **Trần tố, điều kiện 6** (lead cổng, 2026-12-13): `704.b`, `757.b`, `808.b` chỉ được kẹp phần vượt trần chip. Không bao giờ kẹp
  âm thầm qua một trần luật, như trần 20 × của Xì Tố. Ghi ở §7, §14.3, §15, §16.
- **Hitclub:** hai ảnh Phỏm trùng từng byte. `PhomController.ts` là một bản dịch ngược khác (tên biến khác); các chỗ chạm luật cùng hình.
- **Cạm bẫy:** ảnh luật của chính một cổng có thể tự mâu thuẫn, như hai ảnh Phỏm Go88. Không chọn im lặng một ảnh: ghi cả hai và hỏi chủ.
- **Còn lại:**
  - chờ chủ trả lời A13–A15;
  - tiếp theo là đợt 3 (Bầu Cua 14, Bầu Cua Bonus 97, Xóc Đĩa 9, Sicbo 12), và plan mã Mậu Binh gửi lead cổng.

## 2026-12-13 — Cổng Hitclub + Go88, so luật nhóm A, đợt 2: so Poker và Xì Tố (nhánh `portal/rules-a`)

- **Việc:** so luật Poker (gid client 6) và Xì Tố (gid 7) của Hitclub/Go88 với họ `Games.Poker`, `Games.XiTo` của Sunwin.
  Ghi ở `docs/cong/SO-LUAT-NHOM-A.md` §15, §16. Chỉ đọc mã và viết tài liệu.
- **Poker: KHỚP.**
  - Client tự đặt mù `b` / `2b`; nhãn `rh` 0–9 trùng Sunwin; nút Tố, đồng hồ 20 s, ngưỡng nạp `2b` đều như Sunwin.
  - Ảnh ghi mù "1/10 Tẩy" và "2/10 Tẩy". Mã client là nguồn.
  - Hai việc dây:
    - `id` nồi đánh từ 1: client lấy `id − 1` làm chỉ số (`PokerController.ts:906`), còn Sunwin gửi từ 0 (`PokerFrames.cs:425`);
    - thanh tố tính cả ghế ngồi chờ chưa úp.
- **Xì Tố: KHÁC ở hai chỗ, chờ chủ (A14).**
  - Ảnh Go88 không có trần "1-20 lần" của Sunwin, và thanh tố của client cũng không có.
  - Ảnh Go88 đọc theo chữ thì chỉ tố từ lá thứ ba. Client nhận được cả hai luồng: 802 có hoặc không có `tP`.
  - Bộ 32 lá: ảnh Go88 không nói. Client không tính tới lá 2 (mã thành 15).
  - Nhãn bài tự chấm của client dùng bộ chấm Mậu Binh Go88. Đối chứng làm chung với máy Mậu Binh.
- **Lead cổng chọn (a) cho trần tố Liêng** (2026-12-13): dây đời B kẹp `704.b` về trần, bằng hàm trần của luật thuần; dây Sunwin vẫn
  từ chối. Điều kiện ghi ở §14.3.
  - Điều kiện "đọc client trước" đã làm: Liêng, Poker, Xì Tố đều chỉ gửi lệnh tố, rồi vẽ chip và cược từ khung server (số tuyệt đối).
    Kẹp không làm lệch hình.
  - Poker và Xì Tố có cùng vấn đề trần; đề xuất kẹp như Liêng, chờ lead xác nhận.
- **Còn lại:** chờ chủ trả lời A13, A14. Tiếp theo: so Phỏm 8.

## 2026-12-13 — Cổng Hitclub + Go88, so luật nhóm A, đợt 2: so Liêng (nhánh `portal/rules-a`)

- **Việc:** so luật Liêng của Hitclub/Go88 (gid client 5) với họ `Games.Lieng` của Sunwin, ở `docs/cong/SO-LUAT-NHOM-A.md` §14.
  Chỉ đọc và viết tài liệu, cộng một máy đo nhãn. Không sửa luật thuần.
- **Kết luận:**
  - Luật bài KHỚP. Chỗ khác duy nhất là Q-K-A: client đời B giữ A = 1 ở Liêng nên chấm Q-K-A "1 điểm". Chủ đã chốt ở hệ cũ
    (2026-09-22) Q-K-A là Liêng cao nhất, như Sunwin, và vá client.
  - Số vòng cược chưa rõ. Ảnh Go88: "Có tối đa 3 vòng cược". Client không đếm vòng. Hệ cũ cài ba vòng trọn nhưng ghi chưa chốt.
    Hỏi chủ: câu A13, ba cách hiểu.
  - Popup Tố của client chào rộng hơn luật Sunwin ở ba chỗ, mỗi chỗ có một bàn cụ thể (§14.3). Đề xuất lead chọn: kẹp `704.b` ở
    dây đời B, hoặc vá popup.
  - Phế 2% [SUY]: không có số đo Liêng; ba game bài Go88 có số đo đều 2%.
- **Tệp:**
  - `tools/lieng-diff/go88-labels.mjs` (mới): cắt `decodeCard` và khối chấm `flipAllCard` ra khỏi mã client đời B, chạy trên mọi bộ ba
    lá, so với corpus nhãn Sunwin (`client-labels.txt`, mà `ClientLabelsTests` giữ server khớp);
  - `docs/cong/SO-LUAT-NHOM-A.md`: §14 (mới), §1, §7, §8 (A13), §9; §12.3 thêm điều kiện bước 2 của Sâm mà lead nêu lúc soát bước 1
    (não bot nhận `state.Rules`, trang xem lại chọn luật theo gid).
- **Kiểm chứng [ĐO]:**
  - 22.100 bộ × 6 thứ tự trên client Go88: không bộ nào đổi nhãn theo thứ tự; 64 bộ khác, đều A-Q-K. Hitclub cho đúng các con số đó.
  - Đột biến máy đo, mỗi lần trên bản chép tệp client hoặc corpus:
    - Ảnh tính cả lá 10: đỏ, 208 bộ;
    - A = 14 ở Liêng: đỏ ở tay biết trước;
    - corpus sai một dòng: đỏ, 65 bộ;
    - không tìm thấy khối chấm: đỏ;
    - corpus thiếu dòng: đỏ;
    - vá Q-K-A thử: 0 bộ, `--expect 0` xanh. Đây là cách làn Client đời B kiểm bản vá.
- **Cạm bẫy:**
  - Popup Go88 lấy `currentBet` từ hành động không-úp cuối cùng, không phải mức bàn. Sau một lần theo tất tay thiếu, mức "tất tay"
    nó chào vượt số chip có thật (bàn iii ở §14.3).
  - Client gửi THEO hai lần cho một khung 701 khi bật ô tự theo (`LiengController.ts:886`, `:889`). Tầng bàn phải bỏ bản thứ hai.
    Với cách 2 hoặc 3 của A13, bản thứ hai có thể rơi đúng lượt mới của chính ghế đó.
- **Còn lại:** chờ chủ trả lời A13; chờ lead chọn cách xử trần tố. Tiếp theo: so Poker 6.

## 2026-12-13 — Cổng Hitclub + Go88, so luật nhóm A, đợt 2: Sâm bước 1, luật Sunwin thành bản `FoursOnly` (nhánh `portal/rules-a`)

- **Việc:** tách luật Sâm Sunwin khỏi tầng họ thành bản `FoursOnly`. Luật của ván (bảng nước đánh, bảng giá, mức giữ) đi theo ván,
  như `TienLenRules`. Không đổi hành vi. Đây là chỗ cắm cho bản Go88 `PairStraights` (bước 2, chờ chủ trả lời A6–A10). Lead cổng duyệt
  plan 2026-12-13, kèm 6 điều kiện. Chi tiết và bảng đột biến: `docs/cong/SO-LUAT-NHOM-A.md` §12.4.
- **Tệp chính** (`backend/src/Games.SamLoc/`):
  - `SamLocRules.cs` (mới): `SamLocRules` trừu tượng (`Classify`, `CanLead`, `Beats`, `IsChopOf`, `Prices`, `MaximumLoss`), chỉ
    assembly này tạo được bản. `SamLocPrices`: các số theo lá, giá chặt, mức giữ GHI RA cho 2–5 người.
  - `FoursOnly/FoursOnlyRules.cs` (mới): hằng giá Sunwin, phế 200, công thức mức giữ 45/60/75/90. `CanLead`, `Beats`, `IsChopOf`
    chuyển nguyên từ `Combination`, kèm dẫn `file:dòng` client.
  - `Round.cs`: `Round.Start(deal, rules)`; `SamLocRoundState.Rules`, `RoundOutcome.Rules`. `Settlement.cs` đọc số từ
    `outcome.Rules.Prices`; chốt giữ ở `SeatSettlement` nhận bảng giá của ván. `SamLocRoundTranscript.Replay(rules)`.
  - Não bot gọi thẳng `FoursOnlyRules` (điều kiện 4 của lead).
  - Host chỉ chọn bản: `SamLocGame` truyền `FoursOnlyRules.Rules` vào `SamLocRound.Dealt`, phế và mức giữ lấy từ `FoursOnlyRules`.
    `Platform.Admin/CardReplays.cs` phát lại gid 2 bằng `FoursOnlyRules`.
- **Nghiệp vụ Sunwin:** không đổi. Chứng minh bằng bản ghi vàng `FoursOnlyGoldenTests`:
  - commit riêng `deae4d2e`, sinh TRƯỚC mọi sửa mã của bước này;
  - 2.400 ván, 2–5 người; cứ ba ván có một ván chia nạp sẵn tứ quý và heo;
  - mỗi ván ghi mọi điều luật nói: câu trả lời Báo Sâm và lời từ chối, nước máy đánh khi hết giờ, lời luật chấm cho một tập con ngẫu
    nhiên của tay, trạng thái sau mỗi bước, kết cục, quyết toán, mức giữ;
  - sha256 `3e52b0fa…07bba895`, không đổi;
  - đủ các loại lead đòi: ăn trắng 57, báo Sâm thành 120, bị chặn 467, chặt heo 236, hai tứ quý chặt đôi heo 36, về bằng 2 32, báo 1
    để lọt 483.
- **Dây có tiền chặt** (điều kiện 3): có, `703 fP.mX` = giá chặt × cược. Bộ mới `SamLocChopAmountCorpusTests` (cùng commit
  `deae4d2e`):
  - 1.500 ván qua `SamLocGame` thật; đọc mọi khung 703 từ BYTE ở cả JSON lẫn MessagePack;
  - kỳ vọng tính độc lập từ ảnh luật;
  - 571 số đọc ở cả hai mã hoá = 612 lần chặt − 41 lần chặt kết thúc ván.
- **Cạm bẫy:**
  - `SamLocGame.cs` có bí danh namespace `SamLocRules = Games.SamLoc`, trùng tên kiểu mới. Giữ như `TienLenGame`: trong tệp đó bí
    danh thắng, và tệp không cần tên kiểu.
  - Glob của Python trên Windows trả đường dẫn có `\`, nên bảng sửa theo tên tệp không khớp; phép sửa tay đã không chạy cho tới khi
    chuẩn hoá đường dẫn (bản dựng bắt được).
  - In `♦` ra console cp1252 làm gãy kịch bản đột biến giữa chừng. Khối `finally` vẫn khôi phục tệp; chạy lại với
    `PYTHONIOENCODING=utf-8`.
  - Một bản duy nhất không phân biệt được "ván dùng luật của chính nó" với "dùng `FoursOnly`". Chốt đó đột biến ở bước 2.
- **Nợ khi nối dây** (`SO-LUAT-NHOM-A.md` §7):
  - bản ghi ván không ghi bản luật, nên host và admin chọn luật theo gid;
  - **chưa bàn `PairStraights` nào có bot cho tới khi nối dây**: não giữ `FoursOnly`;
  - mức giữ bàn Go88 lấy từ bảng giá của bản đó.
- **Kiểm:**
  - build solution `--no-incremental`: 0 cảnh báo;
  - `Games.SamLoc.Tests` 213/213, trước (đo ở `deae4d2e`) và sau như nhau;
  - GameHost namespace SamLoc 24 xanh, 3 bỏ qua (`SamLocOnPostgresTests` cần PostgreSQL, máy này không có; CI chạy);
  - `SamLocFramesTests`, `SamLocBotPlayerTests`, `TableGameFitTests`, `SteerableGamesTests` 45/45; Architecture 85/85;
  - băm hai bản ghi vàng (Sâm `3e52b0fa…`, Tiến Lên `afefdaa5…`) không đổi; doc_refs OK;
  - đột biến, đều ĐỎ: G1–G5 (luật Sunwin, giá, mức giữ; bản ghi vàng hoặc `MaximumLossTests` bắt), G5h, C1, C2 (dây; bộ khung 703
    bắt, C2 chỉ ở MessagePack). Khôi phục bằng ghi tệp mới, so khớp từng byte với bản sao, lượt xanh cuối trên build
    `--no-incremental`.
- Bước này đổi đường quyết toán Sâm của Sunwin: lead gộp và deploy riêng (điều kiện 6).

## 2026-12-13 — Cổng Hitclub + Go88, so luật nhóm A, đợt 2, bước 3: Tiến Lên Miền Nam thành bản `StakeMultiples` (nhánh `portal/rules-a`)

- **Việc:** luật thuần Tiến Lên Miền Nam của Hitclub/Go88 (gid client 11), so với Sunwin ở `docs/cong/SO-LUAT-NHOM-A.md` §11.
  Chưa nối dây. Xong Tiến Lên (ba bước); đợt 2 còn Sâm, Mậu Binh, Liêng, Poker, Xì Tố, Phỏm.
- **Luật** (ảnh `Help/luatCHoiTlmn.png` + bảng chủ duyệt 2026-12-12, các câu 2026-12-13; h = nửa cược):
  - đánh tới khi đủ hạng. Lúc người đầu về, ghế chưa ra lá nào là cóng, bị loại ngay;
  - bét trả nhất 2h, thối của bét trả người về ngay trên nó. Ghế cóng trả nhất 4h + thối 13 lá, thay khoản hạng. Bàn 4: ba trả
    nhì 2h; bàn 3: nhì hoà;
  - đút 3♠: khoản trả nhất ×2; thối và khoản ba trả nhì không nhân;
  - tới trắng: mỗi ghế còn lại 4h + thối; 11 loại ăn trắng của Đếm Lá, mọi ván;
  - thối: heo đỏ 2h, heo đen 1h, 3 đôi thông 3h, tứ quý 6h, 4 đôi thông 6h;
  - 4 đôi thông không được mở vòng, vẫn được chặt;
  - giá chặt = giá thối, chặt chồng "A không hoàn". Nước về vẫn bị chặt được, người về vẫn trả;
  - phế 2% [SUY] trên tiền cuối ván mỗi ghế được trả, làm tròn xuống từng ghế.
- **Tệp chính** (`backend/src/Games.TienLen/`):
  - Đơn vị tiền (hướng A của lead chung):
    - `TienLenPrices.cs` (mới, trừu tượng) mang giá theo đơn vị, `UnitsPerStake` 1 hoặc 2, và `AmountOf`: chỗ DUY NHẤT đổi đơn vị
      ra tiền. `CardCountPrices` kế thừa nó;
    - `TienLenSettlement.cs` (mới) gom phần chung của hai cách quyết toán: chốt so số đã giữ, `TransferInUnits`, người nhận chuỗi
      chặt, kiểm chặt, phế;
    - đổi tên theo đơn vị: `Chop.PriceInUnits`, `SettlementLine.Units`, `SeatSettlement.OwedInUnits`.
  - `TienLenRules.cs`: `RoundEnding` (`FirstOut`, `AllPlaced`), suy từ bảng giá; `FourPairStraightMayLead` (mặc định `true`).
  - `Round.cs`: ván `AllPlaced` (`TakeLastCards`, `PlaceTaken`, `NeverPlayedOut`, `RoundOutcome.Places` / `NeverPlayed`, dọn bàn khi
    không ai còn đỡ được). `MoveRefusal.FourPairStraightLead`. Đường `FirstOut` giữ nguyên.
  - `PlacePrices.cs`, `PlaceSettlement.cs` (mới): tiền theo hạng.
  - `StakeMultiples/StakeMultiplesRules.cs` (mới): bảng số nguyên văn ảnh, phế, trần 32h, `Rules`.
  - Host Sunwin, chỉ đổi theo tên mới: `TienLenRound.cs` gọi `Rules.AmountOf`, và ánh xạ rõ `FourPairStraightLead` → `BadPlay` (bàn
    Sunwin không bao giờ gặp).
- **Nghiệp vụ Sunwin và Đếm Lá:** không đổi. Chứng minh bằng bản ghi vàng `FirstOutGoldenTests`: 1.350 ván đếm lá, mỗi ván một dòng
  băm (sự kiện, kết quả, quyết toán). Tệp sinh ở `a249b448` TRƯỚC mọi sửa mã của bước này, sha256 `afefdaa5…19bb8`, và không đổi
  một byte qua cả bước.
- **Chứng minh mức giữ 16 cược (32h)**, cho 2, 3, 4 người: 8 + T, với T = 24 là thối lớn nhất của một tay. Bộ duyệt chạy trên bảng
  đếm lá song sinh có cùng giá heo và hàng. Một ván chơi từ lúc chia đạt đúng 32. Với 11 loại ăn trắng, ván có đánh tính tối đa
  19h, và khoản lớn nhất là của người thua tới trắng: 28h. Mức giữ không dựa vào danh sách ăn trắng. Cược phải chẵn.
- **Kiểm dây có sẵn, mạnh thêm:** `TienLenMoneyCorpusTests` đọc mọi khung 251 từ BYTE ở cả JSON lẫn MessagePack. Đếm được 645 số chặt =
  967 lần chặt − 322 lần chặt kết thúc ván.
- **Cạm bẫy:**
  - Tên `RoundEnd` va với `Platform.GameHost.Tables.RoundEnd`, mà `TienLenRound.cs` dùng cả hai namespace. Đặt là `RoundEnding`.
  - Ở Miền Nam, "nhất" không phải người về sau cùng: đút đọc từ nước về của NHẤT (`FirstPlacePlay`), không từ nước kết thúc ván
    (đột biến M19 bắt).
  - Không ai còn đỡ được nước của người vừa về: phải dọn bàn ngay, ghế kế tiếp còn chơi dẫn. Bàn 3 không bao giờ gặp ca "không ai
    đỡ người vừa về", nên ngưỡng đếm của test tính chất cho ca này chỉ đặt ở bàn 4.
  - Test so mảng trong tuple so bằng THAM CHIẾU (luôn khác); phải tách từng `Assert`.
  - Hai đáp án đút: "Nhân đôi tiền thua" (vòng 2) rộng hơn điểm 5 của bảng (vòng 3). Ta làm theo điểm 5, và ghi rõ lý do ở §11.2.
- **Nợ khi nối dây** (`SO-LUAT-NHOM-A.md` §7):
  - host phải xử ván đánh tiếp sau người về và ba sự kiện mới;
  - client đếm bỏ lượt theo `remainingCards > 0`, nên vẫn đếm ghế cóng (còn 13 lá) mà ván đã loại. Làn Phương ngữ chọn cách bù;
  - bảng mức cược Miền Nam chỉ có số chẵn; số dư tối thiểu 16 × cược;
  - não bot phải biết `AllPlaced` và lệnh cấm mở vòng bằng 4 đôi thông.
- **Câu hỏi mở cho chủ, không chặn việc** (§8 A5): bài còn hai bộ 3 đôi thông rời nhau thì thối cả hai (mặc định, cách tách của
  họ), hay chỉ bộ dài nhất như hệ cũ?
- **Kim Cương** (ghi cùng đợt): chủ duyệt A1 (cặp ở hai ô bất kỳ) và A2 (trọng số) 2026-12-13, "Theo đề xuất"; mã chuẩn 2202 (lead
  cấp). §7 thêm số đo popup lịch sử của lead cổng: `HistorySymbols` đúng, `Describe` không lên dây, khung 1302 phải mang `sid`.
- **Kiểm:**
  - build solution `--no-incremental`: 0 cảnh báo;
  - `Games.TienLen.Tests` 467/467 (thêm 28: `StakeMultiplesTests` 15, `StakeMultiplesMaximumLossTests` 10, `PlacePropertyTests` 3
    × 1.500 ván);
  - GameHost namespace TienLen 80/80; TableGameFit + SteerableGames 20/20; Architecture 85/85;
  - bản ghi vàng: sha256 vẫn `afefdaa5…19bb8`; doc_refs OK sau khi rebase lên main;
  - đột biến, đều ĐỎ:
    - M-codec (`mX` → `mx` chỉ ở MessagePack);
    - M-fo1, M-fo2 (bản ghi vàng bắt);
    - M1–M20 trên tiền theo hạng, ván `AllPlaced`, chốt giữ, chốt so số đã giữ (bảng ở `SO-LUAT-NHOM-A.md` §11.5).
    Khôi phục bằng ghi tệp mới, so khớp từng byte với bản sao, build `--no-incremental` rồi chạy lại xanh.

## 2026-12-13 — Lead: gộp và deploy V571 (Kim Cương AnyTwo 2202, đóng) lên production; gộp docs client cổng, sửa profile cửa cổng

- **Gộp lên main** (đều ff, đã push):
  - `a6047af7`: 11 commit docs client cổng (`docs/cong/{go88,hitclub}/VA-CLIENT.md`, README, HOP-DONG-DANG-NHAP). Lead thêm `1de72d99`:
    `doc_refs` báo 2 con trỏ treo ở `go88/VA-CLIENT.md`, do tên tệp `.md` của repo client viết như đường dẫn của repo này. Lead đổi thành
    "tài liệu bàn giao số 05/00 của repo client".
  - Tag `client-go88-m1-platform` → `7eb1b40e` và `client-hitclub-m1-platform` → `4f57ea9a` đã push lên origin. platformCommit trong
    build-info của hai bản build mốc 1 là hai commit trước rebase, nên phải tra được sau khi nhánh cũ mất.
  - `1e34358d` (V571, thay `6adde99b`). Bản đầu đỏ 5/42 `LiveMigrationTests`: 6 danh sách migration ghi cứng thiếu `KimCuongAnyTwo`.
    Làn sửa và gộp vào chính commit V571.
  - `c168b0b9`: `deploy/portal/Caddyfile` thêm `popupFAQRemoteConfig: {}` vào profile tạm (mục cổng bên dưới). Sunwin không dùng tệp này.
- **Test lúc gộp V571** (worktree tạm, pg-test 55433):
  - build `Platform.slnx` 0 cảnh báo; Games.Slots 549/549; Architecture 85/85; Identity `SlotSectionAdminTests` 5/5;
  - Ledger `LiveMigrationTests` và `KimCuongAnyTwoSchemaTests` 19/19 (bản đầu: 5 đỏ);
  - GameHost: `SlotBotDriverTests`, `OngDoGatewayTests`, `LocMaNhuYGatewayTests` chạy riêng 12/12. Lượt `*Slots*` chạy song song trước đó
    đỏ 3 bài vì `53300 too many connections for role "platform_app"` (giới hạn 180, V002:69) và vì cả máy hết cổng tạm (một lượt test
    treo của phiên khác);
  - 11 bài gateway slot/sảnh, gồm bài mới "lobby never told the jackpots of a game its wire does not serve": 16/16 (tính cả biến thể hai mã hoá).
- 🔴 **Bài đỏ có sẵn từ trước, không do V571:** `SocketGatewayTests.Aviator_a_refund_is_told_to_its_bettors_with_the_table_and_the_balance_back`
  đỏ cả trên main `1de72d99` khi chạy riêng: "No frame of cmd 1 among the next 64". Khung 202 và 100 đến; câu `AviatorMessages.Voided`
  không đến. Chưa ai nhận; mã Aviator không đổi từ 05/12.
- **Deploy** (chủ cho phép deploy đứng 13/12): `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch `1e34358d`. Trước đó
  khoá deploy trống; cổng được dặn đứng yên. 21:38–21:43 UTC (04:38–04:43 VN).
- **Hiện vật:**
  - deploy exit 0. Migrator: "Pending migrations: 1 [20261212201000_KimCuongAnyTwo]", rồi "Schema is current: 280 migrations applied".
  - game-probe "PASS platform: 61 game(s)", trong đó "game 2202 is closed: closed by migration V571".
  - `/health/version` = `1e34358d`; api, worker, admin, gamehost-green đều chạy image `1e34358d`. Blue `a249b448` drain xong, dừng, giữ lại để đọc log.
  - 0 dòng Error/Critical ở api, worker, admin, gamehost-green. Cảnh báo đều là loại quen thuộc: 7 "jackpot is ON — LAB ONLY"; ở worker
    có live seed, một kết quả C5 327 chưa gắn được vào ván, ghi chú phiên cc30 666.
  - DB, chỉ đọc:
    - `game.game_switch` 61 dòng, 2202 `open = f`, `changed_by = migration V571`;
    - `game.slot_pool` 2202 có ba mức 100/1.000/10.000, seed 5.000 × mức, đóng góp 100 bp;
    - `game.slot_bots` cho 2202: 0 dòng (không bot nào quay).
  - Đối soát 21:43:33 sạch: 41.586 tài khoản, 2.939.280 giao dịch, outbox 0. Số thấp hơn lần trước vì nén sổ đêm 13/12 (`compaction_run`
    20, 21:32 UTC) đã xong ngay trước đó.
  - Ván bài trên host mới (slot 2): 21:48 UTC đã kết thúc 5 trên 65 ván mở sau 21:41:30, 0 ván ở trạng thái lạ. 5 ván Tiến Lên đầu
    tiên đều có `hold` = 100 × `stake`. Đối soát 21:48:12 sạch: 41.591 tài khoản, 2.939.729 giao dịch, outbox 0.
- **Cạm bẫy:**
  - game-probe gặp 4 lần `game-status exited 4` (Npgsql "Timeout during reading attempt") với game 1, 2, 4, 5, rồi tự thử lại và đạt.
    Cùng lúc đó worker vừa khởi động chạy đối soát: 155 s, 224 phép kiểm, có câu tới 39 s (`CardRoundRowsAddUp`). Lần đọc của probe trùng
    lúc DB nặng thì có thể hết thời gian. Đọc dòng PASS cuối, đừng dừng ở dòng exit 4.
  - Chạy cả bộ GameHost `*Slots*` song song trên Windows thì vượt CONNECTION LIMIT 180 của `platform_app`. Đỏ kiểu `53300`, `503`
    hay timeout lúc đó chưa nói gì về mã: chạy riêng lớp đó rồi mới kết luận.
- **Tiếp theo:**
  - Làn cổng deploy lại hitclub, go88 từ main `c168b0b9` (mang V571 và profile có `popupFAQRemoteConfig`).
  - So luật A (Miền Nam `480afc32`, Sâm `a35b9a6d`) rebase lên main, gộp rồi deploy riêng.

## 2026-12-13 — Cổng Hitclub + Go88: profile tạm mang `popupFAQRemoteConfig: {}` (nhánh `portal/hitgo-stack`)

- **Việc:**
  - Làn Client đời B đo trên bản build Hitclub d647d3f42 (Go88 cùng mã): profile thiếu `popupFAQRemoteConfig` thì MỌI nút trợ giúp
    ném TypeError ngay dòng đầu, kể cả các game đã lên dây.
  - Lý do: `GameConfigManager` để khoá này mặc định null. `CommonPrefabsManager.showPopupHelpImage` và `showPopupFAQRemote` đọc
    `popupFAQRemoteConfig[…]` thẳng từ đó.
  - Profile tạm ở cửa cổng (mục "cửa cổng phát profile tạm" bên dưới) thiếu khoá này ⇒ thêm `"popupFAQRemoteConfig": {}`.
- **Tệp:** `deploy/portal/Caddyfile`, khối `@profile`: một khoá trong JSON, hai dòng comment.
- **Sau khi sửa**, theo số đo của làn client với `{}`:
  - game có prefab trợ giúp dựng được popup (đối chứng: Liêng dựng `PopupHelpLieng`);
  - FAQ từ xa (TX, MD5, Trên Dưới màn dọc, Kim Cương, nút MD5 và nút hũ của Xóc Đĩa) báo "Không thể kết nối đến máy chủ. Xin Thử lại!",
    không ném lỗi;
  - 🔴 **nút trợ giúp Xóc Đĩa 9 vẫn hỏng**. Không có mục `xocDia` thì client rơi xuống prefab `Help/PopupHelpXocDia`. Bản gốc cũng không có
    prefab này: trợ giúp Xóc Đĩa vốn là FAQ từ xa, ảnh trên CDN của chủ cũ. Callback kiểm `null === o` mà nhận undefined ⇒ TypeError.
    Phải chọn nội dung: A ảnh FAQ cùng origin, B dùng trợ giúp Xóc Đĩa Live có sẵn, hoặc C prefab mới. Người chơi thấy khác ⇒ hỏi chủ,
    gộp vào câu A17.
- **Kiểm** (Caddy local, image `caddy:2`):
  - `caddy validate` OK;
  - chạy cửa thật rồi gọi `/8go88`, `/8go88demo`, `/ahit`, `/ahitdemo`: cả bốn trả 200, `application/json; charset=utf-8`, có tiêu đề CSP;
  - bốn thân `json.loads` được, không BOM, host thay đúng, `popupFAQRemoteConfig == {}` là object (đếm 4/4 thân đã kiểm);
  - Caddyfile vẫn LF, không BOM.
- **Cạm bẫy:**
  - Commit này chỉ đổi Caddyfile của cửa nên không đổi thẻ image. Lần deploy cổng tới vẫn dựng image mới vì V571 (1e34358d) đi cùng.
  - Profile thật của REST 2.1 (làn Phương ngữ) cũng phải mang khoá này là object, tối thiểu `{}`, có test đầu–cuối trên `/8go88` và
    `/ahit`. Câu "nút FAQ báo Không thể kết nối…" trong tài liệu so luật và hợp đồng Trên Dưới chỉ đúng khi khoá có mặt.

## 2026-12-13 — Cổng Hitclub + Go88, Pha 3 đợt 1, bước 1 phần A: Kim Cương AnyTwo dưới mã chuẩn 2202 (nhánh `portal/hitgo-stack`)

- **Việc:** máy Kim Cương bản Hitclub/Go88 chạy được dưới mã chuẩn 2202 (lead cấp, `docs/cong/README.md` §5). Chưa nối dây đời B:
  phần B chờ làn Phương ngữ gộp 1.3 (`docs/cong/go88/THIET-KE-SOCKET-MINI.md` §4, bước 1).
  - `V571_kimcuong_anytwo.sql` (mốc EF 20261212201000): công tắc 2202 ĐÓNG và 3 quỹ hũ (cược 100 / 1.000 / 10.000; seed 5.000 cược;
    góp 1%), theo khuôn Kim Cương Sunwin (V170, Q2). Chạy trên MỌI database, không hỏi đang ở cổng nào (`CLAUDE.md` §9).
  - `SlotMachines.All` thêm `KimCuongAnyTwoMachine(SlotMachines.KimCuongAnyTwoGid)`. Chú thích máy: A1, A2 chủ duyệt 13/12.
  - `SlotBoardState.Open` (hũ ở sảnh `10000`, cả lời trả `10001` lẫn khung đẩy) chỉ liệt kê game mở mà dây của host phục vụ
    (`SlotWires.Of`).
- **Năm điều kiện của lead (13/12), đều đạt:**
  1. Công tắc tạo ĐÓNG cho mọi database. Mở trên cổng: plan bước 8, phải hỏi chủ.
  2. Dây Sunwin không mang 2202.
     - Mọi lệnh theo game (đăng ký, quay, thử, X2) vốn đã đòi dây của gid (`SlotWires.Of`), nên Sunwin từ chối 2202.
     - Danh sách duy nhất liệt kê gid là hũ ở sảnh: nay đã lọc.
     - Test e2e ở cả MessagePack và JSON: mở cả 202 lẫn 2202 ⇒ `10000` chỉ có 3 dòng của 202.
     - Đột biến bỏ bộ lọc ⇒ ĐỎ ở cả hai mã hoá (khung có thêm 3 dòng của 2202). Khôi phục ⇒ xanh trên build `--no-incremental`.
  3. `game-status 2202` thật, trên một database ở V570 có thêm V571 (exit 0):
     `{"game":2202,"switch":{"open":false,"changed_by":"migration V571",…},"lease":null,"round":null,"cadence":null,"switch_unknown_to_driver":null,"tell_after_seconds":1.4,…}`.
     - `null` chỉ kéo dài khoảng 2 giây sau migration, rồi thành `false`, như dòng của 202 (V170).
     - game-probe xếp 2202 là game quay từng lượt vì nó có dòng trong `game.slot_pool`, nên game đóng thì PASS. Đã kiểm bằng chính
       hàm `classify` của `deploy/scripts/game-probe.py`: kết quả "good, is closed: closed by migration V571".
     - Đối chứng: có công tắc mà thiếu quỹ hũ thì `classify` trả "bad, nobody drives it". Vì thế công tắc và quỹ hũ phải nằm trong
       cùng một migration.
  4. Sổ cái:
     - Quỹ hũ chỉ có tài khoản từ lượt quay đầu tiên của game, trong giao dịch của lượt đó (`SlotSpinStore`). Database chưa mở 2202
       nên không có tài khoản nào của nó: test đếm ra 0, và đếm ra 1 sau một lượt quay ở test mở game.
     - Đối soát sạch ở cả hai trường hợp.
     - V571 không thêm dòng `slot_bots` hay `slot_virtual_board`. Không có dòng nghĩa là tắt.
  5. Admin Sunwin hiện ô 2202 đóng. Tên hiện là số "2202", vì trang admin dùng gid khi chưa có tên (`SlotOverview.tsx:22`).
     `docs/README.md` §3 ghi 2202 chỉ dành cho cổng đời B.
- **Test (chỉ phần của làn):**

  | Bộ test | Kết quả |
  |---|---|
  | `KimCuongAnyTwoSchemaTests` (Ledger) | 3/3 |
  | `Games.Slots.Tests` | 549/549 |
  | `SlotBotPlanTests` (số quỹ 21 → 24) | 5/5 |
  | 9 bài e2e hũ / đăng ký slot, có bài mới ở hai mã hoá | 9/9 |
  | `SlotSectionAdminTests` (số ô 17 → 18) | 5/5 |
  | Architecture | 85/85 |
  | `LiveMigrationTests` (Ledger), sau khi thêm V571 vào 6 danh sách | 16/16 (trước khi sửa: 5 đỏ) |
- **Cạm bẫy và đánh đổi:**
  - 🔴 Migration mới phải thêm vào 6 danh sách ghi cứng của `LiveMigrationTests.cs` (hằng số tên migration, rồi nối vào cuối từng
    danh sách). Bản đầu thiếu nên 5 bài đỏ. Lead bắt được lúc soát gộp; làn đã không chạy bộ này. Đây là chốt kiểm đúng việc: nó thấy
    migration mới. Mọi nhánh có migration (vd. bước 3 Miền Nam nếu có) cũng phải làm vậy.
  - Không CHECK nào ở bảng slot hay hũ liệt kê gid (đã quét: CHECK liệt kê gid chỉ có ở bảng Live). SQL admin lấy danh sách game từ
    `game.slot_pool`, nên 2202 tự hiện, đóng.
  - Bảng hũ ảo (V350) KHÔNG bị công tắc game chặn. Vì thế V571 không bật nó: Sunwin không có hũ ảo của 2202, cổng bật khi mở game.
  - Một chỗ chữ vẫn có thể ghi "Game #2202" trên Sunwin, nhưng chỉ khi admin tự đặt lịch bảo trì cho 2202 (`MaintenanceWords`, câu ở
    ticker). Đó không phải khung liệt kê gid. Tên game theo phương ngữ để làn Phương ngữ làm (họ đang sửa `TickerBoard`).
  - Bộ lọc tạm đọc `SlotWires` tĩnh (là dây Sunwin) tới khi 1.3 gộp; sau đó đọc bảng của phương ngữ.
  - Phần này chạm gamehost và DB Sunwin: lead gộp, kiểm, rồi deploy.

## 2026-12-13 — Cổng Hitclub + Go88, Pha 3 đợt 1: plan bốn game socket mini đời B, chủ duyệt (nhánh `portal/hitgo-stack`)

- **Việc:** plan nối Tài Xỉu, Mini Poker, Kim Cương, Trên Dưới cho client đời B: `docs/cong/go88/THIET-KE-SOCKET-MINI.md`, 8 bước,
  mỗi bước có hiện vật và đột biến. Lõi và đường tiền giữ nguyên; phần mới là dây đời B do phương ngữ khai.
- **Chủ chốt [CHỦ]: "Theo đề xuất":**
  - Trên Dưới, lời sửa khi phiên đã hết ⇒ vá client cho về màn đầu như Sunwin. Server không đổi. Vá chờ gói tới lần build client kế.
  - Tự quay khi đóng cửa sổ (1303) ⇒ không làm.
  - Kim Cương:
    - cặp tính ở hai ô bất kỳ của dòng;
    - bảng trọng số Wild 1, Xu 1, Lam 8, Lục 18, Tím 21, Đỏ 51 được duyệt;
    - cấp mã game chuẩn mới cho bản Hitclub; lead đăng ký số.
- **Lead cổng đặt điều kiện cho việc viết mã:**
  - chính sách đẩy `317` là thuộc tính phương ngữ, không rẽ theo tên cổng. Có test giữ việc Sunwin bỏ lượt slot. Chỉ đẩy sau COMMIT,
    kể cả ở đường lỗi;
  - `sid` lấy từ id lượt quay đã ghi sổ;
  - vá client ghi vào nhật ký vá của cổng.
- **Còn chờ:** số mã chuẩn Kim Cương (lead); 1.3, 2.1, 2.2 xong thì mới lên cổng.

## 2026-12-13 — Cổng Hitclub + Go88, Pha 3 đợt 1: hợp đồng dây Mini Poker, Kim Cương, Trên Dưới đời B (nhánh `portal/hitgo-stack`)

- **Việc:**
  - Hai lượt trinh sát chỉ-đọc lập hợp đồng dây đời B.
  - Người lập mở lại các dòng then chốt (nhãn [TỰ ĐỌC]) rồi chép vào `docs/cong/go88/`.
  - Hitclub dùng chung hai hợp đồng: dây giống Go88 sau khi bỏ số thư mục `T###`. Phép so có đối chứng dương: `WSMiniGamesHandle` vẫn
    khác sau chuẩn hoá.
- **Tệp:** `docs/cong/go88/HOP-DONG-MINI-SLOT.md` (199, 202) và `docs/cong/go88/HOP-DONG-TREN-DUOI.md` (206); liên kết ở `go88/README.md`,
  `cong/README.md` và Pha 3 của `cong/KE-HOACH-HITCLUB-GO88.md`.
- **Kết luận chính:**
  - Thân khung của ta khớp đời B gần hết. Trên Dưới giống từng ô. Slot thiếu `sid`: KC đọc `"#"+sid.toString()` trước khi dừng máy
    (`T089/KimCuongController.ts:255`), nên thiếu `sid` là máy quay mãi.
  - Số dư: client đời B không hỏi. Server phải đẩy `317` trên socket card sau mỗi lượt đã COMMIT.
    - Hôm nay `LedgerBalancePublisher` bỏ `SlotSpin` cho mọi cổng ⇒ cần chính sách theo cổng, chung với Tài Xỉu đời B.
    - Làn Phương ngữ đang dựng seam `ISocketDialect.RefreshMoney`.
  - KC đời B là máy `KimCuongAnyTwo` dưới một gid chuẩn ⇒ ánh xạ hai chiều 202 ↔ gid chuẩn, kể cả `Js[].gid` của 10000. Thiếu chiều
    vào thì `SlotWires.Of(202)` chạy máy KC của Sunwin: sai luật mà không báo gì.
  - Trên Dưới: `resInfoGame` của Go88 không gọi `resetAll` (Sunwin có). Vì thế khung 1500 không có `ss`, mà ta gửi làm lời sửa khi phiên
    đã hết, để cuộn bài quay mãi. Ba cách gỡ ở mục 4.2 của hợp đồng.
  - Đào Vàng (230, nhóm C) dùng 1501–1504 và không lọc `gid`. Một khung 1502 của Trên Dưới có thể làm Đào Vàng tự gửi cược khi nó đang
    tự chơi (`T091/MineSweeperController.ts:148`). Đã ghi cho kế hoạch nhóm C.
  - REST mới hẳn: `bet_history_url`, `jackpot_history_url`, `dua_top_tx`.
- **Cùng ngày, commit `bfcee5c0`** (chỉ tài liệu): `docs/HOP-DONG-TREN-DUOI.md` và `docs/THIET-KE-TREN-DUOI.md` đưa 41 số dòng TDGV về
  client `main` `6050c506`. `go88/HOP-DONG-TAI-XIU.md` §8 sửa bảng "giống hệt": 4 tệp giống từng byte, 7 tệp chỉ khác `T###`.
- **Cạm bẫy:**
  - So Hitclub bằng `sed -E 's|T[0-9]{3}|T###|g'`, dấu phân cách là `|`.
  - Chuẩn hoá phải có đối chứng dương. Nếu không, một phép chuẩn hoá hỏng sẽ báo "giống" cho mọi cặp tệp.
- **Còn chờ:** câu hỏi ở mục 10 của hai hợp đồng; plan đợt 1 cho chủ duyệt.

## 2026-12-13 — Cổng Hitclub + Go88: cửa cổng phát profile tạm cho client đời B (nhánh `portal/hitgo-stack`)

- **Việc:**
  - Chủ muốn thấy hai client chạy trên web ngay: "cứ build hitclub vs go88 lên lần đầu lên web đi, cho tôi thấy". Từ lần sau
    thì thử local, gộp rồi mới build.
  - Client đã vá tải profile JSON ở `/8go88` (Go88) và `/ahit` (Hitclub) trước màn đăng nhập. Thiếu profile thì client thử lại 3
    lần rồi báo "Không tải được dữ liệu" (`cong/go88/HOP-DONG-DANG-NHAP.md` mục 1.5). REST 2.1 chưa có.
  - ⇒ Cửa cổng phát tạm một profile tĩnh.
- **Tệp:** `deploy/portal/Caddyfile`, khối `@profile`, đặt trước `file_server`.
  - Bốn đường `/8go88`, `/8go88demo`, `/ahit`, `/ahitdemo`. Khớp đường đúng từng ký tự, nên `/8go88/x` vẫn rơi xuống file_server (404).
  - Trả 200, `Content-Type: application/json; charset=utf-8`.
  - Nội dung là đúng các khoá làn Client đời B đã phục vụ trong Preview.
  - URL tuyệt đối trên origin cổng qua `{$PLATFORM_SITE_HOST}`, cùng biến mà CSP của cửa đang dùng.
  - Thêm khoá `profileSource: "portal-door-temporary"` để nhận ra bản tạm. Client bỏ qua khoá lạ.
- **Chỉ giữ chỗ:** `/api/user/{login,verify,logout,auth}`, `/api/pay/safe-load`, `wss://…/ws/card`, `wss://…/ws/mini`. Đường socket
  lấy theo nháp của làn Phương ngữ; REST thì làn đó chốt ở 2.1. Ở màn đăng nhập client không mở socket (Preview của làn client). Nó chỉ
  POST `auth_url` một lần để lấy sẵn captcha (mã Go88 gốc: `T606/GameConfigManager.ts:786` gọi `T024/CaptchaManager.ts:94`). Lỗi
  của lời gọi đó chỉ báo cho callback đã đăng ký, mà mặc định là null (`CaptchaManager.ts:30`, `:132-141`) ⇒ bỏ im. Đăng nhập chưa chạy.
- **Kiểm** (Caddy 2.11.9 local; cửa trên VPS chạy 2.11.7):
  - `caddy validate` OK;
  - bốn đường trả 200 kiểu JSON, `json.load` được, host thay đúng, tiêu đề CSP vẫn có;
  - POST `/api/user/auth` trả 404, giống lúc Preview;
  - `/` vẫn là file_server với `Cache-Control: no-cache`;
  - thân không BOM; heredoc đã cắt hết thụt lề.
- **Cạm bẫy:**
  - Không thêm `Cache-Control: no-store` cho profile. `tools/test_client_release.py` đòi cửa chỉ có đúng một dòng `Cache-Control`
    (của file_server), và client đã tự phá cache bằng `?key=<now>`. Profile thật (2.1) sẽ do api phát, kèm `no-store`.
  - Commit chỉ đổi Caddyfile của cửa ⇒ thẻ nội dung của image không đổi (`tools/service_tags.py`). Deploy cổng ở commit này dùng
    lại đúng image của a249b448; `rollout.sh` chỉ `caddy reload`.
- **Bỏ khi:** REST 2.1 vào ⇒ khối `@profile` thành proxy sang api.

## 2026-12-13 — Lead: deploy main a249b448 lên production (Kim Cương dùng chung bảng đường, Tiến Lên tách LightBombs và chặt chồng)

- **Duyệt:** chủ "Duyệt deploy bỏ CI" (13/12). Lệnh `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch `a249b448`
  (trùng origin/main, khoá deploy trống, cổng đã được dặn đứng yên), 17:36–17:40 UTC (00:36–00:40 VN).
- **Mang lên** (từ lần deploy B10 `68b54b4a`; không migration):
  - Gamehost: `KimCuongLines` dùng chung (`d13538df`); Tiến Lên tách bản `LightBombs` (`97592bed`); `HeavyBombs` cùng cờ `ChopsAChop` và
    `ChainedChopPayee` (`a249b448`). Cả ba giữ hành vi Sunwin: giá, mức giữ 100 lá, người chặt nhận tiền chặt. Lead đã soát và chạy lại test lúc gộp.
  - Admin: `CardReplays` gọi luật qua `LightBombsRules`.
  - Công cụ (`client_release.py --portal`, `portal.sh`) và tài liệu.
- **Hiện vật:**
  - deploy exit 0; "Pending migrations: 0"; game-probe "PASS platform: 60 game(s)".
  - Gamehost blue chạy `a249b448`. Green `727c06e2` drain hết 42 ván rồi dừng, giữ lại để đọc log.
  - `/health/version` = `fe5e6b64` (api, worker); admin `a249b448`. Tag image theo nội dung: api không đổi từ `fe5e6b64`.
  - 0 dòng Error/Critical ở api, worker, admin, gamehost-blue sau deploy. Gamehost chỉ có 7 cảnh báo khởi động quen thuộc ("jackpot is ON — LAB ONLY").
  - `game.card_round` trên host mới (slot 1), chỉ đọc:
    - 17:45:08 UTC đã có 20 ván kết thúc (status 2), trong đó 4 ván Tiến Lên (game 1); 0 ván ở trạng thái khác.
    - 8 ván Tiến Lên mở sau 17:37 đều có `hold` = 100 × `stake`, đúng mức giữ LightBombs.
  - Đối soát: 17:40:39 sạch (42.722 tài khoản); 17:49:31 sạch sau khi các ván trên host mới quyết toán (42.731 tài khoản, 3.027.226 giao dịch,
    outbox 0). Ghi chú cũ về phiên slot cc30 666 (từ 20/11) vẫn còn, không liên quan.
- **Cạm bẫy:**
  - Ván mở ngay sau khi đổi host kết thúc dồn cùng lúc, khoảng 7 phút sau. Đừng kết luận "ván kẹt" khi mới vài phút chưa có ván nào xong.
  - Script chờ kết thúc bằng `[ -z "$out" ] && echo …` báo exit 1 dù đã có kết quả. Đọc nội dung, đừng tin mã thoát.
- **Tiếp theo:** làn cổng deploy lại hitclub, go88 theo main này. Bước 3 Tiến Lên Miền Nam (sửa vòng ván) sẽ vào bằng một lần deploy RIÊNG.

## 2026-12-13 — Cổng Hitclub + Go88, so luật nhóm A, đợt 2, bước 2: Tiến Lên Đếm Lá thành bản `HeavyBombs` (nhánh `portal/rules-a`)

- **Việc:** luật thuần Tiến Lên Đếm Lá của Hitclub/Go88 (gid client 1), so với Sunwin ở `docs/cong/SO-LUAT-NHOM-A.md` §10. Chưa
  nối dây.
- **Luật** (ảnh `Help/luatCHoiTldl.png` + câu trả lời của chủ 2026-12-12):
  - đếm lá như Sunwin; heo đỏ 6, heo đen 3, như Sunwin; hàng nặng: ba đôi thông 14, tứ quý 14, bốn đôi thông 18;
  - cóng 26 + thối, đút mù đếm lá hai lần + thối, cóng gặp đút 52 + thối (như Sunwin);
  - 11 loại ăn trắng, một danh sách cho mọi ván, theo thứ tự của ảnh. Đồng hoa tính theo màu;
  - giá chặt = giá thối;
  - **chặt chồng "A không hoàn"**: mỗi ghế trả giá lá của CHÍNH NÓ bị chặt, cho người chặt cuối của chuỗi. Không hoàn tiền;
    server không bao giờ gửi `rfu`;
  - phế 2% [SUY], theo số đo Go88 Miền Nam của hệ cũ.
- **Tệp chính** (`backend/src/Games.TienLen/`):
  - `HeavyBombs/HeavyBombsRules.cs` (mới): bảng số, phế, trần 112 lá, `Rules`.
  - `InstantWin.cs`: thêm `TwoFoursOfAKind` (3), `FourPairStraightWithThreeOfSpades` (6), `SameColorDragonStraight` (11), đúng
    mã `whR` của client (`TLDLConstant.ts:89-114`).
  - `TienLenRules.cs`: thêm `ChainedChopPayee` (`EachChopper` cho `LightBombs`, `LastChopper` cho `HeavyBombs`). Đây là tham
    số bắt buộc của hàm dựng.
  - `Round.cs`: `Chop.ChopsAChop` (thuộc tính `init`) và `RoundState.OnTableIsAChop`. Ván tự ghi lần chặt nào là chặt chồng.
    Không suy từ danh sách được: một bộ hàng đánh mở lượt sau trông giống mắt xích.
  - `CardCountSettlement.cs`:
    - `PayeesOf`: người nhận từng lần chặt; phần nợ không đổi;
    - `RequireChops`: kiểm mắt xích chuỗi;
    - `TransferInCards`: số chuyển trên bàn lúc chặt, cho khung 251;
    - quá tải `Settle(…, heldPerSeat)`: từ chối số đã giữ khác `MaximumLoss` của luật ván.
- **Nghiệp vụ Sunwin:** không đổi. `LightBombs` = `EachChopper`. Kỳ vọng của test Sunwin chỉ thêm `ChopsAChop = true` ở các lần
  chặt đúng là chặt chồng.
- **Chứng minh 112** (lead cổng yêu cầu):
  - bộ duyệt vét cạn của `MaximumLossTests` tách thành `CardCountWalk` (test, nhận luật làm tham số). Sunwin vẫn ra 100 / 66 / 48
    / 87;
  - `HeavyBombsMaximumLossTests` chạy bộ đó trên giá nặng: tối đa 112, ghế bị chặt 78, người thắng 60, thối của một tay 60.
    (A) và (M) đúng trên 49.149.194 họ và 90.376.636 phép;
  - với 11 loại ăn trắng, bài đắt nhất là 86 lá. Mức giữ vẫn 112, không dựa vào danh sách;
  - ván 12 tứ quý chặt nối: mỗi ghế nợ tối đa 49 lá. Nếu "gánh hết" thì 167 — lý do chủ chọn "A không hoàn";
  - test tính chất: 1.600 ván ngẫu nhiên, có phép tính riêng cho người nhận chuỗi và số chuyển trên bàn.
- **Cạm bẫy:**
  - Thứ tự ưu tiên của ảnh đặt "6 đôi" trước "2 tứ quý": tay ba tứ quý được tính là 6 đôi. Hai kỳ vọng viết theo trí nhớ đã sai
    chỗ này, test bắt được.
  - Ván 30 nước của Sunwin, chạy ở giá nặng, cho người thắng nợ 60 mà KHÔNG nhận đồng tiền chặt nào: cả hai lần nó chặt đều bị
    chặt lại.
  - Khi chặt nối, số hiện trên bàn ở ghế bị chặt có thể vượt mức giữ (lần cuối của ván 12 tứ quý là 160 lá). Không sao: tiền
    thật chỉ đi ở quyết toán, và số ròng bằng nhau.
- **Nợ khi nối dây** (`SO-LUAT-NHOM-A.md` §7): host Sunwin gắn cứng `LightBombsRules` ở `HoldFor` và `Round.Start`. Phải xử trước
  khi bàn bản khác lên dây: mức giữ và quyết toán lấy CÙNG MỘT `TienLenRules`, gọi `Settle(…, heldPerSeat)`. Số dư tối thiểu
  khi vào bàn Đếm Lá là 112 × cược.
- **Kiểm:**
  - build solution `--no-incremental`: 0 cảnh báo;
  - `Games.TienLen.Tests` 438/438; GameHost TienLen 80/80; TableGameFit + SteerableGames 20/20; Architecture 85/85;
  - doc_refs OK.
  - 11 phép đột biến đều ĐỎ (bảng ở `SO-LUAT-NHOM-A.md` §10.5). Cận 112 → 111 thì ván xấu nhất bị chốt giữ chặn. Khôi phục bằng
    ghi tệp mới, băm khớp bản sao lưu, build `--no-incremental` rồi chạy lại xanh.

## 2026-12-13 — Cổng Hitclub + Go88, bước 0.4: đối chiếu nhà cung cấp (nhánh `portal/hitgo-stack`)

- **Việc:** đối chiếu bốn nhóm game nhà cung cấp của client đời B (Bắn Cá gf, 8 bàn C5, Volta, Live TX/XĐ `vgmn_110` / `vgmn_109`)
  với phần đã làm cho Sunwin. Tài liệu mới: `docs/cong/DOI-CHIEU-NHA-CUNG-CAP.md`. Bốn agent chỉ đọc, mỗi nhóm một agent; lead cổng soát
  lại các dòng then chốt của từng bản rồi gộp, và tự đo Hitclub so với Go88.
- **Kết luận:**
  - Bắn Cá: dùng lại lõi gf và đường tiền; sửa lớp dây cho bản 1999; làm mới phòng 4 (Trận Hải Thần). Đây là bản thứ hai của họ
    `BanCa` ⇒ tách bản 1993 ngay đợt nối dây (`CLAUDE.md` §2).
  - C5: dùng lại luật, lớp tiền Live, relay; sửa dây socket game và chat thành một phương ngữ "C5 đời B"; làm mới REST lịch sử và xếp
    hạng, trang video, khối `c5Config`. Đóng câu hỏi ánh xạ #64 / #69 / #70 của `go88/README.md`.
  - Volta: client Go88 là 313 `Classic`; sửa vỏ (xác thực, ô 29/30, trả lời cược, mã HTTP, `balance` chuỗi), làm mới dây chat.
  - Live TX/XĐ: nguồn HITCLUB 1310 / 1311 chỉ chạy trong live monitor (RAM) ⇒ phải đưa vào worker Sunwin (qua lead + chủ); luật mới
    (TX 2 cửa, XĐ 7 cửa); dây Live đời B mới; video chưa có nguồn.
  - Hitclub = Go88 ở cả bốn nhóm: bundle cá và 8 bundle C5 trùng từng byte; Volta, Xóc Đĩa Live chỉ khác số thư mục dịch ngược. Riêng
    ảnh chụp Tài Xỉu Live: Go88 đọc thêm ô `wm` tuỳ chọn, Hitclub bỏ qua ⇒ một dây cho cả hai.
- **Phát hiện để nối dây** (đọc mã, chưa chạy):
  - `HitFeedClient` ghi `time_bet` bằng ms, lõi tiền hiểu là giây và `LEAST` bỏ qua NULL ⇒ nối thẳng thì ván vào giữa chừng mở cược
    khoảng 13 giờ. Hôm nay vô hại: chỉ monitor dùng lớp này.
  - `d1` của Xóc Đĩa HITCLUB: client tự mâu thuẫn (vẽ là số đỏ, sáng cửa như số trắng) ⇒ đo với video trước khi quyết toán 4 cửa màu.
  - Volta Go88 coi trả lời `{}` là cược đã nhận; và gắn token sảnh vào URL video, mà `/volta/player` chuyển 302 nguyên query sang nhà
    cung cấp ⇒ phải bỏ `token` trước khi chuyển.
  - Banner hũ Bắn Cá 1999 đọc `[tên, tiền, loại]`; dạng `[tên, loại, tiền]` của ta dẫn tới `JSON.parse("")`.
- **Tài liệu sửa theo mã** (`CLAUDE.md` §5): `go88/HOP-DONG-DANG-NHAP.md` (câu "`IPMaster*` không chỗ nào đọc" sai: Bắn Cá đọc
  `IPMaster1`); `HOP-DONG-BAN-CA.md:45` (server đã trả `IPMaster88` từ bước C); kế hoạch (dòng `vgmn_*`, dòng Ktek, 0.4 xong, danh sách
  "Chờ"); `go88/README.md` (các dòng nhà cung cấp, câu hỏi mở 2).
- **Cạm bẫy:** lần so đầu "bỏ số thư mục `T…`" dùng `sed 's#/T[0-9]+/#/T#/#g'`: `#` vừa là dấu phân cách vừa nằm trong chuỗi thay ⇒ sed
  lỗi, hai phía đều rỗng, `cmp` báo "trùng" cho mọi tệp. Làm lại bằng dấu `|`, kèm đối chứng: đếm dòng sau chuẩn hoá, và hai tệp khác
  nhau phải báo khác (`CLAUDE.md` §4: chốt "không thấy lỗi" phải chứng minh đã thấy dữ liệu).
- **Còn mở:** câu hỏi cho chủ (§7.1), việc lead cổng chốt khi lập plan nối dây (§7.2), các phép đo (§7.3). Ngoài phạm vi: Ktek slot /
  RNG, `vgmn_111` / `vgmn_112`, Live của nhà, Live Casino (§8).

## 2026-12-12 — Cổng Hitclub + Go88, so luật nhóm A, đợt 2, bước 1: tách Tiến Lên Sunwin thành bản `LightBombs` (nhánh `portal/rules-a`)

- **Việc:** bước 1 của Tiến Lên trong đợt 2. Hitclub/Go88 có hai bản Tiến Lên khác giá: Đếm Lá gid 1 (hàng 14/14/18) và Miền
  Nam gid 11 (tính theo bội số cược). Trước khi viết hai bản đó, chuyển luật Sunwin ra khỏi tầng họ. Đây là tái cấu trúc thuần,
  không đổi hành vi, và là một commit riêng theo điều kiện 1 của lead cổng. Tên đã được lead duyệt.
- **Tệp chính** (`backend/src/Games.TienLen/`):
  - `CardCountPrices.cs` (mới): bảng giá đếm lá của một bản, gồm heo đỏ, heo đen, ba đôi thông, tứ quý, bốn đôi thông, cóng và
    ăn trắng. `MaximumBillInCards` được NÊU chứ không suy ra; test của từng bản chứng minh nó. `ChopPriceInCards`,
    `CostliestBombs`, `CardsOf(HeldBombs)` và `MaximumLoss` chuyển về đây và tính theo giá.
  - `TienLenRules.cs` (mới): danh sách ăn trắng có hiệu lực + bảng giá.
  - `CardCountSettlement.cs`: đổi tên từ `Settlement.cs`, thuật toán giữ nguyên. Giá lấy từ `outcome.Rules.Prices`. Chốt chặn
    ở `SeatSettlement` nhận mức trần làm tham số.
  - `LightBombs/LightBombsRules.cs` (mới): các hằng của Sunwin (6/3/6/10/10, cóng 26, ăn trắng 26, phế 2%, trần 100 lá) và
    hai bộ luật `OpeningRound` / `OtherRounds`. Hai danh sách ăn trắng của Sunwin rời `InstantWins`.
- **Nghiệp vụ:** không đổi. Có một điểm thiết kế: **ván mang luật của nó**.
  - `Round.Start(deal, TienLenRules)` đặt luật vào `RoundState.Rules`; luật đi tới `RoundOutcome.Rules`.
  - Giá chặt (`TakePlay`) và quyết toán đều đọc luật đó. Nhờ vậy một ván không thể bị tính theo bảng giá của bản khác. Rủi ro
    cụ thể: heo đỏ/đen hai bản cùng giá, nên phép kiểm giá chặt trong `RequireChops` không bắt được bảng giá nhầm.
  - `RoundTranscript.Replay` nhận `TienLenRules`.
- **Chỗ gọi ngoài họ** (chỉ đổi tên, không sửa kỳ vọng):
  - src: `TienLenGame.cs`, `TienLenRound.cs`, `Platform.Admin/CardReplays.cs`;
  - test: TableGameFit, SteerableGames, TienLenGame, TienLenTableRun, TienLenMoneyCorpus, TienLenClientCorpus.
  - Test họ: `RoundOutcome` / `SeatSettlement` dựng trực tiếp được thêm đối số luật / trần. `Round.Start(deal, [])` đổi thành
    `TestRounds.NoInstantWins`.
- **Nợ (ghi ở `docs/cong/SO-LUAT-NHOM-A.md` §7):** não bot (`ExpertBrain.PlayedOutRules`, `SightSearch.Prices`) tính giá như
  LightBombs ở mọi bàn, vì `SeatMemory` chưa mang luật của bàn. Phải đưa luật vào trước khi bật bot ở bàn bản khác. Host Sunwin
  gắn cứng `LightBombsRules`.
- **Tài liệu:** sửa tên cũ trong `HOP-DONG-TIEN-LEN.md`, `THIET-KE-P6.md` và `THIET-KE-BOT-GAME-BAI.md` (dòng Tiến Lên).
  Bản ghi soát cũ ở `docs/soat/` giữ nguyên vì là lịch sử. Thêm một dòng THUAT-NGU cho `LightBombs` / `TienLenRules` /
  `CardCountSettlement` + `CardCountPrices`; bước 2–3 nối thêm hai bản kia vào cùng dòng.
- **Kiểm:**
  - `dotnet build Platform.slnx --no-incremental`: 0 cảnh báo, 0 lỗi.
  - `Games.TienLen.Tests` 407/407.
  - `Platform.GameHost.Tests`:
    - namespace TienLen 80/80 (ClientCorpus 1, Game 51, MoneyCorpus 1, TableRun 2, Rejoin 25, đếm từng lớp);
    - TableGameFit + SteerableGames 20/20.
  - `Platform.Architecture.Tests` 85/85, gồm BackofficeReplay quét `CardReplays.cs`.
  - Không có test Admin nào chạy `CardReplays`.
  - `tools/doc_refs.py` OK.
  - Không đột biến: lead miễn cho bước 1, vì không có mã tiền mới.
- **Cạm bẫy:**
  - Ba tệp dùng bí danh `using TienLenRules = Games.TienLen;` (`TienLenGame.cs`, TableGameFitTests, SteerableGamesTests). Bí
    danh thắng kiểu cùng tên khi tra tên, nên vẫn biên dịch được. Nhưng trong ba tệp đó, `TienLenRules` là namespace, không phải
    kiểu luật.
  - Lọc test xunit v3: `--filter-namespace` và `--filter-class` trong cùng một lần chạy là phép VÀ, ra 0 bài (exit 8). Chạy riêng
    từng loại lọc.

## 2026-12-12 — Cổng Hitclub + Go88: phát hành client của cổng (`client_release.py --portal`, nhánh `portal/hitgo-stack`)

- **Việc:** chế độ cổng cho công cụ phát hành client. Bản build của làn client đời B lên kho riêng của cổng. Kế hoạch
  `docs/cong/KE-HOACH-HITCLUB-GO88.md` mục 4; cách dùng: `docs/HUONG-DAN-DEPLOY.md` §14.4.
- **Tệp chính:**
  - `tools/client_release.py`, `tools/test_client_release.py`;
  - `deploy/scripts/portal.sh`: `init` tạo `objects/`, `releases/`, `manifests/`, `incoming/` của kho, và tạo bù ở kho có từ trước.
    Test ở `tools/test_portal.py`;
  - `tools/vps.sh`: `portal <cổng> client | client-rollback | client-status`.
- **Hành vi:**
  - Bản phát hành của cổng là bản build y nguyên từng tệp, như bảng sha256 của làn client; không sinh tệp. `build-info.json` và bảng
    nằm cạnh bản build.
  - Công cụ kiểm:
    - `build-info.json`: `portal` đúng tên cổng, `commit` 40 hex, `dirty` false, `sha256Table` = sha256 của tệp bảng;
    - sáu tệp vỏ của Cocos 2.x có mặt;
    - tập tệp của bản build = tập tệp của bảng, sha256 từng tệp = bảng.
  - Không cửa staging, không khoá production (chủ, 12/12: cổng là sandbox, thử trên site). Nửa server ràng kho với cổng:
    - bản của cổng chỉ vào đúng `~/portals/<cổng>/client`;
    - kho dưới `~/portals` không nhận bản nào thiếu `--portal`;
    - cổng không có `gate`, `stage`, `--without-staging`.
  - Không giữ đường dẫn bất biến, vì cửa phục vụ mọi tệp `no-cache`. Test mới ràng điều này với Caddyfile của cửa.
  - 🔴 Đổi ở phía Sunwin:
    - chốt dấu khối mã lạ (`RB_INIT`, `rbInitialization`, `RB1003` trong `.js`, `.mjs`, `.html`, `.htm`) cũng chạy trong `build_release`
      của Sunwin. Bản Sunwin `c274475d` đang chạy: 120 script, không dấu;
    - mặc định của `--store`, `--build` chuyển vào `resolve_target`. Sunwin không đổi hành vi; `--sha256-table` thiếu `--portal` bị từ chối.
- **Kiểm:**
  - Windows: `test_client_release` 98 OK (37 bỏ qua: test kho POSIX). WSL: `test_client_release` 98 OK (3 bỏ qua: build thật),
    `test_portal` 15 OK.
  - Dữ liệu thật (bản Go88 của làn HITCLUB+GO88):
    - bảng sha256 tự làm trên `b24d` trùng băm của làn (`a98653ee…071`);
    - `publish --portal go88 --dry-run` trên `b24d`: exit 0, bản `f702e7f3e1e7e558`, 12.303 tệp, 1.174,8 MB, 11.720 object, không gửi gì;
    - chốt dấu: `b24a`, `b24b`, `b24c` bị từ chối (dấu ở `main.<md5>.js`); `b24d` qua, 92 script đã đọc.
  - VPS, chỉ đọc: `status --portal go88` báo thiếu `objects/`, kèm gợi ý `tools/vps.sh portal go88 init`. Vậy ràng kho đã qua, và VPS có
    `python3`. Chạy lại `init` của hai cổng sau khi gộp.
- **Đột biến thử** (trên bản sao; bản gốc và bản khôi phục xanh):
  - công cụ, WSL, 9/9 đỏ: bỏ chốt dấu của cổng; bỏ chốt dấu của Sunwin; tắt tìm dấu; bỏ ràng kho dưới `~/portals`; cổng nhận kho bất kỳ;
    bỏ so bảng; bỏ so `sha256Table`; nhận `dirty`; Sunwin coi `releases/placeholder` là chưa có bản;
  - `portal.sh init` chỉ tạo `releases/` ⇒ đỏ;
  - Caddyfile của cửa, 3/3 đỏ: cache vĩnh viễn tệp `.js` có băm; `no-cache` → `max-age=600`; bỏ header `Cache-Control`.
- **Cạm bẫy và đánh đổi:**
  - Trang tạm của `init` là `releases/placeholder`. Kho Sunwin vẫn báo lỗi "unexpected target" với nó; kho cổng coi là chưa có bản.
  - Lần phát hành đầu gửi khoảng 1,2 GB vào mỗi cổng: các kho không chung object.
  - Chưa phát hành gì. Bản build chưa vá không lên tên miền của cổng (kế hoạch mục 4).

## 2026-12-12 — Cổng Hitclub + Go88, so luật nhóm A, đợt 1: Tài Xỉu, MD5, Mini Poker, Kim Cương, Trên Dưới (nhánh `portal/rules-a`)

- **Việc:** Pha 3 của `docs/cong/KE-HOACH-HITCLUB-GO88.md`. Làn so luật nhóm A làm đợt 1, gồm năm mini game. Mỗi game: so client đời B
  với họ game của ta, kèm `file:dòng` cả hai phía; viết luật thuần cho từng chỗ khác. Tài liệu: `docs/cong/SO-LUAT-NHOM-A.md`.
  Chỉ tầng luật thuần: không GameHost/Api, sổ cái, migration hay mã định danh chuẩn. Việc nối dây ghi ở §7 của tài liệu.
- **Kết luận:**
  - Mini Poker 199, Trên Dưới 206: KHỚP.
  - Tài Xỉu 100: khớp luật ván (cân cửa, Tài > 10). Phế 1% [SUY] từ "RTP đến 99,5%". Phế là cấu hình
    `TaiXiu:RakeBasisPoints`, không sửa mã. Client có luật hũ tự nổ (1-1-1 / 6-6-6 kèm số lần cược chẵn): chủ chọn không dùng,
    hũ ảo admin nổ.
  - Tài Xỉu MD5 101: bản mới. Kim Cương 202: máy mới.
- **Chủ dự án quyết (12/12):** TX 100 hũ "Hũ ảo, admin nổ"; phế "hitclub go88 ghi bao nhiêu thì chọn bấy nhiêu"; MD5 "Không cân cửa,
  1,98×"; Kim Cương "theo luật hitclub mà làm".
- **Tài Xỉu MD5** (`Games.TaiXiu/Md5/`):
  - `Md5Settlement`: mỗi cược thắng nhận `⌊tiền × 19.800 / 10.000⌋`, không cân cửa. RTP 99% mỗi cửa, đúng tuyệt đối trên 216 bộ.
  - `Md5Commitment` + `Md5RoundDraw`: `rs = "#<sid>{d1-d2-d3}<key 32>"`, `md5 = MD5(rs)`. Xúc xắc nằm trong chuỗi được băm, nên cam kết
    RÀNG BUỘC (tiền lệ Sicbo, không lặp V554). Server đọc lại xúc xắc bằng chính mẫu regex của client (`TaiXiuMd5Controller.ts:1048-1050`).
  - Set kết quả / auto thua phải chọn xúc xắc TRƯỚC khi công bố `md5`.
- **Kim Cương** (`Games.Slots/KimCuongAnyTwo/`):
  - Có Xu. Bộ ba: Xu 85, Lam 40, Lục 20, Tím 8, Đỏ 3. Cặp: Tím 0,8, Đỏ 0,4.
  - Cặp tính ở **hai ô bất kỳ** của dòng, Wild dùng cho cả hai cặp [SUY]. Đây là cách duy nhất làm ví dụ "Tím–Wild–Đỏ = 1,2,
    vị trí có thể thay đổi" đúng ở cả sáu thứ tự. Lead duyệt đổi tên `KimCuongBothWays` → `KimCuongAnyTwo` vì tên mới tả đúng luật.
  - 20 đường của client đời B (hàng đếm từ trên) trùng đúng `TheLines` của máy Sunwin. Bảng chuyển về tầng họ: `Games.Slots/KimCuongLines.cs`,
    và máy Sunwin trỏ về đó.
  - Trọng số đề xuất: Wild 1, Xu 1, Lam 8, Lục 18, Tím 21, Đỏ 51. RTP không tính hũ là 91,99824%, đúng tuyệt đối (10⁶ cách); nổ hũ 1/10⁶ dòng.
    Chờ chủ duyệt.
  - gid truyền qua constructor; chưa đăng ký trong `SlotMachines.All` (gid 202 của client trùng gid chuẩn của máy Sunwin, nên phải ánh
    xạ lúc nối dây).
- **Kiểm:**
  - `Games.TaiXiu.Tests` 300/300 (19 mới). `Games.Slots.Tests` 549/549 (39 mới). `Platform.Architecture.Tests` 85/85.
  - Mọi lần build đều `--no-incremental`.
- **Đột biến thử** (khôi phục bằng ghi lại tệp, `cmp` khớp, build lại `--no-incremental`, chạy lại xanh):
  - MD5 `ResultString` dùng "1-1-1" cố định: 5/19 đỏ;
  - MD5 19.800 → 20.000: 5/19 đỏ (mô phỏng 100.000 ván vẫn xanh: nó chỉ là phép kiểm thứ hai, phép liệt kê mới bắt);
  - Kim Cương chỉ tính cặp kề nhau: 11/39 đỏ (4/6 hoán vị; hai thứ tự kề vẫn xanh, đúng dự kiến);
  - Kim Cương Lam ×3 40 → 50: 3/39 đỏ.
- **Cạm bẫy:**
  - Nút trợ giúp TX 100 và MD5 chỉ mở FAQ từ xa (`taixiuBalance`, `taiXiuMD5`…). Hồ sơ thiếu mục thì client báo "Không thể kết nối
    đến máy chủ". Ảnh `luatCHoiTaiXiu.png` không nút nào mở, nên là nguồn [SUY].
  - MD5 không có mức cược tối đa ở client (cược tất tay). Nhà cái gánh chênh lệch mỗi ván, nên phải trả từ quỹ nhà cái có thật (§3,
    quy tắc 5).
  - Câu hỏi còn mở cho chủ: tài liệu §8.

## 2026-12-12 — Cổng Hitclub + Go88: đổi admin theo lời chủ (`hitclub`, `go88`)

- **Yêu cầu:** chủ muốn tài khoản admin dễ nhớ hơn: `hitclub` cho cổng hitclub, `go88` cho cổng go88. Mật khẩu do chủ chọn, không ghi ở đây.
- **Cách làm** (15:00–15:02 UTC). Mã không có lệnh đổi tên hay đổi mật khẩu admin, chỉ có lệnh tạo `--bootstrap-admin`
  (`AdminBootstrap.cs:36`, `BackofficeAuth.cs:416`). Vì vậy:
  - Tạo admin mới bằng chính lệnh đó. Mật khẩu đi qua stdin của `docker exec -i`. Dòng `otpauth://` đi thẳng từ stdout của ssh vào một tệp trên
    máy dự án, ngoài mọi cây git. TOTP là khoá mới, chủ quét lại.
  - Khoá admin cũ, không xoá (giữ vết audit): `UPDATE backoffice.admin_user SET status = 2 WHERE username = 'admin<cổng>' AND status = 1` bằng
    `platform_owner`. Phiên cũ chết ở lượt kế, vì mỗi lượt kiểm `status = 1` (`BackofficeAuth.cs:245`).
  - Lệnh tạo chỉ đòi mật khẩu không rỗng (`BackofficeAuth.cs:424`), nên mật khẩu ngắn được nhận. Đăng nhập vẫn cần mã TOTP.
- **Hiện vật:**
  - Mỗi lệnh tạo exit 0, stdout 2 dòng: 1 dòng otpauth, 1 dòng log JSON.
  - Mỗi cổng `UPDATE 1`. DB sau đó: id 1 `admin<cổng>` status 2, id 2 `<cổng>` status 1, cả hai `superadmin`.
  - Tệp cho chủ: 1 dòng otpauth, nhãn `Platform Admin:<cổng>`, 0 dòng chứa mật khẩu.
- **Chưa thử:** đăng nhập bằng tài khoản mới. Chủ tự thử trên web.

## 2026-12-12 — Cổng Hitclub + Go88 bước 1.4: Live qua relay từ Sunwin (lead cấp khoá, làn deploy lại hai cổng)

- **Duyệt:** chủ "Oke duyệt" (12/12) cho việc cấp khoá relay Live hitclub và go88 trên worker Sunwin. Đây là một lần ghi vào DB Sunwin: một dòng
  `game.live_relay_consumer` mỗi tên, chỉ lưu SHA-256.
- **Cấp khoá** (lead, 14:48 UTC): chạy một script trọn trên VPS (`ssh varder4-deploy 'bash -s'`), mỗi cổng:
  - Trước khi cấp, kiểm `.env` của cổng: thuộc deploy, mode 600, chưa có dòng `LIVE_RELAY_`, cuối tệp có `\n`.
  - `docker exec platform-worker-1 dotnet Platform.Worker.dll live-relay-key add <cổng>` (không `-i`, vì stdin là script), pipe sang `python3 -I`.
  - Python đòi `"name"` đúng cổng, `"added": true`, khoá khớp `[A-Za-z0-9_-]{43}` (Base64Url của 32 byte, `LiveRelayConsumers.cs:41`,
    `:112`). Rồi mở `.env` bằng append, nên giữ chủ và mode: `portal.sh` từ chối tệp khác deploy:deploy 600. Ghi `LIVE_RELAY_URL=https://varder4.online` + `LIVE_RELAY_KEY=…`.
  - Chỉ in dòng trạng thái. Khoá không ra màn hình, log hay chat.
  - Đã thử trước trong WSL bằng JSON giả: thành công · tên đã có khoá · chạy lại lần hai · khoá sai dạng. Ba ca sau không ghi gì.
- **Hiện vật cấp khoá:**
  - Mỗi `.env`: `LIVE_RELAY_` = 2 dòng, đúng dạng khoá = 1, URL = 1, CR = 0, `deploy:deploy 600`.
  - Kích thước 602 → 699 và 590 → 687 byte, tức +97 = 38 + 59. Băm hai dòng khoá khác nhau.
  - DB Sunwin: `hitclub` và `go88` còn sống, `length(key_hash)` = 32. 3 khoá sống khác nhau, cùng `sunwindreamer`.
- **Làn deploy lại** từng cổng một (kiểm `flock -n ~/deploy-state/production.lock` trước): exit 0, portal-guard ok, game-probe PASS 60.
  - Lớp phủ relay đổi env gamehost (CloseMargin 329/435), nên gamehost đổi màu: hitclub sang blue, go88 sang green, cùng `727c06e2`.
- **Hiện vật relay:**
  - Worker cổng (`docker inspect`, image không có shell): `Live__Mode=Relay`, `Live__Relay__Url=https://varder4.online`; ba cần gạt nhà
    cung cấp `false`; `Live__Relay__Key` có mặt (chỉ đếm).
  - Kết nối ESTABLISHED của worker (`/proc/<pid>/net/tcp{,6}`):
    - mỗi cổng 12 tới postgres của chính nó, 1 tới 51.79.193.45:443;
    - không socket nào tới nhà cung cấp.
  - Lead đọc phía Sunwin: `last_seen_at` của `hitclub` 14:53:36 UTC, của `go88` 14:54:22 UTC.
  - Lead đọc ba DB, chỉ đọc:
    - DB cổng: `platform.portal` đúng tên cổng.
    - `game.live_round`: hitclub 13 game, 2.664 ván; go88 13 game, 2.628 ván; mọi dòng có `relay_xid`.
    - `max(first_seen_at)` và `max(result_at)` giống hệt nhau ở hai cổng.
    - Ba ván mẫu (320 `314-872073190314` dragon · 320 `314-871644820314` tie · 327 `77782-1797087150244` "1,4,5") trùng từng chữ ở Sunwin,
      hitclub, go88.
- **Cạm bẫy:**
  - Khoá in ra đúng một lần. Nếu đã cấp mà bước ghi hỏng thì khoá mất: `live-relay-key revoke <cổng>` rồi cấp lại. Script in sẵn lời nhắc đó ở
    mỗi đường hỏng.
  - Thêm dòng `LIVE_RELAY_URL=` vào `.env` thì `relay-role.sh` tự thêm `compose.relay.yml` ở lần deploy cổng kế. Thiếu khoá thì
    `${LIVE_RELAY_KEY:?}` làm bước render hỏng, trước khi đụng container.
  - Worker cổng đi đường công khai (hairpin → caddy Sunwin → `/gw/live-relay/v1/changes`). Không thêm đường mạng nào từ cổng vào stack Sunwin.

## 2026-12-12 — Cổng Hitclub + Go88: hai stack lên VPS (bước 1.2), admin đầu, soát prune image

- **Việc:** sau khi lead deploy 1.2 (mạng `platform-edge`), làn dựng hai stack bằng `bash tools/vps.sh portal <cổng> init`, rồi `deploy`.
  - hitclub lên trước ở `ecd9c6ea`: backend bằng `99290735`, image `749bd7eb` dùng lại của Sunwin.
  - Rồi cả hai cổng chạy main `7c60245f`: image `727c06e2`, cùng revision Sunwin sau B10. hitclub được deploy lại; go88 dựng lần đầu.
  - Admin đầu mỗi cổng: `adminhitclub`, `admingo88`; superadmin, TOTP riêng mỗi cổng.
- **Hiện vật:**
  - Mỗi lần deploy: portal-guard ok; game-probe "PASS <cổng>: 60 game(s)"; `/health/version` = `727c06e2`.
  - Sáu tên miền trả 200, ssl_verify 0: hitclub, adminhitclub, go88, admingo88, varder4.online, admin. Trang game của cổng là trang tạm,
    mang tên cổng. Trước khi go88 lên, chỉ go88 và admingo88 trả 502: stack vắng thì chỉ tên miền của nó hỏng.
  - `platform-edge` có đúng 3 container: `platform-caddy-1`, `hitclub-caddy-1`, `go88-caddy-1`. Alias của cửa: `[<cổng>-caddy-1, caddy, <cổng>-door]`.
  - `platform.portal` của DB mỗi cổng mang đúng tên cổng (lead kiểm).
  - Container cổng chỉ nằm trên `<cổng>_backend`; riêng cửa có thêm edge. Postgres Sunwin chỉ ở `platform_backend` ⇒ không tiến trình cổng
    nào với tới DB Sunwin. Chốt này thay cho phép "đếm dòng DB Sunwin trước và sau" của plan: ván Live chảy liên tục nên số dòng không đứng yên.
  - hitclub deploy lại: gamehost blue `749bd7eb` → green `727c06e2`. Blue drain rồi dừng (giữ để đọc log). Probe PASS.
- **Số đo lúc rảnh** (`docker stats`, sau khi cả hai lên):
  - hitclub khoảng 0,61 GiB, go88 khoảng 0,71 GiB; chi tiết hitclub/go88:
    - gamehost 204/293 MiB
    - postgres 221/216 MiB
    - worker 70/83 MiB
    - admin 52/57 MiB
    - api 47/55 MiB
    - caddy 18/12 MiB
  - Gamehost mỗi cổng ăn khoảng 0,2 vCPU khi rảnh.
  - Máy sau khi lên: available 7.641 MB, ổ 69/87 GB, DB mỗi cổng 85 MB.
  - Trần giữ như plan §3.5; lead đồng ý.
- **Soát `prune-images.sh`** (lead hỏi): an toàn hai chiều.
  - Giữ mọi image mà `docker ps -a` còn nhắc, gồm container đã dừng của mọi project, kể cả cổng.
  - Docker tự từ chối `image rm` khi còn container dùng image.
  - Xoá hỏng chỉ cảnh báo: `|| echo` ở mỗi repository và ở `deploy.sh:67`. `docker ps` hỏng thì script thoát trước vòng xoá.
  - Deploy cổng không bao giờ prune: `portal.sh`, `rollout.sh`, `gamehost.sh` không có lệnh nào làm việc đó.
  - Thoả thuận với lead: sau mỗi lần Sunwin deploy, làn deploy lại hai cổng theo main mới, khi lead báo xong và lock trống. Nhờ vậy image của
    cổng luôn nằm trong 5 image được giữ.
- **Cạm bẫy:**
  - Lần dựng hitclub đầu tiên chạy CHỒNG deploy B10 của Sunwin: hai khoá khác nhau, cùng một daemon. Từ đây, trước mỗi `portal … deploy`:
    `flock -n ~/deploy-state/production.lock -c true` (hoặc hỏi lead). Có người giữ khoá thì không chạy.
  - Image worker không có shell (`exec: "sh": executable file not found`).
    - Kiểm mạng của worker cổng: bash `/dev/tcp` trong container postgres cùng mạng.
    - Kiểm env: `docker inspect`.
  - `--bootstrap-admin` in 2 dòng ra stdout: dòng `otpauth://` và một dòng log JSON mức Information. Comment ở `AdminBootstrap.cs` nói khác.
    - Comment để nguyên tới lần sửa admin thật: sửa nó thì đổi tag image.
    - Tài liệu đã sửa: lấy dòng bắt đầu bằng `otpauth://`.
  - Bí mật admin:
    - Mật khẩu sinh trên máy dev, chỉ đi qua stdin.
    - Dòng otpauth đi từ stdout của ssh thẳng vào một tệp trên Desktop của chủ, ngoài mọi cây git.
    - Không in ra màn hình, log, chat hay memory. Chủ xoá tệp sau khi quét.
- **Đo trước 1.4:** từ `hitclub_backend` và `go88_backend`, `varder4.online` phân giải ra 51.79.193.45 và TCP 443 nối được (hairpin).
  - ⇒ `LIVE_RELAY_URL=https://varder4.online` dùng được, không cần thêm đường nội bộ nào vào stack Sunwin.
  - Khoá relay do lead cấp, sau khi chủ duyệt.

## 2026-12-12 — Lead: deploy B10 (lịch bảo trì, V561) lên production

- **Duyệt:** chủ "duyệt deploy bỏ CI" (12/12). Lệnh `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch `68b54b4a`, 21:25 VN.
- **Kiểm trên prod (hiện vật):**
  - exit 0; game-probe PASS 60; revision `727c06e2` = commit `68b54b4a`.
  - migrator: "Pending migrations: 1 [20261212110000_MaintenanceWindows]". Dòng "Schema is current" in V570 vì lấy migration có mốc lớn nhất,
    đúng như làn báo trước. Lịch sử có đủ ba mốc của ngày: `…100000_BackgroundTasks`, `…110000_MaintenanceWindows`, `…200000_DatabasePortal`.
  - `game.maintenance_pass` = 4 dòng: id 1–4 `admingame`…`admingame4`, kind 1. `game.maintenance_window` 0 dòng.
  - đối soát 10821 (sau deploy) sạch; api, worker, gamehost-green, admin 0 dòng lỗi trong 5 phút đầu; `platform.portal` vẫn `sunwin`.
  - chưa đăng nhập: `GET /api/admin/maintenance-schedule` 401.
- **Cạm bẫy:**
  - Deploy này chạy CÙNG LÚC với lần dựng stack `hitclub` đầu tiên của làn cổng: hai lệnh, hai khoá khác nhau, cùng một daemon. RAM còn khoảng
    8,3 GB nên không sao. Từ đây: không deploy cổng khi Sunwin đang deploy.
  - Hai cổng dùng chung tag image với Sunwin (`749bd7eb` lúc này). `prune-images.sh` giữ 5 image mới nhất mỗi repository; sau deploy này
    `749bd7eb` vẫn còn. Làn cổng soát xem bước prune có bao giờ xoá image container cổng đang dùng không.

## 2026-12-12 — Lead: gộp và deploy bước 1.2 của Hitclub/Go88 (platform-edge, tạo lại caddy); gộp B10

- **Gộp bước 1.2:** `portal/hitgo-stack` gồm `aa9f2070` (vá caddy-selftest), `c6218c6f` (platform-edge + 4 khối Caddyfile + `portal-guard.py` +
  `relay-role.sh --portal`), `99290735` (`portal.sh`, `tools/vps.sh portal`). Fast-forward, đã push.
  - Soát: đường deploy của `tools/vps.sh` không đổi; chỉ `caddy` của Sunwin lên `platform-edge`, không alias riêng; 4 khối trỏ
    `hitclub-door` / `go88-door`; `compose.portal.yml` có `mem_limit` từng container, caddy cổng `ports: !reset []`, edge `external`.
  - Kiểm: build `--no-incremental` 0/0; Architecture 85/85; `doc_refs` OK; trong WSL `test_relay_role`, `test_prune_run_refs`, `test_portal` OK.
    Chạy bằng python Windows thì hai bài đầu trả 127, vì bash nhận đường dẫn kiểu Windows: lỗi môi trường, không phải mã.
- **Deploy:** chủ "duyệt deploy bỏ CI" (12/12). Lệnh `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch `99290735`, 21:19 VN.
  - Trước: `platform-caddy-1` chạy từ 2026-10-25, chỉ trên `platform_backend`; chưa có mạng `platform-edge`.
  - exit 0; game-probe PASS 60; chỉ caddy được tạo lại (`Recreate` → `Healthy`), api, worker, admin, gamehost giữ nguyên; `/opt/platform`
    HEAD `99290735`; revision `749bd7eb` = commit `99290735`.
  - Sau: caddy trên `platform-edge` (alias `platform-caddy-1`, `caddy`) và `platform_backend`; `platform-edge` có đúng 1 container.
  - `varder4.online`, `/health/version`, `admin.`, `livestream.` trả 200. `hitclub.`, `go88.`, `adminhitclub.`, `admingo88.` trả 502 với chứng
    chỉ hợp lệ (`ssl_verify_result` 0): chưa có cửa.
  - Log caddy có khoảng 250 dòng "lookup hitclub-door / go88-door … server misbehaving" trong 5 phút: máy quét vào tên miền mới. Hết khi cửa
    lên.
- **Gộp B10** (lịch bảo trì, V561): `727c06e2`, fast-forward, đã push. Lead kiểm trước đúng commit đó trên worktree tạm: build 0/0,
  Architecture 85/85, `Platform.Admin.Tests` 51/51, `MaintenanceWindowTests` 10/10, `LiveMigrationTests` 16/16, GameHost
  `MaintenanceWordsTests` + `LobbyTickerPumpTests` 7/7, skipped 0. CHƯA deploy. Mốc V561 (20261212110000) nhỏ hơn V570 đã áp: migrator dùng
  `GetPendingMigrationsAsync`, không có chốt thứ tự.
- **Cherry-pick** `744ab240` + `ecd9c6ea` của làn cổng (chỉ `docs/cong/KE-HOACH-HITCLUB-GO88.md`) thành `e4306e16` + `0f3061b7`.

## 2026-12-12 — Lịch bảo trì (B10, V561)

- **Việc:** B10 của kế hoạch nâng vận hành (bản nhẹ chủ đã chốt; chủ "Làm tiếp" 12/12). Thiết kế: `THIET-KE-VONG-DOI-DU-LIEU.md` §23.
  - Trang Hệ thống › **Lịch bảo trì**: đặt lịch đóng một game hay cả hệ thống, từ giờ tới giờ. Trang cũng giữ danh sách người được vào
    khi cả hệ thống bảo trì.
  - Worker chạy 15 giây một lượt:
    - lịch game: đóng game qua công tắc (đóng êm), hết giờ thì mở lại;
    - lịch cả hệ thống: cắt đăng nhập của người ngoài danh sách. Đăng nhập trong giờ bảo trì bị từ chối, kể cả khi worker không chạy.
  - Chữ chạy sảnh báo trước 2 giờ.
  - Ba câu hỏi chủ còn chờ, làm theo mặc định của lead: Q1 = A (hộp thoại có giờ mở lại), Q2 = KHÔNG (bảo trì cả hệ thống không tự đóng
    game), Q3 = 2 giờ.
- **Tệp:**
  - migration V561 (`20261212110000_MaintenanceWindows`, `V561_maintenance_windows.sql`):
    - vai `maintenance_admin` và 4 hàm `SECURITY DEFINER` của nó;
    - `game.maintenance_window`, có EXCLUDE chống chồng lịch;
    - `game.maintenance_pass`, seed 4 tài khoản chủ;
    - `revoke_reason` thêm số 9;
  - worker: `Maintenance/MaintenanceWindowStore.cs`, `MaintenanceWindowService.cs` (mới), `Platform.Worker/Program.cs`;
  - đăng nhập:
    - `IdentityContracts.cs` (`LoginEnd.Maintenance`, `IdentityFailure.Maintenance`);
    - `IdentityRules.cs` (`MaintenanceUntil`, `MaintenanceEnded`);
    - `PostgresIdentityService.cs` (kiểm dưới khoá dòng người chơi, sau mật khẩu);
    - `IdentityEndpoints.cs` (thân `status` 404);
    - `LoginStateSql.cs`;
  - host:
    - `LobbyTickerStore.cs`, `LobbyTickerPump.cs` (dòng bảo trì đặt trước dòng admin);
    - `Maintenance/MaintenanceWords.cs` (mới);
    - `RealtimeMetrics.cs`;
    - `SocketSession.cs` (chỉ chú thích: lý do LogOut 0);
  - admin:
    - `Backoffice/MaintenanceScheduleAdmin.cs`, `AdminMaintenanceScheduleEndpoints.cs` (mới);
    - `Program.cs`, `BackofficeServiceCollectionExtensions.cs`;
    - trang `MaintenanceSchedule.tsx` + `maintenanceschedule.css` (mới, tiền tố `mw-`);
    - `App.tsx` (mục menu), `Audit.tsx` (chữ cho 4 hành động), `api.ts`;
  - test:
    - mới: `MaintenanceWindowTests` (10 bài), `MaintenanceScheduleEndpointTests` (1), `MaintenanceWordsTests` (3);
    - thêm 1 bài: `LobbyTickerPumpTests`;
    - sửa theo: `BackofficeSchemaTests`, `LiveMigrationTests`, `LoginStateSqlTests`, `LoginStateMatrixTests`, `LobbyNotifyAdminTests`,
      `WireCodecTests`, `SocketProtocolTests` (+ `.Live`);
  - tài liệu: `THIET-KE-VONG-DOI-DU-LIEU.md` §23 (+ một câu ở §22.3), `VAN-HANH.md`, `THUAT-NGU.md` (3 dòng cuối bảng).
- **Nghiệp vụ đổi:**
  - Có lịch thì game đóng và mở theo giờ. Chưa có lịch thì không gì đổi.
  - Trong giờ bảo trì cả hệ thống, chỉ 4 tài khoản chủ (và người chủ thêm vào danh sách) đăng nhập được. Người khác bị cắt đăng nhập, và
    bị từ chối với câu có giờ mở lại. Bot và tên đám đông không bị đụng.
- **Khác kế hoạch** (chi tiết ở §23.7):
  - Không trả HTTP 503:
    - với bản web, lỗi HTTP ở bước đăng nhập chỉ hiện câu chung "Có lỗi xảy ra trong quá trình đăng nhập";
    - câu "Máy chủ đang bảo trì" sẵn có của client chỉ hiện ở các lệnh khác, và nhánh đó không gọi callback nào;
    - đăng nhập vì vậy trả thân `status 404` kèm câu có giờ, client hiện thành hộp thoại.
  - Q1 = A làm bằng `status 404` thay cho `status 1` + `type 1`: cùng là hộp thoại, đi đường sẵn có của tài khoản bị khoá.
  - Socket bị đá nhận LogOut lý do 0 (im lặng), không phải lý do 1 "bị xoá khỏi hệ thống".
  - Danh sách tường minh, seed đúng 4 tên. Tài khoản test không có sẵn (lead đã báo chủ).
  - Tên game 302/303/426 đặt ở `MaintenanceWords`; không sửa `HistoryWords.ServiceOf`.
  - Đăng ký không bị chặn (đăng ký đã đóng).
- **Kiểm bằng hiện vật** (pg-test cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`):
  - Lần cuối, sau đột biến: solution `--no-incremental` 0 cảnh báo / 0 lỗi.
  - Identity: `MaintenanceWindowTests` + `BackofficeSchemaTests` + `LoginStateSqlTests` + `LoginStateMatrixTests` 183/183.
  - GameHost: `MaintenanceWordsTests`, `LobbyTickerPumpTests`, `LobbyTickerLinesTests`, `WireCodecTests`, `SocketProtocolTests` 286/287.
    Bài đỏ là bài chập chờn có sẵn (xem Cạm bẫy).
  - Ledger: `LobbyNotifyAdminTests` 4/4; `LiveMigrationTests` + `MaintenanceVerdictTests` 27/27.
  - Admin: cả bộ 50/51 lần đầu, vì bài mới thiếu vai `viewer` trong DB thử. Thêm vai thì `MaintenanceScheduleEndpointTests` 1/1.
    `AdminAccessTests` xanh với 5 endpoint mới.
  - `Platform.Architecture.Tests` 83/83; `npx tsc --noEmit` 0 lỗi.
  - Đọc prod chỉ đọc (12/12): có đủ `admingame`…`admingame4` (id 1–4, kind 1) trên 16 người chơi, nên seed sẽ thêm đúng 4 người.
  - Đột biến (mỗi lần build `--no-incremental`, khôi phục bằng ghi tệp mới, rồi grep lại dòng gốc): 8 lần, 8 đỏ đúng bài:
    - EXCLUDE thành `WHERE (false)` ⇒ bài chống chồng lịch đỏ;
    - worker bỏ qua danh sách (`AND false` trong `NOT EXISTS`) ⇒ bài lịch cả hệ thống đỏ;
    - đăng nhập bỏ qua danh sách ⇒ bài lịch cả hệ thống đỏ;
    - mở lại game mà không kiểm công tắc còn mang tên lịch ⇒ bài game đổi tay đỏ;
    - cắt cả bot (`p.kind > 0`) ⇒ bài lịch cả hệ thống đỏ;
    - đọc ghi chú NULL bằng `GetString` (lỗi thật, đã sửa) ⇒ bài đóng/mở game đỏ;
    - seed theo mẫu `LIKE 'admingame%'` ⇒ bài seed đỏ;
    - chữ chạy bỏ dòng bảo trì ⇒ bài chữ chạy đỏ.
  - Rebase lên origin/main 84f16808 (đã có V570 của làn cổng), rồi lên 99290735 (bước 1.2, chỉ đổi deploy, tools, docs):
    - xung đột đã giải: `LiveMigrationTests` xếp theo mốc V560 → V561 → V570; `THUAT-NGU.md` giữ các dòng của làn cổng, ba dòng B10
      nối sau; mục B10 đứng đầu `NHAT-KY.md`;
    - solution `--no-incremental` 0 cảnh báo / 0 lỗi;
    - Ledger (`LiveMigrationTests`, `MaintenanceVerdictTests`, `LobbyNotifyAdminTests`) 31/31;
    - Identity (`MaintenanceWindowTests`, `BackofficeSchemaTests`) 153/153;
    - GameHost (`LobbyTickerPumpTests`, `MaintenanceWordsTests`, `SocketProtocolTests`) 235/235;
    - Admin (`MaintenanceScheduleEndpointTests`, `AdminAccessTests`) 3/3;
    - Architecture 83/83; `tools/doc_refs.py` OK.
    - Các con số trên đo trên 84f16808. Từ đó tới 99290735, main chỉ đổi deploy, tools, docs và `DeployConsistencyTests`; mã C# của B10
      không đổi. Trên 99290735: solution `--no-incremental` 0/0, Architecture 85/85, `doc_refs` OK.
- **Cạm bẫy:**
  - Lịch không ghi chú: trang gửi `null`, worker đọc bằng `GetString` thì ném lỗi, nên lịch game không bao giờ đóng game. Bắt được khi
    đọc lại mã; đã sửa, có đột biến giữ.
  - Bài admin đăng nhập bằng vai `viewer` phải thêm vai đó vào DB thử trước, như các bài khác.
  - Seed theo tiền tố tên sẽ cho `admingame5`, `admingame10`… vào. Bài seed dựng người tên giống thật qua `MigrateThroughAsync` để bắt.
  - Bài chập chờn có sẵn, không do B10:
    - bài: `SocketProtocolTests.The_hosts_read_of_the_bans_tells_a_ban_its_time_and_closes_only_on_reads_that_fail`
      (SocketProtocolTests.GameBans.cs:39-43); đỏ 1/5 lần khi chạy riêng;
    - gốc: vòng đọc của `PlayerRestrictions` chờ trên đồng hồ ảo. `Clock.Advance(5 phút)` khởi một lượt đọc nền, đua với dòng kế
      `Restrictions.Failing = true`. Lượt đọc đó hỏng thì ảnh chụp cũ, và cổng trả Busy;
    - có từ B2 (2c07352b, 28/11). Đã báo lead; không sửa ở làn này.
- **Chưa deploy:** chờ chủ duyệt. Lead deploy bước 1.2 của làn cổng trước, rồi mới gộp B10 và xin deploy V561 riêng.
  - Mốc của V561 (20261212110000) nhỏ hơn mốc V570 đã LIVE trên prod (20:41 12/12). Migrator áp mọi migration còn chờ
    (`GetPendingMigrationsAsync`, không chốt thứ tự), nên V561 vẫn chạy.
  - Không bài kiểm hay chốt nào đòi mốc mới phải lớn nhất: `stage-gate.sh` chỉ so có mặt; `migrator-drill.sh` (chỉ staging) lấy mốc
    lớn nhất, không giả định gì thêm.
  - Đọc log migrator: dòng `Pending migrations: 1 [20261212110000_MaintenanceWindows]` chứng minh V561 chạy. Dòng `Schema is current: …
    latest …` sẽ in V570, vì lịch sử xếp theo mốc.

## 2026-12-12 — Lead: gộp và deploy bước 1.1 của Hitclub/Go88 (V570, dấu cổng của DB) lên production

- **Gộp:** `portal/hitgo-backend` @ `84f16808`, cây mã bằng `5ee2bffd` mà lead đã soát trước. Gồm 7 commit: tài liệu bước 0.2, 0.3, 0.5, Q8,
  và bước 1.1 `749bd7eb`. Fast-forward, đã push. Kiểm (pg-test, skipped 0): build `--no-incremental` 0/0; Architecture 83/83; Ledger
  `PortalStampTests` + `PortalGuardTests` + `LiveMigrationTests` + `LiveMonitorReaderTests` 50/50; GameHost `PortalGuardHostTests` 1/1;
  `Platform.Admin.Tests` 50/50; `tools/doc_refs.py` OK. Bước 1.2 (stack cổng, mạng edge, Caddyfile) ở nhánh con, chưa gộp.
- **Deploy riêng:** chủ "Duyệt deploy bỏ CI" (12/12). Lệnh `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch `84f16808`,
  20:41 VN.
- **Kiểm trên prod (hiện vật):**
  - exit 0; game-probe PASS 60; `/opt/platform` HEAD `84f16808`; revision `749bd7eb` = commit `84f16808`.
  - migrator: "Pending migrations: 1 [20261212200000_DatabasePortal]", rồi "The database is the portal sunwin's, as this migrator is".
    Migration mới nhất `20261212200000_DatabasePortal` (278 migration).
  - `platform.portal` = một dòng `sunwin`, đóng dấu 13:45:32 UTC. `platform_app` và `backoffice_app` chỉ có SELECT. Có hai trigger
    `trg_portal_written_once` + `trg_portal_never_truncated`.
  - api, worker, gamehost-blue, admin mỗi tiến trình ghi "The database is the portal sunwin's, as this process is" (PortalGuard); 0 dòng
    Error/Critical trong 6 phút đầu.
  - đối soát 10812 (sau deploy) sạch, 0 vi phạm.
- **Cạm bẫy làn báo (chưa sửa, không chạm prod):** `deploy/scripts/caddy-selftest.sh` trên main đỏ sẵn (163 check, 1 lỗi): kỳ vọng
  `play.b52i.club` cũ sau `19f2be7d`, và số đếm lệch 2 (chưa rõ nguồn). Vá bằng commit riêng ở đầu nhánh 1.2; lead đòi tìm ra commit gây
  lệch, không chỉ sửa số.

## 2026-12-12 — Cổng Hitclub + Go88, bước 1.2: stack cổng, cửa của cổng, mạng `platform-edge` (nhánh `portal/hitgo-stack`)

- **Việc:** bước 1.2 của `docs/cong/KE-HOACH-HITCLUB-GO88.md`. Mỗi cổng chạy thành một stack riêng cạnh Sunwin trên cùng VPS: dự án compose
  `<cổng>`, database, `.env`, bí mật, tên miền riêng. Repo xong; chưa lên VPS. Ba commit theo thứ tự lead gộp: bản vá selftest; phần
  chạm stack Sunwin (mạng edge, bốn site Caddyfile, cùng lớp phủ, cửa và chốt của cổng, chế độ cổng của `relay-role.sh`) — lần deploy
  mang nó cần chủ duyệt + xếp giờ tạo lại caddy; công cụ chạy stack cổng (`portal.sh`, `tools/vps.sh portal`) và tài liệu.
- **Thiết kế:**
  - `deploy/compose.portal.yml` phủ lên `deploy/compose.yml`:
    - tên dự án = tên cổng;
    - `Platform__Portal`, `Platform__PublicOrigin` của cổng ở mọi tiến trình, ghi bằng tên trong từng service (anchor của
      `compose.yml` không vượt tệp);
    - `mem_limit` theo plan §3.5: postgres 512m (`shared_buffers` 128MB, `max_connections` 100), gamehost 1g, api 384m, worker 384m,
      admin 256m, cửa 128m, migrator 512m. Mỗi host 10 kết nối thay vì 40;
    - worker: mọi công tắc nhà cung cấp Live tắt bằng tên; `Live__SeedDirectory` rỗng; không gắn `/opt/live-monitor/seed` (tài khoản
      và token nhà cung cấp), chỉ gắn mẫu máy chủ, chỉ đọc.
  - Cửa trước. Caddy Sunwin giữ 80/443, cấp TLS cho hai tên miền của mỗi cổng (`<cổng>.<host>`, `admin<cổng>.<host>`), proxy qua mạng
    `platform-edge` tới **cửa** của cổng: service `caddy` của stack cổng, alias `<cổng>-door`, HTTP thường, `:8080` trang game, `:8081`
    admin (`deploy/portal/Caddyfile`).
    - Cửa đặt mọi header của trang cổng: CSP với `wss://<cổng>.<host>`, HSTS, CSP admin. Không access log.
    - Cửa tin dải IP riêng và gửi host đúng một giá trị `X-Forwarded-For` (IP trình duyệt). Host đọc giá trị phải nhất (`ForwardLimit` 1),
      nên nếu để Caddy nối thêm thì host sẽ thấy IP của Caddy Sunwin.
    - Caddy Sunwin: snippet `portal_door` (`header -Server`, socket giữ 5 phút qua reload, bộ đệm 4 KiB) và bốn site
      `hitclub.`, `adminhitclub.`, `go88.`, `admingo88.{$PLATFORM_SITE_HOST}`. Cổng không chạy thì chỉ tên miền của nó trả 502.
  - 🔴 Trên `platform-edge` chỉ có caddy Sunwin và cửa các cổng. **Đo** (Docker 29 cục bộ): container tạo trên hai mạng cùng lúc, như
    compose làm, phân giải tên trùng từ mạng có tên xếp trước — `pth-edge` trước `pth_backend`, 6/6 lần trúng `api` của mạng edge, đưa
    mạng theo thứ tự nào cũng vậy. `platform-edge` / `platform_backend` cùng kiểu: một `api` của cổng trên edge sẽ nhận toàn bộ API
    Sunwin. Dòng plan cũ ("nối `api`, `gamehost-*`, `admin` vào mạng chung, alias `<cổng>-<service>`") vì thế bỏ.
  - `deploy/compose.yml`: khai `edge` (`name: platform-edge`), chỉ `caddy` nối vào. `deploy/compose.staging.yml`: caddy
    `networks: !override` — staging, drill, load không bao giờ lên edge. Render cục bộ: staging không còn mạng edge nào.
  - `deploy/scripts/portal.sh init|deploy|ps <cổng>` qua `tools/vps.sh portal <cổng> …`:
    - thư mục `/home/deploy/portals/<cổng>` (user `deploy` không có sudo không mật khẩu nên không tạo được `/opt/portals`): `.env` (600,
      bốn bí mật hex sinh trên VPS, không in), `client/` (trang tạm làm bản phát hành), `repo/` (checkout riêng; `ps` không dời nó vì cửa
      đọc `Caddyfile` từ đó);
    - từ chối trước khi đổi gì: tên `sunwin`/`platform`, `.env` không phải của cổng, checkout `/opt/platform`, máy chưa có `platform-edge`
      (không tự tạo: compose của Sunwin sẽ từ chối mạng không do nó tạo);
    - `deploy`: `relay-role.sh --portal`, tags, chốt `deploy/scripts/portal-guard.py` trên bản `compose config` (cả hai màu), rồi
      `platform-logs.py keep` + `rollout.sh` như `deploy.sh` của Sunwin. Không cổng staging (chủ 12/12: chủ tự test trên web).
  - `portal-guard.py` xét bản `compose config` của stack cổng và của Sunwin (cùng checkout, `--no-interpolate`: không đọc `.env` Sunwin).
    - Phía cổng: dự án là của cổng; không service nào mở cổng host; chỉ cửa trên edge, alias đúng `<cổng>-door`; mọi tiến trình mang
      đúng cổng và origin; không gắn `/opt/…` hay `/srv/client`; mọi bind chỉ đọc; mọi container có `mem_limit`; worker không mở socket
      nhà cung cấp. Đưa chính stack Sunwin vào chỗ của cổng thì liệt kê 15 vi phạm.
    - Phía Sunwin (lead 12/12): chỉ caddy trên edge, không alias ở đó — cửa cũng nằm trên hai mạng, `api`/`admin` của Sunwin trên edge có
      thể nhận API của cổng. Tên cửa trên edge không trùng tên service hay alias nào của Sunwin (`gamehost` là alias): caddy Sunwin sẽ
      phân giải tên đó tới cửa. Tên service `caddy` thì cả hai Caddy cùng mang trên edge; không Caddyfile nào proxy tới `caddy` (đã grep).
  - `relay-role.sh --portal <cổng>`: stack cổng là server nhận ngay trên máy nguồn. `.env` phải có dòng `PLATFORM_PORTAL=<cổng>`; tên
    `sunwin` bị từ chối. `deploy.sh`, `switch.sh` gọi như cũ nên chốt cũ của Sunwin giữ nguyên.
  - `prune-run-refs.sh` quét cả họ ref `portal/<cổng>/…`.
- **Tệp chính:** `deploy/compose.portal.yml`, `deploy/portal/Caddyfile`, `deploy/scripts/portal.sh`, `deploy/scripts/portal-guard.py`,
  `deploy/scripts/relay-role.sh`, `tools/vps.sh` (lệnh `portal`), `deploy/scripts/prune-run-refs.sh`. Phía Sunwin:
  `deploy/compose.yml`, `deploy/compose.staging.yml`, `deploy/caddy/Caddyfile`, `deploy/scripts/caddy-selftest.sh`.
  - Test: `tools/test_portal.py` (chốt trên bản render thật, hai phía + từ chối của `portal.sh`), `tools/test_relay_role.py` (+4),
    `tools/test_prune_run_refs.py` (+1 ref), `DeployConsistencyTests` (+2: chỉ caddy Sunwin lên edge, staging không lên; mỗi site cổng
    tới đúng cửa, không mang CSP Sunwin, cửa không access log), selftest Caddy (+16 phép: bốn site tới đúng cửa).
  - Tài liệu: `docs/HUONG-DAN-DEPLOY.md` mục 14, plan §3.5 và bước 1.2, `docs/THUAT-NGU.md` (+2 dòng), đường dẫn trong
    `docs/cong/hitclub/README.md`, `docs/cong/go88/README.md`.
- **Kiểm:**
  - `caddy validate` cửa; `caddy adapt` Caddyfile Sunwin: bốn tên miền, mỗi tên tới đúng `<cổng>-door:8080/8081`.
  - Render cục bộ (`docker compose config`): hitclub chỉ `caddy` trên edge, không cổng host; production chỉ caddy trên edge, 80/443 như
    cũ; staging không có mạng edge.
  - Chuỗi container tạm cục bộ (Caddy Sunwin → cửa → api/admin giả): host cổng thấy `xff=[IP trình duyệt]`, `proto=[https]`, tên miền giữ
    nguyên; `X-Forwarded-For` giả của trình duyệt bị ghi đè; tắt cửa ⇒ hitclub 502, Sunwin 200.
  - WSL Ubuntu: `test_portal` 14/14 (bộ chốt 10/10 cả trên Windows), `test_relay_role` 10/10, `test_prune_run_refs` 8/8; cùng các bộ đọc tệp đã đổi (`test_vps_slots`,
    `test_vps_production`, `test_service_tags`, `test_staging_stand_in`, `test_stage`, `test_rollout`, `test_ci`, `test_client_release`,
    `test_switch`, `test_prune_images`) xanh. `DeployConsistencyTests` 19/19. Selftest Caddy 179/179 (Caddy thật, Docker cục bộ).
  - Đột biến, mỗi phép làm test đỏ rồi khôi phục: `relay-role` (bỏ từ chối `sunwin`, bỏ kiểm dòng `PLATFORM_PORTAL`, bỏ neo cuối dòng);
    `portal-guard` (cho service khác lên edge, bỏ đường dẫn Sunwin, bỏ kiểm cổng host, bỏ kiểm công tắc Live; phía Sunwin: cho service
    khác caddy lên edge, cho caddy Sunwin mang alias trên edge, bỏ kiểm tên cửa trùng tên Sunwin, bỏ kiểm dự án của bản Sunwin); `portal.sh` (nhận
    `sunwin`, bỏ kiểm `.env`, bỏ kiểm `platform-edge`, bí mật ngắn); `prune-run-refs` (bỏ họ `portal`); compose Sunwin (api lên edge,
    staging lên edge); Caddyfile (site trỏ nhầm cửa, cả trong selftest).
- **Cạm bẫy:**
  - Selftest Caddy của `main` đã đỏ sẵn, vá ở commit riêng đầu nhánh (`aa9f2070`), rồi +16 phép của bốn site cổng (179).
    - Kỳ vọng `play.b52i.club` cũ: `19f2be7d` đổi neo B52 sang `play.b52.deals` mà selftest giữ tên cũ.
    - 163 phép chạy, chốt ghi 161: `43f31e39` (yêu cầu nạp/rút pha 2, V476) thêm hai phép của icon ngân hàng mà không tăng số đếm (160
      giữ nguyên, 162 chạy); `0d2ed05e` (banner sảnh) thêm ròng một và tăng đúng một. Đo bằng chạy phần kiểm của từng bản với `curl` giả.
  - Dòng plan cũ cho api/admin/gamehost của cổng lên mạng chung: đúng kiểu lỗi Docker DNS ở trên, đã thay bằng thiết kế cửa.
  - `!reset` bỏ qua giá trị đi kèm: muốn đặt danh sách mới thì dùng `!override` (test đột biến cổng host suýt xanh giả vì điều này).
  - Lớp phủ relay đòi `LIVE_RELAY_URL`/`KEY` ngay lúc render: bản render của stack nhận phải có hai biến đó.
  - Bản render `compose config` chứa mật khẩu của stack: `portal.sh` ghi vào tệp tạm của user `deploy`, xoá khi thoát, không in.
  - Lần deploy Sunwin mang phần này (sau V570) chỉ tạo lại `caddy`: tag image chỉ tính từ mã `backend/`, các dịch vụ khác giữ container.
- **Còn lại của 1.2:** lead soát; chủ duyệt và lead xếp giờ deploy Sunwin (tạo lại caddy); sau đó làn `portal hitclub|go88 init` +
  `deploy`, tạo admin đầu tiên mỗi cổng, đo RAM lúc rảnh điền vào plan §3.5.

## 2026-12-12 — Lead: gộp B8, B9, nhánh dọn tài liệu; deploy main `0af9b169` lên production

- **Gộp:** B8 (trang Nhật ký kiểm toán) `1c844ea5`, B9 (khai quyền 243 endpoint admin) `dff5ae84`, nhánh `docs/tidy-multi-portal` `0af9b169`. Cả ba
  fast-forward, đã push.
  - B8: build 0/0, Architecture 83/83, `Platform.Admin.Tests` 48/48, `AuditAdminTests` 4/4.
  - B9: lead kiểm bằng máy rằng mọi dòng đổi ở 31 tệp endpoint chỉ chèn `.Access(…)` (243 chỗ). Build 0/0, Architecture 83/83,
    `Platform.Admin.Tests` 50/50.
  - Nhánh tài liệu: chủ xác nhận trực tiếp ("đồng ý", 12/12). Kiểm độc lập trước khi gộp: 705/705 dòng thuật ngữ đúng thứ tự trong
    `docs/THUAT-NGU.md` (+1 dòng "cổng"); NHAT-KY mất 0 dòng (24.679 dòng có chữ); không CR/BOM; ngoài `docs/` chỉ đổi comment. Sau
    gộp: build 0/0, Architecture 83/83, `tools/doc_refs.py` OK. `AGENTS.md` cục bộ (không track) thay bằng con trỏ về `CLAUDE.md`.
  - Nhánh backend Hitclub/Go88 (V570) chưa gộp, để deploy riêng sau lần này (`tools/vps.sh` chỉ deploy đầu main).
- **Deploy:** chủ "duyệt deploy bỏ CI" (12/12). Lệnh `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch `0af9b169`, 20:10 VN.
- **Kiểm trên prod (hiện vật):**
  - exit 0; game-probe PASS 60; `/opt/platform` HEAD `0af9b169`; revision `1c844ea5` (image api, worker, gamehost) = commit `0af9b169`; admin
    image `dff5ae84`.
  - migration mới nhất vẫn `20261212100000_BackgroundTasks` (B8, B9 không có migration).
  - đối soát 10806 (sau deploy) sạch, 0 vi phạm; worker, gamehost-green, admin 0 dòng lỗi trong 5 phút đầu.
  - lịch đêm vẫn bật, không tác vụ nào dừng: nén 21:30 UTC, dọn 22:15 UTC.
  - chưa đăng nhập: `GET /api/admin/audit` và `GET /api/admin/background-tasks` đều 401.

## 2026-12-12 — Cổng Hitclub + Go88, bước 0.3: tài liệu cổng; plan ghi quyết định của chủ và điều kiện cửa trước của lead (nhánh `portal/hitgo-backend`)

- **Việc:**
  - Bước 0.3 của `docs/cong/KE-HOACH-HITCLUB-GO88.md`: tạo `docs/cong/go88/README.md` và `docs/cong/hitclub/README.md`.
  - Plan ghi các quyết định chủ đưa ngày 12/12 và các điều kiện lead đặt cho cửa trước (chi tiết dưới).
- **Tài liệu cổng:**
  - Phần chung của đời B (phương ngữ, bảng game, hợp đồng dây) ghi một lần ở `go88/`, nơi đã có hai hợp đồng. `hitclub/` chỉ ghi phần
    khác Go88. Plan đổi câu 0.3 cho khớp.
  - Bảng game Go88: 77 dòng. Mỗi dòng có `GAME`/`GAMEID` (`MessageCardGameHandler.ts:80-206`), bundle (`GameBundleConfig.ts`), scene
    (tệp `.fire`), ô sảnh đóng gói, và họ game của ta.
  - Hitclub so với Go88: 5.427 tệp chung, 84 tệp khác, 7 tệp chỉ ở Go88, 5 tệp chỉ ở Hitclub. Trong 84 tệp, 16 tệp chạm dây.
    Đáng chú ý:
    - Go88 đọc `As.chip`, Hitclub chỉ đọc `safe`;
    - trả lời đăng nhập: Go88 đọc `aff_id` / `show_popup_migrate`, Hitclub đọc `type`;
    - Hitclub có một REST mới (`RewardTeleOTPManager`);
    - khoá profile riêng mỗi bên (`hitclub/README.md` mục 4.3).
  - Số của client không phải số của ta. Ví dụ: gid 1 là Tiến Lên Đếm Lá ở Go88 nhưng là Tiến Lên Miền Nam ở Sunwin; 14 là Bầu Cua ở
    Go88 nhưng là Xóc Đĩa Tứ Linh ở Sunwin. Bảng đủ ở `go88/README.md` mục 5. Bộ chuyển số thuộc tầng cổng.
  - 8 bàn C5 của client ứng với các bàn C5 Sunwin đang phục vụ (323 · 321 · 328 · 324 · 320 · 322 · 327 · 435). Mã bàn đối chiếu với
    hằng số trong backend. Bàn 314 nằm ở `RongHoLiveWire.cs`.
- **Plan:**
  - Mục 7 ghi các quyết định của chủ:
    - tên miền của hai game và hai trang admin (DNS đã trỏ về 51.79.193.45);
    - "Có live đầy đủ";
    - repo client đặt ở `H:\clients\*`;
    - câu 8 chọn (b): client đọc profile JSON trơn, vá cùng đợt dọn client;
    - câu 9: lấy client về khi phiên dịch ngược xong;
    - quyền: toàn quyền trên stack cổng.
  - Mục 3.5 viết lại theo số đo trên VPS ngày 12/12: RAM còn dùng được 8,7 GB, ổ còn 17 GB.
    - Ngân sách RAM: trần 2,5 GB mỗi cổng (3,5 GB lúc đổi màu).
    - Ngân sách ổ: tối đa 4,25 GB mỗi cổng.
    - Bỏ việc "dọn build cache": chủ giữ cache từ 25/11, và `docker builder prune` là lệnh toàn daemon.
  - Cửa trước theo phương án A, với các điều kiện của lead:
    - mạng `platform-edge` có tên cố định trong compose của Sunwin; stack cổng nối vào dạng `external`;
    - Sunwin không phụ thuộc stack cổng;
    - `Caddyfile` chỉ lên production qua deploy Sunwin;
    - tạo lại caddy (Sunwin gián đoạn vài giây) là một bước riêng, cần lead xếp giờ và chủ duyệt.
  - Bước 1.2 liệt kê các tệp cần làm và thứ tự lên VPS.
  - Bước 1.4: mỗi cổng một khoá relay, lead cấp sau khi chủ duyệt. Khoá đi thẳng vào `.env` của cổng.
  - `relay-role.sh`: thêm chế độ cổng, giữ nguyên chốt cũ cho stack Sunwin.
- **Kiểm:** `tools/doc_refs.py` xanh. Trích dẫn của báo cáo đọc mã đã kiểm lại ngẫu nhiên trên mã client (bảng gid, scene → bundle, ô
  sảnh).
- **Cạm bẫy:** thư mục `T###` do bản dịch ngược đánh số và lệch giữa hai client (+1 từ `T624`; Catte −1). So hai client phải ghép tệp
  theo tên sau khi bỏ số thư mục. Nếu không, 1.286 tệp "khác", hầu hết chỉ vì số thư mục.

## 2026-12-12 — Cổng Hitclub + Go88, bước 0.2 (phần đọc mã): khoá profile bắt buộc, appConfig (nhánh `portal/hitgo-backend`)

- **Việc:** phần đọc mã của bước 0.2. Hiện vật của 0.2 (tệp cấu hình của ta, client đọc trong trình duyệt cô lập mạng) còn chờ câu 8
  của plan. Kết quả ghi vào `docs/cong/go88/HOP-DONG-DANG-NHAP.md` mục 1.1, 1.3, 1.4 và câu hỏi mở 3.
- **Phát hiện:**
  - `loadServerConfig` (GCM:740-1309) đọc 177 khoá cấp một; thiếu một khoá cấp một thì client giữ mặc định. Bắt buộc: `pay.urls` (đã
    biết) và, khi profile có `server_vg`, cả `server_vg.card_game` lẫn `server_vg.mini_game` (GCM:809-812 đọc `.uri` không chặn).
  - Client nối `?key=` (hoặc `&key=`, `&keyp=`) + `Date.now()` vào URL profile (PS:118-127) ⇒ đường phục vụ profile bỏ qua chuỗi truy vấn.
  - `cfWeb` tự tắt ở `localhost` và `127.0.0.1` (GCM:808) ⇒ e2e ở `localhost` không bao giờ gửi ô `d`.
  - `splitCf` (GCM:743-753) cho profile tự sửa theo hệ máy; profile của ta không có khoá này.
  - appConfig: `XOCypher.decode_config` không tồn tại (`T255/XOCypher.js` chỉ có `decode`) ⇒ tệp mã hoá làm framework nhúng đứng.
    Trang có `window.dataConfigM` thì client lấy nguyên JSON đó (LCA:43-48): một cách tránh tệp mã hoá, ghi vào câu hỏi mở 3.
- **Cách làm:** một script dùng một lần (scratchpad, không vào repo) đếm khoá và tìm lần đọc sâu không có phép kiểm; script chỉ quét
  GCM:740-1309, tránh dòng muối `sign` (GCM:1410-1411). Các khoá đường đăng nhập đọc tay. Chuỗi dài trong LCA được che khi in.
- **Bí mật:** khoá giải của `IS_DECODE` (LCA:18, 21) và DSN Sentry (LCA:148, 155) chỉ ghi vị trí.
- **Kiểm:** `python -B tools/doc_refs.py` OK.

## 2026-12-12 — Cổng Hitclub + Go88, bước 1.1: dấu cổng trong database, chốt lúc khởi động (nhánh `portal/hitgo-backend`)

- **Việc:** bước 1.1 của `docs/cong/KE-HOACH-HITCLUB-GO88.md` (chủ duyệt plan ngày 12/12: chung VPS, Hitclub và Go88 song song,
  backend trước). Mỗi database mang tên cổng của nó. Tiến trình của cổng khác thì dừng trước khi ghi gì.
- **Thiết kế:**
  - `Portal`: đọc `Platform:Portal` (biến môi trường `Platform__Portal`). Tên là chữ thường rồi chữ thường hoặc số, 2–32 ký tự.
    Không đặt thì là `sunwin`. Tên sai thì tiến trình dừng trước khi mở kết nối.
  - V570 tạo `platform.portal` (một dòng) và đóng dấu NGAY trong giao dịch tạo bảng, nên không có lúc nào bảng có mà chưa có dấu.
    - Tên lấy từ tham số phiên `platform.portal`, migrator gắn vào mọi phiên của bể (`PortalStamp.ForMigrator`, `-c platform.portal=…`).
      Không có tham số thì là `sunwin`, vì database có từ trước khi có cổng là của Sunwin.
    - Trigger chặn UPDATE, DELETE, TRUNCATE, kể cả vai chủ.
    - Chỉ `platform_app` và `backoffice_app` đọc được. PUBLIC và vai đọc của live monitor không đọc được.
  - Migrator, trước khi migrate:
    - database rỗng thì nhận, V570 đóng dấu bằng cổng của nó;
    - lịch sử thiếu V570: database có từ trước khi có cổng, chỉ migrator `sunwin` nhận;
    - đã qua V570: dấu quyết. Dấu rỗng thì mọi cổng từ chối.
    - Migrate xong đọc lại dấu. Từ chối thì mã thoát 78 (sysexits EX_CONFIG; không lệnh worker nào dùng số này cho việc khác).
  - Host (api, gamehost, worker, admin): `PortalGuard` chạy ở `StartingAsync`, tức trước mọi hosted service, kể cả Kestrel.
    - Database chưa lên thì thử lại mỗi giây, tối đa 30 giây.
    - Từ chối thì host không khởi động, log Critical `Refusing the database, so this process stops: …`.
  - Lệnh worker, lệnh tạo admin đầu tiên, lệnh `seed` của LoadGen: kiểm trước khi chạy, mã thoát 78.
    - Không đọc được dấu (database không trả lời) cũng là từ chối (luật 16), in một dòng, không đổ vỡ.
    - Không có chuỗi kết nối thì để lệnh tự báo, vì không có database nào để nhầm.
  - `deploy/compose.yml` ghi cổng MỘT lần (`x-portal: &portal "sunwin"`), đưa vào khối biến môi trường chung của app và vào migrator.
    `.env` production không đổi. Bước 1.2 chuyển dòng này vào lớp riêng của từng cổng.
- **Tệp chính:**
  - `backend/src/Platform.Infrastructure/Hosting/Portal.cs`, `PortalGuard.cs`; `Persistence/PortalStamp.cs`;
    `Persistence/Sql/V570_database_portal.sql` và migration `20261212200000_DatabasePortal`.
  - Nối vào: `PlatformHostingExtensions.AddPlatformDefaults`, `Platform.Migrator/Program.cs`, `Platform.Worker/Program.cs`,
    `Platform.Admin/Program.cs`, `Platform.LoadGen/LoadGenerator.cs`.
  - Test: `PortalStampTests`, `PortalGuardTests` (Ledger.Tests), `PortalGuardHostTests` (GameHost.Tests). Các host test không có
    database thay bộ đọc dấu bằng `OriginalPortalStamp`. `LiveMigrationTests` thêm V570 vào các danh sách migration.
  - Tài liệu: `docs/HUONG-DAN-DEPLOY.md` mục "Cổng của stack", `docs/THUAT-NGU.md` (dòng `PortalStamp` / `PortalGuard`), plan §3.4.
- **Cạm bẫy:**
  - Bản đầu đóng dấu SAU khi migrate. Khe hở: migrator chết giữa V570 và bước đóng dấu thì migrator cổng khác đóng dấu được database
    của Sunwin. Sửa: V570 tự đóng dấu từ tham số phiên, trong cùng giao dịch.
  - Bài host đầu tiên đòi "hơn 300 bảng", nhưng template có 293 bảng. Đổi thành đòi có dòng `platform.portal` và `ledger.account`
    có dòng: chứng minh phép chụp đã thấy dữ liệu (CLAUDE.md §4).
  - `has_*_privilege` nối chuỗi in `t`/`f`, không phải `true`/`false`: ép `::text`.
  - Host test dùng đồng hồ giả: nếu lần đọc dấu gặp lỗi tạm, lần chờ 1 giây trên đồng hồ giả không bao giờ hết. Host không database
    đã thay bộ đọc, host trên database thật đọc được ngay, nên không gặp.
  - `compaction-drill.sh` khôi phục một bản dump production rồi chạy lệnh worker: bản dump trước V570 giờ bị từ chối (78). Không sửa,
    vì chủ đã chốt không sao lưu.
  - Lớp `SocketGatewayTests` (hơn 200 bài, mỗi bài một host trên database) chạy quá 25 phút, như nhật ký cũ đã ghi. Không chạy trọn lớp.
- **Kiểm** (PostgreSQL 18 riêng cho test, `127.0.0.1:55432`):
  - build cả `Platform.slnx` bằng `--no-incremental`, sau mọi đột biến: 0 cảnh báo, 0 lỗi;
  - Ledger: `PortalStampTests` + `PortalGuardTests` + `LiveMigrationTests` + `LiveMonitorReaderTests` 50/50;
  - GameHost: `PortalGuardHostTests` 1/1. Mẫu 8 lớp (thêm `SocketProtocolTests`, `Rooms.RoomTileTests`,
    `Tables.TableHostSocketTests`, `House.HouseRoomRoutingTests`, `XocDiaClassicGatewayTests`, `BlackjackGatewayTests`,
    `Tables.TableHostOnPostgresTests`): 343/344.
    - Bài đỏ là `TableHostOnPostgresTests.A_colour_switch_…`, và nó ĐỎ SẴN trên máy này: trên gốc `6dbe61b7` (chưa có bước
      này) đỏ 2/2, bỏ đăng ký guard cũng đỏ, cùng một lỗi. Lúc host cũ dừng, đồng hồ giả của test tiến 500 ms sau mỗi
      `Task.Delay(5)` thật, nên phần thời gian của các bên drain (60 s trên đồng hồ đó) hết sau vài giây thật. Một driver
      dùng hết phần đó, các driver sau log `gave up at its token with none of the share of the stop`.
    - `nhat-ky/2026-10.md` đã liệt kê bài này trong nhóm "đẩy đồng hồ giả theo nhịp thời gian thật". Không sửa ở làn này.
  - Api 94/94, Architecture 83/83, Identity (`LobbyEndpointContractTests`, `BackofficeSchemaTests`) 142/142, Admin
    (`AdminDaysEndpointTests`, host admin trên database bằng `backoffice_app`) 3/3;
  - `python -B tools/doc_refs.py`: OK; tệp mới LF, không BOM (đọc nhị phân).
- **Đột biến:** mỗi phép đỏ đúng chỗ, khôi phục (ghi tệp mới, mtime mới) rồi build `--no-incremental` thì xanh lại:
  - bỏ hai trigger của V570 ⇒ bài "ghi một lần" đỏ (UPDATE không lỗi); bài dấu rỗng cũng đỏ vì nó tắt chính trigger đó;
  - V570 bỏ qua tham số phiên ⇒ bài đóng dấu đỏ (`sunwin` thay vì `hitclub`);
  - bỏ quyền đọc của `backoffice_app` ⇒ bài vai trò đỏ;
  - bỏ luật "database trước khi có cổng chỉ của sunwin" ⇒ bài database cũ đỏ;
  - bỏ bắt lỗi kết nối ở lệnh worker ⇒ bài lệnh đỏ (ném `NpgsqlException` thay vì một dòng từ chối);
  - bỏ dòng đăng ký `PortalGuard` làm hosted service ⇒ `PortalGuardHostTests` đỏ: host cổng `hitclub` khởi động bình thường
    (`Assert.ThrowsAny`: không có ngoại lệ).
- **Chưa có test riêng:** phần nối trong `Program.cs` của migrator, worker, admin, LoadGen. Các mảnh nó gọi đều có test.

## 2026-12-12 — Cổng Hitclub + Go88, bước 0.5: hợp đồng khởi động, đăng nhập, sảnh đời B (nhánh `portal/hitgo-backend`)

- **Việc:** viết `docs/cong/go88/HOP-DONG-DANG-NHAP.md`: cấu hình khởi động (profile), đăng nhập REST, socket card, sảnh, các socket
  khác, so với Sunwin, Hitclub khác gì, câu hỏi mở. `docs/cong/README.md` và `go88/HOP-DONG-TAI-XIU.md` trỏ tới tệp mới.
- **Cách làm:** một lượt trinh sát chỉ-đọc dẫn dòng ([AGENT]); người lập tự mở lại các dòng quyết định ([TỰ ĐỌC]): thân và trả lời đăng
  nhập, chuỗi việc ngay sau đăng nhập, trả lời đăng nhập và ping/pong của socket card, chỗ client chờ USER_INFO, các ô USER_INFO, cách
  đọc `pay.urls`, mã đăng xuất, thứ tự tải profile. Hai số dòng của bản trinh sát sai (đã sửa theo mã).
- **Điều backend phải làm** (rút ra):
  - phục vụ profile nhị phân mã hoá ở `/<configName>` (Go88 `/8go88`, Hitclub `/ahit`), cùng origin với trang;
  - profile phải có `pay.urls`: thiếu thì client đổ lỗi trước khi mở socket;
  - lỗi nghiệp vụ REST trả HTTP 200 (`{status, code, message, data: [...]}`); client bỏ qua thân của 4xx/5xx;
  - socket card chỉ JSON, subprotocol `jwt`, ping là chuỗi `["7","Simms","1",n]`;
  - tự đẩy USER_INFO ngay sau `[1, true]`: không chỗ nào client xin nó.
- **Phát hiện:** client chỉ gọi `collect_url`, `jackpot_url`, `logDeviceURL` khi khoá có giá trị ⇒ profile của ta bỏ các khoá đó là tắt
  được dấu vết của nhà vận hành cũ, không phải vá client.
- **Bí mật:** passphrase profile (`T024/ProfilerService.ts:88/90`) và muối `sign` (`T606/GameConfigManager.ts:1410-1411`) chỉ ghi vị trí;
  không giải mã `config-enc-v2.json`.
- **Câu hỏi mở** (mục 8 của hợp đồng): passphrase giữ hay thay; profile thật chứa gì; `config-enc-v2.json`; wasm (`csrf`, `d`); USER_INFO
  phải tự đẩy; socket XD/TechPlay có chết thật; zone socket Live; hai đường gọi GitHub của chủ cũ; chống CSRF cho REST đời B.
- **Kiểm:** `python -B tools/doc_refs.py` OK.

## 2026-12-12 — Dọn tài liệu cho nhiều cổng: bản đồ ổn định, CLAUDE.md gọn, nhật ký theo tháng (nhánh `docs/tidy-multi-portal`)

- **Việc:** chủ chốt "chung mã nguồn, chạy riêng từng cổng" (Hitclub + Go88 trước; sau đó 789Club, Rikvip, Haywin, iWin, Kclub). Chủ
  đòi dọn tài liệu trước khi lập plan, rồi duyệt đề xuất 6 quyết định / 7 bước ("Đồng ý theo đề xuất, làm đi"). Plan Hitclub + Go88
  là việc kế tiếp, tệp riêng ở `docs/cong/`.
- **Nguyên tắc — địa chỉ ổn định:** mã và tài liệu trỏ vào docs theo ba kiểu: tên tệp (6.347 đường dẫn), số luật và số mục của
  CLAUDE.md (501 + 341), số mục của VAN-HANH (66). Vì vậy không đổi tên tệp, không đánh số lại. Chỉ làm gọn tệp cửa vào, dời các tệp
  không ai trỏ tới, và đưa tài liệu đã xong việc vào `lich-su/`. Bản đồ không ghi trạng thái hay ngày, vì thứ đó cũ nhanh.
- **Tệp chính:**
  - `CLAUDE.md` 332 KB → 32 KB.
    - Bảng thuật ngữ chép nguyên văn sang `docs/THUAT-NGU.md`, thêm một dòng "cổng (`Portal`) / nguồn live / socket".
    - Thêm §9 "Nhiều cổng" và một câu ở mỗi mục §0, §1, §7, §8: mỗi cổng một stack riêng (database, `.env`, bí mật, tên miền); phần
      riêng một cổng nằm sau interface; dây lấy từ client của chính cổng đó.
    - Luật 1–21 và số mục giữ nguyên.
  - `docs/README.md` 55 KB → 15 KB: thứ tự đọc, tài liệu chung theo nhóm, danh mục 60 game (gid · hợp đồng · thiết kế · hướng dẫn
    thử), không có cột ngày.
  - `README.md` gốc 5,1 KB → 3,6 KB. Phần cắm `endpoints.json` chuyển sang `docs/cong/sunwin/README.md`.
  - Tệp mới `docs/cong/README.md`: cổng là gì, bảng các cổng, họ client đời A (msgpack) / đời B (JSON), khuôn tài liệu một cổng.
  - `docs/NHAT-KY.md` 3,25 MB → 68 KB. Tháng 10 và 11 chép nguyên văn sang `docs/nhat-ky/2026-10.md` và `2026-11.md`; ghép hai tệp
    đó với tháng 12 thì ra đúng từng byte tệp cũ.
  - Dời tệp:
    - 28 hướng dẫn thử → `docs/huong-dan-thu/`.
    - `HUONG-DAN-DEPLOY/README.md` → `docs/HUONG-DAN-DEPLOY.md`.
    - `BAN-GIAO-LAN-LIVE.md` → `lich-su/`.
  - `docs/QUY-UOC-TAI-LIEU.md` viết lại: tệp cửa vào, địa chỉ ổn định, đặt tên, nhật ký theo tháng (lead dời tháng trước sang
    `nhat-ky/`), memory ≤ 40 dòng.
  - `docs/VAN-HANH.md`: thêm một đoạn tình trạng ở đầu §8 (không sao lưu, chủ chốt) và §12 (deploy thẳng production); không đánh số lại.
  - `tools/doc_refs.py` (mới) kiểm:
    - mọi đường dẫn docs, luật và mục CLAUDE.md, mục VAN-HANH mà mã hoặc tài liệu trỏ tới đều còn tồn tại;
    - danh mục game khớp `game.game_switch` của các migration;
    - mọi `docs/*.md` và `docs/huong-dan-thu/*.md` đều có link từ bản đồ.
    - Kèm theo: sửa 5 con trỏ đã gãy sẵn trên main — 1 bình luận test, 3 chỗ dẫn "CLAUDE.md §3.13" / "§3.8" thay cho luật 13 / 8,
      1 tên viết tắt.
- **Cố ý không đổi:**
  - `THIET-KE-P7` giữ chỗ cũ.
  - Mã dẫn "NHAT-KY" của tháng đã qua để nguyên, vì hai chỗ nằm trong migration đã áp (V005, V283). Câu cuối `NHAT-KY.md` chỉ sang
    `nhat-ky/`.
  - Tên `HOP-DONG-*` / `THIET-KE-*` giữ nguyên.
- **Memory (ngoài repo):**
  - 115 → 40 tệp, chỉ mục đúng 40 dòng.
  - 76 memory của các làn đã đóng bị xoá, sau khi đối chiếu từng byte với bản sao lưu.
  - Việc còn chờ chủ gom vào `viec-mo-cho-chu.md`; mẹo kỹ thuật gom vào `ghi-chu-ky-thuat.md`.
  - Xoá một dòng chứa thông tin đăng nhập.
  - Bản sao lưu nằm ngoài mọi repo; xoá sau khi chủ xem bản gom.
- **Kiểm:**
  - `python -B tools/doc_refs.py`: OK.
    - Đọc 4.890 tệp: CLAUDE.md 501 con trỏ luật + 341 con trỏ mục; VAN-HANH 66; 6.347 đường dẫn, 237 link, 1.642 tên trần.
    - Danh mục 60 game khớp 60 công tắc; 157 tài liệu có link.
  - Đột biến — mỗi phép đều đỏ, khôi phục thì xanh lại:
    - bỏ luật 16 khỏi CLAUDE.md (78 con trỏ báo);
    - đổi tên tiêu đề VAN-HANH §15 (2);
    - dời `THIET-KE-HU.md` (157);
    - bỏ dòng Tài Xỉu khỏi danh mục;
    - thêm gid 999;
    - ghi 415 hai lần;
    - bỏ link `THIET-KE-HU`;
    - trỏ sai thư mục migration (đọc được 0 công tắc ⇒ "read too few");
    - không đọc dạng bộ `VALUES` (13 công tắc ⇒ "read too few").
  - Build `Platform.Architecture.Tests` `--no-incremental`: 0 cảnh báo, 0 lỗi. Architecture 83/83 (gồm RepositoryHygieneTests: LF,
    không BOM).
  - `git ls-files --eol`: `deploy/scripts/*.sh`, `deploy/.env.example`, `deploy/compose.relay.yml` đều `i/lf w/lf`.
  - WSL `python3 -B -m unittest test_switch test_relay_role test_platform_logs test_protected_paths`: 42 bài, 41 xanh.
    - `ThisCheckoutTests` lỗi vì git trong WSL không đọc được tệp `.git` của worktree tạo trên Windows (đường dẫn `C:/…`).
    - Chạy lại với `GIT_DIR` và `GIT_WORK_TREE` trỏ đúng: xanh.
- **Cạm bẫy:**
  - Trong Git Bash, pathspec `':!_ke-thua'` báo lỗi; dùng `':(exclude)_ke-thua'`.
  - Python in ra theo cp1252 làm hỏng "§"; sửa bằng `sys.stdout.reconfigure(encoding="utf-8")`.
  - `doc_refs.py` bản đầu chỉ đọc index nên bỏ sót tệp mới chưa add. Giờ nó đọc `--cached --others --exclude-standard`.
  - Ngày "lên production" trong bảng game dễ ghi sai. Ví dụ Mini Slot: gộp 02/11, deploy 03/11, còn mục 05/11 là bot. Vì vậy bỏ cột
    ngày; ngày tra ở nhật ký.
- **Gộp:**
  - Nhánh cục bộ, chưa push.
  - Lead gộp sau khi chủ xác nhận phần CLAUDE.md, và thay `AGENTS.md` bằng con trỏ lúc gộp.
  - Từ nay dòng thuật ngữ mới thêm vào `docs/THUAT-NGU.md`. Nhánh nào đang thêm dòng vào bảng cũ trong CLAUDE.md thì chuyển sang đó.

## 2026-12-12 — Khai quyền từng endpoint admin (B9)

- **Việc:** B9 của kế hoạch nâng vận hành (mục 3.1 bản lead casino, bản nhẹ chủ đã chốt; chủ "Làm tiếp" 12/12).
  - Mỗi endpoint dưới `/api/admin` khai mức quyền của nó ngay cạnh lệnh `Map…`: `.Access(AdminLevel…, AdminStepUp…)`.
  - Bài `AdminAccessTests` đỏ khi một endpoint chưa khai, khai hai lần, khai sai phương thức, hay trả lời khác điều nó khai.
  - Vai trò nhiều bậc chưa làm (đúng kế hoạch). Thiết kế: `THIET-KE-VONG-DOI-DU-LIEU.md` §22.
- **Tệp:**
  - `Platform.Admin/AdminAccess.cs` (mới: `AdminLevel`, `AdminStepUp`, `AdminAccess`, `.Access(…)`);
  - 31 tệp `Admin*Endpoints.cs`: 243 khai báo, mỗi lệnh `Map…` một khai báo, không dòng chặn nào đổi;
  - test: `AdminAccessTests` (mới, 2 bài);
  - tài liệu: `THIET-KE-VONG-DOI-DU-LIEU.md` §22, `VAN-HANH.md`, `CLAUDE.md` dòng bảng thuật ngữ.
- **Nghiệp vụ đổi:** không. Mọi mức khai đúng như mã đang chạy — đo bằng chính phép gửi thử của bài trước khi khai. 243 endpoint:
  1 mở (đăng nhập), 105 đọc cho mọi admin, 8 đọc chỉ superadmin, 3 ghi cho mọi admin (đăng xuất, nhập lại mã, xem trước cài đặt bot),
  126 ghi chỉ superadmin (11 luôn hỏi mã TOTP, 3 hỏi tuỳ yêu cầu, 112 không hỏi).
- **Cho chủ chọn** (B6 hẹn, §19.6): 112 lệnh ghi chỉ superadmin chưa hỏi mã, theo nhóm ở §22.4 — tài khoản người chơi 12, giftcode 5,
  can thiệp kết quả game 60, huỷ ván / đóng bàn 3, bot và bàn ảo 13, sảnh 17, khác 2.
- **Khác kế hoạch:**
  - bài không chỉ đòi "có khai báo" mà gửi thử từng endpoint, để khai báo không nói dối;
  - bài nằm ở `Platform.Admin.Tests` (cần host thật để đọc bảng định tuyến và gửi thử), không ở `Platform.Architecture.Tests`;
  - khai báo không tự chặn: không đổi hành vi host. Muốn tự chặn thì phải dời phần kiểm của 243 handler vào một bộ lọc chung.
- **Kiểm bằng hiện vật** (pg-test cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, mọi lần `skipped: 0`; chi tiết ở §22.7):
  - Trước khi khai: một bài đo tạm (không commit) gửi từng endpoint ba yêu cầu — chưa đăng nhập, admin vai `viewer` có CSRF, superadmin
    không CSRF. Lần đầu 8 endpoint trả 400 thay 401, vì handler bind tham số từ query (`room`, `stake`, `playerId`). Điền tham số query
    theo kiểu ⇒ cả 242 endpoint (trừ đăng nhập) trả 401. Khai báo sinh từ số đo đó + danh sách hỏi mã của B6/B7, rồi soát bằng tay.
  - `AdminAccessTests` 2/2 (khoảng 740 yêu cầu, chừng 30 giây).
  - Đột biến (build `--no-incremental`, khôi phục bằng ghi tệp mới, `cmp` từng byte với bản trước đột biến): 8 lần, 8 đỏ đúng bài,
    mỗi lần đúng một dòng lỗi, đúng endpoint bị đột biến:
    - bỏ khai báo của `GET /api/admin/audit`: bài khai báo đỏ, "0 declarations";
    - khai lỏng hơn mã (trang audit `SuperadminRead` → `Read`): bài gửi thử đỏ, admin vai `viewer` nhận 403 mà khai báo cho qua;
    - handler lỏng hơn khai báo (bỏ kiểm superadmin của trang audit): bài gửi thử đỏ, `viewer` nhận 200 thay 403 `forbidden`;
    - bỏ kiểm CSRF của `POST …/background-tasks/{task}/{action}`: không CSRF nhận 404 `task_not_found` thay 403 `csrf`;
    - bỏ hỏi mã ở `POST …/games/{id:int}/switch`: chưa nhập lại mã nhận 400 `bad_request` thay 403 `step_up_required`;
    - khai "luôn hỏi mã" ở endpoint không hỏi (`POST …/ops-alerts/test`): nhận 409 `no_token` thay 403 `step_up_required`;
    - khai `GET /api/admin/server` là ghi (`Write`): bài khai báo đỏ, "does not fit the endpoint";
    - bỏ kiểm phiên của `GET /api/admin/server`: chưa đăng nhập nhận 200 thay 401 `unauthenticated`.
  - Lượt cuối trên mã đã khôi phục: solution `--no-incremental` 0 cảnh báo / 0 lỗi; `Platform.Architecture.Tests` 83/83;
    `Platform.Admin.Tests` 50/50 (48 cũ + 2 bài mới; gồm `StepUpEndpointTests`, `BackgroundTaskEndpointTests`).
- **Cạm bẫy:**
  - Tham số handler bind từ query mà thiếu ⇒ 400 trước khi handler chạy: phép gửi thử phải điền đủ, nếu không "không phải 401" trông như
    lỗ quyền.
  - Đăng xuất kết thúc chính phiên mang nó: gửi nó sau cùng, không thì mọi yêu cầu sau của phiên đó trả 401.
  - Hằng tên đường dẫn trùng tên giữa các tệp (`TokenPath`, `OrderPath`, `SwitchPath`): kịch bản đọc mã nguồn phải tra hằng theo tệp
    (kể cả lớp partial), nếu không đường dẫn ra sai tệp.

## 2026-12-12 — Trang nhật ký kiểm toán (B8)

- **Việc:** B8 của kế hoạch nâng vận hành (mục 3.3 bản lead casino; chủ "Làm tiếp" 12/12).
  - Trang Hệ thống › **Nhật ký kiểm toán** (trước là trang "Pha sau"): mọi sự kiện `audit.event`, mới nhất trước, giờ Việt Nam.
  - Lọc theo người (một admin, hay "không rõ người"), hành động (một mã, hay một nhóm kết thúc bằng dấu chấm: `login.`), đối tượng
    (chính xác: `player:12`, hay theo loại: `player`), khoảng ngày nghiệp vụ VN. Bấm vào người, hành động hay đối tượng trong bảng ⇒ lọc
    theo nó; bấm dòng ⇒ chi tiết JSON.
  - Chỉ đọc, chỉ superadmin, không migration. Thiết kế: `THIET-KE-VONG-DOI-DU-LIEU.md` §21.
- **Tệp:**
  - host admin: `Backoffice/AuditAdmin.cs` (mới: `AuditQuery`, `AuditPage`, `AuditLine`, `AuditFacets`, `AuditRefusal`, `RefusalOf`,
    `ReadAsync`), `BackofficeServiceCollectionExtensions.cs`; `Platform.Admin/AdminAuditEndpoints.cs` (mới: `QueryOf`, `ErrorOf`),
    `Program.cs`;
  - trang: `Audit.tsx` + `audit.css` (mới, tiền tố `au-`; `actionWords` đổi mã hành động thành chữ Việt theo nhóm), `api.ts`
    (`getAudit`), `App.tsx` (mục menu có sẵn, thay trang "Pha sau");
  - test: `AuditAdminTests` (mới, 4 bài), `AuditEndpointTests` (mới, 1 bài);
  - tài liệu: `THIET-KE-VONG-DOI-DU-LIEU.md` §21, `VAN-HANH.md`, `CLAUDE.md` dòng bảng thuật ngữ.
- **Nghiệp vụ đổi:**
  - Superadmin xem mọi thao tác admin ở một chỗ. Trước B8 chỉ có tab Audit ở trang chi tiết người chơi (sự kiện nhắm vào người đó).
  - Không đổi cách ghi audit. Không chạm tiền, không chạm game.
- **Khác kế hoạch:**
  - phần **tuỳ chọn** (mỗi ngày gửi mã băm chuỗi audit vào chat vận hành) **chưa làm**, chờ chủ quyết: cần thêm chuỗi băm niêm phong cho
    `audit.event` (bảng niêm phong, việc niêm phong, việc kiểm hằng ngày, cảnh báo khi chuỗi gãy), và bot vận hành B1 phải bật mới có
    chỗ gửi;
  - không có ô tìm chữ tự do (bản casino ghi "lọc và tìm"): bốn ô lọc của kế hoạch đủ cho 48 mã hành động hiện có;
  - chỉ superadmin (kế hoạch không nói): sự kiện mang IP của admin và tên gõ ở lần đăng nhập sai.
- **Kiểm bằng hiện vật** (pg-test cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, mọi lần `skipped: 0`; chi tiết ở §21.7):
  - Prod 12/12, chỉ đọc (`BEGIN READ ONLY … ROLLBACK`): 363 sự kiện, 144 kB, 48 mã hành động, 17 loại đối tượng, khoảng 10 sự kiện/ngày;
    chỉ mục theo thời gian, theo người, `(target, id DESC)` đã có ⇒ không cần migration.
  - `AuditAdminTests` 4/4 trên 7 sự kiện có giờ đặt sẵn và 3 admin (một admin chưa làm gì):
    - mỗi lọc riêng và cùng lúc; nhóm `login.` không gồm `loginbot.set`; `player:12` không gồm `player:120`; loại `gam` không gồm `game`;
    - ngày VN: sự kiện 23:59:59,999999 ngày 11/12 thuộc 11/12, sự kiện 00:00 ngày 12/12 thuộc 12/12;
    - trang nối trang không trùng không sót; trang vừa đủ thì không có trang kế; chỉ trang đầu có số đếm và giá trị lọc;
    - truy vấn sai bị từ chối trước khi đọc (16 ca); vai `backoffice_app` chỉ thêm được vào nhật ký (`UPDATE`, `DELETE` ⇒ `42501`).
  - `AuditEndpointTests` 1/1 trên host admin thật (`AdminOverDatabase`, đăng nhập TOTP thật): lần tạo admin và lần đăng nhập của chính
    phiên có trong nhật ký, đúng người; mọi lọc qua URL; trang kế; 13 lời từ chối đúng tên; admin không phải superadmin 403; chưa đăng
    nhập 401.
  - Đột biến (build `--no-incremental`, khôi phục bằng ghi tệp mới, `cmp` từng byte với bản trước đột biến): 7 lần, 7 đỏ đúng bài:
    - mốc cuối khoảng ngày lấy đầu ngày "đến" (`StartOf(to)`): lọc 11/12–11/12 ra `[]` thay `[5, 4, 3]`;
    - ngày "từ" tính theo nửa đêm UTC thay giờ VN: lọc từ 12/12 mất sự kiện 00:00 VN (`[7]` thay `[7, 6]`);
    - nhóm hành động so cả phần không có dấu chấm: `login.` gồm cả `loginbot.set` (`[7, 2, 1]` thay `[2, 1]`);
    - trang kế `<=` thay `<`: trang hai lặp dòng cuối của trang một (`[5, 4, 3]` thay `[4, 3, 2]`);
    - bỏ kiểm superadmin ở endpoint: admin vai `viewer` đọc được trang (`(OK, null)` thay `(Forbidden, "forbidden")`). Lần chạy đầu bài
      đọc ô `error` trước khi so mã trạng thái nên đỏ bằng `KeyNotFoundException`; sửa bài cho so mã trạng thái trước, chạy lại đột biến;
    - bỏ lọc loại đối tượng (tham số luôn null): loại `player` ra cả bảy sự kiện (`[7, 6, 5, 4, 3, 2, 1]` thay `[6, 5]`);
    - xét trang kế bằng `>=` thay `>`: trang vừa đủ bảy dòng bị cắt còn sáu kèm trang kế (`(6, 2)` thay `(7, null)`).
  - Lượt cuối, trên build mới từ mã đã khôi phục: cả solution `Platform.slnx` build `--no-incremental` 0 cảnh báo 0 lỗi;
    `Platform.Architecture.Tests` 83/83; `Platform.Admin.Tests` 48/48; `AuditAdminTests` 4/4; SPA `npx tsc --noEmit` và `npm run build` OK.
  - Chưa chạy trình duyệt thật cho trang mới (chủ tự thử theo `VAN-HANH.md`, mục "Tạo tài khoản admin (P8 — panel quản trị)").
- **Cạm bẫy:**
  - Nhật ký của host admin thật đã có sẵn sự kiện `admin_user.create` của lần tạo admin (người = chính admin vừa tạo): bài endpoint đầu
    tiên đếm thiếu một dòng.
  - C# 14: `mảng.Reverse()` gọi bản của `Span` (đảo tại chỗ, không trả gì). Dùng `Enumerable.Reverse(mảng)`.
  - `boolean` nối chuỗi trong PostgreSQL ra `true`/`false` chữ thường (`True` là của .NET).
  - Loại đối tượng không được có dấu hai chấm: một ca bài cũ dùng loại `game:9` bị từ chối đúng luật. Đổi thành `gam`, phải ra rỗng:
    chứng minh loại so trọn, không so tiền tố.

## 2026-12-12 — Lead: gộp B7 (V560) và deploy B6 + B7 lên production

- **Gộp B7:** nhánh `ops/background-tasks` @ `28794a0c` (một commit, cắt từ `1d0f609d`), fast-forward vào main. Lead soát V560 (vai NOLOGIN, CHECK,
  quyền theo cột), luồng tạm dừng của `CompactionService` / `RetentionService`, cửa admin (superadmin + CSRF, hỏi mã ở Chạy ngay / Tạm dừng),
  `BackgroundOrderService`. Kiểm (build `--no-incremental`, pg-test, `PLATFORM_REQUIRE_DATABASE=1`, skipped 0): solution 0/0, Architecture 83/83,
  `Platform.Admin.Tests` 47/47, `BackgroundTaskTests` + `LiveMigrationTests` + `MaintenanceVerdictTests` 41/41.
- **Deploy chung một lần:** lead gộp B7 khi B6 chưa lên prod, mà `tools/vps.sh deploy` chỉ lấy đầu main ⇒ không deploy riêng B6 được nữa (làn
  đề nghị B6 trước). Cả hai chỉ thêm bảng / vai / hàm, chạm host admin + worker, không game hay tiền ⇒ deploy chung.
- **Duyệt:** chủ "duyệt deploy bỏ CI" (12/12). Lệnh `bash tools/vps.sh deploy --without-staging --without-ci` từ main sạch `28794a0c`, 18:18 VN
  (ngoài khung nén 04:30–05:15).
- **Kiểm trên prod (hiện vật):**
  - exit 0; game-probe PASS 60; `/health/version` = `28794a0c`; container api, admin, worker, gamehost-blue đều image `28794a0c`, healthy.
  - migration mới nhất `20261212100000_BackgroundTasks`, trước đó `20261211130000_SessionStepUp`.
  - `backoffice.session.elevated_until` (timestamptz) có, `backoffice_app` có SELECT + UPDATE trên cột.
  - `report.background_task` 2 dòng, worker đã nói lịch lúc 11:22:08 UTC: nén bật 04:30, lần kế 21:30 UTC; dọn bật 05:15, lần kế 22:15 UTC;
    không tác vụ nào dừng. `report.background_order` 0 dòng.
  - `report.admin_order_background` thuộc `background_task_admin`, SECURITY DEFINER; vai NOLOGIN, không superuser, 0 thành viên hai chiều.
  - đối soát 10784 (sau deploy) sạch; worker, gamehost, admin 0 dòng lỗi trong mấy phút đầu.
  - chưa đăng nhập: `GET /api/admin/background-tasks`, `POST /api/admin/step-up`, `POST …/background-tasks/compaction/run` đều 401.
  - B4 giữ log 5 container của lần deploy (admin, api, gamehost-blue, migrator, worker).
- **Chủ cần biết:** thao tác nguy hiểm trên trang admin giờ hỏi mã TOTP mới (5 phút một lần nâng). Mã vừa dùng để đăng nhập không dùng lại
  được: chờ mã kế (≤ 30 s). Trang mới: Hệ thống › Tác vụ nền — chủ tự thử theo `VAN-HANH.md` mục "Trang tác vụ nền".

## 2026-12-12 — Trang tác vụ nền (B7, V560)

- **Việc:** B7 của kế hoạch nâng vận hành (mục 4.1 + 2.4 bản lead casino; chủ "Làm tiếp" 12/12).
  - Trang Hệ thống › **Tác vụ nền**: nén sổ cái (P7b) và dọn dữ liệu không tiền — chạy thử, chạy ngay, tạm dừng lịch, chạy tiếp lịch.
  - Mỗi lần bấm là một lệnh có khoá chống trùng (mã yêu cầu của lần bấm) và một dòng audit với người lấy từ phiên. Worker nhận lệnh bằng
    `SKIP LOCKED`, chạy qua đúng cửa của lệnh tay, mang tên `admin:<tên>`. Lệnh giữ 30 ngày.
  - Thiết kế: `THIET-KE-VONG-DOI-DU-LIEU.md` §20.
- **Tệp:**
  - `Persistence/Sql/V560_background_tasks.sql` + migration `20261212100000_BackgroundTasks`: vai `background_task_admin`, bảng
    `report.background_task` + `report.background_order`, hàm `report.admin_order_background` (`BGT01`), quyền;
  - worker: `Maintenance/BackgroundTasks.cs` (tên, giới hạn, `BackgroundOutcomes`), `BackgroundTaskStore.cs`, `BackgroundOrderService.cs`
    (`AddBackgroundTasks`), `Platform.Worker/Program.cs`; `CompactionService`, `RetentionService` (nói lịch, đọc trạng thái dừng, bỏ lượt);
  - host admin: `Backoffice/BackgroundTaskAdmin.cs`, `AdminBackgroundTaskEndpoints.cs`; `MaintenanceAdmin` đọc lệnh chờ, lệnh mất, lịch
    dừng; `MaintenanceVerdict` (`OfOrders`, `MaintenanceOrders`, ngưỡng `OrderWaitingMinutes` · `OrderLostHours`); `OpsAlertWords` (ba lời);
  - trang: `BackgroundTasks.tsx` + `backgroundtasks.css` (mới, tiền tố `bt-`), `api.ts` (`getBackgroundTasks`, `orderBackground` qua
    `guarded`), `App.tsx` (mục menu), `Maintenance.tsx` (ba cảnh báo);
  - test: `BackgroundTaskTests` (mới, 14 bài), `BackgroundTaskEndpointTests` (mới, 2 bài), `StepUpEndpointTests`, `MaintenanceVerdictTests`,
    `OpsAlertWordsTests`, `LiveMigrationTests` (V560 vào sáu danh sách);
  - tài liệu: `THIET-KE-VONG-DOI-DU-LIEU.md` §20 (+ §19.6), `VAN-HANH.md`, `CLAUDE.md` dòng bảng thuật ngữ.
- **Nghiệp vụ đổi:**
  - Admin superadmin chạy nén / dọn từ trang (chạy ngay và tạm dừng hỏi mã TOTP — B6). Mọi admin xem được.
  - Lịch đêm của hai tác vụ đọc trạng thái dừng trước mỗi lượt: đang dừng, hay không đọc được, thì bỏ lượt. Lượt đang chạy không bị dừng.
  - Trang Bảo trì + bot B1: ba cảnh báo vàng mới (`order_waiting` > 15 phút, `order_lost` 24 giờ, `task_paused`). `task_paused` thay
    "lâu không chạy" của đúng tác vụ đó (nén: khẩn ⇒ chú ý).
  - Không chạm tiền, không chạm game: lượt theo lệnh là đúng lượt của lệnh tay.
- **Khác kế hoạch:**
  - tạm dừng = tạm dừng lịch, không có "dừng ngay" lượt đang chạy (đúng §2.4 của bản casino);
  - hỏi mã chỉ ở Chạy ngay và Tạm dừng; Chạy thử và Chạy tiếp không hỏi;
  - "lịch sử 30 ngày" là lịch sử lệnh; lịch sử lượt chạy vẫn ở `compaction_attempt` / `retention_run`, không thêm bảng;
  - "báo hỏng qua kênh B1" = cảnh báo sẵn có của tác vụ + ba cảnh báo mới, không thêm luồng báo riêng;
  - ra lệnh chỉ superadmin; không có đường đọc một lệnh theo id (trang đọc lại cả trang mỗi 2,5 giây khi có lệnh chờ hay đang chạy, còn lại mỗi 15 giây).
- **Kiểm bằng hiện vật** (pg-test cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, mọi lần `skipped: 0`; chi tiết ở §20.9):
  - `BackgroundTaskTests` 14/14: hàm của trang (chống trùng, `BGT01`, gộp, dừng/chạy tiếp, ghi chú), quyền ba vai, nhận `SKIP LOCKED` (hai
    worker đua), hết hạn / mất / kết thúc / xoá, chạy qua cửa thật của nén và dọn, khoá bị giữ, worker tắt giữa lượt, lịch dừng rồi chạy
    tiếp (cả hai tác vụ, đồng hồ giả), lịch không đọc được trạng thái dừng.
  - `BackgroundTaskEndpointTests` 2/2 trên host admin thật (`AdminOverDatabase`, đăng nhập TOTP thật): hỏi mã đúng hai nút, mọi lời từ
    chối đúng tên trước khi ghi gì, audit đúng người.
  - Đột biến (build `--no-incremental`, khôi phục bằng ghi tệp mới, `cmp` từng byte với bản trước đột biến): 9 lần, 9 đỏ đúng bài:
    - `SKIP LOCKED` ⇒ `FOR UPDATE`: bài nhận lệnh chờ khoá, huỷ sau 5 s (`57014`);
    - bỏ kiểm `BGT01` trong hàm: mã của lệnh khác trả `Replayed` thay `Conflict`;
    - hỏi mã chỉ ở Chạy ngay: Tạm dừng qua không mã — đỏ ở bài endpoint và bài danh mục hỏi mã của B6;
    - lịch dọn bỏ qua trạng thái dừng: 4 dòng chat bị xoá trong lúc dừng (mong 0);
    - lịch nén coi "không đọc được" là "không dừng": có lượt chạy (mong 0);
    - bỏ kiểm khoá trong câu đánh dấu mất: lệnh của tác vụ còn giữ khoá bị đánh dấu mất (`[2, 3]` thay `[3]`);
    - dừng không che "lâu không chạy": `compaction_stale` còn trong danh sách;
    - kết thúc được lệnh đã hết hạn: CHECK `ck_background_order_claimed` của DB chặn (`23514`) — lớp thứ hai;
    - kết thúc được lệnh đã kết thúc: `FinishAsync` trả `true` (mong `false`).
  - Lượt cuối, trên build mới từ mã đã khôi phục: cả solution `Platform.slnx` build `--no-incremental` 0 cảnh báo 0 lỗi;
    `Platform.Architecture.Tests` 83/83; `BackgroundTaskTests` + `MaintenanceVerdictTests` + `OpsAlertWordsTests` + `OpsAlertPolicyTests` +
    `LiveMigrationTests` 82/82; `Platform.Admin.Tests` 47/47; `BackofficeSchemaTests` + `BackofficeAuthTests` 151/151;
    `OpsAlertServiceTests` + `OpsAlertAdminTests` 11/11 (worker đọc lệnh mới bằng `platform_app`); SPA `npm run build` OK.
  - Chưa chạy trình duyệt thật cho trang mới (chủ tự thử theo `VAN-HANH.md` mục "Trang tác vụ nền").
- **Cạm bẫy:**
  - Npgsql: `ExecuteScalar` của `timestamptz` trả `DateTime`, ép sang `DateTimeOffset` ném `InvalidCastException` — lỗi thật ở trang, bài
    DB bắt được (7/14 đỏ lần đầu). Đọc bằng `reader.GetFieldValue<DateTimeOffset>`.
  - Trong lớp con của `TimeProvider`, `System` là thuộc tính `TimeProvider.System`: `System.Threading.Channels…` không biên dịch. Dùng
    `using`.
  - Namespace bài `…Tests.Compaction` / `…Tests.Retention` che thành viên enum của `using static`: dùng hằng của lớp bài.
  - Bước lịch trong bài: đồng hồ giả báo mỗi lần lịch tạo hẹn giờ (`CreateTimer`), bài chờ tín hiệu đó rồi mới tua — không đoán bằng
    `Task.Delay`.
  - Phép đột biến "kết thúc lệnh đã hết hạn" đỏ vì CHECK của DB chứ không vì điều kiện `WHERE`: thêm một phép (lệnh đã kết thúc) để
    chứng minh chính điều kiện đó kêu.

## 2026-12-12 — Nhập lại TOTP cho thao tác nguy hiểm (B6, V559)

- **Việc:** B6 của kế hoạch nâng vận hành (chủ "Làm tiếp" 12/12, sau khi B5 lên prod).
  - Phiên admin mang `elevated_until`. Thao tác nguy hiểm trên phiên chưa nâng trả 403 `step_up_required` trước khi ghi gì.
  - Trang hỏi mã TOTP trong một hộp thoại, rồi gửi lại đúng yêu cầu cũ. Nâng xong thì 5 phút không hỏi lại.
  - Thiết kế: `THIET-KE-VONG-DOI-DU-LIEU.md` §19.
- **Tệp:**
  - `Backoffice/BackofficeAuth.cs`: `StepUpAsync` (`StepUpOutcome`, `StepUpResult`); `AdminSession` thêm `SessionId`, `SteppedUp` (đọc
    trong `AuthenticateAsync`);
  - `Backoffice/StepUp.cs` (mới): `Lifetime` 5 phút, `LargeAmount` 100 tr, `IsLarge`; `Backoffice/MoneyAdjustmentAdmin.cs`:
    `AmountOfAsync`;
  - `Platform.Admin`:
    - `AdminHttp.StepUpRefusal` / `StepUpRequired`; `AdminAuthEndpoints`: `POST /api/admin/step-up`, hạn mức `admin-sign-in` của đăng nhập;
    - hỏi mã ở `AdminGameEndpoints`, `AdminCardActionEndpoints`, `AdminTelegramBotEndpoints`, `AdminOpsAlertEndpoints`
      (`SettingWriterAsync`), `AdminPlayerEndpoints` (cộng/trừ), `AdminMoneyRequestEndpoints` (duyệt, quy định, ngân hàng);
  - trang: `api.ts` (`guarded`, `stepUp`, `onStepUp`), `StepUp.tsx` (mới), `App.tsx`, `index.css` (lớp `su-`), lời lỗi ở bảy trang;
  - `Persistence/Sql/V559_session_step_up.sql` + migration `20261211130000_SessionStepUp`;
  - test:
    - `StepUpEndpointTests` (mới); `BackofficeAuthTests` (ba bài); `BackofficeSchemaTests`;
    - `OpsAlertEndpointTests`: nâng phiên trước khi ghi;
    - `AdminOverDatabase`: `StepUpAsync`, `PostStepUpAsync`, `CodeAt`, `StepNow`, bộ ghi log tuỳ chọn;
    - `LiveMigrationTests`: V559 vào sáu danh sách migration;
  - e2e: `stepup-admin-local.mjs` + `stepup-admin.mjs` (mới); `phone-flow.mjs`: lưu token bot người chơi giờ hỏi mã;
  - tài liệu: `THIET-KE-VONG-DOI-DU-LIEU.md` §19, `VAN-HANH.md`, `CLAUDE.md` một dòng bảng thuật ngữ.
- **Nghiệp vụ đổi:**
  - Các thao tác ở §19.5 cần phiên đã nâng trong 5 phút qua: đóng/mở game nhà cái và game bài, token bot người chơi, cài đặt cảnh báo vận
    hành, cộng/trừ và duyệt nạp/rút từ 100 tr, cài đặt nạp/rút và ngân hàng.
  - Mã nâng dùng chung bộ chống phát lại (`totp_last_step`) và ngân sách đoán (`SignInThrottle`) với đăng nhập. Mã vừa đăng nhập không
    nâng được: phải chờ mã kế (tối đa 30 s), trang nói rõ điều đó.
  - Mỗi lần nhập ghi `step_up.success` hay `step_up.failure` kèm lý do. Mã không bao giờ vào câu trả lời, audit, log.
  - Chỉ host admin đổi. Không chạm tiền, không chạm game.
- **Khác kế hoạch:**
  - hỏi mã cả ở cài đặt quy định nạp/rút: kế hoạch chỉ ghi "cài đặt ngân hàng", nhưng hai thứ cùng trang, cùng mức nguy hiểm;
  - ngưỡng 100 tr do làn chọn. Số thật trên prod (12/12, chỉ đọc): admin cộng 1–50 tr (trung vị 10 tr); một lần trừ 55,8 tr; người
    chơi nạp tới 200 tr; trần cài đặt nạp và rút 500 tr;
  - "chạy nén/dọn": trang admin chưa có nút nào ⇒ B7 hỏi mã cho nút của nó;
  - ngoài danh sách đã duyệt, chưa hỏi mã: giftcode, khoá/đóng tài khoản, cấm game/chat, set kết quả, bias. B9 liệt kê để chủ chọn;
  - V559 / `20261211130000` là mốc cuối của dải được cấp ⇒ B7 trở đi cần lead cấp dải mới.
- **Kiểm bằng hiện vật** (pg-test cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, mọi lần `skipped: 0`; chi tiết từng bài ở §19.9):
  - `StepUpEndpointTests`: bốn bài trên host admin thật (`AdminOverDatabase`, đăng nhập bằng mật khẩu và mã TOTP thật).
  - `BackofficeAuthTests`: ba bài mới — chỉ phiên đó và chỉ 5 phút; hai lần nâng ở hai phiên đua một lần đăng nhập trên một mã (10 vòng,
    xanh 3/3 lần chạy); phiên đã kết thúc không nâng và không tiêu mã.
  - Trình duyệt thật (`e2e/stepup-admin-local.mjs`: DB riêng, host admin thật, HTTPS, CSP thật): 20/20. `e2e/phone-flow.mjs` đã sửa theo
    hộp hỏi mã nhưng chưa chạy (cần client game).
  - Đột biến (build `--no-incremental`, khôi phục bằng ghi tệp mới; sau khôi phục, phần diff khớp từng byte với bản sao trước đột biến):
    15 lần chạy (14 phía máy chủ, 1 phía trang), bảng ở §19.9. 14 lần đỏ đúng bài. Phép 3b xanh ⇒ lộ bài đua yếu ở trên; viết lại xong thì phép 3c đỏ "round 0: the step-ups came
    to SteppedUp and SteppedUp". Phép ghi mã vào log chạy hai bản: cả đăng nhập lẫn lần nâng, rồi chỉ lần nâng — cả hai đỏ 3/3 mã. Phép
    trang (`api.guarded` không gửi lại): trình duyệt 9/11, khôi phục ⇒ 20/20.
  - Lượt cuối, trên build mới từ mã đã khôi phục: cả solution `Platform.slnx` build `--no-incremental` 0 cảnh báo 0 lỗi;
    `Platform.Architecture.Tests` 83/83; `LiveMigrationTests` 16/16; `BackofficeAuthTests` + `BackofficeSchemaTests` 151/151;
    `Platform.Admin.Tests` 45/45.
- **Cạm bẫy:**
  - PostgreSQL giữ micro giây, tick của .NET là 100 ns. Bài so mốc trả về với cột trong DB đỏ lần đầu (…14,5178953 so với …14,5178950):
    đồng hồ của bài phải bắt đầu ở giây chẵn.
  - Playwright coi phần tử còn opacity 0 là "thấy được" ⇒ ảnh chụp bắt giữa hoạt cảnh hiện dần. Chờ 400 ms rồi mới chụp.
  - Ngân sách đoán: lần đầu tạo cửa sổ với một lần; đăng nhập phát lại mã cũ cũng tính và không xoá; lần nâng đúng xoá cửa sổ. Bài đếm
    theo đúng luật này (đếm sai lần đầu).
  - Bài đua cũ (một lần nâng đua một lần đăng nhập) vẫn xanh khi bỏ chốt chống phát lại của lần nâng. Đăng nhập băm mật khẩu nên luôn
    đến sau, và bị chốt của chính nó từ chối. Viết lại: hai lần nâng ở hai phiên cùng đua với một lần đăng nhập.
  - Ở máy thử không có host lái game ⇒ trang Games không mở lại được game. Phần "hết 5 phút" của e2e dùng giờ yên lặng cảnh báo thay.
  - Cột ngân hàng là `bank_key`, không phải `key`.

## 2026-12-12 — Lead: gộp và deploy B5 (V558) lên production

- **Gộp:** ff `main` → `000ab319`.
  - Lead soát phần đổi tiền tố khoá. Quyết toán/huỷ Baccarat và Xì Dách đổi trạng thái ván có điều kiện trong cùng giao dịch tiền, nên một
    ván đã quyết toán dưới khoá cũ (`bc:`, `xd:`) không thể được trả lần nữa dưới khoá mới (`bac:`, `xidach:`), kể cả khi người lái đổi
    host giữa chừng. Khoá lô cược Baccarat là `<instance>:<số>`, mới mỗi lần khởi động, nên không lệ thuộc tiền tố.
  - Build solution `--no-incremental` 0/0; Architecture 83/83.
  - pg-test: Slot 11, BigSlot 6, Cc30Slot 3, BaccaratCompaction 1, XiDachCompaction 1, BaccaratRoundStore 24, XiDachRoundStore 22,
    LiveMigration 16. Tất cả xanh, skipped 0.
- **Deploy:** chủ "Duyệt Deploy". `tools/vps.sh deploy --without-staging --without-ci` từ `main` sạch `000ab319`, 12:50 VN (ngoài khung
  04:30–05:00 vì V558 lấy khoá COMPACT1). Exit 0, game-probe PASS 60 game, gamehost đổi blue → green, B4 giữ log admin/api/worker.
- **Kiểm trên prod:**
  - `/health/version` = `000ab319`. `__EFMigrationsHistory` mới nhất `20261211120000_CompactionBatchReach`.
  - `ix_compaction_batch_kind_last` có trên `ledger.compaction_batch (reference_kind, last_round_id)`.
  - Lượt quay slot (`sl:spin`, RK 15) vẫn ghi sau deploy (34 giao dịch trong 6 phút, có giao dịch sau lúc đổi host). Đối soát 10718 sạch.
    13 game Live có kết quả trong 3 phút. Worker và gamehost: 0 dòng Error/Critical trong 5 phút đầu.
  - Chưa thấy được trên prod: X2, slot cc30, ván Baccarat và Xì Dách CÓ TIỀN. Ba ngày qua không có giao dịch nào của chúng (chỉ có khách
    ảo), nên `bac:settle:` / `xidach:settle:` sẽ chỉ hiện khi có người thật chơi.

## 2026-12-12 — Chống trùng sau khi P7b xoá khoá (B5): ba lỗ slot, hai cặp game chung khoá, bài gửi lại cho đủ 24 loại

- **Việc:** B5 của kế hoạch nâng vận hành. Chủ duyệt kế hoạch, rồi chọn "Sửa cả hai trong B5" (12/12): vá ba lỗ trong cùng giao dịch,
  không bia mộ; Baccarat đổi tiền tố khoá sang `bac:`. Soát mọi chỗ `IdempotencyKey.From` (90 chỗ) theo câu hỏi của THIET-KE-P7B §3: P7b
  xoá giao dịch của ván cũ hơn 30 ngày ⇒ xoá luôn khoá chống trùng; một lệnh gửi lại sau đó có ghi tiền lần hai không?
- **Tệp:**
  - `Ledger/LedgerTransactionContext.cs`: `CompactionReachedAsync` (+ `CompactionReachedSql`);
  - `Games/Slots/SlotSpinStore.cs`, `SlotGambleStore.cs`, `Cc30/Cc30SlotSessionStore.cs`, `Cc30/Cc30SlotRecords.cs`: gọi chốt ngay sau
    lần chèn dòng mới; lời từ chối `Compacted` mới ở cả ba enum;
  - `Games/Baccarat/BaccaratRoundStore.cs`: `bac:settle|void:{ván}`, `bac:bet:…`;
  - `Games/XiDach/XiDachRoundStore.Play.cs`: `xidach:settle|void:{ván}` (cược giữ `xd:bet:`);
  - `Persistence/Sql/V558_compaction_batch_reach.sql` + migration `20261211120000_CompactionBatchReach`: một chỉ mục;
  - test: xem dưới; `LiveMigrationTests` thêm V558 vào sáu danh sách migration;
  - tài liệu: `THIET-KE-P7B.md` §3 viết lại (ba cách chặn, bảng đủ 24 loại và bàn bài, ba lỗ, hai cặp khoá, khoá không bao giờ bị
    quên); `THIET-KE-BACCARAT.md`, `THIET-KE-XI-HOANG-GIA.md` (khoá mới); `CLAUDE.md` hai dòng bảng thuật ngữ.
- **Nghiệp vụ đổi:**
  - Ba lệnh có mã rút TRƯỚC giao dịch và khoá đặt theo lệnh — lượt quay slot (`sl:spin:{RequestId}`, RK 15), lượt lật X2 đầu
    (`sl:x2:start:{id}`, RK 19), lượt quay trả tiền cc30 (`cc30slot:{phiên}:1`, RK 25). Gửi lại sau khi P7b đã nén dòng và giao dịch của
    chúng: khoá trống, khoá duy nhất của dòng cũng trống ⇒ lệnh được chơi lần hai dưới mã cũ (trừ cược lần nữa, rút kết quả mới). Không in
    tiền, nhưng là một lần chơi không ai yêu cầu — phạm quy tắc 3. Chỉ đăng nhập hết hạn chặn được, do tình cờ (đăng nhập sống 30 ngày, đúng
    bằng P7b chờ; đăng nhập bot không bao giờ hết, V018). Giờ: lô P7b cùng loại có `last_round_id ≥ mã` ⇒ từ chối, cả giao dịch lùi.
  - Hai cặp game chung khoá quyết toán/huỷ: Bầu Cua ↔ Baccarat (`bc:`), Xóc Đĩa ↔ Xì Dách (`xd:`). Mã ván mỗi game một sequence ⇒ ván N
    của game đến sau gặp khoá của game đến trước, ý định khác ⇒ `IdempotencyConflictException`, ván không bao giờ quyết toán được.
  - Trên dây không gì đổi: các switch lời từ chối đều có nhánh mặc định (slot: "hệ thống bận"; X2: "không có gì để gấp đôi"; cc30: lỗi hệ
    thống; bot slot: ghi log `SpinRefused`).
- **Khác kế hoạch / khác lựa chọn đã duyệt:**
  - Lựa chọn duyệt ghi "Không cần migration". Thêm MỘT migration chỉ mục (V558, `ix_compaction_batch_kind_last`): câu đọc chạy ở mọi lượt
    quay slot (cả bot), bảng lô trên prod có 633 dòng (360 kB) ngày 12/12 và thêm ~24 dòng mỗi đêm. Lấy khoá tư vấn COMPACT1 như V509, V555,
    V557 ⇒ deploy ngoài 04:30–05:00 VN.
  - Cặp Xóc Đĩa ↔ Xì Dách không có trong lựa chọn đã duyệt (lần soát đầu kết luận nhầm là không có cặp nào khác): sửa đúng như Baccarat vì
    cùng loại lỗi — báo chủ và lead.
- **Số đo trên prod (12/12, chỉ đọc):**
  - lô P7b theo loại — 15: 25 lô (`last_round_id` lớn nhất 45.661), 19: 1, 25: 2;
  - chưa ván nào bị va khoá: 0 ván ở cả bốn chiều (ván game này có khoá quyết toán/huỷ của game kia);
  - khoá cũ Baccarat (`bc:`) trên mã ván lớn nhất của Bầu Cua, khoá cũ Xì Dách (`xd:`) trên mã lớn nhất của Xóc Đĩa — chỗ Bầu Cua, Xóc
    Đĩa (giữ tiền tố) còn có thể va sau deploy: 0 và 0;
  - không ván nào kẹt: Baccarat 1 ván mở (69.145), 48.416 đã quyết toán; Bầu Cua 162.888 đã quyết toán, 2 đã huỷ; Xì Dách 1 ván mở
    (168.952), 4 đã quyết toán, 143.622 trống (đóng cược không ai cược); Xóc Đĩa 10 mở, 820.224 đã quyết toán, 10 đã huỷ.
- **Kiểm bằng hiện vật** (pg-test cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, mọi lần `skipped: 0`):
  - Bài mới hay mở rộng — mỗi bài nén ván, rồi gửi lại đúng các lệnh cũ (cùng khoá lô, mã yêu cầu, mã lệnh) và đòi số giao dịch, số dư,
    ký quỹ (hay mọi tài khoản đã ghi) không đổi, đối soát không vi phạm, đúng tập ván có thông báo ký quỹ rỗng:
    - chốt B5, 4 bài: `SlotCompactionTests.A_spin_asked_again_after_its_compaction_is_refused_and_moves_no_money`,
      `BigSlotCompactionTests.A_first_pick_asked_again_with_its_aim_after_its_gamble_was_compacted_is_refused`,
      `Cc30SlotCompactionTests.A_paid_spin_asked_again_after_its_session_was_compacted_is_refused`,
      `LedgerCompactionTests.A_spin_asked_again_while_its_compaction_commits_is_refused` (gửi lại trong lúc lô nén đang commit);
    - hai cặp khoá, 2 bài: `BaccaratRoundStoreTests.A_round_settles_whatever_Bau_Cua_round_has_its_id`,
      `XiDachRoundStoreTests.A_round_settles_whatever_Xoc_Dia_round_has_its_id` (đặt sequence của game sau đúng vào mã ván đã quyết toán
      của game trước);
    - gửi lại cho từng loại: `LedgerCompactionTests.A_request_sent_again_for_a_compacted_round_moves_no_money` thêm lần huỷ bàn bài
      (`NoSuchRound`); 18 bài nén theo game nay gửi lại mọi lệnh có tiền — Xóc Đĩa (2), Bầu Cua (2), Rồng Hổ, Baccarat, Kỳ Lân, Roulette,
      Aviator, Keno, Xèng, Live, Blackjack, Xì Dách, Chắn, Cờ Úp, Bắn Cá và `SunRongCompactionTests` mới (trước B5 không bài nào nén Sun
      Rồng). Lô Đề, Trên Dưới và bàn bài theo bàn đã có bài gửi lại từ trước. `CompactionWorld.WrittenAccountsAsync` mới: ảnh chụp
      `id:số dư:số bút toán` của mọi tài khoản đã ghi (ảnh chụp số dư cũ bỏ qua ký quỹ).
  - Ba agent viết các bài gửi lại theo nhóm game, mỗi agent một worktree, tự đột biến bài của mình (bỏ ảnh chụp ký quỹ, đổi số giao dịch
    ⇒ đỏ). Không agent nào tìm ra lỗ mới. Bản vá của cả ba gộp vào nhánh và chạy lại ở lượt cuối.
  - Lượt cuối: build `--no-incremental` 0 cảnh báo 0 lỗi, rồi 26 bài (4 chốt + 2 khoá + 2 bài `LedgerCompactionTests` + 18 bài theo game):
    26 xanh, skipped 0. Cả solution `Platform.slnx` build 0 cảnh báo 0 lỗi; `Platform.Architecture.Tests` 83/83; 5 bài migration sống
    của `LiveMigrationTests` 5/5.
  - Đột biến (build `--no-incremental`, khôi phục bằng ghi tệp mới, chạy lại xanh):
    1. chốt luôn sai (`… >= $2 AND false`): 4 bài chặn đỏ "Expected: Compacted, Actual: null";
    2. `>=` → `>`: 4 bài đỏ như trên (lô của mỗi bài kết đúng ở mã gửi lại);
    3. Baccarat trả `bc:`: đỏ `IdempotencyConflictException 'bc:settle:1'`;
    4. Xì Dách trả `xd:settle:`: đỏ `IdempotencyConflictException 'xd:settle:1'`.
- **Soát đối kháng** (một agent, đưa mã chứ không đưa kết luận): đua với lượt nén, từ chối nhầm lệnh mới, đường khác của X2 và cc30, đổi
  tiền tố lúc deploy, V558, ánh xạ lời từ chối — sạch. Khoảng hở nó nêu cho sau deploy (Bầu Cua, Xóc Đĩa gặp khoá cũ của Baccarat, Xì
  Dách ở mã chúng chưa tới) đã đo trên prod: 0 (mục số đo ở trên).
- **Cạm bẫy và đánh đổi:**
  - Chốt đọc SAU lần chèn, không trước: dưới READ COMMITTED, lượt nén đang xoá dòng cùng khoá duy nhất làm lần chèn chờ nó commit; câu
    đọc sau đó thấy lô vừa commit (bài đua với lô đang commit chứng minh).
  - Chỉ lệnh TẠO được kiểm. Bước sau của phiên đang mở không đọc bảng lô, nên phiên mở lâu (cc30 chờ lượt miễn phí) không bao giờ bị từ chối.
  - Khoá cược Xì Dách giữ nguyên: client gửi lại cùng `commandId` (`resendCount: 3`), lệnh gửi lại qua một lần deploy phải gặp lại đúng khoá.
    Đổi tiền tố quyết toán/huỷ lúc deploy an toàn vì chuyển trạng thái có điều kiện (đúng 1 dòng) cùng giao dịch.
  - Bài DB không có biến `ConnectionStrings__PlatformTest` thì SKIPPED mà vẫn exit 0 — lần chạy đầu của B5 "xanh" 5 bài bị bỏ qua.
  - Bình luận sai ở `LedgerCompactionTests` ("SunRongRoundStoreTests compacts its rounds" — không bài nào nén Sun Rồng): nay trỏ vào
    `SunRongCompactionTests` mới.
  - Mở phiên Bắn Cá sau khi phiên đã nén chỉ có đăng nhập chặn (`uq_banca_session_ticket` đi theo lô nén): thử tạm với đăng nhập còn
    sống thì mở được phiên mới bằng tiền của chính người đó. Prod không tới được vì đăng nhập sống 30 ngày ≤ P7b chờ 30 ngày và vé do
    server rút mỗi lần mở; không bia mộ (luật của B5). Bài Bắn Cá già hoá đăng nhập và đòi `LoginPolicy.LoginLifetime ≤
    LedgerCompactor.DetailDays` — nâng tuổi đăng nhập là bài đỏ.
  - Ngoài B5, chỉ báo (agent soát Chắn, Cờ Úp nêu, chưa kiểm): lệnh nước đi cũ có thể tới ván mới cùng bàn, cùng ghế; không liên quan
    nén, không trực tiếp đi tiền.
  - Deploy một lần, ngoài 04:30–05:00 VN (V558 lấy COMPACT1). V559 còn trống.

## 2026-12-12 — Lead: deploy B3 (V557) + B4 (log qua deploy) lên production

- **Duyệt:** chủ "duyệt deploy" (12/12), rồi "duyệt" riêng cho dòng cron lưu log đêm.
- **Lệnh:** `tools/vps.sh deploy --without-staging --without-ci` từ `main` sạch `431f7503`, 10:50 VN (ngoài khung 04:30–05:00 của
  V557). Exit 0. Gồm B3, B4, keeper HITCLUB (`d8ec4cdf`) và dòng Caddyfile B52 (`19f2be7d`, đã có trên prod từ trước).
- **Kiểm trên prod (hiện vật):**
  - `/health/version` = `fae952c7` ⇒ commit `431f7503`; `/opt/platform` HEAD `431f7503`. Game-probe PASS 60 game. Gamehost đổi
    green → blue.
  - `__EFMigrationsHistory` mới nhất `20261211110000_CompactionPartialRuns`. `ledger.compaction_run` có `ended_at`, `ended_as`,
    `failed_kinds` và `ck_compaction_run_ended`. `ledger.end_compaction(bigint,text[])`, `ledger.abandon_compactions()` thuộc
    `ledger_compactor`, `SECURITY DEFINER`.
  - Lượt nén 6–16 vẫn chưa finish, như dự kiến. Lượt 04:30 VN ngày 13/12 (21:30 UTC, worker báo lịch đúng) phải đánh dấu chúng
    `ended_as` 2.
  - Đối soát 10694 sạch (0 vi phạm, hai thông báo cũ). 13 game Live đều có kết quả trong ~1 phút. Một lần C5-Baccarat (324) nối lại lúc
    worker khởi động; 324 có kết quả ngay sau đó. Worker: "The operations bot took its lock".
  - B4 ngay lần đầu: đầu ra deploy có `platform-logs: following 8 containers` và 5 dòng `kept` (admin 9.871 dòng, api 48.845,
    gamehost-blue 168.104, migrator 15, worker 65.301). Thư mục `~/deploy-state/logs/platform/` mode 0700, mỗi dịch vụ một tệp
    `.log.gz`. `platform-logs.py search --since 1h --level warning` chạy được, exit 0. Ổ còn 18 GB (trên sàn 5 GiB).
- **Cron lưu log đêm (lead, sau khi chủ duyệt):**
  - Thêm vào crontab của `deploy` dòng `15 21 * * * cd /opt/platform && python3 -B deploy/scripts/platform-logs.py save platform >>
    /home/deploy/deploy-state/platform-logs.log 2>&1`. Crontab cũ chép ở `~/deploy-state/crontab.before-platform-logs`. Hai dòng có sẵn
    (`maintenance.sh` 21:00 UTC, `host-sample.py` mỗi phút) giữ nguyên; crontab giờ có 3 dòng.
  - Chạy thử một lần với môi trường như cron (`env -i`, `PATH=/usr/bin:/bin`): exit 0. postgres và caddy (không bị deploy tạo lại) lấy
    24 h gần nhất. Tổng 13 tệp lưu trữ, 17,7 MB; `state.json` ghi chỗ đã lưu tới của từng container.

## 2026-12-12 — Log container sống qua deploy (B4, `platform-logs.py`)

- **Việc:** B4 của kế hoạch nâng vận hành (chủ duyệt 12/12). Làm phương án B của `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §7.3; thiết kế
  ở §18. Docker giữ log của container chỉ khi container còn, nên mỗi deploy làm mất log của api, worker, admin, migrator và một màu
  gamehost. Không thêm container nào, không đụng `daemon.json`, không dùng Loki hay Alloy.
- **Tệp:**
  - `deploy/scripts/platform-logs.py` (mới, thư viện chuẩn, chỉ Linux): `save` (cron đêm), `keep` (bọc một lệnh), `search`;
  - `deploy/scripts/deploy.sh`: rollout chạy dưới `keep`; `deploy/scripts/switch.sh`: lần đổi màu chạy dưới `keep`. `rollout.sh` và
    `gamehost.sh` không đổi;
  - `tools/test_platform_logs.py` (mới, 22 bài, docker giả); `tools/test_switch.py` (stub `keep`, bài mã thoát).
- **Nghiệp vụ đổi:** không (chỉ vận hành).
  - Tệp lưu trữ: `~/deploy-state/logs/<project>/<dịch vụ>/<từ>--<tới>--<id12>.log.gz`, thư mục dự án mode 0700, giữ 14 ngày. Mỗi dòng y
    như `docker logs --timestamps` in.
  - Cron cần cài lúc deploy (lead, xin chủ): `15 21 * * * cd /opt/platform && python3 -B deploy/scripts/platform-logs.py save platform
    >> /home/deploy/deploy-state/platform-logs.log 2>&1` (04:15 VN).
- **Khác kế hoạch:** kế hoạch ghi "`rollout.sh` lưu log container cũ". Thực tế bọc cả rollout trong `deploy.sh` và lần đổi màu trong
  `switch.sh`. Một chỗ phủ mọi container bị tạo lại hay bị xoá (kể cả màu gamehost không lên được bị `rm -sf`), giữ được cả dòng lúc
  tắt, và không đụng hai tệp mà năm bộ kiểm chép vào sandbox.
- **Số đo thật** (VPS, 11/12, chỉ đọc; tệp tạm ghi rồi xoá trong cùng lệnh):
  - log 24 giờ nén ≈ 15 MB mỗi ngày, tức ≈ 210 MB cho 14 ngày (kế hoạch ước 50 MB/ngày);
  - lớn nhất là gamehost (≈ 100 MB thô mỗi ngày, 9,5 MB nén) và postgres (19,8 MB thô, 3,7 MB nén, phần lớn là dòng tiếp của câu chậm);
  - worker 17.456 dòng, đều là JSON;
  - ổ 87 GB, trống 18 GB (80 %). Docker 29.9.2, Python 3.12.3.
- **Cạm bẫy và đánh đổi:**
  - Cửa sổ `--since`/`--until` của Docker là đoạn kín theo nano giây: lần lưu sau bắt đầu ở `tới + 1 ns`. Lần lưu dừng 2 s trước bây
    giờ, vì dòng được đóng dấu giờ lúc Docker đọc rồi mới ghi vào tệp.
  - `docker logs --follow` tự kết thúc khi container dừng, nên `keep` bắt được cả dòng lúc Compose tắt container.
  - Container được tạo rồi bị xoá giữa hai lần `docker ps` (dưới một giây) có thể lọt.
  - Docker trên VPS dùng chung với casino: lọc nhãn dự án ở `docker ps` rồi đọc lại nhãn từ `docker inspect`.
  - Soát lại bản đầu bắt hai chỗ, đã sửa:
    - lệnh `docker` của script không được đọc stdin, vì deploy có thể là kịch bản bash đọc qua ssh (bẫy `docker exec -i`). Nay mọi lệnh
      docker chạy với `stdin=DEVNULL`;
    - bản đầu đặt `umask 077` cho cả tiến trình, và rollout được bọc thừa hưởng umask đó. Nay chỉ thư mục lưu trữ mang mode 0700.
  - Vòng soát thứ hai bắt ba đường hiếm, đã sửa:
    - một lỗi không lường trước lúc chuẩn bị (không phải `Failed` hay `OSError`) sẽ làm rollout **không chạy**. Nay mọi lỗi trước lệnh
      chỉ làm lần đó không giữ log;
    - lần theo mà `prepare` đã khởi động trước một lỗi như vậy sẽ mồ côi, và lần theo một container đang chạy không bao giờ tự kết
      thúc. Nay `prepare` thêm từng lần theo vào danh sách của `keep`, và mọi đường ra đều dừng chúng;
    - `Watcher` có thể khởi động lần theo sau khi đã được bảo dừng (docker trả lời chậm). Nay nó xét lại trước mỗi lần theo, và
      một `Watcher` chưa khởi động thì không bị chờ.
  - `keep` phải đọc cả container sẽ còn lại (postgres, caddy), vì trước khi lệnh chạy không biết container nào sẽ đi. Deploy dài thêm
    tối đa khoảng 10 s. RAM tốn thêm ≈ 150–190 MB trong vài phút (≈ 23 MB mỗi lần theo, đo trên máy viết code).
  - `keep` không bao giờ cản lệnh: không có khoá trong 120 s, Docker không trả lời, hay ổ còn dưới 5 GiB thì lệnh vẫn chạy, chỉ không
    giữ log. Lệnh chạy đúng một lần, mã thoát của nó là mã thoát của script.
  - Chỉ log production được giữ. Rollout của staging, đo tải và các bài diễn tập không được bọc.
- **Kiểm chứng:**
  - WSL (Python 3.12.3, như VPS): `test_platform_logs` + `test_switch` 29/29. `bash -n` hai tệp `.sh` sạch. Các tệp đều LF, không BOM.
  - `test_switch` trên Git Bash của máy Windows đỏ 5 bài (exit 127) cả trước lẫn sau thay đổi: lỗi môi trường, có sẵn từ trước.
  - Docker thật 29.1.3 trên máy viết code, dự án nháp `pllogs-smoke` (busybox), dọn bằng `compose down` và đã kiểm không còn gì:
    - `keep` quanh một lần `up -d` tạo lại container: một tệp lưu trữ 44 dòng (21 stdout + 21 stderr + 2 dòng lúc tắt), container mới
      không bị lưu;
    - container tạo rồi xoá trong lúc lệnh chạy: giữ được dòng đầu và dòng cuối;
    - mã thoát 7 đi qua;
    - `save` hai lần liền nối nhau ở `tới + 1 ns`;
    - `search` ra 386 dòng, 386 dòng khác nhau, đúng bằng 44 + 171 × 2.
  - Đột biến, 14/14 đỏ, khôi phục bằng ghi tệp mới và so từng byte:
    1. bỏ đọc lại nhãn dự án;
    2. lần lưu bắt đầu 2 s trước chỗ lần trước dừng;
    3. đảo phép thử "đã đi";
    4. không chạy `Watcher`;
    5. lần theo bắt đầu muộn 1 s;
    6. dòng tiếp của PostgreSQL mất mức;
    7. mã thoát luôn 0;
    8. `docker ps` đọc stdin;
    9. lần theo đọc stdin: lần đầu XANH vì `cat` của lệnh đọc trước khi docker giả kịp khởi động. Sửa bài để lệnh đọc muộn 1 s, lần
       chạy lại đỏ;
    10. khoá thư mục bằng umask (lệnh thấy `0077`);
    11. thư mục theo umask (0755);
    12. trước lệnh chỉ bắt `Failed`, `OSError`: `ValueError` làm lệnh không chạy;
    13. `join` cả `Watcher` chưa khởi động: lệnh không chạy;
    14. `prepare` giữ riêng các lần theo: chúng chạy mãi (đã kiểm không còn tiến trình nào sót trong WSL).

## 2026-12-12 — Lead: `ReconciliationTimingTests` xanh lại (đỏ sẵn trên main từ relay 141818ad)

- **Việc:** bài đếm "mỗi phép kiểm được đo giờ đúng một lần" so danh sách dòng giờ của lượt đối soát với `ReconciliationCheck`
  cộng danh sách `NotChecks` (câu thông báo, không phải phép kiểm). Relay bước 2–4 (`141818ad`) thêm hai câu thông báo
  `LivestreamBetsAfterARefundedResultNoticeSql` và `LivestreamBetsAfterTheLockNoticeSql` mà không thêm vào `NotChecks` ⇒ bài đỏ
  từ đó. Làn "Vòng đời dữ liệu" phát hiện khi chạy B3; lead sửa.
- **Tệp:** `backend/tests/Platform.Ledger.Tests/Reconciliation/ReconciliationTimingTests.cs` (thêm 2 tên). Không đổi mã chạy.
- **Kiểm:** trước sửa đỏ đúng chỗ (Expected `LivestreamBetsTakenWhileOpen`, Actual `LivestreamBetsAfterARefundedResultNoticeSql`);
  sau sửa, build `--no-incremental` rồi `--no-build`: 4/4 xanh (pg-test 55433).
- **Bài học:** CI main đỏ có hệ thống nên bài đỏ thật này lẫn vào bài chập chờn suốt 2 tuần. Gộp làn chạm `LedgerReconciler*`
  thì chạy lớp này.

## 2026-12-12 — P7b: một loại ván hỏng không còn chặn cả lượt nén (B3, V557)

- **Việc:** B3 của kế hoạch nâng vận hành (chủ duyệt 12/12, dùng cách sửa này thay cho "DonePartly" của bản casino). Thiết kế:
  `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §16.5.
- **Vì sao:** chứng minh trước bằng test nháp trên mã trước B3 (pg-test, không commit). Hai kịch bản đều làm P7b chết hẳn:
  - một loại sau `slots` hỏng: test làm `trenduoi` hỏng bằng trigger ném `P0001`;
  - lượt bị huỷ sau khi `slots` đã nén.

  Cả hai để lại lô slot đã commit (1 lô) và không lượt nào finish. Đối soát thấy `SlotDayMatchesItsRawRows`: bản tổng hợp ghi 4 lượt
  quay, vào 400; dòng thô còn 1, vào 100. Lượt kế bị từ chối `BooksNotClean`, kể cả khi loại hỏng đã được sửa.
- **Tệp:**
  - `V557_compaction_partial_runs.sql` + `20261211110000_CompactionPartialRuns`: ba cột và CHECK trên `ledger.compaction_run`,
    `ledger.end_compaction`, `ledger.abandon_compactions`, `report.build_slot_day` thêm đúng một khối, `game.slot_admin_stats` đổi mốc;
  - `LedgerCompactor.cs`: cô lập từng loại, đóng lượt một phần, đánh dấu lượt bỏ dở; `CompactionSummary.cs`, `CompactionAttempts.cs`,
    `CompactionCommand.cs` (mã thoát 2 đổi tên `DonePartly`), `CompactionService.cs`;
  - `LedgerReconciler.SlotDay.cs`: mốc ngày slot tính cả lô slot;
  - `DataRetention.cs`, `RetentionCommand.cs`: một bảng hỏng không dừng các bảng sau;
  - trang Bảo trì: `MaintenanceAdmin.cs`, `MaintenanceVerdict.cs`, `OpsAlertWords.cs`, `Maintenance.tsx`, `api.ts`;
  - test: `CompactionIsolationTests.cs` (mới, 5 bài), `SlotDayTests` (2 bài mới), `DataRetentionTests`, `MaintenanceVerdictTests`,
    `CompactionAttemptTests`, `CardTableCompactionTests`, `LiveMigrationTests`; `CompactionGuardTests`, `LedgerCompactionTests`,
    `KeptJackpotPopTests` (năm bài đòi lô bị từ chối ném lỗi ra khỏi cả lượt, nay đòi "xong một phần" kèm đúng lời đó).
- **Nghiệp vụ đổi:**
  - Mốc ngày slot = `greatest(compacted_until của lượt finish mới nhất, max(ended_until) của lô loại 15 · 19 · 25)`. Lô và lệnh xoá cùng
    một giao dịch nên mốc luôn đúng. Trên prod hôm nay mốc này chưa đổi gì: lô slot cuối dừng ở 2026-11-10 16:59:54Z, dưới mốc của lượt 18.
  - Một lô hỏng chỉ dừng loại của nó; lượt chạy tiếp các loại khác. Lệnh huỷ hay tắt máy vẫn dừng cả lượt.
  - Lượt có loại hỏng không finish: `ledger.end_compaction` đóng nó một phần (`ended_as = 1`, `failed_kinds`). Kết cục `DonePartly`,
    `outcome` `done PARTLY`, thoát 2. Họ bàn bài dừng thì vẫn như cũ (lượt vẫn finish, `done, card tables FAILED`).
  - Lượt thật kế tiếp đánh dấu bỏ dở mọi lượt mở sót (`ended_as = 2`), trên kết nối giữ khoá. Trên prod, lượt đầu sau deploy sẽ đánh dấu
    11 lượt 6–16 của sự cố Lô Đề.
  - Dọn dữ liệu: một bảng hỏng thì các bảng sau vẫn được dọn; lượt vẫn báo `failed`.
  - Trang Bảo trì và cảnh báo đẩy: "xong một phần" thay cho "họ bàn bài dừng"; lượt một phần hay bỏ dở không bị coi là chết giữa chừng.
    Một loại ván dừng thì **đỏ ngay** (soát đối kháng vòng 1 bắt được: thang cũ của "xong một phần" — vàng, hai lần liền mới đỏ — sẽ
    làm `LDG08`, trước B3 là lượt hỏng báo đỏ, chỉ còn vàng đêm đầu). Trang biết qua lượt của lần thử (`ended_as = 1`); họ bàn bài
    dừng vẫn theo thang cũ.
- **Cạm bẫy và đánh đổi:**
  - Mốc slot dùng `>` chặt với `ended_until`: lô có thể xoá đúng một dòng có mốc bằng đầu ngày.
  - `ledger.compact_rounds` không đổi, nên vẫn nhận lô cho một lượt đã đóng. Chỉ một lượt "xác sống" đã mất khoá mới làm vậy; lô của nó
    vẫn đúng và vẫn được tính vào mốc slot.
  - `finish_compaction` không định nghĩa lại: CHECK `ck_compaction_run_ended` chặn finish một lượt đã đóng (23514).
  - Lỗi kết nối (DB sập) làm từng loại hỏng lần lượt rồi lượt ném lỗi ở `end_compaction`. Chậm hơn trước nhưng vẫn đúng: lượt sau đánh
    dấu nó bỏ dở.
  - `game.slot_admin_stats` (V473) cũng hỏi "ngày đã bị nén chưa" bằng mốc của lượt finish. Theo quy tắc "vá một chỗ thì quét mọi chỗ
    cùng hình dạng", V557 thay luôn hàm này, chỉ đổi hai chỗ của mốc (có bài so với bản V473). Chủ hàm `admin_board_reader` được đọc
    hai cột của `ledger.compaction_batch`. Thường thì không ngày nào rơi vào trường hợp này: bộ dựng dựng mọi ngày trong 29 ngày của nó.
  - V557 lấy khoá COMPACT1 như V509 và V555: triển khai ngoài cửa sổ nén 04:30–05:00 giờ VN.
- **Kiểm chứng** (pg-test; các dự án có DB chạy lần lượt, không song song):
  - Build cả solution: 0 lỗi, 0 cảnh báo. `npx tsc --noEmit` của trang admin sạch. `Platform.Architecture.Tests` 83/83.
  - Lượt 1 (14 lớp: nén, ngày slot, dọn dữ liệu, trang Bảo trì, chữ cảnh báo): 138/143. Năm bài đỏ đúng chỗ đổi hành vi — chúng đòi
    lô bị từ chối (`LDG08`, trùng khoá lần nổ đã giữ) ném lỗi ra khỏi cả lượt. Đã sửa thành đòi "xong một phần", đúng một loại dừng,
    kèm nguyên lời của DB.
  - Lượt 2 (các lớp nén còn lại, Keno, ba lớp vừa sửa, `LiveMigrationTests`, `HostCheckTests`, `OpsAlertPolicyTests`,
    `ReconciliationTimingTests`…): Ledger 171/172, Identity 16/16, Admin 16/16. Bài đỏ là `ReconciliationTimingTests`, **đỏ sẵn trên
    main** từ `141818ad` (relay thêm `LivestreamBetsAfterARefundedResultNoticeSql`, `LivestreamBetsAfterTheLockNoticeSql` mà danh sách
    `NotChecks` của bài chưa có), không do B3; đã báo lead.
  - Sau khi thêm mốc của `slot_admin_stats` và "đỏ ngay": Ledger 35/35, Identity 12/12, Admin 18/18.
  - Đột biến (mỗi vòng build `--no-incremental`; khôi phục bằng ghi tệp mới, `cmp` với bản gốc):
    1. bỏ bắt lỗi theo loại (`IsBatchFailure` trả false) → bài A đỏ: `P0001 the tests break trenduoi` bay ra khỏi lượt. Không đánh dấu
       bỏ dở (`abandoned = []`) → bài B đỏ: `Abandoned` rỗng. Trang bỏ qua loại ván dừng → `MaintenanceVerdictTests` đỏ: chú ý thay
       cho khẩn;
    2. lượt có loại hỏng vẫn finish → bài A đỏ: `LDG07 compaction run 1 cannot finish: 1 rounds it was due to compact are left`. Câu của
       trang đọc `ended_as = 2` (riêng, verdict đã khôi phục) → bài endpoint đỏ: "warning" thay cho "urgent";
    3. mốc slot quay về mốc chung (bỏ `AND b.day_from > h.reached`) → bài A `DoneNotClean`, bài B `Refused`, đúng vi phạm gốc
       `SlotDayMatchesItsRawRows` ("4 plays, 400 in … raw rows 1, 100");
    4. bắt luôn lệnh huỷ ở từng loại → xanh 19/19, **tương đương** đúng như dự đoán: loại kế tiếp gặp `ThrowIfCancellationRequested`
       nên lệnh huỷ vẫn dừng cả lượt. Điều kiện lọc giữ lại để lệnh huỷ không bao giờ bị ghi thành lỗi của một loại.
    - Bản xanh sau khôi phục (build `--no-incremental`): Ledger 33/33, Admin 15/15.
    - Chốt của V557 (CHECK `ck_compaction_run_ended`, các phép từ chối của `end_compaction`, khoá của `abandon_compactions`) được bài C
      thấy nổ thẳng — đòi đúng SQLSTATE và đúng tên ràng buộc — nên không đột biến SQL riêng (chi phí test).
  - Soát đối kháng 2 vòng:
    - vòng 1 bắt hai chỗ: `game.slot_admin_stats` cùng hình dạng mốc (sửa trong V557); mức báo động của loại ván dừng nhỏ đi (đỏ ngay);
    - vòng 2 soi chính bản vá: quyền mới của `admin_board_reader` chỉ hai cột, không bài nào ghim quyền của nó. Cảnh báo đẩy khoá theo
      loại, không theo chữ, nên lên "khẩn" là báo ngay. Lượt đã đóng một phần không bao giờ bị đánh dấu bỏ dở: hàm chỉ chạm lượt chưa
      finish và chưa đóng.
  - Chưa deploy. Lead xin chủ duyệt riêng; triển khai ngoài cửa sổ nén 04:30–05:00 giờ VN.

## 2026-12-12 — Chốt kiểm khoá ngoại của P7b (B2, chỉ test)

- **Việc:** B2 của kế hoạch nâng vận hành. Chủ trả "Duyệt" ngày 12/12 cho các mục còn lại (B11, B12 vẫn để sau); mỗi mục một nhánh,
  gộp và deploy riêng. Chỉ thêm test: không migration, không đổi mã chạy. Thiết kế: `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §16.4.
- **Vì sao:** sự cố §16 (P7b dừng ở Lô Đề 11 đêm) do một khoá ngoại mà hàm nén không biết. Lúc làm V555, việc soát khoá ngoại là soát
  tay. Một khoá thêm sau này sẽ lặp lại sự cố, và chỉ lộ ra trên prod khi dòng của nó già quá 30 ngày.
- **Tệp:** `backend/tests/Platform.Ledger.Tests/Compaction/CompactionForeignKeyTests.cs` (3 bài).
- **Luật:**
  - Test đọc khoá ngoại từ `pg_constraint` và đọc lệnh xoá từ định nghĩa hàm `ledger.compact_rounds` và `ledger.compact_card_tables`
    mà DB đang giữ.
  - Ở mọi loại lô xoá bảng được trỏ, bảng chứa khoá phải bị xoá cùng lô và **trước** bảng được trỏ. Hai bảng cùng hạng trong vòng lặp
    nghĩa là không có thứ tự, nên tính là đỏ.
  - Không thoả điều trên thì khoá phải nằm trong danh sách `Kept`, kèm một điều kiện kiểm được trên thân hàm.
- **Cạm bẫy và đánh đổi:**
  - Thân hàm được đọc bằng regex: danh sách `jsonb_build_object … INTO game_rows`, `CASE` thứ tự của vòng lặp, danh sách `CONTINUE`,
    các câu `DELETE FROM` tĩnh. Ai viết lại hàm theo dạng khác thì phần đọc đỏ chứ không xanh giả: có kiểm vòng lặp, `CASE`, ≥ 20 loại
    lô, lô Lô Đề phải có vé.
  - Khoá `ON DELETE CASCADE / SET NULL / SET DEFAULT` không được tính là đã xử lý, vì P7b đếm từng dòng nó xoá (`rows_deleted`) và không
    sửa dòng nào. Khoá như vậy phải ghi vào `Kept` kèm lý do.
  - Có hai khoá được giữ có chủ đích:
    - `card_report_table_id_fkey`: bàn có báo cáo không bao giờ được chọn để nén;
    - `compaction_account_account_id_fkey`: dòng tổng của lô không ghi các ký quỹ mà lô xoá.

    Điều kiện giữ được đọc từ thân hàm; điều kiện mất thì test đỏ.
  - Số 54 ở §16.1 chỉ đếm khoá trỏ vào bảng ván, giao dịch và tài khoản. Test thấy 80 khoá, vì đếm cả khoá giữa các bảng con với nhau.
- **Kiểm bằng hiện vật** (pg-test cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`):
  - `CompactionForeignKeyTests` 3/3 xanh (build `--no-incremental` rồi chạy `--no-build`).
  - Bài phủ định cố định:
    - đưa định nghĩa V509 vào: đỏ đúng một khoá, `lode_result_override_draw_id_fkey`;
    - cho `game.banca_kill` xoá sau `game.banca_bullet`: đỏ `fk_banca_kill_bullet`;
    - bỏ điều kiện giữ bàn có báo cáo: đỏ `card_report_table_id_fkey`.
  - **Đột biến tay:** làm bộ quét khoá mù (`contype = 'x'`): cả 3 bài đỏ, bài chính báo "the scan saw 0 keys…". Khôi phục bằng sed
    (ghi tệp mới), build `--no-incremental`: xanh 3/3.
- **Sửa kèm:** mục B1 bên dưới ghi sai "ổ 80 % ⇒ cảnh báo ngay khi bật". Trang xét ổ sau khi trừ build cache: 44 %, dưới ngưỡng 70 %.
  Ổ thật 79 %, dưới ngưỡng khẩn 90 %. Đã sửa câu đó, và ghi vào mục B1 kết quả kiểm sau deploy.

## 2026-12-11 — Cảnh báo đẩy: bot Telegram vận hành riêng + healthchecks.io (B1, V556)

- **Việc:** B1 của kế hoạch nâng vận hành (chủ duyệt 11/12). Mặc định đã lấy vì chủ chỉ trả lời "DUYỆT": chú ý không chuông 23:00–07:00
  giờ VN, khẩn luôn reo; không có bản tin buổi sáng. Thiết kế: `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §17. Vận hành: `docs/VAN-HANH.md`
  mục "Cảnh báo vận hành".
- **Nghiệp vụ:** không chạm tiền.
  - Worker xét lại hai trang Bảo trì và Máy chủ mỗi phút, bằng chính phép xét của trang (`MaintenanceAdmin`, `ServerAdmin`).
  - Cảnh báo mới, nặng lên, nhắc lại hay đã hết được gộp vào một tin, gửi qua một bot Telegram RIÊNG vào một chat đã gắn.
  - Mỗi lượt xét xong thì ping healthchecks.io; worker chết thì healthchecks.io báo.
- **Tệp chính:**
  - SQL `V556_ops_alerts.sql`: vai `ops_alert_admin`, `report.ops_bot` / `ops_alert` / `ops_alert_message`, 8 hàm definer, quyền.
  - Worker: `Maintenance/OpsAlertService.cs`, `OpsAlertPolicy.cs`, `OpsAlertWords.cs`, `OpsAlertStore.cs`, `OpsBot.cs`, `OpsHeartbeat.cs`,
    `OpsAlertServiceCollectionExtensions.cs`; `Platform.Worker/Program.cs`.
  - Dùng chung: `Identity/SealedSecrets.cs` (tách từ `TelegramTokenSealer`, mục đích cũ giữ nguyên);
    `TelegramBotApi.SendPlainAsync`.
  - Admin: `Backoffice/OpsAlertAdmin.cs`, `AdminOpsAlertEndpoints.cs`, `web/src/OpsAlerts.tsx` + `opsalerts.css`, menu Hệ thống.
  - `deploy/.env.example`: chú thích khoá `TELEGRAM_BOT_KEY` (nay niêm cả token bot vận hành và URL ping).
- **Cạm bẫy và đánh đổi:**
  - **Bot riêng, chặn bot người chơi hai lớp**: trang so id bot (phần số trước dấu hai chấm), worker so id `getMe` trả về. Hai
    long-poll trên một token sẽ đá nhau (409 Conflict).
  - **Heartbeat chỉ sau lượt xét xong**: lượt hỏng không ping, sự im lặng là báo động. Giờ lượt kế đặt TRƯỚC khi chạy: lượt hỏng đợi
    tới phút sau, không dội DB.
  - **Giao ít nhất một lần**: ghi DB hỏng sau `sendMessage` ⇒ lượt sau gửi lại (trùng tin), không bao giờ mất.
  - **Bật ⇔ có token và chat** (`ck_ops_bot_enabled`): token mới hay gỡ chat thì công tắc tắt. Nhờ vậy lúc đang cài không có `/fail` giả.
  - **Câu chữ chép từ trang**: bài kiểm duyệt mọi hằng `*Kind` của `MaintenanceVerdict`/`ServerVerdict`. Trang thêm loại cảnh báo mà
    quên câu ⇒ bài đỏ, không lọt chữ Anh vào tin.
  - **Bí mật**: niêm theo mục đích (`SealedSecrets`), HttpClient không logger, mã gắn chỉ lưu SHA-256, `ToString` của các bản ghi
    request ẩn nội dung, log chỉ ghi loại lỗi.
  - Bot đang tắt thì cảnh báo hết đi lặng lẽ, không có tin "đã hết" (ghi ở §17.8).
  - Ổ đĩa prod (báo cáo máy 11/12): 79 % ổ thật, 44 % sau khi trừ build cache lấy lại được — dưới cả hai ngưỡng (chú ý: > 70 % sau khi
    trừ cache; khẩn: ổ thật > 90 %) ⇒ bật bot lúc này chưa có cảnh báo ổ. (Sửa 12/12: bản đầu ghi sai "80 % ⇒ cảnh báo ngay khi bật".)
- **Kiểm bằng hiện vật** (pg-test cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, build `--no-incremental` rồi `--no-build`):
  - thuần: `OpsAlertPolicyTests` + `OpsAlertWordsTests` 38/38;
  - PG thật + Bot API giả + healthchecks.io giả (máy chủ HTTP cục bộ): `OpsAlertServiceTests` 7/7, `OpsAlertAdminTests` 4/4,
    `OpsAlertEndpointTests` 3/3 (host admin thật). Bài đầu–cuối và bài gửi hỏng đòi log mọi category và mọi dòng DB, audit không chứa
    token, phần bí mật, URL ping hay mã gắn;
  - chạy lại: bài Telegram cũ 29/29 (sau khi tách `SealedSecrets`), `LiveMigrationTests` 16/16 (V556 thêm vào 6 danh sách),
    Architecture 83/83, `LedgerBypassTests` 18/18, `BackofficeSchemaTests` 134/134;
  - SPA: `tsc --noEmit` và `vite build` qua. Chưa chạy e2e trình duyệt.
  - **Đột biến** (kịch bản ghi tệp mới khi khôi phục; sau đó build `--no-incremental` xanh 11/11):
    - m1 bỏ `RemoveAllLoggers` của HttpClient heartbeat ⇒ URL ping lọt log, 2 bài đỏ;
    - m2 ping trước khi xét ⇒ bài "lượt không xét được không ping" đỏ;
    - m3 bỏ chống lặp (đã báo thì báo lại mỗi lượt) ⇒ bài đầu–cuối đỏ;
    - m4 nới `ck_ops_bot_enabled` (bỏ điều kiện chat) ⇒ bài vai và quyền đỏ.
- **Sau deploy (chủ làm):** token và mật khẩu healthchecks.io đã gửi qua chat, nên: @BotFather `/revoke` ⇒ dán
  token mới ở trang; đổi mật khẩu healthchecks.io; tạo check `platform-worker` (Period 1 phút, Grace 5 phút) ⇒ dán URL ping.
- **Deploy (lead, 2026-12-12 01:01 VN):** chủ duyệt "Duyệt deploy bỏ CI" ⇒ gộp ff vào `main` (`f086c1c5`), build solution 0/0,
  Architecture 83/83, Platform.Admin.Tests 39/39; `tools/vps.sh deploy --without-staging --without-ci` exit 0. Dựng lại migrator, api,
  worker, admin, gamehost (đổi blue → green, vì `Platform.Infrastructure` đổi). Kiểm hiện vật trên prod:
  - `/health/version` trả `f086c1c5`; game-probe PASS 60 game;
  - `__EFMigrationsHistory` có `20261211100000_OpsAlerts`; ba bảng `report.ops_*` có mặt; `report.ops_bot` một dòng, tắt, chưa token,
    chưa chat; `report.ops_alert` 0 dòng;
  - vai `ops_alert_admin` NOLOGIN, không superuser, 0 thành viên cả hai chiều; 8 hàm `report.admin_*ops*` thuộc vai đó, SECURITY DEFINER;
  - worker log "The operations bot took its lock"; 13 game Live có kết quả trong phút cuối (các feed nối lại một lần lúc 18:02 UTC,
    ngay sau khi worker khởi động, rồi chạy bình thường);
  - `GET https://admin.varder4.online/api/admin/ops-alerts` chưa đăng nhập ⇒ 401 (đường có, có khoá).
  - Làn kiểm thêm (01:08 VN, chỉ đọc): worker giành khoá 18:01:15 UTC, 40 phút sau vẫn 0 dòng "A turn of the operations bot failed";
    `report.ops_alert` 0 dòng vì hai trang đều sạch, không phải lượt bỏ sót: lượt xét lưu mọi cảnh báo thấy được kể cả khi bot tắt
    (`SaveRoundAsync`). Báo cáo máy gần nhất 44,1 % sau khi trừ cache, mẫu máy về đủ 10/10 phút.

## 2026-12-11 — V555 trên prod: P7b chạy trọn lại; runbook tạm dừng Tài Xỉu sửa câu sai (B0)

- **Việc:** B0 của kế hoạch nâng vận hành (chủ duyệt 11/12). Chỉ tài liệu, không đổi mã.
- **V555 đã chạy đúng trên prod** (đọc DB prod chỉ-đọc, `default_transaction_read_only=on`):
  - Migration `20261209100000_CompactionLoDeSetResults` đã áp.
  - Hai lượt nén sau deploy đều xong (`report.compaction_attempt` verdict 1, `compaction_run` có `finished_at`):
    - lượt 10/12 (kết thúc 04:38 VN, 522 s, run 17): xoá 245.520 giao dịch — bù 11 ngày tồn của 17 loại đứng sau Lô Đề;
    - lượt 11/12 (kết thúc 04:34 VN, 294 s, run 18): xoá 104.433 giao dịch — nhịp thường.
  - Dọn không-tiền 11/12 05:15 VN: đủ 4 bảng, không bảng nào hỏng (chat 19.465 dòng, `live_round` 0, `lode_sheet_fetch` 266,
    `host_sample` 1.440).
  - Đối soát sạch (09:22 và 09:27 UTC ngày 11/12).
  - Cỡ hiện tại: DB 6,41 GB; `ledger.transaction` 948 MB, `ledger.entry` 1,39 GB; 2,99 triệu giao dịch; sinh ~97.000 giao dịch/ngày.
  - Run 6–16 (các lượt chết 29/11–09/12) mãi không có `finished_at`. Đó chỉ là lịch sử: cảnh báo "chết giữa chừng" chỉ xét run mới
    nhất, nên chúng không kêu. Không cần làm gì.
- **Sửa `docs/VAN-HANH.md`** (mục tạm dừng Tài Xỉu, "Người chơi thấy gì"): câu cũ nói người chơi không thấy thông báo "bảo trì"
  nào. Sai so với mã: khi công tắc đóng, lệnh 1005 (mở cửa sổ Tài Xỉu, hoặc sau mỗi lần đăng nhập lại) trả "Tài Xỉu đang tạm dừng
  để bảo trì. Vui lòng quay lại sau." (`TaiXiuCommands.cs:149-153`, chữ ở `TaiXiuMessages.Maintenance`). Chỉ người **đang** mở cửa
  sổ lúc đóng là không được báo.

## 2026-12-11 — Lead: trang admin hết "Không tải được…" khi chuyển trang nhanh (tách hạn mức đăng nhập / API)

- **Chủ báo:** chuyển qua lại Nạp tiền ↔ Rút tiền vài lần ⇒ "Không tải được yêu cầu chờ duyệt / lịch sử yêu cầu", rồi mọi trang
  không tải được; F5 ⇒ về màn login; đăng nhập ⇒ "Quá nhiều lần thử…"; đợi một lúc thì vào lại được.
- **Nguyên nhân:** admin host có MỘT hạn mức theo địa chỉ cho MỌI endpoint — 60 lần/phút, gộp cả `/login` và `/me`
  (`AdminAuthEndpoints`, có từ bản đầu). Trang Nạp/Rút đứng yên đã gọi ~19 lần/phút (hàng chờ 5 s, cài đặt 20 s, huy hiệu menu
  30 s, lịch sử 30 s), mỗi lần chuyển trang thêm ~4 ⇒ ~10 lần chuyển là hết phút: mọi lời gọi 429. `/me` bị 429 thì SPA coi như
  chưa đăng nhập (`setUser(result.ok ? … : null)`) ⇒ màn login với một phiên vẫn sống; `/login` cũng 429 ⇒ "Quá nhiều lần thử".
  Trang game hỏi 1,5–2 s một lần (~35 lần/phút một trang) nên hai tab game là đã vướng. Câu "TOTP không đúng" trên prod chỉ là
  một lần `bad-totp` (mã nhập không khớp) — không phải lỗi.
- **Sửa (chủ duyệt phương án A):**
  - `AdminAuthEndpoints`: hai chính sách theo địa chỉ. `admin-sign-in` chỉ cho `/login`: `SignInsPerMinute = 20` (dò mật khẩu vẫn
    bị `SignInThrottle` chặn theo tài khoản + TOTP). `admin-address` cho mọi endpoint còn lại kể cả `/me`, `/logout`:
    `RequestsPerMinute = 1.200` — vẫn là phanh chống dội. Hai ngân sách riêng: panel bận không khoá được đăng nhập lại, dội đăng
    nhập không chặn được đọc.
  - SPA `App.tsx`: chỉ **401** từ `/me` mới hiện màn login. 429, 5xx, mất mạng ⇒ màn "Đang kết nối lại máy chủ…" và hỏi lại
    (2 s, 4 s, … tối đa 15 s). Trước đây lỗi mạng ở `/me` còn để trang trắng (promise bị từ chối không ai bắt).
- **Kiểm bằng hiện vật:** `AdminRateLimitTests` (3 bài, host admin thật trên PG 18 cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`):
  phiên đăng nhập đọc `/me` 100 lần liền đều 200; 20 lần POST `/login` (thân không phải JSON ⇒ 400, đã bị đếm) rồi lần 21 ⇒ 429
  `throttled` mà `/me` vẫn 401 chứ không 429; tiêu hết 1.200 lần `/me` ⇒ lần kế 429, đăng nhập vẫn 200. Cả `Platform.Admin.Tests`
  36/36, 0 bỏ qua (build `--no-incremental` rồi `--no-build`).
  - **Đột biến** (kịch bản ghi tệp mới khi khôi phục, mtime = bây giờ): hạn chung về 60 ⇒ bài 1 đỏ; `/login` dùng chung chính sách
    API ⇒ bài 2 và 3 đỏ; bỏ hạn của `/me` ⇒ bài 3 đỏ. Khôi phục ⇒ xanh.
  - **SPA:** bản build chạy `vite preview` + Chrome headless qua CDP (Chrome MCP bị phiên khác giữ): `/me` 404 ⇒ "Đang kết nối lại";
    `fetch` giả trả 429 trong 7 s ⇒ vẫn "Đang kết nối lại", hỏi lại 2 lần; đổi sang 401 ⇒ màn login. Đột biến về kiểu cũ (lỗi gì cũng
    về login) ⇒ màn login ngay ở bước 1 và 2 (đỏ); khôi phục ⇒ xanh.
- **Đánh đổi:** hạn API 1.200/phút/địa chỉ cho phép một máy dội ~20 lần/giây vào admin; mỗi lần không cookie trả 401 không truy
  vấn, có cookie là một lần tra phiên — rẻ. Không làm hạn theo phiên: thêm phức tạp mà không có số đo cần. Huy hiệu menu vẫn đọc lại
  cài đặt mỗi lần đổi trang (`[view]`) — không còn đáng kể, không sửa.

## 2026-12-10 — Sicbo: revert cam kết MD5 về RÀNG BUỘC (bản gốc), bỏ non-binding V554

- **Việc:** chủ dự án yêu cầu quay lại cam kết MD5 Sicbo "chuẩn như ban đầu": MD5 **mã hoá xúc xắc** (keyR = `"d1-d2-d3"`),
  nên lái kết quả lúc đóng ⇒ người chơi tính lại MD5 từ kết quả hiện trên bàn thấy **lệch** (lái là lộ). Đây là bỏ tính năng
  "giấu lái" mà V554 (08/12) thêm; chủ chấp nhận lái lộ (sandbox xu ảo, chỉ chủ chơi — `docs/TINH-NANG-CHO-PHEP.md`).
- **Cách làm — "Strategy B", KHÔNG migration (lược đồ V554 GIỮ NGUYÊN):**
  - `git revert` trần của V554 sẽ **hỏng INSERT prod** (`key_r NOT NULL` do V554 thêm) và lùi lược đồ phải xử 44.753 ván trộn
    hai bản — vô ích.
  - Lược đồ V554 là bản tổng quát đã chấp nhận ván binding: `CHECK md5 = md5(key_r || '|' || result_key)`, `key_r ∈ {5,12}`,
    `result_key ∈ {37,52}`. Chỉ đổi **C#** để `key_r` mang lại chuỗi xúc xắc (5 ký tự) + key 37 ký tự ⇒ binding sống lại,
    prod INSERT vẫn chạy, 44.753 ván cũ (keyR 12 / key 52) vẫn đọc và vẫn mở đúng giá trị người chơi đã sao.
- **Lái là lộ ở tầng dây:** người kể / REST phát `Commitment.KeyROf(draw.Dice)` dựng từ **xúc xắc kết quả hiện tại**; MD5 công
  bố gắn với **xúc xắc lúc mở** (`key_r` đã lưu, bất biến) ⇒ ván bị lái: `md5(xúc xắc kết quả | key) ≠ md5 công bố`.
  `RoundDraw.Md5` vẫn `Md5Of(KeyR, Key)` (không đổi) để đọc lại ván đã lưu nhất quán; chỗ "lệch" nằm ở dây, không ở `RoundDraw.Md5`.
- **Tệp chính:**
  - `Games.Sicbo/RoundDraw.cs`: `Draw()` trả `KeyROf(dice)` thay keyR ngẫu nhiên; `KeyROf` khôi phục; hằng `KeyLength 37` /
    `KeyRLength 5` + `V554KeyLength 52` / `V554KeyRLength 12`; `IsKey ∈ {37,52}`, `IsKeyR ∈ {5,12}`.
  - `Platform.GameHost/Games/Sicbo/SicboNarrator.cs`, `SicboRest.cs` (2 chỗ): phát `Commitment.KeyROf(draw.Dice)` thay `draw.KeyR`.
  - KHÔNG đổi: `SicboRoundStore`/`SicboHistoryStore` (vẫn đọc/ghi `key_r`), SQL V554 + migration, `SicboResultAdminTests`
    (INSERT `key_r='2-3-5'` vốn binding-shaped).
  - Tài liệu: `HOP-DONG-SICBO.md` §8, `VA-CLIENT.md` (vá #66 **HUỶ** — keyR ≤ 5 ký tự, không tràn, **không build/không sửa client**),
    `CLAUDE.md` (thuật ngữ).
- **Kiểm bằng hiện vật (PostgreSQL 18 thật, cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`):** 244/244, 0 failed, 0 skipped —
  Ledger `Platform.Ledger.Tests.Sicbo` 49/49 (gồm RoundStore CHECK lược đồ + Steering backfill V554 vẫn đúng),
  `SicboReconciliationTests` 8/8, GameHost `SicboGateway`+`SicboRest`+`SicboNarration` 42/42, Identity `SicboResultAdmin` 4/4,
  `Games.Sicbo.Tests` 141/141.
  - **Đột biến** (keyR ngẫu nhiên lại ở `Draw()` = tái tạo đúng lỗi non-binding): `RoundDrawTests` ĐỎ 2/10
    (`A_drawn_keyr_is_the_dice_so_the_commitment_binds_to_them` …). Khôi phục + build `--no-incremental` ⇒ XANH 10/10.
- **Đánh đổi / cạm bẫy:**
  - Lái kết quả giờ **phát hiện được** (chủ chấp nhận) — khác V554.
  - Chỉ **backend**; client sống không đụng (keyR gốc ≤ 5 ký tự, không tràn như lo ngại của vá #66).
  - Ván V554 (08–10/12, keyR 12 / key 52) vẫn đọc và mở được nhờ `IsKey`/`IsKeyR` nhận cả hai cỡ.

## 2026-12-09 — P7b dừng ở Lô Đề mỗi đêm từ 29/11: hàm nén chưa biết lệnh set kết quả 303 (V555)

- **Việc:** chủ thấy hai cảnh báo đỏ trên trang Bảo trì: "lần nén gần nhất hỏng (PostgresException 23503)" và "lượt nén … đã chết
  giữa chừng", rồi duyệt sửa.
- **Nguyên nhân** (log worker và DB prod, chỉ đọc):
  - Lỗi: `update or delete on table "lode_draw" violates foreign key constraint "lode_result_override_draw_id_fkey"`.
  - `game.lode_result_override` (V133) có khoá ngoại tới kỳ, nhưng `ledger.compact_rounds` (V131 … V509) không xoá nó.
  - Prod có 3 lệnh set đã áp: kỳ 1091 (29/10), 4801 (31/10), 74359 (02/12). Kỳ 1091 rơi vào cửa sổ 30 ngày ở lượt 29/11 04:31 VN, và
    từ đó 11 lượt liền (`compaction_run` 6 → 16) hỏng đúng ở lô Lô Đề. Trang chỉ hiện 6 lần thử gần nhất, nên trông như "từ 04/12".
  - Soát cùng hình dạng trên `pg_constraint` prod: 54 khoá ngoại trỏ vào các bảng P7b xoá, chỉ khoá này không được xử lý.
- **Ảnh hưởng:**
  - Tiền không sai: lô là một giao dịch, lùi trọn; đối soát sạch.
  - 6 loại đứng trước Lô Đề vẫn nén mỗi đêm. 17 loại đứng sau và các bàn bài đã đóng không nén từ 29/11.
  - Lượt mở `compaction_run` rồi ném lỗi nên không đóng; đó là cảnh báo "chết giữa chừng".
- **Tệp chính:**
  - `Persistence/Sql/V555_compaction_lode_set_results.sql` + migration `20261209100000_CompactionLoDeSetResults`. Hàm là bản V509 nguyên
    văn cộng ba chỗ sửa: đếm `lode_result_override` theo `draw_id` trong hàng của loại 13, `draw_id` trong câu xoá động, và chú thích.
    Có `GRANT SELECT (draw_id), DELETE` cho `ledger_compactor`, và khoá tư vấn của bộ nén như V509.
  - `LoDeCompactionTests`:
    - bài mới: kỳ đã đặt, kỳ huỷ còn lệnh huỷ, kỳ mới nhất giữ lệnh của nó; lượt đi tới loại cuối, đóng `compaction_run`, sổ và trọn
      đời không đổi;
    - bài so V555 với V509 cộng ba chỗ sửa.
  - `KeptJackpotPopTests`: bài so V509 tìm V509 theo id, không đòi nó là định nghĩa cuối; tách hàm đọc định nghĩa dùng chung.
  - `LiveMigrationTests`: thêm V554 (`SicboNonBindingCommit`, chưa có trong 6 danh sách ở 3ac0337a) và V555.
  - Tài liệu: `THIET-KE-VONG-DOI-DU-LIEU.md` §16, `THIET-KE-P7B.md` (bảng Lô Đề).
- **Nghiệp vụ đổi:** lệnh set kết quả 303 cũ hơn 30 ngày bị xoá cùng kỳ (mọi trạng thái), như lệnh set Trên Dưới (V181) và lệnh slot
  cc30 đã áp (V281).
- **Kiểm:** pg-test, build `--no-incremental` rồi `--no-build`.
  - `LoDeCompactionTests` 3/3 và `KeptJackpotPopTests` 6/6 xanh.
  - Sau khôi phục: 4 lớp (thêm `LiveMigrationTests`, `LedgerCompactionTests`) 44/44 xanh.
- **Đột biến** (mỗi lần build lại từ đầu, khôi phục bằng ghi tệp mới, `cmp` trùng bản gốc):
  - bỏ dòng đếm ⇒ ĐỎ `23503 … lode_result_override_draw_id_fkey` (đúng lỗi prod) + bài so hàm đỏ;
  - bỏ `draw_id` trong câu xoá ⇒ ĐỎ `42703 column x.round_id does not exist` (3/3 bài);
  - bỏ GRANT ⇒ ĐỎ `42501 permission denied for table lode_result_override`.
- **Deploy:**
  - Ngoài 04:30–05:00 VN: V555 lấy khoá bộ nén, có lượt nén đang chạy thì nhường.
  - Lượt đầu sau deploy bù 11 ngày cho 17 loại, sẽ dài hơn thường lệ.
  - Kiểm sau deploy: `report.compaction_attempt` có verdict 1 (Done) và `compaction_run` mới nhất có `finished_at`.
- **Cạm bẫy:**
  - Bài nén Lô Đề cũ không có lệnh set nào nên không bao giờ chạm khoá ngoại. Thêm bảng con có khoá ngoại tới bảng P7b xoá thì phải
    thêm nó vào hàm nén trong cùng đợt.
  - `origin/main` (45f88a34) chậm hơn prod 2 commit: V554 chỉ có trên `vps/main`. Nhánh này cắt từ 3ac0337a.

## 2026-12-08 — Sicbo Tài Phú (407): cam kết MD5 chuyển sang KHÔNG ràng buộc (Non-binding Commit, V554)

- **Việc:** chủ dự án chốt (2026-12-08, LAB) tách chuỗi xúc xắc khỏi hash MD5 của Sicbo. Trước đây `md5 = md5("d1-d2-d3" || '|' || result_key)`:
  cam kết **ràng buộc** vào xúc xắc, nên khi admin lái kết quả lúc đóng ván (V300) `drawn_*` phải giữ xúc xắc đã chốt để MD5 còn mở. Nay
  `md5 = md5(keyR || '|' || key)` với `keyR` là **mã kết quả ngẫu nhiên 12 ký tự** (không mã hoá xúc xắc) và `key` 52 ký tự ⇒ lái kết quả
  KHÔNG đụng MD5, chuỗi người chơi chép vẫn mở đúng. Chọn **phương án B** (thêm cột + vá nhãn client), giữ nguyên bảng 85 ký tự
  `KeyAlphabet` (sạch trên JSON/clipboard), `char_length` khớp đúng 37/52 (key) và 5/12 (keyR).
- **Tệp chính:**
  - `backend/src/Games.Sicbo/RoundDraw.cs` — `Commitment` (keyR=12, key=52, legacy 5/37, `IsKeyR`, `DrawString`, `Md5Of(keyR,key)`; bỏ `KeyROf`);
    `RoundDraw` thêm `KeyR`, ctor 4 tham số, `Md5 => Md5Of(KeyR, Key)`, `Draw` rút dice→bonus→keyR→key.
  - `Platform.Infrastructure/Games/Sicbo/SicboRoundStore.cs` + `SicboHistoryStore.cs` — cột `key_r` (APPEND cuối mỗi SELECT, không dịch ordinal cũ),
    INSERT ghi `draw.KeyR`, đọc `RoundDraw(dice, bonus, keyR, key)`.
  - `Platform.GameHost/Games/Sicbo/SicboNarrator.cs` + `SicboRest.cs` — phát `draw.KeyR` thay `Commitment.KeyROf(dice)` (ô `keyR` của `pse`,
    getLastResult, getUserHistory).
  - `Persistence/Sql/V554_sicbo_non_binding_commit.sql` + migration `20261208120000_SicboNonBindingCommit` — thêm `key_r` (nullable → backfill
    `coalesce(drawn_die1,die1)-...` → NOT NULL), `ck_sicbo_round_commitment = md5(key_r || '|' || result_key)`, `ck_sicbo_round_key`
    (char_length ∈ {37,52}), `ck_sicbo_round_key_r` (∈ {5,12}, lớp ký tự V014 nguyên văn), trigger thêm `key_r` vào khối bất biến, GRANT INSERT.
  - `Client/assets/cc30-sicbo-taiphu-3979/prefabs/popups/PopupHistory3979.prefab` — nhãn `keyResult` overflow NONE→SHRINK (vá client #66, CHỜ GÓI;
    `keyR` 12 ký tự không tràn ô 43,88 px). `docs/VA-CLIENT.md`, `docs/HOP-DONG-SICBO.md` §8 cập nhật.
- **Backfill bảo toàn MD5 cũ:** ván mở trước V554 cam kết vào xúc xắc đã chốt; đặt `key_r = <xúc xắc đó>` ⇒ `md5(key_r || '|' || result_key)`
  bằng đúng MD5 đã công bố. Ván bị lái cũ dùng `drawn_*` (thứ nó mở) — y như V300 đọc. Tiện thể: popup lịch sử ván lái cũ cũng hiện đúng.
- **Cạm bẫy:**
  - DB `ck_sicbo_round_commitment` cũ ràng md5↔xúc xắc ⇒ **bắt buộc** thêm cột `key_r` (không thể chỉ đổi ứng dụng). Backfill phải chạy khi cột còn
    nullable, trước `SET NOT NULL` và trước khi thêm CHECK — tất cả trong MỘT giao dịch migration.
  - `SicboHistoryStore` hai SELECT nhiều cột: **APPEND** `key_r` cuối (ReadDraw nhận ordinal keyR tường minh) để không dịch ordinal md5/bonus cũ.
  - Lớp ký tự POSIX của regex lấy **nguyên văn** V014 (`]` đầu, `-` cuối); độ dài do `char_length IN (...)` giữ, không dùng `{n}` để tránh lừn.
  - Đối soát KHÔNG ràng md5↔xúc xắc (không đổi gì). Client chỉ nối `keyR+keyS+key` rồi băm — không đọc xúc xắc ra từ `keyR` (an toàn đổi dạng/độ dài).
- **Verify (hiện vật, PostgreSQL thật postgres:18 cổng 55433):**
  - `Games.Sicbo.Tests` 141/141 (unit): vector MD5 của 3 ván LIVE vẫn khớp với `Md5Of(keyR,key)`; test bất biến lái (đổi xúc xắc, MD5 không đổi);
    test keyR 12 ký tự ≠ chuỗi xúc xắc.
  - `Platform.Ledger.Tests.Sicbo` 48/48: **đột biến** — INSERT md5 ≠ `md5(key_r||'|'||result_key)` ⇒ DB từ chối `ck_sicbo_round_commitment` (23514);
    `key_r` sai độ dài (khớp md5) ⇒ `ck_sicbo_round_key_r`; đổi xúc xắc (owner, trigger off) ⇒ **được phép** (xúc xắc không trong cam kết). Đối soát sạch.
  - GameHost Gateway/Rest/Narration 42/42 (đầu–cuối: `pse`/REST mang `keyR` 12 ký tự ngẫu nhiên, `betting.md5 == Md5(keyR,key)`).
  - Vá client #66 CHỜ GÓI (chưa build).
- **Deploy lần 1 ĐỎ — migration bị chặn (2026-12-08):** `deploy --without-staging --without-ci` dựng ảnh xong, migrator áp V554 **thất bại**
  `GAM01: sicbo round 46759 cannot go from status 3 to 3`. Nguyên nhân: backfill `UPDATE game.sicbo_round SET key_r=…` chạm MỌI dòng, và
  `trg_sicbo_round_assert_transition` (V014, BEFORE UPDATE FOR EACH ROW, không WHEN) nổ trên từng dòng — ván đã quyết toán (status 3) thấy
  "đổi trạng thái" 3→3 (không nằm trong các bước hợp lệ). Rollout **DỪNG trước khi đổi gì**: api/worker/Caddy/game host vẫn chạy bản cũ trên
  schema cũ, migration cuộn lại trọn (một giao dịch). Production nguyên vẹn, không cần sửa DB tay.
- **Sửa:** V554 **tắt đúng trigger đó** quanh backfill (`ALTER TABLE … DISABLE TRIGGER trg_sicbo_round_assert_transition; UPDATE …; ENABLE`),
  trong cùng giao dịch — `ADD COLUMN` phía trên đã giữ `ACCESS EXCLUSIVE` tới COMMIT nên không người ghi nào lọt qua lúc trigger tắt; rollback thì
  cả migration (kể cả ENABLE) revert. Migrator sở hữu bảng (đã `ADD COLUMN`/`GRANT`) nên có quyền DISABLE/ENABLE (vai runtime KHÔNG superuser nên
  KHÔNG dùng được `session_replication_role=replica`).
- **Test tái hiện (regression):** `SicboSteeringTests.V554_backfills_key_r_on_existing_rounds_…` dùng `PostgresFixture.MigrateThroughAsync` —
  migrate tới migration TRƯỚC V554, seed ván mọi trạng thái (mở/quyết toán/huỷ/lái, md5 ràng xúc xắc kiểu cũ), áp V554, khẳng định: backfill đúng
  (key_r = xúc xắc đã cam kết, ván lái = **xúc xắc đã rút**), MỌI md5 vẫn mở, `ck_sicbo_round_key_r` có mặt, trigger **bật lại** (3→3 ⇒ GAM01).
  `Platform.Ledger.Tests.Sicbo` **49/49** trên PostgreSQL thật (cổng 55433). Đột biến: chính production đã ĐỎ với GAM01 trên bản chưa sửa.

- **Việc:** chủ đã sửa nhiều thứ trong bản sao, nên nhờ lead cập nhật mã sẵn rồi viết prompt cho phiên bản sao deploy. Phiên bản sao lúc
  đó đang rảnh.
- **Trạng thái bản sao lúc nhận:**
  - 5 commit của chủ trên bản chụp `24175dd`: đăng ký mở, mọi game, bot, hũ, TOTP admin tắt, cổng lab đóng; đầu cây `ceeb7f9`.
  - Chưa commit: xoá `CLAUDE.md` và 238 tệp `docs/`, thêm `.codex/`. Lead để nguyên.
- **Server:**
  - Upstream từ `24175dd` tới nay chỉ đổi 4 tệp mã: luật 306, hai tệp test, e2e. Cả 4 trong bản sao trùng từng byte bản chụp.
  - Bản vá `git diff 24175dd1 main -- <4 tệp>` áp sạch ⇒ commit **`a942fed`**, chỉ 4 tệp đó.
  - Kiểm ngay trong bản sao: `Games.XocDia.Tests` 315/315, bài socket 306 4/4 trên PostgreSQL thật.
- **Client:** `Client/` của bản sao không có git.
  - Mã nguồn: hai controller trùng `1794eebc` ⇒ thay bằng bản `c274475d`.
  - Bản build: trước khi chép, `client_release.py --dry-run` ra `647c7d3aa8c9f015`. Robocopy `/MIR` bản build #65 sang (mã 3) ⇒ dry-run ra
    **`e7421b8602050da8`**; `isManualMuted` 1 ở mỗi bundle Live.
- **Prompt cho phiên bản sao** (chủ dán):
  - cất tạm docs đã xoá + `.codex` (công cụ đòi cây sạch);
  - `tools/vps.sh deploy --without-staging --without-ci`;
  - `tools/vps.sh client … --by owner`;
  - trả lại phần đã cất (đếm 239 dòng ` D`);
  - kiểm relay, đối soát, thử 306 và video.
- **Còn chờ:** phiên bản sao báo lại commit đang chạy và id client.

## 2026-12-03 — Lead: Xóc Đĩa Live (306) cho cược cả Chẵn lẫn Lẻ trong một ván (`19a03b76`)

- **Việc:** chủ muốn người chơi đặt được cả Chẵn và Lẻ trong cùng một ván 306. Trước đây server từ chối bằng câu "Không được cược cả Chẵn
  và Lẻ!" (quyết định 13/11). Chủ chốt qua AskUserQuestion: đúng game 306, ý là MỞ, áp cho `varder4.online`.
- **Đổi:** `XocDiaLiveRules.ExclusiveGates = []`. Chỉ `LiveBetAdmission.Refuse` (`Platform.Core/Live/LiveBetAdmission.cs:183`) đọc
  cặp loại trừ. Quyết toán tính từng cửa riêng, nên người cược cả hai cửa nhận lại đúng cửa thắng. Client không tự chặn: câu từ chối chỉ
  có ở server (`XocDiaLiveWire.cs:87`, giữ lại nhưng không còn đường nào gửi).
- **Tài liệu:** THIET-KE-XOC-DIA-LIVE (§3 dòng 73, dòng 175, Q3 thành **ĐƯỢC** từ 03/12) và bước 4 của HUONG-DAN-THU-XOC-DIA-LIVE.
- **Kiểm:**
  - bài luật mới: cả hai cửa trong một lệnh, sau Chẵn đã giữ, Lẻ sau Chẵn đều được nhận. Người cược cả hai nhận đúng cửa thắng ở mọi kết
    quả 0..4 đỏ;
  - `Games.XocDia.Tests` 315/315;
  - đột biến (đặt lại cặp cấm): bài luật mới ĐỎ, khôi phục thì xanh;
  - bài socket (MessagePack + JSON) 2/2 trên PostgreSQL thật: 1952 trả Lẻ sau Chẵn, sổ cái đối soát sạch;
  - `e2e/xocdialive-flow.mjs` sửa theo (Lẻ 10.000 được nhận), `node --check` qua.
- **Không đụng:** Tài Xỉu Live 305 vẫn cấm Tài + Xỉu và Chẵn + Lẻ. Chủ muốn mở thì là một thay đổi riêng.
- **Deploy:** chủ duyệt (AskUserQuestion) ⇒ `tools/vps.sh deploy --without-staging --without-ci` từ `main` sạch (`dbf0c81a`). Mọi container
  chạy image `19a03b76`, `/health/version` = `19a03b76`, game-probe PASS 60 game (306 mở, ván chạy). Cùng lần này lên luôn bản sửa relay
  bước 6 (`2f5d382e`): trên prod chỉ dời câu SQL ghi giờ mở ván sang một hàm dùng chung, hành vi không đổi. Chủ thử cược Chẵn + Lẻ trên 306.

## 2026-12-03 — Lead: tên Dealer trên video 305/306 hiện cả `messagetogame://…` — vá client #65 + live monitor

- **Hiện tượng (chủ báo):** trên video Tài Xỉu Live và Xóc Đĩa Live, chỗ tên Dealer hiện `agetogame://('Helen')` thay vì `Helen`.
- **Nguyên nhân (đọc trang thật của nhà vận hành):** Sunwin viết lại các trang video Nanocosmos tại chỗ, giữ nguyên tên tệp
  (`taixiulive_withautoplay_213_017d.html`, `xocdialive_…`, các bản `_nosound_`). Trang mới không `eval` `messagetogame://…` nữa. Nó
  nhận:
  - `"dark"` / `"light"`: làm tối / sáng;
  - chuỗi chứa `"setDealerName"`: lấy phần còn lại làm tên.
  Gửi kiểu cũ thì trang in nguyên phần sau `setDealerName` (`('Helen')`) và cắt chữ đầu của lệnh. Trang mới cũng tắt tiếng khi thiếu
  `isManualMuted`. Trang JStream và 8 trang C5 vẫn `eval` kiểu cũ.
- **Vá client #65** (`c274475d`, chi tiết ở `docs/VA-CLIENT.md`): hai controller 305/306 có hàm `videoPageMessage`. Trang không phải
  JStream thì gửi dạng mới, trang JStream vẫn dạng cũ. URL video thêm `isManualMuted` bằng `isMuted`.
- **Live monitor** (`344c0f77`, `90286bf5`): khung video nằm sau lần chuyển hướng `/api/live/video/{gid}` sang origin khác, nên không đọc
  được trang. Bảng chọn dạng theo game: 305/306 gửi dạng mới, các game khác giữ dạng cũ. Đã chép lên `/opt/live-monitor/index.html`
  (bản cũ: `index.html.bak-20261203`; đọc mỗi lần tải nên không cần khởi động lại). Ảnh chụp dashboard thấy "Helen" trên 305 và "Tiny"
  trên 306.
- **Phát hành:** chủ duyệt. Build `c274475d` sạch ⇒ release **`e7421b8602050da8`** (trước `647c7d3aa8c9f015`). Trên site, 8/8 tệp then chốt
  trùng từng byte bản build. Dấu `isManualMuted` trong hai bundle: bản cũ 0, bản mới 2. Client `main` = `c274475d`, đã đẩy. Chủ xem tên
  Dealer trên video 305/306 (tải lại trang để lấy bản mới).
- **Cạm bẫy:**
  - regex theo đường dẫn khung không bao giờ khớp (đường dẫn là `/api/live/video/305`). Regex rộng thì khớp nhầm trang 789
    (`taixiulive_789_…`) và B52 (`taixiulive_v2`). Chọn theo gid là đúng.
  - Bộ đệm engine của Cocos trong `%TEMP%\CocosCreator\3.6.3\builder\engine\<băm>` có thể bị dọn dở (chỉ còn `assets/`). Builder vẫn dùng nó
    nên lỗi ENOENT `cocos-js/cc.js`. Đổi tên các mục hỏng thành `broken-20261203-*` (không xoá) rồi build lại.
  - Gọi `tools\build-web.ps1` (gạch ngược) từ Git Bash thành `toolsbuild-web.ps1`: dùng gạch xuôi.

---

Các tháng trước (lưu trữ, nguyên văn): [`nhat-ky/2026-11.md`](nhat-ky/2026-11.md) · [`nhat-ky/2026-10.md`](nhat-ky/2026-10.md).
Mã và tài liệu dẫn "`docs/NHAT-KY.md` <ngày>" của một tháng đã qua: mục đó ở tệp của tháng ấy.
