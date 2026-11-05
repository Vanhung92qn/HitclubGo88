# Ảnh Aviator (Sun Phụng) — nguồn trong client
Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — 40 ảnh của Aviator (gid 506) chép nguyên byte từ client cho trang admin
(`src/Aviator.tsx`); mỗi tệp: nguồn, cỡ, sha256.

- **Nguồn**: repo client `C:\SourceCode\Client`; đường dẫn nguồn tính từ `Client/assets/`. Đều là PNG, nền trong suốt trừ `sky.png`.
- **Chép nguyên byte, chỉ đổi tên** (`copy_aviator_art.py` của làn): sha256 dưới đây = sha256 tệp nguồn; đã băm lại cả 40 bản
  chép sau khi chép, khớp hết. Tổng 2.123.299 byte.
- **Ảnh đại diện**: server chọn theo id người chơi, `avatar_` + (|id mod 20| + 1) (`Platform.GameHost/Realtime/Avatars.cs`), client Aviator
  tra frame theo tên đó (`aviator/_restored_scripts/r003/AviatorUserInRoomItemView.ts:103-108`); trang admin tính đúng như vậy.
- **Màu hệ số** không phải ảnh: trang chép bảng màu `AviatorConstant.RATE_*` theo ngưỡng của `AviatorHelper.getColorByRate`
  (`aviator/_restored_scripts/r010/AviatorConstant.ts:12-32`, `r010/AviatorHelper.ts:49-51`).
- **Không chép gì in thương hiệu nhà vận hành cũ** (bỏ `lb_loading_spin_logo_*`, ảnh chờ có logo).

| Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|
| `sky.png` | `aviator/anims/rss/bg.png` | 780×360 | 239.309 | Bầu trời đỏ thẫm sau lưng Phụng — lớp nền xa nhất của cảnh bay. | `389a4315b1810db600df934d6b93ce7a3dd2f7269297df19c6592d1b59c879f7` |
| `mountains-far.png` | `aviator/anims/rss/3.png` | 1560×267 | 405.014 | Dãy núi xa (dải rộng 2 lần màn hình) — lớp cảnh trôi chậm. | `2131da7258d27d4e79823d4101012fc36d7543aa88b544c76c0cea602b340486` |
| `ridge-glow.png` | `aviator/anims/rss/a_as1.png` | 780×138 | 144.428 | Sống núi viền hồng phát sáng — lớp cảnh giữa. | `2e93c7cf6ea11ff38ee230f71238ef18a686eb9d55cca367b58bbfac3f4d5623` |
| `ridge-near.png` | `aviator/anims/rss/lop_gan_nhat2.png` | 780×132 | 59.963 | Sống núi gần nhất. đen thẫm — lớp cảnh trước. | `b4b59047a8fbd08cf86f0b6261482400bdb6362a70c8b395cfe6969bed04c71f` |
| `volcano.png` | `aviator/sprites/auto_atlas/object_nui.png` | 548×388 | 225.862 | Núi lửa có dung nham — vật trang trí của cảnh. | `59b89c26e1173a9c7a09d501fa695c29bb56c7d87df453d3998363ef4897f9e6` |
| `cloud.png` | `aviator/anims/rss/cloud.png` | 438×200 | 52.764 | Đám mây trắng mờ — lớp mây trôi. | `3f4c4ff86870b53771be3dfb9329860813376946afa6cd71c21afdb2242a8104` |
| `cloud-red.png` | `aviator/sprites/auto_atlas/object_clound.png` | 560×192 | 67.175 | Đám mây ánh đỏ — lớp mây trôi. | `74cd36988211c01c101f4194ee2cefab576e653e7d74c9a4c4522c5ebf60bd33` |
| `feather.png` | `aviator/sprites/auto_atlas/icon_feather_2.png` | 40×40 | 3.256 | Lông vũ lửa — biểu tượng lông Phụng nhặt (chữ thông báo hũ. bảng hũ). | `bf24a3ce2bf18e5ff863d6d60c16576753510fd85a64113f55ef5c9c3f455318` |
| `feather-slot-on.png` | `aviator/sprites/auto_atlas/icon_slot_feather_active.png` | 31×30 | 1.809 | Ô lông đã có (thanh 5 ô lông của hũ). | `709463e32da381dc0d9b975bb7a022b0f0531d05514d6930376aa5057ef86d73` |
| `feather-slot-off.png` | `aviator/sprites/auto_atlas/icon_slot_feather_normal.png` | 35×35 | 1.803 | Ô lông còn trống (thanh 5 ô lông của hũ). | `e46e3e7b44822699d7cb4a4ecda1556f123fef78149b63bfb5292397d07fe0f5` |
| `jackpot-rule.png` | `aviator/sprites/auto_atlas/message_jp_ranking.png` | 256×40 | 13.283 | Dòng chữ "Phụng lấy đủ 5 [lông] thì nổ hũ" của bảng hũ. | `f23c5981a01d067d830d7ae84d5f1000c5fd544e37b6357aeb5a07ae856c2a6e` |
| `title-list.png` | `aviator/sprites/auto_atlas/title_user_in_room.png` | 259×62 | 8.658 | Bảng tiêu đề "DANH SÁCH" (danh sách người trong phòng). | `3af6c5711a9c08257d814c36ed8d54bbb0006b8251f8496aa50d9f82cf655ec8` |
| `title-history.png` | `aviator/sprites/auto_atlas/title_bet_history.png` | 259×62 | 10.759 | Bảng tiêu đề "LỊCH SỬ CƯỢC". | `c806ac1f0c7a15331ce7dc109ed694e320a0faf8d8bd2df5a9c5dfc74b7560b1` |
| `title-jackpot.png` | `aviator/sprites/auto_atlas/title_ranking_jp.png` | 258×62 | 11.702 | Bảng tiêu đề "XẾP HẠNG NỔ HŨ". | `b9756fe3470ae5a9dbf6c9b3f9c38deb596c75637e2d861d1cb47435b585ded5` |
| `icon-bet.png` | `aviator/sprites/auto_atlas/icon_total_bet.png` | 66×67 | 8.208 | Biểu tượng tổng cược (phỉnh trong khung tròn). | `4452848db8a73aede65f086d7935f5e5badb95d77818d9fbcf5638c288401fbc` |
| `icon-players.png` | `aviator/sprites/auto_atlas/icon_total_persons.png` | 66×67 | 7.457 | Biểu tượng số người (hai người trong khung tròn). | `ff305fea4278608f33dabeddfd9ee69ec84273eb5c300d6a5f75572c86ca3c87` |
| `rank-1.png` | `aviator/sprites/auto_atlas/icon_rank_top_1.png` | 78×66 | 4.931 | Huy hiệu hạng 1 (cánh vàng). | `7f4ed743cdec08fbd8b15b7fa3c9379911447c9b514c70169837b8712c308702` |
| `rank-2.png` | `aviator/sprites/auto_atlas/icon_rank_top_2.png` | 59×60 | 3.974 | Huy hiệu hạng 2 (cánh bạc). | `a27377a90ac259e8e986e1ad3dfde916067dff0b89fbf64b904088e9747a0a19` |
| `rank-3.png` | `aviator/sprites/auto_atlas/icon_rank_top_3.png` | 52×50 | 3.063 | Huy hiệu hạng 3 (cánh đồng). | `7c82734745e6e9c513240a3ae297176421dc63792d34ff8f855f2eefb8d9be03` |
| `ava-frame.png` | `aviator/sprites/auto_atlas/ava_frame.png` | 90×89 | 6.081 | Khung vàng của ảnh đại diện. | `013ac36208d9ad5d77c0ed960daf0a44bde6e7266e9bd76814d015ac8821d3c3` |
| `avatars/avatar_01.png` | `aviator/sprites/auto_atlas/avatar_01.png` | 150×150 | 40.675 | Ảnh đại diện 01: người có id mà |id mod 20| + 1 = 1 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `ee348cdcfffa8969c36ff9b26b120d2ce60b94a988d035ba9e892455c48d0497` |
| `avatars/avatar_02.png` | `aviator/sprites/auto_atlas/avatar_02.png` | 150×150 | 40.701 | Ảnh đại diện 02: người có id mà |id mod 20| + 1 = 2 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `a87146836478f47f69a461af0fdf5b6fda02be4ea50fcd7d9c5fd754a11b2f65` |
| `avatars/avatar_03.png` | `aviator/sprites/auto_atlas/avatar_03.png` | 150×150 | 37.744 | Ảnh đại diện 03: người có id mà |id mod 20| + 1 = 3 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `afa6db457fe59ab1e8f02fa4bcf46a54164b79c92d3ae15e8841e970cd1081ba` |
| `avatars/avatar_04.png` | `aviator/sprites/auto_atlas/avatar_04.png` | 150×150 | 41.009 | Ảnh đại diện 04: người có id mà |id mod 20| + 1 = 4 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `a9352743a58d1aae5577af528e91e48601701d5aafb9ef4af2435a3a77caab51` |
| `avatars/avatar_05.png` | `aviator/sprites/auto_atlas/avatar_05.png` | 150×150 | 38.632 | Ảnh đại diện 05: người có id mà |id mod 20| + 1 = 5 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `c41f925cfe358fd9ffc79e0231ee744e18c80ee792010be2d6bacf7a7f90f9fe` |
| `avatars/avatar_06.png` | `aviator/sprites/auto_atlas/avatar_06.png` | 150×150 | 39.211 | Ảnh đại diện 06: người có id mà |id mod 20| + 1 = 6 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `8281e71ab566a40b428c912e0c4adefef38ed81b0977e0953526cd50f7dc3b7f` |
| `avatars/avatar_07.png` | `aviator/sprites/auto_atlas/avatar_07.png` | 150×150 | 40.537 | Ảnh đại diện 07: người có id mà |id mod 20| + 1 = 7 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `c5261cda2bd387e888c04a8f429ede74c8a6dad2d0e5a01e811d28ee05ae9c01` |
| `avatars/avatar_08.png` | `aviator/sprites/auto_atlas/avatar_08.png` | 150×150 | 42.566 | Ảnh đại diện 08: người có id mà |id mod 20| + 1 = 8 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `e03678dab6a3353730c700c1449f399756629f91658d9ab0b3aab09156ac860d` |
| `avatars/avatar_09.png` | `aviator/sprites/auto_atlas/avatar_09.png` | 150×150 | 39.909 | Ảnh đại diện 09: người có id mà |id mod 20| + 1 = 9 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `2dbf202244d40e59462655560ad70f6df3701d2811b856843252fd994c49da9b` |
| `avatars/avatar_10.png` | `aviator/sprites/auto_atlas/avatar_10.png` | 150×150 | 39.302 | Ảnh đại diện 10: người có id mà |id mod 20| + 1 = 10 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `f6df229e5f5786b6cf875d323616ae6a7701e8bd51c7b9c16ac575806e53d2cb` |
| `avatars/avatar_11.png` | `aviator/sprites/auto_atlas/avatar_11.png` | 150×150 | 48.967 | Ảnh đại diện 11: người có id mà |id mod 20| + 1 = 11 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `9aa321e775db98facc57c4b3a6b50828e4fd016ae3db79d7fe924f90693347d8` |
| `avatars/avatar_12.png` | `aviator/sprites/auto_atlas/avatar_12.png` | 150×150 | 47.291 | Ảnh đại diện 12: người có id mà |id mod 20| + 1 = 12 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `0528279fd7dddacf2fc3cb96e463e2812d0548c37c68e5970f9da01395b4bdc2` |
| `avatars/avatar_13.png` | `aviator/sprites/auto_atlas/avatar_13.png` | 150×150 | 41.525 | Ảnh đại diện 13: người có id mà |id mod 20| + 1 = 13 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `85908ace1004a6dcc52bae4a03dc98a79655e4e10cc76848fd8097f7d76102f8` |
| `avatars/avatar_14.png` | `aviator/sprites/auto_atlas/avatar_14.png` | 150×150 | 46.582 | Ảnh đại diện 14: người có id mà |id mod 20| + 1 = 14 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `9d6ffc2e0c40783ea8830cab3f950fb762d297b3b3b366797d8b9d37635c2a89` |
| `avatars/avatar_15.png` | `aviator/sprites/auto_atlas/avatar_15.png` | 150×150 | 41.232 | Ảnh đại diện 15: người có id mà |id mod 20| + 1 = 15 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `d632a5626c8a8f29bea4ea6270595ac81133c94bddf1a84fdaca763fdd9315c2` |
| `avatars/avatar_16.png` | `aviator/sprites/auto_atlas/avatar_16.png` | 150×150 | 46.825 | Ảnh đại diện 16: người có id mà |id mod 20| + 1 = 16 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `12d213f6741700574f9b408c98743c7f9dc996231df137bd96ab1edcf3d3fbfb` |
| `avatars/avatar_17.png` | `aviator/sprites/auto_atlas/avatar_17.png` | 150×150 | 35.876 | Ảnh đại diện 17: người có id mà |id mod 20| + 1 = 17 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `7ff7a74bfc04944c156f775f6440b7f1c4ac5b3303e5cb24c338aa16fa1c78a8` |
| `avatars/avatar_18.png` | `aviator/sprites/auto_atlas/avatar_18.png` | 150×150 | 45.491 | Ảnh đại diện 18: người có id mà |id mod 20| + 1 = 18 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `4e8aaa472d9c569e07b37a056e760efef72b7309370e188c28051b3905565658` |
| `avatars/avatar_19.png` | `aviator/sprites/auto_atlas/avatar_19.png` | 150×150 | 45.245 | Ảnh đại diện 19: người có id mà |id mod 20| + 1 = 19 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `f31a0f096c2213a00e54f2bdef03005b5c632fedaf768ced322e025918b8b28b` |
| `avatars/avatar_20.png` | `aviator/sprites/auto_atlas/avatar_20.png` | 150×150 | 44.480 | Ảnh đại diện 20: người có id mà |id mod 20| + 1 = 20 (Avatars.UrlFor; bảng người trong phòng tra frame theo tên này). | `298c687b446dcaf0e700093a669c00bfa59fde4d63ad48cd3fd9a9d930e97660` |
