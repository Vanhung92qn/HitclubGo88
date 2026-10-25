## 1. 🔴 Sáu bảo đảm bắt buộc của đường tiền

Hệ cũ **không có đủ** sáu điều này, và đó là gốc của mọi lỗi tiền đã gặp.
Hệ mới phải có **từ ngày đầu**, không phải thêm sau.

### 1.1 Số dư không bao giờ âm — bằng RÀNG BUỘC, không bằng quy ước
Hệ cũ dựa vào vị từ trong câu `UPDATE`:
```sql
UPDATE UserBalance SET @_Balance = Balance += @_Amount
WHERE UserID = @id AND Balance + @_Amount >= 0
```
Bảng `UserBalance` **không có `CHECK (Balance >= 0)`**. Bất biến chỉ tồn tại trong đầu người viết SP.
Năm SP khác nhau trên cùng bảng đó dùng **hai quy tắc biên khác nhau** (`>= 0` và `> 0`) — nghĩa là
có SP cho phép cược hết số dư, có SP thì không, và không ai biết vì sao.

➜ **Hệ mới:** `CHECK (balance >= 0)` ở cấp bảng. Biến bất biến ngầm thành ràng buộc khai báo.

### 1.2 Đổi tiền + ghi sổ + đóng dấu chống trùng nằm trong MỘT giao dịch
Hệ cũ có **hai thế hệ** SP cùng tên `SP_Transaction_Exchange`:
- 4 DB mới: có `BEGIN TRANSACTION` + chống trùng `GhiSoDaXuLy` (khoá chính `MaBanTin`)
- **5 DB cũ: không có cái nào** — tiền commit xong rồi mới `INSERT` sổ, ngoài giao dịch

➜ **Hệ mới:** một đường duy nhất, không có chế độ "tắt chống trùng". Hệ cũ cho phép truyền
`@_MaBanTin = NULL` để bỏ qua — **không được lặp lại**.

### 1.3 Khoá idempotency trên MỌI đường tiền
Hàng đợi giao "ít nhất một lần". Không có khoá chống trùng thì mỗi lần giao lại là **trừ tiền hai lần**.
Hệ cũ chỉ 4/9 DB có. Chính mã nguồn hệ cũ ghi lại điều này:

> *"Hộp thư đi biến một lỗi mất tiền thành một lỗi trừ tiền hai lần, tệ hơn hiện trạng."*

➜ **Hệ mới:** `UNIQUE (idempotency_key)` trên bảng bút toán. Không có khoá thì không được ghi.

### 1.4 Thứ tự "trừ hết người thua TRƯỚC, rồi mới cộng người thắng"
Bất biến này nằm ở tầng ứng dụng. Nếu đảo thứ tự, một lần giao lại giữa chừng có thể cộng tiền
cho người thắng mà chưa trừ ai.

Kèm theo một chi tiết tinh vi: khi gặp mã "đã ghi rồi", phải tính **như là thành công** khi cộng dồn
số thu được. Bỏ sót chỗ này thì lần giao lại sẽ **mất tiền vĩnh viễn**.

### 1.5 Hai sổ cái phải TƯỜNG MINH, không dựa vào dấu của số
Hệ cũ phân biệt ví người thật và ví bot bằng **dấu của `AccountID`** (`> 0` là người, `<= 0` là bot),
lặp lại ở ba tầng khác nhau. Và **không có bút toán nối hai sổ** — nên mỗi đồng bot thua là
**một đồng sinh ra từ hư không**. Chính mã nguồn hệ cũ mô tả:

> *"Người thật thắng bot thì ví thật được cộng tiền RÚT ĐƯỢC, còn bot chỉ giảm một con số ảo…
> mỗi đồng bot thua là một đồng sinh ra từ hư không."*

➜ **Hệ mới:** hai loại tài khoản **khai báo tường minh** (enum/bảng riêng), và phanh trần lỗ phải là
**ràng buộc trong DB hoặc một điểm tuần tự hoá duy nhất toàn hệ** — hệ cũ dùng bộ đếm cache 30 giây
trong từng tiến trình, nên nhiều tiến trình = nhiều lần trần.

### 1.6 Outbox nằm CÙNG giao dịch với bút toán
Đây là lý do **không cần RabbitMQ ở giai đoạn đầu**: message broker không tham gia được vào
giao dịch của database, nên bảng outbox là bắt buộc dù có broker hay không.

➜ **Hệ mới:** `INSERT outbox` cùng transaction với bút toán. Worker đọc outbox, chỉ ACK sau khi
bên nhận xác nhận. Broker (nếu có) chỉ là đường vận chuyển *sau* outbox.

---

## 2. 🔴 Quy luật lớn nhất: chốt kiểm fail về phía "sạch" là lỗi nghiêm trọng nhất

Đây là lỗi lặp lại nhiều lần nhất trong cả vòng đời hệ cũ, và nó luôn có cùng hình dạng:
**một phép kiểm trả về "không có vấn đề" vì bản thân phép kiểm hỏng, chứ không phải vì hệ thống đúng.**

Ví dụ có thật, mỗi cái tốn nhiều giờ:

| Phép kiểm | Vì sao nó nói dối |
|---|---|
| Đếm dòng đã chép vào bảng | `SET IDENTITY_INSERT ... OFF` **đặt lại `@@ROWCOUNT` về 0** ⇒ mọi bảng có identity báo "chép 0 dòng" dù dữ liệu vào đủ |
| Đếm dòng trong DB nhân bản | `sys.partitions.rows` **giữ nguyên số của DB gốc** dù bảng thật sự rỗng. Chỉ `COUNT(*)` nói thật |
| Kiểm tệp zip bằng .NET | .NET Framework **tự đổi `/` thành `\`** khi đọc `FullName` ⇒ tưởng tệp hỏng chuẩn trong khi nó đúng |
| Kết luận "không có bắt gói cho game X" | Dựa vào **tên tệp**, trong khi dữ liệu nằm lẫn trong tệp của game khác |
| Đếm lệnh trên dây | Cắt bảng ở **top-20** nên 16 khung quan trọng rơi xuống dưới ngưỡng |

➜ **Quy tắc:** mỗi chốt kiểm mới phải được **đột biến thử** — cố ý tạo ra đúng cái lỗi nó phải bắt,
và chứng minh nó kêu. Chốt kiểm chưa đột biến thử chỉ là đồ trang trí.

➜ **Quy tắc:** verify bằng **hiện vật**, không bằng log. Muốn biết `.bak` sạch thì **restore nó ra
và đếm**, đừng tin dòng log "đã xoá xong".

---

## 3. Kiến trúc: ba quyết định hệ cũ làm sai

### 3.1 Nghiệp vụ nằm trong stored procedure
1.924 SP + 282 function. Hệ quả:
- Không test được ngoài tuyến. Không có một bộ kiểm tự động nào cho đường tiền.
- Lỗi vô hình: `ROLLBACK` không tên trong SP con **huỷ giao dịch của SP cha** — có **62 tệp** mở
  giao dịch lồng quanh SP tiền, **21 tệp** còn kèm `CURSOR` trả thưởng.
- Không refactor được: đổi một SP là không biết 143 SP gọi nó có vỡ không.

➜ **Hệ mới:** nghiệp vụ trong C#, có test. SQL giữ **mỏng**: bút toán, ràng buộc, truy vấn.

### 3.2 Trạng thái ván nằm 100% trong RAM, không có đường hồi phục
Restart là **mất ván đang chơi**. Tệ hơn: IIS tự tái chế app pool sau 20 phút vắng khách và
**giết luôn bàn đang chơi** — không cần ai restart.

➜ **Hệ mới:** trạng thái ván phải **bền được** (ít nhất là khôi phục được tới mốc an toàn gần nhất),
và tiến trình phải do mình quản (systemd/Docker), không do web server quyết định vòng đời.

### 3.3 Mã lệnh va nhau giữa các game
Cùng số `704`: ở Liêng là RAISE, ở Sâm Lốc là BÁO SÂM. Hệ cũ "giải quyết" bằng cách chạy
**một tiến trình riêng cho mỗi game** — biến một lỗi thiết kế thành một ràng buộc vận hành.

➜ **Hệ mới:** không gian tên mã lệnh phải tách theo game ngay từ hợp đồng giao thức.

---

## 4. Những thứ hệ cũ làm ĐÚNG — nên giữ

1. **Engine tách khỏi tầng web.** Minigame dùng mẫu: engine chạy ngoài IIS → Redis pub/sub →
   front mỏng chỉ phát lại. Đây là kiến trúc đúng, chỉ bị đặt sai chỗ (front nằm trong IIS).
2. **Tầng luật thuần, không I/O.** `Games/*/Rules/` không biết gì về socket/DB ⇒ kiểm được
   hàng vạn ván ngoài tuyến. Giữ nguyên tắc này.
3. **Hộp thư đi chỉ ACK sau khi commit.** Nguyên tắc đúng, chỉ cần đổi chỗ lưu.
4. **Phanh hỏng thì ĐÓNG.** Phanh trần lỗ bot khi không đọc được số liệu thì **chặn**, không cho qua.
5. **Sàn đấu đo bot bằng tiền.** Nguyên tắc đã chốt: *không ý tưởng nào lên bàn nếu sàn đấu chưa nói
   nó kiếm được tiền.* 16 ý tưởng được đo, chỉ 3 sống sót — và quy luật rút ra ("hình dạng thắng,
   thái độ thua") không ai suy luận ra được, chỉ đo mới biết.

---

## 5. Mã nguồn cũ đáng mang sang

Nằm ở `C:\SourceCode\_ke-thua\` (chép từ `C:\Server\CardGame`, .NET 10):

| Phần | Dòng | Vì sao giữ |
|---|---|---|
| `Games/*/Rules/` + `State/` + `Cards/` | ~2.171 | Luật Ba Cây, Liêng, Mậu Binh, Tiến Lên — **không phụ thuộc giao thức**, dùng lại được với client bất kỳ |
| `tests/` | ~5.782 | Bộ kiểm đã đối chiếu hàng triệu nước đi. Đây là tài sản giá trị nhất |

**Không mang sang:** `Simms/` (2.750 dòng, gắn chặt client Go88 cũ), `Net/`, `Wallet/`, `Table/`,
`Lobby/` — đọc để học mẫu, viết lại theo kiến trúc mới.

---

➜ Thiết kế cho tăng trưởng là đúng, nhưng **mỗi thành phần hạ tầng thêm vào là một khoản nợ
vận hành phải trả hằng ngày**. Chọn thứ giải quyết vấn đề *đúng-sai* trước, thứ giải quyết
vấn đề *quy mô* sau — và chỉ khi số đo đòi hỏi.
