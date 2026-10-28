# Buồng lái Agent — chơi game bài trên client thật

Agent lái **client web thật** (`https://varder4.online/`, Cocos canvas) trong các cửa sổ Chrome hiện trên màn hình, qua
chrome-devtools MCP; chủ dự án nhìn ván diễn ra. Chủ dự án chọn đây là cách test game (2026-10-28).

- Mọi "con mắt" trong trang lấy **từ chính source harness e2e** (`build.mjs` ghép lại, không chép tay):
  `window.__e2e` (`login-flow.mjs`), `window.__p6` (`probes/page-probe.mjs` + `probes/binh-page-probe.mjs`),
  `window.__tl` (`tienlen-flow.mjs`), `window.__sam` (`sam-probes/sam-page-probe.mjs`), `window.__lg`
  (`probes-lieng/page-probe.mjs`). Phần riêng của buồng lái — tay + não 5 game — ở `drive.js` → `window.__drive`.
- Chạm = sự kiện chuột trên `#GameCanvas` tại điểm mà hit-test của node nhận → listener của client chạy như người
  chơi bấm (kể cả `clickEvents` của prefab). Kéo (Mậu Binh) = như vậy kèm `mousemove`.
- **Không có mật khẩu trong repo**: `login(user, pass)` nhận lúc gọi, chủ dự án đưa trong chat.

## Dùng

1. `node e2e/cockpit/build.mjs` → `e2e/cockpit/dist/cockpit.js` (không commit; build lại khi harness đổi).
2. Mỗi ghế một trang: ghế 1 `new_page https://varder4.online/`; ghế khác `new_page` với `isolatedContext` riêng
   (cửa sổ + `localStorage` riêng — chung context thì hai lần đăng nhập đá nhau).
3. Bơm: `evaluate_script` `format: "script"`, `sourcePath: e2e/cockpit/dist/cockpit.js` (bơm lại được, có chặn trùng).
4. Gọi (mỗi lệnh một `evaluate_script` dạng `async () => …`):

| Lệnh | Việc |
|---|---|
| `await __drive.login(user, pass)` | đăng nhập qua `LoginPopup` |
| `await __drive.goTo(gid, { stake, seats, room })` | rời bàn đang ngồi (lệnh server), mở danh sách game (kiểm `gameID`), ngồi |
| `__drive.autoplay(gid, { rounds, players })` | tự chơi; tự SẴN SÀNG / BẮT ĐẦU tới khi đủ `rounds` ván; `autoplay(null)` dừng |
| `__drive.status(gid)` | trạng thái bàn + nhật ký nước đi |
| `__drive.currentRoom()` | phòng vừa vào (nghe `GamePlayManager.joinRoom`) |

`gid`: Tiến Lên 1 · Sâm 2 · Mậu Binh 4 · Liêng 5 · Phỏm 8 (`__drive.GAME`). Tiến Lên / Sâm chọn cỡ bàn bằng
`seats: 2 | 4`. Liêng: `room` là mã bàn, hoặc `'occupied'` (bàn của mức cược đã có người, chưa đầy — tự bấm làm mới
danh sách, vì danh sách Liêng không tự làm mới), không có thì vào một bàn trống của bể.

**Bàn nhiều người:** bật `autoplay(gid, { rounds: 1, players: N })` ở MỌI ghế trước khi ngồi (khách không bấm SẴN
SÀNG kịp thì bị mời ra: "Bạn đã rời bàn vì chưa sẵn sàng"); chủ bàn — dù là ghế nào — chỉ bấm BẮT ĐẦU khi đủ `N`
người và mọi người khác đã sẵn sàng. Ngồi liền nhau: cho mọi ghế `openGame` trước, rồi `sitTile` / `sitRow` (Liêng là
sẵn sàng → đếm ngược tự chia: ngồi chậm thì ván chia trước khi đủ người).

5. Kiểm sổ bằng hiện vật: `bash e2e/cockpit/verify.sh <gid> [số ván]` — mỗi ván đã quyết toán phải có
   tổng net các ghế + phế = 0; không thấy ván nào cũng là FAIL.

## Não chơi (đơn giản, đủ để chạy hết luồng)

| Game | Não |
|---|---|
| Tiến Lên | dẫn bộ dài nhất có lá nhỏ nhất (sảnh > xám > đôi); lá nhỏ nhất đi lẻ thì dẫn bộ dài nhất không có heo (cầm 3♠ thì giữ 3♠); theo: đè cùng loại, cùng độ dài (lẻ / đôi / xám / sảnh) bằng bộ nhỏ nhất đủ đè, không có thì bỏ lượt; nước bị từ chối không lặp lại trong lượt đó |
| Sâm Lốc | bấm "Không Sâm"; như Tiến Lên nhưng chỉ so theo số |
| Phỏm | ăn khi client cho ăn; không thì bốc; tới lượt hạ thì tự tìm phỏm (cách ít điểm rác nhất) rồi hạ; đánh lá rác điểm cao nhất; ù khi được |
| Mậu Binh | tìm thế chi dưới ≥ chi giữa ≥ chi trên, KÉO từng lá vào chỗ, đọc nhãn client không lủng mới Xếp xong |
| Liêng | tố một lần mỗi ván (số tiền mặc định của popup tố), rồi xem nếu không mất tiền, không thì theo; không úp |

Chọn nhiều lá (Tiến Lên / Sâm): chạm từng lá, kiểm đúng tập `my_info.getSelectedCards()` — client có tự gợi ý thêm/bớt lá
theo sảnh, đôi — lệch thì sửa bằng `selected()` của chính lá đó, rồi mới chạm ĐÁNH BÀI.

Luật chọn nước có bài kiểm riêng, chạy trong sandbox không cần engine: `node --test e2e/cockpit/drive.test.mjs`
(Phỏm đối chiếu `isMeld` của `e2e/phom-rules.mjs`; `COCKPIT_DRIVE=<tệp>` chạy bài kiểm với một bản `drive.js` đột biến).

## Bẫy đã gặp (2026-10-28)

- 🔴 `leaveRoom()` của `BaseFullScreenGameView` chỉ đưa **client** về — server giữ ghế, sảnh (`lr`) kéo người chơi vào
  lại bàn cũ. Rời thật: `GamePlayManager.leaveRoom()` (gửi `[4,"Simms",rid]`) — `goTo` đã làm vậy.
- Chạm tab GAME BÀI khi sảnh còn đang chuyển cảnh thì trúng icon khác → `openGame` chờ sảnh đứng yên và kiểm
  `TableListView.gameID` trước khi chạm ô cược.
- Nút "về" của danh sách Liêng là `btn_trove`; các game khác là `btn_trove_in_list_cell`.
- Mậu Binh: bài chia ra chưa xếp (nộp ngay thường là "Binh Lủng"); chữ "Binh Lủng" nằm ở nhãn chi, cờ
  `binhLungStateLb` của probe không phải lúc nào cũng bật.
- 🔴 Bàn 4 người: chủ bàn bấm BẮT ĐẦU khi còn khách chưa sẵn sàng ⇒ client hỏi **"Có người chơi chưa sẵn sàng, bạn có muốn
  chơi không?"** (OK = chia cho người đã sẵn sàng). Popup để mở thì nuốt mọi cú chạm sau (kể cả SẴN SÀNG của ghế khác,
  vì nút BẮT ĐẦU cũ còn trên màn hình) và chủ bàn mất bàn sang người khác — lần lượt như vậy ba lần. `autoplay` giờ trả
  lời popup trước mọi nước (câu này: Huỷ — chờ đủ người; câu khác: OK) và chỉ bấm BẮT ĐẦU khi mọi người đã sẵn sàng.
- SẴN SÀNG / BẮT ĐẦU còn trên màn hình tới khi server trả lời: bấm tối đa một lần mỗi 4 giây.
- Tài khoản của chủ dự án: `admingame`, `admingame2`, `admingame3`, `admingame4` — **không có `admingame1`**.
