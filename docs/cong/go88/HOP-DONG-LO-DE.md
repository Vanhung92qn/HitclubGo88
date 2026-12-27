# Hợp đồng dây — Lô Đề và Lô Đề Siêu Tốc đời B (Go88, Hitclub; lối vào `vgld_1005`, `mn_1005`)

Ngày: 2026-12-14 · Trạng thái: NHÁP — làn Laptop B gửi lead cổng soát (Pha 1). Mã phần 2303: `docs/NHAT-KY.md` 16/12.
Lead đã chốt câu 1 và câu 3 (mục 15); câu 2 chờ chủ.

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Cấu hình và quy ước chung · 3 Lô Đề: REST · 4 Lô Đề: Nuôi số ·
5 Siêu Tốc: REST · 6 Siêu Tốc: socket riêng · 7 Siêu Tốc: MD5 và không lộ · 8 Siêu Tốc: Nuôi số · 9 Chat trên socket mini ·
10 Số dư · 11 Lỗi sẵn của client · 12 So với Sunwin · 13 Hitclub khác gì · 14 Việc phải làm · 15 Câu hỏi cho lead cổng

**Nguồn** (đọc ngày 2026-12-14):
- Go88: repo client, nhánh `portal/go88-m1`, HEAD `b29a73f31`;
- Hitclub: repo client, nhánh `portal/hitclub-m1`, HEAD `d92db989d`;
- backend `main` `503eeb9a`.

Ký hiệu:
- **[ĐỌC]** — người lập mở đúng dòng đó ngày 2026-12-14. Dòng dẫn không gắn ký hiệu là [ĐỌC];
- **[ĐO]** — chạy lệnh hay tính bằng máy; lệnh hoặc kết quả ghi ngay đó;
- **[SUY]** — rút từ dòng đã đọc, chưa kiểm bằng client chạy thật;
- **[ĐỊNH NGHĨA]** — client không quy định; hợp đồng đề xuất, lead cổng duyệt.

Hợp đồng Sunwin của cùng họ: [`../../HOP-DONG-LO-DE.md`](../../HOP-DONG-LO-DE.md) (302, 303). Thiết kế họ `Games.LoDe`:
[`../../THIET-KE-LO-DE.md`](../../THIET-KE-LO-DE.md). So luật hai cổng: [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §24. Socket mini,
phong bì, ping: `HOP-DONG-TAI-XIU.md`; ba token sau đăng nhập: `HOP-DONG-DANG-NHAP.md` §2.7 (cả hai trong thư mục này).

Viết tắt. Gốc `assets/scripts/`; Hitclub cùng đường, trừ `T642` thành `T643`:

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| LC | `T590/LodeController.ts` | SC | `T591/LodeSTController.ts` |
| LRH | `T590/LodeRequestHander.ts` | SRH | `T591/LodeSTRequestHander.ts` |
| LCH | `T590/LodeChatHandler.ts` | SCH | `T591/LodeSTChatHandler.ts` |
| CLC | `T590/ChatLodeController.ts` | SM | `T591/LodeSTMessage.ts` |
| SLL · TLL | `T590/SlotLSCViewLode.ts` · `T590/TableCellLSCLode.ts` | SKQ · TKQ | `T591/SlotKQViewLodeST.ts` · `T591/TableCellKQLodeST.ts` |
| PXN | `T590/PopupXacNhan.ts` | SLS · TLS | `T591/SlotLSCViewLodeST.ts` · `T591/TableCellLSCLodeST.ts` |
| GHM | `T606/GameHTTPManager.ts` | WSM | `T642/WSLodeSTMd5Handle.ts` |
| GCM | `T606/GameConfigManager.ts` | WHB | `T642/WSHandlerBase.ts` |
| TS | `T070/TimeService.ts` | CPM | `T641/CommonPrefabsManager.ts` |

Nuôi số, gốc `assets/subgames/`:

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| NS | `lode/scripts/T590/LDPopupNuoiSo.ts` | NSS | `lodest/scripts/T591/LDPopupNuoiSoST.ts` |
| NSX | `lode/scripts/T590/LDPopupXacNhanNuoiSo.ts` | NSXS | `lodest/scripts/T591/LDPopupXacNhanNuoiSoST.ts` |
| ABU | `lode/scripts/T590/LodeAutoBetUtils.ts` | | |

## 0. Phép đo hai cổng (chạy lại được)

Chạy ở thư mục chứa hai bản checkout client, đặt tên `go88/` và `hitclub/`:

```bash
D="assets/scripts/T590 assets/scripts/T591 assets/subgames/lode assets/subgames/lodest"
diff <(cd go88 && find $D \( -name '*.ts' -o -name '*.js' \) | sort) \
     <(cd hitclub && find $D \( -name '*.ts' -o -name '*.js' \) | sort) && echo "cùng danh sách tệp"
n=0; for f in $(cd go88 && find $D \( -name '*.ts' -o -name '*.js' \)); do n=$((n+1))
  cmp -s <(sed -E 's/T[0-9]{3}/T###/g' "go88/$f") <(sed -E 's/T[0-9]{3}/T###/g' "hitclub/$f") || echo "KHÁC $f"
done; echo "đã so $n tệp"
```

Kết quả ngày 2026-12-14 [ĐO]: cùng danh sách; **64 tệp** (63 `.ts` và `subgames/lode/scripts/T590/LDNuoiSoCalendar.js`), không tệp
nào KHÁC. Hai thư mục `T590`, `T591` mang cùng số ở hai client. ⇒ Mọi dòng dẫn vào bốn thư mục trên đúng cho cả hai cổng, cùng số dòng.
(Lần báo đầu ghi 63 tệp vì chỉ so `.ts`.)

Ngoài bốn thư mục, cùng phép thay `T###` rồi `diff` [ĐO]:
- WSM và WHB (Hitclub `T643/`): không dòng nào khác;
- GHM: khác hai dòng mỗi bên, đều là chú thích của bản vá cổng, ngoài dây;
- GCM: khác nhiều dòng. Khoá `lodeConfig` ở Go88 GCM:1233-1234, Hitclub GCM:1254-1255, cùng nội dung (mục 2.1);
- `T589/LobbyConstants.ts:30, 56`, `MessageCardGameHandler.ts:109` (`T642`/`T643`): cùng dòng, cùng nội dung (grep).

## 1. Luật và quyết định

**Quyết định của chủ** (nguyên văn phiếu làn, chủ chốt 14/12):

> **A21 Lô Đề — "Làm cả hai"**: Nuôi số (Lô Đề tới 6 ngày như 302, Siêu Tốc 1–20 kỳ; mỗi vé trừ tiền lúc đặt, mỗi vé một giao dịch) và MD5
> Siêu Tốc (kết quả rút lúc mở kỳ, admin đặt kết quả cho kỳ kế).

**Ảnh luật trong client: không có** [ĐO]:
- Nút hướng dẫn mini của Siêu Tốc nạp `Help/PopupHelpLodeSTMD5` (CPM:738-739, 803-804). Thư mục `assets/resources/Help/` của cả hai
  client không có prefab này ⇒ bản vá cổng hiện "Không thể kết nối đến máy chủ. Xin Thử lại!" (CPM:814-818). Nút "Luật chơi" trong
  scene Siêu Tốc chỉ phát tiếng bấm (SC:1980-1984).
- Hai scene (`subgames/lode/Lode/Lode.fire`, `subgames/lodest/LodeST/LodeST.fire`) chỉ có chữ giải thích ba bảng thống kê (mục 3.6).
  Chữ hướng dẫn từng loại cược là ô `guide` do server gửi.
- Chữ ràng buộc duy nhất: **"(Nuôi số không bao gồm phiên đang diễn ra)"** (`subgames/lodest/_frompack/PopupXacNhanNuoiSoST.prefab:1711`)
  ⇒ Nuôi số Siêu Tốc bắt đầu từ kỳ **sau** kỳ đang mở (mục 8).

⇒ Loại cược, bảng giải, tỉ lệ: theo bảng đã chốt của họ, [`../../THIET-KE-LO-DE.md`](../../THIET-KE-LO-DE.md) §4.2–§4.3. SO-LUAT §24
đã đối chiếu: cùng bộ mã loại cược ("KHỚP"). Ảnh luật không nói gì nên lead chốt.

**Đính chính SO-LUAT §24**: dòng "Đặt hai bước" ghi `true` là xem trước, `false` là xác nhận — **ngược**. Mã: lần bấm đầu gọi
`callBetLodeConfirm` (LC:743) gửi `confirm: false` (LC:1205-1207), trả lời mở popup xác nhận (LC:1222-1223); nút "Xác nhận" (PXN:42) gọi
`callBetLode` gửi `confirm: true` (LC:1201-1203). Commit này sửa dòng đó.

## 2. Cấu hình và quy ước chung

### 2.1 Profile: khoá `lodeConfig`

Client chép từng khoá con khi có (GCM:1233-1234). Theo `HOP-DONG-DANG-NHAP.md` §1.5, mọi URL nằm trên origin của cổng và chỉ gửi khoá
mà backend phục vụ.

| Khoá con | Client dùng | Cổng gửi |
|---|---|---|
| `urlLode` | gốc REST Lô Đề (LRH:37); mọi đường nối có "/" đầu (LRH:38-52) | `https://<cổng>/<đường>`, **không** "/" cuối [ĐỊNH NGHĨA] |
| `urlLodeSTMd5` | gốc REST Siêu Tốc (SRH:33-44, "/" đầu) | `https://<cổng>/<đường>`, không "/" cuối [ĐỊNH NGHĨA] |
| `urlSocketLodeSTMd5` | client nối **token vào cuối** rồi mở socket (WSM:105-107) | `wss://<cổng>/<đường>?token=` [ĐỊNH NGHĨA] |
| `urlLodeST` | không lệnh nào đọc ngoài GCM [ĐO: grep] | không gửi |
| `broadCastLode`, `broadCastLodeST` | chữ chạy chúc mừng (LC:391-392, SC:525-526) | không gửi |
| `listCuocLodeDisable`, `listCuocLodeSTDisable`, `thongBaoCuocLodeDisable` | khoá tab cược (LC:394, 537; SC:529, 667) | không gửi |
| `lodeMsgBetErrorConvert`, `listLodeMsgBetErrorConvert` | bảng đổi chữ lỗi đặt cược (LRH:240-249) | không gửi: server gửi chữ cuối cùng |

Khoá cấp một `listCSKHLoDe` (chuỗi, phân tách bằng dấu phẩy; GCM:973-978): tên trong danh sách được tô đỏ trong chat (CLC:163, 170).
Mặc định là tên của chủ cũ `["aaaaaaaaas1", "CSKH"]` (GCM:275) ⇒ cổng gửi danh sách tài khoản vận hành của mình [ĐỊNH NGHĨA].

`server_vg.lode.url` (GCM:859) chỉ dùng ở `onPlayWebView` (SC:913-917), hàm không scene Lô Đề nào gắn [ĐO: grep `.fire`] ⇒ không gửi.

### 2.2 Gọi REST (GHM, giống hệt hai cổng)

- **GET** (`sendGetHttpRequest`, GHM:15-57):
  - thành công = HTTP 200–399; thân `JSON.parse` trong `try`, hỏng ⇒ callback nhận `null` (GHM:19-25). Phần lớn callback đọc ngay
    `t.rows`… ⇒ thân hỏng làm treo màn (lỗi JS) [SUY];
  - HTTP ≥ 400 ⇒ chữ cố định "Không thể kết nối đến máy chủ, xin hãy thử lại." (GHM:5, 26-27): **`msg` của server không hiện** ở GET;
  - header `X-TOKEN` chỉ gửi khi tham số thứ tư là `true` (GHM:49-54). Lô Đề và Siêu Tốc gọi với ba tham số ⇒ GET **không** mang header.
- **POST** (GHM:182-241):
  - thành công = HTTP 200–399 **và** thân JSON truthy (GHM:184-192). Thân rỗng hay không phải JSON ⇒ callback không chạy, màn "đang tải"
    không tắt ⇒ POST thành công phải trả object JSON (`{}` cũng được);
  - HTTP ≥ 400 ⇒ hiện `msg`, không có thì `message` của thân (GHM:193-211);
  - Lô Đề và Siêu Tốc gọi với `h = false` ⇒ **không** gửi `X-TOKEN` (LRH:147, SRH:99; GHM:233-238). `Content-Type: application/json`.
- Hết giờ 30 s ⇒ "Kết nối đến máy chủ thất bại!" (GHM:6, 44-47, 228-231).
- Client không gửi lại tự động.

### 2.3 Xác thực

- Mọi đường cần biết người chơi mang **`?token=<token>`** trên URL: `token` của `GamePlayManager`, tức accessToken của socket card
  (`HOP-DONG-DANG-NHAP.md` §2.7). LRH chụp token lúc `init()` (LRH:43-51), trừ lịch sử nối token lúc gọi (LRH:152); SRH cũng vậy
  (SRH:35-43; lịch sử SRH:104). Không đường nào mang header xác thực (mục 2.2).
- Server xác thực `token` như accessToken của socket: login còn sống thì nhận (signature không có hạn riêng, §2.7 đã dẫn).
- 🔴 **Token nằm trên URL** ⇒ access log của các đường này không được ghi chuỗi truy vấn (quy tắc bí mật, CLAUDE.md §1) [ĐỊNH NGHĨA;
  lead cổng giữ nguyên 14/12].
- Socket Siêu Tốc: `token` nằm cuối URL (mục 6.1).

### 2.4 Tiền và giờ

- Tiền trong **REST Lô Đề**: `amount`, `amount_one` gửi lên là **chuỗi nghìn xu (K)**, tối đa 2 chữ số lẻ (`toFixed(2)` rồi bỏ số 0
  thừa, LC:1142-1151) ⇒ server đọc chuỗi như **số thập phân chính xác** rồi nhân 1.000 ra xu nguyên. Mọi số tiền server gửi xuống
  (`min_amount`, `max_amount`, lịch sử) là **xu** (LC:723-726, TLL:34-48).
- 🔴 **Số xu không nguyên ⇒ từ chối ngay ở cửa vào**, không làm tròn (lead cổng chốt 14/12): chuỗi K quá 3 chữ số lẻ ở REST Lô Đề, số
  xu có phần lẻ ở REST Siêu Tốc. Lời từ chối theo quy ước lỗi của từng đường (mục 2.2); chưa ghi gì.
- Tiền trong **REST Siêu Tốc**: client tự nhân 1.000 và gửi **số xu** (SRH:80, 86) — có lỗi số thực, mục 11 (L1).
- Trần client: `maximum = 9e5` K mỗi con (LC:351, SC:397).
- Giờ: client lấy giờ server qua `TimeService` (TS:10 `serverOffset = 25200`, TS:50-51) rồi quy về **giờ treo tường UTC+7**
  (`getTimeNow`, LC:1400-1404). Mọi ô giờ trên dây là giờ Việt Nam.
- Ngày trên dây: `DD-MM-YYYY`, đủ hai chữ số (LC:1405-1418; ABU:9-11).

## 3. Lô Đề: REST (gốc `urlLode`)

### 3.1 Danh sách đường (LRH:36-52)

| Đường | Gọi ở | Thân trả |
|---|---|---|
| `GET /user?token=` | lúc vào (callback LC:1194-1199) | `{rows: {}}`, mục 3.2 |
| `GET /lotte/categories/{bac\|trung\|nam}` | sau `/user`, ba lần (LC:1196-1198) | `{rows: [nhóm]}`, mục 3.3 |
| `GET /lotte/all-provinces` | sau `/user` (LC:1199) | `{rows: [{id, name, region}]}` (LC:2041-2076) |
| `GET /lotte/cities?date=DD-MM-YYYY` | theo ngày đặt / ngày kết quả (LC:789, 793) | `{rows: [đài]}`, mục 3.4 |
| `POST /lotte/order?token=` | xem trước và đặt (LRH:125-149) | mục 3.5 |
| `GET /lotte/results?date=…&city=<id>` | tab kết quả (LRH:98-108) | mục 3.6 |
| `GET /lotte/stats?city_id=<id>&size=50\|100` | tab thống kê (LRH:173-181) | mục 3.6 |
| `GET /user/history?token=<t>&from=10-04-2021&to=31-12-2030&page=N&limit=60` | lịch sử (LRH:150-160) | mục 3.7 |
| `GET /lotte/draw-schedule?token=` | Nuôi số (LRH:193-210, có bộ nhớ đệm) | mục 4 |
| `POST /lotte/auto-order?token=` | Nuôi số (LRH:211-224) | mục 4 |

Có trong `init` nhưng **không ai gọi** [ĐO: grep]: `/lotte/startdate/`, `/lotte/lastdate/` (client tự tính, LC:1419-1440),
`/statistic/hot-number-today` (mang `brand=go88` ở cả Hitclub, LRH:163), `/lotte/auto-orders`, `/user/history/v2` (chỉ dùng khi `/user`
trả `rows.rates`, LRH:117-119) ⇒ không phục vụ.

### 3.2 `/user`

- Thân `{rows: {...}}`; `rows` bắt buộc có (LC:1319 đọc `this.userInfo.rows.rates` không kiểm).
- `rows.rates` (`[{category_id, rate}]`, tỉ lệ riêng theo người) **không gửi** ⇒ client dùng `rate` của danh mục (LC:1318-1322) và lịch
  sử bản v1 (LRH:117-119) [ĐỊNH NGHĨA].
- Số dư **không** lấy từ đây (mục 10).

### 3.3 Danh mục `/lotte/categories/{mien}`

- `rows[]` là nhóm `{type, children[]}`; client chọn con bằng `type` + `code` (`setDanhDeData`, LC:1441-1659).
- Bộ mã `code`: `loto_2so`, `loto_3so`, `de_dau`, `de_dacbiet`, `de_dauduoi`, `3cang`, `dauduoi_dau`, `dauduoi_duoi`, `loxien_2so/3so/4so`
  (dự phòng `da_*`), `lotruot4/8/10`, `da_2so/3so/4so` (nhóm `loda`), `xiuchu_dau/duoi/dauduoi` (nhóm `xiuchu`; Trung dùng chúng trong
  nhóm `3cang`). Cùng bộ với 302 (SO-LUAT §24).
- Ô của mỗi con: `id`, `code`, `name`, `rate` (số), `pay_number`, `guide` (chứa `{{ODDS}}`), `max_number`, `min_amount`, `max_amount`
  (xu).
  - `max_number` = số con **đúng bằng** phải chọn (xiên, trượt; LC:721-722); 0 ⇒ chọn 1–10 con (`T590/LodeInputNumber.ts:108-116`).
  - Chi phí vé = `amount_one × pay_number × n` khi `max_number == 0`, ngược lại `× pay_number` (LC:1146).
- Tab ẩn theo miền (LC:987-1005): Bắc ẩn Lô Đá / Xỉu Chủ / 3 Càng Trung / Đề 3; Trung ẩn Lô Đá / Xỉu Chủ / 3 Càng / Đề 3; Nam ẩn
  3 Càng / Lô Xiên / 3 Càng Trung / Đề 2. Danh mục mỗi miền theo [`../../THIET-KE-LO-DE.md`](../../THIET-KE-LO-DE.md) §4.3.
- `id` của con: duy nhất trên cả ba miền (như `game.lode_category`) [ĐỊNH NGHĨA]. Tên "Đánh đầu đuôi" được client đổi thành
  "Đề đầu đuôi" (LC:629-630; TLL:34).

### 3.4 Đài `/lotte/cities?date=`

- `rows[] {id, name, region ("bac"|"trung"|"nam"), time_release ("HH:MM:SS")}`.
- `time_release` là **giờ chốt sổ** [ĐỊNH NGHĨA]:
  - đồng hồ đếm ngược tới `time_release` của ngày đặt (LC:1031-1033);
  - đặt cho hôm nay khi đã qua `time_release` ⇒ client chặn "Không thể đặt cược sau Hh Mp, vui lòng chọn ngày tiếp theo!" (LC:728-741);
  - giá trị theo lịch 302: Nam 16:00:00, Trung 17:00:00, Bắc 18:00:00 ([`../../THIET-KE-LO-DE.md`](../../THIET-KE-LO-DE.md) §5.2).
- Ngày mặc định do client tự tính (LC:1419-1440): từ **18:05** ngày đặt mặc định là mai, ngày xem kết quả mặc định là hôm nay. Giữa 18:00
  và 18:05 mọi đài hôm nay đã chốt: client báo lỗi khi bấm, vô hại [SUY].
- `id` của đài: **số**, cùng kiểu ở `cities`, `all-provinces` và `draw-schedule` (ABU:14-15 so bằng `===`).

### 3.5 Đặt vé `POST /lotte/order?token=` — hai bước

- Thân (LRH:125-137): `{amount, city_id, category_id, numbers, amount_one, date, region, confirm}`.
  - `amount`, `amount_one`: chuỗi K (mục 2.4); `numbers`: mảng chuỗi số; `date`: `DD-MM-YYYY`.
- `confirm: false` = **xem trước**: server kiểm như đặt thật, **không ghi gì**, trả 200 + `{}`. Client không đọc thân, mở popup xác nhận
  (LC:1205-1207, 1222-1223).
- `confirm: true` = **đặt**: một vé, một giao dịch `Bet` (A21). Client không đọc thân, hiện "Đặt cược thành công!" (LC:1209-1221).
- ⇒ Mọi từ chối là **HTTP ≥ 400 + `{msg}`**, ở cả hai bước. Chữ qua `getMsgBetErrorConvent` (LRH:146, 240-249); profile không gửi bảng
  đổi ⇒ hiện nguyên văn.
- **Công tắc game 302 đóng ⇒ 400 "Trò chơi đang bảo trì" ở CẢ HAI bước**, trước khi cân vé, kể cả khi kỳ vẫn đang mở (lead chốt
  27/12; quy tắc 16). Không đọc được công tắc cũng là đóng. Cùng cửa với Nuôi số, mục 4 [ĐỊNH NGHĨA].
- Server kiểm lại mọi điều client kiểm (LC:717-741), như 302 ([`../../THIET-KE-LO-DE.md`](../../THIET-KE-LO-DE.md) §4.4):
  - đài thuộc miền `region`, có xổ ngày `date`, chưa qua giờ chốt (đồng hồ DB);
  - `date` trong cửa sổ 6 ngày như 302 (A21);
  - danh mục thuộc miền, số con, độ dài số, không trùng;
  - `amount == amount_one × pay_number × n` **đúng từng xu**, lệch ⇒ từ chối (mục 11, L4).
- Chống trùng: client không gửi mã lệnh; chỉ chặn bấm đúp 500 ms (LC:717; PXN:39-40). Mỗi `confirm: true` là một vé mới, khoá chống
  trùng do server sinh [ĐỊNH NGHĨA].

### 3.6 Kết quả và thống kê

- `/lotte/results` → `{rows: {result: {city_id, special, prize1 … prize8}}}`, mỗi giải là chuỗi các số nối bằng "-".
  - Thiếu `rows.result.city_id` ⇒ client hiện "Hiện chưa có kết quả!" (LC:905, 974) ⇒ **chưa có kết quả** thì trả `{rows: {result: null}}`
    với HTTP 200 [ĐỊNH NGHĨA].
  - Khuôn Bắc hay Trung/Nam chọn theo `region` của đài (LC:905); `prize8` rỗng hay thiếu được coi là "" (LC:914-915).
  - Chỉ trả bảng đã khớp hai nguồn, như 302.
- `/lotte/stats` → thân **không** bọc `rows`: `{less[], more[], not[]}`, mỗi mục `{number, count, change}`, tối đa 10 mục (LC:1791-1866).
  Nghĩa theo chữ trong scene `Lode.fire`:
  - `more` / `less`: số về nhiều / ít nhất trong `size` kỳ gần nhất; `count` = số lần về; `change` = chênh với `size` kỳ trước đó
    (dương ⇒ mũi tên lên);
  - `not`: số chưa về; `count` = số kỳ liền gần nhất chưa về.

### 3.7 Lịch sử `/user/history`

- Thân `{rows[], attrs: {last_page, total}}`; client tải **mọi trang** nối tiếp (SLL:58-69).
- Mỗi dòng (TLL:34-48): `id`, `date` (chuỗi hiển thị), `city.name`, `category.name`, `numbers` (chuỗi hiển thị), `amount`, `amount_one`
  (xu), `status`: 0 "Đang chờ", 1 "Thắng" (kèm `amount_win`), 2 "Thua", 3 "Hoàn tiền" (kỳ huỷ; client hiện `amount`; có từ vá L6, gói Y).

## 4. Lô Đề: Nuôi số

Một lệnh đặt cùng một bộ số cho nhiều đài × nhiều ngày. Theo A21: **mỗi vé (một đài, một ngày) là một giao dịch `Bet` riêng, trừ tiền lúc
đặt**; cửa sổ tới 6 ngày như 302.

- Lịch `GET /lotte/draw-schedule?token=` → `{schedule: {SUNDAY … SATURDAY: [{id, name, region}]}, bac_bl: ["DD-MM-YYYY", …]}`
  (NS:283-286; ABU:1-35; `name` đọc ở NS:576-585). `bac_bl` = các ngày miền Bắc **không** xổ (ABU:18, 29). Cửa sổ 6 ngày do server
  kiểm: client không giới hạn khoảng ngày [ĐO: grep NS, `LDNuoiSoCalendar.js`].
- Client tách lệnh **theo miền**, mỗi miền một `POST /lotte/auto-order?token=` (NS:884-894):
  `{from_date, to_date, city_ids[], category_id, numbers[], amount, region}`.
  - `amount` = tiền **một kỳ** của miền đó, chuỗi K = `tiền mỗi con × pay_number × n` (NS:742-748) — `toString()` của số thực, có lỗi
    (mục 11, L2);
  - `category_id` = con cùng `code` ở danh mục của miền đó (NS:784-787).
- Server đặt một vé cho mỗi (đài, ngày) trong khoảng mà đài có xổ, bỏ ngày trong `bac_bl` và đài đã chốt hôm nay (khớp cách client đếm,
  ABU:12-24).
- Trả lời (NSX:88-110): `{total_tickets, succeeded_tickets, failed}`.
  - Client cộng dồn qua các miền, rồi hiện "Nuôi số thành công!" / "Đặt được a/b vé, có c vé lỗi." / `total` = 0 ⇒ "Có lỗi xảy ra,
    vui lòng thử lại".
  - Vé lỗi riêng lẻ (hết số dư giữa chừng, đài đã chốt) ⇒ đếm vào `failed`, HTTP 200 [ĐỊNH NGHĨA].
  - 🔴 **Hai đơn vị "vé"**: ba con số này đếm như **trang** đếm (NS:749-752) — một kỳ của kiểu nhận 1–10 con (Lô, Đề, Đầu Đuôi…)
    là **n vé** theo n con đã ghi; một kỳ của kiểu cố định số con (Xiên, Đá, 3 Càng) là **1 vé**. Sổ cái thì chỉ có **một dòng
    `Bet` cho mỗi (đài, ngày)** dù trang đếm ra bao nhiêu vé. Đừng lấy ba con số này để đối soát số giao dịch [ĐỊNH NGHĨA].
  - `amount` phải chia hết cho `pay_number × số vé một kỳ`; không chia hết ⇒ 400 "Tiền cược mỗi kỳ không chia đều cho số con đã
    ghi, vui lòng đặt lại!" — không bao giờ làm tròn cho vừa (CLAUDE.md §3.2 quy tắc 8) [ĐỊNH NGHĨA].
  - Một vé **không rõ kết quả** (quy tắc 10) ⇒ dừng cả lệnh: HTTP 503 + `{msg}` nói rõ đã đặt được mấy vé ("Đã đặt được N vé, vé
    tiếp theo chưa rõ kết quả. Vui lòng xem lịch sử cược trước khi đặt lại!"); client hiện đúng `msg` đó cả khi 5xx
    (GHM:219-258). Vé đã bán vẫn đứng, và không bao giờ bị bù trừ bằng khoá mới [ĐỊNH NGHĨA].
  - Công tắc game 302 đóng ⇒ 400 "Trò chơi đang bảo trì", **trước khi** cân lệnh (quy tắc 16) [ĐỊNH NGHĨA]. Cùng một cửa với
    `/lotte/order` (`PausedAsync`; lead chốt 27/12): 302 mở sẵn kỳ của cả tuần nên "cho kỳ đang mở chạy nốt" là bán tiếp nhiều
    ngày sau khi admin đã đóng. **Không đọc được công tắc cũng là đóng.** Vé đã bán và việc trả thưởng không đụng.
  - Cả lệnh sai (tham số, quá 6 ngày): HTTP ≥ 400 + `{msg}` — nhưng client dừng chuỗi và khoá nút (mục 11, L3).
- Client gửi các miền **nối tiếp**, cách 0,5 s (NSX:78-87). Không có mã lệnh ⇒ khoá chống trùng của từng vé do server sinh từ lệnh
  [ĐỊNH NGHĨA]; bấm hai lần là hai lệnh (SO-LUAT §24).
- Mã lỗi `LodeAutoBetErrorCode` (`T590/LodeAutoBetTypes.ts:1-13`, có "032" quá số kỳ): **không tệp nào dùng** [ĐO: grep] ⇒ không phải dây.

## 5. Siêu Tốc: REST (gốc `urlLodeSTMd5`)

### 5.1 Danh sách đường (SRH:32-45)

| Đường | Gọi ở | Thân trả |
|---|---|---|
| `GET /categories/` | lúc vào và sau đăng nhập mini (SC:1231, 1488-1492) | mảng nhóm, mục 5.2 |
| `GET /games` | sau danh mục (SC:919-921) | `[{id, name}]`, mục 5.3 |
| `POST /user/bet?token=` | đặt vé (SRH:69-101; PXS:19) | mục 5.4 |
| `GET /user/history?token=<t>&page=N&id=<gameId>&limit=60` | bảng vé và lịch sử (SRH:102-114) | mục 5.5 |
| `GET /games/{id}/results?page=N&type=1..4&size=120` | popup kết quả (SKQ:75, 141) | mục 5.6 |
| `GET /games/{id}/search?code=<mã kỳ>` | tìm kỳ (SKQ:73; SC:3057-3060) | mục 5.6 |
| `GET /games/{id}/stats?size=100\|300` | thống kê (SC:996, 3603, 3668) | như Lô Đề, mục 3.6 |
| `POST /user/pre-bets?token=` | Nuôi số (NSXS:72) | mục 8 |

Không ai gọi [ĐO: grep]: `/user?token=` (SC:553 tự gọi `callBackGetUser(null)`), `/time-left/`, `GET /user/pre-bets` ⇒ không phục vụ.
Mọi GET ở đây không mang token, trừ lịch sử.

### 5.2 Danh mục `/categories/`

- Mảng `[{id, betTypes: [con]}]`, **không** bọc `rows` (SC:919, 3279-3392).
- `id` của nhóm và của con là **số cố định** client tra bằng hằng (SC:32-56):
  - nhóm: 1 Đánh Lô, 2 Lô Xiên, 3 Đầu Đuôi, 4 Đánh Đề, 5 Ba Càng, 6 Lô Trượt;
  - con: 1 Lô 2 số, 2 Lô 3 số (nhóm 1); 3 Xiên 2, 4 Xiên 3, 5 Xiên 4 (nhóm 2); 6 Đầu, 7 Đuôi (nhóm 3); 8 Đề Đầu, 9 Đề Đặc Biệt (nhóm 4);
    10 Ba Càng (nhóm 5); 11 Trượt 4, 12 Trượt 8, 13 Trượt 10 (nhóm 6).
  - Đúng 13 loại khuôn Bắc của 303 ([`../../THIET-KE-LO-DE.md`](../../THIET-KE-LO-DE.md) §4.2) [SUY: ánh xạ theo tên hằng].
- Ô của con (camelCase): `id`, `name`, `rate`, `guide` (`{{ODDS}}`), `payNumber`, `maxSelection`, `minAmount`, `maxAmount` (xu)
  (SC:750-767, 870-891).
  - `maxSelection` cùng nghĩa `max_number` của Lô Đề: số con đúng bằng; 0 ⇒ 1–10 con (`T591/LodeSTInputNumber.ts:13`, `T591/ChonSoST.ts:14-16`).
  - Chi phí vé: như Lô Đề (SC:1180).

### 5.3 Dòng kỳ `/games`

- `[{id, name}]`, `id` = **số phút** mỗi kỳ: chu kỳ = `60 × id` giây (SC:3559). Nuôi số ghi cứng 1, 3, 5 với nhãn "Siêu tốc 1 phút" …
  (NSS:19-28) ⇒ trả đúng ba dòng `id` 1, 3, 5, như 303 (60 / 180 / 300 s).
- `name` = "1 phút", "3 phút", "5 phút" [ĐỊNH NGHĨA]: popup kết quả tự thêm "Siêu tốc " phía trước (SKQ:34-35) và tìm ngược bằng
  `includes(name)` (SC:1073-1079).
- Dòng mặc định là `id` 1 (SC:449); socket nối xong mặc định dòng 1 (SC:3545).

### 5.4 Đặt vé `POST /user/bet?token=`

- Thân (SRH:69-89): `{gameId, betTypeId, categoryId, selectedNumbers: [{number, amount}]}`.
  - `betTypeId` = `id` của con (1–13), `categoryId` = `id` của nhóm (1–6);
  - Xiên, Trượt: **một** mục, `number` = các số nối bằng "-" (SRH:77-81); loại khác: mỗi số một mục;
  - `amount` = tiền **một con**, xu = `1e3 × Number(tiền K)` (mục 11, L1).
- Một bước: popup xác nhận chỉ ở client (SC:870-891, PXS:19). Thành công ⇒ client không đọc thân, hiện "Đặt cược thành công!", tải lại
  bảng vé sau 1, 2, 3, 6, 9 s (SC:1273-1277, 75-76) ⇒ trả `{}` **sau** COMMIT.
- Vé vào kỳ **đang mở** của dòng `gameId`; server nhận tới giờ đóng theo đồng hồ DB như 303 [ĐỊNH NGHĨA]. Client tự khoá 4 s trước giờ đóng
  ("Đã hết thời gian đặt cược!", SC:463, 3090, 3594).
- Server kiểm như mục 3.5. Chi phí = Σ (`amount` × `payNumber`) trên các mục (Xiên, Trượt chỉ có một mục). Từ chối: HTTP ≥ 400 + `{msg}`.

### 5.5 Lịch sử và bảng vé `/user/history?…&id=<gameId>`

- Thân `{records[], page: {last?, size?}}` (SC:1743-1745; SLS:73-79).
- Mỗi bản ghi (SC:1337-1407, 1551-1765; TLS:50-65): `id`, `betId` (số, để xếp), `status` "RUNNING" / "WIN" / "LOSE", `amount` (tổng vé,
  xu), `winAmount`, `roundCode`, `betName`, `betTypeId`, `bets[{number, amount}]` (`amount` một con), `rate`, `time` (lúc đặt),
  `drawTime` (giờ đóng kỳ).
  - `time`, `drawTime` đọc bằng `Date.parse` (SC:1647-1650) ⇒ ISO 8601 **có múi giờ**, vd `2026-12-14T10:05:00+07:00` [ĐỊNH NGHĨA].
  - `roundCode` so với kỳ đang mở bằng **so chuỗi** `>=` (SC:1656-1658) ⇒ mã kỳ phải dài cố định để thứ tự chuỗi = thứ tự thời gian
    (mục 6.2).
- Client tự che vé đã quyết toán của kỳ ≥ kỳ đang mở thành "RUNNING" (SC:1656-1667) — lớp che của client, không thay cho "không lộ" (mục 7).

### 5.6 Kết quả `/games/{id}/results`, `/games/{id}/search`

- Bản ghi kỳ **qua REST** dùng ô `code` (TKQ:62; SC:2033-2039), còn **qua socket** dùng `no` (mục 6) — hai tên cho cùng một mã:
  `{code, result: {special, prize1 … prize7}, md5, origin}` (TKQ:62-99).
  - `result`: khuôn Bắc 27 số, mỗi giải nối bằng "-" (TKQ:87-95).
- `results`: `{records[], page: {last, size}}`. `type` 1 hôm nay, 2 hôm qua, 3 bảy ngày, 4 tháng này (SKQ:50-62).
  - Client chỉ đọc **trang 1** (SKQ:116-117: `last > 1 ? 1 : last`) và lấy `page.size` làm tổng để chia trang (SKQ:121-122)
    ⇒ trả tối đa `size` (120) kỳ mới nhất, `page.last = 1`, `page.size` = số bản ghi trả [ĐỊNH NGHĨA].
- `search`: mảng bản ghi; rỗng ⇒ "Phiên không hợp lệ" (SKQ:92-111). Ô nhập là chữ người gõ (SKQ:189-196) ⇒ server bỏ "#" đầu nếu có
  [ĐỊNH NGHĨA].
- Cả hai chỉ trả kỳ **đã đóng** (mục 7).

## 6. Siêu Tốc: socket riêng

### 6.1 Kết nối

- URL = `urlSocketLodeSTMd5 + token` (WSM:102-108). Server xác thực `token` trong URL như mục 2.3; sai ⇒ đóng socket.
  Phiên hết giữa chừng (đăng xuất, bị khoá) ⇒ lượt quét phiên đóng socket (`LoginSweep`, 26/12).
- Khung là **JSON object** có ô `c`; client gọi `onReceiveLodeSTMd5(c, thân)` (WSM:88-100). Thân không parse được ⇒ bỏ qua.
- Lúc mở, lớp nền gửi khung đăng nhập `cm_login` = **chuỗi rỗng** (WSM:83-87, 108; WHB:250-257) ⇒ server bỏ qua khung rỗng và mọi khung
  không có `c` đã biết.
- 🔴 **Giữ sống**: client không ping; không nhận khung nào trong **35 s** thì client tự đóng và nối lại (WSM:47, 123-127). Dòng 5 phút chỉ có
  hai khung mỗi kỳ ⇒ server gửi khung giữ sống `{"c":0}` mỗi 15 s [ĐỊNH NGHĨA]: mọi khung đều đặt lại bộ đếm (WSM:89-97); `c` 0 không có
  nhánh nào (SC:3529-3539).

### 6.2 Khung (SM:1-6)

| `c` | Chiều | Thân | Client |
|---|---|---|---|
| 100 USER_CONNECTED | server → | `{c, g: {id, name}, cr: {t, no, md5}, lr: [{no, result, md5, origin}]}` | SC:3541-3606 |
| 200 NEW_ROUND | server → | `{c, t, no, md5}` | SC:3636-3670 |
| 201 ROUND_RESULT | server → | `{c, no, result, md5, origin}` | SC:3607-3635 |
| 202 CHANGE_GAME | client → | `{c: 202, gid}` | SCH:60-66 |

- `t` = số giây còn lại của kỳ đang mở; `no` = mã kỳ; `cr` = kỳ đang mở; `lr` = các kỳ đã đóng, **mới nhất trước** (SC:3553-3556, 3586;
  201 được chèn đầu, SC:3634).
  - Client hiện tối đa 5 kỳ của `lr` trong hộp chọn (SC:3661-3664) ⇒ `lr` gửi 5 kỳ [ĐỊNH NGHĨA].
- Mã kỳ `no`: như 303, `yyyyMMdd-kkkk` (ngày nghiệp vụ, `k` đếm từ 0001, đủ 4 chữ số;
  [`../../THIET-KE-LO-DE.md`](../../THIET-KE-LO-DE.md) §5.1). Client tách số sau "-" (SC:3671-3676) và so chuỗi (mục 5.5).
- **100** gửi:
  - ngay sau khi xác thực xong, cho dòng 1 (SC:3545);
  - trả lời mỗi **202**, cho dòng `gid` [SUY: client cập nhật toàn bộ trạng thái ở nhánh `isConnected`, SC:3550-3606].
  Từ lúc đó socket chỉ nhận 200 / 201 của dòng đó [ĐỊNH NGHĨA].
  - Client gửi 202: lần nối đầu khi dòng đã lưu khác 1 (SC:3545-3546), khi đổi dòng (SC:1052), khi trang được focus lại (SC:1450),
    khi đóng popup kết quả (SC:3513) và khi hoạt cảnh kết quả chạy xong (SC:2911-2916).
  - `t = -1` ⇒ client coi như kỳ vừa đóng (SC:3559-3562). Server không gửi −1: kỳ sau mở cùng nhịp với lúc kỳ trước đóng [ĐỊNH NGHĨA].
- **201** gửi lúc kỳ đóng, **sau** khi quyết toán đã COMMIT (quy tắc 19): client mở popup xổ, 1 s một giải, tới giây thứ 8 tải lại bảng vé
  (SC:2900-2918; `onCompleteXoKetQuaPopup`, SC:3046-3055), giây thứ 11 đóng popup rồi gửi 202.
- **200** gửi lúc kỳ mở. Trong lúc popup xổ còn mở, client **bỏ qua** 200 (SC:3535) và lấy trạng thái mới bằng 202 → 100.
- Nhịp một kỳ `P = 60 × id` giây [ĐỊNH NGHĨA, như 303]:

| Mốc | Server | Client |
|---|---|---|
| mở (k) | ghi kỳ k cùng bảng giải đã rút và `md5`; gửi 200 | đếm `t` |
| đóng − 4 s | vẫn nhận vé | "Đã hết thời gian đặt cược!", đóng popup xác nhận (SC:3594, 3075-3091) |
| đóng (k) | chặn vé (đồng hồ DB); quyết toán bằng bảng đã rút; COMMIT; gửi 201 của k; mở k+1, gửi 200 | xổ 11 s, rồi 202 |

## 7. Siêu Tốc: MD5 và không lộ

A21: kết quả rút **lúc mở kỳ**, admin đặt kết quả **cho kỳ kế**. Cam kết ràng buộc kết quả, theo tiền lệ Tài Xỉu MD5 (`HOP-DONG-TAI-XIU-MD5.md`
mục 5) [ĐỊNH NGHĨA chuỗi]:

- `origin` = chuỗi kết quả `#<no>{<27 số>}<key>`:
  - 27 số theo thứ tự ĐB, G1, G2 (2), G3 (6), G4 (4), G5 (6), G6 (3), G7 (4), nối bằng "-";
  - `key`: 32 ký tự `0-9A-Za-z`, sinh bằng RNG mật mã lúc mở.
- `md5` = MD5(`origin`), 32 hex chữ thường. Công bố ở 200 và ở `cr` của 100. Client không tự băm: hiện 25 ký tự đầu (SC:960-961,
  3691-3727; TKQ:96-99), có nút chép cả chuỗi (SC:3677-3690, 3736-3749).
- Lúc mở kỳ, server chọn bảng giải theo thứ tự: lệnh admin đặt cho kỳ đó > RNG mật mã; ghi bảng, `key`, `md5` cùng giao dịch mở kỳ.
  Kỳ đã mở thì bảng **không đổi** nữa ⇒ `origin` của 201 luôn băm ra đúng `md5` đã công bố.
- Admin đặt kết quả cho **kỳ chưa mở** kế tiếp của một dòng; kỳ đã mở thì từ chối. Không có auto thua (mục 15, câu 2: chốt A).
- **Không lộ**: trước 201 của kỳ k, không khung, không đường REST nào mang bảng giải, `origin` hay `key` của kỳ k:
  - 100 chỉ có `cr {t, no, md5}`; `lr` chỉ kỳ đã đóng; 200 chỉ `{t, no, md5}`;
  - `results` và `search` chỉ trả kỳ đã đóng; `search` mã kỳ đang mở hay chưa mở ⇒ mảng rỗng;
  - lịch sử vé: vé của kỳ đang mở luôn "RUNNING", không `winAmount`;
  - kỳ đã rút trước (kỳ đang mở, lệnh admin cho kỳ kế) chỉ nằm trong DB và trang admin.
- Vé Nuôi số của kỳ chưa mở không ảnh hưởng gì: bảng giải rút lúc kỳ mở, sau khi vé đã nằm sẵn.

### 7.1 Trang chỉnh cầu của admin (26/12)

- **Đường** (`AdminLoDeMd5Endpoints.cs`, chỉ superadmin, chỉ ở cổng có game):
  - `GET /api/admin/games/2303/lode-md5?history=1|3|5`: ba dòng, kỳ đang bán (cả bảng giải đã khoá), kỳ kế đã có vé Nuôi số, vé theo từng số,
    lệnh đặt đang chờ, 60 kỳ gần nhất của một dòng;
  - `GET …/lode-md5-draw?stream=&key=`: một kỳ, vé của kỳ đó; `origin` chỉ có khi kỳ đã trả thưởng;
  - `POST …/lode-md5-result` `{stream, special, numbers?, note?}` và `DELETE …?stream=`: đặt, huỷ kết quả kỳ kế. Đăng ký đang mở thì đặt bị từ chối (409).
- **Đặt kết quả**: `special` là 2 số cuối hoặc đủ 5 số giải Đặc Biệt; `numbers` là 26 số còn lại, ô nào bỏ trống thì máy sinh bằng RNG mật mã **ngay lúc đặt**. Mỗi dòng
  một lệnh chờ, lệnh sau thay lệnh trước. Kỳ mở lấy đúng bảng đó, `md5` tính trên bảng đó. Huỷ lệnh thì kỳ kế rút ngẫu nhiên.
- **Tiền trên từng số** (`Games.LoDe.Exposure`): nhà cái được hay mất bao nhiêu nếu hai số cuối của giải Đặc Biệt là số đó (Đề, Đầu, Đuôi), và mỗi nháy Lô phải trả bao nhiêu.
  Lấy từ cùng bảng trả thưởng với lúc trả vé. Xiên, Trượt, Ba Càng tính riêng, không nằm trong ô số.
- **Không lộ thêm gì cho người chơi**: hai hàm đọc V850 chỉ cấp cho vai trò của trang admin.

### 7.2 Ảnh luật của nút "?" (26/12)

- Menu trở về của game mở `lodeST` không kèm đường nào (`T590/InGameBackPopupLode.ts:37`, cả hai cổng) ⇒ popup mặc định `PopupFAQRemote`, ảnh vẽ nguyên cỡ như
  ảnh kiểm tra của Tài Xỉu MD5: 1200×520 ngang, 588×1120 dọc.
- Chữ và số ở `tools/faq-images/lodest.json`; `render.mjs` vẽ, API phát ở `/faq/`. Mỗi con số ghim vào mã bằng `LoDeMd5RulesImageTests`: đổi giá trong mã mà quên vẽ lại thì test đỏ.
- Bật cùng gói X, bản client có FAQ-1 (`SimmsJsonFaq.ReleaseLoadsRemoteImages`, 26/12), như các ảnh luật khác.

## 8. Siêu Tốc: Nuôi số

- `POST /user/pre-bets?token=` (NSS:370-394; NSXS:72):
  `{gameId, betTypeId, categoryId, selectedNumbers: [{number, amount}], sessionsAheadList: [1, 2, …, n]}`, `n` chọn từ 1 tới 20 (NSS:28).
  `selectedNumbers` như mục 5.4 (`amount` xu một con, NSS:374).
- `sessionsAheadList[i] = j` nghĩa là kỳ thứ `j` **sau kỳ đang mở** — theo chữ "(Nuôi số không bao gồm phiên đang diễn ra)" (mục 1).
- Mỗi kỳ một vé, mỗi vé một giao dịch `Bet`, trừ tiền lúc đặt (A21). Kỳ chưa mở phải nhận vé: 303 hiện chỉ có một kỳ mở mỗi dòng (V130),
  nên kỳ tương lai cần được tạo trước hoặc vé chờ gắn mã kỳ (mục 14).
- Trả lời: **mảng**, mỗi phần tử một kỳ theo thứ tự `sessionsAheadList`, `{error?}`; thiếu `error` là thành công (NSXS:74-99). Client
  `filter` thẳng trên thân ⇒ trả object khác mảng là lỗi JS.
  - Mã `error` client hiểu (NSXS:10-23): `ILLEGAL_PARAM`, `EXCEEDED_QUANTITY`, `MAINTENANCE`, `MIN_AMOUNT`, `MAX_AMOUNT`, `INVALID_NUMBER`,
    `INSUFFICIENT_BALANCE`, `TRANSACTION_FAILED`, `SAVE_FAILED`; mã khác ⇒ "Có lỗi xảy ra, vui lòng thử lại".
  - Hiện: "Nuôi số thành công!", hoặc chữ lỗi chung khi mọi kỳ cùng lỗi, hoặc "Đặt được a/b phiên. …" (NSXS:80-97).
  - Lỗi cả lệnh (tham số sai) ⇒ HTTP ≥ 400 + `{msg}`. Như Lô Đề, đường lỗi đi `onLoadErr` của SRH (SRH:180-182), không qua callback
    ⇒ nút "Đặt cược" khoá tới khi đóng popup (NSXS:68-74; mục 11, L3) ⇒ lỗi từng kỳ đi trong mảng, HTTP 200.
- Mỗi phần tử có thể kèm thêm `roundCode` của vé [ĐỊNH NGHĨA]; client không đọc.

## 9. Chat trên socket mini

Chat của cả hai game đi trên **socket mini**, phong bì `["6","MiniGame","<plugin>",{cmd,…}]` (`HOP-DONG-TAI-XIU.md` mục 1), không phải
socket chat riêng như Sunwin.

| Game | Plugin | Client gửi | Client nhận |
|---|---|---|---|
| Lô Đề | `lodeChatPlugin` (LCH:19-55) | 1105 đăng ký (LC:412, 1341, 1378), 1106 huỷ (LC:1397), 1111 `{mgs}` chat (CLC:67) | 1111, 1105, 1112 (LC:1243-1263) |
| Siêu Tốc | `numberGameChatPlugin` (SCH:21-56) | chỉ **1311** `{mgs}` chat (`T591/ChatLodeSTController.ts:67` → SCH:30-36); 1305/1306 có hàm nhưng **không ai gọi** [ĐO: grep] | 1311, 1305 (SC:1316-1333) |

- 1111 / 1311 nhận: `{tst?, c, fu, mgs}`; `c` 0 = người chơi (vàng nếu là mình), khác 0 = hệ thống (đỏ); `tst` trùng lần trước ⇒ bỏ.
- 1105 / 1305: `{cH: [{fu, mgs, iB?, uid?}]}` lịch sử; `iB` khác 0 ⇒ `mgs` là **chuỗi JSON** của một vé (`{money, dai, type, number}`,
  CLC:124-176).
- 1112 (Lô Đề): `{fu, mgs: {money, dai, type, number[]}}` — vé của người khác hiện trong chat (LC:1260-1261, 1267-1299). `money` là chuỗi
  đã định dạng kiểu "30,000" (LC:1309); trang cắt ba ký tự cuối rồi viết "K", nên 18.000 xu đọc ra "18K". Client không bao giờ gửi 1112
  (`sendRequestDatCuoc` không ai gọi) ⇒ **server tự phát**, sau `COMMIT` của mỗi vé thật và cho vé của khách ảo (phiếu 27, quyết định 6).
- `sendTKP` (1007 / 1307) không ai gọi.
- **Server của 302 (27/12)**: `Platform.GameHost/Games/LoDe/Classic/LoDeClassicChat.cs`, phòng của chat live lõi (`game.live_chat`, gid 302).
  1105 trả `cH` = 30 mục mới nhất của phòng — dòng chat và vé, xếp **theo thời gian**, cũ trước; 1106 không trả gì (trang chỉ đọc 1111, 1105,
  1112: LC:1251-1269). Dòng quá 40 ký tự (ô nhập của trang) hoặc rỗng thì bỏ, không báo; số dư dưới 20.000 xu, chat quá nhanh, bị admin khoá
  chat hay không đọc được DB ⇒ popup `[5,{cmd:1,c:1111,mgs}]`. Một vé bán xong (REST mục 3.5 và Nuôi số mục 4) đi tới mọi trang đang nghe
  **sau `COMMIT`**, không bao giờ trước (CLAUDE.md quy tắc 19): vé treo không kể được thì mất dòng chat, không mất vé.
  Dây cũ của Sunwin (`/lode/ws`, `LoDeChatSocket`, `LoDeChatRoom`) đã **xoá hẳn** cùng gói này — không client nào ở đây mở nó.
- **Khách ảo 302 (27/12)**: `LoDeClassicBotChatter` nói trong chính phòng này. Phần lớn lần "hô số" (70%) kèm **vé của chính nó** như 1112
  — đài đang bán, một kiểu danh mục mà miền đó bán cho con vừa hô, giá tính bằng `TicketAdmission.CostOf` như vé thật, không quá 1.000.000 xu.
  Vé khách ảo **không có dòng nào trong bảng** (không xu, không sổ cái): host giữ 30 vé gần nhất trong bộ nhớ để lịch sử 1105 vẫn thấy chúng.
  Mức chat, số khách: trang cài đặt bot, dòng 302.
- **Server của 2303 (27/12)**: client không đăng ký nên server nghe thay. Ai đang mở socket Siêu Tốc (mục 6) thì phiên mini của họ nhận 1305 một
  lần (30 dòng gần nhất) rồi từng 1311; đóng socket là thôi. Mỗi 1311 mang một `tst` riêng vì client bỏ dòng trùng `tst` với dòng trước. Dòng quá
  40 ký tự (ô nhập của client) thì bỏ, không báo, như mọi phòng chat; số dư dưới 20.000 xu thì trả popup `[5,{cmd:1,c:1311,mgs}]`.
  Mã: `Platform.GameHost/Games/LoDe/Md5/LoDeMd5Chat.cs`.
- **Khách ảo 2303 (27/12)**: nói về con đang theo, con vừa trúng hoặc trượt, giải vừa hiện; chỉ nói điều đã hiện cho người chơi, không lặp câu trong
  10 phút. Mỗi dòng tối đa 4 chữ số: client đếm chữ số và âm tiết giống số, từ 7 trở lên thì ẩn dòng và chặn người viết 10 phút
  (`T024/CheckContentChatInvalid.ts:79-127`). Mức chat, số khách: trang cài đặt bot, dòng 2303.
- Plugin `numberGameChatPlugin` là của **cả** Number Game (`T644/NumberGameController.ts:330`, `:358`; `ChatNumberGameController.ts:53`): cùng mã 1305 /
  1311. Server chỉ nhận 1311 của người đang mở trang 2303; game kia làm chat thì phải chia lệnh này theo trang đang mở.
- Định tuyến hai plugin này là việc của socket mini đời B (vùng của làn Phương ngữ, `SocketDialects.cs`).

## 10. Số dư

- Nhãn số dư lấy từ `GamePlayManager.gold`, không lấy từ REST (LC:718; SC:880).
- Sau mỗi vé và mỗi lần quyết toán, server đẩy số dư mới như mọi game đời B: `310` / `317` trên **socket card**
  (`HOP-DONG-TAI-XIU.md` mục 5). Lô Đề vẽ lại nhãn ở cả hai khung (LC:1098-1107) khi cờ `isCanGetREFRESH_MONEY` bật; Siêu Tốc tắt cờ 0,5 s
  lúc mở popup xổ (SC:3615-3618).
- Siêu Tốc gọi `refreshMoneyUI` khi nhận 100 / 200 (SC:3605, 3669).

## 11. Lỗi sẵn của client

| # | Lỗi | Nguồn | Đề xuất |
|---|---|---|---|
| L1 | Siêu Tốc gửi `amount` = `1e3 × Number("2.01")` = `2009.9999999999998` xu. Đo mọi mức 1,00 K → 900.000 K (bước 0,01 tới 10.000 K, thưa hơn sau đó): **20.052 / 1.089.168** mức ra số không nguyên [ĐO: Node] | SRH:80, 86; NSS:374 | vá client `Math.round(1e3 × …)`: đã phát hành 26/12; server từ chối số không nguyên |
| L2 | Nuôi số Lô Đề gửi `amount` = `toString()` của số thực, vd `2.01 × 27` ⇒ `"54.269999999999996"`. Với `pay_number` 18, 27: **55.634 / 199.802** cặp ra quá 2 chữ số lẻ [ĐO: Node] | NS:892 (`getTienMoiKy`, NS:742-748) | vá làm tròn 2 số lẻ: đã vá 26/12, gói Y; server đọc thập phân chính xác, từ chối số xu không nguyên |
| L3 | Nuôi số: HTTP lỗi ⇒ `onLoadErr`, callback không chạy ⇒ nút "Đặt cược" khoá tới khi đóng popup; Lô Đề còn bỏ các miền chưa gửi | NSX:78-87, LRH:211-224; NSXS:68-74, SRH:171-184 | server trả 200 + `failed` cho lỗi từng vé; vá client cho đường lỗi đi tiếp: đã phát hành 26/12 |
| L4 | Gõ **tổng** tiền: client suy tiền mỗi con rồi làm tròn 2 số lẻ nhưng giữ tổng đã gõ ⇒ `amount ≠ amount_one × pay_number × n` (vd tổng 100 K, `pay_number` 27 ⇒ 3,7 K × 27 = 99,9 K) | LC:1160-1190; SC:1194-1215 | server từ chối ở bước xem trước (Lô Đề); vá client tính lại tổng, cả hai game: đã vá 26/12, gói Y |
| L5 | Siêu Tốc không bao giờ gửi 1305 ⇒ không có lịch sử chat, không nhận chat của người khác [SUY: tuỳ server có đẩy không cần đăng ký] | SCH:21-25, 52-56 không ai gọi | hết với 2303 từ 27/12, **không cần vá client**: server nghe thay (mục 9) |
| L6 | Vé hoàn tiền không có trạng thái: Lô Đề chỉ 0/1/2 (TLL:35-48), Siêu Tốc chỉ RUNNING/WIN/LOSE (SC:1342-1362; TLS:51-65) | — | chủ duyệt 26/12: nhãn "Hoàn tiền", đã vá, gói Y. Server gửi sẵn `3` (302) và `"REFUND"` (2303) |
| L7 | Thống kê Lô Đề chọn 50 / 100 kỳ gọi `city_id` 1 cố định thay vì đài đang xem | LC:1789 | vá client dùng đài đang chọn: đã vá 26/12, gói Y |
| L8 | `isIgnoreShowResult` so **số thứ tự trong ngày** của kỳ: đóng popup ở kỳ 1440 lúc gần 0 h rồi ở lại ⇒ cả ngày sau không hiện xổ (vẫn có kết quả ở tab) | SC:3671-3676, 3512 | vá client so cả mã kỳ (câu hỏi 7): đã phát hành 26/12 |
| L9 | Popup kết quả Siêu Tốc chỉ tải trang 1 | SKQ:116-117 | server trả `last = 1` (mục 5.6) |

Vá client của bảng này ghi ở [`VA-CLIENT.md`](VA-CLIENT.md), không build riêng (lead cổng chốt 14/12). L1, L2: server vẫn từ chối số xu không nguyên dù client đã vá (mục 2.4).

## 12. So với Sunwin ([`../../HOP-DONG-LO-DE.md`](../../HOP-DONG-LO-DE.md))

| Điều | Go88 / Hitclub | Sunwin 302 / 303 |
|---|---|---|
| Gốc URL | profile `lodeConfig` (mục 2.1) | get-bid `lodeConfigs` + cấu hình từ xa (Sunwin §1.2) |
| Xác thực | `?token=` trên URL (accessToken của socket), không header | header `Authorization` thô (Sunwin §1.3) |
| Đường | `/lotte/*`, `/user*` (302); `/categories/`, `/games/{id}/*`, `/user/*` (303) | `/cities`, `/categories/{mien}`, `/order`… (Sunwin §3.1); `/game-list`, `/time-left/{gid}`… (§2.1) |
| Lỗi GET | chữ cố định, không đọc `msg` (mục 2.2) | hiện `msg` (Sunwin §1.4) |
| Đặt thành công | thân bỏ qua (cần JSON truthy cho POST) | phải có `msg === "Đánh đề thành công"` |
| Tiền gửi lên | Lô Đề: chuỗi **K**; Siêu Tốc: xu số thực (L1) | chuỗi xu (Sunwin §1.5) |
| Đài | `{id, name, region, time_release}` | `{name, code, region, second_left}` |
| Dòng kỳ Siêu Tốc | `/games` + socket riêng (100/200/201/202) | `/time-left` hỏi định kỳ, cửa sổ quay 18 s (Sunwin §2.3–§2.4) |
| Danh mục Siêu Tốc | mảng, `id` cố định 1–6 / 1–13, ô camelCase | `rows[] {type, name, children[]}` |
| Kết quả Siêu Tốc | rút lúc **mở**, có `md5` / `origin` | rút lúc đóng, không MD5 |
| Nuôi số | có, cả hai game | không |
| Chat | socket mini, plugin `lodeChatPlugin` / `numberGameChatPlugin` | WebSocket chat riêng (`ws_sport_domain`) |
| Live 302 | không có [ĐO: không tệp `T590` nào mở WebSocket] | WS `lodeWsEndpoint` |
| Vinh danh | không có [ĐO: grep] | `/winner-list` |

Giống Sunwin, dẫn về chứ không chép: bảng giải và loại cược (Sunwin §2.12 luật nhập số; thiết kế §4), quy trình 302 hai nguồn kết quả
(thiết kế §5.2), mã kỳ 303 (thiết kế §5.1).

## 13. Hitclub khác gì

Không khác gì trên dây [ĐO, mục 0]. Chỉ khác số dòng trong GCM (`lodeConfig` ở Hitclub GCM:1254-1255, `listCSKHLoDe` mặc định ở Hitclub
GCM:258) và thư mục socket `T643` thay `T642`. Chuỗi `brand=go88` của đường thống kê chết cũng có ở Hitclub (LRH:163).

## 14. Việc phải làm

Server (sau khi lead duyệt hợp đồng; plan Pha 2 riêng, lead duyệt trước khi viết mã):
1. ~~Profile: thêm `lodeConfig` (`urlLode`, `urlLodeSTMd5`, `urlSocketLodeSTMd5`) và `listCSKHLoDe`~~ — **xong 27/12** (chat 27, gói 1):
   `urlLode` = `https://<cổng>/lode`, `listCSKHLoDe` = `"CSKH"`; `SimmsJsonProfile.cs`.
2. ~~REST Lô Đề mục 3 trên các bảng của 302 (`game.lode_*`), xác thực `?token=`; access log không ghi chuỗi truy vấn~~ — **xong 27/12**
   (chat 27, gói 1): `LoDeClassicRest.cs` tám đường, cửa `@genbLoDe` của Caddy, site game không ghi access log. V851 thêm cột
   `game.lode_station.id` (số đài: Bắc 1, Trung 2–15, Nam 16–36, theo thứ tự `ord` của V132) và đổi `code` của danh mục 302 cho khớp bộ
   chữ client tra: Trung `loda_*` → `loxien_*` (nhóm `Lô Xiên`), Trung `3cang_*` → `xiuchu_*` (nhóm `3cang` giữ nguyên), Nam
   `loda_*` → `da_*`. Dây cũ của Sunwin (bảng vàng ảo, socket live, `/winner-list`) đã xoá.
3. Nuôi số Lô Đề mục 4: mỗi vé một giao dịch `Bet`, khoá chống trùng sinh từ lệnh, cửa sổ 6 ngày, lỗi từng vé đếm vào `failed`.
4. REST Siêu Tốc mục 5 và socket mục 6 (giữ sống 15 s, 100 cho dòng 1 rồi theo 202, 201 sau COMMIT).
5. MD5 mục 7: rút lúc mở, `origin` / `md5`, set kết quả kỳ kế. Chốt kiểm "không lộ" có đột biến (CLAUDE.md §4): đột biến gửi bảng giải
   hay `key` ở 100 / 200 / `results` / `search` / lịch sử ⇒ test đỏ.
6. Nuôi số Siêu Tốc mục 8: nhận vé cho kỳ chưa mở (lược đồ: kỳ tương lai hay vé chờ — vướng "một kỳ mở mỗi dòng" của V130).
7. Chat mục 9: `numberGameChatPlugin` của 2303 xong 27/12; `lodeChatPlugin` của 302 chưa.
8. Bảng game: Lô Đề 1005 → 302 (`Classic`); Siêu Tốc MD5 → **2303** (lead chung cấp 14/12; `docs/cong/README.md` §5). Migration của làn
   tạo công tắc 2303 **ĐÓNG**. Tên bản **`Md5`** (lead cổng duyệt 14/12): thư mục con của họ cạnh `Classic` (302) và `SieuToc` (303), vd.
   `Platform.GameHost/Games/LoDe/Md5/`, cùng cách gọi với Tài Xỉu MD5 (`Games/TaiXiu/Md5`, CLAUDE.md §2). Ghi `Md5` (LoDe) vào
   `docs/THUAT-NGU.md` trong commit mã đầu tiên.

Client (ghi `VA-CLIENT.md` của cổng; vá ở nguồn, build lại):
- L1 (`Math.round`), L2 (`toFixed(2)`), L3 (đường lỗi Nuôi số đi tiếp), L4 (tính lại tổng), L5 (đăng ký chat Siêu Tốc), L7 (đài thống kê),
  L8 (so mã kỳ) — kỹ thuật, người chơi không thấy khác. L1, L3, L8 đã phát hành 26/12; L2, L4, L7 ở gói Y; L5 không cần vá (server nghe thay, mục 9);
- L6: chủ duyệt nhãn "Hoàn tiền" 26/12; vá ở gói Y.

Kiểm đầu–cuối trên client thật (CLAUDE.md §4): mỗi đường REST ở mục 3, 5 và mỗi khung 100 / 200 / 201 / 202, chat 1105 / 1111 / 1112 / 1305 /
1311, ở cả Go88 và Hitclub.

## 15. Câu hỏi cho lead cổng

1. **Mã chuẩn — ĐÃ CHỐT** (lead chung cấp 14/12, lead cổng báo): **2303** = Lô Đề Nhanh · bản MD5 đời B, họ của Sunwin 303
   (`lodesieutoc`), khác máy: rút và cam kết lúc mở kỳ. Lô Đề đời B giữ **302** (`Classic`): cùng luật, Nuôi số chỉ là cách đặt nhiều vé.
   Commit này ghi 2303 vào bảng §5 của `docs/cong/README.md` và hàng 52 của bảng game trong `README.md` cổng Go88 (trước ghi `SieuToc`
   303). Tên bản trong mã: **`Md5`** (lead cổng duyệt 14/12; mục 14, việc 8).
2. **Auto thua Siêu Tốc MD5 — ĐÃ CHỐT A** (phiếu đợt 4, 26/12: không có auto thua). Câu hỏi gốc 14/12: Auto thua của 303 chọn bảng xấu nhất theo vé **lúc đóng**
   (thiết kế §20.4); lúc mở chưa có vé.
   - A (đề xuất): bản MD5 không có auto thua, chỉ set kết quả kỳ kế; `md5` luôn khớp.
   - B: cho lái lúc đóng như Tài Xỉu MD5 (`origin` không khớp `md5`).
   A21 chỉ nói "admin đặt kết quả cho kỳ kế" ⇒ A khớp lời chủ hơn. B là luật mới ⇒ chuyển chủ nếu lead muốn.
3. **Tiền lẻ (L1, L2) — ĐÃ CHỐT** (lead cổng 14/12): phương án A. Server từ chối số xu không nguyên ngay ở cửa vào, không làm tròn
   (mục 2.4); vá client ở mục 11. Phương án B (server làm tròn) bị loại: server tự sửa số tiền, trái thiết kế §4.4.
4. **Lỗi cả lệnh Nuôi số Lô Đề (L3).** 4xx + `{msg}` kèm vá client (đề xuất), hay 200 với `total_tickets: 0` (client chỉ hiện "Có lỗi xảy
   ra", không cần vá)?
5. **Chat Siêu Tốc (L5).** Vá client đăng ký 1305 / huỷ 1306 (đề xuất), hay server tự đăng ký phiên mini của người đang nối socket Siêu Tốc?
   → **Lead chốt 27/12**: server tự đăng ký (mục 9).
6. **Vé hoàn tiền (L6).** Hai client không có nhãn. A: vá client thêm nhãn "Hoàn tiền" (người chơi thấy ⇒ chủ duyệt). B: trả trạng thái
   lạ, dòng hiện không nhãn [SUY]. Hoàn tiền chỉ xảy ra khi huỷ kỳ (lỗi không sửa được hay admin ra lệnh).
   → **Chủ chốt A** (26/12): nhãn "Hoàn tiền", số tiền trả lại màu trắng, không dấu. Vá ở gói Y.
7. **L8.** Vá nhỏ, đề xuất làm cùng L1–L7. Đồng ý?
8. **`time_release` = giờ chốt** (16:00 / 17:00 / 18:00) và cửa sổ 6 ngày tính theo ngày xổ (không phải theo `from_date` của Nuôi số):
   đúng ý lead?
