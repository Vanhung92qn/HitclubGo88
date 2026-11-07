# Ảnh Sun Rồng — nguồn trong client
Ngày: 2026-11-08 · Trạng thái: 🟢 HIỆN HÀNH — 40 ảnh của Sun Rồng (gid 501) chép nguyên byte từ client cho trang admin
(`src/SunRong.tsx`); mỗi tệp: nguồn, cỡ, sha256.

- **Nguồn**: repo client `C:\SourceCode\Client`; đường dẫn nguồn tính từ `Client/assets/`. Đều là PNG nền trong suốt.
- **Chép nguyên byte, chỉ đổi tên** (`copy_sunrong_art.py` của làn): sha256 dưới đây = sha256 tệp nguồn; đã băm lại từng bản chép sau
  khi chép, khớp hết. 15 tệp đầu có từ bản 1 của trang (2026-11-06). Tổng 865.691 byte.
- **Ảnh đại diện**: server chọn theo id người chơi, `avatar_` + (|id mod 20| + 1) (`Platform.GameHost/Realtime/Avatars.cs`); client Sun
  Rồng vẽ ảnh cùng tên trong `superdragonball/data/sprites/avatar` (khung `1968`, ô `a`); trang admin tính đúng như vậy.
- **Không chép gì in thương hiệu nhà vận hành cũ** (bỏ `big/hd_sdb*.png`, `big/cover.png`).

| Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|
| `wheel.png` | `superdragonball/data/sprites/big/wheel.png` | 626×626 | 164.487 | Bánh xe 38 ô của game (ô 0 là ô Vàng dưới kim lúc bánh xe đứng yên). | `532455d677d9eae603355d99d215564765aa273fc83bc924bdb659932d3c1a35` |
| `gem_yl.png` | `superdragonball/data/sprites/gem/yl.png` | 112×111 | 3.579 | Ngọc rồng Vàng — một viên của máy hũ ba viên. | `b5f6f49aab192843603b814ca6e187a8e392e283b8dab0cdb6c89aac5c7db0f9` |
| `gem_pin.png` | `superdragonball/data/sprites/gem/pin.png` | 112×111 | 3.761 | Ngọc rồng Hồng. | `7cb2341467574286f76f73cb0bb145a285f47b23a547418da979a94015f156aa` |
| `gem_red.png` | `superdragonball/data/sprites/gem/red.png` | 112×111 | 3.770 | Ngọc rồng Đỏ. | `b35c2f28171ab31264532f478eb973854603493b0a77f470705bab504933b398` |
| `gem_pur.png` | `superdragonball/data/sprites/gem/pur.png` | 112×111 | 3.588 | Ngọc rồng Tím. | `d724cb07b97613eb9c6aa6e4e87a8abf553cfd0bdbd0fb9bf60044ba6a217f32` |
| `gem_blu.png` | `superdragonball/data/sprites/gem/blu.png` | 112×111 | 2.386 | Ngọc rồng Lam. | `ca7a4f1a62387cb1d1b333a3cd05d7ea79f20788b753a2f4442fd5b6aa2ecf8f` |
| `gem_gre.png` | `superdragonball/data/sprites/gem/gre.png` | 112×111 | 3.389 | Ngọc rồng Lục. | `2e5d21a93d7948da7182e25b0072f4cc46f5ae9fcb8144fc57f096fb1705de76` |
| `gem_whi.png` | `superdragonball/data/sprites/gem/whi.png` | 112×111 | 2.832 | Ngọc rồng Trắng. | `e172b01c66ccf4a7f65f06b910f0b7a9e9f7d3b77d242350fcec93f8a6f93b86` |
| `sc_yellow.png` | `superdragonball/data/sprites/soicau/sc_yellow.png` | 32×32 | 1.204 | Chấm soi cầu Vàng (bảng cầu của game). | `471861e1bbb01c74fdf6fbde8f06ca6d00c82ea0ee6a39db76b87a014a297984` |
| `sc_pink.png` | `superdragonball/data/sprites/soicau/sc_pink.png` | 32×32 | 1.473 | Chấm soi cầu Hồng. | `76ffa2f8e464f8a7d71f725298dcb2cdce98e09e2d828e76c13902fbf70f45bc` |
| `sc_red.png` | `superdragonball/data/sprites/soicau/sc_red.png` | 32×32 | 1.514 | Chấm soi cầu Đỏ. | `5c2fd4c3a75c10e2d183e97b514c203c549853270d6ec95788dbeaed5435d04b` |
| `sc_purple.png` | `superdragonball/data/sprites/soicau/sc_purple.png` | 32×32 | 1.013 | Chấm soi cầu Tím. | `bf811c56a7cea588993d3715c38c5b9b6095fcbf22e552389fef147f8c4189d2` |
| `sc_blue.png` | `superdragonball/data/sprites/soicau/sc_blue.png` | 32×32 | 1.287 | Chấm soi cầu Lam. | `c3b508f8667707c6042884cb40603930cb18cb97be6882551edba3102d6b346e` |
| `sc_green.png` | `superdragonball/data/sprites/soicau/sc_green.png` | 32×32 | 1.408 | Chấm soi cầu Lục. | `4f0a5f7de5a27946f8def4f05ba5b88d25775c3664c95e751506f3de962496b3` |
| `sc_white.png` | `superdragonball/data/sprites/soicau/sc_white.png` | 32×32 | 1.280 | Chấm soi cầu Trắng. | `fb7486c44844e10c28aa252149e6680c64b516e90e05e8bc423de63499cb25b0` |
| `pointer.png` | `superdragonball/data/sprites/dragonball/kim.png` | 78×114 | 4.920 | Kim chỉ của bánh xe (đỉnh bánh xe). | `f48207f219360949a63fd74760c9fc5db30007fa4270b02af1eb3aa45564f0d5` |
| `eggs.png` | `superdragonball/data/sprites/UI/eggs.png` | 538×84 | 27.222 | Bảy trứng rồng — nút cược bảy màu của game, một tấm: Trắng, Lục, Hồng, Vàng, Đỏ, Tím, Lam. | `bc8ea1363b97f2418d2502a07d92fa7a0b98b398537eb111459c4508707f0386` |
| `rank-1.png` | `superdragonball/data/sprites/UI/lobby/top1.png` | 70×79 | 10.342 | Huy hiệu hạng 1 (bảng xếp hạng của game). | `9a1e7c6cad007144b4dd706bb08db1dca22fb4f626475f17a92649159c1b7c61` |
| `rank-2.png` | `superdragonball/data/sprites/UI/lobby/top2.png` | 62×67 | 7.916 | Huy hiệu hạng 2. | `29a78dc944a19d7c43a706df76db435a6f85c8cba92c0a80f9f061508376c197` |
| `rank-3.png` | `superdragonball/data/sprites/UI/lobby/top3.png` | 58×58 | 7.573 | Huy hiệu hạng 3. | `630c0954eb50ae7c186adc083c1fcd802825611ecb685bac229d720422367021` |
| `avatars/avatar_01.png` | `superdragonball/data/sprites/avatar/avatar_01.png` | 150×150 | 28.321 | Ảnh đại diện 1 của game. | `fc5e16796ef6909ff560dbb82dcdabe3d66d33685eb3a121616a2d4d587a95c1` |
| `avatars/avatar_02.png` | `superdragonball/data/sprites/avatar/avatar_02.png` | 150×150 | 28.345 | Ảnh đại diện 2 của game. | `87982d1693d36708522f122de567b07e1893ddb95d36251b503f9b7520f5c720` |
| `avatars/avatar_03.png` | `superdragonball/data/sprites/avatar/avatar_03.png` | 150×150 | 24.497 | Ảnh đại diện 3 của game. | `9b49d8b237cd9be5a2507c15be75beb2d6119ee4f15fde2c55577352af59e69d` |
| `avatars/avatar_04.png` | `superdragonball/data/sprites/avatar/avatar_04.png` | 150×150 | 27.281 | Ảnh đại diện 4 của game. | `3cebe87bd130673ae3df5b1a861d3a27e303bf50b1453fe518a2e8b145d89f81` |
| `avatars/avatar_05.png` | `superdragonball/data/sprites/avatar/avatar_05.png` | 150×150 | 29.736 | Ảnh đại diện 5 của game. | `1aa1da9634a735814a0d12ef5ea650c6697003838a80f2d3c904e3439acd3f1a` |
| `avatars/avatar_06.png` | `superdragonball/data/sprites/avatar/avatar_06.png` | 150×150 | 26.268 | Ảnh đại diện 6 của game. | `fdf8bf290f22731c4d5d4ea3602abeec65a91ad727c98976cac4d5a7a81cefa2` |
| `avatars/avatar_07.png` | `superdragonball/data/sprites/avatar/avatar_07.png` | 150×150 | 28.043 | Ảnh đại diện 7 của game. | `808828cbaab9d1b5194f9a3f80ab82d6477222120d345d0db0b9fda67e9839f0` |
| `avatars/avatar_08.png` | `superdragonball/data/sprites/avatar/avatar_08.png` | 150×150 | 32.339 | Ảnh đại diện 8 của game. | `4c42e084717c5b839f029ddef053472ccc6eb66e72809eb133d7114ba74d608f` |
| `avatars/avatar_09.png` | `superdragonball/data/sprites/avatar/avatar_09.png` | 150×150 | 26.647 | Ảnh đại diện 9 của game. | `0f43bc5879b4f9ca7ed991e7dcaeb9d99e899150417b1d5df2da5f4e6727cbb3` |
| `avatars/avatar_10.png` | `superdragonball/data/sprites/avatar/avatar_10.png` | 150×150 | 28.797 | Ảnh đại diện 10 của game. | `3fc5f966e9a14b2c5d162862c626f26cea6297ed076d0dfef9f14b68e29575b2` |
| `avatars/avatar_11.png` | `superdragonball/data/sprites/avatar/avatar_11.png` | 150×150 | 29.230 | Ảnh đại diện 11 của game. | `1b2922c1e8720c944c03e6b963cc295aa3eb1188c245c4fdc92005b2dfab3799` |
| `avatars/avatar_12.png` | `superdragonball/data/sprites/avatar/avatar_12.png` | 150×150 | 36.312 | Ảnh đại diện 12 của game. | `9cab452cd836cb7c1c3be431c06d2940d9cec4dc1cc31958ad016cf98721c8c4` |
| `avatars/avatar_13.png` | `superdragonball/data/sprites/avatar/avatar_13.png` | 150×150 | 29.323 | Ảnh đại diện 13 của game. | `7f133adc661ecdfe6175316304fde76347fa594dd860e75626005ab91056c052` |
| `avatars/avatar_14.png` | `superdragonball/data/sprites/avatar/avatar_14.png` | 150×150 | 36.812 | Ảnh đại diện 14 của game. | `039bad183373716d5c251411ca230720869a45eff28e700ea510419cb03135dc` |
| `avatars/avatar_15.png` | `superdragonball/data/sprites/avatar/avatar_15.png` | 150×150 | 31.122 | Ảnh đại diện 15 của game. | `ef0ba566ecb099efee101561c9fe68751deb529d1897ec4be90c1c4db0380600` |
| `avatars/avatar_16.png` | `superdragonball/data/sprites/avatar/avatar_16.png` | 150×150 | 33.841 | Ảnh đại diện 16 của game. | `05cdbcb1627db8f4352fa447029590d87e5b9c3b3bd4398ec1047c13900a7d5d` |
| `avatars/avatar_17.png` | `superdragonball/data/sprites/avatar/avatar_17.png` | 150×150 | 24.692 | Ảnh đại diện 17 của game. | `4f2286fbf567542dfae130e1a7ad0c3bcf04f3bee6cfacabf0e1611982c3e54e` |
| `avatars/avatar_18.png` | `superdragonball/data/sprites/avatar/avatar_18.png` | 150×150 | 35.782 | Ảnh đại diện 18 của game. | `f75471f4bd12994a37386ed771ab8385011e3cbace53fb641f1148fbd0d1f730` |
| `avatars/avatar_19.png` | `superdragonball/data/sprites/avatar/avatar_19.png` | 150×150 | 35.532 | Ảnh đại diện 19 của game. | `34f11e4f56718dfb41a8884ec29d17d3ebf5c9ecc1567e92e85adcb3b35f09fd` |
| `avatars/avatar_20.png` | `superdragonball/data/sprites/avatar/avatar_20.png` | 150×150 | 37.827 | Ảnh đại diện 20 của game. | `800b2107cd1e9817b9f2d0717ba665a16f06a0b702b99bdfe6b0d9e024e0aafc` |
