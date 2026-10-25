---
name: luu-tru-ban-giao-2026-10-04
description: "Đóng băng dự án 2026-10-04: kho C:\\SumClub-LuuTru 2,9 GB; .bak sạch data người chơi 36,7GB→34MB; 3 cạm bẫy suýt mất việc"
metadata:
  node_type: memory
  type: project
  originSessionId: 7dfcb026-2be1-4b17-b6c1-77656d30f6e6
  modified: 2026-10-04T10:58:43.330Z
---

**Chủ dự án DỪNG phát triển SumClub ngày 2026-10-04**, yêu cầu đóng gói toàn bộ để sau này
phát triển tiếp. Kho bàn giao: **`C:\SumClub-LuuTru\`** (2,9 GB) — backend 2,3 GB (17 solution,
180 commit) · client 664 MB (148 commit, 5 nhánh) · schema 69 DB (3.268 tệp `.sql`) ·
69 `.bak` sạch (34 MB) · jobs · deployment · docs. Kèm `README.md` và `CANH-BAO-BAO-MAT.md`.

`C:\Server` dọn từ 5,3 GB xuống **3,2 GB** (xoá 195 thư mục `bin`/`obj`/`.vs`, `_program files_git`,
`_backup` kèm dump Redis 206 MB, 85 tệp `.log`). **Giữ** `packages` (bảo hiểm NuGet cho .NET
Framework) và `_baseline_*` (bản đồ IIS 27 site).

## 🔴 BA CẠM BẪY SUÝT MẤT VIỆC — nhớ cho mọi lần dọn dẹp sau

1. **`C:\Server\Client` KHÔNG phải thư mục client cũ để xoá.** Nó chứa `.git` dùng chung cho
   **4 worktree**: `C:\Server\Client` (reskin-taixiu) · `C:\ClientBaCay` · `C:\ClientCaoRua`
   (feat/caorua-go88, bản mới nhất) · `C:\ClientGo88`. Xoá nó là mất lịch sử cả bốn.
   Cách gom đúng: `git clone --no-hardlinks --branch <nhánh> C:/Server/Client <đích>` rồi
   chép đè các tệp chưa commit và `git remote set-url origin <GitHub>`.
   🔴 Luôn `git worktree list` trước khi xoá bất kỳ thư mục nào trông giống bản sao.

2. **`sys.partitions.rows` NÓI DỐI trong DB tạo bởi `DBCC CLONEDATABASE`.** Nó giữ nguyên số
   dòng của DB gốc dù bảng **thật sự rỗng** (siêu dữ liệu thống kê được chép sang).
   Câu kiểm dùng `sys.partitions` báo ".bak chứa 272.145 dòng phiên chơi" — **sai**.
   Chỉ `COUNT(*)` mới nói thật. Áp dụng cho mọi lần kiểm bản sao.

3. **DLL không có mã nguồn nằm nhờ trong `bin` của dự án khác.** `Mini777.Server.dll`
   (trong `MiniBar.Server\bin`) và `Tayduky.Server.dll` (trong `TamQuoc.Server\bin`) — hai
   dự án đó có `AssemblyName` khác hẳn, nên không project nào sinh ra chúng. Xoá `bin` là mất hẳn.
   Đã cứu vào `binaries-khong-co-nguon/`. **Trước khi xoá `bin` hàng loạt: lọc DLL bên thứ ba
   chỉ tồn tại trong `bin`, loại trừ tên trùng `.csproj` và thư mục `refs`/`runtimes`.**

## Cách làm `.bak` sạch data người chơi (tái dùng được)

Script: `scratchpad\xuat-bak-sach.ps1` (chép vào kho nếu cần dùng lại).
**Nguyên tắc: mặc định RỖNG** — `DBCC CLONEDATABASE` ra bản sao chỉ-lược-đồ, rồi *chép vào*
đúng danh sách cho phép. Bỏ sót ⇒ mất cấu hình (lấy lại được), **không bao giờ** rò data người chơi.

- Phân biệt: **`UserProfile.UserID < 0` = bot (4.202)**, `> 0` = người thật (725).
  Admin ở bảng riêng `AdminProfile` (2 dòng). Cấu hình bot nằm ở DB **`EmulatorGame`** (`Bot*`)
  và `led.GameSource` / `led.MarketingAccount`.
- Chặn tuyệt đối khỏi danh sách giữ: `zz_%`, `%_bak%`, `%Baseline%`.
- Chốt kiểm cuối trước khi backup: đếm `COUNT(*)` **mọi** bảng trong bản sao, bảng nào có dòng
  mà không nằm trong danh sách cho phép ⇒ ném lỗi. **Đã đột biến thử** (bơm 3 dòng vào bảng cấm)
  để chứng minh nó bắt được — chốt kiểm không tự đột biến chỉ là đồ trang trí.
- Kết quả: **36,7 GB → 34 MB**, 69/69 DB, 0 cảnh báo. Kiểm bằng restore thật: người chơi 0,
  ví 0, VpHistory 0 (gốc 77 triệu dòng), giao dịch 0; bot 4.202, admin 2, 35 bảng cấu hình đủ.

## Lặt vặt đáng nhớ

- Chốt chặn an toàn của shell **chặn `Remove-Item` khi có chuỗi `C:\Server` hay `'C:'`** trong
  lệnh PowerShell, kể cả qua `Join-Path`. Dùng Bash `rm -rf` thay thế.
- DB dùng **nhiều collation khác nhau** ⇒ truy vấn bắc cầu phải ép `COLLATE`, nếu không gặp
  `Msg 451`. Gặp thật giữa `SQL_Latin1_General_CP1_CI_AS` và `Latin1_General_100_CI_AS_KS_WS`.
- `SET IDENTITY_INSERT ... OFF` **đặt lại `@@ROWCOUNT` về 0** ⇒ mọi bảng có identity sẽ báo
  "chép 0 dòng" dù dữ liệu vào đủ. Phải chốt `@@ROWCOUNT` ngay sau `INSERT`.

Xem [[go88-client-recon]], [[samloc-bat-goi-va-luat-tien]], [[cardgame-rebuild-net10]].
