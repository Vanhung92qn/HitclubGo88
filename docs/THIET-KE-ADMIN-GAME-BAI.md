# Thiết kế: Mục admin "Game bài"
Ngày: 2026-11-05 · Trạng thái: 🟢 LIVE — bước 1 từ 2026-11-05 (`ca6f6e2`); bước 2–6 từ 2026-11-05 (`5b76025`, V210–V212). Chờ chủ dự án thử giao diện (§9).

> Bối cảnh sandbox: xu ảo, chủ dự án = admin = người chơi duy nhất (`TINH-NANG-CHO-PHEP.md`). Xem bài úp ở trang admin là tính
> năng được duyệt.

## Mục lục
1. Yêu cầu và plan đã duyệt
2. Nguyên tắc
3. Nguồn dữ liệu (V210)
4. Bước 2 — Tổng quan + Bàn & ván dở (đã làm)
5. Bước 3 — Lịch sử ván + phát lại (đã làm)
6. Bước 4 — Thống kê + Người chơi (đã làm)
7. Bước 5 — Xem bàn trực tiếp + thao tác (đã làm)
8. Bước 6 — Vận hành (đã làm)
9. Cách kiểm sau khi deploy

---

## 1. Yêu cầu và plan đã duyệt

Yêu cầu của chủ dự án (2026-11-02): "Mục Riêng Dành Cho game Bài, Quản Lý game Bài, Theo Dõi Thống Kê Game Bài, tất tần tật mọi
thứ về game bài không bỏ xót gì, ví dụ như bàn dở thì trong admin cũng biết bàn nào bàn dở".

Plan 6 bước, chủ dự án duyệt 2026-11-03 ("Duyệt, làm lần lượt"):

| Bước | Nội dung | Trạng thái |
|---|---|---|
| 1 | Vào giữa ván thấy bài trên bàn (server + client, cả 7 game) | **LIVE** 2026-11-05 (`NHAT-KY.md`) |
| 2 | Nhóm menu "Game bài": Tổng quan + Bàn & ván dở (chỉ đọc DB) | Mã xong trên nhánh, chưa deploy |
| 3 | Lịch sử ván + phát lại từ `card_round.record` | Mã xong trên nhánh, chưa deploy |
| 4 | Thống kê + Người chơi game bài | Mã xong trên nhánh, chưa deploy |
| 5 | Xem bàn trực tiếp (có bài úp) + thao tác: đóng bàn, huỷ ván kẹt, đóng/mở game bài | Mã xong trên nhánh, chưa deploy (V211) |
| 6 | Vận hành: máy chủ bàn, lịch sử công tắc, ván cách ly, ván lâu, chip kẹt, mua chip, báo quây, nhật ký, đối soát gần nhất | Mã xong trên nhánh, chưa deploy (V212) |

Hai lựa chọn chủ dự án đã chốt: xem bàn trực tiếp **hiện cả bài úp**; thao tác gồm **đóng bàn, huỷ ván bị kẹt, đóng/mở game bài**.

## 2. Nguyên tắc

- **Các trang đọc, không ghi.** `backoffice_app` chỉ có quyền `SELECT` theo cột trên các bảng bàn bài. Mỗi thao tác của bước 5
  đi qua một hàm riêng (vai trò `NOLOGIN` riêng làm chủ) và ghi `audit.event`.
- **Không chạm đường tiền.** Số tiền trên trang đọc từ cột đã quyết toán (`card_round.rake`, `card_round_seat.net`) và từ
  `ledger.account.balance`; trang không tính lại tiền.
- **Không lộ thứ không cần.** `card_round_seat.login_ip` và `device_id` không được cấp quyền đọc.
- **Một ảnh chụp cho một trang.** "Bàn & ván dở" đọc bàn và ghế trong cùng một giao dịch `REPEATABLE READ`, để không bao giờ
  hiện một ghế ở bàn mà lần đọc đó không liệt kê.
- **"Hôm nay" tính từ 00:00 giờ Việt Nam** qua `BusinessCalendar` (quy tắc 14 của `CLAUDE.md`).
- Bước 5 (xem bàn trực tiếp): host chỉ ghi trạng thái bàn ra DB **khi trang đang mở** — không tốn gì lúc không ai xem.

## 3. Nguồn dữ liệu (V210)

`V210_card_admin_read.sql` (EF `20261105000000_CardAdminRead`) cấp cho `backoffice_app` quyền đọc:

| Bảng | Cột |
|---|---|
| `game.card_table` | id, game_id, host_slot, host_epoch, stake, seats, status, opened_at, closed_at, close_requested_at |
| `game.card_round` | mọi cột trừ `hold_applied`, **có `record`** (bước 3 phát lại từ đây) |
| `game.card_round_seat` | mọi cột trừ `login_ip`, `device_id` |
| `game.card_seat` | mọi cột |
| `game.card_host` | slot, state, epoch, heartbeat_at, ready_at, retire_by, suspect_at |
| `game.card_host_switch`, `game.card_report` | mọi cột |
| `game.card_buy_in` | seat_row_id, n, applied, refusal, intent, answered_at |

Dải migration của làn này: **V210–V219**; mã EF từ `20261105000000`.

Kiểm: `BackofficeSchemaTests.Column_privileges_are_the_current_set` có thêm 9 dòng V210 (gồm `login_ip`/`device_id` phải `false`).
Ba truy vấn của trang đã chạy dưới `SET ROLE backoffice_app` trên DB production trong một giao dịch rồi `ROLLBACK` (2026-11-05):
không lỗi quyền, dưới 0,1 s.

## 4. Bước 2 — Tổng quan + Bàn & ván dở (đã làm)

**Backend**
- `Platform.Infrastructure/Backoffice/CardTablesAdmin.cs`:
  - `GlanceAsync(since)` trả một `CardGameGlance` cho mỗi game.
  - `OpenTablesAsync()` trả các `CardOpenTable`, mỗi bàn có `CardLiveRound` (ván đang chơi) và danh sách `CardTableSeat`.
- `Platform.Admin/AdminCardTableEndpoints.cs`: `GET /api/admin/card-tables/overview` và `GET /api/admin/card-tables`. Cả hai cần
  phiên đăng nhập admin.

**Trang (SPA)**: nhóm menu mới **"Game bài"**, gồm "Tổng quan", "Bàn & ván dở", và hai trang cũ chuyển vào nhóm này: "Bot game
bài", "Can thiệp game bài".
- **Tổng quan** (`CardOverview.tsx`):
  - 4 ô số: bàn mở / bàn đang có ván, người / bot đang ngồi, ván hôm nay / ván có người, phế hôm nay / ròng của người và bot.
  - Hộp "Cần xem" nêu các trường hợp: ván cách ly, ván chơi quá 45 phút, công tắc đóng, ván huỷ-hoàn hôm nay.
  - Bảng theo game: công tắc, bot, bàn, ván, huỷ · cách ly, phế (trong ngoặc là phần của ván dàn sẵn), nhà trả (cùng cách ghi;
    từ 2026-12-17, Cào Rùa R9: thưởng J♥ Q♥ K♥, mọi game khác 0), ròng. Ở các ván có người: người ròng + bot ròng + phế = nhà trả.
- **Bàn & ván dở** (`CardTables.tsx`):
  - Mọi bàn mở. Lọc theo game và theo bàn (mọi bàn / đang có ván / có người / chỉ bot).
  - Mỗi bàn cho biết ván đang chơi (số ván, chạy bao lâu, mấy ghế được chia).
  - Bấm vào một bàn để xem từng ghế: tên, BOT/TEST/VIP…, được chia hay ngồi xem, số dư ví, ngồi được bao lâu.
- Hai trang tự làm mới mỗi 5 giây. Phần dùng chung (tên game, định dạng tiền và giờ, nhãn người chơi) ở `cardGames.ts`.

## 5. Bước 3 — Lịch sử ván + phát lại (đã làm)

**Backend**
- `Platform.Infrastructure/Backoffice/CardRoundsAdmin.cs`:
  - `RoundsAsync(CardRoundQuery)` trả một trang `CardRoundLine`, mới nhất trước, mỗi ván kèm các ghế (`CardRoundSeatLine`).
    Lọc theo game, bàn, trạng thái, người chơi (id, tên đăng nhập hoặc tên hiện, không phân biệt hoa thường), chỉ ván có người.
    Trang sau là các ván có id nhỏ hơn `before`; mỗi trang 50 ván.
  - `RoundAsync(id)` trả `CardRoundDetail`: dòng ván, tham số, phế và gốc phế, lý do huỷ / cách ly, và bản chép (`record`).
- `Platform.Admin/CardReplays.cs` đọc bản chép **bằng chính kiểu transcript của từng game** (`Decode` của game, không đọc
  lại định dạng lần thứ hai), trả `CardReplay`:
  - bài chia của mọi ghế, kể cả ghế đã úp bỏ;
  - từng bước (`ReplayStep`): ai, loại nước, lá, tiền tố, có phải máy đánh hộ không. Poker / Xì Tố có thêm vòng sau bước đó;
  - Phỏm: lá bốc lấy từ nọc theo thứ tự, lá ăn là lá vừa đánh. Bản chép không ghi hai lá này (luật không cần), trang cần;
  - Mậu Binh: cách xếp cuối của từng ghế (`ReplayLayout`), Mậu Binh đã báo, ghế nào máy xếp hộ;
  - `Replayed`: luật của game chơi lại trọn bản chép không bị từ chối. Nếu không, `Problem` ghi lý do — trang hiện nguyên văn,
    không đoán.
- Endpoint: `GET /api/admin/card-rounds` (danh sách) và `GET /api/admin/card-rounds/{id}` (một ván + phát lại). Cần phiên admin.
- Platform.Admin tham chiếu 7 dự án luật game bài (được phép theo `DependencyRulesTests.AllowedForHosts`).

**Trang** "Lịch sử ván" (`CardRounds.tsx`, `CardRoundView.tsx`, `cards.css`):
- Danh sách có bộ lọc và nút "Xem thêm 50 ván cũ hơn". Ô "Mã ván" mở thẳng một ván.
- Một ván:
  - tóm tắt (bàn, mức cược, thời gian chơi, phế / tỉ lệ / gốc, lý do huỷ, luật bản, tham số);
  - bảng ghế (tiền giữ hoặc chip lúc chia, thắng thua, phế, lượt và lượt máy đánh hộ, ví hoặc chip sau ván);
  - trình phát lại: nút về bài chia / lùi / tự chạy / tới / cuối, thanh kéo, danh sách nước bấm được. Poker / Xì Tố có vạch sang
    vòng. Ở mỗi bước trang hiện tay bài còn lại của mọi ghế, nước vừa rồi, lượt kế (khung vàng), và tuỳ game: lá chung (Poker),
    lá tẩy + lá ngửa (Xì Tố), lá đã đánh / phỏm đã hạ / nọc còn (Phỏm), lá lật (Liêng). Mậu Binh hiện ba chi của từng ghế.

**Bài úp ở trang admin** (quy tắc 17): bộ chốt của từng game ("trạng thái ván chỉ được nhắc tới trong luật và trong tệp ván
của game") có thêm **một ngoại lệ theo đúng đường dẫn**: `backend/src/Platform.Admin/CardReplays.cs`. Lý do:
- chủ dự án chọn xem cả bài úp ở admin (2026-11-03);
- tệp chỉ đọc ván **đã quyết toán**;
- nó nằm ở host admin, không host nào có socket người chơi tham chiếu host này.

`BackofficeReplayTests` giữ ngoại lệ hẹp: tệp phải tồn tại và đọc đủ 7 game, và chỉ `AdminCardTableEndpoints.cs` được gọi
`CardReplays.`. Đột biến (2026-11-05): chèn tên các transcript vào `AdminPlayerEndpoints.cs` thì 5 chốt đỏ và chỉ đúng tệp đó;
thêm một lời gọi `CardReplays.` ở tệp khác thì `BackofficeReplayTests` đỏ.

**Đã kiểm**:
- 21 bản chép thật (3 ván mỗi game, lấy từ production) đều giải mã được, và luật chơi lại trọn cả 21.
- Trang phát lại được xem trong Chrome không giao diện, với dữ liệu phát lại thật: Tiến Lên, Phỏm, Poker, Xì Tố, Mậu Binh.
- Năm truy vấn chạy dưới `backoffice_app` trên DB production, trong một giao dịch rồi `ROLLBACK`.

## 6. Bước 4 — Thống kê + Người chơi (đã làm)

**Quy ước số**:
- Một ván tính vào **ngày nó kết thúc** (`ended_at`).
- Ngày là ngày nghiệp vụ giờ Việt Nam. Mốc mỗi ngày do `BusinessCalendar` tính ở C#, rồi truyền vào SQL thành mảng
  `[since, until)`. SQL không tự tính ngày (quy tắc 14).
- Mọi số tiền lấy từ cột đã quyết toán (`card_round.rake`, `card_round_seat.net`). Trang không tính lại tiền.

**Backend** `Platform.Infrastructure/Backoffice/CardStatsAdmin.cs`:
- `DaysAsync`: mỗi ngày × game (`CardDayStat`) gồm:
  - ván xong, ván có người, ván huỷ;
  - phế, và phế của ván dàn sẵn (chỉ bot);
  - ròng của người, ròng của bot ở ván có người;
  - số người khác nhau, số ghế được chia;
  - thời lượng trung bình của một ván;
  - lượt của người, và số lượt máy đánh hộ trong đó.
- `StakesAsync`: mỗi game × mức cược (`CardStakeStat`) trên cả khoảng ngày.
- `PlayersAsync`: mỗi người (`CardPlayerStat`), nhiều ván nhất trước, tối đa 300 người:
  - ván, thắng / thua, ròng, phế đã trả, lượt máy đánh hộ, lần cuối chơi;
  - số dư ví và bàn đang ngồi;
  - chia theo từng game (`CardPlayerGame`).
  Có lọc tìm (id, hoặc một phần tên đăng nhập / tên hiện) và tuỳ chọn gồm cả bot.
- Endpoint: `GET /api/admin/card-stats` và `GET /api/admin/card-players`.
  - Tham số `from` / `to` (`yyyy-MM-dd`) và `game`. Mặc định là 7 ngày tới hôm nay; tối đa 92 ngày.
  - `card-players` có thêm `search` và `bots=1`.

**Trang**:
- "Thống kê" (`CardStats.tsx`): 4 ô số; bảng theo game; bảng theo ngày (bấm một ngày để tách theo game); bảng theo mức cược.
  Từ 2026-12-17 (Cào Rùa R9) có cột nhà trả (`HousePaid`, `StagedHousePaid` của H2); trang chi tiết ván nêu nhà trả khi > 0.
- "Người chơi" (`CardPlayers.tsx`): bấm một người để xem số liệu từng game và 50 ván gần nhất. Bấm một ván trong đó để mở
  `CardRoundView` (phát lại).
- Hai trang dùng chung bộ chọn khoảng ngày `CardRangePicker.tsx`: Từ, Đến, Game; nút nhanh Hôm nay / 7 ngày / 30 ngày.

**Đã kiểm**:
- Bốn truy vấn chạy dưới `backoffice_app` trên DB production, trong giao dịch rồi `ROLLBACK`. Truy vấn theo ngày 7 ngày chạy
  160 ms.
- Tìm "game3" ra admingame3 với 23 ván trong 7 ngày.

## 7. Bước 5 — Xem bàn trực tiếp + thao tác (đã làm)

### 7.1 Xem bàn trực tiếp (có bài úp)

Đường đi của dữ liệu:
1. Trang admin hỏi `GET /api/admin/card-tables/{id}/live` mỗi 1,5 s. Mỗi lần hỏi gọi `game.admin_watch_card_table`, ghi
   "đang xem" vào `game.card_table_watch`.
2. Ở host, `TableLiveWriter` (`Platform.GameHost/Games/`) chạy mỗi giây:
   - đọc những bàn **của host này** có lượt xem còn mới (15 s, theo đồng hồ DB);
   - với mỗi bàn đó, hỏi bàn trên luồng của chính bàn (`ReadRecord` → `TableActor.Live.cs`) lấy **bản chép tới lúc này**
     (`IRecordedRound.RecordSoFar`);
   - ghi bản chép vào `game.card_table_live`;
   - xoá các dòng mà host này không ghi lần này (hết người xem, hoặc ván đã xong), cùng dòng của bàn đã đóng.
3. Endpoint đọc dòng đó và giải mã bằng chính `CardReplays` của bước 3. Trang hiện bằng `ReplayPlayer`, tự bám nước mới nhất.

Không ai xem thì mỗi host chỉ tốn một lệnh đọc nhỏ mỗi giây. Dòng có bài úp không nằm lại lâu.

Định dạng bản chép tạm:
- **Giống hệt bản chép lúc quyết toán** (`_transcript.Encode()`).
- Riêng Mậu Binh: là bản chép "nếu đóng ván ngay bây giờ" (`Close()` là hàm thuần). Ghế chưa xếp xong hiện cách máy sẽ xếp
  nếu hết giờ, và trang ghi rõ điều đó.

Mối nối `IRecordedRound` (`Tables/Abstractions/RecordedRound.cs`):
- Tuỳ chọn, ngoài các tệp đóng băng, cùng kiểu với `IWatchedRound`. Cả 7 game cài.
- `LiveRecordTests` giữ đường đi hẹp:
  - chỉ `TableActor.Live.cs` gọi `RecordSoFar()`;
  - kiểu `TableLiveRecord` chỉ có ở tin nhắn, luồng bàn, thư mục bàn, host;
  - chỉ `TableLiveWriter` gọi `host.RecordAsync`, và nó chỉ đưa bản chép cho `store.WriteAsync`.
- Đột biến (2026-11-05): chèn `RecordSoFar()` vào `TableAudience.cs` và `TableLiveRecord` vào `TableLog.cs` thì hai bài đỏ.
- `TableFrameCoreTests` đếm thêm phần `TableActor.Live.cs`.
- `TableLiveWriter` nằm ngoài `Tables/` vì dùng `PeriodicTimer`; lõi khung cấm hẹn giờ.

### 7.2 Thao tác

- **Đóng bàn**: `POST /api/admin/card-tables/{id}/close`. Hàm `game.admin_close_card_table` đặt `close_requested_at` bằng
  cập nhật có điều kiện. Ở nhịp tim kế tiếp, host thấy yêu cầu (`TablesToClose`). Bàn tự huỷ-hoàn ván đang chơi (lý do 5,
  người vận hành) rồi đóng. Đây là cơ chế có sẵn và đã được kiểm.
- **Huỷ ván kẹt**: `POST /api/admin/card-rounds/{id}/void {note}`.
  - Hàm `game.admin_order_card_void` ghi một lệnh vào `game.card_void_order`: một lệnh mỗi ván; lệnh đã bị từ chối thì đặt lại
    được.
  - Worker (`CardVoidOrderService`, mỗi 5 s) thực hiện bằng đúng `CardTableStore.OperatorVoidAsync` mà `tables-void` dùng
    (khoá theo ván), rồi ghi câu trả lời bằng cập nhật có điều kiện trên lệnh **đang chờ**:
    - đã huỷ (sau `COMMIT`): status 1;
    - bị từ chối (ván đang chơi ở bàn của host còn sống, đã quyết toán, phanh, khoá trùng ý định khác): status 2, kèm lý do;
    - **không rõ kết quả**: lệnh vẫn chờ, và lượt sau gửi lại đúng lệnh huỷ đó, cùng khoá (quy tắc 10).
  - `GET /api/admin/card-void-orders` liệt kê các lệnh và câu trả lời.
- **Mở / đóng game bài**: `POST /api/admin/card-games/{id}/switch {open}`.
  - Dùng đúng câu lệnh `GameSwitchStore.ToggleAsync` của `game-switch`.
  - Mở chỉ khi có máy chủ bàn đang phục vụ (`card_host.state = 1`, `ready_at` có giá trị); nếu không thì trả 409 `no_host`.
  - Trang "Games" chung vẫn chặn game bài như trước; game bài mở / đóng ở mục này.
- Mọi POST cần superadmin + CSRF, và ghi `audit.event` trong cùng giao dịch.

### 7.3 V211

- Ba bảng mới **không có khoá ngoại**: nén P7b xoá ván cũ, và khoá ngoại tới `card_table` sẽ khoá bảng bận đó lúc deploy.
- Vai trò NOLOGIN `card_table_actor` làm chủ ba hàm definer.
- Quyền:
  - `backoffice_app` đọc ba bảng;
  - `platform_app` đọc lượt xem, ghi / xoá bản chép tạm, và trả lời lệnh huỷ.
- Đã chạy thử trên DB production trong một giao dịch rồi `ROLLBACK`. Mọi nhánh của ba hàm trả đúng; `platform_app` ghi / xoá
  được; lệnh bị từ chối đặt lại được.

### 7.4 Trang

- "Bàn & ván dở": mỗi bàn có "Xem trực tiếp (có bài úp)" (`CardLiveView.tsx`) và "Đóng bàn".
- "Tổng quan": nút "Đóng game" / "Mở game" ở mỗi game.
- Một ván đang chơi hoặc bị cách ly (`CardRoundView`): ô "Huỷ ván & hoàn tiền".
- "Lịch sử ván": danh sách "Lệnh huỷ ván" kèm câu trả lời của worker.

## 8. Bước 6 — Vận hành (đã làm)

Trang "Vận hành" (`CardOperations.tsx`, `GET /api/admin/card-operations`). Tự làm mới mỗi 10 s; mọi phần đọc trong **một** ảnh
chụp (`CardOperationsAdmin`):

| Phần | Nguồn |
|---|---|
| Máy chủ bàn: trạng thái, epoch, nhịp tim, sẵn sàng, nghỉ dần, bị nghi chết, số bàn mở / ván đang chơi | `game.card_host` |
| Ván cần xem: bị cách ly · đang chơi dưới bàn đã đóng (còn ngờ) · đang chơi quá 45 phút. Bấm vào để mở ván (có ô "Huỷ ván & hoàn tiền") | `game.card_round` + `card_table` |
| Đối soát sổ cái: 12 lượt gần nhất; vi phạm của game bài tô đỏ | `report.reconcile_run` (V212) |
| Ví bàn đang giữ chip: đang ngồi, hoặc "không còn ghế" (worker sẽ trả về ví chính) | `ledger.account` loại 3 + lần ngồi gần nhất |
| Mua chip gần đây (100) kèm lý do từ chối | `game.card_buy_in` |
| Báo quây (50) | `game.card_report` |
| Lịch sử chuyển máy chủ (20) | `game.card_host_switch` |
| Nhật ký thao tác `card.*` (50) | `audit.event` |

**V212** (`20261105020000_ReconcileRuns`): bảng `report.reconcile_run`.
- Sau mỗi lượt đối soát (nghỉ 30 phút giữa hai lượt), `ReconciliationService` ghi một dòng qua `ReconcileRunStore`: số đếm, vi phạm, ghi chú.
  Lượt không chạy được cũng được ghi, chỉ kèm **loại** lỗi, không kèm nội dung lỗi.
- Cùng câu lệnh đó xoá các dòng cũ hơn 7 ngày.
- Ghi không được thì chỉ có một dòng log Warning; lượt đối soát đó không bị ảnh hưởng.
- Từ M5b (15/12) các lượt sau đọc bảng này cho đúng một việc: lượt chạy xong cuối (`failed IS NULL`) là nơi mở cửa sổ của các bài theo ván
  (`LedgerReconciler.Window.cs`). Dòng không ghi được chỉ làm cửa sổ lượt sau rộng hơn, không bao giờ hẹp hơn. Đầu tệp V212 vẫn nói
  "Nothing reads it to decide anything": V212 đã chạy, không sửa; chú thích ở `ReconcileRunStore.cs`.
- Từ M5c (15/12) có thêm người ghi thứ hai: lệnh `reconcile-catch-up` của người vận hành (`CatchUpReconciliation`; `docs/VAN-HANH.md` §6).
  - Hàng của nó mang ghi chú `run by the worker's reconcile-catch-up, …`. Trang Vận hành hiện ghi chú đó thành một dòng "Ghi chú"; trang Bảo
    trì chỉ đếm nó vào số "thông báo" của ô Đối soát.
  - Không cảnh báo nào đọc ghi chú (`MaintenanceVerdict` chỉ xét lượt hỏng, lượt bẩn, lượt cũ), và trang slot chỉ hiện ghi chú có chữ "slot".
  - Lệnh `reconcile` cũ vẫn không ghi bảng này.
- Kho ghi là tham số tuỳ chọn của `ReconciliationService`, nên các bài test đang dựng nó không phải đổi.

**Đã kiểm**:
- Tám truy vấn chạy dưới `backoffice_app` trên DB production, sau khi áp V210–V212 trong một giao dịch rồi `ROLLBACK`:
  2 máy chủ, 20 lần chuyển, 73 ví bàn, 100 lần mua chip.
- Một lượt ghi đối soát dưới `platform_app` được chấp nhận.

## 9. Cách kiểm sau khi deploy

Deploy gồm migrator (V210–V212), admin, gamehost (bộ ghi trực tiếp + `IRecordedRound`) và worker (lệnh huỷ + lưu lượt đối
soát). Mỗi lần deploy `--without-ci` cần chủ dự án duyệt. Sau đó:
1. **Tổng quan**: mọi game bài theo bàn, số bàn / ván hôm nay khớp cảm nhận; nút "Đóng game" / "Mở game".
2. **Bàn & ván dở**: chọn một bàn đang có ván → "Xem trực tiếp": thấy bài của mọi ghế, mỗi nước mới hiện trong khoảng 1–2 s.
   Đóng khung xem; khoảng 15 s sau, `game.card_table_live` không còn dòng của bàn đó.
3. **Lịch sử ván**: mở một ván của mỗi game → "Tự chạy"; dòng "luật chơi lại đủ N bước" phải có.
4. **Thống kê / Người chơi**: 7 ngày; tìm `admingame`.
5. **Vận hành**: vài phút sau khi worker lên có lượt đối soát đầu tiên ("Sạch").
6. **Đóng bàn**: đóng thử một bàn chỉ có bot. Bàn biến mất khỏi danh sách trong vài giây, và "Nhật ký thao tác" có
   `card.table.close`.

Ghi thiết kế vào đây khi bắt đầu từng bước.
