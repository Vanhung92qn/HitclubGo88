# Thiết kế: một nguồn Live cho nhiều server

> **Trạng thái: chủ dự án chốt §7 ngày 2026-11-28 (Q1–Q4 chọn đề xuất, Q5 theo mặc định).** Chưa giao làn, chưa có mã.
> Lead soạn 2026-11-28 theo yêu cầu của chủ dự án: "sau này nhân nhiều bản, setup nhiều server, chỉ cần MỘT server cào live".

## 0. Mục tiêu

- Một **server nguồn** làm việc nặng như hôm nay: tài khoản Sunwin, bộ Chrome đăng nhập lại, proxy VN, feed 13 game Live, cấp vé video.
- Mọi server khác là **server nhận**. Chúng không nối nhà cái. Chúng chỉ nhận lại dữ liệu server nguồn đã lấy, qua một cổng HTTPS có khoá.
- Tiền của mỗi server vẫn do chính nó lo: ván của ta, cược, quyết toán, hũ, đối soát. Server nhận chỉ mượn **kết quả ván** và **vé video**.

## 1. Hiện trạng đã kiểm (main `740179b3`)

| Điểm | Bằng chứng | Hệ quả |
|---|---|---|
| Chỉ worker gọi nhà cái | grep tên host nhà cái (`azhkthg1`, `streamingtp`, `gameland`, `sb21`): 10 tệp ở `Platform.Infrastructure` + `Platform.Worker`, **0 tệp** ở `Platform.GameHost` và `Platform.Api`; `THIET-KE-LIVE.md` §3 ("GameHost không gọi upstream") | Server nhận chỉ cần thay phần worker; GameHost và Api giữ nguyên |
| Mọi thứ từ nhà cái đổ vào 4 bảng | `game.live_round` (+ `live_round_conflict`) qua `ILiveRoundStore` (`LiveRoundStore.cs`); `game.live_video_token` qua `LiveTokenBroker`; `game.volta_match`, `game.volta_feed` qua `IVoltaMatchSink` (`VoltaMatchStore`) | Phải chuyển đúng 4 bảng này |
| `game.live_sunwin_pop` là dữ liệu suy ra | `LiveSunwinPopRecorder` (worker) đọc `live_round` rồi ghi | Server nhận tự suy, không cần chuyển |
| Mỗi tài khoản chỉ MỘT nơi được nối | `THIET-KE-LIVE.md` §4.7: Sunwin chỉ đẩy khung cho socket mới nhất (socket cũ câm, sự cố prod 12/11); C5 mỗi tài khoản một phiên (415 "Token conflict"); hai bộ đăng nhập lại cùng tài khoản đá nhau (§4.1) | Server nhận **không bao giờ** được giữ tài khoản hay `seed.json` |
| Vé video dùng chung được | `THIET-KE-LIVE.md` §6.3 + phép đo C3a.1: vé khoá theo tên miền NHÀ CÁI, không khoá IP, không khoá tên miền của ta; mint vé mới không giết vé đang phát | Vé của server nguồn phát được cho người chơi của server nhận |
| Các trang Live không cần gì khác từ nhà cái | `LiveConfigResolver` chỉ có ở phía worker (feed, broker); Api/GameHost không dùng | Server nhận không cần cấu hình nhà cái |

## 2. Kiến trúc

```
 nhà cái ──► SERVER NGUỒN (như hôm nay) ─ worker: feed + broker ─► 4 bảng ─► GameHost/Api của nguồn (người chơi của nguồn)
                     │
                     └─ Api: GET /api/live-relay/v1/changes  (HTTPS, khoá riêng từng server nhận, chỉ đọc)
                              ▲  long-poll, 1 kết nối mỗi server nhận
             ┌────────────────┴──────────────┐
      SERVER NHẬN A                    SERVER NHẬN B …
      worker chế độ Relay:             (y như A)
      LiveRelayClient ghi lại 4 bảng
      bằng CHÍNH các cửa ghi đã có ─► GameHost/Api không đổi gì
```

### 2.1 Server nguồn

- **Dấu thay đổi theo giao dịch, không theo giờ.**
  - Mỗi dòng của 4 bảng mang `written_xid xid8`, do chính câu ghi đặt bằng `pg_current_xact_id()`.
  - Cổng trả các dòng mà giao dịch ghi **chắc chắn đã xong**, tức nằm trong `[con trỏ cũ, xmin của snapshot hiện tại)`. Con trỏ mới là xmin đó.
  - Không dùng `updated_at` hay một sequence thuần: một giao dịch lấy số nhỏ hơn có thể commit sau, và con trỏ sẽ bỏ sót nó vĩnh viễn.
  - Dòng ghi lại nhiều lần thì trả trạng thái mới nhất, ghi đè được (§2.2).
- **Cổng** `GET /api/live-relay/v1/changes?after=<con trỏ>`, đặt ở Api của nguồn:
  - Long-poll tối đa 25 s, trả ngay khi có thay đổi.
  - Trả về: các dòng đổi, con trỏ mới, giờ DB nguồn, và `system_identifier` của cụm DB nguồn.
  - Chỉ trả đúng các cột đã liệt kê ở bước 1 (§6); không cột nào của tiền hay người chơi.
- **Khoá theo từng server nhận.**
  - Bảng `game.live_relay_consumer`: tên, băm của khoá, bật/tắt, lần gọi cuối. Khoá 256 bit; DB chỉ giữ băm, khuôn như vé agent C5 (`LiveAgentTickets`).
  - Lệnh worker `live-relay-key add <tên>` in khoá đúng một lần; `live-relay-key revoke <tên>` thu hồi.
  - Giới hạn tần suất theo khoá. Khoá sai hoặc đã thu hồi ⇒ 401, không trả gì.
- **Lần đầu, hoặc sau khi DB nguồn được restore:** server nhận xin đồng bộ đầy đủ, mỗi game 200 ván mới nhất (bằng số ván cầu bàn giữ, `LiveTables.ResultsKept`).
  - Phát hiện restore bằng `system_identifier` đổi. Bài học CLAUDE.md §3.3: `xid8` bị bản dump chép nguyên nên lặp lại trên cụm mới.

### 2.2 Server nhận

- **Chế độ worker `Live:Mode`:** `Upstream` là feed như hôm nay; `Relay` là nhận từ nguồn. Hai chế độ **loại trừ nhau**.
  - Chế độ `Relay` không chạy feed Sunwin/C5/Volta, không broker, không đọc seed, không dùng proxy.
  - Cấu hình vừa `Relay` vừa có seed, `LIVE_SUNWIN_ENABLED` hay broker ⇒ worker **dừng lúc khởi động**, lời báo nêu rõ khoá sai. Như vậy server nhận không bao giờ đá được tài khoản của nguồn.
- **Ghi lại bằng CHÍNH các cửa ghi đã có** (`ILiveRoundStore`, `IVoltaMatchSink`, kho vé video). Nhờ vậy mọi bất biến giữ nguyên:
  - kết quả ghi một lần (trigger V353);
  - kết quả khác ghi vào `live_round_conflict` và không trả lại;
  - pha 1 → 2.
- **Giữ giờ của nguồn, không đóng dấu lại.** Các mốc `first_seen_at`, `locked_at`, `result_recorded_at`, `bet_open_at`, `bet_close_at` mang nguyên từ nguồn.
  - Lý do: kiểm "kết quả có trước giờ khoá ⇒ huỷ-hoàn" (`LiveVoidReason.ResultBeforeClose`) và "Dealer đã khoá ⇒ không nhận cược" (`locked_at`) dựa đúng vào các mốc đó.
  - Đóng dấu lại theo giờ server nhận sẽ làm muộn chúng 1–2 s. Bàn lightning khi đó nhận cược sau lúc hệ số đã lộ.
  - Cần thêm biến thể ghi nhận giờ tường minh cho `RecordLockAsync` / `Settle*`. Hôm nay hai hàm này lấy giờ DB.
- **Chốt lệch đồng hồ.** Mỗi trả lời mang giờ DB nguồn. Lệch quá 1 s, đã trừ nửa thời gian khứ hồi ⇒ server nhận **không mở ván mới**, ghi log mỗi phút (quy tắc 16: hỏng thì đóng).
- **Mất nguồn** (nguồn tắt, mạng đứt, khoá bị thu hồi): mọi phản ứng đã có sẵn.
  - Không có ván Dealer mới nên không mở ván của ta.
  - Ván đang mở mà không có kết quả kịp ⇒ huỷ-hoàn đúng hạn (`LiveVoidReason.NoResultInTime`).
  - Video: kết nối đang phát không bị cắt; vé hết hạn thì trang mới không phát.

## 3. Bảo mật

- Tài khoản, mật khẩu, `seed.json` và token Sunwin **không bao giờ rời server nguồn**.
- Chỉ vé video rời nguồn. Đây là đúng thiết kế: vé ngắn hạn (Sunwin 1800 s, C5 300 s), khoá theo tên miền nhà cái, giống vé người chơi của nguồn nhận hôm nay.
- DB nguồn không mở ra ngoài. Cổng chỉ đọc, đi HTTPS qua Caddy. Mỗi server nhận một khoá, thu hồi riêng được.
- Khoá của server nhận nằm trong `.env` của chính nó (`LIVE_RELAY_URL`, `LIVE_RELAY_KEY`), không vào repo, không vào log.

## 4. Đánh đổi

- **Server nhận phụ thuộc nguồn.** Nguồn tắt hoặc đổi mã thì live ở mọi server nhận đứng. Tiền vẫn an toàn vì ván không kết quả sẽ huỷ-hoàn.
- **Chậm thêm khoảng 1 s** (long-poll). Thời gian còn lại để cược ở server nhận ngắn hơn chừng đó. `LiveRoundTiming.LeastWindow` vẫn chặn việc mở ván khi cửa sổ quá ngắn.
- **Nguồn chịu thêm tải**, không đáng kể: mỗi server nhận một kết nối; 13 game, khoảng một ván mỗi phút mỗi game.
- **Phiên bản mã:** server nhận có thể chạy mã khác nguồn. Hợp đồng có số phiên bản (`/v1/`) và chỉ được THÊM ô, không đổi nghĩa ô cũ.

## 5. Số và tên cấp

- Migration **V550–V559**, mốc EF `20261128100000…20261128109000`, bước 1000.
- Không cấp AK/RK: không có tiền mới.
- Cấu hình `Live:Mode`, `Live:Relay:*`. Lệnh worker `live-relay-*`.
- Tên trong mã: cổng ở nguồn `LiveRelayEndpoints`, người nhận `LiveRelayClient`, một server nhận `LiveRelayConsumer`, dấu thay đổi `written_xid`. Thêm vào bảng thuật ngữ CLAUDE.md trong cùng commit.
- Làn đề xuất: làn **Lõi Live**, cắt nhánh từ origin/main sau khi chủ duyệt.

## 6. Các bước

```
1. Kiểm kê (chỉ đọc): mọi cột của 4 bảng mà GameHost/Api/recorder đọc, mọi chỗ ghi (file:dòng); chốt danh sách ô của hợp đồng v1
   → verify: bảng kiểm kê trong tài liệu này; grep có đếm chứng minh không chỗ nào khác ghi 4 bảng

2. Nguồn – dấu thay đổi (V550): thêm written_xid + chỉ mục cho 4 bảng; mọi câu ghi đặt pg_current_xact_id()
   → verify: bài PG thật hai giao dịch đua (xid nhỏ commit sau) ⇒ hai lần đọc liên tiếp gom đủ, không sót dòng nào
   + đột biến: đọc theo updated_at / theo sequence ⇒ bài đỏ

3. Nguồn – cổng + khoá (V551): game.live_relay_consumer, vai NOLOGIN chủ hàm cấp / thu hồi, GET /api/live-relay/v1/changes,
   lệnh live-relay-key
   → verify: bài endpoint thật: không khoá / khoá thu hồi ⇒ 401; khoá đúng ⇒ dòng đúng thứ tự; long-poll trả ngay khi có thay đổi;
     chỉ các ô của hợp đồng
   + đột biến: bỏ kiểm khoá ⇒ đỏ; lộ thêm một cột ngoài hợp đồng ⇒ bài hình dạng đỏ

4. Nhận – chế độ Relay: LiveRelayClient ghi qua cửa có sẵn, giữ giờ nguồn, chốt lệch giờ, loại trừ chế độ, đồng bộ lại khi đổi
   system_identifier
   → verify: bài hai DB (nguồn + nhận trên pg-test): Dealer giả ở nguồn (live-fake-round) ⇒ gương ở nhận khớp từng ô;
     ván của ta ở nhận mở, nhận cược, quyết toán đúng; nguồn đổi kết quả sau khi đã trả ⇒ nhận ghi conflict, không trả lại;
     cắt nguồn ⇒ huỷ-hoàn đúng hạn; lệch giờ 3 s ⇒ không mở ván
   + đột biến: đóng dấu lại giờ ở nhận ⇒ bài "kết quả trước giờ khoá" đỏ; bỏ chốt lệch giờ ⇒ đỏ;
     cho chạy cả hai chế độ ⇒ bài khởi động đỏ

5. Nhận – video: vé từ cổng vào game.live_video_token của server nhận
   → verify: client thật trên server nhận cục bộ, tên miền khác, phát ≥ 1 game Sunwin + 1 game C5; đo bằng số khung WS H5Live
     (không đo currentTime của <video>: headless giải mã được nên không phân biệt vé hỏng)

6. Prod (chủ duyệt deploy): đưa phần nguồn lên prod, cấp khoá cho một server nhận thử (VPS mới của chủ hoặc docker cục bộ),
   chạy 2 giờ
   → verify: số ván mỗi game ở hai bên bằng nhau, result_raw khớp 100 %, độ trễ p95 < 2 s; thẻ lastFrameAt trên prod không đứng
     (không bị đá); đối soát hai bên sạch; một ván cược thật ở server nhận quyết toán đúng

7. Tài liệu: HUONG-DAN-DEPLOY thêm mục "Server nhận Live" (khoá .env, chế độ); NHAT-KY; thuật ngữ CLAUDE.md
```

## 7. Câu hỏi cho chủ dự án

Chủ dự án chốt 2026-11-28: **Q1 cổng HTTPS có khoá · Q2 cả 13 game · Q3 có video, dùng vé của nguồn · Q4 nguồn là server prod hiện
tại**. Q5 không hỏi riêng, theo đề xuất (như khi feed đứng hôm nay).

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Server nhận lấy dữ liệu bằng gì? | **Cổng HTTPS có khoá** (như §2). Cách kia: đọc thẳng DB nguồn qua đường hầm SSH — làm nhanh hơn, nhưng mỗi server nhận có quyền vào DB nguồn và phải cùng lược đồ DB với nguồn |
| Q2 | Chuyển những game nào? | **Cả 13 game Live** (305, 306, 313, 320–329, 435). Các thẻ chỉ-xem 789/HIT/B52/SXX/HK79 không tính |
| Q3 | Server nhận có video không? | **Có, dùng vé của nguồn** (§3). Không thì server nhận chỉ có kết quả, không có hình Dealer |
| Q4 | Server nguồn là máy nào? | **Server prod hiện tại**: nó đã có sẵn mọi thứ. Muốn prod nhẹ hơn thì sau này tách một VPS riêng chỉ để lấy luồng; khi đó prod cũng thành một server nhận |
| Q5 | Mất nguồn thì người chơi ở server nhận thấy gì? | **Như hôm nay khi feed đứng**: không ván mới, ván dở huỷ-hoàn. Không cần màn hình riêng |
