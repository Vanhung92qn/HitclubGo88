# Ảnh Bắn Cá — nguồn trong client
Ngày: 2026-11-11 · Trạng thái: 🟢 HIỆN HÀNH — 21 ảnh chép nguyên byte từ client cho các trang admin Bắn Cá (`src/BanCaParts.tsx`,
`src/banca.css`): bảng hệ số cá và 20 ảnh đại diện người chơi; nguồn, cỡ, sha256.

- **Nguồn**: repo client `C:\SourceCode\Client`; đường dẫn nguồn tính từ `Client/assets/`. PNG nền trong suốt.
- **Chép nguyên byte, chỉ đổi tên**: sha256 dưới đây = sha256 tệp nguồn (đã băm lại bản chép, khớp).
- **Cách dùng**: trang Info "Hệ số cá" của game (5 nhóm: Cá nhỏ, Cá vừa, Cá to, Cá ngẫu nhiên, Cá đặc biệt — cá đầu đàn); trang admin cắt
  từng ô 128 × 102 bằng `background-position` (toạ độ góc trái trên từng ô đo trên chính ảnh, ghi ở `FISH` của `BanCaParts.tsx`) để làm biểu
  tượng loại cá (`Games.BanCa.FishKinds`). Mực Laser, Cá Bom, Vua Cá, Rồng, Thiềm Thừ không có ô trên ảnh này: trang vẽ huy hiệu chữ.
- **Ảnh đại diện**: `avatars/avatar_NN.png`, NN = |id mod 20| + 1 — quy tắc server chọn ảnh theo id người chơi
  (`Platform.GameHost/Realtime/Avatars.cs`); trang admin tính đúng như vậy.

| Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|
| `fish.png` | `cc30-fish4-1993/1_Data_MultiLang/vi/Sprites/BigImages/Info/Info_HSC.png` | 786×1360 | 447.585 | Bảng hệ số cá của popup thông tin trong game (32 ô cá, mỗi ô có hệ số). | `d77f67efff10a4ff619f722428e326e2a605dab376ce1206cf7efc3a8980dc78` |
| `avatars/avatar_01.png` | `superdragonball/data/sprites/avatar/avatar_01.png` | 150×150 | 28.321 | Ảnh đại diện 1 của người chơi. | `fc5e16796ef6909ff560dbb82dcdabe3d66d33685eb3a121616a2d4d587a95c1` |
| `avatars/avatar_02.png` | `superdragonball/data/sprites/avatar/avatar_02.png` | 150×150 | 28.345 | Ảnh đại diện 2 của người chơi. | `87982d1693d36708522f122de567b07e1893ddb95d36251b503f9b7520f5c720` |
| `avatars/avatar_03.png` | `superdragonball/data/sprites/avatar/avatar_03.png` | 150×150 | 24.497 | Ảnh đại diện 3 của người chơi. | `9b49d8b237cd9be5a2507c15be75beb2d6119ee4f15fde2c55577352af59e69d` |
| `avatars/avatar_04.png` | `superdragonball/data/sprites/avatar/avatar_04.png` | 150×150 | 27.281 | Ảnh đại diện 4 của người chơi. | `3cebe87bd130673ae3df5b1a861d3a27e303bf50b1453fe518a2e8b145d89f81` |
| `avatars/avatar_05.png` | `superdragonball/data/sprites/avatar/avatar_05.png` | 150×150 | 29.736 | Ảnh đại diện 5 của người chơi. | `1aa1da9634a735814a0d12ef5ea650c6697003838a80f2d3c904e3439acd3f1a` |
| `avatars/avatar_06.png` | `superdragonball/data/sprites/avatar/avatar_06.png` | 150×150 | 26.268 | Ảnh đại diện 6 của người chơi. | `fdf8bf290f22731c4d5d4ea3602abeec65a91ad727c98976cac4d5a7a81cefa2` |
| `avatars/avatar_07.png` | `superdragonball/data/sprites/avatar/avatar_07.png` | 150×150 | 28.043 | Ảnh đại diện 7 của người chơi. | `808828cbaab9d1b5194f9a3f80ab82d6477222120d345d0db0b9fda67e9839f0` |
| `avatars/avatar_08.png` | `superdragonball/data/sprites/avatar/avatar_08.png` | 150×150 | 32.339 | Ảnh đại diện 8 của người chơi. | `4c42e084717c5b839f029ddef053472ccc6eb66e72809eb133d7114ba74d608f` |
| `avatars/avatar_09.png` | `superdragonball/data/sprites/avatar/avatar_09.png` | 150×150 | 26.647 | Ảnh đại diện 9 của người chơi. | `0f43bc5879b4f9ca7ed991e7dcaeb9d99e899150417b1d5df2da5f4e6727cbb3` |
| `avatars/avatar_10.png` | `superdragonball/data/sprites/avatar/avatar_10.png` | 150×150 | 28.797 | Ảnh đại diện 10 của người chơi. | `3fc5f966e9a14b2c5d162862c626f26cea6297ed076d0dfef9f14b68e29575b2` |
| `avatars/avatar_11.png` | `superdragonball/data/sprites/avatar/avatar_11.png` | 150×150 | 29.230 | Ảnh đại diện 11 của người chơi. | `1b2922c1e8720c944c03e6b963cc295aa3eb1188c245c4fdc92005b2dfab3799` |
| `avatars/avatar_12.png` | `superdragonball/data/sprites/avatar/avatar_12.png` | 150×150 | 36.312 | Ảnh đại diện 12 của người chơi. | `9cab452cd836cb7c1c3be431c06d2940d9cec4dc1cc31958ad016cf98721c8c4` |
| `avatars/avatar_13.png` | `superdragonball/data/sprites/avatar/avatar_13.png` | 150×150 | 29.323 | Ảnh đại diện 13 của người chơi. | `7f133adc661ecdfe6175316304fde76347fa594dd860e75626005ab91056c052` |
| `avatars/avatar_14.png` | `superdragonball/data/sprites/avatar/avatar_14.png` | 150×150 | 36.812 | Ảnh đại diện 14 của người chơi. | `039bad183373716d5c251411ca230720869a45eff28e700ea510419cb03135dc` |
| `avatars/avatar_15.png` | `superdragonball/data/sprites/avatar/avatar_15.png` | 150×150 | 31.122 | Ảnh đại diện 15 của người chơi. | `ef0ba566ecb099efee101561c9fe68751deb529d1897ec4be90c1c4db0380600` |
| `avatars/avatar_16.png` | `superdragonball/data/sprites/avatar/avatar_16.png` | 150×150 | 33.841 | Ảnh đại diện 16 của người chơi. | `05cdbcb1627db8f4352fa447029590d87e5b9c3b3bd4398ec1047c13900a7d5d` |
| `avatars/avatar_17.png` | `superdragonball/data/sprites/avatar/avatar_17.png` | 150×150 | 24.692 | Ảnh đại diện 17 của người chơi. | `4f2286fbf567542dfae130e1a7ad0c3bcf04f3bee6cfacabf0e1611982c3e54e` |
| `avatars/avatar_18.png` | `superdragonball/data/sprites/avatar/avatar_18.png` | 150×150 | 35.782 | Ảnh đại diện 18 của người chơi. | `f75471f4bd12994a37386ed771ab8385011e3cbace53fb641f1148fbd0d1f730` |
| `avatars/avatar_19.png` | `superdragonball/data/sprites/avatar/avatar_19.png` | 150×150 | 35.532 | Ảnh đại diện 19 của người chơi. | `34f11e4f56718dfb41a8884ec29d17d3ebf5c9ecc1567e92e85adcb3b35f09fd` |
| `avatars/avatar_20.png` | `superdragonball/data/sprites/avatar/avatar_20.png` | 150×150 | 37.827 | Ảnh đại diện 20 của người chơi. | `800b2107cd1e9817b9f2d0717ba665a16f06a0b702b99bdfe6b0d9e024e0aafc` |
