# Hợp đồng dây — Cào Rùa (Go88, Hitclub; gid client 15 ↔ mã chuẩn 604)

Ngày: 2026-12-17 · Trạng thái: **ĐÃ DUYỆT 2026-12-17** (lead "Prompt Game": hợp đồng, kế hoạch §16, các câu §17); **§18 — thiết kế
chân "nhà trả" của bàn bài chung (Q1 = B1) — duyệt 2026-12-17 kèm bốn điều kiện (§18.8)**. Cào Rùa là họ game mới, không có ở Sunwin; mã chuẩn **604** do lead cấp (phiếu `game-catte-caorua`, đổi từ 5004 cùng đợt với Catte 603: `docs/cong/README.md` §5).

Khung bàn chung (sảnh, vào / ra, dòng ghế, `200`, `203`, `204`, `5`, `698`, chat, lỗi, vào lại) ở [`HOP-DONG-BAN-CHOI.md`](HOP-DONG-BAN-CHOI.md)
và [`THIET-KE-BAN-CHOI.md`](THIET-KE-BAN-CHOI.md). Cào Rùa gần Mậu Binh nhất — kế `GameController`, ván bắt đầu bằng đếm ngược, không có
lượt — nên nhiều chỗ dẫn [`HOP-DONG-MAU-BINH.md`](HOP-DONG-MAU-BINH.md). Ở đây chỉ ghi Cào Rùa dùng khung thế nào, cộng phần riêng.

Mục lục: 0 Tóm tắt · 1 Vận chuyển, gid, sảnh · 2 Phần của khung bàn chung · 3 Lá bài, điểm · 4 Luật · 5 `1503` · 6 `1500` · 7 `1504` ·
8 `1502` · 9 `202` · 10 Lệnh client gửi · 11 Lá úp — ai thấy gì · 12 Tiền · 13 Thời gian · 14 Hành vi sẵn của client · 15 Hitclub khác
gì · 16 Việc phải làm · 17 Câu hỏi cho lead · 18 Thiết kế B1: chân "nhà trả" của bàn bài

**Nguồn.** Mã client dịch ngược, chỉ đọc: Go88 `C:\Hitclubgo88\Client\go88-m1` (HEAD `cea147504`), Hitclub `C:\Hitclubgo88\Client\hitclub` (HEAD `7800956ec`),
gốc `assets/`. Mười tệp của bundle `bacay` (Go88 `T002/`, `T641/` ↔ Hitclub `T001/`, `T642/`) giống hệt nhau trừ dòng `import` (đường thư
mục `T###`), cùng số dòng [ĐO: `diff` 2026-12-17]. Hai ảnh luật trùng từng byte [ĐO: `cmp`]. Phía ta: worktree của làn, main `1e3ba8c4a`.

**Nguồn phụ.** Hợp đồng Cào Rùa Go88 của hệ cũ, `_ke-thua/tai-lieu-cu/GO88-BACAY-HOP-DONG.md` (HĐC, 2026-09-20): đọc mã client bản 2.4.10
và bắt gói khung chung. Lúc đó Go88 đã **tắt** Cào Rùa (HĐC §0.2) nên chưa bao giờ bắt được khung `1500`–`1504`. Chỉ dùng HĐC để đối chiếu;
dòng nào dẫn thì đã đọc lại trên client hiện tại. Số liệu HĐC đo trên dây được ghi [ĐO HĐC].

Ký hiệu: **[ĐỌC]** người lập mở dòng đó ngày 2026-12-17 · **[ĐO]** đo bằng lệnh · **[SUY]** rút ra, chưa kiểm trên client chạy ·
**[ĐỊNH NGHĨA]** client và ảnh luật không ràng buộc, hợp đồng tự đặt (đề xuất, lead duyệt). Mọi dòng dẫn là [ĐỌC] trừ khi ghi khác.

Viết tắt (dòng của Go88; Hitclub ở cột phải):

| Viết tắt | Go88 | Hitclub |
|---|---|---|
| BCC | `subgames/bacay/scripts/T002/BaCayController.ts` (1.330 dòng) | `…/T001/BaCayController.ts`, cùng dòng |
| BCM · BCR | `subgames/bacay/scripts/T002/BaCayMessage.ts` · `…/BaCayRequest.ts` | `…/T001/…`, cùng dòng |
| CCR | `subgames/bacay/scripts/T002/ChipCaoRuaController.ts` | `…/T001/…`, giống hệt |
| ẢNH | `resources/Help/luatCHoiBaCay.png` ("LUẬT CHƠI CÀO RÙA") | trùng từng byte [ĐO] |
| GC | `scripts/T606/GameController.ts` | cùng đường; dòng Hitclub ghi ở chỗ dẫn |
| CGCR | `scripts/T642/CardGameCommonRequest.ts` | `scripts/T643/…`, cùng dòng |
| GCS · PV | `scripts/T604/GameCardSprite.ts` · `scripts/T608/PlayerView.ts` | cùng đường, cùng dòng |
| MCH | `scripts/T642/MessageCardGameHandler.ts` | `scripts/T643/…`, cùng dòng |
| RC · TLRN · TCRF | `scripts/T638/RoomController.ts` · `…/TableListRoomChongQuayNew.ts` · `…/TableCellRoomFull.ts` | `scripts/T639/…`: RC :99-102 → :96-99; TLRN, TCRF cùng dòng |
| TBV | `scripts/T631/TaoBanViewController.ts` | `scripts/T632/…`, cùng dòng |
| GPM · GCM | `scripts/T606/GamePlayManager.ts` · `scripts/T606/GameConfigManager.ts` | cùng đường; GCM :35 → :36 |
| BS | `scripts/T070/BaseScene.ts` | :379 → :390 |
| PIJR | `scripts/T641/PopupInveteJoinRoom.ts` | `scripts/T642/…`, cùng dòng |
| LGLH | `scripts/T589/LobbyGameLaunchHandler.ts` | cùng đường, cùng dòng |

---

## 0. Tóm tắt

1. **gid 15 ↔ 604**, chỉ dây đời B (`SimmsJsonTables`); dây Sunwin không có Cào Rùa. Bundle `bacay`, cảnh `BaCayScene` (BS:379-380).
   🔴 Ô sảnh `vgcg_15` có trong `capturedLobby` của cả hai cổng nhưng `"comingSoon": true` và **không nằm trong tab nào** ⇒ người chơi
   không mở được từ sảnh (§1). Q7: sửa ô **sau khi gói X phát hành**, một commit sảnh cho cả 603 và 604 (§16 R12) — **viết xong 26/12**
   trong nhánh `client/goi-x`, lên cùng server của gói X.
2. **Bốn mã riêng còn sống** (BCM:2-10; BCC:200-245): `1503` đếm ngược tới ván, `1500` chia, `1504` lật bài (hai chiều), `1502` kết ván.
   `603`–`606` là mã chép từ Mậu Binh, không bao giờ đi trên dây (§10).
3. **Bắt đầu như Mậu Binh**: `StartPolicy.ReadyThenCountdown(1503, 7 s)` — `204` mời, `5` từ mọi ghế, `1503 {T:7000}`, chủ bàn bấm `698`
   hoặc hết giờ thì chia.
4. **Bàn 9 ghế**, 2–9 người, bộ 52 lá, mỗi người 3 lá. Mọi người góp **tiền sàn = mức bàn**. Sau khi chia **không có lượt, không cược**:
   người chơi chỉ **lật (cào)** bài của mình — thuần hình ảnh, không đổi kết quả. Hết 15 s, hoặc mọi người đã lật hết ⇒ so bài, rút thêm
   lá khi hoà, quyết toán, `1502`.
5. **Tiền giữ theo ván** như mọi game bài đời B: khung giữ `HoldFor` = **1 × b** lúc chia, quyết toán một giao dịch.
6. **Thưởng J♥Q♥K♥ ×3 mức cược** (ẢNH): **nhà cái trả** (Q1 = B1) trong chính giao dịch quyết toán — một chân mới của bàn bài chung,
   thiết kế ở §18. Server gửi số thật ở `1502`; client tự cộng thêm: vá W-a đã phát hành 26/12 (Q2, §8).
7. Không ẩn danh (BaCay không đặt `isGameAnDanh`; chỉ Catte, Mậu Binh, Phỏm, Sâm, Tiến Lên đặt [ĐO: grep]); không hũ; không lịch sử
   trong bàn; chat đi khung chung, câu chat mẫu do client tự có (BCC:1294-1296).

## 1. Vận chuyển, gid, sảnh

- Socket bài đời B. Lên: `[5,"Simms",rid,{cmd,…}]` (CGCR:77-102); xuống `[5,{cmd,…}]` → GC → BCC:200-212 (gọi `super.onReceiveMessage`
  trước) → `onBaCayEventReciveHandle` BCC:213-245.
- gid: `BACAY = 15` (MCH:81), mã sảnh `vgcg_15` (MCH:127). Mở cảnh: BS:379-380. Vào lại (`lr.gid` 15 của `100`) mở cùng cảnh. Lời mời
  (`305`): tên "Cào Rùa" (PIJR:72-73), bấm nhận thì mở cảnh (PIJR:178-179).
- Bảng gid đời B: thêm `new(15, 604)` vào `SocketDialects.SimmsJsonTables`. Không thêm gì vào bảng Sunwin.
- **Ô sảnh.** Server dựng sảnh từ `capturedLobby` (`docs/cong/THIET-KE-SANH-DOI-B.md` §2). Ô `vgcg_15` ("Cao Rua", scene `BaCayScene`,
  icon `37`) có ở `lobbyInfo` của cả hai tệp bắt, `"comingSoon": true`, và **không có trong `sortLobby`** [ĐO: duyệt JSON 2026-12-17].
  Bấm một ô `comingSoon` ⇒ popup "sắp ra mắt", không mở game (LGLH:112-115). Hitclub còn thiếu frame `37` trong atlas sảnh
  (`docs/cong/hitclub/VA-CLIENT.md`, mục ô mặc định). **Q7 (lead 2026-12-17)**: sửa sau khi gói X phát hành (gói X đang giữ hai commit
  sửa `SimmsJsonLobby`) — làn làm MỘT commit sảnh theo cơ chế "ô sửa có chủ đích": `comingSoon` false, vào tab; ảnh thiếu ở Hitclub đi
  bằng ô mặc định có tên (`HitclubReleaseDrawsDefaultTile` bật cùng gói X); kèm bài test sảnh và `lobby_art_check` (§16 R12). Ô Catte
  `vgcg_18` không vướng gì [ĐO 2026-12-17]: `comingSoon` false, có trong cả sáu tab ở hai cổng, không trong `gameremove` hay
  `lsCommingSoon`, không trong `ArtMissing` của cổng nào (`SimmsJsonLobby.cs` :127-128, :143-145). **Xong 26/12**: hai tệp bắt sửa ô
  (`THIET-KE-SANH-DOI-B.md` §2.1), bài `GenerationBLobbyTests.Cao_rua_s_tile_opens_its_game_after_catte_s_in_every_tab`.
- **Danh sách bàn** (RC:99-102: icon `37`, `avtiveTab` tắt hết — không phải danh sách chống quay, như Liêng):
  - client lấy các dòng server gửi, rồi tự thêm một dòng "tạo bàn" (`rid` −1, `uC` 0, `Mu` 9) cho mỗi mức cược mà mọi dòng của nó đều
    có người (TLRN:173-175 → `createEmtyRoom` :299-340, `Mu = 9` ở :335-337);
  - sắp xếp riêng gid 15: dòng có người trước, mức cược giảm dần (TLRN:194-205);
  - ⇒ `TableListing.EveryStake` (như Mậu Binh): server gửi một dòng cho mỗi mức cược (bàn 9 ghế), có người hay không. Kiểu
    `PoolsWithPlayers` sẽ ra danh sách rỗng khi chưa ai ngồi: client chỉ thêm dòng "tạo bàn" cho mức đã có dòng.
- **Bấm một dòng** (TCRF:58-90): ví < `mM` ⇒ "Bạn không đủ tiền vào phòng!", client không gửi gì. `rid` −1 ⇒ `308`
  `{gid:15, b, Mu:9}` (`requestcreateRoom`). Còn lại ⇒ `[3,"Simms",rid,""]`. Không đặt phòng `315` (chỉ Poker, Liêng, Xì Tố).
- **Tạo bàn** (TBV:102-107): `maxPlayer1 = 9`, ẩn hai ô số người khác ⇒ chỉ bàn 9 ghế. Không bắt mật khẩu (TBV:126 miễn `BACAY`).
- **Chơi nhanh** (RC:157-176 → GPM:402-410): `{cmd:307, aid:1, gid:15, inc:false}`, không `b`, không `Mu` — khung chung đã xử.

## 2. Phần của khung bàn chung

`BaCayController` kế `GameController` trực tiếp (BCC:26), như Mậu Binh, Catte. Cào Rùa dùng nguyên khung (HOP-DONG-BAN-CHOI):

| Khung | Cào Rùa dùng | Nguồn |
|---|---|---|
| Danh sách `300`, `307`, `308`, `311` | §1 | |
| `202` phần chung | `b`, `gS`, `rmT`, `aid`, `Mu`, `hpwd`, `cH`; dòng ghế qua `addPlayerWithDict` (`uid`, `C`, `m`, `pS`, `sit`, `dn`, `r`, `pid`, `pi`, `As`, `a`, `id`) | GC:338-362, :405-439 (Hitclub :403-437) |
| `204` | mời "sẵn sàng": chủ bàn tự gửi `5`; ghế khác tự gửi nếu bật tự sẵn sàng (mặc định bật, GCM:35), không thì hiện nút | GC:268-269 → `autoSendReady` :322-336 (Hitclub :268, :320) |
| `5` | lên `{cmd:5}`; xuống `{cmd:5, uid}` đánh dấu ghế | GC:271-274 |
| `698` | chủ bàn bấm Bắt đầu: `getCmdStart()` = 698 (GC:1033, Hitclub :1029); BaCay không ghi đè. Nút `sendStart` của prefab bàn | |
| `363` | `sendAutoReadyPreference` mỗi `202` | GC:319-321 |
| `200`, `203`, `205`, `102`, `107`, `310`, `1` | như mọi bàn bài | |

Không có `699` (không mua chip: tiền giữ theo ván), không `315`.

## 3. Lá bài, điểm

- Mã 0–51: `S = mã % 4 + 1` (1 bích, 2 chuồn, 3 rô, 4 cơ), `N = ⌊mã / 4⌋ + 1`, `N = 1` thành 14 (A); với `BACAY` lá 2 giữ `N = 2`
  (GCS:126-142).
- Client **tự chấm điểm** để vẽ (BCC:1074-1094 `getTotalScore`): A (`N` 14) = 1; `N` < 10 theo mặt; 10 = 0 và không phải "tây"; J, Q, K
  (`N` 11–13) = 0 và là "tây"; tổng lấy `% 10`; ba lá tây ⇒ **999 (Ba Tây)**. Lá rút thêm (BCC:1095-1108 `getScoreOfCard`): A = 1, 2–9
  theo mặt, 10/J/Q/K = 0. ⇒ Server phải chấm **đúng y công thức này**, không thì màn hình mâu thuẫn với tiền.
- J♥ Q♥ K♥ = mã **43, 47, 51** (BCC:1057-1073).

## 4. Luật

ẢNH ràng buộc; chỗ ảnh im lặng thì theo client, còn lại [ĐỊNH NGHĨA]. Nguyên văn ẢNH (chép tay 2026-12-17):

> **GIỚI THIỆU** — Sử dụng bộ bài Tây 52 lá · 10, J, Q, K được tính 0 điểm; A tính 1 điểm · Tổng điểm 3 lá bài >10 thì chỉ lấy giá trị
> hàng đơn vị. VD: 19 => 9 điểm, 30 => 0 điểm · Ba Tây > 9 điểm > 8 điểm > … > 1 điểm > 0 điểm.
> **LUẬT CHƠI** — Trước khi chia bài, tất cả người chơi đều bỏ ra 1 số tiền bằng nhau gọi là tiền sàn · Bắt đầu ván bài, mỗi người sẽ
> được chia 3 lá bài và tính tổng điểm của chúng · Người chơi có 3 lá là các quân: J, Q, K thì thắng luôn ván đó mà không cần tính điểm.
> **Trường hợp đặc biệt:** Người chơi có điểm cao nhất hoặc Ba Tây giống nhau sẽ rút thêm 1 lá để so bài · Độ lớn của lá rút thêm:
> K=Q=J=10 < A < 2 < 3 < 4 < 5 < 6 < 7 < 8 < 9.
> **CÁCH TÍNH TIỀN** — Người chơi có 3 lá bài: J♥ Q♥ K♥ sẽ nhận thưởng ngay x3 mức cược · Người có tổng giá trị 3 lá bài lớn nhất sẽ ăn
> hết các người chơi còn lại.

### 4.1 Ván, chia

- 2–9 người; bàn 9 ghế (§1). Bộ 52 lá xáo bằng RNG mật mã (`CLAUDE.md` quy tắc 15), mỗi người 3 lá. **Thứ tự chia = số ghế tăng dần**
  [ĐỊNH NGHĨA: ván không có người đi trước; thứ tự chỉ định lá chia, `lpi`, lá rút thêm và phần lẻ]. Ghế thứ k (đếm từ 0) nhận lá 3k,
  3k + 1, 3k + 2 của bộ đã xáo. Lá rút thêm lấy tiếp từ đầu phần bộ bài còn lại, theo thứ tự chia.
- **Tiền sàn = mức bàn `b`**: client vẽ chồng chip `b` cho mỗi ghế được chia lúc `1500` (CCR:37-44, `getListPriceWithPrice(b)`).

### 4.2 Thứ hạng

- Ba Tây > 9 > 8 > … > 0 (0 là bù, thấp nhất). "3 lá là các quân J, Q, K" = **Ba Tây**: ba lá bất kỳ trong J/Q/K, chất nào cũng được —
  client đếm `N` 11–13 là tây (BCC:1083-1086), và "Ba Tây" là hạng cao nhất của ẢNH. "Thắng luôn" = không cần so điểm.

### 4.3 Người thắng, rút thêm

- Hạng cao nhất **một mình** ⇒ thắng.
- Nhiều ghế **cùng hạng cao nhất** (cùng điểm, hoặc cùng Ba Tây) ⇒ **vòng rút thêm**: mỗi ghế còn hoà rút một lá (thứ tự chia); so **riêng
  lá vừa rút** theo K=Q=J=10 < A < 2 < … < 9 (= `getScoreOfCard`); ai cao nhất một mình thắng; còn hoà thì thêm một vòng cho đúng những
  ghế đó [ĐỊNH NGHĨA: ẢNH chỉ nói "rút thêm 1 lá"; client nhận nhiều vòng — `acps` là mảng các vòng, mỗi vòng 5 s, BCC:796-806].
- Bộ bài không đủ cho mọi ghế còn hoà ở một vòng (9 người × 3 = 27 lá, còn ≥ 25 lá: cần chuỗi hoà rất dài) [ĐỊNH NGHĨA, Q4 duyệt] ⇒
  các ghế đó **chia đều** tiền sàn của những người thua, sau phế; phần lẻ (đơn vị xu) về ghế còn hoà đứng đầu theo thứ tự chia — không
  đồng nào bốc hơi. Ghế đứng đầu đó trả cả phế (`RakePaid`; khung cho game tự chỉ ghế trả phế).

### 4.4 Tiền của ván

- Người thắng ăn tiền sàn của mọi người còn lại: mỗi người thua **−b**; người thắng **+(n − 1) × b − phế**.
- Phế: 200 phần vạn (2 %) của khoản người thắng thu (`Collected` = tiền sàn của người thua), làm tròn xuống, như mọi game bài đời B
  [ĐỊNH NGHĨA, Q5 duyệt].
- **Thưởng J♥Q♥K♥**: ghế được chia đúng ba lá 43, 47, 51 nhận **3 × b**, thắng hay thua ván ("nhận thưởng ngay"). Bộ này là duy nhất
  trong bộ bài ⇒ mỗi ván nhiều nhất một ghế. **Nhà cái trả** (Q1 = B1): `house_capital` −3 × b trong chính giao dịch quyết toán (§18);
  thưởng nằm trong `Net` của ghế nhận, không nằm trong `Collected` ⇒ không chịu phế. Người nhận mà thua ván: ròng −b + 3 × b = **+2 × b**.
- Lỗ nhiều nhất của một ghế: tiền sàn ⇒ `HoldFor` = **1 × b**, mọi số người (§12) — khớp Go88 thật (8 bàn hệ thống `mM` = `b` [ĐO HĐC §1]).

### 4.5 Lật bài

Lật (cào) là **thuần hình ảnh**: không đổi kết quả, không có lượt, không có nước máy khi hết giờ. Lật lá nào là ghế đó tự công khai lá đó
cho cả bàn (§7). Ván không có quyết định nào của người chơi.

## 5. `1503` — đếm ngược tới ván

`{cmd:1503, T}` (BCC:223-231): `T` ms ⇒ `hideALLForStart`, `startBetting(T/1000)`, dọn chip trên bàn, tắt lớp nặn bài, ẩn bài cũ.
`GameController.startBetting` (GC:909-920, Hitclub :907-918) gọi `cardGameTableController.startBetting(t, 7)`: mẫu số **7** cứng ⇒ `T` =
**7.000** (Mậu Binh `607` cũng 7 s; HĐC §5.2: `T` lớn hơn 7 s làm thanh đứng đầy rồi mới tụt). ⇒ `ReadyThenCountdown(1503, 7 s)`. Khung
gửi `{cmd, T}` có sẵn (`TableFrames.Countdown`).

## 6. `1500` — chia bài

`{cmd:1500, cs, lpi, T}` (BCC:216-222 → `startGame` :418-448 → `dealCardForPlayer` :449-503):

| Ô | Client làm | Server gửi |
|---|---|---|
| `cs` | 3 lá của người nhận, nạp ngược (`cards[o] ← cs[len−1−o]`, :426-434); rỗng ⇒ không dựng bài của mình (:426) | ghế được chia: 3 mã của nó (`Narration.Private`); ghế không được chia: `[]` (`Narration.Undealt`) |
| `lpi` | mảng `uid` (chuỗi) dựng `playersPlaying` (`locPlayingPlayer` GC:885-904, Hitclub :883); mình không có ⇒ thành người xem lúc hết chia (`finishPhatBai` :686-689) | `uid` các ghế được chia, theo thứ tự chia |
| `T` | ms ⇒ `startProcessCountdown(T/1000)` (:190-199): nút "Lật tất cả" hiện ở giây 3 (cứng) và rung ở `T − 1,5` s. **Không có đồng hồ nào hiện ra** (HĐC §5.8) | **15.000** [ĐỊNH NGHĨA, Q6]: phải > 4.500 (nút rung trước khi kịp hiện, HĐC §5.3) |

Mốc client: bài bay ra từ 1,1 s, hết chia ở 2,46 s (`finishPhatBai`), trang bật "Tự động lật" thì tự gửi `1504` đủ ba lá ở ~2,66 s
(:490-500). Không bật thì hiện lớp nặn bài: ba lá úp to để kéo lật (`createCardReview` :546-596).

## 7. `1504` — lật bài, hai chiều

### 7.1 Client gửi (CGCR:83-102)

| Cách lật | Đường gọi | Thân |
|---|---|---|
| Kéo lật một lá | `callBackCardFlip` (BCC:616-624) → `sendArranged(mã)` (:998-1000) | `{cmd:1504, uid, cs:[mã]}` |
| Lá thứ ba vừa lật | `callBackCardFlip` gọi `flipAllCard()` — chỉ hình, rồi vẫn gửi đúng lá đó | như trên |
| Nút "Lật tất cả" | `buttonFlipAllCardClick` (:625-639) → `sendArayArranged` (:1001-1003) | `{cmd:1504, uid, cs:[3 mã]}` — có thể gồm lá đã gửi trước |
| "Tự động lật" | `dealCardForPlayer` (:494-500) | `{cmd:1504, uid, cs:[3 mã]}`, theo thứ tự `cs` của `1500` |

`sendArranged(-1)` sinh thân không có `cs` (CGCR:83-93), nhưng không chỗ nào gọi với −1 [ĐỌC].

### 7.2 Server xử [ĐỊNH NGHĨA]

- `uid` của thân **bỏ qua**: ghế lấy từ kết nối.
- `cs` phải là mảng số nguyên, mọi mã thuộc 3 lá của ghế; sai ⇒ lời từ chối (`cmd 1`) — chỉ client giả mới gửi vậy.
- Mã đã công khai từ trước bị bỏ. **Không có mã mới ⇒ im lặng**, không từ chối: bấm "Lật tất cả" sau khi đã kéo đủ ba lá là gửi lại
  cả ba (trang hợp lệ, không được hiện popup lỗi). Thân không có `cs` cũng im lặng.
- Có mã mới ⇒ gửi **cả bàn** (`Narration.Public`): `{cmd:1504, uid, cs:[các mã MỚI, theo thứ tự nhận]}`.
- Hết pha lật (đã `1502`) ⇒ khung bỏ lệnh như mọi lệnh ngoài ván.

### 7.3 Client nhận (BCC:695-735 `Arranged`)

- `uid` là chính mình ⇒ bỏ qua (`!e.isMine()`). `getPlayer(uid)` dùng **không kiểm** ⇒ `uid` phải là ghế đang ở bàn (ghế được chia không
  rời bàn giữa ván, §12).
- 🔴 Vòng lật chạy theo `t.cs.length` nhưng lấy mã từ danh sách "chưa lộ" ⇒ `cs` **chỉ được mang lá MỚI**. Gửi tích luỹ thì trang "đốt"
  một lá úp: lá thứ ba của ghế đó không bao giờ hiện tới `1502` (HĐC §3.6 chạy lại vòng lặp và thấy đúng vậy).
- Lá mở của ghế đó đủ J♥Q♥K♥ ⇒ hiệu ứng "+b×3" sau 0,5 s (:721-723) và bật cờ `isShowAnimBonusMoney` của ghế (PV:420-423) ⇒ §8.

### 7.4 Kết sớm [ĐỊNH NGHĨA, Q6]

Mọi ghế được chia đã công khai đủ 3 lá ⇒ ván kết sau **1 s** (cho lá cuối kịp lật và hiệu ứng thưởng kịp bật). Không thì kết khi hết `T`.

## 8. `1502` — kết ván

`{cmd:1502, ps:[…], acps:[…]}` gửi cả bàn (BCC:237-239 → `finishThisGame` :736-822):

| Ô | Client làm | Server gửi |
|---|---|---|
| `ps[]` | mỗi dòng `getPlayer(uid)` có kiểm; mình: lá TO (khi không tự lật), người khác: lá vừa (:758-790) | mỗi ghế được chia một dòng |
| `ps[].cs` | 3 mã; `sortCardArray` giữ lá đã mở trước, nối phần còn lại (:823-841) | 3 mã của ghế |
| `ps[].mX` | tiền ván, hiệu ứng bay ở `showResultTable` (:1151-1181) | ròng của ghế (§4.4, Q2) |
| `ps[].m` | số dưới tên, `setMoney` ở `showResultTable` | số dư chính sau quyết toán (giữ theo ván), Q2 |
| `ps[].tp` | gán `totalPoint`, không ai đọc (:792-793); điểm vẽ ra do client tự chấm | điểm 0–9, Ba Tây 999 |
| `acps` | 🔴 `this.acps = t.acps` rồi đọc `.length` không kiểm (:751, :796) ⇒ **luôn là mảng**. Mỗi phần tử là một vòng rút thêm: mảng `{uid, cs}` với `cs` là **MỘT số** (mã lá), không phải mảng (`setServerCode(n.cs)`, `dealCardForExtraTime` :504-537) | `[]` khi không hoà; mỗi vòng: các ghế còn hoà theo thứ tự chia |
| `hb`, `hsc`, `hsh`, `hsl` | đọc rồi bỏ (:746-749) | không gửi |

- 🔴 **Thưởng J♥Q♥K♥ do client tự cộng.** Ghế nào trang đã vẽ hiệu ứng "+b×3" TRƯỚC khi nhận `1502` thì `mX += b×3` và `m += b×3` (:781-790).
  Cờ bật khi: người khác công khai đủ bộ qua `1504` (§7.3); chính mình lật đủ ba lá bằng tay (`flipAllCard` → `showAnim3TayOfMe` :979-990 →
  `addScoreUI` :930-978 vẽ hiệu ứng ở :961). Trang bật "Tự động lật" thì **không** vẽ hiệu ứng cho chính mình trước `1502` (đường tự lật
  không gọi `flipAllCard`). ⇒ Server gửi số thật thì có trang cộng thêm 3 × b; gửi số trừ thưởng thì có trang thiếu 3 × b.
- **Q2 = W-a (lead 2026-12-17)**: server gửi **số thật** (`mX` = ròng gồm thưởng, `m` = số dư sau quyết toán). Vá client, đã phát hành
  26/12 (gói X), ở `docs/cong/go88/VA-CLIENT.md` và `docs/cong/hitclub/VA-CLIENT.md`: bỏ hai phép cộng BCC:781-790, giữ hiệu ứng "+b×3". Chưa vá: trang đã
  vẽ hiệu ứng trước `1502` thấy tiền thắng và số dư dưới tên người nhận **dư 3 × b** (sổ đúng) tới khung kế mang `m` của ghế đó:
  `1502` ván sau, hoặc `202` khi trang vào lại bàn (`5` chỉ mang `uid`: `TableFrames.Ready`). Khoảng 1/22.100 tay.
- Nhịp client (:796-806): không hoà — `showResult` ở 0, 4 s sau `showResultTable` (tiền, chip về người thắng), 1 s sau
  `handlePendingPlayers` (về chờ); mỗi vòng rút thêm +5 s (`showResultExtraTime` :1109-1140, lá rút lật và hiện điểm riêng).

## 9. `202` — phần riêng của Cào Rùa

BCC:263-323 (gọi `super` trước). Ba dạng như Mậu Binh (`MauBinhFrames.TableSnapshot` / `ResumeSnapshot`):

| Ô | Client làm | Server gửi |
|---|---|---|
| `gS` | **4 hoặc 5 ⇒ VIEWING**, khác ⇒ WAITING (:285-287) | 1 bàn chờ · 4 pha lật · 5 pha kết quả |
| `rmT` | ms; WAITING ⇒ `startBetting(rmT/1000)` (:316); VIEWING không đọc. 🔴 phải có: thiếu ⇒ `NaN` lọt qua `t <= 0` (HĐC §2.7) | phần còn lại của đếm ngược / của đồng hồ ván / của pha kết quả; 0 khi không có |
| `re` | truthy ⇒ dựng lại ván của mình (:291-306) | `true` chỉ ở bản vào lại của ghế được chia (`ITableRound.ViewOf`) |
| dòng của mình khi `re` | `uid` chuỗi (`localeCompare`); **`cs` đúng 3 mã** (vòng lặp cứng 3 lá, `reconnectLastGame` :366-389); `rr` tuỳ chọn: số chồng chip vẽ lại (CCR:45-51), vắng ⇒ số dòng `ps` | `cs` 3 mã của ghế; `rr` = số ghế được chia |
| dòng ghế | `pS` 2 hoặc 3 ⇒ ghế đang trong ván: vẽ 3 lá úp (`initPlayerCardsViewing` :1246-1267) | `pi` (được chia), `pS` 2 pha lật · 3 pha kết quả · 0 không được chia — như Mậu Binh |
| `fi` | VIEWING có `fi` và `fi.ps.length > 0` ⇒ `finishThisGame(fi, true)` (:309-315) | pha kết quả: chính `1502` đã gửi, **`acps` để rỗng** [ĐỊNH NGHĨA]: `dealCardForExtraTime` dùng `getPlayer(uid)` không kiểm (:507-509), ghế rời bàn sau ván thì trang mới vào gãy |

- VIEWING mà không `re` ⇒ vẽ chồng chip giả + popup "Bàn đang chơi, xin vui lòng chờ!" sau 0,7 s (:304-308, :1268-1272).
- Vào lại giữa pha lật: trang chỉ đọc `cs` dòng của mình ⇒ lá người khác đã công khai vẫn hiện úp tới `1502` (§14). Gửi thêm `1504` sau
  `202` thì sửa được, nhưng `ViewOf` chỉ trả một khung — phải mở điểm cắm của bàn chung; không đề xuất.

## 10. Lệnh client gửi

| Lệnh | Khi nào | Server |
|---|---|---|
| `5` | `204`, nút Sẵn sàng | khung |
| `698` | chủ bàn bấm Bắt đầu | khung (`OnStartNowAsync`) |
| `1504` | lật (§7.1) | §7.2 |
| `102`, `106`, `363`, `4` | chat, báo quây, tự sẵn sàng, rời bàn | khung |
| `603`, `604`, `605`, `606` | **không bao giờ**: `BaCayRequest` chỉ được gọi từ `onClickXepLai` (BCC:683-685), mà prefab của bundle `bacay` không nối hàm đó — prefab chỉ có `buttonFlipAllCardClick`, `onSwitchButtonAutoFlipAllCard`, `onTargetButtonClicked`, `sendReady`, `sendStart`, `onBackClick`, `onClickBtnChat` [ĐO: grep `"handler"` trong `*.prefab` hai client] | không có trong bảng lệnh ⇒ khung bỏ, đếm `unlisted` |

## 11. Lá úp — ai thấy gì

- Lúc chia: mỗi socket chỉ nhận 3 lá **của mình** (`Private`); ghế không được chia và người xem nhận `cs: []` (`Undealt`).
- Pha lật: lá của ghế khác chỉ đi trên dây khi **chính ghế đó** công khai (`1504`), và chỉ những lá nó công khai.
- Lá rút thêm chỉ có ở `1502` (đã kết ván); mọi bài lộ ở `1502`.
- `202`: chỉ dòng của chính người vào lại mang `cs`.
- Bot (phần F) đọc sự thật trong tiến trình, không qua dây; Cào Rùa không có quyết định nào để bot dùng sự thật (§16 R7, Q8).

Chốt (§16 R4): ở bàn thật, quét **mọi** khung tới từng socket; mỗi mã lá phải là của chính ghế đó, hoặc đã được ghế chủ công khai trước
khung đó, hoặc ở `1502`. Đột biến: `1504` mang cả tay thay vì lá mới ⇒ đỏ; `1500` của ghế khác lọt sang ⇒ đỏ; `202` mang `cs` dòng người
khác ⇒ đỏ.

## 12. Tiền

- **Giữ theo ván**: lúc chia khung giữ `HoldFor(b, n)` = **b** mỗi ghế; quyết toán cả ván một giao dịch (`RoundEnd`: Σ ròng + phế =
  **khoản nhà trả** — 3 × b khi có J♥Q♥K♥, 0 còn lại; không ghế nào âm quá phần giữ; `Collected` = tiền sàn người thua trả người thắng,
  không gồm thưởng). Ghế số dư dưới phần giữ không được chia (khung). `mM` của dòng `300` = b.
- Ghế được chia **không rời bàn giữa ván** (`MayLeave` = false): bấm thoát lúc đang chơi thì client tự hẹn rời cuối ván (HĐC §5.9 d).
- Sổ cái, tài khoản, kiểu tham chiếu: của bàn bài chung (V013), cộng chân nhà trả của §18 (tài khoản `house_capital` sẵn có, không AK,
  không RK mới). Không bộ đối soát riêng: `CardTablesReconciliation` (mở rộng ở §18) phủ mọi ván theo `game.card_game` — chứng minh bằng
  đột biến như Catte Q10.
- Số trên dây ≤ 2^53 − 1: mức lớn nhất 50.000 (Q3) × 8 người thua + thưởng = 550.000.

## 13. Thời gian

| Mốc | Client | Server đề xuất |
|---|---|---|
| Đếm ngược tới ván | thanh `startBetting(t, 7)` | `1503 T` 7.000 ms (§5) |
| Pha lật | không đồng hồ; nút rung ở `T − 1,5` s | `1500 T` 15.000 ms, đồng hồ cả bàn 15 s từ lúc chia [ĐỊNH NGHĨA, Q6] |
| Kết sớm | — | mọi ghế lật đủ ⇒ 1 s (§7.4) |
| Pha kết quả, N vòng rút thêm | `handlePendingPlayers` ở 4 + 5N + 1 s (§8) | **6,5 + 5N s** (+1,5 s biên, như Catte) |
| `tfeg` | BaCay không đọc | 5.000 ms (`ResultDisplay`) |

"Sẵn sàng" gửi trong pha kết quả được khung giữ tới khi pha xong.

## 14. Hành vi sẵn của client — ghi lại, không sửa

- Vào lại giữa pha lật: lá người khác đã công khai hiện úp tới `1502` (§9).
- Trang người xem (VIEWING) không chạy `showResult` ⇒ không thấy bảng điểm của ai (`showResult` chỉ vẽ khi PLAYING, :863-929).
- Thưởng J♥Q♥K♥ cộng hai lần ở trang đã vẽ hiệu ứng: hết từ gói X 26/12 (vá W-a, §8, Q2).
- Chip trên bàn chỉ vẽ được 8 mức (CCR:138-195: 100, 500, 1.000, 2.000, 5.000, 10.000, 20.000, 50.000); mức khác không có chip (Q3). Mức
  2.000 vẽ 100 + 500 + 500 (:150-154) — chỉ hình.
- Bộ đếm "không tương tác" tự rời bàn (`configCaoRua`, :161-171; `_soVanKhongThaoTac` 3 ván) là của client; server không gửi
  `configCaoRua` ⇒ client dùng mặc định.

## 15. Hitclub khác gì

- Bundle `bacay`: giống hệt Go88 trừ dòng `import` [ĐO: diff 10 tệp]. Phần chung lệch dòng như bảng viết tắt. Ảnh luật trùng từng byte.
- Ô sảnh: tới 26/12 cả hai `capturedLobby` có `vgcg_15` `comingSoon`, ngoài mọi tab (§1). Từ R12: `comingSoon` false, ngay sau Catte ở cả
  sáu tab; Hitclub thiếu frame `37` nên vẽ ô mặc định có tên.
- Dây giống nhau ⇒ một hiện thực cho cả hai cổng; không công tắc cổng.

## 16. Việc phải làm

**Họ mới `CaoRua`** (một bản ⇒ mã ở tầng họ, `CLAUDE.md` §2; Q9 duyệt). Migration SQL **V761–V763** (dải làn V760–V769; Catte giữ V760):
V761 chân nhà trả (chung), V762 xác nhận ràng buộc của V761 (giao dịch riêng, khuôn V059), V763 Cào Rùa; EF **20261222110000**,
**…120000**, **…130000**. PG test: container `game-catte-pg`, cổng 55502, `-m 2g`. Mỗi bước một commit (tiếng Anh). Thứ tự và khuôn như
Catte C0–C11. **Trình tự (lead 2026-12-17)**: R0 thiết kế B1 (§18) → lead duyệt → H1–H3; R1, R2 làm song song trong lúc chờ. Phần chung
(H1–H3) ở commit riêng, để lead soát độc lập trước khi gộp.

| # | Bước | Verify | Đột biến |
|---|---|---|---|
| R0 | Hợp đồng này + thiết kế §18; dòng 604 ở `docs/cong/README.md` §5; dòng thuật ngữ cuối `docs/THUAT-NGU.md` (cùng commit mã đầu tiên) | `python -B tools/doc_refs.py` sạch | — |
| H1 | **Chân nhà trả, phần khung + kho** (§18.4 mục 1–6): seam `RoundEnd.HousePaid`, `TableRules.HouseBonusStakes`, `SettleRequest.HousePaid` (bản đóng băng sửa cùng commit), `CheckEnd`, phanh, bút toán, khoá, ý định; SQL V761 + V762; EF | §18.6: mọi bài bàn bài có sẵn xanh KHÔNG sửa; bài mới khung + PG | §18.7 |
| H2 | **Chân nhà trả, đối soát + admin** (§18.4 mục 7, 9) | §18.6 đối soát, nén | §18.7 |
| H3 | Sổ tay: `docs/THIET-KE-P6.md` §5.6 trỏ về §18; dòng thuật ngữ | `doc_refs` sạch | — |
| R1 | Luật thuần `backend/src/Games.CaoRua` + `tests/Games.CaoRua.Tests`: chấm điểm (công thức §3), hạng, rút thêm nhiều vòng, chia đều khi cạn bộ, thưởng J♥Q♥K♥ do nhà trả (B1: `HousePaid` = 3 × b, trong `Net` người nhận), phế, `MaximumLoss` = b; ghi ván (bộ bài, lá công khai) | bài kiểm từng luật §4; so bộ chấm với `getTotalScore` / `getScoreOfCard` trên cả 22.100 tay ba lá và 52 lá đơn; chạy ngẫu nhiên hàng vạn ván (Σ ròng + phế = nhà trả, nhà trả ∈ {0, 3 × b}, lỗ ≤ b, đúng một người thắng hoặc chia đều) | 10 tính là "tây" ⇒ đỏ; bù (0) cao nhất ⇒ đỏ; rút thêm cộng dồn lá các vòng ⇒ đỏ; bỏ thưởng ⇒ đỏ; phần lẻ khi chia đều rơi mất 1 xu ⇒ đỏ |
| R2 | Khung dây `Platform.Protocol/CaoRua` (`CaoRuaWire`, `CaoRuaFrames`): `1503`, `1500` (có / không bài), `1504`, `1502`, `202` ba dạng | bài vàng từng khung; tên ô đúng từng ký tự (thuộc tính tường minh) | `acps[k][i].cs` thành mảng ⇒ đỏ; `acps` vắng khi không hoà ⇒ đỏ; dòng mình ở `202 re` thiếu `rr` ⇒ đỏ |
| R3 | Khối host `Platform.GameHost/Games/CaoRua`: `CaoRuaGame` (`ITableGame`, `ISteerableDeal`), `CaoRuaRound`, `CaoRuaClock`, `CaoRuaWords`, `CaoRuaFrameTypes`; `ReadyThenCountdown(1503, 7 s)`, `EveryStake`, bàn 9 ghế, 8 mức (Q3); `CaoRuaModule` trong `CardTableModules`; `new(15, 604)` trong `SimmsJsonTables` | bài vòng đời ván (như `MauBinhGameTests`): `1504` lá mới / lá cũ im lặng / mã lạ bị từ chối, kết sớm khi mọi ghế lật đủ, kết khi hết giờ, đồng hồ cũ không đổi gì, vào lại thấy đúng §9, mọi lệnh là bước hoặc lời từ chối | `1504` gửi lại lá cũ ⇒ bài "im lặng" đỏ; bỏ kết sớm ⇒ đỏ |
| R4 | Chốt lộ bài ở bàn thật (như `CatteTableRunTests`): mọi khung tới mỗi socket | đếm khung đã quét > 0 và có mặt một lá biết trước của chính ghế | ba đột biến §11 |
| R5 | Migration V763: `game.game_switch` (604, **đóng**) rồi `game.card_game` (604, `house_bonus_stakes` 3), khuôn V760; EF `20261222130000_CaoRuaTable` (+ `.Designer.cs`); sửa `GameSwitchTests` (`BaseStreamSwitches` +1 theo thứ tự gộp — Bát Môn gộp trước ⇒ 53), `LiveMigrationTests`; dòng `docs/README.md` §3 | test migration xanh; `doc_refs` thấy công tắc 604 có dòng; `house_bonus_stakes` của 604 = `CaoRuaGame.Rules.HouseBonusStakes` | công tắc mở ⇒ `GameSwitchTests` đỏ; 604 ghi 2 ⇒ bài khớp cap đỏ |
| R6 | PG thật (host Hitclub): ván thường, ván hoà có rút thêm, ván J♥Q♥K♥ (lái bài) — quyết toán đúng §4.4 trên sổ, `house_capital` −3 × b đúng ván thưởng; `CardTablesReconciliation` sạch | `COUNT` / tổng trên `ledger.*` khớp bảng tiền; bộ đối soát chạy trên ván 604 (đếm > 0, có ván `house_paid` > 0) | lệch ròng 1 xu ⇒ khung `CheckEnd` từ chối; trả thừa 1 xu cho người thắng ⇒ đối soát đỏ |
| R7 | Bot: `CaoRuaBotGame` + `CaoRuaBotPlayer` (`See`) — sẵn sàng theo `204`, lật bài theo nhịp người (kéo từng lá hoặc lật tất cả, 3–10 s sau chia). Không não "Siêu cao thủ": ván không có quyết định nào (Q8). "Nhả" và ván thường đi qua lái chia: `ISteerableDeal.Strength` = kết cục thật của ghế (thắng trước, kể cả các vòng rút thêm; rồi hạng) | ván toàn bot ở bàn thật chạy hết, 0 lời từ chối, 0 nước máy; `Strength` cao nhất một mình đúng là người thắng trên hàng vạn bộ; `TopNotAmong` / `Biased` đưa người thắng đúng nơi | `Strength` bỏ vòng rút thêm ⇒ bài "người thắng một mình" đỏ |
| R8 | Admin: `CardReplays` (phát lại 604 theo luật Cào Rùa: chia, lật, rút thêm, quyết toán), `CardDealAdmin.NamedHands[604]` (`three_faces` = Ba Tây, `jqk_hearts`), tên bước ("Lật"), `CARD_GAMES[604] = 'Cào Rùa'` | `CardReplayCaoRuaTests`; trang "Game bài" lọc được 604 | phát lại sai luật ⇒ đỏ |
| R9 | Admin hiện nhà trả (lead 2026-12-17): `CardTablesAdmin.GlanceAsync` + `HousePaid` / `StagedHousePaid` (tổng quan 604 khép), `CardBotAdmin.DayAsync` / `StagedDayAsync` + `HousePaid` (một lần mỗi ván, không theo ghế bot); trang Tổng quan, Thống kê (ngày, mức), Bot, chi tiết ván hiện các số của H2 và của R9; tsc 0. Rồi golden Composition ghi lại (commit riêng) | `CardHousePaidAdminTests` (PG thật, hai bot mỗi ván): tổng quan khép, ngày bot đọc nhà trả một lần mỗi ván; `*Composition*` của GameHost.Tests và Api.Tests xanh | tổng quan bỏ nhà trả, phần dàn sẵn đếm cả ván có người, ngày bot / dàn sẵn cộng theo ghế, ngày bot đọc 0 ⇒ đỏ; bỏ `housePaid` khỏi kiểu ⇒ tsc đỏ |
| R10 | e2e `genb-local` (gid 15, `e2e/genb-caorua-wire.mjs`, không trình duyệt): bàn 9 ghế qua `308` `Mu:9`, ba người thật (bot tắt như Catte (a)); `204` → `5` → `1503` → `698` → `1500`; một người kéo từng lá rồi "Lật tất cả" (người khác chỉ nhận lá mới), một người lật cả ba, một người không lật (ván kết khi hết giờ); một mã lạ bị từ chối, sổ không đổi; vào lại giữa pha lật (`202 re:true`, `cs` 3 lá, `rr` 3); một ván admin set `named:jqk_hearts` (nhà trả 3 × b: `house_capital` giảm đúng, `1502` mang số thật); kiểm số dư và sổ, cả hai cổng | kịch bản PASS cả hai cổng, đối soát của worker sạch | `1504` mang cả tay ⇒ đỏ đúng bước |
| R11 | `docs/NHAT-KY.md`, báo lead: bảng commit, số bài, đột biến, golden, migration; mục "Chờ gói" W-a ở `VA-CLIENT.md` hai cổng | — | — |
| R12 — viết xong 26/12 | **Sau khi gói X phát hành** (Q7): một commit sảnh cho 603 + 604 theo cơ chế "ô sửa có chủ đích" (`SimmsJsonLobby`), bài test sảnh, `lobby_art_check` | bài sảnh xanh; ô 604 có trong tab ở cả hai cổng | bỏ ô khỏi tab ⇒ bài sảnh đỏ |

Chạy kiểm: build `dotnet build Platform.slnx --no-incremental -nodeReuse:false`, rồi `dotnet test --project tests/<P> --no-build --
--filter-class "*CaoRua*"` + Architecture + Composition + `*Reconcil*` + test migration.

Khung bàn chung đổi hai chỗ: chân nhà trả (§18, H1–H3) và móc dựng bài đích danh của người chia (Q13; mặc định không dựng ⇒ mọi game khác
đi đúng lối cũ).

R6 đo được (2026-12-17): `house_capital` là tài khoản đơn của nhà, và giám đốc bot Sicbo (`SicboBotDirector.cs:20-47`, mỗi phút khi giữ
khế ước) nạp nó từ `coin_issuance` lên 1.000.000.000 khi xuống dưới 100.000.000 (`BotFund.TopUpSystemAsync`) — trong host đầy đủ, chênh
số dư trước/sau ván thưởng lẫn cả khoản nạp ⇒ R6 (và R10) kiểm **bút toán của chính ván** trên `house_capital` (−3 × b, chỉ ván thưởng),
không kiểm chênh số dư. Trả thừa 1 xu cho người thắng (sổ vẫn cân) làm đỏ HAI kiểm của bộ đối soát, cùng một ván:
`CardRoundPostsWhatItsRowsSay` và `CardRoundRowsAddUp` (số dư sau ván ghi trên dòng ghế).

R7 đo được (2026-12-17): `CaoRuaBotPlayer` **không** ghi đè `See` (mặc định bỏ qua sự thật bàn đẩy cho ghế máy — Q8: không não, không
quyết định), nên "(`See`)" ở dòng R7 chỉ còn nghĩa "bot không nhìn gì ngoài khung của ghế". Nhịp lật như trang: kéo 0–3 lá từng lá, thứ tự
riêng, `{uid, cs:[1 mã]}` (`callBackCardFlip` BCC:616-624 — kéo đủ ba lá thì trang không gửi "tất cả", bot cũng vậy), phần còn lại
bằng "Lật tất cả" `{uid, cs:[3 mã theo thứ tự chia]}` (`buttonFlipAllCardClick` :625-639); lần đầu 3–10 s sau khi bot thấy `1500` (nút
hiện ở giây 3, rung ở 13,5 s — :190-199), mỗi lần sau 0,4–1,6 s, lần nào rơi quá 12 s thì thành "Lật tất cả" lúc 12 s (hoặc 0,4 s sau
lần trước) ⇒ ván kết sớm (§7.4), không bao giờ chờ đồng hồ 15 s. Vào lại (`202 re`) thì lật cả ba một lần, 0,4–1,6 s sau. Gần cuối: mọi
ghế khác đã lật đủ ba lá (đếm mã mới trong `1504`), bot còn lá úp — ở ván director dàn cho người, bot cuối giữ lá cuối và bàn giữ **đồng
hồ chung** của bàn (đã đo ở bàn thật). Bàn Cào Rùa chỉ có loại 9 ghế ⇒ bài cần gạt ở bàn thật dùng bàn 9 ghế, một bot. Chỗ đăng ký
`CaoRuaBotGame` trong `CaoRuaModule` do golden Composition giữ (R9 ghi): bài bàn thật đưa bot thẳng vào bàn thử, không qua module.

R10 đo được (2026-12-17): `e2e/genb-caorua-wire.mjs` qua `genb-local` (`E2E_CARD_GID=15`, ba người thật, bot tắt — 604 không có dòng
`card_bot_settings`) PASS cả hai cổng trên bản build `--no-incremental`; đối soát của worker sạch (32 tài khoản, 7 giao dịch, 29 bút toán).
Bàn 9 ghế ở mức cao nhất `311` đưa (50.000). `308` trả `ri.rid` của bàn (…235), khác `rid` của dòng mức đó ở `300` (…234, dòng của pool):
kịch bản tìm dòng `300` theo gid / `Mu` / `b`, người thứ hai và thứ ba bấm dòng đó và vào đúng bàn (như Catte). Ván 1: một ghế không lật
⇒ kết khi hết giờ, `1502` của chủ bàn tới 15,07–15,17 s sau `1500` của nó; vào lại giữa pha lật: `202 re:true`, `gS` 4, `rmT` ≈ 12.200 ms,
`cs` + `rr` 3 chỉ ở dòng mình;
"Lật tất cả" sau một lá đã kéo chỉ báo hai lá mới, bấm lại thì im lặng; lá không phải của mình bị từ chối riêng ghế đó, sổ không đổi.
Một lần chạy Go88 gặp hoà 8 – 8: `acps` một vòng rút thêm, người rút cao hơn thắng. Ván 2 (admin set `named:jqk_hearts`): ghế thứ ba nhận
đúng 43 / 47 / 51, mọi ghế lật đủ ⇒ kết 1,2–1,4 s sau `1500`; `house_paid` 150.000 = −(bút toán `house_capital` của chính ván);
Σ ròng 148.000 + phế 2.000 = nhà trả; `1502` mang số thật cho người nhận (`mX` 248.000 = 98.000 + 3 × b, W-a). Quét lộ bài tới `1502`:
43–44 khung ván 1, 28 khung ván 2, không lộ. Đột biến `1504` mang cả tay (`_state.Deal.HandOf(seat)` thay `revealed.Turned`) ⇒ đỏ đúng
bước "the owner drags a card over" (khung mang ba lá), đối soát vẫn sạch.

Thời gian ván đo bằng đồng hồ của máy chạy kịch bản (cũng là đồng hồ của host game), từ lúc `1500` tới socket chủ bàn đến lúc `1502` tới. Không
dùng `ended_at − held_at` của DB: trên máy này PG chạy trong VM của Docker Desktop, đồng hồ VM chậm ~3 % và cứ ~25 s bị đồng bộ giật tới
~0,7 s [ĐO 17/12], nên một ván 15 s đọc ra 14,6–15,6 s (sau rebase một lượt Go88 đỏ vì 14,60 s). Số của DB vẫn in kèm, không kiểm.
Đột biến đồng hồ lật ngắn đi 0,5 s (`T` vẫn 15000) ⇒ đỏ: 14,66 s theo đồng hồ máy, trong khi DB ghi 15,23 s — phép kiểm cũ bằng DB để lọt.

## 17. Câu hỏi cho lead — đã quyết (lead "Prompt Game", 2026-12-17)

| # | Câu hỏi | Quyết định |
|---|---|---|
| Q1 | Ai trả thưởng J♥Q♥K♥ (3 × b)? | **B1 — nhà cái trả.** Lý do của lead: B2 bắt giữ 4 × b ở MỌI ván để trả một sự kiện 1/22.100; người có số dư từ b tới 4b bị chặn ở mọi ván, khác hẳn Go88 thật (bàn `mM` = b, người thua chỉ mất tiền sàn). B1 khớp bản thật, giữ 1 × b; chủ muốn "giống real nhất". Vì B1 chạm đường tiền chung của mọi game bài: **thiết kế trước (§18), lead duyệt rồi mới viết mã**; test và đột biến tối thiểu như §18.6–18.7; lead cho soát độc lập phần chung trước khi gộp |
| Q2 | `mX`, `m` của `1502` cho người nhận thưởng? | **W-a.** Server gửi số thật; vá ở `VA-CLIENT.md` hai cổng, đã phát hành 26/12: bỏ hai phép cộng BCC:781-790, giữ hiệu ứng. Ghi rõ hệ quả khi chưa vá (§8) |
| Q3 | Mức cược? | **8 mức** theo bảng chip client (100 … 50.000), khớp Go88 thật |
| Q7 | Ô sảnh `vgcg_15` | **Sửa, nhưng sau khi gói X phát hành** (gói X giữ hai commit server sửa `SimmsJsonLobby`; làm bây giờ sẽ đè nhau). Ngay bây giờ: báo ô `vgcg_18` có cùng vấn đề không — đã báo: không (§1). Sau gói X: MỘT commit sảnh cho 603 + 604 (§16 R12) |
| Q4 | Rút thêm, cạn bộ | Duyệt: so riêng lá vừa rút; cạn bộ thì chia đều (§4.3) |
| Q5 | Phế | Duyệt: 2 % tiền sàn người thắng thu; thưởng không chịu phế |
| Q6 | Thời gian | Duyệt: 7 / 15 / kết sớm 1 / 6,5 + 5N s (§13) |
| Q8 | Bot | Duyệt: chỉ nhịp sẵn sàng / lật; nhả qua lái chia, `Strength` = kết cục thật; không dòng `card_bot_settings` |
| Q9 | Tên họ | Duyệt: **`CaoRua`** |
| Q10 | Danh sách | Duyệt: `EveryStake`, chỉ bàn 9 ghế |
| Q11 | `1504` | Duyệt: chỉ lá mới; không mã mới thì im lặng; mã lạ thì từ chối |
| Q12 | `202` pha kết quả | Duyệt: `gS` 5 + `fi` (`acps` rỗng) |
| Q13 | Set `named:jqk_hearts`: một ghế cho trước có J♥Q♥K♥ một lần trong 22.100 ván, người chia dò 20.000 ván rút (`TableDealer.NamedCandidates`) ⇒ trúng ~60 %. Giữ (A), nâng số ván dò (B), hay để game dựng bài (C)? | **C** (lead, 17/12), kèm điều kiện: móc TUỲ CHỌN trong `ISteerableDeal` (`DrawHolding`, mặc định `null` ⇒ dò như cũ), game khác không đổi byte nào (golden và bài Catte, Sâm, Phỏm, Liêng, Xì Tố xanh, không ghi lại); ván dựng là hoán vị đủ 52 lá, ghế được set có đúng J♥Q♥K♥, phần còn lại xáo bằng nguồn ngẫu nhiên mật mã của bàn (`Deal.Around`); chỉ dùng khi admin ĐÃ set. Ba Tây (~1 % mỗi ván) vẫn dò. Đo: 1.000 lần set, 2–9 ghế, trúng 1.000; đột biến móc trả `null` ⇒ 586/1.000 |
| Q14 | Auto thua của 604? | **Không** (lead, 17/12), như Catte Q8 (`HOP-DONG-CATTE.md`:378): `AutoLose.tsx` chỉ có game có giờ đóng, server không có auto thua cho bàn bài ⇒ một dòng 604 ở đó là nút chết. Trang đặt bài không có ô auto thua. "Cho người thua" đi qua cần gạt "Ván thường, bài mạnh nhất về bot" ở trang Bot (`CardBots.tsx`; R7 đo `WonReached == Won`). Không làm cần gạt auto thua mới trong `TableDealer` |

Số: V761 + EF 20261222110000 đúng dải (§16 dùng V761–V763, EF …110000–…130000, cùng dải). `BaseStreamSwitches` theo thứ tự gộp (Bát Môn gộp
trước).

## 18. Thiết kế B1 — chân "nhà trả" của bàn bài [DUYỆT 2026-12-17, §18.8]

Mục tiêu: một ván bàn bài **giữ theo ván** nhận được tiền nhà cái trong **chính giao dịch quyết toán** — Cào Rùa: thưởng J♥Q♥K♥ 3 × b.
Mọi game bài khác **không đổi hành vi, không đổi số, không đổi chuỗi ý định** (khoá chống trùng so nội dung). Không thêm loại tài khoản,
không thêm loại tham chiếu, không thêm loại giao dịch. Tên trong mã (dòng thuật ngữ mới cùng commit H1): **`HousePaid`** — khoản nhà cái trả
vào một ván; **`HouseBonusStakes`** — trần của khoản đó ở một game, tính bằng số mức cược của bàn.

### 18.1 Bất biến

| # | Bất biến | Trước | Chặn ở |
|---|---|---|---|
| I1 | **Σ ròng + phế = khoản nhà trả** | Σ ròng + phế = 0 | khung `CheckEnd`, phanh của kho, đối soát; và tổng bút toán = 0 của sổ (ràng buộc hoãn tới `COMMIT`, §3.2 quy tắc 7) |
| I2 | 0 ≤ nhà trả ≤ `HouseBonusStakes` × mức bàn; `HouseBonusStakes` = 0 ở mọi game trừ 604 (= 3) ⇒ ở mọi game khác nhà trả = 0 và I1 về đúng bất biến cũ | — | khung, phanh, trigger DB, đối soát |
| I3 | Nhà trả ≠ 0 chỉ ở ván **đã quyết toán** của mô hình **giữ theo ván**: ví bàn (Liêng, Poker, Xì Tố) không có chân nhà | — | `CHECK` trên dòng ván, phanh của ví bàn, đối soát |
| I4 | Không đổi: ròng ≥ −phần giữ; `Collected` (gốc phế) không gồm thưởng; phế ≤ ⌊`Collected` × `rake_bp` / 10.000⌋ ⇒ thưởng không chịu phế | như cũ | như cũ |
| I5 | Bút toán của quyết toán: mỗi ghế table stack −hold, main +(hold + ròng); pending phế +phế; **`house_capital` −nhà trả** (chỉ khi > 0). Tổng: −Σhold + Σhold + Σròng + phế − nhà trả = 0 ⇔ I1 | không có chân nhà | sổ cái; đối soát từng tài khoản |

**Trần chỉ được tăng** (lead soát H1/H2, 2026-12-17): `house_bonus_stakes` của một game chỉ được tăng; muốn tắt thưởng thì đổi luật C#
(`TableRules.HouseBonusStakes = 0`), **không** hạ cột DB. Hạ cột thì các ván đã quyết toán có `house_paid` trên trần mới: đối soát
`CardRoundRowsAddUp` báo chúng (nó so với trần hiện hành, `LedgerReconciler.CardTables.cs:430`, :454), và mọi `UPDATE` sau đó trên các dòng
ấy vướng `GAM20`. Không có trigger trên `card_game` giữ luật này: là luật của người viết migration, soát khi duyệt (ghi cả ở chú thích V761).

### 18.2 Tài khoản

- **`house_capital`** (kind 31): đã có từ V002 — singleton, id `8000000000000031`, `allow_negative` true (V002:107, :159) — vốn nhà của mọi
  game nhà cái (Bắn Cá `BanCaSessionStore.cs:190`, Aviator `AviatorRoundStore.cs:704`, hũ Live). Loại khai báo tường minh (§3.1 quy tắc 5),
  thuộc `OwnClaims` của bộ đối soát (`LedgerReconciler.cs:207-212`). **Không AK mới, không RK mới**: giao dịch vẫn là `Settle` (21) tham
  chiếu `TableRound` (RK 3).
- Được âm ⇒ thưởng không bao giờ bị từ chối vì nhà hết vốn: ván đã chơi đúng luật, từ chối nghĩa là huỷ một ván đúng — không có đường đó.

### 18.3 Một giao dịch, thứ tự khoá

- Vẫn **một** giao dịch sổ cái `PostWithinLockedAsync` (`CardTableStore.Money.cs:570-578`), khoá tăng dần theo `account_id`
  (`PostgresLedger.cs:223`: `Distinct().Order()`).
- Id: tài khoản ghế (id thường) < pending phế (7e15 + 3200 + shard, V013:44-57) < `house_capital` (8e15 + 31) ⇒ `house_capital` khoá
  **cuối cùng**, giữ ngắn nhất.
- Chỉ khoá `house_capital` **khi nhà trả > 0** — như pending phế chỉ khoá khi phế > 0 (`CardTableStore.Money.cs:564-568`). Ván không
  thưởng của Cào Rùa (≈ 22.099/22.100) và mọi ván của game khác **không chạm** hàng `house_capital` (hàng nóng của mọi game nhà cái).

### 18.4 Mọi chỗ chạm

| # | Chỗ | Đổi | Mọi game khác |
|---|---|---|---|
| 1 | `Platform.GameHost/Tables/Abstractions/TableGame.cs` — **seam đóng băng 2** (`FrozenSeamsTests`) | `RoundEnd` (:404) thêm `long HousePaid = 0`, tham số cuối; `TableRules` (:89) thêm `int HouseBonusStakes = 0`, tham số cuối. `TableGame.frozen.txt` lên REVISION 6, **cùng commit** (luật của bản đóng băng) | không sửa dòng nào: mặc định 0 |
| 2 | `Platform.GameHost/Tables/TableActor.Round.cs` | `CheckEnd` (:801-834): `sum + rake == HousePaid` thay `== 0`; `HousePaid < 0` hoặc `> HouseBonusStakes × stake` (Int128) ⇒ ném. `SettleAsync` (:1023-1030) truyền `end.HousePaid` | cùng phép kiểm, với 0 |
| 3 | `Platform.Infrastructure/Tables/TableStoreContract.cs` — **seam đóng băng 1** | `SettleRequest` (:748) thêm `long HousePaid = 0`, tham số cuối; `TableStoreContract.frozen.txt` sửa cùng commit | mặc định 0 |
| 4 | `CardTableStore.Money.cs` | `ReadHouseMostAsync` (mới, :1247-1256): đọc trần `r.stake × g.house_bonus_stakes` (nối `game.card_game`) **trong** giao dịch quyết toán, chỉ khi `HousePaid` > 0 (:612); `ReadRoundAsync` không đổi. `toLock` (:564-568): + `house_capital` khi `HousePaid` > 0. `SettlementBrake` (:700-753): `nets + rake == HousePaid`; `HousePaid` ngoài [0, trần] ⇒ phanh. `SettleWorkAsync` (:657-667): + bút toán (`house_capital`, −`HousePaid`) khi > 0. `SettleSql` (:674-694): ghi `house_paid`. `SettleIntent` (:764-778): nối `\|house {HousePaid}` **chỉ khi > 0** | chuỗi ý định giữ nguyên từng byte; không khoá thêm; bút toán như cũ |
| 5 | `CardTableStore.Stack.cs` | `StackSettlementBrake` (:660): `HousePaid` ≠ 0 ⇒ phanh | ví bàn như cũ |
| 6 | **SQL V761** (sống bên cạnh game, khuôn V050) | `game.card_game ADD COLUMN house_bonus_stakes smallint NOT NULL DEFAULT 0` + `CHECK (0..100)` (bảng nhỏ). `game.card_round ADD COLUMN house_paid bigint NOT NULL DEFAULT 0` (mặc định hằng: không viết lại bảng) + `ck_card_round_house_paid CHECK (house_paid >= 0 AND (house_paid = 0 OR (status = 2 AND money_model = 1))) NOT VALID`. Trigger chỉ khẳng định `trg_card_round_assert_house_paid` AFTER UPDATE `WHEN (NEW.house_paid <> 0)`: `house_paid ≤ stake × card_game.house_bonus_stakes` của game của ván, `GAM20` (mã trống kế tiếp: GAM01–GAM19 đã dùng [ĐO grep]). `GRANT UPDATE (house_paid)` cho `platform_app` (V013:610 cấp theo cột), `GRANT SELECT (house_paid)` cho `backoffice_app` (V210:10-12). **V762**: `VALIDATE CONSTRAINT ck_card_round_house_paid` trong giao dịch riêng (khuôn V059: SHARE UPDATE EXCLUSIVE, không chặn người ghi) | mọi dòng nhận 0 từ mặc định; trigger không chạy (điều kiện `WHEN`); **không backfill, không `UPDATE` nào** ⇒ không có bẫy "backfill xanh giả trên template rỗng" (`CLAUDE.md` §4) |
| 7 | `LedgerReconciler.CardTables.cs` | `CardRoundPostingsSql` (:315-366): `expected` thêm dòng `house_capital` = −`r.house_paid` cho giao dịch `Settle` khi `house_paid` <> 0 (so từng tài khoản, hai chiều — sẵn có). `CardRoundRowsSql` (:433-488): `s.nets + r.rake <> 0` → `<> r.house_paid`; thêm vế: `house_paid` < 0, > `stake × house_bonus_stakes` của game (nối `game.card_game`), hoặc ≠ 0 ở ván chưa quyết toán / ví bàn. `Claims` không đổi (RK 3 của bộ; `house_capital` của `OwnClaims`) | điều kiện cũ là trường hợp `house_paid` = 0 |
| 8 | Nén P7b (`ledger.compact_rounds`, V590:690) | **không đổi**: lô ghi mọi tài khoản không phải ký quỹ vào `ledger.compaction_account` theo (tài khoản, game) (V590:1059-1117) ⇒ chân `house_capital` được ghi như mọi tài khoản; tổng ghi = 0. N3 (main = vị thế): vị thế bàn bài lấy từ `seat.net` (`report.round_positions`, V016:240-253), mà ròng đã gồm thưởng ⇒ khớp. Kiểm bằng bài (§18.6) | — |
| 9 | Admin | `CardRoundsAdmin` chi tiết ván (:154-218): thêm `house_paid` ("Nhà trả thưởng"). `CardStatsAdmin` theo ngày / mức (:83-111, :150-167): cộng `house_paid` để số của trang vẫn khép (người + bot + phế = nhà trả). Phát lại (`CardReplays`) không đọc sổ: bản phát lại 604 nêu ghế nhận thưởng (R8). R9 (lead 2026-12-17): tổng quan (`CardTablesAdmin.GlanceAsync`) và hai bảng ngày của trang bot (`CardBotAdmin`) cũng đọc `house_paid`; các trang hiện số | cột = 0 |
| 10 | Thống kê / lịch sử người chơi (`report.round_positions`, `HistoryRounds`) | **không đổi**: đọc `seat.net` | — |

### 18.5 Đường lỗi

- Phanh của kho ⇒ `Invalid` ⇒ khung xuống một bậc: huỷ-hoàn hoặc cách ly ván (`TableActor.Round.cs:1077-1082`); không đồng nào đi.
- Tường DB (`GAM20`, `ck_card_round_house_paid`) chỉ chạm tới khi cả khung lẫn phanh đã sai. Lỗi nổ **trước** `COMMIT` ⇒ giao dịch đã
  rollback, không đồng nào đi. Kho gọi `PostgresException` không thoáng qua là `Invalid` (`CardTableStore.Money.cs:1203-1209`; ví bàn:
  `InvalidOf`, `CardTableStore.Stack.cs`) ⇒ khung đi đúng đường của phanh: huỷ-hoàn ván (`TableActor.Round.cs:1077-1082`). **Không** gửi lại
  cùng khoá: cùng yêu cầu gặp lại cùng tường — gửi lại là lặp mãi. (Bản trước của mục này ghi "không rõ, gửi lại cùng khoá" — sai; lead
  soát H1/H2, 2026-12-17.)
- `house_capital` âm được ⇒ không có lỗi "nhà hết tiền".

### 18.6 Test (PostgreSQL thật, `Platform.Ledger.Tests`; khung ở `Platform.GameHost.Tests`)

1. **Mọi game bài khác giữ nguyên số**: không sửa một bài có sẵn nào của `Tables/`, `Reconciliation/Card*`, `Compaction/Card*`, khung
   bàn, golden Composition (chỉ thêm 604 ở R9); bài mới: chuỗi ý định của `HousePaid` 0 trùng từng byte chuỗi vàng của bản cũ; mọi
   `TableRules` của `CardTableModules` trừ 604 có `HouseBonusStakes` 0, mọi dòng `game.card_game` trừ 604 có `house_bonus_stakes` 0.
2. **Ván thưởng đi thật** (game thử có trần 3): `house_capital` −3 × b, người nhận +ròng đúng, phế chỉ trên `Collected`; đối soát sạch và
   đã thấy dữ liệu (đếm ván `house_paid` > 0 ≥ 1); ván thưởng mà người nhận thua ván (+2 × b).
3. **Phanh**: nhà trả thừa / thiếu 1 xu so với Σ ròng + phế; nhà trả ở game trần 0; nhà trả âm; nhà trả ở ví bàn ⇒ `Invalid`, sổ không
   đổi (đếm `ledger.entry`).
4. **Tường DB** (vai runtime, không qua phanh): `UPDATE` `house_paid` ở ván đang chơi, ở game trần 0, trên trần, ở ví bàn ⇒ lỗi đúng mã.
5. **Đối soát bắt lệch** (vai chủ, `session_replication_role = replica`, như các bài đối soát sẵn có): sửa `house_paid` của dòng ván ⇒
   `CardRoundRowsAddUp` đỏ; sửa bút toán `house_capital` ⇒ `CardRoundPostsWhatItsRowsSay` đỏ.
6. **Nén**: một lô có ván thưởng ⇒ lô qua, `compaction_account` có dòng `house_capital`, đối soát sau nén sạch.
7. **Khung**: `CheckEnd` nhận ván thưởng đúng; từ chối Σ ≠ nhà trả, nhà trả âm, nhà trả ở game `HouseBonusStakes` 0.

### 18.7 Đột biến (ba cái tối thiểu của lead, cộng các tầng)

| Đột biến | Phải đỏ |
|---|---|
| Kho ghi `house_paid` = `HousePaid` + 1 trên dòng ván (bút toán đúng) | đối soát: `CardRoundRowsAddUp` và `CardRoundPostsWhatItsRowsSay` |
| Bút toán `house_capital` −(`HousePaid` − 1) | tổng bút toán ≠ 0 ⇒ sổ không commit (bài PG 2) |
| Chân nhà lọt vào game khác (Tiến Lên trả 1 xu nhà): lần lượt bỏ từng tầng | `CheckEnd` (bài khung) → bỏ nó: phanh (bài PG 3) → bỏ phanh: `GAM20` (bài PG 4) → bỏ trigger: đối soát (bài PG 5) |
| Bỏ chân nhà (luật Cào Rùa không trả thưởng) | bài luật thuần R1 + bài PG R6: người nhận thiếu 3 × b |
| Luôn nối `\|house 0` vào chuỗi ý định | bài chuỗi vàng (18.6 mục 1) |
| `CHECK` cho `house_paid` ≠ 0 ở ván chưa quyết toán | bài PG 4 |

Commit: H1 (khung + kho + SQL + bản đóng băng + bài 1–4, 7), H2 (đối soát + admin + bài 5–6), H3 (tài liệu) — tách khỏi commit Cào Rùa
để lead soát độc lập phần chung.

### 18.8 Lead duyệt (2026-12-17) — bốn điều kiện

Duyệt rõ việc sửa hai seam đóng băng: `RoundEnd.HousePaid = 0`, `TableRules.HouseBonusStakes = 0` (TableGame.cs), `SettleRequest.HousePaid
= 0` (TableStoreContract.cs) — tham số cuối, mặc định 0; bản đóng băng lên REVISION 6. Thân commit H1 ghi "frozen seam change approved by
the lead 2026-12-17, additive, default 0". Bằng chứng: mọi bài bàn bài sẵn có xanh mà không sửa (Sunwin là repo riêng: không cần build nó).

1. **`GAM20` khẳng định cả `AFTER INSERT OR UPDATE … WHEN (NEW.house_paid <> 0)`**, không chỉ UPDATE — hỏng thì đóng, không dựa vào việc
   hiện chưa có đường chèn ván đã quyết toán. Đột biến: INSERT một ván có `house_paid` vượt trần ⇒ đỏ.
2. **V761/V762 thử trên DB có dòng** (`CLAUDE.md` §4): `PostgresFixture.MigrateThroughAsync`, gieo `card_round` ở mọi trạng thái và cả hai
   mô hình tiền, rồi chứng minh: V761 không viết lại bảng; V762 VALIDATE qua trên dữ liệu đó; một dòng gieo vi phạm thì V762 dừng. Đối
   soát trong `atLatest`.
3. **Thứ tự gộp**: Bát Môn gộp trước (cũng dùng `house_capital`, cũng sửa đối soát). Khi rebase: kiểm `OwnClaims` của `house_capital` vẫn
   khép với cả hai.
4. **Soát độc lập**: H1 + H2 xong và xanh ⇒ báo lead TRƯỚC khi viết phần game Cào Rùa dùng nó. Lead cho một vòng soát đối kháng đường tiền
   chung; sửa xong mới gộp cùng 604.

Trình tự: R1, R2 → H1–H3 → báo lead soát → R3…R12.
