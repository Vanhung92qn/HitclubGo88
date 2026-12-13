# Hợp đồng dây — AVIATOR / Sun Phụng (gid 506)
Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng giữa client `aviator` và server, đọc trực tiếp từ mã client; chủ dự án duyệt 2026-11-01.

Thiết kế server: `THIET-KE-AVIATOR.md`. Cổng: `HOP-DONG-DUAL.md`.

Mục lục: 1 Nguồn và ký hiệu · 2 Kết nối · 3 Vòng đời ván như client thấy · 4 Lệnh lên · 5 Khung xuống · 6 Khung bay 914 · 7 Hệ số ·
8 Luật gốc từ ảnh hướng dẫn · 9 Lời từ chối · 10 Khung không dùng · 11 Vá client

## 1. Nguồn và ký hiệu

Mọi đường dẫn tính từ `C:\SourceCode\Client\assets\aviator\_restored_scripts\`.

| Ký hiệu | Tệp | | Ký hiệu | Tệp |
|---|---|---|---|---|
| NH | `r005/AviatorNetWorkHandler.ts` | | CC | `r003/AviatorChatController.ts` |
| CT | `r005/AviatorController.ts` | | CI | `r003/AviatorChatItemView.ts` |
| DM | `r005/AviatorDataManager.ts` | | HB | `r003/AviatorHistoryBetView.ts` |
| GP | `r001/AviatorGamePlay.ts` | | RK | `r003/AviatorRankingView.ts` |
| GPP | `r001/AviatorGamePlayPanel.ts` | | UR | `r003/AviatorUserInRoomView.ts` |
| BD | `r002/AviatorGamePlayBetDefault.ts` | | URI | `r003/AviatorUserInRoomItemView.ts` |
| BT | `r002/AviatorGamePlayBetTable.ts` | | JH | `r003/AviatorJackpotHistoryPanel.ts` |
| HP | `r010/AviatorHelper.ts` | | JO | `r001/AviatorJackpotObject.ts` |
| CN | `r010/AviatorConstant.ts` | | UB | `r002/AviatorUserBetItemPanel.ts` |

Giá trị đọc từ scene (`assets/aviator/aviator.scene`, đọc bằng script, không có dòng): `_betId` 1 (mặc định) và 2, `_lines` 3 phần tử,
`_nodeJackpotSlots` 5 phần tử.

Không có bắt gói của game này: mọi hình dạng dưới đây là **cái client đọc và gửi**. Chỗ client không đọc thì không gửi.

## 2. Kết nối

| Việc | Client làm gì | Nguồn |
|---|---|---|
| Địa chỉ | `new WebSocket(AviatorWSURL)`, chỉ có khoá `ws_aviator` của `endpoints.json`; mặc định `wss://khong-cau-hinh.invalid/ws_aviator` | NH:131-134; `base/_restored_scripts/r000/GameConfigManager.ts:76` |
| Ghi đè từ get-bid | **Không có.** `grep AviatorWSURL Client/assets` chỉ ra hai dòng trên; `BEConfigLoaderView.ts:357` ghi `DualWSURL`, không ghi `AviatorWSURL` | grep 2026-11-01 |
| `?token=` | **Không gắn.** `setSocketTokens` không có `AviatorWSURL` | `lobby/_restored_scripts/r002/LobbyViewController.ts:1393-1406` |
| Zone / plugin | `"XGame"` / `"SunPhungPlugin"` | NH:73-74 |
| LogIn | `[1,"XGame",username,password,{info,signature,pid:4,subi:true,slom:false}]` ngay khi mở | NH:138-141, 157-167 |
| Kết quả LogIn | `[1,true]`: gửi ngay `1950` và bắt đầu kiểm kết nối | NH:292 |
| Ping | `[7,"XGame",n+1,0]`; chờ `[6,id]`; 5 s một ping, thiếu trả lời 3 s thì nối lại | NH:116-118, 169-179, 301-304 |
| LogOut | `[2,…,R]`: phát `LOGGED_OUT`, không ai trong bundle nghe | NH:294-297; grep `LOGGED_OUT` |
| Lệnh | `[6,"XGame","SunPhungPlugin",{cmd,…}]`, không có gid | NH:185-283 |
| Khung ra | `[5,{cmd,…}]`; `gid` không đọc, gửi kèm vô hại (khung cổng Dual) | NH:311-315 |
| Mã hoá | JSON text: `JSON.stringify`, `JSON.parse` | NH:166, 286 |

⇒ Không vá client thì socket không mở được: **một vá client là bắt buộc** (§11).

## 3. Vòng đời ván như client thấy

Client tự chạy đồng hồ và **tự chuyển** `START_NEW_SESSION → BETTING` theo thời gian; server chỉ chốt các điểm còn lại.

| `gS` | Tên client | Vào trạng thái khi | Nguồn |
|---|---|---|---|
| `< 4` | `START_NEW_SESSION` (3) | Nhận `907`: đếm `tFS` (mặc định 3 s), rồi tự sang 4 | GP:163-173, 286-288; CT:187 |
| 4 | `BETTING` | Tự chuyển; đếm `tfb` (mặc định 8 s), hết đếm thì đứng yên chờ `912` | GP:300-308, 287 |
| 5 | `TAKE_OFF` | Nhận `912 {isR:0}`; hoạt cảnh cất cánh `START_FLYING_TIME` 3 s | GP:158-161, 311-314; CT:91 |
| 6 | `FLYING` | Nhận `914` **đầu tiên** (hoặc `912` có `isR ≠ 0`): khởi động đồng hồ bay cục bộ | GP:151-156, 315-320 |

- `904` **không đổi trạng thái**: chỉ đặt `mz` và nhãn `#sid` (GP:175-177; GPP:402-404).
- Nút rút tiền đã hiện từ `TAKE_OFF` (GPP:551-555; BD:841-886), nhưng khung `1952` chỉ hiện thắng khi đang `FLYING` (BD:538) ⇒ server **từ chối** `1952` lúc cất cánh.
- Cùng lý do, `1952` tự chốt server gửi luôn đi **sau** `912` và `914` đầu tiên của ván, kể cả khi người kể nhìn muộn hay chỉ thấy ván đã nổ (vá 2026-12-14; `THIET-KE-AVIATOR.md` §8.2).
- Cược lúc không phải `BETTING` do **client tự giữ** và gửi `900` sau khi vào `BETTING` 2 s (BT:245-258; BD:770-782). "Giữ để cược tự động" cũng ở client (BD:617-620, 776).
- Hết chuyến: `914` nổ, phượng chết khi thiên thạch chạm; rồi `907`: thu nhãn hệ số về bảng lịch sử (GP:217-222; DM:255-262).

## 4. Lệnh lên (`[6,"XGame","SunPhungPlugin",{…}]`)

| cmd | Thân | Nghĩa | Trả lời client đợi | Nguồn |
|---|---|---|---|---|
| 1950 | `{}` | Vào phòng | `202` (`1950` đọc rồi bỏ qua) | NH:185-190, 319-320 |
| 1951 | `{}` | Rời phòng | **Bắt buộc** `[5,{cmd:1951}]`: đóng socket, về sảnh | NH:260-265, 373-375; CT:177-181 |
| 900 | `{eid,v,mul}` | Cược ô `eid` ∈ {1,2}, `v` xu, `mul` = hệ số tự chốt (0 = không) | `900` hoặc `1` | NH:192-200; BT:258; BD:776 |
| 1952 | `{eid}` | Chốt lời | `1952` hoặc `1` | NH:202-208; BD:613-615 |
| 1953 | `{eid,cc,mul}` | `cc` 0 = bật tự chốt ở `mul`, 1 = tắt | **Không có**: client không đọc 1953 | NH:210-218; BD:585, 605 |
| 102 | `{mgs}` | Chat | `102` phát cả phòng | NH:220-226; CC:139-146 |
| 103 | `{eid}` | Khoe: 1, 2 = ô cược; 3 = hũ | Một dòng `102` (§5.7) | NH:228-234; BD:992-1000; JO:233-237 |
| 1969 | `{}` | Lịch sử chat, client hỏi sau mỗi `202` | `1969` | NH:236-241; CC:78-80 |
| 1960 | `{t:"BET"}` | Xếp hạng | `1960` | NH:243-249; RK:71-73 |
| 1954 | `{limit,skip}` | Lịch sử cược | `1954` | NH:251-258; HB:117-119 |
| 1963 | `{limit,skip}` | Lịch sử hũ | `1963` | NH:267-274; JH:186-188 |
| 1106 | `{L,S}` | Người trong phòng | `1106` | NH:276-283; UR:94-96 |

- `mul` là số thực hai chữ số thập phân: `Number("2.35")` (`r002/AviatorGamePlayBetAutoSetupPanel.ts:116-119`). Dải chọn 1,01–99,99 (HP:61-112; `r002/AviatorAutoSetUpScrollNumberItem.ts:76, 82`). Server đổi về phần trăm nguyên, ngoài dải ⇒ từ chối.
- Mức chip: 1K, 5K, 10K, 50K, 100K, 500K, 1M, 5M, 10M, 50M, cộng dồn (BT:206-242). "All in" gửi trọn số dư, không tròn (BT:265).
- Mỗi ô một lần trong một ván: sau `900` nút cược ẩn (BD:529).
- Đặt tự chốt ở hệ số đã qua: client gửi `1953` rồi `1952` liền nhau (BD:605). Server chốt ngay ở `1953`; `1952` đến sau, hoặc bấm đúp, **không được trả lời** vì `onTakeProfitSignal` sẽ vẽ thắng lần nữa (BD:537-560).

## 5. Khung xuống (`[5,{cmd,…}]`)

Tên ô chép đúng từng ký tự. Ô nào client đọc mà thiếu sẽ thành `undefined` hoặc ném lỗi; dòng "bắt buộc" là ô làm hỏng client nếu thiếu.

### 5.1 `202` — ảnh chụp phòng (CT:183-203; DM:233-249, 183-205)

| Ô | Nghĩa | Ghi chú |
|---|---|---|
| `gS` | Trạng thái | 3, 4, 5, 6 |
| `sid` | Số phiên | Hiện `#sid` |
| `rmT` | Mili giây còn lại | **Với `gS 4` là tới lúc bay**: client tự trừ 3 s (CT:192-193) |
| `T` | Số giây đã bay, số thực | Chỉ `gS 6`; thêm vào đồng hồ bay (GP:146) |
| `rs` | Hệ số hiện tại | Client gán, không vẽ |
| `cL` | Làn phượng 1..3 | Client dùng `cL−1`; `<0` thành 1 (CT:189-190) |
| `cji` | Lông vũ đã nhặt | `gS 6` (GP:147) |
| `gr` | **Bắt buộc** — mảng hệ số, cũ trước mới sau, tối đa 100 | Thiếu là lỗi (DM:242). Ván có hũ: hệ số + 100 |
| `r` | **Bắt buộc** — mảng cược `{uid,dn,b,eid,mul,wm}` | Thiếu là lỗi (DM:193). `mul`, `wm` âm ⇒ hiện `---` (UB:117-118) |
| `tb`, `twm`, `uC` | Tổng cược, tổng thắng, số người | `<=0` ⇒ hiện `---` (GPP:407-408) |
| `ruc` | Số người trong phòng | Tính số trang 1106 (DM:125-128; UR:109) |
| `ps` | Cược CÒN MỞ của mình `[{eid,v}]` | Đặt lại ô cược khi nối lại (CT:202, 225-233). Không gửi ô đã chốt |
| `gsr`, `tFS`, `tfb`, `tfjp`, `mz` | Tốc độ, mili giây các pha, nhạc | Tuỳ chọn (CT:197-200; DM:238) |
| `slat`, `mat`, `mhat`, `fcat` | Giây các hoạt cảnh | Tuỳ chọn (DM:234-237); server không gửi, giữ mặc định (CN:39-45) |

`202` xoá dữ liệu và đặt lại mọi ô, **kể cả cờ tự chốt** ở client (NH:324-327; GPP:388-394; BD:692-716). Server vẫn giữ `mul` của lệnh đã nhận.

### 5.2 Nhịp ván

| cmd | Thân | Khi nào | Nguồn |
|---|---|---|---|
| 904 | `{sid,mz}` | Mở ván | GP:175-177; GPP:402-404 |
| 912 | `{isR:0}` | Đóng cược, bắt đầu cất cánh | GP:158-161 |
| 914 | §6 | Trong chuyến bay | CT:205-216 |
| 907 | `{}` — client không đọc thân | Sau `914` nổ | GP:163-173; DM:255-262 |

### 5.3 Tiền của chính mình (chỉ gửi đúng người)

| cmd | Thân | Nguồn |
|---|---|---|
| 900 | `{eid,b,m}`: `b` tiền của ô, `m` số dư mới. `b <= 0` bị bỏ qua | CT:218-223; DM:147-151; BD:512 |
| 1952 | `{uid,dn,rs,wm,eid,m}`: `rs` hệ số chốt, `wm` tiền về (gồm vốn), `m` số dư **lúc gửi** (tự chốt đọc lại, không dùng số đã lưu: client ghi đè gold theo `m`) | CT:235-244; DM:153-157 |
| 100 | `{As:{gold,safe},id,dn,uid,a}`: `a` là chuỗi URL | DM:207-225 |

🔴 `DM.onTakeProfitSignal` ghi `gold = t.m` **không kiểm `uid`** (DM:153-157), `CT.onUpdateBetValueSignal` cũng vậy với `900`. Gửi nhầm `1952`/`900` cho người khác là ghi đè số dư họ thấy. Người khác chốt lời dùng `1955`.

### 5.4 Người khác

| cmd | Thân | Nguồn |
|---|---|---|
| 1955 | `{rt,wm}`: bong bóng tiền bay lên, không có tên | CT:246-251 |
| 902 | `{tb,twm,uC,r:[{uid,dn,b,eid,mul,wm}]}`: gộp theo `uid`+`eid`, sắp theo `b` | DM:163-166, 183-205; `r002/AviatorUserBetPanel.ts` |
| 901 | Client bỏ qua, thân rỗng (DM:159-161) ⇒ **không gửi** | |
| 1967 | `{ruc}` (cùng đường với 1105) | NH:382-390; DM:125-128 |

### 5.5 Trang truy vấn

| cmd | Thân | Nguồn |
|---|---|---|
| 1954 | `{count,items:[{sid,mul,wm,aM}]}`. `mul` = hệ số nổ của ván, `aM` = hệ số chốt. Client suy `bet = aM==0 ? -wm : round(wm/aM)` ⇒ **thua gửi `aM:0`, `wm:-cược`** | HB:92-115 |
| 1960 | `{d:[{r,dN,m}]}`: `dN` chữ N hoa; `r > 25` dừng | RK:60-69 |
| 1963 | `{count,items:[{jackpotValue,T,jackpotResult,sid,wns:[{wm,dn,bA}]}]}`; `wns` rỗng bị bỏ | JH:145-184 |
| 1106 | `{ps:[{dn,uid,m,a,r}]}`: `a` chuỗi (bị `.split("/")`), `r` số (bị `.toString()`) | UR:98-110; URI:99-110 |
| 1969 | `{d:[{dn,mgs}]}` | CC:82-98 |

### 5.6 Hệ thống

| cmd | Thân | Nguồn |
|---|---|---|
| 1 | `{mgs}`: chữ nổi trên màn hình | NH:358-360; `r001/AviatorFloatingMessage.ts:62` |
| 369 | `{}`: màn bảo trì, 6 s sau tự nối lại | NH:391-393; `r001/AviatorMaintain.ts:44, 57` |
| 207 | `{ba}`: số tiền hũ (đếm chạy lên) | NH:321-323; DM:227-231; GPP:378-386 |
| 908 | `{Jws:[{uid,jW}],ps:[{uid,m}]}`: tiền hũ của mình, số dư | CT:253-261; DM:168-181 |

### 5.7 Chat và khoe (`102 {dn,mgs}`) — CC:108-112; CI:234-271

| `mgs` | Client vẽ | Nguồn |
|---|---|---|
| Chữ thường | `dn: mgs` | CI:268 |
| Có ký tự `Ě` (U+011A): `"Ě <hệ số> <tiền>"` | `dn: khoe thắng x<hệ số> <tiền>` | CI:242-255 |
| Có ký tự `Ř` (U+0158): `"Ř <tiền>"` | `dn: khoe thắng Hũ <tiền>` | CI:256-267 |

Nghĩa của `103` **lấy từ nguồn**: nút "Khoe" hiện sau khi thắng (BD:557), gửi `{eid}`; server dựng dòng `Ě` từ **số đã lưu của chính lệnh đó** rồi phát như chat. `eid 3` là khoe hũ, dòng `Ř` (JO:233-237). Client có luật riêng: số dư ≥ 50.000 mới chat, từ dài hơn 8 ký tự bị chặn, 1 dòng/giây (CC:141-144). Server phải **chặn hai ký tự `Ě`, `Ř` trong chat thường**, nếu không ai cũng giả được dòng khoe.

## 6. Khung bay `914 {cL,aL,bId,aM,aId,sid}` (CT:205-216; GP:208-247)

| Ô | Nghĩa |
|---|---|
| `cL` | Làn phượng hiện tại, 1..3; client dùng `cL−1` |
| `aId` | Số làn dịch chuyển: làn đích = `cL−1+aId` (`r001/AviatorSpaceShip.ts`, `setLine`) ⇒ đích phải nằm trong 0..2 |
| `aL` | Làn của vật thể, 1..3 |
| `bId` | Loại sự kiện (CT:118-124): 1 lông vũ · 2 thiên thạch · **3 nổ** · 4 lông + thiên thạch cùng làn · **5 lao tới lông rồi nổ**; số khác chỉ đổi làn |
| `aM` | Hệ số tại khung này |
| `sid` | Số phiên |

- 🔴 **914 KHÔNG phải nhịp đếm hệ số.** Client tự vẽ hệ số bằng đồng hồ cục bộ (GP:256-282; GPP:493-517); `aM` chỉ dùng làm **hệ số cuối** khi dừng (GPP:399, 453) và vào lịch sử (DM:252, 258). Server gửi 914 khi có sự kiện, **không cần gửi theo tick**.
- Bay được nhận biết ở `914` đầu tiên ⇒ server phải gửi một `914` ngay lúc bắt đầu bay, `aM` = 1 (`bId` 0 nếu chưa có vật thể).
- Lông vũ: client đếm `bId 1` (GP:235), đủ **5** là hũ (JO:193-195; GP:165, 229). Không nổ hũ ⇒ server **không bao giờ** gửi quá 4 khung `bId 1` một ván.
- `bId 3` và `bId 5` mở ra hoạt cảnh chết. Hai loại này chỉ gửi **sau** khi ván đã nổ trong DB.
- `aM == 1000` làm client dừng hệ số (GP:155). Server tối đa 100 ⇒ không bao giờ xảy ra.

## 7. Hệ số

Công thức của client (HP:15-18), `t` giây bay, `GAME_SPEED` mặc định 0,058 (CT:106), đè bằng `gsr` (CT:197):

```
rate(t) = exp(GAME_SPEED × (1 − 0.0001·t) × t)
```

Client chặn hiện ở 100 (GPP:494-495; CN:57); ảnh hướng dẫn ghi "tối đa x100". Số bay với 0,058:

| Hệ số | 1,01 | 1,5 | 2 | 3 | 5 | 10 | 20 | 50 | 100 |
|---|---|---|---|---|---|---|---|---|---|
| Giây | 0,17 | 7,0 | 12,0 | 19,0 | 27,8 | 39,9 | 51,9 | 67,9 | 80,0 |

Trên dây hệ số là số thực hai chữ số (`1.05`) và client dùng `toFixed(2)`, `Math.round(bet × rate)` để **ước lượng** (BD:912-917). Tiền thật là `wm` của server.

## 8. Luật gốc từ ảnh hướng dẫn (`assets/aviator/sprites/big_sprites/message_huongdan.png`)

- "Người chơi sẽ theo dõi đường bay của Phụng và rút tiền trước khi Phụng chết bởi thiên thạch… Phụng bay càng xa thì hệ số càng lớn (tối đa **x100**)."
- Hai lần cược một ván: "Chọn để mở thêm lần cược thứ 2".
- "Giữ để tự động cược phiên sau"; "Khi đặt cược xong sẽ xuất hiện nút Auto rút tiền".
- **Điều kiện nổ hũ:** "Nếu trong phiên này Phụng nhặt đủ **5 Lông Vũ** thì tất cả người chơi tham gia đặt cược phiên đó sẽ nhận được phần thưởng Hũ."
- **Cách tính:** "Thưởng Hũ = Cược của bạn / Tổng cược × Số tiền hũ khi nổ."
- Client còn cho lệnh **chưa chốt** ở ván nổ hũ thắng theo hệ số cuối (BD:562-582: `betAmount × rate`), và nhãn lịch sử có nền hũ khi hệ số > 100 (`r007/AviatorSessionRateItemView.ts:82`; DM:259).

## 9. Lời từ chối (`{cmd:1,mgs}`) — chủ dự án duyệt chữ 2026-11-01

| Tình huống | Chữ |
|---|---|
| Cược ngoài pha nhận | "Đã hết thời gian đặt cược" |
| Thiếu tiền | "Số dư của bạn không đủ" (chữ của client, BT:245-258) |
| Dưới mức / vượt trần / ô đã cược | "Mức cược không hợp lệ" |
| `eid`, `mul` sai | "Dữ liệu không hợp lệ" |
| Chốt lời khi chưa bay | "Phụng chưa bay" |
| Chốt lời khi đã nổ | "Phụng đã chết" |
| Quá nhịp | "Thao tác quá nhanh, vui lòng thử lại." (chữ các game khác) |
| Ván bị huỷ | "Phiên bị huỷ, đã hoàn cược" |

Cả bộ `IZoneCommandRefusal` trả lời, không bao giờ im lặng với `900` và `1952`.

## 10. Khung không dùng

- `666` (NH:385-387): chỉ để gỡ lỗi khi URL có `SHOW_IT` (`r001/AviatorPingMessage.ts:29, 42`), đọc `aR, cR, r, sid`. **Không gửi**: một khung chẩn đoán là một đường lộ tiềm tàng.
- `901`: client bỏ qua. `1105`: không cần, đã có `1967`.

## 11. Vá client (nhánh `aviator/client`, chưa phát hành; ghi `VA-CLIENT.md` khi làm)

Một vá, cùng cách Rồng Hổ (`rongho/_restored_scripts/r000/RongHoNetworkHandler.ts:51-52`), ở `AviatorNetWorkHandler.init()` (NH:131):

```js
var n = ((globalThis as any).__EP?.url('ws_aviator') || l.DualWSURL.split("?")[0]);
n = n + "?token=" + l.wsToken;
```

Không đổi `endpoints.json`, không đổi Caddy (`/ws/*` đã về gamehost), không thêm khoá get-bid: `DualWSURL` đã được dựng theo origin. Kiểm: socket mở `/ws/dual?token=…`, không có yêu cầu tới `khong-cau-hinh.invalid`.

Vá #24 (2026-11-05, `VA-CLIENT.md`): khung nổ chốt nhãn hệ số ở `aM` của nó (`AviatorGamePlay.ts`, `AviatorGamePlayPanel.freezeRate`).

## 12. Hũ (bước 10, V203; `THIET-KE-AVIATOR.md` §17)

Server gửi gì, khi nào. Chỉ khi hũ chạy (`Jackpot__Games__506__Enabled` và đăng ký đóng); hũ tắt thì không có `207`, `908`, và `1963`
trả rỗng.

| Khung | Khi nào | Nội dung | Client |
|---|---|---|---|
| `207` | Sau `202` + `100` khi vào bàn (số người kể đã nói lần cuối); sau `907` mỗi ván | `{ba}` | DM:227-231; GPP:378-386 (chạy số 3 s, chờ 8 s sau một lần nổ) |
| `914 bId 1` × 5 | Ván nổ: 5 lông trong 7 khoảnh khắc đầu; ván thường tối đa 4 | như §6 | GP:229-240; JO:193-221 (client tự chạy hoạt cảnh hũ) |
| `202 cji`, `tfjp` | `cji` lông đã nhặt (đếm trên bầu trời ván nổ); `tfjp` 7.000 | | CT:191, 200; GP:143-147 |
| `907` | Như thường; ván nổ: nghỉ sau đó dài `tFS` + `tfjp` | | GP:163-173; BD:562-582 (lệnh chưa chốt hiện thắng ở hệ số cuối) |
| `908` | Ngay sau `907` của ván nổ | `{Jws:[{uid,jW}]}` mọi suất; thêm `ps:[{uid,m}]` chỉ cho đúng người thật có suất, số dư đọc sau quyết toán | CT:253-261; DM:168-181; JO:138-155 |
| `1963` | Trả lời `{limit,skip}` | Chỉ lần nổ của ván đã kết; `T` là mili giây; `jackpotResult` là điểm nổ (số thập phân); `wns` suất lớn trước | JH:145-188; JHI:96; JHD:103 |
| `gr` của `202` | Ván nổ đã kết: điểm nổ + 100 | | AviatorSessionRateItemView.ts:82; DM:259 |

- Lệnh trả vì ván nổ (`aviator_bet.jackpot`) không gửi `1952`/`1955`: client tự vẽ lúc `907`. `902` hiện chúng (và khách ảo chưa rút)
  thắng ở điểm nổ.
- `uid` trong `Jws`, `ps` là chuỗi, như danh sách cược; client so `==` lỏng (CT:256, DM:174).
- Không làm: `317` ở socket sảnh (biểu tượng hũ trên ô game), như mọi game hũ khác. Nhãn số dưới biểu tượng lấy từ `jackpot/all` lúc
  client khởi động (`BEConfigLoaderView.ts:462-473`, `FullScreenGameItemView.ts:180-186`; ô `ico_sunphung.prefab` có `gameID` 506): API trả
  dòng `{"gameId":506,"gameName":"506","betting":0,"balance":…}` với số hũ như game đã kể (`THIET-KE-AVIATOR.md` §17.4).
