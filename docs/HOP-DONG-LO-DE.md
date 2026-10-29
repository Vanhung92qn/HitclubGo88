# Hợp đồng dây — Lô Đề (gid 302) và Lô Đề Nhanh / Siêu Tốc (gid 303)

Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-10-28** cùng `THIET-KE-LO-DE.md`; đọc từ mã client, chưa bắt gói
(bản gốc `api100.azhkthg1.net/lt-api/` không còn để đo). Bước 3 (2026-10-29) chốt thêm từ mã + scene client: §2.3 (làm tròn, kỳ chưa
mở, `last` ≤ 5), §2.6 (chữ từ chối), §2.8 (`status`/`amount_win`), §2.9 (gán tiêu đề theo vị trí scene), §2.11 (lỗi token, kiểm
phía server, phòng trong bộ nhớ host).

Viết tắt (gốc `Client/assets/`): **LC** `lode/_restored_scripts/r004/LoDeController.ts` · **CA** `lode/…/r006/CallApi.ts` ·
**GHM** `lode/…/r005/GameHTTPManager.ts` · **WSH** `lode/…/r006/WebSocketHandler.ts` · **U3** `lode/…/r009/Utils3.ts` ·
**BH** `lode/…/r000/BettingHistory.ts` · **SC** `lodesieutoc/_restored_scripts/r001/LDSTController.ts` ·
**SCA** `lodesieutoc/…/r002/LDSTCallApi.ts` · **SHM** `lodesieutoc/…/r001/LDSTGameHTTPManager.ts` ·
**SWS** `lodesieutoc/…/r002/LDSTWebSocketHandler.ts` · **SU** `lodesieutoc/…/r001/LDSTUtils.ts` ·
**SBH** `lodesieutoc/…/r000/LDSTBettingHistory.ts` · **SLR** `lodesieutoc/…/r006/LDSTLiveResult.ts`.

## Mục lục
1. Chung cho hai bản (bundle, URL, xác thực, quy ước trả lời, số dư)
2. Lô Đề Nhanh — gid 303
3. Lô Đề — gid 302
4. Lỗi sẵn của client
5. Còn mở — phải kiểm bằng client thật

---

## 1. Chung cho hai bản

### 1.1 Bundle, gid
| gid | Bundle | Lớp gốc | Tên sảnh | Icon (`deploy/client/available-games.json`) |
|---|---|---|---|---|
| 302 | `lode` | `LoDeController` | Lô Đề | dòng 70 `ico_lode` |
| 303 | `lodesieutoc` | `LDSTController` | Lô Đề Nhanh | dòng 69 `ico_lodesieutoc` |

Không theo phong bì Simms (`HOP-DONG-CLIENT-TONG-QUAN.md:101`): mỗi bản có **REST riêng** + **WebSocket chat riêng**
(khung JSON `{command: …}`); bản 302 có thêm **WebSocket "live"** (kết quả đang xổ).

### 1.2 URL — ba nguồn, theo thứ tự client đọc
1. **`endpoints.json`** (build template của client, `Client/_TAI_LIEU/lop-client/build-templates/web-mobile/endpoints.json:118-128`):
   **`lode.RemoteConfigURL`** và **`lodesieutoc.RemoteConfigURL`** dùng thật; các khoá khác bị `parseConfig` ghi đè
   (`lode/…/r001/Config.ts:33-40`, `lodesieutoc/…/r001/LDSTConfig.ts:36-41`) — **trừ `lodesieutoc.LoDeURL`** (e2e 2026-10-29, L9):
   `onLoad` gọi `initConfig()` (chưa chờ) rồi `initDataContents()` ngay (SC:71), nên `/categories`, `/game-list` và `/time-left`
   (SC:568-600) đi bằng `LoDeURL` tĩnh của `endpoints.json` trước khi `parseConfig` kịp thay. Khoá đó phải là `/lodesieutoc`.
   302 kiểm cùng hình dạng ở bước 5.
2. **Cấu hình từ xa** = `GET <RemoteConfigURL>`, thân là **base64 của JSON** (`sendGetHttpRequest(…, true)` ⇒ `atob`,
   GHM:19, CA:38-42, SCA:37-44):

   | Ô | Client dùng làm | Nguồn |
   |---|---|---|
   | `sport_domain` | `BaseURL` — 302: không lời gọi nào dùng; 303: chỉ `get-token` (mã chết, SC:609-611) | Config.ts:35, LDSTConfig.ts:38 |
   | `ws_sport_domain` | URL WebSocket **chat** | Config.ts:38, LDSTConfig.ts:40 |
   | `api_domain` | `RefreshTokenURL = api_domain + "/id?command=refreshToken&refreshToken="` | Config.ts:39, LDSTConfig.ts:41 |

3. **get-bid của sảnh** — `data.config.lodeConfigs` (`lobby/_restored_scripts/r002/BEConfigLoaderView.ts:406-411`), lưu vào
   `GameConfigManager` (`base/_restored_scripts/r000/GameConfigManager.ts:40-46`):

   | Ô | Thành | Dùng ở |
   |---|---|---|
   | `lodeEndpoint` | `LDdomainURL` ⇒ `Config.LoDeURL` (gốc REST 302) | Config.ts:36 |
   | `lodesieutocEndpoint` | `LDSTdomainURL` ⇒ `LDSTConfig.LoDeURL` (gốc REST 303) | LDSTConfig.ts:39 |
   | `lodeWsEndpoint` | `LDLivedomainURL` ⇒ `Config.LodeLiveWS` (WS live 302) | Config.ts:37 |

   🔴 Server hiện **cố ý bỏ** `lodeConfigs` (`backend/src/Platform.Api/ClientConfig/BootWireModels.cs:40`) ⇒ phải thêm, nếu không
   `LoDeURL = ""` và mọi REST đi sai chỗ.

**Dấu "/" kép.** 302 nối `LoDeURL + "user"` và `LoDeURL + "live-schedule"` (không "/", CA:28, 229) nhưng mọi đường khác có "/"
đầu (CA:60-214) ⇒ `lodeEndpoint` phải **kết thúc bằng "/"** và server **gộp "//"** dưới tiền tố của 302. 303 luôn có "/" đầu
(SCA:26-193) ⇒ `lodesieutocEndpoint` **không** có "/" cuối.

### 1.3 Xác thực
- Token = **access token của sảnh** đọc từ `localStorage.user_token` (+ `refresh_token`) lúc vào game
  (`lode/…/r004/GameInfos.ts:23-24`, `lodesieutoc/…/r001/LDSTGameInfos.ts:32-33`); sảnh ghi hai ô này lúc đăng nhập
  (`HOP-DONG-DANG-NHAP.md` mục `user_token`).
- REST: header **`Authorization: <token>` thô, không "Bearer"** (GHM:174, 209; SHM:80, 211-212). Lời gọi không gửi token ở §2.1/§3.1.
- WS chat: mở xong gửi `{"command":"login","accessToken":"<token>"}` (WSH:155-163, SWS:127-135); server trả `{"command":"login"}`
  (chỉ ô `command` được đọc, WSH:95-100, SWS:71-76).
- Gia hạn: `GET <api_domain>/id?command=refreshToken&refreshToken=<rt>` — **lệnh có sẵn** của `/id`
  (`backend/src/Platform.Api/Identity/IdentityEndpoints.cs:71-73`), trả `status 0`, `data.accessToken`.
  - 303 gia hạn **mỗi 900 s** (SC:458) và khi `/user` lỗi (SC:543); 302 chỉ gia hạn khi `initContents` bắt lỗi đúng chữ
    **`"Token Không được xác thực"`** (LC:221) hoặc WS báo lỗi 500 (WSH:109-122).
  - WS lỗi token: 302 đọc `{"command":"error","code":500}` (WSH:110), 303 đọc `{"command":"error","status":500}` (SWS:86) ⇒
    server gửi **cả hai ô** `code` và `status`.
- Access token sống 15 phút (`THIET-KE-SICBO.md` §2.3) ⇒ 302 không tự gia hạn — xem §4 lỗi L1–L3 và vá ở `THIET-KE-LO-DE.md` §12.

### 1.4 Quy ước trả lời REST (cả hai bản)
- Thành công = HTTP **200–399** + thân **JSON hợp lệ** (`JSON.parse` không bọc try ở đường thành công: GHM:149, SHM:18, 53).
- Lỗi = HTTP ≥ 400 với thân JSON **có `msg`** (chuỗi tiếng Việt, client hiện nguyên văn): GHM:157 và SHM:194 gọi `.msg` trên
  `JSON.parse` không bọc ⇒ thân rỗng/không phải JSON làm **promise treo** (popup "đang tải" không tắt). Cấm 401/503 thân rỗng như
  REST cc30 làm.
- Bọc ngoài: hầu hết trả `{ "rows": … }`; client tự gỡ `rows` ở những lời gọi ghi "gỡ `rows`" bên dưới, các lời gọi khác đọc
  cả thân (cần `rows` + `attrs`).
- Mọi tên ô dưới đây **chép đúng hoa thường** — khai báo bằng `[JsonPropertyName]` tường minh (`CLAUDE.md §2`).

### 1.5 Số dư
- `/user` → `rows.balance` (số, xu) + `rows.displayName` (LC:147, 538; SC:214, 540; SC so tên chat ở `LDSTChatItemView.ts:58`).
- Đổi số dư giữa chừng: cả hai nghe khung sảnh Simms `[5, {cmd:310, As:{gold}}]` (LC:752-757, SC:427-432) — tức `310` mà sảnh
  đã đẩy sau mỗi `PlayerBalancesChanged`. Không cần khung riêng.
- Số tiền trên dây là **xu nguyên** (không chia 100 như cc30). `amount`, `amount_one` gửi lên là **chuỗi** số (LC:408-412, SC:159-162).

---

## 2. Lô Đề Nhanh — gid 303

### 2.1 REST (gốc = `lodesieutocEndpoint`)
| Lời gọi | Token | Gỡ `rows` | Nguồn |
|---|---|---|---|
| `GET /user` | có | có | SCA:26-35 |
| `GET /categories` | không | có | SCA:117-126 |
| `GET /game-list` | không | có | SCA:151-160 |
| `GET /time-left/{gid}` | không | có | SCA:161-170 |
| `POST /order/{gid}` | có | `rows` nếu khác null, không thì cả thân | SCA:127-136 |
| `GET /results/{gid}?&limit=&page=` · `GET /results/{gid}?type=<mã kỳ>` | có | không | SCA:90-116 |
| `GET /history/{gid}?&page=&size=` | có | không | SCA:137-150 |
| `GET /analytics/{gid}?limit=` | có | có | SCA:171-183 (client gửi khoá `litmit` vào hàm nhưng URL viết đúng `limit`) |
| `GET /winner-list` | không | không | SCA:184-193 |

`{gid}` ở đây là **id của "game" trong `/game-list`** (dòng kỳ), không phải 303.

### 2.2 `/game-list` → `rows[] {id, name}`
- `id`, `name` đọc ở `LDSTGamePicker.ts:51-57`; `name` hiện nguyên văn và thành `"Siêu tốc " + name` (SC:165). Bấm chọn tra theo
  `name` ⇒ `name` **duy nhất**.
- **Tối đa 3 dòng**: scene có 3 ô chọn, mảng không kiểm biên. Nhãn giữ chỗ trong scene: "1 phút / 3 phút / 5 phút".
- 🔴 **`id` = độ dài kỳ tính bằng giây**: `timer.secondCache = id − 1` (SC:898); đồng hồ về 0 thì đặt lại `secondNum = gameId`
  (`LDSTTimer.ts:77`); mặc định `currentGameID = 60` (SC:292, 422). ⇒ đề xuất `id` ∈ {60, 180, 300} (chờ chốt, thiết kế §15 Q3).

### 2.3 `/time-left/{gid}` → `rows` (SC:732-753)
| Ô | Kiểu | Ý nghĩa / ràng buộc |
|---|---|---|
| `status` | int | **chỉ so với 0**: `0` = đang nhận cược cho `next`; khác 0 = đang quay `current` |
| `timeleft` | int giây | status 0: số giây tới khi `next` đóng (client mở máy quay `next` sau đúng chừng đó, SC:749, gọi lại sau `timeleft + 0,5`, SC:745). Status ≠ 0: số giây còn lại của cửa sổ quay (§2.4) |
| `current` | chuỗi `"YYYYMMDD-NNNN"` | kỳ vừa/đang quay; client so `current.replace("-","")` với `result[].times` |
| `next` | chuỗi `"YYYYMMDD-NNNN"` | kỳ đang nhận cược; hiện ở nhãn, gửi lên làm `times` của vé (SC:163) |
| `last` | chuỗi[] | các kỳ gần đây (ô chọn kỳ ở bảng kết quả); client nối thêm "Xem Tất Cả" (`LDSTResultHistory.ts:91-98`) |
| `result[]` | đối tượng[] | `{times, special, prize1, prize2[] … prize7[]}`; **phải chứa** `current` và mọi kỳ trong `last` (tra không kiểm null, `LDSTResultHistory.ts:106-108`); `result[0]` = kỳ đang quay (SLR:188) |

- Trong `result[]`: `times` **không gạch** (vd `202610281234`); `special` chuỗi **5 chữ số** (5 bóng, mỗi ký tự một bóng, SLR:224-228);
  `prize1` chuỗi; `prize2`…`prize7` là **mảng chuỗi** (đánh chỉ số `[o]`, SLR:190-218). Số ô mỗi giải (scene): G7 4 · G6 3 · G5 6 ·
  G4 4 · G3 6 · G2 2 · G1 1 · ĐB 1 = **27 số, khuôn Miền Bắc**.
- **Server trả (bước 3, `LoDeSieuTocRest.TimeLeftOf`):**
  - `status 1` khi kỳ đã rút mới nhất còn trong cửa sổ quay (`clock < settles_at`); kỳ quá giờ đóng mà chưa rút **không bao giờ**
    là `status 1` (vẫn `0`, `timeleft 0`, `next` = kỳ đó — client hỏi lại mỗi 0,5 s).
  - Không có kỳ mở (công tắc đóng, người lái chưa tới) ⇒ `next` = kỳ mà lịch đang mở lúc này, `timeleft` tới giờ đóng của nó.
  - `timeleft` làm tròn **lên** (client không bao giờ hỏi lại trước lúc đổi trạng thái).
  - `last` = tối đa **5** kỳ đã rút mới nhất (ô chọn kỳ của scene có 6 chỗ, client tự nối "Xem Tất Cả" — `ComboResultSessionPicker`
    6 mục); `current` = `last[0]`, hoặc `""` khi dòng kỳ chưa có kỳ nào được rút (client bọc `try`, SRH:93-103).
  - `result[]` chứa đúng các kỳ của `last`, theo thứ tự đó.

### 2.4 Cửa sổ quay (suy từ hoạt cảnh)
- Client tính `l = clamp(timeleft + 2, 0, 20)` (SC:752 cộng 1, SLR:236 cộng 1). `l > 10` (⇒ `timeleft ≥ 9`) chạy hoạt cảnh đầy
  đủ: giải thường hiện cách 1 s × 8 bước (SLR:257), bóng ĐB rơi sau `l − 10` s (SLR:240); ngược lại hiện ngay và đóng sau `l − 2` s.
- ⇒ cửa sổ quay **~18 s** (`timeleft` ≈ 18 ở lần hỏi đầu). Bộ đếm khoá ô chọn game khi `secondNum ≤ 11` (`LDSTTimer.ts:75`).
- Kết quả đầy đủ có trong `result[0]` ngay từ đầu cửa sổ quay (client tự diễn từng giải). **Tiền** chỉ về ví sau khi cửa sổ quay
  hết (thiết kế §7) — `310` không được lộ kết quả sớm.

### 2.5 `/categories` → `rows[] {type, name, children[]}`
- Client giữ đúng 6 `type`, xếp lại thành nhóm `["loto","loxien","lotruot"]` rồi `["dauduoi","de","3cang"]`; `type` khác bị bỏ
  (SC:572-584). Scene có **đúng 6 nút** nhóm, đánh chỉ số không kiểm (`LDSTModePicker.ts:74-79`) ⇒ trả **đúng 6 nhóm** này.
- `children[]` (1–3 mỗi nhóm, `LDSTModePicker.ts:114-124`): `id` (gửi lên làm `category_id`), `code`, `name` (in hoa làm nhãn),
  `rate` (số; hiện "1 ăn " + rate), `pay_number` (số lô thanh toán), `guide` (SC:798).
- `code` ∈ `loto_2so loto_3so loxien_2so loxien_3so loxien_4so dauduoi_dau dauduoi_duoi de_dau de_dacbiet 3cang lotruot4
  lotruot8 lotruot10` (SU:81-82) — so sau `trim().toLowerCase()`.
- 🔴 **`id` của ba vé trượt phải là 11, 12, 13**: popup lịch sử chọn khuôn "thua" khi `category_id ∈ {11,12,13}` và `numbers_win`
  rỗng (SBH:254) — vé trượt thắng đúng lúc không số nào về. Đề xuất id 1..13 theo đúng thứ tự `code` ở trên.
- `guide`: `{{ODDS}}` được thay bằng `rate`, rồi tách theo `". "` và **đọc phần tử [1] không kiểm** (SC:841-847) ⇒ mỗi `guide` có
  **ít nhất hai câu** nối bằng `". "`.

### 2.6 `POST /order/{gid}`
- Thân (SC:158-164): `{"amount":"<tổng>","category_id":<id>,"numbers":["07","45"],"amount_one":"<tiền mỗi con>",
  "times":"YYYYMMDD-NNNN","token":"<token>"}` + header `Authorization` (SHM:211-212).
- Client tính `amount = amount_one × pay_number × n` với `n` = số con, **trừ** xiên / trượt / đá: `n = 1` (SC:801-808).
  `amount_one` nguyên ≥ **1.000**, tổng ≤ **900.000.000** (SC:374, 805, 822-825). Server kiểm lại cả ba.
- Thành công: client đòi `success` truthy **và** `msg === "Đánh đề thành công"` đúng từng ký tự (SC:183); khác đi thì hiện `msg`
  (SC:194). Không có ô nào khác được đọc.
- **Từ chối (bước 3):** HTTP 4xx, thân `{"success":false,"msg":…}` (đường lỗi POST đọc `msg` không bọc, SHM:194). Chữ: của chính client
  khi nó có — "Vui lòng chọn số!", "Bạn cần chọn N số!", "Bạn chỉ được chọn tối đa N số!" (`LDSTNumberEditBox.ts:114, 116`), "Tiền
  cược tối thiểu cho 1 con là 1,000", "Tổng cược tối đa là 900,000,000", "Số dư trong tài khoản không đủ!" (SC:158, 805, 822) —
  còn lại của server: "Tổng tiền cược không khớp, vui lòng đặt lại!", "Loại cược không hợp lệ!", "Kỳ quay đã đóng, vui lòng đặt kỳ
  tiếp theo!", "Trò chơi đang bảo trì" (công tắc đóng và kỳ không nhận vé), "Dữ liệu không hợp lệ!", 401 "Token Không được xác thực".
  Kết quả không rõ sau 10 s gửi lại cùng mã yêu cầu ⇒ 503 "Chưa rõ kết quả đặt vé, vui lòng xem lịch sử cược trước khi đặt lại!".
- Client **không tự gửi lại** (XHR một lần); bấm hai lần = hai vé (như bản gốc).

### 2.7 `/results/{gid}`
- `?&limit=3&page=N` (`LDSTResultHistoryPopup.ts:94-106`): thân `{rows[], attrs:{total, per_page}}`; dòng `{times, special, prize1,
  prize2 … prize7}` với `prize2..7` là **chuỗi** (tách `"-"` + trim, `LDSTResultHistory.ts:140-181`).
- `?type=YYYYMMDD-NNNN` (`LDSTBettingHistoryRow.ts:109-116`): đọc `rows[0]`; `prize2..7` tách đúng `" - "` (SBH:261-310).
- ⇒ nối các số trong một giải bằng **`" - "`** thì đúng cả hai đường.

### 2.8 `/history/{gid}?&page=N&size=5` → `{rows[], attrs:{last_page}}` (SBH:161-177, `LDSTBettingHistoryRow.ts:77-103`)
| Ô | Kiểu | Ghi chú |
|---|---|---|
| `times` | số/chuỗi, không gạch | client cắt 8 + "-" + phần còn lại |
| `numbers` | chuỗi[] (≤ 10) | giữ dạng chuỗi có số 0 đầu |
| `numbers_win` | chuỗi[] hoặc `[]` | số đã về |
| `category_id`, `category.name` | int, chuỗi | |
| `amount`, `amount_one`, `amount_win` | số | |
| `resultWin` | `{SPECIAL, PRIZE1 … PRIZE7}` | mỗi ô: danh sách **số đầy đủ** của giải đã trúng, nối "," (`LDSTResultNumber.ts:40`); không được null ở đường thắng (SBH:267) |
| `status` | int | `1` "Thắng" (+amount_win) · `2` "Thua" (đỏ) · `3` "Huỷ vé" · khác "Đang chờ" (nút chi tiết tắt) |

**Server trả (bước 3, `LoDeSieuTocRest.HistoryRowOf`):** `status 1` khi vé đã quyết toán nhận về **nhiều hơn** giá vé, `2` khi không;
`3` kỳ bị huỷ; `0` khi kỳ chưa quyết toán. `amount_win` = nhận về − giá vé (âm khi thua: dòng "Thua" in số trần, dòng "Thắng" in "+"
trước nó; bộ cộng dồn bỏ dở của client `getBettingHistoryLiveTime` cũng cộng nó như số ròng có dấu). `numbers_win` = các số của vé đã
về, `resultWin` = các giải chúng về, mỗi ô là **số đầy đủ** nối "," (`LDSTResultNumber.ts:39-44`) — cả hai lấy từ `Settlement` của
họ chạy lại trên bảng giải đã lưu, chỉ khi kỳ đã quyết toán; không bao giờ `null` (SBH:254-319 đọc không kiểm). Vé trượt thắng có
`numbers_win` rỗng ⇒ client mở khuôn "không số nào về" (SBH:254) — đúng nghĩa thắng của vé trượt.

### 2.9 `/analytics/{gid}?limit=100|300` → `rows {longtimes[], inc[], aba[]}`
- Mỗi danh sách hiện ≤ 10 mục `{number, existed, change}` (`LDSTAnalytics.ts:110-121`, `LDSTAnalyticsItem.ts:43-44`); `existed`
  falsy thì hiện `longtimes`. Tiêu đề scene: "Chưa Về" / "Xuất hiện nhiều" / "Xuất hiện ít".
- **Gán tiêu đề ↔ khoá: đã đọc scene (bước 3).** Nút `LongTimes` ở x = −410 nằm dưới "Chưa Về" (x = −410), `Inc` ở x = 0 dưới "Xuất hiện
  nhiều", `Aba` ở x = 410 dưới "Xuất hiện ít" (`lodesieutoc.scene`, panel `Layout`).
- **Nghĩa server chọn** (client chỉ vẽ "N lần" + mũi tên theo dấu `change`): một số = lô (2 số cuối) của **mỗi** giải nó về, như Lô 2
  số trả. `existed` = số lần về trong `limit` kỳ đã hiện mới nhất; `change` = `existed` trừ số lần về trong `limit` kỳ ngay trước đó;
  `longtimes` = số kỳ đã qua (mới nhất trước) trước lần về gần nhất — cả `limit` khi không về lần nào. `aba` bỏ số chưa về lần nào
  (`existed` 0 sẽ hiện ô trống): số đó nằm ở "Chưa Về".

### 2.10 `/winner-list` → `{rows[] {displayName, amount}}` (≤ 10 dòng, `LDSTRankingPanel.ts:54`). Không tham số ⇒ trong ngày nghiệp vụ.

### 2.11 WebSocket chat (URL = `ws_sport_domain` của cấu hình từ xa 303)
| Chiều | Khung | Nguồn |
|---|---|---|
| lên | `{"command":"login","accessToken":…}` | SWS:127-135 |
| lên | `{"command":"fetchChatBox","roomName":"lodesieutoc_new"}` | SWS:136-149 (phòng: SWS:28) |
| lên | `{"command":"chat","roomName":"lodesieutoc_new","message":"{\"chatContent\":\"…\"}"}` | SWS:150-158, `LDSTChatView.ts:152` |
| lên | `{"c":"p","id":<uid>}` mỗi 10 s — **không cần trả lời** (vòng hẹn tự đặt lại, SC:982-994) | SWS:188-196 |
| xuống | `{"command":"login"}` | SWS:71-76 |
| xuống | `{"command":"fetchChatBox","roomName":…,"messages":[{"fromUser","message"}]}` (cũ → mới) | `LDSTChatController.ts:39-53` |
| xuống | `{"command":"chat","roomName":…,"fromUser":…,"message":…}` | `LDSTChatController.ts:56-60` |
| xuống | `{"command":"error","status":500,"code":500}` — token hết hạn | SWS:85-98 |

`message` là **chuỗi JSON** `{"chatContent":"…"}`. Client tự chặn: số dư < 20.000 không chat, ≤ 1 tin/s (`LDSTChatView.ts:148-157`).

**Server (bước 3, `LoDeChatSocket` + `LoDeChatRoom`):**
- URL `wss://<host>/lodesieutoc/ws`; đăng nhập bằng khung đầu (không trong URL), trong 10 s, không thì đóng. Tin chat chỉ xử lý sau đăng nhập,
  đúng phòng `lodesieutoc_new`; ping `{"c":"p"}` không trả lời.
- Token không gắn với login nào còn sống ⇒ khung `{"command":"error","status":500,"code":500}` rồi **đóng socket** — client gia hạn
  token và mở socket mới (`reconnect()` trên socket còn mở không gửi lại `login`, SWS:53). **Cần vá V2**: client đọc `data.assToken`
  (không có) ở đường này. Ở 303, `LDSTGameInfos.access_token` chỉ là biến tĩnh (không ghi localStorage — `LDSTGameInfos.ts:30`):
  hậu quả của L2 là token trong bộ nhớ thành `undefined` tới lần gia hạn định kỳ (≤ 900 s).
- Server kiểm lại như client: số dư chính (đọc sổ cái) ≥ 20.000, ≤ 1 dòng/s/socket, 1–**150** ký tự (EditBox `_maxLength` 150 của
  scene), dòng hiển thị được (`TaiXiuChatCommand.Line`); sai ⇒ bỏ dòng, không trả lời. Dòng được phát cho **mọi** socket trong phòng,
  cả người viết (client không tự hiện dòng của mình). `fetchChatBox` trả 30 dòng gần nhất, cũ → mới.
- Phòng nằm trong **bộ nhớ host** (như chat bàn của Sicbo): không dùng `game.chat_message` — bảng đó chặn 50 ký tự, client cho 150.

### 2.12 Luật nhập số (SU:81-216, `LDSTNumberEditBox.ts:111`, `LDSTNumberPicker.ts:53-69`)
Số là chuỗi có 0 đầu, không trùng, đúng độ dài.

| code | chữ số | ít nhất | nhiều nhất | phải đúng số con |
|---|---|---|---|---|
| `loto_2so` · `de_dau` · `de_dacbiet` | 2 | 1 | 10 | không |
| `loto_3so` · `3cang` | 3 | 1 | 10 | không |
| `loxien_2so/3so/4so` | 2 | 2/3/4 | 2/3/4 | có |
| `dauduoi_dau/duoi` | 1 | 1 | 10 | không |
| `lotruot4/8/10` | 2 | 4/8/10 | 4/8/10 | có |

---

## 3. Lô Đề — gid 302

### 3.1 REST (gốc = `lodeEndpoint`, có "/" cuối; tất cả gửi token)
| Lời gọi | Gỡ `rows` | Client có gọi? | Nguồn |
|---|---|---|---|
| `GET user` | có | có | CA:25-34 |
| `GET /startdate` · `GET /lastdate` | `rows.date` | có | CA:68-86 |
| `GET /cities?date=D-M-YYYY[&region=bac\|trung\|nam]` | có | có | CA:88-105 |
| `GET /categories/{bac\|trung\|nam}` | có | có (ba lần lúc vào) | CA:120-130, LC:175-189 |
| `POST /order` (hai bước, `confirm`) | `rows` nếu khác null | có | CA:144-152 |
| `GET /results?date=&city=` | có | có | CA:107-118 |
| `GET /history?from=&to=&page=&limit=` | không | có | CA:154-167 |
| `GET /winner-list?from=&to=&brand=sun&limit=20` | không | có | CA:169-182 |
| `GET live-schedule` | có | có (mỗi 30 s, LC:744) | CA:226-235 |
| `GET /rates` · `/release?city=` · `/md5?date=` · `/statistic/hot-number-today` | — | **không** (mã chết) | CA:58, 132, 184, 207 |

### 3.2 Ngày
- `startdate` / `lastdate` → `rows.date` chuỗi **`DD-MM-YYYY`** (LC:190-218; ngày đầu tiên còn đặt được / ngày gần nhất có kết quả).
  Lịch đặt cho phép `startdate ≤ ngày ≤ hôm nay + 6` (giới hạn +6 ở client, `ComboDatePicker.ts:50, 142`).
- Tham số `date` gửi lên là **`D-M-YYYY` không đệm 0** (LC:997-1003); `history` gửi `DD-MM-YYYY` (`Utils.formatDate`, U3:311-312;
  BH:139-150); `winner-list` gửi **`YYYY-M-D`** (LC:147; `RankingPopup.ts:36`). Server nhận **mọi** dạng có/không đệm 0.
- Xếp hạng: trước 18:45 giờ máy client lấy ngày hôm qua (LC:147).

### 3.3 `/cities` → `rows[] {name, code, region, second_left}`
- `name` hiện ở ô chọn đài, `code` gửi lên làm `city_code`/`city`, `region` ∈ `"bac" "trung" "nam"` (`ChannelPicker.ts:68-78`;
  LC:303-305; U3:17-18).
- 🔴 `code` **không được chứa "-"**: client tách khoá live và `sessionId` bằng `split("-")` rồi lấy phần cuối (LC:99, 805-806, 811-814).
- `second_left` chuỗi **`"HH:MM:SS"`** — đếm ngược tới giờ xổ của đài đầu danh sách khi gọi kèm `region` (LC:311; `Timer.ts:60-102`
  hiện "Đài X sẽ bắt đầu xổ trong …").
- **Chốt sổ 15 phút trước giờ xổ**: khi đếm ngược còn < 15 phút (hoặc đã quá giờ — đồng hồ quay về 23:xx), client hiện nhãn scene
  `LbTimeoutNote` = *"\*Đã hết thời gian chốt sổ hôm nay. Vé cược sẽ được tính cho ngày hôm sau"* (`Timer.ts:102`;
  `lode/LoDe.scene`, nút `LbTimeoutNote`) — khớp đường `note` + ngày kế của `/order` (§3.5).

### 3.4 `/categories/{mien}` → `rows[] {type, name, children[]}`
- Nút nhóm lấy **`name`** (`ModePicker.ts:88-105`) rồi tra ngược bằng chữ: `name` phải là một trong **"Bao Lô", "Lô Xiên",
  "Đầu Đuôi", "Đánh Đề", "3 Càng", "Lô Trượt", "Lô Đá", "Xỉu Chủ"** (so `trim().toLowerCase()`, U3:30-31).
- Con được chọn **theo chỉ số**, không theo `code` (LC:1052-1175) ⇒ thứ tự `children` là hợp đồng:

  | Nhóm (`type`) | Bắc / Trung | Nam |
  |---|---|---|
  | `loto` | [0] Lô 2 số · [1] Lô 3 số | như Bắc |
  | `loxien` · `loda` · `lotruot` | [0] 2/4 · [1] 3/8 · [2] 4/10 | như Bắc |
  | `dauduoi` | [0] Đầu · [1] Đuôi | như Bắc |
  | `de` | [0] Đề Đầu · [1] Đề Đặc Biệt | **[0] Đầu-Đuôi · [1] Đề Đầu · [2] Đề Đặc Biệt** |
  | `3cang` | Bắc: [0] 3 Càng · Trung: [0] Đầu · [1] Đuôi · [2] Đầu-Đuôi | — (lỗi L5) |
  | `xiuchu` | [0] Đầu · [1] Đuôi · [2] Đầu-Đuôi | như Bắc |

- Mỗi con: `id` (gửi lên `category_id`), `rate`, `pay_number`, `guide` (cùng luật hai câu như §2.5, LC:1358-1366).

### 3.5 `POST /order` — hai bước (LC:383-529)
- Thân: `{"amount":"…","city_code":"…","category_id":…,"numbers":[…],"amount_one":"…","date":"D-M-YYYY","region":"bac|trung|nam",
  "confirm":false}` (LC:407-416).
- **Bước 1 `confirm:false`** — xem trước, không ghi gì. Ô đọc: `date` (`DD-MM-YYYY`), `numbers` (chuỗi nối "-"), `amount_one`,
  `amount`, `remainingTime` (giây còn đặt được; > 0 hiện đếm `m:ss`, về 0 popup tự huỷ), `note` (LC:418-437, `ConfirmBettingPopup.ts:86-103`).
  `note` khác rỗng = ngày đã chọn hết giờ ⇒ client hiện cảnh báo và **đặt lại với `date` của trả lời** (ngày kế) nếu người chơi đồng ý.
- **Bước 2 `confirm:true`** — cùng thân; thành công khi `success` truthy **và** `msg === "Đánh đề thành công"` (LC:500), không thì
  "Đã có lỗi xảy ra, vui lòng thử lại sau!" (LC:518). Server **kiểm lại mọi thứ** ở bước 2 (bước 1 không giữ chỗ).
- Sau khi đặt, client tự gửi vé vào phòng chat `lode_ticket` (LC:506-515; §3.10).

### 3.6 `/results?date=&city=` → `rows.result {special, prize1 … prize8}` (`ResultHistory.ts:50-129`)
- `special` falsy ⇒ khung "chưa có kết quả". `prize1` một số; `prize2..prize8` **chuỗi nối "-"** (không được null khi có `special`).
  `prize8` chỉ hiện khi có (Trung/Nam). Số trong mỗi ô bỏ dấu cách đầu (`ResultItemPrefab.ts:54`).

### 3.7 `/history` → `{rows[], attrs:{last_page}}` (BH:155-190)
| Ô | Ghi chú |
|---|---|
| `date` | hiện nguyên văn; khi xem chi tiết client đổi "/"→"-" rồi gửi làm `date` của `/results` ⇒ đề xuất `DD/MM/YYYY` |
| `city.code`, `city.name`, `city.region` | `region` so **bằng số** với `REGIONS.BAC = 1` (lỗi L6) |
| `category.name`, `numbers` (chuỗi nối "-"), `numbers_win` (mảng, **không được null**) | số về được tô xanh trong `numbers` |
| `amount`, `amount_one`, `amount_win` | |
| `resultWin` | `{SPECIAL, PRIZE1 … PRIZE8}`, như §2.8 |
| `status` | `0` chờ (spinner) · `1` Thắng · `2` Thua · `3` Huỷ vé · khác "Đang chờ" |

### 3.8 `/winner-list` → `{rows[] {rank, displayName, amount, city_name}}` — **≤ 20 dòng** (mảng ô cố định, thừa thì lỗi,
`RankingPopup.ts:44-46`); `amount` không được null (`RankingItem.ts:47-50`); `rank`/`displayName` còn gắn nhãn "[TOP n]" trong chat (LC:153-163).
- Client hỏi từng ngày: `from` = `to` = ngày chọn (`RankingPopup.ts:36-41`; lúc vào game trước 18:45 là hôm qua, LC:147). Top ảo 302
  (`THIET-KE-LO-DE.md` §19) chỉ trộn vào câu trả lời của một ngày.

### 3.9 Live (WS `lodeWsEndpoint`)
- `live-schedule` → `rows.cities[] {sessionId, status}`; `sessionId` kết thúc bằng `-<city_code>`; `status === "RUNNING"` ⇒ client bật
  nút live và mở WS live (LC:98-114).
- WS live: lên `{"command":1}` khi mở, `{"command":2}` mỗi 60 s (WSH:283-296); xuống `{"command":2,"data":"PONG"}` cho ping.
  Khung kết quả: `{"command":<khác 2>,"data":{"YYYYMMDD-<mien>-<city_code>":{"n":"<tên đài>","s":…,"p1":…,…,"p8":…}}}` — mỗi `pN`
  là chuỗi các số nối "," (LC:803-846, 861-871). Thiếu số = ô giữ hoạt cảnh "…" (`LodeResultNumber.ts:54`) ⇒ gửi **dần từng số**.
- Popup live mở 1 s SAU khi socket mở (`initWebSocketLive`, LC:921-928) và gọi `runPreEffect()` xoá mọi ô về "…" (`LodeResultLive.ts:84-88`);
  mỗi lần mở lại (lượt `checkLive` 30 s, LC:901-906) cũng xoá ⇒ server phải **gửi lại bảng đều đặn** (302: mỗi 3 s), không chỉ khi đổi.
  `command 2` với `data` là **đối tượng** ⇒ client đóng-mở lại WS live (LC:804).

### 3.10 WS chat (URL = `ws_sport_domain` của cấu hình từ xa 302)
- Như §2.11 nhưng hai phòng: `"lode"` (chat; `message` = JSON `{chatContent}`) và `"lode_ticket"` (vé; `message` = JSON
  `{ticketContent:{gold, channel, betType, numbers}}`) (`Define2.ts:111`; WSH:101-108, 165-215; `ChatController.ts:57-85`).
- Khung `chat` xuống chỉ xử lý phòng `"lode"` (WSH:107) và `JSON.parse(message)` **không bọc** ⇒ server chỉ phát lại tin hợp lệ.
- Vé `lode_ticket` client chỉ cất, **không bao giờ vẽ** (LC:975-983) ⇒ server không giữ phòng vé: `chat` và `fetchChatBox` của
  `lode_ticket` không được trả lời (2026-10-29, sửa câu "trả `messages: []`": client không chờ trả lời — hàng gửi `addQueue` không đợi,
  WSH:217-225; `onFetchTicket` chỉ xoá rồi thêm thông báo vé, `ChatController.ts:72-79`).
- `fromUser` = tên hiển thị; `"SystemWarning"` hiện màu xanh (`LoDeChatItem.ts:55`). Client chặn chat khi số dư < 20.000.

---

## 4. Lỗi sẵn của client
| # | Lỗi | Nguồn | Xử lý |
|---|---|---|---|
| L1 | 302 không gia hạn token định kỳ ⇒ sau 15 phút mọi REST lỗi | LC (không có `GetTokenInterval`) | vá client (thiết kế §12 V1) |
| L2 | Đường lỗi WS đọc `data.assToken` (không tồn tại) rồi **ghi `"undefined"` vào `localStorage.user_token`** (302) / đăng nhập lại bằng `undefined` mãi (303) | WSH:115, SWS:91 | vá client V2 — 303 ✅ bước 4 (server 303 gửi `error 500` rồi đóng socket khi token đăng nhập bị từ chối); 302 cùng bước 5, server 302 không gửi `error 500` khi chưa vá |
| L3 | 302 sau gia hạn gán `z.access_token = n.data.access_token` (sai tên) — tự lành vì `refresh()` đọc lại localStorage | LC:224 | vá cùng V1 |
| L4 | Nhãn "1 ăn N" của nhóm Đề ở **Nam** lấy con [0]/[1]/[2] khác con thật sự được chọn | LC:1215-1228 vs 1090-1108 | server cho ba con `de` của Nam **cùng `rate`** |
| L5 | Nhóm "3 Càng" ở **Nam** rơi xuống danh sách Lô Trượt (thiếu `return`) | U3:70-74 | catalog Nam **không có** `3cang` |
| L6 | Chi tiết lịch sử so `city.region` với số 1 | BH:169 → `ResultHistory.ts:52` | gửi `city.region` **dạng số** ở `/history` (1/2/3) — kiểm e2e |
| L7 | `getLoDeToken` (303) rỗng, `BaseURL` không dùng | SC:609-611 | bỏ qua |
| L8 | 303 gia hạn token mỗi 900 s **tính từ lúc vào game** (SC:458) — token sảnh mang vào có thể đã cũ, bộ hẹn dừng khi tab ẩn ⇒ token sống 15 phút hết hạn giữa hai lần gia hạn, mọi REST có token trả 401 tới lần kế; lúc gia hạn còn xoá token trước khi có token mới (SCA:79) | SC:458, 523-545; SCA:78-88 | vá client V3 (thiết kế §12): 401 ⇒ gia hạn một lần rồi gửi lại |
| L9 | 303 lần vào đầu sau khi tải trang: `/categories`, `/game-list`, `/time-left` đi tới máy chủ giữ chỗ `khong-cau-hinh.invalid` (CSP chặn) vì `lodesieutoc.LoDeURL` rỗng và các lời gọi đó chạy trước `parseConfig` ⇒ tab trống, không đồng hồ; lần vào sau mới đúng (biến tĩnh đã được ghi) | SC:71, 568-600; `LDSTConfig.ts:26, 39` | vá client #16: `lodesieutoc.LoDeURL` = `/lodesieutoc`. 302: `onLoad` chỉ gọi `initConfig()` (`LoDeController.ts:60`) — kiểm ở bước 5 |
| L10 | Chat 303 không bao giờ nhận dòng mới khi lịch sử phòng lúc vào **ngắn hơn bể 20 dòng** của khung: (a) `onFetchChatBox` chỉ gọi `loadChatHistory` khi có dòng; (b) lượt xếp khung đầu tiên — sau nó mới có `is_loaded_history`, điều `isUpdatable` cần — chờ MỌI dòng của bể hết `IS_DIRTY`, mà một dòng chưa từng hiện (node tắt) không chạy `update()` nên dirty mãi. Hệ cũ luôn có ≥ 20 dòng lịch sử nên không lộ. Dòng mới, kể cả của chính mình, kẹt trong bộ đệm | `LDSTChatController.ts:49, 66-73`; `LDSTChatView.ts:76-112, 115-116`; `LDSTChatItemView.ts:36, 43-52` | vá client #16: (a) luôn gọi `loadChatHistory`, kể cả mảng rỗng; (b) `isDirty` chỉ tính dòng đang hiện. Đo trên client thật: 7 dòng lịch sử, 13 dòng chưa hiện dirty ⇒ thay `isDirty` thì khung tải ngay, dòng chờ về đủ. 302 cùng hình dạng (`lode/…/r000/ChatController.ts:68`) — vá ở bước 5 |

## 5. Còn mở — phải kiểm bằng client thật (e2e)
1. ~~Gán tiêu đề analytics ↔ `longtimes/inc/aba`~~ — đã đọc scene (§2.9). Nghĩa `change` là lựa chọn của server (§2.9), kiểm hiển thị e2e.
2. Số chữ số của `NNNN` trong mã kỳ (client chỉ cắt ở ký tự thứ 8) — đề xuất 4 chữ số, đếm từ 0001 theo ngày nghiệp vụ.
3. Dạng `date` của `/history` 302 (`DD/MM/YYYY`?) và `city.region` dạng số (L6).
4. Số ô mỗi giải ở bảng live 302 (đọc scene `lode/LoDe.scene`) — khuôn Bắc 27 số, Trung/Nam 18 số.
5. ~~Chữ của `timeoutNote`~~ — đã đọc (§3.3): chốt sổ 15 phút trước giờ xổ.
