# Thiết kế — Xì Tố (gid 7)

Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-10-28** (chủ dự án: "bám theo ảnh luật của client, còn lại chốt theo
luật dân gian", duyệt các đề xuất — §8): luật Xì Tố cho server, cách cắm vào khung bàn bài (mô hình tiền **ví bàn**, như Liêng) và
kế hoạch từng bước của làn `game/xito`. Hợp đồng dây: `HOP-DONG-XI-TO.md`. Khung:
`THIET-KE-P6.md`, `THIET-KE-VI-BAN.md`; mẫu gần nhất: `THIET-KE-LIENG.md`.

**Mục lục.** 1 Phạm vi · 2 Sự thật nền · 3 Luật — đề xuất, chờ chốt · 4 Cắm vào khung · 5 Đường tiền · 6 Việc cho lead (HANDOFF)
· 7 Kế hoạch từng bước · 8 Câu hỏi cho chủ dự án.

---

## 1. Phạm vi

| Phần | Bản đầu | Trạng thái (2026-10-29) |
|---|---|---|
| Luật thuần `Games.XiTo` (bộ 32 lá, chấm & so 5 lá, bài ngửa → người tố trước, lật bài tẩy, 4 vòng cược, nồi phụ, phế, máy đánh hộ, bản chép ván) | ✅ | ✅ `9f41cd2` — 39 test (201.376 bộ 5 lá, 100.000 ván), đột biến 10/10; `tools/xito-diff` (`b3cca8d`): nhãn `getMark` của client = `Hand.Label` trên cả 201.376 bộ |
| Lớp cắm `Platform.GameHost/Games/XiTo` + khung dây `Platform.Protocol/XiTo` + migration | ✅ | ✅ `a215a52` — V120 (ban đầu V100 rồi V110; lead cấp dải V120–V129); khung vàng hai bộ mã + một ván qua mối nối + quét bàn qua `TableActor` với bất-can-thiệp (40 test); kiến trúc 51/51; PostgreSQL thật 2026-10-29: `XiToOnPostgresTests` 1/1, bài dùng chung 69/69 |
| Can thiệp admin (bias chia + set bài một ván) qua `ISteerableDeal` | ✅ | ✅ sức bài = khoá so 5 lá (chính xác); `straight_flush`, `four_of_a_kind`; tên game 7 ở trang admin |
| Bot Xì Tố | ❌ | ✅ làm sau, 2026-11-02: `THIET-KE-BOT-GAME-BAI.md` §5.7 (nhánh `game/xito-bots`, V121) |
| Lịch sử chơi (popup hồ sơ) ván mô hình 2 | ❌ | khung để sau cho cả Liêng (`THIET-KE-VI-BAN.md` §11 Q-F) |

## 2. Sự thật nền

- **Không có luật Xì Tố cũ** trong `_ke-thua/CardGame-rules` (chỉ `BaCay`, `Cards/Card.cs`, `Lieng`, `MauBinh`, `TienLen`; `grep`
  "xito/xì tố/poker" chỉ thấy một dòng chú thích ở `Cards/Card.cs:6`). Nguồn luật duy nhất: **ảnh luật `lc_xito.png`** và **mã
  client** (`HOP-DONG-XI-TO.md`).
- Client không so bài, không tính tiền (trừ tiền sàn lúc chia): ai thắng, ai tố trước, nồi, phế là server quyết.
- Mọi thứ không chạm luật đã có ở khung (tag `p6-framework-2`, đã ở `main`): ví bàn T1–T4, `699`, `204/5/800/698`, sảnh
  `300/315/316/307`, giữ ghế, nối lại, đồng hồ, kể chuyện ba loại lời, cần gạt chia bài.

## 3. Luật — đã chốt

Cột "Nguồn": IMG = ảnh luật, mã client theo `HOP-DONG-XI-TO.md`. Thứ bậc nguồn (chủ dự án 2026-10-28): **ảnh luật client** trước;
chỗ ảnh không nói ⇒ **luật dân gian**; chỗ dân gian không có (chỉ có ở bản chơi trên mạng: hết giờ, máy đánh hộ, phế) ⇒ đề xuất của
làn, đã duyệt. "Luật dân gian" ở đây là hiểu biết của làn về cách chơi Xì Tố phổ biến — **không tra được web** lúc chốt (công cụ tìm
kiếm lỗi), chỗ nào dựa vào nó thì ghi rõ ở cột Nguồn.

| # | Chủ đề | Đề xuất | Nguồn / lý do |
|---|---|---|---|
| X1 | Bộ bài, ghế | **32 lá 7…A**; bàn **5 ghế**; 2–5 người một ván; mỗi người 5 lá | IMG; client chỉ có bàn 5 (ACT:97) |
| X2 | Thứ tự chất | **♠ > ♥ > ♦ > ♣** (khác Liêng ♦ > ♥ > ♣ > ♠) | IMG "Về phần chất sẽ từ ♠ > ♥ > ♦ > ♣"; chỉ dùng khi số bằng nhau |
| X3 | Thứ hạng bộ | **Thùng phá sảnh > Tứ quý > Cù lũ > Thùng > Sảnh > Xám > Thú > Đôi > Mậu thầu**; "TPS Thượng" (Sảnh Rồng 10-J-Q-K-A đồng chất) chỉ là **nhãn** `rh 9` của TPS cao nhất | IMG + `rankToText` (XFS:162-166) cùng thứ tự — giữ Cù lũ > Thùng dù bộ 32 lá Thùng hiếm hơn |
| X4 | Sảnh có A thấp (A-7-8-9-10)? | **Không**: sảnh thấp nhất 7-8-9-10-J, cao nhất 10-J-Q-K-A | IMG không nói (chỉ "A cao nhất, 7 thấp nhất"); dân gian: A chỉ đứng đầu sảnh; `getMark` client cũng không bao giờ gọi A-7-8-9-10 là sảnh (A thấp chỉ kiểu A-2-3-4-5, ACL:101-111) |
| X5 | So hai tay cùng bộ | so **số** theo thứ tự quan trọng (nhóm lớn trước: tứ/xám/đôi cao, rồi đôi thấp, rồi lá lẻ từ cao xuống; sảnh/thùng/mậu thầu: từ lá cao xuống); số **bằng hết** ⇒ so **chất của lá quan trọng nhất** (lá cao nhất của nhóm chính). **Không bao giờ hoà** (hai người không thể giữ cùng một lá) | IMG: "Chỉ sử dụng phần chất để so sánh khi mà phần số … giống nhau"; cách chọn "lá quan trọng nhất" là đề xuất |
| X6 | Lật bài tẩy | sau chia 2 lá, mỗi ghế chọn **1 lá lật** trong 10 s (`805`); server lật **đồng loạt** bằng **một** `802` khi mọi ghế đã chọn hoặc hết giờ; **hết giờ ⇒ máy lật lá THẤP hơn** (giữ lá cao làm tẩy). Hệ quả **đã chấp nhận** (soát đối kháng 2026-10-29, chốt theo đề xuất): `802` đi ngay khi mọi ghế đã chọn, còn không thì chờ hết giờ ⇒ ghế đã chọn suy ra ghế kia để máy lật, tức tẩy của ghế đó **lớn hơn** lá ngửa; ghế hết giờ ở pha này gần như luôn là ghế vắng (máy xem/úp hộ nó suốt ván) nên thông tin này gần như vô dụng. Muốn bịt thì: máy chọn ngẫu nhiên (đổi luật + bản chép ván), hoặc luôn chờ hết giờ mới gửi `802` (ván nào cũng chậm) | client (XFS:399-410, 670-736); dân gian: mỗi người tự chọn lá ngửa, lật cùng lúc; hết giờ là chuyện bản trên mạng ⇒ đề xuất đã duyệt |
| X7 | Ai tố trước mỗi vòng | ghế có **bài ngửa mạnh nhất** trong các ghế còn cược được (vòng 1: một lá — số rồi chất; vòng 2–4: tứ/xám/thú/đôi trên bài ngửa, rồi lá cao, rồi chất); sau đó theo thứ tự ghế | dân gian ("bài ngửa lớn nhất nói trước"); client không quyết, chỉ vẽ `tP` |
| X8 | Tiền sàn | mỗi ghế được chia đặt **đúng mức cược**; tiền sàn **là cược vòng 1** (vòng 1 mở với mức = `b`, XEM được). Đây là bản Sunwin `CappedFourStreets` (gid 7). Bản Hitclub/Go88 `UncappedThreeStreets` (mã chuẩn 2007) **tố từ lá thứ ba**: lá thứ ba chia cùng bước lật tẩy, tiền sàn vào nồi, ba vòng: [`cong/SO-LUAT-NHOM-A.md`](cong/SO-LUAT-NHOM-A.md) §16.1 | client (XFS:61-66, BBG:1017) |
| X9 | Tố | mỗi vòng tố lại **không giới hạn số lần**. Phần **tố thêm** (`808.b`, trên mức theo) hợp lệ khi: **từ 1 × tới 20 × mức cược bàn**, không vượt **trần** = min(chip mình sau khi theo, chip-sau-khi-theo lớn nhất của ghế khác chưa úp) — **hoặc đúng bằng trần** (**tố tất**, không chịu giới hạn 20 ×). Trần < mức cược ⇒ chỉ tố được đúng trần. Ngoài khoảng ⇒ "Mức tố không hợp lệ." Trong khoảng, phần tố thêm là **số nguyên bất kỳ** (vd. 150 ở bàn 100) — như Liêng; client chỉ gửi bội số mức cược (soát 2026-10-29: giữ, chốt theo đề xuất). Bản 2007 **không có trần 20 ×** (`XiToRuleSet.MostRaiseStakes` null; §16.1 của sổ so luật) | IMG "Số tiền tố thêm giới hạn từ 1-20 lần tiền cược của bàn" + "Tố tất cả (All IN)" là quyền riêng; trần = popup client (RP:154-160). Client **không** có giới hạn 20 × ⇒ **vá thanh trượt cho gid 7** (§7 bước 3b) |
| X10 | Tất tay | ở **mọi** vòng; theo/tố hết chip ⇒ `pS 5`, không hành động nữa, vẫn tranh phần mình đã đặt | IMG không giới hạn vòng; client không chặn theo vòng |
| X11 | Không còn ai cược được mà còn lá chưa chia (mọi ghế, hoặc mọi ghế trừ một, đã tất tay) | **chia nốt và so bài ngay**: `804` mang đủ 5 lá các ghế so bài (client dựng lại hàng bài từ `cs`, XFS:98-160) | dân gian: chia nốt rồi lật; hiện một lần bằng `804` cho ít khung (đề xuất đã duyệt) |
| X12 | Úp hết còn một | ghế đó lấy mọi nồi nó tranh, **không lật** | như Liêng |
| X13 | Nồi phụ, phế | như Liêng: cắt cược ở mỗi mức một ghế còn lại dừng; nồi về tay mạnh nhất trong người tranh; tiền ghế úp ở lại nồi; **phế 2 % (200 phần vạn) từng nồi trên phần người thắng lấy từ người khác**, làm tròn xuống, dư ở lại người thắng; nồi chỉ một người tranh về lại người đó, và chỉ chịu phế trên phần **tiền của ghế đã úp** nằm trong nó (lần tố không ai theo, không ai úp trong mức đó ⇒ không phế; vd. C tất tay 1.000 ở vòng 1, A tố 500 B theo, vòng 3 A tố 1.000 B úp ⇒ nồi trên mức 1.000 chỉ A tranh, giữ 500 của B ⇒ phế 10) — đúng như mã (`Settlement.Settle`) và Liêng M3; soát đối kháng 2026-10-29 sửa câu chữ, mã không đổi | `THIET-KE-LIENG.md` §3 M3 |
| X14 | Thông số bàn | như Liêng: **15 mức** (100 … 10 tr); mua chip `mMBI` **10 ×**, `MMBI` **100 ×** mức cược; `tfeg` 7 s; `800.T` 15 s; `315.tfb` 15 s; chip < tiền sàn ⇒ giữ chỗ 30 s rồi mời ra (khung) | `THIET-KE-VI-BAN.md` C5, Q-D |
| X15 | Hết giờ lượt / rớt mạng | máy: **Xem** nếu đủ mức vòng, không thì **Úp**; ghế được chia giữ tới hết ván, không rời giữa ván | như Liêng L5, L6 |
| X16 | Lời từ chối | 7 câu `HOP-DONG-XI-TO.md` §8 | văn phong các câu Liêng đã duyệt |
| X17 | Bài đích danh cho "set bài một ván" | `straight_flush` ("Thùng phá sảnh"), `four_of_a_kind` ("Tứ quý") | `THIET-KE-CAN-THIEP-GAME-BAI.md` §5 |

## 4. Cắm vào khung

Chỉ **thêm** tệp của game; mỗi tệp dùng chung chỉ thêm dòng Xì Tố (như Liêng/Phỏm). 🔴 Không sửa `TableGame.cs`, `RoomGateway.cs`,
`TableStoreContract.cs`.

| Tệp | Nội dung |
|---|---|
| `src/Games.XiTo/` (mới) | `Card` (32 lá, mã client `(mặt − 1) × 4 + chất`, MBC:46-52), `Hand` (chấm & so 5 lá, nhãn `rh`), `Showing` (bài ngửa ⇒ người tố trước), `Deal` (xáo 32 lá, 5 lá/ghế lúc chia — lá 3–5 nằm trong trạng thái, **không** lộ trước vòng của nó), `Round` (pha lật tẩy, 4 vòng, máy đánh hộ — giá trị bất biến, lời từ chối là giá trị), `Settlement`, `RoundView`, `XiToRoundTranscript` |
| `src/Platform.Protocol/XiTo/` (mới) | `XiToWire` (mã lệnh, hằng client), `XiToFrames` (`801`, `802`, `803` hai dạng, `804`, `202`) |
| `src/Platform.GameHost/Games/XiTo/` (mới) | `XiToGame` (`ITableGame` + `ISteerableDeal`: gid 7, ghế {5}, 15 mức, ≥ 2 người, `ReadyThenCountdown(800, 15 s)`, phế 200, `tfeg` 7 s, `EveryTable`, `BuyInRules(10, 100)`, `RoomCommands` {805, 808, 809, 810, 811}, `HoldFor` ném `NotSupportedException`), `XiToRound` (`ITableRound`), `XiToFrameTypes` (khung ghế chỉ dựng từ `RoundView`; khung cả bàn chỉ dựng từ sự kiện của luật), `XiToClock`, `XiToWords` |
| `CardTableHosting.cs` | một dòng `AddSingleton<ITableGame, XiToGame>()` |
| `Sql/V120_xito.sql` + migration EF | `game_switch(7)` **đóng**, `card_game(7, money_model 2)` — y khuôn `V060_lieng.sql`; dải **V120–V129** (lead cấp 2026-10-29; V110–V119 của Poker), mốc EF `20261029000000` |
| `Dockerfile`, `Platform.slnx`, `LiveMigrationTests` | dòng `COPY`/dự án/đăng ký V120 (bài học: hai làn quên `COPY` — chạy `tools/test_service_tags.py`) |
| Admin `Games.tsx`, `CardDeal.tsx` | tên game 7, hai bài đích danh |
| Client (repo riêng `Client/`): `poker/_restored_scripts/r000/AlonePokerRaisePopup.ts` | X9: khi màn bàn là Xì Tố (`gameID == 7`), thanh trượt tố chỉ có các nấc `b … 20b` và **nấc cuối = trần** (tố tất); Liêng, Poker không đổi. Ghi `docs/VA-CLIENT.md`, build lại bằng quy trình phát hành client |

Từ bước X2 (2026-12-15) `XiToGame` và `XiToBotGame` nhận mã chuẩn của bản: mọi host đăng ký cả 7 và 2007 (bản Hitclub/Go88 không trần
tố, tố từ lá thứ ba; V607 đóng, `card_game(2007, money_model 2)`); luật, phế, trần tố bot đọc và phát lại admin theo `XiToVariants`
([`cong/SO-LUAT-NHOM-A.md`](cong/SO-LUAT-NHOM-A.md) §16.1). Ở bản 2007, `803` mở vòng đầu (lá thứ ba) không có `fP`.

**Đồng hồ** (`XiToClock`; [ĐO] ở cockpit rồi chỉnh): chọn lá lật = đồng hồ **cả bàn** 1,5 s hoạt cảnh + 10 s + 1 s = **12,5 s** ⇒
hết thì máy lật hộ mọi ghế chưa chọn trong **một** bước (`MachineMoveFor` + `MachineMovesAlsoFor`, sửa đổi 4 của mối nối); lượt =
20 s + 1 s = **21 s**, lượt đầu của vòng 2–4 thêm hoạt cảnh lá mới ⇒ **22 s**; pha kết quả `tfeg` + 1,5 s = **8,5 s**. Không bao giờ
đi trước thanh của client.

**Kể chuyện** (sự kiện của luật → khung, một–một): chia ⇒ `801` riêng từng ghế (`Narration.Private`, từ `RoundView`) + `801 cs []`
cho ghế không được chia (`Narration.Undealt`); chọn lá ⇒ không khung (trang người chọn tự đóng popup); lật đồng loạt ⇒ `802`
công khai; một nước cược ⇒ `803` không `ps`; hết vòng ⇒ `803` có `ps` + `pots`; kết ván ⇒ `804` từ `RoundEnd.Result` sau `COMMIT`.
Nước khép ván không có `803` riêng: `804.fP` kể nó. `202 re 1` = `ITableRound.ViewOf`; `202` người xem = `ITableGame.Snapshot`
(vẽ "như lúc chia", `HOP-DONG-XI-TO.md` §3.2).

## 5. Đường tiền

**Không có mã tiền mới**: mua chip, chia, kết ván, huỷ, trả chip là T1–T4 của khung (`THIET-KE-VI-BAN.md` §3) — đã soát hai vòng,
đã chạy ở Liêng. Trong ván không đồng nào di chuyển; cược bốn vòng nằm trong trạng thái ván (RAM của actor), trần mỗi ghế = chip lúc
chia (`DealRequest.Chips`). Game chỉ nói **kết cục**: ròng và phế từng ghế, gốc phế (`Collected` = Σ phần người thắng lấy từ người
khác), bản chép ván.

Bất biến luật thuần phải giữ (khung còn kiểm lại trước khi gửi quyết toán, kho kiểm lần nữa dưới khoá):

- Σ ròng + phế = 0; ròng ≥ −chip lúc chia; chip sau ≥ 0; Σ nồi = Σ cược mọi vòng.
- 0 ≤ phế từng nồi = ⌊phần lấy từ người khác × 200 / 10.000⌋; Σ phế ≤ ⌊`Collected` × 200 / 10.000⌋; `Collected` ≤ Σ chip − chip
  nhỏ nhất.
- Người lấy nồi là tay mạnh nhất trong người tranh nồi đó; ghế úp không bao giờ có tên trong nồi nào.

## 6. Việc cho lead (HANDOFF — làn không tự sửa)

| # | Việc | Vì sao |
|---|---|---|
| H1 | Mối nối 2 sửa đổi 5 (tuỳ chọn): `ITableGame.Snapshot` nhận **góc nhìn công khai** của ván đang chạy (lá ngửa, `cb`, `mb`, nồi) | người xem vào giữa ván thấy lá ngửa đầu của mỗi ghế còn úp tới `804` (`HOP-DONG-XI-TO.md` §3.2); Liêng đã nêu cùng chỗ. Bản đầu sống được không cần |
| H2 | ~~Các con số dùng chung đặt lúc gộp~~ — **xong lúc gộp** (lead, 2026-10-29, `merge/xito` `1dfaf7c`): trên `main` đã có Poker, Lô Đề, Baccarat ⇒ công tắc **17**, `card_game` `"1:1,2:1,4:1,5:2,6:2,7:2,8:1"`; `XiTo` (`20261029000000`) đứng giữa `RongHoCompaction` và `CardBotRecovery` ở cả 4 danh sách của `LiveMigrationTests` | lead đặt một lần cho cả cây khi gộp (như `87ab4d1`). Trên prod V096/V140 đã chạy trước mốc nhỏ hơn này: migrator lấy `GetPendingMigrationsAsync` (mọi mốc chưa có trong lịch sử, `Platform.Migrator/Program.cs:41`) nên vẫn chạy nó. Các bài từng lấy gid 7 làm "game không có" (`GameSwitchTests`, `CardTableSchemaTests`, `CardTableSeatTests`) làn đã chuyển sang gid 3 — chạy trên PostgreSQL thật mới lộ (`2f6595d`) |
| H3 | ~~`HistoryRounds.ServiceOf` thiếu `2` và `5`~~ — **xong** (lead, `7aefb3a`); bài tên game của lịch sử thêm ca `7` lúc gộp (`4ed883e`) | `7 => "Xì Tố"` làn đã tự thêm theo lời lead (2026-10-29, `textclient.ts:243` `xito_name`) |
| H4 | ~~`CardBotSettingsTests` cố định `[1, 2, 4, 5, 8]`~~ — **không cần sửa** (phiên bot, 2026-10-29) | `V094` chỉ gieo `card_bot_settings` một lần; game thêm sau chỉ có dòng khi lưu ở trang admin, lúc đọc trang admin không tự thêm |
| H5 | ~~Dải migration~~ — **xong**: V110–V119 là của Poker; lead cấp **V120–V129** cho Xì Tố (`THIET-KE-POKER.md` F3, 2026-10-29) | làn đã đổi: tên tệp `V120_xito.sql`, `EmbeddedSql.Read` trong `20261029000000_XiTo.cs`, chú thích các bài, tài liệu. Mốc EF `20261029000000` giữ nguyên (EF chạy mọi mốc còn thiếu, kể cả mốc nhỏ hơn V096/V140 đã chạy) |

## 7. Kế hoạch từng bước

Mỗi bước: việc → **verify** bằng hiện vật + **đột biến** chứng minh chốt kiểm kêu (chỉ ở mã mới chạm tiền / lá úp — tối đa ~12,
`CLAUDE.md` §4, chi phí test đã chốt). Test DB trên `C:\pg-test` (cổng 55433, chuỗi kết nối qua biến môi trường, không vào repo).
Agent chạy test **vùng của mình**, không chạy trọn bộ.

1. **Luật thuần `Games.XiTo` + `Games.XiTo.Tests`** → verify: `HandTests` duyệt **cả C(32,5) = 201.376 bộ 5 lá** — thứ tự toàn phần,
   0 cặp hoà, số bộ mỗi hạng khớp số tính tay cho bộ 32 lá (vd. tứ quý 8 × 28 = 224); `ShowingTests` (người tố trước, 1–4 lá);
   `RoundTests` (lật tẩy, 4 vòng, khoảng tố trùng trần popup, máy đánh hộ, mọi lời từ chối không đổi gì); `RoundPropertyTests`
   **100.000 ván 2–5 ghế** với mọi bất biến §5 + "tẩy và lá chưa tới vòng không bao giờ có trong sự kiện công khai" + bản chép phát
   lại ra đúng kết quả, mã hoá–giải mã đúng từng byte. Đột biến (8): phế trên cả nồi · cắt nồi phụ sai mức · ghế úp vẫn tranh nồi ·
   đổi Cù lũ ↔ Thùng · đảo thứ tự chất · cho A-7-8-9-10 là sảnh · lộ tẩy trong sự kiện `802`/`803` · người tố trước lấy ghế đầu.
2. **Máy đối chiếu nhãn `tools/xito-diff`** (như `tools/lieng-diff`): chạy `getMark` của client (ACL, nguyên văn) và nhãn server trên
   cả 201.376 bộ → verify: bảng lệch có số; mỗi lệch phải truy về một lỗi client đã ghi (`HOP-DONG-XI-TO.md` §9.2) hoặc thành câu
   hỏi — không im lặng chọn. Tự kiểm: sửa một nhánh `Hand` ⇒ bảng lệch đổi.
3. **Khung dây `Platform.Protocol/XiTo`** → verify: `XiToFramesTests` khung vàng **hai bộ mã** (MessagePack, JSON) viết tay từng chữ
   cho `801`, `802` (có/không `tP`), `803` (trong vòng / hết vòng), `804`, `202` (chờ / xem / nối lại lúc chọn lá / nối lại giữa
   vòng). Đột biến (3): `fc` → `FC` · `802.cs` thành mảng · `803.ps.cs` chỉ lá mới.
3b. **Vá thanh trượt tố của client cho gid 7** (X9, §4) ở nguồn `Client/`, ghi `docs/VA-CLIENT.md` → verify: build lại bằng quy trình
   tái lập được; cockpit đọc các nấc của thanh trượt ở bàn Xì Tố (≤ 20b rồi trần) và ở bàn Liêng (không đổi). Phát hành client
   cùng lần deploy của bước 7.
4. **Lớp cắm + migration + dòng dùng chung** (§4) → verify: `XiToGameTests` (khung vàng qua lớp cắm); `XiToTableRunTests` quét
   ~100 bàn qua `TableActor` thật — **bộ soi bất-can-thiệp**: đổi tẩy của ghế khác / lá chưa tới vòng của bất kỳ ai ⇒ mọi khung tới
   X giống từng byte cho tới lúc lá đó công khai; `XiToPlugInTests` (kiến trúc: tệp ván không đọc tay bài, khung ghế chỉ từ
   `RoundView`); `XiToOnPostgresTests` trên **PostgreSQL thật**: mua chip/nạp, ~20 ván (có tất tay + nồi phụ), rời bàn trả chip,
   đối soát sổ cái 0 lệch, `COUNT` giao dịch đúng số, không đồng nào sinh/mất; `dotnet build` cả solution; `python -B
   tools/test_service_tags.py`. Đột biến (3): V120 `money_model 1` ⇒ đỏ · gửi tẩy ghế khác trong `803` ⇒ quét đỏ · `804.cs` cho
   ghế đã úp ⇒ đỏ.
5. **Soát đối kháng 1 vòng** (agent chỉ-đọc) trên `Settlement`, `Round` và kể chuyện của lớp cắm — chỉ đường tiền và lá úp; vòng 2
   chỉ khi vòng 1 có lỗi cao, chỉ đọc bản sửa.
6. **Ghi sổ**: `NHAT-KY.md` (việc, tệp, cạm bẫy, đột biến đã làm), thuật ngữ mới vào bảng cuối `CLAUDE.md` (tẩy `HoleCard`, lá ngửa
   `UpCard`, vòng `Street`, lật bài tẩy `Reveal`, người tố trước `Opener`…), `README.md`; commit tiếng Anh; push `game/xito`.
7. **Gộp + deploy lab** (lead gộp; deploy `tools/vps.sh deploy --without-staging` theo lệnh chủ dự án) → verify: `/health/version`
   đúng commit, migrator chạy V120, công tắc 7 **đóng**; mở công tắc cho phiên thử; lái **cockpit** (thêm gid 7) hai ghế qua X1–X7
   (`HOP-DONG-XI-TO.md` §10), đo các mốc [ĐO] và chỉnh `XiToClock` nếu cần; `e2e/cockpit/verify.sh 7` sổ cái 0 lệch; log 0 Error.
   Chủ dự án thử tay rồi quyết mở hẳn.

## 8. Đã chốt (chủ dự án 2026-10-28)

Câu trả lời: "Cứ bám theo ảnh luật của client, còn lại chốt theo luật dân gian. Và duyệt theo các yêu cầu đề xuất của bạn."

| # | Câu hỏi | Chốt |
|---|---|---|
| 1 | X2 thứ tự chất | ♠ > ♥ > ♦ > ♣ (ảnh luật) |
| 2 | X4 A-7-8-9-10 | không là sảnh (ảnh không nói ⇒ dân gian) |
| 3 | X6 hết giờ chọn lá | máy lật lá thấp hơn (đề xuất); lộ một phần tẩy khi có ghế hết giờ — **chấp nhận**, ghi ở X6 (2026-10-29) |
| 4 | X9 trần 20 × | **ÁP** — ảnh luật thắng đề xuất ban đầu "không trần"; tố tất (đúng bằng trần) không chịu giới hạn; vá thanh trượt client cho gid 7; trong khoảng nhận số nguyên bất kỳ, như Liêng (2026-10-29) |
| 5 | X11 mọi người tất tay | so bài ngay bằng `804` (đề xuất) |
| 6 | X13/X14 | như Liêng (đề xuất) |
| 7 | X16 câu từ chối | 7 câu `HOP-DONG-XI-TO.md` §8 (đề xuất) |
| 8 | Dải migration | **V120–V129** — lead cấp 2026-10-29 (V110–V119 của Poker) |
