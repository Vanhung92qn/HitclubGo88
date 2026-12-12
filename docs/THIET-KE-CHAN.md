# Thiết kế server — Chắn (họ game, gid 408, cc30 `"7992"`)
Ngày: 2026-11-07 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-07** (chủ dự án: "duyệt theo đề xuất" — mọi câu §13 theo cột đề xuất; kế hoạch §12); thiết kế server của Chắn. Hợp đồng dây: `HOP-DONG-CHAN.md` (viết tắt HĐ).

Làn: worktree `H:/game-chan`, nhánh `game/chan` (cắt từ `origin/main` `d460126`). Số đã cấp: migration **V320–V329**, dấu EF từ
**`20261107110000`**, `AccountKind` **70**, `LedgerReferenceKind` **28**. Chính sách can thiệp: `TINH-NANG-CHO-PHEP.md` (chỉ trỏ, không bàn lại).

## Mục lục
1. Phạm vi · 2. Kiến trúc (A/B) · 3. Tên và chỗ đặt mã · 4. Luật thuần `Games.Chan` · 5. Tiền · 6. Lược đồ DB ·
7. Cắm cổng cc30 · 8. Bàn, sảnh, chủ bàn, rời ván · 9. 🔴 Lá úp · 10. Bot · 11. Admin, can thiệp, đối soát, nén ·
12. Kế hoạch từng bước · 13. Câu hỏi cho chủ dự án · 14. Tệp dùng chung sẽ chạm · 15. Bước 11 — can thiệp + trang admin (đã duyệt)

---

## 1. Phạm vi
Client Chắn chạy **đúng hành vi gốc**: sảnh (nhóm bàn, tạo bàn riêng có mã 4 số, tìm bàn, vào bằng mã, chơi lại), bàn 2/4 người, chủ bàn
+ sẵn sàng, bốc cái, chia, ăn/bốc/dưới/đánh/chíu/trả cửa, báo ù/bỏ ù/chíu ù, ù đè, hoà, xướng cước, lỗi "bắt báo", đền làng, tiền theo
điểm × tiền bàn có trần, phế, lịch sử. Thứ tự (theo yêu cầu làn): **luật thuần → lõi tiền + bàn → bot → admin / can thiệp**.

Ngoài phạm vi đợt này (đề xuất riêng nếu cần): hũ (client không có), chat bot, bàn ảo/đám đông.

## 2. Kiến trúc — hai đường, đề xuất **A**

Chắn là game **người đấu người đầu tiên trên cc30**. Bàn bài người-đấu-người (khung P6) hiện chỉ chạy trên Simms; các game cc30 đều đấu nhà
cái. Hai đường:

| | **A — DB là nguồn sự thật** (khuôn Xì Hoàng Gia) | **B — khung P6 + bộ chuyển cc30** |
|---|---|---|
| Trạng thái ván | dòng DB (`game.chan_round`), mỗi lệnh = một giao dịch có điều kiện `seq` | RAM của `TableActor` trên host giữ slot |
| Định tuyến | socket cc30 rơi vào host nào cũng được: host nào cũng đọc/ghi DB | 🔴 `/socket.io/` đi tới **bất kỳ** màu `gamehost` (Caddyfile:141-160); bàn P6 chỉ ở host giữ slot `/ws/cardgame-s1/-s2` (`lb_policy first`). Lúc nghỉ dần (~11 phút, hai màu cùng chạy) socket có thể rơi vào host **không có bàn** ⇒ cần thêm đường chuyển lệnh giữa host — hạ tầng mới |
| Host chết giữa ván | ván **không mất**: lease sang host khác, chơi tiếp | ván bị huỷ-hoàn (P6 §4.3 "thoát thua miễn phí") |
| Nhịp sống ghế | tự đặt theo nhịp ping cc30 (10 s) | `AliveWithin` 12 s của P6 chỉnh cho Simms (ping 5 s) ⇒ ghế cc30 chập chờn "im" |
| Khung dây | viết thẳng khung cc30 của Chắn | khung P6 phải là `[int, …]` + MessagePack; lệnh 5/102/106/698/699 của khung bị giữ; khung riêng của P6 (202, 200, 203, 204…) phải dịch hoặc bỏ |
| Có sẵn "miễn phí" | mẫu Driver/Narrator/Watch/ghế của Xì Hoàng Gia (chép, không dùng chung mã) | ghế/chủ bàn/sẵn sàng, ván còn ngờ, bot director, can thiệp chia bài, admin "Game bài" |
| Phải tự viết | ghế, chủ bàn, sẵn sàng, bot runner, admin riêng | bộ chuyển cc30, đường chuyển giữa host, sảnh cc30, sửa `TablePolicy`, chạm 3 mặt nối **đóng băng** (qua lead) |

**Đề xuất A**: an toàn định tuyến không cần hạ tầng mới, sống qua host chết, không chạm mặt nối đóng băng của P6. Đổi lại phải tự viết ghế
/ chủ bàn / bot runner / admin. Não bot và luật thuần dùng được cho cả hai đường. (Câu hỏi **Q1**.)

Hình dạng A (theo Xì Hoàng Gia, THIET-KE-XI-HOANG-GIA §3):
- **Lệnh người chơi** (mọi host): `ChanSession` (một mỗi socket) ⇒ `ChanRoundStore.MoveAsync` = **một giao dịch**: khoá dòng ván, kiểm
  `command_id` đã áp chưa (đã áp ⇒ trả lại câu trả lời cũ, không áp lần hai), nạp trạng thái, `Round.Apply` (luật thuần), `UPDATE … SET
  state, seq = seq + 1 WHERE id = … AND seq = <cũ>`, chèn `chan_move`. Trả lời client **sau COMMIT**.
- **Người lái** (một lease cho mọi bàn Chắn, nhịp 200 ms): mở ván khi đủ điều kiện, áp **nước máy** khi hết giờ (cùng đường `Apply`),
  giữ tiền lúc chia, quyết toán, huỷ-hoàn.
- **Người kể** (mỗi host): đọc `seq` các bàn có người xem (+ đánh thức sau COMMIT), dựng **khung riêng cho từng socket** bằng hàm thuần
  `ChanView.For(trạng thái, người xem, việc vừa xảy ra)`; ô một-lần (HĐ §5.3) lấy từ `chan_move` kể từ `seq` socket đã thấy.

## 3. Tên và chỗ đặt mã
Một bản duy nhất ⇒ mã ở **tầng họ** (CLAUDE.md §2): `Games.Chan` (luật thuần), `Platform.Protocol/Chan` (`ChanWire`, `ChanFrames`),
`Platform.Infrastructure/Games/Chan` (`ChanRoundStore`, lịch sử), `Platform.GameHost/Games/Chan` (`ChanGame : ICc30Game`, `ChanSession`,
`ChanDriver`, `ChanNarrator`, `ChanWatch`, `ChanLobby`, `ChanRest`). Tầng họ không ghi cứng gid (nhận 408 làm tham số).
Thuật ngữ mới (tiếng Anh, CLAUDE.md §2 — thêm vào bảng thuật ngữ cùng commit đầu tiên dùng chúng): chất Vạn / Văn / Sách `Myriads` /
`Coins` / `Strings`, lá Chi Chi `ChiChi` (tên riêng của lá) · chắn `SamePair` · cạ `RankPair` · ba đầu `ThreeOfRank` · quân què `Loose` ·
nọc `Stock` · cửa trì (lá ghế đã đánh / dưới) `Discards` · bốc cái `DealerDraw` · người cầm cái `Dealer` · dưới `PassDraw` · chíu `Claim` ·
bỏ chíu `SkipClaim` · trả cửa `ReturnCard` · báo ù `DeclareWin` · bỏ ù `SkipWin` · chíu ù `ClaimWin` · ù đè `OverWin` · cước `Pattern` ·
xướng `Call` · điểm / dịch `Points` / `ExtraPoints` · bị báo `Flagged` · lỗi bắt báo `Fault` · treo tranh `HangingFault` · đền làng
`CoversTable` (có từ Phỏm) · sảnh `Hall` · nhóm bàn `TableGroup` · mã bàn `TableCode` · tiền vào bàn `EntryRange` · trần ván `RoundCap`.
Tên 24 cước (vd. Suông `Plain`, Thông `Streak`, Bạch Thủ `LoneWait`, Thập Thành `TenPairs`…) chốt lúc code bước 2.

## 4. Luật thuần `Games.Chan` (không I/O, không đồng hồ, RNG tiêm vào)

### 4.1 Lá và tay bài
`Card` = id 0–99; `Face` = id / 4 (0–24); `Rank` = Face % 8 + 2 (Face < 24); `Suit` Vạn/Văn/Sách; Chi Chi = Face 24; đỏ = Face ∈ {6, 7, 22,
23, 24} (HĐ §2). Chắn = cùng Face; cạ = cùng Rank, khác Suit, không Chi Chi.

**Tròn bài** (`HandShape`): 19 lá của ghế (trên tay + đã ăn; cặp đã ăn và nhóm chíu là cặp cố định) + 1 lá ⇒ chia được thành **10 cặp
chắn/cạ** với **≥ 6 chắn** (HĐ §12.2). Tìm bằng quy hoạch trên **đếm theo Face** (25 ô, mỗi ô 0–4 lá; cạ chỉ ghép trong cùng Rank) — trả
về **mọi cách xếp** (ít, vì chỉ 8 Rank × 3 chất). Kiểm chéo với tìm vét cạn trên hàng chục vạn tay ngẫu nhiên.

### 4.2 Chia và bốc cái (đề xuất — **Q6**)
Xáo 100 lá bằng RNG mật mã tiêm vào ⇒ 5 nhóm × 19 + 5 lá dư. Người bốc cái (ván đầu: chủ bàn; ván sau: người ù ván trước, hoà thì giữ
người cũ) chọn **nhóm nọc** (+5 lá dư ⇒ 24 lá) và **nhóm lật cái**; lá trên cùng nhóm lật cái lộ ra, hàng của nó (Chi Chi = 1) đếm vòng
từ người bốc: `(hàng − 1) mod 4` = 0 chính mình · 1 bên phải · 2 đối diện · 3 bên trái (đúng tiếng client, HĐ §7.2); bàn ít người thì đếm
`mod số người`. Người đó nhận nhóm lật cái + **1 lá đầu nọc** (20 lá, cầm cái, đánh trước); các nhóm còn lại chia theo vòng; nhóm thừa
(bàn 2–3 người) nhập nọc. Hết giờ bốc cái ⇒ máy chọn ngẫu nhiên.

### 4.3 Vòng chơi (máy trạng thái `Round`)
`Round.Apply(trạng thái, ghế, nước) → (trạng thái mới, sự kiện, từ chối?)`, `Round.Elapsed(trạng thái, mốc)` cho hết giờ. Đề xuất (**Q7**):
- Mỗi lượt bắt đầu với **lá đang nằm** (lá cửa trên vừa đánh, hoặc vừa bốc rồi dưới). Người tới lượt: **ăn** lá đó (nếu thành chắn/cạ với
  một lá trên tay, ⇒ phải **đánh**), hoặc **bốc** ⇒ ăn lá vừa bốc (⇒ đánh) hoặc **dưới** (lá vào cửa trì của mình, lượt sang người kế).
  Lượt đầu: người cầm cái đánh một lá.
- **Cửa sổ giành lá** mỗi khi một lá lộ ra (bốc hoặc đánh): ghế nào **ù** được với lá đó (chỉ lá bốc; chíu ù thì cả lá đánh) nhận `4,16`
  (hoặc `14,15`) với **12 s**; ghế nào có 3 lá cùng Face nhận `5,13` với **5 s**; người tới lượt **chờ** (`ic`) cho tới khi mọi ghế giành
  đã quyết hoặc hết giờ. Ưu tiên: **ù > chíu > ăn thường**. Chỉ một ghế có thể chíu một lá (4 con).
- **Chíu** ⇒ ghế chíu hạ 4 lá, phải **trả cửa** (đánh một lá thế, 10 s); lượt tiếp tục từ người **kế sau ghế chíu**.
- **Báo ù** ⇒ pha 7 (chờ ù đè, 12 s cho ghế khác ù cùng lá), pha 8, rồi chọn người ù theo HĐ §12.2 (lá bốc trước → cửa trì → chíu ù →
  ngược kim đồng hồ) ⇒ pha 9 xướng.
- **Hoà**: nọc còn 1 lá mà chưa ai ù; hoặc mọi ghế đều bị báo.
- **Hết giờ = nước máy** (không bao giờ ù / chíu hộ): tới lượt ⇒ bốc; vừa bốc ⇒ dưới; phải đánh / trả cửa ⇒ đánh lá "què" (lá không
  nằm trong cặp nào, không thì lá cuối); cửa sổ giành ⇒ bỏ (bỏ ù hết giờ **có** tính là "bỏ ù" — **Q8**).
- Ghế **bị báo**: mọi lệnh bị từ chối `0120`, lượt của nó máy đánh ngay (bốc → dưới), không được ù.

### 4.4 Cước, xướng, điểm
`Cuocs.Of(ván, ghế ù)` trả **tập cước có thật** của người ù = cước của cách xếp có lợi nhất (đề xuất, **Q3**), với số lần (Chíu, Bòn,
Thiên Khai, Lèo, Tôm). Định nghĩa từng cước: HĐ §12.4 (chủ dự án duyệt từng cước, **Q2–Q3**). Kiểm lời xướng (`cx.type`): mọi cước xướng
phải có thật (một cước sai ⇒ sai toàn bộ), đủ cước bắt buộc (Thiên Ù, Chíu Ù, Ù Bòn, Bạch Thủ, Bạch Thủ Chi) trừ hai ngoại lệ (HĐ §12.6),
Suông thì không kèm cước khác, số lần không quá số có thật. **Điểm** = điểm cước lớn nhất + tổng dịch các cước còn lại (mỗi lần lặp một
dịch). Luật Suông: hệ thống tự xướng Suông (bỏ pha xướng — **Q9**).

### 4.5 Lỗi "bắt báo" (`Faults`)
Trạng thái ván ghi cho từng ghế: lá được **mời ăn mà bỏ** (Face, và loại chắn/cạ có thể thành), cặp đã ăn (lá mình, lá ăn, chắn/cạ, từ lá
đánh hay lá bốc), lá đã đánh, đã bỏ chíu / bỏ ù. Mỗi lần ăn / đánh / chíu, `Faults.Check` so với HĐ §12.6 và gắn mã: nhóm 1 **treo tranh**
(0109, 0113), nhóm 2 **phạt 12 điểm nếu hạ ù + mất Thông ván sau** (0106, 0107, 0114), nhóm 3 **bị báo** (0101, 0102, 0103, 0104, 0105,
0108, 0110, 0111, 0112, 0115, 0116, 0117). Nước **vẫn được áp** (đúng luật gốc: phạm lỗi là bị phạt, không bị chặn); lá không thành
chắn/cạ thì **từ chối** `0121`. Mỗi ảnh "ăn sai / ăn đúng" của IMG-LC1…6 là một bài test. Định nghĩa hình thức từng mã: phụ lục §4.7
(chủ dự án duyệt, **Q4**).

### 4.6 Quyết toán thuần (`Settlement`) — đề xuất ở §5
Đầu vào: luật ù, đền làng, tiền bàn S, trần C, giữ H của từng ghế, kết cục ván (người ù, cước thật, cước xướng, lỗi, ai bị báo). Đầu ra:
`net` từng ghế, phế, ô `xt`/`wam`/`pwa`/`sr`/`pspb` (HĐ §9.2). Bất biến: Σ net + phế = 0; −net ≤ H; phế = ⌊lãi × 200 / 10.000⌋ mỗi ghế lãi.

### 4.7 Phụ lục — định nghĩa hình thức lỗi (đề xuất từ ảnh, **Q4**)
"Lá được mời" = lá đang nằm khi tới lượt mình, hoặc lá mình vừa bốc. "Bỏ" = lá được mời thành chắn (hoặc cạ) với lá trên tay mà mình bốc /
dưới thay vì ăn.
| Mã | Phạm khi |
|---|---|
| 0112 bỏ chắn ăn chắn | đã bỏ một lá Face F (thành chắn được), sau lại ăn chắn Face F |
| 0111 bỏ chắn ăn cạ | đã bỏ lá Face F (thành chắn được), sau dùng lá Face F trên tay ăn cạ |
| 0110 bỏ cạ ăn cạ | đã bỏ một lá Rank R (thành cạ được), sau lại ăn cạ Rank R |
| 0105 bỏ chắn đánh chắn | đã bỏ lá Face F (thành chắn được), sau đánh một lá Face F |
| 0101 ăn rồi đánh đúng quân đó | đã ăn lá Face F, sau đánh một lá Face F |
| 0102 ăn cạ đánh quân cùng hàng | đã ăn cạ Rank R, sau đánh một lá Rank R |
| 0103 / 0115 ăn cạ đánh cạ / đánh cạ ăn cạ | đã ăn cạ rồi đánh một lá đang nằm trong một cạ trên tay; hoặc ngược lại (đã đánh xé cạ rồi ăn cạ) |
| 0116 đánh rồi ăn cạ cùng hàng | đã đánh lá Rank R, sau ăn cạ Rank R |
| 0117 đánh rồi ăn đúng quân đó | đã đánh lá Face F, sau ăn lá Face F |
| 0104 đánh cả chắn | đánh lá thứ hai của một chắn đang có trên tay (đánh một lá của chắn thì được) |
| 0108 ăn cạ rồi ăn/chíu cùng hàng | đã ăn cạ Rank R, sau ăn chắn hoặc chíu Rank R |
| 0109 ăn treo tranh | có chắn Face F + một lá què cùng Rank khác Face; dùng lá què đó ăn lá Face F thành cạ |
| 0113 chíu được nhưng ăn thường | có 3 lá Face F, lá thứ 4 tới, ăn thường thay vì chíu |
| 0107 ăn chọn cạ | dùng một lá đang nằm trong một cạ / ba đầu trên tay để ăn thành cạ |
| 0114 có chắn cấu cạ | dùng một lá đang nằm trong một chắn trên tay để ăn cạ |
| 0106 ăn cạ chuyển chờ | đang "chờ ù" (thiếu đúng 1 lá), ăn cạ rồi đánh xé một cặp khác để chờ lá khác |
| bỏ ù rồi ù (0131) | đã bỏ ù trong ván, sau lại ù ⇒ phạt 12 điểm (luật 4-7, 4-11, tự do có đền làng) |

## 5. Tiền — giữ theo ván, ký quỹ ván riêng (đề xuất, **Q5**)

**Mô hình:** client Chắn **không có lệnh mua chip** ⇒ giữ theo ván (như Tiến Lên/Phỏm), nhưng ký quỹ là tài khoản **`AccountKind 70
ChanRoundEscrow`** của ván (chủ = id ván, như Xì Dách/Kỳ Lân), tham chiếu **`LedgerReferenceKind 28 ChanRound`**.

| Bước | Giao dịch (một giao dịch DB cùng việc đổi trạng thái ván) | Khoá chống trùng |
|---|---|---|
| Chia | ví mỗi ghế −Hᵢ, ký quỹ ván +ΣH (mọi ghế một lần; thiếu tiền ⇒ ghế đó không được chia, ván mở lại) | `chan:hold:{round}` |
| Quyết toán | ký quỹ −ΣH; ví ghế i +(Hᵢ + netᵢ); phế → `HouseRake` (một tài khoản, như Tài Xỉu) | `chan:settle:{round}` |
| Huỷ-hoàn | ký quỹ −ΣH; ví ghế i +Hᵢ | `chan:void:{round}` |

**Phế không đi `HouseRakePending`** (lệch câu trả lời Q10 "như bàn bài", vì lý do kỹ thuật, 2026-11-07): phép đối soát `CardRakeSql`
(`LedgerReconciler.CardTables.cs:450-495`) chỉ cho quyết toán **bàn bài** (tham chiếu 3/9) ghi vào các tài khoản phế chờ và cộng đúng phế của
`game.card_round` — Chắn ghi vào đó là đối soát đỏ. Tài Xỉu ghi thẳng `HouseRake` với tham chiếu riêng; Chắn làm như vậy (tham chiếu 28).

Phanh: ký quỹ phải bằng ΣH lúc quyết toán, không khớp ⇒ **dừng** quyết toán bàn đó (như Xì Dách). Host chết giữa ván không huỷ ván (lease
chuyển). Huỷ-hoàn chỉ khi: công tắc đóng giữa ván (tuỳ chọn), lỗi không gỡ được (người vận hành).

**Công thức đề xuất** (từ IMG-TT; số thật chủ dự án chốt):
- Tiền bàn S; mỗi luật có khoảng **tiền vào bàn** [Emin, Emax] × S (`hiln`) và **điểm tối đa** M (`R[2]` của sảnh — "Xướng tối đa M điểm").
- Lúc chia: **trần C = kẹp(ví nhỏ nhất trong bàn, Emin·S, Emax·S)** (= `ram`, "Bàn chơi thắng tối đa C/người"); ngồi được khi ví ≥ Emin·S.
- **Một phần** (người A trả người B) = min(điểm, M) × S, tối đa C. **Giữ** Hᵢ = min(víᵢ, (n − 1)·C).
- Ù bình thường: mỗi người không ù trả một phần cho người ù. **Không đền làng**: người bị báo cũng chỉ trả một phần. **Có đền làng**: người
  bị báo trả **(n − 1) phần**, người không bị báo **hoà** (ví dụ 2, 4).
- Xướng sai / thiếu cước bắt buộc: người ù trả mỗi người **không bị báo** min(điểm xướng, M) × S (tối đa C). Treo tranh: xướng đúng ⇒ không
  ăn; xướng sai ⇒ như xướng sai. 4-7 / 4-11 mà điểm < 4: người ù trả mỗi người 7 / 11 × S. Bỏ ù rồi ù, nhóm lỗi 2: người ù trả mỗi nhà 12 × S.
- Một người phải trả quá Hᵢ ⇒ chia tỉ lệ cho các khoản của người đó (làm tròn xuống, phần lẻ ở lại ví người trả — không đồng nào bốc hơi).
- **Phế 2 %** trên lãi ròng của mỗi ghế có lãi (làm tròn xuống).

Ví dụ 1–5 của ảnh tính tiền là bài test vàng của `Settlement`.

## 6. Lược đồ DB (V320 `chan.sql`, dấu `20261107110000`; schema `game`)

> Như đã dựng (bước 6, 2026-11-07): sảnh là `chan_hall` (mục sảnh = loại sảnh × đền làng, id = `groupId` của `cct`), `chan_hall_rule`
> (luật × cỡ bàn: điểm tối đa, điểm tối thiểu, khoảng tiền vào bàn), `chan_hall_stake`, `chan_group` (ô sảnh `grn` = mục sảnh × luật × cỡ × tiền
> bàn, 90 nhóm); ván lưu **bộ bài đã xáo + người bốc cái + Thông + `started_ms`** và nhật ký `chan_move` (nước của ghế kèm `command_id`, hoặc nhịp
> đồng hồ) — trạng thái ván là phát lại, không cột trạng thái nào khác. Danh sách dưới là dự thảo ban đầu.
- `chan_hall` — cấu hình sảnh/luật/mức cược (nguồn của `rln`, `bln`, `hiln`, `grn`; đọc lại mỗi lần dựng phòng).
- `chan_table` — bàn: `kind` (1 công khai theo nhóm, 2 riêng có mã), `group_id`, `code` (4 số, UNIQUE khi bàn còn mở), `rule` 1–4,
  `den_lang` 1/2, `stake`, `capacity` 2/4, `owner_id`, `seq`, `closed_at`.
- `chan_seat` — ghế: bàn, người, ghế 1–4, `ready`, `joined_at`, `left_at`, `last_seen`, ván ngồi xem liên tiếp; UNIQUE (bàn, ghế) khi còn ngồi;
  một người một ghế đang ngồi.
- `chan_round` — ván: bàn, `status` (Dealt / Calling / Settled / Voided), `state` (bytea — **toàn bộ** trạng thái kể cả lá úp, không bao giờ rời
  host), `seq`, `deadline`, `cap` C, `stake`, `rule`, `den_lang`, `rake_bp`.
- `chan_move` — nước: ván, `seq`, người (NULL = máy), `command_id` (UNIQUE theo (ván, người, command_id)), loại, thân, câu trả lời.
- `chan_round_seat` — ghế trong ván: `hold`, `net`, `rake`, `flagged`, `won`.
- `chan_memory` — trí nhớ bàn cho cước Thông + người bốc cái (ai ù ván trước, xướng đúng không, người mới vào).
- Lease `game.lease (408)`, công tắc `game.game_switch (408, false)` (**đóng sẵn**), `AccountKind 70` vào bảng loại tài khoản.
- V32x `chan_compaction.sql`: 5 hàm nén dựng **từ V281** (`20261106151000`) + nhánh 70/28. Admin/can thiệp: V32x sau.
- Hàm `SECURITY DEFINER` (nếu có) thuộc vai trò NOLOGIN có sẵn (`admin_board_reader`, `result_setter`, V140).

## 7. Cắm cổng cc30
- `ChanGame : ICc30Game` (`ServiceId "7992"`), đăng ký trong `AddChan` trước `AddCc30` (`Program.cs:36-52`); `ChanSession : ICc30Seat` một
  mỗi socket: sảnh (`cjg` đáp phòng + `mdu.av`, `cqjt`, `cjt`, `cct`, `gtc`/`tbci`, `cjtc`, `pag`, `glr`), bàn (HĐ §4), `glt` → `mst`, `clt`.
- `ChanNarrator` (mỗi host) + `ChanWatch` (mỗi socket ở bàn): khung đáp đúng tên + `ptu` ngay sau (HĐ §5.1), khung đổi pha mỗi pha, `cId`
  ở mọi câu trả lời, `psu` đủ `ps` khi người vào/ra, `ltb` sau mã đuổi. Kênh `presence-<tId>-tbcu` cho hộp xác nhận vào bàn theo mã; `lue`
  cho bàn đang chơi ở sảnh (gửi khi số người bàn đổi).
- REST: `history/getUserHistoryChan` (HĐ §11.6) qua `ICc30History`/đường riêng; `action/invite` (**Q12**).
- Lỗi DB tạm (`DatabaseWork.IsTransient`) ở driver/narrator ghi **Warning**.

## 8. Bàn, sảnh, chủ bàn, rời ván (đề xuất — **Q11**)
- **Nhóm bàn công khai** (một ô sảnh = luật × đền làng × tiền bàn × cỡ bàn): `cjt` / `cqjt` xếp vào bàn còn chỗ đông người nhất, không có
  thì mở bàn mới. **Bàn riêng** (`cct`): mã 4 số ngẫu nhiên, chỉ vào bằng `cjtc`, không hiện trong danh sách.
- **Chủ bàn** = người ngồi lâu nhất; rời thì chuyển. Ván bắt đầu khi **chủ bàn bấm** (`10`) với ≥ 2 người và mọi người khác đã sẵn sàng.
  Đuổi: không sẵn sàng 30 s (`0051`), chủ bàn không bắt đầu 30 s khi đủ điều kiện (`0052`), ngồi một mình 5 phút (`0053`/`0054`), ngồi xem 2
  ván liên tiếp (`0056`) — sau mã là `ltb`.
- **Vào giữa ván** ⇒ ngồi xem (chưa sẵn sàng), ván sau chơi. Người thứ 5 ⇒ `0020`.
- **Rời giữa ván** (`ac` không có 8 trong ván ⇒ client "đăng ký rời"): ghế ở lại tới hết ván. **Mất kết nối**: ghế ở lại, **máy đánh hộ**
  theo §4.3 (không ù, không chíu); hết ván thì giải phóng ghế đã vắng.

## 9. 🔴 Lá úp
`ChanView.For(state, viewer)` là chỗ **duy nhất** dựng khung từ trạng thái: `hc` chỉ của chính ghế; người khác chỉ số lá; nọc chỉ số lá
tới pha 9; `nc`/`psc` chỉ từ pha 9; người ngồi xem không có `hc`. Test: mọi khung của mọi socket trong hàng nghìn ván được quét — không
id lá nào của tay người khác / nọc xuất hiện trước khi được phép (chốt kiểm có **đột biến**: cho `hc` sang người khác, gửi `nc` ở pha 6 ⇒
phải đỏ). Bot nhận đúng khung này (quy tắc 17).

## 10. Bot (bước sau lõi — **Q13**)

> Như đã làm (bước 10, 2026-11-07): `SeatSight` + `ChanBrain` (thuần) và `ChanBots` trong vòng của người lái — bot vào bàn công khai có một người
> ngồi một mình ~4 s (không vào bàn riêng), sẵn sàng, bắt đầu khi là chủ bàn, rời khi bàn hết người; công tắc `Chan:Bots:Enabled`. Phần "giữ đủ
> bot ngồi chờ theo `BotAudience`" (sảnh đông khi không ai chơi) **chưa làm** — đề xuất riêng nếu chủ dự án muốn.
`ChanBotDirector` chạy trên host giữ lease: giữ đủ bot ngồi chờ ở các nhóm bàn công khai (không vào bàn riêng), mỗi bot là một người xem
nội bộ nhận **đúng khung của ghế nó** và gửi lệnh qua cùng `ChanRoundStore` (cùng chống trùng, cùng luật). Não **Mốc** viết tay: ăn khi
thành chắn và không phạm lỗi, chíu khi được, ù khi được, xướng đúng tập cước thật, đánh lá què; nhịp nghĩ như người. Tiền bot là ví bot
thật (như bot game bài). Không làm não cao hơn trong đợt này.

## 11. Admin, can thiệp, đối soát, nén
- **Đối soát** (thêm ở cuối enum): ký quỹ ván đã kết = 0; ký quỹ ván đang chơi = ΣH; mỗi giao dịch ván Chắn chỉ chạm ví người ngồi + ký quỹ
  của ván + nhà cái; Σ net + phế = 0.
- **Nén P7b**: ván đã kết cũ nén theo khuôn các game cc30 (hàm từ V281).
- **Lịch sử hồ sơ** (`HistoryRounds`/`HistoryWords`): một dòng mỗi ván, mã hai chữ mới (đề xuất `CN`, chưa trùng — kiểm lúc code).
- **Admin + can thiệp** (bước cuối): trang "Chắn" chỉ đọc (bàn, ván, lịch sử, phát lại từ `chan_move`) + cần gạt chia bài theo khuôn
  `THIET-KE-CAN-THIEP-GAME-BAI.md` (bias theo nhãn, set bài một ván: Thiên Ù / bài mạnh / bài yếu) — chi tiết: **§15** (trình duyệt).

## 12. Kế hoạch từng bước
Mỗi bước: test chạy tuần tự (`-parallel none`), chỉ lớp test của bước; đột biến chỉ ở mã tiền/lá úp mới (≤ 12 cả làn). Xong mỗi bước:
`NHAT-KY.md` + commit trên `game/chan`.

| # | Bước | Verify (hiện vật) |
|---|---|---|
| 0 | Hợp đồng + thiết kế (tệp này) | chủ dự án duyệt §13 |
| 1 | `Games.Chan`: lá, tròn bài (`HandShape`), ù hợp lệ | so với vét cạn trên 200.000 tay ngẫu nhiên; ví dụ ảnh HĐ §12.4. Đột biến: "≥ 6 chắn" → "≥ 5" ⇒ đỏ |
| 2 | Cước + xướng + điểm | mỗi cước một bài từ ảnh IMG-CU (24 cước) + tổ hợp; điểm ví dụ 1, 3, 5 của IMG-TT |
| 3 | Máy trạng thái ván: bốc cái, chia, lượt, cửa sổ giành, chíu, trả cửa, ù, ù đè, hoà, nước máy | 10.000+ ván ngẫu nhiên có hạt (2/3/4 người): 100 lá bảo toàn, ván luôn kết thúc, phát lại từ `chan_move` ra đúng trạng thái |
| 4 | Lỗi bắt báo | mỗi cặp "sai / đúng" của IMG-LC1…6 là một bài; lỗi không làm hỏng bất biến bước 3 |
| 5 | `Settlement` | ví dụ 1–5 IMG-TT; tính chất: Σ = 0, −net ≤ H, phế đúng ⌊⌋ |
| 6 | V320 + `ChanRoundStore` (ghế, ván, nước, giữ/quyết toán/huỷ) | **PostgreSQL thật** (`C:\pg-test` 55433): cùng `command_id` hai lần ⇒ một nước; hai lệnh đua ⇒ một thắng (`seq`); ký quỹ = ΣH; quyết toán/huỷ chạy lại cùng khoá ⇒ không đổi. Đột biến tiền: bỏ điều kiện `seq`, sai ΣH, bỏ phanh ký quỹ, phế làm tròn lên |
| 7 | cc30: phiên, sảnh, bàn, driver, narrator, watch, lịch sử | host test với socket cc30 giả: 4 người đi trọn ván (cả ù, hoà, chíu, ù đè bằng **lá tiêm vào**, không nhờ may rủi); quét lá úp mọi khung; `ptu` luôn theo sau khung đáp. Đột biến lá úp: `hc` sang ghế khác, `nc` sớm ⇒ đỏ |
| 8 | Đối soát + nén V32x + lịch sử hồ sơ | test đối soát đỏ khi phá; `LedgerCompactionTests`, `CompactionWorld` thêm 70/28 |
| 9 | Chạy client thật cục bộ (Chrome/CDP) + hướng dẫn thử cho chủ dự án | ảnh chụp các pha; `docs/huong-dan-thu/HUONG-DAN-THU-CHAN.md` |
| 10 | Bot Mốc | đấu 1.000 ván bot với bot không kẹt; bot chỉ nhận khung ghế mình (test) |
| 11 | Admin + can thiệp chia bài | trình thiết kế riêng trước khi làm |
| 12 | Bàn giao | gộp `origin/main` vào `game/chan`, build cả solution, chạy lại test làn, đẩy `origin game/chan`, báo lead |

## 13. Câu hỏi cho chủ dự án (mỗi câu có đề xuất — duyệt "đồng ý đề xuất" là đủ)

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Kiến trúc A (DB là nguồn sự thật, khuôn Xì Hoàng Gia) hay B (khung P6 + bộ chuyển cc30)? | **A** (§2) |
| Q2 | Bảng 24 cước, điểm/dịch như HĐ §9.1? Ngư Ông Bắt Cá và Nhà Lầu Xe Hơi HRCP ảnh chỉ ghi "30 điểm" — dịch bao nhiêu? | Theo ảnh; dịch của hai cước 30 điểm = **27** (theo mẫu điểm − 3) — chỉ có tác dụng khi đi kèm cước khác lớn hơn (không xảy ra) |
| Q3 | "Cước có thật" khi bài xếp được nhiều cách (vd. ba đầu, Thập Thành vs Bạch Thủ)? | Lấy **cách xếp cho điểm cao nhất**; lời xướng hợp lệ nếu là tập con có thật của một cách xếp nào đó |
| Q4 | Định nghĩa 17 lỗi bắt báo như §4.7 (suy từ ảnh)? Làm đủ cả 17 ngay ở lõi? | Đồng ý §4.7; **làm đủ** ở bước 4 (lỗi quyết định tiền) |
| Q5 | Tiền: công thức §5 (trần C theo ví nhỏ nhất, một phần = min(điểm, M) × S ≤ C, đền làng (n−1) phần, xướng sai, phạt 7/11/12, chia tỉ lệ khi vượt H, phế 2 % lãi ròng)? | Đồng ý §5 |
| Q6 | Bốc cái: ai bốc, cách đếm cái theo hàng lá lật (§4.2)? | Như §4.2 |
| Q7 | Cửa sổ giành lá (ù 12 s, chíu 5 s, người tới lượt chờ), thời gian ăn/đánh/trả cửa 10 s, xướng **20 s**, bốc cái 10 s? | Như §4.3; xướng 20 s |
| Q8 | Hết giờ: nước máy như §4.3; hết giờ cửa sổ ù có tính "bỏ ù" (bị phạt 12 nếu sau ù)? | **Có** tính bỏ ù (đúng chữ ảnh: "ù được nhưng không ù") |
| Q9 | Hết giờ xướng (luật Tự do / 4-7 / 4-11)? | Coi như **xướng thiếu**: không ăn tiền, không phạt (hoà tiền), không được Thông ván sau |
| Q10 | Phế đi đâu? | Như bàn bài: `HouseRakePending` (mảnh theo id ván) |
| Q11 | Sảnh: 3 sảnh, mức cược, cỡ bàn 2/4, khoảng tiền vào bàn, điểm tối đa M? | Nhà tranh 1K/2K/5K · Mái ngói 10K/20K/50K · Biệt phủ 100K/200K/500K; cả 4 luật mỗi sảnh; đền làng theo bảng ảnh (Suông: không · Tự do: có + không · 4-7: không · 4-11: có); tiền vào bàn Suông **x10**, ba luật kia **x10–x20**; M = **20** (Tự do không đền làng theo ví dụ 5), các luật khác 20; bàn 4 và bàn 2 |
| Q12 | Mời bạn (`action/invite`): chưa có hệ bạn bè/thông báo mời — làm gì? | Trả 200, không làm gì (nút mời không lỗi); đề xuất riêng sau nếu muốn |
| Q13 | Bot: ngồi chờ ở bàn công khai + não Mốc, không vào bàn riêng; số bot theo khuôn `BotAudience`? | Đồng ý; làm sau lõi |
| Q14 | Can thiệp: cần gạt chia bài như game bài (bias TEST > BOT > VIP > USER, set bài một ván) + auto thua? | Đồng ý khuôn game bài; thiết kế chi tiết trình sau lõi |
| Q15 | Thông qua nhiều ván cần "trí nhớ bàn": người mới vào bàn không được Thông (đúng ảnh), người đổi bàn mất Thông? | Đúng ảnh; trí nhớ gắn **bàn** |
| Q16 | Ù được trên lá **đánh ra** (không phải lá bốc) không? Ảnh chỉ nói lá bốc (và chíu ù ở mọi cửa) | **Không** (đúng chữ ảnh) |

## 14. Tệp dùng chung sẽ chạm (chỉ THÊM dòng)
CLAUDE.md (thuật ngữ) · `backend/Dockerfile` (+`python -B tools/test_service_tags.py`) · `Platform.slnx` · GameHost `Program.cs`/hosting ·
`Platform.Infrastructure.csproj` · test csproj · `LedgerPrimitives` (70, 28) · `LedgerCompactor` · `LedgerReconciler*` · `ReconciliationReport`
(cuối enum) · `GameSwitches` · `HistoryRounds`/`GameHistory` · `GameSwitchTests` (số công tắc) · `CardTableSchemaTests` (danh sách
account_kind) · `GameStatusCoverageTests` · `LiveMigrationTests` · `LedgerCompactionTests`/`CompactionWorld` · `RoundReconciliationTests` ·
`DependencyRulesTests`/`GameRulesPurityTests` · `docs/README.md` · `docs/NHAT-KY.md`. Cổng `Games/Cc30/` (Cc30Session/Sockets/Tokens): **không
định chạm**; nếu buộc phải chạm sẽ báo trước.

## 15. Bước 11 — can thiệp + trang admin (🟢 ĐÃ DUYỆT 2026-11-07: "duyệt theo đề xuất" — Q17–Q23 theo cột đề xuất)

Hợp lệ theo `TINH-NANG-CHO-PHEP.md` (Q14 đã duyệt khuôn game bài). Mọi cần gạt chỉ chạy khi **đăng ký đóng** (cổng lab ở C#, như mọi game:
host — đăng ký mở ⇒ mọi ván rút thường, lệnh nằm chờ; admin — từ chối đặt cần gạt, ghi audit `…refused`; huỷ lệnh / đặt về 0 luôn được).

### 15.1 Sự thật kỹ thuật quyết định cách làm
- **Không ai thấy một lá nào trước lúc lật cái.** Bộ bài xáo lúc bắt đầu (`chan_round.deck`), nhưng pha bốc cái chỉ cho thấy các chồng úp;
  lá đầu tiên lộ ra là lá lật cái, cùng lúc chia (`Round.Deal`, sau nước `flip`). Lúc đó đã biết người bốc chọn **nhóm nọc** và **nhóm lật**
  ⇒ chọn lại 100 lá **ngay tại nước lật** là vô hình với mọi người — kể cả lá lật (nó quyết ai cầm cái).
- **Chắn ù gần như chỉ bằng lá nọc** (Q16: không ù trên lá đánh; chỉ chíu ù). Kết cục ván do **thứ tự nọc** quyết nhiều hơn bài chia ⇒
  cần gạt "thắng / thua" thật sự phải nằm ở **lá bốc**, không chỉ ở lúc chia (khác Liêng / Mậu Binh, giống Tiến Lên ở chỗ bài chia chỉ nghiêng).
- Nọc úp, client chỉ biết **số lá**; lá bốc chỉ lộ khi bốc ⇒ bốc lá thứ i thay vì lá đầu là vô hình. Lá **cuối** nọc không bao giờ được
  bốc (nọc còn 1 lá ⇒ hoà) — cần gạt không được đụng nó.

### 15.2 Cách làm — không sửa sổ nước, không sửa `deck`
- **Lúc lật cái** (nước `flip` của người hoặc của máy, trong cùng giao dịch, ván đã khoá): đọc cần gạt, nếu có thì ghi **một dòng**
  `game.chan_steer` (khoá chính `round_id`): bộ bài **đã chia** (100 lá), chính sách nọc, cần gạt nào, người đích, lệnh nào. `chan_round.deck`
  giữ nguyên = bộ **đã rút** (để đối chiếu). Phát lại = `Round.Start` với bộ đã chia + chính sách — tương đương vì trước lật không gì lộ.
- **Chính sách nọc** (`StockPolicy`: ghế được **nuôi** / ghế bị **chặn**) là một phần của `RoundSetup`, **tất định** (không RNG): mỗi lần
  bốc, luật thuần chọn lá thứ i của nọc (bỏ lá cuối) — (1) lá đầu tiên mà một ghế được nuôi ù được và không ghế bị chặn nào ù được; không có
  thì (2) lá đầu tiên không ghế bị chặn nào ù được; không có thì lá đầu. "Ù được" = **đúng** phép kiểm luật đang dùng để mời ù (`HandShape.IsWin`,
  ghế không bị báo). Vì tất định, phát lại từ sổ nước ra đúng từng lá — đối soát "quyết toán lại từ bài" vẫn đúng, không thêm loại nước nào.
- Bộ bài đã chia chọn trong **64 cách chia ứng viên** (mỗi cách một lần xáo mật mã, giữ nguyên nhóm nọc / nhóm lật người bốc đã chọn) theo
  **sức bài** = số cặp ghép được nhiều nhất của tay vừa chia (ưu tiên chắn), như khuôn game bài; riêng Thiên Ù thì **dựng** (§15.3).

### 15.3 Các cần gạt (đề xuất — **Q17–Q19**)
| Cần gạt | Ở đâu | Làm gì |
|---|---|---|
| **Bias chia bài theo nhãn** (thanh % mỗi game, hạng TEST 3 · BOT 2 · VIP 0 · còn lại 0, sửa được) | lúc lật | rút mật mã 0–99 `< %` ⇒ chọn trong 64 cách chia cách xếp sức bài các ghế khớp thứ hạng nhãn nhất; không có hai hạng khác nhau thì thôi |
| **Lệnh một người, một ván** (mỗi người ≤ 1 lệnh chờ; áp ở ván kế có người đó, lệnh cũ nhất trước, một lệnh mỗi ván) | | |
| — **Thiên Ù** | lúc lật | người đó **cầm cái** (chọn lá lật có hàng đếm tới đúng ghế), 20 lá **dựng** thành tròn bài ≥ 6 chắn (kiểm lại bằng `HandShape`); bấm Ù là thắng (bot luôn bấm; người bấm "Bỏ Ù" thì ván chơi tiếp bình thường) |
| — **Ù sớm** | lúc lật + nọc | bài mạnh nhất trong 64 cách; nọc **nuôi** người đó, **chặn** mọi ghế khác ⇒ ngay khi người đó chờ ù, lần bốc kế tiếp (của bất kỳ ai) ra lá người đó ù; ghế khác không ù được bằng nọc |
| — **Không ù** | lúc lật + nọc | bài yếu nhất trong 64 cách; nọc **chặn** người đó (lá ù của người đó bị bốc muộn nhất có thể) |
| **Auto thua %** (trang "Auto thua" chung, thêm 408, mặc định 0 %) | lúc lật + nọc | chỉ ván có **cả bot và người**: rút mật mã `< %` ⇒ nọc nuôi mọi bot, chặn mọi người thật (không có nhà cái: người "thua" là thua bot; ván toàn người thì auto thua chỉ làm ván hoà nên không áp) |

Thứ tự ưu tiên trong một ván: lệnh một người > auto thua > bias. Kết quả lệnh ("đạt" / "không đạt") tính từ kết cục ván: Thiên Ù đạt khi người
đó thắng bằng Thiên Ù; Ù sớm đạt khi người đó ù; Không ù đạt khi người đó không ù.

**Không làm** (nói rõ để duyệt): đổi bài **giữa ván** ngoài chính sách nọc (vd. đổi tay đang cầm), bot "nhìn bài" (Siêu cao thủ), cần gạt
chíu, nhả ván cho người (`Give`) — đề xuất riêng nếu cần.

### 15.4 Lưu trữ (`V322_chan_levers.sql`, EF `20261107112000_ChanLevers`)
- `game.chan_settings` (một dòng 408): `bias_percent` 0–100 (0), `rank_test/bot/vip/user` 0–4 (3/2/0/0), `bots` (bật/tắt bot — thay cấu hình
  `Chan:Bots:Enabled`, **Q21**), `updated_by/at`. `backoffice_app` ghi thẳng (như V093 / AOF).
- `game.chan_hand_order`: lệnh một người (`player_id`, `kind` 1 Thiên Ù · 2 Ù sớm · 3 Không ù, `status` 0 chờ · 1 đã áp · 2 đã huỷ,
  `round_id` khi áp, `created_by/at`); một lệnh chờ mỗi người (chỉ mục duy nhất từng phần); trigger **chỉ khẳng định**: lệnh đi một lần từ "chờ",
  điều đã đặt không đổi. `backoffice_app` thêm / huỷ; host đánh dấu "đã áp" trong giao dịch lật (dòng lệnh `FOR UPDATE` — huỷ thì chờ ván).
- `game.chan_steer` (ở trên): `round_id` PK/FK, `lever` (1 bias · 2 Thiên Ù · 3 Ù sớm · 4 Không ù · 5 auto thua), `order_id`, `target_player`,
  `deck smallint[100]` (CHECK: hoán vị của 0..99), `fed`/`starved smallint[]` (vị trí ghế), `at`. Chèn một lần (không UPDATE/DELETE);
  P7b xoá cùng ván như `chan_move` (nhánh Chắn của hàm nén V321 — chưa lên prod — thêm `chan_steer`).
- Auto thua: dòng 408 trong `game.result_control` (V044/V045, đã có).
- Hàm đọc `game.chan_admin_table(since)` và `game.chan_admin_round(round_id)` — `SECURITY DEFINER` thuộc `admin_board_reader` (V140), trả
  **mọi lá** (chỉ admin). Không cần hàm `result_setter`: không lệnh nào phải đọc ván để đặt.

### 15.5 Trang admin "Chỉnh cầu → Chắn" (`Chan.tsx`, khuôn `PokerAof.tsx`)
- **Hôm nay** (ngày nghiệp vụ): số ván, ván ù / hoà, phế, người ± , bot ±, ván bị chỉnh (theo cần gạt).
- **Cần gạt**: bias % + 4 hạng; auto thua % (liên kết trang chung); bot bật/tắt; form lệnh một người (chọn người đang ngồi hoặc gõ id, chọn
  loại) + danh sách lệnh chờ (huỷ được) + 20 lệnh gần nhất với đạt / không đạt.
- **Bàn đang mở**: luật, tiền bàn, mã bàn riêng; ghế (tên, nhãn, ví / tiền giữ, sẵn sàng); ván đang chơi với **mọi lá**: tay từng ghế, bài đã
  hạ, cửa trì, **nọc theo thứ tự** (đánh dấu lá chính sách nọc sẽ bốc kế tiếp), lượt ai, pha, cần gạt của ván.
- **60 ván gần nhất**: số ván `#`, bàn, người ù + cước xướng + điểm (hoặc hoà), net từng ghế, phế, cần gạt; bấm một ván ⇒ **chi tiết**: bài chia
  từng ghế, nhật ký nước **bằng chữ** ("Ghế 2 bốc Tam Vạn — dưới", "Ghế 1 ăn …", máy đánh hộ…), kết quả. Không làm phát lại bằng hình (**Q22**).

### 15.6 Kế hoạch bước 11 (mỗi bước: test tuần tự, chỉ lớp của bước; đột biến còn 2 / 12)
| # | Việc | Verify (hiện vật) |
|---|---|---|
| 11.0 | Gộp `origin/main` vào `game/chan` (lấy khuôn AOF, tránh xung đột trang admin về sau) | build cả solution; test làn Chắn xanh |
| 11.1 | Luật thuần: `DealSteering` (bias, mạnh / yếu nhất, Thiên Ù dựng), `StockPolicy` + bốc theo chính sách | hàng nghìn ván có hạt: Thiên Ù luôn hợp lệ với **mọi** lựa chọn nọc / lật (2–4 người); bộ đã chia là hoán vị; mọi sự kiện **trước** lần bốc không đổi khi có chính sách; ghế bị chặn không được mời ù bằng nọc khi còn lá khác; ghế được nuôi được mời ù ở lần bốc đầu tiên sau khi chờ (nếu nọc có lá đó). **Đột biến (11)**: chính sách được bốc lá cuối nọc ⇒ đỏ |
| 11.2 | `V322` + móc vào `MoveAsync` / `TickAsync` (nước lật) + phát lại đọc `chan_steer` + đối soát | **PG thật**: lệnh áp đúng một lần và chỉ khi lab đóng; auto thua 100 % với một bot: qua N ván người không ù bằng nọc; "quyết toán lại từ bài" khớp ván bị chỉnh; bảng đọc được bằng `backoffice_app`, không bằng `platform_app`. **Đột biến (12)**: bỏ cổng lab ở host ⇒ đỏ |
| 11.3 | `ChanAdmin` + endpoint + `Chan.tsx` + mục 408 ở trang Auto thua | `AdminDefinerTests` (+2 hàm), `LiveMigrationTests`; gọi endpoint thật |
| 11.4 | Client thật + trang admin thật (`e2e/chan-local.mjs` với `E2E_ADMIN=1`): admin đặt **Thiên Ù** cho người A trên trang ⇒ A thấy nút Ù ngay lúc chia, bấm Ù, kết quả + sổ đúng; trang hiện ván với cần gạt "Thiên Ù — đạt" | ảnh chụp + DB |
| 11.5 | `NHAT-KY.md`, thuật ngữ `CLAUDE.md`, phần admin trong `HUONG-DAN-THU-CHAN.md`, commit, đẩy `origin game/chan` | |

### 15.8 Đã làm (2026-11-07) — chỗ khác / cụ thể hơn ở trên
- **Nọc**: lá bị chính sách bỏ qua **xuống đáy nọc** (không chỉ "bốc lá thứ i"): khung pha xướng mở cả phần nọc còn lại theo thứ tự (`nc`), bỏ qua
  thì lá chờ của người bị chặn nằm ngay đầu nọc. Bốc được **mọi** lá (một lá luôn còn lại, lá nào cũng được) — để giữ lại một lá ù ở cuối;
  khi không lá nào tránh được mọi ghế bị chặn: lá ít ghế bị chặn ù nhất, ưu tiên lá ghế được nuôi cũng ù. Đột biến (11) thay cho "bốc lá cuối".
- **Không sửa `deck`, không thêm loại nước**: một dòng `game.chan_steer` (bộ đã chia + chính sách) ghi cùng giao dịch với nước lật; phát lại đi
  từ nó (chọn bằng §15.2). Lệnh: trạng thái 1 chờ · 2 đã áp · 3 đã huỷ (như Poker AOF); `round_id` không có khoá ngoài (P7b xoá ván, lệnh ở lại).
- **Bảng admin**: hàm SQL trả setup + nước; `ChanAdmin` phát lại bằng luật thuần (không viết lại luật trong SQL). Thêm `V323` riêng (EF
  `20261107113000`).
- **Số đo thật** (§15.3 hứa "gần như chắc"): Ù sớm 73,5 % thắng (ghế bị chặn 11 %), Không ù còn 5 %, auto thua người 5,2 % — rò ở cuối nọc, chíu ù
  lá đánh, Thiên Ù tự nhiên.
- **Luật sửa** (lỗi từ bước 3, lộ ra nhờ chính sách): không ăn bằng lá cuối, không chíu thường bằng đúng 3 lá còn lại.
- **Sau soát đối kháng**: ván chưa quyết toán giữ ở pha 10, không gửi ô tiền (quy tắc 19); huỷ-hoàn đọc dòng ván (không phát lại) + lệnh worker
  `chan-void` cho ván kẹt; người kể bắt lỗi từng bàn; mã lệnh sai dạng bị từ chối; Thiên Ù dựng hỏng thì lệnh chờ ván sau.

### 15.9 Trang chỉnh cầu bản 2 (2026-11-11, nhánh `game/chan-admin`) — mẫu Sun Rồng / Kỳ Lân bản 2
Chủ dự án: trang bản 1 "lộn xộn, đơn sơ" ⇒ làm lại mang chất Chắn, hiện đại, có hiệu ứng, đủ thông tin, dễ dùng, dùng ảnh của client.
Cần gạt và đường tiền **không đổi** (chỉ thêm hàm đọc); không có ô auto thua trên trang (chỉ ở mục Auto thua — chủ chốt 2026-11-08).
- **V324 `20261111101000_ChanAdminBoardV2`** (chỉ đọc): `game.chan_admin_players` (người đang ngồi: nhãn, ví, ví + két, IP, lãi lỗ Chắn
  trọn đời, mọi game — từ V510 `20261125110000_ChanCoUpAdminLifetime`, `chanNet`/`chanRounds` đọc `report.player_lifetime` theo game nên
  P7b nén ván cũ không làm chúng co lại; `THIET-KE-VONG-DOI-DU-LIEU.md` §5.5); `game.chan_admin_table` cùng chữ ký — thêm `players`, `last` (ván vừa kết thúc ở bàn, trong 2 phút), `createdAt`,
  lệnh thêm `username`/`label`, lịch sử thêm nhãn, loại, tiền giữ, lúc bắt đầu, lời xướng, số nước; **bỏ `autoLosePercent`**;
  `game.chan_admin_day(gid, since)` (tổng, tiền: phế · người · bot · tiền giữ, mọi ván đã kết của ngày, người chơi). `ChanAdmin`: phát lại
  `round` và `last` (mọi lá), `DayAsync` thêm cước đã xướng của ngày, `RoundAsync` thêm **vị trí mọi lá sau từng nước** (`lines[].state`)
  và cách ù (`way`). Endpoint `GET …/chan-day`.
- **Trang (`Chan.tsx`, `chan.css`):** đầu trang nằm trên nền hệ thống (2026-11-12 bỏ cả nền nâu): quạt bốn lá đỏ của
  Chắn đung đưa có tia vàng bay lên, tên game chữ đỏ – vàng chạy sáng, trực tiếp, công tắc, bot, bias; chữ, lá, ô của cả trang to hơn;
  dải số hôm nay; **chiếu bạc**: chọn bàn bằng thẻ (luật, tiền,
  sảnh, ảnh đại diện, pha), ván trên **chiếu đỏ trống đồng** của client: mỗi ghế (ảnh, nhãn, ví, tiền giữ, vòng đồng hồ của lượt, Cái, nuôi /
  chặn nọc, lệnh đang áp, lỗi, treo tranh, bị báo) với **bài trên tay bằng lá thật xoè quạt**, bài đã hạ, cửa trì; giữa: đĩa sứ của nọc +
  số lá, **lá lần bốc kế sẽ lấy** (chỉ admin thấy), lá đang hỏi gợn sóng, "Xướng ù", ván ù đóng dấu chữ "Ù" / "Chíu Ù" của client với chùm
  hạt, hoà / huỷ. Nọc theo thứ tự dưới chiếu. Bảng người ngồi (IP, ví, két, lãi lỗ). **Lệnh một người**: ba thẻ loại (lá bài làm hình),
  chọn người đang ngồi bằng ảnh, lệnh chờ sọc chạy; **bias** thanh trượt + 4 hạng + công tắc bot. **Hôm nay**: đường phế / người thật cộng
  dồn, vòng kết cục, cột cước đã xướng, bảng người chơi sắp xếp được. **Lịch sử**: thẻ ván lọc được ⇒ ngăn chi tiết: kết quả, bài chia,
  **phát lại từng nước trên chiếu nhỏ** (nút, thanh kéo, tự chạy) + dòng thời gian bằng chữ có lá. Nhật ký lệnh đạt / không đạt.
  (Q22 cũ "không phát lại bằng hình" — bản 2 làm phát lại vì chủ muốn "đầy đủ thông tin"; dữ liệu đã có từ phát lại của `ChanAdmin`.)
- **Ảnh** (`public/chan/`, `SOURCES.md` có sha256 từng tệp, chép / cắt từ `Client/assets/**`): 25 mặt lá + lưng lá, chữ Ù / Chíu Ù / Xướng ù,
  đĩa nọc, chiếu, ảnh sảnh, 20 ảnh đại diện. CSS + SVG, không thư viện mới; giảm chuyển động tắt hết; 390 px không trượt ngang.

### 15.7 Câu hỏi (duyệt "theo đề xuất" là đủ)
| # | Câu hỏi | Đề xuất | Khác |
|---|---|---|---|
| Q17 | Cần gạt gồm những gì? | **Bias theo nhãn + lệnh một người (Thiên Ù / Ù sớm / Không ù) + auto thua %** (§15.3) | Chỉ cần gạt lúc chia như game bài khác (bias + set bài mạnh / yếu nhất) — yếu hơn nhiều vì Chắn ù bằng lá nọc |
| Q18 | Lệnh một người có mấy loại? | **3 loại** theo kết cục: Thiên Ù · Ù sớm · Không ù | Thêm "bài mạnh nhất" / "bài yếu nhất" chỉ ở lúc chia (5 loại) |
| Q19 | "Ù sớm" có chặn ghế khác ù bằng nọc trong ván đó không? | **Có** (người được lệnh gần như chắc ù trước) | Chỉ đưa lá lên, ghế khác vẫn ù được nếu tới trước |
| Q20 | Auto thua: chỉ ván có cả bot và người; dùng trang "Auto thua" chung; mặc định 0 %? | **Đồng ý** | Không làm auto thua (bias BOT trước người là đủ) |
| Q21 | Công tắc bot Chắn: đưa lên trang admin (DB), mặc định? | **Lên trang, mặc định BẬT** (như Q13 đã duyệt; công tắc game 408 vẫn đóng tới khi chủ mở) | Mặc định TẮT, chủ bật khi muốn |
| Q22 | Chi tiết ván: nhật ký nước bằng chữ (không phát lại bằng hình)? | **Đồng ý** | Phát lại từng bước bằng hình bàn (thêm việc lớn) |
| Q23 | Bias mặc định 0 %, hạng TEST 3 · BOT 2 · VIP 0 · còn lại 0 (như game bài)? | **Đồng ý** | |
