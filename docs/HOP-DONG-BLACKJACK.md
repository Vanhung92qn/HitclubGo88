# Hợp đồng dây — Blackjack (gid 13)

Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng dây giữa client Blackjack và server, đọc từ mã client. **Chủ dự án duyệt
2026-11-02; server xong, đo trên client thật (§10).** Thiết kế server + plan + câu hỏi luật: `THIET-KE-BLACKJACK.md`. Đường cắm phòng (rid, `[3]/[4]/[5]`, một
ràng buộc mỗi socket, `sid`): `HOP-DONG-PHONG-NHA.md` — ở đây chỉ phần của game.

**Ký hiệu.** [ĐỌC] đọc mã client, dẫn `tệp:dòng` · [ĐỊNH NGHĨA] client chỉ đọc chứ không ràng buộc nghĩa — hợp đồng tự đặt, cần duyệt
· [ĐO] phải đo trên client thật (probe, §10) trước khi chốt. 🔴 **Không có bắt gói live và `mock_p7.py` không có Blackjack**
(`Client/_TAI_LIEU/mock/mock_p7.py`: 0 dòng `Blackjack` / gid 13) — mọi thứ dưới đây chỉ từ mã client.

**Viết tắt** (gốc `Client/assets/`): BMC / BMM / BFS / BBT / BPB / BPV / BPI = `blackjack/_restored_scripts/r000/`
`AloneBlackjack{MessageCode,MessageManager,FullScreenGameView,Bet}.ts`, `AloneBlackJackPairButton.ts`, `AloneBlackjackPlayerView.ts`,
`AloneBlackJackPointIndicator.ts` · BBG `poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts` (lớp `BaseBettingGame`) · PPV
`poker/_restored_scripts/r000/AlonePokerPlayerView.ts` · BMS `poker/_restored_scripts/r000/BaseMessageClass.ts` · MBC
`base/_restored_scripts/r003/MauBinh_CardLib.ts` · DEF `base/_restored_scripts/r000/Define.ts` · GI `base/_restored_scripts/r000/GameInfo.ts`
· TLV / TIV / CTP / TVC `base-tableview/_restored_scripts/r000/{TableListView,TableItemView,CreateTablePopup,TableViewController}.ts` · GPM
`lobby/_restored_scripts/r000/GamePlayManager.ts` · IMG `base-tableview/data/sprites/luatchoi/hd_blackjack.png` (ảnh luật).

**Mục lục.** 0 Sự thật nền · 1 Mở game, vận chuyển · 2 Sảnh · 3 Vào, rời, `202`, `200` · 4 Mã lệnh · 5 Một ván theo thời gian · 6 Khung
của ván · 7 Tiền trên dây · 8 Lá úp · 9 Điều lạ của client · 10 Phép thử · 11 Chưa biết.

---

## 0. Sự thật nền

- Blackjack là game **họ màn bàn `BaseBettingGame`** nhưng **không mua chip**: `isBuyinGame` chỉ gồm Poker/Liêng/Xì Tố (GI:36-38); `m` của
  ghế là **ví chính** — chính lớp game ghi đè `_realMoney = _money` (BPV:125-128). Dòng bàn hiện `mM`, không `mMBI/MMBI` (TIV:121); nút dòng
  là `onJoinRoom`, không `onBookRoom` (TIV:112). ⇒ Cược đi thẳng từ ví, như game nhà cái.
- Nhà cái không phải một ghế: mục nhà cái có `C` truthy, bị bỏ khỏi danh sách người chơi (BMM:93) và không khớp `getPlayerByUID` (BFS:1007-1015).
- Mã lệnh `1000…1012` trùng số Tài Xỉu nhưng khác zone: ở đây là `[5,"Simms",rid,{cmd}]` với rid của dải nhà cái (`CLAUDE.md` §8).
- Không có `204 / 708 / 698` trong bộ xử lý (BMM:52-145): **không chủ bàn, không sẵn sàng**. Một người cũng chơi được.

## 1. Mở game, vận chuyển

- gid **13** (`DEF:361` `BLACK_JACK: 13`; `AloneConfig.ts:28`). Biểu tượng đã có trong `deploy/client/available-games.json:61`
  (`gameID 13`, `ico_blackjack`, `isEnable: true`). Bundle `blackjack` (GI:82), game danh sách bàn (GI:42-44).
- Socket sảnh bài (`/ws/cardgame` hoặc `cardgame-s<slot>`), MessagePack mặc định + JSON. LogIn, ping `7`, `310`, `303` là của sảnh, như Xóc Đĩa thường
  (`HOP-DONG-XOC-DIA.md` §11.2-11.3).
- Lá bài `0…51`: `S = code % 4 + 1`, `N = floor(code / 4) + 1`; `N == 1 → 14` (A); với Blackjack lá 2 giữ `N = 2` (MBC:46-51). Tức `0…3` = A,
  `4…7` = 2, …, `36…39` = 10, `40…43` = J, `44…47` = Q, `48…51` = K. Lá úp = `-1` chỉ do client tự vẽ (BFS:1094, 1013).

## 2. Sảnh (`[6,"Simms","channelPlugin",{…}]`)

| cmd | client gửi | server trả | ghi chú |
|---|---|---|---|
| **300** | `{gid:13, aid:1}` | `[5,{cmd:300, rs:[{gid:13, rid, b, sid, Mu, uC, mM, mMBI:0, MMBI:0, inc:0}]}]` | [ĐỌC] TLV:302-313. Client tự thêm một dòng "tạo bàn" (`roomID ""`, `uC 0`) cho mỗi mức có trong `rs`, cùng `Mu`, `mM` của dòng đầu mức đó (TLV:321-345). Bố cục dòng (TLV:458). Công tắc đóng ⇒ `rs:[]`. |
| **307** chơi nhanh | `{gid:13, aid:1}` (GPM:175-186, không `Mu`) | `[5,{cmd:307, ri:{rid, sid, gid:13, b, Mu}}]` hoặc `[5,{cmd:307, mgs}]` | Không phải `isBuyinGame` ⇒ client vào thẳng `rid` (TVC:418-433). |
| **308** tạo bàn | dòng "tạo bàn" `{gid:13, aid:1, b, Mu, pwd:"", iJ:true}` (TIV:168); popup `{…, b ∈ [100,500,1K,2K,5K,10K,20K,50K,100K,200K,500K,1tr], Mu: 3∣5, pwd, iJ:false}` (CTP:88, 177, 192) | như 307 | Câu trả lời cho **phòng cố định**: `THIET-KE-BLACKJACK.md` Q2. |

`rid = 2.100.130.000 + chỉ số` (`HouseRoomId`, gid 13). Bàn có mật khẩu: `hpwd` ở dòng 300 chỉ cần khi Q2 chọn tạo bàn thật.

## 3. Vào, rời, `202`, `200`

- `[3,"Simms",rid,pwd]` → `[3,true,0,rid,""]` rồi `202`; từ chối `[3,false,0,0,câu]`. `[4,"Simms",rid]` → `[4,true,0,0,0,""]`, hoặc
  `[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]` — đúng câu đó client làm `forceRefresh` (BBG:339). Bấm rời khi đang chơi: client tự
  giữ cờ "rời sau ván" (`AlonePokerSettingPopup.ts:107`), tự gửi `[4]` sau `1012` (BBG:1309) ⇒ trên client thường `[4]` không tới giữa ván.
- **Lần vào sau rớt mạng:** `100` có `lr` / `lg` ⇒ `reJoinRoom` (BMM:66, BBG:312-320): server dùng `IHouseRoomGame.AwayRoom`.
- 🔴 **Sau `202` của một JoinRoom, server im 600 ms** [ĐO B1]: client đang đổi cảnh, `TableViewController` chỉ xếp hàng `202`/`200`/`5`/`203` (TVC:395-397), khung khác rơi; `202` được xử lý sau ~0,35 s. Mọi khung kể chờ hết quãng.
- **`202` `[5,{cmd:202, b, gS, rmT, aid:1, Mu, MB, tft, re, ps:[…]}]`** [ĐỌC] BMM:71-103:

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `b` | mức cược bàn | BMM:75 |
| `gS` | `1` chờ · `3` chuẩn bị · `4` đặt cược · `5` kiểm tra (bảo hiểm/chịu thua) · `6` đang chơi · `7` kết thúc | enum BFS:37-42 |
| `rmT` | ms còn lại của pha | BMM:74-75 |
| `MB` | cược tối đa một người một ván (chính) — hiện ở nhãn, chặn nút x2 | BMM:77, BFS:490-493, 663 |
| `tft` | ms một lượt | BMM:78 |
| `re` | 1 = người này đang có cược trong ván (nối lại). Không `re` ⇒ mọi ghế vào `players`; có `re` và đang xem ⇒ ghế không có `pi` vào hàng chờ tới hết ván | BMM:94-97 |
| `ps[]` ghế | `dn, uid, id, a, m, pS, sit, r, pi, pid, As`; thêm khi có ván: `hand`, `2hand`, `insrc`, `bpes` | BMM:80-97, BFS:1018-1036 |
| `ps[]` nhà cái | `{C:true, uid:<không trùng người>, hand:{cs:[lá ngửa]}}`: `cs` một lá ⇒ client tự thêm lá úp (BFS:1010-1014) | 🔴 §8 |

`hand` / `"2hand"` = `{cs:[…], bH, iSt}`: lá, tiền cược của tay, đã xong tay chưa (BFS:1022-1027, 1121-1124). `bpes:[{uid, m}]`: cược đôi của
ghế này lên `uid` (BFS:1032-1037). `pS` ở ghế: `BlackJack_PlayerState` (BPV:22-32) `0` không · `1` tới lượt · `2` rút · `3` ngưng · `4` gấp đôi · `5`
tách · `6` lấy tiền hoà · `7` bảo hiểm · `8` chịu thua.

🔴 Ở `202` chỉ ghế **đang tới lượt** mang `pS` trong `{1,2,3,4,5}`: client gọi `nextTurn` cho **mọi** ghế có các trạng thái đó (BFS:1042-1045), ghế đã xong
mà mang `3` sẽ cướp đồng hồ [ĐỊNH NGHĨA].

- **`200`:** `{cmd:200, t:1, p:{C, a, m, sit, dn, uid, pid, r, As, id}}` vào, `{cmd:200, t:2, p:{uid}}` ra (BMM:104-125).
- **Cũng nhận:** `102 {uid, mgs}` chat (BMM:52; lên `[5,…,{cmd:102, mgs}]`), `1 {mgs}` lỗi (BMM:142-145), `7 {t:3, message}` buộc rời (BMM:67-70), `310 {As:{gold, guarranteed_gold}}` (BMM:52-56).

## 4. Mã lệnh (BMC:15-29)

| cmd | Tên | Lên | Xuống |
|---|---|---|---|
| 1000 | `PREPARING_TO_DEAL_CARDS` | — | `{tfb}` mở pha cược |
| 1001 | `BET` | `{b}` số **cộng thêm** (BBT:84-85; đặt lại `b: _lastBet`, x2 `b: 2×_lastBet`, BFS:527-541) | `{uid, tb, m}`: `tb` **tổng** |
| 1002 | `BET_PAIR` | `{b, uid}` — `uid` ghế được cược (BPB:54-60) | `{uid, tar:{uid, tbP}, m, b}` |
| 1003 | `DEAL_CARDS` | — | `{ps, tfch}` |
| 1004 | `CHANGE_TURN` | — | `{fP?, tP:{uid}}` |
| 1005 | `TAKE_EVEN_MONEY` | `{}` | `{uid, m, mX}` |
| 1006 | `INSURANCE` | `{}` | `{uid, insrc, m}` |
| 1007 | `SURRENDER` | `{}` | `{uid, pS:8, mX, dpa, pr, m, hand?}` |
| 1008 | `HIT` | `{}` | `{uid, pS:2, hand, "2hand"?}` |
| 1009 | `STAND` | `{}` | **chỉ tay đầu của bài đã tách** `{uid, pS:3}` (BFS:1591-1596) |
| 1010 | `SPLIT` | `{}` | `{uid, hand, "2hand", m}` |
| 1011 | `DOUBLE_DOWN` | `{}` | `{uid, hand, "2hand"?, m}` |
| 1012 | `FINISH_GAME` | — | `{ps, fP}` |

## 5. Một ván theo thời gian

1. `1000 {tfb: 10000}`: thanh 10 s cứng theo tỉ lệ (`fillRange = t/10`, `10 === t` mới trượt nút, BFS:641, 663). Mỗi cú đặt `1001` / `1002` tới cả bàn.
2. Hết giờ, có cược: `1003`. Hoạt cảnh chia kéo dài `1,6 + 0,5 + 0,18 × (2l − 1) + 0,9` giây, `l = ps.length` (BFS:1056, 984, 102).
3. Hết hoạt cảnh: client tự mở **kiểm tra 7 s** cứng (`startChecking(7)`, BFS:1103-1106) — `tfch` được truyền nhưng bị bỏ qua (BMM:126, BFS:1049). Nút: nhà cái
   ngửa A ⇒ `Bảo hiểm`, hoặc `Lấy tiền hoà` nếu mình 21; ngửa khác ⇒ `Chịu thua` nếu mình không 21 (BFS:302-307).
4. Hết kiểm tra: `1004 {tP}` ghế đầu; từng ghế, từng tay. Nút `Rút`, `Ngưng`; `Gấp đôi` khi đủ tiền và 2 lá; `Tách` theo `canSplit` (BFS:210-213).
5. Hết lượt mọi người: `1012`. Client đợi `s = 1 + (thời gian fP) + (số lá nhà cái − 1) + 1` rồi trả tiền, thêm **5,5 s** rồi dọn bàn (BFS:424-431). 🔴 `1000` kế
   tới **trước** lúc dọn thì bị ghi đè `gameState = PREPARING_TO_START`, nút cược chết ⇒ server phải đợi đủ (`THIET-KE-BLACKJACK.md` §6).

**Lối tắt có sẵn trong client:** `1012` tới khi còn ở pha cược (không có `1003`) — client tự chia rồi lật (BFS:338-352). Dùng cho **nhà cái Xì Dách ngửa lá 10** (Q6).

## 6. Khung của ván

**`1003.ps` / `1012.ps`:** 🔴 **phần tử 0 là nhà cái** (BFS:1092-1095, 343, 355). `1003`: mục nhà cái `{uid, hand:{cs:[lá ngửa]}}` — client chỉ đọc `cs[0]`, lá 2 tự vẽ `-1`.

Mục ghế của `1003`: `{uid, m, hand:{cs:[a,b], bH}, wbpe?:[{uid}], wbpm?}`.
- `wbpe`: các ghế có **đôi trúng** mà ghế này cược; client đánh dấu nút đôi của ghế đó (BFS:1059-1065). `wbpm`: tiền đôi thắng, `m` đã gồm tiền đó (BFS:1072-1084).
- 🔴 **Client LUÔN nạp 2 lá cho mọi mục** (`f < 2`, `v[t] || 0` ⇒ lá 0 là A♠ khi không có bài, BFS:1098, 1101) ⇒ ghế không có tay **không được** ở `ps`; ⇒ người chỉ cược đôi mà
  không cược chính không có đường nhận tiền đúng ⇒ **cược đôi đòi đã có cược chính** [ĐỊNH NGHĨA, §9].

**`1004`:** `fP` (nếu có) `{uid, pS, hand, "2hand"?, m?, mX?, dpa?, pr?}` chạy `previousTurn`: bọt chữ, chia lá mới, ẩn nút của người đó (BFS:1424-1503). `tP.uid` người tới lượt.

**Tách (`1010`) — 🔴 `hand` / `"2hand"` đảo so với lá gốc** [ĐỌC]: `changeHand` để `_cards[1]` (lá chia **thứ hai**) sang `splitCards`, đặt `_currentHand = 2`, rồi rút tay 2 lên `_cards` đang
giữ lá **thứ nhất** (BFS:1533, 1609-1615, 1136-1143). Rồi đổi về tay 1 (BFS:1169-1186). ⇒ `"2hand".cs[0]` = lá thứ nhất, `hand.cs[0]` = lá thứ hai; mỗi tay rút ngay một lá; **tay `hand` chơi trước**.
Với cặp 10-K sai thứ tự là lá đổi chỗ trên màn. `iSt` true ở tay đầu ⇒ client tự chuyển tay (BFS:1147-1151).

**Hết tay do hành động:**

| Sự việc | Khung |
|---|---|
| Rút, chưa hết tay | `1008` |
| Rút, hết tay đầu của bài tách (quắc / 21) | `1008` với `hand.iSt: true` |
| Rút, hết lượt | `1004 fP{pS:2, hand}` hoặc `1012 fP{…}` |
| Ngưng tay đầu của bài tách | `1009` |
| Ngưng, hết lượt | `1004 fP{pS:3, hand}` hoặc `1012 fP{…}` |
| Gấp đôi | `1011` (tiền `m`, BMM:134-141); hết lượt thì thêm `1004/1012 fP{pS:4,…}` — nhánh fP của gấp đôi không cập nhật tiền (`setBetState…, false`, BFS:1471): tiền đã đi ở `1011` [ĐO B5] |
| Tách mà hết lượt ngay (hai tay đều 21) | `1004/1012 fP{pS:5, hand, "2hand", m}` (BFS:1473-1484) |
| Hết giờ lượt | như Ngưng |

**`1007` Chịu thua:** `previousTurn` — thu hết chip về nhà cái, sau 2 s ném `mX` về, sau 1,5 s `setMoney(m)` và hiện `dpa` (BFS:1433-1463). Bài xám rồi tự biến sau 8 s.

**`1005` Lấy tiền hoà:** `m`, `mX` (BFS:1688-1700): `mX ≥ 0` ⇒ ném `mX` chip tới người chơi, hiện `+mX`.

**`1006` Bảo hiểm:** hiện `−insrc`, gán `m`, đặt biểu tượng (BFS:1675-1687).

**`1012`** `{ps:[nhà cái, ghế…], fP}`. `ps[0].hand.cs` = **toàn bộ** bài nhà cái; client lật từ `cs[1]` (BFS:343-352, 355-364).
Ghế: `{uid, m, mX, dpa, pr, hand?, "2hand"?}`:
- `pr` dấu kết quả: `> 0` thắng, `0` hoà ("Hoà", BFS:390, 420), `< 0` thua. `m` ví sau cùng. [ĐỌC]
- `mX` tiền **trả về gộp** (gồm vốn, gồm bảo hiểm thắng): nhánh `fP` ném `mX − _currentBet` (BFS:383, 391); nhánh `ps` khi thua ném `mX − _currentBet` (BFS:421). [ĐỌC, nghĩa ĐỊNH NGHĨA]
- `dpa` số **ròng** hiện lên: `mX −` tiền cược các tay (bảo hiểm đã hiện `−insrc` lúc mua, không trừ lại). Nhánh `ps` khi thắng ném `dpa` chip (BFS:413). [ĐỊNH NGHĨA]
- 🔴 `fP` cũng tính tiền cho người của nó (BFS:373-397) và vòng `ps` tính lại nếu trùng ⇒ **người trong `fP` KHÔNG có trong `ps`**; không có lần hành động cuối ⇒ `fP: {}` (client chấp nhận, BMM:142 `g || {}`, BFS:371 tra không thấy) [ĐỊNH NGHĨA, ĐO B3, B7: ví đặt đúng một lần, không ném lỗi].
- Ghế đã xong tiền (`1007`, `1005`) **không có trong `ps`** của `1012` (nếu có, nó bị "thua" hoặc "Hoà" lần nữa, BFS:398-423) [ĐỊNH NGHĨA].

## 7. Tiền trên dây

Mọi số là `long ≤ 2^53 − 1`; `m` đọc **trong** giao dịch vừa ghi, gửi sau `COMMIT`. Nút chip = `b × {1, 2, 4, 10}` (BFS:551-560). Client chỉ tự chấm **điểm và nhãn**: `findBestPoint` (BPI:152-160), `setPoint` (BPI:173-180), `canSplit` (BFS:1504-1520) — không tính tiền.

## 8. Lá úp — ai thấy gì

Mọi lá của người chơi đều ngửa cho cả bàn (IMG). Thứ duy nhất phải giấu là **lá úp nhà cái**:

- Trước khi lật: mọi khung (`1003`, `202`, `1004`, …) mục nhà cái chỉ có `cs:[lá ngửa]`. Không `tar`, không số đếm, không điểm nhà cái nào lộ lá đó.
- Chỉ `1012` mang đủ bài nhà cái. Không có khung nào tới trước `COMMIT` quyết toán.
- Phép kiểm: đổi lá úp ⇒ mọi khung trước `1012` giống từng byte (`THIET-KE-BLACKJACK.md` §9).

## 9. Điều lạ của client

- `setGameState` không bao giờ đặt `BETTING` từ `202` (BFS:986-988; **đúng y bản gốc** `_reference_original_js/blackjack.js`): người vào giữa pha cược có `gameState` cũ, bấm cược bị báo "Ván chơi chưa bắt đầu!" (BBT:84-86) tới ván sau. Cách xử: Q10, **sau** quãng im lặng §3 [ĐO B1].
- Ghế vào lúc ván đang chạy (`200 t:1`) chỉ hiện trên màn người đang ngồi từ ván sau (BMM:117 "wait to update position at next game"; BFS:719, 1071 bỏ qua ghế chưa hiện) ⇒ họ nhận `1001` của ghế đó mà không vẽ gì. Không ném lỗi, tiền của người kia đúng trên màn của chính họ [ĐO luồng thật].
- `pr` là dấu của **các tay**, không phải của tiền: tay thua + bảo hiểm thắng ⇒ `pr -1`, `mX` > cược; client thu chip về nhà cái rồi ném `mX − cược`, ví đặt `m` một lần [ĐO B3].
- Tween `hide()` chỉ tắt renderer, node vẫn `active`: nút đã trượt đi vẫn "active" (chỉ quan trọng cho người viết probe).
- `ico` Ngũ Linh và Xì Bàng có khung vẽ (`indicatorNguLinh`, `indicatorXiBang`) nhưng `setPoint` **không bao giờ** chọn mã 2 và 4 (BPI:178, chỉ `-1`, `0`, `1`, `3`); ảnh luật cũng không nhắc ⇒ **không có Ngũ Linh, không có Xì Bàng**.
- Không có lệnh bỏ bảo hiểm: không bấm là không mua.
- `withdrawMoney` (popup mua chip của lớp cha) chạy khi `_money < bet` lúc dọn bàn (BBG:1384, 460-463), nhưng `prefab_blackjack` không có `AloneBookRoomView`: **không popup, không `699`, bàn đứng yên** [ĐO B10: gọi 1 lần, không có gì lên dây].
- `T = t.m || 9` ở nhánh gấp đôi (BFS:1470): số 9 là lỗi bản gốc, luôn gửi `m`.

## 10. Phép thử

Mỗi khung có khung vàng hai bộ mã (MessagePack, JSON) và đi thật đầu–cuối. Chạy: `node e2e/probes-blackjack/run.mjs [B1…B10] [--codec msgpack|json]` (client thật + stub, người chơi bấm thật); `e2e/blackjack-local.mjs` (client thật + API, host, PostgreSQL thật, `E2E_LATE_CYCLES` cho người vào ở mọi pha). **Số đo 2026-11-02:** hoạt cảnh chia 3 mục 3,92 s (đồng hồ 3,88 s); `1012` từ pha cược tới dọn bàn 12,4 s (server đợi 13,4 s); `1012` 5 lá nhà cái 11,5 s (server 12,5 s); chịu thua tới lúc bài biến 8,05 s; mất socket tới JoinRoom 0,7–2,4 s. Vá client: không cần.

| # | Kịch bản | Đo |
|---|---|---|
| B1 | Vào bàn, `202` chờ, `1000`, đặt, đặt lại, x2 | Nút cược, chip, `MB` |
| B2 | `1003` hai ghế, cược đôi trúng và trượt | `wbpm`, hoạt cảnh, tiền |
| B3 | Nhà cái ngửa A: bảo hiểm, lấy tiền hoà, nhà cái Xì Dách và không | `mX`, `insrc`, nhánh `1012` từ kiểm tra |
| B4 | Nhà cái ngửa 10 + Xì Dách: `1012` từ pha cược | Lối tắt BFS:338-352 |
| B5 | Rút, quắc, ngưng, gấp đôi, tách (10-K để soi thứ tự §6), gấp đôi sau tách | Đổi tay, nhãn, tiền |
| B6 | Chịu thua, người khác chơi tiếp | Bài xám, `dpa` |
| B7 | `1012` với `fP` và `fP: {}` | Không trả tiền hai lần |
| B8 | Đợi hết pha kết quả rồi `1000` | Không kẹt `PREPARING_TO_START` |
| B9 | Rớt mạng từng pha, nối lại `re: 1`, `202` | Dựng lại tay, đồng hồ, không cướp lượt |
| B10 | Hết tiền lúc dọn bàn | §9 `withdrawMoney` |

## 11. Chưa biết (không đoán)

Không có nguồn thì không tự chốt: giá trị gốc của `tfch`, `tft`, `MB`, `mM` — client chỉ đọc; đề xuất ở `THIET-KE-BLACKJACK.md` §11. Thứ tự `ps` trong `1003` (ngoài phần tử 0) chỉ ảnh hưởng hoạt cảnh: dùng theo ghế.
