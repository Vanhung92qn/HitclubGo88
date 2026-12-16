# Thiết kế — Keno (họ game) · bản cc30 (gid 415), đi hết đường tiền

> 🗄️ **[LƯU-TRỮ — Keno 415 bỏ ở gói 2D, 2026-12-17; mã của nó không còn.]** Giữ vì Keno 2415 (`../cong/go88/HOP-DONG-KENO.md`) dẫn về
> đây cho phần làm như 415: RNG lúc khoá và thứ tự đòn bẩy (§0), nhịp (§4.2), huỷ-hoàn và khôi phục (§4.7); và vì hai đường REST
> dùng chung của cc30 (§3.1b) còn chạy cho tới khi dây cc30 bỏ.

Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-05** (§10, "duyệt theo đề xuất"); thiết kế server của họ Keno và plan làm. Hợp đồng dây: `HOP-DONG-KENO.md` (viết tắt HK).

## Mục lục
0. Tóm tắt · 1. Phạm vi · 2. Họ game và bản · 3. Kiến trúc · 4. Thiết kế chi tiết · 5. Vá client · 6. Kiểm chứng ·
7. Lộ trình (các bước, tiêu chí verify) · 8. Rủi ro · 9. Đụng tệp dùng chung · 10. Câu hỏi chờ chủ dự án

---

## 0. Tóm tắt

Keno là **game nhà cái loại 1** (`THIET-KE-BOT-CHUNG.md` §3): một bàn chung 7 ghế, nhà cái trả theo tỷ lệ cố định. Mỗi ván rút **10 bi trong 40**. Người
chơi cược **20 cửa phụ** theo tổng điểm / vị trí bi (Tài Xỉu, Chẵn Lẻ, Ngũ hành, Trên Dưới, Rồng Hổ…) và mua **vé tự chọn 2–8 số**, trả theo số bi trúng.
Vé 6 số trúng 6 và vé 8 số trúng 8 ăn **hai hũ JACKPOT 6 / JACKPOT 8**. Client cùng khung cc-common với Sicbo, Baccarat, Roulette ⇒ cắm bằng một
`ICc30Game` mới, cổng socket `Games/Cc30` không sửa dòng nào.

Sáu quyết định:

1. **Luật đúng ảnh luật client** (HK §8); "1:N" = trả N lần **gồm vốn** như Sicbo; vé trả `cược × hệ số`; mọi số tiền nguyên, không phép chia có dư.
2. **Kết quả rút lúc KHOÁ** bằng RNG mật mã (client không có MD5). Set kết quả > (nổ hũ) > auto thua > RNG, áp ngay trong giao dịch khoá. 🔴 Bi chỉ lên dây ở
   `pse` đầu pha 3; không khung, không REST nào nói trước.
3. **Năm pha** 0 → 1 → 2 → 3 → 4 (có pha 3, khác Roulette); quyết toán đầu pha 4, `pfe` sau `COMMIT`, ví báo sau khung.
4. 🔴 **Mua vé là đường tiền mới** (`bet-number-request`, HK §3.2): một giao dịch sổ cái mỗi lệnh (mọi vé trong lệnh được hết hoặc mất hết), vé bất biến,
   khoá `(ván, người, index)`, đi chung hàng với cược cửa phụ của `KenoBetWriter` cho đúng thứ tự.
5. **Ba chỗ dây phải chiều client** (HK §3.1, §4.4, §7.3–7.4): không từ chối theo `remains`; mỗi lệnh một `cbr`; hai đường REST trùng Roulette
   (`history/getStatisticHistoryFull`, `jackpothistory/rng`) ⇒ một bộ định tuyến chung theo `gameId`/`serviceId` trong `Games/Cc30/Cc30Rest.cs` — **chạm
   `Games/Cc30` và Roulette** (§3.1b), chứng minh Roulette không đổi hành vi.
6. **Thứ tự:** lõi tiền + game → set kết quả + auto thua + trang admin → bàn ảo + chat + top ảo (nếu duyệt, Q6) → hũ JP6/JP8 (nếu duyệt, Q4).

## 1. Phạm vi

**Trong:** bàn 415 chơi đầu–cuối với client thật: vào bàn, cược 20 cửa, mua vé (chọn tay, ngẫu nhiên, mua lại ×1/×2, lưu bộ số), quyết toán, ví cc30 và `310`
sảnh, nối lại (`glt`/`mst`), 7 ghế, chat, lịch sử cược, thống kê 3 khối + cầu, top thắng ngày, danh sách người chơi, bộ số đã lưu; công tắc (đóng sẵn); đối
soát; huỷ-hoàn khi server chết; nén P7b + "lịch sử chơi" sảnh; set kết quả + auto thua + trang admin "Chỉnh cầu → Keno".

**Trong, nếu duyệt (§10):** bàn ảo + bot chat + vinh danh ảo (khuôn Roulette); hũ JP6/JP8.

**Ngoài:** đo bản live, gộp main, deploy, mở công tắc, phát hành client (lead làm). Không đổi hành vi Sicbo, Baccarat, Roulette.

## 2. Họ game và bản (CLAUDE.md §2)

Client chỉ có **một** bundle Keno (`cc30-keno-3995`) ⇒ mã tạm ở tầng họ: luật `Games.Keno`, host `Platform.GameHost/Games/Keno/`, bảng `game.keno_*` có
`game_id`. Tầng họ không ghi cứng gid (bộ lưu nhận gid làm tham số). Bản thứ hai tới thì tách thư mục con trong cùng đợt.

## 3. Kiến trúc

```
                     PostgreSQL — sự thật duy nhất
  game.lease(415) · game.game_switch(415) · game.keno_round · _bet · _ticket · _round_gate · _round_player · _saved_set · ledger.*
     ▲ chuyển pha có điều kiện   ▲ lô cược cửa phụ (1 giao dịch / lô)   ▲ mua vé (1 giao dịch / lệnh)   ▲ đọc 4 lần/s
  ┌──┴──── gamehost giữ quyền lái 415 ──┴──────────────────┴────────────────────────┐   ┌─── gamehost khác ───┐
  │ KenoDriver: mở · khoá (rút 10 bi + cần gạt) · quyết toán · huỷ                    │   │ KenoBetWriter       │
  │ KenoBetWriter (cược + vé, một hàng) · KenoNarrator (tsu/tbr/psu/pse/pfe)         │   │ KenoNarrator        │
  │ Cc30Gateway (không đổi) ──► Sicbo 3979 │ Baccarat 3971 │ Roulette 3959 │ Keno 3995 │   └─────────────────────┘
  └──────────────────────────────────────────────────────────────────────────────────┘
     sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 (sảnh) + wallet-updated (cc30)
```

### 3.1 Cắm (như `RouletteHosting.cs`)

- `KenoHosting.AddKeno` đăng ký store, driver (drain participant), writer, narrator, room, `KenoGame : ICc30Game` (dịch vụ `"3995"`), `ICc30History`
  (`ktrng_3995`; `getLastResult` trả rỗng — Keno không gọi).
- `KenoRest.MapKenoRest`: `action/3995/getTopWinnersInfo`, `action/3995/getTablePlayers`, `action/3995/getSaveNumbers`.
- `Program.cs` thêm 3 dòng (sau Roulette, trước `AddCc30`). Kiểm khởi động có sẵn bắt trùng `ServiceId` / `gameId`.
- Socket: `git diff --stat origin/main -- …/Games/Cc30/Cc30Session.cs …/Cc30Sockets.cs …/Cc30Bus.cs …/Games/Sicbo …/Games/Baccarat` **rỗng**;
  `SicboGatewayTests`, `BaccaratGatewayTests`, `RouletteGatewayTests` xanh không sửa.

### 3.1b 🔴 Hai đường REST trùng Roulette — đụng `Games/Cc30` + Roulette (cần duyệt, Q9)

Keno gọi `GET history/getStatisticHistoryFull` (tham số `gameId=ktrng_3995`) và `GET jackpothistory/rng` (`serviceId=ktrng_3995`) — đúng hai đường Roulette đang
ánh xạ cứng, không đọc tham số (`RouletteRest.cs:67, 70, 78-85, 109-115`). ASP.NET không cho hai endpoint cùng đường + phương thức (lỗi "ambiguous" lúc gọi) ⇒
**không có cách cắm Keno mà không đụng chỗ này.**

Cách làm đề xuất (khuôn `getUserHistory` đang có ở `Cc30Rest.cs:87-116`):
- `Cc30Rest` ánh xạ hai đường **một lần**, định tuyến theo `gameId` (thống kê) / `serviceId` (lịch sử hũ) tới hai giao diện mới `ICc30Statistics { GameId }`,
  `ICc30JackpotHistory { ServiceId }`; id lạ ⇒ thân rỗng hợp lệ (`{"data":{}}` / `{"total":0,"data":[]}`). Kiểm khởi động bắt id trùng.
- Roulette chuyển hai handler sang hai giao diện: **thân handler giữ nguyên chữ**, chỉ đổi chỗ đăng ký; thống kê vẫn không đòi token như hôm nay.
- Chứng minh Roulette không đổi: client Roulette luôn gửi `gameId=ktrng_3959` / `serviceId=ktrng_3959` (HR §7, đọc lại `PopupAnalytic3959.ts:135-155`,
  `PopupJackpotHistory3959.ts:128-148` khi làm); bài REST Roulette có sẵn xanh không sửa; bài mới: hai game cùng host, mỗi `gameId`/`serviceId` tới đúng game,
  id lạ rỗng; đột biến: định tuyến ngược ⇒ đỏ.
- Phối hợp đợt 6: Xèng (3985), Xì Hoàng Gia (3966) có thể cần cùng đường (lịch sử hũ dùng `API_URL.JP_HISTORY` chung). Làn nào gộp trước dựng bộ định tuyến, làn
  sau chỉ thêm một dòng đăng ký — báo lead khi bàn giao.

**Đã làm (bước E, 2026-11-06)** — khác chữ đề xuất ở một chỗ, cùng ý: thay hai giao diện DI bằng **bảng đăng ký `Cc30SharedRoutes`** (`Cc30Rest.cs`):
`Cc30Rest.MapCc30Rest` ánh xạ hai đường một lần; mỗi game gọi `shared.Statistics(id, handler)` / `shared.JackpotHistory(id, handler)` ngay trong `Map…Rest` của nó
— nhờ vậy handler Roulette (`StatisticAsync`, `JackpotHistoryAsync`) giữ nguyên chữ **và chỗ ở**, `RouletteRest` chỉ đổi 2 dòng `app.MapGet(...)` thành 2 dòng đăng
ký. Mỗi handler tự quyết token (thống kê Roulette vẫn không đòi). Id trùng ⇒ ném lỗi lúc khởi động. Bằng chứng: 3 bài REST Roulette có sẵn (không sửa) xanh qua bộ
định tuyến; `KenoGatewayTests.The_shared_paths_answer_each_game_by_its_id` (lịch sử hũ: Roulette không token ⇒ 401 như cũ, Keno ⇒ 200 rỗng; thống kê Roulette có
`statistic`, id lạ ⇒ `{"data":{}}`); đột biến tra thống kê theo `serviceId` ⇒ đỏ. Làn sau (Xèng, Xì Hoàng Gia) chỉ thêm một dòng đăng ký.

### 3.2 Mã

- `Games.Keno` (thuần): `Ball`, `Draw` (10 bi theo thứ tự rút; tổng, số bi 1..20; rút từ `IRandomSource`), `Gate` + `GateKind` (20 cửa, khoá client), `Paytable`
  (tỷ lệ cửa, bảng trả vé — phần trăm nguyên), `Ticket`, `Hits`, `RoundRules.Settle` (vị thế, `HouseNet`), `BetAdmission` (cửa phụ), `TicketAdmission` (vé),
  `SureWins` (bi làm cửa nào chắc thắng), `RoundSchedule`, `Levers` (`AutoLose.Strikes`, `AutoLose.Worst` trên N bảng ứng viên, kiểm trúng hũ),
  `RoundStatistics` (3 khối, nóng/lạnh, hạng màu 40 bi, tỷ lệ theo cửa, cầu), `TicketBoard` (ô soi số `hn`).
- `Platform.Protocol/Keno/`: `KenoFrames`, `KenoRestBodies`, `KenoWire`.
- `Platform.Infrastructure/Games/Keno/`: `KenoRoundStore` (mở / khoá / quyết toán / huỷ / lô cược / mua vé), `KenoHistoryStore` (lịch sử, top, thống kê, bộ số),
  `KenoRecords`; `Reconciliation/LedgerReconciler.Keno.cs`.
- `Platform.GameHost/Games/Keno/`: `KenoDriver`, `KenoBetWriter`, `KenoNarrator`, `KenoNarration`, `KenoRoom`, `KenoSession`, `KenoRest`, `KenoHosting`,
  `KenoOptions`, `KenoMetrics`.
- `Games.Keno` được `Platform.Infrastructure` tham chiếu (như Roulette) ⇒ thêm dòng `COPY` trong `backend/Dockerfile`, `Platform.slnx`, `DependencyRulesTests`.

Khuôn Roulette/Baccarat đã qua nhiều vòng vá trên production ⇒ chép khuôn, không phát minh lại; chỗ khác ghi rõ dưới đây.

## 4. Thiết kế chi tiết

### 4.1 Luật, tham số (đề xuất — §10)

**Cửa phụ** (`gr`, "1:N" gồm vốn; cửa cùng một dòng của bảng luật client phải cùng số — HK §8.2):

| Cửa | Id | P(thắng) | N đề xuất | Hoàn trả | Trần mỗi người mỗi cửa (`mxa`) | Trả tối đa một cược |
|---|---|---|---|---|---|---|
| Tài / Xỉu | 1 / 2 | 49,39 % | 1,95 | 96,31 % | 1 tỷ | 1,95 tỷ |
| Chẵn / Lẻ | 10 / 11 | 50,00 % | 1,95 | 97,50 % | 1 tỷ | 1,95 tỷ |
| Lẻ Tài / Lẻ Xỉu | 17 / 19 | 24,39 % | 3,95 | 96,33 % | 500 tr | 1,98 tỷ |
| Chẵn Tài / Chẵn Xỉu | 18 / 20 | 25,00 % | 3,85 | 96,25 % | 500 tr | 1,93 tỷ |
| Điểm 205 | 3 | 1,23 % | 78 | 95,60 % | 20 tr | 1,56 tỷ |
| Rồng / Hổ (chung dòng) | 4 / 5 | 43,72 % / 46,08 % | 2,1 | 91,81 % / 96,76 % | 900 tr | 1,89 tỷ |
| Hòa | 6 | 10,21 % | 9,4 | 95,94 % | 200 tr | 1,88 tỷ |
| Trên / Dưới | 7 / 8 | 35,82 % | 2,7 | 96,72 % | 700 tr | 1,89 tỷ |
| Giữa | 9 | 28,36 % | 3,4 | 96,41 % | 500 tr | 1,70 tỷ |
| Kim / Thổ | 12 / 16 | 9,91 % | 9,7 | 96,16 % | 200 tr | 1,94 tỷ |
| Mộc / Hỏa | 13 / 15 | 19,60 % | 4,9 | 96,04 % | 400 tr | 1,96 tỷ |
| Thủy | 14 | 40,97 % | 2,35 | 96,29 % | 800 tr | 1,88 tỷ |

- Mục tiêu ~96 % mọi cửa. Rồng và Hổ chung một dòng trong bảng luật client nhưng khác xác suất ⇒ cùng N thì Rồng thấp hơn (đổi được: Q1).
- `gr` = `"1|1:1.95,2|1:1.95,3|1:78,4|1:2.1,5|1:2.1,6|1:9.4,7|1:2.7,8|1:2.7,9|1:3.4,10|1:1.95,11|1:1.95,12|1:9.7,13|1:4.9,14|1:2.35,15|1:4.9,16|1:9.7,17|1:3.95,18|1:3.85,19|1:3.95,20|1:3.85"`.
- Lưu trong mã dạng **phần trăm nguyên** (195, 7800…): trả = cược × N% / 100; cược bội 1.000 ⇒ luôn nguyên; `RoundRules` **khẳng định** phần dư 0 (ném lỗi).

**Vé** (`er`, hệ số gồm vốn; đúng 18 mức của client — HK §8.3; giữ mẫu **5 trúng 5 = ×400** của ảnh luật):

| Mua | Trúng → hệ số | Hoàn trả (không tính hũ) | P(có tiền) |
|---|---|---|---|
| 2 | 2 → ×16,5 | 95,19 % | 5,77 % |
| 3 | 3 → ×45 · 2 → ×3 | 95,65 % | 14,88 % |
| 4 | 4 → ×120 · 3 → ×9 · 2 → ×1,5 | 95,16 % | 25,59 % |
| 5 | 5 → ×400 · 4 → ×35 · 3 → ×6 | 96,43 % | 8,93 % |
| 6 | **6 → hũ JP6** · 5 → ×200 · 4 → ×23 | 94,13 % | 2,58 % |
| 7 | 7 → ×2.000 · 6 → ×200 · 5 → ×30 · 4 → ×15 | 94,28 % | 5,20 % |
| 8 | **8 → hũ JP8** · 7 → ×2.000 · 6 → ×300 · 5 → ×38 | 95,55 % | 1,45 % |

- `er` = `"2|2:16.5,3|2:3;3:45,4|2:1.5;3:9;4:120,5|3:6;4:35;5:400,6|4:23;5:200,7|4:15;5:30;6:200;7:2000,8|5:38;6:300;7:2000"`.
- Tiền vé: tối thiểu **10.000**, bội 1.000; nấc `ron` = `"10,50,100,500,1000"` (ảnh luật: +10K +50K +100K +500K +1M).
- Trần vé `mxa["21"]` = **10 tr** cho tổng các vé cùng bộ số ⇒ trả tối đa một bộ 20 tỷ (×2.000) — vẫn ≪ 2^53 − 1. Client mặc định 20 tr nếu thiếu.
- Tối đa **100 vé** mỗi người mỗi ván, **100 vé** một lệnh (mua lại gửi cả ván trước một lệnh) [ĐỀ XUẤT: chặn khung `bn` phình vô hạn; ảnh luật ghi "không giới hạn"].
- Phỉnh cửa phụ `rob` = `"1,5,10,50,100,500,1000,5000,10000,50000"` (= mặc định client, CFG:48); cược tối thiểu 1.000, bội 1.000.
- Không phế. Cho cược đồng thời cửa đối nhau (client không cấm).

### 4.2 Lịch một ván (đồng hồ DB)

```
opens_at=T ─ pha 0 Start 5 s ─▶ T+5 ─ pha 1 Betting 35 s ─▶ T+40 khoá (rút 10 bi + cần gạt)
  ─ pha 2 End_Betting 3 s ─▶ T+43 lộ: pse ─ pha 3 Show_Result 22 s ─▶ T+65 quyết toán + pfe ─ pha 4 Finish 8 s ─▶ T+73 ván sau
```
- Pha 3 ≥ 21 s để hoạt cảnh trọn (HK §6) + 1 s dư; pha 4 ≥ 4,25 s hành động + ví. Client tự dừng cược trước 1 s ⇒ dùng được 34 s. Chu kỳ 73 s.
- Server nhận cược và mua vé tới `closes_at` (= `nt` pha 1).
- Mọi mốc lưu trong dòng ván lúc mở; pha là hàm của đồng hồ DB; hai lần ghi chuyển pha (khoá, quyết toán). Ván có hũ nổ (bước I) dài thêm 6 s pha 4
  (màn hũ, FS:49-61) — `ends_at` khi đó chỉ được ghi lúc khoá.

### 4.3 Lược đồ (`V240_keno.sql`, nén `V241_keno_compaction.sql`, admin `V242_keno_admin_table.sql`, hũ `V243` nếu duyệt; EF `20261106030000_Keno` trở đi)

Khuôn `V190_roulette.sql`; khác:

| Bảng | Cột và ràng buộc |
|---|---|
| `game.keno_round` | `id` identity, `game_id`, `gn`, `status` 1 mở · 2 đã khoá · 3 đã quyết toán · 4 đã huỷ · 5 đang huỷ, lịch `opens < betting < closes < reveals < settles < ends`, `balls smallint[]` (NULL khi chưa khoá; đúng 10 số **khác nhau** 1..40 theo thứ tự rút), `steered`, `closed_at`, `settled_at`, `voided_at`. CHECK: `balls` có ⇔ `status IN (2, 3)`. Trigger chỉ khẳng định: `balls`, `steered` chỉ ghi ở 1→2, sau đó bất biến; chuyển 1→2→3, 1→5→4. `UNIQUE(game_id, gn)`; một ván sống mỗi game (chỉ mục từng phần) |
| `game.keno_round_player` | `(round_id, player_id)`, `stake` (cửa phụ + vé), `returned` (ghi một lần lúc quyết toán) — khuôn Roulette bỏ `cancelled`; chỉ tăng khi ván mở |
| `game.keno_round_gate` | `(round_id, gate)`, `gate` 1..20, `stake` (`tbd`) |
| `game.keno_bet` | cược cửa phụ, khuôn `roulette_bet` bỏ `cancelled_by`: `request_id`, `idx`, `gate` 1..20, `amount` bội 1.000; `UNIQUE(round_id, player_id, idx, gate)`, `UNIQUE(request_id, gate)`; chỉ chèn khi ván mở |
| 🔴 `game.keno_ticket` (mới) | `id`, `request_id uuid`, `round_id`, `player_id`, `login_id`, `ticket_index int ≥ 1`, `numbers smallint[]` (2..8 số khác nhau 1..40, **tăng dần**), `amount` ≥ 10.000 bội 1.000, `command_id text`, `bought_at`. `UNIQUE(round_id, player_id, ticket_index)`. Chỉ chèn khi ván mở và trước `closes_at` (trigger khẳng định), không bao giờ đổi |
| `game.keno_saved_set` (mới) | `(player_id, numbers)` khoá chính, `saved_at`. Không tiền; không xoá: đọc 20 bộ mới nhất |
| `game.keno_result_override` | `balls smallint[]` (10 số khác nhau), `status` 1 chờ · 2 đã áp · 3 huỷ, `reason`, `created_by`, `applied_round_id` (khuôn V190). Một dòng chờ mỗi game |
| `ledger.account_kind` | `(64, 'keno_round_escrow', false, false)` |
| `game.lease`, `game.game_switch` | dòng 415; switch chèn **ĐÓNG** |

`AccountKind.KenoRoundEscrow = 64`, `LedgerReferenceKind.KenoRound = 21`. Quyền `platform_app` theo cột, không `DELETE`. Hàm `SECURITY DEFINER` (bảng admin) thuộc
vai trò NOLOGIN `admin_board_reader` (V140). Trước khi tạo migration: so dấu với `origin/main` (cao nhất hiện `20261105160000_AviatorJackpot`).

### 4.4 Đường tiền (CLAUDE.md §3)

| Bước | `TransactionKind` | Bút toán | Khoá chống trùng |
|---|---|---|---|
| Lô cược cửa phụ | `Bet` | −stake mỗi `player_main`, +Σ vào `keno_round_escrow(round)` | `kn:bet:{round}:{batch}` |
| 🔴 Mua vé (một lệnh) | `Bet` | `player_main` −Σ tiền vé; escrow +Σ | `kn:ticket:{request_id}` |
| Quyết toán | `Settle` | escrow −Σstake; `player_main` +returned; `house_capital` ±(Σstake − Σreturned) | `kn:settle:{round}` |
| Huỷ-hoàn ván | `VoidRefund` | escrow −Σstake; `player_main` +stake | `kn:void:{round}` |

- Tham chiếu mọi giao dịch: `(KenoRound, round.id)`. Không cần `TransactionKind` mới (`ledger.compact_rounds` nhận 20, 21, 22).
- `returned` mỗi người = Σ cửa phụ thắng `stake × N% / 100` + Σ vé `stake × hệ số% / 100` theo số trúng, tính lại bằng `RoundRules` từ **`balls` đã lưu** + cược + vé.
- Quyết toán: câu đầu `UPDATE … SET status = 3 WHERE id = $1 AND status = 2` (quy tắc 18); escrow đọc dưới khoá phải = Σ cược + Σ vé, lệch ⇒ ném lỗi; khoá
  `account_id` tăng dần; tiền về ví đầu pha 4.
- Lỗi ba loại, "không rõ" gửi lại cùng khoá, outbox cùng giao dịch, sau `COMMIT` không làm gì có thể ném: dùng nguyên `PostgresLedger.PostWithinLockedAsync` như
  `RouletteRoundStore`.

### 4.5 Cược cửa phụ

Nguyên khuôn `RouletteRoundStore.PostBetBatchAsync` / `BaccaratRoundStore` (`betAmount` là TỔNG, thu phần chênh, khoá (người, gn, idx), bản sao gửi lại, trả lời sau
`COMMIT`). Khác (HK §3.1, §4.4):
- 🔴 **Không** quy tắc `NamesARefusedRequest`: `remains` của Keno gồm mọi idx của ván (client không bao giờ xoá), áp quy tắc sẽ khoá cửa phụ cả ván sau một lần
  bị từ chối. `remains` chỉ ghi log. Cuộc đua còn lại (lệnh dựng trước khi client nhận `ep` của lệnh trước) không lệch tiền: lệnh sau mang tổng lớn hơn nên thường
  bị từ chối cùng lý do; nếu được nhận, `pbd` trong `cbr` là sự thật và client lấy theo nó — chỉ có thể lệch hoạt cảnh phỉnh. Test riêng ghim điều này.
- Mục `type` bắt đầu `ticket_` ⇒ bỏ qua (HK §3.1), xử phần còn lại; không còn gì ⇒ trả `cbr` trạng thái hiện tại.
- 🔴 **Mỗi lệnh một `cbr`**, `cId` = đúng commandId của lệnh (writer gom lô DB như Baccarat nhưng trả lời từng lệnh, `v` tăng ngặt). Mỗi `cbr` mang cả `pbd`, `bn`,
  `ttb`, `idx`.
- Cửa 1..20 (cửa 21 không cược được), trần §4.1, bội 1.000.

### 4.6 🔴 Mua vé

**`KenoRoundStore.BuyTicketsAsync(TicketOrder{RequestId, RoundId, PlayerId, LoginId, CommandId, Tickets[{Index, Numbers, Amount, Save}]})`**, MỘT giao dịch qua
`PostWithinLockedAsync` (khoá ví chính + escrow, tăng dần):
1. **Phát lại:** mọi `(round, player, index)` của lệnh đã có với đúng bộ số và đúng tiền ⇒ trả lời như đã nhận, không chuyển tiền (client gửi lại cùng commandId;
   writer gửi lại cùng `request_id` khi kết quả không rõ). Có index đã có mà khác nội dung, hoặc chỉ một phần đã có ⇒ `Refused(TicketTaken)`, chưa ghi gì.
2. `SELECT … FROM keno_round WHERE id = $1 FOR SHARE` — cùng khoá lô cược. Phải `status = 1` và `clock_timestamp() < closes_at`, không ⇒ `Refused(BettingClosed)`.
3. Login còn sống và đúng người (như lô cược) ⇒ không thì `SessionEnded`.
4. `TicketAdmission` (thuần): 2..8 số khác nhau trong 1..40 (nhận số nguyên **hoặc** chuỗi số — client gửi số khi chọn tay, chuỗi khi mua lại), chuẩn hoá tăng dần;
   tiền ≥ 10.000, bội 1.000; index ≥ 1, không trùng trong lệnh; ≤ 100 vé mỗi người mỗi ván; **trần cùng bộ số**: Σ(vé đã có cùng bộ + vé trong lệnh cùng bộ) ≤
   `mxa["21"]` (đúng phép tính của client, GBM:131-148).
5. Số dư đọc **dưới khoá** ≥ Σ tiền ⇒ không thì `InsufficientFunds`.
6. `INSERT keno_ticket`; `round_player.stake += Σ`; bút toán `player_main −Σ`, escrow `+Σ`; vé có `save` ⇒ ghi `keno_saved_set`
   (`ON CONFLICT (player_id, numbers) DO UPDATE SET saved_at`; không tiền, cùng giao dịch cho gọn).

Trả lời **sau** `COMMIT`: `cbr` (hàng người có `bn` đủ vé của ván) hoặc `ep 0031` (cả lệnh). Không có câu trả lời chắc chắn ⇒ không trả gì; client hết 3 s, vào
Panic_Mode, `glt` đọc DB (quy tắc 19).

**Vì sao đua không mất tiền:** mua vé ↔ khoá ván: khoá dùng `FOR UPDATE` trên dòng ván, chờ mọi `FOR SHARE`, không `FOR SHARE` nào theo sau được nữa (như lô cược
và huỷ cược của Roulette) ⇒ vé `COMMIT` trước thì khoá thấy vé, khoá trước thì vé bị từ chối và không chuyển gì; trigger "chỉ chèn khi ván mở" là chốt thứ hai ở DB.
Mua ↔ mua (hai socket cùng người, cùng index): `UNIQUE(round, player, index)` + khoá ví xếp hàng ⇒ một bên nhận, bên kia `TicketTaken`. Mua ↔ lô cược: cùng khoá ví.

Hai tab của một người đánh index độc lập ⇒ có thể trùng index khác bộ số ⇒ tab sau bị từ chối (rõ ràng, không lệch tiền). Ghi vào hướng dẫn thử.

### 4.7 Người lái, khôi phục, xả

`KenoDriver` chép `RouletteDriver` (lease 10 s / gia hạn 2 s / tự rào 6 s), `game_id` truyền vào. Ghi DB: **mở** (lịch, chưa có bi), **khoá** (1→2 lúc
`closes_at`: rút bi + cần gạt trong giao dịch khoá), **quyết toán** (2→3 lúc `settles_at`), **huỷ** (1→5→4). Sống lại trước giờ khoá ⇒ chạy tiếp; lỡ giờ khoá ⇒
huỷ-hoàn; ván đã khoá luôn được quyết toán. `SIGTERM`: kết thúc hoặc huỷ-hoàn ván dở. Lỗi DB tạm (`DatabaseWork.IsTransient`) ⇒ **Warning**, không Error.

**Rút bi lúc khoá** (trong giao dịch, sau câu khoá — đọc cược + vé sau khi mọi lô/lệnh đang giữ ván đã xong):
1. Lệnh set đang chờ (`FOR UPDATE SKIP LOCKED`) ⇒ 10 bi của lệnh, thứ tự rơi xáo bằng RNG; `steered`.
2. (Bước I, nếu duyệt) lệnh nổ hũ.
3. Auto thua: đọc `game.result_control` trong giao dịch; `Strikes(%, roll)` trúng ⇒ `AutoLose.Worst`: **N = 2.000** bảng ứng viên rút như RNG, lấy bảng `HouseNet` lớn
   nhất trên cược + vé thật (khuôn `Games.LoDe/AutoLose.cs`: không gian C(40,10) ≈ 848 triệu, không quét hết). Đọc lỗi ⇒ RNG (quy tắc 16). Lab-gate: đăng ký mở ⇒ RNG.
4. RNG mật mã: 10 bi khác nhau đều trên 40 (Fisher–Yates từng phần trên `IRandomSource`).
- 🔴 **Hũ chưa chạy ⇒ không ván nào nổ:** bảng rút (bước 3, 4) làm một vé 6 số trúng 6 hay vé 8 số trúng 8 ⇒ rút lại (P ≈ 5,5·10⁻⁵ mỗi vé 6 — không đo được trên
  phân bố). Lệnh set làm trúng hũ ⇒ lệnh bị huỷ có lý do (`HitsAJackpot`: "dùng nút nổ hũ"), dùng RNG. 10.000 lần không tránh được (không thể xảy ra trên thực tế)
  ⇒ huỷ-hoàn ván (phanh hỏng thì đóng). Khi bước I chạy, quy tắc này đổi theo Q4.

### 4.8 Người kể

Khuôn `RouletteNarrator`, đọc ván 4 lần/s: `tsu` mỗi lần đổi pha; `tbr` ~0,4 s khi tổng đổi (mang `hn`, `ja`); `psu` khi ghế đổi; `pse` riêng đầu pha 3; `pfe` riêng đầu
pha 4 **sau COMMIT quyết toán**. Lỗi bước ⇒ Warning.
- `tsu` pha 0 mang `hc`, `rh`, `lhr`, `lrb`, `hn`, `ja` (+ `gr`, `er`, `mxa` — client chỉ áp khi đổi).
- 🔴 **Bi không rời DB trước pha 3:** bộ dựng khung chỉ nhận bản ghi đã tới `reveals_at` cho `br`/`bnw`/`nwr`/`jpd`/`sw`/`lbr` (test "không lộ sớm" ở `nlr`, `mst`, `tsu`,
  `tbr`, `cbr` pha 2; REST chỉ đọc ván đã quyết toán).
- `pse` riêng từng người: `br` (thứ tự rút, tổng, mã kết quả), `gwr`, `bnw` cho **mọi** vé của người đó (số trúng + **ngưỡng** = mức trúng thấp nhất có tiền của loại vé:
  2→2, 3→2, 4→2, 5→3, 6→4, 7→4, 8→5), `nwr`, `jpd`, `sw`, `lbr`.
- `sw` [ĐỀ XUẤT]: cửa g ghi dưới bi thứ k khi k là bi **sớm nhất** mà mọi cách rút nốt 10 − k bi còn lại đều cho g thắng (quy hoạch động trên bi còn lại theo tổng và
  số bi 1..20 — chính xác, không ước lượng). Mỗi cửa thắng xuất hiện đúng một lần; cửa chỉ chắc ở bi cuối ghi dưới bi thứ 10.
- `pfe` riêng: `brs` (ròng mỗi cửa thắng), `nrs` (ròng mỗi vé có tiền), `pwr` (gộp, có dòng của mình khi mình thắng), `wam` (gộp không gồm hũ, số JSON), `tam` 0,
  `tbr` (ròng mỗi cửa thắng cả bàn), `prd` (gộp, chỉ cửa 1..20), lặp lại `br`… cho người lỡ `pse`. Người kể báo ví **sau** khung; nhưng bus số dư chung (`Cc30Bus`, mọi game cc30) đẩy `wallet-updated` ngay khi quyết toán COMMIT — có thể sớm hơn `pfe` tối đa một nhịp người kể (≤ 250 ms; đo ở bước F: 254 ms). Client giữ ví suốt pha 4 nhưng pha 3 thì không (`SHOULD_UPDATE_WALLET`, FS:37-47) ⇒ số dư đổi ở cuối pha 3, khi 10 bi đã rơi hết: không lộ gì. (Roulette ném bi ở pha 4 nên cùng hiện tượng có thể lộ kết quả sớm — ghi cho lead, hạ tầng chung.)
- `hn` (`TicketBoard`): mỗi loại 6 / 8 — số vé của bàn trong ván; 6 / 8 số được chọn nhiều nhất trong các vé đó (bằng nhau ⇒ số nhỏ trước), chia 3 bậc theo hạng
  (6 số: 2-2-2; 8 số: 3-3-2) [ĐỀ XUẤT].
- `hc`: 5 bi về nhiều / ít nhất trong 50 ván đã quyết toán gần nhất (bằng nhau: về gần hơn / vắng lâu hơn trước, rồi số nhỏ trước) [ĐỀ XUẤT].
- `rh`: 12 ván gần nhất, mã Tài 1 / Xỉu 2 / 205 3, mới trước. `lhr`: ván trước, bi **tăng dần** (như ảnh luật) `:tổng:mã Tài Xỉu`; `lrb`: cùng bi theo thứ tự rút;
  `lbr` = thứ tự của `lhr`. Mọi số bi viết thập phân không số 0 đứng đầu (client so chuỗi).
- Bộ dựng khung nhận **xu**, tự đổi đơn vị theo ô (HK §5): xu/100 viết tối đa 2 chữ số thập phân như `SicboFrames.Hundredths` (cược 1.000 × 1,95 = 1.950 xu ⇒
  `19.5`); riêng tiền vé trong `bn` phải chia hết 100 (client `parseInt`) và `rob`/`ron` chia hết 1.000 — không chia hết thì ném lỗi.

### 4.9 REST

- `history/getUserHistory` qua `ICc30History` (`KenoHistoryStore`): ván đã quyết toán có cược hoặc vé của người đó, mới trước, tối đa 500 ván; `facesList` là **chuỗi**;
  `resultTypes` = 5 mã [Tài/Xỉu/205, Chẵn/Lẻ, Rồng/Hổ/Hòa, Trên/Dưới/Giữa, Ngũ hành] [ĐỀ XUẤT — bước F đã đối chiếu trên client thật: popup "Lịch sử cược" xếp 5 ô gọn ở đầu, vd. TÀI · GIỮA · THỦY · HỔ · CHẴN]; `items[].code` tên `TYPE_RESULT`;
  `gain` ròng có dấu; `numbers[]` mỗi vé (`gainJp` khi có hũ).
- `history/getStatisticHistoryFull` (qua bộ định tuyến §3.1b, theo `gameId`): không đọc dữ liệu người chơi; token có thì bỏ qua (§4.10).
- `jackpothistory/rng` (theo `serviceId`): trước bước I trả `{"total":0,"data":[]}` ⇒ "Chưa có dữ liệu Lịch Sử Hũ".
- `action/3995/getTopWinnersInfo` như Roulette (ròng > 0 trong ngày nghiệp vụ); `action/3995/getTablePlayers` dạng Sicbo/Roulette.
- `action/3995/getSaveNumbers`: 20 bộ mới nhất, **cũ trước** (client đảo ⇒ mới nhất lên đầu); `matchNum` = các số của bộ có trong kết quả ván đã quyết toán gần nhất
  [ĐỀ XUẤT].
- Luôn HTTP 200 + JSON (HK §7.1); token hỏng ⇒ 401 không thân như Sicbo.

### 4.10 Thống kê

`RoundStatistics` thuần, nhận dãy kết quả mới trước (150 ván đã quyết toán, đọc một lần mỗi ván ở narrator / mỗi lần gọi REST):
- Ba khối 50/100/150; ít ván hơn thì tính trên số có. `latestRsList`: 100 ván, `"<1|2|3>,<10|11>"`.
- `hot`/`cold` 8 bi mỗi khối (luật như `hc`); `numbers`: 40 bi, hạng 1..5 theo tần suất chia năm phần (8 bi mỗi hạng, hạng 1 về nhiều nhất).
- Sáu mảng tỷ lệ đủ mọi `type` đúng thứ tự client (HK §7.3); `per` = % ván thắng làm tròn nửa lên, số nguyên; `cWin` = số ván thắng (Tài/Xỉu, Chẵn/Lẻ).
  Test ghim [lựa chọn của server].

### 4.11 Đối soát

`LedgerReconciler.Keno.cs` (khuôn `.Roulette.cs`, bỏ phần huỷ cược, thêm vé):
1. Escrow ván đã đóng = 0; ván sống: escrow = Σ cược + Σ vé = Σ `round_player.stake`.
2. Mỗi người: `stake` = Σ cược + Σ vé của người đó.
3. Sổ cái mỗi người trong ván: nợ = Σ cược + Σ vé; có = `returned` (quyết toán) / `stake` (ván huỷ).
4. Tổng cửa = Σ cược theo cửa.
5. Ván quyết toán có đúng 10 bi khác nhau và `returned` = `RoundRules.Settle` chạy lại (`KenoRoundGotWhatItsBallsSay`). Lịch ván không đứng yên.
6. Vé chỉ thuộc ván đã mở trước `closes_at` (`bought_at < closes_at`).

`LedgerReconciler.cs` (`ClosedSwitchSql`, gọi các phép), `ReconciliationReport.cs`, `LedgerReconciler.Compaction.cs` (mồ côi) thêm dòng.

### 4.12 Công tắc, P7b, lịch sử chơi

- `game-switch 415 open|close` có sẵn; migration chèn ĐÓNG; `GameSwitches.StatusSql`, `GameStatusCoverageTests`, `GameSwitchTests` thêm dòng.
- Nén `V241_keno_compaction.sql`: thay 5 hàm (`report.round_positions`, `ledger.compactable_rounds`, `ledger.overdue_rounds`, `ledger.compact_rounds`,
  `ledger.sweep_orphan_escrows`) dựng từ **V201** (bản mới nhất trên `origin/main`), thêm nhánh tham chiếu 21 / escrow 64; `ck_compaction_batch_kind` thêm 21; thứ tự xoá
  con `keno_bet` → `keno_ticket` → `keno_round_gate` → `keno_round_player` → `keno_round`; `keno_saved_set` không thuộc ván, không nén. Lead dựng lại chuỗi khi gộp
  (ghi rõ trong bàn giao).
- `report.round_positions` nhánh Keno: `staked = stake`, `refunded = 0` (không huỷ cược), ròng = `returned − stake`. `LedgerCompactor.Kinds`, `HistoryRounds.cs`
  (`415 => "Keno"`, mã ván `"KN"`), `GameHistory.IsRound` thêm dòng.

### 4.13 Can thiệp admin (sandbox — `TINH-NANG-CHO-PHEP.md`, `THIET-KE-ADMIN-CAN-THIEP.md`)

Client không MD5 ⇒ `steered` chỉ để trang admin hiện dấu "đã lái".
- **Set kết quả:** admin chọn đúng **10 bi** cho ván kế tiếp; áp lúc khoá, một lần (`keno_result_override`, quyền cột `INSERT`/`UPDATE (status)` của `backoffice_app`
  như Roulette — lệnh chỉ áp lúc khoá, không cần hàm definer). Thứ tự rơi do RNG xáo.
- **Auto thua (% 0–100):** §4.7 bước 3. Chỉ nhìn tiền thật. Ưu tiên set > auto > RNG. Mọi bật/tắt ghi `audit.event`.
- **Trang "Chỉnh cầu → Keno"** (khuôn `Roulette.tsx`): đọc `game.keno_admin_table` (V242, chủ `admin_board_reader`) — pha + đếm ngược, 20 cửa tô tiền thật, vé thật theo
  loại (số vé, tiền, bộ số), người cược thật; cột phải: lưới 40 bi chọn 10, `HouseNet` của bộ đang chọn tính bằng chính `RoundRules` trên cược + vé thật, nút "Nhà lời
  nhất" (N ứng viên), cảnh báo bộ làm trúng hũ, ghi chú, Đặt / Huỷ, auto thua ngay trong trang; dưới: cầu + bi nóng/lạnh như client. 🔴 Bi chỉ hiện khi ván đã khoá
  (test `AdminDefinerTests`).
- `Games.tsx` (`415: 'Keno'`), `App.tsx` (mục điều hướng), `AutoLose.tsx` (`SUPPORTED` thêm 415), `api.ts` (3 hàm).

**Đã làm (bước G, 2026-11-06)** — khác khuôn Roulette ở một chỗ: Roulette tính sẵn `HouseNet` cho cả 37 số trong bảng; Keno có C(40,10) ≈ 848 triệu bộ ⇒ trang
**hỏi server** cho đúng bộ đang chọn (`GET keno-preview?balls=…`: `RoundRules.Settle` trên tiền thật của ván mới nhất, kèm cờ "làm trúng hũ") và cho nút "Nhà lời
nhất" (`GET keno-best`: `AutoLose.Worst` với 2.000 lần quay, không bao giờ là bộ trúng hũ). Bảng `game.keno_admin_table` (V242, chủ `admin_board_reader`) trả mọi vé
của ván (chủ, bộ số, giá) để hai phép tính chạy bằng chính luật C#; `refused` = lệnh set gần nhất bị lần chốt huỷ (lý do `HitsAJackpot`). Đặt / huỷ: `POST|DELETE
keno-result` (Super Admin + CSRF + audit `keno.result.*`), ghi thẳng `keno_result_override` bằng quyền cột của `backoffice_app` (V240) như Roulette. Bi chỉ có trong
bảng khi `status` 2/3 (ván mở hay hoàn tiền không có bi ở DB — `CASE` là lớp phòng thứ hai).

### 4.14 Bàn ảo + bot chat + Vinh danh ảo (nếu duyệt — khuôn Roulette §4.14)

Chỉ hiển thị: không cược, không dòng DB, không bút toán; tiền khách chỉ trong bộ nhớ host. Tên đám đông kind 3 qua `CrowdNames(415, …)`; `Crowd__Uses__415__*` trong
compose. Khác Roulette: khách cũng "mua vé" ảo ⇒ chỉ vào ô soi số `hn` (số vé, số mua nhiều) và (bước I) vào chia hũ; cửa phụ ảo vào `lbd`/`tbd`/`prd`/`pwr`. Chat từ
`CHAT_SUGGEST` + câu riêng Keno (gọi Tài/Xỉu, số nóng, "Nổ hũ"). Số hình dạng là đề xuất của agent, chủ dự án xem rồi chỉnh (như Q6 của Roulette).

**Đã làm (bước H, 2026-11-06)** — khuôn Roulette (`KenoVirtualTable`, `KenoVirtualPlan`, `KenoVirtualShape`, `KenoCrowd`, `KenoChips`, `KenoBotChatter`,
`KenoChatComposer`, `KenoVirtualTop`), khác ở ba chỗ: (1) ba họ cửa — `Side` (Tài/Xỉu/Chẵn/Lẻ, ~37 tr/ván lúc đỉnh), `Middle` (12 cửa còn lại trừ bốn cửa xa, ~15 tr),
`LongShot` (205, Hòa, Kim, Thổ: 2–4 cửa/ván, ~3 tr); số phỉnh mỗi lượt bay theo số đo thật của Sicbo (client Keno `maxChipsOnColumn` 6 như Sicbo); (2) **vé của đám
đông**: 40 vé 6 số + 25 vé 8 số mỗi ván lúc đỉnh (theo độ đầy), số nghiêng về bi nóng 40 %, giá 10K–500K — chỉ vào ô soi số `hn` (và bước I: chia hũ), không quyết toán,
không đổi tiền ai; khách ngồi ghế không mua vé; (3) không có hũ ở bàn ảo cho tới bước I. Khách không bao giờ cược hai phía một cặp (Tài/Xỉu, Chẵn/Lẻ, Rồng/Hổ,
Trên/Dưới). Chat bỏ hai câu gợi ý của client có khẳng định ("Bú Tài lại ra Xỉu", "Cầu bệt mệt vl"). Compose: `Keno__Bots__Enabled` bật cùng `Crowd__Uses__415__*`
(13 ghế, 90 khách, 20 người đua — số của Roulette); `BotAudience` 415 ⇒ 1.000. 🔴 Các dòng `Crowd__Uses__415` dời tên của game 420, 427, 506, 507 một lần lúc deploy
(CrowdNames xếp chỗ theo gid). Bàn ảo chỉ chạy khi công tắc 415 mở (không có ván thì không có khung).

### 4.15 Hũ JP6 / JP8 (nếu duyệt — Q4)

Luật client (HK §9.1): hai hũ, vé 6 trúng 6 ⇒ JP6, vé 8 trúng 8 ⇒ JP8, chia theo tiền **các vé trúng của loại đó**, làm tròn xuống. Hai hướng:

| | (A) Mô hình A bản 2 — `THIET-KE-HU.md` ✅ đề xuất | (B) Hũ thật trong sổ cái — khuôn Mini Slot / Trên Dưới |
|---|---|---|
| Tiền hũ | số ảo ngoài sổ cái, tăng theo tiền vé 6 / 8 | tài khoản sổ cái thật (mầm nhà cái nạp, trích từ tiền vé) |
| Nổ | chỉ khi admin đặt lệnh (loại 6 hoặc 8): lúc khoá, bộ bi ép chứa trọn bộ số của một vé loại đó (vé thật nếu có, không thì vé khách ảo); ván thường không bao giờ nổ (§4.7) | tự nhiên theo luật + admin ép bằng set kết quả |
| Chia | mọi vé loại đó trúng đủ, theo tiền vé: khách ảo chỉ hiển thị; người thật nhận xu nhà cái trả qua sổ cái (`JackpotPop`, trước quyết toán) | theo tiền vé, từ tài khoản hũ |
| Mã mới | lõi hũ hôm nay **một hũ mỗi game** (`game.jackpot_pool` khoá `game_id`) ⇒ phải mở rộng lõi chung `(game_id, loại)` — chạm Rồng Hổ, Aviator đang chạy — hoặc bảng hũ riêng của Keno dùng lại `JackpotShares.Split` + tham chiếu 24 | tài khoản + giao dịch trích/nạp/nổ mới; dùng thêm một `AccountKind` (đợt 6 chỉ cấp 64 cho làn này) |
| Hợp với | quy định "game hũ mới theo `THIET-KE-HU.md`" (chủ dự án 2026-11-05) | luật in trong client (trúng là nổ) |

Thiết kế kỹ thuật chi tiết của hướng được chọn trình riêng trước khi làm bước I (vì chạm lõi chung). Đề xuất số: mầm JP6 50 tr, JP8 500 tr (ảnh luật ~52,6 tr và ~500
tr), góp 1 % tiền vé 6 số vào JP6, 1 % tiền vé 8 số vào JP8, không trần. `jackpothistory/rng`: `GRAND` = JP8, `MAJOR` = JP6 (HK §7.4).

**Thiết kế kỹ thuật bước I (2026-11-06) — ✅ DUYỆT I-1 (chủ dự án 2026-11-06: "Duyệt").** Hướng (A) Mô hình A bản 2 đã duyệt (Q4). Câu hỏi còn lại là **cắm hai hũ
vào lõi "một hũ mỗi game"** thế nào:

| | (I-1) Hai mã hũ trong lõi có sẵn ✅ đề xuất | (I-2) Thêm cột "bậc" vào lõi |
|---|---|---|
| Lưu | `game.jackpot_pool` thêm **hai dòng**: mã hũ **4156** (JP6) và **4158** (JP8) = 10 × gid + bậc; `game.jackpot_pop` / `game.jackpot_share` dùng nguyên (`gate` = 6 hoặc 8, `results` = bộ số của vé làm nổ — 6 hoặc 8 số, vừa `CHECK cardinality ≤ 8`) | khoá `(game_id, tier)` ở `jackpot_pool`, `jackpot_pop` |
| Mã dùng chung | **không sửa dòng nào**, chỉ thêm: một asker cho worker `jackpot-pop 4156/4158` (`JackpotPopCommand.cs`), hàm definer nút admin (chủ `jackpot_asker`, V243) | sửa lõi + mọi game đang có hũ (Rồng Hổ, Aviator, Bầu Cua, Xóc Đĩa, Roulette) |
| Rủi ro | mã hũ không phải gid: chỗ nào coi `jackpot_pool.game_id` là gid (nhãn hũ ở sảnh, `Jackpot:Games:<gid>:Enabled`) phải đọc qua bảng ánh xạ của Keno | đụng nhiều làn, lead quyết |

**Luật (theo luật client, HK §9.1):** vé 6 số trúng đủ 6 ⇒ JP6; vé 8 số trúng đủ 8 ⇒ JP8; chia **mọi vé cùng bậc trúng đủ** theo tiền vé (`JackpotShares.Split`,
làm tròn xuống, phần lẻ theo dư lớn nhất). Ván thường vẫn né vé hũ như hôm nay (hũ **không tự nổ**).
- **Tích luỹ:** mỗi ván, trong giao dịch khoá, mỗi hũ += 1 % tiền vé cùng bậc (vé thật + vé đám đông đang hiện); mầm 50 tr (JP6) / 500 tr (JP8); không trần
  (`JackpotStore.Grown`).
- **Nổ (lệnh admin, một lệnh một ván, bậc 6 hoặc 8):** lúc khoá (sau câu khoá, cùng giao dịch): chọn **vé đích** — vé thật cùng bậc nếu có, không thì vé của đám đông
  — 10 bi = bộ số vé đích + bi còn lại rút RNG, rút lại khi làm trúng đủ một vé **bậc kia** (vé đó sẽ bị trả 0); mọi vé bậc đó trúng đủ được chia. Không có vé bậc đó
  nào ⇒ lệnh huỷ (`NobodyOnTheGate`). Thứ tự: **chỉnh cầu > nổ hũ > auto thua** (`THIET-KE-HU.md` §7): ván có set kết quả ⇒ lệnh nổ huỷ (`ForcedAtClose`); lệnh nổ
  sẽ nổ ⇒ auto thua không chạy ván đó.
- **Vé đám đông cần tên:** bàn ảo (bước H) gán mỗi vé đám đông cho một khách của ván (tên đám đông) để khung nổ / lịch sử hũ có người nhận; vẫn không ghi DB.
- **Tiền người thật:** `JackpotStore.PayWalletSharesAsync` (HouseCapital → PlayerMain, tham chiếu 24, khoá `jackpot:pop:<id>`) **trước** giao dịch quyết toán ván,
  cùng khuôn Rồng Hổ/Aviator; đường hoàn ván sau khoá cũng trả (cùng khoá). Đối soát riêng Keno: mỗi vé thật bậc nổ trúng đủ có đúng một suất `wallet` = tiền vé,
  không suất nào khác (thêm vào `LedgerReconciler.Keno.cs`).
- **Khung client:** `ja` hai đồng hồ (`tsu`/`tbr`), `jpd` trong `pse` (vé trúng hũ), `jpw`/`jpn`/`jpp` trong `pfe`, `jackpothistory/rng` (GRAND = JP8, MAJOR = JP6,
  HK §7.4); bỏ cách "đóng băng hoàn tiền khi không né được" chỉ cho ván có lệnh nổ.
- **Chốt an toàn:** chỉ chạy khi `Jackpot:Games:415:Enabled` bật **và** đăng ký đóng (như mọi hũ Mô hình A); thiếu ⇒ hũ tắt, ván vẫn né vé hũ.
- **Việc + kiểm:** V243 (hai dòng hũ, hàm definer nút nổ, quyền), `KenoJackpot` (host), đổi `KenoRoundStore.CloseAsync`/`PayOutAsync` (đường tiền ⇒ test PG: nổ có vé
  thật, gửi lại cùng khoá, chết giữa khoá và quyết toán, hoàn sau khoá; đột biến trên mã tiền mới), khung dây vàng, nút trang admin, client thật nổ JP6 (vé thật và vé ảo).

**Đã làm (bước I, 2026-11-06)** — đúng I-1, khác bản thiết kế ở các điểm ghi rõ dưới đây:
- **V243** (dấu EF `20261106070000_KenoJackpot`: lead yêu cầu dấu sau mọi dấu prod đã áp): hai dòng `game.jackpot_pool` 4156 / 4158; hàm
  `game.admin_ask_keno_jackpot(game, tier, by, note)` (chủ `jackpot_asker`; từ chối `gate`/`no_pool`/`closed`/`forced`/`standing` — `standing` cả khi bậc kia đã
  có lệnh); trigger GAM02 trên `game.jackpot_pop` cho 4156/4158 (cửa = bậc, `results` = đúng 6/8 bi khác nhau, **nằm trọn trong bi của ván**); hai bảng riêng
  `game.keno_jackpot_round` (10 bi của ván nổ) và `game.keno_jackpot_ticket` (số của vé mỗi người trúng) — lịch sử hũ của client bắt buộc cả hai, lõi không giữ
  (thêm so với thiết kế: thiết kế chưa tính tới `betNumbers` bắt buộc); `game.keno_admin_table` thêm khối `jackpot`. Không thay hàm dùng chung nào (hàm duy nhất
  được thay là `keno_admin_table` của chính V242).
- **Luật thuần `JackpotPops.Plan`:** vé đích rút trong các bộ số của vé người chơi cùng bậc, không có (hoặc không đặt được) thì của bàn ảo; 10 bi = vé đích + bi
  rút công bằng + thứ tự rơi rút; bỏ bộ bi làm trúng trọn vé **bậc kia của người chơi**; vé đích chứa trọn một vé bậc kia thì bỏ qua (≤ 1.000 lần rút một vé đích,
  ≤ 10.000 tổng).
- **Lần khoá (`KenoRoundStore.CloseAsync(…, KenoJackpotClose?, …)`)**: đọc lệnh của hai hũ FOR UPDATE trước savepoint cần gạt; đặt 10 bi > nổ hũ > auto thua;
  lệnh không nổ bị huỷ với lý do riêng (`KenoJackpots.Reasons`); mỗi hũ nhận phần góp của bậc mình qua lõi (`CloseRoundWithinAsync` bản 2), hũ nổ chia cho mọi vé
  cùng bậc trúng trọn (người chơi theo tổng tiền vé trúng, tên ảo theo vé của mình); **phần hũ hỏng thì cả lần khoá huỷ** (khác Roulette — savepoint ở đây sẽ để
  lại bộ bi trúng vé mà không có lần nổ, ván kẹt) và người lái khoá lại kiểu thường.
- **Quyết toán:** `PayWalletSharesAsync` cho 4156 rồi 4158 trước giao dịch ván (khoá `jackpot:pop:<id>`); chốt: vé trúng trọn chỉ hợp lệ khi bậc đó nổ ở ván, và
  suất `wallet` của lần nổ đúng bằng các vé đó theo người — sai thì không trả gì (`KenoEscrowMismatchException`). Keno không có đường hoàn sau khoá (trigger), nên
  không cần trả ở đường hoàn.
- **Đối soát:** `KenoRoundGotWhatItsBallsSay` bỏ qua vé trúng trọn của bậc đã nổ; kiểm mới `KenoPopSharedEveryWinningTicket` (cuối enum).
- **Bàn ảo:** mỗi vé đám đông mang tên một khách của ván (rút theo id ván trong danh sách khách xếp theo id — mọi host như nhau, không theo ghế); `ShownToTheClose`.
- **Host:** `KenoJackpot` (chốt LAB của game 415, đồng hồ đọc lúc ván bắt đầu và sau trả thưởng — không đọc giữa chừng để đồng hồ không lộ lần nổ trước khi bi
  rơi), người lái truyền `ShownToTheClose`, khung `ja` (tsu/nlr/pfe), `jpd` (pse, dòng người pha 3/4), `jpw`+`jpn`+`jpp`+`ja` (pfe), `jpw`+`ja` (dòng người pha 4);
  tiền /100 của `jpw`/`jpp` viết để `Math.floor(100 × Number(…))` của client ra đúng xu (`KenoFrames.ExactHundredths`: 52.584.007 viết "525840.07" thì client đọc
  52.584.006). REST `jackpothistory/rng` nay **cần token** (đánh dấu `isCU`; client luôn gửi) và chỉ liệt kê lần nổ của ván đã quyết toán (sửa sau gộp: lần nổ ghi
  lúc khoá, dòng mang 10 bi của ván).
- **Admin / worker:** endpoint `POST /api/admin/games/{id}/keno-jackpot` (`KenoResultAdmin.AskJackpotAsync`, từ chối `disabled` khi hũ tắt — lệnh không ai đọc sẽ
  đứng mãi); khối "Hũ JP6 · JP8" ở `Keno.tsx`; worker `jackpot-pop 415 --gate 6|8` (`KenoJackpotAsker`, khác thiết kế ghi `4156/4158`: công tắc là của game 415).
- **Compose:** `Jackpot__Games__415__Enabled: "false"` — làn không bật tính năng; chủ dự án đổi `"true"` khi thử.

### 4.16 Bộ số đã lưu

Vé được nhận có `save` ⇒ upsert `(player, bộ số)` cùng giao dịch mua; `getSaveNumbers` đọc 20 bộ `saved_at` mới nhất. Không tiền, không đối soát.

## 5. Vá client

1. **Không cần vá để kết nối** (HK §1). Bước A0 chạy thử thật mới chắc (bundle chưa từng chạy với server; Roulette từng mất effect 3D — vá #19).
2. Tuỳ chọn (người chơi thấy — Q7): chat ở mọi số dư như vá #7, #15, #19: chặn ở `CHAT_CONFIG.LIMIT_CHAT_MONEY` (`K/r009/ChatPopup3995.ts:448, 603`).
3. Nếu có vá: nhánh client `keno/client` cắt từ `origin/main` repo client, worktree `H:\client-keno`, ghi `VA-CLIENT.md`, số vá để lead cấp; không build khi có
   CocosCreator khác chạy; không phát hành.

## 6. Kiểm chứng

Chạy test vùng của mình, tuần tự (`-parallelMode none`), trên `C:\pg-test` cổng 55433 (bật bằng lệnh `VAN-HANH.md` dòng 425–429), chuỗi kết nối trong biến môi trường.
Không chạy trọn bộ, không CI VPS. xUnit v3: `-class` + `-method` là AND (Total 0 = xanh giả ⇒ luôn đọc số bài). Đột biến ≤ ~12, chỉ ở mã tiền và bi chưa lộ; soát đối
kháng 1 vòng, vòng 2 chỉ khi có lỗi cao về tiền.

- **Luật thuần:** xác suất mọi cửa và mọi mức vé ghim **phân số chính xác** (quy hoạch động, HK §8.4); RTP từng cửa / loại vé = bảng §4.1; 100.000 ván ngẫu nhiên:
  `Σ returned + HouseNet = Σ stake`; phân bố bi đều (chi-square có ngưỡng); `SureWins` so với vét cạn trên bộ nhỏ; `AutoLose.Worst` không bao giờ kém bảng ngẫu nhiên.
  `tools/keno-diff` đọc thẳng `Config3995.ts` (`MAP_BET_BOX`, `TYPE_RESULT`) và `PopupHelp3995.prefab` (18 nhãn `ListNumberRate`, 12 dòng `ListGateRate`) so với
  bảng C#, đếm số mục và đòi có `8win7` + cửa 20.
- **Dây:** khung vàng `nlr/tsu/tbr/cbr/pse/pfe/mst/psu` (tên đúng hoa thường, đơn vị /100 và /1000 đúng ô, `19.5` cho 1.950 xu); `er` đúng 18 mục đúng thứ tự;
  `cbr` một commandId; không `br` nào trước `reveals_at`; `bnw` có ngưỡng; bộ dựng từ chối tiền vé không chia hết 100.
- **Tiền (PostgreSQL THẬT):** lô cược trùng `idx`; quyết toán đúng từng xu mọi cửa + mọi mức vé; chết giữa quyết toán; hai người lái; huỷ-hoàn ván có vé; và:
  - 🔴 **Đua mua vé ↔ khoá:** bài ép thứ tự bằng giữ khoá (bài học Roulette: bài đua "tự nhiên" không đua thật) ⇒ đúng một bên thắng, escrow khớp, sổ cân.
  - Mua lại cùng lệnh (cùng commandId / cùng `request_id` sau timeout): không thu hai lần. Cùng index khác bộ số: từ chối, không ghi gì.
  - Trần cùng bộ số cộng dồn qua nhiều lệnh; 100 vé; số dư thiếu; mua sau `closes_at` (trigger chặn cả khi mã quên kiểm).
  - Nén P7b ván có vé: N3 xanh, đối soát sạch sau nén.
- **Đầu–cuối:** client giả trong `KenoGatewayTests`: vào bàn → cược → mua vé → mua lại → `pse` → `pfe` → `glt` giữa pha 2, 3, 4 → REST (cả định tuyến thống kê /
  lịch sử hũ hai game). Client thật: `e2e/keno-local.mjs` + `e2e/keno-flow.mjs` khuôn Roulette, chạy cục bộ.

**Đột biến dự kiến (≤ 12):** ① Điểm 205 cho Tài thắng; ② trả lãi N thay vì gồm vốn; ③ đếm trúng lệch một / `er` lệch mức; ④ quyết toán bỏ sót vé; ⑤ mua vé không
`FOR SHARE`; ⑥ mua vé bỏ kiểm `closes_at`; ⑦ phát lại lệnh mua thu tiền lần nữa; ⑧ trần cùng bộ số không cộng dồn; ⑨ bộ dựng khung cho `br` trước `reveals_at`;
⑩ đối soát bỏ tiền vé khỏi escrow; ⑪ auto thua lấy `HouseNet` nhỏ nhất; ⑫ đọc `result_control` lỗi mà vẫn ép.

## 7. Lộ trình (sau khi duyệt)

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| A | Chủ dự án duyệt §10 | dòng "DUYỆT" ghi vào §10 | — |
| A0 | Chạy thử bundle: client thật cục bộ mở 415 với server giả tối thiểu (`nlr` đủ `mxa`/`gr`/`er`/`rob`/`ron`, `tsu` 5 pha, `pse` 10 bi, `pfe`), không mã tiền | ảnh chụp: bàn 20 cửa, bảng mua vé (nút tiền, tỷ lệ theo `er`), popup luật đủ 18 tỷ lệ, bi rơi đúng thứ tự gửi, không lỗi console; vỡ ⇒ báo trước khi làm tiếp | — |
| B | `Games.Keno` + test + `tools/keno-diff` | `dotnet test` trong `backend/` số bài > 0; phân số ghim; diff 0 lệch, có `8win7` | ①②③ |
| C | `V240`, `V241`, store (lô cược + mua vé + bộ số), đối soát, nén, lịch sử chơi + soát đối kháng 1 vòng | test PG thật; `COUNT(*)` bảng/quyền; `dotnet ef` thấy migration đúng dải; so dấu với `origin/main` | ④⑤⑥⑦⑧⑩ |
| D | `Platform.Protocol/Keno` | khung vàng; so tên ô với HK §4–§5 từng ô | ⑨ |
| E | `Games/Keno/*`, bộ định tuyến REST §3.1b, `Program.cs`, Dockerfile `COPY`, `python -B tools/test_service_tags.py` | `KenoGatewayTests` đi hết luồng; diff `Cc30Session/Sockets/Bus`, Sicbo, Baccarat rỗng; Roulette chỉ đổi chỗ đăng ký; ba bộ Gateway cũ xanh không sửa | — |
| F | `e2e/keno-flow` với client thật, cục bộ | cược cửa từng nhóm, vé 2..8 số, mua lại ×2, lưu bộ số, bi đúng thứ tự, `pfe` khớp sổ, không `glt` ngoài ý muốn, 6 popup | — |
| — | **Hướng dẫn thử cho chủ dự án** (chơi như người thật) | tệp ngắn trong `VAN-HANH.md` mục Keno | — |
| G | `V242`, cần gạt, trang admin | PG: đặt 10 bi ⇒ ra đúng 10 bi, sổ cân; 100 % ⇒ `HouseNet` max trong N; đọc lỗi ⇒ RNG; set trúng hũ ⇒ huỷ lệnh; `AdminDefinerTests` | ⑪⑫ |
| H | Bàn ảo + chat + top ảo (nếu duyệt) | Gateway test: "a" trong `lbd`/`prd`, `hn` có vé ảo, **0 dòng DB** cho khách; `CrowdComposeTests` | — |
| I | Hũ JP6/JP8 (nếu duyệt, theo Q4; thiết kế kỹ thuật trình riêng trước) | nổ lệnh ⇒ `jpd`/`jpw`/`jpn`/`jpp`/`ja`, lịch sử hũ; sổ cân | — |
| J | `NHAT-KY.md`, `CLAUDE.md` thuật ngữ, `README.md`, memory; commit + push `origin game/keno`; báo chủ dự án để lead gộp | `git log`, `git ls-remote` | — |

Mỗi bước xong ghi `NHAT-KY.md`. Không gộp main, không deploy, không mở công tắc, không phát hành client.

**Trạng thái (2026-11-06):** A0–H xong, lead gộp vào `main` và đưa lên prod `31986e6`; công tắc 415 MỞ (chủ dự án nhờ lead mở sau deploy). I xong trên nhánh,
commit `f5a6f28` (một commit trên `origin/main` 7196916, chờ lead gộp); hũ TẮT trong compose tới khi chủ dự án bật. J: tài liệu (NHAT-KY, thuật ngữ, README,
VAN-HANH §21, memory) cập nhật cùng commit của I; báo chủ dự án và lead.

## 8. Rủi ro

- **Bundle chưa chạy lần nào** với server: A0 trước khi viết mã tiền (Roulette từng mất effect 3D, vá #19). Keno chỉ có 2 clip `.anim`, không clip nào thuộc loại
  hỏng của vá #23 (không có `TypedArrayRef`); hoạt cảnh còn lại là Spine.
- **Hai đường REST trùng Roulette** (§3.1b): sửa sai thì popup thống kê / lịch sử hũ của Roulette đang LIVE vỡ. Thân handler Roulette giữ nguyên chữ + bài cũ xanh.
- **`remains` khác ba game kia:** chép nguyên `BetAdmission` của Roulette là khoá cược cả ván sau một lần từ chối — test riêng.
- **`er` lệch một mục** là lệch cả bảng luật client: `keno-diff` + khung vàng.
- **Client chưa có số đo live:** thời lượng, tỷ lệ, trần là đề xuất.
- **Năm hàm nén** cùng được các làn đợt 6 thay ⇒ lead dựng lại chuỗi lúc gộp: migration nén chạy sau cùng phải mang đủ nhánh mọi game, không thì game bị mất
  nhánh gặp LDG07 và N3 đỏ (soát đối kháng bước C).
- **Ván kẹt không lối ra (đã biết, chấp nhận — phanh hỏng thì đóng):** nếu bi của một ván đã khoá trúng trọn một vé hũ (lỗi, hoặc sửa DB tay) thì quyết toán từ chối
  (vé đó sẽ được trả 0) và trigger không cho 2 → 5 ⇒ ván đứng ở "đã khoá", game 415 không mở ván mới. Câu khoá không bao giờ rút bộ bi như vậy (né mọi vé hũ; set kết
  quả trúng hũ bị huỷ; không né được thì đóng băng hoàn tiền); đối soát báo `KenoRoundGotWhatItsBallsSay` nếu có. Gỡ: migration tay của người vận hành (đổi bi hoặc
  chuyển ván sang hoàn tiền) — không có nút ở trang admin. Từ bước I: vé trúng trọn hợp lệ khi và chỉ khi lần khoá đã ghi lần nổ của bậc đó, suất `wallet` khớp
  đúng các vé đó — vì thế phần hũ của lần khoá không có savepoint (hỏng thì cả lần khoá huỷ, người lái khoá lại thường).
- **Tài nguyên test dùng chung:** timeout `CREATE DATABASE` thì chạy lại, đừng coi là đỏ; 12 bài đỏ có sẵn trên `main` (11 bài hũ 40 tr/50 tr, `CardDealLeversTests`)
  không phải của làn này.

## 9. Đụng tệp dùng chung (chỉ thêm dòng, trừ mục 🔴)

`backend/Dockerfile`, `Platform.slnx`, `Platform.Infrastructure.csproj` (tham chiếu `Games.Keno`), `Program.cs`, csproj test, `LedgerPrimitives.cs`, `LedgerCompactor.cs`,
`LedgerReconciler*.cs`, `ReconciliationReport.cs`, `GameSwitches.cs`, `HistoryRounds.cs`, `GameHistory.cs`, `AdminGameEndpoints.cs`, `BackofficeServiceCollectionExtensions.cs`,
`DependencyRulesTests`, `GameRulesPurityTests`, `LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `CardTableSchemaTests` (account_kind), `LedgerCompactionTests`,
`CompactionWorld`, `RoundReconciliationTests`, `AdminDefinerTests`, `Platform.Admin/web/src` (`Games.tsx`, `App.tsx`, `AutoLose.tsx`, `api.ts`); `deploy/compose.yml` (bước H);
`docs/README.md`, `docs/NHAT-KY.md`, `CLAUDE.md` (thuật ngữ). Caddy: `/socket.io/`, `/cc30/` đã có, không sửa.
🔴 Hơn thêm dòng: `Games/Cc30/Cc30Rest.cs` + `Games/Roulette/RouletteRest.cs` (bộ định tuyến §3.1b). Không đụng `Cc30Session`, Sicbo, Baccarat.

## 10. Câu hỏi chờ chủ dự án

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Tỷ lệ cửa phụ (client lấy từ server, ảnh luật để trống) | Bảng §4.1, mọi cửa ~96 % (Rồng 91,8 % vì chung dòng với Hổ) |
| Q2 | Bảng trả vé + hoàn trả (RTP) | Bảng §4.1, giữ mẫu 5 trúng 5 = ×400 của ảnh luật; mọi loại vé 94–96 % chưa tính hũ |
| Q3 | Trần cược + phỉnh + nấc vé | Trần §4.1 (cửa chẵn 1 tỷ … 205 20 tr; vé 10 tr mỗi bộ số); cược tối thiểu 1.000, vé tối thiểu 10.000; phỉnh 1K…50M; nấc vé 10K/50K/100K/500K/1M; tối đa 100 vé / người / ván |
| Q4 | **Hũ JP6/JP8 có làm không, theo hướng nào?** Client hiện hai đồng hồ hũ thường trực, có trang luật, soi số, lịch sử hũ | **Có, hướng (A) Mô hình A bản 2, làm sau bàn ảo**; mầm 50 tr / 500 tr, góp 1 % tiền vé 6 / 8 số, không trần. Trước bước I: ván không bao giờ nổ (§4.7) |
| Q5 | Thời lượng pha | 5 / 35 / 3 / 22 / 8 s, chu kỳ 73 s (pha 3 đủ hoạt cảnh 21 s) |
| Q6 | Bàn ảo + bot chat + vinh danh ảo | Có, khuôn Roulette, sau admin; số hình dạng là đề xuất, chủ xem thử rồi chỉnh |
| Q7 | Vá client cho chat ở mọi số dư (như Sicbo, Kim Tài, Roulette) | Có; nhánh `keno/client`, lead cấp số và phát hành |
| Q8 | Bộ số đã lưu | 20 bộ mới nhất mỗi người (client có đúng 20 ô); `matchNum` = số trùng kết quả ván gần nhất |
| Q9 | Cho phép sửa `Cc30Rest.cs` + `RouletteRest.cs` để hai đường REST trùng định tuyến theo game (§3.1b) | Có — không có cách cắm Keno khác; thân handler Roulette giữ nguyên, bài Roulette cũ xanh không sửa |

### Chủ dự án đã chốt (2026-11-05)
- **"Duyệt theo đề xuất"** — Q1–Q9 đúng cột "Đề xuất" ở bảng trên: tỷ lệ cửa §4.1 (~96 %, Rồng/Hổ chung N 2,1) · bảng trả vé §4.1 (5 trúng 5 = ×400) · trần, phỉnh,
  nấc vé, 100 vé / người / ván theo Q3 · **có hũ JP6/JP8 Mô hình A bản 2, làm sau bàn ảo** (mầm 50 tr / 500 tr, góp 1 % tiền vé 6 / 8 số, không trần; thiết kế kỹ thuật
  chạm lõi hũ trình riêng trước bước I) · thời lượng 5 / 35 / 3 / 22 / 8 s · bàn ảo + bot chat + vinh danh ảo khuôn Roulette · vá client chat mọi số dư · 20 bộ số đã lưu ·
  được sửa `Cc30Rest.cs` + `RouletteRest.cs` để định tuyến hai đường REST theo game.
