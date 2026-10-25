---
name: windows-vps-script-traps
description: Bẫy công cụ khi sửa repo từ Windows và chạy script trên VPS — Python write_text ra CRLF; docker exec -i nuốt phần còn lại của script đưa qua stdin
metadata:
  node_type: memory
  type: feedback
  originSessionId: 1ce5c3e6-e75e-40e0-9509-8d220117ec87
  modified: 2026-10-12T21:15:39.476Z
---

Hai bẫy gặp 2026-10-13 ở hệ mới [[he-moi-sourcecode]], cả hai im lặng:

1. **`pathlib.Path.write_text` trên Windows đổi `\n` thành CRLF.** 12 tệp sửa bằng script Python thành CRLF, kể cả `backend/Dockerfile` (bash trên Linux gãy). `Platform.Architecture.Tests.RepositoryHygieneTests` bắt được.
   **How to apply:** sửa tệp bằng Python thì `read_bytes`/`write_bytes` (hoặc `newline="\n"`); trước commit chạy Architecture.Tests hoặc kiểm `b'\r' in bytes`.

2. **`ssh host 'bash -s' < script.sh` + một `docker exec -i …` KHÔNG có heredoc riêng ⇒ lệnh docker nuốt phần còn lại của script từ stdin** ⇒ bash thấy EOF, dừng im lặng, `ssh` vẫn exit 0 (lần đổi tên bot đầu tiên: chỉ chạy phần "BEFORE", lệnh đổi tên KHÔNG chạy).
   **How to apply:** `scp` script lên VPS rồi `bash file`; chỉ dùng `-i` khi có heredoc; lệnh không cần stdin thêm `</dev/null`; script luôn in một dòng mốc cuối cùng để biết nó chạy hết.

**Why:** cả hai trông như "xong" (exit 0) nhưng sai — chỉ thấy khi kiểm hiện vật (test vệ sinh repo, dòng in cuối script).

- 🔴 Dừng tiến trình trên VPS (kể cả lượt CI của chính mình) bị auto mode chặn ("Interfere With Workloads") — KHÔNG tìm cách khác. TaskStop chỉ giết ssh cục bộ; tiến trình CI ở xa vẫn chạy tới hết. Cần CI cho commit mới ⇒ xếp hàng cùng slot (`tools/vps.sh test` tự chờ khoá slot; mỗi lượt đẩy ref riêng `ci/<slot>/<sha>-<giờ>-<pid>` nên an toàn).
- **`sed -i` của Git Bash viết lại CẢ tệp CRLF thành LF** (2026-10-16, tệp nhớ he-moi-sourcecode.md 506 dòng), không báo gì. Tệp CRLF thì sửa bằng Python `read_bytes`/`write_bytes`, rồi đếm CRLF so với LF.
