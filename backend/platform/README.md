# platform — nền tảng dùng chung

Ngày: 2026-12-15 · Trạng thái: HIỆN HÀNH — chỗ của mã mọi dòng sản phẩm dùng chung: sổ cái và đường tiền, khung đối soát, tài khoản,
vỏ admin, bảo trì, Live, khung host.

- Kế hoạch, ranh giới, bản đồ mã: `docs/KE-HOACH-TAI-CAU-TRUC.md` (§2, §3).
- Tới bước B5, mã chung vẫn ở `backend/src`, `backend/tests`, `backend/tools` và được tính là của platform.
- Platform không biết dòng nào: không tham chiếu `backend/sunwin` hay `backend/hitclubgo88`, không dùng namespace `Sunwin` hay
  `HitclubGo88`. Bài chặn: `LineBoundaryTests` (`backend/tests/Platform.Architecture.Tests`).
- Platform đổi theo kiểu thêm (`CLAUDE.md` §9).
