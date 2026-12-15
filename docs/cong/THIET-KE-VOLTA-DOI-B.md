# Thiết kế: Volta đời B (Hitclub, Go88) trên bản 313 `Classic`

Ngày: 2026-12-15 · Trạng thái: HIỆN HÀNH — lead cổng DUYỆT 15/12 (§8.1); làm sau C5 C1–C7. Việc 3 của làn Live đời B (`H:\giao-viec\hitgo-live-doi-b.md`).
Cho client đời B chơi Volta `sb_volta` trên bản 313 `Classic` đang chạy cho Sunwin: cùng luật, cùng lớp tiền Live chung, trận và kết quả
lấy qua relay như hôm nay. Gốc: [`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §5, §7.2 câu 4. Cùng khuôn với
[`THIET-KE-C5-DOI-B.md`](THIET-KE-C5-DOI-B.md); xác thực dùng chung kết luận của nó (§9 bên đó).

Mục lục: 1 Phạm vi và ranh giới · 2 Dây lấy từ client (G và H) · 3 Luật · 4 Đường tiền · 5 Chỗ rẽ phương ngữ · 6 Migration ·
7 Các bước V1–V7 · 8 Câu lead chốt · 9 Đính chính tài liệu

Viết tắt. Client: **G** = Go88 (`H:\out\go88_moi_PROJECT\assets`), **H** = Hitclub (`H:\out\hitclub_PROJECT\assets`). **Mã Volta của client
giống hệt ở G và H, cùng số dòng.** Đo 15/12: 18 tệp so sau khi thay mọi `T###` bằng cùng một chữ, 0 dòng khác. Thư mục của H = thư mục
của G cộng 1, trừ `T125` và `T607` (giữ nguyên). Vì vậy số dòng dưới đây ghi một lần, đúng cho cả hai; thư mục ghi theo G. Đường dẫn tính
từ `assets/scripts/`, riêng `subgames/…` tính từ `assets/`:
- **VCM** `T768/VoConfigManager.ts` · **RVC** `T607/RMCVoltaConfig.ts` · **VLS** `T765/VoLoginScene.ts` · **VHM** `T753/VoGameHTTPManager.ts`
- **VWH** `T753/VoWebSocketHandle.ts` · **VVC** `T762/VoVoltaController.ts` · **VUI** `T751/VoUserInfo.ts` · **VLV** `T759/VoLSCView.ts`
- **VLI** `T763/VoLSCItem.ts` · **VPHM** `T763/VoPopupHistoryMatches.ts` · **VU** `T760/VoUtils.ts` · **VPL** `T125/VoltaPlugin.ts`
- **VCC** `subgames/vo/scripts/T755/VoChatController.ts`

Mã host của client thì G và H khác dòng; ghi cả hai:
- **MCGH**: G `T642/MessageCardGameHandler.ts`, H `T643/…`.
- **MGN**: `T589/MiniGameNode.ts` ở cả hai.
- **CPM**: G `T641/CommonPrefabsManager.ts`, H `T642/…`.
- **LVC**: `T589/LobbyViewController.ts` ở cả hai.

Mã của ta: **VO/** = `backend/src/Platform.GameHost/Games/Volta/` · **VCR** `VO/Classic/VoltaClassicRoutes.cs` · **VCB**
`VO/Classic/VoltaClassicBodies.cs` · **VCF** `VO/Classic/VoltaClassicFrames.cs` · **VPG** `VO/VoltaPages.cs`.

## 1. Phạm vi và ranh giới

- **Làm**:
  - Volta `sb_volta` cho hai cổng đời B, chạy trên bản 313 `Classic`: REST `/volta/*`, socket trận `/ws/volta`, chat trên socket mini đời
    B, khối `voltaConfig` trong hồ sơ, đường Caddy của cổng, ô sảnh, vá client (qua làn Client).
  - `sb_volta` ↔ 313: một–một, không thêm bản.
- **Không làm**: 325 `Balance` (không client đời B nào có); bản mới; nguồn mới.
- **Trận và kết quả đã có trên DB của cổng**:
  - relay mang `volta_match` và `volta_feed` (`backend/src/Platform.Infrastructure/Games/Live/Relay/LiveRelayContract.cs:24-25`);
  - 313 nằm trong danh sách game relay (`backend/src/Platform.Infrastructure/Games/Live/LiveFakeFeed.cs:28`);
  - host của cổng đã đăng ký bản 313 (`backend/src/Platform.GameHost/Games/Live/LiveGameCatalog.cs:28`).
  - Còn thiếu: đường Caddy và dây đời B.
- **Sunwin không đổi byte nào** (§5). Riêng chỗ bỏ `token` khỏi 302 dùng chung cho mọi cổng, nhưng trang Sunwin không gửi `token` nên
  `Location` của Sunwin vẫn như cũ (§7 V1).
- **Ranh giới với C5 và L5**: không chung mã. Có ba tệp cả ba việc cùng chạm, đều thêm ở CUỐI khối:
  - `ZoneCommands.ForGenerationB`: lệnh chat ở V5;
  - `SimmsJsonProfile.cs`: `voltaConfig` ở V6;
  - `deploy/portal/Caddyfile`: V6.
- **Thứ tự**: làm Volta sau C1–C7 của C5, trừ khi lead chọn khác (§8 câu 7).

## 2. Dây lấy từ client (G và H)

| Mảng | Client | Ta hôm nay (Sunwin) | Đời B cần |
|---|---|---|---|
| Id, cách vào | `GAMEID.VOLTA = "sb_volta"` (MCGH G:185 / H:186). Ô sảnh mở `VoMainScene`. Hằng ở `T589/LobbyConstants.ts`: G:71, 134 / H:72, 135 | 313 `Classic` | `sb_volta` ↔ 313 |
| Setting | `urlSetting` ghi cứng tới `gali.sb21.net` / `gali-stg.sportb2.com` (VCM:55-61). Đọc `domains.expose/betting/socket/urlVideoJS` (thêm `?link=`), `balance.*`, `isUpdateMoneyFromG` (VCM:78) | `/volta/setting` trả `domains` về ta, và `updateBalance` (VCB:75-90) | **Không đổi thân.** `balance.refreshAPI` chỉ được gán, không ai đọc (VCM:37, 78). `isUpdateMoneyFromG` mặc định `true` (VCM:44). Vá client: setting cùng origin — đã có, là V14 của làn Client (§7 V6, V7) |
| Ghép URL | `expose` + `voltaConfig` của hồ sơ, ghép đè lên mặc định (RVC:3-21; VCM:108-122) | nhóm REST `/volta` (VCR:37-52) | Trùng đường, trừ hai chỗ. **get-live-link** ra `/volta/volta/streaming/…` ⇒ hồ sơ đè `urlGetLivestream`. **socket** ra `…/ws/volta/ws?…` ⇒ hồ sơ đè `urlWebSocket` (V6) |
| Xác thực | Chỉ có token sảnh `GamePlayManager.token` = chữ ký `sg_`: header `token` và query `token` (VHM:195-198, 283-289), và `?token=` trên URL socket (RVC:16). Token lạ ở `getUserByToken` ⇒ "Xác thực tài khoản thất bại!" rồi về sảnh (VLS:69-89) | vé agent qua `LiveAgentTickets` (VPG:17-21, 43) | `sg_` ⇒ `AuthenticateSocketAsync`. Lạ ⇒ 401 (V1) |
| Mã HTTP | **GET**: 500 ⇒ báo lỗi; ≥ 418 (cả 503 và 429) ⇒ popup bảo trì rồi về sảnh; 404–417 ⇒ chữ bảo trì; 400–403 ⇒ báo lỗi (VHM:151-169). **POST**: 2xx có thân ⇒ xử lý; ≥ 500 ⇒ lỗi; 418–499 ⇒ bảo trì; còn lại (kể cả 2xx rỗng) ⇒ báo lỗi bằng `message` (VHM:236-258) | 503 khi không đọc được vé, khi không có tài khoản chính (VPG:26; VCR:66-75); 503 + `{errorCode:418}` cho setting lúc bảo trì (VCR:57-60) | Lỗi tạm ⇒ 500. Bảo trì giữ 503 + 418 (V1) |
| Người chơi | đọc `cust_login`, `uid`, `balance`. `balance` phải là CHUỖI vì client gọi `indexOf` (VUI:47-52, 93-95) | `balance` là số (VCB:103-116) | `balance` chuỗi, nghìn bằng dấu chấm (V3: chuỗi không có dấu chấm thì client giữ nguyên chuỗi, rồi hoạt ảnh số dư cộng bằng `+=` ⇒ nối chuỗi, VU:263-270) |
| Socket trận | lên `ping_N` mỗi 5 s, N từ 0; quá 1 nhịp không có pong thì nối lại (VWH:39-41, 103-110); chữ `userbal:…` (VWH:46-48) bị bỏ qua. Xuống `{pong}`, `{t:"current"}`, `{t:"user_bal"}` (VWH:74-95) | `current` mỗi 1 s; chỉ đáp `ping_N` khi N > 0 (VCF:41-45) | Giữ nguyên. Không đáp `ping_0` vẫn ổn: `ping_1` được đáp trong 5 s |
| Trận trong khung | đọc ô `0 1 2 3 7 8 19 20 24 25 29 30` (VVC:268-310). Thiếu ô `29` ⇒ TypeError (`T762/VoMD5.ts:37, 48`). Kết quả chỉ hiện khi ô `30` khác rỗng và có ô `25` (`T761/VoDataObject.ts:25-27`) | gửi `0 1 2 3 7 8 19 20 24`, có kết quả thì thêm `25 28`; không có `29 30` (VCF:51-75) | Ô `29` luôn có (`""` khi chưa có mã băm). Ô `30` chỉ khi trận đã có kết quả (V2) |
| Kèo, lệnh cược | tách `[7][16][0]`, thiếu thì 1.98. POST `place-bet` `{displayOdds, selectionId, stake, winnings}` (VVC:408-416). Tự khoá khi còn ≤ 3,1 s hoặc khi trận đã bắt đầu (VVC:126-133) | đọc `selectionId`, `stake`; chỉ nhận trận của ván đang mở (VCR:144-188) | Dùng lại |
| 🔴 Trả lời cược | có `errorCode`, hoặc `status:"BAD_REQUEST"` ⇒ popup `message`. Mọi 2xx khác là THÀNH CÔNG: cộng `o.stake` cấp gốc vào nhãn (VVC:417-433). Không có cách hỏi lại vé | `{}` khi từ chối; `{…,status:"Pending"}` khi chưa rõ; `{ticketId,status:"Active",selections}` khi nhận (VCB:263-288) | Nhận ⇒ thêm `stake` cấp gốc. Từ chối ⇒ `errorCode` 1 + chữ của trang khi trang có, chữ lead chốt khi không (bảng ở §7 V4). Chưa rõ ⇒ `errorCode` + chữ "đang xử lý" (V4) |
| Thống kê | `[0]` dãy, `[1]/[2]` % Nhà/Khách, `[3]/[4]` số trận thắng (VVC:312-321) | `[1]/[2]` số trận, `[3]/[4]` % (VCB:118-131) | Đổi thứ tự (V3) |
| Tiền của người chơi trên trận | `[3]/[4]` tiền đặt Nhà/Khách (VVC:96-113) | cùng ô (VCB:170-177) | Dùng lại |
| Lịch sử trận | `?check-total=true&fromDate=&index=&matchType=&size=&timezoneOffset=` (VPHM:15); `size` = 8 (`resources/VO/prefabs/UI/PopupHistoryMatches.prefab:1327`); cần `"0"` = tổng (VLV:59-98) | `Twice({"1":…})`, không `"0"`, ô `[1]` null (VCB:179-208) | Thêm `"0"`, phân trang theo `index` (số trang, từ 0) × `size`, ô `[1]` = tên giải (V3) |
| Lịch sử cược | `?check-total=true&index=&size=&status=Active&status=Settled` (VLV:145); `size` = 5 (`resources/VO/prefabs/UI/PopupLSC.prefab:1450`). Đọc ô `0 1 3 4 9 12 13`: `[3]` phải là chuỗi, `[12]` `"Active"` ⇒ "-" (VLI:24-60). `[1]` đi qua `new Date()` theo giờ máy (VU:80-85) | JSON thường, không `"0"`, `[3]` null, chỉ ván đã quyết toán, 50 dòng; `[1]` giờ Việt Nam không ghi múi (VCB:210-257) | Chuỗi JSON đọc hai lần như lịch sử trận (VLV:59 `JSON.parse` lần hai), `"0"`, phân trang, `[3]` chuỗi, có cả ván đang chơi (`Active`), bỏ ván hoàn, `[1]` ISO UTC có `Z` (V3) |
| Video | gọi get-live-link MỘT lần khi ô `1` bật (`subgames/vo/scripts/T764/VoMatchLiveCurrentInfo.ts:27-31`). Iframe = `urlVideoJS?link=<h5Link>&skip=&sound=on&token=<sg_>` (`subgames/vo/scripts/T760/VoLivestreamUtils.ts:38-50`) | 302 sang trang player của nhà cung cấp, mang NGUYÊN query (VCR:247-250) | Bỏ `token` khỏi query (V1). Ô `1`: §8 câu 3 |
| Chat | trên socket MINI. Lên `["6","MiniGame","voltaChatPlugin",{cmd}]`: 1805 đăng ký, 1806 huỷ, 1811 / 1812 gửi `mgs` (VPL:31-82; enum MCGH G:38-43 / H:38-43). Chuyển cho VPL ở MGN G:896 / H:891; lỗi `cmd:1` ⇒ popup `mgs` (MGN G:943-967 / H:938-962) | socket `/ws/sport`, phòng `"volta"` (`VO/Classic/VoltaClassicHosting.cs:25`) | Lệnh mới trên socket mini đời B (V5) |
| Chat (xuống) | 1805 `{cH:[{fu, mgs, tst, c, uid}]}`, 1811 / 1812 `{mgs, fu, c, tst}` (VCC:402-416). `c == 0` = người chơi, khác 0 = hệ thống (VCC:449-462). `fu` trùng `cust_login` ⇒ màu "của mình" (VCC:582-584). **Bỏ dòng có `tst` trùng dòng trước** (VCC:440-445) | — | `tst` (ms) tăng ngặt theo từng người nghe |
| Chat (nối lại) | `OnReconectSuccess` gửi lại 1805 (VPL:31-36), nhưng không ai gọi nó (chỉ định nghĩa) | — | Mất chat sau khi socket mini nối lại ⇒ §8 câu 5 |
| Luật chơi | `showPopupFAQRemote("volta")` (VPL:71-73); không có khoá ⇒ "Không thể kết nối đến máy chủ. Xin Thử lại!" (CPM G:1973-2008 / H:2121-…) | — | Như C5 câu 10: để trống lúc đầu |
| Sảnh | ô `sb_volta`: H có sẵn trong sảnh đóng gói (`_frompack/configLobby_3b7c5b6e.json:1016-1031`, spine `icon lobby2` hoạt ảnh `volta`). G KHÔNG có ô, nhưng có spine `Spines/icon lobby 2/icon lobby 2.json` với hoạt ảnh `volta`. Sảnh tra spine theo tên (LVC G:347-349 / H:389-392) | — | V6, qua bộ dựng `lobbyInfo` của C5 C7b |
| Lịch sử chung | `sb_volta` ⇒ `String(game_your_bet)` (G `T625/LSCAllItem.ts:161-165` / H `T626/…:161-165`) | — | Ngoài phạm vi: cổng chưa phục vụ lịch sử chung của mọi game |

## 3. Luật

- Client không có ảnh luật Volta. LUẬT CHƠI lấy từ server, và hồ sơ chưa phát (bảng trên).
- Số duy nhất người chơi thấy là kèo 1.98, đọc từ ô `[7][16]` của khung:
  - ta gửi `"1.98*<trận>h 1.98*<trận>a"` (`backend/src/Games.Volta/Classic/VoltaClassicMarket.cs:15-16`);
  - ta trả 19 800 phần vạn (`backend/src/Games.Volta/Classic/VoltaClassicRules.cs:19`);
  - client mặc định cũng là 1.98 (`T761/VoDataObject.ts:16-17`).
  - ⇒ Trùng. Không hoà (hai cửa Nhà / Khách).
- Mức cược: phỉnh client 1.000 … 10.000.000; ta nhận 1.000 … 50.000.000 (`backend/src/Games.Volta/VoltaRules.cs:18-19`). Client không bao giờ
  gửi quá mức của ta.
- ⇒ **Giữ 313**, không bản riêng cổng (không 2000 + gid; [`README.md`](README.md) §5). Theo luật chủ 14/12: không có ảnh thì lead chốt.

## 4. Đường tiền

**Không có đường mới.** Cược đi qua `desk.BetAsync(313, …)` như Sunwin:
- `ILiveBetDesk`: `backend/src/Platform.GameHost/Games/Live/Shell/LiveBetDesk.cs:15`.
- Ký quỹ AK 73, tham chiếu RK 32: `backend/src/Platform.Core/Ledger/LedgerPrimitives.cs:79, 250`.

Đời B chỉ đổi lời TRẢ LỜI, và mọi câu đều đọc sau `COMMIT`:
- **Nhận** (`Taken` / `AlreadyTaken`): thân Sunwin, thêm `stake` cấp gốc.
- **Từ chối**: có kiểu, chưa ghi gì. Lý do lấy từ `LiveBetAnswer.Refusal` (`backend/src/Platform.Infrastructure/Games/Live/Money/LiveMoneyRecords.cs:131`).
  Lời cấm của admin lấy từ `LiveDeskAnswer.Banned` (`LiveBetDesk.cs:129`). Trả `errorCode` + `message`.
- **Chưa rõ** (`MayBeTaken`): KHÔNG BAO GIỜ trả thành công. Client đời B không hỏi lại được vé, nên trả `errorCode` + chữ báo đang xử lý
  (`CLAUDE.md` §3.2, quy tắc 10 và 19). Nếu cược thật sự đã vào thì client tự thấy lại:
  - số dư: 310 của sảnh (VVC:204-209);
  - tiền trên trận: `statistics/player` đặt lại nhãn khi > 0 (VVC:108-113).
- **Trang đi mất giữa lúc cược** (`LiveBetCanceledException`): giữ 200 rỗng như hôm nay. POST rỗng thì client đời B chỉ tắt màn chờ.

Không ai mới ghi sổ; không bảng mới. Đột biến ở V4 (§7).

## 5. Chỗ rẽ phương ngữ (đề xuất B, A để so)

Hôm nay bản 313 chạy giống nhau trên mọi host. Chỗ khác của đời B:

| # | Khác | Sunwin hôm nay | Đời B |
|---|---|---|---|
| W1 | xác thực REST + socket trận | vé agent (VPG:17-21) | `sg_` ⇒ `AuthenticateSocketAsync`; lạ ⇒ 401 |
| W2 | lỗi tạm | 503 | 500 (503 đẩy người chơi về sảnh). Setting lúc bảo trì vẫn 503 + 418 |
| W3 | `balance` | số | chuỗi, nghìn bằng `.` |
| W4 | khung `current` | không `29` / `30` | `29` luôn có; `30` chỉ khi đã có kết quả |
| W5 | thống kê | `[1..4]` = số trận, % | `[1..4]` = %, số trận |
| W6 | lịch sử trận | `{"1"}`, `[1]` null | `{"0","1"}`, phân trang, `[1]` tên giải |
| W7 | lịch sử cược | `{"1"}`, đã quyết toán, 50 dòng | `Twice({"0","1"})`, phân trang, có `Active`, bỏ ván hoàn, `[3]` chuỗi, `[1]` có `Z` |
| W8 | trả lời cược | `{}` / `Pending` / `Active` | `errorCode` + `message`; nhận thì thêm `stake` |
| W9 | chat | `/ws/sport` | `voltaChatPlugin` trên socket mini |

- **B (đề xuất)** — `IVoltaClassicWire` trong `VO/Classic/`, đăng ký MỘT lần trong `SocketDialects` theo cổng
  (`backend/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs:37-43`), đúng như `ITaiXiuWire` (:65, :103).
  - `VoltaClassicSunwinWire` gọi đúng `VoltaClassicBodies` / `VoltaClassicFrames` / `LiveAgentTickets` của hôm nay.
  - `VoltaClassicSimmsJsonWire` theo cột "Đời B".
  - Đường route (VCR) gọi qua dây; không chỗ nào hỏi "có phải Sunwin".
  - Dây chưa đăng ký thì host chết lúc khởi động (`GetRequiredService`), không chạy với dây sai.
  - Được: Sunwin không đổi byte; không cần chủ duyệt đổi dây Sunwin.
  - Mất: hai bản thân trả lời cho W3, W5–W8 (nhỏ, mỗi bản vài chục dòng).
- **A** — thân dùng chung, chỉ THÊM ô Sunwin không đọc (DOI-CHIEU §7.2 câu 4).
  - Được: một bản thân.
  - Mất: đổi byte dây Sunwin (W3, W5 đổi kiểu và thứ tự, không chỉ thêm). Theo điều kiện lead gốc đặt cho C5, phải có chủ duyệt và chạy
    e2e Sunwin. Xác thực, mã HTTP và chat vẫn phải tách, nên vẫn có dây.
  - Không đề xuất.
- `VoltaMatchShown` (`VO/VoltaMatches.cs:36-46`) thêm `Hash`, `ResultCode`, `VideoLink` từ `VoltaMatchRow`. Dây Sunwin không đọc chúng.

## 6. Migration

**Không cần.** §3 giữ 313. Công tắc 313 đã có trên mọi database, đóng (V450,
`backend/src/Platform.Infrastructure/Persistence/Sql/V450_live_four_more_games.sql:38-40`). Không bảng mới: lịch sử đọc
`ILiveBetDesk.ReadPlayerRoundsAsync`, có trả tổng số (`LivePlayerRounds.Count`).

## 7. Các bước V1–V7 (gộp được riêng)

Luật chạy cho mọi bước:
- Test trên PostgreSQL thật (`live-pg-test`, 55464); build `-nodeReuse:false`; lọc theo tên bài.
- Bộ Volta Sunwin chạy lại, không sửa dòng nào, ở cả MessagePack lẫn JSON nơi có:
  - lọc theo tên phương thức: `SocketGatewayTests.Volta*` (không chạy cả lớp);
  - các lớp nhỏ: `VoltaClassicBodiesTests`, `VoltaClassicFramesTests`, `VoltaChatFramesTests`.
- Thêm bài byte Sunwin trước/sau cho setting, user, current, statistics, history, groupReporting, place-bet (nhận / từ chối / chưa rõ),
  302 player.
- Đột biến chỉ ở chỗ mới. Khôi phục bằng ghi tệp mới rồi build `--no-incremental` (`CLAUDE.md` §4).

**V1 — chỗ rẽ + xác thực + mã HTTP + 302 (W1, W2).** Làm `IVoltaClassicWire` (§5 B), Sunwin như hôm nay. Đời B:
`AuthenticateSocketAsync` cho header `token`, rồi query `token`, và query của socket; lỗi tạm ⇒ 500. Dùng chung: `/volta/player` bỏ
`token` khỏi query trước 302.
- → verify, trên host đời B (cấu hình `SimmsJson`):
  - `getUserByToken` mang `sg_` thật ⇒ 200;
  - chữ ký lạ ⇒ 401; đã đăng xuất ⇒ 401; socket `/ws/volta?token=<lạ>` ⇒ 401 trước khi nâng cấp;
  - DB không tới được ⇒ 500, không 503.
- → verify, trên host Sunwin: vé agent như cũ, bài byte xanh. 302 có `token` ⇒ `Location` không còn `token`.
- Đột biến:
  - (a) đời B nhận vé agent ⇒ đỏ;
  - (b) đời B trả 503 cho lỗi tạm ⇒ đỏ;
  - (c) bỏ dòng lọc `token` ⇒ đỏ;
  - (d) đăng ký dây đời B trên host Sunwin ⇒ bộ Volta Sunwin đỏ.
- **Xong 15/12** (nhánh `portal/live-genb`, nền main `e6f4be22`): `9517efa0` bài byte Sunwin, commit TRƯỚC mã và xanh trên mã cũ ·
  `45d62222` mã · commit docs.
  - Dây `backend/src/Platform.GameHost/Games/Volta/Classic/IVoltaClassicWire.cs`: `PlayerOfAsync(token)` và `UnreadStatus`.
    - Sunwin: `LiveAgentTickets`, 503.
    - Đời B: `AuthenticateSocketAsync`, 500.
    - Đăng ký trong `SocketDialects.AddSunwin` / `AddSimmsJson`. `VoltaClassicRoutes.Map` đòi dây lúc khởi động.
  - `VoltaPages` (dùng chung với 325): chỗ đọc token nhận cách đọc và mã lỗi. Đường cũ (vé agent, 503) giữ cho 325, không đổi.
  - `VoltaPages.ForwardedQuery` bỏ mọi tham số có khoá `token`: giải `%` và `+` trước khi so, không phân biệt hoa thường.
    - Query không có `token` đi nguyên byte.
    - Trang Sunwin chỉ gửi `link` (`Client/assets/volta_game/_restored_scripts/r004/VoltaHttpManager.ts:679-680`) ⇒ `Location` của Sunwin
      không đổi.
  - Bài byte Sunwin `SocketGatewayTests.VoltaSunwinWire.cs`, 44 dòng:
    - phủ cả 15 tuyến REST của 313, cùng khung `current` và `pong` của `/ws/volta`;
    - ghi ở ba lúc: trước feed (bảo trì, 401), trận mở (cược nhận, bốn kiểu từ chối, chưa rõ; `getStatusByTicketId` Active / Pending),
      sau quyết toán;
    - tuyến Volta chỉ có JSON và chữ (`/ws/volta` gửi khung `Text`, `backend/src/Platform.GameHost/Games/Volta/VoltaSocket.cs:178`), không
      có MessagePack;
    - chat `/ws/sport` (V5) và các tuyến 325 không đổi ở V1, chạy lại bằng bộ sẵn có.
  - Đột biến (khôi phục bằng ghi tệp mới, build `--no-incremental`):

    | # | Đột biến | Bài đỏ, thông điệp |
    |---|---|---|
    | a | dây đời B nhận cả vé agent (chữ ký trước, rồi `LiveAgentTickets`) | bài đời B: vé agent Sunwin mong 401, ra 200 |
    | b | dây đời B trả 503 cho lỗi tạm | bài đơn vị (mong 500, ra 503); bài đời B (mong `InternalServerError`, ra `ServiceUnavailable`) |
    | c | `ForwardedQuery` trả nguyên query (bỏ lọc `token`) | 4/8 ca bài đơn vị có `token`; bài 302 trên host Sunwin; bài đời B (302 giữ `token`) |
    | d | `AddSunwin` đăng ký dây đời B | bài byte Sunwin (401 thân rỗng ⇒ đọc JSON lỗi); bài Volta Sunwin sẵn có (mong 200, ra 401) |
    | e | bỏ chỗ `Map` đòi dây | bài host không dây: "No exception was thrown" |
    | f | dây Sunwin trả 500 | bài đơn vị (mong 503, ra 500) |
    | g | `getStatusByTicketId` trả `application/json` thay `text/plain` | bài byte Sunwin, dòng 28 |
  - Kiểm: solution dựng `--no-incremental`, 0 cảnh báo, 0 lỗi; GameHost `--filter-method '*olta*'` 99/99 (bộ Volta Sunwin 313 + 325 +
    chat, không sửa dòng nào, cùng bài byte và ba bài mới); Architecture 98/98. `tools/service_tags.py`: chỉ GameHost dựng lại.
  - **Việc chờ** (lead cổng 15/12): `/volta-s/player` của 325 (`backend/src/Platform.GameHost/Games/Volta/Balance/VoltaBalanceRoutes.cs:165`)
    vẫn gửi nguyên query. Trang Sunwin 325 chỉ gửi `link` nên hôm nay không rò gì. Khi có 325 đời B: một dòng gọi `ForwardedQuery` ở đó.

**V2 — khung `current` (W4, ô `1`).** Ô `29` = mã băm, hoặc `""`. Ô `30` = mã gốc, chỉ khi trận đã có người thắng trong gương ván. Ô `1`
theo §8 câu 3.
- → verify:
  - đời B: trận chưa quyết ⇒ có `29`, không `30`; đã quyết ⇒ `25` và `30`;
  - Sunwin: không `29` / `30` (bài khẳng định).
- 🔴 Đột biến: gửi `30` trước kết quả (lộ kết quả sớm) ⇒ đỏ; bỏ `29` ⇒ đỏ.
- **Xong 15/12** (nhánh `portal/live-genb`, trên V1 `e1c53942`): `70d2b7aa` mã + bài · commit docs.
  - Dây thêm `IVoltaClassicWire.MatchOf`: trận của khung `current` và của danh sách `/volta`.
    - Sunwin: `VoltaClassicFrames.Match` như cũ (không `29` / `30`, ô `1` từ giờ bắt đầu). Bài byte Sunwin không sửa dòng nào, xanh.
    - Đời B: `VoltaClassicSimmsJsonFrames.Match` = trận Sunwin + ô `29` (`""` khi feed chưa có) + ô `30` khi gương ván có người thắng VÀ feed có
      mã (rỗng thì không gửi) + ô `1` = đã bắt đầu VÀ (có clip HOẶC quá `ClipWait` = 10 s).
  - `VoltaMatchShown` mang thêm `Hash`, `ResultCode`, `VideoLink` của dòng feed (tham số tuỳ chọn ở cuối; 325 không đọc).
  - Một khung tính ở MỘT thời điểm (trước: hai lần `GetUtcNow` cách nhau vài µs cho khách ảo và ô `1`).
  - Giới hạn đã biết: trận đã quyết mà feed không có mã thì không gửi `30` ⇒ trang không hiện kết quả trận đó (tiền vẫn quyết toán, số dư vẫn
    cập nhật). Feed ghi `30` cùng khung với `25` của nhà cung cấp (`backend/src/Platform.Infrastructure/Games/Live/Volta/VoltaFeedFrames.cs:7-10`). Lead cổng đo 15/12 (DB hai cổng, chỉ đọc,
    `game.volta_match` game 313, kết thúc quá 5 phút): Hitclub 3.242 trận từ 12/12, Go88 3.239 — `result_code`, `hash`, `video_link` rỗng
    hoặc NULL: 0 cả ba, cả hai cổng (24 giờ qua 1.188 trận, cũng 0). Giới hạn gần như không xảy ra; giữ cách này.
  - Bài:
    - `VoltaClassicSimmsJsonFramesTests` (đơn vị, cả hai dây): `29` mọi khung; `30` không có khi feed có mã mà gương chưa có kết quả; `30` có khi
      đã quyết; ô `1` trước / đúng mốc (có clip từ giờ bắt đầu; clip đến +3 s; không clip +10 s); Sunwin không `29` / `30`, trùng byte
      `VoltaClassicFrames.Match`.
    - `SocketGatewayTests.VoltaGenerationBMatch.cs` (host hitclub, PG): socket + `/volta`. Feed ghi clip và mã trong MỘT lần ghi khi gương chưa
      có kết quả; khung "đang đá" nhận trước +10 s chứng minh khung đó dựng từ dòng có mã (chỉ clip bật ô `1` sớm thế) ⇒ không `30`. Sau quyết
      toán gương: `25`, `28`, `30`, `29`.
  - Đột biến:

    | # | Đột biến | Bài đỏ, thông điệp |
    |---|---|---|
    | m1 🔴 | gửi `30` khi feed có mã, bỏ điều kiện gương có người thắng (lộ kết quả sớm) | đơn vị (ca "chỉ feed có mã"); e2e ở chỗ khẳng định khung "đang đá" không có `30` |
    | m2 | bỏ ô `29` | đơn vị; e2e (`29` không có) |
    | m3 | ô `1` = đã bắt đầu, bỏ điều kiện clip | đơn vị: +2 s không clip mong false, ra true |
    | m4 | ô `1` chỉ khi có clip, bỏ trần 10 s | đơn vị: +10 s không clip mong true, ra false |
    | m5 | dây Sunwin dùng trận đời B | đơn vị Sunwin (`29` có); bài byte Sunwin đỏ ở dòng 13 (`/volta`) |
    | m6 | `VoltaMatches.Current` không chép `Hash` | đơn vị và e2e: `29` mong mã, ra `""` |
    | m7 | `/volta` dựng trận kiểu Sunwin, không qua dây | e2e: `/volta` không có `29` |
  - Kiểm: solution dựng `--no-incremental`, 0 cảnh báo, 0 lỗi; GameHost `--filter-method '*olta*'` 102/103 rồi bài đỏ chạy riêng 2/2 xanh
    (bài 325 `A_volta_s_page_is_told_the_match_bets_on_its_bet_socket…` đọc khung ĐỆM cũ: điều kiện `[24][1] > 0` nhận khung 50 000 trước
    khung 51 000 — có sẵn, không do V2); Architecture 98/98. `tools/service_tags.py`: chỉ GameHost dựng lại.

**V3 — thân REST (W3, W5–W7).** Gồm:
- `balance` dạng chuỗi;
- thống kê theo thứ tự đời B;
- lịch sử trận: `Twice({"0","1"})`, bỏ qua `fromDate` / `timezoneOffset` như Sunwin (≤ 50 trận mới nhất);
- lịch sử cược: `{"0","1"}`, `skip = index × size` (cắt ở 50), có ván đang chơi (`Active`, `[13]` trống), `[3]` = tên giải;
- `[1]` ISO UTC có `Z`.
- → verify, trên PG thật:
  - 7 ván của người chơi, `size=5` ⇒ trang 0 có 5 dòng, trang 1 có 2 dòng, `"0"` = 7; ván của người khác không hiện;
  - cược vào trận đang mở ⇒ một dòng `Active`;
  - `balance` = số dư đọc từ DB, dạng chuỗi.
- Đột biến: `"0"` đếm cả ván người khác ⇒ đỏ; `balance` thành số ⇒ đỏ.
- **Trận nguồn không trả kết quả** (lead cổng đo 15/12, DB hai cổng, chỉ đọc; hai cổng ra giống hệt): 29 trận 313 bắt đầu quá 1 giờ mà
  `game.volta_match.finishes_at` vẫn NULL, từ 12/12 14:59Z tới 15/12 05:25Z — theo ngày VN 12/12: 1, 13/12: 8, 14/12: 11, 15/12: 9. Cả 29 có
  dòng `game.live_round` phase 1, `result_raw` NULL: nguồn không bao giờ gửi kết quả (trận huỷ hoặc hoãn ở upstream), không phải chỉ thiếu
  giờ kết thúc. `game.live_bet_round`: 0 dòng (313 đóng trên cổng, không ai cược) ⇒ hôm nay không có tiền treo.
  - Khi 313 mở, trận như vậy đi đường có sẵn: tiền không đọc `finishes_at`; ván đóng ở giờ đóng của gương, không có kết quả 10 phút sau đó ⇒
    đóng băng `NoResultInTime` ⇒ hoàn (`backend/src/Platform.Infrastructure/Games/Live/Money/LiveBetStore.cs:186-229`; `VoidAfter` mặc định 10
    phút, `backend/src/Platform.Infrastructure/Games/Live/Money/LiveMoneyRecords.cs:72`). Mỗi ngày 8–11 trận như vậy ⇒ chừng ấy ván được hoàn.
  - Sunwin cùng nguồn nên cùng tỉ lệ hoàn (chưa đo DB Sunwin; cần thì nhờ lead gốc).
  - Trang đời B: trận kẹt chỉ hiện ở khung `current` khi còn là trận mới nhất (ô `1` bật sau start + 10 s, không bao giờ `25` / `30`); không có
    trong lịch sử trận (dựng từ kết quả của gương); ván cược trên nó hiện `Active` tối đa ~10 phút rồi không hiện nữa (ván hoàn không liệt kê).
    Không sửa V3 vì những trận này (lead cổng đồng ý).
- **Xong 15/12** (nhánh `portal/live-genb`, trên main `340bf443` — V2 đã gộp và deploy): `b2bf2479` bài 325 chờ đúng khung `51_000` (chỉ test, lead cổng yêu
  cầu ở đầu V3) · `197670d2` mã + bài · commit docs.
  - Dây thêm `User`, `Statistics`, `History`, `BetReportingAsync`. Sunwin: `VoltaClassicBodies` như cũ (lịch sử cược đọc 50 ván đã kết thúc,
    liệt kê ván đã quyết toán); bài byte Sunwin không sửa dòng nào, xanh. Đời B: `VoltaClassicSimmsJsonBodies`. Hai bản dùng chung
    `VoltaClassicBodies.HistoryRow` / `TicketRow` / `Strip` (tách từ thân Sunwin, byte không đổi).
  - `VoltaClassicPage` đọc `index` (từ 0) và `size` (1–50) của query; thiếu hoặc sai thì trang đầu của cả danh sách.
  - Đính chính plan, theo mã client:
    - **Lịch sử cược cũng đọc hai lần.** Cửa HTTP của trang parse mọi trả lời một lần (`T753/VoGameHTTPManager.ts:136-145`), rồi
      `VoLSCView.showData` gọi `JSON.parse` lần nữa cho CẢ HAI lịch sử (VLV:59). JSON thường ⇒ `JSON.parse(object)` ném lỗi, popup kẹt
      vòng tải. ⇒ `Twice({"0","1"})` như lịch sử trận.
    - **`balance` có dấu chấm nghìn** (`"9.979.400"`). Chuỗi có dấu chấm: trang bỏ dấu chấm, `parseInt` ⇒ số (VUI:47-52, 93-95). Chuỗi không
      dấu chấm: trang giữ nguyên chuỗi, và hoạt ảnh số dư cộng `e += …` (VU:263-270) ⇒ nối chuỗi thay vì cộng.
    - **Ván hoàn không liệt kê, không đếm** (cả ván đang hoàn). Trang không vẽ được ván hoàn: `[13]` = tiền cược trả lại ⇒ "+tiền cược" màu
      xanh như thắng; `[13]` = 0 ⇒ "−tiền cược" như thua (VLI:46-60). Nguồn cũng chỉ trả hai trạng thái trang hỏi (`status=Active&status=Settled`).
    - Lịch sử trận bỏ kết quả mà bảng trận không còn giữ trận (không có giờ bắt đầu, trang vẽ "NaN"). Bảng giữ 60 trận, lịch sử 50 ⇒ hiếm.
    - Lịch sử cược đọc 100 ván mới nhất của người chơi (`LiveBetStore.MostPlayerRoundsPerPage`, gồm cả ván đang chơi), liệt kê tối đa 50 ⇒
      `"0"` ≤ 50, đúng mức cắt của plan. Đếm ván của người khác không xảy ra ở tầng thân: câu đọc lọc theo người chơi trong SQL
      (`LivePlayerRoundReader`); đột biến n2 bỏ lọc đó ⇒ e2e đỏ.
  - Bài:
    - `Volta/VoltaClassicSimmsJsonBodiesTests` (đơn vị): số dư (0, 999, 1.000, 9.979.400, 2^53 − 1) và cách trang đọc lại thành số; dải kết quả
      hai bản; lịch sử trận trang 1 / 2 / 3, `"0"` = 11, bản Sunwin 12 dòng không `"0"`; lịch sử cược (đang mở, đang hoàn, đã đóng, đã hoàn,
      năm ván đã quyết toán) ⇒ 7 dòng, trang 0 / 1, cắt ở 50; đọc `index` / `size`.
    - `SocketGatewayTests.VoltaGenerationBLists.cs` (host hitclub, PG): ván dựng trước khi host chạy bằng chính `LiveBetStore` và hợp đồng thuê
      của nó (6 ván quyết toán, 1 ván hoàn, 1 ván chỉ người khác), nhả hợp đồng; ván của host trên trận 20 s nữa, cược qua desk. `balance`
      = số dư sổ cái dạng chuỗi có dấu chấm; lịch sử cược `size=5` ⇒ 5 + 2 dòng, `"0"` = 7, ván đang chơi `Active` đầu tiên, không có ván hoàn
      và ván người khác, `[13]` = `returned` của DB, `[1]` = `first_bet_at` của DB có `Z`; dải kết quả `[57, 43, 4, 3]`; lịch sử trận `size=4`
      ⇒ 4 + 3 dòng, `"0"` = 7, mỗi dòng có giải, giờ bắt đầu, MD5, mã.
  - Đột biến (mỗi phép dựng `--no-incremental`, khôi phục bằng ghi lại bản sao):

    | # | Đột biến | Bài đỏ, thông điệp |
    |---|---|---|
    | n1 | `"0"` = mọi ván đọc được (cả ván hoàn, đang hoàn) | đơn vị 9 ≠ 7; e2e 8 ≠ 7 |
    | n2 | câu đọc ván của người chơi bỏ lọc `player_id` (đếm cả ván người khác) | e2e 9 ≠ 7 |
    | n3 | dây đời B trả người chơi kiểu Sunwin (`balance` số) | đơn vị và e2e: mong String, ra Number |
    | n4 | `balance` không dấu chấm | đơn vị `"1.000"` ≠ `"1000"`; e2e: không có `.` |
    | n5 | dây đời B dùng dải kết quả Sunwin | đơn vị `[67,33,2,1]` ≠ `[2,1,67,33]`; e2e `(57,43,4,3)` ≠ `(4,3,57,43)` |
    | n6 | lịch sử trận không phân trang | đơn vị trang 1 ra từ đầu; e2e `(4,3)` ≠ `(7,7)` |
    | n7 | ván hoàn và đang hoàn liệt kê `Active` | đơn vị 9 ≠ 7; e2e 8 ≠ 7 |
    | n8 | `[1]` giờ Việt Nam không `Z` | đơn vị và e2e: thiếu `Z`, lệch 7 giờ |
    | n9 | lịch sử cược JSON thường, không `Twice` | đơn vị và e2e: phần tử là Object, không phải String |
    | n10 | dây Sunwin trả người chơi kiểu đời B | đơn vị Sunwin (mong Number); bài byte Sunwin đỏ ở dòng 157 |
    | n11 | dây đời B đọc ván không gồm ván đang chơi | e2e 6 ≠ 7 (mất dòng `Active`) |
  - Vá client (V7, lead cổng DUYỆT 15/12, làm trong V7): số dư dưới 1 000 không có dấu chấm ⇒ trang vẫn giữ chuỗi ⇒ hoạt ảnh số dư nối chuỗi khi số dư CŨ là
    chuỗi. Vá một dòng ở VUI:47-52 và 93-95: đọc `Number(String(t.balance).replace(/\./g, ""))`. Người chơi dưới 1 000 xu không cược được
    (tối thiểu 1 000), nên chỉ nhãn số dư bị ảnh hưởng.

**V4 — trả lời cược (W8).** Chữ theo loại từ chối của `LiveBetRefusal`, đề xuất ở §8 câu 2.
- → verify, trên PG thật:
  - nhận ⇒ `stake` cấp gốc bằng tiền cược, một ký quỹ AK 73 của ván (đếm bút toán RK 32);
  - không đủ tiền / ngoài giờ / bị cấm ⇒ `errorCode` + chữ, 0 bút toán;
  - giả `MayBeTaken` ⇒ `errorCode`, KHÔNG có `status:"Active"`.
- 🔴 Đột biến:
  - từ chối trả `{}` ⇒ đỏ (client đời B sẽ coi là đã cược);
  - chưa rõ trả `Pending` không kèm `errorCode` ⇒ đỏ;
  - bỏ `stake` cấp gốc ⇒ đỏ.
- **Xong 15/12** (nhánh `portal/live-genb`, `77e58c34`, trên V3 `e08860bc` mà lead cổng chép lên main `47c795cd`, chưa gộp):
  - Mã:
    - `VoltaClassicBet` (mới, `Games/Volta/Classic/VoltaClassicBet.cs`) đọc trả lời của desk thành MỘT số phận: nhận (cả "đã nhận"), chưa
      rõ (`MayBeTaken`), hết giờ, không đủ số dư, vượt mức, bị cấm (kèm lời admin), từ chối khác. Mọi giá trị của `LiveBetRefusal` đều có
      chỗ; ván đóng trước khi lô được áp (từ chối không tên) = hết giờ; host bận (không có trả lời) = từ chối khác.
    - `IVoltaClassicWire.Bet`. Dây Sunwin trả đúng thân cũ: `Active` / `Pending` / `{}` (bài byte V1 xanh, không sửa dòng nào). Dây đời B:
      nhận ⇒ thân Sunwin + `stake` cấp gốc; mọi số phận khác ⇒ `{"errorCode":1,"message":…}`, không `status`, không `ticketId`.
    - Đường route: thân lệnh đọc không được ⇒ từ chối khác; không có ván mở, hoặc ván mở là của trận khác ⇒ hết giờ; còn lại theo desk.
  - Chữ (§8.1 câu 2: client có chữ riêng cho trường hợp nào thì dùng chữ đó). Bundle Go88 `6c6370ff7` = Hitclub `7c84fc633`, cùng dòng;
    thư mục Hitclub đánh số hơn Go88 một (VVC Go88 `T762`, Hitclub `T763`):

    | Số phận | Chữ | Nguồn |
    |---|---|---|
    | hết giờ | "Hết giờ đặt cược" | nhãn của nút `bubbleNoMoreBet` (`VoMainScene.fire:13979`), gắn làm `bubbleNoTimeBet` (:10652, VVC:46); trang tự hiện khi trận đang đá hoặc còn ≤ `timeLimitBet` giây (VVC:126-133) |
    | không đủ số dư | "Tài khoản không đủ để đặt cược" | popup trang tự hiện khi số dư < 1.000 hoặc < phỉnh (VVC:136, 139) |
    | vượt mức | "Số tiền cược phải nhỏ hơn mức cược tối đa!" | `STAKE_TOO_LARGE` của tệp ngôn ngữ (`Localization.csv:36`), cột trang đọc: skin `Skin0` = −1 (VCM:15; `T760/VoSkinSprite.ts:7`) + 3 = cột 2 (`T767/VoLocalizationManager.ts:47`) |
    | bị cấm | lời của admin (`IdentityMessages.GameBanned` / `GameBannedUntil`) | lead chốt (§8 câu 2) |
    | từ chối khác (cược cửa kia của cùng trận, lệnh hỏng, host bận) | "Đặt cược thất bại!" | lead chốt; trang không có chữ riêng |
    | chưa rõ | "Lệnh cược đang được xử lý, vui lòng xem lịch sử cược" | lead chốt (DOI-CHIEU §7.1 câu 7) |

    - Khác 3 câu đề xuất ở §8 câu 2 ("Số dư không đủ", "Đã hết thời gian đặt cược", "Vượt quá mức cược tối đa"): theo luật §8.1 câu 2, dùng
      chữ của trang.
    - Tệp ngôn ngữ còn `PLAYER_STATUS_IS_BLOCKED` (:44): không dùng, vì lead chốt lời admin (nói được hạn cấm). Còn `BetCountedWait` (:19,
      "Cược đang được tính, vui lòng chờ"): sportsbook dùng cho "đang tính cược, chờ rồi gửi tiếp" (`T682/SbPopupCalculatorBet.ts:773`),
      không phải "chưa rõ số phận", nên không dùng.
    - Trang chỉ đọc `message`, không tra mã lỗi trong tệp ngôn ngữ (VVC:419-420). Ngoài `GAME_MAINTAIN` (VHM:96), trang Volta không đọc
      khoá nào của tệp đó.
  - Bài:
    - `Volta/VoltaClassicBetTests` (đơn vị): mọi trả lời desk ⇒ số phận, cả 10 `LiveBetRefusal` (thêm giá trị mới ở lõi mà quên ở đây ⇒ đỏ);
      thân đời B đọc như trang đọc (`errorCode` rỗng theo `T754/VoStringUtil.ts:137-139`): nhận ⇒ `stake` là SỐ; 6 số phận khác ⇒ đúng
      `errorCode`, `message`; thân Sunwin như cũ.
    - `SocketGatewayTests.VoltaGenerationBBets.cs` (host hitclub, PG):
      - nhận 50.000 ⇒ `stake` cấp gốc 50.000, `status` "Active", vé của ván; tiền: đúng 1 giao dịch RK 32 của ván, ký quỹ AK 73 của ván giữ
        50.000, số dư người chơi giảm 50.000;
      - sáu lệnh: trận khác ⇒ hết giờ; 20 triệu ⇒ không đủ số dư; 50 triệu ⇒ vượt mức; cửa Nhà sau cửa Khách ⇒ từ chối khác; tiền 0 ⇒ từ chối
        khác; desk giả "chưa rõ" (tiền 7.777) ⇒ chữ "đang xử lý". Mỗi lệnh: trang KHÔNG coi là đã cược, đúng `errorCode` 1 + chữ, không `status`;
      - người bị admin cấm 313 (`identity.player_restriction` `what = 2`) ⇒ `errorCode` + `GameBanned`;
      - sau tất cả: giao dịch, bút toán, ký quỹ của ván, số dư hai người không đổi.
  - Đột biến (mỗi phép dựng `--no-incremental`, khôi phục bằng ghi lại bản sao):

    | # | Đột biến | Bài đỏ, thông điệp |
    |---|---|---|
    | m1 | đời B: từ chối trả `{}` (chưa rõ giữ `errorCode`) | đơn vị và e2e: trang coi là đã cược (hết giờ; lệnh trận khác) |
    | m2 | đời B: chưa rõ trả `Pending` của Sunwin, không `errorCode` | đơn vị và e2e: trang coi là đã cược (lệnh 7.777) |
    | m3 | đời B: chưa rõ trả `{}` | đơn vị và e2e: trang coi là đã cược (lệnh 7.777) |
    | m4 | đời B: bỏ `stake` cấp gốc | đơn vị và e2e: không có khoá `stake` |
    | m5 | dây Sunwin trả "nhận" kiểu đời B | đơn vị Sunwin (thừa `"stake"`); bài byte Sunwin đỏ dòng 22 |
    | m6 | dây Sunwin trả từ chối kiểu đời B | đơn vị Sunwin (`{}` ≠ `{"errorCode":1,…}`); bài byte Sunwin đỏ dòng 23 |
    | m7 | không đủ số dư đọc thành "từ chối khác" | đơn vị `Funds` ≠ `Refused`; e2e chữ "Đặt cược thất bại!" ≠ chữ của trang |
    | m8 | bỏ nhánh bị cấm | đơn vị `Banned` ≠ `Closed`; e2e "Hết giờ đặt cược" ≠ lời admin |
    | m9 | route: trận không có ván mở ⇒ "từ chối khác" | e2e "Đặt cược thất bại!" ≠ "Hết giờ đặt cược" |
    | m10 | bỏ nhánh chưa rõ (đọc thành "từ chối khác") | đơn vị `Unknown` ≠ `Refused`; e2e "Đặt cược thất bại!" ≠ chữ "đang xử lý" |

  - Vá client (V7, lead cổng DUYỆT 15/12 khi soát V4, làm trong V7): khi bị từ chối, trang trả về trước `hideLoading()` (VVC:419-421; nhánh thành công tắt ở :433). Lớp
    "đang tải" (zIndex `TOP + 1e4`, `T641/CommonPrefabsManager.ts:215`) nằm TRÊN popup chữ (`TOP + 1e3`, :358, :398) và chỉ tự tắt sau 20 s
    (:228-231). Lỗi này có sẵn trong client gốc. Vá một dòng: gọi `CommonPrefabsManager.getInstance().hideLoading()` trước popup ở VVC:419-420.

**V5 — chat trên socket mini (W9).** Lệnh `voltaChatPlugin` 1805 / 1806 / 1811 / 1812, thêm ở cuối `ZoneCommands.ForGenerationB`
(`backend/src/Platform.GameHost/Realtime/ZoneCommands.cs:244-296`), kèm `ZoneChat` của 313 (:99) cho lệnh cấm chat của admin.
- Dùng lại phòng `"volta"` của `ILivestreamChat` (`backend/src/Platform.GameHost/Games/Live/Chat/LivestreamChat.cs:67-110`): 1805 =
  `Listen` + `RecentAsync` ⇒ `cH`; 1811 / 1812 = `SayAsync`; 1806 và khi socket đóng = huỷ nghe. Bot nghe được (`IsHeard`).
- Từ chối ⇒ `[5,{cmd:1,c:<lệnh>,mgs:<chữ>}]`. Luật phòng giữ như Sunwin: số dư ≥ 20.000, ≤ 50 ký tự (`VoltaClassicHosting.cs:35`).
- `tst` (ms) tăng ngặt theo từng người nghe: trùng thì +1.
- → verify, trên socket mini đời B thật (JSON):
  - 1805 ⇒ `cH` có dòng của bot / người khác;
  - 1811 ⇒ mọi người nghe (kể cả người gửi) nhận đúng một lần, `fu` = `cust_login`;
  - hai dòng cùng mili giây ⇒ hai `tst` khác nhau;
  - người bị cấm chat ⇒ `cmd:1`, không ai nhận dòng;
  - sau 1806 ⇒ không nhận nữa.
- Đột biến: bỏ `ZoneChat` ⇒ bài cấm đỏ; `tst` lấy thẳng đồng hồ ⇒ bài cùng mili giây đỏ.
- **Xong 15/12** (nhánh `portal/live-genb`, `f4cf91e1`, trên V4 `1ee34b31`, chưa gộp):
  - Mã (`Games/Volta/Classic/`):
    - `VoltaClassicSimmsJsonChat` (mới): bốn lệnh của plugin `voltaChatPlugin`, vùng `"MiniGame"`, đều cần vùng đã đăng nhập.
      - 1805: vùng nghe phòng, rồi được trả `{cmd:1805, cH:[{fu, mgs, c:0, tst}]}` (dòng mới nhất của phòng). Dòng nghe được trong lúc đọc
        lịch sử mà đã có trong lịch sử thì không kể lại.
      - 1806, LogOut, socket đóng: vùng thôi nghe. Không trả lời.
      - 1811 / 1812 `{mgs}`, chỉ từ vùng đang nghe: nói vào phòng (lõi giữ dòng, kể cho mọi vùng nghe trên mọi host, cả người viết) thành
        `{cmd:1811, fu, mgs, c:0, tst}`. `fu` = tên hiển thị = `cust_login` của trang (`VoltaClassicBodies.User`).
      - Một người nghe phòng cho cả host, chỉ khi có vùng nghe (bot hỏi `IsHeard`). Mỗi dòng đóng mốc MỘT lần, mã hoá một lần cho mỗi kiểu
        khung.
    - `VoltaClassicSimmsJsonChatWatch` (mới): dòng chờ của một vùng, tới lượt vùng thì gửi. Tối đa 32 dòng chờ, quá thì bỏ dòng cũ nhất
      (trang chỉ giữ 30, VCC:545, 553-555).
    - `VoltaClassicSimmsJsonChatFrames` (mới, thuần): `Box`, `Told`, `Refused`.
    - `ZoneCommands.ForGenerationB` thêm tham số + `.. voltaChat.Declared`; `SocketDialects.AddSimmsJson` đăng ký và truyền. Chỉ thêm dòng;
      làn Phương ngữ được báo trước và đồng ý (hai tệp là "tệp nóng" của hitgo-CHUNG §8, làn nào cần thì tự thêm khối riêng).
  - Khác kế hoạch:
    - **Không khai `ZoneChat`.** Lệnh cấm chat đã được lõi đọc trong `SayAsync`: `BannedWords` = `PlayerRestrictions.ChatRefusal`, đúng phép đọc
      của cổng `ZoneChat`. Khai thêm là đọc hai lần, cùng chữ, không bài nào phân biệt được (đột biến "bỏ `ZoneChat`" sẽ không đỏ). Chat Live
      đời B (L4, `LiveGenerationBCommands.ChatCommand`) cũng vậy. Đột biến thay bằng: bỏ nhánh `Banned` ⇒ đỏ.
    - **Mốc `tst` một bộ đếm cho cả host**, không theo từng người nghe: `max(giờ của dòng, mốc trước + 1)`, mọi người nghe nhận cùng mốc. Trang
      giữ `oldGetChatTime` cả khi đóng hộp chat (VCC:78, 440-445); bộ đếm theo người nghe bắt đầu lại sau 1806 → 1805 và có thể ra lại đúng mốc
      cuối ⇒ trang bỏ dòng. Bộ đếm theo từng lần nghe của từng vùng thì trôi trước giờ thật (một dòng tăng N lần với N người nghe).
    - **Ô chat của trang đời B dài 40** (`VoMainScene.fire` #172 `maxLength: 40`, Go88 và Hitclub như nhau), không phải 50. Luật phòng giữ 50
      (§7 V5 kế hoạch) nên không bao giờ cắt dòng trang gửi được. Trang không tự kiểm số dư (VCC:505-521 chỉ kiểm rỗng) ⇒ máy chủ từ chối
      số dư < 20.000 bằng chữ của host.
    - Chat không đọc công tắc 313, như `/ws/sport` của Sunwin.
  - Chữ từ chối (khung lỗi `{cmd:1, c:<lệnh>, mgs}` ⇒ popup, MGN G:943-967 / H:938-962). Trang Volta không có chữ riêng cho chat:

    | Từ chối | Chữ | Nguồn |
    |---|---|---|
    | quá nhanh (ngân sách vùng: 3 dòng, rồi 1 dòng / 2 s / người; hoặc `TooFast` của lõi) | "Bạn không thể spam chat" | như chat Live đời B (`LiveGenerationBWords.ChatSpam`, L4) |
    | số dư < 20.000 | "Số dư của bạn phải trên 20,000 để có thể chat" | chữ của host: `minGoldToChatText` với `minGoldToChat = 2e4` viết bằng `formatMoneyNumberWithColom` (G `T606/GameConfigManager.ts:262-263, 918`, `T639/StringUtil.ts:81-100`; H `T606/GameConfigManager.ts:246`). Dấu phẩy là của hàm đó |
    | bị cấm chat | lời admin (`IdentityMessages.ChatBanned` / `ChatBannedUntil`) | như mọi chat |
    | DB không với tới | "Hệ thống đang bận, vui lòng thử lại." | `LiveGenerationBWords.Busy` |
    | rỗng, quá dài, phòng không có, vùng chưa nghe | không trả lời | trang không gửi được (hộp chat mở là gửi 1805) |

  - Bài:
    - `Volta/VoltaClassicSimmsJsonChatTests` (đơn vị, 4 bài): khung đúng từng byte như trang đọc (tip, dòng không chữ / không tên bị bỏ);
      chữ số dư = luật phòng viết kiểu host; mốc: hai dòng cùng mili giây ⇒ `t`, `t+1`, dòng giờ lùi vẫn tăng, hai vùng cùng mốc, thôi nghe thì
      không nhận, vùng cuối rời thì host thôi nghe phòng, vùng mới đến nghe lại và mốc đi tiếp; dòng chờ có trong lịch sử không kể lại; quá 32
      dòng giữ 32 dòng mới nhất.
    - `SocketGatewayTests.VoltaGenerationBChat.cs` (host hitclub, PG, socket mini thật, JSON), một bài:
      - dòng gửi trước 1805 ⇒ không giữ, không ai nhận;
      - 1805 ⇒ `cH` có dòng bot; ba vùng nghe, `IsHeard` đúng;
      - 1811 ⇒ ba vùng (kể cả người viết) nhận đúng một lần, `fu` = tên hiển thị, cùng một `tst`;
      - hai dòng bot cùng mili giây (đồng hồ host đứng) ⇒ hai `tst` tăng ngặt, sau mốc dòng người chơi;
      - 1812 kể như 1811;
      - bị admin cấm chat 313 (`what = 3`, `game_id = 313`) ⇒ `cmd:1` + `ChatBanned`, không ai nhận; số dư 19.999 ⇒ `cmd:1` + chữ của host;
        dòng kế mọi người nhận là dòng sau đó;
      - dòng thứ tư trong 2 s ⇒ `cmd:1` + chữ spam; `game.live_chat` chỉ giữ 3 dòng hợp lệ;
      - 1806 ⇒ dòng sau đó tới hai vùng kia; vùng đã thôi nghe nhận khung kế là trả lời 1805 mới (dòng đó nằm trong lịch sử);
      - đóng ba socket ⇒ host thôi nghe phòng (`IsHeard` sai).
    - Bài V3 `A_generation_b_volta_page_pages_its_own_bets…` chập chờn khi máy đầy: danh sách lấy tên trận từ lần đọc của `VoltaBoard`, bài
      chỉ chờ ván của desk ⇒ `1e730225` chờ thêm board đọc được trận đang chơi (chỉ test).
  - Đột biến (mỗi phép dựng `--no-incremental`, khôi phục bằng ghi lại bản sao):

    | # | Đột biến | Bài đỏ, thông điệp |
    |---|---|---|
    | m1 | mốc lấy thẳng giờ của dòng | đơn vị: hai dòng cùng mili giây cùng mốc; e2e: dòng bot không cao hơn mốc dòng người chơi |
    | m2 | bỏ nhánh bị cấm chat | e2e: người bị cấm không nhận popup (hết 15 s) |
    | m3 | không lọc dòng chờ theo lịch sử | đơn vị: dòng đã có trong lịch sử kể lại |
    | m4 | vùng cuối rời mà host không thôi nghe phòng | đơn vị `(0, 0)` ≠ `(1, 0)`; e2e: `IsHeard` vẫn đúng sau khi đóng ba socket |
    | m5 | nhận dòng từ vùng chưa nghe | e2e: dòng "chưa nghe" vào lịch sử |
    | m6 | số dư thấp: im | e2e: không có popup chữ của host |
    | m7 | quá ngân sách: im | e2e: không có popup spam |
    | m8 | 1806 không làm gì | e2e: số vùng nghe không về 2 |
    | m9 | kể cả dòng tip | đơn vị: khung có `mgs` null |
    | m10 | quá 32 dòng thì bỏ dòng MỚI | đơn vị: giữ "dòng 0…31" thay vì "dòng 3…34" |
    | m11 | không nghe phòng khi vùng đầu tiên đến | đơn vị: không lời `Listen`; e2e: `IsHeard` sai sau 1805 |
    | m12 | `tst` của lịch sử = 0 | đơn vị: khác byte; e2e: `tst` không dương |
  - Sau socket mini nối lại, trang không gửi lại 1805 tới khi có vá V7 (`OnReconectSuccess`, §8.1 câu 5): mất chat tới lần mở hộp chat kế.

**V6 — hồ sơ, Caddy, sảnh.**
- Hồ sơ đời B thêm `voltaConfig` (thêm khi cổng có game: [`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md):270-273), chỉ hai khoá:
  - `urlWebSocket: "?clientId=@client-id&token=@token-id"`;
  - `urlGetLivestream: "/streaming/get-live-link/@event-id?brand=@brand-id"`.
- Caddy cổng (`deploy/portal/Caddyfile`):
  - thêm `/ws/volta` vào `@genbSockets` (:61);
  - thêm khối `handle /volta/*` sang gamehost (như `deploy/caddy/Caddyfile:196-210` của Sunwin);
  - `DeployConsistencyTests` theo.
- Ô sảnh `sb_volta` qua bộ dựng `lobbyInfo` của C5 C7b:
  - H: ô đóng gói nguyên văn;
  - G: ô mới dùng spine `icon lobby 2` hoạt ảnh `volta`, CHỈ KHI đo được spine đó có trong `spinesLobby` của prefab sảnh G (LVC G:300-306).
    Không có thì báo lead (không vẽ, không mượn).
- → verify:
  - bài hợp đồng hồ sơ (tên khoá từng ký tự; URL ghép ra đúng route: `expose + urlGetLivestream` ⇒
    `/volta/streaming/get-live-link/{id}`, `socket + urlWebSocket` ⇒ `/ws/volta?…`);
  - bài Caddy.
- Đột biến: `urlWebSocket` có `/ws` đầu ⇒ đỏ; bỏ `/ws/volta` khỏi Caddyfile ⇒ đỏ.
- **Xong 15/12** (`32803c0a` mã + bài; làm trên `7ef69b8c` sau khi lead cổng soát V5 ĐẠT).
  - Mã:
    - `SimmsJsonProfile.cs`: `voltaConfig` đúng hai khoá như trên, ở cuối hồ sơ. Trang trộn chúng lên mặc định của nó
      (`T607/RMCVoltaConfig.ts:18-21`), rồi nối từng URL sau `domains` của `/volta/setting` (`T768/VoConfigManager.ts:106-120`). Game host
      dựng `domains` từ `Host` của lời gọi (`VoltaClassicUrls.On`): `https://<host>/volta` cho expose và betting, `wss://<host>/ws/volta` cho
      socket. Mười URL mặc định còn lại đã trùng route của game host. Hai URL trang ghép nhưng không bao giờ gọi: `urlAPICaculateBet` (VVC:459,
      chỉ `RequestCalculateBetData` gọi, mà không ai gọi hàm đó) và `urlAPIGetHistoryTransaction` (không ai đọc).
    - `deploy/portal/Caddyfile`: khối riêng `@genbVolta path /volta/* /ws/volta` sau `@genbFish`, tới màu gamehost đang chạy, cài đặt socket
      như Bắn Cá, không đổi `Host`.
    - `SimmsJsonLobby.cs`:
      - Hitclub không đổi: sảnh đóng gói của nó ĐÃ có ô `sb_volta` ở cả sáu tab, và C7b gửi nguyên sảnh đóng gói.
      - Go88 không có ô ⇒ thêm một ô = ô đóng gói của Hitclub từng trường, chỉ đổi `icon` thành spine của sảnh Go88 `icon lobby 2`. Spine đó
        (`Spines/icon lobby 2/icon lobby 2.json`, bảy hoạt ảnh, có `volta`) nằm trong `spinesLobby` của `NewLobby.prefab` ở ứng viên
        6c6370ff7 và ở bản phát hành 41bdc9a86.
      - Ô `type: "None"` chỉ kiểm mạng (`T589/LobbyGameLaunchHandler.ts:124-132`) rồi mở `VoMainScene` ở bundle `vo`
        (`_bundle/GameBundleConfig.ts:86`). Không sảnh nào đọc `posYBonus`: giữ như ô đóng gói.
  - Khác kế hoạch:
    - **`/ws/volta` ở khối riêng, không vào `@genbSockets`.** `@genbSockets` giữ các socket do hồ sơ đặt tên (bài
      `The_portal_door_sends_the_profiles_five_sockets…` đòi đúng tập đó). `/ws/volta` do setting của game host đặt tên, như `/ws/banca` của
      Bắn Cá (B5.1, khối `@genbFish`). Vì vậy một khối chung cho REST và socket của Volta, như Bắn Cá.
    - **Chỗ ô Volta trong sảnh Go88** (plan chưa nói): ngay trước Sportsbook (`sbt_1004`) ở cả sáu tab. Hitclub xếp Volta ngay trước
      Sportsbook ở 4/6 tab; ở cả sáu tab Volta đứng ngay sau `sb_cockfight`, ô mà Go88 không có. Lead chốt chỗ khác thì đổi một hằng.
  - Đo thêm — một phần V7 đã làm từ 13/12:
    - Vá "setting cùng origin + bỏ GitHub + bỏ oauth" là **V14 của làn Client** (Go88 `e10835b3b`, Hitclub `a1e93410e`; mục V14 trong
      `go88/VA-CLIENT.md` và `hitclub/VA-CLIENT.md`).
    - Đo bằng `git merge-base --is-ancestor`: V14 có trong ứng viên Go88 6c6370ff7 và Hitclub 7c84fc633, và trong bản phát hành Hitclub
      a4589828e. Bản phát hành Go88 41bdc9a86 CHƯA có.
    - ⇒ Sửa §7 V7 và đính chính ở §9.
  - Bài:
    - `DeployConsistencyTests.PortalVolta.cs` (mới, 2 bài, đọc mã):
      - Bài một: mọi URL trang hỏi — setting, trang player, 11 lời gọi — được viết lại như trang viết. Mặc định chép tay từ
        `RMCVoltaConfig.ts:5-16`; `voltaConfig` đọc từ hồ sơ; `domains` đọc từ `VoltaClassicBodies`. Mỗi URL phải là route của game host
        (15 route REST đọc từ `VoltaClassicRoutes`, cộng socket `/ws/volta`). Chỉ với mặc định thì đúng hai khoá hồ sơ gửi bị trượt, nên
        không khoá nào gửi thừa.
      - Bài hai: cửa cổng đưa `/volta/*` và `/ws/volta` tới gamehost (không `api:8080`, không đổi `Host`), và không khối nào đứng trước nó
        lấy một đường nào của Volta.
    - `GenerationBRestTests`:
      - hồ sơ khác profile tạm đúng 13 khoá (thêm hai lá `voltaConfig`);
      - `voltaConfig` đúng từng byte (`&` thoát thành `\u0026`; JSON nào đọc cũng ra `&`);
      - sảnh Go88 có 47 + 8 + 1 ô.
    - `GenerationBLobbyTests`:
      - bài mới `Each_lobby_gets_one_volta_tile…` (bốn ca configName × cổng): mỗi sảnh đúng một ô Volta, bằng ô đóng gói của Hitclub trừ
        spine; mỗi tab có ô đúng một lần, ở Go88 ngay trước `sbt_1004`;
      - hai bài cũ tính thêm ô Volta của Go88.
  - Đột biến (mỗi phép dựng `--no-incremental`, khôi phục bằng ghi lại bản sao), đều đỏ:

    | # | Đột biến | Bài đỏ, thông điệp |
    |---|---|---|
    | m1 | `urlWebSocket` có `/ws` đầu | URL ghép: `WS /ws/volta/ws (urlWebSocket)` không có route; cửa: `@genbVolta` không lấy đường đó |
    | m2 | bỏ `/ws/volta` khỏi `@genbVolta` | cửa: `["/volta/*", "/ws/volta"]` ≠ `["/volta/*"]` |
    | m3 | bỏ `urlGetLivestream` khỏi `voltaConfig` | URL ghép: hồ sơ thiếu khoá |
    | m4 | ô Go88 vẽ bằng `icon lobby2` (tên spine của Hitclub) | ô Volta Go88 khác ô mong đợi (hai ca Go88) |
    | m5 | ô Volta đặt SAU Sportsbook | sau `sb_volta` là `line`, không phải `sbt_1004`; thứ tự tab khác |
    | m6 | Hitclub cũng được thêm ô | Hitclub có 2 ô `sb_volta`; số ô 70 ≠ 69; thứ tự tab khác |

  - Xanh sau đột biến: solution `--no-incremental` 0 cảnh báo / 0 lỗi; Architecture 100/100; Api 134/134. Không chạy bài GameHost: V6 không
    đụng GameHost.
  - E2E:
    - **Cửa cổng trong Caddy cục bộ** (`caddy:2` như compose, Caddyfile `32803c0a`, hai upstream giả):
      - 13 đường trang hỏi (setting, 10 REST, player, socket `?clientId=go88&token=…`) đều tới gamehost;
      - `/volta`, `/voltax`, `/volta-s/setting`, `/ws/volta/ws`, `/ws/volta-s` rơi về bản phát hành;
      - log cửa 0 lỗi;
      - cùng kịch bản trên Caddyfile `7ef69b8c` (trước V6): 13 FAIL (404).
    - **Sảnh Go88 ứng viên 6c6370ff7** (`_build/go88-1512`) trong Chrome headless, CSP cổng, hồ sơ dựng từ Api `32803c0a`:
      - 56 ô; ô `sb_volta` bấm được, đứng ngay trước Sportsbook ở sáu tab;
      - spine `icon lobby 2`, hoạt ảnh `volta` chạy (chế độ cache như ô đóng gói `vgcg_9` và `vgmn_101`; hai khung chụp cách 0,7 s khác
        nhau); không có nhãn mặc định;
      - bấm ô (token giả) ⇒ `VoMainScene`, đúng một `GET /volta/setting?agentId=1` cùng origin, 0 vi phạm CSP;
      - lỗi trình duyệt: 13 lỗi như nền C7b (không có backend), cộng một `JSON.parse(undefined)` mỗi khung hình của socket mini
        (`startConnect` khi có token mà chưa đăng nhập: do token giả của khung e2e).
  - Không migration. Không đụng GameHost. Sunwin không đổi byte: chỉ hồ sơ đời B, sảnh đời B và Caddyfile cổng.
  - Ô Go88 hiện cả trên bản phát hành Go88 41bdc9a86, nhưng bản đó chưa có V14 ⇒ bấm ra "Không thể kết nối tới máy chủ!" tới khi chủ phát
    hành ứng viên. Hôm nay ô Hitclub cũng như vậy (404 ở trang tĩnh) tới khi V6 deploy.
  - **Lead cổng soát tĩnh V6 ĐẠT (15/12)**, duyệt hai chỗ khác kế hoạch. GIỮ ô Go88, không chặn: bản phát hành 41bdc9a86 hiện sảnh trống nên
    chưa ai bấm được ô, và chủ dặn "cứ mở cho hiện full"; khi chủ phát hành ứng viên mang V14, ô chạy luôn.

**V7 — vá client (làn Client) + mở.**
- Vá client, nêu trong `CLAUDE.md` §7 là được sửa thẳng. Ba vá đầu của kế hoạch ĐÃ CÓ: là V14 của làn Client (13/12; đo ở §7 V6):
  - `urlSetting` = `/volta/setting?agentId=` cùng origin (VCM:55-61);
  - bỏ nhánh tải từ GitHub và khoá localStorage của nó (VLS:101-146);
  - bỏ host oauth (VCM:56, 59).
- V7 còn ba vá:
  - nối lại chat: gọi `OnReconectSuccess` khi socket mini nối lại xong (§8.1 câu 5);
  - số dư dưới 1 000 không dấu chấm: đọc `Number(String(t.balance).replace(/\./g, ""))` ở VUI:47-52, 93-95 (§7 V3; lead cổng DUYỆT 15/12);
  - tắt lớp "đang tải" trước popup khi lệnh cược bị từ chối: `hideLoading()` ở VVC:419-420 (§7 V4; lead cổng DUYỆT 15/12).
- Viết đặc tả các vá này vào `VA-CLIENT.md` của từng cổng, trạng thái CHỜ GÓI; làn Client đời B áp vào bản build gộp kế (§8.1 câu 5).
  **Xong 15/12**: vá V-VO-1, V-VO-2, V-VO-3, mục "Chờ gói … — V7 Volta của làn Live đời B" của [`go88/VA-CLIENT.md`](go88/VA-CLIENT.md) và
  [`hitclub/VA-CLIENT.md`](hitclub/VA-CLIENT.md). V-VO-1 thêm một cờ so với §8.1 câu 5: chỉ gửi lại 1805 khi hộp chat đang mở (hộp đã đóng thì
  không đăng ký lại).
- **Thiếu V14 thì Volta không vào được.** Client hỏi setting ở `gali.sb21.net` (VCM:55-57). CSP của cổng chỉ cho `connect-src 'self'`
  (`deploy/portal/Caddyfile:37`) nên bị chặn. Nhánh dự phòng tải từ GitHub (VLS:116-145) cũng bị chặn. Client hiện "Không thể kết nối tới máy
  chủ!" rồi về sảnh (VLS:147-154). Theo bản phát hành (đo 15/12 bằng `git merge-base --is-ancestor`):
  - **Go88** `41bdc9a86` chưa có V14 ⇒ Volta chưa vào được. Chờ chủ phát hành ứng viên `6c6370ff7` (có V14).
  - **Hitclub** `a4589828e` có V14 ⇒ sau khi V6 deploy, trang tới được game host. Còn thiếu ba vá V7 ở trên:
    - mất chat sau khi socket mini nối lại, tới lần mở hộp chat kế;
    - số dư dưới 1 000 hiện sai nhãn (người chơi đó không cược được, tối thiểu 1 000);
    - cược bị từ chối: lớp "đang tải" che popup chữ 20 s.
    Ba lỗi trên đọc từ mã, chưa đo trên client thật.
  - Thiếu không chỉ chat ⇒ không rơi vào ngoại lệ của §8.1 câu 6. Lead cổng chốt lại sau V6: mở không chờ V7 (§8.1 câu 6).
- → verify: build client; nhật ký mạng không có `sb21`, `sportb2`, `githubusercontent`; CSP sạch.
- Chủ thử trên client thật của hai cổng: vào game, cược Nhà / Khách, thấy kết quả và MD5, lịch sử, video, chat.

## 8. Câu lead chốt

1. **Chỗ rẽ**: B (`IVoltaClassicWire`, Sunwin không đổi byte) hay A (thân chung, đổi dây Sunwin, cần chủ duyệt và e2e Sunwin)? Đề xuất **B**.
2. **Chữ trả lời cược đời B** (`errorCode` = 1, kèm `message`). Đề xuất:
   - không đủ tiền ⇒ "Số dư không đủ";
   - ngoài giờ / ván đã đóng ⇒ "Đã hết thời gian đặt cược";
   - vượt mức ⇒ "Vượt quá mức cược tối đa";
   - bị cấm ⇒ lời của admin (`Banned`);
   - còn lại ⇒ "Đặt cược thất bại!";
   - chưa rõ ⇒ "Lệnh cược đang được xử lý, vui lòng xem lịch sử cược" (DOI-CHIEU §7.1 câu 7).
   - Người chơi thấy các chữ này. Theo luật chủ 14/12, lead chốt.
3. **Ô `1` và video.** Client chỉ hỏi link MỘT lần, lúc ô `1` bật.
   - (a) Như Sunwin: ô `1` = trận đã bắt đầu. Trận chưa có link lúc đó thì không có video.
   - (b) Ô `1` = đã bắt đầu VÀ đã có link, nhưng không chờ quá 10 s sau giờ bắt đầu.
   - Đề xuất (b), sau khi đo trên bản ghi đã có tỉ lệ trận có `video_link` lúc bắt đầu (xin lead số đo, em không đọc DB production).
   - Video mở ngay từ đầu: cách phát giống Sunwin, chạy trên tên miền của ta, không vé mới. Khác C5 câu 4 (tắt lúc đầu).
4. **429 của bộ giới hạn theo địa chỉ** (`LiveRoutes.AddressPolicy`) bị client đời B đọc là "bảo trì" (≥ 418) và đá về sảnh.
   - Nhịp REST của client: thống kê khi đổi trận, số dư sau mỗi cược. Thấp hơn xô token nhiều.
   - Đề xuất: không đổi bộ giới hạn; ghi rủi ro vào hợp đồng.
5. **Chat sau khi socket mini nối lại**: client không đăng ký lại (VPL:31-36 không ai gọi).
   - (a) vá client gọi `OnReconectSuccess` khi socket mini nối lại xong;
   - (b) để vậy: người chơi thoát vào lại thì có chat.
   - Đề xuất (a), đi chung đợt vá V7.
6. **Công tắc 313 trên hai cổng**: giữ đóng tới khi V1–V7 lên main và đã deploy; mở theo luật "game xong thì mở" của cổng. 313 cũng là
   bản Sunwin đang mở, nhưng công tắc theo từng database nên không đụng Sunwin.
7. **Thứ tự**: Volta sau C5 C1–C7 (em đề xuất), hay chen sau C4?

### 8.1 Lead cổng chốt 15/12

1. **B.** `IVoltaClassicWire` đăng ký MỘT lần trong `SocketDialects`, như `ITaiXiuWire`. Điều kiện:
   - bài byte Sunwin trước / sau cho MỌI tuyến Volta (REST + khung), ở cả MessagePack và JSON nếu tuyến có;
   - bộ Volta Sunwin chạy lại không sửa dòng nào;
   - dây chưa đăng ký ⇒ host chết lúc khởi động, có bài chứng minh.
2. **Chữ trả lời cược**: đúng 6 câu ở §8 câu 2, `errorCode` = 1 + `message`.
   - Chưa rõ (`MayBeTaken`) KHÔNG BAO GIỜ là thành công. Đột biến V4: trả `{}` cho `MayBeTaken` ⇒ bài đỏ.
   - Client đời B đã có chuỗi riêng cho trường hợp nào (tệp ngôn ngữ, prefab) thì dùng nguyên chuỗi đó, dẫn `file:dòng` trong hợp đồng.
   - Đã làm ở V4: hết giờ, không đủ số dư, vượt mức dùng chữ của trang; bảng chữ kèm `file:dòng` ở §7 V4.
   - Cược cửa kia của cùng trận (lead cổng chốt 15/12 khi soát V4): GIỮ "Đặt cược thất bại!" — trang không có chữ riêng. Chủ thử thấy khó
     hiểu thì lead chốt câu riêng ở V7.
3. **Ô `1`: (b).** Bật khi trận đã bắt đầu VÀ đã có link, chờ tối đa 10 s sau giờ bắt đầu; quá 10 s chưa có link thì bật không link (như Sunwin).
   - Số đo của lead trên DB Hitclub (trận về qua relay), 313:
     - 2.734 trận từ 12/12 13:37Z, 99,9 % có `video_link`; mọi trận đã kết thúc (2.711) đều có link;
     - dò 6 phút, 3 s một lần (15/12 ~19:33–19:39Z): 6 trận, lúc bắt đầu 0/6 có link; link đến lúc +2, +3, +3, +3, +3, +4 s.
   - ⇒ Kiểu Sunwin gần như trận nào cũng mất video; trần 10 s phủ hết mẫu.
   - Bài: link lúc +3 s ⇒ ô `1` bật đúng +3 s; không link ⇒ bật lúc +10 s. Đột biến bỏ điều kiện link ⇒ đỏ.
   - Video mở ngay từ đầu.
4. **429**: giữ bộ giới hạn; ghi rủi ro vào hợp đồng, kèm nhịp REST đo được của client (thống kê khi đổi trận, số dư sau mỗi cược).
5. **Chat sau khi nối lại: (a)**, vá client gọi `OnReconectSuccess`.
   - Mọi vá V7 (cùng origin, bỏ GitHub / oauth, `OnReconectSuccess`) theo luật gom vá nhỏ, build một lần: em viết đặc tả vá (tệp, dòng, lý
     do, cách kiểm) vào `VA-CLIENT.md` của từng cổng, trạng thái CHỜ GÓI.
   - Làn Client đời B áp vào bản build gộp kế; em không tự build client; phát hành vẫn chờ chủ.
6. **Công tắc 313 hai cổng**: giữ ĐÓNG. Mở theo luật "game xong thì mở" khi V1–V6 đã lên main và deploy hai cổng, VÀ bản client mang V7 đã
   phát hành — trừ khi thiếu V7 vẫn chơi được (chỉ thiếu chat sau khi nối lại) thì mở sau V6. Phải ghi rõ thiếu V7 thì cái gì hỏng (V7).
   - **Lead cổng chốt lại sau V6 (15/12)**: MỞ 313 trên CẢ HAI cổng khi V4 + V5 + V6 đã deploy hai cổng và lead kiểm xong; không chờ bản client
     mang V7. Phải có V4: thiếu nó, cược đời B nhận câu trả lời dạng Sunwin. Ba vá V7 còn thiếu chỉ là giao diện, không chạm tiền; chủ muốn mở
     để thử. Go88 mở luôn vì vô hại: bản phát hành 41bdc9a86 không vào được, ứng viên vào được ngay khi phát hành.
7. **Thứ tự**: Volta SAU C5 C1–C7.

## 9. Đính chính tài liệu

Các chỗ dưới đây đã sửa trong [`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §5 cùng commit:
- **Lịch sử Volta không gửi `size=9`.** Số 9 là mặc định của lớp (VLV:24), prefab đè lại: lịch sử cược 5, lịch sử trận 8.
- **Caddy của cổng KHÔNG chuyển `/ws/*`**, chỉ `/ws/card /ws/mini /ws/live` (`deploy/portal/Caddyfile:61`). `/ws/volta` phải thêm.
- **Ba vá đầu của V7 đã làm** (§7 V6, V7): setting cùng origin, bỏ GitHub, bỏ oauth (VCM:55-61, VLS:101-146) là V14 của làn Client (13/12).
  Kế hoạch viết "thiếu V7 thì Volta không vào được" là sai với Hitclub: bản phát hành `a4589828e` đã có V14. Đúng với Go88 `41bdc9a86`.
- **Con trỏ "khoá chỉ thêm khi cổng có game" sai dòng.** Là [`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md):270-273 (15/12, sau các dòng các làn chèn thêm), không phải :213.
- **DOI-CHIEU §7.3 câu 6** (token sảnh sống bao lâu) đã có lời đáp: chữ ký `sg_` sống bằng phiên đăng nhập, không có hạn riêng
  (`backend/src/Platform.Infrastructure/Identity/PostgresIdentityService.cs:691-712`). Socket Volta dựng URL một lần vẫn dùng được tới khi
  đăng xuất.
