# Ảnh Mini Slot — nguồn trong client
Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — 121 ảnh: 84 của Mini Poker (199), Kim Cương (202), Dragon Ball (219), icon Top hũ của Thần Tài (204, thêm 2026-11-06), 7 ký hiệu + icon Top hũ của Thủy Cung (205, thêm 2026-11-06), 15 ký hiệu + icon Top hũ của Avenger (218, thêm 2026-11-06) và 11 ký hiệu + icon Top hũ của Hải Tặc (217, thêm 2026-11-07) chép nguyên byte từ client cho trang admin; mỗi tệp: nguồn, sha256, hình gì, và với ký hiệu: mã server cùng dòng mã client chứng minh.

- **Nguồn**: repo client `C:\SourceCode\Client`; mọi đường dẫn nguồn tính từ `Client/assets/`. Dòng mã client dẫn theo `<bundle>/_restored_scripts/…`; mã server theo repo này (`backend/src/…`).
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn (đã băm lại cả 93 tệp sau khi chép, khớp hết). Tất cả là PNG RGBA có nền trong suốt. Tổng 1.895.191 byte; tệp lớn nhất 203.760 byte.
- **Mã = tên tệp**: ký hiệu đặt tên theo mã server gửi trong ô `sbs` của kết quả quay (`minipoker/cards/<mã>.png`, `kimcuong/symbol-<mã>-…`, `dragonball/symbol-<mã>-…`, `thuycung/symbol-<mã>-…`) ⇒ trang không cần bảng tra.
- **Không chép gì in thương hiệu nhà vận hành cũ** (mục 6).

Mục lục: 1. Mini Poker · 2. Kim Cương · 3. Dragon Ball · 4. Sảnh · 5. Không có ảnh rời, không chép · 6. Bỏ vì thương hiệu · 7. Thủy Cung

Cột: **px** = rộng×cao · **byte** = cỡ tệp.

## 1. Mini Poker (gid 199) — `minipoker/`

### 1.1 Ảnh của game

| Tệp | Nguồn | px | byte | Hình gì · chỗ client vẽ | sha256 |
|---|---|---|---|---|---|
| `minipoker/title.png` | `slot_mnpk/data/sprites/main/mnpk_text.png` | 434×193 | 108.027 | Chữ tựa MINI POKER (quạt bài Át + chồng xu vàng). Node `mnpk_text` của `slot_mnpk/data/prefab_minipoker.prefab`. | `286e2ab29c765c5026053ea66c584bac4a3fd2a03d26f0cce9ab514bef3dca4d` |
| `minipoker/jackpot-nohu.png` | `base-nohu/sprites/nohu_big_txt.png` | 805×552 | 155.197 | Chữ "NỔ HŨ" vàng viền đỏ của màn nổ hũ. Node `nohu/root/nohu_big_txt` của `prefab_minipoker.prefab` (Kim Cương dùng chung đúng tệp này). | `4985691041c179c3d4f5f2ea4080a6cc1b7d88764ed8be35985349e0a261cc66` |
| `minipoker/stake-active.png` | `slot_mnpk/data/sprites/main/mnpk_btnmoney_active.png` | 75×56 | 3.418 | Nền nút mức cược ĐANG chọn (đỏ, không chữ). Node `bet_panel/btn_chips/tog_100·tog_1K·tog_10K/checkmark`; chữ "100 / 1K / 10K" là Label riêng (`node_text/node_text_money_2`), không nằm trong ảnh; `chip_values = [100, 1e3, 1e4]` (`MiniPokerGameView.ts:53`). | `7029fcce58c76d7c14b486f243e1ffe62231c312774c7f1b479ed5d2bfafd903` |
| `minipoker/stake-inactive.png` | `slot_mnpk/data/sprites/main/mnpk_btnmoney_inactive.png` | 76×56 | 1.718 | Nền nút mức cược CHƯA chọn (nâu đen, không chữ). Node `tog_*/Background` cùng chỗ trên. | `e6d72caad755d96b8666b1c01f68f5f708ea35d72d8007e0e4e64e4cbbbaac02` |

### 1.2 Lá bài — `minipoker/cards/<mã>.png`, mã 0–51

Client đọc mã như sau (bằng chứng):
1. Ô `sbs` (5 mã) của kết quả quay đi vào `receiveData`: `slot_mnpk/_restored_scripts/r000/MiniPokerMessageHandler.ts:57,61`.
2. Mỗi mã thành `GameCard.decodeCard(mã, GameID.BINH)`: `MiniPokerGameView.ts:260-266` (`GameID.BINH = 4`: `base/_restored_scripts/r000/Define.ts:351`).
3. `decodeCard`: `S = mã % 4 + 1`, `N = floor(mã / 4) + 1`, `N = 1` ⇒ 14 (Át, trên K); với BINH lá 2 vẫn là 2: `base/_restored_scripts/r003/MauBinh_CardLib.ts:46-52`.
4. Tên ảnh `Card_<số><chất>` — Át viết `1`; chất `S` 1→`B`, 2→`T`, 3→`R`, 4→`C`: `MauBinh_CardLib.ts:58-61, 67-69`.
5. Máy vẽ frame trong `loaded_card_normal` có tên chứa tên đó: `slot_mnpk/_restored_scripts/r000/MiniPoker_SlotMachineItemView.ts:50-55` (danh sách khai báo ở `MiniPokerGameView.ts:91-92`). Cả hai prefab (`slot_mnpk/data/prefab_minipoker.prefab` đối tượng 435, `prefab_minipoker_portrait.prefab` đối tượng 465) điền 52 frame, đều là `base-card/Card_*.png` — đã kiểm cả 52 mã: frame khớp đầu tiên đúng tên (không lẫn `Card_1B` với `Card_10B`…). Mini Poker không có atlas lá riêng; `slot_mnpk/data/sprites/cardblur/` chỉ là lá nhoè lúc quay.
6. Server đọc y hệt: `backend/src/Games.Slots/MiniPoker/HandRank.cs:34` (`Suit = mã % 4`) và `:37` (`Number = mã / 4 == 0 ? 14 : mã / 4 + 1`).
7. Chữ cái chất (đã mở ảnh xem): `B` bích ♠ · `T` tép (chuồn) ♣ · `R` rô ♦ · `C` cơ ♥.

Gọn lại: **`mã = 4 × (số − 1) + chất`**, chất 0 ♠ · 1 ♣ · 2 ♦ · 3 ♥; số 1 = Át, 2…10, 11 = J, 12 = Q, 13 = K.

Cả 52 tệp cỡ 114×149 px; đã mở cả 52 bản chép (theo tên mã) nhìn tận mắt — lá nào cũng đúng như cột "Lá". **Trùng Rồng Hổ**: mỗi tệp cùng sha256 với `public/rongho/cards/<tên nguồn>` (đã so cả 52) — cùng bộ `base-card` của client.

| Mã | Lá | Nguồn | byte | sha256 |
|---|---|---|---|---|
| 0 | A♠ | `base-card/Card_1B.png` | 5.622 | `459a375b41ce235a5372a46a589436642c2d9a1ca03469b46082a892c02bdee6` |
| 1 | A♣ | `base-card/Card_1T.png` | 5.342 | `2c50e2c95828bb7736a46071d7c8a7baafbd7821e3c0873af9abae4a3289d747` |
| 2 | A♦ | `base-card/Card_1R.png` | 4.932 | `fb1435b938c18a235861d824a0b282be6dec23443f3451f42ed447cc43e14d8c` |
| 3 | A♥ | `base-card/Card_1C.png` | 5.063 | `0763505f435a2a7bb1615fe26398a250f782f0a265b7f6c3879410c82a2230f9` |
| 4 | 2♠ | `base-card/Card_2B.png` | 5.521 | `2223439bb84c58e1aaadab5746594835ff34cc52e02bfce2cd0acc22e75ba8fc` |
| 5 | 2♣ | `base-card/Card_2T.png` | 5.230 | `0aa7e841035dd2b23f3f78df58340e82d4c9ea44c63b41d25d8c91b1a8c1d8c0` |
| 6 | 2♦ | `base-card/Card_2R.png` | 4.820 | `a186f5ad2eaada66ab801318f4efbdb86880c33398bfd9e2d0ea6371da30a461` |
| 7 | 2♥ | `base-card/Card_2C.png` | 4.965 | `c96345a1d289f8350c449c1a6e3eb5bc50e50d2ce0d291dc5f074daf8b536e2a` |
| 8 | 3♠ | `base-card/Card_3B.png` | 5.568 | `e5de7d877605b4aa36c3fcbe04de8d9988f9ef268349c157a82f19edf55b9ad5` |
| 9 | 3♣ | `base-card/Card_3T.png` | 5.303 | `c01eff4e38b8576c5b2f9dfe6b14a777b87ee2ae782ffe7c82a5e03a11e48f7b` |
| 10 | 3♦ | `base-card/Card_3R.png` | 4.912 | `803372936397e55ae4d796ca4747560be526f3cbc85b27c425edaaa4577139cd` |
| 11 | 3♥ | `base-card/Card_3C.png` | 5.064 | `1045926e7f69abd2a179e44b4f3058f4d682bfbc253b13ad66672d9f2ae5eb86` |
| 12 | 4♠ | `base-card/Card_4B.png` | 5.473 | `7c8d8f3e0dbd7cd52824a8ecdbf1fa2010f4758092402ed93bb89aed05550c85` |
| 13 | 4♣ | `base-card/Card_4T.png` | 5.174 | `15f827a0e7a2aab0f16ff911b59d511a7e4d2dd9e386bdf3138c57b619d65e13` |
| 14 | 4♦ | `base-card/Card_4R.png` | 4.773 | `57c274d49ec5e4ce65d9f97655f8081de992231ed53a0aafb77cb1f525c0c3c1` |
| 15 | 4♥ | `base-card/Card_4C.png` | 4.895 | `2ef93c8e14e2fb42c64c44ce46d9399976ad0140b13cd42fc60b7e3ec34739d9` |
| 16 | 5♠ | `base-card/Card_5B.png` | 5.493 | `45379c973eed6aa5b4e20bbdbd60eb51248149c0b114af915eb972dffcc297e7` |
| 17 | 5♣ | `base-card/Card_5T.png` | 5.199 | `bd96d2acb10db3e2453195eed872dddaea5ee7f084e433db9aacd321ccb37c53` |
| 18 | 5♦ | `base-card/Card_5R.png` | 4.800 | `d4dff2614e97f881413a7cc7cfe442b78bbb042b70e658bb5fd1003246a62837` |
| 19 | 5♥ | `base-card/Card_5C.png` | 4.956 | `358bb90cae576f2b768d3103ef4c3947c80ec75a36d8dd451477e4126cf09b67` |
| 20 | 6♠ | `base-card/Card_6B.png` | 5.573 | `df39143d92c36f0a1d6cad05ce31f4e09cf8a54b1c469045abbeda35b57c2684` |
| 21 | 6♣ | `base-card/Card_6T.png` | 5.272 | `d3914639832950bb2533b3d3e49a2c075dc7e8bbe8b7ff23f5461454124e010b` |
| 22 | 6♦ | `base-card/Card_6R.png` | 4.845 | `dc382c6356e672353241dcdc7fcb899803e03b50d37fd3e74cf7d8e230f8ee08` |
| 23 | 6♥ | `base-card/Card_6C.png` | 5.017 | `ca862314558a63a405ed9ef804e96d6f50c192b710038a8e39a3f75ed4272be3` |
| 24 | 7♠ | `base-card/Card_7B.png` | 5.461 | `92e9c8938a3672ee3e03b9967a98a4c0f4d6cd888f18e6ec674f69046336a992` |
| 25 | 7♣ | `base-card/Card_7T.png` | 5.164 | `aa6471a7cdb1ff5d86fa506bdc90c11e9a943b16dea82ea708eadab751454de1` |
| 26 | 7♦ | `base-card/Card_7R.png` | 4.765 | `9e22c638f359b43d92bf79b9c20e770fd3ae123856e74bf625e9a5a9a85e6ce4` |
| 27 | 7♥ | `base-card/Card_7C.png` | 4.898 | `746817e41a13a2e5e4ed71fa7f1d162acd7bf87741165e96997107cb414f530b` |
| 28 | 8♠ | `base-card/Card_8B.png` | 5.662 | `c315f2a9f7cf0ab410ae0f1d4d7e4f84ec6cbc1e84306a62dc492d4dc1a6cecc` |
| 29 | 8♣ | `base-card/Card_8T.png` | 5.373 | `20d6b6fc8c3dee6169c38133fe53a218521337e45a6c4e05184ac96ae1836925` |
| 30 | 8♦ | `base-card/Card_8R.png` | 4.939 | `2d89bc002f1c5bb063c5d75ce07c1e08eea9a7a7c05890491437e5f3cd037890` |
| 31 | 8♥ | `base-card/Card_8C.png` | 5.108 | `d523880a9b58725907fcb274426dcce702cdd91c1709e5b80cc8ff975998b2d3` |
| 32 | 9♠ | `base-card/Card_9B.png` | 5.539 | `9f255b21ac2a71fb7e48e57e5730f54f325b950ff1c139c3a40883df5c536668` |
| 33 | 9♣ | `base-card/Card_9T.png` | 5.235 | `ece7a03f863cf60af122a24dd4912ee94d62d3c8174fe813afc78dcf601fedec` |
| 34 | 9♦ | `base-card/Card_9R.png` | 4.817 | `b39e1434cb44970903543e017208113601adc309d1bb943f482cae1a7ceea64c` |
| 35 | 9♥ | `base-card/Card_9C.png` | 5.021 | `6f542d47bba7dd0e5c9283f0588b1d5895428670b081a043b17e25fbebb4e2be` |
| 36 | 10♠ | `base-card/Card_10B.png` | 5.594 | `9a5985825896c17a8df25c32b8eeafc66c250fabc9c8da6416826d62d6c1a641` |
| 37 | 10♣ | `base-card/Card_10T.png` | 5.282 | `ed54a943099d387eb4f9f29422dcb9152facf5f304d05c8a7fc731d66a2c76ce` |
| 38 | 10♦ | `base-card/Card_10R.png` | 4.894 | `bc77d9b352e1387e6bbd9b9a6863b3118ebc540a1389b7eaea7c2da8ab400a30` |
| 39 | 10♥ | `base-card/Card_10C.png` | 5.041 | `d68e9b5b5e92c34b210de3b3cb693a109c7cc68536821844aadfd11e7e57fb60` |
| 40 | J♠ | `base-card/Card_11B.png` | 17.521 | `c653e0e73c54279b7833e158202a1f26dfe752b19166ec2e8f1f516c2adab7e3` |
| 41 | J♣ | `base-card/Card_11T.png` | 18.767 | `95fc5743deccf4a5d6a37372329357a3de89fe726ced9d7320467eaf5b8e3b62` |
| 42 | J♦ | `base-card/Card_11R.png` | 17.473 | `07e84939fa80ea0f0d0e82f9e8d18db51e968b8ff27577ab3aad781a8bff4857` |
| 43 | J♥ | `base-card/Card_11C.png` | 18.215 | `c0c82528b613e946285309c2e4d78b52cb602d2df9fa6bea32f8d3864b1bdaeb` |
| 44 | Q♠ | `base-card/Card_12B.png` | 20.770 | `eecb957ff53d4aad31666e96883630b9543c5de974239471110fd1f96783af96` |
| 45 | Q♣ | `base-card/Card_12T.png` | 17.736 | `d2a00dfb4003442e7c8894f368c7a37bc76bfc209ed7cc3934614a4ede74de70` |
| 46 | Q♦ | `base-card/Card_12R.png` | 18.414 | `b22b133e35d14ec447fc6f00822b5a0a8716695f3c67e35787bb6b9937303162` |
| 47 | Q♥ | `base-card/Card_12C.png` | 19.537 | `c6d19621991591a3a10b261eeb20786a47ec39eda5abd79ecc71a480aa371461` |
| 48 | K♠ | `base-card/Card_13B.png` | 18.359 | `cb867ef8c455b7db0a2ce3f676558ddd1423ab88dabc3a998da24cfa35be6669` |
| 49 | K♣ | `base-card/Card_13T.png` | 18.363 | `5cc73ca4d958723c6ca576b336d937c809145ea9edb724c80db4655775d18363` |
| 50 | K♦ | `base-card/Card_13R.png` | 17.374 | `58924aef9f914d0c25bea22a15ddd94cfaab4070684f58ed3f71c8ea10b1c8b2` |
| 51 | K♥ | `base-card/Card_13C.png` | 18.067 | `acf673a79636b1db2288cb39d17fb89b42d58eb866656b3f43d14574b909162b` |

## 2. Kim Cương (gid 202, client gọi `TRUNGPS`) — `kimcuong/`

### 2.1 Ảnh của game

| Tệp | Nguồn | px | byte | Hình gì · chỗ client vẽ | sha256 |
|---|---|---|---|---|---|
| `kimcuong/title.png` | `slot_kimcuong/data/sprites/main/tps_text_game.png` | 378×163 | 103.607 | Chữ tựa KIM CƯƠNG (hai viên kim cương xanh, đỏ + chồng xu). Node `tps_text_game` của `slot_kimcuong/data/prefab_kimcuong.prefab`. | `fc05ebd3a5e1379a4c76490e030434de28a5dd68036af198f468fe0d0fce74ff` |
| `kimcuong/jackpot-nohu.png` | `base-nohu/sprites/nohu_big_txt.png` | 805×552 | 155.197 | Chữ "NỔ HŨ" — cùng byte với `minipoker/jackpot-nohu.png`. Node `nohu/root/nohu_big_txt` của `prefab_kimcuong.prefab`. | `4985691041c179c3d4f5f2ea4080a6cc1b7d88764ed8be35985349e0a261cc66` |
| `kimcuong/stake-active.png` | `slot_kimcuong/data/sprites/main/tps_btnmoney_active.png` | 75×56 | 3.418 | Nền nút mức cược ĐANG chọn — cùng byte với `minipoker/stake-active.png`. Node `bet_panel/btn_chips/tog_*/checkmark`; chữ là Label; `chip_values = [100, 1e3, 1e4]` (`KimCuongGameView.ts:54`). | `7029fcce58c76d7c14b486f243e1ffe62231c312774c7f1b479ed5d2bfafd903` |
| `kimcuong/stake-inactive.png` | `slot_kimcuong/data/sprites/main/tps_btnmoney_inactive.png` | 76×56 | 1.718 | Nền nút mức cược CHƯA chọn — cùng byte với `minipoker/stake-inactive.png`. | `e6d72caad755d96b8666b1c01f68f5f708ea35d72d8007e0e4e64e4cbbbaac02` |

### 2.2 Ký hiệu — `kimcuong/symbol-<mã>-<tên>.png`

Bằng chứng:
1. Ô `sbs` đi vào `receiveData`: `slot_kimcuong/_restored_scripts/r000/KimCuongMessageHandler.ts:60-61`.
2. Mỗi mã thành `KimCuongItem.decodeItem(mã)`: `KimCuongGameView.ts:297-303`.
3. Tên ảnh `tps_symbol_<mã>`: `KimCuong_SlotMachineItemView.ts:25-31`; máy vẽ frame `loaded_item_normal` cùng tên: `:75-83` (khai báo `KimCuongGameView.ts:96`). Hai prefab (`prefab_kimcuong.prefab`, `prefab_kimcuong_portrait.prefab`) điền đúng `slot_kimcuong/data/sprites/symbol/tps_symbol_0..5.png`, theo thứ tự mã.
4. Tên server: `backend/src/Games.Slots/KimCuong/Classic/KimCuongClassicMachine.cs:13-21`.
5. Màu: đã mở cả 6 ảnh xem. Bảng trả trong ảnh hướng dẫn của client `slot_kimcuong/data/sprites/main/lc_kc.png` (đọc trên vùng cắt ra nền đen) khớp `KimCuongClassicMachine.cs:33-41`: WILD×3 = JACKPOT, "Thay thế được cho mọi symbol khác" · xanh dương×3 X85 · cam×3 X20 · xanh lá×3 X7, ×2 X0.8 · tím×3 X3, ×2 X0.4 · đỏ không có dòng nào.

| Mã | Server | Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|---|
| 0 | `Wild` | `kimcuong/symbol-0-wild.png` | `slot_kimcuong/data/sprites/symbol/tps_symbol_0.png` | 82×60 | 7.418 | Chữ WILD vàng trên viên kim cương xanh | `9e1d1a52987f09934270dec997a05a119c5c1330fae1f259b9add7981b2e6f7b` |
| 1 | `Blue` | `kimcuong/symbol-1-blue.png` | `slot_kimcuong/data/sprites/symbol/tps_symbol_1.png` | 60×60 | 7.344 | Viên tròn xanh dương | `040143ae217b5bdc6f7a11e67857ac5dc8ee5a0d209d60e1a65378caa10d4350` |
| 2 | `Red` | `kimcuong/symbol-2-red.png` | `slot_kimcuong/data/sprites/symbol/tps_symbol_2.png` | 61×59 | 7.226 | Viên ngũ giác đỏ hồng | `230819124be95f96b00529c941893f035c8d35932d6c17777d567e1013df2794` |
| 3 | `Orange` | `kimcuong/symbol-3-orange.png` | `slot_kimcuong/data/sprites/symbol/tps_symbol_3.png` | 67×60 | 6.525 | Viên lục giác cam | `197ac2e22f621be206034aacff5179df6a691e5d5d41d4c5709e59bd44c488a7` |
| 4 | `Green` | `kimcuong/symbol-4-green.png` | `slot_kimcuong/data/sprites/symbol/tps_symbol_4.png` | 60×60 | 8.089 | Viên vuông xanh lá | `61b5b8525d3f19116073c0259225277929ffa33384459dda40781cda76798244` |
| 5 | `Purple` | `kimcuong/symbol-5-purple.png` | `slot_kimcuong/data/sprites/symbol/tps_symbol_5.png` | 59×59 | 6.517 | Viên bát giác tím | `5365f025734babc39051dd2eea4b6dacb753cefd7c4ae439a5660bbbc5d39d62` |

## 3. Dragon Ball (gid 219) — `dragonball/`

### 3.1 Ảnh của game

| Tệp | Nguồn | px | byte | Hình gì · chỗ client vẽ | sha256 |
|---|---|---|---|---|---|
| `dragonball/frame-with-logo.png` | `dragonball/data/sprites/main-portrait/db_bg.png` | 720×763 | 203.760 | Khung máy bản dọc: logo DRAGON BALL và hai đầu rồng Thần Long ở đỉnh, hai ô máy trống (3 cuộn trả + 2 cuộn hệ số). Node `db_bg` của `dragonball/data/prefab_dragonball_portrait.prefab`. Bundle không có logo rời — đây là chỗ duy nhất logo ở cỡ lớn (mục 5). | `098e5673eff02b091b2d75e1b6ab172f863e3ed5c8dffd14b02fe12d731a2571` |

Dragon Ball không có ảnh rời cho chữ JACKPOT, nút mức cược hay ô sảnh — xem mục 5.

### 3.2 Ký hiệu — `dragonball/symbol-<mã>-<tên>.png`

Bằng chứng:
1. Ô `sbs` đi vào `receiveData`: `dragonball/_restored_scripts/r000/DragonBallMessageHandler.ts:59,62`.
2. Mỗi mã thành `DragonBallItem.decodeItem(mã)`: `DragonBallGameView.ts:302-306`.
3. Tên ảnh `dball_symbol_1_<mã>`: `DragonBall_SlotMachineItemView.ts:21-27`; máy vẽ frame `loaded_item_normal` cùng tên: `:87-95` (khai báo `DragonBallGameView.ts:100`). Hai prefab (`prefab_dragonball.prefab`, `prefab_dragonball_portrait.prefab`) điền đúng `dragonball/data/sprites/symbols/dball_symbol_1_0..8.png`, theo thứ tự mã. (Khi cuộn dừng và khi sáng dòng thắng, client còn chạy Spine cùng tên `dragonball/data/fx/symbols/dball_symbol_1_<mã>.json`: `DragonBall_SlotMachineColumn.ts:56-59, 183-189`, `DragonBall_SlotMachineItemView.ts:97-124`; mảnh Spine cùng cỡ ~111 px nên ảnh tĩnh là bản rõ nhất.)
4. Tên server: `backend/src/Games.Slots/DragonBall/DragonBallMachine.cs:12-20`. Phụ: danh sách `limited_random_symbols = [4, 5, 6, 8]` của client (`DragonBall_SlotMachineItemView.ts:56`) đúng là nhóm ×3, ×5, ×10, Frieza — cùng bộ với `MultiplierReel` của server (`DragonBallMachine.cs:51`). Danh sách này chỉ dùng khi ô bật `is_limit_random` (`:61-63`), mà trong hai prefab không ô nào bật, nên nó chỉ chứng thêm cho tên ký hiệu, không chứng minh cuộn nào chứa gì.
5. Hình: đã mở cả 9 ảnh xem.

| Mã | Server | Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|---|
| 0 | `Goku` | `dragonball/symbol-0-goku.png` | `dragonball/data/sprites/symbols/dball_symbol_1_0.png` | 112×113 | 24.778 | Goku tóc vàng (Siêu Xayda), nền đỏ | `09155493c220ceb111e185e3722ec20a5a8e94a373750271ead9503bca79eb0f` |
| 1 | `Vegeta` | `dragonball/symbol-1-vegeta.png` | `dragonball/data/sprites/symbols/dball_symbol_1_1.png` | 116×115 | 20.267 | Vegeta, nền xanh dương | `702cd8d9c7d5f3f62e94ebdae0cea0ec19db5311c047786e178453bb8e837c18` |
| 2 | `Piccolo` | `dragonball/symbol-2-piccolo.png` | `dragonball/data/sprites/symbols/dball_symbol_1_2.png` | 116×116 | 21.000 | Piccolo, nền xanh lá | `a61480b302eb90f7a7256e662cd46c2224afd476f427187029c292b6be905b4f` |
| 3 | `Gohan` | `dragonball/symbol-3-gohan.png` | `dragonball/data/sprites/symbols/dball_symbol_1_3.png` | 116×116 | 18.396 | Gohan nhỏ đeo băng đầu, nền trắng | `118f976502c7b1bbf9d37ea3f10b0a7dd48d723cbe4968c0cdb618c74580d58a` |
| 4 | `Times3` | `dragonball/symbol-4-x3.png` | `dragonball/data/sprites/symbols/dball_symbol_1_4.png` | 86×72 | 5.614 | Chữ X3 (bạc ánh màu) | `97698041d7da14b848c27b7d1ea044eb096ba9f7c9639ac69697010a2f3edc54` |
| 5 | `Times5` | `dragonball/symbol-5-x5.png` | `dragonball/data/sprites/symbols/dball_symbol_1_5.png` | 81×69 | 5.714 | Chữ X5 (cam lửa) | `48f876eabaa9195e11d65d954ebac328b4227adee24685756e230ddc14dcb38f` |
| 6 | `Times10` | `dragonball/symbol-6-x10.png` | `dragonball/data/sprites/symbols/dball_symbol_1_6.png` | 112×73 | 9.421 | Chữ X10 (vàng) | `c35b3a46c9b18b57ce66dbc2b8849791e6b15a0bb2d2a091be4aa9fb0a19dcb2` |
| 7 | `Wild` | `dragonball/symbol-7-wild.png` | `dragonball/data/sprites/symbols/dball_symbol_1_7.png` | 95×110 | 8.605 | Chữ Hán 悟 + chữ WILD | `c10061f789e6596199f0ef44d15abace8cbb7bdac3fd179947eedecc6f3b8c09` |
| 8 | `Frieza` | `dragonball/symbol-8-frieza.png` | `dragonball/data/sprites/symbols/dball_symbol_1_8.png` | 116×116 | 13.804 | Frieza, nền tím | `e47c81fc725908bbfa48f6611077cbf00d926ac980101b912163f91f3e1d6c76` |

## 4. Sảnh — `lobby/`

Bằng chứng:
- **Ô game ở sảnh** (`ico_*`): `ico-game-pack/data/prefabs/ico_mnpk.prefab` (gameID 199, sprite `lobby/data/sprites/logos/logo_slot_199.png`, `LazyLoadObserver` khoá `ic_slot_199`), `ico_kimcuong.prefab` (202, `logo_slot_202.png`, `ic_slot_202`), `ico_dragonball.prefab` (219, chỉ Spine, `ic_db`).
- Sảnh tải `ico-game-pack` rồi gói thêm `ico-game-pack-high-res` (`base/_restored_scripts/r000/Define.ts:298-308, 319-320`); `base/_restored_scripts/r002/LazyLoadObserver.ts:41-43` thay sprite của ô bằng sprite cùng khoá trong gói đó ⇒ ô người chơi thấy là `ico-game-pack-high-res/data/sprites/logo_slot_199.png` / `logo_slot_202.png`: màu thật (~20.000 màu), còn bản `lobby/data/sprites/logos/` bị nén còn 256 màu. Đã chép bản high-res.
- **Nút menu mini game** (nút nổi trong sảnh): `minigame/data/prefabs/mini_game_node.prefab`, thành phần `MiniGameNodeController` — `btn_game_mini_poker` → nút `mng_minipoker`, `btn_game_kimcuong` → `mng_trungphucsinh`, `btn_game_db` → `mng_pokemon` (sprite `mng_dball.png`); bấm mở `MINIPOKER` / `TRUNGPS` / `DRAGONBALL`: `minigame/_restored_scripts/r002/MiniGameNodeController.ts:451-462`; `MINIPOKER: 199, TRUNGPS: 202, DRAGONBALL: 219`: `Define.ts:393-395`.
- **Icon bảng "Top hũ"**: `lobby/data/prefabs/slotTopJackpotView.prefab` — từng dòng có `gameID` và nút con `tophu_icon` mang ảnh `tophu_icon_<gid>.png`.
- Đã mở cả 8 ảnh xem.

| Tệp | Nguồn | px | byte | Hình gì · chỗ client vẽ | sha256 |
|---|---|---|---|---|---|
| `lobby/tile-199-minipoker.png` | `ico-game-pack-high-res/data/sprites/logo_slot_199.png` | 197×172 | 62.251 | Ô game MINI POKER ở sảnh (máy xèng có hàng lá bài, khung xanh, ô tiền hũ trống có dấu $). Khoá `ic_slot_199`. | `3c36ddf1b23de025f8f4e59980e892b06d412e36cde1d5c68d82eb444bd71b09` |
| `lobby/tile-202-kimcuong.png` | `ico-game-pack-high-res/data/sprites/logo_slot_202.png` | 197×173 | 61.990 | Ô game KIM CƯƠNG ở sảnh (viên kim cương + vòm vàng, khung tím, ô tiền hũ trống). Khoá `ic_slot_202`. | `b188c54b43ba5deefaca04bf9d059c6b8f2d7b65841d3050c627579dfb238b35` |
| `lobby/minigame-menu-199-minipoker.png` | `minigame/data/sprites/minigamenode/mng_minipoker.png` | 99×77 | 9.208 | Nút Mini Poker trong menu mini game nổi (máy xèng + chữ MINI POKER). Node `mng_minipoker` (= `btn_game_mini_poker`). | `13adda0aa1eb18e7cc7600f64c0f944910c48a540041eb14a74808f5ecab853f` |
| `lobby/minigame-menu-202-kimcuong.png` | `minigame/data/sprites/minigamenode/mng_trungphucsinh.png` | 87×79 | 11.054 | Nút Kim Cương trong menu mini game (hai viên kim cương + chữ KIM CƯƠNG). Node `mng_trungphucsinh` (= `btn_game_kimcuong`). | `4e18dfda86eaf839850d98a17e132eae4e092efd62c8cc06cd6e39d6a7e6a211` |
| `lobby/minigame-menu-219-dragonball.png` | `minigame/data/sprites/minigamenode/mng_dball.png` | 95×92 | 15.160 | Nút Dragon Ball trong menu mini game (logo DRAGON BALL + rồng + chữ DRAGONBALL). Node `mng_pokemon` (= `btn_game_db`). | `0ab04be008946f5604b22c71e0729635b488f320d697fa4ed79a9bd6b1283a46` |
| `lobby/top-jackpot-199-minipoker.png` | `lobby/data/sprites/logos/tophu_icon_199.png` | 52×49 | 3.811 | Icon nhỏ Mini Poker trong bảng "Top hũ". Node `tophu_item_view-mini-poker` (gameID 199). | `8b5e37e3c676d03d20ef05fd0ee728d17fdf0b1fd33305ce7d8157de7cb5b22d` |
| `lobby/top-jackpot-202-kimcuong.png` | `lobby/data/sprites/logos/tophu_icon_202.png` | 52×49 | 3.822 | Icon nhỏ Kim Cương trong bảng "Top hũ". Node `tophu_item_view-mario` (gameID 202). | `ed33a8a6ba01c0bc1de96031cab474578ad38bf5fb5e35f5d80ac273e647964e` |
| `lobby/top-jackpot-219-dragonball.png` | `lobby/data/sprites/logos/tophu_icon_219.png` | 52×49 | 4.183 | Icon nhỏ Dragon Ball (Thần Long) trong bảng "Top hũ". Node `tophu_item_view-pokemon` (gameID 219). | `7564beb28ab79ebd4fdba7b4fec183c03a1c2c159a20ff4adf63e187c7b3af06` |
| `lobby/top-jackpot-204-thantai.png` | `lobby/data/sprites/logos/tophu_icon_204.png` | 52×49 | 3.952 | Icon nhỏ Thần Tài trong bảng "Top hũ" (Slot lớn, docs/THIET-KE-SLOT-LON.md). Node `tophu_item_view-dc` (gameID 204). Trang admin dùng làm huy hiệu của game. Thêm 2026-11-06. | `6103307138f06f4f6d26eb2f5ec4a9a6d5b76c0ee9355f1254e0878abce9c872` |
| `lobby/top-jackpot-205-thuycung.png` | `lobby/data/sprites/logos/tophu_icon_205.png` | 52×49 | 3.840 | Icon nhỏ Thủy Cung trong bảng "Top hũ" (nhân vật hoạt hình đội vương miện, không chữ). Node `tophu_item_view-angrybird` (gameID 205). Trang admin dùng làm huy hiệu của game. Thêm 2026-11-06. | `bd5db31d2ec4f0d11ee2dd29b5854c4d02a2c1879aa3362035745505bf2832ad` |
| `lobby/top-jackpot-218-avenger.png` | `lobby/data/sprites/logos/tophu_icon_218.png` | 52×49 | 3.707 | Icon nhỏ Avenger trong bảng "Top hũ" (Captain Marvel, chữ AVENGERS). Node `tophu_item_view-naruto` (gameID 218, `lobby/data/prefabs/slotTopJackpotView.prefab`). Trang admin dùng làm huy hiệu của game. Thêm 2026-11-06. | `394301e4f4136541c5ab2bc8672cdebfbdd0494811d3898ed4ae6bcded8e997f` |
| `lobby/top-jackpot-217-haitac.png` | `lobby/data/sprites/logos/tophu_icon_217.png` | 52×49 | 4.130 | Icon nhỏ Hải Tặc trong bảng "Top hũ" (thuyền trưởng hải tặc râu rậm, mũ đen lông đỏ, nền tàu cháy). Dòng `gameID: 217` (`lobby/data/prefabs/slotTopJackpotView.prefab:3768`; docs/HOP-DONG-SLOT-LON.md §12.9). Trang admin dùng làm huy hiệu của game. Thêm 2026-11-07. | `17895bd592bda7f7e284cd23b17823381ec67cb5ab4cae5acba805a182736603` |

## 5. Không có ảnh rời — không chép

| Thứ được hỏi | Client có gì | Ghi chú |
|---|---|---|
| Ô sảnh Dragon Ball | `ico_dragonball.prefab` chỉ vẽ Spine `ico-game-pack/data/spine/icon_db/dragonball.skel` (gói high-res: `ico-game-pack-high-res/data/spine/icon_db/dragonball.png`, atlas 1024×256 gồm mảnh nhân vật, logo, khung) | Thay bằng `lobby/minigame-menu-219-dragonball.png` và `lobby/top-jackpot-219-dragonball.png` |
| Logo rời Dragon Ball | Bundle `dragonball` không có; logo in sẵn trên khung `main-portrait/db_bg.png` (đã chép: `dragonball/frame-with-logo.png`) và bị cắt đôi trên `main/db_bg_4.png` (trái, "DRAGO") + `main/db_bg_6.png` (phải, "ONBALL") của nền ngang 4 mảnh | Logo nhỏ: `lobby/minigame-menu-219-dragonball.png` |
| Chữ JACKPOT / BIG WIN Dragon Ball | Chỉ là vùng `JACKPOT` (1042×271 tại 2,1523) và `BW` (875×283 tại 2,1238) trong atlas Spine `dragonball/data/fx/special_effect/BW_va_JP export.png` (2004×1796, 654.466 byte) của `Dragon_JP.json` / `BW.json` | Không phải ảnh rời, quá 400 KB ⇒ không chép; cắt được theo toạ độ trên nếu cần |
| Nút mức cược Dragon Ball | Spine `dragonball/data/fx/ui/100.json`, `1K.json`, `10K.json` (hoạt cảnh `disable` / `active`) ghép từ atlas `fx/ui/UI.png` 256×288 (vùng `ball`, `ball-active`, `100`, `100_active`, `1k`, `1k_active`, `10k`, `10k_active`); bản dọc `fx/bet-button-portrait/chon muc cuoc.png` | Không có ảnh rời ⇒ không chép |
| Chữ "100 / 1K / 10K" trên nút Mini Poker, Kim Cương | Label văn bản vẽ đè lên nền nút (`node_text_money_2` của `prefab_minipoker.prefab`) | Đã chép hai nền nút; trang tự viết chữ |
| Ký hiệu Thần Tài (204) | Không có ảnh tĩnh: mỗi ký hiệu là một skeleton Spine (`slot_thantai/data/fx/thantai_symbols/thantai_symbol_1_<n>.json`) ghép nền, chữ, viền từ atlas `thantai_symbols.png` / `symbols_packed.png` | Không chép, không ghép lại: trang vẽ một chữ trên nền màu cho mỗi mã (`MiniSlot.tsx`, `THAN_TAI`; `minislot.css`, `.ms-tt`). Logo Thần Tài cũng không có ảnh rời ⇒ trang viết tên game |
| Ký hiệu cỡ lớn hơn | Kim Cương chỉ có frame 59–82 px; mảnh Spine Dragon Ball (`fx/symbols/Symbol_DB_3.8.png`) cùng cỡ ~111 px với ảnh tĩnh | Đã chép bản tĩnh lớn nhất có |
| Lá nhoè / ký hiệu nhoè lúc quay | `slot_mnpk/data/sprites/cardblur/Card_*_blur.png`, `tps_symbol_blur_*`, `dball_symbol_blur_1_*` | Không cần cho trang ⇒ không chép |
| Bảng hướng dẫn / bảng trả | `slot_kimcuong/data/sprites/main/lc_kc.png` (922×2671, 408.054 byte), `slot_mnpk/data/sprites/main/tut_mnpk.png`, `dragonball/data/sprites/help*/tut_*` | Không được hỏi; `lc_kc.png` chỉ dùng làm bằng chứng bảng trả (mục 2.2) |

## 6. Bỏ vì in thương hiệu nhà vận hành cũ

- `base-card/Card_bc.png` (lưng bài, in chữ "SUN.WIN") — không chép. Mini Poker cũng không bao giờ vẽ nó: mã 0–51 luôn cho số 1–13 nên `getResourceName` không trả `Card_bc` (`MauBinh_CardLib.ts:60`), và 52 frame của `loaded_card_normal` không có nó. (Rồng Hổ cũng đã bỏ tệp này.)
- Cả 93 ảnh đã chép đều đã mở xem (icon Thần Tài: mặt Thần Tài vàng, không chữ; bảy ký hiệu và icon Thủy Cung: mục 7) (hai nền nút và chữ NỔ HŨ của Kim Cương cùng byte với bản Mini Poker đã xem) — không ảnh nào in "SUN" / "SUNWIN" hay thương hiệu khác của nhà vận hành cũ.

## 7. Thủy Cung (gid 205, Slot lớn) — `thuycung/`

Bằng chứng:
1. Ô `sbs` (15 mã) của kết quả quay đi vào lưới 5×3, hàng 0 dưới cùng: `docs/HOP-DONG-SLOT-LON.md` §11.2 (`slot_thuycung/_restored_scripts/r000/MIB_SlotMachineCmp.ts:70-79`).
2. Mỗi mã thành `MIBItem.decodeItem(mã)`; tên ảnh `thuycung_symbol_<type>_<mã>`, `type = 1` cho mọi mã trừ mã 2, mã 2 lấy theo mức cược (`getBetType()` = vị trí mức trong `bet_array` + 1: 100 → 1, 1.000 → 2, 10.000 và chơi thử → 3): `slot_thuycung/_restored_scripts/r000/MIB_SlotMachineItemView.ts:31-37`, `MIBFullScreenGameView.ts:232-234`.
3. Tệp: `slot_thuycung/data/slot_sprites/symbols/thuycung_symbol_1_<mã>.png`, mã 0–6 (prefab `slot_thuycung/data/prefab_thuycung.prefab` điền đúng các tên đó). Mã 2 còn `thuycung_symbol_2_2.png` và `thuycung_symbol_3_2.png` cho hai mức kia — trang dùng bản mức 100 cho mọi mức (một mã một ảnh); không chép bản nhoè `thuycung_symbol_blur_*`.
4. Tên server: `backend/src/Games.Slots/ThuyCung/ThuyCungMachine.cs` (`Bottle` 0 … `Clam` 6).
5. Hình: đã mở cả 7 ảnh xem; không ảnh nào in thương hiệu.

| Mã | Server | Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|---|
| 0 | `Bottle` | `thuycung/symbol-0-bottle.png` | `slot_thuycung/data/slot_sprites/symbols/thuycung_symbol_1_0.png` | 241×260 | 63.246 | Chai thư tím buộc dây đỏ, chữ BONUS, khung tím | `5f12c93ba1df219e4d458be6670e8e1ce733a9025cc16e5134f1c4086f098c97` |
| 1 | `Jackpot` | `thuycung/symbol-1-trident.png` | `slot_thuycung/data/slot_sprites/symbols/thuycung_symbol_1_1.png` | 241×260 | 63.539 | Đinh ba vàng đỏ, chữ JACKPOT, khung tím | `616d1c02ae5f6f465b12dec01116362308585327b4ffab187c498ee45f55e285` |
| 2 | `Mascot` | `thuycung/symbol-2-mascot.png` | `slot_thuycung/data/slot_sprites/symbols/thuycung_symbol_1_2.png` | 241×260 | 50.934 | Linh vật của mức 100: hộp tròn xanh có hình cá | `287a2cbe12e352e9a6dc6c2b8c7e1a0846cc24258fb9ba2ee64c0bc996444784` |
| 3 | `Anglerfish` | `thuycung/symbol-3-anglerfish.png` | `slot_thuycung/data/slot_sprites/symbols/thuycung_symbol_1_3.png` | 241×260 | 59.045 | Cá răng nhọn đỏ, có cần đèn trên đầu | `0dacef8231e2e612ed1daf64cfdc16f918df96ef57f324b45f3d1b6bcc93c58e` |
| 4 | `OrangeFish` | `thuycung/symbol-4-orangefish.png` | `slot_thuycung/data/slot_sprites/symbols/thuycung_symbol_1_4.png` | 241×260 | 43.211 | Cá cam sọc | `7e4db1555036cd9d27c6ab20453969632df87b38eff524c55072285805b77206` |
| 5 | `Shell` | `thuycung/symbol-5-shell.png` | `slot_thuycung/data/slot_sprites/symbols/thuycung_symbol_1_5.png` | 241×260 | 34.368 | Sò hồng gắn viên ngọc tím | `0df9ac9cdd4025fd02f26bfa2bb6e12a0493998f3d3a0c91c74ba2eae788c80d` |
| 6 | `Clam` | `thuycung/symbol-6-clam.png` | `slot_thuycung/data/slot_sprites/symbols/thuycung_symbol_1_6.png` | 241×260 | 67.598 | Sò mở ngậm ngọc trai, chữ FREE SPINS, khung tím | `852d9b6a2b146f8cb184d9a75a30ef9d5f05d8d2b994b2fb78d4b46e0585261f` |

## 8. Avenger (gid 218, Slot lớn) — `avenger/`

Bằng chứng:
1. Ô `sbs` (15 mã) của kết quả quay đi vào lưới 5×3, hàng 0 dưới cùng: `docs/HOP-DONG-SLOT-LON.md` §13.2 (`slot_avenger/_restored_scripts/r000/Diablo_SlotMachineCmp.ts:54-62`).
2. Mỗi mã thành ảnh `avenger_symbol_1_<mã>` (`slot_avenger/_restored_scripts/r000/Diablo_SlotMachineItemView.ts:29-35`). Mảng ảnh của màn chính chỉ có bộ `_1_`, theo mã 0..14 (`loaded_item_normal`, `slot_avenger/data/scene_avenger.scene:21275`, trong component ở `:21208`); bộ `avenger_symbol_2_*`, `_3_*` có trong bundle nhưng không cảnh nào tham chiếu (so uuid) ⇒ một bộ ảnh cho mọi mức cược. Không chép bản `expanding_wild_*` (hoạt hình Spine phủ cột).
3. Tệp: `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_<mã>.png`, mã 0–14.
4. Tên server: `backend/src/Games.Slots/Avenger/AvengerMachine.cs` (`WildMarvel` 0 … `Free` 14).
5. Hình: đã mở cả 15 ảnh xem (ảnh ghép lúc khảo sát); không ảnh nào in thương hiệu nhà vận hành cũ.

| Mã | Server | Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|---|
| 0 | `WildMarvel` | `avenger/symbol-0-wild-marvel.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_0.png` | 160×160 | 54.985 | Captain Marvel, chữ WILD, khung xanh viền bạc | `a230eafab5408b9104361c5f413764a863158c923350186fac4c69dd68009679` |
| 1 | `WildIronMan` | `avenger/symbol-1-wild-ironman.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_1.png` | 185×185 | 52.085 | Mũ Iron Man đỏ vàng, chữ WILD, khung xanh viền bạc | `5f0194108caf46cc25814c59930c180c8787096937cef40525061e74683430f3` |
| 2 | `Jackpot` | `avenger/symbol-2-jackpot.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_2.png` | 181×175 | 37.674 | Chữ A vàng của Avengers, chữ JACKPOT, không khung | `14944bfd482b1e083924a35740565189487b8a2310f7829b73630bfdd0306c38` |
| 3 | `SpiderMan` | `avenger/symbol-3-spiderman.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_3.png` | 185×185 | 43.262 | Mặt Spider-Man, khung bạc nền xanh | `0835db83fcd112e23212d9ed04d52b748776c79aa1c61be656a57b5fff917bbb` |
| 4 | `BlackWidow` | `avenger/symbol-4-blackwidow.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_4.png` | 185×185 | 45.528 | Black Widow tóc vàng, khung bạc nền xanh | `67b0b5ec28f70228583bb109bb63e5cb180d78e34a3c9882667230525eb8e1b9` |
| 5 | `Rocket` | `avenger/symbol-5-rocket.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_5.png` | 185×185 | 45.079 | Rocket (gấu mèo), khung bạc nền xanh | `cb4d16561122b97892f7590a4abfb98ed801c357edd9b0d30bcdc80db238b6ff` |
| 6 | `Groot` | `avenger/symbol-6-groot.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_6.png` | 185×185 | 42.211 | Groot nhỏ, khung bạc nền xanh | `5a195bd2858dcc392dd7947eaf75c5ff53917c28e8edb85f6529bbe7b2197aa0` |
| 7 | `AntMan` | `avenger/symbol-7-antman.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_7.png` | 185×185 | 43.520 | Mũ Ant-Man, khung bạc nền xanh | `332b5bfad6515de5fb010d0364392e7e0e7d6effb498ad6f91a7326c08e0f1b6` |
| 8 | `Hammer` | `avenger/symbol-8-hammer.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_8.png` | 185×185 | 25.405 | Búa Thor, không khung | `3eff8ebe541ef64cb3895f81b8468eb1b64769c19e1c76de4dd4025e6efbb90d` |
| 9 | `Shield` | `avenger/symbol-9-shield.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_9.png` | 185×185 | 25.305 | Khiên Captain America, không khung | `1cfe0ac2ff413b6aeb8301fb90e080932c8983eea0cd65e781f5c7717e52477c` |
| 10 | `Eye` | `avenger/symbol-10-eye.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_10.png` | 185×185 | 30.321 | Mắt Agamotto vàng, ngọc xanh lá, không khung | `19fa66ea0a897b4b7608705ec179ec7317b813548cf7754e54e754af4e4c7b23` |
| 11 | `Crystal` | `avenger/symbol-11-crystal.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_11.png` | 185×185 | 24.824 | Mảnh tinh thể đen viền bạc, không khung (tên chưa chắc: hợp đồng §13.2) | `80b82d6d7b9b82ca03103ff9b3060bbaee1235344d70be1e69ff942ddc535b2f` |
| 12 | `Hulk` | `avenger/symbol-12-hulk.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_12.png` | 185×185 | 43.106 | Hulk, khung bạc nền xanh | `34783e430af0aff56b8a659c1e7d1d413172dc78e4a1e077e631a32c8d69ea09` |
| 13 | `Gauntlet` | `avenger/symbol-13-gauntlet.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_13.png` | 185×185 | 50.944 | Găng vô cực vàng, chữ BONUS, khung xanh | `841662f4b25662dcbe011c5e1cac631b01601a3a62f5d8ab3da4cdf5536cad9a` |
| 14 | `Free` | `avenger/symbol-14-free.png` | `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_14.png` | 185×185 | 41.915 | Iron Man, chữ FREE, khung bạc | `3ce5a513da16eb4d4f21a7a42b42f8baf964de992fa22f2d662db0527668de84` |

## 9. Hải Tặc (gid 217, Slot lớn) — `haitac/`

Bằng chứng:
1. Ô `sbs` (15 mã) của kết quả quay đi vào lưới 5×3, hàng 0 dưới cùng: `docs/HOP-DONG-SLOT-LON.md` §12.2 (`slot_haitac/_restored_scripts/r000/BigCity_SlotMachineCmp.ts:72-81`).
2. Mỗi mã thành ảnh `haitac_symbol_<bộ>_<mã>`, bộ = phòng: 1.000 → bộ 1, 10.000 → bộ 2, 100.000 và chơi thử → bộ 3 (`slot_haitac/_restored_scripts/r000/BigCity_SlotMachineItemView.ts:29-33`); chỉ mã 2–8 đổi hình theo bộ, mã 0, 1, 9, 10 giống hệt ở ba bộ (đo điểm ảnh, hợp đồng §12.2). Trang admin dùng **bộ 1** (phòng 1.000, HT14). Lượt miễn phí của client hiện bằng bộ `haitac_symbol_free_*` (cùng mã, hình khác) — không chép: trang admin đặt lệnh cho lượt trả tiền, chuỗi miễn phí không nhận lệnh (HT15).
3. Tệp: `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_<mã>.png`, mã 0–10.
4. Tên server: `backend/src/Games.Slots/HaiTac/HaiTacMachine.cs` (`Wild` 0 … `Flask` 10).
5. Hình: đã mở cả 11 ảnh xem; không ảnh nào in thương hiệu nhà vận hành cũ.

| Mã | Server | Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|---|
| 0 | `Wild` | `haitac/symbol-0-wild.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_0.png` | 190×157 | 58.961 | Thuyền trưởng hải tặc bịt mắt, mũ lông đỏ, chữ WILD vàng; chỉ cuộn 2–4, phủ cả cột | `5fe5be6ed393f4ff7708020944dcc1c71964104466f5db928020c283786511ec` |
| 1 | `Jackpot` | `haitac/symbol-1-jackpot.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_1.png` | 135×140 | 55.548 | Rương vàng mở nắp đầy tiền, chữ JACKPOT | `bc0384a2b46187b849630fed70987656934e7b1197afc73a313aeca88019b472` |
| 2 | `Ace` | `haitac/symbol-2-ace.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_2.png` | 97×108 | 9.965 | Chữ A vàng | `dc0a02fd968ba79d8d7b25571ecc173c62d7e2700340b0351c32048616d8f8b0` |
| 3 | `King` | `haitac/symbol-3-king.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_3.png` | 109×104 | 11.130 | Chữ K cam đỏ viền vàng | `c5159c57d9235bff4ac14e2d339f601d6429d1807a2e5679fa5c6fbe77df6e63` |
| 4 | `Queen` | `haitac/symbol-4-queen.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_4.png` | 90×113 | 11.860 | Chữ Q đỏ viền vàng | `afb84ee8a59cbaa39bac4f7f435d7ee18b6ca4af9068a827edb8b8b0b9fc92a2` |
| 5 | `Jack` | `haitac/symbol-5-jack.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_5.png` | 52×106 | 6.537 | Chữ J tím viền vàng | `71d22cf7a9070e7e2ae1cf7c328bd4fa3444b117544763bd2ec8217186241820` |
| 6 | `Ten` | `haitac/symbol-6-ten.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_6.png` | 113×106 | 14.957 | Số 10 xanh dương viền vàng | `3dd706452361b6f235122e50742a20bbd734b4df5be120b4e9cf8bdb1d039fd7` |
| 7 | `Nine` | `haitac/symbol-7-nine.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_7.png` | 65×105 | 10.129 | Số 9 xanh ngọc viền vàng | `ad81f373f64e5faa1c7577f8849babd9fb217e02dfd87e18b55d56e5e4ea3cd4` |
| 8 | `Eight` | `haitac/symbol-8-eight.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_8.png` | 66×104 | 11.516 | Số 8 xanh lá viền vàng | `97b431a1c0c56b8c2255542c24dea0ca558dfcaa6bc4b2cea581e354c170acb7` |
| 9 | `Free` | `haitac/symbol-9-free.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_9.png` | 139×154 | 40.435 | Chuỗi hạt + ngọc trên cuộn giấy, chữ FREE | `4050abc5a2155bf12a942fa8245dff5b7bbfc6ebf35b05c29b0566043891385c` |
| 10 | `Flask` | `haitac/symbol-10-bonus.png` | `slot_haitac/data/res/haitac_sprites/haitac_symbols/haitac_symbol_1_10.png` | 150×129 | 38.601 | Bình rượu đầu lâu, chén vàng, bản đồ, chữ BONUS | `9498e4c7cf331de85dd99f2fe170653ba030eef7a9adbbc603d1e6c54e9fa231` |
