# Ảnh Kho Báu Aztec (gid 635, dịch vụ `gps_aztec`) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 13 ảnh chép **nguyên byte** từ bộ `c6-resources/c6-aztec` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Khác mọi bản Ktek, bản này không đi cửa cc30 mà đi cửa C6
(`docs/cong/go88/HOP-DONG-AZTEC.md`), nhưng trang admin thì vẫn là trang chung của họ slot.

- **Nguồn**: `C:\Hitclubgo88\Client\go88-m1\assets\resources\c6-resources\c6-aztec/` (chỉ đọc). Mọi đường dẫn dưới đây tính
  từ thư mục đó. Bản Hitclub (`Client/hitclub/assets/resources/c6-resources/c6-aztec/`) **giống hệt**: đã so **cả 13 tệp nguồn**
  giữa hai cổng trước khi ghi, khớp từng byte.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng **200.576 byte** (196 KB) — nhẹ nhất trong
  họ, vì ảnh của bản này là 130×130 chứ không phải 300×300.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.Aztec.AztecSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã, ảnh là
  `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem **cả 13 ảnh** (một tờ ảnh ghép), không ảnh nào có. Chữ duy
  nhất trên ảnh là chữ của chính game: `WILD`, `SCATTER`, và các chất bài `A K Q J 10`.
- **Không có ảnh tựa**: bộ này không mang logo hay tên game ở đâu cả (đã tìm `*logo*`, `*title*`: không có tệp nào), nên khối
  `art` của 635 **không khai `title`**. Tên "Kho Báu Aztec" là tên sảnh đặt.

## Mã nào là ảnh nào — bằng chứng

Ba chặng, đều ở mã client, đi từ mã server tới tệp ảnh:

1. **Mã server → tên mã client**: `C6_AZTEC_FullApiAdapter.symbolIdToCode` (`T778/C6_AZTEC_FullApiAdapter.ts:113-143`) —
   `2 → "Wild"`, `3 → "Scatter"`, `100 → "A"`, `101 → "K"`, `102 → "Q"`, `103 → "J"`, `104 → "10"`, `200 → "Yellow"`,
   `201 → "Red"`, `202 → "Pink"`, `203 → "Violet"`, `204 → "Blue"`, `205 → "Green"`. Đây cũng là bảng mà `AztecSymbols` dựng theo.
2. **Tên mã → tên đầy đủ**: `C6_AZTEC_ReelBlockView.symbolCodeToName` (`T783/C6_AZTEC_ReelBlockView.ts:240-270`) — `"A" → "Ace"`,
   `"K" → "King"`, `"Q" → "Queen"`, `"J" → "Jack"`, `"10" → "Ten"`, còn lại giữ nguyên.
3. **Tên đầy đủ → tệp**: `resolveSymbolConfig` (`T783/C6_AZTEC_ReelBlockView.ts:53-59`) tìm trong `SymbolDefinitions`
   (`T776/C6_AZTEC_SymbolDefinitions.ts`) mục có `name` khớp, rồi đọc `icon` của mục đó. Cột **frame** trong bảng dưới là
   `name` ấy.

🔴 **Hai ngoại lệ, cả hai đều có lý do đọc được trong mã**:

- **Wild không khai `icon`** (`SymbolDefinitions` mục 11: chỉ có `blur`, `skeleton`, `frame`): ô Wild trên cuộn là spine chứ không
  phải ảnh phẳng. Bộ `icons/` vẫn có `wild_ic.png`, nhưng đó chỉ là **chữ "WILD"** 113×48 và không một dòng mã nào gọi tới
  nó. Vì vậy lấy `frame[0]` của chính mục ấy — `symbols/frames/wild_x1.png` — là ô Wild cao một ô như client vẽ: mặt người
  trên nền vàng, chữ WILD ở dưới.
- **Scatter thì ngược lại**: mục 12 có `icon` (`scatter_ic.png`, chữ "SCATTER"), còn `frame[0]` (`scatter_x1.png`) là **khung
  vàng rỗng** — phần hình do spine vẽ đè lên. Nên Scatter lấy `icon`, không lấy frame. Đã mở xem cả hai trước khi chọn.

Cùng lý do ấy, 11 ký hiệu thường đều lấy `icon`: `frames/<tên>_x1..x4` của chúng chỉ là **tấm nền** của ô (đã xem
`yellow_x1.png`: một tấm cam trơn), hình thật do spine vẽ lên trên.

## Khung bạc, khung vàng — không chép ảnh nào

Ô của một khối cao (`Cc30SlotGrid.Marks`) được trang **vẽ viền** chứ không đeo ảnh góc, vì khung của game là bốn mảnh rời
(`symbols/frames/silver_top|bottom|left|right.png` và bộ `gold_*`) chứ không phải một tệp. Hai màu viền lấy từ chính hai bộ ảnh
ấy, đo bằng màu hay gặp nhất của điểm đục:

| Khung | Tệp đo | Màu |
|---|---|---|
| Bạc | `symbols/frames/silver_top.png` | `rgb(202, 214, 221)` |
| Vàng | `symbols/frames/gold_top.png` | `rgb(250, 191, 61)` |

Màu vàng ấy cũng là `accent` của trang (`cc30Slots.ts`). Ô nào là khung vàng thì server nói riêng, qua
`Cc30SlotGrid.Gilt` (`AztecGame.ReadGrid`).

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên `SymbolDefinitions.name` · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `2` | Wild — mặt người, chữ WILD | `symbol-2.png` | `textures/symbols/frames/wild_x1.png` | `Wild` | 132×119 | 40.515 | `1a4db65ea3f0b8bda1d6ea6155e13ec319856992b07d0cedd9e6ebc5fab0e44d` |
| `3` | Scatter — chữ SCATTER | `symbol-3.png` | `textures/symbols/icons/scatter_ic.png` | `Scatter` | 130×130 | 14.825 | `d7515095afd7ba1c0a3a8c533d5d6f3feb36348c9d589b6807db4697d82e8ecf` |
| `100` | A | `symbol-100.png` | `textures/symbols/icons/ace_ic.png` | `Ace` | 130×130 | 7.375 | `2db912229564d93d9454a722d2e438da285723d6fa2c04ce20afa7bab9772510` |
| `101` | K | `symbol-101.png` | `textures/symbols/icons/king_ic.png` | `King` | 130×130 | 8.566 | `410dd91f87efecba83e683efcb11c5774f47340dd3d2db214621121e3aa80c3b` |
| `102` | Q | `symbol-102.png` | `textures/symbols/icons/queen_ic.png` | `Queen` | 130×130 | 9.803 | `06be987bd41ef25d76aa423b7b3b2e02d6b352f4e18fed174620c040f7074e19` |
| `103` | J | `symbol-103.png` | `textures/symbols/icons/jack_ic.png` | `Jack` | 130×130 | 5.609 | `fa69b5af734d5b7dc839c8716fa88e84431a49c6010ca26db27d280860f354d5` |
| `104` | 10 | `symbol-104.png` | `textures/symbols/icons/ten_ic.png` | `Ten` | 130×130 | 9.608 | `6d60714ad3d67de8c904ed352658925603953574777b1a6b4a19cea13457df1c` |
| `200` | Mặt nạ vàng — đắt nhất | `symbol-200.png` | `textures/symbols/icons/yellow_ic.png` | `Yellow` | 130×130 | 26.133 | `579a82704321e1928c3967c7dae3025e5609e08e482ab576fcff295f4ecd01f7` |
| `201` | Mặt nạ đỏ | `symbol-201.png` | `textures/symbols/icons/red_ic.png` | `Red` | 130×130 | 19.841 | `b74e18cdef019e07df8c86a721297229ec7786a758783680c468e17398b1621e` |
| `202` | Đầu thần hồng, mào vàng | `symbol-202.png` | `textures/symbols/icons/pink_ic.png` | `Pink` | 130×130 | 19.761 | `c7f154afb43b90f7df37fbd5e1b5455490a773487f59e97565eaed3c43108152` |
| `203` | Rắn thần tím | `symbol-203.png` | `textures/symbols/icons/violet_ic.png` | `Violet` | 130×130 | 13.860 | `a219b757f4df042b891493d1a4cd7b809ed08f4ff1b7140b939366b428b776c9` |
| `204` | Huy hiệu đá xanh | `symbol-204.png` | `textures/symbols/icons/blue_ic.png` | `Blue` | 130×130 | 13.328 | `cea28d33b08653f42301956e8e270dd7446945f8f5bb99cf25518cdf7f95eb0a` |
| `205` | Bùa đá xanh lá | `symbol-205.png` | `textures/symbols/icons/green_ic.png` | `Green` | 130×130 | 11.352 | `96dec5a87fc9a70d59c193b329bda5d7fa3d993de3f7c52c43143b593caf795b` |

Tổng: **200.576 byte** (196 KB).
