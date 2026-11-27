# Hợp đồng đăng nhập (P3) — REST `/id`, sảnh sau đăng nhập, hai WebSocket

Nguồn: mã client đã dịch ngược (`Client/assets/**/_restored_scripts/**`, đã đối chiếu với `_reference_original_js` ở mọi
đường nêu dưới đây), `Client/_TAI_LIEU/mock/mock_p7.py` (máy chủ giả từng đưa client thật vào sảnh), và mã server
(`backend/src`). Mâu thuẫn giữa tài liệu này và mã client ⇒ **mã client thắng**, sửa tài liệu ngay.

Viết tắt (dưới `Client/assets/`): **AH** `base/_restored_scripts/r000/AuthenHandler.ts` · **GHN** `base/…/r001/GameHTTPNetwork.ts`
· **GCM** `base/…/r000/GameConfigManager.ts` · **DEF** `base/…/r000/Define.ts` · **LP** `lobby/_restored_scripts/r005/LoginPopup.ts`
· **RP** `lobby/…/r005/RegisterPopup.ts` · **LVC** `lobby/…/r002/LobbyViewController.ts` · **GPM** `lobby/…/r000/GamePlayManager.ts`
· **GNH** `lobby/…/r003/GameNetworkHandler.ts` · **MGNH** `minigame/_restored_scripts/r003/MiniGameNetworkHandler.ts` · **MGNC**
`minigame/…/r002/MiniGameNodeController.ts` · **PP** `base-popup/_restored_scripts/r001/ProfilesPopup.ts`. Số dòng của
LP/RP/LVC/PP/AH là **trước** vá client #1 (repo client `3fa1a6a3`), trừ khi ghi khác.

## 0. Ba điều quyết định thiết kế

1. **Sảnh đã đăng nhập do WebSocket điều khiển.** REST chỉ lưu token rồi mở hai socket. Popup đăng nhập chỉ ẩn khi socket
   sảnh trả `[1,true]` (GPM:462-491 → `onLoggedIn` GPM:635-639); tên, số dư, avatar đến từ `cmd 100` do server đẩy
   (LVC:2046-2163). Không có WebSocket thì đăng nhập "thành công" vẫn quay vòng mãi ⇒ P3 làm lát cắt WS (`LogIn`/`LogOut`/
   `Ping`, `cmd 100/104/310`).
2. **`LogOut` qua socket không phải "người chơi đăng xuất".** Khi tab mở lại, client gửi `[2,"Simms"]` rồi `LogIn` lại
   trên CÙNG socket (GPM:277-288) ⇒ server không thu hồi gì khi nhận `LogOut`, và giữ socket mở. Thu hồi phiên là lệnh
   REST `logout` do vá client #1 thêm.
3. **Tab mở lại không làm mới `?token=` trên URL socket** (LVC:865-901 chỉ làm mới `signature`/`info`) ⇒ `wsToken` không
   là khoá xác thực mà là **mã nhận diện phiên** (ổn định suốt phiên); xác thực socket bằng `signature` trong khung `LogIn`.

## 1. REST `/id` (services.id)

`get-bid` gửi `services.id = https://<origin>/id` (`backend/src/Platform.Api/ClientConfig/ClientConfigEndpoints.cs`).
Mọi phản hồi: **HTTP 200**, `Cache-Control: no-store`, thân **một lớp** `{"status": <số>, "data": {...}}`.

| `status` | Client làm gì | Server dùng cho |
|---|---|---|
| `0` | thành công | — |
| `1` | toast `data.message` (LP:512-530, RP:685-693, LVC:1458-1494) | sai mật khẩu, tên đã có, dữ liệu sai luật, hệ thống bận, quá nhiều yêu cầu, lệnh chưa hỗ trợ |
| `401` | toast (nhánh `else`); **vá client #1**: `loginToken` nhận 401 ⇒ quên token + `IS_LAST_LOGIN_SUCCEED=false` | phiên đã hết (hết hạn, đã đăng xuất, bị thu hồi) |
| `404` | hộp thoại, tách dòng ở `" - "` và `". "` (LP:490-503, LVC:1428-1441) | tài khoản bị khoá |
| `110` / `309` | OTP / popup đổi thương hiệu cũ | **không bao giờ gửi** |
| `500` | GHN:116-120: hiểu là "access token hết hạn" ⇒ gọi `refreshToken` qua `/id` rồi gửi lại | **CẤM ở `/id`** (vòng lặp) |

Lỗi HTTP (khác 200) chỉ ra một toast chung chung ⇒ `/id` không bao giờ trả mã HTTP lỗi, kể cả khi bị giới hạn tần suất
(`status 1`, "Bạn thao tác quá nhiều…"). Thân hỏng / quá 16 KB / sai kiểu ⇒ `status 1` "Chức năng này chưa được hỗ trợ.". `POST`
không mang kiểu JSON — `application/json` hay một kiểu `…+json`, có hay không `; charset=…` (`HttpRequest.HasJsonContentType`;
không kiểu nào trong đó được trình duyệt gửi chéo trang mà không preflight) — ⇒ cũng thế, không lệnh nào chạy: trang của site khác
gửi được `text/plain` hay form mà không cần hỏi trước (yêu cầu "đơn giản", không preflight CORS) — mỗi khách của trang đó từng
đăng ký được một tài khoản do trang chọn, từ địa chỉ của khách, vượt giới hạn đăng ký theo địa chỉ (P4.6 vòng 4). JSON thì phải
preflight, mà server không bao giờ cho. Mọi `POST` `/id` của client đều gửi JSON (`AH.postToId`, GHN).

### 1.1 Lệnh

| Lệnh | Gọi từ | Yêu cầu | Phản hồi thành công |
|---|---|---|---|
| `GET ?command=getTime` | LP:262, RP:560, LVC:833, LVC:937, `ConfirmPasswordPopup.ts:67` | — | `data.message` = mili-giây thời gian server, **chuỗi** (LP:339) |
| `POST login` | **vá #1** AH.doLogin (dữ liệu LP:281-295) | `username` (client đã hạ chữ thường, LP:265), `password`, `deviceId`, `platformId` (số: 5 web mobile, 4 web PC — `GamePlatformManager.ts:61-63`) | **gói đăng nhập** §1.2 |
| `POST register` | **vá #1** AH.doRegister (dữ liệu RP:483-546) | `username`, `password`, `displayName` (cả hai đã hạ chữ thường, RP:409-410), `deviceId`, `platformId`, `affId` (mã mời từ URL trang, `affId`/`aff_id`, RP:522) | **gói đăng nhập** — client vào sảnh ngay (RP:639-681) |
| `POST loginToken` | LVC:956-968 (tải trang), LVC:851-862 (tab mở lại sau ≥ 2 s), `CreateDisplayNamePopup.ts:128` | `refreshToken` (+ `platformId`, `deviceId`, `hash`, `timestamp` — bỏ qua) | gói đăng nhập (client nhận cả một lẫn hai lớp, LVC:1369-1372). **Xoay refresh token**, `wsToken` giữ nguyên |
| `GET ?command=refreshToken&refreshToken=<rt>` | GHN:353-366 khi một phản hồi có thân `status 500` | refresh token trong **query** (⇒ dòng log request bị tắt, §6) | `data.accessToken` — **chỉ** ô này được đọc (GHN:358-361); **không xoay** refresh token (client giữ cái cũ) |
| `POST checkUserByUsernameOnWeb` | RP:199-249 (rời ô tên) | `username` (+ `brand`, `hash` — bỏ qua) | `status 0`, `data {}`; đã có ⇒ `status 1` "Tên đăng nhập đã tồn tại" |
| `POST logout` | **vá #1** PP:330-334 (nút đăng xuất) | `refreshToken` trong thân, access token trong `Authorization` (thô) | `status 0`, `data {}` — thu hồi **cả phiên** |

Ô client gửi mà server bỏ qua: `hash`/`timestamp` (MD5 trên khoá `kUHH2za4EuRjWGPk` nằm sẵn trong
`base/data/prefabs/persistent.prefab` — không bảo vệ gì), `brand`, `bundle`, `os`, `advid`, `sessionId`, `utm*`.

### 1.2 Gói đăng nhập (login, register, loginToken)

```json
{"status":0,"data":{"signature":"sg_…","accessToken":"at_…","refreshToken":"rt_…","wsToken":"ws_…",
 "info":{"username":"…","displayName":"…"}}}
```

| Ô | Client làm gì | Dòng |
|---|---|---|
| `signature` | gửi lại trong mọi khung `LogIn` WebSocket | LP:445; GNH:96-102; MGNH:75-84 |
| `accessToken` | header `Authorization` **thô** (không "Bearer") của mọi REST sau đó; `localStorage.user_token` | GHN:145; LP:472 |
| `refreshToken` | `localStorage.refresh_token`; `loginToken` và `refreshToken` gửi lại | LP:473 |
| `wsToken` | gắn `?token=` vào 14 URL WebSocket. **Không phải JWT** (không dấu chấm) ⇒ `decodeJWT` trả `null`, `email`/`emailVerified` giữ mặc định `""`/`false` (GCM:130-132) — một JWT thiếu `email` chuỗi làm `ProfilesPopup` ném lỗi (`.length`, PP:437-439) | LP:458-471; `StringUtils.ts:10-24` |
| `info` | `JSON.stringify` thành `loginInfo`, gửi trong `LogIn`; chỉ `info.username` được đọc | LP:443-447 |
| `showPopupChangeUsername` / `showPopupChangeBrand` | `1` mở popup của chủ cũ | **không bao giờ gửi** (LP:484-489) |

### 1.3 Luật dữ liệu (server kiểm, dù client đã kiểm)

| Ô | Luật | Lý do / nguồn |
|---|---|---|
| `username` | `^[a-z0-9]{6,20}$` | client: ≥ 6, không khoảng trắng, không dấu (RP:405-481); chỉ chữ và số ⇒ không thể chứa `dealer_` (LVC:1609-1668, MGNH:24-37 đổi hành vi theo tên). Chủ dự án duyệt 2026-10-05 |
| `displayName` | `^[a-z0-9]{6,15}$`, khác `username`, không trùng | câu chữ của chính client: `CreateDisplayNamePopup.ts:96` (mã 203, 206, 207) |
| `password` | 6–30 ký tự ASCII in được, không khoảng trắng, có chữ và số | LP:247-253 từ chối > 30 (tài khoản tạo với mật khẩu dài hơn không bao giờ đăng nhập được); `RegexPasswordUtils.ts:24-30` |
| `affId` | mã mời 8 ký tự `[2-9a-hjkmnp-z]`, không phân biệt hoa thường; sai/không có, hoặc mã của người đang ở **tầng sâu nhất (100)** ⇒ đăng ký **không** người giới thiệu | chuỗi giới thiệu dừng ở 100 tầng (`IdentityRules.MaxReferralDepth`, ràng buộc `ck_player_referral_depth`): chỉ mục GiST của đường dẫn chứa nguyên đường dẫn, ~1.000 tầng là mọi lượt chèn bên dưới hỏng — một chuỗi đăng ký bằng script làm được (soát vòng 1) |

Câu báo lỗi dùng **nguyên văn** của client khi client có: "Tên đăng nhập đã tồn tại" (LVC:1156 **so sánh** đúng chuỗi này),
"Tên hiển thị đã tồn tại!", "Tên hiển thị phải từ 6-15 ký tự và không chứa ký tự đặc biệt!", "Tên hiển thị không được trùng
với tên đăng nhập!", "Mật khẩu phải từ 6 tới 30 ký tự.", "Mật khẩu tối thiểu 6 kí tự gồm chữ và số". Nguồn trong mã:
`backend/src/Platform.Core/Identity/IdentityRules.cs` (`IdentityMessages`).

## 2. Phiên và bốn loại thông tin xác thực

Một **phiên** (`identity.login`) = một lần đăng nhập bằng mật khẩu (hoặc đăng ký) trên một thiết bị. Mọi giá trị dưới đây
là ngẫu nhiên 256 bit (ws: 128 bit), có tiền tố; DB chỉ giữ **SHA-256** (trừ `wsToken` — không phải bí mật).

| | Dạng | Sống | Kiểm ở đâu | Ghi chú |
|---|---|---|---|---|
| `accessToken` | `at_` + 43 | 15 phút | mọi REST sau đăng nhập | hết hạn/sai ⇒ REST đó trả thân `status 500` ⇒ client làm mới rồi gửi lại |
| `refreshToken` | `rt_` + 43 | theo phiên | `loginToken` (xoay), `refreshToken` (không xoay) | dùng lại một RT **đã xoay** quá **60 s** ⇒ thu hồi cả phiên (lý do 2); trong 60 s = hai tab cùng tải lại (cùng một localStorage) ⇒ cấp thêm RT anh em |
| `signature` | `sg_` + 43 | theo phiên; mỗi lần đăng nhập/`loginToken` cấp thêm một, các cái cũ vẫn sống | khung `LogIn` của socket | mỗi tab giữ chữ ký riêng trong bộ nhớ |
| `wsToken` | `ws_` + 22 | theo phiên, **không đổi** khi `loginToken` | trước khi nâng cấp WebSocket (`?token=`) | chỉ lọc kết nối không thuộc phiên nào; từ P4.2 phiên **đã kết thúc** vẫn mở được socket và `LogIn` nói lý do (THIET-KE-P4 §4.5.6) |

Phiên hết khi: bị thu hồi (đăng xuất = lý do 1, RT bị dùng lại = lý do 2, bị thay = lý do 3), **30 ngày** sau lần đăng
nhập bằng mật khẩu, hoặc **7 ngày** không dùng (tải trang, mở lại tab, làm mới token; từ P4.2 cả việc **ngồi trên socket**:
lượt quét ghi `last_used_at` tối đa mỗi giờ cho phiên còn socket đăng nhập). **Mỗi người chơi một phiên sống** (P4.2,
migration V005, chỉ mục duy nhất một phần): đăng nhập bằng mật khẩu thu hồi phiên sống trước đó (lý do 3) trong cùng giao
dịch; các tab cùng trình duyệt dùng chung một phiên qua `localStorage` (D1). Tài khoản bị khoá ⇒ mọi thông tin xác thực của nó vô hiệu
ngay. Phiên chỉ mở trên thông tin còn hiện hành DƯỚI khoá dòng người chơi (P4.6 vòng 8–11, `THIET-KE-P4.md` §4.5.5): mật khẩu
bị đặt lại trong lúc đăng nhập ⇒ "sai mật khẩu", không mở phiên; đổi hai lần trong lúc đó ⇒ "hệ thống bận" (status 1); bị
khoá trong lúc đó ⇒ "bị khoá" — chỉ báo cho người còn giữ mật khẩu hiện hành. Mỗi **tài khoản** nhận tối đa 10 lần đăng nhập không ra mật khẩu trong 15 phút tính từ lần đầu; quá thì bị từ chối tới
hết 15 phút đó, cả khi đúng mật khẩu. Lần thử được đếm **lúc bắt đầu**, trước khi kiểm mật khẩu, nên gửi cùng lúc bao nhiêu cũng
chỉ 10 lần được kiểm (P4.6 vòng 4: trước đó 120 lần gửi cùng lúc đều được kiểm); đúng mật khẩu thì xoá đếm. Tên không có tài
khoản không bị đếm — không có gì để đoán, và tên có hay chưa vốn công khai (form đăng ký hỏi được). Bộ đếm giữ tối đa 1.000.000
tài khoản; đầy thì tài khoản chưa được đếm bị từ chối — phanh không đếm được thì đóng (`SignInThrottle`). Giới hạn theo địa chỉ IP:
120 yêu cầu `/id`/phút, 30 lần đăng ký/giờ. Dọn dẹp (worker, mỗi giờ): access token hết hạn sau 1 ngày, thông tin xác thực
của phiên đã hết sau 7 ngày, bản ghi phiên sau 180 ngày; người chơi không bao giờ bị xoá.

**Giới hạn đã biết (soát đối kháng vòng 1, đã cân nhắc và giữ):**
- Lệnh `refreshToken` nhận cả refresh token **đã xoay** và không xoay (client giữ token cũ trong bộ nhớ, GHN:353-361) ⇒ kẻ
  lấy được một refresh token làm mới access token được tới khi phiên hết (đăng xuất, khoá, 30 ngày, 7 ngày nhàn rỗi); cơ chế
  "dùng lại ⇒ thu hồi" chỉ canh đường `loginToken`. Không vá được ở server mà không phá client.
- Refresh token đi trong query ⇒ dòng log request đã tắt; Caddy không bật log truy cập (`Caddyfile` ghi cảnh báo).
- Client chết đúng lúc giữa "server đã xoay" và "đã lưu token mới" ⇒ lần tải sau gửi token cũ quá 60 s ⇒ phiên bị thu hồi,
  người chơi đăng nhập lại (an toàn — không bao giờ mở thêm quyền).
- Vai trò runtime có `UPDATE (password_hash)` và `DELETE` trên bảng token/phiên cho mọi dòng (cần cho băm lại và dọn dẹp);
  những gì quan trọng (tên, loại, người giới thiệu, đường dẫn, trạng thái, xoá người chơi, kéo dài token) bị chặn và có test.
- Đăng xuất không tới được server (mất mạng đúng lúc) ⇒ client vẫn quên token; phiên trên server tự hết sau 7 ngày nhàn
  rỗi. Không có hàng chờ "đăng xuất treo".
- **Từ P4.2, thu hồi và khoá tới socket đang mở** (điều kiện vào P4 đã đạt): qua bus LISTEN/NOTIFY trong ≤ 1 s, hoặc lượt
  quét mỗi 30 s nếu mọi sự kiện đều mất (khoá bằng SQL của quản trị không phát sự kiện nào). Sự kiện chỉ là gợi ý: DB xác
  nhận trước khi đá. Sảnh nhận `[2,true,R]` (§4.3); zone minigame bị xoá **im lặng**, kể cả chữ ký nó đang nhớ; socket không
  còn zone nào đăng nhập phải `LogIn` lại trong 60 s, không thì bị đóng "no login". Trần 16 socket mỗi đăng nhập (§ giới hạn).
- Đăng xuất gửi refresh token đang lưu (chung mọi tab cùng trình duyệt): hai tài khoản ở hai tab thì đăng xuất một tab thu
  hồi luôn phiên của tab kia — theo thiết kế (một trình duyệt, một bộ token lưu).

**Đăng ký** = MỘT giao dịch DB: người chơi + hai tài khoản sổ (`player_main`, `player_safe`) + xu tặng
(`Identity__SignupGrant` = 10.000.000, khoá chống trùng `signup:<id người chơi>`, từ `coin_issuance`) — qua
`PostgresLedger.PostWithinAsync`. Không bao giờ có người chơi thiếu tài khoản hay thiếu xu tặng, kể cả khi tiến trình
chết giữa chừng hay COMMIT xong mà mất phản hồi (test: `SignUpTests`).

Ý định (intent) của giao dịch đăng ký ghi **mọi thứ nó viết** — tên, tên hiển thị, mã mời, người giới thiệu, băm mật khẩu,
IP, số xu; hai giá trị riêng của từng lần đăng ký (muối của băm mật khẩu, mã mời) khiến kẻ bắt chước gõ y hệt tên vẫn khác: nếu
một id người chơi bị cấp lại (sequence tụt sau khôi phục/chuyển máy), khoá `signup:<id>` đã dùng **không bao giờ** bị đọc thành
"đã áp dụng" — trước vòng soát 1, người đăng ký mới sẽ được đăng nhập vào tài khoản của người đang giữ id đó. Nay sổ cái từ
chối (`IdempotencyConflictException` của **đúng khoá đó**), server ghi log **Critical** và thử id mới (tối đa 3 lần, rồi "hệ
thống bận"); cùng cách cho id đã có dòng tạo bằng đường khác (`player_pkey`) và người giới thiệu trẻ hơn id vừa rút
(`ck_player_referrer_is_older`) — cả hai chỉ xảy ra khi sequence tụt. Xu tặng
tối đa 1.000.000.000/người: `coin_issuance` chỉ nợ được tổng 2^53−1 xu, mức tặng gần trần đó sẽ in hết ở lượt đầu và mọi
lượt sau hỏng.

## 3. REST sau đăng nhập

Mọi lời gọi qua GHN gửi `Authorization: <accessToken>` thô. Server trả **HTTP 200** với thân dưới đây; access token
sai/hết hạn ⇒ `{"status":500,"data":{"message":…}}` (client làm mới qua `/id` rồi gửi lại, tối đa 4 lần, GHN:116-120).

| Lời gọi | Khi nào | Phản hồi (rỗng hợp lệ) | Client đọc |
|---|---|---|---|
| `GET /gw/sa/?command=fetchBanner` | ngay sau `[1,true]` (LVC:1574/1601 → `BannerView.ts:286-301`) | `{"status":0,"data":{"items":[]}}` khi chưa có banner nào đang hiện | `data.items[].{image,url}`; rỗng ⇒ giữ banner mặc định `rs/static/sun_default_banner/banner0.png`. Banner do admin đặt (V530): `docs/HOP-DONG-TAI-KHOAN-SANH.md` §5 |
| `GET /api100/gameapi/public/history/config` | mở popup hồ sơ (PP:466-478) | `{"status":0,"data":{"timeCountDown":0}}` | `data.timeCountDown` (phút) |
| `GET /gw/sa/?command=getTopNews&type=2` | mở hộp thư (tab tin mặc định, `MessagePopup.ts:112-145`) | `{"status":0,"data":{"items":[]}}` | ≤ 20 mục `{title,content,url,createdTime}`; `items` null ⇒ popup không mở |
| `GET /gw/sa/?command=fetchInbox` | tab thư (`MessagePopup.ts:147-180`) | `{"status":0,"data":{"items":[],"unread":0}}` | `unread`, `items[].{sendTime,title,content,sender,id,read}` |

Không ai gọi tự động khác (đã đối chiếu: `event/tasks` tắt vì get-bid `isShowEventPopup:false`; `auth-stream` tắt vì
`enable_popup_phissing/idol:false`; tracking tắt). `readMessage`/`deleteMessage` chỉ có khi có thư ⇒ chưa làm (P8).

## 4. WebSocket

### 4.1 Kết nối

URL tuyệt đối từ get-bid, **không query riêng** (client gắn `?token=` bằng `URLSearchParams`, LP:413-428):
`/ws/cardgame` (sảnh, MessagePack) · `/ws/cardgame-json` (sảnh, JSON, khi trang có `?useCardGameWSJson=true`) ·
`/ws/minigame` · `/ws/minigame-json` (`?useWSJson=true`) — chọn ở `BEConfigLoaderView.ts:327-347`. P3 phục vụ đúng bốn
đường này; các đường khác trong get-bid chỉ mở bên trong game ⇒ 404 tới pha của chúng. Thiếu/sai `?token=`, hoặc không phiên
nào có nó ⇒ **401 trước khi nâng cấp**. Từ P4.2, `wsToken` của phiên **đã kết thúc** vẫn mở được socket: `LogIn` trên đó bị
từ chối kèm lý do (§4.2) — 401 không kết thúc được gì, và client cứ 10 s thử lại một lần, màn che nhấp nháy, không bao giờ
biết vì sao (THIET-KE-P4 C10, §4.5.6). Mỗi **địa chỉ IP có một xô 1.000 lần mở socket, nạp 120 lần mỗi phút**; xô cạn ⇒ **429**
trước cả truy vấn kiểm phiên (`RealtimeOptions.DefaultOpeningsBurst` / `DefaultOpeningsPerMinute`; khoá cấu hình
`Realtime:OpeningsBurst` / `Realtime:OpeningsPerMinute` chỉ staging nâng cho bộ sinh tải). Xô: mọi socket của một địa chỉ mở lại
trong ~12 s sau mỗi lần triển khai `gamehost` — cửa sổ cố định 120 lần/phút trước P4.6 vòng 5 cắt người thứ 61 trở đi của một
địa chỉ cả phút (THIET-KE-P4 §4.7.1). Rộng tay vì nhiều người chơi chung IP sau NAT nhà mạng, và một lần mở bị từ chối lúc tải
trang làm hỏng lần đăng nhập đó — client hiện popup "Có lỗi xảy ra trong quá trình đăng nhập", người chơi phải bấm lại; vòng
nối lại của client chỉ chạy sau khi đã đăng nhập: vá #1 vòng 5, `GamePlayManager.lobbySocketLost` → `loginInterrupted`). Mọi giới hạn
theo địa chỉ (`/id` lẫn `/ws`) gom IPv6 theo **/64** (`ClientAddress.PartitionOf`): một thuê bao có cả một /64. Truy vấn
kiểm phiên lúc mở socket có **5 s**; DB lỗi hoặc chậm hơn ⇒ **503** kèm một dòng log (không còn ngoại lệ thoát ra host).

**Bộ mã: theo TỪNG khung.** Khung nhị phân ⇒ MessagePack, khung văn bản ⇒ JSON; server trả lời bằng **đúng loại khung**
của yêu cầu (client JSON không đọc được khung nhị phân — `binaryType` không đặt ⇒ Blob ⇒ `JSON.parse` hỏng; client có
thể đổi bộ mã giữa chừng vì LVC:1097 xoá query trang). MessagePack của client là `@msgpack/msgpack` ≥ 3.1, tuỳ chọn mặc
định (`MessagePackUtils.ts`, `_chunks_common/Decoder.ts`): một giá trị mỗi khung, khoá map phải là **chuỗi**, int64 thành
Number (mất chính xác > 2^53), `bin` thành Uint8Array, `ext` thành ExtData ⇒ server chỉ phát: nil, bool, số nguyên
|v| ≤ 2^53−1 (dạng gọn nhất), double hữu hạn, chuỗi, mảng, map khoá chuỗi; và chỉ nhận đúng tập đó (`WireCodec.cs`).

### 4.2 Khung client gửi (sảnh: zone `Simms`; minigame: zone `MiniGame`)

| Khung | Khi nào | Server trả |
|---|---|---|
| `[1,"Simms","","",{info,signature,pid,subi:true}]` (`info` là **chuỗi** JSON) | khi mở socket (GNH:46-48, 91-104); lại sau `LogOut` trên cùng socket (GPM:284-287) | §4.3; chữ ký của phiên đã kết thúc ⇒ `[1,false,0,"","","<lý do>"]` — client hiện **chỉ số 5** (GPM:502-509), đặt `IS_LAST_LOGIN_SUCCEED=false` (vá #2: chỉ khi phiên đang lưu là của tab đó), và từ vá #2 một sảnh đang trông như đã đăng nhập về trạng thái đăng xuất. Lý do (D3): bị thay "Tài khoản đã đăng nhập trên thiết bị khác."; đã đăng xuất "Bạn đã đăng xuất. Vui lòng đăng nhập lại."; RT dùng lại "Phiên đăng nhập đã bị thu hồi để bảo vệ tài khoản. Vui lòng đăng nhập lại."; khoá "Tài khoản đã bị khoá."; hết hạn, nhàn rỗi, không có chữ ký đó "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." |
| `[1,"MiniGame","","",{info,signature}]` | khi mở socket minigame; **gửi lại không kèm LogOut** mỗi lần sảnh đăng nhập lại (MGNC:831) | `[1,true]` (idempotent) |
| `[7,"Simms",n,0]` | 5 s sau `[1,true]` rồi 5 s sau mỗi pong; **cả trên socket minigame vẫn là zone `"Simms"`** (MGNH:103-114) | `[6,n]` — **kể cả khi chưa đăng nhập**; không pong trong 5 s ⇒ client nối lại |
| `[2,"Simms"]` | đăng xuất (GPM:385-398) hoặc tab mở lại (đăng nhập lại) | `[2,true,0]`, **giữ socket mở**; không trả ⇒ vòng quay chờ mãi |
| `[6,"Simms","channelPlugin",{cmd:310}]` | `CallRefreshMoney` (quay về sảnh từ game, sự kiện Tài Xỉu) | `[5,{cmd:310,As:{gold,safe}}]` — từ P4.4 là số sảnh **đang hiện**: số vừa đọc, trừ khi một lần đẩy đã hiện số mới hơn (so `entry_seq`, §4.3) |
| `[6,"Simms","channelPlugin",{cmd:300,gid,aid:1}]` | mở danh sách bàn của một game bài (GPM:513-523); chưa có câu trả lời thì hỏi lại mỗi 5 s, mãi mãi (`TableListView.ts:256-265`) | từ P4.4: `[5,{cmd:300,rs:[]}]` — trước P6 chưa game nào có bàn; có câu trả lời là client thôi hỏi (C13) |
| `[6,"Simms","channelPlugin",{cmd:307\|308\|313,gid,aid:1,…}]` | chơi nhanh, tạo bàn, chơi nhanh theo mức cược (GPM:161-203); 307 và 308 dựng màn che **không có hạn chờ** | từ P4.4: `[5,{cmd:<x>,mgs:"Chưa có bàn chơi cho game này."}]` (D3-f): không có `ri` ⇒ client gỡ màn che và hiện `mgs` (`TableViewController.ts:418-441`, C14). P6 thay bằng vào bàn thật |
| `[6,"MiniGame","taixiuPlugin",{cmd:1005}]`, `[6,"MiniGame","lobbyPlugin",{cmd:10001}]` | ngay sau mỗi `[1,true]` minigame | không trả (không có hạn chờ; pha game sau) |
| `[2,"MiniGame"]` | sau khi sảnh đăng xuất | `[2,true,0]` (client bỏ qua) |

**Mọi thứ client bắt socket làm đều có trần** (soát đối kháng vòng 1–2; `SocketSession.cs`, `SocketRegistry.cs`, test
`SocketProtocolTests` — các con số dưới đây được ghim bằng số viết tay trong test).

**Bốn luồng mỗi socket.** Vòng ĐỌC giải mã, kiểm và **tự trả pong** — pong không bao giờ đứng sau việc chờ DB (vòng 1 xử lý tuần
tự: DB chậm > 5 s là client nối lại). Vòng VIỆC xử lý `LogIn`/`LogOut`/`ZonePlugin` lần lượt, đúng thứ tự (LogOut trước LogIn sau
nó). Vòng GHI là nơi duy nhất gửi. Vòng GIÁM SÁT đóng socket quá hạn đăng nhập hoặc khi được yêu cầu, và cắt client không trả lời
khung đóng.

| Trần | Giá trị | Vượt ⇒ |
|---|---|---|
| cỡ khung | **8.192 byte** (khung lớn nhất của client — LogIn — vài trăm byte) | đóng **1009** `MessageTooBig` |
| giải mã | không khoá trùng (cả hai bộ mã); **≤ 64 giá trị mỗi khung** tính cả mảng/map (khoá không tính; LogIn có 10), đếm **trước** khi dựng cây; **≤ 16 tầng vỏ lồng nhau** ở cả hai bộ mã (MessagePack từng cho 17); mọi chuỗi và khoá phải là UTF-16 hợp lệ ở JSON và UTF-8 hợp lệ ở MessagePack (vòng 2: surrogate lẻ từng ném ra khỏi endpoint; vòng 3: MessagePack từng nuốt UTF-8 hỏng thành U+FFFD); số nguyên và số thực trong ±(2^53−1), số thực hữu hạn — cả hai bộ mã | đóng **1007** `InvalidPayloadData` |
| hình khung | phải là `[type số, zone chuỗi, …]` | đóng **1007** |
| nhịp khung | 40 khung một lúc, sau đó 10 khung/giây (client ping 5 s/lần) | đóng **1008** "too many frames" |
| hàng chờ việc | 16 khung chờ việc DB của khung trước; khung zone (loại 6) chỉ được chiếm **8** chỗ — chỗ còn lại dành cho `LogOut`/`LogIn` của một lần hồi phục (vòng 4: sau `LogIn` đang chờ DB, bảng danh sách bàn hỏi 5 s/lần và lần thứ 17 đóng socket; từ P4.4 lệnh `300` được trả lời và gộp, nên không lấp hàng nữa). Việc đẩy của server (P4.4: số dư `310`, chữ chạy `104`): mỗi loại một việc chờ cho mỗi phiên sảnh, việc đó lấy giá trị mới nhất lúc tới lượt — thường **2** chỗ; `LogIn` sảnh lần nữa khi chưa `LogOut` thì thoáng chốc thêm một việc số dư của phiên cũ. Mỗi lần đá phiên (bus, lượt quét, bia mộ) cũng chiếm một chỗ. Hàng đầy thì việc đẩy bị bỏ (đếm `dropped`), lần đá thì đóng socket — phiên đã hết, đóng là đúng (P4.6 vòng 4) | khung zone tới lúc hàng **đã có 8 khung bất kỳ** đang chờ (kể cả một `LogIn` chưa được lấy ra) ⇒ **bỏ, không trả** (`cmd 310` bị bỏ không bị tính là đang chờ); `LogIn`/`LogOut` tràn ⇒ đóng **1008** "too many requests" |
| `LogIn` đọc DB | 10 một lúc, sau đó 1 mỗi 5 s. **Minigame** gửi lại `LogIn` với đúng chữ ký socket đang giữ (mỗi lần sảnh đăng nhập lại, mỗi lần quay lại tab — MGNC:831, `CCMiniGameRoot.ts:57-60`) ⇒ trả `[1,true]` **từ bộ nhớ**, không tốn gì; tới lúc một `LogIn` minigame **cùng chữ ký** còn đang xếp hàng/chờ DB ⇒ **gộp** vào nó (không xếp thêm, câu trả lời của cái đang chờ là câu trả lời chung — vòng 5: quay lại tab nhiều lần lúc DB chậm làm đầy hàng ⇒ 1008); một `LogOut` minigame chen giữa thì `LogIn` sau nó là lần đăng nhập mới, không gộp (vòng 6); dấu "đang chờ" được gỡ **trước** khi câu trả lời xếp hàng — client gửi lại ngay khi có câu trả lời thì vẫn được trả lời (vòng 6, CI bắt được) | đóng **1008** "too many requests" |
| DB của `LogIn` | **mỗi truy vấn** ≤ **5 s** (chữ ký, rồi số dư — từ P4.4 **một** truy vấn đọc số dư chính và két trong cùng một ảnh chụp, kèm `entry_seq` của mỗi tài khoản; mỗi truy vấn hạn riêng — vòng 4: một hạn 5 s chung cho mọi truy vấn thì DB trả mỗi truy vấn 2 s không bao giờ xong); DB lỗi tạm thời (hết giờ, từ chối kết nối, đang khởi động 57P03, tắt 57P01, hết kết nối 53300…) hoặc không trả ⇒ thử lại (nghỉ 0,5–1–2–4–8–8… s) **cho tới khi DB trả lời**, pong vẫn trả trong lúc chờ. Không bao giờ trả khung "bận": `[1,false,…]` làm client quên mình đã đăng nhập (GPM:515-530: cờ `"false"`, thôi nối lại), và server không phân biệt được trang có vòng ping (nối lại, quay lại tab — luôn trên socket MỚI) với lần đăng nhập đầu (soát vòng 3: vòng 2 vẫn đá người chơi ra sau một sự cố DB dài) | quá **10 phút** (DB sập thật; bỏ cuộc ở lần hỏng đầu tiên khi đã chờ ĐỦ 10 phút — vòng 6: trước đó bỏ sớm tới 8 s) ⇒ đóng **1013**; lỗi KHÔNG tạm thời (lỗi lập trình, người chơi thiếu tài khoản sổ, thiếu bảng 42P01, sai mật khẩu DB 28P01) ⇒ đóng **1011** ngay, không thử lại. Phiên đang có của zone **giữ nguyên** |
| `cmd 310` | gộp: tối đa 1 cái chờ, cái tới thêm gộp vào; 10 một lúc, sau đó 1/giây; DB ≤ 5 s mỗi truy vấn | **bỏ qua, không trả** (nhãn giữ số cũ) — không bao giờ đóng: client gửi 310 sau mỗi vòng quay mini-slot, mỗi cược Tài Xỉu, mỗi lần mở game (soát vòng 2) |
| `cmd 300` / `307` / `308` / `313` (P4.4) | gộp từng lệnh (tối đa 1 cái chờ); **chung một ngân sách**: 10 một lúc, sau đó 1/giây (`LobbyQuery`, THIET-KE-P4 §4.2) | **bỏ qua, không trả** — không bao giờ đóng. Client thật không chạm trần ở P4: danh sách bàn hỏi một lần khi mở game, chơi nhanh dựng màn che chặn lần bấm sau, chưa có ô bàn nào. P6 tách ngân sách của `307`/`308`/`313` khỏi `300` và trả lời có `mgs` ở mọi nhánh (THIET-KE-P4 §4.11, P4.6 vòng 3) |
| socket mỗi đăng nhập | **16** socket (sảnh + minigame mỗi tab), tính theo **phiên đã xác thực** (`LoginId`), không theo `wsToken` lúc mở — handle không bí mật, ai có nó cũng từng trục xuất được socket của người chơi; socket mở cho tài khoản trước rồi đăng nhập tài khoản sau được tính đúng tài khoản sau (soát vòng 3). Mỗi socket giữ **một chỗ** dưới phiên nó xác thực gần nhất, từ `LogIn` thành công đầu tiên tới khi nó đóng hoặc xác thực sang phiên khác — `LogOut` và `LogIn` bị từ chối **không** trả chỗ (P4.6 vòng 2: trước đó chỉ zone đang đăng nhập mới được đếm, một socket đăng nhập rồi đăng xuất liên tục chỉ giữ chỗ trong chớp mắt ⇒ một tài khoản giữ được bao nhiêu socket cũng được, lấp trần socket của máy). Vượt ⇒ socket **cũ nhất** bị đóng, dù đang đăng nhập hay không — không từ chối cái mới: đổi mạng di động để lại socket chết tới ~40 s. Socket chưa đăng nhập không có chỗ: chỉ bị chặn bởi hạn đăng nhập và giới hạn mở theo IP. Đăng nhập lại cùng phiên (minigame sau mỗi lần quay lại tab) **giữ nguyên chỗ** — không trục xuất ai (vòng 4) | đóng **1008** "replaced" |
| hạn đăng nhập | socket **chưa từng** đăng nhập ở zone nào sau **60 s** kể từ khi mở — ping không giữ được nó; socket **không còn zone nào đăng nhập** cũng vậy, 60 s kể từ lúc đó — bị đá (từ P4.2), `LogOut`, `LogIn` bị từ chối (từ P4.6); các lần đăng xuất tiếp theo **không** đặt lại hạn, chỉ một `LogIn` thành công gỡ nó; một `LogIn` đang xếp hàng hay đang chờ DB **hoãn** hạn tới khi nó kết thúc (vòng 3: lần đăng nhập đầu chờ DB chậm bị "no login" đóng mất); một phép CAS quyết giữa hạn và một `LogIn` xong cùng lúc | khung đóng **1008** "no login" thật (không cắt ngang) |
| hàng gửi | 256 khung (client không đọc); câu trả lời nhiều khung đi **trọn hoặc không** (kiểm chỗ trước khi ghi) | đóng **1008** "too slow" |
| lỗi phía server khi xử lý một khung (kể cả câu trả lời `310` không mã hoá được) | — | đóng **1011**; câu trả lời được mã hoá trọn trước khi xếp hàng |

Sau `LogOut` socket vẫn mở (bản đầu đóng nó ngay và nút "Đăng xuất" sau đó treo màn hình đen mãi), nhưng chỉ trong hạn 60 s
nếu không còn zone nào đăng nhập: lần đăng nhập lại của client gửi `LogIn` ngay sau câu trả lời `LogOut` (GPM:284-287), còn
mọi `LogOut` khác thì client vá #2 tự đóng cả hai socket. P4.6 vòng 1: trước đó socket đã đăng nhập một lần không bao giờ bị
hạn đóng nữa — ra khỏi sổ mà vẫn mở mãi, một tài khoản giữ được bao nhiêu socket cũng được và lấp đầy trần socket của máy
(`Realtime:MaxSockets`, mọi người khác nhận 503). Khi đóng, các khung trả lời đã xếp hàng được
gửi **trước** khung đóng. Mọi lần đóng (bất kể ai quyết) có **5 s tính từ lúc quyết định** để client nhận hết và trả lời khung
đóng; quá ⇒ socket bị cắt (vòng 4: client thôi đọc nhưng vẫn gửi thì việc gửi kẹt mãi, keep-alive không bao giờ nổ vì có
dữ liệu tới liên tục). Hạn cắt chỉ được gỡ khi việc đóng của server **đã xong** — vòng 5: khung đóng của client hay một khung
quá 8 KB tới đúng lúc khung đóng của server kẹt trong lúc gửi từng gỡ mất hạn cắt, phiên treo tới keep-alive (~50 s).

Lỗi DB tạm thời của `LogIn` và `cmd 310` ghi **một dòng** nêu lỗi (Warning, không stack); lỗi khác ghi Error kèm ngoại lệ (vòng 5:
mỗi `310` gặp DB chậm từng ghi một Error kèm stack, vùi mất lỗi thật).

Mở socket bị từ chối **503** khi truy vấn kiểm `wsToken` lỗi: DB không sẵn sàng ⇒ một dòng Warning nêu SQLSTATE/ngoại lệ
(không stack — bão nối lại sinh mỗi lần một dòng); lỗi khác (thiếu bảng, sai mật khẩu DB, lỗi lập trình) ⇒ dòng **Error**
kèm ngoại lệ — với trình duyệt 503 trông y như 401/429, dòng log này là dấu vết duy nhất (vòng 4).

### 4.3 Khung server gửi

| Khung | Ý nghĩa | Bắt buộc |
|---|---|---|
| `[1,true]` | đăng nhập xong (GPM:465 kiểm "truthy" — boolean thật, không phải chuỗi) | — |
| `[5,{"cmd":100,"As":{"gold":<main>,"safe":<két>},"id":<id>,"dn":"<tên hiển thị>","uid":"<id>","ph":"","a":"/rs/static/avatar/avatar_NN.png","vba":0}]` | sau `[1,true]` của sảnh (LVC:2046-2163) | `As` (thiếu ⇒ TypeError); `ph` **chuỗi** (PP:428-441 gọi `.length`); `a` URL ảnh **cùng origin**, có đuôi ảnh (engine chọn bộ nạp theo đuôi), giữ `avatar_NN` (`ChangeAvatarPopup.ts:148-151` thay phần đó); `dn` không rỗng (rỗng ⇒ popup tạo tên); **không** gửi `lr`/`lg` (có ⇒ client tự vào lại phòng, LVC:2066-2104) |
| `[5,{"cmd":104,"ur":0,"bcm":[…],"na":0}]` | ngay sau `cmd 100`; từ P4.4 **đẩy lại** cho mọi sảnh mỗi khi dòng chữ chạy đổi (`lobby.ticker` trên bus; nội dung do P8 cấp) — mỗi lần đẩy thay hẳn dòng chữ đang chạy (LVC:2002-2021, C16) | `bcm` **mảng chuỗi** (dòng chữ chạy; rỗng ⇒ không hiện gì, `FloatStringCmp.ts:35-80`); `ur`, `na` vẫn 0 tới khi có thư |
| `[5,{"cmd":310,"As":{"gold":…,"safe":…}}]` | trả `cmd 310`; từ P4.4 cũng **đẩy** tới mọi sảnh của người chơi (mọi tab, trên mọi `gamehost`), không cần hỏi, mỗi khi sổ cái đổi số dư chính hoặc két của người đó — chỉ khi số mới hơn số đang hiện (LVC:2101-2110, `TableViewController.ts:402-410`, C12) | `As` với đủ `gold` **và** `safe` |
| `[5,{"cmd":300,"rs":[]}]` | trả `cmd 300` (P4.4) | `rs` **mảng** (thiếu ⇒ TypeError và client không bao giờ hỏi lại). Mỗi hàng P6 sẽ gửi có đủ khoá client đọc (`TableListView.ts:304-308`): `inc` (1 ⇒ client bỏ hàng), `gid`, `rid`, `b`, `sid`, `Mu`, `uC`, `mM`, `mMBI` (mua chip **tối thiểu**), `MMBI` (**tối đa**), `hpwd`, `hg`, `rMt{gM,ckM}` — khoá viết tay từng cái, `MMBI`/`mMBI` chỉ khác chữ hoa (C17); khung vàng ghim cả hàng |
| `[5,{"cmd":307\|308\|313,"mgs":"Chưa có bàn chơi cho game này."}]` | trả chơi nhanh / tạo bàn (P4.4) | **không** có `ri` (có `ri` là lệnh vào bàn) |
| `[6,n]` | pong | — |
| `[2,true,<lý do>]` | trả lời `LogOut` (lý do 0), hoặc từ P4.2 **bị đá** vì phiên kết thúc ở nơi khác — lý do ở **chỉ số 2**: **4** phiên bị thay bởi một lần đăng nhập bằng mật khẩu (client: "Bạn đã đăng nhập trên thiết bị khác!"); **1** RT bị dùng lại hoặc tài khoản bị khoá ("Bạn bị mời ra khỏi hệ thống!"); **0** đăng xuất ở nơi khác, hết hạn, nhàn rỗi (im lặng). Khung đá chỉ gửi trên socket **sảnh**, bằng loại khung của `LogIn` của zone đó; vá client #2 đóng cả hai socket sau đó | — |

`gold`/`safe` = số dư **đã commit** của `player_main` / `player_safe` trong sổ cái (chỉ để hiển thị; thiếu tài khoản ⇒
lỗi, không bao giờ hiện 0). Từ P4.4 mỗi lần đọc lấy cả hai trong **cùng một ảnh chụp**, kèm `entry_seq` (số bút toán đã ghi)
của từng tài khoản. Mỗi sảnh nhớ cặp số dư nó đang hiện và chỉ thay bằng cặp **mới hơn**: tiến ở ít nhất một tài khoản, lùi ở
không tài khoản nào — dù cặp tới từ `LogIn`, từ `310` hỏi, từ lần đẩy hay từ lần đọc lại sau khi bus nối lại. Sự kiện tới muộn
hay tới hai lần không bao giờ làm số dư lùi (V15). Đường đẩy: giao dịch sổ cái ⇒ bản tin outbox ⇒ `worker`
(`LedgerBalancePublisher`) đọc lại sổ ⇒ `player.balance` trên bus ⇒ mỗi `gamehost` ⇒ mọi sảnh của người đó. Avatar mặc định suy từ id người chơi (`avatar_((id mod 20)+1)`); bản phát hành client đặt 20
ảnh của bundle `base` ở `rs/static/avatar/` (`tools/client_release.py`, `generate_avatars`).

## 5. localStorage

| Khoá | Ai ghi | Sau vá #1 |
|---|---|---|
| `user_token`, `refresh_token` | LP:472-473, RP:674-675, LVC:890-891, LVC:1408-1409 | đăng xuất ⇒ **xoá** (AH.signOut); `loginToken` 401 ⇒ xoá |
| `TE9HR0VEX1VTRVJOQU1F` (LOGGED_USER_NAME, btoa tên) | như trên | giữ — điền sẵn ô tên |
| `TE9HR0VEX1BBU1NXT1JE` (LOGGED_PASSWORD, btoa **mật khẩu**) | 6 chỗ (LP:480, RP:678, LVC:898/1140/1286/1416) | **không ghi nữa**; lần tự đăng nhập kế tiếp xoá bản cũ; ô mật khẩu không còn điền sẵn (chủ dự án duyệt 2026-10-05) |
| `IS_LAST_LOGIN_SUCCEED` | `"true"` khi socket sảnh đăng nhập xong (LVC:1588/1606); `"false"` khi đăng xuất (LVC:1722) / LogIn hỏng (GPM:504) | thêm: `loginToken` 401 ⇒ `"false"` — cả khi tải trang (`loginCompleted`) lẫn khi quay lại tab (`reloginCompleted`). Vá #2 (P4.2): phiên của một tab kết thúc chỉ ghi `"false"` khi refresh token đang lưu là **của tab đó** hoặc không có (`GameConfigManager.ownsStoredLogin`) — tab khác vừa đăng nhập giữ được `"true"` |

Tự đăng nhập khi tải trang **chỉ dùng refresh token** (LVC:956-968), chưa bao giờ dùng mật khẩu đã lưu — tiền đề của câu
Q17 trong kế hoạch là sai; mật khẩu lưu sẵn chỉ để điền ô và cho ô `[3]` của khung `LogIn` trên 13 socket game (giờ là `""`).

## 6. Vá client #1 và phía server liên quan

Chi tiết từng dòng: `docs/VA-CLIENT.md` (P3). Phía server: dòng log "Request starting …" (chứa query) bị tắt cho mọi host
(`PlatformHostingExtensions.AddPlatformLogging`) vì refresh token đi trong query (GHN:353-354); test
`No_credential_reaches_the_logs_even_the_refresh_token_sent_in_a_query` canh điều đó.

## 7. Chưa làm, có lý do

| Lệnh | Vì sao chưa | Pha |
|---|---|---|
| `loginAccessToken` | chỉ 19 bundle game và `NetworkStandaloneBrigde.ts:65` gọi; nhánh LVC:958 là đường landing chết | P5 (cùng game đầu tiên) |
| `updateDisplayName` | đăng ký luôn có tên hiển thị ⇒ `dn` không bao giờ rỗng | khi có đổi tên |
| `submitOTP`, OTP | chưa bật 2FA (Q12) | — |
| `readMessage`, `deleteMessage`, nội dung banner/tin/thư | chưa có nội dung (trang quản trị) | P8 |
| đổi mật khẩu | bản web hiện "Vui lòng đổi mật khẩu qua app" (PP:341) | khi chủ dự án cần |
| `309` (đặt tên qua socket) | mã chết: không đường nào của client phát nó (C15) | không làm |
| 5.000 / 20.000 socket | đo và tối ưu theo số đo | P4.5 (đá phiên đã làm ở P4.2, xả êm ở P4.3, `300` / `307` / `308` / `313` và đẩy `310` / `104` ở P4.4) |

## 8. Sửa tài liệu cũ

`docs/HOP-DONG-CLIENT-TONG-QUAN.md` §3 sai bốn chỗ (đã sửa ở đó): khoá RSA nằm ở `auth-lib-prod.es.ts:536` và `:626` (không
phải `:253`); tự đăng nhập gửi refresh token chứ không gửi mật khẩu; phản hồi qua thư viện cũ có **hai lớp** còn `loginToken`
một lớp; `nonce` không bao giờ tới token endpoint. Câu Q17 của kế hoạch (giữ hay bỏ mật khẩu lưu sẵn "để tự đăng nhập")
đặt trên tiền đề sai — đã chốt: bỏ.
