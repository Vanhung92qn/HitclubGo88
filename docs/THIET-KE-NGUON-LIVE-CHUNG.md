# Thiết kế: một nguồn Live cho nhiều server

> **Trạng thái: chủ dự án chốt §7 ngày 2026-11-28 (Q1–Q4 chọn đề xuất, Q5 theo mặc định).** Giao làn Lõi Live 28/11 (nhánh `live/relay`).
> Bước 1 (kiểm kê, §8) xong 28/11; lead chốt §8.5 cùng ngày. Bước 2 (dấu thay đổi ở nguồn, §9) xong 29/11, lead xác nhận. Bước 3 (cổng + khoá, §10) xong 29/11, chờ lead soát.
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
