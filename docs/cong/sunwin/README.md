# Cổng Sunwin

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — cổng đầu tiên, chạy production; mọi `HOP-DONG-*` ở `docs/` là hợp đồng dây của cổng này.

## 1. Client

- Repo git riêng (`github.com/Vanhung92qn/SoucreCode_Client`), đặt ở `Client/`; repo backend bỏ qua thư mục đó.
- Cocos Creator 3.6.3, họ client đời A (MessagePack mặc định, và JSON); `Client/_TAI_LIEU/` là công trình trinh sát có sẵn.
- Sửa client ở nguồn rồi build lại bằng quy trình tái lập được (`CLAUDE.md` §7); nhật ký vá: [`../../VA-CLIENT.md`](../../VA-CLIENT.md).

## 2. Điểm cắm backend: `Client/_TAI_LIEU/lop-client/build-templates/web-mobile/endpoints.json`

Client đã được bứng sạch URL cứng (GitHub/Bitbucket/pastebin/GitLab/FingerprintJS/cdnjs) về một tệp cấu hình duy nhất;
README của lớp client ghi: *"Gắn backend mới ở đây; KHÔNG sửa mã."* Hợp đồng gồm bốn phần:

1. **`cau-hinh/swebv363.json`** — cấu hình web client tải lúc khởi động. Khoá cấp 1: `status`, `rs_domain`, `host_domain`,
   `lp_domain`, `tracking_url`, `availableGames`, `loginConfig`, `streamUrls`. Bản mẫu: `_TAI_LIEU/mock/cau_hinh_swebv363.json`.
2. **`api100`** — tiền tố REST API. Bỏ trống thì client tự suy `https://api100.<tên miền của services.id>`.
3. **Các khoá `ws_*`** — WebSocket theo họ game: `ws_mini_binary`, `ws_xdtl`, `ws_dual`, `ws_tx_live`, `ws_xd_live`,
   `ws_xdtt_live`, `ws_bc`, `ws_bacc_live`, `ws_bacc8_live`, `ws_aviator`, `qilin_socket`, `alone_api`/`alone_ws`.
4. **Khoá Tier-2** (`<bundle>.<TRƯỜNG>`) — game của nhà cung cấp khác: `bti_games`, `evo_games`, `saba_games`, `sexy_games`,
   `via_games`, `vivo_games`, `sportbook`, `volta_*`, các `c5-*` livestream.

Khoá rỗng `""` ⇒ trỏ về `https://khong-cau-hinh.invalid/...`: game đó không kết nối được tới khi được cấu hình (hỏng thì đóng).

Máy chủ giả `_TAI_LIEU/mock/mock_p7.py` là đặc tả sống của API: `/gw/auth/authorize`, `/gw/auth/token`,
`/gameapi/public/server-time`, `/gameapi/public/history/config`, `/gameapi/public/livestream/auth-stream`, `/jackpot/all`,
`/lobby`, `/mini`, `/bundles`, `/distributor`, `/acs`, `/rules/`, `/sa/`, `/tracking`, `/ws/`.

## 3. Dây, game, stack

- Bản đồ giao thức: [`../../HOP-DONG-CLIENT-TONG-QUAN.md`](../../HOP-DONG-CLIENT-TONG-QUAN.md); rồi `HOP-DONG-*` từng game.
- Các game và gid: [`../../README.md`](../../README.md) mục 3.
- Stack production và lệnh vận hành: [`../../VAN-HANH.md`](../../VAN-HANH.md).

## 4. Sunwin ở repo riêng

Chủ dự án chốt 2026-12-16: Sunwin là một repo riêng (`Sunwin` trên GitHub, `C:\Sunwin`), dựng từ tag `sunwin-truoc-cong`. Mã Sunwin còn
nằm trong repo Hitclub/Go88 này (bản dây và game chỉ Sunwin) không chạy ở cổng nào của repo này; sẽ dọn dần.

### 4.1 Chờ cập nhật Sunwin

Lỗi đã sửa ở bản HitclubGo88 mà bản Sunwin cũng mắc, hay việc Sunwin nên nhận khi chủ nói "cập nhật Sunwin". Mỗi dòng: việc gì, commit
hay tệp, ai ghi. Lỗi làm sai tiền thì báo chủ ngay, không chờ.

| Việc | Nguồn | Ghi |
|---|---|---|
| (chưa có) | | |

### 4.2 Migration chờ Sunwin

Migration đã vào main mà database Sunwin chưa chạy. Lần cập nhật Sunwin kế sẽ chạy chúng và soát theo bảng này. Tới bước B4 của kế
hoạch tái cấu trúc, migration luồng nền từ làn cổng phải an toàn trên database Sunwin: chỉ thêm, không đổi số dư, không đổi hàng Sunwin
đang có. Phiên viết migration ghi từng cái, cùng commit.

| Migration | Làm gì trên database Sunwin | Vì sao an toàn |
|---|---|---|
| V585 `xocdia_seven_gates` | lease và công tắc 2009 (ĐÓNG); nới CHECK phòng của `game.xocdia_round` / `game.xocdia_chat` (`NOT VALID`) | chỉ nới; chưa host nào của Sunwin đăng ký 2009 |
| V605 `banca_gods` | thêm `pot_kind` (hàng cũ nhận 0) vào các bảng hũ Bắn Cá, đổi khoá chính sang `(game_id, room_kind, pot_kind)`, thêm phòng thần (phòng 4) của 2400, nạp chồng hàm admin theo hũ | không đổi số dư; prod Sunwin chưa có bàn nào ở phòng 4 (đo 15/12 11:02Z); bản mã Sunwin sau `f7abb04e` đã đọc `pot_kind` |
| V606 `banca_gods_validate` | `VALIDATE` loại thưởng 5 của `game.banca_award`, dựng chỉ mục `CONCURRENTLY` | chỉ kiểm hàng có sẵn; không khoá ghi |
| V608 `thantai_wild_pops` | 3 hũ `game.slot_pool` và công tắc (ĐÓNG) của Thần Tài 2204 | Sunwin không phục vụ 2204 |
| V609 `xocdia_seven_gates_validate` | `VALIDATE` hai CHECK V585 đã nới | hàng có sẵn đều viết theo danh sách hẹp hơn; khoá `SHARE UPDATE EXCLUSIVE`, không chặn ghi |
