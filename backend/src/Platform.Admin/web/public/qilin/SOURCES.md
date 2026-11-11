# Ảnh Kỳ Lân (Sun Lân) — nguồn trong client
Ngày: 2026-11-10 · Trạng thái: 🟢 HIỆN HÀNH — 22 ảnh đại diện của Kỳ Lân (gid 508) chép nguyên byte từ client cho trang admin
bản 2 (`src/Qilin.tsx`); mỗi tệp: nguồn, cỡ, sha256.

- **Nguồn**: repo client `C:\SourceCode\Client`; đường dẫn nguồn tính từ `Client/assets/`. Đều là PNG nền trong suốt.
- **Chép nguyên byte, chỉ giữ tên** (`copy_qilin_art.py` của làn): sha256 dưới đây = sha256 tệp nguồn; đã băm lại từng bản chép sau
  khi chép. khớp hết. Tổng 309.996 byte.
- **Ảnh đại diện**: server chọn theo id người chơi, `avatar_` + (|id mod 20| + 1) (`Platform.GameHost/Realtime/Avatars.cs`); client
  Kỳ Lân vẽ ảnh cùng tên trong `qilin_game/sprites/Main/avatar` (khung `100`/`1106`, ô `a`); trang admin tính đúng như vậy.
- **Bàn cờ 32 ô, kỳ lân, xúc xắc, viên ngọc, huy hiệu hạng — vẽ bằng SVG/CSS** trong `Qilin.tsx`/`qilin.css`, KHÔNG chép ảnh (ảnh client
  là spine atlas / mô hình 3D, không phải sprite tĩnh sạch); không chép gì in thương hiệu nhà vận hành cũ.

| Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|
| `avatars/avatar_01.png` | `qilin_game/sprites/Main/avatar/avatar_01.png` | 126×126 | 13.986 | Ảnh đại diện 1 của game. | `a37c1adda4e3d19e87ec9c79ae2d72a973725236eb5a59ee28f5edf2cc94704c` |
| `avatars/avatar_02.png` | `qilin_game/sprites/Main/avatar/avatar_02.png` | 126×126 | 14.504 | Ảnh đại diện 2 của game. | `9db090d239a8cbc065daee6905eba8ba90826fb7e57143fd0038867533e74972` |
| `avatars/avatar_03.png` | `qilin_game/sprites/Main/avatar/avatar_03.png` | 126×126 | 13.495 | Ảnh đại diện 3 của game. | `41c2f9470c734f6325a4be80d08ce9fe6d63e55a089a92ff306d5282f7d265e9` |
| `avatars/avatar_04.png` | `qilin_game/sprites/Main/avatar/avatar_04.png` | 126×126 | 13.639 | Ảnh đại diện 4 của game. | `7ad0ae8dec4041f0e705dd00a4a598ee3c382b3a2f3ec9ceb80716f8aa1879e7` |
| `avatars/avatar_05.png` | `qilin_game/sprites/Main/avatar/avatar_05.png` | 126×126 | 14.005 | Ảnh đại diện 5 của game. | `5b41060da521b01bd9076a2e16873a7cc5f2c956e52ea0c3f1cd5cc4e4c17f14` |
| `avatars/avatar_06.png` | `qilin_game/sprites/Main/avatar/avatar_06.png` | 126×126 | 13.713 | Ảnh đại diện 6 của game. | `9e042316cbeac2eda1f66c366b13a56cf9abf35e983fb77fcd0864db7f20fcdd` |
| `avatars/avatar_07.png` | `qilin_game/sprites/Main/avatar/avatar_07.png` | 126×126 | 14.066 | Ảnh đại diện 7 của game. | `d9ba3c359207c248eeed54a9f991e62a6aeb46c3a349ce27dfa9137d6887b98e` |
| `avatars/avatar_08.png` | `qilin_game/sprites/Main/avatar/avatar_08.png` | 126×126 | 14.498 | Ảnh đại diện 8 của game. | `abc7faac57481a709becd0821e9bbcc03ada803aae245fff5df82606da4e52ac` |
| `avatars/avatar_09.png` | `qilin_game/sprites/Main/avatar/avatar_09.png` | 126×126 | 14.809 | Ảnh đại diện 9 của game. | `99f8e7c0971f1abffceea36fd2011ab6f2643f09cadb97b58b6fc803a798cbe1` |
| `avatars/avatar_10.png` | `qilin_game/sprites/Main/avatar/avatar_10.png` | 126×126 | 13.955 | Ảnh đại diện 10 của game. | `0ce5cd9f391c23a3d6ca381bd3616d8d32a26a06ea7069e181893f9df1d36aaf` |
| `avatars/avatar_11.png` | `qilin_game/sprites/Main/avatar/avatar_11.png` | 126×126 | 16.685 | Ảnh đại diện 11 của game. | `6338aaff9ff6d0172980ab65c277cb1afe6ceee15bf995da5fd5cdb25a4e9bd2` |
| `avatars/avatar_12.png` | `qilin_game/sprites/Main/avatar/avatar_12.png` | 126×126 | 15.067 | Ảnh đại diện 12 của game. | `193cd2aa30692b137f514b0c4df37a5b43bfd10aea85bbd5d38a09dd23ab92ea` |
| `avatars/avatar_13.png` | `qilin_game/sprites/Main/avatar/avatar_13.png` | 126×126 | 15.038 | Ảnh đại diện 13 của game. | `5757e509d303178394cae8966497c54d0e9c318eb91ee08b4c5036811f8b3fb1` |
| `avatars/avatar_14.png` | `qilin_game/sprites/Main/avatar/avatar_14.png` | 126×126 | 17.605 | Ảnh đại diện 14 của game. | `b62ee13711de1605ff3f1f74d4b1280d8409982c3dd306d062e5829c4543a14f` |
| `avatars/avatar_15.png` | `qilin_game/sprites/Main/avatar/avatar_15.png` | 126×126 | 12.762 | Ảnh đại diện 15 của game. | `d92c691f340572e6316b87a791e4d4a589491d719e11abc993b46c8f24194a8d` |
| `avatars/avatar_16.png` | `qilin_game/sprites/Main/avatar/avatar_16.png` | 126×126 | 15.095 | Ảnh đại diện 16 của game. | `92d44e886c673d6f488a69c93cba2607216f9d94d79673276e86246b90f00cde` |
| `avatars/avatar_17.png` | `qilin_game/sprites/Main/avatar/avatar_17.png` | 126×126 | 11.752 | Ảnh đại diện 17 của game. | `4ad5a7d5f04a8c8bb592951cd7d15f012fb5139dbb3eff20e16e05a25b051c33` |
| `avatars/avatar_18.png` | `qilin_game/sprites/Main/avatar/avatar_18.png` | 126×126 | 14.008 | Ảnh đại diện 18 của game. | `08aca707c90470530670ec885065a6b89b69f3bb09a1b730da0c79523fb1414f` |
| `avatars/avatar_19.png` | `qilin_game/sprites/Main/avatar/avatar_19.png` | 126×126 | 13.644 | Ảnh đại diện 19 của game. | `2fd4d14a7539afa6e57e62d7ee6695c033e367828d1897abdac167abbae99002` |
| `avatars/avatar_20.png` | `qilin_game/sprites/Main/avatar/avatar_20.png` | 126×126 | 14.283 | Ảnh đại diện 20 của game. | `2dcbf263a825fe89822f9a5b37a2105eb5b4e278e90f7f45356270b433b35698` |
| `avatars/avatar_default.png` | `qilin_game/sprites/Main/avatar/avatar_default.png` | 126×126 | 12.426 | Ảnh đại diện mặc định của game. | `42fa9a2bbed98f4a5319d5e8c930372b18088fd3d7dc923a715b00d177a97f45` |
| `avatars/avatar_incognito.png` | `qilin_game/sprites/Main/avatar/avatar_incognito.png` | 126×126 | 10.961 | Ảnh đại diện ẩn danh của game. | `fb6f90979314c0d9e91a5fd29e4ce69dca9405c6afe21fa7831fa32f4f38873e` |
