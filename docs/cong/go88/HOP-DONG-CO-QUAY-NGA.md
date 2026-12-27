# Hợp đồng dây — Cò Quay Nga đời B (Go88, Hitclub; gid client 98, lối vào `vgmn_98`; mã chuẩn 611)

Ngày: 2026-12-27 · Trạng thái: **lead đã chốt** (chat 24 đợt 4, phiếu `H:\giao-viec\dot-4\24-co-quay-nga.md`).
Mười câu ở mục 16 đã có trả lời; hai chỗ lead chốt **khác** đề xuất ban đầu: phế (mục 2) và thời điểm áp cần gạt (mục 7, 8.3).

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Bảng trả · 3 Socket và định tuyến · 4 Vòng đời ván và nhịp ·
5 Lệnh lên · 6 Khung xuống · 7 Không lộ kết quả · 8 Tiền và hũ · 9 Số dư · 10 REST và cấu hình · 11 Ô sảnh và bảng hũ sảnh ·
12 Lỗi sẵn của client · 13 Không có bản Sunwin · 14 Hitclub khác gì · 15 Việc phải làm · 16 Lead đã chốt

**Nguồn** (đọc ngày 2026-12-27): client Hitclub `Client/hitclub`, client Go88 `Client/go88-m1` trong repo này; backend `main` `1f74e7e85`.

Ký hiệu như các hợp đồng khác: **[ĐỌC]** mở đúng dòng · **[ĐO]** chạy lệnh, kết quả ghi ngay đó · **[SUY]** rút từ dòng đã đọc ·
**[ĐỊNH NGHĨA]** client không quy định, hợp đồng đề xuất, lead chốt.

Tài liệu liên quan: khuôn của hợp đồng này là [`HOP-DONG-BAT-MON.md`](HOP-DONG-BAT-MON.md) (cùng socket mini, cùng hình lệnh);
hũ [`../../THIET-KE-HU.md`](../../THIET-KE-HU.md); cần gạt admin [`../../THIET-KE-ADMIN-CAN-THIEP.md`](../../THIET-KE-ADMIN-CAN-THIEP.md) §3;
sảnh [`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md) §2.3.

Viết tắt. Mã game nằm trong bundle `assets/subgames/russianroulette/scripts/`; **Hitclub `T658`–`T669`, Go88 `T657`–`T668`**
(lệch đúng một đơn vị, mục 0). Dưới đây ghi số thư mục **Hitclub**; Go88 trừ 1.

| Viết tắt | Tệp (tên như nhau ở hai client) |
|---|---|
| CTRL · CTL · UI · DEF | `T666/RRController.ts` · `T666/RRCtrl.ts` · `T669/RRUI.ts` · `T666/RRDefine.ts` |
| REQ · RSP · SIM | `T661/RRRequestHandle.ts` · `T661/RRResponseHandle.ts` · `T661/RRRequestHandleSim.ts` |
| END · MOD · MD5 · CDB | `T666/RREndPhase.ts` · `T666/RRGameModel.ts` · `T666/RRMD5.ts` · `T666/RRCountDownBar.ts` |
| BIT · BMI · CHIP · CHS | `T658/RRBetItem.ts` · `T658/RRBetMoneyInfo.ts` · `T661/RRChipCoodinator.ts` · `T660/RRChipSelector.ts` |
| JP · JPE · JPH · JPR | `T662/RRJackpot.ts` · `T662/RRJackpotEntry.ts` · `T662/RRJackpotHistoryItem.ts` · `T662/RRJackpotRanking.ts` |
| BHI · BHD · PLS · PLI | `T659/RRBetHistoryItem.ts` · `T659/RRBetHistoryItemDetail.ts` · `T665/RRPopupPlayerList.ts` · `T665/RRPlayerListItem.ts` |
| LBD · STA · PST · MENU | `T663/RRPopupLeaderboard.ts` · `T668/RRStatistic.ts` · `T668/RRPopupStatistic.ts` · `T669/RRMainMenu.ts` |
| CHAT · PMG · CSV | `T666/RRChatController.ts` · `T669/RRPopupManager.ts` · `_frompack/Localization_RR.csv` |
| TYPE · CFG · CFG103 · UTIL | `scripts/T661/RRType.ts` · `scripts/T661/RRConfig.ts` · `T661/RRConfig103.ts` · `scripts/T666/RRUtil.ts` (ngoài bundle; Go88 `T660`, `T665`) |
| CD · SCN | `scripts/T063/ChatDialog.ts` · `subgames/russianroulette/RussianRoulette/RussianRoulette.fire` |

## 0. Phép đo hai cổng (chạy lại được)

Thư mục lệch một đơn vị nên so **theo tên tệp**, sau khi chuẩn hoá `T###`. Ở `C:\Hitclubgo88\Client`:

```bash
D=assets/subgames/russianroulette/scripts; n=0; k=0
for p in $(cd hitclub/$D && find . -name "*.ts" | sort); do b=$(basename $p); g=$(find go88-m1/$D -name "$b" | head -1); n=$((n+1))
  cmp -s <(sed -E 's/T[0-9]{3}/T###/g' hitclub/$D/$p) <(sed -E 's/T[0-9]{3}/T###/g' $g) || { k=$((k+1)); echo "KHÁC $b"; }
done; echo "đã so $n tệp, $k khác"
```

Kết quả ngày 2026-12-27 [ĐO]:
- Bundle `russianroulette`: **48 tệp `.ts`, 0 khác**. Phép đo có thấy dữ liệu: bỏ bước thay `T###` thì **37 tệp khác** (chỉ khác
  đường import).
- Mã chung ngoài bundle: `RRConfig.ts`, `RRConfig111.ts`, `RRIRequestHandle.ts`, `RRIResponse.ts`, `RRType.ts` (H `T661` / G `T660`),
  `RRUtil.ts` (H `T666` / G `T665`), `RRPlayerJoinRoomManager.ts`, `RRPlayerSeat.ts` (H `T664` / G `T663`): **8 tệp, 0 khác**.

⇒ Dây Cò Quay Nga của hai client **giống hệt**; mọi dòng dẫn ở đây đúng cho cả hai.

Ngoài bundle [ĐO]:
- Hằng: `RUSSIAN_ROULETTE = 98` (`T642/MessageCardGameHandler.ts:123`, Hitclub `T643`), `GAMEID.RUSSIAN_ROULETTE = "vgmn_98"` (:196);
  `GameIDLobby.RUSSIAN_ROULETTE` dùng ở CTRL:65.
- Bundle: `"RussianRoulette": "russianroulette"` (`assets/scripts/_bundle/GameBundleConfig.ts:61`).
- Mã lệnh 8000–8022 dưới plugin `roulettePlugin`: không game nào khác của hai client dùng plugin này (REQ:3) ⇒ không va lệnh.

## 1. Luật và quyết định

**Ảnh luật trong client: chỉ có bảng trả in sẵn trên bàn** [ĐỌC, 2026-12-27]:
- `_atlas/RussianRouletteBetTable.plist` có `odd_1`…`odd_6`, `odd_green`, `odd_red`. Cắt ra đọc được: sáu ô viên đạn **`1:6`**,
  ô Xanh và ô Đỏ **`1:2`** [ĐO: cắt theo `frame` của plist, khung `rotated` xoay 90° thuận chiều kim đồng hồ].
- Nút luật ⇒ `PopupFAQRemote` khoá `"RussianRoulette"` (PMG:60): nội dung **tải từ xa**, server phát (mục 10).
- CSV:30 `toast4` = "1 phát đạn thật, 5 phát đạn rỗng" — khẳng định ổ 6 viên, đúng 1 viên thật.

**Luật ván** (rút từ END và MOD):

| Điều | Client | Server |
|---|---|---|
| Hai tay súng | Trái = **Xanh** `EntryID.GREEN = 10`, phải = **Đỏ** `EntryID.RED = 11` (TYPE:13-22; END:91, 103, 351-358) | Hai cửa màu |
| Tung đồng xu | `starterIndex` quyết ai bắn trước; hoạt cảnh `coin_green` / `coin_red` (END:340, 103) | Rút đều 50/50 |
| Ổ đạn | 6 buồng, bắn lần lượt buồng 1→6, đổi tay mỗi phát (END:314, 332: `curBulletIndex++` rồi `playShot` tay kia) | `bulletIndex` ∈ 1..6 |
| Ai bắn phát thứ k | `getCurrentStarterIndex(k)` = `starterIndex` nếu k lẻ, ngược lại tay kia (MOD:82-84; END:83) | Cùng công thức |
| Ai thua | Tay bắn trúng buồng thật chạy `..._BAN_DAN_NO`, tay kia chạy `..._IDLE_WIN` rồi `..._WIN` (END:251-284) | **Người thắng = tay KHÔNG bắn phát `bulletIndex`** |
| Cửa thắng | `entriesWinID = [rs.d[1], rs.d[2]]` (CTL:69, 114) ⇒ đúng hai cửa: màu sống sót và số viên | Mục 2 |
| Ổ bị bắn hụt | Mỗi phát hụt, ô viên đó chuyển "fail" và chip của nó bị thu (BIT:63-66; CHIP:152-170) | Chỉ hiển thị |

🔴 **Bất biến rút ra** [SUY, từ END:83, 91, 251]: `winner = starter` khi `bulletIndex` **chẵn**, `winner =` tay kia khi **lẻ**.
Ba số `d = [starter, winner, bullet]` vì thế chỉ có **12** tổ hợp hợp lệ (2 starter × 6 viên). Dữ liệu `htr` trong SIM:30-63 **không**
theo bất biến này (6/11 dòng sai) — SIM là máy chủ giả, số trong đó là số bịa, không phải đặc tả (phiếu đã cảnh báo). Ràng buộc
`CHECK` của bảng ván ghim bất biến.

| Điều | Client | Server |
|---|---|---|
| Cửa cược | 8 ô: `eid` 10 Xanh · 11 Đỏ · 1..6 viên 1..6 (SCN: 8 `RRBetItem`, `betId` 10, 11, 1, 2, 3, 4, 5, 6) | 8 cửa, một chỗ ở dây |
| Phỉnh | `500 · 1K · 5K · 10K · 50K · 100K · 500K · 1tr · 5tr · 10tr · 50tr · 100tr`, mặc định 5.000 (CFG103:18-19; SCN dùng `RRConfig103`) | Tối thiểu **500**, trần **100 tr** mỗi cửa mỗi người mỗi ván [ĐỊNH NGHĨA; câu 8] |
| Hũ | Ba cuộn 12 biểu tượng `jp_green_1..6`, `jp_red_1..6` (SCN: 3 `RRJackpotEntry`, `resultSprites` 12) | Mục 8.4 |
| Thống kê | Dải 11 ván cạnh bàn (SCN: `RRStatistic.listItemPoint` = 11); popup 100 ván (PST:134) | `htr` 100 ván |
| Chat | `ChatDialog`, 30 dòng, 12 mặt cười (CD:20-22) | Mục 6.9 |

## 2. Bảng trả

**Trả của một cược, gồm vốn**, đúng bảng client in trên bàn (mục 1):

| Cửa | Xác suất | Ảnh in trên bàn | Trả gộp |
|---|---|---|---|
| Xanh (10), Đỏ (11) | 1/2 | `1:2` | × 2 |
| Viên 1..6 | 1/6 | `1:6` | × 6 |

Hai hệ số này **đúng bằng tỉ lệ thật** ⇒ RTP gộp = 100 %.

🔴 **Phế 0** [lead chốt 2026-12-27, câu 1]: trả **đúng số in trên bàn**, gồm vốn — ảnh luật của client là bắt buộc
(`CLAUDE.md` §7). Tam Hoa 602 trả 2,94 được vì ở đó client **không in số nào**. Lợi thế nhà cái đến từ cần gạt của admin
(mục 8.3), không từ hệ số.

- Hệ số là **hằng một chỗ**: `Paytable.ColourPercent = 200`, `Paytable.ChamberPercent = 600` (phần trăm, gồm vốn) trong
  `Games.RussianRoulette/RoundRules.cs`. Chủ muốn giữ lại 2 % thì đổi đúng hai số đó (196 / 588) — không chỗ nào khác hiểu hệ số.
- Trả của một cược thắng = `⌊cược × phần trăm / 100⌋`. Phần chia dư (không có với 200 / 600, nhưng có nếu đổi số) ở lại
  `HouseCapital` — không đồng nào bốc hơi (`CLAUDE.md` §3.2 quy tắc 8).
- Phỉnh nhỏ nhất 500 ⇒ cược màu thắng trả 1.000; cược viên thắng trả 3.000.
- Trả lớn nhất một cược: 100 tr × 6 = 600 tr; một người đặt kín cả 8 cửa thì chỉ 2 cửa thắng ⇒ ≤ 100 tr × (2 + 6) = 800 tr
  ≤ 2^53 − 1 (`CLAUDE.md` quy tắc 13).
- "Hoà" trong lịch sử cược (CSV:38 `draw`, BHI:81-85) **không** phải kết quả của ván: client chỉ gắn nhãn khi `game_winlost` = 0.

🔴 **Đổi hệ số thì phải tăng `Paytable.Version`**, và mỗi ván giữ bảng nó đã trả ở
`game.russianroulette_round.rules_version`: đối soát và lịch sử cược tính lại từ ô kết quả rồi so với số đã trả (mục 8.2).

## 3. Socket và định tuyến

- Socket mini, JSON, như Bát Môn ([`HOP-DONG-BAT-MON.md`](HOP-DONG-BAT-MON.md) §3). Lên:
  `["6","MiniGame","roulettePlugin",{cmd,…}]` (REQ:3, 16-67). Xuống: `[5,{cmd,…}]`.
- Khung xuống đi qua `MiniGameNode.onReceiveMessageMiniGame` rồi CTRL:107-114 → RSP:8-42 lọc theo `cmd`.
- Định tuyến server: (zone `MiniGame`, plugin `roulettePlugin`) → mã chuẩn **611**, không theo `cmd` (`CLAUDE.md` §8).

## 4. Vòng đời ván và nhịp

`gS` (MOD:4-8): **1** chờ · **2** nhận cược · **3** trả thưởng.

🔴 **Pha trả thưởng dài bao nhiêu là do client quyết, không do server chọn tuỳ ý.** Khi người chơi đăng ký lại giữa pha trả
thưởng, END:154-210 `getCurrentAnim(rmT/1000, bulletIndex, isJackpot)` tính "đã trôi bao lâu" bằng
`TIME_ANIM_TOTAL_END_PHASE[bulletIndex − 1] − rmT/1000`. Nên pha trả thưởng **phải dài đúng** bảng của client (CFG:27-28):

| `bulletIndex` | 1 | 2 | 3 | 4 | 5 | 6 |
|---|---|---|---|---|---|---|
| Pha trả thưởng (ms) | 28 000 | 32 000 | 36 000 | 40 000 | 44 500 | 48 500 |
| Ván nổ hũ (ms) | 35 000 | 39 000 | 43 000 | 47 000 | 51 500 | 55 500 |

Dàn bài của client bên trong pha đó (CFG:21-28; END:164-209): quay ổ 4,5 s → tung xu 6,5 s → các phát súng
(`TIME_BULLET_WIN_LIST` [4, 8, 12, 16, 20,5, 26] cộng dồn) → (ván nổ: hũ 7 s) → trả thưởng 10 s → kéo màn 3 s.

Nhịp [ĐỊNH NGHĨA; câu 2]. Mốc T là lúc gửi `8005`:

| Mốc | Server | Client |
|---|---|---|
| T | Mở ván; gửi `8005 {sid, md5}` | Nhận cược, đồng hồ `tFB` = 20 s (UI:119; CDB:23-31) |
| T + 17 s | **Đóng** (một giao dịch, mục 7): ngừng nhận cược, chốt kết quả (cần gạt, nổ hũ) | Client tự khoá ở `tFB − tFD` = 17 s, toast "Ngừng nhận cược!" (CDB:66-69; UI:215-223) |
| T + 20 s | Nếu nổ: trả suất hũ người thật (giao dịch riêng). **Quyết toán** một giao dịch; sau `COMMIT` gửi `8006` cho từng người | 1,5 s toast rồi chạy hoạt cảnh (UI:132-143) |
| T + 20 s + `tFP` | Ván kế: `8005` | Màn kéo xong, dọn bàn (END:223-236) |

- `tFB` 20.000, `tFD` 3.000 [ĐỊNH NGHĨA]. Server đóng đúng lúc client tự khoá; cược tới sau đó bị từ chối (mục 6.10).
- Độ dài ván: 20 s + 28…48,5 s = **48–68,5 s** (ván nổ thêm 7 s). Trung bình ≈ 58 s. Dài, nhưng là hoạt cảnh của client.
- Khác biệt 1,5 s [SUY]: đường chạy thật chèn `TIME_TOAST_MESSAGE` 1,5 s giữa `8006` và lúc ổ bắt đầu quay (UI:139-142), còn
  `getCurrentAnim` không tính 1,5 s đó. Người đăng ký lại thấy hoạt cảnh **sớm hơn 1,5 s** so với người ở trong phòng. Chỉ là
  hiển thị; không bù ở server (bù thì pha trả thưởng lệch bảng trên và người ở trong phòng bị cắt đuôi).
- Quyết toán **trước** `8006` vì `8006` mang tiền thắng `p.wm`: chỉ báo thắng sau `COMMIT` (`CLAUDE.md` quy tắc 19).
- Ván huỷ-hoàn (sự cố): khung lỗi cho người có cược, rồi `8005` ván mới.

## 5. Lệnh lên (`["6","MiniGame","roulettePlugin",{…}]`)

| `cmd` | Thân | Gửi khi | Server |
|---|---|---|---|
| 8000 `SUBSCRIBE` | `{}` | Vào game (CTRL:98), đăng nhập lại socket mini (CTRL:159), trở lại tab (CTRL:140, 145) (REQ:15-20) | Đăng ký nghe; trả `8000` (mục 6.1) |
| 8001 `UNSUBSCRIBE` | `{}` | Rời game (CTRL:162; REQ:38-43) | Thôi gửi khung. Không trả lời |
| 8002 `ADD_BETTING` | `{b, aid: 1, eid}` | Bấm một ô ở pha nhận cược: `b` = phỉnh đang chọn, **cộng thêm** (BIT:68-73; REQ:21-29). **Không có `sid`** | Cược vào ván đang nhận cược. Nhận ⇒ `8002` (mục 6.2); từ chối ⇒ khung lỗi |
| 8010 `REBET` | `{b: [{eid, v}], sid, aid: 1, iRB: false}` | Nút "Đặt lại" (gửi cược ván trước) và nút "x2" (gửi lại đúng cược ván này) (CHS:116, 134; REQ:44-53) | `sid` khác ván đang mở ⇒ từ chối. Nhận hay từ chối **cả lệnh**; nhận ⇒ một khung `8002` |
| 8008 `CHAT` | `{mgs}` | Gửi chat (CHAT:187; REQ:30-36) | Luật chat socket mini như Bát Môn; gửi lại `8008` cho mọi người đang nghe, kể cả người gửi |
| 8011 `FETCH_JACKPOT_HISTORY` | `{}` | Nút lịch sử hũ (MENU:29; REQ:54-59) | Trả `8011` (mục 6.8) |
| 8016 `GET_LIST_PLAYERS` | `{pS, pI}` | Mở danh sách người chơi: lần đầu `pS` 10, `pI` 0 (MENU:35); sang trang `pS` 9 (PLS:16, 54, 64) (REQ:60-67) | Trả `8016` (mục 6.7) |

`aid`, `iRB`: đọc và bỏ qua. Mọi `8002`, `8010` đều có trả lời (nhận hoặc khung lỗi), không bao giờ im lặng.
`joinRoom` của client là hàm rỗng (REQ:37) — không có lệnh nào lên dây.

## 6. Khung xuống (`[5,{cmd,…}]`)

Quy ước chung [ĐỊNH NGHĨA, theo client]:
- `sid` là **số**, tăng đúng 1 mỗi ván (cột `counter`, như Keno 2415 và Bát Môn). UI:102-106 so `gameData.sessionId != t.sid`.
- `bs` luôn đủ **8 cửa** khi có: `setLastBet` dựng lại cược của mình từ cả mảng (CTL:183-199) ⇒ thiếu cửa nào là mất cược cửa đó.
- Tiền là số nguyên.

### 6.1 `8000` — ảnh chụp cho người vừa đăng ký (CTL:36-88; UI:81-107)

| Ô | Khi | Nghĩa, dòng đọc |
|---|---|---|
| `sid` | luôn | Ván hiện tại (UI:102-106) |
| `gS` | luôn | 2 hoặc 3 (CTL:40) |
| `rmT` | luôn | **ms còn lại của pha đang chạy**: gS 2 → tới lúc hết giờ cược; gS 3 → tới lúc pha trả thưởng kết thúc (CTL:41, 77; END:75) |
| `tFB`, `tFD` | luôn | 20000, 3000 (CTL:42-43) |
| `tTU` | luôn | Số người đang nghe, gồm mình và khách ảo (CTL:52; UI:97, 224-226) |
| `bs` | luôn | `[{eid, bc, b, v}]` đủ 8 cửa: `b` của mình, `v` tổng cả bàn (CTL:49, 55; BIT:41-47) |
| `p` | luôn | `{uid, dn, a, m, b, wm, jpV}`; chỉ `wm` và `jpV` được đọc, và chỉ ở gS 3 (CTL:56-63). Các ô kia gửi theo đúng hình SIM:65-80 |
| `htr` | luôn, **không bao giờ thiếu** | ≤ 100 ván đã trả, **cũ trước**: `[{sid, d}]`. gS 3 thì phần tử **cuối là ván đang trả thưởng** (CTL:79 cắt bỏ phần tử cuối). Rỗng thì gửi `[]`, không bỏ ô (mục 12, RR1) |
| `rs` | gS 3 | `{d: [starter, winner, bullet], t}` (CTL:66-71); `t` là chuỗi gốc của cam kết (mục 6.6) |
| `ljprs` | gS 3 | Ba số 1..12 của ba cuộn hũ (CTL:75; JP:63-65) — **tên ô khác `8006`** |
| `iJp` | luôn | `true` ở ván nổ hũ (CTL:54) |
| `tFP` | gS 3 | Độ dài pha trả thưởng, ms (CTL:76; bảng mục 4) |
| `tfjpA` | gS 3 | 7000 ở ván nổ, 0 còn lại (CTL:78) |
| `tJpV` | luôn | Số hũ (CTL:50; JP:50-57) |
| `cH` | luôn | Chat gần nhất, mảng khung `8008` (CTL:48; CHAT:201-207) |
| `md5` | luôn | Cam kết SHA-256 của ván đang mở (CTL:51; MD5:50-65) |

Ô `tPs` có trong SIM:127 nhưng **không khung nào của RR dùng nó** và cảnh không có `RRPlayerJoinRoomManager`
[ĐO: SCN không chứa uuid nén `4f347JC9i1MnaOgI6shRszU` / `cbb3bpgkI5P4onIGc+AS7MX`; `RRChipCoodinator.hasOthersPlayerOnTable` =
`false` trong SCN] ⇒ **không gửi `tPs`, không gửi `8020`** (mục 6.11).

### 6.2 Tiền của chính mình: `8002` (chỉ gửi đúng người)

`{cmd: 8002, bs: [{eid, b, v}]}` đủ 8 cửa: `b` = tổng mình đã cược ở cửa đó trong ván, `v` = tổng cả bàn.
- CTL:147-151 gọi `setLastBet(bs)`: cược của mình được **dựng lại** từ cả mảng, nên thiếu cửa là mất cược.
- `8010` cũng trả bằng **một khung `8002`**: client không có nhánh nào cho `8010` (RSP:8-42) [câu 3].

### 6.3 Nhịp cược của bàn: `8007` (gửi mọi người đang nghe)

`{cmd: 8007, sid, tTU, tJpV, bs: [{eid, v, bc}]}` mỗi 1 s trong pha nhận cược, khi bàn có cược mới hoặc số người đổi
[ĐỊNH NGHĨA] (CTL:139-146; BIT:36-39 → `onAddOtherBetHandle`). `tTU` và `v` gồm khách ảo (mục 8.5).

### 6.4 Mở ván: `8005` (gửi mọi người đang nghe)

`{cmd: 8005, sid, md5}` (CTL:89-103). `md5` là cam kết SHA-256 của ván mới.

### 6.5 Không dùng: `8022`

`WAITING_FOR_START` (RSP:40-41 → UI:175-177 → `EVENT_WAITING_TO_START_GAME` → BIT dọn ô). Ta luôn có ván mở ⇒ **không gửi** [câu 4].

### 6.6 Kết quả: `8006` (gửi từng người, sau `COMMIT` của quyết toán)

| Ô | Nghĩa | Dòng đọc |
|---|---|---|
| `sid` | Mã ván | — |
| `rs` | `{d: [starter, winner, bullet], t}` | CTL:110-115; `t` ở CTL:111 |
| `jpr` | Ba số 1..12 của ba cuộn hũ — **tên ô khác `8000`** | CTL:119; JP:63-65 |
| `iJp` | `true` ở ván nổ hũ | CTL:121; JP:66-74 |
| `tJpV` | Số hũ **sau** ván | CTL:120 |
| `p` | `{wm, jpV}` của mình: `wm` tiền về ví **gồm vốn và gồm suất hũ** (mục 8.4), `jpV` riêng suất hũ; không cược thì `{wm: 0, jpV: 0}` | CTL:122-130; EP:108, 375; UI → `RRPlayerView.showWin`, `RRJackpot.show` |

`t` (chuỗi gốc của cam kết) có dạng client tô màu được (UTIL:32-43) — nguyên văn ở mục 7:
`#<sid>:___[<RED|GREEN> - Viên đạn <bullet>]___[<key>]`, ví dụ `#1201:___[RED - Viên đạn 3]___[aZ09…]` — nhóm trong ngoặc đầu
phải chứa `red` (không phân biệt hoa thường) thì client tô đỏ, không thì tô xanh. `md5` = **SHA-256** hex của đúng chuỗi này
(nhãn nút là "SHA256", CSV:48; MD5:21, 56).

### 6.7 Danh sách người chơi `8016` (chỉ gửi người hỏi)

`{cmd: 8016, tC, ps: [{uid, dn, m, a}]}`: `tC` tổng người đang nghe (gồm mình và khách ảo), `ps` trang `pI` cỡ `pS`, xếp theo `m`
giảm dần (PLS:35-43, 68-74; PLI:113-121). `a` = tên khung trong atlas avatar của popup; khung không có ⇒ ô ảnh trống.
`m` của khách ảo là số bịa (mục 8.5).

### 6.8 Lịch sử hũ `8011` (chỉ gửi người hỏi)

`{cmd: 8011, jpl: [{T, tJpV, rs: [starter, winner, bullet], us: [{u, b, jpV}], sid}]}`, mới trước, tối đa 50 lần nổ [ĐỊNH NGHĨA]:
- `T` mili giây epoch (JPH:29-30, 40-47); `tJpV` tiền hũ đã nổ; `rs` **mảng trần** (không bọc `{d}`), JPH:33 đọc `rs[1]`, `rs[2]`
  để vẽ ba biểu tượng **giống nhau** = `jp_<màu thắng>_<viên>`; `us` mọi người được chia: `u` tên hiển thị, `b` cược, `jpV` suất
  (JPR:20-27).
- SIM:176-180 có thêm `tW`, `tB` nhưng không dòng nào đọc; gửi `sid` để soi log.
- `jpl` rỗng vẫn hiện popup trống, không treo (JPH là `PopupBase`, UI:160-163 gọi `hideLoading` trước) ⇒ không cần vá.

### 6.9 Chat `8008` (gửi mọi người đang nghe)

`{cmd: 8008, uid, fu, mgs, tst}` (CD:266-282):
- `uid` **chuỗi**, so bằng `==` với `GamePlayManager.userID` (CD:516-518) ⇒ dòng của mình đổi màu tên. **Thiếu `uid` = tin hệ thống**.
- `fu` tên hiển thị; `mgs` nội dung; `tst` mili giây.
- Mặt cười: `mgs` = `"<số 1..12>" + EMOJI_CODE` (CD:201-209, 296).
- Client không tự hiện dòng của mình: chỉ vẽ khung tới (CHAT:208-211) ⇒ phải gửi lại cho chính người gửi.

### 6.10 Khung lỗi `[5,{cmd: 1, mgs}]`

Như Bát Môn §6.10 (**không** gửi `c`). Chữ [ĐỊNH NGHĨA, cùng bộ chữ]: "Đã hết thời gian đặt cược." · "Số dư không đủ." ·
"Mức cược tối thiểu là 500." · "Mức cược tối đa mỗi cửa là 100.000.000." · "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." ·
"Thao tác quá nhanh, vui lòng thử lại." · "Hệ thống đang bận, vui lòng thử lại." · "Cược không hợp lệ" · "Bạn đang chat quá nhanh" ·
"Phiên #`sid` đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."

Client có sẵn chữ cho vài tình huống và tự hiện, không cần server: thiếu tiền (CSV:44, BIT:72), cược ngoài pha (CSV:45, BIT:70).

### 6.11 Không dùng

- `8020` `TOP_PLAYERS`: UI:170-174 đẩy **cả khung** vào `EVENT_PLAYER_JOIN_OUT_ROOM`, còn tay nhận chờ một **mảng**
  (`GbTablePlayerJoinRoomManager.onUpdatePlayersInTableHandle`:53-57 gọi `t.filter`) ⇒ gửi là `TypeError`. Cảnh lại không có tay
  nhận nào. **Không bao giờ gửi** (mục 12, RR2).
- `8021` `KICK_USER`: client về sảnh kèm popup "Bạn được mời ra khỏi phòng vì không làm gì quá lâu" (CSV:49; RSP:34-36).
  **Không bao giờ gửi**, như 601 và 3012 [câu 4].

## 7. Không lộ kết quả

- Kết quả rút **lúc mở ván**, nằm trong DB suốt pha cược; kết quả **hiện** ghi vào ván ở giao dịch đóng bằng cập nhật có
  điều kiện (mở → đóng, `CLAUDE.md` quy tắc 18).
- Không khung nào trước `8006` mang `rs` của ván đang chạy: `8000` ở gS 2 (kể cả sau khi đóng) không có `rs`, `ljprs`, `tfjpA`;
  `8007` không bao giờ có.
- `md5` công bố **lúc mở ván** (`8005`), chuỗi gốc `rs.t` chỉ ra ở `8006` / `8000` gS 3. Client hiện `md5` ngay từ pha cược
  (MD5:50-65, UI:118) ⇒ **kết quả rút và cam kết lúc mở ván**, như Tam Hoa 602 (`HOP-DONG-TAM-HOA.md` §7), không như Bát Môn.
- 🔴 **Client TỰ TÁCH `rs.t`** [ĐỌC: `scripts/T666/RRUtil.ts:32-44` `parseMD5Result`] — khác Tam Hoa, định dạng **không tự do**:
  `/^#(\d+):___\[([^\]]+)\](?:___\[([^\]]+)\])?/`. Khớp thì nhóm 2 được tô màu và **cả đoạn khớp bị thay**, phần đuôi giữ
  nguyên; nhóm 3 (nếu có) nằm trong đoạn khớp nên **không hiện**. Màu: `#ff0000` nếu nhóm 2 (hạ chữ) chứa `"red"`, còn lại
  **luôn** `#00ff00` — nhánh `green` là biểu thức dấu phẩy, không phải điều kiện. Không khớp ⇒ chỉ cắt 20 ký tự + `"..."`.
- ⇒ Chuỗi kết quả `t` = **`#<sid>:___[<RED|GREEN> - Viên đạn <bullet>]___[<key>]`**, ví dụ
  `#1201:___[RED - Viên đạn 3]___[aZ09…]`. Màu phải là chữ **tiếng Anh** `RED` / `GREEN` (hàm chỉ biết hai chuỗi ASCII đó);
  `bullet` 1..6; `starter` suy ra từ bất biến (mục 1) nên không cần trong chuỗi. Người chơi thấy ô kết quả tô màu, `key` ẩn
  nhưng nút chép lấy **cả chuỗi** (`contentValue`, RRMD5:69-76) để tự băm lại.
- `key` 32 ký tự `0-9A-Za-z` rút bằng RNG mật mã lúc mở. `md5` = **SHA-256**(`t`), 64 hex chữ thường (CSV:7 "Copy chuỗi SHA256
  thành công!"; client không tự băm, chỉ hiện 20 ký tự đầu và chép). DB giữ `CHECK`: cam kết luôn khớp chính nó, như Tam Hoa.
- **Hai ô khác nhau trên cùng một khung hiện chữ**: `md5` (tiêu đề `SHA256`, suốt pha cược) và `rs.t` (tiêu đề `MD5 Result`, từ
  phát đạn cuối) — RRMD5:50-62 `n = i ? t.md5 : t.md5Result`, UI:84 và UI:118 truyền `i = true`, END:131/150/260 phát
  `LAST_BULLET_FIRE` nên `i` về mặc định `false`. Lịch sử cược cũng hiện cả hai (BHD:86-89).
- 🔴 **Cần gạt của admin áp cho ván ĐANG chạy, lúc đóng cược** [lead chốt 2026-12-27, câu 5], đúng như Tam Hoa 602 §8.3.
  Ván bị lái thì `rs.t` mang kết quả **hiện** nên băm ra không khớp `md5` đã công bố — chủ đã nhận cách này (14/12, tiền lệ
  Tài Xỉu MD5 2100). Phương án không chọn: admin chỉ đặt kết quả cho ván **chưa mở** (như Lô Đề 2303).
- 🔴 **Ván bị lái được ĐÁNH DẤU trong DB**, không suy ra: cột `result_source` của ván, do giao dịch đóng ghi cùng kết quả hiện —
  1 rút (đã cam kết) · 2 admin đặt · 3 auto thua · 4 nổ hũ. Cần gạt nào quyết kết quả thì ván mang dấu đó, kể cả khi nó chọn
  trùng kết quả rút. `CHECK`: nguồn 1 ⇒ kết quả hiện = kết quả rút; nguồn 4 ⇔ ván nổ hũ (trigger khẳng định, như Bát Môn).
- **Đối soát "cam kết khớp"**: mọi ván đã quyết toán trong cửa sổ có `result_source = 1` phải có `md5` = SHA-256 của
  `#<counter>{<kết quả HIỆN>}<key>`. Chỉ bỏ qua dấu 2, 3, 4. Bài kiểm: một ván lái mà không có dấu (dựng bằng cách gỡ `CHECK`
  trong DB của bài) ⇒ đối soát **đỏ**; đột biến bỏ qua mọi ván, hay so với kết quả rút thay vì kết quả hiện ⇒ bài đó đỏ.
- Mọi đường đọc (lịch sử cược, xếp hạng, soi cầu `htr`, lịch sử hũ, người kể, REST) chỉ lấy kết quả / `key` của ván **đã quyết
  toán**; ván sống chỉ lấy `md5`. Cổng cược không đọc kết quả rút; log không ghi `key`.
- Bài kiểm: ghi mọi khung xuống của một ván; khẳng định không khung nào trước `8006` chứa `rs`, `ljprs` hay `jpr` của ván đó.
  Đột biến đưa `rs` vào `8000` gS 2 phải đỏ.

## 8. Tiền và hũ

### 8.1 Bảng trả

Như mục 2: × 2 và × 6 **gồm vốn**, **phế 0**. Hệ số là hằng một chỗ (200 / 600 phần trăm), đổi một số là đổi lợi thế.

### 8.2 Đường tiền (họ mới `RussianRoulette`, `CLAUDE.md` §3)

- Khuôn bảng của Bát Môn 601 (V750) + Tam Hoa 602 (V790): `game.russianroulette_round` (có `counter` = `sid`, `rules_version`,
  kết quả **rút**, kết quả **hiện**, `result_source`, `key`, `md5`, ba cuộn hũ), `game.russianroulette_bet` (`request_id`
  UNIQUE), ký quỹ riêng của họ (**AK 83 `RussianRouletteRoundEscrow`**), tham chiếu riêng (**RK 51 `RussianRouletteRound`**) —
  số do phiếu cấp, lead xác nhận 2026-12-27 (main hiện cao nhất AK 78, RK 42).
- Cược: trừ ví, vào ký quỹ ván, một giao dịch, khoá `request_id`.
- Quyết toán cả ván: **một** giao dịch nhiều bút toán, tổng 0; nhà cái trả phần thắng từ `HouseCapital`, phần ký quỹ không trả về
  ví thì sang `HouseCapital`. Mọi số nguyên.
- Kết quả lưu ở ván kèm `CHECK`: `starter`, `winner` ∈ {10, 11}, `bullet` ∈ 1..6, và **bất biến** `winner = starter` ⟺ `bullet`
  chẵn (mục 1) — cho **cả hai** bộ kết quả (rút và hiện); ba cuộn hũ ∈ 1..12, ván nổ hũ thì ba cuộn bằng nhau và bằng
  `(winner = 10 ? 0 : 6) + bullet`, ván thường thì **không** ba cuộn bằng nhau; cam kết và `result_source` theo mục 7.
- Đối soát tính lại tiền từ kết quả **hiện** đã lưu, hệ số viết ngay trong câu SQL, so với `returned` đã lưu. Mang theo bài học
  soát của Bát Môn: `RoundPaid` hai chiều, chốt chia hũ đủ mọi ví trên cửa nổ, cửa sổ `HouseFundWindowOpens` có `game_id`.

### 8.3 Cần gạt của admin (`THIET-KE-ADMIN-CAN-THIEP.md` §3; `THIET-KE-HU.md` §7)

Kết quả rút và cam kết **lúc mở ván** (mục 7); cần gạt áp cho ván **đang chạy**, trong giao dịch **đóng cược**, theo thứ tự
[lead chốt 2026-12-27, câu 5 — đúng thứ tự của Tam Hoa 602 §8.3]:
1. **đặt kết quả** (chỉnh cầu) nếu có lệnh: admin chọn `starter` (Xanh hay Đỏ bắn trước) và `bullet` 1..6; `winner` suy ra theo
   bất biến (mục 1). `result_source = 2`.
2. không thì **nổ hũ** nếu có lệnh và hũ bật (mục 8.4): `bullet` = số viên admin chọn, `starter` giữ **số đã rút lúc mở**,
   `winner` suy ra; ba cuộn hũ = biểu tượng kết quả. `result_source = 4`.
3. không thì **auto thua** (mức % của gid 611, `AutoLose.tsx`): chọn trong 12 kết quả hợp lệ cái giữ cho nhà cái nhiều nhất
   (phế 0 ⇒ chỉ so tiền phải trả). `result_source = 3`.
4. không thì kết quả **rút lúc mở** (đã cam kết). `result_source = 1`.

Ba cuộn hũ của ván thường rút **lúc đóng**: đều 1..12, rút lại khi ba số bằng nhau (mục 8.4). Admin không đặt ba cuộn trực tiếp.
Hàm ask của admin giữ ván `FOR SHARE` (bài học điểm 4 của Bát Môn).

Trang admin (bước 7): trang **Cò Quay Nga** chép từ `BatMon.tsx` + `batmon.css` — chính trang đó dựng theo khuôn `SunRong.tsx` +
`sunrong.css`. Đặt kết quả, nổ hũ, xem ván, thống kê. Auto thua **chỉ** ở trang Auto thua: gid 611 thêm vào `AutoLose.tsx`,
trang Cò Quay Nga không có ô auto thua.

### 8.4 Hũ ([`../../THIET-KE-HU.md`](../../THIET-KE-HU.md), Mô hình A bản 2)

- Ba cuộn × 12 biểu tượng (`jp_green_1..6`, `jp_red_1..6`; `jpr` 1-based: 1..6 xanh viên 1..6, 7..12 đỏ viên 1..6).
- **Mẫu nổ = ba cuộn cùng hiện biểu tượng của kết quả** `(màu thắng, viên)` — rút ra từ JPH:32-34: dòng lịch sử hũ vẽ **cả ba** ô
  bằng `jp_<màu rs[1]>_<rs[2]>`. Ván không nổ: ba cuộn rút đều 1..12, rút lại nếu lỡ ra đúng mẫu nổ.
- 🔴 **Không bao giờ tự nổ** (`THIET-KE-HU.md` §2 — chủ dự án 2026-12-26, không game nào ngoại lệ; lead nhắc lại 2026-12-27,
  câu 6): **chỉ nổ khi admin đặt lệnh**, không tỉ lệ ngẫu nhiên, không nổ theo điều kiện game. Ván thường rút ba cuộn đều 1..12
  **lúc đóng** và rút lại khi ba số bằng nhau ⇒ ván thường **không bao giờ** ra ba hình giống nhau.
- Hũ ảo, ngoài sổ cái. Dòng `game.jackpot_pool` gid 611: mầm **50.000.000**, góp **100 phần vạn** tổng cược, không trần
  (như 601, 602) [lead chốt]. Công tắc `Jackpot:Games:611:Enabled` **ĐÃ BẬT** ở cả hai cổng từ 27/12/2026 (lead đặt trong `compose.portal.yml` lúc gộp, cùng 602 và 610). 🔴 Bài kiểm hũ chạy
  với công tắc **BẬT** (tắt thì hũ không góp, không nổ: bài xanh mà không chứng minh gì).
- **Cửa nổ và chia suất** [lead chốt, câu 7]: admin chọn **số viên 1..6** làm cửa nổ; `starter` giữ số đã rút nên **màu theo tay
  bắn trước**, `winner` suy ra. Chia cho ví **thật** đã cược đúng cửa viên đó (`eid = bullet`), theo tỉ lệ tiền cược cửa đó trên
  tổng cửa đó cả bàn (gồm khách ảo) — `JackpotShares.Split`. Không ai cược cửa đó ⇒ lệnh **huỷ** (`THIET-KE-HU.md` §4), ván quay
  về kết quả rút, `result_source = 1`.
- Tiền: suất người thật trả bằng một giao dịch `JackpotPop` (RK 24) từ `HouseCapital`, **trước** giao dịch quyết toán ván.
  `p.wm` của `8006` gồm cả suất hũ (mục 6.6).
- Người cược cửa nổ thắng cả tiền ván (× 6) lẫn suất hũ; `p.wm` của `8006` gộp cả hai (mục 6.6).
- Số hũ trên dây (`tJpV` ở `8000` và `8006`) **luôn gửi**, kể cả khi hũ tắt — client đọc không kiểm (CTL:47, 139). Giá trị là số
  hũ "đang hiện": giữa lúc trả suất hũ và `8006` vẫn là số **trước** khi nổ (bài học điểm 3 của Bát Môn, `ReadShownPoolAsync`).
- Dây: `iJp`, `jpr`, `tJpV`, `tfjpA` ở `8006`; `ljprs`, `iJp`, `tJpV` ở `8000`; `8011` lịch sử hũ; dòng bảng hũ sảnh (mục 11).

### 8.5 Người chơi ảo và chat ảo

Cò Quay Nga **không có ghế** (mục 6.11) ⇒ khách ảo chỉ xuất hiện ở bốn chỗ: `tTU`, `bs[].v`, `8016` và chat.

- **Ai**: tên đám đông (`identity.player` loại 3) mà `CrowdNames` chia cho game 611; gid 611 thêm vào `CrowdDay.SeedPeak`.
  Phần kho tên: 0 ghế + 120 khách ở 10 phút ⇒ `(0 + 120 × 20 / 10) / 24 750` = **0,0097** (00-CHUNG của đợt 4; đang dùng 0,349).
- **Đặt**: ~80 % khách đặt mỗi ván, 1–3 cửa, bằng đúng phỉnh của bàn (CFG103:18), rải trong 90 % đầu pha cược. Kế hoạch gieo từ
  mã ván và id khách ⇒ mọi host ra cùng một bàn và **không nhìn** kết quả hay cược của ai.
- **Chat**: câu tự ghép kiểu gõ thật (`Games/Bots/ChatHand.cs`), không dùng câu nhanh có sẵn của client; nói theo cầu (màu, viên),
  hũ, thắng thua của chính khách; không lặp trong 60 câu gần nhất; không nói gì về kết quả trước khi súng nổ.
- **Hũ**: tiền khách ảo góp hũ như tiền thật; suất của khách ảo chỉ hiện ở `8011`, không trả đồng nào.
- **Chỉnh**: dòng 611 ở trang admin "Bot & bàn ảo"; công tắc cứng `RussianRoulette:Bots:Enabled`.

## 9. Số dư

Như Bát Môn §9: `[5,{cmd:317, As:{…}}]` trên socket card mỗi khi số dư đổi.
- Pha cược: `isCanGetREFRESH_MONEY` bật ở `8005` (UI:112) ⇒ nhãn chạy ngay sau mỗi cược.
- `8006` **tắt** cờ (UI:135) và chỉ bật lại ở `8005` kế; nhãn số dư vẽ lại trong hoạt cảnh thắng (`RRPlayerView.showWin`:37-39).
  Lúc client tự khoá cược (T + 17 s) cờ **vẫn bật** (UI:215-223 không đụng cờ) ⇒ trong 3 s đó một `317` bất kỳ sẽ mang số dư đã
  gồm tiền thắng? **Không**: quyết toán ở T + 20 s, sau khi `8006` đã tắt cờ — nhưng `317` của quyết toán đi đường outbox và có
  thể tới **trước** `8006`. Khi đó cờ còn bật ⇒ nhãn chạy sớm vài trăm ms. [ĐỊNH NGHĨA] Nhận như vậy, không hoãn `317`; e2e ghi
  lại thứ tự đo được.

## 10. REST và cấu hình

| Thứ | Client | Ta |
|---|---|---|
| Lịch sử cược | `showData(GAMEID.RUSSIAN_ROULETTE)` = `vgmn_98` (PMG:67; BHI kế thừa `SlotLSCView`) | Tuyến C7a thêm nhánh `vgmn_98`, bảng dưới |
| Xếp hạng | `GET {urlRanking}top/vgmn_98/daily/win` (LBD:23-35) ⇒ `data[].{fullname, total}` | Tuyến C7c thêm nhánh `vgmn_98` |
| Luật | `PopupFAQRemote` khoá `"RussianRoulette"` (PMG:60) | Một trang ảnh 1120×510 (luật + bảng trả + hũ), như 601 [câu 9]: `tools/faq-images/russianroulette.json` ⇒ `russianroulette-rules-landscape`, phục vụ ở `/faq/<ảnh>-<sha8>.png` |
| Thống kê | Dựng từ `htr` của `8000` (STA, PST) | Không REST |

**Dòng lịch sử cược** [ĐỊNH NGHĨA, theo C7a]: một dòng mỗi **ván** của người đó, mới trước.

| Ô | Ta gửi | Client hiện |
|---|---|---|
| `id` | `sid` | "#`sid`" (BHI:93) |
| `created_time` | `"yyyy-MM-dd HH:mm:ss"` giờ `Asia/Ho_Chi_Minh` | BHI:53-61 cắt bằng dấu cách rồi đảo ngày |
| `game_stake` | tổng cược của ván | BHI:94 |
| `game_winlost` | ròng của ván: trả − cược (**không** gồm suất hũ) | BHI:95-99 |
| `game_ticket_status` | `Win` / `Lose` / `Draw` theo dấu của `game_winlost`; huỷ-hoàn: `REFUND` | BHI:71-90 |
| `game_your_bet` | **chuỗi** JSON `{"sid", "md5", "rs": {"d": […], "t"}, "bs": [{"eid","b","wm"}], "jpV", "tB"}`. Huỷ-hoàn: `{"sid", "pBS": [{"eid","v"}]}`, không `rs` | BHI:92, 100-108; chi tiết BHD:86-138 |

- 🔴 `created_time` là **bắt buộc**, và chỉ game này cần: BHI:53 cắt nó **TRƯỚC** khối `try` của chính nó, nên dòng thiếu ô này làm cả ô hàng ném
  `TypeError` và **không vẽ gì** (bắt được bằng lượt chạy trên màn hình thật 27/12; `BetHistorySource.CreatedTime`, bỏ qua khi null nên không game nào khác đổi).
- BHD:93 tính lời mỗi cửa bằng `wm − b` ⇒ `bs[].wm` là **tiền về ví của cửa đó, gồm vốn** (0 khi thua).
- 🔴 Khác `8006`: `wm` ở đây là của **từng cửa** nên **không** gồm suất hũ (cộng vào thì `wm − b` của cửa đó sai); suất hũ ở `jpV` của ván.
- `jpV` = suất hũ của ván (BHD:137), `tB` = tổng cược (BHD:138).
- 🔴 BHD:85 gọi `console.error(e)` mỗi lần mở chi tiết — lỗi sẵn của client, không vá (mục 12, RR3).

## 11. Ô sảnh và bảng hũ sảnh

- **Ô sảnh**: `vgmn_98` đã có ở **cả hai** cổng từ gói client X (26/12) [ĐO: `go88.capturedLobby.json:2293`,
  `hitclub.capturedLobby.json`] ⇒ làn này không đụng sảnh.
- **Nhãn hũ trên ô sảnh**: `jackpotConfig.json` đã có `"vgmn_98": 98` ở `gameIdMapping` nhưng **chưa có** dòng ở `jackpots`;
  client gộp **nông** nên phải thêm `"vgmn_98": {"jackpotKeys": [], "indexKey": "0"}`.
- **Bảng hũ sảnh** (khung `10000`): cả hai cổng đã có dòng `{"gameIdJackpot": "98", "mucCuoc": ""}` trong `mucCuocJackpots`
  [ĐO] ⇒ hũ bật thì thêm `{gid: 98, b: 0, aid: 1, J}` vào `10000` ở **cả hai** cổng.

## 12. Lỗi sẵn của client

| # | Lỗi | Dòng | Xử lý |
|---|---|---|---|
| RR1 | Thiếu `htr` ⇒ `t.htr.slice` TypeError khi vào game (gS 3 còn `slice(0,-1)`) | CTL:79, 83; UI:98 | Server: luôn gửi `htr`, rỗng thì `[]`. Không vá |
| RR2 | `8020` đẩy cả khung vào tay nhận chờ mảng ⇒ TypeError | UI:170-174 | Không gửi `8020`. Không vá |
| RR3 | `console.error` mỗi lần mở chi tiết lịch sử cược | BHD:85 | Không ảnh hưởng dây. Không vá |
| RR4 | "Đặt lại" / "x2" gửi `8010` kèm `sid` của ván **đang hiện**, kể cả sau khi đã khoá cược | CHS:116, 134 | Server từ chối "Đã hết thời gian đặt cược.". Không vá |
| RR5 | `RRPopupStatistic` cộng 5 ô rồi lấy phần bù cho ô thứ 6 ⇒ % viên 6 có thể lệch | PST:165-177 | Chỉ hiển thị. Không vá |

## 13. Không có bản Sunwin

Họ mới: Sunwin không có Cò Quay Nga. Không chép mã họ nào; dựng theo khuôn Bát Môn 601 (host, dây, người kể, kho ván, hũ) và
Tam Hoa 602 (cam kết SHA-256 rút lúc mở ván).

## 14. Hitclub khác gì

Dây: **không khác** (mục 0). Chỉ khác số thư mục `T###` (Hitclub = Go88 + 1) và `MessageCardGameHandler` ở `T643` thay vì `T642`.
Ô sảnh và dòng bảng hũ sảnh: **cả hai cổng đều có** (mục 11) — khác Bát Môn.

## 15. Việc phải làm

Mã chuẩn 611; migration **V930–V939**; mốc EF **[20261228130000, 20261228140000)**; PG `game-coquaynga-pg` cổng 55534.

1. **Luật thuần** `Games.RussianRoulette`: cửa, kết quả (bất biến mục 1), bảng trả (phế 0, hệ số 200 / 600 một chỗ), chọn kết quả
   cho auto thua, mẫu hũ, cam kết SHA-256. Bài vét cạn 12 kết quả × 8 cửa ghim RTP đúng phân số.
2. **Migration** V930 (bảng họ có `result_source` + hai bộ kết quả, AK 83, RK 51, công tắc 611 ĐÓNG, lease,
   `game.jackpot_pool` 611, `CHECK`, trigger chỉ khẳng định) và hàm ask nổ hũ của 611.
3. **Kho ván**: mở (rút kết quả + cam kết), cược, đóng, quyết toán, huỷ-hoàn; lease theo epoch; trên PostgreSQL thật.
4. **Host + dây đời B**: lịch mục 4, lệnh mục 5, khung mục 6, bài không lộ (mục 7); plugin `roulettePlugin` → 611; dòng `10000`.
5. **REST**: nhánh `vgmn_98` ở C7a, C7c; `jackpotConfig.json`.
6. **Người chơi ảo + chat ảo** (mục 8.5).
7. **Admin**: trang Cò Quay Nga (mẫu `BatMon.tsx` → `SunRong.tsx`): đặt kết quả **ván đang chạy**, nổ hũ (chọn viên 1..6), xem
   ván, thống kê. gid 611 **vào** `AutoLose.tsx` (trang riêng, mục 8.3).
8. **Đối soát** vào `ReconciliationCatalog` (tiền ván + "cam kết khớp", mục 7); e2e `genb-local`; tài liệu (dòng 611 ở
   `../README.md` §5, `THUAT-NGU.md`, `NHAT-KY.md`).

**Chia gói** [lead chốt 2026-12-27]: **gói 1 = bước 1 + 2 + 3 + 4 + 5 + đối soát** — chơi được trên client thật rồi mới gửi gộp.
Gói 2 = bước 6 (người chơi ảo + chat ảo). Gói 3 = bước 7 (admin). Gói 4 = e2e + tài liệu.

**Gói 1 — đã làm** [2026-12-27]: bước 1–5 + đối soát đã vào main (lead gộp `5404dd764`), hũ 611 **bật** ở cả hai cổng. Một lượt đi thật trên
client thật ở **cả hai cổng**: `e2e/genb-russianroulette-wire.mjs`, pha `russianroulette-wire` của `e2e/genb-local.mjs` — 20/20 PASS mỗi cổng,
đối soát của worker sạch. Và một lượt **trên màn hình thật** (pha `russianroulette-flow`, `e2e/genb-russianroulette-flow.mjs`): từ ô sảnh vào cảnh,
chạm một cửa màu và một cửa buồng bằng chính phép dò điểm của bàn, xem hết màn bắn, đối số dư trên màn với sổ, ra sảnh rồi vào lại, mở lịch
sử cược trong game — **9/9 bước PASS mỗi cổng**, không lỗi chưa bắt, không yêu cầu ra ngoài gốc, không HTTP 5xx.

**Gói 2 — đã làm** [2026-12-27]: bước 6, bàn ảo + chat ảo (mục 8.5). Công tắc cứng `RussianRoulette__Bots__Enabled` (bật ở
`deploy/compose.portal.yml`, một dòng khẳng định ở `DeployConsistencyTests`); **V931** thêm dòng 611 vào bộ chỉnh bot
(120 khách 10 phút, 80 % đặt mỗi ván, chat 600 câu/giờ), mọi dòng khác chép nguyên; `CrowdDay.SeedPeak` có 611.
Mã: `Games/RussianRoulette/RussianRouletteGuests.cs` (công tắc, đám đông, danh sách đọc lại mỗi 5 phút),
`…VirtualTable.cs` (kế hoạch ván gieo từ mã ván + id khách ⇒ mọi host ra cùng một bàn; ví tiền giả của khách;
`ShownToTheClose` đưa tiền khách vào hũ, **null** khi host chưa đọc xong đám đông ⇒ ván bỏ qua hũ),
`…VirtualTableFigures.cs` (CHỖ DUY NHẤT đám đông vào số của bàn: `bs[].v`, `bs[].bc`, `tTU`, danh sách `8016`),
`…ChatComposer.cs` + `…GuestChatter.cs`. 🔴 Chat **không nói kết quả trước khi khẩu súng nổ**: mốc là
`12,5 s + TIME_BULLET_WIN_LIST[viên − 1]` kể từ `8006` (+7 s nếu nổ hũ), đúng dàn bài của client ở mục 4.
Kiểm: `RussianRouletteVirtualTableTests` 12/12, `RussianRouletteBotSettingsMigrationTests` trên PostgreSQL thật,
`DeployConsistencyTests` 40/40, bộ 611 của host 48/48 + 6/6 gateway, sổ cái 611 74/74.

**Gói 3 — đã làm** [2026-12-27]: bước 7, trang chỉnh cầu (mục 8.3, 8.4). **V932** mở hai cửa sổ `SECURITY DEFINER` như Tam Hoa V792:
`game.russianroulette_admin_table` (chủ `admin_board_reader`, được cấp mọi cột của ván **trừ** `drawn_starter`, `drawn_chamber`,
`result_key`, `md5`) và `game.admin_ask_russianroulette_jackpot` (chủ `jackpot_asker`, nổ trên **một viên 1..6**); `backoffice_app` vẫn
không đọc bảng ván, vị thế hay cược. Mã: `Backoffice/RussianRouletteResultAdmin.cs` (đặt / thay / huỷ một **cặp** tay súng + viên, người
sống suy từ luật; mọi lần đều ghi `audit.event` cùng giao dịch; số "nhà cái nếu ra kết quả này" tính bằng `RoundRules.Settle`),
`Platform.Admin/AdminRussianRouletteEndpoints.cs`, `web/src/RussianRoulette.tsx` + `russianroulette.css`. Trang có: pha của ván theo đồng hồ
cơ sở dữ liệu, 8 cửa với tiền thật, lưới **12 kết quả** kèm nhà cái ăn/thua, cầu + bảng ván gần nhất, người cược thật, xem lại một ván,
đặt kết quả, hũ và lệnh nổ từng viên. 611 vào `AutoLose.tsx` và chuyển từ `WaitingForTheirPage` sang `Popped` ở
`JackpotPopAdminSwitchTests`. Kiểm: `RussianRouletteAdminTests` 12/12, `JackpotPopAdminSwitchTests` 25/25 trên PostgreSQL thật,
`AdminHostListingTests` 2/2 (đóng băng lại hai danh sách), `npm run build` sạch, chụp trang bằng trình duyệt ẩn 390×844 và 1440×900 hai nền.

**Gói 4 — đã làm** [2026-12-27]: bước 8 phần còn lại — **ảnh luật** và tài liệu. Client không mang ảnh luật nào cho game này (mục 1), nên server tự vẽ một trang: `tools/faq-images/russianroulette.json` (chữ của mình, mọi số ghim vào mã) ⇒ `russianroulette-rules-landscape` **1120×510**, nhúng trong `Platform.Api` và phục vụ ở `/faq/<ảnh>-<sha8>.png`; khoá `RussianRoulette` vào `SimmsJsonFaq.Entries` nên `popupFAQRemoteConfig` của profile trỏ nút "Luật chơi" vào đó. Kích thước lấy từ chính prefab của game (`_frompack/RRPopupFAQRemote.prefab`: khung nội dung 1130×510, sprite **RAW** ⇒ ảnh hiện nguyên cỡ, không mask) — game tự dựng prefab của nó như Long Tu, nên `path`/`pathPortrait` không được đọc. Kiểm: `RussianRouletteRulesImageTests` + `FaqImagesTests` 23/23, `Platform.Api.Tests` trọn bộ 195/195 (`GenerationBFaqTests` đếm 27 ảnh, kiểm 12 ô của mục khoá), và **bước 7 mới của pha `russianroulette-flow`**: mở nút Luật chơi trên màn hình thật, api trả 200 đúng tên mang sha8 của chính tệp trong repo, popup vẽ đủ 1120×510 không co — **10/10 PASS mỗi cổng**, đối soát sạch.

## 16. Lead đã chốt (2026-12-27)

| # | Hỏi | Lead chốt | Ở mục |
|---|---|---|---|
| 1 | Phế 2 % trên tiền thắng gộp? | 🔴 **KHÁC: phế 0** — trả đúng số in trên bàn (1:2, 1:6 gồm vốn). Ảnh luật của client thì theo ảnh; Tam Hoa trả 2,94 được vì ở đó client không in số nào. Hệ số thành hằng một chỗ (200 / 600 phần trăm): sau này chủ muốn giữ 2 % thì đổi một số | 2, 8.1 |
| 2 | Nhịp cược 20 s, ván 48–68,5 s? | Đồng ý | 4 |
| 3 | `8010` trả bằng một khung `8002` đủ 8 cửa? | Đồng ý | 6.2 |
| 4 | Không gửi `8020`, `8021`, `8022`? | Đồng ý | 6.5, 6.11 |
| 5 | Kết quả rút lúc mở ⇒ đặt kết quả cho ván kế, không auto thua? | 🔴 **KHÁC: cần gạt áp cho ván ĐANG chạy, lúc đóng cược**, đúng như Tam Hoa 602 (§7, §8.3): đặt kết quả → nổ hũ → auto thua. Ván bị lái thì `rs.t` mang kết quả hiện nên `md5` không khớp — chủ đã chấp nhận (14/12). Cột `result_source` đánh dấu, đối soát chỉ bỏ qua ván có dấu. **Có auto thua**: gid 611 vào `AutoLose.tsx` | 7, 8.3 |
| 6 | Hũ: mầm 50 tr, góp 100 phần vạn, tỉ lệ nổ 1/1728? | Mầm và góp: đồng ý. 🔴 **Không nổ tự nhiên** — chủ đã tắt tự nổ cho hũ chung; ván thường ba cuộn không bao giờ ra ba hình giống nhau | 8.4 |
| 7 | Chia suất hũ cho cửa viên đạn thắng? | Đồng ý: admin chọn số viên 1..6 làm cửa nổ, màu theo tay bắn trước; chia theo tiền cược ở đúng cửa viên đó | 8.4 |
| 8 | Tối thiểu 500, trần 100 tr mỗi cửa? | Đồng ý | 1 |
| 9 | FAQ một trang ảnh như 601? | Đồng ý (phần nhỏ) | 10 |
| 10 | AK 83, RK 51 | Dùng được: main hiện cao nhất **AK 78, RK 42**; V930–V939 còn trống | 8.2 |

Khách ảo 120 (mục 8.5): đồng ý.
