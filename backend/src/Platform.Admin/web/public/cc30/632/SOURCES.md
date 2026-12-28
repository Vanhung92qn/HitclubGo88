# Ảnh Thỏ Ngố (gid 632, dịch vụ 9697) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 15 ảnh lấy từ bundle `ktek_slotv3_9697` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slotv3_9697/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư
  mục đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slotv3_9697/`) **giống hệt**: đã băm `sha256` **cả 15 tệp nguồn** ở hai
  cổng, khớp từng byte cả 15.
- **Mười ảnh chép nguyên byte**, chỉ đổi tên ⇒ sha256 ghi ở đây = sha256 của tệp nguồn. **Năm ảnh là lát cắt** (mã 10–14): cắt
  đúng hình chữ nhật ghi ở cột "cách lấy", **không đụng một pixel nào**, rồi ghi lại thành PNG ⇒ sha256 ghi ở đây là của tệp
  **đã cắt** (tệp nguồn là cả trang atlas, không chép được nguyên trang). Toạ độ là `(trái, trên)–(phải, dưới)`, gốc ở góc trên
  trái, đúng quy ước của tệp `.atlas`.
- Tổng **482.372 byte** (471 KB) — dưới trần ~1,5 MB một trang.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.ThoNgo.ThoNgoSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã, ảnh là
  `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 15 ảnh, không ảnh nào có.

## Mã nào là ảnh nào — bằng chứng

### Chín ký hiệu thường (mã 1–9)

Client tra ảnh bằng **tên frame**, không bằng tên tệp: `SlotSymbolResourceManager.initAssets`
(`assets/scripts/T279/SlotSymbolResourceManager.ts:49-55`) đánh khoá mảng `symbolSfList` theo `symbolCode`. Mảng ấy nằm trong
`_frompack/SymbolPrefab9697.prefab` (component `21079MNFipJZbGw3Qgq/2T5`) và có chín mục: `2 3 4 5 6 7 8 9 A`. Mỗi mục trỏ tệp
bằng `__uuid__`, giải ra tệp qua `subMetas` của `.png.meta` — bảng dưới ghi cả chuỗi đó. Server gửi đúng những tên ấy:
`ThoNgoSymbols.NameOf` (`backend/src/Games.Slots/ThoNgo/ThoNgoSymbols.cs`) — `Lion` → `"2"`, … `Jack` → `"9"`,
`Scatter` → `"A"`.

🔴 **Bản dịch ngược tách tệp trùng tên vào thư mục con `2/`**, nên `_autoatlas/trang_18d754b33/9697_2.png` và
`…/2/9697_2.png` là **hai ảnh khác nhau**: một sắc, một **mờ** (client dùng ảnh mờ lúc cuộn quay, `blurSymbolSfList`). Prefab
chọn `2/` cho bảy mã và thư mục gốc cho hai mã `4`, `6` — nhìn tên tệp mà đoán là lấy nhầm bảy ảnh mờ. Đã kiểm chéo bằng độ nét
(độ lệch chuẩn của ảnh sau `FIND_EDGES`): cả chín lần máy chọn đúng tệp mà prefab trỏ tới.

### Cột WILD (mã 10)

Cột WILD **không có PNG rời**: trong bundle nó là một bộ xương spine 182 xương — ván gỗ nằm ở
`Spines/9697_Symbol_K_Back/9697_Symbol_K_Back.atlas` (vùng `wood-frame_b`, `xy: 2, 2`, `size: 392, 1460`) còn bốn chữ W I L D
là bốn vùng rời của `9697_Symbol_K_Front.atlas` (`text_w2`, `text_i2`, `text_l2`, `text_d2`), do bộ xương xếp chỗ lúc chạy.
Cắt riêng ván gỗ thì ra tấm ván trơn không chữ, ghép lại thì là **tự vẽ**. Vì vậy lấy từ **ảnh luật** `9697_Info_2.png`, nơi
game tự vẽ sẵn cả cột: ván + bốn chữ + chân `$$$` (lead chốt 28/12). Mép trên cắt ở `y = 255` vì hàng 252–254 còn dính viền hồng
của nhãn minh hoạ "1 lượt quay"; nắp cột bị hai nhãn che nên không lấy được, lead đồng ý bỏ.

### Bốn bánh trung thu (mã 11–14) — 🔴 đừng tin mảng sprite trong prefab

`Cake9697.prefab` có mảng `configs` bốn mục `cakeInfo` `"1" "2" "3" "4"` trỏ `9697_Progress_Cake_1…4.png`. **Mảng đó không phải
bảng tra của bánh**: `Cake9697.onUpdateCake` (`assets/scripts/T470/Cake9697.ts:38-44`) đọc `t[1]` — ký tự thứ hai của `"K1"` —
rồi gọi `spineCake.setSkin("9697_K" + t[1])`, tức là vẽ bằng **skin spine**, không dùng `sprFrameCakes`. Và skin nói ngược với
thứ tự mảng:

| Skin | Vùng trong `9697_Progress_Cake.json` | Màu | Vùng trong `9697_Symbol_K1234.json` (ảnh trang này lấy) |
|---|---|---|---|
| `9697_K1` | `9697_progress_cake_3` | cam | `gp_pie` |
| `9697_K2` | `9697_progress_cake_2` | hồng | `pinkpie` |
| `9697_K3` | `9697_progress_cake_1` | xanh lá | `gr_pie` |
| `9697_K4` | `9697_progress_cake_4` | kem | `whitepie` |

Nghĩa là K1 ↔ `Progress_Cake_3` và K3 ↔ `Progress_Cake_1` — **đổi chỗ** so với thứ tự mảng. Ba nguồn độc lập đồng ý với nhau:

1. **Ảnh luật** `9697_Info_1.png`: Thập Cẩm **cam** (thưởng nóng 0,5× tổng cược) · Khoai Môn **hồng** (ở lại thêm 1 lượt) ·
   Matcha **xanh lá** (hệ số ×2) · Tuyết **kem** (WILD thường).
2. **Khung ghi của server cũ** (`9697_TutorialData_VND.json`): ô mang `K1` chính là ô được trả tiền mặt (`iCLF` bước 2, 4, 5, 6:
   50.000 = 0,5 × tổng cược 100.000) ⇒ K1 = Thập Cẩm; ô `K2` chính là ô được giữ (`sPF` bước 3: `10-1`, `14-1` đúng hai ô `K2`)
   ⇒ K2 = Khoai Môn; `K3` luôn viết kèm hậu tố `-2` ⇒ K3 = Matcha.
3. **Skin spine** ở bảng trên.

Trang admin lấy **thân bánh** từ tấm ký hiệu `9697_All_Common_Symbol.png` (134×148, nét) chứ không lấy biểu tượng thanh tiến
trình (57×41): cùng một tấm, cùng một kiểu cắt, bốn bánh cùng cỡ. Hoa lá quanh bánh là các vùng rời do bộ xương xếp, không lấy.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên vùng/frame client tra · **px** = rộng×cao · **byte** = cỡ tệp đã ghi.

| Mã | Hình gì | Tệp | Nguồn | Frame | Cách lấy | px | byte | sha256 |
|---|---|---|---|---|---|---|---|---|
| `1` | Lân (ký hiệu đắt nhất) | `symbol-1.png` | `_autoatlas/trang_18d754b33/2/9697_2.png` | `2` | chép nguyên byte | 200x200 | 34.979 | `f03f9ce3de894e2e5ef8f9e9bc5057805ed4b9f3050c7e36ff907f54a5868a5c` |
| `2` | Đèn lồng | `symbol-2.png` | `_autoatlas/trang_18d754b33/2/9697_3.png` | `3` | chép nguyên byte | 200x200 | 27.419 | `15447ec04214cdbdb8e37eee9b2f125f14af9b16ea29f9a550a4037e0af926ee` |
| `3` | Trống | `symbol-3.png` | `_autoatlas/trang_18d754b33/9697_4.png` | `4` | chép nguyên byte | 200x200 | 28.461 | `1dbe047bd5715834ed05c5192246de0f140a67df1e1bf3254dcd81abe51eea3b` |
| `4` | Ấm trà | `symbol-4.png` | `_autoatlas/trang_18d754b33/2/9697_5.png` | `5` | chép nguyên byte | 200x200 | 25.795 | `c1e0d54cae56208d4f9421ffa832a5d48a5dc6fc379e3484c568c42368269428` |
| `5` | Chữ **A** | `symbol-5.png` | `_autoatlas/trang_18d754b33/9697_6.png` | `6` | chép nguyên byte | 200x200 | 11.409 | `cf14d596a40173d541c0c82460011a7eb1ce8512d1fcf81536ee2432eac34ad5` |
| `6` | Chữ **K** | `symbol-6.png` | `_autoatlas/trang_18d754b33/2/9697_7.png` | `7` | chép nguyên byte | 200x200 | 12.673 | `dc114eafeafa35e8519c9808c26b68eed4dd4e6f14286f33b009188efb95747d` |
| `7` | Chữ **Q** | `symbol-7.png` | `_autoatlas/trang_18d754b33/2/9697_8.png` | `8` | chép nguyên byte | 200x200 | 12.317 | `bda83860130ddfa0b97934e18efd6399717d83d43e5ef9df51122d90c9417051` |
| `8` | Chữ **J** | `symbol-8.png` | `_autoatlas/trang_18d754b33/2/9697_9.png` | `9` | chép nguyên byte | 200x200 | 8.935 | `92bb9cb4857c423cdf5f0c58f841e6d5eda4d69b38b67320b1f90564b279cc3b` |
| `9` | Scatter (3 cái mở vòng miễn phí) | `symbol-9.png` | `_autoatlas/trang_18d754b33/2/9697_A.png` | `A` | chép nguyên byte | 200x200 | 43.328 | `4a77638849e2aaa39959862c57677c49c18bc217efc44f73d3b9dab5869a731c` |
| `10` | Cột WILD (phủ cả cuộn) | `symbol-10.png` | `_autoatlas/trang_197cfd098/9697_Info_2.png` | — | cắt ô `(215, 255)–(282, 482)` | 67x227 | 32.647 | `b55cb256c63b66f5446a88c14129a7572cd6a6f3eb3868f5eb30f710a291bf61` |
| `11` | Bánh Thập Cẩm — thưởng nóng 0,5× tổng cược | `symbol-11.png` | `Spines/9697_Symbol_2/9697_All_Common_Symbol.png` | `gp_pie` | cắt ô `(399, 1044)–(533, 1192)` | 134x148 | 32.307 | `81e00355ecf3e62116a7f340bfea3ee7cb7cd721c383f8bc3216f467210bb089` |
| `12` | Bánh Khoai Môn — ở lại thêm 1 lượt | `symbol-12.png` | `Spines/9697_Symbol_2/9697_All_Common_Symbol.png` | `pinkpie` | cắt ô `(1270, 1110)–(1407, 1253)` | 137x143 | 32.622 | `9896b5092f6c0494e7892d0d081480cb52c77755940cfea9a6f984da312b7f1b` |
| `13` | Bánh Matcha — hệ số ×2 | `symbol-13.png` | `Spines/9697_Symbol_2/9697_All_Common_Symbol.png` | `gr_pie` | cắt ô `(399, 892)–(533, 1040)` | 134x148 | 30.188 | `894c92e36c56cd2ce37bcd9fbf1b1abd98f760ed5d8117a271fe9e021b609e95` |
| `14` | Bánh Tuyết — WILD thường | `symbol-14.png` | `Spines/9697_Symbol_2/9697_All_Common_Symbol.png` | `whitepie` | cắt ô `(738, 811)–(870, 951)` | 132x140 | 31.970 | `f47caa12f34f7fa1917c5a65fd2d35f6e10dbec7b4c1e3a71677d35f8ffef5d2` |
| `—` | Chữ tựa "BÁNH VÀNG CỦA THỎ NGỐ" | `title.png` | `_autoatlas/trang_14b827bb0/9697_Logo.png` | — | chép nguyên byte | 454x161 | 117.322 | `f6e9415a96b881a89164186cbebe2c732b0c631f682738b4aaab99e6c7bf1158` |

Tổng: **482.372 byte** (471 KB).
