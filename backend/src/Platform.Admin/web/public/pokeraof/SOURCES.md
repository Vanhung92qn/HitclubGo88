# Ảnh Poker AOF — nguồn trong client
Ngày: 2026-11-11 · Trạng thái: 🟢 HIỆN HÀNH — ảnh của Poker AOF (gid 426, bundle `cc30-poker-aof-7985`) cho trang admin bản 2
(`src/PokerAof.tsx`); mỗi tệp: nguồn, cỡ, sha256.

- **Nguồn**: repo client `C:\SourceCode\Client`; đường dẫn nguồn tính từ `Client/assets/cc30-poker-aof-7985/assets/`.
- **Chép nguyên byte, giữ tên**: lá bài, mặt bàn, nền, dấu D/SB/BB, nhãn kết quả, huy hiệu mức — sha256 dưới đây = sha256 tệp
  nguồn (đã băm lại từng bản chép).
- **Ảnh đại diện cắt từ atlas** `avatar/avatar.png` (sha256 `b85a0374f48624e6e866724ed88c487ff09c9ab7d322d739c16fc2e316a31e21`) theo `textureRect` của `avatar/avatar.plist`
  (không khung nào xoay); sha256 dưới đây là của tệp đã cắt. Server chọn ảnh theo id người chơi, `avatar_` + (|id mod 20| + 1)
  (`Platform.GameHost/Realtime/Avatars.cs`), client AOF vẽ đúng khung cùng tên — trang admin tính như vậy.
- **Mặt bàn** client chỉ có nửa trái; trang ghép nửa phải bằng lật gương (CSS), như client.
- Mã lá trong DB là mã họ Poker `(mặt − 1) × 4 + chất` (♠ 0 · ♣ 1 · ♦ 2 · ♥ 3); trang đổi sang chỉ số ảnh client
  `(3 − chất) × 13 + (mặt − 1)` như `PokerAofWire.WireCard`.
- Tổng 96 tệp. 2.214.562 byte.

| Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|
| `cards/0.png` | `mainui/table/card/0.png` | 86×110 | 7.106 | Lá 0 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `b7e267c10f2ae239cd3ede7ebcb8dd450044fd738033e3384796f4f6e99817bb` |
| `cards/1.png` | `mainui/table/card/1.png` | 86×110 | 6.867 | Lá 1 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `5e849a8a07b6d0f59fb56581e1d5964c778ecd1b8d4ebfdc61113b848d3dd786` |
| `cards/2.png` | `mainui/table/card/2.png` | 86×110 | 7.115 | Lá 2 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `dfa37321d928aee49738b33ed0764236143cc0127c69607f84c33ae7f750024c` |
| `cards/3.png` | `mainui/table/card/3.png` | 86×110 | 5.507 | Lá 3 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `9b64f80957a482d79aaf55b2c6dbb3a6ae77d21d7937480e3c3facc463c96e52` |
| `cards/4.png` | `mainui/table/card/4.png` | 86×110 | 7.011 | Lá 4 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `9c5eb5f8bb1d7facf6a6ae7a2af6675f792f56e738f339434d085a373f381276` |
| `cards/5.png` | `mainui/table/card/5.png` | 86×110 | 7.286 | Lá 5 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `4039927ebfe33ae2ff2396c6f43bbaee2f8509503c813d079573edacae486d5f` |
| `cards/6.png` | `mainui/table/card/6.png` | 86×110 | 5.385 | Lá 6 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `54566bc2b987586ad0ad26038f9c70a347d77e73209b84719bce00a9087196e8` |
| `cards/7.png` | `mainui/table/card/7.png` | 86×110 | 8.056 | Lá 7 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `fdf35dc9745cb3d7a8cfdc752474488f756286431008d45af1a195dac437374f` |
| `cards/8.png` | `mainui/table/card/8.png` | 86×110 | 7.249 | Lá 8 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `21a9b36ef2b35a7340417b8e06df44ccc58390ace65b381e36828a8ecb5128e9` |
| `cards/9.png` | `mainui/table/card/9.png` | 86×110 | 7.397 | Lá 9 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `ce0719b8cc498b31fc5c5cdf6698af5ff537e664a0c9907866395409bff9628c` |
| `cards/10.png` | `mainui/table/card/10.png` | 86×110 | 4.926 | Lá 10 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `737bf0cf4c09e2df22bb85918142c057751c8a2b6f2dfa28b6def7a642faed0e` |
| `cards/11.png` | `mainui/table/card/11.png` | 86×110 | 7.590 | Lá 11 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `4d583151bd41eaa2594da90eae87f1d0b3b9242c8fde94af29021b27196f32bf` |
| `cards/12.png` | `mainui/table/card/12.png` | 86×110 | 6.470 | Lá 12 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `d68de1ae3abd8f18284667e2699b4e43027ac8a5b37986290ecf586efaa29af0` |
| `cards/13.png` | `mainui/table/card/13.png` | 86×110 | 7.316 | Lá 13 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `eb0c892919fd9b474d8c082f0443b7d0571b334a26e648cb6e508259345e1c13` |
| `cards/14.png` | `mainui/table/card/14.png` | 86×110 | 7.008 | Lá 14 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `94bb9c60b28f0b0fc9d4b5bdfce3740302f3d939b76823e21960bc4c9e9ac0ed` |
| `cards/15.png` | `mainui/table/card/15.png` | 86×110 | 7.164 | Lá 15 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `974ef9835c956f014468587fe3099bcf4e76e275d63df0c0a7a4575b032482e2` |
| `cards/16.png` | `mainui/table/card/16.png` | 86×110 | 5.541 | Lá 16 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `c46072abe0f067d0563fd955cc686b456b7c624174c4866c304047aeb7cb9647` |
| `cards/17.png` | `mainui/table/card/17.png` | 86×110 | 7.133 | Lá 17 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `1d1c7a7acce08304dfb9d68ce808e915a778348e88eeae1c5b74eda7347bd3f3` |
| `cards/18.png` | `mainui/table/card/18.png` | 86×110 | 7.455 | Lá 18 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `fa25a9b8f400bd37b9a2277d56b8d1a98a6719309672270891e4ed683c5f4dbc` |
| `cards/19.png` | `mainui/table/card/19.png` | 86×110 | 5.367 | Lá 19 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `0113e3358aa623cb3c42567e2603a4666e8643316643f241aa82049f7beb2f90` |
| `cards/20.png` | `mainui/table/card/20.png` | 86×110 | 8.318 | Lá 20 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `896c52eb36375ceb6016378cf55da5138e12aa7a47ee34a2f264ebc3473c9cef` |
| `cards/21.png` | `mainui/table/card/21.png` | 86×110 | 7.423 | Lá 21 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `234d314a02d7a4281965647408647fc0b82d3ba6bd2b7c60de90e68c827c5645` |
| `cards/22.png` | `mainui/table/card/22.png` | 86×110 | 8.023 | Lá 22 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `48f15482b95e8f08f9581dba335b6e61e4537825a57e1bc8d63eff69e74f5d6c` |
| `cards/23.png` | `mainui/table/card/23.png` | 86×110 | 4.899 | Lá 23 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `a6dd813bc65121ead114087aa79a551b041d2dcd08944a77847d2e570e88f11b` |
| `cards/24.png` | `mainui/table/card/24.png` | 86×110 | 7.778 | Lá 24 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `94539c8ccadd20b309cea911bbcadd7401450f6d2977364104d47f416c59dff2` |
| `cards/25.png` | `mainui/table/card/25.png` | 86×110 | 6.620 | Lá 25 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `37f88b517dac75ba8948e464384669f91858a553461923301831b82c9c74a6ef` |
| `cards/26.png` | `mainui/table/card/26.png` | 86×110 | 7.524 | Lá 26 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `a8de89b23ac02bc15ccc81d862508357ab23aa3ecbf7c4a85754b4bf9e9f88ab` |
| `cards/27.png` | `mainui/table/card/27.png` | 86×110 | 7.161 | Lá 27 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `55ce6c7b9f98d64087de4688403cf2f1a6b49c5c3e26549540cbc2ff1ac6a352` |
| `cards/28.png` | `mainui/table/card/28.png` | 86×110 | 7.431 | Lá 28 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `eb3da1fe4838988f358c4be4e079251a0d3068f1fa9c0202f59a2bb9da96e681` |
| `cards/29.png` | `mainui/table/card/29.png` | 86×110 | 5.814 | Lá 29 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `b2b46fd72440ce13a6118238812c13e270f3b4ea389386429e2a10c9cbf4671e` |
| `cards/30.png` | `mainui/table/card/30.png` | 86×110 | 7.371 | Lá 30 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `d7b169ff16deb1520a4f9998bd36ceafaf2dcbff00ace1429f2e262fb77d7a30` |
| `cards/31.png` | `mainui/table/card/31.png` | 86×110 | 7.637 | Lá 31 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `e8ba701752dfee0be6a1da72f5f29a7753c56bb1a16c13814d32ca2d9b6104ad` |
| `cards/32.png` | `mainui/table/card/32.png` | 86×110 | 5.576 | Lá 32 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `028c7b26b29673662b2876f509251258085609bae66cff224fe383f0f826f315` |
| `cards/33.png` | `mainui/table/card/33.png` | 86×110 | 8.493 | Lá 33 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `a2a98bf82402707827d84dfaa8d2aa749a68547e0f891b322fbcab2f4a32748d` |
| `cards/34.png` | `mainui/table/card/34.png` | 86×110 | 7.610 | Lá 34 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `d1ab654d7db9046955dfb34a09663d664f49156049e670bf8cea60657b4a08ac` |
| `cards/35.png` | `mainui/table/card/35.png` | 86×110 | 8.223 | Lá 35 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `e884bf554b6d46e6aeda2a14f741f38c1534a807c7f191d54717f73bcac06723` |
| `cards/36.png` | `mainui/table/card/36.png` | 86×110 | 5.157 | Lá 36 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `5d6e978e04305991911bd1c2953c69e182cc6208cea8294cfa5f8d80ae83728d` |
| `cards/37.png` | `mainui/table/card/37.png` | 86×110 | 7.972 | Lá 37 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `65baa552b1854c362065e9fe65139cc908e8b101803b5a94824bc9b8b418316a` |
| `cards/38.png` | `mainui/table/card/38.png` | 86×110 | 6.791 | Lá 38 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `a818093903e04845878c1ad9fb55bf26ea92143919d846497e9f25e0157c2317` |
| `cards/39.png` | `mainui/table/card/39.png` | 86×110 | 6.422 | Lá 39 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `eddd3ffd0ce85b846754a9d88db5ddcbca274971cf769e26aab9ef9d0629f2e7` |
| `cards/40.png` | `mainui/table/card/40.png` | 86×110 | 6.111 | Lá 40 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `f496dc2d14ccbe2bacca21cf3ba69eea6948f2c45c3828642eedf6ba24764cbe` |
| `cards/41.png` | `mainui/table/card/41.png` | 86×110 | 6.307 | Lá 41 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `c21653915a24538b3c51d4eefca75305f95426e31eed723a53f7a39140311374` |
| `cards/42.png` | `mainui/table/card/42.png` | 86×110 | 5.084 | Lá 42 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `a30ad8ddaead534d3b30309d3f02530d3073ececcff73b85dc1ceb64fc502aec` |
| `cards/43.png` | `mainui/table/card/43.png` | 86×110 | 6.248 | Lá 43 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `6075ffbac290ecb3894c1fcf9207c12d302257caa708a47934abf881aeac3151` |
| `cards/44.png` | `mainui/table/card/44.png` | 86×110 | 6.487 | Lá 44 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `130ea4bf3c1bf789f141ca06c07cdefe2f896db434b69b516e0ea904595bc04d` |
| `cards/45.png` | `mainui/table/card/45.png` | 86×110 | 4.867 | Lá 45 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `ab9c200c4e5f881aad4495196fc238e2644c40fe51933e680ff2ef58c0fdeb37` |
| `cards/46.png` | `mainui/table/card/46.png` | 86×110 | 7.197 | Lá 46 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `115dcef31dfee8f6d261e69c27d0469e45c5ae1f70ae0603f5762ca3f931fdd3` |
| `cards/47.png` | `mainui/table/card/47.png` | 86×110 | 6.469 | Lá 47 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `7b02e191ee4228a1fd4bad9c1a1d154dce3ee6fa8e682c0506111803ad500855` |
| `cards/48.png` | `mainui/table/card/48.png` | 86×110 | 6.985 | Lá 48 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `8d39951b4f61cea2e47228d8becf15438ba4abf94f75426de089acd589bc1c36` |
| `cards/49.png` | `mainui/table/card/49.png` | 86×110 | 4.533 | Lá 49 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `2cf1b7f115026bd563f8eef54cfe9cb526976f3e63f222aee9bf56acf3b3fa71` |
| `cards/50.png` | `mainui/table/card/50.png` | 86×110 | 6.765 | Lá 50 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `d3a7b1dfa197fd70aeeccb90f59ffb29ab08a5702cb27b29724f4025e7d58b7b` |
| `cards/51.png` | `mainui/table/card/51.png` | 86×110 | 5.843 | Lá 51 (chỉ số client: chất × 13 + mặt − 1; ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3). | `4a82b0f8c967670f7aec97672efe636a8b65818ed550c157ff5d35c65783543c` |
| `cards/52.png` | `mainui/table/card/52.png` | 86×110 | 17.963 | Mặt sau lá bài. | `f977a474d08722f52d3074dc3f87931103a1ee1788af85d087e9fe3778233f47` |
| `table.png` | `mainui/table.png` | 633×766 | 192.235 | Nửa trái mặt bàn (client lật gương để ghép nửa phải). | `366308afa1f6c2e575fc8ab01d5149d9e6a9b272afbf4f11c7957c0a1139b846` |
| `bg.jpg` | `mainui/bg.jpg` | 2024×960 | 279.793 | Nền phòng chơi. | `a2ffa2ec565d5ad675181c5358ad405bc1115571eff52f521afe302c6d173bf1` |
| `dealer.png` | `mainui/table/dealer.png` | 44×36 | 2.988 | Dấu người chia (D). | `779d5fbd72733635dc5605d77b582ac0723e625eea97f1733b29facf7177ccfe` |
| `small_blind.png` | `mainui/table/small_blind.png` | 44×36 | 3.309 | Dấu mù nhỏ (SB). | `0a43de2f2e6ead1d6e1932602de55eba02278c8e56245790cd67100f8abd7137` |
| `big_blind.png` | `mainui/table/big_blind.png` | 44×36 | 3.201 | Dấu mù lớn (BB). | `939721b39ab2e50d00f89c5701b69b8a7e9dc17d02e7f6c879d05157f0b01d9e` |
| `results/result_baicao.png` | `mainui/table/result_baicao.png` | 278×93 | 28.753 | Nhãn kết quả: Mậu thầu (bài cao) — HighCard. | `f6783a6b49647e61203b3904dcb396c0c95aef9c07670c09aed14f57b30298ab` |
| `results/result_motdoi.png` | `mainui/table/result_motdoi.png` | 278×93 | 22.925 | Nhãn kết quả: Một đôi — Pair. | `86423a8d935ae286e0e03934b718e9103953d7ca3b42c437f0b4e3f381c8e8d3` |
| `results/result_haidoi.png` | `mainui/table/result_haidoi.png` | 278×93 | 26.666 | Nhãn kết quả: Thú (hai đôi) — TwoPair. | `f51a58ec34efdf6a1a7eb0a155dbd012865705e16a028c86de3c59ca859e7a84` |
| `results/result_samco.png` | `mainui/table/result_samco.png` | 278×93 | 33.054 | Nhãn kết quả: Sám cô — Triple. | `c25f7ae764fb28997f75d242539f95606c213d5b7b5df73cf34d5410b869091d` |
| `results/result_sanh.png` | `mainui/table/result_sanh.png` | 278×93 | 32.070 | Nhãn kết quả: Sảnh — Straight. | `9fc596ab83a74fce8946749d7e6b01e25412890e5b001338ba26b52c770da0d3` |
| `results/result_thung.png` | `mainui/table/result_thung.png` | 278×93 | 29.853 | Nhãn kết quả: Thùng — Flush. | `98f67c0c89fd2488cf1eaca8513ece4e19154ab1541a09f5d4a4f3ddf0dac340` |
| `results/result_culu.png` | `mainui/table/result_culu.png` | 278×93 | 32.070 | Nhãn kết quả: Cù lũ — FullHouse. | `d9c1025791f0e40fe07d3380a545664b8e6a307be267f1019671ce6345a5efb9` |
| `results/result_tuquy.png` | `mainui/table/result_tuquy.png` | 191×91 | 27.810 | Nhãn kết quả: Tứ quý — FourOfAKind. | `2ad434fe94c01f1e315a7554992412587cf43c3a8f03959ebfbdd2541a37f88f` |
| `results/result_thungphasanh.png` | `mainui/table/result_thungphasanh.png` | 258×94 | 38.461 | Nhãn kết quả: Thùng phá sảnh — StraightFlush. | `755c4f323715e27ca363275d238fb7da3c1abbb8d5cf8fb0754e8dbe2d66aa84` |
| `results/result_thungphasanhchua.png` | `mainui/table/result_thungphasanhchua.png` | 320×114 | 58.778 | Nhãn kết quả: Thùng phá sảnh chúa — RoyalFlush. | `6f16ef6f9805cd73c202bee979ba45e7622f77b55a9705498d07dc372218c025` |
| `levels/info_table1.png` | `lobby/info_table1.png` | 161×164 | 20.155 | Huy hiệu mức 1 ở sảnh (ô "Blinds" để ghi mù). | `a516526ba35f704fa6c04b832ef42ca8d2810941a9cbcdb8e8a9006ded8e5443` |
| `levels/info_table2.png` | `lobby/info_table2.png` | 161×164 | 21.763 | Huy hiệu mức 2 ở sảnh (ô "Blinds" để ghi mù). | `7f98d19cdfd71e622e17218b402ec5f938cdfd0e85b4536793dfa576e14e7a66` |
| `levels/info_table3.png` | `lobby/info_table3.png` | 161×164 | 22.319 | Huy hiệu mức 3 ở sảnh (ô "Blinds" để ghi mù). | `2e7d700bf926b8b78a17d07d599b01af28dada38c0864ecce8438b854cfd7e45` |
| `levels/info_table4.png` | `lobby/info_table4.png` | 161×164 | 23.247 | Huy hiệu mức 4 ở sảnh (ô "Blinds" để ghi mù). | `5109bae4ef131bb76e77b996293e474819df634508dc8fb1594e2eb00122c217` |
| `levels/info_table5.png` | `lobby/info_table5.png` | 161×164 | 24.006 | Huy hiệu mức 5 ở sảnh (ô "Blinds" để ghi mù). | `875405f0429a628d6de89dac3328aa6d55a37362d080aeae4c0d0d258898e0cf` |
| `levels/info_table6.png` | `lobby/info_table6.png` | 161×164 | 24.998 | Huy hiệu mức 6 ở sảnh (ô "Blinds" để ghi mù). | `797da8fc45259f76d8b3051c67a39fe497d084811a9a157a9a8d0900683296c7` |
| `levels/info_table7.png` | `lobby/info_table7.png` | 161×164 | 25.301 | Huy hiệu mức 7 ở sảnh (ô "Blinds" để ghi mù). | `39383a732f5441a722c9a7c78144a4c6347e24eccb875771cf0c20a384e1e8f6` |
| `levels/info_table8.png` | `lobby/info_table8.png` | 161×164 | 33.761 | Huy hiệu mức 8 ở sảnh (ô "Blinds" để ghi mù). | `b3c03d433e00ffcb94c895bf5b02edec36b3a003836b2aaaf649467998e76f8f` |
| `avatars/avatar_01.png` | `avatar/avatar.png @ {{1.1}.{150.150}}` | 150×150 | 39.501 | Ảnh đại diện 01 (cắt từ atlas). | `c5109123e6c5e2a3c2459c4dae4b6d9bc35aaa32683eb7dee1a0c02c9471ddbb` |
| `avatars/avatar_02.png` | `avatar/avatar.png @ {{1.153}.{150.150}}` | 150×150 | 39.081 | Ảnh đại diện 02 (cắt từ atlas). | `823add81c9cc1916c4a064b6da743d0386f0d94547d5c0f748fe281d58b4206a` |
| `avatars/avatar_03.png` | `avatar/avatar.png @ {{1.305}.{150.150}}` | 150×150 | 36.877 | Ảnh đại diện 03 (cắt từ atlas). | `c3381faa57bde747c7d591a5affa87c692958bab64a6bbfd628a8bd9265bad95` |
| `avatars/avatar_04.png` | `avatar/avatar.png @ {{153.1}.{150.150}}` | 150×150 | 39.190 | Ảnh đại diện 04 (cắt từ atlas). | `b9676806cbf5e01d58f709f76343cb2fc3dfa46619c73f1dc474a796a5ca5cd0` |
| `avatars/avatar_05.png` | `avatar/avatar.png @ {{153.153}.{150.150}}` | 150×150 | 38.962 | Ảnh đại diện 05 (cắt từ atlas). | `ae66f83e5c9d353746884af42dfe563e5b212c549ab942e6558bdba24b3c4de9` |
| `avatars/avatar_06.png` | `avatar/avatar.png @ {{153.305}.{150.150}}` | 150×150 | 39.281 | Ảnh đại diện 06 (cắt từ atlas). | `00a99a9125e70dcc79918f311f020d6b5cbe3f02a153a19544a20886e82ace35` |
| `avatars/avatar_07.png` | `avatar/avatar.png @ {{913.305}.{148.148}}` | 148×148 | 39.678 | Ảnh đại diện 07 (cắt từ atlas). | `c1a3f9af70bd080bcfe000ab73ff9e0838c2ee2af309b05977e647ad1571ff2f` |
| `avatars/avatar_08.png` | `avatar/avatar.png @ {{305.1}.{150.150}}` | 150×150 | 41.541 | Ảnh đại diện 08 (cắt từ atlas). | `f922e4ae5ed47e91dd13545da2d05094c5f1ae53163012eac08ce68aad51080e` |
| `avatars/avatar_09.png` | `avatar/avatar.png @ {{1063.305}.{148.148}}` | 148×148 | 39.407 | Ảnh đại diện 09 (cắt từ atlas). | `0c1e4acf0a5d4a8a3891755e73c59ecaa34ed1985abdc03e62bf9ab22e3b8b52` |
| `avatars/avatar_10.png` | `avatar/avatar.png @ {{305.153}.{150.150}}` | 150×150 | 39.488 | Ảnh đại diện 10 (cắt từ atlas). | `4522a2e629f393d21e561861907c41ee091a71f928f9448b86beece625c05434` |
| `avatars/avatar_11.png` | `avatar/avatar.png @ {{305.305}.{150.150}}` | 150×150 | 49.716 | Ảnh đại diện 11 (cắt từ atlas). | `26443f684552edc920e6659487d046e51f84f069d4fd09b5a33a7e14d84be07c` |
| `avatars/avatar_12.png` | `avatar/avatar.png @ {{457.1}.{150.150}}` | 150×150 | 47.099 | Ảnh đại diện 12 (cắt từ atlas). | `3cbcbb240ba3c8ec8d9c1e49aecf50182b93d038d52711e8e6207474753b97a8` |
| `avatars/avatar_13.png` | `avatar/avatar.png @ {{457.153}.{150.150}}` | 150×150 | 41.767 | Ảnh đại diện 13 (cắt từ atlas). | `f57c288da65950094979673b754740b18b449738856d131e3713d41cf9f58098` |
| `avatars/avatar_14.png` | `avatar/avatar.png @ {{457.305}.{150.150}}` | 150×150 | 46.581 | Ảnh đại diện 14 (cắt từ atlas). | `4b32c69085c6252653e19387b3fe9312a528b5529274ece3dd2422941923f5cc` |
| `avatars/avatar_15.png` | `avatar/avatar.png @ {{609.1}.{150.150}}` | 150×150 | 40.225 | Ảnh đại diện 15 (cắt từ atlas). | `28fec79a87b77ebcf199a784d6c1388b9cdff03d8e988a2cf709984aa719fd01` |
| `avatars/avatar_16.png` | `avatar/avatar.png @ {{609.153}.{150.150}}` | 150×150 | 47.966 | Ảnh đại diện 16 (cắt từ atlas). | `4bb72c778e2d53c42493b5a4cc3c2fd3d7905d1d625dff56de8029f433d162b5` |
| `avatars/avatar_17.png` | `avatar/avatar.png @ {{609.305}.{150.150}}` | 150×150 | 36.632 | Ảnh đại diện 17 (cắt từ atlas). | `9d54a48743394ea47f9091b0c3ad34b867383f6dbabe074dcee877a0e38b5670` |
| `avatars/avatar_18.png` | `avatar/avatar.png @ {{761.1}.{150.150}}` | 150×150 | 45.892 | Ảnh đại diện 18 (cắt từ atlas). | `c93aa55aced9075e7100e0534fd97d9f52dd296b7287c32978582b372521c4c9` |
| `avatars/avatar_19.png` | `avatar/avatar.png @ {{761.153}.{150.150}}` | 150×150 | 45.498 | Ảnh đại diện 19 (cắt từ atlas). | `77250310a457399e4feb6afc93b80c6f749845550c03732e78420666e159243e` |
| `avatars/avatar_20.png` | `avatar/avatar.png @ {{761.305}.{150.150}}` | 150×150 | 44.613 | Ảnh đại diện 20 (cắt từ atlas). | `18aef3c63876c34d93a6afcf6b4b8a0b8fb436294c5f0daaced4ed75c005a5f1` |
