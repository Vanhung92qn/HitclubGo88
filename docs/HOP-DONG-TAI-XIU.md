# Hợp đồng dây — Tài Xỉu minigame (gid 100)

Ngày: 2026-10-09 (P5.0). Thiết kế: `docs/THIET-KE-P5.md` (duyệt 2026-10-09). Hợp đồng đăng nhập và socket (P3/P4) không lặp
lại ở đây: xem `docs/HOP-DONG-DANG-NHAP.md` §4.

**Nguồn:** mã client production `9d4f89c7`, gốc `Client/assets/`. Ký hiệu:
- **[TỰ ĐỌC]** — người lập đã mở dòng đó ngày 2026-10-09;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày đọc và dẫn dòng.

Bản trinh sát đầy đủ (417 dòng) giữ ngoài repo. Mọi điều thiết kế dựa vào đều đã được tự đọc lại; dòng nào còn [AGENT] chỉ là
chi tiết hiển thị.

**Sửa 2026-10-10 (soát P5.6):** sáu câu sai hoặc thiếu so với mã client (§1 "Server làm", `gS` ở §3.1, `1004` ở §3.2, `1008`
ở §3.4, danh sách `310` ở §4, phân trang ở §8) — mỗi câu nay dẫn dòng client; và những câu về server đổi theo các bản vá
N-1 … N-11, C-6, C-12 (ngân sách, chat, kể muộn, `1007`, báo huỷ-hoàn).

**Sửa 2026-10-10 (soát P5.6 vòng 2):**
- bốn câu lượt sửa trước còn để sai (NR-3): dòng `1011` ở bảng §2; "chưa có ván nào để kể" và "trường hợp nào socket cũng nhận
  được ảnh chụp" ở §1; câu về nhánh "không có cược" ở §3.4;
- những câu về server đổi theo các bản vá vòng 2:
  - NC-1, NC-2: `b` trong ảnh chụp tự đẩy; mốc kể muộn 0,7 s / 1 s; **`1004` của chính người có cược đi ngay trước ảnh
    chụp tự đẩy** của một ván đã đóng mà chưa quyết toán (§1, §3.2, §4);
  - NC-6: báo huỷ-hoàn còn nợ tới khi đi kèm câu trả lời `1005` của chính người đó (§3.2);
  - NR-1, NR-2, NR-5, NR-6: chat — dòng vượt mức thì chờ lượt, dòng chờ quá lâu chỉ về người viết, thế nào là dòng trắng,
    dấu tab (§3.7).

**Sửa 2026-10-10 (gộp vòng 2 với M3-2 của vòng 3 và M4-4 của vòng 4):** cược mà server chỉ biết là đã vào sau khi ván hết
nhận cược — trước đây hai câu nói hai điều (§3.4 "một ảnh chụp thay cho `1000`"; §3.2 "`1004` đi trước ảnh chụp tự đẩy").
Nay là một: §3.4 nói đủ socket ấy nhận gì, §3.2 dẫn sang.

**Sửa 2026-10-10 (đợt sửa thứ ba của phía người kể — N2R-1, N2R-2, N2R-3, N2R-6, N2C-1):** chỉ những câu các bản vá ấy
làm sai hoặc làm đúng:
- dòng `1011` ở bảng §2 và các gạch đầu dòng về chat ở §3.7: chỗ của mỗi giây chia cho **người viết**, dòng chờ theo
  **tuổi** (5 s), `cH` chỉ chứa dòng đã kể, server đọc mọi dòng chưa đọc; "người gửi **luôn** nhận lại" nay nêu các trường
  hợp không hứa; thế nào là dòng không hiện được (một ký tự nhìn thấy được, tối đa 3 dấu kết hợp liền nhau, không ký tự đổi
  chiều chữ);
- dòng báo huỷ-hoàn ở bảng §3.2: "hai lần là tệ nhất" thay bằng điều đúng — mỗi socket một lần, nợ chỉ hết cho báo đã đi cùng
  câu trả lời mà hàng gửi nhận.

**Viết tắt:**

| Viết tắt | Tệp |
|---|---|
| TXGV | `minigame/_restored_scripts/r001/TaiXiuGameView.ts` |
| TXMH | `minigame/_restored_scripts/r002/TaiXiuMessageHandler.ts` |
| MGNC | `minigame/_restored_scripts/r002/MiniGameNodeController.ts` |
| MGNH | `minigame/_restored_scripts/r003/MiniGameNetworkHandler.ts` |
| TXCV | `minigame/_restored_scripts/r001/TaiXiuChatView.ts` |
| TXSAV, TXSAI | `minigame/_restored_scripts/r001/TaiXiuSessionAnalytics{View,ItemView}.ts` |
| TXBHV, TXBHI | `minigame/_restored_scripts/r001/TaiXiuBetHistory{View,ItemView}.ts` |
| TXRV | `minigame/_restored_scripts/r001/TaiXiuBetRankView.ts` |
| DEF | `base/_restored_scripts/r000/Define.ts` |
| GPM | `lobby/_restored_scripts/r000/GamePlayManager.ts` |
| LV | `base/_restored_scripts/r003/LoadingView.ts` |
| IMG | `base-popup/data/sprites/taixiu/` |

**Mã nguồn hiện thực hợp đồng:**
- `backend/src/Platform.Protocol/TaiXiu/` — khung, có khung vàng ở `TaiXiuFramesTests`;
- `backend/src/Games.TaiXiu/` — luật.

---

## 1. Vận chuyển

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| Socket | socket minigame (`/ws/minigame`; JSON khi `?useWSJson=true`) | [AGENT] MGNH:39-93 |
| Khung client → server | `[6, "MiniGame", "taixiuPlugin", {cmd, …}]` | [TỰ ĐỌC] TXMH:52 (`MiniGame`/`taixiuPlugin`); [AGENT] TXGV:324, 342, 813 |
| Khung server → client | `[5, {cmd, …}]`; client đọc `e[1].cmd` | [TỰ ĐỌC] TXMH:56-58 |
| Định tuyến ở client | mọi `cmd` trong [1000, 1100) ∪ [2000, 2100) sang TXMH; TXMH chỉ hiểu 1000, 1002, 1003, 1004, 1005, 1007, 1008, 1009, 1011, số khác bị bỏ im lặng | [TỰ ĐỌC] MGNC:898; TXMH:56-146 |
| Lỗi | `[5, {cmd: 1, mgs}]` ⇒ toast toàn cục `mgs` (rỗng ⇒ "Đã có lỗi xảy ra.!"). `ERROR_MESSAGE = 1` | [TỰ ĐỌC] MGNC:892-897; DEF:1156 |
| Bộ mã | cùng hình dạng ở MessagePack và JSON. Khung MessagePack được client chuyển qua `JSON.stringify` → `JSON.parse` ⇒ mọi giá trị phải sống qua JSON (số nguyên ≤ 2^53 − 1, khoá chuỗi) | [AGENT] MGNH:62-67 |

**Đăng ký:**
- Client gửi `1005` sau **mỗi** `[1,true]` của zone MiniGame (`subcribeTaiXiu`) [TỰ ĐỌC] MGNC:839, và một lần khi mở cửa sổ
  lần đầu [AGENT] TXGV:821-823.
- Không có lệnh huỷ đăng ký: đăng ký sống theo phiên zone MiniGame, kết thúc khi `LogOut` hoặc socket đóng.
- Biểu tượng Tài Xỉu ở sảnh hiện tổng cược trực tiếp, nên mọi socket đã gửi `1005` đều nhận khung kể, kể cả khi cửa sổ chưa
  mở [AGENT] `lobby/…/r001/TaiXiuGameItemView.ts:60-91`.

**Server làm:**
- Trả **ảnh chụp đầy đủ** cho `1005`. Không phải mọi `1005` đều có câu trả lời riêng, và không trường hợp nào đóng socket:
  - nhiều `1005` đang chờ của một socket được gộp làm một;
  - lần đọc ảnh chụp lỗi: không trả lời ngay. Socket đã ở trong danh sách nhận khung kể; server đọc lại sau khoảng 1 s (rải
    ngẫu nhiên 0,5–1,5 s) và **đẩy** ảnh chụp — vẫn đọc `b` **theo khoá** cho người đó, như chính `1005` ấy;
  - chưa có ván nào để kể (host vừa khởi động, người kể chưa đọc được ván nào): không trả lời và **không hẹn đọc lại**.
    Socket đã đăng ký; ảnh chụp tới cùng lần kể đầu tiên của người kể — ở lần đọc kế (≤ 250 ms) nếu DB đã có ván, còn DB
    chưa có ván nào thì khi ván đầu tiên mở;
  - quá ngân sách `1005` của socket (3 lần liền, rồi 2 s một lần): yêu cầu bị bỏ, **không có ảnh chụp nào cho nó** — socket
    đã đăng ký vẫn nhận khung kể như cũ, không mất gì. Riêng socket **chưa** đăng ký thì vẫn được đăng ký và được đẩy ảnh
    chụp sau khoảng 1 s (đọc `b` theo khoá).
- Socket vào danh sách nhận khung kể **trước** khi ảnh chụp được đọc, và ảnh chụp xếp hàng gửi trước mọi khung kể sau nó
  (THIET-KE-P5 §4.9).
- Server cũng **tự đẩy** `1005` thay cho khung kể: khi socket bị tụt lại (quá 32 khung chờ), khi một lần đóng cược hay mở
  ván bị thấy muộn (§3.2), khi ván được kể lại.
  - Ảnh chụp tự đẩy lấy `b` từ điều host **đã biết** về ván: các vị thế nó đọc **một lần** cho cả ván (lúc kể lại, lúc đóng
    cược) cộng các cược chính host này nhận sau đó. Ván được kể bằng `1002` thì coi như biết từ lúc mở — chưa ai cược — rồi
    cộng các cược host này nhận: một socket trễ lượt ở lúc mở ván không tốn lần đọc nào.
  - Hệ quả đã chấp nhận: cược do host **khác** nhận (lúc đổi màu) không có trong ảnh chụp tự đẩy; nó hiện ở `1005` kế tiếp
    do chính socket gửi — `1005` do socket tự gửi luôn đọc `b` theo khoá cho người đó, kể cả khi câu trả lời phải đẩy sau.
  - Ảnh chụp tự đẩy của một ván **đã đóng cược, chưa quyết toán**, tới người có cược trong ván: ngay trước nó, cùng một
    lượt gửi, là `1004` của chính người đó (§3.2) — trừ khi socket đã nhận `1004` của ván ấy, hoặc đã nhận một ảnh chụp
    cho thấy ván đã đóng.
- **Mỗi `1005` có `gS` 2 hoặc 3 làm client gửi một `310`** (§4) — một đợt kể lại cho N socket là N lần `310`.

---

## 2. Lệnh client gửi — và server trả gì

Mọi lệnh định tuyến theo (zone `MiniGame`, plugin `taixiuPlugin`, `cmd`) — không bao giờ theo `cmd` đơn thuần.

| cmd | Thân | Client gửi khi | Server trả | Nguồn |
|---|---|---|---|---|
| **1005** | — | sau mỗi `[1,true]` minigame; lần đầu mở cửa sổ | `1005` ảnh chụp (§3.1; các ngoại lệ ở §1) | [TỰ ĐỌC] MGNC:839 |
| **1000** | `b` (số nguyên > 0: tổng phỉnh cộng dồn, hoặc ALL-IN = cả số dư), `aid: 1`, `sid` (phiên client đang thấy), `eid` (1 Tài, 2 Xỉu) | bấm "ĐẶT CƯỢC" khi đang trong phiên và `b ≠ 0`; ô nhập về 0 **ngay khi gửi** | nhận ⇒ `1000` (§3.4), **chỉ sau COMMIT**; từ chối ⇒ `cmd 1` (§7) | [AGENT] TXGV:327-347 |
| **1007** | `sid`, `aid: 1` | nút "Thống kê" (`sid − 1`) và nút `<` / `>` (`sid ± 1`) | `1007` (§3.5) — **luôn có trả lời** | [AGENT] TXGV:317-326; TXSAV:136-161 |
| **1009** | `L: 500`, `S: 0`, `aid: 1` | nút "Lịch sử" | `1009` (§3.6) — **luôn có trả lời** | [AGENT] TXGV:805-815 |
| **1011** | `mgs` (≤ 50 ký tự ở EditBox) | Enter hoặc rời ô chat | phát `1011` cho mọi người đăng ký, tối đa 4 dòng mỗi giây cho cả phòng — dòng vượt mức chờ lượt của **người viết** nó (§3.7). **Người gửi nhận lại dòng của mình**: cùng cả phòng, hoặc riêng mình khi dòng không được kể cho cả phòng — trừ các trường hợp §3.7 nêu rõ là không hứa | [AGENT] TXCV:155-165 |

- `1007` và `1009` dựng màn che đen chặn chạm **không có hạn chờ** (`LoadingView.show("", 7)` — 7 là thứ tự lớp), nên không
  bao giờ được bỏ im lặng [AGENT] TXGV:319, 807; LV:130-145. Server trả khung rỗng (`{ended:false}` / `items:[]`) cả khi:
  - zone chưa đăng nhập;
  - vượt ngân sách — chung cho `1007` và `1009`, tính theo **người chơi** trên mọi socket của người đó: 5 lần liền, rồi
    250 ms một lần (4 lần/giây: nhịp bấm `<` `>` nhanh nhất của một người, mỗi lần bấm chờ câu trả lời trước);
  - DB lỗi.
- Client **không tự đóng cược**: còn bấm được khi đồng hồ đã về `00`, chỉ thôi khi nhận `1003` hoặc `1004` [AGENT] TXGV:577,
  668. Server từ chối cược khi:
  - ván đã đóng hoặc `sid` sai;
  - `aid ≠ 1`, `eid ∉ {1, 2}`;
  - `b` không phải số nguyên trong [mức tối thiểu, 2^53 − 1].
- Client không bao giờ gửi: `1010` (cược miễn phí — chỉ khai báo), mọi lệnh dải 2000, huỷ cược, huỷ đăng ký [TỰ ĐỌC] TXMH:19-30.

---

## 3. Khung server gửi

Hình dạng dưới đây **chính là** khung vàng (`TaiXiuFramesTests`, cả hai bộ mã). Thứ tự khoá không quan trọng với client;
khung vàng ghim nó để phát hiện thay đổi.

### 3.1 `1005` — ảnh chụp

```
[5,{"cmd":1005,"sid":1201,"gS":2,"rmT":37000,"tFB":50000,"tFP":15000,
    "htr":[{"sid":1199,"d1":3,"d2":4,"d3":5},{"sid":1200,"d1":1,"d2":2,"d3":6}],
    "gi":[{"aid":1,"B":{"tB":1940000,"tU":16},"S":{"tB":2500000,"tU":18},"b":{"eid":1,"v":50000}}],
    "cH":[{"fu":"player01","mgs":"tai"}]}]
```

| Ô | Ý nghĩa và ràng buộc | Nguồn |
|---|---|---|
| `cH` | 15 tin chat gần nhất, cũ → mới. Đọc **đầu tiên**: thiếu ⇒ TypeError ⇒ cả khung bị bỏ ⇒ luôn gửi, kể cả rỗng | [TỰ ĐỌC] TXMH:80-81; TXCV:128-139 |
| `sid` | số phiên, nguyên, **liên tiếp** (client hỏi `sid − 1`, `sid ± 1`) | [TỰ ĐỌC] TXMH:62; [AGENT] TXGV:322 |
| `gS` | 1 = chờ (client không làm gì) · 2 = đang nhận cược · 3 = đang hiện kết quả (phần tử **cuối** của `htr` là phiên này): client hiện xúc xắc **ngay, không lắc** (`showResult(…, false, false)`) và gửi `310`. Server gửi `gS` 3 từ lúc đóng cược — một `1005` tới trong 6 s các client khác còn lắc cho thấy kết quả sớm hơn họ (đã chấp nhận, đã báo chủ dự án) | [TỰ ĐỌC] TXGV:408-416, 572-623 |
| `rmT` | ms còn lại của pha hiện tại, từ 0 tới độ dài pha (đúng −1000 bị client hiểu là "phiên mới") | [TỰ ĐỌC] TXMH:64-65; [AGENT] TXGV:441, 450 |
| `tFB`, `tFP` | ms của pha cược và pha trả. Bội số 1000 (client chia 1000, không làm tròn). `tFP` > 6000 (client lắc 6 s rồi đếm `tFP/1000 − 6`) | [TỰ ĐỌC] TXMH:66-69, TXGV:579 |
| `htr` | ≤ 100 phiên đã có xúc xắc, cũ → mới (lưới 100 ô, biểu đồ 21, dải cầu 13); không gồm phiên bị huỷ | [TỰ ĐỌC] TXGV:626-642; [AGENT] TXSHV:208-341 |
| `gi` | một phần tử, `aid: 1`. `B` = Tài, `S` = Xỉu: `tB` tiền, `tU` số người. `b` = cược **của chính người nhận** (`eid`, `v`), chỉ khi có. Sau đóng cược, `v` = cược − hoàn cân cửa và `tB` của **cả hai cửa** = `gBB` — đúng cảnh client đã dựng sau `1004` [AGENT] TXGV:680-685. Ván đang huỷ-hoàn: `tB`, `tU` = 0, không `b` | [TỰ ĐỌC] TXGV:507-525 |
| `J` | **không gửi**: chỉ được cất, không chỗ nào hiện | [TỰ ĐỌC] TXMH:81-84, TXGV:644-646 |

### 3.2 Vòng đời phiên

| Khung | Gửi khi | Client làm | Nguồn |
|---|---|---|---|
| `[5,{"cmd":1002,"sid":1202}]`, **liền sau là `1008` tổng 0** | thấy ván mới đã `COMMIT` | về 0 mọi nhãn, toast "Bắt đầu phiên mới.", đếm `tFB`; gửi `310` (hỏi số dư). `1002` chỉ về 0 các **nhãn**; bản sao tổng hai cửa của client (`_infos`) chỉ được thay bởi `1005`/`1008` — thiếu `1008` này thì câu trả lời cược đầu tiên của ván vẽ lại cửa kia bằng tổng đã cân của ván trước (e2e staging bắt được, 2026-10-09) | [TỰ ĐỌC] TXMH:115-118; [AGENT] TXGV:438-480, 507-553, 792-794 |
| `1004` (§3.3) | thấy ván đã đóng cược (có xúc xắc, kết quả từng người đã lưu); **luôn trước** `1003` | `_playing = false`; toast **"Trả Tiền Cân Cửa."** (luôn hiện); hiện "+`gR`" **chỉ khi `gR` > 0** (TXGV:675 → :561); đặt tổng **hai cửa** = `gBB`; gửi `310` | [TỰ ĐỌC] TXMH:100-114, TXGV:666-690 |
| `[5,{"cmd":1003,"d1":2,"d2":5,"d3":6}]` | ngay sau `1004` | lắc 6 s, rồi lộ (hoặc chờ người chơi "nặn"): Tài nếu tổng > 10; hiện "+(`GX − gR`)" **chỉ khi > 0** (TXGV:605 → :561); gửi `310` | [TỰ ĐỌC] TXMH:95-99, TXGV:596-610 |
| `1008` (§3.4) | ≤ 1 lần/giây khi tổng đổi, **chỉ trong giờ cược** — tới sau `1004` thì tổng hai cửa quay về số chưa cân | cập nhật tổng và số người, biểu tượng sảnh | [TỰ ĐỌC] TXMH:132-135, TXGV:507-553 |
| `[5,{"cmd":1,"mgs":"…"}]` | ván bị huỷ-hoàn, tới người có cược trong ván đó: ngay lúc đó tới các socket đang đăng ký; **và** ngay sau câu trả lời cho `1005` đầu tiên mà **chính người đó gửi** trong 10 phút kể từ lúc huỷ — kể cả khi đã báo ngay lúc đó: server không biết khung có tới tay không (socket client bỏ lại không đóng còn được phục vụ vài chục giây). Ảnh chụp server gửi **thay `1000`** cho một cược biết muộn (§3.4) được tính như câu trả lời `1005` của chính người đó: báo còn giữ cho socket ấy đi ngay sau nó, đúng một lần, và từ đó hết nợ; báo socket ấy đã nhận thì không gửi lại. Ảnh chụp server tự đẩy trong 10 phút ấy cũng kèm báo, mỗi socket một lần. **Mỗi socket nhận một báo nhiều nhất một lần**; món nợ với một người chơi chỉ hết khi một câu trả lời `1005` của chính người đó **mang báo ấy** (hoặc tới một socket đã nhận báo ấy) được hàng gửi của socket nhận — câu trả lời bị hàng gửi từ chối không xoá nợ; báo kể đúng lúc câu trả lời đang được đọc thì đi ngay sau ảnh chụp của chính câu trả lời ấy. Vì thế một người thấy lại báo trên socket khác của mình (kết nối lại, tab khác, host màu kia — mỗi host nhớ riêng), và người có cược gửi `1005` trong 10 phút ấy thì không bao giờ không nhận lần nào | toast | THIET-KE-P5 §4.9, E8-i |

`1003` không mang `sid`; client tự gắn vào phiên đang thấy.

**Thấy muộn thì không kể — gửi ảnh chụp.** Client đếm từ lúc khung **tới**: 6 s lắc từ `1003` (TXGV:572-623), cả giờ cược
từ `1002` (TXGV:438-480). Vì vậy server chỉ gửi `1004` + `1003`, hoặc `1002`, khi:
- người kể thấy thay đổi trong vòng **0,7 s** kể từ `closed_at` / `opens_at` của ván — đo bằng đồng hồ **DB** (mốc ấy do DB
  đóng dấu), không bằng đồng hồ của host — và ván chưa quyết toán;
- và khung không nằm chờ lượt của socket quá **1 s** kể từ mốc đó (0,3 s còn lại là phần cho việc phát tới cả phòng).

Muộn hơn — DB đọc chậm, host bận, socket bận — socket nhận **`1005`** thay vào: `gS` và `rmT` nói đúng ván đang ở đâu. Hệ quả ở
client cho ván đó:
- không lắc: ảnh chụp `gS` 3 cho hiện xúc xắc ngay;
- người **không có cược**: không toast "Trả Tiền Cân Cửa." (ảnh chụp không mang `G`/`GX`/`gR`);
- người **có cược**, ván chưa quyết toán: `1004` của chính người đó đi **ngay trước** `1005`, cùng một lượt gửi — một toast
  "Trả Tiền Cân Cửa.", "+`gR`" nếu > 0 (TXGV:672-675), rồi ảnh chụp cho hiện xúc xắc và "+(`GX − gR`)" nếu > 0 (TXGV:414 →
  :604-606); client gửi `310` hai lần. Không bao giờ có `1004` thứ hai cho cùng một ván: socket đã nhận `1004` của ván (hay
  một ảnh chụp cho thấy ván đóng) thì chỉ nhận ảnh chụp;
- ván đã quyết toán: chỉ ảnh chụp — số dư đã nói kết quả, và vẫn đúng qua `310`.

Ảnh chụp server gửi **thay `1000`** cho một cược biết muộn theo đúng các luật này (§3.4).

### 3.3 `1004` — kết quả tiền

```
người có cược:   [5,{"cmd":1004,"G":0,"GX":120780,"gR":0,"gB":61000,"gBB":1951000}]
người khác:      [5,{"cmd":1004,"gBB":1951000}]
```

| Ô | Ý nghĩa | Nguồn |
|---|---|---|
| `G` | chỉ cần **có mặt**: thiếu ⇒ client coi mọi ô cá nhân là 0 | [TỰ ĐỌC] TXMH:111 |
| `GX` | mọi thứ ván trả về cho người đó = hoàn + thưởng. Lúc lộ kết quả client hiện "+(`GX − gR`)" = tiền thưởng (`2m − phế`) | [TỰ ĐỌC] TXGV:674 |
| `gR` | hoàn cân cửa; client hiện "+`gR`" ngay, chỉ khi > 0 | [TỰ ĐỌC] TXGV:672-675, 561 |
| `gB` | tổng cược của người đó; nhãn "cược của tôi" hiện `gB − gR` | [TỰ ĐỌC] TXGV:680-685 |
| `gBB` | tổng **mỗi** cửa sau cân (hai cửa bằng nhau) | [TỰ ĐỌC] TXGV:680-685 |
| `C`, `CX`, `cR`, `cB`, `cBB`, `ag`, `ac` | loại tài sản thứ hai — client chỉ dùng `aid = 1`: không gửi | [TỰ ĐỌC] TXMH:111-113, TXGV:674 |

Con số trong `1004` là con số **đã lưu** lúc đóng cược. Quyết toán trả đúng con số đó, lúc client lộ kết quả
(THIET-KE-P5 §4.6–4.7, §10.1).

### 3.4 Tổng trực tiếp và xác nhận cược

```
[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":1951000,"tU":16},"S":{"tB":2500000,"tU":18}}]}]
[5,{"cmd":1000,"aid":1,"eid":2,"tB":61000,"tEB":1951000,"tU":16}]
```

- `1008` không kèm `b`. Thiếu `b` thì client không ẩn nhãn "cược của tôi" [TỰ ĐỌC] TXGV:548-549 — nhưng mỗi `1008` **dựng
  lại bản sao "cược của tôi" của client thành 0** (TXGV:508, 518), còn mỗi `1000` đặt nó lại (TXGV:794). Tới `1004`:
  - đã có một `1008` sau lần cược được nhận cuối cùng của người chơi (thường gặp: `1008` tới mỗi giây) ⇒ client đi nhánh
    "không có cược" (TXGV:682-683);
  - chưa có (cược trong giây cuối trước khi đóng) ⇒ đi nhánh "có cược" (TXGV:682).

  Nhánh nào cũng kết thúc bằng hai dòng sửa thẳng nhãn đang hiện (TXGV:684-685), nên nhãn đúng ở cả hai.
- Trong phòng trên 64 socket, `1008` và `1011` tới từng socket rải đều trong ≤ 0,9 s (không cùng một lúc); `1002`, `1004`,
  `1003` và ảnh chụp thì đi ngay.
- `1000` chỉ tới người cược, sau `COMMIT`:
  - `tB` là tổng của người đó ở cửa đó trong phiên;
  - `tEB`, `tU` là tiền và số người của cả cửa.

  Client toast "Đặt cược thành công!" rồi gửi `310` [TỰ ĐỌC] TXMH:86-94.
- `1000` **không mang số phiên**: client vẽ nó lên phiên đang hiện [TỰ ĐỌC] TXGV:792-794. Vì vậy server **không gửi
  `1000`** cho một cược mà nó chỉ biết là đã vào **sau khi ván của cược đó hết nhận cược** (lô không rõ kết quả, đọc lại
  được lúc ván đã đóng). Socket đó nhận, thay cho `1000`, **ảnh chụp `1005` của game đúng như đang diễn ra** — và trong
  lúc chờ câu trả lời này nó không nhận khung nào khác của Tài Xỉu (THIET-KE-P5 §4.5):
  - ván của cược **đã đóng, chưa quyết toán**: `1004` của chính người đó đi **ngay trước** ảnh chụp, cùng một lượt gửi —
    một toast "Trả Tiền Cân Cửa.", rồi ảnh chụp `gS` 3 cho hiện xúc xắc và "+N", như mọi người có cược nhận ảnh chụp
    thay khung đóng cược (§3.2). Một lần mỗi ván; `b.v = stake − refund`;
  - ván của cược **đã quyết toán**: chỉ ảnh chụp, có `b`; số dư đã nói kết quả;
  - server **đã sang ván sau**: ảnh chụp của ván sau, **không có `b`**. Không có toast "Đặt cược thành công!" ở ván nào;
  - server **chưa thấy** ván đóng (nó đọc ván mỗi 250 ms): ảnh chụp của ván còn đang cược, `b` là cược ấy; `1004` + `1003`
    tới sau như thường;
  - ván của cược bị **huỷ-hoàn**: ảnh chụp, rồi báo huỷ-hoàn — một lần, dù báo tới trước hay sau câu trả lời.

### 3.5 `1007` — thống kê phiên

```
[5,{"cmd":1007,"ended":true,"sid":1201,"d1":2,"d2":5,"d3":6,"st":1791000000000,
    "bs":[{"rf":0,"b":50000,"dn":"player01","eid":1,"crt":1791000001000}, …]}]
[5,{"cmd":1007,"ended":false}]
```

- `ended: true`:
  - `st` là lúc phiên mở, ms Unix;
  - `bs` là **mọi lượt cược**, mỗi lượt một dòng: `rf` hoàn của lượt đó, `b` tiền, `dn` tên hiển thị, `eid` cửa, `crt` lúc
    đặt;
  - client chia hai bảng theo `eid`, 7 dòng/trang;
  - **mọi lượt** của phiên (P7c Q5, 2026-10-13 — thay trần 2.000 lượt mới nhất của E9): client **cộng các dòng** thành
    "Tổng đặt / Tổng hoàn" mỗi cửa ([TỰ ĐỌC] TXSAV:316-331), thiếu một dòng là tổng sai; trần an toàn 20.000 lượt (~1 MB),
    phiên chạm trần thì ghi log cảnh báo.

  [TỰ ĐỌC] TXMH:119-131, TXSAV:267-300, TXSAI:33-41.
- Phiên **đã bị huỷ-hoàn**: server trả phiên đã quyết toán **gần nhất trước nó**, mang `sid` của chính phiên được trả.
  Client lấy số phiên từ câu trả lời ([TỰ ĐỌC] TXMH:125, 131 → TXGV:495-499 → TXSAV:267-270), nên nút `<` đi tiếp qua phiên
  bị huỷ và "Thống kê" mở được ngay sau một ván huỷ. Nút `>` từ phiên ngay trước một phiên bị huỷ thì đứng yên (server không
  biết chiều bấm). Không có phiên đã quyết toán nào trước nó ⇒ `ended: false`.
- `ended: false` dùng cho phiên **chưa quyết toán** — kể cả phiên đã có xúc xắc mà client còn đang lắc: server chỉ trả một
  phiên từ lúc quyết toán (§4) — phiên đang huỷ-hoàn, hoặc không tồn tại: client gỡ màn che, mở khoá nút và hiện
  "Phiên chưa kết thúc" [TỰ ĐỌC] TXMH:128-130.

### 3.6 `1009` — lịch sử cược

```
[5,{"cmd":1009,"aid":1,"items":[{"sid":1201,"eid":1,"d1":2,"d2":5,"d3":6,"b":61000,"rf":0,"po":120780,"crt":1791000001000}]}]
```

- Mỗi `item` là **một phiên** của người chơi, mới nhất trước, `min(L, 500)` mục, bỏ `S` mục đầu. Chỉ phiên đã có kết quả;
  phiên bị huỷ không hiện.
- `aid` phải là 1: khác thì client chỉ gỡ màn che [TỰ ĐỌC] TXGV:487-493.
- Các cột: Phiên `"#" + sid` · Thời gian `crt` · Cửa · Kết quả `d1-d2-d3(Tài/Xỉu)` · Đặt cược `b` · Trả cân cửa `rf` (thô,
  đỏ nếu > 0) · Tiền thắng `po`.
- **`po` = tiền thưởng nhận về (`payout`), 0 khi thua** (E9).
- `crt` = lúc người chơi đặt cược đầu tiên trong phiên đó.
- Lỗi sẵn của client về số âm: client in `"-" + formatNumber(po)` khi `po < 0`, nên âm sẽ ra hai dấu trừ.

[TỰ ĐỌC] TXBHV:91-121, TXBHI:84-140.

### 3.7 `1011` — chat

```
[5,{"cmd":1011,"fu":"player01","mgs":"tài đi"}]
```

- `fu` luôn có: `fu` null làm tin thành dòng hệ thống chữ đỏ [AGENT] ChatItemView.ts:53-65.
- Tên tô vàng khi bắt đầu bằng `"[TOP"` hoặc trùng tên của chính mình. Tên của chính mình chỉ được biết qua `cmd 100` trên
  socket minigame — P5 không gửi (E9) [AGENT] MGNC:879-891.
- JSON viết ký tự ngoài ASCII thành `\uXXXX`; `JSON.parse` đọc lại như cũ.
- Server bỏ im lặng — client thấy: ô nhập đã trống (nó tự xoá khi gửi), không có dòng nào hiện ra, không có toast; lượt
  chat của người chơi vẫn bị tính:
  - dòng **không có gì nhìn thấy được** — phải có ít nhất **một** ký tự hiện ra: chữ, số, dấu câu hoặc ký hiệu (Unicode
    loại L, N, P, S) mà không thuộc nhóm "mặc định bỏ qua" (`Default_Ignorable_Code_Point` của Unicode 16.0.0, 4.174 điểm
    mã: U+00AD, U+200B–U+200F, U+2060–U+206F, U+FEFF, các bộ chọn biến thể U+FE00–U+FE0F, các thẻ U+E0000–U+E0FFF, bốn ký
    tự độn Hangul U+115F, U+1160, U+3164, U+FFA0…) và không phải ô Braille trống U+2800. Khoảng trắng, ký tự định dạng,
    dấu kết hợp đứng một mình (U+FE0F có trên mọi bàn phím emoji), điểm mã dùng riêng hay chưa gán **không** làm nên một
    dòng. Chúng nằm **giữa** một dòng có chữ thì vẫn qua (dấu nối của emoji, dấu của tiếng Việt viết rời);
  - dòng có **hơn 3 dấu kết hợp liền nhau** (Unicode loại M; tiếng Việt viết rời cần 2: `ệ` = e + dấu nặng + dấu mũ) — chữ
    chồng dấu đè lên các dòng trên dưới; ký tự "mặc định bỏ qua" chen giữa hai dấu không ngắt chuỗi;
  - dòng có ký tự **đổi chiều chữ** (U+202A–U+202E, U+2066–U+2069): mỗi mục chat là một nhãn, ký tự ấy lật ngược phần chữ
    sau tên người viết;
  - dòng có ký tự điều khiển (xuống dòng, NUL…) hay dấu tách dòng/đoạn (U+2028, U+2029). Ô nhập của client là một dòng 50
    ký tự, không gửi được các dòng đó; một dòng 49 lần xuống dòng từng làm mục chat cao 49 dòng ở mọi người (nhãn tự xuống
    dòng và tự cao lên).
  - Không chặn: ký hiệu mà phông chữ không có hình (U+FFFC, U+1D159… — loại S, hiện một ô vuông hoặc không gì) và dòng
    chỉ gồm các ký hiệu như vậy.
- **Tab** (U+0009) là ngoại lệ: ô nhập giữ lại tab của đoạn dán vào, nên server ghi nó thành **một dấu cách** thay vì bỏ cả
  dòng (độ dài không đổi).
- Quá 50 ký tự hoặc quá nhanh ⇒ `cmd 1` (E8-g). Ngân sách chat tính theo **người chơi** trên mọi socket của người đó: 2 dòng
  liền, rồi 3 s một dòng.
- Cả phòng nhận **tối đa 4 dòng mỗi giây** dưới dạng `1011`. Dòng vượt mức **chờ lượt**, và chỗ của mỗi giây chia cho
  **người viết**, không cho dòng: chỗ trống thuộc về người viết **được kể lâu nhất về trước** (chưa từng được kể thì trước
  hết), cho dòng chờ cũ nhất của người đó. Ai viết thưa hơn một vòng — (số người đang chờ) / 4 giây — thì dòng nào cũng được
  kể ngay; ai viết dày hơn thì mỗi vòng được một dòng. Viết lúc nào, viết bao nhiêu dòng cũng không giành thêm được chỗ.
  - Một dòng chờ **tối đa 5 giây** tính từ lúc DB ghi nó (đồng hồ của DB). Được kể thì trễ không quá 5 giây (cộng lượt
    gửi của socket); quá 5 giây thì không kể cho cả phòng nữa: server gửi `1011` ấy **riêng cho các socket của người viết**
    — client không tự hiện tin của mình (TXCV:155-165), không nhận lại thì người viết chỉ thấy ô nhập trống. Cũng vậy với
    dòng vượt giới hạn hàng chờ: mỗi người viết tối đa 4 dòng chờ, cả phòng 256 dòng. Không dòng nào được kể hai lần, không
    dòng nào đã trả riêng lại được kể cho cả phòng.
  - `cH` của ảnh chụp chỉ chứa các dòng **đã kể** cho cả phòng, theo thứ tự đã kể — dòng còn chờ không có trong đó (có thì
    client hiện nó hai lần: một lần từ `cH`, một lần khi tới lượt). Người viết có dòng được trả riêng thì `cH` của **chính
    người đó** có thêm dòng ấy, đúng chỗ socket của họ đã nhận, cho tới khi 15 dòng khác đã được kể sau nó (host giữ khung
    riêng như vậy cho tối đa 256 người; quá thì người giữ lâu nhất mất dòng riêng ở ảnh chụp kế).
  - Server đọc **mọi dòng chưa đọc**, cũ trước, 64 dòng mỗi lần đọc (4 lần/giây): một loạt dòng viết cùng lúc không che
    được dòng viết trước nó.
  - **Không hứa** (người viết cũng không nhận lại): (a) hơn 256 dòng/giây kéo dài — khi còn hơn 1.280 dòng chưa đọc, server
    nhảy tới 64 dòng mới nhất; các dòng bị nhảy qua không tới ai, được **đếm** (`taixiu.chat.unread`) và ghi log; (b) các
    dòng có sẵn khi một host vừa khởi động đọc chat lần đầu — chỉ vào `cH`, không được kể lại như tin mới; (c) dòng mà lệnh
    ghi của nó hoàn tất sau khi hơn 128 dòng mới hơn đã được đọc.
  - Hai host (lúc đổi màu) mỗi host tự chia lượt cho các socket của mình: cùng một dòng có thể được kể cho cả phòng ở host
    này và chỉ trả riêng cho người viết ở host kia.

---

## 4. Thời gian

```
1002 {sid} ── nhận cược tFB (50 s) ──▶ đóng cược ─▶ 1004 + 1003 ── lắc 6 s ─▶ lộ ── 9 s ─▶ 1002 {sid+1}
                                                     └── quyết toán ở +9 s: tiền về ví ─▶ đẩy 310
```

- Thời gian do server cấp, client tự đếm: nhịp **0,98 s**, giữ `00` thêm một nhịp [AGENT] TXGV:427-435, 472-479.
- Không ô nào là mốc giờ tuyệt đối.
- **Client tự gửi `310`** (socket sảnh) ở:
  - mỗi `1002`;
  - mỗi `1004`;
  - lúc lộ kết quả;
  - mỗi xác nhận cược;
  - **mỗi `1005` có `gS` 2** (TXGV:409 → `startNewGame` → :446) **và mỗi `1005` có `gS` 3** (TXGV:414 → `showResult` →
    :605 → :561): mỗi lần đăng ký, mỗi lần zone đăng nhập lại, mỗi ảnh chụp server tự đẩy.

  [AGENT] TXGV:446, 561, 605; [TỰ ĐỌC] TXMH:94, TXGV:408-416. Vì vậy tiền thắng **chỉ được về ví lúc lộ kết quả**: về sớm hơn thì số dư
  sảnh lộ kết quả trước xúc xắc.

**Khung tới muộn hay bị lỡ** [AGENT] TXGV:421-480, 572-624:
- Lỡ `1002`: client đứng ở màn kết quả tới `1005` hoặc `1002` kế.
- `1004` tới sau lúc lộ: tiền thưởng không bao giờ hiện.
- `1002` tới khi chưa lộ xong: phần lộ bị cắt.
- Server không gửi `1004` + `1003` / `1002` muộn quá 1 s (người kể tự thôi kể từ 0,7 s): nó gửi `1005` thay vào — với
  người có cược, `1004` của chính họ đi ngay trước `1005` đó (§3.2).

---

## 5. REST

`GET {services.sa}?command=fetch-mini-game-ranking&gameName=T%C3%A0i%20X%E1%BB%89u`, header `Authorization: <access token>`
thô [AGENT] TXRV:36-52, GHN:159-207.
- **Trả:** `{"status":0,"data":{"topAssets":[{"topUsers":[{"displayName":"…","total":…}]}]}}`. Client chỉ đọc
  `topAssets[0]`, popup 10 dòng.
- **`total`:** lãi ròng trong ngày nghiệp vụ (E9), chỉ người có lãi (> 0), cao nhất trước.
- **`status` 500:** client làm mới token rồi gọi lại.
- **Client đọc `data.topAssets[0].topUsers` với mọi `status` khác 500** khi HTTP 200 [TỰ ĐỌC] GHN:173, TXRV:42 ⇒ mọi câu trả
  lời HTTP 200 đều mang đủ hình dạng đó, rỗng nếu cần. Không đọc được ⇒ **HTTP 503**: client báo "Có lỗi xảy ra khi kết nối.
  Bạn vui lòng thử lại!" [TỰ ĐỌC] GHN:179-180.
- `fetchTXUJackpotHistory` là mã chết: lớp gọi nó không gắn vào prefab nào.

---

## 6. Luật (đã chốt 2026-10-09)

| Luật | Giá trị | Nguồn / quyết định |
|---|---|---|
| Thắng | Tài ⇔ tổng > 10; không có luật bộ ba | [TỰ ĐỌC] TXGV:596-610; ảnh `IMG/tut_tx.png` |
| Cửa | một cửa mỗi người mỗi phiên; cược nhiều lần cùng cửa thì cộng dồn | [TỰ ĐỌC] TXGV:507-525 (một `b`); E5 |
| Cân cửa | cửa nặng hơn được hoàn phần chênh, **từ lượt đặt sau cùng** ngược lên, lượt cuối có thể hoàn một phần | ảnh luật "trả lại tiền … cho user đặt sau để cân cửa"; E5 |
| Trả thưởng | phần khớp `m` của người thắng nhận `2m − ⌊m × 2%⌋` | E2 = C |
| Ảnh luật | **giữ nguyên** "Tiền thắng = Tiền cược x 2" | E2 = C |
| Mức cược | tối thiểu 1.000; không trần ngoài số dư | E4 |
| Thời lượng | cược 50 s, trả 15 s | E3 |
| Hũ | không | E6 |
| Phỉnh | 1K 10K 50K 100K 500K 5M 10M 50M, cộng dồn; ALL-IN = cả số dư | [AGENT] TXGV:178, 292-358 |

---

## 7. Câu chữ (`cmd 1`, E8)

| Mã | Khi nào | Câu chữ |
|---|---|---|
| a | hết giờ cược, hoặc `sid` không phải phiên đang nhận cược | "Đã hết thời gian đặt cược." |
| b | thiếu tiền | "Số dư không đủ." |
| c | đã đặt cửa kia trong phiên này | "Mỗi phiên chỉ được đặt một cửa." |
| d | dưới mức tối thiểu | "Mức cược tối thiểu là 1.000." |
| e | phiên đăng nhập đã hết | "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." |
| f | bấm cược quá nhanh | "Thao tác quá nhanh, vui lòng thử lại." |
| g | chat quá nhanh / quá 50 ký tự | "Bạn gửi tin quá nhanh." / "Tin nhắn tối đa 50 ký tự." |
| h | hệ thống bận, hoặc zone minigame chưa đăng nhập | "Hệ thống đang bận, vui lòng thử lại." |
| i | ván bị huỷ-hoàn | "Phiên #{sid} đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." |
| — | cược sai định dạng: `b` không phải số nguyên trong [1, 2^53 − 1], `aid` ≠ 1, `eid` ∉ {1, 2} (client đúng không gửi được) | "Bet không hợp lệ!" — câu chữ sẵn của client (TXGV:344) |

Câu chữ sẵn của client:
- "Bắt đầu phiên mới.", "Đặt cược thành công!", "Trả Tiền Cân Cửa.", "Phiên chưa kết thúc" — [TỰ ĐỌC] TXGV:672, TXMH:130;
  [AGENT] TXGV:450, 793;
- "Phiên mới chưa bắt đầu!", "Vui lòng nhập tiền đặt!", "Bet không hợp lệ!" — client tự chặn, [AGENT] TXGV:344-346.

---

## 8. Lỗi sẵn của client — ghi lại, không sửa

- **Phân trang lịch sử cược:** nút trang sau so `currentPage + 1 < số mục / 6 (+1 nếu còn dư)` — không làm tròn — nên khi
  số mục là bội của 6, từ 12 trở lên, thì **không tới được trang cuối**: 12 mục không sang được trang 2, 18 mục không sang
  được trang 3 [TỰ ĐỌC] TXBHV:61-63, 81.
- **Tiền thắng âm** in hai dấu trừ [TỰ ĐỌC] TXBHI:138 — server không gửi số âm.
- **Lịch sử cược bản mini** không có nhánh "Chờ kết quả" / "Đã huỷ": `d1` null hiện `"null-null-null(Xỉu)"` [TỰ ĐỌC]
  TXBHI:99-102 — server chỉ gửi phiên đã có kết quả.

---

## 9. Đừng nhầm với

- **`tai_xiu_livestream` (gid 305) và `c5_taixiujackpot` (gid 327):** socket và REST riêng, không dùng `taixiuPlugin`.
- **Dải 2000 `TaiXiuKhongCan_Message`** (có hũ 2010/2011) và `CMD_SUB_TAI_XIU` trong
  `lode/_restored_scripts/r003/Define2.ts:111`: mã chết.
- **Hệ cũ (`LuckyDice`):** chỉ tham chiếu. Không mang sang lỗi kiến trúc nào trong số này (khác với tính năng admin set kết quả thủ công qua P8 — tính năng đó hợp lệ):
  - ép kết quả tự động (server tự lái RNG không qua admin);
  - hũ người thật không trúng được;
  - RNG `byte % 6`;
  - phế `float` không có tài khoản nhận;
  - quyết toán đua với job hoàn;
  - số liệu hiển thị bịa;
  - gửi Telegram mỗi cược.
