# Thiết kế: Live Tài Xỉu / Xóc Đĩa đời B (Hitclub, Go88) từ nguồn live HITCLUB

Ngày: 2026-12-14 · Trạng thái: HIỆN HÀNH — plan nối Live Tài Xỉu / Xóc Đĩa của client đời B (`vgmn_110` / `vgmn_109`) vào lớp tiền Live
chung, với ván lấy từ nguồn live HITCLUB qua worker Sunwin và relay: phạm vi, ba điều lead chung đòi, các bước gộp được riêng, A/B và
các chốt, câu hỏi cho chủ dự án, yêu cầu đo. Gốc: [`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §6, §7.

Mục lục: 1 Phạm vi · 2 Ba điều lead chung đòi · 3 Bằng chứng mới từ client · 4 Các bước L1–L5 · 5 A/B (lead cổng chốt) ·
6 Câu hỏi cho chủ dự án và các chốt · 7 Yêu cầu đo · 8 Rủi ro và việc chưa làm

Viết tắt. Ta: `Live/` = `backend/src/Platform.Infrastructure/Games/Live/` · `Hit/` = `Live/Hit/` · `Sql/` =
`backend/src/Platform.Infrastructure/Persistence/Sql/` · `mon/` = `backend/tools/live-monitor/`. Client Go88 (clone `C:\Hitclubgo88\Client\go88`,
cùng số dòng với bản dịch ngược, DOI-CHIEU §2.1): `G:` = `assets/scripts/`. Hitclub giống Go88 ở hai game này trừ một ô tuỳ chọn
(DOI-CHIEU §2.2).

## 1. Phạm vi

- Làm: Live Tài Xỉu đời B (ô sảnh 10110, `vgmn_110`) và Live Xóc Đĩa đời B (10109, `vgmn_109`), ván lấy từ bàn dealer của HITCLUB (hôm nay
  là thẻ 1310 / 1311 của live monitor, chỉ trong RAM: `mon/MonitorStore.cs:9-10`).
- Không làm ở plan này: C5 8 bàn đời B, Volta đời B (plan riêng, sau khi việc này gộp); Bắn Cá; Live nhà (113 / 888 / 889 / 108); video
  (đợt đầu tắt, §6 câu 2). Hũ theo ảnh luật là bắt buộc nhưng làm ở bước riêng L5 (§6 câu 3).
- Không đổi đường tiền: lớp tiền Live chung (`game.live_bet_*`, ký quỹ AK 73 / tham chiếu RK 32, tip AK 74 / RK 33; `CLAUDE.md` §2 ngoại
  lệ bản Live) dùng nguyên. Mới là luật (hai `ILiveRules`), danh sách game Live, nguồn ván trong worker Sunwin, và dây client.

## 2. Ba điều lead chung đòi (14/12)

### 2.1 Container nào trên VPS đổi, đổi gì

| Container | Bước | Đổi gì | Hành vi khi công tắc nguồn tắt |
|---|---|---|---|
| `platform-worker-1` (Sunwin) | L3 | Mã mới: `HitLiveProvider` đăng ký chỉ khi `Live:Hit:Enabled` (env `Live__Hit__Enabled: "${LIVE_HIT_ENABLED:-false}"`, mặc định tắt trong mã lẫn compose); thêm một bind mount chỉ-đọc thư mục seed HITCLUB (§5.3) | Không đăng ký `HitFeedClient`, không mở socket nào mới (test khẳng định, §4 L3) |
| `platform-api-1` (Sunwin) | L2d | Nguồn relay lọc ván theo danh sách game bên nhận khai (§5.2 R-A) | Bên nhận cũ (không khai) nhận đúng 13 game như hôm nay |
| `live-monitor` | L3 | Cờ mới `--hit-from-db`: thẻ 1310 / 1311 đọc `game.live_round` (vai trò `live_monitor_reader` có sẵn, V355) thay vì mở socket HITCLUB; `deploy/live-monitor/refresh.sh` thêm một núm như `--sunwin-from-db`. Đường nạp token `/api/live/hit-seed` và nút video popup giữ nguyên | Không cờ ⇒ monitor như hôm nay |
| `hit-keeper` | — | **Không đổi.** Vẫn giữ phiên trình duyệt 24/7 và đẩy token vào monitor | — |
| `hitclub-*`, `go88-*` worker | L2d | Bên nhận relay khai danh sách game của mình (mã, không đổi cấu hình) | — |
| `hitclub-*`, `go88-*` gamehost, api, caddy | L4 | Dây Live đời B, hồ sơ `configLivestream`, REST lịch sử, đường ở `deploy/portal/Caddyfile` | Công tắc game đóng ⇒ không ván nào của ta mở |
| Mọi DB (Sunwin, hitclub, go88) | L2 | Migration V587 (§2.3) | Công tắc hai game ĐÓNG |

- L2a–L2c gộp vào main không đổi hành vi container nào: chỉ thêm CHECK, dòng lease, công tắc đóng, luật trong catalog (người lái ván không
  mở ván khi công tắc đóng: `Live/Money/LiveBetStore.cs:127`), sửa `HitFeedClient` (hôm nay chỉ monitor dùng, monitor dựng lại riêng).
- L2d đổi nguồn relay ở api Sunwin và bên nhận ở worker hai cổng; mọi bên nhận nhận đúng thứ đang nhận hôm nay (13 game). L2d phải lên
  Sunwin TRƯỚC bất cứ thứ gì ghi ván mã TX / XĐ (lead cổng chốt 14/12).
- Bật nguồn (`LIVE_HIT_ENABLED=true`) là bước vận hành riêng, lead chung + chủ, theo thứ tự ở §2.2.

### 2.2 Socket tới nhà cung cấp

- **Tài khoản:** tài khoản feed HITCLUB riêng (chủ đăng ký 11/12 cho feed, không phải tài khoản chính). Token nằm ở `hit-seed.json` do
  `hit-keeper` đẩy qua `POST /api/live/hit-seed` của monitor (`mon/Program.cs:445-449`); endpoint chỉ ghi token khi auth-verify của HITCLUB
  nhận nó (`mon/Program.cs:576-623`).
- **Hôm nay:** `hit-keeper` giữ một trình duyệt trên trang HITCLUB (`deploy/live-monitor/hit-keeper.js:51-130`); monitor mở **2** WebSocket
  (một cho TX, một cho XĐ: `Hit/HitLiveProvider.cs:14-15`) tới `mynisketgw.hytsocesk.com` (`mon/Program.cs:448`) qua `live-gost`, cùng token.
- **Sau L3 (khi bật):** keeper không đổi; monitor mở **0** socket HITCLUB; worker Sunwin mở **2** socket, cùng máy chủ, cùng token, cùng proxy
  `live-gost` (`deploy/compose.yml:522`). Tổng số socket của tài khoản không tăng: chỉ đổi bên giữ.
- **Thứ tự an toàn (không lúc nào hai bên của ta cùng giữ)**, theo tiền lệ Sunwin (`docs/THIET-KE-LIVE.md` §4.7): (1) monitor chuyển
  `--hit-from-db` trước (thẻ 1310 / 1311 đứng vài giây); (2) rồi mới bật `LIVE_HIT_ENABLED` ở worker. Lùi: tắt worker TRƯỚC, rồi bỏ cờ monitor.
- **Cổng không bao giờ mở socket nhà cung cấp:** cổng chạy `Live:Mode=Relay`; `LiveOptions.Validate` đã từ chối Sunwin khi Relay
  (`Live/LiveOptions.cs:66-72`) — thêm đúng kiểu chặn đó cho `Live:Hit:Enabled`, kèm test và đột biến (§4 L3).
- **Không đổi:** B52 (1320 / 1321) và video popup 1310 / 1311 của monitor (auth-verify là HTTP, chạy trong trình duyệt người xem).

### 2.3 Migration và mốc

| Số | Mốc EF | Làm gì | Chạy trên |
|---|---|---|---|
| V587 | `20261214040000` | Bốn CHECK game của lớp Live thêm hai mã chuẩn (§5.1): `ck_live_round_game`, `ck_live_bet_round_game`, `ck_live_tip_game`, `ck_live_video_token_game` (giữ 316) — DROP + ADD … **NOT VALID** (khoá chốc lát, không quét); hai dòng `game.lease`; hai dòng `game.game_switch` ĐÓNG. Không backfill | Mọi DB |
| V588 | `20261214041000` | VALIDATE bốn CHECK của V587, migration riêng ⇒ giao dịch riêng, khoá SHARE UPDATE EXCLUSIVE (ghi vẫn chạy), như V227 / V059. Lead chung chốt 14/12 sau khi đếm Sunwin: `live_round` 507 450 dòng, `live_bet_round` 472 003, `live_tip` 212, `live_video_token` 11, hai bảng lớn tăng 24/7 | Mọi DB |

- Vì sao V587 KHÔNG mở hai CHECK hũ (phiếu ghi "6 CHECK, kể cả jackpot_pop, guest_close"): bài
  `The_jackpot_money_tables_admit_exactly_the_games_whose_rules_pay_a_jackpot` (`backend/tests/Platform.Ledger.Tests/Live/LiveGameListTests.cs:59-82`)
  đòi hai CHECK đó đúng bằng danh sách game có luật trả hũ. Mở CHECK cho game chưa trả hũ là "một cửa để mở" — bài đó đỏ, đúng ý nó.
  `ck_live_sunwin_pop_game` (`Sql/V433_live_c5_jackpot.sql:56`) là lịch sử nổ của Sunwin: không đụng.
- Danh sách trong mã sửa cùng commit: `Live/LiveFakeFeed.cs:25`, `backend/src/Platform.GameHost/Games/Live/LiveBettingOptions.cs:24`;
  test ghi cứng: `LiveGameListTests` (hai danh sách), 6 danh sách của `LiveMigrationTests`, hai chỗ đếm của `GameSwitchTests`.
- Không thêm AccountKind / RefKind: dùng AK 73 / RK 32, AK 74 / RK 33 có sẵn.

## 3. Bằng chứng mới từ client (đọc 14/12, chưa có trong DOI-CHIEU)

1. **Ảnh luật Tài Xỉu Live** (Go88 `assets/_atlas/TaiXiuLiveFaq.png`, khung `noiDungTraThuong`, dùng ở `resources/Help/PopupHelpTaiXiuLive.prefab`)
   [ĐỌC]: "Tỷ lệ trả thưởng khi đặt vào Tài, Xỉu là 1 ăn 1.97"; "Tỷ lệ trả thưởng đã bao gồm tiền cược"; Tài = tổng ≥ 11, Xỉu = tổng ≤ 10
   (không ngoại lệ bộ ba); hũ: 4 hình trên máy slot trùng nhau thì nổ — 1111 / 2222 / 3333 nổ hũ Xỉu, 4444 / 5555 / 6666 nổ hũ Tài; tiền
   hũ = cược của bạn / tổng cược cửa nổ × hũ.
2. **Ảnh luật Xóc Đĩa Live** (`assets/_atlas/XDLiveFaq.png`, khung `noiDungTraThuong`, dùng ở `resources/Help/PopupHelpXocDiaLive.prefab`)
   [ĐỌC]: "Tỷ lệ trả thưởng đã bao gồm tiền cược"; "Công ty sẽ thu phế trên cửa thắng và phần lớn phế được trích vào hũ"; bảng: Lẻ (1T3Đ,
   3T1Đ) 1:2 · Chẵn (2Đ2T, 4Đ, 4T) 1:2 · 4Đ 1:16 · 4T 1:16 · 1T3Đ 1:4 · 3T1Đ 1:4 · 2Đ2T 1:2.65 (khớp nhãn nút `XDLive.fire:14398-14524`);
   hũ: kết quả đĩa trùng 4 hình trên máy slot, rồi chọn ngẫu nhiên 1 trong 7 cửa để nổ, chia theo cược như TX.
   - Mức phế: nhãn `pheLb` của popup (`G:T774/PopupHelpXDLive.ts:19-23`) hiện `pheXDLive`, mặc định `"2"` (`G:T606/GameConfigManager.ts:290`),
     hồ sơ ghi đè được (`:1145`). Nhãn nằm trong tab Trả thưởng, cạnh câu về phế. Đơn vị (%) và gốc tính (tiền lời hay tiền trả) chữ trong ảnh không nói.
   - ⇒ Câu "nhãn 1:x là tổng hay tiền lời" (DOI-CHIEU §7.1 câu 2) có lời đáp của chính client: **tổng nhận lại**.
3. **Pha ván `gS`** [ĐỌC]: 1 = chờ kết quả, 2 = đang cược, 3 = trả thưởng (`G:T095/TXController.ts:824-830`, lớp cha của `TXLiveController`).
   Ảnh chụp 15000 / 14000 mang `rmT` (ms còn lại của pha), `tFB`, `tFP` (ms) (`G:T099/TXLiveController.ts:845-849`); XĐ chỉ đếm giờ cược khi
   `gS == 2 && rmT > 0` (`G:T774/XDLiveController.ts:678-681`). Mở ván 15005 / 14005 mang `rmTSed` (ms còn lại) và `tFB`
   (`G:T099/TXLiveController.ts:973-976`; `G:T774/XDLiveController.ts:727-728`).
4. **Nguồn có thể sửa hay huỷ kết quả**: chat của "system" / "admin" chứa "Cập nhật kết quả" hoặc "Huỷ kết quả" làm client đăng ký lại để
   lấy ảnh chụp mới (`G:T099/TXLiveController.ts:994`; `G:T774/XDLiveController.ts:630`) [ĐỌC]. Chính sách lõi đã có: kết quả đầu là chốt,
   kết quả khác về sau chỉ ghi `game.live_round_conflict`, không động tiền (`docs/THIET-KE-LIVE.md` §5.6). Xem §6 câu 5, §7 đo 4.
5. **Lỗi `time_bet` sâu hơn DOI-CHIEU ghi:** ngoài khung đầu (`closeAt` null, `Hit/HitFeedClient.cs:354` của bản trước L2c), lần nối lại giữa ván (mỗi 18 phút:
   `:30`) gửi lại 15000 cho ván đang mở ⇒ `ON CONFLICT … SET bet_close_at = EXCLUDED.bet_close_at` (`Live/LiveRoundStore.cs:207-215`) ghi đè
   hạn đúng bằng null. Và ván thấy lần đầu ở 15000 khi `gS = 1` (đã hết cược) vẫn được coi là còn cược tới `first_seen_at + time_bet`. Với
   đơn vị ms là ~13 giờ; với đơn vị giây vẫn là một cửa sổ cược trên ván đã đóng ở nguồn ⇒ sửa ở L2 phải đóng cả hai (§4 L2c).
6. Bảng điều khiển monitor tính thanh thời gian từ `timeBet` theo giây (`deploy/live-monitor/index.html:297`): sửa đơn vị cũng sửa thẻ 1310 / 1311.

## 4. Các bước L1–L5 (gộp được riêng)

Mỗi bước: test trên PostgreSQL thật ở cổng 55464 (`live-pg-test`), build `Platform.slnx --no-incremental`, đếm bài bằng `--list-tests`.

### L1 — plan, câu hỏi, yêu cầu đo (tệp này)

Chỉ docs. Verify: `python -B tools/doc_refs.py` OK; `git ls-files --eol`.

### L2 — migration, luật, sửa `time_bet`, chặn hạn cược hỏng (không chạm VPS khi gộp)

Không phụ thuộc phép đo. Lead cổng duyệt 14/12; lead chung duyệt 14/12 cho viết mã L2a–L2e trên nhánh, gộp qua lead cổng rồi lead chung.
Thứ tự gộp: L2d vào Sunwin TRƯỚC mọi thứ ghi ván 2305 / 2306 (§5.2).

- **L2a — V587 + danh sách game.** Tệp: `Sql/V587_live_genb_games.sql`, `.cs`, `.Designer.cs`; `LiveFakeFeed.cs`, `LiveBettingOptions.cs`; các
  test ghi cứng ở §2.3; `docs/cong/README.md` §5 (mã chuẩn, cùng commit); `docs/README.md` danh mục game.
  - Verify: `LiveGameListTests` 2/2 xanh với danh sách mới; `MigrateThroughAsync` tới V586, seed `live_round` (phase 1 và 2), `live_bet_round`
    (mọi trạng thái), `live_tip`, `live_video_token`, rồi V587 chạy qua và đếm dòng không đổi (`CLAUDE.md` §4, template rỗng là xanh giả); dòng
    gid mới chèn được vào bốn bảng; gid 2307 bị CHECK từ chối; công tắc hai game đóng trên DB vừa migrate.
  - Đột biến: bỏ gid khỏi một CHECK ⇒ `LiveGameListTests` đỏ; thêm gid vào CHECK hũ ⇒ bài hũ đỏ.
  - Quét cùng hình dạng (`CLAUDE.md` §4): mọi chỗ đọc `LiveFakeFeed.Games`, `LiveBettingOptions.LiveGames`
    (`LiveHosting.cs:31`, `Shell/LiveTables.cs:50`, `Reconciliation/LedgerReconciler.LiveJackpot.cs:312`, `Platform.Worker/LiveFakeRoundCommand.cs:78`)
    và mọi chốt đối soát Live (vd. `LivestreamGameKeepsItsSchedule`): game đóng có ván Dealer mà không ván của ta không được báo lỗi.
- **L2b — luật `ILiveRules` hai bản**, thư mục họ (`CLAUDE.md` §2): tên bản `Games.TaiXiu/LiveBigSmall` (`TaiXiuLiveBigSmallRules`, 2 cửa) và
  `Games.XocDia/LiveSevenGates` (`XocDiaLiveSevenGatesRules`, 7 cửa) — lead cổng đồng ý 14/12; hai dòng `Live/Money/LiveRulesCatalog.cs`; hai dòng
  `docs/THUAT-NGU.md` trong cùng commit. Tỉ lệ theo ảnh luật (§6 câu 1), nguồn ghi trong chú thích luật: tên ảnh + đoạn chữ. Hũ không ở L2b
  (bước riêng L5): luật chưa là `ILiveJackpotRules`.
  - Kết quả: TX `"d1d2d3"` như 305 (`Hit/HitResultParser.cs`, `Dice3`); XĐ `"0".."4"` = số đồng ĐỎ = 4 − `d1` của nguồn
    (`Hit/HitResultParser.cs`, `XocDiaReds`): §7 đo 1 (14/12) cho thấy `d1` là số đồng TRẮNG; bản trước lưu `d1` nguyên, sửa ở gói "d1 = trắng".
  - Cửa XĐ theo `eid` của client: 0 = 4Đ, 1 = 3Đ1T, 2 = 2Đ2T, 3 = 1Đ3T, 4 = 4T, 5 = Chẵn, 6 = Lẻ (`G:T774/TableCellLSHXocDiaLive.ts:95-111`); TX
    1 = Tài, 2 = Xỉu (`G:T606/MiniGameData.ts:72-76`). Số cửa trong `game.live_bet.gate` là của luật, ánh xạ `eid` ở tầng dây (L4).
  - Verify: test thuần mọi kết quả (TX 216 bộ ba, XĐ 5 kết quả) × mọi cửa đúng bảng chủ chốt; tiền nguyên, phần lẻ theo quy tắc chung của
    lớp tiền (`LiveSettlement`); trả tối đa ≤ 2^53 − 1. Quyết toán trên PG thật một ván mỗi game, sổ cân, đối soát sạch.
  - Đột biến: đổi một tỉ lệ ⇒ bài bảng đỏ; đảo đỏ / trắng ở luật XĐ ⇒ bài 3Đ1T / 1Đ3T đỏ.
  - **Đã làm** (14/12; cách ghi phế lead cổng chốt 14/12, §6 câu 1):
    - `Games.TaiXiu/LiveBigSmall/TaiXiuLiveBigSmallRules.cs`: 2 cửa theo `Side` của họ (1 Tài, 2 Xỉu = `eid` client), 19 700, bộ ba theo tổng
      (`Dice.Winner`), `RakeBp` 0, cấm giữ cả hai cửa như 305.
    - `Games.XocDia/LiveSevenGates/XocDiaLiveSevenGate.cs` + `XocDiaLiveSevenGatesRules.cs`: 7 cửa, sáu cửa giữ số của 306 (Chẵn 1 · Lẻ 2 ·
      4 Đỏ 3 · 4 Trắng 4 · 3 Đỏ 1 Trắng 5 · 1 Đỏ 3 Trắng 6), 2 Đỏ 2 Trắng = 7; thắng theo `Gates.Wins` của họ (số trắng = 4 − số đỏ); `Returns` =
      bảng ảnh gồm vốn 20 000 / 26 500 / 40 000 / 160 000, `RakeBp` 200 trên phần lời; không cặp cấm như 306. Tên cửa theo client
      (`TableCellLSHXocDiaLive.ts:95-111` của cả hai).
    - Cả hai: tối thiểu và bước 1 000 (chip nhỏ nhất, như nhau ở Hitclub và Go88: TX `T095/TXController.ts:108, 280-282`; XĐ
      `T775` / `T774 XDLiveController.ts:211`, `T770` / `T769 XDLiveControllerV2.ts:223-224`); trần 5·10^14 mỗi cửa và mỗi ván (16 × trần < 2^53 − 1).
    - `LiveRulesCatalog`: `[2305]`, `[2306]`. Có luật thì host dựng bộ lái ván cho hai game, nhưng ván của ta chỉ mở khi công tắc mở
      (`LiveBetStore.OpenNextAsync`: `GameSwitchStore.IsOpen`); công tắc V587 vẫn đóng, nguồn chưa ghi ván 2305 / 2306 (L3).
    - Bài: `TaiXiuLiveBigSmallRulesTests` 24 (216 bộ ba, bộ ba theo tổng, chuỗi lạ, quyết toán 1 000 → 1 970, giới hạn, 2^53);
      `XocDiaLiveSevenGatesRulesTests` 29 (5 kết quả × 7 cửa theo bảng ảnh; cược 1 000 nhận 1 980 / 2 617 / 3 940 / 15 700, phế 20 / 33 / 60 / 300;
      phế trên lời, làm tròn xuống, phần lẻ ở lại với người chơi; 3Đ1T / 1Đ3T và 4Đ / 4T không đảo; 16 × trần); PG thật
      `LiveGenBRulesMoneyTests` 3 (catalog; một ván TX; ba ván XĐ với dòng phế trên tài khoản phế trong giao dịch quyết toán của từng ván; sổ cân,
      đối soát 0 vi phạm).
    - Đột biến (8; build `--no-incremental`, khôi phục `git checkout --` trên bản đã commit; số bài đỏ): tỉ lệ 2Đ2T 2,65 → 2,6 ⇒ 4; TX
      1,97 → 1,98 ⇒ 9; đảo đỏ / trắng ⇒ 10; phế trên cả tiền trả thay vì trên lời (`LiveSettlement`) ⇒ 9; bỏ phế XĐ ⇒ 10; TX cho giữ cả hai
      cửa ⇒ 2; bỏ 2306 khỏi catalog ⇒ 2; bộ ba TX thua cả hai cửa ⇒ 7. Khôi phục: 56 / 56.
- **L2c — `time_bet` và hạn cược ở `Hit/HitFeedClient.cs`.**
  - 15005 / 14005: `bet_close_at` = lúc nhận + `rmTSed` (thiếu thì `tFB`); `time_bet` = `tFB / 1000` (giây, `Sql/V352_live_round.sql:23`).
  - 15000 / 14000: đang cược khi `gS == 2 && rmT > 0` (§3 ý 3) ⇒ `bet_close_at` = lúc nhận + `rmT`; ngược lại `bet_close_at` = lúc nhận (đã
    hết cược). Không bao giờ ghi null. Phần tính tách thành hàm thuần để test.
  - Không đổi `LiveRoundStore` (dùng chung với Sunwin): lõi tiền đã lấy `LEAST(bet_close_at, first_seen_at + time_bet)` (`LiveBetStore.cs:111`).
  - Verify (PG thật, upstream giả Kestrel loopback như `FeedSilenceTests`): (1) ván mở bằng 15005 có `time_bet = 48` và
    `first_seen_at + time_bet` lệch `bet_close_at` ≤ 1 s; (2) ván thấy lần đầu ở 15000 với `gS = 2`, `rmT = 20000`: ván của ta đóng ở
    lúc nhận + 20 s − `CloseMargin`, cược ở +25 s bị từ chối và không ghi gì; (3) 15000 với `gS = 1`: không ván nào của ta mở; (4) nối lại giữa
    ván không làm hạn dài ra.
  - Đột biến: ghi ms ⇒ (1) đỏ; trả lại `closeAt = null` ở khung đầu ⇒ (2) và (4) đỏ; bỏ nhánh `gS` ⇒ (3) đỏ.
  - Sunwin không đổi: `SunwinFeedClient` không đụng; chạy lại `FeedSilenceTests`, `SunwinHistoryTests`, `LiveRegistrationTests`.
  - Nối lại giữa ván không làm hạn dài ra: `HitFeedMemory` của mỗi game nhớ hạn đã ghi cho phiên đang mở; khung đầu của kết nối sau chỉ được
    ghi hạn bằng hoặc sớm hơn (`LiveRoundStore` vẫn ghi đè khi `phase = 1`, nên chặn ở bên gửi).
- **L2c — sức khoẻ kết nối HITCLUB** (lead cổng + lead chung 14/12, theo số đo §7 "1310 / 1311"). Cùng commit với phần trên; chỉ `HitFeedClient`.
  - (a) Hạn dựng kết nối `HandshakeDeadline` 30 s phủ `ConnectAsync` (TCP, TLS, bắt tay WS) và gửi khung đăng nhập; quá hạn ⇒ một dòng Warning
    "was not set up within 30 s", nối lại theo backoff 3–30 s. Đóng gốc của 1311 / 1321 câm 30 giờ (H2: tác vụ treo trong `ConnectAsync` không hạn).
  - (b) Bảo trì: khung game (đăng ký, mở, kết quả, cập nhật) mang `errC` 10005 không phải ván (client cũng đọc đúng bốn khung đó:
    Hitclub `T589/LobbyViewController.ts:1647-1660`); một dòng Warning mỗi kết nối. Kết nối nào kết thúc mà không có ván nào và vẫn đang bảo
    trì thì chốt im lặng ván của game đó gấp đôi (120 s → 240 s → … tối đa 15 phút, `HitFeedMemory.RoundSilenceLimit`); một ván chảy lại ⇒ về 120 s.
  - (c) Seed chết: kết nối bị nguồn đóng trong 10 s (`ShortLivedLimit`) ba lần liền (`DeadSeedStreak`) ⇒ coi token đã chết: một dòng Warning
    mỗi chuỗi ("the seed looks dead"), lần thử sau cách 60 s (`DeadSeedBackoff`) hoặc ngay khi tệp seed đổi; trong lúc chết, các dòng "connected",
    "history backfilled", "upstream closed", "receive failed" xuống Debug. Một kết nối sống ≥ 10 s ⇒ một dòng "the seed is alive", hết chuỗi.
  - (d) Dòng đóng ghi mã đóng, mô tả (cắt 120 ký tự), tuổi kết nối và số khung nhận; lỗi nhận ghi tuổi và số khung.
  - (e) Chỗ cắm cho người đọc (đề xuất, CHƯA nối): `HitFeedClient.SeedDeadSince(gid)` trả lúc seed bắt đầu chết hoặc null. Monitor có thể đưa
    vào `/api/live/state` (thẻ 1310 / 1311 hiện "seed chết từ …") để chủ biết phải đăng nhập lại; bot báo tin (nếu có sau này) đọc cùng chỗ.
    Nối vào monitor là thay đổi monitor ⇒ chờ lead chung + chủ.
  - Verify (upstream giả Kestrel loopback, đồng hồ giả, không PG): (1) TcpListener không bao giờ trả lời ⇒ một dòng quá hạn, nối lại; (2) khung
    14000 + 14007 mang `errC` ⇒ 0 ván, ≤ một dòng bảo trì mỗi kết nối, lần bỏ đầu ≥ 120 s, lần sau ≥ 240 s; (3) ba kết nối bị đóng ngay sau
    lịch sử ⇒ một dòng "looks dead", `SeedDeadSince` có giá trị, không thử lại trong 50 s rồi thử một lần; seed mới ⇒ thử trong 8 s; kết nối sống
    ⇒ "the seed is alive", `SeedDeadSince` null.
  - Kết quả (14/12): `Live.Hit` 21/21; namespace `Live` 102/102 (gồm `FeedSilenceTests`, `SunwinHistoryTests`, `LiveRegistrationTests`);
    `Platform.Architecture.Tests` 96/96; build cả solution và `tools/live-monitor` 0 cảnh báo / 0 lỗi.
  - Đột biến (mỗi lần build `--no-incremental`, khôi phục bằng `git checkout --`): ghi ms ⇒ 8 đỏ; khung đầu không ghi hạn ⇒ 3 đỏ; bỏ nhánh `gS` ⇒
    4 đỏ; nối lại được kéo dài hạn ⇒ 2 đỏ; bỏ hạn dựng kết nối ⇒ 1 đỏ; khung `errC` coi là ván ⇒ 1 đỏ; không gấp đôi khi bảo trì ⇒ 2 đỏ; không
    bao giờ "ngắn" ⇒ 1 đỏ; seed chết chờ như thường ⇒ 1 đỏ; kết nối lúc seed chết log như thường ⇒ 1 đỏ. Khôi phục: 21/21 xanh, cây sạch.
- **L2c phần 2 — bộ ghi khung HITCLUB cho §7 đo 8** (lead cổng 14/12, sau L2e; chỉ chạy ở monitor, tắt mặc định).
  - `Hit/HitFrameRecorder.cs`; `HitFeedClient` nhận nó qua tham số tuỳ chọn, chỉ monitor truyền (`--hit-frames-dir`, chỉ HITCLUB 1310 / 1311,
    không B52; runbook của live monitor (repo Sunwin; gỡ khỏi repo này ở gói 2G)). Ghi nguyên văn khung mở / kết quả / nổ hũ (15005 / 15006 / 15100, 14005 / 14006 / 14100,
    `HitGame.JackpotCmd`: `T099/TXLiveMessage.ts:22`, `T775/XDLiveMessage.ts:24` của client Hitclub) của ván có `iJp`, từ khung mở tới khung
    mở kế; thêm ván thường đầu tiên mỗi game để so. Trần 5 ván iJp / game và 5 MB / tệp rồi dừng, không xoay vòng.
  - 🔴 Bí mật: token của seed (đọc từ khung đăng nhập) và uid của tài khoản feed (đọc từ khung xác nhận `[1, true, 0, uid, …]`) bị che ở mọi chỗ
    trong khung; uid che theo cả số (không che số dài hơn chứa nó). Thiếu token HOẶC uid ⇒ không ghi gì, Warning một lần mỗi game (lead cổng
    đồng ý 14/12). Lỗi I/O ⇒ log, dừng ghi game đó, feed chạy tiếp.
  - Sửa sau soát lead cổng 14/12: "nguyên văn" ở trên thành "khung viết lại sau khi che": che trên khung đã parse (bắt cả dạng escape
    JSON), đọc lại dòng trước khi ghi, còn bí mật thì không ghi; `Heard` không ném; khung hũ 15100 / 14100 ghi người bằng bí danh
    (runbook của live monitor (repo Sunwin; gỡ khỏi repo này ở gói 2G)). Đột biến của bản sửa: xem `docs/NHAT-KY.md`, mục bộ ghi khung.
  - Verify: che token + uid ở mọi vị trí và không che số khác; trần 5 ván + ván thường đầu + bỏ khung 15007; trần byte (1 000 B trong bài) báo một lần,
    game khác vẫn ghi; thư mục là tệp ⇒ Warning, không ném; thiếu token / uid / uid rỗng ⇒ không tệp; e2e: upstream giả gửi ván iJp ⇒ ba khung
    đúng thứ tự, uid trong khung 15100 bị che.
- **L2e — lõi tiền Live từ chối cược khi hạn cược hỏng** (ý lead chung 14/12, không chặn các bước khác). `LEAST()` của PostgreSQL bỏ qua
  NULL (`LiveBetStore.cs:111`): ván có `bet_close_at` null và `time_bet` sai đơn vị (ms ghi vào ô giây, đúng lỗi L2c sửa) là cửa cược mở
  ~13 giờ. Hỏng thì đóng (`CLAUDE.md` §3.2 ý 16): từ chối cược khi `bet_close_at` null, hoặc khi `time_bet` vượt một trần hợp lý (chốt lúc
  viết, theo số đo game Sunwin dài nhất), từ chối là "bị từ chối, chưa ghi gì".
  - Verify (PG thật): cược trên ván `bet_close_at` null bị từ chối, không dòng nào ghi; ván `time_bet` vượt trần bị từ chối; ván Sunwin
    hiện hành (305 / 306, có `bet_close_at`) vẫn nhận cược.
  - Đột biến: bỏ chặn ⇒ cược trên ván `bet_close_at` null được nhận ⇒ đỏ.
  - Đổi kho chung ⇒ chạy lại bộ Live Sunwin: 305 / 306, relay, `LiveGameListTests`, `LiveMigrationTests`, `LiveRelayModeTests`.
  - **Đã làm** (lead cổng 14/12 cho L2e đi trước bộ ghi khung: L2e chạy trong gamehost Sunwin, vào production ở lượt deploy kế, không chạm
    monitor). Một điều kiện SQL dùng ở hai chỗ của `Live/Money/LiveBetStore.cs`: CTE `dealer` của `OpenNextAsync` (không tạo ván của ta) và
    `ReadBettingAsync` (lô cược thấy `false` ⇒ `RoundClosed`, không ghi gì). Điều kiện: `bet_close_at IS NOT NULL AND (time_bet IS NULL OR
    time_bet <= 600)`.
  - Trần `MostTimeBetSeconds` = 600 s. Lý do: (1) cửa đo được của mọi nguồn ghi `time_bet`: Sunwin 305 35 s, 306 25–30 s
    (hợp đồng Tài Xỉu Live dòng 288 và Xóc Đĩa Live dòng 108-110 của Sunwin, repo Sunwin; bản bắt cũ của Sunwin: 16 / 16 khung 1955 có
    `endBettingTime`, `endBettingTime − startBettingTime` 30–35 s, `timeBet` 25–35), C5 30 s (`docs/THIET-KE-ROULETTE-C5.md:131`); HITCLUB
    chưa có số (§7 đo 3a); Volta không ghi `time_bet`. (2) Bên ghi của ta dài nhất là ván giả: `LiveFakeFeed.MostTime` 10 phút, lệnh
    `live-fake-round --bet-seconds 1-600` dùng cho e2e cục bộ ⇒ trần thấp hơn sẽ làm hỏng công cụ đó (bài ghim `MostTime ≤ trần`). (3) Cửa
    ≥ 1 s ghi bằng ms là ≥ 1000 > 600 ⇒ lỗi đơn vị luôn bị chặn. Phương án B (gấp đôi cửa đo dài nhất, ~96 s nếu HITCLUB 48 s) phải hạ
    `live-fake-round` xuống cùng số và chờ đo 3a; không đổi được gì về an toàn: khi `bet_close_at` có giá trị, `LEAST` không bao giờ dài
    hơn nó, nên trần chỉ là chốt bắt lỗi đơn vị.
  - Hành vi đổi với game đang chạy: không, nếu nguồn luôn gửi hạn (đo 9 xác nhận). C5 ghi `bet_close_at` null khi `timer` ≤ 0 — ván đó
    vốn không mở được (`first_seen_at + 0` đã qua); nối lại giữa pha cược với `timer` 0 sẽ làm phần còn lại của ván của ta từ chối cược
    (hỏng thì đóng).
  - Kết quả (14/12, trên 9f07679f): `LiveDealerWindowTests` 15/15 (PG thật: 7 dạng hạn × mở / không mở; lô cược trên ván đã mở bị từ chối
    khi hạn Dealer bị ghi đè null rồi ms, số dư và giao dịch không đổi, lành lại thì nhận; 305, 306, 313, 321, 2305, 2306 như feed của
    chúng ghi vẫn mở và nhận cược; ghim ván giả). Đột biến: CTE nhận mọi ván ⇒ 4 đỏ; lô bỏ chặn ⇒ 1; bỏ trần ⇒ 3; trần thành `<` ⇒ 1;
    `time_bet` null bị chặn ⇒ 2; hạn null được qua ⇒ 2.
- **L2d — relay lọc theo danh sách game bên nhận (R-A, tách khỏi L3 theo lead cổng 14/12).**
  - Nguồn: hằng `LiveRelaySource` ĐÓNG BĂNG đúng 13 game hôm nay (305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435), có test ghim;
    chú thích ghi rõ thêm game Live mới về sau KHÔNG sửa hằng này. Bên nhận không khai ⇒ hằng đó. Bên nhận khai ⇒ giao với danh sách game Live
    của nguồn (`LiveFakeFeed.Games` của bản nguồn); gid lạ bị bỏ, không lỗi; chuỗi không phải danh sách số ⇒ 400 như con trỏ hỏng. Lọc ở cả bốn
    bảng relay (đọc thay đổi và đọc đầy đủ: `Live/Relay/LiveRelaySource.cs:96-99`, `:128-144` và hai bảng Volta, vé).
  - Vé 316: CHECK vé video nhận 316 (`Sql/V450_live_four_more_games.sql:24`) nhưng không mã Live nào ghi 316 [ĐO: grep `316` trong `Live/`,
    `backend/src/Platform.Api/Live/`, `backend/src/Platform.GameHost/Games/Live/` không ra dòng nào] ⇒ hằng 13 game không làm bên nhận cũ mất gì;
    khẳng định bằng §7 đo 7.
  - Bên nhận: `LiveRelayClient` gửi danh sách game Live của bản mình (`LiveFakeFeed.Games`, khớp CHECK của DB mình: `LiveGameListTests`) theo
    cách `GET /gw/live-relay/v1/changes` nhận (`Live/Relay/LiveRelayClient.cs:204`; tham số chốt lúc viết). Hợp đồng relay v1
    (`docs/THIET-KE-NGUON-LIVE-CHUNG.md` §8.3) chỉ THÊM.
  - Không mất lịch sử: ván mã TX / XĐ chỉ có khi nguồn bật (L3), sau khi bên nhận đã chạy L2d.
  - Verify (PG thật): (1) bên nhận không khai, nguồn có ván gid ngoài 13 ⇒ không nhận dòng đó, nhận đủ 13 game, ở đọc đầy đủ lẫn đọc thay đổi;
    (2) bên nhận khai có gid mới ⇒ nhận ván gid mới vào DB nhận; (3) khai gid lạ ⇒ bỏ, không lỗi; (4) hằng ghim đúng 13 số.
  - Đột biến: bỏ lọc ⇒ (1) đỏ; thêm gid vào hằng ⇒ (4) đỏ. Chạy lại `LiveRelayModeTests` và mọi test relay hiện có.

### L3 — nguồn HITCLUB trong worker Sunwin, monitor đọc DB, relay (cần lead cổng + lead chung + chủ duyệt plan trước khi viết)

**26/12: thay bằng cách khác, đã làm (chat 05 đợt 4, lead duyệt).** Worker của mỗi cổng đọc bảng `/api/live/state` của trang livestream mỗi giây
(`Games/Live/Board/LiveBoardClient.cs`, khoá `Live:Board:Url`, compose `LIVE_BOARD_URL`, để rỗng là tắt): thẻ 1310 ⇒ ván 2305, thẻ 1311 ⇒ ván
2306. Không sửa repo Sunwin, không mở thêm kết nối nào tới nhà cung cấp.
- Mỗi lúc một yêu cầu, hạn 2 giây; trang lỗi thì lùi dần tới 30 giây. Thẻ im, bảng cũ hay đồng hồ lệch thì không mở ván mới.
- Ván đang mở mà không có kết quả sau 10 phút thì huỷ và hoàn cược, như các bàn C5 (`LiveBetStore`, `VoidAfter`).
- `timeBet` của bảng là mili giây, đổi ra giây (làm tròn lên) trước khi ghi.
- Phiên HITCLUB hết hạn sau khoảng hai ngày thì hai thẻ im và hai bàn không có ván. Trang admin "Đóng / mở game" ghi từ lúc nào.

Plan cũ dưới đây giữ để tham khảo, không làm nữa.

- `LiveOptions.Hit` (`Enabled`, `SeedDirectory`, `WebOrigin`); `AddLiveIngestion` đăng ký `HitLiveProvider` với `HitGame.TaiXiu(<mã TX>, …)`,
  `HitGame.XocDia(<mã XĐ>, …)` chỉ khi `Live:Enabled && Live:Hit:Enabled` (`Live/LiveServiceCollectionExtensions.cs:42-48` là khuôn);
  `HitSeedStore` chuyển từ `mon/` vào `Live/Hit/` (monitor dùng lại); `LiveOptions.Validate` từ chối `Hit.Enabled` khi Relay.
- Compose: `Live__Hit__Enabled: "${LIVE_HIT_ENABLED:-false}"`, `Live__Hit__SeedDirectory`, mount chỉ-đọc (§5.3); `DeployConsistencyTests` ghim
  dòng như `Live__Sunwin__Enabled` (`backend/tests/Platform.Architecture.Tests/DeployConsistencyTests.cs:247`).
- Monitor: `--hit-from-db` đọc mã chuẩn TX / XĐ bằng `LiveRoundSnapshotReader`, hiện ở thẻ 1310 / 1311; từ chối khởi động nếu thiếu
  `LIVE_MONITOR_DB` (như `mon/Program.cs:35-62`); `refresh.sh` + runbook runbook của live monitor (repo Sunwin; gỡ khỏi repo này ở gói 2G).
- Seed cho worker: S-B (§5.3).
- Verify: (1) công tắc tắt ⇒ không `HitFeedClient` trong DI và upstream giả đếm 0 kết nối sau N giây có seed (đột biến bỏ kiểm công tắc ⇒
  đỏ); (2) Relay + `Hit.Enabled` ⇒ khởi động chết (đột biến bỏ chặn ⇒ đỏ); (3) bật ⇒ ván từ upstream giả vào `game.live_round` của DB nguồn,
  rồi qua relay (L2d) vào DB một bên nhận có khai; (4) test Live Sunwin xanh: 305 / 306, relay, `LiveGameListTests`, `LiveMigrationTests`,
  `LiveRelayModeTests`, ở MessagePack và JSON nơi có dây.
- Bật nguồn: bước vận hành riêng (lead chung + chủ), thứ tự §2.2, kiểm bằng hiện vật như `docs/THIET-KE-LIVE.md` §4.6 (ván mới mỗi gid, khớp
  thẻ monitor, `live_round_conflict` = 0, keeper vẫn `inject 200`).

### L4 — dây Live đời B, hồ sơ, sảnh, REST lịch sử (plan dây riêng + một hợp đồng dây mới ở thư mục `cong/go88/` trước khi viết)

- Socket: phong bì lên `["6", zone, plugin, {cmd}]`, xuống `[5, {cmd}]`; đăng nhập `[1, zone, "", "", {agentId, accessToken, reconnect}]` — cùng
  khung với socket mini đời B (`backend/src/Platform.GameHost/Realtime/Dialects/SimmsJsonSocketDialect.cs`, đọc `accessToken`); ping `["7", zone, "1", n]`.
  Chỗ cắm: §5.4.
- Lệnh (DOI-CHIEU §6 việc 5): ảnh chụp 15000 / 14000 (`htr`, `bs`, `gS`, `rmT`, `tFB`, `tFP`, `wm` ở pha trả thưởng — Go88 đọc, Hitclub bỏ qua),
  mở ván 15005 / 14005, kết quả 15006 / 14006 (`wm` riêng từng người), tổng cửa 15007 / 14007, trả cược 15002 / 14002, cược lại 15010 / 14010,
  chat 15008 / 14008, lịch sử hũ 15011 / 14011 và các ô hũ (L5), vào / ra 15012 / 15013, `ps` 14016, tip 15017, 15019; lỗi `errC` 10005, `c` 3006 / 3007.
- Hồ sơ `configLivestream` (`urlCustomLiveGames`, không `livestreamGames[gid]` vì không video, `timeForBetting…` / `timeNgungCuoc…`, `pheXDLive`
  theo §6 câu 1, `siteKey` riêng); socket mini 10003 / 10004 cho ô sảnh; REST `getSlotsTransactionURL?game_id=vgmn_110|vgmn_109`.
- Chốt riêng: `wm` chỉ gửi cho chính người đó, không lộ cược / số dư người khác (đột biến gửi `wm` cho cả bàn ⇒ đỏ); cược sau hạn theo đồng hồ
  server bị từ chối, không ghi gì; ván không kết quả hoàn đúng một lần qua chuyển trạng thái có điều kiện (`docs/THIET-KE-LIVE.md` §5.6).
- e2e hai cổng bằng `LiveFakeFeed` (chỉ nơi không nguồn, không relay: `Live/LiveFakeFeed.cs:30-52`), qua dây; Go88 qua dây tới khi có build vá 11.
  Bài relay đưa ván gid mới vào DB cổng (L2d (2), L3 (3)).
- Vá client gom gói (DOI-CHIEU §6 việc 10) gửi làn Client.
- **Plan dây (lead cổng chốt bảy câu 14/12):** hợp đồng [`go88/HOP-DONG-LIVE.md`](go88/HOP-DONG-LIVE.md), mục 0. Các bước, mỗi bước gộp được
  riêng, không migration, không đường tiền mới (cược qua `ILiveBetDesk` đã có):
  - L4a — chỗ cắm D-A: đường `live` + zone `MiniGame2` của phương ngữ đời B (phục vụ ở chỗ zone Dual, như `Livestream` của Sunwin), đăng
    nhập / ping / thoát / đá như socket mini; `configLivestream` trong profile hai cổng; `/ws/live` ở `deploy/portal/Caddyfile`; ảnh chụp
    15000 / 14000 khi công tắc đóng ⇒ `errC 10005`. Lệnh Live không khai báo: bỏ qua như mọi lệnh lạ (bản nháp ghi "cmd 1": bỏ, client
    không cần trả). Verify: e2e socket thật (JSON) đăng nhập trên `live`, ping, 15000 / 14000 lúc công tắc đóng ⇒ `errC 10005`. Đột biến:
    bỏ zone khỏi `ServesZone` ⇒ đỏ; công tắc đọc lỗi coi là mở ⇒ đỏ.
    **Xong 14/12** (nhánh `portal/live-genb`, commit `0798ee62`). Khác plan một chỗ: L4a chưa phục vụ ván nào trên dây này nên ảnh chụp
    LUÔN là bảo trì, không đọc công tắc ⇒ phép đột biến "công tắc đọc lỗi coi là mở" dời sang L4b (chỗ đầu tiên đọc công tắc). Thêm: chữ
    `ShakeDisk` (tên zone Dual) gửi thẳng trên dây đời B không vào được zone nào (đăng nhập bị từ chối như trước L4a).
  - L4b — Tài Xỉu Live 2305: 15000 / 15001 / 15002 / 15005 / 15006 / 15007 / 15008 / 15012 / 15013, 15011 rỗng. Verify: e2e bằng
    `LiveFakeFeed` (công tắc mở trong DB test): cược 1 000 Tài ⇒ 15002 `b` 1 000; 15006 `wm` 1 970 chỉ tới người cược (socket thứ hai của
    bàn không thấy `wm`); cược sau hạn theo đồng hồ server ⇒ cmd 1 `c` 3001, không ghi gì; giữ hai cửa ⇒ từ chối; công tắc đóng ⇒ 15002
    cmd 1, không ghi gì, các khung khác `errC 10005` (câu 6). Đột biến: `wm` cho cả bàn ⇒ đỏ; bỏ kiểm hạn ⇒ đỏ; bỏ kiểm công tắc ở cược ⇒ đỏ.
    **Xong 14/12** (nhánh `portal/live-genb`, commit `f3d5f6d2`; lead cổng duyệt thiết kế 14/12). Khác plan: không `IDualGame` /
    `LiveGameCatalog` (lệnh khai ở `ZoneCommands.ForGenerationB`, người kể riêng — từ L4c là `LiveGenerationBNarrator<TGame>`); công tắc đọc qua
    `GameSwitchCache`, chưa đọc được ⇒ đóng (đột biến dời từ L4a); thêm bài host Sunwin không phục vụ plugin đời B; 15002 khai `ZoneStake`
    (cổng G1). `sid` = mã phiên của Dealer. Đột biến và số: `docs/NHAT-KY.md` mục L4b.
  - L4c — Xóc Đĩa Live 2306 (V1): như L4b với 14xxx, thêm 14010 (cả lô hoặc không gì; đóng ⇒ cmd 1), 14016, 606 / 202; ánh xạ `eid` 0..6
    ↔ cửa luật. Đột biến: đảo một cặp `eid` ⇒ đỏ.
    **Xong 14/12** (nhánh `portal/live-genb`, commit `e95aed06`; lead cổng duyệt thiết kế 14/12). Người kể, người xem, cách kể và lệnh của
    L4b thành phần CHUNG của hai game (`Games/Live/GenerationB/`), mỗi game một bản generic theo game — để mỗi người kể là một dịch vụ
    chạy nền có kiểu riêng (đăng ký bằng factory hai lần cùng một kiểu thì chỉ còn một). Phần riêng một game sau `ILiveGenerationBGame`,
    khung sau `ILiveGenerationBWire`; byte của TX giữ nguyên. Theo lời lead: thiếu tiền ở XĐ là 3000 (3006 làm trang rời bàn); 14010 kiểm
    từng `v`, `eid` lặp, tổng có kiểm tràn ⇒ 3001 không gửi lõi; 14016 `uid` chuỗi, `m` 0; 606 tối đa 1 khung / giây, chỉ khi mở. Không có
    202 (client chỉ đọc `tTU` ở đó, 606 đủ). Đột biến và số: `docs/NHAT-KY.md` mục L4c.
  - L4d — sảnh và REST: 10003 / 10004 trên socket mini, `lRs`; REST lịch sử `vgmn_110` / `vgmn_109`, XĐ ghi kết quả trong chữ `game_your_bet`
    (câu 7 đã đổi; luật tóm ở hợp đồng §5, Preview của làn Client đời B ĐẠT 14/12). Người theo
    sau thứ hai của 10001 ⇒ tổng quát hoá một lần thành danh sách (hợp đồng mục 0, dưới bảng).
    **Xong 15/12** (nhánh `portal/live-genb`, commit `bb97dbc3`; lead cổng duyệt năm câu 15/12). 10001 / 10002 của sảnh đời B đi qua danh sách
    `ILobbyFollower` (TX thường, TX Live, XĐ Live; TX MD5 không theo); icon Live là watch trạng thái của người kể, báo ở cuối lượt nhìn bàn.
    `lRs` dời sang L5 (lead cổng câu 3): sảnh không có dòng 10000 nào của 10110 / 10109. REST đọc bằng `LivePlayerRoundReader` (tách khỏi
    `LiveBetStore`, SQL giữ nguyên); chữ TX cùng hình XĐ. Đột biến và số: `docs/NHAT-KY.md` mục L4d.
  - **Bàn ảo, chat ảo — xong 26/12** (V810; `LiveGenerationBGuests.cs`, `LiveGenerationBGuestChat.cs`): một bộ cho cả hai game, phần riêng ở
    `ILiveGenerationBGame.Guests` (cửa, mức cược, cặp cửa đối nhau, lời nói). Khách chỉ hiển thị: không cược, không dòng DB, không sổ cái. Chỗ
    trong kho tên lấy của 305 và 306 (hai game Sunwin không chạy ở đây, đặt về 0).
  - L4e — vá client ẩn TV (bảo mật, đi trước; bắt buộc trước khi mở công tắc: hợp đồng mục 6), ghi CHỜ GÓI ở `VA-CLIENT.md` của cả hai
    cổng. Làn Client đời B đã làm (Go88 `638326123`, Hitclub `5e696be41`, Preview ĐẠT 14/12); vá ô lịch sử XĐ (L2) BỎ (câu 7 đã đổi).
  - Sau L4 — tip ảo người chia (15017 / 14017, `tDC`; AK 74 / RK 33): bước riêng, sau L5 cũng được (câu 4).
    - **15/12: lead cổng giao làm NGAY** (trong lúc L5 chờ đo 8). Đường tiền: điểm chưa chốt gửi lead trước khi mã; đột biến đủ (ký quỹ, trùng
      khoá, sổ cân, chặn khi công tắc đóng / bị cấm); chạm đối soát thì chạy trọn `Ledger *Reconcil*`.
    - **Xong 15/12** (nhánh `portal/live-genb` trên main `025e2089`, commit `252cd9f0` + bài `62cc5b5d`; lead cổng duyệt cả 6 điểm). Dây và chốt:
      hợp đồng `go88/HOP-DONG-LIVE.md` §2.4. Tóm: 13 món theo atlas, giá 1K…10M mỗi giá một món (đọc ngược số tiền → `iId`); `tDC` trong
      15000 / 14000; mỗi cú bấm một tip, nhịp 3 lệnh / 2 s theo người chơi; không đọc `sid` / `dN` / `dI` — người chia của bàn, mọi pha; nhận
      thì im + dòng `c` 999 cho cả phòng (cả người tip) + 317 qua outbox; từ chối 3000 kèm chữ; món lạ im; `Unknown` không gửi gì; `cH` có dòng tip
      với `dlN` và `dN` (XĐ thêm `iB` 0); tên người chia bỏ `<` `>`. Không migration, không đổi lõi tip của Sunwin, host Sunwin không nhận
      15017 / 14017. Đột biến và số: `docs/NHAT-KY.md` mục "tip người chia".
    - Lõi tiền có sẵn, dùng chung 13 game Live: `ILiveBetDesk.TipAsync` (`Games/Live/Shell/LiveBetDesk.cs:201-234`: số tiền 1…20M, cấm, bàn,
      bận) → `LiveTipStore.TipAsync` (một giao dịch: AK chính → AK 74 `LiveTips`, RK 33, khoá `live:tip:<request>`; phiên còn sống, công tắc mở,
      số dư dưới khoá; dòng chat `kind = 2` + `tip_id` ghi cùng giao dịch). Dòng chat của tip mang `TipAmount`, `DealerName`
      (`LivestreamChatStore.cs:24-31`), KHÔNG mang mã món. Phần kể đời B hôm nay biến mọi dòng thành dòng người chơi
      (`GenerationB/LiveGenerationBNarration.cs:160-164`) ⇒ dòng tip sẽ hiện tên + chữ rỗng.
    - Dây client (đọc qua agent 15/12, em kiểm lại TabTip :83-96, :176-178 và TX :1069-1070, :1021-1030; G = Go88 `6c6370ff7`, H = Hitclub
      `7c84fc633`; H = G cùng dòng trừ `TXLiveController`, `MiniGameNode`, `GameConfigManager`; thư mục H = G + 1):
      - Lên: `{cmd 15017|14017, eIds: [{eId: iId, q: 1}], sid, aid: 1, dN: dlN viết HOA, dI: -2}` (TX `T099/TXLiveRequestHandle.ts:114-127`, gọi
        G `TXLiveController.ts:1391-1393` / H :1384-1386; XĐ `T774/XDLiveWSRequestHandler.ts:101-114`, gọi `XDLiveController.ts:392-394`).
        Một cú bấm một lần gửi; không mã yêu cầu; KHÔNG có đếm ngược thật (`startCountdown` / `processUpdate` không ai gọi) ⇒ bấm hai lần
        là hai tip. Không có giá trong khung ⇒ bảng giá do server giữ.
      - Client chặn trước: `gold < v` ⇒ "Bạn không đủ tiền để tip"; socket CARD đóng ⇒ "Mạng chậm…" (`T640/TabTipDealerControler.ts:83-96`);
        chưa có tên người chia ⇒ "Tip hiện không khả dụng" (:176-178, :192-196).
      - Xuống: `tDC.iS[] {iId, v (giá, so với gold), iN (tên), dT (giây chờ, không dùng)}` ở 15000 (G :896-899 / H :890-893) và 14000
        (`XDLiveController.ts:710-714`); `updateData` chỉ chạy MỘT lần (:124-126, danh sách đóng băng); `tDC` thiếu `iS` ⇒ ném lỗi. Tối đa
        15 ô; ảnh có cho iId 1..13 (`tipDealerItem_`, `chatTipItem_` trong `_atlas/TaiXiuLive.plist`), iId lạ ⇒ ô không icon, vẫn gửi.
      - Trả lời 15017 / 14017: client BỎ QUA (G :1069-1070, XĐ :776-777). 15019 / 14019 `{iT, tDC}` bật / tắt tab (G :1071-1084, XĐ :778-790).
      - Thấy tip: CHỈ qua 15008 / 14008 `c: 999` `{tst, tU, dlN, iId, r?, rW?}` (G :993-1030, XĐ :629-671) → `T099/ItemChatLive.SetTip`
        (:51-67): "`tU` đã tip [icon `chatTipItem_<iId>`] cho `dlN`", không có số tiền; thiếu `tU` / `dlN` ⇒ "undefined"; tên chèn thẳng
        vào RichText (cần thoát `<`, `>`). `tst` trùng dòng trước ⇒ bỏ. Lịch sử `cH`: XĐ dòng có `iB` đọc `dN`, không có đọc `dlN`.
      - Số dư: client không tự trừ; `gold` chỉ đổi qua 317 `As.gold` trên socket card (`MiniGameNode` G :872-884 / H :867-879). Sổ cái đổi số
        dư thì 317 tự đi qua outbox — đã kiểm bằng bài đầu–cuối (317 mang vàng sau tip).
      - Lỗi: `[5, {cmd: 1, c, mgs}]` → popup `mgs` (`MiniGameNode` G :931-968); `c` 3001 / 3010 ⇒ im; XĐ `c` 3006 / 3007 ⇒ rời bàn / đăng ký
        lại (:620-626) — KHÔNG dùng cho tip. Server im ⇒ người chơi không thấy gì.
      - Socket mini `taiXiuLiveTipPlugin` (7511 / 7513 / 7515) và nút REST tip XĐ: không ai gọi ⇒ ngoài phạm vi. 15018 / 14018 top tip: không
        ai gọi. Bong bóng tip vẽ trong iframe TV (TV đã ẩn ⇒ không có); băng "tip trên cùng" cần `configLivestream.listTipOnTop` (chưa gửi).
    - Sáu điểm đã hỏi và lead cổng DUYỆT (15/12): bảng món và giá; đổi ngược giá → `iId` (bài: giá đôi một khác nhau); một cú bấm một tip +
      nhịp; bỏ `sid` / `dN` / `dI` (bài: `dI` giả, tiền vẫn về người chia của bàn); nhận im + dòng 999 + 317, từ chối 3000; `tDC` có, không
      15019 / `listTipOnTop`, `cH` mang cả `dlN` và `dN`, lọc `<` `>`.

### L5 — hũ theo ảnh luật (bước riêng sau L2; công tắc 2305 / 2306 KHÔNG mở trước khi xong)

- Luật trong ảnh (G = H, cùng tệp từng byte): TX "nổ hũ khi 4 hình máy slot trùng" (1111 / 2222 / 3333 về Xỉu, 4444 / 5555 / 6666 về Tài), hũ
  chia theo tỉ lệ cược; XĐ "đĩa trùng 4 hình slot", rồi chọn ngẫu nhiên 1 trong 7 cửa. Ảnh XĐ: "phần lớn phế được trích vào hũ".
- Client không nhận hình slot: chỉ có `iJp` (ván nổ), `jpV` (phần của mình), `tJpV` (quỹ) ở 15006 (`G:T099/TXLiveController.ts:1036-1060`) và
  `tJpV` ở 15000 (`:902`), 15100 / 14100 có tên trong bảng lệnh (`G:T099/TXLiveMessage.ts:22`, `G:T774/XDLiveMessage.ts:24`). Lần nổ phải là lời
  của nguồn như 305 / 306 (`docs/THIET-KE-LIVE.md` §5.17): bài học "luật làn tự suy ra nổ" đã từng chia hũ sai.
- Cần trước khi viết plan L5: §7 đo 8 (khung nổ thật của HITCLUB). Migration của L5 (mở hai CHECK hũ) cần số mới: V588 đã dùng cho VALIDATE (§2.3).
- Theo thiết kế hũ Live đã có (`docs/THIET-KE-LIVE.md` §5.14–§5.17): hũ ảo của cổng, nhà cái nạp đúng số phải trả, ván ta huỷ-hoàn thì không trả.
- **Trạng thái 15/12**: đo 8 CHƯA có. Lead gốc kiểm live-monitor: chạy 19 h, 0 dòng "HITCLUB frame recorder on", không có thư mục ghi.
  Bật cờ `--hit-frames-dir` cần chủ duyệt (khung 15100 / 14100 có người chơi thật của HITCLUB); lead gốc đã hỏi chủ, duyệt thì bật ở lượt
  restart monitor kế rồi chép tệp theo runbook của live monitor (repo Sunwin; gỡ khỏi repo này ở gói 2G). Lead cổng giao: soạn trước phần plan không phụ thuộc khung, CHƯA viết mã.
- **Công tắc 2305 / 2306 chờ hai việc** (lead cổng 15/12): chủ phát hành bản client mang L4e (vá ẩn TV, Go88 `638326123`, Hitclub `5e696be41`:
  có trong ứng viên `6c6370ff7` / `7c84fc633`, CHƯA có trong bản phát hành `41bdc9a86` / `a4589828e`, đo bằng `git merge-base --is-ancestor`),
  và L5. 2306 còn chờ bản sửa parser `d1` (§5 câu 1).

#### L5 — plan soạn trước (15/12; phần không phụ thuộc khung; chưa duyệt, chưa mã)

Không có đường tiền mới: L5 cắm 2305 / 2306 vào lõi hũ Live đã có (§5.14, §5.17 của `docs/THIET-KE-LIVE.md`), như C5 324 / 327 / 329 (§5.18).
1. **Migration V592** (EF `20261215010000`): hai CHECK tiền hũ `ck_live_jackpot_pop_game`, `ck_live_guest_close_game` thêm 2305, 2306 (DROP +
   ADD); `game.live_jackpot_start` thêm `(2305, 'infinity')`, `(2306, 'infinity')` như C5 (`Sql/V434_live_c5_jackpot_money.sql:20-28`: game mới
   bật bắt đầu "chưa", lần quyết đầu tiên của host đặt mốc).
   - Hai bảng nhỏ (dòng khách xoá khi quyết lần nổ; lần nổ hiếm) ⇒ một migration, ADD có kiểm ngay. Lead chung đếm dòng trên Sunwin trước
     deploy như V588; lớn thì tách NOT VALID + VALIDATE (cần thêm một số V).
   - Thử backfill trên DB có dòng mọi trạng thái (`PostgresFixture.MigrateThroughAsync`, `CLAUDE.md` §4: template rỗng là xanh giả).
   - Bài có sẵn `The_jackpot_money_tables_admit_exactly_the_games_whose_rules_pay_a_jackpot`
     (`backend/tests/Platform.Ledger.Tests/Live/LiveGameListTests.cs:59-82`) đổi danh sách thành 305, 306, 324, 327, 329, 2305, 2306 và mốc
     `2305=infinity,2306=infinity`. Đột biến: thêm gid vào CHECK mà luật chưa trả hũ ⇒ đỏ; luật trả hũ mà CHECK thiếu gid ⇒ đỏ.
2. **Luật** (`Games.TaiXiu.LiveBigSmall`, `Games.XocDia.LiveSevenGates`, thuần): khai `ILiveJackpotRules` (`Platform.Core/Live/ILiveRules.cs:54`).
   - `PoppedGates(resultRaw, jackpotRaw)`: TX một cửa — bốn hình trùng 1 / 2 / 3 ⇒ Xỉu, 4 / 5 / 6 ⇒ Tài (ảnh luật); XĐ một cửa do NGUỒN chọn
     ("chọn ngẫu nhiên 1 trong 7 cửa": ta không tự chọn). **Chờ đo 8**: `jackpotRaw` lấy từ ô nào, dạng gì; cửa XĐ nằm ở đâu.
   - `PoolSource` (số hũ cố định lúc mở hay đồng hồ chạy tới lúc khoá): **chờ đo 8** (`tJpV` ở 15000 / 15005 / 15006).
   - Cờ nổ của nguồn (`iJp`, đã ghi vào `is_jackpot` lúc mở, `Hit/HitFeedClient.cs:508`): chỉ dùng cho đối soát "nguồn nói nổ mà luật không thấy",
     không bao giờ cho tiền (§5.17).
3. **Feed** (`Hit/HitFeedClient`): ghi `jackpot_amount`, `jackpot_amount_at_result`, `jackpot_raw` của ván theo khuôn ghi-một-lần của V388.
   **Chờ đo 8**: ô nào của 15005 / 15006 / 15100 (14xxx) mang số hũ và kết quả hũ.
4. **Cược khách**: bàn đời B chỉ hiện cược người thật của ta (tổng cửa `LiveGenerationBNarration.cs:55, 69`; không có bàn ảo, không bot) ⇒ mỗi
   game đăng ký một `ILiveShownStakes` trả danh sách RỖNG (biết chắc: không có khách). Trả `null` thì mọi lần nổ bị phanh lý do 4, không trả.
   Đột biến: trả `null` ⇒ bài "nổ thì trả" đỏ.
5. **Tiền** (không viết mới): `LiveJackpotStore.DecideAsync` trước quyết toán; MỘT chuyển khoản `HouseCapital` (AK 31) → ví chính từng người,
   RK 34 `LiveJackpotPop`, khoá `live:jackpot:<ván ta>`; chia TRỌN số hũ của nguồn theo cược ở cửa nổ (`JackpotShares.Split`); ván ta huỷ-hoàn
   thì không trả; các phanh của §5.14 giữ nguyên. Thêm 2305 / 2306 vào `LiveJackpotStore.Games`.
6. **Dây** (đọc client trước khi mã, dẫn `file:dòng`): `tJpV` ở 15000 / 14000 (hôm nay 0); 15006 / 14006 `iJp`, `jpV` (phần của CHÍNH người đó,
   riêng từng người), `tJpV`; lịch sử hũ 15011 / 14011 `jpl[]` từ `LiveJackpotStore.ReadPopsAsync`. Khung 15100 / 14100: chờ đọc client.
7. **Đối soát**: các kiểm RK 34 có sẵn (`LivestreamJackpotPopPaidItsShares`, `…SharedAsItsAmountSays`, `…SharesAreItsRoundsBets`,
   `…PoppedAsItsRulesSay`) phủ game mới qua danh sách game. Chạy trọn `Ledger *Reconcil*` (luật lead gốc 15/12).
8. **Bài + đột biến (dự kiến)**: nổ ⇒ người ở cửa nổ được chia đúng tỉ lệ cược, Σ phần = hũ; ván huỷ-hoàn ⇒ không trả; thiếu số hũ ⇒ không trả;
   cửa lấy từ luật của ta thay lời nguồn (XĐ) ⇒ đỏ; `jpV` gửi cho người khác ⇒ đỏ; e2e đời B 15006 qua socket thật, PG thật.
9. **Câu cho lead khi có đo 8**: (a) lịch sử hũ hiện lần nổ của ta hay của nguồn (305 / 306: chủ chọn nổ thật Sunwin, §5.15 `docs/THIET-KE-LIVE.md`);
   (b) nguồn nói nổ mà luật không thấy cửa ⇒ không trả, chỉ báo (như §5.17) — giữ?

## 5. A/B — lead cổng chốt 14/12

### 5.1 Mã chuẩn — chốt B: 2305 / 2306 (cấp tạm theo `hitgo-CHUNG` §5; lead chung xác nhận lúc gộp)

- **A** — 1310 / 1311 (số thẻ monitor). + Monitor đọc DB không cần ánh xạ. − Trái `docs/cong/README.md` §5 ("không dùng dải 13xx") và
  `hitgo-CHUNG` §5; gắn danh tính game vào danh tính nguồn.
- **B (đề xuất)** — **2305 / 2306** = 2000 + gid bản Sunwin gần nhất (305 / 306), như Aviator 2506 = 2000 + 506. Trống: không số nào trong
  `backend/src` [ĐO]. + Đúng luật bảng §5; đổi nguồn về sau (vd. B52) không đổi mã game, sổ, admin. − Monitor ánh xạ 2305 → thẻ 1310, 2306 → 1311
  (vài dòng ở `mon/`). Ánh xạ gid client 10110 / `vgmn_110` ↔ 2305, 10109 / `vgmn_109` ↔ 2306 ở dây đời B.
- Dưới đây "mã TX" = 2305, "mã XĐ" = 2306.

### 5.2 🔴 Relay mang gid mới tới bên nhận CŨ — chốt R-A, làm ở L2d (§4)

- Nguồn relay không lọc theo game (`Live/Relay/LiveRelaySource.cs:96-99`, `:128-144`). Bên nhận áp từng dòng; một dòng hỏng làm vòng relay
  đọc lại đúng lượt đó mãi (`Live/Relay/LiveRelayClient.cs:63-87`). Bên nhận chưa có V587 gặp CHECK từ chối gid mới ⇒ **mọi** game Live của
  bên đó đứng.
- Bên nhận không chạy main của ta: server phụ `sunwindreamer` (bản chụp chạy độc lập, khoá relay cấp 29/11; nhật ký 12/12 "3 khoá sống").
  Hai cổng thì có V587 trước khi nguồn bật, nếu đúng thứ tự deploy.
- **R-A (đề xuất)**: bên nhận khai danh sách game nó nhận (tham số của `GET /gw/live-relay/v1/changes`, lấy từ `LiveFakeFeed.Games`); không khai
  ⇒ nguồn trả đúng 13 game hôm nay (danh sách đông cứng). Bên nhận cũ không đổi gì. Đổi hợp đồng relay v1 (`docs/THIET-KE-NGUON-LIVE-CHUNG.md`
  §8.3) theo hướng chỉ thêm, kèm test hai chiều.
- **R-B**: cột danh sách game trên `game.live_relay_consumer` (một migration mới), lead ghi cho từng khoá. Thêm một lần ghi DB Sunwin mỗi khoá.
- **R-D**: báo server phụ gộp V587 trước khi bật nguồn. Mong manh: hai codebase độc lập.

### 5.3 Seed HITCLUB cho worker — chốt S-B, thuộc L3 (đụng monitor: chờ lead chung + chủ)

- **S-A**: mount nguyên thư mục seed HITCLUB của monitor vào worker. − Thư mục đó còn chứa bản dump localStorage của keeper (fingerprint, khoá
  crypto: `deploy/live-monitor/hit-keeper.js:18-19`): worker không cần mà vẫn đọc được.
- **S-B (đề xuất)**: endpoint `/api/live/hit-seed` của monitor ghi thêm một bản `hit-seed.json` vào thư mục riêng chỉ chứa tệp đó (đổi
  tên tạm rồi rename như hôm nay: `mon/Program.cs:618-621`); worker mount thư mục đó. Keeper không đổi.
- Cả hai: phải đo chủ, mode của tệp để worker (không root) đọc được (§7 đo 5).

### 5.4 Chỗ cắm dây Live đời B — chốt ở plan dây L4; nghiêng về D-A nếu mã client chứng minh socket Live dùng đúng khung đăng nhập `accessToken` của socket mini; bàn với làn Phương ngữ

- **D-A (đề xuất)**: đường thứ ba `live` của phương ngữ đời B, cùng máy đăng nhập / ping / đá phiên / cấm game với `card`, `mini`; lệnh theo
  (zone, plugin, cmd) trong bảng `ZoneCommands` của đời B. Chạm tệp nóng `SocketDialects.cs`, `ZoneCommands` (`hitgo-CHUNG` §8).
- **D-B**: socket riêng qua `ILiveRoutes` như Volta / C5 (`backend/src/Platform.GameHost/Games/Live/LiveRoutes.cs:8-19`) — tự làm lại đăng nhập
  bằng token.

## 6. Câu hỏi cho chủ dự án và các chốt

Chủ chốt 14/12 (nguyên văn, `H:\giao-viec\hitgo-CHUNG.md` §9): "Và tôi nghĩ không phải bắt buộc gì cũng theo client cái gì nâng cấp được theo
backend được , theo những gì mình đã có thì nên theo , có thể cho phép sửa client , còn nào client cùi thì mình có thể nâng cấp , đã làm thì
phải chất lượng , đừng có sợ mà làm khó bản thân ." Lead cổng áp: mặc định theo backend đã có, client kém thì vá client qua làn Client,
không hỏi chủ từng vá; tỉ lệ / bảng trả thưởng mới vẫn hỏi chủ. Câu 1 chủ trả lời 14/12 (luật theo ảnh client); câu 3 đính chính theo
câu trả lời đó; câu 2, 5 lead cổng chốt 14/12; câu 4 (mã chuẩn) là việc của lead (§5.1).

1. **Tỉ lệ trả — CHỦ TRẢ LỜI 14/12** (nguyên văn, `H:\giao-viec\hitgo-CHUNG.md` §9): "Luật thì theo ảnh client go88 , hitclub , còn nếu
   trong ảnh luật nó không có thì theo ý của bạn , còn nó có bất buộc theo nó không tự sửa". Ảnh luật của hai client giống nhau từng byte
   (`assets/_atlas/TaiXiuLiveFaq.png`, `assets/_atlas/XDLiveFaq.png`: cùng sha256 ở G và H; đọc lại nguyên chữ 14/12, khung `noiDungTraThuong`).
   - TX — **1,97 gồm vốn (19 700 phần vạn)**: "Tỷ lệ trả thưởng khi đặt vào Tài, Xỉu là 1 ăn 1.97" và "Tỷ lệ trả thưởng đã bao gồm tiền
     cược". Bộ ba tính theo tổng (khung `noiDungCachChoi`: "Tài: Tổng điểm 3 viên xúc xắc >= 11", "Xỉu: … <= 10"; ảnh không có ngoại lệ). Ảnh
     không sửa; đề xuất 1,98 trước đó bỏ.
   - XĐ — **(a)**: "Tỷ lệ trả thưởng đã bao gồm tiền cược"; "Công ty sẽ thu phế trên cửa thắng và phần lớn phế được trích vào hũ"; bảng: Lẻ
     (1 trắng 3 đỏ, 3 trắng 1 đỏ) 1:2 · Chẵn (2 đỏ 2 trắng, 4 đỏ, 4 trắng) 1:2 · 4 đỏ 1:16 · 4 trắng 1:16 · 1 trắng 3 đỏ 1:4 · 3 trắng 1 đỏ 1:4 ·
     2 đỏ 2 trắng 1:2.65. Ảnh KHÔNG nói phế tính trên tổng tiền trả hay trên tiền lời ⇒ lead cổng chốt: **2 % trên tiền lời**, nhãn là tổng:
     Chẵn / Lẻ 1,98 · 2Đ2T 2,617 · 3Đ1T / 1Đ3T 3,94 · 4Đ / 4T 15,7 (19 800 / 26 170 / 39 400 / 157 000 phần vạn). Nhãn phế: `pheXDLive` = "2".
     **Cách ghi — lead cổng chốt 14/12 (cách B):** `Returns` = bảng ảnh gồm vốn (20 000 / 26 500 / 40 000 / 160 000) + `RakeBp` 200 trên phần lời,
     vào tài khoản phế tường minh (`CLAUDE.md` §3.2 ý 7): ⌊cược × tỉ lệ⌋ rồi phế ⌊lời × 200 / 10 000⌋; phần lẻ của phép phế ở lại với người
     chơi. Người chơi nhận đúng các nhãn trên với mọi cược bội 1 000. Luật chủ 14/12 "có trong ảnh thì bắt buộc theo" thắng quyết định 12/11
     "không phế cho Live"; quyết định đó vẫn giữ cho 305 / 306 Sunwin.
   - Tiền: tỉ lệ là số nguyên phần vạn, chia làm tròn xuống, phần lẻ theo `LiveSettlement` (`CLAUDE.md` §3.2 ý 8).
   - XĐ: luật viết được ngay; chỉ dùng với công tắc đóng tới khi có §7 đo 1 (đỏ / trắng của `d1`). Đo 1 xong 14/12: `d1` = trắng; công tắc
     2306 vẫn đóng tới khi bản sửa parser lên production (và các điều kiện khác của L4 / L5).
2. **Video — chốt (a) tắt** (lead cổng 14/12; không phải luật trong ảnh nên giữ): không `livestreamGames[gid]` trong hồ sơ; ẩn TV bằng vá client qua làn Client. Không hỏi chủ.
   (Đã loại: V-B của 305 / 306 với trang tự host — hình bàn Sunwin không khớp ván HITCLUB; vé HITCLUB khoá tên miền + IP.)
3. **Hũ — (b) bắt buộc** (lead cổng đính chính 14/12 theo lời chủ ở câu 1: ảnh luật CÓ ghi luật hũ ⇒ theo ảnh; bỏ chốt (c) "không hũ + vá
   giấu khung" trước đó). Hũ ảo của cổng trả theo luật ảnh, lần nổ theo lời của HITCLUB, theo thiết kế hũ Live đã có. Bước riêng L5 (§4),
   migration số mới (V588 đã dùng cho VALIDATE), cần §7 đo 8 trước. Công tắc 2305 / 2306 không mở trước khi L5 xong.
4. **Mã chuẩn — bỏ khỏi câu hỏi chủ**: 2305 / 2306 (§5.1).
5. **Nguồn sửa / huỷ kết quả sau khi đã chốt — chốt giữ chính sách Live hiện có** (lead cổng 14/12; không phải luật trong ảnh): kết quả đầu là chốt, quyết toán theo nó;
   bản sửa chỉ ghi `game.live_round_conflict`, không động tiền; huỷ-hoàn tay một ván bằng `live-void`. Không hỏi chủ.

### 6.1 Vá client phát sinh (gom gửi làn Client khi tới L4; ghi vào gói gửi soát mục "người chơi thấy gì khác")

- Ẩn TV / khung video của hai game (câu 2). Ghi CHỜ GÓI ở `VA-CLIENT.md` của hai cổng (mục L1), 14/12.
- Ô lịch sử cược Xóc Đĩa Live hiện số đỏ / trắng (hợp đồng `go88/HOP-DONG-LIVE.md` mục 0 câu 7; mục L2 của `VA-CLIENT.md` hai cổng).
- Ảnh luật không sửa (câu 1, câu 3).
- Các vá DOI-CHIEU §6 việc 10.

## 7. Yêu cầu đo (gửi lead cổng; làn không SSH, không mở socket upstream)

| # | Đo gì | Cách đo | Rủi ro với phiên keeper | Khi nào cần |
|---|---|---|---|---|
| 1 | 🔴 `d1` của XĐ HITCLUB là số đồng đỏ hay trắng | Trên dashboard monitor, mở popup video thẻ 1311; với ≥ 5 ván có `d1` khác 2 (0, 1, 3, 4 — chỉ ván 2 không phân biệt được; sửa 14/12, bản trước ghi "chỉ ván lẻ" nhưng 4Đ / 4T cũng đảo), đếm đồng đỏ trên hình rồi so `d1` của thẻ (`"<d1> đỏ"`). Ghi sid, `d1`, số đỏ thấy | Không mới: popup là đường xem video hằng ngày (auth-verify HTTP trong trình duyệt người xem; keeper cũng verify mỗi 2 phút) | Trước khi mở công tắc XĐ ở bất kỳ đâu; L2b dùng kết quả |
| 2 | Hai socket trên một tài khoản có bị đá / câm không | **Không thử riêng.** Plan không bao giờ để hai bên của ta cùng giữ (§2.2). Đo ở lúc chuyển: 30 phút sau khi bật worker, ván mới mỗi gid trong `game.live_round`, thẻ monitor tươi, `hit-keeper` vẫn `inject 200`, log worker không có chuỗi nối lại | Thử hai socket thật có thể làm token chết ⇒ cần chủ đăng nhập lại có captcha: không đáng | Lúc bật nguồn (sau L3) |
| 3 | Chu kỳ ván (`tFB`, `rmT`, khoá sớm) | (a) Trước L3: `docker exec live-monitor curl -s 127.0.0.1:8899/api/live/state` mỗi 5 s trong 30 phút, lọc thẻ 1310 / 1311 (sid, `betOpenAt`, `betCloseAt`, `timeBet`, giờ kết quả). (b) Sau bật nguồn, công tắc đóng: `SELECT` chỉ-đọc `game.live_round` 24 giờ (`bet_close_at − bet_open_at`, `result_at − bet_close_at`, khoảng giữa hai ván) | Không: chỉ đọc | (a) cho `CloseMargin` đầu; (b) trước khi mở công tắc |
| 4 | Nguồn có gửi kết quả khác cho ván đã chốt không | `docker logs live-monitor` 7 ngày gần nhất, đếm dòng `HIT feed (game 1310|1311): round … already … but upstream now says` (`Hit/HitFeedClient.cs:699`) | Không: chỉ đọc | Biết tần suất bất thường; chính sách đã chốt (§6 câu 5) |
| 5 | Chủ / mode của `hit-seed.json` và thư mục seed HITCLUB; uid của worker | `stat` tệp và thư mục; `docker exec platform-worker-1 id` | Không | Trước L3 (§5.3) |
| 6 | Monitor dùng proxy nào cho HITCLUB | `docker inspect live-monitor` (đối số `--proxy`, che mật khẩu) so `Live__ProxyUrl` của worker | Không | Trước L3: worker phải ra cùng IP |
| 8 | 🔴 Khung nổ hũ thật của HITCLUB (cho L5) | Thân nguyên văn (che token) của 15005 / 15006 / 15100 và 14005 / 14006 / 14100 quanh ít nhất một ván `iJp = true` mỗi game, và một ván bình thường để so: ô nào mang lần nổ, hình slot (nếu nguồn gửi), cửa được chọn ở XĐ, số quỹ trước / sau. Không có bản ghi sẵn ⇒ bộ ghi khung của monitor (§4 L2c phần 2, cờ `--hit-frames-dir`, lead chung bật khi publish lại monitor) | Không, nếu từ bản ghi có sẵn hoặc từ socket mà worker đã giữ | Trước plan L5; công tắc không mở trước L5 |
| 9 | Có ván Live nào ghi `bet_close_at` null không (L2e chặn chúng) | `SELECT game_id, count(*) FILTER (WHERE bet_close_at IS NULL), count(*) FILTER (WHERE time_bet > 600), count(*) FROM game.live_round WHERE first_seen_at > now() - interval '7 days' GROUP BY 1 ORDER BY 1` (chỉ đọc) | Không | Trước deploy L2e: 0 dòng null ở game đang cược ⇒ L2e không đổi gì với người chơi |
| 7 | DB Sunwin có vé video gid ngoài 13 game không | `SELECT game_id, count(*) FROM game.live_video_token GROUP BY 1` (chỉ đọc) | Không | Trước gộp L2d: khẳng định hằng 13 game không làm bên nhận cũ mất vé |

Đo 1 — bằng chứng mới từ client (làn Live đời B, 14/12, đọc khi viết L2b; video vẫn là phép quyết định):
- Trong chính game của 2306 (controller V1, `vgmn_109`, lệnh 14xxx): `showResult` vẽ `d1` đồng `chipDo` (`T775` / `T774
  XDLiveController.ts:1017-1026`) nhưng sáng cửa `listBtnEntry[d1]` (`:1043-1049`; cửa `eid` = số đồng TRẮNG: 0 4 Đỏ … 4 4 Trắng) và lưu cầu
  `d = 4 − d1` (`:1027-1034`, `:1420-1430`).
- Bản V2 (`H:T770` / `G:T769 XDLiveControllerV2.ts:1032-1056`) bỏ hẳn chỗ vẽ `chipDo`, chỉ giữ sáng cửa và cầu (`:1038`, `:1396`). Nhưng V2
  là game KHÁC: `vgmn_111`, lệnh 16000–16020, plugin `xocdia_live_v2_gateway_plugin` (`T769/XDLiveMessageV2.ts:2-23`,
  `XDLiveWSRequestHandlerV2.ts:15-23`), sảnh không có lối vào (`T589/LobbyGameLaunchHandler.ts`) ⇒ chỉ là bằng chứng phụ (sửa 14/12: bản
  trước coi V2 là bản mới của cùng game).
- Nhãn cầu (`:1242`, V1 `:1220`): ván lẻ ghi `1 == d ? "3" : "1"`, ván chẵn ghi `d`. Bảng "KẾT QUẢ / MÔ TẢ / KÝ HIỆU" trong ảnh luật
  `XDLiveFaq.png` (cùng byte ở G và H) ghi 4 đỏ "4", 4 trắng "0", 2 đỏ 2 trắng "2", 1 trắng 3 đỏ "1", 3 trắng 1 đỏ "3". Cả năm dòng chỉ khớp
  khi `d1` = số đồng TRẮNG; với `d1` = số đỏ thì sai bốn dòng trên năm.
- ⇒ Ba nguồn trong client (sáng cửa, cầu, bảng ký hiệu của ảnh) cùng nói "trắng"; chỉ hình vẽ của V1 nói "đỏ". Nếu video xác nhận "trắng":
  sửa một chỗ ở `Hit/HitResultParser.cs` (lưu `4 − d1`, giữ quy ước "kết quả = số đỏ" của luật 306 / 2306), cùng chữ của thẻ 1311 trên
  dashboard. Luật L2b không đổi. Tới khi đo xong, công tắc 2306 vẫn đóng.

Kết quả (lead chung đo 14/12, chỉ đọc):
- Đo 4: log monitor chỉ giữ ~35 giờ (từ 12/12 20:45Z, quay vòng 50 MB × 5): 72 197 dòng "HIT feed (game 131x)", **0** dòng "already … but
  upstream now says". Không cần đủ 7 ngày: chính sách đã chốt (§6 câu 5) không đổi theo tần suất, và sau L3 mỗi lần như vậy là một dòng
  `game.live_round_conflict` giữ mãi.
- Đo 5: `/opt/live-monitor/seed-hit/hit-seed.json` root:root 644, thư mục 755 ⇒ worker uid 1654 đọc được. Cùng thư mục còn `hit-seed-test.json`
  (600) ⇒ S-B (thư mục riêng chỉ một tệp) là đúng.
- Đo 6: worker ra qua `live-gost:1080`; `live-gost` có chặng `-F` trùng proxy của monitor ⇒ cùng IP ra với monitor. L3 không cần thêm proxy.
- Đo 3a: đang chạy (30 phút), chờ tệp tóm tắt.
- **Đo 1 (14/12, xong):** `d1` của Xóc Đĩa Live HITCLUB (1311) là **số đồng TRẮNG**; số đỏ trên video = 4 − `d1` ở mọi ván phân biệt được
  (đếm trên popup video của dashboard, chỉ đọc; lead chung chuyển lead cổng):

  | sid | `d1` | đỏ trên hình | trắng |
  |---|---|---|---|
  | 1022340 | 4 | 0 | 4 |
  | 1022334 | 3 | 1 | 3 |
  | 1022336 | 1 | 3 | 1 |
  | 1022337 | 1 | 3 | 1 |
  | 1022338 | 1 | 3 | 1 |

  Đối chứng `d1` = 2 (1022333, 1022330): 2 đỏ + 2 trắng. Loại 1022339 (hai ván chốt cách ~4 s, khung dính đĩa ván sau). Video khớp vế "sáng cửa
  + cầu `d = 4 − d1`" của controller V1, bác vế vẽ `chipDo`. Sửa: `Hit/HitResultParser.cs` lưu 4 − `d1` (gói "d1 = trắng", bài
  `Live/Hit/HitXocDiaResultTests.cs` dùng đúng bảy ván trên); luật 2306 không đổi; tầng dây L4 gửi lại `d1` = 4 − số đỏ.
  🔴 1321 (Xóc Đĩa B52) đi qua cùng bộ đọc nên cũng lưu 4 − `d1`, mà **chưa đo**: phải đo riêng (như đo 1, trên video của nó) trước khi bàn
  nào dùng kết quả 1321 (lead cổng 14/12). Ghi cả ở chú thích `XocDia` của `Hit/HitGame.cs`.
- 1310 / 1320 nối lại mỗi ~4 s (lead chung đo 14/12, chỉ đọc): token trong seed đã chết; nguồn nhận đăng nhập, gửi lịch sử rồi đóng sau vài
  giây. Hết lúc 06:40Z khi seed mới được ghi. Giả thuyết keeper đá ta (G1) và nhịp ping (G3) bị bác bằng số đo. L2c (c) nhận ra chuỗi đó.
- 1311 / 1321 không một dòng log trong 30 giờ: tác vụ kẹt trong `ConnectAsync` không hạn (H2). L2c (a) sửa cho bản sau; bản đang chạy chỉ
  hết kẹt khi monitor khởi động lại — thay đổi production, chủ quyết, làn không làm.

- `CloseMargin` tạm dùng (lead cổng đồng ý 14/12) trước khi có số đo: 5 s cho cả hai game (client mặc định "ngừng cược 5 s": `G:T606/GameConfigManager.ts:291-294`), lớn
  hơn mặc định 3 s (`Live/Money/LiveMoneyRecords.cs:73`).

## 8. Rủi ro và việc chưa làm

- Bot: chưa bật bàn bản mới (bot cổng đang tắt chờ chủ cài) — ghi nợ ở nhật ký khi gộp L4.
- Cần gạt admin: kết quả là của nguồn, không có "set kết quả"; có huỷ-hoàn ván (`live-void`) như 305 / 306. Auto thua không áp cho Live (không có
  trong `AutoLose.tsx`).
- Trần phiên HITCLUB (~2 ngày, theo làn HITCLUB) và token chết ⇒ nguồn tắt; ván treo hoàn theo luật lõi (VoidAfter 10 phút).
- `HitFeedClient` dùng chốt im lặng riêng (50 s khung, 120 s ván: `Hit/HitFeedClient.cs:51, 63`; ván gấp đôi khi nguồn báo bảo trì, L2c), không dùng `GameSilence` giãn dần của §4.7:
  giữ nguyên ở L3, xem lại sau khi đo chu kỳ.
