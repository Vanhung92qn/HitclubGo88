# Hợp đồng dây — Poker đời B (Go88, Hitclub; gid 6)

Ngày: 2026-12-14 · Trạng thái: lead cổng soát ĐẠT ở mức nháp 2026-12-14, đã trả lời L1–L4 (Giai đoạn 1 của làn Game bài 2). Giai đoạn 2
(2026-12-15): mã nối D1–D6 trên main (P1); e2e hai cổng + đặt phòng `315` / `316` đời B gửi lead cổng soát (P2, kết quả cuối §18;
công tắc 6 vẫn đóng trên hai cổng) — dây trong bàn Poker của client đời B và
chỗ khác hợp đồng Sunwin. Khung bàn chung (sảnh, đặt phòng, vào / ra, `200`, `203`, `204`, `5`, `698`, `699`, `205`, chat, lỗi) KHÔNG
viết ở đây: hợp đồng khung bàn đời B `HOP-DONG-BAN-CHOI` của làn Bàn game bài (thư mục này; chưa có lúc viết).

Mục lục: 0 Tóm tắt · 1 Vận chuyển, gid · 2 Phần của khung bàn chung · 3 Lá bài · 4 `202` · 5 `754` · 6 `750` · 7 `751` · 8 `753` ·
9 `752` · 10 Lệnh client gửi · 11 Mức tố: không kẹp, vá client (khuôn chung Poker, Liêng, Xì Tố) · 12 Lá úp · 13 Tiền trên dây · 14 Thời gian ·
15 Hành vi sẵn của client · 16 So với Sunwin · 17 Hitclub khác gì · 18 Việc phải làm

**Nguồn.** Mã client dịch ngược, chỉ đọc: Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`), Hitclub `H:\out\hitclub_PROJECT` (HEAD
`a2227eca9`), gốc `assets/`. Bốn tệp của bundle Poker giống hệt nhau sau khi thay `T[0-9]{3}` bằng `T###` [ĐO], nên **mọi số dòng
bundle Poker dưới đây đúng cho cả hai cổng**. Luật: [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §15 (KHỚP Sunwin). Hợp đồng Sunwin của
cùng game: [`../../HOP-DONG-POKER.md`](../../HOP-DONG-POKER.md); thiết kế: [`../../THIET-KE-POKER.md`](../../THIET-KE-POKER.md).

Ký hiệu: **[ĐỌC]** người lập đã mở dòng đó ngày 2026-12-14 · **[ĐO]** đếm hay chạy máy · **[SUY]** rút từ hai loại trên, chưa kiểm
trên client chạy · **[ĐỊNH NGHĨA]** client không ràng buộc, hợp đồng tự đặt (đề xuất, lead cổng duyệt).

Viết tắt (dưới `assets/`):

| Viết tắt | Go88 | Hitclub |
|---|---|---|
| PKC | `subgames/poker/scripts/T650/PokerController.ts` | `…/T651/PokerController.ts`, cùng dòng |
| PKM | `subgames/poker/scripts/T650/PokerMessage.ts` | `…/T651/…`, cùng dòng |
| PKR | `subgames/poker/scripts/T650/PokerRequestHandler.ts` | `…/T651/…`, cùng dòng |
| PKV | `subgames/poker/scripts/T650/MainGamePokerViewModel.ts` | `…/T651/…`, cùng dòng |
| GC | `scripts/T606/GameController.ts` | cùng đường; từ dòng 289 trở đi Hitclub **trừ 2** (nó không đọc `As.chip` ở `310`, :281-288) |
| PV | `scripts/T608/PlayerView.ts` | cùng đường, cùng dòng |
| GCS | `scripts/T604/GameCardSprite.ts` | cùng đường, cùng dòng |
| MCH | `scripts/T642/MessageCardGameHandler.ts` | `scripts/T643/…`; bảng `GAME` cùng dòng |
| WCH · WHB | `scripts/T642/WSCardGameHandle.ts` · `scripts/T642/WSHandlerBase.ts` | `scripts/T643/…`; các dòng dẫn ở đây cùng số |
| GPM | `scripts/T606/GamePlayManager.ts` | cùng đường, cùng dòng ở các chỗ dẫn |
| PFB | `subgames/poker/_frompack/PokerViewModel_c765e669.prefab` (tên theo `H:\out`) | cùng tệp, trùng từng byte [ĐO] |

---

## 0. Tóm tắt: đời B khác Sunwin ở đâu

Luật KHỚP (SO-LUAT §15): bàn gid 6 đời B chạy nguyên họ `Games.Poker` và host `PokerGame`, mã chuẩn 6. Chỉ dây khác:

1. **`pots[].id` đánh từ 1.** Client lấy `id − 1` làm chỉ số ô nồi ở cả ba chỗ đọc nồi (PKC:906, :951, :1038). Sunwin đánh từ 0.
2. **`tP` và `fP` luôn là object.** Client đời B đọc `e.tP.uid`, `e.fP.pS`… không kiểm (PKC:299, :316-322, :329-335, :345), và
   không có `try … catch` nào bọc bộ xử lý khung (WHB:417-466 → WCH:340-372 → GC:226 → PKC:133-153) ⇒ thiếu một ô là `TypeError`,
   khung bị bỏ dở. Sunwin bỏ `tP` ở `753` lúc chạy bài và bỏ `fP` ở `753` / `752` khi không ai vừa hành động. Đời B gửi chỗ giữ
   `{uid:""}` (§6, §8, §9).
3. **`202` ở `gS` 4 phải có `cmc` là mảng**, và dòng của chính người nhận có `pi` thì phải có `cs` (PKC:180-181 → :599; :272-275).
4. **`752` thêm `iw`** trên dòng kết quả: client chỉ đọc ở dòng của chính mình, chọn tiếng thắng / thua (PKC:1117-1124).
5. **Thanh tố bước `b`, không giới hạn 100 nấc** (PKC:435-470). Trần tính trên đúng các ghế được chia chưa úp, nên trùng trần của luật
   (§11.1) [ĐỌC]. Không kẹp: TỐ vượt trần bị từ chối như Sunwin (§11, lead chọn 2026-12-14).
6. **Sau khi gửi một lệnh, client khoá nút tới lượt sau; lời từ chối không mở khoá** (PKC:396-433, :128-132). Sau một lời từ chối, người
   chơi đứng tới hết 20 s, rồi máy xem / úp hộ. Sửa bằng vá client VP-1 (§11.3).
7. Không có `709`; không tự nối lại khi nhận `750` lúc đang chơi; không tự gửi `699` sau `202` (mua chip đi cùng JoinRoom, khung chung).
8. Prefab chỉ có **5 ô nồi** (PFB, `listPkPots` 5 phần tử [ĐO]): nồi thứ 6 trở đi không vẽ (tiền vẫn đúng ở `m` từng ghế).

### 0.1 Nguồn của từng luật

Chủ chốt 14/12 (nguyên văn, phiếu chung `hitgo-CHUNG.md` §9): "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có
thì theo ý của bạn , còn nó có bất buộc theo nó không tự sửa". Ảnh luật Poker là `assets/resources/Help/luatCHoiPoker.png` (ảnh 1) và
`luatCHoiPoker2.png` (ảnh 2). Hai cổng có ảnh trùng từng byte [ĐO: sha256 G = H]. Đối chiếu từng điều với luật Sunwin R#
(`../../THIET-KE-POKER.md` §3) ở SO-LUAT §15; tóm lại:

| Luật | Nguồn | Theo | Sunwin |
|---|---|---|---|
| 52 lá, 2 < … < A; A làm lá thấp nhất cho sảnh "A,2,3,4,5" | ảnh 1 | ảnh | R14: khớp |
| 2 lá tẩy, rồi 3 / 1 / 1 lá chung; 4 vòng cược | ảnh 1 | ảnh | Hold'em: khớp |
| Người chia luân phiên theo chiều kim đồng hồ; SB bên trái người chia, BB kế trái SB | ảnh 1 | ảnh | R4, R5: khớp |
| BB = 2 × SB ("cược gấp đôi người thứ đầu tiên") | ảnh 1 | ảnh | R3: khớp |
| Mức của SB ("1/10 Tẩy") | ảnh 1 ghi một tỉ lệ không đọc ra số nào (không nói 1/10 của cái gì); client đặt SB = `b` của bàn (PKC:709-721) | lead chốt 14/12: theo Sunwin | R3: SB = `b` |
| Vòng cược kết thúc khi mọi người cược ngang nhau và không ai tố tiếp | ảnh 2 | ảnh | R7: khớp |
| Mọi người khác úp thì người tố thắng | ảnh 2 | ảnh | khớp |
| Người thắng ăn nồi; người tất tay chỉ ăn phần nồi tính tới lúc tất tay (nồi phụ) | ảnh 2 | ảnh | R11, R15: khớp |
| Úp, Tố, Tố tất, Theo, Xem | ảnh 2 | ảnh | khớp |
| Trần tố; mức tố ít nhất | ảnh không ghi | lead chốt 14/12: theo Sunwin (§11) | R8, R9 |
| Chia nồi khi hoà | ảnh không ghi | lead chốt 14/12: theo Sunwin | R16 |
| Phế | ảnh không ghi | lead chốt 14/12: theo Sunwin (P1, §18) | R17: 2% |
| Mức bàn, mua chip, số ghế | ảnh không ghi | lead chốt 14/12: theo Sunwin (P1, §18) | R2, R20 |
| Đồng hồ lượt | ảnh không ghi; client đếm 20 s (PKC:835) | theo Sunwin | R22: 20 s |

Không điều nào của ảnh khác luật Sunwin ⇒ không cần bản mới, mã chuẩn giữ 6.

## 1. Vận chuyển, gid

- Socket card, zone `"Simms"`, chỉ JSON (`JSON.stringify` của mảng, PKR:34, :40…). Khung trong bàn `[5,"Simms",roomID,{cmd,…}]` (PKR),
  **không mang gid**. Khung xuống `[5,{cmd,…}]` → WCH:340-372 → `MainGameViewModel.onReceiveMessage` → GC:226 rồi PKC:133-153.
- gid client **6** (`GAME.POKER`, MCH:86; `GAMEID.POKER = "vgcg_6"`, MCH:132). Màn bàn đặt `gameID = GAME.POKER` (PKV:15). gid 6 của
  Sunwin cũng là Poker: **không phải gid trùng khác game**. Bảng gid đời B vẫn ghi tường minh dòng **6 ↔ 6** (mã chuẩn 6); gid lạ
  không có dòng thì bị từ chối.
- Định tuyến `757`–`760` theo (zone, phòng → game, cmd) như mọi game bàn (`CLAUDE.md` §8): `757` ở bàn Poker là TỐ, `704` ở bàn Liêng là
  TỐ, `808` ở bàn Xì Tố là TỐ.
- Bộ xử lý của màn bàn: `1` lỗi (PKC:135-137); `750`–`754`, `709`, `757`–`760`, `755`, `756`, `698` cùng chuyển vào
  `onPokerEventReciveHandle` (PKC:138-151), nhưng nhánh chỉ có cho `754`, `750`, `751`, `753`, `752` (:289-360) ⇒ server không gửi các
  số còn lại cho màn bàn Poker.

## 2. Phần của khung bàn chung

Viết ở `HOP-DONG-BAN-CHOI` (làn Bàn game bài). Poker dùng các khung đó như sau [ĐỌC]; thấy thiếu gì thì báo làn đó:

| Khung | Poker dùng | Nguồn |
|---|---|---|
| Sảnh `300` | `[6,"Simms","channelPlugin",{cmd:300, aid:"1", gid:6}]` — `aid` là **chuỗi** | PKR:28-35 |
| Vào bàn có mua chip | `[3,"Simms",rid,pwd,null,{m}]` (6 phần tử) khi chơi nhanh ở Liêng / Xì Tố / Poker; đặt phòng thường mở popup mua chip trước | GPM:378-386; `scripts/T070/BaseScene.ts:393-416` (Hitclub `:404-…`) |
| `202` phần chung | `b`, `gS`, `rmT`, `aid`, `Mu`, `hpwd`, `tfeg`, `mMBI`, `MMBI`, `ps[]` (`uid`, `C`, `m`, `pS`, `sit`, `dn`, `r`, `pid`, `pi`, `As`, `rM`, `a`, `id`, `cb`), `cH`. Đời B: `a` là tên khung atlas `Avatar<n>`, như mọi bàn đời B (`HOP-DONG-BAN-CHOI` §3.3) | PKC:154-178; GC:338-362, :405-439 |
| `699` mua chip | Lên `{cmd:699, m}` (PKR:49-55; gọi ở PKC:1335-1339). Xuống `{uid, m}` ⇒ chip ghế (GC:291-295 → :558-572) | |
| `698` BẮT ĐẦU | `getCmdStart()` = `START_GAME_CARD` 698 (GC:1033-1035); Poker không ghi đè | |
| `310` | `As{vip,gold,chip,safe}`: Poker đặt `gameRutTien = true` (PKC:73) ⇒ `_realMoney = gold` (GC:936-948) | |

Hai ngưỡng client tự xét sau mỗi ván (`handlePendingPlayers`, PKC:1255-1315): `_realMoney < b` ⇒ "Bạn không đủ tiền tham gia bàn
chơi!" rồi tự rời bàn (:1276-1279); chip `< 2b` ⇒ mở popup mua thêm hoặc tự mua (:1306, :1373-1387).

## 3. Lá bài

Mã `0…51`: chất `S = mã % 4 + 1` (1 bích, 2 chuồn, 3 rô, 4 cơ), mặt `N = ⌊mã / 4⌋ + 1`, A thành 14; với Poker lá 2 giữ `N = 2`
(GCS:126-141). Trùng Sunwin (`../../HOP-DONG-POKER.md` §3). Client không chấm ai thắng; nó tự chấm nhãn bài của CHÍNH MÌNH sau mỗi lần
lật lá chung bằng `MauBinhCheckCard.getMark` (PKC:632-706) — bộ chấm đó đã đo khớp bản Sunwin trên mọi chi 5 lá (SO-LUAT §13.1).

## 4. `202` — phần riêng của Poker

`onGetInGameTableInfo` (PKC:154-210) [ĐỌC]. `gS` **4** ⇒ `VIEWING`, khác ⇒ `WAITING` (:166-169).

| Ô | Đọc ở | Nghĩa | So Sunwin |
|---|---|---|---|
| `b` | :156, `setGameConfig` | mù nhỏ = bước thanh tố | Giống |
| `rmT` | :158-159 | ms; `WAITING`: đếm ngược tới ván (`startBetting`, :207); `VIEWING`: thanh của ghế `pS` 6 (:235-240, :567-569) | Giống |
| `tfeg` | :171-173 | ms; pha kết quả (`timeToFinish`) | Giống |
| `cmc` | :180-181 → `newTurnRound("", cmc, false)` | Lá chung đã lật, vẽ không hoạt cảnh. 🔴 Đọc `cmc.length` không kiểm (:599) ⇒ **mọi `202` ở `gS` 4 phải có `cmc` là mảng** (rỗng được) | Sunwin `202` thường ở `gS` 4 không có `cmc` (`PokerFrames.Snapshot`) |
| `re` | :182, :190 | 1 = người nhận có ghế trong ván ⇒ dựng lại ván (`reconnectLastGame`, :211-250) | Giống |
| `bb`, `sb`, `D` | :183-186 | uid **chuỗi** (`setBlind(uid, 1|2)`, `setDealer`; :709-728) | Giống |
| `pots` | :186-189 → `setPots` | `[{id, m}]` nồi của các vòng trước. 🔴 **`id` từ 1** (:906); nồi `id − 1 ≥ 5` không vẽ (:908, PFB) | Sunwin từ 0 |
| `mb` | :191-193 | mức cược của vòng; chỉ đọc khi `re` | Giống |
| `ps[i].pi` | :260, :272, :281 | được chia ván này ⇒ vẽ 2 lá úp (ghế khác), `locPlayingPlayer` | Giống |
| `ps[i].cs` | :197-198, :273-275 | 2 mã của chính người nhận. 🔴 Dòng của mình có `pi` thì client đọc `cs.length` không kiểm (:273) ⇒ **dòng mình `pi` ⇒ có `cs`** | Sunwin `202` thường đánh `pi` cho mọi ghế được chia, kể cả ghế mình, không `cs` |
| `ps[i].pS` | GC:412 → PV | 0, 1 Úp … 5 Tất tay, **6 = tới lượt** (:235, :567) | Giống |
| `ps[i].cb` | GC:435-438 (chỉ ở `VIEWING`) | cược của ghế trong vòng hiện tại | Giống |

**`202` ở `gS` 4 mà không có ván để kể**: Sunwin gửi `PokerFrames.Snapshot` (không `cmc`, `pi` = được chia). Trên đời B khung đó làm
`TypeError` ở :599 (thiếu `cmc`) hoặc ở :273 (dòng mình `pi` mà không `cs`), bỏ dở `setCurrentBetStateForPlayers`, dấu D/SB/BB,
`updateReadyStatus`. [ĐỊNH NGHĨA] Đời B gửi `cmc:[]` và mọi dòng `pi:false` cho khung này: trang vẽ bàn xem, không lá, rồi `754` / `750`
kế tiếp đưa nó vào ván sau [SUY]. Lead đồng ý (câu L3, 2026-12-14).

🔴 **Sửa bản nháp (đo khi nối, 2026-12-15).** Bản nháp kể pha kết quả sau `752` vào đây — **sai**. Ở pha chờ và pha kết quả bàn gửi
`202` của bàn chờ, `gS` **1** (`TableActor.Seats.cs:398-401`: "never resume in a result phase") — không `cmc`, mọi `pi:false`, như
bàn chờ của mọi game. Khung `gS` 4 không ván chỉ ra khi bàn đang giữ một ván chưa kể (đang ghi ký quỹ, hoặc đã chia mà chưa kể `750`:
`WatchOf` trả null, `PokerRound.cs:142`) hoặc đang ghi quyết toán (`TableActor.Seats.cs:431-463` rơi về `TellPlain(…, Playing, …)`).
Đo (trước lượt 43 mọi dòng `a` là `""`, nay là `Avatar<n>`): vào bàn ở pha kết quả ⇒ `202` `gS` 1, không `cmc`, mọi dòng `pi:false` (bài PostgreSQL
`GenerationBTablesOnPostgresTests.Poker.cs`). Khung `gS` 4 không ván: bản vàng ở `PokerGenerationBFramesTests` (`cmc:[]`, mọi `pi:false`)
và bài chạy ngẫu nhiên đời B (`PokerTableRunTests`, đếm "plain 202 of a round" khi gặp); bài PostgreSQL không dừng được bàn giữa
lúc ghi ký quỹ nên không vào bàn đúng lúc đó. e2e qua dây đo lại trên host thật (P2, `e2e/genb-poker-wire.mjs`, bước L3): người xem rời ngay
sau `752` rồi vào lại qua pool ⇒ `[3,true,0,bàn,""]`, `202` `gS` 1, không `cmc`, không `re`, mọi dòng `pi:false`, không `cs` —
nhận trong 869 ms (Hitclub) và 43 ms (Go88) kể từ lúc rời; lượt lại trên nhánh rebase (Hitclub) 165 ms; đều trong pha kết quả (8,5 s).

Ghế được chia thì vào `this.players`, ghế không được chia vào hàng chờ (`locPlayingPlayer`, GC:885-907, gọi ở :285 và ở `750` :743);
người ngồi vào giữa ván cũng vào hàng chờ (GC:419-426; Poker và Xì Tố chặn cả lúc đang chia). Hàng chờ chỉ về bàn ở `handlePendingPlayers`
(GC:1045-1066, PKC:1290).

## 5. `754` — đếm ngược tới ván

`{cmd:754, T}` (ms) ⇒ `startBetting(T/1000)` (PKC:290-296 → GC:909-921). Giống Sunwin (`StartPolicy.ReadyThenCountdown(754, …)`).

## 6. `750` — chia bài

PKC:297-312 → `startGame` :729-809 [ĐỌC].

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `cs` | mảng | 2 mã của người nhận; `[]` cho ghế không được chia (`setArrayCard`, :744-747) |
| `lpi` | mảng uid | ghế được chia (`locPlayingPlayer`, :743) |
| `tP` | **object** `{uid}` | ghế hành động đầu tiên, nhận lượt **sau** hoạt cảnh chia (`finishPhatBai`, :797, :807, :820-827). 🔴 `e.tP.uid` không kiểm (:299) |
| `bb`, `sb` | **object** `{uid}` | mù lớn, mù nhỏ (:300-306) |
| `D` | chuỗi | người chia (:304, :307) |

- Client **tự trừ mù**: `setBlind` đặt `_currentBet` = `2b` cho BB, `b` cho SB (:709-722), rồi `setBetStateForPlayer(uid, 0, _currentBet,
  _money − _currentBet)` mỗi ghế chơi (:752-755); mức bàn = `2b` (:741). Giống Sunwin: `m` gửi trước `750` là chip TRƯỚC mù.
- Hai người: người chia là SB, như Sunwin. Đời B bật **cả hai dấu** SB và D trên cùng ghế (:305-307) — chỉ là hình.
- [ĐỊNH NGHĨA] Không ai hành động được (nhánh phòng thủ của luật, F1 làm nó không xảy ra — `../../HOP-DONG-POKER.md` §7.1): Sunwin bỏ
  `tP`; đời B gửi **`tP:{uid:""}`**: `finishPhatBai` → `nextTurn("")` → `getPlayer("")` = `undefined` (GC:396-398) ⇒ không ai được lượt.
- `750` đóng popup mua chip nếu đang mở (:310-311).

## 7. `751` — đổi lượt trong vòng

`{cmd:751, fP:{uid, pS, cb, m}, tP:{uid}, mb}` (PKC:313-325) ⇒ `setBetStateForPlayer(uid, pS, cb, m)` (:471-560: `cb` cược trong vòng,
`m` chip còn lại, đều tuyệt đối), rồi `nextTurn(tP.uid)` (:828-882, thanh 20 s). Giống Sunwin. Server không dội lại `757`–`760`.

## 8. `753` — sang vòng mới

`{cmd:753, fP, tP, cmc, pots, mb}` (PKC:326-342) → `newTurnRound(tP.uid, cmc)` (:572-708) rồi `updatePots(pots)` (:933-1082).

- Như Sunwin: xoá `cb` mọi ghế, mức bàn về 0 (`mb` bị ghi đè: gửi 0, :579-584); lật các lá `cmc` từ `_communityCards.length` tới hết
  (:599-631); lượt của `tP` chỉ bắt đầu khi lá mới cuối cùng lật xong, và chỉ khi `tP.uid` không rỗng (:623-627).
- 🔴 `pots[].id` **từ 1** (:951); `id` mới là nồi mới; nồi `id − 1 ≥ 5` không vẽ (:953).
- 🔴 **Chạy bài** (không ai cược được nữa): mỗi vòng còn lại một `753`. Đời B đọc `fP.pS`, `fP.cb`, `fP.m`, `tP.uid` không kiểm
  (:329-335) ⇒ [ĐỊNH NGHĨA]:
  - `753` đầu (có nước vừa đóng vòng): `fP` = nước đó như Sunwin; **`tP:{uid:""}`** (Sunwin: không `tP`);
  - các `753` sau (không ai hành động): **`fP:{uid:""}`** (`setBetStateForPlayer("")` → `getPlayer` `undefined`, :472-473, không làm gì)
    và **`tP:{uid:""}`** (Sunwin: không có cả hai).
  - Vẫn đúng một `753` mỗi vòng, kèm đủ lá của vòng (`753` có `tP` mà không có lá mới ⇒ không ai được lượt, :623).

## 9. `752` — kết ván

PKC:343-360 → `finishThisGame` :1083-1254 [ĐỌC]. `{cmd:752, fP, ps, cmc, pots}`:

- `fP`: nước cuối **và** dòng kết quả của ghế đó; client xử `ps` rồi `fP` (:349-353), nên ghế của `fP` không lặp trong `ps`. 🔴 `fP`
  đọc không kiểm (:345) ⇒ [ĐỊNH NGHĨA] ván kết sau chạy bài (Sunwin: không `fP`) gửi **`fP:{uid:""}`**: `setBetStateForPlayer("")` không
  làm gì, và vòng `finishThisGame` bỏ dòng có `getPlayer("")` = `undefined` (:1101-1102).
- Một dòng kết quả (`ps[i]`, và `fP`):

  | Ô | Đọc ở | Nghĩa | So Sunwin |
  |---|---|---|---|
  | `uid` | :1100 | | Giống |
  | `m` | :1125-1128 | chip sau quyết toán | Giống |
  | `rM` | :1127 | ví chính + chip (`_realMoney`; ngưỡng rời bàn :1276) | Giống (`../../HOP-DONG-POKER.md` §9) |
  | `mX` | :1115, :1130, :1134 | lãi / lỗ cả ván sau phế; > 0 ⇒ hoạt cảnh thắng, sáng `ph` | Giống |
  | **`iw`** | :1117-1124 | chỉ dòng của chính mình: truthy ⇒ tiếng thắng, khác ⇒ tiếng thua. [ĐỊNH NGHĨA] `iw = (mX > 0)` trên mọi dòng | **Mới** |
  | `cs` | :1130-1133, :1172-1176 | 2 mã ⇒ lật bài ghế đó (`latBai`, :883-902) | Giống |
  | `ph` | :1134-1171 | 5 mã tạo bài; chỉ đọc khi `mX > 0` | Giống |
  | `rh` | :1181-1245 | 0–9: Mậu thầu … TPS Thượng | Giống |
  | `pS`, `cb` | :345-348 | chỉ đọc ở `fP` | Giống |

- `cmc`: đủ 5 lá khi có so bài; ván kết vì mọi người khác úp ⇒ chỉ các lá đã lật (`newTurnRound("", cmc)`, :354-355). Giống.
- `pots[{id, m, wns}]` → `updatePots(pots, true)` (:355-358, :1036-1080): `wns` bắt buộc là mảng (:1043); 🔴 **`id` từ 1** (:1038).
- Pha kết quả `tfeg` (7.000 ms như Sunwin): bỏ bong bóng ở `tfeg` (:1107-1109), `handlePendingPlayers` ở `tfeg` (:1251-1252).

## 10. Lệnh client gửi

Mọi lệnh là `[5,"Simms",roomID,{…}]` (PKR) [ĐỌC]:

| cmd | Thân | Gửi khi | Nguồn |
|---|---|---|---|
| `757` | `{cmd, b}` | TỐ lần hai (lần một mở danh sách mức); `b` = mức đã chọn, ≠ 0 — phần THÊM trên mức theo | PKR:62-68; PKC:389-406 |
| `758` | `{cmd}` | THEO; hoặc "Theo tất" tự gửi khi tới lượt và còn thiếu (:836-837) | PKR:69-74; PKC:407-414 |
| `759` | `{cmd}` | ÚP; hoặc "Xem–Úp" tự gửi khi còn thiếu (:839-843) | PKR:75-80; PKC:415-421 |
| `760` | `{cmd}` | XEM; hoặc "Theo tất" / "Xem–Úp" khi đã đủ (:837, :844) | PKR:81-86; PKC:428-434 |
| `699` | `{cmd, m}` | mua chip (popup hay tự mua) — khung chung | PKR:49-55; PKC:1335-1339 |

- Không ai gọi `sendReadyToDealCard` (`754`), `sendWithdrawMoney` (`755`), `sendStandUp` (`756`), `sendStart` của PKR (`698`; BẮT ĐẦU đi
  đường khung chung) [ĐỌC: tìm mọi `PokerRequestHandler.getInstance()` trong `assets/`: 5 chỗ, đều ở PKC].
- Nút (PKC:846-870): XEM thay THEO khi cược mình = mức bàn; TỐ ẩn khi danh sách mức rỗng hay mức cuối ≤ 0, khi không đủ để theo, khi
  `_realMoney` hoặc chip bằng 0.
- 🔴 Mỗi lệnh đặt `isClick = true` (:400, :409, :417, :430). Chỉ `nextTurn` (:850, :874), `newTurnRound` (:592), chia (:738) và kết ván
  (:1087) mở lại. Lời từ chối `[5,{cmd:1, mgs}]` chỉ hiện popup (:128-132), nên sau một lời từ chối người chơi không bấm được gì tới hết
  giờ; máy của server xem hoặc úp hộ (R13). Sửa bằng vá client VP-1 (§11.3). Server vẫn từ chối mọi điều luật không nhận, như Sunwin.

## 11. Mức tố: không kẹp — server giữ luật Sunwin, vá client chỗ tính sai (khuôn chung Poker `757.b`, Liêng `704.b`, Xì Tố `808.b`)

**Quyết định** (lead cổng, 2026-12-14, phương án (B)): áp định hướng chủ 14/12 (phiếu chung `hitgo-CHUNG.md` §9: "không phải bắt buộc gì
cũng theo client … theo những gì mình đã có thì nên theo, có thể cho phép sửa client"). Bỏ kẹp đã duyệt sáng cùng ngày (L2 (b), L4 A, §18):
- server từ chối TỐ vượt trần như Sunwin;
- phương ngữ đời B không có nhánh luật nào: không cờ kẹp ở `IPokerWire`, không nhánh "trần ≤ 0 nhận như THEO";
- client nào tính trần sai thì vá client (làn Client).

Không đổi dòng nào của luật Sunwin. `Round.ChipCeiling` không làm: `RaiseRangeOf` không cần nó. Hợp đồng Liêng và Xì Tố theo đúng khuôn
mục này: mỗi game tự chứng minh (a), (b), (c) dưới đây bằng mã client của CẢ Go88 (G) và Hitclub (H).

Nguồn: bundle Poker G `T650`, H `T651` giống nhau từng dòng sau khi bỏ số thư mục (§17) [ĐO] ⇒ mọi dòng PKC dưới đây đúng cho cả hai.

### 11.1 (a) Trần thanh tố của client = trần luật [ĐỌC, G và H]

`setBetsListView` (PKC:435-470):
- trần `e` = chip mình sau khi theo (`_money − currentMaxBet + _currentBet`); nếu đó là số lớn nhất trong danh sách các ghế `this.players`
  chưa úp (`state != 1`) thì lấy số lớn thứ hai (:437-448);
- các mức: `b`, `2b`, … dưới `e`, rồi chính `e`; `e ≤ b` thì chỉ có `e` (:449-460). Không giới hạn số nấc.

`this.players` trong ván chỉ gồm ghế được chia và chính mình (`locPlayingPlayer`, GC:885-907; §4). Mình không được chia thì không có
lượt. Vậy trần của client **bằng** trần của luật Sunwin R8 (`RaiseRangeOf`, `Games.Poker/Round.cs:650-655`: min(chip mình sau khi theo,
chip-sau-khi-theo lớn nhất của ghế khác chưa úp)) khi hai bên cùng trạng thái. Câu [SUY] của SO-LUAT §15 ("tính cả ghế ngồi chờ không được
chia") không đúng với mã: đã sửa (commit `1f4ff83a`).

Mức thấp nhất client chào là `b` của bàn (`this.bet` = `202.b`, mù nhỏ), hoặc chính `e` khi `e ≤ b` (PKC:449-451). Luật: `Least` =
min(mức cược bàn, `Most`) (`Round.cs:654`) ⇒ mọi mức trong danh sách nằm trong [`Least`, `Most`]. Luật không đòi bước: các mức `2b`, `3b`…
của client đều hợp lệ.

### 11.2 (b) Trần ≤ 0 ⇒ client ẩn nút TỐ [ĐỌC, G và H]

- Tới lượt mình, `nextTurn` gọi `setBetsListView(true)` (PKC:853). `e ≤ 0` ⇒ danh sách chỉ có `[e]` (PKC:449-451) ⇒ mức cuối ≤ 0 ⇒
  `isDisTo = true` (PKC:461-466) ⇒ `toBtn` ẩn (PKC:854-858).
- Nút TỐ cũng ẩn khi không đủ tiền theo (PKC:859-863), và khi `_realMoney` hay chip bằng 0 (PKC:867-869).
- Vậy client không chào TỐ khi trần ≤ 0. Không cần vá.

### 11.3 (c) Lời từ chối: server đã đúng; client cần MỘT vá để nút không treo

- **Server**: `Round.Check` trả `CannotRaise` / `RaiseOutOfRange` (`Games.Poker/Round.cs:428-437`). `PokerRound` đổi thành
  `RoundStep.Refused("Mức tố không hợp lệ.")` (`PokerRound.cs:213-221`, `PokerWords.cs:20`). Tầng bàn chỉ gửi `TableFrames.Error`
  `[5,{cmd:1, mgs}]` cho ghế đó, rồi dừng: không `Commit`, không đổi lượt, không ghi gì vào DB (`TableActor.Round.cs:87-95`).
- **Client**: khung `1` → `handleErrorMessage` → popup `mgs` (PKC:128-137). Khung được xử, nhưng `isClick` vẫn là `true`. Nó chỉ được
  mở lại ở `newTurnRound` (:592), lúc chia (:738), ở `nextTurn` (:850, :874) và lúc kết ván (:1087). Mọi nút đều đọc cờ này: TỐ (:398-400),
  THEO (:408), ÚP (:416), XEM (:429). Vậy sau một lời từ chối, người chơi không bấm được gì tới hết 20 s, rồi máy server xem hoặc úp hộ (R13).
  Mọi lời từ chối khác cùng đường đều bị như vậy (`NotYourTurn`, `MustCallOrFold`…).
- ⇒ **Vá client VP-1** (gửi làn Client): trong `handleErrorMessage` (PKC:128-132) thêm `this.isClick = false`. Sửa cùng chỗ ở G `T650` và
  H `T651`. Nút còn hiện (lời từ chối không ẩn `btnToTheoUp`), nên chỉ cần mở cờ.
  - Người chơi thấy gì khác: sau toast lỗi, bấm lại được ngay. Trước đây phải đứng tới hết giờ.
  - Cách kiểm: Preview của editor, bàn thật. Tới lượt mình, gửi tay một `757` có `b` vượt trần (qua `CardGameCommonRequest` ở console)
    ⇒ toast "Mức tố không hợp lệ.". Rồi bấm THEO ⇒ `758` đi, khung `751` về.
  - Trước khi có bản build vá: client cũ thấy toast rồi đứng tới hết giờ. Lead chấp nhận (2026-12-14). Ở Poker việc này chỉ xảy ra khi
    lệch trạng thái, vì (a) đúng.

### 11.4 Chốt kiểm (Giai đoạn 2; PostgreSQL thật)

- Bài dây đầu–cuối, JSON, trên dây đời B: tới lượt, gửi `757` có `b` = `Most + 1`.
  - Nhận đúng một khung `[5,{cmd:1, mgs:"Mức tố không hợp lệ."}]`, chỉ ở socket đó.
  - Không khung `751` / `753` nào; lượt vẫn của ghế đó.
  - Số dòng cược / sổ cái của bàn không đổi: đếm trước và sau, trên DB.
- Cùng bài ở `b` = `Most` ⇒ nhận. Phép đột biến của khung lỗi: gửi lỗi thiếu `mgs` ⇒ bài đỏ (client đọc `t.length`, PKC:129).
- Dây Sunwin: cùng lệnh, cùng lời từ chối, khung giữ nguyên byte, cả MessagePack lẫn JSON.
- Không có đột biến "kẹp": không còn mã kẹp.

## 12. Lá úp — ai thấy gì

Như Sunwin (`../../HOP-DONG-POKER.md` §8), không có ô mới mang lá:

| Khung | Mang lá của | Ai nhận |
|---|---|---|
| `750.cs` | người nhận | chỉ người nhận; ghế không được chia `[]` |
| `202.ps[mình].cs` (`re` 1) | người nhận | chỉ người nhận |
| `753.cmc`, `202.cmc`, `752.cmc` | lá chung đã tới lúc lật | cả bàn |
| `752.*.cs`, `*.rh`, `*.ph` | ghế còn bài lúc so bài | cả bàn |

`iw` và chỗ giữ `{uid:""}` không mang gì của bài. `202` ở pha kết quả là `202` của bàn chờ (`gS` 1, §4), `202` không ván ở `gS` 4 gửi
`pi:false` cho mọi dòng, nên cả hai không cần `cs` của ai.
Chốt (Giai đoạn 2): bộ soi bất-can-thiệp của Sunwin chạy trên dây đời B — đổi lá chung chưa lật và lá của ghế khác ⇒ mọi khung tới X giống
từng byte tới lúc lá đó lật. Đột biến: `753` gửi trước một lá của vòng sau ⇒ đỏ.

## 13. Tiền trên dây

Như Sunwin (`../../HOP-DONG-POKER.md` §9): `m` chip ghế, `cb` cược trong vòng, `mb` mức của vòng, `pots[].m` tích luỹ, `mX` lãi / lỗ
sau phế, `rM` ví + chip, `mMBI` / `MMBI`; mọi số nguyên ≤ 2^53 − 1. Client không tính tiền ngoài trừ mù lúc chia (§6). Khác: `pots[].id`
từ 1; `iw`.

## 14. Thời gian

| Mốc | Đời B | So Sunwin |
|---|---|---|
| Lượt | 20 s cứng (`startCountDown(20)`, PKC:835) | Giống |
| Hoạt cảnh chia tới lúc trao lượt | ghế ở vị trí `n` trong thứ tự chia, lá thứ hai: `0,8 + 0,18 × (n + số ghế)` s (:797); trang không được chia: `0,8 + 0,18 × (2 × số ghế − 1)` (:805-807). Lâu nhất `0,8 + 0,18 × (2n − 1)` | Giống công thức; thứ tự chia đời B bắt đầu từ SB (:760-775) |
| Lật lá chung tới lúc trao lượt | flop `0,15 + 0,06 + 0,1 + 0,34` = 0,65 s; turn, river 0,49 s (:611-628) | Giống |
| Pha kết quả | `tfeg` (7.000 ms) | Giống |
| Đếm ngược tới ván | `754.T` (15.000 ms) | Giống |

## 15. Hành vi sẵn của client — ghi lại, không sửa

1. Không `try … catch` quanh bộ xử lý khung (§0 mục 2): một ô thiếu làm khung bỏ dở mà không báo gì. Sunwin có `catch` rỗng (`../../HOP-DONG-POKER.md`
   §13.6) — cũng im, nhưng ở đời B phần sau của khung không chạy.
2. 5 ô nồi (PFB). Ván 9 ghế có thể có tới 9 nồi; nồi 6–9 không vẽ, phỉnh của chúng không bay (PKC:908, :953, :978-980, :1040-1042).
   Tiền đúng theo `m` từng ghế. Muốn vẽ đủ là vá client (người chơi thấy) ⇒ đề xuất riêng nếu cần.
3. Tự rời bàn sau 3 ván liền không thao tác khi đã ngồi (`_khongThaoTac`, PKC:1269-1272) và khi `_realMoney < b` (:1276-1279).
4. `310` đặt `_realMoney = gold` (ví, không cộng chip; GC:936-948) trong khi `202` / `752` đặt `rM` = ví + chip. Client chỉ gửi `310` khi trang
   lấy lại focus trên điện thoại và ở màn nạp / rút (`../go88/HOP-DONG-TAI-XIU.md` §5) ⇒ sau đó ngưỡng `_realMoney < b` xét theo ví [SUY:
   chưa đo trên client chạy].
5. Nhãn bài tự chấm "mậu thầu" chỉ hiện khi `getMark` = 0 (PKC:693-695) — chỉ là hình.

## 16. So với Sunwin

| Mục | Sunwin (`../../HOP-DONG-POKER.md`) | Đời B | Kết luận |
|---|---|---|---|
| Mã hoá | MessagePack, JSON | JSON | Khác (khung chung) |
| `202` `gS` 4 không ván | không `cmc`; `pi` theo được chia | phải có `cmc`; dòng mình `pi` ⇒ `cs` | Khác: §4 |
| `pots[].id` | từ 0 | từ 1 | Khác |
| `750.tP` | vắng khi không ai hành động được | luôn object; `{uid:""}` | Khác |
| `753` chạy bài | không `tP`; các vòng sau không `fP` | `tP:{uid:""}`; `fP:{uid:""}` | Khác |
| `752` sau chạy bài | không `fP` | `fP:{uid:""}` | Khác |
| `752` dòng | `uid,m,mX,rM,rh?,cs?,ph?` | thêm `iw` | Đời B thêm ô |
| `709` | không | không | Giống |
| Thanh tố | nấc ≤ 100, trần R8 | nấc `b`, cùng trần | Giống trần; server nhận mọi mức trong khoảng |
| `757.b` vượt trần | từ chối | từ chối (§11) | Giống |
| Lời từ chối | popup | popup, nút khoá tới lượt sau | Khác hành vi client |
| `750` khi đang chơi | tự nối lại | không | Khác hành vi client |
| `699` sau `202` | tự gửi khi chip 0 | không; mua chip cùng JoinRoom | Khung chung |
| Ô nồi | dựng theo `id` mới | 5 ô cố định | Khác hình |
| Dấu SB / D hai người | một dấu mỗi ghế | cả hai | Khác hình |

## 17. Hitclub khác gì

- Bundle Poker: bốn tệp giống hệt sau khi chuẩn hoá `T###`, cùng số dòng; prefab trùng từng byte [ĐO].
- `GameController`: Hitclub không đọc `As.chip` ở `310` (GC:281-288 Go88); không chạm khung Poker.
- `WSCardGameHandle`: khác thứ tự import, một dòng log ở popup nối lại, nhánh `NICEPAY_SUCCESS`; không chạm khung bàn.

⇒ Một bảng dây đời B cho cả hai cổng.

## 18. Việc phải làm

**Host** (không đổi luật):
- H1. Bàn gid client 6 dùng `PokerGame` nguyên, mã chuẩn 6; không migration, không công tắc mới (công tắc 6 có sẵn, trên cổng đang đóng
  tới khi chủ duyệt mở).
- H2. Không có: luật và `PokerRound` giữ nguyên; không kẹp (§11).

**Dây** (đời B; cách gắn theo khung bàn chung của làn Bàn game bài):
- D1. Như Sâm và Tiến Lên trên main (không có `IPokerWire`): `PokerGame(TableWireKind)` nhận dây của host lúc đăng ký
  (`CardTableHosting`, `configuration.CardTablesWire()`), `PokerRound` mang nó sang từng ván; `PokerFrames` có quá tải theo
  `TableWireKind`, quá tải Sunwin cũ gọi nó với `Sunwin` nên khung Sunwin giữ nguyên byte. `202` đọc `TableSnapshot.Wire`. Các kiểu khung
  (`PokerFrameTypes.cs`) mang dây; `ToWire()` của seam đông cứng giữ chữ ký. Bot đọc cả hai dây (`PokerBotPlayer.TurnOf`: `tP {uid:""}` là
  "không ai tới lượt").
- D2. `pots[].id` = chỉ số + 1 ở `202`, `753`, `752`.
- D3. `tP` / `fP` luôn có: `{uid:""}` ở `750`, `753`, `752` theo §6, §8, §9.
- D4. `202` ở `gS` 4: `cmc` luôn là mảng; dòng mình `pi` chỉ khi có `cs`; khung không ván: `cmc:[]`, mọi `pi:false`.
- D5. `iw = mX > 0` trên mọi dòng `752`.
- D6. Bảng gid đời B: 6 ↔ 6; lệnh bàn `757`–`760` đăng ký theo bàn → game.

**Client** (gửi làn Client; ghi "người chơi thấy gì khác" trong gói soát):
- VP-1. Mở `isClick` khi nhận lỗi `1` (§11.3). Bắt buộc theo điều kiện của lead (nút không treo sau một lời từ chối).
- Tuỳ chọn: vẽ đủ nồi khi quá 5 (§15.2).

**Thiết lập bàn** (đã chốt):
- P1. Bàn Poker đời B: 15 mức cược (mù nhỏ 100 … 10 tr), mua chip 40 × / 200 × mù nhỏ, bàn 5 và 9 ghế, phế 2 % như Sunwin (R2, R3, R17)?
  Client đời B không có số nào: sảnh, mức và mua chip đều do server gửi (`300`, `202`); ảnh luật không ghi phế (SO-LUAT §15).
  — **Lead chốt mặc định theo Sunwin, 14/12**; không chờ chủ.

**Câu đã hỏi lead cổng** (lead trả lời 2026-12-14):
- L1. `iw = (mX > 0)` (§9)? — **Đồng ý**, trên mọi dòng. Client dùng cùng điều kiện cho hoạt cảnh thắng (PKC:1115), nên tiếng và hình
  không lệch nhau.
- L2. Trần chip ≤ 0 mà client chào TỐ: (a) từ chối, hay (b) nhận như THEO? — Sáng 14/12 lead chọn (b). **Chiều cùng ngày lead bỏ** khi
  chọn phương án không kẹp (§11). Client không chào TỐ khi trần ≤ 0 (§11.2).
- L3. `202` ở `gS` 4 khi không có ván để kể: `cmc:[]` và mọi `pi:false`, hay gửi `gS` 1? — **`cmc:[]` + mọi `pi:false`**. e2e đo hai thời
  điểm (vào trước khi chia; vào giữa pha kết quả sau `752`) và ghi kết quả vào §4.
- L4. Chỗ kẹp: `PokerRound.Handle` (A) hay tầng bàn đời B (B)? — Sáng 14/12 lead chọn A. **Chiều cùng ngày lead bỏ**: không kẹp (§11).

**Chốt kiểm khi nối** (ngoài mục 7 của phiếu chung):
- Một ván đầu–cuối trên PostgreSQL thật qua dây đời B: chia, tố, sang đủ 4 vòng, tất tay + chạy bài, so bài, nồi phụ ≥ 2; sổ cân;
  tiền từng ghế bằng luật Sunwin.
- `pots[].id` từ 1: bài dây; đột biến đánh từ 0 ⇒ đỏ.
- `tP` / `fP` chỗ giữ có mặt ở `750` / `753` / `752` chạy bài: bài dây; đột biến bỏ ⇒ đỏ (và e2e client: bàn treo).
- Không lộ: §12, có đột biến.
- Tố vượt trần bị từ chối, không ghi gì: §11.4.
- Sunwin: `PokerFramesTests`, bài dây Poker Sunwin, cả hai mã hoá, giữ nguyên byte.
- e2e client thật hai cổng (Hitclub qua giao diện; Go88 qua dây tới khi có bản build mới — phiếu chung mục 7.5): một ván có chạy bài và
  một lần tố vượt trần (sau bản build có VP-1: bấm lại được ngay); đối soát sổ cái sạch.

**Kết quả P2** (2026-12-15, làn Game bài 2; stack e2e cục bộ `genb-local`, DB riêng của lượt; công tắc 6 chỉ mở trong DB đó, trên hai
cổng vẫn ĐÓNG). Số đo dưới đây là của nhánh `portal/cards2-poker-p2` trên main (khoá cổng e2e 18699 có sẵn), mỗi lượt chạy lúc CPU < 60 %.

🔴 **Kết luận: mở 6 được trước khi chủ phát hành ứng viên** — với điều kiện gói P2 (`315` / `316` đời B, `HOP-DONG-BAN-CHOI` §2.10) đã lên
main và hai cổng đã deploy. Trước đó CHƠI NHANH treo trên mọi bản. Trên hai bản đang phát hành không ai tới được ghế Poker: Hitclub
a4589828e có sảnh 0 ô (lỗi C2, `sortTab`), còn Go88 41bdc9a86 không đăng nhập được qua giao diện. Vậy thiếu VP-1 không chạm ai.

| Lượt | Bản build | Kết quả |
|---|---|---|
| Qua dây (`cardswire`, không trình duyệt) | Hitclub 7c84fc633 · Go88 6c6370ff7 | ĐẠT: Hitclub 26 bước, Go88 25 bước (trước rebase) |
| Qua trang (`cards`) | Hitclub 7c84fc633 (ứng viên) | ĐẠT 23 bước |
| Qua trang (`cards`) | Go88 6c6370ff7 (ứng viên) | ĐẠT 24 bước |
| Lượt ngắn (`cards`, vào bằng `lr`) | Hitclub a4589828e (đang phát hành) | ĐẠT 15 bước |
| Lượt ngắn (`cards`, vào bằng `lr`) | Go88 41bdc9a86 (đang phát hành) | DỪNG ở đăng nhập (dưới) |

Mọi lượt: đối soát sổ sạch (34–35 tài khoản, 7–11 giao dịch), công tắc 6 đóng lại như lúc vào, không vi phạm CSP, không lỗi trang, không gọi
nguồn ngoài, REST 200.

- **Qua dây** (`e2e/genb-poker-wire.mjs`): ván có tất tay, chạy bài, nồi phụ; người xem vào giữa ván; tố vượt trần bị từ chối; `lr` về ghế.
  - **Chỉnh bài admin**: chỉ admin của stack e2e cục bộ (DB của lượt, TOTP của lượt); không gọi admin của cổng. `POST
    /api/admin/card-deal/set-hand` cho ghế ít chip một tay mạnh nhất ⇒ lệnh id 1 áp vào ván 1, `reached: true`. Ghế đó thắng nồi chính
    24 tr.
  - **L3**: số đo ở §4 (`202` `gS` 1; Hitclub 869 ms rồi 165 ms, Go88 43 ms).
- **Qua trang, ứng viên**: chuỗi CHƠI NHANH → `315` → ngồi bàn, cùng số trên hai cổng:
  1. trang gửi `307 {gid:6, b:0, inc:false}` ⇒ `ri` = pool 2000012586, `b` 200.000, `mMBI` 8 tr, `MMBI` 40 tr;
  2. trang gửi `315 {rid: 2000012586}` ⇒ `{cmd:315, tfb:15000, rid:1, b:200000, MMBI:40000000, mMBI:8000000, sid:1, hpwd:false}`;
  3. trang gửi `[3,"Simms",1,"",null,{"m":8000000}]` ⇒ `[3,true,0,1,""]` ⇒ `202` `gS` 1 (`pi:false`) ⇒ `699`;
  4. bàn trên màn hình, chip 8 tr; trên sổ: ví bàn 8 tr, ví chính 2 tr.

  Sau đó:
  - Trang tự gửi sẵn sàng (`autoReady`, PKC:68), rồi `754` T 15000 và `750` chia cho ba ghế.
  - Tải lại trang ở flop ⇒ `100` `lr {gid:6, rid:1, pwd:""}` ⇒ `[3,"Simms",1,"",true]` ⇒ `202` `re` 1 `gS` 4: hai lá của mình, không lá
    ai khác; lá + flop lại trên màn hình sau 3,3 s (Hitclub) / 3,1 s (Go88).
  - **VP-1** (có trong ứng viên): tố 7.600.001 qua nút "Tố" ⇒ `[5,{cmd:1, mgs:"Mức tố không hợp lệ."}]` chỉ ghế đó, có toast; nút bấm lại
    được ngay, "Theo" đi lên dây trong cùng lượt.
  - Chạy bài 2 vòng, `752`: `fP {uid:""}`, nồi từ 1, `iw` = `mX > 0`, `m` = ví bàn trên sổ, chip trên màn hình = sổ.
  - Không lộ: mọi lệnh của ghế trang là một lần bấm (3 = 3); không khung nào trước `752` kể lá trang không được xem. K8: mọi `300` gid 6.
  - Go88: lượt đầu (trước rebase) dừng ở bước khởi động lúc CPU 69 % (popup đăng nhập chưa "thấy" trong 150 s); mọi lượt sau ở
    CPU < 60 % đều ĐẠT. Là tải máy, không phải lỗi bản build.
- **Bản đang phát hành** (sảnh 0 ô): ba ghế ngồi qua socket node, ván chia. Tới flop, socket node của tài khoản trang đóng và trang đăng
  nhập qua popup.
  - **Hitclub a4589828e**: REST đăng nhập 200 ⇒ `100` `lr {gid:6, rid:1, pwd:""}` ⇒ `[3,"Simms",1,"",true]` ⇒ `[3,true,0,1,""]` ⇒ `202`
    `re` 1 `gS` 4 (hai lá của mình, không lá ai khác) ⇒ bàn Poker + flop trên màn hình. Chơi tiếp bằng nút tới `752`; chip trên màn hình =
    sổ.
  - **Thiếu VP-1 hỏng gì** (đo trên Hitclub a4589828e, hai lượt):
    - tố 7.600.001 ⇒ lỗi `1` chỉ ghế đó, có toast;
    - 2 s sau nút vẫn khoá (`isClick` còn bật); bấm "Xem" không gửi gì lên dây;
    - server xem hộ sau 20,3 s / 20,8 s (`751` `fP` `pS` 3);
    - vòng sau nút bấm lại được (`newTurnRound` mở cờ).

    Đúng như §11.3 dự đoán. Chỉ xảy ra khi client và server lệch trạng thái, vì client không chào mức vượt trần (§11.1).
  - **Go88 41bdc9a86 không đăng nhập được qua giao diện.** Đo: bấm OK của popup đăng nhập ⇒ `ReferenceError: fb2 is not defined` ở
    `requestLogin2` (`assets/main/index.38f2e.js:1:7196558`, gọi từ `requestLogin`); 0 yêu cầu `/api/user/login`; không toast. Là lỗi đã
    biết của vá 3 (VA-CLIENT Go88, "Lỗi của vá 3"); vá 11 sửa nó trong ứng viên 6c6370ff7.
- **Bẫy của e2e (đã sửa)**: ghế node đi ngay khi lá vừa lật ⇒ `nextTurn` muộn của trang (sau hoạt cảnh lá, `newTurnRound`) ẩn thanh lượt
  mà `751` vừa giao. Người thật và bot không đi sớm thế: bot chờ `PokerClock.StreetAnimation`. e2e giờ cho ghế node chờ hoạt cảnh chia
  (2,5 s) và lật lá (1 s).
