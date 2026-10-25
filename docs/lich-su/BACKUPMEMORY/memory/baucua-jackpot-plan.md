---
name: baucua-jackpot-plan
description: "Hũ Bầu Cua 16+12 = MÔ HÌNH A (chỉ nổ khi admin set) — ✅ LIVE prod 3641be8d 2026-10-22 (cùng Tứ Linh; chủ ra lệnh, không test, chủ tự thử nổ); nhánh baucua/jackpot-main c95ad09b; lệnh jackpot-pop/-status; đọc hũ không giữ ván (1 s); 317 sảnh để ngoài; bẫy commit-msg cũ"
metadata:
  node_type: memory
  type: project
  originSessionId: 7886fbbe-68ff-4bd3-8960-a5eca3d5cd66
  modified: 2026-10-21T20:33:50.419Z
---

✅ **LIVE 2026-10-22:** main = prod = 3641be8d (lead gộp c95ad09b + Tứ Linh của server-39, deploy một lần); migrator exit 0;
`jackpot-status 16` on 40.164.515 (mầm 40tr, 650 bps, trần 200tr), `12` on 5.110.045 (mầm 5tr, trần 50tr); 0 Error/Critical,
reconcile sạch, game-probe 7/7. Bước kế: chủ dự án tự thử nổ trên prod.

🔴 **2026-10-22 — VÀO MAIN:** chủ dự án (nói với lead, server-39 và trong phiên này) ra lệnh gộp main + deploy, "không cần test, tôi
sẽ là người test, server xu ảo". Rebase vào nhánh MỚI `baucua/jackpot-main` (để nguyên `baucua/jackpot` vì server-39 đã gộp commit
cũ) trên main 46994a69, đỉnh **c95ad09b**: + 4deeca9b (điều kiện lead: đọc tiền hũ/lần nổ trong vòng kể hạn 1 s
`BauCuaJackpot.ReadBudget`, lỗi ⇒ kể ván không 206, đồng hồ giữ số cũ, log ≤1/10 s; test gateway thu hồi SELECT
jackpot_share/jackpot_pool), 76b9d57b (test tem migration — server-39 phát hiện), c95ad09b docs + NHAT-KY. server-39 chồng Tứ Linh lên
c95ad09b; lead gộp + deploy CẢ HAI một lần. Kiểm trước khi chủ miễn test: game host 326/326, sổ cái 75 (1 đỏ đã sửa), build
Debug + Release sạch. 317 sảnh để ngoài (lead: Realtime, chưa dựng). Gộp với main: xung đột LiveMigrationTests (tem hũ GIỮA
PlayerLabel và LobbyAccount — sửa cả test "tem cũ hơn vẫn treo"), lệnh worker + LABEL + test_worker_commands (git tự gộp số lớp ra 20,
đúng 22), LobbyEndpoints (dạng Session của main + PublicJackpots).

Chủ dự án 2026-10-18 giao hoàn thiện hũ Bầu Cua Lộc Thú (gid 16) + thường (gid 12). 🔴 **CHỐT CUỐI (chủ nói thẳng): MÔ HÌNH A của
`docs/THIET-KE-HU.md` — KHÔNG tự nổ, CHỈ nổ khi admin set, "bám tài liệu"** ([[jackpot-hu-design]] = bản tóm). Mô hình B (nổ tự
nhiên, agent đề xuất) bị chủ BÁC — không game nào dùng.

**Luật nổ (client in sẵn):** 16 — 3 xí ngầu trong bát + 2 cuộn minislot cùng một con (5 giống nhau); 12 — 3 xí ngầu giống nhau.
Nổ cửa con đó. Dây client đủ chi tiết `file:dòng`: `docs/HOP-DONG-BAU-CUA.md` §10.

**3 chốt an toàn (agent đề, chủ duyệt):** (1) hũ chạy chỉ khi `Identity:RegistrationOpen` = false (thiếu/mở ⇒ TẮT —
`JackpotSwitch`); (2) worker `create-account` từ chối (mã 2) khi hũ chạy, trừ `--owner-account`; (3) cổng Chặt kiểm HAI lần: lúc
đặt lệnh (đã có cược ví ⇒ huỷ ngay) và trong giao dịch KHOÁ ván sau FOR UPDATE (cược ví lọt vào / không ai của bàn ảo cược cửa đó
⇒ huỷ). Nổ = kết quả ván đặt theo mẫu lúc khoá; trigger V032 là ngoại lệ HẸP duy nhất của GAM02; suất chia tên kind 3 đã hiện ở cửa
— chỉ hiển thị, không sổ cái; hũ về mầm. Số (V032, runtime không đổi được): 16 = mầm 40tr / 650 bps tổng cược ván / trần 200tr; 12
= 5tr / 650 / 50tr.

**Nhánh `baucua/jackpot`** (worktree `C:\SourceCode-baucua`, trên main c9ddf8ef — main chỉ có bảng docs): cc041703 docs ·
60de23a7 lõi chung + DB V031/V032 (server-39 dựa vào, 🔴 KHÔNG viết lại ≤ 60de23a) · 710349ac host (cuộn RNG lúc mở, khoá quyết
lệnh, 207/206/10000/1963) · 027ce785 lệnh worker + api `jackpot/all` (đọc pool) + `fetchCardGameJackpot` (MỌI suất: client CỘNG
`jackpotWin` ra cột Tiền Hũ, chi tiết 25 dòng) + compose `Jackpot__Games__16/12__Enabled: "true"` · d82bd4be docs. Test cục bộ
pg-test xanh; Release sạch. CHƯA merge/push/deploy.

🔴 **Deploy:** lead (server-2d) KHÔNG gộp mã mô hình A vào main, kể cả đồng hồ; `tools/vps.sh deploy` chỉ deploy main ⇒ muốn lên
production là quyết định RIÊNG của chủ dự án (ví dụ chủ cho phép gộp nhánh vào main). Đừng tự gộp.

🔴 **MỘT nhánh cho chủ (chốt với server-39, 18/10): `xocdia/jackpot`** = tập cha (lõi + Bầu Cua + Tứ Linh; gộp 759f63c9 của
027ce785, rồi 09efed45 Tứ Linh). server-39 là người gộp DUY NHẤT: mỗi commit mới trên `baucua/jackpot` ⇒ nhắn họ hash để họ gộp;
KHÔNG gộp ngược `xocdia/jackpot` vào `baucua/jackpot`. d82bd4be đã gộp ⇒ đỉnh `xocdia/jackpot` = aa690ff2 (18/10), chứa đủ mọi
commit Bầu Cua. Khi gộp main vào đó sau `maint/close-game` (server-b8, đóng game bảo trì, sửa `BauCuaClassicNarrator.cs`): thứ tự
khung phải là 1104 → 206 → Closing (Tứ Linh: 908 → 206/207 → Closing) — server-39 đã nhận. Gộp thử (merge-tree 18/10, main
3091b0c7 × xocdia/jackpot): narrator SẠCH; xung đột `LobbyEndpoints.cs` (main đổi `SaAnswer` sang `Func<Session,…>` + GameHistory
⇒ thêm `PublicJackpots` + nhánh `fetchCardGameJackpot`), `LiveMigrationTests.cs` (danh sách theo ID EF: …XocDiaChatGameNamed,
BackofficeAuth, PlayerLabel, Jackpot, BauCuaJackpot, XocDiaJackpot, LobbyAccount, GameSwitchAdmin), `NHAT-KY.md`. Migration hũ
(V031–V033, ID 20261018200000–200200) chạy SAU LobbyAccount/GameSwitchAdmin trên prod: EF nhận ID cũ còn treo; V030/V034–V036 không
đụng đối tượng hũ ⇒ an toàn.

**Vận hành** (`docs/VAN-HANH.md` §20): `docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-pop 16 --gate 4 --by <tên>
[--note …]` (cửa 0 Nai, 1 Bầu, 2 Gà, 3 Cá, 4 Cua, 5 Tôm; áp ván đang nhận cược; chờ quyết ≤ 90 s; mỗi ván một lệnh; Lộc Thú chỉ ván
có cuộn lưu sẵn) và `jackpot-status <gid>`. Một dòng JSON; mã thoát 0 nổ / 3 không có hũ (hoặc tắt) / 4 không chạy được / 5 bị từ
chối-huỷ / 6 chưa quyết.

**Chưa làm:** 317 trên socket sảnh (icon sảnh chạy số khi đang ở sảnh) — nằm TRONG cổng socket dùng chung
`Platform.GameHost/Realtime` (đường dẫn bảo vệ, `tools/protected_paths.py`) ⇒ lead 18/10: thuộc tính năng mô hình A, lead không
duyệt, ở lại nhánh — CHỦ quyết có làm không; tới lúc đó icon sảnh = số lúc tải trang. Cổng Linh hoạt, nút "nổ demo" (tuỳ chọn).

**Xóc Đĩa Tứ Linh (server-39):** cùng lõi; `XocDiaJackpotAsker` gắn ở `JackpotPopCommand.cs:31` (danh sách askers) khi họ gộp nhánh
này vào `xocdia/jackpot`; họ thêm `Jackpot__Games__14__Enabled` ⇒ test `BauCuaLocThuComposeTests.Jackpot.cs` (On == [12, 16]) phải
sửa thành [12, 14, 16].

**Bẫy đã dính (phiên này):**
- 🔴 `commit-msg.txt` trong scratchpad còn từ commit CŨ; Write lỗi "chưa Read" ⇒ `git commit -F` lấy tin nhắn cũ. Sau commit LUÔN
  xem `git log -1`; chỉ amend đỉnh chưa ai lấy (kiểm cây không đổi).
- JSON lệnh vận hành phải `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` (như GameCommands/SlotCommands), không thì tiếng Việt
  in thành `\uXXXX`.
- Chạy test: gọi thẳng exe `tests/<P>/bin/Debug/net10.0/<P>.exe -class <FQN> -method <FQN>` (không `--filter-class`); đặt
  `PLATFORM_REQUIRE_DATABASE=1` kẻo test DB bỏ qua im lặng.
- `tools/test_migrator_drill.py` đỏ 10/11 trên máy Windows này cả ở bản sạch (môi trường); `test_load_chaos` cần timeout > 300 s.
