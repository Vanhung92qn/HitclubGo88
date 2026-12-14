# Thiết kế — bốn game socket mini đời B (Tài Xỉu, Mini Poker, Kim Cương, Trên Dưới): Pha 3 đợt 1

Ngày: 2026-12-13 · Trạng thái: HIỆN HÀNH — thiết kế và plan nối bốn game socket mini của client đời B (Go88, Hitclub) vào lõi chung.

Mục lục: 0 Tóm tắt · 1 Cần chủ chọn · 2 Phạm vi · 3 Thiết kế · 4 Các bước · 5 Rủi ro · 6 Nguồn

## 0. Tóm tắt

- Bốn game dùng nguyên lõi Sunwin: luật thuần, sổ cái và đường tiền, kho ván và phiên, quỹ hũ, admin, đối soát.
  - Luật đã so ở `../SO-LUAT-NHOM-A.md`. Chỉ Kim Cương khác luật (máy `KimCuongAnyTwo`, đã viết).
  - Đường tiền không đổi.
- Phần mới là **dây đời B**, theo ba hợp đồng: [`HOP-DONG-TAI-XIU.md`](HOP-DONG-TAI-XIU.md), [`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md),
  [`HOP-DONG-TREN-DUOI.md`](HOP-DONG-TREN-DUOI.md). Hitclub dùng chung ba hợp đồng.
- Bốn việc chung cho cả đợt:
  - đẩy số dư `317` trên socket card;
  - bảng dây game do phương ngữ khai;
  - ba tuyến REST: lịch sử cược, lịch sử nổ hũ, xếp hạng;
  - hũ ở sảnh (`10000`).
- Điều kiện trước:
  - 1.3, phương ngữ: làn Phương ngữ đang làm;
  - 2.1, REST đăng nhập và profile thật;
  - 2.2, socket đời B.
  Mã đợt 1 viết song song được và thử trên host test. Lên cổng sau 2.2.

## 1. Cần chủ chọn

Đề xuất của lead cổng in đậm. **Chủ dự án chốt 2026-12-13 [CHỦ]: "Theo đề xuất"** — câu 1 chọn (c), câu 2 chọn (A), câu 3: A1 hai ô
bất kỳ, A2 duyệt bảng trọng số, cấp mã chuẩn mới cho Kim Cương bản Hitclub (lead đăng ký số).

1. **Trên Dưới: lời sửa khi phiên đã hết.**
   - Lệnh lỗi thời được server trả bằng "trò chơi như hiện tại". Ví dụ: rớt mạng, máy đoán thay và thua, nối lại rồi bấm Trên.
   - Phiên đã hết thì khung đó không có phiên. Client Sunwin tự về màn đầu. Client Go88 và Hitclub thì không: lá cứ quay, phải đóng rồi
     mở lại cửa sổ (`HOP-DONG-TREN-DUOI.md` §4.2).
   - Ba cách:
     - (a) Server gửi khung "dừng, +0": client im 1,5 s rồi về đầu. Chỉ server đổi; thêm một cờ phân biệt lời chào với lời sửa.
     - (b) Server gửi khung "từ chối bắt đầu" kèm chữ, ví dụ "Phiên đã kết thúc.": client hiện popup rồi về đầu ngay. Chỉ server đổi;
       người chơi thấy thêm một popup.
     - **(c) Vá client: nhận khung không có phiên thì về đầu, như Sunwin.**
       - Server không đổi gì. Vá một dòng ở cả hai client, ghi vào nhật ký vá của cổng (`CLAUDE.md` §7) ở mục chờ gói, đi cùng lần
         build client kế.
       - Tới lúc đó, ca hiếm này vẫn phải đóng rồi mở lại cửa sổ.
2. **Mini Poker, Kim Cương: tự quay khi đóng cửa sổ.** Đóng cửa sổ lúc đang tự quay thì client gửi lệnh "tự quay phía server" (1303) và
   hiện "… sẽ tiếp tục tự quay!".
   - **(A) Không làm.** Máy dừng khi đóng cửa sổ. Câu chữ của client giữ nguyên (giao diện gốc). Tiền không ảnh hưởng.
   - (B) Làm. Server quay thay khi cửa sổ đóng. Đây là việc lớn: một vòng quay chạy ở server, có đường tiền, phải chốt điều kiện dừng
     (mở lại cửa sổ, hết tiền, nổ hũ, mất kết nối…).
3. **Kim Cương** — ba điểm (`../SO-LUAT-NHOM-A.md` §5, §7, §8):
   - A1: cặp Tím hay cặp Đỏ tính khi nằm ở **hai ô bất kỳ của dòng** (đang dùng), hay chỉ khi hai ô kề nhau?
   - A2: duyệt trọng số cuộn **Wild 1, Xu 1, Lam 8, Lục 18, Tím 21, Đỏ 51**? RTP 91,998%, cùng đích với máy Sunwin; nổ hũ 1 lần trên
     10⁶ dòng.
   - **Cấp một mã game chuẩn mới cho Kim Cương bản Hitclub.** Máy khác bản Sunwin, nhưng client vẫn gọi là 202. Chủ duyệt, lead đăng ký
     số trong sổ mã.

Đã chốt từ trước, không hỏi lại:
- Tài Xỉu dùng hũ ảo, admin nổ (2026-12-12);
- phế Tài Xỉu 1% (2026-12-12);
- Kim Cương theo luật Hitclub (2026-12-12).

## 2. Phạm vi

- **Trong:**
  - bốn game trên cả hai cổng;
  - hũ ảo Tài Xỉu theo `../../THIET-KE-HU.md` Mô hình A bản 2;
  - hũ Mini Poker, Kim Cương, Trên Dưới như Sunwin;
  - ba tuyến REST, hũ ở sảnh;
  - các cần gạt admin đã có cho bốn game: set kết quả, auto thua, chỉnh hũ.
- **Ngoài:**
  - Tài Xỉu MD5 (101): đợt sau, cần mã chuẩn và quỹ nhà cái — nay là làn TX MD5 (mã chuẩn 2100, `HOP-DONG-TAI-XIU-MD5.md`); icon sảnh
    `2011` / `1015` của MD5 và dòng 101 của `10000` làm ở M3e của làn đó (hợp đồng MD5 §3.10);
  - Đào Vàng (230): nhóm C. Va chạm lệnh 1500–1504 với Trên Dưới đã ghi ở `HOP-DONG-TREN-DUOI.md` §4.4;
  - tự quay phía server: chủ chọn (A) ở câu 2.

## 3. Thiết kế

### 3.1 Dây game theo phương ngữ

- Phương ngữ được chọn một lần lúc dựng host (1.3). Đợt 1 thêm cho mỗi game một bảng dây do phương ngữ khai, thay chỗ đang ghi tĩnh
  (ví dụ `SlotWires.All`). Nghiệp vụ không hỏi đang chạy cổng nào (`CLAUDE.md` §9).
- **Kim Cương đời B:** máy `KimCuongAnyTwo` dưới mã chuẩn 2202 (câu 3).
  - Dây đời B ánh xạ 202 ↔ 2202 ở chiều vào, và ở mọi khung ra: 1300, 1302, 1304, `Js[].gid` của `10000`.
  - Thiếu chiều vào thì host chạy máy Kim Cương của Sunwin: sai luật mà không báo gì (`HOP-DONG-MINI-SLOT.md` §1).
- **Mini Poker** giữ 199: luật khớp.
- **`sid` của 1302** = id lượt quay đã ghi sổ, chỉ có ở dây đời B. Kim Cương thiếu `sid` thì máy quay mãi.
- Ba lệnh đời B ta chưa phục vụ vẫn bỏ im như hôm nay: 1301 (huỷ theo dõi hũ), 1303 (chủ chọn (A)), 10002.

### 3.2 Số dư

- Client đời B không hỏi số dư. Nó chỉ hiện khung `317` cuối cùng mà server đẩy trên socket card (`HOP-DONG-MINI-SLOT.md` §6,
  `HOP-DONG-TAI-XIU.md` §5).
- "Giao dịch nào thì đẩy số dư" là thuộc tính theo dây của cổng (`BalancePushPolicy`, chọn ở tầng cổng từ `WireDialects`):
  - đời B đẩy cả lượt slot;
  - Sunwin vẫn bỏ lượt slot (`LedgerBalancePublisher`), có test giữ điều này.
- Đẩy sau COMMIT, qua outbox: lượt mà lệnh không biết kết quả nhưng đã ghi vẫn được đẩy.
- Lượt bị từ chối không ghi gì nên không đẩy gì. Client tự lành bằng cách phát lại khung `317` cuối khi máy dừng
  (`HOP-DONG-MINI-SLOT.md` §4, §6). Bên nhận chỉ hiện số dư có `entry_seq` mới hơn, nên đọc lại rồi phát cũng không tới client (lead,
  14/12).
- Đăng nhập socket card đời B kết thúc bằng một `317` mang đúng số dư của `100` (cùng một lần đọc). Client chỉ lưu `317` để phát lại,
  nên không có nó thì lượt bị từ chối đầu tiên không tự lành được (lead duyệt 14/12; `HOP-DONG-DANG-NHAP.md` §4).

### 3.3 Tài Xỉu

- Dây theo `HOP-DONG-TAI-XIU.md`; các chỗ khác Sunwin ở mục 7 của hợp đồng đó.
- Hũ ảo: `tJpV` luôn gửi; `iJp` và lịch sử `1013` có khi admin nổ.
- Phế đặt bằng cấu hình cổng, `TaiXiu__RakeBasisPoints=100`.

### 3.4 Trên Dưới

- Thân khung giống Sunwin từng ô ⇒ dùng nguyên `TrenDuoiFrames`.
- Hũ ở sảnh: gid 206 gửi ba mức 1K, 10K, 100K như Sunwin.
- Lời sửa (câu 1, chọn (c)): server giữ như Sunwin, gửi 1500 không có phiên. Client được vá để về màn đầu.
- Vá client Trên Dưới, cả hai cổng, CHỜ GÓI tới lần build kế (làn Client đời B ghi vào nhật ký vá của cổng):
  - (c): `resInfoGame` nhận khung không có `ss` thì gọi `resetAll`, như Sunwin (`HOP-DONG-TREN-DUOI.md` §4.2) — chủ duyệt;
  - gửi lại 1500 khi socket mini đăng nhập lại, theo khuôn Keno. Đây là cùng việc với vá #21 của Sunwin: watch gắn theo socket nên
    socket mới không nhận 1502, 1503, 1504 (§4.3 của hợp đồng);
  - khôi phục phiên thì đặt luôn `mCurrentBet` theo `ss.b` (lỗi của client, §4.3 của hợp đồng).
  Hai vá sau là sửa kỹ thuật theo `CLAUDE.md` §7: người chơi không thấy khác.

### 3.5 REST

- Ba tuyến mới, là lớp vỏ trên các kho đã có:
  - lịch sử cược (`bet_history_url`): dạng `_source`, rẽ theo `game_id`;
  - lịch sử nổ hũ (`jackpot_history_url`);
  - xếp hạng (`dua_top_tx`).
- URL do profile thật (2.1) phát.
- Mặc định lead chọn (đổi được sau khi chủ thử):
  - lịch sử: mỗi dòng là một lượt quay, hoặc một phiên Trên Dưới;
  - `game_winlost` = tiền trả − tiền cược;
  - xếp hạng: mỗi người một dòng, tổng thắng ròng trong ngày (giờ Việt Nam);
  - không gửi `event` (giao diện "đua top").
- Luật ở màn dọc mở FAQ từ xa (`popupFAQRemoteConfig`). Nút luật màn dọc báo lỗi kết nối; màn ngang dùng ảnh trong client, chạy bình
  thường. Đã đọc ở bước 7 (C7b): không phục vụ khoá nào, vì ảnh có sẵn bị cắt ở popup màn dọc (`HOP-DONG-MINI-SLOT.md` §7.4).

### 3.6 Hành vi gốc giữ nguyên

- Sau khi nối lại, client gửi lại lệnh quay mà không mang mã yêu cầu ⇒ có thể thành hai lượt. Cả hai lượt đều ghi sổ và có trong lịch
  sử. Giữ như bản gốc, không gộp ở server.
- Kim Cương nổ hũ chỉ hiện "+mX": client không có màn nổ hũ.

## 4. Các bước

Mỗi bước: việc → hiện vật kiểm được + phép đột biến chứng minh chốt kiểm kêu (`CLAUDE.md` §6).

1. **Bảng dây theo phương ngữ, Kim Cương AnyTwo** — mã chuẩn **2202** (lead đăng ký 2026-12-13, `../README.md` §5).
   - Migration trong dải của làn (V571–V579): công tắc game 2202, quỹ hũ ba mức. Có `CHECK` nào liệt kê gid ở bảng slot hay hũ thì mở
     cho 2202 trong cùng migration. Migration có backfill thì thử trên database có dòng thật (`PostgresFixture.MigrateThroughAsync`, seed
     đủ trạng thái; bài học V554, `CLAUDE.md` §4).
   - Hiện vật: test host. Host Sunwin nhận 202 ⇒ máy Sunwin. Host đời B nhận 202 ⇒ máy AnyTwo, khung ra mang 202.
   - Đột biến: bỏ ánh xạ chiều vào ⇒ đỏ; bỏ ánh xạ ở `Js[].gid` ⇒ đỏ.
   - **Phần A xong 2026-12-13** (không cần phương ngữ; 5 điều kiện của lead đều đạt, chi tiết ở `../../NHAT-KY.md`):
     - V571 tạo công tắc 2202 ĐÓNG và 3 quỹ hũ trên mọi database;
     - máy đăng ký trong `SlotMachines.All` (`SlotMachines.KimCuongAnyTwoGid`);
     - hũ ở sảnh chỉ liệt kê game mà dây của host phục vụ (`SlotBoardState.Open`), nên Sunwin không bao giờ phát 2202, kể cả khi
       2202 mở.
   - **Phần B xong 2026-12-14**, cùng bước 2 (một commit, nhánh `portal/mini-genb`; chi tiết ở `../../NHAT-KY.md`):
     - mỗi phương ngữ đăng ký một bảng dây `SlotWireTable`; bảng đời B có Mini Poker 199 và Kim Cương AnyTwo (client 202, máy 2202);
     - chiều vào ở handler và ở cổng cấm (lệnh cấm đặt cho 2202 chặn được 202); chiều ra ở 1300, 1302, 1304, `Js[].gid` của 10000 và ở
       lỗi của cổng cấm;
     - bộ lọc phần A đọc bảng của phương ngữ thay cho `SlotWires`; host Sunwin không phục vụ 2202.
2. **Khung slot đời B**: `sid`; lỗi đi bằng 1302. **Xong 2026-12-14** (cùng bước 1 phần B).
   - Hiện vật: e2e JSON trên socket thật cho Mini Poker và Kim Cương; `sid` khớp dòng trong database.
   - Đột biến: bỏ `sid` ⇒ đỏ.
3. **Số dư `317`.** **Xong 2026-12-14** (C2; chi tiết ở `../../NHAT-KY.md`).
   - Hiện vật: test trên PostgreSQL thật. Sau một lượt quay, `317` tới socket card với `gold` bằng số dư trong database. Host Sunwin
     không đẩy lượt slot.
   - Đột biến: đẩy trước COMMIT ⇒ đỏ; host Sunwin đẩy lượt slot ⇒ đỏ.
4. **Tài Xỉu đời B.**
   - Hiện vật: e2e JSON (cược, đóng, lộ, trả); admin nổ hũ ảo ⇒ có `iJp` và `1013`; đối soát sạch.
   - Đột biến: bỏ `tJpV` khỏi `1003` ⇒ đỏ.
   - **Bước 4a xong 2026-12-14** (C3, nhánh `portal/mini-genb`; chi tiết ở `../../NHAT-KY.md`):
     - dây Tài Xỉu theo phương ngữ (`ITaiXiuWire`): Sunwin giữ nguyên từng byte; đời B thêm `tJpV` ở `1005` và `1003`, `d1..d3` ở gốc
       `1005` gS 3, `b.GX`, `c` của khung lỗi (1001 lỗi cược, 1005 còn lại), `c:0` ở dòng chat, `{sid, bs:[]}` ở `1007` chưa kết thúc;
     - `cmd`, `sid`, `aid` dạng chuỗi số được đọc trên dây đời B (`ISocketDialect.TryReadCommand`); host Sunwin vẫn không nhận;
     - lệnh đời B: 1000, 1005, 1006 (mới: huỷ đăng ký), 1007, 1011; không có 1009; 1013 chờ bước 4b;
     - V576: dòng quỹ hũ ảo gid 100 trong `game.jackpot_pool` (mầm 1e9, góp 100 phần vạn, trần 5e10 — đề xuất của làn; số của chủ ở V577,
       C4c) — dòng trạng thái, không phải TK sổ cái. Chưa cộng dồn, chưa nổ.
   - **Bước 4b** (C4, V577), lead duyệt plan có điều kiện 14/12, tách hai commit:
     - **C4a xong 2026-12-14** (chi tiết ở `../../NHAT-KY.md`): cộng dồn, admin nổ, chia, trả người thật qua sổ cái trước quyết toán
       (`../../THIET-KE-HU.md` §13.8). V577: hàm hỏi nổ và hàm bảng hũ của admin. Khoá `Jackpot__Games__100__Enabled` Tắt ở `&app-env`
       (Sunwin) và `&portal-env` (hai cổng); bật là commit riêng, chủ duyệt riêng;
     - **C4b xong 2026-12-14**: dây — `iJp`, `jpV` ở mọi `1003`, `1013` (chỉ lần nổ của ván đã quyết toán), e2e đời B ván nổ (317 tới SAU
       1003, suất hũ ở 317 cuối) và ván thường; danh sách hũ của sảnh hiện số như game đã kể (đóng lỗ lộ của C4a trước khi bật);
     - **C4c xong 2026-12-14**: số quỹ của chủ (quyết định 14/12) ghi vào V577 — mầm 50.000.000, góp 100 phần vạn, không trần; dòng chưa
       ván nào cộng về mầm mới, dòng đã cộng giữ số.
   - **Icon sảnh xong 2026-12-14** (C8, cùng nhánh; chi tiết ở `../../NHAT-KY.md`): zone đã gửi `10001` mà không xem Tài Xỉu nhận `1016`
     rồi `1015` (mở ván, tổng, đóng — đóng cùng lúc `1003`, sau COMMIT); `1005` ngừng, `1006` một `1016` mới; `10002` dừng icon.
     Host Sunwin không đổi.
     Hợp đồng: `HOP-DONG-TAI-XIU.md` §3.9, câu hỏi 1 của §9 đóng.
5. **Trên Dưới đời B.**
   - Hiện vật: e2e (bắt đầu, đoán, dừng, hết giờ máy đoán thay). Lệnh lỗi thời sau khi phiên hết ⇒ server trả 1500 không có `ss`,
     như Sunwin. Phần client của câu 1 kiểm trong Preview, cùng gói vá client kế.
   - Đột biến: bỏ `Js` khỏi 1500 ⇒ đỏ (client đời B ném lỗi khi thiếu `Js`).
   - **Xong 2026-12-14** (C5, nhánh `portal/mini-genb`; chi tiết ở `../../NHAT-KY.md`): host đời B nhận lệnh Trên Dưới của Sunwin
     (`TrenDuoiCommands.Declared` trong `ZoneCommands.ForGenerationB`) — khung, người kể, watch, sổ cái dùng nguyên; 317 tới socket card
     sau bắt đầu và sau dừng. Lệnh lỗi thời sau khi phiên hết ⇒ 1500 không `ss`, như Sunwin (câu 1 chọn (c)).
6. **Hũ ở sảnh `10000`**, bốn game.
   - Hiện vật: e2e. Sau `10001`, mỗi dòng mang gid của client.
   - Đột biến: bỏ `gid` ở một dòng ⇒ đỏ.
   - **Xong 2026-12-14** (C6, nhánh `portal/mini-genb`; chi tiết ở `../../NHAT-KY.md`): lead duyệt plan, sửa một chỗ — `lRs` chỉ lấy ván
     đã quyết toán. Phương ngữ khai "các dòng khác" của `10000` qua DI (`ILobbyJackpotRows`): Sunwin không có (khung y byte), đời B có
     Trên Dưới ba mức và Tài Xỉu `{gid:100, b:0, aid:1, J, lRs}` khi hũ bật và game mở. Đọc cùng lần với hũ slot; đẩy lại khi đổi.
     Bảng hũ của client ẩn Tài Xỉu khi quỹ < 1e9 (`min` trong cấu hình client) ⇒ đề xuất chủ ở `VA-CLIENT.md` của hai cổng.
7. **Ba tuyến REST**, cộng FAQ màn dọc.
   - Hiện vật: test tích hợp trên PostgreSQL thật: đúng từng tên ô, số khớp dòng trong database.
   - Đột biến: đổi tên một ô ⇒ đỏ.
   - Lead cổng duyệt plan 14/12, chia ba phần:
     - C7a: profile + lịch sử cược bốn game;
     - C7b: lịch sử nổ hũ + `dua_top_tx` + FAQ;
     - C7c: xếp hạng Tài Xỉu qua `rankingConfig.urlRanking`.
   - FAQ: chỉ ảnh luật trong bản build khớp luật đang chạy mới vào profile. Ảnh Tài Xỉu sai luật hũ ⇒ bỏ khoá `taixiuBalance`.
   - **C7a xong 2026-12-14** (nhánh `portal/mini-genb`; chi tiết ở `../../NHAT-KY.md`): `GET /api/history/bets`, khoá `bet_history_url`.
     Mỗi game đọc đúng hàng của chủ `X-TOKEN`: ván đã quyết toán, lượt quay, phiên. Hợp đồng: `HOP-DONG-TAI-XIU.md` §6,
     `HOP-DONG-MINI-SLOT.md` §7.1, `HOP-DONG-TREN-DUOI.md` §7.
   - **C7b xong 2026-12-14** (cùng nhánh): `GET /api/history/jackpots` (khoá `jackpot_history_url`, không token) và
     `POST /api/history/top` (khoá `dua_top_tx`, ròng trong ngày nghiệp vụ). Tên người chơi luôn là tên hiển thị. FAQ: lead cổng chọn
     không phục vụ khoá nào (`miniPoker`, `kimcuong`, `updown`), vì ảnh 1195 px bị cắt trong popup màn dọc 614 px. Ảnh Trên Dưới còn lệch
     luật hũ. Đề xuất vá client cho màn dọc chờ chủ. Hợp đồng: `HOP-DONG-MINI-SLOT.md` §7.2–7.4, `HOP-DONG-TREN-DUOI.md` §7.
   - **C7c xong 2026-12-14** (cùng nhánh): khoá `rankingConfig.urlRanking`, hai tuyến `GET /api/history/ranking/top/{gid}/{kỳ}/win` và
     `…/top-jp/{gid}/{kỳ}`, cần `X-TOKEN`. Kỳ là ngày hoặc tuần nghiệp vụ (thứ Hai 00:00 giờ VN, `BusinessCalendar.WeekStartOf`), 20 dòng.
     Tab "Tổng thắng" đọc `ITaiXiuRanking` của Sunwin, không sửa dòng nào. Tab hũ đọc `game.jackpot_share`. Chỉ `vgmn_100` có dữ liệu;
     gid khác trả rỗng, Tài Xỉu MD5 thêm nhánh của nó. Hợp đồng: `HOP-DONG-TAI-XIU.md` §6.
8. **Lên hai cổng.**
   - Deploy; game-probe PASS; cấu hình phế 1%.
   - Mở Kim Cương trên từng cổng, chỉ sau khi dây đời B (bước 1 phần B) đã chạy trên cổng đó, và **hỏi chủ trước**. Mở công tắc game
     luôn cần chủ duyệt; lời duyệt deploy không bao gồm việc này (lead, 2026-12-13):
     - `game-switch 2202 open --by <tên>` bằng worker của cổng, hoặc chủ bật ở trang admin của cổng;
     - nếu muốn thì bật bot và bảng hũ ảo của 2202 ở trang admin. V571 để cả hai tắt;
     - để 202 (bản Sunwin) đóng trên cổng: dây đời B không có mã chuẩn 202.
     - **Không mở 2202 trên Sunwin.** Mở cũng không phát ra dây, chỉ để lại một game mở mà không ai chơi được (game-probe báo
       "is open … not judged").
   - Trang admin cổng: thêm tên và bảng ký hiệu của 2202 (Xu là ký hiệu thứ sáu) để set kết quả được. Đến lúc đó admin hiện số
     "2202" (`SlotOverview.tsx:22`).
   - Chủ thử trên client thật của cả hai cổng.
   - Đối soát sạch; cần gạt admin chạy (set kết quả, auto thua, chỉnh và nổ hũ).

## 5. Rủi ro

| Rủi ro | Hậu quả | Cách giữ |
|---|---|---|
| Client đời B không có `try/catch` khi đọc khung | thiếu một ô là treo, không báo lỗi | test từng tên ô theo hợp đồng; e2e trên client thật |
| Bảng dây theo phương ngữ chạm seam chung | vỡ luật kiến trúc | chạy `Platform.Architecture.Tests` ở mỗi bước |
| Chưa có 2.2 | e2e chỉ chạy được trên host test | lên cổng sau 2.2 |

## 6. Nguồn

- Hợp đồng: [`HOP-DONG-TAI-XIU.md`](HOP-DONG-TAI-XIU.md), [`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md),
  [`HOP-DONG-TREN-DUOI.md`](HOP-DONG-TREN-DUOI.md).
- Luật: [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md). Hũ: [`../../THIET-KE-HU.md`](../../THIET-KE-HU.md).
- Kế hoạch: [`../KE-HOACH-HITCLUB-GO88.md`](../KE-HOACH-HITCLUB-GO88.md), Pha 3.
