# Dual gateway — recon facts (Xóc Đĩa side)

> 🗄️ **[LƯU-TRỮ — trinh sát đã chốt vào `docs/HOP-DONG-DUAL.md`.]** Mọi dữ kiện ở đây đã được đưa vào
> hợp đồng cổng Dual hiện hành (`HOP-DONG-DUAL.md` §1–§2). Giữ làm lịch sử bước trinh sát.

> For the lead (server-b6), to decide who writes the shared Dual gateway.
> Author: Xóc Đĩa session (server-58), 2026-10-15. All `file:line` are relative to `C:\SourceCode\Client`.
> This is a **recon write-up only** — no gateway code written. The Dual gateway is a shared component
> (xocdiatulinh gid 14 + baucualocthu gid 16 both ride it); one writer, assigned by lead.

## Which bundle is "Xóc Đĩa"'s main one

Two separate lobby icons, two gids, two transports:

| | **xocdia** (gid **9**) | **xocdiatulinh** (gid **14**) |
|---|---|---|
| Lobby icon | `assets/ico-game-pack/data/prefabs/ico_xocdia.prefab` | `.../ico_xocdia-tulinh.prefab` |
| Transport | card-game socket `MainWSURL` | **Dual** socket `DualWSURL` |
| Zone | `"Simms"` | `"ShakeDisk"` |
| Envelope type | `RoomPlugin_Type(5)` | `ZonePlugin_Type(6)` |
| Framework | `base-betting-game` + `GamePlayManager` | `dual/` |
| Gateway | the existing **card-game socket** (`MainWSURL` = cardGameLobby; shared w/ TLMN/Sâm) | the **Dual gateway** (shared w/ baucualocthu gid 16) — **not built yet** |

- **xocdia (gid 9) is NOT dual.** It uses the card-game socket: zone `"Simms"`, `RoomPlugin_Type(5)`,
  login via `GameNetworkHandler.login()` on `MainWSURL`
  (`assets/lobby/_restored_scripts/r000/GamePlayManager.ts:247-254, 296`;
  `assets/base/_restored_scripts/r002/NetworkStandaloneBrigde.ts:274-275`). Its own (card-socket) endpoint.
- **xocdiatulinh (gid 14) IS the Dual bundle** — this is the one that shares the Dual gateway with Bầu Cua.

The richer/feature-complete Xóc Đĩa is **xocdiatulinh (dual)** (rank, bet history, jackpot, 4 themed rooms
all wired); the classic `xocdia` (gid 9) has many unwired features. Which is the primary lobby icon is a
business question pending with the owner.

## Dual transport — config key / URL

- `DualSocket` opens a raw `WebSocket(GameConfigManager.DualWSURL)`
  (`assets/dual/_restored_scripts/r000/DualSocket.ts:47`).
- `DualWSURL` resolves from endpoints key **`ws_dual`**
  (`assets/base/_restored_scripts/r000/GameConfigManager.ts:56`:
  `static DualWSURL = (globalThis.__EP?.url('ws_dual') || "wss://khong-cau-hinh.invalid/ws_dual")`).
- Nearby keys exist but `DualSocket` hardcodes `ws_dual`: `XDTLWSURL = ws_xdtl` (line 54),
  `BCWSURL = ws_bc` (line 66).
- ✅ **Confirmed by server-69 (code):** `baucualocthu` (gid 16) ALSO uses `ws_dual`
  (`BauCuaNetworkHandler.init()` → `DualSocket.getInstance().init()` → `new WebSocket(GCM.DualWSURL)`),
  plugin `"BauCuaPlugin"`. ⇒ gid 14 and gid 16 share the **same `ws_dual` endpoint** = one Dual gateway,
  two routes. `ws_bc`/`ws_xdtl` are NOT used by our two dual bundles.
- ⚠️ Not the Dual gateway: the separate `baucua` full (gid 12) opens its **own** WebSocket on `ws_bc`
  (`BCWSURL`, source cardGameServer2) via `GameNetworkBauCuaHandler` — it only shares the *view* layer
  with card games, not the socket (server-69's correction). Out of scope for the Dual gateway.

## Handshake / auth

- On `ws.onopen` → `login()` (`DualSocket.ts:47-51, 66-76`). Login frame:
  `[LogIn_Type(1), "ShakeDisk", username, password, {info, signature, pid:4, subi:true, slom:false}]`
  - `info = GameConfigManager.loginInfo`, `signature = GameConfigManager.signature` (DualSocket.ts:69-70).
  - 🔴 **Auth = wsToken + signature** (carried in the connection + the `info`/`signature` payload).
    The `password` positional slot (arg[3]) is **never read / never logged** (R14).
  - `pid = 4` is a constant platform id; `subi/slom` are flags.
- `LogIn_Response(1)`: `message[1]` truthy ⇒ success ⇒ `isConnected = true`, emits `ON_XDTL_LOGGED_IN`
  (`XocDiaTuLinhNetworkHandler.ts:173-181`). On fail, `message[5]` is the error text.
- `LogOut_Response(2)` → `isConnected = false` (`NetworkHandler.ts:183-189`).

## Framing / envelope

- Text WebSocket frames, JSON array. **Send:** `[type, zone, room, {cmd, ...}]`.
  **Receive:** `msg[0] = type`, `msg[1] = dict`, `dict.cmd`, `dict.gid`
  (`NetworkHandler.ts:160-165`; `DualSocket.ts:78-82`).
- Enum values (`assets/base/_restored_scripts/r000/Define.ts`):
  - `MessageRequest`: `LogIn_Type=1, LogOut_Type=2, JoinRoom_Type=3, LeaveRoom_Type=4,`
    `RoomPlugin_Type=5, ZonePlugin_Type=6, Ping_Type=7` (Define.ts:1146-1154).
  - `MessageResponse`: `LogIn_Response=1, LogOut_Response=2, JoinRoom_Response=3,`
    `LeaveRoom_Response=4, Extension_Response=5, Ping_Response=6` (Define.ts:1138-1145).
- **Ping:** `[Ping_Type(7), "Simms", n+1, 0]` — note ping zone is literally `"Simms"`, NOT `"ShakeDisk"`
  (`DualSocket.ts:40-42`). Reconnect/keepalive handled by `DualReconnectFlowHandler.checkConnection(pingId)`.
- All game traffic (Xóc Đĩa Tứ Linh) uses `ZonePlugin_Type(6)` with zone `"ShakeDisk"`
  (`NetworkHandler.ts:75, 83, 91, 98, 106, 114, 126, 134, 141, 148`).

## Routing keys (how the gateway must demux)

- Every server frame carries `dict["gid"]`; client **drops frames where `gid != its game id`**
  (`NetworkHandler.ts:166-168`; `GameID.XOCDIA_TULINH = 14`, `Define.ts:358`).
- Zone `"ShakeDisk"` is shared by the whole shakedisk/dual family.
- Room / plugin names distinguish the game and the table:
  - Xóc Đĩa Tứ Linh table-list plugin = **`"ShakeDiskPlugin"`** (`NetworkHandler.ts:98`).
  - Its 4 game rooms = `SD_HoangKimLongPlugin`, `SD_HoaChuTuocPlugin`, `SD_HaiHuyenVuPlugin`,
    `SD_PhongBachHoPlugin` (`XocDiaTuLinhGameView.ts:2564-2567`).
  - Bầu Cua (baucualocthu gid 16) uses its own plugin/room (server-69: `"BauCuaPlugin"`).
- ⇒ The Dual gateway must route by **(zone `"ShakeDisk"`, room/plugin → game, gid)** — never by `cmd` alone
  (cmd spaces overlap across dual games; this matches CLAUDE.md §8).

## Shared vs per-game split (proposed boundary for the gateway)

**SHARED (the Dual gateway — game-agnostic):**
- WebSocket transport on `ws_dual`, connection lifecycle, reconnect, SIGTERM drain.
- Login/auth handshake: `[LogIn_Type, "ShakeDisk", user, pass, {info, signature, pid, subi, slom}]`,
  wsToken + signature verification, R14 (never read/log password slot), `LogIn_Response`.
- Ping/pong (`[Ping_Type, "Simms", n, 0]`), LogOut, error envelope.
- Envelope encode/decode `[type, zone, room, {cmd, gid, ...}]`, `gid` tagging on every outbound frame.
- Demux to a registered game by `(zone, room/plugin, gid)`; a plug-in interface each dual game implements.

**PER-GAME (Xóc Đĩa Tứ Linh writes beside, Sicbo-style — my scope):**
- The cmd set + payload semantics: `XocDia_Message` SELF_BET=900 … PAY_MONEY=908
  (`assets/xocdiatulinh/_restored_scripts/r000/GameXDTLStruct.ts:24-38`), plus the GLOBAL_MESSAGE
  subset it uses (SUBSCRIBE_INFO=1950 table list, FETCH_TOP=1960 rank, GET_BET_HISTORY=1954,
  FETCH_JP_HISTORY=1963, INGAME_JACKPOT=206, chat 102, …).
- The 4 rooms, round state machine, bet admission, settlement, jackpot, soi cầu, rank.
- Pure rules (`Games.XocDia`) — shared with the gid-9 bundle too.

## Note for the gid-9 (card-socket) bundle

If/when we also ship `xocdia` (gid 9), it rides the **card-game socket**, not the Dual gateway:
zone `"Simms"`, `RoomPlugin_Type(5)`, `[5,"Simms",roomId,{cmd:900,eid,v}]`
(`GamePlayManager.ts:247-254`). Same `XocDia_Message` cmd set, same 4-coin rules. That is a separate
transport question (the existing card-game gateway), not part of the Dual gateway decision.

## Input from Bầu Cua (server-69) for the Dual plug-in contract

Requirements the gateway must cover for baucualocthu (gid 16), to fold into the "Dual plug-in contract":
1. **No cross-game frame leak:** only send gid-16 frames to sockets that `SUBSCRIBE_INFO "BauCuaPlugin"`;
   do not send gid-14 frames to them. (Client drops by `gid`, but the server must not cross-send —
   each socket's audience is per (plugin, gid).)
2. **Three cmds the gateway handles globally** (before per-game routing), per `DualSocket.ts:105-109`:
   `JACKPOT_IN_GAME_DUAL` → lobby jackpot update (Lộc Thú uses it for its lobby jackpot), `USER_INFO`,
   `ERROR_MESSAGE`. Everything else → per-game plug-in via `ON_DUAL_RECEIVED_MESSASGE`.
3. Lộc Thú has **one** plugin `"BauCuaPlugin"` (no multi-room like my `SD_*`); the plug-in interface must
   allow a game to register 1..N plugin/room names.
- server-69 will review the contract from the Lộc Thú side before I write gateway code. Their Dual facts
  are in `C:\SourceCode-baucua\docs\HOP-DONG-BAU-CUA.md §4` (I'll request a paste rather than open their
  worktree, per the no-cross-worktree rule).
