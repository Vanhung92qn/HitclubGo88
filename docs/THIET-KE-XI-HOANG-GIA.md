# Thiết kế — Xì Dách (họ game) · bản "Hoàng Gia" (gid 422), đi hết đường tiền
Ngày: 2026-11-06 · Trạng thái: 🟢 HIỆN HÀNH cho luật chung của họ Xì Dách mà bản 2422 chạy ([`cong/THIET-KE-XI-DACH-DOI-B.md`](cong/THIET-KE-XI-DACH-DOI-B.md)):
luật và tham số (§4), đường tiền (§6), can thiệp admin (§18), khách ảo (§19). Bản 422 (dây cc30 của Sunwin) bỏ ở gói 2D, 2026-12-17: phần dây,
sảnh và người kể cc30 ở đây là lịch sử. Hợp đồng dây của 422: [`lich-su/HOP-DONG-XI-HOANG-GIA.md`](lich-su/HOP-DONG-XI-HOANG-GIA.md) (viết tắt client
ở đó). Chính sách can thiệp: `TINH-NANG-CHO-PHEP.md`.

> **Bàn solo đã gỡ ở 2D-solo** (gói dọn 2D-solo, V737, 2026-12-17): họ Xì Dách chỉ còn bàn chung, mỗi người một tay (khoá theo id
> người chơi; `HandKey`, `XiDachTableKind`, `SoloLimits`, `ConfirmBetsAsync`, `OpenNextSoloAsync`, `EndSoloTurnAsync`, các thời lượng solo
> đều bỏ) — §0 và §1 phần bàn solo, R12, các hàng bàn solo của §4.3 (mức, thời lượng, Q17), lượt tay `cpl` của §7.2, §7.5, ảnh
> `table_solo.webp` của trang admin. V737 chặn mọi dòng solo mới. Lược đồ (§5) chưa đổi: cột `solo`, `kind`, `owner_id`, `turn_hand`,
> `turn_ends_at`, `hand_no` (luôn 0, vẫn nằm trong khoá chính / UNIQUE) và các CHECK của V260 chờ bước 4 (`KE-HOACH-DON-SUNWIN.md`).

**Mục lục.** 0 Tóm tắt · 1 Phạm vi · 2 Họ game, bản, dùng lại gì · 3 Kiến trúc · 4 Luật và tham số · 5 Lược đồ · 6 Đường tiền ·
7 Người lái, đồng hồ, người kể, sảnh, bàn · 8 🔴 Lá úp · 9 Đối soát, P7b, vận hành · 10 Vá client · 11 Kiểm chứng · 12 Plan ·
13 Câu hỏi cho chủ dự án · 14 Tệp dùng chung · 15 Rủi ro · 16 Thuật ngữ đề xuất

---

## 0. Tóm tắt

Xì Hoàng Gia là **Xì Dách kiểu Việt có nhà cái** trên khung cc30 (dịch vụ `"3966"`), nhưng KHÁC mọi game cc30 đã làm (Sicbo, Kim Tài,
Roulette, Keno, Xèng — một bàn chung, cửa đứng một mình):
- client ở **chế độ sảnh**: vào game là thấy danh sách bàn chung, chơi nhanh, chơi lại, nút "bàn solo";
- **bàn chung** 5 người: tụ chính + Cái Đôi/Con Đôi + **đánh biên** (Con Đôi của người cùng bàn); sau khi chia **mọi người rút/dằn cùng
  lúc** trong một pha; nhà cái (server) lật, rút, **xét** từng tụ hoặc "xét hết";
- **bàn solo**: một người với nhà cái, tối đa **3 tay**, tự "Bắt đầu" và "Ván mới", chống non luôn bật;
- mỗi người nhận **cả bàn nhìn từ ghế mình** (`state-updated` riêng) ⇒ bài người khác và nhà cái **úp tới lúc lật** — góc nhìn riêng từng
  người, như game bài.

Năm quyết định đề xuất:
1. **Họ `XiDach`, bản `HoangGia`** (Q1): luật thuần `Games.XiDach` mới — **không gộp** vào Blackjack (luật khác hẳn), không dùng lại mã luật
   của Kim Tài. Mới một bản ⇒ mã bản tạm ở tầng họ.
2. **Cắm một `ICc30Game` mới** — chỉ thêm dòng đăng ký; **không sửa** `Games/Cc30/` (đã đọc: định tuyến theo `serviceId`, kênh `/p-…` bất kỳ,
   `SendVersioned` có sẵn). Sicbo, Kim Tài, Roulette, Keno, Xèng không đổi một byte.
3. **Kiến trúc theo Blackjack** (game nhà cái có lượt, đã qua soát): **DB là sự thật**; mỗi lệnh = một giao dịch ở host của socket; **người
   lái** (lease 422) làm các bước theo đồng hồ DB; **người kể** ở mọi host đọc ảnh chụp bàn, dựng góc nhìn từng socket. Bài **rút lúc cần**
   bằng RNG mật mã, không có "lá tương lai" nào tồn tại trước khi cần.
4. **Tiền:** cược ⇒ ký quỹ ván (kiểm "chừa đủ chung gấp đôi" như client); **quyết toán MỘT lần đầu pha 10** (CLAUDE.md §3.1.4) — thu/trả giữa
   ván (`le.dl`) chỉ là hoạt cảnh; khoản "chung thêm" khi thua x2 thu lúc quyết toán, tối đa bằng số dư (Q10, Q11).
5. **Thứ tự giao:** luật + tiền chung → **bàn solo chơi được trước** (một người, không đánh biên, chủ dự án chơi được ngay) → bàn chung →
   e2e client thật → đối soát, P7b. Sau lõi: admin (set kết quả + auto thua); sau nữa, nếu duyệt: bàn ảo + chat.

## 1. Phạm vi

- **Lõi (bản 1):** sảnh (danh sách bàn, chơi nhanh, chơi lại, vào bàn solo), bàn chung 5 ghế, bàn solo 3 tay, cược 3 loại, chia, rút/dằn,
  chống non, nhà cái rút + xét, quyết toán, ví cc30 + `310` sảnh, nối lại (`glt`/`mst`), rời bàn/đăng ký rời, mời ra khi không cược, chat bàn
  chung, lịch sử cược của mình (`getUserHistory`), top thắng ngày, công tắc 422 (migration chèn ĐÓNG), đối soát, nén P7b, "lịch sử chơi" sảnh,
  vá client `cards.png`.
- **Sau lõi (giai đoạn 2):** set kết quả + auto thua + trang admin "Chỉnh cầu → Xì Hoàng Gia" (móng `THIET-KE-ADMIN-CAN-THIEP.md`, đã được
  phép — không hỏi lại chính sách, chỉ hỏi hình dạng lever: Q22).
- **Sau nữa, nếu chủ dự án duyệt (Q21):** bàn ảo (khách ngồi ghế bàn chung, nhận bài thật, tiền chỉ hiển thị) + chat khách + Vinh danh ảo.
- **Không làm:** hũ (client không có giao diện — hợp đồng §1), MD5/cầu/thống kê (client không có), mời bạn qua HTTP (client không gọi).

## 2. Họ game, bản, dùng lại gì

| Lấy từ | Dùng lại | Không dùng lại — vì sao |
|---|---|---|
| **Đường cắm cc30** (`Games/Cc30/`, tách từ Sicbo ở làn Baccarat) | `ICc30Game`/`ICc30Seat`, `Cc30Session` (token, ví, `SendVersioned`, `SendChannel`, chat theo `chatServiceId`), `Cc30Rest` + `ICc30History` (`ktrng_3966`), `Cc30Clock`, `Cc30Bus`, `Cc30Sockets`, hằng `Cc30Wire` | — (không sửa tệp nào ở đây) |
| **Xèng / Kim Tài** (game cc30 mới nhất) | khuôn `XengSession` (vào/glt/rời/chat/ví), khuôn REST + top thắng, khuôn đối soát partial, khuôn nhánh P7b, khuôn trang admin (giai đoạn 2), khuôn bàn ảo (giai đoạn 3) | khung `nlr/tsu/tbr/cbr/pse/pfe` — 3966 không dùng (hợp đồng §13) |
| **Blackjack 13** (game nhà cái có lượt) | kiến trúc DB-là-sự-thật (lệnh = giao dịch, người lái theo đồng hồ, người kể mọi host), ký quỹ ván + `Bet/Settle/VoidRefund`, **rút lá lúc cần** (`Shoe.Draw(used, random)`), đồng hồ thuần tính độ dài pha, nhánh P7b "nhiều `Settle` một ván", 12 đột biến kiểu Blackjack | luật (8 bộ, A 1/11, 3:2, gấp đôi/tách/bảo hiểm, nhà cái đứng 17), mã lá `(hạng−1)×4+chất`, giao thức phòng Simms `IHouseRoomGame` |
| **Kim Tài** | mã chỉ số lá (chất × 13 + hạng − 1) — chỉ là cùng quy ước, **viết lại** trong `Games.XiDach` (họ thuần không tham chiếu nhau) | MD5, cầu, `CoupSearch` |

**Họ `XiDach`** (luật Xì Dách Việt — tên riêng, ngoại lệ được phép của CLAUDE.md §2): `Games.XiDach`, bảng `game.xidach_*` có `game_id`,
`AccountKind.XiDachRoundEscrow = 66`, `LedgerReferenceKind.XiDachRound = 23`, nén P7b, đối soát. **Bản `HoangGia`** (gid 422, `"3966"`):
khung dây, sảnh, người kể, REST — tạm ở tầng họ (`Platform.GameHost/Games/XiDach/`); bản thứ hai tới thì tách `XiDach/HoangGia/` cùng đợt.
Tên migration theo lệnh lead: `V260_xihoanggia.sql`, `V261_xihoanggia_compaction.sql`, `V262_xihoanggia_admin.sql` (giai đoạn 2).

## 3. Kiến trúc

```
                         PostgreSQL — sự thật duy nhất
 game.lease(422) · game.game_switch(422) · game.xidach_table · _seat · _round · _hand · _bet · _round_player · ledger.*
       ▲ chuyển trạng thái có điều kiện       ▲ mỗi lệnh một giao dịch                ▲ đọc ảnh chụp bàn (~250 ms + đánh thức)
 ┌─────┴───── host giữ quyền lái 422 ─────────┴───────────────────────┐   ┌──── host khác ────────────────┐
 │ XiDachDriver: mở ván · khoá + chia · tự rút (chống non) · hết pha    │   │ lệnh của socket host này       │
 │   rút · kế hoạch nhà cái · quyết toán · kết thúc · dọn ghế ma         │   │ XiDachNarrator (góc nhìn)      │
 │ lệnh của socket host này · XiDachNarrator · XiDachLobby (lu)          │   └───────────────────────────────┘
 │ Cc30 (đường cắm, không sửa) ──► Sicbo │ Kim Tài │ Roulette │ Keno │ Xèng │ **Xì Hoàng Gia (3966)**
 └──────────────────────────────────────────────────────────────────────┘
       sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 (sảnh nền tảng) + wallet-updated (cc30)
```

| Ai | Làm gì |
|---|---|
| **Lệnh** (host của socket) | mở giao dịch; khoá (tài khoản theo id tăng dần, rồi dòng bàn); đọc ván **trong** giao dịch; gọi luật thuần; ghi tay/cược/bút toán; tăng `seq` của bàn; `COMMIT`; đánh thức người kể host mình; **trả lời sau COMMIT** (`state-updated`/`pbt`/`psb`/`pdc`/`cb`/`png`/`ust` có `cId`, hoặc `ep`). |
| **Người lái** (lease 10 s / gia hạn 2 s / tự rào 6 s, khuôn Blackjack/Sicbo) | chỉ việc theo đồng hồ DB, mỗi việc một cập nhật có điều kiện có rào lease. |
| **Người kể** (mọi host) | mỗi bàn có socket ở host này: thấy `seq` đổi hoặc tới mốc giờ ⇒ đọc **ảnh chụp bàn** ⇒ dựng **góc nhìn từng socket** (lọc lá úp, §8) ⇒ gửi `state-updated`/sự kiện solo bằng `SendVersioned`; `le` (việc vừa xảy ra) = **hiệu** giữa góc nhìn mới và góc nhìn đã gửi socket đó. Không bảng sự kiện: mỗi khung là trạng thái đầy đủ (client cũng tự so khung). |
| **Sảnh** (mọi host) | `client-join-game-result` / `mst` phòng / `ltb`; `lu` lên `/p-3966-lobby` khi số người các bàn đổi (gộp 1 s); `qpr` trả `uwi`. |

Được: chết giữa ván, đổi màu, khởi động lại không mất gì (host mới lấy lease, đọc ván, chạy tiếp theo đồng hồ DB); socket ở host khác
trễ ≤ ~250 ms. Giá: mỗi lệnh một giao dịch (ms; quy mô sandbox không thành vấn đề).

**Bài:** một bộ 52 lá, mới mỗi ván (Q18); mỗi lá rút **lúc cần** đều trên các lá chưa ra trong ván (khuôn `Shoe.Draw` của Blackjack, viết
lại cho 52 lá). Hai lá úp nhà cái rút lúc chia (cần cho Xì Bàng/Xì Dách nhà cái và Cái Đôi), nằm ở `xidach_round.dealer_cards`, không vào
khung tới lúc lật. Lá nhà cái rút thêm được rút **một lần lúc vào pha 8** — lúc đó mọi người đã xong, không quyết định nào của người chơi còn
phụ thuộc — rồi lộ dần theo lịch (§7.3).

## 4. Luật và tham số

### 4.1 Luật — đã có nguồn (ảnh luật + client), chỉ cần xác nhận

| # | Luật | Nguồn |
|---|---|---|
| R1 | Bộ **52 lá**; 2–10 theo số, J Q K = 10, A linh hoạt (cách tính A: **Q3**) | IMG2 |
| R2 | **Xì Bàng** = A + A; **Xì Dách** = A + 10/J/Q/K (chỉ hai lá đầu); ưu tiên Xì Bàng > Xì Dách > Ngũ Linh | IMG3 |
| R3 | **Ngũ Linh** = 5 lá tổng ≤ 21 (chỉ có ở lượt rút); hai bên Ngũ Linh ⇒ tổng nhỏ hơn thắng, bằng ⇒ hoà | IMG3 |
| R4 | **Non** < 16 ⇒ thua, không xét nhà cái; **≥ 28** ⇒ thua, không xét nhà cái; **Quắc** > 21 | IMG2, IMG3 |
| R5 | Nhà cái **đủ 15** mới được xét; nhà cái rút tới ≥ 15 (hoặc 5 lá) | IMG2 |
| R6 | Người chơi Xì Bàng/Xì Dách ⇒ kết thúc lượt, thắng ngay (lật ngay); nhà cái Xì Bàng/Xì Dách ⇒ ván kết thúc, so ngay | IMG1 |
| R7 | Nhà cái Xì Bàng / Ngũ Linh ⇒ người chơi **thua x2** ("chung thêm 1 lần"); người chơi Xì Bàng / Ngũ Linh ⇒ **thắng x2** | IMG2 |
| R8 | Bảng trả: Xì Bàng 1 ăn 2 · Ngũ Linh 1 ăn 2 · Xì Dách 1 ăn 1 · thắng thường 1 ăn 1 · Cái Đôi / Con Đôi (cả đánh biên) 1 ăn 15; hoà ⇒ trả vốn | IMG3 |
| R9 | **Cái Đôi** = hai lá đầu nhà cái là đôi; **Con Đôi** = hai lá đầu của tụ là đôi; **đôi = cùng hạng** (Q8: cùng điểm ⇒ hoàn 210 %) | IMG1, IMG2; [TÍNH] |
| R10 | Tụ phụ chỉ khi đã có tụ chính; đánh biên chỉ vào người đã có tụ chính; không hoàn tác cược | IMG1 |
| R11 | Chống non: gần hết giờ rút mà < 16 ⇒ hệ thống tự rút tới ≥ 16; đã tự rút thì người chơi không rút được (`0039`); bàn solo luôn bật | IMG4, IMGS |
| R12 | (đã gỡ ở 2D-solo) Bàn solo: luật + tỷ lệ như bàn chung; "Bắt đầu" chia ngay; "Ván mới" chơi ngay, bỏ hoạt cảnh | IMGS |
| R13 | Tối đa 5 lá mỗi tay; 21 điểm, Xì Bàng/Xì Dách, Ngũ Linh, Quắc ⇒ tay tự dừng | client 5 ô lá (CM:197, 660); suy từ luật |

### 4.2 Luật — chỗ ảnh chưa nói (đề xuất, chờ duyệt §13)

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q3 | A tính thế nào | **Theo số lá** (luật Xì Dách phổ biến): 2 lá A = 10 hoặc 11; 3 lá A = 1 hoặc 10; 4–5 lá A = 1; lấy tổng tốt nhất ≤ 21. `score` gửi `"<thấp>/<cao>"` khi A cho hai tổng ≤ 21 khác nhau (vd. A+5 hai lá `"15/16"`), cao = tổng tính kết quả |
| Q4 | Quắc 22–27 gặp nhà cái quắc | **Hoà**; ≥ 28 thua luôn (ảnh); nhà cái không bao giờ "thua luôn" vì quắc nặng — nhà cái quắc (mọi mức) thua mọi tụ 16–21 / Ngũ Linh, hoà tụ quắc 22–27 |
| Q5 | Thua x2 áp cho ai | Nhà cái **Xì Bàng lúc chia** ⇒ mọi tụ thua x2 trừ tụ Xì Bàng (hoà) — chưa ai kịp rút; nhà cái **Ngũ Linh** ⇒ thua x2 mọi tụ **còn chưa xét** trừ Ngũ Linh (so tổng); tụ **non / ≥ 28** đã thua chắc trước khi nhà cái chơi ⇒ **thua 1×** |
| Q6 | Ngũ Linh gặp Ngũ Linh | tổng nhỏ hơn **thắng x2**, bằng ⇒ hoà |
| Q7 | Nghĩa "1 ăn N" | thắng **N lần tiền cược + về vốn** (thắng x2 = về 3 lần cược; đôi = về 16 lần) — đối xứng "thua 2 lần" của ảnh |

Hệ quả (đặt vào `Games.XiDach.Showdown`, ghim bằng bảng vét cạn):

| Tụ \ Nhà cái (lúc xét) | Xì Bàng (chia) | Xì Dách (chia) | Ngũ Linh | Quắc | 15–21 điểm |
|---|---|---|---|---|---|
| Xì Bàng (chia) | hoà | **+2** | (đã trả lúc chia: +2) | +2 | +2 |
| Xì Dách (chia) | **−2** | hoà | (+1) | +1 | +1 |
| Ngũ Linh | — (ván dừng lúc chia) | — | so tổng: nhỏ hơn ±2, bằng 0 | +2 | +2 |
| 16–21 | −2 | −1 | **−2** | +1 | so điểm: ±1, bằng 0 |
| Quắc 22–27 | — (hai lá không quắc) | — | **−2** | **0** (Q4) | −1 |
| ≥ 28 | — | — | −1 (Q5) | −1 | −1 |
| Non < 16 | −2 (hai lá, chưa kịp rút) | −1 | −1 (Q5) | −1 | −1 |

### 4.3 Tham số — đề xuất (không có số live; hợp đồng §6.8, §11)

| Hạng mục | Đề xuất | Lý do |
|---|---|---|
| Bàn chung (Q12) | **3 hạng × 2 bàn = 6 bàn, 5 ghế**: mức cược 1.000 / 100.000 / 1.000.000 · tiền vào bàn 2.000 / 200.000 / 2.000.000 · tụ chính tối đa 200.000 / 20.000.000 / 200.000.000 · tụ phụ, đánh biên tối đa mỗi cửa = 1/10 tụ chính tối đa | ba nền hàng sảnh của client đúng ba mức "tiền vào bàn" 2K/200K/2M (RI:22-24); tiền vào bàn = 2 × mức cược = đủ một cược nhỏ nhất + dự trữ chung gấp đôi; tối đa = 100 × tiền vào bàn = nhãn ẩn của client (`maxBet`), hạng cao = "Tối đa 200M" của ảnh bàn solo |
| Bàn solo (đã gỡ ở 2D-solo) | mỗi người một bàn (server tạo khi cần, giữ lại); tụ chính 1.000 – 200.000.000 mỗi tay (`pt` = `"1:200000"`); tiền vào 2.000 | ảnh IMGS "Tối đa 200M" |
| Phỉnh `rob` | mặc định client (1K…50M); server tự kiểm tối thiểu/tối đa | CFG:311 |
| Phế | **0 %** — biên nằm trong luật | như Blackjack |
| Bộ bài | **1 bộ 52 lá, mới mỗi ván**, rút lúc cần, RNG mật mã | ảnh "bộ bài tây 52 lá"; ván độc lập |
| Thời lượng bàn chung (Q13) | 0 = 2 s · 4 = **15 s** (ảnh) · 5 = 1 s · 6 = `0,2(2N−1)+0,7` + 0,5 s · 7 = **25 s** (đủ 12,2 s nặn + nghĩ + rút; mọi tay xong ⇒ kết thúc sớm theo §7.3) · 8 = theo kế hoạch nhà cái (§7.3) · 9 = 3,5 s · 10 = 5 s (+1,5 s nếu có thua x2) · 11 = 1 s | hợp đồng §7 (thời lượng tối thiểu client) |
| Thời lượng bàn solo (đã gỡ ở 2D-solo) | cược tới 15 s hoặc "Bắt đầu"; mỗi tay 15 s (`cpl`); 8–11 như bàn chung; "Ván mới" bỏ phần còn lại của 10–11 | IMGS |
| Chống non (Q14) | bàn chung: theo cài đặt người chơi (mặc định tắt như client `adc` `""`), điểm 16; tự rút khi còn **6 s** (đủ 3 lá × 2 s hoạt cảnh); bàn solo: luôn bật, hết giờ tay mà < 16 ⇒ tự rút rồi dằn | IMG4, IMGS; PCS:187 |
| Không cược (Q15) | ngồi mà không tụ chính: 2 ván ⇒ `le.wnb` (cảnh báo "sau 3 ván nữa"); 5 ván ⇒ `ep 0027` + `ltb` về sảnh; bàn solo như vậy | CFG:305 |
| Đánh biên (Q16) | chỉ cần **người bị đánh** đã có tụ chính (ván này, cùng bàn); người đánh **không** cần tụ chính của mình | IMG1 ("các tụ CON ĐÔI của người chơi khác"); client chỉ chặn theo người bị đánh |
| Bàn solo (Q17, đã gỡ ở 2D-solo) | tay Trái/Phải cần tay Giữa có tụ chính; Cái Đôi chỉ ở tay Giữa (client gắn cửa 4 vào tay Giữa); Con Đôi mỗi tay; thứ tự rút Giữa → Trái → Phải | GS:342-389; `pac` cho phép từng tay |

### 4.4 Chiến lược nhà cái (Q9) — thuần, tất định, **chỉ dùng thứ nhà cái thật nhìn thấy** (số lá của từng tụ)

1. Lật hai lá. Nhà cái Xì Bàng/Xì Dách đã xử lúc chia (R6).
2. Rút tới khi ≥ 15 (hoặc 5 lá).
3. **Xét từng tụ có ≥ 3 lá** (theo ghế) — tụ rút nhiều dễ quắc/non nhất.
4. Còn tụ chưa xét, nhà cái ≤ 16 và < 5 lá ⇒ rút một lá, quay lại bước 3.
5. **"Xét hết"** các tụ còn lại (pha 9, `le.iPAPs`).

Kết quả mỗi tụ tính với **bài nhà cái lúc xét tụ đó** (nhà cái quắc sau khi đã xét tụ A không đổi kết quả của A) — `xidach_hand.dealer_count`
ghi số lá nhà cái lúc xét. Lever giai đoạn 2 chỉ đổi **lá nhà cái rút**, không đổi chiến lược.

## 5. Lược đồ — `V260_xihoanggia.sql` (EF `20261106124000_XiHoangGia`; so dấu với `origin/main` và prod trước khi tạo)

Dấu EF: lead đổi ngày 06/11 từ `2026110605xxxx` sang `2026110610xxxx` (vì `20261106070000_KenoJackpot` lên prod trước), rồi lúc bàn giao
dời tiếp sang **`20261106124000`** (V260) / **`20261106125000`** (V261), vì Kỳ Lân `20261106120000–123000` đã lên prod (deploy `9451002`):
dấu cũ sẽ xếp trước các migration đã áp. Tên tệp vẫn V260–V269; AccountKind 66, RefKind 23 giữ nguyên; migration kế: `126000`, `127000`… (J được lead đóng dấu lại `160000` / `161000` lúc gộp sau Na Tra 15xxxx; phần K từ `162000`)

| Bảng | Khoá | Cột chính | Ràng buộc |
|---|---|---|---|
| `game.xidach_table` | `id` identity | `game_id`, `kind` 1 chung / 2 solo, `owner_id` (solo), `stake`, `entry`, `main_most`, `side_least`, `side_most`, `capacity` (5 / 1), `always_on`, `seq` (bộ đếm kể) | solo đúng một chủ, một bàn mỗi người mỗi game (chỉ mục duy nhất từng phần); chung không chủ; tiền trong trần 2^53−1 sau khi nhân tỷ lệ trả; cột cố định không đổi, `seq` chỉ tăng (trigger) |
| `game.xidach_seat` | `id` identity | `table_id`, `player_id`, `joined_at`, `last_seen_at`, `left_at`, `idle_rounds` | một chỗ ngồi sống mỗi người (chỉ mục duy nhất từng phần); số chỗ ≤ `capacity` (kiểm dưới khoá dòng bàn); chỗ đã rời không đổi nữa |
| `game.xidach_setting` | `player_id` | `auto_draw`, `auto_draw_score` (16–18), `updated_at` | chống non theo người, giữ qua các bàn (client gửi khi đổi) |
| `game.xidach_round` | `id` identity | `game_id`, `table_id`, `gn` (sequence `game.xidach_round_gn` chung họ), `status`, `rules_version`, `solo`, mức bàn chép lúc mở, lịch (`opens_at`, `betting_at`, `closes_at`, `dealt_at`, `draw_at`, `auto_draw_at`, `host_at`, `result_at`, `finish_at`, `end_at`, `ends_at`), `turn_hand`/`turn_ends_at` (solo), `dealer_cards smallint[]`, `steered`, `settled_at`, `voided_at` | `UNIQUE(game_id, gn)`; một ván sống mỗi bàn; trạng thái `1 cược → 2 rút → 3 nhà cái → 4 đã quyết toán`, `1 → 5 trống`, `1 → 6 huỷ-hoàn`; **không huỷ sau khi chia**; chia ghi pha 7 một lần, kế hoạch ghi bài nhà cái + mốc 8–11 một lần (giữ 2 lá đầu); pha 7 chỉ ngắn lại, pha 8 chỉ bắt đầu muộn hơn khi kế hoạch lập trễ (trigger khẳng định) |
| `game.xidach_hand` | `(round_id, player_id, hand_no)` | `cards smallint[]`, `stood`, `auto_drawn`, `dealer_count` (số lá nhà cái lúc xét: 2 cho bài xì lúc chia, còn lại do kế hoạch ghi) | `hand_no` 0..2; 2–5 lá `0..51`; chỉ chèn khi ván 2; lá chỉ thêm và chỉ khi ván rút; `dealer_count` ghi một lần |
| `game.xidach_move` | `(round_id, player_id, command_id)` | `kind` (1 rút · 2 dằn), `hand_no`, `made_at` | lệnh rút/dằn đã áp: client gửi lại tới 100 lần cùng `commandId` (GS:718-732) ⇒ gửi lại = "xong", không rút thêm lá |
| `game.xidach_bet` | `id` identity | `round_id`, `player_id`, `login_id`, `command_id` (UUID của client), `hand_no`, `gate` (1 tụ chính · 2 Cái Đôi · 3 Con Đôi · 4 đánh biên), `target_id`, `total`, `amount` (phần thêm) | `UNIQUE NULLS NOT DISTINCT(round_id, player_id, hand_no, gate, target_id, total)`; `1 ≤ amount ≤ total`; Cái Đôi và đánh biên chỉ tay 0, đánh biên có người khác; chỉ chèn khi ván 1 |
| `game.xidach_round_player` | `(round_id, player_id)` | `stake` (Σ cược), `returned`, `extra_due`, `extra_paid` | khuôn vị thế P7b; `stake` chỉ tăng khi ván 1; kết quả ghi một lần, chỉ lúc ván 4; `extra_paid ≤ extra_due`; huỷ-hoàn để trống kết quả |
| `ledger.account_kind` + 1 dòng | — | `66 xi_dach_round_escrow` (không âm) | tên = snake_case của `AccountKind.XiDachRoundEscrow` (LedgerSmokeTests) |
| `game.lease`, `game.game_switch` + dòng 422; 6 bàn chung | — | switch chèn **ĐÓNG**; bàn chung theo §4.3, bàn đầu `always_on` | như V014 |

Không cột `dealer_plan`: kế hoạch nhà cái **phát lại** được từ lá đã lưu (`XiDachRoundRow.Plan()` — cùng các tay, cùng thứ tự, các lá nhà
cái rút theo thứ tự đã lưu; phát lại lệch chỗ đã lưu ⇒ ném, quyết toán không trả). Người kể dựng các bước pha 8 từ đó + `host_at`.

Quyền `platform_app` theo cột, không `DELETE`. Không hàm `SECURITY DEFINER` ở lõi (giai đoạn 2 có: thuộc vai trò `NOLOGIN` theo V140 —
`admin_board_reader`/`result_setter`). Migration chạy được khi hệ đang sống.

## 6. Đường tiền (CLAUDE.md §3 — không thương lượng)

Mọi thao tác: `PostWithinLockedAsync` (khoá tài khoản tăng dần) ⇒ trong callback **cập nhật có điều kiện** dòng ván/bàn (kiểm đúng 1 dòng) ⇒
đọc số dư + vị thế **trong** giao dịch ⇒ luật thuần ⇒ ghi bút toán + hàng ⇒ một `COMMIT` ⇒ trả lời.

| | Thao tác | Tiền | Khoá chống trùng | Điều kiện dưới khoá |
|---|---|---|---|---|
| M1 | Tụ chính (`client-betting-request` / `private-betting`) | ví → ký quỹ `Δ = TỔNG − đã xác nhận` | `xd:bet:{round}:{player}:{commandId}` (cả lô một giao dịch) | ván trạng thái 1, trong `[betting_at, closes_at)` (giờ DB); có chỗ ngồi ở bàn; `stake ≤ TỔNG ≤ main_most`; tay Trái/Phải cần tay Giữa (Q17); **dự trữ:** số dư sau khi trừ `Δ` ≥ Σ tụ chính (sau cược) của người đó trong ván (đúng phép kiểm client, hợp đồng §4); `TỔNG ≤ đã xác nhận` ⇒ không ghi gì, trả trạng thái |
| M2 | Tụ phụ (`client-sidebetting-request` type 1/2; `private-sidebetting`) | ví → ký quỹ `Δ` | như M1 | như M1 + tay đó có tụ chính; Cái Đôi chỉ tay 0; `side_least ≤ TỔNG ≤ side_most`; dự trữ như M1 |
| M3 | Đánh biên (`client-sidebetting-request` type 2 + `externalId`) | ví → ký quỹ `Δ` | như M1 | như M1 + người bị đánh **ngồi cùng bàn, đã có tụ chính ván này**, khác người đánh; người đánh không cần tụ chính (Q16) |
| M4 | Khoá + chia (người lái, từ `closes_at`) | không | — | `1 → 2` (hoặc `1 → 5` nếu không tụ chính nào); chia 2 lá mỗi tay có tụ chính + nhà cái **trong cùng giao dịch**; ghi pha 6–7 (`dealt_at = max(closes_at + pha 5, giờ DB)`), bài xì của hai bên cố định với 2 lá nhà cái; đếm ván không cược của từng ghế, đủ 5 ⇒ rời; công tắc đóng ⇒ không chia, ván là của M8 |
| M5 | Rút / dằn / tự rút / hết giờ | không | — | dưới khoá dòng bàn; pha 7 đã bắt đầu và chưa hết; tay mở, đúng lượt (solo: tay `cpl`), chống non đã rút ⇒ `0039`; ghi tay bằng cập nhật có điều kiện; mọi tay xong ⇒ pha 7 ngắn lại (bàn chung: không sớm hơn 12,5 s và 3,5 s sau việc cuối; solo: lượt sang tay kế / pha 8) |
| M6 | Kế hoạch nhà cái (người lái, từ `host_at`) | không | — | tay còn mở ⇒ dằn (khi ván còn 2); `2 → 3`; rút lá nhà cái theo `DealerPlan`; ghi bài nhà cái, `dealer_count` từng tay, mốc pha 8–11 tính từ `max(host_at, giờ DB)` |
| M7 | **Quyết toán** (người lái, từ `finish_at`) | **MỘT** giao dịch `Settle`: ký quỹ −Σcược; mỗi người một chân **ròng** = `returned − extra_paid` (âm khi thua x2 nhiều hơn tiền về), `extra_paid = min(extra_due, số dư lúc khoá + returned)`; `HouseCapital` = phần còn lại | `xidach:settle:{round}` | `3 → 4` **câu đầu tiên** (quy tắc 18); kết quả tính lại bằng `Games.XiDach` từ **bài đã lưu** + `dealer_count`, kế hoạch phát lại khớp chỗ đã lưu; cược ↔ vị thế khớp; ký quỹ đọc dưới khoá **= Σ cược** (sai ⇒ `XiDachEscrowMismatchException`, không trả gì) |
| M8 | Huỷ-hoàn | ký quỹ → ví đúng phần đã cược | `xidach:void:{round}` | **chỉ từ trạng thái 1** (chưa chia: host chết lỡ giờ khoá, công tắc đóng giữa pha cược); đã chia ⇒ luôn chơi tiếp và quyết toán (kết quả đã bắt đầu lộ dần) |

- **Vì sao khoá theo `commandId`, cả lô một giao dịch** (chốt khi viết mã, 06/11): client sinh `commandId` là **UUID mỗi lệnh** và gửi lại
  giữ nguyên nó (`game-network.ts:301-352`; cược `resendCount: 3, canBeDuplicated: true`, `BTGameState.ts:517-526`) ⇒ khoá ổn định khi gửi lại,
  duy nhất mỗi lệnh. Một lệnh nhiều cửa (`bettingDetails`, ba tay solo) **được cả hoặc không gì**: phép dự trữ của client tính trên cả lô, và
  `ep 0031` trả phỉnh của cả lệnh. Mỗi tổng vẫn lấy một lần (`UNIQUE` trên tổng); lệnh khác hỏi tổng đã có ⇒ không ghi gì.
- **Vì sao quyết toán và huỷ dùng `xidach:`, cược vẫn `xd:bet:`** (B5, 12/12): `xd:settle:{ván}`, `xd:void:{ván}` là khoá của Xóc Đĩa,
  mà mã ván hai game chạy trên hai sequence riêng ⇒ ván N của game đến sau gặp khoá của game đến trước, ý định khác ⇒ lỗi trùng khoá, ván
  không bao giờ quyết toán được (THIET-KE-P7B §3.4). Cược giữ `xd:bet:`: client gửi lại cùng `commandId`, lệnh gửi lại qua một lần deploy
  phải gặp lại đúng khoá; khoá cược Xóc Đĩa (`xd:bet:{ván}:{guid}:{n}`) không bao giờ trùng nó.
- **Vì sao quyết toán là MỘT giao dịch có chân ròng** (chốt khi viết mã, 06/11): luật §3 mục 4 — quyết toán cả ván là một giao dịch. API sổ
  cái không cho hai giao dịch sổ trong một giao dịch DB (`LedgerTransactionContext`: cấm gọi sổ cái lồng), và `uq_entry_transaction_account`
  (V002:208) cho một chân mỗi tài khoản ⇒ "chung thêm" gộp vào chân của người đó: `returned − extra_paid`. Tiền về cùng ván (vd. Con Đôi)
  dùng để chung trước — đúng luật. Thiếu (đã tiêu ở game khác) ⇒ thu tới khi ví về 0, ghi `extra_paid < extra_due` (không bao giờ âm — quy
  tắc 1; đột biến 6 chứng minh); đối soát biết điều đó (Q10). Vị thế giữ số gộp (`stake` = Σ cược, `returned`, `extra_due`, `extra_paid`);
  nhánh P7b của 422 (§9) quy về số sổ thấy: ghi nợ = `stake + max(extra_paid − returned, 0)`, ghi có = `max(returned − extra_paid, 0)`.
- **Một lần quyết toán đầu pha 10** (Q11): hoạt cảnh "nhà cái thu/trả" giữa ván (`le.dl`) và kết quả ở pha 7–9 chỉ là **hiển thị kết quả đã
  chắc** (bài đã lưu, luật thuần, không bao giờ huỷ sau khi chia) — như Kim Tài hiện kết quả pha 3 trước khi quyết toán pha 4. Khung pha 10
  (`ws`, `wonAmount`) và `wallet-updated` chỉ ra **sau COMMIT** (quy tắc 19). Số dư không đổi giữa ván ⇒ `ps[4]` không lộ kết quả (§8).
- **Cược là TỔNG:** hai lệnh khác `commandId` tới lệch thứ tự (T2 rồi T1 < T2) ⇒ T1 không ghi gì. Gửi lại cùng `commandId` (kết quả không
  rõ) ⇒ cùng khoá, cùng nội dung ⇒ "đã áp", không chuyển gì; khác nội dung ⇒ `IdempotencyConflictException` ném to (quy tắc 3). Tổng đã xác
  nhận = tổng lớn nhất đã lấy trên cửa (đọc dưới khoá); mỗi tổng mới là một dòng `xidach_bet` (`amount` = phần thêm), vị thế cộng phần thêm.
- **Lời từ chối cược** = `ep` với mã cược hỏng của client (`0031`…, hợp đồng §5.7) **có `commandId`** — chỉ nhóm mã này làm client trả
  phỉnh ngay (`checkBetFail`); pha khoá client chỉ tra theo `commandId`. Lý do cụ thể (hết giờ `fe0030`, thiếu dự trữ
  `DO_NOT_ENOUGH_MONEY_TO_LOSE_X2`) chỉ hiện chữ, không trả phỉnh ⇒ nếu cần chữ thì gửi `ep` lý do trước rồi `ep 0031` (client đọc phần tử
  cuối mỗi `ep`) — chốt bằng client thật ở bước C. Từ chối = chưa ghi gì.
- **Cuộc đua:** mọi lệnh và bước của một ván xếp hàng trên **dòng bàn** (`FOR UPDATE`, sau khi sổ cái khoá tài khoản tăng dần) — M1–M3 đua
  M4 (M4 trước ⇒ cược thấy trạng thái 2, từ chối, chưa ghi; trigger đọc dòng ván `FOR SHARE` chặn lần nữa); M3 đua tụ chính của người bị đánh
  (đọc dưới cùng khoá); rút đua hết giờ (giờ DB quyết: rút cần `giờ < host_at`, kế hoạch cần `giờ ≥ host_at`); M7 đua M8 (trạng thái có điều
  kiện; M8 chỉ từ 1); hai socket cùng người xếp hàng trên dòng bàn. Cược cùng ván của nhiều người còn xếp hàng trên tài khoản ký quỹ.
- **Đọc lỗi ⇒ ném** (quy tắc 20), ván đứng + cảnh báo; người lái thử lại cùng khoá. Lỗi DB tạm (`DatabaseWork.IsTransient`) ở người lái/người
  kể ⇒ **Warning**, không Error (các bài host chạy DB giả đòi 0 dòng Error).

## 7. Người lái, đồng hồ, người kể, sảnh, bàn

### 7.1 Đồng hồ (`Games.XiDach.Clock`, thuần)
Mọi mốc là cột của dòng ván; pha = hàm của đồng hồ DB (khuôn Sicbo/Kim Tài). **`nt` không kéo dài được trong một pha** (hợp đồng §7) ⇒
mốc của một pha luôn biết **lúc vào pha**: 0/4/5/6 lúc mở; 7 lúc chia (`draw_at` + 25 s, rút ngắn được khi mọi tay xong — client nhận pha
kế bất cứ lúc nào trước `nt`); 8/9/10/11 lúc lập kế hoạch nhà cái (M6). Mỗi pha đủ dài cho hoạt cảnh tối thiểu của client (hợp đồng §7).

### 7.2 Pha 7 — rút
- **Bàn chung:** mọi người rút/dằn cùng lúc; `ac` của từng người có `dc`+`sdc` khi tay còn mở; `ac` mới đi **cùng khung** với sự kiện lá/dằn
  của chính người đó (hợp đồng §6.7).
- **Bàn solo:** `cpl` = tay đang tới lượt + đồng hồ riêng (15 s); hết giờ ⇒ chống non (luôn bật) rồi dằn, sang tay kế (đổi `handId` mới
  làm mới đồng hồ client); `cpl` đầu tiên **không sớm hơn** `cs`=7 (hợp đồng §5.5).
- Tự rút: `auto_draw_at` = hết pha − 6 s; các tay bật chống non mà < điểm đặt ⇒ rút tới ≥ điểm đặt **trong một giao dịch**, khung có `le.ai = 1`,
  `le.bad`; lệnh rút sau đó ⇒ `ep 0039`.

### 7.3 Pha 8–9 — kế hoạch nhà cái (M6)
`DealerPlan` (thuần): vào pha 8 lúc `t0`; bước = lật (0,75 s) · rút (2 s mỗi lá, **một lá mỗi khung**) · xét tụ (3,3 s + 2,5 s thu/trả) ·
"xét hết" (sang pha 9). Mở màn 2 s (client tự chờ). `host_ends = t0 + Σ bước + 1 s`; pha 9 = 2 s "xét hết" + 1,5 s; pha 10 = 5 s (+1,5 s
nếu có thua x2). Người kể lộ bước `i` khi đồng hồ DB qua mốc của nó — không cần ghi DB giữa chừng.

**Nhà cái Xì Bàng / Xì Dách lúc chia** (R6): client không cho bỏ pha (hợp đồng §7) ⇒ pha 7 ngắn, không ai có `dc`; đầu pha 7 lật nhà cái và
lật mọi tụ (kèm `winLose`); pha 8 chỉ mở màn; rồi 9–11. **Kết thúc sớm pha 7** (mọi tay đã xong): không sớm hơn 3,5 s sau sự kiện cuối **và**
12,5 s sau đầu pha (đủ nặn) — hoạt cảnh thu/trả bị bỏ thì pha 10 làm bù (`mapChipsReturnByGate`, PUB:1435), tiền không phụ thuộc hoạt cảnh.

### 7.4 Sảnh, vào/ra bàn
- `client-join-game-result`: phòng `{"3966": {tl, rh, qp, pt, adc}}` + **cùng các ô đó ở gốc** (client đọc hai lần, gốc thắng), `userInfo.mdu`
  `{dn, av, eui, mn}`; có chỗ ngồi sống ⇒ `userInfo.tableId` (vào thẳng bàn — nối lại).
- `tl` = bàn chung theo thứ tự hạng. `qp` / `rh` là **mức**, không phải một bàn (`"A:B"` = mức cược/100 : tiền vào/100): `qp` = mức cao
  nhất mà ví ≥ tiền vào bàn ⇒ `cqpr {betAmount}` ⇒ server xếp vào bàn còn ghế đông nhất của mức đó; `rh` = mức của bàn ngồi gần nhất ⇒ `pag`
  ⇒ bàn cũ nếu còn ghế, không thì bàn khác cùng mức. `pt` = `"1:200000"` (khung bàn solo 1K–200M).
- Vào bàn (`client-join-table-with-id-request` / `cqpr` / `pag` / `join-private-table`): một giao dịch — công tắc mở (đóng ⇒ `ep 0099`),
  ví ≥ tiền vào (không ⇒ `ep 0035`), còn ghế (đầy ⇒ `ep 2021` `metaData.msg` "Bàn đã đủ người"), không đang ngồi bàn khác (đang ngồi ⇒ trả
  bàn cũ) ⇒ chèn chỗ ngồi, tăng `seq` ⇒ `jtr` (`cId`) với góc nhìn ván đang chạy (vào giữa ván: ngồi xem, ván sau mới cược).
- Rời: `ac` có `ltb` khi người đó không có cược sống ở ván đang chạy; có cược ⇒ client tự đăng ký rời, server không làm gì thêm; `jpt`
  (sang bàn solo) cùng điều kiện. Mất socket ⇒ chỗ ngồi giữ, tay đang mở hết giờ thì dằn (hoặc tự rút); ghế không ai nhìn quá 60 s và không
  cược sống ⇒ người lái đóng.
- "Phòng luôn chạy": bàn chung đầu tiên luôn mở ván kể cả không ai (ván không cược đi 4→5→0) để `game-probe` thấy game chạy (khuôn Blackjack).

### 7.5 Bàn solo (đã gỡ ở 2D-solo)
Mỗi người một dòng `xidach_table` kind 2 (tạo lần đầu, giữ lại). Ván chỉ mở khi chủ bàn đang ngồi. Pha cược: `bcs` = `st:nt` (15 s); `ac` có `cb`
khi đã có tụ chính ⇒ `confirm-bet` kết thúc pha cược ngay (M4 sớm). Sau quyết toán: `ac` có `png` ⇒ `private-next-game` mở ván mới ngay
(bỏ phần còn lại của 10–11; client chuyển 10→11→0 hoặc 10→0 đều hợp lệ). Không cược 5 ván ⇒ `0027` (hợp đồng §5.7).

## 8. 🔴 Lá úp — bảo đảm phía server

Góc nhìn dựng **chỉ từ** dữ liệu người nhận được phép biết; bộ dựng khung nhận một `Viewer` và **từ chối** (ném) nếu được trao lá của tay chưa
lật cho người khác — chốt ở kiểu dữ liệu, không ở quy ước:

| Thứ | Người nhận thấy khi |
|---|---|
| Lá của tay mình | từ lúc chia (bàn chung: đủ mã trong khung `cs`=7 đầu tiên — hợp đồng §8) |
| Lá của tay người khác (kể cả lá vừa rút) | tay đó **lật**: Xì Bàng/Xì Dách lúc chia, bị xét, "xét hết" — tới lúc đó `cardList` rỗng, `score` `"0"`, không `cardStrength` `POINT`, không `winLose` |
| Lá nhà cái | bước "lật" của kế hoạch (hoặc lúc chia nếu nhà cái Xì Bàng/Xì Dách); lá rút thêm: tới mốc của nó |
| Kết quả Con Đôi của mình | cùng lúc thấy hai lá đầu của mình (pha 7) |
| Cái Đôi (của ai cũng vậy) | sau bước "lật" nhà cái |
| Con Đôi / đánh biên vào người X | khi tay X lật (với mọi người trừ X; X thấy như "của mình") |
| Số dư người khác (`ps[4]`) | không đổi giữa ván (quyết toán một lần — §6) |

Kiểm: **đổi lá úp** (của người khác / nhà cái) trong cùng một ván ⇒ mọi khung gửi người nhận trước mốc lật **giống từng byte**, trên host thật,
cả hai bộ mã; đột biến "gửi mã sớm", "gửi Cái Đôi trước khi lật nhà cái" ⇒ đỏ.

## 9. Đối soát, P7b, vận hành

- `LedgerReconciler.XiDach.cs` (partial): ván đã kết ⇒ ký quỹ = 0; ván sống ⇒ ký quỹ = Σ cược = Σ `amount`; vị thế `stake` = Σ `amount`
  của nó; chân quyết toán của ví = `returned − extra_paid`; **tính lại từng ván đã quyết toán bằng `Games.XiDach`** từ lá đã lưu +
  `dealer_count` (điểm, loại, so, đôi, đánh biên, x2) và đòi khớp `returned`/`extra_due`, kế hoạch phát lại khớp bài nhà cái; `extra_paid ≤
  extra_due`, thiếu chỉ khi ví về 0 sau quyết toán; chỉ giao dịch 20/21/22 cho tham chiếu 23; ván sống quá hạn ⇒ cảnh báo.
- **P7b:** `V261_xihoanggia_compaction.sql` (EF `20261106125000_XiHoangGiaCompaction`).
  - Nguồn: năm hàm nén là `CREATE OR REPLACE`, nên bản có **dấu EF cao nhất** được áp sau cùng và thắng. Dựng từ tệp có dấu cao nhất
    **lúc viết**, chỉ thêm nhánh tham chiếu 23 / ký quỹ 66, và ghi tên tệp nguồn trong commit.
    - Ngày 06/11, tệp đó là V251 (`20261106041000`, mang X2 19/62, Keno 21/64, Xèng 22/65). Prompt ghi V201 — đã cũ.
    - Sun Rồng gộp xong thì tệp đó thành V231 (`20261106091000`).
    - ✅ 2026-11-06 H2: V261 dựng từ V231 sau khi gộp `origin/main` `fc30617`.
    - ✅ 2026-11-06 bàn giao: gộp `origin/main` `9451002` (Kỳ Lân V290–V293 đã lên prod) ⇒ lead dời CẢ HAI dấu: V260 →
      `20261106124000_XiHoangGia`, V261 → `20261106125000_XiHoangGiaCompaction`; V261 dựng lại từ V291 (Kỳ Lân, `20261106121000`),
      mang nhánh 26/68 của Kỳ Lân + 23/66 của Xì Dách. Migration kế của làn: `126000`, `127000`… (không dùng 13xxxx, 14xxxx). Lúc gộp J lead đóng dấu lại `160000` / `161000`; phần K từ `162000` (15xxxx là của slot cc30).
  - Mọi hàm hay trigger dùng chung khác cũng theo luật này.
  - Giao dịch của ván: 20 (cược), 21 (quyết toán, chân ròng), 22 (huỷ-hoàn). `report.round_positions` nhánh 422: `staked = stake +
    max(extra_paid − returned, 0)`, ròng = `returned − extra_paid − stake` (ván huỷ: ròng 0) — đúng thứ sổ ghi nợ/ghi có. Lead dựng lại chuỗi
    khi gộp.
  - Ván kết = 4 (quyết toán), 5 (trống), 6 (huỷ); mốc kết `coalesce(settled_at, voided_at, ends_at)` — ván trống chỉ có `ends_at`, và không
    có vị thế. Xoá: `xidach_bet`, `xidach_move`, `xidach_hand` → `xidach_round_player` → sổ → ký quỹ 66 → ván.
  - 🔴 Bảng nào sau này trỏ `game.xidach_round` bằng KHOÁ NGOẠI phải vào `compact_rounds` trong chính migration của nó.
    - J (§18.5): lệnh set kết quả ghi `round_id` của ván đã áp **không khoá ngoại** (như `sicbo_result_override` V300) và khoá ngoại tới
      `game.xidach_table` (bàn không bao giờ bị xoá) ⇒ P7b xoá ván không vướng gì, chuỗi nén không phải dựng lại.
- Hũ: không có ⇒ không đụng `HistoryWords.RoundCode`/`JackpotGate`; chỉ thêm `ServiceOf(422)`.
- `HistoryRounds`/`GameHistory` (lịch sử chơi sảnh): một dòng mỗi ván mỗi người. `game-status` / `game-probe`: đọc `xidach_round`.
  `GameSwitches` thêm 422 (đóng sẵn).
- Lịch sử popup (`getUserHistory`, `ktrng_3966`): một ván mỗi trang, dạng bàn chung / solo theo hợp đồng §10, tính từ bảng ván (không lưu bản sao).
- Top thắng ngày (`action/3966/getTopWinnersInfo`): khuôn Kim Tài/Xèng (ngày nghiệp vụ `Asia/Ho_Chi_Minh` qua một chỗ).
  - ✅ H3: ròng ví = `returned − extra_paid − stake` của ván quyết toán trong ngày; cửa sổ theo `ix_xidach_round_ended` (không theo `gn`).
  - Lịch sử popup: `winAmount` mỗi cửa là kết quả theo luật (như bàn hiện), chữ kết quả là `CARD_RESULT` (hợp đồng §10).

## 10. Vá client (repo Client, nhánh `xihoanggia/client` cắt từ `origin/main` client, worktree `H:\client-xihoanggia`; số vá lead cấp)

1. **Bắt buộc — `cards.png`:** kịch bản tái lập (Python + Pillow, cam kết trong repo client) cắt 53 mặt lá từ `resources/spines/anim_cards/
   anim_nanbai.png` theo skin `card_00…card_52`, lật gương, xoay đúng chiều, xếp vào đúng toạ độ `cards.plist` (1843 × 1843); `.meta` mới mang
   **đúng** uuid `611efdda-5bee-4a27-b4e8-dc1108b273c8` mà `cards.plist.meta` đã trỏ (không đổi uuid nào). Đã thử trong scratchpad: 53 khung đúng.
   Kiểm: build lại (không chạy khi có CocosCreator khác), log build không còn `cc.SpriteAtlas is invalid`, chụp màn hình lá tĩnh ở bàn thật.
2. **Tuỳ chọn (Q20):** chat ở mọi số dư (như vá Sicbo #7, Kim Tài #15, Xèng #25).
Mỗi vá ghi `VA-CLIENT.md`.

## 11. Kiểm chứng

- **Luật thuần** (`Games.XiDach.Tests`): bảng điểm vét cạn mọi tay 2–5 lá (luật A của Q3), bảng so §4.2 từng ô, bảng trả, xác suất đôi
  **1/17** ghim phân số; 100.000 ván ngẫu nhiên (mọi nước hợp lệ, nhà cái theo §4.4): ván luôn kết thúc, không lá trùng, ≤ 5 lá, `Σ returned −
  Σ stake − Σ extra = −HouseNet`; kế hoạch nhà cái + đồng hồ: mốc khớp thời lượng tối thiểu client.
- **Khung** (`XiDachFramesTests`): khung vàng hai bộ mã (MessagePack + JSON): `client-join-game-result`, `lu`, `qpr`, `jtr` (chung + solo),
  `state-updated` từng pha, sự kiện solo, `mst`, `ltb`, `ep`; mỗi tên ô có `file:dòng` client; **góc nhìn không lộ** (§8).
- **Tiền (PostgreSQL thật, `C:\pg-test` 55433, `-parallelMode none`):** gửi lại cùng khoá; cùng khoá khác nội dung; tổng tới lệch thứ tự;
  **đua cược–khoá** (cả đánh biên: hoặc vào ký quỹ và được quyết toán, hoặc bị từ chối không dòng nào); đánh biên đua tụ chính người bị đánh;
  rút đua hết giờ; chết giữa quyết toán (`pg_terminate_backend`); hai người lái; huỷ chỉ trước chia; x2 thiếu tiền (`extra_paid < extra_due`, số
  dư không âm); `COUNT(*)` bút toán từng ván; đối soát sạch trên dữ liệu thật, kêu trên dữ liệu cố ý sai.
- **Host:** đồng hồ giả: lịch ván, kết thúc sớm pha 7, lease đổi tay, khởi động lại giữa từng pha; client giả đi trọn ván chung + solo.
- **Đầu–cuối (client thật):** `e2e/xihoanggia-local.mjs` (khuôn `xeng-local`/`keno-local`): sảnh, bàn chung hai tài khoản (đánh biên), nặn,
  chống non, xét, quyết toán + ví; bàn solo 3 tay, Bắt đầu, Ván mới; nối lại giữa ván; không Panic ngoài ý muốn (đếm `glt`); hai bộ mã.
- **Đột biến (≤ 12, chỉ tiền + lá úp mới):** (1) bỏ điều kiện trạng thái/giờ của M1 ⇒ cược trễ; (2) M1 trừ `TỔNG` thay `Δ`; (3) bỏ kiểm tụ chính
  người bị đánh (M3); (4) bỏ kiểm dự trữ x2; (5) bỏ câu `3 → 4` có điều kiện ⇒ trả hai lần; (6) thu chung thêm không chặn theo số dư; (7) so với
  bài nhà cái cuối thay vì lúc xét; (8) đôi theo điểm; (9) huỷ được sau chia; (10) góc nhìn có mã lá người khác trước lúc lật; (11) Cái Đôi trước
  khi lật nhà cái; (12) ≥ 28 không thua luôn. Mỗi cái làm đỏ đúng chốt của nó, ghi `NHAT-KY.md`. Soát đối kháng 1 vòng (vòng 2 chỉ khi có lỗi
  cao về tiền).

## 12. Plan — mỗi bước: việc → verify (hiện vật) + đột biến

```
A. Chủ dự án duyệt hợp đồng + thiết kế (§13)
   → verify: dòng "DUYỆT" ghi vào §13.
B. Luật thuần Games.XiDach + test (Card, Deck, Hand/Score, Showdown, Pairs, Paytable, Settlement, DealerPlan, AutoDraw, Clock, BetAdmission)
   → verify: dotnet test trong backend/ (số bài > 0), bảng §4.2 + 1/17 ghim; đột biến 7, 8, 12 đỏ.
   ✅ 2026-11-06: 110 bài; 8.541 tay so tham chiếu; 100.000 ván ngẫu nhiên; đột biến 7, 8, 12 đỏ (NHAT-KY).
C. Khung dây Platform.Protocol/XiDach (người chơi 16 ô, ô nén, sảnh, jtr, state-updated, sự kiện solo, mst, ltb, ep) + bộ dựng góc nhìn
   → verify: khung vàng hai bộ mã, tên ô có file:dòng; đổi lá úp ⇒ khung giống từng byte; đột biến tên ô + 10, 11 đỏ.
   ✅ 2026-11-06 phần chung + sảnh + bàn solo (C1): cc30 chỉ nói JSON (không MessagePack — "hai bộ mã" không áp dụng); 12 bài; đột biến 10,
   11, tên ô đỏ. Khung riêng bàn chung (ps, pbds/tbds/psc/ob/otb, pbrs/tbrs/or/otr/ws, le) + góc nhìn bàn chung chuyển sang F (C2), cùng
   bài "đổi lá người khác ⇒ giống từng byte".
D. V260 + EF 20261106124000 (đổi từ 100000 lúc bàn giao) + AccountKind 66 + RefKind 23 + quyền + công tắc 422 đóng; XiDachRoundStore M1–M8 (+ đăng ký test dùng chung,
   python -B tools/test_service_tags.py)
   → verify: COUNT bảng/quyền trên DB test, LiveMigration xanh; PG thật mọi kịch bản §11; đột biến 1–6, 9 đỏ.
   ✅ 2026-11-06 (làm trước C — góc nhìn dựng từ ảnh chụp kho trả): 28 bài PG; LiveMigration 11/11; đột biến 1–6, 9, 9b đỏ (NHAT-KY).
E. Host bàn solo trước: XiDachGame : ICc30Game, sảnh (join/lu/qpr/pt), bàn solo (cb/png/cpl), người lái, người kể, REST (lịch sử, top)
   → verify: đồng hồ giả + client giả đi trọn ván solo; game-probe cục bộ thấy ván chạy.
   ✅ 2026-11-06 (trừ REST — dời sang H): client giả đi trọn ván solo qua socket cc30 thật, DB thật, đồng hồ thật (≈48 s); bàn chạy cả khi không
   ai mở ván liên tục cho game-probe. Lệnh bàn chung trả `ep 2021` tới F.
F. Bàn chung: ghế, đánh biên, rút cùng lúc, chống non, xét/xét hết, chat, mời ra khi không cược, phòng luôn chạy
   → verify: client giả hai người đánh biên nhau; host thật hai bộ mã.
   ✅ 2026-11-06 F1–F2 (cùng C2): client giả hai người, một người đánh biên người kia, tiền khớp DB, khung không lộ lá; đột biến 10b, 11b đỏ.
   F3 chat xong (theo host, như các game cc30 khác).
G. Vá client cards.png (nhánh xihoanggia/client) + e2e client thật (sảnh, chung, solo, nối lại)
   → verify: ảnh chụp lá tĩnh + log build sạch; e2e PASS; ghi VA-CLIENT.md.
   ✅ 2026-11-06: client `132009c4`, build 932 s hết lỗi atlas; client thật PASS 54/54 (sảnh, chung ×2 có nối lại, popup lịch sử, solo).
H. Đối soát + P7b (V261 từ tệp nén có dấu EF cao nhất lúc viết, §9) + HistoryRounds/GameHistory + game-status
   → verify: đối soát kêu trên dữ liệu sai; nén xong số dư + thống kê không đổi; LedgerCompactionTests/CompactionWorld thêm dòng.
   ✅ H1 2026-11-06 đối soát (6 phép, 6 bài). ✅ H2 2026-11-06 nén P7b V261 từ V231 (1 bài, 4 đột biến đỏ).
   ✅ H3 2026-11-06 game-status, thông báo công tắc, lịch sử chơi sảnh, REST lịch sử + top (gateway gọi REST thật; 2 đột biến đỏ).
I. Soát đối kháng 1 vòng (tiền + lá úp) + hướng dẫn thử ngắn cho chủ dự án (chơi như người thật) + bàn giao theo lệnh lead (06/11):
   gộp origin/main vào game/xihoanggia (tệp dùng chung giữ cả hai bên, thứ tự của main trước) → build cả solution → chạy lại test của làn
   → đẩy origin game/xihoanggia → SendMessage "Prompt Game": commit, số bài test, đột biến, tệp dùng chung đã chạm.
   ✅ 2026-11-06 soát: 0 nghiêm trọng/cao; M1–M3, L1–L3 sửa (5 đột biến đỏ), L4 sửa chú thích; hướng dẫn thử cho chủ dự án ở §17.
--- giai đoạn 2 (sau khi lõi được duyệt/gộp) ---
J. Admin: set kết quả + auto thua (V262, hàm definer thuộc vai trò NOLOGIN) + trang "Chỉnh cầu → Xì Hoàng Gia" + nút trong trang "Auto thua"
   → verify: PG thật đặt "nhà cái Ngũ Linh" ⇒ ra Ngũ Linh, sổ cân; 100 % auto thua ⇒ HouseNet lớn nhất; đọc control lỗi ⇒ giữ RNG.
   Thiết kế chi tiết: §18. Chia bốn bước (lead 06/11: cắt từ `origin/main` `609b7a8`):
   J1. Luật thuần (`Games.XiDach`: `DealerTarget`, `DealerTurns`, `DealerOdds`, `DealerLevers`, `AutoLose`)
       → verify: mô hình theo hạng = `DealerPlan` thật trên mọi cặp hạng × mọi kết cục × hai thế bàn; cây theo hạng = vét cạn từng lá cụ
         thể (bộ bài nhỏ); lá rút cho kết cục có ⇔ vét cạn có; auto thua = max vét cạn; đột biến 4.
       ✅ 2026-11-06: 33 bài mới (bộ luật 144/144); 4 đột biến đỏ.
   J2. V262 + kho ván (lúc chia, lúc lập kế hoạch, cổng lab, savepoint) + hosting
       → verify PG: Ngũ Linh ⇒ nhà cái 5 lá ≤ 21, `steered`, lệnh "đạt", sổ cân, đối soát sạch; Xì Bàng ⇒ ngay lúc chia, mọi tụ thua x2;
         15 điểm còn tụ 2 lá ⇒ "không đạt", lá RNG; 100 % auto thua ⇒ HouseNet = max; cần gạt đọc lỗi ⇒ RNG, lệnh vẫn chờ; đăng ký mở ⇒
         không lái; lệnh bàn khác không áp; trigger chặn bỏ `steered`, đổi nội dung lệnh, áp hai lần; kế hoạch phát lại khớp. Đột biến ≤ 8.
       ✅ 2026-11-06: V262 (EF `20261106126000`, lead đóng dấu lại thành `20261106160000` lúc gộp sau Na Tra); `XiDachSteeringTests` 10 bài; mọi lớp PG Xì Dách + LiveMigration + AdminDefiner 83/83,
         GameHost Xì Dách 23/23; 10 đột biến đỏ.
   J3. V263 + `XiDachResultAdmin` + endpoint + trang + 422 trong "Auto thua"
       → verify: PG bằng `backoffice_app` qua đời một ván (lệnh chờ → áp → đạt, ván vào lịch sử với `lever`); `AdminDefinerTests`,
         `LiveMigrationTests`, dịch vụ admin (cổng lab, audit); `tsc --noEmit` + `vite build`.
       ✅ 2026-11-06: V263 (EF `20261106127000`, lead đóng dấu lại thành `20261106161000`); bảng qua đời một ván bằng `backoffice_app` 1 bài; dịch vụ admin 3 bài; Ledger (bảng +
         LiveMigration + AdminDefiner) 24/24; Identity (dịch vụ + BackofficeSchema + Sicbo) 138/138; `npm run build` sạch.
   J4. Client thật (đặt kết cục rồi chơi bàn solo + bàn chung: màn hình đúng kết cục, tiền khớp) + soát đối kháng 1 vòng + hướng dẫn
       thử (§17) + bàn giao lead.
       ✅ 2026-11-06: client thật + trang admin thật PASS 52/52 (`e2e/xihoanggia-steer.mjs` qua `xihoanggia-local.mjs` với
         `E2E_ADMIN=1`); luồng thường vẫn 54/54. E2E bắt một lỗi LÕI (đã lên prod, công tắc 422 đóng): phần bù "chống non" lúc lập
         kế hoạch rút cho tay không có lượt sau khi nhà cái xì lúc chia — đã sửa + bài + đột biến. Soát đối kháng: 0 nghiêm trọng / cao /
         vừa; 4 nhẹ (F1–F4) đã sửa, 5 đột biến đỏ.
--- giai đoạn 3 (nếu chủ dự án duyệt Q21) ---
K. Bàn ảo + chat khách + Vinh danh ảo — §19: chủ dự án duyệt Q23–Q29 theo đề xuất (2026-11-07); K1–K6 đã làm (§19.8), hướng dẫn thử §19.9.
```
Sau mỗi bước: test của phần mình (tuần tự), `NHAT-KY.md`, thuật ngữ `CLAUDE.md`, commit, đẩy `origin game/xihoanggia`. Không gộp `main`,
không deploy, không mở công tắc, không phát hành client — việc của lead.

## 13. Câu hỏi cho chủ dự án (đề xuất ở cột giữa — trả lời "duyệt theo đề xuất" là đủ)

| # | Câu hỏi | Đề xuất | Lựa chọn khác |
|---|---|---|---|
| Q1 | Tên họ / bản | họ **`XiDach`**, bản **`HoangGia`** (như `Baccarat`/`KimTai`) | họ `XiHoangGia` |
| Q2 | Thứ tự giao lõi | luật + tiền chung → **bàn solo trước** → bàn chung → e2e → đối soát/P7b | bàn chung trước |
| Q3 | Cách tính A | **theo số lá**: 2 lá 10/11 · 3 lá 1/10 · 4–5 lá 1 | A tự do 1/10/11 mọi lúc |
| Q4 | Quắc 22–27 gặp nhà cái quắc | **hoà** | tụ thua |
| Q5 | Ai thua x2 | nhà cái Xì Bàng lúc chia ⇒ mọi tụ trừ Xì Bàng; nhà cái Ngũ Linh ⇒ tụ chưa xét trừ Ngũ Linh; non / ≥ 28 ⇒ **1×** | non/≥28 cũng x2 khi nhà cái Ngũ Linh |
| Q6 | Ngũ Linh gặp Ngũ Linh | tổng nhỏ hơn thắng **x2**, bằng hoà | thắng 1× |
| Q7 | "1 ăn N" | thắng N lần + về vốn | — |
| Q8 | Đôi | **cùng hạng** | cùng điểm (hoàn 210 %) |
| Q9 | Chiến lược nhà cái | §4.4 (rút tới 15; xét tụ ≥ 3 lá; ≤ 16 thì rút thêm; xét hết) | rút tới 17 rồi xét hết |
| Q10 | Khoản "chung thêm" x2 | giữ 1× lúc cược + kiểm còn ≥ 1× trong ví (như client); thu phần thêm lúc quyết toán, tối đa bằng số dư | giữ luôn 2× lúc cược (ví tụt 2×, client tính "chừa lại" thừa một lần) |
| Q11 | Thời điểm tiền chuyển | **một lần đầu pha 10**; giữa ván chỉ là hoạt cảnh | trả từng lần xét (nhiều giao dịch `Settle` mỗi ván; số dư người khác đổi giữa ván) |
| Q12 | Bàn chung | 3 hạng × 2 bàn, 5 ghế; mức 1K/100K/1M · vào bàn 2K/200K/2M · tối đa 200K/20M/200M · cửa phụ 1/10 | số khác |
| Q13 | Thời lượng | chung: 2 / **15** / 1 / ~3 / **25** / theo nhà cái / 3,5 / 5 / 1 s; solo: cược 15 s hoặc "Bắt đầu", mỗi tay 15 s | số khác |
| Q14 | Chống non | chung: theo cài đặt, mặc định tắt, tự rút khi còn 6 s; solo: luôn bật | mặc định bật |
| Q15 | Không cược | 2 ván ⇒ cảnh báo; 5 ván ⇒ mời ra | không mời |
| Q16 | Đánh biên | chỉ cần người bị đánh có tụ chính | người đánh cũng phải có tụ chính |
| Q17 | Bàn solo | Trái/Phải cần tay Giữa; Cái Đôi ở tay Giữa; rút Giữa → Trái → Phải | tay độc lập |
| Q18 | Bộ bài | 1 bộ 52 lá, mới mỗi ván | giữ bộ qua nhiều ván |
| Q19 | Phế | 0 % | có phế |
| Q20 | Vá client | `cards.png` (bắt buộc) + **chat mọi số dư** | chỉ `cards.png` |
| Q21 | Bàn ảo + chat khách + Vinh danh ảo | **sau** lõi + admin; khách nhận **bài thật** từ bộ bài của ván (đánh biên vào khách có nghĩa, trả bằng xu thật), tiền khách chỉ hiển thị | không làm |
| Q22 | Hình dạng lever (giai đoạn 2) | **set kết quả** = chọn kết cục nhà cái cho ván tới (Xì Bàng · Xì Dách · Ngũ Linh · Quắc · 15–21 điểm, ± Cái Đôi), máy chọn lá đạt kết cục; **auto thua %** = khi trúng, nhà cái chọn lá rút để `HouseNet` lớn nhất trên các tụ thật còn mở (không đụng lá người chơi) | có thêm bias lá người chơi |

### Chủ dự án đã chốt (2026-11-06)
- **"DUYỆT"** — mọi câu Q1–Q22 theo cột "Đề xuất":
  - họ `XiDach`, bản `HoangGia`; bàn solo giao trước;
  - A theo số lá; quắc gặp quắc hoà; non / ≥ 28 thua 1×; Ngũ Linh gặp Ngũ Linh thì tổng nhỏ hơn thắng x2; "1 ăn N" = N lần + vốn;
    đôi cùng hạng;
  - nhà cái theo §4.4; chung thêm thu lúc quyết toán, tối đa bằng số dư; tiền chuyển một lần đầu pha 10;
  - bàn chung 3 hạng × 2 bàn; thời lượng như Q13; chống non như Q14; mời ra sau 5 ván không cược; đánh biên chỉ cần người bị đánh có tụ
    chính; bàn solo như Q17; 1 bộ 52 lá; phế 0 %;
  - vá client `cards.png` + chat mọi số dư; bàn ảo sau lõi + admin; lever như Q22.
- Dấu EF `20261106124000` / `125000` (lead dời lúc bàn giao, sau Kỳ Lân — §9).

## 14. Tệp dùng chung — chỉ THÊM dòng

`CLAUDE.md` (thuật ngữ), `backend/Dockerfile` (COPY `Games.XiDach`), `Platform.slnx`, `Platform.GameHost` csproj / `Program.cs` (`AddXiDach` trước
`AddCc30`, `AddXiDachRest`, `MapXiDachRest`), test csproj, `LedgerPrimitives.cs` (66, 23), `LedgerCompactor`, `LedgerReconciler*` +
`ReconciliationReport`, `GameSwitches`, `HistoryRounds`, `GameHistory`, `DependencyRulesTests` (`AllowedForHosts`), `GameRulesPurityTests`,
`LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `CardTableSchemaTests` (danh sách `account_kind`), `LedgerCompactionTests`,
`CompactionWorld`, `docs/README.md`, `docs/NHAT-KY.md`; giai đoạn 2: `Platform.Admin/web/src` (`Games.tsx`, `App.tsx`, `AutoLose.tsx`, `api.ts`);
giai đoạn 3: `deploy/compose.yml`. Không đổi: mọi tệp `Games/Cc30/`, Sicbo, Kim Tài, Roulette, Keno, Xèng; `Caddyfile` (đã có `/socket.io/`,
`/cc30/`). Keno/Xèng đã nằm trên `main` ⇒ chỗ đăng ký cc30 chỉ thêm một dòng của 3966.

Chỗ các làn đã va khi gộp đợt 6 (lead 06/11) — chỉ thêm dòng của mình:
- `ReconciliationReport`: thêm ở **cuối** enum.
- `GameSwitchTests`: tăng số công tắc.
- `AdminDefinerTests` (giai đoạn 2), `CardTableSchemaTests`, `LiveMigrationTests`, `AdminGameEndpoints` (giai đoạn 2).
- `CrowdComposeTests` (số top ảo hiện là 10) và `BotAudience`: chỉ khi làm bàn ảo.

## 15. Rủi ro

- **Game lớn nhất trên cc30** (sảnh + hai kiểu bàn + góc nhìn riêng + lượt + nhà cái) — ước ≥ 2 × Blackjack. Giảm: bàn solo trước (Q2), dùng
  nguyên kiến trúc Blackjack.
- **Không số đo live**: thời lượng, trần, chiến lược nhà cái là đề xuất; client rất khắt khe về thời gian (`nt` không kéo dài, hoạt cảnh bị bỏ
  nếu đổi pha sớm) ⇒ đồng hồ thuần + test mốc theo số tối thiểu của hợp đồng §7 + e2e client thật đếm `glt`.
- Phần lớn dòng về máy trạng thái / sảnh là **[AGENT]** — đọc lại từng dòng trước khi cài khung (bước C).
- **Bàn chung trong sandbox thường chỉ có một người thật** ⇒ đánh biên chỉ thử được bằng hai tài khoản (admingame2–4) cho tới khi có bàn ảo.
- Vá `cards.png` phụ thuộc build Cocos (35 phút, không chồng phát hành làn khác — `windows-vps-script-traps` mục 8).

## 16. Thuật ngữ đề xuất (thêm vào `CLAUDE.md` cùng commit mã đầu tiên — sau khi Q1 được duyệt)

| Tiếng Việt | Trong mã |
|---|---|
| Xì Dách (luật Việt, họ game) / bản Hoàng Gia (gid 422) | `XiDach` / `HoangGia` |
| bàn chung / bàn solo | `PublicTable` / `SoloTable` (`TableKind.Public` · `Solo`) |
| tụ chính / tụ phụ / đánh biên | `MainBet` / `SideBet` / `CrossBet` |
| Cái Đôi / Con Đôi | `DealerPair` / `PlayerPair` |
| xì bàng / xì dách / ngũ linh / quắc / quắc nặng (≥ 28) / non / điểm | `DoubleAces` / `Blackjack` / `FiveCards` / `Busted` / `OverPoint` / `Underage` / `Point` (`HandKind`) |
| rút / dằn / chống non (tự rút) | `Draw` / `Stand` / `AutoDraw` |
| nhà cái xét một tụ / xét hết | `Check` / `CheckAll` |
| kế hoạch nhà cái (bước + mốc) | `DealerPlan` (`DealerStep`) |
| số lá nhà cái lúc xét | `DealerCount` |
| chung thêm (thua x2) / phần đã thu | `ExtraDue` / `ExtraPaid` |
| bắt đầu (bàn solo) / ván mới | `ConfirmBet` / `NextGame` |
| tay đang tới lượt (bàn solo) | `FocusHand` |
| góc nhìn của một người | `TableView` (`Viewer`) |

## 17. Hướng dẫn thử cho chủ dự án (chơi như người thật — sau khi lead gộp, deploy, phát hành vá client `cards.png` và mở công tắc 422)

Chuẩn bị: hai trình duyệt (hoặc một thường + một ẩn danh), đăng nhập hai tài khoản khác nhau (vd. `admingame2`, `admingame3`), mỗi tài khoản
còn vài trăm nghìn xu. Ghi số dư trước khi chơi.

1. **Sảnh game:** sảnh nền tảng → "Xì Hoàng Gia". Phải thấy 6 bàn chung (1K ×2, 100K ×2, 1M ×2), nút "Bàn riêng", số dư của mình.
2. **Bàn chung, hai người cùng bàn 1K** (bàn thứ hai trong danh sách; bàn đầu luôn chạy dù không ai ngồi):
   - Cả hai cược tụ chính. Người A thêm "Cái Đôi" và "Con Đôi" của mình; người A "đánh biên" lên người B (bấm ô cược cạnh ghế B).
   - Pha rút: mỗi người rút/dằn. **Kiểm:** trước khi nhà cái lật/xét, màn của A KHÔNG thấy mặt lá của B (chỉ thấy số lá / chữ "Dằn").
   - Hết ván: số tiền thắng/thua hiện ở ghế khớp số dư (x2 khi Xì Bàng / Xì Dách / Ngũ Linh thắng; nhà cái Xì Bàng thì thua x2).
   - Cài đặt → "Chống non" (16–18): để hết giờ không bấm gì ⇒ máy tự rút tới điểm đặt.
3. **Bàn riêng (solo):** cược 1–3 tay (tay giữa trước), "Bắt đầu"; lượt đi từng tay; hết ván bấm "Ván mới".
4. **Mất mạng giữa ván:** tắt mạng 5–10 giây hoặc đóng tab rồi mở lại, vào lại game ⇒ về đúng bàn, đúng ván, tiền không đổi.
5. **Lịch sử:** trong game — menu "Lịch sử" (mỗi trang một ván: lá, cửa, tiền) và "Top"; ngoài sảnh — hồ sơ → lịch sử chơi (dòng `#XH…`).
6. **Thua x2 khi ví không đủ:** tài khoản chỉ còn vừa đủ tiền cược ⇒ hệ thống chặn cược (cần giữ thêm tiền cho thua x2:
   "DO_NOT_ENOUGH_MONEY_TO_LOSE_X2"); số dư không bao giờ âm.
7. **Chỉnh cầu (giai đoạn 2, bước J — sau khi lead deploy):** trang admin → "Chỉnh cầu → Xì Hoàng Gia".
   - Chọn bàn trong ô "Bàn": bàn chung ("Bàn 1K · #2"…), hoặc "Bàn riêng · <tài khoản>" — bàn riêng chỉ hiện khi tài khoản đó đang ngồi ở bàn
     riêng của nó.
   - Chọn kết cục nhà cái (Xì Bàng · Xì Dách · Ngũ Linh · Quắc · 15–21 điểm) và "Cái Đôi" Có/Không (Xì Bàng luôn là đôi, Xì Dách không bao
     giờ), bấm "Đặt cho …". Thẻ bàn hiện viền vàng và "Chờ: …".
   - Vào game bằng tài khoản người chơi, ngồi đúng bàn đó, cược, rút/dằn tuỳ ý. Ván kế tiếp được chia ở bàn đó: Xì Bàng / Xì Dách lộ ngay khi
     nhà cái lật bài; các kết cục khác là tay cuối của nhà cái. Lá của người chơi không bị đổi.
   - Trang admin: "Lệnh gần nhất" hiện "Đạt · ván #…"; "Lịch sử" hiện ván đó với nhãn SET.
   - **15–16 điểm** chỉ đạt khi mọi tụ còn mở đã rút ít nhất một lá (còn tụ 2 lá thì nhà cái ≤ 16 phải rút tiếp — luật nhà cái đã duyệt).
     Không đạt thì lệnh hiện "Không đạt" + lý do, nhà cái rút ngẫu nhiên.
   - Huỷ lệnh đang chờ: nút "Huỷ lệnh" trên thẻ bàn (hoặc "Huỷ lệnh chờ" trong khung đặt).
8. **Auto thua:** trang "Auto thua" → dòng "Xì Hoàng Gia" → 100 % → chơi vài ván ở bàn không có lệnh: nhà cái chọn lá rút để thắng nhiều nhất
   (hai lá đầu vẫn ngẫu nhiên); lịch sử trên trang chỉnh cầu hiện AUTO. Thử xong đặt lại 0 %.
9. Chưa có: bàn ảo + chat máy + Vinh danh ảo (giai đoạn 3, bước K).

Gặp sai: chụp màn hình + giờ phút + tên tài khoản; lead/agent tra `game.xidach_round` theo giờ đó.

## 18. Giai đoạn 2 — set kết quả, auto thua, trang admin (bước J)

Chính sách: `TINH-NANG-CHO-PHEP.md` (được phép, không hỏi lại). Móng: `THIET-KE-ADMIN-CAN-THIEP.md`. Hình dạng cần gạt: **Q22 đã duyệt**.
Khuôn: Sicbo admin (V300/V301 — lần khoá có savepoint, hàm ghi của `result_setter`, bảng của `admin_board_reader`).

### 18.1 Khác Sicbo ở đâu (vì sao)

- **Không có kết quả rút sẵn**: lá nhà cái rút lúc cần (§3) ⇒ cần gạt **chọn lá** ở đúng hai chỗ chạm lá nhà cái: lúc **chia** (2 lá đầu)
  và lúc **lập kế hoạch** (các lá rút). Không MD5, không cột `drawn_*`.
- **Nhiều bàn, mỗi bàn một dòng ván** ⇒ lệnh set gắn **một bàn** (chung hay solo) và áp ở **lần chia kế tiếp có tụ chính** của bàn đó
  (Q22 "cho ván tới"). Không có đua biên: lần chia khoá dòng bàn rồi mới đọc lệnh — lệnh ghi trước đó áp ván này, sau đó áp ván sau.
- **Không có "xem trước" / "nhà lời nhất"** lúc đặt: khi đặt, chưa ai rút bài.

### 18.2 Set kết quả

- **Kết cục = tay cuối của nhà cái** (tay client thấy khi nhà cái xong lượt): Xì Bàng · Xì Dách · Ngũ Linh · Quắc · 15–21 điểm; kèm
  **Cái Đôi có / không** (2 lá đầu cùng hạng). Xì Bàng luôn là đôi, Xì Dách không bao giờ; 21 điểm có 3–4 lá (2 lá là Xì Dách).
  `DealerTarget.Of` từ chối mọi thứ khác (cả "quắc nặng" ≥ 28 — nhà cái thôi rút trên 16 nên không bao giờ tới).
- **Lúc chia**: lá người chơi chia **y hệt khi không có lệnh** (cùng chuỗi rút); 2 lá RNG của nhà cái trả về bộ, 2 lá mới chọn trong các lá
  còn lại (`DealerLevers.FirstTwo`):
  - kết cục xì: đúng loại xì, đều trên mọi cặp lá có;
  - còn lại: cặp hạng đúng cờ đôi, không xì; chấm mỗi cặp bằng **xác suất nhà cái rút công bằng từ đó ra đúng kết cục**, cộng hai thế bàn
    có thể gặp khi tới lượt nhà cái (`DealerFacing`: mọi tụ còn mở ≥ 3 lá · còn tụ 2 lá); giữ các cặp ≥ ½ điểm cao nhất, chọn theo
    trọng số điểm × số cặp lá ⇒ bắt đầu ở chỗ chắc đạt mà không lặp một cặp. 17–20 điểm luôn ra hai lá đủ điểm (không gì đổi được nữa).
  - Mô hình chấm (`DealerOdds`) đi theo hạng, không cấp phát; test so nó với chính `DealerPlan` trên mọi cặp hạng × mọi kết cục × hai thế.
  - Không cặp nào đạt (bộ hết lá cần, vd. 3 lá A đã ra) ⇒ chia RNG; lệnh "đã áp, không đạt" + lý do.
- **Lúc lập kế hoạch**: `DealerTurns.All` liệt kê **mọi cách lượt nhà cái có thể đi** — chính `DealerPlan.Make`, hỏi từng lá, rẽ nhánh theo
  hạng (≤ 3 lá rút, ≤ 13³ cách), mỗi cách có trọng số rút công bằng (số nguyên trên mẫu chung n(n−1)(n−2), tổng = mẫu). `DealerLevers.DrawsFor`
  giữ cách ra đúng kết cục, chọn **theo trọng số** (= nhà cái công bằng, với điều kiện ra kết cục đó), lá cụ thể đều trong từng hạng; kế
  hoạch đặt lại đúng trên các lá đó (`DealerTurns.Lay`) ⇒ phát lại từ lá đã lưu như mọi ván.
  - **15–16 điểm chỉ đạt khi không còn tụ 2 lá** (luật §4.4: còn tụ chưa xét mà ≤ 16 thì phải rút tiếp) ⇒ không đạt thì lá RNG, lệnh
    ghi "không đạt" + lý do. Trang nói trước điều này.
  - **Mọi tụ đều xì lúc chia** (soát F2): nhà cái không có lượt, hai lá đầu là cả tay ⇒ chỉ chọn hai lá đạt thẳng (15–20 điểm, đúng cờ
    đôi); kết cục phải rút mới tới (Quắc, Ngũ Linh, 21) ⇒ lệnh **không dùng**, chia công bằng, lệnh chờ lần chia sau của bàn.
  - **Lệnh đã áp luôn có kết cục** (soát F3): đăng ký mở giữa lúc chia và lượt nhà cái, hoặc DB từ chối lần ghi của cần gạt lúc lập kế
    hoạch ⇒ nhà cái rút công bằng, lệnh ghi "không đạt" + lý do (ghi trong savepoint riêng: bị từ chối nữa thì để nguyên, ván vẫn đi).
- **Đời lệnh**: chờ (1) → đã áp (2: `round_id`, `applied_at`; `reached` ghi **một lần** — lúc chia với kết cục xì, lúc lập kế hoạch với kết cục
  còn lại) · huỷ (3: admin huỷ hoặc thay bằng lệnh mới). Mỗi bàn tối đa một lệnh chờ.

### 18.3 Auto thua

- Thanh % của game 422 (`game.result_control`, trang "Auto thua"). Lúc lập kế hoạch, ván **không có lệnh set**, có tụ còn mở: cuộn 0–99
  bằng RNG mật mã; trúng ⇒ trên cùng cây cách đi, chọn cách có `HouseNet` lớn nhất (luật `Settlement`, gồm phần thua x2 phải thu) trên tiền
  thật của ván; hoà ⇒ theo trọng số công bằng. **Không đụng lá người chơi, không đụng 2 lá đầu nhà cái** (Q22).
- Thứ tự: lệnh set > auto thua > RNG.

### 18.4 An toàn (CLAUDE.md §3, móng §5)

- **Cổng lab**: chỉ khi đăng ký đóng (`IdentityOptions.RegistrationClosed`); kho không có cấu hình (test cũ) ⇒ như hôm nay.
- Cần gạt đọc **trong** giao dịch chia / lập kế hoạch, sau khoá dòng bàn (mọi lệnh của bàn xếp hàng ở đó — rule 11, 18). `SAVEPOINT levers`:
  lỗi DB khi đọc / ghi cần gạt, hay lệnh sai luật ⇒ quay về savepoint, lá RNG, lệnh vẫn chờ (lúc chia) — **phanh hỏng thì không ép** (rule 16).
- Không đồng nào đi ở cần gạt; quyết toán, ký quỹ, sổ kép, khoá chống trùng, đối soát **không đổi** (tính lại từ lá đã lưu).
- `steered` chỉ **false → true**, chỉ ở lần chia / lập kế hoạch (V262 thắt trigger V260, vốn cho đổi hai chiều ở hai lần đó).
- Dây client không đổi: không lá nào lộ thêm (§8). Trang admin (superadmin) thấy lá của ván đang chạy — đúng vai, không phải người chơi.

### 18.5 Lược đồ

- **V262 `xihoanggia_steering`** (EF `20261106160000_XiHoangGiaSteering`):
  - `game.xidach_result_override`: `id` · `game_id` · `table_id` (khoá ngoại `game.xidach_table`) · `kind` (`HandKind`: 0 điểm, 1 quắc,
    3 ngũ linh, 4 xì dách, 5 xì bàng) · `points` (15–21, chỉ kind 0) · `pair` · `status` (1 chờ, 2 đã áp, 3 huỷ) · `created_by`, `note`,
    `created_at` · `round_id`, `applied_at` (có ⇔ status 2; **không khoá ngoại** — §9) · `reached` (chỉ khi status 2, ghi một lần) · `reason`.
    CHECK khớp `DealerTarget.Of`; chỉ mục duy nhất từng phần: một lệnh chờ mỗi bàn. Trigger chỉ-khẳng-định: 1 → 2 / 1 → 3, nội dung đã đặt
    bất biến, `reached` ghi một lần, xong là xong.
  - Trigger ván (`game.xidach_round_assert_update`, CREATE OR REPLACE): `steered` chỉ false → true ở 1 → 2 / 2 → 3; còn lại y V260.
  - `game.admin_set_xidach_result(gid, table, kind, points, pair, by, note) → jsonb`: SECURITY DEFINER, chủ `result_setter` (NOLOGIN, V104),
    chỉ `backoffice_app` chạy: bàn phải của game ⇒ huỷ lệnh chờ cũ của bàn ("Thay bằng lệnh mới."), chèn ⇒ `{"id"}`; không thì
    `{"refused": "table"}`. Hai lần đặt cùng lúc một bàn (soát F1): lần sau chờ dòng chờ của lần trước rồi thay nó — lần đặt sau cùng
    thắng, như đặt lần lượt. Chỉ mục duy nhất: một ván tối đa một lệnh đã áp (soát F4).
- **V263 `xihoanggia_admin_board`** (EF `20261106161000_XiHoangGiaAdminBoard`): `game.xidach_admin_table(gid) → jsonb`, chủ `admin_board_reader`,
  chỉ `backoffice_app` chạy (`backoffice_app` vẫn không đọc thẳng bảng ván).

### 18.6 Trang "Chỉnh cầu → Xì Hoàng Gia"

*(Bản 1 — đã thay bằng bản 2, §18.7.)*

- Dải đầu: công tắc 422, % auto thua (dẫn sang "Auto thua").
- **Mỗi bàn** (6 bàn chung + bàn solo đang có ván hay có lệnh): pha + đếm ngược (đồng hồ DB), người ngồi, ván đang chạy (lá nhà cái, các tụ:
  lá, điểm, dằn, tiền cược), lệnh chờ + "Huỷ", nút **"Đặt kết quả"** (kết cục, Cái Đôi, ghi chú).
- Người chơi thật của các ván đang chạy (số dư, lãi lỗ đời, IP — khuôn Sicbo).
- 20 lệnh gần nhất (chờ / đã áp — đạt hay không, lý do / huỷ), 60 ván đã quyết toán (bàn, lá nhà cái, nhà cái ±, "đã chỉnh: set | auto").
- `AutoLose.tsx`: thêm 422. Không có bảng lãi lỗ theo kỳ (chỉ Sicbo / Trên Dưới có; "Báo cáo & P&L" chung đã có số theo game).

### 18.7 Trang bản 2 (2026-11-11) — theo mẫu Sun Rồng bản 2

Chủ dự án (2026-11-11): *"trang chỉnh cầu hiện nhìn khá lộn xộn, khá đơn sơ, không được chuyên nghiệp … thiết kế lại mang chất riêng
của Xì Hoàng Gia, hiện đại xịn xò, animation, đẹp, đầy đủ thông tin, dễ nhìn dễ sử dụng; có thể dùng asset trong client game"*. Duyệt
kế hoạch cùng ngày. Thay bản 1 ở §18.6; cần gạt, luật lệnh và đường tiền **không đổi** (chỉ thêm hàm đọc).

**Bố cục** (`XiDach.tsx`, `xihoanggia.css`):

| Phần | Nội dung |
|---|---|
| Đầu trang | Logo game, dòng "Trực tiếp" theo đồng hồ DB; 7 số chính chạy mượt: công tắc, bàn có ván, người thật đang cược, tiền thật trên bàn, nhà cái hôm nay ±, lệnh chờ, auto thua % (chỉ hiện — chỉnh ở mục Auto thua). |
| Sảnh | Mỗi bàn một ô như sảnh game: bàn chung / bàn riêng, mức cược, vào bàn, vòng đếm ngược theo pha, ghế (người · khách ảo), tiền thật, cờ "lệnh chờ", "luôn chạy". Điện thoại: dải vuốt ngang. |
| Sân khấu | Bàn đang chọn trên **mặt bàn nỉ của client** (hai nửa ghép) trước nền phòng kho báu: khay bài nhà cái, ghế quanh vòng cung (bàn riêng: ba tụ Trái · Giữa · Phải), **mặt lá thật của game** bay vào rồi lật, huy hiệu XÌ BÀNG / XÌ DÁCH / NGŨ LINH / QUẮC hoặc khung điểm, chip cược và cửa phụ, "chống non" / "dằn" / "đang rút" (vòng sáng ghế tới lượt), kết quả từng tụ (mờ khi đã định nhưng nhà cái chưa xét, bật lên lúc kết quả), vòng sáng + quầng sáng ghế thắng, "Nhà cái ván này ±". Lá thứ 2 của nhà cái lúc người chơi rút gắn nhãn **ÚP** (admin thấy, người chơi chưa). Thanh 5 pha (cược · chia · rút / lượt từng tụ · nhà cái · kết quả), 4 số của ván, dòng "Ván vừa xong" mở ngăn chi tiết. |
| Đặt kết quả | Ô kết cục bằng chính huy hiệu của game (Xì Bàng, Xì Dách, Ngũ Linh, Quắc) + 15–21 điểm trong khung điểm; công tắc Cái Đôi (khoá với Xì Bàng / Xì Dách); gợi ý luật từng kết cục; lệnh chờ (vạch chạy) + "Huỷ lệnh". |
| 4 cửa | Tụ chính, Cái Đôi, Con Đôi, Đánh biên: tiền thật, số người, tỉ trọng, **nhà cái ± theo cửa** khi cửa đã có kết quả. |
| Người thật | Ván này · ván vừa xong · mọi bàn: ảnh đại diện game, nhãn, IP, số dư, bài từng tụ + kết quả, từng cửa đã cược (xanh thắng, đỏ thua, "→ người bị đánh biên"), kết quả ván (kể cả "thu thiếu" khi thua x2 mà ví không đủ), lãi lỗ trọn đời. |
| Hôm nay | Nhà cái ±, ván có người thật (+ ván chỉ khách, ván trống, huỷ hoàn), người chơi, tổng cược, thua x2 thu thêm, lệnh đạt / đã áp, ván auto thua; đường cộng dồn (rê / phím ←→); tiền cược theo cửa; **nhà cái kết thúc ở** (tần suất + nhà cái ± theo từng kết cục); bảng người chơi sắp xếp được. |
| Lịch sử | 60 ván có người thật gần nhất: dải cầu (màu theo nhà cái ±, viền vàng = bị chỉnh), lọc theo bàn / bị chỉnh / nhà cái thắng / thua; bảng cuộn trong khung. Bấm ⇒ **ngăn chi tiết**: mốc giờ, tiền, mặt bàn nỉ thu nhỏ (nhà cái + mọi tụ, khách ảo đánh dấu), 4 cửa, người thật, diễn biến rút / dằn, cần gạt (đạt / không đạt + lý do). |
| Nhật ký | 20 lệnh gần nhất: kết cục (huy hiệu), bàn, ván đã áp (mở được), trạng thái. |

**Không có ô "nhà cái nếu ra X"** (khác Sun Rồng / Kỳ Lân): lệnh áp ở **lần chia kế tiếp**, lúc đó chưa có lá người chơi; con số đó không
dùng ra quyết định được. Không có ô auto thua (chủ dự án 2026-11-08).

**Dữ liệu — V266 `V266_xihoanggia_admin_v2.sql`, EF `20261111100000_XiHoangGiaAdminVersion2`** (chỉ đọc, khuôn V294; lead có thể đóng dấu lại khi gộp):
- `game.xidach_admin_round_body(round_id)` và `game.xidach_admin_players(round_id)`: quyền người gọi, thuộc `admin_board_reader`, không
  ai được EXECUTE (chạy bên trong các hàm definer dưới đây).
- `game.xidach_admin_table` thay cùng chữ ký: mỗi bàn thêm giới hạn (vào bàn, cược tối đa, cửa phụ), `alwaysOn`, `seats` (người, thứ tự
  vào), `guestSeats` (khách, ví hiển thị), ván mới nhất qua thân chung (thêm `autoDrawAt`, `settledAt`, `voidedAt`, `order`), `last` =
  ván kết thúc (4 hoặc 6) ngay trước ván mới nhất của bàn + người thật của nó. Lịch sử = 60 ván **có tiền thật** đã quyết toán, đọc lùi
  theo khoá của vị thế (ván chỉ khách không đẩy ván người thật ra ngoài) + mức, số tụ khách. `bettors`, `orders` như V264.
- `game.xidach_admin_day(gid, since)`: ván kết thúc từ `since` — 🔴 đầu ngày nghiệp vụ do tiến trình admin tính bằng lịch (quy tắc 14),
  không tính trong SQL — có tiền thật: tổng, tiền theo cửa, lệnh đã áp / đạt, auto thua, ván chỉ khách / trống, người chơi (200), 1.000
  ván mới nhất cho đường cong và kết cục nhà cái. Ván huỷ hoàn tính riêng.
- `game.xidach_admin_round(gid, gn)`: thân ván + bàn + người thật + **diễn biến** (`xidach_move`: ai rút / dằn lúc nào); không có ⇒ NULL ⇒ 404.
- Quyền cột mới cho `admin_board_reader`: `xidach_table (entry, main_most, side_least, side_most, always_on)`, `xidach_seat (joined_at,
  idle_rounds)`, `xidach_guest (joined_at, wallet_shown)`, `xidach_move (round_id, player_id, kind, hand_no, made_at)` — không bao giờ
  `command_id`. EXECUTE `day` / `round` chỉ cho `backoffice_app`.
- `XiDachResultAdmin` tính bằng **chính luật game** (một bản luật): kết quả từng tụ = `Showdown.Of(tụ, nhà cái ở dealer_count lá)`, đôi
  (`Showdown.IsPair`), tiền trả từng cược và phần thua x2 (`Paytable`: tụ chính theo kết quả; Cái Đôi / Con Đôi / Đánh biên là cược đôi
  ăn 16 lần), mỗi cửa: tiền, số người, trả, thu thêm (null khi còn cược chờ); ngày: nhãn nhà cái, nhà cái ± từng ván, `outcomes` (xibang
  · xidach · ngulinh · quac · 15..21 · non). Endpoint mới: `GET …/422/xidach-day`, `GET …/422/xidach-round/{gn}`.

**Ảnh — `public/xidach/` (39 tệp, ~880 KB, `SOURCES.md` có nguồn + sha256 từng tệp)**, dựng bằng `tools/xidach_admin_art.py` từ đối tượng
git của repo client ở commit `b903f6eb` (chạy lại ra đúng các byte đó): logo, khay bài, huy hiệu, chữ Cái Đôi / Con Đôi / x2 / −x2,
khung điểm, vòng sáng, dòng chữ mặt bàn chép nguyên byte; 53 mặt lá (vá #29, `cards.plist`, 11 khung lưu xoay được xoay lại) ghép một tấm
13 × 5; 20 ảnh đại diện cắt theo `avatar.plist` (`avatar_` + |id mod 20| + 1, như game); mặt bàn (hai nửa) và nền phòng thu nhỏ, WebP.

**CSS** tiền tố `xh-` trong `xihoanggia.css`: `xidach.css` (bản 1) giữ nguyên vì Chắn và Poker AOF mượn lớp của nó; `xocdia.css` đã dùng
`xd-`; `index.css` có `.live` toàn cục (chip LIVE) — đã gặp và đổi tên. Chỉ CSS + SVG; giá trị động là biến CSS đặt qua CSSOM (CSP không
`unsafe-inline`); giảm chuyển động tắt hết hiệu ứng.

**Kiểm** (2026-11-11): solution build sạch; SPA `tsc` + `vite build` sạch. PostgreSQL thật, chỉ lớp chạm tới: `XiDachAdminBoardTests` (bài
mới: ván ba người — tụ, đôi, cửa, `last`, `seats`, ngày, kết cục 19, một ván theo số, diễn biến, ván không có ⇒ null; chạy bằng vai
`backoffice_app`), `AdminDefinerTests`, `LiveMigrationTests` (V266 nối sau V294), `XiDachResultAdminTests` — đều xanh; 5 bài lần đầu hết
giờ đọc vì cụm test 55433 đang bị phiên khác dùng nặng, chạy lại riêng xanh. Đột biến: bỏ dòng `OWNER TO admin_board_reader` của
`xidach_admin_day` ⇒ `AdminDefinerTests` đỏ; khôi phục ⇒ xanh. Chrome thật trên máy chủ giả chạy theo đồng hồ (Vite + Playwright,
1440 / 390 px, sáng / tối): 14/14 — 7 ô bàn, 4 cửa, mọi ảnh tải được, mặt lá từ tấm ghép, sân khấu qua 6 pha, đặt + huỷ lệnh, ngăn
chi tiết (Esc đóng), bàn riêng 3 tụ, không tràn ngang ở 390 px, giảm chuyển động 0 hiệu ứng chạy, không lỗi console.

**Thử (chủ dự án):** mở Chỉnh cầu → Xì Hoàng Gia; chọn một bàn có người ⇒ xem lá bay, kết quả bật; đặt một kết cục cho bàn ⇒ ô "Lệnh
chờ" vàng; vào game cược tụ chính ở bàn đó ⇒ ván kế: nhà cái đúng kết cục, nhật ký "Đạt"; bấm một ô cầu ⇒ ngăn chi tiết có diễn biến;
"Hôm nay" có đường cộng dồn và "Nhà cái kết thúc ở"; thử trên điện thoại và chế độ tối.

## 19. Giai đoạn 3 — bàn ảo, chat khách, Vinh danh ảo (bước K) — ĐÃ DUYỆT 2026-11-07 (Q23–Q29 theo đề xuất), ĐÃ LÀM

Q21 đã duyệt hướng: "khách nhận **bài thật** từ bộ bài của ván (đánh biên vào khách có nghĩa, trả bằng xu thật), tiền khách chỉ hiển thị".
Mục này là thiết kế cụ thể và các câu hỏi còn lại. Chưa viết mã nào cho tới khi chủ dự án duyệt (CLAUDE.md §6). Dấu migration từ
`20261106162000` (lead cấp).

### 19.1 Khác mọi bàn ảo đã có ở đâu — vì sao cần duyệt riêng
- Các bàn ảo hiện có (Baccarat, Sicbo, Aviator, Rồng Hổ…) để khách **chỉ hiển thị**: 0 dòng DB, 0 sổ cái. Đây là
  THIET-KE-BOT-CHUNG quy tắc 3: "Game có ghế: khách hoàn toàn ảo — 0 dòng DB/sổ cái". Khách "chung" ván thật nhưng không cầm lá
  riêng; kế hoạch của khách là hàm thuần của số ván, mỗi host tự vẽ.
- Xì Hoàng Gia rút dần từ **một** bộ 52 lá mỗi ván (Q18). Lá khách cầm **phải được ghi**, vì bốn lẽ:
  - lá sau phải rút đúng từ phần bài còn lại;
  - mọi host phải kể giống nhau;
  - nhà cái phải chơi với đủ các tay;
  - quyết toán đánh biên phải đọc được hai lá đầu của khách.

  ⇒ **Tay khách là dòng DB** (`xidach_hand`). Đây là **ngoại lệ có chủ đích** với vế "0 dòng DB" của quy tắc 3. Vế "0 sổ cái" giữ
  nguyên tuyệt đối. Duyệt K tức là duyệt ngoại lệ này (Q23). Sau khi duyệt, BOT-CHUNG thêm một dòng ghi ngoại lệ.
- Không có cách nào có "bài thật" mà không ghi:
  - lá rút từ một bộ riêng sẽ trùng lá thật trên bàn (hai lá A♠ cùng lúc);
  - lá không ghi thì mỗi host vẽ một kiểu.

### 19.2 Hai phương án

| | A — khách cầm bài thật (đề xuất, đúng Q21) | C — không khách ngồi ghế |
|---|---|---|
| Ghế | 1–3 khách ngồi bàn chung khi bàn có người thật | chỉ người thật |
| Bài | lá thật từ bộ của ván, ghi DB; nhà cái chơi với cả tay khách | — |
| Đánh biên vào khách | được, bằng xu thật, theo Con Đôi của khách | — |
| Chat, Vinh danh ảo | có (khuôn Baccarat) | có (chat từ tên đám đông "đứng xem") |
| Dòng DB thêm | ghế khách, cược hiển thị, tay và nước của khách | 0 |
| Sổ cái | 0 dòng cho khách | 0 |
| Công | 6 bước; chạm luật quyết toán thuần, kho ván, người lái, người kể | 3 bước |

### 19.3 Thiết kế A

**Ai ngồi, khi nào** (chỉ bàn chung; bàn solo không có khách)
- Khách chỉ ngồi khi bàn có ≥ 1 người thật ngồi. Khác Baccarat ở chỗ: mỗi ván có khách là một lần chia thật, có dòng DB, nên không chia
  cho bàn không ai xem. Người thật rời hết ⇒ khách rời trước ván sau.
- Số khách: 1–3, luôn chừa ≥ 1 ghế trống cho người mới (bàn 5 ghế, Q12). Số khách đổi theo giờ (`BotAudience.OfDay`).
- Thời gian ở lại do `CrowdNames` quyết: công dụng `Seats` của 422, `StayMinutes` 10 ≈ 9 ván. Tên dùng dòng
  `Crowd__Uses__422__Seats__*` trong compose, ship cùng lần với công tắc bàn ảo.
- Phần mã phải đổi để thêm 422 vào hệ tên đám đông:
  - thêm 422 vào `BotAudience.Peak`;
  - sửa `CrowdComposeTests`;
  - không cần migration.

  Lúc deploy, một phần tên của 427/501/506/507/508 bị xếp lại một lần (vì chỗ ngồi chia theo thứ tự gid).
- Người lái (giữ lease) xếp khách vào và cho khách rời ở đầu mỗi ván, ghi `game.xidach_guest` ⇒ mọi host đọc cùng một danh sách.

**Cược và ví hiển thị**
- Khách cược tụ chính trong pha 4, khoảng 85 % số ván. Mức cược 1–20 × mức bàn, làm tròn theo mức bàn.
- Lịch cược ghi một lần lúc mở ván, mỗi cược có giờ hiện riêng (2–12 s sau khi mở cược). Người kể chỉ cho thấy một cược khi tới giờ của
  nó (như mọi việc trong `XiDachTimeline`).
- Ví hiển thị rải log theo hạng bàn:

  | Hạng bàn | Ví hiển thị |
  |---|---|
  | 1K | 2–20 tr |
  | 100K | 50–500 tr |
  | 1M | 500 tr–5 tỷ |

  Ví cộng/trừ theo kết quả hiển thị. Ví xuống dưới 10 × mức bàn ⇒ khách rời bàn.
- Khách **không** cược cửa phụ và **không** đánh biên vào ai (Q27). Nhờ vậy "đánh biên vào mình" trên màn hình người chơi luôn là tiền
  thật.
- Cược hiển thị ghi vào `game.xidach_guest_bet`: không vị thế, không `xidach_bet`, không ký quỹ, không có cột nào sổ cái đọc.

**Bài thật**
- Lúc chia: tay khách (hand 0) vào `keys` cùng người thật, cùng thứ tự (theo id), rút đều từ cùng một bộ — y như có thêm một người.
- Pha 7 (25 s):
  - Não khách quyết rút/dằn chỉ từ **tay mình và số lá của người khác** (CLAUDE.md quy tắc 17): rút khi < 15; ở 15 rút với xác suất
    1/2; ≥ 16 thì dằn.
  - Nhịp 2–7 s mỗi quyết định. Còn 6 s mà tay vẫn < 16 thì tự rút như chống non.
  - Người lái ghi nước của khách vào `xidach_move` (mã lệnh `g…`), dưới khoá bàn, qua cùng hàm rút/dằn của người.
- Kế hoạch nhà cái: khách là tay như mọi tay (nhà cái thật cũng thấy khách) ⇒ `DealerPlan` gồm cả tay khách, và nhà cái xét khách theo
  cùng nhịp như xét người. Hệ quả: lá nhà cái rút phụ thuộc cả tay khách, đúng như khi có thêm người thật ngồi.
- Quyết toán: luật thuần nhận tay khách như một **tay không tiền** (chỉ có lá và số lá nhà cái để so, không có tụ chính).
  - Kết quả của khách chỉ để kể (đổi ví hiển thị), không vào tiền của ai.
  - Đánh biên vào khách trả theo Con Đôi của tay khách, như đánh biên vào người.
- Người thật ngồi xem mà không ai cược tiền thật, chỉ khách cược: xem Q25.
- Cần gạt của giai đoạn 2:
  - lá khách tính là lá đã ra, như lá người;
  - set kết quả và chiến lược nhà cái tính cả tay khách;
  - auto thua tính `HouseNet` bằng tiền thật: tay khách 0 đồng, riêng đánh biên vào khách thì có tiền.

**Chat và Vinh danh ảo** (khuôn `BaccaratBotChatter` / `BaccaratVirtualTop`)
- `XiDachBotChatter`: khách đang ngồi nói ở bàn của host mình (`chat-message` dạng "id:::text", kênh `/p-<bàn>`, vào lịch sử chat của
  bàn).
  - Trần 20 dòng/phút/host, burst 5; mỗi dòng ≤ 40 ký tự.
  - Loại câu: gọi lúc cược, phản ứng theo kết quả (non, quắc, xì bàng, ngũ linh…), câu vu vơ — lời viết riêng cho Xì Dách.
- `XiDachVirtualTop`: `getTopWinnersInfo` của 3966 trộn 20 người đua (`Racers`) với người thắng thật. Hàm thuần theo ngày và giờ;
  người đứng đầu 300 tr–1 tỷ, người thứ k ≈ người đầu × k^-1,2.
- Công tắc `XiDach:Bots:Enabled` / `ChatEnabled` / `ChatPerMinute` / `VirtualTopEnabled`: mặc định tắt, compose bật.

### 19.4 Lược đồ — V264 (dấu `20261106162000`, đóng dấu lại `20261106171000` sau Avenger)
- `game.xidach_guest` — khách đang ở bàn:
  - các cột `table_id`, `player_id` (→ `identity.player`; trigger khẳng định kind = 3), `joined_at`, `left_at`, `wallet_shown`
    (0 … 2^53−1);
  - mỗi khách chỉ ở một bàn một lúc (chỉ mục duy nhất);
  - mỗi bàn tối đa 3 khách đang ngồi.
- `game.xidach_guest_bet` — khoá chính `(round_id, player_id)`, cột `amount` (cược hiển thị), `shown_at`. Chỉ chèn được khi ván đang cược
  (trigger như của `xidach_bet`).
- 🔴 Ràng buộc "kind 3 không bao giờ có tiền ở Xì Hoàng Gia":
  - trigger trên `xidach_round_player` và `xidach_bet` từ chối `player_id` kind 3;
  - kho kiểm thêm: đích đánh biên chỉ là người đang ngồi hoặc khách của chính ván đó.
- `xidach_hand` / `xidach_move`: không đổi (đã có FK tới `identity.player`).
- Nén P7b (V261 dựng trên V291): tay khách không mang tiền; phải kiểm lại chuỗi nén vẫn đúng.
- Đối soát thêm hai phép:
  - tiền của ván không đổi khi bỏ tay khách đi;
  - đánh biên vào khách trả đúng theo đôi của khách.

### 19.5 An toàn
- 🔴 Lá úp: với mọi người thật, tay khách là "người khác" — mã lá không lên dây trước khi lật. Kiểm như bài `Two_players…`, có cả khách.
- 🔴 Tiền: 0 bút toán cho danh tính kind 3, giữ bằng ràng buộc + bài test + e2e "0 dòng sổ cho khách". Đánh biên vào khách giữ ký quỹ
  lúc cược và trả trong **một** giao dịch quyết toán như mọi ván.
- Phanh hỏng thì đóng: thiếu cấu hình tên, công tắc tắt, hay người lái khách gặp lỗi ⇒ bàn chạy như hôm nay, không có khách. Khách
  không bao giờ chặn ván của người thật.
- Tải: mỗi ván có khách thêm ≤ 3 tay, ≤ 15 nước, ≤ 3 cược hiển thị; có 6 bàn chung.

### 19.6 Câu hỏi cho chủ dự án (đề xuất ở cột giữa — trả lời "duyệt theo đề xuất" là đủ)

| # | Câu hỏi | Đề xuất | Lựa chọn khác |
|---|---|---|---|
| Q23 | Phương án | **A** — khách cầm bài thật; ngoại lệ vế "0 dòng DB" của BOT-CHUNG quy tắc 3 (vẫn 0 sổ cái) | C — không khách ngồi ghế, chỉ chat + Vinh danh ảo |
| Q24 | Khi nào khách ngồi | chỉ khi bàn có ≥ 1 người thật; 1–3 khách, chừa ≥ 1 ghế | luôn có khách, kể cả bàn trống |
| Q25 | Người thật ngồi xem, không cược | **vẫn chia** cho khách (bàn trông có người chơi); ván không tiền thật đóng mà không ghi giao dịch sổ | không chia (như hôm nay: ván trống); khách chỉ ngồi |
| Q26 | Tiền khách | cược 1–20 × mức bàn, ~85 % số ván; ví 2–20 tr / 50–500 tr / 500 tr–5 tỷ theo hạng bàn | số khác |
| Q27 | Cửa phụ, đánh biên của khách | **không** | khách cược cả Cái Đôi / Con Đôi (chỉ hiển thị) |
| Q28 | Não khách | rút < 15; ở 15 rút xác suất 1/2; ≥ 16 dằn; nhịp 2–7 s; 6 s cuối còn < 16 thì tự rút | ngưỡng khác |
| Q29 | Chat, Vinh danh ảo | như Baccarat: 20 dòng/phút/host, 20 người đua, người đầu 300 tr–1 tỷ | số khác |

### 19.7 Plan (sau khi duyệt) — mỗi bước: việc → verify (hiện vật) + đột biến
```
K1. Luật thuần: tay không tiền trong Settlement / DealerPlan / AutoLose / cần gạt; não khách.
    → verify: đánh biên vào khách trả theo đôi của khách; tiền ván không đổi khi thêm/bỏ tay khách; nhà cái chơi với cả khách;
      não chỉ nhận góc nhìn người chơi. Đột biến: tay khách lọt vào tiền; đánh biên đọc nhầm tay.
K2. V264 + kho ván: ghế khách, cược hiển thị, chia cho khách, nước của khách qua người lái, đánh biên vào khách, quyết toán
    (+ ván không tiền nếu Q25 chọn "vẫn chia").
    → verify trên PG thật: 0 bút toán kind 3; ràng buộc kind 3 chặn vị thế/cược (đột biến bỏ trigger ⇒ đỏ); ván có khách quyết toán
      khớp sổ; đánh biên vào khách trả đúng.
K3. Người lái + CrowdNames (422 vào BotAudience, Crowd:Uses:422).
    → verify: khách vào/ra đúng Q24; nhiều host đọc cùng một danh sách.
K4. Người kể: khách trong ps / psc / danh sách bàn, ví hiển thị, lá úp.
    → verify: bài gateway hai người + khách; mã lá khách không lên dây trước khi lật (đột biến lộ lá ⇒ đỏ).
K5. Chat + Vinh danh ảo (khuôn Baccarat).
    → verify: bài nhịp, trần dòng/phút, top thuần theo giờ.
K6. Client thật (e2e: bàn chung có khách, đánh biên vào khách, tiền khớp DB, 0 dòng sổ cho khách) + soát đối kháng 1 vòng (đường tiền)
    + hướng dẫn thử (§17) + bàn giao lead: dòng compose `XiDach__Bots__*` và `Crowd__Uses__422__*` ship cùng nhau; BOT-CHUNG thêm dòng
    ngoại lệ.
```

### 19.8 Đã làm — và chỗ khác thiết kế

- K1–K5 theo §19.3–19.4; tiến trình và kiểm ở `docs/NHAT-KY.md` (07/11). Migration:
  - V264 `20261106171000` — bảng khách, cược hiển thị, trigger "kind 3 không có tiền", bảng admin có khách;
  - V265 `20261106172000` — `ledger.compact_rounds` dựng từ V281, thêm `game.xidach_guest_bet`. Lead chốt: không CASCADE.
- **Khác thiết kế**:
  - Không thêm 422 vào `BotAudience.Peak`: khách dùng công dụng `Seats`, không cần đường cong khán giả. Số khách theo giờ và tỉ lệ ngày của Vinh danh ảo lấy `BotAudience.OfDay`. Không còn tên nào của game khác bị xếp lại vì đường cong.
  - Kế hoạch khách được hỏi **bên trong giao dịch mở ván**, dưới khoá bàn, chỉ khi ván thật sự mở — không đọc thừa mỗi nhịp, và lập trên trạng thái mới nhất.
  - Bàn không còn người không mở ván mới, nên khách được dọn ở nhịp dọn của người lái (`EndIdleGuestsAsync`).
  - Khách nhường ghế ngay khi một người vào bàn đã đầy, nếu khách đó không có cược trong ván đang chạy.
  - Cược khách là tụ chính, chọn trong 1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20 × mức bàn (cách người hay bấm), không vượt ví hiển thị.
  - Chat chỉ có chữ, không mặt cười (chưa đọc được bộ mặt cười của 3966).

### 19.9 Hướng dẫn thử cho chủ dự án

Sau deploy (dòng compose `XiDach__Bots__*` và `Crowd__Uses__422__*` ship cùng nhau). Công tắc 422 mở. Kho tên đám đông đã có (`create-crowd`).

1. **Vào bàn chung** (không phải bàn solo) bằng một tài khoản.
   - Trong 1–2 ván đầu: 1–3 khách ngồi cùng, luôn còn ít nhất 1 ghế trống.
   - Khách có tên người, có ví (tầng 1K: 2–20 tr; tầng 100K: 50–500 tr; tầng 1M: 500 tr–5 tỷ).
2. **Pha cược**:
   - Khách đặt cược tụ chính ở khoảng 85 % số ván, mỗi người hiện vào một lúc khác nhau (2–12 s); ví khách giảm đúng số cược.
   - Đánh biên vào một khách đã hiện cược: được nhận. Vào khách chưa hiện cược: client không cho, server cũng từ chối.
3. **Pha rút**:
   - Bài khách úp như của người khác; khách tự rút hoặc dằn sau 2–7 s mỗi lần.
   - Khách dưới 15 luôn rút, 15 thì có lúc rút, từ 16 dằn.
4. **Nhà cái**:
   - Nhà cái xét cả tay khách (tay khách 3 lá trở lên được xét riêng như tay người).
   - Bài khách lật đúng lúc tay đó được xét.
5. **Kết thúc**:
   - Ví khách cộng/trừ theo kết quả hiển thị.
   - **Tiền của mình chỉ đổi theo cược của mình** (kể cả đánh biên vào khách: thắng ăn 15 lần khi hai lá đầu của khách là đôi).
6. **Chat**:
   - Thỉnh thoảng khách nói một câu khi cược hiện, khi thắng/thua, hoặc câu vu vơ; không quá ~20 câu/phút.
   - Bảng Vinh danh (top thắng ngày) có thêm tên ảo, người đứng đầu tới cuối ngày khoảng 300 tr–1 tỷ.
7. **Ngồi xem không cược** — khách vẫn được chia và chơi (Q25):
   - ván đó không có giao dịch sổ;
   - mình bị mời ra sau 5 ván không cược như trước.
8. **Rời bàn** (mọi người thật rời): khách rời trong vài giây.
9. **Trang admin "Chỉnh cầu → Xì Hoàng Gia"**:
   - Mỗi bàn ghi số khách ảo; tay khách có nhãn "khách ảo" và cược "(hiển thị)".
   - Tiền thật (vị thế, người cược) chỉ có người thật.
   - Đặt kết quả: nhà cái chơi với cả tay khách.

**Tắt**: `XiDach__Bots__Enabled: "false"` trong compose; khách rời ở ván kế tiếp hoặc ở nhịp dọn.
