# Hợp đồng dây — Cào Rùa (Go88, Hitclub; gid client 15 ↔ mã chuẩn 604)

Ngày: 2026-12-17 · Trạng thái: **DỰ THẢO — chờ lead duyệt** (hợp đồng, kế hoạch §16, câu hỏi §17). Cào Rùa là họ game mới, không có ở
Sunwin; mã chuẩn **604** do lead cấp (phiếu `game-catte-caorua`, đổi từ 5004 cùng đợt với Catte 603: `docs/cong/README.md` §5).

Khung bàn chung (sảnh, vào / ra, dòng ghế, `200`, `203`, `204`, `5`, `698`, chat, lỗi, vào lại) ở [`HOP-DONG-BAN-CHOI.md`](HOP-DONG-BAN-CHOI.md)
và [`THIET-KE-BAN-CHOI.md`](THIET-KE-BAN-CHOI.md). Cào Rùa gần Mậu Binh nhất — kế `GameController`, ván bắt đầu bằng đếm ngược, không có
lượt — nên nhiều chỗ dẫn [`HOP-DONG-MAU-BINH.md`](HOP-DONG-MAU-BINH.md). Ở đây chỉ ghi Cào Rùa dùng khung thế nào, cộng phần riêng.

Mục lục: 0 Tóm tắt · 1 Vận chuyển, gid, sảnh · 2 Phần của khung bàn chung · 3 Lá bài, điểm · 4 Luật · 5 `1503` · 6 `1500` · 7 `1504` ·
8 `1502` · 9 `202` · 10 Lệnh client gửi · 11 Lá úp — ai thấy gì · 12 Tiền · 13 Thời gian · 14 Hành vi sẵn của client · 15 Hitclub khác
gì · 16 Việc phải làm · 17 Câu hỏi cho lead

**Nguồn.** Mã client dịch ngược, chỉ đọc: Go88 `H:\clients\go88-m1` (HEAD `cea147504`), Hitclub `H:\clients\hitclub` (HEAD `7800956ec`),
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
   không mở được từ sảnh (§1, câu Q7).
2. **Bốn mã riêng còn sống** (BCM:2-10; BCC:200-245): `1503` đếm ngược tới ván, `1500` chia, `1504` lật bài (hai chiều), `1502` kết ván.
   `603`–`606` là mã chép từ Mậu Binh, không bao giờ đi trên dây (§10).
3. **Bắt đầu như Mậu Binh**: `StartPolicy.ReadyThenCountdown(1503, 7 s)` — `204` mời, `5` từ mọi ghế, `1503 {T:7000}`, chủ bàn bấm `698`
   hoặc hết giờ thì chia.
4. **Bàn 9 ghế**, 2–9 người, bộ 52 lá, mỗi người 3 lá. Mọi người góp **tiền sàn = mức bàn**. Sau khi chia **không có lượt, không cược**:
   người chơi chỉ **lật (cào)** bài của mình — thuần hình ảnh, không đổi kết quả. Hết 15 s, hoặc mọi người đã lật hết ⇒ so bài, rút thêm
   lá khi hoà, quyết toán, `1502`.
5. **Tiền giữ theo ván** như mọi game bài đời B: khung giữ `HoldFor` lúc chia, quyết toán một giao dịch.
6. **Thưởng J♥Q♥K♥ ×3 mức cược** (ẢNH): ai trả là câu Q1; client **tự cộng** khoản thưởng vào `mX`, `m` của `1502` — câu Q2.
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
  (`docs/cong/hitclub/VA-CLIENT.md`, mục ô mặc định). Mở ô là việc của sảnh chung, không phải của làn này ⇒ câu Q7.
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

- 2–9 người; bàn 9 ghế (§1). Bộ 52 lá xáo bằng RNG mật mã (`CLAUDE.md` quy tắc 15), mỗi người 3 lá. Lá rút thêm lấy tiếp từ đầu phần
  bộ bài còn lại, theo thứ tự chia.
- **Tiền sàn = mức bàn `b`**: client vẽ chồng chip `b` cho mỗi ghế được chia lúc `1500` (CCR:37-44, `getListPriceWithPrice(b)`).

### 4.2 Thứ hạng

- Ba Tây > 9 > 8 > … > 0 (0 là bù, thấp nhất). "3 lá là các quân J, Q, K" = **Ba Tây**: ba lá bất kỳ trong J/Q/K, chất nào cũng được —
  client đếm `N` 11–13 là tây (BCC:1083-1086), và "Ba Tây" là hạng cao nhất của ẢNH. "Thắng luôn" = không cần so điểm.

### 4.3 Người thắng, rút thêm

- Hạng cao nhất **một mình** ⇒ thắng.
- Nhiều ghế **cùng hạng cao nhất** (cùng điểm, hoặc cùng Ba Tây) ⇒ **vòng rút thêm**: mỗi ghế còn hoà rút một lá (thứ tự chia); so **riêng
  lá vừa rút** theo K=Q=J=10 < A < 2 < … < 9 (= `getScoreOfCard`); ai cao nhất một mình thắng; còn hoà thì thêm một vòng cho đúng những
  ghế đó [ĐỊNH NGHĨA: ẢNH chỉ nói "rút thêm 1 lá"; client nhận nhiều vòng — `acps` là mảng các vòng, mỗi vòng 5 s, BCC:796-806].
- Bộ bài không đủ cho mọi ghế còn hoà ở một vòng (9 người × 3 = 27 lá, còn ≥ 25 lá: cần chuỗi hoà rất dài) [ĐỊNH NGHĨA, Q4] ⇒ các ghế đó
  **chia đều** tiền sàn của những người thua; phần lẻ (đơn vị xu) về ghế còn hoà đứng đầu theo thứ tự chia — không đồng nào bốc hơi.

### 4.4 Tiền của ván

- Người thắng ăn tiền sàn của mọi người còn lại: mỗi người thua **−b**; người thắng **+(n − 1) × b − phế**.
- Phế: 200 phần vạn (2 %) của khoản người thắng thu, làm tròn xuống, như mọi game bài đời B [ĐỊNH NGHĨA, Q5].
- **Thưởng J♥Q♥K♥**: ghế được chia đúng ba lá 43, 47, 51 nhận **3 × b**, thắng hay thua ván ("nhận thưởng ngay"). Bộ này là duy nhất
  trong bộ bài ⇒ mỗi ván nhiều nhất một ghế. Ai trả: câu **Q1** — đề xuất **B2**: các ghế được chia còn lại cùng trả đúng 3 × b, chia đều
  theo số nguyên; phần lẻ mỗi ghế thêm 1 xu, lần lượt từ ghế ngay sau người nhận theo thứ tự chia. Thưởng không chịu phế.
- Lỗ nhiều nhất của một ghế (B2): tiền sàn + phần thưởng phải góp; hai người ⇒ **4 × b** ⇒ `HoldFor` = 4 × b mọi số người (§12).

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
  không gọi `flipAllCard`). ⇒ Server gửi số thật thì có trang cộng thêm 3 × b; gửi số trừ thưởng thì có trang thiếu 3 × b. Câu **Q2**.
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

- **Giữ theo ván**: lúc chia khung giữ `HoldFor(b, n)` mỗi ghế; quyết toán cả ván một giao dịch (`RoundEnd`: Σ ròng + phế = 0, không ghế
  nào âm quá phần giữ; `Collected` = tiền sàn người thua trả người thắng, không gồm thưởng). Ghế số dư dưới phần giữ không được chia (khung).
- Phần giữ theo Q1: **B2 ⇒ 4 × b** (hai người, người kia có J♥Q♥K♥: tiền sàn + cả 3 × b); B1 ⇒ 1 × b. `mM` của dòng `300` = phần giữ.
- Ghế được chia **không rời bàn giữa ván** (`MayLeave` = false): bấm thoát lúc đang chơi thì client tự hẹn rời cuối ván (HĐC §5.9 d).
- Sổ cái, tài khoản, kiểu tham chiếu: của bàn bài chung (V013) **nếu Q1 = B2**. Không bộ đối soát riêng: `CardTablesReconciliation` phủ mọi
  ván theo `game.card_game` — chứng minh bằng đột biến như Catte Q10.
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
- Thưởng J♥Q♥K♥ cộng hai lần hoặc thiếu (§8, Q2).
- Chip trên bàn chỉ vẽ được 8 mức (CCR:138-195: 100, 500, 1.000, 2.000, 5.000, 10.000, 20.000, 50.000); mức khác không có chip (Q3). Mức
  2.000 vẽ 100 + 500 + 500 (:150-154) — chỉ hình.
- Bộ đếm "không tương tác" tự rời bàn (`configCaoRua`, :161-171; `_soVanKhongThaoTac` 3 ván) là của client; server không gửi
  `configCaoRua` ⇒ client dùng mặc định.

## 15. Hitclub khác gì

- Bundle `bacay`: giống hệt Go88 trừ dòng `import` [ĐO: diff 10 tệp]. Phần chung lệch dòng như bảng viết tắt. Ảnh luật trùng từng byte.
- Ô sảnh: cả hai `capturedLobby` có `vgcg_15` `comingSoon`, ngoài mọi tab; Hitclub còn thiếu frame `37` (§1).
- Dây giống nhau ⇒ một hiện thực cho cả hai cổng; không công tắc cổng.

## 16. Việc phải làm

**Họ mới `CaoRua`** (một bản ⇒ mã ở tầng họ, `CLAUDE.md` §2; lý do chọn tên ở Q9). Migration SQL **V761** (dải làn V760–V769; Catte giữ
V760), EF **20261222110000**. PG test: container `game-catte-pg`, cổng 55502, `-m 2g`. Mỗi bước một commit (tiếng Anh). Thứ tự và khuôn
như Catte C0–C11.

| # | Bước | Verify | Đột biến |
|---|---|---|---|
| R0 | Hợp đồng này; dòng 604 ở `docs/cong/README.md` §5; dòng thuật ngữ cuối `docs/THUAT-NGU.md` (cùng commit mã đầu tiên) | `python -B tools/doc_refs.py` sạch | — |
| R1 | Luật thuần `backend/src/Games.CaoRua` + `tests/Games.CaoRua.Tests`: chấm điểm (công thức §3), hạng, rút thêm nhiều vòng, chia đều khi cạn bộ, thưởng J♥Q♥K♥ (Q1), phế, `MaximumLoss`; ghi ván (bộ bài, lá công khai) | bài kiểm từng luật §4; so bộ chấm với `getTotalScore` / `getScoreOfCard` trên cả 22.100 tay ba lá và 52 lá đơn; chạy ngẫu nhiên hàng vạn ván (Σ = 0, lỗ ≤ phần giữ, đúng một người thắng hoặc chia đều) | 10 tính là "tây" ⇒ đỏ; bù (0) cao nhất ⇒ đỏ; rút thêm cộng dồn lá các vòng ⇒ đỏ; phần lẻ của thưởng rơi mất 1 xu ⇒ đỏ; phần giữ 3 × b ⇒ `MaximumLossTests` đỏ |
| R2 | Khung dây `Platform.Protocol/CaoRua` (`CaoRuaWire`, `CaoRuaFrames`): `1503`, `1500` (có / không bài), `1504`, `1502`, `202` ba dạng | bài vàng từng khung; tên ô đúng từng ký tự (thuộc tính tường minh) | `acps[k][i].cs` thành mảng ⇒ đỏ; `acps` vắng khi không hoà ⇒ đỏ; dòng mình ở `202 re` thiếu `rr` ⇒ đỏ |
| R3 | Khối host `Platform.GameHost/Games/CaoRua`: `CaoRuaGame` (`ITableGame`, `ISteerableDeal`), `CaoRuaRound`, `CaoRuaClock`, `CaoRuaWords`, `CaoRuaFrameTypes`; `ReadyThenCountdown(1503, 7 s)`, `EveryStake`, bàn 9 ghế, 8 mức (Q3); `CaoRuaModule` trong `CardTableModules`; `new(15, 604)` trong `SimmsJsonTables` | bài vòng đời ván (như `MauBinhGameTests`): `1504` lá mới / lá cũ im lặng / mã lạ bị từ chối, kết sớm khi mọi ghế lật đủ, kết khi hết giờ, đồng hồ cũ không đổi gì, vào lại thấy đúng §9, mọi lệnh là bước hoặc lời từ chối | `1504` gửi lại lá cũ ⇒ bài "im lặng" đỏ; bỏ kết sớm ⇒ đỏ |
| R4 | Chốt lộ bài ở bàn thật (như `CatteTableRunTests`): mọi khung tới mỗi socket | đếm khung đã quét > 0 và có mặt một lá biết trước của chính ghế | ba đột biến §11 |
| R5 | Migration V761: `game.game_switch` (604, **đóng**) rồi `game.card_game` (604), khuôn V760; EF `20261222110000_CaoRuaTable` (+ `.Designer.cs`); sửa `GameSwitchTests` (`BaseStreamSwitches` +1 — 53 hoặc 54 tuỳ thứ tự gộp với Bát Môn), `LiveMigrationTests`; dòng `docs/README.md` §3 | test migration xanh; `doc_refs` thấy công tắc 604 có dòng | công tắc mở ⇒ `GameSwitchTests` đỏ |
| R6 | PG thật (host Hitclub): ván thường, ván hoà có rút thêm, ván J♥Q♥K♥ (lái bài) — quyết toán đúng §4.4 trên sổ; `CardTablesReconciliation` sạch | `COUNT` / tổng trên `ledger.*` khớp bảng tiền; bộ đối soát chạy trên ván 604 (đếm > 0) | lệch ròng 1 xu ⇒ khung `CheckEnd` từ chối; trả thừa 1 xu cho người thắng ⇒ đối soát đỏ |
| R7 | Bot: `CaoRuaBotGame` + `CaoRuaBotPlayer` (`See`) — sẵn sàng theo `204`, lật bài theo nhịp người (kéo từng lá hoặc lật tất cả, 3–10 s sau chia). Không não "Siêu cao thủ": ván không có quyết định nào (Q8). "Nhả" và ván thường đi qua lái chia: `ISteerableDeal.Strength` = kết cục thật của ghế (thắng trước, kể cả các vòng rút thêm; rồi hạng) | ván toàn bot ở bàn thật chạy hết, 0 lời từ chối, 0 nước máy; `Strength` cao nhất một mình đúng là người thắng trên hàng vạn bộ; `TopNotAmong` / `Biased` đưa người thắng đúng nơi | `Strength` bỏ vòng rút thêm ⇒ bài "người thắng một mình" đỏ |
| R8 | Admin: `CardReplays` (phát lại 604 theo luật Cào Rùa: chia, lật, rút thêm, quyết toán), `CardDealAdmin.NamedHands[604]` (`three_faces` = Ba Tây, `jqk_hearts`), tên bước ("Lật"), `CARD_GAMES[604] = 'Cào Rùa'` | `CardReplayCaoRuaTests`; trang "Game bài" lọc được 604 | phát lại sai luật ⇒ đỏ |
| R9 | Golden Composition ghi lại (commit riêng) | `*Composition*` của GameHost.Tests và Api.Tests xanh | — |
| R10 | e2e `genb-local` (gid 15, `e2e/genb-caorua-wire.mjs`, không trình duyệt): bàn 9 ghế qua `308` `Mu:9`, ba người thật (bot tắt như Catte (a)); `204` → `5` → `1503` → `698` → `1500`; một người kéo từng lá rồi "Lật tất cả" (người khác chỉ nhận lá mới), một người lật cả ba, một người không lật (ván kết khi hết giờ); một mã lạ bị từ chối, sổ không đổi; vào lại giữa pha lật (`202 re:true`, `cs` 3 lá, `rr` 3); một ván admin set `named:jqk_hearts` (thưởng trả đúng Q1); kiểm số dư và sổ, cả hai cổng | kịch bản PASS cả hai cổng, đối soát của worker sạch | `1504` mang cả tay ⇒ đỏ đúng bước |
| R11 | `docs/NHAT-KY.md`, báo lead: bảng commit, số bài, đột biến, golden, migration | — | — |

Chạy kiểm: build `dotnet build Platform.slnx --no-incremental -nodeReuse:false`, rồi `dotnet test --project tests/<P> --no-build --
--filter-class "*CaoRua*"` + Architecture + Composition + `*Reconcil*` + test migration.

Không đổi khung bàn chung, trừ khi Q1 chọn B1 (xem đó).

## 17. Câu hỏi cho lead

**Cần quyết trước khi viết mã:**

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | **Ai trả thưởng J♥Q♥K♥ (3 × b)?** ẢNH chỉ ghi "nhận thưởng ngay x3 mức cược". **B2**: các ghế được chia còn lại cùng trả đúng 3 × b (§4.4); phần giữ 4 × b; không đổi gì ở khung, sổ, đối soát. **B1**: nhà cái trả từ một tài khoản có tên — khớp Go88 thật (8 bàn hệ thống `mM` = `b`, tức người thua chỉ mất tiền sàn [ĐO HĐC §1]), phần giữ 1 × b; nhưng phải mở `RoundEnd` cho một chân nhà cái (hiện Σ ròng + phế = 0), sửa kho quyết toán bàn bài, bộ đối soát, có thể thêm kiểu tài khoản — đường tiền của bàn chung, mọi game bài chạy qua | **B2** |
| Q2 | **`mX`, `m` của `1502` cho người nhận thưởng?** Client tự cộng 3 × b khi đã vẽ hiệu ứng trước `1502` (§8). **W-a**: gửi số thật, và viết mục "Chờ gói" ở `VA-CLIENT.md` hai cổng: bỏ hai phép cộng BCC:781-790 (hiệu ứng "+b×3" giữ nguyên). Trước khi vá: trang đã vẽ hiệu ứng thấy dư 3 × b tới ván sau. **W-b**: không vá client; gửi số trừ thưởng nếu ghế đó đã công khai đủ ba lá trước khi kết ván (server biết qua `1504`), không thì số thật. Lệch còn lại: trang của chính người nhận bật "Tự động lật" thấy thiếu 3 × b tới ván sau. Bộ J♥Q♥K♥ ~1/22.100 tay | **W-a** |
| Q3 | **Mức cược?** 8 mức của bảng chip client (100 … 50.000; Go88 thật cũng đúng 8 mức này [ĐO HĐC §1]) hay 15 mức như Catte / Tiến Lên (mức ngoài 8 số không vẽ chip) | **8 mức** |
| Q7 | **Ô sảnh `vgcg_15`**: `comingSoon` và ngoài mọi tab ở cả hai cổng ⇒ mở công tắc 604 vẫn không ai vào được từ sảnh. (a) Thêm vào danh sách "ô sửa có chủ đích" của sảnh (`comingSoon` false + một tab; Hitclub thiếu ảnh `37`) — việc của sảnh chung, ai làm? (b) Để nguyên tới khi chủ muốn mở | hỏi lead |

**Xác nhận đề xuất** (làm theo nếu lead không nói khác):

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q4 | Rút thêm: mỗi vòng so riêng lá vừa rút, hoà thì thêm vòng; cạn bộ thì chia đều, phần lẻ về ghế đứng đầu theo thứ tự chia (§4.3) | như §4.3 |
| Q5 | Phế 2 % tiền sàn người thắng thu; thưởng không chịu phế | như mọi game bài |
| Q6 | Thời gian: đếm ngược 7 s; pha lật 15 s; kết sớm 1 s sau khi mọi ghế lật đủ; pha kết quả 6,5 + 5N s (§13) | như §13 |
| Q8 | Bot không có não "Siêu cao thủ" (ván không có quyết định), chỉ có nhịp sẵn sàng / lật; nhả và ván thường qua lái chia (`Strength` = kết cục thật). Không dòng `card_bot_settings` (như Catte (a)) | như đề xuất |
| Q9 | Tên họ **`CaoRua`** (không `BaCay`): §2 cho dùng tên riêng của game; tên người chơi thấy là "Cào Rùa" (PIJR:73, BCC:1291-1293, ô sảnh "Cao Rua", `configCaoRua`, `ChipCaoRua`, `ParticleCaoRua`). "Ba Cây" là tên chung của cả một nhóm game ba lá, trong đó có bản cầm cái của hệ cũ (36 lá, 10 là cao nhất, chương) — đặt `BaCay` dễ hiểu nhầm là bản đó. Tên trên dây giữ nguyên của client (`BACAY`, `bacay`, `BaCayScene`) | `CaoRua` |
| Q10 | Danh sách `EveryStake`, chỉ bàn 9 ghế; `307` không `b`/`Mu` theo mặc định của khung | như §1 |
| Q11 | `1504`: chỉ lá mới, gửi cả bàn; không mã mới thì im lặng; mã lạ thì từ chối. Không gửi thêm `1504` sau `202` vào lại (cần mở `ViewOf`) | như §7, §9 |
| Q12 | `202` pha kết quả: `gS` 5 + `fi` (`acps` rỗng), như Mậu Binh | như §9 |
