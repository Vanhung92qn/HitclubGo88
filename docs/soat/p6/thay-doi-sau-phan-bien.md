# THIET-KE-P6 — thay đổi sau phản biện (bản nháp → v2)

Ngày 2026-10-10. Đi kèm `THIET-KE-P6-v2.md`. Bản phản biện (`critique-P6.md`) là **lời khai**: phát hiện nào làm đổi thiết kế đều
được mở lại ở mã client (`C:\SourceCode\Client\assets`) hoặc mã nền tảng (`C:\SourceCode`) trước khi nhận. Không tệp nào của repo
bị sửa; không build, không chạy test, không chạm máy chủ. Một con số được tính lại bằng mô phỏng số học (400.000 tay bài, hằng số
lấy từ `Settlement.cs`) — không chạy mã của repo.

**Về `main`:** lúc bắt đầu `main` = `340156d`, đúng như lead ghi. **Trong lúc sửa, `main` tiến tới `1809d1c`** (02:32 và 02:45
ngày 2026-10-10: gộp phần nối dài của `p5/review-fixes-harness` rồi `p5/review-fixes-narrator`). v2 ghi trạng thái **lúc chốt**
(§2.3) thay vì trạng thái lúc giao việc; các dòng dẫn vào ba tệp của cổng đã đổi (`SocketSession.cs`, `ZoneCommands.cs`,
`ZoneWatches.cs`) được mở lại ở `1809d1c`; các tệp khác được dẫn không đổi giữa hai commit (đã so `git diff --name-only`). Hệ quả
dễ chịu: P6.3 (cổng) không còn chờ nhánh nào.

Viết tắt client như trong v2 (TLFS, TVC, GPM, LVC, BFS, NV, TFS, BM, GI, BBG, GNRH, DEF).

---

## 1. Từng phát hiện

| Phát hiện | Kết luận | Lý do, và điều đã kiểm (tệp:dòng) | Mục của v2 đã đổi |
|---|---|---|---|
| **P6-1** ngoại lệ ⇒ huỷ-hoàn là lối thoát khỏi ván đang thua | **Nhận** (theo quyết định của lead) | `Round.Play` / `Pass` trả lời từ chối bằng giá trị (`Round.cs:193-224`); bốn chỗ còn ném được đúng như phản biện kê: `HandOf` (`Round.cs:105-116`), `TimeoutMove` khi ván đã xong (`Round.cs:272-281`), `Move.Play` rỗng (`Round.cs:51-52`), `new Card` / `CardSet.Of` (`Card.cs:52-60`, `CardSet.cs:52-66`). Chưa có lớp bọc nào ⇒ đây là chính sách, không phải lỗ trong mã đã gộp | §4.2; §5.1 (vòng chơi là giá trị bất biến, toàn phần; `RoundStep.Next`); §5.2 (hai làn thư; ba lớp chặn; lỗi lệnh ≠ lỗi bàn; câu chữ theo pha; **bảng sáu thứ kết thúc ván không kết quả và ai gây được**); §5.3 (`TableClock` bắt lỗi theo bàn); §7; V20, V31; T16, L14 |
| **P6-2** "sẵn sàng" sống lâu hơn kết nối | **Nhận** (lead quyết; báo chủ dự án, không hỏi) | Sau mỗi `202` client tự gửi lại `cmd 5` hoặc hiện nút (TLFS:1470-1477); quay lại tab lúc chờ thì client tự rời (TLFS:520-522); socket nửa-mở tới 40 s (`RealtimeEndpoints.cs:21, 226`) | §5.9 (gỡ gắn xoá cờ); §5.10 (sẵn sàng thuộc lần gắn; ai được chia); V33; L1. Thêm so với phản biện: luật "còn sống" theo ping của client là ứng viên, **chưa quyết** (S2) |
| **P6-3** "chặt tính cuối ván" mà luật không có tiền chặt | **Nhận** | Chín `SettlementReason`, không có chặt (`Settlement.cs:7-35`); "nobody else pays or receives anything" (`Settlement.cs:49`); `RoundOutcome` không có lịch sử nước đi (`Round.cs:65`); NHAT-KY:343 ghi "chặt tính cuối ván" trong nhóm "theo đề xuất của agent chính", NHAT-KY:153 "Người thua chỉ trả người thắng"; câu Q12 gốc có hai phương án (`recon-tlmn-sources.md:194`); bảng luật im lặng (`recon-tlmn-client.md:850`); client hiện được +/− (TLFS:758, 1099-1114) | §0; §1; §5.6 (đoạn "Tiền chặt — mã đang làm đúng điều gì" + bốn thứ phải đổi nếu chủ dự án muốn có); §5.14 dòng `251`; câu 1 |
| **P6-4** phanh đóng không có đường mở; khoản kẹt lây sang bàn khác | **Nhận** | Mỗi người đúng một ví bàn cho mọi bàn (`V002_ledger_foundation.sql:150`); kịch bản "C bị bỏ lại bàn trắng" đọc được từ TLFS:540 và BFS:158-160 | §5.5 (trạng thái 4, `quarantined_at`, chuyển `1→4`, `4→3`); §5.6 (ví bàn = 0 mới được giữ; phanh "≥"; cột Cách ly; ý định huỷ chỉ là mã ván); §5.16 (khôi phục không lặp trên ván không huỷ được); §5.17 (`NoQuarantinedRound`); §7; V10, V32; lệnh `tables-void` |
| **P6-5** lá úp chỉ được bảo vệ tới mép actor | **Nhận** | Watch chỉ có cho zone minigame, khoá theo plugin (`ZoneWatches.cs:6-23`); `SetSession` chỉ dọn watch của minigame (`SocketSession.cs:686-712`); lúc giao không so phiên (`SocketSession.cs:820-824`); 16 socket mỗi phiên (`SocketRegistry.cs:34`). Kiểm thêm: thông điệp ngoại lệ của luật thuần gọi tên lá (`CardSet.cs:61`) ⇒ luật "không ghi `Message`" | §5.4 mục 5 (ba chốt ở chặng cuối); §5.9 (`RoomBinding`, hai cách một lần gắn kết thúc); V1 (hai bộ soi + các ca đăng xuất / đá / gắn lại), V2 (lời gọi log); §11.2 (không dùng lại `IZoneWatch`) |
| **P6-6** sau khi host chết người chơi không thấy điều §7 hứa | **Nhận hướng của lead; kênh giao khác với phản biện** | Toast bị mọi lần đổi cảnh giết ngay: `TransitionFadeScreen.fadeOut` gọi `NotiView.hideImmediately()` (TFS:116-120; NV:144-149) — đúng như phản biện nói; hai kênh 2,5 s: `cmd 1` ở danh sách bàn / sảnh (TVC:445; LVC:2131-2143) và `[4]` có câu chữ ở cảnh bàn (TLFS:536-544 → TVC:98-104); nhịp thử lại 0,5–2,5 s rồi 10 s (GNRH:70-88, 116-131); truy vấn kiểm `wsToken` chạy trước khi nâng cấp socket (`RealtimeEndpoints.cs:161-226`). **Khác:** phản biện đề nghị giao câu chữ bằng `[4,true,0,0,0,text]` ngay sau `cmd 100` trên đường của slot — không nhận, vì chính P6-16 (đã kiểm, BFS:126-128) cho thấy khung đó tới khi client đã về danh sách bàn thì ném nó ra sảnh chính; v2 chỉ giao trên **đường sảnh** (`cmd 1`), dự phòng là `mgs` của lần bấm ô đầu. Và cửa 1012 đặt theo **cả đường của slot, ngay lúc mở** (không đọc DB), không theo từng người | §5.8 (thông báo; chuỗi bốn bước sau khi host chết); §5.9 (bảng trả lời trên đường của slot, cả khi màu kia trả lời thay slot chết); §5.5 (`ready_at`, `player_notice.shown_at`); §5.16; §7; V22; M3. **Mọi "client hiện X" trong các mục này là phép thử S7 / S8 cho tới khi chạy** |
| **P6-7** không ai được giao ghi sổ ghế | **Nhận** | Không có gì để kiểm trong mã (chưa có); là quyết định thiết kế | §5.8 (bảng "MỘT giao thức ghi": thêm — DB trước dưới chỗ giữ trước; bớt — bộ nhớ trước qua `RegistryWriter`; rác dọn theo ghế; ván được chờ gì / không bao giờ chờ gì); §5.2 (`Reserve` / `Confirm`); §5.6 (lần giữ kiểm dòng ghế); §5.13 (`106` không chờ DB); V35 |
| **P6-8** giá của nước máy đánh hộ chưa ai nói với chủ dự án | **Nhận** | `TimeoutMove` (`Round.cs:272-281`). **Số học của phản biện đúng:** ghế chưa đánh lá nào trả trung bình 31,4 lá (26 + 5,4 tiền phạt), 57,4 nếu bị đút 3♠, tối đa 100 (`Settlement.cs:89-103, 121-124`); thêm một con số phản biện không có: ghế được đi đầu (máy đánh một lá) trả ~17,3. Client **không có** dấu hiệu ghế vắng (tìm trong TLFS, `GameBaiPlayerView.ts`, `CardGameDefine.ts`: 0 kết quả; thanh luôn 20 s — TLFS:1256, 1266) ⇒ bỏ luật "5 s từ lượt vắng thứ hai" của bản nháp | §5.10 (giá bằng con số; không tín hiệu công khai; đồng hồ đủ 21 s); §5.5 (`turns`, `machine_turns`; dấu trong biên bản); V18; câu 2, câu 10; L2 |
| **P6-9** vài trừu tượng mang hình TLMN; mô tả game khác sai | **Nhận; một câu của phản biện không chính xác** | Client tự chia nhóm: mua chip vào = Poker / Liêng / Xì Tố (GI:36-38; `BUY_IN = 699`), Binh–Phỏm, TLMN–Sâm, Blackjack (GI:39-53); cả sáu lớp `Alone*` đều `extends BaseBettingGame` (BBG:79), lớp này từ `BaseFullScreenGameView` (BBG:30); `204` (DEF:1186), `698` (BBG:1951-1954), `START_BETTING` 607 / 708 / 754 / 800; Phỏm bốc bài có / không có lá (`AlonePhomMessageManager.ts:137-141`). Câu "There is no `Alone*` view family" **không chính xác** — họ đó tồn tại theo tên và theo lớp chung; điều đúng là nó không phải một chồng giao thức khác | §0; §5.1 (interface sửa bảy chỗ; bảng "nhóm game × dùng lại × phải thêm"; mô hình tiền nói thẳng là giữ-theo-ván); §5.5 (`opening` → `parameters` + `rules_version`); §11.1, §11.3; P6-R11 |
| **P6-10** nút tạm dừng không tồn tại; không ai kết thúc được bàn kẹt; triển khai đổi nhiều hơn một kịch bản | **Nhận** | Không có mã tạm dừng trên `main` và ba nhánh chưa gộp (`git grep`); `findings.md:76` "queued"; NHAT-KY:122, 346. `gamehost.sh` ghi "màu mới phục vụ" (dòng 182) **trước** khi dừng màu cũ (189), `flock` (93-94), `docker stop -t 90` (146); `verify-revision.sh:47-53` báo lỗi khi hai màu chạy; Caddy đóng mọi socket 5 phút sau khi nạp lại (`Caddyfile:79-104`); sao lưu và triển khai dùng hai khoá khác nhau (`backup.sh:46-47`, `deploy.sh:18-23`) | §2.3; §4.4 (trình tự đọc từ DB, nối lại được; lần triển khai thứ hai; `--retire-now`; mã cũ còn làm gì; Caddyfile; khoá sao lưu); §5.5 (`card_game`, `close_requested_at`); §5.10 (đồng hồ chủ bàn không chạy khi khung từ chối bắt đầu); §5.16 (cờ; **bảng sáu lệnh `worker tables-*`**); V28, V36, V37; L15 |
| **P6-11** sức chứa không cộng lại được | **Nhận** | Khoá tài khoản (cả `house_rake`) trước công việc của người gọi, giữ tới `COMMIT` (`PostgresLedger.cs:580-609`); sổ cái không qua cửa nào (`:538`); trần P1 đo trên giao dịch khác hình (KE-HOACH:499-500). **Con số 32 / 40 của phản biện đúng** (bản đầu của tôi đếm 33 — sai: ảnh ván và người kể của Tài Xỉu đọc qua làn nền của cửa, `TaiXiuRoundView.cs:96`; đi ngoài cửa chỉ có bước ván, giữ quyền lái `RoundDriver.cs:218, 559`, và gom cược) | §2.2, §2.4; §5.6 ("Dòng nóng"); §5.16 (nhịp tim trên kết nối riêng); §5.18 (cửa DB riêng 6 giấy phép; 164 / 180; **M1–M5 có ngưỡng viết trước**, M1 ở P6.2); P6-R3; T22 |
| **P6-12** tab sảnh bị kéo vào bàn | **Nhận** | LVC:2179-2197 chạy ở mọi `cmd 100` có `lr` tại cảnh sảnh; cảnh danh sách bàn bỏ qua `lr` (TVC:474-488) | §5.7; §5.9 ("Hai tab"); §5.12; V11, V34; L8; F35 |
| **P6-13** `252.m` không có giá trị cho ghế mất đúng tiền giữ | **Nhận** | Bút toán ròng 0 bị bỏ (`LedgerCommand.cs:69-74`); `AlreadyApplied` không chạy công việc (`PostgresLedger.cs:558-576`) | §5.5 (`balance_after`); §5.6; §5.7; §5.14; V10, V11; T18 |
| **P6-14** đối soát và biên bản còn thiếu | **Nhận; một điểm quyết khác** | — | §5.17 (`CardRoundHoldsEachSeat`, `CardRoundHasExactlyItsTransactions`, phiên bản luật); §5.5 (`rules_version`, `record_format`); §5.6 (giữ trước, xáo sau); §5.4 mục 6 (ván huỷ không để lại dấu vết bài); V27. **Khác:** không cam kết băm của bộ bài lúc giữ — bài được xáo *sau* khi giữ `COMMIT`, nên lúc giữ chưa có gì để cam kết |
| **P6-15** "rào" epoch là một lần đọc thường | **Nhận** | Giao dịch sổ cái là READ COMMITTED (`PostgresLedger.cs:539-541`). Câu "(d) game #1 cũng nói thế về rào của nó" không mở lại — không cần cho kết luận | §5.6 (bước 1 của giữ: `FOR SHARE` dòng bàn); §5.16 (bên rào đóng bàn trước, quét ván sau; `ready_at`); V8 |
| **P6-16** bẫy thời gian và thứ tự khung | **Nhận; một điểm nhận khác** | Khe đổi cảnh là 0,25 s trên cảnh đã nạp (TVC:375-383); trong bàn client bỏ qua câu trả lời JoinRoom (BFS:158-160); mọi `202` huỷ việc rời-sau-ván (TLFS:1474), mọi `[1,true]` xoá cờ (TLFS:508); `[4]` ở danh sách bàn ⇒ sảnh chính (GPM:709-719 → BFS:162-164 → BFS:126-128; TVC không ghi đè); `Ordered` đầy hàng thì đóng socket (`SocketSession.cs:293-338`). **Khác:** v2 **bỏ hẳn `reason 3`** và gửi một khung `[4]` làm khung cuối của lần gắn; loại hàng đã quyết: `253` / `254` / `5` là `Ordered` trong ngân sách, `102` / `106` bỏ được | §5.3; §5.9; §5.10 (pha kết quả); §5.11; §5.12; V17, V39; T13, T19; F33, F34, F38 |
| **P6-17** lạm dụng và bằng chứng | **Nhận phần lớn; hai điểm quyết** | `TransactionKind.Transfer` chỉ có một chỗ dùng trong `backend/src` (`HarnessTransfer.cs:72`); ip và thiết bị ở `identity.login` (`V003_identity.sql:123-126`), dòng đó bị dọn (`IdentityHousekeeping.cs:68-77`); tặng 10.000.000 lúc đăng ký (`IdentityOptions.cs:23`); client giấu chat ở bàn ẩn danh phía client (TLFS:562) | §5.5 (`login_ip`, `device_id`, `actor_kind`, `CHECK` id bàn); §5.8 (`Tables:MaxOpen`); §5.13; P6-R18; câu 9. **Quyết:** chat ở bàn ẩn danh — chấp nhận, không bỏ (ẩn danh là hình thức, đã chốt); bot — chừa `actor_kind` và `login_id` trống được, khoá ngoại tới `identity.player` giữ nguyên cho tới thiết kế P7 |
| **P6-18** phát biểu cũ hoặc không chính xác | **Nhận; sửa lại hai chỗ của chính phản biện** | Chữ ký `MaximumLoss(stake, players)` (`Settlement.cs:181`), `Settle` trả hoá đơn + tổng (`Settlement.cs:56-63`); dẫn dòng F24 (GPM:138-152 là mở lại sảnh, 315-327 là nối lại) và F28 (TLFS:646-648); vá "đăng xuất trong màn game" đã giao cho P6 (`VA-CLIENT.md:125-133`), `onLoggedOut(){}` (BFS:189-191); ba "quyết định" không có trong NHAT-KY:337-345 | Đầu tệp; §0; §2.2; §2.3; tiêu đề §5.5; §6 (vá 6.0); §9. Trạng thái nhánh: xem mục 3 dưới |

## 2. Các nghi vấn

| Nghi vấn | Kết luận | Ghi chú |
|---|---|---|
| Caddy `lb_policy first` khi tên container không phân giải | Giữ là phép thử S6, rủi ro P6-R5 | không kiểm được bằng đọc |
| Socket nửa-mở, "đang gắn" chậm tới 40 s | Nhận là rủi ro P6-R20 + luật ứng viên theo ping | đã kiểm 20 s + 20 s; nhịp ping 5 s đọc từ GNRH:79-80; con số do S2 |
| Nước đi cũ được áp khi lượt quay lại | Ghi nhận, P6-R21 | không đổi thiết kế |
| Thông báo bền bằng `cmd 7 {t:3}` | **Bác** | đã đọc: ở cảnh bàn nó hiện popup rồi rời bàn (TLFS:582-587), nhưng ở cảnh **sảnh** nút của popup đó **đăng xuất** người chơi (LVC:2145-2157) ⇒ không dùng (F37) |
| Đồng hồ kết ván không được đặt lại | Nhận | đã kiểm `initUI` không đặt lại `_state`, không dừng tween (TLFS:491-510, 993-1003) ⇒ luật cho `[4]` từ socket chưa gắn (§5.12) + S9 |
| Rào nhầm vì thread pool nghẽn | Nhận | `tables.heartbeat.lag`, kết nối riêng, M2, P6-R22 |
| Câu giờ để vượt trần nghỉ dần | Nhận là rủi ro P6-R17 | và sửa bảng §5.2: đây là thứ duy nhất người chơi gây được, gián tiếp |
| Khối lượng sổ cái | Ghi nhận ở §5.18 | việc của P7 |

## 3. Lời phản biện SAI hoặc không kiểm được

**Sai / cũ:**
1. "`-r2` đã gộp" — **sai**: `p5/review-fixes-r2` chưa gộp (7 commit trước `main`).
2. "main là `02cf588`" và "7 commit của `-harness` chưa gộp" — cũ. Lúc chốt: `main` = `1809d1c`; đã gộp `p5/chaos-tools`,
   `p5/review-fixes`, `p5/review-fixes-harness` (cả phần nối dài), `p5/review-fixes-narrator`, `p6/tlmn`; chưa gộp
   `p5/review-fixes-r2`, `p5/lobby-live-totals`, và nhánh mới `p5/perf-balance-reads`. (Câu của lead "narrator và phần nối dài
   harness chưa gộp" đúng lúc giao việc, hết đúng lúc 02:45.) Số dòng NHAT-KY trong bản phản biện lệch +122 (một mục mới ở đầu
   tệp): 219-221 → 341-343, 28-31 → 150-153, 126 → 122, 224 → 346.
3. "There is no `Alone*` view family" — không chính xác (P6-9 ở trên).
4. Hướng sửa của P6-6 "giao bằng `[4,true,0,0,0,text]` ngay sau `cmd 100`" mâu thuẫn với phát hiện P6-16 của chính bản đó.
5. Lát mỏng "`servers[]` có một phần tử mà endpoint là chính URL sảnh": không cần và làm hỏng luật "đường của slot" (đường của
   slot trùng đường sảnh thì không đóng 1012 theo đường được). `handle /ws/*` hiện có đã đưa `/ws/cardgame-s1` tới host duy nhất
   (`Caddyfile:90-104`) ⇒ lát mỏng dùng đường thật của slot, vẫn không đổi Caddyfile.
6. "Chỉ lỗi bàn là thứ người chơi với tới được" trong năm thứ kết thúc ván: sau khi sửa thì lỗi bàn **không** với tới được, còn
   trần nghỉ dần thì có, gián tiếp (chính nghi vấn "câu giờ" của bản đó). Bảng §5.2 có sáu dòng (thêm lệnh của người vận hành;
   "phanh đóng" thành "cách ly").
7. Dẫn dòng lệch một hai dòng: TLFS:608 → 609; TLFS:519-521 → 520-522.

**Không kiểm được bằng đọc — để là phép thử hoặc phép đo, không phải sự thật:**
- Toast ở cảnh bàn sống bao nhiêu giây trước khi bị lần đổi cảnh giết (phụ thuộc thời gian nạp bundle) → S7. *(Đã đo
  2026-10-10: trên màn hình 1,3–1,5 s, đọc được 0,40–0,98 s.)*
- "Socket của slot còn mở khoảng 1 s sau khi bắt đầu rời" → S8. *(Đã đo 2026-10-10: **1,5–2,6 s**, có lượt 4,3 s; bàn còn
  hiện nguyên 0,8–1,4 s đầu và lệnh bấm trong lúc đó vẫn được gửi — THIET-KE-P6 §5.9.)*
- "Container lên lại sau ~2 s; khôi phục 5–10 s" → M3.
- "Người thua có mặt thường trả một chữ số lần cược" → phân bố từ bộ sinh tải (P6.8); v2 không dùng con số này.
- Mọi dòng của bảng "khung so với game kế" ngoài tên lớp và mã lệnh (cửa sổ báo sâm và bàn 5 ghế của Sâm; "chủ ván trước" của
  Phỏm; Binh tự nộp bài trước hạn 1 s; nút chia của Poker; pha lật bài của Xì Tố) → trinh sát của từng game. Blackjack chỉ kiểm
  qua mã lệnh (`BET`, `BET_PAIR`, `INSURANCE`) và 33 lần chữ "dealer".
- "Game #1 cũng nói rào của nó là một lần đọc" (d) — không mở lại.

## 4. Thứ tự làm và các phép kiểm còn thiếu của phản biện

- **Thứ tự làm: nhận nguyên** (§9): P6.0 = mười phép thử S1–S10 + hợp đồng + ba mối nối đóng băng; rồi các luồng song song, một
  người viết đường tiền; **P6.L (lát mỏng)** ngay khi có phần (a) của kho, cổng, khung, TLMN — trước nghỉ dần / slot. Mã bước
  giữ như bản nháp, mỗi bước tách (a) phần lát mỏng / (b) phần còn lại; thêm P6.L. Bước "actor thật + kho thật trên PostgreSQL"
  mà phản biện thấy thiếu nằm trong P6.L. S4 đổi nội dung (gỡ ghế bằng khung `[4]`, không còn `reason 3`); S9 thành phép thử xác
  nhận vì sao không dùng `reason 3`.
- **Phép kiểm thiếu → dòng của §8:** fuzz toàn phần → V31; bất-can-thiệp + các ca đăng xuất / đá / gắn lại → V1; diễn tập sập
  bằng client thật → V22; `kill` dưới tải có thời gian → M3; tải hỗn hợp cùng tài khoản → M4; khoản kẹt và ván không huỷ được →
  V32; đột biến đối soát → V27; sổ ghế dưới lỗi → V35; xen kẽ rào → V8; diễn tập triển khai → V37; client thật bàn 4 ghế → V38;
  thanh đồng hồ so với máy đánh → V39; cuối lượt chạy dài → V25; các đột biến lẻ được gắn vào đúng dòng (V1, V17, V20, V22, V32,
  V33, V35).

## 5. Danh sách quyết định G1–G34 của bản nháp đi đâu

| Bản nháp | v2 |
|---|---|
| G1–G14 | câu 4 (một gói; bảng giữ ở §12) |
| G15, G17 | câu 3 (trần 10 phút là số lead đặt, báo trong câu 3 và L3) |
| G21 | câu 5 · G22, G23, G24, G25 → câu 6 (luật "5 s cho ghế vắng" của G24 bị bỏ — P6-8) |
| G31 | câu 7 (đề xuất đổi từ "giữ nguyên" sang **vá câu chữ**) · G34 → câu 8 · G33 → câu 10 |
| mới | câu 1 (tiền chặt), câu 2 (giá của vắng mặt), câu 9 (chuyển xu bằng cách cố ý thua) |
| G16, G18, G19, G20, G26, G27, G28, G29, G32 | lead quyết, báo: L3–L11 (G27 viết lại theo P6-12) |
| G30 | phụ lục câu chữ ở §12 (thêm t, u, v, w, x) |

## 6. Còn CHƯA quyết trong v2 — ai quyết

| Điều | Ai quyết | Bằng gì |
|---|---|---|
| Mười câu của `cau-hoi-chu-du-an.md` | **chủ dự án** | — |
| Đóng 1012 (đã chọn) hay giữ `LogIn` chờ, khi slot chưa quét xong; 1012 sau nâng cấp hay 503 trước nâng cấp | lead | phép thử S7 |
| Luật "còn sống" để được chia (có khung tới trong N giây) và N | lead | S2 |
| Độ dài quãng im lặng sau ảnh chụp; lề của lượt đầu sau `250` | lead | S2 |
| Có thêm loại tài khoản "phế chờ gom" không; số giấy phép của cửa DB của bàn (đề xuất 6) | lead, theo đề xuất của người viết đường tiền | phép đo M1, M5 — **trước** khi migration P6.2 gộp |
| Số của migration (`V0xx`) | lúc cắt nhánh P6.2 | — |
| Hình dạng bot ở `card_round_seat` | thiết kế P7 | — |
| Trao quyền lái Tài Xỉu ngay lúc đổi slot (rút 11 phút mã cũ còn chạy) | lead, sau P6 | — |
| Lối lạm dụng "câu giờ vượt trần nghỉ dần" (P6-R17) có cần chặn trước khi xu có giá trị | lead / chủ dự án, sau P6 | — |
| Mọi câu "client hiện X" mang nhãn [PHÉP THỬ Sn] trong v2 (S1–S10) | phép thử Sn của P6.0 | trượt thì đi lối lùi ghi ở §9 |

## 7. Độ dài

Bản nháp 1.519 dòng (193 KB); v2 1.840 dòng (266 KB). **Đã cắt** (lập luận cho phương án nay đã chọn): bảng ba phương án của §4.3 còn kết luận;
bảng bốn mô hình ký quỹ của §5.6 còn một câu; §3.1 còn nửa (bỏ cột "có chạy không"); bảng chín kịch bản của §3.3 thành một đoạn;
§5.15 thành một đoạn; 20 mục G15–G34 có phương án A/B/C thành 10 câu + một bảng "đã quyết"; bốn dòng rủi ro đã thành quyết định.
**Đã thêm** (mỗi thứ do một phát hiện hoặc một yêu cầu của lead đòi): mười sự thật client mới (F31–F40); hai interface đầy đủ và
bảng nhóm game; bảng sáu thứ kết thúc ván; lược đồ thêm 1 bảng và khoảng 12 cột; đoạn tiền chặt và cách ly; chuỗi "người chơi đọc được
gì"; giao thức sổ ghế; bảng trả lời trên đường của slot; trình tự triển khai nối lại được; sáu lệnh vận hành; năm phép đo; chín
dòng kiểm mới; mười phép thử và lát mỏng trong lộ trình. Không có mục nào của bản nháp được giữ lại khi đã sai.
