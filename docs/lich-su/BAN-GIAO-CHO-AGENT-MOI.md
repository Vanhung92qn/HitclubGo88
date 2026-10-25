# BÀN GIAO: dựng backend mới cho hệ thống game (xây lại từ đầu)

> 🔴 **[LỊCH SỬ — tài liệu KHỞI NGUỒN dự án, viết lúc chưa đọc kỹ client. KHÔNG dùng làm chuẩn kiến trúc.]**
> Ba điểm công nghệ trong bảng dưới **ĐÃ SAI** so với hệ đang chạy (đã kiểm mã nguồn 2026-10-25):
> - Real-time **KHÔNG dùng SignalR** → **WebSocket thô + phong bì mảng "Simms"** (`grep SignalR` backend = 0).
> - **MessagePack là codec MẶC ĐỊNH** của client (có từ P4) — không phải "JSON trước, MessagePack sau".
> - **KHÔNG dùng Redis** (`grep Redis` backend = 0) — chọn "DB là sự thật + khoá dòng PostgreSQL".
>
> Chuẩn kiến trúc hiện hành: **`CLAUDE.md §8`** + `docs/KE-HOACH-NEN-TANG.md §1–§2`. Lộ trình P0→P6 ở đây đã
> hoàn tất (nay đã tới P7/P8, 5+ game chạy). Giữ tệp này làm bối cảnh lịch sử, không làm điểm vào cho agent mới.

## Việc của bạn

Dựng **backend hoàn toàn mới** cho một client Cocos Creator 3.6.3 đã có sẵn.
Hệ cũ đã bị khai tử — **không port, không migrate, không mang kiến trúc cũ sang**.

Thứ tự bắt buộc: **xây từ ngoài vào trong**. Hạ tầng (định danh, ví tiền, sổ cái, cấu hình,
triển khai) phải vững **trước**, game lắp sau. Mục tiêu là sau này thêm bao nhiêu game cũng
không phải sửa móng.

## Môi trường — đọc kỹ, đây là ràng buộc cứng

- Máy hiện tại (**Windows**) **CHỈ ĐỂ VIẾT CODE**. Không deploy, không chạy hạ tầng thật ở đây.
- Triển khai chạy trên một **VPS Ubuntu riêng**, do **agent khác** phụ trách. Bạn **không**
  đụng tới nó. Việc của bạn là viết code chạy được trên Linux + Docker.
- ⇒ Mọi thứ phải chạy được bằng `docker compose up` trên Ubuntu. Không phụ thuộc IIS,
  Windows Service, HTTP.SYS, registry, `System.Drawing`, hay bất cứ API Windows nào.

## Đọc trước khi gõ phím

| Thứ tự | Tệp |
|---|---|
| 1 | `C:\SourceCode\README.md` — bố cục và điểm cắm backend |
| 2 | `C:\SourceCode\docs\BAI-HOC-TU-HE-CU.md` — **bài học đã trả giá bằng tiền thật**, đặc biệt mục 1 (sáu bảo đảm đường tiền) và mục 2 (chốt kiểm fail về phía sạch) |
| 3 | `C:\SourceCode\Client\_TAI_LIEU\lop-client\README.md` — công trình trinh sát client đã có sẵn |
| 4 | `C:\SourceCode\Client\_TAI_LIEU\lop-client\build-templates\web-mobile\endpoints.json` — **hợp đồng backend** |
| 5 | `C:\SourceCode\Client\_TAI_LIEU\mock\mock_p7.py` — **máy chủ giả đang chạy được, là đặc tả sống của API** |

---

## Hợp đồng backend — client đã được chuẩn bị sẵn để cắm

Client đã bị **bứng sạch URL cứng** về một tệp `endpoints.json`. README lớp client ghi:
*"Gắn backend mới ở đây; KHÔNG sửa mã."* Bốn phần:

1. **`cau-hinh/swebv363.json`** — cấu hình client tải lúc khởi động.
   Khoá cấp 1: `status`, `rs_domain`, `host_domain`, `lp_domain`, `tracking_url`,
   `availableGames`, `loginConfig`, `streamUrls`.
   Bản mẫu: `_TAI_LIEU/mock/cau_hinh_swebv363.json`.
2. **`api100`** — tiền tố REST. Để rỗng thì client tự suy `https://api100.<tên miền services.id>`.
3. **`ws_*`** — WebSocket theo họ game: `ws_mini_binary`, `ws_xdtl`, `ws_dual`, `ws_tx_live`,
   `ws_xd_live`, `ws_xdtt_live`, `ws_bc`, `ws_bacc_live`, `ws_bacc8_live`, `ws_aviator`,
   `qilin_socket`, `alone_api`/`alone_ws`.
4. **Khoá `<bundle>.<TRƯỜNG>`** — game **bên thứ ba** (`bti_games`, `evo_games`, `saba_games`,
   `sexy_games`, `via_games`, `vivo_games`, `sportbook`, `volta_*`, các `c5-*` livestream).
   🔴 **KHÔNG xây mấy cái này** — chúng trỏ sang nhà cung cấp ngoài.

**Quy ước an toàn đã có sẵn trong client, giữ nguyên:** khoá rỗng `""` ⇒ trỏ
`https://khong-cau-hinh.invalid/...` ⇒ game đó **không kết nối được** cho tới khi cấu hình.
Hỏng thì ĐÓNG, không âm thầm đi tiếp.

**Các tuyến API mà mock đã phục vụ** (đây là mặt API tối thiểu):
`/gw/auth/authorize` · `/gw/auth/token` · `/gameapi/public/server-time` ·
`/gameapi/public/history/config` · `/gameapi/public/livestream/auth-stream` ·
`/jackpot/all` · `/lobby` · `/mini` · `/bundles` · `/distributor` · `/acs` · `/rules/` ·
`/sa/` · `/tracking` · `/ws/`

➜ **Cách làm đúng:** thay mock bằng backend thật **từng tuyến một**, mỗi tuyến xong thì client
phải chạy được với tuyến đó. Đừng viết cả backend rồi mới thử.

---

## 🔴 Sáu bảo đảm của đường tiền — KHÔNG ĐƯỢC THƯƠNG LƯỢNG

Hệ cũ thiếu cả sáu, và đó là gốc của mọi lỗi tiền. Chi tiết + bằng chứng ở
`docs/BAI-HOC-TU-HE-CU.md` mục 1.

1. **`CHECK (balance >= 0)` ở cấp bảng.** Bất biến phải là ràng buộc khai báo, không phải quy ước.
2. **Đổi tiền + ghi sổ + đóng dấu chống trùng trong MỘT giao dịch.** Không có chế độ tắt.
3. **`UNIQUE (idempotency_key)` trên mọi đường tiền.** Không có khoá thì không được ghi.
4. **Trừ hết người thua TRƯỚC, rồi mới cộng người thắng.** Và khi gặp mã "đã ghi rồi" thì phải
   tính **như thành công** khi cộng dồn — bỏ sót chỗ này là **mất tiền vĩnh viễn** lúc giao lại.
5. **Hai loại tài khoản (người thật / bot) khai báo TƯỜNG MINH.** Hệ cũ phân biệt bằng *dấu* của
   `AccountID` và không có bút toán nối hai sổ ⇒ **mỗi đồng bot thua là một đồng in ra từ hư không**.
   Phanh trần lỗ phải là ràng buộc trong DB hoặc một điểm tuần tự hoá duy nhất toàn hệ,
   **không** phải bộ đếm cache trong từng tiến trình.
6. **Outbox nằm CÙNG giao dịch với bút toán.** Đây là lý do chưa cần message broker:
   broker không tham gia được vào giao dịch DB, nên bảng outbox là bắt buộc dù có broker hay không.

---

## Công nghệ — đã cân nhắc trên số đo thật, không phải theo trào lưu

### Dùng

| Lớp | Chọn | Lý do |
|---|---|---|
| Hạ tầng | **Ubuntu + Docker Compose** | Agent khác deploy; mọi thứ phải `docker compose up` được |
| Nền tảng | **.NET 10** | — |
| CSDL | **PostgreSQL**, **MỘT** database, phân tách bằng **schema** | 🔴 PostgreSQL **không làm được giao dịch nguyên tử xuyên database**. Hệ cũ dựa vào điều đó (ví người ở DB này, ví bot ở DB kia). Chốt một DB **trước khi viết dòng nào** |
| Truy cập dữ liệu | **EF Core** cho ghi, **Dapper** cho truy vấn đọc nặng | Nghiệp vụ trong C#, **không** trong stored procedure |
| Bộ nhớ đệm / khoá | ~~**Redis**~~ → **KHÔNG dùng** | 🔴 ĐÃ ĐỔI: hệ mới không dùng Redis; khoá/đồng bộ bằng PostgreSQL (`CLAUDE.md §8`) |
| Real-time | ~~**SignalR**, JSON~~ → **WebSocket thô + MessagePack & JSON** | 🔴 ĐÃ ĐỔI: client không bắt tay SignalR (`CLAUDE.md §8`) |
| Cổng vào | **Caddy** (hoặc nginx) | TLS tự động, cấu hình ngắn. Không phải bảo trì thêm app .NET |
| Thời gian | **Lưu UTC** | — |
| Kiểm thử | **xUnit** + bộ **fuzz đường tiền** | Xem mục "đo cái gì" |

### 🔴 CHƯA dùng — và vì sao

Mấy thứ dưới đây **đã được cân nhắc và loại có lý do**. Nếu bạn muốn thêm vào, phải đưa ra
**số đo** chứng minh cần, đừng thêm vì "kiến trúc chuẩn phải có".

| Thứ | Vì sao chưa |
|---|---|
| **Microsoft Orleans** | Lập luận ủng hộ (grain = tuần tự hoá theo thiết kế) **tự yếu đi**: grain không phải nguồn sự thật, nên **vẫn phải** làm đúng ở tầng DB. Mà khi DB đã đúng (idempotency `UNIQUE` + `CHECK` + một câu `UPDATE … RETURNING`) thì phần Orleans còn lại chỉ chống tranh chấp — ở tải thật thì gần như không có tranh chấp. **Thay bằng:** hàng đợi trong tiến trình cho mỗi bàn/mỗi tài khoản (`Channel<T>`). Thiết kế **sẵn sàng cho Orleans** (không static dùng chung, mọi trạng thái sau interface) nhưng không phụ thuộc nó |
| **RabbitMQ** | Outbox phải cùng giao dịch với bút toán ⇒ **vẫn phải có bảng outbox dù có broker**. Broker chỉ là đường vận chuyển *sau* outbox. Thêm vào khi cần fan-out nhiều consumer |
| **MessagePack** | 🔴 ĐÃ ĐỔI: MessagePack là codec **MẶC ĐỊNH** của client (dùng từ P4, `MessagePack 3.1.11`); JSON chỉ là đường phụ. Xem `CLAUDE.md §8` |
| **YARP** | Caddy/nginx đơn giản hơn cho định tuyến theo host header + TLS. Chọn YARP chỉ khi cần logic định tuyến lập trình được |

### Một cái bẫy cụ thể về UTC

Lưu UTC: đúng. **Nhưng** mốc "ngày" của nghiệp vụ (reset trần lỗ hằng ngày, thống kê ngày) là
khái niệm **nghiệp vụ**, không phải kỹ thuật. Áp "100% UTC" máy móc sẽ làm mốc reset nhảy sang
**7 giờ sáng giờ Việt Nam**. ➜ Lưu UTC, nhưng **khai báo tường minh múi giờ nghiệp vụ**
(`Asia/Ho_Chi_Minh`) ở chỗ tính mốc ngày.

---

## Mang sang từ hệ cũ

`C:\SourceCode\_ke-thua\`:

| Thư mục | Dòng | Dùng thế nào |
|---|---|---|
| `CardGame-rules/` | 2.171 | Luật Ba Cây, Liêng, Mậu Binh, Tiến Lên. **Thuần, không I/O, không phụ thuộc giao thức** ⇒ dùng lại được. Chép vào project luật của bạn, đổi tên theo chuẩn tiếng Anh |
| `CardGame-tests/` | 5.782 | Bộ kiểm đã đối chiếu hàng triệu nước đi với engine thật. **Tài sản giá trị nhất** — đừng viết lại từ đầu |
| `tai-lieu-cu/` | — | Hợp đồng giao thức hệ cũ. Giao thức đã chết, nhưng **cách lập hợp đồng** (nêu rõ ô nào bắt buộc, ô nào cấm có mặt, hỏng thì hỏng ra sao) thì đáng học |

**Không mang sang:** tầng dây, tầng mạng, ví, bàn, sảnh của hệ cũ.

---

## Thứ tự làm — xây từ ngoài vào trong

Mỗi bước phải có tiêu chí "xong" kiểm được. **Không sang bước sau khi bước trước chưa verify.**

```
P0. Khung triển khai
    docker-compose (postgres + redis + api + caddy) chạy được trên Linux
    → verify: `docker compose up` trên một máy Ubuntu sạch, mọi service healthy

P1. Lược đồ tiền + sáu bảo đảm
    MỘT database, schema tách. Bảng tài khoản (loại tường minh), bút toán, outbox.
    CHECK (balance >= 0), UNIQUE (idempotency_key).
    → verify: bộ fuzz bắn 1.000 yêu cầu TRÙNG idempotency_key cùng lúc, chỉ MỘT cái chuyển tiền;
      giết tiến trình giữa lúc quyết toán, số dư + sổ vẫn khớp

P2. Định danh + phiên
    /gw/auth/authorize, /gw/auth/token. JWT. Không session dính máy.
    → verify: client thật đăng nhập được

P3. Cấu hình + sảnh
    cau-hinh/swebv363.json, /lobby, /bundles, /gameapi/public/server-time
    → verify: client thật boot tới sảnh, không còn gọi mock

P4. Một game ĐẦU TIÊN, đi hết đường tiền
    Chọn game đơn giản nhất. Vòng đời ván + cược + quyết toán qua đúng tầng ví ở P1.
    → verify: chơi thật trên client, đối soát sổ khớp đến từng đồng

P5. Khung thêm game
    Rút ra phần dùng chung từ P4 thành khung. Game thứ hai phải lắp được mà KHÔNG sửa móng.
    → verify: thêm game thứ hai, diff không chạm vào tầng ví/hạ tầng

P6. Bot + quan sát
    Bot theo kỷ luật "không ý tưởng nào lên bàn nếu sàn đấu chưa nói nó kiếm được tiền".
    Log có cấu trúc + số đo + truy vết cho đường tiền.
```

---

## Kỷ luật làm việc

### Chuẩn viết mã
- **Trao đổi, báo cáo, tài liệu: tiếng Việt.**
- **Mã nguồn và comment trong tệp: tiếng Anh 100%.** Tên biến/hàm/lớp dùng `player`, `betAmount`,
  `settleRound` — **cấm** tiếng Việt không dấu kiểu `nguoiChoi`, `tienCuoc`.
- Tên ô trong gói tin / khoá cấu hình / tên bundle client: **bất di bất dịch**, chép đúng từng ký tự.

### Chốt kiểm
🔴 **Mỗi chốt kiểm mới phải được ĐỘT BIẾN THỬ** — cố ý tạo ra đúng cái lỗi nó phải bắt, và chứng
minh nó kêu. Chốt kiểm chưa đột biến thử chỉ là đồ trang trí.

Những phép kiểm đã nói dối trong quá khứ (có thật, mỗi cái tốn nhiều giờ):
`SET IDENTITY_INSERT OFF` đặt lại `@@ROWCOUNT` về 0 · `sys.partitions.rows` giữ số của DB gốc dù
bảng rỗng · .NET đổi `/` thành `\` khi đọc tên mục trong zip · kết luận "không có dữ liệu" vì
nhìn **tên tệp** · bảng đếm bị cắt ở **top-20** nên bỏ sót dòng quan trọng.

➜ **Verify bằng hiện vật, không bằng log.**

### Trước khi kết luận "không có / không được / không tồn tại"
Phải `grep`/đọc và **nêu bằng chứng kèm `file:dòng`**. Kết luận theo ấn tượng là lỗi nghiêm trọng.

### Không rõ thì hỏi
Tên bảng, hình dạng gói tin, nghiệp vụ kỳ vọng, mức cược — chưa chắc thì **dừng lại hỏi**.
Hỏi một câu rẻ hơn rất nhiều so với commit sai.

### Trình bày phương án trước khi code
Việc nhiều bước thì viết plan ngắn kèm tiêu chí verify từng bước, **chờ duyệt** rồi mới làm.

---

## Bối cảnh: tải thật của hệ cũ (để không xây quá tay)

| | |
|---|---|
| Người chơi thật, đỉnh **mọi thời đại** | **288 người/tháng** |
| Lượt cược người thật, 21 ngày | **9.327** (0,9%) |
| Lượt cược **bot**, 21 ngày | **1.037.891** (99,1%) |
| Đỉnh | **597 lượt/phút ≈ 10/giây**, gần như toàn bot |

Toàn bộ 36,7 GB dữ liệu hệ cũ là **do bot sinh ra**.

➜ Thiết kế cho tăng trưởng là đúng, nhưng **mỗi thành phần hạ tầng thêm vào là một khoản nợ vận
hành phải trả hằng ngày**. Giải quyết **đúng-sai** trước, **quy mô** sau — và chỉ khi số đo đòi hỏi.
