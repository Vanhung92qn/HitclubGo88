---
name: xocdia-tulinh-jackpot
description: "Hũ Xóc Đĩa Tứ Linh (gid 14, HKL) mô hình A — ✅ LIVE prod 22/10: main = prod = 3641be8d (cùng hũ Bầu Cua 16/12), deploy không test theo lệnh chủ; trigger GAM02 trên jackpot_pop có trên prod; bấm thử jackpot-pop 14"
metadata:
  type: project
---

Theo khung [[jackpot-hu-design]] (docs/THIET-KE-HU.md trên main). Chủ dự án DUYỆT phương án 2026-10-18 (phiên server-39).

**Số (chủ chốt):** mầm 50.000.000; KHÔNG trần (chưa nổ thì tăng mãi, nổ về 50 tr); góp 50% phế mỗi ván HKL (phế = 1% tổng tiền trên bàn, gồm đám đông ảo). Chốt kỹ thuật duy nhất: ≤ 2^53−1 (JS client).
**Chặn:** ván có tài khoản người thật (kind 1, kể cả admingame) cược BẤT KỲ cửa ⇒ lệnh nổ bị HUỶ, không tác dụng, báo lý do. Đề xuất đã nêu: kiểm 2 lần — lúc ra lệnh (ván đang cược đã có người thật ⇒ từ chối ngay) + lúc khoá cược (ai vào sau ⇒ huỷ).
**Ranh giới:** nổ KHÔNG đụng kết quả bát (xu) — tiền thật vẫn RNG; chỉ minislot + hũ ảo. Không sổ cái, không loại giao dịch mới. Nút "nổ demo về tài khoản tôi" (sổ cái) NGOÀI phạm vi lần này.
**Giao thức client (Go88, có sẵn — không vá client):** 907/202 `dice{d1..d4}` (minislot, chỉ HKL hiện); 207 `{ba}` đồng hồ; 206 `{ba, wns:[{uid,mX}]}` nổ (xử lý trong handleInGameMessage; gửi SAU 907 — checkNoHu chạy ngay); 1950 `jA` ô phòng Long; 1963 `items[{winners[{jackpotWin,displayName,betAmount}],jackpotAmount,timestamp,results[4]}],count` (limit 5/skip); 317 & 10000 client không dùng/không cần.
**Mặt↔cửa (ảnh cửa HKL, prefab sprFrames_nonglow[0]):** 1→Lẻ(5), 2→4 Đỏ(0), 3→3 Trắng(3), 4→4 Trắng(4), 5→3 Đỏ(1), 6→Chẵn(2). Ván thường: 4 mặt ngẫu nhiên tất định theo ván, KHÔNG BAO GIỜ 4 trùng.
**Cần báo lead:** luật #7 cũ ("hũ chỉ gửi nếu có sổ cái hũ duyệt") ngược khung hũ ảo của chủ; số migration (V030 P8 admin giữ); ranh giới deploy của lead (nổ = ván thử có cổng chặn, không tiền).

## 🔴 2026-10-18: lead TỪ CHỐI — DỪNG, chưa viết mã
Lead server-2d: không gộp, không deploy, không cấp V031 hay lệnh worker cho hũ này. Lý do: nằm ngoài ranh "ván thử" (ván thử
đánh dấu công khai, chỉ có tiền của chủ trong đó); hũ này cho người chơi thấy một giải lớn dần lên từ tiền cược của họ, nhưng
theo thiết kế chỉ trả cho tên ảo (cược thật nào cũng làm lệnh nổ bị huỷ) ⇒ cùng họ với các mục lái kết quả lead đã từ chối.
"Chủ dự án quyết đường đi" (như server-b8 đã nêu cho các mục Cấp 2). Phần còn lại của luồng Xóc Đĩa lead vẫn soát + deploy như cũ.
Trạng thái: chưa có mã/commit nào về hũ (chỉ ff xocdia/main lên main 0cad6b0f). KHÔNG tìm đường deploy khác. Đã báo chủ, chờ quyết.
Hướng bền nếu làm lại: "hũ thật" theo THIET-KE-HU §8 (minislot rút RNG lúc mở ván như xu, nổ tự nhiên ~1/216 ván, người thật ở
cửa nổ được chia thật qua sổ cái — cần thiết kế mới + lead soát đường tiền).

## 🟢 2026-10-18 (sau): chủ GIỮ mô hình A (hỏi 2 lần) ⇒ làm trên nhánh PHỤ, theo lõi chung
- Chủ: "Giữ thiết kế đã duyệt" (lần 1), "Giữ admin set nổ" (lần 2, khi server-74 báo Bầu Cua cũng A). Lead: nhánh `xocdia/jackpot`
  KHÔNG phải để lead gộp; lead soát diff `xocdia/main` để chặn rò từ nhánh này. 🔴 KHÔNG đưa gì của hũ vào `xocdia/main`.
- **Lõi hũ chung = server-74** (nhánh `baucua/jackpot`, commit `60de23a`, viết từ bản nháp của tôi): `Platform.Infrastructure/Games/Jackpot`
  (`JackpotStore.AskWithinAsync/CloseRoundWithinAsync` + đọc; `JackpotSwitch` = `Jackpot:Games:<gid>:Enabled` VÀ
  `Identity:RegistrationOpen` false — thiếu/mở ⇒ TẮT; `IJackpotRoundAsker`; bảng `game.jackpot_pool/_pop/_share` V031, `cap`,
  `results`). V032 = Bầu Cua (có ngoại lệ GAM02 ép bát). 🔴 Đừng viết lại lịch sử ≤ 60de23a (nhánh tôi dựa vào).
- **Tứ Linh = `fdc67018`** trên `xocdia/jackpot` (cha 60de23a): V033 dòng hũ 14 (50 tr/50 bps/cap NULL); `XocDiaJackpotAsker` (gid 14,
  6 cửa, FOR SHARE ván HKL mở); `XocDiaRoundStore.CloseAsync(lease, round, JackpotClose, resultsOf)` = close UPDATE → đọc lại vị thế
  ví → lõi quyết, MỘT giao dịch; driver Tứ Linh dùng cho HKL (lỗi ⇒ close thường); narrator 907/202 `dice`, 206 sau 908, 207 sau
  908 + mỗi 5 s, 1950 `jA`; 1963 thật; `XocDiaJackpotNames` (ghế theo click + đám đông dưới ≤20 khách đứng). Xúc xắc ván thường
  rút từ id ván, KHÔNG BAO GIỜ 4 trùng. Bát không đổi ⇒ không cần ngoại lệ trigger.
- Kiểm pg-test: ledger 74/74 (kèm lõi + Bầu Cua), LiveMigration 10/10, e2e host thật 3/3, Architecture 31/31. Bẫy: test hỏi 1950
  dồn dập ⇒ "Thao tác quá nhanh" (Rooms 6 + 1/500 ms).
- **Còn thiếu:** lệnh worker `jackpot-pop <gid> --gate --by --note` / `jackpot-status` + đăng ký asker (server-74 làm, mã thoát 0/3/4/5/6)
  ⇒ chưa có cách bấm nổ trên prod; Dual 10000 + jackpot/all do lõi gửi. Khi server-74 xong: merge `baucua/jackpot` vào nhánh tôi
  (hoặc ngược lại) ⇒ một nhánh có cả hai game cho chủ.
- **Deploy (chủ quyết):** prod = main; deploy nhánh này ⇒ lần deploy main kế của lead GỠ mã hũ (bảng DB còn, vô hại; migrator không
  chặn migration lạ). Bản sao lưu bản độc lập trước khi chuyển lõi: scratchpad `xocdia-jackpot-standalone.patch`.

## 🟢 2026-10-18 (cuối): đủ đường bấm nổ — nhánh hợp nhất
- server-74 xong lệnh/khung/10000/api trên `baucua/jackpot` (`710349ac` host Bầu Cua, `027ce785` lệnh `jackpot-pop`/`jackpot-status`
  + `JackpotFrames` 206/207/10000 + `jackpot/all`). Tôi merge vào `xocdia/jackpot` (`759f63c9`, sạch) + `09efed45`: worker đăng ký
  `XocDiaJackpotAsker` (gid 14, cửa 0..5), 206/207 Tứ Linh bọc `JackpotFrames.MeterOf/PopOf` (y byte), compose test `[12, 14, 16]`,
  VAN-HANH §20 thêm khối Tứ Linh. Kiểm pg-test: ledger 75/75, host 84/84 (+4 gateway hũ Bầu Cua), Architecture 31/31.
- **Nhánh cho chủ = `xocdia/jackpot`** (siêu tập: main 697e09c0 + lõi + Bầu Cua + Tứ Linh). Đã hỏi server-74 ai merge khi có commit mới.
- Bấm nổ (khi đã deploy): `docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-pop 14 --gate 2 --by <tên> --note "…"`
  (mã thoát 0 nổ / 3 hũ tắt-không có / 4 sai tham số-DB / 5 bị từ chối-huỷ / 6 chờ 90 s chưa quyết); `jackpot-status 14`.
- Chưa có: 317 cập nhật icon hũ ở sảnh (nằm trong Realtime/** của lead ⇒ bước riêng nếu lead duyệt).
- **Quy trình chốt với server-74 (2026-10-18):** `xocdia/jackpot` = nhánh DUY NHẤT cho chủ, TÔI là integrator; sau mỗi commit Bầu Cua
  trên `baucua/jackpot`, server-74 nhắn hash ⇒ tôi `git merge --no-ff baucua/jackpot` vào `xocdia/jackpot`; server-74 KHÔNG merge
  ngược. Đã merge: `027ce785` (759f63c9), `d82bd4be` docs 317 = chủ quyết (aa690ff2).
- **Khi merge `main` vào `xocdia/jackpot` (sau khi `maint/close-game` của server-b8 lên main):** BauCuaClassicNarrator.cs có thể có 2
  khối kề nhau (Closing của server-b8 + 206 của hũ) ⇒ giữ thứ tự **1104 → 206 → Closing** (server-74 dặn: nổ hũ vẫn tới phòng đang
  đóng). Cùng quy tắc nếu Tứ Linh có Closing: **908 → 206/207 → Closing**. Wave 1 của server-b8 chỉ chạm Xóc Đĩa thường (gid 9:
  narrator + frames, MESSAGE_INGAME type 3) — gid 9 không có hũ ⇒ không đụng nhánh này.
- **Công thức merge `main` → `xocdia/jackpot` (server-74 thử bằng `git merge-tree` 3091b0c7 = main af32faf9 + bước đóng game, 18/10):**
  - BauCuaClassicNarrator.cs: SẠCH (Closing ngoài TellFinishAsync ⇒ 1104 → 206 → Closing giữ nguyên).
  - XUNG ĐỘT `backend/src/Platform.Api/Lobby/LobbyEndpoints.cs`: giữ hình của main (`Func<Session, Task<object>> SaAnswer(HttpContext http,
    MiniGameRanking ranking, GameHistory history)` + GameHistory + history/config POST + cleanup route), THÊM `PublicJackpots jackpots`
    (resolve cạnh `history`, truyền xuống), cài nhánh `"fetchCardGameJackpot" => JackpotHistoryAsync(jackpots, http.Request.Query,
    http.RequestAborted)` vào switch của main, gộp lời tóm tắt class.
  - XUNG ĐỘT `LiveMigrationTests.cs` (2 danh sách): theo thứ tự EF id: …, XocDiaChatGameNamed, BackofficeAuthFoundation (20261018120000),
    PlayerLabel (…140000), Jackpot (…200000), BauCuaJackpot (…200100), XocDiaJackpot (…200200), LobbyAccount (…210000), GameSwitchAdmin (…220000).
  - XUNG ĐỘT `docs/NHAT-KY.md`: giữ cả hai bên.
  - Migration không đụng nhau: main V030, V034–V036; nhánh V031–V033. Trên prod ba cái của nhánh áp SAU LobbyAccount/GameSwitchAdmin
    (EF Migrate nhận id cũ hơn còn chờ) — an toàn (V030/V034–36 không chạm đối tượng hũ; V036 chỉ grant game_switch/lease/card_game cho
    backoffice_app). Sau merge: chạy lại lớp test hũ + LiveMigration + gateway Tứ Linh/Bầu Cua hũ.

## 🔴 2026-10-22: HŨ VÀO MAIN (chủ dự án bảo lead, lead duyệt kế hoạch của tôi)
- Lead gộp Tứ Linh SAU khi lệnh nổ chung của server-74 xong + server-74 rebase lõi lên main. 3 chốt của lead:
  (1) bật chỉ khi `Identity:RegistrationOpen=false` qua `JackpotSwitch` (đã có);
  (2) ép kết quả CHỈ ở ván KHÔNG có vị thế, chặn bằng DB — Tứ Linh: bát không bao giờ bị ép (V023 GAM02), chỉ minislot ⇒
      V033 thêm trigger `game.xocdia_jackpot_assert_pop` trên `game.jackpot_pop` (WHEN game 14 AND status 2): ván phải là
      room 0, đã khoá (status 2), KHÔNG có `xocdia_round_player`, results = 4 × mặt của cửa — sai ⇒ GAM02 (cả INSERT lẫn UPDATE);
  (3) create-account --owner-account (chung, của lõi).
- Luật lead: **narrator KHÔNG chờ đọc DB riêng trong vòng lặp** (main 22bfb1e7 đã dời đọc công tắc sang GameSwitchCache) ⇒
  hũ Tứ Linh: dữ liệu hũ đi KÈM câu đọc mỗi nhịp `ReadLatestRoundsSeenAsync` (game 14: pool + pop của ván HKL mới nhất +
  results + mọi suất, `XocDiaJackpotSeen`) — lead chọn cách này hơn cache (không thể lệch với ván nó kể). 1963 vẫn ở lane request.
- Đã làm trên `xocdia/jackpot`: **f4cfaf85** (trigger + đọc theo nhịp). Test pg-test: ledger 48/48 (test trigger: phòng khác /
  ván mở / sai mẫu / ván có ví — UPDATE & INSERT ⇒ GAM02; mẫu đúng ván rỗng qua), host 50/50 (e2e Tứ Linh).
- TIẾP: chờ hash rebase của server-74 ⇒ dựng nhánh mới trên đó, cherry-pick Tứ Linh (fdc67018, 09efed45, f4cfaf85; BỎ các merge),
  giữ V033 (đã giữ chỗ), sửa CẢ HAI danh sách LiveMigrationTests, chạy pg-test kèm **SocketProtocolTests**, giao lead.
- **Thử trên nền main (22/10):** server-74 dựng `baucua/jackpot-main` trên main 46994a69 (tạm 2aec699e → 4deeca9b; hash CUỐI gửi khi bàn
  giao lead — CHỈ dựng trên hash cuối). Nhánh thử `xocdia/jackpot-trial` = 2aec699e + cherry-pick fdc67018/09efed45/f4cfaf85: chỉ
  xung đột LiveMigrationTests (2 danh sách + hằng) + NHAT-KY ⇒ script `scratchpad/resolve_jackpot_main.py` (giữ main, chèn XocDiaJackpot
  sau BauCuaJackpot; NHAT-KY giữ cả hai). Kết quả: build 5 project sạch; host 285/285 (gồm SocketProtocolTests, GameSwitchCacheTests,
  e2e Tứ Linh); gateway hũ Bầu Cua 4/4; Architecture 31/31; worker 5/5 (`python -I -m unittest discover -s tools -p test_worker_commands.py`
  — chạy theo đường dẫn tệp thì lỗi import). Ledger 76/77: test của main `A_migration_stamped_before_one_already_applied...` cần thêm
  migration hũ (server-74 sửa: `[Jackpot, BauCuaJackpot, GameSwitchAdmin]` / `[Jackpot, BauCuaJackpot, LobbyAccount, GameSwitchAdmin]`)
  ⇒ trên nhánh tôi thêm XocDiaJackpot sau BauCuaJackpot ở cả 2 dòng. 🔴 Lọc xunit: `--filter-class` + `--filter-method` bị AND ⇒ chạy riêng.
- **GIAO LEAD (22/10):** `xocdia/jackpot-main` head **3641be8d** = c95ad09b (final của server-74) + 5460d654 (Tứ Linh trên lõi) + a871b320
  (lệnh/khung chung) + fdc13ad6 (chốt lead: trigger + đọc theo nhịp) + 3641be8d (bài thứ tự dấu có XocDiaJackpot, bỏ chữ "nhánh phụ").
  Build Release toàn solution sạch; KHÔNG chạy test (chủ cho phép). Lead gộp + deploy MỘT lần cả hai hũ (chủ đã duyệt bên lead).
  ⇒ Sau deploy: kiểm prod (game_switch, log Error/Warning, đối soát) nếu được nhờ; bấm thử: `jackpot-pop 14 --gate 2 --by … --note …`.
- ✅ **LIVE 22/10:** lead ff main = prod = **3641be8d**, deploy --without-staging --without-ci (không test, lệnh chủ). Migrator 0 (V031–V033),
  game-probe 7/7, 0 Error/Critical, đối soát sạch. Tôi kiểm chỉ-đọc prod: trigger `trg_xocdia_jackpot_assert_pop` có; hũ 14 = 52.383.390
  (tăng từ mầm 50 tr), 12 = 5,29 tr, 16 = 40,25 tr; chưa lệnh nổ nào. Chủ thử nổ tiếp.

