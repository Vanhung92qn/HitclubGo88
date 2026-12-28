# Thiết kế: C5 8 bàn đời B (Hitclub, Go88) trên lõi Live chung

Ngày: 2026-12-15 · Trạng thái: HIỆN HÀNH — lead cổng DUYỆT hướng 15/12 (§8.1 câu chốt); C1–C4 viết được (lead gốc trả lời câu 2, có điều kiện). Việc 2 của làn Live đời B (`H:\giao-viec\hitgo-live-doi-b.md`).
Nối 8 bundle C5 của client đời B vào 8 bàn C5 đã chạy trên Sunwin (320, 321, 322, 323, 324, 327, 328, 435), cùng lớp tiền Live chung, ván
lấy qua relay như hôm nay. Gốc: [`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §4, §7. Mẫu: [`THIET-KE-LIVE-DOI-B.md`](THIET-KE-LIVE-DOI-B.md).

Mục lục: 1 Phạm vi và ranh giới · 2 Dây lấy từ client (G và H) · 3 Luật: theo ảnh hay đề xuất · 4 Đường tiền · 5 Chỗ rẽ phương ngữ ·
6 Migration · 7 Các bước C1–C8 · 8 Câu lead chốt · 9 Đính chính tài liệu

Viết tắt. Client (đường dẫn từ `assets/`): **G** = Go88 (`H:\out\go88_moi_PROJECT`), **H** = Hitclub (`H:\out\hitclub_PROJECT`). Tám bundle
**giống từng byte ở G và H** (md5 bằng nhau từng tệp, đo 15/12), nên mọi số dòng bundle dưới đây đúng cho cả hai: **XD**
`subgames/c5_xocdialivebigwin/scripts/T069/C5XocDiaLiveBigWinBuild.ts` · **TXJ** `subgames/c5_taixiujackpot/scripts/T069/C5TaiXiuJackpotBuild.ts` ·
**BC** `subgames/c5_baucua103/scripts/T069/C5BauCua103Build.ts` · **RH** `subgames/c5_rongho/scripts/T069/C5RongHoBuild.ts` · **RLT**
`subgames/c5_roulette/scripts/T069/C5RouletteBuild.ts` · **SBW** `subgames/c5_sicbobigwin/scripts/T069/C5SicboBigWinBuild.ts` · **BAC**
`subgames/c5_baccarat/scripts/T068/C5BaccaratBuild.ts` · **BAC2** `subgames/c5_baccarat2/scripts/T069/C5Baccarat2Build.ts`. Host (ghi G rồi H khi
dòng khác): **AD** `scripts/T067/C5GameAdapter.ts` (cùng dòng ở G và H) · **MCGH** G `scripts/T642/MessageCardGameHandler.ts`, H
`scripts/T643/MessageCardGameHandler.ts` · **GCM** `scripts/T606/GameConfigManager.ts` · **PXH** `scripts/T611/PopupXepHangGame.ts` · **LSC**
`scripts/T067/C5GameLSCView.ts` · **SLSC** `scripts/T075/SlotLSCView.ts` · **GD** `scripts/T063/GameDefine.ts` · **LVC**
`scripts/T589/LobbyViewController.ts` · **BS** `scripts/T070/BaseScene.ts`. Ta: **GH/** = `backend/src/Platform.GameHost/Games/` · **API/** =
`backend/src/Platform.Api/` · **IG/** = `backend/src/Platform.Infrastructure/Games/`.

## 1. Phạm vi và ranh giới

- **Làm**: 8 bàn C5 cho hai cổng đời B — socket game, socket chat, lịch sử cược và xếp hạng qua REST của cổng, khối `c5Config` trong hồ
  sơ, đường Caddy của cổng, vá host của client (qua làn Client). Bàn ↔ gid một–một, không thêm bàn: 320 Rồng Hổ · 321 Xóc Đĩa C5Live · 322
  Sicbo · 323 Bầu Cua · 324 Baccarat (hũ) · 327 Tài Xỉu JP · 328 Baccarat Long Bảo · 435 Roulette.
- **Không làm**: 329 (Xóc Đĩa JP — không có bundle ở cả G lẫn H); bàn mới; nguồn mới. Ván đã có trên DB của cổng: relay mang ván và vé
  video của cả 8 bàn (`IG/Live/Relay/LiveRelayGames.cs:37` = `IG/Live/LiveFakeFeed.cs:28`; vé video `IG/Live/Relay/LiveRelayApplier.cs:71`).
  Host của cổng đã đăng ký đủ 8 bàn (`GH/Live/LiveGameCatalog.cs:18-30`) — chỉ chưa có đường Caddy và chưa nói dây đời B.
- **Ranh giới với L5** (hũ 2305 / 2306 + `lRs`): không chung mã. L5 ở `GH/Live/GenerationB/**`, khung 10003 / 10004, bảng hũ mới; C5 ở
  `GH/Live/C5/**`, ghế của 8 bàn, REST đời B. Hũ của 324 và 327 dùng nguyên cơ chế hũ C5 đã có (mỗi database một quỹ, không dính hũ L5).
  Hai bên cùng sửa `API/Dialects/SimmsJson/SimmsJsonRest.History.cs` (thêm nhánh `game_id`) và có thể `SimmsJsonProfile.cs`: xung đột chỉ là
  thêm dòng, gộp bước nào trước cũng được.
- **Ranh giới với Sunwin**: ghế của 8 bàn là mã dùng chung với Sunwin. Plan giữ dây Sunwin **đúng từng byte**: chỗ khác nhau đi sau một
  interface chọn MỘT lần theo cổng (§5). Bằng chứng: bộ test C5 hiện có của Sunwin xanh nguyên, không sửa dòng nào (§7, mỗi bước).

## 2. Dây lấy từ client (G và H)

### 2.1 Host — chỗ G và H khác dòng

| Việc | G | H | Ghi chú |
|---|---|---|---|
| id bàn `lctp_*` | MCGH:198-205 | MCGH:196-203 | 8 id, có `TX_JACKPOT_LIVE_C5 = "lctp_sicbo_77782"`, `BACCARAT_LIVE_C5 = "lctp_baccarat_77778"` |
| nhận `c5Config` ⇒ `install` | GCM:1302-1307 | GCM:1322-1327 | có hồ sơ thì THAY HẲN FALLBACK, không trộn (AD:305-315) |
| `bet_history_url` | GCM:754 | GCM:746 | URL lịch sử dùng chung với mini game |
| `configLobby` | GCM:1256-1257 | GCM:1270-1271 | sảnh do server phát |
| dựng ô sảnh `lobbyInfo[].{id, sceneName}` | LVC:327-391 | LVC:378-420 | sảnh đóng gói `_frompack/configLobby_*.json` không có ô C5 nào |
| xếp hạng `requestRanking` | PXH:410-459 | PXH:412-461 | `urlRanking + top/ \| top-jp/ + gameId + /daily \| /weekly (+ /win)` |
| tên scene C5 | GD:138-144 | GD:139-145 | không có scene Tài Xỉu JP |
| ghi `user_token` | BS:562, 716 | BS:573, 727 | = `GamePlayManager.token` |

Cùng dòng ở G và H: AD:20-28 (khoá cấu hình), AD:29-47 (`C5_SCENES`: **thiếu `C5TaiXiuJackpotBuild`**), AD:49-134 (FALLBACK 6 khoá, host nhà
vận hành cũ, **thiếu `baccarat2`, `taixiujp`**), AD:177-196 (vào scene C5: đặt `gameID` = `lctp_*`, gọi `verifyToken`), AD:320-344
(`getLogin`: `user_token` của localStorage, rỗng thì `GamePlayManager.token`), AD:349-375 (lịch sử), AD:376-380 (xếp hạng); LSC:6-13, 43-53
(prefab lịch sử chọn theo chuỗi con `dragontiger, baccarat, baucua, sicbo, xocdia, roulette` ⇒ TXJ dùng prefab Sicbo, BAC2 dùng prefab
Long Bảo); SLSC:57-76, 111-123 (GET `bet_history_url/?from=&size=&game_id=<lctp_*>`, đọc `data`, `total`, từng `_source`).

### 2.2 Socket game — khung chung (XD:1352-1531, cùng nội dung ở cả 8 bundle)

- URL: `wsGame` thay `{{token}}`, `{{tableId}}` rồi nối `&gameId=<lctp_*>` (XD:7251-7261; BC:8684-8694; RH:9750-9760; RLT:10403-10413;
  SBW:10356-10366; BAC/BAC2:7460-7470). Dựng lại ở mỗi lần nối lại (XD:1443). `sendObj` chèn `gameId` vào MỌI lệnh lên (XD:7268-7271).
- Token: `doGetToken` = `getLogin().token` của host (XD:7150-7161; BC:8583-8594; RH:9649-9660; RLT:10302-10313; SBW:10179-10190; BAC/BAC2:
  7359-7370) = **chữ ký socket `sg_…`** của đăng nhập đời B (`API/Dialects/SimmsJson/SimmsJsonWireModels.cs:41, 47`), KHÔNG phải access token.
- Canh: TICK 5 s, im 30 s ⇒ nối lại, tối đa 30 lần, lùi `min(5·2^n, 10)` s (XD:1352-1356, 1504-1530). Không ping trên socket game.
  BC, RH thêm: không có 101 quá 2 s ⇒ nối lại (BC:9858, RH:10831); SBW quá 12 s (SBW:10584, 11630); SBW đòi 100 trong 4 s (SBW:10462-10492).
- 198 = phiên hết: đọc lại token (`doGetToken`, chỉ đọc lại `getLogin`, không xin host cấp mới), đóng, canh mở lại; quá 3 lần ⇒ dừng + "Phiên
  đăng nhập hết hạn. Vui lòng tải lại trang." (XD:7280, 7321-7329). 199 = thôi nối: XD dừng im (XD:7330-7332); BC / RH / SBW dừng + "Bạn đã
  đăng xuất khỏi bàn."; TXJ dừng nếu chưa đếm 198 (TXJ:7369); RLT nối lại 2 lần rồi dừng (RLT:10545-10552).
- Chế độ thật hay demo: thật chỉ khi host có cấu hình của `cfgKey` VÀ token khác rỗng (`_tryConnectReal`: XD:10305-10335, TXJ:9946-9958,
  BC:9937-9964, RH:10901-10938, RLT:12753-12770, SBW:11710-11737, BAC:10739-10753, BAC2:11781-11798); vàng thật chỉ khi host có cấu hình
  `baccarat` / `bauCua` / `rongHo` (XD:1205-1218, cả 8 bundle). ⇒ Thiếu khoá `baccarat2` / `taixiujp` trong `c5Config` thì BAC2 / TXJ luôn demo.
- Số dư: chỉ ghi qua `setGoldFromServer` khi `balance` là số (vd. RH:10967, 11147-11150); không bundle nào tự hỏi số dư.

### 2.3 Socket game — mã server theo bundle (không bundle nào có `case 1`)

| Bundle | Gid | Nhận số dư | Từ chối cược | Ghi chú |
|---|---|---|---|---|
| XD 7286-7337 | 321 | 100, 101, 104, 102/103 | 408 / 409 / 416 ⇒ bỏ cược chờ + `message` (mặc định 409 "Đã ngừng cược"); 413 ⇒ thiếu tiền (có cược chờ) hoặc thiếu tiền tip | **không `default`**: 406, 401-407, 410-412, 414, 415, 417 im; 400 ⇒ hiện `message` (7313-7315) |
| TXJ 7340-7389 | 327 | 100, 101, 104, 102/103 | bảng chữ của bundle THẮNG `message` (7295-7313): 406 hết tiền, 407 quá mức, 408 số tiền sai, 409 chờ ván sau, 416 khuyến mãi; tập bỏ cược {402, 405-409, 416} (7314); 412 / 413 tip hỏng | 🔴 {401, 403, 411, 414, 415} = thôi nối + báo lỗi nặng (7323) |
| BC 8765-8806 | 323 | 100, 102 | 409 ⇒ "Phiên mới chưa bắt đầu" một lần mỗi ván; 408 / 416 ⇒ bỏ cược chờ + `message`; 413 như XD | `default ≥ 400` ⇒ bỏ cược chờ + "`message` (mã)" (8801-8809) |
| RH 9832-9875 | 320 | 100, 102 | như BC | như BC (9870-9878); 111 đổi hộp bài |
| RLT 10484-10577 | 435 | 100, 101, 104, 102/103 | chữ CỐ ĐỊNH, bỏ `message`: 409 chờ phiên sau, 405 / 408 cược không hợp lệ, 407 quá mức, 416 khuyến mãi, 402 "Giao dịch không thành công"; 406 / 413 thiếu tiền | không `default`; 401 / 411 / 414 / 415 dừng hẳn |
| SBW 10513-10569 | 322 | 100, 102 | bảng `SICBW_ERR_TEXT` (10431-10449) rồi `message` + "(mã)": 402 / 405 / 407 / 408 / 416 bỏ cược chờ; 409 "Phiên mới chưa bắt đầu"; 406 thiếu tiền | `default ≥ 400` bỏ cược chờ; 401 / 414 / 415 dừng |
| BAC 7495-7552 | 328 | 100, 101, 104, 102/103 | như XD | `default ≥ 400` (7548-7555) |
| BAC2 7519-7586 | 324 | 100, 101, 104, 102/103 | như XD, nhưng 🔴 407 = "Thao tác quá nhanh" (7563); 406 / 413 thiếu tiền, bỏ `message` | `default ≥ 400` (7582-7583); 117 / 118 lịch sử hũ |

Hôm nay ta từ chối bằng `code 1` (8 bàn; 322, 324, 328 thêm 406) — mọi bundle bỏ qua `code 1` ⇒ cược bị từ chối nằm treo trên bàn, không
lời nào. Bàn nhận số dư ở 100 cả 8; ta chỉ gửi `balance` ở 321, 323, 435 (đo bằng `grep` theo ghế, DOI-CHIEU §4.2). Từ C3, đời B từ
chối theo bảng §2.6; từ C4, đời B gửi số dư ở cả 8 bàn (§2.7); Sunwin như cũ.

### 2.4 Socket chat (cả 8 bundle, khung chung 1652-1849)

`urlSocketChat` thay `{{token}}`, `{{tableId}}` (1667-1671): `…/chatroom?access_token={{token}}&room_id=<tiền tố>_{{tableId}}` — tiền tố phòng
nằm trong mẫu URL, không có khoá riêng. Mở ⇒ `{type:"FRONT_ROOM_DATA"}`; có `BACK_ROOM_DATA` rồi mới gửi `{type:"PING"}` mỗi 15 s
(1653, 1692-1701, 1811-1816). `PONG` chỉ tăng bộ đếm (1718-1719); khung nào tới cũng làm mới mốc im — ngưỡng 30 s của canh chung (1485-1489,
1509). Ta gửi `{"type":"PONG"}` mỗi 30 s và bỏ PING (`GH/Live/C5/C5ChatSocket.cs:41, 46, 168-182, 268`) — sát ngưỡng. Từ C5, đời B
đáp mỗi PING và xác thực bằng chữ ký (§2.8); Sunwin như cũ.

### 2.5 Lịch sử, xếp hạng, sảnh

- Lịch sử: mỗi dòng `_source` đọc `id`, `created_time_ts`, `game_winlost`, `game_stake`, `game_ticket_status`, `game_your_bet`,
  `current_result` (script ô `scripts/T066/C5{BaccaratLongBao,BauCua,RongHo,Roulette,SicboBigWin,XocDiaBigWin}BetHistoryItem.ts`, cùng nội dung
  G và H). Chữ của `game_your_bet` / `current_result` mỗi ô một kiểu ⇒ đọc từng tệp trước khi viết (như ô Live ở L4d). Lịch sử chung
  (`T625/LSCAllItem.ts:83, 184-191, 452-480` ở G; `T626` cùng dòng ở H) dựng chi tiết C5 theo `game_id`; TXJ hiện nguyên `game_your_bet`.
- Xếp hạng: cả 8 id đi nhánh "chọn loại" (PXH:362 G / :364 H): Tổng thắng `top/<id>/<daily|weekly>/win`, hũ `top-jp/<id>/<daily|weekly>`.
- Sảnh: không có ô C5 nào trong sảnh đóng gói; ô là `configLobby.lobbyInfo[]` của server (hồ sơ hôm nay phát `configLobby: {}` ⇒ client dùng
  sảnh đóng gói). Đồng hồ hũ ở sảnh: chỉ `lctp_baccarat_77778` ↔ khoá `BCR_BIGWIN_JP_GRAND` (`T588/JackpotConfigManager.ts:158-161`, G và H).

### 2.6 Từ chối đời B — bảng đã làm (C3, 15/12)

Một hàm tra theo KIỂU cho từng bundle (`SimmsJsonC5Dialect.CodeOf(C5Bundle, C5Refusal)`, GH/`Live/C5/SimmsJsonC5Dialect.cs`). Ghế gọi
`C5LiveSocket.Refuse(kiểu, khung Sunwin của nó)`: host Sunwin gửi nguyên khung đó (`SunwinC5Dialect.Refusal`, byte không đổi); host đời B gửi
`{code}` theo bảng, cộng `message` = chữ của khung Sunwin khi khung có chữ. Kiểu = mọi giá trị `LiveBetRefusal`, `LiveTipRefusal`, cộng admin
cấm cược / tip và hệ thống bận cược / tip (`C5Refused`).

| Kiểu | TXJ, SBW, RLT | XD, BC, RH, BAC | BAC2 |
|---|---|---|---|
| Đóng cược (`RoundClosed`, kể cả chưa có ván mở) | 409 | 409 | 409 |
| Thiếu tiền cược | 406 | 413 | 406 |
| Quá mức cửa / ván | 407 | 408 + chữ | 408 + chữ |
| Lệnh hỏng, cửa lạ, dưới mức, không chẵn đơn vị, cửa loại trừ | 405 | 408 + chữ | 408 + chữ |
| Đăng nhập đã hết (`SessionEnded`), admin cấm, bận | 402 | 408 + chữ | 408 + chữ |
| Tip thiếu tiền | 413 | 413 | 413 |
| Tip hỏng khác, admin cấm tip, bận | 412 | 400 + chữ | 400 + chữ |

Không ô nào ra 1 (không bundle nào có `case 1`), 401, 403, 411, 414, 415; BAC2 không bao giờ 407 ("Thao tác quá nhanh", BAC2:7563).

- `SessionEnded` vào nhóm cấm / bận, KHÔNG 415: TXJ coi {401, 403, 411, 414, 415} là lỗi nặng (tập `ot`, TXJ:7323-7329) ⇒ thôi nối và
  `onTxljpFatal` (TXJ:7379-7381); RLT / SBW cũng dừng ở 401 / 414 / 415. Socket có đăng nhập đã hết vẫn bị đóng bằng khung 199 của C1
  (`IC5Dialect.LoginEndedFrame`); lời từ chối lệnh không thay chỗ đó.
- Tip 400 + chữ: 400 HIỆN `message` ở XD (7313-7315), BC (8788-8789), RH (9857-9858), BAC (7521-7522), BAC2 (7545-7546). Khung tip hỏng / bận
  của RH Sunwin (412) không có chữ ⇒ đời B gửi `{code:400}` trơn, bundle hiện chữ mặc định "Lỗi máy chủ. Vui lòng thử lại.".
- RLT "tối đa 32 số" (khung Sunwin `BetLimitReached`, 407) = quá mức ván ⇒ 407; RLT hiện chữ cố định của nó, bỏ `message` (§2.3).
- Huỷ ván Sicbo (lead cổng chọn B có điều kiện, 15/12): khung báo huỷ / hoàn của ghế Sicbo không phải lời từ chối. Sunwin: nguyên khung
  `{code:406, message:"Ván #N đã bị huỷ, tiền cược đã được hoàn"}` rồi 103 rỗng (GH/`Sicbo/Live/SicboLiveSeat.cs`, `VoidedWords`). Đời B
  không được gửi 406: SBW đọc 406 là thiếu tiền (10555-10556), chữ bảng `SICBW_ERR_TEXT` thắng `message` (10570-10573) ⇒ hiện "Bạn không đủ
  số dư" (10438). SBW không có đường riêng cho huỷ / hoàn (không chữ nào; ô `refund` / `myRefund` chỉ ở hoạt cảnh trả chip 6017-6022, 6126,
  6170). Đời B gửi `{code:418, message:<chữ đó>}` (`IC5Dialect.RoundVoided`, `SimmsJsonC5Dialect.RoundVoidedCode`) rồi 103 rỗng; SBW hiện
  "Ván #N đã bị huỷ, tiền cược đã được hoàn (418)". Bốn điều kiện của lead, đo trên SBW:
  1. Không đổi số dư phía client: nhánh `default` (10564-10565) chỉ gọi `onSicbwBetRejected` (11973-11976) = `showMessage` (một toast,
     12244-12248) + `_rollbackPendingBet` (11986-11993, chỉ sửa mảng `_pendingBets`). Không chạm `UserInfo.gold`, không gọi `_updateBalance`;
     nhãn số dư (`C5BalanceView`) đọc `UserInfo.gold`; `pendingTotal` chỉ dùng để xét đủ tiền cược lại / gấp đôi (3336-3342) và cược mới (11281).
  2. Không đóng socket, không thôi nối, không chặn cược sau: `stopReconnect` / `closeWS` chỉ ở 401 / 414 / 415 (10545-10548), 198 (10560-10561)
     và 199 (10562-10563); `onSicbwBetRejected` không đặt cờ nào (khác `onSicbwBetClosed` đặt `_closedToasted`, 11966-11972).
  3. "Bỏ cược chờ" chỉ dọn chip CHƯA được xác nhận: `_rollbackPendingBet` bỏ nhóm cược chờ đầu tiên (một `gid`) khỏi `_pendingBets` — cược đã
     gửi mà chưa có 103 (`_queueBet` 11381-11388; 103 gỡ cược đã xác nhận ở `_reconcilePending` 11930-11953). Chip đã xác nhận (`_myBets`) do 103
     rỗng theo sau dọn: `onSicbwBetAccepted` gán `_myBets` = cược server (11954-11957).
  4. 418 không nằm trong `SICBW_ERR_TEXT` (400-416) và không có `case` nào: mã có tên của bundle (`CmdSicbwWs`, 10395-10430) là 100-111,
     198-201, 400-417; các `case` của switch (10524-10563): 100, 101, 104, 102, 103, 111, 409, 400, 403, 404, 410, 411, 417, 401, 414, 415,
     402, 405, 407, 408, 416, 406, 412, 413, 198, 199. 417 (gợi ý ban đầu) là `ERR_NO_CONNECTOR`, có `case` riêng ⇒ không dùng. 418 = mã nhỏ
     nhất ≥ 400 sau dải có tên; mọi mã từ 418 trở lên đi cùng một đường.

Bài: `C5DialectRefusalTests` (mọi kiểu × 8 bundle; bảng duyệt; 8 id `lctp_*` ↔ 8 bundle; chữ), `SocketGatewayTests`
`A_generation_b_page_of_each_c5_table_is_refused_in_its_bundles_own_codes_never_in_sunwins_1` (đi thật 8 bàn trên PG: chưa có ván ⇒ 409,
dưới mức ⇒ 405 / 408 + chữ, thiếu tiền ⇒ 406 / 413; số dư không đổi, không giao dịch),
`A_generation_b_sicbo_page_is_told_a_voided_round_in_418_with_its_words_never_in_406` (đi thật 322: cược, huỷ ván ⇒ 418 + chữ, không 406, rồi
103 rỗng; tiền về). Byte Sunwin: `C5SunwinRefusalFramesTests` (khung của 8 ghế × mọi kiểu và khung huỷ ván Sicbo, ghi TRƯỚC C3, trùng sau),
bài Sunwin của `C5DialectRefusalTests` (dialect Sunwin trả đúng khung ghế dựng), và bài Sicbo Sunwin có sẵn (`SocketGatewayTests.SicboLive`:
huỷ ván ⇒ 406 + chữ).

### 2.7 Số dư và `roundId` đời B — đã làm (C4, 15/12)

Chỗ rẽ: `IC5Dialect.ExtrasOf(id trang)` ⇒ `C5Extras(Balance, RoundId)` = trang đọc gì NGOÀI các khung ghế dựng cho Sunwin. Sunwin:
`C5Extras.None` ở mọi bàn ⇒ ghế không thêm gì, byte Sunwin không đổi. Đời B (`SimmsJsonC5Dialect.ExtrasOf(C5Bundle)`): `Balance` ở cả 8
bundle; `RoundId` ở XD, TXJ, BC. Ghế hỏi `C5LiveSocket.Extras` (trang đọc gì), không hỏi cổng nào.

| Bàn | `balance` trong 100 | 102 sau cược / tip nhận | 102 sau 104 của ván có tiền | `roundId` ở 100 / 101 / 104 |
|---|---|---|---|---|
| 320 RH | mới, đời B | mới (cược, tip) | mới | có sẵn mọi cổng (`RongHoLiveFrames.RoundIdOf`) |
| 321 XD | có sẵn mọi cổng | có sẵn | có sẵn | mới, đời B |
| 322 SBW | mới | mới (cược; tip: sau 103 rỗng) | mới; ván huỷ: sau 418 + 103 rỗng | có sẵn |
| 323 BC | có sẵn | có sẵn | có sẵn | mới |
| 324 BAC2 | mới | mới (cược; bàn không tip) | mới, cả ván huỷ | có sẵn |
| 327 TXJ | mới | mới (cược, tip) | mới, cả ván huỷ | mới |
| 328 BAC | mới | mới (cược; bàn không tip) | mới, cả ván huỷ | có sẵn |
| 435 RLT | có sẵn | có sẵn | có sẵn | có sẵn |

Bundle đọc `balance` (số) ở 100 và 102: RH 10966-10967, 11146-11148 (case 9849-9850); SBW 11754-11755, 11925-11927 (case 10530-10531); BAC
11582-11588, 11753 (case 7514-7516); BAC2 12765-12771, 12953 (case 7538-7540); TXJ 10744-10746, 10899-10902 (case 7358-7360). Bundle nào cũng
chỉ ghi qua `setGoldFromServer` (§2.2). TXJ / BC đóng băng nhãn số dư lúc có kết quả rồi mới vẽ số mới (`C5BalanceView.freeze` / `expect` /
`release`, TXJ:3319-3370; BC:10253-10254) ⇒ 102 ngay sau 104 khớp hoạt cảnh.

**`roundId` = số ván Dealer, dạng chuỗi** — lead cổng đồng ý 15/12, **lệch khỏi đề xuất §8 câu 6** ("id ván của ta"). Lý do: (1) mọi trang của
một bàn thấy cùng một ván Dealer, kể cả khi ta không mở ván cược nào (cổng đóng, chưa có ván của ta) — id ván của ta không có ở đó; (2) cùng
cách các ghế khác đã gửi (`RongHoLiveFrames.RoundIdOf` = số ván dạng chuỗi; SBW, BAC, BAC2, RLT gửi `roundId` sẵn); (3) không lộ id dòng DB.
Vì sao cần: XD / TXJ / BC dọn cửa khi `roundId` đổi (XD:11114, 11154-11158; TXJ:10747, 10794-10795; BC:10026-10027) và khử trùng kết quả
bằng `roundId || result` (XD:11228; TXJ:10876-10877; BC:10248-10252) — thiếu `roundId` thì hai ván liền nhau cùng kết quả, ván sau KHÔNG hiện.
Không bao giờ hai ván liền nhau cùng giá trị — không thấy số quay vòng hay về 0, bằng chứng: số là `roundNumber` của upstream
(IG/`Live/C5/C5FeedClient.cs:212`); khoá `game.live_round` là (game, số ván) và lệnh mở chỉ cập nhật dòng còn `phase = 1`
(IG/`Live/LiveRoundStore.cs:203-215`) ⇒ một số lặp lại đã làm hỏng đường tiền (ván mới không mở được) từ trước; shoe mới KHÔNG về 0
(`docs/HOP-DONG-BACCARAT-LONG-BAO.md:122`: 242738 → 242739); ván kế = số ván + 1 (`docs/HOP-DONG-RONG-HO-LIVE.md:175`). Số 0 (bàn chưa có ván
Dealer) không gửi: bundle coi mọi chuỗi khác rỗng là một ván, kể cả "0".

Điều kiện tiền của lead cổng (`CLAUDE.md` luật 12, 19, 20):
- 102 sau cược / tip = `LiveBetAnswer.Balance` / `LiveTipAnswer.Balance`: đọc có khoá TRONG giao dịch của chính khoản tiền, gửi sau `COMMIT`.
  Câu trả lời đọc lại ngoài giao dịch đó (null) ⇒ không 102 (`C5LiveSocket.TellBalanceIfAny`).
- 102 sau 104: đọc SAU khi quyết toán / hoàn tiền của ván đã `COMMIT` — ghế chỉ hiện kết quả khi ván của ta đã `Settled` / `Voided` (RH:
  `RongHoLiveFrames.SceneOf`, :98; SBW: `TellFinishAsync` đọc `Settled`; BAC, BAC2, TXJ: cổng `Settled` / `Voided` của `TellFinishAsync` /
  `TellWinAsync`; SBW huỷ ván: `RefundedAsync` sau khi đọc `Voided`). Chỉ cho người có tiền ở ván (`LivePlayerStanding.Stake > 0`).
- Đọc hỏng ⇒ không 102, không số 0, không số cũ (`C5Balance.ReadAsync` trả null); cảnh báo qua `Failed` của ghế (`<Game>.Log.ReadFailed`:
  tên game + id người chơi, không token, có hãm tần suất). 102 kế tiếp hoặc 100 lần mở sau sẽ báo số dư.
- 100 khi đọc số dư hỏng: CHƯA gửi; lần kể sau (≤ 1 s, nhịp tim `C5LiveSocket`) đọc lại — như ghế đã làm khi đọc cược của người chơi hỏng.
  Trong lúc đó client: `isConnected()` sai khi còn `isWaitHandShake` (XD:1410-1412, đặt ở 1467; khung chung cả 8 bundle) ⇒ không gửi cược;
  socket mở mà im 30 s ⇒ nối lại (XD:1352-1356, 1504-1529); SBW đòi 100 trong `HANDSHAKE_TIMEOUT` rồi tự nối lại (SBW:10462-10470). Ghế RH
  gửi 101 `waiting` trong lúc chờ (không 100) — RH chỉ bỏ `isWaitHandShake` ở 100 (RH:9843-9844), 101 giữ socket khỏi bị coi là im.

Bài: `C5DialectExtrasTests` (Sunwin: không gì ở 8 bàn; đời B: bảng trên theo từng id `lctp_*`, id lạ ⇒ ném lỗi; đọc hỏng ⇒ null, không 0).
`SocketGatewayTests` (PG thật, đi thật): `A_generation_b_page_of_five_c5_tables_is_told_its_balance_in_100_and_after_a_bet_a_tip_and_a_round_it_won_as_the_ledger_has_it`
(320, 322, 324, 327, 328: 100, 102 ngay sau 103, 102 sau tip, 102 ngay sau 104 của ván thắng — mỗi số = số dư DB lúc đọc khung),
`A_generation_b_page_of_xoc_dia_bau_cua_and_tai_xiu_jp_is_told_the_dealer_rounds_number_as_its_round_id` (321, 323, 327: 100 / 101 / 104 mang
số ván; ván kế mang số kế), `A_sunwin_page_of_the_c5_tables_is_told_no_balance_and_no_round_id_its_seat_did_not_tell_before` (Sunwin, 7 bàn:
không `balance` ở 100 và không 102 sau cược / sau 104 ở 5 bàn; không `roundId` ở 100 / 101 / 104 của 321 / 323 / 327),
`A_generation_b_rong_ho_page_is_told_no_balance_it_could_not_read_and_a_won_balance_only_after_the_settlement_commits` (320: `ledger.account`
bị khoá ⇒ 101 `waiting`, không 100; nhả ⇒ 100 có số dư; giữ dòng `game.live_bet_round` ⇒ quyết toán chờ trong khi bàn đã có kết
quả Dealer; mọi khung tới hết 3 s sau đó: không 104, không 102; nhả ⇒ 104 rồi 102 = số dư sau quyết toán), và bài huỷ ván Sicbo của C3 thêm
102 sau 103 rỗng.

### 2.8 Chat đời B — đã làm (C5, C5b; 15/12)

Chỗ rẽ: socket chat đọc `access_token` qua `IC5Dialect.AdmitAsync` — đúng cái socket game dùng (`C5LiveHosting.ServeChatAsync`): Sunwin =
vé agent (`SunwinC5Dialect`, như cũ), đời B = chữ ký `sg_` (D7). Không ai trên dây đó (rỗng, chuỗi lạ, vé của dây kia, chữ ký của đăng
nhập đã hết) ⇒ 401 trước khi nâng cấp, không gửi khung nào; đọc DB hỏng ⇒ 503 như cũ. Trang đời B bị 401 thì canh chung nối lại có lùi dần,
30 lần rồi báo "Mất kết nối trò chuyện" (XD:1504-1529, 1678-1686); socket game của nó đã nhận 198 / 199. Bộ đọc vé riêng của chat bỏ đi.

`IC5Dialect.AnswersChatPing` (D8): Sunwin `false` — PING bị bỏ như cũ; đời B `true` — mỗi `{"type":"PING"}` được đáp ngay
`{"type":"PONG"}` (`C5ChatSocket`, tham số `answersPing`, mặc định `false`), nhịp PONG 30 s giữ nguyên. Lý do: trang ping mỗi 15 s khi đã có
`BACK_ROOM_DATA` (XD:1653, 1692-1701, 1811-1816) và nối lại socket im quá 30 s, soát mỗi 5 s (1352-1356, 1485-1489, 1504-1529) — chỉ PONG
30 s là sát ngưỡng; đáp từng PING giữ khoảng im ≤ 15 s. PING tính vào hạn mức khung của socket (20 + 1 mỗi 250 ms) như mọi khung — một PING
mỗi 15 s không chạm.

C5b (lead cổng chốt 15/12: (a) `memberId`, (c) `minBalance`, (d) BACK_ERROR theo loại; chỉ phía đời B, qua dialect; Sunwin giữ nguyên byte;
(b) `createdAt` / `uuid` để sau). Khung chat của Sunwin chỉ có `senderFullName`, `type`, `message`. Chat của cả 8 bundle đời B là cùng một lớp
(XD:1652-1849) và đọc thêm ba thứ, nay ta gửi qua `IC5Dialect.ChatExtras` → `C5ChatExtras(Members, LeastBalance, RefusalKinds)`. Sunwin là
`None`; đời B bật cả ba:
- **(a) `memberId`**:
  - Trong `BACK_ROOM_DATA` là id của chính trang (XD:2699-2700). Trong từng dòng là id người nói (`_toMsg`, XD:3148; dùng cho lịch sử, dòng chat
    và tip). Dòng có `mid` trùng `_myMemberId` được tô màu "của tôi" (XD:3004-3006).
  - Giá trị là id người chơi dạng chữ, như `uid` của đăng nhập (cmd 100) và `uid` của dòng xếp hạng đời B.
  - Dòng của bot (không có người chơi) không mang `memberId`, nên không trang nào nhận nhầm là của mình.
  - Để có id, `LivestreamChatLine` thêm `PlayerId` (`init`, null cho dòng của host). Kho (`LivestreamChatStore`) đọc thêm `c.player_id` (cột
    `NOT NULL` từ V386; dòng tip ghi trong giao dịch của tip). Không có migration.
- **(c) `minBalance`** trong `BACK_ROOM_DATA` = `LivestreamChatRules.LeastBalance` của phòng (50 001 ở cả 8 bàn), đúng mức mà
  `LivestreamChat.SayAsync` dùng để từ chối (`Gold < LeastBalance`). Trang lấy nó thay `balanceRequiredToChat` (XD:1723, 1774-1789) và tự chặn
  bằng `UserInfo.gold < balanceRequiredToChat` (XD:1823): cùng phép so sánh, nên trang và server không bao giờ lệch nhau.
  - Còn hai chỗ lệch nhỏ:
    - Chữ trên trang là "Số dư của bạn phải trên 50,001 để chat" (XD:1794), trong khi 50 001 đã được chat.
    - Hồ sơ `c5Config` (C7a) vẫn gửi `BalanceToChat` 50 000, chỉ dùng tới lúc `BACK_ROOM_DATA` về.
  - Phòng không ai đăng ký (trang câm) vẫn nhận `RoomFrame` như cũ, không có hai trường này.
- **(d) BACK_ERROR theo loại** (XD:1631-1645, 1790-1806). Trang in câu của chính nó theo `body.type`, không đọc `body.message`:
  - hết lượt dòng của phòng (`LivestreamChat.LineBudget`: 3 dòng liền, rồi 1 mỗi 2 s, theo người chơi) ⇒ `RATE_LIMIT_EXCEEDED`. Câu của
    trang là "thử lại sau 30s", dài hơn mức 2 s thật;
  - bị admin cấm chat ⇒ `USER_BLOCKED`. Chat C5 đọc lệnh cấm của đợt B3 (`docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md` §5) qua
    `PlayerRestrictions.ChatRefusal`, trước mọi luật. Lúc không đọc được lệnh cấm quá 10 s, server đóng (cũng là `Banned`), nên trang cũng
    báo "bị cấm trò chuyện". Vì trang không đọc `message`, ta gửi câu cố định `IdentityMessages.ChatBanned` chứ không gửi `BannedWords`
    (hạn cấm) như ba chat Live kia;
  - quá dài / từ quá dài ⇒ `MESSAGE_LENGTH_EXCEEDED` như cũ; thiếu số dư ⇒ `INSUFFICIENT_BALANCE` như cũ;
  - dòng rỗng, không có phòng, đọc DB hỏng ⇒ không gửi gì, như cũ (bundle có `CHAT_SERVER_ERROR`, nhưng lead không yêu cầu, không thêm);
  - ngân sách khung của socket (20 + 1 mỗi 250 ms) hết thì socket vẫn bị đóng như mọi socket, không phải BACK_ERROR.
- **Sunwin**: `ChatExtras` = `None` ⇒ cả ba hàm dựng khung (`FrameOf`, `RoomFrameOf`, `ErrorFrameOf`) ra đúng byte cũ. Lệnh cấm chat vẫn không
  gửi gì; chat nhanh vẫn là `MESSAGE_LENGTH_EXCEEDED`.

Bài: `C5ChatSocketPingTests` (`answersPing`: hai PING ⇒ hai PONG không cần qua giờ, rồi PONG 30 s; mặc định: PING rồi `FRONT_ROOM_DATA` ⇒
khung đầu là phòng). `SocketGatewayTests` (PG thật, đi thật):
`A_generation_b_c5_chat_opens_with_the_signature_answers_each_ping_and_refuses_any_other_token_with_401` (chữ ký ⇒ `BACK_ROOM_DATA`; hai PING ⇒
hai PONG; rỗng, chuỗi lạ, vé agent của đăng nhập còn sống, chữ ký đã đăng xuất ⇒ 401),
`A_sunwin_c5_chat_drops_its_ping_and_refuses_a_generation_b_signature_with_401`. C5b: `C5ChatExtrasTests` (13 bài, không DB: giá trị
`ChatExtras` của hai dialect; byte đúng của dòng, tip, dòng bot và `BACK_ROOM_DATA` đời B; khung Sunwin không đổi với `null` và `None`;
từng loại từ chối ở hai dây) và
`A_generation_b_c5_chat_tells_who_said_each_line_the_rooms_least_balance_and_a_ban_or_a_flood_by_its_kind` (PG thật, ba trang: `memberId` +
`minBalance` 50001 trong `BACK_ROOM_DATA`, dòng và tip mang `memberId` tới hai trang đang mở, lịch sử của trang thứ ba, dòng bot không có `memberId`,
từ quá dài ⇒ `MESSAGE_LENGTH_EXCEEDED`, lệnh cấm thật trong `identity.player_restriction` ⇒ `USER_BLOCKED` và không ghi dòng nào, sáu dòng
liền ⇒ `RATE_LIMIT_EXCEEDED`). Bài Sunwin có sẵn (`C5ChatSocketTests`,
`A_c5_ticket_that_stands_for_nobody_is_told_400_anonymous_and_closed_and_a_game_not_served_is_404`) không sửa dòng nào.

### 2.9 Lịch sử và xếp hạng đời B — C6 (lead cổng chốt 6 câu 15/12; C6a lịch sử, C6b xếp hạng, C6c tip đã làm)

**Ô lịch sử đọc gì** (T066, cùng nội dung G và H; LSCAll `T625/LSCAllItem.ts:83, 184-191, 448-482` gọi cùng các hàm `buildDetailC5*` theo
`game_id`):
- MỘT cửa mỗi dòng: `Cược: <cửa>` (XD:182, BC:40, RLT:12 `[^;\n]+`; SBW:67, BAC:153 `[^;.]+`; RH:125, 160 `[^;]+`), chi tiết in "Đặt
  <cửa>: <game_stake>" và "Nhận: <game_stake + game_winlost>" — tiền của DÒNG, không của ván. Hệ số thưởng `(xN)` tra theo tên cửa (XD:234-236,
  BC:145-147, RLT:73-75, BAC:206-211).
- Kết quả: `current_result` (chuỗi JSON: `result` — XD số đỏ 0-4 :188-191, SBW ba chữ số :71-77, RLT số :15-18; BC `faces`; `number` = số ván
  cho dòng Tip, XD:224, SBW:102) hoặc chữ trong `game_your_bet` (`Kết quả: …`; RH `Rồng (K♠)` / `Hổ (5♥)` :126-127; BAC "Nhà Con").
- Trạng thái: `Running` (SBW thêm `Opened`, `BET`) ⇒ "Đang chờ kết quả"; `Draw` ⇒ "Hoà"; SBW `Cancel` / `REFUND` ⇒ "Huỷ" (SBW:37-38);
  `Tip` ⇒ dòng tip ("#<số ván> Tip <dealer> <tiền>", game_your_bet `Tip <n> to <dealer>`). Trước C6a `BetHistorySource` không có
  `current_result` / `game_id`; C6a thêm hai ô, chỉ ghi ở 8 bàn C5 (`API/Dialects/SimmsJson/SimmsJsonWireModels.cs`).
- Phân trang: `from = (trang − 1) × size`, số trang = ⌈`total` / `size`⌉ (SLSC:57-76, 111-123) ⇒ `total` đếm đúng đơn vị dòng.

**Đề xuất** (sửa ở CUỐI khối `SimmsJsonRest.History.cs`, §8.1 "Thêm"):
1. **Q1 — dòng = một cửa của một ván** (khuyên A). Tiền từng cửa = giá của luật trên kết quả (`ILiveRules.Returns`), cùng cách ghế C5 làm lịch
   sử trong game (`GH/Sicbo/Live/SicboLiveFrames.GateReturns`): các cửa phải cộng đúng `Returned` của ván (8 bàn C5 `RakeBp` = 0); lệch ⇒ ván đó
   ra MỘT dòng gộp với net của ván, `Cược:` liệt kê các cửa — không đoán. Đọc mới, chỉ đọc: `LivePlayerRoundReader` thêm trang theo (ván, cửa) của
   người chơi phiên (đếm + trang trên `game.live_bet`, quyền SELECT đã có V356) ⇒ Infrastructure đổi, mọi dịch vụ build lại. B: dòng = ván (đọc có
   sẵn), `Cược: Tài, Chẵn` — tiền đúng, nhưng tra hệ số theo cửa hỏng và chữ khác bản gốc.
2. `id` = số ván Dealer; `created_time_ts` = lần cược đầu (ms); `game_id` = id `lctp_*` của trang; `current_result` theo bảng từng ô (viết khi
   làm, dẫn dòng ô, ghi vào hợp đồng); ô thêm vào `BetHistorySource` bỏ khi null ⇒ byte các game đang chạy không đổi (bài khẳng định).
3. Trạng thái: theo net của dòng (`Win` / `Lose` / `Draw`); đang chơi `Running`; ván huỷ `Draw` ở 6 ô, `Cancel` ở SBW (322) và TXJ (327, dùng ô SBW).
4. **Q2 — dòng Tip**: khuyên ĐỂ SAU (C6c) — phải trộn `game.live_tip` vào cùng trang theo thời gian.
5. **Q3 — `prefix=lc`** (lịch sử chung "Live Casino", SLSC:64-66): khuyên ĐỂ SAU — hôm nay trả trang rỗng.

**Xếp hạng** (`top/<lctp>/<daily|weekly>/win`, `top-jp/<lctp>/<daily|weekly>`; §8.1 câu 9: cùng nguồn, cùng luật bàn ảo như Sunwin):
6. **Q4 — nơi phục vụ**: đua ảo của làn sống trong GameHost (`IC5VirtualRacers`, `GH/Live/C5/C5Ranking.cs`), Api không thấy ⇒ khuyên A: Caddy
   của cổng chuyển `/api/history/ranking/top/lctp_*` và `top-jp/lctp_*` sang GameHost (như Sunwin chuyển `/api100/gameapi/public/ranking`), GameHost
   phục vụ bằng `C5Ranking.Merge`. B: Api, chỉ người thật — lệch câu 9.
7. **Q5 — tuần**: người thật = net thắng các ván quyết toán từ thứ Hai 00:00 VN (`BusinessCalendar`; đọc mới cạnh `ReadTopWinnersAsync`,
   hôm nay chỉ có ngày); đua ảo tuần = cộng `RacersOf(ngày)` từng ngày của tuần tới hôm nay. Số dòng: 10 như Sunwin (popup vẽ bao nhiêu cũng được).
8. **Q6 — `top-jp`**: Sunwin không có bảng hũ C5 ⇒ danh sách rỗng ở cả 8 (đồng hồ hũ 324 là việc riêng §8 câu 8). Đổi 28/12: 324 và 327 có bảng,
   xem "Sửa 28/12" cuối C6b.

→ verify: PG thật — ván của người chơi hiện, của người khác không; mỗi cửa một dòng, `total` = số dòng; `created_time_ts` đúng ms; cửa cộng đúng
`Returned`; ván lệch ra một dòng gộp; tuần bắt đầu thứ Hai 00:00 VN; Sunwin `/api100` xếp hạng không đổi byte. Đột biến: một nhánh trỏ sai gid ⇒
đỏ; bỏ kiểm "cộng đúng" ⇒ bài ván lệch đỏ; tuần tính từ Chủ nhật ⇒ đỏ.

**Lead cổng chốt 15/12:** Q1 = A (dòng = cửa; giá bằng chính `GateReturns`; ván lệch ⇒ một dòng gộp + cảnh báo có giới hạn nhịp; `total` đếm
cặp; trang ngắn hơn chấp nhận; bộ đọc mới chỉ đọc). Q2: tip để C6c. Q3: `prefix=lc` ⇒ trang rỗng + bài. Q4 = A: Caddy cổng chuyển
`/api/history/ranking/top/lctp_*` và `top-jp/lctp_*` sang GameHost (`C5Ranking.Merge`); không phiên ⇒ thân `code 401` (HTTP 200); sửa Caddyfile
cổng trong repo; bài e2e qua Caddy hoặc nói rõ vì sao không. Q5: tuần từ thứ Hai 00:00 VN qua `BusinessCalendar`; đua ảo tuần = cộng
`RacersOf(ngày)` thứ Hai → hôm nay; 10 dòng; bài dùng đồng hồ của test, không ghim ngày. Q6: `top-jp` rỗng ở cả 8 + bài.

**Đã làm — C6a lịch sử (15/12).** `GET /api/history/bets/?game_id=lctp_*` (`API/Dialects/SimmsJson/SimmsJsonRest.C5History.cs`):
- Một dòng = một cửa của một ván của người giữ phiên (`LivePlayerRoundReader.ReadHistoryAsync`, tên cũ `ReadGatesAsync` tới C6c: cặp (ván, cửa) từ `game.live_bet` của CHÍNH người
  đó, ván mới trước, cửa theo số; `total` = số cặp; gồm ván đang chơi). Tiền dòng: `game_stake` = cược cửa đó, `game_winlost` = phần cửa đó nhận
  lại (giá của luật, `LiveSettlement.GateReturns` — chuyển từ 7 bản sao trong ghế GameHost vào Core, ghế gọi lại nó) trừ cược.
- Ván lệch (các cửa không cộng đúng `returned`, hoặc kết quả không đọc được): MỘT dòng ở cửa nhỏ nhất của ván, `Cược: <mọi cửa>`, cược + net của
  cả ván, kèm cảnh báo `C5HistoryWarnings` (gid + id ván; tối đa một dòng log mỗi phút, số bị giữ lại cộng vào dòng sau). Trang chứa nó ngắn hơn
  (các cửa khác của ván không ra dòng).
- Trạng thái: theo net của dòng `Win` / `Lose` / `Draw`; đang chơi `Running`; ván hoàn `Draw`, riêng 322 và 327 (ô Sicbo) `Cancel`; ván hoàn và
  đang chơi không có `Kết quả` và `current_result`. `id` = số ván Dealer, `created_time_ts` = `first_bet_at` (ms), `game_id` = id trang.
- `current_result` và `game_id` chỉ ở 8 bàn C5 (bỏ khi null) ⇒ `vgmn_*` không đổi byte (bài khoá đủ ô có sẵn của TX Live / XĐ Live xanh lại).
- `prefix=lc` (tab "Live Casino", không `game_id`) ⇒ trang rỗng, `total` 0.

| Bàn (trang) | `Cược:` | `Kết quả:` | `current_result` | Ô đọc (T066) |
|---|---|---|---|---|
| 320 RH `lctp_dragontiger_314` | chữ cửa của luật | bên thắng (`Hổ`…) | — | `C5RongHoBetHistoryItem` 125, 157-181 |
| 321 XD `lctp_xocdia_77786` | chữ cửa | một trong năm mặt của ô (`4 Đỏ`, `3 Đỏ`, `Sấp Đôi`, `3 Trắng`, `4 Trắng`) | `{"result":<số đỏ>}` | `C5XocDiaBigWinBetHistoryItem` 128-155, 179-191 |
| 322 SBW `lctp_sicbo_77783` | chữ cửa | `1-4-5` | `{"result":"1,4,5"}` | `C5SicboBigWinBetHistoryItem` 37-38, 67-77 |
| 323 BC `lctp_baucua_77784` | chữ cửa | `Bầu-Bầu-Gà` | `{"faces":["gourd","gourd","chicken"]}` | `C5BauCuaBetHistoryItem` 9, 26-30, 38-46 |
| 324 BAC `lctp_baccarat_77778` | chữ cửa | `Nhà con (J♠, J♠, K♠), Nhà cái (4♥, 9♣, 6♥)` | — | `C5BaccaratLongBaoBetHistoryItem` 120-173 |
| 327 TXJ `lctp_sicbo_77782` | chữ cửa | như 322 | như 322 | ô Sicbo (LSCAll 184-191) |
| 328 BAC2 `lctp_baccarat_77779` | chữ cửa | như 324 | — | như 324 |
| 435 RLT `lctp_roulette_77886` | cửa số đơn `Cược đơn (N)`, cửa khác chữ cửa | số | `{"result":19,"multipliers":{"straight:19":200}}` (bỏ `multipliers` khi không có số may mắn) | `C5RouletteBetHistoryItem` 14-47, 63-66 |

Giới hạn ghi rõ: RH không vẽ được hai lá (`result_raw` RH chỉ giữ bên thắng, `docs/HOP-DONG-RONG-HO-LIVE.md`) ⇒ chữ chỉ nói bên thắng. 328 không
gửi hệ số sét (luật không trả — §8.1 câu 11); 435 gửi số may mắn vì luật CÓ trả. Bộ đếm nhịp cảnh báo là bản riêng của Api (`LogThrottle` của
GameHost là `internal` ở đó). Infrastructure đổi ⇒ cả 6 dịch vụ build lại.
→ verify (PG 55464, `GenBBetHistoryTests.C5.cs`): 322 — hai cửa của một ván ra hai dòng đúng tiền, ván người khác không lẫn, ván hoàn `Cancel`,
đang chơi `Running`, `total` 4, trang `from=3 size=2` bắt đầu giữa ván; 327 không thấy ván 322. 324 — ván bị sửa `returned + 1` ra một dòng gộp
ở cửa đầu (cược 30.000, net 10.001) + cảnh báo nêu "round <id> of game 324". Từng bàn 320/321/323/327/328/435 đúng chữ và `current_result`;
`prefix=lc` rỗng. Đột biến: xem NHAT-KY 15/12 (C6a).

**Đã làm — C6b xếp hạng (15/12).** GameHost phục vụ hai tab (`C5GenerationBRanking`, gắn trong `MapC5Live`):
`GET /api/history/ranking/top/<trang>/<daily|weekly>/win` và `GET /api/history/ranking/top-jp/<trang>/<daily|weekly>` (PXH:410-425 G, :412-427 H).
- Cửa cổng: `deploy/portal/Caddyfile` thêm `@c5Ranking path /api/history/ranking/top/lctp_* /api/history/ranking/top-jp/lctp_*` → màu gamehost đang
  chạy (`dynamic a gamehost`, như `/ws/*`), đặt TRƯỚC `@genbRest` (`/api/history/*` cũng khớp; Caddy giữ thứ tự các handle có matcher đặt tên,
  handle đầu khớp phục vụ — e2e bên dưới đo được điều này). Đường xếp hạng khác (`vgmn_*`) vẫn tới api.
- Trang → bàn: dialect của host (`IC5Dialect.WireGameIdOf`, như socket) rồi game host đang phục vụ ở dây đó (`C5LiveGames`); không phải bàn
  của host ⇒ danh sách rỗng. (Không tra `C5GameOptions`: Roulette ở đó là `roul_77886`, dây của ta `lctp_roulette_77886`.)
- Phiên: `X-TOKEN` (`AuthenticateSessionAsync`, như Api). Không có / lạ ⇒ HTTP 200, thân của Api từng byte:
  `{"status":"FAIL","code":401,"message":"<IdentityMessages.SessionEnded>"}`, mọi chữ ngoài ASCII của câu thoát `\uXXXX` (bộ mã JSON mặc định cả hai bên).
- "Tổng thắng" — thân của Api (`status` `OK`, `code` 200, `message` "", `data` [{`uid`, `username`, `fullname`, `game_winlost`}]), 10 dòng
  (`C5Ranking.Rows`), `C5Ranking.Merge` như Sunwin. Người thật: `LiveBetStore.ReadTopWinnersAsync` trên ván quyết toán trong khoảng, `uid` = id;
  người đua ảo `uid` "" (ItemPoint.ts:28 chỉ tô dòng của mình khi `uid` khớp). Ngày = ngày nghiệp vụ, người đua như Sunwin hiện. Tuần = từ thứ
  Hai 00:00 VN (`BusinessCalendar.WeekStartOf`) tới thứ Hai sau; người đua tuần = cộng `RacersOf(ngày)` thứ Hai → hôm nay theo TÊN (ngày đã qua
  đứng trọn vì `DayShare` = 1), bỏ trước khi cộng người không hiện được (không tên, ≤ 0, quá 2^53 − 1).
- `top-jp`: danh sách rỗng ở cả 8 (Q6; đổi 28/12, dưới đây). Kỳ lạ (không `daily`/`weekly`): danh sách rỗng. Đọc DB tạm hỏng ⇒ 503 (như `C5Ranking`).
- **Sửa 28/12 — tab "Săn hũ" của 324 và 327.** Popup ẩn cột tab ở sáu bàn (PXH:427-450) nhưng KHÔNG ẩn ở `lctp_baccarat_77778` và
  `lctp_sicbo_77782`, hai bàn có hũ, nên người chơi mở ra thấy bảng trống; chủ đã dặn bảng nào cũng phải có người. `top-jp/lctp_*` về lại Api
  (cửa cổng chỉ còn chuyển `top/lctp_*`; gamehost bỏ `JackpotsRoute`), chung một bảng với các game có hũ khác (`SimmsJsonRest.JackpotTabGames`):
  phần chia thật của các lần nổ ở bàn ta (`game.live_jackpot_share`, đọc bằng `LiveWinnersReader.ReadJackpotsAsync`: người chơi và khách ảo,
  theo lúc quyết định nổ, bỏ tài khoản thử) xếp chung với 20 người ảo của bảng hũ (`CrowdTopBoard.Jackpots`, một phần tư khoảng dẫn đầu của
  game trong cài đặt bot). Sáu bàn kia: danh sách rỗng, popup không cho mở tab.
- Sunwin không đổi byte: `C5Racer` thêm `PlayerId` tuỳ chọn (thân Sunwin chỉ ghi tên + tiền), `C5Ranking.RacersOf` nhận ngày (Sunwin gọi với hôm nay).
- Gọi thẳng Api (cửa thiếu đường): không phiên ⇒ cùng thân 401 như gamehost (bài Identity khoá byte); có phiên ⇒ Api trả danh sách RỖNG, gamehost
  trả người thắng + người đua ⇒ sau deploy, phân biệt bằng lời gọi CÓ phiên ở bàn có người đua (bật top) hoặc người thắng; không có ai thì hai bên
  giống nhau, đọc log gamehost.
→ verify: GameHost (PG 55464, `SocketGatewayTests.C5GenerationBRanking.cs`) — ván thắng bây giờ, ván dời tới thứ Hai 00:00:01 VN, ván dời tới Chủ
nhật 23:59:59 VN (không bao giờ hiện); người đua theo ngày (một tên mỗi ngày + tên riêng từng ngày + hai tên không hiện); ngày và tuần đúng dòng
và thứ tự; không phiên / phiên lạ ⇒ thân 401; `top-jp` rỗng ở 8 trang dù "Tổng thắng" có dòng; `vgmn_100`, bàn host không phục vụ, kỳ `monthly`
⇒ rỗng. Api: cùng lời gọi ⇒ 401 cùng byte / rỗng. Architecture: `@c5Ranking` = hai route của GameHost, tới gamehost, trước `@genbRest`.
E2E local (`caddy:2` — tag của dịch vụ caddy ở `deploy/compose.yml`, `compose.portal.yml` không ghi đè; Caddyfile đã commit; hai upstream giả
`api` / `gamehost` trả tên mình; chỉ 127.0.0.1, `--memory`, xoá container + mạng): `caddy validate` hợp lệ; 32 đường `lctp_*` (8 trang × 2 tab ×
2 kỳ) ⇒ gamehost; `vgmn_*` (3), `/api/history/bets`, `/api/history/jackpots`, `/api/user/verify`, `/api/pay/safe-load`, `/ahit`, `/8go88`,
`/health/version` ⇒ api; `/ws/live`, `/ws/mini` ⇒ gamehost. Đột biến e2e: khối dời xuống sau `@genbRest` ⇒ 32/32 sang api; bỏ khối ⇒ 32/32 sang api.

**C6c — dòng Tip trong lịch sử (plan 15/12, lead cổng duyệt; đã làm).** Q2 của C6 để tip sang bước này: tip của người chơi ở bàn C5 trộn vào cùng
trang `GET /api/history/bets/?game_id=lctp_*` theo thời gian.

Ô đọc gì. T066 G = H từng dòng. Bảng dưới dẫn dòng ở G:

| Ô | Dòng Tip | Dòng |
|---|---|---|
| XD 321 | ô "Tổng cược" in `0`, kết quả `-`, chi tiết `#<number> Tip <dealer> <\|game_winlost\|>` | 75-81, 222-230 |
| BAC 324/328, RH 320 | như XD; không vẽ lá | 57-68 |
| SBW 322, TXJ 327 | như XD | 36-41, 100-108, 110-114 |
| BC 323 | như XD, thêm tên quà theo số tiền (1 000 "Hoa Hồng" … 20 000 000 "Vương miện"); tiền âm tô đỏ `TIP_LOSE` | 12-25, 126-141, 163, 193-216 |
| RLT 435 | KHÔNG có nhánh Tip. Không đọc được kết quả nên không vẽ ô số; chi tiết là chữ thô `game_your_bet`; tiền âm tô đỏ | 18-38, 69-81, 127-136 |

- Cả 8 trang đều gửi tip (`sendTip`), và `ck_live_tip_game` nhận cả 8 gid.
- Mẫu ô đọc: `game_ticket_status` = `"Tip"`; `game_your_bet` khớp `/Tip \d+ to (.+)/` (BC `/Tip\s+([\d.,]+)\s+to\s+(.+?)\s*;?\s*$/i`), số là
  tiền tip; `current_result` = chuỗi JSON có `number`; `game_winlost` lấy trị tuyệt đối.

**Đề xuất:**
1. Dòng tip, đúng từng ô:
   - `id` = `dealer_session_id` (số ván Dealer, cùng loại với `id` của dòng cược C6a); null ⇒ 0, ô in rỗng vì `String(e.id || "")`.
   - `created_time_ts` = `tipped_at` (ms).
   - `game_stake` 0; `game_winlost` = −`amount`.
   - `game_your_bet` = `Tip <amount> to <dealer_name>` (số nguyên, không dấu phân cách).
   - `game_ticket_status` `"Tip"`; `current_result` `{"number":<dealer_session_id>}`, null ⇒ `{}`; `game_id` = id trang.
2. Nguồn: `game.live_tip` của CHÍNH người giữ phiên ở gid của trang (SELECT đã có, V385). Chỉ đọc; tip ảo của bot không có dòng ở bảng này.
3. Trộn: `LivePlayerRoundReader` có một lần đọc mới, phân trang trên hợp của cặp (ván, cửa) và tip:
   - xếp `at DESC, ref DESC, gate`, với `at` = `first_bet_at` của cặp hoặc `tipped_at` của tip;
   - `total` = số cặp + số tip;
   - ván trong một game nối tiếp nhau, nên với các cặp, thứ tự này trùng thứ tự `round_id DESC` của C6a. Bài C6a có sẵn giữ nguyên để khẳng định.
   - Infrastructure đổi ⇒ 6 image build lại. `prefix=lc` vẫn rỗng (Q3 của C6).

**Câu hỏi:**
- **Q1 — chỉ mục**:
  - A (khuyên): không migration. Tìm tip của người chơi qua `ix_live_tip_game_time` (gid, giờ) rồi lọc theo người. Bảng chỉ có tip thật của
    người thật.
  - B: thêm chỉ mục `(player_id, game_id, tipped_at DESC)`, cần số V từ lead.
- **Q2 — Roulette 435** (ô không có nhánh Tip):
  - A (khuyên): vẫn ra dòng. Ô in `Tip 1000 to <dealer>` và tiền đỏ, không lỗi; tiền đã đi thì lịch sử có dòng.
  - B: bỏ tip ở 435.
- **Q3 — tip cũ hơn cửa sổ 30 ngày**: P7b gộp ván cũ (V357) nhưng không gộp tip.
  - A (khuyên): hiện mọi tip còn trong bảng.
  - B: cắt theo ván cũ nhất còn giữ.
- **Q4 — `dealer_name` null**:
  - A (khuyên): để rỗng (`Tip 1000 to `). Ô không khớp mẫu nên chỉ in `#<number> Tip  1,000`; không bịa tên.
  - B: một chữ thay.

→ verify (Api, PG 55464, `GenBBetHistoryTests.C5.cs`):
- tip giữa hai ván ⇒ thứ tự (cửa ván sau, tip, cửa ván trước);
- `total` = cặp + tip; trang `from`/`size` cắt ngang tip;
- tip của người khác và tip ở gid khác không lẫn vào;
- byte đúng của một dòng tip ở 321, 323 và 435; tip không có Dealer ⇒ `id` 0, `{}`, tên rỗng;
- bài C6a có sẵn không sửa dòng nào.

Đột biến:
- bỏ lọc người ⇒ đỏ;
- bỏ lọc gid ⇒ đỏ;
- `total` thiếu tip ⇒ đỏ;
- `game_winlost` dương ⇒ đỏ;
- tip xếp cuối trang thay vì theo giờ ⇒ đỏ;
- `number` = id tip thay số ván ⇒ đỏ.

**Lead cổng chốt 15/12:** A cả bốn câu.
- Q1: không migration. Ghi EXPLAIN (bằng chứng dùng chỉ mục) vào NHAT-KY; bảng lớn thì mới làm B.
- Q2: 435 vẫn ra dòng tip. Ô 435 không có nhánh Tip, in chữ thô, không lỗi.
- Q3: hiện mọi tip còn trong bảng, không bịa mốc cắt.
- Q4: dealer rỗng, không bịa tên.

Điều kiện:
1. Sunwin và `prefix=lc` không đổi byte; các bài C6a có sẵn không sửa dòng nào.
2. Bài PG: tip xen giữa các ván của cùng người, cùng gid; tip của người khác và của gid khác không hiện; phân trang qua ranh giới ván/tip
   (trang 1 và 2 không trùng, không sót); `total` đúng.
3. Câu đọc có hạn giờ như các câu C6a.
4. 6 đột biến như plan.
5. Gói C6c đi sau C5b.

**Đã làm — C6c (15/12).**
- `LivePlayerRoundReader.ReadGatesAsync` đổi thành `ReadHistoryAsync`, trả `LivePlayerHistory` gồm các `LivePlayerHistoryRow`: `LivePlayerGate`
  (như C6a) hoặc `LivePlayerTip`. Một batch, hạn giờ `LiveBetStore.QuickStatement` như C6a:
  - câu đếm = số cặp + số tip của người đó ở gid đó;
  - câu trang phân trang trên hợp hai loại, xếp `at DESC, kind, ref DESC, gate`.
- **Mốc `at` của một cặp KHÔNG phải `first_bet_at` của chính nó** mà là `max(first_bet_at) OVER (ORDER BY round_id)`, tức lần cược đầu muộn
  nhất của các ván của người đó tới ván này. Lý do:
  - Ván của một game nối tiếp nhau, nên ở production hai giá trị bằng nhau.
  - Bài C6a dời giờ của ván hoàn về trước 13 phút (`LiveWorld.ShiftAsync`). Xếp theo `first_bet_at` trần thì ván hoàn nhảy xuống dưới ván đã
    quyết toán, và bài Sicbo C6a đỏ (đã gặp khi viết; đột biến m7 dưới đây).
  - Mốc chạy tối đa không bao giờ ngược thứ tự ván, nên các cặp giữ đúng thứ tự `round_id DESC` của C6a, và tip rơi vào giữa theo giờ.
  - Giờ cược và giờ tip đều lấy `now()` của DB (cột mặc định), cùng một đồng hồ.
- Tìm tip qua `ix_live_tip_game_time` rồi lọc theo người (Q1 A; EXPLAIN ở NHAT-KY). Dòng nối tip của trang có thêm điều kiện `t.player_id = $1`.
- Api (`SimmsJsonRest.TipRow`) dựng dòng như đề xuất 1. `id` 0 khi không có ván, `current_result` `{}`, tên dealer rỗng (Q4).
- Sunwin không gọi bộ đọc này; `prefix=lc` không đổi.

→ verify:
- `A_c5_tip_is_a_row_of_its_table_merged_by_time_with_the_rounds_its_own_player_s_only_and_paged_across_both` (PG 55464). Ở 321: ván 7001
  quyết toán (Chẵn thua, Lẻ thắng), tip 10 000 cho "Dealer A", ván 7002 đang chơi, rồi tip 1 000 không có ván / dealer.
  - Trang: `total` 5, thứ tự (tip không dealer, cửa ván 7002, tip "Dealer A", Chẵn, Lẻ của ván 7001), từng ô đúng tên, đủ, kiểu, giá trị.
  - Ba trang `size=2` ghép lại đúng trang trên, mỗi dòng một lần.
  - Người kia chỉ thấy tip và cửa của mình.
  - Tip của cùng người ở 323 và 435 chỉ ra ở trang của hai bàn đó, đúng từng ô.
- Ba bài C6a + bài xếp hạng Api không sửa dòng nào, xanh. Cả lớp `GenBBetHistoryTests` 13/13.

Đột biến (7, đều đỏ, đều khôi phục):

| Phép | Bài đỏ, thông điệp |
|---|---|
| m1 tip không lọc người | bài tip: trang thành lỗi (`data` ⇒ `message`), vì tip của người kia lọt vào trang và dòng nối tip bỏ nó |
| m2 tip không lọc gid | bài tip: `total` 7 ≠ 5 |
| m3 `total` không đếm tip | bài tip: 3 ≠ 5 |
| m4 `game_winlost` dương | bài tip: 1000 ≠ −1000 |
| m5 tip xếp sau mọi cặp trong câu trang | bài tip: trang `size=2` ghép lại khác trang đầy |
| m6 `number` = id tip | bài tip: `{"number":1}` ≠ `{"number":7001}` |
| m7 mốc cặp = `first_bet_at` trần | bài Sicbo C6a có sẵn: ván hoàn đổi chỗ với ván đã quyết toán |

### 2.10 Hồ sơ `c5Config` đời B — đã làm (C7a, 15/12)

Hồ sơ của Api (`SimmsJsonProfile.cs`, thêm ở CUỐI khối) phát `c5Config`: 8 khoá, theo thứ tự cấu hình của chính client (C5_CONFIGS,
XD:15-133): `baccarat`, `bauCua`, `rongHo`, `baccarat2`, `sicboBigWin`, `xocdialbw`, `rouletteBigWin`, `taixiujp`. Client THAY HẲN FALLBACK
(GCM:1302-1307 G, :1322-1327 H; `tableSet`) ⇒ thiếu một khoá là bàn đó chạy demo (XD:10305-10335). 8 bundle của G và H trùng từng byte (md5
cả 8) ⇒ một khối cho hai cổng. Mỗi khoá đúng 14 ô — những ô `C5Config` nhận (XD:7100-7138, cùng lớp ở 8 bundle):

| Ô | Giá trị | Vì sao |
|---|---|---|
| `gameId` | id trang `lctp_*` | scene đặt `gameID` bằng ô này (AD:177-196); socket nối `&gameId=` (XD:7251-7261) |
| `tableId` | số bàn, số JSON (77779… 314) | như C5_CONFIGS; socket ta không đọc `tableId` (`C5LiveHosting`: chỉ `gameId`, `token`) |
| `wsGame` | `wss://<cổng>/ws/c5-live?token={{token}}&tableId={{tableId}}` | bundle thay hai dấu rồi nối `&gameId=<lctp_*>` (XD:7251-7261) |
| `urlSocketChat` | `wss://<cổng>/ws/c5-chat?access_token={{token}}&room_id=<phòng>` | phòng ghi trọn = hằng của làn (`bau_cua_77784`…); bundle chỉ thay dấu (XD:1667-1671) |
| `urlLive` + `urlLivePath` | `https://<cổng>/live/c5/` + `player.html` | trang phát của ta (§2.14, từ 26/12; trước đó rỗng) |
| `groupId`, `streamName` | cặp của bàn ở nguồn (`C5GameOptions`) | bundle gắn vào địa chỉ trang phát (XD:7166-7213); trang phát xin vé bằng hai tên này |
| `urlApiAuthLive` | `""` | trang phát tự biết đường xin vé của nó |
| `minBet` | 10.000 = `LeastBet` của luật | chip nhỏ nhất của cả 8 bundle là 10.000 (`CHIP_VALUES`, XD:1545-1575); BC / RH / SBW không gửi cược dưới mức (BC:10299) |
| `maxBet` | 500.000.000 = `MostPerGate` | không bundle nào dùng |
| `limitSessionIdle` | 5 | mặc định của bundle (XD:7097); không bundle nào dùng |
| `balanceRequiredToChat` | 50.000 | phòng ta đòi "trên 50.000" (`LeastBalance` 50.001); client chặn `gold < X` và báo "phải trên X" (XD:1823-1825) |
| `remainTimeLockBet` | 1 | mặc định của bundle (XD:7098); BC / RH / SBW nói "stop" ở max(4, X) giây (BC:9218-9220) |

- Không gửi: `delayShowScore`, `liveScoreEdge`, `liveZoom`, `liveShiftY`, `liveMiniGameCorner`, `urlWsTip`, `cmdChatTip`, `effectTip`,
  `zoneName` — đều của trang nguồn, trang của ta không cần; `totalTimeBet` — BC / RH / SBW giữ mặc định 20 / 20 / 30 giây
  (BC:8849, RH:9917, SBW:10583), đúng cấu hình của nguồn (RH 20, SBW 30, BC không ghi); `faqKey` — LUẬT CHƠI rỗng đợt đầu (§8.1 câu 10);
  `jackpotHistoryTimeOffset` — BAC2 không đọc.
- Bảng 8 bàn (khoá, trang, số bàn, phòng chat, gid): `backend/src/Platform.Infrastructure/Games/Live/Shell/C5GenerationBTables.cs` — chỗ Api và
  GameHost cùng thấy, như `C5Paths`. Mức cược đọc từ `LiveRulesCatalog`, không chép số. URL socket dựng bằng `C5Paths`, hằng mà GameHost map.
- Cửa cổng: `@genbSockets` thêm `/ws/c5-live /ws/c5-chat` → màu gamehost đang chạy, như ba socket kia.
→ verify: Api (không DB) — `GenerationBC5ConfigTests`, hai cổng: 8 khoá đúng thứ tự, từng ký tự; mỗi khoá đúng 14 ô; giá trị viết tay từ client
(không đọc từ mã phục vụ); URL sau khi thay dấu như bundle = đúng socket của ta; trang phát và cặp tên của từng bàn. `GenerationBRestTests`: `c5Config` là khoá thứ 12.
GameHost (PG 55464) — mỗi trang của bảng là id của dialect, đúng gid; mỗi phòng là phòng làn đăng ký cho gid đó, `LeastBalance` = 50.001; bảng phủ
đủ 8 id của dialect. Architecture — `@genbSockets` = ba socket cũ + hai đường `C5Paths`; hồ sơ ghi URL bằng `C5Paths`; GameHost map hai đường đó.
E2E local (kịch bản của C6b): `/ws/c5-live`, `/ws/c5-chat`, trần và có tham số của bundle ⇒ gamehost; Caddyfile trước C7a ⇒ 404.
Đột biến: NHAT-KY 15/12 (C7a). Còn lại của C7: C7b ô sảnh (§8.1 câu 5), đồng hồ hũ 324 (§8.1 câu 8). Công tắc 320–435 vẫn đóng.

### 2.11 Ô sảnh C5 đời B — C7b (plan 15/12, lead cổng duyệt; đã làm)

Từ 17/12 sảnh là bản chép từ trang thật, không còn là bản đóng gói cộng ô C5; hai tệp `configSortLobby.json` dưới đây đã bỏ. Luật mới và
chỗ của từng ô C5: `THIET-KE-SANH-DOI-B.md` §2. Mục này giữ làm hồ sơ của C7b.

Dây (G, H như trên; bản nguồn đã vá của hai client có tệp sảnh trùng từng byte với G, H):
- Sảnh dựng ô từ `configLobby.lobbyInfo` của server nếu có — THAY HẲN tệp đóng gói (LVC:327-331 G, :378-382 H). Thứ tự ô theo
  `configLobby.sortLobby`, cũng thay hẳn (LVC:546-550 G, :577-581 H): đủ sáu tab `allGame`, `gameHot`, `gameBai`, `slots`, `live`, `khac`
  (đọc không kiểm). Id không có ô bị bỏ khỏi tab; ô không nằm trong tab nào thì không hiện (`cleanInvalidEntries`, LVC:565 G, :596 H).
- Tệp đóng gói: Go88 `_frompack/configLobby_3b7c5b6e.json` 47 ô (sha256 0cdae5a46a8c4344…) + `configSortLobby_636ead77.json`
  (50f26dc248343643…); Hitclub `configLobby.json` 64 ô (a991d3dbf07d5dee…) + `configSortLobby.json` (dc01951623f12da8…). Hai client khác
  ô, khác atlas ⇒ mỗi client một sảnh. Không có ô `lctp_*` nào. Mỗi tab liệt kê gần đủ mọi ô (Go88 thiếu 8–10, Hitclub 4–6).
- Nhấn ô: `sceneName` khác rỗng ⇒ `openSceneGame(sceneName)` (LobbyGameLaunchHandler.ts:93-101, 186) ⇒ bundle `c5_*` theo `SCENE_BUNDLE`
  (`_bundle/GameBundleConfig.ts:11-18`, có cả `C5TaiXiuJackpotBuild`). `type` chỉ chọn phép kiểm mạng (:124): "None" = chỉ kiểm mạng.
- Biểu tượng — atlas sảnh (`spritesLobby` của `NewLobby_1fa19528.prefab`): Go88 `_atlas/gameIcon` có `icon_tp_baccaratLongBao_big/_small`,
  `icon_tp_rongho_big/_small` (2/8); Hitclub `_atlas/Hit_IconGame` có thêm `icon_tp_baccaratBigWin_big/_small`, `icon_tp_rouletteBigWin` /
  `_small`, `icon_tp_sicboBigWin_big/_small` (5/8). Go88 có ba frame sau trong atlas của bundle `game_chung` (không phải atlas sảnh). Bầu Cua
  C5 (323), Xóc Đĩa BigWin (321), Tài Xỉu JP (327): KHÔNG có ở đâu trong hai client (8 bundle chỉ có atlas giao diện FairyGUI). Spine sảnh
  `BAST` / `BCST` / `RHST` / `SICBOST` / `TXST` / `XDST` là của bàn Live riêng của client (`vgmn_888`…) — không dùng (mượn ảnh).
- Thiếu frame: Go88 vẽ `iconDefault` + tên ô (`addIconDefault`, LVC:638-660); Hitclub KHÔNG có hàm đó, atlas không có `iconDefault` ⇒ ô trống
  (sprite null) mà vẫn nhấn được (LVC:400-403 H; bản nguồn đã vá cũng vậy).
- Công tắc đóng: ô vẫn mở bàn, cược bị từ chối ở DB (`LiveBetStore.cs:146`, `GameSwitchStore.IsOpen`). TXJ: scene mở được nhưng
  `C5_SCENES` thiếu nó (AD:29-47) ⇒ không đặt `gameID`, không `verifyToken`, nhạc sảnh có thể còn — việc C8.

Đề xuất:
1. Chỗ: `configLobby` của hồ sơ theo `configName` của client — `/8go88`, `/8go88demo` ⇒ sảnh Go88; `/ahit`, `/ahitdemo` ⇒ sảnh Hitclub (mọi
   cổng đời B phát như nhau, không rẽ theo cổng). Hôm nay một mảng byte cho bốn đường (`SimmsJsonSite`) ⇒ thành hai. Chạm hồ sơ / sảnh ⇒ lead
   phối làn Phương ngữ.
2. Tệp đóng gói chép nguyên byte vào repo (Api `Dialects/SimmsJson/Lobby/`, tài nguyên nhúng), sha256 ghi ở mã và test. `lobbyInfo` = mọi ô
   của tệp, nguyên thứ tự, + 8 ô C5 ở cuối; `sortLobby` = sáu tab của tệp + khối C5.
3. Ô C5: `id` `lctp_*`; `name` tiếng Việt (chỉ hiện ở ô mặc định của Go88); `sceneName` `C5*Build`; `type` "None"; `icon` frame
   `icon_tp_*_big` nếu atlas sảnh của client đó có; `anim` ""; `nodeType` "NodeSpriteLarge"; `new`, `comingSoon`, `lsc` false;
   `checkDownload` true; `live` true (nhãn Live như các bàn Live khác); `jackPotType` "" (đồng hồ hũ 324 là bước sau).
4. Vị trí (người chơi thấy — lead / chủ chốt): khối 8 ô + `"line"` — ở `live` và `allGame` ngay sau khối Live đầu tab; bốn tab kia ở cuối,
   sau `"line"`. Thứ tự: 321, 327, 323, 320, 324, 328, 322, 435.
5. Biểu tượng — lead chọn: (a) phát đủ 8 ở hai client ngay: Go88 2 ảnh + 6 ô mặc định có tên, Hitclub 5 ảnh + 3 ô TRỐNG; (b) phát theo ảnh
   có: Go88 8 ô (2 ảnh + 6 mặc định), Hitclub 5 ô, ba ô còn lại thêm sau vá client; (c) vá client trước (làn Client, CHỜ GÓI): Go88 chép ba frame
   `icon_tp_*` từ atlas `game_chung` của chính nó vào atlas sảnh, Hitclub thêm `addIconDefault` như Go88; ba bàn không ảnh thì chủ đưa ảnh hoặc
   dùng ô mặc định có tên. Em nghiêng (b) cho đợt đầu + (c) vào gói client kế.
6. Test: mỗi client — ô không phải C5 trùng từng ô (JSON) với tệp đóng gói; tệp nhúng đúng sha256; 8 ô C5 đúng `sceneName` (khoá của
   `SCENE_BUNDLE`); `icon` là frame có thật trong atlas sảnh của client đó (tên frame chép vào test, dẫn plist); mọi id C5 có trong sáu tab; đủ
   sáu tab. Đột biến: đổi một ô đóng gói ⇒ đỏ; bỏ một id C5 khỏi tab `live` ⇒ đỏ; `sceneName` sai ⇒ đỏ.

Lead cổng duyệt (15/12):
- Đề xuất 1–4 giữ nguyên. Vị trí (câu 4) như đề xuất.
- Biểu tượng: **(b)** cho đợt này — Go88 8 ô (2 ảnh + 6 ô mặc định có tên), Hitclub 5 ô có ảnh, không ô trống nào nhấn được. (c) sang làn
  Client, CHỜ GÓI: Hitclub thêm ô mặc định có tên như Go88; 321, 323, 327 dùng ô mặc định có tên, không chờ ảnh của chủ. Ba ô đó của Hitclub chỉ
  bật khi chủ phát hành bản build mang vá; thay đổi đó là một cờ có tên rõ.
- Làn Client chốt sau (qua lead, 15/12): Go88 KHÔNG chép ba frame 324 / 322 / 435 vào atlas sảnh — frame trong `game_chung` là kiểu Hitclub,
  hẹp hơn 38 px, khung vàng. Go88 giữ (b) vĩnh viễn tới khi có ảnh đúng kiểu Go88; phía server Go88 không đổi gì sau này.
- Điều kiện:
  1. Từ nay `lobbyInfo` / `sortLobby` của server thay sảnh đóng gói: ghi luật "sửa bản sao trong Api, không sửa tệp client" vào VA-CLIENT
     hai cổng, báo làn Client một dòng.
  2. Tệp lấy từ commit ứng viên (Go88 `6c6370ff7`, Hitclub `7c84fc633`), không từ bản đang chạy; khác nhau thì báo lead trước.
  3. Bản Hitclub đang chạy còn lỗi C2 (sảnh không hiện icon) ⇒ e2e sảnh Hitclub chạy trên bản build ứng viên.
  4. configName không khớp (Sunwin, configName lạ) ⇒ `configLobby` vẫn `{}`; byte Sunwin không đổi.
- Làn Phương ngữ (qua lead): B4.4, B4.5, B5 không chạm `configLobby` / `SimmsJsonSite`; thêm khẳng định có tên "mục `ktf_1999` của mỗi client
  còn nguyên"; C7b không ẩn/hiện ô theo công tắc.

Đã làm (C7b, 15/12):
- Tệp: bốn tệp ở `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/`, tài nguyên nhúng (`Platform.Api.csproj`), chép nguyên byte từ commit
  ứng viên (`assets/_frompack/`). Lead cổng đối chiếu 15/12: trùng từng byte với `configLobby_3b7c5b6e.json` / `configSortLobby_636ead77.json`
  của hai bản đang phát hành, Go88 `41bdc9a86` (gói `7c042caa40d36bee`) và Hitclub `a4589828e` (gói `a95a3b6ad0850618`). Bản trước đây ghi ở
  dòng này (`b29a73f31` / `d92db989d`) chưa từng phát hành. LF, không BOM, không URL.

  | Tệp | Nguồn | sha256 |
  |---|---|---|
  | `go88.configLobby.json` | Go88 `6c6370ff7` | `0cdae5a46a8c43441eafb1d57ec61134d963546e13d9aa81af18a7f24881845a` |
  | `go88.configSortLobby.json` | Go88 `6c6370ff7` | `50f26dc2483436430405f2cede91c02124bc143dbe7527fa33c90c3288b5989c` |
  | `hitclub.configLobby.json` | Hitclub `7c84fc633` | `a991d3dbf07d5deedd185719e234333dc990564d65b8b207694544a95a592b16` |
  | `hitclub.configSortLobby.json` | Hitclub `7c84fc633` | `dc01951623f12da8d5945251549386e4d5d9a23057a8cbe766c0aff7f13e427b` |
- `SimmsJsonLobby.ConfigLobbyOf(configPath)`: `/8go88`, `/8go88demo` ⇒ sảnh Go88; `/ahit`, `/ahitdemo` ⇒ sảnh Hitclub; còn lại `{}`. Tệp
  nhúng sai sha256 ⇒ ném lỗi, API không khởi động (đóng khi hỏng).
- `lobbyInfo` = mọi ô của tệp, nguyên thứ tự, + ô C5 ở cuối: Go88 47 + 8, Hitclub 64 + 5. Ô C5 đúng đề xuất 3. Bảng ô C5 theo gid, thứ tự
  321, 327, 323, 320, 324, 328, 322, 435.
- Scene ↔ bàn (kiểm trong mã bundle, Go88; Hitclub cùng byte): `C5XocDiaLiveBigWinBuild` đọc khoá `xocdialbw` (:11905) ⇒ 321;
  `C5TaiXiuJackpotBuild` `taixiujp` (:11600) ⇒ 327; `C5BauCua103Build` `bauCua` (:9071) ⇒ 323; `C5RongHoBuild` `rongHo` (:11512) ⇒ 320;
  `C5Baccarat2Build` `baccarat2` (:11616) ⇒ 324; `C5BaccaratBuild` `baccarat` (:12399) ⇒ 328; `C5SicboBigWinBuild` `sicboBigWin` (:10616)
  ⇒ 322; `C5RouletteBuild` `rouletteBigWin` (:14244) ⇒ 435. Khoá ⇒ trang ⇒ gid theo `C5GenerationBTables` (C7a).
- Biểu tượng: Go88 `icon_tp_rongho_big` (320), `icon_tp_baccaratLongBao_big` (328), sáu ô kia `icon` rỗng ⇒ ô mặc định có tên
  (LVC:360-371 không thấy frame ⇒ `addIconDefault`). Hitclub 320 `icon_tp_rongho_big`, 324 `icon_tp_baccaratBigWin_big`, 328
  `icon_tp_baccaratLongBao_big`, 322 `icon_tp_sicboBigWin_big`, 435 `icon_tp_rouletteBigWin`.
- `sortLobby` = sáu tab của tệp. `live`, `allGame`: khối C5 + `"line"` chèn ngay sau `"line"` đầu tiên. Khối đầu của hai tab đó ở cả hai
  client đều chứa ô Live (`live: true`), nên "sau khối Live đầu" = "sau `line` đầu"; bài test khẳng định điều này. Bốn tab kia: `"line"` +
  khối ở cuối. Hitclub `gameHot` không có `line` nào; tab đó vẫn theo luật "ở cuối".
- Hồ sơ: `SimmsJsonProfile.Build(origin, configPath)`; `SimmsJsonSite` giữ một mảng byte cho mỗi đường (bốn đường, dựng một lần lúc khởi
  động). Ô C5 hiện cả khi công tắc đóng (cược bị từ chối ở DB, `LiveBetStore.cs:146`).
- Cờ Hitclub: hằng `HitclubReleaseDrawsDefaultTile` trong `SimmsJsonLobby.cs`: false tới gói client X; true trong commit đi cùng lần phát
  hành bản Hitclub `7800956ec` (nhánh `client/goi-x`, 17/12).
- Bài test (`Platform.Api.Tests`): `GenerationBLobbyTests` 9 bài, viết TAY giá trị từ client (sha256, ô C5, frame atlas, scene ↔ khoá cấu
  hình, `ktf_1999`), đi qua HTTP thật ở bốn tổ hợp cổng × configName (configName quyết định, không phải cổng); `GenerationBRestTests` tách
  lá `configLobby.*` ra (khoá thứ 12 vẫn tính), khẳng định số ô theo configName.
- Đột biến (`--no-incremental`, khôi phục bằng ghi lại từ bản sao scratchpad), 6 phép, đều đỏ:
  - m1 sửa một ô trong tệp nhúng Go88 (`"Ban Ca"` → `"Ban Cá"`) ⇒ API không khởi động (sha256 sai), 8/9 đỏ.
  - m2 bỏ một id C5 khỏi tab `live` ⇒ 4 bài tab đỏ.
  - m3 ô 324 mở scene của 328 ⇒ 4 bài ô đỏ.
  - m4 Hitclub được ô mặc định (ô trống nhấn được) ⇒ 4 bài Hitclub đỏ.
  - m5 đổi `icon` của `ktf_1999` trong tệp nhúng VÀ dời cả hai chốt sha256 theo ⇒ chỉ khẳng định có tên `ktf_1999` đứng chặn: 2 bài Go88 đỏ
    ("Expected 33, Actual 34").
  - m6 configName lạ nhận sảnh Go88 ⇒ bài configName lạ đỏ.
- E2E trên bản build ỨNG VIÊN (điều kiện 3): Hitclub `7c84fc633` (`_build/hitclub-1512`, bảng băm `d5e7a35c…`), Go88 `6c6370ff7`
  (`_build/go88-1512`, `cab7c117…`), chỉ đọc. Máy chủ tĩnh của làn ở 127.0.0.1, CSP như `deploy/portal/Caddyfile:37`; `/ahit`, `/8go88` trả
  đúng byte hồ sơ mã dựng (`SimmsJsonProfile.Build`). Chrome headless riêng + giao thức DevTools (Chrome MCP đang do phiên khác giữ).
  Không có backend ⇒ client dừng ở cảnh `Login`; kịch bản đợi `GameConfigManager.configLobby` có rồi mở cảnh `LobbyNew` (GameDefine.ts:52)
  như sau đăng nhập. Đối chứng "trước": cùng hồ sơ, `configLobby: {}` (configName lạ ⇒ đúng hồ sơ trước C7b).

  | | Hitclub trước | Hitclub sau | Go88 trước | Go88 sau |
  |---|---|---|---|---|
  | Ô dựng / ô đóng gói nhấn được | 64 / 64 | 69 / 64 | 47 / 47 | 55 / 47 |
  | Ô C5 nhấn được | 0 | 5, đủ frame ảnh | 0 | 8: 2 ảnh + 6 ô mặc định có tên |
  | Độ dài sáu tab | 68/58/63/64/65/64 | mỗi tab +6 | 44/43/43/43/44/43 | mỗi tab +9 |
  | Vi phạm CSP / yêu cầu | 0 / 236 | 0 / 236 | 0 / 213 | 0 / 213 |

  - Ô C5 mang đúng `sceneName` (`C5*Build`), nhãn LIVE; ảnh chụp cuộn tới ô đầu sau `line` của tab All Games: ô C5 ngay sau khối đầu, rồi
    `line`. `ktf_1999` nhấn được, scene `ktf1999Loading`, ở cả bốn lượt.
  - Giống hệt nhau ở cả bốn lượt: 13 lỗi JS (10 + 3 XHR hũ/sảnh trả null — không có backend), 1 dòng "SKIPPED Trying to set empty mapping",
    một yêu cầu `https://<chính host>/api/user/auth` (captcha của cảnh Login theo URL https của hồ sơ). Ô khung trống `vgmn_888`/`vgmn_889`
    (ô Live đóng gói của Hitclub) có ở cả lượt trước — không do C7b.
  - Go88 tắt ô ngoài khung nhìn sau khi cuộn xong (`hideNodeOutOfView2`, LVC:1194-1206 G): kịch bản cuộn có thời gian để sự kiện cuộn chạy.

Việc sau (theo dõi):
- **Vá C7b-(c) Hitclub ở làn Client, CHỜ GÓI** (ghi ở đầu VA-CLIENT Hitclub): `iconDefault` + `addIconDefault` + `commonFont`. Commit đi cùng
  đợt chủ phát hành bản build mang vá: `HitclubReleaseDrawsDefaultTile` = true ⇒ thêm ba ô 321, 327, 323, và bảng `Tiles` của Hitclub trong
  `GenerationBLobbyTests` thêm ba ô đó (icon rỗng; điều kiện icon rỗng của bài nới cho Hitclub). Không bật trước: bản đang chạy vẽ chúng thành
  ô trống mà vẫn nhấn được. Vá vào bản build `7800956ec` (gói X); commit lật nằm trên nhánh `client/goi-x` (17/12), thêm hai ô 327, 323 (321
  đã về từ vá X1, vẽ bằng frame thật), bảng `Tiles` của Hitclub thêm hai ô đó, điều kiện icon rỗng nới cho cả hai client.
- Go88: không còn việc (2 ảnh + 6 ô mặc định có tên giữ nguyên tới khi có ảnh đúng kiểu Go88).
- Bản client nào đổi tệp sảnh: chép tệp mới vào Api, đổi sha256 ở mã và bài test (luật ở VA-CLIENT).

### 2.12 Đồng hồ hũ sảnh của 324 — `BCR_BIGWIN_JP_GRAND` (plan 15/12, lead cổng duyệt; đã làm)

Lead cổng đã duyệt hướng (§8.1 câu 8): số lấy từ quỹ 324, phát trong khung 10000, dòng hũ mang số thật (bài học L4d). Mục này là dây và
cách làm. LVC = `T589/LobbyViewController.ts`, WMH = `WSMiniGamesHandle.ts` (G `T642`, H `T643`). Dòng ghi G / H khi hai client khác dòng.

Dây:
- **Khoá**: `lctp_baccarat_77778` ↔ `jackpotKeys ["BCR_BIGWIN_JP_GRAND"]`, `indexKey "0"` (`T588/JackpotConfigManager.ts:158-161`, G = H). Không
  ô C5 nào khác có khoá. `configJackpotsNode_c1fc081d.json` của cả hai client không có dòng `BCR` / `lctp` ⇒ bảng "Nổ hũ" không hiện 324,
  chỉ ô sảnh hiện.
- **Khung**: 10000 trên socket mini. WMH:151: `Js` có phần tử ⇒ `addListJackPot(Js)` (Hitclub phát thêm `GetJackpotData`); `Js` rỗng ⇒
  `onUpdateSlotJackPot(e.JsKt)` = `LVC.updateSlotJackpot(t, false)` (gắn ở LVC:814 G / :804 H). Hàm đó (LVC:1155-1172 G / :1149-1166 H) chạy
  `t.replace("\\", "")` rồi `JSON.parse(t)` ⇒ **`JsKt` phải là CHUỖI** chứa một đối tượng `{<id ô>: {<khoá>: số}}`. Nếu gửi chung một khung
  với các dòng `Js` thì `JsKt` không bao giờ được đọc ⇒ phải là khung riêng: `[5, {cmd:10000, Js:[], JsKt:"{\"lctp_baccarat_77778\":{\"BCR_BIGWIN_JP_GRAND\":N}}"}]`.
- **Đọc số**: `getJackpotSlotData` (LVC:1107 G / :1101 H) lấy `Number(o[key])`; khoá thiếu hoặc 0 ⇒ −1 ⇒ bị `getJackpotListByBetLevel` bỏ
  (≥ 0) ⇒ nhãn giữ nguyên. `updateJackpotWithGameIdLobby` (LVC:1118 G / :1112 H) cần `mapClickLobby.get(id)` và ô không "sắp ra mắt", rồi chạy
  số lên (`runAnimationMoneyWithColom`, `T024/GameUtils.ts:280`: lần đầu 1 s, sau đó 6 s; cùng số ⇒ đặt thẳng, không nháy).
- **Chỗ khác đọc 10000**: `JackpotsNode` → `JackpotContent.onReceiveMessageMiniGame` (`T588/JackpotContent.ts:39-50`) chặn `Js` rỗng;
  `JackpotsNode.updateSlotJackpot` chỉ đọc khoá đã khai báo. Mọi chỗ khác đọc `.Js` là lệnh 1300 / 1304 / 1500 / 1504 (KimCuong, Minipoker,
  CaoThap, Plinko, SlotCandy, SF, AVG, ThanTai). `WSLiveGameHandle.ts:94` là socket Live. ⇒ một khung `Js` rỗng không xoá gì.
- **Ô**: `jackPotType "SingleLarge"` + `jackPot [{x, y}]` ⇒ prefab `JackPotSingleLarge` (`_frompack/JackPotSingleLarge_dc1b3311.prefab`: một
  `cc.Label` "50,000,000", cỡ chữ 26, neo trái) đặt dưới ô (LVC:529-545 G / :560-574 H). `jackPotDefault` chỉ đọc khi ô "sắp ra mắt"
  (LVC:568 H), nhưng khi đó đọc mà không kiểm ⇒ ta vẫn gửi `[""]` để không có ô nào thiếu trường này.
- **Trước khi có số**, nhãn hiện "50,000,000" của prefab (đo e2e). Ô đóng gói chưa được báo số cũng hiện như vậy (ảnh e2e C7b: ô Tài Xỉu,
  Xóc Đĩa ghi "$ 50,000,000"). Socket mini chỉ đăng ký 10001 sau khi đăng nhập. Hồ sơ đời B không phát `jackpot_url`
  (`GameConfigManager.ts:894 G / :902 H`) ⇒ đường HTTP không chạy, chỉ còn socket.
- **Vị trí** (e2e trên hai bản ứng viên `_build/*-1512`: hồ sơ C7b có thêm trường hũ cho ô 324, khung đưa qua đúng `WMH.onExtensionResponse`):
  - Hitclub: ảnh `icon_tp_baccaratBigWin_big` (276 × 446) có sẵn hộp "$" ở đáy. Toạ độ `[-92, -141]` (bằng ô đóng gói `kts_9985` của
    Hitclub) đặt "123,456,789" đúng trong hộp.
  - Go88: ô 324 là ô mặc định (`addIconDefault`), không có hộp "$". Số đứng trần dưới tên ô; ở y −150 thì đè lên viền dưới.

Nguồn số — cùng nghĩa với biểu tượng Live của Sunwin (`LiveJackpotIcons.ReadIconPoolsAsync`, `/api100/gameapi/public/jackpot/all`):
- số là `game.live_round.jackpot_amount > 0` của ván mới nhất của 324, chỉ khi công tắc 324 mở;
- không có số ⇒ không có mục. Không bao giờ bịa số 0.

Đây cũng là đồng hồ bàn hiện (`jackpotAmounts`, `BaccaratLiveFrames.cs:101`), và là quỹ mà lần nổ chia ra (324 `ResultAmount`, V434).

Đề xuất mã (không migration, không mốc EF, không dùng số V):
1. `Platform.Protocol/Slots/SlotFrames`: thêm `LobbyKeyedJackpots(...)` dựng khung `{cmd:10000, Js:[], JsKt:<chuỗi>}`, kèm bản ghi
   `LobbyKeyedJackpot(TileId, Key, Amount)`. Chuỗi viết bằng `JsonObject`; id ô và khoá là hằng, không có `\`.
2. `ILobbyJackpotRows` thêm phần "có khoá":
   - Sunwin `NoLobbyJackpotRows`: không có;
   - đời B `SimmsJsonLobbyJackpotRows`: một mục 324 đọc như `LiveJackpotIcons` (lọc 324). Id ô lấy từ `C5GenerationBTables` (PageId của 324),
     khoá là hằng kèm `file:dòng`.
3. `SlotBoardState.Keyed`:
   - `ReadAsync` so sánh cả `Keyed` (số đổi ⇒ phiên bản mới ⇒ đẩy);
   - `AnyForTheLobby` tính cả `Keyed`;
   - `LobbyFrames()` trả 0–2 khung: khung `Js` trước, khung `JsKt` sau. Zone sảnh (`SlotJackpotWatch`) và câu trả lời 10001 gửi cả hai,
     theo cách các lệnh khác trả nhiều khung (`request.Connection.Enqueue(SocketConnection.Encode(...))`).
4. Ô 324 trong `SimmsJsonLobby`, theo từng client (bản ghi `ClientLobby` thêm toạ độ hũ, có thể không có):
   - Hitclub: `SingleLarge` tại `[-92, -141]`, `jackPotDefault [""]`;
   - Go88: theo câu Q2.
5. Dây Sunwin không đổi byte nào: không có mục có khoá thì khung như hôm nay.

Câu cho lead cổng:
- **Q1. Chưa có số** (công tắc 324 đóng, chưa ván nào ghi hũ, hoặc chưa đăng nhập): nhãn hiện "50,000,000" của prefab.
  - (a) Chấp nhận. Server không gửi số nó không biết, giống ô đóng gói chưa được báo số. **Em nghiêng (a).**
  - (b) Gửi `"0"` dạng chuỗi khi không có số (số 0 thì client bỏ qua) ⇒ nhãn hiện "0". Trái luật "không bịa số 0".
  - Gắn hũ vào ô chỉ khi đã có số thì không làm được: hồ sơ dựng một lần, lúc khởi động.
- **Q2. Go88**:
  - (a) Không gắn đồng hồ (ô mặc định không có hộp "$"). **Em nghiêng (a).**
  - (b) Gắn số trần dưới tên ô, toạ độ đo bằng e2e.
- **Q3. Mỗi lần trạng thái đổi, gửi lại cả hai khung** (đơn giản; cùng số ⇒ nhãn đứng yên; ô Tài Xỉu đổi `lRs` khoảng mỗi phút ⇒ khung `JsKt`
  lặp lại). Cách khác: chỉ gửi phần đổi, nhưng cần đếm phiên bản riêng cho từng phần. **Em nghiêng gửi cả hai.**

Verify:
- **GameHost, PostgreSQL thật, lọc theo tên bài, host đời B**:
  - 324 mở, có ván ghi `jackpot_amount` ⇒ 10001 trả khung `Js` (Trên Dưới mở), rồi khung `JsKt` đúng từng ký tự;
  - ván mới có số lớn hơn ⇒ khung được đẩy và mang số mới;
  - 324 đóng ⇒ không có `JsKt` (cả lúc 10001 lẫn khi đẩy);
  - chỉ có ván không ghi hũ ⇒ không có mục.
- **Host Sunwin**: 324 mở, có số ⇒ 10001 trả đúng một khung như hôm nay.
- **Protocol**: đọc chuỗi theo cách client đọc (bỏ `\` đầu tiên, `JSON.parse`, lấy số theo id ô / khoá).
- **Api**: ô 324 Hitclub có `SingleLarge [-92, -141]`; ô Go88 theo Q2; các ô khác không đổi.
- **Đột biến**:
  - `JsKt` gửi dạng đối tượng thay vì chuỗi ⇒ đỏ;
  - sai khoá ⇒ đỏ;
  - bỏ lọc công tắc ⇒ đỏ;
  - `ReadAsync` không so `Keyed` ⇒ không đẩy ⇒ đỏ;
  - Sunwin nhận mục có khoá ⇒ đỏ;
  - ô mất `jackPotType` ⇒ đỏ.
- **e2e**: bản ứng viên Hitclub với hồ sơ do Api dựng. Khung lấy từ đúng byte bài GameHost in ra, đưa qua `WMH.onExtensionResponse`, rồi chụp
  ảnh. Đếm vi phạm CSP, lỗi JS và số yêu cầu, so với lượt trước.

Lead cổng duyệt (15/12):
- Q1 **(a)**: chưa có số thì nhãn giữ "50,000,000" của prefab; không gửi `"0"`.
- Q2 **(a)**: Go88 không gắn đồng hồ. Muốn có thì phải chờ ảnh ô 324 đúng kiểu Go88 (có hộp "$"), rồi đo lại toạ độ bằng e2e.
- Q3: đồng ý, mỗi lần trạng thái đổi thì gửi lại cả hai khung.
- Điều kiện:
  1. Khung `Js:[]` + `JsKt` phải chạy được trên bản client ĐANG PHÁT HÀNH (Go88 `41bdc9a86`, Hitclub `a4589828e`; lead cổng đính chính 15/12).
     Đo số lỗi JS khi có khung mới so với khi không có: không được tăng. Tăng thì dừng, báo lead.
  2. 324 đóng ⇒ byte cổng gửi ra như hôm nay (cùng số khung, cùng nội dung 10000 / 10001); bài "324 đóng" khẳng định cả số khung.
  3. Số lấy từ đường đọc sẵn có, theo nhịp cũ; không truy vấn theo người chơi hay theo socket. Ghi câu SQL và nhịp.
  4. `ILobbyJackpotRows` và `SlotBoardState` dùng chung với Sunwin ⇒ chạy Architecture (FrozenSeams) và các bài khung sảnh Sunwin có sẵn, lọc
     theo tên bài; ghi tên bài ghim byte Sunwin.
  5. Sáu phép đột biến như đã liệt kê.

Đã làm (15/12):
- **Mã**:
  - `SlotFrames.LobbyKeyedJackpots` + bản ghi `LobbyKeyedJackpot(TileId, Key, Jackpot)`. Số ngoài [0, 2^53 − 1] ném lỗi ngay khi dựng bản ghi:
    bộ mã hoá chỉ chặn số trên dây, không thấy số nằm trong chuỗi `JsKt`.
  - Trong chuỗi, bộ viết JSON của cổng (`JavaScriptEncoder` mặc định) thoát `"` thành `\u0022`. Client nhận chuỗi đã được
    `JSON.parse` (WSHandlerBase.ts:417) giải thoát nên thấy `"` thường; `replace("\\", "")` không gặp `\` nào. Bài GameHost ghim đúng byte này.
  - `ILobbyJackpotRows.ReadKeyedAsync`: Sunwin (`NoLobbyJackpotRows`) trả rỗng. Đời B (`SimmsJsonLobbyJackpotRows`) lấy `LiveJackpotIcons`
    lọc 324: id ô là `PageId` của bàn `baccarat2` trong `C5GenerationBTables`, khoá là hằng `BaccaratBigWinKey`.
  - `SlotBoardState.Keyed` (so cả `Keyed` khi đọc), `AnyForTheLobby`, `LobbyFrames()` (0–2 khung). Zone sảnh và câu trả lời 10001 gửi các khung đó.
  - `ClientLobby.JackpotClocks`: Hitclub `{324: (-92, -141)}`, Go88 rỗng. Ô có đồng hồ được `jackPotType "SingleLarge"`, `jackPotDefault [""]`,
    `jackPot [{x, y}]`.
- **Câu SQL** (`LiveJackpotIcons.ReadIconPoolsAsync`, không đổi; hạn câu 2 s; `$1 = {305, 306, 324, 327, 329}`; 324 lọc trong C#):
  ```sql
  SELECT g.game_id, d.jackpot_amount FROM unnest($1::smallint[]) AS g (game_id)
    JOIN game.game_switch AS sw ON sw.game_id = g.game_id AND sw.open
   CROSS JOIN LATERAL (SELECT l.jackpot_amount FROM game.live_round AS l WHERE l.game_id = g.game_id AND l.jackpot_amount > 0
                        ORDER BY l.session_id DESC LIMIT 1) AS d
   ORDER BY g.game_id
  ```
- **Nhịp**: mỗi host đọc một lần cho mỗi lần `SlotBoard` đọc. Bơm sảnh đọc mỗi 2 s (`SlotBoard.Every`) khi còn ít nhất một zone sảnh theo dõi.
  10001 dùng bản đọc chưa quá 2 s, cũ hơn thì đọc lại. Không có câu nào theo người chơi hay theo socket.
- **Bài mới**:
  - `LobbyKeyedJackpotTests` (không cần PG): byte đúng của khung ba mục; đọc theo cách client đọc; −1, 2^53 và `long.MaxValue` bị từ chối.
  - GameHost (PG thật), `A_generation_b_lobby_is_told_324_s_jackpot_in_a_10000_of_its_own_only_while_its_switch_is_open_and_a_round_holds_one`:
    - 324 đóng ⇒ trước mốc (Tài Xỉu 1007) có đúng một khung 10000, nội dung ghim từng byte; `Keyed` rỗng; phiên bản không đổi;
    - 324 mở + một nhịp ⇒ khung các dòng, rồi khung `JsKt` 7654321;
    - ván 11 = 7.700.000, ván 12 không có hũ ⇒ 7700000;
    - zone sảnh mới gửi 10001 ⇒ nhận 2 khung;
    - 324 đóng lại ⇒ chỉ khung các dòng, sau đó không gì nữa.
  - `A_sunwin_lobby_is_told_no_keyed_jackpot_even_with_324_open_and_its_jackpot_recorded`, cả MessagePack lẫn JSON: Kim Cương mở, 324 mở và
    có số ⇒ đúng các dòng 202 đã ghim, rồi tới mốc 1009.
- **Bài khung sảnh Sunwin và đời B có sẵn** (lọc theo tên bài, 20/20):
  - `The_minigame_socket_logs_in_idempotently_ignores_subscriptions_it_does_not_serve_and_answers_pings_in_zone_simms`
  - `A_closed_game_answers_its_subscription_and_the_lobby_is_told_nothing_of_it`
  - `The_lobby_is_told_the_open_games_jackpots_each_row_naming_its_game`
  - `The_lobby_is_never_told_the_jackpots_of_a_game_its_wire_does_not_serve_even_open`
  - `A_jackpot_that_moves_is_pushed_to_the_zones_following_its_game_and_only_those`
  - `A_sunwin_host_s_10001_makes_no_lobby_icon_follow_tai_xiu`
  - `Every_result_carries_the_jackpot_label_and_whether_the_round_popped_and_sunwins_carries_none`
  - chín bài sảnh đời B: biểu tượng Live, mini slot 202 + Trên Dưới, Tài Xỉu, Mini Poker, ba bài biểu tượng Tài Xỉu, hai bài MD5.
- **Kiểm** (bản dựng `--no-incremental` sau đột biến, trên 7f0bafc8):

  | Lượt | Kết quả |
  |---|---|
  | Bài mới | 7/7 |
  | Bài khung sảnh có sẵn | 20/20 |
  | Api `GenerationBLobbyTests` + `GenerationBRestTests` | 21/21 |
  | Architecture (gồm FrozenSeams) | 98/98 |

  Dựng lại lên 9a5d008f: bản vá phần `backend/` trùng từng dòng; solution dựng lại; bài mới, Architecture và `GenerationBLobbyTests` chạy lại.
- **Đột biến** (`--no-incremental`, khôi phục bằng ghi lại từ bản sao scratchpad, mtime mới): 7 phép, đều đỏ.

  | # | Phép | Bài đỏ |
  |---|---|---|
  | m1 | `JsKt` là đối tượng | 2 |
  | m2 | sai khoá | 1 |
  | m3 | câu SQL bỏ `AND sw.open` | 1 |
  | m4 | `ReadAsync` không so `Keyed` | 1 |
  | m5 | Sunwin nhận mục có khoá | 2 (MessagePack + JSON) |
  | m6 | ô mất `jackPotType` | 2 |
  | m7 | trần số thành `long.MaxValue - 1` | 1 |
- **e2e** — Chrome headless riêng + DevTools; máy chủ tĩnh với CSP của cổng; hồ sơ do bản Api cuối dựng (`SimmsJsonProfile.Build`). Khung đưa vào
  đúng cửa socket mini (`WSHandlerBase.ts:231, 417`: `onWsReciveMessage({data})` với chữ đúng byte bài GameHost ghim). Hai mẻ, cách 3 s; cửa sổ
  đo 15 s. Lượt A: khung `Js` của hôm nay. Lượt B: khung `Js` + khung `JsKt` (7654321, rồi 7700000). Đặt một bộ đếm trên
  `WMH.onUpdateSlotJackPot`, chính là `LVC.updateSlotJackpot` đã gắn.
  - **Bản đang phát hành** (`C:\Hitclubgo88\Client\_served`, mọi tệp khớp `sha256.txt`: Hitclub 12323, Go88 12306):

    | Client | Lượt | Lỗi JS mới | Lời gọi `updateSlotJackpot` | Ném lỗi | CSP |
    |---|---|---|---|---|---|
    | Hitclub `a4589828e` | A | 13 | 0 | 0 | 0 |
    | Hitclub `a4589828e` | B | 13 | 2 (đúng hai chuỗi) | 0 | 0 |
    | Go88 `41bdc9a86` | A | 13 | 0 | 0 | 0 |
    | Go88 `41bdc9a86` | B | 13 | 2 (đúng hai chuỗi) | 0 | 0 |

    Lỗi giống hệt nhau giữa A và B, cùng ba loại, đều từ lời gọi HTTP lặp lại khi không có backend: `null.data` hai chỗ, `null.status` trong
    `updateSlotJackpot` do XHR gọi. **Điều kiện 1 đạt: không tăng.**
  - Hai bản đang phát hành **không vẽ ô sảnh nào** trong khung đo. Lỗi đầu tiên của `onLoad` là `sortTab` gãy ở `mapPrefabLobby.get("Icoline")`
    = `null`, vì prefab trong hai bản này mang tên có đuôi băm (`Icoline_e2d28446`, `JackPotSingleLarge_dc1b3311`…). Các bản ứng viên 1512
    mang tên trần. Lỗi có cả khi dùng hồ sơ của main, tức trùng từng byte bản C7b đang chạy. Đây là lỗi C2 đã biết của Hitclub (§2.11, điều
    kiện 3), và Go88 `41bdc9a86` cũng có. Không do bước này. Vì vậy nhãn 324 không đo được trên hai bản đó; đo trên bản ứng viên.
  - **Bản ứng viên** (`_build/*-1512`): nhãn Hitclub "50,000,000" → "7,700,000", nằm đúng trong hộp "$". Lỗi JS cuối cửa sổ A = B (Hitclub
    26 / 26, Go88 24 / 24), cùng ba loại như trên. Go88 không có nhãn (Q2). 0 vi phạm CSP.
- **Tải máy**:
  - trước khi dựng: CPU 76 %, RAM trống 6,0 GB (các làn khác đang chạy), nên dựng với `-m:2`;
  - lúc e2e: CPU 5 %, RAM trống 5,4 GB;
  - các tiến trình em khởi động (máy chủ tĩnh, Chrome) đã dừng hết.

### 2.13 C8 — vá client cho Tài Xỉu Jackpot, `FALLBACK`, công tắc (plan 15/12, lead cổng duyệt; vá CHỜ GÓI)

**Hiện trạng.** Host G = H; dòng ghi theo G, H khác thì ghi kèm.
- Scene của TXJ, `C5TaiXiuJackpotBuild`, chỉ có ở `_bundle/GameBundleConfig.ts:17` (scene → bundle `c5_taixiujackpot`). Bảy bàn kia có mặt
  thêm ở năm chỗ, TXJ thì không:
  - AD `C5Game` (20-28), `C5_SCENE` (29-37), `C5_SCENES` (38), `C5_SCENE_GAME` (39-47);
  - GD `SceneName` (G 138-144, H 139-145);
  - `T609/PopupSetting.ts` danh sách scene C5 (G :32 `B`, H :33 `N`).
- Mở scene TXJ thì AD:177-212 bỏ qua nó. Không đặt `GamePlayManager.gameID` từ `c5Config.taixiujp.gameId`, không `verifyToken`, không tắt
  nhạc sảnh, không lọc lời mời bàn (`filterInvites`), không bật lớp trong suốt cho video (`syncTransparent`). Bộ nghe cũng đặt lại vị trí
  nút mini game (AD:203-212), nhưng `autoMove` chạy ngay sau đó: làn Client đo 15/12, ở mọi bàn C5 nút về cùng chỗ, không khác gì thấy được.
  `PopupSetting` (G :226, H :242) không ẩn nút "Tự động sẵn sàng" như bảy bàn kia. "Chặn chat bàn chung" vốn ẩn: prefab tắt nó, `show` chỉ
  bật nó cho Xóc Đĩa / Bầu Cua (G `O` :25, :225-233; H `B` :26, :241-249) — làn Client đo 15/12.
- Không bị ảnh hưởng:
  - lịch sử: AD:350-366 lấy `gameId` từ `getConfig(key)`, không qua `C5_SCENES`;
  - bundle TXJ tự đọc cấu hình bằng khoá `taixiujp` (TXJ:9789, 11600; `getConfig`, :542). Server đã gửi khoá này từ C7a.
- `FALLBACK` (AD:49-134):
  - 6 bàn (không có `baccarat2`), mỗi bàn mang host nhà vận hành cũ (`gameland.today`, `stgame.win`, `vergo.dev`, `s2-tool.com`).
  - Chỉ dùng khi hồ sơ không có `c5Config` hoặc chuỗi hỏng (`tableSet`, AD:305-315). Hồ sơ đời B luôn gửi `c5Config` (C7a).
- Mỗi bundle cũng có bảng mặc định riêng với host cũ (vd. TXJ:118, 235). VA-CLIENT Go88 (bảng "Còn lại cho Pha 3") đã liệt kê nhóm này là
  "chưa vá".
- `FAQ_KEY` (AD:136-142) thiếu Bầu Cua, Roulette và TXJ; `faqKeyOf` (AD:389-396) cho chúng khoá mặc định `c5<tên trong C5Game>`. Đó là nút
  luật chơi, không thuộc C8, chỉ ghi lại; khoá TXJ sau V-C8-1: §8 câu 10.

**Đề xuất.** Server không đổi: `c5Config` đã có `taixiujp`, video đã tắt (C7a, `urlLive` ""). Vá client ghi vào VA-CLIENT của hai cổng, đánh
dấu CHỜ GÓI; làn Client gom và build (vá nhỏ, không build riêng):
- **V-C8-1** (AD): thêm `TaiXiuJp: "taixiujp"` vào `C5Game`. Thêm `C5TaiXiuJackpotBuild` vào `C5_SCENE`, vào `C5_SCENES`, và vào
  `C5_SCENE_GAME` (→ `TaiXiuJp`).
- **V-C8-2** (GD + PopupSetting): `SceneName.C5TaiXiuJackpot = "C5TaiXiuJackpotBuild"`; thêm vào danh sách scene C5 của `PopupSetting`.
- **V-C8-3** (AD): `FALLBACK` thành `{}`. Thiếu `c5Config` thì `getConfig` trả null như mọi khoá lạ, không gọi host cũ nào.

→ verify (làn Client, khi build): Preview hoặc e2e như C7b (Chrome headless riêng, hồ sơ local).
- Mở ô TXJ ⇒ scene `C5TaiXiuJackpotBuild`, `GamePlayManager.gameID` = `lctp_sicbo_77782`, có lời gọi `verifyToken`, nhạc sảnh tắt.
- Bảy bàn kia không đổi hành vi.
- Hồ sơ có `c5Config` ⇒ nhật ký mạng không có host nào của `FALLBACK`.
- Hồ sơ thiếu `c5Config` ⇒ không gọi host cũ, bàn không vào được (như hôm nay với khoá lạ).

**Câu hỏi:**
- **Q1 — nhạc nền TXJ**: A (khuyên): không thêm vào `C5_BG_MUSIC_SCENES`, như 6/7 bàn; chỉ Sicbo bật nhạc ngẫu nhiên. B: thêm như Sicbo,
  vì TXJ cũng là xúc xắc.
- **Q2 — `FALLBACK`**: A (khuyên): `{}`. B: giữ nguyên (host cũ chỉ được gọi khi hồ sơ hỏng).
- **Q3 — bảng mặc định trong 8 bundle**: A (khuyên): để Pha 3 của làn Client (không thuộc C8, chỉ chạy khi thiếu cấu hình). B: gộp vào C8.
- **Q4 — công tắc 320–435 ở hai cổng** (hôm nay đóng; luật "game xong thì mở" của cổng, chủ 14/12):
  - A (khuyên): lead mở 7 bàn (trừ 327) khi thấy đủ. Phía server đã đủ (C1–C7 đã lên), 7 bàn này không cần vá C8. Mở 327 sau khi bản client
    mang V-C8-1 phát hành.
  - Giới hạn: vào bàn trên client thật còn phụ thuộc sảnh. Hai bản đang phát hành không vẽ ô sảnh (C2 / C3, sửa ở ứng viên 1512), và chưa
    có e2e một bàn C5 trên client thật.
  - B: mở cả 8 sau khi phát hành.
  - Ô sảnh 321 / 327 / 323 của Hitclub: 321 vẽ bằng frame thật từ vá X1; 327 / 323 chờ `HitclubReleaseDrawsDefaultTile`, commit lật trên
    nhánh `client/goi-x` đi cùng lần phát hành gói X (C7b).

**Lead cổng duyệt 15/12: A cả bốn câu.**
- Vá V-C8-1..3 ghi CHỜ GÓI ở VA-CLIENT hai cổng ([`go88/VA-CLIENT.md`](go88/VA-CLIENT.md), [`hitclub/VA-CLIENT.md`](hitclub/VA-CLIENT.md), mục
  "Chờ gói … — C8 của làn Live đời B"): tệp:dòng của bản build `6c6370ff7` / `7c84fc633`, người chơi thấy gì khác, cách kiểm. Làn Client làm
  commit và gom vào lần build kế.
- Công tắc 7 bàn (320, 321, 322, 323, 324, 328, 435) mở 15/12 04:36Z trên hai cổng (lead cổng); 327 chờ bản phát hành mang V-C8-1.

### 2.14 Video tám bàn C5 — đã làm (đợt 4 phiếu 05, 26/12)

Trang phát của ta đứng giữa bundle và trang của nguồn: `https://<cổng>/live/c5/player.html`, bốn tệp nhúng trong Api
(`backend/src/Platform.Api/Dialects/SimmsJson/C5Player/`, phục vụ ở `SimmsJsonRest.C5Player.cs`). Không vá client.

**Vì sao cần nó.** Vé của nguồn chỉ phát trên tên miền của nguồn, nên hình phải nằm trong trang của họ; trang đó đọc vé một lần lúc nạp và
không hiểu tin của bundle. Khi có trang video, bundle giấu bảng tên, loa, xúc xắc, xu và điểm của nó rồi nhờ trang vẽ (`_applyChrome`,
`_pageNotify`, XD:4794-4860). Để trang nguồn thẳng vào `urlLive` thì mất cả các hình đó và tắt sau khi vé hết hạn.

**Luồng.**
1. Bundle nạp trang phát với `groupId`, `streamName`, `plaque=x,y`, `sound=x,y`, `enableSound`, và `token` của người chơi (XD:7162-7213). Trang
   không đọc `token`: gỡ khỏi địa chỉ ngay, không gửi đi đâu, `no-referrer` cho mọi yêu cầu.
2. `POST /gw/live/c5/stream-token {groupId, streamId, site}` ⇒ `{success: 1, data: {token, url}}`. Cùng tuyến với client Sunwin
   (`LiveEndpoints.Video.cs`), từ 26/12 api đời B cũng gắn nó. Không có vé, công tắc game đóng, hay lỗi: hình chờ, 5 giây hỏi lại.
3. Trang của nguồn nạp trong khung con: `sandbox="allow-scripts allow-same-origin"` (họ gọi `alert()` khi lỗi: bị chặn), tham số
   `stream-name, jwtoken, groupID, muted, isMuted, platform=browser`. Địa chỉ lấy từ `url` của vé, không ghi cứng.
4. Vé mới = khung mới nạp phía sau, câm, 3,5 giây sau mới tráo: mỗi 10 phút, khi có mạng lại, khi trở lại sau hơn 20 giây ẩn, và khi trang
   của Baccarat báo dừng (`video_paused_signal`): 6 giây sau khung trước, lần nào cũng dừng sớm thì giãn dần tới 60 giây.

**Lệnh.** Bundle → trang phát: `{type: …}` cùng origin, kiểm `source` và `origin`. Trang phát → trang nguồn: chuỗi `messagetogame://<lệnh>(…)`
với origin đích ghi rõ, chỉ năm lệnh có sẵn của họ: `soundOn`, `soundOff`, `setDealerName`, `setSessionId`, `setCountDown`. Họ `eval` phần sau
`//`: mọi tham số đi qua `plain()` (chữ, số, vài dấu) rồi `JSON.stringify`.

**Khung.** Toạ độ bảng tên, loa, xúc xắc là của hộp 713 × 405 của bundle (XD `_syncSoundHit`), co vừa rồi căn giữa. Khung nguồn 16:9 phủ kín
khung của ta, không để viền đen ở bàn khung rộng (Sicbo 640 × 309). Hình cắt từ atlas của client: `C5Player/SOURCES.md`.

**Tiếng.** Trình duyệt trên iPhone, iPad và Safari chỉ cho phát tiếng từ một lần chạm: ở đó trang bắt đầu câm và báo `c5SoundState` để nút loa
của game đúng trạng thái; chạm loa thì có tiếng. Khi đang có tiếng thì không tự đổi vé (khung mới sẽ câm).

**Còn thấy được:** trang nguồn tự vẽ biểu tượng loa và ô tên dealer của nó trong hình; bấm không tác dụng. Giấu được chỉ khi chạy mã của ta
trong trang họ: không làm.

**Cửa cổng.** `@genbRest` thêm `/live/c5/*` và đúng một đường `/gw/live/c5/stream-token`.

→ verify: `GenerationBC5ConfigTests` (hai cổng, cặp tên từng bàn viết tay, bốn tệp, 304, tên lạ 404), `GenerationBRestTests`, golden `api.hitclub`,
`DeployConsistencyTests.PortalDoor`. Trên client thật cục bộ (`e2e/genb-local.mjs`, ván giả, trang nguồn giả ở origin khác): NHAT-KY 26/12.
Chính lần chạy đó bắt được tuyến vé 404 ở api đời B, thứ mà bốn bài trên đều xanh.

### 2.15 Ảnh luật tám bàn C5 và Tài Xỉu Live (đợt 4 phiếu 05, 26/12)

Chữ và số ở `tools/faq-images/live.json`, mỗi dòng ghi nguồn trong mã luật; vẽ bằng `render.mjs`, khai ở `SimmsJsonRest.Faq.cs`. Bật cùng gói X
(`SimmsJsonFaq.ReleaseLoadsRemoteImages`, 26/12), như các ảnh luật khác.

| Bàn | Khoá client hỏi (`faqKey` rỗng) | Ảnh |
|---|---|---|
| 328 | `c5BaccaratLongBao` | `live-baccarat-long-bao-landscape` |
| 324 | `c5BaccaratBigWin` | `live-baccarat-landscape` |
| 320 | `c5RongHo` | `live-rongho-landscape` |
| 323 | `c5BauCua` | `live-baucua-landscape` |
| 321 | `C5XocDiaLiveBigWin` (chữ C hoa) | `live-xocdia-landscape` |
| 322 | `c5SicboBigWin` | `live-sicbo-landscape` |
| 435 | `c5Roulette` | `live-roulette-landscape` |
| 327 | `c5TaiXiuJp` | `live-taixiu-jackpot-landscape` |
| 2305 | `taixiuLive` (TXLiveController.ts, Go88 :604, Hitclub :602) | `live-taixiu-landscape`, `live-taixiu-portrait` |

- Tám bàn C5 chỉ mở popup ngang (`C5GameAdapter.showGuide`), nên không có ảnh dọc.
- Ảnh ghi tiền nhận về, gồm tiền cược (x1,96); bàn XD, BAC, BAC2, RLT in phần lời (1:0.96). Ảnh 321 có một câu nói rõ chỗ khác này.
- 2306 không cần ảnh: nút "?" mở popup có sẵn của client (`XDLiveController.ts:1658`). Khoá `xdstLive` chỉ có ở bản V2, sảnh không mở.
- Ảnh 2305 có mục HŨ từ 26/12; hai số trong ảnh lấy từ V811. Đổi mầm hoặc tỉ lệ góp thì sửa `live.json` rồi vẽ lại.

## 3. Luật: theo ảnh hay đề xuất

Luật chủ 14/12 (`H:\giao-viec\hitgo-CHUNG.md` §9): ảnh luật có thì bắt buộc theo, không tự sửa; ảnh không có thì lead chốt.

**8 bundle KHÔNG có ảnh luật** (đọc 15/12: tên mọi tệp của `subgames/c5_*/`, bảng chữ và ô ảnh của 8 tệp FairyGUI `_raw/*Gui.bin`, `atlas0`
của 8 bundle cùng `bcst01`, `sw0001`, các script). Hàng "LUẬT CHƠI" gọi `host.showGuide(cfgKey)` (vd. XD:11745) ⇒ AD:397-411 ⇒
`showPopupFAQRemote` tải ẢNH TỪ SERVER (`popupFAQRemoteConfig.url + URLs`, `T616/PopupFAQRemote.ts:136-143`; khoá AD:136-142, TXJ không có
khoá); Roulette mở hướng dẫn riêng. Hồ sơ hôm nay phát `popupFAQRemoteConfig: {}` (`API/Dialects/SimmsJson/SimmsJsonProfile.cs:72-76`) ⇒ bảng
luật rỗng. Thứ client CÓ hiện: tỉ lệ in trên bàn cược (ảnh atlas hoặc chữ FairyGUI) và bảng trả trong script. Mọi tệp (trừ `.meta`) giống
từng byte ở G và H (sha1). Ký hiệu: XD, BAC, BAC2, RLT in **lời** ("1:0.96" = nhận 1,96 gồm vốn); SBW in **tổng nhận** ("1:2" = nhận 2).

| Bàn | Từ client (tệp:dòng; không có ảnh luật) | Luật của ta / đề xuất (lead chốt) |
|---|---|---|
| 321 XD | bàn `xdlbw_board` (`Sprites/XocDiaGui_atlas0.png`): CHẴN / LẺ "1:0.96", 4 Trắng / 4 Đỏ "1:13.5", 3 Trắng / 3 Đỏ "1:2.7", Sấp Đôi "1:1.55"; `XD_BASE_PAYOUT` 1.96 / 14.5 / 3.7 / 2.55 gồm vốn (XD:7357-7365) | trùng: 19 600 / 145 000 / 37 000 / 25 500 phần vạn (`backend/src/Games.XocDia/C5Live/XocDiaC5LiveRules.cs:18-27`); phế 0 |
| 327 TXJ | bàn không in tỉ lệ; `TX_PAYOUT` 1.95 cả bốn cửa, Tài ≥ 11, không ngoại lệ bộ ba (TXJ:7403-7409, 7500-7512); hũ: cửa {1: Xỉu + Lẻ, 6: Tài + Chẵn}, đôi 1 hay 6 ở ô hũ và ba mặt đó trên bàn, chia theo tiền cược (TXJ:7412-7415, 7513-7519, 7556-7562) | trùng: 19 500 (`Games.TaiXiu/C5Jackpot/TaiXiuC5JackpotRules.cs:24`); hũ `TaiXiuC5JackpotSlot.cs:18-34`, chia theo tiền cược với quỹ lúc kết quả `TaiXiuC5JackpotRules.cs:76-80` |
| 323 BC | bàn không in tỉ lệ; lời = cược × số mặt (BC:9293-9299) ⇒ nhận 2 / 3 / 4 | trùng: `Games.BauCua/Paytable.cs:23-30` |
| 320 RH | bàn không in tỉ lệ; Rồng / Hổ 2, hoà trả nửa; Hoà 11; Hoà đồng hoa 51 (RH:9883-9899, 10750-10760) | trùng: `Games.RongHo/Live/RongHoLiveRules.cs:20-29` |
| 435 RLT | bàn `board2_flat`: ngoài "1:1", tá / cột "1:2", 0 "1:29"; mã 30 / 18 / 12 / 9 / 6 / 3 / 2 (RLT:6777-6804, 6911-6922); số may "x"+N, thẳng vào số may nhận N (RLT:11133-11136, 13444-13447) | trùng: `Games.Roulette/Paytable.cs:12-25`, `Live/RouletteLivePaytable.cs:14, 27` |
| 322 SBW | bàn `sicbw_table` (`Sprites/SicboBigWinGui_atlas_sw0001.png`): Tài / Xỉu / Chẵn / Lẻ "1:2", bộ ba bất kỳ "1:30", bão "1:150", đôi "1:9", cặp "1:6", mặt 2 / 3 / 4, tổng 4..17 "1:51 … 1:7"; `SICBW_ODDS` (SBW:4115-4139) | trùng: `Games.Sicbo/Live/SicboLivePaytable.cs:25-54` |
| 328 BAC | chữ `_raw/BaccaratGui.bin`: Con "1:1", Cái "1:0.95", Hoà "1:8", Con / Cái Đôi "1:11", Đôi bất kỳ "1:5", Đôi hoàn hảo "1:24-199"; Long Bảo không in, mã 2 / 1 / 2..31 (BAC:7888-7913) | trùng: `Games.Baccarat/LongBao/BaccaratLongBaoRules.cs:25-29, 104-108, 134-142` |
| 324 BAC2 | chữ `_raw/Baccarat2Gui.bin`: Con "1:1", Cái "1:0.95", Hoà "1:9", Đôi "1:12"; hũ "Nổ hũ khi có 1 bên thắng tự nhiên bằng K + 9 đồng hoa" (BAC2:11890-11897) | trùng: `Games.Baccarat/Live/BaccaratLiveRules.cs:27-31, 97-110` |
| "Siêu thắng lớn" (XD, BC, SBW, BAC) | chỉ hiện khi server gửi `multipliers` (vd. XD:9589-9596, 11184); bảng `XD_BONUS_TABLE` chỉ cho demo (XD:7367-7433); câu "Tỷ lệ siêu thắng lớn" là ô báo pha, không phải luật | **đề xuất giữ không trả** (XC2 = A như Sunwin): không ảnh nào ghi luật nó ⇒ lead chốt; không gửi `multipliers` thì client không hiện |
| Phế | bàn không ghi phế | 0 như Sunwin (`RakeBp` = 0 ở cả 8 luật) |

⇒ **Giữ gid 320–435 và luật đang chạy; không bản riêng cổng, không migration.** Bảng "LUẬT CHƠI" rỗng là chỗ hở người chơi thấy: §8 câu 10.

## 4. Đường tiền

- Không đường mới: 8 ghế đã đi qua `ILiveBetDesk` (`GH/Live/Shell/LiveBetDesk.cs:15`) — cược `game.Desk.BetAsync`, tip `game.Desk.TipAsync`
  (vd. `GH/XocDia/C5/XocDiaC5Seat.cs:218, 273`). Ký quỹ AK 73 `LiveRoundEscrow`, tham chiếu RK 32 `LiveRound`; tip AK 74 / RK 33
  (`backend/src/Platform.Core/Ledger/LedgerPrimitives.cs:79, 81, 250, 253`). Quyết toán do lõi Live, không do ghế.
- Phương ngữ đời B chỉ đổi **cách nói** kết quả đã có của bàn: mã từ chối, khung số dư. Không đổi ai được cược, cược bao nhiêu, khi nào.
- Số dư báo cho client chỉ đọc **sau** `COMMIT` (`CLAUDE.md` §3.2 ý 19): lấy từ câu trả lời của bàn (`said.Balance`) hay đọc lại sau 104, như
  321 / 323 / 435 đang làm. Đọc hỏng ⇒ không gửi số (không gửi 0 — ý 20); lần kể sau thử lại.
- "Chưa rõ" (`placement.MayBeTaken`) giữ như hôm nay: không nói gì, lần kể sau đọc lại cược của ván (103) — không báo từ chối, không gửi lại
  bằng khoá mới (ý 10).
- Công tắc game và lệnh cấm của admin chặn như trên Sunwin (cùng bàn).

## 5. Chỗ rẽ phương ngữ (đề xuất A, B để so)

Hôm nay `AddC5Live` / `MapC5Live` chạy giống nhau trên mọi host (`GH/Live/C5/C5LiveHosting.cs:31-56`; `backend/src/Platform.GameHost/Program.cs:66, 89`), không hỏi
cổng. Chỗ khác của đời B:

| # | Khác | Sunwin hôm nay | Đời B |
|---|---|---|---|
| D1 | xác thực socket game | vé agent của get-token (`C5LiveHosting.cs:127`, `IG/Live/LiveAgentTickets.cs`) | chữ ký `sg_` ⇒ `IIdentityService.AuthenticateSocketAsync`; từ chối thì `WhyLoginEndedAsync` chọn 198 (lạ / chưa có) hay 199 (đăng nhập đã hết, bị khoá) |
| D2 | vé lạ trên socket game | nhận, gửi `{"code":400,"user":"Anonymous"}`, đóng (`GH/Live/C5/C5LiveSocket.cs:55, 101-109`) | nhận, gửi `{"code":198}` hay `{"code":199}`, đóng |
| D3 | đăng nhập hết khi đang chơi | đóng `LoginEnded` (`C5LiveSocket.cs:169-172`) | gửi 199 rồi đóng |
| D4 | id bàn trên URL và trong lệnh | id ngắn `bc_77784`… (`C5LiveHosting.cs:114`) và hằng của từng ghế (8 chỗ, vd. `GH/XocDia/C5/XocDiaC5Seat.cs:70`) | `lctp_*` (bảng §1 của DOI-CHIEU §4.3); ghế so với id mà URL đã khớp |
| D5 | từ chối | `code 1` / 406 + chữ | mã theo bảng §2.3 của từng bundle (§7 C3) |
| D6 | số dư | chỉ 321, 323, 435 | cả 8: `balance` trong 100, và 102 sau cược nhận, tip nhận, 104 có tiền |
| D7 | xác thực chat | vé agent, lạ ⇒ 401 | chữ ký `sg_`, lạ ⇒ 401 |
| D8 | PING chat | bỏ, tự gửi PONG mỗi 30 s | đáp PONG cho mỗi PING (giữ cả nhịp 30 s) |
| D9 | `roundId` | có ở 320, 322, 324, 328, 435 | thêm ở 321, 323, 327 (§8 câu 6) |

- **A (đề xuất)** — một interface `IC5Dialect` trong `GH/Live/C5/`, chọn MỘT lần trong `SocketDialects` theo cổng (đính chính §9: không phải `AddC5Live`)
  (như `backend/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs:37-43`): `SunwinC5Dialect` = đúng hành vi hôm nay, `SimmsJsonC5Dialect` = cột "Đời B".
  `C5LiveSocket` mang dialect và id URL đã khớp; ghế gọi qua nó ở ba chỗ: lọc `gameId` (D4), từ chối (`socket.Refused(lý do, khung Sunwin)` —
  Sunwin trả nguyên khung Sunwin, đời B dựng mã của bundle), số dư (`socket.TellsBalance` — Sunwin giữ đúng 3 bàn như hôm nay). Lý do từ chối
  đã có kiểu (`LiveBetRefusal`, `LiveTipRefusal`; `backend/src/Platform.Core/Live/LiveBetAdmission.cs:37-68`) ⇒ bảng mã đời B tra theo kiểu,
  không theo chữ. Được: một chỗ chọn, Sunwin không đổi byte, một bảng mã cho mỗi bundle. Mất: ghế 8 bàn phải sửa (vài dòng mỗi ghế).
- **B** — một bộ lọc khung ra ở `C5LiveSocket` (đời B viết lại `code 1` thành 4xx, chèn 102…). Ghế không đổi; nhưng chỉ có CHỮ để biết lý do
  ⇒ tra theo chữ, sai im lặng khi ai sửa câu chữ. Không đề xuất.

Bí danh `lctp_*` đặt trong phương ngữ đời B, không đổi id Sunwin (DOI-CHIEU §7.2 câu 3; không đổi được hồ sơ sang id ngắn vì LSC:6-13 chọn
prefab theo chuỗi con).

## 6. Migration

**Không cần.** §3: client không có ảnh luật C5, tỉ lệ trên bàn trùng luật đang chạy ⇒ giữ gid 320–435 (không bản riêng cổng 2000 + gid,
[`README.md`](README.md) §5); công tắc đã có trên mọi database; không bảng mới (lịch sử đọc `LivePlayerRoundReader` đã có). Nếu lead chốt khác ở
§8 (vd. trả Siêu thắng lớn) thì đó là luật mới ⇒ em xin số trong dải V603–V609 trước khi viết.

## 7. Các bước C1–C8 (gộp được riêng)

Mỗi bước có mã: test trên PostgreSQL thật (`live-pg-test`, 55464), build `-nodeReuse:false`, lọc theo tên bài (không chạy cả lớp
`SocketGatewayTests`), và bộ C5 Sunwin hiện có chạy lại không sửa dòng nào (`SocketGatewayTests.C5Live`, `.XocDiaC5*`, `.TaiXiuC5Jackpot*`,
`.C5Budget`, `.C5JackpotMoney`, `C5ChatSocketTests`, `*LiveFramesTests` của 8 bàn). Đột biến chỉ ở chỗ mới, khôi phục bằng ghi tệp mới rồi
build `--no-incremental` (`CLAUDE.md` §4).

**C1 — chỗ rẽ + xác thực + bí danh (D1–D4 phía host).** `IC5Dialect` (§5 A), Sunwin = hôm nay; đời B: `AuthenticateSocketAsync`, 198 / 199,
bảng 8 `lctp_*`. → verify: host đời B (cấu hình `SimmsJson`), mỗi bundle một bài đi thật JSON: `?token=<sg_>&tableId=…&gameId=lctp_*` ⇒ 100;
chữ ký lạ ⇒ 198 rồi đóng; đăng nhập đã đăng xuất ⇒ 199; host Sunwin: `lctp_xocdia_77786` ⇒ 404, vé agent như cũ. Đột biến: (a) đời B nhận vé
agent ⇒ đỏ; (b) bỏ một dòng bí danh ⇒ 404 ⇒ đỏ; (c) đời B gửi lại 400 Anonymous ⇒ đỏ.

**C2 — ghế lọc theo id URL (D4 phía ghế).** 8 ghế so `gameId` của lệnh với id mà URL đã khớp. → verify: đời B, mỗi bundle: 200 ⇒ 103 và
một ký quỹ AK 73 trên PG (đếm bút toán RK 32 của ván); Sunwin không đổi. Đột biến: một ghế giữ hằng cũ ⇒ bài đời B của bàn đó đỏ (lệnh bị bỏ, không 103).

**C3 — từ chối theo bảng của bundle (D5).** Bảng §2.3 → mã (đề xuất ở §8 câu 3). → verify: đời B, mỗi bundle: cược sau giờ đóng ⇒ 409;
không đủ tiền ⇒ 406 / 413 theo bundle; dưới mức / cửa lạ ⇒ mã bỏ-cược-chờ của bundle; không bài nào nhận `code 1`; Sunwin: bài từ chối cũ
xanh nguyên. Đột biến: bảng trả `code 1` ⇒ đỏ; BAC2 trả 407 cho "quá mức" ⇒ đỏ (bài khẳng định 407 không bao giờ ra ở BAC2); TXJ trả 403 ⇒ đỏ.

**C4 — số dư (D6), `roundId` (§8 câu 6).** Đời B: `balance` trong 100 ở cả 8; 102 sau cược nhận (`said.Balance`), tip nhận, và sau 104 có tiền (đọc sau `COMMIT`).
→ verify: đời B, 320 / 322 / 324 / 327 / 328: cược ⇒ 102 đúng số DB; thắng ⇒ 104 rồi 102 bằng số dư đọc từ DB; đọc hỏng ⇒ không 102 (không
số 0); 321 / 323 / 327: 100 / 101 / 104 mang `roundId` = số ván Dealer (§2.7). Sunwin 5 bàn đó: không `balance`; Sunwin 321 / 323 / 327: không `roundId`
(bài khẳng định). Đột biến: bỏ 102 sau thắng ở một bàn ⇒ đỏ; Sunwin bật số dư ⇒ bài Sunwin đỏ; đời B bỏ `roundId` ở 101 ⇒ đỏ.

**C5 — chat (D7, D8)** — đã làm, §2.8. → verify: đời B: chữ ký đúng ⇒ `BACK_ROOM_DATA`; PING ⇒ PONG trong một vòng; chữ ký lạ ⇒ 401. Sunwin: PING vẫn bị bỏ
(bài `C5ChatSocketTests` có sẵn). Đột biến: đời B không đáp PING ⇒ đỏ.

**C6 — REST lịch sử + xếp hạng** (C6a lịch sử, C6b xếp hạng đã làm, §2.9; C6c tip còn lại). 8 nhánh `lctp_*` trong `SimmsJsonRest.History.cs` (đọc `LivePlayerRoundReader`, chỉ ván của phiên), ô
`_source` theo từng script ô (§2.5, đọc trước khi viết, chữ ghi vào hợp đồng; TXJ viết theo ô Sicbo, BAC2 theo ô Long Bảo vì LSC:6-13 chọn
prefab như vậy); xếp hạng `top/` và `top-jp/` (ngày, tuần theo lịch nghiệp vụ).
→ verify: PG thật: ván của người chơi hiện, ván người khác không; `created_time_ts` đúng mili giây; tuần từ thứ Hai 00:00 Việt Nam. Đột biến:
một nhánh trỏ sai gid ⇒ đỏ.

**C7 — hồ sơ `c5Config`, Caddy, sảnh.** (C7a hồ sơ + Caddy: đã làm, §2.10; C7b ô sảnh: đã làm, §2.11; đồng hồ hũ sảnh của 324: đã làm, §2.12.) `c5Config` 8 khoá (`xocdialbw`, `taixiujp`, `bauCua`, `rongHo`, `rouletteBigWin`, `sicboBigWin`,
`baccarat`, `baccarat2`), mỗi khoá đủ ô bundle đọc (`C5Config`, XD:7084-7213: `tableId, wsGame, urlSocketChat, urlLive, urlLivePath,
urlApiAuthLive, minBet, maxBet, limitSessionIdle, balanceRequiredToChat, remainTimeLockBet, gameId`…), URL trỏ host cổng; Caddy cổng thêm
`/ws/c5-live /ws/c5-chat` vào `@genbSockets` (`deploy/portal/Caddyfile:61`) + `DeployConsistencyTests`; ô sảnh theo §8 câu 5. → verify: bài hợp
đồng hồ sơ (tên khoá từng ký tự, `wsGame` có `{{token}}` và `{{tableId}}`, tiền tố phòng chat đúng hằng của bàn); bài Caddy. Đột biến: đổi
`wsGame` → `wsgame` ⇒ đỏ; bỏ đường khỏi Caddyfile ⇒ đỏ.

**C8 — vá client (làn Client) + video + mở.** Vá host: thêm `C5TaiXiuJackpotBuild` vào `C5_SCENE` / `C5_SCENES` / `C5_SCENE_GAME` (AD:29-47)
và GD; bỏ host nhà vận hành cũ ở FALLBACK (AD:49-134; `CLAUDE.md` §7: được sửa thẳng). Video theo §8 câu 4. Mở công tắc theo §8 câu 7.
→ verify: build client, ô TXJ mở `c5_taixiujackpot` chế độ thật; nhật ký mạng không còn host cũ; chủ thử trên client thật hai cổng.
Trạng thái 15/12: plan duyệt, vá V-C8-1..3 CHỜ GÓI ở VA-CLIENT hai cổng; 7 bàn mở, 327 chờ phát hành (§2.13). Làn Client đã commit ba vá
trên hai nhánh client (Go88 `fd806d6ac`, Hitclub `3af144a63`), Preview đạt hai cổng; chờ lần build gộp kế.

## 8. Câu lead chốt

1. **Chỗ rẽ — A hay B** (§5). Em đề xuất A.
2. **Sửa ghế dùng chung với Sunwin** (C2–C4 chạm 8 ghế Sunwin, byte Sunwin giữ nguyên, có bài chứng minh): lead cổng duyệt là đủ, hay cần lead
   chung + chủ như "thân dùng chung" của Volta (DOI-CHIEU §7.2 câu 4)?
3. **Bảng mã từ chối** (đề xuất, mỗi ô là mã đời B): đóng cược ⇒ 409 (cả 8) · thiếu tiền ⇒ 413 (XD, BC, RH, BAC), 406 (TXJ, SBW, RLT, BAC2) ·
   quá mức cửa / ván ⇒ 407 (TXJ, SBW, RLT), 408 + chữ (XD, BC, RH, BAC, BAC2 — BAC2 không bao giờ 407) · cửa lạ, dưới mức, không chẵn đơn vị,
   cửa loại trừ ⇒ 405 (TXJ, SBW, RLT), 408 + chữ (còn lại) · admin cấm, hệ thống bận ⇒ 402 (TXJ, SBW, RLT), 408 + chữ (còn lại) · tip hỏng ⇒
   412 (TXJ, SBW, RLT), 413 khi thiếu tiền, còn lại 400 + chữ. Không dùng {401, 403, 411, 414, 415} (bundle coi là lỗi nặng, thôi nối).
4. **Video**: (a) đợt đầu tắt (như 2305 / 2306); (b) trang player tự host ở `urlLive + urlLivePath` lấy vé V-B đã có trên DB cổng (relay mang
   vé; hình KHỚP ván vì cùng bàn Sunwin — khác 2305 / 2306) + CSP `frame-src`. Em nghiêng (b) ở bước sau C8, đợt đầu (a).
5. **Ô sảnh C5**: sảnh đóng gói không có ô C5 ⇒ phải phát `configLobby.lobbyInfo` (cả danh sách, không trộn được với bản đóng gói). Ai làm —
   làn này, làn Đăng nhập sảnh, hay lead? Biểu tượng cho 7 ô ngoài `lctp_baccarat_77778` chưa thấy trong client.
6. **`roundId` ở 321, 323, 327** (ta không gửi): XD / TXJ chỉ tăng số phiên "#N" và dọn cửa khi `roundId` đổi (XD:11154-11158, 11485-11490;
   TXJ cùng mẫu); dọn theo pha cược vẫn chạy (XD:11151-11153); BC khử trùng kết quả bằng `roundId` hoặc mặt (BC:10248-10252). Đề xuất: thêm
   `roundId` (id ván của ta) ở 100 / 101 / 104, CHỈ phía đời B, trong C4 — rẻ, và số phiên người chơi thấy mới chạy.
7. **Công tắc 320–435 trên DB hai cổng**: trạng thái hôm nay em không xem được (không SSH). Đề xuất: lead kiểm; đóng tới khi C1–C7 lên và chủ
   thử; mở theo luật "game xong thì mở" của cổng.
8. **Đồng hồ hũ sảnh `BCR_BIGWIN_JP_GRAND`**: đề xuất lấy quỹ hũ 324 của DB cổng, phát trong khung hũ sảnh 10000 — bước nhỏ sau C7.
9. **Xếp hạng**: bàn ảo của C5 (đua ảo, chủ 13/11) có hiện ở xếp hạng đời B không, và tab tuần tính thế nào cho bàn ảo?
10. **Bảng "LUẬT CHƠI" rỗng** (§3: client tải ảnh luật từ server, hồ sơ phát `popupFAQRemoteConfig: {}`). C5 mở popup NGANG (AD:407,
    `Orientation.Landscape`) nên không vướng chỗ hở ảnh dọc của mini game (`SimmsJsonProfile.cs:72-75`). Đề xuất: đợt đầu để rỗng; sau đó phát
    ảnh luật ta tự làm theo luật đang chạy. Không đổi luật. Khoá ảnh của một bàn (`showGuide`, AD:397-411): `faqKey` của `c5Config` nếu
    khác rỗng (AD:399), không thì `FAQ_KEY` (5 bàn, AD:136-142), không thì `faqKeyOf` (AD:389-396: `c5BauCua`, `c5Roulette`; TXJ
    `c5TaiXiuJp` từ V-C8-1 — trước vá TXJ rơi xuống `gameId` `lctp_sicbo_77782`; làn Client đo trên Preview 15/12).
    - Ảnh đã vẽ 26/12, còn tắt: §2.15.
    - Chốt 15/12 (làn Live đời B, trả lời làn Client): dùng khoá mặc định của client cho cả 8 bàn, `faqKey` để rỗng như C7a. 327 chỉ mở
      khi bản mang V-C8-1 phát hành, nên khoá trước vá không tới người chơi.
11. **Siêu thắng lớn** (DOI-CHIEU §7.1 câu 6, trước ghi là câu cho chủ): client không có ảnh luật nó ⇒ theo luật chủ 14/12 thành câu của lead.
    Đề xuất giữ không trả, không gửi `multipliers` (§3).

### 8.1 Lead cổng chốt 15/12

1. **A** (IC5Dialect). B loại: tra theo chữ thì sai im lặng.
2. Ghế dùng chung: **lead gốc trả lời 15/12 — C2–C4 làm được**, lead cổng + lead gốc duyệt là đủ, không hỏi chủ (dây Sunwin giữ nguyên, tiền vẫn
   qua `ILiveBetDesk`). Điều kiện BẮT BUỘC của lead gốc: (1) dialect chọn MỘT lần lúc dựng host (`AddC5Live`, từ `WireDialects`); ghế không rẽ
   theo tên cổng, không kiểm "is Sunwin" (`CLAUDE.md` §9); (2) bộ C5 Sunwin chạy lại KHÔNG sửa dòng nào, ở CẢ MessagePack lẫn JSON, cộng bài
   khẳng định byte: khung Sunwin của 8 bàn trùng từng byte trước / sau (mở ván, kết quả, từ chối cược, số dư ở 3 bàn đang báo), cộng bài
   "không `roundId` / `balance` ở các bàn hôm nay không gửi"; (3) đột biến ghi NHAT-KY: (a) cắm dialect đời B vào host Sunwin ⇒ bộ Sunwin đỏ,
   (b) `SunwinC5Dialect` đổi một mã từ chối ⇒ bài byte đỏ; (4) ánh xạ `LiveBetRefusal` → khung Sunwin giữ đúng khung hiện tại cho MỌI giá trị
   enum, kể cả giá trị mới — bài lặp toàn enum, cùng bài hoặc cạnh bài 8 bundle của câu 3; (5) bước nào buộc phải đổi một byte dây Sunwin ⇒
   DỪNG, báo lead cổng (lead gốc hỏi chủ). Mỗi bước C2–C4 gửi lead cổng kèm các số trên; lead cổng soát, rồi lead gốc soát đường tiền một vòng.
   Build + PG 55464 của làn được chạy từ C1 (lead cổng 15/12): `-nodeReuse:false`, lọc tên bài, một tiến trình test một lúc, đo tải trước /
   giữa / sau.
3. Bảng mã **DUYỆT**, hai điều kiện: (a) bảng là một hàm tra theo KIỂU (`LiveBetRefusal` / `LiveTipRefusal`) cho từng bundle; một bài liệt kê
   MỌI giá trị enum × 8 bundle khẳng định không ô nào ra `code 1`, không ô nào ra {401, 403, 411, 414, 415}, BAC2 không bao giờ ra 407 — thêm
   kiểu từ chối mới mà quên bảng ⇒ đỏ; (b) tip hỏng ra 400 + chữ — **đính chính 15/12 (C3, lead cổng đồng ý):** người chơi THẤY chữ, 400 hiện
   `message` ở XD, BC, RH, BAC, BAC2 (dòng ở §2.6). Bản đầu viết "XD im vì không có `default`" — sai: XD có `case 400` (7313-7315).
   (c) C3, lead cổng chốt 15/12: `SessionEnded` vào nhóm admin cấm / bận (402; 408 + chữ), không 415; RLT "tối đa 32 số" = quá mức ván ⇒ 407;
   khung huỷ ván Sicbo: đời B `{code:418}` + chữ (lead chọn B có điều kiện, đủ 4 điều kiện, số đo ở §2.6). Bảng đã làm: §2.6.
4. Video: đợt đầu **(a) tắt**. (b) là bước riêng sau C8, plan nhỏ gửi lead trước. (b) đã làm 26/12: §2.14.
5. Ô sảnh: **làn này, bước C7b**, phối hợp làn Phương ngữ (chủ `SimmsJsonProfile` / sảnh). `lobbyInfo` dựng TỪ tệp sảnh đóng gói của client
   cộng 8 ô C5; bài so: mọi ô không phải C5 giống từng ô bản đóng gói, mỗi cổng một tệp, sai một ô ⇒ đỏ. Biểu tượng 7 ô: tìm trong 8 bundle /
   atlas trước; không có thì báo lead, không tự vẽ, không mượn ảnh khác. Chủ đã bảo "mở hiện full".
6. `roundId` ở 321, 323, 327: **DUYỆT**, chỉ đời B, trong C4; bài khẳng định Sunwin không có ở 3 bàn đó. C4 (lead cổng 15/12): giá trị là
   **số ván Dealer** dạng chuỗi, không phải id ván của ta như đề xuất ở §8 câu 6 — lý do và bằng chứng không quay vòng ở §2.7.
7. Công tắc (lead kiểm chỉ đọc, cả hai cổng): 320, 321, 322, 323, 324, 327, 329 đóng bởi V356; 328, 435 đóng bởi V450. Giữ đóng tới khi C1–C7
   lên main và deploy; rồi mở theo luật "game xong thì mở". 329 không bundle ⇒ không mở.
8. Đồng hồ hũ sảnh từ quỹ 324, khung 10000: **DUYỆT**, bước nhỏ sau C7; dòng hũ phải có `J` thật (bài học L4d).
9. Xếp hạng: ĐÚNG cách Sunwin xếp C5, cùng nguồn, cùng luật bàn ảo; tuần từ thứ Hai 00:00 Việt Nam qua `BusinessCalendar`; không luật riêng cổng.
10. LUẬT CHƠI: đợt đầu rỗng; ảnh tự làm là việc sau, gửi lead danh sách nội dung từng ảnh trước.
11. Siêu thắng lớn: giữ không trả, không gửi `multipliers`; không migration.

Thêm: §9 đúng (lead báo làn Phương ngữ về cửa `at_` ở Bắn Cá). Thứ tự gộp C1 → C7 từng bước, công tắc đóng suốt. Sửa `SimmsJsonRest.History.cs`
/ `SimmsJsonProfile.cs` thì thêm ở CUỐI khối (như L4d).

## 9. Đính chính tài liệu

DOI-CHIEU §7.2 câu 2 đề xuất xác thực đời B qua `AuthenticateAccessTokenAsync` (cửa của `VoltaChatSocket.cs:312`). Sai cho đời B: token
client đưa là chữ ký socket `sg_…` (`SimmsJsonWireModels.cs:41, 47`), cửa đó chỉ nhận `at_…`
(`backend/src/Platform.Infrastructure/Identity/PostgresIdentityService.cs:668-673`) ⇒ từ chối mọi người chơi. Cửa đúng:
`AuthenticateSocketAsync` (:691-712), như socket card đời B (`backend/src/Platform.GameHost/Realtime/SocketSession.cs:575`). Áp cho cả C5, Volta và Bắn Cá đời B.

**Chỗ chọn dialect C5 (C1, 15/12):** `SocketDialects.AddSunwin` / `AddSimmsJson` (lớp cổng), đúng như `ITaiXiuWire`; KHÔNG phải `AddC5Live`
như §5 A và §8.1 câu 2 (1) viết. `PortalNeutralityTests` R2 cấm gọi `WireDialect` / `WireDialects` ngoài lớp cổng
(`backend/tests/Platform.Architecture.Tests/PortalNeutralityTests.cs:6-20, 98-139`). Ý của điều kiện giữ nguyên: chọn một lần lúc dựng host,
host thiếu dialect thì không khởi động, ghế không hỏi cổng nào.
