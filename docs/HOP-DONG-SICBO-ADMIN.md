# Hợp đồng — Chỉnh cầu Sicbo (gid 407): API trang admin + điều client thấy ở ván bị chỉnh
Ngày: 2026-11-06 (cập nhật 2026-11-11: bảng bản 2 V302 — §4.1, §4.5, §4.6) · Trạng thái: 🟢 HIỆN HÀNH — chủ dự án **duyệt theo đề xuất** Q1–Q5 (2026-11-06); bản 1 LIVE prod `e19bea4`; bản 2 ở nhánh `game/sicbo-admin-v2`. Thiết kế: `THIET-KE-SICBO-ADMIN.md`.

> Can thiệp kết quả là tính năng hợp lệ của sandbox — `TINH-NANG-CHO-PHEP.md`. Tệp này chỉ nói **hình dạng**: dây client (không đổi)
> và API admin (mới). Dây Sicbo gốc: `HOP-DONG-SICBO.md`.

## Mục lục
1. Phạm vi
2. Dây client: ván bị chỉnh trông thế nào (không ô mới, không khung mới)
3. API admin
4. Hình dạng JSON (4.5 `sicbo-day`, 4.6 `sicbo-round` — bản 2)
5. Từ chối và mã HTTP
6. Kiểm bằng client thật

---

## 1. Phạm vi

- **Hai cần gạt** cho Sicbo, áp ở **lần khoá cược** (1 → 2) của ván, trong cùng giao dịch khoá: **set kết quả một ván** (3 xúc xắc + thưởng
  Thiềm Thừ tuỳ chọn) và **auto thua** (thanh % 0–100, `game.result_control`). Thứ tự: set kết quả > auto thua > RNG
  (`THIET-KE-ADMIN-CAN-THIEP.md` §3.3).
- **Một trang admin** "Chỉnh cầu → Sicbo" thay ô giữ chỗ (`backend/src/Platform.Admin/web/src/App.tsx:542-543`), và 407 vào trang "Auto thua".
- **Không đổi:** cách rút kết quả lúc mở (`SicboDriver.cs:605`), dây cc30, REST client, bàn ảo, tiền. Không cần gạt nào chạm ⇒ mọi khung giống hệt
  hôm nay.

## 2. Dây client: ván bị chỉnh trông thế nào

Không thêm ô, không thêm khung. Chỉ **giá trị** của vài ô sau khoá là của kết quả đã chỉnh:

| Ô / khung | Ván RNG (như hôm nay) | Ván bị chỉnh | Nguồn |
|---|---|---|---|
| `md5` ở `nlr`, `mst`, `tsu` pha 0–2 | MD5 công bố lúc mở | **giữ nguyên MD5 công bố lúc mở** (đọc từ cột `md5`, không tính lại) | client giữ MD5 ĐẦU TIÊN của ván: `GameWriter3979.ts:241`, `:421` (`!this._md5`), xoá ở `resetPlaySession` `:73` |
| `pse` (đầu pha 3): `dr`, `gwr`, `gb`, `keyR` | xúc xắc + thưởng rút lúc mở | xúc xắc + thưởng **đã chỉnh** | `SicboNarrator.cs:368-386` đọc ván mỗi bước (`:175`) |
| `pse`: `key`, `keyS` | khoá rút lúc mở, `"\|"` | **giữ nguyên** ⇒ `md5(keyR + keyS + key)` ≠ `md5` đã công bố (chấp nhận, `THIET-KE-ADMIN-CAN-THIEP.md` §2.1) | client chỉ HIỆN và cho chép (`MD53979.ts:96-99`, `:126-139`; `BTMD5.ts:140-166`), không tự băm, không có nhánh lỗi; nút trợ giúp mở trang ngoài (`PopupHelp3979.ts:172-174`) |
| `cs` pha 3 (`nt`) | `reveals + 10 s`, hoặc `+ 22 s` khi có thưởng | theo thưởng **sau chỉnh** (ván thêm thưởng ⇒ 22 s cho hoạt cảnh Thiềm Thừ) | `RoundSchedule.cs` (`Measured`); pha 2 chỉ khai `closes + 8 s` (`PhaseAt`), nên đổi mốc ở lần khoá không lộ gì trước pha 3 |
| `gbr`, `pfe` (`prd`, `pwr`, `wam`, `brs`, `tbr`) | quyết toán trên kết quả đã lưu | như cũ — kết quả đã lưu nay là kết quả đã chỉnh | `SicboRoundStore.cs:421-486`; `SicboNarrator.cs:249-265` |
| Bàn ảo (khách, đám đông "a") | tiền ảo tính trên kết quả thật của ván | như cũ, trên kết quả đã chỉnh | `THIET-KE-SICBO.md` §4.12 |
| REST `history/getLastResult`, `history/getUserHistory` | `facesList`, `score`, `keyR`, `bonusResults`, `md5` | bốn ô đầu theo kết quả đã chỉnh; `md5` = **MD5 đã công bố** (Q4, cột `md5`) | `SicboRest.cs:254-269`, `:276-304` |

Trước làn này `md5` gửi đi được **tính lại** từ xúc xắc + khoá (`RoundDraw.Md5`). Nay mọi chỗ gửi (`SicboNarration.cs:28`, `SicboRest.cs:266`,
`:298`) đọc **cột `md5` đã lưu** (`SicboRoundRecord.Md5`, `SicboResultRecord.Md5`, `SicboPlayerRound.Md5`). Ván RNG: hai số trùng (CHECK) — không
đổi gì. Kiểm bằng client thật: `e2e/sicbo-steer-flow.mjs` (§6).

## 3. API admin

Gốc `/api/admin/games/{id}/…`, `id` chỉ nhận **407** (khác ⇒ 404). Đọc: phiên admin. Ghi: Super Admin + CSRF, mỗi lần ghi (kể cả bị từ chối)
một dòng `audit.event` cùng giao dịch. Giới hạn tần suất như các trang chỉnh cầu khác (`AdminHttp.AddressPolicy`).

| Lệnh | Việc | Trả |
|---|---|---|
| `GET sicbo-table` | bảng của ván mới nhất + lịch sử + lệnh chờ | §4.1 |
| `GET sicbo-preview?dice=a,b,c[&gate=g&multiple=m]` | "ra bộ này (+ thưởng này) thì nhà cái lời/lỗ bao nhiêu" trên tiền thật đang trên bàn | §4.2 |
| `GET sicbo-best` | "Nhà lời nhất": bộ xúc xắc auto thua sẽ chọn lúc này (không thưởng) | §4.2 |
| `POST sicbo-result` `{dice:[a,b,c], bonus:{gate,multiple}\|null, note?}` | đặt kết quả cho **ván đang nhận cược** (Q1) — thay lệnh đang chờ | §4.3 |
| `DELETE sicbo-result` | huỷ lệnh đang chờ (phanh: cho cả khi đăng ký mở) | `{cleared: bool}` |
| `GET sicbo-period?from=YYYY-MM-DD&to=YYYY-MM-DD` | lãi lỗ nhà cái theo ngày nghiệp vụ (`Asia/Ho_Chi_Minh`) | §4.4 |
| `GET sicbo-day` (bản 2, V302) | ngày nghiệp vụ tới giờ (từ 00:00 giờ Việt Nam, lịch của admin): tổng, xúc xắc đã ra, từng người, các ván có người cược | §4.5 |
| `GET sicbo-round/{gn}` (bản 2, V302) | một ván như trang mở từ lịch sử; không có ⇒ 404 | §4.6 |
| `GET/POST auto-lose` (có sẵn, `AdminGameEndpoints.cs:26`) | thanh % (chỉ ở mục **Auto thua**; trang chỉnh cầu không hiện, chủ dự án 2026-11-08) | không đổi |

## 4. Hình dạng JSON

Tiền là **xu nguyên** (không /100 như dây client). Mặt xúc xắc 1..6; cửa 1..52 theo `Games.Sicbo.Gates` (= `Config3979.ts:420-473`).

### 4.1 `sicbo-table`
```
{ now, open: bool,                                              // bản 2 (V302): bỏ autoLosePercent — % chỉ ở mục Auto thua
  round: { gn, status: 1|2|3|4|5, opensAt, bettingAt, closesAt, revealsAt,
           settlesAt|null, endsAt|null,                          // null khi status 1: chúng lộ kết quả rút có thưởng hay không (22 s / 10 s)
           dice: [a,b,c]|null, bonus: {gate,multiple}|null,      // chỉ khi status 2/3 (đã khoá) — trước đó null
           steered: bool, lever: "set"|"auto"|null,              // "set": một lệnh set đã áp vào ván (kể cả trùng RNG); "auto": chỉnh không do lệnh
           drawn: {dice, bonus}|null,                            // kết quả RNG lúc mở của ván bị chỉnh
           players, staked, returned|null,                       // returned khi đã quyết toán
           total?, type?, houseNet? } | null,                    // ba ô C# thêm khi có dice: houseNet trên tiền thật của ván
  gates:   [ { gate, name, kind, rate, stake, players } ],      // đủ 52 dòng (C# thêm), kind = Games.Sicbo.GateKind, rate "1 ăn N"
  bettors: [ Player ],                                          // người (kind <> 2) của ván mới nhất (V302: hàm chung game.sicbo_admin_players)
  last:    { gn, status: 3|4, dice|null, bonus|null, steered, lever, drawn|null, endedAt, players: [ Player ] } | null,   // V302: ván kết thúc gần nhất; ván hoàn không có dice
  combos:  [ { dice:[a,b,c], total, type: 3|4|11, houseNet } ], // 56 bộ không thứ tự (a ≤ b ≤ c), không thưởng
  bestNet,                                                      // = AutoLose.MostKept
  history: [ { gn, dice, bonus, settledAt, players, staked, returned, houseNet, total, type, steered, lever, drawn } ],   // 60 ván đã quyết toán, mới trước
  pending: { gn, dice, bonus, createdBy, createdAt, note } | null,
  lastOrder: { gn, status: 1|2|3, dice, bonus, createdBy, createdAt, appliedAt|null, reason|null } | null,   // lệnh mới nhất của game, dù ra sao
  log:     [ Order ] }                                          // V302: 30 lệnh mới nhất

Player = { id, name, username, kind, effLabel, stake, returned|null, gates:[{gate,stake}], bets, balance, pnl, ip|null, firstBetAt }
         // bets: số dòng cược (cửa × lần đặt); balance = ví + két; pnl = lãi lỗ trọn đời mọi game (report.player_lifetime)
Order  = { id, gn|null, status: 1|2|3, dice, bonus, createdBy, createdAt, appliedAt|null, reason|null, note|null }
```
`type` như client: 3 Tài, 4 Xỉu, 11 Bão. Không bao giờ có `result_key`; không bao giờ có xúc xắc của ván chưa khoá.

### 4.2 `sicbo-preview` / `sicbo-best`
```
{ dice:[a,b,c], total, type, winning:[gate…], bonus:{gate,multiple}|null, staked, returned, houseNet }
```
Tính bằng `RoundRules.Settle` (`Preview.Of`) trên tiền thật đang trên bàn của ván mới nhất. `sicbo-best` chọn như auto thua (`AutoLose.Worst`, hoà ⇒ RNG
mật mã), `bonus: null`. `dice` sai / thưởng không hợp luật ⇒ 400.

### 4.3 `POST sicbo-result` / `DELETE sicbo-result`
```
{ gn, pending: { dice, bonus, createdBy, createdAt, note } }   // 200
{ error: "disabled" }                                          // 409 — đăng ký đang mở (cổng lab)
{ error: "closed" }                                            // 409 — không có ván nào còn nhận cược quá 1 s (Q1)
{ error: "bad_request" }                                       // 400 — dice thiếu / ngoài 1..6, thưởng không trên một cửa THẮNG thuộc Đôi/Cặp số/Tổng, hệ số ngoài {2,5,10,88}, note > 500
{ cleared: bool }                                              // DELETE 200
```
Lỗi theo quy ước chung của host admin (`AdminHttp.Error`: `{error}`). Luật kiểm bằng `ResultOrder.Of` (một bản luật — C#).

### 4.4 `sicbo-period`
```
{ rolledUpDay,
  totals:  { plays, players, staked, returned, rounds, steered },          // plays: lượt người-ván; rounds/steered: ván có tiền thật, chỉ ngày chưa cuộn
  days:    [ { day, rolled, plays, players, staked, returned, rounds|null, steered|null } ],   // null ở ngày đã cuộn (ván đã nén)
  players: [ { playerId, username, name, effLabel, days, rounds, staked, returned, lastAt|null } ] }   // tối đa 300, lãi người chơi giảm dần
```
Nhà cái = `staked − returned`, chỉ ván đã quyết toán (ván huỷ-hoàn không đổi tiền). Người chơi = `kind <> 2`, như Trên Dưới. Khoảng tối đa 92 ngày.

### 4.5 `sicbo-day` (bản 2, V302 `game.sicbo_admin_day`)
```
{ since,                                                         // đầu ngày nghiệp vụ, admin tính bằng lịch (CLAUDE.md quy tắc 14)
  totals:  { rounds, voided, roundsWithBets, players, stake, returned, refunded, steered, setResults, autoLost, bonuses },
  faces:   [ { face: 1..6, count } ],                           // số lần mỗi mặt trên 3 xúc xắc của mọi ván đã quyết toán
  sums:    [ { total: 3..18, rounds } ],                         // chỉ tổng có ván
  types:   { tai, xiu, bao },                                    // như client: Bão là bộ ba, không là Tài/Xỉu
  bonuses: [ { rounds, multiple } ],                             // thưởng Thiềm Thừ đã ra theo hệ số (jsonb xếp khoá theo độ dài)
  players: [ { id, name, username, effLabel, rounds, wins, losses, stake, returned, refunded, lastAt } ],   // ≤ 200, cược giảm dần
  rounds:  [ { gn, dice|null, bonus|null, steered, lever, endedAt, voided, stake, returned, refunded, players } ] }   // ván có người cược, ≤ 500, gn tăng
```
Ván huỷ-hoàn: tiền về (`refunded`), không vào cược hay trả. Người = `kind <> 2`. Đọc qua chỉ mục `ix_sicbo_round_ended` (V016).

### 4.6 `sicbo-round/{gn}` (bản 2, V302 `game.sicbo_admin_round`)
```
{ round:   { gn, status, opensAt, bettingAt, closesAt, revealsAt, settlesAt|null, endsAt|null, closedAt|null, settledAt|null, voidedAt|null,
             dice|null, bonus|null, steered, lever, drawn|null },   // như §4.1: kết quả chỉ khi status 2/3, settles/ends chỉ khi đã khoá
  gates:   [ { gate, stake, players } ],                         // chỉ cửa có tiền thật
  players: [ Player ],
  levers:  [ Order không gn ] }                                  // mọi lệnh set của ván
```
Không có ván số đó ⇒ 404 `{error: "not_found"}`. Không bao giờ có `result_key`.

## 5. Từ chối và mã HTTP

| Khi | HTTP | Audit |
|---|---|---|
| chưa đăng nhập / không phải Super Admin / thiếu CSRF | 401 / 403 | — |
| `id` ≠ 407 | 404 | — |
| đăng ký mở | 409 `disabled` | `sicbo.result.set.refused` `reason: sign_up_open` |
| không ván nào nhận cược quá 1 s | 409 `closed` | `sicbo.result.set.refused` `reason: closed` |
| lệnh không hợp luật | 400 `bad_request` | — |
| đặt / huỷ thành công | 200 | `sicbo.result.set` / `sicbo.result.clear` |

## 6. Kiểm bằng client thật

`e2e/sicbo-local.mjs` (khuôn `xeng-local.mjs`: DB riêng trên cụm test, migrator thật, API + game host (đăng ký ĐÓNG) + worker, site https
cục bộ trước bản web của client) chạy `e2e/sicbo-steer-flow.mjs`: hai người chơi thật, A cược Đôi 6 1.000 + Tài 10.000, B Xỉu 10.000; trong lúc
nhận cược hàm `game.admin_set_sicbo_result` đặt 6-6-5 + Đôi 6 ×88. Với `E2E_ADMIN=1 E2E_FLOW=0` nó chạy `e2e/sicbo-admin.mjs`: trang admin thật
đặt/huỷ lệnh bằng chính nút của trang.
