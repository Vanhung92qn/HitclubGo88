# M1 — hình dạng quyết toán của bàn bài và dòng `house_rake`: ngưỡng, cách đo, luật quyết định

Bước P6.2a (kho và tiền). Thiết kế: `docs/THIET-KE-P6.md` §5.6 "Dòng nóng", §5.18 (bảng năm phép đo, dòng M1), rủi ro P6-R3.

**Phần 1 của tệp này (mục 1–4) được viết và commit TRƯỚC khi có con số nào** — trước cả khi `CardTableStore` tồn tại. Commit
của nó đứng trước commit của kho và của bộ đo trong lịch sử nhánh `p6/store`: đó là bằng chứng về thứ tự. Phần 2 (mục 5 trở đi)
là kết quả, thêm sau, không sửa phần 1 (nếu phải sửa một ngưỡng thì ghi rõ sửa gì, vì sao, ở mục 5).

---

## 1. Câu hỏi M1 phải trả lời

Mỗi quyết toán của một ván bài khoá dòng `house_rake` (một dòng duy nhất, id cao nhất, khoá sau cùng) từ lúc sổ cái khoá tài
khoản cho tới `COMMIT`, và trong suốt lúc đó nó **đã giữ** khoá ví chính của các ghế. Hai điều có thể hỏng:

1. các quyết toán xếp hàng sau nhau ở dòng đó ⇒ độ trễ quyết toán tăng theo tải;
2. một lô cược Tài Xỉu có người đang ngồi bàn phải chờ ví chính của người đó ⇒ game #1 chậm theo bàn bài.

Lối thoát đã nghĩ sẵn: phế ghi vào các tài khoản **"phế chờ gom"** chia ngăn (một loại tài khoản mới, nhiều dòng), `worker` gom
về `house_rake` mỗi phút. Nó đụng dữ liệu tham chiếu của sổ cái, nên phải quyết **trước khi migration V013 chốt**.

**Quyết định cần ra:** V013 có thêm loại tài khoản "phế chờ gom" hay không.

## 2. Đo cái gì, ở đâu

- **Đúng mã thật:** `CardTableStore.SettleAsync` — giao dịch sổ cái `settle` với câu lệnh của kho bên trong (đổi trạng thái
  ván + ghi `collected`/`rake`/biên bản + ghi các dòng ghế), rồi lần đọc lại các dòng ghế sau `COMMIT`. Không mô phỏng.
- **Nơi đo:** PostgreSQL 18.6 cục bộ của máy viết code (Windows Server 2019, `fsync = on`, `synchronous_commit = on`,
  `shared_buffers = 128MB`), vai trò runtime `platform_app`. **Không phải cấu hình production**, và máy đang dùng chung với ba
  agent khác (build, test chạy song song) ⇒ số tuyệt đối ở đây là **sàn nhiễu**, không phải số của production. Vì vậy mỗi
  lượt có **đối chứng** (dưới) để tách "dòng `house_rake`" khỏi "máy / đĩa".
- **Hình dạng tải:** bàn 2 ghế (hình dạng đỉnh của thiết kế: 5.000 bàn 2 ghế), mức cược 1.000, giữ 100.000 mỗi ghế, phế 2 %.
  Mỗi bàn lặp: **giữ** (không đo, nhưng chạy thật, cùng lúc — nó là một nửa số giao dịch sổ cái của tải thật) → **quyết toán**
  (đo). Biên bản ván ~200 byte.
- **Vòng mở:** các quyết toán được **xếp lịch** đều theo tốc độ đích (100 / 200 / 400 mỗi giây). Độ trễ của một quyết toán
  tính **từ thời điểm theo lịch** tới khi lời gọi trả `Applied` — nên thời gian xếp hàng không bị giấu (không "bỏ sót có phối
  hợp").
- **Cửa DB của bàn:** mọi lời gọi tiền (giữ lẫn quyết toán) đi qua **một cửa 6 giấy phép**, đúng con số thiết kế dành cho một
  host (§5.18). Một lượt phụ với cửa 24 chỉ để biết cửa hay dòng nóng là thứ giới hạn — không dùng để quyết.
- **Thời lượng:** mỗi điểm đo 20 s sau 3 s làm nóng; mỗi điểm chạy **ba lần**; con số dùng để quyết là **trung vị của ba
  p99**.
- **Đối chứng (control):** đúng tải đó, cùng câu lệnh, cùng số ghế, cùng cửa — nhưng mọi ván có **phế bằng 0**, nên dòng
  `house_rake` không bao giờ bị khoá (kho chỉ khoá nó khi có phế phải ghi). Đối chứng là **mức tốt nhất mà "phế chờ gom" có
  thể mua được**: chia ngăn không thể nhanh hơn "không chạm dòng dùng chung nào".
- **Lượt hai — Tài Xỉu cùng tài khoản:** một bộ ghi lô đúng kiểu `BetWriter` (mỗi lúc một lô, lô kế đi ngay khi lô trước
  xong), mỗi lô 32 cược của **những người đang ngồi các bàn nói trên**, qua đúng `TaiXiuRoundStore.PostBetBatchAsync`, vào một
  ván Tài Xỉu đang mở. Đo độ trễ của lô ở ba điều kiện: (i) không có bàn nào chạy; (ii) bàn chạy 200 quyết toán/s có phế;
  (iii) bàn chạy 200 quyết toán/s đối chứng (phế 0).
- **Phần chờ khoá:** lấy mẫu `pg_stat_activity` 50 ms một lần (`WaitEventSampler` của bộ đo P1): tỉ lệ mẫu backend đang chờ
  `Lock:*` so với `IO:*`/`LWLock:WALWrite`/CPU. Ghi vào bảng kết quả; không phải ngưỡng.

## 3. Một lượt đo chỉ có giá trị khi

Thiếu một điều dưới đây thì lượt đó **không được dùng** (ghi là hỏng, chạy lại):

- mọi lời gọi quyết toán trả `Applied` (0 lời gọi `Invalid` / `Conflict` / `Refused`; `Unknown` / `Unavailable` được gửi lại
  cùng khoá và tính vào độ trễ);
- số ván `settled` **đếm trong DB** sau lượt chạy = số quyết toán phía bộ đo ghi nhận; tổng số dư trước = tổng sau; mọi ví
  bàn về 0 sau khi các ván dở được quyết toán nốt;
- **lịch không bị đói:** số lần "tới giờ theo lịch mà không bàn nào đã giữ xong tiền" ≤ 1 % số quyết toán của lượt (nếu
  không, thứ được đo là tốc độ giữ, không phải quyết toán);
- tốc độ đạt được ≥ 95 % tốc độ đích — nếu thấp hơn thì điểm đó là **quá tải**, ghi nguyên như vậy (độ trễ của nó là độ trễ
  của một hàng đang dài ra, không phải một phân phối ổn định).

## 4. Ngưỡng và luật quyết định (viết trước khi đo)

Ngưỡng của thiết kế, giữ nguyên chữ: **ở 200 quyết toán/s (gấp đôi đỉnh dự tính), cửa 6:**

- **N1** — quyết toán p99 ≤ **100 ms**;
- **N2** — lô cược Tài Xỉu của người đang ngồi bàn không chậm quá **20 %** so với khi không có bàn: p50 **và** p99 của (ii)
  ≤ 1,2 × của (i).

100/s và 400/s được ghi lại để biết hình dạng đường cong và điểm gãy; chúng không quyết định.

**Luật quyết định:**

| Kết quả ở 200/s | Quyết định |
|---|---|
| N1 đạt **và** N2 đạt | **Không thêm** loại tài khoản. |
| N1 trượt, và đối chứng **đạt** N1 (p99 đối chứng ≤ 100 ms) | Dòng `house_rake` là thứ làm trượt ⇒ **THÊM** "phế chờ gom" trong V013. |
| N1 trượt, đối chứng **cũng trượt** | Máy này không nói được bằng số tuyệt đối. Quy trách nhiệm bằng tỉ lệ: p99 có phế > **1,5 ×** p99 đối chứng ⇒ **THÊM**; ngược lại ⇒ **không thêm**, và ghi rõ thứ giới hạn ở đây (cửa, đĩa, `COMMIT`) cùng việc N1 phải được đo lại trên staging ở P6.8 (V25 đã đòi "giữ và quyết toán p99 < 100 ms"). |
| N2 trượt, và (iii) đối chứng **đạt** N2 | Hàng chờ ở `house_rake` là thứ truyền độ trễ sang Tài Xỉu ⇒ **THÊM**. |
| N2 trượt, (iii) **cũng trượt** | Cái giá nằm ở chính khoá ví chính của mô hình giữ-theo-ván, chia ngăn phế không chữa được ⇒ **không thêm**; báo người dẫn như một con số cho M4 (P6-R3), kèm mức chậm đo được. |

Nếu quyết định là **THÊM**: V013 thêm loại tài khoản `house_rake_pending` (không đơn nhất, không được âm, chủ = số ngăn), 16
ngăn mở sẵn trong migration; quyết toán ghi phế vào ngăn `round_id mod 16`; việc gom về `house_rake` và phép đối soát
`CardRoundRakeIsBooked` đọc cả hai loại là việc của P6.2b. Nếu là **không thêm**: sổ cái chỉ nhận đúng hai dòng dữ liệu tham
chiếu (`table_hold`, tham chiếu `TableRound`), như §5.5 đã viết.

Hai điều M1 **không** trả lời (ghi để không ai đọc nhầm): sức chứa ở cấu hình production (đó là V25 / P6.8), và con số 6 của
cửa có đủ cho cả sổ ghế lẫn nối lại hay không (M5).

---

# Phần 2 — kết quả (thêm sau; phần 1 không bị sửa)

Đo ngày 2026-10-10, 22:10–23:35 (giờ máy), bằng `CardSettlementBenchmarkTests` (`CARD_BENCH=1`), nhánh `p6/store`. Số
liệu thô, nguyên văn bộ đo in ra, **mọi lượt đã chạy, không lượt nào bị bỏ**:

| Tệp | Là gì |
|---|---|
| `m1-so-lieu-0-chay-thu.md` | lượt **chạy thử bộ đo** (100 bàn, cửa sổ 3 s — không đúng phương pháp); lần duy nhất máy còn rảnh |
| `m1-so-lieu-1-mot-dong.md` | lượt đủ thứ nhất — phế ghi vào **một dòng** `house_rake` (kho đúng như thiết kế §5.5 viết) |
| `m1-so-lieu-2-muoi-sau-ngan.md` | lượt đủ thứ hai — phế ghi vào **mười sáu ngăn** (100 và 200/s; bỏ 400/s) |
| `m1-so-lieu-3-xem-lai.md` | ba lần xem lại một điểm sau khi có mười sáu ngăn (100/s cửa 6, 100/s cửa 24, 200/s cửa 6) |

## 5. Ba điều phải nói trước khi đọc số

**5.1 — Máy bão hoà trong suốt hai lượt đủ.** Ba agent khác chạy bộ test của họ cùng lúc trên máy này: tải CPU trung bình
80–97 % (`Win32_Processor.LoadPercentage`, 12 bộ xử lý). Dấu vết của nó nằm ngay trong bảng: một lần **giữ** — không chạm
dòng dùng chung nào — mất 9–10 ms ở lượt chạy thử (máy còn rảnh) và 15–47 ms ở lượt đủ; và 13–47 % mẫu backend bận của
**đối chứng** đứng ở "chờ client giữa giao dịch" — PostgreSQL chờ tiến trình .NET được cấp CPU để gửi câu lệnh kế. Mọi con
số tuyệt đối của lượt đủ là số của một máy đang nghẹt, đúng như mục 2 đã báo trước; nhưng mức nghẹt **nặng hơn** mức tôi lường
khi viết luật quyết định (điều 5.3).

**5.2 — Một sửa đổi ở bộ đo sau lượt chạy thử, trước lượt đủ** (không đụng ngưỡng N1 / N2 hay bảng quyết định). Mục 3 viết
hai điều kiện chồng lên nhau: "lịch đói quá 1 % ⇒ lượt hỏng, chạy lại" và "dưới 95 % tốc độ đích ⇒ quá tải, ghi nguyên". Lượt
chạy thử cho thấy một điểm **quá tải** thì lịch **tất yếu** đói — mọi bàn đứng trong hàng quyết toán, không bàn nào quay lại
kịp — nên áp điều thứ nhất theo đúng chữ sẽ gạch bỏ chính những lượt mà điều thứ hai bảo phải ghi lại. Bộ đo vì vậy chỉ coi
"lịch đói" là hỏng khi điểm đó **giữ được tốc độ**; điểm quá tải được ghi là quá tải, kèm số lần đói (cột `starved`).

**5.3 — Luật quyết định của mục 4 có một chỗ hở mà lượt đo làm lộ ra.** Dòng thứ ba của bảng ("N1 trượt, đối chứng cũng
trượt ⇒ so p99") so hai con số p99 của hai điểm **đều quá tải**. p99 của một điểm quá tải không phải một phân phối: nó là độ
dài của hàng chờ lúc lượt đo dừng — tỉ lệ với (tốc độ đích − tốc độ đạt) × thời lượng. Tôi đã viết đúng câu đó ở mục 3 và vẫn
để dòng thứ ba dựa lên nó. Mục 7 áp luật **đúng từng chữ** và ghi kết quả ấy ra; mục 8 nói vì sao tôi không đề xuất theo kết
quả ấy, và quyết định là của ai.

## 6. Số đo — phế ghi vào MỘT dòng `house_rake`

### 6.1 Lượt một: quyết toán (400 bàn 2 ghế, cửa 6, 20 s sau 3 s, ba lượt mỗi điểm)

"Chờ khoá dòng" = phần mẫu backend bận đang đứng ở `Lock:tuple` + `Lock:transactionid`.

| Điểm | Có phế: tốc độ đạt (ba lượt) | Có phế: trung vị p99 | Có phế: chờ khoá dòng | Đối chứng: tốc độ đạt | Đối chứng: trung vị p99 | Đối chứng: chờ khoá dòng |
|---|---|---:|---|---|---:|---|
| 100/s | 84,6 · 84,2 · 44,3 — **quá tải cả ba** | 6.130 ms | 52 % · 48 % · 51 % | 97,9 · 100,1 · 100,0 — giữ được cả ba | **38 ms** | không có trong bốn mục đứng đầu |
| 200/s | 118,2 · 113,7 · 97,4 — quá tải cả ba | 17.709 ms | 40 % · 37 % · 35 % | 93,3 · 188,6 · 122,6 — **quá tải cả ba** | 13.198 ms | không có |
| 400/s | 48,9 · 65,6 · 86,1 — quá tải | 90.337 ms | 42 % · 34 % · 29 % | 65,5 · 130,0 · 108,7 — quá tải | 55.391 ms | không có |
| 200/s, **cửa 24** (một lượt, không dùng để quyết) | 112,5 — quá tải | 18.104 ms | **78 %** | **192,3 — giữ được** (đói 16 / 4.000) | 1.093 ms | không có |

Ở mọi lượt: 0 lời gọi `Invalid` / `Conflict` / `Refused`, 0 lần gửi lại; số ván `settled` trong DB = số bộ đo ghi nhận; tổng
số dư trước = sau; phế vào `house_rake` đúng 140 × số ván (0 ở đối chứng); mọi ví bàn về 0.

Đọc bảng:

- **Ở 100/s — đúng đỉnh dự tính của thiết kế — dòng `house_rake` không theo kịp, còn đúng tải đó không chạm dòng dùng chung
  thì theo kịp thoải mái** (trung vị p99 38 ms), trên cùng một máy, xen kẽ từng lượt. Một nửa số mẫu backend bận của bên có
  phế đang đứng chờ **một** dòng.
- **Ở 200/s, cửa 6, máy này lúc này không chở nổi cả hai**: đối chứng cũng quá tải, vì một vòng "giữ + quyết toán" mất
  ~12–23 ms + ~20–30 ms trên máy nghẹt, và 6 giấy phép ÷ ~45 ms ≈ 130 vòng/s. Thứ giới hạn đối chứng ở đây là **cửa và CPU**,
  không phải khoá.
- **Mở cửa ra 24 thì hai bên tách hẳn**: đối chứng giữ được 192/s; bên có phế vẫn kẹt ở 112/s — bằng đúng mức của cửa 6 —
  với 78 % mẫu đứng chờ khoá dòng. Thêm giấy phép không mua được gì cho bên có phế: trần của nó là **một dòng**, ≈ 1 ÷ (thời
  gian giữ khoá dòng đó, từ lúc khoá tới `COMMIT`).
- Lượt chạy thử lúc máy còn rảnh (không đúng phương pháp; ghi lại vì là lần duy nhất máy rảnh): 100/s cả hai đều ổn (p99
  11 ms và 22 ms); 200/s bên có phế **quá tải ở 162/s**, đối chứng giữ 200/s với p99 101 ms. Tức là cả khi máy rảnh, trần
  của một dòng ở máy này là ~160 quyết toán/s — dưới con số 200 của ngưỡng.

### 6.2 Lượt hai: lô cược Tài Xỉu của người đang ngồi bàn (32 cược mỗi lô, một lô mỗi lúc)

| Điều kiện | p50 (ba lượt) | p99 (ba lượt) | Trung vị p50 / p99 | So với (i) |
|---|---|---|---|---|
| (i) không có bàn | 22,1 · 22,6 · 20,8 | 90,6 · 104,5 · 38,0 | 22,1 / 90,6 ms | — |
| (ii) bàn 200/s, có phế | 27,6 · 28,0 · 24,7 | 144,9 · 152,3 · 141,9 | 27,6 / 144,9 ms | p50 ×1,25 · p99 ×1,60 |
| (iii) bàn 200/s, đối chứng | 30,0 · 28,9 · 24,8 | 190,5 · 180,4 · 158,3 | 28,9 / 180,4 ms | p50 ×1,31 · p99 ×1,99 |

Mọi lô nhận đủ 32 cược; ký quỹ của ván tăng đúng số cược × 1.000. Các bàn chạy bên cạnh đều quá tải ở 200/s (như 6.1).
**Lô cược chậm lên 25–30 % ở p50 khi có bàn — có phế hay không cũng vậy.** Dòng `house_rake` không phải thứ truyền độ trễ
sang Tài Xỉu; thứ làm chậm là chính các khoá ví chính của mô hình giữ-theo-ván (và CPU của máy): một lô 32 cược khoá ví chính
của 32 người đang ngồi bàn, lần giữ hay quyết toán của bàn họ ngồi phải chờ lô — và ngược lại.

## 7. Áp luật quyết định của mục 4, đúng từng chữ

- **N1** ở 200/s, cửa 6: trung vị p99 có phế **17.709 ms** ⇒ trượt. Đối chứng **13.198 ms** ⇒ cũng trượt. Dòng thứ ba: tỉ lệ
  17.709 ÷ 13.198 = **1,34 < 1,5** ⇒ **"không thêm"**, kèm việc phải ghi: thứ giới hạn ở đây là cửa 6 giấy phép và CPU của
  máy, và N1 phải được đo lại trên staging ở P6.8.
- **N2**: (ii) p50 27,6 > 1,2 × 22,1 = 26,5 và p99 144,9 > 1,2 × 90,6 = 108,7 ⇒ trượt. (iii) cũng trượt ⇒ dòng thứ năm:
  **"không thêm"**; báo người dẫn như một con số cho M4 (P6-R3).

**Kết quả của luật, đúng chữ: KHÔNG thêm loại tài khoản.** (Bộ đo tự in dòng này; nó nằm cuối `m1-so-lieu-1-mot-dong.md`.)

## 8. Vì sao tôi vẫn đề xuất THÊM — và ai quyết

Tôi viết luật trước khi đo chính để không tự thuyết phục mình sau khi thấy số. Vì vậy điều dưới đây **không** được đọc như
"luật cho ra THÊM": luật cho ra "không thêm". Đây là một **đề xuất đi ngược kết quả đúng-chữ của luật**, kèm lý do, để người
có quyền quyết định cân. Bốn lý do, theo thứ tự nặng dần:

1. **Sáu lượt mà dòng thứ ba đem ra so đều không phải phép đo trạng thái ổn định.** Ở cả sáu, lịch đói từ 1.000 tới 3.980 lần
   trên 4.000 — điều kiện đầu của mục 3, theo đúng chữ lúc viết, bảo những lượt ấy "không được dùng". Tôi nới điều đó ở bộ đo
   (5.2) để điểm quá tải được **ghi lại**; hệ quả là dòng thứ ba đang chia độ dài của hai hàng chờ cho nhau. Lượt 2 của đối
   chứng (188,6/s) cho p99 1,4 s, lượt 1 (93,3/s) cho 19,6 s: con số bị chia đổi gần mười bốn lần giữa hai lượt cùng một cấu hình.
2. **Ở những điểm mà phép so có nghĩa — đối chứng giữ được tốc độ — hai bên tách hẳn, và tách vì khoá dòng**: 100/s cửa 6 (ba
   trên ba), 200/s cửa 24, và lượt chạy thử lúc máy rảnh. Nếu một dòng không chở nổi 100/s trên máy này lúc này thì nó không
   chở nổi 200/s — N1 trượt là chắc chắn; và ở 100/s, nơi máy **chở được** tải đó khi không có dòng dùng chung, thứ làm trượt
   chính là dòng ấy. Đó là điều dòng thứ hai của bảng muốn hỏi ("đối chứng đạt ⇒ dòng `house_rake` là thứ làm trượt ⇒
   THÊM"), trả lời ở một tải **nhẹ hơn** tải của ngưỡng.
3. **Luật của chính thiết kế** (§5.18, dòng M1) đơn giản hơn luật tôi tự viết: "trượt ⇒ thêm … trong cùng migration P6.2;
   đạt ⇒ không thêm". N1 trượt ở mọi lượt, máy rảnh hay nghẹt. Phần "đối chứng" là thứ tôi thêm vào để khỏi thêm một loại tài
   khoản khi chia ngăn không giúp được gì — và mục 9 cho thấy nó giúp.
4. **Hai cái giá không cân nhau.** Thêm bây giờ: một dòng dữ liệu tham chiếu, mười sáu dòng tài khoản, một bút toán đổi chỗ,
   và hai việc cho P6.2b (gom, đối soát). Thêm sau khi đã có ván thật: một migration lên sổ đang chạy, đổi nơi ghi phế giữa
   chừng, đối soát phải đọc hai thời kỳ. Còn không thêm: một trần cứng ~85–160 quyết toán/s (máy này; P1 đo ~200/s trên VPS
   với một giao dịch **nhẹ hơn**) nằm ngay trong khoảng 1–2 lần đỉnh dự tính, và khi chạm trần thì hệ không chậm dần mà
   **dồn hàng**: mỗi quyết toán đứng chờ dòng đó đang giữ khoá ví chính của các ghế (cược Tài Xỉu và lần giữ kế của họ chờ
   theo) và giữ một giấy phép của cửa.

**Đề xuất: THÊM** loại tài khoản "phế chờ gom".

**Ai quyết:** bảng quyết định của thiết kế (`docs/THIET-KE-P6.md`, cuối tệp) ghi việc này là của **người dẫn**, theo đề xuất
của người viết đường tiền. Vì thế phần thêm nằm trong **đúng một commit** của nhánh `p6/store` — `7322775` "a card round's
rake is booked on one of sixteen pending accounts…" — tách khỏi mọi thứ khác: giữ nó là THÊM; `git revert 7322775` là kho ghi
phế vào `house_rake` như §5.5 viết (bộ test của kho — tám lớp `CardTable*` — xanh ở cả hai trạng thái: 132 test ở commit ngay trước, 133 ở commit đó).

## 9. Sau khi thêm mười sáu ngăn — đo lại, cùng bộ đo, cùng máy (vẫn nghẹt)

Phế của một ván ghi vào tài khoản `house_rake_pending` mà mã ván chỉ ra (mã ván mod 16); `house_rake` không bị chạm.

| Điểm (cửa 6 trừ khi ghi khác) | Có phế, mười sáu ngăn: tốc độ đạt | Trung vị p50 / p99 | Chờ khoá dòng | Đối chứng: tốc độ đạt | Trung vị p50 / p99 |
|---|---|---|---|---|---|
| 100/s (lượt đủ, ba lượt) | 99,9 · 101,7 · 101,9 — **giữ được cả ba** (trước: quá tải cả ba) | 13,7 / 787 ms | không có trong bốn mục đứng đầu (trước: ~50 %) | 99,3 · 100,0 · 100,0 | 10,9 / 21,5 ms |
| 100/s (xem lại, năm cặp) | 100,0–100,1 cả năm | 12,2 / **50 ms** | không có trong sáu mục đứng đầu | 100,1 · 100,0 · 100,0 · 100,0 · 97,7 | 11,8 / 368 ms |
| 200/s (lượt đủ, ba lượt) | 170,1 · 141,9 · 72,7 — quá tải | 4.051 / 9.793 ms | không có | 193,6 · 150,9 · 144,3 — quá tải hai trên ba | 3.052 / 9.008 ms |
| 200/s (xem lại, ba cặp, máy bớt tải) | 136,6 · 181,0 · 163,0 — quá tải | — | không có | 107,5 · 179,7 · 172,8 — quá tải | — |
| 200/s, **cửa 24** (một lượt) | **200,0 — giữ được** (trước: 112,5, 78 % chờ khoá) | 21,5 / **55,6 ms** | không có | 200,1 | 25,9 / 107,0 ms |

| Lô cược Tài Xỉu | Trung vị p50 / p99 | So với (i) |
|---|---|---|
| (i) không có bàn | 21,5 / 31,0 ms | — |
| (ii) bàn 200/s, có phế (mười sáu ngăn) | 26,6 / 92,2 ms | p50 ×1,24 |
| (iii) bàn 200/s, đối chứng | 29,2 / 112,7 ms | p50 ×1,36 |

Đọc bảng:

- **Có mười sáu ngăn, bên có phế hành xử như đối chứng**: giữ được 100/s, giữ được 200/s khi cửa đủ rộng, không còn mẫu nào
  đáng kể đứng chờ khoá dòng; ở 200/s cửa 6 cả hai cùng quá tải ở cùng một mức (tỉ lệ p99 1,09) — thứ giới hạn là cửa và CPU.
- **Cái đuôi ở 100/s không phải của ngăn.** Lượt đủ cho p99 0,7–1,0 s ở cả ba lượt có phế, nên tôi xem lại điểm đó năm cặp
  lượt: một đợt đứng ~0,8 s (máy nghẹt: mọi lời gọi cùng chậm lại) rơi vào 1 trên 5 lượt có phế và 3 trên 5 lượt đối chứng.
  Gộp cả hai lần: 4 trên 8 lượt có phế và 4 trên 8 lượt đối chứng. Nó là nhiễu của máy, chia đều cho hai bên.
- **N1 theo con số tuyệt đối vẫn chưa được đo**: ở 200/s cửa 6, máy này hôm nay không giữ được tốc độ cho cả hai bên (một vòng
  giữ + quyết toán ~32–45 ms ⇒ 6 giấy phép chở ~130–190 vòng/s). Con số có nghĩa duy nhất ở 200/s là của cửa 24: p99 56 ms có
  phế, 107 ms đối chứng. **N1 phải đo lại ở P6.8 trên staging** (V25 đã đòi "giữ và quyết toán p99 < 100 ms").
- **N2 vẫn trượt, và không phải vì phế**: lô cược của người đang ngồi bàn chậm ~25–35 % ở p50 khi các bàn chạy 200/s, có phế
  hay không. Đây là giá của các khoá ví chính trong mô hình giữ-theo-ván, đo ở trường hợp xấu nhất có thể dựng (**mọi** người
  cược đều đang ngồi bàn, bàn đang quá tải, máy nghẹt) — con số cho M4 / P6-R3, không phải thứ chia ngăn chữa.

## 10. M1 để lại gì

- **Cho người dẫn:** quyết định ở mục 8 (giữ hay `revert` commit `7322775`).
- **Cho P6.2b** (nếu giữ): lệnh gom mười sáu ngăn về `house_rake` (một giao dịch sổ cái của `worker`, khoá mười sáu ngăn rồi
  `house_rake` — theo thứ tự id tăng, cùng thứ tự với mọi quyết toán: không vòng khoá); phép đối soát `CardRoundRakeIsBooked`
  đọc bút toán trên loại 32 của đúng giao dịch quyết toán của ván; mọi chỗ đọc "nhà đã thu bao nhiêu" cộng loại 30 và loại 32.
- **Cho P6.8 (V25):** đo N1 trên staging, cấu hình production. Ở đây chỉ biết: khi không còn dòng dùng chung, thứ chặn 200
  vòng/s là **cửa 6 giấy phép × thời gian một vòng giữ + quyết toán** — cửa 6 chở 200 vòng/s chỉ khi một vòng ≤ 30 ms. Đó cũng
  là một con số cho **M5** (số giấy phép của cửa).
- **Cho M4 (P6-R3):** mục 6.2 và bảng thứ hai của mục 9.
- **Về phương pháp, cho lần đo sau:** (a) luật quyết định không được so p99 của hai điểm quá tải — so **tốc độ đạt được**, hoặc
  chỉ so ở tốc độ mà đối chứng giữ được; (b) một máy dùng chung không đo được ngưỡng tuyệt đối, kể cả với đối chứng: đối chứng
  tách được "dòng nóng" khỏi "máy", nhưng không biến máy nghẹt thành máy rảnh.
