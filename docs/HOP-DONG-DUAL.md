# Hợp đồng cổng Dual (`ws_dual`, zone `"ShakeDisk"`) — `IDualGame`

> **Người viết cổng: phiên Bầu Cua (server-69)** — chủ dự án đổi điều phối 2026-10-15 (Bầu Cua dựng cổng, Xóc Đĩa cắm vào sau).
> Đây là **hợp đồng duy nhất** của cổng; cả hai game dẫn tới nó. Chuyển từ `THIET-KE-XOC-DIA.md` §7 (worktree xocdia) **kèm 7
> bổ sung của lead** (đánh dấu **L1…L7**). Soát: **server-58** (phía Xóc Đĩa Tứ Linh, gid 14: 1 + 4 plugin) — **phải OK interface
> trước khi code cổng**; lead soát một vòng (auth, cách ly, xả) trước khi xin ff.
>
> **Trạng thái 2026-10-15:** server-58 **OK interface §3** (kèm yêu cầu A/B, §7); lead **OK** (a)(b)(c) và **OK diff `Realtime/**`**
> (đọc trọn 4 tệp). Đã code (§8).
>
> Nguồn client `C:\SourceCode\Client\assets\`: DS = `dual/_restored_scripts/r000/DualSocket.ts`, DRF = `…/DualReconnectFlowHandler.ts`,
> BEC = `lobby/_restored_scripts/r002/BEConfigLoaderView.ts`, BCNH/BCC = `baucualocthu/_restored_scripts/r000/BauCuaNetworkHandler.ts` /
> `BauCuaController.ts`, XH/GV = `xocdiatulinh/_restored_scripts/r001/XocDiaTuLinhNetworkHandler.ts` / `XocDiaTuLinhGameView.ts`.
> Dữ kiện Tứ Linh: server-58, 2026-10-15 ([XĐ]).

## 1. Sự thật nền (client)

| Việc | Client làm gì | Nguồn |
|---|---|---|
| Địa chỉ | `new WebSocket(DualWSURL)`; get-bid `config.shakedisk_ws_url` ghi `DualWSURL` (+`XDTLWSURL`), sau đó gắn `?token=wsToken` | DS:47; BEC:354-357; LoginPopup.ts:461 |
| LogIn | `[1,"ShakeDisk",username,password,{info,signature,pid:4,subi:true,slom:false}]` ngay khi mở; password = `""` ở web | DS:66-76; HOP-DONG-BAU-CUA §2 |
| Kết quả LogIn | `e[1]` truthy = vào; sai thì hiện `e[5]` rồi đóng game | DS:84-96 |
| LogOut / đá | `e[2]` = lý do → DRF: `4` "đăng nhập nơi khác", `5` im lặng, khác: "bị đẩy ra" + đóng game | DS:98-101; DRF:76-83 |
| Ping | `[7,"Simms",n+1,0]` (zone **"Simms"**), chờ `[6,id]` 3 s rồi nối lại socket mới | DS:40-42, 111-113; DRF:61-74 |
| Lệnh game | `[6,"ShakeDisk",<plugin>,{cmd,…}]`, **không mang gid** | BCC:977-981, 1020-1023; XH:66-150 [XĐ] |
| Khung ra | `[5,{cmd,gid,…}]`; game **bỏ khung gid khác** trước khi xử lý | BCNH:62-67; XH:160-168 [XĐ] |
| Bộ ba toàn cục | `JACKPOT_IN_GAME_DUAL`(10000), `USER_INFO`(100), `ERROR_MESSAGE`(1) bị DualSocket chặn **không lọc gid**, phát cho mọi game dual | DS:105-108 |
| Một socket, hai game | `init()` khi đã nối thì không LogIn lại; màn dual hiện **hai game cạnh nhau** (trái/phải) trên cùng socket, cùng phiên | DS:59; BCC:1812-1872; [XĐ] |

Bầu Cua (gid 16): một plugin `"BauCuaPlugin"`; vào bàn `1950`, rời `1951`. Tứ Linh (gid 14) [XĐ]: `"ShakeDiskPlugin"` (danh sách bàn,
`1950` một lần, client **không bao giờ** gửi `1951` cho nó) + 4 phòng `SD_HoangKimLongPlugin`, `SD_HoaChuTuocPlugin`,
`SD_HaiHuyenVuPlugin`, `SD_PhongBachHoPlugin`; **phòng = tên plugin**; đổi phòng = `1951`(cũ) → `1950`(danh sách) → `1950`(mới);
ô `[2]` có thể là `""` hay tên lạ (đóng game lúc chưa vào phòng, GV:1084, 1266) ⇒ bỏ khung, không đoán.

🔴 Hệ quả cho cổng:
- `ERROR_MESSAGE` hiện ở **mọi game dual đang mở** trên socket: Tứ Linh không kiểm gid lẫn IsActive (GV:1054-1064). Luôn có `mgs`
  (thiếu là TypeError). Game chỉ gửi lỗi mà người chơi phải thấy dù đang nhìn game nào.
- `USER_INFO` có `lr`, hoặc `lg` kèm gid ≠ 12, làm Tứ Linh **đóng game** (GV:629-633) ⇒ cổng **không gửi** `USER_INFO` trên Dual
  (sảnh đã đặt uid/tên/số dư; như zone MiniGame, LogIn chỉ trả `[1,true]`) (ngoại lệ duy nhất: §2.6, Xóc Đĩa sau danh sách bàn).

## 2. Cổng CUNG CẤP (game-agnostic, `Platform.GameHost/Games/Dual/**`, dựng TRÊN Realtime P4)

1. **Vận chuyển + phiên đã xác thực — dùng lại `SocketConnection`/`SocketSession`, KHÔNG transport thứ hai.** Endpoint
   `/ws/dual`. LogIn xác thực **wsToken (lúc mở socket) + signature** qua `IIdentityService.AuthenticateSocketAsync` như zone MiniGame.
   🔴 **R14:** `items[3]` (password) **không đọc, không log** — `SignatureOf` chỉ đọc `items[4].signature`; có test (§6). Handler
   nhận `ZoneRequest.Session` (`LoginId`, `PlayerId`, `DisplayName`) đã xác thực.
   - **L6 — khung vàng:** thành công `[1,true]`; từ chối `[1,false,0,"","",msg]` với **đúng chữ `IdentityMessages` của zone MiniGame**
     (phiên kết thúc/thu hồi/khoá/không rõ); LogOut `[2,true,0]`; ping `[6,id]` do `SocketConnection` tự trả (mọi zone, chưa đăng
     nhập vẫn trả). Khung vàng cho cả JSON lẫn MessagePack (bộ mã theo khung LogIn, C11).
2. **L1 — kết thúc phiên từ NỀN TẢNG:** zone `"ShakeDisk"` vào **chung đường đá phiên** của `SocketSession` (bus `login.ended` +
   lượt quét 30 s + bia mộ, §4.5 THIET-KE-P4) — dùng lại, không viết lại. Khác MiniGame đúng một điểm: zone Dual **được báo**
   `[2,true,R]` (R theo `LogOutReasonOf`, như sảnh) vì DualSocket đọc nó (DS:98-101 → DRF hiện lý do, đóng game); MiniGame im lặng vì
   client nó bỏ qua (C4). Zone bị xoá, watch bị gỡ, socket về hạn đăng nhập 60 s. Test: đăng nhập thiết bị thứ hai đóng zone Dual.
3. **L2 — ngân sách + giới hạn KẾ THỪA:** `SocketConnection.MaxMessageBytes` 8 KB, `WireCodec.MaxNodes`, hàng VIỆC 16, hàng gửi 256,
   `QueueClass`, `RequestBudget` (theo socket hoặc theo người chơi) — y nguyên như mọi zone. Lũ cược do ngân sách mỗi lệnh chặn
   (game khai), không phải game tự đếm.
4. **L3 — định tuyến + cách ly gid HAI chiều:**
   - **Vào:** `ZoneCommands` khoá `(zone "ShakeDisk", plugin, cmd)`; plugin → gid lấy từ **đăng ký**. Khung không mang gid **không bị
     từ chối**. Khung **mang** `gid` khác gid của plugin (hoặc gid không đọc được) ⇒ **bỏ** (một dòng log, hạn nhịp 10 s, đếm số
     dòng bị giữ lại), không tới handler. Plugin
     rỗng/lạ ⇒ không khớp lệnh nào ⇒ bỏ như mọi lệnh lạ (một dòng debug).
   - **Đăng ký:** khởi động **từ chối** (host không lên) khi: hai game cùng gid; một plugin thuộc hai game; một lệnh trên plugin
     game đó không khai; plugin rỗng.
   - **Watch:** handler chỉ `Watch`/`Unwatch` được plugin **của game mình** (cổng bọc `IZoneWatches` theo game; plugin lạ ⇒ ném lỗi
     lập trình, test bắt).
   - **Ra:** mọi khung game gửi dựng qua `DualFrames.Extension(gid, payload)` (`Platform.Protocol/Dual`) — gid luôn có, luôn là gid
     của game. Một socket xem `BauCuaPlugin` và `SD_*` cùng lúc nhận khung của mỗi game **chỉ qua watch của game đó**. Test hai
     chiều (§6).
5. **Gửi ra:** trả lời riêng (`ZoneRequest.Reply`, đúng bộ mã của khung hỏi) hoặc đẩy qua **watch theo (socket, plugin)**
   (`IZoneWatch`, như Tài Xỉu `TaiXiuWatcher`) — đẩy theo bộ mã của LogIn zone. **L4 — nhiều host:** ván do người giữ lease lái;
   socket sống trên cả hai màu; **người kể của game chạy ở MỌI host và phát từ cái host đó tự đọc** (DB/bus) cho watch của host đó,
   như `TaiXiuNarrator`. Hợp đồng **không cho** game giả định người chơi của nó nằm trên host đang lái.
6. **Bộ ba toàn cục (L7 — số THẬT):** cổng cho game gửi `ERROR_MESSAGE` (luôn kèm `mgs`, xem §1); **không gửi `USER_INFO`** trên Dual
   — **một ngoại lệ (lead duyệt 2026-10-16):** Xóc Đĩa gửi MỘT khung 100 ngay sau câu trả lời danh sách bàn của nó (1950 tới
   `ShakeDiskPlugin`); KHÔNG BAO GIỜ `lr`/`lg`; số dư là của CHÍNH người chơi, đọc ngay lúc đó (`BalanceReader.AskAsync`) — màn chọn
   phòng Tứ Linh chỉ lấy tên/tiền/avatar từ khung này (GV:629-655 → TableListViewTuLinh.ts:98-107). `uid` = id người chơi dạng chuỗi
   bất biến, `dn` = `session.DisplayName`, như khung Bầu Cua — Bầu Cua nhận ghế/phỉnh/tiền thắng của chính người chơi theo hai trường
   này (server-69). Game khác muốn gửi 100 trên Dual phải xin lead như thế; L7 vẫn là luật;
   `JACKPOT_IN_GAME_DUAL`/`INGAME_JACKPOT` chỉ khi game có **quỹ hũ được duyệt trong sổ cái** — bản 1 của cả hai game **không hũ**
   ⇒ không gửi (client giữ mặc định).

## 3. Game CÀI (`IDualGame`) — chữ ký

```csharp
namespace Platform.GameHost.Games.Dual;

/// <summary>One game of the Dual socket (zone "ShakeDisk", /ws/dual; docs/HOP-DONG-DUAL.md).</summary>
internal interface IDualGame
{
    /// <summary>The client's game id: the gid of every frame the game sends, and of a request that names one.</summary>
    long GameId { get; }

    /// <summary>The plugins the game is reached by — one per room (Tứ Linh: the table list and four rooms; Bầu Cua: one).</summary>
    IReadOnlyList<string> Plugins { get; }

    /// <summary>The game's requests, each on one of its plugins.</summary>
    IReadOnlyList<DualCommand> Commands { get; }
}

/// <summary>[6,"ShakeDisk",Plugin,{cmd:Command,…}]: declared as a ZoneCommand is (queue, budget, login, handler).</summary>
internal sealed record DualCommand(
    string Plugin, long Command, QueueClass Queue, RequestBudget? Budget, bool RequiresLogin, IZoneCommandHandler Handler);

/// <summary>The gateway: the games' requests on zone "ShakeDisk", checked at startup, each behind the gid guard.</summary>
internal sealed class DualGateway(IEnumerable<IDualGame> games)
{
    public const string Zone = "ShakeDisk";
    public IReadOnlyList<ZoneCommand> Declared { get; }   // what ZoneCommands.ForHost adds
}

// Platform.Protocol/Dual/DualFrames.cs — [5, {…payload, gid}]; ERROR_MESSAGE {cmd:1, gid, mgs}.
```

Game tự lo (riêng): bộ lệnh + nghĩa (`SELF_BET=900`…), phòng, luật, quyết toán, người lái, người kể, watch, bàn ảo, MD5.
**Vòng đời:** đăng nhập/đá/mất kết nối do cổng; game thấy qua (a) `ZoneRequest.Session` null ⇒ chưa đăng nhập (lệnh `Ordered` trả lời
bằng `IZoneCommandRefusal`), (b) **watch bị `Dispose`** khi zone LogOut/bị đá/đăng nhập phiên khác/socket đóng — game không giữ
trạng thái phiên nào khác. **L5 — xả KHÔNG huỷ ván:** host xả đóng socket **1012** (`SocketDrain`); người lái của game là
`IDrainParticipant` **trao lease, không void**; ván chỉ void theo **luật ván** (lỡ giờ, mất lease quá hạn). Trạng thái ván cho
`game-status`/`game-probe` là việc của từng game (bảng ván của nó), không qua cổng.

## 4. Sửa trong `Platform.GameHost/Realtime/**` — mã của lead, **gửi diff TRƯỚC khi commit**

1. `RealtimeEndpoints.Served` thêm `"dual"` (một đường: get-bid chỉ có một URL cho Dual; bộ mã theo từng khung, C11).
   `AddRealtimeEndpoints` gọi `AddDualGateway()`; `ZoneCommands.ForHost(…, DualGateway dual, …)` nối `dual.Declared`.
2. `SocketSession`: zone thứ ba `"ShakeDisk"` **làm y như zone MiniGame** (LogIn bằng chữ ký, đăng ký sổ theo login, bộ mã đẩy,
   watch theo plugin, hạn đăng nhập khi không còn zone nào, `Released`, số đo) — trừ khung đá `[2,true,R]` (§2.2). `ZoneRequest.Watches`
   có cả khi zone là `"ShakeDisk"` (watch riêng của zone đó).
3. `IZoneWatches.Unwatch(string plugin)` — `1951` của Bầu Cua và đổi phòng Tứ Linh cần gỡ watch (Tài Xỉu không có lệnh rời).

## 5. Endpoint, cấu hình, Caddy

- **get-bid** (`Platform.Api/ClientConfig`): thêm `shakedisk_ws_url = wss://<origin>/ws/dual` (`BackendConfig`, giữa
  `miniGameServer` và `livestreamConfigs` theo thứ tự BEC đọc); sửa test vàng get-bid. `endpoints.json` của client giữ `ws_dual: ""`
  (chỉ là dự phòng, giá trị backend luôn thắng) ⇒ **không vá client**.
- **Caddy:** `/ws/dual` đã nằm dưới `handle /ws/*` → `gamehost` (mọi màu đang chạy) như `/ws/minigame` ⇒ không thêm khối; thêm kiểm
  định tuyến `/ws/dual` vào `deploy/scripts/caddy-selftest.sh` và tăng `expected_checks`.
- Chỉ `ws_dual`. `ws_bc` (Bầu Cua gid 12) là quyết định riêng, sau.

## 6. Test bắt buộc

- **R14:** LogIn có `items[3]` là chuỗi khác rỗng vẫn vào bằng chữ ký; chuỗi đó **không xuất hiện ở bất kỳ dòng log nào** (mọi mức).
- **Đá thiết bị hai:** đăng nhập lại bằng mật khẩu ⇒ zone Dual nhận `[2,true,4]`, watch bị gỡ, lệnh sau bị coi chưa đăng nhập.
- **Cách ly gid hai chiều:** khung vào mang gid lạ bị bỏ (handler không chạy); socket xem hai game nhận mỗi khung đúng gid của watch;
  đăng ký trùng gid/plugin làm host không lên.
- **Xả:** `SocketDrain` ⇒ socket Dual đóng 1012, ván đang chạy **không đổi trạng thái**, không void.
- **Khung vàng:** LogIn ok/từ chối, ping, LogOut — **cả JSON lẫn MessagePack**.
- Đột biến ≤ 12 chỉ trên phần chạm **tiền hoặc auth** (bộ ghi cược của game; gác gid + R14 của cổng).

## 7. Đã quyết (2026-10-15)

- **server-58 OK §3** cho 1 + 4 plugin. Danh sách bàn `"ShakeDiskPlugin"` trả **một lần** qua `Reply`, không watch (bản 1; đổi nếu bắt
  gói thấy máy chủ cũ đẩy). **Yêu cầu A:** lớp bọc watch theo GAME chỉ kiểm "plugin thuộc game gọi" — handler `SD_Y` được `Unwatch`
  `SD_X` của chính game (một socket một phòng). **Yêu cầu B:** `Watch` thay + `Dispose` watch cũ cùng plugin (1950 gửi lại ra đúng
  một watch); `Unwatch` không watch gì ⇒ không làm gì. Lệnh Tứ Linh đều `RequiresLogin`; 900 + BET_MULTI ngân sách theo người chơi.
- **lead:** (a) **CÓ** — zone Dual báo `[2,true,R]`, cùng mã R và chữ của sảnh (`LogOutReasonOf`, `IdentityMessages`); (b) **CÓ** —
  `shakedisk_ws_url` qua get-bid, dựng theo origin như mọi khoá `ws_*` (đa tên miền), Caddy chỉ thêm kiểm selftest; (c) **CÓ** —
  đúng danh sách §4, lead đọc trọn diff.
- **Lệch có chủ ý (lead chấp nhận):** zone Dual **không** gộp LogIn ở vòng đọc như zone MiniGame (`_miniGameLogInQueued`): DualSocket
  không bao giờ LogIn lại trên cùng socket (`init()` khi đã nối chỉ phát `ON_DUAL_LOGGED_IN` tại chỗ, DS:59; nối lại = socket mới),
  và ngân sách `_logins` vẫn chặn lũ. Lý do ghi ngay cạnh nhánh LogIn Dual trong `SocketSession` để không ai "sửa" lại.

## 8. Mã (nhánh `baucua/main`)

- `Platform.Protocol/Dual/` — `DualWire` (zone, số lệnh dùng chung), `DualFrames` (`Extension(gid, payload)`, `Error`).
- `Platform.GameHost/Games/Dual/` — `IDualGame`, `DualCommand`, `DualGateway` (kiểm đăng ký, gác gid, watch theo game — một đối
  tượng bọc cho mỗi (game, zone), vì người kể giữ trạng thái socket theo danh tính `IZoneWatches`), `AddDualGateway()`.
- `Realtime/**` — §4. get-bid `shakedisk_ws_url`; `caddy-selftest.sh` +2 kiểm (`expected_checks` 122).
- Test: `DualGatewayTests` (27), `SocketProtocolTests.Dual.cs` (19 trong `SocketProtocolTests`); ba bộ realtime chạy trọn: Gateway
  43 (PG thật), Protocol 197, Close 14; ZoneCommands 7; TaiXiuNarrator 135; get-bid 28.
