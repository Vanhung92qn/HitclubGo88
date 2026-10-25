---
name: feedback-review-moderation
description: "Soát đối kháng VỪA PHẢI: 1–2 vòng, chỉ thứ cần thiết (tiền / chặn triển khai); lỗi nhỏ không chặn triển khai và không soát lại bản sửa của nó — chủ dự án nói 2026-10-10 sau khi thấy dính vòng lặp soát"
metadata:
  node_type: memory
  type: feedback
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-17T10:20:56.997Z
---

Soát đối kháng (agent chỉ-đọc cố phá bản vá) phải **vừa phải**: **1–2 vòng** cho mỗi hạng mục, soi **những thứ cần
thiết** (đường tiền, thứ có thể chặn triển khai). Vòng 1–2 mà đúng là **xong** — không mở vòng 3, 4, 5.

Nguyên văn chủ dự án (2026-10-10, sau một ngày hệ mới [[he-moi-sourcecode]] chạy tới vòng soát 5 của Tài Xỉu):
"Soát đối kháng vừa thôi … cơ bản thôi, những cái cần thiết, còn những cái nó có thể đúng rồi không cần test đi test
lại nhiều, cơ bản soát đối kháng 1–2 lần nếu đúng là được rồi. Chứ thấy bạn đang dính vào vòng lặp test soát đối kháng
kĩ quá, nếu như vậy thì xây backend biết bao giờ mới xong."

**Why:** phần tiền của Tài Xỉu đã hội tụ từ hai vòng trước mà tôi vẫn lặp tiếp cho chat, câu chữ thông báo, lệnh vận
hành và đòi tất cả sạch trước khi triển khai; mỗi vòng soát sinh lượt sửa, lượt sửa lại bị soát — một ngày trôi qua
không triển khai được gì, chủ dự án không có bản để test và backend không tiến. Trước đó chủ dự án đã khen "đi chậm mà
chắc" ([[feedback-evidence-based-pushback]]) — lời đó vẫn đúng cho ĐƯỜNG TIỀN lần đầu, không phải giấy phép lặp vô hạn.

**How to apply (cách tôi hiểu, là diễn giải của tôi):**
- Điểm dừng triển khai: một vòng soát không còn tìm ra lỗi **làm sai tiền** ⇒ xin phép triển khai. Lỗi còn lại ghi sổ,
  đi lần triển khai sau.
- Mỗi hạng mục mới: **một** vòng soát sau khi viết xong; vòng thứ hai CHỈ khi vòng một có lỗi mức cao trên đường tiền
  và chỉ đọc đúng bản sửa đó. Bản sửa của lỗi vừa/nhỏ: gộp bằng test, KHÔNG soát lại.
- Giao việc sửa: làm lỗi cao + vừa; lỗi nhỏ gom lại, làm khi tiện, không thành một lượt riêng có soát.
- Không đòi mọi câu chữ / test "chứng minh ít hơn tên của nó" phải sạch trước khi đi tiếp.
- Vẫn giữ: test đỏ trước khi sửa lỗi tiền, chạy bộ test đầy đủ trước khi gộp, xin phép mỗi lần triển khai. Đây là thứ rẻ; vòng soát lặp mới là thứ đắt.
- 🔴 **CẬP NHẬT 2026-10-17:** KHÔNG còn dùng staging. Deploy thẳng production (`--without-staging`); chủ dự án tự test tay sau deploy. Xem [[feedback-direct-deploy-lab]].
- Song song: giữ đúng 3–4 agent như [[feedback-parallel-agents]] (hôm đó tôi chạy 6, máy quá tải, test đỏ giả).
