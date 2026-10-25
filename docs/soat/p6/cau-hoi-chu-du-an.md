# Tiến Lên Miền Nam — 10 câu cần chủ dự án quyết

Ngày 2026-10-10. Mỗi câu có phương án đề xuất đứng đầu; chỉ cần trả lời bằng chữ cái (ví dụ "1A, 2A, 3A…"). Phần cuối là những
điều đã được quyết về mặt kỹ thuật mà người chơi sẽ nhận thấy — để báo, không cần trả lời.

Để đọc các ví dụ: "bàn 1.000" nghĩa là mỗi lá bài trị giá 1.000 xu. Muốn ngồi bàn 1.000 phải có 100.000 xu (100 lần mức cược —
số tiền của ván xấu nhất có thể); 100.000 đó được giữ lại lúc chia bài và trả về, cộng thắng hoặc trừ thua, khi hết ván. Phế là
2% trên số tiền người về nhất nhận. Những điều này đã chốt ngày 2026-10-09 và không hỏi lại.

---

## Trả lời của chủ dự án (2026-10-10)

Tệp này là biên bản: mười câu hỏi bên dưới được giữ nguyên như lúc hỏi.

| Câu | Trả lời |
|---|---|
| 1 — tiền chặt | **Có tiền chặt: "chặt nào tính chặt đó".** Nguyên văn: *"game tiến lên miền nam nên đổi lại phương án A: Chặt nào tính chặt đó (tính bước tuần tự), để giải quyết được các vấn đề khác."* Lưu ý khi đọc: đây **không** phải phương án A của câu 1 bên dưới ("bản đầu chưa có tiền chặt") mà là phương án A của bản trinh sát `tien-chat.md` §4.1 — bản đó được lập sau chỉ dẫn đầu tiên của chủ dự án cho câu này (*"xem go88 bản cũ có không, học từ nó; không thì mình tự thiết kế cho phù hợp"*). Mỗi cú chặt là một hoá đơn riêng: người bị chặt trả người chặt giá của thứ bị chặt; không khoản nào bị xoá hay hoàn về sau; tất cả thanh toán khi hết ván. Hai điểm đi cùng chủ dự án chưa trả lời — **bảng giá** (heo đen 3 lá, heo đỏ 6, đôi heo = hai con của nó, ba đôi thông 6, tứ quý 10, tứ đôi thông 10) và **không phế trên tiền chặt**: lead áp hai mặc định đó và đã báo; chủ dự án chưa phản đối, còn đổi được bảng giá. |
| 2 — rớt mạng giữa ván | **A** — giữ cách đánh hộ đơn giản (bỏ lượt; đi đầu thì đánh lá nhỏ nhất), ghi rõ cái giá trong trang trợ giúp. |
| 3 — máy chủ sự cố giữa ván | **A** — huỷ ván, hoàn đủ tiền đang giữ; cùng nguyên tắc cho ván vượt trần 10 phút lúc nâng cấp. |
| 4–10 | **Nhận cả gói đề xuất**: 14 mặc định luật; thiếu tiền thì rời bàn sau màn kết quả; bộ năm con số ngồi im; sửa câu chữ "Báo quây", bỏ lời hứa thưởng; mở cả 15 mức cược; chấp nhận chuyển xu bằng cách cố ý thua trong giai đoạn xu ảo và ghi đủ dữ liệu; trang trợ giúp do agent soạn, chủ dự án duyệt chữ. |

Thiết kế theo các trả lời này: `docs/THIET-KE-P6.md` (đầu tệp, §5.6 cho tiền chặt, §12).

---

## Câu 1 — Chặt heo, chặt hàng có tiền không?

Bảng luật trong game không nói gì về tiền chặt. Ví dụ ở bàn 1.000, bốn người: An đánh con heo cơ, Bình chặt bằng tứ quý, rồi Chi
về nhất; lúc đó An còn 3 lá, Bình còn 5 lá.

- **A (đề xuất) — Bản đầu chưa có tiền chặt.**
  Người chơi thấy: chặt chỉ để giành lượt đánh. Hết ván An trả Chi 3.000, Bình trả Chi 5.000; Bình không được gì từ cú chặt,
  còn An lại đỡ 6.000 tiền phạt "thối heo" vì con heo đã ra khỏi tay. Trang trợ giúp ghi rõ điều này.
  Đổi về sau: tốn công — phải viết lại phần tính tiền, kiểm lại con số "100 lần mức cược", và soát lại toàn bộ đường tiền; làm
  thành một đợt riêng sau khi game đã chạy.
- **B — Người bị chặt trả người chặt, tính lúc hết ván.**
  Người chơi thấy: cuối ván An trả thêm Bình tiền chặt (ví dụ 6.000 nếu lấy bằng mức phạt heo đỏ — cần chủ dự án cho bảng giá:
  heo đen, heo đỏ, chặt chồng lên nhau thì tính sao).
  Đổi về sau: nếu chọn ngay bây giờ thì game mở muộn hơn (làm đợt riêng nói trên trước khi mở); sau này muốn bỏ thì dễ.
- **C — Trả tiền ngay lúc chặt** (game có sẵn hiệu ứng cộng / trừ tiền trên bàn).
  Người chơi thấy: tiền nhảy ngay giữa ván mỗi lần có chặt.
  Đổi về sau: đây là cách tốn nhất — tiền chạy nhiều lần trong một ván; mở game muộn hơn cả B.

## Câu 2 — Người rớt mạng giữa ván mất bao nhiêu?

Đã chốt: rớt mạng hay bỏ đi giữa ván thì ghế được giữ và máy đánh hộ tới hết ván. Điều chưa chốt là máy đánh hộ **thế nào**. Hiện
máy đánh theo cách đơn giản nhất: tới lượt thì bỏ lượt; nếu phải đi đầu thì đánh lá nhỏ nhất. Ví dụ ở bàn 1.000: Dũng rớt mạng
ngay sau khi chia và không quay lại. Nếu chưa lá nào của Dũng được đánh ra, Dũng bị tính "cóng": 26.000 cộng tiền phạt heo còn
trên tay — trung bình khoảng 31.000, xấu nhất 100.000. Nếu Dũng là người đi đầu (máy kịp đánh hộ một lá): trung bình khoảng 17.000.
Một người có mặt mà thua thì thường chỉ trả số lá còn lại trên tay.

- **A (đề xuất) — Giữ cách đánh đơn giản này, và ghi rõ trong trang trợ giúp.**
  Người chơi thấy: ai rớt mạng cả ván thường thua nặng ván đó; người còn lại phải chờ đủ 20 giây ở mỗi lượt của ghế vắng. Không
  ai tự rút dây mạng mà được lợi.
  Đổi về sau: dễ — khi có "bộ não" cho bot (giai đoạn sau) thì thay cách đánh hộ, không đụng tới tiền.
- **B — Chờ có bộ não bot rồi mới mở game, để máy đánh hộ khéo hơn.**
  Người chơi thấy: người rớt mạng thua ít hơn.
  Đổi về sau: không cần đổi; cái giá là game mở chậm hơn một giai đoạn.
- **C — Người vắng mặt không bị tính cóng và không bị phạt heo, chỉ trả số lá còn lại** (Dũng trả 13.000).
  Người chơi thấy: rớt mạng đỡ thiệt; nhưng người đang cầm bài xấu sẽ có lý do tự rút dây mạng, và người thắng nhận ít hơn.
  Đổi về sau: khó — đây là đổi luật tiền.

## Câu 3 — Máy chủ gặp sự cố giữa ván thì ván đó ra sao?

Ví dụ ở bàn 1.000: An sắp thắng Bình khoảng 20.000 thì máy chủ giữ bàn đó bị chết.

- **A (đề xuất) — Huỷ ván, trả lại đủ tiền đang giữ.**
  Người chơi thấy: chờ khoảng 10–13 giây, trở về màn chọn bàn và đọc được câu "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của
  bạn đã được hoàn lại đầy đủ."; mỗi người nhận lại đủ 100.000. An mất khoản sắp thắng, Bình thoát khoản sắp thua.
  Đổi về sau: tốn công — chuyển sang B là một giai đoạn làm riêng.
- **B — Ván được chơi tiếp sau khi máy chủ lên lại.**
  Người chơi thấy: chờ khoảng 10 giây rồi chơi tiếp, không ai mất ván. Đổi lại, mỗi nước đi chậm hơn một chút, và hễ kho dữ
  liệu trục trặc thì mọi bàn đều đứng hình.
  Đổi về sau: không cần đổi; cái giá là game mở chậm hơn đáng kể và thêm nhiều chỗ phải soát kỹ.

Cùng nguyên tắc cho lúc nâng cấp máy chủ: ván đang chơi được chơi nốt, tối đa 10 phút; ván nào kéo dài hơn thế thì bị huỷ và
hoàn như phương án A.

## Câu 4 — 14 chỗ bảng luật không nói rõ: nhận cả gói mặc định?

Bảng luật trong game im lặng ở 14 chỗ. Máy chủ đã cài sẵn một cách hiểu cho từng chỗ (danh sách đủ ở cuối tệp). Những chỗ ảnh
hưởng tới tiền nhiều nhất, ở bàn 1.000:
- còn heo trên tay: mỗi con vừa tính là một lá vừa bị phạt — heo đỏ 1.000 + 6.000, heo đen 1.000 + 3.000;
- bị "đút 3 bích": gấp đôi **số lá** còn lại, không gấp đôi tiền phạt — còn 5 lá thì trả 10.000 thay vì 5.000;
- "cóng" (chưa đánh được lá nào): 26.000 thay cho 13 lá đang cầm; cóng mà còn bị đút 3 bích: 52.000;
- còn nguyên tứ quý heo trên tay: phạt bốn con heo (18.000) **và** phạt một tứ quý (10.000);
- ăn trắng: mỗi người thua trả 26.000, không xét heo hay hàng trên tay;
- "ván khởi đầu" (ván mà tứ quý 3 và ba đôi thông có 3 bích được ăn trắng) là ván đầu tiên của mỗi bàn.

Với gói này, ván xấu nhất có thể của một người là đúng 100.000 — bằng số tiền phải có để ngồi bàn.

- **A (đề xuất) — Nhận cả gói.**
  Người chơi thấy: như liệt kê ở trên và ở cuối tệp.
  Đổi về sau: từng chỗ đổi được riêng, nhưng mỗi lần đổi phải tính lại "ván xấu nhất" — tức là số tiền tối thiểu để ngồi bàn.
- **B — Nhận gói nhưng đổi một vài chỗ** (xin chỉ ra chỗ nào, đổi thành gì).
  Người chơi thấy: theo chỗ được đổi.
  Đổi về sau: như A; nếu chỗ đổi làm ván xấu nhất vượt 100 lần mức cược thì số tiền tối thiểu để ngồi bàn tăng theo.

## Câu 5 — Hết ván mà không còn đủ tiền cho ván sau

Ví dụ: bàn 1.000 cần 100.000; sau một ván thua Bình còn 60.000.

- **A (đề xuất) — Bình rời bàn khi màn kết quả tắt.**
  Người chơi thấy: trở về màn chọn bàn kèm câu "Số dư không đủ cho ván tiếp theo ở mức cược này."; tự chọn bàn thấp hơn (bàn 500
  cần 50.000).
  Đổi về sau: dễ.
- **B — Bình được ngồi lại xem.**
  Người chơi thấy: Bình ngồi xem cho tới khi có đủ tiền (trong bàn không có nút nào để có thêm tiền), ghế đó người khác không
  ngồi được.
  Đổi về sau: dễ.
- **C — Bình tự được chuyển xuống bàn mức thấp hơn.**
  Người chơi thấy: bị đưa sang bàn khác mà không bấm gì.
  Đổi về sau: vừa phải.

## Câu 6 — Người ngồi im thì xử thế nào?

Đề xuất một bộ năm con số:
1. Chủ bàn không bấm BẮT ĐẦU trong 15 giây kể từ khi có người sẵn sàng ⇒ quyền chủ bàn chuyển sang người kế tiếp.
2. Người chưa bấm SẴN SÀNG quá 60 giây trong khi người khác đang chờ ⇒ rời bàn.
3. Đang ngồi chờ mà mất kết nối 30 giây ⇒ mất ghế.
4. Cả một ván không tự đánh nước nào (máy đánh hộ hết) ⇒ rời bàn sau ván đó. Nhờ vậy người bật "Tự động sẵn sàng" rồi bỏ máy chỉ
   bị tính nhiều nhất một ván (ở bàn 1.000: trung bình khoảng 31.000).
5. Ngồi một mình 15 phút không có ai vào ⇒ bàn đóng.

- **A (đề xuất) — Dùng bộ năm con số trên.**
  Người chơi thấy: bàn không bị một người ngồi im làm kẹt; ai bị mời ra đều thấy một câu nêu lý do.
  Đổi về sau: dễ — chỉ là đổi con số.
- **B — Nới gấp đôi mọi con số** (30 giây, 120 giây, 60 giây, hai ván, 30 phút).
  Người chơi thấy: ít bị mời ra hơn, nhưng phải chờ người ngồi im lâu hơn.
  Đổi về sau: dễ.
- **C — Không tự mời ai ra.**
  Người chơi thấy: chủ bàn ngồi im thì cả bàn chờ mãi; người bỏ máy mà bật "Tự động sẵn sàng" bị chia bài và thua hết ván này
  tới ván khác.
  Đổi về sau: dễ.

## Câu 7 — Nút "Báo quây" đang hứa thưởng

Ở bàn bốn người có nút "Báo quây". Màn hình xác nhận của game tự viết sẵn lời hứa "tặng tối thiểu 1 lần đến 10 lần tiền cược
nếu thông tin chính xác" (bàn 1.000: 1.000 đến 10.000), trong khi đã chốt là máy chủ chỉ ghi nhận báo cáo.

- **A (đề xuất) — Sửa câu chữ, bỏ lời hứa thưởng.**
  Người chơi thấy: một câu hỏi xác nhận không hứa gì, rồi "Cảm ơn bạn. Thông tin đã được ghi nhận để kiểm tra."
  Đổi về sau: dễ.
- **B — Giữ nguyên như game đang có.**
  Người chơi thấy: lời hứa thưởng vẫn nằm trên màn hình mà không ai được thưởng.
  Đổi về sau: dễ, nhưng trong lúc đó là một lời hứa không được giữ.
- **C — Ẩn nút "Báo quây".**
  Người chơi thấy: không còn chỗ để báo.
  Đổi về sau: dễ.
- **D — Thưởng thật.**
  Người chơi thấy: báo đúng thì được thưởng (cần chủ dự án cho luật: ai xét, thưởng bao nhiêu, lấy từ đâu).
  Đổi về sau: tốn công — thêm một đường tiền mới phải soát.

## Câu 8 — Mở những mức cược nào?

Màn chọn bàn có 15 ô, từ 100 tới 10.000.000. Tài khoản mới được tặng 10.000.000 xu, tức ngồi được tới bàn 100.000 (cần
10.000.000).

- **A (đề xuất) — Mở cả 15 ô, cho cả bàn hai người và bàn bốn người.**
  Người chơi thấy: ô nào cũng bấm được; thiếu tiền thì hiện "Bạn cần tối thiểu … để vào bàn mức cược …".
  Đổi về sau: dễ.
- **B — Chỉ mở tới 1.000.000.**
  Người chơi thấy: ô lớn hơn báo "Mức cược này chưa mở."
  Đổi về sau: dễ.
- **C — Lúc đầu chỉ mở vài mức thấp (ví dụ 100 tới 10.000) để người chơi dồn vào ít bàn, dễ gặp nhau.**
  Người chơi thấy: các ô khác báo "Mức cược này chưa mở."
  Đổi về sau: dễ.

## Câu 9 — Chuyển xu cho nhau bằng cách cố ý thua

Tiến Lên là chỗ đầu tiên trong hệ thống mà xu đi từ người này sang người kia. Hai tài khoản ngồi riêng một bàn hai người, một bên
cố ý không đánh: ở bàn 1.000 mỗi ván chuyển được thường là 17.000 tới 31.000, nhiều nhất 100.000, mất 2% phế; ở bàn 100.000 là
gấp trăm lần.
Vì mỗi tài khoản mới được tặng 10.000.000 xu, có thể lập nhiều tài khoản rồi dồn xu về một tài khoản.

- **A (đề xuất) — Chấp nhận trong giai đoạn xu ảo, nhưng ghi lại đầy đủ.**
  Người chơi thấy: không gì khác. Hệ thống ghi ai thua ai bao nhiêu ở từng ván, kèm địa chỉ mạng và thiết bị, để xem lại.
  Đổi về sau: vừa phải — khi xu có giá trị thì phải thêm luật chặn (dữ liệu để chặn đã có sẵn).
- **B — Tài khoản mới phải chờ (ví dụ 24 giờ) mới được ngồi bàn bài.**
  Người chơi thấy: người mới đăng ký chưa chơi bài ngay được.
  Đổi về sau: dễ nới.
- **C — Giảm số xu tặng lúc đăng ký.**
  Người chơi thấy: người mới có ít xu hơn ở mọi game, kể cả Tài Xỉu.
  Đổi về sau: dễ.

## Câu 10 — Trang trợ giúp và ảnh luật

Ảnh luật trong game ghi "30 giây" mỗi lượt (đồng hồ thật của game là 20 giây) và có một câu ghi cóng là "2 lần tiền cược" (bảng
tính tiền của chính ảnh đó ghi 26 lá). Nút trợ giúp trong bàn mở một trang do ta viết.

- **A (đề xuất) — Giữ ảnh luật như cũ; trang trợ giúp viết theo đúng điều máy chủ làm, agent soạn, chủ dự án duyệt chữ.**
  Trang đó nói rõ: phế 2%; 20 giây mỗi lượt; cần 100 lần mức cược để ngồi bàn; máy đánh hộ thế nào và người vắng mặt thường mất
  bao nhiêu (câu 2); chặt có tiền hay không (câu 1).
  Người chơi thấy: ảnh luật còn hai chỗ lệch; trang trợ giúp thì đúng.
  Đổi về sau: dễ.
- **B — Sửa luôn ảnh luật cho khớp.**
  Người chơi thấy: ảnh luật và trang trợ giúp nói cùng một điều.
  Đổi về sau: dễ; cái giá là một lần sửa giao diện game, làm sau khi game đã chạy.
- **C — Chủ dự án tự viết trang trợ giúp.**
  Người chơi thấy: theo bản được viết.
  Đổi về sau: dễ.

---

## Đã quyết về mặt kỹ thuật — báo để chủ dự án biết

Những điều dưới đây người chơi sẽ nhận thấy. Chúng được quyết theo chỉ thị "agent tự chọn phương án kỹ thuật"; nếu điều nào
không đúng ý, xin nói.

1. **Không ai bị chia bài khi không có mặt.** Bấm SẴN SÀNG rồi rớt mạng trước lúc chia thì không được chia và không bị trừ đồng
   nào; quay lại phải sẵn sàng lại.
2. **Lượt của ghế vắng vẫn chạy đủ 20 giây**, và không có dấu hiệu nào cho cả bàn biết ghế đó đang do máy đánh.
3. **Khi nâng cấp máy chủ:** ván đang chơi được chơi nốt (tối đa 10 phút); sau đó bàn đóng với câu "Máy chủ vừa được nâng cấp.
   Mời bạn chọn bàn để chơi tiếp." — mỗi lần nâng cấp, người đang ngồi bàn phải chọn bàn lại một lần.
4. **Kho dữ liệu trục trặc giữa ván:** ván đang chơi vẫn chơi tiếp; ván vừa hết thì đứng ở nước cuối cho tới khi kho dữ liệu
   chạy lại, rồi kết quả hiện bình thường. Không ván nào bị huỷ vì chuyện này.
5. **Con số tiền ở ghế** là tổng tiền của người đó, gồm cả phần đang giữ cho ván. Số dư ở góc màn hình thì thấp hơn 100 lần mức
   cược trong lúc ván chạy; ai còn dưới 20.000 khả dụng thì ván đó không chat được (game tự chặn).
6. **Màn kết quả dài 5 giây** — cũng là quãng nghỉ ngắn nhất giữa hai ván.
7. **Mức tiền tối thiểu** chỉ được báo khi bị từ chối, bằng một câu nêu rõ con số (game không có chỗ hiện nó trên ô mức cược).
8. **Mở hai cửa sổ:** cửa sổ đang được dùng điều khiển ghế. Trong lúc đang ngồi bàn mà mở sảnh ở một cửa sổ khác thì cửa sổ đó
   tự vào bàn — không xem sảnh song song với một ván đang chơi được.
9. **Bấm ô mức cược:** được xếp vào bàn đang chờ người trước; rồi tới bàn đang chơi còn ghế (ngồi xem tới ván sau); cuối cùng
   mới mở bàn mới.
10. **"Tạo bàn"** mở một bàn công khai. Bản đầu chưa có: bàn có mật khẩu, vào bàn theo số, mời người chơi.
11. **Chat trong bàn:** tối đa 150 ký tự, ba tin liền rồi mỗi hai giây một tin; chưa lọc từ ngữ (làm ở giai đoạn sau).
12. **Sau ván, ai phải rời bàn** (thiếu tiền, không thao tác cả ván) thì rời khi màn kết quả tắt và thấy câu lý do ở màn chọn bàn.
13. **Một bàn gặp lỗi chỉ đóng riêng bàn đó.** Một nước đi làm máy chủ lỗi thì người gửi thấy "Hệ thống đang bận, vui lòng thử
    lại." và ván vẫn chơi tiếp — không ai huỷ được một ván đang thua bằng cách gửi thứ gì lạ.
14. **Game mới lên máy chủ ở trạng thái đóng** và được mở bằng một lệnh của người vận hành; trước lúc mở, bấm ô sẽ thấy "Game
    đang tạm dừng để bảo trì. Vui lòng quay lại sau."
15. **Tài khoản còn một khoản tiền bàn chưa được xử lý** (rất hiếm — dấu hiệu của một lỗi) thì chưa ngồi bàn được, kèm một câu
    báo, tới khi vận hành xử xong.

**Thêm ngày 2026-10-10, sau khi phần lõi của bàn bài được viết và được soát lần đầu** (cũng để báo, không cần trả lời):

16. **Bốn con heo bị chặt tốn 28 lá**, không phải 10. Giá chặt của một thứ luôn bằng đúng tiền "thối" của những lá đó nếu
    còn cầm trên tay lúc hết ván — bốn con heo vừa là bốn con heo (6 + 6 + 3 + 3) vừa là một tứ quý (10). Ở bàn 1.000:
    28.000. Rất hiếm: chỉ tứ đôi thông mới chặt được bốn con heo.
17. **Vừa giữ tiền xong mà có người mất kết nối trước khi chia bài:** ván được huỷ khi chưa ai thấy lá bài nào, tiền trả
    lại đủ, bàn chờ tiếp. Chủ bàn thấy "Hệ thống đang bận, vui lòng thử lại." và nút BẮT ĐẦU vẫn còn (nếu còn người sẵn
    sàng có mặt); **mỗi người** của ván đó — không chỉ người mất kết nối —, lần sau vào sảnh, đọc một câu báo (câu mới
    thứ hai bên dưới; sổ giao dịch của họ có một lần giữ và một lần trả, nên phải có lời giải thích).
18. **Chủ bàn cũng phải đang có mặt thì mới bắt đầu được ván**: trang đang mở và kết nối còn sống — như mọi ghế khác.
19. **Bấm BẮT ĐẦU lúc game đang tạm dừng, hoặc lúc hệ thống bận:** thấy câu báo, và nút BẮT ĐẦU vẫn còn đó; mở lại là bấm
    được ngay. (Đã thử trên chính game: nếu máy chủ chỉ gửi câu báo thì nút biến mất và cả bàn không ai bấm được gì.)
20. **Sự cố hiếm — máy chủ không biết chắc một ván đã được trả tiền hay chưa:** bàn đóng với câu "Ván vừa rồi đang được
    kiểm tra. Khoản tiền giữ của ván sẽ được xử lý sau khi kiểm tra xong." Hệ thống tự kiểm lại sau một khoảng chờ ngắn
    (cỡ một phút — con số chốt khi làm phần kho dữ liệu): ván chưa được trả thì hoàn đủ, và người chơi đọc câu "đã hoàn"
    ở lần vào sảnh kế; ván đã được trả thì kết quả giữ nguyên. Không ai đọc "đã hoàn" cho một ván có thể đã được trả.
21. **Người chỉ ngồi xem** một ván, khi bàn đóng vì sự cố, đọc một câu ngắn không nói gì về tiền (câu mới thứ nhất bên
    dưới) — trước đây họ đọc "tiền của bạn đã được hoàn lại" cho khoản tiền chưa từng bị giữ.
22. **Người đã bấm SẴN SÀNG rồi bỏ máy (ẩn tab) không còn làm kẹt bàn** (2026-10-10, sau vòng soát thứ hai). Trước đó
    ghế ấy cứ hiện "sẵn sàng" trên màn hình mọi người, chủ bàn bấm BẮT ĐẦU mãi mà không bao giờ có ván. Nay: tab đã ẩn
    thì máy chủ không nhận "sẵn sàng" của nó nữa; chủ bàn bấm BẮT ĐẦU **một** lần, đọc "Chưa có người chơi nào sẵn
    sàng.", và từ đó màn hình mọi người chỉ còn hiện "sẵn sàng" cho những ai thật sự có mặt. Chủ bàn bỏ máy thì quyền
    chủ bàn sang người đang có mặt. (Việc **mời** người bỏ máy ra khỏi bàn sau một hạn là câu 6 — phần sau.)
23. **Bấm ô mức cược mà chỗ được xếp còn vướng một dòng cũ chưa dọn xong:** máy chủ xếp sang bàn khác thay vì báo "Hệ
    thống đang bận".

**Thêm ngày 2026-10-10, khi làm phần "người ngồi im" của câu 6, chat và "Báo quây"** (để báo; mỗi điều là một con số hay
một câu, đổi được ngay):

24. **Ẩn tab (hoặc tắt màn hình) lúc bàn đang chờ = vắng mặt.** Dấu "sẵn sàng" của người đó mất ngay khi máy chủ nhận ra
    (trong khoảng 25 giây), và 30 giây sau đó họ rời bàn — tổng cộng khoảng 40–55 giây kể từ lúc ẩn tab — với câu mới
    thứ nhất bên dưới. Đang **trong ván** thì không đổi gì: máy đánh hộ tới hết ván (câu 2), cuối ván mới xét. Hai con
    số 30 giây (mất kết nối / ẩn tab) chỉnh riêng được.
25. **Mất kết nối 30 giây lúc bàn đang chờ ⇒ mất ghế, và không có câu báo nào.** Người đó không còn kết nối để đọc; lần
    sau vào sảnh họ chỉ thấy mình không còn ngồi bàn. Lúc bàn chờ không đồng nào bị giữ, nên sổ giao dịch của họ không
    có gì cần giải thích.
26. **Năm con số của câu 6 đã chạy đúng như chủ dự án nhận:** chủ bàn không bắt đầu 15 giây ⇒ đổi chủ bàn; chưa sẵn sàng
    60 giây trong khi có người chờ ⇒ rời bàn; mất kết nối 30 giây ⇒ mất ghế; cả ván do máy đánh ⇒ rời sau ván; một mình
    15 phút ⇒ bàn đóng. Quyền chủ bàn **không** xoay khi game đang tạm dừng hay hệ thống không chia được ván.
27. **Chat trong bàn:** người chỉ ngồi xem cũng chat được và đọc được. Dòng chat không hiện được thành một dòng (có xuống
    dòng, ký tự điều khiển, chữ chồng dấu bất thường, ký tự đảo chiều chữ) bị bỏ lặng lẽ — cùng luật với chat Tài Xỉu.
28. **"Báo quây":** bấm lần nào cũng nhận câu cảm ơn; hệ thống ghi lại nhiều nhất một lần mỗi phút cho mỗi người ở mỗi bàn.
29. **Chưa xử — nêu để chủ dự án biết:** một bàn mà mọi người đều treo máy **để tab mở**, đều bật "Tự Động Sẵn Sàng", và
    không ai bấm BẮT ĐẦU: quyền chủ bàn xoay vòng mỗi 15 giây, không ván nào được chia, không ai mất tiền, và bàn không tự
    đóng. Muốn chặn thì thêm một luật, chẳng hạn "bị chuyển quyền chủ bàn mấy lần liên tiếp vì không bắt đầu thì rời bàn".

**Hai câu chữ mới người chơi sẽ đọc — xin chủ dự án xem chữ** (sửa thoải mái):

- Bàn đóng vì sự cố, với người không có ván nào đang dở (hoặc chỉ ngồi xem):
  *"Bàn đã đóng do sự cố máy chủ. Mời bạn chọn bàn khác."*
- Ván bị huỷ trước khi chia vì có người mất kết nối — **đã viết lại** (2026-10-10):
  *"Một ván trước đó chưa kịp chia bài đã được huỷ vì có người chơi mất kết nối. Khoản tiền giữ cho ván đó đã được hoàn
  lại đầy đủ."*
  ~~*"Ván vừa rồi chưa kịp chia thì đã được huỷ vì có người chơi mất kết nối. Tiền của bạn đã được hoàn lại đầy đủ."*~~
  Vì sao đổi: bàn không đóng sau lần huỷ này, người chơi ngồi lại chơi tiếp, và câu báo chỉ hiện khi họ **về sảnh** — có
  khi sau hai mươi ván. Lúc đó "ván vừa rồi" là ván họ vừa chơi thật (có thể vừa thua), và "tiền của bạn đã được hoàn"
  nghe như ván ấy được hoàn. Câu mới đúng bất kể đọc lúc nào: nó nói về **một ván trước đó**, và về **khoản tiền giữ
  cho ván đó**.

**Ba câu chữ nữa — xin chủ dự án xem chữ** (2026-10-10; sửa thoải mái):

- **Mới** — rời bàn vì ẩn tab quá lâu lúc bàn đang chờ (điều 24):
  *"Bạn đã rời bàn vì không hoạt động."*
- **Sửa** — sự cố hiếm, máy chủ chưa biết chắc ván đã được trả tiền hay chưa (điều 20):
  *"Ván vừa rồi đang được kiểm tra. Khoản tiền giữ của ván (nếu còn) sẽ được xử lý sau khi kiểm tra xong."*
  ~~*"Ván vừa rồi đang được kiểm tra. Khoản tiền giữ của ván sẽ được xử lý sau khi kiểm tra xong."*~~
  Vì sao thêm "(nếu còn)": có khi kiểm lại thì ván **đã** được trả tiền đúng, hoặc tiền **chưa từng** bị giữ — lúc đó
  câu cũ là một lời hứa treo mãi về một khoản không còn. Câu này cũng cố ý không có chữ "hoàn": nó được nói khi chưa có
  khoản nào được hoàn.
- **Sửa** — bấm ô mức cược khi tài khoản còn một khoản tiền bàn chưa xong (điều 15):
  *"Tài khoản của bạn có một khoản tiền bàn đang được xử lý. Vui lòng thử lại sau ít phút; nếu vẫn chưa vào được bàn,
  hãy liên hệ hỗ trợ."*
  ~~*"Tài khoản của bạn có một khoản tiền bàn đang chờ xử lý. Vui lòng liên hệ hỗ trợ."*~~
  Vì sao đổi: phần lớn các lần câu này hiện là trong khoảng một phút hệ thống tự kiểm lại ván của điều 20 — tự hết,
  không cần gọi hỗ trợ; chỉ khi kéo dài mới là lỗi thật.

---

## Phụ lục cho câu 4 — đủ 14 mặc định

1. Heo còn trên tay: vừa tính là một lá, vừa bị phạt.
2. Bị đút 3 bích: gấp đôi số lá còn lại, không gấp đôi tiền phạt.
3. "Hàng" (ba đôi thông, tứ quý, tứ đôi thông) còn trên tay người thua: bài được chia thành các bộ sao cho tiền phạt nhiều nhất,
   mỗi lá chỉ thuộc một bộ.
4. Tứ quý heo trên tay: phạt bốn con heo và phạt thêm một tứ quý.
5. Cóng: 26 lá thay cho 13 lá đang cầm (không cộng thêm 13).
6. Cóng mà bị đút 3 bích: 26 thành 52.
7. Ăn trắng: mỗi người thua 26 lá, không xét heo hay hàng trên tay.
8. Không có mức trần cho số tiền thua một ván; thay vào đó phải có 100 lần mức cược mới được ngồi (đã chốt).
9. Hai người cùng ăn trắng: kiểu đứng trước trong danh sách của bảng luật thắng; cùng kiểu thì người đi trước thắng.
10. Thứ tự các kiểu ăn trắng ở "ván khác": tứ quý heo, sáu đôi thông, năm đôi thông, sáu đôi, sảnh rồng, đồng chất.
11. "Ván khởi đầu" là ván đầu tiên của một bàn kể từ khi bàn được mở.
12. Sáu đôi: một tứ quý được tính là hai đôi.
13. Ba đôi thông có 3 bích: phải là đôi 3, đôi 4, đôi 5, và con 3 bích nằm trong đôi 3.
14. Ba kiểu mà game có sẵn hình nhưng bảng luật không ghi (hai tứ quý; tứ đôi thông có 3 bích; sảnh rồng đồng hoa): không tính
    là ăn trắng.
