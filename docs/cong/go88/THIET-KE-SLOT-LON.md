# Thiết kế — Nối Thần Tài 2204 vào host đời B (Go88, Hitclub)

Ngày: 2026-12-15 · Trạng thái: ĐỀ XUẤT — plan gửi lead cổng duyệt. Chưa có mã.

Mục lục:
- 1 Mục tiêu, phạm vi, điều kiện trước
- 2 Quyết định thiết kế
- 3 Các bước (verify + đột biến)
- 4 Tệp sẽ chạm
- 5 Chưa chốt, cần lead
- 6 Ý kiến các làn (nguyên văn tóm tắt)

Hợp đồng dây: [`HOP-DONG-SLOT-LON.md`](HOP-DONG-SLOT-LON.md) (viết tắt HĐ). Hợp đồng và thiết kế Sunwin cùng họ: `../../HOP-DONG-SLOT-LON.md`,
`../../THIET-KE-SLOT-LON.md`.

## 1. Mục tiêu, phạm vi, điều kiện trước

**Mục tiêu**: client Go88 và Hitclub chơi được Thần Tài (gid 204 trên dây) trên máy `ThanTaiWildPops` (2204), đúng HĐ mục 3.

Trong phạm vi:
- 1300 / 1301 / 1302 / 1304 / 1306 / 1307 / 1309 / 1310 trên socket mini của host đời B;
- dòng 204 trong cmd 10000 của sảnh;
- REST lịch sử cược `vgs_204` và lịch sử nổ hũ `204`.

Ngoài phạm vi:
- Tây Du Ký, Bóng Đá, Mèo Tài Lộc: chờ So luật A so luật (HĐ mục 9 câu 8);
- Ktek (HĐ mục 7);
- mở công tắc 2204;
- phát hành client: không cần vá client nào.

**Sunwin không đổi byte nào**:
- bảng dây Sunwin (`SocketDialects.SunwinSlots`) không chạm;
- `BigSlotFrames` không chạm;
- các móc mới trên `IBigSlotWire` có thân mặc định, trả đúng hành vi hôm nay.

Điều kiện trước:
- Gói 2204 của làn So luật A đã vào main, gồm:
  - máy `ThanTaiWildPopsMachine`;
  - V608 (2204 có trên mọi host, đóng);
  - `f5a7b30f` (bảng dòng theo client);
  - `e007a507` (trần X2 = 3).
- Làn này rebase lên main sau đó. Plan không cần số V hay EF mới (HĐ mục 9 câu 6, nếu lead duyệt đề xuất).

## 2. Quyết định thiết kế

**D1 — Seam.** Một lớp dây mới `ThanTaiWildPopsWire : IBigSlotWire`:
- đặt ở `Platform.GameHost/Games/Slots/ThanTai/WildPops/`;
- `Machine` = máy 2204, `ClientGameId` = 204;
- đăng ký bằng **một dòng** trong `SocketDialects.SimmsJsonSlots` (SD:94).

Theo mẫu `KimCuongAnyTwoWire`, với các luật PortalNeutralityTests mà làn Phương ngữ nhắc:
- tên lớp không chứa chữ cổng;
- `Games/**` không gọi tên `SocketDialects` hay `SimmsJsonSocketDialect`;
- chiều ngược lại hợp lệ.

Hai host đời B dùng chung bảng này ⇒ Go88 và Hitclub cùng lúc (HĐ mục 8). Host Sunwin không thấy 2204.

**D2 — Khung.** Một lớp Protocol mới `Platform.Protocol/Slots/SimmsJsonBigSlotFrames.cs`, chỉ chứa ô client đời B đọc (HĐ mục 3.3):

| Khung | Hình |
|---|---|
| 1300 | `{cmd, gid:204, lss:[{m, ex2, gs}]?, fss:[{b, fs, ls}] × 3}` |
| 1302 / 1307 | `{cmd, gid:204, sbs, wls:[{lid}], mX, fss, iJ, bw, hFS, hMG, MG?, lsp?, sid}` |
| Từ chối | `{cmd, gid:204, mgs}` |
| 1304 | `{cmd:1304, gid:204, Js:[{b, J}] × 3}` |
| 1306 | `{cmd:1306, gid:204, iid, crd}` |
| 1309 | `{cmd:1309, gid:204}` |
| 1310 | `{cmd:1310, gid:204, J}` |

Cách điền:
- `fss` của 1300 luôn đủ **ba mức theo thứ tự stake** (lấy từ dòng hũ), mức không còn lượt thì để `fs: 0`.
- `ls` của `fss` là tiền tố có độ dài bằng số dòng của chuỗi.
- `MG`: vật 0 (đèn) của máy đổi thành `id: −1` ở cả `items` lẫn `stg` (HĐ 3.6; So luật A đồng ý).
- `bw` = `mX ≥ 100 ×` cược dòng và không nổ hũ (HĐ 9 câu 5, chờ chốt).
- `hFS` = lượt này trúng thêm lượt miễn phí.
- `iJ` cấp ngoài = lượt nổ.
- `lsp` = `{ex2:true, m}` khi được X2, theo cùng luật `Gamble.CanGamble` như Sunwin (SW:122).
- `sid` = id dòng `game.slot_spin`, như MP/KC đời B.

**D3 — Hai móc trên `IBigSlotWire`**, là thành viên mặc định của interface (làn Phương ngữ đề nghị):

| Móc | Mặc định | 2204 |
|---|---|---|
| `IReadOnlyList<JsonArray> SpunFrames(SlotSpinTaken spin)` | `[Spun(spin)]` | `[1310, 1302]` ở lượt nổ; `[1302]` ở lượt khác |
| `JsonArray? Stopped()` | `null` (Sunwin không trả lời 1309) | `{cmd:1309, gid:204}` |

`SlotSpinCommand` gọi `SpunFrames` thay `Spun` khi dây là `IBigSlotWire`. `SlotGambleStopCommand` trả `Stopped()` khi khác null.

**D4 — Nhiều khung một trả lời.**
- `ZoneRequest.Reply(IReadOnlyList<JsonArray> frames)` = `Connection.Enqueue(SocketConnection.Encode(Codec, [.. frames]))`.
- Cả cụm hoặc không gì: `Encode` mã hoá hết rồi mới xếp hàng (`SocketConnection.cs:160-170`).
- Thứ tự giữ nguyên ⇒ 1310 tới trước 1302.

**D5 — 1309.** Trả `Stopped()` sau lần thử thu, ở mọi nhánh của `SlotGambleStopCommand`; cả `Refuse` (quá ngân sách, bận) cũng trả.
- Không trả thì màn X2 nằm im (HĐ 3.7).
- Tiền không đi theo khung này: thu xong thì `317` đẩy số dư sau COMMIT (`LedgerBalancePublisher` đẩy mọi loại tham chiếu X2 ở mọi cổng,
  LBP:46).
- Thu không được thì ký quỹ vẫn của người chơi, lượt kế hoặc máy quét 2 phút trả về ví (Sunwin Q11).
- Chờ lead chốt cách hiểu quy tắc 19 (mục 5 câu 1).

**D6 — REST.**
- `SimmsJsonRest.History`: nhánh `vgs_204` → lịch sử của 2204. `game_your_bet` = `{symbols, betlines, paylines, wls, jpWL?, mnrws?, hFS?,
  iFS?}` (HĐ 3.12).
- `SimmsJsonRest.Boards`: nhánh `204` → lần nổ của 2204, `content` thêm `paylines` / `jpWL` và `iFS`.
- Chỉ thêm nhánh `game_id` trong đường `/history`, `/jackpot` có sẵn ⇒ không sửa Caddy hay `DeployConsistencyTests` (làn Phương ngữ, 15/12).
- `SlotPlayedSpin` / `SlotPopLine` thêm ô đọc từ cột có sẵn: `lines`, `paid_lines`, `bonus_won`, `free_spins_won`, `free_spin`,
  `jackpot_won`. Chỉ đọc; Sunwin bỏ qua ô mới.
- `wls` (tiền từng dòng) và `jpWL` tính lại từ `symbols` + `paid_lines` bằng hàm đọc dòng thuần của máy, không thêm cột (mục 5 câu 3).

**D7 — Những gì không phải làm.**
- Hũ sảnh 10000: dòng 204 tự đi theo `ClientGameId` (SB:32-34).
- `317` sau lượt quay: chính sách đời B đã đẩy (`BalancePushOf`, `WireDialect.cs:62-67`).
- Chơi thử 1307: dùng lại `SlotTrialCommand`; chỉ khung là của dây mới.
- Game đóng: lời từ chối "bảo trì" đã có (SC:249, 401).

## 3. Các bước (verify + đột biến)

Mọi test có DB chạy trên PostgreSQL thật (container của làn, 55461), từng lượt một, khi CPU < 50%. Không chạy trọn `SocketGatewayTests` /
`SocketProtocolTests`: chỉ lọc tên mới và các bài Thần Tài Sunwin.

1. **Dây và khung** (D1, D2, D3 phần `Subscribed` / `Spun` / `Trial` / `Picked` / `Jackpots`).
   - Verify (test có DB, khung JSON thật trên host đời B):
     - 1300 gid 204 được trả lời với `gid:204`, `fss` đủ 3 mức theo thứ tự stake, và `lss` khi có X2 dở;
     - 1302 lúc công tắc đóng ⇒ `{cmd:1302, gid:204, mgs:"Game đang tạm dừng…"}`; lúc mở ⇒ khung đủ ô; `wls[].lid` là lid của client;
     - 1307 không động tiền;
     - 1306 trả `iid` / `crd` với gid 204;
     - 1304 / 10000 mang 204, không bao giờ 2204;
     - host Sunwin không phục vụ 2204 (như bài 2202 hôm nay).
   - Verify Sunwin: chín bài Thần Tài Sunwin trong `SocketGatewayTests.BigSlots.cs` (cả hai mã hoá) xanh, không sửa dòng nào; băm vàng của
     các máy không đổi.
   - Đột biến, mỗi phép phải làm một bài đỏ:
     - (a) khung ghi `Machine.GameId` thay `ClientGameId`;
     - (b) bỏ mức `fs: 0`;
     - (c) không đổi đèn thành `−1`;
     - (d) thêm khoá `mgs` vào khung thành công;
     - (e) đăng ký dây 2204 ở bảng Sunwin.

2. **Lượt nổ: 1310 rồi 1302** (D3 `SpunFrames`, D4).
   - Verify:
     - test đơn vị `ZoneRequest.Reply(list)` ở **cả MessagePack lẫn JSON**: hai khung ra đúng thứ tự; một khung không mã hoá được ⇒ không
       khung nào ra;
     - test có DB trên socket thật (JSON): lệnh nổ của admin đặt Jackpot cho lượt kế ⇒ 1310 `J` = `jackpot_won` trong DB, tới **trước**
       1302 có `iJ` truthy; `317` tới sau với số dư bằng DB.
   - Đột biến: (a) đảo thứ tự ⇒ đỏ; (b) xếp hàng từng khung, khung thứ hai lỗi ⇒ bài "cả cụm" đỏ; (c) bỏ 1310 ⇒ đỏ.

3. **1309 có trả lời** (D3 `Stopped`, D5).
   - Verify (test có DB):
     - chọn một lần thắng rồi gửi 1309 ⇒ nhận `{cmd:1309, gid:204}`; lúc nhận, ký quỹ X2 đọc trong DB đã về 0 (trả lời đi **sau** COMMIT);
     - 1309 lúc chưa chọn lần nào ⇒ vẫn được trả lời, sổ không đổi;
     - ba lần thắng liền (chạm trần 3, máy tự trả) rồi 1309 ⇒ vẫn được trả lời, sổ không đổi thêm;
     - Sunwin: bài `An_x2_pick_answers_iid_and_crd_and_a_stop_pays_the_wallet_and_answers_nothing` xanh, không sửa.
   - Đột biến: (a) trả lời trước khi thu ⇒ bài "ký quỹ = 0 lúc nhận" đỏ; (b) để `Stopped()` mặc định của Sunwin trả khung ⇒ bài Sunwin đỏ;
     (c) bỏ trả lời ở nhánh lỗi ⇒ bài nhánh lỗi đỏ (ép lỗi bằng tắt sổ cái trong test).

4. **REST** (D6).
   - Verify (`Platform.Api.Tests`, PG thật):
     - `vgs_204` trả dòng có `symbols`, `betlines`, `paylines`, `wls`; `jpWL` chỉ ở lượt nổ; `mnrws` ở lượt có vòng thưởng; `hFS` / `iFS`
       đúng;
     - `game_id=204` trả `content.gameId` là số 204 và `paylines` / `jpWL`;
     - bài tính lại: trên mọi lượt mẫu (gồm lượt nổ, lượt miễn phí, lượt có vòng thưởng), Σ `wls` = tiền dòng của dòng sổ.
   - Đột biến: (a) bỏ `betlines` ⇒ đỏ; (b) gửi `jpWL: []` ở lượt không nổ ⇒ đỏ; (c) `gameId` thành chuỗi ⇒ đỏ; (d) hàm đọc dòng dùng bảng
     Sunwin ⇒ bài tính lại đỏ.

5. **e2e trên client thật** — `e2e/genb-bigslot-flow.mjs`, cùng khuôn `genb-txmd5-flow.mjs`:
   - Chạy: bản Go88 vá trên trang `genb-local.mjs`, công tắc 2204 mở **trên DB test**. Một lượt mỗi máy (khoá cổng 18699).
   - Các bước, qua nút của chính trang:
     1. vào Thần Tài;
     2. 1300 được trả lời, nhãn hũ hiện;
     3. quay ⇒ máy dừng, `mX` trên nhãn = `won` của dòng sổ, số dư = sổ;
     4. lượt nổ đặt bằng admin ⇒ màn nổ hũ in `J`;
     5. X2 chọn rồi "Dừng" ⇒ màn đóng;
     6. mở LSC và LSH ⇒ có dòng, bấm chi tiết không lỗi.
   - Chỉ JSON: client đời B chỉ nói JSON (HĐ 3.13 dòng 12).
   - Hitclub: một lượt `genb-bigslot-flow` với bản Hitclub, các bước 1–3.
   - Đột biến: chạy với `wls[].lid` dạng chuỗi ⇒ bước vẽ dòng ném lỗi trong trang ⇒ đỏ.

6. **Gói gửi lead**: §10 chín mục (commit, test, đột biến, migration "không có", `service_tags`, seam + bằng chứng Sunwin, e2e, quyết định,
   `doc_refs` + `git ls-files --eol`). Công tắc 2204 do lead / chủ mở sau deploy.

## 4. Tệp sẽ chạm

| Tệp | Việc | Bước |
|---|---|---|
| `backend/src/Platform.GameHost/Games/Slots/ThanTai/WildPops/ThanTaiWildPopsWire.cs` | mới: dây 2204 | 1–3 |
| `backend/src/Platform.Protocol/Slots/SimmsJsonBigSlotFrames.cs` | mới: khung đời B | 1–3 |
| `backend/src/Platform.GameHost/Games/Slots/SlotWires.cs` | `IBigSlotWire`: hai thành viên mặc định | 2, 3 |
| `backend/src/Platform.GameHost/Games/Slots/SlotCommands.cs` | `SlotSpinCommand` gọi `SpunFrames`; `SlotGambleStopCommand` trả `Stopped()` | 2, 3 |
| `backend/src/Platform.GameHost/Realtime/ZoneCommands.cs` | `ZoneRequest.Reply(IReadOnlyList<JsonArray>)` (tệp nóng, một khối riêng) | 2 |
| `backend/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs` | một dòng trong `SimmsJsonSlots` (tệp nóng) | 1 |
| `backend/src/Platform.Infrastructure/Games/Slots/SlotHistoryStore.cs` | thêm ô đọc cho lịch sử và lần nổ | 4 |
| `backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonRest.History.cs`, `SimmsJsonRest.Boards.cs` | nhánh `vgs_204`, `204` (tệp nóng) | 4 |
| `backend/tests/Platform.GameHost.Tests/SocketGatewayTests.GenerationBSlots.cs` (+ tệp mới cùng lớp nếu dài) | bài bước 1–3 | 1–3 |
| `backend/tests/Platform.GameHost.Tests/…` (test `ZoneRequest.Reply`) | bài hai mã hoá | 2 |
| `backend/tests/Platform.Api.Tests/…` | bài REST | 4 |
| `e2e/genb-bigslot-flow.mjs` | mới | 5 |
| `docs/cong/go88/HOP-DONG-SLOT-LON.md`, tệp này, `docs/NHAT-KY.md`, `docs/THUAT-NGU.md` nếu có khái niệm mới | cập nhật | mỗi bước |

Không chạm: `BigSlotFrames.cs`, các dây Sunwin, migration, Caddy, client.

## 5. Chưa chốt, cần lead

1. **1309 và quy tắc 19** (HĐ 9 câu 3). Đề xuất D5: trả lời ở mọi nhánh. Khung không mang tiền, nhưng popup "chúc mừng" của client in `crd`
   ngay cả khi lần thu chưa COMMIT.
2. **Đã chốt** (lead cổng 15/12): trần X2 2204 = 3 (So luật A `e007a507`; HĐ 3.7). Chạm trần thì máy tự trả vào ví; 1309 sau đó là "không
   có gì để thu" và vẫn được trả lời (bước 3 kiểm cả nhánh này).
3. **`wls` / `jpWL` tính lại hay lưu** (HĐ 9 câu 6). Đề xuất tính lại, không cần V609.
4. **Ngưỡng `bw`** (HĐ 9 câu 5). Đề xuất `mX ≥ 100 ×` cược dòng, không nổ hũ.
5. **1302 gửi lại** (HĐ 3.10): theo quyết định của HDMS §10 câu 2 cho Mini Slot.
6. **Thứ tự các bước**: 1 → 2 → 3 → 4 → 5, mỗi bước một commit. Bước 1 đóng luôn lỗi "máy quay mãi" hôm nay (HĐ mục 2), kể cả khi công tắc
   đóng. Có thể gửi riêng bước 1 nếu lead muốn đóng lỗi đó sớm.

## 6. Ý kiến các làn (nguyên văn tóm tắt)

**So luật A** (15/12):
- "Bảng dòng: mỗi bản có bảng riêng. Tầng dây không hoán vị lid." — `f5a7b30f`; RTP 93,582%, nổ 1/5.769 giữ nguyên.
- Hệ số khi ≥ 6 Bonus: "luật giữ như họ, tức {3,4,5}"; hai cửa còn lại là chuyện hiển thị của client.
- Trần X2: "hiện vẫn là 5 … Đề xuất của em gửi lead: 2204 dùng trần 3 cho khớp client." Sau đó: "Lead cổng đã chốt trần X2 của Thần Tài
  2204 = 3, theo client" (`e007a507`).
- "Ô kết thúc của vòng thưởng là id = −1: đổi ở tầng dây là đúng. Luật giữ đèn ở item 0."

**Phương ngữ** (15/12):
- "(a) đồng ý, (b) không ai giữ riêng các tệp đó, (c) không vướng gì bên em."
- Hai móc "nên là thành viên mặc định của interface".
- Lớp đặt ở `Games/Slots/ThanTai/WildPops`; không gọi tên `SocketDialects` từ `Games/**`; tên lớp không chứa chữ cổng.
- "ZoneRequest.Reply cho một lô: nên có một bài kiểm 1310 tới TRƯỚC 1302 trên socket thật, ở cả msgpack lẫn JSON nếu socket mini nói cả hai."
  - Plan: bài socket thật bằng JSON (client đời B chỉ nói JSON); bài `Reply(list)` ở cả hai mã hoá (bước 2).
- `SocketDialects.cs`, `ZoneCommands`, `SimmsJsonRest*.cs` là tệp nóng: "tự thêm một khối riêng, không xếp lại, rebase trước khi gửi".
