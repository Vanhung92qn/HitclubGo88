# Kế hoạch dọn mã chỉ-Sunwin khỏi HitclubGo88

**Trạng thái: ĐÃ DUYỆT (chủ dự án, 2026-12-17) theo cả bốn khuyến nghị ở mục 6** — DB phương án A; giữ 302/327/2305/2306; bỏ
407/13/218/slot cc30/420; các làn game làm tiếp ở bước 0–2, dừng ngắn ở bước 3–4. Kèm lời dặn của chủ: kiến trúc đã chốt thì làm
cho chuẩn, code sạch, không thành bãi rác — thành mục 9 (trạng thái cuối) và bước 6.

**Sửa sau duyệt (chủ, 2026-12-17): soát trùng trước khi xoá — mục 10.** Game Sunwin gần giống một game có trên client Hitclub/Go88
thì giữ để sửa luật thành bản cổng; không đáng thì bỏ, tham khảo ở `C:\Sunwin` hoặc tag `truoc-don-sunwin`. Thay khuyến nghị "bỏ hết"
ở mục 6 câu 3. Đã đổi: 407 và 420 giữ; 507 giữ phần họ, bỏ dây Dual.

- Soạn 2026-12-17 trên main `f3534b52`. Một agent soạn (chỉ đọc), lead soát và sửa (mục 8).
- Bản kiểm kê làm đầu vào: `docs/soat/KIEM-KE-SUNWIN-2026-12-17.md`, đọc ở `745c2641`. Từ đó tới main hiện tại chỉ thêm một mục nhật ký.
- Quyết định gốc (chủ dự án, 2026-12-17): HitclubGo88 làm "như Sunwin", tức một sản phẩm riêng cho Hitclub + Go88, không còn kiến trúc nhiều cổng.
  - Game hai bên cùng có: sửa cho cổng.
  - Mã Sunwin mà cổng đang chạy thật thì giữ và dùng lại: Live qua relay, Poker 6, Tài Xỉu 100, Mini Poker 199, Trên Dưới 206.
  - Game chỉ Sunwin có: bỏ hẳn.
  - Chỗ Hitclub khác Go88: giữ làm công tắc của cổng.
- Đường dẫn tính từ gốc repo; `src/` nghĩa là `backend/src/`.

---

## 1. Mục tiêu và phạm vi

Sau đợt dọn, repo chỉ còn sản phẩm Hitclub + Go88: một dây (Simms JSON đời B), 34 game, Live nhận qua relay. 46 gid chỉ Sunwin có bị bỏ hẳn (mã, test, tài liệu, bảng DB) — ước khoảng 2 060 tệp / 333 000 dòng. Suốt quá trình, hai cổng luôn chạy được và Sunwin (`C:\Sunwin`) không bị chạm.

**Cách đếm gid.** Gộp mọi `INSERT INTO game.game_switch` trong `src/Platform.Infrastructure/Persistence/Sql` ra 80 gid: 34 giữ, 46 bỏ. Con số "khoảng 60 gid Sunwin" nói trước đây là 46 gid bỏ cộng 14 gid nguồn Sunwin được giữ. Đối chiếu lại trên DB thật ở bước 0.2.

| Vùng | Giữ | Bỏ |
|---|---|---|
| Game giữ nguyên bản Sunwin (14) | 6, 100, 199, 206, 302\*, 313, 320, 321, 322, 323, 324, 327\*, 328, 435 | — |
| Bản riêng của cổng (20) | 2001, 2002, 2004, 2005, 2007, 2008, 2009, 2012, 2100, 2202, 2204, 2303, 2305\*, 2306\*, 2400\*, 2415\*, 2422, 2506, 3001, 3012\* | — |
| Game bỏ (46; mục 10 rút 407, 420 ra) | — | 1 2 4 5 7 8 9 12 13 14 16 · 202 204 205 217 218 219 · 303 305 306 325 329 · 330 333 · 400 402 404 407 408 · 411 412 415 418 420 421 422 426 427 429 431 432 433 · 501 506 507 508 |
| Họ trở nên rỗng | — | Bỏ trọn họ, kể cả project `Games.*` và test: SunRong, Qilin, Xeng, Chan, CoUp, Blackjack. Bỏ gốc Keno (họ còn TwentyOfEighty). Bỏ Poker/Aof và `PokerTableStore*` |
| Họ còn, bỏ một số bản | Gốc Sicbo/Baccarat/RongHo/Roulette mà Live dùng (bản kiểm kê, mục 6.2). Slots: 199, 2202, 2204, PickBonus. XiDach: 2422 + bảng `xidach_*`. Aviator 2506. BanCa 2400. LoDe 302, 2303. XocDia 2009, 321, 2306. BauCua 2012, 3012, 323 | Các bản Sunwin trong các họ đó |
| Socket | `SimmsJson*`; MessagePack (Bắn Cá 2400 và bot bài cần); cửa `Games/Cc30` (2422 dùng); `Games/House` (2009, 2012 dùng) | `Sunwin*Dialect`, `TaiXiuClassicSunwinWire`, `VoltaClassicSunwinWire`, `ZoneCommands.ForHost`, `HouseSocketPaths.From`, `Games/Dual`, `SunwinSlots`/`SunwinTables`, `TableWireKind` |
| REST | `SimmsJsonApiModule`, `SignupLimiter` | ClientConfig, `/id`, Lobby, Paygate, các trang Live của Sunwin, `Lobby/GameHistory.cs`, `HistoryRounds.cs` |
| Live | Phía nhận relay: `LiveRelayClient`/`Applier`/`Contract`/`Games`, `LiveRoundStore`, `LiveTokenVault`, `VoltaMatchStore`, `Money/`, `Chat/`, `C5GenerationBTables`, `LiveFakeFeed`. Feed Hit: câu hỏi 2 | Phía nguồn: feed Sunwin/C5/Volta, chế độ Upstream, `LiveTokenBroker`, `LiveSunwinPopRecorder`, bộ phát relay, `backend/tools/live-monitor`, `live-bringup`, `deploy/live-monitor` |
| Admin | Trang của 34 game; vỏ admin, người chơi, tiền | 13 trang Sunwin trong `web/src/gamePages.tsx`, `Admin<Họ>Endpoints`, các Map trong `AdminGameEndpoints.cs`, ảnh trong `aw-public`, cờ `portalGame`, `AdminPortalGameEndpoints` |
| Triển khai | `compose.portal.yml` (gộp thành một compose), `deploy/portal/Caddyfile`, `portal.sh`, `relay-role.sh`, `compose.relay.yml` | `deploy/caddy`, `compose.staging.yml`, `compose.bench.yml`, `deploy/client`, `deploy/live-monitor`, nhánh chết của `tools/vps.sh`, script Sunwin trong `deploy/scripts` (soát từng tệp) |
| Công cụ, e2e | `genb-*`, `doc_refs`, `protected_paths`, `service_tags`, `client_release --portal`, game-probe | `src/Platform.LoadGen`, script và test tải, các `tools/*-diff` đọc client Sunwin, e2e client Sunwin (khoảng 237 tệp). e2e admin: chuyển sang cấu hình hitclub |
| Tài liệu | `docs/cong/**`, thiết kế các họ giữ, nhật ký | Hợp đồng/thiết kế/hướng dẫn thử của game bỏ, `docs/cong/sunwin`. Hợp đồng dây Sunwin của họ giữ chuyển vào `docs/lich-su/` |
| Test, golden | Golden `*.hitclub*.txt` | Bốn golden `*.sunwin*.txt`; test của game bỏ; test dây Sunwin của game giữ (sau bảng phủ ở bước 3.1) |

\* = công tắc đang đóng.

**Live: cổng là phía nhận relay (đã kiểm).**
- Worker cổng tắt mọi nguồn nhà cung cấp (`deploy/compose.portal.yml:106-118`).
- `portal.sh` gắn `compose.relay.yml` khi `.env` có `LIVE_RELAY_URL`. File đó đặt `Live__Mode: "Relay"`.
- Hiện vật 16/12 trong nhật ký: 13 game có `max(session_id)` trùng Sunwin.
- **Nguồn ở stack Sunwin không lọc theo game.** `LiveRelayEndpoints.cs:65` chỉ đọc `after`; `LiveRelaySource.cs:98` đọc mọi dòng `live_round`. Vì vậy cổng vẫn nhận ván 305/306/325/329 sau khi đã bỏ các game đó (rủi ro R1).

---

## 2. Các bước

**Chuẩn xanh [X] cho mọi bước:**
- **[X1]** `dotnet build --no-incremental` 0 cảnh báo, 0 lỗi.
- **[X2]** `dotnet test --no-build`: 0 bài đỏ. Ghi số bài trước và sau; phần giảm phải khớp với phần đã bỏ.
- **[X3]** Golden `.hitclub*` của gamehost, api, worker: diff chỉ là dòng `-` của khối bị bỏ. Lead ghi lại golden trong commit riêng.
- **[X4]** `RetiredNamesTests` (bước 0.5) xanh.
- **[X5]** Deploy hitclub trước, go88 sau. Mỗi cổng:
  - `/health/version` trả đúng commit;
  - game-probe PASS, và số game bằng `count(*)` của `game.game_switch`, đúng tập dự kiến;
  - `reconcile` sạch;
  - `python -B tools/doc_refs.py` sạch.
- **[X6]** Sunwin không bị chạm: `StartedAt` của các container Sunwin và `/health/version` của Sunwin giống hệt trước và sau.

### Bước 0 — chuẩn bị (không đổi hành vi)

| # | Việc | Kiểm bằng hiện vật |
|---|---|---|
| 0.1 | Đặt tag `truoc-don-sunwin`. **Không sao lưu** (chủ chốt 11/12). Lưới chặn gồm: tag, số đếm ở 0.2, và thử migration trên bản chép DB cổng trong container test (bước 4) | Tag tồn tại trên origin |
| 0.2 | Đọc hai DB cổng (chỉ đọc). Với 46 gid bỏ: công tắc đóng, 0 ván ở mọi bảng của game. Với `ledger.account` thuộc các loại chỉ Sunwin (21, 24, 25, 27, 60, 63, 64, 65, 67, 68, 69, 70, 71): số tài khoản, tổng số dư, số bút toán. Thêm `jackpot_pool`, `crowd_pool`, `bot_game_settings`, `slot_pool`, `cc30_slot_pool`, `card_game`, `report.slot_day*`, `live_*` của 305/306/325/329 | Ghi vào nhật ký. Có tiền khác 0 thì **dừng**, lập plan rút qua sổ cái (host cổng dựng driver mọi game từ 16/12 nên chưa chắc bằng 0) |
| 0.3 | **Lọc ở phía nhận relay.** `LiveRelayApplier` bỏ qua dòng của gid không có trong `LiveFakeFeed.Games`, đếm và ghi log, không ghi DB | Test PostgreSQL thật với bộ thay đổi có dòng 305: 0 dòng 305 được ghi, game khác vẫn ghi, con trỏ vẫn tiến. Đột biến bỏ bộ lọc + thu hẹp CHECK ⇒ đọc lại mãi (đỏ) |
| 0.4 | `doc_refs.py`: danh mục game = gid được chèn trừ gid có `DELETE FROM game.game_switch` | Đột biến: xoá một gid mà README còn dòng ⇒ exit 1 |
| 0.5 | Bài kiến trúc `RetiredNamesTests`: tên kiểu và thư mục đã bỏ đếm 0 trong `backend/src`, và bài phải thấy một tệp biết trước. Mỗi gói sau thêm tên của mình vào danh sách | Đột biến: thêm lại một tệp mang tên đã bỏ ⇒ đỏ |
| 0.6 | Lead cấp trước số V730–V739 và dấu EF cho từng gói | Ghi trong nhật ký |

0.3 phải lên **cả hai cổng** trước gói 2G.

### Bước 1 — dời phần nền dùng chung vào họ của cổng (chỉ đổi tên/chỗ, hành vi giữ nguyên)

| # | Phần nền | Người dùng | Đích |
|---|---|---|---|
| 1.1 | `XocDiaClassic{Away, Options, BotChatter, Driver, Version, VirtualTable, TableOptions, Tables}` | `Games/XocDia/SevenGates/*` | Tầng họ hoặc SevenGates |
| 1.2 | `LoDeSieuTocRest`, `LoDeSieuTocAnalytics`, `LoDeRateConverter`, `CategoryName` | `Games/LoDe/Md5/LoDeMd5Rest.cs` | Tầng họ LoDe |
| 1.3 | `BauCuaClassicWire.Chips`; `BauCuaJackpotPopShown`/`WinnerShown` (khai ở wire LocThu) | `BauCuaFourReelsWire.cs`, `BauCuaJackpot.cs` | `Protocol/BauCua` (tầng họ) |
| 1.4 | `LightBombsRules.OtherRounds`, `.Prices` mà bot Tiến Lên dùng | `Games.TienLen/ExpertBrain.cs`, `SightSearch.cs` | Hằng ở tầng họ, giữ giá trị |
| 1.5 | Bảng phiên bản `SlotMachine.cs`, `BanCaRules.All`, `AviatorVersions` | — | Một dòng mỗi bản, để bỏ một bản = xoá một dòng |

Chạy hai làn song song: X làm 1.1–1.3, Y làm 1.4–1.5.
→ Kiểm: [X1–X5]. Golden chỉ được đổi tên kiểu, không thêm hay bớt dòng. Chạy thêm test bot Tiến Lên, e2e `genb-local` (pha xocdia-wire) và 2303.

### Bước 2 — gỡ game chỉ Sunwin, mỗi gói deploy riêng

**Mỗi gói gồm:**
- Mã của gói ở mọi tầng: luật, gamehost, protocol, infra, đối soát, backoffice, admin (C#, web, ảnh), worker, test, e2e, tools, docs.
- Một dòng đăng ký ở mỗi chỗ:
  - `Platform.GameHost/Program.cs`, `Platform.Admin/Program.cs`, `Platform.Worker/Program.cs`;
  - `AdminGameEndpoints.cs`, `gamePages.tsx`;
  - `ReconciliationCatalog.cs`, `LedgerCompactor.cs`, `JackpotPopCommand.cs`;
  - `docs/README.md` mục 3.
- Một migration **xoá công tắc**: xoá hàng `game.game_switch`, các hàng có khoá ngoại tới nó, và hàng `game.lease` của các gid đó, cùng một giao dịch
  (lead chốt 17/12 theo làn 2A+2B: còn lease mà mất công tắc thì phép kiểm `GameHasItsSwitch` làm `reconcile` bẩn; driver ở host màu cũ mất
  hàng lease thì tự nhả, không mở ván). Chỉ chạy khi 0.2 cho 0 ván chưa quyết toán của các gid đó. Test trên DB có dòng (seed cả lease);
  đột biến bỏ câu xoá lease ⇒ `GameHasItsSwitch` báo vi phạm.
- Bộ đối soát riêng của game bỏ khỏi `ReconciliationCatalog`; các loại tham chiếu/tài khoản của nó vào danh sách `RetiredKinds` của
  `ReconciliationClaimsTests` (bài kiểm "tập loại không ai nhận == đúng RetiredKinds"); bước 4 xoá danh sách cùng các thành viên enum.
- Mục NHAT-KY của gói có bảng **"để lại cho bước 4"** (file:dòng + lý do): SQL trong C# còn đọc bảng/hàm DB chưa drop (`GameSwitchStore.StatusSql`,
  nhánh mồ côi/escrow của nén sổ, danh sách chủ hàm DEFINER…). Bước 4 làm theo các bảng đó.

**Mỗi gói KHÔNG làm** (dồn cả vào bước 4):
- không drop bảng;
- không đụng schema `ledger`;
- không xoá thành viên enum `AccountKind`.

Lý do:
- game-probe đòi mọi game có hàng công tắc phải đang giữ lease, nên bỏ driver mà còn công tắc thì probe đỏ; vì vậy công tắc đi cùng gói.
- Game không có hàng công tắc thì không mở ván, nên host màu cũ trong lúc đổi màu vẫn an toàn.
- Bảng còn thì các hàm nén SQL không gãy.

→ Kiểm: [X1–X6]. Thêm: `SELECT game_id FROM game.game_switch` ra đúng tập dự kiến; e2e `genb-local` của game cổng cùng họ.

| Gói | gid | Ghi chú |
|---|---|---|
| 2A | 501, 508, 404 | Họ rỗng; 501/508 là `IDualGame` |
| 2B | 408, 402, 13 | Kèm `ChanVoidCommand`, `ChanWorkerModule`, `AdminChanEndpoints` |
| 2C | Slot cc30 (10 gid), 202, 204, 205, 217, 218, 219 | Bỏ `Cc30SlotsModule`; **giữ** cửa `Games/Cc30` (2422) |
| 2D | 426, 415 (gốc Keno), 422 | Bảng `xidach_*` và `XiDach.tsx` giữ cho 2422 |
| 2E | 427, dây Dual của 507 | Tách gốc họ, giữ kiểu Live dùng. 407, 420 giữ; 507 giữ luật + kho ván + tiền của họ (mục 10) |
| 2F | 16, 12, 14, 9, 303, 506 | Sửa registry Dual/House. 400 sang bước 3.5 |
| 2G | 305, 306, 325, 329 + mã phía nguồn Live | **Chỉ sau 0.3.** `LiveJackpotStore.Games` còn {324, 327}. Bỏ bốn gid khỏi `LiveRulesCatalog`, `LiveGameCatalog`, `LiveBettingOptions`, `LiveFakeFeed` và dòng 329 ở `compose.relay.yml`. Bỏ đăng ký worker và `LiveRelayApiModule` |

Các biến thể bài 1/2/4/5/7/8 sang bước 3, vì `SunwinTables` còn trỏ tới chúng.

### Bước 3 — chỉ còn một dây

| # | Việc |
|---|---|
| 3.1 | **Test trước.** Đổi mặc định cổng của factory test sang `hitclub`; hôm nay để trống nghĩa là sunwin. Lập **bảng phủ**: mỗi bài đang chạy trên dây Sunwin của game giữ ứng với bài đời B nào; bài chưa có thì chuyển sang. Ghi bảng phủ vào nhật ký |
| 3.2 | GameHost: bỏ `AddSunwin`, dây/phương ngữ `Sunwin*`, `Games/Dual`, `ZoneCommands.ForHost`, `HouseSocketPaths.From`, nhánh `TableWireKind.Sunwin`, biến thể bài 1/2/4/5/7/8 (kèm migration xoá công tắc) |
| 3.3 | Api: `RestDialects` chỉ còn SimmsJson. Song song được với 3.2 |
| 3.4 | Các lớp Portal theo mục 4 |
| 3.5 | Bỏ Bắn Cá Thiềm Thừ (400) cùng dây Sunwin, vì mỗi phương ngữ socket phải có một `IBanCaDialect` và dây Sunwin đăng ký 400 (`backend/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs:208`; `BanCaHosting.cs:37/71/86` đọc game và dây Bắn Cá từ đó; lead chốt 17/12). Cùng gói: migration xoá công tắc 400; nhánh khoá `banca:seed` của 400 (`BanCaSessionStore.cs:2952-2954, 2961`); e2e `banca-token-*`; các bài GameHost và Ledger của 400. Phòng ếch và súng vàng vẫn để bước 4 |

→ Kiểm: [X1, X2, X4–X6]. **Ba golden `.hitclub` không đổi một dòng nào ở 3.2–3.4**: bỏ dây Sunwin không được đổi thành phần của host hitclub. Thêm:
- xoá golden `.sunwin`;
- `grep -ri sunwin backend/src` chỉ còn mục trong danh sách cho phép;
- `genb-local` chạy đủ các pha.

### Bước 4 — database

Theo phương án A (chủ chọn 17/12, mục 3).

- **Dữ liệu cấu hình của gid đã gỡ dọn ở đây, một lần** (lead chốt 17/12 theo làn 2D): bước 0.2 đếm khoảng 3 800 dòng ở 31 bảng. Các gói
  bước 2 để nguyên các dòng đó và phần mã đọc chúng, ghi vào bảng "để lại cho bước 4". Ví dụ `game.bot_game_settings`: bảng có
  phiên bản, chỉ chèn thêm; bỏ gid khỏi `CrowdDay.SeedPeak` khi phiên bản đang chạy còn hàng của nó thì `CrowdUses.Problems` báo lỗi và
  `BotSettingsCache` từ chối cả phiên bản, bot MỌI game ngừng nhận cài đặt. Vì vậy bước 4 chèn một phiên bản mới bỏ mọi gid đã gỡ,
  cùng một deploy với việc bỏ các mục `CrowdDay` của chúng (tên khách ảo xếp lại một lần).

### Bước 5 — triển khai, công cụ, tài liệu (hai làn)

- **5.1 Triển khai:**
  - Gộp `compose.yml` + `compose.portal.yml` thành một compose của cổng.
  - `portal-guard` thôi đọc Sunwin từ checkout này.
  - Bỏ `deploy/caddy`, staging, bench, client, live-monitor, và phần kiểm Caddyfile Sunwin trong `ci.sh`.
  - Viết lại `DeployConsistencyTests`.
  - → Kiểm: `compose config` trước và sau giống nhau ở mọi khoá cổng dùng; [X5]; [X6].
- **5.2 Công cụ:** bỏ nhánh chết của `vps.sh`, LoadGen, script và test tải, các `*-diff` của Sunwin.
  - → Kiểm: `ci.sh` chạy hết `tools/test_*.py` xanh.
- **5.3 Tài liệu:**
  - `CLAUDE.md` (mở đầu, §0, ví dụ gid ở §2, ngoại lệ Live, §7, §9) — chủ duyệt văn bản;
  - `docs/README.md` mục 3 thành danh mục game của cổng;
  - `docs/cong/README.md`.
  - → Kiểm: `doc_refs` sạch.

### Bước 6 — đóng sổ: đạt trạng thái cuối ở mục 9 (một làn, sau bước 5)

Mục đích: mọi thứ của thời "nhiều cổng / nhiều dây" phải biến mất, không chỉ phần chỉ-Sunwin.

| # | Việc | Kiểm bằng hiện vật |
|---|---|---|
| 6.1 | Đổi tên các khái niệm chỉ có nghĩa khi có nhiều dây: thư mục và namespace `Dialects`, tiền tố `SimmsJson*`, `GenerationB*`/"đời B". Tên mới lấy theo khái niệm game (tra `docs/THUAT-NGU.md`, thêm dòng mới). Một commit đổi tên thuần, không đổi hành vi | Golden chỉ đổi tên; build và test giữ nguyên số bài |
| 6.2 | Comment trong mã nói mã LÀM GÌ BÂY GIỜ, không kể lịch sử ("Portal patch", "lead 14/12", "trước đây Sunwin…"). Lịch sử nằm ở nhật ký và git | Danh sách cho phép rỗng hoặc có lý do từng dòng; `RetiredNamesTests` thêm các cụm từ đã nghỉ |
| 6.3 | Không để lại vật thừa: cờ cấu hình không ai đọc, interface một bản cài, lớp bọc tương thích, tệp không ai tham chiếu, test chỉ còn kiểm thứ đã bỏ | Bài kiến trúc liệt kê thứ không ai tham chiếu (đếm, đòi thấy một mục biết trước) |
| 6.4 | `CLAUDE.md` và `docs/README.md` viết lại cho MỘT sản phẩm Hitclub + Go88; tài liệu của thời cũ vào `docs/lich-su/` với một dòng nói vì sao. `docs/THUAT-NGU.md` bỏ một lần dòng của mọi game đã bỏ ở bước 2 (bước 2 giữ chúng) | `doc_refs` sạch; chủ duyệt `CLAUDE.md` |

---

## 3. Database: phương án A hay B

| | **A — giữ lịch sử migration, thêm migration xoá** | **B — baseline mới, dựng lại DB hai cổng** |
|---|---|---|
| **Dữ liệu đang có** | Giữ hết: admin + TOTP, `admingame` 100 000 000 xu, 450 bot, 25 002 đám đông, 27 công tắc mở, núm bot/hũ, lịch sử từ 16/12 | Mất hết, phải làm lại: admin + quét TOTP lại, `admingame` + cấp xu qua sổ cái, bot/đám đông/quỹ, mở lại 27 công tắc, chỉnh lại núm. Hai cổng phải dừng |
| **Repo** | Khoảng 78 tệp SQL + 156 tệp EF của Sunwin ở lại mãi mãi (DB mới và DB test phát lại lịch sử) + một migration xoá | Một baseline; bỏ được khoảng 966 tệp migration |
| **Enum sổ cái** | Xoá 13 hàng `ledger.account_kind` sau khi 0.2 chứng minh 0 tài khoản; xoá enum cùng commit. Bài so enum với DB tiếp tục canh. Hằng `LedgerReferenceKind`: xoá và ghi danh sách số đã nghỉ, không bao giờ dùng lại | Baseline chỉ có các mã giữ |
| **Hàm SQL nén / báo cáo** | Viết lại 5 hàm, bỏ nhánh bảng Sunwin: `compactable_rounds`, `compact_rounds`, `overdue_rounds`, `sweep_orphan_escrows`, `report.round_positions`. Đây là **đường tiền**: soát đối kháng 2 vòng | Cũng phải viết 5 hàm đó, **cộng** chép đúng mọi trigger, vai trò, `SECURITY DEFINER`, GRANT, default privileges của khoảng 320 migration |
| **Phần DB còn lại** | Drop khoảng 95 bảng riêng; xoá `live_*` của 305/306/325/329 (lease đã xoá ở bước 2); thu hẹp CHECK liệt kê gid (`NOT VALID` rồi `VALIDATE`); drop `live_sunwin_pop`, `live_relay_consumer`, vai trò `live_monitor_reader` | — |
| **Test** | Test migration xoá chạy trên **bản chép DB cổng thật, đầy dòng** trong container test (CLAUDE.md §4: template rỗng cho xanh giả) | 12 tệp `MigrateThroughAsync` và các bài migration theo mốc phải viết lại. Chốt kiểm: diff `pg_dump -s` (chuẩn hoá) + vai trò/quyền giữa DB baseline và DB theo A bằng 0 |
| **Rủi ro** | Thấp–vừa: bước nhỏ, thử trước trên bản chép DB thật | Vừa–cao: chép lại một lần mọi bất biến tiền; sót một trigger là mất một bảo đảm mà không ai thấy |
| **Thời gian** | 1–2 phiên + 2 vòng soát | 3–5 phiên + soát + vận hành dựng lại |

**Kiểm cho A** (trên bản chép DB thật):
- chạy migration, rồi `ledger-compact` một lượt, rồi `reconcile` sạch;
- đếm bảng `game.*` đúng dự kiến;
- đột biến: sót nhánh của một bảng đã drop trong `compact_rounds` ⇒ test nén đỏ;
- lấy khoá tư vấn của bộ nén trước khi chạy, như V590.

**Khuyến nghị: A**, làm sau bước 2–3. B tốn gần hết việc của A (5 hàm) cộng rủi ro dựng lại bất biến.

Muốn repo gọn thì sau A có thể làm **B′ "nén lịch sử"**: sinh baseline từ DB đã qua A, chứng minh diff schema và quyền bằng 0, rồi thay các hàng lịch sử EF trong một giao dịch. Không phải dựng lại DB. B′ xin duyệt riêng.

---

## 4. "Không còn kiến trúc nhiều cổng" cụ thể là gì

**Giữ:**
- **`Portal` là tên bản triển khai, chỉ nhận `hitclub` hoặc `go88`.**
  - Bỏ `Original = "sunwin"` và giá trị mặc định khi để trống; để trống thì dừng khởi động (luật 16).
  - Giữ dấu cổng của DB (`PortalStamp`, bảng `platform.portal`) và `PortalGuard`: tiến trình hitclub không bao giờ chạy trên DB go88.
  - Bỏ nhánh "DB có trước khi có cổng".
- **Hitclub khác Go88 qua:**
  - `game.game_switch` riêng mỗi DB;
  - dữ liệu theo client trong `SimmsJsonLobby`, chọn theo `configName` mà client gửi (`/8go88`, `/ahit`), không theo tên cổng;
  - `.env`/compose: tên miền, thư mục client, khoá relay.
- Không mã nghiệp vụ nào rẽ nhánh theo tên cổng. Luật R1 của `PortalNeutralityTests` giữ, chỉ còn hai tên.
- **Giữ nguyên dù sinh ra từ đợt tái cấu trúc:** khối cắm `IHostModule`, đối soát cắm được, admin cắm được. Đó là cách thêm/bỏ một game, và chính chúng làm bước 2 rẻ.
- **Không đổi tên** `SimmsJson*` / `Dialects` (chỉ sinh thay đổi vô ích).

**Bỏ:**
- `WireDialect`/`WireDialects`; `BalancePushPolicy` thành hằng.
- `PortalGames` và mọi chỗ dùng: `AdminPortalGameEndpoints`, cờ `portalGame`, các lần kiểm `Serves`.
  - Mọi game của repo chạy ở cả hai cổng; cổng không mở game nào thì đóng công tắc game đó.
  - `AddPortalGames` thành đăng ký thường.
- `TableWireKind`.
- Interface phương ngữ chỉ còn một bản cài (`ITaiXiuWire`, `IC5Dialect`, `IBanCaDialect`, `ICc30Dialect`, `IVoltaClassicWire`, `ILobbyJackpotRows`): gộp vào bản cài (CLAUDE.md §2: không trừu tượng cho thứ dùng một lần), trừ chỗ test cần bản giả. Làn 3.4 liệt kê từng cái.
- Máy luồng migration theo dòng: `LineMigrations.cs`, tham số `lines`, `PlatformFootprint*`, `MigrationStreamTests`.
- Luật "mã chuẩn = 2000 + gid Sunwin". Mã đã cấp giữ nguyên vì đã là khoá trong DB và sổ cái; mã mới do lead cấp.

---

## 5. Rủi ro và cách chặn

| # | Rủi ro | Cách chặn |
|---|---|---|
| R1 | Nguồn Sunwin vẫn gửi ván của gid đã bỏ. Một dòng bị DB cổng từ chối làm phía nhận đọc lại mãi ⇒ **dừng mọi game Live** | 0.3 đi trước 2G; CHECK chỉ thu hẹp ở bước 4; test bằng bộ thay đổi Sunwin đã ghi lại; hợp đồng relay v1 ở phía nhận không đổi |
| R2 | game-probe đỏ vì game đã bỏ driver mà còn công tắc | Migration xoá công tắc đi cùng gói; kiểm số game probe giảm đúng |
| R11 | Xoá công tắc mà còn lease ⇒ `reconcile` bẩn (`GameHasItsSwitch`) | Migration xoá cả lease của gid đó trong cùng giao dịch (Bước 2) |
| R3 | Gãy phần nền mà bản cổng đứng trên (2009, 2303, 2012, 2400, 2506, bot Tiến Lên, gốc họ Live dùng, cửa cc30, House, MessagePack) | Bước 1 đi trước; golden diff; `RetiredNamesTests` |
| R4 | Hàm nén SQL trỏ tới bảng đã drop, chỉ gãy lúc chạy (plpgsql không theo dõi phụ thuộc) | Không drop bảng ở bước 2; một gói DB duy nhất; soát đối kháng; chạy nén + đối soát trên bản chép DB thật |
| R5 | Còn tiền trong tài khoản, quỹ hay hũ của game bỏ | 0.2. Khác 0 thì rút qua sổ cái (có khoá chống trùng) trước khi bỏ mã |
| R6 | Mất độ phủ test: phần lớn test GameHost chạy dây Sunwin theo mặc định | 3.1 (bảng phủ) đi trước khi bỏ dây |
| R7 | Xung đột giữa các làn ở tệp đăng ký chung, golden, ảnh chụp đối soát, số migration | Lead gộp tuần tự, ghi golden trong commit riêng; số migration cấp trước (0.6) |
| R8 | Chạm stack Sunwin qua edge, `platform-edge`, relay | [X6] ở mọi lần deploy; `portal-guard` sửa ở 5.1 |
| R9 | Sau này cần lại một game đã bỏ | Tag `truoc-don-sunwin`; repo `C:\Sunwin` vẫn giữ mã (chép rồi sửa) |
| R10 | Đứt chỗ dẫn tới tài liệu đã xoá | `doc_refs` (0.4); xoá tài liệu cùng gói với mã |

---

## 6. Câu hỏi cho chủ dự án

1. **Database A hay B?** Khuyến nghị **A** (mục 3). B′ để sau, duyệt riêng.
2. **Bốn game đang đóng mà dựa trên mã Sunwin** — giữ hay bỏ?
   - 302 Lô Đề thường: REST `/lotte` chưa làm.
   - 327 Tài Xỉu Jackpot C5: client chưa có scene.
   - 2305 / 2306: chưa có nguồn ván. Kế hoạch cũ đặt `HitLiveProvider` trong worker Sunwin, nay Sunwin đã đóng băng.

   Khuyến nghị **giữ cả bốn và giữ mã feed Hit** (`Live/Hit/*`); nguồn cho 2305/2306 quyết riêng sau.
3. **Game có ô trên sảnh nhưng chưa nối, có thể trùng game Sunwin:** 407 (`vgcg_12`), 13 (`ktcg_100`), 218 (`vgs_218`), slot cc30 so với Ktek, 420 so với `R3997`. Khuyến nghị **bỏ hết**; cần thì chép lại từ `C:\Sunwin` hoặc từ tag. → **Chủ đổi (17/12): soát trùng, gần giống thì giữ — mục 10.**
4. **Các làn game đang chạy** (2415 K2, 3012, 2400, Aviator…). Khuyến nghị:
   - bước 0–2: không dừng; tránh tệp đăng ký chung; lead gộp xen kẽ;
   - bước 3–4: dừng ngắn tới khi deploy xong.

Ngoài phạm vi đợt này, giữ nguyên: giftcode, xác minh SĐT/Telegram, yêu cầu nạp/rút, banner, thư.

---

## 7. Ước lượng

| Bước | Phiên | Làn song song |
|---|---|---|
| 0 | 1 | 1 |
| 1 | 2 | 2 |
| 2 | khoảng 9 | 4 cùng lúc: đợt 1 = {2A, 2B, 2C, 2G}, đợt 2 = {2D, 2E, 2F} |
| 3 | 3–4 | 3.1 chia 2 làn; 3.2 + 3.4 một làn; 3.3 một làn |
| 4 (A) | 1–2 + 2 vòng soát | 1, chạy một mình |
| 5 | 2–3 | 2 |
| 6 | 1–2 | 1 |
| **Tổng** | **khoảng 21–26 phiên** | **tối đa 4 làn** |

Lead gộp tuần tự. Lịch khoảng 2 tuần (đo lại sau bước 1).

---

## 8. Lead soát (2026-12-17)

- **0.1 sửa:** bản nháp đề xuất sao lưu + restore-drill, trái quyết định "không sao lưu" của chủ (11/12). Đổi thành tag + số đếm 0.2 + thử migration trên bản chép DB trong container test (đó là cách test, không phải chế độ sao lưu).
- **Số gid khớp:** 46 bỏ + 14 nguồn Sunwin giữ = 60 gid Sunwin trên DB cổng; cộng 20 bản cổng = 80.
- **Không chồng việc với làn sảnh** (`lobby/real-like`, 17/12): làn đó sửa `SimmsJsonProfile`/`SimmsJsonLobby` và JSON sảnh, đều thuộc phần giữ.
- **Mốc:** tag `truoc-don-sunwin` đặt trên main ngay trước khi bắt đầu (lệnh `git tag` ghi trong nhật ký). Dải số cho đợt dọn: V730–V749, dấu EF `20261221000000`–`20261221999999`; lead chia cho từng gói khi giao.

---

## 9. Trạng thái cuối — kiến trúc chốt, không đổi nữa

Chủ dự án dặn (17/12): dự án đã đổi kiến trúc nhiều lần; từ nay chốt độc lập thì phải làm cho chuẩn để mã sạch. Vì vậy đây là kiến
trúc ĐÍCH. Muốn đổi điều nào dưới đây phải có quyết định mới của chủ, ghi trong nhật ký, kèm kế hoạch — không đổi dần theo từng làn.

1. **Một sản phẩm, hai bản triển khai.** Repo là Hitclub + Go88. Mã giống nhau; `hitclub` và `go88` khác nhau chỉ ở dữ liệu: công tắc
   game trong DB, cấu hình theo client (`configName`), `.env`/compose. Không `if (portal == …)` trong nghiệp vụ.
2. **Một dây** (JSON của client Simms đời B, cộng MessagePack nơi client dùng). Không tầng "phương ngữ", không interface chỉ có một bản cài.
3. **Game là một khối cắm** (`IHostModule` + đối soát + admin + migration + test của nó). Thêm game = thêm một khối; bỏ game = xoá một
   khối và một dòng đăng ký. Họ game và bản game theo `CLAUDE.md` §2.
4. **Đường tiền không đổi:** sổ cái, sáu bảo đảm và các quy tắc của `CLAUDE.md` §3 giữ nguyên; đợt dọn chỉ bỏ, không viết lại tiền.
5. **Live** chỉ là phía nhận relay; nguồn ở nơi khác.
6. **Sạch nghĩa là kiểm được:** không tên đã nghỉ (`RetiredNamesTests`), không vật thừa (bước 6.3), comment nói hiện tại, tài liệu
   khớp mã (`doc_refs`), golden khoá thành phần của host.

---

## 10. Soát trùng game trước khi xoá (chủ chốt 2026-12-17, sau khi duyệt)

Chủ dự án: *"nếu có thể tận dụng được thì tận dụng, gần giống game nào thì cứ tận dụng sửa luật lại, đỡ thời gian xây lại từ đầu và test
nhiều; còn nếu không đáng thì cứ bỏ, tham khảo thôi."*

**Cách soát.** Mỗi gid bỏ được so với mã client Hitclub (`H:\clients\hitclub`) và Go88 (`H:\clients\go88-m1`) và với ô sảnh của trang
thật (`Dialects/SimmsJson/Lobby/*.capturedLobby.json`). Xếp TRÙNG / GẦN / KHÔNG, mỗi dòng dẫn file:dòng ở cả hai client; phía Sunwin so
theo `docs/HOP-DONG-*.md` (máy không có client Sunwin). Bảng đầy đủ kèm bằng chứng nằm trong mục nhật ký của gói tương ứng.

**Luật quyết.**
- TRÙNG hoặc GẦN, client cổng có bundle và ô sảnh: giữ phần dùng lại được (luật, kho ván, đường tiền, admin, và lớp dây nếu cùng
  khung), công tắc vẫn đóng. Bản cổng làm sau, như một game mới của cổng (kế hoạch riêng, chủ duyệt).
- KHÔNG: bỏ như mục 2.

**Kết quả.**

| gid | Ứng viên trên client cổng | Xếp | Quyết |
|---|---|---|---|
| 407 Sicbo (cc30 3979) | Sicbo Super `ktrng_3932`: 52 cửa, cùng tỉ lệ, cùng luật bão, cùng khung BT; khác thưởng "Tụ Phú Quý". Sicbo `ktrng_3998` | GẦN, sát trùng | **Giữ cả bản** làm nền cho 3932/3998 |
| 420 Baccarat Kim Tài (cc30 3971) | Baccarat `ktrng_3997`: cùng lõi Punto Banco, nặn bài; tỉ lệ, trần, mã cửa khác | GẦN | **Giữ cả bản** làm nền cho 3997 |
| 507 Rồng Hổ (Dual) | Rồng Hổ `ktrng_3919`: 19 cửa, Hoà hoàn 50%, khung cc30 BT như 3997 | GẦN, chỉ lõi | **Giữ** luật, kho ván, đường tiền của họ; **bỏ** dây Dual (3919 dùng khung cc30 BT như 420). Làn 2E đề xuất chỗ cắt, lead duyệt |
| 422 Xì Hoàng Gia (cc30 3966) | Xì Dealer `ktc_7994` | GẦN, đã thành 2422 | Bỏ lớp HoangGia (dây 3966 + bàn solo) như cũ |
| 427 Roulette 3D (cc30 3959) | Không có (`ktrng_3994` chỉ có hằng, không bundle); Live 435 đã giữ họ | KHÔNG | Bỏ bản; giữ Gate/Wheel/Paytable cho 435 |
| 426 Poker AOF, 415 Keno gốc | Không có (Poker 6 là Hold'em đủ; 2415 là Keno 20/80 khác bản) | KHÔNG | Bỏ |
| 501 Sun Rồng | Bát Môn `vgmn_99` (4 bánh × 8 ô, 8 cửa), Tam Hoa `vgmn_89` (1 bánh, 3 cửa, MD5): chỉ cùng thể loại | KHÔNG | Bỏ. Làm Bát Môn/Tam Hoa thì mẫu là Bầu Cua Bonus 3012 |
| 508, 404, 408, 402, 13 | Không có (Chắn chỉ có ô "sắp ra mắt", không bundle; Blackjack Tây khác Xì Dealer) | KHÔNG | Bỏ |
| 421 Na Tra (slot cc30 9929…) | "Kho báu tứ linh" `kts_9991`: 5×3, 243 cách, bảng trả trùng từng số `NaTraSymbols.Pays`, 4 tầng hũ; khác: dây dạng dài, bàn hũ 12 ô (Na Tra 15), 8 mức cược | GẦN (Na Tra đổi skin) | **Giữ** luật lõi `Games.Slots/NaTra` + JackpotPick làm nền cho 9991; bỏ bản (dây cc30 ngắn, công tắc) |
| 218 Avenger | Tây Du Ký `vgs_218` (bundle slottayduky, có ô sảnh): AVGController cờ `isInGameAvenger`, vai ký hiệu như Avenger, 20 dòng, bảng dòng trùng trừ lid 0↔1; bảng trả chưa so | GẦN, có thể trùng | **Giữ** `Games.Slots/Avenger` + StoneBonus làm nền; bỏ bản (AvengerWire Sunwin, công tắc) |
| 202 Kim Cương, 204 Thần Tài | Bản cổng 2202/2204 đã dùng phần họ (`KimCuongLines`; `ThanTaiGrid`, PickBonus, LinePays, Gamble) | GẦN, đã tận dụng | Bỏ bản Classic như cũ |
| 418 412 411 330 433 431 432 429 333 (slot cc30), 205, 217, 219 | Chỉ cùng thể loại (tên chủ đề trùng không phải cùng game: 9991 ≠ 411, 9831 ≠ 412, 9968 ≠ 418, 9775 ≠ 330) | KHÔNG | Bỏ |
| 16, 12, 14, 9, 303, 506, 400 | Bản Sunwin của họ mà cổng giữ; bản cổng đã có (2012, 2009, 2303, 2506, 2400) hoặc chưa có bản (Bầu Cua Mini `ktmn_5998` gần luật họ, không gần mã LocThu) | Phần dùng chung đã dời ở bước 1 | Bỏ bản như cũ: sáu gid ở gói 2F (V735); 400 ở bước 3.5, cùng dây Sunwin |
| 305, 306, 325, 329 | Bản cổng 2305/2306 khác nguồn (HITCLUB) và khác dây; Volta chỉ 313; Xóc Đĩa C5 chỉ 321 | KHÔNG (ngoài lớp tiền Live chung) | Bỏ; nhánh hũ 329 trong mã C5 dùng chung với 321 bỏ theo (321 không có hũ) |

**Hệ quả.**
- 407, 420 giữ công tắc (đóng). Gói 2E còn 427 và dây Dual của 507.
- Gói 2C giữ `Games.Slots/NaTra` + JackpotPick và `Games.Slots/Avenger` + StoneBonus (cùng test luật của chúng); bỏ bản, dây, công tắc
  của 421 và 218 như các slot khác. Bước 6.3 không coi hai họ này là thừa.
- Bước 3 ("một dây") phải giữ đường dây cc30 BT mà 407/420 dùng, vì Ktek 3932/3997/3919 trên client cổng dùng cùng khung. Làn bước 3
  soát chỗ 407/420 còn dựa vào `SunwinTables` hay `Sunwin*Dialect` trước khi cắt.
- Câu hỏi còn mở cho chủ (từ làn 2D+2E), hỏi khi lập kế hoạch bản cổng:
  - Sicbo làm 3932, 3998 hay cả hai? Thưởng "Tụ Phú Quý" chưa có số liệu.
  - Baccarat 3997 theo tỉ lệ trên ảnh client hay bộ Kim Tài?
  - Rồng Hổ 3919: bảng tỉ lệ 19 cửa, cửa phụ khi Hoà?
  - Roulette `ktrng_3994`: client thiếu bundle, có thêm không?
