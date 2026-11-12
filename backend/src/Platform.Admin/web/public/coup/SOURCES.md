# Ảnh Cờ Úp — nguồn trong client
Ngày: 2026-11-12 · Trạng thái: 🟢 HIỆN HÀNH — 58 ảnh của Cờ Úp (gid 402) lấy từ client cho trang admin (`src/CoUp.tsx`): 17 ảnh bản 1
(bàn cờ, quân) và 41 ảnh bản 2 (mục cuối); mỗi tệp: nguồn, cách lấy, cỡ, sha256.

- **Nguồn**: repo client `C:\SourceCode\Client`; đường dẫn nguồn tính từ `Client/assets/`. PNG nền trong suốt (bàn cờ thì không).
- **Chép nguyên byte, chỉ đổi tên**: sha256 dưới đây = sha256 tệp nguồn; đã băm lại từng bản chép sau khi chép, khớp hết. Tổng
  307.791 byte.
- **Tên quân** theo `ChessView.ts` của client (mã 1 `mat_tot` … 7 `mat_tuong`, 8 `mat_up`): `mat_tuongx` là Tượng, `mat_tuong` là Tướng.
- **Lưới của `board.png`** (694 × 789): giao điểm cột 0..8 ở x ≈ 50 + 74,1 × cột, hàng 0..9 ở y ≈ 48 + 74,2 × hàng (đo trên ảnh) — trang đặt
  quân theo phần trăm đó. Đỏ vẽ ở dưới, cột 0 bên trái (chữ `a` của ký hiệu là cột 8, mép phải của Đỏ — `Games.CoUp.Notation`).

| Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|
| `board.png` | `cc30-co-up-7993/resources/Images/board/imgBoard.png` | 694×789 | 114.086 | Bàn cờ của game (lưới 9 × 10, sông, cung), nền gỗ. | `1bf2b80c3d747a42664296aabeb4f9583544e37a9ced8fdd7d40bfd27b224552` |
| `r1.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/RedChessOnBoard/mat_tot_idle.png` | 88×88 | 11.913 | Quân Đỏ — Tốt (mã 1 trên dây). | `e3fa423e7e1de86799d53582f4aaece773715eea37b18ab3821d3f1b68dbb3cd` |
| `r2.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/RedChessOnBoard/mat_si_idle.png` | 88×88 | 11.754 | Quân Đỏ — Sĩ (mã 2 trên dây). | `9d323cdddd7af56c1275c26fa35a5f198895cc328b2089fd53712a96ad58e9e6` |
| `r3.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/RedChessOnBoard/mat_tuongx_idle.png` | 88×88 | 12.725 | Quân Đỏ — Tượng (mã 3 trên dây). | `51c2c099d32139a359de2eb88c1bfe2181f943900f0fe227bd924598e170091d` |
| `r4.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/RedChessOnBoard/mat_ma_idle.png` | 88×88 | 12.575 | Quân Đỏ — Mã (mã 4 trên dây). | `cdad83b7b28c5975504645005ce6d7a7045757469f577ed1e1187afd780f5640` |
| `r5.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/RedChessOnBoard/mat_phao_idle.png` | 88×88 | 12.693 | Quân Đỏ — Pháo (mã 5 trên dây). | `d4032a2dc028c75f716c1f27fc059ab34f8fbec5404e96c1da4ac97ae89f1fe7` |
| `r6.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/RedChessOnBoard/mat_xe_idle.png` | 88×88 | 12.335 | Quân Đỏ — Xe (mã 6 trên dây). | `bbe587e9d1c9e8c0e34df9562b0bdc63747315756767a811958e91174d53de96` |
| `r7.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/RedChessOnBoard/mat_tuong_idle.png` | 88×88 | 12.157 | Quân Đỏ — Tướng (mã 7 trên dây). | `dbcfad8981cae9de020040011874f274eddb9046d44249399a60a95a53bbf660` |
| `r8.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/RedChessOnBoard/mat_up_idle.png` | 88×88 | 11.295 | Quân Đỏ — quân úp (mặt trơn) (mã 8 trên dây). | `a7b91ee644b051285b22b8d07c959cf90235b8cacbe0c4b0951974cc74a6d233` |
| `b1.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/BlueChessOnBoard/mat_tot_idle.png` | 88×88 | 11.968 | Quân Đen (client vẽ xanh) — Tốt (mã 1). | `68a652079d058b1aa33562262f2343ad8d6eba250e1120a36e982e68e78f626f` |
| `b2.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/BlueChessOnBoard/mat_si_idle.png` | 88×88 | 11.399 | Quân Đen (client vẽ xanh) — Sĩ (mã 2). | `20b2d875e4930e09f3e0a682868243ae13d1bac64702c5e915549ad6901d050b` |
| `b3.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/BlueChessOnBoard/mat_tuongx_idle.png` | 88×88 | 12.550 | Quân Đen (client vẽ xanh) — Tượng (mã 3). | `b1c466e92aef1855eb66cbe1dfe4aeb7ca75c2b0aa74148ff5b4e120130cd99a` |
| `b4.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/BlueChessOnBoard/mat_ma_idle.png` | 88×88 | 12.476 | Quân Đen (client vẽ xanh) — Mã (mã 4). | `d7d23d22ebe3aa4f1f3361260edbe876eda4761f4c9ac56aec4e282a217fec96` |
| `b5.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/BlueChessOnBoard/mat_phao_idle.png` | 88×88 | 12.410 | Quân Đen (client vẽ xanh) — Pháo (mã 5). | `120493a4f327fc6f973e63a6a30423bc2aa5db2ca4084de1db60bb5a23d44547` |
| `b6.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/BlueChessOnBoard/mat_xe_idle.png` | 88×88 | 11.797 | Quân Đen (client vẽ xanh) — Xe (mã 6). | `e16a221a21c2fa0a1f3b963f8cf9618afd102b598ebc50b45b314992f54b0ce9` |
| `b7.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/BlueChessOnBoard/mat_tuong_idle.png` | 88×88 | 12.333 | Quân Đen (client vẽ xanh) — Tướng (mã 7). | `7d8ec899bbfc4bd1f10820472e2ef33405942185b5868b1c238afbbe98a3a8e9` |
| `b8.png` | `cc30-co-up-7993/resources/Images/board/pieces/ChessOnBoard/BlueChessOnBoard/mat_up_idle.png` | 88×88 | 11.325 | Quân Đen (client vẽ xanh) — quân úp (mặt trơn) (mã 8). | `8f3e3ac44ff3f91e662b1779d5ec3dab619773cda8bff1e4e001b8d12bfa72f1` |

## Bản 2 (2026-11-12) — nền đêm trăng, dấu nước đi, chữ thư pháp, khung và ảnh đại diện

- **Chép nguyên byte** (sha256 = sha256 tệp nguồn) hoặc **cắt** từ tấm ghép của client: vùng của spine theo tệp `.atlas` cùng thư mục (vùng
  `rotate: true` được lưu xoay 90° ngược chiều kim, xoay lại theo chiều kim), ảnh đại diện theo khung trong `avatar.plist`; bản cắt lưu WebP
  (giữ kênh trong suốt). Dựng bằng `coup_art.py` của làn (đọc client, không sửa client). Tổng 444.177 byte.
- **Ảnh đại diện**: server gửi `avatar_` + (|id mod 20| + 1) (`Platform.GameHost/Realtime/Avatars.cs`, `Cc30Rest.AvatarOf`); client Cờ Úp vẽ khung
  cùng tên trong tấm ghép `Images/avatar/avatar.png`; trang tính đúng như vậy.

| Tệp | Nguồn | Cách lấy | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|
| `night.jpg` | `cc30-co-up-7993/resources/Images/Background_reszie/BG_3000x2020.jpg` | chép nguyên byte | 3000×2020 | 79.036 | Nền của game: đêm trăng, khung cửa sổ tròn, mây nước (nền sân khấu, bàn soạn thế xếp, ngăn xem lại). | `aab5898a77ce0bf9420a489a0f8beef2fcd2d13717cdc84d06d855550fd117bd` |
| `frame.png` | `cc30-co-up-7993/resources/Images/UI/lobby/PackAtlas/frame_avar.png` | chép nguyên byte | 228×216 | 25.916 | Khung ảnh đại diện ở sảnh (vòng vàng, mây xanh, sóng đỏ). | `72fcb9d59786437a05ba9b32924da23f1f23d447bdf5f4467f057b32ff9727b9` |
| `vs-table.png` | `cc30-co-up-7993/resources/Images/UI/lobby/PackAtlas/content_table.png` | chép nguyên byte | 272×118 | 41.253 | Bàn gỗ "VS" ở sảnh (bàn chờ người). | `c6f2fc6999c01b7b8c101bc5ababab1b7f21242bd422c2ff64fd6f771458f488` |
| `last-red.png` | `cc30-co-up-7993/resources/Images/UI/PackAtlas/lastPoint_red.png` | chép nguyên byte | 26×26 | 411 | Dấu ô đi của nước vừa rồi (Đỏ). | `97b4c2764f1c1ca16bfc62c69435908ae26f68bfd9c53d0e13f698a9f903f09d` |
| `last-black.png` | `cc30-co-up-7993/resources/Images/UI/PackAtlas/lastPoint_black.png` | chép nguyên byte | 26×26 | 408 | Dấu ô đi của nước vừa rồi (Đen). | `fd9ea3036a1bc74d82f22f32d6056bdfa07b13f7e785d368ef6e843d7c52c2ee` |
| `current.png` | `cc30-co-up-7993/resources/Images/UI/PackAtlas/currentPoint.png` | chép nguyên byte | 74×80 | 397 | Khung góc ô đến của nước vừa rồi. | `e156e8fbca436355f7825f83fdb86ed091c71c7dae6a8b38c33053fca557c351` |
| `highlight.png` | `cc30-co-up-7993/resources/Images/UI/PackAtlas/chess_highlight.png` | chép nguyên byte | 70×68 | 1.864 | Vòng sáng xanh quanh quân đang chọn. | `1db73d4c4a0201d078f6107a746602c2745848f7e0abf19f5434f38c20f9ee71` |
| `win-bar.png` | `cc30-co-up-7993/resources/Images/UI/PackAtlas/winAmountBG.png` | chép nguyên byte | 193×42 | 1.895 | Dải đỏ viền vàng của số tiền thắng. | `9a681270cf4ad0e7dc7b2912fb60195337cab69b5d69b4c4fca7ebb9e38e6654` |
| `mini-thang.png` | `cc30-co-up-7993/resources/Images/UI/Popup/History_Detail/text_thang.png` | chép nguyên byte | 88×58 | 6.988 | Chữ "Thắng" nhỏ của lịch sử ván. | `6fd259355ecf3f2b9061311fe5535546f6d78f506ff0c204ebc55c8f4a59ecf1` |
| `mini-thua.png` | `cc30-co-up-7993/resources/Images/UI/Popup/History_Detail/text_thua.png` | chép nguyên byte | 88×58 | 5.061 | Chữ "Thua" nhỏ của lịch sử ván. | `ef3e1d6b2837c294c3193ef5b5adbec964572791cb8df8c31f215228f926a580` |
| `mini-hoa.png` | `cc30-co-up-7993/resources/Images/UI/Popup/History_Detail/text_hoa.png` | chép nguyên byte | 88×58 | 4.812 | Chữ "Hòa" nhỏ của lịch sử ván. | `31823e43a11a53b8bac0b955ab4169d19a5509c6218e98f667b365ec55a646d2` |
| `fx/chieu.webp` | `cc30-co-up-7993/resources/spines/ChieuTuong/ChieuTuong.png` | cắt vùng `text_chieu` theo `ChieuTuong.atlas` (lưu xoay, xoay lại 90° chiều kim). WebP q 88 | 281×114 | 14.598 | Chữ "Chiếu" (hiệu ứng chiếu tướng). | `9056715b99d3346e73e20f465b6020437349e4f31a4ef624650e51dfd53f2409` |
| `fx/tuong.webp` | `cc30-co-up-7993/resources/spines/ChieuTuong/ChieuTuong.png` | cắt vùng `text_tuong` theo `ChieuTuong.atlas` (lưu xoay, xoay lại 90° chiều kim). WebP q 88 | 275×207 | 12.624 | Chữ "Tướng" (hiệu ứng chiếu tướng). | `42f9a086a0b05057702a85e4c42962485e61218ee326844aa4e61b6e60a64a1a` |
| `fx/bi.webp` | `cc30-co-up-7993/resources/spines/ChieuTuong/ChieuTuong.png` | cắt vùng `text_bi` theo `ChieuTuong.atlas`. WebP q 88 | 157×132 | 8.294 | Chữ "Bí" (chiếu bí). | `dee9871e03257921b7e1d67cae66a95d05edc4067bbcbdbaacda0a08b1c6bfd8` |
| `fx/ep.webp` | `cc30-co-up-7993/resources/spines/ChieuTuong/ChieuTuong.png` | cắt vùng `text_ep` theo `ChieuTuong.atlas`. WebP q 88 | 170×166 | 8.274 | Chữ "Ép" (ép bí, hết nước). | `f7324b2617682276548a163e259e5df27f2f420fb6debd5eeaf19a5be7635b68` |
| `fx/ink.webp` | `cc30-co-up-7993/resources/spines/ChieuTuong/ChieuTuong.png` | cắt vùng `ink_splash` theo `ChieuTuong.atlas` (lưu xoay, xoay lại 90° chiều kim). WebP q 88 | 304×349 | 15.416 | Vệt mực tròn sau chữ. | `2d493bf3bbd3dc5451aa21842a4cdcb17571096a2a119ca8ca26d485c8b31ddf` |
| `fx/thang.webp` | `cc30-co-up-7993/resources/spines/ThangThuaHoaVS/ThangThua.png` | cắt vùng `text_thang` theo `ThangThua.atlas` (lưu xoay, xoay lại 90° chiều kim). WebP q 88 | 409×281 | 22.852 | Chữ "Thắng" lớn (kết quả ván). | `47df8cba9c1bfe595cc02547fc57d0f5bcb7674ee87178d87676dc6349ede45d` |
| `fx/hoa.webp` | `cc30-co-up-7993/resources/spines/ThangThuaHoaVS/ThangThua.png` | cắt vùng `text_hoa` theo `ThangThua.atlas`. WebP q 88 | 287×175 | 16.316 | Chữ "Hòa" lớn. | `3b22c3a84648bdbbb8eca58f65f65a8cce7bcf0cf5659e02b57005bb035f84ad` |
| `fx/ray.webp` | `cc30-co-up-7993/resources/spines/ThangThuaHoaVS/ThangThua.png` | cắt vùng `lightray` theo `ThangThua.atlas`. WebP q 88 | 385×217 | 26.766 | Tia sáng sau chữ kết quả. | `37b942db3975c03ea0134f8a6ae3210047c488d7f68663905be2b55d77f03f9d` |
| `fx/v.webp` | `cc30-co-up-7993/resources/spines/ThangThuaHoaVS/ThangThua.png` | cắt vùng `V_text` theo `ThangThua.atlas`. WebP q 88 | 120×199 | 7.424 | Chữ "V" của "VS". | `b2374a6b06783f2b8e659ce745a467a8683e68fbb9108757b24f556d9d34c6e3` |
| `fx/s.webp` | `cc30-co-up-7993/resources/spines/ThangThuaHoaVS/ThangThua.png` | cắt vùng `S_text` theo `ThangThua.atlas`. WebP q 88 | 132×170 | 7.328 | Chữ "S" của "VS". | `dae35dca3238f3807b3c016bdd0fbdfba3a8d75c5093bed3e32cf51503ebec23` |
| `avatars/avatar_01.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_01.png` theo `avatar.plist`. WebP q 86 | 150×150 | 6.364 | Ảnh đại diện 1 của game. | `57a2c119a0aa8d2e35d79bb1616065c9de990ffcc082ab879f9ea2d8c5bb4165` |
| `avatars/avatar_02.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_02.png` theo `avatar.plist`. WebP q 86 | 150×150 | 6.054 | Ảnh đại diện 2 của game. | `5d333bd272583c2481b23c55db2ee6c8be402bb9657a0aeb3ed557a5d06ebfd0` |
| `avatars/avatar_03.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_03.png` theo `avatar.plist`. WebP q 86 | 150×150 | 5.644 | Ảnh đại diện 3 của game. | `7def10bef685aaf48467c25e62656785b4f73b9f5d975bd1994d0445079acb61` |
| `avatars/avatar_04.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_04.png` theo `avatar.plist`. WebP q 86 | 150×150 | 6.324 | Ảnh đại diện 4 của game. | `e497de9fd768135fe3ea37ea95009403f6f66082dc50b8073cd2d1d89f266f1a` |
| `avatars/avatar_05.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_05.png` theo `avatar.plist`. WebP q 86 | 150×150 | 6.076 | Ảnh đại diện 5 của game. | `64fff4606b8f0b2f3d8c224f6dce2f2192c6c628674b9cc175bc12fdddf3ca35` |
| `avatars/avatar_06.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_06.png` theo `avatar.plist`. WebP q 86 | 150×150 | 6.278 | Ảnh đại diện 6 của game. | `e06e8b7e5553588e476542672cb1408907220ba3e51a247ec7fee05b6e1c87da` |
| `avatars/avatar_07.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_07.png` theo `avatar.plist`. WebP q 86 | 148×148 | 5.902 | Ảnh đại diện 7 của game. | `c4f0a33f4fef8f12a0a85a0e61a7a9669b9ad1ae1eca240085bb4b5346b61040` |
| `avatars/avatar_08.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_08.png` theo `avatar.plist`. WebP q 86 | 150×150 | 6.724 | Ảnh đại diện 8 của game. | `1f5d3805adc7b40e149cc6f3d28f648e9ba0401b773f619fa7ff81bdc910d4a8` |
| `avatars/avatar_09.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_09.png` theo `avatar.plist`. WebP q 86 | 148×148 | 5.502 | Ảnh đại diện 9 của game. | `1419330252389b5b89239a1b69f26706d49c5d438bc68d5057ab3913ede3da8c` |
| `avatars/avatar_10.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_10.png` theo `avatar.plist`. WebP q 86 | 150×150 | 5.864 | Ảnh đại diện 10 của game. | `9e8a173e12c689410082364b9aea683e7a3b41ead4963b535e07532e26e34160` |
| `avatars/avatar_11.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_11.png` theo `avatar.plist`. WebP q 86 | 150×150 | 8.974 | Ảnh đại diện 11 của game. | `c6fb78ca983eb050b4b1bde3ca7a64c8f026c3c07a11e4d3ef9393cec9540c60` |
| `avatars/avatar_12.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_12.png` theo `avatar.plist`. WebP q 86 | 150×150 | 8.174 | Ảnh đại diện 12 của game. | `852c119609409f2d6acf54d07080d53ee22728948e652a14419544ab9bd4a695` |
| `avatars/avatar_13.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_13.png` theo `avatar.plist`. WebP q 86 | 150×150 | 6.410 | Ảnh đại diện 13 của game. | `fafb61a8ad8868b2593db986eab0c861054fd9a2e3597df8a5065abd21900728` |
| `avatars/avatar_14.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_14.png` theo `avatar.plist`. WebP q 86 | 150×150 | 8.098 | Ảnh đại diện 14 của game. | `18f6775ee832f3ed40d07b435d708b3ef7eac7ba89a2a716070f79b1afb96038` |
| `avatars/avatar_15.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_15.png` theo `avatar.plist`. WebP q 86 | 150×150 | 6.552 | Ảnh đại diện 15 của game. | `f45a8685df119440ae5375e1006eb4b11d8952397acbad117a4f70f918d32a38` |
| `avatars/avatar_16.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_16.png` theo `avatar.plist`. WebP q 86 | 150×150 | 8.470 | Ảnh đại diện 16 của game. | `5769b7bb5c6ab35946ac2ef0c90553cf56090bfcbd0a0031d36b61c3eaebdfd6` |
| `avatars/avatar_17.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_17.png` theo `avatar.plist`. WebP q 86 | 150×150 | 5.716 | Ảnh đại diện 17 của game. | `fafd6f32f679ce3f2fbad34de61f9d9431b86c59cccc415247977f21f0aef044` |
| `avatars/avatar_18.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_18.png` theo `avatar.plist`. WebP q 86 | 150×150 | 7.880 | Ảnh đại diện 18 của game. | `327785a1227838f5316f339abc2769b51b6b5d830ff66e03ea88b87d86fce72d` |
| `avatars/avatar_19.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_19.png` theo `avatar.plist`. WebP q 86 | 150×150 | 7.308 | Ảnh đại diện 19 của game. | `eda156bb6174c70abf83eb53d6b8f1ae287d0d9ca1ebfe46d391496501283d5e` |
| `avatars/avatar_20.webp` | `cc30-co-up-7993/resources/Images/avatar/avatar.png` | cắt khung `avatar_20.png` theo `avatar.plist`. WebP q 86 | 150×150 | 7.930 | Ảnh đại diện 20 của game. | `a984a1f62c3ed447b998c902e4aa51293306f12c75cd9ae19b3146c9428d9cb9` |
