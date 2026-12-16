# Thiết kế — Nối Thần Tài 2204 vào host đời B (Go88, Hitclub)

Ngày: 2026-12-15 · Trạng thái: DUYỆT 15/12 — lead cổng duyệt plan (`a56c21b1`); các câu mục 5 đã chốt. Mã viết theo bước 1 → 5, mỗi bước
một commit; bước 1 gửi thành gói riêng, bước 2–5 là gói thứ hai. **Bước 1 xong** (lead soát ĐẠT 15/12, trên main). **Bước 2–5 xong** (viết
15/12 ở nhánh `portal/slot-lon-2204`; đưa lên repo này ở nhánh `game/slot2204` 16/12; kiểm, đột biến, e2e ở `docs/NHAT-KY.md` 16/12). Công
tắc 2204 vẫn đóng.

Mục lục:
- 1 Mục tiêu, phạm vi, điều kiện trước
- 2 Quyết định thiết kế
- 3 Các bước (verify + đột biến)
- 4 Tệp sẽ chạm
- 5 Câu đã chốt (lead cổng 15/12; câu 7–8 lead gốc 16/12)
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
- các móc mới trên `IBigSlotWire` có thân mặc định, trả đúng hành vi hôm nay;
- từ 15/12 Sunwin **đóng băng** (prod ở `f7abb04e`; main chỉ ra Hitclub/Go88). Mã dùng chung với Sunwin chỉ được **thêm**; luật nào của dây
  Sunwin mà 2204 cần thì **chép** sang dây 2204, không tách hàm chung (lead cổng 15/12). Bước 1 chép luật `lsp` (D2).

Điều kiện trước:
- Mã dựa trên gói 2204 của làn So luật A, gồm:
  - máy `ThanTaiWildPopsMachine`;
  - V608 (2204 có trên mọi host, đóng);
  - `f5a7b30f` (bảng dòng theo client);
  - `e007a507` (trần X2 = 3).
- Nền: gói đó đã vào main (Thần Tài T0–T6). Mã của làn đặt lên main `137850cb` (lead cổng 15/12; trước đó đặt tạm lên `4748470d` của
  `portal/thantai-on-chain`).
- Không cần số V hay EF mới (mục 5 câu 3); V609 và dải EF `20261215110000`–`115959` đã trả lại lead.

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

Cùng bảng nhận danh sách `unwired` = 205, 218, 224: game client đời B mở được mà host chưa có dây. Lệnh quay (1302) và chơi thử (1307) của
chúng được trả "Game đang tạm dừng…" thay vì im lặng (HĐ mục 2); 1300 của chúng vẫn không được trả lời (`SlotWireTable.IsUnwired`).

**D2 — Khung.** Một lớp Protocol mới `Platform.Protocol/Slots/SimmsJsonBigSlotFrames.cs`, chỉ chứa ô client đời B đọc (HĐ mục 3.3):

| Khung | Hình |
|---|---|
| 1300 | `{cmd, gid:204, lss:[{m, ex2, gs}]?, fss:[{b, fs, ls}] × 3}` |
| 1302 / 1307 | `{cmd, gid:204, sbs, wls:[{lid}], mX, fss, iJ, bw, hFS, hMG, MG?, lsp?, sid}` |
| Từ chối | `{cmd, gid:204, mgs}` |
| 1304 | `{cmd:1304, gid:204, Js:[{J, aid, b}] × 3}` — chính khung của mini slot (`SlotFrames.Jackpots`), client chỉ đọc `b`, `J` |
| 1306 | `{cmd:1306, gid:204, iid, crd}` |
| 1309 | `{cmd:1309, gid:204}` |
| 1310 | `{cmd:1310, gid:204, J}` |

Cách điền:
- `fss` của 1300 luôn đủ **ba mức theo thứ tự stake** (lấy từ dòng hũ), mức không còn lượt thì để `fs: 0`.
- `ls` của `fss` là tiền tố có độ dài bằng số dòng của chuỗi.
- `MG`: vật 0 (đèn) của máy đổi thành `id: −1` ở cả `items` lẫn `stg` (HĐ 3.6; So luật A đồng ý).
- `bw` = `mX ≥ 100 ×` cược dòng và không nổ hũ (HĐ 9 câu 5, đã chốt: luật của Sunwin).
- `hFS` = lượt này trúng thêm lượt miễn phí.
- `iJ` cấp ngoài = lượt nổ.
- `lsp` = `{ex2:true, m}` khi được X2, theo cùng luật `Gamble.CanGamble` như Sunwin (SW:122): biểu thức **chép** vào dây 2204
  (`ThanTaiWildPopsWire.Gambled`), dây Sunwin giữ nguyên.
- `sid` = id dòng `game.slot_spin`, như MP/KC đời B.

**D3 — Ba móc trên `IBigSlotWire`**, là thành viên mặc định của interface (làn Phương ngữ đề nghị):

| Móc | Mặc định | 2204 | Bước |
|---|---|---|---|
| `IReadOnlyList<JsonArray> SubscribedFrames(jackpots, freeSpins, gambling)` | `[Subscribed(…)]` | `[1300, 1304]` | 1 |
| `IReadOnlyList<JsonArray> SpunFrames(SlotSpinTaken spin)` | `[Spun(spin)]` | `[1310, 1302]` ở lượt nổ; `[1302]` ở lượt khác | 2 |
| `JsonArray? Stopped()` | `null` (Sunwin không trả lời 1309) | `{cmd:1309, gid:204}` | 3 |

- `SubscribedFrames` thêm ở bước 1: client đời B không đọc `Js` của 1300, nút mức chỉ chạy khi đã có 1304 (TTC:564), mà phía ta chỉ đẩy 1304
  khi hũ đổi (HĐ 3.3) ⇒ 1300 phải đi kèm 1304. `SlotSubscribeCommand` gọi nó thay `Subscribed` khi dây là `IBigSlotWire`.
- `SlotSpinCommand` gọi `SpunFrames` thay `Spun` khi dây là `IBigSlotWire`. `SlotGambleStopCommand` trả `Stopped()` khi khác null.
- `SlotTrialSpin` thêm `FreeSpinsWon` (bước 1): `hFS` của 1307 là "lượt này trúng thêm lượt miễn phí", không phải số lượt còn lại.

**D4 — Nhiều khung một trả lời** (làm ở bước 1, vì 1300 + 1304 cần nó trước 1310 + 1302).
- `ZoneRequest.Reply(IReadOnlyList<JsonArray> frames)` = `Connection.Enqueue(SocketConnection.Encode(Codec, [.. frames]))`.
- Cả cụm hoặc không gì: `Encode` mã hoá hết rồi mới xếp hàng (`SocketConnection.cs:160-170`).
- Thứ tự giữ nguyên ⇒ 1300 tới trước 1304, 1310 tới trước 1302.

**D5 — 1309.** Trả `Stopped()` sau lần thử thu, ở mọi nhánh của `SlotGambleStopCommand`; cả `Refuse` (quá ngân sách, bận) cũng trả.
- Không trả thì màn X2 nằm im (HĐ 3.7).
- Tiền không đi theo khung này: thu xong thì `317` đẩy số dư sau COMMIT (`LedgerBalancePublisher` đẩy mọi loại tham chiếu X2 ở mọi cổng,
  LBP:46).
- Thu không được thì ký quỹ vẫn của người chơi, lượt kế hoặc máy quét 2 phút trả về ví (Sunwin Q11).
- Lead cổng chốt 15/12: trả lời ở mọi nhánh, kèm hai bài kiểm ở bước 3 (mục 5 câu 1).

**D6 — REST.**
- `SimmsJsonRest.History`: nhánh `vgs_204` → lịch sử của 2204. `game_your_bet` = `{symbols, betlines, paylines, wls, jpWL?, mnrws?, hFS?,
  iFS?}` (HĐ 3.12).
- `SimmsJsonRest.Boards`: nhánh `204` → lần nổ của 2204, `content` thêm `paylines` / `jpWL` và `iFS`.
- Chỉ thêm nhánh `game_id` trong đường `/history`, `/jackpot` có sẵn ⇒ không sửa Caddy hay `DeployConsistencyTests` (làn Phương ngữ, 15/12).
- `SlotPlayedSpin` / `SlotPopLine` thêm ô đọc từ cột có sẵn: `lines`, `paid_lines`, `bonus_won`, `free_spins_won`, `free_spin`,
  `jackpot_won`. Chỉ đọc; Sunwin bỏ qua ô mới.
- `wls` (tiền từng dòng) và `jpWL` tính lại từ `symbols` + `paid_lines` bằng hàm đọc dòng thuần của máy, không thêm cột (mục 5 câu 3).
- **Lúc làm (bước 4)** khác plan ở bốn chỗ:
  - Kho thêm **hai hàm đọc mới**: `ReadBigHistoryAsync` / `ReadBigPopLinesAsync`, trả `SlotBigPlayedSpin` / `SlotBigPopLine`. Không mở rộng
    `SlotPlayedSpin` / `SlotPopLine` và câu SQL Sunwin đang đọc, vì Sunwin đóng băng: mã chung chỉ thêm (mục 1).
  - Đọc lại chạy như kho đọc lại một lượt: `machine.Evaluate(symbols, stake, lines).AgainstPool(jackpot_won)` (SSS:557). Chỉ hiện khi khớp
    sổ: cùng dòng, cùng thứ tự với `paid_lines`; tiền các dòng = `won`; có một dòng nổ khi và chỉ khi `jackpot_won > 0`. Không khớp ⇒ bỏ
    `wls`, `jpWL` của lượt nổ là `[]`. Dòng đó vẫn hiện, không làm hỏng cả trang.
  - Lần nổ đã nén (`slot_pop_kept`) không còn `lines` ⇒ dòng nổ đọc trên cả 25 dòng (HĐ 3.12). Dòng hiện ra luôn là một dòng nổ thật
    trên lưới đó; khi lưới có hai dòng nổ mà người chơi không chơi dòng thấp hơn thì dòng hiện có thể khác dòng đã trả. Cách khác: `jpWL: []`
    cho lần nổ đã nén. **Lead gốc chọn cách này (K1) 16/12** (mục 5 câu 7).
  - Bài kiểm đặt ở `Platform.Identity.Tests` (`GenBBigSlotHistoryTests`), cạnh các bài REST đời B có sẵn (`GenBBetHistoryTests`,
    `GenBBoardsTests`), không ở `Platform.Api.Tests`.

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
   - Thêm nếu rẻ (lead cổng 15/12): nếu client Tây Du Ký (218), Bóng Đá (205), Mèo Tài Lộc (224) đọc cùng hình từ chối `{cmd, gid, mgs}`
     cho lệnh quay thì host đời B trả "Game đang tạm dừng…" cho các gid đó thay vì im lặng. Mỗi game một hình khác nhau thì bỏ, ghi vào HĐ
     là việc sau.
   - Verify Sunwin: chín bài Thần Tài Sunwin trong `SocketGatewayTests.BigSlots.cs` (cả hai mã hoá) xanh, không sửa dòng nào; băm vàng của
     các máy không đổi.
   - Đột biến, mỗi phép phải làm một bài đỏ:
     - (a) khung ghi `Machine.GameId` thay `ClientGameId`;
     - (b) bỏ mức `fs: 0`;
     - (c) không đổi đèn thành `−1`;
     - (d) thêm khoá `mgs` vào khung thành công;
     - (e) đăng ký dây 2204 ở bảng Sunwin.
   - Thêm khi làm (1300 cần 1304, D3 và D4 kéo về bước 1):
     - verify: 1300 của 204 được trả lời bằng hai khung, 1300 rồi 1304 với ba dòng hũ; 1302 / 1307 của 205, 218, 224 được trả "Game đang
       tạm dừng…" và không có dòng `slot_spin` nào;
     - verify `ZoneRequest.Reply(list)` ở **cả MessagePack lẫn JSON** (`ZoneRequestReplyTests`): hai khung ra đúng thứ tự; hàng gửi chỉ còn
       chỗ cho một khung ⇒ cả cụm bị từ chối, hàng gửi không nhận khung nào; một khung không mã hoá được (`mX` > 2^53 − 1) ⇒ ném lỗi, hàng
       gửi rỗng;
     - đột biến (f) `SubscribedFrames` bỏ 1304; (g) `unwired: []`; (j) `Reply(list)` xếp hàng từng khung; (k) `lsp` có cả ở lượt nổ.
   - Kết quả: mục 3 bước 1 trong `docs/NHAT-KY.md` (15/12).

2. **Lượt nổ: 1310 rồi 1302** (D3 `SpunFrames`, D4).
   - Verify:
     - `ZoneRequest.Reply(list)` đã có bài ở bước 1;
     - test có DB trên socket thật (JSON): lệnh nổ của admin đặt Jackpot cho lượt kế ⇒ 1310 `J` = `jackpot_won` trong DB, tới **trước**
       1302 có `iJ` truthy; `317` tới sau với số dư bằng DB.
   - Đột biến: (a) đảo thứ tự ⇒ đỏ; (c) bỏ 1310 ⇒ đỏ. ((b) "xếp hàng từng khung" đã làm ở bước 1, phép (j).)
   - **Xong 15/12**: bài socket thật đi cả socket bài (317). Đột biến (a), (c), thêm (m) "lệnh không gọi `SpunFrames`" và (k) "`lsp` ở lượt
     nổ": đều đỏ (`docs/NHAT-KY.md`).

3. **1309 có trả lời** (D3 `Stopped`, D5).
   - Verify (test có DB):
     - chọn một lần thắng rồi gửi 1309 ⇒ nhận `{cmd:1309, gid:204}`; lúc nhận, ký quỹ X2 đọc trong DB đã về 0 (trả lời đi **sau** COMMIT);
     - nhánh lỗi (ép lỗi sổ cái lúc thu) ⇒ vẫn nhận `{cmd:1309, gid:204}`, ký quỹ X2 còn nguyên; rồi máy quét hoặc lượt quay kế trả đủ về ví
       (đếm trên DB: ký quỹ về 0, ví tăng đúng số đó, đúng một lần) — điều kiện của lead cổng 15/12;
     - 1309 lúc chưa chọn lần nào ⇒ vẫn được trả lời, sổ không đổi;
     - ba lần thắng liền (chạm trần 3, máy tự trả) rồi 1309 ⇒ vẫn được trả lời, sổ không đổi thêm;
     - Sunwin: bài `An_x2_pick_answers_iid_and_crd_and_a_stop_pays_the_wallet_and_answers_nothing` xanh, không sửa.
   - Đột biến: (a) trả lời trước khi thu ⇒ bài "ký quỹ = 0 lúc nhận" đỏ; (b) để `Stopped()` mặc định của Sunwin trả khung ⇒ bài Sunwin đỏ;
     (c) bỏ trả lời ở nhánh lỗi ⇒ bài nhánh lỗi đỏ (ép lỗi bằng tắt sổ cái trong test).
   - **Xong 15/12**. Nhánh lỗi ép bằng `REVOKE UPDATE (status) ON game.slot_gamble FROM platform_app` (lỗi 42501, không thử lại). (a), (b),
     (c) đỏ. Nhánh `Refuse` (quá ngân sách / chưa đăng nhập) cũng trả 1309 nhưng chưa có bài riêng.

4. **REST** (D6).
   - Verify (`Platform.Identity.Tests`, PG thật — xem D6 "Lúc làm"):
     - `vgs_204` trả dòng có `symbols`, `betlines`, `paylines`, `wls`; `jpWL` chỉ ở lượt nổ; `mnrws` ở lượt có vòng thưởng; `hFS` / `iFS`
       đúng;
     - `game_id=204` trả `content.gameId` là số 204 và `paylines` / `jpWL`;
     - bài tính lại: trên mọi lượt mẫu (gồm lượt nổ, lượt miễn phí, lượt có vòng thưởng), Σ `wls` = tiền dòng của dòng sổ.
   - Đột biến: (a) bỏ `betlines` ⇒ đỏ; (b) gửi `jpWL: []` ở lượt không nổ ⇒ đỏ; (c) `gameId` thành chuỗi ⇒ đỏ; (d) hàm đọc dòng dùng bảng
     Sunwin ⇒ bài tính lại đỏ.
   - Thêm lúc làm: (e) bỏ `AgainstPool` khi đọc lại; (f) lần nổ đã nén đọc trên không dòng nào thay vì cả 25; (h) bỏ phép so khớp sổ. Kết
     quả ở `docs/NHAT-KY.md`.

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
   - **Xong 16/12**: Go88 6 bước PASS, Hitclub 3 bước PASS; đột biến `lid` chuỗi đỏ (`TypeError … 'stopAllActions'`). Lỗi LD1 của bản Go88
     `b29a73f3` (không thuộc game này) được miễn như ở `genb-flow.mjs` (`docs/NHAT-KY.md` 16/12).

6. **Gói gửi lead**: §10 chín mục (commit, test, đột biến, migration "không có", `service_tags`, seam + bằng chứng Sunwin, e2e, quyết định,
   `doc_refs` + `git ls-files --eol`). Công tắc 2204 do lead / chủ mở sau deploy.

## 4. Tệp sẽ chạm

| Tệp | Việc | Bước |
|---|---|---|
| `backend/src/Platform.GameHost/Games/Slots/ThanTai/WildPops/ThanTaiWildPopsWire.cs` | mới: dây 2204 | 1–3 |
| `backend/src/Platform.Protocol/Slots/SimmsJsonBigSlotFrames.cs` | mới: khung đời B | 1–3 |
| `backend/src/Platform.GameHost/Games/Slots/SlotWires.cs` | `IBigSlotWire`: ba thành viên mặc định; `SlotTrialSpin.FreeSpinsWon`; `SlotWireTable` nhận `unwired` | 1–3 |
| `backend/src/Platform.GameHost/Games/Slots/SlotCommands.cs` | 1300 gọi `SubscribedFrames`; quay / chơi thử gid `unwired` ⇒ "bảo trì"; `SlotSpinCommand` gọi `SpunFrames`; `SlotGambleStopCommand` trả `Stopped()` | 1–3 |
| `backend/src/Platform.GameHost/Realtime/ZoneCommands.cs` | `ZoneRequest.Reply(IReadOnlyList<JsonArray>)` (tệp nóng, một khối riêng) | 1 |
| `backend/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs` | một dòng trong `SimmsJsonSlots` + `unwired: [205, 218, 224]` (tệp nóng) | 1 |
| `backend/src/Platform.Infrastructure/Games/Slots/SlotHistoryStore.cs` | thêm hai hàm đọc của slot lớn đời B (không sửa câu Sunwin đọc) | 4 |
| `backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonRest.History.cs`, `SimmsJsonRest.Boards.cs` | nhánh `vgs_204`, `204` (tệp nóng, một dòng mỗi tệp) | 4 |
| `backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonRest.BigSlotHistory.cs` (mới), `SimmsJsonWireModels.cs` | đọc lại dòng, `BigSlotYourBet`, hai ô tuỳ chọn của dòng nổ | 4 |
| `backend/tests/Platform.GameHost.Tests/SocketGatewayTests.GenerationBBigSlots.cs` (mới, cùng lớp partial) | bài bước 1–3 | 1–3 |
| `backend/tests/Platform.GameHost.Tests/ZoneRequestReplyTests.cs` (mới) | bài `ZoneRequest.Reply` hai mã hoá | 1 |
| `backend/tests/Platform.Identity.Tests/GenBBigSlotHistoryTests.cs` (mới) | bài REST | 4 |
| `e2e/genb-bigslot-flow.mjs` (mới), `e2e/genb-local.mjs` (pha `bigslot-flow`) | e2e | 5 |
| `docs/cong/go88/HOP-DONG-SLOT-LON.md`, tệp này, `docs/NHAT-KY.md`, `docs/THUAT-NGU.md` (bước 1: một dòng `IsUnwired` / `SubscribedFrames` / `Reply(list)`) | cập nhật | mỗi bước |

Không chạm: `BigSlotFrames.cs`, các dây Sunwin, migration, Caddy, client.

## 5. Câu đã chốt (lead cổng 15/12; câu 7–8 lead gốc 16/12)

1. **1309 trả lời ở MỌI nhánh (D5): đồng ý.** Lý do của lead: quy tắc 19 cấm báo "thành công" khi tiền có thể mất vì bên kia ngừng gửi lại.
   Ở đây 1309 không mang tiền và client không gửi lại gì. Thu không được thì ký quỹ X2 vẫn là của người chơi, máy quét chắc chắn trả về ví
   ⇒ popup không nói dối về tiền. Điều kiện, ở bước 3:
   - (a) nhánh thành công trả lời SAU COMMIT: bài "ký quỹ = 0 lúc nhận";
   - (b) bài nhánh lỗi: ép lỗi sổ cái ⇒ vẫn trả 1309, ký quỹ còn nguyên, rồi máy quét / lượt kế trả đủ về ví (đếm DB).
2. **Trần X2 2204 = 3** (So luật A `e007a507`; HĐ 3.7). Chạm trần thì máy tự trả vào ví; 1309 sau đó là "không có gì để thu" và vẫn được
   trả lời (bước 3 kiểm cả nhánh này).
3. **`wls` / `jpWL` tính lại** từ `symbols` + `paid_lines` bằng bảng dòng của chính bản 2204; không lưu, không V609. Đột biến bước 4 (d) giữ.
4. **Ngưỡng `bw`**: ô chỉ để hiển thị, không đụng tiền. Lead: dây Sunwin của 204 đã có luật thắng lớn thì dùng ĐÚNG luật đó.
   - **Nhánh đã chọn: luật của Sunwin.** Client Sunwin Thần Tài tự tính "thắng lớn khi `mX ≥ 100 × b` và không nổ hũ"
     (`slot_thantai` `ASFullScreenGameView.ts:536` ở client hiện tại; HDSL dòng 90 ghi `TT:531`, lệch vì vá client #34 và #60a). Backend
     dùng cùng ngưỡng ở `TrialDraw.BigWinStakes` = 100. Host đời B gửi `bw` truthy đúng khi điều kiện đó đúng.
5. **1302 gửi lại**: theo HDMS §10 câu 2, như Mini Slot.
6. **Thứ tự 1 → 5**, mỗi bước một commit. Gói bước 1 gửi RIÊNG để đóng sớm lỗi "quay mãi" của 204 (HĐ mục 2); bước 2–5 là gói thứ hai.
   Docs này đi cùng gói bước 1.
7. **Lần nổ đã nén trong LSH 204** (lead gốc 16/12, đợt 3): **K1** — dòng nổ đọc trên cả 25 dòng từ `symbols` mà `slot_pop_kept` còn giữ.
   Điều kiện của lead: đọc được từ dữ liệu còn lưu và tất định (hàm đọc dòng của máy là hàm thuần), không đổi bảng hay cách nén của P7b.
   Không đạt thì chuyển K2 (`jpWL: []`).
8. **Để việc sau** (lead gốc 16/12): dòng "Game X2" trong LSC (HĐ 3.12); bài riêng cho nhánh `Refuse` của 1309.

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
