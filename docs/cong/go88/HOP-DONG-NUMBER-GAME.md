# Hợp đồng dây — Number Game 609 (Go88, Hitclub; lối vào `vgnb_1002`, gid client 129874)

Ngày: 2026-12-27 · Trạng thái: **bản đầu, chat 21 đợt 4 viết; mục 12 là câu hỏi cho lead, làn làm tiếp trong lúc chờ**.

Mục lục: 0 Phép đo hai cổng · 1 Luật và bảng tỉ lệ · 2 Cấu hình và quy ước chung · 3 Bàn, ván và phân đoạn · 4 REST ·
5 Socket Number Game · 6 Chat trên socket mini · 7 Số dư · 8 Lỗi sẵn của client · 9 So với Keno 2415 · 10 Hitclub khác gì ·
11 Việc phải làm · 12 Câu hỏi cho lead

**Nguồn** (đọc ngày 2026-12-27): client Go88 `C:\Hitclubgo88\Client\go88-m1`, Hitclub `C:\Hitclubgo88\Client\hitclub`; backend `main` `1f74e7e85`.

Ký hiệu: **[ĐỌC]** mở đúng dòng đó ngày 2026-12-27 (dòng dẫn không gắn ký hiệu là [ĐỌC]) · **[ĐO]** chạy lệnh hay tính bằng máy ·
**[SUY]** rút từ dòng đã đọc, chưa kiểm bằng client chạy thật · **[ĐỊNH NGHĨA]** client không quy định, hợp đồng đề xuất.

Tài liệu liên quan: khuôn của hợp đồng này là [`HOP-DONG-KENO.md`](HOP-DONG-KENO.md) (Keno 2415 cũng có REST + socket riêng của
nhà cung cấp); ba token sau đăng nhập ở [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) §2.7; socket mini, phong bì và khung số dư
310 / 317 ở [`HOP-DONG-TAI-XIU.md`](HOP-DONG-TAI-XIU.md); chat cùng plugin với Lô Đề Siêu Tốc MD5 ở [`HOP-DONG-LO-DE.md`](HOP-DONG-LO-DE.md) §9.

Viết tắt. Gốc `assets/scripts/T645/` (Hitclub) = `assets/scripts/T644/` (Go88); **cùng số dòng ở hai cổng** (mục 0), nên hợp đồng
dẫn một số dòng cho cả hai. Bốn tệp ô bảng và hai popup bản phụ ở `assets/subgames/numbergame/scripts/T645/` (Go88 `…/T644/`).

| Viết tắt | Tệp |
|---|---|
| NGC | `NumberGameController.ts` |
| TNU | `TableNumberGameUI.ts` |
| PDN | `PopupDanhNumberGame.ts` |
| PKQ · PKC | `PopupKetQuaNumberGame.ts` · `PopupKetQuaCuocNumberGame.ts` |
| NCH · CNC | `NumberGameChatHandler.ts` · `ChatNumberGameController.ts` |
| TSU · TMU | `subgames/…/TableSupperNumberGameUI.ts` · `TableMiniNumberGameUI.ts` |
| PDS · PDM | `subgames/…/PopupDanhSupperNumberGame.ts` · `PopupDanhMiniNumberGame.ts` |
| TCK · TCC | `subgames/…/TableCellKetQuaNumberGame.ts` · `TableCellKetQuaCuocNumberGame.ts` |
| GCM | `T606/GameConfigManager.ts` — **khác dòng**, ghi riêng từng chỗ |
| GHM | `T606/GameHTTPManager.ts` |

## 0. Phép đo hai cổng (chạy lại được)

```bash
cd /c/Hitclubgo88
for f in $(ls Client/go88-m1/assets/scripts/T644/*.ts | xargs -n1 basename); do
  diff "Client/go88-m1/assets/scripts/T644/$f" "Client/hitclub/assets/scripts/T645/$f" | grep -E '^[0-9]' | sed "s|^|$f |"
done
```

Kết quả [ĐO]: 17 tệp `.ts` ở hai cổng cùng tên, cùng số dòng. Chỉ hai loại khác:

- **đường dẫn import** lệch số `T…` (Go88 T639/T641/T642 ↔ Hitclub T640/T642/T643) ở 7 tệp — ngoài dây;
- **TNU:138, 142, 393, 395, 400, 402, 406, 408**: Go88 đặt tên thuộc tính `l3nd` / `l3ndBtn` và nhãn `"3nd"`, Hitclub `l3rd` / `l3rdBtn`
  và `"3rd"` — tên trong prefab và một chữ trên màn, ngoài dây.

Mười tệp dưới `subgames/numbergame/scripts/`: mỗi tệp đúng một hunk, đều là import (trừ `BetButtonHover.ts` giống từng byte).

⇒ **Không khác gì trên dây.** Hằng số: `NUMBER_GAME = 129874` (`T643/MessageCardGameHandler.ts:106`, Go88 `T642/…:106`),
`"vgnb_1002"` (`T589/LobbyConstants.ts:26` cả hai), bundle `subgames/numbergame`, scene `NumberGame`.

## 1. Luật và bảng tỉ lệ

### 1.1 Ảnh luật

Nút "Luật chơi" (NGC:724-727) mở `Help/PopupHelpNumberGame` → ảnh `assets/Sprites/luatCHoiNbg.png` (1195×671, cùng sha256 hai cổng
[ĐO]). Người lập đọc lại ảnh ngày 2026-12-27:

> Kết quả Number Game dựa trên **3 quả bóng** được rút ngẫu nhiên **từ 75 quả bóng**.
> · 38 quả thuộc "Over/Tài" · 37 quả "Under/Xỉu" · 38 quả "Odd/Lẻ" · 37 quả "Even/Chẵn".
> · **Next Over/Under**, **Next Odd/Even**: dự đoán kết quả của **quả bóng tiếp theo**.
> · **Next Combo**: Over/Odd, Under/Odd, Over/Even, Under/Even — "Lớn 37.5/Lẻ", "Nhỏ 37.5/Lẻ", "Lớn 37.5/Chẵn", "Nhỏ 37.5/Chẵn".
>   VD: bóng rút ra là 30 ⇒ "Nhỏ 37.5/Chẵn" thắng.
> · **Next High/Low**: quả bóng tiếp theo có số **lớn hơn** hay **nhỏ hơn** con số của quả bóng hiện tại. VD: bóng hiện tại 30; bóng
>   tiếp theo lớn hơn 30 ⇒ đặt "High" thắng, và ngược lại.
> · **Warrior**: dự đoán quả bóng có con số lớn hơn trong **2 quả bóng thứ 2 và thứ 3**. (1 nhỏ nhất, 75 lớn nhất.)
>   VD: bóng thứ 2 là 45, bóng thứ 3 là 60 ⇒ người đặt quả bóng thứ 3 thắng.

Ảnh **không** in tỉ lệ, mức cược, nhịp ván, và không nói tới bản Mini (35 bóng) hay cửa Blue/Red của bản Supper (mục 1.3).

### 1.2 Bàn cờ và các cửa

75 ô, bày **15 cột × 5 hàng** trên màn: ô thứ `t` ở cột `e` hàng `i` với `t = 5e + i + 1` (TNU:196-227). Tên cửa trên dây **ngược**
với hình: `colK` là một **hàng ngang** 15 số, `rowK` là một **cột dọc** 5 số. Tập số lấy nguyên từ client (PDN:521-688, 773-856):

| `bet_type` | Tập số (75 bóng) | Số ô | Ô `odds` |
|---|---|---:|---|
| `no1` … `no75` | một số | 1 | `single_default` (một tỉ lệ cho cả 75) |
| `col1` … `col5` | `n ≡ K (mod 5)`: 1,6,11,…,71 · 2,7,… · … | 15 | `col1`…`col5` |
| `row1` … `row15` | `5K−4 … 5K`: 1~5 · 6~10 · … · 71~75 | 5 | `row1`…`row15` |
| `group3_1` … `group3_5` | 1~15 · 16~30 · 31~45 · 46~60 · 61~75 | 15 | `group3_1`…`group3_5` |
| `group5_1` … `group5_3` | 1~25 · 26~50 · 51~75 | 25 | `group5_1`…`group5_3` |
| `over` · `under` | 38~75 · 1~37 | 38 · 37 | `over` · `under` |
| `odd` · `even` | lẻ · chẵn | 38 · 37 | `odd` · `even` |
| `next_combo_oe` · `oo` · `ue` · `uo` | Tài∩Chẵn · Tài∩Lẻ · Xỉu∩Chẵn · Xỉu∩Lẻ | 19 · 19 · 18 · 19 | cùng tên |
| `next_h` · `next_l` | mục 1.3 | | `next_h` · `next_l` |

- Mọi cửa trên **chỉ xét quả bóng của phân đoạn đang cược** (mục 3.2), không xét cả ván.
- `ouvalue` là **ngưỡng Tài/Xỉu**, gửi chuỗi `"37.5"` (bản Mini `"17.5"`): client in nguyên vào tiêu đề `"Next Combo [O/U 37.5, O/E]"`
  (TNU:380) và vào nhãn cửa `"Tài 37.5/Chẵn"` (PDN:714-735). Khớp đúng ảnh luật.
- Mỗi số đã ra trong ván **không cược được nữa**: client tắt nhãn của nó (TNU:484) và `onClickBet` từ chối (TNU:615, 628: "Bạn không thể
  đặt cược số này!"). ⇒ ba quả bóng của một ván **khác nhau** (rút không hoàn lại).

### 1.3 `next_h` / `next_l` — ba nghĩa theo bản và theo phân đoạn

Cùng hai ô `odds`, cùng hai `bet_type` trên dây, nhưng client gắn ba nghĩa khác nhau:

| Bản | Phân đoạn | Nhãn client | `bet_type` gửi | Nghĩa |
|---|---|---|---|---|
| Normal (Turbo, Live) | 1 | "Warrior" / "2nd" · "3nd" (Go88) hay "3rd" (Hitclub, mục 10) | `next_h` · `next_l` (PDN:749-759) | bóng **thứ 2** lớn hơn · bóng **thứ 3** lớn hơn |
| Normal | 2, 3 | "Next H/L" / `<số bóng trước>` · "L" | `next_h` · `next_l` | bóng này **lớn hơn** · **nhỏ hơn** bóng vừa ra |
| Supper | mọi phân đoạn | "Blue/Red" / "Blue" · "Red" (TSU:81-85) | `next_h` · `next_l` (PDS:678-685) | bóng này **xanh** · **đỏ** |
| Mini | 1 | "Warrior" / "2nd" · "3nd" · "3rd" như trên | 🔴 **cả hai gửi `next_l`** (PDM:405-415) | như Normal phân đoạn 1 — lỗi N4 |
| Mini | 2, 3 | ẩn (TMU:119-123) | — | không có cửa này |

- Normal phân đoạn 1: nút Warrior **chỉ** có ở phân đoạn 1 (TNU:390-395); phân đoạn 2, 3 đổi sang Next H/L, và chỉ hiện khi server
  gửi `next_h > 0` **và** `next_l > 0` (TNU:397) — nên khi một bên không thể thắng (bóng trước là 1 hay 75) server gửi `"0"` cho **cả
  hai** và client ẩn cửa.
- Bóng **xanh** của bản Supper, 35 số, lấy nguyên từ `TSU:21`:
  `2,4,6,8,10,12,14, 17,19,21,23,25,27,29, 32,34,36,38,40,42,44, 47,49,51,53,55,57,59, 62,64,66,68,70,72,74`; 40 số còn lại là **đỏ**.
- Server phân biệt theo (bản của bàn, phân đoạn của lệnh), **không** theo `bet_type` đơn thuần. Riêng Mini phân đoạn 1: cả hai nút gửi
  `next_l` ⇒ server đọc nhãn trong `bet_desc` (mục 4.4, lỗi N4).

### 1.4 Bản Mini: 35 bóng

TMU:13-14 dựng **7 cột × 5 hàng** = 35 ô. Tập cửa rút gọn (PDM:287-402): `no1`…`no35`; `col1`…`col5` (7 số mỗi cửa); `row1`…`row7`
(5 số); `group3_1` = 1~15, `group3_2` = 16~35; `group5_1` = 1~25, `group5_2` = 26~35; `over` 18~35, `under` 1~17, `odd` 18 số,
`even` 17 số. **Không có** `next_combo_*` (TMU không đặt `ooLb`…, không đặt `ouTitle`). `ouvalue = "17.5"`.

### 1.5 Bảng tỉ lệ — tính, không ghi cứng

Tỉ lệ **gồm vốn**: trả = cược × tỉ lệ (PDN:915 `thanhToanLb = amount × bet_rate`). Mỗi phân đoạn có một dòng `odds` riêng, tính từ
**kho bóng còn lại** của phân đoạn đó (75 → 74 → 73; Mini 35 → 34 → 33) [ĐỊNH NGHĨA]:

```
tỉ lệ (phần trăm, số nguyên) = floor( 9700 × (số bóng còn lại) / (100 × số bóng thắng) )
```

- **RTP 97 %**, đúng câu chạy mặc định của client "Tỉ lệ hoàn trả thắng cược lên đến 97%." (NGC:231). Làm tròn **xuống** ⇒ RTP thật
  luôn ≤ 97 %, nhà cái không bao giờ lỗ vì làm tròn (CLAUDE.md §3.2 quy tắc 8).
- Tiền trả luôn nguyên: cược là bội của 1.000 xu, tỉ lệ là số nguyên phần trăm ⇒ `cược × tỉ lệ / 100` nguyên, không đồng nào bốc hơi.
- `single_default` dùng chung cho 75 cửa một số vì mọi số còn lại cùng xác suất.
- Warrior (bóng 2 so bóng 3) và Next H/L lấy xác suất của chính cửa đó, không phải "số ô / kho":
  Warrior 1/2 ⇒ `floor(9700 × 2 / 100) = 194`; Next High ở phân đoạn `s` với bóng trước `p` ⇒ số bóng còn lại lớn hơn `p` trên kho còn lại.
- 🔴 **Tỉ lệ ≤ 100 ⇒ cửa ĐÓNG (gửi `"0"`)** [ĐỊNH NGHĨA, 2026-12-27]. Chắc quá thì 97 % của nó không đủ trả lại vốn: Next High khi bóng
  trước là 1, 2 hay 3 có 74, 73, 72 bóng thắng trên kho 74 ⇒ `floor(9700 × 74 / (100 × 73)) = 98` ⇒ cược thắng mà **mất tiền**. Phanh hỏng
  thì đóng, không mở (CLAUDE.md §3.2 quy tắc 16). Chỉ Next H/L chạm ngưỡng này; cửa đông nhất còn lại là Red 40/73 ⇒ 177.
  Vì `next_h` và `next_l` ra dây theo cặp (mục 1.3), một bên đóng thì bên kia đóng theo.

Bảng ở **phân đoạn 1** [ĐO: `scripts/` của làn, công thức trên]:

| Cửa | Số thắng / kho | Tỉ lệ | RTP |
|---|---:|---:|---:|
| `no1`…`no75` (`single_default`) | 1 / 75 | 72.75 | 97,0000 % |
| `col1`…`col5`, `group3_*` | 15 / 75 | 4.85 | 97,0000 % |
| `row1`…`row15` | 5 / 75 | 14.55 | 97,0000 % |
| `group5_*` | 25 / 75 | 2.91 | 97,0000 % |
| `over`, `odd` | 38 / 75 | 1.91 | 96,7733 % |
| `under`, `even` | 37 / 75 | 1.96 | 96,6933 % |
| `next_combo_oe`, `oo`, `uo` | 19 / 75 | 3.82 | 96,7733 % |
| `next_combo_ue` | 18 / 75 | 4.04 | 96,9600 % |
| Warrior `next_h` / `next_l` | 1 / 2 | 1.94 | 97,0000 % |
| Supper Blue `next_h` | 35 / 75 | 2.07 | 96,6000 % |
| Supper Red `next_l` | 40 / 75 | 1.81 | 96,5333 % |

Mini, phân đoạn 1: `single_default` 33.95 · `colK` 4.85 · `rowK` 6.79 · `group3_1` 2.26 · `group3_2` 1.69 · `group5_1` 1.35 ·
`group5_2` 3.39 · `over`/`odd` 1.88 · `under`/`even` 1.99 · Warrior 1.94. RTP 96,43–97,00 %.

### 1.6 Mức cược

Mỗi lệnh từ `tienMin = 1` tới `tienMax = 5.000` K (PDN:41-44; ba prefab popup **không** đè [ĐO: grep `PopupDanhNumberGame.prefab`,
`…Mini…`, `…Supper…`]), số nguyên K (`parseInt`, PDN:957). `PopupDanhMiniNumberGame` và `PopupDanhSupperNumberGame` kế thừa PDN ⇒ cùng
mức. Một phân đoạn cho cược nhiều lần, nhiều cửa, cả cửa đối nhau.

### 1.7 Kết quả

RNG mật mã rút **một bóng ở cuối mỗi phân đoạn**, trong chính giao dịch quyết toán phân đoạn đó (mục 3.3) — bóng thứ 2 và thứ 3
chưa tồn tại khi người chơi đặt Warrior. Client không có MD5 ⇒ đòn bẩy quản trị như Keno 2415: set kết quả cho ván chưa rút, auto thua,
rồi RNG; áp trong giao dịch khoá ([`../../TINH-NANG-CHO-PHEP.md`](../../TINH-NANG-CHO-PHEP.md)).

## 2. Cấu hình và quy ước chung

### 2.1 Profile

| Khoá | Client dùng | Cổng gửi |
|---|---|---|
| `numbergame.api` → `numberGameApi` | gốc REST, nối thẳng tên đường **không "/" đầu** (NGC:298-302) | `https://<cổng>/numbergame/`, **có "/" cuối** [ĐỊNH NGHĨA] |
| `numbergame.socket` → `numberGameSocket` | URL socket, không token (NGC:299, 504) | `wss://<cổng>/ws/numbergame` |
| `broadCastNumbergame` | câu chạy, mỗi dòng một câu (`split("\n")`) | **không gửi**: dùng 4 câu mặc định của client (lỗi N3) |
| `server_vg.number_game.url` → `numbergameURL` | nút "PlayWeb" | **không gửi** (lỗi N2) |

Dòng GCM: khoá `numbergame` đọc ở Go88 GCM:918, Hitclub GCM:932 (một biểu thức dài); giá trị mặc định `numberGameApi = ""`,
`numberGameSocket = ""` — Go88 GCM:241-242, Hitclub GCM:226-227. **Cả hai cổng mặc định rỗng** ⇒ không có cái bẫy "socket nhà cung cấp
cũ" của Keno (K3); vẫn **luôn gửi** cả hai khoá, vì rỗng thì `new WebSocket("")` ném lỗi [SUY].

`numbergameURL` lấy từ `server_vg.number_game.url` (Go88 GCM:827, Hitclub GCM:842).

### 2.2 Gọi REST (GHM, giống hệt hai cổng)

Như Keno ([`HOP-DONG-KENO.md`](HOP-DONG-KENO.md) §2.2): **POST** thân JSON, `X-TOKEN` = session token của đăng nhập,
`Content-Type: application/json`; thành công HTTP 200–399 **và** thân JSON truthy; HTTP ≥ 400 ⇒ chữ `msg`, không có thì `message`
⇒ `NGC.onLoadErr` (NGC:449-452); hết giờ 30 s ⇒ "Kết nối đến máy chủ thất bại!".

Quy ước của cổng [ĐỊNH NGHĨA]: thành công HTTP 200 `{status: 200, data, total?}`; từ chối HTTP 4xx `{status: <mã HTTP>, message}`;
DB không trả lời ⇒ HTTP 503.

🔴 `user/authenticate` thành công **phải có `data`**: NGC:474 kiểm `null != t.data` trước khi đọc; thiếu `data` thì màn tải **không
tắt** và không có vòng thử lại nào (khác Keno — client này không tự gọi lại theo chu kỳ).

### 2.3 Xác thực — `session_id` là bí mật

- `user/authenticate` gửi `{operator_id: 1000, data: {token}}` (NGC:465-471): `token` = accessToken (signature) của đăng nhập.
  `operator_id` là **1000** (NGC:159), không phải 2000 của Keno.
- 🔴 **Socket Number Game không mang token và không có header**: URL lấy thẳng từ profile (NGC:504), và **mọi** lệnh cược đi qua
  socket đó, chỉ mang `session_id` trong thân (NGC:413-431). ⇒ `session_id` **phải là bí mật**, khác Keno (ở đó `session_id` = mã
  login công khai, và mọi lời gọi còn mang `X-TOKEN`).
- Đề xuất A [ĐỊNH NGHĨA, câu hỏi 1]: **`session_id` = chính session token của đăng nhập** (chuỗi `X-TOKEN`).
  - `user/authenticate`: kiểm `X-TOKEN` bằng `IIdentityService.AuthenticateSessionAsync`, kiểm thêm `data.token` là signature **của
    cùng login** (khác ⇒ 401), `operator_id` khác 1000 ⇒ 400; trả `session_id` = chính chuỗi `X-TOKEN` đó.
  - Mọi khung socket mang `session_id` và đường REST `bet`: kiểm lại bằng `AuthenticateSessionAsync` — cùng phép kiểm, cùng vòng đời
    (hết login là hết).
  - 🔴 Chuỗi này **không bao giờ vào log**: khung socket chỉ được ghi log theo `cmd`, mã ván, mã lệnh — không bao giờ ghi thân khung.
  - Client không hiện `session_id` ở đâu [ĐO: grep `session_id` trong `T645/` và `subgames/numbergame/` — chỉ NGC:382, 386, 414-421,
    587].
  - Đề xuất B (không chọn): đúc một vé ngẫu nhiên riêng, bảng mới + dọn rác. Đổi lại: thêm bảng, thêm vòng đời, thêm một thứ phải
    đối soát; lợi ích chỉ là bớt một chỗ chuỗi `X-TOKEN` đi qua (vốn đã đi ở mọi header REST).
- Client gọi lại `user/authenticate` mỗi lần vào màn, lấy lại focus, đăng nhập mini lại, và **mỗi khi socket đóng** (NGC:333, 736, 744,
  542-544) — vòng này là cách duy nhất nó mở lại socket.

### 2.4 Tiền và giờ

- Tiền trên dây Number Game là **xu**, không phải K (khác Keno):
  - `bet.amount` client gửi = `1000 × <số K người chơi nhập>` (PDN:943);
  - `balance` của `user/authenticate` là **xu**: client chia 1.000 để hiện (NGC:475, `parseInt(balance / 1e3)`);
  - `responeBet.data.amount` là xu (NGC:354 định dạng thẳng).
- Chuỗi giờ trên dây: `"YYYY-MM-DD HH:mm:ss"`, **giờ Việt Nam** [ĐỊNH NGHĨA]. Bảng kết quả hiện nguyên chuỗi `round.created` (TCK:28);
  lịch sử cược đảo `created` thành `DD-MM-YYYY` bằng `convertDateFormat` (TCC:32).
- Ngày gửi lên (`date` của `result` và `bet`): `"YYYY-M-D"` (NGC:324), `"YYYY-M-DD"` (PKQ:38, PKC:39) hay `"YYYY-M-DD"` từ bộ chọn
  (`ChonNgayKetQuaBtnNumberGame.ts:24`) ⇒ **server nhận tháng và ngày 1–2 chữ số**.
- `ball.time` (giây còn lại của phân đoạn) **làm tròn xuống, sàn 1** [ĐỊNH NGHĨA, sửa 2026-12-27]: client đếm ngược tại chỗ từ số
  này, nên làm tròn xuống thì đồng hồ của nó về 0 **trước** giờ đóng thật — người chơi không bấm cược vào khoảng đã đóng rồi bị từ
  chối. (Bản trước ghi "làm tròn lên", ngược với chính lý do đi kèm.) Dù sao tiền vẫn do đồng hồ DB quyết (mục 5.2).

## 3. Bàn, ván và phân đoạn

### 3.1 Sáu bàn

Client dựng **6 giao diện bàn cố định** và 6 tab (`NumberGameTabType`, NGC:30-37; dựng ở NGC:252-258 và :305-320):

| Tab | Giao diện | `name` server gửi | Client hiện | Bản |
|---:|---|---|---|---|
| 1 TURBO | `tableNumberGameContent` | `Turbo Number Game` | "Turbo Game" | Normal, 75 bóng |
| 2 LIVE | `tableNumberGameContent` | `Live Number Game` | "Live Game" | Normal, 75 bóng |
| 3 SUPPER 1 | `tableSupperNumberGameContent` | `Supper Number Game 1` | "Supper Game 1" | Supper, 75 bóng |
| 4 SUPPER 2 | `tableSupperNumberGameContent` | `Supper Number Game 2` | "Supper Game 2" | Supper, 75 bóng |
| 5 MINI 1 | `tableMiniNumberGameContent` | `Mini Number Game 1` | "Mini Game 1" | Mini, 35 bóng |
| 6 MINI 2 | `tableMiniNumberGameContent` | `Mini Number Game 2` | "Mini Game 2" | Mini, 35 bóng |

- Client cắt `" Number"` khỏi `name` (NGC:478) rồi tra tab bằng **tên** (`getTableEnumIdByName`, NGC:883-899) — không theo vị trí
  trong mảng, khác Keno. Tên sai một ký tự ⇒ `undefined` ⇒ hỏng im lặng (CLAUDE.md §2).
- 🔴 **Bàn "Turbo Number Game" bắt buộc có**: hai popup lịch sử gọi `getTableIDByName("Turbo Game")` lúc `onLoad` (PKQ:39, PKC:40).
- `data.table` có mặt ⇒ client đọc mảng đó; vắng thì nó rơi về nhánh hai bàn `turbo_table_id` / `table_id` (NGC:484-499). Cổng
  **luôn** gửi `data.table` [ĐỊNH NGHĨA].
- Mở cả 6 bàn ngay từ đầu [ĐỊNH NGHĨA, câu hỏi 2]: mỗi bàn là một hàng cấu hình, cùng một đường mã.

### 3.2 Một ván = ba phân đoạn

Một **ván** (`round`) rút 3 bóng. Mỗi bóng có **cửa sổ cược riêng** — một **phân đoạn** (`seg` 1, 2, 3) — với dòng `odds` riêng:

```
T0            phân đoạn 1 mở (seg=1, result.ball1..3 = null, ball.time = B)
T0+B          bóng 1 ra  → quyết toán phân đoạn 1 → phân đoạn 2 mở (seg=2, ball.time = B)
T0+2B         bóng 2 ra  → quyết toán phân đoạn 2 → phân đoạn 3 mở (seg=3, ball.time = B)
T0+3B         bóng 3 ra  → quyết toán phân đoạn 3 + mọi lệnh Warrior → ván xong
T0+3B+G       ván sau mở
```

Vì sao đúng nhịp này [ĐỌC: NGC:756-841]: client chỉ gọi `loadData` khi **ba ô kết quả đổi** (NGC:770); mỗi lần đổi nó đặt lại đồng hồ
`cooldownTime = ball.time` và hẹn lần hỏi `odds` kế tiếp sau đúng `ball.time` giây (NGC:834). Ba ô đổi đúng ở ba mốc trên ⇒ đồng hồ
của client chạy liền mạch. Khi ba ô **không** đổi, client hỏi lại sau 1 giây và không chạm giao diện (NGC:837-839).

- `time_stop_bet = 3` (NGC:171): client **tự** chặn bấm trong 3 giây cuối của mỗi phân đoạn (TNU:426-431, 437-444). Server nhận cược
  tới hết phân đoạn; lệnh đến trong 3 giây cuối là do trễ mạng và vẫn được nhận nếu còn kịp.
- Nhịp đề xuất [ĐỊNH NGHĨA, câu hỏi 2] — `B` một phân đoạn, `G` nghỉ giữa hai ván:

| Bàn | `B` | `G` | Một ván |
|---|---:|---:|---:|
| Turbo Number Game | 20 s | 15 s | 75 s |
| Live Number Game | 40 s | 20 s | 140 s |
| Supper Number Game 1 | 30 s | 15 s | 105 s |
| Supper Number Game 2 | 45 s | 15 s | 150 s |
| Mini Number Game 1 | 20 s | 15 s | 75 s |
| Mini Number Game 2 | 35 s | 15 s | 120 s |

### 3.3 Nghỉ giữa hai ván — vì sao `status: 200`

🔴 Trong `G` **không** được trả `status: 0` kèm `ball.time = 0`: client sẽ gọi `setInterval(loadGame, 0)` (NGC:834) và nện server.
Trong `G` trả `{status: 200, data: {id: <mã bàn>, time: <giây tới ván sau>}}`: client chạy hoạt ảnh "chờ kết quả" và hỏi lại sau
`time` giây (NGC:761-768). Đó cũng là lý do đường `getBallsResult` tồn tại: khi đồng hồ của phân đoạn 3 về 0, client hỏi
`getBallsResult` mỗi 2 giây (TNU:454-458) — chỉ ở `seg == 3` (NGC:400) — và nhận bóng thứ 3 qua khung `ballsResult` (NGC:336-345).

### 3.4 🔴 Không lộ kết quả

Bóng của phân đoạn `s` chỉ lên dây **sau COMMIT** của quyết toán phân đoạn đó. Trước đó:

- `odds` của phân đoạn đang cược: `result.ball<s>` trở đi là `null`, và không ô nào khác mang số đó;
- `getBallsResult` của ván chưa xong: `data.status` khác `"finished"`, không có ô `balls` — client bỏ qua (NGC:340);
- `result` (REST) chỉ liệt kê ván **đã xong**; ván đang chạy có ít hơn 3 bóng thì `ball[]` ngắn đi, client hiện "?" (TCK:30-53);
- dòng lịch sử cược của phân đoạn chưa quyết toán: `status "1"`, `amount_win` 0.

Chốt kiểm có đột biến (CLAUDE.md §4): cho một trong các đường trên trả bóng của phân đoạn đã khoá mà chưa công bố ⇒ test đỏ.

### 3.5 Huỷ-hoàn và khôi phục

Như Keno: ván mà không driver nào có mặt lúc một phân đoạn đóng ⇒ **đóng băng rồi hoàn** mọi lệnh **chưa quyết toán** của ván (các
phân đoạn đã quyết toán giữ nguyên). Ván huỷ không bao giờ lên `result`; bàn đứng ở "chờ kết quả" tới ván sau.

## 4. REST (gốc `numbergame.api`)

| Đường | Thân client gửi | Ai gọi | Cổng |
|---|---|---|---|
| `user/authenticate` | `{operator_id, data: {token}}` | NGC:462-551 | phục vụ (4.1) |
| `result` | `{operator_id, data: {table_id, page, limit, reverse, date}}` | NGC:552-582 | phục vụ (4.2) |
| `bet` | `{session_id, data: {table_id, page, limit, reverse, date}}` | NGC:583-613 | phục vụ (4.3) |

Đường nào khác: 404.

### 4.1 `user/authenticate`

```json
{"status": 200, "data": {
  "session_id": "<session token>", "currency": "XU", "balance": <xu>, "member_id": <mã người chơi>,
  "table": [{"id": 1, "name": "Turbo Number Game"}, {"id": 2, "name": "Live Number Game"},
            {"id": 3, "name": "Supper Number Game 1"}, {"id": 4, "name": "Supper Number Game 2"},
            {"id": 5, "name": "Mini Number Game 1"}, {"id": 6, "name": "Mini Number Game 2"}]}}
```

- `member_id`: client chỉ chép (NGC:475), không dùng tiếp [ĐO: grep] ⇒ gửi mã người chơi.
- `currency`: client chép, không ai đọc.
- Công tắc game đóng ⇒ HTTP 503 "Number Game đang bảo trì, vui lòng quay lại sau." (màn tải không tắt — lỗi N5).

### 4.2 `result` — lịch sử ván

Thân: `{operator_id, data: {table_id, page, limit, reverse, date}}` (NGC:555-564). `page` từ 1, `limit` = 5 (prefab
`PopupKetQuaNumberGame.prefab` đặt `numItemPerPage: 5` [ĐO]), `reverse` false, `date` như mục 2.4.

Trả `{status: 200, data: [<dòng>, …], total}`, **mới trước**; `total` = số ván đã xong của bàn trong ngày (để chia trang, PKQ:70-73).
Một dòng (ô client đọc, TCK:26-53):

| Ô | Kiểu | Client |
|---|---|---|
| `id` | mã ván | PKQ:81 (`sessionId`) |
| `round.id` | mã ván | TCK:29 — "<tên bàn> No. <id>" |
| `round.created` | `"YYYY-MM-DD HH:mm:ss"`, lúc ván xong | TCK:28, hiện nguyên chuỗi |
| `table.name` | `"Turbo Number Game"` | TCK:29, client cắt `" Number"` |
| `ball` | mảng `[{number}, …]`, theo thứ tự rút, 0–3 phần tử | TCK:30-53; thiếu phần tử ⇒ hiện "?" |

Bàn lạ ⇒ `{data: [], total: 0}`.

### 4.3 `bet` — lịch sử cược

Thân: `{session_id, data: {table_id, page, limit, reverse, date}}` (NGC:586-595); `limit` = 5 (`PopupLSCNumberGame.prefab` [ĐO]).
Trả `{status: 200, data: [<lệnh>, …], total}`: **lệnh của người chơi** ở bàn đó trong ngày đó, **mới trước** [ĐỊNH NGHĨA].

| Ô | Nghĩa | Client |
|---|---|---|
| `id` | mã lệnh | TCC:32 — hiện `"<ball_id>-<id>"` |
| `ball_id` | mã phân đoạn (một số, mục 5.3) | TCC:32 |
| `created` | `"YYYY-MM-DD HH:mm:ss"` | TCC:32, đảo thành `DD-MM-YYYY` |
| `rate` | tỉ lệ đã nhận | TCC:32, `Number(rate).toFixed(2)` |
| `amount` | tiền cược, **xu** | TCC:32 |
| `amount_win` | **tiền về**, xu: thắng `cược × tỉ lệ`, thua 0, chờ 0 | TCC:32-46 |
| `status` | **chuỗi** `"1"` chờ · `"2"` thắng · `"3"` thua | TCC:32-46 |
| `odddesc` | chính chuỗi `bet_desc` client đã gửi; client lấy `split(";")[1]` = nhãn cửa | TCC:47 |
| `table_id` | mã bàn | TCC:48 — "<tên bàn>/ Number Wheel" |

- `amount_win` ở đây là **tiền về**, không phải lãi ròng (khác Keno): TCC:41 hiện `"+" + amount_win` khi thắng, và khi thua chỉ đổi
  màu đỏ mà **không** đổi chữ — nên thua phải là 0, không phải `−cược`.
- Ván huỷ-hoàn: client không có trạng thái cho nó ⇒ gửi `"2"` với `amount_win` = tiền cược (hoàn đúng bằng cược, hiện "+<cược>")
  [ĐỊNH NGHĨA, câu hỏi 3].

### 4.4 `bet_desc` và `bet_number` (client sinh, server lưu nguyên)

`bet_desc = "[" + prev_number + "] @ " + rate + ";" + <nhãn cửa> + ";Number Wheel;" + <tên bàn>` (PDN:942), `bet_number = prev_number`
(PDN:943, `odds.prev_number` — số bóng vừa ra, `0` ở phân đoạn 1). Server:

- **lưu nguyên** `bet_desc` để trả lại ở `odddesc` (client chỉ đọc phần `[1]`);
- 🔴 chỉ đọc phần `[1]` của nó ở **đúng một chỗ**: bàn Mini, phân đoạn 1, `bet_type == "next_l"` — `"Banh thứ 2"` ⇒ Warrior 2,
  còn lại ⇒ Warrior 3 (lỗi N4). Mọi chỗ khác `bet_desc` là dữ liệu, không bao giờ là quyết định;
- `bet_number` **không đọc**: server tự biết bóng trước.

## 5. Socket Number Game (`numbergame.socket`)

WebSocket văn bản, JSON, URL không mang token. **Request/response theo từng kết nối** (khác Keno: ở đó socket chỉ phát chung).
Client không bao giờ tự đóng; rời màn chỉ gỡ handler (NGC:846-853). Socket đóng ⇒ `onclose` gọi lại `user/authenticate` (NGC:542-544),
mở socket mới.

Mỗi khung client gửi là một đối tượng có **đúng một khoá lệnh** + `key: "test123"` (NGC:370-431; `key` là hằng của client, server
**không đọc**). Mỗi trả lời là một đối tượng có đúng một khoá, client đọc `Object.keys(e)[0]` (NGC:523).

| Client gửi | Server trả | Ai gọi |
|---|---|---|
| `{getOdds: {operator_id, table_id}, key}` | `{odds: …}` (5.1) | NGC:370-379, mỗi `ball.time` giây một bàn |
| `{bet: {amount, session_id, odds_id, rate, bet_type, bet_desc, bet_number}, key}` | `{responeBet: …}` (5.2) | NGC:413-431 |
| `{getBallsResult: {operator_id, round_id}, key}` | `{ballsResult: …}` (5.3) | NGC:399-412, chỉ ở `seg == 3` |
| `{getBalance: {session_id}, key}` | `{balance: {status: 0, data: {balance}}}` | NGC:380-390, **không ai gọi** [ĐO: grep] |
| `{getTotalBetMoney: {operator_id}, key}` | `{totalBetMoney: …}` | NGC:391-398, **không ai gọi**; client bỏ qua trả lời (NGC:360-364) |

Hai lệnh cuối: **không phục vụ** (khung lạ ⇒ bỏ qua, không đóng socket). Giữ sống bằng khung **ping của giao thức WebSocket**
(`RealtimeEndpoints.KeepAlive`) — không gửi khung chữ giữ sống: client `JSON.parse` mọi khung (NGC:521).

### 5.1 `odds`

Lúc một phân đoạn đang cược:

```json
{"odds": {"status": 0, "data": {
  "id": 1, "time": 20,
  "round": {"id": 12345, "is_playing": 1, "name": "87", "table_id": 1,
    "result": {"ball1": null, "ball2": null, "ball3": null},
    "ball": {"id": 45678, "round_id": 12345, "seg": 1, "accept_bet": 1,
             "startat": "2026-12-27 10:00:00", "endat": "2026-12-27 10:00:20", "time": 20,
             "odds": {"id": 45678, "ball_id": 45678, "round_id": 12345,
               "single_default": 72.75, "col1": 4.85, …, "row1": 14.55, …,
               "group3_1": 4.85, …, "group5_1": 2.91, …,
               "over": 1.91, "under": 1.96, "odd": 1.91, "even": 1.96,
               "next_combo_oe": 3.82, "next_combo_oo": 3.82, "next_combo_ue": 4.04, "next_combo_uo": 3.82,
               "next_h": 1.94, "next_l": 1.94, "ouvalue": "37.5", "prev_number": 0}}}}}}
```

- `data.id` = **mã bàn** (NGC:760 `getTableEnumIdByID(t.data.id)`), `data.time` chỉ dùng ở nhánh `status: 200`.
- `round.id` ≤ 2^53 − 1; client hiện nguyên ở nhãn số ván (TNU:389). `round.name` = số thứ tự ván của bàn [ĐỊNH NGHĨA], client chép,
  không hiện.
- `ball.time` = **giây còn lại** của phân đoạn, **làm tròn xuống, nhưng luôn ≥ 1** (mục 2.4).
- `prev_number` = số bóng vừa ra (0 ở phân đoạn 1). `ouvalue` là chuỗi.
- Tỉ lệ: số (client gọi `Number(...)` và gán thẳng vào `cc.Label.string` — số cũng được) [ĐỊNH NGHĨA: gửi **số**, 2 chữ số lẻ].
- `is_playing`, `accept_bet`, `startat`, `endat`, `odds.id`, `odds.ball_id`, `odds.round_id`, `round.table_id`: client chép, không
  đọc [ĐO: grep `T645/`, `subgames/numbergame/`] — server vẫn gửi đủ và đúng nghĩa.
- `next_h`/`next_l` = `0` khi cửa đó không còn thắng được (mục 1.3), và ở bàn Mini phân đoạn 2, 3.

Lúc nghỉ giữa hai ván (mục 3.3): `{"odds": {"status": 200, "data": {"id": <mã bàn>, "time": <giây tới ván sau, ≥ 1>}}}`.
Bàn lạ ⇒ `{"odds": {"status": 404, "data": {"id": <table_id đã hỏi>, "time": 10}}}` [ĐỊNH NGHĨA]: client cần `data.id` để tìm bàn
(NGC:760) — thiếu nó là lỗi JS.

### 5.2 `responeBet`

Thân lệnh (NGC:413-426): `{amount: <xu>, session_id, odds_id: <odds.id của phân đoạn>, rate: "<tỉ lệ client đang hiện>", bet_type,
bet_desc, bet_number}`.

Server [ĐỊNH NGHĨA]:

- `session_id` là session token sống (mục 2.3); không ⇒ `status: 1`;
- `odds_id` chỉ đúng **phân đoạn đang cược** của một bàn, và bây giờ `< endat`; không ⇒ từ chối;
- `bet_type` thuộc tập cửa **của bản bàn đó ở phân đoạn đó** (mục 1.2–1.4); không ⇒ từ chối;
- `amount` nguyên, bội của 1.000, từ 1.000 tới 5.000.000 xu; không ⇒ từ chối;
- `rate` × 100 làm tròn phải bằng tỉ lệ server tính cho cửa đó ở phân đoạn đó; khác ⇒ từ chối. **Trả luôn theo tỉ lệ của server**;
- không đủ tiền ⇒ từ chối.

🔴 Client chỉ có **một** chữ cho mọi từ chối: "Đã có lỗi xảy ra, vui lòng thử lại!" (NGC:347-350) — nó chỉ xét `t.status != 0`, không
đọc chữ nào. ⇒ server vẫn gửi `message` cho log của ta, nhưng người chơi luôn thấy chữ đó (lỗi N6).

```json
{"responeBet": {"status": 0, "data": {"id": 999, "round_id": 12345, "ball_id": 45678, "bet_type": "no7",
                                      "amount": 50000, "rate": 72.75}}}
```

Từ chối: `{"responeBet": {"status": <khác 0>, "message": "<chữ cho log>"}}`.

Đường tiền: mỗi lệnh = một giao dịch sổ cái `Bet` (ví người chơi → ký quỹ **ván**). Client không gửi mã lệnh ⇒ server sinh khoá
chống trùng cho từng khung; gửi lại sau "không rõ" dùng **cùng khoá** (CLAUDE.md §3.2 quy tắc 10). Sau COMMIT: đẩy 310 / 317 (mục 7)
và chat 1312 (mục 6). Client tự gửi 1312 nữa (NGC:358) — server **bỏ qua** khung 1312 của client (số tiền trong đó do client viết).

### 5.3 `ballsResult`

Thân: `{operator_id, round_id}`. Trả lời (NGC:336-345):

```json
{"ballsResult": {"status": 0, "data": {"table_id": 1, "round_id": 12345, "status": "finished",
                                       "balls": {"ball1": 7, "ball2": 33, "ball3": 61}}}}
```

- Client chỉ xử khi `data.status == "finished"` **và** `data.round_id == <ván nó đang xem>`; ván chưa xong ⇒ gửi `"playing"` và
  **không** gửi ô `balls` (mục 3.4). Ván lạ ⇒ `status` khác 0.
- `data.table_id` phải tra được bàn (NGC:339 `getTableEnumIdByID`).
- **`ball_id`** của mục 4.3 là mã phân đoạn: mỗi (ván, `seg`) một số, cũng là `odds.id` / `odds.ball_id` của phân đoạn ấy.

## 6. Chat trên socket mini (`numberGameChatPlugin`)

Phong bì `["6","MiniGame","numberGameChatPlugin",{cmd,…}]` (NCH:21-51).

| Lệnh | Client gửi | Client nhận |
|---|---|---|
| 1305 | đăng ký, lúc vào màn và khi đăng nhập mini lại (NCH:21-26; NGC:330, 745) | `{bH: [{fu, mgs, iB}]}` — hộp chat và hộp vé điền lại (NGC:653-656; CNC:80-103) |
| 1306 | huỷ đăng ký khi rời màn (NCH:33-37; NGC:946) | đánh dấu đã huỷ (NGC:660-661) |
| 1311 | chat `{mgs}` (NCH:38-44; CNC:52-61) | 🔴 **bỏ qua** (NGC:651-652) — lỗi N7 |
| 1312 | vé vừa đặt `{mgs: {money, dai, type}}` (NCH:45-51; NGC:358) | `{mgs: {money, dai, type}, fu}` → bảng "Vé cược" (NGC:657-658, 665-691) |

- `bH[].iB` 0 ⇒ dòng chat `fu: mgs`; khác 0 ⇒ `mgs` là **chuỗi JSON** của một vé (CNC:93-100). Khoá là `bH` (Keno cũng `bH`, Lô Đề `cH`).
  🔴 **Thứ tự trong `bH`: vé trước, dòng chat sau** (`NumberGameChatFrames.Box`). 14 mục mới nhất chọn theo thời gian, rồi xếp lại
  theo loại: client chỉ đọc **vài mục cuối** vào hộp chat (lỗi N7, chat 04 đo 2026-12-27) nên bàn đông vé sẽ để hộp chat trống nếu
  trộn lẫn. Thứ tự **giữa hai loại** không client nào đọc — mỗi mục về bảng của nó theo `iB`.
- 1312 server tự phát sau COMMIT của mỗi lệnh cược: `money` = chuỗi xu định dạng `"50,000"` (client bỏ dấu phẩy rồi định dạng lại,
  NGC:669), `dai` = `"(Turbo Game)"`, `type` = nhãn cửa như client viết (PDN:70-760), `fu` = tên hiển thị. Bảng vé giữ 8 dòng (NGC:687).
- 🔴 **Cùng plugin, cùng mã 1311 / 1305 với Lô Đề Siêu Tốc MD5 (2303)**: `LoDeMd5Chat.Plugin == "numberGameChatPlugin"`
  ([`HOP-DONG-LO-DE.md`](HOP-DONG-LO-DE.md) §9). Lệnh 1311 **đã khai một lần** ở `Games/LoDe/Md5/LoDeMd5Chat.cs`; Number Game
  **không khai lại** — chỗ đó chia theo **trang đang mở** của login: mở trang 2303 ⇒ phòng Lô Đề, mở trang 609 ⇒ phòng Number Game.
  Mã 1305, 1306, 1312 chỉ client Number Game gửi ⇒ khai mới, cùng plugin.
- Luật phòng: như Keno và Lô Đề — số dư tối thiểu để chat 20.000 (`T606/GameConfigManager.ts` `minGoldToChat`), độ dài ô nhập theo
  scene.

### 6.1 Khách ảo

Công tắc `NumberGame:Bots:Enabled` — master viết thẳng trong `deploy/compose.portal.yml` (`NumberGame__Bots__Enabled: "true"`, không
ở `.env`; `DeployConsistencyTests` ghim dòng đó), chỉ gamehost đọc. Hàng cài đặt bot của game 609 (V901: 40 khách, mỗi người 10 phút, ngày
dùng chung, đỉnh 100, `bet_percent` 3, chat 240 dòng/giờ và im khi không ai xem — V1128 (chủ dự án 29/12: mở ra không thấy chat) đổi thành
nói liên tục, 600 dòng/giờ lúc đông —, 14 dòng lịch sử, bằng `NumberGameChat.HistoryLines`;
40 khách × 10 phút = 80 chỗ, 0,0032 kho tên, trần 0,5). Ba điều cố định:

- **Vé của khách chỉ được KỂ, không ghi đâu cả**: không cược, không dòng ván, không ký quỹ, không bút toán — Number Game là nhà cái
  đối ứng nên tiền người chơi không phụ thuộc tiền ai khác (khuôn `BauCuaVirtualTable`). Lịch sử hộp chat (1305) vì thế chỉ có vé của
  **người thật**.
- **Vé chỉ vẽ khi có người xem** (`NumberGameChat.Listening`): nó không được giữ ở đâu. **Chat thì nói cả khi không ai xem**
  (`talk_unwatched`): phòng giữ 50 dòng gần nhất và khung 1305 gửi lại khi mở màn, nên người mới vào thấy phòng đang trò chuyện.
- **Câu chat** (`NumberGameGuestLines`): ghép từ mảnh như Keno, mỗi khách một kiểu gõ (`ChatHand`), tối đa 40 ký tự, không lặp trong 10 phút.
  Sáu bàn chung một phòng chat nên câu đọc bi thường kèm tên bàn ("mini 2 ra 33"): màn chỉ hiện một bàn, đọc bi của bàn khác mà không nói tên
  thì người xem tưởng sai. Sáu bàn ra mười bi mỗi phút; chỉ khoảng một nửa số câu nói về bi, còn lại gọi cửa và nói vu vơ.
- **Bảng "Vé cược" giữ 8 hàng**: `addVecuocOnChat` xoá hàng cũ nhất khi đã đủ 8 (`NumberGameController.ts:696-699`, cả hai client) ⇒ vé
  của khách đẩy vé cũ ra khỏi bảng. Phép kiểm phải tìm vé **theo tên**, không bao giờ theo "bảng dài thêm một hàng" (e2e bước 6 từng
  đếm như vậy và đỏ ngay khi có khách ảo). Tên dài hơn 8 ký tự bị cắt còn `8 ký tự + "…"` (`:683-685`).
- **Nhãn cửa của khách là nhãn client tự viết** (`bet_desc`, PDN:521-756 / PDS:462-696 / PDM:287-413) và **giống hệt nhau ở hai cổng**:
  "Banh thứ 2", "High", "Tài", "1~15"… Khác biệt "3nd"/"3rd" chỉ ở **nút trên bàn**, không bao giờ vào `bet_desc` ⇒ vé của khách đọc
  đúng ở cả Hitclub lẫn Go88.

## 7. Số dư

Nhãn số dư lấy `GamePlayManager.gold` (NGC:261, 443). Biến `balance` (K) chỉ để client tự chặn cược quá ví (PDN:935): nạp từ
`user/authenticate`, rồi từ mỗi khung 310 / 317 trên **socket card** (NGC:440-447). Server đẩy 310 sau COMMIT của mỗi lệnh cược và
của mỗi quyết toán phân đoạn: outbox sổ cái (`LedgerBalancePublisher`), như mọi giao dịch có người chơi.

## 8. Lỗi sẵn của client

| # | Lỗi | Nguồn | Đề xuất |
|---|---|---|---|
| N1 | Tiền có số lẻ hiện thiếu 1 xu: `formatMoneyNumberWithColom` làm tròn xuống | TCC:32; `T640/StringUtil.ts:81-90` | không chạm: mọi số tiền của game này là số nguyên xu, không có phần lẻ |
| N2 | 🔴 Nút "PlayWeb" mở `numbergameURL + "&token=" + <accessToken>` ra tab mới ⇒ token vào đường dẫn access log | NGC:747-755; `NumberGame.fire` nút `PlayWeb`, đang bật [ĐO] | **vá bảo mật**: bỏ nút (cơ chế của nhà vận hành cũ, CLAUDE.md §7). Cho tới khi vá: **không gửi** `server_vg.number_game.url`, nút mở `&token=…` tương đối |
| N3 | Câu chạy ≤ 1 dòng ⇒ vòng lặp vô hạn, treo tab | NGC:911-913 | profile không gửi `broadCastNumbergame`; mặc định có 4 câu (NGC:231) nên an toàn |
| N4 | 🔴 Bàn Mini: nút Warrior "2nd" và "3rd" **cùng** gửi `bet_type = "next_l"` | PDM:405-415 | vá cho "2nd" gửi `next_h`. Cho tới khi vá: server đọc nhãn ở `bet_desc` (mục 4.4). Hai tỉ lệ đã bằng nhau (1.94) nên chữ trên màn vẫn đúng |
| N5 | `user/authenticate` lỗi ⇒ màn tải không tắt, không thử lại | NGC:462-474 | ghi nhận: chỉ xảy ra khi công tắc đóng hay DB hỏng; người chơi thoát bằng nút Back |
| N6 | Mọi từ chối cược hiện cùng một chữ "Đã có lỗi xảy ra, vui lòng thử lại!" | NGC:347-350 | vá: đọc `message` của server như Keno. Thấp |
| N7 | Chat không bao giờ hiện lúc đang xem: 1311 nhận bị bỏ qua. **Và** `loadChatHistory` cắt `chatArray` còn 8 hàng ⇒ 22 dòng còn lại của `bH` ghi đè cùng một hàng (chat 04 đo 2026-12-27) | NGC:651-652; `ChatNumberGameController.loadChatHistory` | vá: xử 1311 như Lô Đề xử 1311 (`T590/LodeController.ts`), và giữ đủ 30 hàng. Giống hệt lỗi K5 của Keno. **Đã vá ở nguồn** (gói Z) |
| N8 | Nhãn "đã cược" của từng cửa chỉ ở máy, mất khi vào lại | TNU:468-476 | ghi nhận; người chơi xem ở "Kết quả cược" |
| N9 | Bản Supper in **tỉ lệ** thay vì ngưỡng trong nhãn Next Combo: `"Tài " + odds.over + "/Chẵn"` | PDS:654-673 | vá: dùng `odds.ouvalue` như PDN:714. Thấp |
| N10 | 🔴 **Không mở được hộp chat**: cảnh mở ở bảng "Vé cược" (`ChatTab._active = false`) mà HAI nhãn tab của bảng đó (`CuocTab/TongOn`, `CuocTab/ChatOff`) cũng `_active: false` ⇒ không có nút nào gọi `onClickChatTab` được | `assets/subgames/numbergame/NumberGame/NumberGame.fire` nút 258/262 (cả hai client, [ĐO] 2026-12-27) | vá: bật hai nút đó trong scene **và dời chúng** — chỗ gốc nằm sau ô chọn bàn nên bật không cũng không bấm được (chat 04). Đi cùng N7 — vá một mình N7 cũng vô ích vì người chơi không mở được chat. **Đã vá ở nguồn** (gói Z, chờ chủ duyệt vì người chơi thấy khác). e2e gọi thẳng `onClickChatTab` của trang và ghi rõ đã gọi |
| N11 | 🔴 **Chỉ Hitclub — bảng Mini và Supper không bao giờ hiện**: `TableNumberGameUI` của Hitclub khai `l3rd` / `l3rdBtn`, nhưng hai lớp con trong bundle vẫn ghi `this.l3nd` / `this.l3ndBtn` ⇒ `loadData` ném `TypeError: Cannot set properties of undefined` ngay lần `odds` đầu của 4 bàn Mini/Supper. **Nặng hơn vẻ**: lệnh đặt hẹn hỏi tiếp nằm **sau** `loadData` (NGC:831-834) mà hẹn cũ đã bị `clearInterval` ở đầu hàm (NGC:760) ⇒ bàn đó **ngừng hỏi odds vĩnh viễn**, bảng đứng im ở ván cũ, tỉ lệ in `undefined` | `T645/TableMiniNumberGameUI.ts:115,117,121,123`, `T645/TableSupperNumberGameUI.ts:83,85` so với `T645/TableNumberGameUI.ts:138,142` ([ĐO] 2026-12-27, e2e `numbergame-flow` cổng hitclub: 4 lỗi mỗi lượt `odds`) | vá: đổi `l3nd`→`l3rd`, `l3ndBtn`→`l3rdBtn` trong hai tệp đó của Hitclub **và gắn hai ô ấy trong hai prefab** `TableMiniNumberGameContent`, `TableSupperNumberGameContent` — prefab Hitclub KHÔNG gắn `l3rd`/`l3rdBtn`, đổi tên không thì vẫn ném lỗi vì ô rỗng (chat 04 đo 2026-12-27). **Đã vá ở nguồn** (gói Z). Go88 không dính. 🔴 **VÁ CHẶN MỞ GAME** (lead chốt 2026-12-27): công tắc 609 ở Hitclub giữ ĐÓNG tới khi bản vá này phát hành — khác các vá "đẹp" ở bảng này. **Phép kiểm sau khi vá**: bước đổi bàn của `numbergame-flow` ở cổng hitclub đi đủ **sáu** bàn và mỗi bàn đo được ít nhất **hai** lần `odds` (hẹn `ngInterval` còn sống), không còn `TypeError` nào ⇒ bỏ luôn ô ngoại lệ `MINI_SUPPER_LABEL_DEFECT` trong `e2e/genb-numbergame-flow.mjs` |

N11 là **vá chặn mở game** ở Hitclub (4/6 bàn không chơi được) ⇒ đi đầu gói vá client tới, cùng N2 và N4; N6, N7 + N10, N9 gom sau.
Mỗi cổng ghi ở `VA-CLIENT.md`.

**Trạng thái vá (chat 04 báo 2026-12-27)**: bảy vá (N2, N4, N6, N7, N9, N10; N11 chỉ Hitclub) đã xong ở **nguồn** hai client, thử bằng
Preview đạt, **chưa build** — nhánh `client/goi-x` HEAD `2c38f9c77`, chi tiết ở mục "Chờ gói Z" của `docs/cong/<cổng>/VA-CLIENT.md`. Bản
client đang chạy và gói Y **chưa có** các vá này ⇒ công tắc 609 ở Hitclub giữ ĐÓNG tới khi gói Z phát hành. Hai việc của server chờ đúng
lúc đó:

- **N4**: client gói Z gửi đúng `next_h` cho nút "2nd". Nhánh đọc nhãn ở `bet_desc` (mục 4.4) bỏ được **sau khi gói Z lên**, không sớm hơn
  — client cũ vẫn gửi `next_l`.
- **N6**: client gói Z in nguyên `message` của server ⇒ mọi lý do từ chối phải là câu tiếng Việt. Đã đúng sẵn: `NumberGameBodies`
  `Maintenance` · `BetsClosed` · `NotEnoughCoins` · `RateChanged` · `GateInvalid` · `Malformed` · `NoTable` · `SessionEnded` · `Busy` ·
  `BetUnknown` · `NoRound` đều là câu tiếng Việt cho người chơi đọc; không có đường nào trả `message` rỗng.

## 9. So với Keno 2415

| Điều | Number Game 609 | Keno 2415 |
|---|---|---|
| Luật | 3 bóng trong 75 (Mini: 35), mỗi bóng một cửa sổ cược | 20 bi trong 80, 19 cửa theo tổng |
| Bàn | 6 bàn, 3 bản (Normal, Supper, Mini) | 8 tab, mở 1 |
| Ván | 3 phân đoạn, mỗi phân đoạn một dòng `odds` và một lần quyết toán | 1 ván, 1 lần quyết toán |
| Tỉ lệ | **tính** từ kho bóng còn lại, RTP 97 % | bảng ghi cứng ~96 % |
| Tiền trên dây | **xu** | K |
| Cược đi đường nào | **socket** | REST |
| `session_id` | **bí mật** (session token) | mã login, công khai; REST mang `X-TOKEN` |
| `operator_id` | 1000 | 2000 |
| Socket | request/response theo kết nối | phát chung, không xác thực |
| Lịch sử | 2 đường REST (`result`, `bet`) | 4 đường |
| Chat | socket mini, `numberGameChatPlugin` — **dùng chung với 2303** | `kenoChatPlugin` |

Giống, dẫn về chứ không chép: khung driver / lease / drain, một giao dịch sổ cái cho một nghiệp vụ, khoá chống trùng cho lệnh gửi lại,
đòn bẩy quản trị trong giao dịch khoá.

## 10. Hitclub khác gì

Không khác trên dây [ĐO, mục 0]. Khác: tên thuộc tính `l3nd` / `l3rd` trong TNU và prefab; số dòng GCM (mục 2.1); `CommonPrefabsManager`
ở `T642` (Go88 `T641`), `StringUtil` ở `T640` (Go88 `T639`).

## 11. Việc phải làm

1. ~~Luật thuần `Games.NumberGame` + bài đo RTP qua nhiều ván.~~ **xong** (gói 1).
2. ~~Migration V900+ (bảng ván, phân đoạn, lệnh, vị thế, set kết quả), AK 81, RK 49, công tắc 609 **đóng**.~~ **xong** (gói 1, V900).
3. ~~Kho ván + sổ cái + đối soát (`ReconciliationCatalog`).~~ **xong** (gói 1).
4. ~~Dây: REST `/numbergame/*`, socket `/ws/numbergame`, driver 6 bàn, tuyến Caddy, hai khoá profile.~~ **xong** (gói 1; gói 2 chạy thật trên client hai cổng, `e2e/genb-numbergame-flow.mjs`).
5. ~~Người chơi ảo và chat ảo~~ **xong 2026-12-27** (gói 3: `NumberGameGuests` + V901 + master compose).
6. ~~Trang admin: thống kê, chỉnh kết quả, tỉ lệ, công tắc (auto thua ở mục Auto thua).~~ **xong 2026-12-27** (gói 4): "Chỉnh cầu → Number Game 609" (`Platform.Admin/web/src/NumberGame.tsx`) trên bốn đường
   `GET/POST/DELETE /api/admin/games/609/numbergame-{table,preview,best,result}` + ô đọc `game.number_game_admin_table` (V902,
   `SECURITY DEFINER` của `admin_board_reader`). Sáu tab bàn, ba cửa sổ của ván đang chạy, tiền từng cửa theo phân đoạn quyết toán,
   bảng người chơi thật, cầu 60 ván, chọn 1–3 banh cho ván kế kèm thử tiền và nút "Nhà lời nhất" (đúng phép auto thua cân). Phần
   nhà cái giữ được tính bằng `NumberGameRules.SettleSegment` ở server, không phải bản sao luật trong SQL hay trong trang. Auto thua
   nằm ở trang **Auto thua** (609 thêm vào `PORTAL_SUPPORTED`), công tắc ở trang Games.
7. Lịch sử cược và chi tiết ván.

## 12. Câu hỏi cho lead

1. **`session_id` là bí mật** (mục 2.3): đề xuất A — dùng chính session token (`X-TOKEN`) làm `session_id`, kiểm bằng
   `AuthenticateSessionAsync` ở mọi khung socket. B — đúc vé riêng, thêm bảng. **Đề xuất A.**
2. **Mở cả 6 bàn** với nhịp ở mục 3.2, hay mở ít hơn (ví dụ Turbo + Live trước)? **Đề xuất: cả 6** — cùng một đường mã, và hai popup
   lịch sử bắt buộc phải có "Turbo Game".
3. **Ván huỷ-hoàn** hiện ở lịch sử cược là `status "2"` với `amount_win` = tiền cược (mục 4.3), vì client không có trạng thái "hoàn
   tiền". **Đề xuất: đồng ý**; nếu muốn giống Keno (gói Y thêm `"4"`) thì nói, Number Game sẽ chờ cùng gói vá.
4. **RTP 97 %** (mục 1.5), theo câu chạy mặc định của client. Chốt hay đổi?
