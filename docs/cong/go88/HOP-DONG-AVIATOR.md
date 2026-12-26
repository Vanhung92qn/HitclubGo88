# Hợp đồng dây — Aviator đời B (Go88, Hitclub; gid client 221, lối vào `vgmn_221`; mã chuẩn 2506)

Ngày: 2026-12-14 · Trạng thái: lead cổng đã chốt cả mười câu (mục 15) ngày 14/12. Mã (làn game-dot3 #6, nhánh `game/aviator2506`):
gói 1 ngày 2026-12-16 — luật theo bản, V670/V671, dây đời B (mục 2–7, 9); gói 2 ngày 2026-12-16 — bốn việc lead soát (V672, `Payout` theo
bản, ảnh chụp theo `Down`, A7), sảnh `10000`, REST mục 10; gói 3 ngày 2026-12-16 — V673 (lệnh rời trạng thái mở giữ hệ số tự chốt),
admin của 2506 (mục 14, việc 6); gói 4 ngày 2026-12-16 — bốn việc lead soát gói 3 (mục 14, việc 6).
Tình trạng từng việc: mục 14. Công tắc 2506 lead đã MỞ ở cả hai cổng sau triển khai main `3f7a8b15` (16/12). Hũ và bàn ảo BẬT ở cả hai cổng
theo chủ dự án 26/12 (đợt 4, chat 11): `Jackpot__Games__2506__Enabled`, `Aviator__Classic__Bots__Enabled` ở `deploy/compose.portal.yml`.

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Socket và định tuyến · 3 Vòng đời ván · 4 Lệnh lên · 5 Khung xuống (5.8 bàn ảo) ·
6 Hệ số và nhịp 100009 · 7 Không lộ điểm nổ · 8 Hũ · 9 Số dư · 10 REST và cấu hình · 11 Lỗi sẵn của client · 12 So với Sun Phụng ·
13 Hitclub khác gì · 14 Việc phải làm · 15 Câu hỏi cho lead cổng

**Nguồn** (đọc ngày 2026-12-14):
- Go88: repo client, nhánh `portal/go88-m1`, HEAD `b29a73f31`;
- Hitclub: repo client, nhánh `portal/hitclub-m1`, HEAD `d92db989d`;
- backend `main` `87d6ca40`.

Ký hiệu:
- **[ĐỌC]** — người lập mở đúng dòng đó ngày 2026-12-14. Dòng dẫn không gắn ký hiệu là [ĐỌC];
- **[ĐO]** — chạy lệnh hay tính bằng máy; lệnh hoặc kết quả ghi ngay đó;
- **[SUY]** — rút từ dòng đã đọc, chưa kiểm bằng client chạy thật;
- **[ĐỊNH NGHĨA]** — client không quy định; hợp đồng đề xuất, lead cổng duyệt.

Tài liệu liên quan:
- so luật hai cổng: [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §23; quyết định A20 ở cùng tệp (bảng câu hỏi);
- Sun Phụng (gid 506): hợp đồng [`../../HOP-DONG-AVIATOR.md`](../../HOP-DONG-AVIATOR.md), thiết kế họ
  [`../../THIET-KE-AVIATOR.md`](../../THIET-KE-AVIATOR.md) (luật thuần §3, đường tiền §6, người kể §8, cần gạt §15, hũ §17), khung hũ
  [`../../THIET-KE-HU.md`](../../THIET-KE-HU.md);
- trong thư mục này: socket mini, khung lỗi `cmd 1`, `317` ở `HOP-DONG-TAI-XIU.md` §1, §5 và `HOP-DONG-TREN-DUOI.md` §3.6; ba tuyến REST
  chung (lịch sử cược, xếp hạng, FAQ) ở `HOP-DONG-MINI-SLOT.md` §7; khuôn của hợp đồng này là `HOP-DONG-KENO.md`.

Viết tắt. Gốc `assets/scripts/`, trừ hai tệp của `assets/subgames/r_aviator/scripts/`:

| Viết tắt | Tệp Go88 | Hitclub |
|---|---|---|
| AC · BB | `T651/AviatorController.ts` · `T651/AviatorBoxBet.ts` | `T652/…`, cùng dòng |
| ARH · AM | `T651/AviatorRequestHandle.ts` · `T651/AviatorMessage.ts` | `T652/…`, cùng dòng |
| BBC · LCI | `T652/BoxBetClock.ts` · `T652/LSCAviatorItem.ts` | `T653/…`, cùng dòng |
| LSH · LSP | `T653/LSHAviator.ts` · `T653/LSPAviator.ts` | `T654/…`, cùng dòng |
| LUB · IUB | `T655/ListUserBetv2.ts` · `T655/ItemUserBetv2.ts` | `T656/…`, cùng dòng |
| TLH | `T656/TableCellLSHAviator.ts` | `T657/…`, cùng dòng |
| PBA · PLP | `subgames/r_aviator/scripts/T655/PopupBackAviator.ts` · `…/T655/PopupLSPAviator.ts` | `…/T656/…`, cùng dòng |
| RMC | `T607/RMCAviatorConfig.ts` | cùng tệp, cùng dòng |
| SLC | `T075/SlotLSCView.ts` | cùng dòng |
| PXH | `T611/PopupXepHangGame.ts` | cùng tệp, các dòng dẫn ở đây cộng 2 |
| CPM | `T641/CommonPrefabsManager.ts` | `T642/…`, khác dòng, ghi riêng |
| GCM · MCH | `T606/GameConfigManager.ts` · `T642/MessageCardGameHandler.ts` | GCM khác dòng · `T643/…` |
| JCM · MGD | `T588/JackpotConfigManager.ts` · `T606/MiniGameData.ts` | cùng dòng |

## 0. Phép đo hai cổng (chạy lại được)

Thư mục mã Aviator lệch một số giữa hai client: `T651`…`T656` của Go88 là `T652`…`T657` của Hitclub (`T651` của Hitclub là mã QR,
không liên quan). Chạy ở thư mục chứa hai bản checkout, tên `go88/` và `hitclub/`:

```bash
n=0; k=0
pair() { n=$((n+1)); cmp -s <(sed -E 's/T[0-9]{3}/T###/g' "$1") <(sed -E 's/T[0-9]{3}/T###/g' "$2") || { k=$((k+1)); echo "KHÁC $1"; }; }
for g in 651 652 653 654 655 656; do h=$((g+1))
  diff <(cd go88/assets/scripts/T$g && ls | grep -v '\.meta$') <(cd hitclub/assets/scripts/T$h && ls | grep -v '\.meta$') >/dev/null \
    || echo "DANH SÁCH KHÁC T$g/T$h"
  for f in $(cd go88/assets/scripts/T$g && ls | grep -v '\.meta$'); do pair "go88/assets/scripts/T$g/$f" "hitclub/assets/scripts/T$h/$f"; done
done
D=assets/subgames/r_aviator
diff <(cd go88/$D && find . -type f ! -name '*.meta' | sed -E 's/T[0-9]{3}/T###/g' | sort) \
     <(cd hitclub/$D && find . -type f ! -name '*.meta' | sed -E 's/T[0-9]{3}/T###/g' | sort) >/dev/null && echo "r_aviator: cùng danh sách"
while IFS= read -r f; do hf=$(cd hitclub/$D && find . -type f -path "./$(echo "$f" | sed -E 's/T[0-9]{3}/T*/g')" | head -1)
  pair "go88/$D/$f" "hitclub/$D/$hf"; done < <(cd go88/$D && find . -type f ! -name '*.meta' | sed 's|^\./||')
echo "đã so $n tệp, $k khác"
```

Kết quả ngày 2026-12-14 [ĐO]: cùng danh sách; **136 tệp** (20 tệp mã ở sáu thư mục `T###`; `r_aviator` 116 tệp: 8 `.ts`, 4 `.prefab`,
`R_Aviator/MainAviator.fire`, 91 `.png`, 12 tệp khác); **0 tệp khác**. Phép đo có thấy dữ liệu: bỏ bước thay `T###` thì cùng lệnh báo
**15 tệp khác** (chỉ khác đường import) [ĐO].

⇒ Dây Aviator của hai client giống hệt; mọi dòng dẫn ở đây đúng cho cả hai, theo bảng thư mục trên.

Ngoài mã Aviator [ĐO]:
- Hằng: `AVIATOR = 221` (MCH:108, Hitclub `T643/…:108`), `"vgmn_221"` (MCH:175, Hitclub :173; `T589/LobbyConstants.ts:57` cả hai).
- Ô sảnh `vgmn_221` trong `_frompack/configLobby.json` (Go88 :831, Hitclub :888): cả hai có `jackPotType: "SingleLarge"` (Go88 :843,
  Hitclub :901); khác biểu tượng, cờ `new`, toạ độ nhãn, `posYBonus` — ngoài dây.
- Bảng hũ `_frompack/configJackpotsNode.json`: dòng Aviator `gameIdJackpot "221"`, `mucCuoc ""` ở Go88 :206, :394, :602; Hitclub thêm :760.
- Tệp chung khác số dòng: PXH (+2), CPM, GCM, `T589/LobbyViewController.ts` (Hitclub −6 ở `onUpdateJackPot`).

## 1. Luật và quyết định

**Quyết định của chủ** (nguyên văn phiếu làn, chủ chốt 14/12):

> **A20 Aviator 221 — "Như Sun Phụng"**: hũ chia cho mọi cược của phiên theo tổng cược như Sun Phụng 506; mầm 50 triệu, góp 6,5 % (650
> phần vạn).

> Đính chính của chủ (14/12, nguyên văn): "nhưng mà aviator của go88 hitclub khác sunwin , của go88 hitclub là tàu bay 1,000X sẽ Nổ Hũ".

Và về luật nói chung: "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có thì theo ý của bạn , còn nó có bất
buộc theo nó không tự sửa".

**Lead cổng chốt phần còn lại** (14/12, nguyên văn): "chủ đã nói đúng một điều cho Aviator đời B, "tàu bay 1,000X sẽ Nổ Hũ"
(2026-12-14), và luật chung "ảnh luật không có thì theo ý lead". Aviator đời B không có ảnh luật (em đã xác nhận ở §23). Vậy phần còn
lại em chốt; em sẽ báo lại chủ để chủ biết." Các câu đã chốt ghi ở mục 15.

**Ảnh luật trong client: không có** [ĐO]:
- `resources/Help/` của cả hai client không có prefab Aviator. `showPopupHelpImage(221)` rơi vào nhánh `default` ⇒ "Tính năng sắp ra mắt!"
  (CPM:741-742, 806-807; Hitclub `T642/…`:762, 827).
- Menu trái của game có nút FAQ (`onClickFaq` trong `MainAviator.fire`, gắn component PBA) ⇒ `showPopupFAQRemote("aviator")` (PBA:59-65):
  nội dung **tải từ xa** theo khoá `aviator` của `popupFAQRemoteConfig` trong profile (CPM:1983-2021, Hitclub `T642/…`:2131; GCM:1255,
  Hitclub :1279). Client
  không mang ảnh hay chữ luật nào.
- Server có ảnh luật riêng cho khoá này từ 26/12 (chat 11 gói 3): `tools/faq-images/aviator.json`, chữ của mình, số ghim vào mã bằng
  `AviatorRulesImageTests`. Client luôn mở popup này ở khổ ngang nên chỉ có một ảnh. Bật cùng gói X
  (`SimmsJsonFaq.ReleaseLoadsRemoteImages`, 26/12).
- Nút trợ giúp trong popup lịch sử hũ (`onClickHelpHu`, LSH:105-108) không gắn vào nút nào: 0 lần trong `resources/Popup/PopupLSHAviator.prefab`.
- ⇒ Đính chính SO-LUAT §23: dòng "Không có ảnh hay popup luật" đúng về ảnh, nhưng client **có** một popup FAQ từ xa. Commit này sửa dòng
  đó.

⇒ Luật theo A20 và luật họ `Games.Aviator` (thiết kế §3): điểm nổ `CrashPoint` với phế 3 %, `Payout` làm tròn xuống, một giao dịch mỗi
lệnh. Phần riêng bản `Classic` (`ClassicRules`, `AviatorVersions` 2506):

| Điều | Client | Server |
|---|---|---|
| Đường cong | `calHeSo(ms) = e^(6e-5·ms)` (AC:645-647); `calTimeFly(odd) = round(ln(odd)/6e-5)` (AC:648-650) | `ClassicRules.Curve` = (0,06 / s; không hãm), số nguyên phần trăm, làm tròn xuống |
| Hệ số tối đa | **Client không chặn** [ĐO: `setStringHeSo` AC:598-620 không có trần; nhãn `toFixed(2)`] | Trần theo bản: `Classic` ×2.000; họ đang ghi cứng ×100 (`RateCurve.Most`), Sun Phụng giữ ×100 (lead chốt 14/12, câu 1) |
| Hai ô cược | `eid` 1 / 2; ô 2 mở bằng nút trong scene | như Sun Phụng |
| Tự chốt | 1,01–99,99: hai bánh xe 1–99 (BBC:25-30), ghép `aa.bb` (BB:485-507). Không chọn được phần lẻ ,00 | `BetAdmission.TryReadAutoRate` (101..9999) |
| Phỉnh | 5K / 50K / 500K / 5 tr, bấm lại cùng phỉnh thì cộng dồn (BB:431-453) [ĐO: `customEventData` của 8 nút `onClickBtnBet` trong `MainAviator.fire`] | — |
| Mức cược | Mặc định 10K lần vào đầu (AC:231); số dư < 1.000 thì không cược; thiếu tiền thì cược trọn số dư "Bạn đã đặt tất tay" (BB:361-370, 445-448) | `BetAdmission`: 1.000 … 100 tr mỗi ô mỗi ván |
| Hũ sáng | Hệ số **cục bộ** vượt `minOddToTriggerJackpot` (mặc định 1e3, AC:140; ghi đè bằng `eI.mOdd`, AC:222) ⇒ `showJackpotGlow` (AC:608-610) | `mOdd` = 1000 (đính chính của chủ) |
| Lệnh chưa chốt lúc nổ | Tô đỏ, "0" — kể cả ván nổ hũ (LUB:172-183; IUB:57-65, 101-107) | thua, kể cả ván nổ hũ (lead chốt 14/12, câu 4) |

## 2. Socket và định tuyến

| Hạng mục | Dây | Nguồn |
|---|---|---|
| Socket | Socket mini chung (URL, đăng nhập, ping, mã hoá JSON): như `HOP-DONG-TAI-XIU.md` §1 | ARH:14-16 |
| Khung lên | `["6","MiniGame","aviatorPlugin",{cmd,…}]`, type là **chuỗi** `"6"`, `cmd` là số | ARH:17-75 |
| Định tuyến | Theo plugin `aviatorPlugin` → mã chuẩn 2506. Thân không mang gid | [ĐỊNH NGHĨA] |
| Khung xuống | `[5,{cmd,…}]` → `MiniGameNode` → sự kiện `WS_RECIEVE_MINIGAME_MESSAGE` → AC chỉ nhận khi đang ở scene (`isInGameAviator`, AC:694-698) | AC:196-199 |
| Lọc trong game | `switch (i.cmd)` không lọc `gid` (AC:216-329) ⇒ không được có khung mini nào khác dùng mã 100000–100016 | [ĐO: grep `case`/`cmd ===` với các mã này trong `assets/scripts`, `assets/subgames`: 0 chỗ ngoài AM] |
| Ai nhận | Khung ván chỉ gửi cho socket đã đăng ký `100000`, tới khi `100001` hoặc mất socket | [ĐỊNH NGHĨA] |

Mã lệnh (AM:2-18): `100000` SUBSCRIBLE · `100001` UNSUBSCRIBLE · `100002` BETTING · `100003` CASHOUT · `100004` FETCH_BETTING_HISTORY ·
`100005` START_BETTING · `100006` START_CASHOUT · `100007` END_GAME · `100016` END_GAME_REAL · `100008` UPDATE_BETTING · `100009`
UPDATE_CASHOUT · `100010` CHAT · `100011` FETCH_SESSION_DETAIL · `100012` ADD_BATCH_BETTING · `100013` AUTO_BET · `100014`
FETCH_EVENT_HISTORY. `100004`, `100011`, `100012`, `100013` chỉ có trong enum: không ai gửi, không ai đọc [ĐO: grep `AviatorMessage.`] ⇒
không phục vụ.

## 3. Vòng đời ván

`gS` trên dây (AC:249): **2** đang nhận cược · **3** đang bay · **4** đã nổ. Client tự đếm ngược từ `tFB`, không tự chuyển pha: mọi pha do
khung server mở.

| Bước | Khung | Client làm gì | Nguồn |
|---|---|---|---|
| Mở ván | `100005 {sid}` | Đếm ngược `timeForBetting` (lấy từ `tFB` của `100000`); ô đang chờ "cược phiên sau" hay tự cược gửi `100002` ngay | AC:255-264, 365-407; BB:288-311 |
| Cược | `100002` trả người cược; `100008` cho mọi người | | §5.3, §5.4 |
| Đóng cược | — | Còn ≤ 0,4 s thì client tự thôi gửi: "Tạm dừng đặt cược" | BB:358-359 |
| Cất cánh | `100006 {eI?}` | Bắt đầu chạy hệ số từ 0 ms **ngay khi nhận** | AC:274-282, 408-420 |
| Bay | `100009` mỗi ≤ 500 ms | Đồng bộ đồng hồ bay theo `odd`; chốt của người khác (dù) | §6; AC:286-291, 436-470 |
| Nổ | `100007 {odd,…}` | Nổ máy bay, chốt nhãn hệ số, thêm vào dải lịch sử, đặt lại hai ô | AC:292-295, 493-500 |
| Kết ván | `100016 {odd,…}` | Tô đỏ lệnh chưa chốt; hoạt cảnh hũ nếu `iJp` | AC:296-299, 493-500; LUB:172-183 |
| Ván kế | `100005` | | |

**Nhịp** [ĐỊNH NGHĨA; lead chốt 14/12, câu 5]: cược 8 s (`tFB` 8.000) · đóng cược → cất cánh 1 s (client không có hoạt cảnh cất cánh; họ đang dùng
3 s cho Sun Phụng) · nổ → `100007` khi người kể đọc thấy ván đã quyết toán (§7) · `100016` sau `100007` 1 s (chỗ của `907` Sun Phụng) ·
`100016` → ván kế 3 s; ván nổ hũ thêm 4 s (§8). Một ván thường trung bình ≈ 8 + 1 + 16,15 + 1 + 3 ≈ 29 s [ĐO: §15 câu 2].

**Huỷ-hoàn** (host chết khi đang bay, thiết kế §9): không có điểm nổ để nói ⇒ không gửi `100007`. Người có lệnh được hoàn nhận
`[5,{cmd:1,mgs:"Phiên bị huỷ, đã hoàn cược"}]`; rồi `100005` của ván kế đưa mọi client về pha cược (AC:255-264 dừng nhãn hệ số, đặt lại
máy bay và hai ô, xoá danh sách) [SUY].

**Đá về sảnh**: client đếm số ván liên tiếp không cược (`countSession`), tới 20 thì tự về sảnh (AC:366-375); rời tab quá 180 s cũng về
sảnh (AC:532-554). Hành vi gốc, giữ.

## 4. Lệnh lên (`["6","MiniGame","aviatorPlugin",{…}]`)

| cmd | Thân | Khi nào | Nguồn |
|---|---|---|---|
| 100000 | `{cmd}` | Vào scene (AC:199); quay lại tab (AC:532-545); socket mở lại (AC:621-628) | ARH:51-56 |
| 100001 | `{cmd}` | Rời scene (AC:506). Không trả lời | ARH:57-62 |
| 100002 | `{cmd, b, sid, aid:1, eid}` | Cược không tự chốt. `b ≤ 0` thì client không gửi | ARH:17-28 |
| 100002 | `{cmd, b, sid, odd, aid:1, eid}` | Cược có tự chốt: `odd` = `parseFloat("aa.bb")`, 1,01–99,99 | ARH:29-41; BB:404-408, 485-507 |
| 100003 | `{cmd, sid, aid:1, eid}` | Bấm "Dừng" khi ô đã cược và đang bay | ARH:42-50; BB:381-383 |
| 100010 | `{cmd, mgs}` | Gửi chat | ARH:63-69 |
| 100014 | `{cmd}` | Mở lịch sử hũ | ARH:70-75; AC:757-761 |

Server đọc [ĐỊNH NGHĨA]:
- `b`: số nguyên xu, 1.000 … 100.000.000 (`BetAdmission`); không nguyên, ngoài khoảng ⇒ từ chối, chưa ghi gì.
- `sid`: phải là ván đang nhận cược (`100002`) hay đang bay (`100003`); khác ⇒ từ chối như hết giờ / đã nổ.
- `eid` ∈ {1, 2}; một ô một lệnh mỗi ván. `aid` bỏ qua (client luôn gửi 1).
- `odd`: đọc như **số thập phân** rồi nhân 100 phải ra số nguyên 101..9999 (`BetAdmission.TryReadAutoRate`); thiếu ô = không tự chốt.
- Khoá chống trùng của lệnh do server sinh theo `(ván, người, eid)` như Sun Phụng (thiết kế §6.1): client không gửi khoá.

## 5. Khung xuống (`[5,{cmd,…}]`)

### 5.1 `100000` — ảnh chụp cho người vừa đăng ký (AC:219-254)

Chỉ gửi cho đúng socket vừa gửi `100000`.

| Ô | Kiểu | Client đọc thế nào | Ta gửi |
|---|---|---|---|
| `sid` | số | Mã ván, nhãn `"#" + sid.toString()` (AC:223-224, 231) — **bắt buộc** | id ván, ≤ 2^53 − 1 |
| `gS` | 2 / 3 / 4 | Chọn nhánh (AC:249) | §3 |
| `rmT` | ms | Thời gian cược còn lại, chỉ dùng khi `gS` 2 (AC:225-226, 249) | `closes_at − bây giờ` |
| `tFB` | ms | Thời gian cược của **mọi** ván sau (AC:227-229, 262) | 8.000 |
| `op` | mảng | Mọi lệnh của ván, cả của mình (AC:231 → LUB:40-73); `op.length` dùng làm số người cược (AC:251) — **bắt buộc là mảng** | §5.4 |
| `b` | số | Tổng cược của ván (AC:251 → AC:659-666) | |
| `htr` | mảng `{odd}` | Dải hệ số các ván trước, cũ trước mới sau (LSP:35-59, giữ ≤ 50 ở LSP:67-69; popup hiện 49 ô, PLP:28-58); `gS` 4 thì phần tử **cuối** là ván vừa nổ (AC:249 → 475-492) — **bắt buộc là mảng**, không rỗng khi `gS` 4 | 50 ván gần nhất đã quyết toán, chỉ `odd` |
| `cH` | mảng `{fu, mgs}` | Lịch sử chat (`ChatController.loadChatHistory`, `T097/ChatController.ts:201-209`) — **bắt buộc là mảng** | như `HOP-DONG-TAI-XIU.md` §3.1 |
| `pP` | mảng `{b, eid, wm, aOdd}` | Lệnh **của mình** ván này, khi `gS` ≠ 4 (AC:231-247 → BB:245-268): `wm > 0` là đã chốt; `aOdd > 0` là mức tự chốt | §5.3 |
| `cCUCO` | ms | `gS` 3: **số mili giây đã bay**, không phải hệ số (AC:249 → `startGame(true, cCUCO)` → `setStringHeSo(ms)`, AC:408-411, 598-607) | `bây giờ − flying_at` |
| `tWA` | số | Tổng tiền thắng của ván tới giờ (AC:249-250) | §5.4 |
| `iJp` | bool | Bật ánh hũ ngay (AC:231) | §8 |
| `eI` | `{jp, mOdd}` | Số hũ (không chạy số) và mốc sáng hũ (AC:222). Có `eI` thì **phải có `mOdd`**: thiếu ⇒ mốc thành `undefined`, không bao giờ sáng | §8 |
| `iUC` | ms | Chỉ đọc khi profile bật `allowSetTimeHeSoByBE` (AC:221) | **không gửi** (§6) |

### 5.2 Nhịp ván (gửi mọi người đã đăng ký)

| cmd | Thân | Nguồn |
|---|---|---|
| 100005 | `{sid}` | AC:255-264 |
| 100006 | `{eI?:{jp}}` — số hũ sau phần góp của ván (chạy số 1 s) | AC:274-282, 699-706 |
| 100009 | `{odd, tWA, ps}` | §6; AC:286-291, 436-470 |
| 100007 | `{odd, tWA}` | AC:292-295, 493-500 |
| 100016 | `{odd, tWA, iJp?, etW?, eI?}` | AC:296-299, 493-500; §8 |

🔴 Bẫy của khung kết:
- **`odd` bắt buộc ở cả `100007` và `100016`**: `endGame` luôn gán nhãn `convertHeSo0(t.odd).toFixed(2)` (AC:494, 674-676); thiếu `odd` ⇒
  `undefined.toFixed` ⇒ TypeError, phần sau của hàm không chạy.
- `odd` của hai khung là **hệ số nổ** (`crash_rate / 100`).
- `iJp` gây hoạt cảnh hũ ở **mọi** khung có nó (AC:494) ⇒ chỉ gửi ở `100016` (§8), không bao giờ ở `100007`.

### 5.3 Tiền của chính mình (chỉ gửi đúng người)

| cmd | Thân | Client | Nguồn |
|---|---|---|---|
| 100002 | `{eid, b}` sau `COMMIT` của lệnh | Ô `eid` thành "đã cược"; nhãn số dư = `gold − b` (tự trừ, §9) | AC:265-270, 341-357 |
| 100003 | `{eid, uid, dn, b, odd, wm}` sau `COMMIT` của lệnh chốt | Ô `eid` về chưa cược; dòng "của tôi" hiện `b`, `odd.toFixed(2)`, `wm`, màu vàng (AC:283-285, 424-435 → LUB:126-132 → IUB:67-100) | |

- `odd` = hệ số chốt (`cash_rate / 100`, hai chữ số lẻ); `wm` = tiền về **gồm vốn** (`floor(b × cash_rate / 100)`), như `wm` của Sun Phụng
  (`HOP-DONG-AVIATOR.md` §5.3) [ĐỊNH NGHĨA].
- **Tự chốt do server chạy** (người lái, thiết kế §8.1) cũng gửi `100003` cho chủ lệnh: không có nó thì ô vẫn ở "đã cược", nút "Dừng"
  vẫn bấm được và chỉ nhận lời từ chối [SUY: BB:381-383] [ĐỊNH NGHĨA].
- Lệnh bị từ chối: khung lỗi §5.7, không gửi `100002` / `100003`.

### 5.4 Người khác

- **`100008 {ps, tB}`** (AC:271-273, 358-364 → LUB:74-110): `ps` = các lệnh **mới** từ khung trước, gộp 400 ms như `1955` của Sun Phụng;
  `tB` = tổng cược của ván. Dòng có `uid` của mình được đưa vào ô "của tôi" (LUB:96-104), dòng khác vào danh sách. Mỗi dòng:
  `{uid, eid, dn, b}`.
  - 🔴 `uid` **là chuỗi**: client gọi `t[n].uid.localeCompare(…)` (LUB:81, 113) và so `===` với `userID` (LUB:49) ⇒ số ⇒ TypeError hoặc
    không nhận ra dòng của mình. Cùng chuỗi `uid` lúc đăng nhập.
  - 🔴 **Không gửi `odd` cho lệnh chưa chốt**, kể cả lệnh tự chốt: IUB:41-45 hiện mọi `odd > 0` như đã chốt, và mức tự chốt của người
    khác là thứ không ai được thấy.
- **`100009 {odd, tWA, ps}`**: `ps` = các lệnh **vừa chốt** từ khung trước (của mọi người, kể cả mình: client thả dù cho mình, AC:444-465),
  mỗi dòng `{uid, eid, dn, b, odd, wm}` như `100003`. `tWA` = tổng `wm` mọi lệnh đã chốt của ván, gồm `ps` của khung này (AC:438-442).
  - 🔴 **`ps` luôn có, kể cả rỗng**: AC:444 đọc `t.ps.length` không kiểm.
- Dù của người khác không hiện vì profile không gửi `aviatorConfig` (`allowCreateNhayDu` mặc định `false`, RMC:3-13; AC:159-169, 447-464).

### 5.5 Chat `100010`

- Lên `{mgs}`; xuống mọi người đã đăng ký, **kể cả người gửi** (client không tự hiện dòng của mình: AviatorChatController chỉ gửi,
  `T651/AviatorChatController.ts:14-36`).
- Xuống `{c, fu, mgs}`: `c === 0` ⇒ dòng người chơi, `fu` là **chuỗi** tên hiển thị (so `localeCompare` với tên của mình để tô màu);
  `c` khác ⇒ dòng hệ thống chỉ có `mgs` (AC:300-321). Luật chat (độ dài, khoá chat, chống spam) dùng chung với chat Tài Xỉu đời B
  (`HOP-DONG-TAI-XIU.md` §3.6).

### 5.6 Lịch sử hũ `100014`

- Trả `{jpl:[{sid, jpa, tfeg, ps:[{dn, jpa}]}]}` (AC:322-324, 762-776 → LSH:46-49 → TLH:26-59):
  - `sid` ván, `jpa` tiền nổ (tổng), `tfeg` chữ giờ in nguyên văn (TLH:30) ⇒ `dd/MM/yyyy HH:mm:ss` giờ nghiệp vụ như `T` của `1013` Tài Xỉu
    [ĐỊNH NGHĨA];
  - `ps` từng suất `{dn, jpa}`; client tự sắp theo `jpa`, hiện 5, nút "xem thêm" hiện nốt (TLH:31-52, 68-86).
- 🔴 **`jpl` luôn là mảng**: client gọi `showPopupLichSuHu(i.jpl)` mà không kiểm (AC:323); `undefined` ⇒ TypeError ở LSH:81.
- Client tự chia trang, 1 lần nổ mỗi trang [ĐO: `numItemPerPage: 1` trong `resources/Popup/PopupLSHAviator.prefab`] ⇒ server gửi tối đa
  20 lần nổ gần nhất, mới trước, chỉ ván đã kết (như `1963` Sun Phụng, thiết kế §17.4) [ĐỊNH NGHĨA].

### 5.7 Khung lỗi `[5,{cmd:1, mgs}]` (hai chữ mới: lead duyệt 14/12, câu 6)

AC bỏ qua (AC:325-326); `MiniGameNode` hiện `mgs` thành popup. Quy tắc chung (không gửi `c`, mã `c` cấm dùng): `HOP-DONG-TREN-DUOI.md`
§3.6. Chữ đề xuất — dùng lại chữ của chính client khi có [ĐỊNH NGHĨA, người chơi thấy ⇒ câu hỏi 6]:

| Tình huống | Chữ | Chữ của client ở đâu |
|---|---|---|
| Cược ngoài pha nhận, `sid` cũ | "Tạm dừng đặt cược" | BB:359 |
| Thiếu tiền | "Bạn không đủ tiền đặt cược, xin vui lòng nạp thêm" | BB:186, 300, 363, 374 |
| Dưới mức, vượt trần, ô đã cược | "Số tiền cược không hợp lệ" | BB:376 |
| `eid`, `odd` sai | "Dữ liệu không hợp lệ" | Sun Phụng §9 |
| Chốt khi chưa bay | "Máy bay chưa cất cánh" | mới |
| Chốt khi đã nổ, `sid` cũ | "Máy bay đã nổ" | mới |
| Quá nhịp | "Thao tác quá nhanh, vui lòng thử lại." | Sun Phụng §9 |
| Ván bị huỷ | "Phiên bị huỷ, đã hoàn cược" | Sun Phụng §9 |

Mọi `100002`, `100003` đều có trả lời (nhận hay khung lỗi), không bao giờ im lặng.

### 5.8 Bàn ảo (người chơi ảo)

Tên đám đông (kind 3) hiện trong danh sách cược như người thật; chỉ hiển thị: không ví, không dòng cược, không bút toán.
- **Dây không thêm gì**: người ảo đi chung `ps` của `100008` / `100009`, `tB`, `tWA` và ảnh chụp `100000` với lệnh thật; `uid` là id thật
  của tên đó, dạng chuỗi. Chỗ trộn duy nhất: `AviatorClassicNarrator.ReadBetsAsync`.
- **Kế hoạch một ván** (`AviatorClassicVirtualPlan`) vẽ một lần lúc ván mở, thuần theo số ván và ai đang ở bàn, nên host khởi động lại giữa ván
  vẫn hiện đúng như cũ: 60 % số khách cược, một phần tư cược cả hai ô, mức 1K–5M, đặt trong 90 % đầu giờ cược.
- 🔴 **Người ảo không biết điểm nổ**: hệ số dừng của mỗi lệnh rút riêng từ đầu (35 % là số tròn 1,1–20; còn lại quá nửa dưới 1,8). Chỉ báo "đã
  dừng" khi một lần đọc còn thấy máy bay sống ở hệ số đó; `Down` thì thôi báo. Lúc quyết toán: hệ số dừng ≤ điểm nổ là đã dừng (cùng luật
  với lệnh tự chốt thật), còn lại là thua, kể cả ván nổ hũ.
- **Bao nhiêu người**: dòng 2506 của cài đặt bot (V990, trang "Bot & bàn ảo"): 40 khách quen mọi giờ, thêm tới 160 khách lúc đông.
- **Hũ**: tiền cược ảo góp vào hũ như tiền thật, và ván nổ chia cho cả người ảo (`AviatorClassicVirtualTable.ShownToTheClose`, §8). Host chưa
  biết bàn đang có ai thì trả `null`: ván đó không góp và không quyết lệnh nổ, để người thật không nhận phần của khách.
- **Chat ảo** (`AviatorClassicGuestChatter`, chủ 26/12): khách nói về lệnh vừa đặt, hệ số vừa dừng, máy bay lên cao sau khi mình đã rút, ván
  vừa thua hay thoát sát nút, hũ vừa nổ, và chuyện vu vơ. Chỉ nói về thứ đã kể ra dây (`AviatorClassicNarrator.Seen`), chậm 1–4 giây như
  người gõ. Dòng ghi vào `game.chat_message` như của người thật nên đi chung `100010` và `cH`: người mới vào thấy 15 câu gần nhất.
  - Câu ghép từ mảnh (`AviatorClassicChatLines`), gõ theo tay riêng của từng khách (`ChatHand`: có dấu hay không, viết tắt, lỡ tay); tối đa 40
    ký tự như ô nhập của client (`T097/ChatController.ts:67`). Client không có câu nhanh cho game này (`T651/AviatorChatController.ts`).
  - Một câu không lặp trong 10 phút, một khách nghỉ 40 giây giữa hai câu; trần theo dòng 2506 của cài đặt bot (900 câu/giờ).
  - Client ẩn câu có từ 7 "chữ số" (tính cả số viết chữ) và ẩn luôn người đó 10 phút (`T024/CheckContentChatInvalid.ts`): câu ảo luôn dưới mức này.

## 6. Hệ số và nhịp `100009`

- Client tự chạy hệ số: mỗi 0,05 s cộng 50 ms vào đồng hồ bay rồi vẽ `calHeSo` (AC:598-611). Mỗi `100009` đặt lại đồng hồ bằng
  `calTimeFly(odd)` và đặt `timeNoNetWork = 0` (AC:286-291, 437-438).
- **Ngưỡng đứng**: không có khung mới thì client chỉ chạy thêm tối đa `timeWaitMoveNextHeSo` = 1 s rồi **đứng** (AC:137, 604): đúng
  20 bước × 50 ms [ĐO: Node, cộng `0.05` 20 lần ra `1.0000000000000002`]. Giá trị này chỉ đổi qua `aviatorConfig` của profile
  (RMC:14-17; AC:159-169) và `iUC` (AC:221, 275) khi bật `allowSetTimeHeSoByBE` ⇒ profile **không gửi** `aviatorConfig`, server **không
  gửi** `iUC` [ĐỊNH NGHĨA].
- ⇒ Server gửi `100009` **mỗi ≤ 500 ms** suốt chuyến bay (một nửa ngưỡng đứng, chừa trễ mạng) [ĐỊNH NGHĨA]. Sun Phụng kể 1–2,5 s một khung:
  không dùng lại nhịp đó được.
- `odd` = `RateCurve.AtMs(bây giờ − flying_at) / 100`, hai chữ số lẻ, số JSON (`1.05`). Client đổi ngược ra thời gian bằng `calTimeFly`;
  làm tròn xuống hai chữ số làm client chậm hơn server tối đa `ln(1 + 0,01/odd)/0,06` s (≈ 166 ms ở ×1,00; ≈ 17 ms ở ×10) [ĐO: Node,
  mọi ms từ 0 tới 130.000: client chậm 0–165 ms, không bao giờ nhanh hơn].
- Bài kiểm (chốt kiểm của phiếu): với mọi ms của chuyến bay, `calTimeFly(odd)` của client nằm trong `[ms − 166, ms]`
  [ĐỊNH NGHĨA]; đột biến đổi tốc độ đường cong ⇒ đỏ.
- 🔴 **Hệ số vượt quá điểm nổ trên màn hình**: giữa lúc máy bay nổ và lúc `100007` tới, client vẫn chạy tiếp tối đa 1 s ⇒ có thể hiện cao
  hơn điểm nổ tới `e^0,06` = 1,0618 lần [ĐO]. Hệ quả cho mốc hũ: §8.

## 7. Không lộ điểm nổ

Như Sun Phụng (thiết kế §8.3), cùng bản ghi người kể `AviatorRoundView` của họ:
- Trước khi ván ở trạng thái đã quyết toán: không khung nào mang `crash_rate`, `crash_at`, `crash_ms`; `100009 odd` ≤ hệ số thật lúc đọc.
- `100007` chỉ gửi khi người kể đọc thấy ván đã quyết toán.
- `100000` của ván đang bay: `cCUCO` là chuyến bay tới **lần nhìn cuối còn thấy máy bay sống** (đồng hồ DB của lần đọc chưa `Down`),
  không chạy tiếp theo đồng hồ của host. Quyết toán trễ (máy bay đã qua giờ nổ mà ván chưa quyết toán) hay vòng nhìn bị trễ không làm ảnh
  chụp kể quá điểm nổ, và không thắp `iJp` giả ở ván thường dừng ×900 (lead soát gói 1, 16/12; `AviatorClassicNarrator.PhaseOf`).
- Lời từ chối không mang điểm nổ; không log điểm nổ trước khi nổ.
- Mức tự chốt của người khác không ra dây (§5.4).
- Bài kiểm: cùng hạt giống, hai điểm nổ khác nhau ⇒ mọi khung trước `100007` giống nhau từng byte (trừ `odd` của khung `100009` sau điểm
  nổ sớm hơn, vốn không bao giờ được gửi); đột biến gửi điểm nổ sớm ⇒ đỏ.

## 8. Hũ

**Client có gì** [ĐỌC]:
- Số hũ: `eI.jp` ở `100000` (đặt thẳng), `100006`, `100007`, `100016` (chạy số 1 s) (AC:222, 279, 494, 699-706).
- Ánh hũ: hệ số **cục bộ** > `minOddToTriggerJackpot` (AC:608-610), hay `iJp` ở `100000` (AC:231). Ánh tắt khi `100005` / `100000`
  (AC:231, 259, 707-715).
- Kết ván có `iJp` ⇒ hoạt cảnh chúc mừng chạy số từ **số hũ client đang giữ** (`currentJackpotValue` đọc trước khi `eI.jp` của cùng khung
  được áp: AC:494, 738-756), dài ≈ 3,1 s; `etW.bM` ⇒ "Thắng hũ: …" ≈ 3,25 s (AC:716-724).
- `100005` tắt ngay hoạt cảnh chúc mừng (AC:258) ⇒ nghỉ sau ván nổ hũ phải dài hơn hoạt cảnh: thêm 4 s [ĐỊNH NGHĨA].
- Không có chữ nào về ai được chia; lệnh chưa chốt bị tô đỏ cả ở ván nổ hũ (§1).

**Luật** (A20 + đính chính): `mOdd` = 1.000 ⇒ máy bay qua ×1.000 là nổ hũ; chia cho mọi cược của phiên theo tổng cược của từng người;
mầm 50 tr, góp 650 phần vạn. Khung chung: Mô hình A bản 2 (`THIET-KE-HU.md`), như Sun Phụng thiết kế §17. Ván thường dừng ≤ ×900; ván nổ
chỉ có khi admin đặt lệnh, điểm nổ `max(số rút, ×1.197,27)` (lead chốt 14/12, câu 2 (i)).

🔴 **Khác Sun Phụng J6** (lead chốt 14/12, câu 4): lệnh chưa chốt của ván nổ hũ **thua**, không trả ở điểm nổ. Lý do: client đời B tô
chúng đỏ, tiền thắng "0" lúc kết ván, kể cả ván nổ hũ (`endGame` LUB:172-183 gọi `setColorFail` khi `winMoney` = 0; IUB:57-65 tô
đỏ khi `wm` rỗng hay ≤ 0; `setColorFail` IUB:101-107 ghi "0"); client Sun Phụng vẽ chúng thắng (thiết kế §17.2 J6). Trả chúng thì
màn hình hiện thua mà sổ cái ghi thắng. Suất hũ vẫn chia cho mọi cược của phiên theo tổng cược (A20), kể cả người có lệnh thua.

**Dây** [ĐỊNH NGHĨA]:
- `100000`: `eI {jp, mOdd: 1000}` — `jp` là số hũ **như game đã kể** (thiết kế §17.4: ván nổ còn bay thì vẫn là số trước khi nổ); `iJp`
  = ván đang bay và hệ số của `cCUCO` (§7: lần nhìn cuối còn thấy máy bay sống) > 1.000.
- `100006`: `eI {jp}` = số hũ sau phần góp của ván, tức số sẽ nổ nếu ván này nổ.
- `100007`: không có trường hũ.
- `100016` của ván nổ hũ: `iJp: true` và `eI {jp}` = số hũ mới (sau khi về mầm), gửi mọi người; `etW {bM}` = suất của người nhận,
  **chỉ gửi đúng người có suất** (như `ps` của `908` Sun Phụng). Gửi sau `COMMIT` của các suất.
- Hũ tắt (công tắc hũ của 2506 đóng): không gửi `eI` ở mọi khung; client giữ mốc mặc định 1e3.
- **Sảnh** (`10000`, chung lớp hũ sảnh đời B, `HOP-DONG-TREN-DUOI.md` §6.2): một dòng `{gid: 221, b: 0, aid: 1, J}`, phương ngữ ánh xạ
  2506 ↔ 221. Dòng này nuôi nhãn số dưới biểu tượng (`jackPotType "SingleLarge"`, `jackpotKeys` rỗng, `indexKey "0"`: JCM:29, 94-97;
  `T589/LobbyViewController.ts:1084-1149`, Hitclub :1078-1143) và các dòng Aviator của bảng hũ (`mucCuoc ""` khớp mọi `b`:
  `T588/JackpotContent.ts:43`). MGD:110-135 ghi đè theo `(gid, b, aid)` ⇒ luôn cùng `b`. Chỉ khi hũ 2506 bật
  (`AviatorClassicJackpot.On`) và công tắc 2506 mở — công tắc đọc **trong cùng câu** với số hũ (`GameSwitchStore.IsOpen`, lead 16/12);
  số là số như game đã kể (`AviatorHistoryStore.ReadLobbyPoolAsync`, cùng biểu thức với `100000`).
- 🔴 **Cửa hũ công khai của Api** (danh sách hũ sảnh, lịch sử nổ) không có 2506 (`PublicJackpots.ToldAtTheTableAlone`): lần nổ chốt lúc cất
  cánh, danh sách đọc thẳng bể nên sẽ lộ ván nổ trước cả chuyến bay. Client đời B không đọc hai cửa này.
- Lịch sử: `100014` (§5.6). Tab hũ của bảng xếp hạng không áp dụng: Aviator đi nhánh đua top (§10).

## 9. Số dư

- Như mọi game đời B: `[5,{cmd:317, As:{vip,gold,chip,safe}}]` trên **socket card** sau `COMMIT` của mỗi lệnh cược, mỗi lần chốt, quyết toán
  ván (suất hũ) và huỷ-hoàn (`HOP-DONG-TAI-XIU.md` §5). AC vẽ nhãn số dư bằng hoạt cảnh từ số cũ tới `gold` mới khi nhận `310` / `317`
  (AC:330-337).
- `100002` tự trừ: nhãn = `gold − b` (AC:268, 353) với `gold` là số client đang giữ. `317` của lệnh đó tới **trước** `100002` ⇒ nhãn bị trừ hai
  lần tới khung số dư kế (lỗi A1). Server gửi `100002` ngay sau `COMMIT` trên socket mini; `317` đi qua outbox nên thường tới sau [SUY]; vá
  client ở A1.
- Client dùng `gold` để chặn trước khi cược (BB:361-374, 434-448): `317` kịp thời thì ít lời từ chối "thiếu tiền".

## 10. REST và cấu hình

| Thứ | Client | Ta |
|---|---|---|
| Lịch sử cược (menu → LSC) | `LSC/LSCAviator` → `SlotLSCView.showData("vgmn_221")` (PBA:80-100) ⇒ `GET {bet_history_url}/?from=&size=5&game_id=vgmn_221`, có `X-TOKEN` (SLC:57-76) [ĐO: `numItemPerPage: 5` trong `resources/LSC/LSCAviator.prefab`] | Tuyến C7a (`HOP-DONG-MINI-SLOT.md` §7.1) thêm nhánh `vgmn_221`, dòng ở bảng dưới |
| Xếp hạng (menu → Rank) | `showPopupXepHangGame(221)` (PBA:73-79). `vgmn_221` không thuộc `isEnableChooseType` mà thuộc `isEnableChooseDate` (PXH:358-363) ⇒ `POST {dua_top_tx}?type=turnover&from=0&size=20&gid=vgmn_221&date=DD/MM/YYYY`, ngày theo giờ máy client (PXH:416, 461, 559-565) | Tuyến C7b (`HOP-DONG-MINI-SLOT.md` §7.3) thêm nhánh `vgmn_221`: ròng của **ngày đã chọn** trên các ván 2506 đã quyết toán; đọc `date` và trả `date`/`next`/`prev` (mục 10.1; lead chốt 14/12, câu 8). Từ 26/12 bảng có cả người ảo (`../../THIET-KE-QUAN-LY-BOT.md` §16.4), của đúng ngày đã chọn |
| FAQ (menu → FAQ) | `showPopupFAQRemote("aviator")` (PBA:59-65) | Ảnh luật của ta, khoá `aviator` (từ gói X 26/12; trước đó popup "Không thể kết nối đến máy chủ. Xin Thử lại!", CPM:2019-2021). Câu hỏi 7 |
| `aviatorConfig` | RMC:14-17, đọc ở AC:159-169 | Không gửi (§6) |

**Dòng lịch sử cược** (`_source`, LCI:30-94; SLC:111-125 thêm `sessionId = _source.id`) [ĐỊNH NGHĨA, theo C7a]: mỗi dòng một lệnh của
ván đã quyết toán hoặc huỷ-hoàn, mới trước.

| Ô | Ta gửi | Client hiện |
|---|---|---|
| `id` | id ván (`sid`) | cột "Phiên" (LCI:32) |
| `created_time_ts` | epoch mili giây lúc cược | `convertTimeToString` (LCI:33) |
| `game_stake` | `b` | cột "Tổng Cược" (LCI:34) |
| `game_winlost` | ròng: `wm − b` (thắng), `−b` (thua), 0 (hoàn) | `+` xanh / đỏ / "Hoà" (LCI:51-73) |
| `game_ticket_status` | `Win` / `Lose`; hoàn: `REFUND` | `REFUND` ⇒ "Huỷ" (LCI:81-93) |
| `game_your_bet` | **chuỗi** JSON `{"sessionId": sid, "pEOd": 2.35, "jackpot": suất}`: `pEOd` chỉ khi đã chốt; `jackpot` = suất hũ **của chính lệnh đó**, chỉ khi lệnh có suất (mục 10.2; lead chốt 14/12, câu 9) | "Hệ số ngừng bay", biểu tượng "Thắng hũ" (LCI:35-50). `JSON.parse` không `try` ⇒ phải là JSON hợp lệ |
| `amount_after` | không gửi (như C7a) | "-" (LCI:74-80) |

### 10.1 Xếp hạng: chọn ngày

Client **có** bộ chọn ngày [ĐỌC, ĐO]:
- Nút `DateTimeInfo` (nhãn `lbDate`, nút `ButtonPrev`, `ButtonNext`) nằm trong popup, **ẩn sẵn** ở cả ba prefab
  (`resources/Popup/PopupXepHangGame.prefab`, `_frompack/PopupXepHangGame.prefab`,
  `resources/Popup/PopUpXepHangGame/PopupXepHangGame_portrait.prefab`) [ĐO: đọc JSON prefab, `_active: false`].
- `showRank` chỉ bật nó khi câu trả lời có **đủ ba khoá** `date`, `next`, `prev` (`hasOwnProperty`, PXH:757-775), và `data` không rỗng.
  `next` / `prev` = `null` thì khoá nút tương ứng.
- `ButtonPrev` / `ButtonNext` gọi `onShowRankNormalPrevClick` / `onShowRankNormalNextClick` (PXH:677-690) ⇒ `requestRanking(gid,
  prev|next)` ⇒ `&date=<chuỗi server đã gửi>` (PXH:416). Lần mở đầu gửi ngày theo **giờ máy client**, dạng `DD/MM/YYYY`
  (`getFormattedDate`, PXH:559-565).

Server [ĐỊNH NGHĨA; lead chốt 14/12: "Có bộ chọn ngày ⇒ tôn trọng `date` trong khoảng server cho phép, ngày tính theo múi giờ nghiệp vụ"]:
- Khoảng cho phép: **hôm nay và 6 ngày trước** (7 ngày nghiệp vụ, `Asia/Ho_Chi_Minh`). Ngày tính qua **một chỗ duy nhất** của nền
  tảng (`BusinessCalendar`, CLAUDE.md quy tắc 14); không tự đọc múi giờ (lead chốt 14/12).
- `date` đọc chặt dạng `dd/MM/yyyy`. Thiếu, sai dạng, hay ngoài khoảng (vd. máy client lệch múi giờ, qua nửa đêm sớm hơn) ⇒ dùng
  **hôm nay**; câu trả lời mang ngày thật nên nhãn luôn đúng.
- Luôn trả đủ ba khoá, cùng dạng `dd/MM/yyyy`: `date` = ngày đã dùng; `next` = ngày sau, `null` nếu `date` là hôm nay; `prev` = ngày
  trước, `null` nếu `date` là ngày đầu của khoảng.
- Dòng và thứ tự như C7b (ròng > 0, nhiều nhất trước, tối đa 20; `uid`, `username` = `fullname` = tên hiển thị). Không gửi `event`.
- Bài kiểm: hôm nay, ngày giữa, ngày đầu khoảng (`prev` null), ngày ngoài khoảng (về hôm nay), sai dạng; mốc nửa đêm theo
  `Asia/Ho_Chi_Minh` bằng `TimeProvider` giả. Đột biến bỏ kẹp khoảng ⇒ đỏ.
- Ngày rỗng: client có lỗi A6 (mục 11).

### 10.2 Lịch sử cược: suất hũ theo lệnh

Lead chốt 14/12 (câu 9, nguyên văn): "`jackpot` ở mỗi dòng là suất của CHÍNH cược đó, không chép tổng suất của người vào mọi dòng. Cộng
các dòng phải ra đúng tổng người đó nhận, có bài kiểm."

[ĐỊNH NGHĨA] Lõi hũ chia **theo người** (A20, `THIET-KE-HU.md` §5: một người một suất theo tổng cược). Lịch sử cược tách suất đó ra
các lệnh của người ấy theo tiền cược, **cùng phép chia của lõi** (`JackpotShares.Split`, `THIET-KE-HU.md` §5: làm tròn xuống, phần
lẻ chia từng xu cho phần dư lớn nhất; bằng nhau thì cược lớn hơn, rồi `eid` nhỏ hơn). Không đổi số tiền người đó nhận, chỉ đổi cách
hiện. Ví dụ suất 1.000.001, hai lệnh 100.000 (`eid` 1) và 200.000 (`eid` 2): làm tròn xuống được 333.333 (dư 0,67) và 666.667 (dư
0,33), thiếu 1 ⇒ dòng `eid` 1 hiện 333.334, dòng `eid` 2 hiện 666.667; cộng lại 1.000.001.
- Bài kiểm: tổng `jackpot` các dòng của một người trong một ván = suất người đó trong sổ (bút toán `JackpotPop`); người một lệnh
  ⇒ trọn suất. Đột biến chép trọn suất vào mọi dòng ⇒ đỏ.

## 11. Lỗi sẵn của client

| # | Lỗi | Nguồn | Đề xuất |
|---|---|---|---|
| A1 | `317` của một lệnh tới trước `100002` ⇒ nhãn số dư bị trừ hai lần tới khung số dư kế | AC:268, 353, 330-337 | Server gửi `100002` ngay sau `COMMIT`; vá client bỏ phép trừ tại chỗ, chỉ vẽ theo `310`/`317`: đã vá 26/12, gói Y (`VA-CLIENT.md`) |
| A2 | Cược bị từ chối ⇒ nút phỉnh và nút cược của ô bị khoá (BB:409), có thể tới lúc cất cánh (mở lại ở BB:319-326) [ĐO 26/12, bản build gói X: khoá thật; cược hẹn trước còn tự gửi lại mỗi ván] | BB:356-414 | Không mất tiền. Vá client mở lại ô khi nhận khung lỗi: đã vá 26/12, gói Y |
| A3 | Mất socket > 60 s khi đang bay mà ô còn cược ⇒ gọi popup "Vui lòng thử lại" **mỗi 0,05 s** [ĐO 26/12: 17–18 lời gọi trong 1 s] | AC:612-616; AC:689-693 chỉ rời scene khi không còn cược | Vá client hiện một lần mỗi đợt mất mạng: đã vá 26/12, gói Y |
| A4 | FAQ `aviator` không có nội dung ⇒ popup lỗi | PBA:59-65 | Hết từ gói X 26/12: khoá `aviator` có ảnh luật của ta (mục 9, hàng FAQ) |
| A5 | Tự chốt không chọn được phần lẻ ,00 (vd. ×2,00) | BBC:25-30; BB:494-500 | Hành vi gốc, giữ |
| A6 | Xếp hạng, ngày **rỗng**: nhánh rỗng của `showRank` khoá `ButtonPrev` và không lưu `prev`, cũng không bật `DateTimeInfo` (chỉ nhánh có dòng bật). Hôm nay chưa ai thắng ⇒ lần mở đầu không có bộ chọn ngày, không xem được hôm qua; lùi tới một ngày rỗng ⇒ kẹt, chỉ còn `ButtonNext` | PXH:812-829; PXH:757-759 | Vá client: nhánh rỗng bật `DateTimeInfo` và đặt `prev` / `next` như nhánh có dòng: đã vá 26/12, gói Y (lead duyệt 14/12, câu 10) |
| A7 | Nhãn "tổng thắng" nhảy lên rồi lùi lại: `updateCashOutResponse` đặt `curTongThang` = `tWA` (đã gồm `ps` của khung, mục 5.4) rồi vẫn cộng `ps[n].wm` của chính khung đó, nên biến lệch lên `Σ wm`. Khung kế chạy số từ con số lệch đó về `tWA` mới. Chỉ là hiển thị, không mất tiền | AC:436-445 | Vá client: bỏ phép cộng `ps[n].wm` khi khung có `tWA`: đã vá 26/12, gói Y |

## 12. So với Sun Phụng ([`../../HOP-DONG-AVIATOR.md`](../../HOP-DONG-AVIATOR.md))

| Điều | Go88 / Hitclub (2506) | Sun Phụng (506) |
|---|---|---|
| Socket | Socket mini chung, `["6","MiniGame","aviatorPlugin",…]`, JSON | WebSocket riêng `ws_aviator`, zone `XGame`, `SunPhungPlugin` (Sunwin §2) |
| Vào bàn | `100000` → ảnh chụp riêng | `1950` → `202` + `100` |
| Nhịp | `100005` / `100006` / `100009` ≤ 500 ms / `100007` / `100016` | `904` / `912` / `914` 1–2,5 s / `907` |
| Đường cong | `e^(0,06 t)`, client ghi cứng | `exp(0,058 (1 − 0,0001 t) t)`, `gsr` |
| Hệ số tối đa | client không chặn; mốc hũ ×1.000 | ×100 (ảnh luật) |
| Chốt | `100003 {sid,eid}` → `100003 {eid,uid,dn,b,odd,wm}` | `1952 {eid}` → `1952 {uid,dn,rs,wm,eid,m}` |
| Tự chốt | `odd` số thực trong `100002` | `mul` |
| Người khác chốt | `100009 ps` | `1955`, `902` |
| Số dư | `317` socket card, client tự trừ lúc cược (A1; bỏ ở gói Y) | `m` trong `900`/`1952` + `100` |
| Hũ nổ khi | máy bay qua ×1.000 | phượng nhặt 5 lông |
| Lệnh chưa chốt, ván nổ | client tô thua (câu hỏi 4) | thắng ở điểm nổ (J6) |
| Lịch sử hũ | `100014` → `jpl` | `1963` |
| Lịch sử cược, xếp hạng | REST chung C7a / C7b | khung `1954`, `1962`… (Sunwin §5.5) |
| Hũ sảnh | `10000` | `jackpot/all` |
| Lời từ chối | `[5,{cmd:1,mgs}]`, chữ §5.7 | `{cmd:1,mgs}`, chữ Sunwin §9 |

Giống, dẫn về chứ không chép: luật thắng/thua, làm tròn, đường tiền một giao dịch mỗi lệnh, trọng tài chốt lời bằng đồng hồ DB (thiết kế
§3.3, §6, §7); host chết (§9); ba cần gạt (§15). 🔴 Dây Sun Phụng 506 giữ nguyên từng byte: bản ghi vàng của nó phải xanh sau mọi bước.

Sun Phụng còn một chỗ cùng hình với lỗi đã vá cho 2506 ở gói 2 (§7): `AviatorSunPhungNarrator.PhaseOf`
(`backend/src/Platform.GameHost/Games/Aviator/SunPhung/AviatorSunPhungNarrator.cs:709`) tính chuyến bay theo đồng hồ, không dừng ở lần
nhìn cuối còn thấy máy bay sống. Lead không giao (16/12): ở repo này 506 không chạy ván ở cổng nào (công tắc đóng, client Hitclub/Go88
không có đường vào) ⇒ để nguyên; cổng nào mở 506 thì vá chỗ này trước.

## 13. Hitclub khác gì

Không khác gì trên dây [ĐO, mục 0]. Khác thư mục (`T###` + 1 cho mã Aviator), số dòng của các tệp chung (PXH +2, CPM, GCM,
`LobbyViewController` −6), hằng `"vgmn_221"` ở MCH:173 thay :175, và bố cục ô sảnh. Hitclub có thêm một dòng Aviator trong bảng hũ
(`configJackpotsNode.json:760`): cùng dữ liệu `10000`, không cần gì thêm.

## 14. Việc phải làm

Server (plan Pha 2 riêng, lead duyệt trước khi viết mã; migration thật: V670–V673, EF `20261220060000`, `20261220061000`,
`20261220062000`, `20261220063000`).
Tình trạng 2026-12-16: 1, 2, 3, 7 xong (gói 1); 4 (cả `10000`) và 5 xong (gói 2); 6 xong (gói 3, kèm V673: lệnh rời trạng thái mở —
thua, chốt, hoàn — giữ hệ số tự chốt). Gói 2 kèm bốn việc lead soát:
V672 (lệnh tự chốt máy bay đã tới không bao giờ ghi thua, kèm phép đối soát), `Payout.Won` nhận bản và từ chối hệ số quá trần của bản,
ảnh chụp `100000` không vẽ chuyến bay quá lần nhìn cuối còn thấy máy bay sống (§7), A7 (§11). Nhịp thật: `100008` gộp 400 ms, `100009` mỗi 250 ms, `100016` sau `100007` 1 s (`ClassicRules.Schedule`).
1. Dây đời B: plugin `aviatorPlugin` của zone `MiniGame` → 2506; lệnh mục 4; watch theo đăng ký `100000` / `100001`.
2. Người kể đời B trên `AviatorRoundView` của họ: `100005`; `100008` gộp 400 ms; `100006`; `100009` mỗi ≤ 500 ms; `100007` khi đọc thấy
   ván đã quyết toán; `100016` sau đó 1 s. Bài kiểm `odd` khớp `calHeSo` và bài không lộ (mục 6, 7), có đột biến.
3. Trần theo bản (lead chốt 14/12, câu 1: `Classic` ×2.000): `RateCurve` nhận trần; `CrashPoint`, `Payout`, `CrashLevers.IsCrashRate`, `BetAdmission.TryReadAutoRate`
   đọc trần của bản thay `RateCurve.Most`. Migration nới các `CHECK` đang cứng 10000: `V200_aviator.sql:62` (`crash_rate`), `:145`
   (`cash_rate`), `V202_aviator_levers.sql:39`, `:149`, `V203_aviator_jackpot.sql:255`: `CHECK` của họ thành trần chung lớn nhất (×2.000), hoặc `CHECK` theo `(game_id, trần)` —
   chọn trong plan Pha 2. 506 giữ ×100 **từng byte**, có bài kiểm. Thử backfill trên DB có dòng (CLAUDE.md §4: template rỗng là xanh giả).
4. Hũ A20 (câu 2 (i): ván thường chặn ×900, nổ chỉ khi admin đặt lệnh, điểm nổ `max(số rút, ×1.197,27)`; câu 4: lệnh chưa chốt
   thua): `AviatorJackpotRule` của `Classic`; `eI {jp, mOdd: 1000}`; `100016` với `iJp` / `etW`; nghỉ thêm 4 s; `10000`;
   `100014`.
5. REST: nhánh `vgmn_221` ở lịch sử cược (C7a, suất hũ theo lệnh mục 10.2) và xếp hạng (C7b, chọn ngày mục 10.1).
   `RoundSchedule` nhận lịch theo bản (lead chốt 14/12, câu 5); lịch Sunwin không đổi từng giây, có bài kiểm.
6. Cần gạt điểm nổ và trang admin cho 2506 theo `SunRong.tsx` + `sunrong.css`; thêm gid vào `AutoLose.tsx` (phiếu làn). Lead thêm
   16/12: `backend/src/Platform.Admin/AdminGameEndpoints.cs:931`, `:937` ghi cứng `SunPhungRules` ⇒ 2506 chưa có cần gạt điểm nổ;
   `backend/src/Platform.Infrastructure/Backoffice/JackpotPopAdmin.cs:109` — nhánh `else` gọi `admin_ask_baucua_jackpot` cho mọi game
   khác, kể cả 2506 ⇒ đổi thành từ chối tường minh game không biết, thêm nhánh Aviator thật cho 2506. (Số dòng ở đây là của main
   `0e7845cb`.)
   Xong 16/12 (gói 3, lead duyệt kế hoạch 4 bước, trang phương án A):
   - cần gạt điểm nổ, bảng ván, ngày, ván cũ theo `AviatorVersions`, mỗi bản số của nó: 2506 đặt tới trần ván thường ×900
     (`ClassicRules.cs:34`, câu 2 (i)), dời giữa chuyến trên đường cong của nó; 506 giữ ×100 từng byte, có bài kiểm; gid không phải bản
     Aviator ⇒ 404, không ghi gì;
   - bảng hẹn nổ hũ (`JackpotPopAdmin`): mọi bản Aviator hỏi qua `admin_ask_aviator_jackpot`, chỉ cửa 0; game bảng không hỏi (gid lạ,
     Bầu Cua Bonus 3012, Xóc Đĩa thường 9, Xóc Đĩa 14 thiếu phòng…) bị từ chối TRƯỚC mọi lời hỏi, chỉ ghi audit `unknown_game` (audit
     hỏng ⇒ lệnh hỏng, đóng); hũ 2506 tắt bằng cấu hình (production không ghi khoá) ⇒ 409 `disabled`, audit `jackpot_off`, 0 dòng
     `jackpot_pop`. Danh sách bản Bầu Cua có hũ lấy từ mã, ghim bằng bài kiểm;
   - trang `AviatorClassic.tsx` + `aviatorclassic.css` dưới Chỉnh cầu, cạnh Sun Phụng: 3 ảnh chép từ client Go88
     (`backend/src/Platform.Admin/web/public/aviatorclassic/SOURCES.md`), màu chip theo ngưỡng của client; không có ô auto thua;
   - 2506 ở trang Auto thua (`AutoLose.tsx`); store đọc mức auto thua theo gid của nó, có bài kiểm hai chiều.

   Gói 4 (16/12, bốn việc lead soát gói 3):
   - bảng `aviator-table` mang `jackpot.on` (`JackpotSwitch.Read`, cùng cách bảng hẹn nổ hũ đọc); nút "Nổ hũ ván này" mờ khi hũ tắt,
     ở cả trang Classic lẫn Sun Phụng (như Keno) ⇒ không còn 409 và dòng audit mỗi lần bấm;
   - id game trên đường dẫn admin (`{id:int}`) ngoài smallint ⇒ 404 `not_found` trước mọi đọc/ghi, ở 20 handler của
     `AdminGameEndpoints` vốn ép thẳng `(short)id` (`/games/65552/switch` từng ghi công tắc của game 16); hai lệnh đọc Xóc Đĩa giữ phòng
     trong 0–5 như lệnh ghi;
   - nút NỔ NGAY (26/12, đợt 4): `POST …/aviator-crash-now` dời điểm nổ của chuyến đang bay tới 1,25 s sau lúc bấm, cộng một phần trăm hệ số
     (`CrashLevers.CrashNowRate`), qua đúng cần gạt V670; điểm nổ đã rút mà tới sớm hơn thì để nguyên; không có máy bay đang bay ⇒ 409
     `closed`, không bao giờ thành lệnh hẹn của ván dưới đất (`AviatorCrashAdmin.CrashNowAsync`);
   - cần gạt điểm nổ: mỗi lý do DB từ chối giữ đúng tên — 409 `closed` · `soon` · `jackpot` · `rate` (trần trong `game.aviator_version`
     khác trần của host admin), audit ghi nguyên lý do của DB; lý do lạ ⇒ lỗi, không ghi gì;
   - bài kiểm endpoint Aviator dựng host ngay sau DB (host giữ và xoá DB khi dispose) ⇒ dựng ván hỏng cũng không bỏ sót DB.
7. Lời từ chối mục 5.7 (lead duyệt chữ 14/12, câu 6). FAQ: giữ `popupFAQRemoteConfig: {}` như C7b (câu 7).

🔴 **Ghi chú thiết kế** (lead 16/12, nguyên văn; không vá): "ván thường kẹp ×900 ⇒ bay qua ×900 là biết ván nổ hũ. Chấp nhận trong
sandbox vì chỉ admin xin nổ; nhà cái trả từ house_capital."

Client (`VA-CLIENT.md` cổng, mục gói Y 26/12: đã commit, chưa build): A1, A2, A3 — kỹ thuật, người chơi không thấy khác; A6 —
sửa lỗi client, không đổi luật; lead duyệt 14/12 (câu 10); A7 — nhãn hiển thị.

Kiểm đầu–cuối trên client thật (CLAUDE.md §4), ở cả Go88 và Hitclub: mỗi lệnh mục 4; mỗi khung mục 5 (socket mini chỉ có JSON); vào giữa
chuyến bay (`gS` 3, `cCUCO`), sau khi nổ (`gS` 4); một ván nổ hũ đủ hoạt cảnh; lịch sử cược, xếp hạng, nhãn hũ sảnh.

## 15. Câu hỏi cho lead cổng

Lead cổng trả lời ngày 14/12: cả mười câu đã chốt.

1. **Trần của bản `Classic`** — ĐÃ CHỐT. Lead (nguyên văn): "Trần theo bản: được. Bản đời B trần ×2.000 (126,68 s). Bỏ ×100 ghi cứng ở
   4 chỗ C# và 5 CHECK SQL, chuyển thành giá trị của bản. CHECK của họ thành trần chung lớn nhất, hoặc CHECK theo (game_id, trần). Sunwin
   giữ ×100 từng byte, có bài." ⇒ mục 14, việc 3.
2. **Ván thường bay tới đâu, ai quyết ván nổ** — ĐÃ CHỐT: **(i)**. Lead (nguyên văn, lần hai): "Câu 2 = (i), Mô hình A bản 2 đúng
   nguyên dạng: 0,1078 % là phần ván thường có số rút ≥ ×900 bị kéo về ×900. Đó KHÔNG phải tỉ lệ chọn ván nổ. Ván nổ hũ CHỈ có khi admin
   đặt lệnh "Nổ hũ ván này". Điểm nổ = max(số rút, ×1.197,27), như J5. […] "1.000× nổ hũ" của chủ nghĩa là: trong ván có lệnh, máy bay
   chạm ×1.000 thì hũ nổ. Không có ván hũ ngẫu nhiên."

   🔴 **Ghi lại cho người sau.** Câu trả lời lần một của lead viết "ván nổ hũ chọn với xác suất 0,1078 %, sàn ×1.197,27"; lead đã rút lại.
   Đừng lặp lại cách đọc đó. Ba cách đã cân, với phép tính [ĐO: Python; `P(điểm nổ ≥ m) = 0,97 / m`, thiết kế §3.2; sàn = hệ số lúc
   ×1.000 + 3 s = `e^(0,06 × 118,13)` = ×1.197,27]:

   | Cách | Ai quyết ván nổ | Số | Kết luận |
   |---|---|---|---|
   | **(i)** — chọn | Chỉ admin (`THIET-KE-HU.md` §2: "**Không bao giờ tự nổ.** Không random, không tự nổ theo điều kiện game. Chỉ nổ khi admin đặt lệnh.") | Ván thường có số rút ≥ ×900 bị kéo về ×900: `0,97 / 900` = **0,1078 %** (1 / 928 ván). RTP 97 % với mọi mục tiêu ≤ ×900 | Làm |
   | (ii) | Server, ngẫu nhiên 0,1078 %, nâng điểm nổ lên ≥ ×1.197,27 | Ván thường dừng ≤ ×900 ⇒ máy bay qua ×1.000 thì chắc là ván nổ, chắc bay tới ×1.197,27. Không bao giờ chốt dưới ×900, thấy ánh hũ thì chốt tay: ở ×1.000 thắng `1.000 × 0,1078 %` = **107,8 %**; ở ×1.197 thắng `1.197 × 0,1078 %` = **129,0 %**, chưa tính suất hũ. Tự chốt (tối đa ×99,99) không lách được; chốt tay thì được | Loại: lộ tiền, trái §2 |
   | (iii) | Server, theo số rút: ván có số rút ≥ ×1.197,27 là ván nổ, giữ nguyên số rút; [×900; ×1.197,27) kéo về ×900 (`0,97/900 − 0,97/1.197,27` = 0,0268 %) | `P(ván nổ)` = `0,97 / 1.197,27` = **0,0810 %** (1 / 1.234 ván). Chốt ở m ∈ (×900; ×1.197,27] thắng với 0,0810 % ⇒ `m × 0,0810 %` ≤ 97 % (×1.000: 81,0 %; ×1.197,27: 97,0 %); m ≥ ×1.197,27 ⇒ đúng 97 %. Nhưng hũ ảo tự trả bằng xu thật từ `house_capital`, trọn hũ mỗi ≈ 1.234 ván ⇒ RTP tổng ≥ **103,5 %** [SUY: phần góp 6,5 % là số ảo, không trích từ tiền cược, `THIET-KE-HU.md` §3] | Không làm: trái §2, là quyết định của chủ |
3. **Thời gian và đồng hồ** — ĐÃ CHỐT. Lead: "Ghi nhận: ván hũ ~135 s; đồng hồ hai phía đã soát."
   - ×1.000 lúc **115,13 s**: server `MsOf` = 115.130 ms; client `calTimeFly(1000)` = 115.129 ms [ĐO].
   - Sàn ván nổ hũ ×1.197,27 lúc 118,13 s; trần ×2.000 lúc 126,68 s. Ván nổ hũ dài ≈ 8 + 1 + 118 + 1 + 3 + 4 ≈ 135 s.
   - Đồng hồ server: `RateCurve` từ chối đường cong quá 600 s; lease 10 s được gia hạn suốt chuyến bay; nghỉ thêm của ván nổ hũ có trần
     1 phút (thiết kế §17.3); nhịp 100 ms của tự chốt.
   - Đồng hồ client: rời tab > 180 s thì về sảnh (AC:532-554); mất socket > 60 s thì popup (A3); ngưỡng đứng 1 s (mục 6).
4. **Lệnh chưa chốt của ván nổ hũ** — ĐÃ CHỐT. Lead (nguyên văn): "Cược chưa chốt trong ván nổ hũ = THUA, như client tô đỏ. Theo client.
   Suất hũ vẫn chia cho mọi cược của phiên (A20). Ghi rõ chỗ khác Sun Phụng J6 và lý do (client tô đỏ, file:dòng)." ⇒ mục 8.
5. **Nhịp** — ĐÃ CHỐT. Lead (nguyên văn): "RoundSchedule nhận lịch theo bản: được. Cược 8 s / cất cánh 1 s / 100016 sau 100007 1 s / nghỉ
   3 s, ván hũ +4 s. Lịch Sunwin không đổi từng giây, có bài." ⇒ mục 3, mục 14 việc 5.
6. **Chữ từ chối** — ĐÃ CHỐT. Lead (nguyên văn): "Hai câu từ chối "Máy bay chưa cất cánh", "Máy bay đã nổ": được. Câu ngắn, đúng nghĩa,
   không phải luật." ⇒ mục 5.7.
7. **FAQ luật** — ĐÃ CHỐT. Lead (nguyên văn): "FAQ: để rỗng như C7b. Làm ảnh luật mới là việc người chơi thấy, cần chủ duyệt; em không
   đề nghị lúc này." ⇒ A4 giữ nguyên.
8. **Xếp hạng** — ĐÃ CHỐT. Lead (nguyên văn): "chỉ bỏ qua `date` của client NẾU giao diện client không cho chọn ngày (dẫn file:dòng chỗ
   client dựng `date`). Có bộ chọn ngày ⇒ tôn trọng `date` trong khoảng server cho phép, ngày tính theo múi giờ nghiệp vụ."
   Làn đọc lại: client **có** bộ chọn ngày (PXH:757-775, 677-690; ba prefab). Lead chốt lần hai: hôm nay và 6 ngày trước,
   `Asia/Ho_Chi_Minh`; sai dạng hay ngoài khoảng ⇒ hôm nay; luôn đủ ba khoá; ngày qua một chỗ duy nhất của nền tảng (mục 10.1).
9. **Lịch sử cược** — ĐÃ CHỐT. Lead (nguyên văn): "`id` = mã ván. `jackpot` ở mỗi dòng là suất của CHÍNH cược đó, không chép tổng suất
   của người vào mọi dòng. Cộng các dòng phải ra đúng tổng người đó nhận, có bài kiểm." ⇒ mục 10.2.
10. **Vá client A6** (mục 11) — ĐÃ CHỐT. Lead (nguyên văn): "duyệt vá, vào hàng Chờ gói. Đây là sửa lỗi bản dịch ngược / client,
    không đổi luật. Nhánh rỗng làm như nhánh có dòng: vẫn bật DateTimeInfo và lưu prev." Dòng ở `VA-CLIENT.md` ghi khi vá được làm
    trên nhánh client (Pha 2).
