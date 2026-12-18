# Thiết kế: một nguồn Live cho nhiều server

> **Trạng thái: chủ dự án chốt §7 ngày 2026-11-28 (Q1–Q4 chọn đề xuất, Q5 theo mặc định).** Giao làn Lõi Live 28/11 (nhánh `live/relay`).
> Bước 1 (kiểm kê, §8) xong 28/11; lead chốt §8.5 cùng ngày. Bước 2 (dấu thay đổi ở nguồn, §9) xong 29/11, lead xác nhận. Bước 3 (cổng + khoá, §10) xong 29/11, lead nhận. Bước 4 (chế độ Relay ở server nhận, §11) xong 29/11, lead gộp main `00524556`. Bước 5 (video ở server nhận, §12) lead gộp main `ac6f6a43`, lên prod cùng V516; phép đo phát thật làm ở bước 6 (§13.8). Bước 6 (server nhận thử cục bộ 2 giờ, §13) xong 29/11, lead nhận số đo; sửa lệch giờ mở (§13.10) trên nhánh, chờ lead gộp.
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

## 8. Kiểm kê (bước 1, Lõi Live 2026-11-28, main `1a9fd66a`)

### 8.1 Mọi chỗ ghi 4 bảng

Phép đếm:

```
grep -rnE "(INSERT INTO|UPDATE|DELETE FROM)\s+game\.(live_round|live_round_conflict|live_video_token|volta_match|volta_feed)\b" backend/src
```

Kết quả: 17 dòng. 12 câu C# nằm trong đúng 3 tệp; 5 câu SQL nằm trong migration. Thêm một phép quét tên bảng không có tiền tố `game.` (`FROM|JOIN|INTO|UPDATE|TABLE live_round…`): 0 dòng.

| Bảng | Câu ghi | `file:dòng` | Ô do DB tự đóng dấu giờ |
|---|---|---|---|
| `live_round` | mở ván (phase 1, upsert, chỉ khi còn phase 1) | `LiveRoundStore.cs:120` (`OpenWithKeyAsync`) | `first_seen_at` DEFAULT `clock_timestamp()` |
| | ghi kết quả (ghi một lần) | `LiveRoundStore.cs:165` (`SettleAsync`) | `result_recorded_at = clock_timestamp()` |
| | giờ mở cược từ lịch sử (chỉ khi còn null) | `LiveRoundStore.cs:228` (`SettleFromHistoryAsync`) | — |
| | hũ (mỗi ô ghi một lần, chỉ phase 1) | `LiveRoundStore.cs:254` (`RecordJackpotAsync`) | — |
| | khoá ván + lightning | `LiveRoundStore.cs:299` (`RecordLockAsync`) | `locked_at = clock_timestamp()` |
| | kết quả bàn lightning | `LiveRoundStore.cs:327` (`SettleWithLightningAsync`) | `result_recorded_at`, `locked_at` (nếu chưa có) |
| | dọn ván cũ (giữ 200 ván mỗi game, 30 ngày) | `V504_data_retention.sql:178` (`prune_live_round`) | — |
| `live_round_conflict` | ghi kết quả khác | `LiveRoundStore.cs:378` (`RecordConflictAsync`) | `first_seen_at`, `last_seen_at` |
| `live_video_token` | lưu vé video | `LiveTokenVault.cs:102` (`WriteVideoTokenAsync`) | — (mọi giờ là tham số) |
| `volta_match` | lưu trận | `VoltaMatchStore.cs:119` (`RecordMatchAsync`) | `first_seen_at` DEFAULT `now()` |
| | dọn trận quá 7 ngày | `VoltaMatchStore.cs:191` (`SweepAsync`, gọi ở `VoltaFeedCourse.cs:54`) | — |
| `volta_feed` | có khung game | `VoltaMatchStore.cs:161` (`RecordFrameAsync`) | `last_frame_at = now()` |
| | hũ Volta S (chỉ hiển thị) | `VoltaMatchStore.cs:175` (`RecordJackpotAsync`) | `last_frame_at`, `jackpot_seen_at = now()` |
| (một lần, migration) | `V353:23`, `V354:16` và `:25`, `V387:11` | — | — |

Những ai gọi các cửa ghi:

- `SunwinFeedClient`, `C5FeedClient`, `VoltaFeedCourse` (đều ở worker).
- `LiveFakeFeed` (lệnh worker `live-fake-round`).
- `LiveTokenBroker` (vé video).
- `HitFeedClient` cũng gọi `ILiveRoundStore`, nhưng chỉ ở live-monitor, với kho trong RAM.

### 8.2 Ai đọc từng cột

**`live_round`.** Cột "tiền" = đọc trên đường tiền. Cột "so giờ" = giá trị bị so với đồng hồ của DB đang đọc.

| Cột | Ai đọc (`file:dòng`) | Tiền | So giờ |
|---|---|---|---|
| `game_id`, `session_id`, `phase` | mọi chỗ; `LiveBetStore.cs:107,171,317,348,744`; `V504:155-178` | có | — |
| `first_seen_at`, `bet_close_at`, `time_bet` | mở ván ta: `LEAST(bet_close_at, first_seen_at + time_bet) > clock_timestamp()` (`LiveBetStore.cs:111,116`); trang (`LiveBetStore.Table.cs:27`); dọn (`V504`: `first_seen_at < p_before`) | **có** | **có** |
| `result_recorded_at` | huỷ-hoàn nếu `< r.closes_at` (`LiveBetStore.cs:171`); quyết toán nếu `>= r.closes_at` (`:317`, `:348`); đối soát `b.placed_at >= l.result_recorded_at` (`LedgerReconciler.Live.cs:209,271`) và cửa sổ (`LedgerReconciler.LiveJackpot.cs:227`) | **có** | **có** |
| `locked_at` | chỉ xét có hay không: `IS NULL` khi mở ván và khi nhận cược (`LiveBetStore.cs:118,746`), trigger `live_assert_written_while_round_open` (V451), khung 435 (`RouletteLiveFrames.cs:68,87`). **Giá trị không bao giờ bị so** | có (sự có mặt) | không |
| `result_raw` | quyết toán (`LiveBetStore.cs:317,348`), người lái (`:171`), hũ (`LiveJackpotStore.cs:386`), recorder (`LiveSunwinPopRecorder.cs:137`), đối soát, trigger V389 (có hay không) | có | — |
| `jackpot_amount`, `jackpot_amount_at_result`, `jackpot_raw`, `is_jackpot` | hũ (`LiveJackpotStore.cs:386`), khách lúc khoá (`LiveBetStore.Guests.cs:55`; V389 chỉ xét có hay không), recorder, icon sảnh (`LiveJackpotIcons.cs:26`), đối soát hũ (`LedgerReconciler.LiveJackpot.cs:128,227,321`) | có | — |
| `bet_open_at`, `dealer_name`, `lightning`, `jackpot_amount_minor` | trang và bot (`LiveBetStore.Table.cs:17,107`). Luật đọc lightning từ `result_raw` | không | — |
| `result_at`, `updated_at` | chỉ live-monitor (`LiveRoundSnapshotReader.cs:29`), chỉ chạy ở nguồn | không | — |
| `result` (jsonb), `bet_type_result`, `round_key`, `jackpot_accumulation` | không ai đọc: 0 chỗ ngoài câu ghi. Vẫn nằm trong bộ ô ghi-một-lần của trigger V451 | không | — |

**Các bảng còn lại:**

- **`live_round_conflict`.** Chỉ `V504` đọc (`NOT EXISTS`, để giữ ván có xung đột). Không có trang, đường tiền hay đối soát nào đọc.
- **`live_video_token`.** Api đọc qua `ReadPlayableVideoTokenAsync` (`LiveEndpoints.Video.cs:76,99`), với điều kiện `expires_at > now + OpeningTime` và công tắc game mở. `renew_at` chỉ broker đọc, tức chỉ ở nguồn.
  - Vé có cho 305 và 306 (`Sunwin:VideoGameIds`) và 9 bàn C5 (`LiveTokenBroker.cs:96,136`).
  - Volta không dùng bảng này: hình của Volta đi qua `volta_feed.video_base` và `volta_match.video_link`.
- **`volta_match`.** GameHost đọc qua `VoltaBoard.cs:63` (`ReadNewestAsync`, mọi cột hiển thị). `first_seen_at` chỉ dùng cho việc dọn.
- **`volta_feed`.** GameHost đọc qua `VoltaBoard.cs:64`. Trong đó `last_frame_at` **bị so giờ**: `now − last_frame_at > Silence` ⇒ bảo trì (`VoltaBoard.cs:56`). Api đọc `jackpot_amount` cho icon sảnh (`ClientConfigEndpoints.cs:153`).
- **Không bao giờ vào hợp đồng.** `live_token_vault` (access token Sunwin, `LiveTokenVault.cs`) và `seed.json` không rời nguồn. Phép quét tên miền nhà cái ra 10 tệp ở Infrastructure/Worker, 0 tệp ở GameHost/Api/Admin.

### 8.3 Hợp đồng v1 — danh sách ô

Tên ô viết theo đúng tên cột (snake_case), khai báo tường minh. Chỉ được THÊM ô, không đổi nghĩa ô cũ.

| Phần | Ô |
|---|---|
| phong bì | `after` (con trỏ đã gửi lên), `next` (con trỏ mới), `source_time` (`clock_timestamp()` của nguồn), `system_identifier`, `full` (đồng bộ đầy đủ) |
| mọi dòng (thêm ở bước 2, theo Q-R1) | `written_xid` của nguồn. Server nhận giữ nó theo từng dòng và chỉ áp dòng có số lớn hơn số đã áp. `null` = dòng ghi trước V550, chỉ có ở lần đọc đầy đủ |
| `live_round` | `game_id` `session_id` `phase` `bet_open_at` `bet_close_at` `time_bet` `first_seen_at` `dealer_name` `round_key` `is_jackpot` `jackpot_amount` `jackpot_amount_at_result` `jackpot_accumulation` `jackpot_amount_minor` `jackpot_raw` `locked_at` `lightning` `result_raw` `result` `bet_type_result` `result_at` `result_recorded_at` |
| `live_video_token` | `game_id` `provider` `stream_name` `token` `obtained_at` `renew_at` `expires_at` `player_page` `player_page_nosound` |
| `volta_match` | `game_id` `event_id` `home` `away` `home_logo` `away_logo` `starts_at` `finishes_at` `video_link` `hash` `result_code` `head_to_head` |
| `volta_feed` | `game_id` `video_base` `last_frame_at` `jackpot_amount` `jackpot_slots` `jackpot_won` `jackpot_seen_at` |
| **ngoài hợp đồng** | `updated_at`, `volta_match.first_seen_at` (của chính server nhận), `live_round_conflict` (§8.5 Q-R4), `live_token_vault` |

Bốn ô không ai đọc (`result`, `bet_type_result`, `round_key`, `jackpot_accumulation`) vẫn được chuyển. Lý do: cửa ghi nhận chúng làm tham số, nên ván ở nhận giữ đủ bộ ô ghi-một-lần của trigger V451. Một lần nguồn sửa dạng một ô (như V354 đã làm) cũng nhờ vậy mà lộ ra thành xung đột ở nhận, thay vì trôi qua im lặng.

### 8.4 Ô nào phải giữ giờ nguồn

- **`first_seen_at`, `result_recorded_at` — bắt buộc** (§2.2). Hai ô này bị so với `clock_timestamp()` ở cả lúc mở ván ta lẫn lúc quyết toán.
  - Nếu nhận tự đóng dấu lại, giờ sẽ muộn đi độ trễ relay. Kết quả là ván ta đóng muộn hơn lúc Dealer thật sự đóng.
  - Tệ hơn: một kết quả đã có trước giờ khoá ở nguồn có thể bị coi là có sau giờ khoá, nên ván lẽ ra huỷ-hoàn lại được quyết toán.
  - Cần biến thể có giờ tường minh của `OpenWithKeyAsync` và `Settle*`.
- **`locked_at` — giữ cho đúng như nguồn, nhưng tiền không đọc giá trị của nó** (§8.2). Chặn "cược sau khi Dealer khoá" ở nhận phụ thuộc vào lúc ô này **xuất hiện**, tức độ trễ relay, chứ không phụ thuộc giờ ghi trong ô. Giữ giờ nguồn không gỡ được chỗ trễ đó (§8.5 Q-R2).
- **`volta_feed.last_frame_at`, `jackpot_seen_at` — giữ giờ nguồn.** Nhờ vậy "feed im ⇒ bảo trì" nói đúng về nhà cái. Cần biến thể giờ tường minh của `RecordFrameAsync` và `RecordJackpotAsync`.
- **Vé video, `bet_open_at`, `bet_close_at`, `result_at`, `starts_at`, `finishes_at`.** Giờ đã là tham số của cửa ghi, không cần biến thể mới.

### 8.5 Phát hiện ảnh hưởng bước 2–4, cần lead chốt

**Q-R1 — con trỏ và giao dịch ghi dài.**

- `xmin` của snapshot tính cho cả cụm. Một giao dịch ghi đang dở ở bất kỳ đâu (lô nén P7b, lượt dọn…) sẽ giữ con trỏ lại, và mọi dòng mới phải chờ nó xong. Giao dịch chỉ đọc (đối soát, `pg_dump`) không có xid nên không giữ con trỏ.
- Đề xuất:
  - Trả **mọi dòng nhìn thấy được** có `written_xid ≥ con trỏ cũ`. Dòng nhìn thấy được thì giao dịch ghi nó đã commit.
  - Con trỏ mới = `xmin`.
  - Dòng trong khoảng `[xmin, …)` có thể được gửi lại. Cửa ghi ở nhận đều idempotent nên gửi lại không sao.
  - Long-poll khi đó cần một con trỏ hai phần để không trả ngay mãi những dòng đã gửi.
- Cách của §2.1 (chỉ trả dòng nằm trong `[con trỏ, xmin)`) cũng đúng, nhưng chậm bằng đúng độ dài giao dịch ghi dài nhất. Ván 30 s có thể mất cả ván.

**Q-R2 — lightning và độ trễ relay.**

- Ván ta đóng sớm hơn Dealer một khoảng `CloseMargin`. Vì vậy khoá của Dealer chỉ quan trọng khi Dealer khoá **sớm** hơn giờ đóng đã báo.
- Đề xuất: lead đo chỉ-đọc trên prod xem có ván 329/435 nào có `locked_at < closes_at` của ván ta không. Có thì phải tính độ trễ relay vào `CloseMargin` ở nhận.

**Q-R3 — đối soát ở nhận báo đỏ thật.**

- Phép `LivestreamBetsTakenWhileOpen` (`LedgerReconciler.Live.cs:271`) so `placed_at` của cược ở nhận (giờ nhận) với `result_recorded_at` (giờ nguồn).
- Trường hợp gây đỏ: kết quả đến trước giờ đóng của ta, nên ván huỷ-hoàn, tiền an toàn. Nhưng cược nhận được trong lúc relay đang trễ vẫn bị báo vi phạm.
- Ở nguồn chuyện này không xảy ra, vì nhận kết quả (phase 2) chặn cược trong cùng DB.
- Chọn một:
  - (a) coi là tín hiệu đúng, cứ để báo;
  - (b) bỏ qua ván đã huỷ-hoàn vì `ResultBeforeClose`.

**Q-R4 — `live_round_conflict` không vào v1** (đề xuất).

- Không ai đọc bảng này ngoài lệnh dọn.
- Dòng xung đột ở nguồn không phải kết quả: nguồn chưa bao giờ áp nó.
- Nhận tự ghi xung đột của mình khi một `result_raw` đến khác dòng đã lưu. Việc đó chỉ xảy ra sau khi nguồn được restore, hoặc sau một migration sửa dạng như V354.

**Q-R5 — chế độ loại trừ.**

- Feed C5 chạy chỉ cần `Live:Enabled`, không có công tắc C5 riêng (`LiveServiceCollectionExtensions.cs:29-57`).
- `deploy/compose.yml:505-509` ghi cứng cho worker: `Live__Volta__*__Enabled: "true"`, `Live__SeedDirectory`, `Live__ProxyUrl`.
- Đề xuất:
  - `Live:Mode` = `Off` · `Upstream` · `Relay`. `Upstream` giống `Live:Enabled=true` của hôm nay.
  - `Relay` đòi `Live:Enabled=false`, không Sunwin, không broker, có `Live:Relay:Url` và `Live:Relay:Key`.
  - Worker từ chối khởi động nếu thấy `seed.json` trong `SeedDirectory`.
  - Các khoá Volta, seed, proxy đã trơ khi `Live:Enabled=false`, nên không cần coi là "lẫn".
  - Server nhận dùng một compose override riêng.

**Q-R6 — việc nền phải chạy cả ở chế độ Relay.**

- `LiveSunwinPopRecorder` hôm nay chỉ đăng ký khi `Live:Enabled` (`LiveServiceCollectionExtensions.cs:199`).
- Việc dọn `volta_match` nằm trong feed Volta (`VoltaFeedCourse.cs:54`). Nhận cần tự chạy việc dọn này.
- Dọn `live_round` (V504) thì đã chạy ở mọi server.

**Q-R7 — dòng lần đầu thấy đã có kết quả.**

- Nhận phải gọi lần lượt Mở → Hũ → Khoá → Kết quả. Lý do: `SettleAsync` tạo thẳng dòng phase 2 thì không ghi được các ô của bước Mở, mà bước Mở chỉ cập nhật dòng còn phase 1.
- Bốn cửa là bốn giao dịch. Giữa chúng, dòng ở phase 1 có thể bị bộ mở ván ta (`LiveBetStore.cs:107`) nhìn thấy. Ván đã có kết quả thì giờ đóng đã qua, nhưng vẫn nên chắc chắn.
- Đề xuất: các cửa nhận thêm một bản chạy trên kết nối và giao dịch truyền vào, và nhận áp một dòng trong MỘT giao dịch.

**Q-R8 — ván giả.**

- Ở chế độ Relay, `live-fake-round` phải bị từ chối: nhận đã có một "feed".
- Ván giả của nguồn (số ván ≥ 9·10¹⁵, chỉ khi `Live:Fake:Allowed`) cũng sẽ đi sang nhận.

**Q-R9 — tần suất ghi ở nguồn.**

- Cửa Mở viết lại `updated_at` mỗi khung 101 (`LiveRoundStore.cs:122-130`). `volta_feed` viết lại mỗi khung.
- Có `written_xid` thì mỗi giây relay gửi lại khoảng 13 dòng đang mở và 2 dòng Volta.
- Nhỏ, không cần chặn. Nếu muốn, có thể bỏ qua dòng không đổi (`IS DISTINCT FROM`).

## 9. Bước 2 — dấu thay đổi ở nguồn (Lõi Live 2026-11-28, nhánh `live/relay`)

### 9.1 Đã làm

- **V550:** `written_xid xid8` cho `live_round`, `live_video_token`, `volta_match`, `volta_feed`. Cột thêm không có giá trị mặc định, nên
  không viết lại bảng; dòng ghi trước V550 để null. Mỗi bảng có trigger `BEFORE INSERT OR UPDATE` đặt
  `NEW.written_xid := pg_current_xact_id()` (`game.live_relay_stamp_written_xid`). `volta_match` có chỉ mục riêng.
- **V551:** chỉ mục `game.ix_live_round_written_xid`, dựng `CONCURRENTLY` (như V507/V508), không chạy trong giao dịch.
- **`LiveRelaySource.ReadAsync(after)`:** đọc thay đổi trong một giao dịch REPEATABLE READ, READ ONLY.
  - Câu đầu tiên chụp snapshot. Con trỏ trả về chính là snapshot đó, và bốn bảng được đọc trong nó.
  - Đọc đầy đủ khi: không có con trỏ; `system_identifier` khác; hoặc `xmax` của con trỏ lớn hơn `xmax` hiện tại (lịch sử khác).
    Lần đọc đầy đủ lấy 200 ván mới nhất mỗi game, 60 trận mỗi game Volta, mọi vé và mọi dòng `volta_feed`.
  - Lần đọc nào trả hơn 1.000 dòng thì ghi một dòng log (Q-R1).
- **Hợp đồng v1 bằng C#:** `LiveRelayChanges`, `LiveRelayRound`, `LiveRelayVideoToken`, `LiveRelayVoltaMatch`, `LiveRelayVoltaFeed`.
  Tên ô khai báo tường minh. Mỗi dòng mang `written_xid`. Con trỏ là `LiveRelayCursor`, trên dây viết `<system_identifier>/<snapshot>`.

### 9.2 Hai chỗ khác với §2.1 và Q-R1, cần lead xác nhận

**(a) Con trỏ là cả snapshot, không chỉ xmin.**

- Dòng mới = dòng có `written_xid ≥ xmin của snapshot trước` VÀ `NOT pg_visible_in_snapshot(written_xid, snapshot trước)`.
- Mỗi lần ghi đã commit được giao **đúng một lần**: ở lần đọc đầu tiên mà snapshot thấy được người ghi. Chứng minh ngắn:
  - Người ghi X không thấy được ở snapshot trước ⇒ X còn chạy hoặc chưa bắt đầu lúc đó ⇒ X ≥ xmin của nó.
  - Một bản ghi đè Y mới hơn cũng không thể thấy được ở snapshot trước, vì Y phải chờ X commit.
- So với cách "con trỏ = xmin, chấp nhận gửi lại":
  - Không gửi lại.
  - Long-poll không bị đánh thức mãi bởi những dòng đã giao.
  - Một giao dịch ghi dài ở đâu đó trong cụm không làm chậm dòng của người khác.
- Ba điều bắt buộc của lead vẫn giữ: cùng một snapshot; nhận giữ `written_xid` từng dòng (bước 4); log khi vượt N dòng.

**(b) Dấu do trigger `BEFORE` của bảng đặt, không phải mỗi câu ghi tự `SET` rồi trigger khẳng định.**

- Lý do: `deploy/scripts/rollout.sh:5-8` chạy migrator MỘT MÌNH trong khi api và worker CŨ vẫn chạy cho tới khi migrator xong. Câu ghi
  của mã cũ không đặt dấu, nên trigger khẳng định sẽ từ chối mọi nhánh UPDATE của worker cũ suốt thời gian đó.
- Thời gian đó có thể dài, vì V551 dựng `CONCURRENTLY` phải chờ snapshot đối soát (~65 s trên prod). Hậu quả: kết quả, khoá, hũ, vé video
  của cả 13 game không ghi được, và ván ta huỷ-hoàn hàng loạt.
- CLAUDE.md §3.3 cho trigger `BEFORE` "tính/kiểm `NEW`", miễn không có tác dụng phụ. Đặt dấu là tính `NEW`, không phải nghiệp vụ.
- Lợi thêm: không người ghi nào quên được (mã cũ, mã mới, migration, `psql`); không phải sửa câu ghi hay bài test nào.
- Một ngoại lệ: câu ghi tay chạy với `session_replication_role = replica` thì trigger không chạy (`docs/VAN-HANH.md`).

### 9.3 Kiểm

Trên PG thật (pg-test 18.6), qua vai runtime:

| Lớp | Kết quả |
|---|---|
| `LiveRelaySourceTests` (mới) | 6/6 |
| `Live` | 99/100. Bài đỏ duy nhất là `LiveMonitorReaderTests…no_definer_function`, **đỏ sẵn trên main**: V503 thêm `pg_stat_statements`, view của nó cho PUBLIC đọc, mà bài chưa được sửa theo. Không do làn này |
| `Live.Money` | 130/130 |
| `Volta` | 47/47 |
| `DataRetentionTests` | 14/14 |
| `LiveMigrationTests` | 16/16 (V550 và V551 thêm vào 6 danh sách) |
| GameHost: `LiveRelayDepthTests`, `LiveRoundDriverTests` | 1/1, 13/13 |
| Build cả solution | 0 lỗi, 0 cảnh báo |

Các bài mới kiểm:

- Hai người ghi đua: người lấy số nhỏ commit SAU người lấy số lớn, vẫn được giao ở lần đọc kế. Không dòng nào giao hai lần; dòng ghi lại thì
  được giao lại kèm người ghi mới.
- Từng cửa ghi của bốn bảng đều được giao đúng ở lần đọc kế.
- Câu ghi không đặt dấu, hoặc cố đặt số khác, vẫn mang đúng số giao dịch của nó.
- Lần đọc đầy đủ: 200 ván mới nhất mỗi game; con trỏ của cụm khác hoặc từ tương lai ⇒ đọc đầy đủ.
- Đọc con trỏ từ dạng trên dây; tên ô của hợp đồng.

Đột biến (khôi phục có kiểm băm; build lại `--no-incremental` sau đó, 6/6 xanh), cả bảy đều ĐỎ:

- M1 mốc nước cao (kiểu sequence: dưới người ghi mới nhất đã thấy thì coi như đã giao);
- M2 bỏ dấu trên `live_round`;
- M3 bỏ dấu trên `volta_feed`;
- M4 chỉ đóng dấu lúc INSERT;
- M4b để người ghi tự chọn dấu;
- M5 con trỏ của cụm khác bị coi như của cụm này;
- M6 một ô đặt tên theo quy ước tự động thay vì theo cột.

Không đột biến riêng "đọc theo `updated_at`": đó là cùng một kiểu lỗi mốc nước cao với M1. Giá trị `now()` lấy từ lúc giao dịch bắt đầu, nên bài
đua bắt được nó y như bắt sequence.

### 9.4 Ghi lại, ngoài phạm vi

- Từ V551, cột `written_xid` có chỉ mục, nên UPDATE của `live_round` không còn là HOT update. Khoảng 13 dòng/giây, mỗi lần ghi thêm một mục
  chỉ mục. Không đáng kể.
- Cửa Mở viết lại dòng ở mỗi khung (Q-R9), nên mỗi giây relay giao lại các dòng đang mở. Không sửa trong làn này.

## 10. Bước 3 — cổng và khoá ở nguồn (Lõi Live 2026-11-29, nhánh `live/relay`)

### 10.1 Đã làm

**Cổng `GET /gw/live-relay/v1/changes?after=<con trỏ>`** (`LiveRelayEndpoints`, Api), khoá đi trong `Authorization: Bearer <khoá>`.

- **Đường:** đặt dưới `/gw/` vì Caddy đã đưa `/gw/*` tới Api. Đường `/api/…` ghi trong §2.1 sẽ rơi vào bản client trên trang người chơi
  (`deploy/caddy/Caddyfile`: chỉ `/gw/*`, `/api100/*`, `/id` tới Api). Caddy chỉ bỏ header `Basic`, header `Bearer` đi qua.
- **Từ chối:** không khoá, khoá lạ hay khoá đã thu hồi ⇒ 401, thân rỗng. Con trỏ không đọc được ⇒ 400. Không có con trỏ ⇒ lần đọc đầy đủ.
- **Long-poll:** đọc ngay một lần, rồi 500 ms đọc lại một lần, tối đa 25 s (`LiveRelayTimings`). Có thay đổi (hoặc là lần đọc đầy đủ) thì trả
  ngay; hết 25 s thì trả rỗng kèm con trỏ mới. Lúc chờ không giữ kết nối DB.
- **Giới hạn theo khoá** (`LiveRelayGate`): một lần gọi một lúc (lần thứ hai trong lúc lần đầu còn chờ ⇒ 429), tối đa 300 lần một phút.
  Nguồn bận thì một server nhận gọi chừng 2 lần một giây.
- **Hình dạng:** trả đúng hợp đồng v1 (`LiveRelayChanges`), JSON không chính sách đặt tên, kèm `Cache-Control: no-store`.

**Khoá** (V552, `game.live_relay_consumer`).

- Khoá là 256 bit lấy từ RNG mật mã, in ra đúng một lần. DB chỉ giữ SHA-256 làm khoá chính.
- Mỗi tên chỉ một khoá còn sống (chỉ mục duy nhất có điều kiện). Khoá đã thu hồi không bao giờ mở lại; tên đó có thể nhận khoá mới.
- `last_seen_at` ghi tối đa một lần mỗi phút.
- Cấp và thu hồi chỉ đi qua hai hàm `SECURITY DEFINER` của vai NOLOGIN `live_relay_keeper`: `game.live_relay_add_key` (tên đã có khoá sống ⇒
  `LRL02`) và `game.live_relay_revoke_key`.
  - Vai keeper chỉ có quyền trên 3 cột của bảng, và không là thành viên của vai nào theo cả hai chiều.
  - Vai runtime chỉ được gọi hai hàm, đọc bảng, và ghi `last_seen_at`. Nó không thêm, không thu hồi, không mở lại khoá nào bằng câu ghi trực
    tiếp.
  - Vai runtime được gọi `live_relay_add_key`, vì lệnh worker chạy bằng vai đó. Lead chấp nhận (29/11): mọi thứ relay chuyển đi, vai runtime
    vốn đã đọc được, nên một khoá mới không lộ thêm gì.

**Lệnh worker** `live-relay-key add <tên>` · `live-relay-key revoke <tên>` (`LiveRelayKeyCommand`).

- In một dòng JSON; khoá chỉ có ở dòng của `add`.
- Mã thoát: 0 xong · 3 không có gì để làm · 4 đối số sai hoặc không vào được DB.

### 10.2 Kiểm

| Lớp | Kết quả |
|---|---|
| `LiveRelayConsumerTests` (PG thật) | 2/2 |
| `LiveRelayEndpointTests` (Api thật, `ApiOverDatabase`) | 5/5 |
| `LiveRelaySourceTests` | 6/6 |
| `LiveMigrationTests` | 16/16 (V552 thêm vào 6 danh sách) |
| Build cả solution | 0 cảnh báo |

Bài `Platform.Architecture.Tests` cho 80/81. Bài đỏ là `FrozenSeamsTests` của `TableStoreContract` và **đỏ sẵn trên main**: làn Chi tiết người
chơi (B2) thêm `SeatHoldFault.GameBanned = 5` mà không cập nhật danh sách đóng băng. Làn này không đụng tệp đó.

Các bài mới kiểm:

- Các trường hợp 401: không header, `Bearer` rỗng, khoá sai, khoá đã thu hồi, `Basic`, thiếu chữ `Bearer`.
- Thay đổi về đúng thứ tự từ con trỏ; con trỏ hỏng ⇒ 400.
- Không có thay đổi ⇒ trả sau đúng thời gian dài nhất. Một dòng ghi sau nửa giây ⇒ trả trong vòng 2 s, kèm dòng đó.
- Lần gọi thứ hai của cùng khoá ⇒ 429; khoá khác không bị ảnh hưởng.
- Tên ô trong thân HTTP đúng hợp đồng.
- Khoá chỉ in một lần; hàng trong bảng không chứa khoá; tên đã có khoá sống không nhận khoá thứ hai.
- Quyền của vai runtime và vai keeper.

Đột biến (khôi phục có kiểm băm; build lại `--no-incremental` sau đó, xanh 5/5 và 2/2), cả bảy đều ĐỎ:

- M1 bỏ kiểm khoá;
- M2 khoá đã thu hồi vẫn mở;
- M3 lộ thêm một cột ngoài hợp đồng (`updated_at`);
- M4 không long-poll (trả ngay);
- M5 có thay đổi vẫn chờ tới hết hạn;
- M6 cho hai lần gọi cùng lúc;
- M7 vai runtime tự thu hồi khoá được (cấp thêm quyền UPDATE `revoked_at`).

### 10.3 Ghi lại

- Lời gọi không có khoá hợp lệ không bị giới hạn tần suất. Mỗi lần chỉ tốn một phép tra băm có chỉ mục. Đoán khoá 256 bit là không khả thi.
- Lần đọc đầy đủ khoảng 2.600 dòng (13 game × 200, cộng vé và trận). Caddy nén `application/json`.

## 11. Bước 4 — chế độ Relay ở server nhận (Lõi Live 2026-11-29, nhánh `live/relay`)

Lead duyệt thiết kế mục 1–8 và thêm (A), (B), (C). Mục này ghi những gì đã làm, những gì đã kiểm, và chỗ chốt đồng hồ **không** che.

### 11.1 Đã làm

**Cửa ghi nhận giờ tường minh (mục 1).** Server nhận ghi qua đúng các câu SQL của feed. Không có câu ghi thứ hai.

- `LiveRoundStore.On(kết nối, giao dịch)` trả về `LiveRoundWriter`: Mở, Hũ, Khoá, Kết quả, Kết quả kèm lightning.
- `VoltaMatchStore.On(…)` trả về `VoltaMatchWriter`. `LiveTokenVault.WriteVideoTokenAsync(kết nối, giao dịch, …)`.
- Ô giờ trong câu SQL là `COALESCE($n, clock_timestamp())` (Volta: `now()`). Cửa của feed truyền `null`, nên prod ghi y như trước. Bài canh
  kiểm cả hai phía.
- Nhánh UPDATE của Kết quả vẫn tính `result_recorded_at` **sau** khi chờ khoá dòng, như trước.

**V553** (`20261128103000_LiveRelayReceiver`).

- Cột `relay_xid xid8` trên 4 bảng: `written_xid` của nguồn cho phiên bản dòng đang giữ (mục 2). Cột nằm trên chính dòng, nên dòng bị dọn
  (V504, dọn Volta) thì dấu đi theo.
- Bảng một dòng `game.live_relay_cursor`: con trỏ đọc tiếp, và `system_identifier` của cụm nguồn.

**`LiveRelayApplier`** — áp các dòng của một lần đọc, **mỗi dòng một giao dịch**, trên đúng kết nối giữ khoá tư vấn:

- Các bước: `SELECT … FOR UPDATE` → so dấu → cửa ghi → ghi `relay_xid` → `COMMIT`.
- Dòng chưa có thì được tạo trọn trong giao dịch đó: Mở → Hũ → Khoá → Kết quả (Q-R7). Bộ mở ván của ta không bao giờ thấy dòng dở dang (B).
- **Chỉ dòng mới hơn.** Dòng được áp khi `written_xid` của nó lớn hơn `relay_xid` đang giữ. Dòng chưa có thì luôn áp. Dòng gửi lại, hoặc
  phiên bản cũ đến sau phiên bản mới, không lấy lại được dòng.
- **Nguồn vừa restore** (`system_identifier` đổi, mục 4): lần đọc đầy đủ đầu tiên được áp, không so dấu. Lý do: số giao dịch của cụm mới bắt
  đầu thấp lại.
- Năm kết cục (bốn từ bước 4; `NotServed` thêm 2026-12-17, bước 0.3 của `KE-HOACH-DON-SUNWIN.md`):
  - `Written`: đã ghi.
  - `Older`: đã có bản bằng hoặc mới hơn.
  - `Held`: ván Dealer chưa có, còn phase 1, trong lúc đồng hồ chưa đo hoặc đang lệch. Không ghi, nên không có ván của ta trên nó. Khung kế
    của nguồn viết lại dòng, và dòng được giao lại.
  - `Unwritable`: kết quả mà cửa ghi không bao giờ nhận. Đó là ván của bàn lightning ghi trơn từ trước live-core-15, hoặc kết quả không mang
    đúng lightning của nó. Dòng được bỏ qua và ghi log.
  - `NotServed`: dòng của game mà server nhận không phục vụ (không có trong `LiveFakeFeed.Games`, cũng là danh sách nó khai với nguồn).
    Xét trước khi đọc hay ghi gì; không ghi; đếm, và log tối đa mỗi phút một dòng kèm các gid; con trỏ vẫn tiến. Lý do: nguồn bỏ qua danh
    sách khai thì giao mọi game của nó, mà CHECK của bên nhận chỉ nhận game của mình ⇒ một dòng bị từ chối mãi làm relay đứng cho mọi game
    (rủi ro R1 của kế hoạch dọn).
- **Khác bản nháp:** bản nháp ném lỗi ở ca `Unwritable`. Một dòng ném mãi làm lần đọc hỏng mãi, nên relay đứng cho cả 13 game. Ca này vì thế
  được xét **trước** khi ghi bất cứ gì.

**`LiveRelayClient`** — vòng lặp nền của worker. Chỉ đăng ký khi `Live:Mode` là Relay.

- **Một bộ áp mỗi DB (A).** Vòng lặp giữ khoá tư vấn phiên `0x4C49_5645_5245_4C59` ("LIVERELY") trên chính kết nối nó áp dòng, và nhả
  khoá trước khi trả kết nối về bể (M14 ở §11.2).
  - Worker thứ hai (deploy chồng nhau, chạy nhầm) không lấy được khoá. Nó chờ 5 s rồi hỏi lại, không gọi nguồn, không áp gì.
  - Lý do: dòng chưa có ở nhận thì không có dấu để so. Hai bộ áp có thể tạo nó sai thứ tự.
- Vòng: đọc con trỏ đã lưu → `GET` kèm `Bearer` → đo đồng hồ → áp → **lưu con trỏ sau khi áp** (mục 3).
  - Worker chết giữa chừng thì đọc lại đúng lần đọc đó; dấu từng dòng cho qua những gì đã áp.
- Nguồn trả 401 ⇒ log Error, chờ 1 phút. Lỗi khác (DB, HTTP, JSON) ⇒ lùi 1 → 30 s, đọc lại từ con trỏ đã lưu.
- Dọn `volta_match` mỗi giờ như feed vẫn dọn (Q-R6). HttpClient của relay không có bộ ghi log, và không qua proxy.

**`LiveRelayClock`** (mục 5, (C)).

- Lệch = giờ nguồn − (lúc gửi + `waited_ms` + nửa phần còn lại của khứ hồi).
- `waited_ms` là ô mới của hợp đồng: nguồn tự đo thời gian long-poll đã chờ trước lần đọc trả về.
- Khứ hồi đã trừ phần chờ dài hơn 2 s thì quá thô để đo: số cũ giữ nguyên.
- **Chưa đo được thì coi như lệch.** Lệch quá 1 s ⇒ không nhận ván Dealer mới (`Held`), log Error mỗi phút.

**`Live:Mode`** = `Off` · `Upstream` · `Relay` (mục 6).

- Không đặt thì suy từ `Live:Enabled`: true ⇒ Upstream, false ⇒ Off. Cấu hình prod không đổi; bài kiểm cấu hình prod ⇒ Upstream.
- Worker **dừng lúc khởi động** khi:
  - chế độ đặt ngược cờ: Upstream mà `Enabled` false; Off hoặc Relay mà `Enabled` true;
  - Relay mà bật Sunwin, bật broker video, hoặc có `seed.json` trong `SeedDirectory`;
  - có `Live:Relay:*` dưới chế độ khác Relay;
  - URL nguồn không phải https (http chỉ cho loopback), có query, fragment hay userinfo; hoặc khoá rỗng hay dài quá 64.

**Việc nền và lệnh.**

- `LiveSunwinPopRecorder` chạy cả ở Relay (Q-R6): server nhận cũng ghi lần nổ Sunwin của mình.
- `live-fake-round` từ chối ở Relay (Q-R8).

**Đối soát (mục 7, chạy ở mọi server, kể cả prod).**

- Q-R3 (b): `LivestreamBetsTakenWhileOpen` bỏ qua cược sau kết quả **chỉ** ở ván đã huỷ-hoàn vì `ResultBeforeClose`.
  - Các cược đó vào thông báo `LivestreamBetsAfterARefundedResultNoticeSql` (ván huỷ trong 1 giờ qua).
  - Cược ngoài cửa sổ vẫn là vi phạm ở mọi ván. Ván không huỷ-hoàn vẫn bị xét như cũ.
- Q-R2: thông báo `LivestreamBetsAfterTheLockNoticeSql` đếm cược có `placed_at ≥ locked_at` ở các ván đóng trong 1 giờ qua.

**`deploy/compose.relay.yml`** (override của server nhận).

- Worker: `Live__Mode=Relay`. Ghi tường minh `Live__Enabled`, `Live__Sunwin__Enabled`, `Live__Video__Enabled` = `"false"`. URL và khoá lấy từ
  `.env` của server nhận (`${LIVE_RELAY_URL:?}`, `${LIVE_RELAY_KEY:?}`).
- Hai màu gamehost: `Live__Betting__Games__329__CloseMargin` và `…435…` = 4 s (Q-R2). Prod giữ 3 s.
- Thư mục seed vẫn được mount. Trên server nhận nó được tạo rỗng; có `seed.json` thì worker không khởi động.

### 11.2 Kiểm

| Lớp | Kết quả |
|---|---|
| `LiveRelayReceiverTests` (hai DB, PG thật) | 7/7 |
| `LiveRelayModeTests` (chế độ, đồng hồ) | 12/12 |
| `LivestreamLateBetsTests` (Q-R2, Q-R3) | 1/1 |
| `LiveRelayReceiverEndToEndTests` (Api thật + `LiveRelayClient` + `LiveWorld`) | 7/7 |
| `LiveRelayEndpointTests` (`waited_ms` trong hợp đồng) | 5/5 |
| `DeployConsistencyTests` (override của server nhận) | trong 82/82 `Platform.Architecture.Tests` |
| Hồi quy: `Live` · `Live.Money` · `Live.Relay` · `Volta` · `Retention` | 100 · 131 · 27 · 47 · 14 |
| Hồi quy: `LiveMigrationTests` (V553 trong 6 danh sách) | 16/16 |
| Hồi quy Identity: cổng relay, đầu–cuối, `LiveEndpointContractTests`, `LiveVideoEndpointTests` | 19/19 |
| Hồi quy GameHost: `LiveRoundDriverTests`, `LiveBetDeskTests`, `LiveTablesResultsTests`, `LiveRelayDepthTests` | 24/24 |
| Mẫu `SocketGatewayTests` Live (C5, hệ số 329, số may mắn 435) | 3/3 |
| Build cả solution `--no-incremental` | 0 cảnh báo |

Cửa ghi tách ra (`Doors`) chạy lại đúng các bài cũ của feed ở trên: hành vi của prod giữ nguyên.

Các bài mới kiểm:

- **Cửa ghi:** cửa của feed đóng dấu bằng đồng hồ DB, dù lời gọi mang giờ của hôm qua. Writer giữ đúng giờ được giao (cả `locked_at` của ván
  Kết quả kèm lightning).
- **Dấu:** dòng gửi lại, và bản cũ đến sau bản mới ⇒ `Older`, gương không đổi (cả 4 bảng).
- **Restore:** dấu ở nhận cao hơn mọi số của nguồn. Không restore ⇒ `Older`; có restore ⇒ áp, dấu mới là của nguồn.
- **Lệch giờ ở bộ áp:** ván đã có đi tiếp tới kết quả; ván mới còn mở bị `Held`; ván mới đã có kết quả vẫn ghi. Khung kế của nguồn, khi đồng
  hồ khớp lại, mở được ván của ta.
- **Dòng dở dang (B):** câu ghi Khoá ở nhận hỏng (trigger thử nghiệm) ⇒ không còn dòng nào, bộ mở ván không mở được gì. Ghi được rồi thì dòng
  đến trọn vẹn, đã khoá, vẫn không mở ván.
- **Kết quả trước giờ đóng, đến muộn:** nguồn ghi kết quả 1 s trước lúc ván ta đóng, nhận chỉ nhận được sau đó ⇒ `FreezeResultBeforeClose`,
  hoàn đủ.
- **`Unwritable`:** một dòng 329 ghi trơn và một dòng sai lightning bị bỏ qua; dòng bên cạnh vẫn ghi.
- **Chế độ:** cấu hình prod ⇒ Upstream; tắt lane ⇒ Off; server nhận ⇒ Relay; mỗi ca lẫn đều bị từ chối, kể cả có seed.
- **Đồng hồ:** công thức lệch (long-poll 20 s, chậm 3 s, nhanh 2 s, khứ hồi quá dài, chờ dài hơn khứ hồi). Chưa đo ⇒ không ván mới; đo thô
  ⇒ giữ số cũ.
- **Hai DB đầu–cuối (mục 8):** nguồn là Api thật (`ApiOverDatabase`), Dealer giả ghi qua cửa của feed. `LiveFakeFeed` cũng ghi qua đúng các
  cửa này, nhưng kết quả của nó theo dạng thật của từng game, mà luật thử của `LiveWorld` không đọc. Nhận là `LiveRelayClient` thật trên DB
  thứ hai, có tầng tiền thật.
  - Gương khớp từng ô ở cả 4 bảng; dấu khớp.
  - Ván ta mở trên ván Dealer, nhận cược, quyết toán đúng tiền; `result_recorded_at` ở nhận đúng giờ nguồn.
  - Nguồn đổi kết quả sau khi đã giao ⇒ nhận ghi `live_round_conflict`, kết quả và tiền không đổi.
  - Cắt nguồn ⇒ huỷ-hoàn đúng hạn (`NoResultInTime`). Nối lại ⇒ kết quả muộn vào gương, không trả gì.
  - Đồng hồ nhận chậm 3 s ⇒ đo được 3 s ± 0,5, không ván Dealer mới, không ván của ta.
  - **(A)** Hai client trên một DB, mỗi client một khoá ⇒ đúng một client gọi nguồn (client kia 0 lần gọi), một khoá tư vấn được cấp. Client giữ
    khoá dừng ⇒ client kia lấy khoá và áp thay đổi kế. Client dừng thì khoá được nhả, dù bể của nó vẫn giữ kết nối.
  - **Chết giữa chừng:** câu ghi ở nhận hỏng ⇒ đọc lại, con trỏ không được lưu. Hết hỏng ⇒ dòng (nguồn ghi đúng một lần) đến nơi, con trỏ lưu.
  - **Restore:** nhận còn con trỏ của cụm cũ và dấu cao ⇒ lần đọc đầy đủ áp đè lên, con trỏ mang `system_identifier` mới.
- **Compose:** override làm worker thành server nhận với từng công tắc tắt theo tên, biên 4 s ở cả hai màu. `compose.yml` của prod không nêu
  chế độ, không có khoá relay. Bản gộp (`docker compose … config`) đã xem tay.

Đột biến (khôi phục có kiểm băm, `cp` cho mtime mới; build lại `--no-incremental` rồi xanh 20/20 và 6/6). Cả 15 đều ĐỎ:

| # | Đột biến | Bài đỏ |
|---|---|---|
| M1 | nhận đóng dấu lại `result_recorded_at` bằng giờ của mình | kết quả trước giờ đóng, đến muộn (`Settle` thay vì `FreezeResultBeforeClose`) |
| M2a, M2b | bỏ chốt lệch giờ ở bộ áp | lệch giờ ở bộ áp (`Held` 0); đầu–cuối lệch 3 s (ván 9 có ở nhận) |
| M2c | client luôn báo đồng hồ khớp | đầu–cuối lệch 3 s |
| M3 | cho Relay chạy cùng `Live:Enabled` | chế độ: ca `Enabled=true` không bị từ chối |
| M4 | bỏ so dấu `relay_xid` | dấu: bản cũ đè bản mới |
| M5 | lưu con trỏ TRƯỚC khi áp | chết giữa chừng: con trỏ đã lưu khi dòng còn hỏng |
| M6 | bỏ khoá tư vấn (`… OR true`) | (A) hai client: client thứ hai cũng gọi nguồn |
| M7 | Mở dòng trong giao dịch riêng, phần còn lại sau (B) | dòng dở dang: còn dòng phase 1 chưa khoá cho bộ mở ván |
| M8 | bỏ ngoại lệ Q-R3 | `LivestreamLateBetsTests`: ván đã hoàn thành vi phạm |
| M9 | thông báo Q-R3 câm | như trên: thiếu thông báo |
| M10 | thông báo Q-R2 câm | như trên: thiếu thông báo khoá |
| M11 | cửa của feed lấy giờ lời gọi mang theo | bài canh cửa ghi: `recorded=40` thay vì `now` |
| M12 | client không nhận ra restore | đầu–cuối restore: dòng mới không đè dấu cao |
| M13 | bỏ ca `Unwritable` của kết quả sai lightning | `Unwritable`: lỗi `ArgumentNullException`, cả lần đọc hỏng |
| M14 | không nhả khoá trước khi trả kết nối về bể (mã trước bản vá) | client dừng mà khoá vẫn treo trong bể: 1 thay vì 0 |

M14 là lỗi tìm ra khi soát lại vòng lặp. Khoá tư vấn là khoá **phiên**: Npgsql reset phiên ở lần dùng kế của kết nối, không phải lúc trả về
bể. Worker gặp một lần đọc hỏng sẽ mở lại vòng trên kết nối khác và tự chờ chính mình tới khi kết nối cũ được dùng lại hoặc bị dọn (5 phút).
Bản vá: vòng giữ khoá nhả khoá trong `finally`. Bài mới đỏ trên mã cũ, xanh sau bản vá.

### 11.3 Đồng hồ: chốt lệch chặn gì, không chặn gì (C)

- **Chốt chỉ chặn ván Dealer MỚI.** Ván của ta đã mở vẫn nhận cược tới `closes_at`. Mốc đó được so với **đồng hồ của server nhận**.
- Đồng hồ nhận **chậm X** ⇒ cửa sổ cược lọt sau lúc Dealer khoá dài thêm X. `placed_at` cũng chậm đúng X, nên đối soát không thấy.
- Biên 3–4 s (`CloseMargin`) đủ cho lệch ≤ 1 s. Nó **không** đủ cho một cú nhảy đồng hồ đột ngột, ví dụ VM bị di chuyển sang máy khác.
- Vì vậy server nhận **bắt buộc** chạy chrony hoặc NTP. `docs/HUONG-DAN-DEPLOY.md` mục 12 có lệnh kiểm `chronyc tracking`.
- Thông báo "cược sau lúc Dealer khoá" (Q-R2) là phép bắt **hậu kiểm**: nó đo lỗ hở sau khi đã xảy ra, không chặn trước.

### 11.4 Ghi lại, cần lead chốt ở bước 6

- **`deploy/scripts/deploy.sh` ghi cứng `-f deploy/compose.yml`.** Lead chốt: thêm override khi `.env` có `LIVE_RELAY_URL`, kèm chốt chặn ở
  máy nguồn. Đã làm ở bước 5 (§12.3).
- Dòng `Held` chỉ đến lại khi nguồn viết lại nó. Feed viết lại dòng đang mở ở mỗi khung (Q-R9), nên ván còn mở luôn được giao lại. Một ván nguồn
  chỉ ghi một lần trong lúc đồng hồ lệch thì không bao giờ được nhận; khi đó cũng không có ván của ta trên nó (đóng khi hỏng).
- Api của server nhận cũng gắn cổng relay. Bảng khoá của nó rỗng, nên mọi lần gọi bị 401.
- Video ở server nhận là bước 5. Vé đã được relay sang `game.live_video_token`, nhưng chưa kiểm nó phát được trên tên miền khác.

## 12. Bước 5 — video ở server nhận, và việc lead giao kèm (Lõi Live 2026-11-29, nhánh `live/relay` cắt lại từ main `00524556`)

### 12.1 Video: đường vé không cần mã mới

Vé video khoá theo **tên miền trang player của nhà cái**. Nó không khoá IP, không khoá tên miền nhúng trang (đo C3a.1 và V0, `THIET-KE-LIVE.md`
§6.3). Người chơi luôn nạp trang của nhà cái trong iframe (V-B). Vì vậy vé của nguồn phát được cho người chơi của server nhận, dù server nhận ở
tên miền nào.

Kiểm mã từ đầu tới cuối, không thấy chỗ nào gắn với server nguồn:

- **Api** (`LiveEndpoints.Video.cs`) chỉ đọc kho vé: vé còn mở được kết nối 30 s nữa (theo đồng hồ của server nhận), và công tắc game mở (của
  server nhận). Trang player là URL tuyệt đối của nhà cái, ghi sẵn trong dòng vé lúc nguồn mint.
- **Relay** chuyển `game.live_video_token` như ba bảng kia (bước 4). Vé gia hạn ở nguồn (Sunwin 2/3 của 1.800 s, C5 khoảng 200 s) tới server
  nhận ở lần đọc kế.
- **Client:** vá #38/#39 (`GameConfigManager.allowLiveVideo`) không nêu tên miền nào. CSP của trang người chơi lấy theo `PLATFORM_SITE_HOST`
  (`frame-src 'self' https:`): server nhận có CSP của chính nó.
- **Nhiều người xem chung một vé** đã là cách của nguồn hôm nay (một vé mỗi game). Mint vé mới không cắt vé đang phát.

Bài mới: `A_receivers_players_are_handed_the_sources_video_tickets_and_their_renewals_and_no_log_line_carries_one`. Hai Api thật trên hai DB,
`LiveRelayClient` thật ở giữa.

- Người chơi đăng ký ở server nhận, xin `auth-stream` (305) và `stream-token` (323) ⇒ nhận đúng vé và trang player của nguồn.
- Nguồn gia hạn ⇒ vé mới tới tay trong một lần đọc.
- Vé chỉ còn 20 s (theo đồng hồ nhận) ⇒ không trao.
- Không dòng log nào của nguồn, relay hay server nhận chứa vé.

**Chưa đo được: phát thật.** Phép đo của plan ("client thật trên server nhận, tên miền khác, phát ≥ 1 game Sunwin + 1 game C5, đếm khung WS
H5Live") cần vé thật của nhà cái, mà vé thật chỉ có ở prod. Làm được một trong hai cách, cả hai đều chạm prod nên chờ lead:

- (a) Sau khi phần nguồn lên prod: lead cấp một khoá cho một server nhận thử cục bộ. Khoá đi thẳng vào tệp `.env` cục bộ, không qua chat.
  Server nhận cục bộ (tên miền khác) phát 305 + một bàn C5; Playwright đếm khung H5Live. Xong thì thu hồi khoá.
- (b) Gộp vào bước 6 (server nhận thử trên VPS mới), đo ở đó.

### 12.2 Hai sửa nhỏ của bước 4 (lead soát bước 4)

- **`FOR NO KEY UPDATE`** thay `FOR UPDATE` khi bộ áp giữ dòng, ở cả 4 bảng (vá cùng hình dạng). Khoá của dòng không bao giờ đổi, và
  `FOR UPDATE` chặn `KEY SHARE` của khoá ngoại.
  - Ví dụ cụ thể: bộ mở ván của ta chèn `live_bet_round` (khoá ngoại tới `live_round`) và sẽ phải chờ một lần ghi relay chậm.
  - Đã xét: chỉ mục duy nhất duy nhất của `live_round` là khoá chính, và danh sách SET của cửa Mở không chạm nó. Vì vậy `ON CONFLICT DO UPDATE`
    cũng chỉ giữ `NO KEY UPDATE`.
  - Bài mới: một lần ghi relay chậm 3 s (trigger thử nghiệm) ⇒ ván của ta vẫn mở ngay trên ván Dealer đó, dưới 1,5 s.
- **Lightning sai dạng ⇒ `Unwritable`.** Cửa Khoá và phép ghép kết quả ném `ArgumentException` với lightning không ở dạng một. Bộ áp giờ xét
  `LiveLightning.TryReadLightning` (và phần kết quả trước dấu `|` không rỗng) **trước** khi ghi. Bài `Unwritable` thêm hai dòng: một dòng còn mở
  đã khoá với `B=2`, và một dòng có kết quả với `a=0`.
- **Thêm (cần lead xem):** vòng lặp client giờ bắt **mọi** lỗi, chỉ trừ lúc dừng, thay cho một danh sách loại lỗi.
  - Lý do: một loại lỗi danh sách bỏ sót làm dừng cả worker (P7b, đối soát) và khởi động lại mãi trên cùng lần đọc.
  - Mỗi dòng là một giao dịch riêng, nên đọc lại từ con trỏ đã lưu không giả định gì đã ghi.
  - Bài mới: nguồn trả một thân thiếu danh sách dòng (`NullReferenceException`, ngoài danh sách cũ) ⇒ lần đọc đó hỏng, worker sống, lần đọc
    kế áp dòng.

### 12.3 `deploy.sh`: server nhận tự thêm override, chốt chặn ở máy nguồn

- **`deploy/scripts/relay-role.sh <.env> [<thư mục monitor>]`** quyết server chạy stack nào.
  - `.env` có dòng `LIVE_RELAY_URL=<giá trị>` (không phải chú thích, không rỗng) ⇒ in `-f deploy/compose.relay.yml`. Không có ⇒ không in gì.
  - **Chốt chặn:** `.env` nêu nguồn mà máy có live monitor ⇒ thoát 1, "Nothing was changed".
    - "Có live monitor" nghĩa là `/opt/live-monitor` chứa bất cứ gì ngoài thư mục `seed/` rỗng. Thư mục `seed/` rỗng thì máy nào chạy worker
      cũng có, vì mount của worker tạo sẵn (`create_host_path`). Máy nguồn có `relogin.env`, `refresh.sh`, `seed/seed.json`.
    - Thư mục không đọc được ⇒ cũng từ chối (không phân biệt được).
- **`deploy.sh` và `switch.sh`** hỏi nó ngay sau khi kiểm `.env`, trước khi lấy khoá prod (thay đổi đầu tiên), rồi đưa câu trả lời vào lệnh
  compose. `rollback` đi qua `deploy.sh`.
  - `switch.sh` cũng phải có, vì đổi màu gamehost trên server nhận mà thiếu override sẽ đưa biên 329/435 về 3 s. Tìm ra khi quét mọi chỗ dựng
    lệnh compose của prod.
  - `PLATFORM_LIVE_MONITOR_DIR` (mặc định `/opt/live-monitor`) chỉ để bài kiểm trỏ vào thư mục của chính nó, vì CI chạy các bài này trên VPS
    prod.
- Kiểm:
  - `tools/test_relay_role.py` chạy thật kịch bản, cả hai nhánh và mọi ca từ chối: seed, `relogin.env`, tệp khác, seed không phải thư mục,
    thư mục không đọc được (chỉ chạy được ở Linux không phải root), `.env` không đọc được. Dòng chú thích, giá trị rỗng, `LIVE_RELAY_URLS` không
    tính.
  - `tools/test_switch.py` thêm một ca: server nhận đổi màu với override; cùng `.env` trên máy nguồn ⇒ từ chối, không gọi gì.
  - `DeployConsistencyTests` kiểm phần nối dây: cả hai kịch bản hỏi `relay-role.sh` trước khoá, mọi lệnh compose mang câu trả lời, và thư mục
    nó soi là nơi worker mount seed.
- Trên máy này, `subprocess` của Python gọi trúng bash của WSL (Windows tìm `System32` trước PATH), nên các bài `tools/` chạy cục bộ qua một
  bộ chạy trong scratchpad chỉ chữ `bash` về Git Bash. CI trên Linux chạy chúng như thường.

### 12.4 Lỗ của bước 3 tìm ra khi chạy `tools/`

`live-relay-key` có trong bảng lệnh của worker (bước 3), nhưng thiếu trong nhãn ảnh `platform.worker.commands` (`backend/Dockerfile`) và trong
danh sách của `tools/test_worker_commands.py`.

- Hệ quả: CI Python đỏ trên main, và `e2e/run.sh` không biết worker có lệnh này.
- Đã sửa: thêm vào nhãn, vào danh sách lệnh của người vận hành, và nâng số lệnh lên 28. Bước 3 chỉ chạy bài .NET, bỏ sót bộ `tools/`.

### 12.5 Kiểm

| Lớp | Kết quả |
|---|---|
| `LiveRelayReceiverTests` (thêm bài khoá dòng, thêm hai lightning sai dạng) | 8/8 |
| `LiveRelayReceiverEndToEndTests` (thêm vé video, thêm thân hỏng) | 9/9 |
| `tools/test_relay_role.py` · `test_switch.py` · `test_worker_commands.py` | 6 (1 bỏ qua) · 6 (1 bỏ qua) · 6 |
| `Platform.Architecture.Tests` (thêm bài nối dây `relay-role.sh`) | 83/83 |
| Hồi quy: `Live` · `Live.Money` · `Live.Relay` · `Volta` | 100 · 131 · 28 · 47 |
| Hồi quy Identity: cổng relay, đầu–cuối, `LiveVideoEndpointTests` | 16/16 |
| Hồi quy GameHost: `LiveRoundDriverTests`, `LiveRelayDepthTests` | 14/14 |
| Build cả solution `--no-incremental` | 0 cảnh báo |

Hai bài bỏ qua ở máy này, đều chạy ở CI: thư mục không đọc được (Windows liệt kê được thư mục không quyền), và chờ khoá prod (`flock` không có
trên Git Bash).

Đột biến (khôi phục có kiểm băm, `cp` cho mtime mới; build lại `--no-incremental` rồi xanh: receiver 8/8, đầu–cuối 9/9, kiến trúc 83/83,
`tools` OK). Cả 8 đều ĐỎ:

| # | Đột biến | Bài đỏ |
|---|---|---|
| M15 | `relay-role.sh` không xét seed của monitor | `test_relay_role`: máy có `seed/seed.json` không bị từ chối |
| M16 | `relay-role.sh` không xét tệp riêng của monitor | như trên: `relogin.env` không bị từ chối |
| M17 | `deploy.sh` không hỏi `relay-role.sh` | `DeployConsistencyTests`: "does not ask relay-role.sh" |
| M18 | lệnh compose của `switch.sh` thiếu override | `test_switch`: server nhận đổi màu không có `compose.relay.yml` |
| M19 | bỏ xét dạng lightning | `Unwritable`: `ArgumentException 'B=2'`, cả lần đọc hỏng |
| M20 | vòng lặp lại bắt theo danh sách loại lỗi | đầu–cuối: worker chết ở thân thiếu danh sách, không đọc lại |
| M21 | giữ dòng `live_round` bằng `FOR UPDATE` | bộ mở ván bị chặn tới hết hạn câu lệnh |
| M22 | không ghi vé video của nguồn | đầu–cuối video: người chơi của nhận không có vé |

## 13. Bước 6 — server nhận thử cục bộ, 2 giờ (Lõi Live 2026-11-29, nhánh `live/relay` cắt lại từ main `f75a1844`)

Đạt mọi tiêu chí của §6 bước 6; lead nhận số đo ngày 29/11.

- Đồng hồ của máy thử không đạt §12.2 bước 4: VM chậm tới 1,4 s. Chốt lệch đã giữ 8,5 % ván mới, đúng thiết kế (§13.3).
- Một lệch hiển thị ở bộ áp đã sửa trong làn (§13.10). Nó không chạm tiền hay kết quả.

### 13.1 Dựng

- **Stack:** stack prod (`deploy/compose.yml` + `deploy/compose.relay.yml`) trên Docker Desktop của máy dev, project `relayrx`.
  - Ảnh dựng từ `cc752a73`: mã như prod `438aad02`, chỉ thêm tài liệu.
  - Thêm một override nằm trong scratchpad, không vào repo:
    - origin khác: `https://receiver.localhost` (Caddy `local_certs`, chỉ cổng loopback 443);
    - Postgres mở cổng loopback cho bộ đo;
    - worker: `Live__SeedDirectory` và `Live__ProxyUrl` rỗng, bỏ mọi volume.
- **Khoá `local-test`:** prod cấp, đi thẳng vào tệp của lead. Compose đọc tệp đó qua `--env-file` thứ hai. Khoá không vào repo, log, chat hay
  tài liệu. Lead thu hồi lúc 03:58:08 UTC; sau đó cổng trả 401.
- **Kiểm trước `up`** (trên cấu hình compose đã render):
  - worker `Live__Mode=Relay`; `Live__Enabled`, `Live__Sunwin__Enabled`, `Live__Video__Enabled` đều `false`;
  - không seed, không proxy, không volume;
  - `relay-role.sh` in `-f deploy/compose.relay.yml`.
  - Server nhận không có tài khoản nhà cái nào, không feed nào.
- **Client:** cùng bản prod `647c7d3aa8c9f015`.
- **DB nhận:**
  - Tài khoản thử `rxtest01` (10.000.000) tạo trên DB nhận; không bao giờ dùng tài khoản prod.
  - Mở 305 và 323 trên DB nhận.
  - Bot và đám đông theo cấu hình gốc.
- **Khung đo:** 01:44:06–03:49:06 UTC (7.500 s). Số ván và kết quả so trên đúng 2 giờ, 01:44:06–03:44:06.

### 13.2 Cách đo

| Đo gì | Cách |
|---|---|
| Độ trễ | Bộ đo đọc `game.live_round` của DB nhận mỗi 250 ms. Lần đầu thấy mở / khoá / kết quả (đồng hồ VM) trừ mốc của nguồn giữ trên dòng (`first_seen_at`, `locked_at`, `result_recorded_at`, đồng hồ nguồn). |
| Đồng hồ | `chronyd -Q` trong một container mỗi 5 phút, hai máy NTP (`time.google.com`, `time.cloudflare.com`). Độ trễ thật = độ trễ đo + số giây VM bị chậm. Khoảng bù lấy số nhỏ nhất và lớn nhất trong bốn số đo quanh sự kiện (mẫu trước và mẫu sau, mỗi mẫu hai máy). |
| Số ván, kết quả | Làm sau khi dừng worker nhận, vì cổng cho mỗi khoá một lần gọi một lúc. Một lần đọc đầy đủ của nguồn, so từng ô với DB nhận. Thêm một lần đọc `after=<con trỏ đã lưu>`: dòng đổi sau lúc dừng không tính. Vé so bằng sha256. |
| Prod bị đá không | Live monitor của prod, mỗi phút, chỉ đọc: `lastFrameAt` của 305 và 306. |
| Tải nguồn | Số lần gọi = bộ đếm cập nhật `game.live_relay_cursor` (mỗi câu trả lời là một UPDATE). Byte trên dây = tcpdump trong namespace mạng của worker, chỉ độ dài gói, 10 phút. Cỡ thân = bản sao vòng đọc của client, 3 phút, chạy khi worker đã dừng. |

### 13.3 Đồng hồ: VM không chạy NTP ⇒ 8,5 % ván bị giữ

- **Nguồn:** systemd-timesyncd, lệch NTP +0,4 ms.
- **Nhận:** VM của Docker Desktop đồng bộ theo giờ Windows. Nó chậm 0,07–1,40 s so với NTP (50 mẫu), và chậm dần theo răng cưa: VM được
  chỉnh từng bước, rồi lại trôi.
  - Theo §12.2 bước 4 (lệch từ 0,1 s là không đạt), máy thử không đạt. Có chủ đích: để đo xem chốt làm gì.
- **Từ 02:39:28 có những quãng lệch quá 1 s.** Chốt từ chối ván Dealer mới; không nới chốt.
  - 54 dòng Error `this server's clock is … ms off` (tối đa một dòng mỗi phút, 1.001–1.379 ms).
  - 141 / 1.667 ván (8,5 %) bị giữ lúc mới thấy, tất cả sau 02:39:28:
    - 111 ván chỉ tới cùng kết quả (dòng pha 2 không bị giữ);
    - 30 ván tới muộn lúc còn mở: nguồn viết lại dòng vào một lúc đồng hồ đã về dưới 1 s (đúng §11.4).
  - Không ván nào mất kết quả.
  - Lúc dừng worker còn 3 ván bị giữ chưa được viết lại. Nguồn viết lại chúng ngay sau đó, nên chúng rơi vào nhóm "đổi sau khi dừng".
- **Ván của ta mất theo:** ván Dealer bị giữ thì không có ván của ta, hoặc ván của ta mở muộn. Trong khung 2 giờ, 305 có 103 ván của ta trên
  109 ván Dealer, 323 có 123 / 131; tất cả đều quyết toán, 0 ván huỷ.
- **Không cược thật nào trong lúc lệch.** Hai cược thật (§13.7) đặt lúc 01:50–01:55, khi VM chậm dưới 0,5 s, trong biên đóng 3 s.
- **Bài học cho server thật:** chrony trước khi mở game Live là bắt buộc (§12.2 bước 4; HUONG-DAN-DEPLOY §13.3 bước 2 của repo
  Sunwin). Server nhận có đồng hồ trôi thì không mất tiền và không sai kết quả, nhưng mất một phần ván để cược.

### 13.4 Số ván và kết quả (01:44:06–03:44:06)

| Game | 305 | 306 | 313 | 320 | 321 | 322 | 323 | 324 | 325 | 327 | 328 | 329 | 435 | Tổng |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Ván, mỗi bên | 109 | 134 | 98 | 175 | 147 | 118 | 131 | 110 | 116 | 127 | 104 | 134 | 89 | 1.592 |
| Có kết quả, mỗi bên | 109 | 134 | 97 | 175 | 147 | 118 | 131 | 110 | 116 | 127 | 104 | 134 | 89 | 1.591 |

- Hai bên bằng nhau từng game. Lần đọc của nguồn không bị cắt ở game nào.
- **`result_raw` khớp 1.591 / 1.591 (100 %).** Ván thiếu kết quả là một ván 313, thiếu ở cả hai bên.
- **So từng ô trên lần đọc đầy đủ** (một lần đọc 1,9 MB, khứ hồi 0,75 s):

| Bảng | Dòng nguồn | Thiếu ở nhận | Lệch | Đổi sau khi dừng |
|---|---|---|---|---|
| `live_round` | 2.600 | 0 | 1 (`bet_open_at`, §13.10) | 31 |
| `live_video_token` | 11 | 0 | 0 (vé so bằng sha256) | 8 |
| `volta_match` | 120 | 0 | 0 | 4 |
| `volta_feed` | 2 | 0 | 0 | 2 |

- `relay_xid` của nhận bằng `written_xid` của nguồn ở mọi dòng đã so.
- `game.live_round_conflict` ở nhận: 0 dòng.
- **Bẫy của bộ so:** lần so đầu báo 60 dòng `volta_match` lệch. Lý do: nguồn trả `head_to_head` là chuỗi JSON, còn `row_to_json` của nhận trả
  đối tượng. Đọc chuỗi ra rồi so thì 0 lệch.

### 13.5 Độ trễ

Không tính 141 ván bị giữ (§13.3). "Thật" = độ trễ đo + số giây VM bị chậm (§13.2).

| Sự kiện | n | Đo p50 | Đo p95 | Đo max | p95 thật | Max thật (bù lớn nhất) |
|---|---|---|---|---|---|---|
| mở | 1.514 | −0,04 s | 0,48 s | 0,77 s | 0,72–1,51 s | 2,02 s |
| khoá (bàn có giờ khoá) | 210 | −0,04 s | 0,43 s | 0,61 s | 0,65–1,52 s | 1,91 s |
| kết quả | 1.657 | −0,10 s | 0,44 s | 0,71 s | 0,67–1,51 s | 2,04 s |

- **p95 < 2 s ở mọi sự kiện, kể cả với khoảng bù lớn nhất.**
- Phần lớn khoảng bù là sai số đồng hồ VM, không phải độ trễ.
  - Long-poll trả ngay khi có thay đổi.
  - Khứ hồi trừ thời gian nguồn chờ: p50 187 ms, p95 229 ms (§13.9).

### 13.6 Prod không bị đá

- Live monitor đọc 125 lần, 0 lỗi. Tuổi `lastFrameAt`:
  - 306: p50 11 s, p95 30 s, tối đa 47 s;
  - 305: p50 16 s, p95 36 s.
- Một lần 305 đứng 284 s (01:57:32–02:02:43). Đó là bàn Dealer Sunwin tự nghỉ:
  - ván 2553678 có kết quả lúc 01:57:32, ván kế liền số 2553679 mở lúc 02:02:43, không thiếu số nào;
  - 306 chạy suốt quãng đó (cùng kết nối Sunwin);
  - server nhận không có feed nào.
- Việc đã làm với prod: đọc monitor và `report.reconcile_run` (chỉ đọc), gọi cổng relay. Không ghi gì lên prod. Lead thấy lần gọi cuối bằng
  khoá lúc 03:54:13, khớp lần đọc đầy đủ cuối của bộ so.

### 13.7 Cược thật ở server nhận

Client thật (Playwright, Chrome) ở `https://receiver.localhost`, tài khoản `rxtest01` của DB nhận, Tài Xỉu Live 305.

| Phiên | Cược | Kết quả | Trả | Sổ cái sau | Ván của ta |
|---|---|---|---|---|---|
| 2553672 | TÀI 10.000 | 1-3-4 = 8 (Xỉu) | 0 | 9.990.000 | quyết toán, 1 cược |
| 2553676 | TÀI 10.000 + CHẴN 10.000 | 3-4-5 = 12 (Tài, Chẵn) | 39.600 (2 × 1,98) | 10.009.600 | quyết toán, 2 cược |

- Nhãn tiền của client và khung 1956 (`+39,600`) khớp sổ cái.
- Monitor của prod ghi đúng `resultRaw "134"` cho phiên 2553672.

### 13.8 Video phát thật (phép đo của bước 5)

Client thật ở `https://receiver.localhost`, vé relay sang từ nguồn, trang player của nhà cái trong iframe. Đếm khung WS của
`wss://bintu-h5live-secure.nanocosmos.de/h5live/authstream` trong 60 s, theo khoảng 10 s:

| Game | Khung | Byte | Khung mỗi 10 s |
|---|---|---|---|
| 305 (Sunwin) | 1.887 | 20.891.820 | 302 · 305 · 303 · 302 · 302 · 212 |
| 323 (C5) | 1.882 | 19.804.724 | 313 · 319 · 313 · 315 · 313 · 92 |

Khoảng cuối ít khung hơn vì cửa sổ đo đóng giữa khoảng.

### 13.9 Tải của nguồn cho mỗi server nhận

| Số | Giá trị |
|---|---|
| Lần gọi | 35,2 / phút (3.894 lần trong 110 phút) |
| Trên dây, từ nguồn (TLS + HTTP) | ~1,9 KB / lần, ~64 KiB / phút, ~89 MiB / ngày |
| Trên dây, lên nguồn | ~210 B / lần |
| Thân một lần đọc thường (102 lần) | p50 942 B, p95 2,3 KB, tối đa 3,5 KB; 1–2 ván mỗi lần |
| Lần bắt kịp sau 3 phút dừng | 35 KB (36 ván, 8 vé) |
| Lần đọc đầy đủ (server mới, hoặc nguồn đổi cụm) | 1,9 MB, khứ hồi 0,75 s |
| Nguồn chờ long-poll | p50 1,5 s, p95 4,5 s |

- Mười server nhận ≈ 6 lần gọi / giây và ≈ 0,9 GiB / ngày ở nguồn.
- Mỗi lần gọi là một câu đọc theo chỉ mục `written_xid`. `last_seen_at` ghi tối đa một lần mỗi phút.

### 13.10 Log, và lệch giờ mở (đã sửa)

**Log của worker nhận:**
- Error duy nhất là 54 dòng lệch đồng hồ (§13.3).
- `Unwritable` 0, lỗi đọc 0, bị từ chối khoá 0, đổi cụm 0, bộ áp khác giữ khoá 0.
- Các container khác chỉ có cảnh báo của máy này: hũ LAB bật, người kể Tài Xỉu thường trễ ba lần, định dạng Caddyfile.

**Bí mật:** không có khoá, không có vé nào trong 10,5 triệu ký tự log của 7 container. Đếm bằng chương trình, không in.

**Lệch:** 305 phiên 2553749 có giờ mở `NULL` ở nhận, `03:16:06.812` ở nguồn.
- Ván Sunwin chỉ thấy qua lịch sử được ghi bằng `SettleFromHistoryAsync`: ghi kết quả trước, rồi `UPDATE … SET bet_open_at` ở một giao dịch
  riêng.
- Server nhận đọc giữa hai lần ghi đó. Khi bản có giờ mở tới, dòng ở nhận đã ở pha 2, nên bộ áp không chạy nhánh mở (`OpenWithKeyAsync`): chỉ
  settle (kết quả đã có, không đổi) rồi đóng dấu `relay_xid`.
- Chỉ là chữ hiển thị: tiền không đọc `bet_open_at`; kết quả và đối soát không đổi.

**Sửa** (lead chốt 29/11):
- Câu UPDATE của nguồn thành một cửa: `LiveRoundStore.Doors.RecordOpenTimeAsync`, chỉ ghi khi dòng chưa có, không bao giờ ghi đè.
  `SettleFromHistoryAsync` gọi nó.
- Server nhận đi qua cùng cửa: `LiveRoundWriter.RecordOpenTimeAsync`, gọi ở nhánh pha 2 của bộ áp khi dòng nguồn có `bet_open_at`.
- Bài mới, hai DB: `An_open_time_the_source_writes_after_the_result_reaches_a_receiver_holding_the_round_settled_and_never_replaces_one`.
  - Nguồn ghi kết quả; nhận đọc và áp.
  - Nguồn ghi giờ mở; nhận đọc và áp ⇒ giờ mở tới, hai DB khớp từng ô (`RelayMirror`).
  - Một dòng mới hơn nêu giờ mở khác ⇒ giờ mở đang giữ không đổi.

**Quét cùng hình dạng** (cột nguồn ghi ở giao dịch riêng sau khi dòng đã qua pha mà bộ áp rẽ nhánh):

| Bảng / cột | Nguồn ghi khi nào | Ở nhận |
|---|---|---|
| `live_round.bet_open_at` qua `SettleFromHistoryAsync` | sau kết quả, giao dịch riêng | **lệch duy nhất**, nay qua `RecordOpenTimeAsync` |
| `live_round` hũ (`jackpot_amount`, `…_at_result`, `…_accumulation`, `jackpot_raw`, `jackpot_amount_minor`) | `RecordJackpotAsync`, chỉ khi `phase = 1`; `jackpot_raw` còn qua settle (COALESCE) | tới đủ: dòng ở nhận còn pha 1 thì nhánh mở chạy trước settle; ván chưa có thì được tạo trọn |
| `live_round.locked_at`, `lightning` | `RecordLockAsync`, chỉ khi `phase = 1`; bàn lightning ghi cùng kết quả (`SettleWithLightningAsync`) | tới đủ, như trên |
| `live_round` các cột mở (`bet_close_at`, `time_bet`, `dealer_name`, `round_key`, `is_jackpot`) | `OpenAsync`, chỉ khi `phase = 1`; `is_jackpot` còn ghi một lần lúc settle | tới đủ |
| `live_round` kết quả | `SettleAsync` / `SettleWithLightningAsync`, đúng một lần (`result_raw IS NULL`) | tới đủ |
| `live_video_token` | một câu upsert ghi cả dòng | ghi cả dòng; không có nhánh pha |
| `volta_match` | `RecordMatchAsync` ghi cả dòng, COALESCE từng cột | cùng cửa, cùng dòng mới nhất |
| `volta_feed` | `RecordFrameAsync` + `RecordJackpotAsync` (bốn cột hũ luôn ghi cùng nhau) | cùng hai cửa |

- Migration sửa dữ liệu ở nguồn (kiểu V353, V354) cũng chạy ở server nhận, vì hai bên cùng bộ migration.

**Kiểm:**
- `LiveRelayReceiverTests` 9/9 (thêm bài trên).
- Hồi quy `Live` 100/100, `Live.Relay` 29/29, đầu–cuối relay 9/9, kiến trúc 83/83.
- Build cả solution 0 cảnh báo.
- Đột biến (khôi phục có kiểm băm, ghi tệp mới; build lại `--no-incremental` rồi xanh 9/9). Cả hai đều ĐỎ:

| # | Đột biến | Bài đỏ |
|---|---|---|
| M23 | bộ áp không ghi giờ mở ở nhánh pha 2 | bài mới: giờ mở ở nhận vẫn `-` |
| M24 | cửa giờ mở ghi đè (bỏ `AND bet_open_at IS NULL`) | bài mới: dòng mới hơn thay giờ mở đang giữ |

### 13.11 Sau lượt thử

- Worker nhận dừng lúc 03:49:40 UTC, rồi cả stack `relayrx` dừng. Volume giữ lại làm bằng chứng; xoá khi lead không cần nữa.
- Lead đã thu hồi `local-test` (03:58:08 UTC). Lượt đối soát 7041 của prod sạch.
- HUONG-DAN-DEPLOY §13 của repo Sunwin (lead, `ffed34f0`; repo này chỉ còn chỉ dẫn sang đó) không có gì trái với lượt thử. Lượt thử còn cho
  thấy vì sao bước 13.3.2 (chrony) phải làm trước.
