# Thiết kế P5 — Game #1: Tài Xỉu (gid 100), đi hết đường tiền

Ngày: 2026-10-09 · Trạng thái: **ĐÃ DUYỆT 2026-10-09 · ĐÃ TRIỂN KHAI — Tài Xỉu LIVE (hồ sơ lịch sử; wire spec: `docs/HOP-DONG-TAI-XIU.md`)** — E2 = C (phế 2%, giữ ảnh luật), E3 = A, E7 = A, các mục còn lại và
§10.1 theo đề xuất (mục 11)

Nguồn: hai lượt trinh sát chỉ-đọc ngày 2026-10-09 — hợp đồng dây từ mã client (production `9d4f89c7`), và nguồn phụ
(tài liệu, hệ cũ `C:\Server`, DB cũ chỉ đọc) — cộng những dòng người lập tự mở lại. Ký hiệu như `THIET-KE-P4.md`:
**[TỰ ĐỌC]** = đã mở tệp kiểm · **[AGENT]** = trinh sát đọc và dẫn dòng. Viết tắt client (gốc
`Client/assets/`): TXGV `minigame/_restored_scripts/r001/TaiXiuGameView.ts` · TXMH `…/r002/TaiXiuMessageHandler.ts` ·
MGNC `…/r002/MiniGameNodeController.ts` · TXCV `…/r001/TaiXiuChatView.ts` · TXSAV `…/r001/TaiXiuSessionAnalyticsView.ts` ·
TXBHV/TXBHI `…/r001/TaiXiuBetHistory{View,ItemView}.ts` · TXRV `…/r001/TaiXiuBetRankView.ts` · GPM
`lobby/_restored_scripts/r000/GamePlayManager.ts` · LV `base/_restored_scripts/r003/LoadingView.ts` · IMG
`base-popup/data/sprites/taixiu/`.

Bản hợp đồng đầy đủ (417 dòng, mỗi khẳng định dẫn dòng, chỗ suy luận ghi `[SUY LUẬN]`) thành
`docs/HOP-DONG-TAI-XIU.md` ở bước P5.0. Mục 2.1 dưới đây chỉ giữ những điều định hình thiết kế.

---

## 0. Tóm tắt

P4 để lại một cổng real-time chịu được 20.000 socket và một sổ cái đã soát kỹ, nhưng chưa có ván nào. P5 đưa vào game đầu
tiên — Tài Xỉu minigame — và đi hết đường tiền: cược → ký quỹ → đóng cược → quyết toán hoặc huỷ-hoàn. Đường đó phải sống
qua `kill -9`, qua đổi màu, và qua DB chậm.

Năm quyết định kiến trúc:

1. **DB là trạng thái của ván.**
   - Ván là một máy trạng thái trong `game.round`, và mỗi bước là một cập nhật có điều kiện.
   - Ràng buộc DB cấm hai ván cùng sống và cấm bước sai.
   - Tiến trình chết lúc nào cũng không mất gì: tiến trình sau đọc DB và đi tiếp.
2. **Một người lái, nhiều người kể.**
   - Một `gamehost` giữ quyền lái ván (hợp đồng thuê trong DB): mở ván, đóng cược, quyết toán.
   - Mọi `gamehost` có một **người kể**: đọc trạng thái ván từ DB rồi gửi khung cho socket của chính nó.
   - Người kể chỉ hỏi DB, 4 lần mỗi giây: ván không đi qua bus (quyết định lúc làm P5.4, xem §4.9).
   - Tiền đúng kể cả khi hai bản cùng tưởng mình lái: mọi bước đều có điều kiện và ràng buộc DB đứng sau.
3. **Cược gom lô ở mỗi `gamehost`.**
   - Cược tới trong lúc một giao dịch sổ cái đang chạy sẽ đi chung giao dịch kế tiếp.
   - Ký quỹ của một ván là **một dòng nóng**: trần đo ở P1 là ~200 giao dịch/giây trên một dòng.
   - Gom lô nên dòng đó bị chạm một lần mỗi lô, không phải một lần mỗi cược.
4. **Kết quả chốt lúc đóng cược, tiền về ví lúc lộ bát.**
   - **Đóng cược** là một giao dịch không chuyển tiền. Nó:
     - đóng băng tập cược;
     - gieo xúc xắc bằng RNG mật mã;
     - tính kết quả của từng người và **lưu lại**.
   - **Quyết toán** là MỘT giao dịch sổ cái, chạy đúng lúc client lộ kết quả (6 s sau):
     - ký quỹ trả ra hoàn cân cửa, tiền thưởng và phế;
     - ván sang `settled` trong cùng giao dịch.
   - Không quyết toán ngay lúc đóng cược, vì client tự hỏi số dư khi nhận `1004`: người chơi sẽ thấy tiền thắng trước khi
     xúc xắc lộ (mục 4.7).
5. **Đổi màu không huỷ ván.**
   - Bản cũ trao quyền lái cho bản mới ngay giữa ván, và ván chạy tiếp.
   - Chỉ khi không ai nhận quyền (dừng hẳn để bảo trì), bản cũ mới tự kết thúc hoặc huỷ-hoàn ván dở rồi mới thoát.

Chủ dự án đã chốt E1–E9 ngày 2026-10-09 (mục 11):
- **E2 — phế 2% tiền thắng, giữ nguyên ảnh luật** của client ("Tiền thắng = Tiền cược x 2"). Không vá client.
- **E3 — cược 50 s, trả 15 s.**
- **E7 — server chết giữa ván:** ván chạy tiếp nếu server sống lại trước giờ đóng cược; huỷ-hoàn nếu lỡ giờ đóng; ván đã có
  kết quả luôn được trả.
- Còn lại theo đề xuất.

Duyệt cùng bản này: cách hiểu **quy tắc tiền 19** (mục 10.1). `1004` báo cho người chơi số tiền sẽ được trả **trước** khi
tiền về ví. Thứ được báo là kết quả ván đã `COMMIT` và DB không cho đảo ngược, còn việc trả tiền thì lần khôi phục nào cũng
làm tiếp cho xong.

---

## 1. Phạm vi

**Trong P5:**
- Hợp đồng dây đầy đủ (`docs/HOP-DONG-TAI-XIU.md`) và khung vàng ở cả hai bộ mã.
- Luật thuần: xúc xắc, cân cửa, trả thưởng, phế.
- Lược đồ `game` (V006) và một lối vào mới của sổ cái (mục 4.5).
- Đường cược gom lô; đóng cược; quyết toán; huỷ-hoàn.
- Quyền lái, khôi phục khi khởi động, xả êm khi đổi màu.
- Người kể; mọi lệnh client gửi: `1005`, `1000`, `1007`, `1009`, `1011`.
- REST xếp hạng `fetch-mini-game-ranking`.
- Đối soát và số đo.
- e2e client thật; tải; thử sự cố; soát đối kháng nhiều vòng; bàn giao.

**Ngoài P5:**
- Dải lệnh 2000 — "Tài Xỉu không cân" có hũ. Mã chết: TXMH chỉ hiểu 1000–1011 [AGENT, TXMH:56-146].
- `1010` cược miễn phí (client không bao giờ gửi).
- Hũ (E6).
- Bot (Q8: P7).
- Tài Xỉu livestream gid 305 và 327: socket riêng, nhà cung cấp riêng.
- `cmd 100` trên socket minigame (chỉ để tô vàng tin chat của chính mình — E9).
- Lọc từ và kiểm duyệt chat (P8). Dọn dữ liệu chat cũ (P7).
- Trang quản trị xem ván (P8).

---

## 2. Sự thật nền

### 2.1 Client — những điều định hình thiết kế

| # | Sự thật | Bằng chứng |
|---|---|---|
| F1 | Socket minigame, zone `"MiniGame"`, plugin `"taixiuPlugin"`. Client gửi `[6,"MiniGame","taixiuPlugin",{cmd,…}]`, server gửi `[5,{cmd,…}]`. Client chuyển **mọi** `cmd` 1000–1099 và 2000–2099 sang TXMH | [TỰ ĐỌC] MGNC:898 |
| F2 | Sau **mỗi** `[1,true]` của zone minigame, client gửi `1005` (`subcribeTaiXiu`). Đây là cơ chế đồng bộ lại duy nhất; không có lệnh huỷ đăng ký | [TỰ ĐỌC] MGNC:839 |
| F3 | `1005` mang `sid, gS, rmT, tFB, tFP, htr, gi, cH`, thời gian tính bằng ms. Thiếu `cH`, `htr` hay `gi` ⇒ TypeError, cả ảnh chụp bị bỏ. `tFP` > 6000 | [TỰ ĐỌC] TXMH:59-70; [AGENT] TXGV:408-419, 626-642 |
| F4 | Client **không tự đóng cược**: còn bấm được khi đồng hồ đã về `00`, chỉ thôi khi nhận `1003` hoặc `1004` ⇒ server phải từ chối cược trễ và cược sai `sid` | [AGENT] TXGV:577, 668, 327-347 |
| F5 | `1004`: `_playing=false`, toast **"Trả Tiền Cân Cửa."** (luôn hiện), hiện "+`gR`", `win_amount = GX − gR`, tổng **hai cửa đều đặt bằng `gBB`**. Thiếu `G` ⇒ mọi ô cá nhân = 0, `gBB` vẫn đọc | [TỰ ĐỌC] TXMH:100-114, TXGV:666-690 |
| F6 | Lộ kết quả 6 s sau `1003` (hoặc khi người chơi kéo bát, nếu bật "nặn"). **Tài ⇔ tổng > 10**, không có luật bộ ba. Tiền thắng chỉ hiện nếu `1004` đã tới **trước** lúc lộ | [TỰ ĐỌC] TXGV:596-610; [AGENT] TXGV:609-622, BatCmp.ts:26-43 |
| F7 | Client tự gửi `310` (hỏi số dư) khi nhận `1004` và lúc lộ kết quả, kể cả khi số tiền ≤ 0; thêm một lần sau mỗi xác nhận cược và mỗi `1002` | [AGENT] TXGV:446, 561, 605; TXMH:94; GPM:465-473 |
| F8 | Một người **một cửa** mỗi phiên: `gi[0].b` là **một** `{eid,v}`, `1004` chỉ có một `gB`/`gR` [SUY LUẬN mạnh]. Client không chặn bấm cửa thứ hai ⇒ server chặn | [AGENT] TXGV:518-523, 680-685, 276-291 |
| F9 | `sid` là số nguyên **liên tiếp**: client hỏi `sid − 1` và `sid ± 1` ở popup thống kê | [AGENT] TXGV:322; TXSAV:144, 157 |
| F10 | `1007` và `1009` dựng màn che đen chặn chạm **không có hạn chờ**: không được trả lời là kẹt vĩnh viễn | [AGENT] TXGV:319, 807; LV:130-145 |
| F11 | Kênh báo lỗi duy nhất: `[5,{cmd:1,mgs}]`, hiện thành toast toàn cục | [TỰ ĐỌC] MGNC:892-897 |
| F12 | Ảnh luật `IMG/tut_tx.png`: **"Tiền thắng = Tiền cược x 2"** · **"Nhà cái sẽ trả lại tiền của bên cược cao hơn cho user đặt sau để cân cửa"**. Không nhắc phế, không có hũ | [TỰ ĐỌC] đã xem ảnh |
| F13 | Phỉnh `[1K, 10K, 50K, 100K, 500K, 5M, 10M, 50M]` cộng dồn; **ALL-IN** = cả số dư (có thể không chia hết cho 1000); client không có mức tối thiểu hay tối đa | [AGENT] TXGV:178, 292-358 |
| F14 | Không có hũ: `J` chỉ được cất, không ai đọc; các lớp nổ hũ không gắn vào prefab nào | [AGENT] TXGV:644-646 |
| F15 | Xếp hạng là REST: `GET {services.sa}?command=fetch-mini-game-ranking&gameName=Tài Xỉu`, đọc `data.topAssets[0].topUsers[].{displayName,total}`, popup 10 dòng | [AGENT] TXRV:36-52 |
| F16 | Chat: client **không tự hiện tin của mình** — chỉ hiện dòng server gửi lại bằng `1011`, nên **người gửi luôn phải nhận lại dòng của mình** (cùng cả phòng, hoặc riêng mình: §4.9); ô nhập tối đa 50 ký tự | [AGENT] TXCV:155-165; prefab `mini_game_node` |

### 2.2 Server hiện tại (`main` = `c96af46`) — điểm cắm

| Chỗ | Hiện trạng | Bằng chứng |
|---|---|---|
| Lệnh `taixiuPlugin` | Không lệnh nào được khai; `ZonePluginAsync` ghi một dòng debug rồi bỏ | [TỰ ĐỌC] `SocketSession.cs:587-600` |
| Bảng lệnh | `Ordered` có ngân sách bị từ chối lúc khởi động — "hành động đóng khi vượt" để dành cho P5 | [TỰ ĐỌC] `ZoneCommands.cs:128-135` |
| Xả êm | Có `IDrainParticipant`, chưa ai đăng ký; phần chung 60 s | [TỰ ĐỌC] `SocketDrain.cs:3-12, 42` |
| Sổ cái | `PostAsync` (bút toán cố định), `PostComputedAsync` (khoá tài khoản + đọc số dư), `PostWithinAsync` (ghi bảng riêng, không khoá trước). `PostOnceAsync` bên dưới đã nhận **cả hai** (danh sách khoá + công việc có ngữ cảnh) | [TỰ ĐỌC] `PostgresLedger.cs:42-175, 413-512` |
| Loại tài khoản | `round_escrow` 20 không phải đơn nhất (chủ = ván). `house_rake` 30 đơn nhất, id `8e15+30`, luôn khoá sau cùng | [TỰ ĐỌC] `V002_ledger_foundation.sql:99-111, 153-161` |
| Loại giao dịch | `bet` 20, `settle` 21, `void_refund` 22 đã có | [TỰ ĐỌC] V002:118-123 |
| Tham chiếu sổ | `LedgerReferenceKind` mới có `Player = 1` | [TỰ ĐỌC] `LedgerPrimitives.cs:62` |
| Tên hiển thị | `display_name` khớp `^[a-z0-9]{6,15}$`, duy nhất | [TỰ ĐỌC] V003:57 |
| REST `sa` | Lệnh lạ trả `status 1` "Unsupported" | [TỰ ĐỌC] `LobbyEndpoints.cs:30-38` |
| Luật P4 để lại cho P5 | Callback của token huỷ không bao giờ ném lỗi. Lớp kiểm tiền thứ ba: phiên sống + tài khoản hoạt động **trong** giao dịch tiền. P5 quyết có giữ bus/quét/đẩy chạy tới hết xả không | [TỰ ĐỌC] `THIET-KE-P4.md` §4.5.4 |

### 2.3 Hệ cũ (`LuckyDice`) — chỉ để tham chiếu

**Số liệu:**
- Nhịp ~49 s cược + 5 s khoá + 12 s kết quả + 3 s chuẩn bị ⇒ đo thật trên DB cũ là **69–70 s/phiên**.
- Cược tối thiểu 1.000, không có trần.
- Thắng nhận `2A − 2%·A`, tính bằng `float`, và chỉ tài khoản thật bị thu phần 2% đó.
- Cân cửa hoàn **từ cược đặt sau cùng** ngược lên.
- Một người một cửa mỗi phiên.

---

## 3. Kiến trúc

```
                  PostgreSQL — sự thật duy nhất của ván
  game.lease · game.round (máy trạng thái) · game.bet · game.round_player · game.round_side · ledger.*
        ▲ chuyển trạng thái có điều kiện          ▲ lô cược (1 giao dịch sổ cái / lô)    ▲ đọc (4 lần/s)
        │                                          │                                       │
  ┌─────┴──────────── gamehost đang giữ quyền lái ─┴───────────────────────────┐   ┌────────┴───── gamehost khác (đổi màu) ─┐
  │  RoundDriver (actor, 1 vòng): mở ván · đóng cược · quyết toán · huỷ-hoàn   │   │  BetWriter    TaiXiuNarrator          │
  │  BetWriter (actor, 1 vòng): gom cược của socket trên host này thành lô     │   │      ▲              │                  │
  │  TaiXiuNarrator (actor, 1 vòng): đọc ván → 1002/1003/1004/1008/1011        │   │  socket ──1000──┘   └─khung─▶ socket   │
  │      ▲ 1000                       │ khung (mã hoá 1 lần / bộ mã)            │   └───────────────────────────────────────┘
  │  socket ── vòng VIỆC (Ordered) ───┘◀── 1005 ảnh chụp, 1007, 1009 ── DB     │
  └────────────────────────────────────────────────────────────────────────────┘
        │ sau COMMIT: outbox ⇒ worker ⇒ player.balance ⇒ đẩy 310 (P4.4)
```

**Nguyên tắc:**
- **Đúng-sai nằm ở DB, không nằm ở việc ai đang lái.**
  - Mọi bước của ván là `UPDATE … WHERE status = <cũ>` có kiểm số dòng.
  - Một chỉ mục duy nhất từng phần cấm hai ván cùng sống.
  - Một trigger chỉ-khẳng-định cấm bước sai.
  - Hai bản cùng tưởng mình lái thì một bản thua ở từng bước, tiền vẫn đúng. Quyền lái chỉ để khỏi làm trùng việc và khỏi
    huỷ nhầm (mục 4.8).
- **Mọi mốc giờ lưu trong dòng ván và so bằng đồng hồ DB**: `opens_at`, `closes_at`, `closed_at`, độ dài các pha.
  - Ván không phụ thuộc vào bộ đếm giờ trong RAM của một tiến trình.
  - Tiến trình lên sau đọc dòng ván là biết đang ở đâu.
- **Người kể chỉ hiện điều đã `COMMIT`.**
  - `1002` chỉ gửi khi đã thấy dòng ván mới.
  - `1004`/`1003` chỉ gửi khi đã thấy ván ở trạng thái `closed`, có xúc xắc.
  - Không khung nào nói trước điều DB chưa ghi.
- **Bus là gợi ý; lượt hỏi DB là đường đúng.** Đúng nguyên tắc P4 §3.
- **Khung đến người chơi đi qua vòng VIỆC của socket**, cùng đường với đẩy số dư P4.4. Nhờ vậy ảnh chụp `1005` luôn đứng
  trước mọi khung kể tiếp theo (F3).

**Ba phương án đã cân:**

| | Phương án | Ưu | Nhược | Chọn |
|---|---|---|---|---|
| A | Actor trong RAM là sự thật của ván (đúng chữ KE-HOACH §3.4); DB chỉ nhận cược và quyết toán; phát sóng qua bus | ít bảng, ít truy vấn | chết là mất lịch ván ⇒ phải huỷ-hoàn mọi ván dở — kể cả mỗi lần đổi màu, vì một ván 65 s không chạy hết trong 60 s phần xả. Bus không bảo đảm giao ⇒ mất `1003` là client lệch tới phiên sau. Hai màu cùng chạy thì cược phải dồn về một chỗ — không có kênh gọi giữa tiến trình | — |
| **B** | **DB là sự thật + người lái có quyền thuê + người kể và bộ gom cược ở mỗi `gamehost`** | sống qua chết/đổi màu mà không huỷ ván; đúng với N bản; mất bus chỉ chậm; mọi bất biến là ràng buộc | thêm 5 bảng; người kể hỏi DB 4–5 lần/giây mỗi host (nhẹ) | ✅ |
| C | Redis giữ trạng thái ván + pub/sub | phát sóng nhanh | thêm hạ tầng (Q4 hoãn Redis); không thêm bảo đảm đúng-sai nào so với B; tiền vẫn phải ở PostgreSQL | — |

---

## 4. Thiết kế chi tiết

### 4.1 Luật thuần (`backend/src/Games.TaiXiu`, không I/O)

- **Xúc xắc:** `RandomNumberGenerator.GetInt32(1, 7)` cho từng viên.
  - Hàm này lấy mẫu bác bỏ, nên không lệch modulo (hệ cũ: `byte % 6`).
  - Nguồn ngẫu nhiên tiêm vào qua cổng: test dùng dãy cố định.
  - Không có tham số ảnh hưởng kết quả trong implementation hiện tại; set kết quả qua admin đợi P8.
- **Cửa thắng:** Tài nếu `d1 + d2 + d3 > 10`, ngược lại Xỉu. Không có luật bộ ba (F6, E9).
- **Cân cửa** (E5 — đề xuất đúng theo ảnh luật):
  - Gọi T, X là tổng mỗi cửa; `M = min(T, X)` là phần khớp.
  - Cửa lớn hơn bị hoàn `|T − X|`, bắt đầu từ **lượt cược đặt sau cùng** (id `game.bet` lớn nhất) ngược lên. Lượt cuối
    cùng được hoàn có thể chỉ được hoàn một phần.
  - Một cửa không có ai ⇒ hoàn toàn bộ cửa kia, không ai thắng.
  - `gBB = M`.
- **Trả thưởng và phế cho mỗi người cửa thắng:**
  - Phần khớp `m = stake − refund`.
  - `rake = ⌊m × rake_bp / 10 000⌋` — phế tính trên **phần thắng** `m`, không trên vốn (đúng hệ cũ, E2).
  - `payout = 2m − rake`.
  - Người thua: `payout = 0`, `rake = 0`.
  - Phần lẻ không bốc hơi: số nguyên chia làm tròn xuống chỉ ở `rake`, `payout` tính bằng phép trừ ⇒
    `Σ(refund + payout) + Σ rake = Σ stake` **đúng tới từng đồng** (quy tắc 8).
- **Đầu ra** `Outcome`:
  - xúc xắc, cửa thắng, `M`;
  - `refund` của từng lượt cược;
  - `(stake, refund, payout, rake)` của từng người.

  Là hàm thuần của (danh sách cược theo id, xúc xắc, `rake_bp`), nên chạy lại bao nhiêu lần cũng ra một kết quả.
- **Kiểm thuộc tính** (hàng trăm nghìn tập cược ngẫu nhiên):
  - bảo toàn ký quỹ;
  - hai cửa bằng nhau sau cân;
  - chỉ cửa lớn bị hoàn, đúng thứ tự từ sau ra trước, tối đa một lượt bị hoàn một phần;
  - không âm, không vượt 2^53 − 1.

### 4.2 Máy trạng thái ván

| Mã | Trạng thái | Vào từ | Ai | Giao dịch | Tiền |
|---|---|---|---|---|---|
| 1 | `open` — nhận cược | — (chèn) | người lái | mở ván (§4.3) | — |
| 2 | `closed` — đã đóng băng cược, có xúc xắc và kết quả từng người | 1 | người lái | đóng cược (§4.6) | không |
| 3 | `settled` | 2 | người lái | **quyết toán** — một giao dịch sổ cái (§4.7) | ký quỹ → người chơi + `house_rake` |
| 5 | `voiding` — đã đóng băng cược để huỷ | 1 | người lái | đóng băng để huỷ (§4.7) | không |
| 4 | `voided` | 5 | người lái | **huỷ-hoàn** — một giao dịch sổ cái | ký quỹ → người chơi (đủ vốn) |

- Mọi bước: `UPDATE game.round SET status = <mới>, … WHERE id = $1 AND status = <cũ> AND <còn giữ quyền lái>` và kiểm
  **số dòng = 1**.
  - Bước có tiền làm việc này **trong cùng giao dịch sổ cái** (quy tắc 18).
  - Bên đến sau nhận 0 dòng và huỷ toàn bộ giao dịch của mình.
- **Loại trừ nhau bằng cấu trúc:**
  - Đóng cược (1→2) và đóng băng để huỷ (1→5) cùng đòi `status = 1`, nên chỉ một bên thắng.
  - Từ 2 chỉ có đường tới 3; từ 5 chỉ có đường tới 4. Trigger chỉ-khẳng-định `game.round_status_transition` từ chối mọi
    bước khác, kể cả SQL tay.
  - **Một ván đã có xúc xắc không bao giờ bị huỷ.**
- **Một ván sống mỗi game:** chỉ mục duy nhất từng phần `(game_id) WHERE status IN (1, 2, 5)`.
  - Ván sau không mở được khi ván trước chưa xong tiền.
  - Hai người lái không thể mở hai ván.

### 4.3 Lịch một ván (theo E3 đề xuất: cược 50 s, trả 15 s)

```
opens_at            closes_at        closed_at (≈ closes_at)      settle_at = closed_at + 9 s      next opens_at = closed_at + 15 s
   │  1002 {sid}       │   (client: "00")  │ 1004 (từng người) + 1003 {d1,d2,d3}   │ quyết toán (tiền về ví) ─▶ đẩy 310        │ 1002 {sid+1}
   ├──── nhận cược ────┤                   ├── client lắc 6 s ─▶ lộ kết quả ────────┼──── client đếm "phiên mới" 9 s ──────────┤
```

- **Mở ván.** `INSERT game.round` với:
  - `sid` = `sid` lớn nhất của game + 1. `UNIQUE (game_id, sid)` cùng chỉ mục "một ván sống" bảo đảm `sid` liền mạch, không
    trùng (F9).
  - `status = 1`, `opens_at = clock_timestamp()`, `closes_at = opens_at + bet_ms`.
  - Chép vào dòng ván các tham số đang dùng (`bet_ms`, `pay_ms`, `rake_bp`, `min_stake`), để ván nào cũng quyết toán đúng
    luật đã công bố lúc nó mở, kể cả khi cấu hình đổi giữa chừng.

  Tài khoản ký quỹ `round_escrow(owner = round.id)` **không** mở ở bước này: ai cần nó trước thì mở trước, qua
  `ILedgerAccounts.EnsureAccountAsync` (idempotent) — lô cược đầu tiên của ván, hoặc lượt quyết toán / huỷ-hoàn của ván
  có cược. Ván chưa từng nhận lô cược nào thì không có tài khoản ký quỹ; đối soát chấp nhận điều đó (§4.13).

  *Vì sao (đổi 2026-10-10, soát P5.6 vòng 2, M2-6):* bản đầu mở ký quỹ ngay sau `COMMIT` của ván, trên một kết nối xin
  mới từ bể. Bể bận quá hạn chờ, hoặc DB khởi động lại đúng lúc đó, thì lệnh mở ván **ném lỗi cho một ván đã tồn tại** —
  trái luật "sau `COMMIT` không làm gì có thể ném lỗi hay phải chờ" (CLAUDE.md §3.3).
- **Đóng cược:** đúng `closes_at`. Câu lệnh tự kiểm `clock_timestamp() >= closes_at` nên không thể đóng sớm.
- **Quyết toán** ở `settle_at = closed_at + 9 s`, tính theo **đồng hồ của DB** (câu lệnh quyết toán tự kiểm
  `closed_at + 9 s <= clock_timestamp()`, nên không tiến trình nào trả sớm được, kể cả khi đồng hồ máy lệch):
  - 6 s là hoạt ảnh lắc cố định của client (F6), tính từ lúc **client nhận** `1003`;
  - 3 s là khoảng đệm (`RoundDriver.RevealMargin`) cho đường đi của `1003` tới trang chậm nhất: chu kỳ hỏi DB của
    người kể (250 ms), hàng gửi, mạng, và nhịp vẽ của trình duyệt.

  Tiền về ví **sau** khi client lộ kết quả khoảng 3 s — không bao giờ sớm hơn (mục 4.7).

  *Vì sao không còn là 6,5 s (đổi 2026-10-10):* bản đầu chỉ chừa 0,5 s. Đo trên staging với client thật
  (`117227b`): tiền về ví sau 6,2–6,3 s kể từ lúc trang thấy đóng cược, còn trang chậm lộ kết quả ở 6,9 s ⇒ số dư
  nhảy **trước** khi bát mở, tức lộ kết quả sớm (V12). Thời gian trả tối thiểu vì thế là 10 s
  (`TaiXiuOptions.MinimumPayingSeconds`); cấu hình ngắn hơn bị từ chối lúc khởi động.
- **Ván sau mở** ở `closed_at + pay_ms`. Client đếm `tFP/1000 − 6` giây sau hoạt ảnh, chạm 0 đúng lúc `1002` tới.
- Một phiên ≈ 50 + 15 = **65 s** (hệ cũ 69–70 s).

### 4.4 Lược đồ V006 (`game`, mới) và V007 — tóm tắt

| Bảng | Khoá | Cột chính | Ràng buộc |
|---|---|---|---|
| `game.lease` | `game_id` | `holder_host`, `holder_id uuid`, `epoch bigint`, `expires_at`, `offered boolean` | một dòng mỗi game, chèn sẵn cho 100 |
| `game.round` | `id` (identity) | `game_id`, `sid`, `status`, `bet_ms`, `pay_ms`, `rake_bp`, `min_stake`, `opens_at`, `closes_at`, `closed_at`, `settled_at`, `voided_at`, `d1`–`d3`, `matched` (`gBB`) | `UNIQUE (game_id, sid)`; duy nhất từng phần `(game_id) WHERE status IN (1,2,5)`; `CHECK` xúc xắc 1..6 và có xúc xắc ⇔ `status IN (2,3)`; trigger chuyển trạng thái |
| `game.bet` | `id` (identity) | `request_id uuid UNIQUE`, `round_id`, `player_id`, `login_id`, `side` (1 Tài, 2 Xỉu), `amount`, `placed_at`, `refund` (ghi lúc đóng cược) | `amount > 0` và ≤ 2^53−1; `0 ≤ refund ≤ amount`; chỉ mục `(round_id, id)` |
| `game.round_player` | `(round_id, player_id)` | `side`, `stake`, `bets`, `refund`, `payout`, `rake`, `placed_at` (V007: lúc cược đầu tiên, mặc định của lô chèn vị thế — không quyền ghi lại) | khoá chính **là** luật "một cửa mỗi người mỗi ván" (F8); chỉ mục `(player_id, round_id DESC)` cho `1009` và xếp hạng |
| `game.round_side` | `(round_id, side)` | `stake`, `players` | tổng trực tiếp cho `1000`/`1008` |
| `game.chat_message` (V007) | `id` | `game_id`, `player_id`, `body`, `created_at` | `body` 1..50 ký tự; chỉ mục `(game_id, id DESC)`; vai trò runtime chỉ `SELECT` và `INSERT` (game, người, nội dung) |

- Quyền của `platform_app`: `SELECT`/`INSERT`, và `UPDATE` **theo cột** (trạng thái, mốc giờ, xúc xắc, `refund`/`payout`/
  `rake`). Không `DELETE`.
- Sổ cái chỉ thêm `LedgerReferenceKind.GameRound = 2` (trong C#): mọi giao dịch cược, quyết toán, huỷ-hoàn tham chiếu
  `(2, round.id)` — chỉ mục `ix_transaction_reference` đã có.
- Không thêm loại tài khoản hay loại giao dịch nào.
- Nghiệp vụ nằm trong C#; SQL chỉ định nghĩa bảng, ràng buộc, trigger khẳng định (CLAUDE.md §8).

### 4.5 Đặt cược — gom lô ở mỗi `gamehost`

**Trên vòng VIỆC của socket** (lệnh `1000`, `Ordered`):
1. Kiểm nhanh trong RAM theo ván người kể đang thấy:
   - zone đã đăng nhập;
   - `aid = 1`, `eid ∈ {1, 2}`;
   - `b` là số nguyên ≥ `min_stake` và ≤ 2^53 − 1;
   - `sid` là ván đang nhận cược, và còn trong giờ.

   Sai ⇒ `[5,{cmd:1,mgs}]` (câu chữ E8), không chạm DB.
2. Gửi `(request_id mới, login_id, player_id, sid, side, amount)` vào `BetWriter` của host rồi **chờ** kết quả. Lượt chờ
   giữ đúng thứ tự lệnh của socket đó.

**`BetWriter`** (một actor mỗi host — một giao dịch đang chạy tại một thời điểm):
- Lúc rảnh, cược tới là gửi ngay. Lúc đang bận, cược tới **xếp chờ** và đi chung giao dịch kế tiếp (gom lô tự nhiên, không
  có cửa sổ chờ cố định).
  - Tải thấp: độ trễ bằng một giao dịch.
  - Tải cao: một giao dịch chở cả trăm cược.
- Lô tối đa 256 cược. Hàng chờ có trần 10.000 cược; vượt trần thì từ chối với "hệ thống bận" (E8).

**Một lô = một giao dịch sổ cái** qua lối vào mới `PostWithinLockedAsync`. Lối này gộp hai thứ đã có sẵn trong
`PostOnceAsync`: khoá tài khoản, và công việc ghi bảng riêng có ngữ cảnh.
- **Khoá** (thứ tự id tăng dần, quy tắc 11): ví chính của mọi người trong lô, rồi ký quỹ của ván.
- **Công việc**, chạy sau khoá, trên giao dịch đang mở:
  1. `SELECT status, clock_timestamp() < closes_at FROM game.round WHERE id = $1 FOR SHARE`.
     - Không còn nhận cược ⇒ từ chối cả lô.
     - `FOR SHARE` xung đột với `UPDATE` của bước đóng cược. Vì vậy một lô hoặc `COMMIT` **trước** khi đóng cược (và có mặt
       trong tập bị đóng băng), hoặc chờ đóng cược xong rồi đọc thấy `status = 2` và bị từ chối. Không có lô nào lọt vào
       sau khi tập cược đã đóng băng.
  2. **Lớp kiểm tiền thứ ba** (P4 §4.5.4): nối `identity.login` + `identity.player` theo khoá chính, dùng đúng vị từ
     `LoginStateSql.IsLive` / `IsActive`. Cược của phiên đã hết hoặc tài khoản bị khoá ⇒ bị từ chối.
  3. Đọc vị thế hiện có của những người trong lô (`round_player`), rồi quyết từng cược **theo thứ tự tới** bằng hàm thuần:
     - đúng cửa đã chọn (F8);
     - đủ số dư đang khoá — số dư chạy, tính cả các cược trước của cùng người trong lô.
  4. Ghi bằng vài câu lệnh `unnest` cho cả lô:
     - chèn `game.bet`;
     - upsert `round_player` (`ON CONFLICT … WHERE side = EXCLUDED.side`);
     - cập nhật `round_side`;
     - trả về `tB`, `tEB`, `tU` cho từng cược.
  5. Trả về các bút toán: ví chính từng người −, ký quỹ +.
- **Khoá chống trùng:**
  - Khoá của lô là `tx:bet:<round_id>:<host_instance>:<số lô>` (`host_instance` sinh mới mỗi lần tiến trình khởi động).
  - Ý định là danh sách `(request_id, login_id, player_id, side, amount)` theo thứ tự.
  - Lô lỗi theo kiểu **sẽ qua** (DB không dùng được lúc đó, hoặc kết quả "không rõ") ⇒ gửi lại **đúng lô đó, đúng khoá
    đó** (quy tắc 10). Không bao giờ chuyển một cược sang lô khác.
  - `AlreadyApplied` ⇒ đọc `game.bet` theo `request_id` để biết cược nào đã vào.
  - **Lô kết thúc thế nào tuỳ đúng một dữ kiện** (soát vòng 2, M2-1): sổ cái đã có lần nào nói lô **có thể đã được áp
    dụng** hay chưa. Khi không biết kết quả, sổ cái nói rõ nó **biết gì** (`LedgerOutcomeUnknownException.Cause` — ba
    trường hợp có tên, thay cho cờ `CommitSent` trước đây; soát vòng 3, M3-4):
    - `CommitUnanswered` — chính lần gọi này đã gửi `COMMIT` mà không có trả lời ⇒ lô **có thể đã vào**;
    - `KeyAppliedByAnotherAttempt` — khoá **đã được áp dụng** (một giao dịch đã `COMMIT` đang giữ nó), lần gọi này chỉ bỏ
      dở việc đọc xem đã áp dụng gì ⇒ lô **đã vào** — không bao giờ được đọc thành "chưa áp dụng gì" (cờ cũ gộp trường
      hợp này với trường hợp dưới);
    - `KeyHeldByAnotherAttempt` — lần gọi này bỏ cuộc khi chờ một lần gửi **khác** còn đang giữ khoá: không nói thêm gì
      (lần gửi kia là một lần trước đó của chính `BetWriter`, đã được tính lúc nó lỗi).

    Mọi lỗi khác của sổ cái đều là "lần gọi này không áp dụng gì", và khoá của lô chỉ mình `BetWriter` này dùng, mỗi lúc
    một lần gửi.
    - **Chưa** ⇒ không gì của lô có thể đã vào ván. Gặp lỗi **không qua được** thì lô kết thúc **ngay**: các cược được trả
      "bận" — đúng sự thật — và lô kế tiếp đi tiếp. Không gửi lại một thứ không bao giờ qua.
    - **Rồi** ⇒ lô **có thể đã vào ván**; trả "bận" là mời người chơi đặt lại chồng lên cược đã vào. Từ đó chỉ một **câu
      trả lời** mới kết thúc lô — của sổ cái cho một lần gửi lại, hoặc lần đọc số phận dưới đây — dù các lần ở giữa lỗi
      kiểu gì.
  - **Mọi lần gửi lại đều kết thúc cùng ván: trước MỖI lần gửi lại, hỏi trạng thái ván trước** (soát vòng 3, M3-3) —
    `ReadBetBatchFateAsync`, **một** câu lệnh đọc trạng thái ván cùng các dòng `game.bet` của lô theo `request_id`:
    - ván còn **trạng thái `open`** ⇒ gửi lại, cùng khoá;
    - ván **không còn `open`** ⇒ không gì áp dụng được lô nữa, số phận của lô đã chốt trong DB ⇒ **đọc**, rồi trả lời từng
      cược "đã vào" (kèm `tB`, `tEB`, `tU`) hay "không vào". Không đoán, không gửi lần nữa, không lặp quá ván — **lô nào
      cũng vậy**: lô chưa từng "có thể đã vào" thì lần đọc thấy không cược nào của nó trong ván, và các cược được trả "bận"
      ngay từ một lần đọc đó. Đọc lỗi thì đọc lại — không bao giờ thay bằng một lần gửi.
    - **Tiêu chí là TRẠNG THÁI của ván, không phải "đã hết giờ cược"** (M3-5). Ván đã quá `closes_at` mà còn trạng thái 1
      thì đã thôi nhận cược nhưng **chưa chốt**: một lô vừa qua `FOR SHARE` ngay trước đó vẫn có thể `COMMIT`, và bước
      đóng cược chưa khoá dòng ván. Lúc đó câu trả lời là "chưa chốt" ⇒ gửi lại (lần gửi bị ván từ chối, hoặc sổ cái báo
      `AlreadyApplied`). Trả "không vào" theo đồng hồ là trả sai cho một cược sắp vào ván.
    - *Trước đó:* chỉ lô "có thể đã vào" mới được hỏi trạng thái ván. Lô không thể vào mà mọi lần gửi đều gặp lỗi tạm thời
      — một dòng tài khoản của một cược bị một phiên ngoài vai trò chạy giữ khoá — bị gửi lại **mãi**, cả sau khi ván đã
      xong, và mọi cược của host xếp hàng sau nó, ván này qua ván khác.
    - Dòng Warning của mỗi lần gửi lại nói rõ là trường hợp nào: "was not applied (…)" — hết ván thì trả "bận" — hay "may
      be applied — its outcome is not known (…)" — hết ván thì đọc số phận.
    - Vì sao "đã chốt": lô chỉ ghi khi đang giữ dòng ván `FOR SHARE` và thấy ván còn mở; bước đưa ván ra khỏi "mở" (đóng
      cược, đóng băng) khoá chính dòng đó, nên đã chờ mọi lô đang bay. Ảnh chụp nào thấy trạng thái mới thì cũng thấy mọi
      lô đã `COMMIT`; lần gửi nào tới sau thì đọc thấy ván **không còn trạng thái `open`** và không áp dụng gì.
  - **Host dừng giữa chừng:** lô không thể đã vào ⇒ "bận", không báo động. Lô có thể đã vào ⇒ `unknown`: đếm riêng, một
    dòng Error. Câu trả lời ấy không tới socket nào — `BetWriter` không trả lời gì khi host **dừng** dịch vụ (lúc
    `SocketDrain` đóng socket), chỉ khi host **huỷ** dịch vụ, sau đó (M2-S4; có test ghim thứ tự này).
- **Lô mà mọi cược đều bị từ chối** không có bút toán nào: công việc ném lỗi, giao dịch rollback, khoá không bị dùng.
- **Trả lời:**
  - Chỉ gửi **sau** `COMMIT` (quy tắc 19): `[5,{cmd:1000,aid:1,eid,tB,tEB,tU}]`.
    - `tB` là tổng cược của người đó ở cửa đó trong phiên.
    - `tEB`, `tU` là tổng tiền và số người của cả cửa, đúng ngay sau lô.
  - Từ chối ⇒ `cmd 1`.
  - Socket đóng trong lúc chờ: tiền vẫn đúng (ảnh chụp `1005` sau khi nối lại mang `b`; số dư tới qua `310`).
  - **Cược chỉ được biết là "đã vào" SAU khi ván của nó hết `open`** — lô có `COMMIT` không trả lời, số phận đọc được khi
    ván đã đóng (soát vòng 3, M3-2) — thì **không gửi `1000`**. Khung `1000` không mang số phiên: client hiện "Đặt cược
    thành công!" và vẽ nhãn cược lên **phiên nó đang hiện** (`TaiXiuMessageHandler.ts:87-94`, `TaiXiuGameView.ts:792-794`),
    mà lúc đó cược đã đóng — có khi bát đã lộ, tiền đã trả, hoặc đã sang ván sau (nhãn "cược của tôi" hiện ở một ván
    người chơi không hề cược).
    - Thay vào đó zone được trả lời bằng **ảnh chụp game đúng như đang diễn ra, đọc theo khoá** — phần cược của người
      chơi nằm trong đó, đúng phiên, nếu ván ấy còn đang hiện; số dư tới qua `310` như mọi lần quyết toán. Không có toast
      "Đặt cược thành công!".
    - Câu trả lời ấy đi qua **người nhận mà zone đang có** (§4.9, "Một cửa"), không thay bằng người nhận mới như `1005`
      của client. Trong lúc một cược chờ, vòng xử lý của socket đứng trong chính lệnh cược đó: mọi khung kể cho zone từ
      lúc ấy còn nằm chờ, chưa gửi, trong người nhận. Vì vậy (gộp M3-2 với NC-2, NC-6, NC-7; soát vòng 4, M4-4):
      - ván **đã đóng, chưa quyết toán**, zone chưa nhận khung đóng cược của ván ấy: `1004` của chính người đó đi **ngay
        trước** ảnh chụp, cùng một lượt gửi — đúng luật của mọi ảnh chụp tự đẩy cho người có cược (NC-2): một toast "Trả
        Tiền Cân Cửa.", rồi xúc xắc và "+N". Không bao giờ hai lần một ván; ván đã quyết toán thì chỉ ảnh chụp;
      - báo huỷ-hoàn đang được **giữ** trong người nhận — của ván trước, hay của chính ván có cược ấy — đi **ngay sau**
        ảnh chụp, đúng một lần, và hết nợ khi hàng gửi của socket nhận câu trả lời; báo zone đã nhận rồi thì không gửi lại;
      - mọi khung khác đang chờ (đóng cược, ván mới, tổng, chat) được ảnh chụp thay thế;
      - host đã sang ván sau: ảnh chụp là của ván sau, **không có `b`** — không ai bị báo có cược ở ván mình không cược;
      - host **chưa thấy** ván đóng (lần đọc ván của nó, mỗi 250 ms, chưa tới): ảnh chụp là ván đang mở, `b` có nhờ đọc
        theo khoá; bước đóng cược tới sau như với mọi người có cược.

      *Trước đó (M3-2 đặt cạnh NC-6/NC-7, chưa gộp):* câu trả lời đi qua lệnh `1005` — người nhận mới thay người nhận cũ.
      `1004` đang chờ của người cược muộn bị bỏ cùng người nhận cũ (kết quả hiện ra không kèm tiền thắng), và báo huỷ-hoàn
      mà zone **đã nhận** lại được gửi lần hai, một ván sau.
    - **Người kể không được báo cược này**: `BetWriter.Taken` chỉ báo cược được trả lời khi ván còn mở. Ván đã chốt cùng
      với nó, nên mọi lần đọc ván đều đã có nó, kèm phần hoàn/thưởng mà bước đóng cược đã tính (một mức cược "trần" báo
      vào lúc này thì không có các số đó) — xem §4.9, "Điều host biết về vị thế".
    - **Nó được trả lời ngay khi host THẤY ván hết `open`**: lần đọc kế của `TaiXiuRoundView` (≤ 250 ms) cắt ngắn khoảng
      nghỉ của `BetWriter` — một lần; nếu sau đó lần đọc số phận lỗi thì hỏi lại theo nhịp nghỉ như cũ, không lặp nóng.
      *Trước đó:* chờ hết khoảng nghỉ, tới 8 s × [0,5; 1,5) = **12 s** sau khi ván đóng, và thêm 12 s nữa nếu lần đọc đầu
      lỗi — lúc ván sau đã mở.
- **Đối chiếu với KE-HOACH §3.5:**
  - "một cược = một giao dịch" thành "một lô = một giao dịch". Mỗi cược vẫn nguyên tử bên trong lô.
  - Khoá chống trùng "(ván, người, số thứ tự)" thành `request_id` cộng khoá lô — client không gửi số thứ tự, và hai lần
    bấm "ĐẶT CƯỢC" là hai cược thật (F13).

### 4.6 Đóng cược (giao dịch không có tiền)

1. Người lái gieo ba viên xúc xắc (§4.1) **trong RAM**.
2. Trong **một** giao dịch READ COMMITTED:
   1. `UPDATE game.round SET status = 2, closed_at = clock_timestamp(), d1, d2, d3 WHERE id = $1 AND status = 1 AND
      clock_timestamp() >= closes_at AND <còn giữ quyền lái>`. Câu này **chờ mọi lô đang giữ `FOR SHARE`** `COMMIT` xong.
   2. **Rồi mới** đọc toàn bộ `game.bet` của ván. Câu lệnh mới lấy ảnh chụp mới, nên thấy mọi lô đã `COMMIT`.
   3. Tính `Outcome` bằng hàm thuần. Ghi `game.bet.refund`, `round_player.(refund, payout, rake)` và `round.matched`.
   4. `COMMIT`.
3. Người kể của mọi host thấy `status = 2` ở lần đọc kế (≤ 250 ms) ⇒ gửi `1004` cho từng người rồi `1003` (§4.9).

**Kết quả "không rõ" lúc `COMMIT`:** đọc lại dòng ván.
- `status = 2` ⇒ dùng xúc xắc **đã lưu**.
- `status = 1` ⇒ chưa có gì được ghi, chưa ai thấy gì ⇒ gieo lại được.

Không bao giờ gieo lại khi một `COMMIT` có thể đã xảy ra. Không có đường nào nhìn kết quả rồi chọn gieo lại: người kể chỉ
gửi điều đã `COMMIT`.

**Vì sao lưu kết quả lúc đóng cược** chứ không tính lại lúc quyết toán:
- `1004` báo đúng con số đã lưu, và quyết toán chỉ **thi hành** con số đó.
- Một lần triển khai đổi mã luật giữa lúc đóng cược và lúc quyết toán (đổi màu ngay giữa ván) không thể trả khác điều đã
  báo cho người chơi.

### 4.7 Quyết toán và huỷ-hoàn

**Quyết toán** (ở `settle_at`, khoá `tx:settle:<round_id>`, loại `settle`, tham chiếu `(2, round_id)`):
- **Hỏi giờ trước, không khoá gì** (2026-10-10, soát P5.6 vòng 2, M2-3): một câu `SELECT` trả lời "ván còn `closed`
  và chưa tới `settle_at`" thì trả về "chưa" ngay — không đọc vị thế, không khoá tài khoản nào. Đây chỉ là **bộ lọc**:
  điều kiện giờ vẫn nằm nguyên trong câu lệnh chuyển trạng thái ở bước 1 (hàng rào thật). Trước đó, host có đồng hồ
  chạy nhanh hơn DB hỏi sớm mỗi 100 ms, và mỗi lần hỏi là một giao dịch sổ cái khoá ví của mọi người có cược rồi
  rollback.
- **Khoá:** ví chính của mọi người có cược, ký quỹ, `house_rake` (id cao nhất, khoá sau cùng).
- **Công việc:**
  1. `UPDATE game.round SET status = 3, settled_at = … WHERE id AND status = 2 AND <quyền lái>`. 0 dòng ⇒ ném lỗi, không
     tiền nào đi.
  2. Đọc `round_player` (con số đã lưu ở §4.6).
  3. **Phanh** (hỏng thì đóng, quy tắc 16): số dư ký quỹ đang khoá phải = `Σ stake`, và `Σ(refund + payout) + Σ rake =
     Σ stake`. Lệch ⇒ `LedgerInvariantViolationException`. Ván đứng ở `closed`, ván sau không mở được (chỉ mục "một ván
     sống"), và có cảnh báo. **Không bao giờ trả tiền theo con số lệch.**
  4. Bút toán:
     - ký quỹ −`Σ stake`;
     - mỗi người +(`refund + payout`);
     - `house_rake` +`Σ rake` — **một lần mỗi ván**, nên không thành dòng nóng.
- Ký quỹ của ván đã quyết toán = 0, và đối soát kiểm điều đó (§4.13).
- Phế được ghi **theo từng người** (`round_player.rake`) trong cùng giao dịch: móng cho hoa hồng theo `0,30^k`
  (KE-HOACH §10.2).

**Vì sao tiền về ví lúc lộ bát, không lúc đóng cược:**
- Client tự gửi `310` khi nhận `1004` (F7). Nếu quyết toán đã `COMMIT` lúc đó, số dư ở sảnh nhảy lên trước khi xúc xắc lộ
  ~6 s — lộ kết quả.
- Đẩy `310` của P4.4 làm điều này tệ hơn: số dư tới mà không cần hỏi.
- Quyết toán ở `settle_at` khớp với lần client tự hỏi `310` lúc lộ kết quả (TXGV:605).
- **Cái giá:**
  - người được hoàn cân cửa thấy "+`gR`" lúc `1004` nhưng số dư cập nhật lúc lộ bát (chậm ~6 s);
  - người bật "nặn" mà chưa kéo bát có thể thấy số dư đổi trước khi tự lộ (R7).

**Đóng băng để huỷ (1→5) rồi huỷ-hoàn (5→4):**
- Đóng băng: giống đóng cược nhưng không gieo xúc xắc. Lệnh `UPDATE` cũng chờ các lô đang chạy.
- Huỷ-hoàn: khoá `tx:void:<round_id>`, loại `void_refund`. Công việc: `UPDATE … SET status = 4 WHERE id AND status = 5`.
  Bút toán: ký quỹ −`Σ stake`, mỗi người +`stake` (đủ vốn, không phế). Cùng phanh "ký quỹ = `Σ stake`".
- Ván không có cược: bước 2→3 hay 5→4 là cập nhật thường, không qua sổ cái (sổ cái đòi ≥ 2 tài khoản). Tập cược đã đóng
  băng nên "có cược hay không" không thể đổi giữa lúc xét và lúc ghi.

### 4.8 Quyền lái, khôi phục, xả

**Quyền lái** (`game.lease`, mỗi game một dòng):
- **Nhận** — **một** lần đọc đồng hồ DB vừa quyết định vừa đóng dấu (câu lệnh đúng như trong `TaiXiuRoundStore`):
  ```sql
  WITH clock AS (SELECT clock_timestamp() AS at)
  UPDATE game.lease AS l
     SET holder_host = $mine, holder_id = $me, epoch = l.epoch + 1,
         acquired_at = CASE WHEN l.holder_id = $me THEN l.acquired_at ELSE clock.at END,
         expires_at = clock.at + 10 s, offered = false
    FROM clock
   WHERE l.game_id = $game
     AND (l.expires_at <= clock.at
          OR l.holder_host = $mine
          OR (l.offered AND NOT EXISTS (SELECT 1 FROM game.round AS due
                                         WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)))
  ```
  - `acquired_at` (V010) là thứ nói "bản này có mặt lúc ván phải đóng cược hay không" (bảng Khôi phục bên dưới); chỉ lần
    **nhận** mới dời nó, gia hạn thì không.
  - **Nhận lại quyền của chính mình thì giữ nguyên dấu** (2026-10-10, soát P5.6 vòng 4, D4-1): khi dòng quyền **vẫn ghi
    đúng `holder_id` đang hỏi**, lần nhận chỉ tăng `epoch`, không dời `acquired_at`. Đó là một tiến trình hỏi lại quyền
    nó **đã được trao mà không nghe thấy câu trả lời** — câu lệnh nhận chỉ được 2 s (§ dưới, D3-1), `COMMIT` kẹt lâu hơn
    thế, hoặc câu trả lời mất trên đường — rồi 1 s sau hỏi lại. Từ lần hỏi đầu **không bản nào khác nhận quyền** (nếu có,
    dòng quyền đã ghi tên bản đó), không bản nào khác đóng được ván trong lúc đó: nó **có mặt**. Trước đây lần hỏi lại
    đóng dấu mới; một lần trao quyền **đã ghi trước** `closes_at` mà trả lời **sau** `closes_at` thành "không ai có mặt"
    ⇒ ván bị huỷ-hoàn, trong khi bản `main` trước D3-1 đóng ván trễ rồi chơi tiếp.
    - **Hết hạn hay chưa cũng vậy** (soát vòng 5, D5-3 — quyết định của người dẫn, **đảo** điều kiện "chưa hết hạn" của
      vòng 4). Lý do: **gia hạn** từ trước tới nay vẫn *nối lại* một quyền đã hết hạn mà chưa ai nhận, dưới dấu cũ ("DB
      đi vắng, bản lái vẫn ở đó" — D-2). Giữ điều kiện "chưa hết hạn" ở lần **nhận** thì cùng một tiến trình, cùng một
      lần DB mất, kết thúc ván theo hai cách ngược nhau: **chơi tiếp** nếu câu trả lời đầu tiên của nó tới nơi (lần gia
      hạn sau đó nối lại quyền), **huỷ-hoàn** nếu câu trả lời đó mất (lần nhận lại đóng dấu mới) — một câu trả lời bị
      mất quyết định số phận ván. Giờ là **một luật cho cả hai**: dòng quyền còn ghi tên mình ⇒ mình vẫn là bản có mặt.
    - Mọi lần nhận **khác** vẫn đóng dấu mới: bản khác nhận (quyền được mời, hay quyền hết hạn); và **container khởi động
      lại** (cùng `holder_host` nhưng tiến trình mới ⇒ `holder_id` mới — `holder_id` là **một tiến trình** — nó không có
      mặt, dù quyền của tiến trình cũ còn hạn hay đã hết).
    - Vậy: `acquired_at` = lúc mà từ đó **không `holder_id` nào khác** có quyền; `epoch` đếm số lần nhận và **có thể tăng
      mà dấu không đổi** (dấu thì không bao giờ đổi mà `epoch` không tăng — phép đóng cược dựa vào đúng chiều này).
  - Vế `holder_host = $mine` cho một container vừa khởi động lại (cùng tên máy) **nhận lại ngay**, không phải chờ hết 10 s:
    tiến trình cũ trong chính container đó chắc chắn đã chết, còn `epoch` mới vô hiệu mọi bước nó từng định làm.
  - Vế `offered` có thêm một điều kiện (2026-10-10, soát P5.6 vòng 2, D2-1/D2-2): **quyền được mời không trao tay khi
    game đang có ván `open` đã quá `closes_at`** (`NOT EXISTS (… status = 1 AND closes_at < <giờ DB>)`, cùng một lần đọc
    đồng hồ với `acquired_at`). Nhận lúc đó thì `acquired_at > closes_at`: bản nhận "không có mặt lúc đóng cược" và chỉ
    còn cách huỷ-hoàn ván — trong khi bản đang mời **đã có mặt và vẫn còn đó** (quyền chưa hết hạn), sẽ tự đóng ván, dù
    trễ. Bản nhận chờ tới khi ván đó đóng xong rồi mới nhận được. Nhờ vậy lời mời tới DB trễ, hay lời mời không ai trả lời
    được cho tới sau giờ đóng (DB mất vài giây), không bao giờ biến một lần đổi màu thành một ván bị huỷ. Quyền **đã hết
    hạn** thì vẫn ai nhận cũng được, bất kể ván: người giữ nó coi như đã chết.
- **Gia hạn và tranh quyền:**
  - Người lái gia hạn mỗi 2 s.
  - Bản không lái thử nhận mỗi 1 s.
  - Người lái tự dừng mọi bước khi lần gia hạn thành công cuối đã quá 6 s.
  - Việc gia hạn chạy trên **vòng riêng**, độc lập với các bước (P5.3). Gia hạn xen giữa các bước thì một bước chậm hơn hạn
    quyền (DB quá tải) để quyền hết hạn dưới chính nó; rào `epoch` từ chối bước đó, người lái nhận lại quyền rồi làm lại bước
    chậm — game đứng chừng nào DB còn chậm.
- **Rào ở DB:** mọi bước ở 4.2 kèm `EXISTS (SELECT 1 FROM game.lease WHERE game_id = … AND holder_id = $me AND epoch =
  $epoch AND expires_at > clock_timestamp())`. Người lái cũ bị treo (GC, mạng) rồi tỉnh dậy cũng không đi được bước nào.

**Khôi phục — lúc nhận quyền lái** (E7, phương án đề xuất):

| Ván sống thấy trong DB | Làm gì |
|---|---|
| `open`, chưa tới `closes_at` | **chạy tiếp** — cược vẫn nhận, đóng đúng giờ cũ |
| `open`, đã quá `closes_at` | không người lái nào có mặt lúc phải đóng cược ⇒ **đóng băng để huỷ rồi huỷ-hoàn** (đủ vốn); gửi thông báo (E8-i) cho người có cược |
| `closed` | **luôn quyết toán** (ở `settle_at`, hoặc ngay nếu đã quá): kết quả đã được báo, không bao giờ huỷ |
| `voiding` | hoàn nốt |
| không có | mở ván mới |

Không có ngưỡng thời gian nào ở đây. Điều quyết định là "có người lái tại `closes_at` hay không": người lái đang giữ quyền
thì đóng đúng giờ, kể cả khi trễ vài mili-giây.

**Xả** (`IDrainParticipant` của người lái, khi nhận `SIGTERM`) — thôi mở ván mới, rồi đi **từng lượt trên dữ kiện vừa
đọc**, như vòng bước (viết lại 2026-10-10, soát P5.6 vòng 2: D2-1, D2-2, D2-4, D2-5, D2-6, M2-S1). Mỗi lượt:

1. **Hỏi DB quyền còn của mình không**, bằng một lần gia hạn (ngân sách 2 s như mọi lần gia hạn). DB trả lời "còn" — lần
   gia hạn này cũng làm sống lại một quyền đã hết hạn mà chưa ai nhận — hoặc "người khác đang giữ": khi đó xong, ván là của
   bản kia.
2. **Đọc lại ván** (cũng ngân sách 2 s).
3. Làm **đúng một việc** mà hai dữ kiện vừa đọc đòi, theo thứ tự:
   1. Ván `open` còn dưới **5 s** tới `closes_at`, hoặc đã quá `closes_at`: **bản này tự đóng cược** — đúng giờ, hoặc trễ
      (nó có mặt lúc phải đóng cược). Chừng nào còn việc đóng cược của chính mình thì **không gửi lời mời**, không kết luận
      gì về bản kế nhiệm (phép đếm ở bước 3 bắt đầu lại sau khi đóng xong). Hai điều câu này **không** nói (soát vòng 3,
      D3-8):
      - Lời mời **đã gửi trước 5 s cuối** vẫn nằm trên dòng quyền suốt 5 s đó, và DB vẫn trao quyền cho tới đúng
        `closes_at`. Ví dụ: `SIGTERM` lúc T−5,2 s, bản kế nhiệm hơi chậm, nhận lúc T−0,3 s. Vô hại: bản nhận được đóng dấu
        trước T — "có mặt" — và chính nó đóng cược. Thứ DB không làm là trao quyền được mời **sau** `closes_at` khi ván
        còn `open`.
      - "Trễ" có một điểm dừng: DB **trả lời từ chối** việc đóng cược suốt **5 s** liền (đồng hồ DB chậm hơn đồng hồ host:
        DB chưa coi ván tới giờ) ⇒ lượt xả thôi hỏi, ghi Warning "could not be closed", và đi tiếp tới lời mời **với ván
        còn `open`**. Từ đó, lượt chờ kế nhiệm nào thấy ván đã quá giờ thì hỏi đóng cược lại ngay (bước 3).
   2. Chưa có lời mời nào được DB trả lời "đã ghi" ⇒ **mời nhận**: `offered = true`, giữ nguyên người giữ.
   3. Đã mời ⇒ **chờ bản kế nhiệm 3 s — đếm theo LƯỢT được DB trả lời "quyền vẫn của anh"**, không theo khoảng cách
      giữa hai câu trả lời (soát vòng 3, D3-3). Mỗi lượt cộng thời gian kể từ lượt trước, trong đó:
      - phần host **chỉ ngủ, hoặc không chạy trong lúc ngủ** (giữa hai lượt) tính **không quá 0,4 s** (hai nhịp hỏi) —
        hai câu trả lời cách nhau 3 s vì máy bị đói CPU (bản kế nhiệm trên cùng máy cũng đói) là hai câu trả lời, không
        phải 3 s không ai nhận;
      - phần **chính các truy vấn của lượt đó chiếm** (gia hạn, đọc ván — đều đã được trả lời) tính **đủ** (soát vòng 4,
        D4-3): DB vẫn đang trả lời suốt quãng đó, và câu lệnh nhận quyền của bản kế nhiệm chậm đúng theo tỉ lệ ấy;
      - **lượt "nhảy"** (soát vòng 5, D5-2): giới hạn 0,4 s ở trên chỉ đúng **giữa hai lượt**. Host **không chạy 3 s
        trong lúc một truy vấn đang đi** (câu trả lời đã nằm sẵn trong socket) thì lượt đó tính đủ 3 s — bản lái không
        phân biệt được với một DB trả lời mất 3 s — trong khi bản kế nhiệm trên cùng máy cũng không hỏi được gì suốt 3 s
        ấy. Phân biệt được ở **lượt kế tiếp**: DB chậm thì lượt sau cũng chậm. Nên một lượt tính **hơn 0,4 s ngay sau
        một lượt không như vậy** là một lượt nhảy, và **các lượt được trả lời sau nó phải trải đủ một chu kỳ hỏi nhận
        của bản kế nhiệm** (`LeaseTiming.Acquire`, 1 s — năm lượt khi DB trả lời tức thì) rồi mới được nói "không ai
        nhận". Lượt chậm **ngay sau một lượt chậm** không phải lượt nhảy (cùng một DB chậm; quãng 1 s tính từ lượt chậm
        đầu tiên của chuỗi). *Trước đó:* luật "ít nhất ba lượt" chỉ che được lượt ngay sau lượt mở đầu: máy treo 3 s ở
        lượt thứ hai thì bản kế nhiệm còn **một nhịp 0,2 s**; treo ở lượt thứ ba trở đi thì "không ai nhận" được nói
        **ngay trong lượt đó**, và ván bị huỷ-hoàn trước mặt một bản kế nhiệm sắp hỏi.

      Vậy: DB trả lời tức thì ⇒ 3 s (15 lượt cách nhau 0,2 s) như trước. DB trả lời **chậm** ⇒ phép chờ bị chặn về
      **thời gian**: lượt có hai truy vấn mất 1,5 s mỗi cái tính 3 s, và "không ai nhận" được nói ở lượt thứ ba — sau
      **6,4 s**; cả hai truy vấn sát ngân sách 2 s thì **8,4 s**. *Trước đó (vòng 3):* mỗi lượt tính tối đa 0,4 s bất kể
      nó tốn bao lâu ⇒ phép chờ là **tám chu kỳ lượt** — 25,6 s và 33,6 s ở hai ví dụ trên — và một lần dừng hẳn trên DB
      chậm hết phần 60 s giữa chừng quyết toán, để lại ván `closed` chưa quyết toán. Một lượt chậm không bao giờ là cả
      phép chờ, dù nó rơi vào đâu (luật lượt nhảy ở trên; các mốc 6,4 s / 8,4 s không đổi vì trên DB chậm lượt kế tiếp
      tự nó đã dài hơn 1 s). Và phép chờ **vẫn kết thúc** khi các lượt nhảy cứ nối nhau cách chưa tới 1 s (nhanh —
      nhanh — chậm, lặp lại: giây nào cũng có một lượt nhảy): các lượt **không nhảy** được đếm riêng, và khi **riêng
      chúng** đã đủ 3 s thì "không ai nhận" được nói — đó là 3 s bản lái có chạy và có hỏi, bất kể các lượt nhảy
      (không có vế này thì phép chờ không bao giờ xong, và một lần dừng hẳn hết phần 60 s với ván để nguyên). Một
      điều luật này **không** che, đã cân nhắc và chấp nhận: máy treo lúc truy vấn đang đi trên một DB **vốn đang
      chậm** (lượt trước cũng tính hơn 0,4 s) được coi là chính DB chậm đó — không phân biệt được. Phép
      đếm **bắt đầu lại** ở lượt không được trả
      lời, ở lượt còn chờ hay vừa làm việc đóng cược của chính mình (bước 1), và ở lượt thấy ván `open` đã quá giờ —
      lượt đó hỏi đóng cược ngay: DB nhận thì ván đóng đúng giờ của DB và phép đếm bắt đầu từ đó; DB từ chối thì ván
      chưa tới giờ theo DB, bản kế nhiệm vẫn nhận được quyền, và lượt đó được tính. *Trước đó:* phép đếm là một mốc thời
      gian — hai câu trả lời cách nhau 3,8 s đã là "3 s không ai nhận", và nó chạy cả trong lúc DB **không cho** ai nhận
      quyền (ván `open` quá giờ).
   4. Không ai nhận (`docker compose stop`, bảo trì) ⇒ **kết thúc ván**:
      - ván `open` ⇒ **đúng một trong ba câu lệnh áp dụng**, mỗi câu tự mang nửa điều kiện của mình trong DB (soát vòng 3,
        D3-2): quyền được nhận **sau** `closes_at` ⇒ đóng băng "lỡ giờ đóng"; có mặt và ván **đã tới giờ** theo DB ⇒ đóng
        cược; có mặt và ván **chưa tới giờ** (`closes_at > <giờ DB>`, cùng một lần đọc đồng hồ với dấu `closed_at`) ⇒ đóng
        băng để huỷ rồi hoàn. Thứ tự hỏi, độ trễ của từng câu, hay ý nghĩa của một lần bị từ chối không quyết định gì;
        cả ba cùng từ chối (ván vừa tới giờ giữa các câu hỏi, hoặc quyền đã mất) thì lượt sau hỏi lại. *Trước đó:* câu
        đóng băng không có điều kiện giờ — chỉ thứ tự hai lần gọi trong C# giữ cho ván đã tới giờ khỏi bị huỷ;
      - ván `voiding` ⇒ hoàn nốt;
      - ván `closed` ⇒ quyết toán **đúng `settle_at`** như mọi lượt quyết toán — lượt xả **chờ** (tối đa 9 s), không bao giờ
        quyết toán "ngay".

   Rồi mới thoát — đúng CLAUDE.md §8 và KE-HOACH §3.5.

- **Lượt không được DB trả lời thì không nói lên điều gì.** Truy vấn lỗi tạm thời hay quá ngân sách: không phải "không ai
  nhận", không tính là thời gian đã chờ; phép đếm 3 s (và phép đếm 5 s "DB cứ từ chối đóng cược") bắt đầu lại từ lượt được
  trả lời kế tiếp. Lượt sau hỏi lại **mọi thứ** từ đầu. *Trước đó:* 3 s DB im lặng bị đọc là "không ai nhận" ⇒ một lần
  đổi màu trúng lúc DB mất vài giây huỷ ván đang nhận cược, hoặc quyết toán ván vừa đóng trước khi client lộ bát (D2-1);
  lời mời bị DB bỏ lỡ được gửi lại mù tới khi qua — sau giờ đóng cược ⇒ bản nhận "không có mặt" ⇒ huỷ ván (D2-2).
- **Có bản khác nhận** (đổi màu thường lệ — màu mới đã khoẻ trước khi màu cũ nhận `SIGTERM`, và đang thử nhận mỗi giây):
  lượt kế thấy DB từ chối gia hạn ⇒ xong, ván chạy tiếp ở màu mới. **Một lần đổi màu khoẻ mạnh không huỷ ván nào** — kể
  cả khi DB mất vài giây vắt qua giờ đóng cược: màu cũ còn quyền thì tự đóng cược trễ, và DB không trao quyền được mời khi
  ván `open` đã quá `closes_at` (mục "Nhận" ở trên). **Ba đường mà một lần đổi màu vẫn huỷ-hoàn một ván** (đủ vốn; soát
  vòng 3, D3-8 — hai đường sau trước đây không được ghi):
  1. quyền của màu cũ **hết hạn** rồi bị nhận sau `closes_at` (DB mất lâu hơn 10 s — mục "Đã cân nhắc và chấp nhận");
  2. màu mới **không hỏi nhận** trong 3 s các lượt được trả lời ⇒ màu cũ coi là "không ai nhận" và huỷ-hoàn ván `open`
     còn từ 5 s trở lên tới giờ đóng (ván đã tới giờ thì nó đóng cược, không huỷ);
  3. lượt xả của màu cũ **kết thúc mà chưa trao được quyền** — hết phần 60 s, hoặc gặp một lỗi không tự hết — khi ván còn
     `open`: quyền hết hạn sau đó, và nếu đã quá `closes_at` thì bản nhận huỷ-hoàn.

  Cả ba đều để lại dấu trong log. Đường 1 và 3: Warning "was still open past its close with no driver to close it" ở bản
  nhận, và — khi màu cũ còn đọc được DB lúc xong lượt xả — dòng cuối Warning "its new holder can only refund it" ở màu
  cũ. Đường 2: Warning "nobody took lease…" rồi "voided and refunded" ở màu cũ.
- **Vì sao không quyết toán "ngay" khi dừng hẳn** (M2-S1; lời giải thích sửa ở vòng 3, D3-8): quyết toán sớm làm **lộ kết
  quả** trước khi bát mở (V12) — nhưng **không phải** vì "host này đẩy số dư về sảnh": host đang xả **không đẩy gì cả**,
  bus của nó dừng ngay lúc `SIGTERM` (P4 §4.7). Hai đường lộ thật:
  1. client **tự hỏi `310`** khi nhận `1004` (F7, §4.7): `SocketDrain` chạy các bên tham gia xả **trước** khi đóng socket,
     nên socket của host này còn mở suốt lúc người lái xả, và câu trả lời sẽ là số dư đã có tiền thắng;
  2. lần **đẩy `310` ở màu kia**: sảnh nào đã sang màu mới thì nhận số dư mới qua bus của màu đó.

  **Hệ quả** (trước đây không ghi ở đâu): ván mà **chính host đang xả quyết toán** — dừng hẳn khi ván đã ở 8 s cuối, hoặc
  gặp ván `closed` — **không bao giờ được đẩy** tới các sảnh của host đó. Client hỏi `310` lúc lộ bát (6 s), đọc số dư
  **trước** quyết toán (9 s), và hiện số cũ cho tới khi socket bị đóng `1012` và nó đăng nhập lại (dừng hẳn: sau khi dịch
  vụ lên lại). Tiền trong sổ đã đúng; con số trên màn hình đó chậm.
- **Thời gian** (DB trả lời **tức thì**), **tính từ lượt xả đầu tiên**: tệ nhất **17 s** = 5 s (ván gặp đúng lúc còn chưa
  tới 8 s: vào 5 s cuối trong khi đang chờ kế nhiệm ⇒ bản này đóng) + 3 s chờ (đếm lại sau khi đóng) + 9 s tới `settle_at`
  — trong **60 s** mà `SocketDrain` dành cho các bên tham gia (75 s tắt host − 10 s cửa sổ đóng socket − 5 s ân hạn đóng;
  Docker giết ở `stop_grace_period` 90 s). **DB trả lời chậm** thì ba khoảng chờ đó giữ nguyên bản chất (phép chờ kế
  nhiệm: hai lượt sau lượt mở đầu, tối đa 8,4 s — bước 3) và phần cộng thêm là **chính thời gian của các câu lệnh**: đóng
  cược + quyết toán là chừng hai mươi câu lệnh. Ví dụ ghim bằng phép thử (đồng hồ kịch bản; mọi câu lệnh 1,5 s, đóng
  cược = 6 câu, quyết toán = 12 câu): dừng hẳn lúc ván còn **7,9 s** ⇒ lượt xả xong sau **53,3 s** (ván đã quyết toán ở
  giây 48,8); lúc còn **12 s** ⇒ **56,5 s**; lúc còn **15,85 s** — lần dừng muộn nhất mà ván vẫn kịp vào 5 s cuối trước
  khi phép chờ xong, cũng là trường hợp dài nhất — ⇒ **59,7 s**. DB chậm hơn mức đó thì phần 60 s hết trước: ván để lại
  `closed`, dòng cuối ghi Error, bản nhận quyền kế tiếp quyết toán — không khoảng chờ nào cứu được khi riêng các câu
  lệnh đã chiếm hết 60 s. Con số 17 s **chưa tính** việc chờ vòng bước dừng trước lượt đầu tiên: tức thì
  khi vòng bước đang ngủ, bằng phần còn lại của một bước khi bước đó đang chạy (đóng cược một ván lớn trên DB chậm) —
  cũng nằm trong 60 s đó (D3-6). DB không trả lời thì lượt xả chờ và **kết thúc cùng token** của nó: ván để nguyên trạng
  thái, dòng log cuối nói rõ (mức Error), bản nhận quyền kế tiếp đi tiếp từ đó.
- **Dòng log cuối của lượt xả nói điều DB nói** về quyền và về ván — **một câu lệnh** đọc cả dòng quyền lẫn ván mới
  nhất, cùng một lần đọc đồng hồ DB (ngân sách 2 s; soát P5.6 vòng 3, D3-4) — không nói theo trí nhớ của tiến trình:
  - quyền đã là của bản khác và ván chạy tiếp ở đó ⇒ Information;
  - quyền đã là của bản khác nhưng bản đó **chỉ còn cách huỷ-hoàn ván** ⇒ **Warning** ("its new holder can only refund
    it"): ván đang `voiding`, hoặc ván `open` mà quyền được nhận **sau** `closes_at` (`acquired_at > closes_at` — đúng
    điều kiện "không ai có mặt" của DB). Lần đổi màu này tốn một ván, và dòng nói điều đó ở bản kia không nằm trong log
    của bản này. Ván `open` đã quá giờ mà bản giữ quyền nhận **trước** `closes_at` thì không phải: nó có mặt, nó đóng
    cược trễ ⇒ Information;
  - quyền còn của bản này mà ván còn sống ⇒ Error (không ai lái nó, host sắp thoát);
  - không đọc được ⇒ Error, kèm ván như lần đọc cuối — nhưng chỉ **Warning** nếu trước đó DB đã **từ chối** một lần gia
    hạn (quyền đã là của bản khác: điều quan trọng nhất đã được đọc).

  Token của lượt xả đã hết thì không hỏi nữa: dòng cuối ghi đúng lý do ("hết thời gian của lượt xả") kèm ván như lần đọc
  cuối.
- **Dòng "quyền đổi chủ" nói điều đã xảy ra, không nói theo việc lời mời có được trả lời hay không** (D3-4):
  - bản này đã mời và DB **trả lời "đã ghi"** ⇒ "handed over to another host" (Information, số đo `handed-over`);
  - bản này đã **gửi** lời mời mà không nhận được trả lời — lời mời có thể đã vào DB — rồi quyền bị nhận ⇒ "was taken
    by another host; it may have been on offer" (Information, số đo `taken`). *Trước đó:* Warning "bị lấy mất" cho một
    lần đổi màu hoàn toàn bình thường;
  - bản này không hề mời, hoặc lời mời duy nhất của nó bị DB trả lời "không ghi" (quyền đã hết hạn và bị nhận từ trước)
    ⇒ "was taken by another host" (Warning, số đo `lost`).

Callback của mọi token huỷ không bao giờ ném lỗi (luật P4 §4.5.4).

**Đã cân nhắc và chấp nhận** (soát P5.6 vòng 2 — chỉ ghi lại, không đổi mã):
- **Hai màu cùng chạy, DB mất lâu hơn hạn quyền (10 s) vắt qua giờ đóng cược** (D2-S1): quyền của màu cũ **hết hạn**. DB trở
  lại, màu mới (hỏi mỗi giây) có thể nhận quyền hết hạn đó trước khi màu cũ kịp gia hạn (mỗi 2–4 s); nhận sau `closes_at`
  thì ván bị huỷ-hoàn. Quyền đã hết hạn rồi bị nhận **chính là** "không có người lái có mặt" theo định nghĩa của quyền
  lái, và hoàn đủ vốn là kết cục an toàn. (Khác với quyền **được mời** còn hạn: không trao tay sau giờ đóng cược.)
- **DB trả lời lần gia hạn chậm hơn ngân sách 2 s một cách đều đặn** (D2-S2): lần gia hạn nào cũng bị coi là hỏng dù dòng
  quyền vẫn được nối hạn ⇒ người lái tự rào (không bước nào), không bản nào nhận được quyền, game **đứng** tới khi DB nhanh
  lại — một Warning rồi dòng nhắc theo nhịp. Lượt xả cũng vậy: không kết luận gì, hết token thì thôi.
- **Lỗi không lường của vòng xem ván hay vòng gom cược** (D2-S4): từ D-4, lỗi như vậy ở `TaiXiuRoundView` hay `BetWriter`
  — không chỉ ở người lái — dừng cả host. Chỉ có một host thì lượt xả không có ai kế nhiệm: ván `open` bị huỷ-hoàn (ván
  `closed` được quyết toán đúng giờ), rồi container khởi động lại.
- **Token không cắt được một truy vấn trên kết nối "chết không báo" — nên câu lệnh nào phải trả lời trong vài giây thì tự
  mang hạn của nó** (D2-7 ở vòng 2: đo và ghi lại; D3-1 ở vòng 3: quyết định và làm; đo ngày 2026-10-10, Npgsql 10.0.3).
  - **Cơ chế.** Lần gia hạn phải chờ trên một máy chủ **còn sống** — chờ khoá, đĩa chậm — quay về đúng ngân sách 2 s (máy
    chủ huỷ câu lệnh; đo 2,03 s). Trên một kết nối **chết không báo** (gói bị nuốt, không bên nào đóng) thì token không
    cắt được gì: Npgsql không huỷ lệnh khi thứ nó gửi kèm phía trước (lệnh reset của kết nối lấy từ bể) chưa được trả
    lời. Thứ kết thúc câu lệnh là **command timeout** của nó, rồi tới lần Npgsql tự gửi yêu cầu huỷ qua một **kết nối
    mới** — kết nối đó được cho đúng **connect timeout** của bể. Với mặc định của Npgsql: 30 s + 15 s = **45 s**, cho một
    lần gia hạn cũng như cho mọi câu lệnh khác.
  - **Quyết định — một lần, cho mọi nơi dùng bể** (`BoundedStatements`, `AddPlatformDatabase`):
    1. **Bể của mọi tiến trình có connect timeout 3 s** (`Timeout=3`), trừ khi chuỗi kết nối tự ghi `Timeout` khác. DB nằm
       cùng mạng riêng: kết nối không lên trong 3 s thì không lên. `deploy/compose.yml` **không phải đổi gì** — mặc định
       nằm trong mã, và chuỗi kết nối vẫn ghi đè được.
    2. **Câu lệnh nào phải trả lời trong vài giây thì đặt command timeout của chính nó**; phần còn lại giữ 30 s của bể:
       - **2 s** — ba câu lệnh của quyền lái (nhận, gia hạn, mời) và hai lần đọc của một lượt người lái (ván mới nhất,
         "quyền + ván" cho dòng cuối): đúng ngân sách người lái vẫn cho một lần gia hạn. Kết nối chết ⇒ 2 + 3 = **5 s**
         cho **câu lệnh** (vòng giữ quyền thì tính khác — xem "Điều còn lại" bên dưới);
       - **5 s** — bốn lần đọc số dư để hiện (`ILedgerAccounts`): đúng ngân sách của cửa DB. Kết nối chết ⇒ 5 + 3 = **8 s**
         rồi trả giấy phép của cửa lại (trước: giữ 45 s);
       - **30 s (không đổi)** — mọi thứ có thể chạy lâu một cách chính đáng: quyết toán một ván lớn, lô cược, đối soát,
         migration. Kết nối chết ⇒ 30 + 3 = **33 s** — vẫn dưới phần 60 s của lượt xả.
    3. **Mọi nơi đổi theo hai quyết định trên** (soát vòng 4, D4-7 — thông điệp commit của D3-1 chỉ kể quyền lái và số dư;
       đây là đủ danh sách, mỗi dòng đã đọc lại trong mã):

       | Nơi gọi | Trước | Sau | Hỏng thì sao |
       |---|---|---|---|
       | ba câu lệnh quyền lái + hai lần đọc của lượt người lái (`TaiXiuRoundStore`) | 30 s | **2 s** | lượt không có câu trả lời; riêng **nhận quyền**: hỏi lại là giữ dấu cũ (D4-1) |
       | đọc công tắc của game (`GameSwitchStore`: người lái lúc tạm dừng, `game-status`) | — (mới) | **2 s** | lượt hỏng, 1 s sau hỏi lại |
       | **vòng xem ván của MỌI game host** (`TaiXiuRoundView`: `ReadLatestRoundAsync`, 4 lần/giây, qua cửa DB nền) | ngân sách 5 s của cửa | **2 s** (câu lệnh tự hết hạn trước ngân sách) | ván đang xem đứng yên ⇒ cược bị từ chối nhanh, người kể không kể gì; ở độ trễ đó quyền lái cũng đã không gia hạn được. *Giữ 2 s hay cho vòng xem một hạn riêng: quyết định ở phần 2 (tệp của nhánh người kể).* |
       | bốn lần đọc số dư để hiện (`ILedgerAccounts`) | 30 s | **5 s** | qua `BalanceReader` (như đã gộp ở `5050ecc`, B-1): người hỏi nhận "bận" **ở ngân sách 5 s**, làn đọc được trả lại ngay lúc đó; câu lệnh trên kết nối chết bị **bỏ lại** và giữ giấy phép của cửa tới khi driver quay về — **8 s** (trước D3-1: 45 s) |
       | **outbox: đọc số dư của giao dịch vừa ghi** (`LedgerBalancePublisher` → `ReadPlayerBalancesTouchedByAsync`, ở `worker`) | 30 s | **5 s** | tin nhắn **ở lại hàng**, `attempts` + 1, gửi lại sau khoảng lùi tăng dần (`OutboxRelay`) — đẩy `310` trễ, không mất |
       | **kết nối nghe của bus** (`PostgresClusterBus.ListenerConnection`: sao chuỗi kết nối của bể, ngoài bể) | nối trong 15 s | nối trong **3 s** | vòng nghe đóng kết nối và nối lại như mọi lần mất kết nối |
       | mọi lần **mượn kết nối** của bể (chờ bể hết chỗ, hoặc nối mới) — `api`, `worker`, `gamehost` | 15 s | **3 s** | việc qua cửa DB của game host: hỏng ở 3 s thay vì ở ngân sách 5 s — cùng một lỗi "thử lại"; `/id`: trả `status 1` "hệ thống bận" (HTTP 200) như mọi lỗi của `/id`; **REST sảnh** (`/gw/sa/`, `/api100/…/history/config`): **HTTP 503 kèm phong bì** — trước D4-7 lần kiểm token nằm **ngoài** khối `try` trả 503, nên bể hết chỗ ra một **HTTP 500 trần** (đã sửa; hai đường đó là chỗ duy nhất trong `Platform.Api` có một lần gọi DB nằm ngoài khối bắt lỗi của nó) |
       | **migrator** (một kết nối mỗi lần) | nối trong 15 s | nối trong **3 s**, **một lần** | `LiveMigration` chỉ nhường và thử lại khi gặp 55P03/40P01; không nối được ⇒ thoát mã ≠ 0 **trước khi đổi gì**, `rollout.sh` dừng |
       | kiểm sức khoẻ (`/health/ready`, cùng bể) | 15 s | 3 s | như cũ với Docker: lệnh thăm dò tự bỏ sau 4 s (`HealthProbe`) |
  - **Số đo** (`DeadConnectionMeasurements`, chạy khi `DEAD_CONNECTION=1`; token của người gọi huỷ sau 2 s; ba kiểu sự
    cố, tính theo thứ mà một kết nối **mở sau đó** gặp — tức thứ yêu cầu huỷ của Npgsql gặp):

    | Câu lệnh | nuốt im lặng | bị từ chối ngay | máy chủ còn nhận kết nối mới |
    |---|---|---|---|
    | **Trước** — mọi câu lệnh (bể mặc định của Npgsql) | **45,0 s** | 31,0 s | 32,0 s |
    | **Sau** — nhận / gia hạn / mời quyền lái | **5,0 s** | 3,0 s | 4,0–4,1 s |
    | **Sau** — đọc ván mới nhất, đọc "quyền + ván" | **5,0 s** | 3,0 s | 4,1 s |
    | **Sau** — đọc số dư | **8,1 s** | 6,0 s | 7,3 s |
    | **Sau** — câu lệnh giữ mặc định của bể (đọc lịch sử) | 33,0 s | 31,0 s | 32,0 s |

    Cột giữa dài hơn command timeout đúng 1 s: trên máy đo (Windows) một lần nối bị từ chối mất chừng đó mới báo. Cột
    phải = command timeout + 2 s (`Cancellation Timeout` mặc định: yêu cầu huỷ đã tới máy chủ, Npgsql chờ thêm 2 s).
    Dòng "Trước", cột phải, là con số của câu lệnh giữ mặc định ở lượt đo "Sau" — cùng một cơ chế (30 s + 2 s); ở lượt
    đo "Trước" cột này đọc ra 45,0 s vì bộ chuyển tiếp của phép đo khi đó chưa chuyển tín hiệu ngắt của máy chủ, tức thực
    ra đang đo kiểu "nuốt im lặng".
  - **Đã cân nhắc và không chọn:** hạ command timeout của **cả bể** (cắt cả những câu lệnh được phép chạy lâu); **TCP
    keepalive** (chỉ thấy máy bên kia biến mất sau đủ số lần dò của nhân — cỡ 10 s ở mức thấp nhất Npgsql cho đặt — và
    không thấy gì khi máy chủ bị treo mà nhân của nó vẫn trả lời; bộ chuyển tiếp của phép đo cũng trả lời keepalive nên
    không đo được); `Keepalive` của Npgsql (chờ đúng command timeout như mọi lệnh); **`No Reset On Close`** (cho token đi
    qua với câu lệnh tự commit — đo ở vòng 2: 17/6/3 s — nhưng trạng thái phiên bị giữ lại giữa hai lần mượn kết nối:
    `lock_timeout` của migrator, `LISTEN` của bộ chuyển outbox).
  - **Điều còn lại — tính theo VÒNG GIỮ QUYỀN, không theo câu lệnh** (soát vòng 4, D4-2; câu "5 s nằm trong mốc tự rào
    6 s" ở bản trước là phép cộng của câu lệnh). Vòng giữ quyền gửi lần gia hạn **một nhịp (2 s) sau** câu trả lời gần
    nhất, nên trên một kết nối chết nó quay về — hỏng — **7 s** sau câu trả lời đó là muộn nhất (6,1 s khi máy chủ còn
    nhận kết nối mới; 5 s khi bị từ chối): **quá** mốc tự rào 6 s. Hệ quả, đúng như mã đang chạy:
    - **Một kết nối chết ⇒ các bước bị rào 2–3 s** (từ giây thứ 6 tới khi lần gia hạn kế tiếp — một nhịp sau, giây thứ
      8–9 — được trả lời), người lái ghi **một Warning** ("not renewed for 00:00:06") và số đo `lapsed` tăng 1; ván phải
      đóng cược đúng lúc đó được đóng **trễ chừng ấy giây**. **Quyền không hết hạn** (10 s): còn 1–2 s.
    - **Cả bể chết ⇒ quyền hết hạn.** Thứ làm chết một kết nối "không báo" thường làm chết mọi kết nối đang nằm trong
      bể, và Npgsql **đưa tiếp kết nối chết kế tiếp** cho lần gia hạn sau (riêng kiểu "nuốt im lặng" thì từ lần hai trở
      đi mỗi lần là một lần nối mới, 3 s). Đo với **ba** kết nối ấm cùng chết (`DeadConnectionMeasurements`,
      `DEAD_CONNECTION=keeper`; thời gian tính từ câu trả lời gần nhất):

      | Kết nối mở sau đó gặp | lần 1 | lần 2 | lần 3 | lần 4 |
      |---|---|---|---|---|
      | máy chủ còn nhận kết nối mới | 2,0 → 6,1 s hỏng | 8,1 → 12,2 s hỏng | 14,2 → 18,2 s hỏng | 20,2 s: **được trả lời** (kết nối mới) |
      | bị từ chối ngay | 2,0 → 5,0 s hỏng | 7,0 → 10,0 s hỏng | 12,0 → 15,0 s hỏng | 17,0 → 18,0 s hỏng (nối mới bị từ chối) |
      | nuốt im lặng | 2,0 → 7,0 s hỏng | 9,0 → 12,0 s hỏng (nối mới: 3 s) | 14,0 → 17,0 s hỏng | 19,0 → 22,0 s hỏng |

      Tức mỗi kết nối chết mà vòng giữ quyền rút phải tốn nó **4–5 s + 2 s nghỉ**; rút hai cái liền nhau là quá 10 s:
      **quyền hết hạn**. Không ai khác nhận (chỉ một màu đang chạy) thì lần gia hạn đầu tiên được trả lời **nối lại
      quyền dưới epoch cũ** và bản lái đã có mặt đi tiếp — ván phải đóng trong lúc đó được đóng trễ, không huỷ (và từ
      D5-3, bản **chưa từng nghe** câu trả lời nhận quyền của mình cũng vậy: lần nhận lại giữ dấu cũ). Có màu
      kia đang hỏi thì màu kia nhận quyền hết hạn, và ván có `closes_at` rơi vào khoảng đó bị huỷ-hoàn: đúng trường hợp
      "quyền hết hạn" đã chấp nhận (D2-S1), nhưng **đường tới nó ngắn hơn câu "một kết nối chết không làm hết hạn quyền"
      gợi ra**.
    - Hai phép thử trên đồng hồ kịch bản ghim đúng hai dòng thời gian đó (`RoundDriverClockTests`: một kết nối chết ⇒
      rào tới 9,05 s, đóng ván lúc 9,1 s, quyền giữ nguyên; hai kết nối chết liền ⇒ quyền hết hạn ở 10 s, nối lại lúc
      14,35 s cùng epoch, đóng ván lúc 14,4 s), và một phép ghim phép cộng: 2 + 5 = 7 s > 6 s; 7 + 2 = 9 s < 10 s.
    - **Đề xuất — CHƯA LÀM, chờ quyết định** (không số nào của quyền lái được đổi trong đợt này):
      1. *Giữ nguyên* — như trên: một kết nối chết tốn 2–3 s bị rào và một Warning; cả bể chết tốn quyền.
      2. *Vòng giữ quyền có **kết nối riêng**, ngoài bể* (như kết nối nghe của bus), và **hỏi lại ngay một lần** trên một
         kết nối mới sau lần không được trả lời. Một kết nối thì chỉ có thể chết **một** lần: theo bảng đo, 2,0 → 6,1 s
         hỏng, nối lại và hỏi ngay ⇒ trả lời quanh 6,2 s — bị rào chừng 0,2 s, quyền còn ~3,8 s; "cả bể chết" không
         còn là chuyện của quyền lái. Không đổi `Renew`/`SelfFence`/`Lifetime`; thêm 1 kết nối cho mỗi game host. (Số
         suy ra từ bảng đo; bản thân cách làm chưa đo.) **Đây là hướng người viết đề nghị.**
      3. *Đổi số* — không cứu được trường hợp cả bể chết (mỗi kết nối chết ≥ 4 s + 2 s nghỉ; hai cái là 12,2 s > 10 s,
         trừ khi hạn quyền dài cỡ (số kết nối trong bể + 1) × 6 s). Riêng câu "một kết nối chết không rào bước" thì
         `SelfFence` 6 → 8 s là đủ (7 < 8, còn 2 s tới hạn quyền) — chỉ bớt một Warning và 2–3 s trễ, không đổi kết cục.
  - Một bước chuyển ván (đóng cược, quyết toán) đang chạy trên kết nối chết thì giữ lượt của nó tới 33 s; lượt xả gặp
    cảnh đó thì hết token (60 s) là thôi, `SocketDrain` không chờ nó, và hai chỗ chờ của chính người lái đã có chặn:
  - **Hai chỗ chờ của chính người lái lúc dừng thì có chặn** (soát vòng 3, D3-6) — chờ vòng bước xong trước lượt xả đầu
    tiên, và chờ vòng giữ quyền xong sau lượt cuối:
    - trong lượt xả: chặn bằng **token của lượt xả** (phần 60 s). Vòng bước còn kẹt trong một câu lệnh thì lượt xả
      **không đi lượt nào** bên cạnh nó (bước đó vẫn có thể vào DB), hết token thì thôi và dòng cuối nói rõ;
    - lúc huỷ đối tượng (sau khi host đã dừng xong, tối đa 75 s; Docker giết ở 90 s): chặn **5 s** trên đồng hồ của
      người lái, không ném lỗi nào.

    Vòng nào tới lúc đó còn kẹt thì bị **bỏ lại**, như `SocketDrain` bỏ lại một bên tham gia quá phần: token của nó đã
    huỷ, nó tự xong khi câu lệnh xong và không hỏi thêm gì. Tác vụ giám sát của người lái (`ExecuteAsync`) vì thế **treo
    tới lúc đó** — host không chờ tác vụ này khi dừng (`StopAsync` của người lái là lượt xả), nên vẫn thoát; cả hai vòng
    đều tự bắt lỗi của câu lệnh, nên vòng bị bỏ lại kết thúc không lỗi, và không ai được báo. *Trước đó:* hai chỗ chờ
    không có hạn — vòng bước kẹt ăn hết phần của lượt xả, và tiến trình còn chờ vòng giữ quyền tới 45 s **sau** khi host
    dừng xong ⇒ Docker giết container, mã thoát 137. (Từ D3-1 một lần gia hạn kẹt chỉ còn 5 s; hai hạn chặn này vẫn
    giữ, cho câu lệnh nào không mang hạn riêng.)

**Bộ gom cược và người kể chạy tới khi socket cuối của host đóng** — đây là quyết định P4 để lại cho P5.
- Socket của màu cũ vẫn cược được, vẫn thấy ván, trong cửa sổ đóng 10 s.
- Bộ gom cược **không chờ** lô đang chạy khi host bị huỷ: lần gửi đó bị cắt (trừ một `COMMIT` đã gửi — không bao giờ cắt
  giữa chừng). Lô không thể đã vào ván ⇒ "bận"; lô có thể đã vào ⇒ `unknown`, và câu trả lời ấy không tới socket nào
  (4.5).
- Bus, lượt quét và đẩy số dư vẫn dừng ngay lúc `SIGTERM` như P4. Người kể dùng lượt hỏi DB; tiền an toàn nhờ lớp kiểm
  thứ ba.

### 4.9 Người kể và khung gửi client

**`TaiXiuNarrator`** — một actor mỗi `gamehost` (P5.4):
- Giữ "ván đang thấy": dòng ván, tổng hai cửa, 100 kết quả gần nhất (chat: P5.4b).
- Bước theo **từng lần đọc** của `TaiXiuRoundView` (250 ms, làn nền của cửa DB) — không có vòng hỏi riêng, không có gợi ý bus.
  - **Không dùng bus cho ván** (đổi so với bản duyệt, quyết định kỹ thuật lúc làm P5.4). Đúng-sai chưa bao giờ phụ thuộc bus
    (mục 2). Độ trễ người kể thấy một bước là ≤ 250 ms cộng một lần đọc — nằm trong 0,5 s §4.3 đã tính cho quyết toán. Bỏ bus
    thì bước chuyển ván của người lái không có thêm đường phát nào, và không thêm loại sự kiện nào vào bus (mỗi loại mới phải
    theo luật tiến hoá P4 §4.4). P5.5 đo độ trễ (`taixiu.narrator.lag`); số đo đòi thì thêm gợi ý sau.
  - **Thấy muộn thì không kể** (soát P5.6: N-3, NC-2, NC-4). Client đếm từ lúc khung tới, nên một lần đóng cược hay mở ván:
    - người kể thấy muộn hơn **0,7 s** kể từ `closed_at` / `opens_at` (`RetoldAfter`), hoặc ván đã quyết toán ⇒ **kể lại**:
      mọi zone nhận ảnh chụp, các vị thế đọc một lần cho cả phòng;
    - đã kể, nhưng tới lượt của một zone thì đã quá **1 s** kể từ mốc đó (`ToldLateAfter`) ⇒ riêng zone ấy nhận ảnh chụp
      (`taixiu.watch.behind{late}`). 0,3 s chênh giữa hai mốc là phần cho việc phát tới cả phòng: khung người kể kể ra không
      hết hạn giữa đường;
    - độ muộn đo bằng **đồng hồ DB** — `clock_timestamp()` DB trả kèm lần đọc ván — cộng thời gian đơn điệu trôi ở host từ
      lần đọc đó (`TaiXiuRoundView.Since`); hạn của zone là một mốc đồng hồ đơn điệu. Không bao giờ so đồng hồ tường của
      host với mốc DB đóng dấu (P5-R9).
- Tổng hai cửa đọc mỗi **1 s** trong giờ cược; `1008` chỉ khi đổi.
- Mỗi lần kể có một **số thứ tự** (version). Ảnh chụp đọc ở số V cho thấy mọi thứ đã kể tới V.
- Thấy một bước **không liền** với bước đã kể (DB vắng lâu hơn một pha: lỡ đóng, lỡ ván) ⇒ **không bao giờ kể muộn**. Đọc lại
  kết quả, mọi zone nhận ảnh chụp mới. Ván lỡ mà bị huỷ-hoàn thì người có cược vẫn được báo (E8-i) — kể cả ván bị huỷ khi
  người kể chưa chạy (host chết vắt qua giờ đóng cược rồi khởi động lại): nó tìm các ván huỷ trong 10 phút gần nhất và đọc
  người có cược của chúng một lần (C-6).
- **Điều host biết về vị thế của ván đang kể** (N-6, NC-2, NC-7, M3-2) — một quy tắc, đúng với mọi thứ tự sự kiện:
  - các vị thế đọc một lần cho cả ván — lúc kể lại, lúc đóng cược;
  - cộng các cược chính host này nhận **khi ván còn mở**. Người kể biết một cược ở **đúng một chỗ**: `BetWriter` báo ở nơi
    trao kết quả của lô (`BetWriter.Taken`: trước câu trả lời của cược, dù socket đặt cược còn đó hay không). Cược chỉ
    biết được sau khi ván hết `open` — số phận lô đọc lại, §4.5 — **không được báo**;
  - **sổ của một ván dừng ở bước đóng cược.** Đã đọc bước đóng thì sổ **là** đúng lần đọc ấy (thay, không cộng thêm) và
    không nhận thêm cược nào. Một mức cược host được báo — trước lần đọc ấy, hay sau — không bao giờ đứng cạnh điều bước
    đóng đã đọc: vị thế không có phần hoàn/thưởng trong một ván đã đóng là thứ không ảnh chụp nào vẽ được, và mọi ảnh
    chụp của zone đó hỏng tới hết ván. (Với DB nhất quán thì lần đọc bước đóng luôn có mọi cược host từng được báo; người
    kể không còn dựa vào điều đó.)
  - Ván kể bằng `1002` coi như biết từ lúc mở (chưa ai cược). Ảnh chụp **tự đẩy** lấy `b` từ sổ, không đọc DB.
  - Giới hạn đã chấp nhận: cược do host khác nhận — và cược biết muộn, trong khoảng không quá một lần đọc ván (250 ms) từ
    lúc DB đóng ván tới lúc người kể kể bước đóng — chỉ hiện ở ảnh chụp đọc theo khoá.
- **Người nhận** (`TaiXiuWatcher`, một cái mỗi zone) là các zone `MiniGame` đã đăng nhập và đã gửi `1005` — đăng ký sống theo
  phiên zone (F2):
  - vào sổ trước khi đọc ảnh chụp (cách của `LobbyDirectory`, P4.4): khung kể trong lúc đọc tới **sau** ảnh chụp, khung đã có
    trong ảnh chụp bị bỏ;
  - `1005` **của client** lần nữa thay người nhận cũ (một zone chỉ nhận một lần mỗi khung); câu trả lời server tự gửi thay
    `1000` (cược biết muộn, §4.5) thì **không** thay: nó đi qua người nhận đang có, và chỉ tạo người nhận khi zone chưa có;
  - rời sổ khi `LogOut`, socket kết thúc, hoặc đăng nhập lại.
- **Một cửa cho "`1005` của zone đã được trả lời"**, ai hỏi cũng vậy (NC-1, NC-6, M3-2, M4-4). Ảnh chụp luôn đọc theo khoá;
  báo huỷ-hoàn còn nợ đi ngay sau nó; món nợ hết **cho các báo đã đi cùng câu trả lời mà hàng gửi của socket nhận** — và
  chỉ cho các báo ấy (N2R-2): mỗi câu trả lời là **một lần lấy** của người nhận (`ZoneAnswer`: khung + các `sid` đã đi tới
  socket này), báo kể giữa lúc đang đọc đi cùng ảnh chụp chứ không trước nó, và socket nhớ báo nào nó đã nhận
  (`SocketNotices`) nên người nhận mới thay người nhận cũ không gửi lại:

  | Ai hỏi | Qua người nhận nào | `1004` của người có cược (ván đóng, chưa quyết toán) | Đi ra ở đâu | Nợ báo huỷ-hoàn hết lúc |
  |---|---|---|---|---|
  | client gửi `1005` | người nhận **mới** thay cũ | không (trang vừa nạp: như trước) | `TaiXiuSubscribeCommand.Hand` | `Hand` xếp được câu trả lời vào hàng gửi — cho các báo đi cùng câu trả lời ấy; hàng gửi từ chối thì không xoá gì |
  | server, thay `1000` của cược biết muộn | người nhận **đang có** | có, nếu zone chưa nhận bước đóng của ván | `TaiXiuSubscribeCommand.Hand` | như trên |
  | thử lại: lần đọc của một trong hai câu trên lỗi, hoặc `1005` vượt ngân sách | người nhận của câu nó thay | có, nếu **người nhận ấy đã được chào bước đóng** của ván (khung đóng, hoặc ảnh chụp thay nó) mà zone chưa nhận `1004` — đúng một lần, cửa nào trả lời cũng vậy (N2C-1); `1005` tới **sau** bước đóng thì không | một **lượt** của zone — socket tự xếp vào hàng gửi | socket báo đã xếp lượt ấy vào hàng gửi (`IZoneWatch.Queued`), cho các báo đi cùng lượt ấy |

**Khung gửi:**

| Khung | Khi nào | Tới ai | Nội dung |
|---|---|---|---|
| `1005` ảnh chụp | trả lời `1005` (gộp nhiều lần đang chờ của một socket; ngân sách và ngoại lệ: §4.10); thay `1000` của cược biết muộn (§4.5); **tự đẩy** thay khung kể khi zone tụt lại, khi thấy muộn, khi kể lại | socket hỏi; zone được đẩy | `sid`, `gS`, `rmT`, `tFB = bet_ms`, `tFP = pay_ms`, `htr` (≤ 100 ván đã có xúc xắc, cũ → mới), `gi:[{aid:1,B:{tB,tU},S:{tB,tU},b?}]`, `cH` (≤ 15). Không gửi `J`. `b`: `1005` của chính socket, và ảnh chụp thay `1000`, đọc theo khoá chính `round_player` (lượt chờ cửa DB) — cả khi câu trả lời phải đẩy sau (đọc lỗi, vượt ngân sách: NC-1); ảnh chụp tự đẩy lấy từ điều host biết về ván (trên). Sau đóng cược `b.v = stake − refund` |
| `1002 {sid}` | thấy ván mới `open` | mọi người nhận | mã hoá một lần mỗi bộ mã |
| `1008 {gi}` | ≤ 1 lần/giây khi tổng đổi, **chỉ trong giờ cược**: `1008` tới sau `1004` làm tổng hai cửa quay về số chưa cân (hợp đồng §6) | mọi người nhận | không kèm `b` |
| `1004` | thấy ván `closed` | người có cược: `{G:0, GX: refund+payout, gR: refund, gB: stake, gBB: matched}`; người khác: `{gBB}` | luôn **trước** `1003`. Con số đọc từ `round_player` đã lưu (§4.6). `1004` riêng chỉ dựng cho (người, bộ mã) đang có zone nhận lúc đóng cược, đủ hết rồi mới kể (N-10, NC-5). Người có cược mà zone nhận **ảnh chụp tự đẩy** của ván đã đóng, chưa quyết toán — kể cả ảnh chụp thay `1000` của cược biết muộn: `1004` của chính họ đi ngay trước ảnh chụp, không bao giờ hai lần một ván (NC-2) |
| `1003 {d1,d2,d3}` | ngay sau `1004` | mọi người nhận | — |
| `cmd 1 {mgs}` | ván bị huỷ-hoàn | người có cược trong ván đó: zone đang nhận, ngay; **và** kèm câu trả lời `1005` đầu tiên của chính người đó trong 10 phút — còn nợ tới lúc ấy (C-6, NC-6; câu trả lời thay `1000` của cược biết muộn cũng là một câu như vậy: "Một cửa", trên); ảnh chụp tự đẩy cũng kèm, mỗi zone một lần | câu chữ E8-i |
| `1011 {fu,mgs}` | tin chat mới, đọc từ DB theo nhịp người kể (P5.4b) | mọi người nhận — ≤ 4 dòng mỗi giây, dòng chờ lâu nhất trước (`LiveChat`); dòng chờ tới khi rời 15 dòng mới nhất: riêng các zone của người viết | `fu` = `display_name` |

**`gS` trong ảnh chụp:**

| Trạng thái thấy được | `gS` | `rmT` |
|---|---|---|
| `open` và chưa tới `closes_at` | 2 | `closes_at − now`, không quá `bet_ms` |
| `open` và đã quá `closes_at` (đang đóng, hoặc chưa có người lái) | 1 | 0 |
| `closed` / `settled` (ván sau chưa mở) | 3 — phần tử cuối của `htr` là chính ván này | `closed_at + pay_ms − now` (giờ ván sau mở), từ 0 tới `pay_ms` |
| `voiding` / `voided` | 1 | 0 |

**Hàng gửi:** khung kể là một loại việc trên vòng VIỆC của socket, như đẩy số dư P4.4.
- Socket chậm hay hàng việc đầy làm lỡ khung ⇒ lần tới của nó là **một ảnh chụp `1005` mới** thay cho các khung đã lỡ.
  Client nhận `1005` lúc nào cũng dựng lại đúng (`stop_all_main_game_action`).
  - "Chậm" = quá **32 khung** đang chờ (N-5: tính theo khung, không theo lần kể — một lượt không bao giờ tự làm đầy hàng
    gửi 256 khung; ở mức kể tối đa là ~6 s), không xếp được lượt vào hàng việc, hoặc một lần đóng cược / mở ván chờ lượt
    quá 1 s kể từ mốc của nó (`late`, ở trên).
  - Mỗi người nhận chỉ giữ một lượt trong hàng việc của socket (như đẩy bảng tin P4.4).
- Không bao giờ vì vậy mà đóng socket.
- Báo huỷ-hoàn (E8-i) không ảnh chụp nào thể hiện ⇒ được **giữ lại** qua ảnh chụp, gửi ngay sau nó. "Đã trao cho một zone"
  chưa phải "người chơi đã đọc" (socket client bỏ lại không đóng còn được phục vụ vài chục giây): món nợ chỉ hết khi báo đã
  đi kèm câu trả lời `1005` của **chính người đó** được hàng gửi nhận, hoặc sau 10 phút (NC-6) — một cửa, ai hỏi cũng vậy
  (trên).
- **Nhịp đánh thức** (P-1, `WakePump`): phòng trên 64 zone thì khung "chờ được" — `1008`, `1011` — đánh thức các zone rải đều
  trong ≤ 0,9 s (mỗi nhịp 10 ms, ít nhất 64 zone một nhịp), không cùng một lúc: 10.000 lượt việc dồn vào một phần tư giây
  từng làm tiếp nối của lô cược chờ sau chúng. `1002`, `1004` + `1003`, báo huỷ-hoàn và ảnh chụp đánh thức mọi zone ngay.

**Ảnh chụp sau đóng cược** (khớp cảnh client đã có sau `1004`, TXGV:666-690): tổng hai cửa = `matched`; `b.v = stake − refund`.
Ván đang huỷ-hoàn: tổng 0, không `b`.

**Độ dài pha trong ảnh chụp:** `rmT` không bao giờ quá độ dài pha. Đồng hồ host chậm hơn đồng hồ DB vài trăm mili-giây thì
`closes_at − now` lớn hơn `bet_ms` — bài socket đầu–cuối bắt được thật (50.240 ms trên pha 50.000 ms).

**`1007` — thống kê phiên** (truy vấn qua cửa DB):
- `{ended, sid, d1..d3, st = opens_at (ms), bs:[{rf, b, dn, eid, crt}]}`, mỗi dòng là một lượt cược, theo thứ tự đặt.
- Chỉ trả một ván từ lúc nó **quyết toán** (N-2): ván chưa quyết toán — kể cả đã có xúc xắc, client còn đang lắc — ván
  đang huỷ-hoàn, hoặc không tồn tại ⇒ `{ended:false}` (client hiện "Phiên chưa kết thúc" và mở khoá nút — E9).
- Ván **đã huỷ-hoàn** ⇒ trả ván đã quyết toán gần nhất **trước** nó, mang `sid` của ván được trả (C-12): nút `<` đi tiếp qua
  ván huỷ, "Thống kê" mở được ngay sau một ván huỷ. Không có ván nào trước ⇒ `{ended:false}`.
- Trần **2.000** lượt mới nhất mỗi khung (E9). **Đã thay (P7c Q5, 2026-10-13):** mọi lượt, trần an toàn 20.000 — client cộng
  các dòng thành tổng mỗi cửa, trả thiếu là tổng sai (`docs/HOP-DONG-TAI-XIU.md`).

**`1009` — lịch sử cược:**
- `{aid:1, items:[{sid, eid, d1..d3, b, rf, po, crt}]}`: mỗi dòng là **một phiên** (gộp theo người), mới nhất trước.
- Lấy `min(L, 500)` dòng, bỏ qua `S` dòng đầu.
- `crt` = lúc người chơi đặt cược **đầu tiên** trong phiên (`round_player.placed_at`, V007). Lấy từ `game.bet` thì mỗi
  khung phải quét cược của tới 500 ván — `game.bet` không có chỉ mục theo người.
- Chỉ gồm ván đã quyết toán; ván bị huỷ thì không hiện — client không có cách hiện "đã huỷ" (E9).
- `po` = tiền nhận về từ phần thắng (`payout`), 0 nếu thua (E9).

**`1007`/`1009` luôn được trả lời** (F10) — từ zone chưa đăng nhập, khi vượt ngân sách, hay khi DB lỗi đều trả khung rỗng:
`{ended:false}` / `{aid:1, items:[]}`.

**`1011` — chat** (P5.4b):
- Ghi một dòng vào `game.chat_message`; không trả lời gì — dòng quay về qua người kể. **Người viết nhận lại dòng của
  mình** (F16): cùng cả phòng, hoặc riêng mình (dưới) — trừ các trường hợp ghi rõ là không hứa ở cuối mục.
- Người kể đọc **các dòng nó chưa đọc**, cũ trước, **64 dòng** mỗi lần đọc ván (`ITaiXiuChat.ReadUnseenAsync`: trên một số
  thứ tự, trừ các số đã đọc — một dòng hiện ra khi `INSERT` của nó `COMMIT`, không theo thứ tự số, nên 128 số mới nhất đã
  đọc được giữ lại để tìm bên dưới chúng). 64 dòng × 4 lần/giây = 256 dòng/giây, gấp 64 lần mức kể.
  - **Mức kể** (N-1, NR-1, N2R-1; `LiveChat`): cả phòng nhận tối đa **4 dòng mỗi giây** — mỗi dòng là một khung cho mọi zone,
    15 dòng mỗi lần đọc là 600.000 khung/giây ở 10.000 zone. Dòng vượt mức **chờ lượt**, theo hai luật:
    - **chờ theo tuổi**: tối đa 5 s (`LiveChat.Wait`) tính bằng đồng hồ của DB — `created_at` của dòng so với đồng hồ của
      lần đọc xét nó. Khung 15 dòng quay hết trong 3,75 s ở mức kể: kể trễ hơn 5 s là trả lời một câu chuyện đã trôi;
    - **chỗ chia cho người viết**: chỗ trống thuộc về người viết được kể lâu nhất về trước (chưa từng thì trước hết; bằng
      nhau thì dòng cũ hơn trước), cho dòng chờ cũ nhất của người đó.

    (Bản đầu kể "4 dòng mới nhất của mỗi lần đọc": mười hai tài khoản trong ngân sách đẩy được dòng người khác ra khỏi chat.
    Bản hai kể "dòng chờ lâu nhất trước, khi còn trong 15 dòng mới nhất": mười lăm tài khoản viết cùng lúc mỗi 3 s — một loạt
    **chính là** 15 dòng mới nhất — làm chỉ 0,8 % dòng của người khác được kể. Sai ở cả hai chỗ: dòng thôi chờ vì có 15 dòng
    **mới hơn**, và chỗ trao cho **dòng** cũ nhất bất kể ai viết.)
  - Dòng quá tuổi, hoặc vượt giới hạn hàng chờ — **4 dòng chờ mỗi người viết, 256 dòng cả phòng** (quá thì dòng đứng cuối
    thứ tự kể ra trước: nó đằng nào cũng không kịp được kể) — không kể cho cả phòng nữa, được đếm ở `taixiu.chat.held`, và
    gửi **riêng cho các zone của người viết** (NR-2). Không dòng nào được kể hai lần hay được kể sau khi đã trả riêng.
  - `cH` của ảnh chụp chỉ chứa dòng **đã kể**, theo thứ tự kể (N2R-3: trước đây chứa mọi dòng đã đọc, nên zone lấy ảnh chụp
    lúc có dòng đang chờ thấy dòng ấy hai lần). Dòng trả riêng nằm trong khung chat **riêng** của người viết
    (`TaiXiuNarrator._ownChat`): ảnh chụp của người đó mang nó, đúng chỗ zone của họ đã nhận, tới khi khung riêng trùng lại
    với khung của phòng; host giữ tối đa 256 khung riêng (`OwnChatsKept`), quá thì khung giữ lâu nhất bị bỏ.
  - Lượt chat được **tính trước khi chào các zone** (N2R-7): lỗi giữa lúc chào không làm các dòng ấy bị kể lại.
  - Bộ nhớ có trần, ai viết cũng vậy: 4 dòng chờ/người, 256 dòng chờ, 128 số thứ tự đã đọc, lần kể cuối của 4.096 người viết
    (người bị quên coi như chưa từng được kể), 256 khung riêng.
  - **Còn lại cho kẻ tấn công** (đo ở `LiveChatPolicyTests`, mọi con số có test ghim): phần của nó **như từng ấy người
    viết**. Phòng nói ít hơn mức kể: ≥ 99,7 % dòng của người khác được kể dưới 12–20 tài khoản (trước: 0,8 %–90 %); mỗi tài
    khoản **mới** được một chỗ ưu tiên đúng một lần (N tài khoản mới viết cùng lúc chiếm N/4 giây đầu: 200 tài khoản ≈ 50 s,
    một lần; cũng vậy ngay sau khi host khởi động lại, khi chưa ai "đã được kể"). Phòng nói 5 dòng/giây (không tấn công:
    78,5 %): 69 % dưới 15 tài khoản, 58 % dưới 50, 38 % dưới 200 — viết đồng loạt, rải đều hay dồn hai lượt cũng chỉ lệch
    dưới 4 điểm.
  - Dòng của host khác `COMMIT` muộn (số thứ tự nhỏ hơn dòng đã đọc) vẫn được đọc và kể khi nó hiện ra, miễn là chưa có quá
    128 dòng mới hơn được đọc.
  - Lần đọc chat đầu tiên lỗi lúc người kể khởi động ⇒ ván vẫn được kể, `cH` rỗng (N-11); khi đọc được, các dòng có sẵn là
    **lịch sử** — vào `cH`, không kể lại như tin mới (NR-6).
  - **Không hứa** — dòng không tới ai, kể cả người viết: (a) lũ hơn 256 dòng/giây kéo dài (hơn 768 tài khoản viết không
    nghỉ): còn hơn 1.280 dòng chưa đọc (`LiveChat.SkipBeyond`, số dòng 20 lần đọc của 5 s lấy được) thì lần đọc kế lấy 64
    dòng **mới nhất**, phần bị nhảy qua được đếm ở `taixiu.chat.unread` và ghi một dòng Warning — không bao giờ im lặng;
    (b) các dòng là lịch sử ở lần đọc đầu của một host (trên); (c) dòng `COMMIT` sau khi hơn 128 dòng mới hơn đã được đọc.
- Dòng không hiện được thành một dòng chữ: bỏ im lặng (client không bao giờ gửi dòng rỗng, TXCV:156) —
  `TaiXiuChatCommand.Showable` (N-8, NR-5, N2R-6):
  - phải có ít nhất **một điểm mã nhìn thấy được**: loại L, N, P hoặc S, không thuộc `Default_Ignorable_Code_Point` (bảng
    `TaiXiuChatCommand.DefaultIgnorable`, chép từ `DerivedCoreProperties-16.0.0.txt`, 4.174 điểm mã, có test ghim — .NET
    không có bảng của thuộc tính này; Unicode thêm vào thuộc tính thì thêm vào bảng) và không phải ký tự độn có tên (bốn ký
    tự độn Hangul, U+2800);
  - hơn **3 dấu kết hợp liền nhau** (loại M) ⇒ bỏ; ký tự "mặc định bỏ qua" chen giữa không ngắt chuỗi;
  - có ký tự đổi chiều chữ (U+202A–U+202E, U+2066–U+2069) ⇒ bỏ;
  - có ký tự điều khiển hay dấu tách dòng/đoạn ⇒ bỏ.

  Tab được ghi thành một dấu cách; dòng được lưu **là** dòng đã xét. Quá 50 ký tự ⇒ E8-g. Không hứa: ký hiệu mà phông
  không có hình (U+FFFC…) vẫn qua.

### 4.10 Bảng lệnh (`ZoneCommands`)

| Lệnh | Loại hàng | Ngân sách | Vượt ngân sách | Zone chưa đăng nhập |
|---|---|---|---|---|
| `1005` | `Foldable` | 3 lần liền, rồi 1 lần / 2 s — theo socket (N-7) | bỏ, không trả lời: zone đã đăng ký không mất gì; zone **chưa** đăng ký vẫn được đăng ký và được đẩy ảnh chụp ~1 s sau | bỏ: client gửi lại sau `[1,true]` |
| `1000` | `Ordered` | 10 lần liền, rồi 1 lần / 0,5 s (hệ cũ: 2/s) | **trả `cmd 1`** (E8-f), không vào hàng tiền | trả `cmd 1` (E8-h) |
| `1007`, `1009` | `Ordered` (không bao giờ bị bỏ vì hàng 8 khung) | chung "taixiu queries": 5 lần liền, rồi 1 lần / 250 ms — theo **người chơi**, trên mọi socket của người đó (`PlayerBudgets`; N-7, C-12) | trả khung rỗng | trả khung rỗng |
| `1011` | `Droppable` | 2 lần liền, rồi 1 / 3 s — theo **người chơi**, trên mọi socket của người đó (N-1) | trả `cmd 1` (E8-g) | bỏ |

P5 thêm vào `ZoneCommand` **hành động khi vượt ngân sách**: `Drop` (mọi lệnh của P4, giữ nguyên) hoặc `Answer` (handler tự
trả lời). Luật khởi động đổi thành: một lệnh `Ordered` có ngân sách **phải** dùng `Answer` (P4 §4.11, vòng 4).
- Lý do: trả lời từ chối không phải "bỏ im lặng", nên không phạm điều P4.6 vòng 4 lo.
- Đóng socket chỉ vì bấm nhanh thì quá nặng tay.

### 4.11 REST xếp hạng

`GET /gw/sa/?command=fetch-mini-game-ranking&gameName=…`, xác thực bằng access token như các lệnh `sa` khác:
- **Trả:** `{status:0, data:{topAssets:[{topUsers:[{displayName, total}]}]}}`, 10 người.
- **`gameName = "Tài Xỉu"`:** top **lãi ròng trong ngày nghiệp vụ** (00:00 giờ Việt Nam, `BusinessCalendar`, quy tắc 14).
  Lãi ròng = `Σ(refund + payout − stake)` (E9). Kết quả tính sẵn, giữ 60 s trong mỗi tiến trình `api`.
- **Minigame khác (chưa có):** danh sách rỗng.

Như đã làm (P5.4b2):
- Tính trên các ván **đã quyết toán** trong ngày (theo `settled_at`; chỉ mục V008 `(game_id, settled_at) WHERE status = 3`).
- Chỉ người có lãi ròng **> 0**, cao nhất trước; bằng nhau thì người chơi cũ hơn trước. Một bảng "xếp hạng" mà có số âm thì
  hiện "-5.000" cho người thua — không phải điều popup này muốn nói [AGENT, đánh giá].
- Mỗi tiến trình `api` đọc tối đa một lần mỗi 60 s, và đọc ngay khi sang ngày mới; trong lúc một yêu cầu đang đọc, các yêu
  cầu khác **của cùng ngày nghiệp vụ** chờ đúng lần đọc đó. Lần đọc đang chạy lúc 00:00 là của ngày hôm trước: người gọi
  của ngày mới chờ nó xong rồi đọc cho ngày của mình, không nhận bảng hôm qua (NR-6).
- **Cộng dồn, không gộp lại cả ngày** (N-4): tiến trình giữ lãi ròng theo người của ngày; mỗi lần đọc chỉ cộng các ván quyết
  toán từ lần đọc trước (số phiên lớn hơn ván cuối đã cộng), tối đa 100 ván mỗi truy vấn — tiến trình vừa khởi động giữa
  ngày đuổi kịp theo từng bước, bước đã đọc được giữ khi bước sau lỗi. Lần đọc có hạn riêng **5 s**, không chạy dưới yêu
  cầu của người hỏi đầu tiên.
- Lần đọc lỗi được **nhớ 5 s**: các yêu cầu đang chờ sau nó, và của vài giây kế, nhận cùng câu trả lời mà không đọc lại
  (client đứng dưới màn che không có hạn chờ).
- Đọc lỗi ⇒ trả bảng đọc được gần nhất **của cùng ngày**. Không có ⇒ **HTTP 503** `{status:1, data:{message}}`: client gỡ
  màn che và báo "Có lỗi xảy ra khi kết nối. Bạn vui lòng thử lại!" (GHN:173-180). Trả HTTP 200 thì client đọc
  `data.topAssets[0]` không có, ném lỗi trong `try` và **im lặng**.
- **Tài khoản thử không lên bảng** (soát P5.6, C-10; V011 `identity.player.is_test_account`): bộ thử e2e chơi trên production
  giữa người thật; tài khoản của nó được đánh dấu **trước lượt cược đầu** (lệnh `e2e-mark-test-account` của worker) và vị
  thế của nó bị bỏ ngay trong câu đọc của bảng. Lệnh từ chối người **đã cược**: bảng cộng mỗi ván một lần rồi không đọc lại,
  nên đánh dấu muộn sẽ làm các tiến trình `api` hiện khác nhau tới hết ngày. Dấu **chỉ** có nghĩa với bảng xếp hạng — sổ cái
  và đối soát không đọc nó. Chi tiết vận hành: `docs/VAN-HANH.md` ("Phía server của C-10").

### 4.12 Tải và sức chứa

| Điều | Con số | Xử |
|---|---|---|
| Nhu cầu cược ở D2 | 10.000 người, giả sử 30% chơi, 1,5 cược mỗi phiên, dồn vào 15 s cuối ⇒ **~300 cược/s** lúc cao điểm [ƯỚC LƯỢNG] | gom lô: ký quỹ bị chạm một lần mỗi lô. Mỗi cược riêng một giao dịch thì chạm trần dòng nóng ~200/s (P1) |
| Khả năng một lô | 256 cược = 257 bút toán + ~4 câu lệnh; P1 đo `COMMIT` 4.000 bút toán = 61 ms ⇒ ước một lô đầy ~10–15 ms ⇒ trần lý thuyết hàng nghìn cược/s [ƯỚC LƯỢNG — đo ở P5.5] | đo điểm gãy thật |
| Bão `310` | mỗi người trên mạng gửi ≥ 3 lần mỗi phiên (F7), dồn vào 3 khoảnh khắc ⇒ ~10.000 lần trong ~1 s | đã gộp và có ngân sách từ P3/P4. **Đã đo (V16 lượt 2, 2026-10-09):** mỗi lần hỏi một lần đọc ⇒ 10.000 lần hỏi giữ cả 24 giấy phép ~1 s, `310` p50 723 ms / p99 2.280 ms. **Đã sửa (2026-10-10):** đọc gộp — `BalanceReader`, THIET-KE-P4 §4.3 (không trả từ số dư đang hiện: câu trả lời phải là một lần đọc bắt đầu SAU lần hỏi). **V16 lượt 3 (2026-10-10, bộ đọc 2 làn, báo theo phần):** cửa DB hết chờ, nhưng `310` vẫn p50 216 / p99 496 ms ở bộ sinh tải trong khi trong bộ đọc chỉ p50 ≤ 25 ms ở các dòng có đợt ⇒ phần lớn nằm NGOÀI bộ đọc. **Đợt 2 (2026-10-10):** 4 làn, làn rảnh nhận lần hỏi ngay trên luồng người hỏi, báo lần lượt; đo riêng phần của host (`realtime.refresh.duration`); V16 đòi thêm số đếm của chính host và số vàng đúng — THIET-KE-P4 §4.3, VAN-HANH |
| Bão `1005` | đổi màu ⇒ 10.000 zone minigame đăng nhập lại ⇒ 10.000 lần đọc `round_player` theo khoá | qua cửa DB, gộp theo socket; đo ở P5.5. **Ai còn đọc theo khoá** — một chỗ gọi duy nhất, `TaiXiuNarrator.SnapshotAsync`: (1) `1005` của **chính socket** (cược nhận ở màu kia phải hiện), kể cả lần đẩy lại sau khi `1005` ấy đọc lỗi hay vượt ngân sách (NC-1); (2) ảnh chụp server gửi thay `1000` của một cược biết muộn, và lần đẩy lại của nó (§4.5); (3) ảnh chụp tự đẩy khi sổ host đang giữ là của một ván khác (cược nhận ở ván người kể chưa kể). Ảnh chụp **tự đẩy** khác — kể lại, tụt lại, thấy muộn — không đọc theo zone nữa (N-6, NC-2). Lần đọc vị thế của chính zone (theo khoá ván + người) đã có bộ đọc gộp của nó — `TaiXiuPositionReader` (`CoalescingReader`, THIET-KE-P4 §4.3): 2 làn × 1.000 cặp, MỘT câu lệnh theo khoá chính của `game.round_player` (`TaiXiuRoundStore.ReadPositionsAsync` cho nhiều cặp; 1.000 cặp giữa 200.000 vị thế: 5–9 ms, đo), command timeout 5 s của riêng nó; host đã dựng và chạy bộ đọc. **Chưa nối — backlog (2026-10-10).** Việc nối đã làm xong ở đợt 3 (commit `6c40184`: chỗ gọi ấy hỏi `positions.AskAsync((ván, người))` thay cho một lần đọc qua cửa DB cho từng zone; bảy test ở mức người kể, 12 đột biến đều đỏ, cả bộ test xanh), rồi được **gỡ lại** theo yêu cầu tiết chế của chủ dự án (chỉ làm phần cần thiết; không vòng soát nào đọc thêm) — bộ đọc vẫn được đăng ký và chạy, **không ai hỏi nó**; chỗ gọi vẫn đọc từng zone một qua cửa. Khôi phục: áp lại commit ấy (hoặc `git revert` commit gỡ), rồi chạy lại cả bộ test. Khi nối, đây là điều nó giữ: những gì lần đọc theo khoá đã hứa thì bộ đọc giữ, mỗi điều có test ở mức người kể: **tươi** — câu trả lời chỉ đến từ một câu lệnh GỬI SAU lần hỏi, mà lần hỏi được hỏi ở đúng chỗ lần đọc cũ đứng (trong `SnapshotAsync`, sau khi `1005` tới host) ⇒ cược đã COMMIT trước `1005` luôn có trong ảnh chụp, kể cả khi một câu lệnh cho CHÍNH người đó đang bay lúc cược được nhận (tab thứ hai của cùng người); **lỗi** — mọi kiểu hỏng của bộ đọc (lần đọc hỏng, lần hỏi hết 5 s ngân sách trong khi mọi câu lệnh chở nó đều treo, bộ đọc đã dừng cùng host) rơi đúng vào đường của một lần đọc hỏng (NC-1): lệnh `1005` không trả lời và không đóng socket, lượt của zone không gửi gì, zone còn "nợ `1005`" và đọc theo khoá lại ở lượt kế, không gì ném ra khỏi lượt của zone; câu lệnh treo bị bỏ lại ở ngân sách đọc 1 s (THIET-KE-P4 §4.3) **không** phải là lỗi của `1005`: lần hỏi đi tiếp trong câu lệnh kế và ảnh chụp tới sau 1 s; socket kết thúc thì lần hỏi kết thúc theo, không đếm là lỗi, không đẩy lại; **ngân sách** `1005` của socket (3 lần, rồi 2 s một lần) vẫn tiêu TRƯỚC lần hỏi — yêu cầu vượt ngân sách không tốn lần đọc nào. Số đo: `taixiu.position.asks{outcome}` / `.ask.duration` / `.read.pairs` / `.read.duration` / `.reads.left` (§4.13). **Đo — con số việc nối sẽ mua được (cùng ngày, chế độ "đợt trên host", 10.000 `1005` cùng lúc, hai lượt):** 10.000 câu lệnh qua cửa → **105–133** (29–146); câu trả lời cuối 813–874 ms → **282–304 ms**; cửa DB giữ 2 giấy phép thay cho cả 24 suốt đợt; từng `1005` thì không nhanh hơn (p50 18–28 ms so với 8–16 ms) — bảng và điều kiện đo ở THIET-KE-P4 §4.3, "Đo — đợt 3" |
| Khung lớn | `1005` (~100 kết quả + 15 tin) ~5 KB; `1009` 500 dòng ~40 KB; `1007` mọi lượt (≤ 20.000 dòng, ~1 MB; P7c Q5) | trong sức hàng gửi (256 khung, không trần byte chiều ra); trần an toàn 20.000 dòng của `1007` |
| Kết nối DB | `BetWriter` 1 + người lái 1 + người kể 1, đi qua bể của sổ cái (P4 §4.8 đã dành chỗ) | ≤ 40 + 1 mỗi `gamehost` không đổi |

### 4.13 Đối soát và quan sát

**`LedgerReconciler` thêm:**
- Ván `settled`/`voided` có ký quỹ = 0.
- Ván đang sống có ký quỹ = `Σ game.bet.amount`.
- Mỗi ván `Σ stake = Σ(refund + payout) + Σ rake`.
- `Σ round_player.rake` của ván đã quyết toán = `Σ` bút toán vào `house_rake` tham chiếu ván.
- Không có ván sống quá `closes_at + pay_ms + 60 s` — tức game đang đứng (DB lỗi lúc quyết toán, phanh ký quỹ đã đóng).
- Giữa hai ván cũng vậy: ván mới nhất đã xong quá `pay_ms + 60 s` mà chưa có ván nào mở, **trong khi một host đang giữ
  quyền lái và đã giữ ít nhất 60 s** (neo vào `acquired_at`; M-6, M2-S3) **và công tắc của game đang mở, đã mở ít nhất
  60 s** (§4.14: game đóng bởi công tắc không phải là "game đứng"). Từ D4-1 và D5-3 (§4.8), bản hỏi lại quyền của chính
  mình giữ dấu cũ — hết hạn hay chưa — nên 60 s ân hạn tính từ lần nhận **đầu tiên** của `holder_id` đó. Khoảng cách từ
  đó tới lúc bản lái **biết** mình có quyền **không có trần** (soát vòng 5, D5-5 sửa câu "nhiều nhất 10 s" của vòng 4):
  một lần hỏi không nghe trả lời là một hai giây, nhưng một **chuỗi** những lần như thế (lần nào cũng được ghi, không
  lần nào nghe thấy: `COMMIT` chậm hơn 2 s kéo dài) hay một lần DB mất thì giữ dấu đầu tiên lâu chừng ấy. Hệ quả là
  **đúng**: khi bản lái rốt cuộc có quyền mà game vẫn đứng thì phép này **báo** (trước D4-1 nó không bao giờ báo: dấu
  bị dời ở mỗi lần hỏi). Một dấu hiệu chẩn đoán đi kèm, ở `game-status`: `lease.epoch` tăng trong khi `held_seconds`
  **cứ lớn dần** = các lần nhận được ghi mà không được nghe; `epoch` tăng mà `held_seconds` **về 0** = container khởi
  động lại. Hai điều phép này **không thấy**, đã cân nhắc và chấp nhận (soát vòng 3, D3-5):
  - **Host chết trong vòng 60 s sau mỗi lần khởi động**, trước khi kịp mở ván: mỗi lần nhận lại quyền của chính mình (vế
    `holder_host`) là một dấu `acquired_at` mới ⇒ phép này im lặng mãi, và phép "ván sống quá hạn" cũng im (không có ván
    sống). Dấu hiệu nằm **ngoài đối soát**: số lần container khởi động lại (`docker inspect -f '{{.RestartCount}}'`), và
    `epoch` của quyền lái **tăng 1 sau mỗi lần khởi động** — dòng log "this host (…) drives the rounds now (lease epoch
    N)" lặp lại với N tăng dần, và `lease.epoch` trong câu trả lời của lệnh `game-status` (§4.14). Cảnh báo tự động theo
    hai số đó là việc của P7.
  - **Quyền hết hạn rồi được gia hạn sống lại giữ nguyên dấu cũ** (gia hạn không dời `acquired_at`): sau một lần DB mất
    lâu hơn `pay_ms + 60 s`, lượt đối soát nào rơi đúng vào giữa lần gia hạn đầu tiên được trả lời và lần mở ván ngay sau
    đó (~0,2 s) sẽ báo "game đứng" một lần — một phần năm giây so với chu kỳ đối soát.
- Lệch ⇒ ghi Error (cảnh báo Telegram là P7).
- **Mười phép kiểm ván đang chạy** (`LedgerReconciler`; năm phép đầu từ P5.4b2, bốn phép sau từ soát P5.6 vòng 1 — M-3 —
  và vòng 2, phép thứ mười từ vòng 4), cùng giao dịch REPEATABLE READ chỉ đọc với các phép kiểm sổ cái, nên mọi phép thấy
  DB ở cùng một thời điểm:
  1. `EndedRoundEscrowIsEmpty` — ván `settled`/`voided` có ký quỹ = 0;
  2. `LiveRoundEscrowHoldsItsBets` — ván đang sống có ký quỹ = `Σ game.bet.amount`;
  3. `RoundOutcomeReturnsItsStakes` — mỗi ván `Σ stake = Σ(refund + payout) + Σ rake`; vị thế **thiếu kết quả** được đếm
     riêng (phép cộng bỏ qua NULL);
  4. `RoundRakeIsBooked` — `Σ round_player.rake` = bút toán vào `house_rake` tham chiếu ván (ván chưa quyết toán thì phải
     = 0);
  5. `RoundOutcomeFollowsItsDice` — kết quả lưu của **từng vị thế** đúng với luật, tính lại từ xúc xắc và mức phế của
     chính ván (nhân chứng độc lập, không gọi lại `Games.TaiXiu`);
  6. `RoundMatchedIsEachSidesStake` — sau cân cửa, mỗi cửa giữ đúng `matched` của ván;
  7. `RoundPositionsEqualTheirBets` — mỗi vị thế bằng tổng các cược của nó (mức cược luôn luôn; phần hoàn khi đã có), và
     ván đã có xúc xắc thì **mọi cược phải có phần hoàn** — cược thiếu được đếm riêng (M2-5);
  8. `RoundPaidEachPlayerItsOutcome` — sổ cái trả cho **từng người** đúng `refund + payout` (ván quyết toán) hay đúng
     `stake` (ván huỷ-hoàn);
  9. `GameKeepsItsSchedule` — hai câu lệnh: ván sống quá hạn, và "game đứng giữa hai ván" (hai gạch đầu dòng ngay trên).
  10. `GameHasItsSwitch` (soát vòng 4, M4-3) — game nào **có dòng quyền lái** (`game.lease`) thì phải **có dòng công tắc**
      (`game.game_switch`, §4.14). Thiếu ⇒ **lỗi (Error) ngay**: game đó không mở được ván nào, người lái chỉ nói một lần
      mỗi lần khởi động, và `game-switch` không tạo được dòng — chỉ một migration sửa được. Trước đó không phép nào thấy.
- **Một lời nhắc, không phải lỗi** (soát vòng 4, M4-3): game **đóng bởi công tắc quá 1 giờ**
  (`LedgerReconciler.ClosedSwitchNotice`) ⇒ **mỗi lượt đối soát ghi một dòng Warning** — "Reconciliation notice (subject
  100): game 100 has been closed by its switch for … — by <ai>, at <lúc> (<lý do>); it opens no round until it is opened
  again (game-switch 100 open)". Lượt đối soát **vẫn sạch** (`IsClean`, dòng "Reconciliation clean", mã thoát 0 của lệnh
  `reconcile` — lời nhắc ra stderr): không có gì hỏng. Lý do: phép "game đứng giữa hai ván" **cố ý im** với game đang đóng,
  và chính sự im lặng đó làm một lần tạm dừng **bị quên** trông khoẻ mạnh — "sạch" suốt nhiều ngày. **Một điều kiện
  nữa** (soát vòng 5, quyết định của người dẫn — đảo câu "không có điều kiện nào khác" của vòng 4): chỉ nhắc game **đã
  từng có ván** (`EXISTS` một dòng `game.round` của game đó). Một game **mới** được migration thêm vào ở trạng thái đóng
  (§4.14) — các bàn bài của P6 — có thể chờ nhiều ngày tới lần mở đầu tiên: đó không phải một lần tạm dừng, không ai
  quên nó, và một dòng Warning mỗi 5 phút suốt những ngày đó chỉ dạy người vận hành bỏ qua dòng này.

**Số đo** (meter `Platform.Games`, đi vào dòng số đo của `gamehost` — chỉ meter của chính host đó, như số của bus; đã làm ở
P5.4c):
- `taixiu.bets{outcome}` — `taken`, `refused <lý do>`, `busy`, `unknown` (host dừng khi lô có thể đã vào ván); mỗi cược
  đếm **một lần**, cả khi bị trả "bận" lúc host dừng;
- `taixiu.bet.confirm` (ms, từ lúc vào hàng tới lúc trả lời);
- `taixiu.batch.size`, `taixiu.batch.duration` (ms, từ lần gửi đầu tới khi biết kết quả, gồm cả gửi lại);
- `taixiu.batch.resends` (số lần một lô phải đi lại) và `taixiu.batch.age` (ms, tuổi của lô ở mỗi lần đi lại). Một
  `BetWriter` kẹt sau một lô thì không trả lời cược nào, nên các số ở trên **đứng im**; hai số này thì không — `resends`
  tăng đều và `max` của `age` lớn dần qua từng dòng số đo (soát vòng 2, M2-1);
- `taixiu.round.transitions{kind}` — `open`, `close`, `settle`, `freeze`, `void` do người lái của host này làm;
- `taixiu.lease{event}` — `acquired`, `lost`, `lapsed`, `offered`, `handed-over`, `taken` (bị nhận sau một lời mời đã gửi
  mà không được trả lời — §4.8);
- **những gì một lượt xả đếm thì không bao giờ lên dòng số đo** (soát vòng 3, D3-4): `taixiu.lease{offered | handed-over |
  taken | lost}` và các `close`, `freeze`, `void`, `settle` mà lượt xả tự làm đều được đếm **sau** `SIGTERM`, khi dòng số
  đo — một dịch vụ nền — đã dừng và không ghi dòng cuối (thứ tự dừng của P4, không đổi ở đây). Dấu vết duy nhất của một
  lượt xả là các dòng log của người lái (§4.8);
- `taixiu.narrator.lag{kind}` (ms, từ mốc giờ DB của bước — `opens_at`, `closed_at`, `voided_at` — tới lúc người kể kể nó).
  `open` và `close` đo trên đồng hồ DB cộng thời gian trôi ở host (NC-4), và đọc **sau khi** mọi zone đã được trao khung
  (NC-5: đọc trước đó thì nó nói người kể *quyết định* kể lúc nào); `void` còn so đồng hồ tường của host với `voided_at`;
- thay cho `taixiu.frames{kind, outcome}` dự kiến: `taixiu.narrations{kind}` (`new-round`, `close`, `totals`, `chat`, `void`,
  `retell` — `retell` đếm cả lần đóng cược / mở ván thấy muộn), `taixiu.watchers` (số zone đang nhận),
  `taixiu.watch.behind{reason}` (`overflow`, `queue-full`, `late`: zone nhận ảnh chụp thay khung; `late` là khung đóng cược
  / mở ván chờ lượt quá 1 s — phán quyết V16 chấm số này), `taixiu.snapshots{outcome}` (`sent`, `none`, `failed`). Đếm theo
  từng khung × từng zone thì 20.000 zone nhân mọi con số lên mà không nói thêm gì; các số trên trả lời đúng câu P5.5 cần:
  người kể có kịp không, zone nào tụt lại;
- `taixiu.chat.held` — dòng chat không được kể cho cả phòng: chờ lượt quá 5 s, hoặc vượt giới hạn hàng chờ — **mất** khỏi
  chat trực tiếp (chỉ người viết nhận). Dòng chỉ bị trễ thì không đếm;
- `taixiu.chat.unread` — dòng chat host này **không đọc**: bị nhảy qua khi chat được viết nhanh hơn mức đọc được (hơn 256
  dòng/giây kéo dài). Khác 0 là đang bị lũ; không ai nhận các dòng ấy, kể cả người viết.
- **vị thế của chính người chơi, qua bộ đọc gộp** (`TaiXiuPositionReader`; các số do chính bộ đọc tạo trên đồng hồ đo của
  game, và **đứng yên chừng nào người kể chưa hỏi nó** — §4.12, dòng "Bão `1005`"; khi nối, chúng chuyển vào
  `TaiXiuMetrics`): `taixiu.position.asks{outcome}` (`answered`, `failed`, `late` — `late`: hết 5 s ngân sách trong bộ đọc; khi nối, mỗi
  `failed`/`late` của một `1005` cũng là một `taixiu.snapshots{failed}`), `taixiu.position.ask.duration` (ms, **bên trong bộ
  đọc**: từ lúc hỏi tới lúc câu trả lời được đặt), `taixiu.position.read.pairs` (số cặp ván–người mỗi lần đọc; `count` = số
  câu lệnh — toàn 1 dưới một bão `1005` nghĩa là lại mỗi ảnh chụp một lần đọc), `taixiu.position.read.duration` (ms, câu
  lệnh của một lần đọc, tính cả lúc chờ cửa: ngân sách đọc 1 s được đặt theo số này), `taixiu.position.reads.left` (số lần
  đọc bị bỏ lại ở ngân sách ấy; host khoẻ: 0).

### 4.14 Công tắc vận hành — tạm dừng một game (quyết định C-2)

**Để làm gì.** Người vận hành cần **ngăn một game mở ván mới** — trước một lần bảo trì, hay khi game có dấu hiệu sai — mà
không phải dừng host và không đụng tới ván đang chơi. Làm **một lần cho mọi game**: Tài Xỉu đọc nó từ nay, các bàn bài của
P6 sẽ đọc cùng bảng đó.

**Bảng** `game.game_switch` (V012) — mỗi game một dòng:

| Cột | |
|---|---|
| `game_id smallint PRIMARY KEY` | gid của game (100 = Tài Xỉu) |
| `open boolean NOT NULL` | game được mở ván mới hay không |
| `changed_at timestamptz NOT NULL` | lần **đổi** gần nhất, theo giờ DB (lệnh không đổi gì thì không dời mốc này) |
| `changed_by text NOT NULL` | ai đổi — tên người, như lệnh được truyền (1–100 ký tự) |
| `note text` | lý do, tuỳ chọn (≤ 500 ký tự) |

- **Id của migration kế tiếp phải xếp SAU `20261011000000`** (soát vòng 4, M4-10). V012 mang id
  `20261011000000_GameSwitch` — một dấu thời gian đi **trước** ngày nó được viết (2026-10-10). Một migration viết sau đó
  với dấu thời gian "thật" nhỏ hơn sẽ xếp **trước** V012: trên một DB mới nó chạy trước (bảng công tắc chưa có — một
  migration của P6 cần `INSERT` vào bảng đó sẽ hỏng), còn trên production — nơi V012 đã áp — nó chạy **sau**. Hai thứ tự
  khác nhau giữa DB mới và production là cái bẫy; CI chỉ bắt được trường hợp đầu. Id của V012 **giữ nguyên** (quyết
  định của người điều phối); id của V013 trở đi phải lớn hơn `20261011000000`.
- Dòng của Tài Xỉu được V012 thêm ở trạng thái **mở** (game đang sống). **Game mới nhận dòng ĐÓNG** từ chính migration đưa
  nó vào, và người vận hành mở nó. Game **không có dòng** thì không mở được ván nào.
- Quyền của vai trò chạy (`platform_app`): `SELECT`, và `UPDATE` đúng bốn cột `open, changed_at, changed_by, note`. Không
  `INSERT`, không `DELETE`, không đổi `game_id`: thêm một game là việc của migration. `gamehost` và `worker` dùng chung
  một vai trò, nên "chỉ lệnh của worker được ghi" là luật của mã: chỗ ghi duy nhất là `GameSwitchStore.SetAsync`, và chỉ
  lệnh `game-switch` gọi nó; `gamehost` chỉ đọc.

**Luật nằm trong DB — là một điều kiện của chính câu lệnh mở ván** (`TaiXiuRoundStore.OpenAsync`; `$4` là `game_id`):

```sql
INSERT INTO game.round (…)
SELECT …
  FROM clock
 WHERE <quyền lái còn hiệu lực>
   AND EXISTS (SELECT 1 FROM game.game_switch AS sw WHERE sw.game_id = $4 AND sw.open)
   AND NOT EXISTS (<ván mới nhất còn sống, hoặc còn trong giờ trả thưởng>)
```

- Không host nào — phiên bản nào, tin điều gì — mở được ván của một game đang đóng. Không có khoá nào được thêm: lệnh mở
  ván hoặc thấy công tắc mở (ván được mở), hoặc không.
- **Đóng không bao giờ huỷ ván và không đụng tới tiền.** Ván đang `open` lúc đóng công tắc vẫn nhận cược, đóng cược đúng
  giờ, quyết toán như mọi ván. Chỉ ván **kế tiếp** không mở. Game đứng **giữa hai ván** cho tới khi công tắc mở lại.

**Người lái** (`RoundDriver.OpenAsync`). Lệnh mở ván bị từ chối ⇒ người lái **đọc công tắc** để biết đây là kiểu từ chối
nào:
- công tắc mở ⇒ lý do khác (DB chưa coi giờ trả thưởng đã hết, vừa mất quyền lái) ⇒ hỏi lại sau 100 ms như trước;
- công tắc **đóng** ⇒ hỏi lại **mỗi 1 s** (`PausedPoll` — bằng nhịp một host chưa có quyền hỏi nhận quyền), không lặp nóng:
  mỗi giây ba câu lệnh nhỏ (đọc ván, lệnh mở bị từ chối, đọc công tắc), chừng nào game còn đóng. Nó **giữ quyền lái** và
  vẫn gia hạn như thường.
- Ghi **một** dòng Information lúc bắt đầu chờ — `paused — the game's switch was closed by <ai> at <lúc> (<lý do>)` — và
  **một** dòng lúc ván đầu tiên mở lại — `the game's switch is open again; the game goes on with round #N`. Mở lại ⇒ có
  ván trong vòng 1 s.
- Game không có dòng công tắc ⇒ cũng chờ như vậy, nhưng dòng ghi ra là **Error** (một lần): đó là một lần triển khai hỏng,
  không phải lựa chọn của người vận hành.

**Đối soát.** Phép "game đứng giữa hai ván" (§4.13) **không báo** một game đang đóng bởi công tắc; mở lại thì game được
cho 60 s ân hạn tính từ `changed_at` (người lái có ván trong 1 s — một lượt đối soát rơi đúng giây đó không được báo sai),
hết ân hạn mà vẫn không có ván thì **báo lại**. Phép "ván sống quá hạn" **không đổi**: ván đang sống phải đi tới cùng dù
công tắc nói gì, nên một ván kẹt dưới công tắc đóng vẫn là ván kẹt. Từ soát vòng 4 (M4-3): game đóng **quá 1 giờ** — và
**đã từng có ván** (vòng 5) — được
**nhắc bằng một dòng Warning mỗi lượt** (không phải lỗi — lượt đối soát vẫn sạch), và game **có dòng quyền lái mà không
có dòng công tắc** là một **lỗi** (`GameHasItsSwitch`) — chi tiết ở §4.13.

**Người chơi thấy gì khi game tạm dừng** — đúng thứ họ thấy **giữa hai ván** hôm nay, kéo dài ra; không có gì được thiết
kế thêm:
- Ván cuối chơi xong bình thường (lộ bát, trả thưởng). Hết giờ trả thưởng, **không có ván mới**: khung `1002` không tới,
  màn hình giữ kết quả ván cuối, đồng hồ đứng **`00`**.
- Người mở game lúc đó nhận ảnh chụp `1005` của ván cuối ở pha kết quả với thời gian còn lại 0 — cùng cảnh đó.
- Bấm cược ⇒ bị từ chối với thông báo **"Đã hết thời gian đặt cược."** (E8-a), bao nhiêu lần cũng vậy. Chat, lịch sử, thống
  kê phiên, xếp hạng vẫn chạy.
- **Chỗ xấu, chỉ ghi lại, không sửa ở đây:** không có lời nào nói với người chơi rằng game đang **tạm dừng** hay bao giờ
  mở lại — họ thấy một đồng hồ đứng ở `00` và một câu "hết thời gian đặt cược" lặp lại. Muốn có thông báo riêng thì cần
  một khung/thông điệp mới và một quyết định của chủ dự án (client không có sẵn trạng thái "bảo trì" cho Tài Xỉu).

**Hai lệnh của `worker`** (chạy một lần trong container của nó, bằng cấu hình và vai trò DB của chính nó — như `reconcile`;
có trong bảng lệnh của `Program.cs` và trong nhãn image `platform.worker.commands`, `tools/test_worker_commands.py` giữ
các chỗ đó khớp nhau; stdout chỉ mang câu trả lời, một dòng JSON; mã thoát **0** = xong, **3** = game không có trong DB,
**4** = không chạy được — cố ý tránh **1** (mã của `docker exec` khi container không chạy, và của một tiến trình chết),
**2** (mã `worker` trả khi nó không có lệnh được gọi) và 125–127 của Docker; bảng đầy đủ ở VAN-HANH §15; soát vòng 4,
M4-10). `--healthcheck` chỉ là lệnh thăm dò khi là tham số **đầu tiên**: nằm trong tham số của hai lệnh này thì nó là một
tham số (sai) của lệnh, không biến lệnh thành lệnh thăm dò:

- `game-switch <game id> open|close --by <tên> [--note <lý do>]` — **một dòng JSON**: dòng công tắc **trước** và **sau**:
  ```
  {"game":100,"changed":true,
   "before":{"open":true,"changed_at":"2026-10-10T04:00:00.000Z","changed_by":"migration V012","note":"…"},
   "after":{"open":false,"changed_at":"2026-10-10T09:12:31.482Z","changed_by":"hung","note":"bảo trì 15 phút"}}
  ```
  (in ra trên một dòng; xuống dòng ở đây cho dễ đọc). **Lặp lại được**: game đã ở đúng trạng thái được yêu cầu thì
  **không ghi gì** — `"changed":false`, `before` và `after` giống hệt nhau, và ai đã đóng game, lúc nào, vẫn là người đó,
  lúc đó. Game không có dòng ⇒ từ chối, không tạo dòng. Sau `after` là **đúng phần đuôi của `game-status`** (soát vòng
  4, M4-2; vòng 5, D5-1), đọc trong **cùng giao dịch** với lần ghi: `"switch_unknown_to_driver"` (ba giá trị),
  `"tell_after_seconds"`, và `"warning"` hoặc `"pending"` khi có — định nghĩa ngay bên dưới. Một lệnh `close` vừa ghi
  xong trả `null` + số giây phải chờ; một lệnh `open` trả `false` + `null`.
- `game-status <game id>` — **một dòng JSON**, mọi thứ đọc trong một câu lệnh, cùng một lần đọc đồng hồ DB:
  ```
  {"game":100,"at":"…Z","switch":{"open":true,"changed_at":"…Z","changed_by":"…","note":null},
   "lease":{"holder_host":"3f9c1a2b7d4e","epoch":41,"held":true,"offered":false,"held_seconds":312.4,"expires_in_seconds":8.7},
   "round":{"sid":18230,"status":"open","age_seconds":12.3,"closes_in_seconds":37.7},
   "switch_unknown_to_driver":false,"tell_after_seconds":null}
  ```
  `lease.holder_host` là **tên máy của container** đang giữ quyền (`Environment.MachineName` — tức mã container 12 ký tự
  hex mà Docker đặt làm hostname; `deploy/` không đặt `hostname:` hay `container_name:` nào), **không phải** tên dịch vụ
  kiểu `platform-gamehost-green-1`: đừng so nó với một chuỗi cố định (soát vòng 4, M4-1). `lease.held` = quyền **chưa hết
  hạn**; `held_seconds` tính từ lúc người giữ nhận quyền (dấu `acquired_at`, §4.8).
  `lease.epoch` tăng 1 mỗi lần quyền đổi chủ hay host khởi động lại — con số trả lời câu "host có đang chết đi sống lại
  không" mà phép đối soát không thấy (§4.13, D3-5). `round.age_seconds` tính từ lần ván chuyển trạng thái gần nhất.
  **Phần đuôi — host đang lái có biết công tắc không** (soát vòng 4, M4-2; **định nghĩa lại ở vòng 5, D5-1**). Hai
  trường luôn có mặt, theo đúng thứ tự này, ở cuối dòng JSON của **cả hai lệnh**; sau chúng là nhiều nhất một câu chữ:

  | `switch_unknown_to_driver` | `tell_after_seconds` | câu kèm theo | nghĩa |
  |---|---|---|---|
  | `true` | `null` | `"warning":"round #N opened after the switch was closed: the host that drives game 100 does not know the switch — an older game host, a rollout that has not finished: finish the rollout. (A round whose opening was in flight when the switch closed reads the same: no round follows that one, and this ends with its schedule.)"` | công tắc **đóng**, ván mới nhất **mở sau** `changed_at`, và ván đó **còn sống** hoặc ván kế tiếp **còn có thể mở theo lịch** (giờ trả thưởng của nó + 2 s cho lượt người lái chưa qua) |
  | `false` | `null` | không có | công tắc **mở** (không có gì để biết); hoặc **đóng** và thời điểm mà một host *không biết công tắc* phải mở ván **đã qua mà không ván nào mở**: ai đang lái cũng **đang theo** công tắc |
  | `null` | số giây ≥ 0 | `"pending":"cannot tell yet whether the host that drives game 100 knows the switch: look again after N s"` | **chưa nói được**: công tắc vừa đóng, chưa tới lúc một ván phải mở. **Không** có nghĩa "host biết" |

  - **Bằng chứng HẾT HẠN.** "Ván mới nhất mở sau khi công tắc đóng" là một dữ kiện về **ván đó**; nó chỉ nói lên điều gì
    về **người lái** chừng nào một người lái *phớt lờ công tắc* còn đang làm việc với nó. Ván đó kết thúc và **không ván
    nào theo sau trong lịch của nó** thì chính điều đó là bằng chứng ngược lại ⇒ `false`. Bản vòng 4 không có điều kiện
    này: cờ đứng ở `true` kèm "the game goes on … finish the rollout" **suốt thời gian game đóng** — cả sau khi màu mới
    đã nhận quyền, chơi xong ván của màu cũ và dừng game đúng như sổ tay bảo (lần triển khai **đã** xong, game **không**
    chạy tiếp), và cả sau một ván mà lệnh mở đã chạy trong vài mili-giây giữa lúc `close` ghi và lúc nó commit (D4-4)
    trên một stack hoàn toàn khoẻ. Ở trường hợp sau, cờ vẫn là `true` **trong lúc ván đó còn sống** (chừng 80 s) — câu
    cảnh báo nói rõ điều đó trong ngoặc — rồi tự về `false`.
  - **Lịch dùng để tính**, lấy từ ván mới nhất: ván đang cược ⇒ `closes_at` + `pay_ms`; đã đóng / đã quyết toán ⇒
    `closed_at` + `pay_ms`; đã huỷ-hoàn ⇒ chính `voided_at` (sau một lần hoàn, ván mới được hỏi mở ngay); chưa có ván ⇒
    ngay. Với giá trị `null`, mốc đó **không sớm hơn `changed_at`** (trước khi công tắc đóng thì chưa có gì để phớt lờ),
    cộng 2 s; ván **còn sống** thì luôn là `null`/`true` dù lịch của nó đã qua (đóng cược trễ: chưa ván nào theo sau được).
  - **Không cần gì của quyền lái** — nên có hai điều nó không thấy: (1) **không ai lái cả** (cũng không ván nào mở ⇒
    `false`): nhìn `lease.held`; (2) một host không biết công tắc mà mở ván kế tiếp **trễ hơn 2 s** so với lịch: đúng
    lúc đó đọc ra `false`, tới khi ván mở lại thành `true` — quy tắc "`settled`/`voided` với `age_seconds` > 15" của sổ
    tay vẫn là thứ giữ người vận hành.

**Thăm dò sau triển khai** (văn bản cho người giữ `deploy/scripts` đưa vào script — **chưa có trong script nào**; sửa ở
soát vòng 4, M4-1: bản trước thử `holder_host` với chữ "gamehost", mà `holder_host` là mã container ⇒ phép thử **hỏng trên
mọi lần triển khai khoẻ mạnh**). Đúng ba dòng, chạy sau khi game host màu mới đã phục vụ:

```bash
status="$(docker exec "$project-worker-1" dotnet Platform.Worker.dll game-status 100)" || fail "game-status could not run (exit $?)"
echo "$status" | jq -e '.lease != null and .lease.held and (.lease.offered | not) and .lease.epoch >= 1' > /dev/null || fail "nobody drives game 100: $status"
echo "$status" | jq -e 'if .switch.open then .round != null and (.round.status == "open" or .round.age_seconds < 30) else .switch_unknown_to_driver != true end' > /dev/null || fail "game 100 is open and no round is moving, or closed and its driver does not know the switch: $status"
```

- **Dòng hai — có host đang lái:** dòng quyền tồn tại, **đang được giữ** (`held` = chưa hết hạn), **không còn nằm trên lời
  mời** (`offered` = màu cũ còn đang xả và chưa ai nhận) và đã từng được nhận (`epoch` ≥ 1). Không thử tên máy.
  Muốn chứng minh **chính màu mới** đang lái thì đọc `lease.epoch` **trước** bước đổi màu và đòi nó **tăng** — nhưng chỉ
  khi lần triển khai có đổi màu thật: `gamehost.sh` in `gamehost: unchanged — …` và thoát 0 khi image game host không
  đổi, và lúc đó epoch đứng yên là **đúng**.
- **Dòng ba — game đang đi, hoặc đang tạm dừng có chủ ý:** công tắc **mở** ⇒ phải có ván, và ván đó đang nhận cược hoặc
  vừa chuyển trạng thái trong 30 s (một ván `closed`/`settled` lâu hơn `pay_ms` + vài giây là game không đi). Công tắc
  **đóng** ⇒ **không coi là hỏng** — triển khai trong lúc tạm dừng chính là việc công tắc sinh ra để làm ("trước một lần
  bảo trì") — và chỉ hỏng khi `switch_unknown_to_driver` là **`true`** (soát vòng 5, D5-1: `false` và `null` đều qua).
  `null` nghĩa là "chưa nói được": script **nói ra** điều đó (in trường `pending`), không coi là đạt-vì-biết; muốn một
  câu trả lời dứt khoát thì chờ `tell_after_seconds` rồi hỏi lại. Sau một lần triển khai trọn vẹn, một ván màu cũ mở
  sau khi công tắc đóng vẫn cho `true` **cho tới khi màu mới chơi xong ván đó và hết lịch của nó** (tối đa một ván +
  17 s) rồi mới về `false` — phép thăm dò chạy đúng lúc đó sẽ đỏ, và thử lại sau `closes_in_seconds` + 17 s (cộng vài
  giây cho lần đóng cược) là xanh. Script
  nên in thêm một dòng nhắc khi đóng: `game 100 is closed by <changed_by> since <changed_at>`.
- **Thử lại trước khi kết luận:** ngay sau khi màu cũ thoát, quyền lái có thể còn nằm trên lời mời hoặc vừa hết hạn, và
  màu mới (hỏi mỗi giây) nhận nó trong vòng 1 s; ván đầu tiên của một DB trống cũng mở sau đó vài trăm mili-giây. Chạy
  ba dòng mỗi giây một lần, tối đa ~10 s, lần nào đạt thì thôi.
- **Mã thoát của dòng một:** 0 = có câu trả lời; mọi mã khác là không đọc được trạng thái (bảng mã ở VAN-HANH §15) —
  không bao giờ coi một lần không đọc được là "game ổn".

**Lần triển khai đưa V012 lên — trạng thái mà công tắc chưa có tác dụng** (soát vòng 4, M4-2). `rollout.sh` chạy
migrator trước, một mình: bảng có, dòng Tài Xỉu **mở**. Rồi `api`/`worker` mới lên (từ đây có hai lệnh), rồi mới tới bước
đổi màu game host. Suốt quãng **từ lúc `worker` mới lên tới lúc màu mới nhận quyền lái** — và **vô thời hạn** nếu lần
triển khai dừng ở đó (màu mới không khoẻ, `gamehost.sh` gỡ nó, màu cũ chạy tiếp) — game host **đang lái** là bản cũ: câu
lệnh mở ván của nó không có điều kiện công tắc. `game-switch 100 close` lúc đó **ghi được dòng, trả `"changed":true`, mã
thoát 0 — và ván vẫn mở tiếp**. Dữ liệu tự nói điều đó (`switch_unknown_to_driver` = `true`, ở trên), và việc phải làm
là **hoàn tất lần triển khai**: màu mới đọc dòng công tắc đã đóng sẵn và dừng ở ranh giới ván kế tiếp — từ lúc ván cuối
của màu cũ hết lịch, cờ về `false` và đứng ở đó suốt thời gian game đóng. **Lùi về bản trước V012 thì
không làm được**: `tools/vps.sh rollback` gửi cho cổng danh sách migration của commit đích (`--knows`), và
`deploy/scripts/stage-gate.sh` từ chối khi DB đã áp một migration mà commit đó không biết — nên câu "lùi game host về bản
cũ thì công tắc mất tác dụng" của bản trước nói về một đường mà công cụ đã chặn. (Chạy tay một image cũ thì vẫn vậy:
mã cũ không biết công tắc.)

---

## 5. Vá client trong P5

**Không có vá client nào.**

Vá 5.1 từng được dự trù: sửa ảnh luật `IMG/tut_tx.png` cho khớp phế. Chủ dự án chọn E2 = C (giữ ảnh), nên không làm.

Lỗi phân trang của popup lịch sử (TXBHV:61-63: đúng 12 mục thì không sang được trang 2) là lỗi sẵn
của client, không do server mới gây ra. Ghi lại, không sửa trong P5 (nguyên tắc "không tự vẽ việc").

---

## 6. Khi có sự cố

| Sự cố | Hệ thống làm gì |
|---|---|
| `kill -9` `gamehost` đang lái | Docker khởi động lại (~2 s), container nhận lại quyền ngay (cùng tên máy) ⇒ khôi phục theo bảng 4.8. Thường là **chạy tiếp**; chỉ huỷ-hoàn nếu lỡ đúng lúc đóng cược. Socket nối lại (vá 5.1 của P4) ⇒ `1005` ⇒ cảnh đúng |
| Đổi màu | Trao quyền giữa ván; một lần đổi màu khoẻ mạnh không huỷ ván nào (4.8) — kể cả khi DB mất vài giây đúng lúc đó: màu cũ không kết luận gì từ sự im lặng của DB, và tự đóng cược (dù trễ) ván đã tới giờ. Ba đường vẫn huỷ-hoàn một ván (quyền hết hạn; màu mới không hỏi nhận trong 3 s; lượt xả kết thúc mà chưa trao được) — 4.8 |
| Dừng hẳn | Huỷ-hoàn ván đang nhận cược — trừ ván còn dưới **8 s** tới giờ đóng lúc nhận `SIGTERM` (3 s chờ kế nhiệm + 5 s cuối): ván đó được đóng cược rồi quyết toán. Quyết toán ván đã đóng **đúng `settle_at`** — chờ tối đa 9 s, không sớm — rồi thoát; ván host này tự quyết toán thì **không được đẩy số dư** tới sảnh của nó (4.8). Hết 60 s của lượt xả mà chưa xong: ván để nguyên, dòng log cuối báo Error, host kế tiếp làm nốt |
| DB chậm hoặc sập | Lô cược chờ hoặc thử lại **cùng khoá**. Đóng cược hay quyết toán không chạy được ⇒ ván đứng nguyên trạng thái, không phiên mới nào mở. DB trở lại ⇒ đi tiếp từ đúng chỗ. Client thấy đồng hồ đứng `00` |
| Mất bus | Ván và chat không đi qua bus: không đổi gì |
| Hai bản cùng tưởng mình lái | Rào `epoch` + bước có điều kiện + chỉ mục "một ván sống" ⇒ một bản thua ở mọi bước; tiền đúng |
| Kết quả không rõ khi `COMMIT` | Quyết toán / huỷ-hoàn: gửi lại cùng khoá. Lô cược: trước mỗi lần gửi lại hỏi **trạng thái** ván — còn `open` thì gửi lại cùng khoá, không còn `open` thì **đọc** số phận của lô (4.5; tiêu chí là trạng thái, không phải "đã quá giờ cược"). Đóng cược: đọc lại dòng ván (4.6) |
| Phanh ký quỹ đóng | Ván đứng ở `closed`, game dừng, đối soát báo Error; người vận hành xem trước khi làm gì tiếp |

---

## 7. Kiểm chứng và đột biến

Mọi bài chạy ở CI (PostgreSQL thật) hoặc **staging trước**, rồi phần e2e chạy lại trên production sau khi triển khai.

| # | Kiểm bằng hiện vật | Đột biến (phải ĐỎ) |
|---|---|---|
| V1 | **Client thật** (Playwright, cả hai bộ mã): mở Tài Xỉu, cược nhiều ván cả hai cửa, có ván bị cân cửa. Đối soát **tới từng đồng**: `Σ cược − Σ(hoàn + trả) = Σ phế = biến động house_rake`; ký quỹ mọi ván đã quyết toán = 0; số dư sảnh đúng sổ cái sau mỗi ván | quyết toán bỏ một người thắng ⇒ phanh ký quỹ đóng, đối soát đỏ |
| V2 | **Khung vàng** ở cả hai bộ mã cho mọi khung của 4.9, `1000`, `cmd 1` | đổi `gBB` → `gbb`; bỏ `cH` khỏi `1005`; dùng chính sách đặt tên camelCase |
| V3 | **Luật thuần** — kiểm thuộc tính trên ≥ 200.000 tập cược: bảo toàn, cân cửa đúng, từ sau ra trước, phế làm tròn xuống | hoàn từ cũ ra mới; làm tròn phế lên; `>= 10` thay `> 10` |
| V4 | **RNG:** 10^6 lần gieo, kiểm khi-bình-phương từng mặt; không có tham số chọn kết quả (bài kiến trúc) | `byte % 6` ⇒ lệch 43/256 vs 42/256 ⇒ đỏ (≈10σ ở 10^6 mẫu) |
| V5 | `kill -9` người lái ở **mỗi** pha (đang nhận cược · giữa đóng cược và quyết toán · ngay trong giao dịch quyết toán bằng tiêm lỗi): sau khởi động, mỗi ván kết thúc **đúng một lần** theo bảng 4.8, bất biến đúng, client thấy đúng số dư sau khi nối lại | bỏ bước hoàn khi khôi phục ⇒ đỏ; tách quyết toán làm hai giao dịch (đổi trạng thái riêng, chuyển tiền riêng) + giết ở giữa ⇒ đỏ |
| V6 | **Đổi màu** giữa giờ cược và giữa lúc chờ quyết toán: ván chạy tiếp, **0 ván bị huỷ**, không ván nào đứng ở `open`/`closed` quá lịch | không mời nhận (màu mới không nhận được quyền) ⇒ màu cũ tự kết thúc ván ⇒ có ván bị huỷ ⇒ đỏ (`load-self-test.sh v6-void`). *Bản đầu ghi "mời nhận trong 5 s cuối": từ 2026-10-10 DB không trao quyền được mời khi ván đã quá giờ đóng và màu cũ tự đóng ván tới giờ, nên đột biến đó không còn huỷ ván nào* |
| V7 | **Dừng hẳn** khi đang nhận cược: ván bị huỷ-hoàn trước khi tiến trình thoát; không còn ván sống | bỏ bước "không ai nhận" ⇒ còn ván `open` ⇒ đỏ |
| V8 | **1.000 ván** bắn song song đóng cược và đóng băng để huỷ (rồi quyết toán / hoàn): mỗi ván đúng **một** đường; không ai vừa được trả vừa được hoàn | bỏ `AND status = 1` ⇒ đỏ |
| V9 | **Cược đua với đóng cược:** nhiều lô bắn đúng lúc đóng cược: mọi cược hoặc nằm trong tập đóng băng (và được quyết toán), hoặc bị từ chối mà không tiền nào đi; ký quỹ = `Σ` cược được nhận | lô bỏ `FOR SHARE` (hoặc đọc trạng thái trước khi khoá) ⇒ có cược lọt sau đóng băng ⇒ phanh ký quỹ / bài đỏ |
| V10 | **Hai người lái:** hai tiến trình cùng tranh quyền, một bản bị treo rồi tỉnh dậy: luôn đúng một ván sống, bản cũ không đi được bước nào | bỏ rào `epoch`; bỏ chỉ mục "một ván sống" |
| V11 | **Lô cược:** lô trộn cược thiếu tiền, cửa sai, phiên đã hết (lớp thứ ba), nhiều cược cùng người; tiêm "không rõ" lúc `COMMIT` ⇒ gửi lại cùng khoá ⇒ đúng một lần | lô "không rõ" gửi lại bằng khoá mới ⇒ trừ tiền hai lần ⇒ đỏ; bỏ lớp kiểm thứ ba ⇒ cược của phiên đã thu hồi lọt |
| V12 | **Không lộ sớm:** thời điểm `COMMIT` quyết toán ≥ `settle_at`; e2e: số dư sảnh không đổi giữa `1004` và lúc lộ kết quả (không nặn) | quyết toán ngay lúc đóng cược ⇒ đỏ |
| V13 | **Ảnh chụp trước khung kể:** đăng ký giữa lúc đang phát ⇒ khung đầu tiên luôn là `1005`, không hở, không trùng | vào sổ sau khi gửi ảnh chụp ⇒ đỏ |
| V14 | **`1007`/`1009` luôn có trả lời** (chưa đăng nhập, vượt ngân sách, DB lỗi): màn che luôn gỡ (e2e) | bỏ trả lời khi vượt ngân sách ⇒ e2e kẹt màn che ⇒ đỏ |
| V15 | **Callback token huỷ không ném** ở `BetWriter`, người lái, người kể | callback ném ⇒ bài phát hiện tiến trình chết |
| V16 | **Tải:** 100 cược/giây giữ 30 phút cùng 20.000 socket đã đăng ký Tài Xỉu: p99 xác nhận cược < 50 ms, `310` của pha giữ được trả lời đủ và p99 ≤ 250 ms (thêm 2026-10-10 sau lượt 2; con số do người dẫn chốt — lý do ở `load-verdict.py`, `REFRESH_P99_MS`), số zone nhận ảnh chụp vì khung đóng cược / mở ván tới muộn (`taixiu.watch.behind{late}`) không quá 1 % số socket minigame mỗi ván (thêm 2026-10-10, soát vòng 2 NC-2; `LATE_ZONES_SHARE` — **mức hiện hành**; người dẫn sẽ siết khi hai lượt V16 cho cùng kết quả, lượt 3 đo được 0), 0 vi phạm bất biến, đối soát sạch, độ trễ `1002`/`1003` tới bộ sinh tải p99 ghi lại; rồi tăng tới **điểm gãy** và ghi nút thắt. "20.000 socket" = mức D2 của P4: 10.000 người × (sảnh + minigame), mọi socket minigame theo dõi Tài Xỉu (20.000 socket minigame là 40.000 socket, quá điểm gãy 28.231 của P4). Bộ sinh tải (P5.5b): mỗi người thứ 10 cược một cửa cố định, lịch **mở** (mỗi cược gửi riêng, một socket chậm không hãm lịch), chỉ trong 45 s đầu của ván, mỗi socket nhiều nhất một cược mỗi giây (từ 2026-10-10: không bắt một socket làm điều client thật không làm); từ chối khác "hết giờ" hay cược chờ quá 5 s là vấn đề | bộ sinh tải: 21 đột biến (NHAT-KY P5.5b) |

Mỗi đột biến chạy một lần, được ghi lại (lệnh, kết quả ĐỎ) trong NHAT-KY. Đột biến hỏi tới docker/ssh chỉ chạy ở máy cục
bộ, không bao giờ trên VPS.

---

## 8. Lộ trình con

Mỗi bước kết thúc bằng: test xanh, đột biến đã chạy và được ghi lại, một commit, một mục trong NHAT-KY.

| Bước | Việc | Xong khi |
|---|---|---|
| **P5.0** Hợp đồng và luật | `HOP-DONG-TAI-XIU.md` (từ bản trinh sát, đã kiểm lại các dòng); `Games.TaiXiu` (luật thuần, RNG); DTO khung trong `Platform.Protocol` + khung vàng | V2, V3, V4 |
| **P5.1** Lược đồ và sổ cái | V006; `PostWithinLockedAsync` (test sổ cái đầy đủ: chết giữa chừng, đua, đột biến); kho ván: mọi bước của 4.2, phanh ký quỹ, trigger | V8, phần sổ cái của V9 |
| **P5.2** Cược | `BetWriter` + lệnh `1000` + hành động `Answer` khi vượt ngân sách. Kéo lên từ P5.4 phần lõi "ván đang thấy" (`TaiXiuRoundView`: hỏi DB 250 ms trên làn nền của cửa DB) — lệnh cược cần biết ván đang nhận cược mà không đọc DB mỗi lần; kho ván sau `ITaiXiuRoundStore` để host thử không DB (`FakeHost`) không hỏi DB thật | V9, V11, V15 (phần cược) |
| **P5.3** Người lái | quyền lái, lịch ván, đóng cược, quyết toán, huỷ-hoàn, khôi phục, xả | V5, V6, V7, V10 (CI + staging) |
| **P5.4** Người kể và các lệnh còn lại | `1005`/`1002`/`1003`/`1004`/`1008`, `1007`, `1009`, `1011`, REST xếp hạng, đối soát, số đo | V12, V13, V14 |
| **P5.5** Client thật và tải | e2e Tài Xỉu (cả hai bộ mã) vào bộ kiểm trước triển khai; tải và thử sự cố trên staging | V1, V16; V5/V6 trên staging |
| **P5.6** Soát và giao | soát đối kháng nhiều vòng tới khi hội tụ (đường tiền · người lái/khôi phục · người kể/giao thức · client); e2e staging → triển khai → e2e production → hợp đồng + NHAT-KY | vòng soát cuối không còn lỗi từ mức trung bình trở lên |

**Nơi đặt mã:**
- `backend/src/Games.TaiXiu/`: luật thuần; chỉ tham chiếu `Platform.Core`, có bài kiến trúc chặn. Đặt **phẳng** dưới
  `src/` như mọi project khác, không trong thư mục con `Games/` của bản phác thảo KE-HOACH §4: `tools/service_tags.py` và
  bước restore của `Dockerfile` đều coi mỗi project nằm ở `backend/src/<Tên>/` (P5.0).
- DTO dây: `Platform.Protocol`.
- SQL kho ván và lô cược: `Platform.Infrastructure/Games/TaiXiu/` — nơi mọi SQL của hệ đang sống (GameHost không có dòng SQL
  nào). Kho ván gọi luật thuần **ngay trong** giao dịch (đóng cược tính `RoundRules.Resolve`, lô cược gọi `BetAdmission`), nên
  `Platform.Infrastructure` được tham chiếu `Games.TaiXiu`: miền (Core + luật game) ở tâm, hạ tầng bọc ngoài. Luật kiến trúc
  đổi thành `Infrastructure_depends_only_on_the_domain` (P5.1). Cách kia — truyền luật qua delegate — vòng vèo hơn và che mất
  đúng-sai khi đọc mã.
- `BetWriter`, `RoundDriver`, `TaiXiuNarrator`, `TaiXiuWatcher`, các handler: `Platform.GameHost/Games/TaiXiu/`.
- Test:
  - thuần: `tests/Games.TaiXiu.Tests`;
  - PostgreSQL thật: cạnh test sổ cái;
  - socket: `Platform.GameHost.Tests`.

Bộ máy ván (quyền lái, máy trạng thái, gom lô) viết cho Tài Xỉu và **chưa** rút thành khung chung: khung được rút khi có
game thứ hai cùng hình dạng (P6 là TLMN — hình dạng khác hẳn). Không trừu tượng cho thứ mới dùng một lần (CLAUDE.md §2).

---

## 9. Rủi ro

| # | Rủi ro | Cách chặn |
|---|---|---|
| P5-R1 | Cách hiểu quy tắc 19 ở 10.1 bị bác | đường thay: quyết toán ngay lúc đóng cược và chấp nhận lộ kết quả qua số dư (không đề xuất) |
| P5-R2 | Lối vào sổ cái mới (`PostWithinLockedAsync`) và lô cược là đường tiền mới, nhiều trạng thái | test sổ cái đầy đủ như P1 (chết ở mọi điểm tiêm, đua, đột biến); một mảng riêng của vòng soát đối kháng |
| P5-R3 | Bão `310` / `1005` làm nghẽn cửa DB ở 10.000 người | đo ở P5.5 trước khi tối ưu; đường tối ưu đã nghĩ sẵn (4.12) |
| P5-R4 | Người kể hỏi DB 250 ms ⇒ đồng hồ của người chơi lệch ≤ 0,25 s | client vốn đếm nhanh 2% và giữ `00` thêm một nhịp (F4); P5.5 đo `taixiu.narrator.lag`, số đo đòi thì thêm gợi ý bus |
| P5-R5 | Lỗi ở quyền lái làm hai bản cùng chạy | đúng-sai không phụ thuộc quyền lái (4.2); V10 |
| P5-R6 | Khung `1007` lớn khi một ván có rất nhiều cược | trần an toàn 20.000 dòng (P7c Q5; trước đó 2.000 — E9) |
| P5-R7 | Người bật "nặn" mà chưa kéo bát thấy số dư sảnh đổi trước khi tự lộ | chấp nhận: quyết toán đã chờ đúng 6 s hoạt ảnh chuẩn; nặn là lựa chọn của người chơi |
| P5-R8 | DB lỗi đúng lúc quyết toán ⇒ game đứng | đúng thiết kế (không mở ván mới khi ván trước chưa xong tiền); đối soát báo "game đứng"; tự đi tiếp khi DB về |
| P5-R9 | Đồng hồ: mọi quyết định giờ giấc dựa trên đồng hồ DB; `gamehost` chỉ dùng đồng hồ của mình để hẹn giờ | nếu sau này `gamehost` và DB ở hai máy, quyết định vẫn đúng (DB tự kiểm `clock_timestamp()`); chỉ độ chính xác hẹn giờ phụ thuộc NTP. Người kể: "thấy muộn" đo bằng đồng hồ DB + thời gian đơn điệu của host (NC-4). Còn dựa đồng hồ tường của host, chỉ là hiển thị và hẹn giờ: `rmT` trong ảnh chụp (đã chặn không quá độ dài pha), hạn 10 phút của báo huỷ-hoàn, giây của mức chat, nhịp `1008` |

---

## 10. Những chỗ khác với kế hoạch và quy tắc

### 10.1 🔴 Quy tắc 19 — cần chủ dự án duyệt

Quy tắc: "Chỉ báo 'thành công' ra ngoài SAU KHI tiền đã COMMIT."

Ở Tài Xỉu, `1004` (đóng cược) mang số tiền thắng, còn tiền về ví ~9 s sau (4.7). Cách hiểu đề xuất: **thứ được báo là
KẾT QUẢ ván, và kết quả đó đã `COMMIT` trước khi báo.**
- Lúc `1004` đi, DB đã ghi xúc xắc và con số của từng người, và **cấm** mọi đường khác ngoài "trả đúng con số đó":
  - trạng thái `closed` chỉ đi được tới `settled` (trigger);
  - khôi phục nào cũng quyết toán tiếp (4.8);
  - quyết toán thi hành con số đã lưu, không tính lại.
- Cái bị hoãn là **việc chuyển tiền**, không phải quyết định. Mục đích của quy tắc 19 — không ai hành động dựa trên một
  "thành công" có thể bị đảo — vẫn giữ nguyên.
- Đường còn lại là phanh ký quỹ đóng (4.7): một lỗi lập trình làm số lệch thì ván đứng và có báo động, chứ không trả sai.
  Người chơi đã thấy "+N" mà tiền chưa về cho tới khi người vận hành xử lý.

Phương án ngược lại — quyết toán trước `1004` — làm lộ kết quả qua số dư ở mọi ván (F7).

### 10.2 Khác với `KE-HOACH-NEN-TANG.md` (sửa KE-HOACH sau khi duyệt)

- **§3.4 "mỗi ván là một actor":** trạng thái ván nằm ở DB. Actor vẫn có — người lái, bộ gom cược, người kể, mỗi cái một
  vòng — nhưng không cái nào giữ sự thật duy nhất trong RAM.
- **§3.5 "cược = một giao dịch":** thành lô cược = một giao dịch (4.5). Khoá chống trùng là khoá lô + `request_id`.
- **§3.5 "quyết toán một giao dịch":** giữ nguyên, nhưng chạy lúc lộ kết quả. Thêm một bước đóng cược **không có tiền**
  trước đó để đóng băng tập cược và chốt kết quả.
- **§3.5 / Q9 "khởi động ⇒ huỷ-hoàn mọi ván `open`":** thành bảng khôi phục 4.8 (E7). `SIGTERM` trao quyền cho màu mới
  thay vì kết thúc ván. Chỉ khi không ai nhận mới kết thúc hoặc huỷ-hoàn như cũ.
- **Bảng verify P5:** dòng "`kill -9` ⇒ huỷ-hoàn đúng một lần" thành V5 (kết thúc đúng một lần theo bảng 4.8). Dòng
  "restart ⇒ không còn ván `open`" thành V6 + V7.
- **Lược đồ phác thảo §5** (`game.round` 3 trạng thái, `outcome jsonb`, `settlement_tx_id`):
  - thành 5 trạng thái và cột có kiểu;
  - liên kết tới sổ cái bằng tham chiếu `(GameRound, round.id)` trên giao dịch, vì công việc trong giao dịch chưa biết id
    giao dịch sổ cái.

### 10.3 Khác với `THIET-KE-P4.md`

- **§4.2** "`Ordered` không có ngân sách": thành "`Ordered` có ngân sách phải trả lời khi vượt" (4.10).
- **§4.7.1** người tham gia xả: P5 có người tham gia đầu tiên (người lái). Bộ gom cược và người kể chạy tới khi socket cuối
  đóng (4.8).

---

## 11. Quyết định

### Chủ dự án chốt

> **Đã chốt 2026-10-09:**
> - E1 = **Tài Xỉu gid 100**.
> - E2 = **C** — phế 2% tiền thắng (`rake_bp = 200`), **giữ nguyên ảnh luật** của client; không vá client.
> - E3 = **A** — cược 50 s, trả 15 s.
> - E4, E5, E6 = **A** / theo đề xuất.
> - E7 = **A**.
> - E8, E9: theo đề xuất.
> - Cách hiểu quy tắc 19 (§10.1): duyệt.
>
> Hệ quả của E2 = C: người chơi thắng cược 100.000 (khớp đủ) thấy "+198.000" và nhận 198.000 (phế 2% của **phần thắng**
> 100.000 = 2.000 — chủ dự án xác nhận lại 2026-10-09; bản đầu của dòng này ghi nhầm "+196.000"), trong khi ảnh luật ghi
> "Tiền thắng = Tiền cược x 2".

**E1 — Game #1** (Q6): **Tài Xỉu cổ điển, gid 100**, minigame trên socket minigame. *(Đề xuất: đồng ý — thử đủ vòng đời
ván, ký quỹ, phát sóng, khôi phục mà không cần bot.)*

**E2 — Phế** (Q7) — người chơi thấy, và quyết định nền hoa hồng đại lý:
- **A.** Không phế. Đúng ảnh luật "Tiền thắng = Tiền cược x 2".
  - Nhà cái không thu gì từ Tài Xỉu: cân cửa làm nhà cái không chịu rủi ro, nhưng cũng không có thu.
  - Không có "thuế thắng cược" để tính hoa hồng (KE-HOACH §10.2).
- **B (đề xuất).** **2% tiền thắng** (`rake_bp = 200`, tính trên phần khớp của cửa thắng, làm tròn xuống), như hệ cũ:
  - ghi theo từng người trong giao dịch quyết toán (nền hoa hồng);
  - **sửa ảnh luật** cho đúng (vá 5.1). Người chơi thấy "+198.000" cho cược thắng 100.000 (khớp đủ).
  - Lợi thế nhà cái ≈ 1% tiền khớp.
- **C.** 2% nhưng giữ ảnh cũ — không đề xuất: luật in khác tiền thật. **← chủ dự án chọn (2026-10-09).**

**E3 — Thời lượng** (Q7):
- **A (đề xuất).** Cược **50 s**, trả **15 s** (6 s lắc + 9 s xem kết quả) ⇒ ~65 s/phiên. Gần nhịp hệ cũ người chơi quen
  (69–70 s).
- **B.** Nhanh hơn: cược 30 s, trả 15 s (~45 s).
- **C.** Số khác (trả ≥ 7 s vì client lắc 6 s).

**E4 — Mức cược** (Q7):
- **A (đề xuất).** Tối thiểu **1.000** (phỉnh nhỏ nhất). Không trần nào ngoài số dư, để ALL-IN dùng được. Cân cửa nên nhà
  cái không chịu rủi ro, và giai đoạn lab là xu ảo.
- **B.** Thêm trần mỗi người mỗi phiên (cho số).

**E5 — Cân cửa và một cửa** (Q7):
- **A (đề xuất).** Hoàn phần chênh của cửa lớn **từ lượt đặt sau cùng** ngược lên, lượt cuối có thể được hoàn một phần —
  đúng ảnh luật và hệ cũ. **Mỗi người một cửa mỗi phiên**; cược nhiều lần cùng cửa thì cộng dồn.
- **B.** Hoàn theo tỉ lệ cho mọi người cửa lớn — khác ảnh luật.

**E6 — Hũ:** **không làm** ở P5 *(đề xuất — client Tài Xỉu cổ điển không có chỗ hiện hũ)*.

**E7 — Server chết giữa ván** (Q9):
- **A (đề xuất).**
  - Sống lại trước giờ đóng cược ⇒ ván **chạy tiếp**.
  - Lỡ giờ đóng cược ⇒ **huỷ ván, hoàn đủ vốn**, báo người có cược (E8-i).
  - Ván đã có kết quả ⇒ **luôn trả thưởng**.
  - Đổi màu khi triển khai **không bao giờ huỷ ván**.
- **B.** Mọi lần chết ⇒ huỷ-hoàn ván đang nhận cược (kể cả khi sống lại sau 2 s). Ván đã có kết quả vẫn luôn trả.

**E8 — Câu chữ người chơi thấy** (toast `cmd 1`; đề xuất, sửa thoải mái):

| Mã | Khi nào | Câu chữ |
|---|---|---|
| a | hết giờ cược, hoặc `sid` không phải phiên đang nhận cược | "Đã hết thời gian đặt cược." |
| b | thiếu tiền | "Số dư không đủ." |
| c | đã đặt cửa kia trong phiên này | "Mỗi phiên chỉ được đặt một cửa." |
| d | dưới mức tối thiểu | "Mức cược tối thiểu là 1.000." |
| e | phiên đăng nhập đã hết (lớp kiểm thứ ba) | "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." (= D3-e của P4) |
| f | bấm cược quá nhanh | "Thao tác quá nhanh, vui lòng thử lại." |
| g | chat quá nhanh / quá 50 ký tự | "Bạn gửi tin quá nhanh." / "Tin nhắn tối đa 50 ký tự." |
| h | hệ thống bận (hàng cược đầy) hoặc zone minigame chưa đăng nhập | "Hệ thống đang bận, vui lòng thử lại." |
| i | ván bị huỷ-hoàn | "Phiên #{sid} đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." |

**E9 — Chi tiết hiển thị** (đề xuất mặc định cho từng dòng):

| Mục | Đề xuất | Khác |
|---|---|---|
| Cột "Tiền Thắng" ở lịch sử cược (`po`) | tiền nhận về từ phần thắng (`payout`; 0 khi thua) — cùng con số "+N" lúc lộ kết quả | lãi ròng (âm khi thua) |
| Xếp hạng | 10 người **lãi ròng cao nhất trong ngày** (00:00 giờ Việt Nam) | tổng tiền thắng; theo tuần |
| Chat | mọi người đã đăng nhập; ≤ 50 ký tự; 1 tin / 3 s; chưa lọc từ (kiểm duyệt ở P8); không gắn tiền tố `[TOP n]`; tên mình chưa tô vàng (cần `cmd 100` trên socket minigame) | chỉ người đã cược mới được chat |
| Thống kê phiên (`1007`) | mọi lượt của phiên (trần an toàn 20.000, P7c Q5); phiên bị huỷ hiện "Phiên chưa kết thúc" | — |
| Lịch sử cược | gộp theo phiên, mới nhất trước, chỉ phiên đã có kết quả; phiên bị huỷ không hiện | — |
| Số phiên đầu tiên | `#1` | bắt đầu từ một số lớn |

### Agent đã chọn (kỹ thuật — theo chỉ thị 2026-10-05)

| # | Lựa chọn | Lý do chính |
|---|---|---|
| T1 | DB là sự thật của ván; người lái có quyền thuê; người kể ở mỗi host (phương án B, mục 3) | sống qua chết và đổi màu mà không huỷ ván; mất bus chỉ chậm; đúng với N bản |
| T2 | Gom lô cược mỗi host, một giao dịch sổ cái mỗi lô | ký quỹ của ván là dòng nóng (~200/s, P1); nhu cầu ước ~300 cược/s ở D2 |
| T3 | Lối vào sổ cái `PostWithinLockedAsync` (khoá + ghi bảng riêng trong một giao dịch) | `PostOnceAsync` đã hỗ trợ; quyết theo số dư có khoá (quy tắc 11) cùng lúc ghi `game.bet` |
| T4 | Đóng cược không có tiền (đóng băng + xúc xắc + kết quả lưu); quyết toán một giao dịch ở `settle_at` | không lộ kết quả qua `310`; con số đã báo không thể đổi kể cả khi đổi mã |
| T5 | Lô cược `FOR SHARE` dòng ván; đóng cược `UPDATE` dòng ván; đồng hồ DB `clock_timestamp()` | cược đua với đóng cược được quyết bằng khoá dòng, không bằng giờ của tiến trình |
| T6 | "Một cửa mỗi người" là khoá chính của `round_player` | luật bằng cấu trúc, không bằng kiểm tra trong mã |
| T7 | `sid` = lớn nhất + 1 dưới `UNIQUE` + chỉ mục "một ván sống" | client cần số liên tiếp (F9); identity có thể có lỗ |
| T8 | Trigger chỉ-khẳng-định chuyển trạng thái ván | ván đã có xúc xắc không bao giờ bị huỷ, kể cả bằng SQL tay |
| T9 | `RandomNumberGenerator.GetInt32` | lấy mẫu bác bỏ, không lệch modulo (hệ cũ lệch 50,65%) |
| T10 | `1007`/`1009` là `Ordered` và luôn trả lời | màn che không có hạn chờ (F10) |
| T11 | Hành động khi vượt ngân sách `Answer` cho lệnh game | từ chối có trả lời không phải bỏ im lặng; đóng socket vì bấm nhanh là quá tay |
| T12 | Khung kể đi qua vòng VIỆC; lỡ khung ⇒ ảnh chụp `1005` thay thế | thứ tự ảnh chụp/khung kể đúng bằng cấu trúc; socket chậm không làm hỏng cảnh |
| T13 | Tên hiển thị nối lúc đọc (`1007`, `1011`, xếp hạng), không chép vào bảng cược | đổi tên ở P8 không để lại tên cũ. Riêng xếp hạng giữ tên trong bộ nhớ tới hết ngày nghiệp vụ (N-4): người đã có tên trong bảng mà không chơi thêm ván nào thì giữ tên cũ tới nửa đêm |
| T14 | Xếp hạng tính sẵn, giữ 60 s mỗi tiến trình `api` | người chơi không cần số theo từng giây. Không gộp lại cả ngày mỗi lần (N-4): mỗi tiến trình giữ lãi ròng theo người của ngày và chỉ cộng các ván quyết toán từ lần đọc trước |
| T15 | Bộ máy ván chưa rút thành khung chung | game thứ hai cùng hình dạng chưa có; P6 (TLMN) khác hình dạng |

**Thuật ngữ mới** (thêm vào bảng của `CLAUDE.md` cùng commit đầu của P5): phiên/ván Tài Xỉu → `Round` (số phiên → `Sid`) ·
cửa → `Side` · cân cửa → `Balancing` · hoàn cân cửa → `BalancingRefund` · ký quỹ → `Escrow` · quyền lái → `Lease` ·
người lái → `RoundDriver` · người kể → `TaiXiuNarrator` (người nhận → `TaiXiuWatcher`) · lô cược → `BetBatch` · xúc xắc → `Dice` · nặn → `Squeeze`
(chỉ ở client).
