# Hợp đồng — Chỉnh cầu Sicbo (gid 407): API trang admin + điều client thấy ở ván bị chỉnh
Ngày: 2026-11-06 · Trạng thái: 🟢 HIỆN HÀNH — bản đề xuất, **CHỜ chủ dự án duyệt** (làn `game/sicbo-admin`). Thiết kế: `THIET-KE-SICBO-ADMIN.md`.

> Can thiệp kết quả là tính năng hợp lệ của sandbox — `TINH-NANG-CHO-PHEP.md`. Tệp này chỉ nói **hình dạng**: dây client (không đổi)
> và API admin (mới). Dây Sicbo gốc: `HOP-DONG-SICBO.md`.

## Mục lục
1. Phạm vi
2. Dây client: ván bị chỉnh trông thế nào (không ô mới, không khung mới)
3. API admin
4. Hình dạng JSON
5. Từ chối và mã HTTP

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
| REST `history/getLastResult`, `history/getUserHistory` | `facesList`, `score`, `keyR`, `bonusResults`, `md5` | bốn ô đầu theo kết quả đã chỉnh; `md5` theo **Q4** (đề xuất: MD5 đã công bố) | `SicboRest.cs:254-269`, `:276-304` |

🔴 Hiện tại `md5` gửi đi được **tính lại** từ xúc xắc + khoá (`RoundDraw.Md5`, `RoundDraw.cs:33`; dùng ở `SicboNarration.cs:28`,
`SicboRest.cs:266`, `:298`), không đọc cột `md5`. Ván RNG thì hai số trùng (CHECK `V014_sicbo.sql:77-78`); ván bị chỉnh thì không — nên
mọi chỗ gửi `md5` chuyển sang đọc **cột đã lưu** (thiết kế §3.4). Phải kiểm bằng client thật (bước 1 của plan).

## 3. API admin

Gốc `/api/admin/games/{id}/…`, `id` chỉ nhận **407** (khác ⇒ 404). Đọc: Super Admin. Ghi: Super Admin + CSRF, mỗi lần ghi (kể cả bị từ chối)
một dòng `audit.event` cùng giao dịch. Giới hạn tần suất như các trang chỉnh cầu khác (`AdminHttp.AddressPolicy`).

| Lệnh | Việc | Trả |
|---|---|---|
| `GET sicbo-table` | bảng của ván mới nhất + lịch sử + lệnh chờ | §4.1 |
| `GET sicbo-preview?dice=a,b,c[&gate=g&multiple=m]` | "ra bộ này (+ thưởng này) thì nhà cái lời/lỗ bao nhiêu" trên tiền thật đang trên bàn | §4.2 |
| `GET sicbo-best` | "Nhà lời nhất": bộ xúc xắc auto thua sẽ chọn lúc này (không thưởng) | §4.2 |
| `POST sicbo-result` `{dice:[a,b,c], bonus:{gate,multiple}\|null, note?}` | đặt kết quả cho **ván đang nhận cược** (Q1) — thay lệnh đang chờ | §4.3 |
| `DELETE sicbo-result` | huỷ lệnh đang chờ | `{cleared: bool}` |
| `GET sicbo-period?from=YYYY-MM-DD&to=YYYY-MM-DD` | lãi lỗ nhà cái theo ngày nghiệp vụ (`Asia/Ho_Chi_Minh`) | §4.4 |
| `GET/POST auto-lose` (có sẵn, `AdminGameEndpoints.cs:26`) | thanh % | không đổi |

## 4. Hình dạng JSON

Tiền là **xu nguyên** (không /100 như dây client). Mặt xúc xắc 1..6; cửa 1..52 theo `Games.Sicbo.Gates` (= `Config3979.ts:420-473`).

### 4.1 `sicbo-table`
```
{ now, open: bool, autoLosePercent: 0..100,
  round: { gn, status: 1|2|3|4|5, opensAt, bettingAt, closesAt, revealsAt, settlesAt, endsAt,
           dice: [a,b,c]|null, bonus: {gate,multiple}|null,      // chỉ khi status 2/3 (đã khoá) — trước đó KHÔNG có trong câu trả lời
           steered: bool, lever: "set"|"auto"|null, drawn: {dice, bonus}|null,   // drawn: kết quả RNG lúc mở của ván bị chỉnh, chỉ sau khoá
           players, staked, houseNet|null },                    // houseNet: sau khoá, trên kết quả đã lưu
  gates:   [ { gate, name, rate, stake, players } ],            // 52 dòng, tiền thật (bàn ảo không ghi DB)
  bettors: [ { id, username, name, effLabel, balance, pnl, ip, stake, returned|null, gates:[{gate,stake}] } ],
  combos:  [ { dice:[a,b,c], total, type: 3|4|11, houseNet } ], // 56 bộ không thứ tự, không thưởng, trên tiền thật đang có
  bestNet,                                                      // max houseNet của combos
  history: [ { gn, dice, total, type, bonus, staked, returned, houseNet, steered, lever, drawn } ],   // N ván đã quyết toán, mới trước
  pending: { gn, dice, bonus, createdBy, createdAt, note } | null,
  lastCancelled: { gn, reason, at } | null }
```
`type` như client: 3 Tài, 4 Xỉu, 11 Bão (`SicboNarration.ResultType`). `rate` là "1 ăn N" trên dây (`Paytable.ListedReturn`).

### 4.2 `sicbo-preview` / `sicbo-best`
```
{ dice:[a,b,c], total, type, winning:[gate…], bonus:{gate,multiple}|null, staked, returned, houseNet }
```
Tính bằng `RoundRules.Settle` trên tiền thật đang trên bàn (một bản luật — C#). `sicbo-best` chọn như auto thua (`AutoLose.Worst`, hoà ⇒
RNG mật mã), `bonus: null`.

### 4.3 `POST sicbo-result`
```
{ result: "ok", gn, pending }                    // 200
{ result: "disabled" }                           // 409 — đăng ký đang mở (cổng lab)
{ result: "closed" }                             // 409 — không có ván nào còn nhận cược quá 1 s (Q1)
```
`dice` thiếu / ngoài 1..6, thưởng không nằm trên một cửa **thắng** của bộ đó thuộc Đôi / Cặp số / Tổng, hệ số ngoài {2,5,10,88} ⇒ **400**
(luật thuần kiểm, `THIET-KE-SICBO-ADMIN.md` §3.2).

### 4.4 `sicbo-period`
```
{ rolledUpDay,
  totals:  { rounds, players, staked, returned, steered },
  days:    [ { day, rolled, rounds, players, staked, returned, steered|null } ],   // steered null ở ngày đã cuộn (ván đã nén)
  players: [ { playerId, username, name, effLabel, days, rounds, staked, returned, lastAt|null } ] }   // tối đa 300, lãi người chơi giảm dần
```
Nhà cái = `staked − returned`. Người chơi = mọi tài khoản không phải bot (`kind <> 2`), như Trên Dưới (`V184_trenduoi_admin_board.sql:169-260`).

## 5. Từ chối và mã HTTP

| Khi | HTTP | Audit |
|---|---|---|
| chưa đăng nhập / không phải Super Admin / thiếu CSRF | 401 / 403 | — |
| `id` ≠ 407 | 404 | — |
| đăng ký mở | 409 `disabled` | `sicbo.result.set.refused` `reason: sign_up_open` |
| không ván nào nhận cược quá 1 s | 409 `closed` | `sicbo.result.set.refused` `reason: closed` |
| lệnh không hợp luật | 400 | — |
| đặt / huỷ thành công | 200 | `sicbo.result.set` / `sicbo.result.clear` |
