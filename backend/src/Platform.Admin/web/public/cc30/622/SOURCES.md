# Ảnh Sắc Xuân Chợ Tết (gid 622, dịch vụ 9906) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 14 ảnh chép **nguyên byte** từ bundle `ktek_slot_9906` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9906/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư mục
  đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slot_9906/`) **giống hệt**: đã băm sha256 **cả 14 tệp** ở hai bundle và so
  từng cặp — khớp từng byte cả 14, không tệp nào thiếu.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng **449.898 byte** (440 KB) — dưới trần
  ~1,5 MB một trang.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.SacXuanChoTet.SacXuanChoTetSymbols`) ⇒ trang không cần bảng tra: ô lưới
  mang mã, ảnh là `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 14 ảnh, không ảnh nào có.

## Mã nào là ảnh nào — bằng chứng

Client tra ảnh bằng **tên frame**, không bằng tên tệp. Chuỗi đầy đủ:

1. `SlotSymbol9906.changeToSymbol(name)` (`scripts/T548/SlotSymbol9906.js:50-70`) lấy ảnh bằng `this.assets[name]`, trong đó
   `name` là **tên ký hiệu trên dây** (`"2"`, `"K"`, `"JP"`…; `"JP1"` được đổi về `"JP"` ở `:51-53`).
2. `this.assets` dựng ở lớp cha `SlotSymbol.onLoad` (`assets/scripts/T331/SlotSymbol.js:20`) bằng
   `convertAssetArrayToObject(this.symbols)`, và hàm ấy (`assets/scripts/T249/utils.js:434-441`) đánh khoá mảng theo
   **`_name` của từng SpriteFrame**.
3. Mảng `symbols` ấy nằm trong prefab `_frompack/SlotSymbol9906.prefab` (component `37f76TKKhFKYLQNTeGptXpp`) và có **13 mục**,
   mỗi mục một `__uuid__`.
4. Mỗi uuid giải ra (tệp, `_name`) qua `subMetas` của `.png.meta` — cột **Nguồn** và cột **Frame** dưới đây là kết quả chuỗi ấy.

Server gửi đúng những tên ấy: `SacXuanChoTetSymbols.NameOf` (`backend/src/Games.Slots/SacXuanChoTet/SacXuanChoTetSymbols.cs`)
— `Envelope` → `"2"`, `Pouch` → `"3"`, `BanhTet` → `"4"`, `BanhChung` → `"5"`, `Tangerine` → `"6"`, `Chrysanthemum` → `"7"`,
`Eight` → `"8"`, `Nine` → `"9"`, `Jack` → `"J"`, `Queen` → `"Q"`, `Wild` → `"K"`, `Scatter` → `"A"`, `Jackpot` → `"JP"`.

🔴 **Chữ trên ảnh không phải mã.** Hai ký hiệu rẻ tiền nhất mang mã dây `"8"` và `"9"` nhưng **vẽ chữ A và chữ K**. Vì vậy
`symbol-8.png` là chữ **A** còn `symbol-9.png` là chữ **K** — không phải lỗi đặt tên, và **không** phải Scatter hay Wild: Scatter
của bản này là `"A"` (mã 13, ảnh gian hàng chợ Tết có chữ SCATTER) và Wild là `"K"` (mã 12, chữ Hỷ đỏ có chữ WILD). Chính chỗ
này đã làm tên trong mã nguồn phải đổi một lần: `LetterA`/`LetterK` → `Eight`/`Nine`.

🔴 **Cùng một tên tệp nằm ở hai chỗ.** Trong `_autoatlas/trang_18b14f4c5/` vừa có `2.png`, `3.png`, `J.png`, `Q.png` ở gốc, vừa
có `2/2.png`, `2/3.png`, `2/J.png`, `2/Q.png` trong thư mục con `2/` (bản dịch ngược tách tệp trùng tên). Bốn cặp ấy là **ảnh
khác nhau**. Bảng dưới lấy đúng nhánh mà uuid trong prefab trỏ tới — không đoán theo tên: mã 2, 3, 10 và 11 lấy bản ở **gốc**,
còn mã 4–9 và 12–14 lấy bản trong **`2/`**.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra (`_name` của SpriteFrame) · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `2` | Bao lì xì đỏ, đồng tiền vàng (ăn tiền nhất, **mèo bên trái nuốt**) | `symbol-2.png` | `_autoatlas/trang_18b14f4c5/2.png` | `2` | 200x200 | 57.811 | `bf4cef9798bcb67d09c367b61f9933fd91f05f5c84876caee065a4e1e115c380` |
| `3` | Túi vàng đỏ, thỏi vàng (**hổ bên phải nuốt**) | `symbol-3.png` | `_autoatlas/trang_18b14f4c5/3.png` | `3` | 200x200 | 57.012 | `7dc2ba2fc31fc2dbdc215eeeef2bc0cb940c7284fcdfc7af033bfa947904e94f` |
| `4` | Bánh tét (đòn lá chuối, nhãn đỏ "Tết") | `symbol-4.png` | `_autoatlas/trang_18b14f4c5/2/4.png` | `4` | 200x200 | 26.237 | `c6327e03c5e5c46c9d4a1c4a5950c03194c9120e0ff0ee38f9419e07175ce429` |
| `5` | Bánh chưng (vuông, nhãn đỏ "Lộc") | `symbol-5.png` | `_autoatlas/trang_18b14f4c5/2/5.png` | `5` | 200x200 | 22.947 | `4997aa1b27f48732fd81049f56e740c1696418d0775f44eb086f28bd840e9f02` |
| `6` | Quả quýt và hai múi | `symbol-6.png` | `_autoatlas/trang_18b14f4c5/2/6.png` | `6` | 200x200 | 13.268 | `0c9624b96479bb81a47c386572c97597292be2a316dbbff5eff4fee79d25501b` |
| `7` | Giỏ hoa cúc vàng | `symbol-7.png` | `_autoatlas/trang_18b14f4c5/2/7.png` | `7` | 200x200 | 22.683 | `bdb4899154b12a5314efc7655edebd7322a792e63af52a20fc9c460bd7de8185` |
| `8` | Chữ **A** vàng, hoa đào | `symbol-8.png` | `_autoatlas/trang_18b14f4c5/2/8.png` | `8` | 200x200 | 14.376 | `583b1cd7f0f614bc2c27d2276cafbaa6a4f5a4b7478cea84ea3ae172a294c84e` |
| `9` | Chữ **K** đỏ, hoa mai | `symbol-9.png` | `_autoatlas/trang_18b14f4c5/2/9.png` | `9` | 200x200 | 17.414 | `90f286524d42ebf9580c894ecd404a9b6409436b3436ea44174cd93bd75f1a19` |
| `10` | Chữ **J** tím, quả quýt | `symbol-10.png` | `_autoatlas/trang_18b14f4c5/J.png` | `J` | 200x200 | 11.697 | `377117107aef5e8b6d16f73e5a972a9daa658fec2e13228242a35798850bd328` |
| `11` | Chữ **Q** xanh, hoa sen | `symbol-11.png` | `_autoatlas/trang_18b14f4c5/Q.png` | `Q` | 200x200 | 16.229 | `43d8ab0aca303168d82549a5ff38be68b36eb0cb2124a7b32b8a303987af8374` |
| `12` | Wild — chữ Hỷ đỏ trên quạt, chữ WILD (chỉ cuộn 2–5) | `symbol-12.png` | `_autoatlas/trang_18b14f4c5/2/K.png` | `K` | 200x200 | 46.674 | `3d0e3d937febc30fbf1518fb1e6b47d93872778b07ab8c613f3f1de16a5a53c6` |
| `13` | Scatter — gian hàng chợ Tết đầy hoa quả, chữ SCATTER | `symbol-13.png` | `_autoatlas/trang_18b14f4c5/2/A.png` | `A` | 200x200 | 64.481 | `fd2d27078dbd19e12e32ff05109e8cfd6bfde9cd1d6c59f242b130a173ba51a0` |
| `14` | Jackpot — ngựa và ếch ở quầy chợ, chữ JACKPOT (chỉ vòng miễn phí) | `symbol-14.png` | `_autoatlas/trang_18b14f4c5/2/JP.png` | `JP` | 300x300 | 34.008 | `dfddce1071e0a992d86b708152565a1ff28ffe0a52057744847d0476895cbe17` |
| `—` | Chữ tựa "SẮC XUÂN CHỢ TẾT" trên khung tre | `title.png` | `_autoatlas/trang_18b8476ad/Logo_SXCT.png` | — | 200x94 | 45.061 | `3df3a97037d4c6c50adbf40a9cf2989590191b98e94328d017b369210e7db0d4` |

Tổng: **449.898 byte** (440 KB).

## Bản build nào vẽ được những ảnh này (AK1)

🔴 Bundle 9906 **nằm trong danh sách AK1**. Trên bản client hai cổng đang phục vụ (`hitclub-2712z`, `go88-2712z`), mười ba
frame ký hiệu của bundle mang đuôi băm — `2_bc4a339e`, `3_ebbe25f1`, `4_2798101c`, `5_6553012b`, `6_44df9fbc`, `7_85fa397d`,
`8_ce3b51eb`, `9_699b0b61`, `J_df71a894`, `Q_62597834`, `K_cc3050aa`, `A_b8e524c2`, `JP_f2517323` — trong khi
`SlotSymbol9906.changeToSymbol` tra bằng tên trần (`"2"`, `"K"`, `"JP"`…), nên **không ô nào vẽ được** và client không ném
lỗi ở đâu cả. Bản `hitclub-2712b` / `go88-2712b` (vá AK1 của chat 04) đã trả mười ba tên về nguyên: đo lại trên hai bản
ấy ra **0** tên có đuôi băm. **Công tắc 622 chỉ mở sau khi bản 2712b được phát hành**, và bài chơi thử
`e2e/genb-sacxuanchotet-flow.mjs` phải chạy trên bản đó.

Ảnh trong thư mục này lấy từ **nguồn** (`Client/hitclub/assets/…`), nơi AK1 đã vá, nên chúng đúng tên và đúng ảnh.
