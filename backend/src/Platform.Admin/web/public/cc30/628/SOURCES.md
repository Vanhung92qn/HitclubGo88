# Ảnh Kho Báu Tứ Linh (gid 628, dịch vụ 9991) — nguồn trong client

Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 17 ảnh chép **nguyên byte** từ bundle `ktek_slot_9991` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9991/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ
  `_autoatlas/trang_17f87744c/` trong thư mục đó. Bản Go88
  (`Client/go88-m1/assets/subgames/ktek_slot_9991/_autoatlas/trang_17f87744c/`) **giống hệt**: đã băm đối chiếu **cả 17 tệp**,
  sha256 khớp từng tệp một.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở bảng dưới = sha256 của tệp nguồn. Tổng 428.166 byte; tệp lớn nhất 52.484 byte.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.TuLinh.TuLinhSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã, ảnh là
  `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem **cả 17 ảnh**, không ảnh nào có.

## 🔴 Tên tệp KHÔNG phải tên ô — phải đi qua prefab

Bẫy chung của nhóm Ktek (`H:\giao-viec\dot-4\KTEK-CHUNG.md`): trong atlas này **tên tệp trùng tên ô nhưng không phải tệp của ô
đó**. Ví dụ `3.png` ở gốc đúng là con rồng xanh (ô `3`), nhưng `2.png` ở gốc là một **khung sáng**, không phải cá chép; cá chép
nằm ở `4/2.png`. Chép theo tên tệp ra 8 ảnh sai (mã 1, 4, 6, 9, 10, 11, 12, 16).

Cách đúng: client không tra ảnh bằng tên tệp mà bằng **thứ tự mảng `symbols`** của prefab `_frompack/SlotSymbol9991.prefab`
(lớp `scripts/T562/SlotSymbol9991.js`, `changeToSymbol` lấy theo tên frame của mảng ấy). Mảng có **17 phần tử**, đúng 17 ô mà
server gửi — thiếu `10` (ô trống của TOP UP), mà ô trống thì không vẽ gì (`Cc30SlotGrid.NoCell`, xem
`TuLinhGame.ReadGrid`). Đã lần từng `__uuid__` của mảng ấy về `subMetas` của từng `.png.meta` trong bundle để ra bảng dưới.

Mảng `blurSymbols` (15 ảnh mờ lúc cuộn) và `symbolsDontUseSpine` (ba chữ A, K, Q — ba ô duy nhất không chạy spine) không dùng ở
trang admin.

## Mã nào là ảnh nào

| Mã (`TuLinhSymbols`) | Tên ô trên dây | Tệp nguồn | Byte | sha256 | Go88 | Nội dung (đã mở xem) |
|---|---|---|---|---|---|---|
| 1 `Fish` | `2` | `4/2.png` | 33.984 | `b8788b066466239021284d2cc50cce24f6b263b9e58b9a1980449664184ed1db` | khớp | cá chép vàng |
| 2 `Turtle` | `6` | `6.png` | 14.361 | `4148eab9932f07dcc08fda1471758b2ac7f0c7b0228e499e96ba6f510c2ce78e` | khớp | rùa xanh |
| 3 `GoldTurtle` | `66` | `66.png` | 15.939 | `50f00cf30b68682695205c8fb026352ba1d35b0f65eb93536f47901631797811` | khớp | rùa vàng |
| 4 `Tiger` | `5` | `2/5.png` | 17.671 | `7d204a4579974e2fd15abf30cbac7452f254c5a36540726874484bae6a399728` | khớp | hổ trắng |
| 5 `GoldTiger` | `55` | `55.png` | 19.070 | `12250d476ef04cb82cf226dc911d33f3cdac3e518e8efcbf7a8addbfe16f89ab` | khớp | hổ vàng |
| 6 `Phoenix` | `4` | `4/4.png` | 44.105 | `c3dca484bd125e39f6bc2fa53c7980a9086df11a0bd9bb2dbda984a08112d0d9` | khớp | phượng đỏ |
| 7 `GoldPhoenix` | `44` | `44.png` | 44.526 | `3d9b6d942c58b04a086dc82a5aa302df308d249ee20dbeacf7bb260a038a578b` | khớp | phượng vàng |
| 8 `Dragon` | `3` | `3.png` | 52.484 | `6b82e1606205eca6bf785f19159e6ec962f7a0b6dec1c85f412cd40fa8add577` | khớp | đầu rồng xanh |
| 9 `GoldDragon` | `33` | `2/33.png` | 52.453 | `01bc613b1cf771d9f6fdc2e0b8b5dae523c70390a84150f3f551d8d53fc8c446` | khớp | đầu rồng vàng (ảnh huy hiệu) |
| 10 `CardA` | `7` | `2/7.png` | 9.176 | `e6b18b4881fdf0e0414ce716f364ef5759582c1f8f66cec7e6214461c6bcac03` | khớp | chữ A xanh dương |
| 11 `CardK` | `8` | `5/8.png` | 8.980 | `aa2c8962239079d2fc0319a89dc0353f6980e56e8c7d8c914d5a31120a11f8dd` | khớp | chữ K xanh lá |
| 12 `CardQ` | `9` | `4/9.png` | 9.497 | `88a652473760a26e65948aa96c2c1a608c5f76d639355999282fd88c842a1f7f` | khớp | chữ Q tím |
| 13 `Wild` | `K` | `K.png` | 17.382 | `cc2c558a118054946b45290c9572ba87bcb6c236609ef086e9dcb4e410b01912` | khớp | cầu lửa, chữ WILD |
| 14 `Scatter` | `A` | `A.png` | 18.445 | `ce43606d106f22832f04da0c0824bdade671208fb9db50bc30bdf9e988a99cca` | khớp | cầu điện xanh dương |
| 15 `Gem` | `A1` | `A1.png` | 22.766 | `313f479a3dcda0072cc1c07f22245ed633b95caad7417387a9b8be08a32974f3` | khớp | ngọc xanh lá |
| 16 `GoldGem` | `A2` | `2/A2.png` | 31.115 | `cbac080a6e09ff378332fd50f653647560ab91100a741f56e5577167ae9c2fde` | khớp | ngọc vàng |
| 17 `Plus` | `J` | `J.png` | 16.212 | `11dd311e20ed2e1110e5052c0096266158b7f8db0f0088c1c59c1e160ec672bd` | khớp | bảng "+1 SPIN" |

Huy hiệu của ô sảnh trong trang admin: `symbol-9.png` (rồng vàng) — ô trả cao nhất và là ảnh duy nhất còn đọc được ở cỡ huy hiệu.

Màu nhấn `137, 87, 217` lấy từ nền bàn chính `Sprites/_6/BG_MainG.jpg` (màu hay gặp nhất `rgb(25, 8, 52)`, sắc 263°), kéo sáng
để đọc được trên nền tối.
