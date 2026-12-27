# Thiết kế: Hắc Thoại Ngộ Không (621) trên ngăn xếp slot cc30

Ngày: 2026-12-27 · Trạng thái: **XONG phần server** (phiếu 36, gói 1–3: luật, dây, migration, sảnh, lịch sử, admin; bốn lỗi do bài
chơi thử tìm ra đã vá — §12). Bài chơi thử trên client còn đang chạy ở hai cổng. Dây: [`HOP-DONG-NGO-KHONG.md`](HOP-DONG-NGO-KHONG.md). Ngăn xếp
dùng chung: [`../../THIET-KE-SLOT-CC30.md`](../../THIET-KE-SLOT-CC30.md). Danh mục chỗ phải chạm:
[`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).

Mục lục: 1 Quyết định · 2 Luật thuần · 3 Phiên và bước · 4 Cược, hũ, tỉ lệ trả · 5 Bảng DB · 6 Can thiệp của admin ·
7 Danh sách hũ công khai · 8 Trang quản trị · 9 Lịch sử · 10 Đối soát và nén · 11 Kiểm thử · 12 Còn lại

## 1. Quyết định

| Chỗ | Chọn gì | Vì sao |
|---|---|---|
| Tầng | Bản thứ hai của họ cc30, **không** tầng mới | `THEM-SLOT-KTEK.md` §1: luật + khung + một nhúm dòng khai báo |
| Biến thể dây | `Cc30SlotDialect.Short` (B) | `Config9831.js:131` `USE_SHORT_PARAM: true` |
| Ký quỹ / tham chiếu | `AccountKind.Cc30SlotJackpot = 67`, `LedgerReferenceKind.Cc30SlotSession = 25` | của cả họ, có cột `game_id` |
| Mức cược | **mười một** (`1`…`9`, `a`, `b`) | `Config9831.js:83-95`; V1000 nới bốn `CHECK` của họ lên 1..11 |
| Quỹ hũ | một GRAND **mỗi mức cược** | khoá sảnh mang mức (`9831_<mức>_GRAND`) |
| Migration | `V1001_ngokhong.sql`, mốc EF `20261228201000` | dải của phiếu 36 |

## 2. Luật thuần (`backend/src/Games.Slots/NgoKhong/**`, không I/O)

Bốn tệp, không đồng hồ, không RNG tự tạo (`CLAUDE.md` §8):

- `NgoKhongSymbols.cs` — mã ký hiệu, bảng trả, 1.024 cách (`WaysTable`), tên trên dây, thưởng của sáu Yêu Vương;
- `NgoKhongReels.cs` — trọng số rút: ký hiệu trả thưởng, tiểu yêu và thưởng của chúng, Scatter, Ngộ Không và phân thân, Yêu
  Vương nào ra, Nhị Lang Thần, đòn thường / Chí Mạng;
- `NgoKhongSpin.cs` — một bàn: thắng dòng, quái, đòn, ô bị phá, máu còn lại; thuần hàm;
- `NgoKhongGame.cs` — `ICc30Slot`: phiên, các pha (`Finished` / `FreeSpin` / `Respin`), lệnh admin, `ReadGrid` cho trang quản trị.

Luật, theo ảnh luật trong bundle:

| | |
|---|---|
| Ma trận | 5 cuộn × 4 hàng, **1.024 cách**, trả từ cuộn 1 sang phải, mỗi ký hiệu chỉ trả chuỗi dài nhất (`9831_Info_5.png`) |
| Bảng trả (5/4/3 cuộn, xu) | Giáp 100/50/25 · Mũ 60/30/15 · Giày 40/20/10 · Mặt nạ 20/10/5 · Thạch thú 10/6/3 · Chuông 8/5/2 (`9831_Info_4.png`) |
| Wild | Ngộ Không `K`, **chỉ cuộn 2-3-4**, tối đa một trên bàn; đánh là **phá sạch tiểu yêu**, mỗi con rơi thưởng nóng (`9831_Info_1.png`) |
| Nổ dây chuyền | ô bị phá biến mất, ô trên rơi xuống, ký hiệu mới vào từ trên (`9831_Info_1.png`) |
| 🔴 Phá thì không trả dòng | bước nào PHÁ được quái thì **chỉ** trả thưởng của các ô bị phá, không tính cách nào cả; bước chỉ trừ máu (không chết con nào) vẫn trả dòng bình thường. Ảnh luật không nói; bản ghi TDATA nói — `pl` và `tw` không bao giờ cùng có mặt trong 43 bước (`HOP-DONG-NGO-KHONG.md` §4) |
| Vòng miễn phí | 3/4/5 Scatter ⇒ **5/7/10** lượt (`9831_Info_2.png`) |
| Yêu Vương | sáu con **lần lượt**, mỗi con **3 máu**; giết được thì thưởng nóng ×10 / ×14 / ×24 / ×50 / ×70 / ×100 lượt cược và **+3 lượt miễn phí**; không giết xong trong một lượt thì lượt sau **hồi đầy máu** |
| Phân thân · Chí Mạng | Ngộ Không có thể thành 2–3 bản; đòn Chí Mạng giết Yêu Vương **ngay** (`9831_Info_2.png`) |
| Nhiệm vụ ẩn | Nhị Lang Thần `B` hiện ngẫu nhiên trong vòng miễn phí, 3 máu như Yêu Vương; **đánh bại thì giá trị khởi tạo Hũ ×3** (`9831_Info_3.png`) |
| Hũ | giết đủ sáu Yêu Vương ("Lục Căn") ⇒ **NỔ HŨ** (`9831_Info_3.png`) |

Chỗ ảnh luật **không** nói — tỉ lệ ra từng ký hiệu, tỉ lệ ra Scatter, tỉ lệ ra Ngộ Không, phân thân, thưởng của tiểu yêu, Yêu
Vương nào hiện, tỉ lệ trượt đòn — chọn cho ra 95 %; số chọn ghi ở `NgoKhongReels.cs` và tóm ở §4.

## 3. Phiên và bước

Một **phiên** = một lượt quay tính tiền + mọi lượt nó mở (nổ dây chuyền, vòng miễn phí, nổ dây chuyền trong vòng miễn phí). Mỗi
bước là một dòng `game.cc30_slot_step`. Pha đổi bằng `Advance(state, command, …)`:

- `Respin` (lệnh 5) khi bàn vừa phá được ô nào;
- `FreeSpin` (lệnh 3) khi còn lượt miễn phí;
- hết cả hai thì phiên `Finished`.

Máu Yêu Vương giữ qua **chuỗi nổ dây chuyền** và hồi đầy ở **lượt miễn phí** mới — đúng chú thích (*) của `9831_Info_2.png`.

## 4. Cược, hũ, tỉ lệ trả

- Một lượt = **50 xu**; giá xu `20 · 40 · 60 · 100 · 200 · 400 · 600 · 1.000 · 2.000 · 10.000 · 20.000`; một bậc cược thêm, khoá `"0"`.
- Hũ: một GRAND mỗi mức, mầm **20.000 xu của mức** (= 400 lượt cược), góp **1 %** mỗi lượt tính tiền. Vì mầm và góp đều tính theo
  xu của chính mức ấy, **tỉ lệ trả như nhau ở cả mười một mức** — bài đo chạy ở mức rẻ nhất và đắt nhất để chứng minh điều đó.
- Thưởng Nhị Lang Thần = **2 × mầm**, nhà cái chịu (`JackpotPop.Boost`), trả cùng lúc nổ hũ ⇒ người chơi nhận đúng "gấp ba mầm".
- Tỉ lệ trả đo bằng mô phỏng (`NgoKhongRtpTests`), không có công thức đóng: nổ dây chuyền và máu Yêu Vương làm chuỗi phụ thuộc
  nhau. **Đo 30.000.000 lượt mỗi đầu thang, 27/12/2026:**

| Mức | Tổng | Lượt tính tiền | Bước sau | Quỹ hũ | Hai mầm nhà cái |
|---|---:|---:|---:|---:|---:|
| `b0` (đắt nhất) | **95,3475 % ± 0,1651 %** | 70,2375 % | 21,0527 % | 3,6119 % | 0,4453 % |
| `10` (rẻ nhất) | **95,3411 % ± 0,1658 %** | 70,2231 % | 21,0267 % | 3,6219 % | 0,4693 % |

  Hai đầu lệch nhau 0,0064 điểm — bằng một phần hai mươi lăm sai số của chính một lần đo — đúng như một quỹ gieo và góp bằng xu của chính
  mức ấy phải cho ra. Trong hai phần đầu: **quái trả 12,92 %**, **các cách trả 78,37 %**. Vòng miễn phí mở **1 trong 247** lượt,
  chạy 8,87 lượt miễn phí và 9,71 lượt quay lại, giết 1,261 Yêu Vương; nổ hũ **1 trong 15.314** lượt tính tiền; Nhị Lang Thần
  chết trong 6.126 phiên.

- Thang đợt đầu đặt 95 % **trước khi** đọc ra luật "phá thì không trả dòng" (§2) và **trước khi** đếm lại 43 bàn của bản ghi.
  Hai điều đó kéo tỉ lệ xuống 95,15 → 90,0 → 87,4 %; bù lại bằng **trọng số cuộn**, thứ duy nhất client không ấn định. Bản ghi có
  757 ô ký hiệu trả tiền (7:151, 4:141, 5:136, 3:120, 6:113, 2:96) — **phẳng hơn nhiều** so với thang 3:1 đoán lúc đầu; mỗi trọng
  số bây giờ nằm trong **1,1 độ lệch chuẩn** của bản đếm đó (`NgoKhongReels.Paying`).

## 5. Bảng DB

Không bảng mới. `V1001_ngokhong.sql` chỉ thêm dòng:

- `game.cc30_slot_pool`: 11 dòng GRAND của gid 621, `seed = 20000 × xu của mức`, `contribution_bp = 100`;
- `game.game_switch`: gid 621, **đóng** (lead mở sau khi deploy);
- `game.session_game`: gid 621.

V1000 (gói 1) đã nới bốn `CHECK` của họ từ 1..10 lên 1..11 — mức `b` là của bản này.

## 6. Can thiệp của admin (sandbox, `docs/TINH-NANG-CHO-PHEP.md`)

Ba lệnh, đúng thứ tự trang hiện (`NgoKhongOrders`):

| Mã | Nghĩa |
|---|---|
| `1:4` | Nổ hũ GRAND — lượt tính tiền mở vòng miễn phí, vòng ấy giết đủ sáu Yêu Vương |
| `2` | Vòng quay miễn phí |
| `3` | Không trúng gì |

Mọi lệnh áp được lên **mọi** mức cược (`Fits`). Auto thua dùng của họ (`Cc30SlotLevers.AutoLoseBp`), chỉ hiện ở mục Auto thua.

## 7. Danh sách hũ công khai

Ô sảnh `kts_9831`: một hàng **mỗi mức cược**, khoá `9831_<mức>_GRAND` (`Cc30LobbyTiles`). Game đóng thì không có
hàng nào — ô giữ nhãn mặc định của client, không bịa số 0.

## 8. Trang quản trị

Một mục ở `Platform.Admin/web/src/cc30Slots.ts` (gid 621) + 18 ảnh ký hiệu ở `web/public/cc30/621/`, nguồn ghi ở `SOURCES.md` của
thư mục ấy. Không endpoint mới.

## 9. Lịch sử

- Lịch sử của họ: `getHistoryUserSpins` / `…Summary` / `…Details`, khung ở `NgoKhongFrames`.
- Lịch sử sảnh: mã ván `NK<id>` (`HistoryWords.Cc30CodeOf`), lời kể `HistoryWords.Cc30Result` — "Vòng Quay Miễn Phí" và
  "Lục Căn - nổ hũ GRAND".
- Lịch sử chung: `[621] = new("kts_9831")`, tên lấy của `HistoryWords`.

## 10. Đối soát và nén

Của họ, không thêm câu nào: `Cc30SlotReconciliation` đọc theo `game_id`; nén 30 ngày giữ các lần nổ.

## 11. Kiểm thử

| Bộ | Bài |
|---|---|
| `Games.Slots.Tests` | `NgoKhongRulesTests` (bảng trả theo ảnh luật, 1.024 cách, wild chỉ cuộn 2-3-4, **phá thì không trả dòng**, máu và hồi máu, lệnh nổ hũ chạy **50 hạt giống**), `NgoKhongRtpTests` (tỉ lệ trả) |
| `Platform.GameHost.Tests` | `NgoKhongFramesTests` — so **từng ô** với TDATA, kể cả `trialJpl` |
| `Platform.Ledger.Tests` | `Cc30SlotSchemaTests` — mầm hũ của 621 khớp `NgoKhongGame.Pools` |
| `Platform.Identity.Tests` | `*Cc30Slot*`, `GenBAllGamesGuardTests`, `SlotSectionAdminTests` |
| `e2e` | `genb-ngokhong-flow.mjs` — một lượt chơi thật trên client của chính cổng: sảnh → ô → quay trả 0 → hai lượt server tự rút → vòng miễn phí → **thoát giữa chừng vào lại** → nổ hũ → lịch sử cược + chi tiết (đi tới **đúng trang nổ hũ**: bấm hàng của nó rồi mũi tên respin) → lịch sử hũ → về sảnh → **vào lại rồi ra lần hai** → đối chiếu sổ; thêm phép kiểm **hình trên bàn** (mọi lần đọc cảnh đều dồn vào, báo ở cuối với các phép kiểm chung). 🔴 **Ba bước cần bản client `2712b` trở lên**: "mọi ký hiệu có hình" (AK1), "về sảnh" và "vào lại rồi ra lần hai" (NK1) — trên `hitclub-2712z` / `go88-2712z` chúng ĐỎ vì lỗi của bản build, không phải của dây; xem §12. `cc30slot-admin.mjs` với `E2E_CC30_GAME=621` — trang quản trị, ba lệnh, lưới của năm phiên gần nhất |

**Đột biến đã thử** (27/12, `CLAUDE.md` §4): bỏ `kills` trong `NgoKhongPlay.Read` — tức lệnh nổ hũ không còn bắt đòn phải là Chí Mạng
trúng — thì `The_sixth_yeu_vuong_pops_the_jackpot_and_nothing_else_does` đỏ ngay ở hạt giống 0: *"The ordered jackpot popped 0 times
on seed 0, killing 5"*. Khôi phục rồi dựng lại bằng `--no-incremental` thì 36/36 xanh. Đây không phải đột biến bịa ra: **lỗi thật**
— bản đầu chỉ đặt Ngộ Không lên bàn chứ không ép đòn, nên khi vòng miễn phí ngắn lại (đếm lại quái theo bản ghi) thì **lệnh nổ hũ
của admin không nổ nữa**. Bài cũ chỉ chạy MỘT hạt giống nên suýt bỏ lọt; giờ chạy 50.

Đột biến thứ hai (cùng ngày, cho bản vá "`fg` của phiên nợ respin" dưới đây): tắt phép đổi lệnh trong `Cc30SlotSessionStore.AdvanceAsync`
(`false &&` trước điều kiện) thì `A_free_spin_asked_of_a_session_that_owes_a_respin_plays_the_respin` đỏ ở `Assert.NotNull` của bước —
server từ chối đúng như trước khi vá. Khôi phục bằng **ghi tệp mới** (không `cp -p`, mtime phải mới) rồi dựng `--no-incremental`.

**Sáu lỗi chỉ lần chạy thật mới bắt được** (gói 3, 27/12) — mọi bài đơn vị vẫn xanh suốt:

- 🔴 **Vào lại giữa vòng miễn phí thì phiên treo.** Kịch bản resume của client nhánh theo "còn lượt miễn phí"
  (`K/T578/MainGameWriter9831.js:12-85` → `makeScriptEnterFree` khi `subState` 82) và kết bằng một `fg`; chỉ bàn **hết** lượt miễn
  phí mới đi nhánh `makeScriptRespinGame` (`rg`). Bàn đang nợ nổ dây chuyền mà client xin `fg` thì server từ chối ⇒ phiên mở mãi,
  client xin lại hai lần mỗi giây. Sửa ở cửa chung của họ (`Cc30SlotSessionStore.AdvanceAsync`): **phiên nợ gì mới là sự thật**,
  tên lệnh chỉ là ý của client — `fg` hỏi một phiên đang nợ respin thì chơi **respin**, và bước ghi đúng là respin. `Answered`
  nhận respin là câu trả lời cho `fg` nên lần gửi lại cùng `cId` không bị từ chối. Bài:
  `Cc30SlotSessionStoreTests.A_free_spin_asked_of_a_session_that_owes_a_respin_plays_the_respin` (PG thật).
- **Lưới của trang admin không có "mark"**: `ReadGrid` từng đánh dấu ô có tiểu yêu, nhưng tiểu yêu (21/22/23), Yêu Vương (31–36)
  và Nhị Lang Thần (40) **là ký hiệu riêng** — ô đã tự vẽ. `mark` dành cho ký hiệu phụ **chồng lên** ô khác (kiếm đôi của The
  Witcher), và `cc30Slots.ts` không khai mark cho 621 ⇒ trang vẽ 0 dấu trong khi lưới gửi 1 ⇒ `cc30slot-admin` đỏ. Nay lưới không
  trả mark nào, ghim bằng `Assert.Empty(grid.Marks)`.
- 🔴 **Chi tiết từng bước của lịch sử trả 503**: `Format()` dựng `matrixFormat` bằng `Enumerable.Repeat((JsonNode)Rows, Reels)` —
  **một** `JsonValue` đứng năm chỗ trong cùng mảng, điều mà hàm dựng `JsonArray` từ chối ("The node already has a parent") ⇒ **mọi**
  lần gọi đều ném. Nay là `int[]` rồi `Select` ra node mới mỗi cuộn, đúng hình dạng `Rows3()`/`Rows4()` của các bản khác (đã quét
  repo: chỉ một chỗ). Bài: `NgoKhongFramesTests.The_detail_of_a_session_answers_with_the_grids_shape`, gọi **hai lần**.
- **Dòng `getHistoryUserSpins` thiếu `betDenom`** ⇒ ô giá xu của mỗi dòng vẽ `NaN`: `K/T244/BetCellHistory.js:51-52` đọc thẳng
  `parseInt(t.betDenom)`, không tự chia, và prefab của The Witcher không nối ô ấy nên chưa bản nào lộ. Sửa ở tầng họ:
  `Cc30SessionLine` đọc thêm cột `s.coin` của phiên, dòng REST gửi `betDenom`; `Cc30HistoryRows.AssertAsync` — bài dùng chung của
  mọi bản — ghim nó bằng chính cột ấy.
- 🔴 **Mở một bước trong chi tiết thì client ném `TypeError`, trang trống**: `BetDetailHistory9831.js:106` đọc
  `t.data.scroll[t.data.from].split(":")` ngay **trước** khi gọi lớp cha (để biết bước là nổ dây chuyền hay không), rồi
  `renderExtend` đọc `t.data.from` thêm ba lần (trang hũ, `listMode`). Client **không tự điền** ô đó — lớp cha chỉ gửi `from`
  trong tham số yêu cầu (`T328/BetDetailHistory.js:202-232`) — nên nó phải về từ server. Dòng REST của họ chỉ gửi `from` khi
  `size > 1` (Tây Du), mà bản này hỏi `size=1` ⇒ `scroll[undefined]` ⇒ `.split` của `undefined`. Nay **mọi** câu trả lời của
  `getHistoryUserSpinDetails` mang `from`; ghim ở `WitcherGatewayTests` (bài cổng duy nhất gọi endpoint ấy, cũng hỏi `size=1`).
- 🔴 **Bước trong chi tiết thiếu cả `result.metaDataDetail` lẫn tên "respin"** — một bước lịch sử của bản này phải mang đúng những gì
  bước SỐNG mang: `BetDetailHistory9831.js:252` đọc `i.result.metaDataDetail.wPs` **không kiểm gì**, và
  `SlotTableHistory9831.js:28-57` lấy `iCs`, `lGk`, `wPs`, `hPs`, `rFw` ra khỏi đúng ô đó (`:168-174` lấy `fg`, `tw`) ⇒ thiếu là
  `TypeError`, trang chi tiết trống. Ba điều nữa cùng chỗ: `latestWinJackpotInfo` là **MẢNG** (`a[0].jackpotAmount`), `paylines` là
  **danh sách** chứ không phải chuỗi (`convertPayLineAllWays` nhận mảng), và bước nổ dây chuyền phải tên là **`respin`** cả trong
  `scroll` lẫn trong `mode` — `loadModeItem` **bỏ** mọi dòng "respin" khỏi danh sách bên trái và gộp nó vào ván trước (hai mũi tên
  respin mới mở ra), nên gọi nó là "free" thì vòng miễn phí 5 lượt liệt kê thành 8 dòng. Nay dùng lại chính hàm `Monsters()` của
  bước sống; ghim ở `NgoKhongFramesTests` (mỗi bước có `result.metaDataDetail`, bước respin tên "respin", `paylines` là `JsonArray`)
  và ở e2e bằng **đúng một panel của bảng bật lên** — bằng chứng `renderResult` chạy hết chứ không ném giữa chừng.

## 12. Còn lại

- Vá client đang chờ: mười ký hiệu vẽ ra ô trong suốt vì bundle bị đục trùng tên frame — xem `HOP-DONG-NGO-KHONG.md` §10.
