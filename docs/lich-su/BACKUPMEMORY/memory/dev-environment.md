---
name: dev-environment
description: "Toolchain & editor/workflow setup on the C:\\Server VPS (Cursor, GitHub, Chocolatey, installed CLIs)"
metadata: 
  node_type: memory
  type: project
  originSessionId: ab156995-b09f-4bcc-bba0-5636ecfeb7cc
---

VPS môi trường dev (Windows Server 2019, working dir `C:\Server`):

- Editor: **Cursor** (không phải VSCode). CLI là `cursor` (đã có trên PATH tại `C:\Program Files\cursor\resources\app\bin\cursor.cmd`). Extension cài giống VSCode.
- Quản lý dự án qua **GitHub** (user xác nhận 2026-05-30).
- Package manager: **Chocolatey** đã cài (`choco install <pkg> -y`).
- Đã cài 2026-05-30 qua choco: `git` 2.54.0 (`C:\Program Files\Git`), `nodejs-lts` (node v24.16.0 / npm 11.13.0, `C:\Program Files\nodejs`), `gh` (GitHub CLI) 2.93.0 (`C:\Program Files\GitHub CLI\gh.exe`).
- Có sẵn từ trước: `dotnet` 9.0.314, `sqlcmd` (ODBC 170), SSMS, VS2022 + MSBuild.
- Sau khi choco cài tool mới: PATH chỉ cập nhật ở terminal MỚI (hoặc `refreshenv`). Trong session cũ phải gọi full path.

## Git/GitHub (đã setup 2026-05-30)
- Repo: **https://github.com/Vanhung92qn/SumClub** (PRIVATE), branch `main`, remote `origin`.
- `C:\Server` đã `git init`; `.gitignore` loại bin/obj/packages + Cocos library/temp (3.65GB artifact không lên). Source ~10MB / 9329 file.
- **Web.config ĐƯỢC giữ trong repo** theo yêu cầu user (repo private; chấp nhận có SQL credential `sa`/`@A123456`). User xác nhận "lộ cũng không sao".
- `gh` đã auth, token lưu trong **keyring** của gh (scope full: repo/admin/workflow...). `gh auth setup-git` đã chạy => git dùng gh làm credential helper. **Push/pull KHÔNG cần nhập token lại.**
- Lưu ý PowerShell 5.1: `gh auth login --with-token` lỗi nếu pipe string trực tiếp (thêm ký tự thừa). Phải ghi token ra file UTF-8 no-BOM rồi `cmd /c "gh ... --with-token < file"`.
- git config global: user `Vanhung92qn` / `vanhung92qn.vn@gmail.com`, `core.autocrlf=true`, `safe.directory=C:/Server`.
