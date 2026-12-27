# Ảnh Ăn Khế Trả Vàng (gid 624, dịch vụ 9998) — nguồn trong client
Ngày: 2026-12-27 · Trạng thái: 🟢 HIỆN HÀNH — 13 ảnh chép **nguyên byte** từ bundle `ktek_slot_9998` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9998/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư mục đó.
  Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slot_9998/`) **giống hệt**: đã băm sha256 **cả 13 tệp**, khớp hết, cùng tên thư
  mục `_autoatlas/trang_1e41b0518`.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng 639.304 byte; tệp lớn nhất 124.572 byte.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.AnKheTraVang.AnKheTraVangSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã,
  ảnh là `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 13 ảnh (dán thành một tấm rồi nhìn), không ảnh nào có.
- Bản này **không có ảnh tựa** riêng trong bundle (chữ tựa nằm trong nền `9998_BG_MainG.jpg`), nên `art.title` để trống; cũng
  không có ký hiệu phủ cả cuộn (`tall`), không có ảnh đổi theo cuộn (`swapped`), không có ký hiệu phụ (`mark`).

## Mã nào là ảnh nào — bằng chứng

Client không tra ảnh bằng tên tệp mà bằng **tên frame** trong mảng `symbols` của prefab `_frompack/SlotSymbol9998b.prefab`
(lớp `scripts/T528/SlotSymbol9998b.js` kế thừa `scripts/T331/SlotSymbol.js`: `changeToSymbol(t)` lấy `this.assets[t]`, mà
`assets = convertAssetArrayToObject(this.symbols)` đánh khoá mảng ấy theo tên frame). Mảng có 16 frame, theo thứ tự:
`2 3 4 5 6 7 8 9 10 A J K R K1 K2 K3` — mười tên trả thưởng, Scatter `A`, Wild `K`, Bonus `R`, và ba bản Wild đổi màu theo con
chim đã chọn (`K1` trắng, `K2` vàng, `K3` đỏ: `SlotSymbol9998b.js:34-52` `setWildSymbolInFreeMode` đọc `playSession.sfo`).

Server gửi đúng những tên ấy: `AnKheTraVangSymbols.NameOf` (`backend/src/Games.Slots/AnKheTraVang/AnKheTraVangSymbols.cs`) —
`Farmer` → `"10"`, … `Bamboo` → `"4"`, `Phoenix` → `"K"`, `Scatter` → `"A"`, `Bonus` → `"R"`. Nên **mã ⇄ frame ⇄ tệp** là một dây
liền; bảng dưới ghi cả ba. Mỗi uuid trong mảng `symbols` đã được dò ngược về tệp qua `.meta` của nó.

**Ba bản Wild đổi màu (`K1`, `K2`, `K3`) không chép**: server chỉ có MỘT mã Wild (`Phoenix` 11) và chỉ gửi `"K"`; màu là việc của
client, chọn theo con chim người chơi bấm. Trang admin vẽ một ảnh Wild duy nhất và nói hệ số nhân ở phần chữ.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn (trong `_autoatlas/trang_1e41b0518/`) | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `1` | Người em, khung đỏ — ký hiệu cao nhất (388 xu năm cuộn) | `symbol-1.png` | `9998_10_f9077fad.png` | `10` | 160×160 | 45.460 | `18a5dde29f7163daafe4009a4449926cc6edc28a462b07c4d0445261aa0a5e52` |
| `2` | Vợ người em, khung tím | `symbol-2.png` | `9998_J.png` | `J` | 160×160 | 44.147 | `86c0205d09e3f25fe76c46acaebac2dd80c19fe657fc426a722efb937b051947` |
| `3` | Người anh cầm đồng vàng, khung xanh | `symbol-3.png` | `9998_7.png` | `7` | 160×160 | 45.429 | `bf2f31fd3521bad5ba1d6ae28a9d2f9c21b63b4709b590b653abef3083362e8c` |
| `4` | Vợ người anh, áo lục, đeo chuỗi ngọc | `symbol-4.png` | `9998_9.png` | `9` | 160×160 | 43.533 | `0c7947c2ae460dd1113324f2846f1bdff40deb4f87584119523d39ed2bb84f83` |
| `5` | Cây khế trên gò đất | `symbol-5.png` | `9998_3_d3861c92.png` | `3` | 160×160 | 39.088 | `cbe40ec3b28eb14e6657ccdaa515cce30947613d12d089643ed9936d81c5b8af` |
| `6` | Túi vàng, thỏi vàng tràn miệng túi | `symbol-6.png` | `9998_6.png` | `6` | 160×160 | 35.483 | `e162f8406e1fa36cffb39a2803138a34ae3f62fb5bf022fe67d6e2265e7f1fce` |
| `7` | Mảnh vườn có ao | `symbol-7.png` | `9998_5_4f9dd1d5.png` | `5` | 160×160 | 34.779 | `2ee645a0eed20208b18ce0c6d5447b53fd9d1026c78503d7fe3ad6cc94e717c7` |
| `8` | Túp lều tranh | `symbol-8.png` | `9998_2_f6a197a7.png` | `2` | 160×160 | 40.505 | `c3a8ed3cc4c6e9eeb5bef7349915efb4b5aa1c82a4ff7698ff81995fa928e196` |
| `9` | Giếng nước có cần | `symbol-9.png` | `9998_8_e1b44927.png` | `8` | 160×160 | 35.953 | `08b5a4f6355c3ff5619da206ebd771a466ef31e1966cd84d94f672f91d28600a` |
| `10` | Khóm tre — ký hiệu thấp nhất (8 xu năm cuộn) | `symbol-10.png` | `9998_4_e199aa49.png` | `4` | 160×160 | 39.385 | `785078fe47a500ad6004e84b584e55ee88c783fceb809d686a762d4851433bc3` |
| `11` | Wild: chim phượng, chữ WILD | `symbol-11.png` | `9998_K_5346fee6.png` | `K` | 250×250 | 124.572 | `12d8cd2a032a3fea379581f11caa1c7d49f42b0f5f3c9c3227eda7f362efbaf0` |
| `12` | Scatter: quả khế, chữ SCATTER | `symbol-12.png` | `9998_A_99aef63a.png` | `A` | 250×250 | 54.064 | `8eb0003d7905bb3712515acab4c375dd7512976c5100221e320cc2b2edbba01d` |
| `13` | Bonus: túi vàng, chữ BONUS | `symbol-13.png` | `9998_R_21f19ba3.png` | `R` | 250×250 | 56.906 | `75ffec9894309a996ef98662507e13b8dee335d85f4f7077aea9da410a910a50` |

Tổng: **639.304 byte** (624 KB) — dưới trần ~1,5 MB một trang.
