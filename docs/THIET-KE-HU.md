# Thiết kế — HŨ (jackpot tích luỹ) — khung chung cho mọi game
Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — khung hũ chung, **Mô hình A bản 2** (chủ dự án duyệt 2026-11-05): hũ ảo, chỉ nổ
khi admin đặt lệnh, mọi game, không ngoại lệ (chủ chốt lại 2026-12-26), chia cho mọi người
cược cửa nổ — khách ảo chỉ hiển thị, người thật nhận xu thật qua sổ cái. Game hũ mới làm theo tệp này.

Mục lục: 0 Tóm tắt · 1 Game nào có hũ · 2 Ba quyết định gốc · 3 Tích luỹ · 4 Nổ: lệnh của admin · 5 Chia thưởng · 6 Tiền của
người thật · 7 Thứ tự lúc khoá ván · 8 Lưu trữ · 9 Đối soát · 10 Hiển thị · 11 Chốt an toàn · 12 Checklist game hũ mới ·
13 Luật trúng từng game · 14 Lịch sử quyết định

Chính sách sandbox (vì sao can thiệp được phép): `TINH-NANG-CHO-PHEP.md`. Tệp này chỉ bàn thiết kế.

## 0. Tóm tắt

- "Hũ" = jackpot tích luỹ gắn vào một game cược theo cửa có sẵn (Bầu Cua, Xóc Đĩa, Rồng Hổ, Roulette, Aviator…).
  **Mỗi game một hũ**, không chia tầng Grand/Major/Minor.
- 🔴 Không phải game slot quay hũ. Mini Slot và Trên Dưới có hũ thật riêng, không theo tệp này (§1).
- Hũ là **con số ảo, ngoài sổ cái**, tăng mỗi ván theo tổng cược. **Không tự nổ**: chỉ nổ khi admin đặt lệnh, ở mọi
  game. Hai ngoại lệ cũ (Tài Xỉu 100 từ 17/12, Hũ Phụng của Xóc Đĩa 2009 từ 18/12) chủ dự án bỏ ngày 26/12.
- Khi nổ, hũ chia cho **mọi người cược cửa nổ theo tiền cược** — khách ảo và người thật cùng một luật (§5).
  - Phần của khách ảo: chỉ hiển thị, không ví, không bút toán.
  - Phần của người thật: xu thật, nhà cái trả vào ví bằng một giao dịch sổ cái (§6).

## 1. Game nào có hũ

Số hũ là cấu hình trong `game.jackpot_pool`, đổi không cần sửa mã. Số dưới đây lấy từ migration (mã thắng tài liệu).

| Game | Mầm · góp · trần | Trạng thái (2026-11-05) |
|---|---|---|
| Bầu Cua Lộc Thú (16) | 50.000.000 · 650 phần vạn · không trần (V049) | chạy bản 1 (chỉ chia khách ảo, cổng Chặt); chuyển bản 2 sau Rồng Hổ |
| Bầu Cua thường (12) | 5.000.000 · 650 phần vạn · không trần (V049) | như trên |
| Bầu Cua 4 ô (2012), dây chỉ ở cổng đời B (Hitclub, Go88) | 50.000.000 · 650 phần vạn · không trần (V640; mầm lên 50 triệu ở V980: bảng hũ ngoài sảnh ẩn Bầu Cua khi hũ thấp hơn) | **bản 2 từ đầu** (L-B3): người thật cược cửa nổ chia hũ, trả qua sổ cái; chỉ nổ khi admin đặt. Khoá `Jackpot:Games:2012:Enabled` **Bật** ở `&portal-env` (chủ, 26/12) (§13.1; `cong/go88/HOP-DONG-BAU-CUA.md` §9) |
| Xóc Đĩa Tứ Linh (14), chỉ phòng Hoàng Kim Long | 50.000.000 · 50 phần vạn · không trần (V033) | như trên |
| Aviator (506) | 50.000.000 · 650 phần vạn · không trần (V203; đề xuất của làn, đổi được) | bản 2 từ đầu, xong trên nhánh `game/aviator` 2026-11-05, chờ lead gộp (`THIET-KE-AVIATOR.md` §17) |
| Aviator đời B (2506; Hitclub, Go88) | 50.000.000 · 650 phần vạn · không trần (V670) | bản 2, chỉ admin nổ; khách ảo góp và được chia. Khoá `Jackpot:Games:2506:Enabled` **Bật** ở `&portal-env` (chủ 26/12); `cong/go88/HOP-DONG-AVIATOR.md` §8, §5.8 |
| Mini Slot (199, 202, 219), Trên Dưới (206) | — | **hũ thật trong sổ cái**, nổ tự nhiên, người trúng nhận cả hũ (chủ dự án duyệt 2026-11-01): `THIET-KE-MINI-SLOT.md` §6, `THIET-KE-TREN-DUOI.md` §8 |
| Baccarat Kim Tài (420) | — | không hũ (chủ dự án chốt 2026-10-29) |
| Tài Xỉu (100), chỉ cổng đời B (Hitclub, Go88) | 50.000.000 · 100 phần vạn · không trần (V577, quyết định chủ 2026-12-14; trước đó V576 mang đề xuất của làn: 1.000.000.000 · 100 phần vạn · trần 50.000.000.000) | bản 2 (chủ dự án chốt 2026-12-13, "Theo đề xuất"). Có dòng quỹ và hiện `tJpV` từ bước 4a (2026-12-14); cộng dồn, admin nổ, chia và trả người thật từ C4a (2026-12-14, nhánh `portal/mini-genb`). Khoá **Tắt** ở Sunwin; **Bật** ở cả hai cổng từ 2026-12-17 (chủ duyệt; §13.8; số quỹ chủ đã chốt 2026-12-14). Dây Sunwin không hiện hũ |
| Xóc Đĩa 2009 (cổng đời B), chỉ phòng Phụng (room 9): "Hũ Phụng" | 50.000.000 · 50 phần vạn · không trần (V803) | bản 2; chỉ nổ khi admin đặt (chủ 26/12; trước đó còn tự nổ theo bát hũ, §13.9). Khoá `Jackpot:Games:2009:Enabled` **Bật** ở `&portal-env` (lead 18/12) |
| Tài Xỉu Live (2305) · Xóc Đĩa Live (2306) (cổng đời B) | 50.000.000 · 100 phần vạn · không trần; 50.000.000 · 50 phần vạn · không trần (V811) | **Hiện hũ thật của HITCLUB khi nguồn có báo** (chủ 27/12, V812): lúc đó hũ của cổng đứng yên, admin không đặt nổ được. Nguồn im thì về bản 2: chỉ nổ khi admin đặt, quyết ngay trước quyết toán (§13.10). Khoá `Jackpot:Games:2305:Enabled`, `…:2306:Enabled` **Bật** ở `&portal-env`. Không dính hũ livestream của các bàn C5 (`THIET-KE-LIVE.md` §5.14) |
| Tài Xỉu trên Sunwin, Sicbo, Xóc Đĩa thường (9) và 3 phòng khác của Tứ Linh, Blackjack, game bài, Lô Đề, Xóc Đĩa 2009 ngoài Phụng | — | không hũ |

Lõi bản 2 (trên `main` và production `0a78507` từ 2026-11-05, migration V270):
- `JackpotStore.CloseRoundWithinAsync` (bản nhận `wallets`): cược ví theo người ở cửa nổ được chia cùng tên bàn ảo.
- `JackpotStore.PayWalletSharesAsync`: trả phần người thật.
- Cột `game.jackpot_share.wallet`; tham chiếu sổ cái `LedgerReferenceKind.JackpotPop` (24).
- Ba phép đối soát §9; dòng "Nổ hũ" ở popup "Lịch sử chơi".

Game mới (Aviator…) cắm vào lõi này: nó đã ở `main`.

## 2. Ba quyết định gốc (bản 2)

1. **Hũ là ẢO, ngoài sổ cái.** Con số tích luỹ chỉ để hiển thị, không rút đồng nào khỏi nhà cái; giao dịch của ván và đối soát
   ván không đổi.
2. **Không bao giờ tự nổ.** Không random, không tự nổ theo điều kiện game. Chỉ nổ khi admin đặt lệnh.
   Không game nào được ngoại lệ (chủ dự án 2026-12-26): Tài Xỉu 100 thôi nổ theo ảnh luật của client (§13.8), Hũ Phụng của Xóc Đĩa
   2009 thôi nổ theo bát hũ (§13.9).
3. **Nổ thì chia cho mọi người cược cửa nổ, cùng một luật** (§5). Khách ảo chỉ hiển thị; người thật nhận xu thật do nhà cái trả,
   qua sổ cái (§6).

> Vì sao (chủ dự án 2026-11-05): user cũng phải được nhận. User không phân biệt được khách ảo với người thật, nên một luật cho
> tất cả: ai cược nhiều được nhiều, ai cược ít được ít. Hũ không tự nổ nên **không cần cơ chế pha loãng**: admin chọn lúc nổ và
> cửa nổ là đủ để kiểm soát phần của user. (Đề xuất "trần thưởng theo cược + đại gia ảo dồn vào cửa nổ" đã bị bỏ.)

## 3. Tích luỹ

- Một dòng `game.jackpot_pool` mỗi game: `amount`, `seed`, `contribution_bps`, `cap` (NULL = không trần), `last_round_id`.
- Mỗi ván, trong giao dịch khoá ván, đúng một lần: `amount += (cược ví + cược bàn ảo đang hiện) × contribution_bps / 10000`, không
  vượt trần, không vượt 2^53 − 1 (`JackpotStore.Grown`). Game không có phế (Bầu Cua, Xóc Đĩa…) góp theo tổng cược.
- Ván nổ chia số hũ đã cộng phần góp của chính ván đó, rồi hũ về mầm. Hũ không bao giờ hiện 0 (`CHECK amount >= seed`).

## 4. Nổ: lệnh của admin

- Admin chọn game + cửa. Lệnh áp vào **ván đang nhận cược**, mỗi ván một lệnh; quyết lúc khoá ván, trong giao dịch khoá, sau câu
  khoá (câu này chờ mọi lô cược đang giữ ván).
  Riêng hai bàn Live quyết sau khi có kết quả của nhà cái, ngay trước quyết toán (§13.10).
- Lệnh nổ được ⇒ kết quả ván đặt theo **mẫu trúng hũ** của game (§13), hũ chia theo §5, về mầm.
- Lệnh bị huỷ (có lý do cho admin) khi:
  - ván đã chỉnh cầu, ở game mà ván nổ cũng đặt kết quả (§7);
  - không ai — khách ảo hay người thật — cược cửa nổ;
  - ván không khoá theo lệ (hoàn tiền, lỗi phần hũ): huỷ ở lần khoá ván sau.
- 🔴 **Không còn cổng chặn người thật** (bỏ ở bản 2). Cược thật ở cửa nổ được chia hũ. Cược thật ở cửa khác quyết toán theo kết
  quả đã đặt, như chỉnh cầu. Hệ quả: ở game mà ván nổ đặt kết quả (Bầu Cua, Rồng Hổ, Roulette), người cược đúng cửa nổ thắng luôn
  cả tiền ván theo bảng trả của game.
- Công cụ: worker `jackpot-pop <gid> --gate <cửa> --by <tên> [--note …]` và `jackpot-status <gid>` (`VAN-HANH.md` §20); nút nổ
  trên trang admin của game (`JackpotPopAdmin`).
- Nút admin từ chối (409 `disabled`, nhật ký `jackpot.pop.refused`, không ghi lệnh) theo thứ tự: đăng ký mở (`sign_up_open`), rồi
  công tắc hũ của game tắt (`jackpot_off`) — công tắc đọc đúng như host của game đọc (`JackpotSwitch`: khoá
  `Jackpot:Games:<gid>:Enabled` = true VÀ đăng ký đóng; thiếu khoá = tắt). Game có hũ tắt không có lần khoá nào quyết lệnh, nên
  lệnh sẽ đứng mãi. Keno 415 có nút và phép kiểm riêng (`KenoResultAdmin`).

## 5. Chia thưởng

```
Suất của mỗi người = cược của người đó ở cửa nổ ÷ tổng cược ở cửa nổ × tiền hũ
```

- "Người" gồm: khách ảo mà bàn ảo đã hiện cược cửa nổ tới lúc khoá, **và** mọi tài khoản có ví đã cược cửa nổ (đọc sau câu khoá).
  Một người cược nhiều lần cùng cửa là một suất, với tổng cược.
- Làm tròn (`JackpotShares.Split`): làm tròn xuống từng suất; phần lẻ chia từng xu cho phần dư lớn nhất (bằng nhau thì cược lớn hơn,
  rồi id nhỏ hơn) ⇒ tổng các suất đúng bằng tiền hũ tới từng xu.
- **"Cửa nổ" là cửa của luật trúng của game:**
  - Rồng Hổ: chỉ cửa 1 Rồng / 2 Hổ / 3 Hòa, không tính cửa màu cùng phe.
  - Roulette: chỉ cửa số đơn đúng số nổ, không tính đôi / hàng / góc… có chứa số đó.
  - Aviator: luật client in "tất cả người chơi tham gia đặt cược phiên đó sẽ nhận… Thưởng Hũ = Cược của bạn / Tổng cược × Số tiền
    hũ khi nổ" (`HOP-DONG-AVIATOR.md:206-207`) ⇒ cửa nổ là mọi cược của phiên.
- 🔴 **Không giảm riêng phần người thật, không thêm cược ảo sau lúc khoá.** Lịch sử hũ gửi cả tiền cược lẫn tiền hũ của từng người
  (`HOP-DONG-BAU-CUA.md:306`, `HOP-DONG-XOC-DIA.md:83`): user chia hai số là thấy ngay tỉ lệ của mình khác người khác.

## 6. Tiền của người thật (sổ cái)

Mỗi lần nổ có người thật được chia: **một giao dịch sổ cái**, tổng bằng 0.

| Tài khoản | Bút toán |
|---|---|
| `HouseCapital` (nhà cái — cùng tài khoản quyết toán ván của các game này dùng) | − tổng suất của người thật |
| `PlayerMain` của từng người thật | + suất của người đó |
| khách ảo | không có bút toán |

- Loại giao dịch `Transfer`; tham chiếu `LedgerReferenceKind.JackpotPop` (24), id = `game.jackpot_pop.id`; khoá chống trùng
  `jackpot:pop:<id>`; nội dung (intent) = danh sách (người, số tiền) — suất đã ghi lúc khoá, không bao giờ đổi.
- **Khi nào:** trong bước quyết toán của store game, **ngay trước** giao dịch quyết toán ván nổ (lõi chung
  `JackpotStore.PayWalletSharesAsync`). Quyết toán chỉ chạy khi giao dịch hũ đã commit (hoặc đã có từ trước). Vì sao:
  - Client không cộng số dư từ khung nổ: số dư trong khung trả tiền phải gồm sẵn tiền hũ (`HOP-DONG-BAU-CUA.md:287-288`; Roulette:
    `mn` gồm `jpw`, `HOP-DONG-ROULETTE.md:147`). Tiền hũ commit trước quyết toán thì người kể đọc số dư cho khung trả tiền là thấy.
  - Trả lúc khoá thì số dư nhảy trước khi lộ kết quả ván.
  - Sổ cái: một lời gọi = một giao dịch DB với một khoá (`PostgresLedger`), không lồng được hai giao dịch sổ cái. Gộp bút toán hũ
    vào giao dịch quyết toán thì đối soát ván và nén P7b (chỉ nhận cược / quyết toán / hoàn gắn ván) phải biết về hũ. Giao dịch
    riêng tham chiếu lần nổ, không tham chiếu ván ⇒ không bao giờ bị nén (như chuyển két, tham chiếu 8).
- Gửi lại cùng khoá ⇒ đã áp, không trả hai lần. Kết quả không rõ ⇒ thử lại **cùng khoá** (`CLAUDE.md` mục 3.2, quy tắc 10).
- Ván đã khoá phải luôn đi tới quyết toán. Game nào có đường huỷ-hoàn sau khi khoá thì đường đó cũng phải trả phần người thật
  (cùng khoá) — kiểm khi cắm từng game.
- Popup "Lịch sử chơi" (hồ sơ): khoản này là một dòng riêng "Nổ hũ <tên game>".

## 7. Thứ tự lúc khoá ván

**Chỉnh cầu > nổ hũ > auto thua.**

- Game mà ván nổ **đặt kết quả ván** (Bầu Cua, Rồng Hổ, Roulette): có chỉnh cầu ⇒ lệnh nổ bị huỷ (`Reasons.ForcedAtClose`); lệnh
  sắp nổ ⇒ auto thua không chạy ở ván đó. (Nếu auto thua chạy trước thì cứ bật auto thua là ván có người thật cược không bao giờ
  nổ được.)
- Game mà ván nổ **không đặt kết quả ván** (Xóc Đĩa: chỉ minislot, bát giữ nguyên): chỉnh cầu và auto thua vẫn đặt bát; lệnh nổ
  không bị huỷ vì chúng.
- Tài Xỉu 100: auto thua rút xúc xắc **trước** bước hũ, rồi lệnh nổ đặt mẫu đè lên. Thứ tự ưu tiên trên không đổi.

## 8. Lưu trữ

- `game.jackpot_pool` (V031): §3.
- `game.jackpot_pop` (V031): một lệnh — `round_id`, `gn`, `gate`, `asked_by`, `note`, `status` (1 đặt · 2 nổ · 3 huỷ), `reason`,
  `amount`, `results`. V772 thêm `origin`: 1 lệnh admin · 2 luật game (các lần tự nổ cũ của Tài Xỉu 100 và Xóc Đĩa 2009, §13.8, §13.9;
  từ 26/12 không sinh thêm).
- `game.jackpot_share` (V031): một dòng mỗi người được chia — `player_id`, `display_name`, `stake`, `won`; bản 2 thêm `wallet`
  (true = người thật, tiền vào ví qua §6).
- Bảng "người trúng hũ gần đây" đọc hai bảng cuối. Tiền thật đọc ở sổ cái.

## 9. Đối soát (bản 2)

- Mỗi lần nổ có suất người thật: đúng một giao dịch `JackpotPop`; mỗi suất người thật = đúng một bút toán cộng vào `PlayerMain`
  của người đó; `HouseCapital` trừ đúng tổng; không bút toán nào khác.
- Không có giao dịch `JackpotPop` nào thiếu lần nổ hay suất người thật tương ứng.
- Ván nổ đã quyết toán ⇒ giao dịch hũ của nó đã có.
- Mỗi lần nổ đã nổ, mọi game (`JackpotPopSharedAsItsAmountSays`, từ 16/12): các suất (khách ảo lẫn người thật) cộng lại đúng `amount`,
  và mỗi suất là phần của tiền cược của nó, làm tròn xuống, hoặc hơn đúng 1 xu (§5: phần dư chia mỗi suất 1 xu, `JackpotShares.Split`).
  Mọi game ghi suất qua một đường duy nhất (`JackpotStore.PopAsync`), nên một luật phủ cả chín họ (Tài Xỉu, Rồng Hổ, Kỳ Lân, Sun
  Rồng, Aviator, Keno, Bầu Cua, Xóc Đĩa Tứ Linh, Roulette). Lý do: phép giao dịch hũ chỉ so
  tiền trả với suất, phép theo cửa chỉ so `stake`. Một suất thổi `won`, hay tiền dời từ suất khách ảo sang suất người thật (tổng giữ
  nguyên), chỉ phép này thấy.
- Mọi cược ví ở cửa nổ của ván nổ có đúng một suất người thật, `stake` = tổng cược của người đó ở cửa đó.
- Tài Xỉu (100), theo phần **khớp** chứ không theo tiền đặt (§13.8): mỗi người thật (`identity.player.kind = 1`) khớp > 0 ở cửa nổ có
  đúng một suất người thật bằng phần khớp đó; không suất người thật nào của kind khác; không người thật nào chỉ hiện như tên khách ảo
  (`TaiXiuPopSharedEveryRealPlayerOnItsSide`, kiểm khi ván còn giữ cược). Bản của Rồng Hổ: `RongHoPopSharedEveryWalletOnItsGate`. Bản
  của Bầu Cua: `BauCuaPopSharedEveryWalletOnItsGate` (mọi bản, một luật: 2012 chia cho mọi cược ở cửa nổ; 12/16 bản 1 chỉ nổ ván không
  vị thế nên hai phía đều rỗng; 3012 không có hũ). Nối lần nổ với ván theo cả `id` lẫn `game_id`; ván bị nén thì mất dòng cùng cược.
  Bản của Bát Môn (601, từ 17/12, soát của lead): `BatMonPopSharedEveryWalletOnItsGate` — cùng luật, chỉ đọc ván trong cửa sổ đối soát
  (`RecentRounds` của `LedgerReconciler.BatMon.cs`); 601 không có khách ảo nên mọi người cược đều là ví. Bản của Xóc Đĩa 2009 (Hũ
  Phụng, từ 18/12): `XocDiaPopSharedEveryWalletOnItsGate`, cùng luật; thêm `XocDiaSlotShowsItsPop` (vận hành): ván có ô ⇒ ≥ 3 ô bằng
  hình bát đúng khi có lần nổ, trên cửa của hình, `results` = ô (§13.9).
- Hai bàn Live (2305, 2306): `LivePortalPopSharedEveryWalletOnItsGate`, cùng luật; thêm: cờ `jackpot_paid` của ván bật đúng khi lần nổ có
  suất người thật, và ván đó đã khoá hoặc đã quyết toán, không bao giờ hoàn (§13.10).
- Tài Xỉu (100), lần nổ theo luật trong 17/12–26/12 (`origin` 2; `TaiXiuRulePopMatchesItsRound`, §13.8). Với ván còn giữ cược, phép này
  đếm lại số lần cược mỗi cửa (`CrowdDisplay.RowsOnEachSide`), rồi đòi `GateByRule(xúc xắc ván, Tài, Xỉu)` ra đúng
  cửa của lần nổ. Báo khi:
  - lần nổ theo luật thuộc game khác 100 và 2009 (từ V774, 18/12, DB cũng từ chối dòng như vậy bằng `ck_jackpot_pop_rule_game`; phép
    này còn để bắt trường hợp có người gỡ CHECK). Lần nổ theo luật của 2009 (V803) do `XocDiaSlotShowsItsPop` giữ, không phải phép này;
  - ván không có xúc xắc;
  - ván không đếm được (hoàn chưa ghi, chunk thiếu);
  - luật không ra cửa đó: sai mẫu, số lần lẻ hoặc 0.

  Suất của lần nổ theo luật đã nằm trong hai phép trên (`TaiXiuPopSharedEveryRealPlayerOnItsSide`, `JackpotPopSharedAsItsAmountSays`),
  y như lần nổ của admin.
- Ván 100 ra 1-1-1 hay 6-6-6 mà không có lần nổ là **đúng** (từ 26/12): notice `TaiXiuRuleRoundWithoutPop` (18/12) đã bỏ.

**Giới hạn đã biết** (soát của lead gốc 16/12; ghi lại, chưa sửa):

- **Người thật hiện như tên khách ảo**: suất `wallet = false` của một người thật không cược cửa nổ không bị báo. Chỉ phép của Tài Xỉu có
  mệnh đề `named` (`LedgerReconciler.TaiXiu.cs`); phép theo cửa của Rồng Hổ, Kỳ Lân, Sun Rồng, Aviator, Keno, Bầu Cua thì không. Suất đó
  không được trả, nhưng vẫn lấy phần của nó trong hũ theo `stake`, nên các suất người thật nhỏ đi.
- **Lần nổ trỏ tới ván chưa từng có** trông giống lần nổ của ván đã nén. Các phép theo cửa chỉ đọc ván còn giữ, nên cả hai đều bị bỏ qua
  im lặng.
- **`stake` của khách ảo và `amount` của lần nổ không neo vào đâu**: bàn khách ảo không được lưu, và bể hũ không giữ lịch sử từng ván
  (`game.jackpot_pool` chỉ có số hiện tại). `JackpotPopSharedAsItsAmountSays` buộc các suất theo hai số đó, không buộc hai số đó theo
  gì. Suất người thật chỉ đúng khi hai số đó đúng.

## 10. Hiển thị (client)

- Đồng hồ hũ (tăng mượt theo `jackpot_pool.amount`), minislot / mẫu trúng theo game.
- Khung nổ liệt kê **mọi người được chia, kể cả người thật**. `uid` là mình ⇒ client hiện popup nổ hũ của chính mình (Bầu Cua
  `HOP-DONG-BAU-CUA.md:303`, Rồng Hổ `HOP-DONG-RONG-HO.md:251`); Roulette: `jpw` = tiền hũ của mình, > 0 thì thêm màn Big Win 7 s
  (`HOP-DONG-ROULETTE.md:277`).
- Bảng "người trúng hũ gần đây" có tên người thật như mọi người.

## 11. Chốt an toàn (giữ nguyên từ bản 1)

- Hũ chỉ chạy khi `Jackpot:Games:<gid>:Enabled` bật **và** đăng ký đóng (`Identity:RegistrationOpen` = false, cùng khối
  `&app-env` của `deploy/compose.yml`). Thiếu một ⇒ hũ Tắt: không đồng hồ, không nổ, log Error.
- Lệnh worker `create-account` từ chối khi còn hũ đang chạy, trừ khi có cờ `--owner-account`.
- 🔴 Admin đặt nổ chỉ hợp lệ trong lab. Có người chơi thật (Grand Opening) ⇒ thiết kế lại thành hũ thật: tích luỹ thật từ cược,
  nổ theo luật game, sổ cái và kiểm toán cho cả hũ.

## 12. Checklist game hũ mới

1. Dòng `game.jackpot_pool` (mầm, góp, trần) — chủ dự án chốt số.
2. Luật trúng riêng của game: mẫu kết quả làm nổ + cửa nào được chia (§5). Kiểm vét cạn trong luật thuần.
3. Lúc khoá: đọc vị thế ví **sau** câu khoá; đưa cả cược ví theo người ở cửa nổ lẫn tên khách ảo vào
   `JackpotStore.CloseRoundWithinAsync`; giữ thứ tự §7.
4. Bước quyết toán: gọi `JackpotStore.PayWalletSharesAsync` **trước** giao dịch quyết toán ván; khung trả tiền đọc số dư sau đó.
5. Khung dây (đồng hồ, khung nổ có người thật, lịch sử, sảnh) lấy từ mã client, dẫn `file:dòng`, ghi vào hợp đồng của game.
6. Lệnh admin: worker `jackpot-pop` + nút trang admin (`JackpotPopAdmin`).
7. Đối soát §9. Test trên PostgreSQL thật: nổ có cược ví, gửi lại cùng khoá, chết giữa lúc khoá và lúc quyết toán; một bài đầu–cuối
   qua cổng ở cả MessagePack và JSON; đột biến trên mã tiền mới.

## 13. Luật trúng từng game

### 13.1 Bầu Cua (16, 12, 2012)

- Lộc Thú: 2 cuộn minislot và 3 xí ngầu trong bát ra cùng một con = con của cửa nổ. Client in: "Tiền hũ Bầu Cua sẽ nổ khi: 3 xí ngầu
  trong bát giống với 2 xí ngầu minislot", "5 xí ngầu giống nhau thì nổ hũ". Hai cuộn rút bằng RNG mật mã lúc mở ván, cùng câu
  `INSERT` với xí ngầu.
- Thường: 3 xí ngầu cùng một con ("3 xí ngầu giống nhau thì nổ hũ").
- 4 ô (2012, cổng đời B; `cong/go88/HOP-DONG-BAU-CUA.md` §9): mini-slot bốn ô cùng con của cửa nổ; xí ngầu không tham gia. Bốn ô rút
  bằng RNG mật mã lúc mở ván, cùng câu `INSERT` với xí ngầu, rút lại khi cả bốn trùng một con (`BauCuaFourReels.Draw`); CHECK của V640:
  ván 2012 luôn đủ bốn ô, ván đang mở không bao giờ có bốn ô trùng. Lệnh nổ chỉ đặt bốn ô ở bước khoá (1 → 2), không đụng xí ngầu ⇒
  chỉnh cầu, auto thua và nổ hũ là các cần gạt độc lập: nổ cùng ván xí ngầu ép không huỷ (L-B4). Bản 2: cược thật không huỷ lệnh nổ;
  lệnh chỉ huỷ khi không ai cược cửa nổ. Từ 26/12 bàn ảo của 2012 bật (`BauCua:FourReels:Bots`): cược của khách ảo góp vào hũ theo cùng tỉ
  lệ và khách ảo trên cửa nổ được chia một phần (`BauCuaJackpot.ShownToTheClose`), không qua sổ cái. Bàn ảo bật mà chưa mở ván (gamehost vừa
  lên giữa ván) thì không trả lời được: ván chốt không có hũ, lệnh nổ của ván đó bị lượt chốt sau huỷ, log `closes without its jackpot`. Suất người thật trả ở quyết toán, trước khi đóng ván (`JackpotStore.PayWalletSharesAsync`, khoá
  `jackpot:pop:{popId}`). Lần nổ ghi 7 số (3 xí ngầu + 4 ô) ở `game.jackpot_pop.results` (`BauCuaJackpotPattern.ResultsOf`). Trigger GAM02
  (V640 thêm `reel3`, `reel4`): như hai bản kia. Dây: `1407.jpl`, `202.jpa`, `1415` — không 206 / 207.
- Trigger GAM02 (`V021_baucua.sql`, nới ở V046): kết quả (xí ngầu, cuộn) chỉ đổi được ở bước khoá ván (1 → 2), nơi RNG, chỉnh
  cầu, auto thua và nổ hũ đều chốt; khoá rồi thì không đổi nữa. V046 đã thay ngoại lệ chỉ-cho-hũ của V032, nên bản 2 không cần đổi
  DB của Bầu Cua: cổng Chặt của bản 1 chỉ nằm trong mã.
- Dây: 207 `{ba}`, 206 `{ba, wns:[{uid, mX}]}` ngay sau khung trả tiền, lịch sử (Lộc Thú 1963; thường HTTP
  `fetchCardGameJackpot`), icon sảnh (`jackpot/all`, 317), Dual 10000 — `HOP-DONG-BAU-CUA.md` §10.
- Người kể đọc hũ không giữ ván: mỗi lượt tối đa 1 s (`BauCuaJackpot.ReadBudget`); lỗi ⇒ ván vẫn được kể, không có 206 (hũ vẫn đã
  nổ trong DB). Chưa làm: 317 trên socket sảnh.

### 13.2 Xóc Đĩa Tứ Linh (14, phòng Hoàng Kim Long)

Game đã gỡ khỏi dòng này (dọn 2F, V735); mã hũ của nó (`XocDiaJackpotRoom`, V091) còn, đã chết, chờ làn dọn. Bản của dòng này: §13.9.


- Minislot quay trước khi mở bát. 4 mặt trùng mặt của cửa nổ ⇒ nổ cửa đó. Mặt ↔ cửa theo ảnh cửa HKL: 1 Lẻ · 2 4 Đỏ · 3 3 Trắng ·
  4 4 Trắng · 5 3 Đỏ · 6 Chẵn. Ván thường: 4 mặt rút từ id ván, không bao giờ 4 mặt trùng. **Bát (xu) không đổi.**
- Khách ảo được chia: khách ngồi ghế theo click trên cửa + tiền đám đông trên cửa chia cho tối đa 20 khách đứng (rút theo ván +
  cửa, bội 1.000).
- Dây: `HOP-DONG-XOC-DIA.md` §5.6.

### 13.3, 13.4 (không còn)

Rồng Hổ (507) và Roulette 3D (427) đã gỡ khỏi dòng này (gói 2E, V734); bảng hũ của chúng còn trong database tới bước 4 của
`KE-HOACH-DON-SUNWIN.md`. Hũ của Rồng Hổ, cho bản cổng sau này (gid 2507): `THIET-KE-RONG-HO.md` §8, dây `HOP-DONG-RONG-HO.md` §8; dây hũ của
Roulette 3D: `lich-su/HOP-DONG-ROULETTE.md` §9.

### 13.5 Aviator (506)

- Luật client: Phụng nhặt đủ 5 lông vũ ⇒ mọi người cược phiên đó nhận, theo tỉ lệ cược (`HOP-DONG-AVIATOR.md:206-207`). Một cửa,
  `gate 0`: mọi cược của phiên, cả hai ô; một người một suất theo tổng cược.
- Quyết lúc **cất cánh** (bước khoá của Aviator: cược đã đóng, điểm nổ được ghi ở đó), thứ tự §7: điểm nổ admin đặt cho ván ⇒ lệnh nổ
  huỷ; lệnh sắp nổ ⇒ auto thua không chạy.
- Ván nổ: 5 lông trong 7 khoảnh khắc đầu; điểm nổ = số rút, nâng lên tối thiểu lông thứ 5 + 3 s; **mọi lệnh chưa chốt thắng ở điểm nổ**
  (client vẽ chúng thắng lúc `907`, BD:562-582); nghỉ sau ván dài thêm 7 s; đổi điểm nổ giữa chuyến bị từ chối.
- Phần người thật trả trước giao dịch quyết toán, và cả trước giao dịch huỷ-hoàn của ván đã bay (người lái chết giữa chuyến).
- Dây: `207`, `908`, `1963` — `HOP-DONG-AVIATOR.md` §12. 🔴 Lần nổ của Aviator có trước khi ván bay xong
  (`PublicJackpots.PoppedBeforeTheResult`): `jackpot/all` trả số hũ như game đã kể (ván nổ còn bay: số ván đó đã nổ, không phải mầm),
  `fetchCardGameJackpot` không liệt kê nó. Game nào quyết nổ trước khi kết quả lộ cũng phải vậy.

### 13.6, 13.7 (không còn)

Sun Rồng (501) và Kỳ Lân (508) đã gỡ khỏi dòng này (gói 2A, V730); bảng hũ của chúng còn trong database tới bước 4 của
`KE-HOACH-DON-SUNWIN.md`.

### 13.8 Tài Xỉu (100, cổng đời B)

Hũ ảo bản 2 (§2–§7), làm ở C4a (2026-12-14). Phần dây (`iJp`, `jpV`, `1013`) và số hũ của sảnh ở C4b (2026-12-14). Số quỹ ở C4c
(2026-12-14, **quyết định chủ 14/12**): mầm 50.000.000, góp 100 phần vạn, không trần; gốc góp gồm cả đám đông.

**Dây và dòng quỹ**
- Chỉ dây đời B hiện hũ (`ITaiXiuWire.ShowsJackpot`). Client đời B đặt nhãn hũ từ **mọi** `1003` (TXC:729) và từ `1005`
  (`../cong/go88/HOP-DONG-TAI-XIU.md` §3.1, §3.4). Dây Sunwin không có ô hũ.
- Dòng `game.jackpot_pool` gid 100 (V576) là **dòng trạng thái**: không phải TK sổ cái, không số dư, không bút toán khởi đầu. Người kể
  đọc số của dòng lúc mở ván và lúc đóng ván, gửi trong `tJpV` (bước 4a). V576 chạy trên mọi database, Sunwin cũng có (`CLAUDE.md` §9).
- `1003` của dây đời B (C4b): `tJpV` là số của dòng sau khi khoá (về mầm nếu nổ), `iJp` = ván có nổ, `jpV` = tiền nổ (0 khi không nổ).
  Một câu đọc sau khi lần khoá commit (`ReadJackpotAtCloseAsync`). Client cất cả ba, chỉ chạy nhãn và hoạt cảnh rồng lúc lộ xúc xắc.

**Bật / tắt**
- Hũ chạy khi `Jackpot:Games:100:Enabled` = true **và** đăng ký đóng (§11, `JackpotSwitch.Read`).
- Store tự quyết từ cấu hình lúc được dựng (`TaiXiuRoundStore`): host nào dựng cũng đi đúng một đường. Giá trị không phải true/false
  ⇒ host dừng ngay lúc dựng store.
- Tắt: khoá ván không đụng bảng hũ nào. Nút nổ của admin trả 409 `disabled` (có ghi audit); `jackpot-pop 100` của worker exit 3.
- Compose ghi **Tắt** tường minh ở hai chỗ:
  - Sunwin: `&app-env` của `deploy/compose.yml`;
  - hai cổng: `&portal-env` của `deploy/compose.portal.yml`. Admin chỉ nhận khối này; api, hai màu gamehost và worker nhận qua
    `&portal-app-env`. Bài compose tính giá trị hiệu lực của từng tiến trình (compose.yml rồi compose.portal.yml phủ lên): năm tiến trình
    phải thấy cùng một giá trị.
- Bật = đổi một giá trị ở `&portal-env`, bật **cả hai** cổng (chung tệp). Commit riêng, chủ duyệt riêng (số quỹ chủ đã chốt 14/12;
  lời chốt số không gồm việc bật).
- **2026-12-17: BẬT** ở cả hai cổng (chủ dự án, trực tiếp ở phiên lead: "Bật hết"). Lúc bật, lệnh `create-account` của worker từ chối
  (§11); cần tạo tài khoản thì tắt tạm.

**Lệnh nổ**
- Cửa nổ là cửa cược: 1 Tài ⇒ xúc xắc 6-6-6; 2 Xỉu ⇒ 1-1-1 (`TaiXiuJackpotRule`).
- Admin hỏi nổ cho phiên đang nhận cược (còn ít nhất 1 giây): `game.admin_ask_taixiu_jackpot` (V577, thuộc `jackpot_asker`). Worker:
  `TaiXiuJackpotAsker`.
- Từ chối khi: cửa khác 1/2; không có dòng quỹ; hết giờ cược; đang có chỉnh cầu chờ (`forced`); phiên đã có lệnh (`standing`).

**Không tự nổ** (chủ dự án 2026-12-26). Ván ra 1-1-1 hay 6-6-6, do rút, chỉnh cầu hay auto thua, không nổ gì: hũ chỉ góp như mọi ván.

Từ 17/12 tới 26/12 hũ này còn tự nổ theo ảnh luật của client (Phiếu B M3): 1-1-1 và số lần cược cửa Xỉu chẵn ⇒ nổ Xỉu; 6-6-6 và số lần
cược cửa Tài chẵn ⇒ nổ Tài. Production có 43 lần nổ như vậy ở Hitclub, 53 ở Go88. Còn lại của thời đó, để giữ và kiểm các dòng cũ:
- dòng `game.jackpot_pop` có `origin` 2, `asked_by` = `rule`; `1013`, trang admin ("Tự nổ (luật)") và sảnh vẫn liệt kê như lần nổ admin;
- `TaiXiuClassicJackpotRule.GateByRule` và `CrowdDisplay.RowsOnEachSide` (số dòng `1007` liệt kê ở một cửa: lần đặt = 1, chunk đám đông =
  số tên, hoàn hết vẫn đếm): chỉ đối soát gọi (§9), khoá ván không đếm nữa;
- lược đồ V772 (`origin`, hai CHECK, trigger `trg_jackpot_pop_born_popped`) và V774 (`ck_jackpot_pop_rule_game`).

**Lúc khoá ván** (cùng giao dịch khoá, sau câu khoá đã chờ hết các lô cược)
- Thứ tự:
  1. chỉnh cầu;
  2. auto thua, khi không có chỉnh cầu;
  3. savepoint hũ: góp; quyết lệnh admin. Admin nổ ⇒ xúc xắc mẫu đè lên xúc xắc auto thua;
  4. kết quả ván.

  Auto thua chỉ ghi xúc xắc; nguồn là RNG mật mã (`TaiXiuRoundStore.AutoLoseDice`).
- Bước hũ chạy trong savepoint `jackpot`. Danh sách cược đọc **một lần**, dùng cho cả bước hũ lẫn kết quả ván.
- Phần khớp tính bằng cân cửa trước khi biết xúc xắc: hoàn và khớp không đổi theo xúc xắc (bài thuần chạy đủ 216 bộ).
- Góp: `contribution_bps` × Σ khớp **hai cửa**, gồm cả đám đông và bot (`TaiXiuJackpotRule.ContributionBase`, một chỗ duy nhất).
  Trần như §3. Ván không khớp gì thì không góp. Ván có lệnh bị huỷ vẫn góp.
- Kết quả của lệnh:
  - nổ ⇒ xúc xắc mẫu (đè lên xúc xắc auto thua, nếu có);
  - chỉnh cầu đã áp ⇒ lệnh huỷ (`Reasons.ForcedAtClose`);
  - không ai khớp gì ở cửa nổ ⇒ lệnh huỷ (`Reasons.NobodyOnTheGate`).

**Ai được chia** — mọi người khớp > 0 ở cửa nổ, theo phần **khớp** (không theo tiền đặt), luật chia §5
- Người thật = `identity.player.kind = 1`, đọc trong giao dịch khoá. Nhận suất ví: nhà cái trả theo §6, **trước** giao dịch quyết toán
  ván, khoá `jackpot:pop:<id>`. Suất đã quyết thì quyết toán luôn trả, kể cả khi lúc đó công tắc đã tắt.
- 🔴 Mọi kind ≠ 1 không bao giờ nhận tiền, kể cả kind thêm sau này:
  - bot: dưới tên của nó, phần khớp của cược nó;
  - đám đông (pool kind 3): đúng tên và số mà client thấy ở `1007`. Mỗi phần của `game.crowd_chunk` là một tên; phần hoàn của cược
    chia cho các phần bằng `CrowdDisplay.RefundShares` (từ phần cuối ngược lên). Không bao giờ dùng tên TK pool. Cược của pool mà
    thiếu chunk ⇒ lỗi.
- Người được hoàn hết (khớp 0) không có suất.

**Lỗi trong bước hũ**
- Chỉ bắt `PostgresException`, `InvalidOperationException`, `ArgumentException`, `CrowdDisplayException` (đếm số lần cược). Không bắt
  huỷ (`OperationCanceledException`), không bắt đứt kết nối: cả lần khoá dừng, người lái thử lại.
- Bắt được ⇒ quay về savepoint, log Error. Ván khoá như không có hũ: xúc xắc đã có (của người lái, chỉnh cầu hoặc auto thua), quỹ
  không đổi, không tự nổ, lệnh vẫn ở trạng thái Đặt; lần khoá sau huỷ nó như lệnh mồ côi.
- Xúc xắc mẫu chỉ có hiệu lực **sau** khi giải phóng savepoint thành công (`CLAUDE.md` quy tắc 12).

**Huỷ-hoàn**
- Ván đã nổ đã ở trạng thái đóng (2). Trigger chặn 2 → 4 và 2 → 5 (`GAM01`). Đường huỷ của Tài Xỉu chỉ cho ván đang mở (1 → 5 → 4).
  ⇒ Không có đường huỷ-hoàn nào phải trả phần hũ (§6, câu cuối).

**Admin, sảnh, đối soát**
- Trang admin: khung "Hũ" trong trang Tài Xỉu (`GameResult.tsx`). Sunwin hiện "Tắt" và khoá nút. Bảng đọc `game.taixiu_admin_jackpot`
  (V577, thuộc `admin_board_reader`): số quỹ, mầm, tỉ lệ góp, trần, 10 lệnh gần nhất kèm số suất, số suất người thật, tiền đã trả.
- 🔴 Không chỗ nào ngoài ván hiện lần nổ trước khi ván quyết toán (`TaiXiuJackpotHistoryStore`; client lộ xúc xắc ~4 s sau `1003`,
  quyết toán 9 s sau khi khoá):
  - sảnh: `PublicJackpots.PoppedBeforeTheResult` có 100 — tuyến lịch sử nổ của REST không liệt kê lần nổ nào của 100. Danh sách hũ của
    sảnh hiện số **như game đã kể** (C4b): ván của lần nổ mới nhất chưa quyết toán ⇒ tiền nổ, không phải số mầm; quyết toán xong ⇒ số của
    dòng quỹ. Lỗ lộ ghi ở C4a đã đóng;
  - lịch sử nổ của client đời B (`1013`, `TaiXiuJackpotHistoryCommand`): chỉ lần nổ của ván đã quyết toán, mới nhất trước; mỗi lần nổ:
    phiên, cửa, tiền nổ, tổng phần khớp của mọi tên ở cửa nổ, tối đa 100 suất lớn nhất (tên, khớp, suất), giờ theo múi giờ nghiệp vụ;
    `pBig`/`pSl` = phần trăm nguyên số lần nổ mỗi cửa, tổng 100 (từ 18/12). Dây ở `../cong/go88/HOP-DONG-TAI-XIU.md` §3.8.
- Đối soát: §9.

### 13.9 Xóc Đĩa 2009 (cổng đời B, phòng Phụng): "Hũ Phụng"

Lead duyệt plan 18/12 (gói 3 làn Xóc Đĩa 2009); chủ bỏ phần tự nổ 26/12: **chỉ nổ khi admin đặt lệnh**. Luật, dây, DB:
`cong/go88/HOP-DONG-XOC-DIA.md` §19. Tóm tắt:
- Bát hũ 4 ô (mini slot của client), mỗi ô một hình 0…4 (số xu trắng), ngoài MD5. Rút lúc khoá ván (1 → 2), cùng giao dịch, sau set cầu /
  auto thua, RNG mật mã. Ván admin cho nổ: ≥ 3 ô bằng hình của bát, nổ trên cửa của hình: 4 Đỏ, 3 Đỏ, Sấp Đôi, 3 Trắng, 4 Trắng — không bao
  giờ Chẵn, Lẻ. Mọi ván khác: < 3 ô bằng hình, không nổ. Lần tự nổ cũ (`origin` 2, trước 26/12) còn trong DB nên ràng buộc V803 và hai phép
  đối soát dưới giữ nguyên.
- Lệnh admin ghi ở cửa 7 "cửa bát", đổi thành cửa của bát trong câu `UPDATE` 1 → 2 quyết lệnh (§4 thứ tự; rule 18). Có người trên cửa
  ⇒ ô rút để nổ; không ai ⇒ lệnh huỷ, ô rút để không nổ.
- Quỹ: mầm 50.000.000, góp 50 phần vạn của cược ví + cược khách ảo, không trần. Chia theo cược ở cửa nổ (§5): khách ngồi ghế theo
  click, tiền đám đông chia cho ≤ 20 khách đứng (như Tứ Linh); ví trả trước quyết toán (§6).
- Không lộ: ô, cửa nổ chỉ trong `907`; đồng hồ đổi bằng `917` sau `907`; danh sách hũ REST và route lịch sử không có 2009
  (`PublicJackpots.ToldAtTheTableAlone`).
- Đối soát (§9): `XocDiaPopSharedEveryWalletOnItsGate`, `XocDiaSlotShowsItsPop`; `TaiXiuRulePopMatchesItsRound` bỏ qua 2009.
- EV của người cược: 0,99 ở mọi cửa, trừ ván admin cho nổ. Hết tự nổ thì quỹ tăng 5–6 tỷ mỗi ngày (đo 26/12) tới lần admin đặt.

### 13.10 Tài Xỉu Live (2305) và Xóc Đĩa Live (2306) (cổng đời B)

**Hũ của HITCLUB (chủ 27/12: "tôi muốn lấy hũ chuẩn từ hitclub"; V812).** Ván của hai bàn lấy từ hai bàn thật của HITCLUB, nên số hũ cũng lấy ở đó:

- **Số hiện** ở bàn, ở ô sảnh và trang admin là số HITCLUB báo gần nhất cùng một ván (`game.live_source_pool`). Không ván nào trong 200 ván mới
  nhất có số (khoảng 6 giờ) thì bàn tự về hũ của cổng như dưới đây. Không có công tắc riêng.
- **Hũ của cổng đứng yên** trong lúc đó: không góp, lệnh nổ mới bị từ chối (`source`), lệnh đang chờ bị huỷ ở ván quyết kế tiếp.
- **Lần nổ của HITCLUB** ghi ở `game.live_source_pop`, mỗi ván một dòng, điền dần: kết quả ván cho biết "đã nổ" và cửa, vài phút sau lịch sử hũ
  của họ mới có số tiền. Mỗi ô ghi một lần (trigger chặn); lần báo sau khác thì giữ lần đầu, ghi số khác ở `other_*`, log Warning, hiện ở trang admin.
- **Không suy** cửa nổ từ kết quả ván. Ô nguồn, độ trễ, bảng `eid` → cửa: `cong/go88/HOP-DONG-LIVE.md` §3.4.
- **Lịch sử hũ** ở bàn là các lần nổ của HITCLUB đã đủ cửa và số tiền, kèm tên người được chia ở bàn ta nếu lần đó đã chia.

**Trả hũ HITCLUB ở bàn ta (V813; lead chốt 27/12).** Phần mỗi người = cược của mình ở cửa nổ ÷ tổng cược cửa đó trên bàn ta (người thật và khách
ảo đã hiện) × số đã nổ. Không trần. Người thật được trả từ vốn nhà cái, một giao dịch sổ cái cho mỗi lần nổ, khoá `jackpot:pop:<id>`.

| | Kết quả ván báo đủ (bàn 2306) | Kết quả ván không báo đủ (bàn 2305; 2306 khi thiếu số) |
|---|---|---|
| Cần gì | "đã nổ", cửa, và hũ ở kết quả ván liền trước | dòng lịch sử hũ của HITCLUB, tới sau vài phút |
| Quyết lúc nào | ngay trước quyết toán (`ShareSourcePopAsync`) | sau khi ván của ta xong, quét 5 giây một lần (`ShareLateSourcePopAsync`) |
| Số đem chia | hũ của ván liền trước; lịch sử tới trước thì lấy số của lịch sử | số của lịch sử |
| Người chơi thấy | bảng nổ hũ cùng kết quả, `jpV` là phần của mình | tiền vào ví, kèm dòng chat hệ thống "Nổ hũ phiên #… cửa …: … nhận …" |

- **Mỗi ván chia một lần**, dù hai cách tới theo thứ tự nào, bao nhiêu lần, hay host đổi giữa chừng: `game.live_source_pop_outcome` có khoá
  (game, ván), `ux_jackpot_pop_round` giữ một lần nổ một ván. Lần nổ mang `origin` 3; trigger chỉ cho chèn khi đúng ván, cửa và số mà nguồn đã báo.
- **Lịch sử tới sau khi đã chia** chỉ để đối chiếu. Khác số thì log Warning và trang admin hiện cả hai; không bù, không thu lại.
- **Mốc bật** ở `game.live_source_pay.since`, mỗi game một dòng, mặc định `infinity` là không chia gì. Chỉ chủ DB sửa được; chỉ ván mở từ mốc trở đi
  mới được chia. Đặt `now()`, đừng lùi về quá khứ: ván trước mốc không có số cược của khách ảo để chia.
  `UPDATE game.live_source_pay SET since = now() WHERE game_id = 2306;` — tắt thì đặt lại `'infinity'`.
  Đang đặt: **2306 bật từ 27/12/2026 16:16** ở cả Hitclub và Go88 (chủ duyệt, lead đặt bằng câu trên); **2305 còn `infinity`**, chờ đo một lần nổ thật.
- **Khách ảo lúc khoá ván** được giữ ở `game.live_guest_close` cho ván có người thật cược, 24 giờ, để lần nổ báo muộn chia đúng mẫu số.
- **Không chia thì ghi lý do** (cột `reason`): 1 ván đã hoàn, 2 cửa lạ, 3 không có người thật ở cửa nổ, 4 không biết khách trên cửa đã cược bao nhiêu, 5 ván đã
  nổ hũ của cổng. Lý do 4 log Warning: có người thật ở cửa nổ mà không tính được phần của họ, người vận hành quyết.
- 🔴 **Hũ không chặn tiền ván**: trả hũ lỗi thì ván vẫn quyết toán; lỗi ghi ở `pay_error`, một phút sau thử lại cùng khoá, trang admin hiện "Chưa trả".
- **Đối soát**: phép `LiveSourcePopCameToSomething` báo lần nổ có người thật ở cửa mà quá 10 phút chưa quyết, và kết cục trái với ván. Đã quyết mà sổ chưa có
  khoản trả thì phép đối soát hũ sẵn có báo.

**Hũ của cổng** (lúc nguồn im). Chủ chốt 26/12 cho mọi hũ: cổng tự góp, chỉ nổ khi admin đặt. Hai bàn dùng lõi hũ chung (`game.jackpot_*`), không dùng hũ livestream
(`LiveJackpotStore`), vì hũ đó chia lần nổ của nguồn. Dây: `cong/go88/HOP-DONG-LIVE.md` §2.2, §3.2, §4.

- **Cửa nổ do admin chọn**, tách khỏi kết quả của nhà cái: 2305 cửa 1 Tài, 2 Xỉu; 2306 cửa 1..7 (`XocDiaLiveSevenGate`). Ảnh luật của
  client nói vậy ở Xóc Đĩa ("chọn ngẫu nhiên 1 trong 7 cửa để nổ"). Kết quả là của nhà cái nên không có chỉnh cầu, auto thua ở đây (§7).
- **Góp**: cược người thật + cược khách ảo mà bàn đã hiện (`LiveGenerationBJackpot.AtClose`). Host chưa đọc được tên khách ⇒ "không biết":
  ván đó không góp, không quyết lệnh, tiền ván vẫn chạy. Bàn không có khách ảo ⇒ chỉ tính người thật.
- **Quyết lúc nào**: trong người lái, ngay trước `SettleAsync` (`LiveBetStore.DecidePortalJackpotAsync`), không phải lúc khoá ván. Vì sao:
  ván đã khoá vẫn có thể bị hoàn (nhà cái không ra kết quả, kết quả không đọc được); quyết lúc khoá thì phải trả hũ cho ván sắp hoàn.
  1. Một giao dịch, giữ khoá dòng ván, cùng điều kiện với quyết toán (đã khoá, kết quả ghi sau lúc khoá, còn giữ lease, luật định giá được
     kết quả): góp hũ một lần, quyết lệnh. Nổ có suất người thật ⇒ bật `live_bet_round.jackpot_paid` cùng giao dịch: ván đó không đường nào
     hoàn được nữa.
  2. Trả suất người thật (§6), khoá `jackpot:pop:<id>`. Chạy cả khi lần nổ do lượt trước quyết, cả khi hũ vừa bị tắt.

  Bước nào ném lỗi thì ván chờ, lượt sau chạy lại từ đầu.
- **Ván hoàn**: không góp, không nổ; lệnh của nó bị ván quyết kế tiếp huỷ (§4).
- **Người kể**: số hũ chỉ đọc lại lúc host mới chạy và lúc ván của ta kết thúc. Hũ và cửa nổ đi cùng khung kết quả; suất `jpV` chỉ gửi cho
  chính người đó. Lịch sử hũ bỏ ván mà bàn chưa kể kết quả. Đọc quá 1 giây ⇒ kể không có hũ, tiền vẫn đã trả.
- **Không lộ**: danh sách hũ REST không có hai gid (`PublicJackpots.ToldAtTheTableAlone`).
- **Admin**: trang "Hũ Tài Xỉu Live", "Hũ Xóc Đĩa Live": số hũ, tiền thật từng cửa, người cược, nút nổ, 10 lệnh gần nhất. Kết quả của nhà cái
  chỉ hiện khi ván của ta đã quyết toán. SQL: `game.admin_ask_live_jackpot`, `game.live_jackpot_admin_table` (V811–V813). Lúc bàn hiện hũ
  HITCLUB, trang chỉ để xem: không có nút nổ, có 10 lần nổ mới nhất của HITCLUB và kết cục từng lần ở bàn ta.

## 14. Lịch sử quyết định

- **2026-10-17** — chủ dự án chốt Mô hình A bản 1 (commit `55d4583f` của repo cũ): hũ ảo tách sổ cái, chỉ nổ khi admin đặt, chỉ chia
  cho khách ảo (kind 3), cổng Chặt.
- **2026-10-18** — Bầu Cua 16 + 12 và Tứ Linh theo Mô hình A. Mô hình B (nổ tự nhiên theo RNG ván, cổng Chặt gắn với đăng ký đóng,
  trả người thật qua sổ cái làm sau) là đề xuất của agent, không game nào dùng.
- **2026-10-22** — gộp `main` + deploy hũ Bầu Cua và Tứ Linh.
- **2026-10-26** — V049 đổi số Bầu Cua: Lộc Thú mầm 50 tr, bỏ trần; thường bỏ trần.
- **2026-10-29** — Rồng Hổ: cổng theo cửa (chỉ cược thật đúng cửa nổ mới chặn, Q9–Q10 của `THIET-KE-RONG-HO.md`).
- **2026-11-01** — Roulette có hũ Mô hình A (cổng theo cửa). Mini Slot và Trên Dưới chọn hũ thật riêng.
- **2026-11-05** — **bản 2** (chủ dự án duyệt): chia cả người thật theo cùng luật, nhà cái trả qua sổ cái, bỏ cổng chặn, thứ tự §7.
  Bỏ đề xuất trần thưởng theo cược + "đại gia ảo dồn cửa": hũ không tự nổ nên không cần pha loãng.
- **2026-12-13** — Tài Xỉu cổng đời B có hũ ảo bản 2, admin cho nổ (chủ dự án chọn "Theo đề xuất" cho Pha 3 đợt 1); Sunwin vẫn
  không hũ. Số quỹ (V576): đề xuất của làn, chờ chủ (lead hỏi 2026-12-14).
- **2026-12-14** — Tài Xỉu C4a (lead duyệt plan C4 có điều kiện): ví = `identity.player.kind = 1`; gốc góp = Σ khớp hai cửa gồm đám
  đông; đám đông chia theo tên của `crowd_chunk`; bước hũ trong savepoint. Compose ghi khoá 100 Tắt ở `&app-env` (Sunwin) và
  `&portal-env` (hai cổng); bật là commit riêng sau khi chủ chốt số và duyệt (§13.8).
- **2026-12-14** — Tài Xỉu C4b: `iJp`/`jpV` ở `1003`, `1013` đời B, sảnh hiện số như game đã kể (đóng lỗ lộ trước khi bật hũ — điều
  kiện của lead cổng). Giờ của `1013` in dạng `dd/MM/yyyy HH:mm:ss` (chữ mẫu của prefab là "dd/mm/yyyy"; client in thô).
- **2026-12-14** — Chủ dự án chốt số quỹ Tài Xỉu 100: mầm 50.000.000, góp 1% (100 phần vạn), **không trần**; gốc góp **tính cả đám
  đông** (giữ `TaiXiuJackpotRule.ContributionBase` của C4a). C4c ghi số vào V577 (V576 đã chạy trên cả ba DB, không sửa): dòng chưa
  ván nào cộng (`last_round_id` 0) về mầm mới, dòng đã cộng giữ số. Bật hũ vẫn là commit riêng, chủ duyệt riêng.
- **2026-12-17** — Phiếu B M3 (lead duyệt plan, cơ chế A): hũ Tài Xỉu 100 **tự nổ theo ảnh luật của client** (1-1-1 / 6-6-6 và số lần
  cược của cửa chẵn), bên cạnh nút nổ của admin. Lead chốt Q1–Q6 (§13.8). Auto thua rút xúc xắc trước bước hũ. V772: cột `origin`, hai
  CHECK, trigger chặn dòng chèn đã nổ mà không phải của luật. Phép đối soát `TaiXiuRulePopMatchesItsRound`, chỉ kiểm một chiều (§9).
- **2026-12-18** — Hũ Phụng của Xóc Đĩa 2009 (lead duyệt plan gói 3 làn Xóc Đĩa 2009): mô hình C — bát hũ 4 ô, p = 0,0657 (≈ 3 lần/ngày,
  hũ lúc nổ trung bình ≈ 1,8 tỷ), rút lúc khoá ván bằng RNG mật mã; lệnh admin ở cửa 7 "cửa bát"; ván sau ván nổ mở chậm 9,5 s; công tắc
  bật ở hai cổng lúc deploy. V803 / V804 (§13.9).

Nguyên văn bản 1 (cả Mô hình B, các mục B1–B5) còn trong git: `git show 5b76025:docs/THIET-KE-HU.md`.
- **2026-12-26** — Chủ dự án: hũ Tài Xỉu 100 **thôi tự nổ**, chỉ nổ khi admin đặt; Hũ Phụng 2009 cũng vậy. Bỏ luật M3 khỏi lúc khoá ván và
  notice M3-a; giữ phép kiểm các lần nổ cũ (§9, §13.8).
- **2026-12-26** — Tài Xỉu Live 2305 và Xóc Đĩa Live 2306 có hũ của cổng (lead giao theo lời chủ "cổng tự góp, chỉ nổ khi admin đặt"). Bỏ plan
  cũ chia lần nổ của nguồn (bước L5 của `cong/THIET-KE-LIVE-DOI-B.md`). Số quỹ lấy theo Tài Xỉu 100 và Xóc Đĩa 2009 (§13.10).
- **2026-12-27** — Chủ: Tài Xỉu Live và Xóc Đĩa Live lấy hũ thật của HITCLUB thay hũ tự góp. Lead duyệt hai bước: hiện số (V812), rồi trả tiền
  (để đóng tới khi đo xong). Nút nổ của admin ẩn trong lúc bàn hiện hũ HITCLUB (§13.10).
- **2026-12-27** — Lead chốt cách trả sau khi đo một lần nổ thật: 2306 nổ cùng kết quả, chia hũ của ván liền trước; 2305 và ca thiếu số thì trả khi lịch
  sử hũ tới, kèm dòng chat. Lịch sử khác số đã chia thì chỉ ghi lại. Lead đặt mốc bật; 2305 chờ một lần nổ thật (V813, §13.10).
- **2026-12-27** — Chủ: "cho bật chia hũ thật ở Xóc Đĩa Live trên cả Hitclub và Go88". 2306 trả từ 16:16 cùng ngày (§13.10).
