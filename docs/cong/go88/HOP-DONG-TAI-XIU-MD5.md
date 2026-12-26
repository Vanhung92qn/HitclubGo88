# Hợp đồng dây — Tài Xỉu MD5 đời B (Go88, Hitclub; gid client 101, mã chuẩn 2100)

Ngày: 2026-12-14 · Trạng thái: ĐÃ SOÁT — lead cổng duyệt hướng ngày 2026-12-14 (bước M2 của làn TX MD5). Khung và người kể: M3a
(`TaiXiuMd5SimmsJsonWire`, `TaiXiuNarrator`); host 2100, lệnh, `2009`, ba câu từ chối: M3b (`TaiXiuMd5Hosting`, `TaiXiuMd5Commands`,
`TaiXiuMd5Bets`); REST lịch sử cược và xếp hạng: M3c (`SimmsJsonRest.History`, `SimmsJsonRest.Ranking`); e2e: M3d (`e2e/genb-txmd5-wire.mjs`
dây Go88 + Hitclub, `e2e/genb-txmd5-flow.mjs` giao diện Hitclub; pha `txmd5-wire`, `txmd5-flow` của `e2e/genb-local.mjs`). Quản trị: M4
(mục 12). **Không quỹ từ V770** (chủ chốt 17/12, Phiếu B M1): nhà cái trả từ vốn nhà cái; câu từ chối "quỹ" bỏ (mục 0, 3.9, 12).
**Bàn ảo và chat từ V771** (Phiếu B M2, 17/12): khách hiển thị, không tiền (mục 13). **Chữ chạy sảnh `cmd 10`** (Phiếu A F4 phần MD5,
17/12): người thật và khách bàn ảo thắng lớn (mục 3.11). **Đông như Tài Xỉu và top ảo từ V773** (Phiếu B M4, lead duyệt 18/12): bàn ảo
2.000 khách lúc đông, ở 20 phút; "Tổng thắng" xếp người thật giữa 20 người đua của ngày (mục 8, 13).

Mục lục: 0 Luật và quyết định · 1 Socket, phong bì, định tuyến · 2 Lệnh client gửi · 3 Khung server gửi · 4 Nhịp ván · 5 Chuỗi MD5 ·
6 Không lộ · 7 Số dư · 8 REST và cấu hình · 9 So với Tài Xỉu 100 đời B · 10 Hitclub khác gì · 11 Câu hỏi mở · 12 Quản trị ·
13 Bàn ảo và chat

**Nguồn:**
- Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`), gốc `assets/scripts/`.
- Hitclub `H:\out\hitclub_PROJECT` (HEAD `a2227eca9`), cùng gốc.

Ở năm tệp MD5 (TXM, TXR, TKP5, LSH5, GRV), hai client chỉ khác dòng `import`; TXN5 khác 6 dòng, cũng ngoài dây (đã `diff` ngày
2026-12-14). Vì vậy dòng dẫn dưới đây dùng chung cho cả hai cổng; chỗ lệch số dòng ở mục 10.

Ký hiệu:
- **[TỰ ĐỌC]** — người lập đã mở dòng đó ngày 2026-12-14;
- **[SUY]** — rút từ dòng đã đọc, chưa kiểm bằng client chạy thật.

Hợp đồng Tài Xỉu thường đời B (gid 100), cùng socket mini: `HOP-DONG-TAI-XIU.md` trong thư mục này. Tệp này dẫn về đó những gì
dùng chung (socket mini, đăng nhập, ping, `317`).

Viết tắt (dưới `assets/scripts/`; Hitclub thay `T642` bằng `T643`):

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| TXM | `T105/TaiXiuMd5Controller.ts` | TXR | `T104/TaiXiuMD5RequestHandle.ts` |
| TXN5 | `T103/TXMd5MinigameNode.ts` | TKP5 | `T106/TKPTXMD5.ts` |
| LSH5 | `T106/PopupTaiXIuLSHuMD5.ts` | CHC5 | `T106/ChatControllerMD5.ts` |
| MCH | `T642/MessageCardGameHandler.ts` | WMH | `T642/WSMiniGamesHandle.ts` |
| MGN | `T589/MiniGameNode.ts` | GRV | `T607/GameReplaceVariant.ts` |
| GPM | `T606/GamePlayManager.ts` | | |

## 0. Luật và quyết định

**Client không có ảnh luật MD5** — lead chốt luật 14/12.
- Không có ảnh luật tại chỗ:
  - prefab `MiniG/TaiXiuMD5*.prefab`, `TX/*MD5*.prefab` chỉ có nhãn ("Chuỗi Hash:", "Chuỗi Kết Quả:", "Phiên lỗi - Hoàn tiền",
    "Nổ Tài:", "Nổ Xỉu:"…);
  - atlas `_atlas/txmd5.plist` chỉ có khung, xúc xắc và phỉnh `1K` … `50M`;
  - không nơi nào ghi tỉ lệ trả.
- Nút trợ giúp tải ảnh từ xa theo khoá `taiXiuMD5` / `taiXiuMD5GuideCheck` (TXM:539-556, 1794-1809 [TỰ ĐỌC]). Ảnh luật của ta vẽ ở M6
  (mục 11 mục 3), nhưng `popupFAQRemoteConfig` vẫn `{}` cho tới khi chủ phát hành bản client có vá FAQ-1 (mục 8). Cấu hình đã viết sẵn,
  để TẮT (`SimmsJsonFaq.ReleaseLoadsRemoteImages`, phiếu A F5, 17/12).
- Theo chủ (14/12): "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có thì theo ý của bạn , còn nó có bất
  buộc theo nó không tự sửa" ⇒ **client không có ảnh luật ⇒ lead chốt 14/12**.
- Cũng theo chủ (14/12, lead chuyển lời): "không phải bắt buộc gì cũng theo client… client cùi thì nâng cấp…" ⇒ mặc định theo backend,
  vá client cho khớp.

Luật lead chốt 14/12:

| Mục | Luật |
|---|---|
| Cửa | Tài (tổng > 10, `eid` 1) / Xỉu (`eid` 2). Mỗi ván một cửa mỗi người (khoá vị thế của họ, như TX 100) |
| Trả | Cược thắng trả **1,98 × tiền cược, gồm vốn**, làm tròn xuống từng cược (`Md5Settlement.ReturnOf`: 19.800 phần vạn). Thua mất cược |
| Cân cửa | **Không** (nhà cái nhận hết, khác TX 100); không phế |
| Hũ | **Không** (`tJpV` 0, `iJp` false). Khung hũ của client đã ẩn sẵn trong prefab (mục 3.8) |
| Tối thiểu | 1.000 (C4); client tự chặn `gold < 1000` (TXM:649-651 [TỰ ĐỌC]) |
| Trần | `TaiXiu:Md5:*`: mặc định 500.000.000 mỗi lệnh, 1.000.000.000 mỗi người mỗi ván (C2) |
| Tất tay (`a`) vượt trần | **Cắt về trần** (lead 14/12, N2; thay C3 "từ chối"): số nhận = min(số dư lúc khoá, trần lệnh, trần phiên − đã cược). Trần phiên còn dưới mức tối thiểu ⇒ từ chối "vượt trần phiên". Lệnh không tất tay vượt trần vẫn bị từ chối (`Md5BetAdmission`) |
| Nhà cái trả | **Không quỹ** (chủ chốt 17/12): nhà cái trả từ **vốn nhà cái** (`HouseCapital`, loại 31, được âm, không trần). Lúc nhận cược, phần thưởng vượt tiền cược của ván (`reserve` = max(0, max(trả Tài, trả Xỉu) − tiền cược)) chuyển từ vốn nhà cái vào ký quỹ ván; quyết toán trả phần ký quỹ không trả cho ai về vốn nhà cái, huỷ trả lại `reserve`. Không bao giờ từ chối cược vì nhà cái. Từ V770 (Phiếu B M1); trước đó là một tài khoản quỹ 2100, cược làm quỹ thiếu phần giữ chỗ bị từ chối (plan M1 e, bỏ) |
| Giờ | 50 s cược + 15 s trả (C5) |

Can thiệp (chủ chốt 14/12, nguyên văn):
- "Set kết quả ván hiện tại chấp nhận khi chỉnh md5 không khớp . và auto cũng thế chấp nhận đánh đổi".
- Set kết quả áp cho **ván đang chạy, lúc đóng**. Thứ tự khi đóng: lệnh set → auto thua (AL1) → xúc xắc đã rút; chỉ lái khi cần.
- Auto thua AL1 = lái lúc đóng như TX 100. Tiền lệ đã chấp nhận "lái là lộ": Sicbo (`docs/NHAT-KY.md`, 2026-12-10).
- Ván bị lái: `rs` mang xúc xắc **hiện** (xúc xắc trả tiền) ⇒ MD5(`rs`) ≠ `md5` đã công bố. Chủ đã chấp nhận đánh đổi này. Dòng cam kết
  trong DB giữ nguyên xúc xắc rút.

## 1. Socket, phong bì, định tuyến

- Socket mini, đăng nhập, ping/pong, mất kết nối: như TX 100, xem mục 1 của `HOP-DONG-TAI-XIU.md`.
- Client gửi `["6","MiniGame","taixiuKCBPlugin",{cmd,…}]` bằng JSON; type là **chuỗi** `"6"` (TXR:20-76 [TỰ ĐỌC]).
- Server gửi `[5,{cmd,…}]`.
- Plugin, gid và số lệnh đến từ `GameReplace.TaiXiuMD5Variant` (GRV:62 [TỰ ĐỌC]): plugin `taixiuKCBPlugin`, gốc lệnh 2000, gid 101.
  - Khoá cấu hình `gameReplaceConfig.taiXiuMd5` có thể đè các giá trị này (GRV:1-60 [TỰ ĐỌC]).
  - Ta **không gửi** khoá đó ⇒ `toWireCmd` là ánh xạ đồng nhất.
- Định tuyến (CLAUDE.md §8): zone `MiniGame`, plugin `taixiuKCBPlugin` → game 2100. Không va TX 100 (`taixiuPlugin`, lệnh 1000–1016).
- Số lệnh: MCH:57-69 (enum `TAIXIU_MD5`); gid: MCH:101 (`GAME.TAIXIU_MD5 = 101`), MCH:147 (`"vgmn_101"`) [TỰ ĐỌC].
- Host (M3b): game 2100 chỉ chạy trên host đời B. `AddSimmsJson` gọi `AddTaiXiuMd5`; mọi dịch vụ của ván 2100 (kho, người kể, bộ lái
  ván, bộ ghi cược, chat) đăng ký theo khoá 2100, cạnh TX 100 không khoá. Lệnh MD5 nằm trong khối riêng của `ForGenerationB`.
  - Host Sunwin không có 2100: bài `A_sunwin_host_has_no_tai_xiu_md5` (không dịch vụ khoá 2100, hợp đồng thuê 2100 không ai giữ, `2000`
    gửi tới không được trả lời).
  - `2001` của MD5 chỉ dừng MD5; TX 100 trên cùng socket vẫn chạy (bài `One_socket_watches_tai_xiu_100_and_md5_apart…`).

| Tên client | cmd | Chiều |
|---|---|---|
| `SUBSCRIBLE` | 2000 | gửi lên; trả ảnh chụp |
| `UNSUBSCRIBLE` | 2001 | gửi lên; cũng là `c` của khung lỗi MD5 (mục 3.9) |
| `ADD_BETTING` | 2002 | gửi lên; trả xác nhận |
| `BATCH_BETTING` | 2003 | không ai dùng |
| `FETCH_BETTING_HISTORY` | 2004 | có hàm gửi, không ai gọi |
| `START_BETTING` | 2005 | server → client |
| `END_GAME` | 2006 | server → client |
| `UPDATE_BETTING` | 2007 | server → client |
| `CHAT` | 2008 | hai chiều |
| `FETCH_SESSION_DETAIL` | 2009 | gửi lên; trả chi tiết phiên |
| `FETCH_JACKPOT_HISTORY` | 2010 | gửi lên; trả lịch sử hũ |
| `SUBSCRIBLE_TAIXIU_MD5_LOBBY` | 2011 | chỉ icon sảnh đọc; client không gửi (mục 3.10) |

## 2. Lệnh client gửi

| cmd | Thân | Gửi khi | Nguồn |
|---|---|---|---|
| 2000 | `{cmd}` | Mở cửa sổ (`SubscribeTaiXiu(true)`: TXN5:68, 90); trang lấy lại focus (TXN5:126); mỗi lần socket mini đăng nhập **nếu cửa sổ đang mở** (WMH:127-136); nút SUB (TXM:1810-1813). Chỉ gửi khi cờ "đã đăng ký" tắt, trừ lần ép | TXR:38-45 [TỰ ĐỌC] |
| 2001 | `{cmd}` | Đóng cửa sổ (TXM:445), nút UNSUB (TXM:1814-1817). Không chờ trả lời | TXR:46-51 [TỰ ĐỌC] |
| 2002 | `{cmd,b,sid,aid:1,eid,sqe,a}` | Bấm "Đặt" (TXM:589-628) | TXR:20-30 [TỰ ĐỌC] |
| 2008 | `{cmd,mgs}` | Gửi chat. Client không tự hiện dòng của mình: chờ server phát lại | TXR:55-60; CHC5:66-69 [TỰ ĐỌC] |
| 2009 | `{cmd,sid:"<n>",aid:"1"}` — `sid`, `aid` là **chuỗi** | Nút thống kê: `sid` = phiên hiện tại − 1 (TXM:501); nút `<` `>` trong popup (TKP5:388, 393) | TXR:61-67 [TỰ ĐỌC] |
| 2010 | `{cmd,aid:"1"}` | Nút lịch sử hũ, chỉ khi nhãn hũ khác rỗng (TXM:1829-1836) | TXR:68-73 [TỰ ĐỌC] |
| 2004 | `{cmd,L:13,aid:1}` | **Không ai gọi** `getBetHistory` (grep `getBetHistory` dưới `assets/scripts`: chỉ có chỗ định nghĩa). Lịch sử cược đi REST (mục 8) | TXR:31-37 [TỰ ĐỌC] |

**Ô của `2002`** (TXM:589-628 [TỰ ĐỌC]):
- `b`: số tiền cộng dồn các phỉnh đã chọn (`inputingMoney`). Phỉnh: `listDataBet` (TXM:118, 300-302).
- `sid`: phiên đang hiện.
- `eid`: 1 Tài, 2 Xỉu, theo nút đang chọn (TXM:614-617).
- `sqe`: chế độ nặn (`isNan`), chỉ hiển thị ⇒ server bỏ qua.
- `a`: tất tay, `true` khi `b == gold` (TXM:618-622). Server đặt số dư đọc dưới khoá, cắt về trần (mục 0). Khoá chống trùng của lô là
  lệnh như client gửi (`b`, `a`, `eid`, `sid`), không phải số đã cắt: gửi lại cùng lô ⇒ đọc lại đúng số đã nhận lần đầu.
  - Ta đọc `a` (M3b, `TaiXiuMd5Bets.TryReadAllIn`): vắng hoặc `null` ⇒ không tất tay; `true`/`false` ⇒ đúng giá trị đó; kiểu khác ⇒ từ chối
    như cược sai (client không bao giờ gửi kiểu khác).

**Client tự chặn trước khi gửi `2002`** (TXM:589-628, 649-657 [TỰ ĐỌC]):
- đang chờ trả lời cược ⇒ khoá tối đa 3 s;
- ván chưa mở (`playing` tắt) ⇒ "Phiên mới chưa bắt đầu!";
- chưa chọn tiền ⇒ "Vui lòng nhập tiền đặt!";
- mạng hoặc socket không ổn ⇒ thông báo mạng;
- đồng hồ cược đã hết ⇒ "Vui lòng chờ!";
- `gold < 1000` ⇒ "Bạn không đủ số dư";
- `b > gold` ⇒ hạ về `gold` rồi gửi kèm `a: true` ("Bạn không đủ số dư. Đặt tất tay.").

Cờ chờ trả lời (`isWaitingBetReponse`) chỉ được nhả khi nhận `2002` thành công (`updateInputingMoney`, TXM:1527-1539 [TỰ ĐỌC]).
Cược bị từ chối thì nút khoá tới hết 3 s. Lead 14/12: ghi nhận, đo ở M3; không vá nếu client tự mở lại sau 3 s.
- **Đo ở M3d** (`genb-txmd5-flow.mjs`, client Hitclub bản `d92db989`): sau `2002` bị từ chối (quỹ 0), bấm "Đặt cược" lại sau 1 s ⇒ không
  gửi gì, không câu nào; bấm lại sau 3,3 s ⇒ gửi lại đúng lô đó. Client tự mở lại sau 3 s ⇒ **không vá**.
  - Từ V770 không còn quỹ để từ chối: bài e2e đo cùng khoá đó bằng lời từ chối **cửa kia** (cược Tài được nhận, rồi Xỉu cùng ván ⇒
    `OtherSide`).

## 3. Khung server gửi

Mọi khung là `[5,{cmd,…}]`. Client bỏ qua khung khi thân là `null` (TXM:709 [TỰ ĐỌC]). Trừ `2000`, `2009`, `2010`, mọi khung bị bỏ
khi cờ `isSubscrite` tắt (TXM:767, 781, 806, 813 [TỰ ĐỌC]).

### 3.1 `2000` — ảnh chụp

Đọc ở TXM:711-765, `resetSession` TXM:886-911, `updateBetInfo` TXM:989-1023; icon sảnh đọc cùng khung ở TXN5:185, 254-282 [TỰ ĐỌC].

| Ô | Kiểu / ví dụ | Server gửi | Nghĩa |
|---|---|---|---|
| `sid` | 1201 | luôn | Phiên hiện tại |
| `gS` | 1 · 2 · 3 | luôn | 2: đang nhận cược. 3: đã đóng, đang hiện kết quả / trả. 1: còn lại (xem dưới bảng) |
| `rmT` | ms | luôn | gS 2: thời gian cược còn lại. gS 3: thời gian tới phiên sau |
| `tFB`, `tFP` | ms | luôn | Độ dài pha cược và pha trả. Client trừ 2.500 ms khỏi `tFB` (TXM:736) |
| `htr` | `[{sid,d1,d2,d3}]`, cũ → mới | luôn | Lịch sử **các ván đã đóng**. Ở gS 3 phần tử cuối là phiên này; client cắt nó ra (TXM:899) |
| `hst` | `[{s,d:"d1d2d3"}]` | **không** | Dạng thay thế của `htr` (TXM:962-984); có `hst` thì client bỏ `htr` (TXM:740) |
| `bs` | `[{eid,v,bc,b}]` | luôn | Mỗi cửa: `v` tổng tiền, `bc` số người, `b` cược của chính người nhận. Phần tử thiếu `bc` bị bỏ qua (TXM:995) |
| `md5` | 32 hex thường | **chỉ gS 2** | Băm của ván đang mở; client chỉ đọc khi **không** có `rs` (TXM:750) |
| `rs` | `#1201{3-4-5}<key>` | **chỉ gS 3** | Chuỗi kết quả (mục 5) |
| `d1`..`d3` | 1–6 | **chỉ gS 3** | Xúc xắc hiện. Cửa sổ hiện ngay (TXM:900-902); icon sảnh tô Tài/Xỉu (TXN5:255-259) |
| `wm` | số | **chỉ gS 3** | Tổng trả về (gồm vốn) của chính người nhận ở phiên này; 0 nếu không thắng hay chỉ xem (TXM:759) |
| `cH` | `[{fu,mgs,uid?}]` | luôn | Lịch sử chat, **bắt buộc là mảng** (CHC5:97-130: `loadChatHistory`, `creatChatHistory`). `fu` là chuỗi |
| `tJpV` | 0 | luôn | Nhãn hũ (TXM:764). Không hũ ⇒ 0 |
| `ets` | — | **không** | `"SHA256"` chỉ đổi nhãn và khoá FAQ (TXM:741-743). Thiếu ⇒ chế độ MD5 |
| `enableEvent`, `eventMgs`, `eventUrl` | — | **không** | Banner sự kiện (TXM:751-757) |
| `ag`, `ac`, `fbn`, `fba` | — | **không** | Được đọc vào biến nhưng `resetSession` không dùng (TXM:746-749, 886) |

**`gS` 1 — ảnh chụp vẫn gửi** (lead 14/12, M3a):
- Khi nào: ván đã quá giờ cược mà chưa đóng; ván đang hoàn hay đã huỷ; ván đã đóng mà ảnh chụp thiếu xúc xắc của chính ván đó hoặc thiếu
  `rs` (không xảy ra nếu người kể đúng; lưới chặn ở dây).
- Client: `resetSession` nhánh gS 1 không làm gì (TXM:889-890) ⇒ cửa sổ không vẽ ván, chờ `2005`. Không có `md5`, `rs`, xúc xắc, `wm`.
- **Không bao giờ gửi gS 3 thiếu `d1`..`d3`:** client khi đó lấy phần tử cuối của `htr` (`u = o.pop()`, TXM:889) và hiện nó như kết quả
  ván này (TXM:903-908), tức kết quả ván trước. Bài: `TaiXiuMd5SimmsJsonWireTests`, `TaiXiuNarratorTests.Md5`.

### 3.2 `2005` — phiên mới

`{cmd:2005, sid, md5}` (TXM:766-779 [TỰ ĐỌC]):
- client mở ván (`startNewGame`: TXM:1129-1145), đặt `md5`;
- gọi top theo `top_user_url` (mục 8).

Thời gian cược client lấy từ `tFB` của ảnh chụp gần nhất (TXM:736, 762). Gửi **sau** khi giao dịch mở ván đã COMMIT.

### 3.3 `2006` — kết quả

**Một khung riêng cho mỗi socket** (vì có `wm`). Đọc ở TXM:780-804 [TỰ ĐỌC]; icon sảnh ở TXN5:284-295.

| Ô | Server gửi | Nghĩa |
|---|---|---|
| `d1`..`d3` | luôn | Xúc xắc **hiện** (xúc xắc trả tiền). Cửa sổ lộ ngay, không lắc (`showResult`: TXM:1278-1318); chế độ nặn giữ bát tới khi người chơi mở |
| `rs` | luôn | Chuỗi kết quả (mục 5) |
| `wm` | luôn | Tổng trả về gồm vốn của chính người nhận; 0 với người thua và người chỉ xem. Lúc lộ, client hiện số này (`showDices`) |
| `tJpV` | luôn, 0 | Gán **vô điều kiện** (TXM:784); nhãn hũ chạy tới số này lúc lộ ⇒ thiếu thì thành NaN |
| `iJp` | luôn, `false` | `true` ⇒ hoạt cảnh nổ hũ (TXM:1362-1375) |
| `jpV` | luôn, 0 | Chỉ cất (TXM:784) |
| `tUB`, `tUS` | luôn | Số người Tài / Xỉu; chỉ dùng khi có **cả hai** (TXM:795-803) |
| `gBB` | **không** | Khác 0 ⇒ ghi đè nhãn tổng **cả hai** cửa bằng cùng một số (TXM:793-794): dấu vết cân cửa, MD5 không có |
| `ended` | chỉ ván **huỷ**, `false` | Có `errMsg` thì popup thay cho soi cầu (TXM:784). Ta **không gửi** `errMsg` (xem "Ván huỷ") |

Nhận `2006` ở chế độ nặn, client khoá nhãn số dư (`isCanGetREFRESH_MONEY = false`, TXM:784) tới lúc lộ.

`wm` là số tiền quyết toán **sẽ** trả, tính bằng đúng `Md5Settlement.ReturnOf` trên vị thế của ván đã đóng. Tiền thật đi khi quyết toán
COMMIT; số dư báo bằng `317` sau đó (mục 7). Tiền lệ: `1004` của TX 100 đời B báo `GX` lúc đóng, trước khi quyết toán.

Điều kiện (lead 14/12):
- quyết toán là hàm tất định của ván đã đóng; lỗi thì gửi lại **cùng khoá** tới khi COMMIT — không bao giờ khoá mới, không huỷ ván đã báo
  thắng;
- `317` và số dư chỉ gửi sau COMMIT quyết toán;
- test: quyết toán lỗi một lần ⇒ lần sau trả đúng số `wm` đã gửi, đúng một lần.

**Ván huỷ** (hoàn cược; lead duyệt 14/12, câu Q2 của M3). Gửi sau khi hoàn tiền đã COMMIT:
- **Mọi socket** nhận `{cmd:2006, ended:false, wm:0, tJpV:0, iJp:false, jpV:0}`: không `d1`..`d3`, không `rs`, không `errMsg`. Client dừng
  ván (gameState 3) và chờ `2005`.
- **Người đã cược** nhận thêm khung lỗi `c:2001` (mục 3.9) với câu `TaiXiuMessages.Voided(sid)`. Cùng một popup với nhánh `errMsg`:
  `c:2001` ⇒ MGN:947-949 ⇒ `PopupMessageType.TaiXiuMD5` ⇒ TXM:286 `popupMessageUtil.showMessage(t, popupMessageUtilStartPos)`.
- Vì sao tách: **mọi** `2006` đặt `gameState = 3`, có `errMsg` hay không (biểu thức phẩy ở TXM:784). Khung giữ lại qua ảnh chụp (như câu báo
  hoàn) sẽ tới SAU ảnh chụp ván kế (gS 2) và dừng ván client đang cược. Vì vậy:
  - `2006` huỷ đi như mọi lời kể: ảnh chụp đến sau nó thì bỏ nó;
  - câu báo hoàn là khung lỗi, giữ qua ảnh chụp và còn nợ người cược 10 phút (như TX 100): popup không dừng gì.
  - Bài: zone tụt lại nhận ảnh chụp ván kế thì không bao giờ nhận `2006` huỷ sau đó (`TaiXiuNarratorTests.Md5`; đột biến gửi `2006` theo
    đường giữ lại ⇒ đỏ).
- Popup chi tiết phiên của ván đó hiện "Phiên lỗi - Hoàn tiền" (mục 3.7).

### 3.4 `2002` — xác nhận cược

`{cmd:2002, bs:[{eid, b}]}`, gửi **sau** COMMIT (TXM:805-811, `updateMyPlayerBetting` TXM:1464-1486 [TỰ ĐỌC]):
- `b` = tổng cược **của chính người chơi** ở cửa `eid` trong ván này (client đặt nhãn bằng `b`, không cộng dồn); một lệnh tất tay bị
  cắt về trần thì `b` là tổng THẬT đã nhận, nên nhãn hiện đúng số đã cắt (`updateMyPlayerBetting`, TXM:1464-1486);
- có ít nhất một `b > 0` ⇒ "Đặt cược thành công!";
- client xoá số đang nhập và nhả cờ chờ trả lời.

Bị từ chối ⇒ khung lỗi (mục 3.9), không gửi `2002`.

### 3.5 `2007` — tổng cược

`{cmd:2007, bs:[{eid, v, bc}]}` (TXM:812-820 → `updateBetInfo` [TỰ ĐỌC]): `v` tổng tiền, `bc` số người mỗi cửa. Nhịp như `1008`
của TX 100.

Client bỏ khung khi đồng hồ cược ≥ `timeForBetting` hoặc = 0 (TXM:816). Vì vậy không gửi `2007` ngoài pha cược.

### 3.6 `2008` — chat

`{cmd:2008, c:0, fu, mgs, uid?}` phát cho mọi socket đang theo dõi (TXM:821-845 [TỰ ĐỌC]):
- `c ≠ 0` ⇒ dòng hệ thống;
- `tst` không rỗng ⇒ lọc trùng theo `tst`. Ta **không gửi** `tst`.
- Phòng chat riêng của 2100 (`TaiXiuChatStore` theo gid, M0).

### 3.7 `2009` — chi tiết phiên

Đọc ở TXM:846-861 và `TKP5.showPopUp` TKP5:127-243 [TỰ ĐỌC].

| Ô | Nghĩa |
|---|---|
| `sid` | Phiên. `sid ≥` phiên client đang hiện ⇒ client báo "Phiên chưa kết thúc", không mở popup (TXM:847-850) |
| `ended` | `false` ⇒ hiện "Phiên lỗi - Hoàn tiền" thay cho xúc xắc (TKP5:128) |
| `d1`..`d3` | Xúc xắc hiện |
| `st` | Giờ bắt đầu phiên, ms (TKP5:145-146) |
| `md5` | Băm đã công bố; rỗng ⇒ nút copy tắt (TKP5:223-232) |
| `rs` | Chuỗi kết quả; rỗng ⇒ nút copy tắt (TKP5:233-242) |
| `bs` | `[{dn, bs:[{eid, b, crt}]}]`: mỗi người một phần tử, mỗi cược một dòng; `crt` ms. Client tách theo `eid` và sắp theo `crt` hoặc `b` (TKP5:151-182) |

Server chỉ trả chi tiết cho phiên **đã đóng**:
- ván đã quyết toán: đủ ô;
- ván huỷ: `ended:false`, không `rs`, không xúc xắc;
- ván còn sống hay số phiên chưa có: `{sid: max(hỏi, đang chạy), ended:false, bs:[]}`. Client tự chặn, nhưng server không dựa vào đó.

Ta (M3b):
- `TaiXiuMd5RoundStore.ReadSessionAsync` chỉ đọc ván ở trạng thái **đã quyết toán** hoặc **đã huỷ**, bằng điều kiện trong câu SQL. Xúc
  xắc lấy từ ván (xúc xắc đã hiện), không từ cam kết; `rs` dựng từ xúc xắc hiện và `key`. Ván đang mở hay đã đóng chưa quyết toán ⇒
  không đọc được gì ⇒ khung "chưa kết thúc".
- `bs` lấy 20.000 cược mới nhất của ván, xếp lại theo thứ tự đặt; gom theo người theo thứ tự cược đầu của mỗi người. `dn` là tên hiện
  tại, nối lúc đọc.
- `aid` khác 1, `sid` không đọc được, hay đọc lỗi ⇒ cũng khung "chưa kết thúc" (không có khung lỗi cho `2009`).
- Chốt không lộ: bài PG `A_session_is_read_once_it_ended…` và bước `2009` của bài socket đầu–cuối; đột biến "đọc mọi trạng thái, xúc xắc
  từ cam kết" làm cả hai đỏ.

### 3.8 `2010` — lịch sử nổ hũ

Khung hũ đã ẩn sẵn ở cả hai client [TỰ ĐỌC prefab + grep; ĐÃ CHẠY client Hitclub ở M3d]:
- nút `Main/borderTabble/nodeSkeleton/NodeJackpot` có `_active: false` trong `MiniG/TaiXiuMD5.prefab` và `MiniG/TaiXiuMD5_portrait.prefab`
  của Go88 lẫn Hitclub (bản ngang hai client trùng byte);
- con của nó là nhãn hũ `lbJp` (`lbJackpot` của TXM), hoạt cảnh `gold` (`goldSpine`) và nút `Jackpot`, nút duy nhất gọi
  `showPopupLichSuHu` (gửi `2010`);
- không script nào nhắc `NodeJackpot` (grep dưới `assets/scripts`); TXM chỉ bật / tắt con `goldSpine` (TXM:691, 1167, 1372), vẫn ẩn vì
  cha tắt.

Vì vậy client không bao giờ gửi `2010`, và nhãn hũ không hiện. Server vẫn trả `{cmd:2010, jpL:[]}` nếu nhận được.

Chạy thật (M3d, `genb-txmd5-flow.mjs`, Hitclub `d92db989`, Chromium dáng Pixel 7): mở cửa sổ MD5 ngang, rồi xoay dọc như sportsbook của
client làm (SbFootballBettingController:111-112: `cc.view.setOrientation(ORIENTATION_PORTRAIT)`, rồi `CHANGE_ORIENTATION_MINI_GAME_NODE`
= 0 — chỉ chỗ đó xoay mini game) và mở lại. Cả hai cửa sổ: `NodeJackpot` có `active` false, `activeInHierarchy` false; ảnh chụp không có
khung hũ. Bản ngang của Go88 trùng byte với Hitclub (trên) ⇒ không chạy giao diện Go88.

**Không** gửi `pBig`, `pSl`: có thì client tính `100·pBig/(pBig+pSl)`, và cả hai bằng 0 ⇒ "NaN%" (LSH5:35-41 [TỰ ĐỌC]). Client luôn
mở popup khi nhận khung này (TXM:864-882).

### 3.9 Khung lỗi

`[5,{cmd:1, c:2001, mgs:"…"}]`:
- `c == toWireCmd(UNSUBSCRIBLE)` (2001) ⇒ client phát `PopupMessageType.TaiXiuMD5` (MGN:947-949 [TỰ ĐỌC]); cửa sổ MD5 hiện `mgs`
  (`onReceveiMessageUtil`: TXM:268, 286);
- chuỗi "Lỗi khi thực hiện số dư" bị client đổi thành "Bạn không đủ số dư" (MGN:947);
- `mgs` rỗng ⇒ không hiện gì.

- Chỉ hiện khi panel mini đang bật: socket mini đi qua `onReceiveMessageMiniGame`, chặn ở `isActiveMiniGame` (MGN:894-898; bản của socket
  live ở MGN:932-935). Panel tắt thì mọi khung mini bị bỏ, không riêng khung lỗi.
- Client đọc chữ ở ô **`mgs`** (MGN:944), không phải `msg`. Ghim bằng bài khung ở cả MessagePack lẫn JSON (`TaiXiuMd5SimmsJsonWireTests`).

Dùng cho mọi lệnh MD5 bị từ chối (cược, chat…) và câu báo hoàn. Câu chữ theo `TaiXiuMessages` của họ. Ba câu mới, lead duyệt nguyên
văn 14/12 (M3b); câu quỹ bỏ từ V770 (17/12: không quỹ, mục 0), còn hai:

| Từ chối | Câu |
|---|---|
| Vượt trần một lệnh (`AboveBetCap`) | "Mức cược tối đa mỗi lần đặt là 500.000.000." |
| Vượt trần một phiên (`AboveRoundCap`) | "Tổng cược mỗi phiên tối đa là 1.000.000.000." |

- Số trong hai câu trần là **trần của chính ván đó** (chép vào cam kết lúc mở, V581), viết kiểu vi-VN (`#,0`); số trên là mặc định.
- Trần đọc lại lúc từ chối (`TaiXiuMd5Bets.RefusedAsync`). Đọc lỗi ⇒ câu "bận" của họ: người chơi thử lại, không bao giờ thấy một trần
  có thể không phải của ván.
- Mỗi câu một bài khung (`TaiXiuMd5SimmsJsonWireTests`) và một bước trong bài socket đầu–cuối.
- Câu quỹ cũ ("Phiên này đã đạt hạn mức nhận cược…", `FundExhausted` = 8) bỏ cùng V770. Số 8 của `BetRefusal` không dùng lại; bài khung
  đòi không còn lý do từ chối nào mang tên quỹ.

### 3.10 `2011` và `1015` — icon sảnh (M3e, 2026-12-15)

TXN5:184-306 [TỰ ĐỌC]:
- icon sảnh đọc `2011` (`SUBSCRIBLE_TAIXIU_MD5_LOBBY`, MCH:251) như một ảnh chụp, ở gốc khung (TXN5:254-283);
- icon sảnh đọc `1015` (`UPDATE_TO_ZONE` của TX, MCH:55) bọc `{d:{cmd:2007|2005|2006,…}}` (TXN5:187-212, 284-306).

Client **không gửi** lệnh riêng để nhận các khung này (grep `SUBSCRIBLE_TAIXIU_MD5_LOBBY`: chỉ TXN5:185 và MCH). Server dùng lại khuôn
C8 của Tài Xỉu 100 (`HOP-DONG-TAI-XIU.md` §3.9): `10001` của sảnh (`lobbyPlugin`) cho icon MD5 theo ván, bên cạnh icon TX 100.

**Ai được kể, khi nào**
- `10001`: icon MD5 theo ván, mỗi game một khoá theo dõi riêng trong zone (`taixiuKCBPlugin@lobby`; TX 100 giữ `taixiuPlugin@lobby`).
  Lượt đầu: `2011`, rồi `1015 {2007}`.
- `2000` (cửa sổ MD5 mở): chỉ icon MD5 ngừng — cửa sổ kể mọi thứ, icon đọc chung khung của cửa sổ (TXN5:217-240). Icon TX 100 vẫn chạy.
- `2001`: icon MD5 chạy lại bằng một `2011` mới, rồi `1015 {2007}`.
- `10002` hay socket đóng: cả hai icon dừng.
- Công tắc 2100 đóng ⇒ người kể không có ván ⇒ không gửi gì.

**Khung**

| Khung | Ô | Khi nào |
|---|---|---|
| `[5,{cmd:2011, gS, rmT, tFB, tFP, bs}]` | `bs` = `[{eid:1,v},{eid:2,v}]`: tiền mỗi cửa. `d1`..`d3` **chỉ gS 3**, với xúc xắc và `rs` của chính ván (cùng luật ảnh chụp `2000`, mục 3.1) | lượt đầu, sau `2001`, và mỗi lần kể lại cho zone tụt hậu |
| `[5,{cmd:1015, d:{cmd:2005}}]` | — | ván mới: icon xoá tiền, đếm từ `tFB` đã giữ |
| `[5,{cmd:1015, d:{cmd:2007, bs}}]` | `bs` như `2011`; không `bc`, không `gBB` | tổng đổi, theo nhịp `TotalsInterval` |
| `[5,{cmd:1015, d:{cmd:2006, d1, d2, d3}}]` | xúc xắc hiện; không `rs`, không tiền | sau COMMIT đóng, cùng lúc `2006` của cửa sổ (cả đường lộ chậm) |

- Không khung icon nào mang `md5`, `rs` hay `key`. Ván huỷ: icon không được kể gì.
- `2011` mang `bs` mà `1015 {2007}` vẫn theo sau: thừa, lead chấp nhận (Q1 của M3e) — không sửa mã chung.
- Nếu thiếu `bs` (và `gBB`), icon xoá tiền hai cửa (TXN5:263-281), nhãn ô sảnh theo (Hitclub LobbyViewController.ts:1028-1037).

**Dòng 101 của `10000`**
- `{J:0, aid:1, b:0, gid:101, lRs}`; chỉ có khi cổng phục vụ 2100 VÀ công tắc 2100 mở.
- `J` là **hằng 0 trên dây**, không bao giờ đọc từ quỹ hay tài khoản nào (Q2 của M3e). Không client nào vẽ nó:
  `jackpotKeys` rỗng, `indexKey` "2" (JackpotConfigManager.ts:90-93) ⇒ nhãn thứ ba không có (LobbyViewController.ts:1120-1143); bảng hũ
  không có gid 101. Thiếu `J` thì client nhận `undefined`.
- `lRs`: tổng xúc xắc **hiện** của ≤ 10 ván **đã quyết toán** gần nhất, cũ trước. Ít hơn 10 thì gửi bấy nhiêu, không đệm (Q3) — như dòng 100.
- Hitclub vẽ soi cầu từ `lRs` (`soiCauData` của gid 101 trong cấu hình sảnh; LobbySoiCauManager.ts:49-74, tổng > 10 là Tài). Go88 cũng vẽ
  từ 17/12: sảnh Go88 nay là sảnh thật, có `soiCauData` của gid 101 (`../THIET-KE-SANH-DOI-B.md`); trước đó sảnh đóng gói không có.

**Mã**: `TaiXiuMd5SimmsJsonWire` (`LobbySnapshot`, `LobbyNewRound`, `LobbyTotals`, `LobbyClose`), `TaiXiuLobbyWatch.KeyOf`,
`TaiXiuLobbyResults`, `SimmsJsonLobbyJackpotRows`.

**Kiểm**
- Bài khung: `TaiXiuMd5SimmsJsonWireTests`.
- Bài PG: `TaiXiuLobbyResultsTests` (đường soi cầu), `SocketGatewayTests.GenerationBTaiXiuMd5Lobby` (icon đầu–cuối, `J` = 0; trước V770
  bài này đổ đầy quỹ để chứng minh `J` không đọc quỹ).
- e2e: `txmd5-wire` (Go88) và `txmd5-flow` (Hitclub: đồng hồ bóng, nhãn ô, soi cầu).
- Đột biến, mỗi phép một bài đỏ:
  - E1: một khoá chung cho hai game;
  - E2: `2011` lộ xúc xắc ngoài gS 3;
  - E3: `lRs` lấy cả ván mới đóng;
  - E4: bỏ người theo icon MD5;
  - E5: `J` = số dư quỹ.

🔴 **Lỗi client đã thấy (e2e M3e, Hitclub, 2026-12-15).** Khi người chơi đã đăng nhập, client đọc
`t[GAME.THAN_TAI].length` không gác (JackpotsNode.ts:84-85; gọi từ LobbyViewController.ts:1080 Hitclub, :1086 Go88).
- `t` chỉ có khoá của các gid đã có dòng trong một `10000` (MiniGameData.ts `addListJackPot`).
- Server đời B không bao giờ gửi dòng 204: bảng slot đời B chỉ có 199 và 202 (`SocketDialects.SimmsJsonSlots`).
- Hệ quả: mỗi `10000` thứ hai (client chỉ xử một nửa, `isCountUpdateJackpot`) ném `TypeError`. Phần còn lại của hàm (nhãn hũ các ô
  sảnh) bị bỏ ở lần đó.
- Lỗi có sẵn, không riêng MD5: dòng 199 / 202 / 206 / 100 cũng gây ra. Ở e2e Hitclub trước M3e không có `10000` nào (mọi công tắc liên
  quan đóng), nên không thấy.
- Ô MD5 không bị ảnh hưởng: nhãn ô đọc `TaiXiuMD5Data`, soi cầu nhận dữ liệu qua `GetJackpotData`, phát TRƯỚC chỗ ném. e2e đã kiểm cả hai.
- Nguyên văn, hai lần trong lượt e2e (ở 15,5 s và 69,6 s; bản build Hitclub d92db989):
  `TypeError: Cannot read properties of undefined (reading 'length') | at e.onUpdateJackPotMini (…/assets/main/index.5fbe2.js:1:5308693) | at e.onUpdateJackPot (…/assets/main/index.5fbe2.js:1:5836670)`.
- Lead cổng quyết 15/12:
  - Prod đã gặp lỗi này từ trước: hai cổng mở 199 / 206 và hũ sảnh đời B (Pha 3, C6) đã deploy, nên prod đang gửi `10000`.
  - Vá client: làn Client đời B gác `t[GAME.THAN_TAI]` ở JackpotsNode.ts:84-85, cả hai client. Vá nhỏ chờ gói, đi bản build kế.
  - M3e đi TRƯỚC vá: khi 2100 đóng, M3e không đổi gì trên dây prod. e2e không nới để bỏ qua lỗi: lượt Hitclub còn đỏ ở "no uncaught
    error" tới khi có bản build mang vá.

Hitclub hỏi `notifyTaiXiuMd5Url` mỗi 3 s dù đã đăng nhập hay chưa (LobbyViewController.ts:873-899). Server không đặt URL này ⇒ client đi
nhánh lỗi vô hại (`HOP-DONG-DANG-NHAP.md`). Giữ nguyên.

### 3.11 `10` — chữ chạy "Tài Xỉu MD5 <tên> thắng <số>" (Phiếu A F4 phần MD5, 17/12)

Client như Tài Xỉu 100 (`HOP-DONG-TAI-XIU.md` §3.10): cùng thanh trái đầu sảnh, cùng khung `cmd 10` trên socket mini, cùng cách thay
`%c` / `%y`. Client không biết khung của game nào: chữ trong `mgs` nói tên game.

**Khung.** `[5,{"cmd":10,"mgs":"Tài Xỉu MD5 %c thắng %y","params":["md5bigshow048","9.849.000"]}]` (bắt từ bài e2e). Chữ lead duyệt
17/12 (Phiếu A F4, Q4). Nhiều người: các dòng nối bằng `\t`, như TX 100.

**Ai được kể** (lead chốt cách B, 17/12): người thật của ván VÀ khách bàn ảo (mục 13) ở cửa thắng, chung một danh sách xếp hạng.
- Người thật: lãi = trả về − cược, đọc từ quyết toán bằng đúng câu SQL của TX 100 (`TaiXiuRoundWinners`, theo mã game). Quyết toán MD5 ghi
  `refund` 0 và cả tiền trả về vào `payout`. MD5 không có bot cược, không có mẩu đám đông.
- Khách ảo: lãi = ⌊1,98 × tiền cược⌋ − cược, mỗi lệnh cửa thắng tính bằng `Md5Settlement.ReturnOf` — đúng hàm MD5 dùng để trả tiền thật —
  rồi cộng theo khách. Phỉnh nào cũng là bội của 1.000 nên ×1,98 không có phần lẻ: tính theo lệnh hay theo tổng cửa ra cùng số.
- Khách cửa thua không bao giờ có dòng: khách chỉ cược một cửa (mục 13), và chỉ lệnh cửa thắng được tính.
- Khách lấy từ kế hoạch ván (`TaiXiuMd5VirtualPlan`, gieo theo sid và id khách). Không đọc DB thêm, không ghi dòng nào. Host nào vẽ cùng sid
  cũng ra cùng tên, cùng lãi. Bàn tắt, hoặc host chưa biết ai đứng ở bàn (mục 13 "Khi nào vẽ") ⇒ không có khách.
- Ngưỡng và giới hạn như TX 100: lãi ≥ 5.000.000; một khung tối đa 5 tên; lãi lớn trước, bằng nhau thì theo tên; tên không phải toàn chữ
  cái, chữ số, dấu cách thì bỏ. Tên hiển thị là duy nhất (`uq_player_display_name`, V003) và khách là người chơi loại 3 ⇒ một người thật
  và một khách không bao giờ trùng dòng.
- Đọc người thật lỗi ⇒ không kể gì, cả phần khách.

**Lúc nào, ai nhận**: như TX 100 — một lần mỗi sid trên mỗi host, khi người kể thấy ván chuyển sang Settled; quá 30 s thì bỏ; mọi zone
đã gửi `10001`.

**Tải.** Không hơn TX 100: một khung mỗi ván, ≤ 5 tên. Đo 20.000 ván mỗi cỡ bàn, chỉ khách (bài đo tạm, không commit):

| Khách trên bàn | Tên mỗi ván (trung bình) | Ván có khung | Ván đủ 5 tên |
|---|---|---|---|
| 42 | 0,39 | 32,2 % | 0,01 % |
| 75 | 0,69 | 49,7 % | 0,08 % |
| 100 | 0,91 | 60,0 % | 0,24 % |
| 150 | 1,38 | 75,0 % | 1,22 % |
| 560 | 4,21 | 99,4 % | 59,64 % |
| 1.000 | 4,93 | 100,0 % | 95,44 % |
| 2.000 | 5,00 | 100,0 % | 99,99 % |

V771: 150 khách lúc đông, 28–100 % theo giờ ⇒ 42–150 khách. **V773** (Phiếu B M4, 18/12): 2.000 khách lúc đông ⇒ 560–2.000 khách: gần
như mọi ván có một khung, phần lớn đủ 5 tên, cả lúc vắng. Ba dòng cuối đo ngày 18/12 bằng bài đo tạm như trên (khách `guest1`…, sid 1–20.000,
cửa thắng xen kẽ; dòng 150 đo lại ra 1,40 / 75,5 % / 1,30 %). Tải vẫn như cũ: một khung mỗi ván, ≤ 5 tên.

**Nguồn 1,98.** Một chỗ: `Md5Settlement.ReturnOf` (`Games.TaiXiu/Md5/Md5Settlement.cs`), cũng là hàm `Md5BetAdmission` dùng. Bộ đối soát
(`LedgerReconciler.HouseFund.cs`, `Md5WinReturnBasisPoints = 19_800`) giữ một bản sao **có chủ ý**, làm nhân chứng độc lập — không phải
hai nguồn lệch nhau.

[SUY] Không xác minh được server gốc có kể khách ảo ở chữ chạy hay không: client chỉ hiện chữ server gửi, và ta không có gói bắt từ MD5
thật.

**Mã**: `TaiXiuMd5SimmsJsonWire.BigWinLine`, `ITaiXiuShownGuests.WinnersOf`, `TaiXiuMd5VirtualTable.WinnersOf`,
`TaiXiuMd5DrawnRound.WinnersOf`, `TaiXiuNarrator.TellBigWinsAsync`.

**Kiểm**
- `TaiXiuMd5GuestWinnersTests`:
  - sid 77.001, 80 khách, xúc xắc 6-6-5 ⇒ đúng tên và lãi của từng khách thắng; khung chọn `guest49` 29.400.000, `guest31` 9.800.000;
  - 200 ván × hai kết quả: không khách cửa thua nào ra, mọi khách cửa thắng đều có;
  - hai bàn vẽ cùng sid ⇒ cùng danh sách; bàn tắt hoặc ván chưa có xúc xắc ⇒ rỗng.
- `TaiXiuNarratorTests` (BigWins): khách và người chung một khung; ván chỉ khách đủ ngưỡng; đọc người lỗi ⇒ không kể khách.
- `TaiXiuRoundWinnersTests` (PG): ván MD5 đọc người theo tiền quyết toán đã trả.
- `TaiXiuBigWinsTests`: chữ của hai game.
- e2e dây JSON (PG): `SocketGatewayTests.A_generation_b_lobby_zone_is_told_a_settled_md5_round_s_big_winners_its_person_and_its_guests_in_md5_s_line`
  — bàn 150 khách; ván 1 người thật thắng 5.880.000; chơi tiếp tới khi một khách được kể (tối đa 6 ván); khung mỗi ván so với danh sách
  tính từ kế hoạch ván.

## 4. Nhịp ván

Mặc định 50 s cược + 15 s trả (C5).

| Mốc | Server | Client |
|---|---|---|
| Mở | COMMIT ván + dòng cam kết ⇒ `2005 {sid, md5}` | `startNewGame`: lắc 2 s + 0,15 s rồi mới đếm (TXM:1220-1223); đồng hồ = `tFB − 2,5 s` |
| Cược | nhận `2002` tới hết giờ server; `2007` theo nhịp | Đồng hồ client hết ≈ 0,35 s trước giờ đóng của server [SUY từ hai dòng trên] |
| Đóng | COMMIT đóng (xúc xắc hiện chốt) ⇒ `2006` từng socket | Lộ xúc xắc ngay; nặn thì chờ người mở |
| Quyết toán | sau `SettleDelay` như TX 100; COMMIT ⇒ `317` | Nhãn số dư vẽ lại khi lộ (nặn) hoặc khi `317` tới |
| Huỷ | COMMIT hoàn ⇒ `2006` `ended:false` mọi socket; khung lỗi `c:2001` cho người cược (mục 3.3) | Dừng ván, popup cho người cược; chờ `2005` |
| Hết pha trả | mở ván kế | `prepareForNewGame(tFP)` (TXM:1454-1456) |

Nối lại giữa chừng: ảnh chụp gS 2 hay gS 3 như mục 3.1. Ở gS 3, cửa sổ hiện kết quả ngay (TXM:900-910).

## 5. Chuỗi MD5

- Chuỗi kết quả `rs` = `#<sid>{<d1>-<d2>-<d3>}<key>`, ví dụ `#1201{3-4-5}aZ09…`; `key` 32 ký tự `0-9A-Za-z`, sinh bằng RNG mật mã lúc mở.
  - Client tách `rs` bằng `^(.+?){(\d+-\d+-\d+)}(.+)$` (TXM:1048-1075; TKP5:245) để rút gọn khi hiện.
  - Client **không tự băm**: người chơi copy `rs` ra ngoài để kiểm.
- `md5` = MD5(`rs`) của xúc xắc **rút**, 32 hex chữ thường. Công bố ở `2005` và ở ảnh chụp gS 2. Client hiện tối đa 35 ký tự
  (TXM:1024-1046).
- Dòng cam kết trong DB (`game.taixiu_md5_round`, V581) giữ xúc xắc rút, `key`, `md5`.
  - `CHECK md5 = md5('#'||sid||'{'||die1||'-'||die2||'-'||die3||'}'||key)`: cam kết luôn khớp chính nó.
  - Vai runtime không UPDATE được `sid`, `die1`..`die3`, `key`, `md5`, hai trần (quyền cột V581, plan M1 k.12). Nó chỉ UPDATE được sổ
    (`return_tai`, `return_xiu`, `reserve`), và chỉ ở một chỗ: lô cược (`TaiXiuMd5RoundStore.PostBetBatchAsync`).
  - V603 (M5) chặn bằng trigger, với MỌI vai kể cả chủ DB:
    - sổ chỉ được UPDATE khi ván đang mở (status 1). Ván đóng, đã quyết toán, đã huỷ, đang huỷ ⇒ `GAM03` (dùng lại hàm
      `game.assert_written_while_round_open()` của V009, đọc ván `FOR SHARE` ⇒ lệnh đóng chờ một UPDATE sổ đang dở);
    - `round_id`, `game_id`, `sid`, xúc xắc, `key`, `md5`, hai trần không bao giờ đổi ⇒ `GAM04` (trigger BEFORE ROW, chỉ so OLD/NEW).
  - Hệ quả: sổ của một ván đã kết thúc là sổ lô cược cuối để lại. Bài phanh quyết toán vẫn làm hỏng sổ được, vì nó đi vòng trigger
    (`session_replication_role = replica`, chỉ superuser).
- Ván không bị lái: `rs` của `2006` / `2009` băm ra đúng `md5` đã công bố.
- Ván bị lái (set kết quả, auto thua): `rs` mang xúc xắc **hiện** ⇒ không khớp. Chủ chấp nhận (mục 0).

## 6. Không lộ

- Trước `2006`, không khung nào mang `d1`..`d3`, `rs` hay `key` của ván đang mở: ảnh chụp gS 2, `2005`, `2007`, `2002`, `2009`,
  `10000`, REST.
- Mọi đường đọc (lịch sử, chi tiết phiên, sảnh, admin, REST, bot, người kể) chỉ lấy xúc xắc / `key` của ván **đã đóng**; ván sống chỉ lấy
  `md5`. Mỗi đường một test, kèm đột biến "đọc ván sống ⇒ đỏ" (plan M1 j).
- Cổng cược không đọc xúc xắc rút (phơi nhiễm đối xứng: plan M1 e).
- Log không ghi `key`.
- Soi cầu sảnh (`lRs` của dòng 101 trong `10000`, mục 3.10): chỉ ván **đã quyết toán**, như dòng 100 (`HOP-DONG-TAI-XIU.md` mục 1).
  - Cửa sổ MD5 phát `FetchResultGameSoiCau` mở ở `2005` / ảnh chụp gS 2 và đóng ở `2006` (TXM:728-731, 771-774, 784).

## 7. Số dư

Như TX 100 (`HOP-DONG-TAI-XIU.md` mục 5): `[5,{cmd:317,As:{vip,gold,chip,safe}}]` trên socket card, sau mỗi cược nhận (COMMIT lô) và
sau quyết toán / hoàn (COMMIT).

Chế độ nặn: `2006` khoá vẽ số dư tới lúc lộ (TXM:784) ⇒ `317` của quyết toán không lộ kết quả cho người đang nặn.

## 8. REST và cấu hình

| Thứ | Client | Ta |
|---|---|---|
| Lịch sử cược (nút LSC) | `SlotLSCView.showData("vgmn_101")` (TXM:525-537) | REST lịch sử cược đời B của làn Phương ngữ (C7a) rẽ theo gid. **M3c**: nhánh `vgmn_101` đọc ván 2100 của người giữ phiên (`TaiXiuBetHistoryStore.ReadPageAsync(2100, withRefunded: true, …)`): ván đã quyết toán, kèm xúc xắc và `game_your_bet` = `""` (ô vẽ chữ đè lên xúc xắc, `contentLscMD5`; lead cổng chốt hướng A 17/12, chi tiết `HOP-DONG-TAI-XIU.md` §6); ván huỷ-hoàn cả ván là một dòng riêng, giữ chữ `Tổng đặt … - Hoàn trả … - Nhận 0`: hoàn = tiền cược, nhận 0, lãi 0, `result` rỗng (ô MD5 ẩn xúc xắc khi không có, T106/LSCTXItemMD5.ts:35-59). Ván còn sống (đang nhận cược, đã đóng chờ trả) không hiện. `vgmn_100` giữ nguyên: chỉ ván 100 đã quyết toán |
| Xếp hạng (nút Rank) | `showPopupXepHangGame(101)` (TXM:454-459) ⇒ `rankingConfig.urlRanking` theo gid | Hai tuyến xếp hạng đời B của làn Phương ngữ (C7c: `RankingWinsAsync`, `RankingJackpotsAsync`, rẽ theo gid; gid chưa phục vụ ⇒ rỗng). Popup gọi bằng `GameReplace.TaiXiuMD5Variant.gameID` = `vgmn_101` (PXH:180-181). **M3c**: `top/vgmn_101/{daily,weekly}/win` = lãi ròng các ván 2100 (một `TaiXiuRankingStore` gid 2100, đăng ký keyed theo 2100; cộng bằng `TaiXiuWinnersAsync`); `top-jp/vgmn_101/…` rỗng (không hũ; popup ẩn bảng trái của MD5, PXH:428-444). **Phiếu B M4 (V773, 18/12)**: `top/vgmn_101/…/win` trộn lãi ròng > 0 của người thật (`TaiXiuNetsAsync`, câu SQL như trên) với người đua của top ảo (`TaiXiuMd5VirtualTop` qua `TaiXiuMd5RankingRacers`, mục 13 "Top ảo"), lãi lớn trước, bằng nhau theo id, cắt 20 dòng. Người thật dùng số thật từ DB; người đua là tên đám đông. Cache: tên đám đông và cài đặt bot đọc lại khi có người hỏi xếp hạng và lần đọc trước đã quá 60 s (không đọc nền: cổng không ai mở xếp hạng thì không đọc gì; một lần đọc một lúc); đọc lỗi ⇒ chỉ người thật (không bao giờ bảng rỗng vì lỗi đọc người đua), lần hỏi sau 10 s đọc lại. Lỗi đọc lãi người thật vẫn như trước M4. `vgmn_100` không đổi |
| Top (màu chat) | `GPM.getTopTXMd5` gọi `top_user_url?type=turnover&from=0&size=20&gid=vgmn_101` mỗi `2005` (GPM:859-891) | `top_user_url` không phục vụ (lối webcc tắt) ⇒ client không gọi. Không làm |
| FAQ luật / hướng dẫn kiểm | `showPopupFAQRemote("taiXiuMD5")`, `("taiXiuMD5GuideCheck")` (TXM:539-556, 1794-1809) | Ảnh luật của ta (M6): bốn PNG ở `/faq/<ảnh>-<sha8>.png` (api, chỉ dây đời B). `popupFAQRemoteConfig` vẫn `{}` ⇒ nút hiện toast "Không thể kết nối đến máy chủ. Xin Thử lại!", vì hai bản client đang chạy không vẽ được ảnh FAQ từ xa nào (vá FAQ-1, mục 11 mục 3). Dòng config (M6.2 phần 2) chỉ gửi sau khi chủ phát hành bản có FAQ-1 |
| `gameReplaceConfig.taiXiuMd5` | GRV:1-60 | Không gửi: mặc định của client đúng |

Cấu hình của host (M3b, `TaiXiuMd5Options`). Khoá riêng của MD5; khoá `TaiXiu:*` của TX 100 không áp vào 2100.

| Khoá | Mặc định | Nghĩa |
|---|---|---|
| `TaiXiu:Md5:BettingSeconds` | 50 | Giây nhận cược |
| `TaiXiu:Md5:PayingSeconds` | 15 | Giây trả thưởng |
| `TaiXiu:Md5:MinimumStake` | 1.000 | Cược tối thiểu |
| `TaiXiu:Md5:BetCap` | 500.000.000 | Trần một lệnh |
| `TaiXiu:Md5:RoundCap` | 1.000.000.000 | Trần một người một phiên |

- Không có phế (luật MD5: không cân cửa, không phế).
- Host không khởi động khi trần lệnh lớn hơn trần phiên, hay mức tối thiểu lớn hơn trần lệnh: ván như thế không nhận được cược nào.
- Trần đổi chỉ áp cho ván mở sau đó: ván đang chạy giữ trần chép vào cam kết.

## 9. So với Tài Xỉu 100 đời B

| Hạng mục | TX 100 (`taixiuPlugin`) | MD5 (`taixiuKCBPlugin`) |
|---|---|---|
| Lệnh | 1000–1016 | 2000–2011 |
| Cân cửa | có (`gR`, `gBB`) | không; không gửi `gBB` |
| Hũ | có (công tắc) | không: `tJpV` 0, `iJp` false, `jpL` [] |
| Tiền lúc đóng | `1004` riêng, rồi `1003` | gộp vào `2006` (`wm`), một khung mỗi socket |
| Lắc khi đóng | ~4 s sau `1003` | không: lộ ngay ở `2006` |
| Băm | không | `md5` lúc mở, `rs` lúc đóng |
| Chi tiết phiên | `1007`, ô kiểu TX | `2009`: `bs` gom theo người, có `md5`, `rs`, `st` |
| Lịch sử trong ảnh chụp | `htr` | `htr` (không dùng `hst`) |
| Đám đông | bể đám đông cược tiền thật (P7c) | bàn ảo: khách hiển thị, không tiền, không dòng cược (mục 13) |

## 10. Hitclub khác gì

Không khác ở dây MD5. `diff` ngày 2026-12-14:
- TXM, TXR, TKP5, LSH5: chỉ khác `import` (`T639/T641/T642` → `T640/T642/T643`); số dòng trùng.
- GRV: chỉ khác một `import`.
- TXN5: 6 dòng, ngoài dây.
- MGN: bảng toạ độ icon theo màn. Lệch số dòng −5 ở chỗ chuyển lỗi: Go88 MGN:947-949 = Hitclub MGN:942-944.
- MCH (Hitclub `T643/`): enum `TAIXIU_MD5` cùng dòng 57-68, `TAIXIU_MD5 = 101` cùng dòng 101, `"vgmn_101"` dòng 147.
  - `SUBSCRIBLE_TAIXIU_MD5_LOBBY = 2011`: Go88 dòng 251, Hitclub dòng 249.
- REST (M3c, mục 8), đọc cả hai ngày 2026-12-14: `showData(GameReplace.TaiXiuMD5Variant.gameID)` cùng TXM:535; ô lịch sử `LSCTXItemMD5`
  ẩn xúc xắc khi `result` rỗng ở cùng dòng 35-59; popup xếp hạng gọi bằng `TaiXiuMD5Variant.gameID` ở Go88 PXH:181 = Hitclub PXH:183, ẩn
  bảng trái của MD5 ở Go88 PXH:442 = Hitclub PXH:444.

## 11. Câu hỏi mở

1. **Giấu khung hũ** (C7b): khung hũ đã ẩn sẵn trong prefab (mục 3.8) ⇒ **không vá client** (lead đồng ý 14/12).
   - Server vẫn gửi `tJpV` 0, `iJp` false.
   - ĐÃ KIỂM ở M3d bằng chính bản build Hitclub (thay cho Preview của editor): cửa sổ MD5 ngang và dọc, khung hũ tắt; ảnh chụp là hiện vật
     của lượt e2e (mục 3.8).
2. **Câu chữ mới** "quỹ hết hạn mức", "vượt trần": ĐÃ CHỐT — lead duyệt nguyên văn 14/12 (mục 3.9). Câu quỹ bỏ từ V770 (17/12).
3. **Ảnh luật MD5** cho `popupFAQRemoteConfig` = bước **M6**. ĐÃ LÀM M6.1 + M6.2 phần 1 (gộp 15/12). Phần 2 đã viết sẵn, để TẮT
   (phiếu A F5, 17/12, dưới). M6.3 và việc bật chờ chủ phát hành bản client có vá FAQ-1.
   - Ai quyết: chủ giao 14/12 ("trong ảnh luật nó không có thì theo ý của bạn", mục 0) ⇒ lead cổng duyệt plan, Q1–Q5 và ảnh (15/12).
   - Nội dung: `tools/faq-images/txmd5.json`. Mỗi câu có nguồn `repo:` / `client:` theo `file:dòng`.
     - Số ghim bằng `TaiXiuMd5RulesImageTests`: Tài 11–18 / Xỉu 3–10 (216 bộ xúc xắc), 1,98 lần gồm vốn (`WinReturnBasisPoints`,
       `ReturnOf`), tối thiểu 1.000, trần 500.000.000 một lệnh và 1.000.000.000 một phiên (`TaiXiuMd5Options`), khoá 32 ký tự, md5 32 ký tự.
     - Ví dụ dựng riêng, không lấy phiên thật: phiên 123456, xúc xắc 3-4-5, khoá ngẫu nhiên ghim trong manifest; test đòi
       md5 = `Md5Of(ResultString)`.
     - Câu theo Q2: "Không khớp: kết quả phiên đó đã đổi sau khi công bố" (lời chủ ở mục 12). Q5 giữ cả hai dòng "hạn mức nhận cược theo
       quỹ" và "phiên lỗi hoàn toàn bộ tiền cược". Dòng "hạn mức nhận cược theo quỹ" đã bỏ 17/12: chủ bỏ quỹ nhà cái của MD5 (phiếu B),
       lead giao phiếu A F5 sửa và vẽ lại hai ảnh luật (ảnh kiểm tra không đổi byte nào). Q4 giữ tiêu đề "HƯỚNG DẪN" của prefab, nhãn mục kiểu `luatCHoiTaiXiu.png`.
   - Vẽ: `tools/faq-images/render.mjs` (Chrome của máy qua Playwright của e2e).
     - Font Source Sans 3 (SIL OFL 1.1) commit cùng `OFL.txt`; kiểu chữ, màu, tiêu đề như ảnh thật của Tài Xỉu (chủ 26/12; trước là Be Vietnam Pro, Q3).
     - Mỗi ảnh vẽ hai lần, phải trùng byte. Bộ vẽ dừng nếu chữ tràn vùng, chữ nằm dưới vùng bấm hay dưới phần popup hiện, hoặc có chữ không
       từ font kèm.
     - Khoá `txmd5.lock.json` ghi sha256 từng nguồn và từng ảnh; test so khoá với tệp.

   | Khoá | Prefab | Ảnh | Đặt trong popup (đo) |
   |---|---|---|---|
   | `taiXiuMD5` | `PopupFAQ/PopupFAQRemoteTXMD5` | `txmd5-rules-landscape` 1130×530 | lấp đúng khung xem; `btnGuideMd5` ở x 193–957, y 306–411 của ảnh, đúng chỗ vẽ nút "HƯỚNG DẪN KIỂM TRA KẾT QUẢ" |
   | `taiXiuMD5` dọc | `PopupFAQ/PopupFAQRemoteTXMD5_portrait` | `txmd5-rules-portrait` 588×1584 (hiện 1161) | đỉnh ảnh ở đỉnh khung xem; `btnGuideMd5` ở y 173–278 của ảnh |
   | `taiXiuMD5GuideCheck` | `PopupFAQ/PopupFAQRemote` | `txmd5-check-landscape` 1200×520 | căn giữa khung 1230×530, hiện trọn |
   | `taiXiuMD5GuideCheck` dọc | `PopupFAQ/PopupFAQRemote_portrait` | `txmd5-check-portrait` 588×1120 | căn giữa khung 614×1161, hiện trọn |

   - **Đo (Q1)** trên bản phục vụ Hitclub a4589828e, config + ảnh tiêm qua trang, FAQ-1 giả bằng shim:
     - ngang ở 915×412 và 1280×720; dọc ở 412×915, 375×667, 360×800, 430×932;
     - vùng bấm rơi đúng một chỗ ở mọi cỡ. Ảnh dọc cao đúng bằng content của prefab (1584), nên Widget TOP không dời gì ⇒ màn dọc cũng
       dùng prefab riêng của MD5 (A), không cần popup mặc định (B);
     - bấm vùng nút mở `taiXiuMD5GuideCheck`. Nút FAQ MD5 cũng mở nó (ngang `Main/borderTabble/ButtonFaqMD5`, dọc
       `Main/borderTabble/New Node/ButtonFaqMD5`).
     - Ảnh kiểm tra được phóng chữ SAU lượt đo (1200×460 → 1200×520, 588×1040 → 588×1120). Ảnh thật trong client của bản cuối để M6.3.
   - 🔴 **Vá FAQ-1 (client, làn Client đời B, hàng CHỜ GÓI của hai cổng).** Hai bản đang chạy (Go88 41bdc9a86, Hitclub a4589828e; Cocos
     2.4.15) không vẽ được ảnh FAQ từ xa nào, không riêng MD5.
     - `PopupFAQRemote.fetchImg` (T616, Go88 :153, Hitclub :162) đọc `n.getContent(a)` trên kết quả `cc.loader.load`. Engine trả
       Texture2D trần (một URL) hoặc `{isCompleted, _map}` (nhiều URL), không dạng nào có `getContent` ⇒ TypeError, khung rỗng (8/8 lần
       mở trên bản phục vụ Hitclub).
     - Vá: `s = cc.assetManager.assets.get("string" == typeof a ? a : a.url)`. Engine cất texture theo URL (`deprecated.js:166`) và đổi
       mỗi chuỗi thành `{url, __isNative__}` ngay trong mảng được truyền (`:122`), nên `a` lúc đó là đối tượng.
     - Không có đường chỉ-server: gửi config trước khi vá thì khung rỗng kèm lỗi, tệ hơn toast hôm nay.
   - **Phục vụ** (M6.2 phần 1): `GET /faq/<ảnh>-<sha8>.png` (`SimmsJsonRest.FaqPath`), `sha8` = 8 ký tự hex đầu của sha256 chính ảnh;
     `Cache-Control: public, max-age=31536000, immutable`. Tên khác ⇒ 404, phương thức khác ⇒ 405, Sunwin ⇒ 404. Cửa cổng: `/faq/*` trong
     `@genbRest`.
   - **M6.2 phần 2 — ĐÃ VIẾT SẴN, để TẮT** (phiếu A F5, 17/12; lead: "viết sẵn cấu hình nhưng để TẮT tới khi gói X phát hành"):
     `SimmsJsonFaq.ProfileEntry` (`Platform.Api/Dialects/SimmsJson/SimmsJsonRest.Faq.cs`). Bật = đổi `ReleaseLoadsRemoteImages` thành
     `true`; cách làm từng bước: `docs/NHAT-KY.md` 17/12, mục F5.
     - Khi bật: `{url: "<origin>/faq/", taixiuBalance, taiXiuMD5, taiXiuMD5GuideCheck}`; mỗi khoá đủ 12 ô theo thứ tự lớp của client
       (T616/PopupFAQRemote.ts:14-25), giá trị như lượt đo 15/12 (không trang, không cuộn, giữ tiêu đề prefab, `openLinksAction*` null).
       `URLs` / `URLsPortrait` là tên phục vụ có băm. `path` / `pathPortrait` như bảng trên; `taixiuBalance` (Tài Xỉu 100,
       `HOP-DONG-TAI-XIU.md` §6) dùng hai popup mặc định. Client dùng nguyên đối tượng, không trộn mặc định: thiếu `URLsPortrait` ⇒
       TypeError ở màn dọc.
     - Kiểm (`GenerationBFaqTests`): đúng bốn khoá, 12 ô từng khoá đúng byte, mỗi URL được api phục vụ (200) và vẽ cho đúng khoá đó (ô
       `key` của manifest), sáu ảnh mỗi ảnh được trỏ đúng một lần. Khi tắt, `GenerationBRestTests` và `GenBBoardsTests` ghim `{}`.
     - Bảng chỗ client đọc `popupFAQRemoteConfig`, `{}` so với đối tượng mới. Đọc trên nguồn gói X (Hitclub 7800956ec, Go88 cea147504);
       bản đang chạy (Go88 6c6370ff7, Hitclub 7c84fc633) có cùng các chỗ đọc, `C5GameAdapter` ở :407 / :553. Lúc bật phải đọc lại trên
       đúng mã của bản phát hành.

       | Chỗ đọc | `{}` (hôm nay) | Đối tượng mới |
       |---|---|---|
       | `showPopupFAQRemote(key)` (Hitclub T642:2131-2168, Go88 T641:1983-2020) | không mục ⇒ toast "Không thể kết nối đến máy chủ…" | ba khoá của ta mở popup có ảnh; khoá khác như cũ |
       | `showPopupHelpImage(gid)` (Hitclub T642:690-695, Go88 T641:670-675) | `GAME[gid]` và `gameIdFAQRemote` (TAIXIU_MD5 → `taiXiuMD5`, XOCDIA, LODE_ST) không mục ⇒ popup Help tại chỗ | gid MD5 sẽ mở FAQ của `taiXiuMD5` (không truyền hướng ⇒ ngang). Không ai gọi với gid đó: người gọi là Cao Thấp, Kim Cương, Mini Poker, Keno, Number Game, lịch sử Bầu Cua và Aviator, và hai lối của phòng bài với gid của bàn |
       | `PopupFAQRemote` (T616:105, `fetchImg` :152) | không mục ⇒ khung lỗi của chính popup | chỉ đọc khoá của popup đang mở |
       | `C5GameAdapter.showGuide` (T067:330, :476) | khoá của bàn C5 không có mục | không khoá nào trùng ⇒ như cũ |
       | `LiveStreamViewController` (T085:358, :375) đọc `.url` | chỉ khi `configLive.urlMobileBackground` / `urlBackground` / `urlGameBackground` có giá trị; server không gửi ô nào | như cũ |
     - M6.3: e2e hai cổng: ngang + dọc, vùng bấm, nút trợ giúp của Thống kê phiên, nút "?" của Tài Xỉu 100, 0 vi phạm CSP.
4. **Icon sảnh** `2011` / `1015` và dòng 101 của `10000`: ĐÃ LÀM ở M3e (2026-12-15), mục 3.10. Lead duyệt plan với Q1–Q3 theo đề
   xuất: giữ `1015 {2007}` thừa sau `2011`; gửi dòng 101 với `J` 0; không đệm `lRs`.
5. **Nút cược khoá 3 s sau khi bị từ chối** (mục 2): ĐÃ ĐO ở M3d — bấm sau 1 s không gửi, sau 3,3 s gửi lại; client tự mở lại ⇒ không
   vá. Khó chịu thì vá client theo §9 của phiếu chung (ghi "người chơi thấy gì khác"), không cần hỏi chủ.
6. **Cửa sổ đối soát quá rộng thì lượt hỏng mãi** (việc sau của M5b; lead cổng nhận rủi ro cho gói M5b ngày 15/12, kèm điều kiện ghi việc
   này). **ĐÃ LÀM ở M5c** (lead cổng duyệt plan 15/12, phương án (a)). Xem mục 12, phần Đối soát; cách chạy: `docs/VAN-HANH.md` §6.
   - Rủi ro: worker tắt nhiều ngày, hoặc bảng lượt rỗng (đọc tới 30 ngày P7b giữ) ⇒ câu kiểm có thể vượt 2 phút
     (`LedgerReconciler.StatementTimeout`) ⇒ lượt hỏng. Lượt hỏng không dời cửa sổ ⇒ mọi lượt sau cũng hỏng. Không ván nào bị bỏ qua trong
     im lặng (lượt hỏng hiện trên trang Vận hành), nhưng đối soát định kỳ ngừng kiểm cho tới khi có người gỡ.
   - Đã chọn (a), đường cho người vận hành: lệnh mới `reconcile-catch-up` của worker (`CatchUpReconciliation`).
     - Một lượt cùng các phép kiểm, cùng cửa sổ. Cả lượt và mỗi câu được 100 phút (`LedgerReconciler.CatchUpLimit`, một con số: H2 của lead).
     - Ghi `report.reconcile_run` như lượt định kỳ: chạy xong ⇒ dời cửa sổ; hết hạn hay hỏng ⇒ một hàng "Không chạy được", không dời gì.
     - Hàng mang thêm ghi chú `run by the worker's reconcile-catch-up, …` (H4). Câu chữ không có cụm của ghi chú cửa sổ, không có chữ "slot".
     - Mã thoát 0 / 1 / 2 như `reconcile`, thêm 3: lượt chạy xong nhưng KHÔNG BIẾT hàng đã ghi chưa (CLAUDE.md §3.2 mục 10).
     - Lệnh `reconcile` cũ (đo tải, diễn tập nén) và lượt định kỳ KHÔNG đổi: không ghi hàng / vẫn 2 phút. Sunwin chỉ khác khi có người gõ
       lệnh mới. Không migration.
   - Bất biến mọi chuyện dựa vào (`LedgerReconciler.Window.cs`): hàng "chạy xong" được ghi trong vòng một cửa sổ ngắn nhất kể từ snapshot của
     lượt, tức `ran_at − snapshot < 2 giờ`. Nếu không, ván kết thúc trong `(snapshot, ran_at − 2 giờ)` không lượt nào đọc.
     - Lượt chạy tay giữ bất biến bằng giới hạn cả lượt 100 phút. Hàng ghi sau đó tối đa 30 s, nên còn dư hơn 15 phút.
     - Lượt định kỳ giữ được vì ngắn (61–91 s trên prod). Bất biến KHÔNG được ép bằng phép kiểm ở lượt định kỳ (H3 của lead), chỉ ghi ở đây
       và trong chú thích.
     - Với bất biến đó, thứ tự commit của hai lượt không gây khe hở: một lượt không thấy hàng commit sau snapshot của nó ⇒ cửa sổ chỉ rộng
       hơn, không hẹp hơn.
   - (b) đọc bù theo đoạn KHÔNG làm. Nó cần lưu "đã đọc tới đâu" (migration), sửa 6 câu cửa sổ và đổi lượt định kỳ trên mọi cổng.
   - Hai ghi chú Live cùng hình dạng cửa sổ (`LedgerReconciler.Live.cs`, hai ghi chú cược sau kết quả hoàn và sau khi Dealer khoá) để
     ngoài M5b theo lead: chúng chỉ đo độ trễ relay, không có tiền.

## 12. Quản trị

Bước M4 (plan lead duyệt 2026-12-15). Không phải dây của client: đây là trang và endpoint của host admin cổng, ghi ở đây để mọi thứ của
2100 nằm một chỗ.

- **Trang** "Chỉnh cầu → Tài Xỉu MD5" (`backend/src/Platform.Admin/web/src/TaiXiuMd5.tsx`). Chỉ hiện ở cổng chạy 2100: menu đọc
  `GET /api/admin/portal-games` (cơ chế chung, `docs/cong/README.md` §6). Ở cổng khác (Sunwin), endpoint của trang trả 404 `not_found`.
  Vẽ lại 26/12 (phiếu 07 gói 4; phần dùng chung với trang Tài Xỉu 100: `taixiuParts.tsx`, `taixiuParts.css`): chuỗi md5 của ván, ổ khoá đếm
  ngược, hai cửa có tiền thật, tiền ảo và "nhà cái nếu ra cửa này"; đặt kết quả; vốn nhà cái; đồ thị điểm; người cược ván này và ván vừa xong;
  hôm nay; 100 ván gần nhất, mở xem trọn một ván.
- **Ba lệnh đọc của trang**: `GET /api/admin/games/2100/taixiu-board`, `/taixiu-day`, `/taixiu-round/{sid}`, cùng tuyến và hàm V970 với Tài Xỉu
  100 (`docs/THIET-KE-ADMIN-CAN-THIEP.md` §2.2), trả 404 ở cổng không phục vụ 2100. Khác Tài Xỉu 100: không có `jackpot`; `house` tính theo trả
  nguyên cược, không cân cửa (`RealMoney.HouseKeepsWhole`); mỗi ván có thêm (V971):
  - `md5`: chuỗi người chơi thấy trước khi cược;
  - `rs`: chuỗi gốc của xúc xắc đã hiện, `null` tới khi ván đóng;
  - `matches`: md5 có phải của `rs` không; `false` khi đặt kết quả hoặc auto thua đã đổi xúc xắc;
  - `crowdKnown`: tiền ảo của hai cửa có được biết không. Bàn ảo (mục 13) không có dòng cược nào, nên tiền ảo đọc từ `game.virtual_table_shown`
    (V975, gamehost ghi 2 giây một lần), chỉ có của ván bàn đang hiện; ván cũ hơn là `false`.
- **Không hiện xúc xắc đã rút** của ván đang nhận cược (lead, Q2 của M4). Trang hiện số phiên, tiền hai cửa và md5 người chơi đã thấy;
  xúc xắc và `rs` chỉ có khi ván đóng, như Tài Xỉu 100. Ở DB: hàm của trang chỉ đọc được `key` qua view `game.taixiu_md5_closed` (V971), view
  này chỉ có ván đã đóng.
- **Set kết quả**: endpoint chung `POST/DELETE /api/admin/games/2100/result` (V037), áp cho ván đang chạy lúc đóng. Auto thua: trang
  Auto thua, `POST /api/admin/games/2100/auto-lose` (V045): bên người chơi thật cược nặng hơn thua. Cả hai đổi xúc xắc hiện ra
  ⇒ **md5 của ván đó không khớp `rs`**. Chủ dự án chấp nhận (14/12, nguyên văn): "Set kết quả ván hiện tại chấp nhận khi chỉnh md5
  không khớp . và auto cũng thế chấp nhận đánh đổi".
- **Nhà cái** (từ V770, 17/12; thay thẻ quỹ và bảng lệnh quỹ của M4): `GET /api/admin/games/{id}/taixiu-md5` (quyền đọc, chỉ id 2100 ở
  cổng phục vụ 2100; còn lại 404 `not_found`) → hàm `game.taixiu_md5_admin(gid, ngày, tuần)` (V770, `SECURITY DEFINER` của
  `admin_board_reader`):
  - `round`: ván đang sống `{sid, status, opensAt, closesAt, md5, returnTai, returnXiu, reserve, staked}` hoặc `null`. Trang hiện
    "Tài thắng: nhà cái ±(staked − returnTai)", "Xỉu thắng: nhà cái ±(staked − returnXiu)" và `reserve` (phần đã chuyển từ vốn nhà cái
    vào ký quỹ ván). Không bao giờ có xúc xắc hay `key`;
  - `day`, `week`: `{rounds, staked, paid, net}` của các ván đã quyết toán từ đầu ngày nghiệp vụ hôm nay / từ đầu ngày nghiệp vụ 6 ngày
    trước (7 ngày). `net` = Σ(cược − trả) = lãi (dương) / lỗ (âm) của nhà cái. Mốc ngày tính ở C# (`AdminDays.Today`,
    `BusinessCalendar.StartOf`), SQL chỉ nhận mốc.
  - Không còn lệnh quỹ: endpoint `house-fund` và `house-fund/moves` bỏ cùng V770; V770 khoá ghi bảng lệnh trong lúc chạy và thu hồi
    `INSERT` của `backoffice_app`, worker không còn đăng ký lượt làm lệnh (soát tiền M1 của lead, 17/12). Bảng, hàm và lớp của quỹ còn lại
    cho bước 4 (`docs/NHAT-KY.md`, 2026-12-17).
- **Đối soát**: các bài theo ván của game nhà cái ăn đọc ván đang sống và ván kết thúc trong 2 giờ gần nhất (`HouseFundCheckWindow`,
  M4 N1). Bài vốn nhà cái theo ván (`HouseFundRoundNetsItsOutcome`, tên từ trước V770) đọc thêm mọi giao dịch tham chiếu ván tạo trong
  2 giờ đó có bút toán vốn nhà cái, và đòi bút toán vốn nhà cái của mỗi ván = Σ(cược − trả) khi đã quyết toán, 0 khi huỷ, −`reserve`
  khi còn sống. Quỹ cũ: mọi bút toán ngoài lệnh quỹ và mọi bản ghi nén đều là vi phạm (V770 chứng minh lúc migrate là chưa có).
  - Không đọc lại ván kết thúc quá 2 giờ là an toàn nhờ V603 (M5): sổ và cam kết của ván đã kết thúc không đổi được nữa, với mọi vai.
  - Cửa sổ mở ở `least(now, lượt chạy xong cuối) − 2 giờ` (M5b, phương án C lead cổng duyệt 15/12; `LedgerReconciler.Window.cs`), cho cả
    bài đám đông, ván game nhà cái ăn và bút toán quỹ:
    - "chạy xong" = dòng `report.reconcile_run` có `failed IS NULL`, kể cả lượt có vi phạm; lượt hỏng không tính;
    - chạy đều 5 phút ⇒ cửa sổ ~2 giờ 5 phút như cũ; worker tắt lâu, hoặc mọi lượt hỏng, ⇒ lượt chạy xong đầu tiên sau đó đọc lùi tới lượt
      chạy xong cuối, không bỏ sót ván nào;
    - không còn lượt chạy xong nào (DB mới, hoặc quá 7 ngày) ⇒ đọc mọi ván;
    - khi cửa sổ lùi quá 2 giờ: một ghi chú (không phải vi phạm) trên trang Vận hành.
  - Cửa sổ rộng tới mức lượt định kỳ không đọc kịp: lệnh `reconcile-catch-up` của người vận hành (M5c, mục 11.6; `docs/VAN-HANH.md` §6).
- **e2e**: pha `txmd5-admin` của `e2e/genb-local.mjs` (`e2e/txmd5-admin.mjs`).

## 13. Bàn ảo và chat

Phiếu B M2 (lead giao 17/12: "bàn ảo không tiền, không dòng DB", như Sicbo "Ảo toàn bộ" và Tài Xỉu Jackpot 327). Trước đó 2100 không có
bot hay đám đông nào: phòng chỉ có tiền và chat của người chơi thật.

**Khách.** Tên đám đông (người chơi loại 3, không thuộc bể đám đông nào: `TaiXiuMd5CrowdStore`) mà `CrowdNames` cho chỗ "Guests" của game
2100. Số khách, thời gian ở, ngày, tỉ lệ cược và chat là dòng 2100 của cài đặt bot (V771, V773; trang "Bot & bàn ảo"):
- khách 2.000 lúc đông, ở 20 phút (V773, Phiếu B M4 18/12; V771: 150 khách, 15 phút), ngày như các trang live; không ghế;
- 20 người đua cho top ảo (V773; V771: 0), mục "Top ảo" dưới đây;
- 90 % khách cược mỗi ván;
- chat bật, 900 câu/giờ, nói cả khi không ai xem.

Ẩn bot của game (`visible` false) ⇒ không ai. `CrowdDay.SeedPeak` có 2100 (thiếu thì mọi host từ chối cả bản cài đặt).

**Kế hoạch ván** (`TaiXiuMd5VirtualPlan.ForRound`). Là hàm thuần của số phiên, thời gian cược và danh sách khách ⇒ mọi host vẽ cùng một
ván. Không đọc xúc xắc hay cược của ai (CLAUDE.md luật 17). Mỗi khách:
- có cược theo tỉ lệ cược của cài đặt;
- **một cửa** (như người chơi, mục 0), 1–3 lệnh;
- mỗi lệnh là một phỉnh của cửa sổ, bấm 1–3 lần. Phỉnh lấy từ TXM:118 `listDataBet` 1K…50M; 10M và 50M hiếm;
- mọi lệnh xuống trong **90 % đầu** thời gian cược, muộn nhiều hơn sớm ⇒ không lệnh nào hiện sau khi đóng.

Bộ sinh là `Random` có hạt: không quyết định đồng tiền nào.

**Hiện ở đâu.** Người kể (`TaiXiuNarrator`, qua `ITaiXiuShownGuests`) cộng phỉnh của bàn ảo vào tổng của ván ở mọi chỗ client đọc tổng:

| Khung | Ô | Ghi chú |
|---|---|---|
| `2000` | `bs[].v`, `bs[].bc` | ảnh chụp |
| `2007` | `bs[].v`, `bs[].bc` | mỗi giây khi tổng đổi: phỉnh xuống cả khi không ai cược thật |
| `1015{2007}`, `2011` | `bs[].v` | icon sảnh, mục 3.10 |
| `2006` | `tUB`, `tUS` | số người mỗi cửa lúc đóng |

- Đang nhận cược: chỉ những phỉnh đã xuống tới lúc đó, tính theo đồng hồ của DB (đồng hồ đóng dấu giờ mở ván).
- Đã đóng: mọi phỉnh.
- Mỗi khách đếm một lần ở cửa của mình.
- Khách cửa thắng có lãi ≥ 5.000.000 lên chữ chạy của sảnh (`cmd 10`), cạnh người thật: mục 3.11.

**`2009`.** Phiên đã kết thúc liệt kê mọi phỉnh dưới tên khách, xen với cược thật theo thời gian. `crt` = giờ mở + thời điểm xuống.
Client tự cộng danh sách (TKP5:152-183) ⇒ tổng hai cửa và số tên mỗi cửa bằng đúng tổng ván đã hiện.

**Khi nào vẽ.**
- Host vẽ một ván lần đầu được hỏi tới và giữ kế hoạch của 64 phiên gần nhất. Phiên cũ hơn được vẽ lại khi `2009` hỏi tới: giống hệt nếu
  tên đám đông và cài đặt không đổi.
- Cài đặt (ẩn bot, tỉ lệ cược) đọc lúc vẽ ⇒ đổi cài đặt áp từ ván vẽ sau. Ván đã vẽ giữ nguyên tới hết, để `2009` khớp tổng đã hiện.
- Host chưa biết ai đứng ở bàn thì không giữ ván nào, chỉ hiện cược thật. "Chưa biết" là: chưa đọc cài đặt bot, hoặc chưa đọc ra tên
  nào. Biết rồi thì vẽ, và ván đang chạy nhảy một lần.

**Chat** (`TaiXiuMd5GuestChatter`, theo khuôn `TaiXiuClassicCrowdChatter`). Chỉ host giữ lease ván nói: một phòng, một giọng.
- Câu vu vơ mỗi 3–6 s, do một khách đang ở bàn nói.
- Khi phỉnh đầu của một khách xuống, 30 % khách đó gọi cửa mình, mỗi ván tối đa một lần.
- Ngân sách cả phòng: `chat_per_hour` ÷ 60 câu/phút (V771: 15), dạng xô token. V773 giữ 900 câu/giờ: 2.000 khách không làm phòng nói quá
  15 câu/phút, chỉ làm nhiều người nói hơn.
- Câu ghi vào `game.chat_message` dưới id của khách (như đám đông của TX 100) và người kể gửi bằng `2008`.

**Top ảo** (Phiếu B M4, lead duyệt 18/12, cách B; chủ: "Md5 cũng chưa có xếp hạng ảo"). Từ 26/12 là
khuôn chung của mọi game: `CrowdTop`, Api đọc qua `RankingRacers` (`../../THIET-KE-QUAN-LY-BOT.md` §16.4). Dưới đây là phần của 2100.
- **Người đua của một ngày nghiệp vụ**: tên đám đông `CrowdNames` cho chỗ "Racers" của 2100 ngày đó, theo cài đặt đang hiệu lực lúc ngày bắt
  đầu (`racers` 20, V773). Người dẫn đầu kết thúc ngày trong khoảng `leader_least`–`leader_most` của ngày (V773: 200.000.000–800.000.000);
  tổng của mỗi người lên dần trong ngày theo hình ngày của 2100 (`day_permille`, nhanh nhất buổi tối), bội 1.000. Tuần = tổng các ngày từ
  thứ Hai. Ngày đã qua đứng yên như lúc hết ngày.
- 🔴 **Giá phải trả**: người đua của một ngày **không là khách hay ghế của game nào trong ngày đó**, cũng không phải tên rảnh (`CrowdNames`: người đua của mọi top rút
  theo ngày trước, ghế và khách chia trong phần tên còn lại, `CrowdUses.Placeable` ≥ 0,5). Mỗi ngày khoảng 20 tên (± căn bậc hai) rời bể
  khách chung; top hiện tối đa 20.
- **Từ ngày nào**: người đua vẽ theo cài đặt lúc ngày bắt đầu ⇒ đổi số người đua hay khoảng dẫn đầu đợi tới ngày sau; số không bao giờ
  nhảy giữa ngày. Game chưa từng có người đua thì hiện ngay khi bản cài đặt có hiệu lực.
- **Bật/tắt**: top hiện khi dòng 2100 của cài đặt hiệu lực *bây giờ* hiện bot (`visible`) và bật top (`top_on`): núm "Top ảo" hoặc ẩn bot
  2100 trên trang "Bot & bàn ảo" tắt khi bản cài đặt có hiệu lực (Api thấy sau ≤ 60 s nữa). Công tắc compose `TaiXiu:Md5:Bots:Enabled` (mục "Công tắc") **không** tắt
  top: nó là công tắc của host game, Api không đọc.
- **Cài đặt Api theo**: Api đọc mọi bản cài đặt (cửa sổ 3.650 ngày), bỏ bản đã huỷ và bản có lỗi (`Problems()`) như host. Cửa sổ ngắn từng
  làm mất bản host còn đang áp dụng khi bản mới hơn bị từ chối (bắt bằng bài test bản bị từ chối, 18/12).
- 🔴 Số bịa **chỉ** có trong câu trả lời xếp hạng: không vào chat, lịch sử, chữ chạy sảnh, báo cáo hay bất kỳ dòng DB nào. Người thật giữ
  đúng lãi thật của mình.

**Tiền: không.** Khách không có `game.bet`, không có tài khoản sổ cái, không có bút toán. Nhà cái chỉ trả cược thật; MD5 không cân cửa
nên tổng ảo không đổi đồng tiền nào. Bài `SocketGatewayTests.Tai_xiu_md5s_guests_show_in_every_total_and_in_the_sessions_detail_and_chat_and_write_no_bet_nor_ledger_entry`
chứng minh trên DB thật. Thẻ "Nhà cái" của trang quản trị (mục 12) chỉ tính tiền thật.

**Công tắc.**
- `TaiXiu:Md5:Bots:Enabled` là công tắc chính, mặc định tắt. Compose cổng ghi `TaiXiu__Md5__Bots__Enabled: "true"`
  (`deploy/compose.portal.yml`).
- Mọi núm khác ở DB. Không có dòng `Crowd__*` nào (`docs/THIET-KE-QUAN-LY-BOT.md` §16.2).
- Không có cài đặt bot (test): `TaiXiu:Md5:Bots:ChatEnabled` bật chat, trần 20 câu/phút.

**Đánh đổi.**
- Tổng người chơi thấy lớn hơn tiền thật.
- Hai host đọc tên ở hai lúc khác nhau có thể vẽ khác nhau ván đầu tiên sau khi đổi tên. Chỉ ảnh hưởng hiển thị.
- V773 (2.000 khách): tổng mỗi cửa lúc đông kỳ vọng cỡ 0,74 tỉ (tính từ bảng phỉnh: ~594.000 mỗi lệnh × 1,38 lệnh × ~900 khách mỗi cửa; chưa
  đo trên host). Chữ chạy sảnh gần như mỗi ván một khung đủ 5 tên MD5 (mục 3.11).
- Top ảo: 20 tên mỗi ngày không làm khách ở đâu được (mục "Top ảo").
