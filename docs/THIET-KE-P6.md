# Thiết kế P6 — Khung bàn bài và game #2: Tiến Lên Miền Nam (gid 1)

Ngày: 2026-10-10 · Trạng thái: **ĐÃ DUYỆT (chủ dự án 2026-10-10) · ĐÃ TRIỂN KHAI — Tiến Lên LIVE; khung bàn bài là nền cho các game sau (hồ sơ lịch sử; wire spec: `docs/HOP-DONG-TIEN-LEN.md`)** (bản v2, đã sửa theo phản biện độc lập
`critique-P6.md`, 18 phát hiện, và quyết định của lead). **Ba mối nối của khung đã ĐÓNG BĂNG ngày 2026-10-10** (P6.0c, lead
duyệt; `main` = `f67d15f`): bản này đã được sửa **tại chỗ** cho khớp với ba tệp đó, với hợp đồng dây (P6.0b) và với các
phán quyết của lead trên chín chỗ thiết kế lệch mã — từng chỗ đổi gì và vì sao: `docs/HOP-DONG-TIEN-LEN.md` phụ lục A.
**Chín phép thử client đã chạy ngày 2026-10-10** (P6.0a; `docs/soat/p6/phep-thu-client.md` — client thật với server giả, hai
bộ mã): kết quả, số đo và phán quyết của lead trên mười tám câu C1–C18 của báo cáo đó đã được đưa vào bản này **tại chỗ**. Ba
kết quả khác điều bản này từng mong đợi — nút BẮT ĐẦU của chủ bàn cũ (C1/C2), lý do của luật "gửi `[4]` một lần" (C13),
`reason 3` chỉ bị hoãn chứ không bị huỷ (C16) — đều đã sửa. **Chủ dự án đã chốt tiền chặt ngày 2026-10-10** (câu 1, dưới).
**Lõi khung (P6.4a) đã viết, đã gộp và đã qua vòng soát thứ nhất** (`docs/soat/p6/rf1-money.md`, `rf1-core.md`): bản này đã
được sửa **tại chỗ** theo lô sửa của vòng đó và theo **sửa đổi 2 của ba mối nối** (2026-10-10, lead quyết — tám điểm, liệt kê
ở §5.1), theo **tiền chặt như đã viết trong luật thuần** (`main` = `24f07b3`, vòng soát `docs/soat/p6/rc1-chop.md`), và theo
phép thử client thứ mười một (S11 — cú BẮT ĐẦU bị từ chối).

**Chủ dự án trả lời mười câu (2026-10-10):**
- **Câu 1 — tiền chặt: ĐÃ CHỐT ngày 2026-10-10 — "chặt nào tính chặt đó".** Nguyên văn: *"game tiến lên miền nam nên đổi
  lại phương án A: Chặt nào tính chặt đó (tính bước tuần tự), để giải quyết được các vấn đề khác."* Mỗi cú chặt là một hoá
  đơn riêng — người bị chặt nợ người chặt giá của thứ bị chặt —, không khoản nào bị xoá hay hoàn về sau, và tất cả được trả
  trong chính giao dịch quyết toán cuối ván (luật đầy đủ ở §5.6; bản trinh sát `docs/soat/p6/tien-chat.md` §4.1). Chủ dự án
  chỉ trả lời luật của **chuỗi chặt**; **bảng giá** và **"không phế trên tiền chặt"** là mặc định của lead, đã báo, chủ dự
  án chưa phản đối (§12). Hình dạng trên dây đã đóng từ P6.0b và không đổi (`251.fP.mX`, `252.*.mX` — §5.14); mức giữ
  100 × mức cược không đổi (đã **chứng minh** cùng tiền chặt — §5.6). Ở các mối nối, tiền chặt kéo theo đúng một điểm:
  kết ván phải **nói gốc tính phế** của nó (`RoundEnd.Collected`, `SettleRequest.Collected` — điểm 8 của sửa đổi 2, §5.1),
  vì số ròng của các ghế không còn nói được điều đó.
- **Câu 2 — người rớt mạng giữa ván: A.** Máy đánh hộ theo cách đơn giản (bỏ lượt; đi đầu thì đánh lá nhỏ nhất), ghi rõ
  cái giá trong trang trợ giúp.
- **Câu 3 — máy chủ sự cố giữa ván: A.** Huỷ ván, hoàn đủ tiền đang giữ; cùng nguyên tắc cho ván vượt trần 10 phút lúc
  nâng cấp.
- **Câu 4–10: nhận cả gói đề xuất** (14 mặc định luật; thiếu tiền thì rời bàn sau màn kết quả; bộ năm con số ngồi im;
  sửa câu chữ "Báo quây", bỏ lời hứa thưởng; mở cả 15 mức cược; chấp nhận chuyển xu bằng cách cố ý thua trong giai đoạn
  xu ảo và ghi đủ dữ liệu; trang trợ giúp do agent soạn, chủ dự án duyệt chữ).

Chưa dòng mã nào theo bản này phục vụ người chơi thật (chưa có kho, chưa có cổng). Đã xong và đã gộp: P6.1 (luật thuần),
**P6.1b** (tiền chặt trong luật thuần), **P6.0b** (hợp đồng dây, kiểu khung, khung vàng), **P6.0c** (ba mối nối, ghim bằng
test kiến trúc; sửa đổi 2 ngày 2026-10-10), **P6.0a** (chín phép thử client — phép thứ mười, S6, hỏi Caddy và là của lead,
trên staging — cùng phép thứ mười một, S11, thêm sau vòng soát lõi khung) và **P6.4a** (lõi khung: actor bàn, đồng hồ, lời
kể, vòng đời ván — chơi bằng game đồ chơi trên kho giả và socket giả) — §9.

Các tệp được dẫn bằng tên trần trong bản này — `critique-P6.md` (bản phản biện), `thay-doi-sau-phan-bien.md` (từng phát
hiện được nhận / nhận khác / bác), `cau-hoi-chu-du-an.md` (mười câu), `recon-tlmn-client.md` và `recon-tlmn-sources.md`
(hai bản trinh sát) — nằm ở `docs/soat/p6/`.

Người lập và người sửa chỉ ĐỌC (không build, không chạy test, không SSH, không chạm `.env`). Mọi con số "ước" là số học trên
giấy, ghi rõ cách tính; chỗ nào cần đo thì có tên bước đo. Từng phát hiện được nhận / nhận khác / bác ở
`thay-doi-sau-phan-bien.md`.

**Nguồn và ký hiệu:**
- **[TS §x]** — bản trinh sát client TLMN ngày 2026-10-09 (`recon-tlmn-client.md`, client `9d4f89c7`), kèm `tệp:dòng` của client
  mà bản đó dẫn. **[TS-N §x]** — bản trinh sát nguồn kế thừa (`recon-tlmn-sources.md`).
- **[TỰ ĐỌC]** — người lập bản nháp đã tự mở đúng dòng đó. **[KIỂM v2]** — người sửa bản v2 tự mở dòng đó ngày 2026-10-10 khi
  kiểm lời phản biện (client ở `C:\SourceCode\Client`; server đọc ở `main` = `340156d`, và các tệp của cổng được mở lại ở
  `1809d1c` sau khi `main` tiến lên giữa chừng — §2.3; các tệp khác được dẫn không đổi giữa hai commit đó).
- **[AGENT]** — lượt đọc chỉ-đọc hệ cũ `C:\Server\CardGame` (ba lượt), dẫn dòng; người lập đã mở lại một mẫu (liệt kê ở §3).
- **[SUY LUẬN]** — suy từ mã, chưa thấy chạy. **(Sn)**, **(Sn-x)** — hành vi client **đã thấy chạy** ở phép thử Sn (ca x) của
  bước P6.0a ngày 2026-10-10: client thật, server giả, hai bộ mã; chi tiết, số đo và đối chứng ở
  `docs/soat/p6/phep-thu-client.md`. Mọi con số của các phép thử là **sàn** (trình duyệt và server cùng máy, chỉ Chromium).
  **[PHÉP THỬ S6]** — nhãn phép thử duy nhất còn lại: hành vi của Caddy, lead thử trên staging; chưa phải sự thật.
- **[CHƯA BIẾT]** — không xác định được từ mã client; kèm cách chốt.

**Viết tắt client** (gốc `Client/assets/`): TLFS `tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts` ·
TVC / TLV / TIV / CTP / JTP `base-tableview/_restored_scripts/r000/{TableViewController,TableListView,TableItemView,CreateTablePopup,JoinTablePopup}.ts` ·
GPM `lobby/_restored_scripts/r000/GamePlayManager.ts` · GNH / GNRH `lobby/_restored_scripts/r003/GameNetwork{,Reconnect}Handler.ts` ·
LVC / BECL `lobby/_restored_scripts/r002/{LobbyViewController,BEConfigLoaderView}.ts` · BFS / NV / TFS
`base/_restored_scripts/r001/{BaseFullScreenGameView,NotiView,TransitionFadeScreen}.ts` · BM / GI / DEF
`base/_restored_scripts/r000/{BundleManager,GameInfo,Define}.ts` · BBG `poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts`
(lớp `BaseBettingGame`) · BGPV / GBPV / COP / CUCP / CUIP `base-card-game/_restored_scripts/r000/…` · DLC / MBC
`base/_restored_scripts/r003/{DemLa,MauBinh}_CardLib.ts` · IMG `base-tableview/data/sprites/luatchoi/lc_tlmn.png` (bảng luật).

**Viết tắt hệ cũ** (gốc `C:\Server\CardGame\src\CardGame.Server\`, CHỈ ĐỌC): Hub `Simms\SimmsHub.cs` · TL `Simms\SimmsTienLenTable.cs` ·
STb `Simms\SimmsTable.cs` · GT `Table\GameTable.cs` · Tick `Table\TableTicker.cs` · SC `SoCai\SoCaiVan.cs` · CV `SoCai\ChotVan.cs` ·
DCK `Wallet\DonChipKet.cs` · BC `Simms\SimmsBaCayTable.cs`.

Bản hợp đồng dây đầy đủ là `docs/HOP-DONG-TIEN-LEN.md` (P6.0b, viết từ §5.14 theo mục lục §5.15, mở lại từng dòng client
được dẫn). Chỗ nào hợp đồng và bản này nói khác nhau về một khung trên dây thì hợp đồng thắng.

---

## 0. Tóm tắt

P5 đưa game đầu tiên (Tài Xỉu) lên production: một ván chung cho mọi người, trạng thái ván nằm ở DB, một người lái, nhiều người
kể. P6 là hình dạng ngược lại: **hàng nghìn bàn nhỏ**, mỗi bàn 2–4 người, mỗi ghế 13 lá úp, vài giây một nước đi. P6 phải chứng
minh hai điều (KE-HOACH §6): có một **khung bàn bài** mà game sau lắp vào không chạm sổ cái / định danh / cổng; và game đầu của
khung — Tiến Lên Miền Nam — đi hết đường tiền với client thật, không bao giờ để lộ lá úp.

Sáu quyết định kiến trúc (lý do ở §4 và §5):

1. **Ván đang chơi sống trong bộ nhớ của MỘT host; tiền và "ai ngồi đâu" sống ở DB.**
   - Nước đi không chạm DB: xét luật, đổi trạng thái và phát khung trong một lượt của actor bàn.
   - DB giữ: tiền giữ lúc chia (một giao dịch sổ cái), dòng ván "đang chơi", sổ ghế, và — lúc kết ván — biên bản cả ván trong
     chính giao dịch quyết toán.
   - Host chết giữa ván ⇒ ván bị **huỷ, hoàn đủ tiền giữ, đúng một lần** (quy tắc 18), và người chơi phải **đọc được** chuyện gì
     đã xảy ra (§5.8, §5.16; cả chuỗi đã thấy chạy ở S7). Phương án "chơi tiếp sau khi nối lại" có giá của nó (§4.3) — câu 3 của chủ dự án.
2. **Mỗi bàn là một actor; mọi đồng hồ là thông điệp; một bàn không bao giờ kết thúc vì đầu vào của người chơi.**
   - Một vòng đọc cho mỗi bàn, hai làn thư: làn nội bộ (đồng hồ, mất socket, nghỉ dần, dừng) không bao giờ dùng chung chỗ có trần
     với khung của người chơi.
   - Lệnh của người chơi được xét bằng hàm **toàn phần**: thân khung sai là một lời từ chối; một ngoại lệ trong lúc xử lệnh của
     một ghế là thất bại của **lệnh đó**, ván chơi tiếp. §5.2 liệt kê đủ sáu thứ kết thúc một ván mà không có kết quả, và ai gây
     ra được từng thứ.
   - Actor **chờ sổ cái ngay trong lượt** ở đúng hai chỗ: giữ tiền lúc chia và quyết toán lúc kết. Ngoài hai chỗ đó một ván đang
     chơi không chờ DB vì bất cứ việc gì (sổ ghế có giao thức ghi riêng, §5.8).
3. **Tiền giữ nằm ở `player_table_stack` của chính người chơi** (loại tài khoản 3, đã có từ P1) — mô hình **giữ-theo-ván**.
   - Chia bài = MỘT giao dịch: ví chính → ví bàn, 100 × mức cược cho mỗi ghế được chia; ghế có ví bàn khác 0 không được vào ván.
   - Kết ván = MỘT giao dịch: ví bàn trả về, người thua trả người thắng, phế về `house_rake` — cùng lúc dòng ván sang `settled`.
   - Ván không quyết toán được **và** không huỷ được thì vào trạng thái **cách ly** tường minh: không đóng băng ghế khác, không
     chặn cửa của cả host.
4. **Lá úp được bảo vệ bằng kiểu dữ liệu tới tận chặng cuối.**
   - Game chỉ nói được bằng ba loại lời: `Public`, `Private` (một khung của ghế — `SeatFrame` — tự mang số ghế của nó),
     `AllExcept(seat)`. Khung mang bài trên tay chỉ dựng được từ `RoundView` — góc nhìn của MỘT ghế.
   - Mỗi lần gắn socket–ghế có một hàng khung riêng, chết cùng lần gắn; trước khi một khung riêng rời socket, vòng VIỆC so người
     đang đăng nhập trên socket với người nhận của khung.
   - Hai bộ soi: soi trên dây theo hình dạng khung, và **bất-can-thiệp** — hoán vị những lá ghế X không bao giờ được thấy, khung
     tới X phải giống từng byte (V1).
5. **Bàn gắn với host bằng chính cơ chế đổi máy chủ có sẵn của client** (`servers[]` + `sid`, GPM:94-136 [TỰ ĐỌC]).
   - Mỗi màu `gamehost` là một "máy chủ bàn" có số (`sid` 1 = xanh dương, 2 = lục) và đường `/ws/cardgame-s<sid>` riêng.
   - Triển khai: bàn MỚI mở ở màu mới; màu cũ **nghỉ dần** — ván dở chơi hết (trần 10 phút) rồi mới nhận `SIGTERM`.
   - Vận hành được thiết kế, không giả định: công tắc "không chia ván mới" theo game (`game.game_switch` — MỘT cơ chế cho mọi
     game, dùng chung với game #1), năm lệnh `tables-*` của người vận hành, bước chờ của triển khai nối lại được từ trạng thái
     trong DB (§4.4, §5.16).
6. **Vòng đời bàn nằm trọn trong khung; game chỉ cắm luật** qua hai interface đã đóng băng ở P6.0c (§5.1).
   - Khung lo: ghế, chủ bàn, sẵn sàng, bắt đầu, giữ tiền, đồng hồ, nối lại, rời bàn, quyết toán, đối soát, sảnh, định tuyến.
   - Game (TLMN) cắm: chia bài, lệnh riêng (`253`/`254`), ánh xạ sự kiện luật → khung (`250`/`251`/`252`), ảnh chụp riêng, hoá đơn.

**Chủ dự án đã chốt ngày 2026-10-09 — không mở lại** (NHAT-KY:337-345 [KIỂM v2]): luật "đếm lá" theo bảng luật của client; phế
2% phần người thắng nhận; rời bàn / rớt mạng giữa ván thì giữ ghế, máy đánh hộ tới hết ván, từ chối lệnh rời; muốn ngồi phải đủ
tiền cho ván xấu nhất, giữ lúc chia, quyết toán một lần; biểu tượng game chưa phục vụ vẫn hiện. Theo đề xuất của agent chính và
đã ghi: đồng hồ lượt 20 s, ăn trắng theo ảnh luật, bàn 2 và 4 ghế (bàn 4 chơi được từ 2 người), không bot tới P7, "Báo quây" chỉ
ghi nhận, chat có giới hạn, ẩn danh hình thức, một bàn mỗi tài khoản, đôi thông bằng hạng theo luật chuẩn.

**Hai điều nhật ký ngày 2026-10-09 không chốt:**
- *"Chặt tính cuối ván"* có trong nhật ký (NHAT-KY:343), nhưng bản luật gộp ở P6.1 **không chuyển đồng nào cho một cú
  chặt**, và bảng luật của client im lặng về tiền chặt. ⇒ đó là câu 1; **chủ dự án đã chốt ngày 2026-10-10: "chặt nào
  tính chặt đó"** (§5.6), và **luật thuần đã mang nó** (P6.1b, `main` = `24f07b3`): ván nhớ từng cú chặt
  (`RoundState.Chops`, `RoundOutcome.Chops`, `MoveResult.Chop`), quyết toán trả **kết quả theo từng ghế** (`SeatSettlement`:
  nợ gì, nhận gì, phế, số ròng) với mười hai lý do, và mức giữ 100 × mức cược đã được chứng minh lại cùng tiền chặt. P6.5a
  không còn chờ gì ở luật.
- *"Không mời chơi, chưa có bàn mật khẩu / vào bàn theo số, cả 15 ô đều hiện"* không có trong nhật ký. Hai điều đầu là phạm vi kỹ
  thuật của bản đầu (lead quyết, báo chủ dự án — §12); điều thứ ba là câu 8.

**Mười câu hỏi chủ dự án đều đã có trả lời** (đầu bản này; `cau-hoi-chu-du-an.md` mở đầu bằng khối "Trả lời"; tóm ở §12).
Đi cùng câu 1 có **hai mặc định của lead mà chủ dự án chưa phản đối** — bảng giá chặt, và "không phế trên tiền chặt"
(§5.6, §12): chủ dự án còn đổi được, và đổi ở một chỗ.

Hai điều phải nói thẳng:
- **Tiêu chí "game #2 lắp vào mà KHÔNG chạm sổ cái / định danh / cổng" chỉ kiểm được cho game, không cho khung** (§11.1). Khung
  PHẢI sửa cổng (trước P6.3a loại khung 3/4/5 bị bỏ qua — `SocketSession.cs:342-344` [KIỂM v2]; P6.3a đã thêm mã, chưa host nào đăng ký) và thêm dữ liệu tham chiếu vào sổ cái.
- **"Game sau chỉ việc viết luật?"** — gần đúng với **Sâm** (luật và khung riêng của nó). **Phỏm, Mậu Binh** dùng lại trọn đường
  tiền giữ-theo-ván, nhưng khung phải thêm cách bắt đầu ván của họ game đó. **Không đúng** với Liêng, Poker, Xì Tố: bàn mua chip
  vào cần một mô hình tiền thứ hai — một bản thiết kế và một vòng soát đường tiền nữa. Blackjack nằm ngoài (nhà cái là một bên).
  Bảng ở §5.1.

---

## 1. Phạm vi

**Trong P6:**
- Hợp đồng dây TLMN (`docs/HOP-DONG-TIEN-LEN.md`) và khung vàng ở cả hai bộ mã cho mọi khung của §5.14.
- Khung bàn bài: cổng nhận loại khung 3 / 4 / 5 và định tuyến theo phòng; sổ ghế và giao thức ghi của nó; ghép bàn; actor bàn;
  đồng hồ; giữ tiền / quyết toán / huỷ-hoàn / cách ly; nối lại; rời bàn; chính sách vắng mặt; chat trong bàn; ghi nhận "Báo
  quây"; lệnh sảnh `300` / `313` / `308` / `307` / `303`; `lr` trong `cmd 100`; thông báo cho người chơi sau sự cố.
- Lược đồ `game.card_*` và dữ liệu tham chiếu của sổ cái (§5.5).
- Máy chủ bàn theo màu: `servers[]` trong `get-bid`, đường Caddy theo `sid`, nhịp tim và rào theo lần khởi động, nghỉ dần khi
  triển khai, khôi phục khi khởi động, quét ở `worker`.
- Vận hành: công tắc "không chia ván mới" theo game (`game.game_switch`, dùng chung với game #1 — P6 chỉ **đọc** nó), các lệnh
  `worker tables-*`, kịch bản triển khai nối lại được (§4.4, §5.16).
- TLMN lắp vào khung bằng luật thuần đã có (`Games.TienLen`, P6.1 — đã gộp vào `main`).
- **Tiền chặt** theo luật chủ dự án chốt ngày 2026-10-10 — "chặt nào tính chặt đó" (§5.6): luật thuần mang danh sách các cú
  chặt (**đã làm** — P6.1b, `main` = `24f07b3`), `251.fP.mX` ở khung của cú chặt, một số ròng cho mỗi ghế ở quyết toán — và
  gốc tính phế đi cùng quyết toán (sửa đổi 2 của mối nối, điểm 8).
- Đối soát, số đo, bộ sinh tải biết chơi bài, e2e client thật, diễn tập sự cố có đo thời gian, soát đối kháng nhiều vòng.

**Ngoài P6:**
- Bot và bộ sinh nước đi (P7). Bàn trong lab cần hai người thật. Máy đánh hộ ghế vắng ở P6 là nước đơn giản nhất (§5.10, câu 2).
- Bàn mật khẩu, vào bàn theo số, mời chơi (`304`/`305`) — lead quyết chưa làm ở bản đầu (§12).
- Mô hình tiền **mua chip vào bàn** (Liêng, Poker, Xì Tố) và game có nhà cái (Blackjack): §5.1 chỉ nói chúng cần gì.
- Thưởng "Báo quây". Lọc từ chat, trang quản trị xem ván (P8).
- Trang luật `gameRulesUrl + "1"` (nội dung do chủ dự án duyệt — câu 10).
- Dọn dữ liệu cũ của `game.card_*` (P7).
- **Bảng xếp hạng của bàn bài.** Khi có: dấu tài khoản thử (`identity.player.is_test_account`, V011) hôm nay xét "đã từng
  cược chưa" **chỉ** qua `game.round_player` (Tài Xỉu) — lúc đó cả phép chặn của dấu (không đánh dấu một tài khoản đã chơi
  thật) lẫn phép loại tài khoản thử khỏi bảng xếp hạng đều phải học thêm các ván của bàn bài (`game.card_round_seat`).

---

## 2. Sự thật nền

### 2.1 Client — những điều định hình thiết kế

| # | Sự thật | Bằng chứng |
|---|---|---|
| F1 | TLMN đi trên socket game bài, zone `"Simms"`. Lệnh sảnh: `[6,"Simms","channelPlugin",{cmd}]`. Vào / rời phòng: loại khung 3 / 4. Lệnh trong bàn: `[5,"Simms",rid,{cmd}]` — **không mang gid**. Server gửi `[5,{cmd,…}]` | [TS §1.1, §3.2] GPM:94-102, 221-227, 329-360 |
| F2 | Client định tuyến khung `5` theo **cảnh đang mở**: sảnh → LVC, danh sách bàn → TVC, bàn → TLFS. Cùng một `cmd` rơi vào ba handler khác nhau | [TS §3.3] GPM:720-731 |
| F3 | Lệnh riêng của TLMN chỉ có năm: S→C `250` chia, `251` đánh / bỏ lượt, `252` kết ván; C→S `253 {cs}`, `254`. Còn lại là bộ lệnh bàn dùng chung `202 / 200 / 203 / 5 / 102 / 106 / 1 / 7 / 100 / 310 / 303` | [TS §1.2] DEF:1284-1290; TLFS:557-612, 650-803 [TỰ ĐỌC] |
| F4 | Client **không tính đồng nào**: mọi số tiền đọc từ server (`mX`, `sm`, `m`). Không có ô phế, không có cờ "thối" | [TS §10.2] |
| F5 | Mã lá `code = (hạng−1)·4 + chất`, A = hạng 1; ♠ 0 ♣ 1 ♦ 2 ♥ 3. Trùng `Games.TienLen.Card` | [TS §1.4] MBC:46-52; `Card.cs` [TỰ ĐỌC] |
| F6 | **Lá úp không bao giờ lên dây.** Tay đối thủ là một **con số** (13 lúc chia; `rmC` lúc nối lại). Khung mang lá: `250.cs` (của tôi), `202.ps[tôi].cs` (nối lại), `251.fP.dCs`, `252.fP.dCs` và `202.ldc` (đã đánh, công khai), `252.*.cs` (hết ván). Không có `−1` ở đâu | [TS §8] TLFS:702-709, 774-775, 1209-1225 |
| F7 | **Không có khung "vòng mới".** Client tự xoá bàn khi `số lần bỏ lượt ≥ số đối thủ còn bài`; bộ đếm không đặt lại khi có người đánh | [TS §5.6] TLFS:1013-1038 [TỰ ĐỌC] |
| F8 | **Nối lại là đường đồng bộ duy nhất, và dùng liên tục.** Quay lại tab lúc đang chơi ⇒ client tự đóng socket và nối lại. Sau **mỗi** `[1,true]` bàn bị xoá trắng (`initUI`), client chờ `cmd 100` có `lr` để gửi JoinRoom, rồi chờ `202` có `re:1` | [TS §6] TLFS:491-510, 520-534, 590-609 [TỰ ĐỌC]; GPM:559-562 |
| F9 | `cmd 100` tới **bất cứ lúc nào** khi đang ở bàn: có `lr` ⇒ `JoinRoom(lr.rid, lr.sid, lr.pwd)`; có `lg` ⇒ như vậy; **không có cả hai ⇒ client bỏ bàn về danh sách bàn**. Không có điều kiện trạng thái nào | TLFS:590-609 [TỰ ĐỌC] |
| F10 | Quay lại tab lúc đang **chờ** ⇒ client tự gửi LeaveRoom | [TS §6.1] TLFS:520-521 [TỰ ĐỌC] |
| F11 | `250` tới khi client còn tưởng đang chơi ⇒ client tự nối lại. Client chỉ về "chờ" sau `tfeg` ms kể từ `252` (ăn trắng: hoạt ảnh chia + `tfeg` + 2 s) | [TS §5.4, §12 B1] TLFS:739, 993-1003 [TỰ ĐỌC] |
| F12 | `250.cs` phải đúng **13** mã (lượt đầu khởi động khi lá thứ 13 bay xong); `tP` là object; `lpi` là mảng. Client hiện bài theo **thứ tự mảng**, không tự xếp | [TS §5.4] TLFS:1196-1207 |
| F13 | Người tham gia ván = `isHost \|\| isReady` của **chính ghế mình**. Biểu tượng sẵn sàng của mình chỉ bật khi nhận lại `[5,{cmd:5,uid:<mình>}]`. Không có ⇒ client ở `WAITING` suốt ván, và `252` làm nó chia bài lần hai | [TS §5.3, §5.7, B3] TLFS:1184, 1226-1228, 786-789 |
| F14 | Cờ sẵn sàng **không đọc từ `202.ps[].r`**; nút BẮT ĐẦU của chủ bàn chỉ được xét khi nhận `cmd 5` của người khác, khi `203` gọi tên mình, khi có ghế bị gỡ. **Mỗi `203` ẩn nút SẴN SÀNG của mọi người không phải chủ bàn.** `203` gọi tên người khác và `202` **không bao giờ tắt** nút BẮT ĐẦU: một chủ bàn cũ còn ngồi vẫn thấy BẮT ĐẦU, đè lên SẴN SÀNG, cho tới một `200 t=2` bất kỳ, một `[1,true]` hoặc một lần chia (S1-f; vá client 6.4). **Không khung nào tắt được biểu tượng sẵn sàng của MỘT ghế**: nó chỉ tắt ở `202` (xoá hết), ở `203` (của chủ bàn mới), ở lần chia, hoặc khi ghế trống. Hệ cũ đã dính đúng thế khoá chết này | [TS §5.3, B23] TLFS:614-633, 1460-1477, 1488-1495 [TỰ ĐỌC]; hệ cũ TL:226-244 [TỰ ĐỌC]; S1 |
| F15 | `202` đặt thẳng trạng thái: `gS` 3 hoặc 4 ⇒ `VIEWING`, khác ⇒ `WAITING`; xoá danh sách người và mọi biểu tượng sẵn sàng; gọi `prepareNewGame()` (hiện nút SẴN SÀNG, hoặc tự gửi `cmd 5` nếu bật "Tự Động Sẵn Sàng"); `VIEWING` kèm `re:1` ⇒ dựng lại ván (`reconnectLastGame`) | TLFS:658-714, 1470-1477 [TỰ ĐỌC] |
| F16 | `252` có hai hình: có `fP` = kết ván thường (`fP` là nước cuối VÀ dòng kết quả đầu tiên); **không `fP` = ăn trắng** — client tự chạy hoạt ảnh chia rồi mới hiện kết quả. Client đang `WAITING` mà nhận `252` thường ⇒ đi nhánh ăn trắng (chia lại) | TLFS:771-789 [TỰ ĐỌC]; [TS §5.7] |
| F17 | Thanh đồng hồ lượt là hằng **20 s** trong mã, không lấy từ khung nào; hết giờ client **không tự làm gì**. Bảng luật ghi 30 s | [TS §7] TLFS:1256, 1266; IMG |
| F18 | Nút ĐÁNH BÀI không so hạng của **lá đơn** ⇒ client thật gửi được nước sai luật; một nước đúng luật (đôi thông bằng hạng) client không gửi được. Server xét mọi nước, từ chối bằng `[5,{cmd:1,mgs}]` | [TS §9.5 D1–D2]; máy đối chiếu P6.1 (lớp X1, X2) |
| F19 | LeaveRoom trả lời `[4, ok, _, _, reason, msg]`: `ok=false` + đúng câu **"Bạn không thể rời phòng khi đang chơi"** ⇒ client nối lại và vào lại ván; `ok=false` + câu khác ⇒ client **vẫn rời**, và câu đó **không bao giờ được hiện**; `ok=true` + `reason 3` ⇒ chỉ đặt cờ rời-sau-ván (F38); `ok=true` + reason khác ⇒ **rời ngay ở mọi trạng thái**, `msg ≠ ""` hiện thành toast ở danh sách bàn (F33). Thiếu chỉ số 5 ⇒ đẩy `undefined` | TLFS:536-544 [TỰ ĐỌC, KIỂM v2]; BFS:162-164 |
| F20 | Gỡ một ghế đang có bài giữa ván ở bàn 4 (`200 t=2`) hạ ngay ngưỡng đếm bỏ lượt; ở bàn 2 thì client hoãn tới hết pha kết quả | [TS §5.2, B6] TLFS:1449-1457 [TỰ ĐỌC] |
| F21 | Vừa vào bàn xong client còn ở cảnh danh sách bàn: TVC chỉ xếp hàng `202 / 200 / 5 / 203` rồi mới đổi cảnh; **`250 / 251 / 252 / 102` tới trong khe đó bị bỏ**. Khe là một lần mờ 0,25 s trên cảnh **đã nạp sẵn**, không phải một lần nạp cảnh — S2: khung gửi trong **0,27–0,31 s** đầu sau `202` bị bỏ (0,37–0,39 s khi trang chỉ còn 16 khung hình/giây); nối lại tại chỗ thì không có khe. Mỗi `202` ở cảnh này khởi động một lần đổi cảnh | [TS §3.3, B13, B28] TVC:375-383, 386-399 [KIỂM v2]; S2 |
| F22 | Danh sách bàn TLMN là **ô theo mức cược**, không có dòng từng bàn: client tự vẽ đủ 15 ô `100 … 10M`, cộng `uC` theo `b` của các dòng có `Mu` đang chọn (mặc định "solo" = 2). Bấm ô ⇒ `313 {gid,aid,b,Mu}` sau khi dựng màn che **không hạn chờ**. Dòng thứ 16 cho một `Mu` ⇒ TypeError | [TS §4.1–4.2] TLV:285-292, 410-453; TIV:148-156 |
| F23 | Trả lời `313`/`308`/`307`: có `ri{rid,sid,gid,…}` ⇒ client gửi `JoinRoom(ri.rid, ri.sid, ri.pwd ?? "")`; không `ri` ⇒ gỡ màn che, hiện `mgs` | TVC:418-443 [TỰ ĐỌC] |
| F24 | `joinRoom(rid, sid, pwd)`: `sid` bằng `serverId` hiện tại (so `==`) ⇒ gửi `[3,"Simms",rid,pwd]`; khác ⇒ tra `servers[]` (từ `get-bid`), **đóng socket, mở endpoint của máy chủ đó cùng token, đăng nhập, rồi vào phòng**; không tìm thấy ⇒ chỉ ghi console. Từ đó mọi lần nối lại dùng đúng URL đó (`MainWSURL`; nối lại: GPM:315-327). Rời bàn ⇒ đóng socket, mở lại endpoint sảnh (`serverId = 0`; GPM:138-152) | GPM:94-136 [TỰ ĐỌC, KIỂM v2]; BECL:327-339 [TỰ ĐỌC] |
| F25 | Trả lời JoinRoom ở cảnh danh sách bàn: `[3,true,_,<rid>]` ⇒ `state.roomId = khung[3]`; `[3,false,_,_,msg]` ⇒ toast `msg` + nối lại sảnh. **Trong bàn, câu trả lời JoinRoom bị bỏ qua** ⇒ từ chối lúc nối lại là bàn trắng mãi | TVC:496-507 [TỰ ĐỌC]; BFS:158-160 [TỰ ĐỌC] |
| F26 | Sảnh nhận `cmd 100` có `lr` ⇒ mở danh sách bàn của game đó rồi `joinRoom(lr.rid, lr.sid, pwd)` — ở **mọi** lần đăng nhập socket game bài tại cảnh sảnh, không riêng tải lại trang (F35). Ở cảnh danh sách bàn, `lr` bị bỏ qua | LVC:2179-2197 [TỰ ĐỌC, KIỂM v2]; TVC:474-488 [TỰ ĐỌC] |
| F27 | Mỗi lần màn bàn hiện (`show()`), client gửi một `310` — trên **socket của slot**, và một lần nữa khi danh sách bàn hiện lúc rời, ngay trước khi nó đóng socket đó (S4, S8; §5.8). `310` và `100` là hai khung duy nhất đặt `GameConfigManager.gold`; nhãn tiền ở ghế chỉ đổi ở `202` / `200` / `252` | BFS:170-183 [TỰ ĐỌC]; [TS §5.7, §10.2] |
| F28 | Chat: `102 {mgs}`; ô nhập gửi cả khi mất tiêu điểm, **kể cả chuỗi rỗng**; client chặn chat khi `gold < 20.000`; người gửi chỉ thấy tin của mình nếu server dội lại; ở bàn 4 ghế client giấu chat khi còn ẩn danh | [TS §5.9] CUCP:81-90; TLFS:646-648, 562 [KIỂM v2] |
| F29 | "Báo quây": `106` sau một hộp xác nhận mà **client tự dựng câu** hứa "tặng tối thiểu 1×b … 10×b nếu thông tin chính xác"; trả lời `[5,{cmd:106,mgs}]` hiện popup. Nút ẩn ở bàn 2 ghế | [TS §5.9] COP:65-92 |
| F30 | Mã `whR` 1–11 chọn băng-rôn ăn trắng; chỉ 4 mã có ảnh (4, 9, 10, 11). Sau ăn trắng mọi người thua đều hiện "Cóng" (còn 13 lá) | [TS §5.8] TLFS:1006-1011 [TỰ ĐỌC] |

**Bổ sung sau phản biện** — mười sự thật người sửa tự mở khi kiểm (2026-10-10). Ba điều trong đó định lại thiết kế:
thông báo gửi vào cảnh bàn sau sự cố *không* đọc được; một tab sảnh *không* cùng tồn tại được với một ghế; một khung rời bàn tới
muộn *ném* người chơi ra sảnh chính.

| # | Sự thật | Bằng chứng [KIỂM v2] |
|---|---|---|
| F31 | Toast là **một** node nằm trong prefab bền (`persistent.prefab`): hiện 0,2 s + giữ 2 s + tắt 0,3 s = **2,5 s**; toast mới thay toast đang hiện. **Mọi lần đổi cảnh giết nó ngay**: `TransitionFadeScreen.fadeOut` gọi `NotiView.hideImmediately()` | NV:51-92, 144-149; TFS:12, 116-120 |
| F32 | `cmd 1` thành toast ở cả ba cảnh: bàn (TLFS), danh sách bàn (TVC), sảnh (LVC). Nhưng `cmd 1` tới cảnh **bàn** ngay trước một lần đổi cảnh thì chỉ sống bằng thời gian nạp bundle + tối đa 0,45 s dưới màn tối dần — S7 (đối chứng): trên màn hình 1,3–1,5 s, **đọc được 0,40–0,98 s**, trên bàn trắng, không bao giờ ở danh sách bàn. Trên đường sảnh, ở danh sách bàn: đọc được 2,07–2,15 s | TLFS:790-792; TVC:445; LVC:2131-2143; BM:747-761; S7 |
| F33 | `[4,true,_,_,≠3,msg]` tới cảnh **bàn** ⇒ rời ngay; `msg ≠ ""` được cất vào `pendingErrorMgs` và danh sách bàn hiện nó 0,5 s sau khi nạp, trong 2,5 s; nhiều câu thì chỉ câu cuối đọc được. S4, S8: toast bật 0,52–0,57 s sau khi danh sách bàn hiện, trên màn hình 2,45–2,53 s, **đọc được 2,07–2,13 s** — sau ván thường, sau ăn trắng và giữa ván | TLFS:536-544; TVC:98-104; S4, S8 |
| F34 | Cùng khung `[4]` đó tới khi client **đang ở danh sách bàn** ⇒ bị ném ra **sảnh chính**, không câu chữ nào: TVC không ghi đè `handleLeaveRoomResponse` / `leaveRoom`. S8-b: đúng thế — kể cả khi khung tới trong ~0,3 s đầu sau `202` của một JoinRoom (client còn ở danh sách bàn); một khung `[4]` thứ hai tới ngay sau khung thứ nhất thì bị client **nuốt** (bộ nạp cảnh của nó đang bận). Sau khi bị ném ra, **sảnh của client chạy trên socket của slot**: LogOut, LogIn, `300`, `313` và JoinRoom kế tiếp đều tới đường đó (§5.8) | GPM:709-719; BFS:162-164, 126-128; S8 |
| F35 | Ở cảnh **sảnh**, MỌI `cmd 100` có `lr` đều mở danh sách bàn rồi `joinRoom` — không riêng gì tải lại trang. Ở cảnh danh sách bàn `lr` bị bỏ qua | LVC:2179-2197; TVC:474-488 |
| F36 | Nối lại: socket đã đăng nhập rơi ⇒ **một** lần thử nhanh sau 0,5–2,5 s (chỉ khi tab đang hiện); lần thử đó rơi trước `[1,true]` thì chỉ còn vòng ping: ping sau 5 s, 5 s nữa không có pong thì nối lại — tức ~10 s một lần, tới 100 lần, **cùng URL**. Pong đặt lại vòng. S7: thử nhanh 0,55–2,5 s sau khi rớt, rồi **9,99–10,02 s** một lần; `503` trước khi nâng cấp cho cùng nhịp; socket được nhận mà `LogIn` chưa được trả lời thì client **giữ đúng socket đó** chừng nào ping còn được đáp (đã thử 26 s). S2: tab hiện ping cách nhau 5,02–5,05 s; **tab ẩn không ping lần nào**. Không có gì ở client ngăn hai tab; một phiên đăng nhập giữ được 16 socket mỗi host | GNRH:70-88, 116-131; GPM:732-735; `SocketRegistry.cs:34`; S2, S7 |
| F37 | `cmd 7 {t:3}`: ở cảnh bàn là toast + popup chung + rời bàn; ở cảnh **sảnh** là popup mà nút bấm **đăng xuất** người chơi ⇒ bản này không dùng `cmd 7` | TLFS:582-587; LVC:2145-2157 |
| F38 | Rời-sau-ván (`reason 3`) chỉ đặt cờ `forceKick`; việc rời nằm trong đồng hồ kết ván của client. Mọi `202` **dừng** đồng hồ đó (`prepareNewGame` dừng mọi tween của node) nhưng **cờ còn nguyên** ⇒ việc rời **nổ ở cuối ván kế** (S9-b); chỉ `[1,true]` mới xoá cờ (`initUI`) — nối lại thì huỷ hẳn (S9-b2). Rời theo cờ này client **không gửi LeaveRoom**: server không được báo. `initUI` không đặt lại `_state` và không dừng đồng hồ đang chạy: sau một lần nối lại trong pha kết quả, đồng hồ kết ván cũ gửi `cmd 5` (bật "Tự Động Sẵn Sàng") hoặc `[4]` (đã bấm rời-khi-hết-ván) trên socket mới, **trước** `202` (S9-c) | TLFS:541, 993-1003, 1474, 491-510; S9 |
| F39 | Client **không có dấu hiệu nào** cho biết một ghế đang vắng; thanh lượt của mọi ghế luôn là 20 s. Hiệu ứng chặt có sẵn: `251.fP.mX > 0` ⇒ "+mX" ở người vừa đánh, "−mX" ở người đánh trước đó, 3 s; client không tự có con số nào | TLFS:1256, 1266, 758, 1099-1114 |
| F40 | Client tự chia game bài thành bốn nhóm: **mua chip vào** = Poker, Liêng, Xì Tố (đặt phòng kèm `MMBI`, lệnh `BUY_IN = 699`); Binh và Phỏm; TLMN và Sâm; Blackjack riêng. Cả tám lớp màn bàn đều từ `BaseFullScreenGameView`; sáu lớp `Alone*` qua `BaseBettingGame`, có vòng đời khác TLMN: mời sẵn sàng `204`, đếm ngược do server phát (`START_BETTING` 607 / 708 / 754 / 800), chủ bàn bắt đầu bằng hằng `698`. Ba Cây chỉ có hằng `gid 3`, không có bundle | GI:36-53; TVC:425-432; BBG:30, 79, 1951-1954; DEF:349, 1186; `Alone{Binh,Lieng,Poker,Xito}MessageCode.ts` |

Mười hai điều **[CHƯA BIẾT]** của bản trinh sát (U1–U12: giá trị `gS` / `pS` khác, khác biệt `lr` và `lg`, các chỉ số không đọc,
`tfeg` gốc, server gốc trả chặt thế nào…) không có bản bắt gói Sunwin nào để chốt. Bản này **tự định nghĩa** những giá trị client
không đọc, và đưa mọi chỗ dựa trên đọc-mã-chưa-chạy vào mười phép thử bằng client thật ở bước P6.0 (§9). Chín phép thử client đã
chạy ngày 2026-10-10 (`docs/soat/p6/phep-thu-client.md`); phép thứ mười (S6) hỏi Caddy, không hỏi client.

### 2.2 Server hiện tại (`main` = `1809d1c`) — điểm cắm

| Chỗ | Hiện trạng | Bằng chứng |
|---|---|---|
| Loại khung 3 / 4 / 5 | Bị bỏ qua, một dòng debug (`default: Log.IgnoredType`); không ngân sách, không loại hàng, không câu từ chối nào | [KIỂM v2] `SocketSession.cs:342-344` |
| Hàng VIỆC của socket | 16 chỗ; khung zone thường tối đa 8; `Ordered` không bao giờ bị bỏ — hàng đầy thì **đóng socket**; loại −1…−4 là việc của server (đá, đẩy số dư, chữ chạy, khung kể) | [KIỂM v2] `SocketSession.cs:76-99, 293-338` |
| Khung kể tới socket | `IZoneWatch` chỉ có cho zone `MiniGame`, khoá theo **tên plugin**, hợp đồng là "luồng công khai, tụt lại thì thay bằng ảnh chụp". `SetSession` chỉ dọn watch của zone minigame. Lúc giao, vòng VIỆC gửi mọi thứ `TakeAsync` trả về, **không so** với phiên hiện tại của socket | [KIỂM v2] `ZoneWatches.cs:6-23`; `SocketSession.cs:152-155, 686-712, 820-824` |
| Sống-chết của socket | keep-alive 20 s + hạn 20 s ⇒ socket nửa-mở bị phát hiện chậm tới **40 s** | [KIỂM v2] `RealtimeEndpoints.cs:21, 226` |
| Lệnh sảnh | `300` trả `rs:[]`; `307` / `308` / `313` trả `mgs` "Chưa có bàn chơi cho game này."; chung một ngân sách | [KIỂM v2] `ZoneCommands.cs:124-137, 201-205` |
| `cmd 100` | Không có `lr` / `lg` — "left out on purpose" | [KIỂM v2] `ServerFrames.cs:34` |
| Dòng `300` | `TableRow` đã có đủ 13 khoá, có khung vàng từ P4 | [TỰ ĐỌC] `ServerFrames.cs` (`TableRow`) |
| `get-bid` | `servers: []`; `cardGameLobby` = `/ws/cardgame`, `/ws/cardgame-json` | [KIỂM v2] `BootWireModels.cs:63-65`; `ClientConfigEndpoints.cs:120-123` |
| Đường socket được phục vụ | `cardgame`, `cardgame-json`, `minigame`, `minigame-json` | [KIỂM v2] `RealtimeEndpoints.cs:18` |
| Caddy `/ws/*` | upstream động theo bí danh `gamehost` (mọi màu đang chạy), `lb_try_duration 5s`, `fail_duration 2s`; **nạp lại Caddyfile ⇒ mọi socket bị đóng (1001) sau 5 phút** (`stream_close_delay 5m`) | [KIỂM v2] `deploy/caddy/Caddyfile:79-104` |
| Triển khai | `gamehost.sh` ghi "màu mới phục vụ" vào tệp trạng thái **trước** khi dừng màu cũ, rồi `docker stop -t 90`; cả kịch bản giữ một `flock`; `verify-revision.sh` báo lỗi khi hai màu cùng chạy; sao lưu dùng một khoá **khác** | [KIỂM v2] `gamehost.sh:93-94, 146, 163-190`; `verify-revision.sh:47-53`; `backup.sh:46-47`; `deploy.sh:18-23` |
| Sổ cái | `PostWithinLockedAsync`: khoá tài khoản tăng dần **trước** khi gọi công việc của người gọi, rồi bút toán, outbox, `COMMIT` — MỘT giao dịch READ COMMITTED. Khoá đã dùng ⇒ trả `AlreadyApplied`, **không** chạy công việc. Bút toán ròng bằng 0 bị bỏ. Không đi qua cửa DB của socket | [KIỂM v2] `PostgresLedger.cs:190-254, 538-541, 558-576, 580-609`; `LedgerCommand.cs:69-74` |
| Loại tài khoản | `player_table_stack` 3 (không đơn nhất, không được âm) **đã có, chưa ai dùng**; **mỗi người đúng một ví bàn** cho mọi bàn, mọi game (`uq_account_owner`); `house_rake` 30 đơn nhất, id cao nhất, luôn khoá sau cùng | [KIỂM v2] `V002_ledger_foundation.sql:99-111, 150-161` |
| Loại giao dịch | `transfer` 1, `coin_issue` 10, `bet` 20, `settle` 21, `void_refund` 22 | [KIỂM v2] V002:118-123 |
| Bể kết nối của `gamehost` | 40. Đã có chủ: cửa socket 24 + 2 nền (ảnh ván và người kể của Tài Xỉu đọc qua làn nền này); ba việc của Tài Xỉu đi **ngoài** cửa — bước ván, giữ quyền lái, gom cược; `OutboxWakeUp`; kiểm sức khoẻ; bộ gửi của bus ⇒ **32**, còn 8. Kết nối nghe của bus nằm ngoài bể | [KIỂM v2] `compose.yml:23`; `DatabaseGate.cs:13, 16`; `RoundDriver.cs:171, 218, 559`; `BetWriter.cs:117`; `TaiXiuRoundView.cs:96`; `OutboxWakeUp.cs:56-66`; `PostgresClusterBus.cs:132` |
| `game.round` | Mang hình Tài Xỉu và chỉ mục **một ván sống mỗi game** ⇒ ván bài cần bảng riêng | [TỰ ĐỌC] `V006_taixiu_rounds.sql:47-91` |
| Vòng nền | `BackgroundLoops.SuperviseAsync`: vòng nào kết thúc sớm thì dịch vụ lỗi ngay, host dừng | [TỰ ĐỌC] `BackgroundLoops.cs` |
| Luật thuần TLMN (đã gộp) | `Deal.Shuffle` → `Round.Start` → `Round.Play / Pass / Apply(TimeoutMove)` → `Settlement.Settle`. `Play` / `Pass` trả lời từ chối bằng **giá trị**, không ném. Bốn chỗ còn ném được nếu lớp bọc gọi sai: `HandOf` ghế không được chia, `TimeoutMove` khi ván đã xong, `new Card` / `CardSet.Of` / `Move.Play` từ dữ liệu chưa kiểm. `Settle` trả hoá đơn từng người thua + tổng; `MaximumLoss(stake, players)` = 100 × mức cược. `RoundOutcome` chỉ có tay bài cuối và nước kết — **không có lịch sử nước đi** | [KIỂM v2] `Round.cs:51-52, 65, 105-116, 193-224, 272-281`; `Card.cs:52-60`; `CardSet.cs:52-66`; `Settlement.cs:56-63, 121-124, 133-174, 181-185` |

### 2.3 Việc đang làm dở trên game #1 mà P6 dựa vào

Trạng thái git lúc chốt bản này — 2026-10-10 03:00 (+07), `main` = `1809d1c` [KIỂM v2: `git branch --merged main`, `git diff
--name-only main...<nhánh>`]. `main` đã tiến hai lần gộp trong lúc bản này được sửa (lúc bắt đầu là `340156d`):

| Nhánh | Trạng thái | Chạm tệp nào của P6 |
|---|---|---|
| `p5/chaos-tools`, `p5/review-fixes`, `p6/tlmn`, `p5/review-fixes-harness` (cả phần nối dài, `eec5204`), `p5/review-fixes-narrator` (`1809d1c`) | **đã gộp** vào `main` | cổng đã có `PlayerBudgets` — ngân sách theo người, mỗi tiến trình, bật theo từng lệnh (`ZoneCommands.cs:58-63`, `SocketSession.cs:664`) ⇒ **P6.3 không còn chờ nhánh nào** |
| `p5/review-fixes-r2` (7 commit) | chưa gộp | `LedgerReconciler.cs`, `TaiXiuRoundStore.cs` ⇒ phần đối soát của P6.2 xây sau nó |
| `p5/lobby-live-totals` (8 commit) | chưa gộp | `BootWireModels.cs`, `ClientConfigEndpoints.cs`, `e2e/stub/server.mjs` ⇒ `servers[]` của P6.6 xây sau nó; phép thử P6.0 viết tệp mới trong `e2e/stub/` |
| `p5/perf-balance-reads` (2 commit, mới) | chưa gộp | mới chỉ có một bài đo "một đàn đọc số dư" — cùng mối lo với lần đọc thêm ở `LogIn` của P6 (§5.8): theo dõi kết quả của nó trước P6.3 |

Migration (cập nhật 2026-10-10, `main` = `0d21682`): **V011** (`identity.player.is_test_account`) và **V012**
(`20261011000000_GameSwitch` — `game.game_switch`) **đã có trên `main`** ⇒ migration của P6 là **V013**, do P6.2a viết, và mã
của nó phải xếp **sau** `20261011000000` (mã của V012 mang ngày hôm sau).

**Nút tạm dừng game của người vận hành** (phát hiện C-2 của vòng soát P5): lúc bản v2 được chốt nó **không có mã trên nhánh nào**
[KIỂM v2: `git grep` trên `main` và ba nhánh chưa gộp, 0 tệp; `docs/soat/p5/findings.md:76` "queued"; NHAT-KY:122, 346], nên
bản v2 cho khung một cờ riêng (`game.card_game.accepting`). **Lead quyết ngày 2026-10-10: chỉ có MỘT cơ chế cho mọi game** —
bảng `game.game_switch` — nay **đã có trên `main`** (migration V012, lệnh `worker game-switch`, và điều kiện "đang mở" bằng SQL ở
một chỗ: `Platform.Infrastructure.Games.GameSwitchStore.IsOpen`). Khung bàn bài **dùng chung** bảng đó và chỉ đọc nó — lần giữ
kiểm **chính dòng đó**, bằng chính điều kiện đó (§5.5, §5.6, §5.16); `game.card_game` không còn. Dòng của một game **mới** do
migration của chính nó chèn ở trạng thái **đóng**, và người vận hành mở bằng `game-switch`.

### 2.4 Số đo dùng làm đầu vào

- P1: chuyển 2 bút toán 398 tx/s (1 luồng) → 2.488 tx/s (64 luồng); quyết toán 10 bút toán 1.109 tx/s (32 luồng); **một dòng bị
  mọi giao dịch chạm thì trần ~190–213 tx/s** bất kể số luồng (KE-HOACH:499-500). Con số đó đo với giao dịch **bút toán cố định**;
  quyết toán của P6 còn ghi dòng ván, dòng ghế và biên bản **trong lúc giữ khoá dòng nóng** ⇒ phải đo lại bằng đúng hình dạng
  của nó (§5.18, M1).
- P4: 20.000 socket giữ 30 phút, pong p99 15 ms; điểm gãy 28.231 socket mỗi `gamehost`. Sau `kill -9`: 2.000 socket về với p50
  4,0 s; đổi màu ở 20.000 socket: p50 14 s ở ~1.200 lần mở/s (THIET-KE-P4:926, 1204-1205).
- V16 lượt 1 (NHAT-KY:301-306): phát **cùng lúc** một khung tới 10.000 zone làm hàng đợi thread pool lên 6.813 việc, xác nhận
  cược p99 642 ms; và **một lần đọc thêm ở mỗi lần đăng nhập làm cửa DB bão hoà 24/24 ở 200 đăng nhập/giây**. Bài học cho P6: thứ
  giết độ trễ là **cụm**, và mỗi lần đọc thêm ở `LogIn` có giá (§5.8, §5.18).

---

## 3. Học từ hệ cũ (`C:\Server\CardGame`)

Hệ cũ có một server game bài .NET 10 dở dang nói đúng họ giao thức này cho client anh em (Go88): cổng `SimmsHub`, lớp bàn chung,
bốn game trên cùng lớp bàn (TLMN, Liêng, Ba Cây, Mậu Binh), sổ ghi tiền `SoCaiVan`. Đã đọc (chỉ đọc) mã, chín kịch bản
`tests\*.js`, hai hợp đồng Go88 và tám ghi chú bài học; người lập tự mở lại các dòng mang nhãn [TỰ ĐỌC], phần còn lại là lời khai
có dẫn dòng [AGENT]. Ba điều cần biết: cả chín kịch bản test lái **Cào Rùa**, không cái nào chạm `250`/`251`/`252`; hợp đồng TLMN
của Go88 mà mã dẫn **không có trong thư mục**; `PROTOCOL.md` là phong bì cũ, không phải Simms — hình dạng khung TLMN của hệ cũ
vì thế lấy từ mã và chú thích test.

### 3.1 Từng chủ đề: hệ cũ đã trả giá thế nào, và P6 NHẬN / SỬA / BỎ

| Chủ đề | Hệ cũ đã trả giá thế nào | P6 |
|---|---|---|
| Mô hình đồng thời của bàn | Hai khoá mỗi bàn, bốn loại luồng gọi thẳng vào bàn ⇒ khoá chéo làm **đứng cả sảnh** (BC:41-53 [AGENT]); `HashSet` không khoá hỏng cấu trúc; một `Tick` ném lỗi bị nuốt rồi lặp lại mỗi 250 ms — **bàn chết vĩnh viễn** (GT:146-152 [TỰ ĐỌC]) | **BỎ** khoá: mỗi bàn một actor (§5.2). **NHẬN** "một vòng, không mỗi bàn một `Timer`" (Tick:7-12) thành `TableClock`. Lỗi trong lượt xử lệnh là thất bại của lệnh; lỗi bàn đóng bàn **một lần**, không thử lại mãi (V20, V31) |
| Chờ ví trong vòng game | Cấm `await` bộ ghi sổ (một vòng nhịp phục vụ mọi bàn) ⇒ `252` và số dư phát **trước** khi sổ trả lời; lỗi SQL bị nuốt rồi vẫn báo nhận (Hub:88-103 [TỰ ĐỌC]; SC:209-212 [AGENT]) | **SỬA:** mỗi bàn một vòng ⇒ actor chờ sổ cái ngay trong lượt ở giữ và quyết toán; `252` chỉ đi sau `COMMIT` (quy tắc 19) |
| Định tuyến trong phòng | Một tiến trình một game vì mã lệnh va nhau; cổng ép kiểu cứng vào lớp bàn Ba Cây ⇒ **game thứ hai im lặng không nhận được gì** (STb:9-17 [AGENT]) | **BỎ.** Định tuyến `socket → lần gắn → bàn → game → cmd` (§5.9); test hai game giả trùng số lệnh (V16) |
| Sảnh / danh sách bàn | Bàn cố định dựng lúc khởi động; **`313` không có handler**; `b` / `Mu` client gửi không bị kẹp (Hub:403-566 [AGENT]) | **BỎ** bàn cố định (client Sunwin vào bàn bằng `313`, F22). **NHẬN** "kiểm mọi giá trị client gửi" và "mọi nhánh của `308` / `313` đều phải trả lời" |
| Một người một ghế | Đã dính: hai ghế cùng tài khoản làm quyết toán ném mỗi 250 ms; một ví gánh hai nghĩa vụ thì "quỵt được một nửa" (Hub:614-632, GT:146-155 [TỰ ĐỌC]) | **NHẬN, mạnh hơn:** chỉ mục duy nhất ở DB (V19); lần giữ kiểm lại dòng ghế (§5.8) |
| Chủ bàn / sẵn sàng / bắt đầu | Không bao giờ gửi `203`; nút BẮT ĐẦU chỉ bật khi nhận `cmd 5` của người khác ⇒ **khoá chết chủ bàn, im lặng tuyệt đối**; cổng sẵn sàng đếm cả người vắng, không có hạn; lệnh bắt đầu không kiểm người gọi (TL:213-257, 296-304 [TỰ ĐỌC]) | **SỬA:** phát lại cờ sẵn sàng sau mọi `202` và `203` (§5.10, V14); chủ bàn chuyển bằng `203`; bắt đầu chỉ nhận từ chủ bàn; sẵn sàng thuộc socket đang gắn; có hạn cho ghế chưa sẵn sàng |
| Đồng hồ lượt và máy đánh hộ | 20 s; bỏ lượt nếu bàn có bài, không thì lá nhỏ nhất. Bản đầu **đoán** "đánh hay bỏ" bằng so bàn trước / sau ⇒ bỏ lượt đóng vòng bị phát thành `{pS:1,dCs:[]}` ⇒ client xám cả tay bài (TL:426-444 [TỰ ĐỌC]) | **NHẬN** qua luật thuần: `Round.TimeoutMove`, sự kiện nói thẳng điều đã xảy ra (V4) |
| Nối lại | Đứt ≠ rời, `lr` ở mọi `cmd 100`, kết nối mới thắng — đúng **sau khi vá**: trước đó `lr` không bao giờ được gửi, rớt mạng giữa ván là **thoát cược miễn phí**. Còn hở: ghế bị thu rồi lấp bằng người khác giữa ván ⇒ người mới nhận tay bài cũ; lệnh rời của socket bị thay nhả ghế đang sống (Hub:185-193, 372-378; GT:264-292 [TỰ ĐỌC]; GT:324-334 [AGENT]) | **NHẬN** ba điều đầu. **SỬA:** ghế trong ván không bao giờ bị thu; khung phòng chỉ có tác dụng từ lần gắn hiện tại (§5.9). **BỎ** phát lại `251` sau `202` (§3.2) |
| Rời bàn giữa ván | Không bao giờ từ chối. Ba lỗi đã vá: nhả ghế ngay = xoá nghĩa vụ trả tiền của chính người bấm; `200 t=2` cho ghế còn giữ làm đứt chuỗi kết quả của người khác (Hub:705-741 [TỰ ĐỌC]) | **SỬA** theo quyết định chủ dự án: từ chối bằng đúng câu client có sẵn (F19). **NHẬN:** không `200 t=2` cho ghế đang trong ván; nhả ghế ngay khi ván chốt |
| Tiền một ván | Không giữ gì lúc chia — vì "trừ trước rồi hoàn" của hệ trước nữa để lại 3.264.600 xu kẹt (CV:38-48 [TỰ ĐỌC]). Cổng vào ván đọc số dư **trong RAM** ≥ 2× cược, thấp hơn hoá đơn tối đa ⇒ người thắng bị trả thiếu im lặng; số dư RAM không làm mới ở đường lỗi = "máy in tiền tự duy trì" (SC:176-200); khoá chống trùng chứa **bộ đếm ván trong RAM**, về 1 sau mỗi lần khởi động (TL:47-48 [TỰ ĐỌC]) | **BỎ** mô hình (đã chốt giữ lúc chia). "Tiền giữ kẹt mãi" được chặn bằng cấu trúc: sổ kép, huỷ-hoàn có khoá, cách ly, đối soát "ví bàn ≠ 0 mà không có ván sống" (§5.6, §5.17). **NHẬN:** mã ván từ **chuỗi DB** (V6) |
| Thứ tự báo và ghi | `252.m = số dư ghế + mX` — một con số dự đoán, phát trước khi ghi (TL:505-553 [TỰ ĐỌC]) | **BỎ.** `252.m` ghi trong giao dịch quyết toán, đọc lại sau `COMMIT` (§5.7) |
| Ví bàn (Liêng) | Client **không có lệnh rút chip** ⇒ server tự trả khi nhả ghế, và **quét chip kẹt lúc khởi động trước khi mở cổng**; cuối cùng **so sánh**, không chỉ in (DCK:9-27 [TỰ ĐỌC]). Còn hở: nối lại thì mua chip lần nữa [AGENT, suy luận] | **NHẬN nguyên bài học:** khôi phục xong **trước** khi nhận người (§5.16); đối soát là phép so sánh. Ghi sẵn cho mô hình mua chip sau này (§5.1) |
| Chết / khởi động lại | Không lưu gì của ván: ván dở biến mất không dấu vết | **SỬA:** dòng ván + tiền giữ ở DB ⇒ chết là huỷ-hoàn có sổ sách, người chơi được báo |
| Mọi đường ra khỏi "đang chơi" phải báo client | Không có khung kết ván thì client kẹt ở PLAYING, bấm Thoát cũng không ra (TL:470-476 [TỰ ĐỌC]) | **NHẬN:** `252`, khung rời bàn, hoặc socket bị đóng để client nối lại và nhận một `cmd 100` nói thật (V22) |
| Hàng gửi đầy | Bỏ khung — client chậm mất `202` hay `252` mà không ai biết (Conn:93-97 [AGENT]) | **BỎ.** Ghế tụt lại ⇒ đóng socket của ghế đó, client nối lại và nhận ảnh chụp (§5.2) |

### 3.2 Hình dạng khung: Go88 (hệ cũ) khác client Sunwin ở đâu — client Sunwin thắng

Đây là danh sách bẫy có sẵn: ai mang thói quen hệ cũ sang là hỏng im lặng.

| Khung | Hệ cũ / Go88 | Client Sunwin đòi | Hậu quả nếu làm theo hệ cũ |
|---|---|---|---|
| Trả lời JoinRoom | `[3,true,0,-1,null]` — chỉ số 3 luôn `−1` (đo trên Go88) | chỉ số 3 = **số phòng thật**, chỉ số 4 là chuỗi khi từ chối (F25) | `state.roomId = −1`; mọi khung trong bàn mang `rid` sai |
| Đích của khung loại 5 | client gửi `−1`, server bỏ qua | client gửi `state.roomId` thật | — (server mới kiểm khớp bàn đã gắn) |
| Trả lời LeaveRoom | luôn `[4,true,1,-1,0,""]`, không có bản từ chối | bản từ chối với **đúng** câu chữ; `reason 3`; chuỗi ở chỉ số 5 (F19) | không từ chối được giữa ván |
| `202` | `gS` 4 = đang chơi; `re` là boolean; không gửi `ldc`, `tfeg`; `cs` của ghế khác là `[]`; kèm `nArr`, `MMBI`, `fi`… | `gS` 3 hoặc 4; `re == 1`; **`ldc` (mảng) và `tfeg` bắt buộc**; `cs` chỉ đọc ở dòng của mình | thiếu `ldc` ⇒ TypeError lúc nối lại; thiếu `tfeg` ⇒ mọi độ trễ thành `NaN` |
| `pS` trong `202` | 0 chưa chia · 1 trong ván · 2 đã bỏ lượt; người tới lượt suy từ `251` phát lại | **`pS == 3` = người tới lượt**, 2 = đã bỏ lượt (F8) | không ai có đồng hồ, không ai có nút sau khi nối lại |
| Sau `202` lúc nối lại | phát lại một `251` của bộ trên bàn | không phát gì: `reconnectLastGame` tự bày `ldc` | bộ bài trên bàn bị đánh ra **hai lần**, đếm bài đối thủ lệch |
| `250` | `{cs, ps:[{uid,m}], lpi, tP:{uid,dn}, m}`; người đi đầu = ai cầm 3♠ | `cs` đúng 13, `tP:{uid}`, `lpi`; bảng luật: đi đầu **ngẫu nhiên** | — (ô thừa bị bỏ qua); luật đi đầu khác |
| `251` | giống (`fP{uid,pS,dCs}`, `tP`); bỏ lượt không có `dCs` (đo 59/59) | giống; thêm: không bao giờ có `fP.rfu` | — |
| `252` | **một hình**: `{ps:[{uid,dn,wI,cs,dCs?,mX,m}]}`, có thứ hạng, **không `fP`** | kết ván thường **phải có `fP`**; không `fP` = ăn trắng (F16) | mọi ván thường bị client coi là ăn trắng: chia bài lại |
| Sau `252` | `205 {ps:[{uid,m}]}` cùng giây; chờ 3.000 ms | TLFS bỏ qua `205`; số dư ghế lấy từ `252.m`; chờ `tfeg` | — |
| Mời sẵn sàng | Ba Cây / Mậu Binh dùng `204` + đếm ngược; TLMN Go88 không | TLFS bỏ qua `204` | — |
| Chuyển chủ bàn | không bao giờ gửi `203` | `203` được xử, và có tác dụng phụ (F14) | chủ bàn rời là bàn không ai bắt đầu được |
| `lr` trong `cmd 100` | `{rid,pwd,gid}`; client gửi `[3,zone,rid,pwd,true]` | `{rid,sid,gid,pwd?}` — **`sid` bắt buộc** và phải bằng `serverId` hoặc một `servers[].id` (F24) | thiếu `sid` ⇒ không có gì xảy ra, bàn trắng |
| `313` | không có handler | đường vào bàn **duy nhất** của ô mức cược (F22) | màn che đứng mãi |
| Dòng `300` | một dòng một bàn; thêm `rn, aid, zn, aG, ahp` | mọi dòng phải mang đúng `gid` đang hỏi; ≤ 15 mức cược mỗi `Mu` | sai `gid` đổi cả danh sách sang game khác |
| `317` sau `202` | gửi `{As:{gold,guaranteed_gold}}` | không đường nào của TLMN đọc | — (không gửi) |
| Nhịp bắt đầu | chia ~0,1 s sau lần sẵn sàng cuối (đo) | chủ bàn bấm BẮT ĐẦU (= `cmd 5` của chủ bàn) | — (§5.10) |
| `tfeg` | Sâm Go88 đo được `tfeg = 2000`; TLMN hệ cũ chờ 3.000 ms | client đọc `tfeg` làm độ dài pha kết quả | đầu vào cho độ dài màn kết quả (§12, L6) |

### 3.3 Bài học thành chốt kiểm hoặc rủi ro

Mỗi bẫy hỏng-im-lặng ở trên có một dòng ở bảng kiểm chứng §8 hoặc một rủi ro ở §10: khoá chết chủ bàn → V14; bỏ lượt phát thành
"đánh 0 lá" → V4; `252` thiếu `fP` → V3, V12; `lr` thiếu → V13; hai ghế một tài khoản → V19; socket bị thay nhả ghế đang sống →
V17; ghế bị lấp giữa ván nhận tay bài cũ → V1; số dư RAM ở đường lỗi → V9; khoá chống trùng lặp lại sau khởi động → V6; tiền
giữ kẹt sau khi chết → V6, V22, V27, V32; khung bị bỏ khi hàng gửi đầy → V20; vào-bàn-được mà không có `202`, lệnh sảnh không được
trả lời → V17, V29; người trong ván chưa từng được báo cho bàn → V4; socket nối nhầm máy chủ (ghi chú
`cardgame-socket-lac-may-chu`: "đường có tiền thật đi qua") → V16; bài kiểm đi đường tắt thay vì bấm đúng nút người chơi bấm (ghi
chú `bacay-go88-transplant`: bốn lần trong một ngày) → V12, P6.L và P6-R12.

Hai bẫy được chặn bằng cấu trúc thay vì bằng phép kiểm riêng: *"chỗ dựng bàn thứ hai quên gắn bộ ghi sổ, tiền chỉ đổi trong RAM"*
(Hub:76-82 [AGENT]) — ở P6 bàn chỉ được dựng ở một chỗ (`TableDirectory`) và kho tiền là tham số bắt buộc của actor; *"ghi số dư
theo số ghế thay vì theo tài khoản"* (GT:365-368 [AGENT]) — mọi con số tiền của §5.7 khoá theo người chơi. Một bẫy để lại cho P7:
bàn còn ván chưa chốt thì không được ngủ, không được rút bot (GT:97-100 [AGENT]).

Chín kịch bản `tests\*.js` của hệ cũ được lấy **tình huống**, không lấy khung: nối lại sau khi đã hành động — cùng ghế, cùng tay
bài, vẫn nằm trong quyết toán (V13); rớt ngay sau khi thấy bài mà ván vẫn chốt vào ví (V18); rời giữa ván rồi vào bàn khác — bị
chặn tới khi ván chốt, rồi vào được ngay (V17, V19); bàn còn dùng được sau một lần rớt giữa ván (V18); tạo bàn kẹp giá trị client
gửi và mọi nhánh đều trả lời (V29); danh sách bàn báo số người thật (V3, V12); một ván trọn bảo toàn tiền (V4, V11, V12); bản tin
ghi sổ kẹt được làm lại lúc khởi động (nay là V6).

---

## 4. Kiến trúc

### 4.1 Sơ đồ

```
                       PostgreSQL — sự thật của TIỀN và của "ai ngồi đâu"
  ledger.* · game.game_switch (chung với game #1) · game.card_host · game.card_table · game.card_seat · game.card_round (+ _seat) · game.card_report · game.player_notice
       ▲ ngồi: socket ghi TRƯỚC      ▲ giữ tiền lúc chia (1 gd sổ cái)     ▲ quyết toán / huỷ-hoàn (1 gd sổ cái + biên bản ván)
       │ rời: bộ ghi của host ghi SAU│                                     │
 ┌─────┴──────────────── gamehost màu X = "máy chủ bàn" sid X ─────────────┴──────────────┐   ┌─ gamehost màu kia ────────┐
 │ TableHost      nhịp tim (kết nối riêng) + rào epoch · khôi phục · nghỉ dần · xả         │   │ sảnh của nó trả `ri` trỏ  │
 │ TableDirectory rid → TableActor · bể ghép bàn theo (gid, mức cược, số ghế)              │   │ sid đang phục vụ (đọc DB) │
 │ TableActor     1 vòng / bàn, 2 làn thư: ghế · chủ bàn · sẵn sàng · pha · ITableRound    │   └───────────────────────────┘
 │ TableClock     1 vòng / host: hạn tới ⇒ thông điệp vào làn NỘI BỘ của bàn               │
 │ RegistryWriter 1 vòng / host: kết thúc dòng ghế, đóng dòng bàn, ghi "Báo quây" — ít nhất một lần
 │    ▲ khung [3] [4] [5] qua vòng VIỆC của socket      │ lời kể: Public · Private(ghế) · AllExcept(ghế)
 │ socket Simms ── RoomBinding(bàn, ghế, người) ◀── SeatWatch (hàng khung của MỘT lần gắn) ◀─┘
 └────────────────────────────────────────────────────────────────────────────────────────┘
 Caddy   /ws/cardgame(-json), /ws/minigame(-json) → bí danh `gamehost` (mọi màu, như P4)
         /ws/cardgame-s1(-json) → màu xanh dương trước, màu lục dự phòng · /ws/cardgame-s2(-json) → ngược lại
 worker  outbox → player.balance → đẩy 310 (P4.4) · TableReaper (slot chết, ván mồ côi) · đối soát · lệnh `tables-*`
```

### 4.2 Nguyên tắc

- **Tiền chỉ đúng nhờ DB.** Giữ, quyết toán, huỷ-hoàn là giao dịch sổ cái có khoá chống trùng; chuyển trạng thái ván nằm
  **trong** giao dịch đó (`UPDATE … WHERE status = 1`, kiểm số dòng — quy tắc 18). Quyết toán và huỷ-hoàn loại trừ nhau bằng cấu
  trúc. Hai tiến trình cùng tưởng mình giữ một bàn thì một bên thua ở rào (§5.16) — tiền vẫn đúng.
- **Ván đúng nhờ MỘT actor.** Mọi thay đổi của một bàn chạy tuần tự trong vòng của nó. Không có "đọc trạng thái rồi `await` rồi
  ghi" xuyên qua một thay đổi khác — chính dạng đua đã trừ tiền cho ván đã xong ở hệ cũ (ghi chú `cardgame-rebuild-net10`).
- **Một bàn không bao giờ kết thúc vì đầu vào của người chơi.** Thân khung được kiểm trước khi luật thấy nó; trạng thái ván chỉ
  được thay khi cả bước xử đã thành công; lỗi trong lượt xử lệnh là thất bại của lệnh (§5.2).
- **Ván đang chơi chỉ được chờ đúng hai thứ:** giao dịch giữ của chính nó và giao dịch quyết toán của chính nó — ở hai pha mà
  không nước đi nào hợp lệ. Không bao giờ chờ: sổ ghế, thông báo, "Báo quây", số dư để hiện, bus (§5.8).
- **Chỉ kể điều đã xảy ra, và chỉ báo tiền sau `COMMIT`.** `250` đi sau khi tiền giữ đã `COMMIT`; `252` đi sau khi quyết toán đã
  `COMMIT` và mang con số ghi **trong** giao dịch đó (quy tắc 19). Câu chữ lúc đóng bàn theo pha: sau `COMMIT` của quyết toán
  không bao giờ nói "đã hoàn".
- **Hỏi nơi biết, không suy bằng so sánh.** Luật thuần phát sự kiện nói thẳng "đã đánh" / "đã bỏ lượt" / "vòng mới"; khung dựng
  từ sự kiện, không từ hiệu của hai ảnh chụp (bài học TL:426-434).
- **Mọi quyết định giờ giấc đi qua tiến trình khác đều theo đồng hồ DB**: nhịp tim, hạn nghỉ dần, tuổi của dòng ván.
  **Đồng hồ lượt là ngoại lệ có lý do** (§5.3): ván chỉ tồn tại trong một tiến trình, nên hạn lượt đo bằng đồng hồ đơn điệu của
  chính tiến trình đó (`TimeProvider`).
- **Số dư trong RAM chỉ để hiện** (quy tắc 12): quyết định đủ tiền nằm trong giao dịch giữ, dưới khoá dòng (quy tắc 11).
- **Lá của ván đang chạy không vào log, không vào thông điệp lỗi** (§5.4). **Bus là gợi ý** (P4 §3).

### 4.3 Sự thật của ván đang chơi nằm ở đâu

Một ván Tài Xỉu là vài dòng DB và một bước mỗi chục giây. Một ván bài là 13 lá úp mỗi ghế và một nước mỗi vài giây. Số học dùng
chung (mục tiêu P4: 20.000 socket = 10.000 người; bàn 2 ghế ⇒ tới **5.000 bàn**): một lượt trung bình ~4 s [ƯỚC] ⇒ **1.250
nước/s**; một chu kỳ ván ~100 s [ƯỚC] ⇒ **50 ván/s**.

**Chọn (a): ván trong RAM của một host; DB giữ tiền, sổ ghế, và biên bản lúc kết.** Nước đi không chờ DB, DB sập không dừng ván
đang chơi, lá úp không nằm ở DB suốt ván, và bề mặt đường tiền phải soát chỉ gồm giữ · quyết toán · huỷ · rào. Đúng kế hoạch gốc
(KE-HOACH §3.4–3.5) và yêu cầu tối thiểu của BAI-HOC §3.2: mốc an toàn của một ván bài là **trước khi chia**.

Hai phương án bị loại:
- **(b) mỗi nước ghi DB rồi mới kể.** Chỉ mua thêm một thứ — ván **sống qua host chết** (nối lại 5–10 s rồi chơi tiếp). Giá:
  mỗi nước chậm thêm 10–30 ms; DB sập là mọi bàn đứng; thêm ~1.250 dòng/s (≈ 7,5 GB/ngày + WAL); lá úp nằm ở DB suốt ván; và một
  bề mặt soát lớn hơn hẳn (sổ nước, dựng lại, ghim phiên bản luật, rào theo từng nước) — đúng loại mã "chết hoặc chậm đúng lúc"
  mà vòng soát 1 của P5 tìm ra bốn phát hiện mức trung bình. (a) không đóng cửa (b): thêm về sau là chèn một cổng `IRoundJournal`
  giữa "áp nước" và "kể", không đổi luật, không đổi khung dây.
- **(c) ghi nước không chờ, hoặc chốt ở ranh giới vòng.** Dựng lại từ điểm ghi cuối là lùi về trước những nước người chơi đã
  thấy ⇒ vẫn phải huỷ như (a), mà gánh thêm dung lượng của (b).

**Giá của (a), nói rõ cho chủ dự án (câu 3):** host chết là **thoát thua miễn phí** cho người đang thua ván đó, và mất ván thắng
cho người đang thắng; ở tải đầy là tới 5.000 ván một lúc. Không người chơi nào tự bấm được công tắc này (§5.2) — trừ khi tồn tại
một lỗi làm chết host từ xa; vì thế mọi lỗi làm chết `gamehost` được xử như lỗi đường tiền, và "số ván bị huỷ" là số đo có cảnh
báo (§5.17).

### 4.4 Đổi màu khi host giữ bàn

"Xả" một host theo ván chung (P5) là trao quyền lái trong vài giây. Xả một host giữ bàn là chuyện khác: ván sống trong RAM của
nó, và mỗi người chơi chỉ có **một** socket game bài (F24). Lời giải dùng đúng cơ chế client đã có.

**Máy chủ bàn theo màu.**
- Mỗi màu `gamehost` mang một số máy chủ bàn cố định trong cấu hình compose: `Tables:Slot` = 1 (xanh dương) hoặc 2 (lục). Một
  chữ số — để sau này "vào bàn theo số" dùng được (JTP:43-54: ký tự đầu là số máy chủ).
- `get-bid` trả `servers: [{id:1, websocketEndpoint: "wss://<origin>/ws/cardgame-s1-json", binaryWebsocketEndpoint:
  "wss://<origin>/ws/cardgame-s1"}, {id:2, …-s2…}]` — **luôn đủ cả hai**, vì client nạp `servers[]` một lần lúc tải trang (F24).
- `gamehost` phục vụ thêm bốn đường `cardgame-s1`, `cardgame-s1-json`, `cardgame-s2`, `cardgame-s2-json`. Màu nào cũng nhận cả
  bốn; socket tới đường của slot được trả lời theo **một luật** (§5.9): slot của mình và cửa bàn đã mở ⇒ phục vụ; slot chưa quét
  xong ⇒ `LogIn` bị giữ chờ (tối đa 20 s); socket đi lạc ⇒ đóng 1012; slot được hỏi đã không còn tiến trình nào giữ và đã quét
  xong ⇒ trả lời để chỉ đường về danh sách bàn.
- Caddy: `handle /ws/cardgame-s1*` → `reverse_proxy gamehost-blue:8080 gamehost-green:8080` với `lb_policy first` (màu của slot
  đứng trước, màu kia là lối thoát khi màu của slot không còn); `-s2` ngược lại. [Hành vi `lb_policy first` khi container của
  upstream đầu đã dừng và tên không còn phân giải: **PHÉP THỬ S6**, rủi ro P6-R5.]

**Một người chơi đi thế nào.** Sảnh (socket `/ws/cardgame`, `serverId 0`, rơi vào màu nào cũng được) → bấm ô mức cược → `313` →
`ri{rid:<số bể>, sid:<slot đang phục vụ>, …}` → client đóng socket sảnh, mở `/ws/cardgame-s<sid>`, đăng nhập, gửi JoinRoom →
`[3,true,0,<rid thật>,""]` → `202`. Từ đó mọi lần nối lại quay về đúng URL của slot đó (F36). Rời bàn ⇒ client tự mở lại
`/ws/cardgame` (GPM:138-152 [KIỂM v2]). Sảnh không giữ gì của bàn: lệnh sảnh đọc "slot nào đang phục vụ" từ `game.card_host` (đệm
≤ 1 s), nên màu nào trả lời cũng ra cùng một `sid`.

**Trạng thái của một slot** (`game.card_host.state`): 0 dừng · 1 phục vụ (nhận bàn mới, ghế mới) · 2 nghỉ dần. Slot "sẵn sàng" khi
có tiến trình giữ nó (`incarnation`), nhịp tim mới (≤ 6 s), và **đã quét xong các lần chạy trước** (`ready_at` — một cột, không phải cờ trong tiến trình,
để lệnh sảnh và lệnh đổi slot nhìn thấy).

**Trình tự triển khai** (thay bước "SIGTERM màu cũ" của `gamehost.sh deploy`). Mọi quyết định của kịch bản đọc từ **DB**, không
từ tệp trạng thái: kịch bản chết ở đâu thì chạy lại là đi tiếp từ đó.

| Bước | Việc | Chạy lại sau khi kịch bản chết | Hỏng thì |
|---|---|---|---|
| 0 | Lấy khoá triển khai **và** khoá sao lưu (không chờ: sao lưu đang chạy ⇒ từ chối). Đọc `card_host`: có slot đang ở trạng thái 2 ⇒ đây là lần nối lại, nhảy tới bước 3 cho slot đó **trước** mọi việc khác | — | chưa đổi gì |
| 1 | Dựng màu nghỉ bằng image mới, chờ healthy **và** `ready_at` của slot đó có giá trị (khôi phục đã xong, §5.16); kiểm phiên bản theo container của nó. **Không bao giờ dựng lại một màu mà slot của nó chưa ở trạng thái 0** | màu đã chạy đúng image ⇒ bỏ qua | dừng màu mới; màu cũ không bị đụng |
| 2 | `worker tables-switch --to <slot mới>`: MỘT giao dịch — slot cũ `1 → 2` kèm `retire_by = clock_timestamp() + trần`, slot mới `0 → 1`; từ chối nếu slot mới chưa sẵn sàng | slot mới đã ở 1 ⇒ không làm gì | chưa đổi gì |
| 3 | Chờ slot cũ về 0: hỏi DB mỗi 2 s, chậm nhất = trần + 30 s. Màu cũ tự nghỉ dần (§5.16) dù kịch bản còn sống hay không | hỏi lại DB; còn 2 ⇒ chờ tiếp; đã 0 ⇒ bước 4 | màu mới chết trong lúc này ⇒ `tables-switch --to <slot cũ>` đưa màu cũ về 1 (nó còn sống và còn đủ bàn) |
| 4 | `docker stop` màu cũ ⇒ xả P4 như hôm nay (socket sảnh / minigame của nó đóng 1012 rải trong 10 s, quyền lái Tài Xỉu được trao); màu cũ ghi `incarnation = NULL` khi thoát sạch | màu cũ đã dừng ⇒ bỏ qua | như P4 |
| 5 | Kiểm phiên bản cuối (`verify-revision.sh` — chỉ chạy sau bước 4, khi còn một màu: hôm nay nó báo lỗi khi hai màu cùng chạy) | làm lại | như P4 |

- **Lần triển khai thứ hai trong lúc đang nghỉ dần:** kịch bản đầu còn sống thì lần hai đứng ở `flock`; kịch bản đầu đã chết thì
  lần hai thấy trạng thái 2 ở bước 0, **làm nốt** lần nghỉ đó (bước 3–4) rồi mới bắt đầu việc của mình. Luật ở bước 1 là chốt chặn:
  hôm nay tệp trạng thái đã ghi "màu mới phục vụ" trước khi màu cũ dừng (`gamehost.sh:182`), nên một lần chạy lại sẽ coi màu đang
  nghỉ dần là "màu nghỉ" và dựng lại nó — huỷ đúng những ván mà bước chờ đang bảo vệ.
- **Sửa gấp:** `gamehost.sh deploy --retire-now` (= `tables-switch … --limit 0`). Màu cũ huỷ-hoàn **mọi ván đang chơi** của nó ngay
  (lý do 2, câu chữ q), rồi sang bước 4. Người ra lệnh biết mình huỷ bao nhiêu ván: lệnh in số ván đang chơi và đòi gõ lại con
  số đó.
- **Trong lúc chờ (tới ~11 phút) mã CŨ còn làm gì:** lái Tài Xỉu (quyền lái chỉ được trao lúc `docker stop`), phục vụ socket sảnh
  và minigame rơi vào nó qua bí danh, trả lời lệnh sảnh. Hệ quả: (1) một bản sửa cho Tài Xỉu hay cho sảnh chỉ có hiệu lực hoàn
  toàn khi màu cũ thoát; (2) mọi thay đổi lược đồ hay khung dây phải theo "mở rộng trước, dùng sau" qua **hai** lần triển khai,
  như P4 §4.4 đã buộc cho bus — nay với cửa sổ 11 phút thay vì 1,5 phút. Rút ngắn (trao quyền lái Tài Xỉu ngay lúc đổi slot) là
  việc sau P6, ghi ở §10.
- **Đổi Caddyfile:** nạp lại là mọi socket bị đóng sau 5 phút (§2.2) — với bàn bài là mọi ghế vắng mặt 0,5–2,5 s rồi tự vào lại
  (ghế giữ, ván chơi tiếp). Vì thế: các đường theo slot được đưa lên trong một lần triển khai **riêng, trước** khi có bàn nào
  (game còn đóng); về sau kịch bản in cảnh báo khi Caddyfile đổi và đòi `--accept-socket-cut`.
- **Sao lưu và triển khai không chồng nhau:** bước 0 giữ khoá sao lưu suốt lần triển khai (nay dài tới ~11 phút); `backup.sh` gặp
  khoá thì thoát lỗi như hôm nay (`backup.sh:47`) và lịch chạy lại nó. Lý do: DDL của migrator xếp sau một `pg_dump` thì mọi câu
  lệnh xếp sau DDL đó (NHAT-KY:100-102).

**Người chơi thấy gì:**
- Đang giữa ván ở màu cũ: không thấy gì. Ván chơi hết, kết quả hiện đủ, rồi bàn đóng: mỗi ghế nhận
  `[4,true,0,0,0,"Máy chủ vừa được nâng cấp. Mời bạn chọn bàn để chơi tiếp."]` ⇒ client về danh sách bàn và hiện câu đó (F33;
  S8: đọc được 2,10–2,13 s); bấm ô mức cược là vào bàn ở màu mới. (Phương án "bàn tự theo sang màu mới" dựa trên F9 — S5 đạt:
  `cmd 100` có `lr` trỏ slot kia, gửi giữa bàn, làm client tự đóng socket, mở đường của slot kia, đăng nhập và JoinRoom — hai
  lần; bàn hiện lại lúc chờ và giữa ván. Làm sau.)
- Đang chờ ở một bàn của màu cũ: nhận khung đó ngay khi màu cũ thấy trạng thái 2.
- Đang ở sảnh hoặc danh sách bàn: không thấy gì.
- Ván vượt trần: bị huỷ, hoàn đủ, câu chữ riêng. Ván thường dài 1–2 phút. Ván dài nhất có thể khi mọi lượt đều chạy hết 21 s
  (ghế vắng **không** được rút ngắn đồng hồ — §5.10): bàn 2 ghế ~13 × 21 s ≈ 4,5 phút; bàn 4 ghế mà ba ghế cùng để hết giờ
  ≈ 13 × 3 × 21 s ≈ 14 phút — vượt trần 10 phút. Đó là một lối lạm dụng hẹp (P6-R17), không phải ván thường.

**Mở rộng về sau:** thêm slot 3, 4… là thêm `gamehost` chỉ làm máy chủ bàn (đường mở rộng (2) của KE-HOACH §2). Sổ ghế, ghép bàn
theo slot và rào đã đúng với N slot.

---

## 5. Thiết kế chi tiết

### 5.1 Khung và game — đường ranh

Hệ cũ cho thấy đường ranh **sai** trông thế nào: lớp bàn chung chỉ lo ghế và dây; cả vòng đời ván bị viết lại trong từng game —
và bốn bản chép đã trôi lệch nhau (hạn sẵn sàng có ở hai game, kiểm "người bấm bắt đầu có phải chủ bàn" có ở một game [AGENT]).
Bài học đó dời đường ranh của P6 về phía khung: mọi thứ không phải luật bài đều thuộc khung — và ngược lại, không thứ gì
của riêng TLMN được nằm trong khung. Hai interface dưới đây là **mối nối thứ hai, đã đóng băng ở P6.0c** (§9): tệp thật là
`backend/src/Platform.GameHost/Tables/Abstractions/TableGame.cs`, chú thích của nó là hợp đồng, và test kiến trúc
`FrozenSeamsTests` so nó từng token với bản liệt kê `FrozenSeams/TableGame.frozen.txt` — đổi một chữ ký là ĐỎ, phải qua lead.
Bản chép dưới đây rút gọn chú thích; lệch với tệp thì **tệp thắng**.

```csharp
// Platform.GameHost/Tables/Abstractions/TableGame.cs — everything a game implements. Nothing here knows cards, turns or tricks.
internal interface ITableGame
{
    int GameId { get; }                              // the client's gid: 1
    TableRules Rules { get; }                        // table sizes, stakes, minimum players, start policy, rules version, rake, result display
    IReadOnlySet<long> RoomCommands { get; }         // the room commands it owns: 253, 254
    long HoldFor(long stake, int dealt);             // the most ONE seat can lose in a round dealt to `dealt` seats
    string ParametersOf(DealRequest request);        // pure, draws nothing: what the round will be told; stored by the HOLD
    ITableRound Deal(DealRequest request, IRandomSource random);   // only after the hold has COMMITTED
}

/// What the frame hands a game at a deal: who is dealt in (seat AND player — a game's frames carry uids), the stake, and
/// whatever the game returned with its previous round at this table (null at the table's first): opaque to the frame.
internal readonly record struct DealtSeat(int Seat, long PlayerId);
internal sealed record DealRequest(ImmutableArray<DealtSeat> Seats, long Stake, object? Memory);
internal interface IRandomSource { int NextBelow(int exclusiveUpperBound); }   // the FRAME's: one cryptographic source for every game

/// ONE game in progress — an immutable value: a step returns the round that follows it, and the table swaps to it only
/// when the whole step succeeded. Begin, Handle and Elapsed are TOTAL: any seat, command, body and moment gives a step or
/// a refusal, never an exception.
internal interface ITableRound
{
    RoundStep Begin();                                          // what to tell first; may finish at once (an instant win)
    RoundStep Handle(int seat, long command, JsonObject body);  // a room command of a DEALT seat; anything wrong is a refusal
    RoundStep Elapsed(ClockToken token);                        // a clock it asked for ran out; a stale token changes nothing
    bool MayLeave(int seat);                                    // Tiến Lên: never while the seat is dealt in
    SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft);   // a DEALT seat's whole snapshot (202 re:1)
}

internal abstract record RoundStep
{
    public sealed record Refused(string Words) : RoundStep;     // nothing changed; the words go to the sender alone (cmd 1)
    public sealed record Unchanged : RoundStep;                 // nothing changed and nothing is said (a stale clock)
    public sealed record Moved(
        ITableRound Next,                       // the round after this step
        ImmutableArray<Narration> Tell,         // ALL a round says while it is played
        ClockRequest Clock,                     // Keep the running clock · None · For(a seat or the whole table, after, token)
        int? MachineMoveFor,                    // the step was the default move the round made for this seat
        RoundEnd? Finished) : RoundStep;
}

internal abstract record Narration
{
    public sealed record Public(TableFrame Frame) : Narration;                 // every seat and viewer, the same bytes
    public sealed record Private(SeatFrame Frame) : Narration;                 // the bound socket of Frame.Seat, nobody else
    public sealed record AllExcept(int Seat, TableFrame Frame) : Narration;    // everybody but that seat
}
internal abstract record TableFrame { public abstract JsonArray ToWire(); }
internal abstract record SeatFrame  { public abstract int Seat { get; } public abstract JsonArray ToWire(); }

/// A finished round: what each seat gains or loses — a NET per seat, of either sign WHOEVER the seat is, never below
/// −hold, Σ Net + Rake = 0 —, THE RAKE'S BASE as the game computed it (Collected: said, never derived from the nets;
/// 0 ≤ Collected ≤ (seats − 1) × hold; Rake ≤ ⌊Collected × rate / 10,000⌋), how long its result is shown, its record,
/// the memory the game wants back at this table's next deal, and the one frame the game builds AFTER the settlement
/// from the rows the settlement wrote (Tiến Lên: 252, which carries balances).
internal sealed record RoundEnd(ImmutableArray<SeatResult> Seats, long Collected, long Rake, TimeSpan ResultPhase, RoundRecord Record, object? Memory, IRoundResult Result);
internal readonly record struct SeatResult(int Seat, long Net, long RakePaid);
internal readonly record struct SeatPayout(int Seat, long Net, long BalanceAfter);
internal interface IRoundResult { TableFrame Tell(ImmutableArray<SeatPayout> settled); }
```

**Sáu chỗ bản đóng băng khác bản phác của v2 — mỗi chỗ do phép thử lắp (fit check) buộc phải đổi** (một game đồ chơi và một
bản phác TLMN trên luật thuần thật, chơi trọn ván qua hai interface — `TableGameFitTests`, không sửa dòng nào của `Games.TienLen`):

| # | Bản phác v2 | Bản đóng băng | Vì sao |
|---|---|---|---|
| 1 | `ITableRound.Parameters` (đọc từ ván) | `ITableGame.ParametersOf(DealRequest)` — hỏi **game**, trước khi chia | giao dịch giữ lưu `parameters` và `COMMIT` trước khi có lá nào (§5.6 "giữ trước, xáo sau"): chưa có ván nào để đọc |
| 2 | `DealRequest.Seats: int[]` | `DealtSeat(Seat, PlayerId)[]` | khung của game mang `uid` (`250.tP`, `lpi`, `251.fP.uid`) |
| 3 | mọi lời của ván nằm trong `RoundStep.Tell`; khung tự dựng `252` từ dòng ghế | `RoundEnd.Result.Tell(các dòng đã quyết toán)`; `Tell` của bước kết ván rỗng | `252` cần cả bài (của game) lẫn `m` — số dư do giao dịch quyết toán ghi (của kho); khung không biết hình khung của game |
| 4 | `Narration.Private(int Seat, SeatFrame)` | `Narration.Private(SeatFrame)`, `SeatFrame.Seat` | một tay bài và người nhận của nó không được là hai đối số có thể lệch nhau |
| 5 | `DealRequest.Shuffle: IShuffleSource` (kiểu của `Games.TienLen`) | `IRandomSource` của khung, đưa vào `Deal` | một nguồn ngẫu nhiên mật mã cho mọi game; khung không tham chiếu kiểu của một game |
| 6 | `SeatSnapshot ViewOf(seat)` + `TableSnapshot PublicView()` | `SeatFrame ViewOf(seat, TableSnapshot table, TimeSpan clockLeft)`; **không có** `PublicView` | game trả nguyên khung `202` của MỘT ghế, dựng trên ảnh chụp trơn của khung và phần đồng hồ còn lại; người ngồi xem nhận ảnh chụp trơn **của khung**, game không có tiếng nói ở đó ⇒ game không thể làm lộ gì cho người xem |

`RoundStep` là một hợp (ba ca) thay cho một record có các ô để trống: lời từ chối, "không gì đổi", và một bước đã đi là ba
giá trị khác kiểu, trình biên dịch buộc xét đủ.

**Mối nối thứ nhất — hợp đồng của kho** (`backend/src/Platform.Infrastructure/Tables/TableStoreContract.cs`, §5.6, §5.8,
§5.16) là **ba interface, chia theo AI ĐƯỢC CHỜ chúng** — để luật "ván đang chơi chỉ chờ giữ và quyết toán của chính nó"
(§4.2) thành chuyện actor được trao interface nào:

| Interface | Ai gọi, được chờ gì | Gồm |
|---|---|---|
| `ITableMoney` | **actor bàn**, ngay trong lượt | `DrawRoundIdsAsync`, `HoldAsync`, `SettleAsync`, `VoidAsync`, `QuarantineAsync` |
| `ISeatRegistry` | vòng VIỆC của socket (thêm ghế: DB trước) và `RegistryWriter` (bớt ghế: bộ nhớ trước) — **không bao giờ actor** | `OpenTableAsync`, `SeatAsync`, `EndSeatAsync`, `CloseTableAsync`, `RecordReportAsync`, `ReadStandingAsync`, `MarkNoticesShownAsync`, `ReadPoolsAsync` |
| `ITableSlots` | `TableHost`: khởi động, nhịp tim, nghỉ dần; `worker` (bộ gặt); và ai cần biết slot nào phục vụ | `ClaimAsync`, `SweepEarlierEpochsAsync`, **`SweepRoundsInDoubtAsync`** (bộ gỡ ván "còn ngờ" — §5.2, §5.16), `MarkSweptAsync`, `BeatAsync`, `MarkStoppedAsync`, `ReleaseAsync`, `ReadServingAsync` |

Mọi kết cục là một **giá trị**, không phải ngoại lệ. Một giao dịch sổ cái của ván trả `MoneyOutcome` sáu ca, không ca nào
được gộp: `Applied(…, Replayed)` · `Refused(lý do có tên)` · `Invalid` (phanh, bất biến — xuống một nấc: quyết toán sai thì
huỷ, huỷ sai thì cách ly) · `Unknown(Cause)` — mang đúng nguyên nhân "không rõ" của sổ cái (`UnknownOutcomeCause`) — và
`Unavailable` (gửi lại **cùng khoá**, hai giá trị riêng) · `Conflict` (khoá đã áp cho một ý định khác: lỗi mã, bàn đóng,
không bù trừ, **không huỷ** — ván thành "còn ngờ", §5.2). Câu lệnh không chuyển tiền trả `StoreAnswer<T>` (`Done` /
`Unavailable`). Thứ còn ném là lỗi mã.

**Sửa đổi 2 của các mối nối — 2026-10-10, lead quyết, sau vòng soát thứ nhất của lõi khung (bảy điểm) và vòng soát tiền
chặt (điểm thứ tám).** Chưa luồng nào dựng trên các mối nối lúc đó; ba bản liệt kê đóng băng đổi cùng commit với tệp của
chúng (`251665f`, `10a50af`), và từ đó các mối nối **đóng băng lại**:

| # | Đổi gì | Chữ ký | Vì sao |
|---|---|---|---|
| 1 | **Một lần ngồi là một DÒNG ghế** | `Seating.Seated(long SeatRowId)`; `SeatRow(long Id, SeatKey Key, …)`; `EndSeatAsync(long seatRowId, …)`; `IRegistryWrites.SeatEnded(long seatRowId)` | khoá `(bàn, ghế, người)` không phân biệt được hai lần ngồi của cùng một người vào cùng một ghế: một lệnh gỡ tới muộn sẽ kết thúc dòng của lần ngồi **mới** (FC-2). `SeatKey` chỉ còn nói "ngồi ở đâu" |
| 2 | Lý do huỷ thứ sáu | `VoidReason.NotDealt = 6` | ván đã giữ tiền mà **chưa chia lá nào** thì huỷ với lý do riêng (§5.10): không phải sự cố, không phải nâng cấp |
| 3 | **Bộ gỡ ván "còn ngờ"** | `ITableSlots.SweepRoundsInDoubtAsync(TimeSpan closedFor, string voidedNotice, string quarantinedNotice, …)` → `DoubtSweep(RoundsVoided, RoundsQuarantined, RoundsLeft)` | một ván mà bàn của nó đã đóng trong khi ván còn `playing` không có ai để gỡ cho tới lần khởi động kế của slot (FM-1) — §5.2 |
| 4 | Lời của `HoldAsync` | (chú thích hợp đồng) **khoá được chiếm trước mọi phép kiểm**; lần gửi lại được nhận ra trước các phép kiểm của chính lần giữ; trong lúc một lần thử trước còn có thể `COMMIT`, lần thử sau trả `Unknown` — không bao giờ một lời từ chối. **Lô sửa thứ hai (FM2-3) thêm, vẫn chỉ là lời: LỜI TỪ CHỐI ĐƯỢC NHỚ THEO KHOÁ** — lần giữ bị từ chối `COMMIT` số phận của mã ván (không tiền, không ván, mã đã tiêu), nên mọi lần thử của khoá đó, tới lúc nào cũng vậy, trả đúng lời từ chối ấy; `Refused` nói "không tiền, không ai bị trừ, không ván", không còn nói "không ghi gì" | bàn coi "từ chối" là "mã ván này không giữ gì và sẽ không bao giờ giữ" và về **chờ**, dòng bàn còn mở — nơi bộ gỡ không nhìn; một lần giữ `COMMIT` sau câu trả lời đó là tiền giữ không ai nhả. Chiếm khoá trong giao dịch rồi `ROLLBACK` không giữ được lời hứa này: lần thử mà host đã bỏ trên một kết nối vẫn được DB chạy khi nó tới |
| 5 | `Unknown` mang nguyên nhân | `MoneyOutcome.Unknown(UnknownOutcomeCause Cause)` (thay `bool CommitSent`) | thành viên `CommitSent` của sổ cái không còn (vòng soát P5 r3); bàn làm như nhau với mọi nguyên nhân, dòng log nói nguyên nhân nào |
| 6 | Trang còn sống không | `ISeatWatch.SinceLastPing` (`TimeSpan`; `MaxValue` khi watch đã chết) | luật "còn sống" của §5.10 đếm **ping**, không đếm khung bất kỳ (S2: tab ẩn không ping mà vẫn trả lời `202` bằng `cmd 5`) |
| 7 | Giữ LogIn lúc slot đang khôi phục | `SlotPathAnswer.HoldLogIn = 4`; `CloseForNow` thu hẹp thành "slot **khác** mà một tiến trình đang giữ" | §5.9, §5.16: giữ `[1,…]` tới 8 s là câu trả lời của **chính** slot đang khôi phục |
| 8 | **Gốc tính phế đi cùng quyết toán** | `RoundEnd(Seats, long Collected, Rake, …)`; `SettleRequest(Host, RoundId, Seats, long Collected, Rake, …)`; phanh của quyết toán thêm: `0 ≤ Collected ≤ (số ghế − 1) × hold`, `Rake = Σ phế của các ghế`, `0 ≤ Rake ≤ ⌊Collected × phế / 10.000⌋` (mức phế của **chính ván đó**, lần giữ đã ghi) | với tiền chặt, số ròng không nói được gốc tính phế (§5.6): ghế về nhất có thể âm, và tổng phần âm không phải thứ phế được tính trên. Kho mà phải **suy ra** `collected` thì hoặc từ chối một ván thắng hợp lệ, hoặc ghi sai. Không có nó, kho chỉ kiểm được "phế không âm" |

Cùng sửa đổi 2, bốn câu **chú thích** của mối nối thứ ba nói điều lõi khung cần ở cổng (§5.9 "Cổng nợ lõi khung điều gì").

Interface không mang hình TLMN ở những chỗ game khác sẽ cần: đồng hồ là `Keep` / `None` / `For(ghế hoặc cả bàn)` — khung biết
đồng hồ của **ghế nào** để áp chính sách vắng mặt mà không cần biết "lượt"; lời kể có `AllExcept` (Phỏm: bốc bài là một khung có
lá cho người bốc, một khung không lá cho phần còn lại — `AlonePhomMessageManager.ts:137-141` [KIỂM v2]); tiền giữ nhận số ghế
được chia (luật thuần TLMN vốn đã nhận `players`: `LightBombsRules.Prices.MaximumLoss(stake, players)`); độ dài pha kết quả đi cùng kết quả (ăn trắng của chính
TLMN đã dài hơn 4,5 s); "ván đầu của bàn" là bộ nhớ mờ của game, không phải một ô của khung; và được rời hay không là game trả
lời theo ghế.

| Trách nhiệm | Khung (`Platform.GameHost/Tables/`, `Platform.Infrastructure/Tables/`, `Platform.Protocol/Tables/`) | Game TLMN (`Games.TienLen` + `Platform.GameHost/Games/TienLen/` + `Platform.Protocol/TienLen/`) |
|---|---|---|
| Cổng: loại khung 3 / 4 / 5, gắn socket–ghế, định tuyến theo phòng | `RoomBinding`, `SeatWatch`, `RoomCommands`, phần mới của `SocketSession` | khai `RoomCommands = {253, 254}` |
| Sảnh: `300` / `313` / `308` / `307` / `303`, `lr` trong `cmd 100`, ghép bàn | `TableLobbyCommands`, `TableDirectory`, sổ ghế | khai mức cược và số ghế được phục vụ |
| Ghế, chủ bàn, sẵn sàng, bắt đầu, pha, chính sách vắng / chưa sẵn sàng | `TableActor` | `Rules.StartPolicy = OwnerStarts` (dữ liệu) |
| Đồng hồ | `TableClock` (hạn → thông điệp), tôn trọng `ClockRequest` | xin đồng hồ lượt 20 s cho ghế tới lượt; quyết định hết giờ nghĩa là gì (`Round.TimeoutMove`) |
| Tiền: giữ, quyết toán, huỷ-hoàn, cách ly, khoá, rào, đối soát | `CardTableStore` — cài `ITableMoney` / `ISeatRegistry` / `ITableSlots` (qua `PostWithinLockedAsync`), `TableReaper`, các phép đối soát | `HoldFor = LightBombsRules.Prices.MaximumLoss`; `ParametersOf`; `RoundEnd` (số ròng từng ghế, phế theo ghế, **gốc tính phế**) từ `CardCountSettlement.Settle` (`RoundSettlement.Seats`, `.Collected`, `.Rake`); khung kết quả qua `RoundEnd.Result` |
| Lá úp | ba loại lời, `SeatFrame` tự mang ghế của nó, `SeatWatch` theo lần gắn, phép so người nhận ở chặng cuối, hai bộ soi; người ngồi xem chỉ nhận ảnh chụp trơn của khung | `RoundView` (góc nhìn một ghế), ánh xạ sự kiện → khung |
| Thân lệnh của người chơi | đọc phong bì; bắt mọi ngoại lệ của `Handle` thành thất bại của lệnh | đọc `cs` bằng hàm toàn phần (mảng 1–13 số nguyên 0…51; mọi thứ khác là từ chối) |
| Khung dùng chung của TLMN và Sâm | `202`, `200`, `203`, `5`, `102`, `106`, `1`, `[3]`, `[4]` | phần riêng trong `202` (`rmT`, `ldc`, `pS`, `rmC`, `cs`), và `250` / `251` / `252` |
| Luật | — | `Deal`, `Round`, `CardCountSettlement` + `LightBombsRules` (trước 2026-12-12: `Settlement`), `InstantWins` (đã có, P6.1) |
| Chat trong bàn, "Báo quây" | `TableActor`, `game.card_report` | — |
| Nghỉ dần, khôi phục, xả, lệnh vận hành | `TableHost`, `worker tables-*` | — |
| Công tắc "không chia ván mới" | **không của khung**: `game.game_switch` + lệnh `worker game-switch`, dùng chung với game #1; khung chỉ đọc (lần giữ kiểm nó trong giao dịch — `HoldRefusal.GameClosed`) | — |

**Khung này cài mô hình tiền nào, và game sau dùng lại được gì.** P6 cài đúng **một** mô hình: **giữ-theo-ván** — mỗi ván giữ ở
từng ghế số tiền thua tối đa, kết ván trả hết về, giữa hai ván ví bàn bằng 0. Bảng dưới trả lời câu "game sau chỉ việc viết
luật?"; cột game đọc từ bảng mã lệnh và lớp màn bàn của client (F40), **chưa** phải trinh sát đầy đủ — trinh sát là việc đầu của
từng game.

| Nhóm game (theo chính client) | Dùng lại nguyên | Game phải viết | Khung phải thêm |
|---|---|---|---|
| **Sâm** (gid 2) — cùng nhóm TLMN | cổng, sảnh, sổ ghế, vòng đời ván, giữ-theo-ván, quyết toán / huỷ / cách ly, nối lại, đối soát, triển khai, vận hành | luật; lệnh 700–706 và khung riêng; cửa sổ "báo sâm" (lệnh từ mọi ghế dưới một đồng hồ chung — interface đã chừa); chứng minh hoá đơn tối đa của Sâm (phụ thuộc số ghế — đã chừa) | bàn 5 ghế (lược đồ cho tới 9); không gì khác được biết tới lúc này |
| **Phỏm** (8), **Mậu Binh** (4) | như trên, **trừ** cách bắt đầu ván | luật, lệnh, khung riêng. Phỏm: bốc bài (`AllExcept`), nhiều lệnh một lượt, người thắng ván trước (`Memory`). Binh: mọi ghế nộp bài cùng lúc, nhiều người thắng (véc-tơ `SeatResult`), kết quả dài ngắn theo ván | **cách bắt đầu ván thứ hai**, của họ `BaseBettingGame`: mời sẵn sàng `204`, đếm ngược do server phát, chủ bàn bắt đầu bằng `698` (lệnh của khung — nhiều game dùng chung); ảnh chụp `202` và dòng ghế của họ này **chưa trinh sát** |
| **Liêng** (5), **Poker** (6), **Xì Tố** (7) | cổng, sảnh, sổ ghế, actor, đồng hồ, lá úp, nối lại, triển khai, vận hành | luật, nồi phụ, lệnh, khung | **mô hình tiền thứ hai — mua chip vào bàn:** đặt phòng, mua vào (`699`), nạp thêm, trả chip khi rời. Tiền ở ghế sống qua nhiều ván ⇒ `hold NOT NULL`, `net ≥ −hold` và "không ván sống ⇒ ví bàn = 0" **không còn đúng** ⇒ giao dịch, phanh, đối soát và khôi phục riêng: một bản thiết kế và một vòng soát đường tiền nữa. Bài học hệ cũ đã ghi sẵn (§3.1): client không có lệnh rút chip; nối lại không được mua lần hai; quét chip kẹt lúc khởi động |
| **Blackjack** (13) | cổng, sảnh, sổ ghế | gần như mọi thứ | **ngoài mô hình**: nhà cái là một bên (`Σ net + rake = 0` trên các ghế là sai), cược trước khi chia, tiền đi nhiều lần một ván, cược phụ vào ghế người khác |

Ba Cây không có bundle trong client này; Chắn, Xì Hoàng Gia, Poker AOF nằm ở các bundle `cc30-*` — theo phản biện là một chồng
giao thức khác (chưa kiểm).

**Hiện vật chứng minh khung không mang hình TLMN:** khung được viết và test với một **game đồ chơi** ("lá cao thắng": mỗi ghế
một lá, ai cao hơn ăn một mức cược — khoảng 40 dòng, chỉ nằm trong project test) **trước** khi TLMN cắm vào; một game đồ chơi thứ
hai dùng **trùng số lệnh** với cái đầu để kiểm định tuyến (V16), và nó cố ý khác hình TLMN ở sáu chỗ (đồng hồ
cả bàn, lệnh giữ đồng hồ, `AllExcept`, tiền giữ theo số ghế, pha kết quả đổi theo ván, bộ nhớ bàn). TLMN là game thứ ba dùng khung.

### 5.2 Actor bàn — mô hình đồng thời

**Một bàn = một `TableActor` = một vòng đọc hai làn thư.** Chỉ vòng đó chạm trạng thái bàn; nó đọc hết làn nội bộ trước.

| Thông điệp | Ai gửi | Làn | Ghi chú |
|---|---|---|---|
| `ClockDue(token)` | `TableClock` | **nội bộ** | token cũ thì bỏ |
| `Detached(binding)` | vòng VIỆC của socket: socket kết thúc, zone `Simms` đăng xuất, bị đá | **nội bộ** | gọi tên **lần gắn**, không phải socket: tin tới muộn không gỡ nhầm lần gắn mới. Ghế **giữ nguyên** |
| `Retire` / `Stop` / `CloseRequested` | `TableHost` | **nội bộ** | nghỉ dần / xả / người vận hành đóng bàn |
| `Reserve(player)` → trả lời | vòng VIỆC (khung `[3]`, ghế mới) | người chơi | actor trả lời ngay một chỗ giữ trước có hạn 5 s (hạn là một `ClockDue`); §5.8 |
| `Confirm(reservation, socket)` / `Rejoin(player, socket)` → trả lời | vòng VIỆC | người chơi | người gửi **chờ** kết quả (có hạn 5 s); quá hạn: `Confirm` của một JoinRoom mang số bể ⇒ câu d; `Rejoin` ⇒ đóng socket 1012 |
| `Leave(socket)` → trả lời | vòng VIỆC (khung `[4]`) | người chơi | người gửi chờ (hạn 5 s); quá hạn ⇒ đóng socket 1012, không bao giờ một lời từ chối khác câu k |
| `RoomCommand(binding, cmd, body)` | vòng VIỆC (khung `[5]`) | người chơi | bắn-rồi-quên: câu trả lời (nếu có) tới qua `SeatWatch` |
| `BalanceSeen(player, PlayerBalances)` | bus `player.balance` (qua `TableDirectory`) | người chơi | chỉ để hiện; mất thì thôi |

- **Làn nội bộ không có trần và không bao giờ bị bỏ.** Nó tự có giới hạn: mỗi bàn chỉ có vài đồng hồ đang chờ, mỗi lần gắn một
  `Detached`, mỗi host một `Retire` / `Stop`. Một `ClockDue` bị bỏ là một lượt không bao giờ hết; một `Detached` bị bỏ là một ghế
  không bao giờ vắng; một `Retire` bị bỏ là một host không bao giờ nghỉ xong.
- **Làn người chơi có trần 256.** Đầy (một client làm ngập) thì cái giá rơi vào **đúng người gửi**, không bao giờ vào bàn:
  `RoomCommand` bị bỏ và đếm; một JoinRoom mang **số bể** (trang đang ở danh sách bàn) nhận lời từ chối "hệ thống bận" (câu d;
  chỗ giữ trước tự hết hạn bằng đồng hồ nội bộ, không rò); một JoinRoom mang **`rid` thật** (vào lại) và một LeaveRoom thì
  **socket của người gửi bị đóng 1012** — không bao giờ `[3,false]`, không bao giờ `[4,false,…,"bận"]`: ở cảnh bàn client
  không đọc `[3,…]` (BFS:158-160), và mọi `[4,false,…]` khác đúng câu k làm nó **rời** trong khi ghế còn (TLFS:540); đóng
  thì nó nối lại và `cmd 100` nói thật (lead quyết 2026-10-10 — HOP-DONG-TIEN-LEN phụ lục A dòng 4, 9). Trước làn là ngân
  sách theo **người chơi** (`PlayerBudgets`, đã có trên `main`): nước đi 4 lần liền rồi 2/s; `cmd 5` 3 rồi 1/s; chat 3 rồi
  1 / 2 s; `106` 1 / 60 s; JoinRoom 5 rồi 1/s; LeaveRoom 3 rồi 1/s.

**Pha của bàn** (trong RAM):

```
Waiting ──(chủ bàn bắt đầu; đủ điều kiện)──▶ Dealing ──(tiền giữ đã COMMIT; rồi mới xáo bài)──▶ Playing ──(luật báo hết ván)──▶ Settling
   ▲                                            │ (một ghế bị từ chối / DB từ chối: không ai bị trừ)                              │ (quyết toán đã COMMIT)
   │                                            ▼                                                                                  ▼
   └────────────(hết pha kết quả)────────────── Showing ◀──────────────────────────────────────────────────────────────────── gửi 252
 bất kỳ pha nào ──(bàn trống / nghỉ dần / lệnh đóng bàn / lỗi bàn)──▶ Closed
```

- **Chờ sổ cái ngay trong lượt** chỉ ở `Dealing` và `Settling`. Trong lúc chờ, thông điệp khác xếp trong hai làn; pha bảo đảm
  không nước đi nào hợp lệ lúc đó. Kết quả "không rõ" ⇒ gửi lại **cùng khoá** trong chính lượt đó, nghỉ có độ lệch ngẫu nhiên
  (`RetryJitter`), tới khi rõ (quy tắc 10) — bàn đứng ở pha đó chừng nào DB còn sập, đồng hồ lượt không chạy.
- **Xét nước và kể là một lượt, không có `await` ở giữa, và trạng thái chỉ được thay khi cả bước đã thành công:**
  `step = round.Handle(…)` (thuần, trên giá trị bất biến) → xếp từng lời kể vào `SeatWatch` của các lần gắn theo đúng thứ tự →
  `round = step.Next` → đặt đồng hồ theo `step.Clock`. Không thông điệp nào chen được giữa "trạng thái đổi" và "khung vào hàng".
- **Lệnh của người chơi không thể kết thúc ván.** Ba lớp:
  1. *Kiểm trước:* khung chỉ đưa cho `Handle` lệnh của một ghế **được chia** ván đang chạy, từ đúng lần gắn hiện tại của ghế đó;
     lệnh của người ngồi xem, của ghế vào giữa ván, của socket không gắn không bao giờ tới luật (bốn chỗ luật thuần còn ném được,
     §2.2, đều nằm sau lớp này).
  2. *Toàn phần:* `Handle` trả lời từ chối cho mọi thân khung sai — `cs` là chuỗi, số thực, mảng lồng, 2^40, thiếu, thừa.
  3. *Lưới cuối:* một ngoại lệ ném ra từ `Handle` (hay từ bước dựng khung của nó) là **thất bại của lệnh đó**: `round` chưa bị
     thay; người gửi nhận `cmd 1` "Hệ thống đang bận, vui lòng thử lại."; đếm `tables.command.faults`, một dòng Error **không**
     mang thông điệp ngoại lệ lẫn thân khung (§5.4), có cảnh báo. Ván chơi tiếp; ghế đó không gửi lại được thì hết giờ, máy đánh hộ.
- **Lỗi bàn** chỉ là ngoại lệ **không có đầu vào người chơi nào phía sau**: trong `Begin`, `Elapsed`, hay trong mã vòng đời của
  chính khung. Bàn đó — và chỉ bàn đó — đóng **một lần**: ván đang sống thì huỷ-hoàn (lý do 3; không huỷ được thì cách ly, §5.6)
  — **trừ khi ván đang "còn ngờ"** (dưới): ván đó không bao giờ bị bàn huỷ. Không thử lại vòng.
- **Câu chữ lúc bàn đóng đi theo ĐIỀU ĐÃ THẬT SỰ XẢY RA với ván, và chỉ tới ghế mà nó nói về** (vòng soát FM-3, FM-5):
  "đã hoàn" **chỉ** khi một lần huỷ đã `COMMIT` (của bàn này, hay bàn hỏi ra là ai đó đã huỷ); "kết quả ván vừa rồi đã được
  ghi nhận" khi ván đã quyết toán (lỗi rơi vào lúc gửi `252`, trong pha kết quả, hay lần huỷ hỏi ra là ván đã quyết toán);
  "đang được kiểm tra" khi ván bị cách ly **hoặc còn ngờ**. Ghế **của ván** đọc câu của ván; ghế chỉ ngồi xem, và bàn đóng
  khi không có ván, đọc câu của bàn — câu đó không nói gì về tiền chưa từng bị giữ (câu y, §12).
- **Khung tới người chơi đi qua vòng VIỆC của socket** (như đẩy số dư P4.4 và khung kể P5): mỗi **lần gắn** một `SeatWatch`
  (§5.9) giữ tối đa 64 khung chờ. Nhờ đi chung vòng VIỆC, `[3,true,…]` luôn đứng trước `202`.
- **Ghế tụt lại** (hàng 64 khung đầy, hoặc không xếp được lượt vào hàng VIỆC): **đóng socket của ghế đó** (1012). Client tự nối
  lại và nhận ảnh chụp qua đường nối lại chuẩn (F8) — đường đồng bộ duy nhất đã được chứng minh của client này. Không khung nào
  của bàn bị bỏ lặng.
- **Giám sát theo host:** `TableHost` giữ tác vụ của mọi actor; một vòng kết thúc mà bàn chưa `Closed` là lỗi bàn — và
  thư mục bàn **giao ngay cho bộ ghi sổ ghế** thứ bàn đó còn giữ (các dòng ghế nó công bố lần cuối, rồi dòng bàn), **trước**
  khi đếm hay ghi log: ván nó bỏ lại thành `playing` dưới một bàn đã **đóng**, đúng chỗ bộ gỡ ván còn ngờ nhìn, và được gỡ
  sau khoảng chờ — không cần khởi động lại host (FM2-2; trước đó dòng bàn còn mở tới lần khởi động kế). Vòng
  `TableClock` **bắt lỗi theo từng bàn** (một bàn có hạn hỏng không lấy mất đồng hồ của các bàn khác; bàn đó nhận lỗi bàn); chỉ
  khi chính vòng lặp chết — cùng vòng nhịp tim, vòng `RegistryWriter` — thì `BackgroundLoops.SuperviseAsync` mới dừng host (đường
  khôi phục §5.16): không có trạng thái "host phục vụ socket mà bàn không còn đồng hồ" (bài học D-4, N-10 của vòng soát P5).

**Ván "còn ngờ" (in doubt) — bàn không huỷ, bộ gỡ gỡ.** Một lần **giữ**, **quyết toán** hay **huỷ** của ván đã được gửi đi
mà không ai biết nó ra sao: lời gọi **ném** sau khi gửi, hoặc trả `Conflict` (khoá đã áp cho một ý định khác), hoặc — với
lần giữ — trả "đã áp, là gửi lại" **ngay ở lần thử đầu** (mã ván đã từng được dùng: chuỗi mã bị đặt lùi sau một lần phục
hồi), hoặc — với quyết toán và huỷ — trả "không có ván đó" cho một ván mà lần giữ đã trả "đã áp". (`Unknown` /
`Unavailable` **không** phải "còn ngờ": chúng được gửi lại cùng khoá tới khi rõ, bàn đứng chờ.) Với một ván như vậy:

- **Bàn không huỷ nó, không cách ly nó, không thử gì thêm trên nó** — ván có thể đã quyết toán; lần giữ có thể còn `COMMIT`.
  Bàn **đóng**, ghế của ván đọc "Ván vừa rồi đang được kiểm tra…" (không ai đọc "đã hoàn"), dòng ghế được trả, dòng bàn đóng.
- Ván ở lại `playing` **dưới một bàn đã đóng** — đúng một trạng thái mà không đường thường nào tạo ra (bàn chỉ ghi "đóng" sau
  khi ván của nó đã có kết cục) — và đó là thứ **bộ gỡ ván còn ngờ** tìm: `ITableSlots.SweepRoundsInDoubtAsync(closedFor, …)`
  huỷ-hoàn (lý do 3, kèm thông báo cho **mọi** ghế của ván, cả ghế không còn socket) mọi ván `playing` mà dòng bàn của nó đã
  đóng **ít nhất `closedFor`**; ván đã quyết toán thì nó không thấy (không còn `playing`); lần huỷ bị phanh từ chối ⇒ cách
  ly. **Vì sao điều kiện là chính xác:** "ván còn `playing`" + "bàn đã đóng" chỉ cùng đúng khi bàn đã bỏ ván lại; **vì sao
  phải chờ:** một quyết toán hay một lần giữ đang bay còn có thể `COMMIT` — khoảng chờ (con số của người gọi: hạn câu lệnh
  của các lời gọi tiền cộng một khoảng dư; P6.2a và P6.6 chốt) cho nó kịp tới; quyết toán và huỷ loại nhau qua trạng thái của
  ván nên không bao giờ có cả hai, và một lần giữ `COMMIT` muộn vẫn có dòng ván để được tìm thấy. Ai chạy: vòng của
  `TableReaper` trong `worker` (§5.16) — **không cần khởi động lại host**; người vận hành cũng gỡ được bằng tay
  (`tables-void --round`).
- **Một lần, một dòng, có cảnh báo:** lúc bàn đóng với ván còn ngờ, đúng một lần đếm `tables.rounds{outcome="in doubt"}` và
  một dòng Error mang **mã bàn và mã ván** ("… is IN DOUBT …"); cả hai là **cảnh báo** (§5.17) — tới khi bộ gỡ dọn xong,
  phép đối soát `TableStackMatchesLiveHold` vẫn khớp (ván còn `playing`, ví bàn còn đúng tiền giữ).
- **Nó đứng ở đâu trong sáu dòng dưới:** "còn ngờ" **không** phải kết cục thứ bảy của tiền. Nó là *bàn đã đóng, còn ván thì
  trao lại*; ván đó rồi sẽ kết thúc bằng đúng một trong các kết cục đã có — đã quyết toán (thì kết quả đứng), huỷ-hoàn lý do 3
  (dòng 3), hoặc cách ly (dòng 6) — chỉ là **người khác** đưa nó tới đó, chậm hơn một khoảng chờ.

| Gốc | Sự thật trong sổ | Ở bàn, ngay lúc đó | Sau bộ gỡ |
|---|---|---|---|
| quyết toán ném | chưa áp | bàn đóng; ghế có socket đọc "đang được kiểm tra", ghế không có socket chưa đọc gì; ván `playing`, ví bàn = tiền giữ; **không** lần huỷ nào | huỷ-hoàn lý do 3: ví bàn 0, ví chính như trước ván, **mỗi ghế một thông báo** "đã hoàn" |
| quyết toán ném | đã áp | như trên ở màn hình; ván `settled`, tiền đã đi đúng | không thấy gì để làm; **không ai** đọc "đã hoàn" |
| quyết toán `Conflict` | chưa áp gì cho ván | như dòng 1; dòng Error nêu mã giao dịch sổ cái đang giữ khoá | huỷ-hoàn |
| quyết toán `Conflict` | ván đã quyết toán bằng số khác | như dòng 2 | không làm gì; ván vẫn `settled` |
| giữ ném sau khi gửi | đã áp (chưa ai được chia) | bàn đóng, "đang được kiểm tra"; ván `playing`, ví bàn = tiền giữ | huỷ-hoàn: ví bàn 0 |
| giữ ném sau khi gửi / giữ `Conflict` | chưa áp | bàn đóng, "đang được kiểm tra" (bàn không thể biết là chưa áp); **không có ván**, không đồng nào bị giữ | không có gì để gỡ |
| huỷ ném (bàn đang đóng trên một ván) | chưa áp | bàn đóng, "đang được kiểm tra"; ván `playing` | huỷ-hoàn, mỗi ghế một thông báo |
| huỷ ném | đã áp | như trên ở màn hình; ván `voided`, tiền đã về, thông báo đã được lần huỷ đó ghi | không làm lần hai; mỗi ghế vẫn đúng **một** thông báo |

**Sáu thứ kết thúc một ván mà không có kết quả — và ai gây ra được:**

| # | Điều gì | Ván thành | Ai gây ra được | Người chơi gây ra được không |
|---|---|---|---|---|
| 1 | Host chết (`kill -9`, OOM, máy khởi động lại) | huỷ-hoàn, lý do 1 | hạ tầng; người vận hành; một lỗi làm chết tiến trình | Không qua bàn: lệnh của người chơi không thoát được khỏi lượt xử nó (V31). Một lỗi làm chết host từ xa là lỗi đường tiền |
| 2 | Quá trần nghỉ dần lúc triển khai | huỷ-hoàn, lý do 2 | người vận hành (triển khai, `--retire-now`) | Gián tiếp và hẹp: ba ghế cùng câu giờ ở bàn 4 **đúng lúc** đang triển khai (P6-R17) |
| 3 | Lỗi bàn — và ván "còn ngờ" mà bộ gỡ thấy là chưa quyết toán | huỷ-hoàn, lý do 3 | chỉ một lỗi của mã ở đường không có đầu vào người chơi; một lời gọi sổ cái ném sau khi gửi | Không — điều V31 phải chứng minh |
| 4 | Dừng hẳn khi còn ván (`SIGTERM`; host tự dừng vì một vòng nền chết) | huỷ-hoàn, lý do 4 | người vận hành; lỗi của vòng nền | Không |
| 5 | Người vận hành đóng bàn / huỷ ván bằng lệnh | huỷ-hoàn, lý do 5 | người vận hành | Không |
| 6 | Ván không quyết toán được **và** không huỷ được | **cách ly** — tiền đứng yên, chưa hoàn | một lỗi đường tiền hoặc một lần chỉnh tay sai | Không: ghế có ví bàn khác 0 không được vào ván (§5.6) |

Ngoài sáu dòng này không có đường nào: quyết toán thất bại vì DB thì gửi lại cùng khoá tới khi rõ; nước sai là lời từ chối.
Một **ván đã giữ tiền mà chưa chia lá nào** (có ghế mất người đứng sau trong lúc lần giữ đang bay — §5.10) được huỷ-hoàn với
**lý do 6** và bàn chờ tiếp: không ai đã thấy một lá bài, nên nó không nằm trong bảng "ván kết thúc không có kết quả".

### 5.3 Đồng hồ

- **`TableClock`**: một hàng ưu tiên `(hạn, bàn, token)` và MỘT vòng: `await Task.Delay(tới hạn gần nhất, TimeProvider, stop)`
  rồi gửi `ClockDue(token)` vào làn nội bộ của bàn. Không `Timer`, không `CancellationTokenSource(delay)` có callback: thứ duy nhất
  chạy khi tới hạn là một lần ghi vào channel không trần (không thể thất bại vì đầy), trong vòng được giám sát, bắt lỗi theo từng
  bàn (luật P4 §4.5.4).
- Hạn tính bằng **đồng hồ đơn điệu của tiến trình** (`TimeProvider.GetTimestamp`). Hệ quả: tiến trình bị treo 7 s thì lượt đang
  chạy dài thêm 7 s cho mọi bàn như nhau — không ai bị xử thua vì đồng hồ tường nhảy.
- Bàn tới hạn rải tự nhiên (mỗi bàn một nhịp riêng) ⇒ không có cụm kiểu "mỗi giây phát cho 10.000 zone" của V16 lượt 1. Không
  có vòng nào duyệt mọi bàn theo nhịp.
- **Con số (kỹ thuật):** lượt = 20.000 ms (thanh của client, F17) + **1.000 ms lề** — server luôn hành động SAU khi thanh của
  client cạn. Lượt đầu sau `250`: cộng **2.500 ms** cho hoạt ảnh chia (S2: thanh lượt đầu chạy 1,94–1,97 s sau khi `250` được gửi;
  2,00–2,08 s khi trang chỉ còn 16–25 khung hình/giây ⇒ còn dư ≥ 0,4 s; lead chốt giữ 2.500 ms). Ghế đang trong **quãng im lặng** sau một ảnh
  chụp (§5.11) mà tới lượt: hạn của lượt đó cộng thêm phần im lặng còn lại — nếu không thanh của ghế đó còn chạy khi máy đã đánh
  hộ. Pha kết quả: theo `RoundEnd.ResultPhase` (TLMN: `tfeg` + 1.500 ms; sau ăn trắng: `tfeg` + 2.000 + 2.500 + 1.500 ms, F11).

### 5.4 Lá úp — bảo vệ bằng cấu trúc, tới tận chặng cuối

1. **`RoundState` (mọi tay bài) không rời lớp vòng chơi của game.** Actor chỉ cầm `ITableRound`, không có thuộc tính nào trả tay
   bài ra.
2. **Một kiểu duy nhất chở tay bài: `RoundView`** — góc nhìn của MỘT ghế: `(Seat, Hand: CardSet, HasPassed, Others: [(Seat,
   CardsLeft, HasPassed)], OnTable, TurnSeat)` — `HasPassed` của chính ghế đó có mặt vì dòng của nó trong ảnh chụp cần `pS: 2`
   (thêm ở P6.5a). Chỉ `Round.ViewOf(state, seat)` (trong project luật) tạo được. Đây cũng là thứ não bot P7
   nhận (quy tắc 17) — không có kiểu thứ hai "cho bot".
3. **Khung có bài trên tay chỉ dựng được từ `RoundView`**: `DealFrame(RoundView)` (`250`), `ResumeSnapshot(RoundView, …)`
   (`202 re:1`). Hai DTO đó là `SeatFrame` — chỉ gói được trong `Narration.Private(SeatFrame)`; khung **tự mang** số ghế của nó
   (`SeatFrame.Seat`, lấy từ `view.Seat`), nên không có đối số "ghế nhận" thứ hai nào để mà lệch. Ảnh chụp nối lại là giá trị trả
   về của `ITableRound.ViewOf(seat, …)` — actor chỉ trao nó cho lần gắn của đúng ghế nó hỏi.
4. **Khung công khai (`TableFrame`) không nhận góc nhìn hay trạng thái nào — và không nhận lá bài nào ngoài thứ sự kiện của
   luật mang**: `251` dựng từ sự kiện `CardsPlayed` (lá của khung là `Play` của sự kiện); `252` dựng từ sự kiện `RoundFinished`
   cùng các dòng quyết toán. **Đây là cấu trúc** (vòng soát rg1, M1 — bản cấu trúc): `RoundOutcome` và năm sự kiện của ván
   (`RoundStarted`, `CardsPlayed`, `TurnPassed`, `TrickReset`, `RoundFinished`) có hàm dựng `internal` trong `Games.TienLen`,
   không có gì đặt được từ bên ngoài, và project luật chỉ mở `InternalsVisibleTo` cho test **của chính nó** — không bao giờ cho
   `Platform.GameHost` hay test của nó. Trong `TienLenRound.cs`, một `ResultFrame` giữa ván dựng từ `state.Seats`, hay một `251`
   chở lá chưa ghế nào đánh, **không biên dịch được** (CS1729 — không có hàm dựng nào gọi được; CS0200 khi sao chép một sự kiện
   rồi đổi lá của nó). Test kiến trúc giữ chính cấu trúc đó khỏi bị gỡ (record không khai giá trị ở đầu, đúng một hàm dựng
   `internal`, không setter mở, `InternalsVisibleTo` chỉ một tên). Thứ các kiểu **không** cấm, trong tệp duy nhất cầm cả
   `RoundState`: (a) đọc một tay bài rồi đưa nó vào một **con số** của khung (tiền chặt, mã người chơi); (b) hỏi luật về một
   trạng thái **không phải** của ván này để lấy một sự kiện thật của nước chưa ai đi. Canh hai chỗ đó vẫn là test: phép kiểm
   nguồn của V2 ghim rằng tệp vòng chơi không đọc tay bài nào và chỉ hỏi luật về trạng thái của chính nó (nâng thanh chắn, không
   phải chứng minh), và hai bộ soi của V1 trên mọi khung, phải nằm trong lượt chạy mặc định.
5. **Chặng cuối — từ actor tới byte trên socket — có ba chốt** (cổng hôm nay không có khái niệm "lần gắn", §2.2):
   - *Một `SeatWatch` cho mỗi lần gắn (socket × ghế × người), không phải cho mỗi ghế.* Nó ghi người nhận (`player_id` được chia
     ở ghế đó). Nó bị huỷ **đồng bộ trên vòng VIỆC** ngay khi zone `Simms` của socket đăng xuất, bị đá, đăng nhập thành người
     khác, hay socket kết thúc — không chờ `Detached` tới actor; và bị actor huỷ khi ghế được gắn sang socket khác hay bị gỡ. Watch
     đã huỷ không lấy ra được khung nào: khung đang chờ **chết cùng lần gắn** (không có `251` cũ tới sau ảnh chụp của socket mới —
     lỗi "đánh hai lần" của hệ cũ, §3.2).
   - *Trước khi một khung `Private` rời socket, vòng VIỆC so* người đang đăng nhập zone `Simms` của socket **và** lần gắn hiện tại
     của socket với người nhận và lần gắn của khung. Lệch ⇒ bỏ khung, đếm `tables.private.misdirected`, một dòng Error — đó là
     dấu hiệu lỗi mã, không bao giờ là chuyện thường. Đường cần chốt này: socket S gắn ghế 1 với tư cách A; trang đăng xuất A, đăng
     nhập B trên cùng socket; `Detached` còn nằm trong thư; `250` kế của ghế 1 không được tới B.
   - *Không dòng log, không thông điệp ngoại lệ nào mang lá của một ván đang chạy.* Luật thuần có thông điệp ngoại lệ gọi tên lá
     (`CardSet.cs:61` [KIỂM v2]) ⇒ khung chỉ ghi **kiểu** ngoại lệ, bàn, ván, ghế, mã lệnh; không `Message`, không thân khung,
     không `ToString()` của `Card` / `CardSet` / `RoundView`.
6. **Biên bản ván** (bài chia + mọi nước, nước nào do máy đánh hộ) chỉ được ghi vào DB trong giao dịch quyết toán — lúc mọi thứ
   đã công khai. Ván bị huỷ **không để lại dấu vết nào của bài đã chia**: bài chỉ từng ở RAM.

Kiểm: V2 (test kiến trúc trên kiểu và trên lời gọi log) và V1 với **hai** bộ soi — soi hình dạng khung, và bất-can-thiệp không
đọc hình dạng nào. Hai bộ vì bộ đầu bỏ sót một tay bài rò dưới mã hoá khác (`CardSet` là một mặt nạ 52 bit — một con số).

### 5.5 Lược đồ (`V013` — migration của P6.2a; mã của nó phải xếp **sau** `20261011000000`, mã của V012)

Nghiệp vụ nằm trong C#; SQL dưới đây chỉ khai điều phải đúng dù mã làm gì (CLAUDE.md §8). Mọi bảng có khoá chính (quy tắc 21).
Không cột nào mang luật của riêng một game.

**Công tắc "không chia ván mới" KHÔNG nằm trong migration này — nó đã có trên `main`.** Nó là `game.game_switch (game_id
smallint PRIMARY KEY, open boolean, changed_at, changed_by, note)` — một cơ chế cho mọi game, do migration **V012**
(`20261011000000_GameSwitch`) tạo, chỉ được ghi bởi lệnh `worker game-switch <game id> open|close --by <tên> [--note …]`.
(**V011** — `identity.player.is_test_account` — cũng đã có; P6.2a nhận **V013**.) Khung bàn bài **dùng chung** bảng đó và
chỉ `SELECT`: lần giữ đọc **chính dòng đó** trong giao dịch của nó (§5.6), bằng đúng điều kiện mà game #1 dùng — dạng SQL
của nó là `Platform.Infrastructure.Games.GameSwitchStore.IsOpen`, một chỗ duy nhất; game không có dòng, hoặc dòng nói đóng
⇒ không ván mới. **Dòng của một game MỚI do migration của chính game đó chèn, ở trạng thái ĐÓNG** (V013 chèn dòng của gid 1
với `open = false`), và người vận hành mở nó bằng lệnh `game-switch` — không game nào tự mở lúc triển khai. Bảng
`game.card_game` của bản v2 **không còn** — nó chỉ có đúng một cột là cái cờ đó; số ghế, mức cược, phế, phiên bản luật của
một game là dữ liệu trong mã (`ITableGame.Rules`).

```sql
-- A game host that owns tables: one row per table-server slot (the client's servers[].id).
CREATE TABLE game.card_host (
    slot          smallint    PRIMARY KEY,                 -- 1 blue · 2 green
    state         smallint    NOT NULL DEFAULT 0,          -- 0 stopped · 1 serving · 2 retiring  (the deploy's intent)
    epoch         bigint      NOT NULL DEFAULT 0,          -- bumped by every process start and by every fencing
    incarnation   uuid,                                    -- the process that may act for the slot; NULL: fenced off, or stopped cleanly
    heartbeat_at  timestamptz NOT NULL DEFAULT '-infinity',
    ready_at      timestamptz,                             -- everything of the slot's earlier epochs is swept (by its own start-up, or by the reaper)
    retire_by     timestamptz,                             -- with state 2: games still running then are voided
    suspect_at    timestamptz,                             -- the reaper's first look (two looks before it fences)
    CONSTRAINT ck_card_host_slot   CHECK (slot BETWEEN 1 AND 9),         -- one digit (JoinTablePopup.ts:43-54)
    CONSTRAINT ck_card_host_state  CHECK (state IN (0, 1, 2)),
    CONSTRAINT ck_card_host_retire CHECK ((retire_by IS NULL) = (state <> 2))
);
INSERT INTO game.card_host (slot) VALUES (1), (2);

-- (No "no new games" table here: the switch is game.game_switch, shared with game #1 — migration V012. A game with no
--  row there, or a row that says closed, starts no new round. A NEW game's row is inserted CLOSED by its own migration:)
INSERT INTO game.game_switch (game_id, open, changed_by, note) VALUES (1, false, 'migration', 'Tiến Lên: closed until an operator opens it');

CREATE TABLE game.card_table (
    id                  bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,   -- the client's rid
    game_id             smallint    NOT NULL,                                   -- the client's gid; its switch is game.game_switch
    host_slot           smallint    NOT NULL REFERENCES game.card_host (slot),
    host_epoch          bigint      NOT NULL,                                   -- the incarnation that holds its actor
    stake               bigint      NOT NULL,
    seats               smallint    NOT NULL,
    status              smallint    NOT NULL DEFAULT 1,                         -- 1 open · 2 closed
    opened_at           timestamptz NOT NULL DEFAULT clock_timestamp(),
    closed_at           timestamptz,
    close_requested_at  timestamptz,                                            -- an operator asked its host to close it
    CONSTRAINT ck_card_table_id     CHECK (id < 2000000000),                    -- pool numbers start there (§5.8)
    CONSTRAINT ck_card_table_stake  CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_card_table_seats  CHECK (seats BETWEEN 2 AND 9),
    CONSTRAINT ck_card_table_status CHECK (status IN (1, 2) AND (closed_at IS NULL) = (status = 1))
);
CREATE INDEX ix_card_table_open ON game.card_table (host_slot, game_id, stake, seats) WHERE status = 1;

-- Who sits where. A row is never deleted: it ends (left_at). The two partial unique indexes ARE the rules
-- "one table per account" and "one player per seat". Written by ONE protocol (§5.8).
CREATE TABLE game.card_seat (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    table_id   bigint      NOT NULL REFERENCES game.card_table (id),
    seat       smallint    NOT NULL,
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    seated_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    left_at    timestamptz,
    CONSTRAINT ck_card_seat_seat CHECK (seat BETWEEN 0 AND 8)
);
CREATE UNIQUE INDEX uq_card_seat_player ON game.card_seat (player_id)       WHERE left_at IS NULL;
CREATE UNIQUE INDEX uq_card_seat_place  ON game.card_seat (table_id, seat)  WHERE left_at IS NULL;

-- One game at a table. Inserted in the hold's ledger transaction; ended in the settlement's or the void's.
CREATE SEQUENCE game.card_round_id;          -- hosts draw ids in blocks: an id is known BEFORE its hold (its key, its reference)
CREATE TABLE game.card_round (
    id              bigint      PRIMARY KEY,
    table_id        bigint      NOT NULL REFERENCES game.card_table (id),
    game_id         smallint    NOT NULL,
    host_slot       smallint    NOT NULL,
    host_epoch      bigint      NOT NULL,
    status          smallint    NOT NULL DEFAULT 1,        -- 1 playing (holds taken) · 2 settled · 3 voided · 4 quarantined
    stake           bigint      NOT NULL,
    hold            bigint      NOT NULL,                  -- per seat: what the round may cost a player at most
    dealt           smallint    NOT NULL,                  -- how many seats the hold named: what bounds the rake's base
    rake_bp         integer     NOT NULL,
    rules_version   integer     NOT NULL,                  -- the game's rules the round is played and replayed under
    parameters      jsonb       NOT NULL,                  -- what the game was told at the deal (Tiến Lên: {"opening":true}); opaque here
    held_at         timestamptz NOT NULL DEFAULT clock_timestamp(),
    ended_at        timestamptz,
    collected       bigint,                                -- settled: THE RAKE'S BASE, as the settlement SAID it — never derived from the nets
    rake            bigint,
    void_reason     smallint,                              -- voided: 1 host died · 2 retire limit · 3 table fault · 4 stop · 5 operator · 6 not dealt
    quarantined_at  timestamptz,                           -- it could be neither settled nor voided: an operator resolves it
    record_format   smallint,                              -- settled: how `record` is encoded
    record          bytea,                                 -- settled: the deal, every move, which moves the machine made
    CONSTRAINT ck_card_round_status  CHECK (status IN (1, 2, 3, 4) AND (ended_at IS NULL) = (status IN (1, 4))),
    CONSTRAINT ck_card_round_hold    CHECK (hold BETWEEN 1 AND 9007199254740991 AND stake BETWEEN 1 AND hold AND dealt BETWEEN 2 AND 9),
    CONSTRAINT ck_card_round_rake    CHECK (rake_bp BETWEEN 0 AND 10000),
    CONSTRAINT ck_card_round_settled CHECK ((status = 2) = (collected IS NOT NULL AND rake IS NOT NULL AND record IS NOT NULL AND record_format IS NOT NULL)),
    CONSTRAINT ck_card_round_voided  CHECK ((status = 3) = (void_reason IS NOT NULL)),
    CONSTRAINT ck_card_round_quarantined CHECK (status <> 4 OR quarantined_at IS NOT NULL),
    -- The settlement's brake on the house's take, as the row itself can state it (seam 1, SettleAsync): the base within what
    -- the OTHER seats hold, and the rake no more than the round's own rate of the base, rounded down.
    CONSTRAINT ck_card_round_money   CHECK (collected IS NULL OR (collected BETWEEN 0 AND (dealt - 1) * hold
                                                                 AND rake BETWEEN 0 AND floor(collected::numeric * rake_bp / 10000)))
);
CREATE UNIQUE INDEX uq_card_round_live ON game.card_round (table_id) WHERE status = 1;   -- one live round per table
CREATE INDEX ix_card_round_host_live ON game.card_round (host_slot, host_epoch) WHERE status = 1;
CREATE INDEX ix_card_round_quarantined ON game.card_round (id) WHERE status = 4;

CREATE TABLE game.card_round_seat (
    round_id       bigint   NOT NULL REFERENCES game.card_round (id),
    seat           smallint NOT NULL,
    player_id      bigint   NOT NULL REFERENCES identity.player (id),
    actor_kind     smallint NOT NULL DEFAULT 1,            -- 1 a player · 2 a bot (P7; P6 writes 1 only)
    login_id       bigint,                                 -- a player's OWN live login at the hold (third money check)
    login_ip       inet,                                   -- copied from that login at the hold: the login row is deleted later
    device_id      text,
    hold           bigint   NOT NULL,
    net            bigint,                                 -- settled: what the round gave (+) or took (−); written once
    rake           bigint,                                 -- settled: the rake this seat paid (the game names the seat or seats that pay it)
    balance_after  bigint,                                 -- settled: the seat's main balance after the settlement
    turns          smallint,                               -- settled: the turns the seat had
    machine_turns  smallint,                               -- settled: how many of them the machine played
    PRIMARY KEY (round_id, seat),
    CONSTRAINT uq_card_round_seat_player UNIQUE (round_id, player_id),
    CONSTRAINT ck_card_round_seat_actor CHECK (actor_kind IN (1, 2) AND (actor_kind = 1) = (login_id IS NOT NULL)),
    CONSTRAINT ck_card_round_seat_hold  CHECK (hold BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_card_round_seat_net   CHECK ((net IS NULL) = (rake IS NULL) AND (net IS NULL) = (balance_after IS NULL)
                                               AND (net IS NULL OR (net >= -hold AND rake >= 0 AND balance_after >= 0)))
);
CREATE INDEX ix_card_round_seat_player ON game.card_round_seat (player_id, round_id DESC);

CREATE TABLE game.card_report (            -- "Báo quây": recorded, nothing else (owner decision 2026-10-09)
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    table_id bigint NOT NULL REFERENCES game.card_table (id), round_id bigint, reporter_id bigint NOT NULL REFERENCES identity.player (id),
    seated jsonb NOT NULL, created_at timestamptz NOT NULL DEFAULT clock_timestamp()
);

CREATE TABLE game.player_notice (          -- something a player must READ: shown at the next lobby-path login or the next 313 / 308 (§5.8)
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id bigint NOT NULL REFERENCES identity.player (id), body text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(), shown_at timestamptz
);
CREATE INDEX ix_player_notice_pending ON game.player_notice (player_id) WHERE shown_at IS NULL;
```

- **Trigger chỉ-khẳng-định** (như `game.round_assert_transition`): `card_round` chỉ đi `1 → 2`, `1 → 3`, `1 → 4`, `4 → 3`;
  `stake`, `hold`, `dealt`, `rake_bp`, `rules_version`, `parameters`, `host_*` không đổi sau khi chèn; các cột kết quả của
  `card_round_seat` chỉ được ghi **một lần** và chỉ khi ván của nó đang chuyển sang 2 trong cùng giao dịch (bài học M-2 của vòng
  soát P5: kết quả đã lưu phải viết-một-lần **ở DB**).
- **`collected` và `dealt`** (sửa đổi 2 của mối nối, điểm 8): `collected` là **đúng con số** `SettleRequest.Collected` nói —
  gốc tính phế do game tính — và không câu lệnh nào suy nó ra từ số ròng (với tiền chặt, ghế về nhất có thể âm: "số ròng của
  người thắng + phế" có thể âm, và tổng phần âm của các ghế không phải gốc tính phế — §5.6). `dealt` do lần giữ ghi (số ghế
  của `HoldRequest`), để `CHECK` của chính dòng ván nói trọn phanh "gốc ≤ tiền giữ của các ghế KHÁC, phế ≤ mức phế của
  chính ván trên gốc đó, làm tròn xuống"; phần còn lại của phanh (`rake = Σ phế từng ghế`, `Σ net + rake = 0`) nằm ở câu
  lệnh quyết toán.
- **Quyền của `platform_app`**: `SELECT`, `INSERT`, và `UPDATE` theo cột (`card_host.{state, epoch, incarnation, heartbeat_at,
  ready_at, retire_by, suspect_at}`; `card_table.{status, closed_at,
  close_requested_at}`; `card_seat.left_at`; `card_round.{status, ended_at, collected, rake, void_reason, quarantined_at,
  record_format, record}`; `card_round_seat.{net, rake, balance_after, turns, machine_turns}`; `player_notice.shown_at`). Không
  `DELETE`. Trên `game.game_switch` khung chỉ cần `SELECT` (do V012 cấp); không vai trò runtime nào của khung ghi bảng đó.
- **Sổ cái thêm dữ liệu tham chiếu, không đổi dòng logic nào** của `PostgresLedger` hay trigger sổ:
  `ledger.transaction_kind (23, 'table_hold')` + `TransactionKind.TableHold = 23`; và `LedgerReferenceKind.TableRound = 3`.
  Loại tài khoản `player_table_stack` (3) đã có. **Có thêm một loại tài khoản "phế chờ gom" hay không do phép đo M1 quyết, trước
  khi migration này được gộp** (§5.18) — để sổ cái chỉ bị chạm một lần (§11.1).
- **Bot (P7):** hình đã chừa — `actor_kind` và `login_id` cho phép trống; `player_id` vẫn trỏ `identity.player` (bot của P7 có dòng
  định danh hay không là việc của thiết kế P7; nếu không, khoá ngoại này đổi lúc đó).
- `card_table.id` là identity. Khi bật "vào bàn theo số" (ngoài P6) client đòi số bàn ≤ 6 chữ số (TS §4.4) ⇒ lúc đó thêm một cột
  số bàn tái sử dụng; hôm nay không cần.

### 5.6 Tiền

**Mô hình tài khoản: tiền giữ nằm ở `player_table_stack` của chính người chơi** (loại 3, chủ = người chơi). Không thêm loại tài
khoản; không dòng nào bị hai bàn cùng chạm; tiền giữ vẫn đứng tên chủ của nó. Ba cách ký quỹ khác (mỗi ván, mỗi bàn, một ký quỹ
chung) đều hoặc sinh một dòng tài khoản mỗi ván / mỗi bàn, hoặc tạo một dòng nóng cho mọi bàn. Ví bàn của một người được mở
(`EnsureAccountAsync`, idempotent) lúc người đó ngồi vào bàn đầu tiên. **Mỗi người chỉ có một ví bàn cho mọi bàn và mọi game**
(§2.2) — nên một khoản kẹt ở đó có thể lây sang bàn khác; ba luật dưới đây (ví bàn phải bằng 0 mới được vào ván; phanh là "≥";
cách ly) chặn đúng đường lây đó.

**Ba giao dịch của một ván** — đều qua `PostWithinLockedAsync`, tham chiếu `(TableRound = 3, round.id)` — **và một trạng thái
không có giao dịch**:

| | Giữ (lúc chia) | Quyết toán (lúc kết) | Huỷ-hoàn | Cách ly |
|---|---|---|---|---|
| Khoá chống trùng | `tx:card-hold:<round_id>` | `tx:card-settle:<round_id>` | `tx:card-void:<round_id>` | — (không phải giao dịch sổ cái) |
| Loại | `table_hold` (23) | `settle` (21) | `void_refund` (22) | — |
| Khoá dòng (id tăng dần) | ví chính + ví bàn của mọi ghế được chia | ví chính + ví bàn của mọi ghế trong ván, `house_rake` (cuối cùng) | ví chính + ví bàn của mọi ghế trong ván | — |
| Việc trong giao dịch | Theo đúng thứ tự này: (0) **công tắc của game**: đọc dòng `game.game_switch` của game — không có dòng, hoặc `open = false` ⇒ `HoldRefusal.GameClosed`, không ai bị trừ; (1) **chốt cấu trúc**: đọc dòng `card_table` của chính bàn `FOR SHARE`, đòi `status = 1` và đúng `host_epoch` (§5.16) — không thì `HoldRefusal.TableNotOpen`; (2) mọi ghế được chia có **dòng ghế đang mở** ở bàn này (`NoOpenSeat`); (3) lớp kiểm thứ ba: `login_id` của từng ghế còn sống, tài khoản hoạt động, **và là của chính người đó** (đọc luôn ip, thiết bị) (`LoginNotLive`); (4) **ví bàn đang khoá của từng ghế = 0** (`StrandedStack`); (5) **ví chính đang khoá của từng ghế ≥ `hold`** (`CannotCover`). Bước 2–5 xét **mọi** ghế rồi mới trả lời: `HoldRefusal.Seats` nêu từng ghế lỗi kèm số dư thật của mọi ghế — cả giao dịch rollback, **hoặc cả bàn vào ván hoặc không ai bị trừ**; (6) chèn `card_round` (status 1, kèm `parameters` do `ITableGame.ParametersOf` trả) + `card_round_seat` | MỘT câu lệnh (một lượt đi-về trong lúc giữ khoá `house_rake`): (1) `UPDATE card_round SET status = 2, … WHERE id = $1 AND status = 1 AND <rào host>` — 0 dòng ⇒ ném, không đồng nào đi; (2) **phanh**: ví bàn đang khoá của từng ghế **≥** `hold` của ghế đó; yêu cầu nêu **mọi** ghế của lần giữ, mỗi ghế một lần; `Σ net + rake = 0`; mọi `net ≥ −hold`; `rake = Σ phế từng ghế`, không phế nào âm; **`0 ≤ collected ≤ (số ghế − 1) × hold`; `0 ≤ rake ≤ ⌊collected × rake_bp / 10.000⌋`** — `rake_bp` là của **chính ván** (lần giữ đã ghi) — lệch một dòng ⇒ `Invalid`, không đồng nào đi (bên trong là `LedgerInvariantViolationException`); (3) ghi `collected` (**đúng số yêu cầu nói**, không suy từ số ròng) và `rake` của ván; `net`, `rake`, `balance_after` (= ví chính đang khoá + `hold` + `net`), số lượt và số lượt máy đánh của từng ghế, `record` | (1) `UPDATE card_round SET status = 3, void_reason = $2 … WHERE id = $1 AND status IN (1, 4)` (`4 → 3` chỉ từ lệnh của người vận hành; **không** cần rào host: ai cũng được huỷ ván mồ côi); đọc lại các ghế của ván **trong** giao dịch; (2) phanh: ví bàn đang khoá **≥** `hold`; (3) chèn `player_notice` cho từng ghế | `UPDATE card_round SET status = 4, quarantined_at = clock_timestamp() WHERE id = $1 AND status = 1`; chèn `player_notice` (câu chữ **không** nói "đã hoàn"); kết thúc dòng ghế; đóng bàn |
| Bút toán | mỗi ghế: ví chính −`hold`, ví bàn +`hold` | mỗi ghế: ví bàn −`hold`, ví chính +(`hold` + `net`); `house_rake` +`rake` | mỗi ghế: ví bàn −`hold`, ví chính +`hold` | không đồng nào đi |
| Tổng | 0 | `Σ(−hold) + Σ(hold + net) + rake = Σ net + rake = 0` | 0 | — |
| Ý định (băm) | ván, bàn, mức cược, `hold`, phế, `rules_version`, `parameters`, danh sách (ghế, người, phiên) | ván, host, từng (ghế, `net`, `rake`, số lượt, số lượt máy đánh), **`collected`**, `rake`, định dạng và băm SHA-256 của `record` | **chỉ mã ván** — không lý do: hai bên huỷ trung thực với hai lý do khác nhau phải gặp `AlreadyApplied`, không phải `IdempotencyConflictException` | — |
| Báo ra ngoài sau `COMMIT` | `250` từng ghế; ghế không được chia nhận `202 gS:3` | `252` — do **game** dựng (`RoundEnd.Result.Tell`, §5.1) từ các dòng `card_round_seat` **đọc lại sau `COMMIT`** (`SettledRound`) — cùng một đường cho lần áp đầu lẫn lần gửi lại gặp khoá đã áp (`Applied(…, Replayed: true)`) | khung rời bàn + thông báo | khung rời bàn + thông báo; đối soát báo Error tới khi người vận hành xử |

- **`hold` = `LightBombsRules.Prices.MaximumLoss(stake, players)` = 100 × mức cược**, như nhau cho 2, 3, 4 người. Điều một ghế **nợ** nhiều
  nhất — hoá đơn cuối ván **cộng** nợ chặt — đã được chứng minh (P6.1, rồi P6.1b cùng tiền chặt: vét cạn 12.737.207 hình dạng
  tay bài + ván đạt tới — dưới), và một `SeatSettlement` nợ quá mức đó **không dựng được** (phanh nằm ngay trong kiểu — P6.1c) ⇒
  `net ≥ −hold` luôn đúng; phanh
  trong giao dịch và `CHECK` ở bảng là hai lớp nữa. Cái ghế **nhận** (tiền chặt) không được tính bù vào: tiền giữ đủ cho ca xấu
  nhất. **Không bao giờ có trả thiếu, không bao giờ có số dư âm.**
- **Số ròng của một ghế mang dấu nào cũng được, dù ghế đó là ai** (từ khi có tiền chặt): ghế thua mà chặt được có thể dương, ghế
  về nhất mà bị chặt có thể **âm**, một dòng có thể đúng 0. Không chỗ nào của khung, của kho hay của lược đồ biết "người
  thắng" là ai. Kết ván là `RoundSettlement` của luật thuần: mỗi ghế một `SeatSettlement` (nợ gì, nhận gì, phế, số ròng), và
  nó **không dựng được** nếu `Σ Net + Rake ≠ 0`. Lớp game đổi nó thành véc-tơ `SeatResult(Seat, Net, RakePaid)`.
- **Phế và gốc tính phế.** `Rake = ⌊Collected × 200 / 10.000⌋` (làm tròn xuống — quy tắc 8), trong đó **`Collected` là tổng các
  hoá đơn CUỐI VÁN của các ghế thua** — thứ ghế về nhất thu lúc kết ván — và **không gồm tiền chặt** (không phế trên tiền
  chặt). Phế do **ghế về nhất** trả (`RakePaid` ở ghế đó, 0 ở mọi ghế khác), ghi **theo người** (`card_round_seat.rake`) trong
  cùng giao dịch: móng cho hoa hồng (KE-HOACH §10.2). **Gốc tính phế đi cùng quyết toán** (`RoundEnd.Collected` →
  `SettleRequest.Collected` → `card_round.collected`; sửa đổi 2 điểm 8): game **nói** nó, không ai **suy** nó. Số ròng không
  nói được điều đó — ván bốn ghế hợp lệ của vòng soát tiền chặt (`rc1-chop.md` CM-1) kết bằng số ròng −24.160 / +24.000 /
  +17.000 / −17.000 ở bàn 1.000, phế 160 trên gốc **8.000**: "số ròng của ghế về nhất + phế" là **−24.000**, tổng phần âm
  của các ghế là **41.160**, không số nào là gốc. Lõi khung kiểm phanh của gốc **trước khi gửi** (`TableActor.CheckEnd`), kho
  kiểm lại trong giao dịch, `CHECK` ở bảng là lớp thứ ba; véc-tơ trên đi trọn qua lõi khung và kho giả, đã ghim bằng test
  (`TableActorRakeBaseTests`).
- **Mã ván lấy từ chuỗi DB** (`game.card_round_id`, host rút theo khối 64). Không bao giờ từ bộ đếm của tiến trình — đúng cái
  bẫy của hệ cũ: bộ đếm về 1 sau khởi động, khoá chống trùng của ván mới trùng ván cũ. Khối bị mất khi host chết chỉ để lại lỗ.
- **Giữ trước, xáo bài sau.** Bài chỉ được xáo khi tiền giữ đã `COMMIT`; một lần giữ bị từ chối không vứt đi bộ bài nào.
- **Giữ bị từ chối vì một (hay vài) ghế** (`HoldRefusal.Seats`): không ai bị trừ (một giao dịch, rollback). Lời từ chối nêu
  **mọi** ghế lỗi và mang số dư thật của **mọi** ghế, đọc dưới khoá trong chính giao dịch đó (quy tắc 12 — đường lỗi phải làm
  mới: actor thay bản sao để hiện của mình bằng các số này, không đọc thêm lần nào). Actor gỡ các ghế lỗi khỏi bàn kèm câu chữ,
  rồi thử lại **một ván khác** cho các ghế còn lại: mã ván mới, khoá mới — mã của lần bị từ chối coi như đã dùng. Còn dưới 2
  ghế ⇒ về `Waiting`, chủ bàn nhận `cmd 1`. *Thiếu tiền* (`CannotCover`) là chuyện thường — người đó vừa thua Tài Xỉu. *Ví bàn
  khác 0* (`StrandedStack`) là dấu hiệu lỗi: gỡ ghế như trên **và** một dòng Error + `tables.hold.refused{stranded}` có cảnh
  báo; `313` và JoinRoom cũng từ chối sớm một người như thế (§5.8).
- **Giữ bị từ chối vì game đang đóng** (`HoldRefusal.GameClosed`) hay vì bàn không còn mở dưới epoch của host
  (`TableNotOpen`): không ai bị trừ, không ghế nào bị gỡ; chủ bàn nhận `cmd 1` (câu b / câu d), bàn ở lại `Waiting`.
- **Các kết cục còn lại của lần giữ** (hợp đồng của kho, §5.1): `Unknown` / `Unavailable` ⇒ gửi lại **nguyên yêu cầu, cùng
  khoá**, tới khi rõ (khoá được chiếm **trước** mọi phép kiểm, nên một lần gửi lại không bao giờ bị chính lần áp đầu của nó
  từ chối; và **lời từ chối được NHỚ theo khoá** — một lần thử của chính khoá đó tới muộn, khi lý do đã hết, vẫn đọc đúng
  lời từ chối ấy và không giữ đồng nào: FM2-3); `Invalid` ⇒ lỗi bàn, **không có ván**,
  không gì để huỷ; `Conflict`, một lời gọi **ném sau khi đã gửi**, và "đã áp — là gửi lại" **ngay ở lần thử đầu** ⇒ bàn đóng
  và ván (nếu có) là **"còn ngờ"** (§5.2): **không có lần huỷ nào đi sau một lần giữ chưa biết là đã áp**. Một lời từ chối
  "vì vài ghế" mà **không nêu ghế nào của bàn** cũng là lỗi bàn (lần thử kế sẽ bị từ chối y hệt — một vòng lặp tốn mỗi vòng
  một mã ván). Một lần bắt đầu **hỏng trước khi lần giữ được gửi** (game ném trong `HoldFor` / `ParametersOf`, hay trả mức
  giữ không hợp lệ: dưới mức cược, hoặc trên 2^53 − 1) là thất bại của **lệnh đó**: chủ bàn đọc câu d, bàn chờ như trước.
- **Kết quả của một lần gọi sổ cái thành TRẠNG THÁI của bàn trước mọi thứ còn ném được** (kể cả một bộ đo: bộ nghe của
  `Meter` chạy ngay trong câu lệnh đo): "đã giữ" được nhớ trước khi đếm; "đã quyết toán" được nhớ trước khi đếm và trước
  khi dựng `252` — một lỗi tới sau không bao giờ làm bàn quên rằng ván đã được trả, và không bao giờ kéo theo một lần huỷ.
- **Một lần ĐÓNG BÀN không dừng nửa chừng được** (vòng soát FM2-2). Ở mọi chỗ bàn đóng — lần huỷ, lần cách ly, chính việc
  đóng, `FaultAsync`, một lệnh của người chơi hỏng — điều đã xảy ra với ván là **trạng thái** trước; rồi từng ghế được nói,
  từng dòng ghế và dòng bàn được giao, host được báo; **sau cùng** mới đếm và ghi log, từng câu một, và câu nào ném thì
  dừng ở chính nó (`TableActor.Say`). Trước đó: một bộ nghe của `tables.rounds` ném làm một lần huỷ **đã áp** bị kể thành
  "còn ngờ", rồi làm việc đóng dừng giữa "đang đóng" và ghế đầu tiên — không ai đọc gì, không dòng nào được giao, dòng
  bàn còn **mở**: đúng trạng thái duy nhất bộ gỡ không thấy, và vòng của bàn vẫn sống nên không dòng log nào nói ra. Test:
  `TableActorClosingFaultTests` cho từng bộ đo mà việc đóng chạm tới (`tables.rounds`, `tables.actor.faults`,
  `tables.open`, `tables.command.faults`).
- **Ai được chia — và ván bị huỷ trước khi chia** (§5.10): trước **mỗi** lần thử giữ, bàn chỉ lấy chủ bàn và các ghế đã sẵn
  sàng mà **còn người đứng sau**; khi lần giữ đã áp, hỏi lại một lần nữa — một ghế của lần giữ mất người đứng sau trong lúc
  đó ⇒ huỷ-hoàn **lý do 6** trước khi có lá bài nào.
- **Vì sao phanh là "≥" chứ không "=":** thứ tiền cần ở quyết toán và ở huỷ là ví bàn **đủ** để trả phần giữ. "Bằng đúng" là việc
  của đối soát (`TableStackMatchesLiveHold`, §5.17) — đặt nó làm cổng thì một khoản thừa ở ví bàn của A sẽ đóng băng tiền của C,
  người không làm gì, và làm lần khôi phục kế của cả slot không bao giờ xong.
- **Ăn trắng** đi đúng đường thường: giữ, xáo, quyết toán liền nhau (hai giao dịch). Một đường tiền, không đường tắt.
- **Ván không có tiền** không tồn tại: mọi ván có ≥ 2 ghế, mỗi ghế giữ > 0.

**Tiền chặt — chủ dự án đã chốt ngày 2026-10-10: "chặt nào tính chặt đó".** Nguyên văn: *"game tiến lên miền nam nên đổi lại
phương án A: Chặt nào tính chặt đó (tính bước tuần tự), để giải quyết được các vấn đề khác."* Bản trinh sát:
`docs/soat/p6/tien-chat.md` (§4.1 là luật này; §4.2–§4.3 là hai phương án không được chọn). Luật:

1. Một **cú chặt** là một bộ "hàng" (ba đôi thông, tứ quý, tứ đôi thông) đánh đè lên **một con heo, một đôi heo, hoặc một bộ
   hàng khác** — mọi dòng của đoạn "Chặt hàng" trong bảng luật, kể cả các vế "… nhỏ hơn", kể cả khi bộ hàng nhỏ hơn là nước
   dẫn vòng. Người bị chặt nợ người chặt **giá của thứ bị chặt**. Heo bị heo lớn hơn đè **không** phải là chặt, không tốn gì.
2. **Mỗi cú chặt là một hoá đơn riêng** (tính tuần tự từng bước): C chặt đè bộ hàng của B thì B nợ C giá bộ hàng của B, và
   khoản A nợ B **vẫn nguyên**. Không khoản nào bị xoá, bị gộp hay được hoàn về sau.
3. Tiền chặt được nợ **dù ai về nhất**. Nước kết ván có thể là một cú chặt. "Đút 3 bích" không nhân đôi nó. Con heo hay bộ
   hàng đã bị chặt thì đã rời tay, nên không bị tính "thối" lần nữa. Ghế "cóng" chưa đánh lá nào nên không bao giờ nằm trong
   một cú chặt. Ván ăn trắng không có chặt. Ván bị **huỷ** không trả khoản chặt nào, như mọi khoản khác của ván đó.
4. **Không phế trên tiền chặt**: 2% vẫn chỉ tính trên phần người về nhất thu lúc kết ván — gốc tính phế không đổi.

**Bảng giá** — đúng danh sách "thối" của chính bảng luật, để người chơi chỉ học một bảng; là **một bảng hằng ở một chỗ** của luật
thuần, cạnh các hằng tiền thối:

| Thứ bị chặt | Giá (lá) | Ở bàn 1.000 |
|---|---|---|
| heo đen (2♠, 2♣) | 3 | 3.000 |
| heo đỏ (2♦, 2♥) | 6 | 6.000 |
| đôi heo | cộng hai con của nó: 6 / 9 / 12 | 6.000 / 9.000 / 12.000 |
| ba đôi thông | 6 | 6.000 |
| tứ quý | 10 | 10.000 |
| tứ đôi thông | 10 | 10.000 |
| **bốn con heo** (vừa là tứ quý, vừa là bốn con heo) | 6 + 6 + 3 + 3 + 10 = **28** | 28.000 |

**Một nguyên tắc, không ngoại lệ: giá chặt của một thứ = tiền thối của ĐÚNG những lá đó nếu chúng còn trên tay lúc kết ván**
(`CardCountPrices.ChopPriceInCards`, một bảng giá cho cả "thối" lẫn "chặt" — phép chứng minh mức giữ dựa trên đẳng thức này, và
vòng soát đã kiểm nó trên cả 13.847 bộ có thể bị chặt). Vì thế bốn con heo bị chặt tốn **28**, không phải 10 (lead quyết
ngày 2026-10-10 — báo chủ dự án, L21 §12).

Chủ dự án chỉ trả lời luật của chuỗi chặt (điểm 2). **Bảng giá và điểm 4 là mặc định của lead, đã báo, chủ dự án chưa phản
đối** (§12) — chủ dự án còn đổi được bảng giá; đổi nó là đổi **cả** tiền thối, và phép chứng minh mức giữ phải chạy lại.

**Sổ cái và màn hình:**
- **Lúc chặt: không đồng nào chạy trong sổ cái.** `251.fP.mX = giá × mức cược` ở khung của cú chặt và **chỉ** ở khung đó ⇒
  client hiện "+N" ở người chặt, "−N" ở người bị chặt, 3 s (F39); số tiền ở ghế không đổi.
- **Lúc kết ván: vẫn MỘT giao dịch quyết toán**, mỗi ghế một **số ròng** = phần cuối ván của ghế ± các khoản chặt của nó;
  `Σ net + rake = 0`. `252` hiện đúng con số đó và số dư mới. Một ghế không về nhất có thể **dương** (thu tiền chặt nhiều hơn
  hoá đơn); người về nhất có thể **≤ 0** (nợ chặt nhiều hơn phần thu); một dòng có thể đúng 0 (client in "-0").
- **Vì sao con số lúc chặt trung thực:** nó chung cuộc ngay lúc hiện (không nước nào về sau đổi được nó), nó nằm trong tiền
  giữ (dưới), số dư không đổi trước `COMMIT`, và trang trợ giúp nói "tiền chặt được ghi nhận ngay và thanh toán khi hết
  ván". Ván bị huỷ thì câu huỷ ván nói thay cho mọi con số đã hiện.
- **Tiền giữ 100 × mức cược không đổi — ĐÃ CHỨNG MINH, không còn là lập luận** (P6.1b, `MaximumLossTests`; vòng soát tiền chặt
  chạy lại bằng mã độc lập, cùng kết quả). Trên cả **12.737.207** hình dạng tay bài: (A) `thối(lá còn) + Σ giá(thứ bị chặt) ≤
  thối(cả 13 lá)` — 49.149.194 cặp, 0 phản ví dụ; (M) bớt một lá không bao giờ làm tiền thối tăng — 90.376.636 cặp, 0. Hệ quả,
  tính bằng lá: một ghế **đã đánh và bị chặt** nợ nhiều nhất **72 theo cận**, và **66 trong thực tế** — con số lớn nhất của
  phép vét cạn, **một ván chơi thật đạt tới** (một tứ quý bị chặt; còn chín lá gồm bốn con heo và một tứ quý nữa; người về
  nhất ra bằng 3♠); **ghế về nhất** chỉ nợ tiền chặt, nhiều nhất **48** — và **một ván bốn ghế chơi thật đạt đúng 48** (số ròng −24.160
  ở bàn 1.000; vòng soát dựng ra nó, `rc1-chop.md` CM-1, và luật thuần đã ghim nó — P6.1c); **ghế chưa đánh lá nào** nợ
  **100** và không bao giờ nằm trong một cú chặt. Không ghế nào nợ quá 100 ⇒ mức giữ đứng nguyên.

Ví dụ ở bàn 1.000, bốn ghế. *(a) Câu hỏi của chủ dự án:* An đánh 2♥, Bình chặt bằng tứ quý — `251` của Bình mang
`fP.mX = 6.000` —, Chi về nhất; An còn 3 lá, Bình 5, Dũng 7 ⇒ An −9.000 (3.000 + 6.000 tiền chặt) · Bình +1.000 (6.000 −
5.000) · Dũng −7.000 · Chi +14.700 (15.000 − 300 phế) · nhà 300; gốc tính phế 15.000 (đã ghim: `ChopMoneyTests`). Cùng ván
không có Dũng: An −9.000 · Bình +1.000 · Chi +7.840 (8.000 − 160) · nhà 160. *(b) Một chuỗi:* An đánh 2♥, Bình chặt bằng ba đôi thông, Chi chặt đè bằng tứ quý ⇒ hai hoá đơn: An → Bình 6.000 (heo
đỏ), Bình → Chi 6.000 (ba đôi thông); trên bàn hiện "Bình +6.000 / An −6.000" rồi "Chi +6.000 / Bình −6.000", cả hai chung cuộc.

**Quyết toán cần gì — và cái gì đã sẵn:**
- **Đã đóng từ P6.0b / P6.0c, không đổi** (hợp đồng dây §9.3, kiểu khung và khung vàng; mối nối game và kho): `251.fP.mX` là
  một ô **tuỳ chọn**, số nguyên > 0, chỉ có ở khung của một cú chặt; mỗi dòng của `252` mang `mX` là **số ròng của ghế trong cả
  ván**, dấu nào cũng được ở dòng nào (client chỉ nhìn dấu để chọn hiệu ứng); không bao giờ gửi `fP.rfu`, `rfu` cấp trên,
  `fP.lm`, `sm`. Ở mối nối: kết quả của ván là **một số ròng cho mỗi ghế** (`SeatResult.Net`, `SeatSettlement.Net`), không
  phải "người thua trả người thắng"; phanh quyết toán (`Σ net + rake = 0`, mọi `net ≥ −hold`) không đổi. Khung vàng `251` có
  `mX` đã có sẵn, với một con số thật: tứ quý chặt heo đỏ ở bàn 1.000 = 6.000.
- **Luật thuần ĐÃ mang danh sách các cú chặt** (P6.1b, `main` = `24f07b3`; vòng soát `rc1-chop.md`: không CRITICAL / HIGH /
  MEDIUM). Như đã viết: `Chop(ChopperSeat, ChoppedSeat, Chopped, PriceInCards)`; `MoveResult.Chop` — khác null **chỉ** khi
  nước vừa đánh là một cú chặt (kể cả nước **kết ván**), và là thứ lớp game nhân với mức cược để ra `251.fP.mX`;
  `RoundState.Chops` / `RoundOutcome.Chops` giữ **mọi** cú chặt của ván theo thứ tự, không cú nào bị gỡ; `CardCountSettlement.Settle`
  trả `RoundSettlement` — mỗi ghế một `SeatSettlement` (`Owes`, `Receives`, `RakePaid`, `Net`), mỗi dòng mang một trong
  **mười hai** lý do: chín lý do cuối ván cũ, thêm `ChopPaid` (10), `ChopReceived` (11) và `Collected` (12 — phần ghế về nhất
  thu, gốc tính phế); phanh của nó là "mọi thứ một ghế NỢ ≤ mức tối đa" (`OwedInCards ≤ MaximumBillInCards`, kiểm ngay lúc
  dựng `SeatSettlement`), và `Settle` từ chối các cú chặt mà không ván nào tạo ra được (P6.1c, CM-2); phế chỉ tính
  trên các hoá đơn cuối ván. Hai cái tên cũ `Losers` / `WinnerNet` đã bị bỏ khỏi mã sản phẩm **có chủ ý**: một lớp bọc quên
  tiền chặt thì không biên dịch được.
- **Nước chặt KẾT VÁN không có `251`** (nước kết ván chỉ được kể bằng `252`): số tiền của cú chặt đó chỉ hiện trong số ròng
  của `252`, không ở khung nào khác (HOP-DONG-TIEN-LEN §9.3). Ai tính lại tiền từ dây (V11) phải **tự suy** cú chặt đó.
- **Còn đi theo nó** (chưa làm): lớp game của TLMN gắn `MoveResult.Chop.PriceInCards × mức cược` vào `251` của cú chặt
  (P6.5a — phép thử lắp `TableGameFitTests` đã chơi một cú chặt qua mối nối thứ hai: `mX` ở `251` của cú chặt và ở không
  khung nào khác); biên bản ván và phép đối soát chơi lại; module luật tiền độc lập của e2e; mô hình tiền của bộ sinh tải —
  cả hai sẽ gặp dòng "ghế về nhất âm"; trang trợ giúp (câu soạn sẵn ở `tien-chat.md` §4.1). Máy đối chiếu luật
  (`tools/tlmn-diff`) không bị ảnh hưởng: nó xét nước đi hợp lệ, không xét tiền. Không khung vàng nào đổi.

**Chết ở từng ranh giới câu lệnh:**

| Chết ở đâu | DB còn gì | Sau khởi động lại (§5.16) | Người chơi |
|---|---|---|---|
| Trước `COMMIT` của giữ | không gì | bàn và ghế của epoch cũ được đóng | chưa thấy `250`; về danh sách bàn, được báo "bàn đã đóng" |
| Sau `COMMIT` của giữ, trước khi `250` đi | ván `playing`, ví bàn = `hold` | huỷ-hoàn đúng một lần | chưa thấy bài; được báo; tiền về đủ |
| Giữa ván | như trên | huỷ-hoàn | ván mất; được báo; tiền về đủ |
| Trong giao dịch quyết toán (mọi điểm tiêm lỗi của sổ cái) | như trên (rollback) | huỷ-hoàn — kết quả ván **không** được trả | chưa thấy `252` (nó chỉ đi sau `COMMIT`) ⇒ không ai bị báo một kết quả rồi bị đảo |
| `COMMIT` quyết toán "không rõ", tiến trình còn sống | chưa biết | gửi lại **cùng khoá** tới khi rõ; `AlreadyApplied` ⇒ đọc các dòng ghế, gửi `252` | chờ |
| Sau `COMMIT` quyết toán, trước khi `252` đi | ván `settled`, tiền đã đi | bàn và ghế được đóng; không có gì để huỷ | không thấy màn kết quả; được báo "bàn đã đóng, kết quả ván vừa rồi đã được ghi nhận"; số dư đúng |
| Quyết toán và huỷ-hoàn cùng lúc (host bị rào nhầm rồi tỉnh dậy) | — | đúng MỘT bên áp được `status = 1 → …`; bên kia 0 dòng, rollback | theo bên thắng |
| Quyết toán bị phanh từ chối (lỗi mã, hoặc ví bàn thiếu) | ván `playing` | actor thử huỷ-hoàn (lý do 3); huỷ cũng bị từ chối ⇒ **cách ly** | bàn đóng, được báo đúng theo kết cục; các ghế khác không bị giữ lại |

**Dòng nóng.** Giữ: không chạm dòng dùng chung nào. Quyết toán: chạm `house_rake` **một lần mỗi ván** ⇒ ~50/s ở tải đầy, ~100/s
nếu ván 2 ghế ngắn gấp đôi. Con số này **không** so được với trần ~200/s của P1, vì hai lẽ
(§2.2): trần đó đo với giao dịch **khác hình** (không ghi gì trong lúc giữ khoá), và trong lúc một quyết toán xếp
hàng chờ `house_rake` nó **đã giữ** khoá ví chính của các ghế — mà Tài Xỉu ghi một lô cược mỗi lúc và khoá ví chính của người
cược, nên một người vừa ngồi bàn vừa cược Tài Xỉu làm cả host chờ theo bàn đó. Vì thế đây không còn là ước lượng mà là **phép đo
M1 đặt ngay ở P6.2** (§5.18), có luật quyết định viết trước; lối thoát đã nghĩ sẵn — phế vào các tài khoản "chờ gom" chia theo
ngăn rồi `worker` gom về `house_rake` mỗi phút — cần một loại tài khoản mới, nên phải quyết **trước** khi migration của P6.2 gộp.
Outbox: một bản tin mỗi giao dịch sổ cái ⇒ ~100 bản tin/s ⇒ `worker` đọc lại số dư và phát `player.balance` — đo ở P6.8 (P6-R7).

### 5.7 Những con số người chơi thấy — mỗi số là gì trong sổ, và khi nào được đẩy

| Con số | Ở đâu trên màn hình | Là gì trong sổ cái | Khung mang nó | Khi nào |
|---|---|---|---|---|
| **Số dư của tôi** (`GameConfigManager.gold`) | góc sảnh, danh sách bàn. Trong bàn không hiện, nhưng client dùng nó gác cổng chat (≥ 20.000, TLFS:646-648) và nút tạo bàn (> 0) | `player_main.balance` — tiền **khả dụng** (đã trừ phần đang giữ) | `100.As.gold`, `310.As.gold` | sau mỗi `LogIn`; trả lời `310`; **đẩy** `310` mỗi khi sổ đổi (P4.4) tới mọi zone `Simms` của người đó, kể cả socket bàn |
| **Tiền ở ghế** (`m`) | nhãn dưới tên từng ghế | `player_main.balance` + phần người đó đang giữ trong ván của **bàn này** — "tài sản của người đó tại bàn" | `202.ps[].m`, `200.p.m`, `252.*.m` | lúc khung được dựng. Client chỉ đổi nhãn ở ba khung này (F27) |
| **Thắng / thua ván này** (`mX`) | hiệu ứng "+N" / "−N" trong pha kết quả | `card_round_seat.net` | `252` | sau `COMMIT` quyết toán |

- `252.m` = `card_round_seat.balance_after`: số dư ví chính sau quyết toán, tính **trong** giao dịch từ số dư đang khoá và đọc
  lại sau `COMMIT`. Không lấy từ `BalanceAfter` của bút toán: ghế thua **đúng bằng** tiền giữ có bút toán ví chính bằng 0, mà bút
  toán 0 bị sổ cái bỏ ⇒ không có `BalanceAfter` nào cho ghế đó; và khi lần gửi lại nhận `AlreadyApplied` thì công việc trong giao
  dịch không chạy lại (§2.2). Không cộng trừ trong RAM (hệ cũ: `m = số dư ghế + mX`, một con số dự đoán).
- `202.ps[].m` và `200.p.m` lấy từ bản sao trong actor, chỉ để hiện: đọc từ sổ lúc người đó ngồi; thay sau mỗi lần giữ / quyết
  toán; thay khi `player.balance` tới và mới hơn theo `entry_seq` (luật "so theo vị trí" của P4.4). Đường lỗi (giữ bị từ chối)
  **đọc lại sổ** trước khi kể gì (quy tắc 12). Không quyết định tiền nào dựa vào bản sao này.
- Ví dụ, mức cược 1.000 (`hold` 100.000), A có 500.000, B có 300.000:

  | Lúc | A: `gold` | A: `m` ở ghế | B: `gold` | B: `m` |
  |---|---|---|---|---|
  | ngồi chờ | 500.000 | 500.000 | 300.000 | 300.000 |
  | sau chia (giữ đã `COMMIT`; `310` đẩy tới) | 400.000 | nhãn vẫn 500.000 (nối lại giữa ván: 400.000 + 100.000) | 200.000 | 300.000 |
  | B hết bài, A còn 7 lá: hoá đơn 7.000, phế ⌊7.000 × 2%⌋ = 140 | 493.000 | `252.m` = 493.000, `mX` = −7.000 | 306.860 | `252.m` = 306.860, `mX` = +6.860 |

  `house_rake` +140. Tổng trước 800.000 = tổng sau 493.000 + 306.860 + 140.
- Hệ quả người chơi thấy (lead quyết, báo chủ dự án — §12): giữa ván, số dư khả dụng thấp hơn 100 lần cược — phần đó không cược ở
  Tài Xỉu được; và một người mà phần khả dụng tụt dưới 20.000 trong lúc giữ thì client của họ **chặn chat** tới hết ván.
- **Một tab sảnh không cùng tồn tại được với một ghế** (F35): tab sảnh nào đăng nhập socket game bài trong lúc tài khoản đang có
  ghế — mở mới, tải lại, hay nối lại sau rớt mạng — đều bị `lr` kéo vào bàn và giành ghế (§5.9). Chỉ một tab sảnh đã đăng nhập
  **từ trước** khi ngồi mới còn đứng ở sảnh, và nó hiện số khả dụng do `310` đẩy tới.
- Client không có chỗ hiện "mức tiền tối thiểu" ở bố cục ô (`mM` không được in — TS §4.1). Người chơi chỉ biết qua câu từ chối
  của `313` / JoinRoom.

### 5.8 Sảnh, ghép bàn, sổ ghế

Lệnh sảnh chạy trên socket sảnh (`serverId 0`), ở **bất kỳ màu nào**; chúng chỉ đọc DB (đệm ngắn) và không chạm actor nào.
**Lệnh sảnh cũng tới trên đường của slot, và được trả lời y như trên đường sảnh** (lead chốt 2026-10-10, theo S4 và S8): `310` ở
mỗi lần cảnh bàn hiện và một lần nữa khi danh sách bàn hiện lúc rời (ngay trước khi client đóng socket của slot); và — sau khi
client bị ném ra sảnh chính từ danh sách bàn (F34) — cả LogOut, LogIn, `300`, `313` lẫn JoinRoom kế tiếp: sảnh của client khi
đó chạy trên socket của slot. (Riêng **thông báo chưa đọc** vẫn chỉ được giao bằng `cmd 1` trên đường sảnh — dưới; trên đường
của slot nó tới người chơi bằng `mgs` của lần bấm ô đầu tiên, bước 1 của `313`.)

- **`300 {gid, aid}`** → `{cmd:300, rs:[…]}`. Mỗi dòng là một **bể** (mức cược, số ghế) đang có người, không phải một bàn:
  `{inc:0, gid, rid:<số bể>, b, sid:<slot đang phục vụ>, Mu, uC, mM:100×b, mMBI:0, MMBI:0, hpwd:false, hg:false}`. `uC` = số ghế
  đang ngồi của bể đó, đọc một lần mỗi 2 s cho mỗi `gid` (một truy vấn `GROUP BY` trên `card_seat` ⋈ `card_table`, dùng chung
  cho mọi người hỏi — như bảng xếp hạng P5). Chỉ các mức cược trong danh sách cứng của client; mọi dòng mang đúng `gid` đang
  hỏi (F22). Game chưa phục vụ ⇒ `rs: []` như hôm nay. Ngân sách riêng (10 lần liền, rồi 1/s), vượt thì bỏ (client tự hỏi lại).
- **`313 {gid, aid, b, Mu}`** — `Ordered`, ngân sách riêng theo người (5 lần liền, rồi 1/s), **luôn trả lời** (P4 §4.11: màn che
  không hạn chờ; vượt ngân sách, hàng việc đầy, chưa đăng nhập đều trả `mgs`). Thứ tự xét:
  1. người này có **thông báo chưa đọc** (`player_notice`) ⇒ trả `mgs` = câu thông báo, đánh dấu đã hiện; lần bấm sau mới xét tiếp;
  2. game đang đóng (`game.game_switch`: không có dòng, hoặc `open = false` — đọc từ bản đệm ngắn; phép kiểm thật là lần
     giữ) ⇒ `mgs`;
  3. `b` không thuộc mức được phục vụ, `Mu` ∉ {2, 4} ⇒ `mgs`;
  4. người này **đang có ghế** (sổ ghế): slot giữ bàn đó đang sẵn sàng ⇒ `ri` trỏ đúng bàn đó (`rid` thật, `sid` của slot giữ
     nó) — bấm ô nào cũng quay về bàn đang ngồi; slot đó không sẵn sàng (đang khôi phục, hoặc đã chết mà chưa được quét) ⇒ `mgs`
     "hệ thống bận" — không bao giờ `ri` tới một bàn chết;
  5. ví bàn của người này khác 0 mà không có ván sống (khoản kẹt) ⇒ `mgs`, một dòng Error;
  6. số dư đọc lúc đó < 100 × `b` ⇒ `mgs` nêu rõ số cần. Đây là phép kiểm để từ chối sớm; phép kiểm thật là giao dịch giữ;
  7. không slot nào đang phục vụ và sẵn sàng, hoặc slot đó đã đủ số bàn mở tối đa (`Tables:MaxOpen`, mặc định 6.000) ⇒ `mgs`
     "hệ thống bận";
  8. ⇒ `{cmd:313, ri:{rid:<số bể>, sid:<slot>, gid, b, Mu}}`.
- **Số bể.** `ri.rid` là một số thuộc dải riêng (từ 2.000.000.000 — `card_table.id` có `CHECK` nhỏ hơn mức đó), mã hoá `(gid, mức
  cược, số ghế, tạo-mới?)`. Client gửi lại đúng số đó trong JoinRoom; máy chủ bàn ghép bàn rồi trả **số phòng thật** ở chỉ số 3
  của câu trả lời, và client lấy số đó làm `roomId` (F25). Nhờ vậy việc ghép bàn nằm trọn trong host giữ bàn — sảnh không cần biết
  bàn nào còn chỗ, và không có "giữ chỗ" nào xuyên tiến trình để mà hết hạn.
- **`308 {gid, aid, b, Mu, pwd, iJ}`** — như `313`, số bể mang cờ "tạo mới": người gọi được một bàn trống và làm chủ bàn; người
  khác vẫn được ghép vào (bàn công khai). `pwd` khác rỗng ⇒ `mgs` (bàn mật khẩu chưa có).
- **`307`** — bố cục của TLMN không có nút nào gửi nó (TS §4.1); nếu tới ⇒ `mgs`.
- **`303 {rid}`** (danh sách mời) ⇒ luôn `{cmd:303, us:[]}`: client gỡ màn che và hiện "Không có người ở sảnh chờ!" (không mời
  chơi ở bản đầu). **`304`** ⇒ bỏ (không có màn che nào chờ nó).

**`cmd 100` sau mỗi `LogIn` của zone `Simms`.** Thêm đúng **một** câu lệnh (dòng ghế đang mở ⋈ bàn ⋈ slot, cộng các thông báo
chưa đọc), chạy **trong cùng lượt cửa DB** với lần đọc số dư mà `LogIn` vốn đã làm — không thêm một lần xin giấy phép nào (bài
học V16, §2.4):
- Có dòng ghế đang mở và slot giữ bàn đó đang sẵn sàng ⇒ thêm `lr:{rid, sid, gid}`. Không ⇒ **không có `lr`** (và không bao giờ
  có `lg`). Luật: **chỉ gửi `lr` khi JoinRoom chắc chắn được nhận hoặc được kết thúc dứt khoát** — trong bàn, một JoinRoom bị từ
  chối là bàn trắng mãi (F25).
- Hệ quả đã biết của `lr` ở sảnh: mọi lần đăng nhập ở cảnh sảnh trong lúc có ghế đều kéo tab đó vào bàn (F35, §5.9).
- **Thông báo chưa đọc chỉ được giao trên đường SẢNH**: mỗi cái thành một `[5,{cmd:1,mgs}]` xếp sau `100` / `104`, và được đánh
  dấu đã hiện khi khung vào hàng gửi. Ở đó nó là một toast 2,5 s ở sảnh hoặc ở danh sách bàn (F32). Trên **đường của slot** không
  bao giờ giao thông báo: `cmd 1` tới cảnh bàn ngay trước khi client bỏ bàn thì bị lần đổi cảnh giết (F31), còn một khung `[4]`
  mang câu chữ có thể tới khi client đã ở danh sách bàn và ném nó ra sảnh chính (F34).

**Người chơi đọc được gì sau khi host chết** (cả chuỗi đã thấy chạy ở phép thử S7, hai bộ mã; các con số là sàn — trình duyệt và
server cùng máy):
1. Socket bàn rơi. Client thử lại đường của slot đúng một lần sau 0,55–2,5 s, rồi 10,0 s một lần, cùng URL (F36). **Trong lúc
   đó bàn trông như còn sống**: đồng hồ lượt vẫn chạy, nút bấm được, cú bấm bị client bỏ im lặng (socket đã đóng); không màn
   che, không câu chữ nào.
2. Chừng nào slot đó chưa khôi phục xong (`ready_at` trống), socket tới đường của slot **được nhận, và `LogIn` của nó bị GIỮ,
   chưa trả lời** (lead chốt 2026-10-10, thay cho "đóng 1012 ngay lúc mở" của bản trước — §5.9). Ping của socket đó được trả
   lời nên client giữ đúng **một** socket và không thử lại (đã thử 26 s). **Không lần đọc DB nào của `LogIn`** — phiên, số dư,
   sổ ghế, thông báo — chạy trước khi cửa bàn mở: người chơi không bao giờ nhận một `cmd 100` "không có `lr`" **trước** khi
   tiền của họ về và thông báo của họ được ghi, và đàn socket quay lại không tranh DB với việc khôi phục. Giữ tối đa **20 s**;
   quá hạn ⇒ đóng 1012, client thử lại sau ~10 s và lại được giữ.
3. Khôi phục xong (ước 5–10 s, đo ở M3): `LogIn` đang giữ được trả lời ngay — `[1,true]`, `cmd 100` **không `lr`** ⇒ client xoá
   trắng bàn (`initUI`) rồi bỏ bàn về danh sách bàn (F9). Người chơi nhìn **bàn trắng 1,2–2,4 s** (bộ nạp cảnh của client; có
   lượt 4 s) rồi mới thấy danh sách bàn; 0,28–0,40 s sau đó client tự mở lại socket sảnh (GPM:138-152).
4. Lần đăng nhập đường sảnh đó mang thông báo thành `cmd 1` ⇒ toast ở danh sách bàn, bật 0,36–0,54 s sau khi danh sách bàn
   hiện và **đọc được 2,07–2,15 s**: "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ." (hoặc câu
   "bàn đã đóng…" cho người không có ván đang sống). Số dư đã đúng. Bấm ô là vào bàn mới; nếu vì lý do nào đó thông báo chưa
   được giao thì chính lần bấm đó hiện nó (bước 1 của `313`) — lối này cũng đã thấy chạy: đọc được 2,09–2,13 s.
- **Người chơi chờ bao lâu** (S7, khôi phục mất 8 s): `LogIn` được trả lời đúng lúc khôi phục xong (8,00–8,01 s), danh sách bàn
  hiện sau **9,4–10,4 s**. Nếu phải đóng 1012 (cách của bản trước; nay chỉ còn sau 20 s): được trả lời sau 10,6–11,4 s, danh
  sách bàn sau 12,5–13,3 s. Mức lợi của việc giữ = (lần thử nhanh + 10 s) − thời gian khôi phục: 2–4 s, và một socket thay vì
  một socket mới mỗi 10 s. So với ~4 s của một lần `kill` ở P4, đó vẫn là cái giá phải nói — và **trang trợ giúp phải nói điều
  người chơi thấy** (câu 10): bàn đứng như đang chơi nhưng bấm không ăn, rồi bàn trắng một hai giây, rồi danh sách bàn và câu
  "ván đã bị huỷ".
- Việc **nhận** socket vẫn qua phép kiểm `wsToken` như mọi socket (`RealtimeEndpoints.cs:161-226`: một truy vấn qua cửa DB của
  cổng) — một lần cho mỗi client trong cả lúc chờ, thay cho không lần nào của cách đóng-ngay; M3 đo nó (P6.3a chưa đo được: bước đó không có VPS và kho thật) và, nếu nó
  tranh DB với việc khôi phục, dời phép kiểm đó ra sau lúc cửa mở.

**Ghép bàn trong host** (lúc JoinRoom mang số bể): bàn cùng (gid, mức cược, số ghế) còn chỗ — ưu tiên bàn đang **chờ** (đông
nhất trước), rồi bàn đang chơi (người mới ngồi xem tới ván sau), không có thì mở bàn mới. Cờ "tạo mới" ⇒ luôn mở bàn mới.
Nhiều lần bấm cùng một bể **cùng lúc** mà bể chưa có bàn còn chỗ: lần đầu mở bàn, các lần kia **chờ đúng lần mở đó** và vào
bàn ấy (bộ sinh tải P6.8 bắt được: trước đó mỗi người một bàn trống cùng mức cược) — một lần ghi DB cho cả nhóm; mở không được
⇒ cả nhóm "hệ thống bận" (`TableRooms.MatchAsync`). Một lần mở chỉ nhận **đúng số ghế của bàn**: lần bấm thấy mọi chỗ của lần mở
đang chạy đã có người nhận thì mở bàn kế. Một bàn hết chỗ vì những người bấm cùng lúc **không bao giờ** là lý do trả "bận" —
sang bàn kế, hoặc bàn mới (bầy N lần bấm ⇒ ⌈N / số ghế⌉ bàn; staging: 100 trên 200 người đọc "bận" trước khi sửa). "Bận" chỉ
còn cho giới hạn thật: trần số bàn của slot, kho không trả lời, slot thôi nhận ghế, ba bàn đóng ngay dưới tay hay chỗ còn dòng
trong DB (FC2-1).

**Sổ ghế — MỘT giao thức ghi** (mối nối thứ nhất được đóng băng ở P6.0, cùng hợp đồng của kho tiền). DB là sự thật của "ai ngồi
đâu"; ai ghi nó, trước hay sau bộ nhớ của actor, và hỏng thì sao, được định ở đây một lần cho mọi luồng việc.

| | Thêm ghế (và mở bàn) | Bớt ghế (và đóng bàn) |
|---|---|---|
| Thứ tự | **DB trước, bộ nhớ sau** | **bộ nhớ trước, DB sau** |
| Ai ghi | vòng VIỆC của socket đang xin ngồi (nó vốn được phép chờ DB, như `LogIn`) | `RegistryWriter` — một vòng được giám sát mỗi host, **ít nhất một lần**, theo thứ tự từng bàn |
| Các bước | (1) xin actor một **chỗ giữ trước**: actor chọn số ghế, đánh dấu, trả lời ngay — không chờ gì; chỗ giữ trước không ai thấy, không được chia, tự hết hạn sau 5 s; (2) `INSERT card_seat` (kèm rào host và `card_table.status = 1`), mở ví bàn nếu chưa có; (3) báo actor `Confirm` ⇒ ghế thành thật, socket được gắn, `[3,true]` + `202` | (1) actor gỡ ghế khỏi bộ nhớ và nói với người chơi ngay trong lượt; (2) đưa `SeatEnded(dòng ghế)` cho `RegistryWriter` — không chờ; (3) bộ ghi chạy `UPDATE … SET left_at … WHERE id = $1 AND left_at IS NULL`, thử lại mãi (có độ lệch) tới khi câu lệnh được **trả lời**; 0 dòng hay 1 dòng đều là xong |
| Hỏng thì | trùng `uq_card_seat_player` ⇒ người này đang ngồi bàn khác ⇒ nhả chỗ giữ trước, từ chối; DB lỗi / chậm ⇒ nhả, trả "hệ thống bận"; **chỗ đó đã có dòng mở** (`Seating.PlaceTaken`: một lần gỡ còn trên đường tới DB, hay một dòng bộ ghi còn đang tìm) ⇒ nhả, rồi **hỏi bàn kế** — chỉ trả "hệ thống bận" khi không bàn nào nhận được (FC2-1: trước đó mọi người của bể bị ghép vào đúng bàn ấy và đọc "bận"); kết quả `INSERT` **không rõ** (`Seating.Unknown`) ⇒ dòng có thể đã có mà **không ai biết mã của nó**: vòng VIỆC nhả chỗ giữ trước, đưa `SeatMayExist(bàn, ghế, người)` cho bộ ghi — bộ ghi **đi tìm**, theo đúng luật dọn rác (đoạn "Phép tìm" dưới) — rồi từ chối; `Confirm` tới muộn hơn hạn ⇒ `SeatEnded(mã dòng vừa chèn)` rồi từ chối | DB sập 20 s ⇒ dòng ghế mở thêm 20 s; người chơi chưa ngồi bàn khác được (DB sập thì không ai ngồi được); DB về là bộ ghi làm nốt. Host dừng ⇒ bộ ghi xả hết hàng trong phần thời gian của bước xả; host chết ⇒ khôi phục đóng mọi dòng ghế của epoch cũ (§5.16) |

- **Một lần ngồi là một DÒNG ghế** (sửa đổi 2 của mối nối, điểm 1; vòng soát FC-2). `Seating.Seated` mang **mã dòng** vừa
  chèn; ghế trong bộ nhớ giữ mã đó suốt đời nó; mọi lệnh kết thúc — `IRegistryWrites.SeatEnded`, `EndSeatAsync` — nêu **mã
  dòng**, không nêu `(bàn, ghế, người)`. Khoá ba ô đó không phân biệt được hai lần ngồi của cùng một người vào cùng một
  chỗ: một lệnh gỡ của lần ngồi cũ còn trên đường tới DB sẽ kết thúc dòng của lần ngồi **mới** — người chơi ngồi trong bộ
  nhớ mà không còn dòng, và lần giữ kế từ chối cả bàn (`NoOpenSeat`). `SeatKey` chỉ còn nói "ngồi ở đâu".
- **Bất biến:** ghế có trong bộ nhớ ⇒ có dòng ghế đang mở (thêm thì DB trước; bớt thì bộ nhớ trước). Chiều ngược lại có thể sai
  **tạm thời** — dòng mở mà không có ghế (bớt ghế đang chờ ghi; chết giữa `INSERT` và `Confirm`). Đó là **rác**, và luật dọn rác
  **khoá theo DÒNG ghế**: host giữ bàn, khi được hỏi về dòng ghế của người P (lúc `LogIn` trên đường của slot, lúc JoinRoom
  với `rid` thật, lúc `313`), hỏi bàn đó có **giữ đúng mã dòng ấy** không (hoặc đang giữ một chỗ giữ trước cho P) — không
  thì kết thúc dòng **đồng bộ, ngay trong lượt của socket đó**, rồi trả lời như người không có ghế. Một dòng của **cùng
  người, cùng bàn** mà không ghế nào giữ vẫn là rác. Người chơi không bao giờ kẹt ngoài mọi bàn lâu hơn một lần hỏi.
  Câu hỏi đó nằm ở **một** chỗ: `TableDirectory.HeldAs(dòng)` → không ai giữ / một ghế giữ / đang có chỗ giữ trước /
  **không phải của host này** (`RowHeld.NotOurs`).
  **Luật dọn rác chỉ áp cho dòng của slot này DƯỚI EPOCH NÀY** (soát cổng P6.3a, lead chốt 2026-10-11). Dòng của slot
  này dưới **epoch khác** không phải của host này để kết thúc: epoch **cũ hơn** là việc của lượt quét (nó kết thúc dòng
  cùng với điều nó nợ người chơi của bàn đó); epoch **mới hơn** nghĩa là host này đã bị thay — đó là ghế đang sống của
  host mới, kết thúc một dòng là để lại một ghế trong bộ nhớ của host đó mà không còn dòng (lần giữ kế từ chối cả bàn).
  Với dòng như vậy, và dòng của slot khác: **không ai ở đây kết thúc nó** — lần đăng nhập được trả lời như người không có
  bàn **ở đây** (slot khác thì vẫn được chỉ sang slot đó khi nó sẵn sàng), lần bấm ô đọc câu e ("đang ngồi ở một bàn
  khác") tới khi dòng được bên có quyền kết thúc, phép tìm của bộ ghi coi như xong. Theo trình tự khởi động đã thiết kế
  (chiếm slot → quét epoch cũ → mới phục vụ), một host đang phục vụ không gặp dòng epoch cũ nào; gặp thì là lượt quét sót
  — việc của kho và của người vận hành, không phải việc khung tự xoá.
- **Phép tìm (`SeatMayExist`) — MỘT luật, chính là luật dọn rác** (vòng soát FC2-1; lead chốt 2026-10-10). Khoá
  `(bàn, ghế, người)` chỉ nói **tìm ở đâu**, không bao giờ nói kết thúc dòng nào: dòng đang mở tìm thấy ở đúng chỗ đó có
  thể là **lần ngồi MỚI** của chính người ấy (họ bấm lại, luật dọn rác đã kết thúc dòng cũ, họ ngồi lại đúng ghế) — kết
  thúc nó là FC-2 đi cửa sau. **Một lượt tìm**, đúng thứ tự: bộ ghi **đọc** dòng ghế đang mở của người đó
  (`ReadStandingAsync`), rồi hỏi bộ nhớ **một** câu về **đúng mã dòng ấy** (`HeldAs`): dòng chỉ bị kết thúc, **theo mã
  dòng**, khi **không ghế nào trong bộ nhớ giữ mã đó VÀ người đó không có chỗ giữ trước ở bàn đó**.
  **Phép tìm không bao giờ bị bỏ**: nó được hỏi lại tới khi có câu trả lời, và chỉ ba điều là câu trả lời — (i) lượt
  tìm đã **kết thúc** một dòng (DB đã trả lời); (ii) dòng đang mở của người đó là **một lần ngồi** (một ghế giữ mã ấy;
  mỗi người có nhiều nhất một dòng mở, nên không còn gì để tìm); (iii) người đó **không có** dòng mở ở bàn đó **và**
  không lần thử nào của `INSERT` ấy còn `COMMIT` được (kho chặn thời gian sống của một lần thử — con số do P6.2a nêu;
  chưa hết quãng đó, "không có dòng" chưa phải câu trả lời). Mọi trường hợp khác — lần đọc hay lần kết thúc chưa được
  trả lời, người đó **còn chỗ giữ trước** ở bàn đó — thì phép tìm ở lại.
  **Cái gì chặn nó:** chỗ giữ trước sống tới lượt kế của bàn (lệnh nhả nằm trong làn của bàn; đồng hồ của chính nó hết
  sau 5 s) hoặc tới khi bàn đóng; bàn chỉ không có lượt khi đang chờ tiền của chính ván mình — lâu bằng lúc sổ cái vắng
  mặt, không hơn; lúc host dừng thì bàn đóng trước khi bộ ghi xả hàng, nên không còn chỗ giữ trước nào. Lệnh nhả được
  gửi **trước** khi phép tìm được giao: với bàn rảnh, chỗ giữ trước đã hết trước khi ai kịp tìm; với bàn đang đứng chờ
  sổ cái, **phép tìm chờ nó**. Bốn chỗ nói đúng một điều này: đoạn này, lời của `Seating.Unknown` trong hợp đồng kho,
  lời của `IRegistryWrites.SeatMayExist`, và bộ ghi giả của test (`RecordingWrites.LookAsync`); bộ ghi thật
  (`RegistryWriter`, P6.4b) làm đúng lượt tìm đó — đoạn "Bộ ghi sổ ghế như đã cài" dưới.
  Hai test đỏ của vòng soát: phép tìm tới **sau** khi người chơi đã ngồi lại đúng chỗ ⇒ dòng mới còn nguyên, ván kế được
  chia; phép tìm gặp chỗ giữ trước của chính lần vào bàn đó (bàn đang đứng trong lần giữ) ⇒ được hỏi lại và kết thúc
  dòng mà người vắng mặt không phải quay lại hỏi, người kế vào bể ngồi đúng ghế ấy.
- **Bộ ghi sổ ghế như đã cài** (`RegistryWriter`, P6.4b). Bàn và `TableRooms` chỉ **giao việc** — `SeatEnded(mã dòng)`,
  `TableClosed(bàn)`, `Reported(dòng báo quây)`, `SeatMayExist(bàn, ghế, người)` — rồi đi tiếp; chỉ vòng của bộ ghi nói
  chuyện với DB.
  **Ít nhất một lần, đúng thứ tự giao, không bao giờ bỏ.** Mỗi lúc một câu lệnh, cũ nhất trước: bàn giao các ghế của nó
  trước dòng của chính nó, nên dòng bàn đóng sau dòng ghế cuối. Câu lệnh **không được trả lời** thì gửi lại **chính nó**
  sau một quãng nghỉ gấp đôi dần (200 ms → 3 s, có độ lệch), và mọi việc giao sau **chờ sau nó**: DB không trả lời câu
  này thì cũng không trả lời câu kế, và thứ tự "ghế trước, bàn sau" không bị đảo. "Được trả lời" là xong, dù trả lời
  gì (0 dòng hay 1 dòng). Một dòng báo quây gửi lại có thể được ghi hai lần — chấp nhận.
  **Phép tìm đứng riêng**: nó không có mã dòng để nêu và câu trả lời của nó có thể chưa tồn tại, nên nó không giữ chân
  việc nào giao sau nó; mỗi phép tìm tự được hỏi lại (1 s → 5 s) tới khi có một trong ba câu trả lời ở trên. "Không có
  dòng" là câu trả lời **đúng vào lúc** quãng "một lần thử `INSERT` còn `COMMIT` được" hết, không muộn hơn một nhịp —
  `TablePolicy.SeatInsertMayCommitFor`, **30 s, con số TẠM**: kho (P6.2a) nêu con số thật (điều 10 của danh sách ở §9).
  **Số đo và log:** `tables.registry.pending` (đang chờ ghi + đang tìm), `tables.registry.resends{what}`; một dòng Warning
  ở lần gửi lại thứ 1, 2, 4, 8… của cùng một câu lệnh. Vòng kết thúc vì lỗi thì ghi **một** dòng Error và để lỗi đi tiếp
  tới bên giám sát nó — P6.6 phải **dừng host**: không bao giờ để một host có ghế đã bỏ trong bộ nhớ mà còn mở mãi trong DB.
  **Lúc host dừng:** `WhenWrittenAsync` hoàn thành khi mọi việc **đã giao tới lúc đó** đã được ghi — bước xả chờ nó, sau khi
  các bàn đã đóng. Phép tìm không được chờ: cái còn lại là việc của lượt quét epoch cũ ở lần khởi động kế.
  **Chưa có ở bước này (P6.6):** dịch vụ chạy và giám sát vòng đó, chỗ của nó trong trình tự dừng host, và nối vào DI
  (cùng hai thứ host trao cho mọi bàn: `TableServices.ChatLine` — bắt buộc — và `TableServices.GameIsOpen`).
- **V35 ở mức khung** (P6.4b; `TableRoomsTests`, nhóm "The seat book under faults": bàn, `TableRooms` và bộ ghi **thật**
  trên kho giả tiêm lỗi; từng lượt của bộ ghi do test bấm, trên đồng hồ giả). (i) Sổ ghế **không trả lời 20 s**: một ván
  vẫn nhận nước đi, hết đồng hồ và **quyết toán**; ghế rời trong lúc đó mất khỏi bộ nhớ ngay, dòng của nó còn mở, và được
  kết thúc trong **một quãng nghỉ dài nhất của bộ ghi (3 s)** sau khi sổ ghế trả lời lại; người đó ngồi được bàn khác.
  (ii) Lỗi ở **từng** câu lệnh — mở bàn, chèn ghế (không áp), chèn ghế (đã áp, mất câu trả lời), kết thúc ghế, đóng bàn —
  mỗi ca: trong **quãng nghỉ đầu (200 ms)** sổ và bộ nhớ khớp nhau — không dòng ghế mở nào mà không ghế nào trong bộ nhớ
  giữ, không ghế nào thiếu dòng mở, dòng bàn mở đúng khi host còn giữ bàn — và cả hai người ngồi lại được. (iii) Socket
  **chết giữa `INSERT` và `Confirm`** (bàn đang đứng trong lần giữ): dòng vừa chèn được kết thúc theo mã dòng **trong lúc
  bàn còn đứng** — bộ ghi không hỏi bàn nào —, lời xác nhận không ai chờ không tạo ra ghế, người đó ngồi bàn khác ngay.
  (iv) Host dừng: ba ghế và hai bàn được giao; `WhenWrittenAsync` chỉ hoàn thành khi câu lệnh lúc đầu không được trả lời
  cũng đã ghi xong; mỗi bàn đóng sau ghế của nó. (v) FC2-6: dòng nằm giữa `INSERT` và `Confirm` được giữ **chỉ bằng chỗ
  giữ trước** — một lần đăng nhập và một lần bấm ô của chính người đó không kết thúc gì.
  **Để lại:** "giết **host** giữa `INSERT` và `Confirm`" là việc của **lượt quét epoch cũ** của kho thật (P6.2a): dòng
  của epoch khác **không** được khung kết thúc (đoạn "Luật dọn rác chỉ áp cho… epoch này" trên; test
  `An_open_row_of_this_slot_under_another_epoch_is_left_alone_…`) — chạy nó trên PostgreSQL là P6.L;
  "lần giữ từ chối khi một ghế được chia không có dòng mở" là phép kiểm của kho (kho giả đã từ chối `NoOpenSeat`).
- **Điều ai cũng đọc được của một bàn (`Glance`) nói ngay khi một ghế bị lấy đi** (FC-4): actor công bố lại nó tại **mỗi** lần
  gỡ ghế — kể cả lần gỡ nằm giữa một lần chia (một ghế bị từ chối ở lần giữ, rồi bàn chờ lần giữ kế) — nên cổng không bao giờ
  thấy "còn ngồi" cho một người vừa đọc khung rời bàn. Nó nêu: ai đang ngồi, ai đang được giữ chỗ, **các mã dòng bàn còn
  giữ**, và trong số đó các dòng **đang rời**.
- **Ghế mà người chơi đã RỜI giữa ván** (game cho phép ghế của ván rời đi — không phải TLMN): chỗ và dòng ghế **ở lại tới khi
  ván quyết toán xong** (tiền giữ của ghế còn trong ván; kết thúc dòng sớm thì lần ngồi kế của người đó thấy ví bàn "kẹt").
  Nhưng với người chơi, ghế đã hết từ câu trả lời "đã rời": bàn **không** tính họ là đang ngồi (cổng không coi socket của
  họ là ghế bị gắn nhầm), `cmd 100` **không** mang `lr` về bàn đó, một JoinRoom về đó bị từ chối như người không có ghế,
  còn dòng ghế thì **không** bị coi là rác (FC-9).
- **Giao dịch giữ khẳng định lại** rằng mọi ghế được chia có dòng ghế đang mở ở đúng bàn (§5.6): "một bàn mỗi tài khoản" được
  kiểm cả ở nơi tiền bị giữ, không chỉ ở nơi người ta ngồi. Lệch là lỗi bàn.
- **Ván đang chơi được chờ gì:** giao dịch giữ và giao dịch quyết toán của chính nó. **Không bao giờ chờ:** `INSERT` / `UPDATE`
  của sổ ghế (người mới vào bàn đang chơi, ghế vắng bị gỡ, người rời trong pha kết quả), dòng `card_report` của `106` (actor trả
  lời ngay, dòng đi qua `RegistryWriter`), thông báo, số dư để hiện. `Reserve` tới lúc actor đang chờ sổ cái thì nằm trong làn —
  người **xin ngồi** chờ (tối đa 5 s rồi "hệ thống bận"), ván thì không.

### 5.9 Cổng — loại khung 3 / 4 / 5 và định tuyến theo phòng

Đây là chỗ khung **phải sửa cổng**, và là **mối nối thứ ba được đóng băng ở P6.0**: bảng định tuyến theo phòng, `SeatWatch` theo
lần gắn, và phép so người nhận.

- **Socket tới đường của slot S, rơi vào host của slot X — một luật trả lời, quyết trước mọi lần đọc DB của người chơi:**

  | Tình huống | Trả lời |
  |---|---|
  | X = S, cửa bàn đã mở | phục vụ |
  | X = S, cửa bàn chưa mở (đang khôi phục) | **nhận socket, giữ `LogIn` chờ** tới khi cửa mở — tối đa **20 s**, rồi **đóng 1012** (lead chốt 2026-10-10 theo S7). Chỗ nào còn đóng: với trình duyệt, một `503` trước khi nâng cấp cho **cùng nhịp thử lại** — trang đọc mã 1006 thay vì 1012, client không phân biệt (S7) |
  | X ≠ S, slot S còn tiến trình giữ (`incarnation` có giá trị — nhịp tim mới hay cũ) | **đóng 1012**: socket đi lạc (Caddy chuyển sang màu dự phòng), hoặc S đang khởi động lại, hoặc S đã chết mà chưa được quét; client thử lại đúng đường đó |
  | X ≠ S, slot S không còn ai giữ (`incarnation` trống) nhưng **chưa quét xong** (`ready_at` trống: vừa bị rào, `TableReaper` đang huỷ-hoàn) | **giữ `LogIn` chờ** như dòng 2 (tối đa 20 s, rồi 1012) — không ai được trả lời trước khi tiền và thông báo của họ sẵn sàng; quét xong thì chính host này trả lời (dòng dưới) |
  | X ≠ S, slot S không còn ai giữ và **đã quét xong** (đã nghỉ xong và thoát sạch, hoặc `TableReaper` đã làm xong) | trả lời `LogIn`; `cmd 100` không `lr` ⇒ client còn giữ URL của một slot đã tắt về được danh sách bàn (F9) rồi tự mở lại URL sảnh |

  **Giữ `LogIn` chờ** (dòng 2 và dòng 4): socket được nhận, ping của nó được trả lời — nên client giữ đúng **một** socket và không
  thử lại — còn khung `LogIn` nằm chờ: không lần đọc DB nào của `LogIn` chạy trước khi slot quét xong (§5.8). Quét xong ⇒ `LogIn`
  được xử ngay, theo dòng 1 hoặc dòng 5. Dòng 3 **không** giữ: host X không bao giờ trả lời được thay cho một slot đang có tiến
  trình khác giữ, nên giữ ở đó chỉ làm client tới đúng host muộn hơn. Ở mối nối cổng (sửa đổi 2, điểm 7): `ITableDoor.AnswerFor`
  trả **`SlotPathAnswer.HoldLogIn`** cho dòng 2 và dòng 4 — cổng hỏi lại nó trong lúc giữ, và không đọc DB cho `LogIn` đó trước
  khi câu trả lời đổi —; `CloseForNow` chỉ còn nghĩa của dòng 3 (slot **khác** mà một tiến trình đang giữ); `Serve` là dòng 1,
  `ServeWithoutTables` là dòng 5.

  Host đọc dòng `card_host` của slot kia từ bản đệm ≤ 1 s. "Slot sẵn sàng" ở mọi chỗ của bản này = có `incarnation`, có `ready_at`, nhịp
  tim không cũ quá 6 s (ngưỡng định tuyến; việc rào vẫn theo 60 s và hai lượt nhìn, §5.16). Không bao giờ có `[3,true]` cho một bàn của slot khác — đúng dạng lỗi
  "socket nối nhầm máy chủ" của hệ cũ, được chặn ở server (V16).
- **Cổng nợ lõi khung điều gì** (bốn câu của mối nối thứ ba, viết lại ở sửa đổi 2 sau vòng soát lõi khung; P6.3a cài và test):
  1. **`Tell` / `TellSnapshot` / `Seal` / `Cancel` không bao giờ ném.** Bàn kể trọn một bước trong một hơi; một lần ném ở giữa
     để lại bước kể dở và ván chưa được thay.
  2. **Khung cuối của `Seal` cũng bị quãng lặng giữ lại** như mọi khung khác. Bàn gỡ một ghế mà không biết quãng lặng sau
     ảnh chụp của ghế đó đã hết chưa (ghế bị gỡ ở cuối pha kết quả mà nó vừa vào lại; bàn đóng ngay sau một lần vào); một
     khung rời bàn vượt quãng lặng thì trang bị ném ra **sảnh chính, không câu chữ nào** (S8-b2).
  3. **Watch của một JoinRoom KHÔNG được trả lời `Joined` là watch CHẾT** (`Tell` trả `false` từ đó), không chỉ là bị quên:
     bàn có thể đã gắn nó trước khi lần vào hỏng.
  4. **Một `Joined` tới nơi thì socket đã mất ⇒ cổng báo `Detached(lần gắn đó)`**: bàn đã trả lời, và ghế đang gắn với nó.
  Và điểm 6 của sửa đổi 2: watch nói **`SinceLastPing`** — bao lâu kể từ ping gần nhất của socket (khung loại 7; chưa ping thì
  kể từ lúc mở), `MaxValue` khi watch đã chết. Lõi khung **không** tự đo thời gian nào cho việc này.
- **Gắn socket–ghế (`RoomBinding`).** Một socket (zone `Simms`) gắn với tối đa **một** ghế; một ghế gắn với tối đa **một**
  socket. Mỗi lần gắn là một đối tượng mới, có `SeatWatch` của riêng nó (§5.4). **Socket mới luôn thắng**: ghế đang gắn socket
  khác thì lần gắn cũ bị huỷ (watch của nó chết cùng các khung đang chờ), lặng lẽ — không gửi gì cho socket bị thay: báo nó "rời
  bàn" sẽ làm hai tab giành ghế qua lại vô tận (cùng dạng với vá client #4 của P4). **Gỡ gắn xoá cờ sẵn sàng của ghế** (§5.10).
  Một lần gắn kết thúc theo đúng hai cách: *bị thay hoặc mất phiên* ⇒ watch bị huỷ, khung đang chờ bị bỏ; *server gỡ ghế* ⇒
  actor đặt khung rời bàn làm **khung cuối** rồi khép watch — các khung đang chờ (kể cả `252`) vẫn đi đúng thứ tự, khung rời bàn
  đi sau cùng, và từ lúc khép không khung nào của bàn tới socket đó nữa.
- **Hai tab.** Tab thứ hai (mở mới, hay một tab sảnh cũ nối lại) nhận `lr` và tự vào bàn (F35) ⇒ nó giành ghế; tab đầu còn socket
  sống nhưng không gắn. Nếu người chơi đang nhìn tab đầu thì lượt của họ sẽ trôi — nên: **một lệnh phòng tới từ socket không gắn
  của chính người đang có ghế ở bàn đó ⇒ đóng socket đó (1012)**. Client của tab đó nối lại, nhận `lr`, vào lại và giành ghế bằng
  đường đã chứng minh. Chỉ xảy ra khi người chơi tự bấm, nên không có vòng giành qua lại (S10: đúng từng bước; ba quãng 12 s
  không một JoinRoom thừa). Cú bấm làm socket bị đóng thì **mất**: người chơi bấm lại.
  - **Hai ca KHÔNG đóng socket — lệnh bị bỏ và đếm** (lead chốt 2026-10-10):
    (i) socket **vừa bị server gỡ gắn** (ghế bị gỡ, bàn đóng): client còn giữ socket của slot 1,5–2,6 s sau khung rời bàn, bàn
    còn hiện nguyên 0,8–1,4 s đầu và lệnh người chơi bấm trong lúc đó vẫn tới (S8, đã thấy `253`). Ghế đã gỡ nên người đó không
    còn ghế ở bàn: đó là lệnh của một socket không gắn bàn nào — bỏ, đếm. Một 1012 ở đây làm client nối lại giữa lúc nó đang
    đổi cảnh.
    (ii) socket mà **JoinRoom của chính nó cho ghế đó đang chờ trong làn**: sau một lần nối lại trong pha kết quả, đồng hồ kết
    ván cũ của client gửi `cmd 5` trên socket mới **trước** `202` (S9-c) — đóng nó là thêm một vòng nối lại vô ích. (Khung `[4]`
    cùng nguồn gốc đã có ở dòng 4 của bảng §5.12.)
  - Luật 1012 là chuyện của **hai cửa sổ cùng hiện**. Khi người chơi **đổi tab** trong một cửa sổ, tab được quay lại tự hành
    động trước mọi cú bấm (S10): theo mắt nó bàn đang chờ ⇒ nó gửi `[4]` từ socket không gắn (dòng 3 bảng §5.12 trả
    `[4,true,0,0,0,""]`; nó về danh sách bàn; bấm ô thì `313` dẫn nó về đúng ghế) — **kể cả khi ghế đang giữa ván** mà tab đó
    chưa thấy ván; theo mắt nó đang chơi ⇒ nó tự đóng socket, nối lại và giành ghế, không cần ai bấm.
- **`[3,"Simms",rid,pwd]`** (`Ordered`, ngân sách theo người): zone chưa đăng nhập ⇒ `[3,false,0,0,<câu D3-e của P4>]` **chỉ khi `rid` là số bể**; với mã bàn thật thì đóng socket `1012`
  (trang đang ở bàn không đọc lời từ chối và sẽ đứng trắng — P6.3a, người dẫn chấp nhận).
  - `rid` là số bể ⇒ ghép bàn rồi giao thức thêm ghế (§5.8). Trước đó: game đang đóng, slot không ở trạng thái phục vụ (đang
    nghỉ dần, hoặc chưa được đổi sang), ví bàn khác 0, số dư thật < 100 × `b` ⇒ `[3,false,…]` kèm câu chữ (client đang ở danh
    sách bàn: hiện toast rồi nối lại sảnh — TVC:496-507).
  - `rid` thật ⇒ chỉ nhận khi người này **có ghế trong bộ nhớ** ở bàn đó (nối lại): gắn lại, **không** kiểm số dư (hệ cũ kiểm
    trước khi gắn lại ⇒ thua xong không vào lại được ván của chính mình). Có dòng ghế mà không có ghế trong bộ nhớ ⇒ rác: kết
    thúc dòng rồi **đóng socket (1012)** — lần nối lại kế nhận `cmd 100` không `lr` và về danh sách bàn.
  - **Một `rid` thật không bao giờ nhận `[3,false]`** (lead quyết 2026-10-10; `RoomJoin.Close` ở mối nối cổng): trang gửi
    JoinRoom với số phòng thật có thể đang ở **cảnh bàn** (nối lại tại chỗ; ghế vừa bị gỡ giữa `cmd 100` và JoinRoom), nơi câu
    trả lời JoinRoom không được đọc (BFS:158-160) — một lời từ chối là bàn trắng mãi; đóng thì nó thử lại và `cmd 100` nói
    thật. Vậy mọi lần vào lại **không nhận được** — ghế không còn; actor không trả lời trong 5 s vì đang chờ một lần giữ /
    quyết toán chậm; làn đầy; vượt ngân sách; phòng của slot khác — đều là **đóng socket**. Lời từ chối `[3,false,…]` chỉ dành
    cho JoinRoom mang **số bể**. Câu w ("Bàn đã đóng.") vì thế không còn đi bằng `[3,false]`; nó chỉ còn là một câu thông báo.
  - Thành công ⇒ **`[3,true,0,<rid thật>,""]` rồi luôn luôn một `202`** (bài học hệ cũ: vào-bàn-được mà không có `202` là bàn vô
    hình). JoinRoom lặp lại cho bàn mình đang gắn ⇒ trả lời và ảnh chụp lần nữa (client có đường gửi hai lần).
- **`[4,"Simms",rid]`** (`Ordered`): §5.12. Mọi câu trả lời có **đủ 6 phần tử, chỉ số 5 là chuỗi**. Chỉ có **hai** câu trả
  lời và một lối thứ ba: `[4,true,0,0,0,""]`; `[4,false,0,0,0,<câu k>]`; và khi bàn không trả lời kịp (5 s) thì **đóng socket
  1012** (`RoomLeave.Close`) — không bao giờ một `[4,false,…]` với câu khác: mọi câu khác làm client rời một bàn mà nó còn
  ghế (TLFS:540).
- **`[5,"Simms",rid,{cmd,…}]`**: không xếp vào bảng `(zone, plugin, cmd)` của P4 mà vào bảng **`RoomCommands`**: socket → lần gắn
  hiện tại → bàn → game của bàn → `cmd`. Lệnh chung của khung (`5`, `102`, `106`) do khung xử; lệnh còn lại hỏi
  `ITableGame.RoomCommands`.
  - **Loại hàng:** nước đi và sẵn sàng (`253`, `254`, `5`) là `Ordered` — một nước đi hợp lệ không bao giờ bị bỏ vì hàng VIỆC
    đang bận (bỏ là người chơi mất lượt, mất tiền); ngân sách theo người chặn trước, vượt ngân sách thì bỏ và đếm (đó là ngập,
    không phải nước đi). Hàng VIỆC đầy ⇒ đóng socket như mọi `Ordered` hôm nay — với bàn bài đó chính là đường đồng bộ lại. `102`
    và `106` là loại bỏ được.
  - Không khớp lệnh nào, `rid` khác bàn đang gắn, thân khung không đọc được ⇒ bỏ, đếm, một dòng debug — không bao giờ làm chết
    socket, không bao giờ tới luật.
- **Zone `Simms` đăng xuất / bị đá / đăng nhập thành người khác / socket kết thúc** ⇒ vòng VIỆC huỷ lần gắn và watch của nó
  **ngay**, rồi gửi `Detached(lần gắn)` vào làn nội bộ của bàn; ghế giữ nguyên.
- Lệnh sảnh mới (`300` thật, `313`, `308`, `307`, `303`) thay các handler "chưa có bàn" của P4 trong `ZoneCommands`.

### 5.10 Vòng đời bàn

**Ngồi.** Ghế = chỉ số trống nhỏ nhất `0 … Mu−1` (thứ tự ghế tăng dần là chiều đánh — "ngược chiều kim đồng hồ" trên bàn của
client, TS §5.1). Người mới nhận `202`; người đang ngồi nhận `200 t=1`. Bàn 4 ghế: tên, ảnh, tiền của người khác vẫn được gửi
thật — client tự che tới **lần chia đầu tiên ghế đó chứng kiến**; từ đó ghế nào còn ngồi thì **không được che lại** (S3) — ẩn
danh hình thức, đã chốt.

**Chủ bàn.** Người ngồi đầu tiên. Chủ bàn rời, vắng (mất socket), **im** (socket còn gắn mà hết ping — luật "còn người đứng
sau" dưới), hay ngồi im quá hạn ⇒ quyền sang ghế **có mặt** kế tiếp theo số ghế tăng dần. "Có mặt" = **còn người đứng
sau**; chỉ khi **không ghế nào** còn người đứng sau thì một socket đang gắn mới đủ — chủ bàn im mà còn gắn thì giữ bàn,
chủ bàn đã rời hay mất socket thì quyền sang ghế **còn gắn** kế tiếp, để ai quay lại hay ngồi xuống trước cũng thấy bàn có
chủ (và nhận lấy nó, vì họ có mặt) (FC2-2). Việc này được xét ở **cuối mỗi lượt** của bàn đang chờ, lúc một ghế tới và
lúc pha kết quả hết — và, từ P6.4b, ở **nhịp riêng** của bàn đang chờ (12 s một lần khi còn socket gắn; đoạn "Chính
sách vắng mặt và ngồi im"): chủ bàn im đi trong lúc bàn không có việc gì thì mất bàn muộn nhất ở nhịp kế. Mỗi lần đổi: mọi ghế nhận `203 {uid}`, rồi **một `202` mới**, rồi các `cmd 5` phát lại (dưới đây). Chủ bàn mới
mất cờ sẵn sàng (chủ bàn không "sẵn sàng", họ "bắt đầu"). **Đồng hồ "chủ bàn ngồi im" không chạy khi chính khung đang từ chối bắt
đầu** (game đóng, host nghỉ dần, DB từ chối giữ) — nếu không, quyền chủ bàn xoay vòng mỗi 15 s và dội `203` + `202` cho cả bàn.

**Chủ bàn cũ còn ngồi** (bị chuyển quyền vì ngồi im) vẫn thấy nút BẮT ĐẦU, đè lên nút SẴN SÀNG: không khung nào của chuỗi tắt
nó — `203` gọi tên người khác và `202` đều không xét lại nút đó (S1-f; F14). Lead chốt 2026-10-10: **server không gửi gì thêm**
cho ca này (một `200 t=2` mang uid lạ tắt được nút, nhưng là dùng một khung cho điều nó không nói); lời giải là **vá client
6.4** (§6), đi cùng bản client phát hành TLMN. Tới khi bản đó ra, nút thừa **vô hại**: bấm thì ra hộp "Có người chơi chưa sẵn
sàng, bạn có muốn chơi không?", đồng ý thì thành một `cmd 5` — với server đó là "sẵn sàng" của một ghế thường.

**Không bao giờ đổi chủ bàn khi một ván đang được chơi** (lead quyết 2026-10-10). `203` và `202` đi kèm nó chỉ được gửi khi
bàn đang **chờ**: một `202` không `re` tới một ghế đang có bài làm client dọn tay bài của chính nó (`prepareNewGame`,
TLFS:1470-1477) và đặt nó vào trạng thái ngồi xem (TLFS:668-669). Chủ bàn mất socket giữa ván (từ `Dealing` tới hết `Showing`)
thì vẫn là chủ bàn tới **cuối pha kết quả**; lúc đó, nếu người đó vẫn vắng hoặc phải rời, quyền mới chuyển — cùng một bước
với việc gỡ các ghế phải rời. (Chủ bàn luôn được chia ván mình bắt đầu, nên giữa ván không có chuyện chủ bàn *rời*: mỗi vòng
của lần chia hỏi chủ bàn "còn người đứng sau" đúng **một** lần — chủ bàn đã qua câu hỏi đó thì nằm trong lần giữ của
vòng ấy, và nếu lúc tiền đã giữ nó không còn đó thì ván bị huỷ trước khi chia, không ai chơi ván thiếu chủ bàn — FC2-4.)

**Sẵn sàng thuộc về socket đang gắn — và chỉ được NHẬN từ ghế còn người đứng sau** (FC2-2, dưới). `cmd 5` từ ghế không phải
chủ bàn, lúc `Waiting`: đặt cờ, phát `[5,{cmd:5,uid}]` cho **cả bàn kể cả người gửi** (F13). **Lặp lại khi cả bàn đã thấy dấu đó thì không đổi gì:
chỉ người gửi nhận tiếng dội của mình, các ghế khác không nhận gì** (soát cổng P6.3a, lead chốt 2026-10-11: 70 `cmd 5` của
một ghế — nửa sau từ socket thứ hai giành ghế — là 70 khung cho mọi ghế khác; hàng khung của chủ bàn đang trong quãng im
lặng tràn 64 và socket của nó bị đóng 1012. Phanh thật là ngân sách theo người ở cổng, P6.3b; phần của khung là một
`cmd 5` không đổi gì thì không kể gì cho người khác. Nút BẮT ĐẦU của chủ bàn không dựa vào các tiếng dội lặp đó: nó được
xét ở `cmd 5` **phát lại** của server sau mỗi `202` và sau mỗi lần bắt đầu bị từ chối — mô hình trang V14 vẫn xanh). Từ một
ghế **im** (socket gắn, hết ping): lệnh bị **bỏ và đếm** (`tables.moves{outcome="dropped: not alive"}`), **không dội lại**. Cờ là của **lần gắn** đã gửi nó: gỡ gắn (socket rơi, đăng xuất, bị thay bằng
socket khác) là **mất cờ**; cờ cũng xoá ở mỗi lần chia. Không mất gì trông thấy được: sau mỗi `202` client tự gửi lại `cmd 5` nếu
bật "Tự Động Sẵn Sàng", không thì hiện nút SẴN SÀNG (TLFS:1470-1477 [KIỂM v2]); và quay lại tab lúc đang chờ thì client vốn đã tự
rời bàn (TLFS:520-522).

**Cờ bị mất cùng lần gắn, lúc bàn đang chờ ⇒ các ghế còn lại nhận một `202` chờ mới, rồi phát lại `cmd 5` của những ghế còn sẵn
sàng** (lead chốt 2026-10-10; P6.4a đã cài, có test). Không khung nào tắt được biểu tượng sẵn sàng của MỘT ghế (F14): không có
`202` này thì ghế vừa rớt vẫn hiện "sẵn sàng" trên màn hình người khác và chủ bàn bấm BẮT ĐẦU cho một ghế không có ai phía
sau. Một điều còn lại tới khi có vá client 6.4: nút BẮT ĐẦU của chủ bàn chỉ được xét lại khi một `cmd 5` được phát lại tới —
nếu ghế vừa mất là ghế sẵn sàng **cuối cùng** thì sau `202` không có `cmd 5` nào, và nút còn hiện (`202` không xét nó); bấm thì
nhận câu g ("Chưa có người chơi nào sẵn sàng.").

**`cmd 5` giữa ván, từ ghế không được chia, được NHẬN** làm cờ sẵn sàng cho ván sau — cũng chỉ từ ghế còn người đứng sau
(lead chốt 2026-10-10, C6): nút SẴN SÀNG
của ghế ngồi xem vẫn hiện suốt ván (S3), bỏ lệnh đó là để người chơi bấm mà không thấy gì. Nó được dội lại **cho riêng người
gửi** ngay (biểu tượng của họ bật, nút ẩn); các ghế đang chơi được báo ở **cuối pha kết quả** — nút BẮT ĐẦU của chủ bàn chỉ
được xét khi một `cmd 5` của người khác TỚI, và một `cmd 5` tới trang của chủ bàn lúc nó còn đang trong ván thì không bao giờ
được xét lại. `cmd 5` trong **pha kết quả** từ ghế không phải chủ bàn: như vậy. Từ **chủ bàn** trong pha kết quả: `cmd 1` "hệ
thống bận" — không chia trong pha kết quả (F11).

**Luật phát lại — chống thế khoá chết F14.** Sau **mỗi** `202` gửi cho một ghế khi bàn đang chờ, server gửi tiếp cho ghế đó một
`[5,{cmd:5,uid}]` cho **từng** ghế đang sẵn sàng. Ghế vừa **gắn lại** thì không còn cờ của chính nó để phát lại (cờ đã mất cùng
lần gắn cũ); ghế nhận `202` vì đổi chủ bàn mà vẫn gắn nguyên thì được phát lại cả cờ của mình. Lý do từng tầng: `202` xoá mọi biểu
tượng sẵn sàng và hiện lại nút SẴN SÀNG; nút BẮT ĐẦU của chủ bàn chỉ được xét khi một `cmd 5` của người khác tới; `203` ẩn nút SẴN
SÀNG của mọi người. (S1: cả chuỗi `203 → 202 → các cmd 5` đưa mọi nút về đúng chỗ ở năm ca — ghế vừa gắn lại và ghế vẫn gắn
nguyên. Đối chứng: bỏ `202` thì nút SẴN SÀNG mất hẳn; bỏ phát lại thì không ai có biểu tượng sẵn sàng và BẮT ĐẦU bấm ra hộp hỏi.
Ca thứ sáu — chủ bàn cũ còn ngồi — là vá client 6.4, ở đoạn "Chủ bàn" trên.)

**Bắt đầu.** `cmd 5` từ **chủ bàn**. Điều kiện: pha `Waiting` (đã qua pha kết quả); chủ bàn **còn người đứng sau** (dưới); ≥ 1
ghế khác đang sẵn sàng **và còn người đứng sau**; game đang mở — actor không tự đọc `game.game_switch`: **lần giữ** kiểm nó
trong giao dịch và trả `HoldRefusal.GameClosed` (§5.6), còn bản đệm của host (`ITableSlots.ReadServingAsync`, đọc ở nhịp tim)
chỉ để từ chối sớm. (Host đang nghỉ dần thì bàn đang chờ đã **đóng** rồi — §5.16 — nên điều kiện đó không còn phải xét ở
đây.) Không đủ ⇒ `cmd 1 {mgs}` cho chủ bàn. Đủ ⇒ chia. Lệnh "bắt đầu" từ ghế không phải chủ bàn chỉ là "sẵn sàng" (hệ cũ:
lệnh bắt đầu không kiểm người gọi).

**Bắt đầu bị từ chối ⇒ chủ bàn đọc câu chữ, RỒI nhận lại dấu sẵn sàng của các ghế** (vòng soát FC-1; phép thử S11). Client
**tự ẩn nút BẮT ĐẦU ngay trong cú chạm** (TLFS:244-255), `cmd 1` chỉ là một toast (TLFS:790-792), và trang chỉ xét lại nút
ở ba lúc: `203` gọi tên mình, một ghế bị gỡ, và **một `cmd 5` của người khác TỚI lúc mình là chủ bàn** (TLFS:622, 1456,
628-633). Vậy sau **mọi** lần bắt đầu không chia được mà bàn còn chờ, bàn gửi cho **riêng chủ bàn** `cmd 1 {mgs}` rồi một
`[5,{cmd:5,uid}]` cho **từng** ghế đang sẵn sàng — đúng luật phát lại sẵn có, không khung mới, không vá client. S11 trên
client thật: chỉ `cmd 1` ⇒ 2,5 s sau nút vẫn ẩn và **không ai ở bàn còn nút nào để bấm**; `cmd 1` rồi các `cmd 5` ⇒ nút hiện
lại sau 73–85 ms, ở bàn 4 ghế và 2 ghế, đường chạm thẳng lẫn đường qua hộp "Có người chơi chưa sẵn sàng…"; cú BẮT ĐẦU kế
tiếp chia một ván như mọi ván. Các lần từ chối đi đường này:

| Vì sao không chia | Chủ bàn đọc | Bàn |
|---|---|---|
| không ghế nào khác sẵn sàng **và còn người đứng sau** | câu g | chờ; ghế sẵn sàng mà **im** mất dấu ngay lúc đó ⇒ cả bàn nhận một `202` chờ mới + phát lại (dưới) |
| game đang đóng (`HoldRefusal.GameClosed`) | câu b | chờ; không ghế nào bị gỡ |
| bàn không còn mở dưới epoch của host (`TableNotOpen`); kho mã ván rỗng (DB vừa vắng mặt); chủ bàn không còn người đứng sau; lần bắt đầu hỏng **trước khi** lần giữ được gửi | câu d | chờ |
| ván đã giữ tiền thì có ghế mất người đứng sau ⇒ **huỷ trước khi chia** (dưới) | câu d; mỗi ghế của lần giữ có một thông báo (câu z) cho lần đăng nhập sảnh kế | chờ — **chỉ khi** lần huỷ đó đã áp; ghế vừa mất người đứng sau mất dấu, cả bàn nhận `202` mới + phát lại |

Lần từ chối làm **gỡ một ghế** (thiếu tiền, ví bàn kẹt) thì không cần phát lại: `200 t=2` đã làm trang của chủ bàn xét lại
nút. Trong **pha kết quả**, cú bắt đầu của chủ bàn chỉ nhận câu d, không phát lại. Nút BẮT ĐẦU khi đó **thường** chưa hiện
(dấu của các ghế được kể lúc pha kết quả hết) — trừ một chủ bàn **vào lại giữa pha**: ảnh chụp của nó kéo theo các dấu đã
nói trong pha, và một `cmd 5` của người khác tới trang chủ bàn đang chờ thì làm nút hiện (TLFS:628-633). Bấm thì đọc câu d
và nút ẩn; các dấu tới lại khi pha kết quả hết (chủ bàn là ghế của ván, còn gắn) và nút hiện lại (FC2-7).

**Ai được chia.** Chủ bàn + mọi ghế đang sẵn sàng — tức là **chỉ những ghế có socket đang gắn** đã tự gửi `cmd 5` trên chính
socket đó. **Một ghế không có ai phía sau không bao giờ được chia** (lead quyết, báo chủ dự án): nếu cờ sống qua lần mất kết
nối thì một người vừa bấm SẴN SÀNG rồi rớt mạng sẽ bị chia, bị giữ 100 lần cược và thua một ván "cóng" mà máy của họ chưa hề
vẽ lá nào. Còn một khe: socket nửa-mở bị coi là "đang gắn" tới 40 s (§2.2). Luật **"còn sống"** đóng khe đó (lead chốt
2026-10-10, C5): **ghế chỉ được chia nếu socket đang gắn của nó có PING (khung loại 7) tới trong 12 s gần nhất — không phải
khung bất kỳ.** S2: tab hiện ping cách nhau 5,02–5,05 s (12 s = hai nhịp + 2 s); tab ẩn không ping lần nào; nhưng một tab ẩn
bật "Tự Động Sẵn Sàng" vẫn trả lời mỗi `202` bằng một `cmd 5` — đếm khung bất kỳ thì chính lúc sắp chia một tab ẩn lại thành
"còn sống". Bàn biết ping qua watch của lần gắn: `ISeatWatch.SinceLastPing` (sửa đổi 2 của mối nối, điểm 6); con số là
`TablePolicy.AliveWithin` = 12 s.

**MỘT luật "còn người đứng sau"** (lead chốt 2026-10-10; vòng soát FM-2, FC-5, FC2-2): *ghế còn người đứng sau* ⇔ có socket
đang gắn **và** `SinceLastPing ≤ 12 s`. Bàn hỏi nó ở **bốn** chỗ — hai lúc của lần chia (1, 2 dưới), lúc một `cmd 5` "sẵn
sàng" tới, và lúc trao quyền chủ bàn — và **mỗi quyết định hỏi mỗi ghế đúng MỘT lần**: con số do luồng khác ghi, hai lần
đọc trong một quyết định có thể trái nhau (FC2-4).
1. **Trước MỖI lần thử giữ** — cả lần thử lại sau khi một ghế bị từ chối — và **cho cả chủ bàn**: chủ bàn không còn người
   đứng sau thì không chia gì (câu d); danh sách được chia chỉ gồm chủ bàn và các ghế sẵn sàng còn người đứng sau; còn
   dưới 2 ⇒ câu g. Không ngoại lệ cho chủ bàn: S11-g cho thấy trang của **chủ bàn** không bao giờ tự gửi `cmd 5` (bật "Tự
   Động Sẵn Sàng", tab ẩn, nhận `202`: không gửi gì — `prepareNewGame` chỉ tự gửi khi **không** phải chủ bàn,
   TLFS:1470-1477), nhưng cùng trang đó khi là **khách** thì gửi; một `cmd 5` của trang ẩn chỉ thành "bắt đầu" khi quyền chủ
   bàn đổi sang ghế đó trong lúc khung đang bay — hiếm, và luật áp đều thì ca đó cũng không chia.
2. **Khi lần giữ đã được biết là ĐÃ ÁP** (lần giữ có thể đứng chờ DB lâu tuỳ ý): hỏi lại từng ghế của lần giữ. Có ghế không
   còn người đứng sau ⇒ **ván bị huỷ trước khi có lá bài nào**: huỷ-hoàn với `VoidReason.NotDealt` (lý do 6), mỗi ghế của
   lần giữ được ghi một thông báo (câu z, §12 — nói về "một ván trước đó": nó được đọc ở lần vào **sảnh** kế, sau những
   ván người đó đã chơi thật; FM2-1), và ghế vừa mất người đứng sau **mất dấu sẵn sàng** ngay. **Chỉ một lần huỷ ĐÃ ÁP mới đưa bàn về chờ** — chủ bàn đọc câu d và nhận lại các dấu sẵn
   sàng (trên); mọi kết cục khác của lần huỷ đó đóng bàn theo đúng nấc nó rơi xuống (hỏi ra ván đã bị cách ly; lần huỷ không
   hợp lệ ⇒ cách ly; lần huỷ ném ⇒ ván "còn ngờ", §5.2). Không ai đã thấy một lá bài; không ai bị trừ đồng nào.

**Ghế sẵn sàng mà im — ba luật, để bàn không KẸT** (vòng soát FC2-2; lead chốt 2026-10-10). Trước lô sửa này một ghế đã
sẵn sàng rồi im (tab ẩn bật "Tự Động Sẵn Sàng") không được chia, không bị gỡ, vẫn được phát lại là "sẵn sàng" và vẫn
được NHẬN là sẵn sàng: ở bàn đủ ghế, BẮT ĐẦU cứ hiện mà không bao giờ chia được; chủ bàn bỏ đi thì quyền sang chính ghế im;
người mới bị ghép vào đó. Ba luật, đều trên đúng câu hỏi "còn người đứng sau":
- **(a) "Sẵn sàng" chỉ được NHẬN từ ghế còn người đứng sau.** `cmd 5` của một lần gắn im bị **bỏ và đếm**, **không dội
  lại** — ở bàn chờ, giữa ván (ghế ngồi xem) và trong pha kết quả. Chỉ xoá dấu thôi thì không đủ: trang ẩn bật "Tự Động
  Sẵn Sàng" trả lời **mỗi** `202` bằng một `cmd 5` (S2, S11-g), dấu sẽ quay lại ngay.
- **(b) Ghế sẵn sàng bị thấy là im thì mất dấu NGAY**: ở mỗi vòng của lần chia (lúc bàn hỏi ai được chia), và lúc tiền đã
  giữ (ghế mất người đứng sau trong lúc lần giữ đang bay). Bàn còn chờ thì **cả bàn** được kể lại — `202` chờ mới + phát
  lại, đúng cơ chế sẵn có của "cờ mất cùng lần gắn" — nên **điều chủ bàn thấy là điều sẽ được chia**. Trang của chính ghế
  im cũng nhận `202` đó và trả lời `cmd 5`: bị bỏ theo (a), không vòng lặp. (Lần bắt đầu của một **chủ bàn** im thì bị
  từ chối trước khi bàn hỏi tới ghế nào khác: không dấu nào bị đụng.)
- **(c) Quyền chủ bàn sang ghế CÒN NGƯỜI ĐỨNG SAU khi có một ghế như thế** — đoạn "Chủ bàn" trên.

**Client làm gì khi `cmd 5` của nó không được dội** (đọc mã client `TienLenFullScreenGameView.ts`; **không** có phép thử
S12 — lead cắt theo chỉ thị tiết chế 2026-10-10): nút SẴN SÀNG chỉ gửi lệnh (TLFS:256-258) và **chỉ tự ẩn khi chính dấu
của mình tới** (`setReadyForPlayer`, TLFS:632) — không dội thì nút **còn đó**, bấm lại được. Trang bật "Tự Động Sẵn
Sàng" thì không vẽ nút: ở **mỗi** `202` lúc bàn chờ nó gửi thẳng `cmd 5` (`prepareNewGame`, TLFS:1476) — không dội thì
nó không có dấu và không có nút, và ở `202` kế nó gửi lại; lúc đó nếu đã ping lại thì lệnh được nhận. Một tab ẩn được
mở lại lúc bàn đang chờ thì client **tự rời bàn** (`handleBackGameFromInterupt`, TLFS:520-521; S2 đã ghi nhận: khung đầu
tiên là `[4]`), còn giữa ván thì nó nối lại (socket mới — có người đứng sau kể từ lúc mở). Vậy "im rồi ping lại trên
**cùng** lần gắn" không xảy ra với client này: trang hiện mà hết ping 12 s thì chính nó đã bỏ socket (ping kế 5 s sau
pong, bỏ socket 5 s sau một ping không được trả lời — F36).

**Bốn trạng thái lô sửa thứ hai để lại — P6.4b đã đóng cả bốn** (đồng hồ là của đoạn "Chính sách vắng mặt và ngồi im"):
1. **Chủ bàn im, mọi ghế còn người đứng sau đã sẵn sàng từ trước** — không trang nào có nút để bấm, không khung nào tới
   bàn. Nay **nhịp riêng của bàn** thấy chủ bàn im (muộn nhất 12 s sau khi nó hết "còn người đứng sau") và trao bàn cho
   ghế có mặt kế tiếp ngay ở lượt đó; chủ bàn mới thấy BẮT ĐẦU trên các dấu được phát lại, và bấm.
2. **Chủ bàn có mặt mà không bấm BẮT ĐẦU** — 15 s kể từ khi bàn thấy "có người sẵn sàng và có mặt" (hoặc từ lần bấm gần
   nhất của chủ bàn): bàn sang ghế có mặt kế tiếp.
3. **Ghế im còn ngồi đó** — mất dấu ngay khi bàn thấy nó im, và **bị gỡ 30 s sau**, với câu aa (§12): ở bàn 2 ghế chỗ đó
   lại trống cho người khác.
4. **Không ghế nào còn người đứng sau** — mọi ghế im (hay vắng) đều bị gỡ sau 30 s; bàn hết người thì đóng. Người mới
   ngồi xuống trước đó vẫn **thành chủ bàn ngay** ở ảnh chụp đầu tiên của họ.

**Mô hình trang (V14) với ghế im** — `TableReadyStartModelTests.With_silent_seats_…`: thêm hành động "ẩn tab" (trang hết
ping, vẫn đọc mọi khung, bật "Tự Động Sẵn Sàng" thì vẫn trả lời `202`, không bấm gì; mở lại tab lúc chờ = rời bàn) và, từ
P6.4b, hành động "**chờ**" (65 s không ai làm gì, mỗi đường một lần: năm nhịp 13 s của đồng hồ bàn — chính sách ngồi im
chạy thật trong mô hình). Duyệt mọi thứ tự tới độ sâu 6 / 7 / 5 (2 / 3 / 4 người): **98.631** trạng thái không "Tự Động
Sẵn Sàng" (34.445 trạng thái có ≥ 2 trang còn người đứng sau, 6.197 trong đó có ít nhất một trang im) và **110.545** có
(41.506 / 6.668). Kết quả: từ **mọi** trạng thái có ≥ 2 trang còn người đứng sau, mỗi trang bấm đúng nút nó đang hiện thì
một ván được chia — **trừ đúng trạng thái 1 ở trên** (31 và 760 trạng thái): phép kiểm ghim nó chính xác (chủ bàn im
**và** không trang còn người đứng sau nào có nút) và chứng minh lối ra của nó nay là **đồng hồ của chính bàn** — chờ,
không ai làm gì, rồi mỗi trang bấm nút của mình là có ván (trước P6.4b lối ra là "một lượt bất kỳ của bàn").
Và một phép kiểm **không cần hai trang có mặt** — bàn kẹt của vòng soát chính là một chủ bàn một mình với các ghế sẵn
sàng mà im: từ mọi trạng thái mà chủ bàn có mặt đang thấy BẮT ĐẦU **trên dấu của một ghế im** (965 / 6.060 trạng thái),
chủ bàn bấm. Hoặc có ván; hoặc — bị từ chối (903 / 4.155 lần) — trang của nó **không còn hiện dấu nào của ghế im**, và
BẮT ĐẦU chỉ hiện nếu còn dấu của một ghế có mặt: **điều chủ bàn thấy là điều một lần bắt đầu sẽ chia**. (Số trạng thái
"trên dấu của một ghế im" ít hơn lô trước: nhịp của bàn nay tự thu dấu của ghế im trước khi chủ bàn kịp bấm.) Trang ẩn
trả lời `202` mới bằng `cmd 5` không đưa dấu của nó trở lại; không trang im nào từng nhận một tay bài.

**Sửa đổi 2026-11-02 — ván cho người xem** (chủ dự án: "vào giữa ván phải thấy bài trên bàn"; lead được báo, không đổi mối
nối đóng băng). Một ván có thể cài `IWatchedRound` (`Tables/Abstractions/WatchedRound.cs`, ngoài ba tệp đóng băng, như
`ISteerableDeal`): `WatchOf(người xem, ảnh chụp trơn, phần còn lại của đồng hồ)` trả một `TableFrame` — khung cho mọi người,
dựng từ `PublicView` của luật (thứ cả bàn thấy, không chỗ cho tay bài) — hoặc `null`. Khung gửi nó thay ảnh chụp trơn cho ghế
không được chia: khi ngồi xuống / nối lại giữa ván (`TellWatching`), và lúc chia — sau lời kể của `Begin`, sau `202 gS:3` trơn —
trừ game tự kể cho ghế không được chia (`Narration.Undealt`: Liêng, Mậu Binh). Dựng hỏng ⇒ ảnh chụp trơn, đếm
`tables.watches{not shown}` + dòng Error `WatchNotShown`. Pha kết quả và lúc chia / quyết toán: luôn ảnh chụp trơn. Bảy game
cài; phần dưới đây (S3) là hành vi trước sửa đổi, còn đúng cho một game không cài.

Ghế đang ngồi mà chưa sẵn sàng **ngồi xem** ván này — và **không giữ ván lại**: chủ bàn bắt đầu được khi còn ghế chưa sẵn
sàng (S3 đạt). Ngay sau khi tiền giữ `COMMIT`, ghế đó nhận `202 gS:3` (không `re`) — ảnh chụp trơn **của khung**, game không
dựng gì cho người xem (§5.1) — và client vào `VIEWING`. Người xem thấy (S3): đồng hồ lượt, kết quả, và **không lá nào**; chữ
"Bỏ" chỉ hiện 0,75 s (với người xem, mỗi lần bỏ lượt gọi `doNewTurn()`, TLFS:1013-1032); ván **ăn trắng** thì người xem
**không thấy gì cả** của ván đó — không số tiền, không băng-rôn; nút SẴN SÀNG của nó vẫn hiện suốt ván (trừ khi nó ngồi xuống
giữa ván) và bấm là gửi `cmd 5` (đoạn trên). Không gửi `202 gS:3` thì client đó ở `WAITING` và một `252` thường bị coi là ăn
trắng: không số tiền nào hiện (S3 đối chứng; F16).

**Chia** (một lượt của actor):
1. Hỏi ai còn người đứng sau (luật trên); rút mã ván; giao dịch giữ (§5.6) cho các ghế được chia, với `HoldFor(stake, số ghế
   được chia)` và `ParametersOf(yêu cầu chia)` — game nói ván sẽ được bảo gì **trước** khi có lá nào (TLMN:
   `{"opening":true}` cho ván đầu của bàn), và lần giữ lưu nó cùng dòng ván. Một ghế bị từ chối ⇒ gỡ ghế đó, làm lại từ đầu
   bước này với ván khác.
2. Sau `COMMIT`: hỏi lại ai còn người đứng sau — có ghế không còn ⇒ huỷ trước khi chia (lý do 6), dừng ở đây. Còn đủ ⇒
   `ITableGame.Deal(yêu cầu, IRandomSource)` — yêu cầu nêu từng (ghế, người chơi); mọi lựa chọn ngẫu nhiên của
   ván lấy từ nguồn **của khung** (RNG mật mã, một nguồn cho mọi game; lớp game TLMN bọc nó thành nguồn xáo cho
   `Deal.Shuffle`), không tham số nào chọn được kết quả; người đi đầu ngẫu nhiên. Danh sách ăn trắng theo bộ nhớ
   bàn của game: `LightBombsRules.OpeningRound` cho ván đầu tiên của bàn, `OtherRounds` cho các ván sau.
3. `Begin()`: mỗi ghế được chia nhận `250 {cs, tP, lpi}` của riêng nó — `cs` là 13 mã **đã xếp tăng dần theo độ mạnh** (client
   không tự xếp); ghế ngồi xem nhận `202 gS:3`. Đặt đồng hồ lượt đầu.
4. Ăn trắng: `Begin()` trả `Finished` ngay ⇒ **không `250`**; quyết toán rồi gửi một `252` không `fP` (F16).

**Lượt.** `253 {cs}` ⇒ `Round.Play`; `254` ⇒ `Round.Pass`. Bị từ chối ⇒ `cmd 1 {mgs}` cho riêng người gửi (câu chữ theo
`MoveRefusal`, §12); không gì khác đổi. Được nhận ⇒ mỗi sự kiện của luật thành khung theo bảng dưới; đồng hồ đặt lại cho ghế kế.

| Sự kiện luật (`Games.TienLen`) | Khung | Tới ai |
|---|---|---|
| `RoundStarted(Hands, FirstSeat)` | `250` — mỗi ghế một khung, dựng từ `RoundView` của ghế đó | từng ghế được chia (`Private`) |
| `CardsPlayed(Seat, Play, CardsLeft, NextSeat)` | `251 {fP:{uid, pS:1, dCs:[…]}, tP:{uid}}`; nước đó là một **cú chặt** ⇒ thêm `fP.mX` = giá của thứ bị chặt × mức cược (§5.6) | cả bàn (`Public`) |
| `TurnPassed(Seat, NextSeat)` | `251 {fP:{uid, pS:2}, tP:{uid}}` — **không có ô `dCs`** | cả bàn |
| `TrickReset(LeaderSeat)` | **không khung nào** — client tự đếm (F7); chỉ đổi ảnh chụp (`ldc` rỗng, hết `pS:2`) | — |
| `RoundFinished(Outcome)` | `252` — **sau** `COMMIT` quyết toán | cả bàn |

Nước đánh làm hết bài chỉ nằm trong `252.fP` — không có `251` nào cho nó (luật thuần đã bảo đảm: nước kết ván chỉ sinh
`RoundFinished`).

**Hết giờ — máy đánh hộ.** `ClockDue` ⇒ `Elapsed` ⇒ `Round.Apply(state, seat, Round.TimeoutMove(state))`: **bỏ lượt** nếu bàn có
bài; đang dẫn thì **đánh lá nhỏ nhất** (`Round.TimeoutMove`, `Round.cs:348`). Kể bằng `251` thường — client hiện đúng một nước máy đánh hộ mình
(TLFS:1127-1129). Bước đó mang `MachineMoveFor`: khung đếm số lượt máy đánh của từng ghế và biên bản ghi dấu từng nước. Bản đầu
giữ nước đơn giản này (lead quyết; não bot là P7). **Giá của nó, tính từ hằng số của luật** [số học + mô phỏng 400.000 tay bài,
không phải số đo]:
- ghế **chưa đánh lá nào** (không được đi đầu, không bao giờ chặn) trả "cóng" 26 lá + 6 mỗi heo đỏ + 3 mỗi heo đen + hàng còn
  trên tay: trung bình **~31 lần cược**; ~57 nếu người thắng về bằng một con 3♠; **100** là xấu nhất;
- ghế được **đi đầu** thì máy đánh hộ đúng một lá nhỏ nhất rồi bỏ lượt mãi ⇒ còn 12 lá, trung bình ~17 lần cược;
- một người có mặt và thua bình thường chỉ trả số lá còn lại (cộng heo / hàng còn giữ) — ít hơn hẳn; phân bố thật sẽ có từ bộ
  sinh tải ở P6.8. Ở bàn 2 ghế, người còn lại gần như không thể thua trước một ghế vắng.
- Vắng mặt không bao giờ làm hoá đơn của chính mình nhỏ đi, nên không ai có lợi khi tự rút dây; người chịu thiệt là người mạng
  yếu. Đây là câu 2 của chủ dự án và phải có trong trang trợ giúp (câu 10).

**Không có tín hiệu công khai nào cho biết một ghế đang do máy đánh.** Client vốn không hiện gì khi một ghế vắng (F39), nên
server cũng không tạo ra tín hiệu: lượt của ghế vắng chạy **đủ 21 s** như mọi ghế — rút ngắn đồng hồ của ghế vắng là nói với cả bàn
rằng ghế đó không có người.

**Kết ván.** `CardCountSettlement.Settle(outcome, stake, rake_bp)` (thuần) ⇒ `RoundEnd` (một số ròng cho mỗi ghế) ⇒ giao dịch quyết toán
⇒ `252`: actor đưa các dòng ghế đọc lại sau `COMMIT` cho `RoundEnd.Result.Tell(…)` và **game** dựng khung (§5.1, §5.6) — bước
kết ván của `RoundStep` không kể gì:
- thường: `{cmd:252, fP:{uid, dCs:[nước cuối], m, mX}, ps:[{uid, m, mX, cs:[lá còn lại]} …]}` — `fP` là người **hết bài**,
  `ps` là **mọi** ghế được chia còn lại, theo số ghế; không lặp người hết bài trong `ps`; không có `sm`. `mX` là **số ròng**
  của ghế trong cả ván — phần cuối ván ± các khoản chặt của nó —, nên dấu nào cũng có thể ở dòng nào (§5.6);
- ăn trắng: `{cmd:252, ps:[{uid, m, mX, cs:[đủ 13 lá], whR?} …]}` — một dòng cho **mọi** ghế được chia kể cả người thắng (dòng
  của người thắng mang `whR` = mã kiểu ăn trắng).

**Pha kết quả (`Showing`).** Dài theo `RoundEnd.ResultPhase` (TLMN: `tfeg` + 1.500 ms; ăn trắng: + 4.500 ms nữa). Trong pha này
không chia ván mới (F11). Hết pha, theo thứ tự: gỡ gắn rồi gỡ các ghế phải rời (không đủ tiền cho ván sau — **xét trên số dư
mà chính lần quyết toán của ván vừa ghi cho ghế đó**, giữ riêng, không phải con số ghế đang hiện: tin của bus có thể đã đổi
con số hiện, và có thể cũ hơn lần quyết toán (FM-6); ghế ngồi xem không bị xét ở đây — lần giữ kế quyết cho nó, dưới khoá;
cả ván do máy đánh; ghế vắng) — **mỗi ghế còn socket nhận đúng một `[4,true,0,0,0,<câu chữ>]`, gửi sau khi đã gỡ gắn**; phát `200 t=2`; chuyển chủ bàn
nếu cần; **mỗi ghế vừa ngồi xem nhận một `202` chờ mới + phát lại `cmd 5`** (S3: sau ăn trắng client đang xem không hiện gì của
ván đó, và tiền ở ghế chỉ đổi khi `202` này tới; nút SẴN SÀNG của nó thì chưa từng tắt); các ghế vừa chơi nhận `cmd 5` của những
ghế đã nói "sẵn sàng" trong ván hay trong pha kết quả; bàn trống ⇒ đóng.
- **Không dùng `reason 3`** (rời-sau-ván của client), và không gì được dựa vào nó: một `202` chỉ **hoãn** việc rời đó sang cuối
  ván kế (cờ còn nguyên), chỉ nối lại mới huỷ hẳn, và client rời theo cờ này **không gửi LeaveRoom** — server không được báo
  (F38; S9). Gửi khung rời bàn đúng lúc gỡ ghế thì client chắc chắn còn ở cảnh bàn và hiện được câu chữ (F33; S4: đọc được
  2,07–2,12 s, sau ván thường và sau ăn trắng).
- **Gửi một lần, sau khi gỡ gắn**, để khung đó không gặp client **đang ở danh sách bàn** — ở đó nó ném client ra sảnh chính, mất
  câu chữ (S8-b). Hai chỗ điều đó xảy ra được: (i) trong ~0,3 s sau `202` của một JoinRoom (S8-b2) ⇒ khung `[4]` gỡ ghế đi
  **sau quãng im lặng** của §5.11; (ii) khi client đang chạy danh sách bàn trên chính socket của slot (sau một lần bị ném ra
  sảnh). Một khung thứ hai tới ngay sau khung thứ nhất thì **bị client nuốt** (bộ nạp cảnh của nó đang bận; S8) — không ra sảnh
  chính, nhưng câu thứ hai cũng không bao giờ được đọc.
- Trong một ván **ăn trắng** client ở `WAITING` suốt (S4): nút rời gửi LeaveRoom ngay, quay lại tab là tự rời. Server lúc đó
  đang ở pha kết quả nên lệnh rời được nhận; ván của ghế đó đã quyết toán.

**Chính sách vắng mặt và ngồi im** — như đã cài ở P6.4b (`TableActor.Policy.cs`; con số ở `TablePolicy`, chủ dự án đã
nhận cả bộ ở câu 6; "ghế im = ghế vắng" là phán quyết của lead ngày 2026-10-10, L28). **Chỉ bàn đang CHỜ mới có chính
sách này**: trong ván, máy đánh hộ người không có mặt, không ai thoát hoá đơn bằng cách bỏ đi, và cuối pha kết quả mới xét.

| Tình huống (bàn đang chờ) | Server làm | Con số (`TablePolicy`) |
|---|---|---|
| Ghế **vắng** — không socket nào gắn | mất cờ sẵn sàng ngay (các ghế còn lại nhận `202` mới + phát lại nếu nó đang sẵn sàng); giữ chỗ **30 s kể từ lúc lần gắn kết thúc**; không quay lại ⇒ gỡ ghế, **không câu chữ** — nó không có socket để đọc, và không thông báo nào được ghi (lúc bàn chờ không đồng nào bị giữ: sổ giao dịch không có gì phải giải thích) | `AbsentSeatKept` 30 s |
| Ghế **im** — socket còn gắn, không ping quá 12 s (tab ẩn) | lúc bàn **thấy** nó im: mất cờ sẵn sàng ngay, cả bàn được kể lại; **30 s sau** còn im ⇒ gỡ, với **câu aa** — bàn còn ai khác hay không cũng thế. Ping lại kịp thì giữ chỗ, và phải sẵn sàng lại | `SilentSeatKept` 30 s (tách khỏi con số trên: chỉnh riêng được) |
| Ghế có mặt, **không phải chủ bàn**, chưa sẵn sàng **60 s** (lúc đó luôn có người chờ nó — chủ bàn: ở bàn đang chờ, còn ai có mặt thì chủ bàn có mặt, vì quyền chủ bàn được xét trước chính sách này trong cùng lượt) | gỡ, câu m. Quãng 60 s dừng khi ghế sẵn sàng và tính lại từ đầu khi nó mất dấu (sau một ván, sau một lần gắn mới). Chủ bàn không bao giờ bị gỡ vì luật này: chủ bàn không "sẵn sàng", họ "bắt đầu" | `NotReadyKept` 60 s |
| **Chủ bàn có mặt mà không bắt đầu** trong 15 s kể từ khi có một ghế khác **có mặt và sẵn sàng** (tính lại từ mỗi lần chủ bàn bấm, dù lần bấm bị từ chối) | bàn sang ghế **có mặt** kế tiếp theo số ghế tăng dần, đi vòng; `203` + `202` + phát lại; chủ bàn cũ thành ghế thường, chưa sẵn sàng (trang của nó còn nút BẮT ĐẦU tới khi có vá client 6.4 — đoạn "Chủ bàn") | `OwnerIdle` 15 s |
| …nhưng **không** khi chính khung sẽ từ chối bắt đầu | game đang đóng **như host đọc lần gần nhất** (`TableServices.GameIsOpen` — P6.6 nối vào bộ đệm công tắc; trước đó mặc định "mở") hoặc **không còn mã ván** (DB vắng mặt): quãng 15 s tính lại từ đầu, không ai bị chuyển quyền. Host nghỉ dần thì bàn chờ đã đóng ngay, không còn gì để xoay. DB từ chối lần giữ mà chủ bàn **vẫn bấm**: mỗi lần bấm tính lại 15 s | — |
| **Chủ bàn im** | mất bàn ở chính lượt bàn thấy nó im (luật (c)) — muộn nhất một nhịp; rồi là một ghế im như mọi ghế im | nhịp 12 s |
| Bàn không còn ai (và không chỗ giữ trước nào) | đóng ngay | — |
| **Một** ghế ngồi một mình 15 phút, không chỗ giữ trước nào | đóng bàn, câu r. (Ghế một mình mà **im** hay **vắng** thì bị gỡ sau 30 s theo hai dòng đầu, và bàn đóng vì hết người) | `AloneKept` 15 phút |

**Ghế máy** (2026-10-29, `docs/THIET-KE-BOT-GAME-BAI.md` §4.7): ghế ngồi bằng watch của bot (`IMachineWatch`) là ghế máy
(`Seat.Machine`, cả lần ngồi). Bàn **không có người** (chỉ ghế máy) thì không ai chờ ai: ba dòng "chưa sẵn sàng 60 s", "chủ bàn
không bắt đầu 15 s", "một ghế 15 phút" **không đếm**; ghế vắng / im vẫn bị gỡ như trên. Đếm ngược chỉ bắt đầu khi có **người**
sẵn sàng, và dừng khi không còn người sẵn sàng. Lần chia không chia nếu các ghế được chia toàn ghế máy (câu "chưa ai sẵn sàng" cho
người bấm). Bàn có người: mọi dòng như trên, cho cả ghế máy. Test: `TableMachineSeatTests`.

**Ván dàn sẵn chờ người** (2026-10-30, `docs/THIET-KE-BOT-GAME-BAI.md` §4.8, phần E; `TableActor.Staging.cs`):
- **Giấy phép** (`StageRound`, director gửi qua `ITableStaging`): bàn đang chờ, không người, ≥ số người tối thiểu là ghế máy, còn
  chỗ ⇒ ghế máy được chia **một** ván trong `TablePolicy.StagePermit` (1 phút). Chốt chia ván và đếm ngược nhận giấy phép như nhận
  một người sẵn sàng. Từ lúc chia tới khi có người ngồi xuống, bàn không chia ván chỉ-máy nào nữa (`MachinesDealt`). Người ngồi xuống
  ⇒ giấy phép mất.
- **Giữ đồng hồ** (`HoldRound`): ghế máy được chia của ván đó, khi bàn không có người, xin một lần ⇒ đồng hồ đang chạy của ván kéo
  dài thành `TablePolicy.StagedHold` (30 phút) từ lúc xin — đúng hợp đồng "khung được để đồng hồ chạy lâu hơn, không bao giờ ngắn
  hơn" (`ClockRequest.For`). Người ngồi xuống (xem), hoặc host nghỉ ⇒ đồng hồ chạy lại đủ thanh (`Asked`) từ lúc đó; hết 30 phút ⇒
  lượt đó máy đánh như mọi lượt hết giờ. `TableGlance.Held` báo bàn đang giữ.
- **Ghép bàn:** `TableDirectory.Match` gửi khoảng `TablePolicy.HeldJoinPercent` (30%) số lần vào bể tới bàn đang giữ còn chỗ,
  còn lại theo luật cũ. Chỉ rút số ngẫu nhiên khi bể có bàn đang giữ.
- Bàn có người không bao giờ được giấy phép hay giữ đồng hồ. Test: `TableStagedRoundTests`.

Trong ván và ở cuối ván (đã cài từ P6.4a, không đổi):

| Tình huống | Server làm |
|---|---|
| Ghế đang trong ván, mất socket hoặc im | giữ tới hết ván; mỗi lượt của ghế đó chạy đủ đồng hồ rồi máy đánh hộ |
| Ghế có ít nhất một lượt trong ván và **mọi** lượt của nó đều do máy đánh | gỡ ở cuối pha kết quả của ván đó, câu n — tối đa **một** ván bị tính cho người đã bỏ máy |
| Ghế không đủ 100 × mức cược cho ván sau | gỡ ở cuối pha kết quả, câu l (câu 5) |
| Ghế mất socket giữa ván và hết pha kết quả vẫn chưa quay lại | quãng 30 s của nó tính từ lúc lần gắn kết thúc — đã quá thì bị gỡ ở lượt đầu tiên bàn chờ lại, không câu chữ |

**Bàn đo bằng gì.** Bàn chỉ biết một trang đã im **bằng cách nhìn**: nó nhìn mọi ghế ở **cuối mỗi lượt** của mình và ở một
**nhịp riêng** — 12 s một lần chừng nào còn socket gắn (`PolicyTick`; một trang im đi không gửi khung nào, không gì khác
cho bàn một lượt) — và ở **đúng thời điểm** một quãng đang đếm tới hạn (bàn hẹn giờ cho thời điểm gần nhất). Mọi quãng
được đo **từ lúc bàn thấy**: ghế vắng — từ lúc lần gắn kết thúc (chính xác); ghế im — từ lượt nhìn đầu tiên thấy nó im
(tức 12–24 s sau ping cuối), nên tab ẩn lúc bàn chờ mất ghế **khoảng 42–54 s sau ping cuối**; "chưa sẵn sàng" và "chủ
bàn không bắt đầu" — từ lượt đầu tiên bàn thấy điều đó, tức ngay ở lượt gây ra nó (ngồi xuống, một `cmd 5`, hết pha kết
quả). Mỗi lần chia xoá mọi quãng đang đếm của bàn. Một hạn chót của `TableClock` không bao giờ bị huỷ: lượt nhìn đã hẹn
cứ tới, thấy bàn như nó đang là — vô hại.
**Số đo:** `tables.idle.policy{what}` — `seat absent`, `seat silent`, `seat not ready` (mỗi lần một ghế bị gỡ), `owner idle`
(bàn sang ghế khác), `table alone` (một bàn đóng).
**Trang bị gỡ thấy gì** (đọc mã client; không có phép thử riêng): khung `[4,true,…,<câu>]` tới socket còn mở của tab ẩn;
client giữ câu đó (`pendingErrorMgs`) và hiện nó ở danh sách bàn bằng `scheduleOnce(…, 0.5)` (`TableViewController.ts:98-104`)
— đồng hồ của engine đứng khi tab ẩn, nên câu hiện khi người chơi mở lại tab (**suy ra**, chưa đo).
**Một ca được biết và chấp nhận:** bàn mà **mọi** trang đều còn hiện, đều bật "Tự Động Sẵn Sàng", và không ai bấm BẮT
ĐẦU (người treo máy để tab mở): quyền chủ bàn xoay vòng mỗi 15 s, không ván nào được chia, không ai bị gỡ, bàn không tự
đóng. Không đồng nào dính vào; chi phí là một `203` + một `202` + phát lại mỗi 15 s ở bàn đó. Muốn chặn thì thêm một
luật (chẳng hạn "bị chuyển quyền N lần liên tiếp vì không bắt đầu thì rời bàn") — việc tồn, chủ dự án quyết.
**V18 ở mức khung** — `TableActorIdlePolicyTests` (23 test, đồng hồ giả): vắng 30 s rồi đi không lời / quay lại kịp thì
giữ chỗ và lần mất sau tính lại; ghế của ván mất socket được đánh hộ tới hết ván, **còn ngồi suốt pha kết quả**, và chỉ
bị gỡ khi bàn chờ lại; ghế im mất dấu ngay và đi sau 30 s với câu riêng / ping lại kịp, và lần im sau tính lại từ đầu;
bàn toàn tab ẩn tự vắng người rồi đóng; một người một mình ẩn tab được **nhịp riêng của bàn** thấy; người mới ngồi vào
bàn toàn tab ẩn làm chủ bàn ngay và còn một mình sau 30 s; trong ván không gì chạy dù bàn có lượt; chưa sẵn sàng một
phút, tính lại khi mất dấu và sau mỗi ván; chủ bàn 15 s, tính từ lần bấm gần nhất, bàn đi vòng theo số ghế tăng dần;
không xoay khi game đóng hay hết mã ván; chủ bàn im mất bàn theo **đồng hồ của chính bàn** rồi ván được chia; một mình
15 phút — không đóng đè lên một lần vào bàn đang trên đường; host nghỉ dần. "Mỗi lượt của ghế vắng
chạy đủ đồng hồ", dấu nước máy đánh trong biên bản và `machine_turns` là của game và của kho (P6.5a, P6.2a); "cả ván do
máy đánh ⇒ rời" đã có từ P6.4a (`TableActorLifeCycleTests.A_seat_the_machine_played_every_turn_of_…`).

### 5.11 Nối lại

Trình tự client buộc phải có (F8), và việc của server ở từng bước:

1. Socket mới tới đường của slot → `[1,"Simms","","",{…}]`.
2. `[1,true]` (client xoá trắng bàn) → `cmd 100` **có `lr`** (§5.8) → `cmd 104`.
3. Client gửi `[3,"Simms",lr.rid,""]` → `[3,true,0,rid,""]` (client bỏ qua khi đang ở bàn, vẫn gửi cho đúng khi ở danh sách bàn).
4. `202` theo pha của bàn:

| Pha lúc JoinRoom tới lượt | Ghế | `202` |
|---|---|---|
| `Waiting`, `Showing` | bất kỳ | `gS:1` (bàn chờ) + phát lại `cmd 5` của các ghế khác. Trong `Showing` ván đã xong ở server: người nối lại bỏ lỡ màn kết quả, thấy số dư mới. **Không bao giờ gửi `re:1` trong pha kết quả** — client sẽ kẹt ở `PLAYING` không có `252` nào tới (TS §6.3) |
| `Dealing`, `Settling` | — | JoinRoom nằm trong làn tới khi pha đó qua (vài mili-giây). Quá 5 s (DB chậm) ⇒ socket bị đóng 1012 (§5.9), client thử lại; không bao giờ là một lời từ chối |
| `Playing` | được chia | `gS:3, re:1, rmT, tfeg, b, Mu, ldc:[…], ps:[…]`; dòng của mình có `cs` (tay bài hiện tại, đã xếp); mọi dòng có `rmC` và `pS` |
| `Playing` | không được chia | ảnh chụp người xem của game (`IWatchedRound`, sửa đổi 2026-11-02); game không cài: `gS:3`, không `re` |

- `pS` (bản này định nghĩa — U2): **3** = ghế tới lượt · **2** = đã bỏ lượt trong vòng đánh hiện tại · **1** = đang trong ván ·
  **0** = không được chia. `rmC` = số lá còn. `ldc` = bộ đang nằm trên bàn, `[]` khi người tới lượt được dẫn. `rmT` = mili-giây
  còn lại của lượt hiện tại, không quá 20.000 — qua **hai lớp kẹp** (FC-6): actor không bao giờ nói với game nhiều hơn đồng hồ
  game đã xin (phần actor cộng thêm cho quãng im lặng là của actor), và khung `202` của TLMN kẹp con số về 20.000 — thanh
  client vẽ; đồng hồ của server dài hơn thanh đó (lề 1.000 ms, lượt đầu thêm 2.500 ms), nên một lần vào lại ở đầu lượt mang
  hơn 20.000 là chuyện thường: khung kẹp, không ném. Một lần vào lại mà game **không dựng được** góc nhìn thì không đổi gì
  ở ghế: socket đang giữ ghế vẫn giữ, watch của lần vào hỏng không được kể gì.
- `cs` chỉ có trong dòng của người nhận; dòng của ghế khác **không có khoá `cs`**.
- Đồng hồ lượt **không dừng** trong lúc một người nối lại (TS B12).
- **Im lặng sau ảnh chụp.** Sau mỗi `202` trả cho một JoinRoom, mọi khung của bàn gửi cho **riêng lần gắn đó** bị giữ trong
  `SeatWatch` một quãng rồi mới đi, đúng thứ tự. Lý do: đường tải-lại-trang đi qua cảnh danh sách bàn, nơi `251` / `252` tới trước
  khi đổi cảnh xong bị **bỏ** (F21); server không phân biệt được đường đó với nối-lại-tại-chỗ mà không phải đoán. Khe đó là một
  lần mờ 0,25 s trên cảnh đã nạp sẵn (TVC:375-383, 395-397 [KIỂM v2]) cộng vài khung hình — S2: khung gửi trong 0,27–0,31 s đầu
  sau `202` bị bỏ (0,37–0,39 s khi trang chỉ còn 16 khung hình/giây); bàn vẽ xong sau 0,33–0,40 s (0,46 s khi chậm); nối lại
  tại chỗ thì không có khe. **Quãng im lặng: 600 ms** (lead chốt 2026-10-10; `TablePolicy.SnapshotQuiet`). **Khung `[4]` gỡ ghế
  cũng đứng sau quãng im lặng** — `SeatWatch` giữ cả khung cuối của nó: tới trong khe đó, khung ném client ra sảnh chính
  (S8-b2). **Ghế tới lượt trong quãng im lặng thì hạn lượt của nó cộng thêm phần im lặng còn lại**
  (§5.3) — đổi tab giữa ván là chuyện thường ngày, không phải góc hiếm.
- **Không phát lại `251`** sau `202` (hệ cũ làm vậy cho client Go88 — §3.2).

### 5.12 Rời bàn và gỡ ghế

| Tình huống | Server |
|---|---|
| `[4]` từ socket đang gắn; ghế được phép rời (`MayLeave`: bàn `Waiting` / `Showing`, hoặc ghế không được chia ván đang chạy) | gỡ ghế (giao thức bớt ghế, §5.8), trả `[4,true,0,0,0,""]`, phát `200 t=2`, chuyển chủ bàn nếu cần |
| `[4]` từ ghế được chia, ván đang chạy (`Dealing` / `Playing` / `Settling`) | `[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]` — đúng từng ký tự (F19) ⇒ client nối lại và vào lại ván. Ghế giữ nguyên |
| `[4]` từ socket không gắn, trong khi **một socket khác** của người đó đang gắn ghế (tab cũ đã bị thay) | `[4,true,0,0,0,""]` — client đó về danh sách bàn; **ghế không bị chạm** (hệ cũ: lệnh rời của socket bị thay nhả ghế đang sống) |
| `[4]` từ socket không gắn của người có ghế mà **không socket nào** đang gắn ghế đó (vừa nối lại, chưa kịp vào lại — đồng hồ kết ván cũ của client gửi nó khi người chơi đã bấm rời-khi-hết-ván: F38, S9-c) | xét như lệnh rời thật của ghế: được phép thì gỡ ghế, giữa ván thì từ chối bằng đúng câu. Không bao giờ nói "bạn đã rời" mà giữ ghế lại |
| Socket đứt, zone đăng xuất, bị đá | ghế giữ; chính sách vắng mặt §5.10 |
| Server gỡ ghế (vắng, ngồi im, sau ván, bàn đóng, nghỉ dần) | gỡ gắn trước; socket vừa gắn nhận **một** `[4,true,0,0,0,<câu chữ>]` — sau quãng im lặng của §5.11 nếu nó vừa nhận ảnh chụp — ⇒ client rời ngay và hiện câu đó ở danh sách bàn (F33; S4, S8: đọc được 2,07–2,13 s); lệnh client còn gửi trên socket đó trong 1,5–2,6 s kế tiếp bị bỏ và đếm (§5.9); người còn lại nhận `200 t=2` |
| Ván bị huỷ hoặc cách ly, bàn đóng (nghỉ dần quá trần, lỗi bàn, dừng host, lệnh của người vận hành) | như trên, câu chữ **theo kết cục thật**: "đã hoàn" chỉ khi huỷ-hoàn đã `COMMIT`; ván đã quyết toán thì không bao giờ nói "đã hoàn"; cách ly thì nói "đang được kiểm tra". Mỗi ghế còn có một dòng `player_notice` cho lần đăng nhập sảnh kế (§5.8) |

- **Không bao giờ `200 t=2` cho một ghế đang có bài** (F20, và bài học hệ cũ). Luật giữ ghế tới hết ván bảo đảm điều đó.
- **Mọi đường ra khỏi "đang chơi" là `252`, khung rời bàn, hoặc socket bị đóng** (client nối lại và nhận `cmd 100` nói thật) —
  client không có đường nào khác để thoát `PLAYING`.
- Ghế của người đã đi được nhả **ngay khi ván chốt** (cuối pha kết quả) — họ vào bàn khác được liền (kịch bản
  `simms-roi-ban-vao-ban-khac.js` của hệ cũ).

### 5.13 Chat và "Báo quây"

Như đã cài ở P6.4b (`TableActor.Round.cs`: `OnChat`, `OnReport`; `TableCommands`). Cả hai là lệnh **của khung** — game
không được nhận số `102` hay `106` làm lệnh của mình — và đều thuộc loại **bỏ được** (`QueueClass.Droppable`): không gì
của một ván treo vào chúng.

- **`102 {mgs}`**. `mgs` phải là chuỗi; **cắt ở 150 ký tự** (trần của ô nhập; đếm theo ký tự Unicode, không bao giờ cắt
  đôi một ký tự ngoài mặt phẳng cơ sở); rồi **luật một dòng của nền tảng** — luật chat Tài Xỉu đã học từ các vòng soát P5. Lõi khung
  **không gọi tên game nào** (phép kiểm cấu trúc `The_frames_core_knows_no_game`), nên luật được **trao** cho nó:
  `TableServices.ChatLine`, một ô **bắt buộc** — host (P6.6) trao `TaiXiuChatCommand.Line`; quên thì không biên dịch được.
  Luật đó: tab thành khoảng trắng; dòng **bị bỏ lặng lẽ** nếu không có gì hiển thị được
  (rỗng, toàn khoảng trắng — client gửi cả khi ô nhập mất tiêu điểm, F28 —, toàn ký tự vô hình), có xuống dòng hay ký tự
  điều khiển khác, có quá ba dấu chồng liên tiếp, hoặc có ký tự đảo chiều chữ. (Bản thiết kế trước viết "bỏ ký tự điều
  khiển": như đã cài là **bỏ cả dòng** — một luật cho cả nền tảng; ô nhập của client là một dòng, không gõ được xuống
  dòng.) Dòng qua được thì phát `[5,{cmd:102,uid,mgs}]` cho **mọi socket đang gắn của bàn, kể cả người gửi và ghế chỉ
  ngồi xem** — ở bàn chờ, trong ván và trong pha kết quả; **ghế ngồi xem cũng gửi được** (lead xác nhận 2026-10-10). Lệnh
  từ một socket không còn là socket của ghế thì bị bỏ. Ngân sách theo người, ở cổng: 3 tin liền, rồi 1 tin / 2 s
  (`table.chat`); vượt thì bỏ và đếm, không trả lời gì. Chưa lọc từ (P8). Không lưu. Số đo `tables.chat{told | dropped}`.
  Ở bàn 4 ghế client chỉ **vẽ** một `102` khi ghế của chính trang đó đã lộ danh tính (TLFS:560-564) — đó là luật của
  client; server vẫn phát, không vá vòng quanh nó: ẩn danh là hình thức (đã chốt), `uid` đằng nào cũng đã lên dây.
- **`106`** ("Báo quây"; nút chỉ có ở bàn 4 ghế — server nhận ở mọi cỡ bàn). Bàn trả `[5,{cmd:106,mgs}]` với câu s
  **ngay, lần nào cũng trả**, cho riêng người gửi, và giao một dòng `game.card_report` — bàn, **ván đang chơi** nếu bàn
  đang ở pha chơi (không thì không nêu ván), người báo, ai đang ngồi ghế nào (mọi ghế, kể cả người báo và người ngồi
  xem) — cho `RegistryWriter`: ván không chờ DB (§5.8). **Ghi nhiều nhất một dòng mỗi 60 s cho mỗi ghế**
  (`TablePolicy.ReportEvery`); báo lại trong quãng đó vẫn được trả câu s, không ghi (`tables.reports{recorded | answered
  only}`). Quãng 60 s là của **lần ngồi**: rời bàn rồi ngồi lại là một ghế mới — ngân sách của cổng (`table.report`: 2 lần
  liền rồi 1 lần / 5 s mỗi người) mới là thứ chặn lũ; nó cố ý **không** là 1 lần / 60 s, vì lần bấm thứ hai sẽ không nhận
  được câu mà client chờ để hiện. Bộ ghi gửi lại dòng tới khi DB trả lời (có thể ghi hai lần — chấp nhận); host chết
  trước khi dòng được ghi thì mất dòng đó (chấp nhận). Biên bản ván và các cột `login_ip`, `device_id`, số lượt máy đánh
  của `card_round_seat` cho người điều tra đủ dữ liệu về sau (P8).
- **Test:** `TableChatAndReportTests` (22 test); bảng lệnh của TLMN (`TienLenGameTests`: `5, 102, 106, 253, 254`; `102` và
  `106` bỏ được, phần còn lại có thứ tự).

### 5.14 Bảng lệnh — mức hợp đồng

"Sai thì" = client làm gì khi server vi phạm. Nguồn là mục của bản trinh sát (qua đó tới `tệp:dòng`) hoặc dòng tự đọc.

**Sảnh** — C→S `[6,"Simms","channelPlugin",{cmd,…}]`, S→C `[5,{cmd,…}]`:

| `cmd` | Ai gửi, ô | Khi nào | Nghĩa vụ server | Sai thì | Nguồn |
|---|---|---|---|---|---|
| 300 | C: `gid, aid:1` | mở danh sách bàn, nút tải lại, đổi solo / 4; mỗi 5 s tới khi có trả lời | `rs` luôn là mảng; mỗi dòng đủ `inc, gid, rid, b, sid, Mu, uC, mM, mMBI, MMBI, hpwd, hg`; `gid` = gid đang hỏi; ≤ 15 mức cược mỗi `Mu` | thiếu `rs` ⇒ TypeError, không hỏi lại; `gid` khác ⇒ cả danh sách đổi game; mức thứ 16 ⇒ danh sách không hiện | TS §4.1 |
| 313 | C: `gid, aid, b, Mu` | bấm ô mức cược (màn che không hạn chờ) | **luôn trả lời**: `{cmd:313, ri:{rid, sid, gid, b, Mu}}` hoặc `{cmd:313, mgs}`; `ri.sid` là một `servers[].id` | im lặng ⇒ màn che đứng tới khi tải lại trang; `sid` lạ ⇒ không có gì xảy ra | TS §4.2; TVC:418-443 [TỰ ĐỌC] |
| 308 | C: `gid, aid, b, Mu, pwd, iJ` | popup tạo bàn | như 313 | như 313 | TS §4.3 |
| 307 | C | (TLMN không có nút) | trả `{cmd:307, mgs}` | — | TS §4.1 |
| 303 | C: `rid` | bấm ghế trống trong bàn (màn che không hạn chờ) | luôn `{cmd:303, us:[]}` | thiếu `us` ⇒ TypeError, màn che đứng | TS §4.6 |
| 310 | C; S đẩy | `show()` của màn bàn; server đẩy khi sổ đổi | `As` có đủ `gold` và `safe` | thiếu `As` ⇒ TypeError | P4 C12; BFS:170-183 [TỰ ĐỌC] |
| 100 | S | sau mỗi `[1,true]` của zone `Simms` | `As.gold`, `id`, `dn`, `uid`; **`lr:{rid, sid, gid}` khi và chỉ khi người đó có ghế vào lại được**; không bao giờ `lg`; trên đường của một slot chưa sẵn sàng thì **không trả lời**: `HoldLogIn` giữ LogIn tối đa 20 s (hỏi lại cửa mỗi 250 ms, vẫn trả ping) rồi mới đóng socket (§5.9) | trong bàn mà không `lr` ⇒ client bỏ bàn; có `lr` mà JoinRoom bị từ chối ⇒ bàn trắng mãi; thiếu `sid` ⇒ không có gì xảy ra; ở cảnh sảnh mà có `lr` ⇒ tab đó tự vào bàn (F35) | TLFS:590-609 [TỰ ĐỌC]; LVC:2179-2197 [KIỂM v2]; TS §6.2 |

**Phòng** — C→S `[3,…]`, `[4,…]`, `[5,"Simms",rid,{cmd,…}]`; S→C `[3,…]`, `[4,…]`, `[5,{cmd,…}]`:

| Khung | Ai gửi, ô | Khi nào | Nghĩa vụ server | Sai thì | Nguồn |
|---|---|---|---|---|---|
| `[3,"Simms",rid,pwd]` | C | sau `ri`; sau `lr`; sau khi đổi máy chủ | trả `[3,true,0,<rid thật>,""]` **rồi một `202`**, hoặc `[3,false,0,0,"<câu>"]` — **chỉ** cho JoinRoom mang **số bể**; JoinRoom mang `rid` thật mà không nhận được (ghế không còn, quá hạn, làn đầy, phòng của slot khác) thì **đóng socket 1012**, không bao giờ `[3,false]` (§5.9) | chỉ số 3 sai ⇒ mọi khung trong bàn mang `rid` sai; được-vào mà không `202` ⇒ bàn vô hình; từ chối lúc đang ở bàn ⇒ bàn trắng | TVC:496-507, BFS:158-160 [TỰ ĐỌC] |
| `[4,"Simms",rid]` | C; S tự gửi khi gỡ ghế | nút rời (chỉ khi client nghĩ ván không chạy); quay lại tab lúc chờ; server gỡ ghế / đóng bàn | trả lời bằng **6 phần tử, chỉ số 5 là chuỗi** — `[4,true,0,0,0,""]` hoặc lời từ chối giữa ván bằng đúng câu k, không câu nào khác; bàn không trả lời kịp ⇒ **đóng socket 1012** (§5.9); khung do server tự gửi là `[4,true,0,0,0,<câu>]`, **một lần**, chỉ tới socket vừa gỡ gắn; không bao giờ `reason 3` | thiếu chỉ số 5 ⇒ toast `undefined`; câu từ chối khác một ký tự ⇒ client rời bàn trong khi ghế còn trong ván; khung tới khi client đã ở danh sách bàn ⇒ ra sảnh chính (F34) | TLFS:536-544 [TỰ ĐỌC]; BFS:126-128, 162-164 [KIỂM v2] |
| `202` | S: `b, gS, rmT, aid:1, Mu, hpwd:false, tfeg, ps[], re?, ldc?`; dòng `ps`: `uid, sit, dn, m, C, a, r, pS, rmC, cs?` | sau mỗi JoinRoom được nhận; sau `203`; cho ghế ngồi xem lúc chia và cuối pha kết quả | người nhận **phải có trong `ps`**; `sit` 0…3 không trùng; `uid` so `==` được với `cmd 100.uid`; `dn` chuỗi; `a` là URL ảnh tải được; `tfeg` luôn có; nối lại: `re:1`, `ldc` là mảng, `cs` chỉ ở dòng của mình; theo sau là các `cmd 5` phát lại khi bàn chờ | mình không có trong `ps` ⇒ không vẽ ai; thiếu `ps` / `ldc` / `cs` (nối lại) ⇒ TypeError; `rmC` / `pS` sai ⇒ đếm bỏ lượt lệch; `re:1` trong pha kết quả ⇒ kẹt `PLAYING` | TLFS:658-714 [TỰ ĐỌC]; TS §5.1, §6 |
| `200` | S: `t:1, p:{uid, sit, dn, m, C, a, r}` hoặc `t:2, p:{uid}` | có người ngồi / ghế bị gỡ | `p` luôn có; không `t:2` cho ghế đang có bài | thiếu `p` ⇒ TypeError; `t:2` giữa ván ở bàn 4 ⇒ client xoá bàn sớm một lượt | TLFS:715-737 [TỰ ĐỌC]; TS §5.2 |
| `203` | S: `uid` | đổi chủ bàn | theo sau là `202` + phát lại `cmd 5` cho mọi ghế | chỉ `203` ⇒ không ai còn nút SẴN SÀNG | TLFS:614-626 [TỰ ĐỌC] |
| `5` | C: `{cmd:5}`; S: `{cmd:5, uid}` | SẴN SÀNG, BẮT ĐẦU, tự sẵn sàng sau `202` | dội cho cả bàn **kể cả người gửi**; idempotent; phát lại sau mọi `202` lúc chờ, **và cho chủ bàn sau mọi lần bắt đầu bị từ chối** (sau `cmd 1` — §5.10, S11) | không dội cho người gửi ⇒ người đó không vào `PLAYING`, `252` làm nó chia bài lại | TLFS:628-633 [TỰ ĐỌC]; TS B3 |
| `250` | S: `cs[13], tP:{uid}, lpi:[uid…]` | sau khi tiền giữ `COMMIT` | riêng từng ghế; đúng 13 mã, đã xếp; `lpi` = mọi ghế được chia; không gửi khi client còn trong pha kết quả; **không gửi khi ăn trắng** | < 13 lá ⇒ lượt đầu không bao giờ bắt đầu; tới khi client còn `PLAYING` ⇒ client tự nối lại; gửi nhầm ghế ⇒ **lộ bài** | TLFS:738-745 [TỰ ĐỌC]; TS §5.4 |
| `253` | C: `cs:[mã…]` | nút ĐÁNH BÀI | xét đủ luật (client gửi được nước sai — F18); nhận ⇒ `251` hoặc `252`; từ chối ⇒ `cmd 1` | không trả lời gì ⇒ nút đứng nguyên tới `251` kế | TS §5.5, §9.5 |
| `254` | C | nút BỎ LƯỢT (client không kiểm gì) | như `253`; bỏ lượt khi đang dẫn ⇒ `cmd 1` | — | TS §5.5 |
| `251` | S: `fP:{uid, pS, dCs?}, tP:{uid}` | sau mỗi nước không kết ván, kể cả nước máy đánh hộ | `fP` và `tP` luôn là object; `pS:1` ⇒ `dCs` là mảng đã xếp; **bỏ lượt là `pS:2`, không `dCs`**; một khung cho mỗi lần bỏ lượt; không bao giờ `fP.rfu`, `fP.lm`; `fP.mX` là ô **tuỳ chọn**, số nguyên > 0, có ở khung của một **cú chặt** và **chỉ** ở đó: giá của thứ bị chặt × mức cược (chủ dự án chốt 2026-10-10, "chặt nào tính chặt đó"; bảng giá ở §5.6) ⇒ client hiện "+N" ở người chặt, "−N" ở người bị chặt, 3 s; không đồng nào chạy lúc đó. Cú chặt làm hết bài không có `251`: nó chỉ nằm trong số ròng của `252` | thiếu `fP` / `tP` ⇒ TypeError; bỏ lượt gửi thành `pS:1, dCs:[]` ⇒ đếm vòng lệch; `fP.rfu` ⇒ TypeError | TLFS:746-770 [TỰ ĐỌC]; TS §5.6 |
| `252` | S: thường `fP:{uid, dCs, m, mX}, ps:[{uid, m, mX, cs}]`; ăn trắng `ps:[{uid, m, mX, cs[13], whR?}]` | **sau** `COMMIT` quyết toán | `ps` luôn là mảng; một dòng cho **mọi** ghế được chia (thường: `fP` là dòng của người thắng); `m` trên mọi dòng (= `balance_after`, §5.7); `mX` trên mọi dòng là **số ròng** của ghế trong cả ván — phần cuối ván ± các khoản chặt của nó (§5.6) —, dấu nào cũng được ở dòng nào (ghế không về nhất có thể dương, người về nhất có thể ≤ 0; 0 hiện "-0"); không bao giờ `sm`, `rfu`; kết ván thường **phải có `fP`** (người hết bài); ăn trắng **không** có `fP` và không có `250` trước | thường mà thiếu `fP` ⇒ client chia bài lại; ghế được chia không có dòng ⇒ đồng hồ của nó chạy mãi; dòng của mình thiếu `cs` (ăn trắng) ⇒ TypeError | TLFS:771-789 [TỰ ĐỌC]; TS §5.7 |
| `102` | C: `mgs`; S: `uid, mgs` | chat, câu nhanh, biểu cảm (`emo_N`) | dội cả người gửi; bỏ chuỗi rỗng | — | TS §5.9 |
| `106` | C; S: `mgs` | "Báo quây" | luôn trả lời (popup) | — | TS §5.9 |
| `1` | S: `mgs` | từ chối nước đi, từ chối bắt đầu, thông báo | `mgs` luôn là chuỗi; sau một lần **từ chối bắt đầu** mà bàn còn chờ, chủ bàn nhận tiếp các `cmd 5` phát lại — chỉ `cmd 1` thì nút BẮT ĐẦU của nó mất hẳn (S11) | thiếu `mgs` ⇒ TypeError | TS §11 |
| `7` | S: `message, t:3` | — | **không dùng**: ở cảnh sảnh, nút của popup này đăng xuất người chơi (F37) | — | TLFS:582-587; LVC:2145-2157 [KIỂM v2] |

Câu chữ của mọi `mgs` / `msg` ở phụ lục của §12.

### 5.15 Mục lục dự kiến của `docs/HOP-DONG-TIEN-LEN.md`

**Đã viết ở P6.0b** (931 dòng, `main` = `f67d15f`) từ §5.14, mỗi khẳng định dẫn dòng client đã được mở lại: (0) nguồn, ký hiệu, mã hiện thực hợp đồng · (1) vận chuyển: socket, phong bì, hai
bộ mã, đường của slot, `servers[]`, client định tuyến theo cảnh · (2) sảnh và số bể · (3) vào / rời phòng, đổi máy chủ, gắn
socket–ghế · (4) ảnh chụp `202`: ba dạng, `pS` / `gS` do server này định nghĩa · (5) `200`, `203`, `5` và luật phát lại · (6) ván:
`250`–`254`, bảng sự kiện luật → khung, mã `whR` · (7) nối lại · (8) thời gian · (9) tiền trên dây · (10) luật đã chốt và chỗ
client khác luật · (11) chat, "Báo quây" · (12) câu chữ · (13) lỗi sẵn của client · (14) đừng nhầm với hệ cũ / Go88 (§3.2) · (15)
kết quả mười phép thử S1–S10 và những điều [CHƯA BIẾT] còn lại. Thêm hai phụ lục: **A** — chín chỗ bản thiết kế v2 lệch mã
client / mã luật, hợp đồng viết gì (bản này đã được sửa tại chỗ theo đó); **B** — tiền chặt: luật chủ dự án đã chốt và những gì đi theo nó.

### 5.16 Host giữ bàn: rào, khôi phục, nhịp tim, quét, nghỉ dần, xả, vận hành

**Rào theo lần khởi động — và một chốt cấu trúc cho lần giữ.** Giao dịch giữ, giao dịch quyết toán, chèn bàn, chèn ghế đều kèm
`EXISTS (SELECT 1 FROM game.card_host h WHERE h.slot = $slot AND h.incarnation = $me AND h.epoch = $epoch)`. Rào **không có
điều kiện thời gian**: một host bị treo rồi tỉnh dậy vẫn hợp lệ nếu chưa ai lấy slot của nó (bài học D-2 của P5: quyền lái hết
hạn theo giờ làm kết cục thành cuộc đua). Chỉ hai thứ đổi `epoch`: lần khởi động kế của chính slot, và `TableReaper`.
- Phép `EXISTS` đó là một lần **đọc thường** dưới READ COMMITTED — nó từ chối sớm, nó **không** phải hàng rào. Với quyết toán và
  huỷ, tính đúng nằm ở phép so-và-đổi `status` của dòng ván. Với **giữ** thì chưa có dòng nào để so: lần giữ của một tiến trình đã
  bị rào có thể `COMMIT` sau lượt quét của bên rào. Vì vậy lần giữ đọc dòng `card_table` của chính bàn `FOR SHARE` và đòi `status
  = 1`; còn khôi phục và `TableReaper` **đóng mọi bàn của epoch cũ trước** (một `UPDATE` — nó chờ các lần giữ đang bay, và mọi lần
  giữ tới sau nó đều thấy bàn đã đóng), **rồi mới** quét ván. Dòng nhịp tim không bị khoá bởi việc này.

**Khởi động** (`TableHost`, trước khi cửa bàn mở):
1. `UPDATE game.card_host SET epoch = epoch + 1, incarnation = $new, heartbeat_at = clock_timestamp(), ready_at = NULL,
   suspect_at = NULL WHERE slot = $me RETURNING epoch, state` — rào mọi lần chạy trước của slot này.
2. Đóng mọi bàn còn mở của các epoch cũ; rồi với mỗi ván `status = 1` của các epoch cũ: huỷ-hoàn (mỗi ván một giao dịch, lý do 1
   "host chết"), ván nào huỷ bị phanh từ chối thì **cách ly** — nó ra khỏi vòng lặp này; rồi kết thúc mọi dòng ghế của các bàn đó
   — ghế của ván vừa huỷ đã có thông báo "đã hoàn" do chính giao dịch huỷ ghi; các ghế còn lại nhận thông báo "bàn đã đóng".
3. Lặp bước 2 tới khi `SELECT count(*)` các ván `status = 1` của epoch cũ = 0 — **so sánh, không chỉ in**; DB lỗi thì thử lại,
   cửa bàn vẫn đóng (bài học D-3). Một ván không huỷ được **không** giữ cửa đóng mãi: nó đã sang trạng thái 4.
4. `UPDATE … SET ready_at = clock_timestamp()` rồi mở cửa bàn. Cho tới lúc đó `LogIn` của mọi socket tới đường của slot bị **giữ chờ** — tối đa
   20 s, rồi mới đóng 1012 (§5.9).
   Kestrel thì đã nghe từ trước (sảnh và minigame cần). Đây là bài học `DonChipKet` của hệ cũ: quét xong **rồi mới** nhận người.
- Việc huỷ đi qua cửa DB riêng của bàn (§5.18), không qua cửa của socket; trong lúc đó đường của slot không nhận ai nên khôi phục
  không tranh DB với đàn socket quay lại.

**Nhịp tim** (vòng riêng, 2 s một lần, **trên một kết nối DB của riêng nó, ngoài bể** — như kết nối nghe của bus; mỗi câu lệnh
có ngân sách 2 s — bài học D-7): `UPDATE … SET heartbeat_at = clock_timestamp(), suspect_at = NULL WHERE slot = $me AND
incarnation = $me AND epoch = $epoch RETURNING state, retire_by`, kèm đọc `game.game_switch` và các bàn của mình có
`close_requested_at`. 0 dòng ⇒ host **đã bị rào**: dừng mọi bàn mà không huỷ gì (bên rào sẽ huỷ), báo lỗi dịch vụ, host khởi động
lại. DB không trả lời ⇒ thử tiếp; không tự làm gì khác. Nhịp tim nằm chung bể với việc nó bảo vệ là "một phao cứu sinh buộc vào
con tàu đang chìm": một đàn đăng nhập làm cạn bể là đủ để slot bị rào nhầm. Số đo `tables.heartbeat.lag` có cảnh báo.

**`TableReaper`** (ở `worker`, 15 s một lượt, vòng được giám sát) — cho trường hợp một màu chết hẳn và không ai khởi động lại nó:
- Lượt 1: slot có `incarnation` mà `heartbeat_at` cũ hơn 60 s ⇒ ghi `suspect_at = clock_timestamp()`.
- Lượt 2 (≥ 15 s sau): `suspect_at` vẫn còn (không nhịp tim nào tới từ đó) ⇒ **rào** (`epoch + 1`, `incarnation = NULL`,
  `ready_at = NULL`, có điều kiện trên `epoch` đã thấy), rồi đúng thứ tự của khôi phục: đóng bàn ⇒ huỷ-hoàn / cách ly ván ⇒ kết
  thúc ghế ⇒ thông báo ⇒ **ghi `ready_at`** (slot không còn ai giữ nhưng đã quét xong — lúc đó màu kia mới trả lời socket tới
  đường của slot này, §5.9). `state` **không đổi**: nó là ý định của lần triển khai, không phải tình trạng sống-chết.
- Sau một lần DB sập dài, host sống gửi nhịp tim trong 2 s đầu DB về, trước lượt 2 ⇒ **không huỷ nhầm**. Và tiền đúng không
  phụ thuộc các con số này: host bị rào nhầm thì quyết toán của nó nhận 0 dòng, huỷ-hoàn đã chạy đúng một lần.
- Cũng dọn: ván `status = 1` và bàn còn mở có `host_epoch` khác `epoch` hiện tại của slot (sót lại khi bước khôi phục bị cắt
  ngang, hoặc một lần giữ lọt qua khe trước khi có chốt cấu trúc).
- **Bộ gỡ ván "còn ngờ"** (§5.2; sửa đổi 2 của mối nối, điểm 3): mỗi lượt gọi `ITableSlots.SweepRoundsInDoubtAsync(khoảng
  chờ, câu "đã hoàn", câu "đang được kiểm tra")` — trên **mọi** slot, kể cả slot có host đang sống khoẻ: các ván này nằm dưới
  một epoch **còn sống**, nơi không lượt quét epoch cũ nào và không lần rào nào chạm tới. Nó huỷ-hoàn (lý do 3) mọi ván
  `status = 1` mà dòng bàn đã đóng ít nhất khoảng chờ, ghi thông báo cho mọi ghế của ván, cách ly ván nào lần huỷ bị phanh từ
  chối, và trả ba con số (đã huỷ, đã cách ly, còn lại). Idempotent: mỗi lần huỷ mang khoá của chính ván. `Unavailable` ⇒ lượt
  sau làm tiếp. Số đo `tables.doubt.swept{outcome}`; mỗi ván nó gỡ được là một dòng Warning mang mã ván.

**Nghỉ dần** (trạng thái 2, §4.4): không nhận ghế mới; không chia ván mới — bàn `Waiting` đóng ngay (khung rời bàn + câu chữ),
nên không còn cú bắt đầu nào tới một bàn của host đang nghỉ dần; bàn đang chơi đóng ở cuối pha kết quả; quá `retire_by` (so bằng đồng hồ DB, đọc ở nhịp tim) ⇒
ván còn lại bị huỷ-hoàn (lý do 2) và bàn đóng. Không còn bàn và `RegistryWriter` đã ghi hết ⇒ ghi `state = 0`. Tiến trình **không
tự thoát**: nó còn phục vụ sảnh và minigame tới khi kịch bản triển khai dừng nó.

**Xả** (`IDrainParticipant`, khi nhận `SIGTERM`): nếu còn bàn (dừng hẳn, hoặc host tự dừng vì một vòng nền chết): thôi chia; ván
đang `Settling` được làm cho xong; ván đang chơi bị huỷ-hoàn (lý do 4) qua cửa DB của bàn; mọi ghế nhận khung rời bàn; bộ ghi sổ ghế xả hết hàng; bàn và ghế được
đóng trong DB; thoát sạch thì ghi `incarnation = NULL` và giữ nguyên `ready_at`. `state` của slot không đổi (một lần khởi động lại đơn thuần thì slot phục
vụ tiếp). Câu lệnh hỏng thì thử lại tới hết phần thời gian được chia; nhịp tim chạy tới
khi việc này xong (bài học D-1). 5.000 ván: ước 5–10 s [ƯỚC từ số P1; đo ở M3], trong phần 60 s. Còn sót ⇒ lần khởi động kế,
hoặc `TableReaper`.

**Như đã cài ở P6.6 (phần host; nhánh `p6/host-full`) — thay cho phần A dưới ở bốn điểm.** (1) **Nhịp tim** 2 s một lần
trên bể **một** kết nối của riêng nó (`gamehost-tables-heartbeat`), đọc trạng thái của slot và **làm theo**: 1 phục vụ —
nhận ghế mới; 0 dừng — đã quét, sẵn sàng, không nhận ghế mới (màu vừa dựng cho lần triển khai, trước `tables-switch`) —
nhưng một lần bấm vào bể tới khi nhịp cuối nói 0 thì **hỏi slot ngay** (một nhịp tim lấy ngay, chờ tối đa `AskPatience`): sảnh gửi
lần bấm tới slot mà DB nói đang phục vụ chỉ ≤ 1 s sau lần đổi, còn host biết ở nhịp kế, tới 2 s sau — trước đây lần bấm trong
khoảng đó đọc "bận" (CI của đợt triển khai 3b bắt được);
2 nghỉ dần — không nhận ghế mới, bàn chờ đóng ngay và bàn đang chơi đóng ở cuối pha kết quả (câu o), quá `retire_by` thì
huỷ-hoàn ván còn chạy (lý do 2, câu q), và khi không còn bàn **và bộ ghi đã ghi hết** thì `MarkStoppedAsync` — điều
`gamehost.sh` chờ; bàn người vận hành đòi đóng (`close_requested_at`) đóng ở nhịp kế. Trạng thái 2 → 1 (đổi ngược về
slot này khi nó đang nghỉ — soát rs2, M2): host **phục vụ lại** — bàn còn mở chơi tiếp và nhận ghế lại, bàn đã đóng thì
thôi (dòng Warning). (2) **Bị rào** — do nhịp tim, lần đánh dấu, hay lời gọi
tiền của một bàn: mọi bàn dừng tại chỗ, **không huỷ gì**, cửa slot đóng, không nhận ghế, và tiến trình **không bao giờ
chiếm lại** slot (hết cảnh hai tiến trình rào nhau vòng vòng khi `restart: unless-stopped` dựng lại một màu); host vẫn
sống (sảnh, minigame). Lúc khởi động, slot đang được một tiến trình **còn đập** (nhịp tim ≤ 6 s) giữ thì **không chiếm**
— chờ tới khi nó rảnh. (3) **Cửa của slot kia** đọc từ bảng slot (đọc lại mỗi 1 s): có tiến trình giữ ⇒ đóng; không ai
giữ và đã quét ⇒ phục vụ không bàn (trang về danh sách bàn); không ai giữ và chưa quét ⇒ giữ `LogIn`; `lr` chỉ trỏ ghế ở
slot kia khi slot đó được giữ, đã quét **và nhịp tim ≤ 6 s**. (4) **Dừng sạch** ⇒ `ReleaseAsync` (không ai giữ, giữ
`ready_at`): trang còn ở đường slot cũ được màu nào trả lời cũng về danh sách bàn; còn ván "còn ngờ" thì không nhả (lần
khởi động kế quét). Bể của bàn: tiền 4 + sổ ghế 2 + nhịp tim 1 = 7 kết nối; hai màu cùng chạy: 40 + 40 + (40 + 7) × 2 = 174
/ 180. **Triển khai** (`gamehost.sh`, mọi quyết định đọc từ DB qua `worker tables-list` — cả màu đang phục vụ: màu có slot
đang 1, không theo tệp trạng thái): bước 0 — slot đang 2 là lần đổi dở: chờ nó về 0, xả màu đó trước; bước 1 — màu nghỉ
chỉ được dựng khi slot của nó ở 0, chờ nó giữ slot và đã quét; bước 2 — `worker tables-switch --to <slot> --limit 600 --by
gamehost.sh` (0 xong; 4 hỏi lại; sau mỗi mã khác 0 đọc DB: slot mới đã 1 ⇒ coi như xong — câu trả lời mất mà lệnh đã áp;
không đọc được ⇒ để nguyên màu mới, thoát 1; còn lại mới gỡ màu mới, màu cũ không bị đụng); bước 3 — chờ slot cũ về 0,
tối đa **`retire_by` của chính slot đó** + 30 s (không theo trần của lần chạy này), rồi xả dù sao; slot đang 2 mà màu của
nó **không chạy** ⇒ dựng lại màu đó, một lần — nó chiếm slot, quét epoch trước (huỷ-hoàn ván còn treo) và đánh dấu 0 (test
trên PostgreSQL) — rồi xả; slot **quay về 1** ⇒ không xả, màu đó phục vụ, thoát 1 (soát rs2: M1, M2, L1, L2); bước 4 — xả
màu cũ. `GAMEHOST_RETIRE_NOW=<n>` =
trần 0, chỉ khi n đúng bằng số ván slot đang phục vụ đang chơi. Ván đang chơi lúc đổi màu **chơi hết và quyết toán** trên
màu cũ (test trên PostgreSQL: hai host, slot 1 và 2). Staging `--tables`: api `Tables__Servers=1,2`, xanh dương slot 1, lục
slot 2.

**Như đã cài ở P6.L phần A — host của MỘT slot** (`Tables/TableHost.cs`, `Games/CardTableHosting.cs`). **Một công tắc,
mặc định TẮT:** `Tables:Slot` (biến môi trường `Tables__Slot`), `1`…`9` = slot host này giữ; không có / rỗng = host không
giữ bàn bài và `AddCardTables` không đăng ký **một dịch vụ nào** (có test); giá trị khác thì host chết lúc khởi động. Bật
lên, theo thứ tự: kho của mối nối 1 — **ba bản `CardTableStore` trên ba bể**: tiền của ván và câu lệnh của slot trên bể
riêng **4** kết nối (`gamehost-tables-money`), sổ ghế của chính các bàn (bộ ghi, `INSERT` của lần vào bàn) trên bể riêng
**2** (`gamehost-tables-seat-book`) — 4 + 2 là 6 giấy phép của §5.18; kho không giữ giấy phép nào, mỗi lời gọi lấy một kết
nối của bể —, và lần đọc vị thế của `LogIn` (cổng) trên **bể chung** của nền tảng, dưới cửa DB của socket, đúng chỗ lần đọc
số dư nó thay —, công tắc game, Tiến Lên, chính sách, số đo, đồng hồ bàn, nguồn
xáo bài, bể mã ván, bản đọc công tắc của host (2 s một lần; game chưa đọc được hay không có dòng = đóng), `RegistryWriter`,
`TableServices` (`ChatLine`, `GameIsOpen`), `TableHost` (dịch vụ nền **và** người tham gia bước xả), `RoomServices` cho
cổng. `TableHost`: **chiếm slot → quét epoch cũ, lượt này tới lượt khác tới khi DB đếm 0 ván còn chơi → đánh dấu đã quét →
mới dựng bàn và mở cửa**; mỗi câu lệnh gửi lại tới khi được trả lời (200 ms → 3 s); trong lúc đó cửa trả `HoldLogIn`, phòng
không nhận ai, không chỉ ai về bàn, không kết thúc dòng nào (dòng của epoch cũ là của lượt quét). Đánh dấu bị từ chối (slot
đã bị lần khởi động khác lấy) hay một bàn thấy rào ⇒ host dừng, lần khởi động kế chiếm lại. Đồng hồ bàn, bể mã ván, bộ
ghi, bản đọc công tắc và vòng của chính host là các vòng được giám sát: một vòng chết ⇒ host dừng. Bộ gỡ ván còn ngờ chạy
**ở host**, 15 s một lượt, khoảng chờ `CardTableStore.DoubtGrace` (60 s). Xả: mọi bàn đóng (ván đang chơi bị huỷ-hoàn, lý do
4) rồi chờ `WhenWrittenAsync` — rồi cổng mới đóng socket. Câu kho để lại ở lượt quét: "đã hoàn" (p) cho ghế của ván bị huỷ,
"đang kiểm tra" (u) cho ván bị cách ly, **"Bàn đã đóng." (w)** cho các ghế khác. **Chưa có (P6.6):** nhịp tim,
`TableReaper`, nghỉ dần, slot thứ hai (đường của slot khác bị đóng `CloseForNow`), `state` của slot (host phục vụ slot cấu hình
nêu bất kể `state`), nhả slot lúc dừng sạch (lần khởi động kế chiếm và quét). **Hệ quả cho triển khai trong lát mỏng:** hai
màu cùng `Tables__Slot=1` thì màu mới chiếm slot **trong lúc màu cũ còn phục vụ** — lượt quét của nó huỷ-hoàn mọi ván
đang chơi của màu cũ (tiền về, câu "đã hoàn"), bàn của màu cũ dừng khi gặp rào hoặc khi nhận SIGTERM vài giây sau. Không
mất tiền, nhưng **mỗi lần đổi màu huỷ mọi ván đang dở** — "chơi hết trên bản cũ" (L3) là của nghỉ dần, P6.6.

**Công tắc "không chia ván mới"** — `game.game_switch`, theo `gid`: **MỘT cơ chế cho mọi game của nền tảng, dùng chung với
game #1** (migration V012 — `20261011000000_GameSwitch` — và lệnh `worker game-switch <game id> open|close --by <tên>
[--note …]`: **đã có trên `main`**; điều kiện "đang mở" bằng SQL ở một chỗ, `GameSwitchStore.IsOpen`; §5.5). Khung bàn bài không có bảng thứ hai và không có cờ nào trong tiến trình cho việc này; nó chỉ **đọc**. Nơi quyết định là
**lần giữ**: nó đọc dòng của game trong chính giao dịch của nó, và "game đang đóng" là một **kết cục** của lần giữ
(`HoldRefusal.GameClosed`, §5.6) — một ván đã giữ xong tiền thì không công tắc nào chạm tới nó nữa. Đóng ⇒ `313` / `308` trả
`mgs`; JoinRoom ghế mới bị từ chối (hai chỗ này đọc bản đệm của host — từ chối sớm, không phải cổng); chủ bàn bấm bắt đầu nhận
`cmd 1` rồi nhận lại các dấu sẵn sàng (§5.10 — nút BẮT ĐẦU hiện lại, mở lại là bấm được ngay); ván đang chơi chơi hết và quyết
toán; bàn đang chờ **không** bị đóng (mở lại là chơi tiếp). Game **không có dòng** được coi là **đóng**, và **dòng của một game
mới do migration của chính nó chèn ở trạng thái ĐÓNG** (V013 cho gid 1): lần triển khai production đầu tiên của TLMN đưa mã
lên mà chưa ai chia được ván nào, tới khi người vận hành chạy `game-switch 1 open`.
(Phép đối soát của nền tảng nhắc **mỗi lượt**, ở mức Warning, về một game bị công tắc đóng quá một giờ — `LedgerReconciler`,
phát hiện M4-3 của vòng soát P5 — **nhưng chỉ game đã từng có ván** (soát P5 vòng 5, quyết định của người dẫn): TLMN mới
triển khai, đóng từ migration và chưa chia ván nào, **không** bị nhắc, dù chờ bao nhiêu ngày. Đó là một lời nhắc, không
phải vi phạm. 🔴 **Việc của P6.2a (V013):** "đã từng có ván" hiện chỉ nhìn `game.round` (bảng ván của Tài Xỉu). Ván của
bàn bài nằm ở `game.card_round` — migration thêm bảng đó **phải** thêm nó vào điều kiện `EXISTS` của
`LedgerReconciler.ClosedSwitchSql`, nếu không một lần tạm dừng TLMN bị quên sẽ **không bao giờ** được nhắc. Phép thử
`RoundReconciliationTests.The_notice_of_a_closed_game_knows_every_table_that_holds_rounds` đỏ ngay khi bảng đó xuất hiện
mà câu lệnh chưa đổi.)

**Bản đọc công tắc của host: đọc lỗi quá 10 s thì ĐÓNG — PLAN chờ duyệt (2026-12-15, chưa có mã).** Việc chung, chạm GameHost
dùng chung với Sunwin: lead cổng chuyển lead gốc duyệt. Viết tắt trong mục này: `GH/` = `backend/src/Platform.GameHost/`,
`INF/` = `backend/src/Platform.Infrastructure/`, `T/` = `backend/tests/Platform.GameHost.Tests/`. Số dòng theo `main` 48d666fa.

*Lệch đang có.* `GameSwitchCache` đọc lỗi thì giữ câu trả lời cuối MÃI (`GH/Tables/GameSwitchCache.cs:60-63`, ghi ở `:12-13`).
Công tắc đang mở mà DB đọc lỗi lâu thì host vẫn coi là mở: lệch CLAUDE.md quy tắc 16 (phanh hỏng thì đóng). Lead cổng nhận tạm ở
L4b (`docs/NHAT-KY.md:3156-3157`). Khuôn đúng đã có ở `PlayerRestrictions` (`GH/Realtime/PlayerRestrictions.cs`):
- `:102`: `StaleAfter` = 10 s;
- `:128`: từ chối khi `_failing && now − ReadAt > StaleAfter`;
- `:250-251` / `:256`: đọc được thì bỏ cờ lỗi, đọc lỗi thì đặt cờ;
- `:86`: chỉ thời gian trôi thì không đóng gì.

*Không đổi.* Phanh tiền thật vẫn là điều kiện SQL `GameSwitchStore.IsOpen`, đọc trong chính giao dịch tiền:
- mở ván: `INF/Games/Keno/KenoRoundStore.cs:201` và mọi kho ván cùng hình;
- mở ván Live: `INF/Games/Live/Money/LiveBetStore.cs:146`;
- giữ ván bàn bài: `INF/Tables/CardTableStore.Money.cs:304`;
- Blackjack: `INF/Games/Blackjack/BlackjackRoundStore.Play.cs:52`.

Bản đọc của host chỉ là lần từ chối sớm. **Riêng Live đời B, nó là cửa DUY NHẤT của một lần cược** vào ván đã mở
(`GH/Games/Live/GenerationB/LiveGenerationBCommands.cs:255-258`).

*Thiết kế đề xuất* (một tệp lõi, cộng một dòng ở mỗi người kể):
- **Mỗi game một bản đọc, thay nguyên khối:** `Read(bool Open, DateTimeOffset At, bool Unconfirmed)` trong
  `ConcurrentDictionary<int, Read>` (thay `ConcurrentDictionary<int, bool>` ở `:21`).
  - Đầu mỗi lượt đọc, mọi game đã có bản đọc được đặt `Unconfirmed = true`.
  - Đọc được thì thay bằng bản mới: `At` = giờ đọc, `Unconfirmed = false`. Đọc lỗi thì giữ nguyên bản cũ, nên cờ vẫn bật.
  - Vì cờ đặt từ ĐẦU lượt, một lần đọc **treo** cũng tính như đọc lỗi. Game xếp sau một game treo trong cùng lượt cũng vậy.
    Câu lệnh có hạn 2 s (`INF/Games/GameSwitches.cs:126`, `:139`), nhưng lúc chờ kết nối của bể thì chỉ có hạn của Npgsql.
  - Lúc bình thường cờ chỉ bật trong vài mili giây của một lượt, khi `At` mới cách ≤ `Period` (2 s). Nó không bao giờ đủ 10 s để đóng gì.
- **`StaleAfter` = 10 s:** hằng riêng của `GameSwitchCache`. Một bài test ghim nó bằng `PlayerRestrictions.StaleAfter`: cùng giá
  trị, mà `Tables` không phải tham chiếu `Realtime`.
- **`IsOpen(g)` = `Open && !(Unconfirmed && now − At > StaleAfter)`.** Đây là CỬA: chưa đọc, đọc thấy đóng, hay **cũ** đều là đóng.
  Không I/O, không ghi gì, vì vòng của bàn gọi nó. Chỉ thời gian trôi thì không đóng gì, như `PlayerRestrictions`: đồng hồ nhảy
  giữa hai lượt đọc đều trả lời thì không phải sự cố.
- **`ReadClosed(g)` (mới, thay `Known`):** "lần đọc cuối nói ĐÓNG". Nó bằng đúng `Known(g) && !IsOpen(g)` của hôm nay trong MỌI
  tình huống, kể cả khi cũ. Chỉ dùng cho lời báo bảo trì, không bao giờ làm cửa.
  - **Bỏ `Known`:** nó chỉ có nghĩa khi đi cặp với `IsOpen` cũ. Để lại thì `Known && !IsOpen` âm thầm đổi nghĩa thành "cũ ⇒
    báo bảo trì". Bỏ đi thì trình biên dịch chỉ ra mọi chỗ còn dùng.
- **Không làm:** không thêm ngân sách cho lần đọc (cờ từ đầu lượt đã đủ cho phanh); không thêm cấu hình; không đổi điều kiện SQL;
  không có trạng thái thứ ba "chưa rõ" kèm câu "Hệ thống bận" như `PlayerRestrictions`.
  - Lý do bỏ trạng thái thứ ba: bản đọc trả `bool`, và mọi chỗ gọi đều phải đổi để nói câu khác. Nên khi cũ, người chơi đọc đúng
    câu của game đóng (bảng dưới). Muốn câu "bận" thì báo, em làm thành bước riêng.

**1. Ai đọc bản đọc, và mỗi chỗ đổi gì khi bản đọc cũ.** Grep `_gameIsOpen(`, `gameIsOpen(`, `_switch.`, `narrator.IsOpen`,
`_narrator.IsOpen` và `Open` của `LiveGenerationBNarrator` ra **24 chỗ đọc ra quyết định** (thêm 16 chỗ dựng và nối: 10 người kể,
mỗi người một `new GameSwitchCache`; `GH/Games/CardTableHosting.cs:150`, `:195`, `:208`, `:267`, `GH/Tables/TableHost.cs:54`, `:204`).
Hai chỗ trông giống nhưng **không** đọc bản đọc này:
- `LobbyTables.IsOpen` (`GH/Realtime/LobbyTables.cs:110-114`), gọi ở `GH/Realtime/TableTileCommand.cs:110` và `:273`. Nó đọc
  `TableServing` với `keepLastOnFailure: false` (`LobbyTables.cs:88`), nên đọc lỗi đã trả `Busy` sẵn: đã đóng khi hỏng, không đổi.
- `PlayerRestrictions`: có bản đọc riêng, đã đúng.

| Chỗ (tệp:dòng) | Đọc để | Khi bản đọc cũ (sau thay đổi) |
|---|---|---|
| `GH/Tables/TableActor.Countdown.cs:41` | bắt đầu đếm ngược | không đếm (như game đóng) |
| `GH/Tables/TableActor.Countdown.cs:77-80` | hết đếm ngược thì chia | không chia; ghế sẵn sàng nhận `TableWords.GameClosed`. Hôm nay: thử giữ ván, rồi hỏng hoặc bị từ chối trong giao dịch giữ |
| `GH/Tables/TableActor.cs:459` | nhả đồng hồ đang giữ cho người (phần E) | nhả, đồng hồ chạy như ván hỏi |
| `GH/Tables/TableActor.Policy.cs:131` | đếm chủ bàn ngồi không | đếm lại từ đầu, không đuổi chủ bàn |
| `GH/Tables/TableActor.Staging.cs:43` | cấp phép ván cho máy chơi riêng | không cấp |
| `GH/Tables/TableActor.Staging.cs:67` | máy xin giữ đồng hồ ván dàn | trả `false` |
| `GH/CardBots/CardBotDirector.cs:332` | xếp bot vào bàn có người | không xếp |
| `GH/CardBots/CardBotDirector.cs:379` | giữ các bể bàn của bot | không giữ bể nào của game đó trong lượt |
| `GH/Games/Blackjack/BlackjackGame.cs:104` | vào bàn | từ chối, `TableWords.GameClosed` |
| `GH/Games/Blackjack/BlackjackGame.cs:177` | cmd 100 đưa trang về bàn cũ | không đưa về |
| `GH/Games/Blackjack/BlackjackGame.cs:251` | danh sách bàn | danh sách rỗng |
| `GH/Games/Blackjack/BlackjackGame.cs:284` | lệnh sảnh (tạo bàn…) | `TableWords.GameClosed` |
| `GH/Games/Live/GenerationB/LiveGenerationBNarrator.cs:203` | khung icon sảnh | khung bảo trì |
| `GH/Games/Live/GenerationB/LiveGenerationBNarrator.cs:231` | ảnh chụp bàn cho một zone | ảnh chụp bảo trì (`errC` 10005) |
| `GH/Games/Live/GenerationB/LiveGenerationBNarrator.cs:385` | báo mọi zone khi công tắc đổi | báo "đóng" một lần; đọc lại được thì báo "mở" một lần |
| `GH/Games/Live/GenerationB/LiveGenerationBCommands.cs:255` | **cửa duy nhất của cược** | từ chối, `LiveGenerationBWire.Maintenance`, không ghi gì |
| 8 người kể ván, cột dưới | lời báo bảo trì / đóng phòng | **KHÔNG đổi** (dùng `ReadClosed`, xem dưới) |

Tám người kể ván cùng hình `!Known || IsOpen`:
- `GH/Games/Baccarat/BaccaratNarrator.cs:322`;
- `GH/Games/BauCua/Classic/BauCuaClassicNarrator.cs:430-431`;
- `GH/Games/Keno/KenoNarrator.cs:402`;
- `GH/Games/Roulette/RouletteNarrator.cs:344`;
- `GH/Games/Sicbo/SicboNarrator.cs:337`;
- `GH/Games/TaiXiu/TaiXiuNarrator.cs:841`;
- `GH/Games/Xeng/XengNarrator.cs:393`;
- `GH/Games/XocDia/Classic/XocDiaClassicNarrator.cs:658`.

Mỗi chỗ đổi thành `!ReadClosed(g)` (hoặc `ReadClosed(g)` ở Bầu Cua), sửa chú thích quanh nó, và giữ nguyên hành vi.

*Người kể: "cũ" khác "chưa biết", em chọn thế này.* Hôm nay ba trạng thái cho ra:
- chưa đọc lần nào: không báo bảo trì;
- đọc thấy đóng: báo;
- đọc lỗi sau khi đã thấy mở: không báo.

Sau thay đổi, **cửa** (`IsOpen`) coi CŨ như ĐÓNG. **Lời báo** (`ReadClosed`) coi CŨ như câu trả lời cuối, tức giữ đúng hôm nay. Lý do:
- (a) Lời báo không phải phanh. Phanh tiền của 8 game này là SQL lúc mở ván (trên), và DB đọc lỗi thì không ván nào mở được.
- (b) Lời báo ai cũng thấy, và nó dính lại. Keno gửi `0099` ServerMaintain và client rời phòng. Cờ `_closed` trả `0099` cho mọi
  lần vào tới khi có ván mới (`GH/Games/Keno/KenoNarrator.cs:248`, `:408`). Nếu tính cả cũ, một lần DB chập 10 s sẽ đẩy mọi người ra
  khỏi Tài Xỉu, Xóc Đĩa, Bầu Cua, Keno… của Sunwin với câu "bảo trì", mà thật ra không có bảo trì.
- (c) Sunwin không đổi gì ở 8 game này, kể cả khi có sự cố.

Phương án B (cũ cũng báo bảo trì) vì vậy KHÔNG đề xuất. Không đổi gì ở 8 người kể thì đó chính là B, vì `Known && !IsOpen` thành
đúng khi cũ. Nên 8 dòng này PHẢI đổi.

**Live đời B thì khác:** `Open` (`LiveGenerationBNarrator.cs:136`) là cửa của cược, nên cũ phải là đóng. Chưa đọc đã là đóng
(chú thích `:30-34`, bài `T/SocketGatewayTests.GenerationBTaiXiuLive.cs:178`). Đoạn chú thích "a known limit" ở `:32-33` được
viết lại. Lời báo bảo trì của Live đời B bám theo cửa (`:385`). Trang tự bật hay tắt bảo trì theo khung tổng `closed`, nên đọc lại
được là trang tự mở lại.

**2. Dấu vết.** Ghi từ vòng đọc, không bao giờ từ `IsOpen`:
- **Warning một lần** cho mỗi game, mỗi đợt sự cố: `TableLog.SwitchStale(game, seconds, failures)`, nội dung kiểu "chưa đọc được
  công tắc N s; nó đang mở, nay ĐÓNG trên host này tới khi đọc được lại".
  - Bắn ở lần đọc lỗi đầu tiên thấy bản đọc mở và cũ quá 10 s. Tập `_staleTold` là của riêng vòng đọc, như `_failures` ở `:24`.
  - Bản đọc đã nói đóng thì cũ không đổi gì, nên không có Warning.
- **Information một lần** khi đọc lại được: `TableLog.SwitchReadAgain(game, open)`.
- `TableLog.SwitchNotRead` theo lũy thừa của 2 (`:67-71`) giữ nguyên.
- Warning có thể đến muộn hơn lúc cửa đóng: tới một lượt (2 s), hoặc tới lúc lần đọc treo trả về. Cửa thì không chờ Warning.
- Mỗi người kể có bản đọc riêng (một game), bàn bài dùng chung một bản cho mọi game của host. Nên mỗi đợt sự cố có tối đa một
  Warning cho mỗi game trên mỗi host.

**3. Bài test.**
- **G1–G6, không cần PG**, `T/GameSwitchCacheTests.cs`, đồng hồ `FakeTimeProvider` (gói test đã dùng):
  - **G1** đọc thấy mở, sau đó đọc lỗi mỗi 2 s: tới 9 s `IsOpen` vẫn đúng; tới 11 s thì sai (không cần lần đọc nào nữa).
    `ReadClosed` sai suốt bài.
  - **G2** tiếp G1: đọc lại được thì `IsOpen` đúng ngay.
  - **G3** chỉ thời gian trôi: đọc mở, đồng hồ nhảy 60 s, không có lần đọc nào lỗi, thì vẫn mở.
  - **G4** đọc treo: lượt đọc chờ một `TaskCompletionSource` không bao giờ xong. Tới 9 s vẫn mở, tới 11 s thì đóng, cả game thứ hai
    xếp sau trong lượt. Thả lượt đọc ra thì mở lại.
  - **G5** đọc thấy đóng rồi lỗi 20 s: `IsOpen` sai, `ReadClosed` đúng.
  - **G6** dấu vết, logger thu dòng: 20 lần đọc lỗi trong 40 s cho đúng 1 Warning; đọc lại được cho 1 Information; đợt sự cố thứ
    hai cho thêm 1 Warning.
- **Ghim hằng:** `StaleAfter` = 10 s và bằng `PlayerRestrictions.StaleAfter`.
- **Sửa hai bài cũ:**
  - `:56` đổi tên thành "trong 10 s giữ câu trả lời cuối" (bài vẫn chạy bằng đồng hồ thật, một lần lỗi).
  - `:72` dùng `ReadClosed` thay `Known`.
- **N1, người kể ván, không cần PG**, trên `T/TaiXiuNarratorHarness.cs`. Kho giả cài thêm `IGameSwitches`, vì giàn đã nhận
  `store as IGameSwitches` ở `:43`. Có zone đang xem:
  - đọc mở rồi lỗi quá 11 s, ván kết thúc: KHÔNG có khung bảo trì;
  - đối chứng dương trong cùng bài: kho nói đóng thì có khung bảo trì. Đây là bằng chứng bài nhìn thấy được lời báo.
  - Nếu đồng hồ của giàn không lái được bản đọc, em báo trước khi đổi cách làm.
- **L1, Live đời B, cần PG, chạy riêng một bài**, trong `T/SocketGatewayTests.GenerationBTaiXiuLive.cs`. Một `IGameSwitches` bọc
  kho thật, gạt được sang "ném lỗi"; đồng hồ thật.
  - Công tắc mở, ván của ta đang mở. Gạt sang lỗi, chờ tới khi `narrator.Open` sai. Thời gian đo phải ≥ 10 s, chứng minh không
    đóng ngay.
  - Trang nhận khung tổng với `closed`; cược bị từ chối với `Maintenance`; `live_bet` đếm 0; số dư nguyên.
  - Gạt về đọc được: `Open` đúng lại, trang nhận khung tổng mở lại, cược được nhận. Ván mở 1 phút, đủ chỗ cho 12 s chờ.
  - Bài tốn khoảng 15 s thật.

**4. Đột biến.** Mỗi lần khôi phục ghi tệp mới. Lần chạy xanh sau đó chạy trên build `--no-incremental`.

| # | Đột biến | Bài phải đỏ |
|---|---|---|
| M1 | bỏ hạn cũ: `IsOpen` trả câu trả lời cuối | G1, G4, L1 |
| M2 | lỗi coi là mở: nhánh `catch` ghi bản đọc mới `Open = true`, `At` = bây giờ | G1, G5 |
| M3 | chỉ thời gian trôi cũng đóng: bỏ điều kiện `Unconfirmed` | G3 |
| M4 | chỉ đọc lỗi mới đặt cờ, không đặt từ đầu lượt | G4 |
| M5 | `ReadClosed` tính cả cũ (`!IsOpen` của game đã đọc) | G1 (khẳng định `ReadClosed`), N1 |
| M6 | Warning mỗi lần đọc lỗi (bỏ `_staleTold`) | G6 |

**5. Sunwin.**
- **Lúc bình thường** (mọi lượt đọc đều trả lời): `IsOpen` trả đúng lần đọc cuối như hôm nay, vì cờ chỉ bật vài mili giây khi `At`
  mới cách ≤ 2 s. `ReadClosed` bằng `Known && !IsOpen` cũ ở mọi tình huống. Nên không khung nào đổi, không byte nào đổi trên dây.
- **Khi DB đọc lỗi quá 10 s**, chỉ đổi những dòng bàn bài và Blackjack ở bảng trên. Hôm nay các lần đó vẫn đi tiếp rồi hỏng ở
  giao dịch giữ ván trong DB. Sau thay đổi, host từ chối sớm với câu của game đóng. 8 người kể ván của Sunwin không đổi, kể cả lúc
  sự cố. Live Dual (305, 306…) không đọc bản đọc này.
- **Hiện vật trong gói soát:**
  - `service_tags`: chỉ thẻ GameHost đổi, nên host của Sunwin và hai cổng đều được dựng lại.
  - Các bài cũ quanh công tắc chạy theo bộ lọc: `GameSwitchCacheTests`; bài công tắc của `TableHostTests`; `TaiXiuNarratorTests`;
    bốn bài `SocketGatewayTests.GenerationBTaiXiuLive`. Không chạy trọn SocketGateway.
  - Các bài chữ ký vàng của bàn Sunwin có trên `main` lúc làm.

*Các bước khi được duyệt* (một gói):
1. Viết lõi `GameSwitchCache` và hai dòng `TableLog`.
   → verify: G1–G6, ghim hằng, hai bài cũ đã sửa; đột biến M1–M4, M6 đỏ.
2. Đổi 8 người kể sang `ReadClosed` và sửa chú thích.
   → verify: build cả `Platform.slnx` 0/0; N1; đột biến M5 đỏ.
3. Live đời B: viết lại chú thích `LiveGenerationBNarrator.cs:30-34`.
   → verify: L1 chạy riêng; đột biến M1 đỏ ở L1.
4. Tài liệu:
   - sửa mục này thành "như đã cài";
   - `docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md:283-284` ("không giữ câu trả lời cũ như `GameSwitchCache` vẫn làm" hết đúng);
   - chú thích ở `GH/Realtime/PlayerRestrictions.cs:84`;
   - ghi `NHAT-KY` (đóng giới hạn L4b ở `:3156`).
   → verify: `python -B tools/doc_refs.py`, `git ls-files --eol`.

**Lệnh của người vận hành** (`Platform.Worker`, cùng kiểu với `reconcile` đã có). Lệnh nào cũng in điều nó thấy, điều nó đổi, và
**từ chối** khi điều kiện không đúng; chạy lại không hại. Trang VAN-HANH của P6 viết từ bảng này. Mở / đóng một game **không**
phải lệnh của khung: đó là `worker game-switch` dùng chung (trên); trước khi mở TLMN, người vận hành xem `tables-list` — phải có
một slot đang phục vụ và sẵn sàng (nếu chưa có thì `313` trả "hệ thống bận" cho mọi người, không sai tiền nhưng vô ích).

| Lệnh | Làm gì | Kiểm trước khi làm |
|---|---|---|
| `tables-list [--stuck]` | chỉ đọc: từng slot (trạng thái, epoch, tuổi nhịp tim, `ready_at`); số bàn mở, ván sống; với `--stuck`: ván sống quá 30 phút, ván cách ly, dòng ghế mở ở bàn đã đóng, ví bàn khác 0 không có ván sống, thông báo chưa đọc quá một ngày | — |
| `tables-switch --to <slot> [--limit <phút>]` | đổi slot phục vụ (bước 2 của triển khai); `--limit 0` = huỷ ngay mọi ván của slot cũ | slot đích sẵn sàng; không slot nào khác đang ở trạng thái 2 |
| `tables-drain --slot <n> [--limit <phút>]` | đưa một slot sang nghỉ dần mà **không** mở slot khác (bảo trì một màu) | in số ván đang chơi; đòi xác nhận khi không còn slot nào phục vụ |
| `tables-close --table <id>` | ghi `close_requested_at`; host của bàn thấy ở nhịp tim kế (≤ 2 s): ván đang chơi bị huỷ-hoàn (lý do 5), bàn đóng | bàn đang mở và host của nó còn sống — không thì bảo dùng lệnh dưới |
| `tables-void --round <id>` | chạy giao dịch huỷ-hoàn (đúng khoá `tx:card-void:<id>`), kết thúc ghế, đóng bàn | ván đang cách ly (4), **hoặc** đang `1` mà host của nó đã bị thay / không còn sống, **hoặc** đang `1` mà **dòng bàn của nó đã đóng** (ván "còn ngờ" — đúng điều kiện của bộ gỡ, không phải chờ khoảng chờ: người vận hành đã xem dòng Error và sổ cái). Ván của một bàn còn mở trên host đang sống thì từ chối: dùng `tables-close` |

### 5.17 Đối soát và số đo

**`LedgerReconciler` thêm** (cùng giao dịch REPEATABLE READ chỉ-đọc với các phép sẵn có; mỗi phép có đột biến ở V27):
- `TableStackMatchesLiveHold` — mọi ví bàn: số dư = tổng `hold` của người đó trong các ván `status IN (1, 4)`; không có ván như
  thế thì = 0. Kiểm cả hai chiều. Đây là phép bắt "tiền giữ bị chôn" — kiểu hỏng mà hệ cũ gọi là tệ nhất — và là nơi đòi **bằng
  đúng** (phanh trong giao dịch chỉ đòi "đủ", §5.6).
- `CardRoundHoldsEachSeat` — mỗi ván: giao dịch giữ ghi **đúng từng ghế** ví chính −`hold`, ví bàn +`hold`, và hai tài khoản đó
  **là của người ngồi ghế đó**. Ván đã huỷ: giao dịch huỷ trả đúng từng ghế như thế theo chiều ngược. (Thiếu phép này thì
  một lần giữ trừ ví của A hai lần và không trừ của B vẫn qua mọi phép khác.)
- `CardRoundPaysEachSeat` — mỗi ván đã quyết toán: **từng ghế** — bút toán ví chính trừ bút toán ví bàn của giao dịch quyết toán
  = `net` đã ghi; `Σ net + rake = 0`; `net ≥ −hold`; `balance_after` khớp vị trí sổ. So theo từng người, không chỉ tổng (bài học
  M-3 của P5). Và phanh của **gốc tính phế** trên chính các dòng đã ghi: `rake = Σ card_round_seat.rake`; `0 ≤ collected ≤
  (dealt − 1) × hold`; `0 ≤ rake ≤ ⌊collected × rake_bp / 10.000⌋`. ("`collected` là đúng gốc mà luật tính" thì chỉ
  `CardRoundRecordReplays` nói được: nó chơi lại ván và so cả `Collected`.)
- `CardRoundHasExactlyItsTransactions` — các giao dịch sổ cái tham chiếu `(3, ván)` là **đúng** một lần giữ, cộng đúng một quyết
  toán (ván `2`) hoặc đúng một huỷ (ván `3`), không gì khác (ván `1`, `4`: chỉ lần giữ).
- `CardRoundRakeIsBooked` — `Σ card_round.rake` = `Σ` bút toán phế tham chiếu `(3, ván)` = `Σ card_round_seat.rake`.
- `CardRoundRecordReplays` — `worker` **chơi lại biên bản** qua luật thuần (`Round.Start` → từng nước → `CardCountSettlement.Settle`) và
  so người thắng, **số ròng** từng ghế (gồm tiền chặt), **gốc tính phế** và phế với thứ đã ghi — **dưới đúng `rules_version` và `record_format` đã lưu với ván**. Phiên
  bản mà `worker` không biết ⇒ ván đó được đếm riêng và báo, không bị chấm là sai (trong một lần triển khai đổi luật, màu cũ còn
  quyết toán theo luật cũ khi `worker` đã là mã mới). Chạy tăng dần theo mốc mã ván, cộng một lượt đầy đủ theo chu kỳ (bài học
  C-14). Đây là phép duy nhất bắt được "actor trả sai mà vẫn cân".
- `NoCardRoundOutlivesItsHost` — không có ván `status = 1` thuộc epoch đã bị thay, hoặc già hơn 90 phút.
- `NoRoundLeftInDoubt` — không có ván `status = 1` mà dòng bàn của nó đã đóng lâu hơn **khoảng chờ của bộ gỡ + hai lượt của
  `TableReaper`**: có là bộ gỡ không chạy, hoặc một lần huỷ cứ bị từ chối mà không thành cách ly — **Error** tới khi hết.
- `SeatsBelongToOpenTables` — không có dòng ghế đang mở ở bàn đã đóng, hay ở bàn của epoch đã bị thay.
- `NoQuarantinedRound` — có ván `status = 4` là **Error** cho tới khi người vận hành xử.

Ván bị huỷ không có biên bản và không để lại dấu vết của bài đã chia (§5.4) — không phép nào chơi lại được nó; thứ được kiểm là
tiền của nó.

**Số đo** (meter `Platform.Tables`, vào dòng số đo của `gamehost`):
`tables.open{game, phase}` · `tables.seats{state: bound, absent, viewing}` · `tables.rounds{outcome: settled, voided <lý do>,
voided elsewhere, quarantined, **in doubt**}` (huỷ và cách ly khác 0 là thứ phải nhìn — §4.3; **`in doubt` khác 0 là CẢNH
BÁO**: mỗi lần đếm đi cùng đúng một dòng Error mang **mã bàn và mã ván** — "Table … round … is IN DOUBT" —, viết một lần,
lúc bàn đóng; người trực tìm mã ván đó trong sổ cái, và bộ gỡ của `TableReaper` dọn nó sau khoảng chờ) · `tables.round.duration` · `tables.hold.duration`,
`tables.settle.duration` (ms, gồm gửi lại) · `tables.hold.refused{reason}` · `tables.moves{outcome: taken, refused <lý do>,
timeout}` · `tables.machine.turns{seat_state: bound, absent}` · `tables.command.faults` · `tables.private.misdirected` (nằm trên meter của realtime, không phải `Platform.Tables`) ·
`tables.move.turnaround` (ms) · `tables.clock.lag` (ms, hạn tới → actor xử) · `tables.heartbeat.lag` · `tables.resumes{phase}` ·
`tables.seat.behind` · `tables.mailbox.depth{lane}` · `tables.registry.pending` (việc chờ `RegistryWriter`) ·
`tables.joins{outcome}` · `tables.actor.faults` · `tables.host{event: started, recovered, retiring, drained, fenced}` ·
`tables.money.resends{what}` (một lời gọi tiền được gửi lại; dòng Warning ở lần thứ 1, 2, 4, 8… nói **nguyên nhân** "không rõ"
của sổ cái) · `tables.doubt.swept{outcome}` (bộ gỡ, ở `worker`).

### 5.18 Tải và sức chứa

| Điều | Con số | Xử |
|---|---|---|
| Bàn | 10.000 người ⇒ 5.000 bàn 2 ghế (hoặc 2.500 bàn 4 ghế) | một actor mỗi bàn: vài KB; 5.000 vòng chờ không tốn luồng |
| Khung ra cho nước đi | 1.250 nước/s × 2 người nhận = **~2.500 khung/s**, rải đều theo nhịp riêng của từng bàn | so với V16: 10.000 khung trong **một cụm** mỗi giây. Ở đây không có cụm nào do thiết kế; phép đo phải chứng minh (`tables.clock.lag`, độ sâu thread pool) |
| Khung khác | chia + kết: 50 ván/s × 2 khung × 2 ghế = 200/s; pong ~2.000/s cho 10.000 socket bàn | — |
| Giao dịch sổ cái | 100/s (50 giữ + 50 quyết toán), ~850 bút toán/s; cộng ~50 lần đọc dòng ghế sau quyết toán | **phép đo M1**, không phải phép chia |
| Kết nối DB của `gamehost` | bể 40: 32 đã có chủ (§2.2) ⇒ **cửa DB riêng của bàn: 6 giấy phép** cho giữ / quyết toán / huỷ / đọc dòng ghế / `INSERT` ghế / `RegistryWriter` (sổ cái hôm nay không đi qua cửa nào); nhịp tim trên kết nối riêng ngoài bể | tổng vai trò runtime: `api` 40 + `worker` 40 + `gamehost` 42 = 122; hai màu cùng chạy: **164 / 180**. Số 6 chốt bằng M1; đỉnh thật đọc từ `pg_stat_activity` (M5) |
| Ngồi / rời | ~20 câu lệnh/s [ƯỚC: mỗi người đổi bàn ~8 phút một lần] | câu lệnh đơn, theo khoá |
| Nối lại | mỗi người đổi tab ~2 phút một lần [ƯỚC] ⇒ ~83 lần/s, mỗi lần **một** lượt cửa DB (số dư + ghế + thông báo chung một lượt, §5.8) | cửa DB 24 giấy phép (P4: 5.000 `LogIn` p99 184 ms). Sau khi host chết, cả đàn quay lại theo nhịp 10 s của client — đo ở M3 |
| Outbox → `player.balance` | ~100 bản tin/s, mỗi bản tới 4 người | `worker` gộp theo tải; đo độ trễ `COMMIT` → `310` (P6-R7) |
| Hai màu cùng chạy tới ~11 phút | RAM: 2 × trần 3 GB của `gamehost` (P4 đo 1,67 GiB ở 20.000 socket) | đã nằm trong ngân sách P4, nay kéo dài từ ~1,5 phút lên ~11 phút mỗi lần triển khai |
| Biên bản ván | ~200 B/ván ⇒ ~0,9 GB/ngày ở tải đầy; sổ cái: giữ + quyết toán ≈ 9 bút toán mỗi ván 2 ghế ⇒ ~39 triệu bút toán/ngày ở 50 ván/s | dọn / lưu trữ theo tuổi là việc của P7; ghi nhận ở đây vì lần giữ làm gấp đôi số bút toán |

**Năm phép đo đặt sớm trong lộ trình** (mỗi phép có ngưỡng viết trước — không ngưỡng thì phép đo nào cũng "đạt"):

| # | Đo gì | Ở bước | Ngưỡng và điều nó quyết |
|---|---|---|---|
| M1 | **Đúng hình dạng quyết toán của P6** (một câu lệnh ghi ván + ghế + biên bản, trong lúc giữ khoá `house_rake`) trên PostgreSQL thật, cấu hình production, ở 100 / 200 / 400 quyết toán/s; ghi phần thời gian chờ khoá. Lượt hai: cùng lúc một bộ ghi lô kiểu Tài Xỉu khoá ví chính của **chính những tài khoản đang ngồi bàn** | P6.2 | Ở 200/s (gấp đôi đỉnh dự tính): quyết toán p99 ≤ 100 ms **và** lô cược của người đang ngồi bàn không chậm quá 20% so với khi không có bàn. Trượt ⇒ thêm loại tài khoản "phế chờ gom" chia ngăn **trong cùng migration P6.2**; đạt ⇒ không thêm |
| M2 | Nhịp tim trên kết nối riêng, dưới một đàn 5.000 đăng nhập và một lượt khôi phục 5.000 ván | P6.2 (kho) + P6.6 | `tables.heartbeat.lag` p99 < 2 s, không lần nào > 15 s; 0 slot bị rào |
| M3 | `kill -9` dưới tải bài, **có thời gian**: từ lúc giết tới (a) mọi ván đã huỷ, (b) cửa bàn mở, (c) p95 người chơi về danh sách bàn, (d) ván mới đầu tiên được chia; thời gian chờ cửa DB của đường sảnh trong lúc đó; số thông báo **thấy thành khung** ở phía bộ sinh tải, không chỉ số dòng được đánh dấu | P6.8 (bản thu nhỏ ở lát mỏng P6.L) | (b) ≤ 15 s ở 5.000 ván; (c) ≤ 30 s; mọi người chơi có ván bị huỷ nhận đúng một khung thông báo |
| M4 | Tải hỗn hợp: **cùng tài khoản** vừa ngồi bàn vừa cược Tài Xỉu | P6.8 | xác nhận cược Tài Xỉu p99 không tệ hơn 20% so với lượt không có bàn |
| M5 | Đỉnh kết nối DB của một `gamehost` (`pg_stat_activity`) trong M3 và M4 | P6.8 | ≤ 40 + 2; cửa của bàn không bao giờ chờ quá 1 s ở tải đầy |

**Bộ sinh tải — chế độ bài** (`Platform.LoadGen`, thêm `TienLenLoad`; dùng chung `Platform.Protocol` và **`Games.TienLen`**):
- Người chơi giả đi đúng đường client: socket sảnh → `300` → `313` → đổi sang đường của slot → JoinRoom → `202` → `cmd 5`
  (người ngồi trước là chủ bàn, gửi bắt đầu) → chơi tới `252` → lặp lại. Khi socket rơi nó thử lại **theo đúng nhịp của client**
  (0,5–2,5 s rồi 10 s một lần, F36) — nếu không M3 đo một đàn không có thật.
- Mỗi người giả giữ **mô hình client**: tay bài từ `250`, bàn và bộ đếm bỏ lượt từ `251` (bản chép TLFS:1013-1038), lượt từ
  `tP`. Tới lượt, nó chọn một nước **hợp lệ theo luật thật** từ góc nhìn của chính nó (`Combination.Classify` + `Beats` trên các
  tập con nhỏ của tay bài; không có thì bỏ lượt), sau một quãng nghĩ ngẫu nhiên có cấu hình. Đây không phải bot P7: nó không cố
  thắng, nó cố **hợp lệ và đa dạng**.
- Tuỳ chọn: một tỉ lệ người chơi **đổi tab** (đóng socket, nối lại, so `202 re:1` với mô hình của chính nó); một tỉ lệ ngồi im
  cho hết giờ; một tỉ lệ gửi nước sai (đúng lớp X1 của client thật) và chờ `cmd 1`; một tỉ lệ **cược Tài Xỉu bằng chính tài khoản
  đang ngồi bàn** (M4).
- **Phán quyết đòi điều dương** (bài học C-1 của P5): số ván kết thúc ≥ mức mong đợi theo thời lượng; mọi mô hình client khớp tới
  `252`; 0 lời từ chối ngoài số đã tiêm; `Σ mX` của mỗi ván = −phế; bước cuối ở DB: mọi ván của lượt chạy `settled` (hoặc
  `voided` đúng số ván sự cố đã gây), `card_round` khớp số ván bộ sinh tải thấy, một lượt đối soát sạch; và **cuối lượt**: 0 bàn
  mở, 0 dòng ghế mở, mọi ví bàn = 0, hai làn thư và `RegistryWriter` rỗng.

**Mục tiêu** (V25, trên staging, cấu hình production): 5.000 bàn 2 ghế giữ 30 phút cùng Tài Xỉu đang chạy và 10.000 socket
minigame: nước đi → `251` tới bộ sinh tải p99 < 50 ms; giữ và quyết toán p99 < 100 ms; pong p99 < 50 ms; M4 đạt; 0 ván bị huỷ;
đối soát sạch; rồi tăng tới **điểm gãy** và ghi nút thắt. 10.000 socket bàn + 10.000 socket minigame = 20.000 — đúng mức D2 của
P4 (không vượt điểm gãy 28.231).

**Diễn tập sự cố dưới tải bài và phán quyết của từng cái** (mở rộng `load-verdict.py`; mỗi phán quyết có bước đọc DB cuối lượt):

| Diễn tập | Phán quyết đòi | Dòng kiểm |
|---|---|---|
| `kill -9` host giữ bàn giữa ván | mọi ván dở lúc giết: `voided` lý do 1, đúng một giao dịch huỷ mỗi ván; ví bàn mọi người = 0; mọi người chơi giả về được danh sách bàn và **nhận thông báo thành khung**; các mốc thời gian của M3; không ván nào `settled` sau thời điểm giết mà thuộc epoch cũ; đối soát sạch | V22 |
| Đổi màu giữa ván | số ván `voided` = 0; ván mở sau lệnh đổi slot đều ở slot mới; màu cũ thoát sau khi ván cuối của nó `settled`; thời gian từ lệnh đổi tới lúc màu cũ thoát ≤ trần + 75 s | V21 |
| Kịch bản triển khai bị giết giữa lúc chờ rồi chạy lại; lần triển khai thứ hai trong lúc nghỉ dần; đổi ngược lại; đổi sang slot chưa sẵn sàng; đổi Caddyfile | 0 ván bị huỷ trong trần; màu đang nghỉ dần không bao giờ bị dựng lại; lệnh đổi sang slot chưa sẵn sàng bị từ chối; sau đổi Caddyfile mọi ghế tự vào lại, 0 ván bị huỷ | V37 |
| DB khởi động lại giữa ván | số nước đi trong lúc DB sập > 0; số ván `voided` = 0; mọi ván kết thúc trong lúc sập đều `settled` sau khi DB về; `epoch` của slot không đổi; mọi dòng ghế của người rời trong lúc sập được kết thúc trong 10 s sau khi DB về | V23, V35 |
| Dừng hẳn khi còn ván | không còn ván `status = 1` lúc tiến trình thoát; mọi ván dở `voided` lý do 4 | V24 |
| Mất bus | 0 socket rơi; `252` vẫn mang số dư đúng; số dư ở sảnh đúng sau lần hỏi `310` kế | V25 (kèm) |

---

## 6. Vá client trong P6

Bản này thiết kế cho client đúng như nó đang có: **không vá nào là bắt buộc để tiền đúng**. Một vá đã được giao cho P6 từ trước
(6.0); một vá do phép thử S1 tìm ra và đi cùng bản client phát hành TLMN (6.4); bốn vá là đề xuất làm riêng **sau** khi bản
nguyên xi đã chạy (CLAUDE.md §7):

| # | Vá | Loại | Vì sao |
|---|---|---|---|
| 6.0 | `BaseFullScreenGameView.onLoggedOut` về sảnh như `TableViewController` (hôm nay là hàm rỗng) | kỹ thuật — **đã giao cho P6** trong `docs/VA-CLIENT.md:125-133` [KIỂM v2] | Đăng nhập lại bị từ chối (`[1,false]`) hay bị đăng xuất khi đang ở màn bàn ⇒ trang đã đăng xuất, socket đã đóng, mà bàn vẫn đứng nguyên trên màn hình (BFS:189-191). Ở P4 không tới được có ý nghĩa; có bàn chơi được thì tới được. Làm cùng bước e2e "trong bàn, phiên kết thúc nơi khác ⇒ về sảnh"; coi chừng về sảnh hai lần với cú đá lý do 1/2/4 (ghi chú trong VA-CLIENT) |
| 6.1 | TVC xếp hàng thêm `250` / `251` / `252` / `102` trong lúc đổi cảnh (hôm nay chỉ xếp `202` / `200` / `5` / `203`) | kỹ thuật, người chơi không thấy khác | F21. Có nó thì bỏ được quãng im lặng sau ảnh chụp của §5.11 |
| 6.2 | Câu xác nhận "Báo quây" do client tự dựng hứa "tặng tối thiểu 1×b … 10×b" | người chơi thấy — câu 7 của chủ dự án (đề xuất: vá câu chữ) | server chỉ ghi nhận; một lời hứa tiền không bao giờ được trả đang nằm trên màn hình |
| 6.3 | Ảnh luật ghi "30s" (thanh đồng hồ là 20 s) và phần định nghĩa ghi cóng "2 lần tiền cược" (bảng tiền: 26 lá); 5 trong 8 kiểu ăn trắng của bảng luật không có băng-rôn | người chơi thấy — câu 10 | ảnh và mã của chính client đã lệch nhau từ gốc |
| 6.4 | Nhánh `203` và nhánh `202` của màn bàn **xét lại nút BẮT ĐẦU**: gọi `checkBeginButtonState()` (TLFS:1460-1462) — hôm nay `setHostPlayer` chỉ gọi nó khi chủ bàn mới là mình (TLFS:622), và nhánh `202` không gọi | người chơi thấy — **đi cùng bản client phát hành TLMN** (lead chốt 2026-10-10) | S1-f: `203` gọi tên người khác và `202` không bao giờ tắt nút BẮT ĐẦU ⇒ chủ bàn cũ còn ngồi (bị chuyển quyền vì ngồi im) thấy BẮT ĐẦU đè lên SẴN SÀNG; và sau khi ghế sẵn sàng cuối cùng rớt mạng, nút của chủ bàn còn hiện (§5.10). Server **không gửi gì thêm** cho hai ca này. Tới khi vá ra, nút thừa **vô hại**: bấm thì ra hộp hỏi hoặc nhận câu g; với server, `cmd 5` của một ghế thường chỉ là "sẵn sàng" |
| 6.5 | Danh sách bàn **nhớ chế độ** người chơi vừa rời ("Bàn Solo" / "Bàn 4/4") thay vì luôn quay về "Bàn Solo" | người chơi thấy — **không bắt buộc cho bản đầu** (lead chốt 2026-10-10) | cuối `onLoad`, TLV gán `tog_solo_mode.isChecked` trước `tog_4_mode` (TLV:231-232); nhóm toggle bật lại toggle duy nhất đang bật và handler của nó ghi `IsTableSoloMode = true` (TLV:183-189) ⇒ mỗi lần rời một bàn 4 ghế, hay bị gỡ ghế khỏi nó, người chơi phải chạm lại tab "Bàn 4/4" (thấy ở S1, S3, S10; cơ chế đọc từ mã, chưa có ca chạy riêng) |

**Cú BẮT ĐẦU bị từ chối không thêm việc gì cho vá 6.4** (S11): client thật đưa nút BẮT ĐẦU trở lại khi chủ bàn nhận lại dấu sẵn
sàng của ghế khác, nên luật phát lại của server (§5.10) đủ — không cần vá client cho ca đó.

Lỗi sẵn của client, ghi lại, không sửa: nút ĐÁNH BÀI không so hạng lá đơn (server từ chối bằng `cmd 1`); client không gửi được
đôi thông bằng hạng thắng nhờ lá cao nhất, và khi đó là nước duy nhất thì ẩn nút ĐÁNH (người chơi chỉ còn bỏ lượt); client giữ
nút ĐÁNH vì "tứ đôi thông" Q-Q-K-K-A-A-2-2 mà chính nó không gửi được (lớp X1–X3 của máy đối chiếu P6.1).

---

## 7. Khi có sự cố

| Sự cố | Hệ thống làm gì | Người chơi thấy |
|---|---|---|
| `kill -9` / OOM `gamehost` giữ bàn | Docker khởi động lại (~2 s). Khôi phục (§5.16): rào epoch cũ, đóng bàn cũ, huỷ-hoàn mọi ván dở của slot, kết thúc ghế, ghi thông báo, **rồi** mở cửa bàn. Trong lúc đó socket tới đường của slot được nhận và `LogIn` của nó bị **giữ chờ** (tối đa 20 s, rồi mới đóng 1012 — §5.9) | **trong lúc chờ, bàn trông như còn sống**: đồng hồ lượt chạy, nút bấm được, cú bấm bị client bỏ im lặng, không màn che, không câu chữ. Khôi phục xong: **bàn trắng 1,2–2,4 s**, rồi danh sách bàn, rồi toast "ván đã bị huỷ… tiền đã hoàn" (đọc được 2,07–2,15 s) ở lần đăng nhập sảnh kế; số dư đủ như trước ván. S7, khôi phục 8 s: danh sách bàn hiện sau **9,4–10,4 s** (nếu phải đóng 1012: 12,5–13,3 s). Trang trợ giúp nói điều này (câu 10) |
| Màu giữ bàn chết hẳn, không ai khởi động lại | `TableReaper` rào slot sau hai lượt nhìn (~75–90 s) rồi làm đúng trình tự khôi phục. Tới lúc đó màu kia đóng 1012 mọi socket tới đường của slot đã chết | chờ tới ~100 s ⇒ như trên. `313` trong lúc đó: người có ghế ở slot chết nhận "hệ thống bận", không bao giờ bị dẫn tới bàn chết |
| Triển khai (đổi màu) | Nghỉ dần (§4.4): 0 ván bị huỷ trong trần; kịch bản chết giữa chừng thì chạy lại là đi tiếp | ván dở chơi hết; rồi về danh sách bàn kèm câu "máy chủ vừa được nâng cấp" |
| Dừng hẳn (`docker compose stop`) khi còn ván | Xả: huỷ-hoàn mọi ván dở rồi mới thoát | khung rời bàn + câu chữ huỷ ván |
| DB chậm hoặc sập | Ván đang chơi **vẫn chơi**. Chia ván mới: chủ bàn nhận "hệ thống bận" rồi nhận lại các dấu sẵn sàng — nút BẮT ĐẦU hiện lại (và không bị mất quyền chủ bàn vì ngồi im). Ván kết thúc: bàn đứng ở `Settling`, gửi lại cùng khoá tới khi DB về. Ngồi: bị từ chối. Rời: người chơi rời ngay, dòng ghế được ghi khi DB về. Nhịp tim (kết nối riêng) thử tiếp; không ai bị rào vì DB sập | bàn vừa hết ván đứng hình ở nước cuối tới khi DB về, rồi kết quả hiện bình thường |
| Mất bus | Số dư ở sảnh tab khác chậm tới lần hỏi `310` kế; ván không đi qua bus | không đáng kể |
| Hai tiến trình cùng tưởng mình giữ một slot | Rào: tiến trình cũ nhận 0 dòng ở quyết toán / ngồi, lần giữ của nó gặp bàn đã đóng; nhịp tim của nó trả 0 dòng ⇒ nó dừng | bàn của tiến trình cũ đóng; ván của nó đã được huỷ-hoàn bởi bên rào |
| `COMMIT` không rõ kết quả (`Unknown` / `Unavailable`) | Giữ, quyết toán, huỷ: gửi lại **cùng khoá** (quy tắc 10); Warning ở lần 1, 2, 4, 8… nêu nguyên nhân | chờ |
| Một lời gọi tiền của ván **ném sau khi đã gửi**, hoặc trả `Conflict` | Ván **"còn ngờ"** (§5.2): bàn đóng, **không huỷ gì**; một dòng Error mang mã bàn và mã ván + `tables.rounds{in doubt}` (cảnh báo); bộ gỡ của `TableReaper` huỷ-hoàn nó sau khoảng chờ — hoặc thấy nó đã quyết toán và để yên | "Ván vừa rồi đang được kiểm tra…" ở danh sách bàn; nếu rồi được huỷ-hoàn: thông báo "đã hoàn" ở lần đăng nhập sảnh kế. Không ai đọc "đã hoàn" cho một ván có thể đã được trả |
| Một ghế mất kết nối (hoặc im) **trong lúc lần giữ đang chờ DB** | Lần giữ áp xong thì ván bị **huỷ trước khi chia** (lý do 6), bàn chờ tiếp | chủ bàn: "hệ thống đang bận" và nút BẮT ĐẦU hiện lại; ghế vừa mất kết nối: thông báo câu z ở lần vào sảnh kế; không ai thấy lá bài nào, không ai mất đồng nào |
| Một ghế có ví bàn khác 0 lúc chia | Ghế đó bị từ chối như ghế thiếu tiền; Error + cảnh báo; ván chia cho các ghế còn lại | người đó rời bàn kèm câu chữ; những người khác chơi bình thường |
| Quyết toán bị phanh từ chối | Actor huỷ-hoàn ván (lý do 3) và đóng bàn; huỷ cũng bị từ chối ⇒ **cách ly**: ghế được nhả, bàn đóng, đối soát báo Error tới khi người vận hành chạy `tables-void` | "ván bị huỷ, đã hoàn" — hoặc, khi cách ly, "ván đang được kiểm tra". Không ghế nào bị giữ lại bàn; các bàn khác và cửa của host không sao |
| Lệnh của một người chơi làm mã ném lỗi | Thất bại của lệnh đó: trạng thái ván không đổi, người gửi nhận `cmd 1`, đếm + Error + cảnh báo | người gửi thấy "hệ thống đang bận"; ván chơi tiếp |
| Lỗi bàn (ngoại lệ không do đầu vào người chơi) | Bàn đó đóng: ván dở huỷ-hoàn (trừ ván "còn ngờ"), mọi ghế nhận khung rời bàn; Error + `tables.actor.faults`. Lỗi rơi **sau** `COMMIT` quyết toán: bàn đóng, câu chữ không nói "đã hoàn" | về danh sách bàn + câu chữ đúng với điều đã xảy ra **cho ghế đó**: ghế của ván đọc câu của ván, ghế ngồi xem đọc câu của bàn (§5.2) |
| Vòng `TableClock` / nhịp tim / bộ ghi sổ ghế chết | Dịch vụ lỗi ⇒ host dừng (xả) ⇒ Docker khởi động lại ⇒ khôi phục. Một bàn có hạn hỏng **không** làm chết vòng `TableClock` | như dừng hẳn |
| Client đọc chậm / ghế tụt lại / vào lại không được phục vụ trong 5 s | Đóng socket của ghế đó (1012); ghế giữ | client tự nối lại và nhận ảnh chụp |
| Socket của slot đi lạc sang màu khác | Đóng socket; không bao giờ `[3,true]` | nối lại sau 0,5–2,5 s (rồi 10 s một lần) |
| Người chơi mở tab thứ hai khi đang ngồi | Tab mới giành ghế; tab cũ thôi nhận khung; bấm gì ở tab cũ thì socket của nó bị đóng (1012) và nó giành lại ghế — cú bấm đó mất (S10) | tab đang được dùng luôn là tab điều khiển ghế; người chơi bấm lại một lần |
| Người chơi đổi tab rồi quay lại (một cửa sổ) | Tab được quay lại tự hành động trước mọi cú bấm (S10): thấy bàn đang chờ ⇒ tự gửi LeaveRoom; thấy đang chơi ⇒ tự đóng socket và nối lại. Tab ẩn không ping ⇒ không được chia ván mới (§5.10) | quay lại một bàn đang chờ là rời bàn (hành vi gốc của client); quay lại giữa ván là vào lại ván |
| Client làm ngập lệnh | Ngân sách theo người; làn người chơi có trần; bỏ và đếm — đồng hồ, mất socket, nghỉ dần đi làn riêng nên không bị ảnh hưởng | người đó không được gì; bàn không bị chậm |

---

## 8. Kiểm chứng và đột biến

Mọi bài chạy ở CI (PostgreSQL thật) hoặc **staging trước**; phần e2e chạy lại trên production sau triển khai. Mỗi đột biến chạy
một lần, ĐỎ, được ghi trong NHAT-KY rồi khôi phục. Cột "Từ" = sự thật client (F), bài học hệ cũ (§3), phát hiện vòng soát P5, hay phát hiện của bản phản biện (P6-n).

| # | Kiểm bằng hiện vật | Đột biến (phải ĐỎ) | Từ |
|---|---|---|---|
| V1 | **Không khung nào chở lá úp tới ghế không được xem — hai bộ soi.** ≥ 200.000 ván ngẫu nhiên (2 / 3 / 4 ghế, có hết giờ, có ăn trắng) chạy qua `TableActor` thật và **vòng VIỆC thật của socket** (socket giả ghi lại mọi byte theo từng socket), ở cả hai bộ mã; chen ngẫu nhiên: nối lại ở mọi pha, người ngồi xem, người vào giữa ván, **đăng xuất rồi đăng nhập tài khoản khác trên cùng socket giữa ván**, bị đá, gắn sang socket mới khi còn khung đang chờ. *(a) Soi hình dạng:* với mỗi khung tới socket của X trước `252`, mọi số nguyên 0…51 nằm trong bất kỳ mảng nào phải thuộc tay bài lúc đó của X hoặc đã được đánh ra công khai (`uid` trong test ≥ 1.000 để không lẫn với mã lá). *(b) Bất-can-thiệp:* chơi lại đúng ván đó với những lá X **không bao giờ được thấy** (lá không được đánh ra của các tay khác và của phần bài không chia) bị hoán vị ngẫu nhiên, mọi nước đi giữ nguyên ⇒ dãy byte tới X trước `252` phải **giống từng byte**. Cả hai bộ đếm khung đã soi và đòi có mặt đủ `250`, `202 re:1`, `202` ngồi xem, `251` | `250` dựng từ góc nhìn của ghế kế; thêm `cs` vào dòng ghế khác trong `202`; phát một `Private` cho cả bàn; ảnh chụp ngồi xem mang `cs`; cho người mới vào ngồi ghế đang trong ván; **bỏ phép so người nhận ở vòng VIỆC**; **watch theo ghế thay vì theo lần gắn**; nhét một mặt nạ `CardSet` (một con số) vào khung công khai — chỉ bộ (b) được phép bắt cái cuối | F6; §3 (ghế bị lấp giữa ván); phản biện P6-5 |
| V2 | **Kiểu dữ liệu và log:** test kiến trúc — không trường, thuộc tính, tham số nào ngoài `Games.TienLen` và lớp vòng chơi TLMN mang kiểu `RoundState`; mọi `SeatFrame` chỉ có constructor nhận `RoundView`; `TableFrame` không chứa `RoundView`; `TableActor` không lộ tay bài; **không lời gọi log nào trong khung và lớp TLMN nhận đối số kiểu `Card` / `CardSet` / `RoundView` / `JsonObject`, hay `Exception.Message` của một lỗi trong lượt xử lệnh**; ba interface của §5.1 khớp bản đã đóng băng ở P6.0 | thêm thuộc tính `Hands` vào DTO của `251`; thêm getter trả tay bài ở actor; ghi `ex.Message` của `CardSet.Of` vào log; đổi một chữ ký của `ITableRound` | quy tắc 17; phản biện P6-5 |
| V3 | **Khung vàng** ở cả hai bộ mã cho mọi khung §5.14: `202` (chờ / nối lại / ngồi xem), `200` (hai dạng), `203`, `5`, `250`, `251` (đánh / bỏ lượt), `252` (thường / ăn trắng), `102`, `106`, `1`, `[3]` (nhận / từ chối), `[4]` (nhận / từ chối / server gỡ ghế), `300` có dòng, `313` / `308` (`ri` / `mgs`), `303`, `100` có `lr` | `tfeg` → `tfEg`; bỏ `ldc` khỏi ảnh chụp nối lại; `dCs` trong khung bỏ lượt; `252` thường thiếu `fP`; thêm `fP.rfu`; `lr` thiếu `sid`; `[4]` còn 5 phần tử; `[3,true]` với chỉ số 3 = −1; chính sách đặt tên camelCase | F12, F16, F19, F25; §3.2 |
| V4 | **Sự kiện luật ↔ khung, 1:1.** Trên cùng lô ván của V1: mỗi `RoundEvent` sinh đúng các khung của bảng §5.10 và không gì khác; `TrickReset` không sinh khung. Thêm **mô hình client**: bản chép bộ đếm bỏ lượt (TLFS:1013-1038) ăn các `251` — "client xoá bàn" ⇔ server phát `TrickReset`, ở mọi ghế, kể cả ghế vừa nối lại (ăn `202 re:1` rồi ăn tiếp). Và ba bất biến của khung: `tP.uid` luôn là một ghế đang trong ván; `dCs` là bộ **luật đã nhận**, xếp theo độ mạnh, không phải mảng thô client gửi; mọi `uid` trong `lpi` và trong `252` đã được báo cho từng người nhận bằng `202.ps` hoặc `200 t=1` trước đó | bỏ lượt hết giờ kể thành `pS:1, dCs:[]` (đúng lỗi hệ cũ); nuốt khung của một lần bỏ lượt do máy đánh; gửi thêm `251` cho nước kết ván; `rmC` lệch 1 trong ảnh chụp | F7; §3 (TL:426-434) |
| V5 | **Luật của chính client đồng ý:** máy đối chiếu `tools/tlmn-diff` (đã có, P6.1) — 0 khác biệt ngoài lớp X1–X3; corpus đông lạnh chạy ở CI, ghim `sha256` hai module luật của client | (đã chạy ở P6.1) cho heo đứng cuối sảnh; cho ba đôi thông chặt đôi heo | F18 |
| V6 | **Giữ và quyết toán đúng một lần ở mọi điểm chết.** PostgreSQL thật; tiêm lỗi ở từng `LedgerFaultPoint` của giao dịch giữ, quyết toán, huỷ; giết tiến trình giữa "giữ đã `COMMIT`" và `250`, giữa "quyết toán đã `COMMIT`" và `252`; khởi động lại. Mỗi ván kết thúc đúng một trong hai (`settled` hoặc `voided`); mọi ví bàn về 0; tổng tiền bảo toàn; đối soát sạch. Và: hai lần khởi động liên tiếp **không bao giờ** sinh lại một khoá chống trùng đã dùng | khôi phục bỏ bước huỷ-hoàn; tách quyết toán thành hai giao dịch (đổi trạng thái riêng, chuyển tiền riêng) rồi giết ở giữa; kết quả "không rõ" gửi lại bằng khoá mới; mã ván lấy từ bộ đếm của tiến trình (khởi động lại ⇒ trùng khoá) | quy tắc 4, 10, 18; §3 (bộ đếm ván trong RAM) |
| V7 | **Quyết toán đua huỷ-hoàn**, 1.000 ván bắn song song: mỗi ván đúng một đường; không ai vừa được trả vừa được hoàn | bỏ `AND status = 1` ở một trong hai | quy tắc 18 |
| V8 | **Rào và chốt cấu trúc của lần giữ:** tiến trình bị treo qua một lần khởi động lại của slot (hoặc qua `TableReaper`) rồi tỉnh dậy: không giữ được, không quyết toán được, không cấp ghế được; nhịp tim trả 0 dòng và nó dừng. **Xen kẽ có điều khiển:** bên rào `COMMIT` đúng giữa lúc lần giữ đã đọc xong và lúc nó `COMMIT` ⇒ hoặc lần giữ thất bại (bàn đã đóng), hoặc ván của nó bị huỷ trong chính lượt quét đó — không bao giờ còn một ván sống của epoch cũ sau lượt quét. Sau DB sập 3 phút với host còn sống: **0 ván bị huỷ** | bỏ `FOR SHARE` trên dòng bàn ở lần giữ; cho bên rào quét ván **trước** khi đóng bàn; bỏ vị từ rào khỏi quyết toán; `TableReaper` rào ngay lần nhìn đầu | P5 D-2, D-3; phản biện P6-15 |
| V9 | **Xét giữ:** một ghế thiếu tiền (đã thua ở nơi khác sau khi ngồi) ⇒ không ai bị trừ, ghế đó bị gỡ, ván chia lại cho người còn lại; ghế có phiên đã hết / tài khoản bị khoá / `login_id` của người khác ⇒ bị từ chối; bản sao số dư trong actor cố tình để cũ vẫn không qua được | quyết định đủ tiền từ bản sao trong RAM; bỏ kiểm "phiên là của chính người đó"; không đọc lại sổ ở đường lỗi (ghế giữ số cũ, lần sau lại vào cổng) | quy tắc 11, 12; §3 (máy in tiền); P5 M-9 |
| V10 | **Tiền giữ che mọi hoá đơn:** trên lô ván của V1, `net ≥ −hold` ở mọi ghế; phanh quyết toán từ chối khi ví bàn **nhỏ hơn** tiền giữ, và **không** từ chối khi ví bàn lớn hơn (đó là việc của đối soát — V27 phải kêu). Một ván (CI, kho thật, nguồn xáo tiêm vào trong test) mà một ghế mất **đúng bằng** tiền giữ: `252.m` của ghế đó vẫn đúng, cả khi lần quyết toán được gửi lại và nhận `AlreadyApplied` | `hold` = 50 × mức cược ⇒ có ván hoá đơn vượt ⇒ phanh đóng; bỏ phanh; đổi phanh thành "bằng đúng" (một khoản thừa của ghế A làm kẹt tiền của ghế C) | quyết định 2026-10-09; phản biện P6-4 |
| V11 | **Tiền tới từng đồng, client thật:** trên các ván của V12, bộ kiểm **tự tính** số ròng của từng ghế bằng một bản luật tiền độc lập (module riêng của e2e, có test riêng) — **lá còn lại trong `252` không còn đủ**: nó cần cả các khoản chặt, lấy từ `fP.mX` của từng `251` là cú chặt, và **tự suy** cú chặt KẾT VÁN (nước đó không có `251`: so nước cuối trong `252.fP.dCs` với bộ đang nằm trên bàn) — rồi so với `mX` của `252`, với `card_round_seat`, với `card_round.collected` (gốc tính phế = tổng hoá đơn cuối ván, không gồm tiền chặt), với sổ; phải có ít nhất một ván mà **ghế về nhất âm**; `252.m` = `balance_after` = số dư ví chính trong sổ; `Σ` biến động người chơi = −phế = −biến động `house_rake`; ví bàn = `hold` lúc ván chạy (đọc một lần giữa ván), = 0 sau ván; nhãn tiền ở ghế đúng theo §5.7; `GameConfigManager.gold` của **chính trang đang ở bàn** giảm 100 × mức cược sau khi chia (`310` đẩy tới socket bàn) và đúng lại sau ván. | trả cho ghế khác (đổi người thắng); phế 0%; quyết toán bỏ một người thua; lấy `252.m` từ `BalanceAfter` của bút toán (ghế mất đúng tiền giữ không có bút toán ⇒ số sai); ô tài khoản của hook đổi loại | P5 C-3; phản biện P6-12, P6-13 |
| V12 | **e2e client thật, hai trình duyệt, cả hai bộ mã — đi đúng đường người chơi đi:** URL công khai của stack, bấm biểu tượng game ở sảnh → ô mức cược → (`313`) → vào bàn → một bên SẴN SÀNG, chủ bàn BẮT ĐẦU → chơi **trọn ván** bằng nút thật (người dẫn đánh lá nhỏ nhất, bên kia BỎ LƯỢT; một lượt để hết giờ cho máy đánh hộ; một khung `253` sai luật được bơm qua chính socket của trang — client thật không tự gửi được nước sai một cách ổn định — và toast `cmd 1` phải hiện) → màn kết quả → ván thứ hai → rời bàn. Kịch bản hai: đổi tab giữa ván (nối lại tại chỗ), tải lại trang giữa ván, rời khi đang chờ, bấm rời giữa ván. Mỗi lượt chạy rời bàn tử tế và dùng tài khoản mới (bàn giữ trạng thái giữa các lượt — bẫy của hệ cũ) | tự kiểm của harness, đột biến **server** trên staging: không dội `cmd 5` cho người gửi; `250` có 12 lá; bỏ lượt gửi `pS:1, dCs:[]`; `252` thường thiếu `fP`; `cmd 100` thiếu `lr`; chia ván kế trước `tfeg`; trả sai người; quãng im lặng sau ảnh chụp = 0 (đường tải lại trang) | F8, F11–F16, F21; §3 ("kiểm ở đường tắt") |
| V13 | **Ma trận nối lại** (test socket ở CI + V12): nối lại khi đang chờ; trong lúc chia; tới lượt mình; lượt người khác; sau khi mình đã bỏ lượt; ngay sau khi vòng đặt lại (mình dẫn); trong pha kết quả; khi đang ngồi xem; sau khi host khởi động lại. Kiểm: `lr` có mặt sau **mỗi** `[1,true]` khi còn ghế; đúng dạng `202`; `rmT ≤ 20000`; `pS` / `rmC` / `ldc` / `cs` khớp trạng thái thật; không `re:1` trong pha kết quả | bỏ `lr`; `pS` của ghế đã bỏ lượt không gửi; `re:1` trong pha kết quả; `rmT` tính từ lúc nối lại thay vì từ hạn thật | F8, F9; §3 (`lr` là mã chết) |
| V14 | **Không thế khoá chết nào ở sẵn sàng / bắt đầu:** duyệt mọi thứ tự của (vào bàn, sẵn sàng, rời, đổi chủ bàn, nối lại) cho 2–4 ghế với **mô hình client** của các nút (TLFS:614-633, 1460-1477): ở mọi trạng thái chờ tới được có ≥ 2 người có mặt, trong hạn của chính sách, hoặc nút BẮT ĐẦU của chủ bàn đang hiện (theo mô hình), hoặc quyền chủ bàn được chuyển. **Một cú bắt đầu bị từ chối là một hành động của phép duyệt** (công tắc game đóng rồi mở lại; kho mã ván rỗng rồi đầy): mô hình ẩn nút ngay ở cú chạm như client thật, và từ **mọi** trạng thái tới được — kể cả sau một ván đã chia (phép kiểm chỉ tính ván chia **từ trạng thái đó**) — người chơi bấm cái màn hình cho thấy thì phải có ván. **Phép duyệt thứ hai, với trang IM** (FC2-2; §5.10): "ẩn tab" là một hành động; từ mọi trạng thái có ≥ 2 trang còn người đứng sau, các trang đó bấm cái mình thấy thì có ván — trừ đúng một trạng thái được ghim (chủ bàn im, không trang có mặt nào còn nút), nơi một lượt bất kỳ của bàn là đủ; và từ mọi trạng thái mà chủ bàn có mặt thấy BẮT ĐẦU trên dấu của một ghế im: bấm thì hoặc có ván, hoặc trang không còn hiện dấu đó; không trang im nào được chia | bỏ phát lại `cmd 5` sau `202`; gửi `203` mà không kèm `202`; không dội `cmd 5` cho người gửi; **không phát lại dấu sẵn sàng cho chủ bàn sau một lần bắt đầu bị từ chối** | F13, F14; §3 (khoá chết chủ bàn); vòng soát FC-1, FC-3; S11 |
| V15 | **Khoảng cách chia:** không ghế nào nhận `250` sớm hơn `tfeg` + lề sau `252` của nó (ăn trắng: thêm 4,5 s); e2e: không có lần nối lại nào do `250` tới sớm | lề = 0 | F11 |
| V16 | **Định tuyến theo phòng:** hai game đồ chơi **trùng số lệnh** ở hai bàn trên một host: mỗi khung tới đúng game của bàn mình; khung phòng từ socket không gắn bị bỏ — hoặc, nếu là socket của chính người có ghế ở bàn đó, socket bị đóng (V34); JoinRoom cho bàn của slot khác ⇒ socket bị đóng, không có `[3,true]` | định tuyến chỉ theo `cmd`; bỏ kiểm `rid` khớp bàn đang gắn | CLAUDE.md §8; §3 (socket nối nhầm máy chủ) |
| V17 | **Rời bàn:** giữa ván bị từ chối bằng đúng chuỗi (so từng byte với hằng của client); khi chờ thì ghế nhả ngay; `[4]` từ socket đã bị thay **không** nhả ghế khi một socket khác đang gắn; `[4]` từ socket chưa gắn khi **không** socket nào gắn thì được xét như lệnh rời thật; mọi khung `[4]` có 6 phần tử, chỉ số 5 là chuỗi; khung `[4]` do server gửi chỉ tới socket vừa gỡ gắn, **đúng một lần**; không có `200 t=2` cho ghế đang có bài; ghế của người đã đi nhả ngay khi ván chốt; một lần vào lại không phục vụ được ⇒ socket bị đóng, không có `[3,false]` | đổi một ký tự của câu từ chối (e2e: client rời bàn trong khi còn trong ván); cho `[4]` của socket cũ nhả ghế; trả "bạn đã rời" mà giữ ghế; gửi khung gỡ ghế hai lần (e2e: trang bị ném ra sảnh chính); phát `200 t=2` khi ghế còn trong ván; trả `[3,false]` cho một lần vào lại quá hạn | F19, F20, F34; §3; phản biện P6-16 |
| V18 | **Vắng mặt và ngồi im** (đồng hồ giả): ghế chờ vắng 30 s bị gỡ; ghế trong ván vắng thì máy đánh hộ tới hết ván, **mỗi lượt đủ 21 s**, và vẫn nằm trong quyết toán; nước máy đánh mang dấu trong biên bản và được đếm ở `card_round_seat.machine_turns`; cả ván do máy đánh ⇒ rời ở cuối pha kết quả; chưa sẵn sàng 60 s ⇒ rời; chủ bàn im 15 s ⇒ đổi chủ bàn — **nhưng không** khi game đang đóng, host đang nghỉ dần hay DB đang từ chối giữ | gỡ ghế vắng giữa ván (người đó thoát hoá đơn — "thoát cược miễn phí" của hệ cũ); rút đồng hồ của ghế vắng còn 5 s; không ghi dấu nước máy đánh; để đồng hồ chủ bàn chạy khi game đóng (quyền chủ bàn xoay mỗi 15 s) | §3; phản biện P6-8, P6-10 |
| V19 | **Một tài khoản một ghế:** 1.000 lần hai socket (và hai host) cùng giành ghế cho một người ⇒ luôn đúng một dòng ghế đang mở | bỏ `uq_card_seat_player` | §3 |
| V20 | **Vòng nền, làn thư và lỗi:** vòng `TableClock` kết thúc sớm ⇒ host báo lỗi dịch vụ và dừng; **một bàn có hạn hỏng không làm chết vòng `TableClock`** — các bàn khác vẫn có đồng hồ; làn người chơi đầy 256 khung ⇒ `ClockDue`, `Detached`, `Retire`, `Stop` vẫn tới (lượt vẫn hết giờ, ghế vẫn thành vắng, host vẫn nghỉ xong); lỗi tiêm vào `Elapsed` ⇒ **chỉ bàn đó** đóng, ván của nó huỷ-hoàn đúng một lần, các bàn khác chơi tiếp; lỗi tiêm **sau** `COMMIT` quyết toán ⇒ bàn đóng với câu chữ **không** có chữ "hoàn"; không callback hẹn giờ nào của khung ném được; ghế tụt lại ⇒ socket bị đóng, không khung nào bị bỏ lặng | chạy vòng không giám sát; nuốt lỗi của actor rồi chạy tiếp vòng; bỏ khung khi hàng của ghế đầy; cho `ClockDue` đi chung làn có trần (bị bỏ khi đầy); để một ngoại lệ trong `TableClock` giết cả vòng; dùng một câu chữ "đã hoàn" cho mọi lần đóng bàn | P4 §4.5.4; P5 D-4, N-10; §3; phản biện P6-1 |
| V21 | **Đổi màu giữa ván** (staging, có tải bài): bàn mới chỉ mở ở slot mới; ván dở ở slot cũ kết thúc bằng `252`; **0 ván bị huỷ** trước trần; màu cũ chỉ nhận `SIGTERM` sau khi tự báo hết bàn; client còn URL của slot cũ về được danh sách bàn trong ≤ 5 s | nghỉ dần = `SIGTERM` ngay (có ván bị huỷ); bỏ upstream dự phòng của đường slot (client thử lại URL chết) | §4.4 |
| V22 | **`kill -9` giữa ván — tiền và điều người chơi đọc được.** Staging, có tải: sau khởi động lại, bàn cũ bị đóng rồi mọi ván dở `voided` đúng một lần **trước** khi `ready_at` được ghi; trong lúc đó `LogIn` của mọi socket tới đường của slot bị giữ chờ (quá 20 s mới đóng 1012) và không lần đọc DB nào của `LogIn` xảy ra trên đường đó; ví bàn 0; đối soát sạch; các mốc thời gian của M3. **Client thật:** hai trình duyệt đang giữa ván, giết host của staging ⇒ mỗi trang về danh sách bàn, **câu huỷ ván hiện trên màn hình ≥ 2 s** (chụp ảnh theo thời gian), số dư đã về, bấm ô là ngồi được bàn mới. Làm lại cho ván bị huỷ vì quá trần nghỉ dần và vì lỗi bàn | bỏ bước huỷ lúc khởi động; mở cửa bàn trước khi khôi phục xong; trả lời `cmd 100` trên đường của slot khi cửa còn đóng (người chơi về danh sách bàn với số dư thiếu và không câu nào); giao thông báo bằng `cmd 1` trên đường của slot (bị lần đổi cảnh giết); không ghi `player_notice` | §3 (`DonChipKet`); P5 C-6; phản biện P6-6 |
| V23 | **DB khởi động lại giữa ván** (staging, có tải): nước đi vẫn chạy suốt lúc DB sập; ván kết thúc trong lúc đó được quyết toán sau khi DB về, cùng khoá; 0 ván bị huỷ; không slot nào bị rào | `TableReaper` rào theo một lần nhìn; quyết toán thất bại thì huỷ ván | P5 D-2 |
| V24 | **Dừng hẳn giữa ván:** `docker compose stop` khi còn ván ⇒ mọi ván huỷ-hoàn trước khi tiến trình thoát; không còn ván `status = 1` | xả bỏ bước huỷ ⇒ còn ván sống (lần khởi động sau mới dọn) | CLAUDE.md §8 |
| V25 | **Tải** (§5.18): 5.000 bàn 2 ghế, 30 phút, cùng Tài Xỉu: các ngưỡng độ trễ; số ván kết thúc ≥ mức mong đợi; mọi mô hình client khớp; bước DB cuối và đối soát sạch; M4 và M5 đạt; **cuối lượt: 0 bàn mở, 0 dòng ghế mở, mọi ví bàn = 0, làn thư và bộ ghi sổ ghế rỗng**; rồi tới điểm gãy | bộ tự kiểm của bộ sinh tải, đột biến server: không quyết toán; trả sai tiền; khung trễ 2 s; `251` thiếu cho một ghế — mỗi cái phải làm lượt chạy ĐỎ | P5 C-1, C-5 |
| V26 | **Khung không phụ thuộc game:** game đồ chơi cắm vào khung chỉ qua `ITableGame`; test kiến trúc: namespace của TLMN không tham chiếu `SocketSession`, `PostgresLedger`, kiểu của định danh; và **danh sách đường dẫn được bảo vệ** (sổ cái, định danh, cổng — có trong repo) có băm không đổi giữa nhãn `p6-framework` và commit cuối của bước cắm TLMN (`git diff --stat` rỗng trên các đường đó) | handler của TLMN gọi thẳng `PostgresLedger`; bước cắm TLMN sửa một tệp của cổng | tiêu chí P6 |
| V27 | **Đối soát:** mỗi phép của §5.17 có một ca cố ý sai trên DB thử | để lại ví bàn khác 0 sau ván; trả đúng tổng nhưng sai người; **lần giữ trừ ví chính của A hai lần và không trừ của B**; **thêm một giao dịch thứ tư tham chiếu cùng ván**; bỏ bút toán phế; sửa một nước trong biên bản; đổi `rules_version` của một ván đã lưu (phải bị đếm riêng, không bị chấm sai); để lại một ván cách ly | P5 M-3, M-5; phản biện P6-14 |
| V28 | **Cờ "không chia ván mới":** game đóng ⇒ `313` trả câu chữ, JoinRoom ghế mới bị từ chối, chủ bàn bắt đầu nhận `cmd 1`, không ván mới; ván đang chơi kết thúc bình thường; bàn đang chờ không bị đóng; mở lại là chia được ngay. Một DB vừa migrate: mọi game **đóng** | bỏ qua công tắc ở lần giữ (đọc nó ngoài giao dịch, hoặc không đọc); coi game không có dòng trong `game.game_switch` là mở | P5 C-2; phản biện P6-10 |
| V29 | **Lệnh sảnh và vào bàn luôn có trả lời:** `313`, `308`, `303`, `[3]`, `[4]` được trả lời ở mọi nhánh — chưa đăng nhập, vượt ngân sách, hàng việc đầy, DB lỗi, mức cược / số ghế lạ do client gửi, game đang đóng, host đang nghỉ dần; mỗi `[3,true]` được theo sau bởi đúng một `202`. e2e: màn che luôn gỡ | bỏ trả lời khi vượt ngân sách (e2e kẹt màn che); nhận `b` không có trong danh sách; trả `[3,true]` rồi không gửi `202` | F22; P4 C14; §3 |
| V30 | Toàn bộ test P1–P5 xanh; e2e Tài Xỉu không đổi | — | — |
| V31 | **Toàn phần — lệnh của người chơi không kết thúc được ván.** Hàng triệu khung bất kỳ bắn vào một actor thật đang giữa ván: thân khung ngẫu nhiên và cố ý méo (`cs` là chuỗi, số thực, mảng lồng, 2^40, thiếu, 14 phần tử, lá lặp), lệnh lạ, sai lượt, từ người ngồi xem, từ ghế vào giữa ván, từ socket không gắn. **Bàn ở GIỮA VÁN suốt cả loạt** (ván không được kết thúc trong lúc bắn); đồng hồ chạy dưới chân nó (máy đánh hộ, nước đi đua với hạn giờ trong cùng một lượt xả); nhiều thông điệp nằm trong làn cùng lúc; ghế rớt, vào lại, xin rời xen giữa. Đòi: **0 lỗi bàn, 0 ván bị huỷ, trạng thái ván không đổi** trừ ở những khung là nước hợp lệ (so với một bàn song sinh nhận mọi thứ **trừ rác**: đồng hồ, ghế đến và đi, và mọi nước đúng hình của ghế được chia); mỗi khung sai nhận đúng một `cmd 1` hoặc bị bỏ. Riêng: lỗi **tiêm** vào `Handle` ⇒ thất bại của lệnh, ván chơi tiếp | bỏ một phép kiểm thân khung; cho lệnh của người ngồi xem tới luật (`HandOf` ném); thay trạng thái ván **trước** khi dựng xong khung; coi ngoại lệ trong `Handle` là lỗi bàn (một tài khoản phụ ngồi xem huỷ được ván của tài khoản chính đang thua) | phản biện P6-1 |
| V32 | **Khoản kẹt và ván không huỷ được.** Ví bàn của A = 100.000 trước lần giữ ⇒ A bị từ chối như người thiếu tiền, có Error; ván chia cho các ghế còn lại; `313` của A trả câu chữ. Một ván mà giao dịch huỷ bị phanh từ chối (ví bàn bị rút bằng tay ở DB thử) ⇒ ván sang **cách ly**, ghế được nhả, bàn đóng, người chơi nhận câu "đang được kiểm tra"; **cửa bàn của host vẫn mở sau khởi động lại**; đối soát Error; `tables-void` chạy được sau khi sửa ví | bỏ phép kiểm "ví bàn = 0" ở lần giữ (⇒ ví bàn 200.000, đối soát kêu, và với phanh "bằng đúng" thì ghế C bị kẹt); để khôi phục lặp mãi trên ván không huỷ được (cửa không bao giờ mở); để lý do trong ý định của giao dịch huỷ (hai bên huỷ gặp `IdempotencyConflict`) | phản biện P6-4 |
| V33 | **Ghế không có ai phía sau không bao giờ được chia.** B bấm SẴN SÀNG, socket của B rơi, chủ bàn bấm BẮT ĐẦU trong 30 s ⇒ B **không** có trong giao dịch giữ, không bị trừ đồng nào, không có trong `lpi`; bàn 2 ghế thì chủ bàn nhận `cmd 1` "chưa có người sẵn sàng". B nối lại ⇒ `202` + nút SẴN SÀNG (hoặc tự gửi lại `cmd 5`). **Và luật "còn người đứng sau" ở hai lúc** (§5.10): socket còn gắn mà không ping quá 12 s ⇒ không được chia, chủ bàn cũng vậy; một ghế rớt / im **trong lúc lần giữ đang bay** ⇒ ván huỷ trước khi chia (lý do 6), tiền về đủ, bàn chờ tiếp, chủ bàn nhận lại nút; lần huỷ đó không áp ⇒ bàn đóng theo nấc | giữ cờ sẵn sàng qua lần gỡ gắn (B bị giữ 100 × mức cược và thua "cóng" khi vắng); coi socket còn gắn là còn sống; bỏ lần hỏi sau khi giữ; huỷ trước khi chia với lý do khác | phản biện P6-2; vòng soát FM-2, FC-5 |
| V34 | **Hai tab.** Tab thứ hai mở khi đang ngồi ⇒ nó vào bàn và điều khiển ghế; tab đầu thôi nhận khung; một lệnh phòng từ tab đầu ⇒ socket của nó bị đóng 1012, nó nối lại và giành lại ghế; không có vòng giành qua lại khi không ai bấm gì (đo 60 s). Luôn đúng một dòng ghế, đúng một lần gắn. Hai ca bỏ-và-đếm của §5.9 không đóng socket: lệnh từ socket vừa bị server gỡ gắn; lệnh từ socket có JoinRoom của chính nó đang chờ | bỏ luật đóng socket không gắn (nước đi ở tab đầu bị bỏ lặng, lượt trôi); báo "rời bàn" cho socket bị thay (hai tab giành ghế vô tận) | F35; phản biện P6-12 |
| V35 | **Sổ ghế dưới lỗi.** Tiêm lỗi và độ trễ vào **từng** câu lệnh của giao thức (chèn ghế, kết thúc ghế, mở bàn, đóng bàn), và giết host giữa `INSERT` và `Confirm`. Sau mỗi ca, trong một hạn định trước: không dòng ghế mở nào mà không có ghế trong bộ nhớ, không chiều ngược lại, và người chơi **ngồi được bàn khác**. Trong lúc DB sập 20 s: một ván đang chơi không dừng một nước nào vì sổ ghế. Giao dịch giữ từ chối khi một ghế được chia không có dòng ghế mở | bộ ghi bỏ một `SeatEnded` khi câu lệnh lỗi (người chơi kẹt ngoài mọi bàn); luật dọn rác hỏi "bàn có trong bộ nhớ không" thay vì "ghế"; actor `await` câu `UPDATE` ghế (ván dừng theo DB); bỏ phép kiểm dòng ghế ở lần giữ | phản biện P6-7 |
| V36 | **Lệnh của người vận hành.** Mỗi lệnh của §5.16 trên DB thật: làm đúng điều bảng ghi, in điều đã đổi, chạy lại không đổi gì thêm, và **từ chối** ở từng điều kiện cấm (`tables-void` trên ván của host đang sống; `tables-switch` tới slot chưa sẵn sàng) | cho `tables-void` huỷ ván của host đang sống (ván vừa bị huỷ vừa được chơi tiếp trong RAM — quyết toán của nó phải nhận 0 dòng) | phản biện P6-10 |
| V37 | **Triển khai nối lại được** (staging, có ván đang chơi): giết kịch bản giữa lúc chờ rồi chạy lại ⇒ đi tiếp, 0 ván bị huỷ; chạy lần triển khai thứ hai trong lúc nghỉ dần ⇒ nó làm nốt lần nghỉ trước; **màu đang nghỉ dần không bao giờ bị dựng lại**; `--retire-now` huỷ đúng số ván đã in; sao lưu đang chạy ⇒ triển khai từ chối bắt đầu | bỏ luật "không dựng lại màu có slot khác 0" (lần chạy lại huỷ mọi ván đang được bảo vệ); đọc màu nghỉ từ tệp trạng thái thay vì từ DB | phản biện P6-10 |
| V38 | **Client thật ở bàn 4 ghế:** ba trình duyệt (hai chơi, một ngồi xem), chủ bàn rời trong pha kết quả, một ghế bị gỡ sau ván (không đủ tiền) thấy câu chữ ở danh sách bàn, lộ danh tính lúc chia, người vào giữa ván ngồi xem rồi được chia ván sau | gửi khung gỡ ghế khi client đã về danh sách bàn (trang ra sảnh chính); không gửi `202` cho người ngồi xem sau ván | phản biện ("V12 chỉ có bàn 2 ghế") |
| V39 | **Thanh đồng hồ và máy đánh hộ** (e2e): thời điểm thanh của ghế tới lượt về 0 trên trang luôn **trước** `251` của nước máy đánh — kể cả khi ghế đó vừa nối lại giữa ván và tới lượt trong quãng im lặng | lề = 0; không cộng phần im lặng còn lại vào hạn lượt (máy đánh khi thanh còn ~1 s) | F17; phản biện P6-16 |
| V40 | **Ván "còn ngờ" đi tới tận cùng, qua bộ gỡ, cho cả hai sự thật** (§5.2). Từng gốc — giữ ném sau khi gửi; giữ `Conflict`; quyết toán ném; quyết toán `Conflict`; huỷ ném — với "đã áp" và "chưa áp": bàn đóng, **không** lần huỷ nào từ bàn, ghế của ván đọc "đang được kiểm tra", đúng một dòng Error mang mã ván; rồi bộ gỡ: trong khoảng chờ thì để yên; sau đó huỷ-hoàn ván chưa áp (ví bàn 0, mỗi ghế một thông báo, ghế không còn socket cũng có), để yên ván đã quyết toán, cách ly ván mà lần huỷ bị phanh từ chối, không chạm ván của bàn còn mở. Trên kho thật (P6.2a): cùng các ca đó với tiêm lỗi ở `LedgerFaultPoint` | bàn huỷ ván còn ngờ; bỏ dòng Error / số đo; bộ gỡ không chờ; bộ gỡ chạm ván của bàn còn mở; một lần huỷ ném được kể là "đã hoàn" | vòng soát FM-1, FM-3 |
| V41 | **Gốc tính phế đi cùng quyết toán** (sửa đổi 2, điểm 8). Véc-tơ của vòng soát tiền chặt — số ròng −24.160 / +24.000 / +17.000 / −17.000, phế 160 trên gốc 8.000, ghế về nhất âm — đi trọn qua actor và kho: `settled`, `collected = 8.000`, tiền khớp từng đồng. Phế vượt mức phế của ván trên gốc; gốc âm; gốc lớn hơn tiền giữ của các ghế **khác**; phế khác tổng phế từng ghế ⇒ dừng ở actor trước khi gửi (lệnh của người chơi: thất bại của lệnh; đồng hồ của ván: lỗi bàn, huỷ-hoàn) **và** `Invalid` ở kho, không đồng nào đi. Cùng khoá với gốc khác ⇒ `Conflict` | bỏ từng dòng của phanh ở actor; chặn gốc bằng tiền giữ của **mọi** ghế; làm tròn phế lên; mức phế không phải của lần giữ; actor gửi một gốc khác | vòng soát tiền chặt N-1 |

**Điều kho giả và socket giả CÒN dễ dãi hơn hợp đồng — danh sách kiểm của P6.L** (lát mỏng: actor thật trên kho thật và cổng
thật). Lô sửa của vòng soát thứ nhất đã làm đồ giả **chặt đúng như mối nối** ở những chỗ một phát hiện cần tới: watch có sức
chứa 64 và có quãng lặng, chết rồi thì không nhận gì (kể cả khung cuối); bộ ghi sổ ghế có thể tới muộn; kho trả lời dứt khoát
sau một `Unknown`, quên một ván (`NoSuchRound`), trả dòng quyết toán sai, từ chối mà không nêu ghế nào, coi cả host, định dạng
biên bản và gốc tính phế là ý định của quyết toán, ném với đối số mà hợp đồng nói là ném, và cài đúng bộ gỡ ván còn ngờ. Những
điều dưới đây thì **chưa**, và chỉ kho thật / cổng thật mới cho thấy — P6.L chạy lại các test của lõi khung trên đồ thật và
đánh dấu từng dòng. (Lô sửa thứ hai thêm vào đồ giả: `SinceLastPing` của watch giả **đi theo đồng hồ** — trang sống ping
mỗi 5 s, trang im thì không bao giờ nữa; kho giả **nhớ lời từ chối theo khoá**; bộ ghi giả **tìm theo luật dọn rác** và
hỏi lại phép tìm; một `INSERT` ghế có thể bị giữ chậm; watch giả có thể **ném** — để làm chết vòng của một bàn.)

1. **Lần giữ gửi lại được trả `Applied` dù ván đã ra sao từ đó** (bị quét, bị cách ly, bàn đã đóng, host đã bị rào): actor chưa
   từng thấy "đã áp mà không còn `playing`" lúc chia.
2. **`Unavailable` không bao giờ đi sau một `COMMIT`** ở kho giả; hợp đồng cho phép (đọc lại sau quyết toán hỏng). Actor gửi
   lại ở cả hai nên hôm nay vô hại — và là cái bẫy cho ai để bàn bỏ cuộc ở `Unavailable`.
3. **`CancellationToken` bị mọi lời gọi của kho giả bỏ qua**: "token bị huỷ ⇒ một GIÁ TRỊ" chưa từng được sinh ra; một lời
   gọi thật không có ngân sách sẽ giữ vòng của bàn quá lúc host dừng.
4. **`LoginNotLive` chỉ là "phiên này đã hết"**: chưa có "phiên của người khác", "tài khoản bị khoá".
5. **Một người gọi, không giao dịch**: không khoá, không hai bàn trên một ví bàn, không bàn bài đua với game khác trên một ví
   chính, không khối mã ván chồng nhau; "một bàn mỗi tài khoản" và "một người mỗi ghế" là phép kiểm viết tay, không phải chỉ
   mục duy nhất của DB.
6. **Thông báo được ghi mà không được đọc lại** (`ReadStandingAsync` của kho giả không trả thông báo): "người chơi được báo"
   mới chỉ được khẳng định ở phía socket.
7. **Phần còn lại của `ITableSlots`** (chiếm slot, quét epoch cũ, nhịp tim, đánh dấu dừng) không có ở kho giả: không epoch nào
   sống tiếp, không lượt quét nào, không `TableReaper` thật.
8. **Watch giả không so người nhận**: nó ghi lần gắn mà mỗi khung nêu; chưa bao giờ có một socket đổi người.
9. **Watch của một JoinRoom hỏng chỉ bị test bỏ quên, chưa "chết"**: điều bàn kể cho nó sau đó nay đã được nhìn (FC-6), nhưng
   "chết" là việc của cổng (§5.9).
10. **Nửa cổng của mọi cuộc đua đều hoàn hảo**: `Detached` luôn tới ngay sau khi watch chết; mọi `Joined` đều được nhận; không
    socket nào chết trong lúc câu hỏi của nó đang chờ.
11. **Lượt được xả bằng tay** (trừ `TableRoomsTests`, `TableDirectoryRaceTests`): mọi bàn chạy trên luồng của test và đồng hồ
    do test bắn — làn thư, vòng đồng hồ và người hỏi chưa thật sự chạy đua với nhau ở đó.

---

## 9. Lộ trình con

Mỗi bước kết thúc bằng một phép kiểm **trượt được** (cột "Chứng minh"), các đột biến của nó đã chạy ĐỎ và được ghi, một commit,
một mục NHAT-KY. P6.1 (luật thuần + máy đối chiếu) đã xong và đã gộp; **P6.0b và P6.0c đã xong, lead đã duyệt ba mối nối, đã
gộp ngày 2026-10-10** (`main` = `f67d15f`; ba commit `82f0215`, `134b9cf`, `66ff45f`). Thứ tự: **đóng băng ba mối nối và chạy mười phép thử
client trước**; rồi các luồng song song với **một người viết duy nhất trên đường tiền**; và một **lát mỏng** — client
thật ở một bàn thật — ngay khi có kho, **trước** mọi máy móc nghỉ dần / slot.

**P6.0 — trước mọi luồng: phép thử client, hợp đồng, ba mối nối.** Không có mã phục vụ người chơi nào trong bước này.

| Phần | Việc | Chứng minh (trượt được) và đột biến |
|---|---|---|
| P6.0a — **XONG** (2026-10-10; còn S6, của lead, trên staging) | **Mười phép thử bằng client thật với server giả** (`e2e/probes/`). Với mỗi phép thử, điều mong đợi được viết **trước** khi chạy; kết quả, số đo và đối chứng: `docs/soat/p6/phep-thu-client.md` | Chín phép thử client chạy ở hai bộ mã (18 lượt, 147 hành vi được ghi nhận mỗi bộ mã, tất cả `AS RECORDED`); mỗi phép có đối chứng với server giả cố ý sai; ba đột biến của *client* cài từ ngoài làm phép thử tương ứng báo `CHANGED`. Ba kết quả khác điều mong đợi và mười tám câu C1–C18 đã vào bản này cùng phán quyết của lead |
| P6.0b — **XONG** (`82f0215`, `66ff45f`) | `docs/HOP-DONG-TIEN-LEN.md` (mở lại từng dòng dẫn); kiểu khung ở `Platform.Protocol/{Tables,TienLen}` + khung vàng ở hai bộ mã | V3: 33 khung vàng, 23 đột biến đều ĐỎ (bảng đột biến → test đỏ trong thân commit) |
| P6.0c | **Ba mối nối, đóng băng trên giấy rồi thành tệp interface biên dịch được, chưa có thân:** (1) hợp đồng của kho — giữ, quyết toán, huỷ, cách ly, và giao thức sổ ghế (§5.6, §5.8); (2) `ITableGame` / `ITableRound` (§5.1); (3) bảng định tuyến theo phòng của cổng, `SeatWatch` theo lần gắn và phép so người nhận (§5.4, §5.9) | **XONG** (`134b9cf`): `TableStoreContract.cs`, `TableGame.cs`, `RoomGateway.cs`; `FrozenSeamsTests` so từng token với `FrozenSeams/*.frozen.txt` (10 đột biến ĐỎ); phép thử lắp `TableGameFitTests` (game đồ chơi + bản phác TLMN chơi trọn ván qua hai interface). **Lead đã duyệt ba tệp — đóng băng 2026-10-10**; đổi một chữ ký từ nay là ĐỎ và phải qua lead |

Mười phép thử — **kết quả** (chi tiết, số đo, đối chứng, giới hạn: `docs/soat/p6/phep-thu-client.md`; chạy lại:
`node e2e/probes/run.mjs` — một bản client mới làm đổi một hành vi đã ghi nhận thì dòng của nó báo `CHANGED`):

| # | Hỏi client điều gì | Thiết kế dựa vào nó ở | Kết quả (2026-10-10, hai bộ mã) |
|---|---|---|---|
| S1 | Chuỗi `203 → 202 → cmd 5` đưa mọi nút về đúng trạng thái, cho ghế vừa gắn lại và ghế vẫn gắn nguyên | §5.10 | **đạt ở năm ca; KHÁC ở ca thứ sáu** — chủ bàn cũ còn ngồi vẫn thấy BẮT ĐẦU ⇒ vá client 6.4, luật phát lại không đổi. Thêm: không khung nào tắt biểu tượng sẵn sàng của một ghế ⇒ gỡ gắn lúc chờ kéo theo một `202` mới |
| S2 | Số đo: khe đổi cảnh danh sách bàn → bàn; hoạt ảnh chia tới lúc thanh lượt đầu chạy; nhịp ping khi tab hiện / ẩn | §5.3, §5.11, §5.10 | khe 0,27–0,31 s (0,37–0,39 s khi chậm) ⇒ **im lặng 600 ms**; chia 1,94–2,08 s ⇒ **lề lượt đầu 2.500 ms giữ nguyên**; ping 5,02–5,05 s khi tab hiện, tab ẩn không ping ⇒ "còn sống" = **ping trong 12 s** |
| S3 | Ngồi xem bằng `202 gS:3`; `202` cho người xem sau ván thường và sau ăn trắng | §5.10 | **đạt** ⇒ vẫn cho bắt đầu khi còn ghế chưa sẵn sàng. Thêm: nút SẴN SÀNG của người xem hiện suốt ván (⇒ `cmd 5` giữa ván được nhận cho ván sau); "Bỏ" chỉ hiện 0,75 s; ăn trắng thì người xem không thấy gì; ghế đã lộ danh tính không ẩn lại |
| S4 | Gỡ ghế ở cuối pha kết quả bằng `[4,true,0,0,0,<câu>]`: client rời, câu hiện ở danh sách bàn ≥ 2 s | §5.10, §5.12 | **đạt**: câu đọc được 2,07–2,12 s, sau ván thường và sau ăn trắng |
| S5 | `cmd 100` mang `lr` trỏ slot khác tới giữa bàn (cho "bàn tự theo sang màu mới" về sau) | §4.4 (việc sau) | **đạt**, lúc chờ và giữa ván; hai JoinRoom trên socket mới |
| S6 | Caddy: đường theo slot, `lb_policy first` khi một màu dừng và tên của nó không còn phân giải | §4.4, §5.9 | **chưa chạy** — không phải phép thử client; của lead, trên staging. Trượt thì: màu đã nghỉ xong giữ một tiến trình tí hon trả lời — không đề xuất |
| S7 | Host bị giết giữa ván: trang hiện gì, bao lâu; nhịp thử lại; `cmd 100` không `lr` ⇒ về danh sách bàn; thông báo `cmd 1` ở lần đăng nhập sảnh kế có đọc được ≥ 2 s không. Biến thể: giữ `LogIn` chờ thay vì đóng | §5.8, §5.16, §7 | **đạt cả chuỗi**; thử lại 0,55–2,5 s rồi 10,0 s một lần; thông báo đọc được 2,07–2,15 s; trong lúc chờ bàn trông như còn sống. Lead chọn biến thể **giữ `LogIn`** (tối đa 20 s): danh sách bàn sau 9,4–10,4 s thay vì 12,5–13,3 s (khôi phục 8 s) |
| S8 | `[4,true,0,0,0,<câu>]` không ai xin, tới giữa ván; cùng khung đó tới khi client đã ở danh sách bàn; socket của slot còn mở bao lâu sau khi client bắt đầu rời | §5.12, §4.4, §5.9 | **đạt**; socket còn mở 1,5–2,6 s và lệnh bấm trong lúc đó vẫn tới ⇒ bỏ và đếm. Lý do của luật "gửi một lần" viết lại: khung thứ hai bị client nuốt chứ không ném ra sảnh; chỗ nguy hiểm là ~0,3 s sau `202` của JoinRoom ⇒ khung `[4]` đi sau quãng im lặng |
| S9 | `reason 3` rồi một `202` hoặc một lần nối lại trong pha kết quả; đồng hồ kết ván cũ có gửi LeaveRoom / `cmd 5` trên socket mới trước `202` không | §5.10, §5.12, §5.9 | **khác một chi tiết**: `202` chỉ **hoãn** việc rời sang cuối ván kế, nối lại mới huỷ; rời theo cờ không gửi LeaveRoom. Đồng hồ cũ **có** gửi `cmd 5` / `[4]` trên socket mới trước `202` ⇒ `cmd 5` đó bị bỏ, không đóng socket. "Không dùng `reason 3`" giữ nguyên |
| S10 | Mở tab thứ hai khi đang ngồi: nó tự vào bàn và giành ghế; tab đầu im; một lệnh từ tab đầu bị đóng socket ⇒ nó giành lại ghế | §5.9 | **đạt** từng bước, không vòng giành qua lại; thêm hành vi đổi tab trong một cửa sổ (§5.9, §7) |
| S11 | (thêm sau vòng soát thứ nhất của lõi khung, FC-1) Cú BẮT ĐẦU bị từ chối: chỉ `cmd 1` thì chủ bàn còn nút nào không; `cmd 1` rồi phát lại `cmd 5` của các ghế sẵn sàng có đưa nút trở lại không; trang của **chủ bàn** bật "Tự Động Sẵn Sàng", tab ẩn, có tự gửi `cmd 5` không | §5.10 | **đạt cả sáu ca, ngay lần chạy đầu** (15 hành vi mỗi bộ mã): chỉ `cmd 1` ⇒ không ai còn nút nào để bấm (đối chứng); thêm các `cmd 5` ⇒ BẮT ĐẦU hiện lại sau 73–85 ms, bàn 4 và 2 ghế, đường chạm thẳng và qua hộp hỏi; chủ bàn không bao giờ tự gửi `cmd 5`, cùng trang đó khi là khách thì gửi ⇒ luật phát lại đủ, **không vá client** |

**Sau P6.0 — các luồng song song.** Mỗi bước tách thành phần của **lát mỏng** (a) và phần còn lại (b).

| Bước | Việc | Chứng minh (trượt được) và đột biến | Chờ |
|---|---|---|---|
| **P6.2a** Kho và tiền — **một người viết** | Lược đồ — migration **V013**, mã xếp sau `20261011000000` (V012 `game.game_switch` và V011 `is_test_account` đã có trên `main`), chèn dòng công tắc của gid 1 ở trạng thái **đóng**; mối nối kho theo **sửa đổi 2** (một lần ngồi là một dòng; `NotDealt`; bộ gỡ ván còn ngờ; khoá của lần giữ được chiếm trước; `Unknown(Cause)`; `collected` do yêu cầu nói + phanh của nó, cột `dealt`); dữ liệu tham chiếu sổ cái; `CardTableStore` cài ba interface của mối nối kho: giữ (kiểm công tắc game trong giao dịch) / quyết toán / huỷ / cách ly, chốt cấu trúc của lần giữ, các câu lệnh sổ ghế, hàm khôi phục của một slot; **phép đo M1** — quyết có thêm loại tài khoản phế chờ gom **trước khi migration gộp** | V6, V7, V8, V9 (phần kho), V10, V19, V32; báo cáo M1 với ngưỡng viết trước | `p5/review-fixes` đã gộp ✓; số migration chốt lúc cắt nhánh |
| **P6.2b** | Phép đối soát; `TableReaper`; lệnh `worker tables-*`; nhịp tim trên kết nối riêng (M2) | V27, V36; M2 | `p5/review-fixes-r2` (`LedgerReconciler.cs`) |
| **P6.3a** Cổng | Loại khung 3 / 4 / 5; `RoomBinding`; `SeatWatch` theo lần gắn + phép so người nhận; bảng `RoomCommands` và loại hàng; luật trả lời trên đường của slot; `lr` + thông báo trong `LogIn` (một lượt cửa DB) | V16 (phần cổng), V17 (phần khung), các ca của V1 đi qua vòng VIỆC thật; test giao thức P3–P5 không đổi | không chờ gì (nhánh người kể đã gộp, §2.3) |
| **P6.3b** | Luật hai tab; ngân sách theo người cho lệnh phòng; bốn đường theo slot ở `RealtimeEndpoints` | V34 (phần server) | như trên |
| **P6.4a** Lõi khung, với game đồ chơi | `TableActor` hai làn; `TableClock`; `TableDirectory` + ghép bàn + chỗ giữ trước; ghế, chủ bàn, sẵn sàng (theo lần gắn), bắt đầu, chia, kết, pha kết quả, rời — với socket giả và kho giả | V14, V15, V20, V26 (game đồ chơi), **V31**, V33, V40 và V41 (phần actor, kho giả) — **XONG, đã gộp (`58a5b8f`) và đã qua vòng soát thứ nhất** (`rf1-money.md`, `rf1-core.md`: không CRITICAL; 9 + 11 phát hiện); **lô sửa ở nhánh `p6/frame-core-r1`**: 226 test của khung + 26 phép kiểm cấu trúc, 162 đột biến đều ĐỎ (NHAT-KY). Luật "còn người đứng sau" đã áp, ở hai lúc (§5.10). **Vòng soát thứ hai** (`rf2-money.md`, `rf2-core.md`: không CRITICAL, không HIGH; 3 MEDIUM) ⇒ **lô sửa thứ hai ở nhánh `p6/frame-core-r2`**, cắt theo chỉ thị tiết chế của chủ dự án: ghế sẵn sàng mà im (ba luật, §5.10), phép tìm dòng ghế (một luật, §5.8), câu z, lời từ chối được nhớ theo khoá, việc đóng bàn không dừng nửa chừng, `StopAsync`; 261 test của khung (NHAT-KY) | **không chờ gì** (thư mục mới; chạm cổng và kho qua interface đã đóng băng) |
| **P6.4b** ✓ (nhánh `p6/frame-policy`) | Chính sách vắng / ngồi im (§5.10); người ngồi xem; nghỉ dần, dừng, lệnh đóng bàn ở actor (đã có từ P6.4a — test của chúng ở `TableActorClosingTests`, `TableActorSeatsTests`); chat, "Báo quây" (§5.13); `RegistryWriter` (§5.8). **Chưa nối vào cổng, chưa có kho thật; vòng của bộ ghi chưa có ai chạy (P6.6)** | V18, V35 ở mức khung (kho giả tiêm lỗi; đoạn "V18 ở mức khung", "V35 ở mức khung") | P6.4a |
| **P6.5a** TLMN cắm vào | `Round.ViewOf` + `RoundView`; lớp game và vòng chơi TLMN (bất biến, toàn phần); ánh xạ sự kiện → khung; ảnh chụp; hoá đơn → `RoundEnd`; biên bản có dấu nước máy đánh | V1 (cả hai bộ soi), V2, V4; V26 (danh sách đường dẫn) | interface của P6.0c ✓ (sửa đổi 2: `RoundEnd` mang `Collected` = `RoundSettlement.Collected`); **luật thuần mang các cú chặt** ✓ (P6.1b, `main` = `24f07b3`: `MoveResult.Chop` → `fP.mX`; `RoundSettlement` → `RoundEnd`) — không còn chờ gì |
| **P6.5b** | Ma trận nối lại ở CI; im lặng sau ảnh chụp và phần cộng vào hạn lượt | V13 (CI), V39 (phần server, đồng hồ giả) | P6.5a |
| **P6.L Lát mỏng** — ngay khi có P6.2a + P6.3a + P6.4a + P6.5a. **Phần A (host) ✓** — nhánh `p6/thin-slice`: `Tables:Slot`, `TableHost`, hai socket trên `/ws/cardgame-s1` chơi một ván trên kho thật (§5.16, đoạn "Như đã cài ở P6.L phần A") | **Actor thật + kho thật trên PostgreSQL**; rồi **client thật ở một bàn thật**: một màu, `servers[]` có một phần tử `/ws/cardgame-s1` — `handle /ws/*` hiện có đã đưa nó tới host duy nhất, **không đổi Caddyfile**; `313` cho một mức cược; bàn 2 ghế; chỉ giữ / quyết toán / huỷ / khôi phục lúc khởi động. Không nghỉ dần, không `TableReaper`, không `308`, chat, người ngồi xem, đổi chủ bàn | Hai trình duyệt chơi hai ván rồi rời: tiền khớp từng đồng với module luật tiền độc lập (V11 bản đầu); V6 và V9 chạy lại **qua actor**; `kill -9` giữa ván ⇒ tiền về và câu huỷ ván đọc được ≥ 2 s (V22 phần client, M3 bản thu nhỏ). Đột biến server: trả sai người; `252` thiếu `fP`; không dội `cmd 5`; bỏ bước huỷ lúc khởi động; trả lời `cmd 100` khi cửa còn đóng | — (phần nối dài của harness đã gộp) |
| **P6.6** Sảnh đầy đủ, slot, triển khai, vận hành | `300` / `313` đủ thứ tự xét / `308` / `307` / `303`; `servers[]` hai phần tử; đường Caddy theo slot (một lần triển khai **riêng, trước**, game còn đóng); `TableHost`: nghỉ dần, xả; `tables-switch`; `gamehost.sh` nối lại được; khoá chung với sao lưu; trang VAN-HANH | V21, V23, V24, V28, V29, V37 (CI + staging) | P6.L; `p5/lobby-live-totals` (`get-bid`); người giữ VPS — một việc một lúc trên VPS |
| **P6.7** Client thật đầy đủ | e2e hai kịch bản, hai bộ mã; bàn 4 ghế; hai tab; vá client 6.0; đưa vào cổng trước triển khai | V11, V12, V34, V38, V39; V13, V15, V17 trên client thật | P6.6 |
| **P6.8** Tải và sự cố | `TienLenLoad` (thử lại theo nhịp client; cược Tài Xỉu bằng tài khoản đang ngồi bàn); phán quyết; diễn tập của §5.18 | V25; M3, M4, M5; V21–V24, V37 dưới tải | P6.6; `p5/chaos-tools` đã gộp ✓ |
| **P6.9** Soát và giao | Soát đối kháng nhiều vòng tới khi hội tụ, năm mảng: đường tiền · actor / đồng hồ / khôi phục · cổng và giao thức · lá úp · client, harness và vận hành; soát lại chính bản vá. Rồi staging → triển khai với game **đóng** → dò sau triển khai → `game-switch 1 open` → e2e production | vòng soát cuối không còn lỗi từ mức trung bình trở lên; V30 | — |

**P6.2a — chín điều người viết KHO đọc trước** (vòng soát thứ hai, `docs/soat/p6/rf2-money.md`, mục cuối; mỗi điều một dòng):

1. **Lời từ chối của lần giữ được NHỚ theo khoá** (FM2-3; lời của `HoldAsync` và của `Refused` đã sửa trong lô này): từ chối ⇒ `COMMIT` số phận của mã ván (không tiền, không ván, mã đã tiêu, kèm lý do) trong chính giao dịch đã xét nó; chiếm khoá rồi `ROLLBACK` là **không đủ**. Test trên PostgreSQL: lần thử 1 bị giữ lại trước khi tới DB; lần thử 2 bị từ chối (game đóng); mở công tắc; thả lần thử 1 ⇒ nó đọc đúng lời từ chối đó, không giữ đồng nào.
2. **Đóng dòng của một bàn LÀ giao ván đang sống của nó cho bộ gỡ.** `CloseTableAsync` không có chốt: chỉ bốn bên được đóng một dòng bàn — bộ ghi sổ ghế sau `TableClosed` (và thư mục bàn khi vòng của một bàn chết), lượt quét epoch cũ, một lần cách ly, `tables-void` cho ván nó huỷ. "Bàn mở không có ghế" của epoch **hiện tại** không phải rác.
3. **Khoảng chờ của bộ gỡ chặn một LẦN THỬ, không phải một câu lệnh** (mọi câu lệnh, thời gian chờ khoá và `COMMIT` của giao dịch giữ / quyết toán) — và nó là sự công bằng, không phải thứ giữ tiền đúng: lần ghi trạng thái ván của huỷ và của quyết toán phải **gặp nhau trên dòng ván** (bên tới sau chờ, rồi thấy trạng thái đã đổi).
4. **Lượt của bộ gỡ trước câu trả lời mà lời hợp đồng chưa nêu**: `Conflict` trên khoá huỷ — lead đã chốt (FM2-4): lượt đó **cách ly** ván, `RoundsLeft` đếm đúng những ván nó chưa kết thúc được. **Chưa** vào lời của `SweepRoundsInDoubtAsync` và kho giả (việc bỏ lại theo tiết chế — P6.2a viết lời đó cùng lúc cài).
5. **Chỗ lượt quét của một slot gặp bộ gỡ**: bên nào mà lần huỷ của nó là **gửi lại** thì không ghi thông báo "đã hoàn" thứ hai, và không ghi thông báo "bàn đã đóng" cho các ghế đó.
6. **Cách ly "kết thúc các ghế đang mở"** = **mọi** dòng ghế đang mở của bàn, **theo dòng** (kho giả mới kết thúc ghế của ván, theo khoá).
7. **Quyết toán không ghi bút toán nào lên ví chính của ghế có số ròng = −hold** (hợp đồng, `SettledSeat`): `Posted()` của bàn **đã sửa ở P6.4b** (FM2-7: chỉ cộng một bậc khi con số **đổi**; kho giả ghi sổ như sổ cái) ⇒ P6.L vẫn nên có ván "mất đúng tiền giữ" rồi một tin số dư mới của ghế đó, nay để **khẳng định** trên sổ thật.
8. **`notice` của `VoidAsync` với `NotDealt`**: lead chốt **giữ** thông báo (sổ có một lần giữ và một lần trả) — tham số **không** thành tuỳ chọn; câu z đã viết lại (§12).
9. **Lời của `TablePolicy.AliveWithin`** (nói luật "chưa được lõi áp") — **đã sửa trong lô này**; phần của cổng là điều 3 ở danh sách dưới.
10. (thêm từ FC2-1) **Nêu con số chặn thời gian sống của MỘT lần thử `INSERT card_seat`**: sau `Seating.Unknown`, phép tìm của bộ ghi (P6.4b) coi "không có dòng" là câu trả lời chỉ khi quãng đó đã hết (§5.8). Bộ ghi đang dùng **30 s tạm** (`TablePolicy.SeatInsertMayCommitFor`): kho nêu con số thật thì đổi đúng một hằng.
11. (thêm ở P6.4b) **Bộ ghi sổ ghế gọi gì của kho, và mong gì**: `EndSeatAsync(mã dòng)`, `CloseTableAsync(bàn)`, `RecordReportAsync(dòng báo)` — **ít nhất một lần**, cùng một lời gọi lặp lại tới khi nhận `Done`; mọi câu trả lời khác `Done` là "chưa trả lời" và được gửi lại. Một **ngoại lệ** (hợp đồng nói kho không ném) thì làm vòng của bộ ghi **chết**: một dòng Error, và host phải dừng (P6.6). Vậy cả ba phải **vô hại khi lặp** theo thứ nó nêu (dòng báo có thể thành hai dòng — chấp nhận, hoặc kho tự khử trùng). Phép tìm gọi `ReadStandingAsync(người)` rồi, nếu cần, `EndSeatAsync(mã dòng đọc được)`. Một bàn được đóng **sau** các ghế của nó, nhưng **dòng ghế của người khác có thể tới sau `CloseTableAsync` của bàn đó** (một phép tìm kết thúc dòng rác ở bàn đã đóng): `EndSeatAsync` không được đòi bàn còn mở.
12. (thêm ở P6.4b) **Không lời gọi sổ ghế nào nằm trên đường của một ván** — kiểm ở mức khung bằng 20 s sổ ghế không trả lời (V35); kho thật nên giữ đúng điều đó ở cửa DB: các lời gọi của bộ ghi **không** được xếp chung giấy phép với giữ / quyết toán theo cách làm một ván chờ chúng.

**P6.3a — chín điều người viết CỔNG đọc trước** (`docs/soat/p6/rf2-core.md`, "What the gateway's author must be told"):

1. **`SinceLastPing` là của SOCKET, không của watch**: một dấu thời gian mỗi socket, vòng ĐỌC ghi khi một khung loại 7 **TỚI** (không phải lúc pong được xếp hàng hay gửi; không đứng sau ngân sách hay hàng việc), mọi watch của socket đó đọc chung. "Lúc mở" = lúc WebSocket được nhận — không phải lúc tạo watch (mỗi JoinRoom tạo watch mới: trang ẩn trả lời `202` sẽ "sống" 12 s mỗi lần), không phải lúc `LogIn` được trả lời.
2. **Watch trả lời cho socket của nó từ lúc được TẠO**, trước khi socket nhận lần gắn: bàn gắn trước và hỏi ngay ở thư kế (lúc trao quyền chủ bàn, lúc nhận `cmd 5`). Trả `MaxValue` tới lúc nhận gắn ⇒ ghế vừa vào lại thành "không còn người đứng sau".
3. **Không kết thúc, không huỷ, không đóng một lần gắn vì nó im.** Bàn quyết trên con số (lead đã bác lối "cổng kết thúc lần gắn im": socket để mở mà không gắn thì nước đi của người chơi bị bỏ mà họ không biết).
4. **Watch đã từ chối một khung (tụt lại) là chết cả với `SinceLastPing`**, trước khi socket của nó đóng xong (`Tell` kể bốn kiểu chết, lời của `SinceLastPing` kể ba).
5. **Trả lời ping từ vòng ĐỌC**: ping kế của client là 5 s sau PONG — mỗi giây pong nằm chờ là một giây cộng vào khoảng bàn đo.
6. **`IsSeatedAt` được hỏi đúng lúc khung được xử lý, không đệm**: nó sai ngay khi ghế bị lấy đi hay đã rời giữa ván (FC-4, FC-9) — đó là thứ giữ 1012 khỏi một lần đổi cảnh.
7. **`Detached` một lần cho mỗi lần gắn, kể cả lần gắn bàn đã tự bỏ** (khung bị từ chối, đua với `Seal`): bàn bỏ qua lần gắn nó không giữ.
8. **Mở bàn khởi động vòng của nó trên ngữ cảnh của người gọi** (`TableDirectory.RunAsync` `await` ở chỗ trước kia là `Task.Run`): `Open` được gọi không có `SynchronizationContext`, bộ lập lịch mặc định — như vòng VIỆC của socket hôm nay.
9. (thêm từ lô này) **`Seal` trên một watch đã ĐẦY 64 khung**: lời của mối nối chưa nói; watch giả nhận khung cuối. Cổng quyết và ghi vào lời của `ISeatWatch.Seal`.
10. (thêm ở P6.4b) **Bảng lệnh phòng của mọi game nay có `102` và `106`**, loại **bỏ được** (`QueueClass.Droppable`), ngân sách `table.chat` (3 liền, 1 / 2 s) và `table.report` (2 liền, 1 / 5 s), theo người. Khung vượt ngân sách: bỏ và đếm, không nợ câu trả lời nào.
11. (thêm ở P6.4b) **`SinceLastPing` nay được đọc cho MỌI ghế đang gắn của một bàn đang chờ, ở cuối mỗi lượt của bàn và mỗi 12 s** — không chỉ lúc chia. Nó phải là một lần đọc rẻ, không khoá, không chờ. Và nó nay **quyết định ghế**: một watch trả lời "quá 12 s" suốt 30 s thì ghế của nó bị gỡ (điều 1 và 2 ở trên sai là người chơi mất ghế, không chỉ mất một ván).
12. (thêm ở P6.4b) **Ghế im bị gỡ bằng `Seal` với khung `[4,true,…,"Bạn đã rời bàn vì không hoạt động."]`** tới một socket **còn mở** (tab ẩn): cổng gửi khung đó như mọi khung rời bàn — sau quãng im lặng nếu có — rồi bỏ các lệnh socket ấy còn gửi (§5.9). Không đóng socket vì nó im (điều 3).

**Chia người:** (A) P6.2a → P6.2b — đường tiền, **mỗi lúc một người viết**; mọi thay đổi về sau chạm `CardTableStore` hay lược đồ cũng
qua người đó · (B) P6.3a → P6.3b — cổng · (C) P6.4a → P6.4b — khung, toàn tệp mới · (D) P6.0b → P6.5a → P6.5b — hợp đồng và
TLMN · (E) P6.0a → harness của P6.L → P6.7 → P6.8 — phép thử client, e2e, bộ sinh tải. P6.L là điểm hẹn của bốn luồng đầu; chỉ
agent chính gộp. Phần `deploy/` của P6.6 do người giữ VPS làm.

**Bắt đầu được ngay khi bản này được duyệt, không chờ nhánh P5 nào:** P6.0, P6.2a, P6.3a, P6.4a,
phần thuần của P6.5a.

---

## 10. Rủi ro

(R10, R13, R15, R16 của bản trước nay là quyết định đã ghi ở §4.2 và §12 — số của các rủi ro còn lại giữ nguyên.)

| # | Rủi ro | Cách chặn |
|---|---|---|
| P6-R1 | Thiết kế dựa trên **mã client đọc được**; không có bản bắt gói Sunwin nào (U1–U12) | Chín phép thử client đã chạy **trước** mọi luồng (§9): ba chỗ khác điều mong đợi đã sửa tại chỗ; còn S6 (Caddy, staging). `node e2e/probes/run.mjs` giữ chúng về sau — bản client mới làm đổi hành vi thì báo `CHANGED`; V12 / V14 / V22 / V38 giữ phần còn lại. Giới hạn đã biết: chỉ Chromium, tab "ẩn" là sự kiện do phép thử bắn, mọi con số là sàn |
| P6-R2 | Tải lại trang giữa ván: khung tới trong lúc đổi cảnh bị bỏ (F21) | im lặng 600 ms sau ảnh chụp (S2: khe 0,27–0,39 s), cộng vào hạn lượt (§5.11); đột biến của V12, V39; vá 6.1 là lời giải gốc |
| P6-R3 | `house_rake` thành dòng nóng, và kéo Tài Xỉu chờ theo qua ví chính của người vừa ngồi bàn vừa cược | **M1 ở P6.2**, luật quyết định viết trước; lối thoát "phế chờ gom" quyết trước khi migration gộp; M4 ở tải thật |
| P6-R4 | Host chết huỷ hàng nghìn ván một lúc; và host chết là "thoát thua miễn phí" | câu 3 của chủ dự án; `tables.rounds{voided}` có cảnh báo; mọi lỗi làm chết host được xử như lỗi đường tiền; V31 chứng minh người chơi không tự gây được; lối sang (b) đã chừa (§4.3) |
| P6-R5 | Hành vi Caddy chưa kiểm: upstream tĩnh theo slot, `lb_policy first`, tên container đã dừng | S6 ở P6.0 trên staging, có đột biến (V21) |
| P6-R6 | Ván dài bất thường vượt trần nghỉ dần ⇒ bị huỷ khi triển khai | trần là con số lead đặt (10 phút, báo chủ dự án); `tables.round.duration` cho biết đuôi thật |
| P6-R7 | Outbox → `player.balance` → `310` ở ~100 giao dịch/s chưa từng đo | đo ở P6.8; `worker` đã gộp theo tải; số dư ở ghế không phụ thuộc đường này |
| P6-R8 | Người bật "Tự Động Sẵn Sàng", vẫn còn kết nối, rồi bỏ máy bị chia bài và thua cóng | cả ván do máy đánh ⇒ rời bàn sau ván: tối đa **một** ván bị tính (~31 lần cược trung bình — câu 2). Ghế **mất kết nối** thì không được chia (§5.10) |
| P6-R9 | Host chết giữa `COMMIT` quyết toán và `252`: tiền đã đi, không ai thấy màn kết quả | hiếm; khôi phục ghi thông báo "bàn đã đóng, kết quả ván vừa rồi đã được ghi nhận"; số dư đúng ngay lần nối lại |
| P6-R11 | Sáu game `Alone*` có cách bắt đầu ván khác (`204`, đếm ngược, `698`) và khung `202` chưa trinh sát; ba game cần mô hình tiền thứ hai | §5.1 nói rõ game nào dùng lại được gì; trinh sát là việc đầu của từng game; P6 không hứa gì hơn |
| P6-R12 | Bài kiểm đi đường tắt (gọi thẳng, URL nội bộ) rồi kết luận cho đường người chơi đi — hệ cũ dính bốn lần một ngày | V12 bấm từ biểu tượng sảnh, trên URL công khai của stack, bằng nút thật; P6.L làm điều đó sớm |
| P6-R14 | `main` còn đang chuyển động (hai lần gộp trong lúc bản này được sửa); ba nhánh P5 chưa gộp ⇒ xung đột ở `LedgerReconciler`, `get-bid`, `e2e/stub/server.mjs` | §2.3 và §9 nêu bước nào chờ nhánh nào; mỗi luồng cắt nhánh từ `main` mới nhất và ghi commit gốc vào NHAT-KY |
| P6-R17 | **Câu giờ để ván vượt trần nghỉ dần:** ba ghế thông đồng ở bàn 4, mỗi lượt để gần hết 20 s, đúng lúc đang triển khai (họ biết nhờ một tài khoản ngồi chờ ở bàn khác nhận câu "máy chủ vừa được nâng cấp") ⇒ ván của người thứ tư bị huỷ | hẹp và chỉ là xu ảo: ghi nhận. `tables.rounds{voided reason=2}` có cảnh báo, kèm danh sách bàn; trước khi xu có giá trị: xét lại (không báo lý do đóng bàn cho bàn đang chờ; hoặc không huỷ ván quá trần mà chỉ kéo dài) |
| P6-R18 | **TLMN là đường đầu tiên chuyển xu giữa hai tài khoản** (ngoài nó `backend/src` không có lệnh chuyển nào — chỉ có của harness, `HarnessTransfer.cs:69-73` [KIỂM v2]): hai tài khoản ở một bàn 2 ghế chuyển tới 100 lần cược mỗi ván với giá 2%; xu tặng lúc đăng ký gom được về một tài khoản | câu 9 của chủ dự án (đề xuất: chấp nhận với xu ảo, ghi dòng tiền theo cặp); `card_round_seat` cho dòng tiền theo cặp; ip và thiết bị được chép vào dòng ghế lúc giữ vì dòng `identity.login` bị dọn sau (`IdentityHousekeeping.cs:68-77`) |
| P6-R19 | Trong ~11 phút nghỉ dần, **mã cũ còn lái Tài Xỉu và phục vụ sảnh** | quy ước "mở rộng trước, dùng sau" qua hai lần triển khai; `--retire-now` cho sửa gấp; việc sau P6: trao quyền lái Tài Xỉu ngay lúc đổi slot |
| P6-R20 | Socket nửa-mở: "đang gắn" chậm hơn thực tế tới 40 s ⇒ một ghế vừa mất mạng vẫn có thể được chia trong khe đó | luật "còn sống": ping (khung loại 7) trong 12 s gần nhất — S2: tab hiện ping 5 s một lần, tab ẩn không ping (§5.10); lối để bàn biết ping còn chờ lead (§12) — chưa có thì khe còn đó, một ván, ~31 lần cược |
| P6-R21 | Giao thức không có số thứ tự lượt: một `253` gửi cho vòng trước có thể được áp khi lượt quay lại ghế đó | khe rất hẹp ở TLMN (lệnh phải nằm trên đường qua trọn một vòng); ghi nhận cho Liêng / Poker, nơi hệ cũ đã phải dùng hai lớp khoá |
| P6-R22 | Nhịp tim chậm vì thread pool nghẽn (cụm kiểu V16) ⇒ slot bị rào nhầm sau 75 s | kết nối riêng + `tables.heartbeat.lag` có cảnh báo (M2); rào nhầm không làm sai tiền |

---

## 11. Những chỗ khác với kế hoạch và quy tắc

### 11.1 Tiêu chí "không chạm sổ cái / định danh / cổng" — nói cho đúng

- **Cổng PHẢI sửa, một lần, cho khung** (P6.3): loại khung 3 / 4 / 5; gắn socket–ghế; hàng khung theo lần gắn và phép so người
  nhận; bảng lệnh theo phòng; luật trả lời trên đường của slot; `lr` và thông báo trong `LogIn`; bốn đường socket mới. Không cách
  nào tránh: hôm nay ba loại khung đó bị bỏ qua.
- **Sổ cái thêm dữ liệu tham chiếu, một lần** (P6.2): loại giao dịch `table_hold`, hằng `LedgerReferenceKind.TableRound`, và —
  **chỉ nếu M1 đòi** — một loại tài khoản "phế chờ gom". Không dòng logic nào của `PostgresLedger` hay của các trigger sổ thay đổi;
  V002 đã ghi sẵn "thêm một loại là một thay đổi dữ liệu trong migration mới".
- **Định danh không đổi.** `get-bid` (thuộc `ClientConfig`) thêm `servers[]`. Dòng ghế chép ip và thiết bị từ `identity.login`
  bằng một lần đọc trong giao dịch giữ.
- **Bước cắm game (P6.5) thì đúng nguyên văn tiêu chí:** không tệp nào của sổ cái, định danh hay cổng đổi — V26 kiểm bằng test
  kiến trúc và băm của danh sách đường dẫn được bảo vệ giữa nhãn `p6-framework` và commit cuối của P6.5. Game kế tiếp cùng mô hình
  tiền (Sâm) phải qua đúng phép kiểm đó; game của mô hình tiền khác thì không thể — §5.1 nói vì sao.

### 11.2 Rút gì từ game #1 vào khung — và không rút gì

Tài Xỉu và bàn bài khác hình dạng tới mức phần "ván" của nó không dùng lại được: `RoundDriver` + `game.lease`, `BetWriter`,
`TaiXiuNarrator` + `WakePump`, `game.round` **ở lại với Tài Xỉu**. Thứ dùng chung, nay có người dùng thứ hai:
- `PostgresLedger.PostWithinLockedAsync` (nguyên trạng) · `LedgerReconciler` (thêm phép) · `BackgroundLoops` · `RetryJitter` ·
  `LogThrottle` · `DatabaseWork` · `IDrainParticipant` · `PlayerBudgets` · mẫu lệnh một-lần của `worker` ·
  các module khung và luật-độc-lập của e2e · phán quyết của bộ sinh tải.
- **Không dùng lại `IZoneWatch`:** hợp đồng của nó là luồng công khai theo plugin, tụt lại thì thay bằng ảnh chụp. Bàn bài cần
  thứ khác — hàng khung theo **lần gắn**, có người nhận, chết cùng lần gắn, có quãng im lặng, tụt lại thì đóng socket ⇒ `SeatWatch`
  là một lớp riêng, đi qua cùng cơ chế "việc của server trong vòng VIỆC".
- **Công tắc "không chia ván mới" là thứ dùng chung thứ hai với game #1** (§2.3, §5.16): `game.game_switch` và lệnh
  `worker game-switch`; khung chỉ đọc.

### 11.3 Khác với `KE-HOACH-NEN-TANG.md` (sửa KE-HOACH sau khi duyệt)

- **§3.5 "Game bài chốt-cuối-ván (không ký quỹ) … thiếu thì thu tối đa có, người thắng nhận theo tỉ lệ":** thay bằng giữ
  `MaximumLoss` lúc chia (chủ dự án chốt 2026-10-09). Không còn "thiếu".
- **§3.5 "`SIGTERM` ⇒ cho ván dở chạy hết trong hạn (vd. 90 giây)":** ván bài không chạy hết trong 75 s ⇒ thêm bước **nghỉ dần
  trước `SIGTERM`** (phút, có trần). `SIGTERM` tới khi còn ván thì vẫn đúng CLAUDE.md §8: huỷ-hoàn rồi mới thoát.
- **§3.4 "Actor gọi sổ cái và chờ kết quả ngay trong lượt":** giữ nguyên — và giới hạn ở hai chỗ (giữ, quyết toán).
- **§6 P6, dòng kiểm "mọi khung gửi người khác chỉ chứa `−1` ở vị trí đó":** client TLMN không dùng `−1`; tay đối thủ là con số
  (F6). Phép kiểm thành V1: không khung nào phụ thuộc vào một lá mà người nhận không được xem.
- **§6 P6 "game sau lắp vào không chạm sổ cái":** đúng cho game cùng mô hình tiền giữ-theo-ván; Liêng / Poker / Xì Tố cần mô hình
  mua chip vào — một pha có thiết kế tiền riêng (§5.1).
- **§4 (cấu trúc solution) `Games.Abstractions`, `Games.Cards`:** không tạo project mới; khung nằm trong ba project có sẵn theo
  thư mục, như P5 đã đặt Tài Xỉu.

### 11.4 Khác với `THIET-KE-P4.md` và `THIET-KE-P5.md`

- **P4 §4.7.2 "SIGTERM màu cũ ngay khi màu mới khoẻ":** thành "đổi slot phục vụ, chờ màu cũ nghỉ xong, rồi SIGTERM". Hai màu
  sống chung tới ~11 phút thay vì ~1,5 phút; kịch bản đọc trạng thái từ DB thay vì từ tệp; triển khai giữ luôn khoá của sao lưu.
- **P4 §4.1 "Sessions: mọi thay đổi phiên chạy trong vòng VIỆC":** giữ. Thêm: JoinRoom / LeaveRoom làm vòng VIỆC của socket đó
  chờ actor của bàn tối đa 5 s và chờ câu lệnh sổ ghế (như `LogIn` chờ DB).
- **P4 §4.8 ngân sách kết nối:** `gamehost` thêm một kết nối riêng cho nhịp tim (ngoài bể) và một cửa DB 6 giấy phép cho bàn; hai
  màu cùng chạy: 164 / 180.
- **P5 §4.9 "không bao giờ đóng socket vì tụt lại":** ở bàn bài, ghế tụt lại, lần vào lại quá hạn và lệnh từ socket không gắn
  đều **đóng socket** — đường nối lại là đường đồng bộ duy nhất đã chứng minh của client này.
- **Luật nền "mọi quyết định giờ theo đồng hồ DB":** đồng hồ lượt là ngoại lệ có lý do (§4.2).
- **Quy tắc 19 ở P6 được giữ theo nghĩa đen**: `250` sau `COMMIT` của giữ, `252` sau `COMMIT` của quyết toán, không khung nào báo
  tiền trước khi tiền đi; và không câu chữ nào nói "đã hoàn" khi chưa có giao dịch hoàn nào `COMMIT`.

---

## 12. Quyết định

### Chủ dự án chốt — mười câu

Câu chữ đầy đủ, bằng lời thường và có ví dụ ở bàn 1.000, nằm ở `cau-hoi-chu-du-an.md`. Mọi điều khác hoặc là lựa chọn kỹ
thuật, hoặc là điều người chơi thấy mà lead đã quyết theo chỉ thị 2026-10-05 và **báo** ở bảng kế.

| Câu | Hỏi gì | Đề xuất | Chọn khác thì thiết kế đổi gì | Ở |
|---|---|---|---|---|
| 1 | Chặt heo / chặt hàng có tiền không — **ĐÃ CHỐT 2026-10-10: "chặt nào tính chặt đó"** (nguyên văn ở đầu bản này) | Mỗi cú chặt một hoá đơn riêng, không xoá, không hoàn; trả trong quyết toán cuối ván; `251.fP.mX` ở khung của cú chặt. Đi cùng, **mặc định của lead, chủ dự án chưa phản đối**: (i) **bảng giá** = danh sách "thối" của bảng luật — heo đen 3 lá, heo đỏ 6, đôi heo = hai con của nó, ba đôi thông 6, tứ quý 10, tứ đôi thông 10; (ii) **không phế trên tiền chặt** | Hình dạng trên dây và ba mối nối không đổi (đã đóng từ P6.0b / P6.0c). Đổi bảng giá: một bảng hằng ở một chỗ, và chứng minh lại "≤ 100 lần cược". Có phế trên tiền chặt: đổi gốc tính phế, và "+N" trên bàn thành số trước phế | §5.6; `tien-chat.md` §4.1; HOP-DONG §9.3 |
| 2 | Người vắng mặt giữa ván mất bao nhiêu (máy đánh hộ thế nào) | Giữ nước đơn giản (bỏ lượt / lá nhỏ nhất); nói rõ giá trong trang trợ giúp | "Máy đánh có nghề": chờ não bot P7. "Người vắng không bị tính cóng / thối": đổi luật tiền và tạo lợi cho việc tự rút dây — không đề xuất | §5.10 |
| 3 | Máy chủ chết giữa ván; nâng cấp quá 10 phút | Huỷ ván, hoàn đủ | "Chơi tiếp sau khi nối lại" = phương án (b) của §4.3: mỗi nước ghi DB, một bước lộ trình và một mảng soát riêng | §4.3, §5.16 |
| 4 | 14 mặc định ở chỗ bảng luật im lặng (bảng G1–G14 dưới) | Nhận cả gói | Mỗi điểm đổi ở một chỗ và có test riêng, nhưng phải chứng minh lại hoá đơn tối đa — tức là con số tiền giữ | bảng dưới |
| 5 | Sau ván không còn đủ 100 lần cược | Rời bàn khi màn kết quả hết, kèm câu lý do | "Ngồi lại xem": thêm một trạng thái ghế; "tự xuống bàn thấp hơn": thêm vào ghép bàn | §5.10 |
| 6 | Bộ luật ngồi im (15 s chủ bàn · 60 s chưa sẵn sàng · 30 s mất kết nối lúc chờ · một ván toàn máy đánh · 15 phút ngồi một mình) | Như đề xuất | Con số là cấu hình; bỏ hẳn một luật là bỏ một dòng của bảng §5.10 | §5.10 |
| 7 | "Báo quây" hứa thưởng mà server không trả | **Vá câu chữ** của client, bỏ lời hứa | Giữ nguyên: không làm gì. Ẩn nút: một vá client khác. Thưởng thật: một thiết kế tiền | §6 |
| 8 | Mức cược được phục vụ | Cả 15 ô | Giới hạn: một danh sách cấu hình, ô ngoài danh sách trả câu c | §5.8 |
| 9 | Xu chuyển được giữa hai tài khoản bằng cách cố ý thua (giá 2%) | Chấp nhận với xu ảo; ghi dòng tiền theo cặp | Hạn chế (tuổi tài khoản, trần theo cặp): thêm luật ở `313` và ở lần giữ | P6-R18 |
| 10 | Trang trợ giúp và ảnh luật | Agent soạn theo luật thật của máy chủ, chủ dự án duyệt chữ; ảnh luật giữ nguyên. Trang phải có: giá của việc vắng mặt (câu 2); tiền chặt và bảng giá (câu 1); điều người chơi thấy khi máy chủ sự cố — bàn đứng như đang chơi nhưng bấm không ăn, rồi bàn trắng, rồi danh sách bàn và câu huỷ ván (§5.8) | Sửa ảnh luật: vá client 6.3 | §6 |

**Luật — 14 mặc định ở chỗ bảng luật im lặng** (đã cài ở P6.1; câu 4):

| # | Điểm | Đề xuất (đã cài) | Phương án khác | Hệ quả của đề xuất |
|---|---|---|---|---|
| G1 | Heo còn trên tay | vừa tính là một lá, vừa bị phạt | chỉ phạt | heo đỏ còn lại tốn 1 + 6 lần cược |
| G2 | Đút 3 bích | gấp đôi **số lá**, không gấp đôi tiền phạt | gấp đôi cả hoá đơn | hoá đơn tối đa giữ ở 100 lần cược |
| G3 | "Hàng" trên tay người thua | chia bài thành các bộ sao cho phạt **nhiều nhất**, mỗi lá thuộc một bộ | chỉ tính bộ dài nhất | người thua không "giấu" được hàng |
| G4 | Tứ quý heo trên tay | phạt 4 con heo (18 lá) **và** một tứ quý (10 lá) | chỉ phạt heo | tay bài đắt nhất có thể |
| G5 | Cóng | 26 lá **thay** cho 13 lá đang cầm | 26 cộng thêm 13 | đúng chữ "phạt 26 lá" |
| G6 | Cóng + bị đút 3 bích | 26 thành 52 | không chồng | trường hợp tạo nên con số 100 |
| G7 | Ăn trắng | mỗi người thua 26 lá, không kiểm heo / hàng | kiểm bài như cóng | ván ăn trắng có giá cố định |
| G8 | Trần hoá đơn | không trần; giữ 100 lần cược lúc chia (đã chốt 2026-10-09) | — | muốn ngồi bàn mức b cần 100 × b |
| G9 | Hai người cùng ăn trắng | kiểu đứng trước trong danh sách thắng; cùng kiểu thì người đi trước thắng | so độ lớn; hoà | luôn có đúng một người thắng |
| G10 | Thứ tự danh sách "ván khác" | tứ quý heo, sáu đôi thông, năm đôi thông, sáu đôi, sảnh rồng, đồng chất | thứ tự khác | chỉ để gọi tên khi một tay khớp nhiều kiểu |
| G11 | "Ván khởi đầu" là ván nào | **ván đầu tiên của một bàn** kể từ khi bàn được mở | ván đầu của mỗi người ở bàn; không phân biệt | tứ quý 3 và ba đôi thông có 3♠ chỉ ăn trắng ở ván đầu của bàn |
| G12 | Sáu đôi | tứ quý tính là hai đôi | phải sáu hạng khác nhau | dễ ăn trắng hơn một chút |
| G13 | Ba đôi thông có 3♠ | đôi 3-4-5, 3♠ nằm trong đôi 3 | ba đôi thông bất kỳ + có 3♠ | đúng cách đọc hẹp của bảng luật |
| G14 | Ba mã client biết mà bảng luật không có (hai tứ quý; tứ đôi thông có 3♠; sảnh rồng đồng hoa) | không có luật | thêm từng kiểu | người chơi không bao giờ thấy ba băng-rôn đó |

### Lead đã quyết — người chơi sẽ thấy (báo chủ dự án, không hỏi)

| # | Quyết định | Người chơi thấy |
|---|---|---|
| L1 | Sẵn sàng thuộc về kết nối đang sống: **ghế không có ai phía sau không bao giờ được chia** | rớt mạng lúc đang chờ rồi quay lại thì phải sẵn sàng lại; không ai bị trừ tiền cho một ván mà lúc chia mình không có mặt |
| L2 | Máy đánh hộ ghế vắng bằng nước đơn giản nhất; lượt của ghế vắng chạy đủ 20 s; không có dấu hiệu công khai nào | bàn có người vắng thì chậm hơn; không ai biết ghế nào do máy đánh (giá của việc vắng mặt là câu 2) |
| L3 | Khi nâng cấp: ván dở chơi hết trên bản cũ, tối đa 10 phút; rồi bàn đóng với câu "máy chủ vừa được nâng cấp"; ván quá 10 phút bị huỷ và hoàn đủ | mỗi lần nâng cấp, người đang ngồi bàn chọn bàn lại một lần |
| L4 | DB sập giữa ván: ván đang chơi vẫn chơi; ván vừa hết đứng ở nước cuối tới khi DB về. Không huỷ ván nào vì DB sập | có thể đứng hình; không ai mất gì |
| L5 | Con số ở ghế là tổng tiền của người đó, gồm phần đang giữ cho ván | số ở ghế không nhảy lúc chia; số dư ở góc màn hình (khả dụng) thấp hơn 100 lần cược trong lúc ván chạy; khả dụng dưới 20.000 thì ván đó không chat được |
| L6 | Màn kết quả dài 5 giây | cũng là quãng nghỉ ngắn nhất giữa hai ván |
| L7 | Mức tiền tối thiểu chỉ được báo khi bị từ chối, bằng một câu nêu rõ con số | client không có chỗ hiện nó trên ô mức cược |
| L8 | Hai cửa sổ: cửa sổ đang được dùng điều khiển ghế. Mở sảnh ở cửa sổ khác trong lúc đang có ghế thì cửa sổ đó **tự vào bàn** | không xem sảnh song song với một ván được; bấm gì ở cửa sổ cũ thì nó giành lại ghế |
| L9 | Bấm ô mức cược: ưu tiên bàn đang chờ người; rồi bàn đang chơi còn ghế (ngồi xem tới ván sau); cuối cùng mới mở bàn mới | có thể phải xem hết một ván rồi mới được chia |
| L10 | "Tạo bàn" mở một bàn công khai; gõ mật khẩu thì báo chưa hỗ trợ. Bản đầu chưa có: bàn mật khẩu, vào bàn theo số, mời chơi | bấm ghế trống thấy "Không có người ở sảnh chờ!" |
| L11 | Chat trong bàn: tối đa 150 ký tự, 3 tin liền rồi 1 tin mỗi 2 giây; chưa lọc từ (P8) | — |
| L12 | Máy chủ giữ bàn chết: trong lúc chờ **bàn đứng như đang chơi nhưng bấm không ăn**; rồi bàn trắng một hai giây, danh sách bàn và một câu báo — khoảng 10 giây khi khôi phục mất 8 giây (đường của slot giữ `LogIn` chờ, tối đa 20 s; lead chốt 2026-10-10 theo S7); ván huỷ thì tiền về đủ | (phương án khác là câu 3); trang trợ giúp nói điều này |
| L13 | Sau ván, ai phải rời bàn (thiếu tiền, không thao tác cả ván) thì rời khi màn kết quả hết và thấy câu lý do ở danh sách bàn | — |
| L14 | Một nước đi lỗi hay một lỗi của máy chủ ở một bàn không bao giờ huỷ ván của bàn khác; nước đi của người chơi không huỷ được ván của chính bàn đó | người gửi thấy "hệ thống đang bận", ván chơi tiếp |
| L15 | Game mới lên máy chủ ở trạng thái **đóng**; người vận hành mở bằng một lệnh | trước khi mở: bấm ô nhận câu "game đang tạm dừng để bảo trì" |
| L16 | Tài khoản còn một khoản "tiền bàn" chưa được xử lý thì không ngồi bàn được, kèm câu báo, tới khi vận hành xử | hiếm — đó là dấu hiệu của một lỗi, không phải chuyện thường |
| L17 | Ghế chỉ được chia khi kết nối của nó còn **ping trong 12 giây**; bấm SẴN SÀNG giữa ván từ ghế ngồi xem được nhận cho ván sau | tab bị ẩn không bị chia ván mới — không ai mất tiền cho một ván mình không nhìn; người ngồi xem bấm SẴN SÀNG lúc nào cũng được |
| L18 | Chủ bàn cũ (bị chuyển quyền vì ngồi im) còn thấy nút BẮT ĐẦU tới khi có bản client vá 6.4; máy chủ không gửi gì thêm cho ca đó | bấm ra một câu hỏi; đồng ý thì chỉ là "sẵn sàng" |
| L19 | Tiền chặt: bảng giá theo danh sách "thối" của bảng luật; không phế trên tiền chặt (mặc định của lead, chủ dự án chưa phản đối) | "+N / −N" hiện lúc chặt là con số chung cuộc, thanh toán khi hết ván; ván bị huỷ thì không khoản chặt nào được trả |
| L20 | Danh sách bàn luôn quay về "Bàn Solo" sau mỗi lần rời bàn (hành vi gốc của client; vá 6.5 không bắt buộc cho bản đầu) | người chơi bàn 4 ghế chạm lại tab "Bàn 4/4" mỗi lần |
| L21 | **Giá chặt = tiền thối của đúng những lá đó, không ngoại lệ** ⇒ bốn con heo bị chặt tốn **28** lá (18 của bốn con heo + 10 của tứ quý), không phải 10 (lead, 2026-10-10, sau khi luật thuần được viết) | hiếm: bốn con heo chỉ bị chặt bởi tứ đôi thông; người bị chặt thấy "−28 lần cược" ở cú chặt đó |
| L22 | Luật "còn người đứng sau" áp cho **cả chủ bàn**, và hỏi lại khi tiền giữ đã vào: có ghế mất kết nối trong lúc đó thì **ván bị huỷ trước khi chia**, hoàn đủ, bàn chờ tiếp (lead, 2026-10-10, sau vòng soát lõi khung) | chủ bàn thấy "hệ thống đang bận" và nút BẮT ĐẦU hiện lại (nếu còn ghế sẵn sàng có mặt); mỗi ghế của lần giữ đọc câu z ở lần vào **sảnh** kế — câu nói về "một ván trước đó", đúng cả khi đọc sau nhiều ván đã chơi; không ai thấy lá bài nào của ván đó |
| L23 | Sau **mọi** lần bắt đầu bị từ chối mà bàn còn chờ, chủ bàn nhận lại dấu sẵn sàng của các ghế (S11: client thật đưa nút BẮT ĐẦU trở lại; không vá client) | bấm BẮT ĐẦU lúc game đang tạm dừng: đọc câu báo, nút vẫn còn đó, mở lại là bấm được |
| L24 | Ván mà máy chủ **không biết chắc** đã quyết toán hay chưa (một lời gọi sổ cái hỏng giữa chừng): bàn đóng với câu "đang được kiểm tra", **không** tự huỷ; một bộ gỡ ở `worker` hoàn tiền sau một khoảng chờ nếu ván chưa được trả, hoặc để yên nếu đã trả | hiếm (lỗi máy chủ): "Ván vừa rồi đang được kiểm tra…", rồi — nếu được hoàn — câu "đã hoàn" ở lần vào sảnh kế. Không bao giờ đọc "đã hoàn" cho một ván có thể đã được trả |
| L25 | Câu chữ lúc bàn đóng chỉ nói về tiền với **ghế của ván**: ghế chỉ ngồi xem, và bàn đóng khi không có ván, đọc câu của bàn (câu y) — không "đã hoàn", không "kết quả đã được ghi nhận" | người ngồi xem không còn đọc "tiền của bạn đã được hoàn" cho khoản tiền chưa từng bị giữ |
| L26 | **Ghế sẵn sàng mà im không làm kẹt bàn** (lead, 2026-10-10, sau vòng soát thứ hai): "sẵn sàng" chỉ được nhận từ trang còn ping; ghế đã sẵn sàng mà hết ping thì mất dấu ở lần bấm BẮT ĐẦU kế; quyền chủ bàn sang người **có mặt** | tab ẩn bật "Tự Động Sẵn Sàng" không còn hiện "sẵn sàng" mãi trên màn hình người khác; chủ bàn bấm BẮT ĐẦU một lần, đọc "Chưa có người chơi nào sẵn sàng.", rồi thấy đúng những ai sẽ được chia; chủ bàn bỏ máy thì người có mặt thành chủ bàn khi có ai đó làm gì ở bàn |
| L27 | Bấm ô mà đúng ghế được ghép còn một dòng cũ chưa dọn xong trong DB: máy chủ **thử bàn kế** thay vì trả "hệ thống bận" (FC2-1) | người chơi vào một bàn khác (có thể là bàn mới) thay vì đọc "bận" |
| L28 | **Ghế im ở bàn đang chờ = ghế vắng** (lead, 2026-10-10, P6.4b): tab ẩn mất dấu sẵn sàng ngay khi máy chủ thấy, và mất ghế 30 s sau, với một câu riêng (câu aa). Hai con số 30 s (mất kết nối / ẩn tab) tách riêng. Trong ván không đổi gì: máy đánh hộ, cuối ván mới xét | ẩn tab lúc bàn chờ khoảng 40–55 giây thì mất ghế; mở lại tab thấy "Bạn đã rời bàn vì không hoạt động." |
| L29 | Ghế **mất kết nối** 30 s lúc bàn chờ bị gỡ **không câu chữ, không thông báo** (lead, 2026-10-10) — một ca "không lời" **có chủ ý**: không socket nào để đọc, và không đồng nào bị giữ nên sổ giao dịch không có gì phải giải thích | lần sau vào sảnh, người đó chỉ thấy mình không còn ngồi bàn |
| L30 | Chat tới **mọi** ghế đang gắn, kể cả ghế chỉ ngồi xem, và ghế ngồi xem cũng gửi được (lead, 2026-10-10). Client chỉ vẽ `102` ở bàn 2 ghế hoặc khi ghế mình đã lộ danh tính — luật của client, không vá vòng quanh | — |
| L31 | Dòng chat không hiện được thành một dòng (xuống dòng, ký tự điều khiển, dấu chồng quá ba, ký tự đảo chiều chữ, toàn ký tự vô hình) bị **bỏ lặng lẽ** — cùng một luật với chat Tài Xỉu (P6.4b; khác câu "bỏ ký tự điều khiển" của bản thiết kế trước) | người gửi không thấy dòng của mình hiện lên; không câu báo |

### Câu chữ người chơi thấy (phụ lục — chủ dự án sửa thoải mái, trừ câu k)

| Mã | Khi nào | Câu chữ |
|---|---|---|
| a | bấm ô / vào bàn mà thiếu tiền | "Bạn cần tối thiểu {100 × mức cược} để vào bàn mức cược {mức cược}." |
| b | game đang đóng | "Game đang tạm dừng để bảo trì. Vui lòng quay lại sau." |
| c | mức cược hoặc cỡ bàn chưa mở | "Mức cược này chưa mở." |
| d | hệ thống bận, thao tác quá nhanh, một lệnh làm máy chủ lỗi | "Hệ thống đang bận, vui lòng thử lại." |
| e | đang có ghế ở bàn khác | "Bạn đang ngồi ở một bàn khác." |
| f | tạo bàn có mật khẩu | "Bàn có mật khẩu chưa được hỗ trợ." |
| g | chủ bàn bấm bắt đầu khi chưa ai sẵn sàng | "Chưa có người chơi nào sẵn sàng." |
| h | đánh khi chưa tới lượt | "Chưa tới lượt của bạn." |
| i | bài đánh sai luật hoặc không chặn được, thân lệnh sai | "Bài đánh không hợp lệ!" (đúng câu client dùng khi tự kiểm) |
| j | bỏ lượt khi đang được đánh tuỳ ý | "Bạn đang được đánh trước, hãy ra bài." |
| k | bấm rời giữa ván | "Bạn không thể rời phòng khi đang chơi" — **bất di bất dịch**: client so đúng chuỗi này |
| l | không đủ tiền cho ván sau | "Số dư không đủ cho ván tiếp theo ở mức cược này." |
| m | chưa sẵn sàng quá lâu | "Bạn đã rời bàn vì chưa sẵn sàng." |
| n | cả ván không thao tác | "Bạn đã rời bàn vì không thao tác trong ván vừa rồi." |
| o | bàn đóng khi nâng cấp | "Máy chủ vừa được nâng cấp. Mời bạn chọn bàn để chơi tiếp." |
| p | ván bị huỷ do sự cố (**chỉ** sau khi giao dịch hoàn đã `COMMIT`) | "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ." |
| q | ván bị huỷ vì quá hạn nâng cấp | "Ván đã bị huỷ để nâng cấp máy chủ. Tiền của bạn đã được hoàn lại đầy đủ." |
| r | ngồi một mình quá lâu | "Bàn đã đóng vì chưa có người chơi cùng." |
| s | trả lời "Báo quây" | "Cảm ơn bạn. Thông tin đã được ghi nhận để kiểm tra." |
| t | bàn đóng do sự cố mà ván vừa rồi **đã quyết toán** — chỉ tới ghế **của ván đó** | "Bàn đã đóng do sự cố máy chủ. Kết quả ván vừa rồi đã được ghi nhận. Mời bạn chọn bàn khác." |
| u | ván bị cách ly, **hoặc còn ngờ** (§5.2) — chỉ tới ghế của ván đó. **(sửa ở P6.4b, FM2-6 — chờ chủ dự án xem chữ)**: thêm "(nếu còn)" để câu **đúng dù ván kết thúc đường nào** — ván hoá ra đã quyết toán, hay lần giữ chưa từng áp, thì không còn gì bị giữ và không gì được hứa. Câu này **không bao giờ** có chữ "hoàn": nó được nói khi chưa lần huỷ nào `COMMIT` (phép kiểm "chỉ bốn câu của một lần huỷ đã `COMMIT` mới nói hoàn") | "Ván vừa rồi đang được kiểm tra. Khoản tiền giữ của ván (nếu còn) sẽ được xử lý sau khi kiểm tra xong." |
| v | tài khoản có khoản tiền bàn mà không ván nào của một bàn đang mở giữ. **(sửa ở P6.4b, FM2-6 — chờ chủ dự án xem chữ)**: thường là một ván **còn ngờ** mà bộ gỡ sẽ kết thúc trong khoảng chờ của nó ("thử lại"); hiếm hơn là khoản kẹt do lỗi ("liên hệ hỗ trợ" nếu kéo dài). Dòng log ở mỗi lần bấm ô lúc đó là Warning, không còn là Error | "Tài khoản của bạn có một khoản tiền bàn đang được xử lý. Vui lòng thử lại sau ít phút; nếu vẫn chưa vào được bàn, hãy liên hệ hỗ trợ." |
| w | bàn đã không còn — **chỉ là câu thông báo**: một lần vào lại bằng `rid` thật không bao giờ nhận `[3,false]` (§5.9) | "Bàn đã đóng." |
| x | người vận hành đóng bàn | "Bàn đã được đóng để bảo trì. Tiền của bạn đã được hoàn lại đầy đủ." (không có ván đang dở, hoặc ghế chỉ ngồi xem: bỏ câu thứ hai) |
| y | **(mới — chờ chủ dự án xem chữ)** bàn đóng do sự cố khi không có ván nào, hoặc tới ghế chỉ ngồi xem ván | "Bàn đã đóng do sự cố máy chủ. Mời bạn chọn bàn khác." |
| z | **(mới — chờ chủ dự án xem chữ; viết lại sau vòng soát thứ hai, FM2-1)** ván đã giữ tiền mà chưa chia thì bị huỷ vì một ghế mất kết nối — thông báo cho từng ghế của lần giữ đó (**chỉ** sau khi giao dịch hoàn đã `COMMIT`). Bàn còn sống tiếp, và thông báo được đọc ở lần vào **sảnh** kế — sau những ván người đó đã chơi thật: câu phải **đúng bất kể đọc lúc nào** | "Một ván trước đó chưa kịp chia bài đã được huỷ vì có người chơi mất kết nối. Khoản tiền giữ cho ván đó đã được hoàn lại đầy đủ." (~~"Ván vừa rồi chưa kịp chia thì đã được huỷ vì có người chơi mất kết nối. Tiền của bạn đã được hoàn lại đầy đủ."~~ — "ván vừa rồi" lúc đọc là ván người đó vừa chơi, có thể vừa thua) |
| aa | **(mới ở P6.4b — chờ chủ dự án xem chữ)** ghế **im** (socket còn gắn, hết ping — tab ẩn) ở bàn đang chờ, 30 s sau khi máy chủ thấy nó im | "Bạn đã rời bàn vì không hoạt động." |
| — | **(ca "không lời", có chủ ý — L29)** ghế **mất kết nối** 30 s ở bàn đang chờ | *(không câu nào: không khung, không thông báo — đừng thêm "cho đủ")* |

### Agent đã chọn (kỹ thuật — theo chỉ thị 2026-10-05)

| # | Lựa chọn | Lý do chính |
|---|---|---|
| T1 | Ván trong RAM của một host; tiền, sổ ghế, biên bản lúc kết ở DB (§4.3) | nước đi không chờ DB; lá úp không nằm ở DB; (b) còn mở |
| T2 | Mỗi bàn một actor, hai làn thư; một `TableClock` cho cả host, bắt lỗi theo từng bàn | hệ cũ: khoá chéo đứng cả sảnh; đồng hồ không được chết vì một client làm ngập |
| T3 | Actor chờ sổ cái ngay trong lượt ở giữ và quyết toán — và không chờ DB ở đâu khác | `252` chỉ đi sau `COMMIT`; ván không dừng theo sổ ghế |
| T4 | Tiền giữ ở `player_table_stack` của người chơi; loại giao dịch mới `table_hold` | không loại tài khoản mới, không dòng nóng; giữ tiền không phải cược |
| T5 | Một giao dịch giữ cho cả bàn, một giao dịch quyết toán cho cả ván; giữ trước, xáo sau | quy tắc 4; hoặc cả bàn vào ván, hoặc không ai bị trừ |
| T6 | Mã ván từ chuỗi DB, rút theo khối | khoá chống trùng không lặp sau khởi động (bẫy của hệ cũ) |
| T7 | Máy chủ bàn theo màu bằng `servers[]` + `sid` của client; ghép bàn trong host giữ bàn qua "số bể" | cơ chế có sẵn ở client; không có giữ chỗ xuyên tiến trình |
| T8 | Sổ ghế ở DB, hai chỉ mục duy nhất từng phần, **một** giao thức ghi (thêm: DB trước; bớt: bộ nhớ trước, ít nhất một lần; **một lần ngồi là một dòng** — kết thúc và dọn rác theo **mã dòng ghế**) | "một tài khoản một bàn" là ràng buộc; ba luồng việc không tự hiểu ba kiểu |
| T9 | Rào theo epoch, không theo thời gian; lần giữ có chốt cấu trúc (`FOR SHARE` dòng bàn, bên rào đóng bàn trước); `TableReaper` nhìn hai lần | bài học D-2 / D-3 của P5; `EXISTS` không phải hàng rào |
| T10 | Khôi phục xong rồi mới mở cửa bàn (`ready_at`); đường của slot giữ `LogIn` chờ tới lúc đó (tối đa 20 s, rồi mới đóng 1012) | bài học `DonChipKet`; không ai nhận câu trả lời trước khi tiền và thông báo của họ sẵn sàng |
| T11 | Ba loại lời; `RoundView` là kiểu duy nhất chở tay bài; `SeatWatch` theo lần gắn; so người nhận ở vòng VIỆC; lá không vào log | lá úp bằng cấu trúc tới tận chặng cuối; cùng kiểu cho bot P7 |
| T12 | Ghế tụt lại, lần vào lại quá hạn, lệnh từ socket không gắn của người có ghế ⇒ đóng socket đó | nối lại là đường đồng bộ duy nhất đã chứng minh của client |
| T13 | Server hành động ở 21 s với mọi ghế; im lặng 600 ms sau ảnh chụp (S2), phần còn lại cộng vào hạn lượt; khung gỡ ghế cũng đứng sau quãng đó | máy không đánh hộ khi thanh còn chạy; không có tín hiệu "ghế này vắng" |
| T14 | Biên bản ván (dấu nước máy đánh, `rules_version`) ghi trong giao dịch quyết toán; đối soát chơi lại dưới đúng phiên bản luật | bắt được "trả sai mà vẫn cân"; đổi luật không biến lịch sử thành "sai" |
| T15 | Vòng đời ván nằm trọn trong khung; interface đóng băng ở P6.0; vòng chơi là giá trị bất biến, toàn phần; game đồ chơi trước TLMN | hệ cũ: bốn bản chép vòng đời ván đã trôi lệch |
| T16 | Lệnh của người chơi không kết thúc được ván; lỗi trong lượt xử lệnh là thất bại của lệnh | "ngoại lệ ⇒ huỷ-hoàn" là lối thoát khỏi một ván đang thua |
| T17 | Ghế có ví bàn khác 0 không vào ván; phanh là "≥"; ván không huỷ được thì cách ly; ý định huỷ chỉ là mã ván | khoản kẹt không được đóng băng ghế khác hay khoá cửa cả host |
| T18 | `252` dựng từ dòng ghế đọc lại sau `COMMIT` | ghế mất đúng tiền giữ không có bút toán ví chính; `AlreadyApplied` không chạy lại công việc |
| T19 | `LeaveRoom` từ chối bằng đúng câu của client; server gỡ ghế bằng một khung `[4]` sau khi gỡ gắn; không `reason 3`, không `cmd 7` | F19, F33, F34, F37, F38 |
| T20 | Thông báo sau sự cố chỉ giao trên đường sảnh (`cmd 1`), dự phòng là `mgs` của lần bấm ô đầu | hai kênh client hiện đủ 2,5 s; kênh ở cảnh bàn bị lần đổi cảnh giết |
| T21 | Công tắc "không chia ván mới" là `game.game_switch` dùng chung với game #1, kiểm trong giao dịch giữ; năm lệnh `worker tables-*`; kịch bản triển khai đọc trạng thái từ DB | một cơ chế cho mọi game (lead, 2026-10-10); "người vận hành xem" không phải thiết kế |
| T22 | Nhịp tim trên kết nối riêng; cửa DB riêng cho bàn; sức chứa là phép đo đặt sớm (M1 ở P6.2) | bể 40 chỉ còn 8 chỗ; trần ~200/s của P1 đo trên giao dịch khác hình |
| T23 | Ván **còn ngờ** (một lời gọi tiền ném sau khi gửi, hoặc `Conflict`): bàn đóng và **không** huỷ; ván ở lại `playing` dưới bàn đã đóng; **bộ gỡ** ở `worker` huỷ-hoàn nó sau một khoảng chờ (§5.2) | bàn không thể biết ván đã được trả hay chưa: huỷ ngay là có thể huỷ một ván đã trả, hoặc trả "không có ván" cho một lần giữ sắp `COMMIT`; không gỡ thì tiền giữ nằm đó tới lần khởi động kế |
| T24 | Kết quả của một lời gọi sổ cái thành trạng thái của bàn **trước** mọi thứ còn ném được (kể cả bộ đo) | một lỗi tới sau `COMMIT` không được làm bàn quên rằng ván đã được trả |
| T25 | **Gốc tính phế do game NÓI và đi cùng quyết toán** (`Collected`); khung, kho và `CHECK` của bảng kiểm phế trên gốc đó; không ai suy gốc từ số ròng | với tiền chặt, số ròng không nói được gốc: ghế về nhất có thể âm |
| T26 | Sau một lần bắt đầu bị từ chối, chủ bàn nhận `cmd 1` rồi các `cmd 5` phát lại — luật phát lại sẵn có, không khung mới | client ẩn nút ngay ở cú chạm và chỉ xét lại nó khi một `cmd 5` của người khác tới (S11) |
| T27 | Luật "còn người đứng sau" hỏi ở bốn chỗ (nhận `cmd 5`, mỗi vòng của lần chia, lúc tiền đã giữ, lúc trao quyền chủ bàn), mỗi quyết định hỏi mỗi ghế **một** lần; ghế sẵn sàng bị thấy im thì mất dấu và cả bàn được kể lại | ghế sẵn sàng mà im là **bàn kẹt** (FC2-2); con số do luồng khác ghi, đọc hai lần có thể trái nhau (FC2-4) |
| T28 | Phép tìm dòng ghế "có thể đã có" đi theo **luật dọn rác** (`TableDirectory.HeldAs`), không bao giờ bị bỏ; chỗ đã có dòng mở ⇒ lần vào bàn thử bàn kế | khoá `(bàn, ghế, người)` không nói kết thúc dòng nào; một phép tìm bị bỏ để lại một dòng rác chặn cả bể (FC2-1) |
| T29 | Lời từ chối của lần giữ được **nhớ theo khoá** (lời hợp đồng + kho giả; kho thật là P6.2a) | lần thử đã bỏ trên một kết nối vẫn tới DB sau; bàn đã về chờ trên lời từ chối đó (FM2-3) |
| T30 | Ở mọi chỗ bàn đóng: trạng thái trước, đếm và log sau cùng và không ném ra ngoài (`Say`); vòng của một bàn chết ⇒ thư mục bàn giao dòng ghế và dòng bàn cho bộ ghi | một bộ đo ném không được làm việc đóng dừng nửa chừng với dòng bàn còn mở — trạng thái duy nhất bộ gỡ không thấy (FM2-2) |
| T31 | Chính sách ngồi im được áp ở **cuối mỗi lượt** của bàn đang chờ, cộng một nhịp riêng 12 s và một lượt nhìn hẹn đúng lúc quãng gần nhất tới hạn; mọi quãng đo **từ lúc bàn thấy** | bàn không có luồng nào khác ngoài vòng của nó; một trang im đi không gửi gì — không nhịp thì không ai biết. Nhịp 12 s = đúng cửa sổ "còn người đứng sau" |
| T32 | Bộ ghi sổ ghế: **một hàng, chặn ở đầu hàng** — câu lệnh không được trả lời giữ chân mọi việc giao sau; phép tìm đứng riêng | giữ thứ tự "ghế trước, bàn sau" mà không cần nhớ việc nào thuộc bàn nào; DB không trả lời câu này thì cũng không trả lời câu kế |
| T33 | Luật một dòng của chat là **của game #1, được trao cho khung** (`TableServices.ChatLine`, bắt buộc) — không chép lại, và khung không gọi tên game | một luật cho cả nền tảng; lõi khung không được biết game nào (phép kiểm cấu trúc đã bắt đúng lần đầu tôi gọi thẳng `TaiXiuChatCommand.Line`). Dời luật sang một lớp trung tính thì phải chạm tệp của Tài Xỉu — việc tồn nhỏ |
| T34 | "Báo quây" tính **theo ghế** (lần ngồi), không theo người | bàn không giữ gì về người đã rời; lũ là việc của ngân sách ở cổng |
| T35 | Số thứ tự số dư bàn đang hiện chỉ tiến **khi con số đổi** (FM2-7) | quyết toán không ghi bút toán nào lên ví chính của ghế mất đúng tiền giữ; đếm thừa một bậc làm tin số dư thật kế tiếp bị coi là cũ |
| T36 | `cmd 5` lặp lại của một ghế mà cả bàn đã thấy là sẵn sàng: dội cho **riêng người gửi** (lead, 2026-10-11, từ vòng soát cổng P6.3a) | một lệnh không đổi gì thì không kể gì cho người khác; 70 lệnh như vậy đã làm tràn hàng khung của chủ bàn |
| T37 | Luật dọn rác chỉ áp cho dòng của **epoch này**; dòng của epoch khác / slot khác → `RowHeld.NotOurs`, không ai ở đây kết thúc (lead, 2026-10-11, từ vòng soát cổng P6.3a) | epoch cũ là việc của lượt quét; epoch mới là ghế đang sống của host đã thay host này |

### Còn CHƯA quyết — và ai quyết

| Điều | Ai quyết | Bằng gì |
|---|---|---|
| Hai mặc định đi cùng câu 1 — **bảng giá chặt** và **không phế trên tiền chặt**: lead đã áp và đã báo, chủ dự án chưa phản đối, còn đổi được | chủ dự án | §5.6; `tien-chat.md` §5 điểm 2 và 3 |
| ~~Bàn biết một socket có ping hay không bằng lối nào~~ — **đã quyết** (lead, 2026-10-10): `ISeatWatch.SinceLastPing`, sửa đổi 2 của mối nối, điểm 6 | — | §5.1, §5.10 |
| ~~Ghế sẵn sàng mà im~~ — **đã quyết và đã cài** (lead, 2026-10-10; ba luật của §5.10). ~~Còn lại cho P6.4b: gỡ ghế im, đồng hồ cho chủ bàn im / chủ bàn không bắt đầu~~ — **đã cài ở P6.4b** (bốn trạng thái của §5.10 đã đóng; L28) | — | §5.10 |
| **Khoảng chờ của bộ gỡ ván còn ngờ** (dài hơn hạn câu lệnh của các lời gọi tiền, cộng một khoảng dư) | người viết đường tiền đề xuất, lead quyết (P6.2a, P6.6) | hạn câu lệnh của kho; §5.2 |
| Câu chữ chờ chủ dự án xem: **y**, **z** (z đã viết lại, câu cũ gạch bỏ); từ P6.4b thêm **aa** (mới), **u** và **v** (sửa) | chủ dự án xem chữ | `cau-hoi-chu-du-an.md` |
| **Việc tồn** (chỉ thị tiết chế của chủ dự án, 2026-10-10). Của vòng soát thứ hai, **còn**: FM2-4 (lượt của bộ gỡ trước `Conflict` của khoá huỷ: lời hợp đồng, kho giả, một dòng của bảng §5.2 — người viết kho đề xuất câu), FM2-5 (bốn đột biến còn sống), FM2-8 (các chỗ chờ theo thời gian thật ngoài chỗ đã sửa), FC2-8 (chế độ thứ hai của phép dội ngẫu nhiên), phép thử S12. **Đã làm ở P6.4b**: FM2-6, FM2-7, FC2-6. **P6.4b thêm**: (i) bàn toàn người treo máy để tab mở — quyền chủ bàn xoay mỗi 15 s, không tự đóng (§5.10; chủ dự án quyết có thêm luật không); (ii) `SeatInsertMayCommitFor` còn là con số tạm (kho nêu); (iii) dời luật một dòng của chat khỏi lớp của Tài Xỉu sang một lớp trung tính (nay khung nhận nó qua `TableServices.ChatLine`; **P6.6 phải trao nó** — ô bắt buộc — và `GameIsOpen`); (iv) "trang ẩn bị gỡ thấy câu aa khi mở lại tab" mới là suy ra từ mã client — một phép thử client khi có cổng; (v) khoản kẹt **thật** ở ví bàn (không phải ván còn ngờ) nay chỉ còn là các dòng Warning lặp lại ở lần bấm ô — muốn một Error cho ca kéo dài thì cần một mốc thời gian mà lần đọc `standing` chưa có | lead xếp vào bước nào làm | `rf2-money.md`, `rf2-core.md`; NHAT-KY của lô sửa thứ hai và của P6.4b |
| Có thêm loại tài khoản "phế chờ gom" không; số giấy phép của cửa DB của bàn | lead (một người viết đường tiền đề xuất) | M1, M5 |
| Hình dạng bot ở `card_round_seat` (`player_id` có còn trỏ `identity.player`) | thiết kế P7 | — |
| Trao quyền lái Tài Xỉu ngay lúc đổi slot (rút 11 phút mã cũ) | lead, sau P6 | số lần triển khai thật |
| Caddy: `lb_policy first` khi một màu dừng và tên của nó không còn phân giải — nhãn [PHÉP THỬ S6], nhãn phép thử duy nhất còn lại | lead, trên staging | trượt thì đi lối lùi đã ghi ở §9 |

**Thuật ngữ mới** (đã thêm vào bảng của `CLAUDE.md` ở P6.0c): chủ bàn → `TableOwner` (không dùng `Host`: dễ lẫn
với tiến trình) · máy chủ bàn / số máy chủ bàn → `TableServer` / `Slot` · tiền giữ → `Hold` · nghỉ dần → `Retire` · rào (theo
lần khởi động) → `Fence` / `Epoch` · sổ ghế → `SeatRegistry` · bộ ghi sổ ghế → `RegistryWriter` · chỗ giữ trước → `Reservation` ·
bể ghép bàn → `Pool` · ngồi xem → `Viewer` · lời kể → `Narration` · góc nhìn một ghế → `RoundView` · biên bản ván → `RoundRecord`
· cửa bàn → `TableDoor` · gắn socket–ghế → `RoomBinding` · hàng khung của một lần gắn → `SeatWatch` · vắng mặt → `Absent` · đi đầu
vòng → `Lead` · cách ly → `Quarantine` · khoản kẹt ở ví bàn → `StrandedStack` · nước máy đánh hộ → `MachineMove` · thông báo cho
người chơi → `PlayerNotice` · công tắc game (không chia ván mới) → `GameSwitch`. (Bảng của `CLAUDE.md` đã có đủ các dòng này
từ P6.0c, cùng `RoomBinding`, `SeatWatch`, `Narration`, `TableFrame` / `SeatFrame`, `TableSnapshot`, `TableTicket`,
`TableLastRoom`, `ChopAmount`, `Finisher`.) Lõi khung (P6.4a) thêm — đã vào bảng của `CLAUDE.md` khi gộp
(`58a5b8f`): làn thư (nội bộ / người chơi) → `Lane` của `TableMailbox` · câu hỏi gửi bàn, chờ có hạn → `TableAsk` · người nghe của
bàn (ai nhận lời kể nào) → `TableAudience` · cái nhìn nhanh về bàn → `TableGlance` · quãng im lặng sau ảnh chụp →
`SnapshotQuiet` · pha kết quả → `Showing` / `ResultPhase` · ván còn ngờ (giữ hay quyết toán chưa rõ kết cục) → `InDoubt` ·
thư mục bàn → `TableDirectory` · còn sống (có ping gần đây) → `AliveWithin`. Lô sửa của vòng soát thứ nhất và sửa đổi 2 của
mối nối thêm — đã vào bảng của `CLAUDE.md` (lead, `7ff5d5c`): bộ gỡ ván còn ngờ → `DoubtSweep` /
`SweepRoundsInDoubt` · huỷ trước khi chia → `NotDealt` · còn người đứng sau (ghế có socket gắn và ping gần đây) → `IsAlive` /
`SinceLastPing` · gốc tính phế → `Collected` · mã dòng ghế → `SeatRowId` · giữ `LogIn` chờ → `HoldLogIn` · điều đã xảy ra với
ván lúc bàn đóng → `RoundFate` · số dư mà quyết toán ghi cho ghế → `Settled` · bắt đầu bị từ chối → `RefuseStart`. Lô sửa
thứ hai thêm — cũng đã vào bảng (`7ff5d5c`): bộ nhớ giữ gì của một dòng ghế → `RowHeld` / `HeldAs` · phép tìm dòng
ghế "có thể đã có" → `SeatMayExist` (the look) · thu lại dấu sẵn sàng → `TakeReadyBack` · điều bàn đếm và ghi lúc đóng,
không ném ra ngoài → `Say` · ghế im (gắn mà hết ping) → `silent` (trái với `alive`). P6.4b thêm — **chưa** vào bảng
của `CLAUDE.md` (lead thêm khi gộp): chính sách ngồi im của bàn chờ → `IdlePolicy` (`ApplyPolicyAsync`) · nhịp nhìn của bàn chờ → `PolicyTick` ·
quãng giữ ghế vắng / ghế im / ghế chưa sẵn sàng → `AbsentSeatKept` / `SilentSeatKept` / `NotReadyKept` · chủ bàn không bắt
đầu → `OwnerIdle` · ngồi một mình → `AloneKept` · game đang mở như host đọc → `GameIsOpen` · rời vì không hoạt động (câu aa)
→ `Inactive` · quãng ghi một lần báo quây → `ReportEvery` · việc đã giao cho bộ ghi mà chưa ghi → `Queued` · chờ bộ ghi
ghi xong (bước xả) → `WhenWritten` · quãng một lần thử `INSERT` còn `COMMIT` được → `SeatInsertMayCommitFor` · dòng ghế
không phải của host này để kết thúc (slot khác, hoặc epoch khác của slot này) → `NotOurs` · luật một dòng của chat, được
trao cho khung → `ChatLine`.
