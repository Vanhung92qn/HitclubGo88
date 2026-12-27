# Ảnh Mini Slot — nguồn trong client
Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — 59 ảnh của Mini Poker (199) chép nguyên byte từ client cho trang admin, thêm 17 ký hiệu Kim Cương (2202) và Thần Tài (2204) cắt từ client Hitclub/Go88 (26/12, mục 5–6), 15 ký hiệu Tây Du Ký (606) (27/12, mục 7) và 11 ký hiệu Mèo Tài Lộc (605) cắt từ Spine (27/12, mục 8); mỗi tệp: nguồn, sha256, hình gì, và với lá bài: mã server cùng dòng mã client chứng minh.

- **Nguồn**: repo client `C:\SourceCode\Client`; mọi đường dẫn nguồn tính từ `Client/assets/`. Dòng mã client dẫn theo `<bundle>/_restored_scripts/…`; mã server theo repo này (`backend/src/…`).
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn (đã băm lại cả 59 tệp, khớp hết). Tất cả là PNG RGBA có nền trong suốt. Tổng 770.831 byte; tệp lớn nhất 155.197 byte.
- **Mã = tên tệp**: lá bài đặt tên theo mã server gửi trong ô `sbs` của kết quả quay (`minipoker/cards/<mã>.png`) ⇒ trang không cần bảng tra.
- **Không chép gì in thương hiệu nhà vận hành cũ** (mục 4).

Mục lục: 1. Mini Poker · 2. Sảnh · 3. Không có ảnh rời, không chép · 4. Bỏ vì thương hiệu · 5. Kim Cương · 6. Thần Tài · 7. Tây Du Ký · 8. Mèo Tài Lộc

Cột: **px** = rộng×cao · **byte** = cỡ tệp.

## 1. Mini Poker (gid 199) — `minipoker/`

### 1.1 Ảnh của game

| Tệp | Nguồn | px | byte | Hình gì · chỗ client vẽ | sha256 |
|---|---|---|---|---|---|
| `minipoker/title.png` | `slot_mnpk/data/sprites/main/mnpk_text.png` | 434×193 | 108.027 | Chữ tựa MINI POKER (quạt bài Át + chồng xu vàng). Node `mnpk_text` của `slot_mnpk/data/prefab_minipoker.prefab`. | `286e2ab29c765c5026053ea66c584bac4a3fd2a03d26f0cce9ab514bef3dca4d` |
| `minipoker/jackpot-nohu.png` | `base-nohu/sprites/nohu_big_txt.png` | 805×552 | 155.197 | Chữ "NỔ HŨ" vàng viền đỏ của màn nổ hũ. Node `nohu/root/nohu_big_txt` của `prefab_minipoker.prefab`. | `4985691041c179c3d4f5f2ea4080a6cc1b7d88764ed8be35985349e0a261cc66` |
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

Cả 52 tệp cỡ 114×149 px; đã mở cả 52 bản chép (theo tên mã) nhìn tận mắt — lá nào cũng đúng như cột "Lá". **Trên Dưới dùng chung bộ này** (`src/TrenDuoi.tsx`, `cardImage`): cùng cách đánh mã lá.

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

## 2. Sảnh — `lobby/`

Bằng chứng:
- **Ô game ở sảnh** (`ico_*`): `ico-game-pack/data/prefabs/ico_mnpk.prefab` (gameID 199, sprite `lobby/data/sprites/logos/logo_slot_199.png`, `LazyLoadObserver` khoá `ic_slot_199`).
- Sảnh tải `ico-game-pack` rồi gói thêm `ico-game-pack-high-res` (`base/_restored_scripts/r000/Define.ts:298-308, 319-320`); `base/_restored_scripts/r002/LazyLoadObserver.ts:41-43` thay sprite của ô bằng sprite cùng khoá trong gói đó ⇒ ô người chơi thấy là `ico-game-pack-high-res/data/sprites/logo_slot_199.png`: màu thật (~20.000 màu), còn bản `lobby/data/sprites/logos/` bị nén còn 256 màu. Đã chép bản high-res.
- **Nút menu mini game** (nút nổi trong sảnh): `minigame/data/prefabs/mini_game_node.prefab`, thành phần `MiniGameNodeController` — `btn_game_mini_poker` → nút `mng_minipoker`; bấm mở `MINIPOKER`: `minigame/_restored_scripts/r002/MiniGameNodeController.ts:451-462`; `MINIPOKER: 199`: `Define.ts:393`.
- **Icon bảng "Top hũ"**: `lobby/data/prefabs/slotTopJackpotView.prefab` — từng dòng có `gameID` và nút con `tophu_icon` mang ảnh `tophu_icon_<gid>.png`.
- Đã mở cả 3 ảnh xem.

| Tệp | Nguồn | px | byte | Hình gì · chỗ client vẽ | sha256 |
|---|---|---|---|---|---|
| `lobby/tile-199-minipoker.png` | `ico-game-pack-high-res/data/sprites/logo_slot_199.png` | 197×172 | 62.251 | Ô game MINI POKER ở sảnh (máy xèng có hàng lá bài, khung xanh, ô tiền hũ trống có dấu $). Khoá `ic_slot_199`. | `3c36ddf1b23de025f8f4e59980e892b06d412e36cde1d5c68d82eb444bd71b09` |
| `lobby/minigame-menu-199-minipoker.png` | `minigame/data/sprites/minigamenode/mng_minipoker.png` | 99×77 | 9.208 | Nút Mini Poker trong menu mini game nổi (máy xèng + chữ MINI POKER). Node `mng_minipoker` (= `btn_game_mini_poker`). | `13adda0aa1eb18e7cc7600f64c0f944910c48a540041eb14a74808f5ecab853f` |
| `lobby/top-jackpot-199-minipoker.png` | `lobby/data/sprites/logos/tophu_icon_199.png` | 52×49 | 3.811 | Icon nhỏ Mini Poker trong bảng "Top hũ". Node `tophu_item_view-mini-poker` (gameID 199). | `8b5e37e3c676d03d20ef05fd0ee728d17fdf0b1fd33305ce7d8157de7cb5b22d` |

## 3. Không có ảnh rời — không chép

| Thứ được hỏi | Client có gì | Ghi chú |
|---|---|---|
| Chữ "100 / 1K / 10K" trên nút Mini Poker | Label văn bản vẽ đè lên nền nút (`node_text_money_2` của `prefab_minipoker.prefab`) | Đã chép hai nền nút; trang tự viết chữ |
| Lá nhoè lúc quay | `slot_mnpk/data/sprites/cardblur/Card_*_blur.png` | Không cần cho trang ⇒ không chép |
| Bảng hướng dẫn / bảng trả | `slot_mnpk/data/sprites/main/tut_mnpk.png` | Không được hỏi |

## 4. Bỏ vì in thương hiệu nhà vận hành cũ

- `base-card/Card_bc.png` (lưng bài, in chữ "SUN.WIN") — không chép. Mini Poker cũng không bao giờ vẽ nó: mã 0–51 luôn cho số 1–13 nên `getResourceName` không trả `Card_bc` (`MauBinh_CardLib.ts:60`), và 52 frame của `loaded_card_normal` không có nó. (Rồng Hổ cũng đã bỏ tệp này.)
- Cả 59 ảnh đã chép đều đã mở xem — không ảnh nào in "SUN" / "SUNWIN" hay thương hiệu khác của nhà vận hành cũ.

## 5. Kim Cương (gid 2202, client gọi 202) — `kimcuong/symbol-<mã>.png`

- **Nguồn** của mục 5, 6 và 7: repo client Hitclub (`Client/hitclub`), commit `bd5b8c747`, `assets/_atlas/`. Các atlas của client Go88 giống từng byte.
- **Cắt** theo khung của tệp `.plist`, xoay lại khung bị xoay, đặt về đúng cỡ chưa cắt viền. **Dựng lại**: `python -B tools/minislot_admin_art.py <repo client Hitclub>`
  ghi lại đúng các byte này. 17 ảnh, 404.599 byte; đã mở xem cả 17, không ảnh nào in thương hiệu nhà vận hành cũ.
- Mã là mã server (`KimCuongAnyTwoMachine`); client đổi 0 thành khung `Wild` (`T089/KimCuongController.ts`, `T075/RollerController.ts:142`).
- `kimcuong.png` sha256 `005d61d87384ebb031706125350b7dd47114451cb67b5e21a990cd48c53a9a52`.

| Mã | Hình | Tệp | Khung | px | byte | sha256 |
|---|---|---|---|---|---|---|
| 0 | Wild | `kimcuong/symbol-0.png` | `icDiamondWild` | 80×80 | 10.898 | `915f3ea6dd74496feeeb47692d701a8091ff53318cc3ad5d457427faeb6292f4` |
| 1 | Xu vàng | `kimcuong/symbol-1.png` | `icDiamond1` | 75×75 | 7.685 | `f7cda99639cad5e82acbfafeb45f084994efd599c44912b20872b09c26062310` |
| 2 | Kim cương xanh dương | `kimcuong/symbol-2.png` | `icDiamond2` | 78×75 | 6.681 | `8850d755e241d09e56227743ba7663bc7338170c9e73c198b328c036f44fc71a` |
| 3 | Kim cương xanh lá | `kimcuong/symbol-3.png` | `icDiamond3` | 79×72 | 7.752 | `6f06c5c5a722b9b4d3467c98ff8bda152cec4e327bafbf361052569833de8b60` |
| 4 | Kim cương tím | `kimcuong/symbol-4.png` | `icDiamond4` | 80×80 | 8.162 | `68109c05178c9e5586939c15a9cea13bd3e634c3a432b326e638e0772b12efc4` |
| 5 | Kim cương đỏ | `kimcuong/symbol-5.png` | `icDiamond5` | 80×80 | 5.031 | `3767e1e717ab80a7e652f88da0e070da4b6ab519903b22c84c73763819d00451` |

## 6. Thần Tài (gid 2204, client gọi 204) — `thantai/symbol-<mã>.png`

- Mã là mã server (`ThanTaiGrid.cs`), bằng số cuối của tên khung (`thantai_symbol_<mức>_<mã>`; ba mức cùng một bộ ảnh).
- `slots_thantai.png` sha256 `373a26568b5f6cbfba6200e573b02893135f63eecf13d7d6e84ad8428b03791a`.

| Mã | Hình | Tệp | Khung | px | byte | sha256 |
|---|---|---|---|---|---|---|
| 0 | Wild (thỏi vàng) | `thantai/symbol-0.png` | `thantai_symbol_1_0` | 180×180 | 41.777 | `df8b089f17e686cb4b5b794bab1f7d144c7f94db2a2662479c5f732fe8cd51c2` |
| 1 | Jackpot (Thần Tài) | `thantai/symbol-1.png` | `thantai_symbol_1_1` | 180×180 | 48.052 | `f29892a20403f29f3d629565b8d802b8f129cbf789bc6770402d12fa65d688f2` |
| 2 | Chữ Tài | `thantai/symbol-2.png` | `thantai_symbol_1_2` | 180×180 | 24.719 | `a6700fc9a3ddd4ead984696e4a9d7fdd70901ba3171d5103024f941eb5b2cb64` |
| 3 | Bao lì xì | `thantai/symbol-3.png` | `thantai_symbol_1_3` | 180×180 | 24.222 | `d46a4b7a1eb60a56e397dc27319e7fe12bf5a792c91fda7515c4e227257733ee` |
| 4 | Đào tiên | `thantai/symbol-4.png` | `thantai_symbol_1_4` | 180×180 | 23.084 | `a5d14b1c457b3f7c6b393d2c1d328a037ff7d9be7268e677a8fe25a82784fd7e` |
| 5 | A | `thantai/symbol-5.png` | `thantai_symbol_1_5` | 180×180 | 24.810 | `6d7d389fbd8b5c2c2c97a5b769ad6ec71401d83bb2f6fba0e200c5b6ebc1a255` |
| 6 | K | `thantai/symbol-6.png` | `thantai_symbol_1_6` | 180×180 | 28.089 | `3ec45f9977d935a81fb04fc827b9694733ae28db0a407b07c2f05f17c87a3ad7` |
| 7 | Q | `thantai/symbol-7.png` | `thantai_symbol_1_7` | 180×180 | 32.262 | `cd3d49a5ea0106aefaebff04211486cca94ee878c9f3372ee09f946e32bf0011` |
| 8 | J | `thantai/symbol-8.png` | `thantai_symbol_1_8` | 180×180 | 12.219 | `839fa205eaa5629aaa58f2d0171b95b5e9e55a30708eff29083b3311147278a0` |
| 9 | Scatter (đầu lân) | `thantai/symbol-9.png` | `thantai_symbol_1_9` | 180×180 | 50.837 | `b841fbac6b2b16a1c73557af7b8666db97e1c217142808229381e9f9b98be067` |
| 10 | Bonus (em bé) | `thantai/symbol-10.png` | `thantai_symbol_1_10` | 180×180 | 48.319 | `4021ef0304e514dec20db87b1da9ae6c0224510d4179a652c9c1581189f5d02f` |

## 7. Tây Du Ký (gid 606, client gọi 218) — `tayduky/symbol-<mã>.png`

- Mã là mã server (`TayDuKyMachine`), bằng số cuối của tên khung (`symbol_<mức>_<mã>`; ba mức cùng một bộ ảnh).
- Tệp `.plist` là `symbols_bad09d30.plist` (sha256 `28d6629b4af068695919dd0d92b076a175f98a599c1b3eca9d86d2454a5e1090`) và nó **trỏ sang
  ảnh tên khác**: `symbols_4ce66ae5.png` sha256 `134970b9188fe4277675ddcc39d1318d1e7ab6b468fbe2a83898876f83da3e91`.
- 15 ảnh, 457.292 byte; đã mở xem cả 15, không ảnh nào in thương hiệu nhà vận hành cũ.
- Hai Wild dùng chung một mã trả thưởng (`ReadLine` đổi Wild Đường Tăng về Wild Ngộ Không) nhưng là hai ảnh khác nhau: cuộn 2 là
  Ngộ Không, cuộn 4 là Đường Tăng (`TayDuKyMachine.Reels`).

| Mã | Hình | Tệp | Khung | px | byte | sha256 |
|---|---|---|---|---|---|---|
| 0 | Wild Ngộ Không (Tôn Ngộ Không) | `tayduky/symbol-0.png` | `symbol_1_0` | 150×151 | 47.632 | `a437524511ba202a2e725346b7cd3025fe8bbd79056d162a8b85b5012d7ab557` |
| 1 | Wild Đường Tăng | `tayduky/symbol-1.png` | `symbol_1_1` | 150×150 | 43.309 | `a70b861792c70e6e72388c4079fc7089ab152cfd49cb9b3b7828897722305f7c` |
| 2 | Jackpot (chữ JACKPOT) | `tayduky/symbol-2.png` | `symbol_1_2` | 206×130 | 38.134 | `fc5836a351c6cbe866cd41d98335bb5a4f5c112d28052ca92fef50d6e834560e` |
| 3 | Vòng Kim Cô | `tayduky/symbol-3.png` | `symbol_1_3` | 121×74 | 16.470 | `7203ae3087239f89992f0e2f352e47113980e3d0c802ce60eed8ff5c8bfdd13d` |
| 4 | Trư Bát Giới | `tayduky/symbol-4.png` | `symbol_1_4` | 149×149 | 44.067 | `e9248a488df1dcf33f3a3565666728320c4237f9fb8078a19acc27a1b41f9db1` |
| 5 | Sa Tăng | `tayduky/symbol-5.png` | `symbol_1_5` | 149×149 | 46.244 | `03fdbef9a53b89ea4125c1174358aa5a8d91627f336365700b633950efe6b538` |
| 6 | Đào tiên | `tayduky/symbol-6.png` | `symbol_1_6` | 113×117 | 12.747 | `d1fbbb9177bbedd47123f18c0d2be1618fac8ee734e7ee38161e97ac8a44c807` |
| 7 | Đài sen | `tayduky/symbol-7.png` | `symbol_1_7` | 128×91 | 16.428 | `f07933544e3086ab770346113130a668a588944abd354e0e360d75cee74c1090` |
| 8 | A | `tayduky/symbol-8.png` | `symbol_1_8` | 113×108 | 17.917 | `ea9453350fa2899d474be5a60ff2899227fec2acafc13c2d09c4227bef95fc40` |
| 9 | K | `tayduky/symbol-9.png` | `symbol_1_9` | 111×107 | 21.088 | `777ef1428148e842e70f156edcfd65954963a5e47b26d83c29dc2ee3c98d9ed6` |
| 10 | Q | `tayduky/symbol-10.png` | `symbol_1_10` | 106×102 | 18.624 | `1bc1a2827c452a124a03f18b00300100acf5743eddd813616c6bc8ec1a2489b0` |
| 11 | J | `tayduky/symbol-11.png` | `symbol_1_11` | 105×101 | 13.477 | `c83513fcd9553ba78ee6d4a4c9aef6b0d530d8962b48c054c53403b1a22434dc` |
| 12 | 10 | `tayduky/symbol-12.png` | `symbol_1_12` | 133×101 | 22.984 | `b26bfaa76f5112d54c326d51771344b510a4550236ca5aa0fb1f56e9357eb954` |
| 13 | Bonus (chữ BONUS) | `tayduky/symbol-13.png` | `symbol_1_13` | 172×153 | 52.611 | `df54125e8a6b04219108313d552af4ade316486729044e1982cd08db62b47791` |
| 14 | Free (chữ FREE) | `tayduky/symbol-14.png` | `symbol_1_14` | 157×163 | 45.560 | `22e15f03c3c06f950bf29978fbdeff75211c0cb7db41838bc43aaaed23840e9d` |

## 8. Mèo Tài Lộc (gid 605, client gọi 224) — `meotailoc/symbol-<mã>.png`

- Mã là mã server (`MeoTaiLocGrid`), và nguồn của bảng này là **chính client**: mỗi ô là một `sp.Skeleton` chạy hoạt ảnh
  `"<mã>_idle"` (`ItemCandy.ts:13`), nên mã → hình đọc thẳng từ hoạt ảnh đó trong `Cat_Symbol.json`, không suy đoán.
- Không phải atlas plist như mục 5–7: đây là **Spine** `assets/Spines/Cat_Symbol/` (atlas libgdx, hai trang ảnh). Cắt lại bằng
  `python -B tools/minislot_admin_art.py <repo client hitclub>` (bảng `SPINES`).
- Chốt ở commit client Hitclub `fa790affa`; Go88 `e0ac4b3df` giữ **đúng các blob ấy** (`Cat_Symbol.atlas`
  `089324435766d795a6571e82f5d207889273db79`, `Cat_Symbol.png` `dac06e337289bfab56193ead9ccf43b967043e08`, `Cat_Symbol2.png`
  `f16757163e12380bafebb32994e2825b6198d29c`) ⇒ một bộ ảnh cho cả hai cổng.
  - `Cat_Symbol.png` sha256 `b9d7939653b492358587cb5bb71c322ecbe3be17a06a595eda0bb7b2c4c023fc` (2048×2046)
  - `Cat_Symbol2.png` sha256 `ab851b5e0abc3a2f99532dd45006641a70d440d7179cdd0f5e7dc0b0847049f6` (1089×1066) — chỉ `Sakura` nằm ở trang này
- 🔴 **Hai chỗ không nguyên byte** (ghi rõ để khỏi tưởng là chép y hệt):
  1. Ảnh gốc 200 px một cạnh, trang vẽ ở 20–60 px ⇒ **thu nhỏ về cạnh dài 128 px** (LANCZOS). 11 ảnh còn 308 KB.
  2. Chỉ cắt **thân** ký hiệu. Hào quang, mặt nạ, chữ "JACKPOT"/"SCATTER" và lớp kính động của đèn lồng (`Lantern2`, 3 khung dưới
     mặt nạ) do xương Spine đắp lên, một lát cắt phẳng không có. Đã mở xem cả 11, nhận ra ngay, không ảnh nào in thương hiệu
     nhà vận hành cũ.
- Hai vùng `EmeraldHeart` và `Fan` nằm **xoay** trong atlas (`rotate: true`): libgdx xoay **ngược** chiều cocos2d, phải xoay lại
  **theo chiều kim đồng hồ** (đã đối chiếu bằng mắt: xoay ngược chiều thì trái tim và quạt lộn ngược).

| Mã | Hình | Tệp | Vùng atlas | px | byte | sha256 |
|---|---|---|---|---|---|---|
| 0 | Jackpot (mặt rồng vàng) | `meotailoc/symbol-0.png` | `Jackpot/JP` | 125×128 | 38.913 | `9ecbe5cff163504730184c4c76da10e23d9e90a0911cd79c7c9f3bc80ce7bd16` |
| 1 | Scatter (bát vàng) | `meotailoc/symbol-1.png` | `Scatter/Scatter_item` | 128×95 | 26.510 | `4339169dc016053de16052e50fe30fa18962f7c878b7ae91cdd2aa2b5b70ec72` |
| 2 | Ngọc lục bảo (tim xanh) | `meotailoc/symbol-2.png` | `EmeraldHeart` | 128×122 | 23.331 | `0d3add465b678c64c7d4e978cc8e7a5d941d52f3a839889423474d4303d6e496` |
| 3 | Hoa đào | `meotailoc/symbol-3.png` | `Sakura` | 128×126 | 21.325 | `1b3e93da0603f23c4505887fc6d2d422684484a7d52a88c3de6d23d45aa50a6b` |
| 4 | Quạt | `meotailoc/symbol-4.png` | `Fan` | 128×113 | 19.743 | `55d3cdaa34b11ac47cd2f06b6af68d6fc9b68abe60462c36a1164c51c044a0a3` |
| 5 | Đèn lồng | `meotailoc/symbol-5.png` | `Lantern` | 81×128 | 17.348 | `60f9a45359c2c0d7c5a481801866b4f52d054b79d6e70322df4920ceff628d66` |
| 6 | Pháo | `meotailoc/symbol-6.png` | `Firecracker` | 97×128 | 20.234 | `9e7be48a899449c4c98c8d46b17e1d50baebe190eb5e7b3c735c19bb63b92f98` |
| 7 | A | `meotailoc/symbol-7.png` | `LetterA` | 128×113 | 26.467 | `a436ba16e892aac28708b00afef0596458b0922291cc42a1567e46236da64289` |
| 8 | K | `meotailoc/symbol-8.png` | `LetterK` | 119×128 | 34.964 | `8b98d35c44a5160bf7fcc6e01d348621d0a9112d84d4be228670f00cb9a55996` |
| 9 | Q | `meotailoc/symbol-9.png` | `LetterQ` | 127×128 | 32.571 | `8abe8a171406c7c1bb3da10789c0b17ae4162f5dca07dcabc5c77c3dc93ca727` |
| 10 | J | `meotailoc/symbol-10.png` | `LetterJ` | 115×128 | 29.261 | `47e1d84ac80aa5ebf6f14c9543f8089484b9474756a3a08a3c67f6bd42342fd9` |
