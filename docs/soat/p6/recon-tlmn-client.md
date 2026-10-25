# TLMN (Tiến Lên Miền Nam, gid 1) — what the client does

Date: 2026-10-09. Read-only reconnaissance of `C:\SourceCode\Client` at commit `9d4f89c7` (Cocos Creator 3.6.3,
TypeScript restored from the production bundle). Nothing in `C:\SourceCode` was modified.

**Evidence rule.** Every statement cites `file:line`. Paths are relative to `C:\SourceCode\Client\assets\` unless they
start with `_reference_original_js/`. Tags:

- no tag — read directly in the restored TypeScript;
- **[RUN]** — additionally confirmed by executing the *original minified* module from `_reference_original_js/base.js`
  headless in Node (scratch tools in `…\scratchpad\p6\tools\`, see `recon-tlmn-sources.md` §5);
- **[INFER]** — an inference from code, not a statement of the code;
- **UNKNOWN** — not determinable from the client code; what would settle it is stated.

No live capture of the Sunwin TLMN server exists. Everything about *what the original server sent* is therefore either
"what the client reads" (fact) or UNKNOWN. The Go88 captures quoted in `_ke-thua` are from a different client and are used
only as labelled reference.

## 0. Abbreviations

| Abbr. | File | Lines / size |
|---|---|---|
| TLFS | `tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts` | 1,512 lines, 57.9 KB |
| PF | `tlmn/data/prefab_tlmn.prefab` (`#n` = index in the prefab's JSON array) | 536 KB, 2,463 objects, 367 nodes |
| DLC | `base/_restored_scripts/r003/DemLa_CardLib.ts` | 360 |
| MBC | `base/_restored_scripts/r003/MauBinh_CardLib.ts` (class `GameCard`) | 324 |
| DEF | `base/_restored_scripts/r000/Define.ts` | 1,373 |
| EVM / GI / GCM | `base/_restored_scripts/r000/EventManager.ts` / `GameInfo.ts` / `GameConfigManager.ts` | 261 / 238 / 920 |
| BFS | `base/_restored_scripts/r001/BaseFullScreenGameView.ts` | 464 |
| BC / NV / CIP | `base/_restored_scripts/r001/BubbleChat.ts` / `NotiView.ts` / `CommonInfoPopup.ts` | 205 / 163 / 141 |
| BGPV / GBPV | `base-card-game/_restored_scripts/r000/BaseGameBaiPlayerView.ts` / `GameBaiPlayerView.ts` | 444 / 189 |
| CI / CP / CGD | `base-card-game/_restored_scripts/r000/CardItem.ts` / `CardPooling.ts` / `CardGameDefine.ts` | 158 / 69 / 27 |
| COP / CSP | `base-card-game/_restored_scripts/r000/CardGameOptionsPopup.ts` / `CardGameSettingPopup.ts` | 137 / 86 |
| CUCP / CUCT | `base-card-game/_restored_scripts/r000/CardGameUserChatPopup.ts` / `CardGameUserChatTextItem.ts` | 105 / 62 |
| CUIP / CIPV | `base-card-game/_restored_scripts/r000/CardGameUserInvitePopup.ts` / `CardGameInvitationPlayerView.ts` | 104 / 49 |
| RNM | `base-card-game/_restored_scripts/r004/ReplaceNetworkManager.ts` | 209 |
| TVC / TLV / TIV | `base-tableview/_restored_scripts/r000/TableViewController.ts` / `TableListView.ts` / `TableItemView.ts` | 509 / 507 / 189 |
| CTP / JTP / THP | `base-tableview/_restored_scripts/r000/CreateTablePopup.ts` / `JoinTablePopup.ts` / `TopHeaderPopup.ts` | 197 / 67 / 126 |
| SC-TV | `base-tableview/data/scene_tableView.scene` (`#n` = index) | 780 KB |
| GPM | `lobby/_restored_scripts/r000/GamePlayManager.ts` | 934 |
| GNH / GNRH | `lobby/_restored_scripts/r003/GameNetworkHandler.ts` / `GameNetworkReconnectHandler.ts` | 205 / 143 |
| LVC / BECL | `lobby/_restored_scripts/r002/LobbyViewController.ts` / `BEConfigLoaderView.ts` | 2,806 / 527 |
| IP | `base-popup/_restored_scripts/r000/InvitePopup.ts` | 198 |
| SAM | `sam/_restored_scripts/r000/SamFullScreenGameView.ts` | 1,640 |
| IMG | `base-tableview/data/sprites/luatchoi/lc_tlmn.png` (rule sheet, 949×2920) | — |

**Restored vs original.** TLFS is the unpatched import (`git log` shows only the import commit `82dbdccb`). I compared the
restored TLFS against `_reference_original_js/tlmn.js` for: `handleMessage` (202/200/250/251/252/1/106),
`handleInGameMessage`, `setHostPlayer`, `setReadyForPlayer`, `handleLeaveRoomResponse`, `handleBackGameFromInterupt`,
`leaveRoom`, `onDanhBai`, `addPlayer`, `removePlayer`, `prepareNewGame`, `startGame`, `getOpponentSit`, `addBoLuotPlayer`,
`reconnectLastGame`, `runActionFinishForPlayer`, `nextTurn`, `KEEP_MONEY` — all identical in structure, including the
oddities reported below (`fP.rfu` tested but `t.rfu` read; top-level `sm` tested but `fP.mX` read). DLC was compared
function by function with the `DemLa_CardLib.ts` module inside `_reference_original_js/base.js` — identical. **The
restored scripts are trustworthy; every oddity below is original client behaviour.** GPM, GNH, GNRH and TVC carry this
project's client patches #1–#4 (comments "Client patch #n" in the files); none of them changes a card-game frame.

---

## 1. The ten facts that shape the design

1. **TLMN rides the card-game ("lobby") socket, zone `"Simms"`.** Lobby commands go to plugin `channelPlugin`
   (`[6,"Simms","channelPlugin",{cmd}]`), table commands are room-plugin frames `[5,"Simms",roomId,{cmd}]`, join/leave are
   frame types 3/4 (GPM:94-102, 221-227, 329-360). Server frames are `[5,{cmd,…}]`. Frames inside a room carry **no gid**;
   the client routes by *which scene is on screen* (GPM:720-731), so the server must route by room.
2. **Five TLMN-specific commands**: S→C `250 DEAL_CARDS`, `251 DANH_BAI` (a play *or* a pass), `252 FINISH_GAME`;
   C→S `253` (play, `{cs:[codes]}`), `254` (pass) (DEF:1284-1290; GPM:345-360). Everything else is the shared table
   vocabulary `202 / 200 / 203 / 5 / 102 / 106 / 1 / 7 / 100 / 310 / 303` (TLFS:557-612, 650-803).
3. **The client's own rule sheet says this is "đếm lá" TLMN**: the game ends as soon as one player is out of cards, every
   other player pays per card left ("Mỗi lá bài là 1 lần tiền cược"), the first player is random (IMG, transcribed in
   §10.3). The rule library is literally called `DemLa_CardLib`, the commands `DemLa_Message`. The client computes **no
   money at all** — every amount is read from the server (`mX`, `sm`, `m`).
4. **Cards**: integer `code = (rank−1)·4 + suit`, rank 1 = A, 2 = 2, 3…13 = 3…K; suit 0 ♠, 1 ♣, 2 ♦, 3 ♥ (MBC:46-52,
   67-69) **[RUN]**. A♠ = 0, 2♠ = 4, 3♠ = 8, K♥ = 51. TLMN order is `N` then `S` with A → 14, 2 → 15 (MBC:50-51).
5. **Hidden cards are never on the wire for TLMN.** Opponents are drawn from a *count* (13 at the deal, `rmC` on resume);
   the only frames that carry cards are: my own hand (`250.cs`, my row of a resume `202`), cards already played
   (`251.fP.dCs`, `202.ldc`) and everybody's leftovers at the end (`252.*.cs`) (§8).
6. **The client detects a new round by counting pass frames** (`boLuotCount ≥ opponents still holding cards`,
   TLFS:1013-1019). There is no "new round" frame. The server's round logic must produce exactly that count.
7. **Resume is the only resync path and it is used constantly**: a tab return during a game closes the socket and
   reconnects on purpose (TLFS:520-522, 532-534); after every `[1,true]` the table UI is wiped (GPM:559-562 → TLFS:491-510)
   and the client waits for `cmd 100` carrying `lr` to re-join (TLFS:590-609), then for a `202` with `re:1` (TLFS:701-712).
   A tab return while *waiting* makes the client **leave the table** (TLFS:521).
8. **A `250` that arrives while the client still thinks a game is running forces a reconnect** (TLFS:739). The client only
   returns to "waiting" `tfeg` ms after `252` (TLFS:993-1003). Deals must be spaced accordingly.
9. **Client legality ≠ protocol legality.** The PLAY button validates multi-card plays with DLC but **never compares a
   single card's rank** (TLFS:463) **[RUN]**; and one legal play (equal-rank pair-straights won on the top pair's higher
   card when the lower one is lower) can never be sent by this client (DLC:331-333, 343-345) **[RUN]**. The server must
   validate everything and answer errors with `[5,{cmd:1,mgs}]`.
10. **TLMN and Sâm share one framework** (same base view, same seat/card/popup classes, same frame shapes — SAM:666-840
    repeats TLFS:650-803 branch by branch, plus the "báo sâm" additions). The six other card games (Binh, Phỏm, Poker, Liêng, Xì Tố, Blackjack) use a
    *second* framework (`Alone*`, RNM) on the same socket with the same lobby and the same global table commands (§2.3).

---

## 2. Inventory

### 2.1 TLMN-specific

| Path | Role | Size |
|---|---|---|
| `tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts` | the whole table: frame handling, game flow, buttons, animations. Class id `f34ca6K3Q5JJL5yzQl1DJ2f` (TLFS:4), component on the prefab root (PF #645) | 1,512 lines |
| `tlmn/data/prefab_tlmn.prefab` | the table UI: `root/` with `player_node/{self,opponent-001,-002,-003}` (4 `GameBaiPlayerView`, PF #216/#897/#910/#923), `card_pooling` (PF #384), buttons `btn_boluot` "BỎ LƯỢT", `btn_danhbai` "ĐÁNH BÀI", `btn_sansang` "SẴN SÀNG", `btn_batdau` "BẮT ĐẦU" (PF labels #1584/#1589/#1779/#1784), `finishFx`, popups `user_chat_popup`, `settingPopup`, `options_popup`, `user_invite_popup` | 536 KB |
| `tlmn/data/tlmn.scene` | Canvas + Camera + one instance of `prefab_tlmn` | 4.9 KB |
| `base/_restored_scripts/r003/DemLa_CardLib.ts` | TLMN hint / validation library; imported only by TLFS (grep) | 360 lines |
| DEF:1284-1290 `DemLa_Message` | 250, 251, 252, 253, 254 | — |
| `base-tableview/data/sprites/luatchoi/lc_tlmn.png` | the rule sheet shown by "Luật chơi" in the table list (SC-TV #291 `…/infoPopup/…/lc_tlmn`, sprite uuid `f05bb1e7-…`; CIP:67-72 picks `node_helps[7]`) | 949×2920 |
| GI:88-90, DEF:509-515 | bundle `tlmn`, scene `tlmn`, depends on `base-card-game`, `base-card`, `base-emotions`, `base-popup`; starts on the table-list bundle `base-tableview` | — |

Prefab values worth knowing (PF #645): `sprFrame_finishFx` = 13 frames, by file name
`gffx_tuquy_1, gffx_3doithong, gffx_4doithong, gffx_3sanh, gffx_3thung, gffx_5doi, gffx_5doi1xam, gffx_6doi, gffx_anga,
gffx_binhlung, gffx_donghoa, gffx_sanhrong, gffx_sanhrongdonghoa` (resolved through the `.meta` uuids under
`base-card-game/data/sprites/gameFinishFx/`); quick-chat lines (PF #547): "Đánh lẹ đi pa 😴", "Heo đâu, heo đâu 😩",
"Giết cóng mấy chú 😎", "Xui vl 😭", "Thúi heo nè 😆", "Nuôi heo hả cưng 😉", "Mình anh chấp hết 😚", "Tới Trắng nè 🥳",
"Thắng rồi yeah yeah 🤩"; 16 emoticon buttons named `emo_1`…`emo_16` (PF #109-#124); chat edit box `maxLength 150`,
`editingDidEnded → onEndChat` (PF #491, #2311); "Tự Động Sẵn Sàng" toggle unchecked by default (PF #561).
`GameBaiPlayerView.maxTime` is not serialised in the prefab ⇒ script default **20** (GBPV:32-33).

### 2.2 Shared by TLMN and Sâm (framework A — "legacy" views)

| Path | Role |
|---|---|
| BFS | base class: `show()` sends a `310` request and calls `initUI()` (BFS:170-183); `getCurrentBaseView()` = first `BaseFullScreenGameView` under the scene's `Canvas` (BFS:457-464) — the routing target of every Extension frame |
| BGPV, GBPV | a seat: name / money / avatar / host icon / ready icon, incognito mode, win-lose effect, chat bubble; card stack, turn countdown, "Bỏ" bubble |
| CI, CP | a card sprite (face chosen by sprite-frame *name* `Card_<1..13><B|T|R|C>`, back `Card_bc`, CI:102-113, MBC:58-69) and a pool of exactly **52** card nodes (CP:27-35) |
| CGD | `PlayerInfo {displayName, gold, avatarURL, uid, isHost, isReady, sit}` (CGD:11-20) |
| COP, CSP, `r005/CardGameWebViewPopup.ts` | table menu: leave, settings, "Báo quây", rules web view, auto-ready toggle |
| CUCP, CUCT, CUIP, CIPV | chat popup (quick lines, emoticons, free text) and invite popup |
| MBC `GameCard` | card decoding (used by every card game, RongHo, mini-poker…) |
| DEF `GLOBAL_MESSAGE` (1155-1201), `MessageRequest/Response` (1138-1154), `GameState` (1206-1210), `state` (1307-1356) | shared numbers and the page-wide state (`serverId`, `roomId`, `roomPassword`, `IsTableSoloMode`…) |
| GPM, GNH, GNRH | the card-game socket, frame senders, ping / reconnect |
| TVC, TLV, TIV, CTP, JTP, THP, SC-TV | the table list scene (`scene_tableView`) used by **all nine** room-list games (GI:42-44) |
| `base-card/` (52 faces `Card_<rank><suit>.png`, the back `Card_bc.png`, a selection frame), `base-emotions/` (30 spine emoticons), `base-card-game/data/…` (finish banners, sounds `chiabai.mp3`, `finished.mp3`, `ig_music_2.mp3`) | assets |

`CardGameUserOnlinePopup.ts` exists in the same folder but is not on the TLMN prefab (no component of that class in PF).

### 2.3 Which shared pieces other card games use

Compared by the imports of each game's main view:

| Game (gid) | Framework | Base view | Seats / cards | Network entry |
|---|---|---|---|---|
| TLMN (1), Sâm (2) | A | `BaseFullScreenGameView` | `GameBaiPlayerView`, `CardItem`, `CardPooling`, `CardGame*Popup` | director events → GPM (`SendReady`, `SendDanhBai`, `SendPass`, …, GPM:790-883) |
| Xóc Đĩa (9) | A (betting variant) | `BaseFullScreenGameView` | `base-betting-game/*` | GPM (`SendRoomBet`) |
| Poker (6) | B | `AlonePokerFullScreenGameView` (extends `AloneBaseFullScreenGameView`) | `AlonePlayerView`, `AloneCardItem`, `Alone*Popup` | `ReplaceNetworkManager.networkManager` → GPM / GNH (RNM:91-113) |
| Binh (4), Phỏm (8), Liêng (5), Xì Tố (7), Blackjack (13) | B | extend `AlonePokerFullScreenGameView` | Alone classes + own `Alone<Game>MessageManager` | same as Poker |

What is common to **both** frameworks — i.e. what a server-side "card-game framework" has to provide:
the Simms envelope and login; lobby commands 300 / 307 / 308 / 313 / 311 / 303 / 304 / 305 / 310 / 315 / 316 (RNM:169-205
repeats the same enum as DEF:1155-1201); JoinRoom / LeaveRoom frames; in-room globals **5** ready, **102** chat, **200**
join/leave, **202** table snapshot, **203** host change, **1** error, **7** system message, **100** user info with
`lr`/`lg` (plus 204/205/206/207 used only by framework B and the betting games). Per-game command ranges do not overlap
with TLMN's 250-254 (Sâm 700-706, DEF:1291-1299; others in `HOP-DONG-CLIENT-TONG-QUAN.md` §4), but several *other* pairs
collide (e.g. 704), which is why routing must be by room, never by `cmd` alone.

---

## 3. Sockets, envelope, routing

### 3.1 Socket and login

| Item | Value | Evidence |
|---|---|---|
| Socket | `GameConfigManager.MainWSURL` = get-bid `cardGameLobby.binaryWebsocketEndpoint` (MessagePack) or `.jsonWebsocketEndpoint` when the page URL has `?useCardGameWSJson=true`; `?token=<wsToken>` appended | BECL:327-335; GCM:333-336; GPM:142 |
| Codec | per send: JSON text when `useCardGameWSJson()`, else MessagePack; received binary frames are decoded then `JSON.stringify` → `JSON.parse` | GNH:132-145, 66-81; GPM:526 |
| Login | `[1,"Simms","","",{info,signature,pid,subi:true}]` on open | GNH:60-63, 116-130 |
| Login answer | `[1,true]` ⇒ ping loop starts, `onLoggedInCb` runs, **the current view's `initUI()` is called**; `[1,false,…,msg@5]` ⇒ popup/notice, page logged out | GPM:527-609 |
| Ping | `[7,"Simms",n+1,0]` 5 s after login / after each pong; no pong within 5 s ⇒ reconnect; answer `[6,n]` | GPM:475-488, 732-735; GNRH:70-88 |
| Already specified | everything above is P3/P4 material (`docs/HOP-DONG-DANG-NHAP.md` §4); not repeated here | — |

### 3.2 Frame types used by a table

| Direction | Frame | Sender / reader |
|---|---|---|
| C→S | `[6,"Simms","channelPlugin",{cmd,…}]` — lobby commands (300, 307, 308, 313, 303, 304, 310) | GPM:161-203, 465-523 |
| C→S | `[3,"Simms",rid,pwd]` — JoinRoom | GPM:100 |
| C→S | `[4,"Simms",rid]` — LeaveRoom | GPM:225 |
| C→S | `[5,"Simms",rid,{cmd,…}]` — room plugin: 5, 102, 106, 253, 254 | GPM:257-264, 329-360 |
| S→C | `[3, ok, _, rid, msg]` — JoinRoom answer: only indices 1, 3, 4 are read | TVC:496-507; LVC:1992-2006 |
| S→C | `[4, ok, _, _, reason, msg]` — LeaveRoom answer **and** server-initiated removal: indices 1, 4, 5 are read | TLFS:536-544 |
| S→C | `[5,{cmd,…}]` — everything else; the client reads `e[1].cmd` | TLFS:653-655 |

`rid` in every room frame is `state.roomId`: set to the requested id when JoinRoom is sent (GPM:96-98) and overwritten by
index 3 of the JoinRoom answer **only in the table-list scene** (TVC:499) and the lobby scene (LVC:1996); the TLMN view
itself does not override `handleJoinRoomResponse` (BFS:158-160 is empty), so during a resume from inside the table the id
stays what the client asked for. ⇒ the answer's index 3 must be the real room id.

### 3.3 How an incoming frame reaches the TLMN view

`GamePlayManager.handleMessage` (GPM:525-739) switches on `frame[0]`:

- `5` (Extension): emits a page event `"update-money"` (no listener in TLMN), then **if the running scene is the lobby
  (`"game"`) → `LobbyViewController.handleLobbyMessage`, otherwise → `getCurrentBaseView().handleMessage(frame)`**
  (GPM:720-731). So the same `cmd` lands in three different handlers depending on the scene: lobby (LVC:2096-),
  table list (TVC:386-494), table (TLFS:650-803).
- `3` → current view's `handleJoinRoomResponse`; `4` → `handleLeaveRoomResponse` (unless a `ReJoinRoom` callback is
  pending, GPM:709-719); `6` → ping bookkeeping.

Inside the table, `TLFS.handleMessage`:
1. while `root` is inactive the frame is queued and replayed from `update()` (TLFS:651, 802, 639-644);
2. `handleInGameMessage` takes 102, 5, 203, 303, 310, 100 and 7 (TLFS:557-612);
3. the rest is a chain of `if`s on `cmd` for 202, 200, 250, 251, 252, 1, 106 (TLFS:658-799). Any other `cmd` is ignored
   silently (204/205/206/207 included).

**Scene hand-over hazard.** After a successful join the client is still on the table-list scene. TVC queues **only**
202, 200, 5 and 203 (`state.pendingMsg`, TVC:395-397) and starts the scene switch on 202 (fade 0.25 s + scene launch,
TVC:318-384); the queue is replayed into the new view (TVC:377-381), which re-queues until its `root` is active.
A 250 / 251 / 252 / 102 that arrives in that window is **dropped by TVC** (it matches no branch, TVC:397-492).

---

## 4. Lobby → table

### 4.1 Opening the table list

Lobby icon → `LobbyViewController.playGame(1)` loads the `tlmn` bundle but runs its start scene `scene_tableView`
(DEF:509-515 `startSceneOnBundle`), then emits `LoadRooms(gid, false, subscene, news)` (LVC:2454-2491);
TVC stores `gameID` and the TLMN scene asset and calls `TableListView.getTables` (TVC:77-84, 279-282).

**C→S `300`** `[6,"Simms","channelPlugin",{cmd:300,gid:1,aid:1}]` (GPM:513-523) — sent on open, on the reload button,
on each solo/4 toggle (TLV:171-196, 267-270), and **every 5 s until any `300` answer arrives** (TLV:256-265; the timer
is stopped in `loadTable`, TLV:300).

**S→C `300`** `[5,{cmd:300,rs:[row,…]}]` → `TVC.loadTables(rs)` (TVC:397-399). `rs` missing ⇒ `e.length` TypeError
(TLV:301). Row fields (TLV:302-311):

| Field | Type | Read as | Notes |
|---|---|---|---|
| `inc` | number | row skipped when `== 1` | meaning UNKNOWN |
| `gid` | number | **overwrites the list's `gameID`** for every row (TLV:305) | a row of another game switches the whole list |
| `rid` | number | `roomID` | not used by the TLMN tile layout |
| `b` | number | stake | grouping key |
| `sid` | number | `serverID` | not used by the tile layout |
| `Mu` | number | seats (2 or 4) | filter key |
| `uC` | number | players seated | summed per stake |
| `mM`, `mMBI`, `MMBI` | number | min money / min buy-in / max buy-in | stored, **not displayed** for TLMN (only the line layout prints them, TIV:121) |
| `hpwd`, `hg`, `rMt{gM,ckM}` | bool, bool, object | optional | stored |

**How TLMN renders it** (the final `else`, TLV:410-453): the client itself adds an empty entry for every stake in the
hard-coded list `[100, 500, 1e3, 2e3, 5e3, 1e4, 2e4, 5e4, 1e5, 2e5, 5e5, 1e6, 2e6, 5e6, 1e7]` that has no row with
`Mu == getMaxUser()` (TLV:411-423), groups rows of the selected seat count by `b`, sums `uC`, and shows one **tile per
stake** with "stake" and "total users" (TLV:424-452; TIV:73-96). `getMaxUser()` is 2 when the "solo" toggle is on, else
4 (TLV:285-292); the toggle state is page-wide and **defaults to solo** (`IsTableSoloMode = true`, DEF:1328; TLV:231-232).
So with `rs: []` the player already sees 15 tiles with "0".

- The tile pool has exactly 15 nodes (SC-TV #296 `pooled_cell_items`, 15 entries). A 16th distinct stake for the selected
  `Mu` makes `getPooledItem(true)` dereference `null` (TLV:241-246) ⇒ TypeError inside `loadTable`, the list never shows.
- A tile click sends **`313`** (below). There is no per-table row, no per-table join in this layout.

Buttons visible for TLMN (cell layout, `listLine` is hidden — TLV:455): back (`btn_trove_in_list_cell` → lobby,
TLV:215-219), "Luật chơi" (rule sheet image, TLV:228-230), "Tạo bàn" (create popup; requires `gold > 0`, else toast
"Bạn không đủ tiền để tạo bàn!", TLV:224-227), "Vào bàn" (`btn_choinhanh_in_list_cell` → join-by-number popup,
TLV:220-223; SC-TV #960 `…/listCell/lb_footer_2/btn_vaoban`), the two mode toggles. The quick-play button that sends
`307` lives under `listLine` (SC-TV #1468) and is **not reachable for TLMN**.

### 4.2 Choosing a stake — `313`

**C→S** `[6,"Simms","channelPlugin",{cmd:313,gid:1,aid:1,b:<number>,Mu:<2|4>}]` (GPM:161-173; `Mu` only for Sâm, TLMN,
Binh). Trigger: tile click, after `LoadingView.show()` — an overlay with **no timeout** (TIV:148-156). The tile is
disabled for 2 s.

**S→C** any of (TVC:418-443):

| Answer | Client |
|---|---|
| `[5,{cmd:313,ri:{rid,sid,gid,b,Mu,pwd?,MMBI?}}]` | not a buy-in game (GI:36-38) ⇒ emits `JoinRoom(ri.rid, ri.sid, ri.pwd ?? "")` (TVC:419-434). The overlay stays until the JoinRoom answer |
| `[5,{cmd:313,mgs:"…"}]` (no `ri`) | overlay hidden, toast `mgs` |
| `[5,{cmd:313}]` (neither) | overlay hidden, toast "Không tìm thấy phòng thích hợp!" |
| `[5,{cmd:1,mgs:"…"}]` | overlay hidden, toast (TVC:445). `mgs` missing ⇒ TypeError (`G.length`) |
| `[5,{cmd:311,…}]` | overlay hidden, nothing else (TVC:412-417) |

The same branch serves `307` and `308`. The client does **not** check the balance against the stake before sending.

### 4.3 Creating a table — `308`

Popup `CreateTablePopup` (CTP:188-195): stake from `[100, 500, 1e3, 2e3, 5e3, 1e4, 2e4, 5e4, 1e5, 2e5, 5e5, 1e6]`
(default index 3 = 2,000; CTP:88, 192), seats "2 Người" / "4 Người" (CTP:192), optional password.
**C→S** `[6,"Simms","channelPlugin",{cmd:308,gid:1,aid:1,b:<number>,Mu:<2|4>,pwd:"<text>",iJ:false}]` after
`LoadingView.show()` (GPM:189-203; CTP:174-181). `iJ` is `true` only from the line layout's "empty row" click
(TIV:168, 181) — **[INFER]** "join an existing one if possible"; meaning UNKNOWN. Answers: as §4.2 with `cmd:308`.

### 4.4 Joining by number

Popup `JoinTablePopup` (JTP:43-54): both fields are mandatory ("Vui lòng nhập đầy đủ thông tin."); the number must be
2–7 characters ("Vui lòng nhập đúng số bàn."); **first character = server id, the rest = numeric room id**
(`substr(0,1)`, `+substr(1)`). `GamePlayManager.sendJoinTable` requires an entry with that id in
`GamePlayManager.servers` (get-bid `servers[]`, BECL:336-339) or shows "Vui lòng nhập đúng số bàn!" (GPM:205-214); then
JoinRoom. The number a player reads on a table is `serverId + "" + roomId` (TLFS:1367-1368), shown only on 2-seat or
password tables. ⇒ join-by-number works only if `servers` lists the server (id one digit) and room ids are numeric
with ≤ 6 digits. The password is compulsory in the popup, so this path is for password tables only.

### 4.5 JoinRoom and the server switch

`GamePlayManager.joinRoom(rid, sid, pwd)` (GPM:94-136):

- `state.serverId == sid` (lobby socket: `serverId = 0`, DEF:1311, GPM:143) ⇒ sends `[3,"Simms",rid,pwd]`.
- otherwise looks `sid` up in `GamePlayManager.servers`; found ⇒ closes the socket, opens that server's endpoint with the
  same token, logs in, then joins; **not found ⇒ hides the overlay and only logs to the console** (GPM:129-134).

**S→C JoinRoom answer** (table-list scene, TVC:496-507):

| Frame | Client |
|---|---|
| `[3,true,_,<rid>,…]` | overlay hidden; `state.roomId = frame[3]` |
| `[3,false,_,_,"<message>"]` | overlay hidden; toast `frame[4]`; **reconnects the lobby socket** (`CallConnectCardGameLobby`) and reloads the list |

The table itself opens only when `202` arrives (§5.1). Nothing else follows a successful JoinRoom on the client side.

### 4.6 Invitations (share the socket)

- In the table: an empty seat's button → `LoadingView.show()` (no timeout) + **C→S**
  `[6,"Simms","channelPlugin",{cmd:303,rid}]` (CUIP:61-64; GPM:490-497). **S→C** `[5,{cmd:303,us:[{uid|u,dn,m},…]}]`
  (TLFS:571-573; CUIP:78-89): overlay hidden; empty ⇒ toast "Không có người ở sảnh chờ!"; else up to 15 rows.
  `us` missing ⇒ TypeError, overlay stays.
- "MỜI" → **C→S** `[6,"Simms","channelPlugin",{cmd:304,rid,us:[uid,…]}]` — the client **appends four hard-coded uuids**
  to every list (`de97dffc-…`, `055ee000-…`, `222f9874-…`, `765098fd-…`; GPM:499-511; present in the original
  `lobby.js`).
- The invitee, **only in the lobby scene**, handles `[5,{cmd:305,fu:{u,m,a},ri:{gid,rid,sid,b,aid,MMBI?,pwd?}}]`
  (LVC:2104-2109, 1961-1985) → popup (IP:66-133); accept ⇒ opens the game's table list then JoinRoom (IP:148-157).
  The table-list scene ignores 305 (TVC:401).

---

## 5. In-table protocol

All shapes below are **what the client reads**. "Required" means: missing ⇒ the consequence in the last column.

### 5.1 `202 INGAME_JOIN_TABLE_INFOS` — table snapshot (TLFS:658-714)

Processing order: hide overlay → state from `gS` → `setGameConfig` (**clears the player list and all ready icons**,
TLFS:1365-1373, 1488-1495) → find my seat → `addPlayer` per row → `prepareNewGame()` → optional reveal → optional resume.

| Field | Type | Req. | What the client does | Missing ⇒ |
|---|---|---|---|---|
| `b` | number | yes | label `"Bàn: " + (Mu==2 \|\| hpwd ? serverId+""+roomId : "Ẩn Danh") + " - Cược: " + formatMoneyNumber(b)` (TLFS:1367-1368); text of the "Báo quây" confirm (TLFS:1372) | label shows `NaN` |
| `gS` | number | yes | `3` or `4` ⇒ `_state = VIEWING`, else `WAITING` (TLFS:668-669); `gS > 1 && Mu > 2` ⇒ opponents' identities revealed (TLFS:699-700). Enumeration otherwise UNKNOWN | treated as waiting |
| `rmT` | number (ms) | for resume | seconds left of the running turn, capped at 20 (TLFS:662-663, 876-880) | `NaN` countdown |
| `aid` | number | no | passed on, never used (TLFS:664, 1365) | — |
| `Mu` | number | yes | `2` ⇒ only `opponent-001` shown, "Báo quây" hidden; else 3 opponent seats (TLFS:1366-1370). Also gates incognito and chat (§5.9) | 4-seat layout, no chat |
| `hpwd` | bool | no | table number visible (TLFS:667, 1367) | false |
| `tfeg` | number (ms) | yes | `_timeToFinish = tfeg/1000`: length of the result phase (TLFS:671-673, 904, 996) | `NaN` delays |
| `ps` | array | yes | players, below | TypeError (TLFS:674) |
| `re` | number | no | `1` together with `gS ∈ {3,4}` ⇒ resume (TLFS:701-712) | plain snapshot |
| `ldc` | number[] | for resume | cards of the play currently on the table (TLFS:710, 845-875) | TypeError (TLFS:845) |

`ps[i]` (TLFS:675-698 → `addPlayer`, TLFS:1427-1443):

| Field | Type | Req. | Use | Missing ⇒ |
|---|---|---|---|---|
| `uid` | string | yes | identity; compared with `==` to `cmd 100`'s `uid` (TLFS:635-637, 676) | seat never matches |
| `sit` | number 0..3 | yes | seat index; **my** row fixes `mySit` (TLFS:676-678); others are placed by `getOpponentSit` (TLFS:1383-1425) | if I am not in `ps`, `mySit = −1` ⇒ **no opponent is drawn** (TLFS:1385-1387) |
| `dn` | string | yes | display name; `.length` is read (BGPV:202) — immediately for me and for 2-seat tables, at reveal time for 4-seat tables | TypeError |
| `m` | number | yes | gold shown at the seat (BGPV:202, 270) | `NaN`/`undefined` label |
| `C` | bool | yes | is host (`g.isHost = t`; host icon BGPV:204; `getIsHost()` TLFS:1483-1486) | not host |
| `r` | bool | no | stored as `isReady` and **never displayed** — the ready icon is driven only by `cmd 5` (TLFS:1433; BGPV:198-205 has no `ready(info.isReady)`) | — |
| `a` | string | yes | avatar URL → `assetManager.loadRemote` (BGPV:202; `base/…/r001/Downloader.ts:12-23`); own seat uses `GameConfigManager.avaURL` instead | load of `undefined` |
| `pS` | number | for resume | `3` = this player is to act, `2` = has passed in the current round (TLFS:843-845, 877-880); other values: no effect | — |
| `rmC` | number | for resume | cards left; opponents get that many card backs (TLFS:812-823) | 0 backs ⇒ wrong pass threshold (§5.6) |
| `cs` | number[] | my row, resume | my hand (TLFS:702-709, 824-842). Read **only** in my own row | TypeError (TLFS:824) |
| `pi`, `pid`, `As`, `id` | — | no | read, passed to `addPlayer`, unused (TLFS:691-697) | — |

After the rows: `prepareNewGame()` (TLFS:1470-1477) resets hands/pool and — **if I am not host and the state is
WAITING** — shows "SẴN SÀNG", or sends `cmd 5` at once when "Tự Động Sẵn Sàng" is on.

Seat geometry: for `Mu == 2` the only opponent is `opponent-001` (top). For 4 seats the next seat index
(`mySit+1 mod 4`) is drawn at `opponent-003` (right), `+2` at `opponent-001` (top), `+3` at `opponent-002` (left)
(TLFS:1388-1423; node positions TLFS:915-968) — ascending seats run counter-clockwise, which matches the rule sheet
("ngược chiều kim đồng hồ"). The client never computes whose turn is next; it follows `tP.uid`.

### 5.2 `200 INGAME_USER_LEAVE_AND_JOIN_TABLE` (TLFS:715-737)

| Field | Use |
|---|---|
| `t` | `1` = joined, `2` = left |
| `p` (t=1) | `{uid, sit, dn, m, C, a, r?}` → `addPlayer(dn, uid, C, m, 0, 0, sit, r ?? false, …)`; also read and ignored: `g`, `pid`, `As`, `id`. A uid already present is ignored (TLFS:1429-1431) |
| `p.uid` (t=2) | `removePlayer(uid)`: **2-seat table while playing ⇒ deferred** until the result phase ends (`waitForRemove`, TLFS:1450, 999-1001); otherwise the seat is emptied at once and the host's start button is re-evaluated (TLFS:1451-1457) |

`p` missing ⇒ TypeError. In a 4-seat table an immediate removal mid-game lowers the pass threshold (§5.6).

### 5.3 Ready and start — `5`, `203`

- **C→S** `[5,"Simms",rid,{cmd:5}]` (GPM:329-335) from: "SẴN SÀNG" (TLFS:256-258); "BẮT ĐẦU" — the host's start is
  **the same command** (TLFS:244-255); auto-ready after each `prepareNewGame` (TLFS:1476).
- **S→C** `[5,{cmd:5,uid}]` → `setReadyForPlayer` (TLFS:565-567, 628-633): ready icon on; if it is me, my button hides;
  if I am host and it is someone else, `checkBeginButtonState()`.
- The host's "BẮT ĐẦU" is visible iff `isHost && !playing && (opponents with ready icon) ≥ 1` (TLFS:1460-1468). It is
  evaluated only on `cmd 5` from another player, on `203` naming me, and on a seat removal — **not** on `202` or `200`.
  If some seated opponents are not ready the host gets a confirm: "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?"
  (TLFS:246-254).
- **S→C** `[5,{cmd:203,uid}]` → `setHostPlayer` (TLFS:568-570, 614-626): host flags updated; **my "SẴN SÀNG" button is
  hidden on every 203, whoever the new host is** (TLFS:622: the hide is an unconditional operand of a comma expression);
  the new host's ready icon is cleared; if it is me, the start button is re-evaluated.
- The ready icon of **my own seat** (`my_info.isReady()`) is what makes the client treat itself as a participant of the
  next deal (§5.4). It is set only by an echoed `[5,{cmd:5,uid:<me>}]`.
- All ready icons are cleared at every deal (TLFS:1230-1233). Every game needs fresh `cmd 5` frames.
- There is no start countdown and no automatic start in the TLMN view: `204 INGAME_SEND_READY_TO_COUNT_DOWN` is handled
  only by the framework-B games (grep: Binh, Liêng, Phỏm, Poker, Xì Tố message managers) and falls through TLFS silently.
  A table whose host never presses "BẮT ĐẦU" stays idle as far as the client is concerned.

### 5.4 `250 DEAL_CARDS` (TLFS:738-745 → `startGame`, TLFS:1178-1234)

| Field | Type | Req. | Use | Missing ⇒ |
|---|---|---|---|---|
| `cs` | number[13] | yes | my hand. **Displayed in array order — the client never sorts** (TLFS:1196-1198). The first turn is started when the **13th** card's animation ends (`(l += 1) >= 13`, TLFS:1205-1207) | fewer than 13 ⇒ the first turn never starts; `undefined` ⇒ TypeError |
| `tP` | `{uid}` | yes | player to act first (TLFS:741 → `finishPhatBai` → `nextTurn`, TLFS:1236-1238) | TypeError |
| `lpi` | string[] | yes | uids dealt in; each one except me gets one card back per card of mine (TLFS:1209-1225) | TypeError |
| `ps` | any | no | read, passed, unused (TLFS:743-745) | — |

- If `_state == PLAYING` when the frame arrives ⇒ **`forceRefresh()`** = close and reopen the socket (TLFS:739, 532-534).
- "Participant" = `my_info.isHost() || my_info.isReady()`: identities are revealed, my seat slides aside and
  **`_state = PLAYING`** (TLFS:1184, 1226-1228). A client that is neither stays `WAITING` although it animates the hand.
- First turn: `nextTurn(tP.uid)`; if it is me the pass button is hidden (new round) (TLFS:1237, 1256).
- Deal animation: card *i* starts after `0.2 + 0.08·i` s and travels `distance/700` s (TLFS:1199-1205) ⇒ the first
  countdown starts roughly 2–2.5 s after the frame **[INFER from the constants; the travel distance is a prefab position]**.
- The client applies **no first-move rule** (no 3♠ requirement anywhere in TLFS or DLC).

### 5.5 `253` / `254` — my move (C→S)

- "ĐÁNH BÀI" → local validation (§9.3) → `[5,"Simms",rid,{cmd:253,cs:[code,…]}]`, codes in **hand order**
  (TLFS:477-482; GPM:353-360). Nothing changes on screen until `251` comes back.
- "BỎ LƯỢT" → `[5,"Simms",rid,{cmd:254}]` with no local check (TLFS:443-445, 473-475; GPM:345-351).
- Both buttons stay as they are until the next `251` (which hides both first, TLFS:749-750).

### 5.6 `251 DANH_BAI` — a play or a pass (TLFS:746-770)

| Field | Type | Req. | Use | Missing ⇒ |
|---|---|---|---|---|
| `fP` | object | yes | the actor | TypeError (`se.pS`) |
| `fP.pS` | 1 or 2 | yes | `1` = played, `2` = passed; anything else ⇒ nothing happens (but both my buttons are already hidden) | — |
| `fP.uid` | string | yes | actor | — |
| `fP.dCs` | number[] | when `pS=1` | cards played, **shown left to right in array order** (TLFS:1123-1167) | TypeError (`n.length`) |
| `fP.mX`, `fP.lm` | number | no | when `mX` is present and `> 0`: "+mX" win effect on the actor and "−mX" lose effect on the **previous player who played** (`lastPlayingUserId`), 3 s (TLFS:758, 1100-1114). `lm` is passed and never used | no effect |
| `fP.rfu` | any | **must be absent** unless top-level `rfu` exists | the code tests `fP.rfu` but then reads **`t.rfu`** `{uid,m,mX}` (TLFS:758-763); `refundMoney` is empty (TLFS:1174-1176) | `fP.rfu` without top-level `rfu` ⇒ TypeError |
| `tP` | `{uid}` | yes | next to act; `""` ⇒ no turn change (TLFS:1256) | TypeError (`ae.uid`) in both branches |

`pS = 1` → `danhBai` (TLFS:1099-1172): `_isNewTurnRound = false`; previous table cards greyed; if the actor is me the
codes are looked up in my hand (unknown codes are silently skipped, TLFS:1127-1129) — **so a play made for me by the
server (timeout) is displayed correctly**; otherwise that many backs are popped from the actor's stack and turned face
up; banner if the cards are four of a kind / 3 pair-straights / 4 pair-straights (`checkFx`, TLFS:1040-1068, frames 0-2);
then `nextTurn(tP.uid)`.

`pS = 2` → `addBoLuotPlayer(fP.uid)` then `nextTurn(tP.uid)` (TLFS:765-769). `addBoLuotPlayer` (TLFS:1013-1019) shows
"Bỏ" on the seat, increments `boLuotCount`, and when
**`boLuotCount ≥ (number of opponent seats that are occupied and still hold at least one card)`** it calls `doNewTurn()`:
counter reset, `_isNewTurnRound = true`, table cleared, "Bỏ" bubbles removed (TLFS:1021-1038).

Consequences for the server (all **[INFER]** from that counter):
- one `pS:2` frame per pass, including a pass the server makes for a timed-out player;
- a player who passed must not act again until the round resets (the counter is only reset by `doNewTurn`);
- a round must end exactly when *(players holding cards − 1)* passes have been reported since the last reset — the
  standard rule; `boLuotCount` is **not** reset by a play;
- removing a seat mid-game in a 4-seat table (`200 t=2`) changes the threshold immediately and can make the client clear
  the table one pass early.

`nextTurn(uid)` (TLFS:1255-1272): me ⇒ play button on, pass button on unless `_isNewTurnRound`, **my countdown 20 s**,
`checkCard()` greys the cards that cannot take part in any beating set and hides the play button when nothing beats
(TLFS:1315-1363); someone else ⇒ my buttons off, **their countdown 20 s**. The duration is a literal `20`
(TLFS:1256, 1266); it is not taken from any frame.

### 5.7 `252 FINISH_GAME` (TLFS:771-789 → `finishThisGame`, TLFS:885-1004)

Two shapes, chosen by the presence of `fP`:

**(A) Normal end — `fP` present.**

| Field | Type | Req. | Use | Missing ⇒ |
|---|---|---|---|---|
| `fP` | object | — | the last play *and* a result row: `danhBai(fP.uid, fP.dCs, "", …)` then pushed as the first row (TLFS:773-781) | — |
| `fP.dCs` | number[] | yes | final play | TypeError |
| `sm` (top level) | any | no | only when non-null are `fP.mX`/`fP.lm` handed to `danhBai` as chop money (TLFS:779); the effect it starts is replaced at once by the result effect (TLFS:894-904 stop/restart the same tween target) ⇒ **no visible consequence [INFER]** | — |
| `ps` | array | yes | the other result rows (appended, TLFS:783-788) | TypeError |

Each row (`fP` and every `ps[i]`) (TLFS:889-992):

| Field | Type | Req. | Use | Missing ⇒ |
|---|---|---|---|---|
| `uid` | string | yes | seat; unknown uid ⇒ row skipped | — |
| `m` | number | yes | new balance at the seat (`setMoney`, TLFS:901-902) | label `undefined` |
| `mX` | number | yes unless `sm` | amount of this game; `sm` (row level) **overrides** it when present (TLFS:897-898). `> 0` ⇒ "+amount" win effect, else "−\|amount\|" lose effect for `0.5·tfeg` s (TLFS:903-904) | `NaN` |
| `whR` | number | no | instant-win / special code, §5.8 (TLFS:899-900, 1006-1011) | 0 |
| `cs` | number[] | no | for seats other than mine: remaining cards turned face up beside the seat (TLFS:907-991) | nothing revealed |

- A loser (`amount ≤ 0`) whose seat still holds **13** cards shows the bubble **"Cóng"** for `tfeg` s — decided by the
  client from its own card count (TLFS:1008, 1010).
- The countdown is stopped only for players that have a row (TLFS:894) ⇒ every dealt-in player must have a row.
- Whether the winner also appears inside `ps` is UNKNOWN (a duplicate would simply be processed twice). Settled by a
  live capture; irrelevant if the server never duplicates.
- After `tfeg` s: `_state = WAITING`; deferred seat removals; then leave if the player asked to (`isWillExit`) or was
  told to (`forceQuit`, `forceKick`), else `prepareNewGame()` (TLFS:993-1003).
- My own balance for the rest of the UI (`GameConfigManager.gold`) is **not** touched by 252; only `310` and `100` set
  it (TLFS:574-579, 590-595).

**(B) Instant win at the deal — `fP` absent.** `_state = WAITING`; my row's `cs` becomes the hand; all `ps[].uid` become
`lpi`; the client plays the **deal animation itself** and, when my 13th card lands, runs the result phase with the same
rows, waiting `tfeg + 2` s (TLFS:782-789, 1178-1238, 996). ⇒ an instant win is **one** frame: `252` without `fP`, with a
row for every player including me, each with `cs` (13 cards), `m`, `mX`/`sm`, and `whR` on the winner. Sending `250`
first would deal twice. My row without `cs` ⇒ TypeError (`e.forEach`).

Side effect of (A) on a client whose state is `WAITING` during the game (seated but not a participant, or a participant
that never saw its own ready echo): it takes branch (B)'s tail — `startGame(cs of my row or [], …)` (TLFS:789) — i.e. a
second deal animation or, with no row, no result display at all.

### 5.8 `whR` codes (TLFS:1009)

| `whR` | Banner name asked for | Sprite present in PF `sprFrame_finishFx`? |
|---|---|---|
| 1 | `gffx_tuquy3` | no |
| 2 | `gffx_tuquy2` | no |
| 3 | `gffx_2tuquy` | no |
| 4 | `gffx_6doi` | **yes** |
| 5 | `gffx_3doithong3bich` | no |
| 6 | `gffx_4doithong3bich` | no |
| 7 | `gffx_5doithong` | no |
| 8 | `gffx_6doithong` | no |
| 9 | `gffx_donghoa` | **yes** |
| 10 | `gffx_sanhrong` | **yes** |
| 11 | `gffx_sanhrongdonghoa` | **yes** |

`showFinishfX` looks the name up in the 13 prefab frames and does nothing when it is not there (TLFS:1070-1076); no file
with the seven missing names exists under `base-card-game/data/sprites/gameFinishFx/`. So seven of the eleven codes are
accepted and **show no banner**. In an instant-win game every loser also shows "Cóng" (13 cards, §5.7).

### 5.9 Chat, emoticons, "Báo quây"

- **C→S** `[5,"Simms",rid,{cmd:102,mgs}]` (GPM:257-264). Sources: a quick line or an emoticon (`mgs` = label text or
  the node name `emo_N`, CUCT:57-60); free text on `editingDidEnded` — Enter **or blur** — with whatever is in the box,
  **including the empty string** (CUCP:81-90; PF #2311). Local gates: `GameConfigManager.gold < 20000` ⇒ toast "Số dư của
  bạn phải trên 20.000 để có thể chat" and nothing is sent (TLFS:646-648); the chat button opens only on 2-seat tables or
  once identities are revealed, else toast "Không chat trong bàn ẩn danh!" (TLFS:236-239).
- **S→C** `[5,{cmd:102,uid,mgs}]` (TLFS:560-564): ignored unless `Mu == 2` or my seat is revealed; shown as a bubble on
  the sender's seat for 5 s; `emo_1`…`emo_16` play an emoticon; any word longer than 10 characters turns the whole text
  into "Không được chat quá dài!" (BC:94-103). The sender sees its own message only if the server echoes it.
- **C→S** `[5,"Simms",rid,{cmd:106}]` after a confirm whose text the client builds itself: "Báo quây sẽ tạm không thu
  tiền. Bạn sẽ được tặng tối thiểu là {1×b}đ cho đến {10×b}đ nếu thông tin chính xác." (COP:65-71, 85-92; GPM:337-343).
  Button hidden on 2-seat tables (TLFS:1370). **S→C** `[5,{cmd:106,mgs}]` ⇒ popup with `mgs` (TLFS:793-798).
- No gifts, no tips, no trustee/auto-play switch exist in TLFS or PF. The only automation is "Tự Động Sẵn Sàng".

### 5.10 Leaving — `[4,…]`

- Menu → "leave" (COP:110-123): if the game is not running (`isEnded()` = state ≠ PLAYING, TLFS:279-281) ⇒
  `LoadingView.show()` + `[4,"Simms",rid]` (TLFS:524-530); if running ⇒ nothing is sent, toast "Bạn sẽ rời phòng khi kết
  thúc ván." and the leave is sent after the result phase (TLFS:1002); pressing again cancels ("Bạn sẽ ở lại chơi.").
- **S→C `[4, ok, _, _, reason, msg]`** (TLFS:536-544):

| Frame | Client |
|---|---|
| `ok = false`, `msg` exactly `"Bạn không thể rời phòng khi đang chơi"` | `forceRefresh()` — reconnects and resumes |
| `ok = false`, any other `msg` | **leaves anyway**: back to the table list (BFS:162-164 → TLFS:524-525) |
| `ok = true`, `reason == 3` | only sets `forceKick`; the client leaves **at the end of the next result phase** (TLFS:1002). While idle nothing ever happens |
| `ok = true`, other `reason` | leaves at once: back to the table list |
| any `ok = true` | `if ("" != frame[5]) pendingErrorMgs.push(frame[5])` — shown as a toast 0.5 s after the table list opens (TVC:98-104). **A missing index 5 pushes `undefined`** |

- Leaving always runs `backToTableList` (TLFS:283-307): loads the table-list scene and emits `CallConnectCardGameLobby`,
  which **closes the socket and opens a new one** to the lobby endpoint with `serverId = 0`, then requests `300`
  (GPM:138-152). So one table visit = at least two socket logins.
- System message **S→C** `[5,{cmd:7,message,t}]`: `t == 3` ⇒ toast + popup, then leave now (not playing) or after the
  game (TLFS:582-587). Other `t`: ignored in the table.

---

## 6. Reconnect and resume

### 6.1 What triggers a reconnect while seated

| Trigger | Code | What the client does |
|---|---|---|
| Tab/app returns to foreground, state `WAITING` | TLFS:271, 520-521 | **sends LeaveRoom** (leaves the table) |
| Tab returns, state `PLAYING` or `VIEWING` | TLFS:521-522, 532-534 → GPM:315-327 | closes the socket and reopens it (no overlay) |
| `250` received while `PLAYING` | TLFS:739 | same |
| LeaveRoom refused with the exact text | TLFS:540 | same |
| Socket dropped / no pong for 5 s | GNH:90-106 → GPM:445-452 → GNRH:116-131; GNRH:70-88 | reconnect (0.5–2.5 s after a drop, else by the ping loop), if `IS_LAST_LOGIN_SUCCEED == "true"` (GNH:165-175) |

In every case the old socket is closed **by the client without LeaveRoom**; the seat is expected to survive.

### 6.2 The resume sequence (all steps are required by the code)

1. New socket → `[1,"Simms","","",{…}]`.
2. `[1,true]` ⇒ `TienLenFullScreenGameView.initUI()` (GPM:559-562): buttons hidden, **all seats emptied**, hands and
   pool reset, `_isNewTurnRound = true`, `forceQuit/forceKick` cleared (TLFS:491-510). The table is now blank.
3. `[5,{cmd:100,As:{gold},id,dn,uid,…,lr:{rid,sid,gid,pwd?}}]` (TLFS:590-609):
   - `lr` present ⇒ `JoinRoom(lr.rid, lr.sid, lr.pwd ?? "")`;
   - else `lg` present ⇒ the same with `lg` (the two are handled identically here and in LVC:2179-2217; the difference
     between them is UNKNOWN);
   - neither ⇒ **`backToTableList`** — the client abandons the table.
   Without a `cmd 100` at all the blank table stays forever.
4. `[3,"Simms",rid,pwd]` → the answer is ignored inside the table (BFS:158-160). A refusal therefore shows nothing and
   the client stays on a blank table ⇒ `lr` must only be sent when the join will succeed.
5. `[5,{cmd:202, gS:3|4, re:1, rmT, tfeg, b, Mu, ldc:[…], ps:[…]}]` → `reconnectLastGame(myRow.cs, ldc, rmT/1000)`
   (TLFS:805-883): `_state = PLAYING`; opponents get `rmC` backs; my `cs` face up; if I am to act (`pS == 3`) and every
   opponent holding cards has `pS == 2`, the table is treated as empty; else `ldc` is laid out; the player with `pS == 3`
   gets a countdown of `min(rmT/1000, 20)` s; every player with `pS == 2` is counted as a pass (`addBoLuotPlayer`).
   My buttons: play if any card is selectable, pass iff `ldc` is non-empty.

Page reload instead of reconnect: the lobby scene handles the same `cmd 100` — `lr`/`lg` ⇒ open that game's table list
and JoinRoom (LVC:2179-2217) — then `202` switches the scene (TVC:395-397). In the table-list scene `lr`/`lg` are
**ignored** (TVC:474-488).

### 6.3 Limits of the resume

- `gS ∈ {3,4}` without `re:1` ⇒ "viewing": seats, timers and "Bỏ" bubbles only; **no cards are ever drawn** for a
  viewer (plays pop from empty stacks, TLFS:1148-1149). After the result phase the viewer becomes a normal waiting seat.
- A resume `202` sent during the **result phase** leaves the client in `PLAYING` with no `252` to come ⇒ the next `250`
  forces another reconnect (TLFS:739) **[INFER]**.
- After a mid-round resume `_isNewTurnRound` is still `true` (set by `initUI`, cleared only by a play, TLFS:505, 1100).
  If the turn then reaches me through passes only, my pass button is hidden (TLFS:1256) until someone plays. Original
  client behaviour; the server's timeout covers it.
- Frames 250/251/252 that arrive between the `202` and the scene switch (page-reload path) are dropped (§3.3).
- There is no spectator without a seat (`mySit = −1` draws nobody).

---

## 7. Flow and clocks

```
tile → 313 ─▶ {ri} ─▶ [3,"Simms",rid,pwd] ─▶ [3,true,_,rid] ─▶ 202 (scene switch) ─▶ 200 / 203 / 5 …
   guest: SẴN SÀNG ─▶ 5 ─▶ (echo) 5{uid}        host: BẮT ĐẦU ─▶ 5
250 {cs×13, tP, lpi} ── deal ≈ 2–2.5 s ──▶ turn(tP) 20 s bar
   253 {cs} / 254 ─▶ 251 {fP{uid,pS,dCs},tP{uid}} ─▶ turn(tP) 20 s … (pass counter decides "new round")
252 {fP{…},ps[…]} ── result tfeg s ──▶ WAITING ─▶ SẴN SÀNG again        (instant win: 252 without fP, tfeg + 2 s)
```

| Clock | Value | Where it comes from |
|---|---|---|
| Turn bar | **20 s**, counted by the client, visual only — nothing is sent and nothing is disabled at zero | literal, TLFS:1256, 1266; GBPV:103-132 |
| Turn bar on resume | `min(rmT/1000, 20)` | TLFS:876-880 |
| Rule sheet says | "Thời gian mỗi lượt đánh là 30s … Hết 30s … máy sẽ tự động 'Bỏ lượt'" | IMG — **contradicts the 20 s bar** |
| Result phase | `tfeg` ms from `202` | TLFS:671-673, 996 |
| Extra wait after an instant win | + 2 s, after the client-side deal animation | TLFS:996, 1237 |
| Chop effect | 3 s | TLFS:1103-1113 |
| Play animation | 0.2 s | TLFS:1137, 1162 |
| Ping / pong | 5 s / 5 s | GNRH:70-88 |
| Table list re-ask | 5 s until answered | TLV:262 |

The client **never acts on its own** when a clock runs out. Whatever happens at a timeout is a server decision that the
client displays through an ordinary `251`.

---

## 8. Hidden information

| Frame | Cards it carries | Who may see them at that moment |
|---|---|---|
| `250.cs` | my 13 cards | me only — the frame is per recipient |
| `250.lpi`, `250.ps` | no cards are read from them | — |
| `251.fP.dCs` | cards just played | public |
| `202.ldc` | cards on the table | public |
| `202.ps[me].cs` | my hand (resume) | me only — the client reads `cs` **only in its own row** (TLFS:702-709) |
| `202.ps[other].rmC` | a count | public |
| `252.fP.dCs`, `252.*.cs` | final play; everybody's leftovers | public — the game is over |

- The client never expects a placeholder for an opponent's card: opponents' hands are **counts** (13 at the deal because
  one back is added per card of mine, TLFS:1209-1225; `rmC` on resume). There is no `−1` anywhere in the TLMN flow.
  (`GameCard.decodeCard(-1)` does decode to the card back — `N = 0`, `Card_bc` — **[RUN]**, MBC:46-65, but TLFS never
  feeds it one.)
- ⇒ the projection rule for TLMN is: `250` and `202` are built per viewer; `251`, `252`, `200`, `203`, `5`, `102` are
  identical for everyone. A leak can only come from putting `cs` into another player's row of a `202`, or from sending
  one player's `250` to another.
- "Ẩn danh" (anonymous 4-seat tables) is **display only**: names, avatars and balances arrive in `202`/`200` and are
  merely not drawn until the deal (BGPV:198-205, 185-188; TLFS:1184). They must be the real ones, because the reveal
  re-uses the stored row.

---

## 9. Client-side rule code

### 9.1 Card model — `GameCard` (MBC:34-71) **[RUN]**

`decodeCard(code, gameId)`: `S = code % 4 + 1`, `N = floor(code/4) + 1`, then `N 1 → 14`, and `N 2 → 15` unless the game is
Binh, Poker, Ba Cây or Blackjack. `getSuitInVietnamese`: 1 "B" (bích ♠), 2 "T" (tép ♣), 3 "R" (rô ♦), 4 "C" (cơ ♥).
`getResourceName`: `Card_<1..13><suit>`; `N ≤ 0` ⇒ `Card_bc`. `encodeCard()` (13·(S−1)+N−…) is a different numbering and
has no caller in TLFS/DLC.

| | ♠ | ♣ | ♦ | ♥ |
|---|---|---|---|---|
| A | 0 | 1 | 2 | 3 |
| 2 | 4 | 5 | 6 | 7 |
| 3 | 8 | 9 | 10 | 11 |
| … | | | | |
| K | 48 | 49 | 50 | 51 |

### 9.2 `DemLa_CardLib` — every function (all static; inputs are arrays of `GameCard`)

| Function | Lines | What it does | Notes |
|---|---|---|---|
| `sortVector(a, desc)` | 50-103 | in-place sort by `N` asc, then `S` asc (`desc=false`) or `S` desc (`true`) | restart-style exchange sort |
| `isPairs` / `isThreeOfAKind` / `isFourOfAKind` | 237-247 | 2 / 3 / 4 cards of one `N` | twos allowed |
| `isStraight` | 195-205 | ≥ 3 cards, consecutive `N`, **no 2**; needs sorted input | longest = 3…A (12 cards) **[RUN]** |
| `isThreePairsStraight` / `isFourPairsStraight` | 249-265 | 6 / 8 cards, pairs of consecutive `N`, **no 2** (a real flag, not the dead check Go88 had); needs sorted input | 5 and 6 pair-straights are not shapes |
| `getRecommendCards(last, hand)` | 145-193 | first set in `hand` that beats `last`, or `[]` — the chop table, §9.4 | sorts `last` |
| `getHigherPairs` / `getHigherThrees` | 292-312 | lowest higher pair / triple; equal rank ⇒ compares the **higher** card's suit | correct |
| `getHigherFours` / `getHigherFours2(minN, hand)` | 314-324 | first four of a kind with `N ≥ minN` | — |
| `getHigherStraight` | 267-290 | same length; higher start, or same ranks and higher top-card suit; uses one card per rank (the highest suit) | correct **[RUN]** |
| `getHigherThreePairs(top, hand)` / `…2(last, hand)` | 326-336, 350-352 | higher 3 pair-straights; excludes a run ending in 2s | **equal ranks: compares the *lower* card of my top pair** with their top card (the list is sorted suit-descending by `loaiboxamvatuquy`, so index `h+5` is the lower one) |
| `getHigherFourPairs(top, hand)` / `…2` | 338-348, 354-356 | higher 4 pair-straights | same equal-rank defect; **no "no twos" guard** — offers Q-Q-K-K-A-A-2-2 **[RUN]** |
| `loaiboxamvatuquy` / `loaiboxamdoivatuquy` | 223-235 | keep at most 2 / 1 cards per rank (the highest suits) | re-sorts the caller's array as a side effect |
| `getCombination` / `combinationUtil` | 23-48 | all k-subsets (cloned cards) | used to try every subset of the hand |
| `getRecommendCards2(selected, hand)` | 125-143 | longest valid shape in `hand` containing `selected` | auto-select when leading |
| `isStraight_Sam`, `checkSanh_sam`, `sortList` | 105-123, 207-221 | Sâm variants | not used by TLMN |

### 9.3 Where TLFS applies them

| Site | Lines | Logic |
|---|---|---|
| **PLAY button** `onDanhBai` | 447-466 | 0 cards ⇒ toast "Bạn chưa chọn bài để đánh!". **≥ 2 cards**: sort; must be pair / triple / four / straight / 3 pairs / 4 pairs else "Bài đánh không hợp lệ!"; if something is on the table: allowed when (4 pair-straights on 3 pair-straights) or `getRecommendCards(table, selected).length == selected.length`. **1 card**: allowed whenever the table is empty or holds exactly one card — **the rank is not compared** |
| Greying `checkCard` | 1315-1363 | on my turn with cards on the table: union of `getRecommendCards(table, S)` over **every subset S of my hand** (up to 8,191 subsets); cards outside the union become unselectable; empty union ⇒ play button hidden, all cards grey |
| Hints list `getRecommendCard` | 1274-1313 | same enumeration while it is not my turn (no greying) |
| Auto-select | 367-441, 309-365 | completes / trims the selection after each tap |
| Banner `checkFx` | 1040-1068 | four of a kind, 3 pairs, 4 pairs |
| Debug leftovers `testDanhBai`, `testCard`, `testCombination` | 126-214 | not called |

Nothing else evaluates cards: no instant-win detection, no "thối", no scoring, no first-move rule, no hand sorting.

### 9.4 The chop table the client implements (DLC:145-193) **[RUN]**

| On the table | Beaten by |
|---|---|
| single (not a 2) | a higher single (rank, then suit) |
| single 2 | four of a kind (any) · 4 pair-straights · 3 pair-straights · a higher 2 |
| pair | a higher pair; **pair of 2s**: also four of a kind, 4 pair-straights (not 3 pair-straights) |
| triple | a higher triple only (nothing chops triple 2s) |
| straight | same length, higher |
| four of a kind | a higher four of a kind · 4 pair-straights |
| 3 pair-straights | 4 pair-straights (any) · higher 3 pair-straights · four of a kind (any) |
| 4 pair-straights | higher 4 pair-straights only |

Identical to the rule sheet's "Chặt hàng" paragraph (§10.3).

### 9.5 Deviations and defects (each confirmed by running the original module)

| # | Behaviour | Effect on the server |
|---|---|---|
| D1 | A **single** is sent without a rank check. It is normally unselectable when too low, but cards that belong to a bomb are selectable against a 2, and can then be played **alone**: e.g. hand `3♣3♦3♥5♣9♠9♣10♠10♥J♠J♦Q♠2♦2♥`, table `2♣` ⇒ the client sends `9♠` | must reject; expect it from honest clients |
| D2 | Equal-rank pair-straights: mine `10♣10♥ J♦J♥ Q♣Q♥` on `10♠10♦ J♠J♣ Q♠Q♦` — the usual rule says Q♥ beats Q♦; the client refuses to send it and, if it is my only answer, hides the play button. Same for 4 pair-straights | a human on this client can never make that play; another actor (bot) could, and the client displays it normally |
| D3 | Q-Q-K-K-A-A-2-2 is *offered* (cards stay selectable, play button stays) against a 2 / pair of 2s / four of a kind / pair-straights, but `onDanhBai` then refuses it ("Bài đánh không hợp lệ!") | none — nothing is sent |
| D4 | 5 and 6 pair-straights are not shapes; a 13-card 3…2 run is not a straight | they cannot be played; they only exist as instant-win codes |

### 9.6 What can run headless

`DemLa_CardLib` and `GameCard` are pure: no `cc.*` call, no global, no I/O, no randomness. Their only imports are
`cc` (`cclegacy`, `_decorator` — used for the `@ccclass` decorator) and `Define.ts` (`GameID`) (DLC:9-11; MBC:8-9).
`Define.ts` itself imports engine and view modules (DEF:8-11), so it must be **stubbed**, not loaded. Demonstrated:
both original modules load in a Node `vm` sandbox with a 20-line `System.register` shim and two stubs (details in
`recon-tlmn-sources.md` §5). `onDanhBai` and `checkCard` are view methods (they touch nodes, toasts, the event bus);
their decision logic is ~15 lines each and has to be transcribed next to the library — the harness in the scratchpad
does exactly that.

---

## 10. Money visible in the client

### 10.1 Numbers in code

| What | Value | Evidence |
|---|---|---|
| Stake tiles in the list | 100, 500, 1K, 2K, 5K, 10K, 20K, 50K, 100K, 200K, 500K, 1M, 2M, 5M, 10M (always all 15) | TLV:411 |
| Stakes in "create table" | 100, 500, 1K, 2K, 5K, 10K, 20K, 50K, 100K, 200K, 500K, 1M (default 2K) | CTP:88, 192 |
| Seats | 2 ("solo", the default list mode) or 4 | TLV:285-292; CTP:177, 192; DEF:1328 |
| Minimum to create a table | `gold > 0` | TLV:226 |
| Minimum to chat | `gold ≥ 20,000` | TLFS:647 |
| "Báo quây" promise | 1×b … 10×b | COP:65-71 |
| `KEEP_MONEY = 50000` | declared, never read | TLFS:1508 (grep: no use) |
| Minimum balance for a stake | not checked by the client; `mM` of a table row is not shown for TLMN | TIV:148-156, 121 |

### 10.2 Money on the wire (read, never computed)

`251.fP.mX` (> 0: chopper wins / chopped player loses that amount, displayed only); `252` rows `mX` or `sm` (signed game
result) and `m` (balance after); `202`/`200` `m` (seat balance); `310`/`100` `As.gold` (my wallet). The seat balance
labels change **only** at `252` (`setMoney`) — a chop effect does not move them (TLFS:1100-1114 use `winning` only).
There is no field for rake, no "thối" flag, no per-penalty breakdown: the client shows one signed number per player.

### 10.3 The rule sheet the player reads (`lc_tlmn.png`, full transcript)

> **LUẬT CHƠI TIẾN LÊN MIỀN NAM**
>
> **QUY ĐỊNH:**
> - Số lượng người chơi tối đa là 4 người, tối thiểu 2 người.
> - Bài Tiến Lên Miền Nam sử dụng bộ bài tú lơ khơ gồm 52 lá bài.
> - Độ lớn các quân bài được sắp xếp theo thứ tự 3, 4, 5, 6, 7, 8, 9, 10, J, Q, K, A,2. Trong đó nhỏ nhất là lá 3 và
>   lớn nhất là lá 2
> - Độ lớn về chất được sắp xếp như sau: Bích ♠ < Chuồn ♣ < Rô ♦ < Cơ ♥
>
> **KHÁI NIỆM VỀ QUÂN BÀI VÀ TỔ HỢP BÀI:**
> - Quân Bài Đơn: Là 1 quân bài bất kỳ trong 52 quân bài.
> - Đôi: Là 2 quân bài giống nhau không phân biệt về chất.
> - Xám: 3 quân bài giống nhau.
> - Ba Đôi Thông: Là 3 đôi liên tiếp. Ví dụ: Đôi 3 - Đôi 4 - Đôi 5. (Lưu ý: KK-AA-22 không phải là Ba Đôi Thông)
> - Tứ Đôi Thông: là 4 đôi liên tiếp (QQ-KK-AA-22 không phải là Tứ Đôi Thông).
> - Sảnh: là sự sắp xếp các quân bài liên tiếp nhau, Tùy vào độ dài của các quân bài mà có sảnh dài hay ngắn. Sảnh ngắn
>   nhất là 3-4-5, sảnh dài nhất là 3, 4, 5, 6, 7, 8, 9, 10, J, Q, K, A (Sảnh rồng). (Lưu ý: K-A-2 không phải là sảnh).
> - Ăn trắng: Là trường hợp người chơi thắng luôn ngay sau khi chia bài.
> - Thua Cóng: Một người chơi nào đó chưa đánh ra được một lá bài nào trong lúc người khác đã đánh hết bài, sẽ bị "Thua
>   cóng". Người này sẽ bị phạt thua 2 lần tiền cược và bị kiểm bài, đếm số lượng "heo", "hàng" còn trên bài để phạt
>   thêm. Người ăn cóng là người tới nhất.
> - Thối: Đây là trường hợp xảy ra cuối một ván bài khi đã có người hết bài trước. Những người về sau cùng nếu còn "Heo"
>   hoặc "Hàng" thì sẽ bị phạt. Người được hưởng là người về nhất.
> - Đút 3 Bích: Là chơi mà người chơi sẽ đánh cây 3 bích cuối cùng của bài mình và thắng.
>
> **CÁCH CHƠI:**
> - Khi bắt đầu chơi, mỗi người chơi được chia 13 lá bài.
> - Lượt đi trước sẽ là ngẫu nhiên kể cả khi bạn vừa thắng ván bài trước đó.
> - Lượt đánh bài giữa các người chơi được tính ngược chiều kim đồng hồ.
> - Khi người đi đầu đánh ra 1 Quân Bài Đơn, Đôi hoặc Xám Cô hay Sảnh,...thì người tiếp theo phải đánh ra 1 Quân Bài
>   Đơn, Đôi hoặc Xám Cô hay Sảnh,... lớn hơn. Với các trường hợp Quân Bài Đơn hoặc Đôi bị chặn bởi lá 2 hoặc Đôi 2 thì
>   có quy định "Chặt hàng" như sau:
> - Ba Đôi Thông chặt được: một cây 2 hoặc Ba Đôi Thông nhỏ hơn.
> - Tứ Quý chặt được: một cây 2, Đôi 2, Ba Đôi Thông hoặc Tứ Quý nhỏ hơn.
> - Tứ Đôi Thông chặt được: một cây 2, Đôi 2, Ba Đôi Thông, Tứ Quý, hoặc Tứ Đôi Thông nhỏ hơn.
> - Trong trường hợp không có bài lớn hơn có thể chặn được người chơi đó sẽ mất lượt.
> - Khi không có người chơi chặn được quân bài (hoặc bộ bài) vừa đánh thì lượt đánh kết thúc. Người vừa đánh có thể
>   tiếp tục đánh ra quân bài tùy ý.
> - Ván bài kết thúc khi 1 trong các người chơi đã đánh hết bài trên tay.
> - Một người về nhất thì kết thúc ván chơi.
> - Những người còn lại đều bị tính thua và chung tiền cho người thắng.
>
> **ĂN TRẮNG:**
> \* Thắng ngay khi sau khi chia bài (không cần đánh), khi người chơi có một bộ quân đặc biệt: Tại các ván khởi đầu:
> - Tứ quý 3.
> - Ba Đôi Thông có 3♠.
>
> \* Tại các ván khác:
> - Tứ quý heo.
> - Năm Đôi Thông. (VD: 4♠4♥5♠5♥6♠6♥7♠7♥8♠8♥).
> - Sáu Đôi Thông. (VD: 4♠4♥5♠5♥6♠6♥7♠7♥8♠8♥9♠9♥).
> - Sáu đôi bất kỳ. (VD: 4♠4♥5♠5♥7♠7♥8♠8♥J♠J♥Q♠Q♥A♠A♥).
> - Sảnh rồng. (Từ 3 đến A).
> - Đồng chất(đồng hoa): 13 lá bài cùng màu ♠♣ hoặc ♥♦.
>
> **CÁC TÌNH HUỐNG TRONG BÀI TIẾN LÊN MIỀN NAM:**
> - Chủ bản thoát game, quyền chủ bàn sẽ được trao cho người kế tiếp.
> - Thời gian mỗi lượt đánh là 30s, trong 30s người chơi thực hiện thao tác "Đánh" hoặc "Bỏ lượt".
> - Hết 30s, người chơi không thực hiện bất cứ thao tác nào thì máy sẽ tự động "Bỏ lượt" và nhường quyền đánh cho người
>   kế tiếp.
>
> **LUẬT TÍNH TIỀN:**
> - Heo Đỏ: phạt 6 lá.
> - Heo Đen: phạt 3 lá.
> - Thối Ba Đôi Thông: phạt 6 lá.
> - Thối Tứ quý: phạt 10 lá.
> - Thối Tứ Đôi Thông: phạt 10 lá.
> - Thua Cóng: phạt 26 lá và bị kiểm bài, đếm số lượng "heo", "hàng" còn trên bài để phạt thêm. Người ăn cóng là người
>   tới nhất.
> - Ăn trắng: thì các người chơi còn lại mỗi người bị phạt 26 lá.
> - Bị Đút 3 Bích: Phạt gấp đôi số lá bài đang còn lại trên tay.
>
> Mỗi lá bài là 1 lần tiền cược. Mọi thắc mắc về luật game bài bạn có thể liên hệ hỗ trợ viên để được giải đáp.
>
> Mọi thắc mắc về luật game bài, bạn có thể liên hệ hỗ trợ viên để được giải đáp. Chúc bạn chơi game vui vẻ

(Read from the image composited on a dark background; crops kept in `…\scratchpad\p6\img\lc_tlmn_0..5.png`.)

What the sheet does **not** say: any rake / fee; whether a chop is paid at once; what a single card left costs when it is
a 2 (penalty on top of the card or instead of it); what happens when the loser cannot pay; what the server plays when
the timed-out player must lead. The code is silent on all of these too.

Sheet vs code: the sheet lists 8 instant wins and splits them into "first games" and "other games"; the code knows 11
`whR` codes (two four-of-a-kinds, 4 pair-straights with 3♠, straight-flush dragon are code-only) and has art for 4.
The sheet says 30 s per turn; the code draws 20 s.

The table menu's "help" button does not show this image: it opens a web view on `GameConfigManager.helpURL + gameID`,
where `helpURL` is get-bid `config.gameRulesUrl` (COP:93-96; BECL:315) — a page the platform has to host
(`<gameRulesUrl>1`). Its original content is UNKNOWN (remote).

---

## 11. Errors and texts

| Where | Trigger | Text / effect |
|---|---|---|
| Table | `[5,{cmd:1,mgs}]` | toast `mgs` anchored to the table (TLFS:790-792). **`mgs` absent ⇒ TypeError** (`Le.length`) |
| Table list | `[5,{cmd:1,mgs}]` | overlay hidden, toast (TVC:445); `mgs` absent ⇒ TypeError |
| Table | PLAY with no selection | "Bạn chưa chọn bài để đánh!" (TLFS:465) |
| Table | PLAY refused locally | "Bài đánh không hợp lệ!" (TLFS:461-463) |
| Table | chat with < 20,000 | "Số dư của bạn phải trên 20.000 để có thể chat" (TLFS:647) |
| Table | chat on an anonymous table | "Không chat trong bàn ẩn danh!" (TLFS:238) |
| Table | chat word > 10 chars | bubble "Không được chat quá dài!" (BC:94-99) |
| Table | leave while playing | "Bạn sẽ rời phòng khi kết thúc ván." / "Bạn sẽ ở lại chơi." (COP:112-121) |
| Table | host starts with players not ready | "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?" (TLFS:248) |
| Table | invite list empty | "Không có người ở sảnh chờ!" (CUIP:87) |
| Table | `[5,{cmd:106,mgs}]` | popup `mgs` (TLFS:793-798) |
| Table | `[5,{cmd:7,message,t:3}]` | toast + popup, then leave (TLFS:582-587) |
| Table | `[4,false,…,"Bạn không thể rời phòng khi đang chơi"]` | reconnect + resume (TLFS:540) |
| Table list | 313/308 without `ri` | `mgs` or "Không tìm thấy phòng thích hợp!" (TVC:437-440) |
| Table list | JoinRoom refused | toast `frame[4]`, lobby socket reconnected (TVC:499-506) |
| Table list | after being removed | toasts from `pendingErrorMgs` (TVC:98-104) |
| Table list | number popup | "Vui lòng nhập đầy đủ thông tin.", "Vui lòng nhập đúng số bàn." (JTP:47-53), "Vui lòng nhập đúng số bàn!" (GPM:212) |
| Any | `[2,true,1\|2]` / `[2,true,4]` | "Bạn bị mời ra khỏi hệ thống!" / "Bạn đã đăng nhập trên thiết bị khác!" then back to the lobby (GPM:610-665; BFS:172-177) |

What makes the client leave the table: LeaveRoom answers (§5.10), `cmd 7` with `t:3`, `cmd 100` without `lr`/`lg`
(§6.2), a kick `[2,…]` with reason 1/2/4, tab return while waiting. What makes it reconnect: §6.1.
Known gap (already in `docs/VA-CLIENT.md`, "Đăng xuất 5.2 trong một màn game không về sảnh"): a refused re-login
`[1,false]` or a `[2,true,0]` leaves the table view standing with closed sockets, because `BaseFullScreenGameView.
onLoggedOut` is empty (BFS:189-191).

---

## 12. Things that will bite the server

| # | Trap | Evidence |
|---|---|---|
| B1 | A `250` while the client is still in `PLAYING` ⇒ every such client drops and reopens its socket. The client leaves `PLAYING` only `tfeg` ms after `252` (instant win: deal animation + `tfeg` + 2 s). The next deal needs that distance plus latency | TLFS:739, 993-998 |
| B2 | `250.cs` must be exactly 13 codes (the first turn hangs on the 13th animation); `tP` must be an object; `lpi` an array | TLFS:1205-1207, 741, 1209 |
| B3 | Echo `[5,{cmd:5,uid}]` **to the sender** before the deal. Without its own ready icon a non-host client does not enter `PLAYING`: its leave button then sends LeaveRoom mid-game and `252` re-deals its leftover cards | TLFS:1184, 1226-1228, 786-789; COP:110-112 |
| B4 | Instant win = `252` without `fP`, never preceded by `250`; a row with `cs` for every player | TLFS:782-789 |
| B5 | `251`: `fP` and `tP` objects always; `dCs` array when `pS:1`; a pass is `pS:2` (never "played zero cards"); never `fP.rfu` without a top-level `rfu` | TLFS:747-763 |
| B6 | New round = pass count. One `pS:2` frame per pass (timeouts included); passed players stay out until the reset; don't remove a dealt-in seat mid-game in a 4-seat table | TLFS:1013-1038, 1449-1457 |
| B7 | `252`: `ps` array always; `fP.dCs` when `fP`; `m` on every row; a row for every dealt-in player (their countdown is stopped only there) | TLFS:773-788, 894-902 |
| B8 | `cmd 1` always with a string `mgs` | TLFS:791-792; TVC:445 |
| B9 | LeaveRoom frames need six elements with a **string** at index 5 (`""` when none); `reason 3` only works shortly before/after a `252`; `ok:false` with any text other than the magic one still makes the client leave | TLFS:536-544 |
| B10 | Every `[1,true]` to a seated player must be followed by `cmd 100` **with `lr`**, then the join must succeed, then `202 re:1` — otherwise blank table or silent exit | GPM:559-562; TLFS:590-609; BFS:158-160 |
| B11 | Resume `202`: `gS` 3/4, `re:1`, `rmT`, `ldc` (array), my `cs`, everybody's `rmC` and `pS` (2 = passed, 3 = to act). Wrong `rmC`/`pS` corrupt the pass counter. Don't send a resume snapshot during the result phase | TLFS:701-712, 812-880 |
| B12 | Tab return: waiting ⇒ the client leaves; playing ⇒ full reconnect. Expect many resume cycles per game; the turn clock keeps running meanwhile | TLFS:520-522 |
| B13 | 250/251/252/102 sent before the client finished switching from the table list to the table are lost | TVC:395-397 |
| B14 | `300`: `rs` must be an array; all rows must carry the requested `gid`; for one `Mu` at most the 15 hard-coded stakes | TLV:301, 305, 411, 241-246 |
| B15 | 313 / 308 / 303 raise an overlay with no timeout — always answer | TIV:150; GPM:190; CUIP:62 |
| B16 | `ri.sid` / `lr.sid` must equal the socket's `serverId` (0 on the lobby endpoint) or a `servers[].id`; else nothing happens | GPM:94-134 |
| B17 | JoinRoom answer: real room id at index 3, message string at index 4 on refusal | TVC:499-502 |
| B18 | Leaving a table = socket closed + new login + `300` | TLFS:283-306; GPM:138-152 |
| B19 | `uid` must compare equal (`==`) to `cmd 100.uid`; `dn` a string; `a` a loadable image URL; `sit` unique 0..3; I must be in `ps` | TLFS:635-637, 676, 1385; BGPV:202 |
| B20 | Empty chat (`mgs:""`) arrives on every blur of the chat box; echo chat to the sender too | CUCP:81-90; TLFS:560-564 |
| B21 | `cmd 304` always contains four foreign uuids | GPM:500-503 |
| B22 | The hand is shown in `cs` order and plays in `dCs` order — sort on the server | TLFS:1196-1198, 1123-1167 |
| B23 | Ready flags are not read from `202.ps[].r`, and every `203` hides the "SẴN SÀNG" button of all non-hosts ⇒ after a host change, or for a host who joined late, nobody can start until fresh `cmd 5` frames arrive (re-broadcast them, or re-send `202`, which re-shows the button and re-triggers auto-ready). The previous project hit exactly this deadlock with the Go88 client ([memory] `tlmn-loi-choi-2026-09-24`, item C) | TLFS:1433, 622, 1460-1468, 1470-1477 |
| B24 | The client plays what D1 allows; never assume a `253` is legal. `254` has no local check at all: it goes out whenever the pass button is visible, which includes a free lead if client and server ever disagree about the round (B6) | TLFS:463, 443-445, 1256 |
| B25 | Turn length is the client's literal 20 s; a longer server clock leaves an empty bar, a shorter one acts while the bar is still running | TLFS:1256, 1266 |
| B26 | `310` request is sent each time the table view is shown, on whatever socket is current | BFS:178 |
| B27 | One account, one table: `cmd 100` has a single `lr`. Two tabs at two tables cannot both be resumed | TLFS:595-609 **[INFER]** |
| B28 | A single 202 is expected per join in the table-list scene: each one starts a scene switch | TVC:395-397 |

---

## 13. UNKNOWN — not determinable from the client code

| # | Question | What would settle it |
|---|---|---|
| U1 | Values of `gS` other than "3 or 4 = game running" and "> 1 = identities shown" | live capture / our own definition |
| U2 | `pS` values other than 1/2 in `251` and 2/3 in `202` | live capture / our own definition |
| U3 | Difference between `lr` and `lg` in `cmd 100` | live capture |
| U4 | Unused indices: JoinRoom answer [2]; LeaveRoom answer [2], [3]; reasons other than 3 at [4] | live capture |
| U5 | Meaning of `inc` in a table row, `iJ` in 308, `subi`/`pid` in LogIn, `aid` beyond "always 1" | live capture |
| U6 | Whether the original server paid chops immediately (`mX`, `lm`, `rfu`, top-level `sm` suggest it did) and with what amounts | owner decision; the client only displays `mX` |
| U7 | Whether the winner is repeated in `252.ps`; whether pass frames carried `dCs` | live capture (not needed if we define our own shape) |
| U8 | What the original server did at a turn timeout when the player had to lead, and with a disconnected player | owner decision (rule sheet: "tự động Bỏ lượt") |
| U9 | `tfeg` value; minimum balance per stake (`mM`); rake | owner decision |
| U10 | What a seated-but-not-ready player received during a game (250 with empty `cs`? nothing?) | live capture / our own definition (§5.4, §5.7) |
| U11 | Content of the remote rules page `gameRulesUrl + "1"`; text of the `106` answer; `cmd 7` types other than 3 | content decision |
| U12 | Which instant wins the original server detected and in which games ("ván khởi đầu") | owner decision |
