# Hợp đồng dây — Keno đời B (Go88, Hitclub; lối vào `vgkn_1003`, gid client 129873)

Ngày: 2026-12-14 · Trạng thái: **lead duyệt 16/12 (câu 1–8 đã trả lời, mục 12); ĐÃ LÀM 16/12 trên nhánh `game/keno2415` (chat #8
đợt 3), chờ lead gộp — mục 13 "Đã làm" (cả phần sửa theo soát của lead 16/12); công tắc 2415 ĐÓNG (V690) tới khi vá client K2 phát hành**. Bản nháp gốc: làn Laptop B (Pha 1, 14/12).

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Cấu hình và quy ước chung · 3 Bàn và nhịp ván · 4 REST · 5 Socket Keno ·
6 Chat trên socket mini · 7 Số dư · 8 Lỗi sẵn của client · 9 So với Sunwin · 10 Hitclub khác gì · 11 Việc phải làm ·
12 Câu hỏi cho lead cổng · 13 Đã làm

**Nguồn** (đọc ngày 2026-12-14):
- Go88: repo client, nhánh `portal/go88-m1`, HEAD `b29a73f31`;
- Hitclub: repo client, nhánh `portal/hitclub-m1`, HEAD `d92db989d`;
- backend `main` `04632246`.

Ký hiệu:
- **[ĐỌC]** — người lập mở đúng dòng đó ngày 2026-12-14. Dòng dẫn không gắn ký hiệu là [ĐỌC];
- **[ĐO]** — chạy lệnh hay tính bằng máy; lệnh hoặc kết quả ghi ngay đó;
- **[SUY]** — rút từ dòng đã đọc, chưa kiểm bằng client chạy thật;
- **[ĐỊNH NGHĨA]** — client không quy định; hợp đồng đề xuất, lead cổng duyệt.

Tài liệu liên quan:
- so luật hai cổng: [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §25;
- Keno của Sunwin (gid 415, socket cc30; bỏ ở gói 2D, tài liệu lưu trữ): hợp đồng [`../../lich-su/HOP-DONG-KENO.md`](../../lich-su/HOP-DONG-KENO.md), thiết kế
  [`../../lich-su/THIET-KE-KENO.md`](../../lich-su/THIET-KE-KENO.md);
- trong thư mục này: ba token sau đăng nhập ở `HOP-DONG-DANG-NHAP.md` §2.7; socket mini, phong bì và khung số dư 310 / 317 ở
  `HOP-DONG-TAI-XIU.md`; khuôn của hợp đồng này là `HOP-DONG-LO-DE.md`.

Viết tắt. Gốc `assets/scripts/`, trừ hai tệp ô bảng (gốc `assets/subgames/keno/scripts/`):

| Viết tắt | Tệp Go88 | Hitclub |
|---|---|---|
| KC | `T126/KenoController.ts` | cùng tệp, **lệch dòng** (mục 0) |
| TKU | `T126/TableKenoUI.ts` | cùng dòng |
| PDK | `T126/PopupDanhKeno.ts` | cùng dòng |
| PKQ · PKC | `T126/PopupKetQuaKeno.ts` · `T126/PopupKetQuaCuoc.ts` | cùng dòng |
| KCH · CKC | `T126/KenoChatHandler.ts` · `T126/ChatKenoController.ts` | cùng dòng |
| TCK · TCC | `T126/TableCellKetQuaKeno.ts` · `T126/TableCellKetQuaCuoc.ts` (gốc `subgames/keno/scripts/`) | cùng dòng |
| GHM | `T606/GameHTTPManager.ts` | cùng dòng |
| GCM | `T606/GameConfigManager.ts` | khác dòng, ghi riêng từng chỗ |
| CPM | `T641/CommonPrefabsManager.ts` | `T642/CommonPrefabsManager.ts`, khác dòng |
| GU · SU | `T024/GameUtils.ts` · `T639/StringUtil.ts` | `T024` khác dòng · `T640/StringUtil.ts` cùng dòng |

## 0. Phép đo hai cổng (chạy lại được)

Chạy ở thư mục chứa hai bản checkout client, đặt tên `go88/` và `hitclub/`:

```bash
D="assets/scripts/T126 assets/subgames/keno"
diff <(cd go88 && find $D -type f ! -name '*.meta' | sort) \
     <(cd hitclub && find $D -type f ! -name '*.meta' | sort) && echo "cùng danh sách tệp"
n=0; for f in $(cd go88 && find $D -type f ! -name '*.meta'); do n=$((n+1))
  cmp -s <(sed -E 's/T[0-9]{3}/T###/g' "go88/$f") <(sed -E 's/T[0-9]{3}/T###/g' "hitclub/$f") || echo "KHÁC $f"
done; echo "đã so $n tệp"
```

Kết quả ngày 2026-12-14 [ĐO]: cùng danh sách; **34 tệp** (22 `.ts`, 11 `.prefab`, `Keno/Keno.fire`); hai tệp KHÁC:
- **KC**, 4 dòng `diff`:
  - Go88 KC:149 `intervalAuthenticate = 0;` không có ở Hitclub;
  - Go88 KC:1003-1004 `onWSCardLogOut(e) { super.onWSCardLogOut(e);`, Hitclub KC:1002 `onWSCardLogOut(t) {` (không gọi `super`). Hàm này
    của KC không ai gọi: `MiniGameNode` gắn hàm của chính nó (`T589/MiniGameNode.ts:372`) [ĐO: grep] ⇒ khác ở mã chết.
- **`_frompack/PopupKetQuaCuoc.prefab`**, 7 dòng: độ mờ, cỡ một nút và một sprite — ngoài dây.

⇒ Dòng KC lệch: **dòng ≤ 148 giống nhau; Go88 150–1002 = Hitclub trừ 1; Go88 ≥ 1005 = Hitclub trừ 2.** Hợp đồng dẫn dòng Go88 và ghi
dòng Hitclub sau "H:" ở mọi chỗ lệch.

Ngoài hai thư mục, cùng phép thay `T###` [ĐO]:
- `resources/Help/PopupHelpKeno.prefab` giống từng byte; hai ảnh luật `Sprites/luatCHoiKeno.png`, `Sprites/luatCHoiKeno2.png` cùng
  sha256 ở hai client.
- GHM: khác hai dòng chú thích của bản vá cổng, cùng số dòng.
- GCM: khác dòng và khác **một giá trị mặc định** (`kenoSocket`, mục 2.1).
- Hằng số: `KENO = 129873` (Go88 `T642/MessageCardGameHandler.ts:105`, Hitclub `T643/…:105`), `"vgkn_1003"` (`T589/LobbyConstants.ts:27`
  cả hai).

## 1. Luật và quyết định

**Quyết định của chủ** (nguyên văn phiếu làn, chủ chốt 14/12):

> **A22 Keno — "RNG, 1 bàn trước"**: RNG mật mã như Keno 415; mở 1 bàn trước, nhịp như 415; bảng ~96 % (SO-LUAT §25), Hòa thì Rồng / Hổ /
> Trên / Dưới thua.

**Ảnh luật** (nút "Luật chơi" KC:819-822 / H:818-821 ⇒ `Help/PopupHelpKeno`, CPM:729-731, 794-796; Hitclub CPM:749-750, 814-815). Hai ảnh,
người lập đọc lại ngày 2026-12-14, khớp SO-LUAT §25:
- 20 bi rút ngẫu nhiên trong 80; tổng 210–1.410.
- Tài ≥ 811, Xỉu ≤ 810; Chẵn / Lẻ theo tổng; Tài Lẻ, Xỉu Lẻ, Tài Chẵn, Xỉu Chẵn.
- Rồng = chữ số hàng chục của tổng, Hổ = hàng đơn vị; lớn hơn thắng, bằng nhau là Hòa.
- Trên: hơn 10 bi trong 1–40; Hòa: 10 và 10; Dưới: hơn 10 bi trong 41–80.
- Kim 210–695, Mộc 696–763, Thủy 764–855, Hỏa 856–923, Thổ 924–1.410.
- Ảnh **không** in tỉ lệ, mức cược, nhịp ván.

Mã tô cửa thắng của client làm đúng như ảnh (TKU:523-637): Tài :525, Rồng / Hổ / Hòa trên `tổng % 100` :562-591, Trên / Dưới / Hòa :593-602,
ngũ hành :604-633.

**Bảng tỉ lệ** (A22 ⇒ bảng SO-LUAT §25). Tỉ lệ gồm vốn: trả = cược × tỉ lệ. Người lập đếm lại chính xác cả C(80, 20) =
3.535.316.142.212.174.320 cách rút theo (số bi trong 1–40, tổng) [ĐO: quy hoạch động, số nguyên Python] — khớp §25:

| `bet_type` (ô `odds`) | Cửa | P(thắng) | Tỉ lệ | RTP |
|---|---|---|---|---|
| `big` · `small` | Tài · Xỉu | 49,7802 % · 50,2198 % | 1.92 | 95,578 % · 96,422 % |
| `even` · `odd` | Chẵn · Lẻ | 50 % | 1.92 | 96,000 % |
| `big_odd` · `small_odd` | Tài Lẻ · Xỉu Lẻ | 25 % | 3.84 | 96,000 % |
| `big_even` · `small_even` | Tài Chẵn · Xỉu Chẵn | 24,7802 % · 25,2198 % | 3.87 · 3.80 | 95,899 % · 95,835 % |
| `dragon` · `tiger` | Rồng · Hổ | 45 % | 2.13 | 95,850 % |
| `dt_tie` | Hòa (Rồng Hổ) | 10 % | 9.60 | 96,000 % |
| `up` · `down` | Trên · Dưới | 39,8378 % | 2.41 | 96,009 % |
| `tie` | Hòa (Trên Dưới) | 20,3243 % | 4.72 | 95,931 % |
| `gold` · `wood` · `water` · `fire` · `earth` | Kim · Mộc · Thủy · Hỏa · Thổ | 10,2515 · 20,1528 · 38,8040 · 20,3392 · 10,4525 % | 9.36 · 4.76 · 2.47 · 4.72 · 9.18 | 95,954 · 95,927 · 95,846 · 96,001 · 95,954 % |

- Ra Hòa Rồng Hổ ⇒ `dragon`, `tiger` thua; ra Hòa Trên Dưới ⇒ `up`, `down` thua (A22). Tài / Xỉu không có Hòa (810 là Xỉu).
- Tên 19 `bet_type` là chuỗi cố định của client: PDK:78, 84, 90, 96, 102, 108, 114, 120, 126, 132, 138, 144, 150, 156, 162, 168, 174, 180, 186.
- Tiền trả theo xu luôn nguyên: cược là số nguyên K, tỉ lệ có 2 chữ số lẻ ⇒ trả (xu) = cược (K) × tỉ lệ × 100 × 10.

**Mức cược** (client): mỗi lệnh từ `tienMin = 1` tới `tienMax = 5e4` K (PDK:41, 43; prefab không đè [ĐO: grep `PopupDanhKeno.prefab`]), số
nguyên (`parseInt`, PDK:288). Một bàn cho cược nhiều lần, nhiều cửa, cả cửa đối nhau (client cộng dồn từng cửa, KC:452-453 / H:451-452).

**Kết quả**: RNG mật mã rút 20 bi lúc **khoá** cược, như Keno 415 (`../../lich-su/THIET-KE-KENO.md` §0 ý 2). Client Keno đời B không có MD5 ⇒ đòn bẩy
như 415: set kết quả cho ván chưa khoá, auto thua, rồi RNG — áp trong giao dịch khoá (`../../TINH-NANG-CHO-PHEP.md`).

## 2. Cấu hình và quy ước chung

### 2.1 Profile

| Khoá | Client dùng | Cổng gửi |
|---|---|---|
| `urlKeno` | gốc REST, nối thẳng tên đường **không "/" đầu** (KC:229-241 / H:228-240) | `https://<cổng>/<đường>/`, **có "/" cuối** [ĐỊNH NGHĨA] |
| `kenoSocket` | URL socket Keno, không token (KC:230, 343 / H:229, 342) | `wss://<cổng>/<đường>` — **luôn gửi** (dưới đây) |
| `broadCastKeno`, `broadCastKenoXuan`, `…Ha`, `…Thu`, `…Dong` | câu chúc chạy, mỗi dòng một câu (`split("\n")`) | **không gửi**: dùng 3 câu mặc định của client (lead cổng chốt 14/12) |
| `server_vg.keno.url` → `kenoURL` | nút "PlayWeb" (dưới đây) | **không gửi** |

Dòng GCM: `urlKeno`, `kenoSocket` đọc ở Go88 GCM:916, Hitclub GCM:927; câu chúc Go88 GCM:1068-1090, Hitclub GCM:1080-1102; `kenoURL`
Go88 GCM:827-828, Hitclub GCM:839-840.

- 🔴 **`kenoSocket` mặc định khác nhau**: Go88 `""` (GCM:240), Hitclub `"wss://wspub-keno.ggclick.net/"` (GCM:221) — socket của nhà cung cấp
  cũ. Thiếu khoá thì client Hitclub tự nối ra đó và gửi `member_id`; client Go88 gọi `new WebSocket("")` trong callback đăng nhập Keno,
  ném lỗi [SUY]. ⇒ profile luôn gửi `kenoSocket`; vá mặc định Hitclub về `""` (K3).
- Mặc định cũ trong KC:68-70 (`operator_id = 2e3`, `rootUrl` `keno.vngapi.info`, `socketUrl` `wspub-keno.ggclick.net`): `init()` luôn ghi
  đè hai URL trước lời gọi đầu (KC:229-230 / H:228-229) ⇒ chết; vá xoá cho sạch (K6).
- 🔴 **Câu chúc một dòng làm treo tab**: vòng chọn câu khác câu trước (KC:1051 / H:1049)
  `for (t = floor(random × length); t == luuPosCauChuc;)` không bao giờ thoát khi danh sách có ≤ 1 câu. Thiếu khoá thì an toàn [ĐỌC]:
  GCM chỉ chép khi khoá có mặt và khác `""` (Go88 GCM:1068, Hitclub GCM:1080); mặc định `listCauchuc` có 3 câu (KC:154 / H:153); vòng
  trên luôn dùng `listCauchuc`, danh sách theo mùa chỉ cho câu đầu (KC:1026-1036 / H:1024-1034), nên `listCauchucThu` một câu (KC:157 /
  H:156) không treo. ⇒ Profile **không gửi** khoá này (lead cổng chốt 14/12); server không bao giờ gửi ≤ 1 dòng. Một câu mặc định ghi
  "Tỉ lệ hoàn trả thắng cược lên đến 97.5%." — sai với bảng ~96 %; lead chọn giữ mặc định (câu hỏi 5).
- 🔴 **Nút "PlayWeb" lộ token**: `onPlayWebView` mở `kenoURL + "&token=" + token` (KC:918-922 / H:917-921) — token là accessToken
  (`HOP-DONG-DANG-NHAP.md` §2.7). Nút gắn trong `subgames/keno/Keno/Keno.fire:9982` (nút `PlayWeb`, cạnh `History`, `Xoso`, `Luat`,
  `Back`; đang bật [ĐO: tệp scene chỉ ghi `_active: false`, nút này không có]). Khác Lô Đề (`HOP-DONG-LO-DE.md` mục 2.1: không scene nào
  gắn). Không gửi `kenoURL` thì nút mở `&token=…` tương đối với trang ⇒ token vào **đường dẫn** của access log ta [SUY]. ⇒ vá client bỏ
  nút (K2).

### 2.2 Gọi REST (GHM, giống hệt hai cổng)

- Mọi đường đều **POST** thân JSON (`sendPostHttpRequest`, mặc định `h = true`) ⇒ gửi `X-TOKEN` = `session_id` của **đăng nhập** và
  `Content-Type: application/json` (GHM:233-238).
- Thành công = HTTP 200–399 **và** thân JSON truthy (GHM:184-192). HTTP ≥ 400 ⇒ chữ `msg`, không có thì `message` (GHM:193-211) ⇒
  `KC.onLoadErr` tắt màn tải và hiện chữ (KC:289-292 / H:288-291). Hết giờ 30 s ⇒ "Kết nối đến máy chủ thất bại!" (GHM:228-231).
- 🔴 `user/auth` thành công **phải có `data`**: callback dừng vòng thử lại trước rồi mới đọc `n.data.session_id` (KC:313-314 / H:312-313).
  HTTP 200 thiếu `data` ⇒ lỗi JS, màn tải không tắt, không thử lại.
- Quy ước của cổng [ĐỊNH NGHĨA]:
  - thành công: HTTP 200, `{status: 200, data, total?}`;
  - từ chối: HTTP 4xx, `{status: <mã HTTP>, message: "<chữ cho người chơi>"}`; server không rõ kết quả (DB lỗi): HTTP 503.
  - Không bao giờ trả HTTP 200 kèm `status: 400`: đường đó ở `bet` cũng chạy được (KC:449-467 / H:448-466) nhưng thừa một kiểu lỗi.

### 2.3 Xác thực

- `user/auth` gửi `{operator_id: 2000, token}` (KC:303-307 / H:302-306): `token` của `GamePlayManager` = accessToken = signature của login
  (§2.7). Token nằm trong **thân**, không trên URL.
- Mọi POST còn mang `X-TOKEN` = refresh token của login (§2.7).
- Đề xuất A [ĐỊNH NGHĨA, câu hỏi 2]:
  - mọi đường xác thực bằng `X-TOKEN` như REST đời B khác (`IIdentityService.AuthenticateSessionAsync`, §2.7);
  - `user/auth` kiểm thêm `token` là signature **của cùng login**; khác ⇒ 401;
  - `operator_id` khác 2000 ⇒ 400;
  - `session_id` trả về = mã login (chuỗi số), **không phải bí mật**; các đường sau phải gửi đúng mã login của `X-TOKEN`, khác ⇒ 401
    "Phiên đăng nhập hết hạn, vui lòng đăng nhập lại!".
- Client gọi lại `user/auth` mỗi lần vào màn, lấy lại focus, đăng nhập lại socket mini, hay socket Keno đóng (KC:270-274, 391-393, 895-900,
  910-916 / H:269-273, 390-392, 894-899, 909-915). Vòng thử lại 5 s chỉ dừng khi đăng nhập Keno thành công.

### 2.4 Tiền và giờ

- Tiền trên REST Keno là **K** (nghìn xu):
  - `amount` gửi lên là số nguyên K (PDK:288);
  - mọi số tiền server gửi xuống là K, client nhân 1.000 để hiện (TCC:34; PKC:91-92);
  - `balance` của `user/auth` là K nguyên: `floor(số dư xu / 1.000)`, như client tự tính từ 310 / 317 (KC:284 / H:283).
- Số K server gửi có thể lẻ tới 3 chữ số (vd lãi 0,92 K). Client hiện bằng `formatMoneyNumberWithColom(1e3 × K)`, hàm này làm tròn
  **xuống** (SU:81-90; Hitclub `T640/StringUtil.ts:81`) ⇒ có số hiện thiếu 1 xu (K1).
- Chuỗi giờ trên dây: `"YYYY-MM-DD HH:mm:ss"`, **giờ Việt Nam** [ĐỊNH NGHĨA]:
  - client tách bằng `" "`, `"-"`, `":"`, coi là giờ máy rồi trừ 7 h (TKU:358-365); nó chỉ dùng **hiệu** hai mốc nên múi giờ không đổi
    đồng hồ đếm. Bảng kết quả và lịch sử hiện nguyên chuỗi ⇒ dùng giờ Việt Nam;
  - `time_current` **làm tròn lên** tới giây [ĐỊNH NGHĨA]: client chỉ có thể tưởng còn ít giờ hơn server, không bao giờ nhiều hơn.
- Ngày gửi lên:
  - `date` của `result`: `"YYYY-M-DD"` (tháng không đệm số 0, PKQ:39) hoặc `"YYYY-MM-DD"` (bộ chọn ngày, `ChonNgayKetQuaBtnKeno.ts:26`
    dưới `subgames/keno/scripts/T126/`) ⇒ server nhận tháng và ngày 1–2 chữ số;
  - lịch sử theo ngày so bằng `created_date.indexOf("YYYY-MM-DD")` (KC:887-893 / H:886-892; PKC:46 đệm đủ) ⇒ `created_date` phải bắt đầu bằng
    `"YYYY-MM-DD"`.

## 3. Bàn và nhịp ván

### 3.1 Một bàn

- Client có **8 giao diện bàn cố định** (KC:178-182, 244-257 / H:177-181, 243-256) và 8 tab: Quick 1, Quick 2, Max 1, Max 2, Xuân, Hạ, Thu,
  Đông (`KenoTabType`, KC:25-34). Bàn **thứ i** của `tables[]` vào tab thứ i: ghép theo **vị trí**, không theo `id` (KC:319-339 / H:318-338).
- A22 ⇒ `tables = [{id: 1, name: "Quick Keno 1", …}]` [ĐỊNH NGHĨA]. Lý do:
  - popup kết quả ghép tên với `table_id` cố định: Quick 1 → 1, Quick 2 → 2, Max 1 → 20, Max 2 → 21, Xuân → 22, Hạ → 23, Thu → 24,
    Đông → 25 (PKQ:123-151; cũng KC:757-782 / H:756-781);
  - tiêu đề mặc định trong prefab là `"QUICK KENO 1"` [ĐO: grep `TableKenoContent.prefab`]; client cắt `"Keno "` / `"KENO "` khỏi tên ở
    popup cược (PDK:74), chat (KC:715 / H:714) và lịch sử (TCC:49) ⇒ còn "Quick 1".
- Bảy tab kia không có dữ liệu: `loadData` không chạy nên mọi đồng hồ của bàn bằng 0, `update` không gọi mạng; bấm vào bàn ⇒
  "Phiên mới chưa bắt đầu!" (TKU:366-449, 1080-1085) [ĐỌC; SUY tới khi kiểm trên client thật].
- Mở thêm bàn về sau: giữ đúng thứ tự tab trong `tables[]`. Bàn mùa nên tên đúng "Xuân", "Hạ", "Thu", "Đông": câu chúc riêng so tiêu đề viết
  hoa với `"XUÂN"`… (KC:1026-1035 / H:1024-1033) [SUY].

### 3.2 Ô thời gian client dùng

Đọc ở `loadData` (TKU:312-356) và `update` (TKU:366-449). Gọi `cooldown = endat − time_current` (giây):

| Ô | Client làm |
|---|---|
| `round.endat` | hết đếm ngược. `cooldown > table.time_bet`: bàn giữ kết quả cũ, chặn bấm. `≤ time_bet`: xoá bi cũ, hiện số ván mới, mở cược "Bắt đầu cá cược". `≤ time_stop_bet`: "Dừng cược", đóng popup cược "Đã hết thời gian đặt cược!" (TKU:388-397). `≤ 0`: "Chờ kết quả..." (TKU:422) |
| `table.next_time` | lúc có kết quả của ván đang xem. Chỉ khi socket Keno **chưa mở**: tới `next_time + 1,5 s` gọi `result/get`, tới thêm `time_create_game − 0,2 s` gọi `odds` (TKU:345-346, 429-448) |
| `table.time_display_ball` | client tự đặt 2 ⇒ 0,1 s mỗi bi (TKU:494) |
| `time_current` | mốc "bây giờ" của server (TKU:339) |

Các ô `startat`, `time_create_result`, `time_schedule`, `provider_id`, `type`, `status`, `created`, `round.name`, `external_id`,
`round.table_id`, `odds.id`, `odds.round_id`, `odds.created`, `odds.changed`: client chép vào lớp dữ liệu nhưng không đọc [ĐO: grep
`T126/`, `subgames/keno/`]. Server vẫn gửi đủ, giá trị đúng nghĩa.

### 3.3 Nhịp đề xuất (A22 "nhịp như 415") [ĐỊNH NGHĨA]

Keno 415: chu kỳ 73 s, cược 35 s (`../../lich-su/THIET-KE-KENO.md` §4.2). Đời B giữ hai số đó:

```
S      tạo ván N, đẩy created_game                      startat = S, endat = S+43
S+5    endat − time_bet: client xoá bi cũ, mở cược
S+40   endat − time_stop_bet: KHOÁ — rút 20 bi (set kết quả > auto thua > RNG) trong giao dịch khoá
S+43   endat = next_time: quyết toán (MỘT giao dịch); sau COMMIT đẩy game_result; client chờ 2 s, chạy bi 2 s
S+73   tạo ván N+1 (time_create_game = 30)
```

| `time_bet` | `time_stop_bet` | `time_create_game` | `time_display_ball` | `time_create_result` | `time_schedule` |
|---|---|---|---|---|---|
| 38 | 3 | 30 | 2 | 0 | 73 |

- Server nhận cược khi `S ≤ bây giờ < S+40`. Client mở nút từ S+5; cược tới sát giờ khoá có thể bị từ chối do trễ mạng ("Đã hết thời gian
  đặt cược!").
- Kết quả hiện từ S+47 tới S+78 (lúc ván N+1 bắt đầu đếm ngược).
- `odds` và `created_game` trả **ván mới nhất** của bàn: ván đang mở, hoặc ván đã xong cho tới khi ván sau được tạo.
- Huỷ-hoàn, khôi phục khi host chết: như 415 (`../../lich-su/THIET-KE-KENO.md` §4.7). Ván huỷ không có `game_result`; bàn đứng ở "Chờ kết quả..." tới
  ván sau.

### 3.4 🔴 Không lộ kết quả

Bi rút lúc S+40, chỉ lên dây sau COMMIT quyết toán (S+43). Trước đó:
- `odds`, `created_game`, `user/auth` không có ô bi nào;
- `result/get` của ván chưa công bố ⇒ `{status: 200, data: null}` (client bỏ qua, KC:923-950 / H:922-949);
- `result` chỉ liệt kê ván đã công bố;
- dòng lịch sử cược của ván chưa quyết toán: `status "1"`, `amount_win` 0.

Chốt kiểm có đột biến (CLAUDE.md §4): cho một trong các đường trên trả bi của ván đã khoá mà chưa công bố ⇒ test đỏ.

## 4. REST (gốc `urlKeno`)

### 4.1 Danh sách đường (KC:231-241 / H:230-240)

| Đường | Thân client gửi | Ai gọi | Cổng |
|---|---|---|---|
| `user/auth` | `{operator_id, token}` | KC:301-400 / H:300-399 | phục vụ (4.2) |
| `odds` | `{operator_id, table_id}` | KC:487-506 / H:486-505 | phục vụ (4.3) |
| `bet` | `{session_id, odds_id, round_id, amount, rate, bet_type, ip}` | KC:435-473 / H:434-472 | phục vụ (4.4) |
| `result/get` | `{operator_id, round_id}` | KC:508-522 / H:507-521 | phục vụ (4.5) |
| `result?offset=&limit=` | `{operator_id, q: {table_id}, date?}` | KC:523-562 / H:522-561 | phục vụ (4.5) |
| `bet/ofday?offset=&limit=` | `{session_id}` | KC:563-597 / H:562-596 | phục vụ (4.6) |
| `bet/detail/{id}?offset=&limit=&reverse=false` | `{session_id}` | KC:598-617 / H:597-616 | phục vụ (4.6) |
| `member/getBalance` | `{session_id}` | KC:401-416 / H:400-415, **không ai gọi** [ĐO: grep] | không phục vụ |
| `member/changeBalance` | `{session_id, tran_id, bet_id, ticket_id, amount, status, odds}` | KC:417-434 / H:416-433, **không ai gọi** | 🔴 không bao giờ phục vụ: client không được tự đổi số dư |
| `bet/getBetResult` | `{session_id, round_id}` | KC:474-486 / H:473-485, **không ai gọi** | không phục vụ |
| `history/bet` | `{session_id, currency, offset, limit, reverse}` | KC:618-636 / H:617-635, **không ai gọi** | không phục vụ |

Đường không phục vụ trả 404. Bảng "vé cược đang chờ" (`loadVeCuocTab`, KC:747-800 / H:746-799) chỉ nạp từ `history/bet` ⇒ không bao giờ
có dữ liệu.

### 4.2 `user/auth`

Trả lời [ĐỊNH NGHĨA]:

```json
{"status": 200, "data": {"session_id": "<mã login>", "currency": "XU", "balance": <K nguyên>, "member_id": <mã người chơi>,
  "tables": [{"id": 1, "name": "Quick Keno 1", "provider_id": 0, "type": "quick", "time_bet": 38, "time_stop_bet": 3,
              "time_create_result": 0, "time_display_ball": 2, "time_create_game": 30, "time_schedule": 73, "status": 1,
              "next_time": "<endat của ván mới nhất>", "created": "<giờ mở bàn>"}]}}
```

- `member_id`: client gọi `.toString()` (KC:354 / H:353) ⇒ số hay chuỗi đều được; gửi mã người chơi (số).
- `currency` chỉ `history/bet` đọc (đường chết).
- Công tắc game đóng ⇒ HTTP 503 "Keno đang bảo trì, vui lòng quay lại sau." Không trả `tables: []`: khi đó không lời gọi `odds` nào tắt màn
  tải mở ở KC:188 / H:187 ⇒ màn treo. Đánh đổi: client hiện lại chữ này mỗi 5 s tới khi rời màn [SUY].

### 4.3 `odds` (và `created_game`)

`table_id` lạ ⇒ 404. Trả lời (đọc ở KC:951-1002 / H:950-1001):

```json
{"status": 200, "data": {"time_current": "…",
  "table": {…như một phần tử tables[] ở 4.2…},
  "round": {"id": <mã ván>, "table_id": 1, "external_id": 0, "counter": <số ván của bàn>, "name": "<counter>",
            "startat": "…", "endat": "…"},
  "odds": {"id": <mã ván>, "round_id": <mã ván>, "big": 1.92, "small": 1.92, "even": 1.92, "odd": 1.92, "dragon": 2.13,
           "dt_tie": 9.6, "tiger": 2.13, "up": 2.41, "tie": 4.72, "down": 2.41, "big_odd": 3.84, "big_even": 3.87,
           "small_odd": 3.84, "small_even": 3.8, "gold": 9.36, "wood": 4.76, "water": 2.47, "fire": 4.72, "earth": 9.18,
           "created": "…", "changed": "…"}}}
```

- `round.id`: mã ván của server, ≤ 2^53 − 1. `round.counter`: số thứ tự ván của bàn, từ 1 [ĐỊNH NGHĨA]; client hiện "ID: counter" ở popup cược
  (PDK:74) và ở nhãn số ván của bàn (TKU:336, 380).
- 🔴 Client gửi lại `round.id` ở **cả** `odds_id` lẫn `round_id` của lệnh cược (PDK:270; KC:440-441 / H:439-440).

### 4.4 `bet`

Thân (KC:437-446 / H:436-445): `{session_id, odds_id: round.id, round_id: round.id, amount: <K nguyên>, rate: <tỉ lệ client đang hiện>,
bet_type, ip: "127.0.0.1"}`.

Server [ĐỊNH NGHĨA]:
- `round_id` là ván đang mở của bàn và `bây giờ < endat − time_stop_bet`; không ⇒ 409 "Đã hết thời gian đặt cược!" (chữ của client,
  TKU:397);
- `bet_type` thuộc 19 tên ở mục 1; không ⇒ 400;
- `amount` nguyên, 1–50.000 K; không ⇒ 400 (chữ như PDK:259, 262);
- `rate` × 100 làm tròn phải bằng tỉ lệ của cửa trong ván; khác ⇒ 409 "Tỉ lệ cược đã thay đổi, vui lòng thử lại!". Trả theo tỉ lệ của server;
- `odds_id`, `ip`: không đọc;
- không đủ tiền ⇒ 409 "Tiền trong ví của bạn không đủ!" (chữ của client, PDK:265).

Đường tiền: mỗi lệnh = một giao dịch sổ cái `Bet` (ví người chơi → ký quỹ ván). Client không gửi mã lệnh nào ⇒ khoá chống trùng do server
sinh cho từng yêu cầu HTTP [ĐỊNH NGHĨA]; người chơi gửi lại sau "Kết nối đến máy chủ thất bại!" là **một lệnh mới**. Trong một yêu cầu,
DB không trả lời thì server gửi lại **cùng khoá**; lần gửi lại sau một lần "không rõ" (có thể đã COMMIT) **không xét giờ đóng trước**, để
sổ cái quyết theo khoá: lệnh lần đầu đã nhận thì trả đúng lệnh đó (200), kể cả khi ván đã qua giờ đóng — không bao giờ 409 "hết giờ" cho
một lệnh có thể đã nhận (CLAUDE.md quy tắc 10; soát của lead 16/12). Hết lần thử mà vẫn không rõ ⇒ 503. Sau COMMIT: đẩy 310 / 317 (mục 7)
và chat 1212 (mục 6).

Thành công: `{status: 200, data: {id, round_id, bet_type, amount, rate}}`. Client chỉ cần `data` có mặt: hiện "Đặt cược thành công!", cộng
vào nhãn "đã cược" của cửa, đóng popup, gửi 1212 (KC:450-460 / H:449-459).

### 4.5 `result/get` và `result`

Một **dòng kết quả** [ĐỊNH NGHĨA trên ô client đọc]:

| Ô | Kiểu | Client đọc |
|---|---|---|
| `id`, `round_id` | mã ván | PKQ:86-89 (`sessionId`), TCK:36 |
| `table_id` | số | khung `game_result` (KC:376 / H:375) |
| `counter` | số | TCK:35 |
| `created_date` | `"YYYY-MM-DD HH:mm:ss"`, lúc công bố | TCK:37 |
| `total` | tổng 20 bi | TCK:38 |
| `no1` … `no20` | **số** (không phải chuỗi: TCK:60-66 so `>= 10` rồi thêm "0"), theo **thứ tự rút** | TCK:40-59; KC:923-950 / H:922-949 |
| `big_small`, `even_odd`, `up_down`, `dragon_tiger`, `five_elements`, `double_odds` | đúng tên `bet_type` thắng ở nhóm đó (`up_down` Hòa là `"tie"`, `dragon_tiger` Hòa là `"dt_tie"`) | thống kê TKU:773-1023; TCK:67-72 |

- `result/get` `{operator_id, round_id}` ⇒ `{status: 200, data: <dòng> | null}`.
- `result?offset=&limit=` `{operator_id, q: {table_id}, date?}` ⇒ `{status: 200, data: [<dòng>, …], total}`, **mới trước**:
  - không `date`: thống kê của bàn, client xin 20 dòng (KC:338 / H:337; TKU:512);
  - có `date`: popup kết quả theo ngày, 5 dòng mỗi trang (`numItemPerPage` 5 trong `PopupKetQuaKeno.prefab:3998`), `total` = số ván đã công
    bố của bàn trong ngày (giờ Việt Nam) để chia trang (PKQ:76-89);
  - bàn không có (Quick 2…): `data: []`, `total: 0`.

### 4.6 `bet/ofday` và `bet/detail/{id}`

Popup "Kết quả cược" (PKC) xin `bet/ofday?offset=0&limit=20` (PKC:65, 130), tìm ngày đã chọn trong đó, rồi xin chi tiết của ngày ấy
(KC:563-617 / H:562-616).

`bet/ofday` ⇒ `{status: 200, data: [<ngày>, …]}`, **mới trước**, chỉ những ngày người chơi có cược [ĐỊNH NGHĨA]:

| Ô | Nghĩa |
|---|---|
| `id` | `YYYYMMDD` (số) của ngày Việt Nam — dùng làm `{id}` của `bet/detail`. Không cần bảng mới |
| `created_date` | `"YYYY-MM-DD HH:mm:ss"`, lệnh đầu của ngày |
| `updated_date` | lệnh cuối của ngày |
| `member_id`, `agent_id` | mã người chơi, 0 (client chép, không hiện) |
| `amount` | tổng cược của ngày, K (PKC:91) |
| `amount_total` | tổng `amount_win` của các lệnh đã quyết toán trong ngày, K; dương hiện xanh có "+", âm hiện đỏ (PKC:92-101) |

`bet/detail/{id}?offset=&limit=5&reverse=false` ⇒ `{status: 200, data: [<lệnh>, …], total}`, lệnh của người chơi trong ngày `{id}`, **cũ
trước** khi `reverse=false` [ĐỊNH NGHĨA]; `{id}` không phải ngày của người này ⇒ `data: []`:

| Ô | Nghĩa | Client |
|---|---|---|
| `id` | mã lệnh, hiện "Ref NO.<id>" | TCC:34 |
| `created_date` | `"YYYY-MM-DD HH:mm:ss"`; client đảo thành `DD-MM-YYYY` (GU:906-914; Hitclub GU:844) | TCC:34 |
| `rate` | tỉ lệ đã nhận | TCC:34 |
| `amount` | tiền cược, K | TCC:34 |
| `amount_win` | **lãi / lỗ ròng**, K: thắng `cược × (tỉ lệ − 1)`, thua `−cược`, chờ 0 [ĐỊNH NGHĨA, câu hỏi 7] | TCC:34-48 |
| `status` | **chuỗi** `"1"` chờ · `"2"` thắng · `"3"` thua · `"4"` hoàn tiền (so `===`, TCC:35-45). `"4"` là lệnh của ván huỷ, `amount_win` 0; chỉ client từ gói Y hiểu | TCC:34-48 |
| `round_id2` | `counter` của ván, hiện "Số rút ra …" | TCC:49 |
| `bet_type`, `table_name` | tên cửa; tên bàn (`"Quick Keno 1"`) | TCC:49-82 |

## 5. Socket Keno (`kenoSocket`)

- WebSocket văn bản, JSON; URL không mang token. Client **không bao giờ đóng** socket: rời màn chỉ gỡ handler (KC:1010-1017 / H:1008-1015) và
  gửi `disconnect`. Vào lại mà socket còn mở thì dùng tiếp (KC:342-361 / H:341-360).
- Client gửi:
  - `{"connect": "<member_id>"}` lúc mở (KC:351-355 / H:350-354) và mỗi lần đăng nhập Keno lại khi socket còn mở (KC:356-361 / H:355-360);
  - `{"disconnect": "<member_id>"}` khi rời màn (KC:1083-1085 / H:1081-1083).
- Server gửi (KC:363-389 / H:362-388):
  - `{"created_game": <data của odds, mục 4.3>}` khi tạo ván; client tìm bàn theo `created_game.table.id`;
  - `{"game_result": <dòng kết quả, mục 4.5>}` sau COMMIT quyết toán; client tìm bàn theo `game_result.table_id`, chờ 2 s rồi chạy bi.
- [ĐỊNH NGHĨA]:
  - socket là **kênh phát chung**: mọi người nhận cùng khung, không khung nào mang dữ liệu riêng của người chơi ⇒ không cần xác thực,
    `member_id` của `connect` không được tin;
  - nhận `disconnect` ⇒ server đóng socket (không thì mỗi lần vào màn để lại một socket mở);
  - giữ sống bằng khung **ping của giao thức WebSocket** mỗi 20 s (`RealtimeEndpoints.KeepAlive`, như mọi socket của host; nháp ghi
    15 s) — trình duyệt tự trả pong. Không gửi khung chữ giữ sống: client
    `JSON.parse` mọi khung (KC:365 / H:364);
  - socket đóng ⇒ client đăng nhập Keno lại mỗi 5 s (KC:391-393 / H:390-392), mở socket mới.

## 6. Chat trên socket mini (`kenoChatPlugin`)

Phong bì `["6","MiniGame","kenoChatPlugin",{cmd,…}]` (KCH:19-49; `HOP-DONG-TAI-XIU.md` mục 1), như Lô Đề (`HOP-DONG-LO-DE.md` mục 9).

| Lệnh | Client gửi | Client nhận |
|---|---|---|
| 1205 | đăng ký, lúc vào màn và khi đăng nhập mini lại (KCH:19-24; KC:269, 916 / H:268, 915) | `{bH: [{fu, mgs, iB}]}`, lịch sử ≤ 14 dòng (KC:698-701 / H:697-700; CKC:82-109) |
| 1206 | huỷ đăng ký khi rời màn (KCH:31-35; KC:1081 / H:1079) | đánh dấu đã huỷ (KC:705-706 / H:704-705) |
| 1211 | chat `{mgs}` (KCH:36-42; CKC:53-62) | **bỏ qua** (KC:696-697 / H:695-696) ⇒ K5 |
| 1212 | vé vừa đặt `{mgs: {money, dai, type}}` (KCH:43-49; KC:455-460 / H:454-459) | `{mgs: {money, dai, type}, fu}` hiện ở bảng "Tổng" (KC:702-704, 710-732 / H:701-703, 709-731) |

- `bH[].iB` 0 ⇒ dòng chat `fu: mgs`; khác 0 ⇒ `mgs` là **chuỗi JSON** của một vé (CKC:98-106). Khoá là `bH` (Lô Đề: `cH`).
- 1212 [ĐỊNH NGHĨA]: server **không** phát lại 1212 do client gửi (số tiền trong đó do client tự viết). Server tự phát 1212 sau COMMIT của mỗi
  lệnh cược: `money` = chuỗi xu định dạng "10,000" (client bỏ dấu phẩy rồi định dạng lại, KC:713 / H:712), `dai` = `"(Quick Keno 1)"`,
  `type` = tên cửa như `getTypeName` (KC:823-886 / H:822-885), `fu` = tên hiển thị.
- Định tuyến plugin này là việc của socket mini đời B (làn Phương ngữ, `SocketDialects.cs`).

### 6.1 Khách ảo (28/12)

Trước đó Keno là bàn đông người duy nhất còn trống: ngăn "CƯỢC MỚI" và "CHAT" chỉ có chính người chơi. Khuôn: Number Game 609
(`HOP-DONG-NUMBER-GAME.md` §6.1). Công tắc `Keno:TwentyOfEighty:Bots:Enabled`, viết thẳng trong `deploy/compose.portal.yml`
(`DeployConsistencyTests` ghim dòng đó); chỉ gamehost đọc. Dòng cài đặt bot của 2415 là V1126: 40 khách, mỗi người 10 phút, ngày dùng
chung, `bet_percent` 25 (khoảng mười vé một ván lúc đông), 0,0032 kho tên. Chat: V1126 cho 240 dòng một giờ và im khi không ai xem;
V1128 (chủ dự án 29/12: mở ra không thấy chat) cho nói liên tục, 600 dòng một giờ lúc đông, như các bàn đời B khác.

- **Vé của khách chỉ được KỂ** (khung 1212, `KenoTwentyOfEightyChat.TellGuest`): không cược, không dòng ván, không ký quỹ, không bút toán.
  Nhà cái trả từ vốn nhà nên tiền người chơi không phụ thuộc tiền ai khác. Lịch sử 1205 chỉ có vé của người thật.
- Vé rơi rải từ S+6 (client mở cửa cược ở S+5) tới S+37 (khoá ở S+40), nhiều nhất 14 một ván: bảng của client giữ 14 dòng (KC:726).
  Một phần tư số người đặt thêm một cửa ở nhóm khác; không ai đặt Tài lẫn Xỉu.
- **Vé chỉ vẽ khi có người xem** (`KenoTwentyOfEightyChat.Listening`): nó không được giữ ở đâu. **Chat thì nói cả khi không ai xem**
  (`talk_unwatched`): phòng giữ 50 dòng gần nhất, khung 1205 gửi 14 dòng khi mở màn, nên người mới vào thấy phòng đang trò chuyện.
- **Câu chat** (`KenoTwentyOfEightyGuestLines`, `…GuestTalk`): gọi cửa mình vừa đặt, đọc tổng vừa ra, báo ăn hay trượt đúng như ván trả, thấy
  tài / xỉu / chẵn / lẻ bệt từ ba ván; mỗi người một kiểu gõ (`ChatHand`). Không câu nào lặp trong 10 phút, tối đa 40 ký tự (ô nhập của client).
- 🔴 Bi nằm trong dòng ván từ lúc khoá, ba giây trước khi công bố (§3.4): khách chỉ đọc bi của ván đã TRẢ, và chỉ nói sau đó 5 giây, khi bi đã
  rơi trên màn. Chốt kiểm: hai host cùng hạt giống, khác bi, nói y hệt nhau tới lúc ván trả (`KenoTwentyOfEightyGuestsTests`).

## 7. Số dư

- Nhãn số dư lấy `GamePlayManager.gold` (KC:187, 283 / H:186, 282). Biến `balance` (K) chỉ để client tự chặn cược quá ví (PDK:264-268): nạp
  từ `user/auth`, rồi từ mỗi khung 310 / 317 trên **socket card** (KC:278-288 / H:277-287; `HOP-DONG-TAI-XIU.md` mục 5).
- Server đẩy 310 sau COMMIT của mỗi lệnh cược và của quyết toán: outbox sổ cái (`LedgerBalancePublisher`), như mọi giao dịch có người chơi.
- Nháp đề xuất đẩy số dư sau quyết toán **trễ 4 s** sau `game_result` (client chờ 2 s rồi chạy bi 2 s, xong mới gọi `refreshMoneyUI`,
  TKU:518; đẩy sớm thì nhãn số dư báo thắng thua trước khi bi rơi). **Lead 16/12 (câu 8): không trễ** ở bước này; việc sau, nếu chủ muốn.

## 8. Lỗi sẵn của client

| # | Lỗi | Nguồn | Đề xuất |
|---|---|---|---|
| K1 | Tiền K có số lẻ hiện thiếu 1 xu: `formatMoneyNumberWithColom(1e3 × K)` làm tròn xuống. Trên bảng tỉ lệ mục 1, cược 1–50.000 K, tiền trả và lãi: **9.170 / 1.200.000** số hiện sai (vd 67 K × 1.92 = 128.640 xu, hiện 128.639) [ĐO: Node] | TCC:34; PKC:91-92; SU:81-90 | vá `Math.round(1e3 × …)` |
| K2 | Nút "PlayWeb" mở `kenoURL&token=<accessToken>` ra tab mới | KC:918-922 / H:917-921; `Keno.fire:9982` | vá bỏ nút (cơ chế của nhà vận hành cũ, CLAUDE.md §7). 🔴 **Vá bảo mật**: ghi rõ như vậy trong `VA-CLIENT.md`, đi đầu gói (lead cổng chốt 14/12) |
| K3 | Hitclub mặc định `kenoSocket` là socket nhà cung cấp cũ | Hitclub GCM:221 | cả hai (lead cổng chốt 14/12): profile **luôn** gửi khoá (việc server, phần dây của plan); vá mặc định ở nguồn về rỗng — **đã làm**: vá C-2 của Hitclub (`112ad8a0e`, bản build `7c84fc633`) |
| K4 | Câu chúc ≤ 1 dòng ⇒ vòng lặp vô hạn, treo tab | KC:1051 / H:1049 | profile không gửi khoá (mục 2.1, lead cổng chốt 14/12); vá client chịu 0 / 1 câu |
| K5 | Chat không bao giờ hiện lúc đang xem: 1211 nhận bị bỏ qua, chat của chính mình cũng không tự hiện; chỉ thấy lịch sử khi vào lại màn | KC:696-697 / H:695-696; CKC:53-62 | vá: xử 1211 như Lô Đề xử 1111 (`T590/LodeController.ts:1246-1256`) |
| K6 | URL nhà cung cấp cũ trong mặc định KC (mã chết) | KC:69-70 | vá xoá |
| K7 | Lệnh hoàn tiền không có trạng thái: chỉ `"1"`, `"2"`, `"3"` | TCC:34-48 | chủ duyệt 26/12: client nhận thêm `"4"` "HOÀN TIỀN", hiện `amount`; vá ở gói Y. Server gửi `"4"`, `amount_win` 0 (đổi cùng lượt phát hành gói Y) |
| K8 | Nhãn "đã cược" của từng cửa chỉ ở máy: mất khi lấy lại focus hay đăng nhập lại (`reset`, TKU:289-311); không đường nào trả cược của ván đang mở | KC:895-916 / H:894-915 | ghi nhận; người chơi xem ở "Kết quả cược" (trạng thái "ĐANG CHỜ") |
| K9 | "Kết quả cược" chỉ tìm ngày trong 20 ngày có cược gần nhất (`offset=0&limit=20` cố định) | PKC:65, 130 | ghi nhận, không vá |

K1–K6 là kỹ thuật (người chơi không thấy khác, trừ K2 mất một nút trỏ về web của chủ cũ) ⇒ `VA-CLIENT.md` mỗi
cổng. **Đã phát hành 26/12 trong gói X.**

## 9. So với Sunwin ([`../../lich-su/HOP-DONG-KENO.md`](../../lich-su/HOP-DONG-KENO.md), gid 415)

| Điều | Go88 / Hitclub 129873 | Sunwin 415 |
|---|---|---|
| Luật | 20 bi trong 80, 19 cửa theo tổng, không vé | 10 bi trong 40, 20 cửa phụ, vé 2–8 số, hũ JP6 / JP8 |
| Bàn | tới 8 bàn (mở 1, A22) | một bàn chung 7 ghế |
| Đường dây | REST riêng + socket Keno riêng (vai nhà cung cấp) | socket cc30, khung `pse` / `pfe`… |
| Xác thực | `user/auth` (signature) + `X-TOKEN` | phiên socket cc30 |
| Tiền trên dây | K, số thực | xu |
| Nhịp | ô `time_bet` / `endat` / `next_time` của từng ván (mục 3.3) | 5 pha, khung đổi pha |
| Kết quả | RNG lúc khoá; set kết quả, auto thua | như nhau |
| Chat | socket mini, `kenoChatPlugin` | chat cc30 |

Giống, dẫn về chứ không chép: RNG lúc khoá và thứ tự đòn bẩy (`../../lich-su/THIET-KE-KENO.md` §0 ý 2), đường tiền cược → ký quỹ → quyết toán / huỷ-hoàn
một giao dịch (§4.4), khôi phục (§4.7).

## 10. Hitclub khác gì

Không khác trên dây [ĐO, mục 0]. Khác:
- số dòng KC (mục 0) và GCM (mục 2.1); CPM ở `T642`, `GameUtils.ts` khác dòng (GU:844 thay 906);
- 🔴 mặc định `kenoSocket` (K3);
- `onWSCardLogOut` của KC không gọi `super` — mã chết;
- giao diện `PopupKetQuaCuoc.prefab`.

## 11. Việc phải làm

Server (sau khi lead duyệt hợp đồng; plan riêng, lead duyệt trước khi viết mã):
1. **Mã chuẩn và bản**: đề xuất 2415 (câu hỏi 1). Đây là bản thứ hai của họ `Keno` ⇒ tách ngay trong cùng đợt (CLAUDE.md §2): bản này `TwentyOfEighty`,
   bản 415 `TenOfForty`, mỗi bản một thư mục con; tầng họ bỏ gid ghi cứng. **Lead 16/12 (Q-A) đổi**: 2415 tự đủ trong thư mục con
   `TwentyOfEighty`, bảng riêng `game.keno_twenty_of_eighty_*`, không dùng gì của 415 (luật, bảng ván, ký quỹ khác hẳn) ⇒ 415 (mã chỉ Sunwin)
   để nguyên, KHÔNG đổi tên `TenOfForty`.
2. **Luật thuần** của bản mới: rút 20 trong 80 bằng RNG tiêm vào, xếp loại tổng, bảng tỉ lệ là dữ liệu; test ghim P(thắng) mục 1 tới phân số.
3. **Lược đồ và đường tiền**: ván, cược, ký quỹ, quyết toán, huỷ-hoàn theo khuôn 415; dùng lại bảng họ hay thêm bảng — quyết trong plan.
4. REST mục 4, socket mục 5, nhịp mục 3; access log không cần bỏ chuỗi truy vấn (không token nào trên URL).
5. Đòn bẩy: set kết quả, auto thua, trang admin (khuôn `Keno.tsx`).
6. Chat mục 6 (qua lead, làn Phương ngữ); số dư mục 7.
7. Profile: `urlKeno`, `kenoSocket` (luôn có); không gửi `server_vg.keno`, `broadCastKeno*`. Bài kiểm phía profile (lead cổng chốt 14/12):
   có khoá `broadCastKeno` thì phải ≥ 2 dòng không rỗng (đột biến gửi 1 dòng ⇒ đỏ); profile hiện tại không có khoá đó; profile luôn có
   `kenoSocket`.
8. Chốt kiểm: không lộ (mục 3.4, đột biến); đường tiền trên PostgreSQL thật (đua cược sát giờ khoá, chết giữa khoá và quyết toán); `status`
   là chuỗi, `no1..no20` là số (đột biến đổi kiểu ⇒ đỏ).

Client (`VA-CLIENT.md` mỗi cổng): K1–K6, đã phát hành 26/12 (gói X).

Kiểm đầu–cuối trên client thật (CLAUDE.md §4), cả Go88 lẫn Hitclub: mỗi đường REST mục 4.1 được phục vụ, `created_game`, `game_result`,
`connect` / `disconnect`, chat 1205 / 1206 / 1211 / 1212, bảy tab trống không lỗi.

## 12. Câu hỏi cho lead cổng

**Lead trả lời 16/12** (khi duyệt plan của chat #8 đợt 3): mỗi câu có dòng "→" ngay dưới.

1. **Mã chuẩn**: 2415 (2000 + 415, `docs/cong/README.md` §5), lead xin lead chung. **Tên bản: lead cổng chốt 14/12** — `TwentyOfEighty`
   (bản này) và `TenOfForty` (Sunwin 415, rút 10 bi trong 40): máy rút là gốc của dải điểm, ngưỡng và bảng cửa. Tách cùng đợt (mục 11.1),
   ghi cả hai tên vào `docs/THUAT-NGU.md` cùng commit mã.
   → Lead cấp **2415** 16/12. `TwentyOfEighty` giữ; 415 không đổi tên (mục 11.1).
2. **Xác thực**: A (mục 2.3: `X-TOKEN` như mọi REST đời B; `session_id` = mã login, không bí mật) hay B (`session_id` là token riêng do
   `user/auth` cấp, lưu phía server, có hạn)? Đề xuất A: không thêm loại bí mật, dùng lại đường xác thực đã kiểm.
   → **A**.
3. **Trần cược**: chỉ trần mỗi lệnh 1–50.000 K như client, hay thêm trần mỗi người mỗi cửa mỗi ván như 415 (`mxa`)? Đề xuất: chỉ trần mỗi lệnh
   ở bước đầu (sandbox, một bàn).
   → **Chỉ trần mỗi lệnh** 1–50.000 K, nguyên K.
4. **Nhịp** mục 3.3 (73 s, cược 35 s, khoá trước giờ hết 3 s, kết quả hiện ~31 s) đúng ý "nhịp như 415"?
   → **Đúng 73 s** như mục 3.3 (khoá S+40, quyết toán S+43, ván sau S+73).
5. **Câu chúc** mặc định có "Tỉ lệ hoàn trả thắng cược lên đến 97.5%." (KC:154 / H:153), sai với bảng ~96 %. **Lead cổng chốt 14/12**:
   không gửi `broadCastKeno`, dùng 3 câu mặc định (mục 2.1).
   → Đã chốt 14/12; làm đúng như vậy.
6. **Lệnh hoàn tiền** (K7): như Lô Đề câu 6 — vá thêm nhãn "Hoàn tiền" (người chơi thấy ⇒ chủ duyệt) hay để trạng thái lạ?
   → **Tạm** (lead 16/12): dòng của ván huỷ-hoàn mang `status "3"`, `amount_win` 0 (client hiện "THUA" với số 0). Nhãn "Hoàn tiền" riêng
   là thay đổi người chơi thấy ⇒ chờ chủ.
   → **Chủ duyệt** (26/12): client nhận thêm `"4"` = "HOÀN TIỀN" (gói Y); server gửi `"4"` từ lượt deploy ngay sau khi client đó phát hành.
7. **`amount_win` là lãi / lỗ ròng** (thua hiện số âm màu đỏ) và `amount_total` của ngày là tổng ròng (mục 4.6)? Client tô "+" xanh / đỏ theo
   dấu nên ròng là cách đọc tự nhiên; phương án khác: `amount_win` = tiền trả về gồm vốn (thua hiện "0").
   → **Ròng**, cả dòng cược lẫn tổng ngày.
8. **Đẩy số dư sau quyết toán trễ 4 s** (mục 7) để không lộ thắng thua trước khi bi rơi?
   → **Không trễ** ở bước này (mục 7); việc sau, nếu chủ muốn.

## 13. Đã làm

16/12, chat #8 đợt 3, nhánh `game/keno2415` (worktree riêng), chờ lead gộp. Công tắc 2415 **ĐÓNG** (V690): lead mở sau deploy. Mỗi bước
một commit; nhật ký: `docs/NHAT-KY.md` mục 2026-12-16 "Keno 2415".

- **K1 luật thuần** `backend/src/Games.Keno/TwentyOfEighty/`: rút 20 trong 80 bằng nguồn ngẫu nhiên tiêm vào, 19 cửa, bảng tỉ lệ mục 1 là
  dữ liệu, quyết toán từng cược (nguyên K, 1–50.000 K); test ghim P(thắng) từng cửa tới phân số (`TwentyOfEightyOddsTests`).
- **K2 lược đồ** V690 (mốc EF `20261220080000`): `game.keno_twenty_of_eighty_round`, `_round_player`, `_bet`, `_result_override`; loại tài
  khoản ký quỹ **76**, loại tham chiếu **38** (riêng, không dùng 64 / 21 của 415); dòng `game.lease` và công tắc 2415 đóng; trigger chỉ
  khẳng định chuyển trạng thái (`UPDATE … WHERE status = <cũ>`, CLAUDE.md quy tắc 18).
- **K3 đường tiền** (`Platform.Infrastructure/Games/Keno/TwentyOfEighty/`): cược → ký quỹ của ván (một giao dịch, khoá chống trùng);
  khoá ván rút bi theo thứ tự đòn bẩy **set kết quả > auto thua > RNG**; quyết toán cả ván MỘT giao dịch; huỷ-hoàn; khôi phục khi host
  chết như 415.
- **K4, K5 dây** (`Platform.GameHost/Games/Keno/TwentyOfEighty/`): REST mục 4 dưới `urlKeno` = `/keno/` (`user/auth`, `odds`, `bet`,
  `result/get`, `result`, `bet/ofday`, `bet/detail/{id}`; đường khác 404), `X-TOKEN` (câu 2); phiên hết ⇒ 401 với câu
  `IdentityMessages.SessionEnded`. Socket mục 5 ở `kenoSocket` = `/ws/keno` (`created_game`, `game_result` sau COMMIT; `disconnect` ⇒
  đóng). Profile đời B luôn gửi hai khoá (K3 của mục 8); Caddy của cổng chuyển `/keno/*` và `/ws/keno` tới host game. Gid client 129873 ↔
  mã chuẩn 2415 (`WireDialect`).
- **K6 chat** `kenoChatPlugin` trên socket mini đời B (mục 6): 1205 trả lịch sử `bH`, 1206 trả lời, 1211 phát cho mọi người đăng ký,
  1212 server tự phát sau COMMIT mỗi lệnh cược (1212 của client không phát lại). Luật phòng: số dư ≥ 20.000 xu, câu ≤ 40 ký tự; bị từ
  chối ⇒ khung lỗi cmd 1 (popup) — có hiện trên màn Keno hay không: **chưa đo** trên client thật.
- **K7 đối soát**: sáu phép kiểm `KenoTwentyOfEighty*` (ký quỹ ván đã xong rỗng, ký quỹ ván đang mở giữ đúng cược, vị thế = cược, mỗi
  người được trả đúng phần, lịch ván, **quyết toán lại theo bi** của mọi ván trong cửa sổ).
- **K7 admin**: V691 (mốc EF `20261220080100`) hàm bảng `game.keno_twenty_of_eighty_admin_table` (SECURITY DEFINER, chủ
  `admin_board_reader`); đường `/api/admin/games/2415/keno80-table|keno80-preview|keno80-best|keno80-result`; trang "Chỉnh cầu → Keno 2415"
  (bảng ván, chọn 20 bi, xem trước lãi nhà, "Nhà lời nhất", lịch sử); dòng "Keno 2415 (Hitclub/Go88)" ở trang Auto thua. Set kết quả bị
  từ chối khi đăng ký đang mở (cổng phòng thí nghiệm), ghi nhật ký admin cả lúc từ chối.
- **Đột biến** (mỗi cái đỏ rồi khôi phục): gửi lại cùng khoá khác nội dung, mốc ngày UTC thay giờ Việt Nam, lộ bi trước công bố, bi là
  chuỗi, `status` là số, phát lại 1212 của client, thứ tự đòn bẩy, tỉ lệ, đối soát tiền trả, cổng phòng thí nghiệm của set kết quả, cắt
  tiền xem trước theo trần lệnh, mã game của đường admin.
- **Sửa theo soát đối kháng của lead** (16/12, không điểm CHẶN):
  - *Nên sửa* (quy tắc 10): lần gửi lại sau "không rõ" đi qua `PlaceBetAgainAsync`, không xét giờ đóng ngoài giao dịch; sổ cái nhận khoá
    trước mọi thứ nên lần gửi lại chờ lần đầu rồi trả lệnh nó đã nhận (mục 4.4). Bài: chèn lỗi lúc `COMMIT` giữ lần đầu tới khi đồng hồ
    DB qua `closes_at`; bài host: câu trả lời lần đầu mất sau khi ván đóng ⇒ vẫn 200. Đột biến: xét giờ cả lần gửi lại; tuyến gửi lại
    bằng `PlaceBetAsync`.
  - *Nhỏ*: đòn bẩy bị DB từ chối (mất quyền) ⇒ một dòng Warning kèm SQLSTATE, có hãm (dòng đầu ngay, sau đó tối đa một dòng mỗi phút kèm
    số dòng bị giữ — `LeverLines`); dòng log "đòn bẩy đã chọn" không còn ghi bi (bi chưa công bố lúc khoá ván); V690 bỏ cột `reason`,
    ràng buộc của nó và quyền `UPDATE` trên nó cho `platform_app` (host game không bao giờ huỷ set kết quả; V690 chưa chạy ở đâu nên sửa
    thẳng). Đột biến: bỏ dòng log; bỏ hãm.

**Cách chủ test** (sau khi lead gộp, deploy và mở công tắc 2415 — lead chỉ mở khi vá client K2 đã phát hành):
1. Vào Keno (`vgkn_1003`) ở Hitclub hoặc Go88: thấy bàn "Quick Keno 1" đếm ngược; cược vài cửa, số dư giảm ngay.
2. Hết ván: bi rơi, số dư cộng nếu thắng; "Kết quả cược" có dòng của ván (thắng / thua, tiền ròng).
3. Admin "Chỉnh cầu → Keno 2415": chọn 20 bi, "Đặt bộ 20 bi" trước giờ khoá ⇒ ván đó ra đúng 20 bi; "Nhà lời nhất" gợi ý bộ bi.
4. Trang Auto thua: dòng "Keno 2415 (Hitclub/Go88)" 100% ⇒ ván có cược ra bộ bi nhà lời nhất trong 2.000 bộ rút thử (cược một cửa thì cửa đó thua).
5. Chat trong màn Keno: gõ một câu (cần ≥ 20.000 xu); hiện ngay **chỉ sau khi client vá K5** — trước đó chỉ thấy khi vào lại màn.

**Chưa làm**:
- Công tắc 2415: lead **giữ ĐÓNG** tới khi vá client K2 (🔴 bảo mật) được phát hành, dù backend đã deploy.
- Nén ván P7b của 2415 và cộng 2415 vào báo cáo `report.round_positions` / `report.player_lifetime` (cột lãi lỗ của trang admin chưa có
  Keno 2415) — đi cùng đợt nén P7b.
- Vá client K1, K2 (🔴 bảo mật), K4, K5, K6: đã phát hành 26/12 trong gói X (`VA-CLIENT.md` hai cổng). K3 đã
  làm (vá C-2 của Hitclub).
- E2E trên client thật hai cổng: **chưa chạy** (đã có bài đi thật qua host trong tiến trình: REST + socket + chat, trên PostgreSQL thật).
- Câu 6 (nhãn "Hoàn tiền"): chờ chủ. Đẩy số dư trễ (câu 8): việc sau nếu chủ muốn.
