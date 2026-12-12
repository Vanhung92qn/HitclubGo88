# Hợp đồng dây — Trên Dưới / Cao Thấp (gid 206)
Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng dây đọc từ mã client; chủ dự án duyệt thiết kế 2026-11-01 (`THIET-KE-TREN-DUOI.md` §13).

**Nguồn:** `Client/assets/`, repo client `origin/main`. Mọi dòng dưới do người lập tự mở ngày 2026-11-01. Số dòng TDGV theo client
`main` `6050c506`, tức sau vá #21 `c262a413` và #60a `8f19a3da` (chỉnh 2026-12-13; bản 2026-11-01 dẫn số dòng trước hai vá đó). Ký hiệu tệp:

| Ký hiệu | Tệp |
|---|---|
| TDMH | `slot_trenduoi/_restored_scripts/r000/TrenDuoiMessageHandler.ts` |
| TDGV | `slot_trenduoi/_restored_scripts/r000/TrenDuoiGameView.ts` |
| TDHV · TDHI | `…/TrenDuoiBetHistoryView.ts` · `…/TrenDuoiBetHistoryItemView.ts` |
| TDRV · TDRI | `…/TrenDuoiBetRankView.ts` · `…/TrenDuoiBetRankItemView.ts` |
| TDRS | `…/TrenDuoiResultItem.ts` |
| MGNC | `minigame/_restored_scripts/r002/MiniGameNodeController.ts` |
| MGNH | `minigame/_restored_scripts/r003/MiniGameNetworkHandler.ts` |
| CARD | `base/_restored_scripts/r003/MauBinh_CardLib.ts` |
| DEF | `base/_restored_scripts/r000/Define.ts` |
| Ảnh luật | `slot_trenduoi/data/sprites/tut/lc_td.png` (nút hỏi chấm; `prefab_trenduoi.prefab` nút `lc_td`) |

Mục lục: 1 Định danh · 2 Lá bài · 3 Đường đi của khung · 4 Khung lên · 5 Khung xuống · 6 Thứ tự mà client chờ · 7 Khôi phục · 8 REST · 9 Hũ ở sảnh · 10 Luật trên ảnh · 11 Điều client KHÔNG làm

## 1. Định danh

| Thứ | Giá trị | Nguồn |
|---|---|---|
| gid | `206`, hằng `CAOTHAP` | DEF:396 |
| Bundle | `slot_trenduoi` (khoá `trenduoi`), phụ thuộc `card`, `noHu` | DEF:468-471 |
| Zone / plugin | `"MiniGame"` / `"updownPlugin"` | TDMH:112 |
| Khung lên | `[ZonePlugin_Type, "MiniGame", "updownPlugin", {cmd, …}]` — type 6, mã hoá theo socket minigame (MessagePack mặc định, JSON khi `useWSJson`) | TDMH:112; MGNH:110-119 |
| Khung xuống | `[5, {cmd, …}]`; **mọi** `cmd` 1500–1599 vào Trên Dưới | MGNC:904 |
| Lệnh | 1500 `INFO_GAME` · 1501 `START_GAME` · 1502 `START_ROUND` · 1503 `STOP_GAME` · 1504 `UPDATE_JAR` | TDMH:21-25 |
| Mức cược | đúng 5 mức `1000, 10000, 50000, 100000, 500000`, mặc định 1000 | TDGV:52, 170; prefab 5 nút |
| Icon sảnh | `available-games.json`: `gameID 206`, `ico_caothap`, `type 2`, `typeGame 2` (đã có) | `deploy/client/available-games.json:38` |

## 2. Lá bài

Số nguyên 0..51 = `(hạng−1)·4 + chất`, chất `r%4`: 0 ♠ (B) · 1 ♣ (T) · 2 ♦ (R) · 3 ♥ (C) (CARD:49-52, 66-68; TDRS:29-39).

Giá trị dùng để so và khoá nút (TDGV:326-329, 334): `n = ⌊t/4⌋+1`; `1 → 14`. **A cao nhất (14), 2 thấp nhất (2).**
- Lá A: nút Trên khoá (`14 != o`), lá 2: nút Dưới khoá (`2 != o`) (TDGV:334).
- Client cũng đọc được `t` 52..59 (`n = 14, 15`; `15 → 2`), server không dùng: chỉ gửi 0..51.

## 3. Đường đi của khung

- Mở cửa sổ game: `show()` → gửi 1500 (TDGV:260-261; TDMH:34-36).
- Client chỉ gửi khi socket `OPEN`, không xếp hàng, không gửi lại (MGNH:110-119). ⇒ Một khung mất khi rớt mạng là mất hẳn; trùng lệnh chỉ đến từ lỗi client hoặc từ hai socket.
- **Client gửi lại 1500 sau khi nối lại socket** — vá client #21 `c262a413` (`VA-CLIENT.md`, `THIET-KE-TREN-DUOI.md` §11): `onLoad` nghe `MiniSocketLoggedIn` (TDGV:166), `onMinigameLoggedIn` gửi 1500 (TDGV:216-218), theo khuôn DragonBallGameView.ts:145, 205-208. Trước vá client không nghe sự kiện này; vì `spin()` khoá nút và cho cuộn bài (TDGV:247-254), rớt mạng đúng lúc chờ trả lời thì cuộn bài quay mãi tới khi đóng–mở lại cửa sổ.

## 4. Khung lên

| cmd | Thân | Gửi khi | Nguồn |
|---|---|---|---|
| 1500 | `{cmd}` | mở cửa sổ; 3 s sau khi thua hoặc dừng (`subcribe`) | TDMH:97-98; TDGV:261, 351-353, 468-471 |
| 1501 | `{cmd, aid:1, b}` | nút PLAY, chỉ khi `!mIsPlaying` | TDMH:99-102; TDGV:184-186, 231 |
| 1502 | `{cmd, aid:1, b, sid, udr}`; `udr` `1` Trên, `-1` Dưới | nút mũi tên | TDMH:103-108; TDGV:187-194, 234-237 |
| 1503 | `{cmd, sid}` | nút LƯỢT MỚI | TDMH:109-110; TDGV:195-197, 239-241 |

🔴 **1502 không mang số bước.** Hai khung giống hệt nhau không phân biệt được bằng nội dung: một đoán lặp lại sẽ đoán trên lá KẾ TIẾP mà người chơi chưa thấy. Server phải tự chặn (`THIET-KE-TREN-DUOI.md` §7).

Nút LƯỢT MỚI chỉ mở khi đã có từ 2 lá (`mVecResult.length > 1`, TDGV:334) ⇒ phải đoán ít nhất một lần mới dừng được.

## 5. Khung xuống

Tên ô chép đúng từng ký tự, kể cả hoa thường. Dựng bằng khoá tường minh, không qua chính sách đặt tên.

### 5.1 `1500 INFO_GAME` (TDMH:43-52; TDGV:383-407)

```
{cmd:1500, Js:[{J, aid, b}…], ss?:{items:[card…], sid, crd, b}, up?, down?, rmT?}
```

| Ô | Nghĩa | Bắt buộc | Nguồn |
|---|---|---|---|
| `Js` | tiền hũ từng mức; 🔴 **luôn là mảng** (`t.length` không kiểm), lần đầu phải đủ 5 mức vì client dựng danh sách từ lần đầu (`aid` 1) | luôn | TDGV:475-524, 384 |
| `ss` | phiên đang mở; không có ⇒ màn hình về đầu | khi có phiên | TDMH:49; TDGV:384 |
| `ss.items` | mọi lá đã lật của phiên, cũ → mới; client phát lại để dựng lá hiện, bảng kết quả và số A | có `ss` | TDGV:387, 401 |
| `ss.sid` · `ss.crd` · `ss.b` | số phiên · tiền đang giữ · mức cược | có `ss` | TDGV:388-391, 395, 399 |
| `up` · `down` | ở CẤP NGOÀI, không trong `ss`: tiền nếu đoán đúng Trên / Dưới | có `ss` | TDMH:49; TDGV:394, 398 |
| `rmT` | ở cấp ngoài: **mili-giây** còn lại của lượt, 🔴 **bội của 1000**: client đếm lùi 1 tới đúng 0 (TDGV:372), số lẻ sẽ vượt qua 0 và đồng hồ hiện âm; thiếu thì client coi là −1 | có `ss` | TDMH:50; TDGV:404 |

### 5.2 `1501 START_GAME` (TDMH:53-67; TDGV:409-422)

```
{cmd:1501, iid, crd, b, aid, sid, up, down}      // đã nhận cược
{cmd:1501, mgs}                                  // từ chối: hiện mgs, màn hình về đầu (TDMH:54-58)
```
`iid` lá đầu, `crd` = cược. Client hiện lá sau 0,5 s (TDGV:412). Khung này không làm client đọc lại số dư; nhãn số dư đổi nhờ `player.balance` (§5.6).

### 5.3 `1502 START_ROUND` (TDMH:68-81; TDGV:424-441)

```
{cmd:1502, iid, crd, b, aid, sid, up, down, iF, iJ, ng, J?}
```

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `iid` | lá vừa lật | TDMH:69 |
| `crd` · `up` · `down` | tiền đang giữ, tiền nếu đúng mỗi hướng | TDGV:434-438 |
| `iF` | phiên kết thúc do thua ⇒ "Bạn đã thua!", 3 s sau gửi 1500, đọc lại số dư | TDGV:426, 334, 342-355 |
| `iJ` · `J` | nổ hũ; `J` chỉ đọc khi `iJ` (TDMH:79); popup chạy tới `J` | TDGV:427, 334-339; `TrenDuoiNoHuView.ts:60-102` |
| `ng` | khoá cả hai mũi tên, LƯỢT MỚI vẫn mở. [ĐỊNH NGHĨA] Client không nói vì sao: server dùng cho **chốt trần tiền** (`THIET-KE-TREN-DUOI.md` §2.6) | TDMH:77; TDGV:439 |

Không có nhánh `mgs` ở 1502: thiếu `iid` sẽ cho lá sai. Từ chối đi bằng khung lỗi chung `[5,{cmd:1,mgs}]` (MGNC:892-894; `Define.ts:1156`) **rồi 1500** để cuộn bài dừng.

Client nhận 1502 **không cần đã bấm**: hàm trả lời không phụ thuộc yêu cầu (TDGV:424-441) ⇒ server đẩy được khi hết giờ tự đoán.

### 5.4 `1503 STOP_GAME` (TDMH:82-87; TDGV:443-473)

`{cmd:1503, crd}`. `crd` là tiền trả về; **thiếu `crd` client không làm gì** (TDMH:83). Hiện "+crd", "Bạn thắng … sau N lần lật bài!", 3 s sau gửi 1500, đọc lại số dư.

### 5.5 `1504 UPDATE_JAR` (TDMH:88-90; TDGV:475-524)

`{cmd:1504, Js:[{J, aid, b}…]}`. Khớp theo `aid` + `b` (TDGV:489); nhãn đổi theo mức đang chọn (TDGV:527).

### 5.6 Số dư: game không gửi `310`

Mọi giao dịch sổ cái chạm ví chính đi qua outbox ⇒ `player.balance` ⇒ `310` tới mọi sảnh của người đó (`LobbyPush.cs`, `LedgerBalancePublisher`). Trên Dưới không gửi khung số dư riêng. Client còn tự đọc số dư khi thua và khi dừng (`CallRefreshMoney`, TDGV:354, 472).

## 6. Thứ tự mà client chờ

| Việc | Server gửi |
|---|---|
| Vào game | 1500 |
| PLAY được nhận | 1501, SAU `COMMIT` |
| PLAY bị từ chối | 1501 `{mgs}` |
| Đoán | 1502 |
| Hết giờ, server tự đoán | 1502 đẩy tới socket giữ phiên (trong vòng ~2 s sau hạn) |
| LƯỢT MỚI, hoặc hết giờ ở trạng thái `ng` | 1503 |
| Lệnh lỗi thời (phiên đã đổi, socket không giữ phiên) | **1500** (không `mgs`): client tự về đúng trạng thái |
| Lệnh sai thật (`udr` lạ, Trên ở lá A) | `[5,{cmd:1,mgs}]` rồi 1500 |

Hai khung trùng nhau liên tiếp (trong 300 ms, hoặc `1503` trong 5 s) không được trả lời: câu trả lời của khung đầu đang trên đường.

## 7. Khôi phục

`resInfoGame` (TDGV:383-407): `resetAll`, rồi phát lại `items` qua `onUpdateResult` (lá hiện, bảng 8 lá gần nhất, đèn A), đặt `up`, `crd`, `down`, `b`, đồng hồ = `rmT/1000`, ẩn PLAY.

- `ng` không có trong 1500: sau nối lại hai mũi tên mở theo lá. Đoán lúc đó bị từ chối có câu nói (`THIET-KE-TREN-DUOI.md` §2.6).
- Đèn A đếm từ `items`, trần 3 (TDGV:330) ⇒ phải gửi đủ lá của phiên.
- `items` gồm lá khiến phiên kết thúc? Không: phiên đã kết thúc thì 1500 không có `ss`.

## 8. REST (`SAdomainURL` = `services.sa`, `/gw/sa/`; token ở `Authorization`)

Thân trả về: `{status:0, data:{items, count}}`; `status 500` = đổi token (`GameHTTPNetwork.ts`). Trang 6 dòng, `skip = 6·(trang−1)`, số trang `⌈count/6⌉`.

### 8.1 `?command=fetchUpdownBettingHistory&limit=6&skip=N` (DEF:1233; TDHV:80-108; TDHI:44-63)

Lịch sử của chính người chơi, **mỗi lần lật một dòng**, mới nhất trước.

| Ô | Hiện ở cột | Ghi chú |
|---|---|---|
| `sessionId` | Phiên (`#…`) | `.toString()` không kiểm null |
| `createdTime` | Thời Gian | `new Date(…)`; server gửi mili-giây |
| `predictId` | Chọn | `1` Trên, `-1` Dưới, khác rỗng (lá đầu: `0`) |
| `itemId` | Kết Quả | lá 0..51, `decodeCard(…, TIENLEN)` |
| `betting` | Bước Thắng | [ĐỊNH NGHĨA] tiền đang giữ trước khi lật (TDHI:56) |
| `turn` | Bước | số lá của phiên, từ 1 (TDHI:55) |
| `credit` | Tiền Thắng | [ĐỊNH NGHĨA] tiền đang giữ sau khi lật (TDHI:57) |

### 8.2 `?command=fetchSpinBoard&limit=6&skip=N` (DEF:1231; TDRV:69-95; TDRI:37-43)

`items[]` của `{createdTime, displayName, betting, credit, description}` — Thời Gian · Tài Khoản · Mức Cược · Tiền Thắng · Loại. Cả năm ô `.toString()`/format không kiểm null. Mẫu trong prefab: `hubuhu8386 · 1,000 · 4,503 · Thang lon`. [ĐỊNH NGHĨA] `description`: "Nổ hũ" hoặc "Thắng lớn"; cách chọn dòng ở `THIET-KE-TREN-DUOI.md` §10.

## 9. Hũ ở sảnh

- `GET /api100/gameapi/public/jackpot/all`: `{code:0, data:{jackpots:[{gameId, gameName, betting, balance}…]}}`; một game nhiều mức thì sắp theo `betting`, nhãn icon lấy `balance` theo thứ tự (`BEConfigLoaderView.ts:467-471, 485-519`; `MiniSlotGameItemView.ts:113-119`). Cao Thấp gửi 3 dòng 1K · 10K · 100K, đúng ba mức mà đường `10000` chọn (`n[0], n[1], n[3]`, MGNC:875).
- `10000` trên socket minigame (`Js:[{gid, b, J}]`, MGNC:853-878): server chưa gửi cho game nào; lệnh `lobbyPlugin 10001` hiện bị bỏ qua (`SocketSession.cs:735`). Thuộc làn Mini Slot (cùng đường). Làn này không dựng; giao lại cách đọc hũ khi gộp.

## 10. Luật trên ảnh (`lc_td.png`, nguyên văn)

> Game sẽ rút ngẫu nhiên 1 lá trong bộ bài 52 lá mỗi lượt. · Chọn "Trên" nếu dự đoán lá bài tiếp theo lớn hơn lá bài đang hiển thị. Sau khi chọn, game sẽ rút ngẫu nhiên 1 lá trong bộ bài 52 lá, nếu lá bài được rút lớn hơn cây bài đang hiển thị, người chơi sẽ thắng được số tiền cược [2,350] đang hiển thị. Nếu nhỏ hơn, người chơi sẽ mất số tiền cược ban đầu và ngược lại. · Nếu rút thắng, người chơi có thể chọn rút tiếp, tiền thắng sẽ được cộng dồn qua mỗi lần rút. Hoặc người chơi cũng có thể kết thúc lượt rút nếu chọn lượt mới. · Nếu lá bài được rút là 1 lá A, người chơi sẽ được tích luỹ 1 cộng dồn. · Nếu người chơi tích đủ 3 cộng dồn lá A, người chơi sẽ thắng được Jackpot. Cộng dồn sẽ bị mất nếu người chơi chọn lượt mới. · Mỗi lần rút, người chơi có tối đa 2 phút để rút tiếp. Hết thời gian, nếu người chơi không rút tiếp, game sẽ ngẫu nhiên chọn "Trên" hoặc "Dưới".

Ảnh minh hoạ: lá **9♠**, `crd` 1.000, `up` **2.350**, `down` **1.679**, hũ 22.047 (ảnh hiện mức 1.000); ảnh sau hũ 11.955.405 (ảnh không hiện mức cược). Mẫu nhãn hũ trong prefab: 22,373.

**Ảnh KHÔNG nói:** rút trùng hạng thì sao; bảng hệ số các lá khác; nguồn hũ. Ba điểm này ở câu hỏi Q1–Q3 của thiết kế.

## 11. Điều client KHÔNG làm (server phải lo)

- Không tự gửi gì khi đồng hồ về 0 (TDGV:372): hết giờ là việc của server.
- Không kiểm tiền, không kiểm mức cược ngoài 5 nút.
- Không hiện lý do khi `1503` thiếu `crd`, không xử `mgs` ở 1502.
- Không có khung báo "đã nhận đoán": 1502 vừa là xác nhận vừa là kết quả.
