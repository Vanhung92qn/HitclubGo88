# Thiết kế P4 — Cổng real-time và sảnh

Ngày: 2026-10-06 · Trạng thái: **ĐÃ DUYỆT 2026-10-06 · ĐÃ TRIỂN KHAI (hồ sơ lịch sử; wire spec: `docs/HOP-DONG-DANG-NHAP.md`)** — D1 = A, D2 = 20.000 socket, D3 = cả sáu câu chữ theo đề xuất (mục 11)

Nguồn: hai lượt trinh sát chỉ-đọc ngày 2026-10-06 (client `c8661a48`; server đang chạy `fae4c62`, `main` = `d874fa0`)
và những dòng then chốt người lập đã tự mở lại. Ký hiệu như `docs/HOP-DONG-CLIENT-TONG-QUAN.md`: **[TỰ ĐỌC]** = đã mở tệp
kiểm · **[AGENT]** = trinh sát đọc và dẫn dòng. Viết tắt client: GPM `lobby/…/r000/GamePlayManager.ts` · GNH
`lobby/…/r003/GameNetworkHandler.ts` · GNRH `lobby/…/r003/GameNetworkReconnectHandler.ts` · LVC
`lobby/…/r002/LobbyViewController.ts` · MGNH `minigame/…/r003/MiniGameNetworkHandler.ts` · MGNC
`minigame/…/r002/MiniGameNodeController.ts` · TVC/TLV/TIV `base-tableview/…/r000/Table{ViewController,ListView,ItemView}.ts`.

---

## 0. Tóm tắt

P3 để lại một cổng WebSocket nói đúng giao thức và chịu được DB chậm. Nhưng cả cổng là **một lớp 988 dòng trong một
tiến trình**: nó không biết chuyện gì xảy ra ở tiến trình khác (đăng xuất, đăng nhập nơi khác, khoá tài khoản), và mỗi lần
triển khai thì mọi socket rơi. P4 biến nó thành nền cho mọi game về sau:

1. **Tách lớp**: vận chuyển · giao thức · phiên · điều phối lệnh · phát tán. Mỗi lệnh khai **ngân sách** và **loại hàng chờ**
   của nó; game từ P5 cắm vào bằng cách khai lệnh, không sửa cổng.
2. **Đường báo liên tiến trình** (PostgreSQL `LISTEN/NOTIFY`, đặt sau một interface): đăng xuất, đăng nhập nơi khác, khoá
   tài khoản, số dư thay đổi đều tới socket đang mở trong vài mili-giây. Báo có thể mất, nên có thêm **lượt quét định
   kỳ** đối chiếu mọi phiên đang mở với DB: báo làm cho nhanh, quét làm cho đúng.
3. **Mỗi người chơi một phiên đăng nhập sống**, khoá bằng ràng buộc DB: đăng nhập bằng mật khẩu ở nơi mới thì nơi cũ nhận
   `[2,true,4]`.
4. **Triển khai không làm rơi socket**: khi nhận `SIGTERM` thì xả êm; hai bản `gamehost` thay phiên nhau (xanh/lục) sau
   Caddy; triển khai chỉ đổi `api` thì `gamehost` đứng yên (rủi ro R7).
5. **Chịu tải có số đo**:
   - một cửa DB chung cho mọi việc của socket, thử lại có độ lệch ngẫu nhiên;
   - số đo nội bộ;
   - bộ sinh tải nói đúng giao thức Simms;
   - môi trường **staging** trên VPS để chạy e2e **trước** khi triển khai và đo tải mà không đụng production.

Chủ dự án cần chốt ba việc (chi tiết ở mục 11):
- **D1**: một người chơi được đăng nhập ở mấy nơi cùng lúc.
- **D2**: mức tải phải đạt để P4 được coi là xong.
- **D3**: câu chữ người chơi thấy khi bị đá ra hoặc bị từ chối.

---

## 1. Phạm vi

**Trong P4** (`KE-HOACH-NEN-TANG.md:433-458`, kèm điều kiện vào (1)–(7)):
- **Zone `Simms` + `MiniGame`**: `LogIn` / `Ping` / `LogOut` đã có từ P3 và giữ **nguyên hành vi**.
- **Lệnh sảnh**:
  - `100`;
  - `104`: đẩy cho cả sảnh;
  - `300`: trả `rs` rỗng;
  - `307` / `308` / `313`: trả lỗi có thông điệp, để màn chờ không treo mãi;
  - `310`: trả lời khi client hỏi, và **chủ động đẩy** khi số dư đổi.
  - `309` **không làm** (mục 2.1, C15).
- **Đá phiên**:
  - lý do 4: đăng nhập nơi khác;
  - lý do 0: đăng xuất ở tab khác;
  - lý do 1: khoá tài khoản, hoặc thu hồi vì refresh token bị dùng lại.

  Khi đá phải xoá luôn chữ ký minigame mà socket đang "nhớ".
- **Thay bộ xử lý giữ chỗ** `ledger.transaction.applied` bằng bộ thật: số dư đổi ở đâu thì mọi tab của người đó đều được cập nhật.
- **Triển khai**: xả êm khi `SIGTERM`; thay phiên xanh/lục; triển khai `api` không chạm tới `gamehost`.
- **Chịu tải**:
  - cửa DB và độ lệch ngẫu nhiên khi thử lại;
  - ngân sách và hàng chờ theo từng loại lệnh;
  - nén dòng log 503.
- **Môi trường đo và kiểm**: staging, e2e chạy trước khi triển khai, bộ sinh tải, số đo, và mức tải theo D2.

**Ngoài P4:**
- Game (P5 trở đi) và vào phòng/bàn thật.
- Nội dung dòng chữ chạy `104` (P8).
- API khoá tài khoản (P8). P4 chỉ làm phía nhận, và kiểm bằng vai trò quản trị.
- Redis/NATS.
- Nhiều `gamehost` cùng phục vụ lâu dài. Đường mở rộng đã chừa sẵn ở mục 4.11.
- Bảng điều khiển và cảnh báo (P7).

---

## 2. Sự thật nền

### 2.1 Client

| # | Sự thật | Nguồn | Hệ quả |
|---|---|---|---|
| C1 | `LogOut` mang lý do ở chỉ số 2. **1 và 2** giống hệt nhau: popup "Bạn bị mời ra khỏi hệ thống!". **4**: bật cờ `LOGGED_IN_OTHER_DEVICE`, hiện "Bạn đã đăng nhập trên thiết bị khác!", ghi `IS_LAST_LOGIN_SUCCEED="false"`, đóng minigame. **0** hoặc giá trị khác: không thông báo gì, về sảnh ở trạng thái chưa đăng nhập | GPM:576-656 [TỰ ĐỌC] | bảng ánh xạ ở 4.5.2 |
| C2 | `IS_LAST_LOGIN_SUCCEED` nằm trong localStorage, tức là **dùng chung cho mọi tab** của cùng trình duyệt. Mọi đường tự nối lại và tự đăng nhập đều đòi giá trị `"true"` | GNH:154, MGNH:87, LVC:982-988 [TỰ ĐỌC] | đá một tab bằng lý do 4 thì mọi tab khác mất khả năng tự nối lại ⇒ không đá giữa các tab dùng chung một phiên (D1) |
| C3 | Khi cờ `LOGGED_IN_OTHER_DEVICE` đang bật, client không mở socket sảnh và không tự đăng nhập. Cờ chỉ nằm trong bộ nhớ: tải lại trang là mất; đăng nhập hoặc đăng ký bằng tay cũng tắt nó | GNH:21-25, LVC:966, LVC:1191/1325, LoginPopup.ts:482, RegisterPopup.ts:680 [TỰ ĐỌC] | hai máy không tự đá qua đá lại nhau |
| C4 | Socket minigame **bỏ qua** khung `[2,…]`; với `[1,false]` nó chỉ ghi log | MGNC:816-836 [TỰ ĐỌC] | khung đá chỉ gửi trên socket sảnh. Phía server phải xoá phiên minigame và từ chối chữ ký cũ ở cả zone `MiniGame` |
| C5 | Sau khi bị đá, client dừng vòng ping nhưng **không đóng** socket. Khi quay lại tab, nó ping lại trên chính socket đã đăng xuất đó | GPM:629-656, GNRH:56-65 [GNRH TỰ ĐỌC] | server tự dọn socket sau khi đá (hạn đăng nhập 60 s) |
| C6 | Nếu client đang chờ trả lời `[2,"Simms"]` để đăng nhập lại (lúc quay lại tab) mà khung đá tới trước, nó coi khung đá là câu trả lời và gửi `LogIn` ngay | GPM:633-635, 288-298 [AGENT] | khung đá phải đi qua hàng VIỆC của socket, xếp sau câu trả lời `LogOut` đang chờ. `LogIn` gửi sau đó bị từ chối **kèm thông điệp** |
| C7 | `[1,false,…,msg]` hiện popup với chỉ số 5 và đặt cờ `"false"`, nhưng **không** chuyển giao diện sang trạng thái đăng xuất: sảnh vẫn trông như đang đăng nhập cho tới khi tải lại trang | GPM:553-571 [AGENT] | vá client 5.2 |
| C8 | Vòng ping: chờ 5 s → ping → thêm 5 s không có pong thì gọi `reconnect()`. Mỗi pong hoặc `[1,true]` khởi động lại vòng, nên việc nối lại bắt đầu **trong vòng 10 s** sau pong cuối cùng; tối đa 100 vòng; tab ẩn thì engine dừng hẳn. Trong khoảng ≤ 10 s đó, mọi khung client gửi đi đều **mất im lặng** (gửi trên socket đã đóng thì không có tác dụng gì) | GNRH:67-85, GNH:120-133 [TỰ ĐỌC] | mốc "≤ 10 s" trong kế hoạch là trần hiện có. Sang P5, bấm cược trong khoảng đó sẽ không ăn ⇒ vá 5.1 |
| C9 | Client **không đọc mã đóng**: 1000, 1001, 1008, 1011, 1012, 1013, 1006 đều được xử như nhau | GNH:79-94, MGNH:63-66 [TỰ ĐỌC] | mã đóng chỉ phục vụ vận hành và số đo |
| C10 | Khi lần mở socket bị từ chối (401 / 429 / 503), trình duyệt chỉ thấy `error` rồi 1006. Client đang đăng nhập sẽ thử lại mỗi 10 s, **cùng wsToken**, 100 lần, màn che nhấp nháy, và không bao giờ biết lý do | GNH:71-78 [AGENT] | trả 401 lúc mở socket **không kết thúc được phiên** ⇒ cho socket vào, rồi trả lời `LogIn` kèm lý do (4.5.6) |
| C11 | Khung server chủ động đẩy không có yêu cầu nào để "soi gương" bộ mã. Socket chế độ MessagePack đọc được cả khung nhị phân lẫn văn bản; chế độ JSON chỉ đọc được văn bản | GNH:55-70, MGNH:45-57 [TỰ ĐỌC] | khung đẩy dùng **bộ mã của khung `LogIn`** của zone đó |
| C12 | `310` không cần client hỏi trước: khung `[5,{cmd:310,As:{gold,safe}}]` tới lúc nào cũng cập nhật số dư ở sảnh và ở danh sách bàn. Thiếu `As` thì TypeError | LVC:2098-2107, TVC:399-407 [AGENT] | dùng `310` làm kênh đẩy số dư, luôn gửi đủ cả `gold` **và** `safe` |
| C13 | Không trả lời `300` thì client hỏi lại mỗi 5 s, mãi mãi; trả `rs:[]` thì nó thôi. Thiếu `rs` thì TypeError, và client không bao giờ hỏi lại | TLV:256-265, 300-301 [AGENT] | trả `{cmd:300,rs:[]}` |
| C14 | `307` / `308` / `313` (chơi nhanh, tạo bàn) dựng màn che **không có hạn chờ**. Màn che chỉ gỡ khi nhận được: câu trả lời không có `ri` (hiện `mgs`, hoặc "Không tìm thấy phòng thích hợp!"); hoặc `{cmd:1,mgs}`; hoặc `311` | TIV:148-173, TVC:409-442 [AGENT] | luôn trả lời kèm `mgs`, không bao giờ im lặng |
| C15 | `309` (đặt tên hiển thị qua socket) là mã chết: không có đường nào phát sự kiện `CallChangeUserName`, cả trong bundle gốc. Đổi tên đi qua REST | EventManager.ts:67, GPM:844-851 [AGENT] | bỏ `309` khỏi phạm vi P4 |
| C16 | `104` chỉ do server đẩy; mỗi lần đẩy lại sẽ thay dòng chữ chạy | LVC:2005-2019, THP:102-117 [AGENT] | cần một kênh phát cho toàn sảnh |
| C17 | `MMBI` / `mMBI` là mức mua chip tối đa / tối thiểu; khoá phân biệt hoa thường | TLV:305, AloneBookRoomView.ts:112-118 [AGENT] | DTO khai tên tường minh; khung vàng có một hàng giả chứa cả hai ô |
| C18 | Minigame `999 {gid,v,eV}` (base64) buộc client tải lại trang | MGNC:900-907 [AGENT] | dùng được sau này để ép tải bản client mới; ngoài P4 |

Số dòng dẫn trong `ServerFrames.cs` và `HOP-DONG-DANG-NHAP.md` đã lệch vì các lần vá client sau P3. Ví dụ: `104` giờ ở
LVC:2005-2019, lý do `LogOut` ở GPM:580. P4 cập nhật lại.

### 2.2 Server hiện tại

| # | Sự thật | Nguồn | Hệ quả |
|---|---|---|---|
| S1 | Cả cổng là một lớp `SocketSession` 988 dòng, ôm cả vận chuyển, giao thức, phiên và lệnh | `Realtime/SocketSession.cs` | tách lớp **trước** khi thêm tính năng (4.1) |
| S2 | Sau khi đăng nhập không kiểm lại gì nữa; socket minigame trả `[1,true]` "từ bộ nhớ" | SocketSession.cs:448-454 | điều kiện vào (1) |
| S3 | Thu hồi phiên chỉ có lý do 1 (đăng xuất) và 2 (refresh token bị dùng lại), do `CHECK (revoke_reason IN (1,2))` chặn. Hết hạn chỉ là phép so thời gian, không sinh sự kiện. Khoá tài khoản chưa có đường đi trong ứng dụng | V003_identity.sql:109-134 [TỰ ĐỌC]; PostgresIdentityService.cs:305-327, 568-584 [AGENT] | cần sự kiện **và** lượt quét |
| S4 | Outbox giao mỗi bản tin cho **đúng một** bên nhận (`FOR UPDATE SKIP LOCKED`), nên không phát tán được tới N `gamehost`. `LISTEN/NOTIFY` thì tới mọi bên đang nghe | OutboxRelay.cs:46-54 [AGENT] | cần một bus phát tán riêng |
| S5 | Cấm `NOTIFY` trong giao dịch tiền (nó lấy một khoá toàn cụm lúc `COMMIT`). Mẫu đúng: báo **sau** `COMMIT`, trong một giao dịch riêng | CLAUDE.md:146-147, OutboxWakeUp.cs:26-66 | dùng lại mẫu này |
| S6 | Không có cửa DB, thử lại không có độ lệch ngẫu nhiên: 5.000 socket cùng thử lại khi DB sập sẽ thành một cơn bão | SocketSession.cs:134-135 | điều kiện vào (1b) |
| S7 | Không có xả êm. Khi `SIGTERM`, tiến trình ngừng nghe, socket chạy tiếp tới hết hạn 30 s mặc định rồi bị cắt ngang. `stop_grace_period` là 90 s | compose.yml:122 [TỰ ĐỌC]; không có `ShutdownTimeout` [AGENT] | mục 4.7 |
| S8 | Mỗi commit sinh một nhãn image cho **mọi** dịch vụ, nên lần triển khai nào cũng tạo lại `gamehost`, trái với R7. `deploy.sh` chỉ là một lệnh `up --wait` cho cả stack | compose.yml:119-120, deploy.sh:17 [TỰ ĐỌC] | triển khai theo nội dung + xanh/lục |
| S9 | Caddy chuyển `/ws/*` tới một upstream tĩnh duy nhất, không có `stream_close_delay`, nên mỗi lần đổi cấu hình Caddy là mọi WebSocket bị cắt | Caddyfile:68-71 [TỰ ĐỌC]; tài liệu Caddy | mục 4.7 |
| S10 | Caddy có trần 256 MB và lúc rảnh đã dùng 110 MB. Bộ nhớ cho mỗi WebSocket đi qua Caddy chưa ai đo | VPS ngày 2026-10-05 [AGENT] | đo ở P4.0, đặt trần theo số đo |
| S11 | Mỗi tiến trình có bể 40 kết nối DB; vai trò runtime tối đa 180; `max_connections` 200. Thêm một `gamehost` là lên 160/180 | compose.yml:16, 36-37; V002:68-75 | xanh/lục vừa đủ chỗ; cửa DB phải nhỏ hơn bể |
| S12 | Không có số đo nào (không `Meter`, không OpenTelemetry), không có công cụ sinh tải WebSocket, và e2e chỉ chạy được sau khi đã triển khai | trinh sát [AGENT] | P4.0 |
| S13 | Giới hạn theo địa chỉ IP là hằng số cứng: 120 lần mở socket/phút, 30 lần đăng ký/giờ. Muốn mở 5.000 socket từ một IP mất ít nhất 42 phút | RealtimeEndpoints.cs:33, IdentityEndpoints.cs:36-38 | chuyển thành tuỳ chọn có kiểu: production giữ đúng số cũ, staging được nâng |
| S14 | Client đã hỗ trợ nhiều máy chủ game bài (`servers[]`, `sid`, đổi socket khi `joinRoom`); backend hiện gửi `servers: []` | BEConfigLoaderView.ts:336-352, GPM:94-150 [AGENT] | đường mở rộng theo bàn (P6) đã có sẵn ở client |

---

## 3. Kiến trúc

```
                         Internet (TLS)
                              │
                            Caddy ──/gw /id──▶ api ──(sau COMMIT) pg_notify ───────────────┐
                              │ /ws/*  upstream động "gamehost" (DNS Docker, làm mới 1 s)   │
                 ┌────────────┴────────────┐                                                │
          gamehost-blue             gamehost-green      ◀──── LISTEN platform_events ───────┤
          (đang phục vụ)            (bản mới / nghỉ)                                         │
                 │  cửa DB                                                                   │
                 ▼                                                                           │
            PostgreSQL ◀── worker: chuyển outbox ── ledger.transaction.applied ──▶ pg_notify ┘
                                                    (đọc lại số dư từ sổ)

  Bên trong một gamehost:

  WebSocket ─▶ Transport ── pong tại chỗ; người ghi duy nhất; đóng = xả hàng gửi trước
                 │ khung đã giải mã                          ▲ byte đã mã hoá (dùng chung cho mọi người nhận)
                 ▼                                           │
              Protocol (phong bì Simms)                    Fanout (chủ đề; mã hoá 1 lần cho mỗi bộ mã)
                 │                                           ▲
                 ▼                                           │
              Sessions (zone, danh tính, bộ mã đẩy) ◀──── Cluster (đá phiên, số dư, lượt quét)
                 │
                 ▼
              Dispatch: (zone, plugin | phòng→game, cmd) → handler + chính sách
                 │
                 ▼
              Handlers (sảnh: 300/307/308/313/310…; P5+: game) ── DatabaseGate ── PostgreSQL
              Lifecycle (xả êm, người tham gia xả)        Metrics (Meter)
```

**Nguyên tắc:**
- **DB là sự thật, báo chỉ là gợi ý.** Thứ gì đi qua bus cũng có đường đối chiếu với DB: lượt quét, hoặc client tự hỏi
  `310`. Mất báo chỉ làm chậm, không làm sai.
- **Không tiến trình nào giữ trạng thái chung ngoài DB.** Trạng thái trong một tiến trình (sổ phiên, bộ giới hạn) đúng cho
  tiến trình đó, và vẫn đúng khi chạy N tiến trình, vì việc "mỗi người một phiên" được quyết ở DB (4.5).
- **Mỗi luật viết đúng một chỗ.** Vị từ "phiên còn sống" viết một lần và dùng chung cho: mở socket, `LogIn`, lượt quét, và
  (từ P5) giao dịch tiền.
- **Giữ nguyên hành vi P3 tới từng chi tiết.** Bộ test P3 không bị sửa, trừ đúng những bài ghim hai điều khoản P4 cố ý đổi:
  mỗi người một phiên sống (4.5.1) và mở socket bằng phiên đã kết thúc (4.5.6). Mỗi bài phải đổi được liệt kê trong commit.
  Mọi phép đột biến của P3 được làm lại trên mã mới.

---

## 4. Thiết kế chi tiết

### 4.1 Tách lớp cổng

| Lớp | Trách nhiệm | Lấy từ P3 | Bất biến |
|---|---|---|---|
| `Transport` (`SocketConnection`) | Vòng ĐỌC: giải mã, kiểm cỡ và nhịp khung, trả pong ngay tại chỗ. Vòng GHI: người ghi duy nhất, hàng có giới hạn, gửi trọn hoặc không gửi. ĐÓNG: xả hàng gửi trước, cắt sau 5 s. Canh hạn đăng nhập | các vòng Read / Write / Close / Supervise | không biết zone hay lệnh là gì; không bao giờ chờ DB |
| `Protocol` | Phong bì `[type, zone, …]`, `WireCodec`, `ServerFrames`, DTO chiều ra có tên ô tường minh | WireCodec.cs, ServerFrames.cs | tách thành project `Platform.Protocol` (đã có trong KE-HOACH §4), để bộ sinh tải và test dùng chung |
| `Sessions` | Phiên theo từng zone của mỗi kết nối: danh tính, chữ ký, bộ mã dùng để đẩy, số thứ tự số dư đã đẩy. `SessionDirectory` tra theo `LoginId` **và** `PlayerId`. Bia mộ cho phiên vừa kết thúc | `SocketRegistry` + phần `LogIn` / `LogOut` | mọi thay đổi phiên của một kết nối đều chạy trong vòng VIỆC của chính nó, tuần tự |
| `Dispatch` | Bảng lệnh: `(zone, plugin | phòng→game, cmd)` → handler + chính sách | các nhánh `if` trong `ReadFrame` / `ZonePluginAsync` | không bao giờ định tuyến chỉ theo `cmd` (CLAUDE.md §8) |
| `Fanout` | Chủ đề: toàn sảnh; từ P5 thêm từng game minigame, từng phòng. Mã hoá **một lần cho mỗi bộ mã**, dùng chung cho mọi người nhận | mới | khung đẩy theo bộ mã của `LogIn` (C11) |
| `Cluster` | Nhận sự kiện từ bus (đá phiên, số dư); chạy lượt quét | mới | sự kiện chỉ là gợi ý; muốn đá phải được DB xác nhận |
| `Lifecycle` | Trạng thái sẵn sàng / đang xả; danh sách người tham gia xả (từ P5 là các actor ván) | mới | — |
| `DatabaseGate` | Cửa duy nhất cho mọi việc DB phát sinh từ socket | mới | tổng số giấy phép nhỏ hơn bể |
| `Metrics` | `System.Diagnostics.Metrics` của .NET (có sẵn, không thêm thư viện) | mới | — |

### 4.2 Chính sách lệnh — điều kiện vào (2) và (4)

Mỗi lệnh đăng ký vào bảng khai đủ bốn thứ dưới đây — thiếu thứ nào thì không biên dịch được (`ZoneCommand` là record vị
trí). Bảng **từ chối khởi động** khi một lệnh khai hai lần, hoặc lệnh `Ordered` có ngân sách (có test: `ZoneCommandsTests`;
P4.6 vòng 4 — trước đó câu "từ chối nếu thiếu (có test)" không có test nào đứng sau). Bảng dựng **lúc host khởi động**
(`MapRealtimeEndpoints`): trước P4.6 vòng 5 nó dựng ở socket đầu tiên — host lên, báo khoẻ, rồi trả 500 cho mọi lần mở.

**1. Ngân sách** — một token bucket cho mỗi kết nối, theo từng lớp:

| Lớp | Lệnh | Mức |
|---|---|---|
| `LogIn` | `LogIn` | 10 lần liền, sau đó 1 lần / 5 s (P3) |
| `Refresh` | `310` | 10 lần liền, sau đó 1 lần / 1 s (P3) |
| `LobbyQuery` | `300` / `307` / `308` / `313` | 10 lần liền, sau đó 1 lần / 1 s (P4.4: một ngân sách chung cho cả bốn lệnh) |
| riêng từng game | lệnh game (P5) | game tự khai |

Vượt ngân sách thì lệnh bị **bỏ qua, không trả lời** — không bao giờ đóng. P4 chỉ có hành động này, đủ cho mọi lệnh của P4
(đều `Foldable`). Lệnh `Ordered` vì thế không được khai ngân sách: bảng từ chối khởi động. P5 thêm hành động "đóng khi vượt"
cùng lệnh game đầu tiên cần ngân sách (§4.11; P4.6 vòng 4, A4-3).

**2. Loại hàng chờ:**

| Loại | Dùng cho | Hành vi |
|---|---|---|
| `Ordered` | lệnh game (cược…) | vào hàng VIỆC, đúng thứ tự với `LogIn` / `LogOut`. **Không bao giờ bỏ vì hàng có 8 khung** (có test). Hàng tràn (16) thì đóng 1008 "too many requests" — rõ ràng, không im lặng. Từ zone chưa đăng nhập thì bỏ như mọi lệnh (mục 4); không khai ngân sách (mục 1) |
| `Foldable` | `310` (P3) | chỉ một lệnh chờ; lệnh tới sau gộp vào lệnh đang chờ |
| `Droppable` | truy vấn client sẽ tự hỏi lại (luật P3 cho khung zone) | bỏ khi hàng đã có ≥ 8 khung đang chờ |

**3. DB:** lệnh có đi qua `DatabaseGate` không, và ngân sách cho mỗi truy vấn (mặc định 5 s).
*Đã làm ở P4.1:* mục này không thành một cột phải khai. Lệnh chỉ chạm được DB qua `DatabaseWork`, và `DatabaseWork` chỉ có
một đường là đi qua cửa (ngân sách 5 s cho mỗi truy vấn, thời gian chờ cửa tính luôn vào đó). Vì vậy không thể khai sai.

**4. Zone chưa đăng nhập:** lệnh tới từ zone chưa đăng nhập bị bỏ, như P3.

### 4.3 Cửa DB và nhịp thử lại — điều kiện vào (1b) và (6)

**`DatabaseGate`** là một semaphore dùng chung cho cả tiến trình, bọc mọi việc DB phát sinh từ socket:
- kiểm `wsToken` khi mở socket;
- `LogIn`;
- `310`;
- lượt quét;
- lệnh game (từ P5).

Cửa có hai làn:

| Làn | Số giấy phép | Việc |
|---|---|---|
| tương tác | 24 | mọi việc trên đường đi của người chơi |
| nền | 2 | lượt quét, cập nhật `last_used_at` |

Tổng 26 < bể 40. Phần còn lại dành cho bộ gửi của bus, kiểm sức khoẻ, và sổ cái từ P5; kết nối nghe của bus là kết nối
riêng NGOÀI bể (`Pooling=false`, từ P4.6 vòng 2), nên một `gamehost` giữ tối đa 40 + 1. Số cụ thể chốt bằng số đo ở P4.5.

Bể của **mọi** tiến trình được dựng ở một chỗ (`AddPlatformDatabase`) với **connect timeout 3 s** thay cho 15 s của Npgsql
(trừ khi chuỗi kết nối tự ghi `Timeout`), và câu lệnh nào phải trả lời trong vài giây thì mang command timeout của chính nó
(`BoundedStatements`): một kết nối "chết không báo" giữ một lần đọc số dư 8 s, một câu lệnh quyền lái 5 s — trước là 45 s
cho mọi thứ. Cơ chế, số đo và những phương án không chọn: THIET-KE-P5 §4.8 (soát P5.6 vòng 3, D3-1).

*Đã làm ở P4.1:* làn tương tác (`DatabaseGate`, 24 giấy phép), gồm kiểm `wsToken`, `LogIn` và `310`. Làn nền làm cùng lượt
quét ở P4.3, vì trước đó chưa có việc nền nào.

**Thời gian chờ cửa được tính vào ngân sách 5 s của truy vấn.** Hết ngân sách khi còn đang chờ cửa thì coi như lỗi tạm
thời, giống DB không trả lời. Nhờ vậy hành vi P3 giữ nguyên: `LogIn` vẫn kiên nhẫn tới 10 phút, mở socket vẫn trả 503.

**Số dư được đọc gộp — `BalanceReader` (2026-10-10, sau V16 lượt 2 của P5).** Số đo: 10.000 người chơi Tài Xỉu hỏi `310`
cùng một khoảnh khắc ba lần mỗi ván (`1002`, `1004`, lúc lật xúc xắc); mỗi lần hỏi một truy vấn ⇒ 99,5 % số lần qua cửa là
`310`, cả 24 giấy phép bị giữ ~1 s mỗi đợt, `310` được trả lời sau 723 ms (p50) / 2.280 ms (p99). Từ nay hai nơi đọc số dư của
một người — `LogIn` sảnh và `310` — hỏi qua một bộ đọc:
- **Gom tự nhiên, dạng của `BetWriter`** (THIET-KE-P5 §4.5) cho việc đọc: lần hỏi tới lúc còn làn rảnh thì đi **ngay**, một
  mình; trong lúc mọi làn đang đọc, các lần hỏi tới sau xếp chờ và đi **chung MỘT câu lệnh** của lần đọc kế
  (`owner_id = ANY($1)`). Không có cửa sổ chờ, không hẹn giờ.
- **Hai con số, suy từ cửa (24 giấy phép, bể 40) và từ số đo (2026-10-10, đợt 2 — bảng ở cuối mục):**
  - tối đa **4 lần đọc cùng lúc** — mỗi lần đọc giữ đúng một giấy phép và một kết nối, chở bao nhiêu người cũng vậy ⇒ số dư
    giữ 4/24 giấy phép dù bao nhiêu sảnh hỏi, và **thêm tối đa 8** trong trường hợp xấu nhất (các câu lệnh bị bỏ lại lúc hết
    ngân sách của một lần đọc — dưới đây). Còn lại bao nhiêu cho mở socket, xác thực `LogIn`, lệnh game thì **chỉ viết ở
    một chỗ** — bảng "Phần của các bộ đọc ở cửa" dưới đây, chép từ `DatabaseGate.ReadersAtWorst` (bản trước viết "16 luôn
    còn": con số ấy đã sai từ khi bộ đọc vị thế chạy — soát B2-5); tổng kết nối của bảng §4.8 không đổi (các
    lần đọc này vốn nằm trong 24). **Không phải 2** (con số của đợt 1): khi các luồng của thread pool đang ngủ, báo cho một lần
    hỏi câu trả lời của nó là đánh thức một luồng (~10 µs mỗi lần), và hai làn không báo kịp tốc độ một đợt hỏi — 10.000 lần
    hỏi cùng lúc chờ trong bộ đọc 64–123 ms ở p99, bốn làn 11–34 ms (25.000 lần hỏi: 135–172 ms so với 20–34 ms). **Không
    phải 8:** trong một đợt trên thread pool đang bận, bốn làn đã trả lời nhanh bằng tám (p99 từ lúc hỏi tới lúc câu trả lời
    tới tay 20–25 ms), mà mỗi làn gặp một lần hỏi đứng một mình là gửi một câu lệnh cho riêng nó — hai làn 620 câu lệnh cho
    10.000 lần hỏi, bốn làn 1.400–1.800, tám làn 5.100–5.400 (nửa lần đọc cho mỗi lần hỏi);
  - tối đa **1.000 người mỗi lần đọc** — giá một câu lệnh là giá của số người nó chở: 3–6 µs mỗi người cộng 0,6 ms cho câu
    lệnh ⇒ 3–6 ms cho 1.000 người, **33–62 ms cho 10.000** — và trong lúc đó KHÔNG lần hỏi nào của nó được trả lời. Câu lệnh
    lớn hơn mua chưa tới một phần mười thông lượng (một làn 160–175 người/ms từ 500 người trở lên; bốn làn 560 người/ms) mà
    là một thứ lớn hơn để hỏng hay để treo. 1.000 cũng là cỡ lần đọc lại số dư sau khi bus nối lại (§4.6). Ở trần 25.000
    socket, một đợt hỏi cùng lúc là 25 lần đọc: 45 ms câu lệnh trên bốn làn.
- **Làn rảnh nhận lần hỏi ngay trên luồng của người hỏi** (hàng chờ cho phép tiếp diễn chạy đồng bộ). Đánh thức làn qua
  thread pool thì làn bắt đầu SAU mọi thứ pool đang xếp — giữa một đợt, đó chính là các khung của đợt ấy. Đo trong chế độ
  "đợt trên host" (dưới), hai làn, xen kẽ: p99 chờ trong bộ đọc 39 → 7,9 ms (hỏi cùng lúc) và 31,9 → 7,7 ms (rải 500 ms).
- **Báo câu trả lời: từng lần hỏi một, do chính làn đọc** (như đợt 1 trước khi "báo theo phần"). Hai cách khác đã được ĐO
  trong chế độ "đợt trên host", không phải lập luận: (a) làn báo lần lượt; (b) báo theo phần 100 lần hỏi, mỗi phần một tác
  vụ, làn chờ các phần xong (cách đã gộp ở đợt 1); (c) như (b) nhưng làn nhận lượt hỏi kế mà không chờ. Kết quả (10.000 lần
  hỏi, 10 đợt mỗi cách, trung vị; ms từ lúc hỏi tới lúc câu trả lời tới tay p50 / p99 · chờ trong bộ đọc p50 / p99):

  | | hỏi cùng lúc | rải trong 500 ms |
  |---|---|---|
  | (a) lần lượt | 8,6 / 102 · 3,5 / 33 | 8,6 / 121 · 3,0 / 40 |
  | (b) theo phần, làn chờ | 37,6 / 159 · 27,9 / 139 | 43,5 / 186 · 35,7 / 165 |
  | (c) theo phần, làn không chờ | 8,6 / 150 · 3,4 / 127 | 10,8 / 123 · 3,5 / 97 |

  (b) tệ nhất ở cả hai — buộc làn vào các tiếp diễn của chính những người nó vừa trả lời, đúng lúc pool bận nhất; (c) không
  thắng (a) ⇒ (b) bị gỡ, giữ (a). Số đo "~100 ms thời gian làn để báo 10.000 lần hỏi" của đợt 1 là số của một pool đang
  NGỦ (chế độ thứ nhất của bài đo), không phải của một host giữa đợt.
- 🔴 **Câu trả lời không bao giờ cũ hơn lần hỏi** (quy tắc đúng–sai, không phải tối ưu): một lần đọc chỉ nhận những lần hỏi
  đang chờ lúc nó BẮT ĐẦU; lần hỏi tới khi nó đang bay phải chờ lần đọc kế. Người vừa cược hay vừa được trả không bao giờ
  được trả lời bằng số dư đọc trước đó. Không kết quả nào được giữ lại cho lần hỏi sau.
- **Ngân sách của một lần HỎI:** tối đa 5 s — trong hàng và trong lần đọc của nó cộng lại — rồi hỏng như một truy vấn hết
  giờ (lỗi tạm thời), đúng như khi nó còn là một truy vấn riêng. Lần hỏi bị bỏ (hết ngân sách, socket đóng) không huỷ lần đọc
  của những lần hỏi khác, và nếu chưa lần đọc nào nhận nó thì không tốn lần đọc nào. Lần hỏi HẾT ngân sách mà không lần đọc
  hỏng nào nói thay cho nó — chờ trong hàng chưa lần đọc nào nhận, **hoặc hết giờ BÊN TRONG một câu lệnh mà rồi câu lệnh ấy
  vẫn quay về** (soát B2-4: trường hợp sau trước đây không dòng nào nói) — được đếm vào `asks|late` và vào **một dòng
  Warning gộp, nhiều nhất 10 s một dòng** ("… ask(s) went unanswered since the last line like this one: each waited out the
  database budget before a read answered it"), mỗi lần hỏi **một lần** dù bao nhiêu câu lệnh đã chở nó (soát B-4, B2-4).
- 🔴 **Ngân sách của một câu lệnh ĐỌC là 1 s — ít hơn hẳn 5 s của lần hỏi. Hết 1 s, câu lệnh bị BỎ LẠI và các lần hỏi
  của nó ĐI TIẾP trong câu lệnh kế của làn** (`CoalescedRead.Budget`; soát B-1, rồi B2-1). Ngân sách HUỶ một câu lệnh; nó
  không làm trình điều khiển quay về. Trên một kết nối "chết không báo", câu lệnh chỉ kết thúc ở command timeout của chính
  nó cộng connect timeout của bể (`BoundedStatements`, trên): **8 s** cho lần đọc số dư, 33 s cho câu lệnh giữ mặc định của
  bể, 45 s trước khi có các giới hạn ấy (đã đo). Các làn thì ít. Bản của B-1 trả làn lại ở đúng 5 s — bằng ngân sách của lần
  hỏi — nên làn được trả lại **không còn gặp lần hỏi nào của đợt ấy còn sống**: bốn kết nối chết là lỗi của MỌI lần hỏi, cứ
  bốn kết nối một ngân sách (trước khi gộp, một kết nối chết chỉ làm hỏng một lần hỏi). Test đỏ của B2-1: mỗi làn rút phải
  một kết nối không bao giờ trả lời, lần đọc KẾ của mỗi làn cũng vậy, trình điều khiển chịu thua sau 8 s, 100 lần hỏi đến
  cùng khoảnh khắc ⇒ **100/100 hỏng**. Nay cả 100 được trả lời sau hai ngân sách đọc:
  - **vì sao 1 s — đo, không đoán** (`realtime.balance.read.duration`, số mới: câu lệnh của một lần đọc, từ lúc lần đọc bắt
    đầu tới lúc trình điều khiển quay về, tính cả lúc chờ cửa). Trên máy này, chế độ "đợt trên host" (CPU 15–40 %): 39.563 /
    35.724 / 30.064 lần đọc trong ba lượt — p50 0,78–0,82 ms, p99 2,8–3,5 ms, p99,9 20–31 ms, dài nhất 152 / 177 / 171 ms,
    không lần nào quá 250 ms; chế độ thứ nhất với máy ở 75–100 % CPU: dài nhất 110 / 53 / 161 ms; một câu lệnh 1.000 người
    đứng riêng 4,6–15,1 ms. Trên staging (10.000 người, V16 lượt 3 và 4): lần HỎI lâu nhất trong bộ đọc — không ngắn hơn
    lần đọc của nó — là 763 và 940 ms trong 983.982 và 973.393 lần, ở những giây cả host khựng (pong 0,74 s, một lần GC
    0,7 s). ⇒ 1 s = 5,6 lần lần đọc dài nhất từng đo ở đây (177 ms trong ~114.000 lần), ~50 lần p99, và vừa trên cú khựng
    tệ nhất của cả host trên staging. Năm ngân sách đọc vừa một ngân sách hỏi. Bỏ nhầm một câu lệnh còn sống chỉ tốn THÊM
    một câu lệnh, không tốn lần hỏi nào (mục "tươi") — nhờ vậy con số được đặt sát cú khựng của staging;
  - hết 1 s, câu lệnh bị **bỏ lại** cùng giấy phép cửa của nó (trả khi trình điều khiển quay về ⇒ trần của cửa vẫn đúng:
    mỗi câu lệnh có giấy phép riêng), và các lần hỏi nó chở mà chưa có câu trả lời **không bị làm hỏng**: chúng vào câu lệnh
    kế của làn, cùng những lần hỏi đang chờ. Một kết nối chết tốn của làn một ngân sách đọc, và của các lần hỏi đúng chừng
    ấy thời gian. Một dòng Warning gộp, nhiều nhất 10 s một dòng: "… read(s) of … key(s) did not come back within 1000 ms
    since the last line like this one: each is left behind with its place at the database door, and its asks go in the
    next read";
  - 🔴 **tươi (i): câu lệnh bị bỏ lại mà RỒI VẪN quay về với kết quả thì trả lời các lần hỏi CỦA CHÍNH NÓ còn chưa có câu
    trả lời — LẤY, không vứt.** Câu lệnh nào về trước thì trả lời lần hỏi ấy, đúng một lần. Vì sao không cũ: cả hai câu lệnh
    đều được GỬI sau khi lần hỏi được hỏi (lần hỏi nằm trong lô mà mỗi câu lệnh được dựng từ đó), nên không câu trả lời nào
    cũ hơn lần hỏi của nó; lần hỏi tới SAU thì chỉ có trong câu lệnh sau, câu lệnh trước không bao giờ chạm tới nó. Vì sao
    không vứt: vứt thì một DB trả lời mỗi câu lệnh sau 2 s thành DB không trả lời ai — câu lệnh nào cũng bị bỏ ở giây 1,
    câu kế ở giây 2, cho tới hết ngân sách của lần hỏi (test của host "DB trả lời mỗi truy vấn sau 3 s thì `LogIn` vẫn được
    ngay lần đầu" giữ đúng điều này). Câu lệnh bị bỏ lại quay về với LỖI thì không làm hỏng ai (các lần hỏi của nó đã là
    của câu lệnh khác); lỗi "DB vắng" thì dòng "bị bỏ lại" đã nói đủ, còn lỗi **khác** — dữ liệu hỏng, thiếu bảng — vẫn được
    ghi **một dòng Error, nhiều nhất 10 s một dòng** ("… read(s) left behind at a read's budget came back failed, for a
    reason other than the database being unavailable, …"): một lần đọc hỏng không được trốn sau sự chậm của chính nó;
  - **trần (ii): mỗi làn được bỏ lại 2 câu lệnh** (`CoalescedRead.LeftBehindALane`) — đủ để MỌI làn gặp kết nối chết hai lần
    liên tiếp mà vẫn phục vụ được các lần hỏi của mình trong ngân sách của chúng (đúng trường hợp của test đỏ) ⇒ **ba giấy
    phép mỗi làn ở mức xấu nhất**. Chạm trần thì làn CHỜ — chờ câu lệnh của nó, lâu bằng trình điều khiển, hoặc chờ một câu
    lệnh đang bị bỏ lại quay về để có chỗ bỏ câu này; trong lúc đó các lần hỏi nó giữ hết giờ theo ngân sách riêng, các lần
    hỏi trong hàng chờ một làn khác;
  - **(iii)** lần hỏi được hỏi lại N lần **không sống quá ngân sách của chính nó** (đồng hồ của lần hỏi, đặt một lần), và
    chỉ được đếm, đo **một lần** — câu lệnh nào (hay ngân sách) kết thúc nó cũng vậy;
  - **cái giá, nói thẳng:** một DB chậm mà còn sống — mọi câu lệnh đều lâu hơn 1 s — bị hỏi mỗi lô tới **ba lần** (câu lệnh
    của làn và hai câu bị bỏ lại), trên ba giấy phép mỗi làn và không hơn. Đó là giá của việc phân biệt kết nối chết với
    kết nối chậm chỉ bằng thời gian; `realtime.balance.reads.left` đếm nó;
  - huỷ bộ đọc chờ cả các câu lệnh bị bỏ lại (không kết nối nào còn bị dùng sau khi host đã huỷ); lỗi khi BÁO kết quả của
    một câu lệnh bị bỏ lại làm bộ đọc — và host — dừng, như lỗi của một làn.
- 🔴 **Phần của các bộ đọc ở cửa — con số DUY NHẤT, viết ở `DatabaseGate.ReadersAtWorst`; mọi nơi khác chỉ chép lại** (soát
  B2-5):

  | Bộ đọc | Làn | Đang bay | Bị bỏ lại (tối đa) | Giấy phép, xấu nhất |
  |---|---:|---:|---:|---:|
  | số dư (`BalanceReader`) | 4 | 4 | 8 | **12** |
  | vị thế (`TaiXiuPositionReader`) | 2 | 2 | 4 | **6** |
  | cả hai | 6 | 6 | 12 | **18 / 24** |

  ⇒ ở mức xấu nhất còn **6** giấy phép cho phần còn lại của cửa (mở socket, hai lần đọc của `LogIn`, chat, chi tiết phiên,
  lịch sử cược) — chỉ tới đó khi 18 kết nối chết không báo cùng nằm trong tay các bộ đọc; khi không câu lệnh nào treo, các
  bộ đọc giữ nhiều nhất 6 và còn **18**. Đường TIỀN không qua cửa này (cược, quyết toán, lease dùng kết nối cửa không đếm).
- **Hàng chờ không cần trần riêng — nhưng trần của nó KHÔNG phải "chừng hai ngân sách"** như bản trước viết: mỗi socket chỉ
  có một lần hỏi đang chờ (vòng VIỆC), một lần hỏi sống tối đa một ngân sách (5 s), và làn đi qua lần hỏi nào đã bị bỏ thì
  bỏ nó ⇒ hàng không quá **số lần hỏi của các socket trong (một ngân sách hỏi + quãng dài nhất không làn nào đi qua)**.
  Quãng ấy là một ngân sách ĐỌC (1 s) chừng nào làn còn được bỏ câu lệnh lại; khi bộ đọc đã bỏ đủ trần và mọi làn đang chờ
  thì dài bằng thời gian trình điều khiển quay về — 8 s với các lần đọc có giới hạn như số dư ⇒ nhiều nhất **ba lần hỏi mỗi
  socket** (≤ 75.000 mục ở trần 25.000 socket, mỗi mục vài từ máy).
- **Lỗi:** lần đọc hỏng làm hỏng đúng các lần hỏi của nó, mỗi lần hỏi nhận chính lỗi của lần đọc (nên `LogIn` vẫn phân biệt
  "DB vắng" với "lỗi khác" như cũ), và ghi **một dòng cho lần đọc** — Warning khi DB vắng, Error khi lý do khác — thay cho một
  dòng mỗi lần hỏi. Lần hỏi nhận lỗi TRƯỚC, dòng log SAU (§4.5.4). Người không có tài khoản sổ cái: lần hỏi của người đó
  hỏng (bất biến gãy, không bao giờ là số 0), những người đọc cùng vẫn được trả lời. Người có nửa bộ tài khoản làm hỏng cả câu
  lệnh của sổ cái ⇒ các khoá của câu lệnh được đọc lại **theo nửa**, xuống tới đúng khoá hỏng (soát B-5): một người hỏng
  giữa 1.000 người là **21 câu lệnh** thay cho 1.000 câu lệnh một người của bản trước, chỉ lần hỏi của chính người đó hỏng;
  một dòng Error cho cả lượt chia (dữ liệu của một người đã hỏng — việc của người trực). Không có bước này thì một tài khoản hỏng đóng 1011 cả nghìn `LogIn` đọc cùng nó ở mỗi đợt.
- **Vòng đời:** các làn là vòng lặp do `BackgroundLoops` giám sát (một làn chết ⇒ host chết, như lượt quét); đọc tiếp suốt lúc
  xả (socket còn mở vẫn `LogIn` và hỏi `310`); dừng khi host bị huỷ — lần hỏi còn chờ kết thúc như bị huỷ. Việc huỷ **không
  ném lỗi**: callback huỷ của mã khác ném thì ghi một dòng Error, và chính dòng ấy nằm trong `catch` của nó — một bộ ghi log
  ném cũng không thành lỗi của việc huỷ (soát B-6).
- **Một cơ chế:** `CoalescingReader<TKey, TValue>` — lần đọc theo khoá khác là một lớp con vài chục dòng với khoá, hai con số
  và câu lệnh gộp của nó, không phải cơ chế thứ hai. Lớp con thứ hai đã có: **`TaiXiuPositionReader`** — vị thế của chính
  người chơi trong một ván, thứ ảnh chụp `1005` hiện (khoá = ván + người; 2 làn × 1.000 cặp; "không cược" là một câu trả
  lời, không phải một khoá bị bỏ sót) — đã dựng, đã test, host đã chạy nó; cùng ngân sách đọc, cùng quy tắc bỏ lại và cùng
  trần như số dư (một lớp cơ sở: 2 làn, 4 câu lệnh bị bỏ lại, 6 giấy phép ở mức xấu nhất). **Chưa nối vào người kể:** việc
  nối đã làm xong, có test và số đo, rồi được GỠ lại theo yêu cầu tiết chế của chủ dự án (2026-10-10: chỉ làm phần cần
  thiết) — nằm ở backlog, khôi phục bằng cách áp lại commit `6c40184` (THIET-KE-P5 §4.12, dòng "Bão `1005`").
- **Số đo — mỗi số đứng ở đâu:**
  - `realtime.balance.read.players` — số người mỗi lần đọc; `count` = số lần đọc (toàn 1 dưới một đợt hỏi nghĩa là lại mỗi
    lần hỏi một lần đọc);
  - `realtime.balance.asks{outcome: answered|failed|late}`;
  - `realtime.balance.ask.duration` — **bên trong bộ đọc**: từ lúc hỏi tới lúc câu trả lời (hay lỗi, hay hết ngân sách) được
    ĐẶT cho lần hỏi. Nó KHÔNG phải "phần của host trong độ trễ `310`" như bản trước viết: nó dừng trước khi vòng VIỆC của
    socket chạy tiếp, và không thấy lúc khung `310` chờ tới lượt mình — ở 30 ms nó không nói gì về một host mà thread pool
    đang giữ câu trả lời lại (soát B-4);
  - `realtime.balance.read.duration` (mới, đợt 3) — câu lệnh của một lần ĐỌC: từ lúc lần đọc bắt đầu tới lúc trình điều
    khiển quay về (về với làn, hay sau khi đã bị bỏ lại), tính cả lúc chờ cửa: con số mà ngân sách 1 s của một lần đọc được
    đặt theo; `realtime.balance.reads.left` (mới) — số lần đọc bị bỏ lại ở ngân sách ấy (host khoẻ: 0);
  - `realtime.refresh.duration` — từ lúc khung `310` được vòng ĐỌC của socket giải mã xong (dấu `ReadAt`) tới lúc câu trả
    lời được xếp vào hàng gửi của socket ấy — chờ vòng VIỆC, chờ bộ đọc, và lượt chạy tiếp đều nằm trong. **KHÔNG phải trọn
    phần của host trong một `310`** như bản trước viết (soát B2-5): nó bỏ ngoài hai lượt qua thread pool ở hai mép socket —
    lượt của vòng ĐỌC trước khi khung được giải mã (khung còn nằm trong tầng truyền), và lượt của vòng GỬI sau khi câu trả
    lời vào hàng — cả hai đi qua đúng cái pool mà một đợt làm đầy (con số chở một khung từ lúc đọc tới lúc gửi là của pong:
    `realtime.pong.duration`). `310` không được trả lời, hay câu trả lời không vào được hàng gửi (socket bị đóng vì quá
    chậm), thì không được đo — điều kiện ấy nay có test giữ. Còn lại của độ trễ bộ sinh tải thấy: hai lượt ấy, hàng gửi,
    Caddy, mạng, và chính bộ sinh tải.
- **Đo — đợt 1 (2026-10-10, `BalanceReadBenchmarkTests`, chế độ thứ nhất: pool rảnh, mọi lần hỏi cùng lúc; PostgreSQL thật,
  cửa 24, bể 40; máy 12 CPU đang bận việc khác — tải CPU 20–88 % trước mỗi lượt; 15 đợt mỗi đường, hai đường xen kẽ từng
  đợt; bộ đọc lúc đó: 2 làn):** 10.000 lần hỏi cùng lúc — mỗi lần hỏi một lần đọc: 10.000 câu lệnh, câu trả lời cuối sau
  597–698 ms; đọc gộp: 18–45 câu lệnh, câu trả lời cuối sau 63–100 ms, trong đó lần hỏi cuối được tiến trình đo **hỏi xong**
  ở 42–78 ms (sàn của chính tiến trình đo, không DB không bộ đọc: 23–40 ms). 25.000 lần hỏi: 1,52–1,54 s → 160–195 ms.
- **Đo — đợt 2 (2026-10-10, sau V16 lượt 3; cùng máy, tải CPU ghi theo từng phép đo; PostgreSQL 18 cục bộ). HAI chế độ, và
  số nào cũng phải nói nó của chế độ nào:**
  - *Chế độ thứ nhất — pool rảnh, mọi lần hỏi cùng một khoảnh khắc* (`BALANCE_BENCH=1`; CPU 53–66 %). Bộ đọc cuối cùng
    (4 làn, làn rảnh nhận ngay): **10.000 lần hỏi** — câu trả lời cuối sau 81–127 ms kể từ đầu đợt, trong đó lần hỏi cuối
    được HỎI xong ở 67–124 ms; từ lúc hỏi tới câu trả lời p50 3–6 ms, p99 16–37 ms, tối đa 20–46 ms; trong bộ đọc p50
    3–5 ms, p99 11–34 ms. **25.000 lần hỏi** — câu trả lời cuối sau 234–310 ms (hỏi xong ở 232–304 ms); tối đa từ lúc hỏi tới
    câu trả lời 30–55 ms; trong bộ đọc p50 5–6 ms, p99 20–34 ms. Với 2 làn: trong bộ đọc p99 64–123 ms (10.000) và
    135–172 ms (25.000).
  - *Chế độ "đợt trên host"* (`BALANCE_BENCH_HERD=1`, chạy với `DOTNET_PROCESSOR_COUNT=8`: pool 8–14 luồng như container
    trên VPS; mỗi lần hỏi đến cách nhau 50 µs hoặc rải trong 500 ms; pool lúc nào cũng có ≥ 2.000 việc xếp sẵn — các khung
    của chính đợt ấy; mỗi câu trả lời được đo lúc tiếp diễn của người hỏi CHẠY, tức "tới tay"). Bộ đọc cuối cùng, CPU
    53–84 %, trung vị của 10 đợt qua ba lượt đo: từ lúc hỏi tới lúc tới tay p50 2,5–3,2 ms, **p99 29–68 ms** (từng đợt:
    17–178 ms); trong bộ đọc p50 1,3–1,7 ms, p99 7–13 ms; 1.350–1.800 câu lệnh cho 10.000 lần hỏi. "Câu trả lời cuối tới
    tay" ở chế độ này (0,6–1,4 s) là của chính hàng việc giả 2.000 mục, giống nhau cho mọi cách báo — nó dùng để SO các
    cách, không phải để đọc như độ trễ của host. Số làn, xen kẽ, CPU 18 → 71 % (hỏi tới tay p50 / p99 · trong bộ đọc p50 / p99 ·
    số câu lệnh): 2 làn 4,7 / 43,4 · 2,2 / 11,6 · 628; **4 làn 3,0 / 24,7 · 1,6 / 7,1 · 1.437**; 8 làn 1,7 / 24,8 · 1,3 /
    8,7 · 5.446.
  - *Một câu lệnh đứng riêng* (bài đo in ra, trung vị của 50 lần; hai lượt — CPU 90 % · CPU 30–40 %): 1 người 0,76 · 0,72 ms;
    100 người 1,21 · 0,98; 500 người 3,05 · 2,00; 1.000 người 5,75 · 3,66; 2.500 người 15,4 · 8,08; 5.000 người 29,5 ·
    16,8; **10.000 người 62,2 · 33,2 ms** — tuyến tính, 3–6 µs mỗi người + 0,7 ms. Nhiều câu lệnh 1.000 người cùng lúc (đo
    một lần, CPU 90 %, bằng bản vá thử không nằm trong cây): 2 câu 334 người/ms, 4 câu 564, 8 câu 918.
  - **Từ đó, thời gian tới câu trả lời CUỐI của một đợt** (mọi lần hỏi đã xếp hàng): 10.000 người = 10 lần đọc trên 4 làn ≈
    **18 ms** câu lệnh; 25.000 người = 25 lần đọc ≈ **45 ms**. Đo được (chế độ thứ nhất, tối đa từ lúc hỏi tới câu trả
    lời): 20–46 ms và 30–55 ms. Phần còn lại của 250 ms (phán quyết V16) không nằm trong bộ đọc: nó là vòng VIỆC của socket
    giữa lúc host phát `1002`/`1004` cho 10.000 zone (`realtime.refresh.duration` đo), rồi đường socket và bộ sinh tải.
- **Đo — đợt 3 (2026-10-10, bộ đọc cuối cùng: ngân sách đọc 1 s, bỏ lại và hỏi lại; cùng máy, các agent khác đang build và
  chạy test — CPU 44–76 % lúc đo; mỗi bài đo hai lượt):**
  - *Bộ đọc số dư, chế độ "đợt trên host", đo lại trên bản cuối* (10.000 lần hỏi, 10 đợt mỗi kiểu, trung vị của hai lượt):
    cùng lúc — hỏi tới tay p50 2,4 ms, p99 23,5–30,0 ms (từng đợt 11,7–141,5); trong bộ đọc p50 1,3 ms, p99 5,7–6,2 ms;
    1.785–1.903 câu lệnh; rải 500 ms — 2,3–2,4 / 20,6–26,1 ms; trong bộ đọc 1,3–1,4 / 4,5–6,2 ms; 1.678–1.686 câu lệnh.
    34.229 / 34.475 lần đọc: p50 0,82–0,86 ms, p99 3,5–4,3 ms, p99,9 24–43 ms, dài nhất 189–190 ms; **0 lần bị bỏ lại**.
    Không chậm hơn bản của đợt 2 (3,0 / 24,7 · 1,6 / 7,1 · 1.437): ngân sách đọc không chạm tới một host khoẻ.
  - *Bão `1005` — vị thế của chính người chơi: mỗi ảnh chụp một lần đọc qua cửa (cách người kể ĐANG đọc) so với hỏi qua bộ
    đọc (cách của việc nối đang nằm ở backlog) — con số việc nối sẽ mua được* (`PositionReadBenchmarkTests`,
    `POSITION_BENCH=1`, `DOTNET_PROCESSOR_COUNT=8`; PostgreSQL thật, cửa 24, bể 40; 200.000 vị thế trong bảng, 20.000 trong
    ván được hỏi, cứ hai người hỏi thì một người có cược; **10.000 lần hỏi cùng lúc** — một lần đổi màu, mọi client gửi lại
    `1005`; 10 đợt mỗi đường, hai đường xen kẽ; chế độ "đợt trên host": pool 8–14 luồng, luôn ≥ 2.000 việc xếp sẵn, mỗi
    người hỏi làm 50 µs với câu trả lời của mình). Mỗi lần hỏi do một luồng của pool hỏi khi tới lượt — như vòng VIỆC của
    socket hỏi một `1005` — trung vị của 10 đợt, hai lượt đo (trong ngoặc: thấp nhất – cao nhất của từng đợt):

    | Đường | Câu lệnh | Hỏi xong lúc | Câu trả lời cuối tới tay | Hỏi → tới tay p50 / p99 |
    |---|---:|---:|---:|---:|
    | mỗi ảnh chụp một lần đọc qua cửa (hiện nay) | 10.000 | 754 · 788 ms (594–1.118) | **813 · 874 ms** (749–1.264) | 7,6 · 16 / 68 · 82 ms |
    | đọc gộp (khi nối) | **105 · 133** (29–146) | 205 · 234 ms (132–321) | **304 · 282 ms** (205–434) | 28 · 18 / 119 · 117 ms |

    ⇒ 75–95 lần ít câu lệnh hơn, câu trả lời cuối sớm hơn ~3 lần, và cửa DB giữ 2 giấy phép thay cho cả 24 trong suốt đợt.
    **Từng lần hỏi thì KHÔNG nhanh hơn** (p50 18–28 ms so với 8–16 ms; p99 ~118 ms so với 68–82 ms): các lần hỏi đến dồn (hỏi
    xong trong 0,2 s thay cho 0,8 s — một lần hỏi nay chỉ là một lần ghi vào hàng) và xếp chờ hai làn; đường cũ rải 10.000
    câu lệnh qua 24 giấy phép suốt 0,8 s. Cái được là cả đợt xong sớm và cửa DB rảnh cho việc khác, không phải độ trễ của
    một `1005`. Cùng bài đo với cách hỏi của bài đo số dư (MỘT luồng ngoài pool hỏi hết): 10.000 → 580–627 câu lệnh (334–734),
    câu trả lời cuối 2.596–2.670 → 517–569 ms — nhưng ở đó đường cũ bị chính luồng ấy kìm lại (nó tự gửi từng câu lệnh: hỏi
    xong ở 2,6 s), hai đường không gặp cùng một đợt; số để đọc là bảng trên.

**Thử lại:** nghỉ 0,5 → 1 → 2 → 4 → 8 → 8… giây, mỗi lần nhân với một hệ số ngẫu nhiên đều trong [0,5; 1,5]. Nguồn ngẫu
nhiên được tiêm vào; test dùng dãy cố định. Đây không phải RNG quyết định tiền, nên không cần RNG mật mã.

**Log 503 khi mở socket** (điều kiện (6)): mỗi loại lỗi ghi tối đa **một dòng mỗi 10 s**, kèm số dòng đã bị nén. Số lượng
đầy đủ nằm ở số đo `realtime.admissions{outcome}`. Số đo này đếm mọi lần mở socket theo kết quả: `accepted`, `rate-limited`
(429), `no-login` (401), `unavailable` và `failed` (503), `not-served` (404), `not-websocket` (400) — trừ lần mở mà client bỏ
đi giữa lúc truy vấn kiểm phiên đang chạy: không kết quả nào, chỗ sức chứa vẫn được trả (P4.6 vòng 4). Ở P4.1 dòng đầu mỗi
cửa sổ giữ nguyên câu chữ P3; các dòng sau kết thúc bằng "; N more refused for it since the last line".

### 4.4 Đường báo liên tiến trình (`IClusterBus`)

```csharp
// Port (Platform.Core). Published AFTER the change committed; never blocks, never throws on the caller's path —
// a full queue drops the event (counted, logged once): every receiver has its own reconciliation path.
public interface IClusterBus
{
    void Publish(ClusterEvent clusterEvent);
    // Handlers run in arrival order. Resynced() is raised after every (re)connection of the listener, a payload that
    // cannot be read, and payloads dropped on arrival because the handlers fell behind.
    IDisposable Subscribe(IClusterEventHandler handler);
}
```

**Bản cài đặt PostgreSQL:**
- **Kênh** `platform_events`. Tải mỗi lần báo ≤ 7.900 byte (PostgreSQL cho tối đa 8.000), là JSON có phiên bản, nhiều sự
  kiện một tải: `{"v":1,"e":[{"t":"login.ended","ids":[…],"r":3},{"t":"player.locked","p":42},…]}` (`ClusterEventCodec`).
- **Tiến hoá (mở rộng trước, dùng sau):** lúc đổi màu, bản cũ còn chạy vài giây tới vài phút bên cạnh `api`/`worker` mới
  (`rollout.sh`), lâu hơn nếu đổi màu hỏng — mọi thay đổi dưới đây phải để bản cũ đọc được cái bản mới ghi:
  - **Thêm** một loại sự kiện, một trường, một lý do kết thúc phiên (`LoginEnd`, `revoke_reason`): bản đầu dạy mọi bên ĐỌC
    nó, bản sau mới GHI/PHÁT nó. Bên đọc đã chịu được cái nó chưa biết: loại sự kiện lạ và trường lạ bị bỏ qua; lý do lạ
    trong `login.ended` đọc thành `Unknown` (không ai dùng lý do — DB quyết, §4.5.3). P4.6 vòng 5 (B5-1): trước đó lý do lạ
    làm cả tải "không đọc được" (mất luôn các sự kiện đi cùng), và mã lạ đọc từ DB ném lỗi — một phiên như thế làm hỏng mọi
    lượt quét của host và đóng `LogIn` của nó bằng 1011 mãi.
  - **Mã thu hồi lưu ở `identity.login.revoke_reason`** chung dải số với các lý do tính ra (`Locked` 4 … `Unknown` 7): mã mới
    lấy số **từ 8 trở lên** — không bao giờ 0, không bao giờ 4–7. Bản nào cũng chỉ tin những mã chính nó lưu
    (`LoginStateSql.EndOf`, hôm nay 1–3); mã khác — của bản mới hơn, hay một mã đặt sai số — đọc thành `Unknown` ngay trong
    SQL, nên mọi vị từ (socket, access token, refresh, quét) cũng đóng. P4.6 vòng 6 (B6-1): trước đó chỉ mã ngoài 0–7 đọc
    thành `Unknown`; mã 0 đọc thành **còn sống** ở mọi vị từ (mở thay vì đóng), mã 4 thành `Locked`. `revoke_reason` có CHECK
    nên giá trị mới cần migration: cổng quay lui chặn quay về bản không biết migration đó.
  - **Bỏ hay đổi kiểu một trường** của loại sự kiện đã biết: bản đầu thôi ĐÒI nó (đọc khi có, có mặc định), bản sau mới thôi
    GHI nó; đổi kiểu = một trường mới tên khác. Bên đọc hôm nay đòi đủ mọi trường (`GetProperty`): thiếu hay sai kiểu là cả tải
    "không đọc được" — mất các sự kiện đi cùng, và mỗi tải như thế kéo một lần quét bù.
  - **Phiên bản phong bì `v`** không tăng khi bản cũ còn nghe: bản cũ thấy MỌI tải là "không đọc được". Phong bì không tương
    thích đi kênh mới, phát song song với kênh cũ trong một bản (mở rộng), rồi mới bỏ kênh cũ (thu hẹp).
  - **`player.status`** khác 1 là `Locked` ở mọi bản (`p.status <> 1`; CHECK hôm nay cho 1–2), cả ở đăng nhập bằng mật khẩu
    (`LoginStateSql.IsActive`; P4.6 vòng 7, B7-1: trước đó đăng nhập chỉ coi 2 là khoá — trạng thái lạ mở một phiên mà mọi vị
    từ sau đó đọc là khoá): trạng thái mới CHẶN người chơi thì an toàn sẵn; trạng thái mới vẫn CHO chơi phải dạy bên đọc trước
    (§4.5.5).
- **Gửi:**
  - Có một hàng giới hạn và một vòng gửi cho mỗi tiến trình. Vòng gửi chạy `SELECT pg_notify($1,$2)` trên một kết nối lấy
    từ bể, ở chế độ giao dịch tự động. Lệnh này **không bao giờ** nằm trong giao dịch tiền (S5).
  - Gửi hỏng thì thử lại vài lần có độ lệch ngẫu nhiên; vẫn hỏng thì bỏ, đếm vào số đo `cluster.bus.dropped` (lý do
    `send-failed`; hàng đầy là `queue-full`) và ghi log. Đơn vị là **sự kiện như bên nhận đếm**: một `login.ended` dài bị
    cắt thành nhiều mảnh thì đếm theo mảnh (trước soát P4.6 vòng 2, một tải hỏng đếm 1 dù chở tới 256 sự kiện).
- **Nghe:**
  - Một kết nối **riêng, ngoài bể** (`Pooling=false`, `application_name = platform-bus-listener` ngay từ lúc mở) giữ lệnh
    `LISTEN`. Yên lặng 30 s thì hỏi `SELECT 1` (hạn 5 s) để phát hiện kết nối đã chết — không dùng TCP keepalive. Mất hay
    dừng thì kết nối đóng hẳn: một kết nối trong bể trả về bể khi chưa đứt (lần hỏi quá hạn lúc DB quá tải) vẫn còn
    `LISTEN` và còn tên tới lần dùng sau, bị móc "mất bus" giết lây và nhận mọi tải mà không ai đọc (soát P4.6 vòng 2).
  - Mất kết nối thì nối lại có độ lệch ngẫu nhiên, rồi phát `Resynced` để các bên nhận **quét bù ngay**. `Resynced` còn
    phát sau một tải không đọc được và sau khi hàng nhận (10.000 tải) đầy phải bỏ tải; ba nguyên nhân đếm riêng:
    `cluster.bus.connections`, `cluster.bus.unreadable`, `cluster.bus.overflowed`.
- **Số đo:** meter `Platform.Cluster` (`ClusterBusMetrics`), có ở mọi host chạy bus (`api`, `worker`, `gamehost`). Dòng số
  đo của `gamehost` mang số của bus cùng host; số của `api`/`worker` ra ngoài khi có bộ thu (P7) — tới lúc đó, ở đó chỉ có
  dòng log (hàng đầy, gửi hỏng).
- **Ngữ nghĩa:**
  - Báo tới mọi tiến trình đang nghe, theo thứ tự `COMMIT`.
  - Báo **có thể mất** trong lúc đang nối lại. Không chỗ nào được dựa vào bus để làm cho **đúng**, chỉ để làm cho **nhanh**.
- **Đường thay thế:** đổi bản cài đặt sang Redis pub/sub hoặc NATS khi số đo cho thấy cần. Dấu hiệu:
  - `NOTIFY` thành nút thắt: khoá toàn cụm lúc `COMMIT`, hàng đợi 8 GB;
  - hoặc có từ hai `gamehost` trở lên phục vụ song song lâu dài với lưu lượng phát tán lớn.

  Interface và các bên nhận giữ nguyên. Cách này đúng quyết định Q4: hoãn Redis cho tới khi có số đo.

| Sự kiện | Ai phát | Khi nào | Nội dung |
|---|---|---|---|
| `login.ended` | `api` | sau `COMMIT` của: đăng nhập bằng mật khẩu (thu hồi phiên cũ), đăng xuất, refresh token bị dùng lại | `loginIds[]`, `reason` |
| `player.locked` | P8: API quản trị (P4: chỉ test) | sau `COMMIT` lệnh khoá | `playerId` |
| `player.balance` | `worker` (bộ nhận outbox thật, 4.6) | sau khi đọc lại số dư từ sổ | `playerId`, `gold`, `goldSeq`, `safe`, `safeSeq` |
| `lobby.ticker` | P8 (P4: chỉ test) | — | các dòng chữ chạy (`104`) |
| `player.inbox` | `api` / `worker` (thư, tin — HOP-DONG-TAI-KHOAN-SANH §3.4) | `pg_notify` TRONG giao dịch gửi / đọc / xoá thư, xem tin | `p`, `u` (thư chưa đọc), `n` (có tin mới) |
| `lobby.news` | `worker` (lệnh `lobby-news`; P8 sau) | `pg_notify` TRONG giao dịch đăng tin | — |

*Đã làm ở P4.4:* `player.balance` (`p`, `g`, `gs`, `s`, `ss`) do `worker` phát (bộ nhận outbox thật, 4.6), phát bằng
`PublishAsync` — có chờ, hỏng thì ném lỗi cho bản tin outbox thử lại; `Publish` không bao giờ ném vẫn dùng cho các sự kiện còn lại.
`lobby.ticker` (`lines`) — chữ chạy quá một tải 7.900 byte bị từ chối lúc phát, không bao giờ bị cắt đôi. Chữ tiếng Việt đi
nguyên UTF-8 (không thoát `\uXXXX`, mỗi ký tự 6 byte).

### 4.5 Phiên đăng nhập và đá phiên

#### 4.5.1 Quy tắc (D1 — phương án đề xuất)

**Một người chơi có tối đa một phiên đăng nhập sống** (một dòng `identity.login`).
- Đăng nhập hoặc đăng ký bằng mật khẩu sẽ tạo phiên mới và **thu hồi mọi phiên khác** của người đó, với lý do mới
  3 = "bị thay", trong **cùng một giao dịch**.
- Các tab cùng trình duyệt dùng chung một phiên (vì chung localStorage), nên **vẫn chơi song song** như P3.
- Mở lại tab hay tải lại trang (`loginToken`) không tạo phiên mới, nên không đá ai.

**Bất biến giữ bằng DB:**

```sql
CREATE UNIQUE INDEX uq_login_one_live ON identity.login (player_id) WHERE revoked_at IS NULL;
-- ck_login_revoke_reason: IN (1, 2) → IN (1, 2, 3)   -- 3 = replaced by a newer password sign-in
```

- Phiên đã hết hạn theo thời gian nhưng chưa bị thu hồi vẫn bị chỉ mục này tính. Lần đăng nhập mới sẽ thu hồi luôn những
  phiên đó.
- Hai lần đăng nhập cùng lúc của một người: giao dịch khoá dòng `identity.player` trước (`FOR NO KEY UPDATE`), nên chúng
  chạy lần lượt. Chỉ mục là lưới an toàn cuối cùng.
- **Migration:** trước khi tạo chỉ mục, thu hồi (lý do 3) mọi phiên sống trừ phiên mới nhất của mỗi người. Việc này chỉ
  chạm tới các tài khoản thử của giai đoạn lab; ghi vào NHAT-KY.

**Vì sao không làm "mỗi tab một phiên"** (câu cũ: "mỗi tài khoản một phiên trên mỗi zone", KE-HOACH:131):
- Khi bị đá với lý do 4, client ghi `IS_LAST_LOGIN_SUCCEED="false"` vào bộ nhớ **dùng chung** (C2), nên tab còn lại mất
  khả năng tự nối lại và tự đăng nhập. Muốn làm được thì phải thêm lý do mới và câu chữ mới ở client.
- Ràng buộc "mỗi người chỉ ngồi một ghế, một bàn" thuộc **tầng phòng** (P6), không thuộc tầng socket.

#### 4.5.2 Bảng ánh xạ

| Chuyện gì xảy ra | Sự thật nằm ở | Khung gửi trên socket sảnh | `LogIn` lại bằng chữ ký cũ |
|---|---|---|---|
| Đăng nhập bằng mật khẩu ở máy hoặc trình duyệt khác | `revoke_reason = 3` | `[2,true,4]` | `[1,false,0,"","",D3-a]` |
| Đăng xuất ở một tab khác cùng trình duyệt | `revoke_reason = 1` | `[2,true,0]` | `[1,false,…,D3-b]` |
| Refresh token bị dùng lại (nghi bị lộ) | `revoke_reason = 2` | `[2,true,1]` | `[1,false,…,D3-c]` |
| Tài khoản bị khoá | `player.status` khác 1 (hôm nay 2; §4.4) | `[2,true,1]` | `[1,false,…,D3-d]` |
| Phiên hết hạn 30 ngày | thời gian | `[2,true,0]` | `[1,false,…,D3-e]` |

**Sau khi đá, ở mọi dòng trong bảng:**
- Phiên của zone bị xoá, kể cả chữ ký minigame mà socket đang "nhớ".
- Phiên bị gỡ khỏi sổ, và socket quay lại **hạn đăng nhập 60 s**: không đăng nhập lại thì bị đóng (C5). Từ P4.6 (soát
  vòng 1) hạn này áp cho **mọi** lần socket không còn zone nào đăng nhập — bị đá, `LogOut`, `LogIn` bị từ chối: trước đó
  `LogOut` thường giữ socket mãi như P3, ra khỏi sổ nên trần 16 zone không đếm, một tài khoản lấp được trần socket của máy.
  Lần đăng nhập lại của client (`LogOut` rồi `LogIn` ngay trên cùng socket) không bị ảnh hưởng. Soát vòng 2: hạn đó chưa đủ —
  `LogIn` rồi `LogOut` lặp lại mỗi < 60 s vẫn giữ socket mãi, vì sổ chỉ đếm zone đang đăng nhập (chỗ chỉ có trong chớp mắt giữa
  hai khung). Nay trần đếm **chỗ của socket** (`SocketRegistry.Hold`): mỗi socket một chỗ dưới phiên nó xác thực gần nhất, giữ
  qua `LogOut` và `LogIn` bị từ chối tới khi socket đóng hoặc xác thực sang phiên khác; quá 16 ⇒ socket cũ nhất bị đóng.
- Socket minigame của cùng phiên cũng làm đúng như vậy, nhưng **không gửi khung**, vì client bỏ qua (C4).

**Nhàn rỗi 7 ngày:** socket đang đăng nhập được tính là **đang dùng**. Lượt quét cập nhật `last_used_at` của mọi phiên có
socket, tối đa một lần mỗi giờ cho mỗi phiên. Người đang chơi không bao giờ bị hết hạn vì "nhàn rỗi".

#### 4.5.3 Một lần đá đi như thế nào (ví dụ lý do 4)

1. **`api`, lệnh `SignIn`** — một giao dịch: khoá `player` → thu hồi phiên cũ (lý do 3) → tạo phiên mới → `COMMIT`. Sau đó
   `bus.Publish(login.ended{[cũ], 3})`.
2. **Mỗi `gamehost` nhận sự kiện:**
   - Hỏi DB một lần cho cả lô để biết phiên nào thật sự đã kết thúc, và vì sao.
   - Ghi **bia mộ** cho `LoginId` đó, giữ ít nhất hai chu kỳ quét.
   - Với mọi kết nối có zone đăng nhập bằng phiên đó, đẩy việc `Kick(loginId, reason)` vào **hàng VIỆC** của kết nối.
3. **Vòng VIỆC của kết nối** chạy tuần tự cùng `LogIn` / `LogOut`:
   - Zone vẫn thuộc phiên đó thì: xếp khung `[2,true,4]` (chỉ trên socket sảnh), xoá phiên của zone, gỡ khỏi sổ, đặt lại
     hạn đăng nhập.
   - Hàng VIỆC đã đầy thì đóng socket ngay. Phiên đã kết thúc, nên đóng là kết quả đúng.
4. **Thứ tự, đúng với C6:** câu trả lời `[2,true,0]` cho một `[2,"Simms"]` đang chờ đi **trước** khung đá, vì cùng một hàng
   FIFO. `LogIn` mà client gửi ngay sau đó bị từ chối kèm thông điệp D3-a.
5. **Bia mộ chặn một cuộc đua:** `LogIn` đọc DB ngay trước khi lệnh thu hồi `COMMIT`, nhưng tới lúc vào sổ thì sự kiện đã
   tới. Lúc vào sổ, nếu gặp bia mộ thì đá ngay.

#### 4.5.4 Lượt quét — đường làm cho đúng

- **Khi nào:** mỗi **30 s**, và ngay sau mỗi lần bus nối lại.
- **Làm gì:**
  1. Gom mọi `LoginId` đang có zone đăng nhập trên tiến trình này.
  2. Hỏi DB theo lô 1.000 (`l.id = ANY($1)`, đi theo khoá chính), dùng **đúng** vị từ "phiên sống" của mọi chỗ khác. Phiên
     không còn trong DB (đã bị dọn sau 180 ngày) được coi là đã kết thúc.
  3. Phiên đã kết thúc: đá như bước 2–3 của 4.5.3, lý do theo bảng 4.5.2.
  4. Phiên còn sống, có socket, mà `last_used_at` cũ hơn 1 giờ: cập nhật `last_used_at`.
- **Chi phí:** 10.000 phiên = 10 truy vấn khoá chính mỗi 30 s, chạy ở làn **nền** của cửa DB.
- **DB lỗi:** bỏ lượt, ghi một dòng log, lượt sau làm lại. Không đá ai chỉ vì DB lỗi — chỉ đá khi DB **trả lời** rằng phiên
  đã hết.
- **Vòng lặp chết (lỗi không đường nào lường trước):** hai vòng lặp (lượt quét; kiểm `login.ended`) do `BackgroundLoops`
  giám sát như bus — một vòng kết thúc sớm ⇒ dịch vụ lỗi ngay, host dừng (xả 1012 trong 10 s), Docker khởi động lại. Chọn có
  chủ ý (P4.6 vòng 3, A3-2): lượt quét là đường làm cho ĐÚNG của việc đá phiên, phục vụ tiếp mà không có nó là im lặng mất bảo
  đảm "≤ 30 s"; giá là ~10–20 s gián đoạn khi chỉ có một màu (khởi động lại vòng lặp kèm số đo thì người chơi không thấy gì,
  nhưng bảo đảm chỉ còn trong log). Hôm nay không đường nào tới được (mọi lệnh ngoài `catch` đã soát; chỉ một logger ném lỗi
  mới làm được); P5 xét lại cho từng bên nhận mới của bus khi có đường tiền.
- **Tác vụ theo từng socket — hành động trước, dòng log sau (P4.6 vòng 7–10, A7-2, A8-1, A8-2, A9-1, A9-3, A10-1):** trên
  mọi đường mà một lỗi ở đó không tự kết thúc phiên — bộ giám sát, hai hạn đăng nhập, lần xin đóng từ luồng khác, bộ cắt,
  phần dọn kết nối, callback đẩy của sảnh — lần xin đóng, đóng, cắt (`socket.Abort`) và giải phóng đi trước dòng log kể về
  nó; cờ "đang chờ đẩy số dư" của sảnh thì trả về trong `finally`, sau dòng log của lần đẩy bị bỏ — dòng đó ném lỗi cũng
  không để sảnh kẹt (cờ chữ chạy trả về trước dòng của nó). Lý do đóng ("no login", "replaced", "login ended") do CHÍNH socket bị đóng ghi, sau khi lần đóng của nó đi:
  lần xin đóng từ luồng khác — `LogIn` của socket mới khi đá socket cũ, lượt quét hay bus khi đá theo phiên — chỉ xin, không
  ghi. Một lần chào đẩy (số dư, chữ chạy) tới mọi sảnh được báo đủ dù một sảnh ném lỗi (lỗi gom lại, báo sau) — cả lượt đọc
  lại số dư khi bus nối lại: mọi người chơi được chào, lỗi báo trên dòng riêng dù lượt kết thúc thế nào (xong, cơ sở dữ
  liệu hỏng, máy dừng), không lẫn với lỗi đọc cơ sở dữ liệu, lượt vẫn được đo (vòng 10: một sảnh ném lỗi làm dừng cả lượt,
  mọi người chơi sau nó không được chào, dòng log nói số dư không đọc được; vòng 11: lỗi của lượt bị máy dừng cắt ngang
  không được báo). Giải phóng (`Released`: chỗ dưới phiên, sảnh, đếm phiên) chạy dù vòng lặp, bộ ghi, bộ cắt hay callback của
  token huỷ của PHIÊN (mã của luồng khác: Npgsql, handler P5) gặp gì khi chính phiên huỷ — ở phần dọn và ở bộ cắt; bộ cắt
  huỷ token TRƯỚC rồi mới `Abort` (vòng lặp thấy lần huỷ nó chờ, không phải lỗi của lần cắt), và `Abort` dù callback đó ném
  hay chặn; lỗi của callback đi tiếp tới endpoint sau giải phóng. Trong vòng đọc và vòng làm việc, dòng log trước lần đóng
  là được: lỗi ở đó tự kết thúc phiên — vòng đọc thì endpoint huỷ kết nối (1006), vòng làm việc thì `catch` của nó đóng
  1011 — và phần dọn vẫn giải phóng. Trước đó, một dòng ném lỗi trước hành động để lại socket "xác sống" — trả ping, không
  trả gì khác, giữ chỗ — và bỏ qua giải phóng. Hôm nay không dòng log
  nào ở production ném được (bộ ghi JSON nuốt lỗi ghi): đây là luật cho mọi lỗi không đường nào lường trước, logger và
  callback ném lỗi chỉ là cách test tiêm lỗi.
- 🔴 **Callback của token huỷ không bao giờ được ném lỗi — ở MỌI tiến trình (luật cho P5; P4.6 vòng 10–11, A10-3):** phần
  dọn và bộ cắt của phiên chịu được lỗi đó chỉ để không mất chỗ. Lần huỷ do HẸN GIỜ chạy callback trên luồng hẹn giờ của
  pool, nơi không ai bắt: lỗi đó làm CHẾT tiến trình (đã đo: một callback ném dưới ngân sách 5 s của `DatabaseWork`, đồng
  hồ thật, tiến trình thoát sau 5 s). Các lần huỷ do hẹn giờ hôm nay: ở gamehost — ngân sách 5 s của một truy vấn
  (`DatabaseWork`), hạn nhận vào (`RealtimeEndpoints`), phần chia của lượt xả (`SocketDrain`): chết thì mọi socket 1006,
  không lượt xả nào chạy; ở worker — hạn xử lý mỗi thông điệp outbox (`OutboxRelay`, `HandlerTimeout` 10 s), nối vào token
  của MỌI `IOutboxHandler` — nơi các bên nhận đường tiền của P5 sẽ chạy: chết thì thông điệp được giao lại, worker chết lại,
  outbox đứng. Hôm nay mã của ta không đăng ký callback nào; handler P5 (gamehost hay worker) đăng ký qua một lối tự bắt và
  ghi lỗi của callback.
- **Bảo đảm:**
  - Phiên kết thúc tới được socket đang mở trong **≤ 30 s**, kể cả khi mọi báo đều mất.
  - Bình thường chỉ mất vài mili-giây.
  - **Trừ lúc xả (§4.7.1; P4.6 vòng 6, A6-3):** bus, lượt quét và đẩy số dư là dịch vụ nền, dừng ngay lúc `SIGTERM` (các dịch
    vụ dừng song song), còn socket sống thêm phần của người tham gia xả (≤ 60 s) cộng cửa sổ 10 s ⇒ phiên kết thúc trong lúc đó
    không đá được socket cũ tới khi nó bị đóng 1012; ở màu mới, `LogIn` kiểm lại DB. P4 chưa có người tham gia: hở ≤ 10 s. P5
    (người tham gia tới 60 s): tiền vẫn an toàn nhờ lớp thứ ba dưới đây; P5 quyết có giữ lượt quét, đẩy và bus chạy tới hết xả
    không.
- **Lớp thứ ba, từ P5, cho tiền:** mọi lệnh làm di chuyển tiền kiểm "phiên còn sống và tài khoản đang hoạt động" ngay
  **trong chính giao dịch tiền**, bằng một phép nối theo khoá chính. Như vậy tiền không bao giờ đi nhân danh một phiên đã
  hết, dù báo hay lượt quét có chậm tới đâu.

#### 4.5.5 Vị từ "phiên sống" viết ở một chỗ

Mọi đường hỏi phiên còn sống hay vì sao hết dùng chung một đoạn SQL (`LoginStateSql.EndOf` / `IsLive`; P4.6 vòng 8 sửa
danh sách cũ "bốn đường"):
- `LogIn` của socket và lý do của nó (`AuthenticateSocketAsync`, `WhyLoginEndedAsync`);
- `loginToken`, `refreshToken` (`ResumeAsync`, `RefreshAccessTokenAsync`, qua `RefreshTokenRowSql`);
- access token của lệnh REST (`AuthenticateAccessTokenAsync`);
- lượt quét (`CheckLoginsAsync`) và lần chạm của nó (`TouchLoginsAsync`).

Đăng nhập bằng mật khẩu không hỏi phiên mà hỏi người chơi, theo cùng quy tắc trạng thái (`LoginStateSql.IsActive`). Phiên chỉ
mở khi thông tin đăng nhập còn hiện hành DƯỚI khoá dòng người chơi, ngay trước khi mở: mật khẩu trước — hash vừa kiểm phải
còn là hash đang lưu; đã đổi (đặt lại mật khẩu, hay lần băm lại của một lần đăng nhập khác cùng mật khẩu) thì đọc và kiểm lại
MỘT lần, đổi lần nữa thì trả "hệ thống bận" — rồi trạng thái; mật khẩu trước để người không còn giữ mật khẩu hiện hành không
được biết tài khoản bị khoá. Lần băm lại (tham số băm cũ) tính ngoài khoá, ghi dưới chính khoá đó. P4.6 vòng 8: trạng thái
đọc trước bước băm mật khẩu (~66 ms), một lần khoá commit ở giữa thì mở một phiên mọi vị từ đọc là bị khoá, các phiên khác bị
thu hồi; vòng 9: lần băm lại ghi đè vô điều kiện, một lần đặt lại mật khẩu commit ở giữa bị xoá mất; vòng 10: mật khẩu cũ
vẫn mở được một phiên 30 ngày sau khi bị đặt lại. Mọi kết quả khác "đã mở" đều từ chối; "bận" vì đổi hai lần ghi một dòng
cảnh báo (vòng 11).

🔴 **Luật cho mọi lần đổi mật khẩu (P8: đặt lại, đổi mật khẩu; SQL tay của người vận hành):** MỘT giao dịch READ COMMITTED
(mặc định — không bao giờ REPEATABLE READ hay SERIALIZABLE) mà câu lệnh ĐẦU TIÊN khoá dòng người chơi bằng một kiểu xung đột
với `FOR NO KEY UPDATE` của lần đăng nhập — `UPDATE identity.player …`, hoặc `SELECT … FOR UPDATE | FOR NO KEY UPDATE | FOR
SHARE` (KHÔNG `FOR KEY SHARE`) — rồi mới thu hồi các phiên của nó. Bảo đảm "không phiên nào mở trên mật khẩu đã đổi" chỉ
đứng được khi đó. Thu hồi trước, hay khoá bằng `FOR KEY SHARE`: lệnh thu hồi chạy trong lúc một lần đăng nhập đã qua khoá đang
mở phiên và không thấy phiên đó — phiên sống 30 ngày trên mật khẩu cũ, đúng lỗi vòng 10 — hoặc deadlock với nó (P4.6 vòng
11). REPEATABLE READ hay SERIALIZABLE: lệnh thu hồi đọc ảnh chụp lấy TRƯỚC khi chờ khoá, cũng không thấy phiên đó, và vẫn
commit (vòng 12). Test của P8: lần đổi mật khẩu chồng lên một lần đăng nhập đang chạy, theo cả hai thứ tự, ở đúng mức cô lập
P8 dùng, không thử lại, với một người chơi KHÔNG còn phiên sống nào — còn phiên sống thì lần đăng nhập thu hồi nó, lệnh thu
hồi gặp lỗi 40001, và một lần thử lại che mất lỗ hổng.

*Đã làm ở P4.2:* đường thứ hai không còn. Từ 4.5.6, cửa mở socket nhận wsToken của **mọi** phiên có thật, nên
`IsLiveHandleAsync` đổi thành `IsKnownHandleAsync` và không dùng vị từ nữa. Ma trận vẫn chạy cửa mở socket qua mọi trạng
thái, nhưng ghim kết quả mới: chỉ trạng thái "không tồn tại" bị từ chối.

Có một bài test ma trận chạy mọi đường qua 13 trạng thái: sống, thu hồi 1, thu hồi 2, thu hồi 3, khoá, đăng xuất rồi khoá,
hết hạn tuyệt đối, nhàn rỗi, không tồn tại, ba mã thu hồi bản này không lưu — 8 của một bản mới hơn, 4 trùng số một lý do
tính ra, 0 (P4.6 vòng 6) — và khoá bằng một trạng thái bản này không biết (3; vòng 8). Mọi đường phải cho cùng một kết quả.
Đăng nhập bằng mật khẩu không hỏi phiên mà hỏi người chơi: cùng quy tắc trạng thái (`LoginStateSql.IsActive`), test riêng ở
`SignInTests` — trạng thái lạ (vòng 7), lần khoá commit trong lúc băm mật khẩu (vòng 8), lần đặt lại mật khẩu commit trong lúc
đó, có và không có lần băm lại, kèm khoá (vòng 9–10), lần băm lại cùng mật khẩu của một lần đăng nhập khác, hash tham số cũ
được làm mới (vòng 10), và hash đổi hai lần trong lúc đăng nhập — trả "bận", không mở phiên (vòng 11).

#### 4.5.6 Mở socket bằng wsToken của phiên đã kết thúc

**Hiện nay:** trả 401. Client thử lại mỗi 10 s trong khoảng 17 phút, màn che nhấp nháy, và không bao giờ biết vì sao (C10).

**Đề xuất:**
- Mở socket chỉ cần wsToken thuộc **một phiên có thật**, dù phiên còn sống hay đã kết thúc.
- Lệnh `LogIn` mới là chỗ quyết định, và khi từ chối thì **kèm lý do** theo bảng 4.5.2.

**Vì sao vẫn an toàn:**
- wsToken không phải bí mật (đã chốt ở P3), nên việc này không mở thêm quyền nào.
- Socket không đăng nhập được vẫn bị đóng sau 60 s.
- Giới hạn số lần mở socket theo IP giữ nguyên.

### 4.6 Lệnh sảnh

| Lệnh | Hướng | Làm gì | Ghi chú |
|---|---|---|---|
| 100 | S→C | như P3 | — |
| 104 | S→C | gửi sau `100` như P3. **Đẩy lại** cho cả sảnh qua chủ đề `lobby` khi có dòng chữ chạy mới (nội dung do P8 cấp); mỗi sảnh mang `ur` / `na` CỦA NÓ (HOP-DONG-TAI-KHOAN-SANH §3.4) | `bcm` luôn là mảng chuỗi |
| 300 | C→S | trả `{cmd:300, rs:[]}` | client thôi hỏi 5 s/lần (C13), nhẹ tải hơn P3 |
| 307 / 308 / 313 | C→S | trả `{cmd:<x>, mgs:D3-f}` | gỡ được màn che (C14). P6 thay bằng vào bàn thật |
| 310 | C→S, S→C | **Hỏi:** như P3, đọc gộp với mọi sảnh hỏi cùng lúc (`BalanceReader`, §4.3). **Đẩy:** khi `player.balance` tới, mọi zone sảnh của người đó (mọi tab, trên mọi `gamehost`) nhận `[5,{cmd:310,As:{gold,safe}}]` nếu số thứ tự mới hơn số đã đẩy | luôn đủ `gold` và `safe` (C12). Sự kiện cũ tới muộn không làm số dư lùi lại |
| 309 | — | không làm | mã chết (C15) |

**Bộ nhận outbox thật** thay cho `LedgerTransactionAppliedAcknowledgeOnlyHandler`:
1. Đọc lại sổ theo `transactionId`, đúng hợp đồng `IOutboxHandler`: tải của bản tin chỉ là thông báo, không phải bằng chứng.
2. Lấy những người chơi có tài khoản `player_main` / `player_safe` bị giao dịch đụng tới.
3. Đọc số dư hiện tại và `entry_seq` của **cả hai** tài khoản.
4. Phát `player.balance`, gộp sao cho mỗi tải ≤ 7.900 byte.

Phát hỏng thì ném lỗi để outbox thử lại (quy tắc 19). Bản tin trùng không gây hại, vì bên nhận so số thứ tự.

*Đã làm ở P4.4 (2026-10-07):*
- **Số dư so theo vị trí, không theo lúc tới.** Mọi lần đọc lấy số dư chính và két trong **một ảnh chụp**, kèm `entry_seq` của
  từng tài khoản (`ReadPlayerBalancesAsync` → `PlayerBalances`). Cặp A "mới hơn" cặp B khi A tiến ở ít nhất một tài khoản và lùi
  ở không tài khoản nào (`IsNewerThan`). Hai ảnh chụp của cùng một cụm không bao giờ chéo nhau, nên luật này luôn quyết được; cặp
  hiện ra luôn là cặp thật của một thời điểm (không ghép vàng của lúc này với két của lúc khác).
- **Mỗi sảnh nhớ cặp nó đang hiện** (`LobbyMember.Shown`, chỉ vòng VIỆC đọc/ghi). Mọi nguồn — `LogIn`, `310` hỏi, `player.balance`,
  lần đọc lại sau khi bus nối lại — chỉ thay bằng cặp mới hơn. `310` hỏi trả **cặp đang hiện**: số vừa đọc, trừ khi một lần đẩy đã
  hiện số mới hơn.
- **Vào sổ trước khi đọc.** Sảnh vào `LobbyDirectory` ngay khi `LogIn` biết người chơi, **trước** lần đọc số dư: thay đổi commit sau
  lần đọc được đẩy tới (xếp sau `LogIn` trên vòng VIỆC), thay đổi trước đó đã có trong lần đọc — không có khe nào. Rời sổ khi
  `LogOut`, bị đá, `LogIn` hỏng sau khi đã vào, socket kết thúc. Lần đăng nhập lại là một chỗ MỚI: thứ gửi cho phiên cũ không tới
  phiên mới.
- **Đẩy là việc của vòng VIỆC** (loại −2 số dư, −3 chữ chạy), đúng thứ tự với `LogIn`/`LogOut`, bằng bộ mã của `LogIn` sảnh (C11).
  Mỗi loại tối đa một việc chờ mỗi sảnh, việc đó lấy giá trị mới nhất lúc tới lượt. Hàng việc đầy (client làm ngập) ⇒ bỏ, đếm
  `dropped`, **không bao giờ đóng socket**; lần đẩy sau hoặc `310` kế tiếp mang số đúng. `sent` chỉ đếm khi hàng GỬI đã nhận
  khung: socket đã quyết đóng (xả, bị thay, chậm) thì hàng gửi từ chối, đếm `dropped` (P4.6 vòng 4: trước đó đếm `sent` cả lúc
  ấy — một lần xả 20k sảnh thổi phồng `sent`). Hàng gửi đầy (client thôi đọc) thì đóng "too slow" như mọi câu trả lời.
- **Bus nối lại ⇒ đọc lại** số dư của mọi sảnh trên tiến trình (1.000 người một truy vấn, làn nền của cửa DB), trên vòng riêng —
  không giữ bus. DB lỗi ⇒ bỏ lượt (một dòng log): `310` kế tiếp của mỗi sảnh vẫn đọc thẳng sổ.
- **Bộ nhận outbox thật** (`LedgerBalancePublisher`, worker): chỉ đọc `transactionId` của bản tin; đọc lại sổ (người chơi bị chạm +
  số dư hiện tại của họ trong một ảnh chụp); phát bằng `PublishAsync` — có chờ, hỏng thì ném ⇒ bản tin chờ thử lại (quy tắc 19).
  Bản tin không có `transactionId` đọc được ⇒ ghi Error rồi xác nhận (không thử mãi). Giao dịch không chạm người chơi ⇒ không phát.
- `300` / `307` / `308` / `313`: gộp từng lệnh, **chung** ngân sách `LobbyQuery` (10 rồi 1/s). `309` không phục vụ (C15).
- **Chữ chạy chỉ nằm trong bộ nhớ** (`TickerBoard`): rỗng sau mỗi lần khởi động, tới sự kiện `lobby.ticker` kế tiếp. Nguồn nội dung
  và việc nạp lúc khởi động / khi bus nối lại là của P8 (4.11).
- Bộ mã JSON viết ký tự ngoài ASCII thành `\uXXXX` (mặc định của System.Text.Json); `JSON.parse` của client đọc cả hai, khung vàng
  ghim đúng như thế.
- Số đo: `realtime.pushes{kind: balance|ticker, outcome: sent|stale|gone|dropped}`, `realtime.lobby.resync.duration`,
  `realtime.badge.asks{outcome: queued|dropped}` (chuông đọc sau LogIn — HOP-DONG-TAI-KHOAN-SANH §3.4).
- e2e: V15 dùng móc phía host `ledger-transfer` → lệnh `e2e-transfer` của worker (`HarnessTransfer`: giao dịch sổ thật, chỉ người
  chơi `e2e` + 9 chữ số, ≤ 1.000 xu, tự đánh thức relay); V1 mở Tiến Lên ở tab thứ ba và bấm đúng nút chơi nhanh của prefab.

**Khung vàng** (cả hai bộ mã):
- `300` với **một hàng giả** có đủ các ô `inc, gid, rid, b, sid, Mu, uC, mM, mMBI, MMBI, hpwd, hg, rMt`. DTO này P6 mới dùng
  thật, nhưng cặp `MMBI` / `mMBI` được khoá ngay từ P4.
- Câu trả lời lỗi của `307` / `308` / `313`.
- `310` chủ động đẩy.
- `104`.
- `[2,true,0|1|4]`.
- `[1,false,…]` với từng lý do.

### 4.7 Xả êm và triển khai không làm rơi socket

#### 4.7.1 Khi một `gamehost` nhận `SIGTERM`

1. **`ApplicationStopping` → bật cờ "đang xả".** Ngay sau đó Kestrel **đóng cổng nghe**. Lần mở socket mới gặp lỗi kết nối,
   và Caddy **thử upstream khác** (Caddy luôn được phép thử lại khi lỗi xảy ra lúc kết nối tới upstream; cần
   `lb_try_duration` > 0). Socket được nhận đúng lúc này (truy vấn kiểm phiên của nó còn chạy khi cờ bật) bị đóng 1012 ngay:
   client đã đăng nhập thì nối lại (vá 5.1); client đang đăng nhập lần đầu (lúc tải trang) thì `LogIn` đầu tiên không kịp trả
   lời và nó hiện popup "Có lỗi xảy ra trong quá trình đăng nhập", người chơi bấm lại là vào màu mới. Hiếm — lần mở trang phải
   trùng vài mili giây kiểm phiên lúc `SIGTERM` — nên **chấp nhận** (P4.6 vòng 4, A4-1).
2. **Người tham gia xả** (từ P5 là các actor ván): ngừng mở ván mới, kết thúc hoặc huỷ-hoàn ván dở. Chạy lần lượt, **đủ mọi
   người**: một người hỏng thì ghi Error rồi chạy tiếp người sau, và bước 3 vẫn chạy (P4.6 vòng 4: trước đó một người hỏng là
   bỏ luôn những người sau, không socket nào được báo 1012 — Kestrel cắt hết ở giây 75, 1006). Cả nhóm có chung **60 s đầu**
   của 75 s (`SocketDrain.ParticipantsShare` = 75 − cửa sổ 10 − ân hạn đóng 5): quá đó thì người đang chạy bị bỏ lại chạy một
   mình (ghi Warning), người sau được gọi với token đã huỷ, và socket vẫn có đủ cửa sổ — P4.6 vòng 5: một người không nghe
   token giữ cả nhóm và mọi socket tới khi Kestrel cắt. "Chạy một mình" là tới lúc tiến trình thoát — chậm nhất hết 75 s —
   rồi bị cắt giữa chừng: **P5 phải khôi phục lúc khởi động** các ván nó để dở. Cách nó kết thúc vẫn được nghe: xong thì
   Information ("finished after its share of the stop"); bỏ cuộc theo token ("gave up at its token …") hay hỏng ("failed
   after its share …") thì Error — việc nó đang làm có thể còn dở (P4.6 vòng 6, A6-2: trước đó một lần hoàn tiền ném lỗi sau
   phần của nó không để lại dấu vết nào; vòng 7, A7-1: bỏ cuộc theo token — cách .NET thường làm — bị ghi như đã xong). Người
   tới lượt khi phần chung đã hết được ghi riêng ("was given none of the participants' share"), không phải "ran out" — cả
   khi nó kết thúc ("… with none of the share of the stop"; vòng 8, A8-4). **Mỗi dòng ghi SAU việc nó kể** (P4.6 vòng 8,
   A8-2): người tham gia được "nghe" trước khi dòng về nó được ghi; một dòng ném lỗi không dừng những người sau (lỗi được gom,
   báo sau cùng); bước 3 chạy dù phần người tham gia gặp gì (phần đó không ném được: báo cáo hỏng nằm trong danh sách lỗi),
   và các lần đóng 1012 lên đường trước dòng
   "Draining" — trước đó một dòng ném lỗi là bỏ hết 1012, Kestrel cắt mọi socket ở giây 75 (1006). Trong lúc xả, bus, lượt
   quét và đẩy số dư đã dừng (§4.5.4). P4 chưa có ai tham gia, nhưng khung đã có sẵn.
3. **Đóng socket theo đợt** trong cửa sổ 10 s, mã 1012 "service restart". Mỗi socket vẫn theo luật đóng của P3: xả hàng gửi
   trước, cắt sau 5 s.
4. **Thoát.** `HostOptions.ShutdownTimeout` = 75 s, nhỏ hơn `stop_grace_period` 90 s.

Phía client: với vá 5.1, client nối lại sau 0,5–2,5 s ngẫu nhiên, thay vì tới 10 s và mất khung trong khoảng đó. Đóng theo
đợt trong 10 s cộng với độ lệch phía client giúp bản mới nhận các lần nối lại rải đều, không thành bão.

**Sóng nối lại theo địa chỉ (P4.6 vòng 5, A5-1):** mọi socket của một địa chỉ IP (nhiều người chơi chung một IP sau NAT nhà
mạng) mở lại trong ~12 s — lúc đổi màu, lúc `gamehost` sập, lúc Caddy khởi động lại. Giới hạn mở theo địa chỉ vì thế là một
**xô 1.000 lần mở, nạp 120 lần mỗi phút** (`Realtime:OpeningsBurst`, `Realtime:OpeningsPerMinute`): một sóng tới 500 người
chơi một địa chỉ vào lại ngay. Trước đó là cửa sổ cố định 120 lần/phút: người thứ 61 trở đi của một địa chỉ mất socket cả phút
mỗi lần triển khai, người cuối của 300 người mất 5 phút. Quá 500 người một địa chỉ thì phần dư vào lại với nhịp 120 lần/phút
(vòng ping của client thử mỗi 10 s). Staging nâng cả hai cho bộ sinh tải (mọi socket từ một địa chỉ), nên V9 không thấy giới
hạn này — test của nó ở `SocketProtocolTests`.

**Lần mở bị từ chối cũng tiêu xô (P4.6 vòng 6, A6-1 — chấp nhận, P7 quyết):** giới hạn chạy trước endpoint, nên lần mở bị
trả 503 (đầy; DB không trả lời) hay 401 đã lấy một lượt. Lúc DB sập — sau khi `gamehost` hay VPS khởi động lại — V8 đo 11.503
lần mở cho 5.000 socket (§12.2: ~2,3 lần mỗi socket, ~4,6 mỗi người chơi hai socket) ⇒ xô 1.000 chở ~217 người chơi một địa
chỉ qua đợt sập, không phải 500; DB trở lại thì phần còn lại vào với nhịp 120 lần/phút (~60 người/phút: người cuối của 500
chờ ~5 phút). Bao nhiêu người chơi thật chung một địa chỉ chưa đo. Đường sửa ở rìa (P7): xô lớn hơn cho lần thử lại, hoặc
không lấy lượt cho 503 "không trả lời".

#### 4.7.2 Xanh/lục

- **Compose:**
  - Hai dịch vụ `gamehost-blue` và `gamehost-green`, mỗi màu một nhãn image, cùng bí danh mạng `gamehost`.
  - Bình thường chỉ một màu chạy.
  - Trạng thái màu được lưu trên VPS: màu nào đang phục vụ, mỗi màu dùng nhãn nào. Nhờ vậy không lệnh compose nào sau đó vô
    tình tạo lại màu đang phục vụ.
- **Caddy:**
  - `reverse_proxy` với upstream động `dynamic a gamehost 8080`, làm mới mỗi 1 s, chỉ IPv4. DNS nội bộ của Docker chỉ trả
    địa chỉ của container đang chạy.
  - `lb_try_duration 5s`, cộng kiểm sức khoẻ thụ động.
  - Tài liệu Caddy ghi rõ **kiểm sức khoẻ chủ động không chạy với upstream động**. Không cần nó: bản đang xả đã đóng cổng
    nghe ngay, nên lần mở mới bị chuyển đi nhờ cơ chế thử lại.
  - `stream_close_delay 5m`: đổi cấu hình Caddy không còn cắt WebSocket (S9).
- **Triển khai `gamehost`:**
  1. Dựng màu đang nghỉ bằng image mới.
  2. Chờ healthy.
  3. Gửi `SIGTERM` cho màu cũ (xả như 4.7.1).
  4. Chờ màu cũ thoát.
  5. Kiểm phiên bản.

  Hỏng ở bất kỳ bước nào trước bước 3 thì dừng màu mới; màu cũ không bị đụng tới.
- **Hai màu chạy cùng lúc:** 160/180 kết nối DB (S11), RAM gấp đôi trần của `gamehost`. Đã tính.

#### 4.7.3 Phiên bản theo nội dung — rủi ro R7

- **Nhãn image** của mỗi dịch vụ là commit **cuối cùng chạm vào đầu vào của chính dịch vụ đó**, không phải commit HEAD.
  Đầu vào gồm:
  - thư mục project;
  - các project nó tham chiếu;
  - `Directory.*.props`;
  - Dockerfile;
  - `global.json`.
- `deploy.sh` chỉ tạo lại dịch vụ nào đổi nhãn. `api` đổi mà `gamehost` không đổi thì `gamehost` đứng yên.
- `/health/version` và `verify-revision.sh` kiểm theo nhãn này.
- Riêng `migrator` lần nào cũng chạy: migration đã áp rồi thì chạy lại không làm gì.

*Đã làm ở P4.3 (2026-10-06)* — chỗ làm thật đậm hơn hoặc khác bản thiết kế:
- **Đầu vào của nhãn** thêm `.editorconfig` (Dockerfile chép nó vào bước build) và `.dockerignore` (quyết định chép gì).
  `tools/service_tags.py` từ chối khi đầu vào còn thay đổi chưa commit, và in đủ mọi nhãn hoặc không in gì.
- **Một đường triển khai chung** `deploy/scripts/rollout.sh` cho production (`deploy.sh`) và staging (`stage.sh`): build image
  còn thiếu (mỗi nhãn một lần; hai stack chung kho image) → `up --no-build` cho `postgres migrator api worker caddy` (không bao
  giờ `--remove-orphans`) → `caddy reload` → `gamehost.sh deploy` → `verify-revision.sh`. *(Sửa 2026-10-10, soát P5.6 vòng
  3 M3-1: lệnh `up` chung đó làm Compose dừng-xoá `api`/`worker` cũ trước khi `migrator` kịp chạy; nay `postgres` → `migrator`
  một mình tới khi xong → `api worker caddy` với `--no-deps`. Xem VAN-HANH mục Triển khai.)* `tags.sh` xuất nhãn mọi dịch vụ và
  nhãn hai màu đọc từ trạng thái màu — mọi lệnh compose dựng cả tệp, cả hai màu, nên cả hai nhãn phải đúng thứ đang chạy.
- **`gamehost.sh`**: màu đã xả được **dừng, không xoá** (log còn đọc được tới lần màu đó chạy lại); màu đang phục vụ mà không
  chạy (dừng tay, hỏng) ⇒ triển khai đi qua màu nghỉ như một thay đổi, không coi là "không đổi". Healthcheck có
  `start_interval 2s`: đổi màu chờ "healthy" vài giây thay vì 15 s.
- **Caddy**: kiểm sức khoẻ thụ động `fail_duration 2s`. Bản đầu đặt 10 s; V13 cho thấy cái giá: container khởi động lại sau
  `kill -9` nghe cổng sau 1,3 s, nhưng 3 lần quay số bị từ chối lúc nó đang khởi động khiến Caddy coi upstream duy nhất là hỏng
  thêm 10 s (253 lần "no upstreams available") ⇒ người chơi quay lại sau 12 s (p50) thay vì vài giây. 2 s vẫn đủ để các lần nối
  lại trong lúc đổi màu né màu đang xả. **Phát hiện trên production:** Caddyfile gắn dạng một tệp — git thay
  tệp bằng inode mới nên container đọc mãi bản cũ; production đang chạy Caddyfile trước `d2e1e23` (khác hash, may là tương đương
  hành vi). Nay gắn cả thư mục `deploy/caddy`, mỗi rollout `caddy reload`, và `verify-revision.sh` đòi cấu hình Caddy đang chạy
  (API quản trị) **bằng đúng** Caddyfile của checkout do chính Caddy adapt — đổi tệp mà chưa reload thì đỏ. Lần triển khai P4.3
  đầu tiên vì thế tạo lại Caddy một lần.
- **`stream_close_delay` không phải mãi mãi**: hết 5 phút, Caddy đóng các socket còn giữ cấu hình cũ (1001) và client nối lại.
  Đổi Caddyfile thật ⇒ mọi socket rơi một lượt sau 5 phút; làm lúc vắng.
- **Lần chuyển đầu tiên trên production** (container `gamehost` cũ chưa có xả): socket rơi hai lượt — lúc Caddy được tạo lại, và
  lúc container cũ dừng (không có 1012). Từ lần sau, chỉ còn đường xả.

### 4.8 Hiệu năng và sức chứa

- **Phát tán:** mã hoá một lần cho mỗi bộ mã, mọi người nhận dùng chung một `byte[]`, không sao chép.
- **Pong:** trả ngay ở vòng đọc (như P3), nên độ trễ pong không phụ thuộc DB.
- **Bộ đệm nhận:** mỗi kết nối thuê một bộ đệm 8 KB từ pool và giữ suốt đời socket (P3). 20.000 socket ≈ 160 MB. P4.5 đo
  xong mới quyết có chuyển sang cách đọc không giữ bộ đệm hay không. *P4.5:* giữ nguyên — RAM `gamehost` không phải nút thắt
  (§12.2), bộ đệm này không có tham chiếu nên không làm GC chậm.
- **Trần socket mỗi tiến trình:** đặt theo số đo. Vượt trần thì từ chối mở socket bằng 503 — đây là xả tải có chủ đích, có
  số đo đi kèm. *P4.5:* `Realtime:MaxSockets` = **25.000** (`SocketCapacity`): giữ chỗ khi bắt đầu mở — **trước** truy vấn nhận
  socket — trả lại khi bị từ chối hay khi socket kết thúc; `realtime.admissions|full`; một dòng log mỗi 10 s.
- **GC:** dùng Server GC + DATAS mặc định của .NET 10; chỉ chỉnh khi số đo đòi. *P4.5 — số đo đã đòi:* **tắt DATAS, 4 heap**
  (§12.2), ghim trong `Platform.GameHost.csproj`.
- **Ping/pong (P4.5):** lối tắt `Platform.Protocol.Heartbeat` cho đúng khung ping client gửi — không dựng cây JsonNode; mọi dạng
  khác vẫn đi đường giải mã chặt (§12.2).
- **Caddy:**
  - Mỗi WebSocket qua proxy giữ hai goroutine, bộ đệm sao chép và trạng thái TLS. Ước lượng **chưa đo** là 50–100 KB mỗi
    socket, tức trần 256 MB hiện tại chỉ đủ vài nghìn socket. **Đã đo (P4.0, mục 12 bên dưới): ~110 KiB mỗi socket** —
    trần production nâng lên 3 GB.
  - Đo ở P4.0, rồi đặt trần bằng số đo cộng 50%.
  - *P4.5:* Caddy **tự đặt `GOMEMLIMIT` = 90% trần container**; gần mức đó bộ gom của nó chạy không ngừng (5–7 lõi ở ~24.000
    socket với bộ đệm chép 32 KiB). Bộ đệm chép mỗi WebSocket **4 KiB** (`stream_buffer_size`), trần production **4 GB** (§12.2).
- **Trần cổng nguồn:** Caddy nối tới mỗi `gamehost` bằng cổng nguồn tạm thời (dải `32768–60999`), nên mỗi `gamehost` sau
  một Caddy có trần khoảng **28.000 socket**. Muốn hơn thì nới `net.ipv4.ip_local_port_range` trong namespace của Caddy
  (`sysctls` của compose), hoặc thêm `gamehost`.

**Ngân sách kết nối DB:**

| Tiến trình | Bể | Ghi chú |
|---|---|---|
| `api` | 40 | — |
| `worker` | 40 | outbox, gửi lên bus |
| `gamehost` (1 bản; 2 bản lúc đổi màu) | 40 mỗi bản + 1 | cửa DB: 24 giấy phép tương tác + 2 nền; bộ gửi của bus trong bể; kết nối nghe bus riêng, ngoài bể (P4.6 vòng 2) |
| **Tổng** | 121 (162 lúc đổi màu) | ≤ 180, giới hạn của vai trò runtime |

### 4.9 Quan sát

*Chưa có (P4.6 vòng 3, A3-3 — chuyển P7):* dòng số đo CUỐI lúc dừng. `RealtimeMetricsLog` dừng cùng lúc bước xả bắt đầu
(`ServicesStopConcurrently`), nên log của màu đang xả kết thúc với socket trông như còn mở, các lần đóng 1012 của bước xả không
vào dòng nào, và khoảng ≤ 5 s cuối của bus màu đó không tới phép kiểm cấp lượt chạy. P7 (bộ thu) xả một dòng cuối SAU khi xả
xong, có hạn theo thời gian dừng.

**Số đo** — `Meter "Platform.Realtime"`:
- socket đang mở (theo đường dẫn), zone đã đăng nhập;
- khung vào / ra theo loại, số byte ra;
- độ sâu hàng gửi (lấy mẫu);
- số lần đóng theo mã và lý do;
- `LogIn` theo kết quả và thời gian;
- số lần đá theo lý do;
- thời gian chờ cửa DB, số giấy phép đang dùng;
- sự kiện bus theo loại, số lần bus nối lại;
- thời gian mỗi lượt quét và số phiên đã hết tìm được;
- độ trễ từ `COMMIT` tới lúc gửi khung đá (đo bằng mốc thời gian mang trong sự kiện).

*Đã làm ở P4.1* — các số đo của cổng:
- `realtime.sockets{endpoint}` và `realtime.sessions{zone}`;
- `realtime.frames.received{type}`, `realtime.frames.sent{type}` và `realtime.bytes.sent`;
- `realtime.send.depth`: độ sâu hàng gửi, ghi mỗi lần có một trả lời vào hàng. Cách này cho đủ phân bố mà không phải duyệt
  từng socket;
- `realtime.closes{status, reason}`;
- `realtime.login.duration{zone, result}`, với kết quả là một trong `succeeded`, `remembered`, `refused`, `over-budget`,
  `failed`, `gave-up`, `late`, `ended`;
- `realtime.pong.duration`: từ lúc đọc ping tới lúc ghi xong pong, đo ở server. Số này dùng để phân xử đuôi trễ ở §12;
- `realtime.db.gate.wait`, và số giấy phép đang dùng (nằm trong dòng số đo);
- (2026-10-10) `realtime.balance.read.players`, `realtime.balance.asks{outcome}`, `realtime.balance.ask.duration` — bộ đọc số
  dư gộp (§4.3); con số cuối là thời gian **bên trong bộ đọc**. Từ đó `realtime.db.gate.wait` đếm một lần cho mỗi lần ĐỌC
  số dư, không còn một lần cho mỗi `310`;
- (2026-10-10) `realtime.refresh.duration` — một `cmd 310` từ lúc khung được đọc khỏi socket tới lúc câu trả lời vào hàng gửi:
  phần của host trong độ trễ `310` (§4.3);
- `realtime.admissions{outcome}` (xem §4.3).

Các số đo còn lại làm cùng tính năng của chúng: đá phiên (P4.2), bus và lượt quét (P4.3), độ trễ `COMMIT` → khung đá
(P4.3–P4.4).

**Xuất số đo — đổi so với bản đã duyệt (P4.1, 2026-10-06):**
- *Bản đã duyệt:* qua một cổng nội bộ riêng, không đi qua Caddy, không publish ra ngoài, định dạng Prometheus. Thư viện chọn
  theo hai tiêu chí: có bản phát hành ổn định, và có cầu nối `Meter`. Không thư viện nào đạt tiêu chí "ổn định": exporter
  Prometheus của OpenTelemetry cho ASP.NET Core vẫn là bản beta (1.17.0-beta.1).
- *Đã làm:* `RealtimeMetricsLog` đọc chính `Meter` này ngay trong tiến trình (qua `MeterListener`). Mỗi
  `Realtime:MetricsLogSeconds` giây (production 60, staging 5, đặt 0 để tắt), nó ghi **một dòng log JSON**
  `Realtime metrics {…}` gồm:
  - bộ đếm trong khoảng vừa qua;
  - bộ đếm lên–xuống ở thời điểm ghi;
  - p50 / p99 / max của mỗi phân bố;
  - số của runtime: GC, heap, thread pool, CPU.

  Mỗi dòng phủ đúng khoảng thời gian thực đã trôi qua. Bộ nghe và đồng hồ khởi động trong `StartAsync`, vì từ .NET 10
  `ExecuteAsync` chạy trên thread pool, sau khi host đã có thể nhận socket. Cách này không thêm thư viện, không mở thêm cổng.
- *Không mất gì cho sau này:* ở P7, Prometheus, Grafana và cảnh báo gắn collector vào cùng `Meter` này, không phải đổi
  instrument nào.

**Báo cáo:** trong lúc chạy tải, `deploy/scripts/load.sh` giữ các dòng số đo của `gamehost` vào `metrics.log`.
`load-summary.py` in số đo phía server cạnh số đo của bộ sinh tải, theo từng pha.

### 4.10 Môi trường kiểm

- **Staging:**
  - Một project Compose riêng `platform-staging` trên cùng VPS: mạng riêng, không publish cổng nào, DB riêng trên tmpfs, dùng
    **cùng image** với production. *P4.5:* DB chuyển sang **volume đĩa riêng của stack**, xoá khi dỡ — V8 khởi động lại DB mà
    tmpfs mất khi container dừng, và commit phải trả fsync như production.
  - Caddy staging dùng `tls internal` với tên `staging.platform.internal`, vì `PublicOrigin` bắt buộc `https`
    (`PublicOrigin.cs`). Trình duyệt của e2e và bộ sinh tải được cài để tin CA nội bộ đó — không tắt kiểm chứng chỉ.
  - CSP `connect-src` sinh từ biến môi trường thay vì viết cứng. Test `DeployConsistency` ghim cả mẫu lẫn giá trị production.
- **e2e trước triển khai** (điều kiện (7)):
  - `tools/vps.sh stage` dựng staging đúng commit, chạy e2e P2 + P3 + P4 với cả hai bộ mã, rồi ghi kết quả theo commit.
  - `tools/vps.sh deploy` **từ chối** commit chưa có kết quả xanh.
  - *P4.6 (soát vòng 1):* kết quả ghi theo **cặp** (commit, bản client) — production là một cặp, và mỗi thay đổi một nửa
    (`deploy`, `rollback` mới, `client`, `client-rollback`) chỉ tới cặp đã qua staging cùng nhau (`stage-gate.sh`;
    trước đó một server lên cạnh client chưa từng thử cùng, hoặc ngược lại, là chạy chưa kiểm). Bốn lệnh xếp hàng qua một
    khoá production; khoá staging lấy **trước** khi dời checkout staging (trước đó lượt chờ khoá dời checkout dưới chân lượt
    đang chạy ⇒ PASS ghi cho commit không được build).
  - Production vẫn chạy e2e sau triển khai như bây giờ.
- **Bộ sinh tải `Platform.LoadGen`** (.NET, dùng chung `Platform.Protocol`):
  - Mỗi người chơi giả mở socket sảnh + socket minigame và ping 5 s một lần, giống client.
  - Đo: độ trễ ping→pong p50/p95/p99, lỗi, số lần đóng, thời gian nối lại.
  - Kịch bản:
    - giữ tải;
    - nối lại hàng loạt;
    - đổi màu khi đang có tải;
    - khởi động lại DB;
    - `kill -9`.
- **Tạo người chơi thử:** lệnh `seed` của LoadGen chỉ chạy **trong staging**.
  - Nó gọi thẳng `SignUpAsync` và tạo phiên ngay trong tiến trình, tức là đi đúng đường mã thật, chỉ không qua HTTP nên không
    vướng giới hạn IP.
  - Token ghi vào một tệp **bên trong container staging**: không vào git, không vào log.
- **Giới hạn theo địa chỉ IP** chuyển thành tuỳ chọn có kiểu, được kiểm lúc khởi động. Production giữ đúng số của P3;
  staging nâng lên cho bộ sinh tải.
- **Kỷ luật đo** (học từ `bench-ledger.sh`): chỉ đo khi máy yên, và ghi CPU/RAM của **mọi** container, kể cả bộ sinh tải.

### 4.11 Đường mở rộng (chưa làm, đã chừa chỗ)

- **Nhiều `gamehost` phục vụ cùng lúc:**
  - Chỉ cần chạy thêm container mang bí danh `gamehost`.
  - Bus, lượt quét và việc khoá "mỗi người một phiên" ở DB đều đã đúng với N bản.
  - Socket sảnh và socket minigame của cùng một người có thể nằm ở hai bản khác nhau.
- **Game chỉ được chạy một bản** (ví dụ ván Tài Xỉu chung cho mọi người, P5):
  - Giữ quyền chạy bằng **hợp đồng thuê** trong DB.
  - Lúc đổi màu, bản cũ nhả quyền khi xả, bản mới nhận ở ranh giới ván kế tiếp.
- **Phòng game bài** (P6): đặt phòng theo `servers[]` / `sid`, client đã hỗ trợ sẵn (S14). Lúc đó `307`/`308`/`313` không
  bao giờ được bỏ im lặng (C14: màn che không có hạn chờ): **ngân sách riêng**, tách khỏi `300` — bật/tắt solo/4 ở bố cục ô
  của danh sách bàn gửi `300` mỗi giây, cạn ngân sách chung rồi một `313` từ ô bàn bị bỏ, màn che đứng tới khi tải lại trang —
  và **câu trả lời có `mgs`** ở mọi nhánh không xử lý (vượt ngân sách, hàng việc đầy, chưa đăng nhập); câu chữ mới là thứ
  người chơi thấy, chủ dự án duyệt. P4 không tới được: bố cục dòng (nơi có `307`) chỉ có nút tải lại ≤ 1/giây, `rs` rỗng nên
  không có ô (P4.6 vòng 3, A3-1).
- **Lệnh game `Ordered` (P5):** khai ngân sách thì phải có hành động "đóng khi vượt" — P4 chỉ có "bỏ", nên bảng từ chối
  `Ordered` có ngân sách; câu trả lời cho lệnh game từ zone chưa đăng nhập do P5 quyết (P4 bỏ im lặng như mọi lệnh, §4.2 mục
  4). (P4.6 vòng 4, A4-3.)
- **Bus:** đổi sang Redis hoặc NATS khi có số đo (4.4).
- **Chữ chạy và thư (P8):** nguồn nội dung (trang quản trị) phát `lobby.ticker`; `TickerBoard` cần nạp từ nguồn đó lúc khởi
  động và khi bus nối lại (P4.4 giữ trong bộ nhớ, rỗng sau mỗi lần khởi động); `ur` / `na` của `104` lấy từ hộp thư thật —
  ĐÃ LÀM (HOP-DONG-TAI-KHOAN-SANH §3.4).

---

## 5. Vá client trong P4

| # | Vá | Lý do | Người chơi có thấy khác không |
|---|---|---|---|
| 5.1 | Socket sảnh hoặc minigame rơi trong lúc đang đăng nhập, mà không do client tự đóng ⇒ nối lại **một lần** sau 0,5–2,5 s ngẫu nhiên. Vòng ping giữ nguyên, làm đường dự phòng | C8: tới 10 s mất khung im lặng; từ P5, bấm cược trong lúc đó sẽ không ăn | chỉ thấy nối lại nhanh hơn |
| 5.2 | `[1,false]` tới khi sảnh đang trông như đã đăng nhập ⇒ chạy đường đăng xuất, giống khi nhận `LogOut` | C7: sảnh trông như đăng nhập cho tới khi tải lại trang | đây là sửa lỗi |
| 5.3 | `LogOut` do server chủ động gửi (lý do 0 hoặc 4) chỉ ghi cờ chung `IS_LAST_LOGIN_SUCCEED` khi phiên đang lưu trong localStorage là **của chính tab này** (so token tab đang giữ với token đã lưu) | C2: hai tài khoản ở hai tab, hoặc vừa đăng nhập lại ở tab khác ⇒ tab bị đá phá luôn tab kia | không |
| 5.4 | Lý do và câu chữ mới cho "đăng nhập ở tab khác" — **chỉ làm nếu D1 chọn B** | — | có |

Mỗi vá được ghi vào `docs/VA-CLIENT.md`, kèm bước e2e và phép đột biến của nó.

*Đã làm ở P4.2 (vá client #2, `docs/VA-CLIENT.md`):* 5.2 và 5.3, và thêm một vá thứ ba bắt buộc đi kèm: `LogOut` do server
chủ động gửi cũng **đóng hai socket**, như `logoutLocally`. Không có nó, C5 + 4.5.6 thành vòng lặp: server đóng socket bị đá
sau 60 s, lần quay lại tab kế tiếp (khi tab khác đã lưu `"true"`) nối lại và đăng nhập lại phiên đã chết ⇒ popup từ chối ở
mỗi lần quay lại. Quy tắc 5.3 áp cho **mọi** chỗ một phiên của tab kết thúc ghi cờ (`[1,false]`, `LogOut` lý do 4,
`onLoggedOut` của sảnh và của danh sách bàn), không chỉ `LogOut` của server: cùng một lỗi C2.

---

## 6. Khi có sự cố

| Sự cố | Hệ thống làm gì |
|---|---|
| DB chậm hoặc sập | Như P3: `LogIn` chờ tối đa 10 phút; mở socket trả 503. Cửa DB giữ số kết nối không vượt số giấy phép. Thử lại có độ lệch ngẫu nhiên. Lượt quét bỏ lượt, không đá ai |
| Bus mất kết nối | Nối lại có độ lệch ngẫu nhiên, rồi quét bù ngay. Trong lúc mất, việc đá chậm tối đa một chu kỳ quét |
| `api` chết sau `COMMIT`, trước khi kịp báo | Lượt quét bắt được trong ≤ 30 s |
| Có ai đó cầm vai trò runtime gửi sự kiện giả | Muốn đá phải được DB xác nhận. Số dư giả chỉ ảnh hưởng hiển thị, không đụng tiền — nhưng nằm trên màn hình tới khi sảnh đó đăng nhập lại: một `player.balance` giả mang `gs`/`ss` lớn thắng mọi số dư thật đến sau, và `310` trả cặp đã nhớ (quy tắc B2, soát P4.6 vòng 1; đính chính ở vòng 2) |
| `gamehost` bị `kill -9` | Client nối lại (≤ 2,5 s nhờ vá 5.1) sang màu còn sống hoặc sang bản vừa khởi động lại. Ở P4 không có trạng thái nào chỉ nằm trong RAM |
| `SIGTERM` | Như 4.7.1 |
| Đổi cấu hình Caddy | `stream_close_delay` giữ WebSocket sống |
| Client đọc chậm | Hàng gửi 256 khung đầy ⇒ đóng "too slow" (P3) |
| Nối lại hàng loạt | Đóng theo đợt 10 s + độ lệch phía client + cửa DB |
| Đầy trần socket | Từ chối mở bằng 503, số đo báo |

---

## 7. Kiểm chứng và đột biến

Mọi bài kiểm dưới đây chạy trên **staging trước**, rồi mới chạy lại phần e2e trên production sau khi triển khai.

| # | Kiểm bằng hiện vật | Đột biến (phải ĐỎ) |
|---|---|---|
| V1 | Client thật, cả hai bộ mã: đăng ký → sảnh hiện số dư đúng sổ cái → mở danh sách bàn (`rs` rỗng, client **không** hỏi lại: ≤ 1 khung `300` trong 12 s) → bấm chơi nhanh (hiện D3-f, màn che gỡ) | tắt MessagePack ⇒ client MessagePack không vào được sảnh; bỏ trả lời `300` ⇒ bước đếm khung đỏ |
| V2 | Khung vàng ở cả hai bộ mã cho mọi khung của P4 (4.6) | `MMBI` → `mmbi`; dùng chính sách đặt tên camelCase; bỏ `safe` khỏi `310` đẩy |
| V3 | Hai ngữ cảnh trình duyệt A và B, cùng tài khoản. B đăng nhập ⇒ A nhận `[2,true,4]` trong ≤ 1 s và hiện thông báo. A tải lại trang ⇒ thấy màn đăng nhập. B không bị ảnh hưởng | bỏ thu hồi phiên cũ ⇒ A tải lại vẫn vào sảnh. Tắt bus ⇒ bước "≤ 1 s" đỏ, bước "≤ 30 s" vẫn xanh (chứng minh lượt quét là lưới an toàn) |
| V4 | Hai tab cùng trình duyệt chơi song song (bước 10 của P3 giữ nguyên). Tab 2 đăng xuất ⇒ tab 1 về sảnh chưa đăng nhập trong ≤ 1 s, không có popup | gửi lý do 4 thay cho 0 ⇒ đỏ |
| V5 | Khoá tài khoản bằng SQL của vai trò quản trị (không phát sự kiện) ⇒ trong ≤ 30 s socket nhận `[2,true,1]`; `LogIn` minigame "từ bộ nhớ" sau đó bị từ chối. *P4.2:* client (vá #2) đóng socket minigame khi bị đá, nên e2e đưa lại chữ ký đó trên một socket minigame **mới** (bị từ chối "Tài khoản đã bị khoá."); phần "từ bộ nhớ" ghim ở test server (`A_login_ended_elsewhere_kicks_…_the_minigame_forgets_its_signature`, đột biến d12) | không xoá chữ ký minigame đang nhớ; tắt lượt quét |
| V6 | Máy A mất mạng đúng lúc B đăng nhập. A có mạng lại ⇒ mở socket được (không bị 401) → `LogIn` bị từ chối với D3-a → client về giao diện đăng xuất (vá 5.2), màn che không nhấp nháy | trả 401 như P3 ⇒ đếm được > 1 lần mở lại trong 30 s |
| V7 | Giết kết nối `LISTEN` bằng `pg_terminate_backend` ⇒ bus tự nối lại. Một lần thu hồi xảy ra trong lúc mất bus được đá trong ≤ 2 s sau khi nối lại | bỏ quét bù sau khi nối lại ⇒ phải đợi tới lượt quét định kỳ |
| V8 | 5.000 socket, rồi khởi động lại DB ⇒ số kết nối DB của `gamehost` (`pg_stat_activity`) không vượt số giấy phép + phần dành riêng. Biểu đồ thời điểm thử lại phải rải đều. Mọi socket đăng nhập lại; 0 lần đóng 1008 | bỏ cửa DB ⇒ chạm 40; bỏ độ lệch ngẫu nhiên ⇒ biểu đồ dồn cục |
| V9 | 5.000 socket, đổi màu ⇒ chỉ thấy mã đóng 1012 (không 1006); mọi socket nối lại sang màu mới, p95 ≤ 3 s; 0 lần mở socket bị từ chối trong lúc đổi | bỏ bước xả ⇒ xuất hiện 1006 |
| V10 | Triển khai chỉ đổi `api` trong khi bộ sinh tải giữ 1.000 socket ⇒ `gamehost` giữ nguyên container id, 0 socket rơi | lấy commit HEAD làm nhãn image ⇒ `gamehost` bị tạo lại |
| V11 | Caddy nạp lại cấu hình trong khi đang có socket ⇒ 0 socket rơi | bỏ `stream_close_delay` |
| V12 | Tải theo D2, giữ 30 phút: pong p99 < 50 ms đo ở bộ sinh tải; 0 lần đóng ngoài ý muốn; ghi CPU/RAM của `gamehost`, Caddy, PostgreSQL và bộ sinh tải. Sau đó tăng dần tới điểm gãy, ghi lại điểm gãy và nút thắt | — |
| V13 | `kill -9` `gamehost` khi đang có tải ⇒ mọi socket về được; DB không còn kết nối treo; số dư hiển thị đúng sau khi nối lại | — |
| V14 | Commit chưa có kết quả staging xanh ⇒ `vps.sh deploy` từ chối | cố ý làm hỏng một bước e2e trên staging ⇒ triển khai bị chặn |
| V15 | Ghi một giao dịch sổ cái thử cho người chơi đang mở hai tab ⇒ cả hai tab cập nhật số dư trong ≤ 1 s. Phát hai sự kiện theo thứ tự đảo ⇒ số dư không lùi | bỏ kiểm số thứ tự; bộ nhận outbox nuốt lỗi khi phát ⇒ test outbox đỏ (quy tắc 19) |
| V16 | Ma trận vị từ "phiên sống" (4.5.5) cho cùng một kết quả trên mọi đường | sửa vị từ ở một đường |
| V17 | Test đua có điều khiển: `LogIn` đọc DB trước khi thu hồi `COMMIT`, sự kiện tới trước khi kết nối kịp vào sổ ⇒ bị đá ngay | bỏ kiểm bia mộ lúc vào sổ |
| V18 | Sau P4.1 (tách lớp): toàn bộ test P3 xanh mà **không sửa bài nào**; mọi phép đột biến P3 được áp lại trên mã mới và đều ĐỎ; e2e 15 bước xanh. Từ P4.2 chỉ được đổi những bài ghim hai điều khoản 4.5.1 và 4.5.6, mỗi bài liệt kê trong commit | — |

*Đã làm ở P4.3 (2026-10-06)* — V9, V10, V11, V13 chạy bằng `tools/vps.sh load … --switch-after | --deploy-api-after |
--caddy-reload-after | --kill-after D` trên staging; `deploy/scripts/load-verdict.py` chấm từ báo cáo của bộ sinh tải và bản
ghi của sự cố (`disruption.json`), kèm các điều kiện chung: sự cố chạy và thành công, rơi vào pha giữ cuối, còn đủ thời gian
sau đó. Bộ sinh tải nối lại như client có vá 5.1 (V9, V13) hoặc coi mọi lần đóng là lỗi (V10, V11). Chỗ cụ thể hơn bản gốc:
- **V10** dùng một commit **thật** chỉ thêm một tệp vào project `api`, tạo ngay trong checkout staging (không bao giờ đẩy lên),
  rollout rồi quay về — nhãn được tính bởi đúng `tools/service_tags.py`, nên đột biến "HEAD làm nhãn" đi qua đúng đường thật.
- **V13** giết tiến trình từ không gian PID của máy chủ (`docker run --pid=host … kill -9`), như sự cố hay OOM killer:
  `docker kill` bị Docker tính là dừng tay, chính sách khởi động lại không chạy. "Số dư đúng" = mỗi lần sảnh đăng nhập lại phải
  hiện đúng số vàng lần đăng nhập đầu của nó (người chơi của lượt tải không cược); "không kết nối treo" = 30 s sau khi container
  healthy lại, `pg_stat_activity` không còn dòng nào từ địa chỉ cũ mà bắt đầu trước lúc giết. Lỗi được phép trong lúc sập: chỉ
  lần mở bị từ chối và lần đăng nhập bị cắt.

*Đã làm ở P4.4 (2026-10-07)* — V1 và V15 là hai bước của bộ kiểm đăng nhập (`e2e/login-flow.mjs`), chạy ở cả hai bộ mã trên
staging rồi production; V2 là khung vàng (`WireCodecTests`). Chỗ cụ thể hơn bản gốc:
- **V1** mở **Poker**, không phải game bất kỳ: chỉ danh sách bàn **dạng dòng** (Xóc Đĩa, Poker, Liêng, Xì Tố, Blackjack) có nút
  chơi nhanh gửi `307` (`scene_tableView`: `listLine/dock_btn_vaoban/btn_choingay`); dạng ô (Tiến Lên, Sâm, Binh, Phỏm) chơi
  nhanh theo mức cược qua các ô bàn (`313`), mà `rs` rỗng thì không có ô. Chạy ở tab A khi nó là trang duy nhất — một trang Cocos
  khởi động cạnh hai trang khác làm container trình duyệt cạn CPU — và quay về sảnh bằng nút của chính danh sách bàn.
- **V15** chuyển 1 xu sang két rồi về bằng **giao dịch sổ cái thật** (lệnh `e2e-transfer` của `worker`, `HarnessTransfer`) và đo
  **từ lúc commit** tới lúc Playwright ghi nhận khung `310` ở từng tab — cận trên, gồm cả CPU của container trình duyệt. Hai sự
  kiện theo thứ tự đảo / tới hai lần được ghim ở test server (`Balances_late_or_delivered_twice…`), vì không dựng được bằng giao
  dịch thật.

| # | Kết quả |
|---|---|
| V1 | Staging (`9e8b17d`, client `31b298d5807aa99d`) msgpack và json (bộ kiểm đăng nhập **153/153** mỗi bộ mã): Poker mở danh sách bàn, hỏi `300` **một** lần, nhận **một** câu trả lời, không hỏi thêm trong 12 s; chơi nhanh: **một** khung `307`, hiện "Chưa có bàn chơi cho game này.", màn che gỡ; nút trở về ⇒ sảnh như cũ. (Lượt trước với Tiến Lên: phần `300` cũng đạt — 1 hỏi, 1 trả lời.) Production (`70a9763`) msgpack và json **153/153**: như trên (1 hỏi, 1 trả lời; một `307`, D3-f, màn che gỡ). Đột biến: `drop-binary` ⇒ client MessagePack không vào sảnh; `drop-table-list` ⇒ client hỏi lại mỗi 5 s, bước đếm khung ĐỎ (self-test) |
| V2 | Khung vàng ở cả hai bộ mã cho `300` (một hàng giả đủ 13 khoá), `307` / `308` / `313`, `310`, `104`, `[2,true,0\|1\|4]`, `[1,false,…]` với mọi lý do D3-a..e. Đột biến `MMBI` → `mmbi`, chính sách camelCase, bỏ `safe` khỏi `310`: cả ba ĐỎ |
| V15 | Staging (`9e8b17d`): từ commit tới khung ở hai tab — msgpack **285 / 115 ms** (sang két) và **74 / 338 ms** (về), json **35 / 317 ms** và **248 / 149 ms**; không tab nào hỏi `310`. (Đo từ lúc lệnh khởi động như bản đầu: 573–860 ms — ~320 ms trong đó là tiến trình `e2e-transfer` tự khởi động trước khi kịp ghi sổ.) Production (`70a9763`): msgpack **106 / 59 ms** và **184 / 72 ms**, json **140 / 57 ms** và **175 / 90 ms**; dòng số đo của `gamehost` lục sau đó: `realtime.pushes|balance sent` 8 (4 giao dịch × 2 tab), `stale` 1, không `dropped`. CI (PostgreSQL thật, không trình duyệt): giao dịch sổ → bộ nhận outbox thật → bus → hai socket < 1 s. Đột biến: bỏ so số thứ tự ⇒ test giao thức ĐỎ; bộ nhận nuốt lỗi khi phát ⇒ test outbox ĐỎ (P4.4b); `drop-pushed-310` ⇒ bước e2e ĐỎ (self-test) |

| # | Kết quả trên staging (`55ac9ab`, client `31b298d5807aa99d`) |
|---|---|
| V9 | 5.000 socket, xanh → lục: **5.000/5.000** đóng bằng 1012, cả 5.000 nối lại sang lục, p50 1,76 s, **p95 2,78 s**, 0 lần mở bị từ chối, 2.500/2.500 sảnh đúng số dư; đổi màu trọn 14,2 s. Màu lục: 5.000 `LogIn` p99 184 ms, chờ cửa DB p99 44 ms (≤ 7/24 giấy phép) |
| V10 | 1.000 socket: commit chỉ đổi `api` ⇒ chỉ `api` được build và tạo lại (41 s đi, rồi về); container `gamehost` giữ nguyên id suốt; **0 socket rơi** |
| V11 | 1.000 socket, `caddy reload --force` giữa pha giữ: **0 socket rơi** (chạy hai lần: `fail_duration` 10 s rồi 2 s) |
| V13 | 2.000 socket, `kill -9`: Docker khởi động lại sau 0,6 s, nghe cổng sau 1,3 s; **2.000/2.000** về, 1.000/1.000 sảnh đúng số dư, **0** kết nối DB treo. Lần đầu (`fail_duration` 10 s): p50 12,3 s, 256 lần mở bị từ chối (Caddy giam upstream vừa sống lại); sau khi hạ còn 2 s: **p50 4,0 s, p95 5,1 s, 0** lần bị từ chối |

*Đã làm ở P4.5 (2026-10-08)* — V8 bằng `tools/vps.sh load … --db-restart-after D` (kịch bản dựng lại cho đúng P4: §10), V12 bằng
lượt giữ 30 phút rồi tăng tới điểm gãy, cộng ba phép thử sự cố ở mức D2: mất bus (`--bus-loss-after`), V9 và V13 ở 20.000 socket.
Chi tiết và số đo: §12.2.

| # | Kết quả trên staging |
|---|---|
| V8 | `ebcb0af`, 5.000 socket: DB dừng 30 s, `gamehost` bị giết 5 s sau ⇒ **5.000/5.000** đăng nhập lại, 2.500/2.500 sảnh đúng số vàng, **0** lần đóng 1008; đỉnh kết nối DB của `gamehost` **26** (≤ 24 + 2 + 3 = 29); 11.503 lần thử ở cửa, nhiều nhất 2.501 trong một giây (50%). PASS 12/12. Đột biến (`load-self-test`, `392a48d`): cửa DB 1.000 giấy phép ⇒ đỉnh **40** (đúng bể), ĐỎ ở phép kiểm cửa; bộ sinh tải không rải ⇒ 5.000 lần thử trong một giây, ĐỎ ở phép kiểm rải; bus không đọc lại sau khi nối ⇒ 0 lần nối lại/đọc lại cho 3 lần cắt, ĐỎ — 0 thất bại |
| V12 | `e163ab3`, cấu hình production (GC 4 heap tắt DATAS, trần heap 2,25 GiB giả lập, Caddy 4 KiB / GOMEMLIMIT 3,6 GiB): **20.000 socket giữ 30 phút**, pong ở bộ sinh tải p50 1,33 ms, **p99 15,2 ms**, p999 51,9 ms; **0 lỗi, 0 lần đóng ngoài ý muốn**; CPU/RAM: `gamehost` 62% / 1,67 GiB, Caddy 37% / 2,02 GiB, PostgreSQL 1,6% / 220 MiB, bộ sinh tải 56% / 2,9 GiB. **Điểm gãy: 28.231 socket** (cổng nguồn Caddy → một `gamehost`); độ trễ gãy ở ~24.000 trước khi sửa bộ đệm Caddy (bộ gom của Caddy chạm GOMEMLIMIT nó tự đặt). Trần 25.000: nhu cầu 27.000 ⇒ 1.000 lần mở nhận 503 "full", 25.000 socket đang mở p99 16,1 ms |
| mất bus | 20.000 socket, cắt bộ nghe 3 lần cách 20 s: 0 socket rơi, mỗi lần một lần nối lại và một lần đọc lại sảnh. PASS 9/9 |
| V13 ×4 | 20.000 socket, `kill -9`: **20.000/20.000** về, 10.000/10.000 sảnh đúng số vàng, 0 kết nối DB treo. PASS 10/10 |
| V9 ×4 | 20.000 socket: 20.000/20.000 đóng bằng 1012 và về màu mới, 0 lần mở bị từ chối, 10.000/10.000 sảnh đúng — nhưng p95 16 s (ngưỡng 3 s là của 5.000 socket, đạt ở P4.3): VPS 8 lõi bão hoà vì TLS của Caddy và của chính bộ sinh tải, cộng một lần GC 1 s của màu mới. Đo đúng cần máy sinh tải riêng (P4-R8) |

---

## 8. Lộ trình con

Mỗi bước kết thúc bằng: test xanh, đột biến đã chạy và được ghi lại, một commit, và một mục trong NHAT-KY.

*Đổi thứ tự 2026-10-06:* chủ dự án duyệt khởi động "P4.3: tắt êm, xanh/lục, vá client 5.1" — nội dung bản gốc đánh số
P4.4. Hai bước độc lập nhau, nên đổi chỗ: triển khai không rơi socket thành P4.3, lệnh sảnh thành P4.4.

| Bước | Việc | Xong khi |
|---|---|---|
| **P4.0** Nền đo và kiểm | Staging; e2e trước triển khai; tách `Platform.Protocol`; LoadGen + `seed`; số đo; **đo nền cổng P3** ở 5.000 và 20.000 socket (gồm bộ nhớ Caddy cho mỗi socket) | có báo cáo số đo nền; V14 |
| **P4.1** Tách lớp | Tách lớp; bảng lệnh + chính sách; cửa DB + độ lệch ngẫu nhiên; nén log 503 | V18; số đo tải không tệ hơn nền |
| **P4.2** Phiên và đá phiên | Bus; "mỗi người một phiên sống" (migration); đá phiên + bia mộ + lượt quét + cập nhật `last_used_at`; mở socket bằng phiên đã kết thúc; vá client 5.2, 5.3 | V3–V7, V16, V17. **XONG 2026-10-06** — production `0a447ec`, client `838dddf09a6eafd4` (NHAT-KY) |
| **P4.3** Triển khai không rơi socket | Xả êm; xanh/lục; Caddy; phiên bản theo nội dung; vá client 5.1 | V9–V11, V13. **XONG 2026-10-07** — production `b2b6aea`, client `31b298d5807aa99d` (NHAT-KY) |
| **P4.4** Lệnh sảnh | `300`; `307` / `308` / `313`; `104` phát tán; `310` chủ động đẩy (bộ nhận outbox thật); khung vàng | V1, V2, V15. **XONG 2026-10-07** — production `70a9763`, client `31b298d5807aa99d` (NHAT-KY) |
| **P4.5** Tải | Chạy tải theo D2; chỉ tối ưu ở chỗ số đo chỉ ra; thử sự cố (`kill -9`, `SIGTERM` khi đang tải, khởi động lại DB, mất bus) | V8, V12. **XONG 2026-10-08** — staging (§7, §12.2); production triển khai cùng ngày (NHAT-KY) |
| **P4.6** Soát và giao | Soát đối kháng nhiều vòng tới khi hội tụ, theo bốn mảng: cổng, bus + định danh, triển khai, client. Sau đó: e2e staging → triển khai → e2e production → cập nhật hợp đồng và NHAT-KY | vòng soát cuối không còn lỗi từ mức trung bình trở lên. **XONG 2026-10-09** — 12 vòng, hội tụ ở vòng 12; production `534bb28`, client `57a255c1fc716544` (NHAT-KY) |

Điều kiện vào P5 rút ra từ thiết kế này: (3) quyết toán ván dùng `PostComputedAsync`, và lớp kiểm tiền thứ ba ở 4.5.4.

---

## 9. Rủi ro

| # | Rủi ro | Cách chặn |
|---|---|---|
| P4-R1 | Tách lớp làm mất một trong hàng chục chi tiết tinh vi của P3 | bộ test P3 không sửa; đột biến tương đương; e2e 15 bước; so số đo tải với nền đo ở P4.0 |
| P4-R2 | `NOTIFY` dùng khoá toàn cụm nên làm chậm các `COMMIT` khác | không bao giờ gửi trong giao dịch tiền; tần suất thấp; P4.5 đo độ trễ `COMMIT` sổ cái khi có và khi không có `NOTIFY`. *P4.5: đo — không thấy ảnh hưởng (§12.2 mục 8)* |
| P4-R3 | Caddy hết RAM khi có nhiều socket | đo ngay ở P4.0; đặt trần theo số đo |
| P4-R4 | Staging và bộ sinh tải chạy chung VPS với production | chỉ chạy tải khi production yên; đặt trần CPU/RAM cho container staging; theo kỷ luật của `bench-ledger.sh` |
| P4-R5 | Vá 5.1 chạm đúng vùng client đã sinh nhiều lỗi nhất ở P3 | e2e riêng: nối lại hai lần liên tiếp, đóng socket giữa lúc đang đăng nhập, tab ẩn; soát đối kháng. *P4.3:* bước 20a–d, 21 + 4 đột biến (NHAT-KY 2026-10-07); soát đối kháng ở P4.6 |
| P4-R6 | Migration "mỗi người một phiên" thu hồi phiên thừa của 17 tài khoản thử | chấp nhận (đang là lab); ghi vào NHAT-KY |
| P4-R7 | Xanh/lục làm compose phức tạp, dễ tạo lại nhầm màu đang phục vụ | mọi lệnh compose đi qua `deploy.sh` / `vps.sh`; trạng thái màu lưu trên VPS; V10 |
| P4-R8 | Bộ sinh tải tranh CPU với hệ thống đang đo, làm số đo méo | ghi CPU của chính bộ sinh tải; chỉ so số giữa các lần chạy với nhau, không coi là số tuyệt đối. *P4.5: đã xảy ra — GC của chính nó (sửa: Server GC, ghi GC mỗi pha), và một lần đổi màu ở 20.000 socket (TLS phía client làm VPS bão hoà): đo đúng cần máy sinh tải riêng* |

---

## 10. Những chỗ khác với kế hoạch gốc (sửa KE-HOACH sau khi duyệt)

- **KE-HOACH:131** "mỗi tài khoản một phiên trên mỗi zone" → "mỗi người chơi một phiên đăng nhập sống; các tab của phiên đó
  dùng chung" (D1).
- **KE-HOACH §3.7** "outbox nhắc `gamehost` đá phiên" → bus `LISTEN/NOTIFY` + lượt quét, vì outbox chỉ giao mỗi bản tin cho
  một bên nhận (S4).
- **`309`** bỏ khỏi phạm vi P4: mã chết (C15).
- **Số đo**: kéo một phần từ P7 về P4, đủ để đo tải. Bảng điều khiển và cảnh báo vẫn ở P7.
- **Mới:** staging + e2e chạy trước khi triển khai (điều kiện (7)).
- **KE-HOACH §3.10 và R7 được hiện thực:** `deploy.sh` triển khai theo nội dung, `gamehost` thay phiên xanh/lục.
- **V8 (P4.5) dựng lại kịch bản cho đúng kiến trúc P4.** Nguyên văn ("5.000 socket rồi khởi động lại DB ⇒ mọi socket đăng nhập
  lại") viết khi còn hành vi P3. Trong P4 một lần khởi động lại DB **không làm rơi socket nào**: phiên nằm trong `gamehost`, ping
  không chạm DB, lượt quét bỏ lượt khi DB lỗi chứ không đá ai. Thứ nguy hiểm thật (S6) là nhiều socket cùng quay về **trong lúc**
  DB sập — như sau khi VPS khởi động lại. Nên V8 = DB dừng, 5 s sau giết `gamehost` (mọi socket phải mở và đăng nhập lại qua
  một DB đang sập), DB bật lại sau 30 s. Phép kiểm giữ nguyên ý: kết nối DB ≤ giấy phép + phần dành riêng; lần thử rải đều;
  mọi socket đăng nhập lại; 0 lần đóng 1008. "Lần thử" đo **ở cửa** (lần mở socket theo giây của bộ sinh tải): khi DB sập, lần
  mở bị từ chối 503 trước khi kịp `LogIn`, nên nhịp thử là của client (vá 5.1 rải lần đầu trong 2 s); độ rải của server cho
  `LogIn` (`RetryJitter`) được ghim ở test đơn vị. Đột biến: cửa DB 1.000 giấy phép (đỉnh = bể 40 + kết nối nghe bus ngoài
  bể = 41 từ P4.6 vòng 2); bộ sinh tải không rải.
- **Thêm ở P4.5:** thử "mất bus" dưới tải (`--bus-loss-after`), trần socket mỗi tiến trình (§4.8 đã định, chưa làm), lối tắt
  ping/pong, cấu hình GC, bộ đệm Caddy, trần RAM production — đều theo số đo (§12.2).

---

## 11. Quyết định

### Chủ dự án chốt

> **Đã chốt 2026-10-06:** D1 = **A** ("các tab trên cùng trình duyệt chơi song song là hợp lý và đúng trải nghiệm người
> dùng") · D2 = **20.000 socket** (10.000 người chơi), phải đo được điểm gãy trước khi đưa tải game P5 vào · D3 = **dùng cả
> sáu câu** như đề xuất.

**D1 — Một người chơi được đăng nhập ở mấy nơi cùng lúc?**
- **A (đề xuất).** Một thiết bị / trình duyệt tại một thời điểm.
  - Nhiều tab trong cùng trình duyệt vẫn chơi song song.
  - Đăng nhập ở nơi mới ⇒ nơi cũ nhận "Bạn đã đăng nhập trên thiết bị khác!" và phải đăng nhập lại.
- **B.** Chặt tới từng tab: tab mới đá tab cũ. Phải vá client thêm lý do và câu chữ mới, vì client hiện tại khi bị đá ghi
  trạng thái dùng chung cho mọi tab (C2).
- **C.** Không giới hạn số nơi. Trái với quy tắc đã ghi trong kế hoạch.

**D2 — Mức tải để P4 được coi là xong**
- **A.** 5.000 socket, như kế hoạch.
- **B (đề xuất).** **20.000 socket** — khoảng 10.000 người chơi, mỗi người hai socket (sảnh + minigame):
  - giữ 30 phút, pong p99 < 50 ms, 0 lần đóng ngoài ý muốn;
  - sau đó tăng dần tới điểm gãy và ghi lại.

  Lý do: có hiện vật trước khi P5 đổ thêm tải game.

**D3 — Câu chữ người chơi thấy** (đề xuất; sửa thoải mái):

| Mã | Khi nào | Câu chữ |
|---|---|---|
| a | đăng nhập ở nơi khác | "Tài khoản đã đăng nhập trên thiết bị khác." |
| b | đăng xuất ở tab khác | "Bạn đã đăng xuất. Vui lòng đăng nhập lại." |
| c | refresh token bị dùng lại | "Phiên đăng nhập đã bị thu hồi để bảo vệ tài khoản. Vui lòng đăng nhập lại." |
| d | tài khoản bị khoá | "Tài khoản đã bị khoá." |
| e | phiên hết hạn | "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." |
| f | chơi nhanh / tạo bàn khi chưa có game | "Chưa có bàn chơi cho game này." |

### Agent đã chọn (kỹ thuật — theo chỉ thị 2026-10-05)

| # | Lựa chọn | Lý do chính |
|---|---|---|
| T1 | Bus `LISTEN/NOTIFY` đặt sau interface, cộng lượt quét định kỳ. Chưa dùng Redis | đúng với N bản mà không thêm hạ tầng; đổi sang Redis/NATS khi có số đo |
| T2 | `gamehost` thay phiên xanh/lục + phiên bản theo nội dung | R7; triển khai không làm rơi socket |
| T3 | Staging + e2e chặn triển khai | điều kiện (7); các vòng soát P3 từng tìm ra lỗi trong chính bộ kiểm |
| T4 | Số đo bằng `Meter`; ~~cổng nội bộ~~ → dòng log định kỳ (P4.1); collector để P7 | cần số liệu để đo tải; không thêm hạ tầng; không exporter Prometheus nào đạt tiêu chí "ổn định" (§4.9) |
| T5 | Tách lớp + tách project `Platform.Protocol` | P5+ cắm vào mà không sửa cổng; bộ sinh tải dùng đúng bộ mã thật |
| T6 | Vá client 5.1–5.3 | sửa lỗi và hạ tầng; người chơi không thấy khác |
| T7 | Mở socket bằng phiên đã kết thúc để báo được lý do | C10: trả 401 thì client nhấp nháy 17 phút mà không biết vì sao |
| T8 | `gamehost`: Server GC, **tắt DATAS, 4 heap** (P4.5) | 8 lượt xen kẽ ở 20k: p999 40–48 ms, 0 lần gom/5 phút; DATAS: p99 36–74 ms |
| T9 | Lối tắt ping/pong `Heartbeat`, không thay bộ mã chung (P4.5) | ping là gần hết lưu lượng lúc yên; lối tắt chỉ nhận đúng một dạng, còn lại đi đường chặt |
| T10 | Caddy `stream_buffer_size 4KiB`, RAM 4g; `gamehost` RAM 3g (P4.5) | Caddy tự đặt GOMEMLIMIT 90% trần — chạm là bộ gom chạy không ngừng |
| T11 | Trần 25.000 socket mỗi `gamehost` (P4.5) | dưới giới hạn cổng nguồn 28.231 của Caddy tới một `gamehost`; muốn hơn thì thêm bản `gamehost` |
| T12 | Bộ sinh tải: Server GC, đo GC của chính nó (P4.5) | GC workstation tự dừng 10–18 s/5 phút — đo sai chính độ trễ cần đo |

---

## 12. Số đo nền — cổng P3 trên staging (P4.0, 2026-10-06)

Báo cáo: `/home/deploy/load-reports/20261005T204927Z/` trên VPS (commit `599d7c0`, cổng = P3 nguyên vẹn). Bộ sinh tải chạy **chung
máy** (8 vCPU), tăng 200 người chơi/giây, mỗi người 2 socket (sảnh + minigame) ping 5 s sau mỗi pong như client; TLS qua Caddy.

| Mức giữ | Socket | Pong p50 | p99 | p99,9 | Lớn nhất | Đăng nhập p99 | Lỗi / đóng / mất pong |
|---|---|---|---|---|---|---|---|
| 2.500 người, 3 phút | 5.000 | 0,7 ms | 6 ms | 46 ms | 90 ms | 1,9 ms | 0 |
| 5.000 người, 3 phút | 10.000 | 1,4 ms | 36 ms | 94 ms | 250 ms | 2,6 ms | 0 |
| 10.000 người, 5 phút | 20.000 | 5,1 ms | **145 ms** | 229 ms | 323 ms | 30 ms | 0 |

| Ở 20.000 socket | RAM | CPU trung bình / đỉnh (100 % = 1 lõi) | Mỗi socket (so lúc rảnh) |
|---|---|---|---|
| Caddy | 2,16 GiB | 33 % / 62 % (lúc tăng tải: 248 % / 420 %) | **~110 KiB** (112 · 111 · 110 ở ba mức) |
| `gamehost` | 893 MiB | 58 % / 86 % | ~41 KiB (54 · 44 · 41) |
| PostgreSQL | 347 MiB | 1 % (lúc tăng tải 67 %) | ~0 |
| bộ sinh tải | 2,6 GiB | 48 % / 81 % | — |
| kết nối DB (vai trò runtime) | tối đa 43 | | |

**Đọc số:**
- Không lỗi ở cả ba mức: cổng P3 **giữ được** 20.000 socket. Nhưng **chưa đạt D2** về độ trễ: p99 145 ms > 50 ms ở 20.000 (đạt ở
  5.000: 6 ms). CPU còn dư nhiều (tổng < 2 lõi trên 8) ⇒ đuôi trễ không do thiếu CPU; nghi phạm: thu gom rác (GC) và lập lịch
  trong `gamehost` lẫn trong chính bộ sinh tải (cùng máy, 40.000 tác vụ). Phân xử bằng số đo phía server (thời gian từ đọc ping tới
  ghi pong, thời gian dừng GC) — việc của P4.1 (`Meter`), tối ưu ở P4.5 theo đúng chỗ số đo chỉ.
- **Caddy ~110 KiB mỗi WebSocket** ⇒ trần 256 MB của production chỉ chịu ~2.000 socket rồi bị giết vì hết RAM: đã nâng 3 GB
  (`deploy/compose.yml`). Ứng viên giảm ở P4.5: kích thước bộ đệm sao chép của proxy.
- `gamehost` ~41 KiB mỗi socket: 20.000 socket chưa tới một nửa trần 2 GB.

### 12.1 P4.1 so với cổng P3 (A/B trên staging, 2026-10-06)

Cùng tham số với nền (2.500 → 5.000 → 10.000 người, 200 người/s, giữ 3/3/5 phút, msgpack + minigame). Cùng VPS, các lượt
xen kẽ. Pong p99 đo ở phía bộ sinh tải (ms):

| GC | Bản | 5k | 10k | 20k p99 | 20k p999 | 20k max | Dừng GC ở 20k (server) |
|---|---|---|---|---|---|---|---|
| mặc định (DATAS) | P3 — nền P4.0 | 6 | 36 | 145 | 229 | 323 | — |
| | P3 — A1 | 5,1 | 38,6 | 63 | 122 | 296 | — |
| | P3 — A2 | 10,4 | 30,4 | 140 | 302 | 511 | — |
| | P4.1 — B1 | 6,2 | 39,3 | **302** | 376 | 435 | 4.861 ms / 300 s |
| | P4.1 — B2 | 5,5 | 32,3 | 83 | 188 | 280 | 2.035 ms |
| | P4.1 — B3 | 5,2 | 24,0 | **263** | 376 | 412 | 5.137 ms |
| DATAS tắt | P3 — C1 | 5,2 | 32,3 | 67 | 132 | 317 | — (RAM 1,70 GiB) |
| | P3 — C2 | 4,5 | 27,0 | 89 | 458 | 870 | — (RAM 2,22 GiB) |
| | P4.1 — D1 | 4,5 | 21,7 | 87 | 192 | 366 | 638 ms (RAM 1,71 GiB) |
| | P4.1 — D2 | 9,8 | 31,0 | 60 | 112 | 315 | 500 ms (RAM 1,72 GiB) |

**Đọc số:**
- Ở 5.000 và 10.000 socket hai bản ngang nhau qua mọi lượt.
- Ở 20.000 socket, chênh lệch giữa các lượt **cùng một bản** lớn hơn chênh lệch giữa hai bản. Số đo phía server (chỉ P4.1 có)
  chỉ ra nguyên nhân: các lần GC thế hệ 0 dừng cả tiến trình.
  - Lượt xấu (B1, B3): cứ ~10 s một lần, mỗi lần 120–220 ms, heap ~600 MB.
  - Lượt tốt (B2): ~20 s một lần, mỗi lần 70–100 ms, heap ~800 MB.
  - Ngoài các cửa sổ có GC, server trả pong trong 2–7 ms (p99 mỗi khoảng 5 s).
  - DATAS (điều chỉnh GC động, mặc định của Server GC từ .NET 9) mỗi lượt dừng ở một trạng thái khác, nên có hai chế độ.
- CPU, RAM mỗi socket và thời gian xử lý của gamehost ở P4.1 bằng P3 (57–60 % / ~42 KiB / pong server p99 ~20 ms).
  Không chỗ nào trong mã P4.1 giải thích được một đuôi trễ khác.
- Với GC mặc định, P4.1 rơi vào chế độ xấu 2/3 lượt, còn không lượt nào của P3 vượt 145 ms. Nhưng ba lượt mỗi bên không đủ
  để tách hai bản (kiểm định hạng, p ≈ 0,2).
- **Tắt DATAS ở cả hai bên** (`DOTNET_GCDynamicAdaptationMode=0`, chỉ trên staging, bằng tệp ghi đè ngoài repo) thì không
  còn hai chế độ, và hai bản ngang nhau: P3 67 / 89 ms, P4.1 87 / 60 ms. Cổng P4.1 **không tệ hơn nền** (tiêu chí P4.1, §8).

**Việc của P4.5 — đã có số chỉ đường:**
1. **GC** là nguồn đuôi trễ chính. Tắt DATAS bớt dừng (P4.1: 500–640 ms thay vì 2–5 s mỗi 300 s) nhưng RAM gamehost gần gấp
   đôi (1,7–2,2 GiB ở 20k), chạm trần production 2 GiB. Cần đo thêm: số heap cố định (`GCHeapCount`), giới hạn heap, giảm
   cấp phát mỗi khung (giải mã ping không dựng `JsonArray`), Server GC đủ heap.
2. Khi gamehost hết dừng lâu, p99 phía bộ sinh tải vẫn ~70–90 ms. Phần còn lại nằm **ngoài** gamehost: chính bộ sinh tải
   (cũng .NET, heap ~2,6 GiB) và Caddy. Muốn đo đúng D2 thì GC của bộ sinh tải cũng phải được kiểm soát, hoặc chạy nó ở máy
   khác.
3. Thêm vào dòng số đo: tốc độ cấp phát (`GC.GetTotalAllocatedBytes`) và số heap GC, để thấy trực tiếp chế độ DATAS chọn.

### 12.2 P4.5 — tải theo D2, tối ưu theo số đo (staging, 2026-10-08)

Mọi lượt: 10.000 người chơi × 2 socket (sảnh + minigame), tăng 200 người/s, MessagePack, bộ sinh tải chung VPS. Pong p99/p999
đo **ở bộ sinh tải** (cái người chơi thấy). Bảng chi tiết: `/home/deploy/load-reports/` (mỗi lượt có `runtime.txt` ghi cấu hình
runtime thật của tiến trình).

**1. Bộ sinh tải tự làm méo số đo.** Mỗi pha nay ghi GC của chính nó (`generatorGc`). Với GC mặc định của ứng dụng console
(workstation) nó tự dừng **10–18 s trong 5 phút giữ** — p99 220 ms là của nó, không của server (pong phía server p99 ~22 ms).
Server GC + tắt DATAS: 0,4–0,7 s. Đã ghim vào `Platform.LoadGen.csproj`. Bộ đệm nhận mỗi socket của nó 64 KB → 4 KB (lớn dần khi
cần): 20.000 socket giữ 1,3 GB chỉ để chờ pong.

**2. Ping/pong không qua cây JsonNode.** Lúc ổn định, gần như mọi khung là ping 5 s/lần. Qua `WireCodec` mỗi lượt tốn
**1.484 byte rác** (giải mã 480, cây pong 268, mã hoá 680, hàng gửi 56) — 6,3 MB/s ở 20k. `Platform.Protocol.Heartbeat` đọc đúng
khung ping client gửi `[7,"Simms",n,0]` (MessagePack và JSON) không cấp phát, mọi dạng khác trả `false` để đi đường giải mã
chặt như cũ — lối tắt, không phải trọng tài thứ hai (40.000 khung đột biến mỗi bộ mã: khung nào lối tắt đọc thì bộ giải mã
chặt đọc ra y hệt). Pong ra đúng byte của `WireCodec`. Cấp phát của `gamehost` 6,3 → 1,3 MB/s; GC thế hệ 0 thưa từ ~10 s
xuống ~45 s một lần.

**3. GC của `gamehost` — 8 lượt xen kẽ, 20.000 socket, giữ 5 phút:**

| Cấu hình | p99 | p999 | GC trong pha giữ | RAM |
|---|---|---|---|---|
| mặc định (Server GC + DATAS) | 74 / 36 ms | 321 / 248 ms | 6, dừng 0,9–1,4 s | 0,9 GiB |
| DATAS tắt, 8 heap | 22 / 23 ms | 188 / 62 ms | 1 (lần sau tăng tải) | 1,2–1,5 GiB |
| DATAS bật, GC không gắn lõi | 36 / 48 ms | 334 / 98 ms | 6 | 0,9 GiB |
| **DATAS tắt, 4 heap** | **23 / 22 ms** | **48 / 40 ms** | **0** | 1,5 GiB |

DATAS co ngân sách thế hệ 0 theo heap sống, nên một tiến trình giữ 20.000 socket gom mỗi ~45 s, mỗi lần dừng cả tiến trình
150–500 ms để quét các thẻ bẩn của thế hệ cũ. Giả thuyết "luồng GC gắn lõi tranh CPU" bị bác (không gắn lõi không đỡ). Chọn
**4 heap, DATAS tắt** (ghim trong `Platform.GameHost.csproj`, kiểm bằng `RuntimeSettingsTests`; tiến trình tự báo `gc.heaps`
trong dòng số đo): ít luồng GC giành 8 lõi với Caddy hơn.

**4. Điểm gãy và nút thắt.** Tăng 20k → 24k → 28k → 32k socket (cấu hình mục 3):
- 20.000: p99 **8,7 ms**, p999 13,8 ms, Caddy 43% một lõi.
- **24.000: Caddy nhảy lên 5,5–7 lõi** — CPU người dùng (không phải kernel: bộ nhớ TCP của kernel 1–3 MB), đều đặn trong pha
  giữ, không có kết nối mới. Nguyên nhân: **Caddy tự đặt `GOMEMLIMIT` = 90% trần container** (log "GOMEMLIMIT is updated":
  staging 3,6 GiB, **production 2,7 GiB**); tới ~24.000 socket bộ nhớ Go của nó chạm mức đó và bộ gom chạy không ngừng. Với
  trần 3g của production, chạm từ ~18.000 — **dưới D2**. Mỗi WebSocket qua Caddy giữ hai bộ đệm chép `stream_buffer_size`
  (mặc định 32 KiB). Đặt **4 KiB** (khung chỉ vài byte, khung client tối đa 8 KB; khung lớn hơn được chép từng phần cùng một
  dòng byte): ở 24.000 socket Caddy còn 48% một lõi, p99 15,8 ms, p999 30 ms, max 49 ms.
- **28.231 socket: giới hạn cứng** = dải cổng nguồn Caddy dùng để nối tới **một** `gamehost` (32768–60999). Quá đó mọi lần
  mở mới nhận 502/503 từ Caddy.
- `gamehost` chưa bao giờ là nút thắt: 28.000 socket, pong phía server p99 18 ms, CPU ~1 lõi, RAM 1,9 GiB (ấm).

**5. Trần socket mỗi tiến trình** (§4.8): `Realtime:MaxSockets` = **25.000** — dưới giới hạn cổng 28.231 (11%), trong khả năng
Caddy production (mục 4, kiểm với `GOMEMLIMIT` 2,7 GiB giả lập), dưới trần RAM `gamehost`. Vượt trần: 503 trước mọi truy vấn,
`realtime.admissions|full`, một dòng log mỗi 10 s. Muốn hơn 25.000 socket: thêm `gamehost` (mỗi bản có dải cổng riêng phía
Caddy) và nâng trần bộ nhớ Caddy theo số đo.

**6. V12 — ĐẠT** (`e163ab3`, báo cáo `20261007T224514Z`; `gamehost` giả lập trần heap của production 2,25 GiB bằng
`DOTNET_GCHeapHardLimit`, Caddy với `GOMEMLIMIT` 3,6 GiB = 90% của 4g): **20.000 socket giữ 30 phút**, 7.196.151 pong — p50
1,33 ms, **p99 15,2 ms** (< 50), p999 51,9 ms, max 598 ms; **0 lỗi, 0 lần đóng ngoài ý muốn** (server: không lần đóng, không lần
mở bị từ chối); kết nối DB tối đa 29.

| 30 phút ở 20.000 socket | CPU trung bình / đỉnh (100% = 1 lõi) | RAM tối đa |
|---|---|---|
| `gamehost` | 62% / 119% (dừng GC tổng 0,64 s) | 1,67 GiB (83,6 KiB/socket so lúc rảnh) |
| Caddy | 37% / 143% | 2,02 GiB (102,6 KiB/socket) |
| PostgreSQL | 1,6% / 31% | 220 MiB |
| bộ sinh tải | 56% / 286% (dừng GC tổng 1,2 s) | 2,9 GiB |

**Điểm gãy** (đã ghi ở mục 4): 28.231 socket = cổng nguồn Caddy → một `gamehost`; trước khi sửa bộ đệm Caddy, độ trễ gãy ở
~24.000 (bộ gom của Caddy). Với trần 25.000, quá tải giờ là **từ chối có kiểm soát**: nhu cầu 27.000 socket ⇒ đúng 25.000 được
giữ, **1.000 lần mở nhận 503 "full"**, 25.000 socket đang mở không hề hấn gì (p99 16,1 ms, p999 24,5 ms, max 35 ms).

**7. Sự cố dưới tải**
- **V8 — ĐẠT 12/12** (5.000 socket, `20261007T231654Z`): DB dừng 30 s, `gamehost` bị giết 5 s sau. **5.000/5.000** đăng nhập
  lại, 2.500/2.500 sảnh đúng số vàng, **0** lần đóng 1008; đỉnh kết nối DB của `gamehost` **26** (≤ 29); 11.503 lần thử ở cửa,
  nhiều nhất 2.501 trong một giây (50%); 6.503 lần mở nhận 503 trong lúc DB sập (đúng thiết kế); về lại p50 28 s, p95 36 s (DB
  sập 30 s, rồi nhịp thử 10 s của client).
- **Mất bus — ĐẠT 9/9** (20.000 socket, `20261007T232120Z`): cắt bộ nghe 3 lần cách 20 s; 0 socket rơi; mỗi lần cắt có một lần
  nối lại và một lần đọc lại sảnh.
- **Tự kiểm** (`tools/vps.sh load-self-test v8-gate v8-spread bus`, `392a48d`): ba đột biến đều làm lượt tải ĐỎ đúng phép kiểm
  của nó — cửa DB 1.000 giấy phép ⇒ đỉnh kết nối **40** (bể đầy, đúng dự đoán của §7); bộ sinh tải không rải ⇒ 5.000 lần thử
  trong một giây; bus không phát `Resynced` sau `LISTEN` ⇒ 0 lần nối lại và 0 lần đọc lại sảnh cho 3 lần cắt. 0 thất bại.
- **V13 ở 20.000 socket — ĐẠT 10/10** (`20261008T001051Z`): `kill -9`, Docker dựng lại một lần; **20.000/20.000** về,
  10.000/10.000 sảnh đúng số vàng, 0 kết nối DB treo.
- **V9 ở 20.000 socket** (`20261007T235352Z`): về chức năng **đạt** — 20.000/20.000 đóng bằng 1012, cả 20.000 về màu mới, 0 lần
  mở bị từ chối, 10.000/10.000 sảnh đúng số vàng; **thời gian về thì không**: p50 14 s, p95 16 s (V9 gốc là 5.000 socket, p95 ≤
  3 s — đạt ở P4.3). Phân rã: màu mới nhận ~1.200 lần mở/s, `LogIn` phía server p99 ≤ 50 ms trừ **một lần GC thế hệ 1 dừng
  1.071 ms** khi nó vừa nhận 20.000 phiên (đẩy lên 477 MB); phía bộ sinh tải, mở socket (TCP + TLS + upgrade) p50 **9,3 s** —
  VPS 8 lõi bão hoà: Caddy 740% (bắt tay TLS), chính bộ sinh tải ~300% (20.000 lần bắt tay TLS phía client, dựng chuỗi chứng
  chỉ mỗi lần), hai màu `gamehost`. Trên production, nửa TLS phía client nằm ở máy người chơi. **Đo đúng cần máy sinh tải riêng**
  (rủi ro P4-R8). Hai việc nối tiếp có số chỉ đường: xả theo nhịp tỉ lệ số socket (đỉnh nhận ~1.200/s mà 10 s × 20.000 = 2.000/s),
  và lần thăng hạng lớn đầu tiên của màu mới.
- **Hai lỗi của chính bộ sinh tải** lộ ra ở 20k và đã sửa: (1) lần nối lại xếp hàng sau giới hạn 256 lần mở đồng thời của pha
  tăng tải — V9 lần đầu đo ra p95 46 s là hàng đợi của nó; (2) một socket biến mất không đếm sau `kill -9` (lần gửi bị cắt được
  .NET báo bằng `OperationCanceledException`, rơi khỏi mọi bộ lọc; lượt chạy kết thúc nuốt nó như sự huỷ của chính mình) —
  bộ sinh tải tự báo PASS. Nay: ngoại lệ không lường trước khi mở được đếm và thử lại; vòng giữ socket không bao giờ kết thúc mà
  không ghi lại (`lost:<loại>`).
- **P4.6 (soát vòng 1) — bộ sinh tải hiền hơn client thật, đã sửa:** client (vá #4) khởi động lại vòng ping ở lần nối lại nhanh,
  rồi cứ 10 s (ping 5 s + chờ pong 5 s) vòng ấy đóng lần thử chưa đăng nhập và mở lần khác; lần thử hỏng sớm chờ đúng lượt ấy.
  Bộ sinh tải cũ cho mỗi lần thử cả 30 s chờ `LogIn` và chờ trọn 10 s tính từ lúc hỏng ⇒ V8/V9 đo một client nhẹ tay hơn trình
  duyệt. Nay đúng nhịp (lần thử bị bỏ đếm `connect.failed:abandoned` / `login.closed:abandoned`, cùng họ với lần mở bị từ chối
  mà phép kiểm sự cố cho phép). **Còn lệch, có chủ ý không mô phỏng:** mỗi lần thử của sảnh cũng mở socket minigame nếu nó đang
  rơi (`MiniSocketLogin`, `GamePlayManager.login`) — lúc mở bị từ chối, khoảng thêm một lần mở minigame mỗi lần thử sảnh
  (~+25% số lần mở minigame); e2e bước 20c chặn trần của client thật (1–4 lần mở minigame trong 12 s). Cuối cùng, gamehost chậm
  (đăng nhập > 10 s) làm client đóng–mở lại mỗi 10 s: V9 ở 20.000 (p95 16 s, P4-R8) đo trên client mới sẽ nặng hơn.
- **Trần trên socket không đăng nhập (P4.6 vòng 1, A1; vòng 2, E1; vòng 5, A5-1):** socket đã xác thực một lần giữ một chỗ
  dưới phiên của nó tới khi đóng — tối đa 16 mỗi tài khoản — và hết zone đăng nhập thì có hạn 60 s; phần còn lại là socket
  CHƯA đăng nhập trong cửa sổ 60 s đó. Từ vòng 5 giới hạn mở theo địa chỉ là xô 1.000 lần, nạp 120 lần/phút: một lần dốc xô
  lấp trần 25.000 trong 60 s cần ~23 địa chỉ (IPv4; 1.000 + 120 mỗi địa chỉ — với cửa sổ cố định trước đó là ~105: 120 cuối
  một cửa sổ cộng 120 đầu cửa sổ sau), rồi mỗi địa chỉ phải chờ ~8 phút để xô đầy lại. Giữ trần liên tục cần ~210 địa chỉ với
  giới hạn nào cũng vậy: socket chưa đăng nhập sống 60 s, nhịp 120 lần/phút ⇒ trung bình 120 socket sống mỗi địa chỉ (P4.6
  vòng 6, A6-4: văn bản vòng 5 nói cửa sổ cố định chỉ cần ~105 để GIỮ trần — sai; 240 của nó chỉ có một lần, cửa sổ sau đã
  tiêu sẵn). Đổi lại — lấp trần một lần dễ hơn ~4,6 lần, giữ trần không khó hơn — sóng nối lại của người thật sau mỗi lần
  triển khai không bị cắt. Đều là tấn công phân tán, thuộc lớp chặn ở
  rìa (P7). VPS hiện **không có IPv6** (đã kiểm 2026-10-08); bật IPv6 thì phân vùng `/64` cần xét lại
  (một `/56` = 256 phân vùng), và Caddy phải thấy đúng địa chỉ v6 của người chơi: cổng Docker publish trên `[::]` mà mạng của
  Caddy không bật IPv6 thì bộ proxy của Docker nối vào Caddy bằng IPv4 từ gateway của bridge — MỌI người chơi IPv6 thành một
  địa chỉ, chung một xô mở socket và một giới hạn `/id`, một lần triển khai là khoá họ ngoài (P4.6 vòng 7, A7-3 — hành vi
  chuẩn của Docker, chưa đo: VPS chưa có IPv6). Trước khi bật: mạng của Caddy `enable_ipv6` (kèm ip6tables) hoặc host
  networking, rồi kiểm `/ws` thấy địa chỉ v6 thật.
- **Socket ĐÃ đăng nhập của nhiều tài khoản (P4.6 vòng 3, A3-4 — chủ dự án quyết ở P7):** đăng nhập rồi thì không còn hạn
  60 s, phiên sống 30 ngày, pong là tự động ⇒ một địa chỉ đăng ký 30 tài khoản/giờ (giới hạn đăng ký), mỗi tài khoản giữ 16
  socket = 480 socket bền mỗi giờ; một địa chỉ lấp trần 25.000 trong ~52 giờ, mười địa chỉ ~5 giờ. Chặn cùng lớp rìa (P7):
  trần socket ĐỒNG THỜI theo địa chỉ (ở Caddy hoặc `gamehost`) — coi chừng CGNAT của nhà mạng di động: nhiều người thật chung
  một địa chỉ — hoặc siết giới hạn đăng ký; cả hai là thứ người chơi thấy.
- **Đường REST khác của `api` không có giới hạn theo địa chỉ (P4.6 vòng 6, B6-3 — chủ dự án quyết ở P7):** chỉ `/id` có (120
  lần/phút). `/gw/*` và `/api100/*` mang access token thì mỗi request là một truy vấn kiểm phiên trên bể 40 kết nối của `api` —
  cùng bể, cùng CPU phục vụ đăng nhập — nên một địa chỉ (HTTP/2 qua Caddy) dội được chúng mà không chạm giới hạn của `/id`
  (người soát đo: 1.000 GET từ một địa chỉ, cả 1.000 tới phép kiểm token). Cùng lớp chặn rìa (P7): chính sách theo địa chỉ cho
  các đường đó phải rộng hơn `/id` — client gọi chúng lúc khởi động và ở sảnh, và nhiều người thật chung địa chỉ (CGNAT) — là
  thứ người chơi thấy. Phần còn lại đã sửa: `/health/ready` (hỏi DB, lấy một kết nối của bể mỗi lần gọi, ngoài mọi giới hạn, và
  cho bất kỳ ai biết DB có trả lời không) không còn ra ngoài — Caddy chỉ cho `/health/live` và `/health/version`
  (`tools/vps.sh deploy` đọc nó); healthcheck của Docker gọi thẳng `127.0.0.1` trong container.

**8. P4-R2 — đo, không thấy ảnh hưởng** (`deploy/scripts/bench-ledger.sh disk`, PostgreSQL 18 trên volume đĩa, cấu hình của
production, fsync bật; `LEDGER_BENCH_NOTIFY="on off"`: cùng phép đo có và không có các NOTIFY của vòng đánh thức outbox, liền
nhau, mỗi ô một lượt 10 s trong cửa sổ máy yên; commit `392a48d`). Độ trễ một lần ghi sổ, COMMIT gồm cả (ms, p50 / p99):

| Kịch bản | worker | có NOTIFY | không NOTIFY | NOTIFY / 10 s |
|---|---|---|---|---|
| Transfer | 1 | 2,60 / 6,43 (351/s) | 2,72 / 6,42 (346/s) | 3.507 |
| | 8 | 4,79 / 12,49 (1.517/s) | 4,63 / 13,16 (1.559/s) | 7.135 |
| | 32 | 17,0 / 50,3 (1.682/s) | 15,3 / 43,2 (1.917/s) | 2.322 |
| | 64 | 29,1 / 90,5 (1.992/s) | 37,0 / 116,2 (1.548/s) | 2.234 |
| SettlementWithRake | 1 | 4,77 / 9,42 | 4,47 / 9,44 | 1.985 |
| | 8 | 34,6 / 69,3 | 33,4 / 62,4 | 2.203 |
| | 32 | 118 / 630 | 117 / 494 | 2.094 |
| | 64 | 184 / 1.575 | 261 / 1.873 | 2.167 |

Không có hướng nhất quán: lệch đổi chiều giữa 32 và 64 worker, cỡ dao động giữa các lượt. Thời gian chờ của server là ghi WAL
(`LWLock:WALWrite`, `IO:WalSync`), khoá dòng tài khoản rake chung (`Lock:tuple`, `Lock:transactionid`) và chờ client; không
loại chờ nào của khoá hàng đợi NOTIFY lọt vào bốn loại lớn nhất. Vòng đánh thức gộp tín hiệu: ở 32–64 worker chỉ ~220 NOTIFY/s
dù 1.500–2.000 giao dịch/s. Rủi ro P4-R2 khép lại với hiện vật; đo lại khi P5 đổ quyết toán ván thật.
